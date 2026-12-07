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
        // muted pigments of the age (ochre, red lead, indigo, verdigris, tar): a shade over the planks, never a flat neon or pure black
        ("Без фарби (оригінал)", ""), ("Смолений борт", "88,76,66"), ("Червона вохра", "170,92,70"), ("Морський синій", "72,98,138"),
        ("Слонова кістка", "222,212,186"), ("Мохово-зелений", "98,122,86"), ("Жовта вохра", "205,170,100"), ("Бордо", "122,60,64"),
    };
    public static readonly (string name, string value)[] Sails =
    {
        // cloth of the age: undyed flax, bleached canvas, ochre, faded red, indigo, moss, grey, tarred
        ("Без змін (оригінал)", ""), ("Небілений льон", "228,210,172"), ("Біле полотно", "246,242,230"), ("Вохристі", "214,176,118"),
        ("Вицвілі червоні", "192,98,82"), ("Індиго", "98,124,172"), ("Мохові", "128,152,108"), ("Смолені", "92,86,80"),
    };
    // the atlas flagall.tga: 8 tiles of one row; 6 and 7 are empty
    public static readonly (string name, string value)[] Flags =
    {
        ("За державою (оригінал)", ""), ("Англія", "1"), ("Франція", "2"), ("Іспанія", "4"), ("Голландія", "0"), ("Піратський (чорний)", "5"), ("Червоний прапор (без пощади)", "3"),
    };

    // the cloth patterns of the original sail dialog ("I'd like to change the sails": BattleInterface.c procGetSailTextureData): default, plain white, 16 pirate emblems (parus_pirate0..15), each also torn (parus_pirate_torn0..15).
    // The choice is kept where the script reads it: Characters[0].Viper_SailsType ("plain" | "plain_white" | "black" | "torn") and Viper_SailsNum; it applies to the whole squadron.
    public static readonly string[] Emblems =
    {
        "Генрі Евері", "Джека Рекгема", "Одноокого Джека", "Берегового Братства", "Веселий Роджер", "Роджер з банданою", "Чорний Барт", "Чорна Борода",
        "Томас Тью", "Стід Бонет", "Річард Уорлі", "Чорний Барт 2", "Емануель Вінн", "Час Джейка", "Здобич Джейка", "Власний знак",
    };
    // value: "" default, "white", "e<n>" emblem n (torn or not is a separate switch of the page)
    public static readonly (string name, string value)[] Patterns =
        new[] { ("Стандартні (оригінал)", ""), ("Прості білі", "white") }.Concat(Emblems.Select((n, i) => (n, "e" + i))).ToArray();

    /// <summary>The attributes of a ship the mod keeps (Ship.&lt;name&gt;): colours of the hull as a whole and of its zones, of the masts and yards, of the sails, the flag tile and the waterline.</summary>
    public static readonly string[] Attrs = { "modHull", "modHullLow", "modHullTop", "modRail", "modMasts", "modYards", "modSails", "modFlag", "modWL", "modDeck", "modGuns", "modPorts" };

    /// <summary>The parts of the "Paint" tab: tag of the controls, ship attribute, caption, a hint line.</summary>
    public static readonly (string tag, string attr, string caption, string hint)[] Parts =
    {
        ("HULL", "modHull", "Корпус (весь)", "Фарбує все, що нижче не задано окремо"),
        ("LOW", "modHullLow", "Підводна частина", "Нижче ватерлінії"),
        ("TOP", "modHullTop", "Борти", "Від ватерлінії до планшира"),
        ("RAIL", "modRail", "Планшир", "Верхня смуга борту"),
        ("MAST", "modMasts", "Щогли", "Щогли й бушприт"),
        ("YARD", "modYards", "Реї", "Без окремого кольору реї мають колір щогл"),
        ("SAILS", "modSails", "Вітрила", "Колір тканини"),
        ("DECK", "modDeck", "Палуба", "Відтінок дощок палуби (текстура лишається)"),
        ("GUNS", "modGuns", "Гармати", "Відтінок стволів і лафетів"),
        ("PORTS", "modPorts", "Віконця", "Рами гарматних портів у борту"),
    };

    public static readonly (string name, string value)[] LowPresets =
    {
        ("Без фарби (оригінал)", ""), ("Смола", "84,74,66"), ("Мідна обшивка", "205,132,96"), ("Мідянка", "100,152,136"), ("Бордо", "122,60,64"), ("Темно-синій", "70,92,128"), ("Охра", "190,150,95"), ("Світла сосна", "212,182,140"),
    };
    public static readonly (string name, string value)[] WoodPresets =
    {
        ("Без змін (оригінал)", ""), ("Темний дуб", "112,82,58"), ("Горіх", "150,108,70"), ("Світла сосна", "214,178,130"), ("Вибілене сіллю", "220,208,188"), ("Смолені", "86,72,62"), ("Червоне дерево", "158,84,64"), ("Оливкове", "118,120,84"),
    };
    // the deck, the guns and the gun ports keep the texture of the model (planks, brass, wear) and get a shade over it (the value multiplies the original colours)
    public static readonly (string name, string value)[] DeckPresets =
    {
        ("Без змін (оригінал)", ""), ("Темний дуб", "150,122,98"), ("Горіх", "190,150,112"), ("Світла сосна", "255,236,205"), ("Вибілена сіллю", "232,226,214"), ("Смолена", "120,98,80"), ("Червоне дерево", "225,150,120"), ("Сіра від моря", "190,192,190"),
    };
    public static readonly (string name, string value)[] GunPresets =
    {
        ("Без змін (оригінал)", ""), ("Чорне залізо", "92,92,96"), ("Темна бронза", "170,140,100"), ("Червона мідь", "240,160,130"), ("Начищена латунь", "255,226,150"), ("Сіре олово", "176,182,188"), ("Зелена патина", "130,180,160"), ("Воронована сталь", "100,110,128"),
    };
    public static readonly (string name, string value)[] PortPresets =
    {
        ("Без змін (оригінал)", ""), ("Червоні", "215,92,76"), ("Білі", "255,250,240"), ("Чорні", "78,76,76"), ("Сині", "96,130,190"), ("Жовта вохра", "232,190,110"), ("Зелені", "112,160,110"), ("Темний дуб", "140,112,88"),
    };

    public static (string name, string value)[] PresetsFor(string attr) => attr switch
    {
        "modHullLow" => LowPresets, "modMasts" or "modYards" => WoodPresets, "modDeck" => DeckPresets, "modGuns" => GunPresets, "modPorts" => PortPresets, "modSails" => Sails, "modFlag" => Flags, "modWL" => Array.Empty<(string, string)>(), _ => Hulls,
    };

    /// <summary>Waterline as a fraction of the side height (the attribute is a percent, 10..60, default 38 = the model origin).</summary>
    public static float WaterLine(string? v) => (int.TryParse(v, out int p) ? Math.Clamp(p, 10, 60) : 38) / 100f;

    /// <summary>"r,g,b" with components 0..382 (the colour of the paint; above 255 = lighter than the levelled texture).</summary>
    public static Color? ParseColor(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var p = v.Split(',');
        if (p.Length != 3 || !int.TryParse(p[0], out int r) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int b)) return null;
        return new Color(Math.Clamp(r, 0, 382) / 255f, Math.Clamp(g, 0, 382) / 255f, Math.Clamp(b, 0, 382) / 255f);
    }

    /// <summary>The colour as hue (0..360), saturation (0..1) and brightness v (0..1.5, the largest component); linear sliders edit these.</summary>
    public static void ToHsv(Color c, out float h, out float s, out float v)
    {
        v = Math.Max(c.R, Math.Max(c.G, c.B));
        float mn = Math.Min(c.R, Math.Min(c.G, c.B));
        s = v <= 0f ? 0f : (v - mn) / v;
        if (v <= 0f || v - mn < 1e-5f) { h = 0f; return; }
        float d = v - mn;
        h = v == c.R ? (c.G - c.B) / d : v == c.G ? 2f + (c.B - c.R) / d : 4f + (c.R - c.G) / d;
        h = (h * 60f + 360f) % 360f;
    }

    public static string FromHsv(float h, float s, float v)
    {
        var c = Color.FromHsv(h / 360f, Math.Clamp(s, 0f, 1f), 1f);
        int R(float x) => Math.Clamp((int)MathF.Round(x * v * 255f), 0, 382);
        return $"{R(c.R)},{R(c.G)},{R(c.B)}";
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
/// The cosmetics page of the shipyard (mod ship_cosmetics), two tabs, with a turning 3D model of the ship that is selected in the yard as the live preview.
/// Tab "Фарба": a part of the ship (whole hull, below the waterline, sides, rail, masts, yards, sails), the preset swatches of that part and three linear sliders
/// (hue, saturation, brightness) that pick any shade; the waterline slider moves the border between the underwater part and the sides. Tab "Вітрила й прапор": the cloth pattern and the flag.
/// A choice is written at once to the ship's attributes (<see cref="ShipLooks.Attrs"/>, saved with the game, read by the sea module when it builds the ship).
/// Drawn in the colours of the game's own screens (blue panel, gold frame, white outlined text); Esc / "Готово" close it.
/// </summary>
public partial class ShipCosmeticsPage : Control
{
    public static bool IsOpen { get; private set; }
    static readonly Color Gold = new(1f, 0.82f, 0.35f), Frame = new(0.75f, 0.6f, 0.3f), Grey = new(0.75f, 0.75f, 0.8f);

    readonly Attr chr;
    readonly Action onClose;
    ShipPreviewModel? preview;
    Node3D? pivot;
    float yaw = 0.6f;
    bool dragging;
    readonly Dictionary<string, Label> captions = new();
    readonly Dictionary<string, List<(Button b, string value)>> rows = new();      // by attribute (or "pattern")
    static readonly (string field, string caption, string tag)[] EmblemFields = { ("pattern", "Малюнок вітрил", "PAT"), ("modFlag", "Прапор", "FLAG") };
    bool torn;                  // the emblem is chosen torn (parus_pirate_torn<n>)
    Button? tornButton;
    Control paintTab = null!, emblemTab = null!;
    Button tabPaint = null!, tabEmblem = null!;
    int part;                   // the selected part of the Paint tab (index of ShipLooks.Parts)
    readonly List<Button> partButtons = new();
    Label partCaption = null!, partHint = null!, colorCaption = null!;
    ColorRect chip = null!;
    HSlider sH = null!, sS = null!, sV = null!, sW = null!;
    Label vH = null!, vS = null!, vV = null!, vW = null!, lW = null!;
    bool settingSliders;

    // ---- price: every part that is painted differently than when the page was opened costs its share of the ship's unit price (going back to the original is free)
    readonly Func<int> money;                       // gold of the player
    readonly Func<int, bool> pay;                   // takes the gold (the yard master gets it), false when it cannot
    readonly int unit;                              // gold per part unit of this ship (by its class), already multiplied by the mod's PriceScale
    readonly Dictionary<string, string> orig = new();
    string origType = "", origNum = ""; bool origTorn;
    Label priceLabel = null!;
    Button okButton = null!;
    static readonly Dictionary<string, float> Weight = new()
    {
        ["modHull"] = 1.5f, ["modHullLow"] = 1f, ["modHullTop"] = 1f, ["modRail"] = 0.5f, ["modMasts"] = 1f, ["modYards"] = 0.5f, ["modSails"] = 1.5f,
        ["modDeck"] = 1f, ["modGuns"] = 1f, ["modPorts"] = 0.5f, ["modFlag"] = 0.5f, ["modWL"] = 0.5f, ["pattern"] = 1f,
    };

    public ShipCosmeticsPage(Attr chr, Action onClose, Func<int>? money = null, Func<int, bool>? pay = null, int unit = 0)
    {
        this.chr = chr; this.onClose = onClose;
        this.money = money ?? (() => int.MaxValue); this.pay = pay ?? (_ => true); this.unit = unit;
        Name = "ShipCosmeticsPage";
        foreach (var a in ShipLooks.Attrs) orig[a] = chr.Find("Ship." + a, false)?.Value ?? "";
        origType = Player?.Find("Viper_SailsType", false)?.Value ?? ""; origNum = Player?.Find("Viper_SailsNum", false)?.Value ?? "";
    }

    /// <summary>Gold for the changes made since the page was opened (0 for none, or when the mod's PriceScale is 0).</summary>
    public int Price()
    {
        float sum = 0;
        foreach (var a in ShipLooks.Attrs)
            if (Cur(a) is { Length: > 0 } now && now != orig[a] && Weight.TryGetValue(a, out float w)) sum += w;
        string pat = Cur("pattern");
        if (pat.Length > 0 && (origType != (Player?.Find("Viper_SailsType", false)?.Value ?? "") || origNum != (Player?.Find("Viper_SailsNum", false)?.Value ?? ""))) sum += Weight["pattern"];
        return (int)Math.Round(sum * unit);
    }

    void UpdatePrice()
    {
        if (priceLabel == null) return;
        int p = Price(), have = money();
        priceLabel.Text = p == 0 ? "Без змін: безкоштовно" : $"Вартість: {Fmt(p)}  (у вас {Fmt(have)})";
        priceLabel.AddThemeColorOverride("font_color", p > have ? new Color(1f, 0.45f, 0.4f) : Gold);
        okButton.Text = p > 0 ? "Оплатити" : "Готово";
    }

    static string Fmt(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');

    /// <summary>Back to the look the ship had when the page was opened (Esc without paying).</summary>
    void Revert()
    {
        foreach (var a in ShipLooks.Attrs) chr.Find("Ship." + a, true)!.Value = orig[a];
        if (Player is { } pc) { pc.Find("Viper_SailsType", true)!.Value = origType; pc.Find("Viper_SailsNum", true)!.Value = origNum; }
    }

    void Pay()
    {
        int p = Price();
        if (p > 0 && p > money()) { UpdatePrice(); priceLabel.Text = $"Не вистачає золота: потрібно {Fmt(p)}"; GD.Print($"[cosmetics] not enough gold: {p} needed, {money()} on hand"); return; }
        if (p > 0 && !pay(p)) return;
        GD.Print($"[cosmetics] paid {p} gold");
        Close(false);
    }

    Attr? Player => SeaView.Current?.PlayerChar;
    string PartAttr => ShipLooks.Parts[part].attr;

    string Cur(string field)
    {
        if (field != "pattern") return chr.Find("Ship." + field, false)?.Value ?? "";
        string type = Player?.Find("Viper_SailsType", false)?.Value ?? "";
        return type == "plain_white" ? "white" : type is "black" or "torn" ? "e" + (int)Conv.ParseFloatPrefix(Player?.Find("Viper_SailsNum", false)?.Value ?? "0") : "";
    }

    static (string name, string value)[] Presets(string field) => field == "pattern" ? ShipLooks.Patterns : ShipLooks.PresetsFor(field);

    public override void _Ready()
    {
        IsOpen = true;
        ZIndex = 50;
        Position = Vector2.Zero; Size = new Vector2(640, 480);
        MouseFilter = MouseFilterEnum.Ignore;
        var panel = new Panel { Position = new Vector2(20, 46), Size = new Vector2(600, 432), MouseFilter = MouseFilterEnum.Stop, Name = "COS_PANEL" };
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
        panel.AddChild(Text("Тягніть мишею, щоб обертати", 16, 372, 250, 18, Grey, 12, true));

        // ---- tabs
        tabPaint = MakeButton("Фарба", 284, 78, 146, 28, "COS_TAB_PAINT"); tabPaint.AddThemeFontSizeOverride("font_size", 16);
        tabEmblem = MakeButton("Вітрила й прапор", 438, 78, 146, 28, "COS_TAB_EMBLEM"); tabEmblem.AddThemeFontSizeOverride("font_size", 16);
        tabPaint.Pressed += () => ShowTab(true);
        tabEmblem.Pressed += () => ShowTab(false);
        panel.AddChild(tabPaint); panel.AddChild(tabEmblem);
        paintTab = new Control { Name = "COS_PAINT", MouseFilter = MouseFilterEnum.Ignore, Size = new Vector2(600, 420) };
        emblemTab = new Control { Name = "COS_EMBLEM", MouseFilter = MouseFilterEnum.Ignore, Size = new Vector2(600, 420) };
        panel.AddChild(paintTab); panel.AddChild(emblemTab);

        BuildPaintTab();
        BuildEmblemTab(panel);

        var reset = MakeButton("Скинути все", 284, 376, 140, 32, "COS_RESET");
        reset.Pressed += ResetAll;
        panel.AddChild(reset);
        var ok = MakeButton("Готово", 444, 376, 140, 32, "COS_OK");
        ok.Pressed += Pay;
        panel.AddChild(ok); okButton = ok;
        priceLabel = Text("", 284, 410, 300, 16, Gold, 13, true); panel.AddChild(priceLabel);
        ShowTab(true);
        SelectPart(0);
        foreach (var (f, _, _) in EmblemFields) { Refresh(f); ShowCaption(f); }
        (rows["modHull"].FirstOrDefault(r => r.value == Cur("modHull")).b ?? ok).GrabFocus();
        UpdatePrice();
        GD.Print($"[cosmetics] price unit {unit}");
        GD.Print($"[cosmetics] page opened for {chr.Find("id", false)?.Value}: {Describe()}, preview {(preview != null ? "yes" : "no")}");
    }

    string Describe() => string.Join(", ", ShipLooks.Attrs.Select(a => $"{a} '{Cur(a)}'")) + $", pattern '{Cur("pattern")}'{(torn ? " torn" : "")}";

    void ShowTab(bool paint)
    {
        paintTab.Visible = paint; emblemTab.Visible = !paint;
        foreach (var (b, on) in new[] { (tabPaint, paint), (tabEmblem, !paint) })
        {
            var st = new StyleBoxFlat { BgColor = on ? new Color(0.16f, 0.2f, 0.5f) : new Color(0.05f, 0.09f, 0.34f), BorderColor = on ? Gold : Frame };
            st.SetBorderWidthAll(on ? 2 : 1);
            b.AddThemeStyleboxOverride("normal", st);
        }
    }

    // ------------------------------------------------------------------ the Paint tab
    void BuildPaintTab()
    {
        partCaption = Text("", 284, 112, 300, 22, Gold, 17, false); paintTab.AddChild(partCaption);
        for (int i = 0; i < ShipLooks.Parts.Length; i++)
        {
            var (tag, _, pc, _) = ShipLooks.Parts[i];
            var b = MakeButton(pc.Split(' ')[0] is "Підводна" ? "Низ" : pc.Split(' ')[0] is "Планшир" ? "Планш." : pc.Split(' ')[0], 284 + i % 5 * 61, 136 + i / 5 * 29, 58, 26, "COS_PART_" + tag);
            b.AddThemeFontSizeOverride("font_size", 12); b.AddThemeConstantOverride("outline_size", 2); b.ClipText = true;
            int idx = i;
            b.Pressed += () => SelectPart(idx);
            paintTab.AddChild(b); partButtons.Add(b);
        }
        partHint = Text("", 284, 194, 300, 16, Grey, 12, false); paintTab.AddChild(partHint);
        colorCaption = Text("", 284, 212, 270, 20, Gold, 15, false); paintTab.AddChild(colorCaption);
        chip = new ColorRect { Position = new Vector2(562, 214), Size = new Vector2(22, 16), MouseFilter = MouseFilterEnum.Ignore, Name = "COS_CHIP" }; paintTab.AddChild(chip);
        // the swatches of every part (only the ones of the selected part are shown)
        foreach (var (tag, attr, _, _) in ShipLooks.Parts)
        {
            var items = Presets(attr);
            var list = new List<(Button, string)>();
            for (int i = 0; i < items.Length; i++)
            {
                var b = Swatch("modHull", items[i].value, false, i == 0);
                b.Name = $"COS_{tag}_{i}";
                b.Position = new Vector2(284 + i * 37, 234); b.Size = new Vector2(33, 30);
                int idx = i; string a = attr;
                b.Pressed += () => Choose(a, items[idx].value);
                b.MouseEntered += () => ShowColorCaption(a, items[idx].name);
                b.MouseExited += () => ShowColorCaption(a);
                b.FocusEntered += () => ShowColorCaption(a, items[idx].name);
                b.FocusExited += () => ShowColorCaption(a);
                paintTab.AddChild(b);
                list.Add((b, items[i].value));
            }
            rows[attr] = list;
        }
        // linear sliders: any shade (hue / saturation / brightness; brightness above 100 lightens the original texture)
        (sH, vH) = Slider("Відтінок", 0, 360, 272, "COS_H", () => OnSlider());
        (sS, vS) = Slider("Насиченість", 0, 100, 298, "COS_S", () => OnSlider());
        (sV, vV) = Slider("Яскравість", 0, 150, 324, "COS_V", () => OnSlider());
        (sW, vW) = Slider("Ватерлінія", 10, 60, 350, "COS_WL", () => OnWaterLine());
        lW = sW.GetMeta("label").As<Label>();
    }

    (HSlider, Label) Slider(string caption, double min, double max, float y, string name, Action changed)
    {
        var l = Text(caption, 284, y, 84, 22, Colors.White, 14, false); paintTab.AddChild(l);
        var sl = new HSlider { MinValue = min, MaxValue = max, Step = 1, Position = new Vector2(370, y + 1), Size = new Vector2(176, 22), Name = name, FocusMode = FocusModeEnum.All };
        var track = new StyleBoxFlat { BgColor = new Color(0.1f, 0.14f, 0.42f), BorderColor = Frame, ContentMarginTop = 3, ContentMarginBottom = 3 }; track.SetBorderWidthAll(1);
        var fill = new StyleBoxFlat { BgColor = new Color(0.55f, 0.43f, 0.18f), ContentMarginTop = 3, ContentMarginBottom = 3 };
        var fillHi = new StyleBoxFlat { BgColor = Gold, ContentMarginTop = 3, ContentMarginBottom = 3 };
        sl.AddThemeStyleboxOverride("slider", track); sl.AddThemeStyleboxOverride("grabber_area", fill); sl.AddThemeStyleboxOverride("grabber_area_highlight", fillHi);
        sl.ValueChanged += _ => { if (!settingSliders) changed(); };
        paintTab.AddChild(sl);
        var v = Text("", 550, y, 40, 22, Colors.White, 14, false); paintTab.AddChild(v);
        sl.SetMeta("label", l);
        return (sl, v);
    }

    void SelectPart(int i)
    {
        part = i;
        var (tag, attr, caption, hint) = ShipLooks.Parts[i];
        partCaption.Text = "Частина: " + caption;
        partHint.Text = hint;
        for (int k = 0; k < partButtons.Count; k++)
        {
            var st = new StyleBoxFlat { BgColor = k == i ? new Color(0.16f, 0.2f, 0.5f) : new Color(0.05f, 0.09f, 0.34f), BorderColor = k == i ? Gold : Frame };
            st.SetBorderWidthAll(k == i ? 2 : 1);
            partButtons[k].AddThemeStyleboxOverride("normal", st);
        }
        foreach (var (a, list) in rows) if (a != "pattern" && a != "modFlag") foreach (var (b, _) in list) b.Visible = a == attr;
        bool hull = attr is "modHull" or "modHullLow" or "modHullTop" or "modRail";
        sW.Visible = vW.Visible = lW.Visible = hull;
        LoadSliders();
        Refresh(attr); ShowColorCaption(attr);
    }

    /// <summary>The sliders show the colour of the selected part (neutral = the texture as it is when nothing is set).</summary>
    void LoadSliders()
    {
        settingSliders = true;
        var c = ShipLooks.ParseColor(Cur(PartAttr));
        float h = 0, s = 0, v = 1;
        if (c is { } cc) ShipLooks.ToHsv(cc, out h, out s, out v);
        sH.Value = h; sS.Value = s * 100; sV.Value = v * 100;
        sW.Value = ShipLooks.WaterLine(Cur("modWL")) * 100;
        settingSliders = false;
        UpdateValueLabels();
    }

    void UpdateValueLabels()
    {
        vH.Text = ((int)sH.Value).ToString(); vS.Text = ((int)sS.Value) + "%"; vV.Text = ((int)sV.Value) + "%"; vW.Text = ((int)sW.Value) + "%";
    }

    void OnSlider()
    {
        UpdateValueLabels();
        Choose(PartAttr, ShipLooks.FromHsv((float)sH.Value, (float)sS.Value / 100f, (float)sV.Value / 100f), fromSlider: true);
    }

    void OnWaterLine()
    {
        UpdateValueLabels();
        chr.Find("Ship.modWL", true)!.Value = ((int)sW.Value).ToString();
        preview?.Reapply();
        GD.Print($"[cosmetics] {chr.Find("id", false)?.Value}: modWL = '{(int)sW.Value}'");
    }

    void ShowColorCaption(string attr, string? hover = null)
    {
        string cur = Cur(attr);
        var items = Presets(attr);
        string name = hover ?? items.FirstOrDefault(i => i.value == cur).name ?? (cur.Length > 0 ? "свій відтінок (" + cur + ")" : items[0].name);
        colorCaption.Text = "Колір: " + name;
        var c = ShipLooks.ParseColor(hover != null ? items.FirstOrDefault(i => i.name == hover).value : cur);
        chip.Color = c is { } k ? new Color(Math.Min(k.R, 1f), Math.Min(k.G, 1f), Math.Min(k.B, 1f)) : new Color(0.12f, 0.16f, 0.38f);
    }

    // ------------------------------------------------------------------ the Sails & flag tab
    void BuildEmblemTab(Panel panel)
    {
        torn = (Player?.Find("Viper_SailsType", false)?.Value ?? "") == "torn";
        var tops = new Dictionary<string, float> { ["pattern"] = 114, ["modFlag"] = 232 };
        foreach (var (field, caption, tag) in EmblemFields)
        {
            float y = tops[field];
            var head = Text("", 284, y, 300, 22, Gold, 17, false);
            captions[field] = head;
            emblemTab.AddChild(head);
            var items = Presets(field);
            var list = new List<(Button, string)>();
            bool flag = field == "modFlag", pat = field == "pattern";
            float bw = flag ? 38 : 26, bh = flag ? 28 : 26, gap = 4;
            int perRow = pat ? 10 : 99;
            for (int i = 0; i < items.Length; i++)
            {
                var b = Swatch(field, items[i].value, flag, i == 0);
                b.Name = $"COS_{tag}_{i}";
                b.Position = new Vector2(284 + i % perRow * (bw + gap), y + 24 + i / perRow * (bh + gap));
                b.Size = new Vector2(bw, bh);
                int idx = i; string f = field;
                b.Pressed += () => Choose(f, items[idx].value);
                b.MouseEntered += () => ShowCaption(f, items[idx].name);
                b.MouseExited += () => ShowCaption(f);
                b.FocusEntered += () => ShowCaption(f, items[idx].name);
                b.FocusExited += () => ShowCaption(f);
                emblemTab.AddChild(b);
                list.Add((b, items[i].value));
            }
            rows[field] = list;
            if (pat)
            {
                // "torn" switch: the chosen emblem is the torn cloth (parus_pirate_torn<n>); sits at the end of the second row of the grid
                tornButton = MakeButton("Подерті", 284 + 8 * (bw + gap), y + 24 + (bw + gap), 56, 26, "COS_TORN");
                tornButton.AddThemeFontSizeOverride("font_size", 13);
                tornButton.Pressed += () => { torn = !torn; if (Cur("pattern").StartsWith('e')) Choose("pattern", Cur("pattern")); else Refresh("pattern"); };
                emblemTab.AddChild(tornButton);
                emblemTab.AddChild(Text("Малюнок вітрил діє на всю ескадру", 284, y + 24 + 2 * (bw + gap), 300, 16, Grey, 12, false));
            }
        }
    }

    void ResetAll()
    {
        torn = false;
        foreach (var a in ShipLooks.Attrs) chr.Find("Ship." + a, true)!.Value = "";
        ChoosePattern("");
        preview?.Reapply();
        foreach (var f in rows.Keys) Refresh(f);
        foreach (var (f, _, _) in EmblemFields) ShowCaption(f);
        LoadSliders(); ShowColorCaption(PartAttr);
        UpdatePrice();
        GD.Print($"[cosmetics] {chr.Find("id", false)?.Value}: reset");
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
        if (field == "pattern" && !original)
            b.AddChild(new TextureRect { Name = "tex", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(2, 2), Size = new Vector2(22, 22), Texture = PatternTexture(value, false) });
        if (original)
        {
            b.Text = "×"; b.AddThemeFontSizeOverride("font_size", 20);
            b.AddThemeColorOverride("font_color", Colors.White); b.AddThemeColorOverride("font_hover_color", Gold); b.AddThemeColorOverride("font_focus_color", Gold);
        }
        return b;
    }

    /// <summary>The thumbnail of a cloth pattern: the plain white cloth or the emblem sail (torn or whole).</summary>
    static ImageTexture? PatternTexture(string value, bool torn) =>
        value == "white" ? GameAssets.Texture("ships\\parus_common.tga")
        : value.StartsWith('e') && int.TryParse(value.AsSpan(1), out int n) ? GameAssets.Texture($"ships\\parus_pirate{(torn ? "_torn" : "")}{n}.tga") : null;

    void Refresh(string field)
    {
        string cur = Cur(field);
        if (field == "pattern" && tornButton != null)
        {
            bool emblem = cur.StartsWith('e');
            tornButton.Text = torn ? "Подерті ✓" : "Подерті";
            tornButton.Modulate = emblem || cur.Length == 0 ? Colors.White : new Color(1f, 1f, 1f, 0.6f);
            foreach (var (pb, pv) in rows[field]) if (pb.GetNodeOrNull<TextureRect>("tex") is { } tr && pv.StartsWith('e')) tr.Texture = PatternTexture(pv, torn);
        }
        foreach (var (b, value) in rows[field])
        {
            bool sel = value == cur;
            Color? col = field == "modFlag" || field == "pattern" ? null : ShipLooks.ParseColor(value);
            Color bg = col is { } k ? new Color(Math.Min(k.R, 1f), Math.Min(k.G, 1f), Math.Min(k.B, 1f)) : new Color(0.12f, 0.16f, 0.38f);
            StyleBoxFlat Style(Color border, int w) { var s = new StyleBoxFlat { BgColor = bg, BorderColor = border }; s.SetBorderWidthAll(w); return s; }
            b.AddThemeStyleboxOverride("normal", Style(sel ? Gold : new Color(0.1f, 0.1f, 0.15f), sel ? 3 : 1));
            b.AddThemeStyleboxOverride("hover", Style(Colors.White, 2));
            b.AddThemeStyleboxOverride("pressed", Style(Gold, 3));
            b.AddThemeStyleboxOverride("focus", Style(Colors.White, 2));
        }
    }

    /// <summary>The header of a row of the second tab: the title and the name of the item under the cursor (or of the chosen one).</summary>
    void ShowCaption(string field, string? hover = null)
    {
        string cur = Cur(field);
        var items = Presets(field);
        string name = hover ?? items.FirstOrDefault(i => i.value == cur).name ?? (cur.Length > 0 ? cur : items[0].name);
        if (hover == null && field == "pattern" && cur.StartsWith('e') && torn) name += " (подерті)";
        captions[field].Text = $"{EmblemFields.First(f => f.field == field).caption}: {name}";
    }

    void Choose(string field, string value, bool fromSlider = false)
    {
        if (field == "pattern") ChoosePattern(value);
        else chr.Find("Ship." + field, true)!.Value = value;
        preview?.Reapply();
        Refresh(field);
        if (field is "pattern" or "modFlag") ShowCaption(field);
        else
        {
            if (!fromSlider) LoadSliders();
            ShowColorCaption(field);
        }
        UpdatePrice();
        GD.Print($"[cosmetics] {chr.Find("id", false)?.Value}: {field} = '{value}'{(field == "pattern" && torn ? " torn" : "")}, price {Price()}");
    }

    /// <summary>The same attributes the original sail dialog sets on the player's character, so the script's procGetSailTextureData and old saves keep working.</summary>
    void ChoosePattern(string value)
    {
        if (Player is not { } pc) return;
        if (value == "") pc.Find("Viper_SailsType", true)!.Value = "plain";
        else if (value == "white") pc.Find("Viper_SailsType", true)!.Value = "plain_white";
        else if (int.TryParse(value.AsSpan(1), out int n)) { pc.Find("Viper_SailsType", true)!.Value = torn ? "torn" : "black"; pc.Find("Viper_SailsNum", true)!.Value = n.ToString(); }
    }

    /// <summary>Test hook of the interface scenarios: press a control of the page by name (COS_PART_MAST, COS_MAST_3, COS_H, COS_FLAG_3, COS_OK ...).</summary>
    public Control? Control(string name) => FindChild(name, true, false) as Control;

    void Close(bool revert = true)
    {
        if (revert) Revert();
        IsOpen = false;
        preview = null;
        GD.Print($"[cosmetics] page closed: {Describe()}");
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
