using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>The presets of the mod ship_cosmetics (hull paint, sail colour, flag); the value is what is written to the ship attribute ("" = the original look).</summary>
public static class ShipLooks
{
    public static readonly (string name, string value)[] Hulls =
    {
        ("Без фарби (оригінал)", ""), ("Чорний", "70,70,78"), ("Червоний", "205,95,80"), ("Синій", "95,135,215"),
        ("Білий", "240,236,222"), ("Зелений", "100,170,110"), ("Жовтий", "235,200,100"), ("Бордовий", "150,60,70"),
    };
    public static readonly (string name, string value)[] Sails =
    {
        ("Без змін (оригінал)", ""), ("Чорні", "60,60,66"), ("Червоні", "215,85,75"), ("Сині", "100,140,220"),
        ("Жовті", "240,205,95"), ("Зелені", "120,185,120"), ("Кремові", "235,220,185"),
    };
    // the atlas flagall.tga: 8 tiles of one row; 6 and 7 are empty
    public static readonly (string name, string value)[] Flags =
    {
        ("За державою (оригінал)", ""), ("Англія", "1"), ("Франція", "2"), ("Іспанія", "4"), ("Голландія", "0"), ("Піратський (чорний)", "5"), ("Червоний прапор (без пощади)", "3"),
    };

    public static Color? ParseColor(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var p = v.Split(',');
        if (p.Length != 3 || !int.TryParse(p[0], out int r) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int b)) return null;
        return new Color(Math.Clamp(r, 0, 255) / 255f, Math.Clamp(g, 0, 255) / 255f, Math.Clamp(b, 0, 255) / 255f);
    }
}

/// <summary>
/// The "Cosmetics" entry of the shipyard screen. The original shipyard.ini has no such node, so a button is added to the loaded ini in memory (the game files stay untouched),
/// exactly like the Mods button of the main menu (<see cref="MainMenuPatch"/>): it sits under the four buttons of the ship menu (buy, repair, sell, change captain), appears with them
/// (XView mirrors SET_NODE_USING / SET_SELECTABLE of CHANGE_CAPTAIN) and opens <see cref="ShipCosmeticsPage"/> for the ship that is selected in the fleet strip.
/// Only while the mod ship_cosmetics is on.
/// </summary>
public static class ShipyardPatch
{
    public const string Node = "COSMETICS_BUTTON", Event = "CosmeticsPress", Anchor = "CHANGE_CAPTAIN";
    public static readonly string[] MenuButtons = { "BUY_BUTTON", "REPAIR_BUTTON", "SELLSHIP_BUTTON", "CHANGE_CAPTAIN" };

    public static void Apply(IniFile ini)
    {
        if (ini.Get("MAIN") is not { } main || ini.Get(Anchor) == null || ini.Get(Node) != null) return;
        var sec = new IniFile.Section(Node);
        sec.Lines.Add(("bNotUse", ""));
        sec.Lines.Add(("bBreakCommand", "1"));
        sec.Lines.Add(("command", "activate,event:" + Event));
        sec.Lines.Add(("command", "click,event:" + Event));
        sec.Lines.Add(("command", "deactivate,select:SHIPSLIST"));
        sec.Lines.Add(("position", "168,398,472,430"));       // the four buttons have a 48 pitch from y 206: this is the fifth
        sec.Lines.Add(("string", "Косметика корабля"));
        ini.Sections[Node] = sec;
        int at = main.Lines.FindIndex(l => l.Value.EndsWith(",TEXTBUTTON," + Anchor, StringComparison.OrdinalIgnoreCase) || l.Value.EndsWith("," + Anchor, StringComparison.OrdinalIgnoreCase));
        main.Lines.Insert(at < 0 ? main.Lines.Count : at + 1, ("item", "TEXTBUTTON," + Node));
    }

    /// <summary>The character whose ship is selected in the fleet strip of the shipyard (script variable nCurFourNum), or null when the slot is empty.</summary>
    public static Attr? ViewedChar(Interp it)
    {
        if (!it.Globals.TryGetValue("nCurFourNum", out var cur) || !it.Globals.TryGetValue("Characters", out var chars) || chars.Arr == null || chars.Arr.Length == 0) return null;
        if (chars.Arr[0].Val.Attr is not { } mc) return null;
        int cn = Conv.ToInt(it.CallTop("GetCompanionIndex", V.A(mc), V.Int(cur.Val.I)));
        if (cn < 0 || cn >= chars.Arr.Length || chars.Arr[cn].Val.Attr is not { } chr) return null;
        string t = chr.Find("Ship.Type", false)?.Value ?? "";
        return int.TryParse(t, out int ty) && ty >= 0 && ty < 1000 ? chr : null;      // 1000 = SHIP_NOTUSED
    }
}

/// <summary>
/// The cosmetics page of the shipyard (mod ship_cosmetics): hull paint, sail colour and flag of the ship that is selected in the yard, with a turning 3D model of that ship as the live preview.
/// A choice is written at once to the ship's attributes Ship.modHull / Ship.modSails / Ship.modFlag (saved with the game, read by the sea module when it builds the ship).
/// Drawn in the colours of the game's own screens (blue panel, gold frame, white outlined text); Esc / "Готово" close it.
/// </summary>
public partial class ShipCosmeticsPage : Control
{
    public static bool IsOpen { get; private set; }
    static readonly Color Gold = new(1f, 0.82f, 0.35f), Frame = new(0.75f, 0.6f, 0.3f);

    readonly Attr chr;
    readonly Action onClose;
    ShipPreviewModel? preview;
    Node3D? pivot;
    float yaw = 0.6f;
    bool dragging;
    readonly Dictionary<string, Label> captions = new();
    readonly Dictionary<string, List<(Button b, string value)>> rows = new();
    static readonly (string field, string caption, string tag)[] Fields = { ("modHull", "Корпус", "HULL"), ("modSails", "Вітрила", "SAILS"), ("modFlag", "Прапор", "FLAG") };

    public ShipCosmeticsPage(Attr chr, Action onClose)
    {
        this.chr = chr; this.onClose = onClose;
        Name = "ShipCosmeticsPage";
    }

    string Cur(string field) => chr.Find("Ship." + field, false)?.Value ?? "";

    static (string name, string value)[] Presets(string field) => field == "modHull" ? ShipLooks.Hulls : field == "modSails" ? ShipLooks.Sails : ShipLooks.Flags;

    public override void _Ready()
    {
        IsOpen = true;
        ZIndex = 50;
        Position = Vector2.Zero; Size = new Vector2(640, 480);
        MouseFilter = MouseFilterEnum.Ignore;
        var panel = new Panel { Position = new Vector2(20, 46), Size = new Vector2(600, 420), MouseFilter = MouseFilterEnum.Stop, Name = "COS_PANEL" };
        var sb = new StyleBoxFlat { BgColor = new Color(0.03f, 0.06f, 0.26f, 1f), BorderColor = Frame };
        sb.SetBorderWidthAll(2);
        panel.AddThemeStyleboxOverride("panel", sb);
        AddChild(panel);

        panel.AddChild(Text("Косметика корабля", 0, 8, 600, 30, Gold, 28, true));
        string shipName = chr.Find("Ship.Name", false)?.Value ?? chr.Find("Ship.name", false)?.Value ?? "";
        string cap = chr.Find("Ship.Type", false)?.Value is { } tv && int.TryParse(tv, out int ti) ? TypeName(ti) : "";
        panel.AddChild(Text($"{shipName}{(shipName.Length > 0 && cap.Length > 0 ? "  ·  " : "")}{cap}", 0, 44, 600, 22, Colors.White, 16, true));

        // ---- live preview: the ship model in its own 3D world, turning (mouse drag turns it by hand)
        var frame = new Panel { Position = new Vector2(16, 78), Size = new Vector2(250, 290), MouseFilter = MouseFilterEnum.Ignore };
        var fsb = new StyleBoxFlat { BgColor = new Color(0.02f, 0.04f, 0.16f, 1f), BorderColor = Frame };
        fsb.SetBorderWidthAll(1);
        frame.AddThemeStyleboxOverride("panel", fsb);
        panel.AddChild(frame);
        BuildPreview(panel);
        panel.AddChild(Text("Тягніть мишею, щоб обертати", 16, 372, 250, 18, new Color(0.75f, 0.75f, 0.8f), 12, true));

        // ---- the three choices
        float y = 78;
        foreach (var (field, caption, tag) in Fields)
        {
            panel.AddChild(Text(caption, 284, y, 300, 24, Gold, 20, false));
            var items = Presets(field);
            var list = new List<(Button, string)>();
            bool flag = field == "modFlag";
            float bw = flag ? 38 : 32, bh = flag ? 28 : 32, gap = 4;
            for (int i = 0; i < items.Length; i++)
            {
                var b = Swatch(field, items[i].value, flag, i == 0);
                b.Name = $"COS_{tag}_{i}";
                b.Position = new Vector2(284 + i * (bw + gap), y + 28);
                b.Size = new Vector2(bw, bh);
                int idx = i;
                b.Pressed += () => Choose(field, items[idx].value);
                b.MouseEntered += () => captions[field].Text = items[idx].name;
                b.MouseExited += () => ShowCaption(field);
                b.FocusEntered += () => captions[field].Text = items[idx].name;
                b.FocusExited += () => ShowCaption(field);
                panel.AddChild(b);
                list.Add((b, items[i].value));
            }
            rows[field] = list;
            var lab = Text("", 284, y + 28 + bh + 4, 300, 20, Colors.White, 15, false);
            captions[field] = lab;
            panel.AddChild(lab);
            y += 98;
        }

        var reset = MakeButton("Скинути все", 284, 372, 140, 32, "COS_RESET");
        reset.Pressed += () => { foreach (var (f, _, _) in Fields) Choose(f, ""); };
        panel.AddChild(reset);
        var ok = MakeButton("Готово", 444, 372, 140, 32, "COS_OK");
        ok.Pressed += Close;
        panel.AddChild(ok);
        foreach (var (f, _, _) in Fields) { Refresh(f); ShowCaption(f); }
        (rows["modHull"].FirstOrDefault(r => r.value == Cur("modHull")).b ?? ok).GrabFocus();
        GD.Print($"[cosmetics] page opened for {chr.Find("id", false)?.Value}: hull '{Cur("modHull")}', sails '{Cur("modSails")}', flag '{Cur("modFlag")}', preview {(preview != null ? "yes" : "no")}");
    }

    string TypeName(int ti)
    {
        // the class title of the ship type as the yard shows it ("LuggerVML" ...): the model name of ShipsTypes[Ship.Type]
        return SeaView.Current?.ShipTypeName(ti) ?? "";
    }

    void BuildPreview(Control host)
    {
        preview = SeaView.Current?.BuildShipPreview(chr);
        const int W = 500, H = 580;
        var vp = new SubViewport { Size = new Vector2I(W, H), OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        host.AddChild(vp);
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.07f, 0.13f, 0.34f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.75f, 0.78f, 0.85f), AmbientLightEnergy = 0.8f };
        vp.AddChild(new WorldEnvironment { Environment = env });
        vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-48f, -35f, 0f), LightEnergy = 1.1f });
        var rect = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, Texture = vp.GetTexture(), Position = new Vector2(17, 79), Size = new Vector2(248, 288), ClipContents = true, MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.Drag, Name = "COS_PREVIEW" };
        rect.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) dragging = mb.Pressed;
            else if (e is InputEventMouseMotion mm && dragging) yaw += mm.Relative.X * 0.012f;
        };
        host.AddChild(rect);
        if (preview == null)
        {
            host.AddChild(Text("Модель корабля недоступна", 17, 200, 248, 24, new Color(0.8f, 0.8f, 0.85f), 14, true));
            return;
        }
        pivot = new Node3D();
        vp.AddChild(pivot);
        pivot.AddChild(preview.Root);
        // centre the model on the pivot and back the camera off until the whole ship (hull, masts, sails) is in the picture
        Aabb box = default; bool any = false;
        foreach (var mi in preview.Root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh == null) continue;
            var b = preview.Root.GlobalTransform.AffineInverse() * mi.GlobalTransform * mi.GetAabb();
            box = any ? box.Merge(b) : b; any = true;
        }
        if (!any) return;
        var c = box.GetCenter();
        preview.Root.Position = -c;
        float radius = Math.Max(4f, box.Size.Length() * 0.5f);
        var cam = new Camera3D { Fov = 32f, Far = 2000f, Near = 0.5f, Current = true };
        float dist = radius / MathF.Sin(Mathf.DegToRad(cam.Fov * 0.5f)) * 1.0f;
        cam.Position = new Vector3(0f, radius * 0.22f, dist);
        vp.AddChild(cam);
        cam.LookAt(Vector3.Zero, Vector3.Up);
    }

    public override void _Process(double delta)
    {
        if (pivot == null) return;
        if (!dragging) yaw += (float)delta * 0.45f;
        pivot.Rotation = new Vector3(0f, yaw, 0f);
    }

    static Button Swatch(string field, string value, bool flag, bool original)
    {
        var b = new Button { Flat = false, FocusMode = FocusModeEnum.All, ClipText = true };
        if (flag)
        {
            // the thumbnail is the tile of the atlas flagall.tga; "original" shows the tile of the ship's own nation
            var tex = GameAssets.Texture("flagall.tga") ?? GameAssets.Texture("ships\\flagall.tga");
            int tile = int.TryParse(value, out var t) ? t : 5;
            if (tex != null)
            {
                float tw = tex.GetWidth() / 8f;
                var at = new AtlasTexture { Atlas = tex, Region = new Rect2(tile * tw, 0, tw, tex.GetHeight()) };
                b.AddChild(new TextureRect { Texture = at, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(3, 3), Size = new Vector2(32, 22) });
            }
        }
        if (original)
        {
            b.Text = "×"; b.AddThemeFontSizeOverride("font_size", 20);
            b.AddThemeColorOverride("font_color", Colors.White); b.AddThemeColorOverride("font_hover_color", Gold); b.AddThemeColorOverride("font_focus_color", Gold);
        }
        return b;
    }

    void Refresh(string field)
    {
        string cur = Cur(field);
        foreach (var (b, value) in rows[field])
        {
            bool sel = value == cur;
            Color? col = field == "modFlag" ? null : ShipLooks.ParseColor(value);
            Color bg = col ?? new Color(0.12f, 0.16f, 0.38f);
            StyleBoxFlat Style(Color border, int w) { var s = new StyleBoxFlat { BgColor = bg, BorderColor = border }; s.SetBorderWidthAll(w); return s; }
            b.AddThemeStyleboxOverride("normal", Style(sel ? Gold : new Color(0.1f, 0.1f, 0.15f), sel ? 3 : 1));
            b.AddThemeStyleboxOverride("hover", Style(Colors.White, 2));
            b.AddThemeStyleboxOverride("pressed", Style(Gold, 3));
            b.AddThemeStyleboxOverride("focus", Style(Colors.White, 2));
        }
    }

    void ShowCaption(string field)
    {
        string cur = Cur(field);
        var items = Presets(field);
        string name = items.FirstOrDefault(i => i.value == cur).name ?? (cur.Length > 0 ? cur : items[0].name);
        captions[field].Text = name;
    }

    void Choose(string field, string value)
    {
        chr.Find("Ship." + field, true)!.Value = value;
        preview?.Reapply();
        Refresh(field); ShowCaption(field);
        GD.Print($"[cosmetics] {chr.Find("id", false)?.Value}: {field} = '{value}'");
    }

    /// <summary>Test hook of the interface scenarios: press a control of the page by name (COS_HULL_2, COS_FLAG_3, COS_OK ...).</summary>
    public Control? Control(string name) => FindChild(name, true, false) as Control;

    void Close()
    {
        IsOpen = false;
        preview = null;
        GD.Print($"[cosmetics] page closed: hull '{Cur("modHull")}', sails '{Cur("modSails")}', flag '{Cur("modFlag")}'");
        QueueFree();
        onClose();
    }

    public override void _ExitTree() => IsOpen = false;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); Close(); }
    }

    static Label Text(string text, float x, float y, float w, float h, Color color, int size, bool center)
    {
        var l = new Label { Text = text, Position = new Vector2(x, y), Size = new Vector2(w, h), HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left, MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", size >= 20 ? 4 : 2);
        l.AddThemeFontSizeOverride("font_size", size);
        return l;
    }

    /// <summary>A text button in the look of the interface's TEXTBUTTON nodes (flat, white, gold under the cursor), on a dark plate with a gold frame so that it reads as a button.</summary>
    static Button MakeButton(string text, float x, float y, float w, float h, string name)
    {
        var b = new Button { Text = text, Position = new Vector2(x, y), Size = new Vector2(w, h), Name = name, FocusMode = FocusModeEnum.All };
        StyleBoxFlat Plate(Color border) { var s = new StyleBoxFlat { BgColor = new Color(0.05f, 0.09f, 0.34f), BorderColor = border }; s.SetBorderWidthAll(1); return s; }
        b.AddThemeStyleboxOverride("normal", Plate(Frame));
        b.AddThemeStyleboxOverride("hover", Plate(Gold));
        b.AddThemeStyleboxOverride("pressed", Plate(Gold));
        b.AddThemeStyleboxOverride("focus", Plate(Gold));
        b.AddThemeColorOverride("font_color", Colors.White);
        b.AddThemeColorOverride("font_hover_color", Gold);
        b.AddThemeColorOverride("font_focus_color", Gold);
        b.AddThemeColorOverride("font_pressed_color", Gold);
        b.AddThemeColorOverride("font_outline_color", Colors.Black);
        b.AddThemeConstantOverride("outline_size", 4);
        b.AddThemeFontSizeOverride("font_size", 20);
        return b;
    }
}
