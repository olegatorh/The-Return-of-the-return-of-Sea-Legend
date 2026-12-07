using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Warm light pools of candles, lamps, torches, chandeliers and fireplaces in INTERIORS in the evening and at night (a deliberate addition: the original lights only
/// the characters with these lights, the walls and floors keep their baked colour). The world materials are unshaded and carry baked vertex light, so the pool is a
/// light volume: a sphere round the light whose shader rebuilds the world position and the surface normal of every pixel from the depth buffer and adds
/// (pixel colour x light + a little warm glow) with the lights.ini attenuation, a soft edge and N.L. It follows the clock (<see cref="LocationLamps.Level"/>:
/// nothing by day), flickers with the light's own flicker factor and a small warm light follows the hero (a lantern's reach) so that a dark room stays readable.
/// The lights are the ones the location script adds (models.day / night.lights), the same that already light the characters and carry the coronas.
/// SEADOGS_NOINDOORLIGHTS=1 switches it off; SEADOGS_INDOORK scales the strength.
/// </summary>
public static class IndoorLights
{
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOINDOORLIGHTS") != null;
    static readonly float K = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_INDOORK"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var k) ? k : 1f;
    // a pool never reaches further than this (a heater's range is 40 m); 8.5 m / candles 5 m / full strength lit whole cabins from wall to wall:
    // since 2026-12-07 5.5 m / 3.2 m at 0.6 of the strength (SEADOGS_OLDPOOLS=1: as before)
    static readonly bool OldPools = System.Environment.GetEnvironmentVariable("SEADOGS_OLDPOOLS") == "1";
    static readonly float MaxRadius = OldPools ? 8.5f : 5.5f, CandleRadius = OldPools ? 5f : 3.2f, IndoorPoolK = OldPools ? 1f : 0.6f;
    const float PlayerRadius = 5.5f;
    public static readonly Color Amber = new(1f, 0.46f, 0.12f);        // the colour of every flame / lamp pool
    const float OutdoorRadius = 6.5f, OutdoorK = 2.6f;     // a street lamp: a wider, softer pool than a candle

    static bool Lamp(string type) => type.Equals("lamp", StringComparison.OrdinalIgnoreCase) || type.Equals("heater", StringComparison.OrdinalIgnoreCase) || type.StartsWith("torchlight", StringComparison.OrdinalIgnoreCase);

    const string CodeBase = @"
shader_type spatial;
render_mode blend_add, unshaded, cull_front, depth_test_disabled, depth_draw_never, fog_disabled;
uniform sampler2D depth_tex : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_linear;
uniform vec3 lpos = vec3(0.0);
uniform vec3 col = vec3(1.0, 0.7, 0.4);
uniform vec3 att = vec3(0.1, 3.0, 0.3);
uniform float radius = 6.0;
uniform float gain = 1.0;
uniform float floor_k = 0.04;
uniform float tex_k = 4.5;       // how much of the surface colour is lit (the texture stays visible)
uniform vec3 inv_tint = vec3(1.0);   // 1 / (the night colour of the world materials): the surface colour is brought back to its own colour, so that warm light is warm on a blue-lit wall (not a grey-lilac mix)
uniform float soft = 0.0;
uniform int sh_steps = 6;         // line-of-sight samples (6: the town lamps; the ship lanterns use more for crisp shadows of the characters)
uniform float sh_k = 0.35;        // light left behind one occluding sample
uniform float sh_thick = 1000.0;  // an occluder counts only when it is at most this far in front of the ray (no false shadow from things far in front of it)
uniform float sh_skip = 0.0;      // metres next to the lamp that are not sampled (the lantern's own cage and bracket)
uniform bool sh_hard = false;     // true: one occluding sample is enough (a hard shadow)
uniform float bump_k = 1.0;       // relief of the textures (the world has no height maps): the height is made from the brightness, dark = deep, bright = high
uniform float bump_h = 0.04;     // metres between the darkest and the brightest pixel of a surface (0.012 until 2026-12-07)
uniform float cavity = 0.8;      // the dark grooves of a texture (between planks, mortar) get less light, its bright ridges more: depth of the relief (0: none)
uniform float ndl_min = 0.2;      // light on a face turned side-on / away (0.3 until 2026-12-07: flatter)
uniform float cap_k = 0.85;       // 1: the light never pushes a pixel past white (the hue of the flame stays: warm, not white), 0: no cap
uniform int nchars = 0;           // characters near the camera (feet xyz, height): the shadow rays pass through them (their own lamp shadow is CharShadow's)
uniform vec4 chars[8];
uniform float occl_k = 0.0;      // 1: outdoor pools check facing and line of sight (no light through a wall / gate)        // 1: a soft cap of the pool strength (no blown-out white next to a lamp)
// the height of a pixel: its brightness against the mean of its neighbourhood, so that on every surface the brightest pixel is the highest point (normalised per area)
float relief(vec2 uv, vec2 px) {
    vec3 c = texture(screen_tex, uv).rgb;
    float l = dot(c, vec3(0.299, 0.587, 0.114));
    vec3 m = texture(screen_tex, uv + vec2(px.x, px.y) * 5.0).rgb + texture(screen_tex, uv - vec2(px.x, px.y) * 5.0).rgb + texture(screen_tex, uv + vec2(px.x, -px.y) * 5.0).rgb + texture(screen_tex, uv - vec2(px.x, -px.y) * 5.0).rgb;
    float ml = dot(m * 0.25, vec3(0.299, 0.587, 0.114));
    return clamp(l / (ml + 0.02), 0.0, 2.5) * 0.5;
}
void fragment() {
    float d = texture(depth_tex, SCREEN_UV).x;
    vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, d);
    vec4 vp = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
    vp.xyz /= vp.w;
    vec3 wp = (INV_VIEW_MATRIX * vec4(vp.xyz, 1.0)).xyz;
    vec3 L = lpos - wp;
    float dist = length(L);
    if (dist > radius || d <= 0.00001) discard;
    vec3 n = normalize(cross(dFdx(vp.xyz), dFdy(vp.xyz)));
    if (dot(n, -vp.xyz) < 0.0) n = -n;
    n = normalize((INV_VIEW_MATRIX * vec4(n, 0.0)).xyz);
    float ndl_raw = dot(n, L / max(dist, 0.001));
    // bump from the brightness (surface gradient, Mikkelsen): the light picks out the grain, the planks and the stones instead of a flat plane
    vec3 nb = n;
    float h0 = 0.5;
    if (bump_k > 0.0) {
        vec2 px = 1.0 / VIEWPORT_SIZE;
        h0 = relief(SCREEN_UV, px);
        float dhx = clamp(relief(SCREEN_UV + vec2(px.x, 0.0), px) - h0, -0.3, 0.3) * bump_h * bump_k;
        float dhy = clamp(relief(SCREEN_UV + vec2(0.0, px.y), px) - h0, -0.3, 0.3) * bump_h * bump_k;
        vec3 dpx = dFdx(wp), dpy = dFdy(wp);
        vec3 r1 = cross(dpy, n), r2 = cross(n, dpx);
        float det = dot(dpx, r1);
        if (abs(det) > 1e-10) nb = normalize(abs(det) * n - sign(det) * (dhx * r1 + dhy * r2));
    }
    float ndl = max(dot(nb, L / max(dist, 0.001)), 0.0);
    float a = 1.0 / (att.x + dist * att.y + dist * dist * att.z);
    float fade = 1.0 - smoothstep(radius * 0.55, radius, dist);
    // a surface that faces away from the lamp (the far face of a wall / gate with the lamp on its other side) gets nothing; a small ambient part only for faces that are
    // turned towards the light or sideways
    float facing = smoothstep(-0.02, 0.3, ndl_raw);
    float lit = a * fade * (ndl_min + (1.0 - ndl_min) * ndl) * gain * (occl_k > 0.5 ? facing : 1.0);
    lit *= clamp(1.0 + cavity * bump_k * (h0 - 0.5) * 2.0, 0.45, 1.5);
    // line of sight in screen space: the segment surface -> lamp is sampled against the depth buffer; if the visible scene is clearly in front of the segment point, a wall is in between
    if (occl_k > 0.5 && lit > 0.0005) {
        vec3 st = wp + n * 0.12;
        float vis = 1.0;
        float hits = 0.0;
        float f_end = sh_skip > 0.0 ? max(0.0, 1.0 - sh_skip / max(dist, 0.001)) * float(sh_steps + 2) / float(sh_steps + 1) : 1.0;
        for (int i = 1; i <= 32; i++) {
            if (i > sh_steps) break;
            vec3 sp = mix(st, lpos, float(i) / float(sh_steps + 2) * f_end);
            vec4 v4 = VIEW_MATRIX * vec4(sp, 1.0);
            vec4 c4 = PROJECTION_MATRIX * v4;
            vec2 uv = c4.xy / c4.w * 0.5 + 0.5;
            if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0 || c4.w <= 0.0) continue;
            float sd = texture(depth_tex, uv).x;
            if (sd <= 0.00001) continue;
            vec4 sv = INV_PROJECTION_MATRIX * vec4(uv * 2.0 - 1.0, sd, 1.0);
            float scene_z = -sv.z / sv.w;
            float dz = -v4.z - scene_z;
            if (dz > 0.25 && nchars > 0) {
                // the occluder is a character (its hair and thin edges made a dotted shadow grid on the deck): not counted
                vec3 sw = (INV_VIEW_MATRIX * vec4(sv.xyz / sv.w, 1.0)).xyz;
                bool onChar = false;
                for (int c = 0; c < 8; c++) {
                    if (c >= nchars) break;
                    vec3 f = chars[c].xyz;
                    if (length(sw.xz - f.xz) < 0.55 && sw.y > f.y - 0.1 && sw.y < f.y + chars[c].w) { onChar = true; break; }
                }
                if (onChar) continue;
            }
            float w = smoothstep(0.25, 0.5, dz) * (1.0 - smoothstep(sh_thick * 0.75, sh_thick, dz));      // soft edges: no stair-steps of the depth buffer in the shadow
            if (sh_hard) hits += w; else vis *= mix(1.0, sh_k, w);
        }
        // a hard shadow needs an occluder that covers more than one sample: a single hit (the lip of a plank, a seam, a thin edge seen in the depth
        // buffer) only made isolated dark dots - a dotted grid on the deck round a lantern
        if (sh_hard) vis = mix(1.0, sh_k, smoothstep(0.6, 1.8, hits));
        lit *= vis;
    }
    lit = mix(lit, lit / (1.0 + lit), soft);
    vec3 base = min(texture(screen_tex, SCREEN_UV).rgb * inv_tint, vec3(1.6));
    // the lit surface keeps its own colour (x light) and gets a little of the flame's colour so that black corners are not left black
    vec3 add = (base * tex_k + vec3(floor_k)) * col * lit;
    // the flame's hue is kept: the light is scaled down before any channel of the pixel would pass white (a warm candle never turns a wall white)
    vec3 under = texture(screen_tex, SCREEN_UV).rgb;
    vec3 room = max(vec3(1.0) - under, vec3(0.0)) / max(add, vec3(1e-4));
    float fit = min(1.0, min(room.r, min(room.g, room.b)));
    ALBEDO = add * mix(1.0, fit, cap_k);
}";

    static Shader? shader, shaderNoChars;
    // SEADOGS_OLDRELIEF=1: the flatter light of before 2026-12-07 (bump 0.012 m, no cavity term, 0.3 side light)
    static readonly string Code = System.Environment.GetEnvironmentVariable("SEADOGS_OLDRELIEF") != "1" ? CodeBase
        : CodeBase.Replace("uniform float bump_h = 0.04;", "uniform float bump_h = 0.012;").Replace("uniform float cavity = 0.8;", "uniform float cavity = 0.0;").Replace("uniform float ndl_min = 0.2;", "uniform float ndl_min = 0.3;");
    /// <summary>The night colour of the world materials as a linear multiplier, inverted for the pool shader (outdoors only: <paramref name="on"/>).</summary>
    public static void SetTint(ShaderMaterial m, bool on)
    {
        var t = NightGrade.AlbedoTint;
        m.SetShaderParameter("inv_tint", on ? new Vector3(1f / Math.Max(MathF.Pow(t.R, 2.2f), 0.06f), 1f / Math.Max(MathF.Pow(t.G, 2.2f), 0.06f), 1f / Math.Max(MathF.Pow(t.B, 2.2f), 0.06f)) : Vector3.One);
    }
    public static int LitCount; public static float LitBase;       // test hook SEADOGS_POOLLOG: lit street pools now and the sum of their steady strength (no flicker)
    sealed class Pool { public MeshInstance3D Node = null!; public ShaderMaterial Mat = null!; public LocationLights.PointLight? Light; public float Base; public ShaderMaterial? Relief; }

    // ---- relief near a lamp (interiors): the world has no height maps and the (dim) pools only add light, so the grooves of the textures (mortar, the gaps
    // between planks, the grain) are darkened and their ridges brightened by a multiplying pass within the lamp's reach; the mean brightness is kept.
    // SEADOGS_RELIEF=<k> (default 0.35, 0 = off)
    static readonly float ReliefK = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_RELIEF"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rk) ? rk : 0.35f;
    static Shader? reliefShader;
    const string ReliefCode = @"
shader_type spatial;
render_mode blend_mul, unshaded, cull_front, depth_test_disabled, depth_draw_never, fog_disabled;
stencil_mode read, compare_not_equal, 64;
uniform sampler2D depth_tex : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_linear;
uniform float radius = 5.0;
uniform float k = 0.0;
float lum(vec2 uv) { return dot(texture(screen_tex, uv).rgb, vec3(0.299, 0.587, 0.114)); }
void fragment() {
    float d = texture(depth_tex, SCREEN_UV).x;
    if (d <= 0.00001) discard;
    vec4 vp = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, d, 1.0);
    vp.xyz /= vp.w;
    vec3 wp = (INV_VIEW_MATRIX * vec4(vp.xyz, 1.0)).xyz;
    float dist = length(MODEL_MATRIX[3].xyz - wp);
    if (dist > radius) discard;
    float fall = 1.0 - smoothstep(radius * 0.35, radius, dist);
    vec2 px = 1.0 / VIEWPORT_SIZE;
    float l = lum(SCREEN_UV);
    float m = (lum(SCREEN_UV + px * 3.0) + lum(SCREEN_UV - px * 3.0) + lum(SCREEN_UV + vec2(px.x, -px.y) * 3.0) + lum(SCREEN_UV - vec2(px.x, -px.y) * 3.0)
             + lum(SCREEN_UV + vec2(px.x * 7.0, 0.0)) + lum(SCREEN_UV - vec2(px.x * 7.0, 0.0)) + lum(SCREEN_UV + vec2(0.0, px.y * 7.0)) + lum(SCREEN_UV - vec2(0.0, px.y * 7.0))) * 0.125;
    float h = clamp(l / (m + 0.01) - 1.0, -0.6, 0.6);      // above / below the neighbourhood: ridge / groove
    ALBEDO = vec3(clamp(1.0 + k * fall * h * 1.6, 0.7, 1.3));
}";

    static ShaderMaterial AddRelief(MeshInstance3D pool, float radius)
    {
        reliefShader ??= new Shader { Code = ReliefCode };
        var m = new ShaderMaterial { Shader = reliefShader, RenderPriority = 9 };
        m.SetShaderParameter("radius", radius);
        pool.AddChild(new MeshInstance3D { Mesh = pool.Mesh, MaterialOverride = m, Name = "Relief", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 2f });
        return m;
    }
    sealed class State { public readonly Dictionary<LocationLights.PointLight, Pool> Pools = new(); public Pool? Hero; public bool Logged; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();

    static bool Wanted(string type) => type.Equals("candle", StringComparison.OrdinalIgnoreCase) || type.Equals("candelabrum", StringComparison.OrdinalIgnoreCase)
        || type.Equals("chandelier", StringComparison.OrdinalIgnoreCase) || type.Equals("heater", StringComparison.OrdinalIgnoreCase)
        || type.StartsWith("torchlight", StringComparison.OrdinalIgnoreCase) || type.Equals("lamp", StringComparison.OrdinalIgnoreCase);

    /// <summary>A light volume for other night effects (window spill): the node (visible = false at first) and its material (parameters gain, lpos).</summary>
    /// <summary>Crisp screen-space shadows for a pool (the lanterns of sea_lights): many samples, a hard edge, only near occluders (characters, guns, barrels), the lamp's own cage skipped.</summary>
    /// These pools also leave the characters out (stencil <see cref="CharShading.Stencil"/>): a character is lit by the same lantern in its own material
    /// (smooth normals); the pool's normals come from the depth buffer, one per triangle, and its hard shadows broke the low-poly models into dark and bright facets.
    public static void SetShadows(ShaderMaterial m, int steps, float k, float thick, float skip)
    {
        LeaveCharacters(m);
        m.SetShaderParameter("sh_steps", steps); m.SetShaderParameter("sh_k", k); m.SetShaderParameter("sh_thick", thick); m.SetShaderParameter("sh_skip", skip); m.SetShaderParameter("sh_hard", true);
    }

    /// <summary>The pool skips the pixels of the characters (stencil <see cref="CharShading.Stencil"/>); the uniforms set so far are kept. SEADOGS_POOLCHARS=1: no-op.</summary>
    static readonly bool OldIndoorPools = System.Environment.GetEnvironmentVariable("SEADOGS_OLDINDOOR") == "1";
    public static void LeaveCharacters(ShaderMaterial m)
    {
        shaderNoChars ??= new Shader { Code = Code.Replace("fog_disabled;", $"fog_disabled;\nstencil_mode read, compare_not_equal, {CharShading.Stencil};") };
        if (CharShading.PoolsOnChars || m.Shader == shaderNoChars) return;
        var keep = new List<(StringName, Variant)>();
        foreach (var u in m.Shader.GetShaderUniformList())
        {
            var nm = (string)u.AsGodotDictionary()["name"];
            keep.Add((nm, m.GetShaderParameter(nm)));
        }
        m.Shader = shaderNoChars;
        foreach (var (nm, v) in keep) if (v.VariantType != Variant.Type.Nil) m.SetShaderParameter(nm, v);
    }

    // the pools that trace shadows: they get the characters near the camera every frame (UpdateCharacters)
    static readonly List<WeakReference<ShaderMaterial>> tracing = new();
    static readonly Vector4[] charCaps = new Vector4[8];
    static ulong charsFrame;
    static readonly bool CharsOccl = System.Environment.GetEnvironmentVariable("SEADOGS_CHAROCCL") == "1";      // the old look: characters occlude the pools' rays

    static void UpdateCharacters()
    {
        if (CharsOccl || Engine.GetProcessFrames() == charsFrame) return;
        charsFrame = Engine.GetProcessFrames();
        var cam = (Engine.GetMainLoop() as SceneTree)?.Root?.GetViewport()?.GetCamera3D();
        if (cam == null) return;
        var cp = cam.GlobalPosition;
        int n = 0;
        foreach (var c in CharacterView.All.Values.Where(c => c.Placed && c.IsInsideTree() && c.Visible).OrderBy(c => c.GlobalPosition.DistanceSquaredTo(cp)).Take(8))
        {
            var f = c.GlobalPosition;
            charCaps[n++] = new Vector4(f.X, f.Y, f.Z, CharacterView.CharHeight + 0.15f);
        }
        for (int i = tracing.Count - 1; i >= 0; i--)
        {
            if (!tracing[i].TryGetTarget(out var m) || !GodotObject.IsInstanceValid(m)) { tracing.RemoveAt(i); continue; }
            m.SetShaderParameter("nchars", n);
            if (n > 0) m.SetShaderParameter("chars", charCaps);
        }
    }

    public static (MeshInstance3D node, ShaderMaterial mat) MakePool(Node parent, string name, Color col, Vector3 att, float radius, float floorK)
    {
        var p = NewPool(parent, name, col, att, radius, floorK, 5f, 1f);
        tracing.Add(new WeakReference<ShaderMaterial>(p.Mat));
        return (p.Node, p.Mat);
    }

    static Pool NewPool(Node parent, string name, Color col, Vector3 att, float radius, float floorK = 0.04f, float texK = 4.5f, float soft = 0f)
    {
        shader ??= new Shader { Code = Code };
        var mat = new ShaderMaterial { Shader = shader, RenderPriority = 9 };
        mat.SetShaderParameter("col", new Vector3(col.R, col.G, col.B));
        mat.SetShaderParameter("att", att);
        mat.SetShaderParameter("radius", radius);
        mat.SetShaderParameter("floor_k", floorK);
        mat.SetShaderParameter("tex_k", texK);
        mat.SetShaderParameter("soft", soft);
        mat.SetShaderParameter("occl_k", soft > 0.5f ? 1f : 0f);
        var mi = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 24, Rings = 12 }, MaterialOverride = mat, Name = name,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 2f, Visible = false,
        };
        parent.AddChild(mi);
        return new Pool { Node = mi, Mat = mat };
    }

    public static void Tick(LocationView loc, Interp it, float dt)
    {
        UpdateCharacters();
        if (Off || !ModelFactory.ForwardPlus) return;
        var st = states.GetOrCreateValue(loc);
        float lvl = LocationLamps.Eased;                    // streets too: the town lamps / torches of the evening get a pool of light
        bool ownDeck = BoardingLights.UsesOwnLamps(loc);          // sea_lights: a cabin / deck below with its own lamps is lit like an interior (candles too)
        bool outdoor = !loc.Indoor && !ownDeck;
        if (lvl <= 0.001f)
        {
            foreach (var p in st.Pools.Values) p.Node.Visible = false;
            if (st.Hero != null) st.Hero.Node.Visible = false;
            return;
        }
        // new lights of this location (the script adds them when the location is built)
        foreach (var l in LocationLights.Lights)
        {
            if (!ReferenceEquals(l.Owner, loc) || st.Pools.ContainsKey(l) || !Wanted(l.Type.Name) || (outdoor && !Lamp(l.Type.Name))) continue;
            var c = l.Type.Color;
            if (c.R + c.G + c.B < 0.3f) c = new Color(1.2f, 0.7f, 0.4f);                                  // candelabrum: black in lights.ini
            float mx = Math.Max(c.R, Math.Max(c.G, c.B));
            c = NightGrade.Old ? new Color(c.R / mx, c.G / mx, c.B / mx).Lerp(new Color(1f, 0.82f, 0.58f), 0.35f) : new Color(c.R / mx, c.G / mx, c.B / mx).Lerp(Amber, 0.5f);       // the colour only (strength comes from the attenuation): warm amber, never white
            float r = Math.Min(outdoor ? (NightGrade.Old ? 9f : OutdoorRadius) : MaxRadius, Math.Max(2.5f, l.Type.Range));
            if (l.Type.Name.Equals("candle", StringComparison.OrdinalIgnoreCase)) r = Math.Min(r, CandleRadius);
            var p = NewPool(loc, "IndoorLight_" + l.Type.Name, c, outdoor && !NightGrade.Old ? new Vector3(0.3f, 2.2f, 0.35f) : new Vector3(l.Type.Att0, l.Type.Att1, l.Type.Att2), r, outdoor ? (NightGrade.Old ? 0.13f : 0.02f) : 0.05f, outdoor ? (NightGrade.Old ? 3f : 5f) : 4.5f, outdoor && !NightGrade.Old ? 1f : 0f);
            p.Light = l; p.Node.Position = l.Pos;
            if (ownDeck || (!outdoor && !OldIndoorPools)) LeaveCharacters(p.Mat);      // interiors too: the pools' per-triangle depth normals made the characters blotchy and pale          // sea_lights on a deck with its own lamps: the characters are lit smoothly in their material
            if (!outdoor && ReliefK > 0f) p.Relief = AddRelief(p.Node, r);
            st.Pools[l] = p;
            PoolAudit.Register(loc, outdoor ? "street" : "indoor", l.Origin + " [" + l.Type.Name + "]", l.Pos, r);
        }
        if (!st.Logged && st.Pools.Count > 0) { st.Logged = true; GD.Print($"[indoorlights] {loc.Ent.Root.Get("id")?.Value}: {st.Pools.Count} light pools, level {lvl:0.00}"); }
        int litN = 0; float litB = 0f;
        foreach (var kv in st.Pools.ToArray())
        {
            if (!GodotObject.IsInstanceValid(kv.Value.Node) || !LocationLights.Lights.Contains(kv.Key)) { if (GodotObject.IsInstanceValid(kv.Value.Node)) kv.Value.Node.QueueFree(); st.Pools.Remove(kv.Key); continue; }
            float g = lvl * kv.Key.Gain * kv.Key.K * K * (outdoor ? (NightGrade.Old ? 1.3f : OutdoorK) : IndoorPoolK);
            kv.Value.Node.Visible = g > 0.01f;
            kv.Value.Mat.SetShaderParameter("gain", g);
            kv.Value.Relief?.SetShaderParameter("k", Math.Min(g / Math.Max(IndoorPoolK, 0.01f), 1f) * ReliefK);
            kv.Value.Mat.SetShaderParameter("lpos", kv.Value.Node.GlobalPosition);
            SetTint(kv.Value.Mat, outdoor);
            if (g > 0.01f) { litN++; litB += lvl * kv.Key.Gain; }
        }
        LitCount = litN; LitBase = litB;
        // the hero's own reach of light: warm, soft, short
        var hero = outdoor ? null : CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer && c.Placed);
        if (hero != null)
        {
            st.Hero ??= NewPool(loc, "IndoorLight_hero", new Color(1.1f, 0.6f, 0.3f), new Vector3(1.0f, 0.5f, 0.12f), PlayerRadius);
            st.Hero.Node.GlobalPosition = hero.GlobalPosition + new Vector3(0f, 1.6f, 0f);
            st.Hero.Node.Visible = true;
            st.Hero.Mat.SetShaderParameter("gain", lvl * 0.26f * K);
            st.Hero.Mat.SetShaderParameter("lpos", st.Hero.Node.GlobalPosition);
        }
    }
}
