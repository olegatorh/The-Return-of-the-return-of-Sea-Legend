using System.Collections.Generic;
using System.IO;
using Godot;
using StormScript.Formats;

namespace SeaDogs;

/// <summary>Reads the original game files directly (RESOURCE\Textures\*.tx, INI files) - nothing is pre-converted.</summary>
public static class GameAssets
{
    public static string GameDir = "";
    public static readonly bool Prof = System.Environment.GetEnvironmentVariable("SEADOGS_PROF") != null;
    public static double DecodeMs; public static int DecodeCount;
    static readonly Dictionary<string, ImageTexture?> cache = new(System.StringComparer.OrdinalIgnoreCase);

    public static string Resource(string rel) => Path.Combine(GameDir, "RESOURCE", rel.Replace('\\', Path.DirectorySeparatorChar));

    /// <summary>"interfaces\mainback\mb3.tga" -> texture decoded from RESOURCE\Textures\interfaces\mainback\mb3.tga.tx</summary>
    public static ImageTexture? Texture(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (cache.TryGetValue(name, out var t)) return t;
        ImageTexture? tex = null;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (!prefetched.TryRemove(name, out var pre)) pre = DecodeImage(name);          // decoded ahead on worker threads (Prefetch) or here
            if (pre.img != null)
            {
                if (pre.alpha) alphaTex.Add(name);
                tex = ImageTexture.CreateFromImage(pre.img);
                // an HD copy reports the original's size: the interface code cuts its atlases in the original's pixels (officerstate.tga 64x16 bars,
                // guncharge, indicators ...); drawing still samples the full HD image
                if (hdOrig.TryRemove(name, out var o) && (o.X != pre.img.GetWidth() || o.Y != pre.img.GetHeight())) tex.SetSizeOverride(o);
            }
            else GD.PrintErr("texture not found: " + name);
        }
        catch (System.Exception e) { GD.PrintErr($"texture {name}: {e.Message}"); }
        cache[name] = tex;
        DecodeMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; DecodeCount++;
        return tex;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Image? img, bool alpha)> prefetched = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>File read + .tx decode + mipmaps: no scene or shared state is touched, so it may run on any thread.</summary>
    static (Image? img, bool alpha) DecodeImage(string name)
    {
        string p = Resource("Textures\\" + name + ".tx");
        if (!File.Exists(p)) return (null, false);
        if (HdTextures && HdImage(name) is { } hd) return hd;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var d = TxDecoder.Decode(File.ReadAllBytes(p));
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        bool alpha = false;
        for (int i = 3; i < d.Rgba.Length; i += 4) if (d.Rgba[i] < 250) { alpha = true; break; }
        var img = Image.CreateFromData(d.Width, d.Height, false, Image.Format.Rgba8, d.Rgba);
        MakeNormalMap(name, img);
        MakeGreenMap(name, img);
        BakeCavity(name, img);
        if (d.Width >= 16 && d.Height >= 16 && !name.StartsWith("interfaces", System.StringComparison.OrdinalIgnoreCase)) img.GenerateMipmaps();       // no shimmering at a distance
        if (Prof) GD.Print($"[load] texture {name} {d.Width}x{d.Height}: decode {(t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms, image+mips {(System.Diagnostics.Stopwatch.GetTimestamp() - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms");
        return (img, alpha);
    }

    /// <summary>settings.ini [game] HdTextures = 1 (default) | 0; env SEADOGS_NOHD=1 also turns them off.</summary>
    public static bool HdTextures = System.Environment.GetEnvironmentVariable("SEADOGS_NOHD") != "1";

    /// <summary>port\hd_textures: AI-upscaled (Real-ESRGAN, 2x) copies of the original textures as PNG, same relative path + ".png"
    /// ("characters\admiral.tga" -> hd_textures\characters\admiral.tga.png); made by tools\hd_textures.ps1, the originals stay untouched.</summary>
    static readonly string HdDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "hd_textures"));
    public static int HdLoaded;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Vector2I> hdOrig = new(System.StringComparer.OrdinalIgnoreCase);

    static (Image? img, bool alpha)? HdImage(string name)
    {
        string f = Path.Combine(HdDir, name.Replace('\\', Path.DirectorySeparatorChar) + ".png");
        if (!File.Exists(f)) return null;
        var img = Image.LoadFromFile(f);
        if (img == null || img.IsEmpty()) return null;
        try
        {
            using var fs = File.OpenRead(Resource("Textures\\" + name + ".tx"));
            var hb = new byte[12];
            if (fs.Read(hb, 0, 12) == 12) hdOrig[name] = new Vector2I(System.BitConverter.ToInt32(hb, 4), System.BitConverter.ToInt32(hb, 8));     // .tx header: flags, width, height
        }
        catch (System.Exception) { }
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        var d = img.GetData();
        bool alpha = false;
        for (int i = 3; i < d.Length; i += 4) if (d[i] < 250) { alpha = true; break; }
        MakeNormalMap(name, img);
        MakeGreenMap(name, img);
        BakeCavity(name, img);
        img.GenerateMipmaps();
        // model textures (characters, ships, locations) go to the GPU as DXT: 1/4..1/8 of the memory, so the 2x textures cost less than the originals did.
        // Code that reads the pixels back (world map, interface) never gets these, and the detail / cosmetics readers decompress.
        bool model = !name.Contains('\\') || name.StartsWith("characters\\", System.StringComparison.OrdinalIgnoreCase) || name.StartsWith("ships\\", System.StringComparison.OrdinalIgnoreCase);
        if (model && HdCompress) img.Compress(Image.CompressMode.S3Tc, Image.CompressSource.Generic);
        if (System.Threading.Interlocked.Increment(ref HdLoaded) == 1) GD.Print($"[hd] HD textures from {HdDir} (first: {name} {img.GetWidth()}x{img.GetHeight()}, {img.GetFormat()})");
        return (img, alpha);
    }

    public static bool HdCompress = System.Environment.GetEnvironmentVariable("SEADOGS_HDRAW") != "1";

    /// <summary>Relief normal maps of the location textures, made from their own brightness (dark seams, cracks and pebbles become grooves):
    /// the sun then gives the ground, walls and planks volume. settings.ini [game] NormalMaps = 0 or env SEADOGS_NONORMALS=1 turns them off.</summary>
    public static bool NormalMaps = System.Environment.GetEnvironmentVariable("SEADOGS_NONORMALS") != "1";
    public static float NormalStrength = 3f;
    /// <summary>Strength of the terrain's relief normal map (from the tiled bump_land detail); env SEADOGS_GROUNDRELIEF (0 = off).</summary>
    public static float GroundRelief = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_GROUNDRELIEF"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var grf) ? grf : 6f;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Image> normalImg = new(System.StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, ImageTexture?> normalTex = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>Parallax: the same brightness as a height map (StandardMaterial3D deep parallax): the grooves of paving, planks and stone sink in and shift with
    /// the view, not only shade. settings.ini [game] Parallax = 0 or env SEADOGS_NOPARALLAX=1 turns it off.</summary>
    public static bool Parallax = System.Environment.GetEnvironmentVariable("SEADOGS_NOPARALLAX") != "1";
    public static float ParallaxScale = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_PARALLAX"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var ps) ? ps : 2f;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Image> heightImg = new(System.StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, ImageTexture?> heightTex = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>The parallax height map of a location texture (null: none). Main thread.</summary>
    public static ImageTexture? HeightMap(string name)
    {
        if (heightTex.TryGetValue(name, out var t)) return t;
        t = heightImg.TryRemove(name, out var img) ? ImageTexture.CreateFromImage(img) : null;
        if (t != null || !heightImg.ContainsKey(name)) heightTex[name] = t;
        return t;
    }

    /// <summary>Cavity: the location textures get their hollows darkened and their raised parts lightened (a local contrast of the brightness over ~1/100 of the
    /// texture, tiling), baked into the colour: depth in any weather, where the sun-only normal maps do nothing under clouds or in shade. SEADOGS_NOCAVITY=1 turns it off.</summary>
    public static bool Cavity = System.Environment.GetEnvironmentVariable("SEADOGS_NOCAVITY") != "1";
    public static float CavityStrength = 1.3f;
    static readonly System.Text.RegularExpressions.Regex NoRelief = new("bump|caust|corona|glow|explos|splash|blast|spark|particle|sky|water|sea|foam|spark|fire|smoke|flare|light|shadow|sun|moon|star|cloud|reflect|env",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    static bool IsReliefTexture(string name, Image img) => !name.Contains('\\') && img.GetWidth() >= 64 && img.GetHeight() >= 64 && !NoRelief.IsMatch(name);

    /// <summary>Rgba8 image, no mipmaps: multiplies the colour by 1 + k (L - blur(L)), clamped, L = brightness.</summary>
    static void BakeCavity(string name, Image img)
    {
        if (!Cavity || !NormalMaps || !IsReliefTexture(name, img) || img.GetFormat() != Image.Format.Rgba8 || img.HasMipmaps()) return;
        int w = img.GetWidth(), h = img.GetHeight();
        var d = img.GetData();
        var l = new float[w * h];
        for (int i = 0; i < l.Length; i++) l[i] = (0.299f * d[i * 4] + 0.587f * d[i * 4 + 1] + 0.114f * d[i * 4 + 2]) / 255f;
        int r = System.Math.Max(2, System.Math.Max(w, h) / 100);
        var b = BoxBlur(BoxBlur(l, w, h, r), w, h, r);              // two box passes ~ a gaussian; wraps (the textures tile)
        for (int i = 0; i < l.Length; i++)
        {
            float f = System.Math.Clamp(1f + CavityStrength * (l[i] - b[i]), 0.6f, 1.4f);
            for (int c = 0; c < 3; c++) d[i * 4 + c] = (byte)System.Math.Clamp(d[i * 4 + c] * f, 0f, 255f);
        }
        img.SetData(w, h, false, Image.Format.Rgba8, d);
    }

    static float[] BoxBlur(float[] s, int w, int h, int r)
    {
        var tmp = new float[s.Length]; var o = new float[s.Length]; float inv = 1f / (2 * r + 1);
        for (int y = 0; y < h; y++)
        {
            int row = y * w; float acc = 0;
            for (int k = -r; k <= r; k++) acc += s[row + ((k % w) + w) % w];
            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = acc * inv;
                acc += s[row + (x + r + 1) % w] - s[row + ((x - r) % w + w) % w];
            }
        }
        for (int x = 0; x < w; x++)
        {
            float acc = 0;
            for (int k = -r; k <= r; k++) acc += tmp[(((k % h) + h) % h) * w + x];
            for (int y = 0; y < h; y++)
            {
                o[y * w + x] = acc * inv;
                acc += tmp[((y + r + 1) % h) * w + x] - tmp[(((y - r) % h + h) % h) * w + x];
            }
        }
        return o;
    }

    /// <summary>How much grass a location texture shows, on a 64x64 grid over its uv (0..1 per cell; tiles): AutoGrass plants real blades where it is green.</summary>
    /// The terrain of most outdoor locations has no tiled ground texture: its colour is the big baked lightmap (lighting\<set>\...\shadow.tga, unique uv over
    /// the whole island part), sampled at 256x256.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (float[] map, int n)> greenMap = new(System.StringComparer.OrdinalIgnoreCase);
    public static (float[] map, int n)? GreenMap(string name) => greenMap.TryGetValue(name, out var g) ? g : null;
    static bool IsTerrainMap(string name) => name.StartsWith("lighting\\", System.StringComparison.OrdinalIgnoreCase) && name.EndsWith("shadow.tga", System.StringComparison.OrdinalIgnoreCase);

    static void MakeGreenMap(string name, Image img)
    {
        bool terrain = IsTerrainMap(name);
        if (!AutoGrass.Enabled || !(terrain || IsReliefTexture(name, img)) || img.GetFormat() != Image.Format.Rgba8) return;
        int w = img.GetWidth(), h = img.GetHeight(), n = System.Math.Min(terrain ? 256 : 64, System.Math.Min(w, h));
        var d = img.GetData();
        var sum = new float[n * n * 3]; var cnt = new int[n * n];
        int step = System.Math.Max(1, System.Math.Min(w, h) / (n * 4));     // enough samples per cell, not every pixel of a 2048 texture
        for (int y = 0; y < h; y += step)
        {
            int cy = y * n / h;
            for (int x = 0; x < w; x += step)
            {
                int c = cy * n + x * n / w, o = (y * w + x) * 4;
                sum[c * 3] += d[o]; sum[c * 3 + 1] += d[o + 1]; sum[c * 3 + 2] += d[o + 2]; cnt[c]++;
            }
        }
        var g = new float[n * n]; float tot = 0;
        for (int c = 0; c < g.Length; c++)
        {
            if (cnt[c] == 0) continue;
            float r = sum[c * 3] / cnt[c] / 255f, gg = sum[c * 3 + 1] / cnt[c] / 255f, b = sum[c * 3 + 2] / cnt[c] / 255f;
            g[c] = AutoGrass.Greenness(r, gg, b); tot += g[c];
        }
        if (tot > (terrain ? 0.5f : 0.25f * g.Length)) greenMap[name] = (g, n);          // a tiled texture only when it is mostly grass (not a mossy roof or wall)          // textures without any green need no map
    }

    /// <summary>Location textures lie directly in RESOURCE\Textures (no folder in the name).</summary>
    static void MakeNormalMap(string name, Image src)
    {
        if (!NormalMaps || !IsReliefTexture(name, src)) return;
        var h = (Image)src.Duplicate();
        if (h.HasMipmaps()) h.ClearMipmaps();
        while (h.GetWidth() > 1024 || h.GetHeight() > 1024) h.Resize(h.GetWidth() / 2, h.GetHeight() / 2, Image.Interpolation.Bilinear);      // the relief needs no more than 1024
        h.Convert(Image.Format.L8);                                     // the brightness is the height
        if (Parallax)
        {
            var hh = (Image)h.Duplicate();
            hh.GenerateMipmaps();
            heightImg[name] = hh;
        }
        h.BumpMapToNormalMap(NormalStrength);
        h.GenerateMipmaps();
        if (HdCompress) h.Compress(Image.CompressMode.S3Tc, Image.CompressSource.Normal);
        normalImg[name] = h;
    }

    /// <summary>The relief normal map of a location texture (null: none, e.g. not a location texture or turned off). Main thread.</summary>
    public static ImageTexture? NormalMap(string name)
    {
        if (normalTex.TryGetValue(name, out var t)) return t;
        t = normalImg.TryRemove(name, out var img) ? ImageTexture.CreateFromImage(img) : null;
        if (t != null || !normalImg.ContainsKey(name)) normalTex[name] = t;
        return t;
    }

    /// <summary>Decodes the textures that are not loaded yet on all cores; Texture() then only uploads them. Call from the main thread (a model's materials before it is built).</summary>
    public static void Prefetch(IEnumerable<string> names)
    {
        var todo = new List<string>();
        foreach (var n in names) if (!string.IsNullOrWhiteSpace(n) && !cache.ContainsKey(n) && !prefetched.ContainsKey(n) && !todo.Contains(n)) todo.Add(n);
        if (todo.Count < 2 || System.Environment.GetEnvironmentVariable("SEADOGS_NOPREFETCH") != null) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        System.Threading.Tasks.Parallel.ForEach(todo, n =>
        {
            try { prefetched[n] = DecodeImage(n); } catch (System.Exception e) { GD.PrintErr($"texture {n}: {e.Message}"); }
        });
        if (Prof) GD.Print($"[load] prefetched {todo.Count} textures in {(System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms");
    }

    static Dictionary<string, string>? texIndex;
    static readonly HashSet<string> alphaTex = new(System.StringComparer.OrdinalIgnoreCase);

    public static bool HasAlpha(string name) => alphaTex.Contains(name);

    /// <summary>Find a texture by bare file name ("deck.tga") in a preferred folder, the Textures root, or anywhere below it.</summary>
    public static string? FindTexture(string file, string? preferDir)
    {
        string root = Resource("Textures");
        if (preferDir != null)
        {
            string rel = preferDir.TrimEnd((char)92) + (char)92 + file;
            if (File.Exists(Path.Combine(root, rel + ".tx"))) return rel;
        }
        if (File.Exists(Path.Combine(root, file + ".tx"))) return file;
        if (texIndex == null)
        {
            texIndex = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(root, "*.tx", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, f);
                rel = rel.Substring(0, rel.Length - 3);
                texIndex.TryAdd(Path.GetFileName(rel), rel);
            }
        }
        return texIndex.TryGetValue(file, out var r) ? r : null;
    }

    /// <summary>All textures in a folder, e.g. "interfaces\mainback" -> list of "interfaces\mainback\x.tga".</summary>
    public static List<string> TexturesIn(string dir)
    {
        var r = new List<string>();
        string d = Resource("Textures\\" + dir);
        if (!Directory.Exists(d)) return r;
        foreach (var f in Directory.GetFiles(d, "*.tx"))
            r.Add(dir.TrimEnd('\\') + "\\" + Path.GetFileNameWithoutExtension(f));   // drops ".tx", keeps ".tga"
        return r;
    }
}
