using System;
using System.Collections.Generic;
using Godot;
using StormScript.Formats;

namespace SeaDogs;

/// <summary>Turns a .gm file into Godot meshes. Direct3D is left-handed: z is negated on the way.</summary>
public static class ModelFactory
{
    public static double TotalBuildMs; public static int BuildCount;       // SEADOGS_PROF: all ModelFactory.Build calls so far
    public static float LightGain = 2.0f;   // the original modulates vertex lighting x2 (128 = neutral)

    public static Node3D Build(GmFile g, string name, string? texturesPath, Color[]? vertexColors, string? shadowPath = null, float relief = 0f)
    {
        long tB = System.Diagnostics.Stopwatch.GetTimestamp();
        var root = new Node3D { Name = name };
        PrefetchTextures(g, texturesPath, shadowPath);
        var matCache = new Dictionary<int, StandardMaterial3D>();
        for (int oi = 0; oi < g.Objects.Count; oi++)
        {
            var o = g.Objects[oi];
            var m = g.ExtractObject(o);
            if (m == null) continue;
            if (System.Environment.GetEnvironmentVariable("SEADOGS_MATLOG") != null) Godot.GD.Print($"[obj] {name}/{o.Name} vbType {g.Buffers[o.VertexBuff].Type} mat {o.Material} tex {g.Materials[o.Material].Textures[0]} t1 {g.Materials[o.Material].Textures[1]}");
            int n = m.Pos.Length / 3;
            var verts = new Vector3[n];
            var norms = new Vector3[n];
            var uvs = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                verts[i] = new Vector3(m.Pos[i * 3], m.Pos[i * 3 + 1], -m.Pos[i * 3 + 2]);
                norms[i] = new Vector3(m.Normal[i * 3], m.Normal[i * 3 + 1], -m.Normal[i * 3 + 2]);
                uvs[i] = new Vector2(m.Uv[i * 2], m.Uv[i * 2 + 1]);
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            arrays[(int)Mesh.ArrayType.Normal] = norms;
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
            var uv2 = new Vector2[n];                                                       // detail layer: one repeat per DetailMetres of ground (engine: second texture "bump_land")
            for (int i = 0; i < n; i++)
            {
                // projected along the dominant axis of the normal, so that walls and cliffs do not get stretched streaks (a top-down projection smears on vertical faces)
                var nn = norms[i]; float ax = Math.Abs(nn.X), ay = Math.Abs(nn.Y), az = Math.Abs(nn.Z);
                uv2[i] = (ay >= ax && ay >= az ? new Vector2(verts[i].X, verts[i].Z) : ax >= az ? new Vector2(verts[i].Z, verts[i].Y) : new Vector2(verts[i].X, verts[i].Y)) / DetailMetres;
            }
            if (m.Uv2 != null && !NoDetail && o.Material >= 0 && o.Material < g.Materials.Count && g.Materials[o.Material].Textures[1] is { } t1n && !t1n.StartsWith("bump_land", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < n; i++) uv2[i] = new Vector2(m.Uv2[i * 2], m.Uv2[i * 2 + 1]);       // the model's own second UV set: the dirt / stain overlay (govno.tga) of the houses
            }
            arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
            arrays[(int)Mesh.ArrayType.Index] = m.Index;
            bool lit = false;
            if (vertexColors != null && m.FirstGlobalVertex + n <= vertexColors.Length)
            {
                var cs = new Color[n];
                for (int i = 0; i < n; i++)
                {
                    var c = vertexColors[m.FirstGlobalVertex + i];
                    float k = relief > 0f ? 1f - relief * 0.5f + relief * Math.Max(0f, norms[i].Normalized().Dot(ReliefSun)) : 1f;     // slopes facing the light are brighter, the others fall into shade: volume where the baked light is flat
                    cs[i] = new Color(Math.Min(c.R * LightGain * k, 1f), Math.Min(c.G * LightGain * k, 1f), Math.Min(c.B * LightGain * k, 1f));
                }
                arrays[(int)Mesh.ArrayType.Color] = cs;
                lit = true;
            }
            if (GameAssets.NormalMaps && m.Index != null) arrays[(int)Mesh.ArrayType.Tangent] = Tangents(verts, norms, uvs, m.Index);      // for the relief normal maps of the location textures (GameAssets.NormalMap, SunShadows.MakeShaded)
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (!matCache.TryGetValue(o.Material, out var mat))
                matCache[o.Material] = mat = MakeMaterial(g, o.Material, texturesPath, lit, shadowPath);
            mesh.SurfaceSetMaterial(0, mat);
            var mi = new MeshInstance3D { Mesh = mesh, Name = string.IsNullOrEmpty(o.Name) ? $"obj{oi}" : o.Name };
            if (System.Environment.GetEnvironmentVariable("SEADOGS_NOSHADOWHIDE") == null && IsShadowMaterial(g, o.Material) && string.IsNullOrEmpty(shadowPath)) mi.Visible = false;
            root.AddChild(mi);
        }
        if (GameAssets.Prof) { TotalBuildMs += (System.Diagnostics.Stopwatch.GetTimestamp() - tB) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; BuildCount++; }
        return root;
    }

    /// <summary>Per-vertex tangents (Lengyel: accumulated per triangle from the UV derivatives, orthogonalised to the normal) in Godot's layout: xyz + the binormal
    /// sign w, where Godot's binormal = cross(normal, tangent) * w points against dP/dv (as its MikkTSpace import stores it).</summary>
    static float[] Tangents(Vector3[] p, Vector3[] n, Vector2[] uv, int[] idx)
    {
        int vc = p.Length;
        var t = new Vector3[vc]; var b = new Vector3[vc];
        for (int k = 0; k + 2 < idx.Length; k += 3)
        {
            int i0 = idx[k], i1 = idx[k + 1], i2 = idx[k + 2];
            if (i0 >= vc || i1 >= vc || i2 >= vc) continue;
            var e1 = p[i1] - p[i0]; var e2 = p[i2] - p[i0];
            var d1 = uv[i1] - uv[i0]; var d2 = uv[i2] - uv[i0];
            float det = d1.X * d2.Y - d2.X * d1.Y;
            if (Math.Abs(det) < 1e-12f) continue;
            float r = 1f / det;
            var sd = (e1 * d2.Y - e2 * d1.Y) * r;          // dP/du
            var td = (e2 * d1.X - e1 * d2.X) * r;          // dP/dv
            t[i0] += sd; t[i1] += sd; t[i2] += sd;
            b[i0] += td; b[i1] += td; b[i2] += td;
        }
        var res = new float[vc * 4];
        for (int i = 0; i < vc; i++)
        {
            var nn = n[i].Normalized();
            var tt = t[i] - nn * nn.Dot(t[i]);
            if (tt.LengthSquared() < 1e-12f) tt = Math.Abs(nn.X) < 0.9f ? nn.Cross(Vector3.Right) : nn.Cross(Vector3.Up);
            tt = tt.Normalized();
            float w = nn.Cross(tt).Dot(-b[i]) < 0f ? -1f : 1f;
            res[i * 4] = tt.X; res[i * 4 + 1] = tt.Y; res[i * 4 + 2] = tt.Z; res[i * 4 + 3] = w;
        }
        return res;
    }

    /// <summary>Bounding box of all mesh children (in the node's parent space).</summary>
    public static Aabb Bounds(Node3D n)
    {
        bool any = false;
        Aabb r = default;
        foreach (var c in n.GetChildren())
            if (c is MeshInstance3D mi)
            {
                var b = mi.Transform * mi.Mesh.GetAabb();
                r = any ? r.Merge(b) : b;
                any = true;
            }
        return r;
    }

    /// <summary>The texture of a material (same lookup as MakeMaterial).</summary>
    static string? TextureOf(GmFile g, int index, string? texturesPath, string? shadowPath)
    {
        string? file = index >= 0 && index < g.Materials.Count ? g.Materials[index].Textures[0] : null;
        if (file == null) return null;
        if (file.Equals("shadow.tga", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(shadowPath))
        {
            string cand = shadowPath.TrimEnd((char)92) + (char)92 + file;
            if (System.IO.File.Exists(GameAssets.Resource("Textures" + (char)92 + cand + ".tx"))) return cand;
        }
        return GameAssets.FindTexture(file, string.IsNullOrEmpty(texturesPath) ? null : texturesPath);
    }

    static void PrefetchTextures(GmFile g, string? texturesPath, string? shadowPath)
    {
        var names = new List<string>();
        var seen = new HashSet<int>();
        foreach (var o in g.Objects)
            if (seen.Add(o.Material) && TextureOf(g, o.Material, texturesPath, shadowPath) is { } rel) names.Add(rel);
        GameAssets.Prefetch(names);
    }

    /// <summary>"shadow.tga" materials are the engine's shadow-blob layer (drawn blended by a special technique): not shown as opaque geometry.</summary>
    static bool IsShadowMaterial(GmFile g, int index)
        => index >= 0 && index < g.Materials.Count && string.Equals(g.Materials[index].Textures[0], "shadow.tga", StringComparison.OrdinalIgnoreCase);

    static readonly Vector3 ReliefSun = new Vector3(-0.45f, 0.75f, 0.35f).Normalized();
    const float DetailMetres = 4.5f;          // was 7: a finer grain of the ground close up (port: more detail than the original's stretched texture)
    static readonly float DirtSoft = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_DIRT"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dsf) ? dsf : 0.4f;      // contrast of the second-texture dirt overlay (1 = full)
    static readonly bool NoDetail = System.Environment.GetEnvironmentVariable("SEADOGS_NODETAIL") != null;
    static readonly Dictionary<string, ImageTexture?> detailTex = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The land materials carry a grey detail map as second texture: multiplied over the base texture (normalised to a mean of 1) so that close ground stays sharp.</summary>
    static ImageTexture? DetailTexture(string file, float soft = 0.3f, bool grey = false)
    {
        string ck = file + "|" + soft + "|" + grey;
        if (detailTex.TryGetValue(ck, out var t)) return t;
        ImageTexture? r = null;
        string? rel = GameAssets.FindTexture(file, null);
        if (rel != null && GameAssets.Texture(rel) is { } src && src.GetImage() is { } img)
        {
            img = (Image)img.Duplicate();
            if (img.IsCompressed()) img.Decompress();
            img.ClearMipmaps();
            img.Convert(Image.Format.Rgba8);
            var d = img.GetData(); long sum = 0; int cnt = d.Length / 4;
            for (int i = 0; i < d.Length; i += 4) sum += d[i] + d[i + 1] + d[i + 2];
            if (grey) for (int i = 0; i < d.Length; i += 4) { byte gl = (byte)(0.299f * d[i] + 0.587f * d[i + 1] + 0.114f * d[i + 2]); d[i] = d[i + 1] = d[i + 2] = gl; }      // no colour of its own: the dirt only darkens
            float mean = Math.Max(1f, sum / (3f * cnt)), k = 255f / mean;
            for (int i = 0; i < d.Length; i += 4) for (int c = 0; c < 3; c++) d[i + c] = (byte)Math.Clamp(255f + (d[i + c] * k - 255f) * soft, 0f, 255f);      // normalised to a mean of 1, then softened: only the fine grain, no dark blotches
            if (!grey && GameAssets.NormalMaps && GameAssets.GroundRelief > 0f) Emboss(d, img.GetWidth(), img.GetHeight(), GameAssets.GroundRelief * 0.2f);
            var n = Image.CreateFromData(img.GetWidth(), img.GetHeight(), false, Image.Format.Rgba8, d);
            n.GenerateMipmaps();
            r = ImageTexture.CreateFromImage(n);
        }
        detailTex[ck] = r;
        return r;
    }

    /// <summary>The ground grain lit by a fixed light from the upper left, baked into the detail (brightness = height): the clods and pebbles keep their volume
    /// under clouds and in shade, where the sun-only normal map does nothing. Tiles (wraps).</summary>
    static void Emboss(byte[] d, int w, int h, float k)
    {
        var l = new float[w * h];
        for (int i = 0; i < l.Length; i++) l[i] = (0.299f * d[i * 4] + 0.587f * d[i * 4 + 1] + 0.114f * d[i * 4 + 2]) / 255f;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int xl = (x + w - 1) % w, xr = (x + 1) % w, yu = (y + h - 1) % h, yd = (y + 1) % h;
                float gx = l[y * w + xr] - l[y * w + xl], gy = l[yd * w + x] - l[yu * w + x];
                float f = Math.Clamp(1f + k * (-gx - gy) * 4f, 0.55f, 1.45f);
                int o = (y * w + x) * 4;
                for (int c = 0; c < 3; c++) d[o + c] = (byte)Math.Clamp(d[o + c] * f, 0f, 255f);
            }
    }

    static readonly Dictionary<string, ImageTexture?> detailNorm = new(StringComparer.OrdinalIgnoreCase);
    static ImageTexture? flatNormal;
    static ImageTexture FlatNormal()
    {
        if (flatNormal != null) return flatNormal;
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(new Color(0.5f, 0.5f, 1f));
        return flatNormal = ImageTexture.CreateFromImage(img);
    }

    /// <summary>A normal map of a detail texture's brightness (bump_land: the tiled grain of the ground).</summary>
    static ImageTexture? DetailNormal(string file)
    {
        if (detailNorm.TryGetValue(file, out var t)) return t;
        ImageTexture? r = null;
        string? rel = GameAssets.FindTexture(file, null);
        if (rel != null && GameAssets.Texture(rel) is { } src && src.GetImage() is { } img)
        {
            img = (Image)img.Duplicate();
            if (img.IsCompressed()) img.Decompress();
            img.ClearMipmaps();
            img.Convert(Image.Format.L8);
            img.BumpMapToNormalMap(GameAssets.GroundRelief);
            img.GenerateMipmaps();
            r = ImageTexture.CreateFromImage(img);
        }
        detailNorm[file] = r;
        return r;
    }

    public static readonly bool ForwardPlus = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

    public static StandardMaterial3D MakeMaterial(GmFile g, int index, string? texturesPath, bool lit, string? shadowPath = null)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            VertexColorUseAsAlbedo = lit,
            VertexColorIsSrgb = ForwardPlus,                    // Forward+ lights in linear space: the baked vertex light is sRGB-coded (Compatibility shows the raw value)
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        string? file = index >= 0 && index < g.Materials.Count ? g.Materials[index].Textures[0] : null;
        if (file != null)
        {
            mat.SetMeta("tex", file);                          // the texture file name (NightGlow finds the window materials by it)
            string? rel = null;
            if (file.Equals("shadow.tga", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(shadowPath))
            {
                // the baked ground/lightmap texture of a location lives in the lighting folder (shadowPath = "lighting\day\<models path>")
                string cand = shadowPath.TrimEnd((char)92) + (char)92 + file;
                if (System.IO.File.Exists(GameAssets.Resource("Textures" + (char)92 + cand + ".tx"))) rel = cand;
                else Godot.GD.Print("[model] shadow texture candidate missing: " + cand);
            }
            rel ??= GameAssets.FindTexture(file, string.IsNullOrEmpty(texturesPath) ? null : texturesPath);
            if (rel != null)
            {
                mat.AlbedoTexture = GameAssets.Texture(rel);
                mat.SetMeta("rel", rel);                      // the texture path: SunShadows.MakeShaded looks up its relief normal map
                if (GameAssets.HasAlpha(rel)) mat.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                if (System.Environment.GetEnvironmentVariable("SEADOGS_MATLOG") != null) Godot.GD.Print($"[mat] #{index} {file} -> {rel} alpha={GameAssets.HasAlpha(rel)} lit={lit} t1={g.Materials[index].Textures[1]} t2={g.Materials[index].Textures[2]} t3={g.Materials[index].Textures[3]}");
            }
            else Godot.GD.PrintErr("[model] texture not found: " + file);
            if (!NoDetail && lit && index >= 0 && index < g.Materials.Count && g.Materials[index].Textures[1] is { } dn && dn.StartsWith("bump_land", StringComparison.OrdinalIgnoreCase)
                && !(file.Equals("shadow.tga", StringComparison.OrdinalIgnoreCase)) && DetailTexture(dn, 0.45f) is { } dt)
            {
                mat.DetailEnabled = true; mat.DetailAlbedo = dt; mat.DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul; mat.DetailUVLayer = BaseMaterial3D.DetailUV.UV2;
                // the ground's relief: a normal map of the same tiled detail (its colour is the lighting map, which has no texture grain to take a relief from).
                // A detail normal needs the material's own normal mapping on: a flat one.
                if (GameAssets.NormalMaps && GameAssets.GroundRelief > 0f && DetailNormal(dn) is { } dnm)
                {
                    mat.NormalEnabled = true; mat.NormalTexture = FlatNormal(); mat.NormalScale = 1f; mat.DetailNormal = dnm;
                }
            }
            else if (!NoDetail && lit && index >= 0 && index < g.Materials.Count && g.Materials[index].Textures[1] is { } t1o && !t1o.StartsWith("bump_land", StringComparison.OrdinalIgnoreCase)
                && !file.Equals("shadow.tga", StringComparison.OrdinalIgnoreCase) && DetailTexture(t1o, DirtSoft, true) is { } dt2)
            {
                // the second texture of the material (govno.tga = a dirt / stain atlas, vertex uv1), modulate2x in the engine: the walls get their stains and grain back
                mat.DetailEnabled = true; mat.DetailAlbedo = dt2; mat.DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul; mat.DetailUVLayer = BaseMaterial3D.DetailUV.UV2;
            }
        }
        return mat;
    }
}
