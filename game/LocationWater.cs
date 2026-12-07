using System;
using Godot;

namespace SeaDogs;

/// <summary>Water of land locations: the sea-bottom mesh (models.always.sb, foam = 1) is drawn under the sea so the boujie water shader sees the depth.</summary>
public static class LocationWater
{
    public static void PrepareSeabed(Node3D node)
    {
        if (!SeaSurface.Boujie || System.Environment.GetEnvironmentVariable("SEADOGS_NOSEABED") == "1") { node.Visible = false; return; }
        Seabed = node;
        // The sea-bottom mesh reaches its highest point (the shoreline) exactly at the water plane; the piers' posts and the terrain start at that same height.
        // The location water used to sit at y = 0, i.e. up to a metre below the pier posts ("pier hangs over the water") - it is now raised to that level.
        float top = float.MinValue;
        foreach (var c in node.GetChildren())
            if (c is MeshInstance3D { Mesh: ArrayMesh tm } && tm.GetSurfaceCount() > 0 && tm.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].As<Vector3[]>() is { } tv)
                foreach (var p in tv) top = Math.Max(top, p.Y);
        if (top > MinSurface && top < MaxSurface && System.Environment.GetEnvironmentVariable("SEADOGS_FLATWATER") != "1") SurfaceY = Math.Max(SurfaceY, top);
        GD.Print($"[seabed] water level {SurfaceY:0.00} (sea-bottom top {top:0.00})");
        foreach (var c in node.GetChildren())
            if (c is MeshInstance3D mi)
            {
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                ClampBelowWater(mi);
            }
    }

    /// <summary>The seabed is only for depth (colour, shore foam, refraction): vertices above the water plane are pressed down so no dry beach appears where the sea should be.</summary>
    static void ClampBelowWater(MeshInstance3D mi)
    {
        if (mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) return;
        var mat = am.SurfaceGetMaterial(0);
        var arr = am.SurfaceGetArrays(0);
        var v = (Vector3[])arr[(int)Mesh.ArrayType.Vertex];
        if (System.Environment.GetEnvironmentVariable("SEADOGS_WATERDBG") == "1")
        {
            float lo = float.MaxValue, hi = float.MinValue; int above = 0;
            foreach (var p in v) { lo = Math.Min(lo, p.Y); hi = Math.Max(hi, p.Y); if (p.Y > Level) above++; }
            var sm = mat as StandardMaterial3D;
            GD.Print($"[seabed] {mi.Name}: {v.Length} verts, y {lo:0.00}..{hi:0.00}, above-level {above}, aabb {mi.Mesh.GetAabb()}, transparency {sm?.Transparency}, cull {sm?.CullMode}, tex {sm?.AlbedoTexture?.GetSize()}");
        }
        for (int i = 0; i < v.Length; i++) if (v[i].Y > Level) v[i].Y = Level;
        arr[(int)Mesh.ArrayType.Vertex] = v;
        var nm = new ArrayMesh();
        nm.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        nm.SurfaceSetMaterial(0, mat);
        mi.Mesh = nm;
    }
    const float MinSurface = -0.2f, MaxSurface = 3f;
    /// <summary>Height of the water plane of the current land location (0 where it has no sea-bottom mesh).</summary>
    public static float SurfaceY;
    /// <summary>The sea-bottom model of the current land location (harbour fish schools are placed over it; FishSchools.cs).</summary>
    public static Node3D? Seabed;
    static float Level => SurfaceY;
}
