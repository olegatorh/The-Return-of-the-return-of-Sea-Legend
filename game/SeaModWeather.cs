using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "SailingWeather": the wind lives. It veers slowly and blows in gusts (the module computes the offsets, the mod's script scripts/wind.c replaces the original
    /// Whr_OnWindChange and adds them to Weather.Wind.Angle / Speed, which the script, the sails, the HUD wind pointer, the sky and the grass all read, so the ship speeds and the sail trim follow by themselves); a ship heels away from the wind in proportion to its sails and
    /// slides sideways (leeway) when the wind comes from the side; in a gale (outside a storm, which the original script already handles) full sails tear.
    /// Settings (mod.ini [config] of the mod "sea_weather", which also holds the fog): Wind (1/0 master switch of this part), WindShift, ShiftMax (rad), ShiftRate (rad/s), Gusts, Heel (rad), Leeway (knots), GaleSpeed, GaleTear.
    /// </summary>
    sealed class SailingWeatherMod : SeaMod
    {
        float time, angOff, angTarget, nextShift = 20f, phase1, phase2, speedFactor = 1f, curAng, curSpd, logT;
        bool shift, tear, on = true;
        float shiftMax, shiftRate, gusts, heelMax, leeway, galeSpeed;
        readonly Random rnd = new();

        public override void Start()
        {
            // the script part (scripts/wind.c) calls these every frame: with the wind part off they give the original wind (offset 0, factor 1)
            Sea.it.HostFunctions["mod_windangle"] = _ => V.Float(angOff);
            Sea.it.HostFunctions["mod_windfactor"] = _ => V.Float(speedFactor);
            on = B("Wind", true);
            if (!on) { Log("wind part off (Wind = 0)"); return; }
            shift = B("WindShift", true); shiftMax = C("ShiftMax", 0.55f); shiftRate = C("ShiftRate", 0.015f);
            gusts = C("Gusts", 0.2f); heelMax = C("Heel", 0.16f); leeway = C("Leeway", 1.4f); galeSpeed = C("GaleSpeed", 15f); tear = B("GaleTear", true);
            phase1 = (float)rnd.NextDouble() * 6.28f; phase2 = (float)rnd.NextDouble() * 6.28f;
            Log($"wind shift {(shift ? "on" : "off")} (±{shiftMax:0.00} rad, {shiftRate:0.000} rad/s), gusts {gusts:0.00}, heel {heelMax:0.00} rad, leeway {leeway:0.0} kn, gale from {galeSpeed:0} ({(tear ? "tears sails" : "no damage")})");
        }

        public override void Tick(float dt)
        {
            if (!on) return;
            if (!Sea.Active || Sea.WeatherAttr is not { } w) { angOff = 0f; speedFactor = 1f; curSpd = 0f; return; }          // no sea: the wind is the original one, ships in port do not heel
            dt = Math.Min(dt, 0.1f);
            time += dt;
            // the script handler (scripts/wind.c, Whr_OnWindChange) adds angOff and multiplies by speedFactor when it writes Weather.Wind.* every frame
            if (shift)
            {
                nextShift -= dt;
                if (nextShift <= 0f) { angTarget = ((float)rnd.NextDouble() * 2f - 1f) * shiftMax; nextShift = 70f + (float)rnd.NextDouble() * 150f; }
                angOff += Math.Clamp(angTarget - angOff, -shiftRate * dt, shiftRate * dt);
            }
            float baseSpd = Sea.it.Globals.TryGetValue("fWeatherSpeed", out var fw) ? Conv.ToFloat(fw.Val) : F(w, "Wind.Speed");
            float amp = gusts * (baseSpd >= galeSpeed ? 1.6f : 1f);
            float n = 0.5f * (MathF.Sin(time * 0.17f + phase1) + MathF.Sin(time * 0.43f + phase2));            // -1 .. 1, a lull, then a gust
            speedFactor = Math.Max(0.1f, 1f + amp * n);
            curAng = F(w, "Wind.Angle"); curSpd = F(w, "Wind.Speed");                                          // what the script wrote this frame (offsets included)
            if (ModLog && (logT += dt) > 10f)
            {
                logT = 0f;
                var pl = Sea.ships.FirstOrDefault(x => x.IsPlayer);
                Log($"wind base {baseSpd:0.0} offset {angOff:0.00} rad, factor {speedFactor:0.00} -> {curSpd:0.0}@{curAng:0.00}" + (pl == null ? "" : $", player ay {pl.Ay:0.00} beam {Beam(pl):0.00} heel {pl.ModHeel:0.000} rad, pos ({pl.X:0},{pl.Z:0})"));
            }
            if (tear) TickGale(dt);
        }
        static readonly bool ModLog = System.Environment.GetEnvironmentVariable("SEADOGS_MODLOG") != null;

        /// <summary>Wind across the ship's hull: +1 = the wind blows towards starboard, -1 = towards port, 0 = from ahead or astern.</summary>
        float Beam(ShipRt s) => MathF.Sin(curAng - s.Ay);
        float WindK => Math.Clamp(curSpd / 20f, 0f, 1.3f);

        public override float Heel(ShipRt s)
        {
            if (!on || s.Dying || s.Aground || curSpd <= 0f) return 0f;
            float target = -heelMax * Beam(s) * WindK * (0.2f + 0.8f * s.Sail);                 // leeward side down
            s.ModHeel += (target - s.ModHeel) * Math.Min(1f, Sea.rockDt * 1.2f);
            return s.ModHeel;
        }

        public override void Displace(ShipRt s, ref float nx, ref float nz, float dt)
        {
            if (!on || leeway <= 0f || s.Dying || s.Aground || curSpd <= 0f) return;
            float kn = leeway * Beam(s) * WindK * (0.15f + 0.85f * s.Sail);
            float ms = kn * KnotsToMs;
            nx += MathF.Cos(s.Ay) * ms * dt; nz += -MathF.Sin(s.Ay) * ms * dt;                  // to the ship's right = (cos, -sin)
        }

        float galeT;
        void TickGale(float dt)
        {
            galeT += dt;
            if (galeT < 1f) return;
            galeT = 0f;
            // the script already damages ships in a storm (AIShip.c: bStorm); this is the gale before it
            if (Sea.it.Globals.TryGetValue("bStorm", out var bs) && Conv.ToInt(bs.Val) != 0) return;
            if (curSpd < galeSpeed) return;
            float over = Math.Clamp((curSpd - galeSpeed) / 8f, 0f, 1.5f);
            foreach (var s in Sea.ships.ToArray())
            {
                if (s.Dying || s.Aground || s.Sail < 0.99f || s.Sails.Count == 0) continue;
                if (rnd.NextDouble() > 0.04 * over) continue;
                var sh = s.Chr.Find("Ship", false);
                float sp = Sea.TypeF(sh, "SP", 100f);
                try { Sea.it.CallTop("MakeSailDmg", V.Int(s.Index), V.Float(sp * 0.035f)); } catch (Exception e) { Log("sail damage failed: " + e.Message); return; }
                Log($"gale {curSpd:0.0}: sails of {s.Chr.Get("id")?.Value} strain, SP {F(s.Chr, "Ship.SP"):0}");
                if (s.IsPlayer) Sea.ModMessage("Шквал рве вітрила! Зменшіть вітрила.");
            }
        }
    }
}
