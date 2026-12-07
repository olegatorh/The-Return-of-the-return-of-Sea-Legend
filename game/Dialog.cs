using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The engine's "dialog" class. The script owns the content: it writes the NPC's line to Dialog.Text and the player's answers to
/// Dialog.Links.l1, l2, ... (each with a .go node name). The engine shows them; clicking an answer stores Dialog.CurrentNode = go
/// and raises the "DialogEvent" event, which makes the script run ProcessDialogEvent for the new node.
/// </summary>
public partial class DialogView : Control
{
    readonly Interp it;
    public readonly Entity Ent;
    readonly Label nameLabel = new();
    readonly RichTextLabel text = new();
    readonly VBoxContainer links = new();
    string signature = "";
    DialogFrame frame = null!;
    DialogHead head = null!;
    Control blocker = null!;
    const float LineH = 26f;
    // the text column; the original's 35 / 570 in the 640 x 480 dialog. vanilla+: the original frame runs over the whole visible width, so the span of the frame
    // and the text column follow the window's aspect
    float TextX = 35f, TextW = 570f, spanL = -39f, spanR = 678f;
    /// <summary>Size of the window (settings.ini [ui] DialogScale, 0.6 .. 1, env SEADOGS_DIALOGSCALE). The top part (head, name plank) shrinks towards the top edge,
    /// the window body (text, answers) towards the bottom edge; both still span the whole width, so the layout of the original stays and only gets thinner.</summary>
    public static float WideScale = 0.7f;
    public static void LoadUiSettings(IniFile.Section? ui)
    {
        string? sc = System.Environment.GetEnvironmentVariable("SEADOGS_DIALOGSCALE") ?? ui?.Get("DialogScale");
        if (float.TryParse(sc?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f)) WideScale = Math.Clamp(f, 0.6f, 1f);
    }
    // the top part (frame top, head, name) and the body (frame strips, text, answers, mouse blocker), each scaled towards its own screen edge
    Control topPart = null!, bodyPart = null!;
    DialogFrame frameTop = null!;
    HeadOverlay headOverlay = null!;
    float appliedScale = 1f;

    /// <summary>The frame runs from the left to the right edge of the visible area (dialog units; the original span is -39 .. 678), scaled by WideScale.</summary>
    void UpdateSpan()
    {
        var ex = UiLayout.Extra(this);
        float s = WideScale;
        float vl = -40f - ex.X, vr = 680f + ex.X;
        float l = vl - 1f, r = vl + (vr - vl) / s + 1f;
        if (Math.Abs(l - spanL) < 0.5f && Math.Abs(r - spanR) < 0.5f && Math.Abs(s - appliedScale) < 0.001f) return;
        spanL = l; spanR = r; appliedScale = s;
        // scale about the top left / bottom left corner of the visible area (dialog units: the view sits at 40, 30 of the 720 x 540 canvas)
        topPart.PivotOffset = new Vector2(vl, -30f - ex.Y); topPart.Scale = new Vector2(s, s);
        bodyPart.PivotOffset = new Vector2(vl, 510f + ex.Y); bodyPart.Scale = new Vector2(s, s);
        float dx = l + 39f;
        TextX = 35f + dx; TextW = 570f + (r - l - 717f);
        head.Position = new Vector2(31f + dx, 28f);
        nameLabel.Position = new Vector2(168f + dx, 26f);
        frame.SetSpan(l, r, TextX, TextW);
        frameTop.SetSpan(l, r, TextX, TextW);
        headOverlay.QueueRedraw();          // the head bevel follows the moved head window (it was drawn once at the 4:3 place, beside the head)
        relayout = Math.Max(relayout, 1);
    }

    /// <summary>Font size: a smaller window gets a slightly larger font (by 1 / sqrt(scale)) so the text stays readable.</summary>
    static int FontSize(float baseSize) => (int)Math.Round(baseSize / Math.Sqrt(WideScale));
    const int MaxLines = 8;
    int relayout;

    public DialogView(Interp it, Entity ent)
    {
        this.it = it;
        Ent = ent;
        Name = "Dialog";
        Size = new Vector2(640, 480);
        Position = new Vector2(40, 30);
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 50;

        Build();

        // NPC greeting: dialog.c (DialogPlayGreeting) writes Dialog.greeting = CharacterRef.greeting 10 frames after the start; the original
        // DIALOG class plays that alias (INI/ALIASES/Greetings_alias.ini) as speech when the attribute is written. The Dialog object is
        // global, so a value left from the previous dialog must not play: only writes made while this dialog lives count.
        HookHead(ent);
        ent.Root.GetOrCreate("greeting").OnWrite = a =>
        {
            if (!IsInstanceValid(this) || string.IsNullOrEmpty(a.Value)) return;
            if (lastGreeting > 0) SoundView.Instance?.StopVoice(lastGreeting);          // greetings never overlap, also across two dialogs in quick succession
            greetingVoice = lastGreeting = SoundView.Instance?.PlaySpeech(a.Value!) ?? 0;
            head.SetSpeaking(greetingVoice > 0);
            GD.Print($"[dialog] greeting '{a.Value}'");
        };
    }

    void Build()
    {
        // the window of the original (legacy_dialog.cpp): the carved frame of dialog\dialog.tga with the head window at the left, the name bar on top and the text / answer
        // lines growing upwards from the bottom bar; the frame is drawn from the sprite table of the original, the head is a live 3D view.
        // vanilla+: the top part and the body are scaled each towards its own screen edge
        topPart = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(topPart);
        bodyPart = new Control { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(bodyPart);
        frameTop = new DialogFrame { MouseFilter = MouseFilterEnum.Ignore, Position = Vector2.Zero, Size = new Vector2(640, 480), ShowBehindParent = false, Part = DialogFrame.Parts.Top };
        topPart.AddChild(frameTop);
        head = new DialogHead { Position = new Vector2(31, 28) };
        topPart.AddChild(head);
        headOverlay = new HeadOverlay(frameTop);
        topPart.AddChild(headOverlay);
        frame = new DialogFrame { MouseFilter = MouseFilterEnum.Ignore, Position = Vector2.Zero, Size = new Vector2(640, 480), Part = DialogFrame.Parts.Body };
        bodyPart.AddChild(frame);
        blocker = new Control { MouseFilter = MouseFilterEnum.Stop };           // the window takes the mouse clicks (nothing behind it is clicked)
        bodyPart.AddChild(blocker);

        nameLabel.Position = new Vector2(168, 26);
        nameLabel.AddThemeColorOverride("font_color", new Color(1f, 0.86f, 0.45f));
        nameLabel.AddThemeColorOverride("font_outline_color", new Color(0.05f, 0.03f, 0.0f));
        nameLabel.AddThemeConstantOverride("outline_size", 3);
        nameLabel.AddThemeFontSizeOverride("font_size", FontSize(19));
        topPart.AddChild(nameLabel);

        text.Position = new Vector2(TextX, 300);
        text.Size = new Vector2(TextW, 84);
        text.BbcodeEnabled = false;
        text.ScrollActive = true;
        text.AddThemeFontSizeOverride("normal_font_size", FontSize(15));
        text.AddThemeColorOverride("default_color", Colors.White);
        bodyPart.AddChild(text);

        links.Position = new Vector2(TextX, 378);
        links.Size = new Vector2(TextW, 86);
        links.AddThemeConstantOverride("separation", 0);
        bodyPart.AddChild(links);
    }

    int greetingVoice;
    static int lastGreeting;

    void HookHead(Entity ent)
    {
        // Dialog.headModel is written by the script right after the entity is created (dialog.c StartDialogMain), Dialog.mood by quests that change the face
        var hm = ent.Root.GetOrCreate("headModel");
        hm.OnWrite = a => { if (IsInstanceValid(this)) head.SetHead(a.Value); };
        head.SetHead(hm.Value);
        var md = ent.Root.GetOrCreate("mood");
        md.OnWrite = a => { if (IsInstanceValid(this)) head.SetMood(a.Value); };
        head.SetMood(md.Value);
    }

    public override void _ExitTree()
    {
        if (Ent.Root.Get("greeting") is { } g) g.OnWrite = null;
        if (Ent.Root.Get("headModel") is { } hm) hm.OnWrite = null;
        if (Ent.Root.Get("mood") is { } md) md.OnWrite = null;
        if (greetingVoice > 0 && greetingVoice == lastGreeting) { SoundView.Instance?.StopVoice(greetingVoice); lastGreeting = 0; }          // the voice ends with the dialog window
    }

    static string Display(string s) => s.Replace("\\n", "\n");

    /// <summary>Test aid (env SEADOGS_LANGLOG=1): every shown dialog line / answer is logged and tagged RU (Russian-only letters) or EN (Latin words, no Cyrillic) when it looks untranslated.</summary>
    public static readonly bool LangLog = System.Environment.GetEnvironmentVariable("SEADOGS_LANGLOG") == "1";
    public static string Suspect(string s)
    {
        string body = s.Contains(": ") ? s[(s.IndexOf(": ", StringComparison.Ordinal) + 2)..] : s;
        bool cyr = false; int latinWords = 0;
        foreach (var w in System.Text.RegularExpressions.Regex.Matches(body, @"[A-Za-z]{3,}")) latinWords++;
        foreach (char ch in body) if (ch >= 'Ѐ' && ch <= 'ӿ') { cyr = true; break; }
        if (body.IndexOfAny(new[] { 'ы', 'э', 'ъ', 'ё', 'Ы', 'Э', 'Ъ', 'Ё' }) >= 0) return "RU";
        if (!cyr && latinWords >= 2) return "EN";
        return "";
    }
    public static void LogShown(string kind, string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return;
        string sus = Suspect(s);
        GD.Print($"[lang] {kind}{(sus != "" ? " " + sus : "")}: {s.Replace("\n", " ")}");
    }

    string Speaker()
    {
        var chr = it.Globals.TryGetValue("CharacterRef", out var s) ? s.Val.Attr : null;
        if (chr == null) return "";
        string n = chr.Get("name")?.Value ?? "", l = chr.Get("lastname")?.Value ?? "";
        return (n + " " + l).Trim();
    }

    public override void _Process(double delta)
    {
        Position = new Vector2(40, 30) + UiLayout.Extra(this);
        UpdateSpan();
        if (greetingVoice > 0 && !(SoundView.Instance?.VoiceAlive(greetingVoice) ?? false)) { greetingVoice = 0; head.SetSpeaking(false); }          // the voice ended: the head idles again
        Process2(delta);
    }

    /// <summary>
    /// legacy_dialog.cpp: the text starts at y = 445 - lines * 26, the answers end at y = 450, and the blue body of the window is as many 26 px strips as the text and the
    /// answers need ((text + answers) / 26, one more with answers) growing upwards from the bottom bar; at most eight.
    /// </summary>
    void Relayout()
    {
        var font = text.GetThemeDefaultFont();
        foreach (var c in links.GetChildren()) if (c is Button b) b.CustomMinimumSize = new Vector2(TextW, 20);
        float linksH = 0f;
        foreach (var c in links.GetChildren()) if (c is Control ctl) linksH += Math.Max(20f, ctl.GetCombinedMinimumSize().Y);
        text.Size = new Vector2(TextW, text.Size.Y);
        float textMax = Math.Max(LineH, MaxLines * LineH - linksH - (linksH > 0 ? LineH : 0f) - 4f);
        float textH = Math.Min(Math.Max(font.GetHeight(FontSize(15)), text.GetContentHeight()), textMax);
        int tl = (int)Math.Floor((textH + linksH) / LineH) + (linksH > 0 ? 1 : 0);
        tl = Math.Clamp(tl, 0, MaxLines);
        frame.Set(tl, linksH > 0, linksH);
        float top = 445f - tl * LineH;
        text.Position = new Vector2(TextX, top); text.Size = new Vector2(TextW, textH);
        links.Position = new Vector2(TextX, 450f - linksH); links.Size = new Vector2(TextW, linksH);
        float bTop = 425f - tl * LineH;
        blocker.Position = new Vector2(spanL, bTop); blocker.Size = new Vector2(spanR - spanL, 518f - bTop);
    }

    void Process2(double delta)
    {
        if (relayout > 0) { relayout--; Relayout(); }
        // the script rewrites Dialog.Text / Dialog.Links when it handles a node: rebuild the view whenever they change
        string t = Ent.Root.Get("Text")?.Value ?? "";
        var ls = Ent.Root.Get("Links");
        var all = ls == null ? new List<(string text, string go)>() : ls.Children.Select(c => (text: c.Value ?? "", go: c.Get("go")?.Value ?? "")).ToList();
        // answers that a mod moved elsewhere are not shown (the rest are numbered again); shown[k] = index of the k-th shown answer in Dialog.Links
        shown = Enumerable.Range(0, all.Count).Where(i => !SeaView.HidesDialogAnswer(all[i].go)).ToList();
        var items = shown.Select(i => all[i]).ToList();
        string sig = t + "|" + string.Join("|", items.Select(i => i.text + ">" + i.go));
        if (sig == signature) return;
        signature = sig;

        for (int i = 0; i < items.Count; i++)
            if (string.IsNullOrWhiteSpace(items[i].text)) GD.Print($"[dialog] EMPTY answer {i + 1} (go='{items[i].go}') in node '{Ent.Root.Get("CurrentNode")?.Value}' of {Speaker()}");
        if (LangLog)
        {
            LogShown("line", Speaker() + ": " + t);
            foreach (var it2 in items) LogShown("answer", it2.text);
        }
        nameLabel.Text = Speaker().ToUpperInvariant();
        text.Text = Display(t);
        foreach (var c in links.GetChildren()) { links.RemoveChild(c); c.QueueFree(); }       // removed at once: the selection must not count the old answers
        sel = 0;
        for (int i = 0; i < items.Count; i++)
        {
            int idx = i;
            var b = new Button
            {
                Text = $"{i + 1}. {Display(items[i].text).Replace("\n", " ")}",
                Flat = true,
                Alignment = HorizontalAlignment.Left,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(566, 20),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FocusMode = FocusModeEnum.None,
            };
            var empty = new StyleBoxEmpty();
            foreach (var s in new[] { "normal", "hover", "pressed", "focus" }) b.AddThemeStyleboxOverride(s, empty);
            b.AddThemeColorOverride("font_color", new Color(0.72f, 0.84f, 1f));
            b.AddThemeColorOverride("font_hover_color", new Color(1f, 0.85f, 0.4f));
            b.AddThemeFontSizeOverride("font_size", FontSize(14));
            b.Pressed += () => Choose(idx);
            links.AddChild(b);
        }
        PaintSelection();
        relayout = 3;
    }

    int sel;

    /// <summary>The answer chosen with the arrow keys is drawn in the highlight colour.</summary>
    void PaintSelection()
    {
        int i = 0;
        foreach (var c in links.GetChildren())
            if (c is Button b) b.AddThemeColorOverride("font_color", i++ == sel ? new Color(1f, 0.85f, 0.4f) : new Color(0.72f, 0.84f, 1f));
    }

    List<int> shown = new();

    /// <summary>The number of answers the player sees.</summary>
    public int LinkCount => shown.Count;

    /// <summary>Picks the answer with the number <paramref name="index"/> + 1 as the player sees it.</summary>
    public void Choose(int index)
    {
        var ls = Ent.Root.Get("Links");
        var link = index >= 0 && index < shown.Count ? ls?.ChildAt(shown[index]) : null;
        if (link == null) return;
        string go = link.Get("go")?.Value ?? "";
        GD.Print($"[dialog] answer {index + 1} -> node '{go}'");
        head.React(!DialogHead.IsNegative(go));
        Ent.Root.GetOrCreate("CurrentNode").Value = go;
        it.FireEvent("DialogEvent");
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        int n = LinkCount;
        if (k.PhysicalKeycode >= Key.Key1 && k.PhysicalKeycode <= Key.Key9)
        {
            Choose((int)(k.PhysicalKeycode - Key.Key1));
            GetViewport().SetInputAsHandled();
        }
        else if (n > 0 && k.PhysicalKeycode is Key.Up or Key.W) { sel = (sel + n - 1) % n; PaintSelection(); GetViewport().SetInputAsHandled(); }
        else if (n > 0 && k.PhysicalKeycode is Key.Down or Key.S) { sel = (sel + 1) % n; PaintSelection(); GetViewport().SetInputAsHandled(); }
        else if (n > 0 && k.PhysicalKeycode is Key.Enter or Key.KpEnter or Key.Space)            // the original DlgAction (Space) picks the highlighted answer
        {
            Choose(Math.Clamp(sel, 0, n - 1));
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>The window's carved frame, drawn from the sprite table of legacy_dialog.cpp (SPRITE_DATA; positions in the 640 x 480 dialog, rectangles in pixels of dialog.tga 1024 x 256).</summary>
    public sealed partial class DialogFrame : Control
    {
        static readonly Rect2 Left = R(-39, -39, 169, 216), LeftUv = U(0, 0, 208, 255), Top = R(169, -39, 678, 79), TopUv = U(208, 0, 757, 118), Bottom = R(-39, 451, 678, 518), BottomUv = U(209, 189, 1023, 255);
        static readonly Rect2 Line = R(-39, 425, 678, 451), LineUv = U(209, 155, 1023, 186), Cap = R(-39, 425, 678, 451), CapUv = U(209, 119, 1023, 156), Divider = R(35, 445, 605, 462), DividerUv = U(209, 94, 602, 116);
        static Rect2 R(float l, float t, float r, float b) => new(l, t, r - l, b - t);
        static Rect2 U(float l, float t, float r, float b) => new(l, t, r - l, b - t);
        Texture2D? tex;
        int lines; bool divider; float linksH;
        public Rect2 HeadTopDst = R(29, 25, 147, 37), HeadTopUv = U(904, 91, 1023, 103), HeadBotDst = R(29, 173, 146, 185), HeadBotUv = U(904, 105, 1023, 116);

        // the frame's span over the visible width (dialog units) and the text column the divider follows
        float spanL = -39f, spanR = 678f, divX = 35f, divW = 570f;
        /// <summary>Which sprites this frame draws: the top part (head column, name plank) or the window body (strips, divider); each is scaled towards its own screen edge.</summary>
        public enum Parts { Top, Body }
        public Parts Part = Parts.Top;
        public void SetSpan(float l, float r, float textX, float textW)
        {
            spanL = l; spanR = r; divX = textX; divW = textW;
            float dx = l + 39f;
            HeadTopDst = R(29 + dx, 25, 147 + dx, 37); HeadBotDst = R(29 + dx, 173, 146 + dx, 185);
            QueueRedraw();
        }

        public void Set(int tl, bool withDivider, float links)
        {
            if (tl == lines && withDivider == divider && Math.Abs(links - linksH) < 0.5f) return;
            lines = tl; divider = withDivider; linksH = links; QueueRedraw();
        }

        public Texture2D? Tex => tex ??= GameAssets.Texture("dialog\\dialog.tga");

        public override void _Draw()
        {
            var t = Tex;
            if (t == null) { DrawRect(new Rect2(0, 425 - lines * LineH, 640, 56 + lines * LineH), new Color(0.03f, 0.06f, 0.16f, 0.9f)); return; }
            DrawWide(t);
        }

        // vanilla+: the sprites of the original over the whole visible width instead of the 4:3 cut. The strips of the window body (blue lines, their cap, the carved bottom) keep their left and right
        // ends (atlas x 209..300 and 930..1023, the gold frame corners and the wood beside them); between them the blue strips are stretched (the brush lines run
        // sideways) and the carved wood is repeated, every second copy mirrored (stretched carving looks smeared). The top plank keeps its name bar and is continued with
// its plain wood (atlas x 650..890).
        const float EndL = 91f, EndR = 93f;               // atlas pixels of the strip ends
        static readonly float StripK = 717f / 814f;       // dialog units per atlas pixel of the body strips (the original maps 814 px onto 717 units)

        void Strip3(Texture2D t, Rect2 dst, Rect2 uv, bool tileMiddle)
        {
            float l = EndL * StripK, r = EndR * StripK;
            DrawTextureRectRegion(t, new Rect2(dst.Position.X, dst.Position.Y, l, dst.Size.Y), new Rect2(uv.Position.X, uv.Position.Y, EndL, uv.Size.Y));
            DrawTextureRectRegion(t, new Rect2(dst.End.X - r, dst.Position.Y, r, dst.Size.Y), new Rect2(uv.End.X - EndR, uv.Position.Y, EndR, uv.Size.Y));
            var mid = new Rect2(dst.Position.X + l, dst.Position.Y, dst.Size.X - l - r, dst.Size.Y);
            var muv = new Rect2(uv.Position.X + EndL, uv.Position.Y, uv.Size.X - EndL - EndR, uv.Size.Y);
            if (!tileMiddle) { DrawTextureRectRegion(t, mid, muv); return; }
            Repeat(t, mid, muv, StripK);
        }

        /// <summary>Repeats an atlas piece along dst; every second copy is mirrored so the carving runs on across the joins (no seam).</summary>
        void Repeat(Texture2D t, Rect2 dst, Rect2 uv, float k)
        {
            float tw = uv.Size.X * k;
            int n = 0;
            for (float x = dst.Position.X; x < dst.End.X - 0.01f; x += tw, n++)
            {
                float w = Mathf.Min(tw, dst.End.X - x);
                bool flip = (n & 1) == 1;
                // a mirrored copy starts at its right end in the atlas: a cut copy keeps the part next to the previous copy
                var src = flip ? new Rect2(uv.End.X - w / k, uv.Position.Y, w / k, uv.Size.Y) : new Rect2(uv.Position, new Vector2(w / k, uv.Size.Y));
                var r = new Rect2(x, dst.Position.Y, w, dst.Size.Y);
                if (flip) DrawSetTransform(new Vector2(2f * x + w, 0f), 0f, new Vector2(-1f, 1f));
                DrawTextureRectRegion(t, r, src);
                if (flip) DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
        }

        void DrawWide(Texture2D t)
        {
            float dx = spanL + 39f;
            if (Part != Parts.Body)
            {
                DrawTextureRectRegion(t, new Rect2(Left.Position.X + dx, Left.Position.Y, Left.Size.X, Left.Size.Y), LeftUv);
                // the top plank: the original piece with the name bar, then its plain wood repeated to the right edge
                var top = new Rect2(Top.Position.X + dx, Top.Position.Y, Top.Size.X, Top.Size.Y);
                DrawTextureRectRegion(t, top, TopUv);
                float k = Top.Size.X / TopUv.Size.X;
                // plain plank x 650..890 (further right the atlas holds the small gold box and the arrow buttons)
                if (spanR > top.End.X) Repeat(t, new Rect2(top.End.X, top.Position.Y, spanR - top.End.X, top.Size.Y), new Rect2(650f, TopUv.Position.Y, 240f, TopUv.Size.Y), k);
                DrawTextureRectRegion(t, HeadTopDst, HeadTopUv); DrawTextureRectRegion(t, HeadBotDst, HeadBotUv);
            }
            if (Part == Parts.Top) return;
            float wspan = spanR - spanL;
            Strip3(t, new Rect2(spanL, Bottom.Position.Y, wspan, Bottom.Size.Y), BottomUv, true);
            for (int i = 0; i < lines; i++) Strip3(t, new Rect2(spanL, Line.Position.Y - LineH * i, wspan, Line.Size.Y), LineUv, false);
            Strip3(t, new Rect2(spanL, Cap.Position.Y - LineH * lines, wspan, Cap.Size.Y), CapUv, false);
            if (divider) DrawTextureRectRegion(t, new Rect2(divX, Divider.Position.Y - linksH, divW, Divider.Size.Y), DividerUv);
        }
    }

    /// <summary>The bevel of the head window (the first two sprites of the table) drawn over the 3D head, as the original draws it last.</summary>
    sealed partial class HeadOverlay : Control
    {
        readonly DialogFrame f;
        public HeadOverlay(DialogFrame frame) { f = frame; MouseFilter = MouseFilterEnum.Ignore; Size = new Vector2(640, 480); }
        public override void _Draw()
        {
            var t = f.Tex;
            if (t == null) return;
            DrawTextureRectRegion(t, f.HeadTopDst, f.HeadTopUv); DrawTextureRectRegion(t, f.HeadBotDst, f.HeadBotUv);
        }
    }
}
