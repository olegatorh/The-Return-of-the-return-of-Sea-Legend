// World-map sea (the port's own; the open-sea water lives in water/boujie and is not touched).
// Original (WdmSea): sea.tga = a picture of the whole world (deep / shallow baked in), plus the animated 32-frame wave texture added at alpha 0.5 in sRGB space
// (SrcAlpha * wave + Dest). The port keeps both and works in sRGB space too (adding in linear light made the sea grey under Forward+), and adds:
//  * large-scale colour variation (deep / teal patches), a shallow tint and an animated foam rim by the distance to the coast (distance field of the land mask),
//  * wave normals (animated wave texture gradient + two scrolling noise layers) lit by the sun, at night by the moon (glitter path), star-like sparkles at night.
// Everything is computed in sRGB and converted at the end (global `lin` = 1 under Forward+). The whole map is multiplied by a day/night colour on the canvas
// afterwards (WorldMap.ApplyDaylight): `tint` is that colour, so the glints can be lifted above it.
shader_type spatial;
render_mode unshaded, cull_disabled;

global uniform float lin;
uniform sampler2D base_tex : filter_linear_mipmap_anisotropic, repeat_disable;     // sea.tga as stored (sRGB values)
uniform sampler2D wave_a : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D wave_b : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D coast_tex : filter_linear, repeat_disable;                       // distance to the coast / coast_max
uniform float coast_max = 60.0;
uniform vec2 coast_origin = vec2(0.0);                                              // engine x, z of the field's corner
uniform vec2 coast_size = vec2(1.0);
uniform float world = 2000.0;
uniform float ani_tiling = 0.015;
uniform float k = 0.0;
uniform float night = 0.0;                                                          // 0 = day, 1 = full night
uniform vec3 tint = vec3(1.0);                                                      // canvas multiply colour of the current hour
uniform int dbg = 0;                                                                // SEADOGS_MAPSEADBG: 1 base only, 2 + colour variation, 3 + shallow tint, 4 + wave texture (no normals)
uniform float wave_amount = 0.5;                                                    // original alpha of the animated texture

varying vec3 wp3;
void vertex() { wp3 = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }

float hash(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
float fbm(vec2 p) { return vnoise(p) * 0.55 + vnoise(p * 2.03 + 7.3) * 0.3 + vnoise(p * 4.1 + 3.1) * 0.15; }
float lum(vec3 c) { return dot(c, vec3(0.299, 0.587, 0.114)); }
vec3 srgb_to_lin(vec3 c) { return mix(c, mix(c / 12.92, pow((max(c, vec3(0.0)) + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c)), lin); }

void fragment() {
    vec2 p = wp3.xz;
    float t = TIME;
    vec3 col = texture(base_tex, p / world + 0.5).rgb;
    vec3 dbgcol = col;                                  // (dbg 1 = the base picture only)

    // large-scale variation, drifting very slowly: brightness and a teal / indigo hue shift
    float big = fbm(p * 0.0045 + vec2(t * 0.004, -t * 0.003));
    float mid = fbm(p * 0.016 + vec2(-t * 0.01, t * 0.007) + 11.0);
    col *= 0.82 + 0.36 * big;
    col = mix(col, col * vec3(0.78, 1.12, 1.12) + vec3(0.0, 0.02, 0.03), smoothstep(0.45, 0.8, mid) * 0.6);
    col = mix(col, col * vec3(0.9, 0.95, 1.12), smoothstep(0.55, 0.2, mid) * 0.4);

 if (dbg == 2) dbgcol = col;
    // distance to the coast (engine z = -world z)
    vec2 cuv = (vec2(p.x, -p.y) - coast_origin) / coast_size;
    float dist = texture(coast_tex, cuv).r * coast_max;
    if (cuv.x < 0.0 || cuv.y < 0.0 || cuv.x > 1.0 || cuv.y > 1.0) dist = coast_max;
    float shallow = 1.0 - smoothstep(3.0, 40.0, dist);
    col = mix(col, vec3(0.16, 0.58, 0.62), shallow * mix(0.35, 0.18, night));

 if (dbg == 3) dbgcol = col;
    // animated waves of the original (two frames lerped), the uv is warped a little so the 67-unit tile does not repeat visibly
    vec2 wuv = p * ani_tiling + vec2(sin(p.y * 0.011 + p.x * 0.007) + 0.6 * sin(p.x * 0.019 - p.y * 0.013 + 2.0), sin(p.x * 0.009 - p.y * 0.012 + 4.0) + 0.6 * sin(p.y * 0.021 + p.x * 0.015 + 1.0)) * 0.12;
    vec3 w = mix(texture(wave_a, wuv).rgb, texture(wave_b, wuv).rgb, k);
    col += w * wave_amount * mix(1.0, 0.3, night);

 if (dbg == 4) dbgcol = col;
    // normals: wave texture gradient + two scrolling noise layers
    float e = 0.004;
    float wl = lum(mix(texture(wave_a, wuv).rgb, texture(wave_b, wuv).rgb, k));
    float wx = lum(mix(texture(wave_a, wuv + vec2(e, 0.0)).rgb, texture(wave_b, wuv + vec2(e, 0.0)).rgb, k));
    float wz = lum(mix(texture(wave_a, wuv + vec2(0.0, e)).rgb, texture(wave_b, wuv + vec2(0.0, e)).rgb, k));
    vec2 g = vec2(wx - wl, wz - wl) * mix(5.0, 0.0, night);
    // analytic sum of sines (smooth gradients: noise gradients showed the lattice in the glitter)
    const vec2 D[5] = vec2[5](vec2(0.8, 0.6), vec2(-0.6, 0.8), vec2(0.97, -0.25), vec2(-0.3, -0.95), vec2(0.5, -0.87));
    const float F[5] = float[5](0.09, 0.14, 0.2, 0.29, 0.41);                       // wavelengths 15..70 map units: finer ones only alias into a moire on the map
    const float S[5] = float[5](0.9, -1.1, 1.4, -1.7, 2.0);
    for (int i = 0; i < 5; i++) {
        float ph = dot(D[i], p) * F[i] + t * S[i] * 0.5 + float(i) * 1.7 + sin(dot(p, vec2(0.017, -0.011) * (1.0 + float(i) * 0.6)) + float(i)) * 3.0 + sin(dot(p, vec2(-0.009, 0.023)) * (1.0 + float(i) * 0.4)) * 2.0;
        g += D[i] * cos(ph) * mix(1.0, 0.6, night) * F[i];
    }
    vec3 N = normalize(vec3(-g.x, 1.0, -g.y));
    vec3 V = normalize(CAMERA_POSITION_WORLD - wp3);
    vec3 Ld = normalize(vec3(-0.35, 0.75, 0.45));      // sun
    vec3 Lm = normalize(vec3(0.3, 0.6, -0.55));        // moon
    vec3 L = normalize(mix(Ld, Lm, night));
    float diff = dot(N, L);
    col *= 0.92 + 0.22 * diff;
    float spec = pow(max(dot(N, normalize(L + V)), 0.0), mix(110.0, 60.0, night));
    vec3 spec_col = mix(vec3(1.0, 0.95, 0.82) * 0.45, vec3(0.62, 0.74, 1.0) * 0.2, night);
    col += spec_col * spec * (1.0 - 0.5 * shallow) / mix(vec3(1.0), max(tint, vec3(0.2)), night);

    // night: star-like sparkles (twinkling cells), brighter over the open sea
    float sp = 0.0;
    {
        vec2 cp = p * 0.14;
        vec2 ci = floor(cp);
        float h1 = hash(ci), h2 = hash(ci + 17.0);
        vec2 off = vec2(h1, h2) * 0.6 + 0.2;
        float dd = length(fract(cp) - off);
        float tw = 0.5 + 0.5 * sin(t * (1.5 + h1 * 3.0) + h2 * 40.0);
        sp = step(0.8, h1) * smoothstep(0.22, 0.0, dd) * tw * (1.0 - shallow * 0.6);
    }
    col += vec3(0.55, 0.7, 1.0) * sp * night * 0.7 / max(tint, vec3(0.2));
    col += vec3(1.0, 0.98, 0.9) * sp * (1.0 - night) * 0.12;

    // foam rim at the coast: pulsing bands that break up with noise
    float fn = fbm(p * 0.35 + vec2(t * 0.15, -t * 0.1));
    float pulse = 0.5 + 0.5 * sin(t * 0.9 + dist * 0.55 + fn * 5.0);
    float foam = (1.0 - smoothstep(1.0, 4.0 + 3.5 * pulse, dist + (fn - 0.5) * 3.0)) * 0.8
               + (1.0 - smoothstep(5.0, 7.5, dist + (fn - 0.5) * 3.0)) * smoothstep(0.55, 0.8, fn + 0.25 * pulse) * 0.35;
    col = mix(col, mix(vec3(0.93, 0.98, 1.0), vec3(0.6, 0.72, 0.9), night * 0.5), clamp(foam, 0.0, 1.0));

    ALBEDO = srgb_to_lin(clamp(dbg > 0 ? dbgcol : col, 0.0, 1.0));
}
