using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>One folder of <c>port/mods</c>: its mod.ini, its overlay tree (PROGRAM), its scripts and the engine modules it switches on. See docs/MODDING.md.</summary>
public sealed class ModInfo
{
    public string Id = "", Dir = "", Name = "", Description = "", Version = "", Author = "";
    public bool Enabled = true;
    public int Priority;
    /// <summary>Script files loaded after the main program (absolute paths).</summary>
    public List<string> Scripts = new();
    /// <summary>Script function called once the mod scripts are loaded (optional).</summary>
    public string Init = "";
    /// <summary>Names of C# engine modules this mod switches on (see <see cref="Mods.EngineModules"/>).</summary>
    public List<string> Engine = new();
    public IniFile.Section? Config;
    /// <summary>The mod's own copy of the script tree (mods/&lt;id&gt;/PROGRAM): same relative paths as the original replace the original files.</summary>
    public string OverlayDir = "";

    public string Cfg(string key, string def = "") => Config?.Get(key) is { Length: > 0 } v ? v : def;
    public float CfgF(string key, float def) => float.TryParse(Config?.Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : def;
    public bool CfgB(string key, bool def) => Config?.Get(key) is { Length: > 0 } v ? v.Trim() is "1" or "true" or "on" or "yes" or "True" or "On" : def;
}

/// <summary>
/// Mod support. A mod is a folder <c>port/mods/&lt;id&gt;</c> (names starting with "_" or "." are ignored) that changes the game without touching the original files:
/// <list type="bullet">
/// <item><c>PROGRAM/</c>: script files with the same relative path as an original file replace it; other files are simply available to #include / LoadSegment.</item>
/// <item><c>scripts/*.c</c> (or the files named in mod.ini): loaded after the main program; a function with the name of an original one replaces it, new functions are added,
/// <c>#event_handler("EVENT","Function");</c> lines hook engine events.</item>
/// <item>mod.ini <c>engine = Name</c>: switches on a C# engine module (<see cref="EngineModules"/>), configured from [config].</item>
/// </list>
/// Scripts read the settings with Mod_Config("id","key","default"), Mod_Enabled("id") and write to the log with Mod_Log("text").
/// </summary>
public static class Mods
{
    public static readonly List<ModInfo> All = new();
    public static IEnumerable<ModInfo> Active => All.Where(m => m.Enabled);

    /// <summary>The engine modules a mod.ini may name in <c>engine =</c>; implemented by the SeaView partial classes (SeaMods.cs).</summary>
    public static readonly string[] EngineModules = { "SailingWeather", "SeaFog", "ShipCosmetics", "SeaSurvivors" };

    public static ModInfo? Find(string id) => All.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    public static bool IsEnabled(string id) => Find(id) is { Enabled: true };
    public static string ModsDir = "";

    /// <summary>Scan the mods folder (settings.ini [mods] Enabled = 0 or the env SEADOGS_NOMODS switch every mod off; SEADOGS_MODS=a,b enables exactly those) and put the overlay trees in front of the original scripts.</summary>
    public static void Discover(string portDir, ScriptHost host, IniFile? settings)
    {
        All.Clear();
        ModsDir = Path.Combine(portDir, "mods");
        bool off = System.Environment.GetEnvironmentVariable("SEADOGS_NOMODS") != null || settings?.Get("mods")?.Get("Enabled")?.Trim() == "0";
        var only = System.Environment.GetEnvironmentVariable("SEADOGS_MODS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (Directory.Exists(ModsDir))
            foreach (var dir in Directory.GetDirectories(ModsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string id = Path.GetFileName(dir);
                if (id.StartsWith('_') || id.StartsWith('.')) continue;
                var m = new ModInfo { Id = id, Dir = dir, Name = id };
                string ini = Path.Combine(dir, "mod.ini");
                if (File.Exists(ini))
                {
                    var f = IniFile.Load(ini);
                    var sec = f.Get("mod");
                    m.Name = sec?.Get("name") is { Length: > 0 } n ? n : id;
                    m.Description = sec?.Get("description") ?? ""; m.Version = sec?.Get("version") ?? ""; m.Author = sec?.Get("author") ?? "";
                    m.Enabled = sec?.Get("enabled")?.Trim() != "0";
                    m.Priority = int.TryParse(sec?.Get("priority"), out var pr) ? pr : 0;
                    m.Init = sec?.Get("init")?.Trim() ?? "";
                    m.Engine = (sec?.Get("engine") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    m.Config = f.Get("config");
                    var listed = (sec?.Get("scripts") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    foreach (var s in listed) m.Scripts.Add(Path.GetFullPath(Path.Combine(dir, "scripts", s)));
                }
                if (m.Scripts.Count == 0 && Directory.Exists(Path.Combine(dir, "scripts")))
                    m.Scripts.AddRange(Directory.GetFiles(Path.Combine(dir, "scripts"), "*.c").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(Path.GetFullPath));
                if (Directory.Exists(Path.Combine(dir, "PROGRAM"))) m.OverlayDir = Path.GetFullPath(Path.Combine(dir, "PROGRAM"));
                if (only != null) m.Enabled = only.Contains(id, StringComparer.OrdinalIgnoreCase);
                else if (off) m.Enabled = false;
                // tests: SEADOGS_MODCFG="mod.Key=value;mod.Key2=value" overrides keys of [config]
                foreach (var kv in (System.Environment.GetEnvironmentVariable("SEADOGS_MODCFG") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    int dot = kv.IndexOf('.'), eq = kv.IndexOf('=');
                    if (dot < 0 || eq < dot || !kv.Substring(0, dot).Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
                    m.Config ??= new IniFile.Section("config");
                    m.Config.Lines.Insert(0, (kv.Substring(dot + 1, eq - dot - 1).Trim(), kv.Substring(eq + 1).Trim()));
                }
                All.Add(m);
            }
        All.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
        foreach (var m in Active.Reverse()) if (m.OverlayDir.Length > 0) host.Pp.Overlays.Add(m.OverlayDir);          // the highest priority is searched first
        foreach (var m in All) GD.Print($"[mods] {m.Id}: {(m.Enabled ? "on" : "off")}, priority {m.Priority}, {m.Scripts.Count} scripts, overlay {(m.OverlayDir.Length > 0 ? "yes" : "no")}, engine [{string.Join(",", m.Engine)}]");
        InstallHostFunctions(host.It);
    }

    static void InstallHostFunctions(Interp it)
    {
        it.HostFunctions["mod_enabled"] = a => V.Int(a.Length > 0 && IsEnabled(Conv.ToStr(a[0])) ? 1 : 0);
        it.HostFunctions["mod_config"] = a =>
        {
            string def = a.Length > 2 ? Conv.ToStr(a[2]) : "";
            return V.Str(a.Length > 1 && Find(Conv.ToStr(a[0])) is { } m ? m.Cfg(Conv.ToStr(a[1]), def) : def);
        };
        it.HostFunctions["mod_log"] = a => { GD.Print("[mod] " + (a.Length > 0 ? Conv.ToStr(a[0]) : "")); return V.Void; };
    }

    /// <summary>After the main program: the scripts of every enabled mod (lowest priority first, so the higher one overrides), then their init functions.</summary>
    public static void LoadScripts(ScriptHost host)
    {
        foreach (var m in Active)
        {
            if (m.Scripts.Count == 0) continue;
            int ok = host.LoadModScripts(m.Id, m.Scripts);
            GD.Print($"[mods] {m.Id}: {ok}/{m.Scripts.Count} scripts loaded");
        }
        foreach (var m in Active)
            if (m.Init.Length > 0)
            {
                if (host.It.Funcs.ContainsKey(m.Init)) { try { host.It.CallTop(m.Init); } catch (Exception e) { GD.PrintErr($"[mods] {m.Id}: {m.Init}() failed: {e.Message}"); } }
                else GD.PrintErr($"[mods] {m.Id}: init function {m.Init} not found");
            }
    }

    /// <summary>The engine modules switched on by enabled mods, with the mod that owns the settings.</summary>
    public static IEnumerable<(string module, ModInfo mod)> EngineRequests() =>
        Active.SelectMany(m => m.Engine.Select(e => (e, m))).Where(x => EngineModules.Contains(x.e, StringComparer.OrdinalIgnoreCase));
}
