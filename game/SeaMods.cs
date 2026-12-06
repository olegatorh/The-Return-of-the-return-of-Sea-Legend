using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The sea side of the mod system (docs/MODDING.md): <see cref="SeaMod"/> is a C# engine module that a mod switches on with <c>engine = Name</c> in its mod.ini.
/// SeaView calls a few hooks (per frame, wave heel of a ship, ship displacement, visibility of a ship, a ship was built); a module overrides what it needs.
/// The modules shipped with the port: SailingWeather (SeaModWeather.cs), SeaFog (SeaModFog.cs), ShipCosmetics (SeaModCosmetics.cs), SeaSurvivors (SeaModSurvivors.cs), ShipLights (SeaModLights.cs).
/// </summary>
public partial class SeaView
{
    abstract class SeaMod
    {
        public SeaView Sea = null!;
        public ModInfo Cfg = null!;
        public virtual void Start() { }
        /// <summary>Every frame of the game, also while the sea is not shown (a module checks Sea.Active itself).</summary>
        public virtual void Tick(float dt) { }
        /// <summary>Extra roll of the ship in radians (positive = starboard side up), added to the rocking.</summary>
        public virtual float Heel(ShipRt s) => 0f;
        /// <summary>The new position of a moving ship before the island check (engine axes, metres); a module may push it sideways.</summary>
        public virtual void Displace(ShipRt s, ref float nx, ref float nz, float dt) { }
        /// <summary>True: the ship is not seen (hidden model, no marker on the HUD / minimap).</summary>
        public virtual bool Hidden(ShipRt s) => false;
        /// <summary>A ship model was built (sea or port): paint it, hang a flag ...</summary>
        public virtual void ShipBuilt(ShipRt s) { }
        /// <summary>True: <paramref name="viewer"/> (an AI ship) does not notice <paramref name="target"/>: it is left out of its situation check (no fire, no ammunition switch) and an attack on it is dropped.</summary>
        public virtual bool Unseen(ShipRt viewer, ShipRt target) => false;
        /// <summary>Multiplier of the shot dispersion (the gunner's spread radius) of a ship's salvo.</summary>
        public virtual float Spread(ShipRt s) => 1f;
        /// <summary>One cannon of the ship <paramref name="s"/> shot: the muzzle position (engine axes, metres) and the final direction / elevation of the ball.</summary>
        public virtual void CannonShot(ShipRt s, Vector3 muzzle, float dir, float elev) { }
        /// <summary>A ship fired a salvo (it gives its position away).</summary>
        public virtual void Fired(ShipRt s) { }
        /// <summary>Extra items of the "Abilities" menu of the ship <paramref name="s"/> (the command menu of the sea HUD).</summary>
        public virtual void Abilities(ShipRt s, List<ModAbility> list) { }
        /// <summary>The player picked an item added by <see cref="Abilities"/> for the ship <paramref name="s"/>; true = it was this module's.</summary>
        public virtual bool UseAbility(string id, ShipRt s) => false;
        protected void Log(string text) => GD.Print($"[mod:{Cfg.Id}] {text}");
        protected float C(string key, float def) => Cfg.CfgF(key, def);
        protected bool B(string key, bool def) => Cfg.CfgB(key, def);
    }

    /// <summary>An item a mod adds to the Abilities menu: <see cref="Id"/> starts with "mod:"; the icons are drawn by the mod.</summary>
    sealed class ModAbility { public string Id = "", Label = ""; public Texture2D? Icon, IconSelected; }

    readonly List<SeaMod> seaMods = new();

    /// <summary>Called once by Main after the sea view exists: create the engine modules the enabled mods ask for.</summary>
    public void StartMods()
    {
        seaMods.Clear();
        foreach (var (name, mod) in Mods.EngineRequests())
        {
            SeaMod? m = name.ToLowerInvariant() switch
            {
                "sailingweather" => new SailingWeatherMod(),
                "seafog" => new SeaFogMod(),
                "shipcosmetics" => new ShipCosmeticsMod(),
                "seasurvivors" => new SeaSurvivorsMod(),
                "rescueop" => new RescueOpMod(),
                "convoyescort" => new ConvoyEscortMod(),
                "shiplights" => new ShipLightsMod(),
                _ => null,
            };
            if (m == null) continue;
            m.Sea = this; m.Cfg = mod;
            seaMods.Add(m);
            m.Start();
            GD.Print($"[mods] engine module {name} started for mod {mod.Id}");
        }
    }

    /// <summary>The module of a type, if some enabled mod switched it on (the UI of a module reaches its state through this).</summary>
    T? ModOf<T>() where T : SeaMod => seaMods.OfType<T>().FirstOrDefault();

    void ModsTick(float dt) { foreach (var m in seaMods) m.Tick(dt); }
    float ModHeel(ShipRt s) { float h = 0f; foreach (var m in seaMods) h += m.Heel(s); return h; }
    void ModDisplace(ShipRt s, ref float nx, ref float nz, float dt) { foreach (var m in seaMods) m.Displace(s, ref nx, ref nz, dt); }
    bool ModHidden(ShipRt s) { foreach (var m in seaMods) if (m.Hidden(s)) return true; return false; }
    void ModShipBuilt(ShipRt s) { foreach (var m in seaMods) m.ShipBuilt(s); }
    bool ModUnseen(ShipRt viewer, ShipRt target) { foreach (var m in seaMods) if (m.Unseen(viewer, target)) return true; return false; }
    float ModSpread(ShipRt s) { float k = 1f; foreach (var m in seaMods) k *= m.Spread(s); return k; }
    void ModCannonShot(ShipRt s, Vector3 p, float dir, float elev) { foreach (var m in seaMods) m.CannonShot(s, p, dir, elev); }
    void ModFired(ShipRt s) { foreach (var m in seaMods) m.Fired(s); }
    void ModAbilities(ShipRt s, List<ModAbility> list) { foreach (var m in seaMods) m.Abilities(s, list); }
    bool ModUseAbility(string id, ShipRt s) { foreach (var m in seaMods) if (m.UseAbility(id, s)) return true; return false; }

    /// <summary>The weather record the script keeps (Weather.Wind.*, Weather.Fog.* ...), or null.</summary>
    Attr? WeatherAttr => it.Globals.TryGetValue("Weather", out var w) ? w.Val.Attr : null;

    /// <summary>Text for the player's log line at the bottom of the screen (the script's Log_SetStringToLog); silent if the script is not ready.</summary>
    void ModMessage(string text)
    {
        try { if (it.Funcs.ContainsKey("Log_SetStringToLog")) it.CallTop("Log_SetStringToLog", V.Str(text)); } catch (Exception e) { GD.Print("[mods] message failed: " + e.Message); }
    }
}
