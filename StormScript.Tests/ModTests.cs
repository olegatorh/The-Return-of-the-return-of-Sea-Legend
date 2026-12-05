using StormScript.Runtime;
using Xunit;

namespace StormScript.Tests;

/// <summary>Mod support of the script host (docs/MODDING.md): overlay trees replace original files, mod functions replace original functions and stay on top of later segments.</summary>
public sealed class ModTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "ss_mods_" + Guid.NewGuid().ToString("N"));
    string Prog => Path.Combine(root, "PROGRAM");
    string ModDir(string id) => Path.Combine(root, "mods", id);

    public ModTests() { Directory.CreateDirectory(Prog); }
    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    void Write(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text, System.Text.Encoding.Latin1); }
    static string Str(ScriptHost h, string g) => Conv.ToStr(h.It.Globals[g].Val);

    ScriptHost Host()
    {
        var h = new ScriptHost(Prog);
        h.It.Log = _ => { };
        return h;
    }

    [Fact]
    public void ModFunctionReplacesTheOriginalOneAndNewFunctionsAreAdded()
    {
        Write(Path.Combine(Prog, "main.c"), "string r; float Wind() { return 5.0; } void Test() { r = \"\" + Wind() + \"/\" + Extra(); }");
        Write(Path.Combine(ModDir("m"), "scripts", "m.c"), "float Wind() { return 9.0; } int Extra() { return 7; }");
        var h = Host();
        Assert.True(h.LoadFile("main.c", "<main>"));
        Assert.Equal(1, h.LoadModScripts("m", new[] { Path.Combine(ModDir("m"), "scripts", "m.c") }));
        h.It.CallTop("Test");
        Assert.Equal("9/7", Str(h, "r"));
    }

    [Fact]
    public void LaterModOverridesEarlierMod()
    {
        Write(Path.Combine(Prog, "main.c"), "string r; int F() { return 1; } void Test() { r = \"\" + F(); }");
        Write(Path.Combine(ModDir("a"), "a.c"), "int F() { return 2; }");
        Write(Path.Combine(ModDir("b"), "b.c"), "int F() { return 3; }");
        var h = Host();
        h.LoadFile("main.c", "<main>");
        h.LoadModScripts("a", new[] { Path.Combine(ModDir("a"), "a.c") });
        h.LoadModScripts("b", new[] { Path.Combine(ModDir("b"), "b.c") });
        h.It.CallTop("Test");
        Assert.Equal("3", Str(h, "r"));
    }

    [Fact]
    public void ModFunctionStaysOnTopWhenAnOriginalSegmentLoadsLater()
    {
        // dialogs / interface scripts are segments loaded on demand: a function of the same name they define must not undo the mod
        Write(Path.Combine(Prog, "main.c"), "string r; int F() { return 1; } void Test() { r = \"\" + F(); }");
        Write(Path.Combine(Prog, "seg.c"), "int F() { return 100; } int G() { return 5; }");
        Write(Path.Combine(ModDir("m"), "m.c"), "int F() { return 2; }");
        var h = Host();
        h.LoadFile("main.c", "<main>");
        h.LoadModScripts("m", new[] { Path.Combine(ModDir("m"), "m.c") });
        Assert.True(h.LoadSegment("seg.c"));
        h.It.CallTop("Test");
        Assert.Equal("2", Str(h, "r"));
        Assert.True(h.It.Funcs.ContainsKey("G"));
        h.It.SegmentUnloader!("seg.c");          // unloading the original segment leaves the mod's function
        h.It.CallTop("Test");
        Assert.Equal("2", Str(h, "r"));
    }

    [Fact]
    public void OverlayFileReplacesTheOriginalOneForIncludesAndSegments()
    {
        Write(Path.Combine(Prog, "main.c"), "#include \"part.h\"\nstring r; void Test() { r = \"\" + Part() + Seg(); }");
        Write(Path.Combine(Prog, "part.h"), "int Part() { return 1; }");
        Write(Path.Combine(Prog, "seg.c"), "int Seg() { return 10; }");
        Write(Path.Combine(ModDir("m"), "PROGRAM", "part.h"), "int Part() { return 2; }");
        Write(Path.Combine(ModDir("m"), "PROGRAM", "seg.c"), "int Seg() { return 20; }");
        var h = Host();
        h.Pp.Overlays.Add(Path.Combine(ModDir("m"), "PROGRAM"));
        Assert.True(h.LoadFile("main.c", "<main>"));
        Assert.True(h.LoadSegment("seg.c"));
        h.It.CallTop("Test");
        Assert.Equal("220", Str(h, "r"));
    }

    [Fact]
    public void OverlayWithoutAMatchingFileLeavesTheOriginal()
    {
        Write(Path.Combine(Prog, "main.c"), "#include \"part.h\"\nstring r; void Test() { r = \"\" + Part(); }");
        Write(Path.Combine(Prog, "part.h"), "int Part() { return 1; }");
        Directory.CreateDirectory(Path.Combine(ModDir("m"), "PROGRAM"));
        var h = Host();
        h.Pp.Overlays.Add(Path.Combine(ModDir("m"), "PROGRAM"));
        h.LoadFile("main.c", "<main>");
        h.It.CallTop("Test");
        Assert.Equal("1", Str(h, "r"));
    }

    [Fact]
    public void ModEventHandlerLine_RegistersAStaticHandler()
    {
        Write(Path.Combine(Prog, "main.c"), "int hit; void Test() { hit = 0; }");
        Write(Path.Combine(ModDir("m"), "m.c"), "#event_handler(\"modEvt\", \"OnModEvt\");\nvoid OnModEvt() { hit = 42; }");
        var h = Host();
        h.LoadFile("main.c", "<main>");
        h.LoadModScripts("m", new[] { Path.Combine(ModDir("m"), "m.c") });
        h.It.CallTop("Test");
        h.It.FireEvent("modEvt", new List<V>());
        Assert.Equal("42", Str(h, "hit"));
    }
}
