using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace SeaDogs;

/// <summary>
/// Lit windows of the town at night (a deliberate addition, see docs/CHANGES_FROM_ORIGINAL.md 10.12). The night variant of a town ("..._fn" model) carries the
/// windows with their baked warm light; the materials whose texture name contains "win" are exempt from the night grading and the moon fill (so the window stays
/// bright against the dark blue walls) and every cluster of window triangles gets a small warm light volume (a spill on the wall, the street and the ground beside it,
/// the <see cref="IndoorLights"/> pool). They follow the clock like the street lamps (<see cref="LocationLamps.Eased"/>) and flicker slowly. Outdoors only, Forward+ only.
/// SEADOGS_NOWINDOWGLOW=1 switches it off.
/// </summary>
public static class NightGlow
{
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOWINDOWGLOW") != null;
    const float Cell = 3.0f;                   // window triangles closer than this belong to one window
    const int MaxSpots = 40;
    const float ShowRadius = 38f;              // only the windows near the hero draw their volume
    const int MaxShown = 18;

    sealed class Spot { public Vector3 Pos; public Vector3 Normal; public float Phase; public MeshInstance3D? Node; public ShaderMaterial? Mat; }
    sealed class State { public readonly List<Spot> Spots = new(); public bool Logged; public float Scan; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();

    public static bool IsWindowMaterial(BaseMaterial3D? m)
        => m != null && m.HasMeta("tex") && m.GetMeta("tex").AsString().Contains("win", StringComparison.OrdinalIgnoreCase);

    /// <summary>A freshly built model of an open-air location: remember where its windows are and keep their materials out of the night grading.</summary>
    public static void Prepare(LocationView loc, Node3D model, string name)
    {
        if (Off || !ModelFactory.ForwardPlus || loc.Indoor) return;
        var st = states.GetOrCreateValue(loc);
        var clusters = new Dictionary<(int, int, int), (Vector3 sum, Vector3 n, int cnt)>();
        foreach (var c in model.GetChildren())
        {
            if (c is not MeshInstance3D { Mesh: { } mesh } mi) continue;
            var xf = model.Transform * mi.Transform;            // not in the tree yet (the location is at the origin)
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            {
                if (mesh.SurfaceGetMaterial(i) is not StandardMaterial3D sm || !IsWindowMaterial(sm)) continue;
                sm.SetMeta("window", true);
                var arr = mesh.SurfaceGetArrays(i);
                var vs = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var ns = arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
                for (int v = 0; v < vs.Length; v++)
                {
                    var p = xf * vs[v];
                    var n = ns.Length == vs.Length ? (xf.Basis * ns[v]).Normalized() : Vector3.Zero;
                    var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));
                    clusters.TryGetValue(key, out var cur);
                    clusters[key] = (cur.sum + p, cur.n + n, cur.cnt + 1);
                }
            }
        }
        var rnd = new Random(name.GetHashCode());
        foreach (var kv in clusters.OrderByDescending(k => k.Value.cnt).Take(MaxSpots))
        {
            if (kv.Value.cnt < 4) continue;
            var pos = kv.Value.sum / kv.Value.cnt; var n = kv.Value.n;
            n = n.LengthSquared() > 1e-4f ? n.Normalized() : Vector3.Up;
            if (MathF.Abs(n.Y) > 0.8f) n = new Vector3(n.X, 0f, n.Z).LengthSquared() > 1e-4f ? new Vector3(n.X, 0f, n.Z).Normalized() : Vector3.Up;
            st.Spots.Add(new Spot { Pos = pos + n * 0.9f, Normal = n, Phase = (float)rnd.NextDouble() * 6.28f });
        }
        if (!st.Logged && st.Spots.Count > 0) { st.Logged = true; GD.Print($"[nightglow] {loc.Ent.Root.Get("id")?.Value}: {st.Spots.Count} lit windows ({name})"); }
    }

    public static void Tick(LocationView loc, float dt)
    {
        if (Off || !ModelFactory.ForwardPlus || !states.TryGetValue(loc, out var st) || st.Spots.Count == 0) return;
        float lvl = loc.Indoor ? 0f : LocationLamps.Eased;
        var hero = CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer && c.Placed);
        var cam = loc.GetViewport()?.GetCamera3D();
        var focus = hero?.GlobalPosition ?? cam?.GlobalPosition ?? Vector3.Zero;
        float t = (float)(Time.GetTicksMsec() / 1000.0);
        int shown = 0;
        foreach (var sp in st.Spots.OrderBy(s => s.Pos.DistanceSquaredTo(focus)))
        {
            bool want = lvl > 0.01f && shown < MaxShown && sp.Pos.DistanceTo(focus) < ShowRadius;
            if (want)
            {
                shown++;
                if (sp.Node == null)
                {
                    var (node, mat) = IndoorLights.MakePool(loc, "WindowGlow", new Color(1f, 0.72f, 0.42f), new Vector3(0.25f, 1.6f, 0.35f), 5.0f, 0.10f);
                    sp.Node = node; sp.Mat = mat; node.Position = sp.Pos;
                }
                sp.Node.Visible = true;
                float fl = 0.88f + 0.12f * MathF.Sin(t * 1.7f + sp.Phase) * MathF.Sin(t * 0.43f + sp.Phase * 2f);
                sp.Mat!.SetShaderParameter("gain", lvl * 0.9f * fl);
                sp.Mat.SetShaderParameter("lpos", sp.Node.GlobalPosition);
            }
            else if (sp.Node != null) sp.Node.Visible = false;
        }
    }
}
