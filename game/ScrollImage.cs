using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// SCROLLIMAGE: a horizontal strip of pictures (items, ships, goods, characters...). The script fills attributes of
/// GameInterface.&lt;node&gt;: ListSize, current, ImagesGroup.t0..tN (atlas group names), pic1.. each with img1/tex1 (picture + group index),
/// str1 (caption such as "#5"), img2/tex2 (overlay picture) and arbitrary data (itemID, ...). The node keeps `current` in the same attribute tree.
/// </summary>
public partial class ScrollImageView : Control
{
    readonly Entity gi;
    readonly string node;
    readonly Action<string, string> command;     // (command, node) -> event/commands of the interface
    readonly float itemW, itemH;
    float shown;                                 // smooth scroll position (item index, fractional)
    string signature = "";
    readonly List<Control> items = new();
    TextureRect? selectBorder;
    /// <summary>ini "centerXoffset": x of the chosen picture's centre in interface units (null = the middle of the strip).</summary>
    public float? CenterX;
    /// <summary>ini "UseOneString": the caption's centre offset from the picture's centre (x) and its top from the picture's top (y); null = bottom right.</summary>
    public Vector2? TextOffset;

    /// <summary>One caption row of the strip (ini UseOneString / UseTwoString): xi_scroll_image.cpp prints it centred (or by the sign of dwXOffset) at the picture's centre + dwXOffset, strip top + dwYOffset.</summary>
    public sealed class CaptionStyle { public int Px = 20; public float X, Y; public Color Fore = Colors.White; }
    public CaptionStyle? Cap1, Cap2;
    /// <summary>Translates a string-table key (str1/str2 without a leading '#'): the original asks the string service (GetStringNum).</summary>
    public Func<string, string> Translate = k => k;

    string Caption(string s) => s.StartsWith('#') ? s.Substring(1) : Translate(s);

    void AddCaption(Control cell, string text, CaptionStyle st)
    {
        var l = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, ZIndex = 1, HorizontalAlignment = st.X > 0 ? HorizontalAlignment.Right : st.X < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center };
        int px = st.Px;
        var f = l.GetThemeDefaultFont();
        while (px > 9 && f.GetStringSize(text, HorizontalAlignment.Left, -1, px).X > itemW - 6) px--;    // PrintIntoWindow shrinks the scale to the picture width
        // a caption of several words that would get tiny (a long Ukrainian ship type under the ship picture) is set in two lines at a readable size instead;
        // its last line stays where the single line was, the first goes up over the picture
        int readable = Math.Max(11, (int)(st.Px * 0.7f));
        bool wrap = px < readable && st.X == 0 && text.Trim().Contains(' ');
        if (wrap)
        {
            px = st.Px;
            while (px > 9 && (f.GetMultilineStringSize(text, HorizontalAlignment.Center, itemW - 4, px).Y > 2.2f * f.GetHeight(px)
                || text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => f.GetStringSize(word, HorizontalAlignment.Left, -1, px).X > itemW - 4))) px--;
        }
        l.AddThemeFontSizeOverride("font_size", px);
        l.AddThemeColorOverride("font_color", st.Fore);
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 4);
        if (wrap)
        {
            float lh = f.GetHeight(px);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.VerticalAlignment = VerticalAlignment.Bottom;
            l.AddThemeConstantOverride("line_spacing", -2);
            l.Size = new Vector2(itemW - 4, 2 * lh);
            l.Position = new Vector2(2, st.Y - 4 + Math.Max(28, lh) - 2 * lh);
        }
        else
        {
            float w = itemW * 2;
            l.Size = new Vector2(w, 28);
            l.Position = new Vector2(itemW / 2 + st.X - (st.X > 0 ? w : st.X < 0 ? 0 : w / 2), st.Y - 4);
        }
        cell.AddChild(l);
    }

    public ScrollImageView(Entity gameInterface, string nodeName, float x1, float y1, float x2, float y2, float imageW, float imageH, Action<string, string> command)
    {
        gi = gameInterface; node = nodeName; this.command = command;
        itemW = imageW; itemH = imageH;
        Position = new Vector2(x1, y1);
        Size = new Vector2(x2 - x1, y2 - y1);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Pass;
        Name = nodeName;
    }

    Attr? Root => gi.Root.Find(node, false);

    public int Current
    {
        get => (int)Conv.ParseFloatPrefix(Root?.Find("current", false)?.Value);
        set { var r = Root; if (r != null) r.GetOrCreate("current").Value = value.ToString(); }
    }

    public int ListSize => (int)Conv.ParseFloatPrefix(Root?.Find("ListSize", false)?.Value);

    /// <summary>The cargo exchange list shows only the goods somebody carries (see <see cref="GoodsFilter"/>): the dimmed entries behind them are left out.</summary>
    public bool HideDimmed;
    /// <summary>With <see cref="HideDimmed"/>: an empty list is allowed (ship hold with no goods).</summary>
    public bool MayBeEmpty;

    /// <summary>The number of pictures shown and reachable (ListSize, or fewer when the dimmed tail is hidden).</summary>
    public int ShownSize
    {
        get
        {
            int n = ListSize;
            if (!HideDimmed || n <= 0) return n;
            var r = Root;
            return r == null ? n : GoodsFilter.VisibleCount(n, i => r.Find("pic" + (i + 1), false)?.Find("spec2", false)?.Value is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)), MayBeEmpty);
        }
    }

    /// <summary>How far Shift + arrow jumps (xi_scroll_image.cpp GetRightQuantity: the pictures of the visible chain): the pictures that fit the strip, at least 2.</summary>
    public int PageSize => Math.Max(2, (int)(Size.X / (itemW + 6)) - 1);

    public void Move(int delta)
    {
        int n = ShownSize;
        if (n <= 0) return;
        Current = Math.Clamp(Current + delta, 0, n - 1);
        command("select", node);
    }

    string Signature()
    {
        var r = Root;
        return r == null ? "" : $"{r.Find("ListSize", false)?.Value}|{r.Find("current", false)?.Value}|{r.Count}";
    }

    public void Refresh()
    {
        foreach (var c in items) c.QueueFree();
        items.Clear();
        selectBorder?.QueueFree(); selectBorder = null;
        var r = Root;
        if (r == null) return;
        int n = ShownSize;
        if (HideDimmed)
        {
            GD.Print($"[goods] {(MayBeEmpty ? "hold" : "transfer")} list: {n} of {ListSize} goods shown");
            if (Current > Math.Max(0, n - 1)) Current = Math.Max(0, n - 1);        // the chosen goods left the list (everything thrown away): step back onto the last shown one
        }
        for (int i = 0; i < n; i++)
        {
            var pic = r.Find("pic" + (i + 1), false);
            if (pic == null) continue;
            var cell = new Control { Size = new Vector2(itemW, itemH), MouseFilter = MouseFilterEnum.Pass };
            AddLayer(cell, r, pic, "1");
            AddLayer(cell, r, pic, "2");
            AddLayer(cell, r, pic, "3");      // store: TRADE_STATE overlays (sell / buy markers)
            AddLayer(cell, r, pic, "4");
            string? str = pic.Find("str1", false)?.Value;
            if (Cap1 != null && !string.IsNullOrEmpty(str)) AddCaption(cell, Caption(str), Cap1);     // no UseOneString in the ini: the original prints nothing
            string? str2 = pic.Find("str2", false)?.Value;
            if (Cap2 != null && !string.IsNullOrEmpty(str2)) AddCaption(cell, Caption(str2), Cap2);
            int idx = i;
            cell.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    bool again = Current == idx;
                    Current = idx;
                    command("click", node);
                    if (again) command("activate", node);       // a second click on the chosen item activates it
                }
            };
            AddChild(cell);
            items.Add(cell);
        }
        selectBorder = new TextureRect
        {
            Texture = Atlas.Get("ICONS", "select border"), Size = new Vector2(itemW, itemH),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(selectBorder);
        signature = Signature();
    }

    void AddLayer(Control cell, Attr root, Attr pic, string k)
    {
        string? img = pic.Find("img" + k, false)?.Value;
        if (string.IsNullOrEmpty(img)) return;
        int tex = (int)Conv.ParseFloatPrefix(pic.Find("tex" + k, false)?.Value);
        string? group = root.Get("ImagesGroup")?.ChildAt(tex)?.Value;
        if (string.IsNullOrEmpty(group)) return;
        Texture2D? t = Atlas.Get(group, img);
        // saves: a stored screenshot replaces the "corrupt save" picture
        string? file = pic.Find("descr", false)?.Value;
        if (k == "1" && img == "corruptsave" && !string.IsNullOrEmpty(file)) t = SaveFiles.ReadThumbnail(file) ?? t;
        if (t == null) return;
        bool shot = t is ImageTexture;                   // a save thumbnail (4:3) fills the square cell without distortion
        var tr = new TextureRect { Texture = t, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = shot ? TextureRect.StretchModeEnum.KeepAspectCovered : TextureRect.StretchModeEnum.Scale, ClipContents = shot, MouseFilter = MouseFilterEnum.Ignore };
        tr.Size = new Vector2(itemW, itemH);
        cell.AddChild(tr);
    }

    public override void _Process(double delta)
    {
        if (signature != Signature()) Refresh();
        int cur = Current;
        shown += (cur - shown) * Math.Min(1f, (float)delta * 12f);
        float cx = (CenterX is { } c ? c - Position.X : Size.X / 2) - itemW / 2;
        for (int i = 0; i < items.Count; i++)
        {
            float dx = (i - shown) * (itemW + 6);
            items[i].Position = new Vector2(cx + dx, (Size.Y - itemH) / 2);
            float dim = Math.Clamp(1f - Math.Abs(i - shown) * 0.18f, 0.35f, 1f);
            items[i].Modulate = new Color(dim, dim, dim);
        }
        if (selectBorder != null)
        {
            selectBorder.Position = new Vector2(cx, (Size.Y - itemH) / 2);
            selectBorder.Visible = items.Count > 0;
        }
    }
}
