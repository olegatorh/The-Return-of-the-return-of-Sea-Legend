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
    /// <summary>mods/&lt;id&gt;/patches/*.patch, parsed: edits of the text of original script files (see docs/MODDING.md, "Патчі скриптів"); applied in memory in mod priority order.</summary>
    public List<StormScript.ScriptPatchSet> Patches = new();
    /// <summary>mod.ini [mod] api: the mod format the mod was written for (<see cref="Mods.ApiVersion"/>).</summary>
    public int Api = 1;
    /// <summary>Why the mod is not loaded (it cannot be switched on) / what is off with it (loaded anyway).</summary>
    public List<string> Errors = new(), Warnings = new();
    /// <summary>Switch in mod.ini (the author's default), and whether the mod was on when the game started (the mods screen tells what needs a restart).</summary>
    public bool DefaultEnabled = true, LoadedEnabled;
    /// <summary>An environment variable / settings.ini decides, the player's switch does nothing.</summary>
    public bool Locked;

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
    /// <summary>Version of the mod format (mod.ini, folders, scripts). A mod asks for it with <c>api = 1</c>; a mod that needs a newer one is not loaded.</summary>
    public const int ApiVersion = 1;

    public static readonly List<ModInfo> All = new();
    public static IEnumerable<ModInfo> Active => All.Where(m => m.Enabled);

    /// <summary>The engine modules a mod.ini may name in <c>engine =</c>; implemented by the SeaView partial classes (SeaMods.cs).</summary>
    public static readonly string[] EngineModules = { "SailingWeather", "SeaFog", "ShipCosmetics", "SeaSurvivors", "RescueOp", "ConvoyEscort", "ShipLights" };

    /// <summary>Old ids of mods that were merged into another one (saves/mods_state.ini, SEADOGS_MODS / SEADOGS_MODCFG, Mod_Config in scripts still name them).
    /// KeyPrefix: the merged mod gives the settings of a former mod this prefix ("tavern_hunt.Days" = "additional_quests.TavernHunt.Days"); empty = the keys did not change.</summary>
    static readonly Dictionary<string, (string Id, string KeyPrefix)> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sailing_weather"] = ("sea_weather", ""), ["sea_fog"] = ("sea_weather", ""),
        ["tavern_hunt"] = ("additional_quests", "TavernHunt."), ["live_ransom"] = ("additional_quests", "LiveRansom."), ["rescue_op"] = ("additional_quests", "RescueOp."),
        ["courier"] = ("additional_quests", "Courier."), ["yard_orders"] = ("additional_quests", "YardOrders."), ["tavern_duel"] = ("additional_quests", "TavernDuel."),
        ["multi_convoy"] = ("additional_quests", "MultiConvoy."),
    };
    static string Canon(string id) => Aliases.TryGetValue(id.Trim(), out var n) ? n.Id : id.Trim();
    /// <summary>The key of [config] of the merged mod for a key written for an old id (Mod_Config("tavern_hunt", "Days") -> "TavernHunt.Days").</summary>
    static string AliasKey(string id, string key) => Aliases.TryGetValue(id.Trim(), out var n) ? n.KeyPrefix + key : key;

    public static ModInfo? Find(string id) { id = Canon(id); return All.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); }
    public static bool IsEnabled(string id) => Find(id) is { Enabled: true };
    public static string ModsDir = "";

    /// <summary>The player's switches (the mods screen of the main menu): [enabled] id = 1 / 0. Lives next to the options (saves/), so that test runs with SEADOGS_OPTIONS_DIR keep their own.</summary>
    static string StatePath = "";
    static readonly Dictionary<string, bool> State = new(StringComparer.OrdinalIgnoreCase);

    static void LoadState(string portDir)
    {
        State.Clear();
        string dir = System.Environment.GetEnvironmentVariable("SEADOGS_OPTIONS_DIR") is { Length: > 0 } od ? od : Path.Combine(portDir, "saves");
        StatePath = Path.Combine(dir, "mods_state.ini");
        if (!File.Exists(StatePath)) return;
        if (IniFile.Load(StatePath, utf8: true).Get("enabled") is { } sec)
        {
            foreach (var (k, v) in sec.Lines)
                if (!Aliases.ContainsKey(k)) State[k] = v.Trim() is not ("0" or "false" or "off" or "no");
            foreach (var (k, v) in sec.Lines)                                                    // old ids of merged mods: count unless the new id is named too; the merged mod is on if any of its old ones was on
                if (Aliases.ContainsKey(k) && !(sec.Lines.Any(l => l.Key.Equals(Canon(k), StringComparison.OrdinalIgnoreCase))))
                    State[Canon(k)] = (State.TryGetValue(Canon(k), out var was) && was) || v.Trim() is not ("0" or "false" or "off" or "no");
        }
    }

    /// <summary>The player switches a mod on / off: remembered in the state file, takes effect at the next start of the game.</summary>
    public static void SetEnabled(ModInfo m, bool on)
    {
        State[m.Id] = on; m.Enabled = on;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            File.WriteAllText(StatePath, "; Mods switched on / off in the game (main menu, Mods). Delete a line to go back to the enabled = ... of the mod's own mod.ini.\n[enabled]\n" + string.Join("\n", State.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key} = {(k.Value ? 1 : 0)}")) + "\n");
        }
        catch (Exception e) { GD.PrintErr("[mods] cannot save the switches: " + e.Message); }
    }

    /// <summary>The structure every mod follows (docs/MODDING.md, mods/_example): returns the problems of one mod folder; errors keep it from loading.</summary>
    static void Validate(ModInfo m, bool hasIni, string[] listed)
    {
        if (!hasIni) m.Errors.Add("немає mod.ini (скопіюйте mods/_example)");
        if (!System.Text.RegularExpressions.Regex.IsMatch(m.Id, "^[a-z0-9_]+$")) m.Warnings.Add("назва папки має складатися з малих латинських літер, цифр і _");
        if (hasIni)
        {
            if (m.Name == m.Id) m.Warnings.Add("немає name");
            if (m.Version.Length == 0) m.Warnings.Add("немає version");
            if (m.Description.Length == 0) m.Warnings.Add("немає description");
            if (m.Author.Length == 0) m.Warnings.Add("немає author");
        }
        if (m.Api > ApiVersion) m.Errors.Add($"потрібен формат модів api = {m.Api}, а гра знає лише {ApiVersion}");
        foreach (var s in listed) if (!File.Exists(Path.Combine(m.Dir, "scripts", s))) m.Errors.Add($"у mod.ini названо скрипт {s}, якого немає в scripts/");
        foreach (var e in m.Engine) if (!EngineModules.Contains(e, StringComparer.OrdinalIgnoreCase)) m.Errors.Add($"невідомий engine-модуль {e} (відомі: {string.Join(", ", EngineModules)})");
        foreach (var p in m.Patches)
        {
            foreach (var problem in p.Problems) m.Warnings.Add("файл патчів " + problem);
            if (p.EditCount == 0 && p.Problems.Count == 0) m.Warnings.Add($"файл патчів {p.Source} порожній: немає жодного @@ file: / @@ find: / @@ insert-after:");
        }
        if (m.Scripts.Count == 0 && m.Engine.Count == 0 && m.OverlayDir.Length == 0 && m.Patches.Count == 0) m.Warnings.Add("мод нічого не робить: немає ні scripts/, ні PROGRAM/, ні patches/, ні engine =");
    }

    /// <summary>Scan the mods folder (settings.ini [mods] Enabled = 0 or the env SEADOGS_NOMODS switch every mod off; SEADOGS_MODS=a,b enables exactly those) and put the overlay trees in front of the original scripts.</summary>
    public static void Discover(string portDir, ScriptHost host, IniFile? settings)
    {
        All.Clear();
        LoadState(portDir);
        ModsDir = System.Environment.GetEnvironmentVariable("SEADOGS_MODSDIR") is { Length: > 0 } md ? Path.GetFullPath(md) : Path.Combine(portDir, "mods");        // tests: a folder of temporary mods
        bool off = System.Environment.GetEnvironmentVariable("SEADOGS_NOMODS") != null || settings?.Get("mods")?.Get("Enabled")?.Trim() == "0";
        var only = System.Environment.GetEnvironmentVariable("SEADOGS_MODS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)?.Select(Canon).ToArray();
        if (Directory.Exists(ModsDir))
            foreach (var dir in Directory.GetDirectories(ModsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string id = Path.GetFileName(dir);
                if (id.StartsWith('_') || id.StartsWith('.')) continue;
                var m = new ModInfo { Id = id, Dir = dir, Name = id };
                string ini = Path.Combine(dir, "mod.ini");
                bool hasIni = File.Exists(ini);
                string[] listed = Array.Empty<string>();
                if (hasIni)
                {
                    var f = IniFile.Load(ini, utf8: true);
                    var sec = f.Get("mod");
                    m.Name = sec?.Get("name") is { Length: > 0 } n ? n : id;
                    m.Description = sec?.Get("description") ?? ""; m.Version = sec?.Get("version") ?? ""; m.Author = sec?.Get("author") ?? "";
                    m.Enabled = sec?.Get("enabled")?.Trim() != "0";
                    m.Priority = int.TryParse(sec?.Get("priority"), out var pr) ? pr : 0;
                    m.Api = int.TryParse(sec?.Get("api"), out var api) ? api : 1;
                    m.Init = sec?.Get("init")?.Trim() ?? "";
                    m.Engine = (sec?.Get("engine") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    m.Config = f.Get("config");
                    listed = (sec?.Get("scripts") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    foreach (var s in listed) m.Scripts.Add(Path.GetFullPath(Path.Combine(dir, "scripts", s)));
                }
                if (m.Scripts.Count == 0 && Directory.Exists(Path.Combine(dir, "scripts")))
                    m.Scripts.AddRange(Directory.GetFiles(Path.Combine(dir, "scripts"), "*.c").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(Path.GetFullPath));
                if (Directory.Exists(Path.Combine(dir, "PROGRAM"))) m.OverlayDir = Path.GetFullPath(Path.Combine(dir, "PROGRAM"));
                if (Directory.Exists(Path.Combine(dir, "patches")))
                    foreach (var pf in Directory.GetFiles(Path.Combine(dir, "patches"), "*.patch").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        m.Patches.Add(StormScript.ScriptPatchSet.Load(pf, "patches/" + Path.GetFileName(pf)));
                Validate(m, hasIni, listed);
                m.DefaultEnabled = m.Enabled;
                if (State.TryGetValue(id, out var chosen)) m.Enabled = chosen;                       // the player's switch beats mod.ini
                if (only != null) { m.Enabled = only.Contains(id, StringComparer.OrdinalIgnoreCase); m.Locked = true; }
                else if (off) { m.Enabled = false; m.Locked = true; }
                if (m.Errors.Count > 0) m.Enabled = false;
                m.LoadedEnabled = m.Enabled;
                // tests: SEADOGS_MODCFG="mod.Key=value;mod.Key2=value" overrides keys of [config]
                foreach (var kv in (System.Environment.GetEnvironmentVariable("SEADOGS_MODCFG") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    int dot = kv.IndexOf('.'), eq = kv.IndexOf('=');
                    if (dot < 0 || eq < dot || !Canon(kv.Substring(0, dot)).Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
                    m.Config ??= new IniFile.Section("config");
                    m.Config.Lines.Insert(0, (AliasKey(kv.Substring(0, dot), kv.Substring(dot + 1, eq - dot - 1).Trim()), kv.Substring(eq + 1).Trim()));
                }
                All.Add(m);
            }
        All.Sort((a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
        foreach (var m in Active.Reverse()) if (m.OverlayDir.Length > 0) host.Pp.Overlays.Add(m.OverlayDir);          // the highest priority is searched first
        // script patches: only enabled mods, lowest priority first, so the higher one works on top of the lower one's result (after the PROGRAM overlays: an overlay file is the base)
        host.Pp.Patches.Log = s => GD.Print(s);
        host.Pp.Patches.DumpDir = System.Environment.GetEnvironmentVariable("SEADOGS_PATCHDUMP");
        // core patches (port fixes of the original scripts that do not belong to any mod, always on, applied first so the mods work on top): core_patches/*.patch
        string coreDir = Path.Combine(portDir, "core_patches");
        if (Directory.Exists(coreDir))
            foreach (var pf in Directory.GetFiles(coreDir, "*.patch").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                host.Pp.Patches.Add("core", StormScript.ScriptPatchSet.Load(pf, "core_patches/" + Path.GetFileName(pf)));
        foreach (var m in Active)
            foreach (var p in m.Patches)
            {
                host.Pp.Patches.Add(m.Id, p);
                foreach (var f in p.Files.Keys)
                    if (host.Pp.ResolveRelative(f) == null) m.Warnings.Add($"файл патчів {p.Source}: оригінального скрипта {f} немає (шлях рахується від кореня PROGRAM)");
            }
        foreach (var m in All)
        {
            GD.Print($"[mods] {m.Id}: {(m.Enabled ? "on" : "off")}, priority {m.Priority}, {m.Scripts.Count} scripts, overlay {(m.OverlayDir.Length > 0 ? "yes" : "no")}, patches {m.Patches.Sum(p => p.EditCount)} in {m.Patches.Count} file(s), engine [{string.Join(",", m.Engine)}]");
            foreach (var e in m.Errors) GD.Print($"[mods] {m.Id}: not loaded, {e}");
            foreach (var w in m.Warnings) GD.Print($"[mods] {m.Id}: warning {w}");
        }
        InstallHostFunctions(host.It);
    }

    static void InstallHostFunctions(Interp it)
    {
        it.HostFunctions["mod_enabled"] = a => V.Int(a.Length > 0 && IsEnabled(Conv.ToStr(a[0])) ? 1 : 0);
        it.HostFunctions["mod_config"] = a =>
        {
            string def = a.Length > 2 ? Conv.ToStr(a[2]) : "";
            return V.Str(a.Length > 1 && Find(Conv.ToStr(a[0])) is { } m ? m.Cfg(AliasKey(Conv.ToStr(a[0]), Conv.ToStr(a[1])), def) : def);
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
