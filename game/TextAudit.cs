using System;
using System.Linq;
using Godot;

namespace SeaDogs;

/// <summary>
/// UI review aid (SEADOGS_TEXTAUDIT=1): at screenshot time every visible text on screen (Label, Button, RichTextLabel) is logged with its font
/// size in real screen pixels and whether the text runs out of its box. tools/text_audit.py sums the logs of tools/capture_ui.ps1 per view.
/// [textaudit] kind | node path | font px (theme) | screen px | box WxH (screen px) | text WxH | flags | "text"
/// flags: W = wider than its box (single line, not clipped), H = more lines than fit / content taller than the box, C = clipped by the label itself,
/// S = taller than the box but scrolls, E = runs off the screen. [textaudit] overlap | a | b | % | texts: two texts drawn over each other.
/// </summary>
public static class TextAudit
{
    public static void Run(Node root)
    {
        int n = 0;
        var shown = new System.Collections.Generic.List<(Control c, Rect2 r, string text)>();
        var screen = root.GetViewport().GetVisibleRect();
        foreach (var c in Walk(root))
        {
            if (!c.IsVisibleInTree() || c.Modulate.A < 0.05f) continue;
            string kind, text; int px; Vector2 need; string flags = "";
            var box = c.Size;
            switch (c)
            {
                case Label l when l.Text.Trim().Length > 0:
                    kind = "label"; text = l.Text; px = l.GetThemeFontSize("font_size");
                    var f = l.GetThemeFont("font");
                    if (l.AutowrapMode == TextServer.AutowrapMode.Off)
                    {
                        need = f.GetMultilineStringSize(text, HorizontalAlignment.Left, -1, px);
                        if (need.X > box.X + 1) flags += l.ClipText || l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming ? "C" : "W";
                    }
                    else
                    {
                        need = f.GetMultilineStringSize(text, HorizontalAlignment.Left, box.X, px);
                        if (l.GetLineCount() > l.GetVisibleLineCount() || need.Y > box.Y + 2) flags += "H";
                    }
                    break;
                case Button b when b.Text.Trim().Length > 0:
                    kind = "button"; text = b.Text; px = b.GetThemeFontSize("font_size");
                    need = b.GetThemeFont("font").GetStringSize(text, HorizontalAlignment.Left, -1, px);
                    if (need.X > box.X + 1) flags += b.ClipText ? "C" : "W";
                    break;
                case RichTextLabel r when r.GetParsedText().Trim().Length > 0:
                    kind = "rich"; text = r.GetParsedText(); px = r.GetThemeFontSize("normal_font_size");
                    need = new Vector2(box.X, r.GetContentHeight());
                    if (need.Y > box.Y + 2) flags += r.ScrollActive ? "S" : "H";      // S = taller than the box but it scrolls
                    break;
                default: continue;
            }
            // canvas -> window pixels: the node's own transform chain and the window stretch (the shots are taken at the window size)
            var xf = c.GetGlobalTransformWithCanvas();
            float stretch = c.GetViewport().GetFinalTransform().Scale.Y, k = xf.Scale.Y * stretch;
            // where the text itself is drawn (canvas units): the box, widened around its alignment when the text is wider
            var g = new Rect2(xf.Origin, box * xf.Scale);
            bool cut = flags.Contains('C');
            float tw = (cut ? box.X : need.X) * xf.Scale.X, th = need.Y * xf.Scale.Y;
            var align = c is Label la ? la.HorizontalAlignment : c is Button bu ? bu.Alignment : HorizontalAlignment.Left;
            float tx = align == HorizontalAlignment.Center ? g.Position.X + (g.Size.X - tw) / 2 : align == HorizontalAlignment.Right ? g.End.X - tw : g.Position.X;
            float ty = c is Label lv && lv.VerticalAlignment == VerticalAlignment.Center ? g.Position.Y + (g.Size.Y - th) / 2 : g.Position.Y;
            var tr = new Rect2(tx, ty, tw, th);
            if (!screen.Encloses(tr.Grow(-1))) flags += "E";          // E = runs off the screen
            string t = text.Replace('\n', ' ');
            if (t.Length > 40) t = t[..40] + "...";
            shown.Add((c, tr, t));
            GD.Print(FormattableString.Invariant($"[textaudit] {kind} | {Path(c)} | {px} | {px * k:0.0} | {box.X * k:0}x{box.Y * k:0} | {need.X * k:0}x{need.Y * k:0} | {(flags == "" ? "-" : flags)} | \"{t}\""));
            n++;
        }
        // O = two texts drawn over each other (a caption too long for its place runs into its neighbour)
        for (int i = 0; i < shown.Count; i++)
            for (int j = i + 1; j < shown.Count; j++)
            {
                var (a, ra, ta) = shown[i]; var (b, rb, tb) = shown[j];
                // compare the ink, not the line boxes: a line box is ~1.35 x the font size, rows of a table are closer than that by design
                ra = ra.GrowIndividual(0, -ra.Size.Y * 0.18f, 0, -ra.Size.Y * 0.18f); rb = rb.GrowIndividual(0, -rb.Size.Y * 0.18f, 0, -rb.Size.Y * 0.18f);
                if (a.IsAncestorOf(b) || b.IsAncestorOf(a) || !ra.Intersects(rb)) continue;
                var x = ra.Intersection(rb);
                float small = Math.Min(ra.Area, rb.Area);
                if (small <= 0 || x.Area < 0.15f * small) continue;
                GD.Print(FormattableString.Invariant($"[textaudit] overlap | {Path(a)} | {Path(b)} | {100 * x.Area / small:0}% | \"{ta}\" / \"{tb}\""));
            }
        GD.Print($"[textaudit] total {n}");
    }

    static System.Collections.Generic.IEnumerable<Control> Walk(Node n)
    {
        foreach (var ch in n.GetChildren())
        {
            if (ch is Control c) yield return c;
            foreach (var d in Walk(ch)) yield return d;
        }
    }

    static string Path(Node c)
    {
        var parts = new System.Collections.Generic.List<string>();
        for (Node? p = c; p != null && parts.Count < 3; p = p.GetParent()) parts.Add(p.Name.ToString().Replace("@", ""));
        parts.Reverse();
        return string.Join("/", parts);
    }
}
