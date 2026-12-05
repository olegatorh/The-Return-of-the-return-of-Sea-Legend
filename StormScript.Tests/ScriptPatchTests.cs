using System.Text;
using StormScript.Runtime;
using Xunit;

namespace StormScript.Tests;

/// <summary>Script patches of mods (docs/MODDING.md, "Патчі скриптів"): anchors, ambiguity, several mods on one anchor, line endings, cp1251 round trip, include / segment / overlay integration.</summary>
public sealed class ScriptPatchTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "ss_patch_" + Guid.NewGuid().ToString("N"));
    string Prog => Path.Combine(root, "PROGRAM");
    public ScriptPatchTests() { Directory.CreateDirectory(Prog); }
    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    static void WriteCp(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, Lexer.Cp1251.GetBytes(text)); }
    static string Str(ScriptHost h, string g) => Conv.ToStr(h.It.Globals[g].Val);

    static ScriptPatcher Patcher(List<string> log, params (string mod, string patch)[] sets)
    {
        var p = new ScriptPatcher { Log = log.Add };
        foreach (var (mod, patch) in sets)
        {
            var s = ScriptPatchSet.Parse(patch, "patches/t.patch");
            Assert.Empty(s.Problems);
            p.Add(mod, s);
        }
        return p;
    }

    const string Orig = "void F()\n{\n\tint a;\n\ta = 1;\n\tif (a)\n\t{\n\t\ta = 2;\n\t}\n}\n";

    [Fact]
    public void InsertAfterBeforeAndReplace()
    {
        var log = new List<string>();
        var p = Patcher(log, ("m", "@@ file: DIALOGS/x.c\n@@ find: a = 1;\n@@ insert-after:\n\ta = 10;\n@@ find:\n\tif (a)\n@@ insert-before:\n\t// before\n@@ find:\n\t\ta = 2;\n@@ replace:\n\t\ta = 3;\n\t\ta = 4;\n"));
        string r = p.Apply("DIALOGS/x.c", "x", Orig);
        Assert.Equal("void F()\n{\n\tint a;\n\ta = 1;\n\ta = 10;\n\t// before\n\tif (a)\n\t{\n\t\ta = 3;\n\t\ta = 4;\n\t}\n}\n", r);
        Assert.Contains(log, l => l.StartsWith("[mods] patched DIALOGS/x.c: m (3/3 edits, +3 lines)"));
    }

    [Fact]
    public void ReplaceWithNothingDeletesTheAnchor_AndPathIsCaseAndSeparatorInsensitive()
    {
        var log = new List<string>();
        var p = Patcher(log, ("m", "@@ file: program\\dialogs\\X.C\n@@ find: a = 1;\n@@ replace:\n"));
        Assert.Equal("void F()\n{\n\tint a;\n\tif (a)\n\t{\n\t\ta = 2;\n\t}\n}\n", p.Apply("DIALOGS/x.c", "x", Orig));
    }

    [Fact]
    public void AnchorMatchesTrimmedLines_MultiLine()
    {
        var log = new List<string>();
        var p = Patcher(log, ("m", "@@ file: f.c\n@@ find:\n      int a;   \n   a = 1;\n@@ insert-after:\n\ta = 7;\n"));
        Assert.Equal("void F()\n{\n\tint a;\n\ta = 1;\n\ta = 7;\n\tif (a)\n\t{\n\t\ta = 2;\n\t}\n}\n", p.Apply("f.c", "f", Orig));
        // a gap between the lines is no match
        var log2 = new List<string>();
        var q = Patcher(log2, ("m", "@@ file: f.c\n@@ find:\nint a;\nif (a)\n@@ insert-after:\nzzz;\n"));
        Assert.Equal(Orig, q.Apply("f.c", "f", Orig));
        Assert.Contains(log2, l => l.StartsWith("[mods] m: patch f.c: anchor not found"));
    }

    [Fact]
    public void AmbiguousAnchorIsNotApplied_AndSaysSo()
    {
        var log = new List<string>();
        string text = "case 1:\nx;\nbreak;\ncase 2:\ny;\nbreak;\n";
        var p = Patcher(log, ("modA", "@@ file: f.c\n@@ find: break;\n@@ insert-after:\nz;\n"));
        Assert.Equal(text, p.Apply("f.c", "f", text));
        Assert.Contains(log, l => l.StartsWith("[mods] modA: patch f.c: anchor ambiguous (2 matches at lines 3, 6"));
        Assert.DoesNotContain(log, l => l.StartsWith("[mods] patched"));
    }

    [Fact]
    public void OccurrencePicksTheNthMatch_AndTooBigOccurrenceIsNotFound()
    {
        var log = new List<string>();
        string text = "case 1:\nx;\nbreak;\ncase 2:\ny;\nbreak;\n";
        var p = Patcher(log, ("m", "@@ file: f.c\n@@ find: break;\n@@ occurrence: 2\n@@ insert-after:\nz;\n@@ find: break;\n@@ occurrence: 3\n@@ insert-after:\nw;\n"));
        Assert.Equal("case 1:\nx;\nbreak;\ncase 2:\ny;\nbreak;\nz;\n", p.Apply("f.c", "f", text));
        Assert.Contains(log, l => l.Contains("anchor not found (occurrence 3 asked, only 2 match(es))"));
    }

    [Fact]
    public void MissingAnchorKeepsTheOriginal_AndLogsOneLine()
    {
        var log = new List<string>();
        var p = Patcher(log, ("m", "@@ file: f.c\n@@ find: nothing like this\n@@ insert-after:\nz;\n"));
        Assert.Equal(Orig, p.Apply("f.c", "f", Orig));
        Assert.Contains(log, l => l.StartsWith("[mods] m: patch f.c: anchor not found (patches/t.patch line 2, edit 1"));
        Assert.Single(log);
        Assert.Equal(Orig, p.Apply("f.c", "f", Orig));       // cached: no second line
        Assert.Single(log);
    }

    [Fact]
    public void TwoModsOnTheSameAnchorBothWork_AndAFailedEditDoesNotStopTheNextOne()
    {
        var log = new List<string>();
        var p = Patcher(log,
            ("a", "@@ file: f.c\n@@ find: a = 1;\n@@ insert-after:\n\t// from a\n"),
            ("b", "@@ file: f.c\n@@ find: nope\n@@ insert-after:\nx;\n@@ find: a = 1;\n@@ insert-after:\n\t// from b\n"));
        string r = p.Apply("f.c", "f", Orig);
        Assert.Contains("\ta = 1;\n\t// from b\n\t// from a\n", r);       // each insertion keeps the anchor line, the later mod's lands right after it
        Assert.Contains(log, l => l.StartsWith("[mods] b: patch f.c: anchor not found"));
        Assert.Contains(log, l => l.Contains("patched f.c: a (1/1 edits, +1 lines), b (1/2 edits, +1 lines)"));
    }

    [Fact]
    public void LaterEditSeesTheTextOfEarlierOnes()
    {
        var log = new List<string>();
        var p = Patcher(log, ("a", "@@ file: f.c\n@@ find: a = 1;\n@@ insert-after:\nnew_marker();\n"), ("b", "@@ file: f.c\n@@ find: new_marker();\n@@ insert-after:\nafter_marker();\n"));
        Assert.Contains("a = 1;\nnew_marker();\nafter_marker();\n", p.Apply("f.c", "f", Orig));
    }

    [Fact]
    public void CrLfOriginalStaysCrLf_LfOriginalStaysLf_AnchorsIgnoreTheDifference()
    {
        string crlf = Orig.Replace("\n", "\r\n");
        var p = Patcher(new List<string>(), ("m", "@@ file: f.c\n@@ find: a = 1;\n@@ insert-after:\n\ta = 5;\n\ta = 6;\n"));
        string r = p.Apply("f.c", "f", crlf);
        Assert.Equal("void F()\r\n{\r\n\tint a;\r\n\ta = 1;\r\n\ta = 5;\r\n\ta = 6;\r\n\tif (a)\r\n\t{\r\n\t\ta = 2;\r\n\t}\r\n}\r\n", r);
        Assert.DoesNotContain("\n", r.Replace("\r\n", ""));
        string r2 = p.Apply("f2.c", "f2", Orig);          // another full path: not served from the cache
        Assert.DoesNotContain('\r', r2);
        // the patch file itself may be CRLF
        var q = Patcher(new List<string>(), ("m", "@@ file: f.c\r\n@@ find: a = 1;\r\n@@ insert-after:\r\n\ta = 5;\r\n"));
        Assert.Equal("void F()\n{\n\tint a;\n\ta = 1;\n\ta = 5;\n\tif (a)\n\t{\n\t\ta = 2;\n\t}\n}\n", q.Apply("f.c", "f", Orig));
    }

    [Fact]
    public void InsertingAfterTheLastLineWithoutANewline()
    {
        var p = Patcher(new List<string>(), ("m", "@@ file: f.c\n@@ find: b;\n@@ insert-after:\nc;\n"));
        Assert.Equal("a;\r\nb;\r\nc;\r\n", p.Apply("f.c", "f", "a;\r\nb;"));
    }

    [Fact]
    public void RussianAnchorAndUkrainianInsertionThroughTheRealFileLoad()
    {
        // original: a cp1251 file with a Russian string; patch: UTF-8 with the same Russian line as the anchor and Ukrainian text (i, yi, ye, g with upstroke)
        WriteCp(Path.Combine(Prog, "DIALOGS", "tav.c"), "string r;\r\nvoid Test()\r\n{\r\n\tr = \"Здравствуйте\";\r\n}\r\n");
        var set = ScriptPatchSet.Parse("@@ file: DIALOGS/tav.c\n@@ find: r = \"Здравствуйте\";\n@@ insert-after:\n\tr = r + \" / Вітаю, їжак єдиний ґанок, Ґудзик, Їжа, Європа\";\n", "patches/uk.patch");
        Assert.Empty(set.Problems);
        var h = new ScriptHost(Prog);
        h.It.Log = _ => { };
        h.Pp.Patches.Add("m", set);
        Assert.True(h.LoadSegment("DIALOGS\\tav.c"));
        h.It.CallTop("Test");
        Assert.Equal("Здравствуйте / Вітаю, їжак єдиний ґанок, Ґудзик, Їжа, Європа", Str(h, "r"));
        // the original file on disk is untouched
        Assert.Contains("Здравствуйте", Lexer.ReadFile(Path.Combine(Prog, "DIALOGS", "tav.c")));
        Assert.DoesNotContain("Вітаю", Lexer.ReadFile(Path.Combine(Prog, "DIALOGS", "tav.c")));
    }

    [Fact]
    public void UkrainianLettersSurviveTheCp1251RoundTrip_AndOtherCharactersAreReported()
    {
        const string uk = "іїєґ ІЇЄҐ";
        Assert.Equal(uk, Lexer.Cp1251.GetString(Lexer.Cp1251.GetBytes(uk)));
        var ok = ScriptPatchSet.Parse("@@ file: f.c\n@@ find: x;\n@@ insert-after:\ns = \"" + uk + "\";\n", "p");
        Assert.Empty(ok.Problems);
        Assert.Equal("s = \"" + uk + "\";", ok.Files["f.c"][0].Body[0]);
        var bad = ScriptPatchSet.Parse("@@ file: f.c\n@@ find: x;\n@@ insert-after:\ns = \"ö → ok\";\n", "p");
        Assert.Single(bad.Problems);
        Assert.Contains("cp1251", bad.Problems[0]);
        Assert.Single(bad.Files["f.c"]);                           // still applied, the letters become '?'
        Assert.Contains("?", bad.Files["f.c"][0].Body[0]);
    }

    [Fact]
    public void IncludedFileSegmentAndOverlayBaseAreAllPatched()
    {
        WriteCp(Path.Combine(Prog, "main.c"), "#include \"part.h\"\nstring r;\nvoid Test() { r = Part() + Seg(); }\n");
        WriteCp(Path.Combine(Prog, "part.h"), "string Part()\n{\n\treturn \"p1\";\n}\n");
        WriteCp(Path.Combine(Prog, "seg.c"), "string Seg()\n{\n\treturn \"s1\";\n}\n");
        // a mod overlay replaces seg.c; the patch goes on top of the overlay text
        WriteCp(Path.Combine(root, "mods", "o", "PROGRAM", "seg.c"), "string Seg()\n{\n\treturn \"s-overlay\";\n}\n");
        var set = ScriptPatchSet.Parse(
            "@@ file: part.h\n@@ find: return \"p1\";\n@@ replace:\n\treturn \"p2\";\n" +
            "@@ file: seg.c\n@@ find: return \"s-overlay\";\n@@ replace:\n\treturn \"s-patched\";\n", "patches/x.patch");
        Assert.Empty(set.Problems);
        var h = new ScriptHost(Prog);
        h.It.Log = _ => { };
        h.Pp.Overlays.Add(Path.Combine(root, "mods", "o", "PROGRAM"));
        h.Pp.Patches.Add("m", set);
        Assert.True(h.LoadFile("main.c", "<main>"));
        Assert.True(h.LoadSegment("seg.c"));
        h.It.CallTop("Test");
        Assert.Equal("p2s-patched", Str(h, "r"));
        // the segment can be unloaded and loaded again: same text
        h.It.SegmentUnloader!("seg.c");
        Assert.True(h.LoadSegment("seg.c"));
        h.It.CallTop("Test");
        Assert.Equal("p2s-patched", Str(h, "r"));
        Assert.Equal("p1", Lexer.ReadFile(Path.Combine(Prog, "part.h")).Split('"')[1]);
    }

    [Fact]
    public void FailingPatchLeavesTheGameWorkingWithTheOriginal()
    {
        WriteCp(Path.Combine(Prog, "main.c"), "string r;\nvoid Test()\n{\n\tr = \"orig\";\n}\n");
        var log = new List<string>();
        var set = ScriptPatchSet.Parse("@@ file: main.c\n@@ find: r = \"gone\";\n@@ insert-after:\nr = \"new\";\n", "patches/x.patch");
        var h = new ScriptHost(Prog);
        h.It.Log = _ => { };
        h.Pp.Patches.Log = log.Add;
        h.Pp.Patches.Add("m", set);
        Assert.True(h.LoadFile("main.c", "<main>"));
        h.It.CallTop("Test");
        Assert.Equal("orig", Str(h, "r"));
        Assert.Contains(log, l => l.StartsWith("[mods] m: patch main.c: anchor not found"));
    }

    [Fact]
    public void ABrokenInsertionIsReportedWithTheFileNamedAsPatched()
    {
        WriteCp(Path.Combine(Prog, "main.c"), "void Test()\n{\n\tint a;\n}\n");
        var set = ScriptPatchSet.Parse("@@ file: main.c\n@@ find: int a;\n@@ insert-after:\n\ta = = ;\n", "patches/x.patch");
        var logs = new List<string>();
        var h = new ScriptHost(Prog);
        h.It.Log = logs.Add;
        h.Pp.Patches.Add("m", set);
        h.LoadFile("main.c", "<main>");
        Assert.Contains(logs, l => l.Contains("patched by mods: m"));
    }

    [Fact]
    public void ParserReportsMalformedPatchFiles()
    {
        Assert.Contains(ScriptPatchSet.Parse("@@ find: x\n@@ insert-after:\ny\n", "p").Problems, s => s.Contains("before any @@ file:"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file: f.c\n@@ find: x\n", "p").Problems, s => s.Contains("has no @@ insert-after:"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file: f.c\n@@ find:\n@@ insert-after:\ny\n", "p").Problems, s => s.Contains("anchor") && s.Contains("empty"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file: f.c\n@@ insert-after:\ny\n", "p").Problems, s => s.Contains("without a preceding @@ find:"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file: f.c\n@@ find: x\n@@ occurrence: zero\n@@ insert-after:\ny\n", "p").Problems, s => s.Contains("occurrence"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file: f.c\n@@ find: x\n@@ insert-aftr:\ny\n", "p").Problems, s => s.Contains("unknown directive"));
        Assert.Contains(ScriptPatchSet.Parse("@@ file:\n", "p").Problems, s => s.Contains("needs a path"));
        Assert.Contains(ScriptPatchSet.Parse("@@@ nonsense\n", "p").Problems, s => s.Contains("bad directive"));
        // a malformed edit is dropped, the good one of the same file stays
        var mixed = ScriptPatchSet.Parse("@@ file: f.c\n@@ find: a\n@@ insert-aftr:\nz\n@@ find: b\n@@ insert-after:\ny\n", "p");
        Assert.Single(mixed.Problems);
        Assert.Single(mixed.Files["f.c"]);
        Assert.Equal("b", mixed.Files["f.c"][0].Anchor[0]);
    }

    [Fact]
    public void ParserFormat_SeveralFilesCommentsEscapeAndEndMarker()
    {
        var s = ScriptPatchSet.Parse(
            "any text before the first directive is a comment\n" +
            "@@ note: this is ignored\n" +
            "@@ file: DIALOGS/a.c\n" +
            "@@ find:\n    x = 1;\n\n@@ insert-after:\n\n    // line 1\n\n    y = 2;\n\n@@ end\n" +
            "this line is a comment too\n" +
            "@@ find: q;\n@@ replace:\n\\@@ literal at line start\n" +
            "@@ file: DIALOGS\\b.c\n@@ find: w;\n@@ occurrence: 2\n@@ insert-before: v;\n", "p");
        Assert.Empty(s.Problems);
        Assert.Equal(2, s.Files.Count);
        Assert.Equal(2, s.Files["DIALOGS/a.c"].Count);
        var e = s.Files["DIALOGS/a.c"][0];
        Assert.Equal(new[] { "x = 1;" }, e.Anchor);
        Assert.Equal(new[] { "    // line 1", "", "    y = 2;" }, e.Body);                   // indentation and inner blank lines kept, blank edges cut
        Assert.Equal(new[] { "@@ literal at line start" }, s.Files["DIALOGS/a.c"][1].Body);
        var b = s.Files["dialogs/B.C"][0];
        Assert.Equal(2, b.Occurrence);
        Assert.Equal(PatchAction.InsertBefore, b.Action);
        Assert.Equal(new[] { "v;" }, b.Body);
    }

    [Fact]
    public void NonUtf8PatchFileIsReported()
    {
        string path = Path.Combine(root, "bad.patch");
        File.WriteAllBytes(path, Lexer.Cp1251.GetBytes("@@ file: f.c\n@@ find: Привіт\n@@ insert-after:\nx;\n"));
        var s = ScriptPatchSet.Load(path, "patches/bad.patch");
        Assert.Contains(s.Problems, p => p.Contains("not valid UTF-8"));
        string ok = Path.Combine(root, "ok.patch");
        File.WriteAllBytes(ok, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("@@ file: f.c\n@@ find: Привіт\n@@ insert-after:\nx;\n")).ToArray());
        var s2 = ScriptPatchSet.Load(ok, "patches/ok.patch");
        Assert.Empty(s2.Problems);
        Assert.Equal("Привіт", s2.Files["f.c"][0].Anchor[0]);
    }

    [Fact]
    public void DumpDirReceivesThePatchedText_NothingElseIsWritten()
    {
        string dump = Path.Combine(root, "dump");
        var p = new ScriptPatcher { Log = _ => { }, DumpDir = dump };
        p.Add("m", ScriptPatchSet.Parse("@@ file: DIALOGS/f.c\n@@ find: a = 1;\n@@ insert-after:\n\ta = 9;\n", "p"));
        string r = p.Apply("DIALOGS/f.c", "full", Orig);
        Assert.Equal(r, File.ReadAllText(Path.Combine(dump, "DIALOGS", "f.c")));
    }
}
