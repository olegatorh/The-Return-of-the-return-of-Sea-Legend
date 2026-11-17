using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Lit windows of the town at night (a deliberate addition, see docs/CHANGES_FROM_ORIGINAL.md 10.12 / 10.14 / 10.15). Only GLASS panes glow: the triangles of a town model that use the
/// glass windows of the "Foudation_Win_Door" atlas (the window row of the atlas: leaded, barred, curtained and dark-glass windows; doors, gates, planks, louvred shutters and
/// the orange panels are never lit) AND form a small window-shaped piece (connected quad group, 0.25-3.8 m, at most ~3.4 : 1: a thin strip such as the gap of a gate is not a window).
/// Each such pane is drawn once more as an additive amber overlay: the dark glass lights from within (a brighter core, darker towards the edges and the bottom, a darker
/// inner frame for depth), the mullions stay dark, every window has its own brightness, hue (amber to orange), candle flicker, some are dim or dark, some have a curtain bar.
/// The panes stay far below the lamp cores. Each window also gives a soft warm light pool (the <see cref="IndoorLights"/> volume) on the wall and the street beside it.
/// Nothing depends on the distance to the camera (all the windows of the location are lit at any distance; only the clock and the falloff of the pool fade them).
/// Outdoors only, Forward+ only. SEADOGS_NOWINDOWGLOW=1 switches it off. SEADOGS_POOLLOG=1 logs the lit pools per frame, SEADOGS_GLOWLIST=1 lists every glowing / rejected surface.
/// </summary>
public static class NightGlow
{
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOWINDOWGLOW") != null;
    static readonly bool PoolLog = System.Environment.GetEnvironmentVariable("SEADOGS_POOLLOG") != null;
    static readonly bool GlowList = System.Environment.GetEnvironmentVariable("SEADOGS_GLOWLIST") != null;
    static readonly bool PaneDbg = System.Environment.GetEnvironmentVariable("SEADOGS_PANEDEBUG") != null;
    const int MaxSpots = 64;

    // the glass windows of the atlas: u 0.25-0.625, v 0.25-0.5 counted from the top (the .gm models store v as v - 1: top-down v = 1 + uv.y)
    public static bool IsGlassUv(Vector2 uv)
    {
        float v = uv.Y - MathF.Floor(uv.Y);
        return uv.X >= 0.25f && uv.X < 0.625f && v >= 0.25f && v < 0.5f;       // columns 2-4: u .25-.625 (column 5 = louvred shutters and the plank door)
    }

    // the pane overlay: UV = atlas, UV2 = place inside its own window (x across, y up), COLOR = (brightness of the window, phase, hue, curtain flag)
    const string PaneCode = @"
shader_type spatial;
render_mode blend_add, unshaded, depth_draw_never, cull_disabled, fog_disabled;
uniform sampler2D tex : source_color, filter_linear_mipmap, repeat_enable;
uniform float gain = 1.0;
void vertex() { VERTEX += NORMAL * 0.035; }
void fragment() {
    float wm = floor(UV2.x) / 10.0, hm = floor(UV2.y) / 10.0;             // the window size in metres (packed in the integer part of UV2)
    vec2 L = vec2((fract(UV2.x) - 0.05) / 0.9, (fract(UV2.y) - 0.05) / 0.9);
    float l = dot(texture(tex, UV).rgb, vec3(0.3, 0.59, 0.11));
    float tglass = 1.0 - smoothstep(0.08, 0.32, l);                        // the dark glass of the texture lights up, its brighter frames stay dark
    tglass = max(tglass, smoothstep(0.55, 0.85, l) * 0.55);                // a bright curtain is lit from behind
    // mullions: a lattice by the size of the window (dark, clearly visible), a cross on a small one
    float nx = max(1.0, floor(wm / 0.42 + 0.5)), ny = max(1.0, floor(hm / 0.42 + 0.5));
    vec2 cell = vec2(L.x * nx, L.y * ny);
    float ex = min(fract(cell.x), 1.0 - fract(cell.x)) * wm / nx, ey = min(fract(cell.y), 1.0 - fract(cell.y)) * hm / ny;
    float mull = (nx > 1.0 ? smoothstep(0.012, 0.034, ex) : 1.0) * (ny > 1.0 ? smoothstep(0.012, 0.034, ey) : 1.0);
    // every small pane of the lattice has its own depth: darker towards its edges
    vec2 pf = abs(fract(cell) - 0.5) * 2.0;
    float pane = 1.0 - 0.35 * max(pf.x, pf.y);
    float edge = min(min(L.x, 1.0 - L.x), min(L.y, 1.0 - L.y));
    float inner = smoothstep(0.01, 0.16, edge);                            // a darker inner rim: the glass sits behind the frame
    float core = smoothstep(1.0, 0.1, length((L - vec2(0.5, 0.58)) * vec2(1.0, 1.25)));        // the warm core of the room
    float vert = mix(0.45, 1.0, smoothstep(0.0, 0.7, L.y));                // darker towards the bottom
    float bar = COLOR.b > 0.66 ? 1.0 - 0.6 * smoothstep(0.1, 0.0, abs(L.x - (0.3 + 0.4 * COLOR.g))) : 1.0;       // a curtain / shutter shadow bar
    float flick = 0.86 + 0.14 * sin(TIME * (5.0 + COLOR.g * 3.0) + COLOR.g * 40.0) * sin(TIME * 1.3 + COLOR.g * 11.0);
    float room = (0.25 + 0.75 * core) * vert * inner * bar * mull * pane * mix(1.0, tglass, 0.35);
    vec3 warm = mix(vec3(1.0, 0.56, 0.16), vec3(1.0, 0.36, 0.07), fract(COLOR.g * 7.0));        // amber .. orange
    ALBEDO = warm * gain * COLOR.r * flick * room;
    if (gain > 50.0) { vec2 cell = floor(vec2(UV.x, -UV.y) * 8.0); ALBEDO = vec3(0.05 + mod(cell.x, 4.0) * 0.15, 0.05 + mod(cell.y, 4.0) * 0.15, floor(cell.x / 4.0) * 0.25 + floor(cell.y / 4.0) * 0.5); }
}";

    sealed class Spot { public Vector3 Pos, Normal; public float Phase, Lit = 1f, Bright = 1f; public string Origin = ""; public int Tris; public MeshInstance3D? Node; public ShaderMaterial? Mat; }
    sealed class State { public readonly List<Spot> Spots = new(); public readonly List<ShaderMaterial> PaneMats = new(); public readonly List<MeshInstance3D> Overlays = new(); public bool Logged; public int PaneTris, Windows, Rejected; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();
    static Shader? paneShader;

    public static int LitCount; public static float LitBase;          // lit window pools now / the sum of their steady strength

    public static bool IsWindowMaterial(BaseMaterial3D? m)
        => m != null && m.HasMeta("tex") && m.GetMeta("tex").AsString().Contains("win", StringComparison.OrdinalIgnoreCase);

    static int KeyHash(int a, int b, int c) => unchecked(a * 73856093 ^ b * 19349663 ^ c * 83492791);      // deterministic (HashCode.Combine differs from run to run)

    /// <summary>A window-shaped piece: 0.25-3.8 m wide, 0.25-2.4 m high, at most ~3.4 : 1 (the gap of a gate, a door edge, a plank are not).</summary>
    static bool WindowShape(float w, float h) => h >= 0.25f && h <= 2.4f && w >= 0.25f && w <= 3.8f && Math.Max(w, h) / Math.Max(Math.Min(w, h), 0.01f) <= 3.4f;

    /// <summary>A freshly built model of an open-air location: find its window panes, build the glow overlay and the list of window pools.</summary>
    public static void Prepare(LocationView loc, Node3D model, string name)
    {
        if (Off || !ModelFactory.ForwardPlus || loc.Indoor) return;
        var st = states.GetOrCreateValue(loc);
        string locId = loc.Ent.Root.Get("id")?.Value ?? "?";
        foreach (var c in model.GetChildren())
        {
            if (c is not MeshInstance3D { Mesh: { } mesh } mi) continue;
            var xf = model.Transform * mi.Transform;
            for (int si = 0; si < mesh.GetSurfaceCount(); si++)
            {
                if (mesh.SurfaceGetMaterial(si) is not StandardMaterial3D sm || !IsWindowMaterial(sm)) continue;
                var arr = mesh.SurfaceGetArrays(si);
                var vs = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var ns = arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var uvs = arr[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var ix = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (vs.Length == 0 || uvs.Length != vs.Length || ix.Length < 3) continue;
                string tex = sm.GetMeta("tex").AsString();
                // 1. the triangles on glass windows of the atlas
                var tris = new List<int>();
                for (int t = 0; t + 2 < ix.Length; t += 3)
                {
                    var uc = (uvs[ix[t]] + uvs[ix[t + 1]] + uvs[ix[t + 2]]) / 3f;
                    if (PaneDbg || IsGlassUv(uc)) tris.Add(t);
                }
                if (tris.Count == 0) continue;
                // 2. connected pieces (triangles sharing a corner, 1 cm grid)
                var parent = new int[tris.Count]; for (int i = 0; i < parent.Length; i++) parent[i] = i;
                int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
                var corner = new Dictionary<(int, int, int), int>();
                for (int i = 0; i < tris.Count; i++)
                    for (int k = 0; k < 3; k++)
                    {
                        var p = xf * vs[ix[tris[i] + k]];
                        var key = ((int)MathF.Round(p.X * 100f), (int)MathF.Round(p.Y * 100f), (int)MathF.Round(p.Z * 100f));
                        if (corner.TryGetValue(key, out int other)) parent[Find(i)] = Find(other); else corner[key] = i;
                    }
                var groups = new Dictionary<int, List<int>>();
                for (int i = 0; i < tris.Count; i++) { int r = Find(i); if (!groups.TryGetValue(r, out var gl)) groups[r] = gl = new List<int>(); gl.Add(i); }
                // 3. keep the window-shaped ones, build the overlay mesh
                var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>(); var pu2 = new List<Vector2>(); var pc = new List<Color>();
                foreach (var g in groups.Values)
                {
                    var mn = new Vector3(1e9f, 1e9f, 1e9f); var mx = new Vector3(-1e9f, -1e9f, -1e9f); Vector3 nsum = Vector3.Zero; Vector2 uvc = Vector2.Zero;
                    foreach (int ti in g)
                        for (int k = 0; k < 3; k++)
                        {
                            int vi = ix[tris[ti] + k]; var p = xf * vs[vi]; mn = mn.Min(p); mx = mx.Max(p);
                            nsum += ns.Length == vs.Length ? (xf.Basis * ns[vi]) : Vector3.Up; uvc += uvs[vi] / (3f * g.Count);
                        }
                    var nrm = nsum.LengthSquared() > 1e-6f ? nsum.Normalized() : Vector3.Up;
                    var ext = mx - mn; float w = MathF.Sqrt(ext.X * ext.X + ext.Z * ext.Z), h = ext.Y;
                    bool vertical = MathF.Abs(nrm.Y) < 0.5f;
                    bool ok = !PaneDbg && vertical && WindowShape(w, h);
                    if (GlowList) GD.Print($"[glowlist] {locId} {name}/{mi.Name} {tex} cell(row {(int)((uvc.Y - MathF.Floor(uvc.Y)) * 8f)},col {(int)(uvc.X * 8f)}) {w:0.00}x{h:0.00} m tris {g.Count} at {(mn + mx) / 2f} -> {(ok ? "GLOW" : "no")}");
                    if (!ok && !PaneDbg) { st.Rejected++; continue; }
                    // local window coordinates
                    var axisH = new Vector3(-nrm.Z, 0f, nrm.X).Normalized();
                    float h0 = 1e9f, h1 = -1e9f;
                    foreach (int ti in g) for (int k = 0; k < 3; k++) { float hv = (xf * vs[ix[tris[ti] + k]]).Dot(axisH); h0 = Math.Min(h0, hv); h1 = Math.Max(h1, hv); }
                    var rr = new Random(KeyHash((int)MathF.Round((mn.X + mx.X) * 5f), (int)MathF.Round((mn.Y + mx.Y) * 5f), (int)MathF.Round((mn.Z + mx.Z) * 5f)));
                    float bright = rr.NextDouble() < 0.14 ? 0.1f : 0.55f + 0.45f * (float)rr.NextDouble();       // some dark, the rest 0.55 .. 1
                    float phase = (float)rr.NextDouble(); float curtain = rr.NextDouble() < 0.3 ? 1f : 0f;
                    foreach (int ti in g)
                        for (int k = 0; k < 3; k++)
                        {
                            int vi = ix[tris[ti] + k]; var p = xf * vs[vi];
                            pv.Add(vs[vi]); pn.Add(ns.Length == vs.Length ? ns[vi] : Vector3.Up); pu.Add(uvs[vi]);
                            pu2.Add(new Vector2(MathF.Floor(Math.Min(w, 3.9f) * 10f) + 0.05f + 0.9f * Math.Clamp((p.Dot(axisH) - h0) / Math.Max(h1 - h0, 0.01f), 0f, 1f), MathF.Floor(Math.Min(h, 3.9f) * 10f) + 0.05f + 0.9f * Math.Clamp((p.Y - mn.Y) / Math.Max(h, 0.01f), 0f, 1f)));
                            pc.Add(new Color(bright, phase, curtain > 0.5f ? 0.7f + 0.3f * phase : 0f, 1f));
                        }
                    st.Windows++; st.PaneTris += g.Count;
                    var cen = (mn + mx) / 2f; var wn = new Vector3(nrm.X, 0f, nrm.Z).Normalized();
                    st.Spots.Add(new Spot { Origin = $"window glass pane of {tex} ({w:0.0}x{h:0.0} m)", Pos = cen + wn * 0.8f, Normal = wn, Tris = g.Count, Lit = bright < 0.2f ? 0f : 1f, Bright = bright, Phase = phase * 6.28f });
                }
                if (pv.Count == 0) continue;
                var parr = new Godot.Collections.Array(); parr.Resize((int)Mesh.ArrayType.Max);
                parr[(int)Mesh.ArrayType.Vertex] = pv.ToArray(); parr[(int)Mesh.ArrayType.Normal] = pn.ToArray(); parr[(int)Mesh.ArrayType.TexUV] = pu.ToArray();
                parr[(int)Mesh.ArrayType.TexUV2] = pu2.ToArray(); parr[(int)Mesh.ArrayType.Color] = pc.ToArray();
                var pm = new ArrayMesh(); pm.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, parr);
                paneShader ??= new Shader { Code = PaneCode };
                var mat = new ShaderMaterial { Shader = paneShader, RenderPriority = 3 };
                mat.SetShaderParameter("tex", sm.AlbedoTexture); mat.SetShaderParameter("gain", 0f);
                var overlay = new MeshInstance3D { Mesh = pm, MaterialOverride = mat, Name = "WindowPanes", Transform = mi.Transform, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                model.AddChild(overlay);
                st.PaneMats.Add(mat); st.Overlays.Add(overlay);
            }
        }
        // the spots: one pool per window, the biggest 64 (a fixed choice, no distance)
        st.Spots.Sort((a, b) => b.Tris.CompareTo(a.Tris));
        if (st.Spots.Count > MaxSpots) st.Spots.RemoveRange(MaxSpots, st.Spots.Count - MaxSpots);
        if (!st.Logged && st.Windows > 0) { st.Logged = true; GD.Print($"[nightglow] {locId}: {st.Windows} lit windows ({st.Rejected} window-cell pieces rejected: not window-shaped), {st.PaneTris} pane triangles ({name})"); }
    }

    public static void Tick(LocationView loc, float dt)
    {
        LitCount = 0; LitBase = 0f;
        PoolAudit.Tick(loc);
        if (Off || !ModelFactory.ForwardPlus || !states.TryGetValue(loc, out var st)) return;
        float lvl = loc.Indoor ? 0f : LocationLamps.Eased;
        float t = (float)(Time.GetTicksMsec() / 1000.0);
        foreach (var m in st.PaneMats)
            if (GodotObject.IsInstanceValid(m)) m.SetShaderParameter("gain", PaneDbg ? 100f : lvl * 0.62f);
        foreach (var ov in st.Overlays) if (GodotObject.IsInstanceValid(ov)) ov.Visible = PaneDbg || lvl > 0.01f;
        foreach (var sp in st.Spots)
        {
            bool want = lvl > 0.01f && sp.Lit > 0.5f;
            if (want)
            {
                if (sp.Node == null)
                {
                    var (node, mat) = IndoorLights.MakePool(loc, "WindowGlow", IndoorLights.Amber, new Vector3(0.25f, 1.6f, 0.55f), 4.0f, 0.02f);
                    sp.Node = node; sp.Mat = mat; node.Position = sp.Pos;
                    PoolAudit.Register(loc, "window", sp.Origin, sp.Pos, 4.0f);
                }
                sp.Node.Visible = true;
                float fl = 0.9f + 0.1f * MathF.Sin(t * 1.7f + sp.Phase) * MathF.Sin(t * 0.43f + sp.Phase * 2f);
                sp.Mat!.SetShaderParameter("gain", lvl * 0.8f * sp.Bright * fl);
                sp.Mat.SetShaderParameter("lpos", sp.Node.GlobalPosition);
                IndoorLights.SetTint(sp.Mat, true);
                LitCount++; LitBase += lvl * sp.Bright;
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
