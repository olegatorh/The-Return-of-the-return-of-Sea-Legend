using System.Text;
using System.Text.RegularExpressions;

namespace StormScript;

public enum PatchAction { InsertAfter, InsertBefore, Replace }

/// <summary>One edit of a patch file: find the anchor lines in the original script text, then insert after / insert before / replace them.</summary>
public sealed class PatchEdit
{
    public PatchAction Action;
    /// <summary>The anchor: one or more whole lines, each already trimmed (matched against the trimmed original lines).</summary>
    public string[] Anchor = [];
    /// <summary>0 = the anchor must match exactly once; N = take the Nth match (1-based).</summary>
    public int Occurrence;
    /// <summary>The new lines (indentation kept, trailing blanks cut, already passed through the cp1251 round trip).</summary>
    public string[] Body = [];
    /// <summary>Line of "@@ find:" in the patch file (for messages).</summary>
    public int Line;
}

/// <summary>
/// A parsed patch file (docs/MODDING.md, "Патчі скриптів"): edits of original script files, grouped by the file they belong to.
/// Line format: directives start with "@@" (column 0 or indented): file, find, occurrence, insert-after, insert-before, replace, end, note.
/// </summary>
public sealed class ScriptPatchSet
{
    /// <summary>Name for messages, e.g. "patches/tavern.patch".</summary>
    public string Source = "";
    /// <summary>Normalized target path (relative to the PROGRAM root, '/', see <see cref="NormalizePath"/>) -> its edits in file order.</summary>
    public Dictionary<string, List<PatchEdit>> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Everything that is wrong with the file; an edit with a structural problem is dropped, the rest stays.</summary>
    public List<string> Problems { get; } = new();
    public int EditCount => Files.Values.Sum(v => v.Count);

    /// <summary>Path of a script file the way patches name it: '/' separators, no leading "./", "/" or "PROGRAM/".</summary>
    public static string NormalizePath(string p)
    {
        p = p.Trim().Replace('\\', '/');
        while (p.StartsWith("./")) p = p.Substring(2);
        p = p.TrimStart('/');
        if (p.StartsWith("PROGRAM/", StringComparison.OrdinalIgnoreCase)) p = p.Substring(8);
        return p;
    }

    /// <summary>Read a patch file (UTF-8, with or without BOM) and parse it.</summary>
    public static ScriptPatchSet Load(string path, string source)
    {
        byte[] bytes = File.ReadAllBytes(path);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            var bad = Parse("", source);
            bad.Problems.Add($"{source}: the file is not valid UTF-8 (save the patch as UTF-8)");
            return bad;
        }
        if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
        return Parse(text, source);
    }

    /// <summary>The text as the interpreter would read it back from a cp1251 file: characters cp1251 does not have become '?' (the .NET encoder would silently pick a look-alike such as "o" for "ö").</summary>
    public static string Cp1251Strict(string s)
    {
        _ = Lexer.Cp1251;                        // registers the code page provider
        var enc = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            try { sb.Append(enc.GetString(enc.GetBytes(c.ToString()))); }
            catch (EncoderFallbackException) { sb.Append('?'); }
        }
        return sb.ToString();
    }

    static readonly Regex DirectiveRx = new(@"^@@\s*([A-Za-z][A-Za-z\-]*)\s*:?\s*(.*)$", RegexOptions.Compiled);

    enum Mode { None, Anchor, AfterOccurrence, Body }

    public static ScriptPatchSet Parse(string text, string source)
    {
        var set = new ScriptPatchSet { Source = source };
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string? file = null;
        PatchEdit? cur = null;
        bool bad = false;
        var mode = Mode.None;
        var buf = new List<string>();

        void Problem(int ln, string msg) => set.Problems.Add($"{source}({ln}): {msg}");

        static string[] TrimBlankEdges(List<string> l)
        {
            int a = 0, b = l.Count;
            while (a < b && l[a].Trim().Length == 0) a++;
            while (b > a && l[b - 1].Trim().Length == 0) b--;
            return l.GetRange(a, b - a).ToArray();
        }

        void FinishAnchor(int ln)
        {
            cur!.Anchor = TrimBlankEdges(buf).Select(s => s.Trim()).ToArray();
            if (cur.Anchor.Length == 0) { Problem(cur.Line, "the anchor (@@ find:) is empty"); bad = true; }
            buf = new List<string>();
        }

        void Close()
        {
            if (cur == null) return;
            if (mode is Mode.Anchor or Mode.AfterOccurrence) { if (!bad) Problem(cur.Line, "@@ find: has no @@ insert-after: / @@ insert-before: / @@ replace:"); bad = true; }
            else if (mode == Mode.Body)
            {
                cur.Body = TrimBlankEdges(buf).Select(s => s.TrimEnd()).ToArray();
                // the interpreter reads the original files as cp1251: what cannot be written there would show up as '?', so say so now
                for (int i = 0; i < cur.Body.Length; i++)
                {
                    string rt = Cp1251Strict(cur.Body[i]);
                    if (rt != cur.Body[i])
                    {
                        Problem(cur.Line, $"the inserted text has characters that cp1251 (the script encoding) cannot hold: \"{cur.Body[i].Trim()}\" (they become '?')");
                        cur.Body[i] = rt;
                    }
                }
            }
            if (!bad && file != null)
            {
                if (!set.Files.TryGetValue(file, out var list)) set.Files[file] = list = new List<PatchEdit>();
                list.Add(cur);
            }
            cur = null; bad = false; mode = Mode.None; buf = new List<string>();
        }

        for (int idx = 0; idx < lines.Length; idx++)
        {
            int ln = idx + 1;
            string raw = lines[idx], t = raw.Trim();
            var m = t.StartsWith("@@") ? DirectiveRx.Match(t) : null;
            if (t.StartsWith("@@") && (m == null || !m.Success)) { Problem(ln, "bad directive: " + t); if (cur != null) bad = true; continue; }
            if (m == null)
            {
                // a text line
                int esc = raw.IndexOf("\\@@", StringComparison.Ordinal);
                if (esc >= 0 && raw.Substring(0, esc).Trim().Length == 0) raw = raw.Remove(esc, 1);        // "\@@" = a literal "@@" at the start of a text line
                switch (mode)
                {
                    case Mode.Anchor: case Mode.Body: buf.Add(raw); break;
                    case Mode.AfterOccurrence: if (t.Length > 0) Problem(ln, "text between @@ occurrence: and the action directive is ignored"); break;
                }
                continue;
            }

            string name = m.Groups[1].Value.ToLowerInvariant(), val = m.Groups[2].Value.Trim();
            switch (name)
            {
                case "file":
                    Close();
                    if (val.Length == 0) { Problem(ln, "@@ file: needs a path relative to PROGRAM, e.g. DIALOGS/Common_Tavern.c"); file = null; }
                    else file = NormalizePath(val);
                    break;
                case "find":
                    Close();
                    cur = new PatchEdit { Line = ln };
                    mode = Mode.Anchor;
                    if (file == null) { Problem(ln, "@@ find: before any @@ file:"); bad = true; }
                    if (val.Length > 0) buf.Add(val);
                    break;
                case "occurrence":
                    if (cur == null || mode != Mode.Anchor) { Problem(ln, "@@ occurrence: must come right after @@ find:"); if (cur != null) bad = true; break; }
                    FinishAnchor(ln);
                    mode = Mode.AfterOccurrence;
                    if (!int.TryParse(val, out int occ) || occ < 1) { Problem(ln, "@@ occurrence: needs a number 1, 2, 3 ..."); bad = true; }
                    else cur.Occurrence = occ;
                    break;
                case "insert-after":
                case "insert-before":
                case "replace":
                    if (cur == null || mode == Mode.Body) { Problem(ln, $"@@ {name}: without a preceding @@ find: (one action per @@ find:)"); if (cur != null) bad = true; break; }
                    if (mode == Mode.Anchor) FinishAnchor(ln);
                    cur.Action = name == "insert-after" ? PatchAction.InsertAfter : name == "insert-before" ? PatchAction.InsertBefore : PatchAction.Replace;
                    mode = Mode.Body;
                    if (val.Length > 0) buf.Add(val);
                    break;
                case "end":
                    Close();
                    break;
                case "note":
                    break;
                default:
                    Problem(ln, $"unknown directive @@ {name}: (known: file, find, occurrence, insert-after, insert-before, replace, end, note)");
                    if (cur != null) bad = true;
                    break;
            }
        }
        Close();
        return set;
    }
}

/// <summary>
/// Applies the patch sets of the enabled mods, in registration order (mod priority), to the text of an original script file in memory.
/// Each edit works on the result of the previous one, so two mods may insert after the same anchor. Nothing is written to disk
/// (except the optional <see cref="DumpDir"/> debug copy). A failing edit is skipped with one log line; the game keeps the text it had.
/// </summary>
public sealed class ScriptPatcher
{
    sealed class Line { public string Text; public string Eol; public Line(string t, string e) { Text = t; Eol = e; } }

    readonly List<(string Mod, ScriptPatchSet Set)> sets = new();
    readonly Dictionary<string, string> cache = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> patched = new(StringComparer.OrdinalIgnoreCase);       // full path -> "mod a, mod b"

    /// <summary>Where the messages go ("[mods] ..." lines).</summary>
    public Action<string>? Log;
    /// <summary>Debug: when set, the patched text of every changed file is also written here (path relative to PROGRAM; never the game folders).</summary>
    public string? DumpDir;
    public bool Active => sets.Count > 0;

    public void Add(string modId, ScriptPatchSet set) { sets.Add((modId, set)); cache.Clear(); }

    /// <summary>Target files named by the registered patches (normalized paths).</summary>
    public IEnumerable<(string Mod, string File, string Source)> Targets() => sets.SelectMany(s => s.Set.Files.Keys.Select(f => (s.Mod, f, s.Set.Source)));

    /// <summary>The text of the file <paramref name="rel"/> (path relative to PROGRAM, found at <paramref name="full"/>) with every patch applied.</summary>
    public string Apply(string rel, string full, string text)
    {
        if (sets.Count == 0) return text;
        string key = ScriptPatchSet.NormalizePath(rel);
        if (!sets.Any(s => s.Set.Files.ContainsKey(key))) return text;
        if (cache.TryGetValue(full, out var done)) return done;

        string eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var who = new List<string>();
        foreach (var (mod, set) in sets)
        {
            if (!set.Files.TryGetValue(key, out var edits)) continue;
            int ok = 0, delta = 0, n = 0;
            foreach (var e in edits)
            {
                n++;
                int before = lines.Count;
                if (ApplyEdit(lines, e, eol, out string err)) { ok++; delta += lines.Count - before; }
                else Log?.Invoke($"[mods] {mod}: patch {key}: {err} ({set.Source} line {e.Line}, edit {n}, anchor \"{e.Anchor[0]}\"{(e.Anchor.Length > 1 ? $" +{e.Anchor.Length - 1} line(s)" : "")})");
            }
            if (ok > 0) who.Add($"{mod} ({ok}/{edits.Count} edits, {delta:+0;-0;0} lines)");
        }
        string result = string.Concat(lines.Select(l => l.Text + l.Eol));
        cache[full] = result;
        if (who.Count > 0)
        {
            patched[full] = string.Join(", ", who);
            Log?.Invoke($"[mods] patched {key}: {string.Join(", ", who)}; line numbers in parser messages refer to the patched text");
            if (DumpDir is { Length: > 0 })
            {
                try { string o = Path.Combine(DumpDir, key.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(o)!); File.WriteAllText(o, result, new UTF8Encoding(false)); }
                catch (Exception ex) { Log?.Invoke("[mods] patch dump failed: " + ex.Message); }
            }
        }
        return result;
    }

    /// <summary>Extra words for a script error message that names a patched file ("" when it does not).</summary>
    public string Hint(string message)
    {
        foreach (var (full, who) in patched)
            if (message.Contains(full, StringComparison.OrdinalIgnoreCase) || message.Contains(Path.GetFileName(full), StringComparison.OrdinalIgnoreCase))
                return $" [this file is patched by mods: {who}; line numbers refer to the patched text, SEADOGS_PATCHDUMP=<folder> writes it]";
        return "";
    }

    static List<Line> SplitLines(string text)
    {
        var res = new List<Line>();
        int s = 0;
        while (s < text.Length)
        {
            int nl = text.IndexOf('\n', s);
            if (nl < 0) { res.Add(new Line(text.Substring(s), "")); break; }
            bool cr = nl > s && text[nl - 1] == '\r';
            res.Add(new Line(text.Substring(s, nl - s - (cr ? 1 : 0)), cr ? "\r\n" : "\n"));
            s = nl + 1;
        }
        return res;
    }

    static bool ApplyEdit(List<Line> lines, PatchEdit e, string eol, out string err)
    {
        err = "";
        int k = e.Anchor.Length;
        var hits = new List<int>();
        for (int i = 0; i + k <= lines.Count; i++)
        {
            int j = 0;
            while (j < k && lines[i + j].Text.Trim() == e.Anchor[j]) j++;
            if (j == k) hits.Add(i);
        }
        if (hits.Count == 0) { err = "anchor not found"; return false; }
        if (e.Occurrence == 0 && hits.Count > 1)
        {
            err = $"anchor ambiguous ({hits.Count} matches at lines {string.Join(", ", hits.Take(6).Select(h => h + 1))}{(hits.Count > 6 ? ", ..." : "")}; add more anchor lines or @@ occurrence: N)";
            return false;
        }
        if (e.Occurrence > hits.Count) { err = $"anchor not found (occurrence {e.Occurrence} asked, only {hits.Count} match(es))"; return false; }
        int at = hits[e.Occurrence == 0 ? 0 : e.Occurrence - 1];
        int insertAt;
        switch (e.Action)
        {
            case PatchAction.InsertAfter: insertAt = at + k; break;
            case PatchAction.InsertBefore: insertAt = at; break;
            default: lines.RemoveRange(at, k); insertAt = at; break;
        }
        lines.InsertRange(insertAt, e.Body.Select(b => new Line(b, eol)));
        for (int i = 0; i < lines.Count - 1; i++) if (lines[i].Eol.Length == 0) lines[i].Eol = eol;     // the old last line is not the last one any more
        return true;
    }
}
