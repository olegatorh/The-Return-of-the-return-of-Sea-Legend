using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The engine's "Lights" class: point light types from RESOURCE\INI\lights.ini (colour, attenuation Att = 1/(att0 + d*att1 + d*d*att2), range,
/// flicker, corona sprite) and the lights the location script adds with MSG_LOCATION_ADD_LIGHT (locators of the groups listed in
/// loc.models.day/night.lights: candles, torches, town lamps (fonar) at night...).
/// Like the original, the dynamic lights shade the characters only (the static geometry has the light baked into its .col vertex colours):
/// every character picks the strongest lights near it (<see cref="Pick"/>) and lights itself in <see cref="CharShading"/>.
/// The coronas are additive billboards at the light positions.
/// </summary>
public static class LocationLights
{
    public sealed class LightType
    {
        public string Name = "";
        public Color Color;
        public float Att0 = 1, Att1, Att2, Range = 10, Flicker, FlickerSlow, Freq, FreqSlow, CoronaRange, CoronaSize;
        public string? Corona;
    }

    public sealed class PointLight
    {
        public LightType Type = null!;
        public Vector3 Pos;                 // Godot space
        public float Fast, SlowFrom, SlowTo, SlowT, FastT;
        public float Itens, ItensSlow, ItensDlt, I, CoronaVis;   // lights.cpp LightState: fast and slow flicker, their sum, corona visibility
        public float K = 1f;                // current flicker factor
        public float Gain = 1f;             // 0..1 switch level (evening lamps fade in and out, see LocationLamps)
        public Node? Owner;
        public string Origin = "script AddLight (locator group of the location script)";       // where the light comes from (audit: SEADOGS_POOLAUDIT)
        public MeshInstance3D? CoronaNode;
        public StandardMaterial3D? CoronaMat;
    }

    /// <summary>Forward+: the lights.ini corona sprites (star-bursts, a big saturated disc) are replaced by a small soft warm halo; SEADOGS_OLDCORONA=1 keeps the originals.</summary>
    public static readonly bool SoftCorona = ModelFactory.ForwardPlus && System.Environment.GetEnvironmentVariable("SEADOGS_OLDCORONA") == null;
    static ImageTexture? softGlow;
    public static Texture2D SoftGlow()
    {
        if (softGlow != null) return softGlow;
        const int N = 64;
        var img = Image.CreateEmpty(N, N, false, Image.Format.Rgba8);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float r = new Vector2(x + 0.5f - N / 2f, y + 0.5f - N / 2f).Length() / (N / 2f);
                float a = Math.Clamp(1f - r, 0f, 1f); a = a * a * a;                  // smooth, no rays, no hard edge
                img.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        return softGlow = ImageTexture.CreateFromImage(img);
    }

    static Dictionary<string, LightType>? types;
    public static readonly List<PointLight> Lights = new();
    static readonly Random rnd = new(7);

    // global light of the scene (weather sun + ambient) for the characters
    public static Color Ambient = new(0.9f, 0.9f, 0.9f);
    public static Color SunColor = new(0, 0, 0);
    public static Vector3 SunDir = Vector3.Up;
    public static int Version;          // bumped whenever Ambient/Sun change

    static float F(IniFile.Section s, string k, float def)
    {
        var v = s.Get(k);
        if (v == null) return def;
        int sc = v.IndexOf(';');
        if (sc >= 0) v = v.Substring(0, sc);
        return float.TryParse(v.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : def;
    }

    public static LightType? Type(string name)
    {
        if (types == null)
        {
            types = new(StringComparer.OrdinalIgnoreCase);
            string path = GameAssets.Resource("INI\\lights.ini");
            if (File.Exists(path))
                foreach (var s in IniFile.Load(path).Sections.Values)
                {
                    string? cor = s.Get("corona");
                    if (cor != null) { int sc = cor.IndexOf(';'); if (sc >= 0) cor = cor.Substring(0, sc); cor = cor.Trim(); }
                    types[s.Name] = new LightType
                    {
                        Name = s.Name,
                        Color = new Color(F(s, "r", 1), F(s, "g", 1), F(s, "b", 1)),
                        Att0 = F(s, "att0", 0), Att1 = F(s, "att1", 0), Att2 = F(s, "att2", 1), Range = F(s, "range", 10),       // lights.cpp defaults
                        Flicker = F(s, "flicker", 0), FlickerSlow = F(s, "flickerSlow", 0), Freq = F(s, "freq", 0), FreqSlow = F(s, "freqSlow", 0),
                        Corona = string.IsNullOrEmpty(cor) ? null : cor, CoronaRange = F(s, "coronaRange", 20), CoronaSize = F(s, "coronaSize", 1),
                    };
                    // Lights::Init: a flicker needs its frequency and is at most 1, and the other way round
                    var lt = types[s.Name];
                    if (lt.Flicker <= 0f) lt.Freq = 0f; if (lt.Flicker > 1f) lt.Flicker = 1f; if (lt.Freq <= 0f) lt.Flicker = 0f;
                    if (lt.FlickerSlow <= 0f) lt.FreqSlow = 0f; if (lt.FlickerSlow > 1f) lt.FlickerSlow = 1f; if (lt.FreqSlow <= 0f) lt.FlickerSlow = 0f;
                    if (lt.CoronaRange <= 0f || lt.CoronaSize <= 0f) lt.Corona = null;
                }
            GD.Print($"[lights] {types.Count} light types from lights.ini");
        }
        return types.TryGetValue(name, out var t) ? t : null;
    }

    /// <summary>MSG_LOCATION_ADD_LIGHT: a light of a lights.ini type at a D3D position; the corona (if the type has one) goes under <paramref name="parent"/>.</summary>
    public static bool Add(Node3D parent, string type, float x, float y, float z)
    {
        var t = Type(type);
        if (t == null) { GD.Print("[lights] unknown light type " + type); return false; }
        var l = new PointLight { Type = t, Pos = new Vector3(x, y, -z), Owner = parent, SlowFrom = (float)rnd.NextDouble(), SlowTo = (float)rnd.NextDouble(), SlowT = (float)rnd.NextDouble() };
        if (t.Corona != null && t.CoronaSize > 0 && (SoftCorona || (GameAssets.FindTexture(t.Corona, null) is { } rel0 && GameAssets.Texture(rel0) != null)))
        {
            Texture2D tex = SoftCorona ? SoftGlow() : GameAssets.Texture(GameAssets.FindTexture(t.Corona, null)!)!;
            l.CoronaMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                AlbedoTexture = tex,
                DisableFog = false,
                NoDepthTest = false,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                RenderPriority = 5,
            };
            l.CoronaNode = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = SoftCorona ? new Vector2(t.CoronaSize * 0.65f, t.CoronaSize * 0.65f) : new Vector2(t.CoronaSize * 2f, t.CoronaSize * 2f) },
                MaterialOverride = l.CoronaMat,
                Position = l.Pos,
                Name = "Corona_" + t.Name,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = SoftCorona ? 0f : (t.CoronaRange > 0 ? t.CoronaRange : 30f),         // the soft halo of a lamp is visible at any distance (no switching off by range)
                VisibilityRangeEndMargin = SoftCorona ? 0f : Math.Max(t.CoronaRange * 0.3f, 1f),
                VisibilityRangeFadeMode = SoftCorona ? GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled : GeometryInstance3D.VisibilityRangeFadeModeEnum.Self,
            };
            parent.AddChild(l.CoronaNode);
        }
        Lights.Add(l);
        if (System.Environment.GetEnvironmentVariable("SEADOGS_LIGHTLOG") != null) GD.Print($"[lights] {type} at ({x:0.0},{y:0.0},{z:0.0}) corona={l.CoronaNode != null} total={Lights.Count}");
        return true;
    }

    /// <summary>Forget the lights of a location that goes away.</summary>
    public static void RemoveOwned(Node owner) => Lights.RemoveAll(l => l.Owner == owner);

    /// <summary>Flicker: a fast random amplitude (no interpolation, freq Hz) plus a slow interpolated one (freqSlow Hz).</summary>
    public static int CoronaCount; public static float CoronaBase;         // test hook SEADOGS_POOLLOG: lit lamp halos and the sum of their (steady) strength

    public static void Tick(float dt, Vector3 cam)
    {
        int cn = 0; float cb = 0f;
        foreach (var l in Lights)
        {
            var t = l.Type;
            // Lights::Execute: the fast part jumps to a new value in [-flicker, flicker] every 1/freq s, the slow part moves linearly to a new value in
            // [-flickerSlow, flickerSlow] every 1/freqSlow s; the light colour is x (1 + their sum), at least 0 (it brightens as often as it dims)
            if (t.Flicker > 0f || t.FlickerSlow > 0f)
            {
                if (t.Freq > 0f)
                {
                    l.FastT += dt;
                    if (l.FastT > 1f / t.Freq) { l.FastT -= 1f / t.Freq; l.Itens = (1f - 2f * (float)rnd.NextDouble()) * t.Flicker; }
                }
                l.SlowT += dt;
                float k = l.SlowT * t.FreqSlow;
                if (k < 0f) k = 0f;
                if (k >= 1f)
                {
                    k = 0f;
                    l.SlowT -= t.FreqSlow > 0f ? 1f / t.FreqSlow : l.SlowT;
                    l.ItensDlt = l.ItensSlow;
                    l.ItensSlow = (1f - 2f * (float)rnd.NextDouble()) * t.FlickerSlow;
                    l.ItensDlt = l.ItensSlow - l.ItensDlt;
                }
                l.I = l.ItensSlow - l.ItensDlt + k * l.ItensDlt + l.Itens;
                l.K = Math.Max(0f, 1f + l.I);
            }
            if (l.CoronaMat != null && l.CoronaNode != null)
            {
                // Lights::Realize: the corona appears / disappears at 8 per second (visible = nearer than coronaRange), its alpha rises from 0.2 to 1 over
                // the first 30 % of the range and falls off squared after 40 %; size and alpha x (1 + clamp(0.4 x flicker, +-0.1))
                float dist = l.Pos.DistanceTo(cam), r = Math.Max(0.01f, t.CoronaRange);
                l.CoronaVis = Math.Clamp(l.CoronaVis + (dist < r ? 8f : -8f) * dt, 0f, 1f);
                float d = Math.Min(1f, dist / r), a = 1f;
                if (d < 0.3f) a *= 0.2f + 0.8f * d / 0.3f;
                if (d > 0.4f) { a *= 1f - (d - 0.4f) / 0.6f; a *= a; }
                float dev = 1f + Math.Clamp(l.I * 0.4f, -0.1f, 0.1f);
                a = Math.Clamp(a * l.CoronaVis * dev * l.Gain, 0f, 1f);
                if (SoftCorona)
                {
                    // a small warm halo with a bright yellow-orange core, not the star-burst; visible at ANY distance: no range cutoff, no distance fade (the old corona fell to 0 at coronaRange
                    // and was switched off beyond it: lamps "appeared" when the hero came closer). Far away the sprite grows a little so that it stays a visible point.
                    float aa = Math.Clamp(dev * l.Gain, 0f, 1f);
                    l.CoronaMat.AlbedoColor = new Color(1f, 0.68f, 0.3f, aa * 0.55f);          // 0.8 and 1.1 x coronaSize (2026-12-07): halos filled the cabins
                    float far = Math.Max(1f, dist * 0.012f / Math.Max(t.CoronaSize * 0.65f, 0.2f));
                    l.CoronaNode.Scale = new Vector3(dev * far, dev * far, dev * far);
                    if (l.Gain > 0.01f) { cn++; cb += l.Gain; }
                    continue;
                }
                l.CoronaMat.AlbedoColor = new Color(1f, 1f, 1f, a);
                l.CoronaNode.Scale = new Vector3(dev, dev, dev);
            }
        }
        CoronaCount = cn; CoronaBase = cb;
    }

    /// <summary>The strongest lights at a point (up to <paramref name="max"/>), strongest first.</summary>
    public static int Pick(Vector3 p, PointLight[] dst, float[] tmp)
    {
        int n = 0;
        foreach (var l in Lights)
        {
            var t = l.Type;
            if (l.Gain < 0.02f) continue;
            float d = l.Pos.DistanceTo(p);
            if (d > t.Range + 0.5f) continue;
            float lum = (t.Color.R + t.Color.G + t.Color.B) / Math.Max(t.Att0 + d * t.Att1 + d * d * t.Att2, 0.01f);
            if (lum < 0.01f) continue;
            // insert sorted
            int i = n < dst.Length ? n++ : dst.Length;
            if (i == dst.Length) { if (lum <= tmp[dst.Length - 1]) continue; i = dst.Length - 1; }
            while (i > 0 && tmp[i - 1] < lum) { dst[i] = dst[i - 1]; tmp[i] = tmp[i - 1]; i--; }
            dst[i] = l; tmp[i] = lum;
        }
        return n;
    }

    static Color Rgb(string? v, Color def)
    {
        if (!long.TryParse(v, out long c)) return def;
        return new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);
    }

    static float Fl(string? v, float def)
        => float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : def;

    /// <summary>
    /// The scene light for the characters, from the "Weather" entity (Sun.Color, Sun.Ambient, Sun.HeightAngle/AzimuthAngle) like the original's
    /// D3D sun; without a weather (interiors: loc.environment.weather is not "true") a neutral indoor ambient.
    /// </summary>
    public static void SyncWeather(Interp it, bool indoor)
    {
        Color amb, sun; Vector3 dir;
        Entity? w = null;
        if (!indoor)
            foreach (var e in it.Entities)
                if (!e.Deleted && e.Class.Equals("Weather", StringComparison.OrdinalIgnoreCase)) { w = e; break; }
        if (w != null)
        {
            var r = w.Root;
            amb = Rgb(r.Find("Sun.Ambient", false)?.Value, new Color(0.4f, 0.4f, 0.4f));
            sun = Rgb(r.Find("Sun.Color", false)?.Value, new Color(0.6f, 0.6f, 0.6f));
            float h = Fl(r.Find("Sun.HeightAngle", false)?.Value, 0.8f), az = Fl(r.Find("Sun.AzimuthAngle", false)?.Value, 0f);
            dir = new Vector3(MathF.Cos(az) * MathF.Cos(h), MathF.Sin(h), -MathF.Sin(az) * MathF.Cos(h)).Normalized();
        }
        // interiors: a warm, dimmer ambient (the rooms are lit by candles and the hearth; a neutral grey 0.42 made white shirts and faces pale grey next to
        // orange walls) - the lamps (point lights, x IndoorCharK) carry the light
        else if (indoor) { amb = IndoorAmb; sun = IndoorSun; dir = new Vector3(0.3f, 0.9f, 0.3f).Normalized(); }
        else { amb = new Color(0.9f, 0.9f, 0.9f); sun = new Color(0, 0, 0); dir = Vector3.Up; }
        if (w == null && indoor != Indoor) Version++;
        Indoor = w == null && indoor;
        if (amb != Ambient || sun != SunColor || dir != SunDir) { Ambient = amb; SunColor = sun; SunDir = dir; Version++; }
    }

    static readonly bool OldIndoor = System.Environment.GetEnvironmentVariable("SEADOGS_OLDINDOOR") == "1";
    static Color IndoorAmb => OldIndoor ? new Color(0.42f, 0.4f, 0.38f) : new Color(0.3f, 0.22f, 0.15f);
    static Color IndoorSun => OldIndoor ? new Color(0.18f, 0.17f, 0.15f) : new Color(0.1f, 0.08f, 0.06f);
    /// <summary>Strength of the lamps on the characters in interiors (the light pools no longer light the characters there: they are lit smoothly here).</summary>
    public static float IndoorCharK => OldIndoor ? 1f : 1.5f;
    public static float IndoorWrap => OldIndoor ? 0.35f : 0.15f;
    /// <summary>The current scene is an interior without a weather (set by <see cref="SyncWeather"/>).</summary>
    public static bool Indoor;
}

/// <summary>
/// Character material: texture x (ambient + sun * N.L + sum of the nearest point lights with the original attenuation) - an unshaded shader that does
/// the original's per-character lighting itself (the gl_compatibility renderer's own lights would be limited and attenuate differently).
/// </summary>
public static class CharShading
{
    public const int MaxLights = 4;
    public static float Gain = 1.35f;       // the original's characters are brighter than a plain ambient + sun sum (modulate)

    /// <summary>Stencil value the character materials write: the sea_lights lantern pools skip these pixels (IndoorLights.SetShadows). SEADOGS_POOLCHARS=1: old look.</summary>
    public const int Stencil = 64;
    public static readonly bool PoolsOnChars = System.Environment.GetEnvironmentVariable("SEADOGS_POOLCHARS") == "1";

    static Shader? shader;
    static readonly string CodeUnshaded = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
stencil_mode write, compare_always, " + Stencil + @";
uniform sampler2D tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool has_tex = true;
uniform float scissor = -1.0;
uniform vec3 tint = vec3(1.0);
uniform vec3 ambient = vec3(0.9);
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_color = vec3(0.0);
uniform int nl = 0;
uniform float wrap_min = 0.35;     // light on the side turned away from a lamp (interiors 0.15: the side away from the hearth falls into shade)
uniform vec4 lpos[4];
uniform vec4 lcol[4];
uniform vec4 latt[4];
varying vec3 wpos;
varying vec3 wn;
uniform float bump = 0.01;
uniform float sharp = 0.6;
" + ModelDetail.Glsl + @"
void vertex() {
    wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    wn = mat3(MODEL_MATRIX) * NORMAL;
}
void fragment() {
    vec4 t = has_tex ? sharp_tex(tex, UV, sharp) : vec4(1.0);
    if (scissor >= 0.0 && t.a < scissor) discard;
    vec3 n = normalize(wn);
    n = bump_normal(n, wpos, dot(t.rgb, vec3(0.299, 0.587, 0.114)), bump);       // folds, seams and buttons catch the light (ModelDetail)
    vec3 lit = ambient * (0.9 + 0.2 * n.y) + sun_color * max(dot(n, sun_dir), 0.0);   // undersides (chin, sleeves, hem) a little darker: volume
    vec3 pl = vec3(0.0);
    for (int i = 0; i < 4; i++) {
        if (i >= nl) break;
        vec3 d = lpos[i].xyz - wpos;
        float dist = max(length(d), 0.05);
        if (dist < lpos[i].w) {
            float att = 1.0 / max(latt[i].x + dist * latt[i].y + dist * dist * latt[i].z, 0.05);
            // wrapped, smooth N.L (no hard terminator on the low-poly models) and a fade to the range instead of a cut
            float wrap = smoothstep(-0.6, 1.0, dot(n, d / dist));
            float edge = 1.0 - smoothstep(0.7 * lpos[i].w, lpos[i].w, dist);
            pl += lcol[i].rgb * att * edge * (wrap_min + (1.0 - wrap_min) * wrap);
        }
    }
    // soft knee on the strongest channel, the hue kept: a lantern next to a character does not blow the facing triangles out (nor bleach the warm light grey)
    float pm = max(pl.r, max(pl.g, pl.b));
    vec3 plk = pm > 0.0001 ? pl * (1.5 * (1.0 - exp(-pm / 1.5)) / pm) : vec3(0.0);
    ALBEDO = t.rgb * tint * min(lit + plk, vec3(1.8));
}";

    // Forward+ with real sun shadows: the shader keeps its own lighting (ambient + weather sun + point lights) as the albedo and is shaded only to receive the sun's shadow:
    // the world's ambient light (energy 1 - 0.64 k, SunShadows) and the directional light give base * (amb + k N.L shadow) exactly like the shaded world materials
    static readonly string Code = !SunShadows.Enabled ? CodeUnshaded : CodeUnshaded
        .Replace("render_mode unshaded, cull_disabled;", "render_mode cull_disabled, diffuse_lambert, specular_disabled;")
        // shaded, the albedo is multiplied by the world's ambient light (dark at night on a boarding deck): the point lights go to the emission, so a lantern
        // lights a character as strongly as it lights the deck round it
        .Replace("ALBEDO = t.rgb * tint * min(lit + plk, vec3(1.8));", "vec3 lb = min(lit, vec3(1.8)); ALBEDO = t.rgb * tint * lb; EMISSION = t.rgb * tint * plk;");

    public static ShaderMaterial Make(StandardMaterial3D src)
    {
        shader ??= new Shader { Code = Code };
        var m = new ShaderMaterial { Shader = shader };
        if (src.AlbedoTexture != null) m.SetShaderParameter("tex", src.AlbedoTexture);
        else m.SetShaderParameter("has_tex", false);
        if (src.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor) m.SetShaderParameter("scissor", 0.5f);
        if (ModelDetail.Off) { m.SetShaderParameter("bump", 0f); m.SetShaderParameter("sharp", 0f); }
        return m;
    }

    /// <summary>Per-rig lighting state: updates the uniforms of the rig's materials.</summary>
    public sealed class State
    {
        readonly List<ShaderMaterial> mats = new();
        int version = -1;
        int lastN = -1;
        readonly LocationLights.PointLight[] pick = new LocationLights.PointLight[MaxLights];
        readonly float[] tmp = new float[MaxLights];
        readonly Vector4[] pos = new Vector4[MaxLights], col = new Vector4[MaxLights], att = new Vector4[MaxLights];
        public void Add(ShaderMaterial m) => mats.Add(m);
        static readonly bool log = System.Environment.GetEnvironmentVariable("SEADOGS_LIGHTLOG") != null;

        float gradeSeen = 1f;
        public void Update(Vector3 at)
        {
            if (version != LocationLights.Version || MathF.Abs(gradeSeen - NightGrade.Linear) > 0.01f)
            {
                version = LocationLights.Version; gradeSeen = NightGrade.Linear;
                float gk = Gain * NightGrade.Linear;                      // the night grading darkens the characters like the scene
                var a = LocationLights.Ambient * gk; var s = LocationLights.SunColor * gk;
                foreach (var m in mats)
                {
                    m.SetShaderParameter("ambient", new Vector3(a.R, a.G, a.B));
                    m.SetShaderParameter("sun_color", new Vector3(s.R, s.G, s.B));
                    m.SetShaderParameter("sun_dir", LocationLights.SunDir);
                    m.SetShaderParameter("wrap_min", LocationLights.Indoor ? LocationLights.IndoorWrap : 0.35f);
                }
            }
            int n = LocationLights.Lights.Count == 0 ? 0 : LocationLights.Pick(at + new Vector3(0, 1f, 0), pick, tmp);
            if (log && Engine.GetProcessFrames() % 300 == 0)
                GD.Print($"[lights] rig at {at} amb {LocationLights.Ambient} grade {NightGrade.Linear:0.00} dim {SeaNightDim.Boost:0.00} picks {n}: " + string.Join(", ", System.Linq.Enumerable.Range(0, n).Select(i => $"{pick[i].Type.Name} d={pick[i].Pos.DistanceTo(at):0.0} k={pick[i].K:0.00} g={pick[i].Gain:0.00} c={pick[i].Type.Color}")));
            if (n == 0 && lastN == 0) return;
            for (int i = 0; i < n; i++)
            {
                var l = pick[i]; var t = l.Type;
                pos[i] = new Vector4(l.Pos.X, l.Pos.Y, l.Pos.Z, t.Range);
                float ik = LocationLights.Indoor ? LocationLights.IndoorCharK : 1f;
                col[i] = new Vector4(t.Color.R * l.K * l.Gain * ik, t.Color.G * l.K * l.Gain * ik, t.Color.B * l.K * l.Gain * ik, 0);
                att[i] = new Vector4(t.Att0, t.Att1, t.Att2, 0);
            }
            foreach (var m in mats)
            {
                m.SetShaderParameter("nl", n);
                if (n > 0) { m.SetShaderParameter("lpos", pos); m.SetShaderParameter("lcol", col); m.SetShaderParameter("latt", att); }
            }
            lastN = n;
        }
    }
}
