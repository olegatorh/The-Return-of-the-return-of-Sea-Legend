using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Surface detail for the low-res original textures (port addition, not in the original): a light unsharp mask on the texture and a bump taken from the
/// texture's own brightness (screen-space derivatives, no tangents or normal maps needed): plank seams, folds of cloth and carvings catch the light
/// instead of being painted flat. SEADOGS_NODETAIL2=1 turns it off (bump and sharpening 0).
/// </summary>
public static class ModelDetail
{
    public static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NODETAIL2") == "1";

    /// <summary>GLSL helpers, pasted before vertex(): sharp_tex (texture + unsharp mask) and bump_normal (Mikkelsen's surface-gradient bump from a height).</summary>
    public const string Glsl = @"
vec4 sharp_tex(sampler2D s, vec2 uv, float k) {
    vec4 c = texture(s, uv);
    if (k <= 0.0) return c;
    vec2 px = max(1.0 / vec2(textureSize(s, 0)), fwidth(uv));
    vec3 b = (texture(s, uv + vec2(px.x, 0.0)).rgb + texture(s, uv - vec2(px.x, 0.0)).rgb
            + texture(s, uv + vec2(0.0, px.y)).rgb + texture(s, uv - vec2(0.0, px.y)).rgb) * 0.25;
    c.rgb = clamp(c.rgb + k * (c.rgb - b), 0.0, 1.0);
    return c;
}
vec3 bump_normal(vec3 n, vec3 p, float h, float k) {
    if (k <= 0.0) return n;
    vec3 dpdx = dFdx(p), dpdy = dFdy(p);
    float dhx = dFdx(h), dhy = dFdy(h);
    vec3 r1 = cross(dpdy, n), r2 = cross(n, dpdx);
    float det = dot(dpdx, r1);
    if (abs(det) < 1e-12) return n;
    vec3 g = sign(det) * (dhx * r1 + dhy * r2);
    return normalize(abs(det) * n - k * g);
}
";
}

/// <summary>
/// Ship hulls, masts and yards at sea: lit by the weather's sun (Sun.Color / Sun.Ambient / sun direction) like the original's D3D sun light, plus
/// <see cref="ModelDetail"/>. Before they were drawn unshaded (texture only) and looked flat. The light is normalised so that the mean brightness
/// stays the old one (the day/night grading is applied elsewhere): only the sides facing the sun get brighter and the others darker.
/// SEADOGS_FLATSHIPS=1: the old unshaded look.
/// </summary>
public static class ShipShading
{
    public static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_FLATSHIPS") == "1";
    public static float Bump = 0.03f, Sharp = 0.65f;

    static Shader? shader;
    static readonly string Code = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
uniform sampler2D tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = true;
uniform float scissor = -1.0;
uniform vec3 tint = vec3(1.0);
uniform float bump = 0.012;
uniform float sharp = 0.45;
global uniform vec3 ship_amb;
global uniform vec3 ship_sun;
global uniform vec3 ship_sun_dir;
varying vec3 wpos;
varying vec3 wn;
" + ModelDetail.Glsl + @"
void vertex() {
    wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = mat3(MODEL_MATRIX) * NORMAL;
}
void fragment() {
    vec4 t = has_tex ? sharp_tex(tex, UV, sharp) : vec4(1.0);
    if (scissor >= 0.0 && t.a < scissor) discard;
    vec3 n = normalize(wn);
    if (dot(n, CAMERA_POSITION_WORLD - wpos) < 0.0) n = -n;          // double-sided models: the inner side of a bulwark is lit as itself
    n = bump_normal(n, wpos, dot(t.rgb, vec3(0.299, 0.587, 0.114)), bump);
    float nl = dot(n, ship_sun_dir);
    vec3 lit = ship_amb * (0.82 + 0.18 * n.y) + ship_sun * max(nl, 0.0);
    ALBEDO = t.rgb * tint * lit;
}";

    static bool globalsAdded;
    public static void EnsureGlobals() => AddGlobals();
    static void AddGlobals()
    {
        if (globalsAdded) return;
        globalsAdded = true;
        // added once per run (project.godot declares no globals; GlobalShaderParameterGetList is editor-only and logs an error at runtime)
        RenderingServer.GlobalShaderParameterAdd("ship_amb", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0.55f, 0.55f, 0.55f));
        RenderingServer.GlobalShaderParameterAdd("ship_sun", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0.8f, 0.8f, 0.8f));
        RenderingServer.GlobalShaderParameterAdd("ship_sun_dir", RenderingServer.GlobalShaderParameterType.Vec3, new Vector3(0.3f, 0.8f, 0.3f).Normalized());
    }

    public static bool Is(Material? m) => m is ShaderMaterial sm && shader != null && sm.Shader == shader;

    /// <summary>Sets the light of all ships from the weather's colours (0..1) and the direction towards the sun (Godot space).</summary>
    public static void SetLight(Vector3 amb, Vector3 sun, Vector3 dir)
    {
        AddGlobals();
        static float Lum(Vector3 c) => 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;
        float mean = Lum(amb) + 0.55f * Lum(sun);                    // the brightness of a typical surface (mean N.L of the visible sides ~0.55)
        float s = Math.Clamp(1.05f / Math.Max(mean, 0.05f), 0.6f, 3f);   // ... is the old unshaded brightness
        RenderingServer.GlobalShaderParameterSet("ship_amb", amb * s);
        RenderingServer.GlobalShaderParameterSet("ship_sun", sun * s);
        RenderingServer.GlobalShaderParameterSet("ship_sun_dir", dir.Normalized());
    }

    static ShaderMaterial Make(StandardMaterial3D src)
    {
        AddGlobals();
        shader ??= new Shader { Code = Code };
        var m = new ShaderMaterial { Shader = shader };
        if (src.AlbedoTexture != null) m.SetShaderParameter("tex", src.AlbedoTexture);
        else m.SetShaderParameter("has_tex", false);
        if (src.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) m.SetShaderParameter("scissor", 0.5f);
        var c = src.AlbedoColor;
        m.SetShaderParameter("tint", new Vector3(c.R, c.G, c.B));
        m.SetShaderParameter("bump", ModelDetail.Off ? 0f : Bump);
        m.SetShaderParameter("sharp", ModelDetail.Off ? 0f : Sharp);
        if (src.HasMeta("tex")) m.SetMeta("tex", src.GetMeta("tex"));
        return m;
    }

    /// <summary>Replaces the plain textured materials of a freshly built ship model (hull, masts, yards); sails, flags and ropes keep their own.</summary>
    public static void Apply(Node root)
    {
        if (Off) return;
        var done = new Dictionary<StandardMaterial3D, ShaderMaterial>();
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mi = (MeshInstance3D)n;
            if (mi.MaterialOverride != null || mi.Mesh is not ArrayMesh mesh) continue;
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            {
                if (mesh.SurfaceGetMaterial(i) is not StandardMaterial3D sm || sm.VertexColorUseAsAlbedo || sm.ShadingMode != BaseMaterial3D.ShadingModeEnum.Unshaded
                    || (sm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled && sm.Transparency != BaseMaterial3D.TransparencyEnum.AlphaScissor)) continue;
                if (!done.TryGetValue(sm, out var shm)) done[sm] = shm = Make(sm);
                mesh.SurfaceSetMaterial(i, shm);
            }
        }
    }
}
