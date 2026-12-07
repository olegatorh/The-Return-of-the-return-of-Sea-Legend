using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Where rain cannot fall in a land location: a top-down map of the location's static surfaces (roofs, decks, ceilings, the ground), up to 4 height layers per
/// 0.5 m cell. A drop (WeatherFx rain shader) is hidden when a surface lies above it within <see cref="Span"/> metres: no rain inside a ship's cabin, under the
/// quarterdeck, in a house or under a balcony. The original engine's rain had no such test, but it did not fall where the location had no weather; the port's
/// ship-deck and boarding locations do have weather (docs/CHANGES_FROM_ORIGINAL.md 10.24). SEADOGS_ROOFRAIN=1 turns it off.
/// </summary>
public static class RainRoof
{
    public const float Span = 12f;
    const int Layers = 4, MaxSide = 1024;
    const float Empty = -1e6f;
    public static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_ROOFRAIN") == "1";

    static ReceiverGrid? source;
    static float[]? h;
    static int nx, nz;
    static float x0, z0, cell;
    public static ImageTexture? Texture { get; private set; }
    /// <summary>x0, z0, cell size, cells in x (shader: roof_map).</summary>
    public static Vector4 Map => new(x0, z0, cell, nx);
    public static Vector2I Size => new(nx, nz);

    /// <summary>Builds the map for this triangle set (once per set; a new location or a moved model gives a new set).</summary>
    public static bool Sync(ReceiverGrid? g)
    {
        if (Off || g == null) { source = null; Texture = null; h = null; return false; }
        if (ReferenceEquals(g, source)) return Texture != null;
        source = g;
        Build(g.Tris);
        return Texture != null;
    }

    static void Build(IReadOnlyList<Vector3> v)
    {
        var t0 = Time.GetTicksMsec();
        Texture = null; h = null;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i + 2 < v.Count; i += 3)
        {
            if (!Usable(v[i], v[i + 1], v[i + 2])) continue;
            for (int k = 0; k < 3; k++) { var p = v[i + k]; minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z); }
        }
        if (minX > maxX) return;
        cell = Math.Max(0.5f, Math.Max(maxX - minX, maxZ - minZ) / MaxSide);
        x0 = minX - cell; z0 = minZ - cell;
        nx = Math.Min(MaxSide + 4, (int)((maxX - minX) / cell) + 3); nz = Math.Min(MaxSide + 4, (int)((maxZ - minZ) / cell) + 3);
        h = new float[nx * nz * Layers];
        Array.Fill(h, Empty);
        int tris = 0;
        for (int i = 0; i + 2 < v.Count; i += 3)
        {
            var a = v[i]; var b = v[i + 1]; var c = v[i + 2];
            if (!Usable(a, b, c)) continue;
            tris++;
            // every cell whose centre lies inside the triangle seen from above, plus the cell of the centroid (a triangle smaller than a cell)
            var g = (a + b + c) / 3f;
            Put(Cx(g.X), Cz(g.Z), g.Y);
            int ia = Cx(Math.Min(a.X, Math.Min(b.X, c.X))), ib = Cx(Math.Max(a.X, Math.Max(b.X, c.X)));
            int ja = Cz(Math.Min(a.Z, Math.Min(b.Z, c.Z))), jb = Cz(Math.Max(a.Z, Math.Max(b.Z, c.Z)));
            float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (MathF.Abs(d) < 1e-6f) continue;
            for (int ci = ia; ci <= ib; ci++)
                for (int cj = ja; cj <= jb; cj++)
                {
                    float px = x0 + (ci + 0.5f) * cell, pz = z0 + (cj + 0.5f) * cell;
                    float l1 = ((b.Z - c.Z) * (px - c.X) + (c.X - b.X) * (pz - c.Z)) / d;
                    float l2 = ((c.Z - a.Z) * (px - c.X) + (a.X - c.X) * (pz - c.Z)) / d;
                    float l3 = 1f - l1 - l2;
                    if (l1 < -0.02f || l2 < -0.02f || l3 < -0.02f) continue;
                    Put(ci, cj, l1 * a.Y + l2 * b.Y + l3 * c.Y);
                }
        }
        var bytes = new byte[h.Length * 4];
        Buffer.BlockCopy(h, 0, bytes, 0, bytes.Length);
        Texture = ImageTexture.CreateFromImage(Image.CreateFromData(nx, nz, false, Image.Format.Rgbaf, bytes));
        GD.Print($"[rainroof] {tris} surfaces of {v.Count / 3} triangles, {nx}x{nz} cells of {cell:0.00} m, {Time.GetTicksMsec() - t0} ms");
    }

    // walls (steep) do not stop vertical rain; huge sheets (sky, sea bottom) are not roofs
    static bool Usable(Vector3 a, Vector3 b, Vector3 c)
    {
        var n = (b - a).Cross(c - a);
        float len = n.Length();
        if (len < 1e-5f || MathF.Abs(n.Y) / len < 0.25f) return false;
        float sx = Math.Max(a.X, Math.Max(b.X, c.X)) - Math.Min(a.X, Math.Min(b.X, c.X)), sz = Math.Max(a.Z, Math.Max(b.Z, c.Z)) - Math.Min(a.Z, Math.Min(b.Z, c.Z));
        return sx < 60f && sz < 60f;
    }

    static int Cx(float x) => Math.Clamp((int)((x - x0) / cell), 0, nx - 1);
    static int Cz(float z) => Math.Clamp((int)((z - z0) / cell), 0, nz - 1);

    // up to 4 distinct heights per cell (within 0.3 m = one surface); when full, the lowest 4 are kept (the rain falls near the ground)
    static void Put(int i, int j, float y)
    {
        int o = (j * nx + i) * Layers;
        int hi = -1; float hiY = float.MinValue;
        for (int k = 0; k < Layers; k++)
        {
            float e = h![o + k];
            if (e == Empty) { h[o + k] = y; return; }
            if (MathF.Abs(e - y) < 0.3f) { if (y > e) h[o + k] = y; return; }
            if (e > hiY) { hiY = e; hi = k; }
        }
        if (y < hiY) h![o + hi] = y;
    }

    /// <summary>Is there a surface above this point within <see cref="Span"/> m (the camera under a roof: no drops on the lens)?</summary>
    public static bool Covered(Vector3 p)
    {
        if (h == null) return false;
        int i = (int)((p.X - x0) / cell), j = (int)((p.Z - z0) / cell);
        if (i < 0 || j < 0 || i >= nx || j >= nz) return false;
        int o = (j * nx + i) * Layers;
        for (int k = 0; k < Layers; k++) { float e = h[o + k]; if (e != Empty && e > p.Y + 0.1f && e < p.Y + Span) return true; }
        return false;
    }
}
