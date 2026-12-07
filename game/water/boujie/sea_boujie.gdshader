// Sea water in the manner of "Boujie Water Shader" (MIT, Chrisknyfe / Zach Bernal, see LICENSE.md and NOTICE.txt), rewritten for the port:
//  * waves: our own harmonics (SeaWaves.cs, the ones the ships ride on) as Gerstner waves, no wave parameters of the original;
//  * kept from the original: foam texture on wave crests (foam_alpha), shore foam from the depth texture, depth fog (Beer's law) between a shallow
//    and a deep colour, refraction of the screen texture, Fresnel, albedo texture;
//  * kept from the port: the script's colours / fog / sky box reflection / sun road / bump map (bump.zap) of the original game.
// Compatibility renderer (OpenGL 3.3): hint_screen_texture and hint_depth_texture are used, there is no compute / SDFGI / SSR.
shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled, depth_draw_always;

uniform vec3 water_color : source_color;
uniform vec3 sky_color : source_color;
uniform vec3 fog_color : source_color;
uniform vec3 pena_color : source_color;
uniform vec3 sun_color : source_color;
uniform vec3 road_color : source_color;
uniform vec3 sun_dir;
uniform float road_power;
uniform float fog_density;
uniform float refl_k;
uniform float fresnel_k;
uniform float t;
uniform float disp;                  // 0 on the far plane
uniform float chop;
uniform float foam_gain;
uniform float bump_scale;
uniform float bump_tile;
uniform float bump_ang;
uniform float bump_speed;
uniform float bump_frame;
uniform float amp_total;
uniform float wave_k[6];
uniform float wave_w[6];
uniform float wave_a[6];
uniform vec2 wave_dir[6];
uniform sampler2DArray bump : filter_linear_mipmap, repeat_enable;
uniform sampler2D sky_tex : filter_linear, repeat_disable;
uniform sampler2D sky_prev : filter_linear, repeat_disable;   // the reflection of the previous sky while the sky box fades to the new one
uniform float sky_mix = 1.0;
uniform sampler2D foam_tex : source_color, filter_linear_mipmap, repeat_enable;     // the boujie foam (alpha = foam cover)
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;   // the boujie ocean albedo (grey ripples)
uniform bool has_sky;
uniform bool has_bump;
uniform bool use_screen = true;      // refraction + depth fog + shore foam (needs the screen / depth texture)
uniform float refraction = 0.05;
uniform float beers_law = 0.55;
uniform float depth_offset = -0.3;
uniform float shore_start = 0.2;
uniform float shore_end = 2.2;
uniform float shore_gain = 1.0;
uniform float debug_depth = 0.0;
uniform vec3 far_hole = vec3(0.0, 0.0, -1.0);   // far plane only: x, z of the near mesh centre and its half size - the far sheet is cut out under the near mesh (no second sheet showing through the wave troughs)
uniform float detail = 1.0;          // ripple strength (bump map + chop) for a close view
uniform bool use_ssr = true;         // reflection of the screen (hills, piers, ships) over the sky box; SEADOGS_NOSSR=1 turns it off
uniform float ssr_strength = 1.0;

uniform vec3 shallow_color = vec3(0.12, 0.42, 0.45);
global uniform float night_dark;     // NightGrade: the night light multiplier (1 by day)
global uniform float lin;             // 1 under Forward+ (linear lighting): the plain (non source_color) colours and the sky texture are sRGB values and are linearised
vec3 to_lin(vec3 c) { return mix(c, pow(max(c, vec3(0.0)), vec3(2.2)), lin); }
uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
varying vec3 wpos;
varying float hh;

// ---- natural look (docs/CHANGES_FROM_ORIGINAL.md 10.13): the sum of a few pure sines is a regular lattice ("chessboard"), so
// the position is domain-warped by a slow large-scale field and every wave gets its own slowly varying amplitude. These three functions are
// the twin of SeaWaves.Warp / Mask / Height (SeaWaves.cs, the ships ride that one): keep them in sync.
vec2 sea_warp(vec2 p) {
    return p + 14.0 * vec2(sin(0.0113 * p.x + 0.0071 * p.y + 1.3) + 0.55 * sin(0.0231 * p.y - 0.0173 * p.x + 4.0),
                           sin(0.0097 * p.y - 0.0061 * p.x + 2.1) + 0.55 * sin(0.0197 * p.x + 0.0149 * p.y + 0.5))
             + 4.5 * vec2(sin(0.047 * p.x - 0.031 * p.y + 0.7) + 0.6 * sin(0.067 * p.y + 0.039 * p.x + 3.3),
                          sin(0.041 * p.y + 0.053 * p.x + 5.1) + 0.6 * sin(0.071 * p.x - 0.049 * p.y + 1.9));
}
// Jacobian of sea_warp: (dqx/dx, dqx/dz, dqz/dx, dqz/dz)
vec4 sea_warp_j(vec2 p) {
    float c1 = cos(0.0113 * p.x + 0.0071 * p.y + 1.3), c2 = cos(0.0231 * p.y - 0.0173 * p.x + 4.0);
    float c3 = cos(0.0097 * p.y - 0.0061 * p.x + 2.1), c4 = cos(0.0197 * p.x + 0.0149 * p.y + 0.5);
    float c5 = cos(0.047 * p.x - 0.031 * p.y + 0.7), c6 = cos(0.067 * p.y + 0.039 * p.x + 3.3);
    float c7 = cos(0.041 * p.y + 0.053 * p.x + 5.1), c8 = cos(0.071 * p.x - 0.049 * p.y + 1.9);
    return vec4(1.0 + 14.0 * (0.0113 * c1 - 0.55 * 0.0173 * c2) + 4.5 * (0.047 * c5 + 0.6 * 0.039 * c6),
                14.0 * (0.0071 * c1 + 0.55 * 0.0231 * c2) + 4.5 * (-0.031 * c5 + 0.6 * 0.067 * c6),
                14.0 * (-0.0061 * c3 + 0.55 * 0.0197 * c4) + 4.5 * (0.053 * c7 + 0.6 * 0.071 * c8),
                1.0 + 14.0 * (0.0097 * c3 + 0.55 * 0.0149 * c4) + 4.5 * (0.041 * c7 - 0.6 * 0.049 * c8));
}
// per wave: x = amplitude factor (0.6..1), y = phase offset in rad (+-1.8), zw = gradient of the phase offset
vec4 sea_mp(int i, vec2 p) {
    float fi = float(i); vec2 gr = vec2(0.0061 * (1.0 + 0.37 * fi), -0.0053 * (1.0 + 0.23 * fi));
    float a = dot(gr, p) + 1.9 * fi;
    return vec4(0.8 + 0.2 * sin(a), 1.8 * sin(a + 1.0), gr * (1.8 * cos(a + 1.0)));
}

float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float vnoise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x), mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
    vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    float h = 0.0; vec2 d = vec2(0.0);
    vec2 q = sea_warp(w.xz);
    for (int i = 0; i < 6; i++) {
        if (wave_k[i] > 0.4) continue;                  // short chop: per pixel only, the mesh cannot carry it
        vec4 mp = sea_mp(i, w.xz);
        float ph = wave_k[i] * dot(wave_dir[i], q) - wave_w[i] + mp.y;
        float am = wave_a[i] * mp.x;
        h += am * sin(ph);
        d += wave_dir[i] * am * cos(ph);
    }
    float fade = 1.0 - smoothstep(330.0, 480.0, length(w.xz - CAMERA_POSITION_WORLD.xz));
    h *= disp * fade; d *= disp * fade * chop;
    VERTEX.y += h;
    VERTEX.xz -= d;
    hh = h;
    wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec2 rot(vec2 p, float a) { float c = cos(a), s = sin(a); return vec2(c * p.x - s * p.y, s * p.x + c * p.y); }
vec2 bump_xy(vec2 p, float fr) {
    int f0 = int(floor(fr)) % 31; int f1 = (f0 + 1) % 31; float k = fract(fr);
    vec2 a = texture(bump, vec3(p, float(f0))).rg;
    vec2 b = texture(bump, vec3(p, float(f1))).rg;
    return (mix(a, b, k) - vec2(0.5)) * 2.0;
}
// distance along the view ray between the water surface and the opaque thing behind it (the original depth_from_water_to_object)
float scene_depth_diff(vec2 uv, mat4 inv_proj, vec3 view_pos) {
    float raw = textureLod(depth_texture, uv, 0.0).r;
    vec3 ndc = vec3(uv * 2.0 - 1.0, lin > 0.5 ? raw : raw * 2.0 - 1.0);      // OpenGL: depth in 0..1 -> clip -1..1; Vulkan (Forward+): the depth is already the clip z
    vec4 v = inv_proj * vec4(ndc, 1.0);
    v.xyz /= v.w;
    return -v.z - (-view_pos.z);
}

// foam alpha without the visible repetition of the 256 px tile: two reads at random offsets chosen per ~4-tile cell by a smooth noise, blended where the cell changes
float foam_a(vec2 uv) {
    float l = vnoise(uv * 0.28 + 4.7) * 6.0;
    float fa = fract(l);
    float ia = floor(l + 0.5), ib = floor(l);
    float w = smoothstep(0.15, 0.85, min(fa, 1.0 - fa) * 2.0);
    float a0 = texture(foam_tex, uv + sin(vec2(3.0, 7.0) * (ia + 1.0))).a;
    float a1 = texture(foam_tex, uv + sin(vec2(3.0, 7.0) * (ib + 1.0))).a;
    return mix(a0, a1, w);
}
// foam cover (0..1) at a world position: two foam-texture layers of different scale, direction and stretch (the second one in long streaks), blended by a large-scale
// noise, the coordinates pushed by a mid-scale noise and the cut level moving with it - blobs of all sizes and shapes, no single repeating tile.
float foam_pat(vec2 p, float dist) {
    float nL = vnoise(rot(p, 0.6) * 0.012 + 3.1);
    float nM = vnoise(rot(p, -0.4) * 0.045 + 7.7);
    float nF = vnoise(rot(p, 2.2) * 0.021 + 5.3);
    vec2 w = (vec2(nM, vnoise(rot(p, 1.1) * 0.05 + 1.3)) - 0.5) * 7.0;
    vec2 pa = rot(p + w, 0.35) * 0.11 + vec2(t * 0.012, -t * 0.008);                       // middle blobs (~1 m)
    vec2 pb = rot(p - w, -0.8) * vec2(0.032, 0.07) + vec2(-t * 0.007, t * 0.01);           // big streaky patches (3..6 m)
    vec2 pc = rot(p + w.yx, 1.3) * 0.23 + vec2(t * 0.02, t * 0.013);                       // fine lace (0.5 m)
    float a = foam_a(pa) * 0.6 + texture(foam_tex, pa * 2.37 + 0.4).a * 0.4;
    float b = foam_a(pb) * 0.6 + texture(foam_tex, pb * 2.91 + 0.7).a * 0.4;
    float c = texture(foam_tex, pc).a * 0.6 + texture(foam_tex, pc * 2.13 + 0.2).a * 0.4;
    float f = mix(mix(a, c, smoothstep(0.35, 0.7, nF) * (1.0 - smoothstep(30.0, 100.0, dist))), b, max(smoothstep(0.3, 0.65, nL), smoothstep(70.0, 220.0, dist)));      // far away the big patches win: small blobs would all look alike in perspective
    return smoothstep(0.54 + 0.16 * nM, 1.0, f);
}

void fragment() {
    if (far_hole.z > 0.0 && abs(wpos.x - far_hole.x) < far_hole.z && abs(wpos.z - far_hole.y) < far_hole.z) discard;
    vec3 toCam = CAMERA_POSITION_WORLD - wpos;
    float dist = length(toCam);
    vec3 V = toCam / dist;
    vec2 s = vec2(0.0);
    float crestH = 0.0;
    vec2 q = sea_warp(wpos.xz);
    vec4 J = sea_warp_j(wpos.xz);
    vec2 g = vec2(0.0), pg = vec2(0.0);
    for (int i = 0; i < 6; i++) {
        vec4 mp = sea_mp(i, wpos.xz);
        float ph = wave_k[i] * dot(wave_dir[i], q) - wave_w[i] + mp.y;
        float am = wave_a[i] * mp.x;
        float cs = am * cos(ph);
        g += cs * wave_k[i] * wave_dir[i];
        pg += cs * mp.zw;
        crestH += am * sin(ph);
    }
    s = vec2(J.x * g.x + J.z * g.y, J.y * g.x + J.w * g.y) + pg;       // gradient with respect to the world position (chain rule through the warp)
    vec2 b = vec2(0.0);
    float b_ripple = 0.0;                 // strength of the two original ripple layers (the foam cap uses it)
    float near = 1.0 - smoothstep(60.0, 420.0, dist);
    if (has_bump) {
        // the ripple maps are read on the warped position, one of them turned away from the world axes, plus a third big soft layer: no 20 m tile shows
        vec2 p1 = rot(q, -0.31) * bump_tile + vec2(t * bump_speed, t * bump_speed * 0.6);
        vec2 p2 = rot(q, bump_ang + 0.9) * bump_tile * 1.73 - vec2(t * bump_speed * 0.7, 0.0) + vec2(0.37, 0.11);
        vec2 p3 = rot(q, 2.1) * bump_tile * 0.43 + vec2(-t * bump_speed * 0.3, t * bump_speed * 0.5) + vec2(0.71, 0.29);
        int f3 = int(floor(bump_frame * 0.35)) % 31;
        b = bump_xy(p1, bump_frame) + bump_xy(p2, bump_frame + 11.0) * 0.8;
        b_ripple = length(b) * 0.17 * bump_scale * mix(0.35, 1.0, near) * detail;
        b += (texture(bump, vec3(p3, float(f3))).rg - vec2(0.5)) * 0.7;
        b *= 0.17 * bump_scale * mix(0.35, 1.0, near) * detail;
    }
    vec3 n = normalize(vec3(-s.x - b.x, 1.0, -s.y - b.y));
    float ndv = clamp(dot(V, n), 0.0, 1.0);
    float f = pow(1.0 - ndv, 5.0 / (0.35 + fresnel_k * 0.65 + 0.001) * 0.7);
    f = clamp(0.03 + 0.97 * f, 0.0, 1.0);

    // sky box reflection (as the classic shader)
    vec3 R = reflect(-V, n);
    R.y = abs(R.y);
    vec3 refl = sky_color;
    if (has_sky) {
        const float RR = 1500.0, TOP = 1300.0, BOT = -150.0;
        float m = max(max(abs(R.x), abs(R.z)), 0.0001);
        float tt = RR / m;
        float y = clamp(R.y * tt, 0.0, TOP);
        float lv = (TOP - y) / (TOP - BOT);
        float wall; float u;
        if (abs(R.z) >= abs(R.x)) {
            if (R.z > 0.0) { wall = 0.0; u = (R.x * tt + RR) / (2.0 * RR); }
            else { wall = 2.0; u = (RR - R.x * tt) / (2.0 * RR); }
        } else {
            if (R.x > 0.0) { wall = 1.0; u = (RR - R.z * tt) / (2.0 * RR); }
            else { wall = 3.0; u = (R.z * tt + RR) / (2.0 * RR); }
        }
        float v = (wall + clamp(lv, 0.01, 0.99)) * 0.25;
        vec2 suv = vec2(clamp(u, 0.002, 0.998), v);
        refl = to_lin(mix(textureLod(sky_prev, suv, 1.5).rgb, textureLod(sky_tex, suv, 1.5).rgb, sky_mix)) * sky_color;
    }
    // reflection of what stands on the screen (hills, piers, ships, the hero): the original engine rendered the island and the ships into the sea reflection,
    // a bay under hills showed the dark slopes, not the sunset sky. A short screen-space march along R; where it meets the depth buffer the screen colour is taken.
    float ssr_k = 0.0;
    vec3 ssr_col = vec3(0.0);
    if (use_ssr && use_screen && dist < 600.0) {
        vec3 Rr = normalize(vec3(R.x, max(R.y, 0.02), R.z));
        float d = 0.6 + dist * 0.004;
        vec2 last_uv = vec2(-1.0);
        float last_behind = 0.0;
        for (int i = 0; i < 28; i++) {
            vec3 pw = wpos + Rr * d;
            vec4 vp = VIEW_MATRIX * vec4(pw, 1.0);
            vec4 cp = PROJECTION_MATRIX * vp;
            if (cp.w <= 0.0) break;
            vec2 uv = cp.xy / cp.w * 0.5 + 0.5;
            if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) {
                // the ray left the screen: if the ground went on up to the screen edge there (a hill around the bay) and the ray was already low behind
                // that ground's line, it would have met the hill off-screen - take the edge colour, a little weaker
                if (uv.y < 0.0 && last_uv.x >= 0.0 && last_behind > 0.5) {      // only through the top edge (SCREEN_UV y = 0 is the top): a side exit would smear one column over the sea
                    ssr_k = 0.75 * smoothstep(0.0, 0.1, min(last_uv.x, 1.0 - last_uv.x)) * (1.0 - smoothstep(350.0, 600.0, dist));
                    ssr_col = textureLod(screen_texture, last_uv, 2.0).rgb / max(night_dark, 0.15);
                }
                break;
            }
            float raw = textureLod(depth_texture, uv, 0.0).r;
            vec4 sv = INV_PROJECTION_MATRIX * vec4(uv * 2.0 - 1.0, lin > 0.5 ? raw : raw * 2.0 - 1.0, 1.0);
            float sz = -sv.z / sv.w, rz = -vp.z;
            float step_len = d * 0.18;
            if (raw < 0.9999 && rz > sz && rz - sz < max(step_len * 2.5 + 0.5, sz * 0.25)) {
                vec2 e = min(uv, 1.0 - uv);
                ssr_k = smoothstep(0.0, 0.08, min(e.x, e.y)) * (1.0 - smoothstep(350.0, 600.0, dist));
                ssr_col = textureLod(screen_texture, uv, 1.5).rgb / max(night_dark, 0.15);       // the screen is already night-darkened; col *= night_dark below
                ssr_k = max(ssr_k, 0.75 * (1.0 - smoothstep(350.0, 600.0, dist)));
                break;
            }
            last_uv = uv;
            last_behind = raw < 0.9999 ? 1.0 : 0.0;      // geometry (not sky) under the ray's screen point
            d += step_len;
        }
        refl = mix(refl, ssr_col, ssr_k * ssr_strength);
    }

    // body: deep water colour lit by the sun, with the grey ocean albedo texture as fine ripple shading
    float lit = clamp(0.5 + 0.5 * dot(n, normalize(sun_dir)), 0.0, 1.0);
    float alb = texture(albedo_tex, rot(q, 0.4) * 0.07 + vec2(t * 0.01, t * 0.007)).r * 0.6 + texture(albedo_tex, rot(q, -0.9) * 0.19 - vec2(t * 0.012, 0.0)).r * 0.4;
    vec3 deep = water_color * (1.1 + 1.3 * lit) + vec3(0.004, 0.01, 0.012);
    float chn = clamp(0.5 + 0.5 * crestH / max(amp_total, 0.15), 0.0, 1.0);
    deep *= mix(0.78, 1.28, chn);
    deep += to_lin(shallow_color) * 0.10 * smoothstep(0.55, 1.0, chn) * (0.4 + 0.6 * lit);     // light through the thin crests
    deep *= mix(1.0, 0.7 + 0.3 * alb, near);
    // slow large-scale colour drift across the surface (patches of ~60..170 m: a little greener / bluer, lighter / darker)
    float cv = vnoise(rot(wpos.xz, 0.9) * 0.006 + 11.0) * 0.6 + vnoise(rot(wpos.xz, -0.3) * 0.017 + 2.0) * 0.4;
    deep *= mix(vec3(0.93, 0.96, 0.94), vec3(1.07, 1.04, 1.07), cv);
    vec3 body = deep;
    float zd = 1000.0;
    float shore = 0.0;
    float scr_ok = use_screen && dist < 900.0 ? 1.0 : 0.0;
    if (scr_ok > 0.5) {
        // refraction: the screen behind the water is shifted by the wave slope; the depth fog (Beer's law) blends it from the shallow to the deep colour
        vec2 off = (s + b) * refraction * clamp(60.0 / dist, 0.0, 1.0);
        vec2 uv = clamp(SCREEN_UV - off, vec2(0.002), vec2(0.998));
        zd = scene_depth_diff(uv, INV_PROJECTION_MATRIX, VERTEX);
        if (zd < 0.0) { uv = SCREEN_UV; zd = scene_depth_diff(uv, INV_PROJECTION_MATRIX, VERTEX); }   // something stands in front of the refracted point: do not smear it
        float zraw = zd;
        zd = max(zd, 0.0);
        float blend = clamp(1.0 - exp((zd + depth_offset) * -beers_law), 0.0, 1.0);
        float bp = pow(blend, 2.0);
        // far away the depth buffer is imprecise: fade the feature out
        bp = clamp(bp + smoothstep(150.0, 440.0, dist), 0.0, 1.0);
        vec3 seen = textureLod(screen_texture, uv, bp * 2.5).rgb;
        seen = mix(seen, to_lin(shallow_color) * (0.4 + 0.8 * lit) * (0.5 + 0.5 * length(sky_color)), 0.45);
        body = mix(seen, deep, bp);
        // shore foam from the depth: where the sea is shallow (island coast, hull waterline) the foam texture shows
        // the foam follows the VERTICAL depth of what is behind the surface (world height of the depth-buffer point), not the view-ray distance: that one grows without
        // limit at a grazing angle, so a shallow beach seen from the shore or a pile seen from the pier got no foam
        float rawd = textureLod(depth_texture, SCREEN_UV, 0.0).r;
        vec4 sv = INV_PROJECTION_MATRIX * vec4(vec3(SCREEN_UV * 2.0 - 1.0, lin > 0.5 ? rawd : rawd * 2.0 - 1.0), 1.0);
        sv.xyz /= sv.w;
        float vdepth = wpos.y - (INV_VIEW_MATRIX * vec4(sv.xyz, 1.0)).y;
        float vend = shore_end * 0.8;
        if (rawd < 0.9999 && vdepth > -0.12 && vdepth < vend * 1.25) {
            float ft = foam_pat(wpos.xz, dist);
            float ripple = 0.55 + 0.45 * sin(vdepth * 14.0 - t * 1.8 + ft * 3.0);       // lines of wash running along the shore
            float edge = 1.0 - smoothstep(shore_start * 0.35, vend, max(vdepth, 0.0) + (ft - 0.5) * 0.35);
            shore = edge * (0.55 + 0.45 * ft) * ripple * shore_gain * (1.0 - smoothstep(200.0, 440.0, dist));
            shore = max(shore, (1.0 - smoothstep(0.0, 0.18, abs(vdepth))) * (0.6 + 0.4 * ft) * shore_gain);       // a thin solid line where the water touches the ground / a pile
        }
    }
    vec3 col = mix(body, refl, clamp(f * refl_k * 1.25, 0.0, 0.95));

    vec3 L = normalize(sun_dir);
    vec3 H = normalize(L + V);
    float nh = clamp(dot(n, H), 0.0, 1.0);
    float glint = pow(nh, 220.0) * 1.6 * mix(0.3, 1.0, near);
    float broad = pow(nh, 18.0) * 0.18;
    col += (glint + broad) * road_color * (road_power > 1.0 ? 0.6 : 1.0);

    // crest foam: the foam texture's alpha cut by the wave height (the original foam_alpha), grows with the swell
    float foam = 0.0;
    if (foam_gain > 0.001) {
        float ch = crestH / max(amp_total, 0.1);
        float cap = smoothstep(0.38 - 0.2 * foam_gain, 0.95, ch + b_ripple / detail * 0.5 + 0.1 * foam_gain);
        float ft = foam_pat(wpos.xz, dist) * mix(0.3, 1.0, smoothstep(0.25, 0.65, vnoise(rot(wpos.xz, 0.2) * 0.03 + 17.0)));     // some stretches of a crest carry little foam
        foam = clamp(cap * (0.06 + 1.0 * ft) * smoothstep(0.08, 0.35, foam_gain) * (0.35 + 0.65 * near), 0.0, 1.0);
    }
    float fa = clamp(max(foam, shore), 0.0, 1.0);
    col = mix(col, pena_color * (0.85 + 0.45 * lit), fa);

    col *= night_dark;
    float fg = 1.0 - exp(-dist * fog_density);
    col = mix(col, fog_color, clamp(fg, 0.0, 1.0));
    if (debug_depth > 0.5) col = vec3(shore, clamp(zd / 10.0, 0.0, 1.0), 0.0);
    ALBEDO = col;
}
