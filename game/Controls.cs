using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The Godot side of the engine's control service (see <see cref="ControlTable"/>): reads the keyboard and the mouse for it, raises the script events
/// "Control Activation" / "Control Deactivation" (CoreImpl::ProcessControls) and translates between Windows virtual keys (the script's key codes) and Godot keys.
/// The bindings themselves are made by the script (CONTROLS/init_pc.c, the options pages) through CreateControl / MapControl.
/// </summary>
public static class Ctl
{
    public static ControlTable T = new();
    static Interp? it;

    /// <summary>Controls that the game window already carries out itself (and raises the event for) from its own input routing: the generic raise skips them.</summary>
    static readonly HashSet<string> RoutedByMain = new(StringComparer.OrdinalIgnoreCase)
    {
        "Quick_Save", "Quick_Load", "Interface", "MainMenu", "MainMenuDouble", "LICommandsActivate", "BOAL_UsePotion", "BI_MapEnter",
        "BI_ChargeCannonballs", "BI_ChargeGrapes", "BI_ChargeKnippels", "BI_ChargeBombs", "Sea_CameraSwitch", "ChrAction", "Ship_Fire",
    };

    /// <summary>The F9 / F10 / F11 debug controls of the original keys collide with the port's own free camera, land control style switch and full screen: the port's win.</summary>
    static readonly HashSet<string> PortKeysWin = new(StringComparer.OrdinalIgnoreCase) { "BOAL_Control", "BOAL_Control3", "BOAL_SetCamera" };

    public static void Attach(Interp interp)
    {
        it = interp;
        T = interp.Controls;
        T.IsKeyDown = KeyDown;
    }

    // ------------------------------------------------------------------ virtual keys <-> Godot keys
    static Dictionary<int, Key>? fromVk;

    static Dictionary<int, Key> VkTable()
    {
        if (fromVk != null) return fromVk;
        fromVk = new Dictionary<int, Key>();
        foreach (var k in Enum.GetValues<Key>())
        {
            int vk = KeyChooserView.Vk(k);
            if (vk > 0 && k != Key.KpEnter) fromVk.TryAdd(vk, k);
        }
        return fromVk;
    }

    /// <summary>The Godot key of a keyboard virtual key (Key.None for mouse buttons, axes and unknown codes).</summary>
    public static Key FromVk(int vk) => vk > 6 && VkTable().TryGetValue(vk, out var k) ? k : Key.None;

    public static int VkOf(MouseButton b) => b switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 4, MouseButton.Xbutton1 => 5, MouseButton.Xbutton2 => 6, _ => -1 };

    public static bool KeyDown(int vk)
    {
        switch (vk)
        {
            case 1: return Input.IsMouseButtonPressed(MouseButton.Left);
            case 2: return Input.IsMouseButtonPressed(MouseButton.Right);
            case 4: return Input.IsMouseButtonPressed(MouseButton.Middle);
            case 5: return Input.IsMouseButtonPressed(MouseButton.Xbutton1);
            case 6: return Input.IsMouseButtonPressed(MouseButton.Xbutton2);
            case 13: return Input.IsPhysicalKeyPressed(Key.Enter) || Input.IsPhysicalKeyPressed(Key.KpEnter);
        }
        var k = FromVk(vk);
        return k != Key.None && Input.IsPhysicalKeyPressed(k);
    }

    /// <summary>Does this mouse button carry the control right now (the script's binding, VK_LBUTTON ... )?</summary>
    public static bool Is(MouseButton b, string control) => T.Bound(control) is var sc && sc > 0 && sc == VkOf(b);

    /// <summary>The keyboard key a control is bound to (Key.None: unbound or bound to a mouse button), or <paramref name="fallback"/> while the script has not built the table yet.</summary>
    public static Key KeyOf(string control, Key fallback)
    {
        var c = T.Get(control);
        if (c == null) return fallback;
        return c.SystemCode >= 0 ? FromVk(c.SystemCode) : Key.None;
    }

    /// <summary>The control is down (key or mouse button held), whatever the script's key group locks say. False for unknown controls.</summary>
    public static bool Down(string control) => T.DownIgnoringLocks(control);

    /// <summary>The control exists and the script has not locked it (LockControl: the block lock of the hard levels, the recoil lock ...).</summary>
    public static bool Allowed(string control) => T.Get(control) is not { } c || !(c.Locked || T.LockAll);

    // ------------------------------------------------------------------ the frame
    /// <summary>The mouse movement of this frame in pixels (only while the mouse is captured by the game).</summary>
    public static void AddMouse(float dx, float dy)
    {
        // DirectInput gives whole counts; the window's relative motion may be fractional (stretch scale), so the remainder is carried to the next event instead of being rounded away
        mouseRemX += dx; mouseRemY += dy;
        int ix = (int)mouseRemX, iy = (int)mouseRemY;
        mouseRemX -= ix; mouseRemY -= iy;
        T.AddMouse(ix, iy);
    }
    static float mouseRemX, mouseRemY;

    /// <summary>Start of a frame: update the table and raise the control events the game window does not raise itself.</summary>
    static long frameNo;
    static readonly bool Log = System.Environment.GetEnvironmentVariable("SEADOGS_CTLLOG") != null;

    public static void Frame(Func<bool> raise)
    {
        T.Update();
        if (it == null) return;
        KeyConflicts.Tick();
        if (Log && ++frameNo % 100 == 0)
            GD.Print($"[controls] group={it.Globals.GetValueOrDefault("curKeyGroupName")?.Val.ToString()} locked: " + string.Join(",", T.All.Where(c => c.Locked && c.SystemCode >= 0).Select(c => c.Name)));
        foreach (var (name, on) in T.Changes())
        {
            if (name == SpeedControl) { if (Log) GD.Print($"[controls] x10 {(on ? "on" : "off")} raise={raise()} allowed={Ctl.Allowed(name)}"); if (on && raise() && Ctl.Allowed(name)) ToggleSpeed10(); continue; }
            if (!raise() || RoutedByMain.Contains(name) || PortKeysWin.Contains(name)) continue;
            it.FireEvent(on ? "Control Activation" : "Control Deactivation", new List<V> { V.Str(name) });
        }
    }

    // ------------------------------------------------------------------ x10 time acceleration (port control)
    /// <summary>The port's own control "TimeScaleX10" (default key X): one press sets the game speed to x10, the next press returns to x1. It is a real script control in the groups
    /// of the pages (land, fight, sea from the 1st and 3rd person, map), so that it shows up on the key binding page and is saved with the other options.</summary>
    public const string SpeedControl = "TimeScaleX10";
    static readonly string[] SpeedGroups = { "PrimaryLand", "FightModeControls", "Sailing1Pers", "Sailing3Pers", "WorldMapControls" };

    public static void EnsureSpeedControl(long frame)
    {
        if (it == null || frame % 20 != 9 || !it.Funcs.ContainsKey("CI_CreateAndSetControls")) return;
        if (!it.Globals.TryGetValue("objControlsState", out var st) || st.Val.Attr is not { } root) return;
        if (root.Find("map.controls.ICancel", false) == null || root.Find("map.controls." + SpeedControl, false) != null) return;      // the table is not built yet / already there
        it.CallTop("CI_CreateAndSetControls", V.Str(SpeedGroups[0]), V.Str(SpeedControl), V.Int(0x58), V.Int(0), V.Int(1));        // 0x58 = VK_X
        for (int g = 1; g < SpeedGroups.Length; g++) it.CallTop("MapControlToGroup", V.Str(SpeedControl), V.Str(SpeedGroups[g]));
        if (Log) GD.Print("[controls] x10 control registered");
    }

    /// <summary>Does what the original "+" handler (seadogs.c, TimeScaleFaster) does for its top step: TimeScaleCounter 36 = x10 (the limit with the map enter locked; on the world map
    /// the original caps the counter at 8 = x3), the perk TimeSpeed marks the accelerated time, the log shows the factor; the second press goes back to x1.</summary>
    public static void ToggleSpeed10()
    {
        if (it == null || !it.Globals.TryGetValue("TimeScaleCounter", out var counter)) return;
        bool onMap = it.Entities.Any(e => !e.Deleted && e.Class.Equals("worldmap", StringComparison.OrdinalIgnoreCase));
        int fast = onMap ? 8 : 36;
        int cur = (int)Conv.ToFloat(counter.Val);
        int next = cur >= fast ? 0 : fast;
        counter.Val = V.Int(next);
        float scale = 1f + next * 0.25f;
        it.CallTop("Log_SetStringToLog", V.Str("x" + Conv.FloatToConcat(scale)));
        if (next == 0)
        {
            if (Conv.ToInt(it.CallTop("IsPerkIntoList", V.Str("TimeSpeed"))) != 0) { it.CallTop("SetTimeScale", V.Float(1f)); it.CallTop("DelPerkFromActiveList", V.Str("TimeSpeed")); }
        }
        else
        {
            it.CallTop("SetTimeScale", V.Float(scale));
            if (Conv.ToInt(it.CallTop("IsPerkIntoList", V.Str("TimeSpeed"))) == 0) it.CallTop("AddPerkToActiveList", V.Str("TimeSpeed"));
        }
    }

    /// <summary>
    /// The key caption pictures: the script gives the keys without a cap picture all the image "s" (a blank cap). Every few frames the host writes a private character for
    /// them into objControlsState.key_codes.*.img (the script rebuilds the table when the defaults are restored), which the key column draws with a caption.
    /// </summary>
    public static void PatchKeyImages(long frame)
    {
        if (it == null || frame % 20 != 3 || !it.Globals.TryGetValue("objControlsState", out var st) || st.Val.Attr is not { } root) return;
        foreach (var (name, (ch, _)) in KeyGlyphs.Captions)
            if (root.Find("key_codes." + name + ".img", false) is { } img && img.Value == "s") img.Value = ch.ToString();
    }

    // ------------------------------------------------------------------ controls of earlier port versions
    /// <summary>
    /// Saved games made by an earlier port build carry that build's "Port_*" duplicate controls (modern WASD, arrow-key camera, ...) inside the script's control state, so
    /// the options pages listed them next to the original ones. Only the original controls exist now: remove every Port_* node from the state and unbind it in the table.
    /// </summary>
    public static void PurgePortControls(long frame)
    {
        if (it == null || frame % 20 != 3) return;
        if (!it.Globals.TryGetValue("objControlsState", out var st) || st.Val.Attr is not { } root) return;
        Purge(root);
        foreach (var c in T.All.Where(c => c.Name.StartsWith("Port_", StringComparison.Ordinal)).ToList())
            T.Delete(T.Find(c.Name));
    }

    static void Purge(Attr a)
    {
        foreach (var k in a.Children.Where(k => k.Name.StartsWith("Port_", StringComparison.Ordinal)).Select(k => k.Name).ToList()) a.Remove(k);
        foreach (var k in a.Children.ToList()) Purge(k);
    }
}
