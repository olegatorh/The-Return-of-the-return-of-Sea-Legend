using System;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// A drifting cloud layer over the sky box (land and sea). The original sky (sky.cpp) is a static box texture with the clouds baked in; this adds one procedural
/// layer: noise clouds on a flat layer high above the viewer (so they thin out and squash toward the horizon), carried by the weather record's wind (Wind.Angle,
/// Wind.Speed), thicker and darker with rain and storms, lit from the sun's side and tinted by the record's sun / fog colours (orange at sunset, dark at night).
/// One dome around the camera, unshaded, alpha-blended, no depth write, drawn after the night sky (stars stay visible between the clouds). SEADOGS_NOCLOUDS=1 switches it off.
/// </summary>
public partial class SkyClouds : Node3D
{
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOCLOUDS") != null;

    const string Code = @"
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, fog_disabled;
global uniform float lin;
uniform vec2 drift;                 // the wind carries the layer: offset in layer units
uniform float cover : hint_range(0.0, 1.0) = 0.4;
uniform float gloom : hint_range(0.0, 1.0) = 0.0;       // 0 fair weather .. 1 storm: darker undersides
uniform float night : hint_range(0.0, 1.0) = 0.0;
uniform float opacity = 0.85;
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 lit_col = vec3(1.0);
uniform vec3 shade_col = vec3(0.5);
uniform vec3 fog_col = vec3(0.8);
uniform vec3 sun_col = vec3(1.0);
varying vec3 dir;
vec3 to_lin(vec3 c) { return mix(c, pow(max(c, vec3(0.0)), vec3(2.2)), lin); }
uniform sampler2D noise : filter_linear, repeat_enable;      // tileable fractal value noise (built once on the CPU)
float fbm(vec2 p) {
    float v = texture(noise, p * 0.11).r * 0.6;
    v += texture(noise, p * 0.27 + 0.37).r * 0.3;
    v += texture(noise, p * 0.71 + 0.71).r * 0.1;
    return v;
}
void vertex() { dir = VERTEX; }
void fragment() {
    vec3 d = normalize((INV_VIEW_MATRIX * vec4(-VIEW, 0.0)).xyz);           // the view ray in the world (not the interpolated mesh position)
    float up = d.y;
    float hz = smoothstep(0.03, 0.30, up);                                  // fades into the horizon haze
    if (hz <= 0.001) { discard; }
    vec2 uv = d.xz / (up + 0.18) * 0.9 + drift;                             // flat layer: perspective squeezes it toward the horizon
    float c = fbm(uv);
    float dens = smoothstep(1.0 - cover - 0.06, 1.0 - cover + 0.12, c);
    // the sun side of a cloud is thinner (light shines through): a second sample toward the sun gives the lit rim
    vec2 sd = normalize(sun_dir.xz + vec2(0.0001)) * 0.07;
    float c2 = fbm(uv + sd);
    float rim = clamp((c - c2) * 5.0 + 0.5, 0.0, 1.0);                      // > 0.5: lit edge
    float sunk = pow(max(dot(d, normalize(sun_dir)), 0.0), 3.0);
    vec3 lit = to_lin(lit_col), shade = to_lin(shade_col), fogc = to_lin(fog_col), suncol = to_lin(sun_col);
    vec3 col = mix(shade, lit, clamp(rim * (1.0 - gloom * 0.6) + (1.0 - dens) * 0.25, 0.0, 1.0));
    col += suncol * sunk * (1.0 - night) * 0.35 * (1.0 - gloom);            // glow of the sun behind the clouds
    col = mix(fogc, col, hz);
    float a = dens * hz * opacity;
    ALBEDO = col;
    ALPHA = clamp(a, 0.0, 1.0);
}";

    static ImageTexture? noiseTex;

    /// <summary>A 256x256 tileable fractal value noise (3 octaves, smoothly interpolated lattices, normalised to 0..1).</summary>
    static ImageTexture MakeNoise()
    {
        const int N = 256;
        var rnd = new Random(7);
        var acc = new float[N * N];
        float amp = 1f, total = 0f;
        foreach (int cells in new[] { 6, 12, 24 })
        {
            var lat = new float[cells * cells];
            for (int i = 0; i < lat.Length; i++) lat[i] = (float)rnd.NextDouble();
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fx = (float)x / N * cells, fy = (float)y / N * cells;
                    int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
                    float tx = fx - x0, ty = fy - y0; tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
                    int xa = x0 % cells, xb = (x0 + 1) % cells, ya = y0 % cells, yb = (y0 + 1) % cells;
                    float v = Mathf.Lerp(Mathf.Lerp(lat[ya * cells + xa], lat[ya * cells + xb], tx), Mathf.Lerp(lat[yb * cells + xa], lat[yb * cells + xb], tx), ty);
                    acc[y * N + x] += v * amp;
                }
            total += amp; amp *= 0.5f;
        }
        var data = new byte[N * N];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)Math.Clamp(acc[i] / total * 255f, 0f, 255f);
        var img = Image.CreateFromData(N, N, false, Image.Format.R8, data);
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    ShaderMaterial? mat;
    MeshInstance3D? dome;
    Vector2 drift;
    float cover = -1f, gloom, night;
    Vector3 sunDir = new(0, 1, 0);
    Color lit = Colors.White, shade = Colors.Gray, fog = Colors.White, sun = Colors.White;

    static float F(Attr? a, string k, float def) => a?.Find(k, false)?.Value is { Length: > 0 } v ? Conv.ParseFloatPrefix(v) : def;
    static int GInt(Interp it, string n) => it.Globals.TryGetValue(n, out var s) ? Conv.ToInt(s.Val) : 0;
    static Color Rgb(string? v, Color def)
    {
        if (!long.TryParse(v, out long c)) return def;
        return new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);
    }

    /// <summary>Follows the camera; <paramref name="skyOn"/> = the location / sea has a Sky entity (indoors there is none).</summary>
    public void Sync(Interp it, Camera3D? cam, float dt, bool skyOn)
    {
        if (Off || cam == null || !skyOn || !it.Globals.TryGetValue("Weather", out var w) || w.Val.Attr is not { } wa) { if (dome != null) dome.Visible = false; return; }
        if (dome == null)
        {
            mat = new ShaderMaterial { Shader = new Shader { Code = Code }, RenderPriority = -6 };
            dome = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 1200f, Height = 2400f, RadialSegments = 32, Rings = 16 }, MaterialOverride = mat, Name = "SkyClouds",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-1300, -1300, -1300), new Vector3(2600, 2600, 2600)),
            };
            mat.SetShaderParameter("noise", noiseTex ??= MakeNoise());
            AddChild(dome);
        }
        dome.Visible = true;
        dome.GlobalPosition = cam.GlobalPosition;

        // ---- what the weather says
        bool storm = GInt(it, "bWeatherIsStorm") != 0, rain = GInt(it, "bWeatherIsRain") != 0 || F(wa, "Rain.NumDrops", 0f) > 0f;
        float h = 12f;
        if (it.Globals.TryGetValue("Environment", out var e) && e.Val.Attr is { } ea) h = F(ea, "time", 12f);
        float nightK = h >= 12f ? Mathf.SmoothStep(19.5f, 22f, h) : 1f - Mathf.SmoothStep(4.5f, 6.5f, h);
        float wantCover = storm ? 0.95f : rain ? 0.78f : 0.5f;
        float wantGloom = storm ? 1f : rain ? 0.6f : 0f;
        float wspd = F(wa, "Wind.Speed", 5f), wang = F(wa, "Wind.Angle", 0f);
        float ha = F(wa, "Sun.HeightAngle", 0.9f), az = F(wa, "Sun.AzimuthAngle", 0f);
        var wantSun = new Vector3(MathF.Cos(az) * MathF.Cos(ha), MathF.Sin(ha), MathF.Sin(az) * MathF.Cos(ha)).Normalized();
        var fogC = Rgb(wa.Find("Fog.Color", false)?.Value, new Color(0.8f, 0.8f, 0.85f));
        var sunC = Rgb(wa.Find("Sun.Color", false)?.Value, Colors.White);
        var skyC = Rgb(wa.Find("Sky.Color", false)?.Value, Colors.White);
        // lit side: the sun's colour over the haze; the underside: the haze colour darkened by the gloom
        // lit side: haze + sun colour, desaturated (clouds are mostly grey-white) and lifted; the underside is a darker, cooler copy
        var mix = new Color(fogC.R * 0.5f + sunC.R * 0.5f, fogC.G * 0.5f + sunC.G * 0.5f, fogC.B * 0.5f + sunC.B * 0.5f);
        float gr = mix.R * 0.3f + mix.G * 0.59f + mix.B * 0.11f;
        float sat = 0.45f, lift = 1.3f;
        var wantLit = new Color(Math.Min(1f, (gr + (mix.R - gr) * sat) * lift), Math.Min(1f, (gr + (mix.G - gr) * sat) * lift), Math.Min(1f, (gr + (mix.B - gr) * sat) * lift));
        float sh = 0.62f - 0.32f * wantGloom;
        var wantShade = new Color(wantLit.R * sh, wantLit.G * sh * 1.02f, wantLit.B * sh * 1.08f + 0.01f);

        // ---- glide (the weather record changes with the hour: no jumps)
        float k = cover < 0f ? 1f : 1f - MathF.Exp(-dt / Math.Max(3f, SeaWaves.Tau));
        if (cover < 0f) cover = wantCover;
        cover += (wantCover - cover) * k; gloom += (wantGloom - gloom) * k; night += (nightK - night) * k;
        sunDir = sunDir.Lerp(wantSun, k).Normalized();
        lit = lit.Lerp(wantLit, k); shade = shade.Lerp(wantShade, k); fog = fog.Lerp(fogC, k); sun = sun.Lerp(sunC, k);
        // the wind blows TOWARD Wind.Angle; the layer moves slowly (a fraction of the wind speed per second, scaled so that it is visible but calm)
        drift += new Vector2(MathF.Cos(wang), MathF.Sin(wang)) * wspd * 0.0016f * dt;

        mat!.SetShaderParameter("drift", drift);
        mat.SetShaderParameter("cover", Math.Clamp(cover * (1f - 0.35f * night), 0f, 1f));      // clear nights keep their stars
        mat.SetShaderParameter("gloom", gloom);
        mat.SetShaderParameter("night", night);
        mat.SetShaderParameter("opacity", Math.Clamp(0.88f - 0.25f * night * (1f - gloom), 0.4f, 0.95f));
        mat.SetShaderParameter("sun_dir", sunDir);
        mat.SetShaderParameter("lit_col", new Vector3(lit.R, lit.G, lit.B));
        mat.SetShaderParameter("shade_col", new Vector3(shade.R, shade.G, shade.B));
        mat.SetShaderParameter("fog_col", new Vector3(fog.R, fog.G, fog.B));
        mat.SetShaderParameter("sun_col", new Vector3(sun.R, sun.G, sun.B));
    }
}
