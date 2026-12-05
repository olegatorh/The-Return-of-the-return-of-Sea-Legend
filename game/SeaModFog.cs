using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "SeaFog": now and then a fog bank rolls in at sea. The sea fog thickens (OutdoorEnv.ModFog*) and every other ship farther than the visibility is not seen:
    /// the model is hidden and it has no marker on the HUD or the minimap, so enemies show up out of the murk at close range.
    /// Settings (mod.ini [config] of the mod "sea_weather", which also holds the wind): Fog (1/0 master switch of this part), FogChance (0..1 per check), CheckSeconds, MinSeconds, MaxSeconds, FadeSeconds, Visibility (m in full fog), FogDensity, NoStorm, ForceFog (1 = always fog; env SEADOGS_FOG=1).
    /// </summary>
    sealed class SeaFogMod : SeaMod
    {
        float chance, checkSec, minSec, maxSec, fadeSec, visibility, density;
        bool noStorm, force, on = true;
        float amount, target, left, checkT;
        int lastHidden;
        readonly Random rnd = new();
        readonly HashSet<ShipRt> hiddenNow = new();

        public override void Start()
        {
            on = B("Fog", true);
            if (!on) { Log("fog part off (Fog = 0)"); return; }
            chance = C("FogChance", 0.22f); checkSec = Math.Max(5f, C("CheckSeconds", 120f)); minSec = C("MinSeconds", 180f); maxSec = Math.Max(minSec, C("MaxSeconds", 420f));
            fadeSec = Math.Max(1f, C("FadeSeconds", 30f)); visibility = Math.Max(60f, C("Visibility", 320f)); density = C("FogDensity", 0.013f);
            noStorm = B("NoStorm", true); force = B("ForceFog", false) || System.Environment.GetEnvironmentVariable("SEADOGS_FOG") == "1";
            checkT = 0.3f * checkSec;
            Log($"fog banks: chance {chance:0.00} per {checkSec:0}s, {minSec:0}-{maxSec:0}s long, visibility {visibility:0} m{(force ? ", FORCED" : "")}");
        }

        /// <summary>Distance in metres at which a ship is lost in the fog (large when there is none).</summary>
        float Visibility => 4000f + (visibility - 4000f) * amount;

        public override void Tick(float dt)
        {
            if (!on) return;
            var player = Sea.ships.FirstOrDefault(s => s.IsPlayer);
            if (!Sea.Active || player == null)
            {
                if (OutdoorEnv.ModFogAmount != 0f) { OutdoorEnv.ModFogAmount = 0f; Restore(); }
                amount = 0f; target = 0f; left = 0f;
                return;
            }
            dt = Math.Min(dt, 0.1f);
            bool storm = Sea.it.Globals.TryGetValue("bStorm", out var bs) && Conv.ToInt(bs.Val) != 0;
            if (force) target = 1f;
            else
            {
                if (target > 0f) { left -= dt; if (left <= 0f || (noStorm && storm)) { target = 0f; Sea.ModMessage("Туман розсіюється."); Log("fog lifts"); } }
                else if ((checkT -= dt) <= 0f)
                {
                    checkT = checkSec;
                    if (!(noStorm && storm) && rnd.NextDouble() < chance)
                    {
                        target = 1f; left = minSec + (float)rnd.NextDouble() * (maxSec - minSec);
                        Sea.ModMessage("Море вкриває густий туман.");
                        Log($"fog bank for {left:0} s");
                    }
                }
            }
            float prev = amount;
            amount = MoveTo(amount, target, dt / fadeSec);
            OutdoorEnv.ModFogAmount = amount; OutdoorEnv.ModFogDensity = density;
            // hide the ships out of sight (the player's own ship and the dying ones stay as they are)
            foreach (var s in Sea.ships)
            {
                bool hide = !s.IsPlayer && !s.Dying && amount > 0.02f && Dist(player, s) > Visibility;
                if (hide) { hiddenNow.Add(s); } else hiddenNow.Remove(s);
                if (GodotObject.IsInstanceValid(s.Node) && s.Node.Visible == hide) s.Node.Visible = !hide;
            }
            if (hiddenNow.Count != lastHidden) { lastHidden = hiddenNow.Count; Log($"{lastHidden} ship(s) lost in the fog (visibility {Visibility:0} m)"); }
            if (prev == 0f && amount > 0f || prev > 0f && amount == 0f) Log($"fog amount {amount:0.00}, visibility {Visibility:0} m");
        }

        public override bool Hidden(ShipRt s) => hiddenNow.Contains(s);

        void Restore()
        {
            foreach (var s in Sea.ships) if (GodotObject.IsInstanceValid(s.Node)) s.Node.Visible = true;
            hiddenNow.Clear();
        }
    }
}
