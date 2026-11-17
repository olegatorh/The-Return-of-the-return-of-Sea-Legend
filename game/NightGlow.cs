using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Lit windows of the town at night (a deliberate addition, see docs/CHANGES_FROM_ORIGINAL.md 10.12 / 10.14). The window panes of a town model are found by their place
/// in the door / window texture atlas (the "Foudation_Win_Door" atlas: doors, shutters, panes, walls): the pane triangles are drawn once more as an additive amber overlay
/// (texture-modulated: the mullions stay dark, the glass glows like a lit room, a slow flicker, ~1 window in 7 stays dark) and every window gives a warm light pool
/// (the <see cref="IndoorLights"/> volume) on the wall, the street and the ground beside it.
/// Nothing here depends on the distance to the camera: all the windows of the location are lit at any distance (the pool and the overlay fade only by the clock,
/// <see cref="LocationLamps.Eased"/>, and by their own falloff). At most <see cref="MaxSpots"/> windows get a pool (the biggest clusters, a fixed choice).
/// Outdoors only, Forward+ only. SEADOGS_NOWINDOWGLOW=1 switches it off. SEADOGS_POOLLOG=1 logs the number / strength of the lit pools every frame (no-pop test).
/// </summary>
public static class NightGlow
{
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOWINDOWGLOW") != null;
    static readonly bool PoolLog = System.Environment.GetEnvironmentVariable("SEADOGS_POOLLOG") != null;
    static readonly bool PaneLog = System.Environment.GetEnvironmentVariable("SEADOGS_PANELOG") != null;
    const float Cell = 2.5f;                   // pane triangles closer than this belong to one window
    const int MaxSpots = 64;

    // the lit parts of the atlas (u0, v0, u1, v1, gain; v counted from the top: the .gm models store v as -v): the barred glass window (cell x .25-.375, y .5-.625) and the orange
    // panelled shutters / small windows (x .375-.5, y .5-.75), see Foudation_Win_Door.tga; doors, planks and barn doors do not glow
    static readonly float[][] PaneRects = { new[] { 0.25f, 0.50f, 0.375f, 0.625f, 1.0f }, new[] { 0.375f, 0.50f, 0.50f, 0.75f, 0.8f } };

    const string PaneCode = @"
shader_type spatial;
render_mode blend_add, unshaded, depth_draw_never, cull_disabled, fog_disabled;
uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_enable;
uniform vec3 col = vec3(1.0, 0.5, 0.18);
uniform float gain = 1.0;
void vertex() { VERTEX += NORMAL * 0.035; }
void fragment() {
    float l = dot(texture(tex, UV).rgb, vec3(0.3, 0.59, 0.11));
    float fl = 0.88 + 0.12 * sin(TIME * 1.7 + COLOR.g * 40.0) * sin(TIME * 0.43 + COLOR.g * 11.0);
    ALBEDO = col * gain * COLOR.r * fl * (0.2 + 1.1 * l);
    if (gain > 50.0) { vec2 cell = floor(vec2(UV.x, -UV.y) * 8.0); ALBEDO = vec3(cell.y / 7.0, cell.x / 7.0, 0.0); }
}";

    sealed class Spot { public Vector3 Pos, Normal; public float Phase, Lit = 1f; public int Tris; public MeshInstance3D? Node; public ShaderMaterial? Mat; }
    sealed class State { public readonly List<Spot> Spots = new(); public readonly List<ShaderMaterial> PaneMats = new(); public readonly List<MeshInstance3D> Overlays = new(); public bool Logged; public int PaneTris; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();
    static Shader? paneShader;

    public static int LitCount; public static float LitBase;          // lit window pools now / the sum of their steady strength

    public static bool IsWindowMaterial(BaseMaterial3D? m)
        => m != null && m.HasMeta("tex") && m.GetMeta("tex").AsString().Contains("win", StringComparison.OrdinalIgnoreCase);

    static readonly bool PaneDbg = System.Environment.GetEnvironmentVariable("SEADOGS_PANEDEBUG") != null;
    static float PaneGain(Vector2 uv)
    {
        if (PaneDbg) return 1f;
        float v = -uv.Y;
        foreach (var r in PaneRects) if (uv.X >= r[0] - 0.012f && uv.X <= r[2] + 0.012f && v >= r[1] - 0.012f && v <= r[3] + 0.012f) return r[4];
        return 0f;
    }

    /// <summary>A freshly built model of an open-air location: find its window panes, build the glow overlay and the list of window pools.</summary>
    public static void Prepare(LocationView loc, Node3D model, string name)
    {
        if (Off || !ModelFactory.ForwardPlus || loc.Indoor) return;
        var st = states.GetOrCreateValue(loc);
        var clusters = new Dictionary<(int, int, int), (Vector3 sum, Vector3 n, int cnt)>();
        foreach (var c in model.GetChildren())
        {
            if (c is not MeshInstance3D { Mesh: { } mesh } mi) continue;
            var xf = model.Transform * mi.Transform;
            for (int si = 0; si < mesh.GetSurfaceCount(); si++)
            {
                if (PaneLog && mesh.SurfaceGetMaterial(si) is StandardMaterial3D lm && lm.HasMeta("tex") && !IsWindowMaterial(lm))
                {
                    var a2 = mesh.SurfaceGetArrays(si); var u2 = a2[(int)Mesh.ArrayType.TexUV].AsVector2Array(); var i2 = a2[(int)Mesh.ArrayType.Index].AsInt32Array();
                    var h2 = new int[64]; for (int t = 0; t + 2 < i2.Length; t += 3) { var uc = (u2[i2[t]] + u2[i2[t + 1]] + u2[i2[t + 2]]) / 3f; h2[Math.Clamp((int)(-uc.Y * 8f), 0, 7) * 8 + Math.Clamp((int)(uc.X * 8f), 0, 7)]++; }
                    var sb2 = new System.Text.StringBuilder(); for (int r = 0; r < 8; r++) { for (int q = 0; q < 8; q++) sb2.Append(h2[r * 8 + q].ToString().PadLeft(4)); sb2.Append(" | "); }
                    GD.Print($"[panes] other {name}/{mi.Name} {lm.GetMeta("tex").AsString()} tris {i2.Length / 3}: {sb2}");
                }
                if (mesh.SurfaceGetMaterial(si) is not StandardMaterial3D sm || !IsWindowMaterial(sm)) continue;
                var arr = mesh.SurfaceGetArrays(si);
                var vs = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var ns = arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var uvs = arr[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var ix = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (vs.Length == 0 || uvs.Length != vs.Length || ix.Length < 3) continue;
                if (PaneLog)
                {
                    var hist = new int[64];
                    for (int t = 0; t + 2 < ix.Length; t += 3) { var uc = (uvs[ix[t]] + uvs[ix[t + 1]] + uvs[ix[t + 2]]) / 3f; hist[Math.Clamp((int)(-uc.Y * 8f), 0, 7) * 8 + Math.Clamp((int)(uc.X * 8f), 0, 7)]++; }
                    var sb = new System.Text.StringBuilder();
                    for (int r = 0; r < 8; r++) { for (int q = 0; q < 8; q++) sb.Append(hist[r * 8 + q].ToString().PadLeft(4)); sb.Append(" | "); }
                    float umin = 9e9f, umax = -9e9f, vmin = 9e9f, vmax = -9e9f; foreach (var q0 in uvs) { umin = Math.Min(umin, q0.X); umax = Math.Max(umax, q0.X); vmin = Math.Min(vmin, q0.Y); vmax = Math.Max(vmax, q0.Y); }
                    GD.Print($"[panes] u {umin:0.00}..{umax:0.00} v {vmin:0.00}..{vmax:0.00} {name}/{mi.Name} {sm.GetMeta("tex").AsString()} tris {ix.Length / 3} uv-cells(8x8, v rows): {sb}");
                }
                // the pane triangles of this surface
                var tri = new List<int>(); var gains = new List<float>();
                for (int t = 0; t + 2 < ix.Length; t += 3)
                {
                    var uc = (uvs[ix[t]] + uvs[ix[t + 1]] + uvs[ix[t + 2]]) / 3f;
                    float pg = PaneGain(uc);
                    if (pg > 0f) { tri.Add(ix[t]); tri.Add(ix[t + 1]); tri.Add(ix[t + 2]); gains.Add(pg); }
                }
                if (tri.Count == 0) continue;
                // cluster -> windows
                var keys = new List<(int, int, int)>();
                for (int t = 0; t < tri.Count; t += 3)
                {
                    var cen = (vs[tri[t]] + vs[tri[t + 1]] + vs[tri[t + 2]]) / 3f;
                    var nrm = (ns.Length == vs.Length ? (ns[tri[t]] + ns[tri[t + 1]] + ns[tri[t + 2]]) / 3f : Vector3.Up);
                    var wp = xf * cen; var wn = (xf.Basis * nrm).Normalized();
                    var key = ((int)MathF.Floor(wp.X / Cell), (int)MathF.Floor(wp.Y / Cell), (int)MathF.Floor(wp.Z / Cell));
                    clusters.TryGetValue(key, out var cur);
                    clusters[key] = (cur.sum + wp, cur.n + wn, cur.cnt + 1);
                    keys.Add(key);
                }
                // the overlay mesh: the pane triangles with a per-vertex "lit" factor and phase of their window
                var pv = new Vector3[tri.Count]; var pn = new Vector3[tri.Count]; var pu = new Vector2[tri.Count]; var pc = new Color[tri.Count];
                for (int t = 0; t < tri.Count; t++)
                {
                    pv[t] = vs[tri[t]]; pn[t] = ns.Length == vs.Length ? ns[tri[t]] : Vector3.Up; pu[t] = uvs[tri[t]];
                    var key = keys[t / 3]; var rr = new Random(KeyHash(key));
                    pc[t] = new Color((rr.NextDouble() < 0.14 ? 0.12f : 1f) * gains[t / 3], (float)rr.NextDouble(), 0f, 1f);
                }
                var parr = new Godot.Collections.Array(); parr.Resize((int)Mesh.ArrayType.Max);
                parr[(int)Mesh.ArrayType.Vertex] = pv; parr[(int)Mesh.ArrayType.Normal] = pn; parr[(int)Mesh.ArrayType.TexUV] = pu; parr[(int)Mesh.ArrayType.Color] = pc;
                var pm = new ArrayMesh(); pm.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, parr);
                paneShader ??= new Shader { Code = PaneCode };
                var mat = new ShaderMaterial { Shader = paneShader, RenderPriority = 3 };
                mat.SetShaderParameter("tex", sm.AlbedoTexture); mat.SetShaderParameter("col", new Vector3(IndoorLights.Amber.R, IndoorLights.Amber.G, IndoorLights.Amber.B)); mat.SetShaderParameter("gain", 0f);
                var overlay = new MeshInstance3D { Mesh = pm, MaterialOverride = mat, Name = "WindowPanes", Transform = mi.Transform, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                model.AddChild(overlay);
                st.PaneMats.Add(mat); st.Overlays.Add(overlay); st.PaneTris += tri.Count / 3;
            }
        }
        var list = new List<KeyValuePair<(int, int, int), (Vector3 sum, Vector3 n, int cnt)>>(clusters);
        list.Sort((a, b) => b.Value.cnt.CompareTo(a.Value.cnt));
        foreach (var kv in list)
        {
            if (st.Spots.Count >= MaxSpots) break;
            if (kv.Value.cnt < 2) continue;
            var n = kv.Value.n.LengthSquared() > 1e-4f ? kv.Value.n.Normalized() : Vector3.Up;
            if (MathF.Abs(n.Y) > 0.8f) n = new Vector3(n.X, 0f, n.Z).LengthSquared() > 1e-4f ? new Vector3(n.X, 0f, n.Z).Normalized() : Vector3.Up;
            var rr = new Random(KeyHash(kv.Key));
            st.Spots.Add(new Spot { Pos = kv.Value.sum / kv.Value.cnt + n * 0.8f, Normal = n, Tris = kv.Value.cnt, Lit = rr.NextDouble() < 0.14 ? 0f : 1f, Phase = (float)rng(rr) * 6.28f });
        }
        if (!st.Logged && st.PaneTris > 0) { st.Logged = true; GD.Print($"[nightglow] {loc.Ent.Root.Get("id")?.Value}: {st.Spots.Count} lit windows, {st.PaneTris} pane triangles ({name})"); }
    }
    static double rng(Random r) => r.NextDouble();
    static int KeyHash((int, int, int) k) => unchecked(k.Item1 * 73856093 ^ k.Item2 * 19349663 ^ k.Item3 * 83492791);      // deterministic (HashCode.Combine differs from run to run)

    public static void Tick(LocationView loc, float dt)
    {
        LitCount = 0; LitBase = 0f;
        if (Off || !ModelFactory.ForwardPlus || !states.TryGetValue(loc, out var st)) return;
        float lvl = loc.Indoor ? 0f : LocationLamps.Eased;
        float t = (float)(Time.GetTicksMsec() / 1000.0);
        foreach (var m in st.PaneMats)
        {
            if (!GodotObject.IsInstanceValid(m)) continue;
            m.SetShaderParameter("gain", PaneDbg ? 100f : lvl * 1.5f);
        }
        foreach (var ov in st.Overlays) if (GodotObject.IsInstanceValid(ov)) ov.Visible = PaneDbg || lvl > 0.01f;
        foreach (var sp in st.Spots)
        {
            bool want = lvl > 0.01f && sp.Lit > 0.5f;
            if (want)
            {
                if (sp.Node == null)
                {
                    var (node, mat) = IndoorLights.MakePool(loc, "WindowGlow", IndoorLights.Amber, new Vector3(0.25f, 1.6f, 0.45f), 4.5f, 0.03f);
                    sp.Node = node; sp.Mat = mat; node.Position = sp.Pos;
                }
                sp.Node.Visible = true;
                float fl = 0.9f + 0.1f * MathF.Sin(t * 1.7f + sp.Phase) * MathF.Sin(t * 0.43f + sp.Phase * 2f);
                sp.Mat!.SetShaderParameter("gain", lvl * 1.2f * fl);
                sp.Mat.SetShaderParameter("lpos", sp.Node.GlobalPosition);
                IndoorLights.SetTint(sp.Mat, true);
                LitCount++; LitBase += lvl;
            }
            else if (sp.Node != null) sp.Node.Visible = false;
        }
        if (PoolLog)
        {
            var cam = loc.GetViewport()?.GetCamera3D();
            int n = LitCount + IndoorLights.LitCount + LocationLights.CoronaCount; float b = LitBase + IndoorLights.LitBase + LocationLights.CoronaBase;
            GD.Print(FormattableString.Invariant($"[pools] f={Engine.GetProcessFrames()} n={n} base={b:0.000} win={LitCount} lamps={IndoorLights.LitCount} coronas={LocationLights.CoronaCount} cam={(cam != null ? cam.GlobalPosition.X : 0f):0.0},{(cam != null ? cam.GlobalPosition.Z : 0f):0.0}"));
        }
    }
}
