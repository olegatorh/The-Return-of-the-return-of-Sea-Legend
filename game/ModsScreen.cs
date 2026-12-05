using System;
using System.Linq;
using Godot;

namespace SeaDogs;

/// <summary>
/// The "Mods" page of the game menu: every mod of port/mods with its name and a switch (on / off). The button sits in the main menu (XInterface adds it to mainmenu.ini in memory,
/// see <see cref="MainMenuPatch"/>); the choice is kept in saves/mods_state.ini (<see cref="Mods.SetEnabled"/>) and applies at the next start of the game, because mods load their scripts
/// and engine modules at start. Esc / the close button return to the menu.
/// </summary>
public partial class ModsScreen : CanvasLayer
{
    public static bool IsOpen { get; private set; }
    static readonly bool ToggleHook = System.Environment.GetEnvironmentVariable("SEADOGS_MODSCREEN_TOGGLE") != null;

    Label restart = null!;
    Button close = null!;

    public static void Open(Node from)
    {
        if (IsOpen) return;
        var s = new ModsScreen();
        from.GetTree().Root.AddChild(s);
    }

    public override void _Ready()
    {
        IsOpen = true;
        Layer = 100;
        var dim = new ColorRect { Color = new Color(0f, 0f, 0f, 0.72f), MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        dim.AddChild(center);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760f, 0f) };
        var sb = new StyleBoxFlat { BgColor = new Color(0.08f, 0.07f, 0.06f, 0.96f), BorderColor = new Color(0.75f, 0.6f, 0.3f), CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6 };
        sb.SetBorderWidthAll(2); sb.SetContentMarginAll(18);
        panel.AddThemeStyleboxOverride("panel", sb);
        center.AddChild(panel);
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 10);
        panel.AddChild(v);

        var title = new Label { Text = "Моди", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 30);
        title.AddThemeColorOverride("font_color", new Color(1f, 0.82f, 0.35f));
        v.AddChild(title);

        var mods = Mods.All.ToList();
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0f, 330f), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 12);
        scroll.AddChild(list);
        v.AddChild(scroll);
        if (mods.Count == 0)
            list.AddChild(new Label { Text = "У папці mods немає жодного мода. Шаблон: mods/_example (див. docs/MODDING.md)." });
        CheckButton? first = null;
        foreach (var m in mods)
        {
            var row = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 2);
            var head = new HBoxContainer();
            var tg = new CheckButton { Text = m.Name, ButtonPressed = m.Enabled, Disabled = m.Locked || m.Errors.Count > 0, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Name = "toggle_" + m.Id };
            tg.AddThemeFontSizeOverride("font_size", 20);
            var state = new Label { Text = StateText(m), CustomMinimumSize = new Vector2(120f, 0f), HorizontalAlignment = HorizontalAlignment.Right };
            state.AddThemeColorOverride("font_color", m.Enabled ? new Color(0.55f, 0.9f, 0.5f) : new Color(0.7f, 0.7f, 0.7f));
            tg.Toggled += on => { Mods.SetEnabled(m, on); state.Text = StateText(m); state.AddThemeColorOverride("font_color", on ? new Color(0.55f, 0.9f, 0.5f) : new Color(0.7f, 0.7f, 0.7f)); Refresh(); GD.Print($"[modscreen] {m.Id} -> {(on ? "on" : "off")}, saved (restart needed: {m.Enabled != m.LoadedEnabled})"); };
            head.AddChild(tg); head.AddChild(state);
            row.AddChild(head);
            string info = string.Join(" · ", new[] { m.Version.Length > 0 ? "v" + m.Version : "", m.Author, m.Id }.Where(x => x.Length > 0));
            var sub = new Label { Text = info, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            sub.AddThemeFontSizeOverride("font_size", 13); sub.AddThemeColorOverride("font_color", new Color(0.6f, 0.6f, 0.6f));
            sub.Position = Vector2.Zero;
            row.AddChild(Indent(sub));
            if (m.Description.Length > 0)
            {
                var d = new Label { Text = m.Description, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(660f, 0f) };
                d.AddThemeFontSizeOverride("font_size", 14); d.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));
                row.AddChild(Indent(d));
            }
            foreach (var e in m.Errors) row.AddChild(Indent(Note("Не завантажується: " + e, new Color(1f, 0.4f, 0.35f))));
            foreach (var w in m.Warnings) row.AddChild(Indent(Note("Зауваження: " + w, new Color(0.95f, 0.75f, 0.35f))));
            if (m.Locked) row.AddChild(Indent(Note("Вмикання задано налаштуванням запуску (settings.ini / змінна середовища): вимикач не діє.", new Color(0.95f, 0.75f, 0.35f))));
            list.AddChild(row);
            first ??= tg.Disabled ? null : tg;
        }

        restart = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        restart.AddThemeColorOverride("font_color", new Color(1f, 0.82f, 0.35f));
        v.AddChild(restart);
        close = new Button { Text = "Закрити", CustomMinimumSize = new Vector2(0f, 36f), Name = "close" };
        close.Pressed += Close;
        v.AddChild(close);
        Refresh();
        (first as Control ?? close).GrabFocus();
        GD.Print($"[modscreen] opened: {mods.Count} mods ({string.Join(", ", mods.Select(m => m.Id + (m.Enabled ? "+" : "-")))})");
        if (ToggleHook && System.Environment.GetEnvironmentVariable("SEADOGS_MODSCREEN_TOGGLE") is { Length: > 0 } id
            && FindChild("toggle_" + id, true, false) is CheckButton hook)
            hook.ButtonPressed = !hook.ButtonPressed;
    }

    static string StateText(ModInfo m) => m.Errors.Count > 0 ? "помилка" : m.Enabled ? "Увімкнено" : "Вимкнено";

    static Label Note(string text, Color c)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(660f, 0f) };
        l.AddThemeFontSizeOverride("font_size", 13); l.AddThemeColorOverride("font_color", c);
        return l;
    }

    static Control Indent(Control c)
    {
        var m = new MarginContainer();
        m.AddThemeConstantOverride("margin_left", 56);
        m.AddChild(c);
        return m;
    }

    void Refresh()
    {
        bool changed = Mods.All.Any(m => m.Enabled != m.LoadedEnabled);
        restart.Text = changed ? "Зміни набудуть чинності після перезапуску гри." : "";
        restart.Visible = changed;
    }

    void Close()
    {
        IsOpen = false;
        QueueFree();
    }

    public override void _ExitTree() => IsOpen = false;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Close(); }
    }
}

/// <summary>The "Mods" button of the main menu: the original mainmenu.ini has no such node, so it is added to the loaded ini in memory (the game files stay untouched).</summary>
public static class MainMenuPatch
{
    public const string Node = "B_MODS", Event = "ModsPress";

    public static void Apply(IniFile ini)
    {
        if (ini.Get("MAIN") is not { } main || ini.Get("B_OPTIONS") == null || ini.Get(Node) != null) return;
        // the buttons are 40 high with a 40 pitch: Options 290, Mods 330, Credits 370, Quit 420
        void Move(string name, string pos) { if (ini.Get(name) is { } s) { s.Lines.RemoveAll(l => l.Key.Equals("position", StringComparison.OrdinalIgnoreCase)); s.Lines.Add(("position", pos)); } }
        Move("B_CREDITS", "220,370,430,400");
        Move("B_QUIT", "220,420,430,450");
        var sec = new IniFile.Section(Node);
        sec.Lines.Add(("bBreakCommand", ""));
        sec.Lines.Add(("command", "deactivate,event:BreakExit"));
        sec.Lines.Add(("command", "activate,event:" + Event));
        sec.Lines.Add(("command", "click,event:" + Event));
        sec.Lines.Add(("command", "upstep,select:B_OPTIONS"));
        sec.Lines.Add(("command", "downstep,select:B_CREDITS"));
        sec.Lines.Add(("position", "220,330,430,360"));
        sec.Lines.Add(("string", "Mods"));
        ini.Sections[Node] = sec;
        int at = main.Lines.FindIndex(l => l.Value.EndsWith(",B_OPTIONS", StringComparison.OrdinalIgnoreCase));
        main.Lines.Insert(at < 0 ? main.Lines.Count : at + 1, ("item", "TEXTBUTTON," + Node));
    }
}
