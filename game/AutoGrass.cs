using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace SeaDogs;

/// <summary>
/// Real grass where the ground texture only paints it (port addition, not in the original): the location's level grass (*.grs, <see cref="GrassView"/>)
/// covers a few hand-painted patches; the rest of the green ground was flat. Here the upward-facing triangles of the outdoor location models are sampled
/// against the green map of their texture (<see cref="GameAssets.GreenMap"/>: how green the texture is at that uv) and blades are planted at the density of the
/// original grass maps (~12 per m²) where it is green; brown roads, sand and stone stay bare. The result is an in-memory .grs drawn by a second GrassView with
/// the original grass shader (wind, characters pushing it aside, LOD, light). Blocks the level's own grass map already fills are skipped.
/// settings.ini [game] AutoGrass = 0 or env SEADOGS_NOAUTOGRASS=1 turns it off; SEADOGS_AUTOGRASS_DENSITY overrides the density.
/// </summary>
public static class AutoGrass
{
    public static bool Enabled = System.Environment.GetEnvironmentVariable("SEADOGS_NOAUTOGRASS") != "1";
    public static float Density = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_AUTOGRASS_DENSITY"), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 12f;
    static readonly bool Dbg = System.Environment.GetEnvironmentVariable("SEADOGS_AUTOGRASS_LOG") == "1";
    const int MaxBlades = 220000;
    const float MinUp = 0.72f;          // steeper ground (cliffs) gets none

    /// <summary>0..1: how much an average colour looks like grass (green clearly above red and blue, not too dark).</summary>
    public static float Greenness(float r, float g, float b)
    {
        if (g < 0.1f) return 0f;
        float s = (g - MathF.Max(r, b * 0.95f)) / g;          // relative green dominance
        float k = Math.Clamp((s - 0.015f) / 0.1f, 0f, 1f);
        return k * k * (3f - 2f * k);
    }

    struct Blade { public float X, Y, Z; }

    /// <summary>Builds the generated grass of the given (in-tree) models; null when nothing is green. existing: the level's own grass (its blocks are skipped).</summary>
    public static GrassView? Build(StormScript.Runtime.Interp it, IEnumerable<Node3D> models, GrassView? existing, string? texName)
    {
        if (!Enabled) return null;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var rnd = new Random(12345);
        var blades = new List<Blade>();
        int tris = 0;
        foreach (var model in models)
            foreach (var n in model.FindChildren("*", "MeshInstance3D", true, false))
            {
                var mi = (MeshInstance3D)n;
                if (!mi.IsVisibleInTree() || mi.Mesh is not ArrayMesh mesh) continue;
                var xf = mi.GlobalTransform;
                for (int si = 0; si < mesh.GetSurfaceCount(); si++)
                {
                    if ((mi.GetSurfaceOverrideMaterial(si) ?? mesh.SurfaceGetMaterial(si)) is not BaseMaterial3D m || !m.HasMeta("rel")) continue;
                    if (m.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue;      // leaves, fences, nets
                    string rel = m.GetMeta("rel").AsString();
                    if (Dbg) GD.Print($"[autograss] {mi.Name} #{si} {rel} alpha={GameAssets.HasAlpha(rel)} green={(GameAssets.GreenMap(rel) is { } g0 ? System.Linq.Enumerable.Average(g0.map) : -1):0.00}");
                    if (GameAssets.HasAlpha(rel) || GameAssets.GreenMap(rel) is not { } gm) continue;
                    var arr = mesh.SurfaceGetArrays(si);
                    var vs = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    var uvv = arr[(int)Mesh.ArrayType.TexUV];
                    if (uvv.VariantType == Variant.Type.Nil) continue;
                    var uvs = uvv.AsVector2Array();
                    var iv = arr[(int)Mesh.ArrayType.Index];
                    int[] idx = iv.VariantType == Variant.Type.Nil ? Seq(vs.Length) : iv.AsInt32Array();
                    for (int t = 0; t + 2 < idx.Length; t += 3)
                    {
                        Vector3 a = xf * vs[idx[t]], b = xf * vs[idx[t + 1]], c = xf * vs[idx[t + 2]];
                        var cr = (b - a).Cross(c - a);
                        float len = cr.Length();
                        if (len < 1e-6f || MathF.Abs(cr.Y) / len < MinUp) continue;
                        float area = len * 0.5f;
                        tris++;
                        float expect = area * Density;
                        int k = (int)expect + (rnd.NextSingle() < expect - (int)expect ? 1 : 0);
                        Vector2 ua = uvs[idx[t]], ub = uvs[idx[t + 1]], uc = uvs[idx[t + 2]];
                        for (int i = 0; i < k; i++)
                        {
                            float r1 = rnd.NextSingle(), r2 = rnd.NextSingle();
                            if (r1 + r2 > 1f) { r1 = 1f - r1; r2 = 1f - r2; }
                            var uv = ua + (ub - ua) * r1 + (uc - ua) * r2;
                            if (rnd.NextSingle() >= Sample(gm, uv)) continue;
                            var p = a + (b - a) * r1 + (c - a) * r2;
                            blades.Add(new Blade { X = p.X, Y = p.Y, Z = -p.Z });     // engine space
                        }
                    }
                }
            }
        if (blades.Count == 0) { GD.Print($"[autograss] no green ground ({tris} upward triangles)"); return null; }

        // the level's own grass keeps its blocks
        if (existing != null && existing.Covered.Count > 0)
            blades.RemoveAll(bl => existing.Covered.Contains(((int)MathF.Floor(bl.X), (int)MathF.Floor(bl.Z))));
        int found = blades.Count;
        if (blades.Count > MaxBlades)          // keep a random subset: thinner, but evenly
        {
            for (int i = 0; i < MaxBlades; i++) { int j = i + rnd.Next(blades.Count - i); (blades[i], blades[j]) = (blades[j], blades[i]); }
            blades.RemoveRange(MaxBlades, blades.Count - MaxBlades);
        }
        if (blades.Count == 0) return null;

        // the .grs layout: 1 m blocks over the bounding box, blades sorted by block
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var bl in blades) { minX = MathF.Min(minX, bl.X); maxX = MathF.Max(maxX, bl.X); minZ = MathF.Min(minZ, bl.Z); maxZ = MathF.Max(maxZ, bl.Z); }
        float sx = MathF.Floor(minX), sz = MathF.Floor(minZ);
        int mx = (int)(maxX - sx) + 1, mz = (int)(maxZ - sz) + 1;
        var lists = new Dictionary<int, List<Blade>>();
        foreach (var bl in blades)
        {
            int bx = Math.Clamp((int)(bl.X - sx), 0, mx - 1), bz = Math.Clamp((int)(bl.Z - sz), 0, mz - 1);
            int key = bz * mx + bx;
            if (!lists.TryGetValue(key, out var l)) lists[key] = l = new();
            l.Add(bl);
        }
        var ms = new MemoryStream(28 + mx * mz * 28 + blades.Count * 8);
        var w = new BinaryWriter(ms);
        w.Write(0x73737247u); w.Write(0x312E3030u); w.Write(mx); w.Write(mz); w.Write(sx); w.Write(sz); w.Write(blades.Count);
        int start = 0;
        for (int key = 0; key < mx * mz; key++)
        {
            if (!lists.TryGetValue(key, out var l)) { w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0f); w.Write(0f); continue; }
            float y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var bl in l) { y0 = MathF.Min(y0, bl.Y); y1 = MathF.Max(y1, bl.Y); }
            int c = l.Count;
            w.Write(start); w.Write(c); w.Write(c * 3 / 4); w.Write(c / 2); w.Write(c / 4); w.Write(y0); w.Write(y1);
            start += c;
        }
        for (int key = 0; key < mx * mz; key++)
        {
            if (!lists.TryGetValue(key, out var l)) continue;
            int bx = key % mx, bz = key / mx;
            foreach (var bl in l)
            {
                w.Write((byte)Math.Clamp((int)((bl.X - sx - bx) * 32f), 0, 31));
                w.Write((byte)Math.Clamp((int)((bl.Z - sz - bz) * 32f), 0, 31));
                w.Write((byte)(rnd.Next(16) | rnd.Next(6, 16) << 4));       // width | height (no stubs)
                w.Write((byte)(rnd.Next(16) | rnd.Next(16) << 4));          // angle | atlas frame
                w.Write(bl.Y);
            }
        }
        w.Flush();
        var g = new GrassView(it) { Name = "AutoGrass" };
        if (!g.LoadBytes(ms.ToArray(), "autograss", texName)) { g.Free(); return null; }
        GD.Print($"[autograss] {blades.Count} blades (green {found}) on {tris} upward triangles, {(System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms");
        return g;
    }

    static int[] Seq(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = i; return a; }

    static float Sample((float[] map, int n) g, Vector2 uv)
    {
        var gm = g.map; int n = g.n;
        float u = uv.X - MathF.Floor(uv.X), v = uv.Y - MathF.Floor(uv.Y);
        int x = Math.Clamp((int)(u * n), 0, n - 1), y = Math.Clamp((int)(v * n), 0, n - 1);
        return gm[y * n + x];
    }
}
