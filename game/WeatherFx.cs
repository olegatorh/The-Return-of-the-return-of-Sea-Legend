using System;
using System.Collections.Generic;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Rain and lightning, driven by the script's weather: the "rain" entity (NumDrops, Color, DropLength, Height, Radius, Speed ...) and the "Lightning" entity
/// (texture atlas, bolts added by message 54000 from Lightning_DoIt). The rain is a static mesh of line segments animated entirely in the vertex shader and wrapped around the camera.
/// </summary>
public partial class WeatherFx : Node3D
{
    static readonly string RainShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_draw_never;
uniform vec3 cam;
uniform float t;
uniform float speed;
uniform float height;
uniform float radius;
uniform float len;
uniform vec2 wind;
uniform vec4 color;
uniform float blend;
uniform float keep;
uniform bool has_roof = false;
uniform sampler2D roof_tex : filter_nearest, repeat_disable;     // RainRoof: up to 4 surface heights per cell of the location
uniform vec4 roof_map;                                             // x0, z0, cell, -
uniform float roof_span = 12.0;
varying float fade;
void vertex() {
    vec3 b = COLOR.rgb;
    float y = fract(b.y - t * speed / height);
    vec2 slant = wind * 0.15;                                   // metres sideways per metre of fall
    vec2 xz = (b.xz - 0.5) * 2.0 * radius + slant * (1.0 - y) * height;
    // the drops hang in the world (not on the camera): the column wraps round the camera, so a moving ship really passes the rain
    vec2 w = xz + 2.0 * radius * floor((cam.xz - xz) / (2.0 * radius) + 0.5);
    vec3 world = vec3(w.x, cam.y + y * height - height * 0.35, w.y);
    if (UV.x > 0.5) world += vec3(-slant.x * len, len, -slant.y * len);      // the streak lies along the path of the drop
    fade = (1.0 - smoothstep(0.55, 1.0, length(w - cam.xz) / radius)) * blend * (1.0 - smoothstep(keep - 0.03, keep, COLOR.a));
    if (has_roof) {
        // under a roof, a deck, a ceiling (a surface above the drop within roof_span metres): no drop
        ivec2 sz = textureSize(roof_tex, 0);
        ivec2 c = ivec2(floor((vec2(w.x, w.y) - roof_map.xy) / roof_map.z));
        if (c.x >= 0 && c.y >= 0 && c.x < sz.x && c.y < sz.y) {
            vec4 hs = texelFetch(roof_tex, c, 0);
            float y0 = cam.y + y * height - height * 0.35;
            for (int k = 0; k < 4; k++) if (hs[k] > y0 + 0.1 && hs[k] < y0 + roof_span) fade = 0.0;
        }
    }
    VERTEX = (inverse(MODEL_MATRIX) * vec4(world, 1.0)).xyz;
}
void fragment() { if (fade <= 0.0) discard; ALBEDO = color.rgb; ALPHA = color.a * fade * (UV.x > 0.5 ? 0.45 : 1.0); }";

    // rings of the drops on the sea: world-fixed cells, each with its own expanding ring; the grid rides the same wave sum as the sea mesh
    static readonly string RingShader = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never;
uniform float t;
uniform float density;
uniform vec3 cam;
uniform vec3 col;
uniform bool has_roof = false;
uniform sampler2D roof_tex : filter_nearest, repeat_disable;     // RainRoof (see the rain shader): no rings under a pier, a deck, a floor
uniform vec4 roof_map;
uniform float roof_span = 12.0;
uniform float wave_k[6];
uniform float wave_w[6];
uniform float wave_a[6];
uniform vec2 wave_dir[6];
varying vec3 wp;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
" + SeaWaves.GlslWarp + @"
void vertex() {
    vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    VERTEX.y += sea_h(w.xz) + 0.05;
    wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
// one layer of rings: world-fixed cells of size cell (turned by ang), the ring of a cell has its own centre, speed, phase and the largest radius of 0.18..0.32 of the cell,
// so the rings of the two layers (cells 1.3, 1.85 and 2.9 m, turned against each other: a single layer reads as a grid) come in different sizes and never line up on a grid
float ring_layer(vec2 wxz, float cell, float ang, float seed, float dens) {
    float c0 = cos(ang), s0 = sin(ang);
    vec2 p = vec2(c0 * wxz.x - s0 * wxz.y, s0 * wxz.x + c0 * wxz.y) / cell;
    vec2 id = floor(p); vec2 f = fract(p);
    float h1 = hash(id + seed), h2 = hash(id + 13.7 + seed), h3 = hash(id + 5.1 + seed);
    if (h1 > dens) return 0.0;
    float ph = fract(t / (0.7 + h2 * 0.9) + h3);
    float rmax = 0.18 + 0.14 * hash(id + 9.3 + seed);
    vec2 c = vec2(rmax + (1.0 - 2.0 * rmax) * hash(id + 1.7 + seed), rmax + (1.0 - 2.0 * rmax) * hash(id + 3.9 + seed));
    float w = 0.05 + 0.04 * h2;
    float ring = smoothstep(w, 0.0, abs(length(f - c) - ph * rmax));
    return ring * (1.0 - ph) * (1.0 - ph);
}
void fragment() {
    float r = max(ring_layer(wp.xz, 1.3, 0.0, 0.0, density * 0.5), max(ring_layer(wp.xz, 1.85, 0.5, 31.0, density * 0.4), ring_layer(wp.xz, 2.9, 1.1, 67.0, density * 0.3) * 0.85));
    float a = r * 0.6 * (1.0 - smoothstep(16.0, 30.0, length(wp.xz - cam.xz)));
    if (a < 0.01) discard;
    if (has_roof) {
        ivec2 sz = textureSize(roof_tex, 0);
        ivec2 c = ivec2(floor((wp.xz - roof_map.xy) / roof_map.z));
        if (c.x >= 0 && c.y >= 0 && c.x < sz.x && c.y < sz.y) {
            vec4 hs = texelFetch(roof_tex, c, 0);
            for (int k = 0; k < 4; k++) if (hs[k] > wp.y + 0.15 && hs[k] < wp.y + roof_span) discard;
        }
    }
    ALBEDO = col; ALPHA = a;
}";

    static readonly string TornadoShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_draw_never;
uniform float t;
void vertex() {
    float h = UV.y;
    VERTEX.x += sin(t * 1.3 + h * 6.0) * 6.0 * h;
    VERTEX.z += cos(t * 1.1 + h * 5.0) * 6.0 * h;
}
void fragment() {
    float band = 0.5 + 0.5 * sin(UV.x * 6.2832 * 4.0 + UV.y * 22.0 - t * 5.0);
    float fade = smoothstep(0.0, 0.12, UV.y) * (1.0 - smoothstep(0.85, 1.0, UV.y) * 0.4);
    ALBEDO = mix(vec3(0.16, 0.17, 0.19), vec3(0.46, 0.47, 0.5), band);
    ALPHA = (0.28 + 0.4 * band) * fade;
}";

    MeshInstance3D? tornado;
    Vector2 tornadoPos, tornadoDir;
    float tornadoRadius = 400f;

    MeshInstance3D? rain;
    ShaderMaterial? rainMat;
    int rainDrops;
    float rainBlend, rainFadeTime = 2f, rainDensity = 0.4f, rainKeep = 1f;
    readonly Dictionary<string, float> rainSm = new();
    float SmR(string k, float v) { if (!rainSm.TryGetValue(k, out var c)) c = v; else c += (v - c) * (1f - MathF.Exp(-dtLast / Math.Max(0.05f, SeaWaves.Tau))); rainSm[k] = c; return c; }
    float dtLast;
    Vector2 rainWind;
    MeshInstance3D? rings;
    ShaderMaterial? ringMat;
    float time;
    readonly List<(Sprite3D sprite, float life, float total)> bolts = new();
    readonly ColorRect flash = new() { Color = new Color(0.85f, 0.9f, 1f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore };
    float flashAlpha;
    readonly List<(float delay, float amp)> flashQueue = new();
    string boltTexture = "";
    int subX = 4, subY = 1;

    public WeatherFx()
    {
        Name = "WeatherFx";
        var layer = new CanvasLayer { Layer = -1 };       // under the HUD, over the 3D scene: an additive flash lights terrain, ships and sky alike
        flash.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        flash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(flash);
        AddChild(layer);
    }

    /// <summary>The 3D effects and the screen layers (lightning flash, rain drops on the lens) off / on: CanvasLayers do not follow the node's Visible.</summary>
    public void SetShown(bool shown)
    {
        Visible = shown;
        foreach (var c in GetChildren()) if (c is CanvasLayer cl) cl.Visible = shown;
    }

    static float F(Attr? a, string k, float def) => a?.Find(k, false)?.Value is { Length: > 0 } v ? Conv.ParseFloatPrefix(v) : def;

    /// <summary>Set by Main every frame: the active location is an interior (no environment.weather: tavern, house, shop, church, dungeon, cabin) - no rain, drops, splashes or flashes there.</summary>
    public bool Indoor;
    /// <summary>The active location object (null at sea); a change resets all rain effects at once, so a reload never shows residual rain frames.</summary>
    public object? LocKey;
    bool underRoof; float roofLens = 1f;
    bool gradeSnap = true;
    object? lastLocKey; bool lastIndoor; string lastRainState = "";

    void ResetRainNow()
    {
        rainBlend = 0f; flashAlpha = 0f; flashQueue.Clear();
        foreach (var b in bolts) b.sprite.QueueFree();
        bolts.Clear();
        if (rain != null) { rain.QueueFree(); rain = null; rainMat = null; rainDrops = 0; }
    }

    public void Sync(Interp it, Camera3D? cam, float dt)
    {
        time += dt; dtLast = dt;
        if (!ReferenceEquals(LocKey, lastLocKey) || Indoor != lastIndoor) { lastLocKey = LocKey; lastIndoor = Indoor; gradeSnap = true; ResetTint(); ResetRainNow(); }      // a new location: its baked light fits the weather of ITS load, the tint reference is taken afresh (a stale day reference darkened a night location twice)
        CycleWeather(it);
        if (System.Environment.GetEnvironmentVariable("SEADOGS_NOSUNFX") == null) SyncSunGlow(it, cam, dt);
        Entity? rainEnt = null, lightEnt = null;
        foreach (var e in it.Entities)
        {
            if (e.Deleted) continue;
            if (e.Class.Equals("rain", StringComparison.OrdinalIgnoreCase)) rainEnt = e;
            else if (e.Class.Equals("Lightning", StringComparison.OrdinalIgnoreCase)) lightEnt = e;
        }
        // ---- rain (fades in / out over Rain.TimeBlend, drops fixed in the world, rings on the sea)
        int drops = rainEnt == null ? 0 : (int)F(rainEnt.Root, "NumDrops", 0);
        if (Indoor) drops = 0;
        bool wantRain = drops > 0 && cam != null;
        float fadeTime = rainEnt != null ? Math.Max(0.5f, F(rainEnt.Root, "TimeBlend", 2000f) / 1000f) : rainFadeTime;
        if (Transitioning) fadeTime = Math.Max(fadeTime, BlendSeconds * 0.6f);      // rain starts / stops during a weather transition: the drops fade over most of it
        rainFadeTime = fadeTime;
        rainBlend = Math.Clamp(rainBlend + (wantRain ? dt : -dt) / fadeTime, 0f, 1f);
        if (!wantRain && rainBlend <= 0f && rain != null) { rain.QueueFree(); rain = null; rainMat = null; rainDrops = 0; }
        if (wantRain)
        {
            var r = rainEnt!.Root;
            int n = Math.Clamp((int)SmR("n", drops), 200, 14000);
            if (rain == null || n > rainDrops || n < rainDrops / 3) { rain?.QueueFree(); int mesh = Math.Clamp(Math.Max(n, drops) * 3 / 2, 200, 14000); rain = BuildRain(mesh); AddChild(rain); rainDrops = mesh; }
            rainKeep = Math.Clamp(n / (float)rainDrops, 0.02f, 1f);
            var c0 = r.Find("Color", false)?.Value is { } cv && long.TryParse(cv, out long ci) ? new Color(((ci >> 16) & 255) / 128f, ((ci >> 8) & 255) / 128f, (ci & 255) / 128f, Math.Clamp(((ci >> 24) & 255) / 255f, 0.35f, 0.85f)) : new Color(0.7f, 0.75f, 0.85f, 0.5f);
            var c = new Color(SmR("cr", c0.R), SmR("cg", c0.G), SmR("cb", c0.B), SmR("ca", c0.A));
            float wa = 0f, ws = 0f;
            if (it.Globals.TryGetValue("Weather", out var w) && w.Val.Attr is { } wa2) { wa = F(wa2, "Wind.Angle", 0f); ws = F(wa2, "Wind.Speed", 0f); }
            rainWind = new Vector2(MathF.Sin(wa), -MathF.Cos(wa)) * Math.Clamp(ws / 12f, 0f, 1.5f);
            rainMat!.SetShaderParameter("speed", SmR("sp", F(r, "Speed", 18f)));
            rainMat.SetShaderParameter("height", Math.Max(5f, SmR("h", F(r, "Height", 30f))));
            rainMat.SetShaderParameter("radius", Math.Max(5f, SmR("rd", F(r, "Radius", 30f))));
            rainMat.SetShaderParameter("len", Math.Max(0.4f, SmR("ln", F(r, "DropLength", 2f))));
            rainMat.SetShaderParameter("wind", rainWind);
            rainMat.SetShaderParameter("color", new Vector4(c.R, c.G, c.B, c.A));
            rainDensity = Math.Clamp(n / 5000f, 0.15f, 1f);
        }
        if (rain != null && rainMat != null && cam != null)
        {
            rainMat.SetShaderParameter("cam", cam.GlobalPosition);
            rainMat.SetShaderParameter("t", time);
            rainMat.SetShaderParameter("blend", rainBlend);
            rainMat.SetShaderParameter("keep", rainKeep);
            bool roof = !Indoor && RainRoof.Sync((LocKey as LocationView)?.Receivers());
            rainMat.SetShaderParameter("has_roof", roof);
            if (roof) { rainMat.SetShaderParameter("roof_tex", RainRoof.Texture); rainMat.SetShaderParameter("roof_map", RainRoof.Map); rainMat.SetShaderParameter("roof_span", RainRoof.Span); }
            underRoof = roof && RainRoof.Covered(cam.GlobalPosition);
            rain.GlobalPosition = Vector3.Zero;
        }
        SyncRings(it, cam, rain != null && rainBlend > 0.01f);
        SplashSync(cam, dt, drops, rain != null && rainBlend > 0.05f);
        roofLens = Math.Clamp(roofLens + (underRoof ? -dt : dt) / 0.8f, 0f, 1f);      // the camera under a roof: the drops on the lens dry away
        LensSync(rain != null ? Math.Clamp(drops / 6000f, 0.12f, 0.6f) * rainBlend * 0.7f * roofLens : 0f);
        RainbowSync(rainEnt, cam);
        { float hr = LocationLamps.Hour(it); NightGrade.Update(hr, Indoor, dt, gradeSnap); LocationLamps.UpdateEased(hr, dt, gradeSnap); gradeSnap = false; }
        TintSync(dt);
        NightSync(it, cam);
        // ---- tornado (entity "Tornado": the script gives only the size; the engine moves it and reports the position with the event TornadoDamage)
        Entity? torEnt = null;
        foreach (var e in it.Entities) if (!e.Deleted && e.Class.Equals("Tornado", StringComparison.OrdinalIgnoreCase)) torEnt = e;
        if (torEnt == null || cam == null) { if (tornado != null) { tornado.QueueFree(); tornado = null; } }
        else
        {
            if (tornado == null)
            {
                var mat = new ShaderMaterial { Shader = new Shader { Code = TornadoShader } };
                tornado = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 70f, BottomRadius = 7f, Height = 420f, RadialSegments = 28, Rings = 24, CapTop = false, CapBottom = false }, MaterialOverride = mat, Name = "Tornado", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(tornado);
                float a = (float)Random.Shared.NextDouble() * MathF.Tau;
                tornadoPos = new Vector2(cam.GlobalPosition.X + MathF.Sin(a) * 900f, cam.GlobalPosition.Z - MathF.Cos(a) * 900f);
                tornadoDir = new Vector2(MathF.Cos(a + 1.2f), MathF.Sin(a + 1.2f));
            }
            // it wanders, drifting slowly towards the observer
            var toCam = new Vector2(cam.GlobalPosition.X, cam.GlobalPosition.Z) - tornadoPos;
            tornadoDir = (tornadoDir + toCam.Normalized() * 0.05f * dt + new Vector2((float)Random.Shared.NextDouble() - 0.5f, (float)Random.Shared.NextDouble() - 0.5f) * 0.2f * dt).Normalized();
            tornadoPos += tornadoDir * 5f * dt;
            tornado.GlobalPosition = new Vector3(tornadoPos.X, 210f, tornadoPos.Y);
            ((ShaderMaterial)tornado.MaterialOverride!).SetShaderParameter("t", time);
            it.FireEvent("TornadoDamage", new List<V> { V.Float(dt), V.Float(tornadoPos.X), V.Float(-tornadoPos.Y) });
        }
        // ---- lightning
        if (lightEnt != null)
        {
            boltTexture = lightEnt.Root.Get("Texture")?.Value ?? boltTexture;
            subX = Math.Max(1, (int)F(lightEnt.Root, "SubTexX", 4)); subY = Math.Max(1, (int)F(lightEnt.Root, "SubTexY", 1));
        }
        for (int i = bolts.Count - 1; i >= 0; i--)
        {
            var (s, life, total) = bolts[i];
            life -= dt;
            if (life <= 0f) { s.QueueFree(); bolts.RemoveAt(i); continue; }
            bolts[i] = (s, life, total);
            s.Modulate = new Color(1, 1, 1, Math.Clamp(life / total * 1.5f, 0f, 1f) * (0.6f + 0.4f * MathF.Sin(life * 90f)));
        }
        for (int i = flashQueue.Count - 1; i >= 0; i--)
        {
            var (d, a) = flashQueue[i]; d -= dt;
            if (d <= 0f) { flashAlpha = Math.Max(flashAlpha, a); flashQueue.RemoveAt(i); } else flashQueue[i] = (d, a);
        }
        flashAlpha = Math.Max(0f, flashAlpha - dt * 3.5f);
        flash.Color = new Color(0.8f, 0.85f, 1f, flashAlpha * 0.9f);
        string st = $"indoor={(Indoor ? 1 : 0)} entity={(rainEnt != null ? 1 : 0)} node={(rain != null ? 1 : 0)} lens={(lens != null && lens.Visible ? 1 : 0)} splash={(splashNode != null && splashNode.Visible ? 1 : 0)} rainbow={(rainbow != null && rainbow.Visible ? 1 : 0)} blend={(rainBlend > 0.01f ? 1 : 0)}";
        if (st != lastRainState) { lastRainState = st; GD.Print("[rain] " + st + $" drops={drops}"); }
    }

    // ---------------------------------------------------------------- the weather follows the game clock
    // The script picks a weather record for the current hour whenever a location or the sea is created (CreateWeatherEnvironment); the original engine did not
    // re-pick while you stayed. Here the clock runs on land and at sea, so when the hour changes the same script function is called again (what the original's
    // developer key Whr_UpdateWeather did): a new record of that hour (clear / cloudy / rain / fog ...; storms only stay storms) with its own wind, sky, sun, fog,
    // sea harmonics. On land the static geometry carries the light of the hour it was loaded at (.col files), so there a record is only taken if its lighting
    // folder is the same; otherwise the old one is put back.
    int lastHour = -1;
    static int GInt(Interp it, string n) => it.Globals.TryGetValue(n, out var s) ? Conv.ToInt(s.Val) : 0;
    static string GStr(Interp it, string n) => it.Globals.TryGetValue(n, out var s) ? Conv.ToStr(s.Val) : "";

    /// <summary>Re-runs the script's weather creation for the current hour on the layers of the running one (Whr_UpdateWeather without the table re-roll).</summary>
    public static void Apply(Interp it)
    {
        it.CallTop("CreateWeatherEnvironment");
        it.CallTop("MoveWeatherToLayers", V.Str(GStr(it, "sNewExecuteLayer")), V.Str(GStr(it, "sNewRealizeLayer")));
    }

    /// <summary>Test hook --weather=Blue_Sky@N: the next weather is that record (SetNextWeather) and the environment is rebuilt.</summary>
    public void Force(Interp it, string id)
    {
        if (id.StartsWith('#') && it.Globals.TryGetValue("iNextWeatherNum", out var nx)) nx.Val = V.Int(int.Parse(id.Substring(1)));       // #N: the record with that number
        else it.CallTop("SetNextWeather", V.Str(id));
        Apply(it);
        Log(it, "forced " + id);
    }

    /// <summary>Test hook --weathertable@N: one log line per distinct kind of record (id, hours, rain, fog, storm, numbers).</summary>
    public static void DumpTable(Interp it)
    {
        if (!it.Globals.TryGetValue("Weathers", out var ws) || ws.Arr == null) return;
        var kinds = new Dictionary<string, List<int>>();
        for (int i = 0; i < ws.Arr.Length; i++)
        {
            if (ws.Arr[i].Val.Attr is not { } r || r.Get("id") == null) continue;
            string k = $"{r.Get("id")!.Value} hours={r.Find("Hour.Min", false)?.Value}-{r.Find("Hour.Max", false)?.Value} storm={r.Get("Storm")?.Value} skip={r.Get("Skip")?.Value} rain={r.Find("Rain.NumDrops", false)?.Value} fog={r.Find("Fog.Density", false)?.Value} seafog={r.Find("SpecialSeaFog.Density", false)?.Value} sky={r.Find("Sky.Dir", false)?.Value?.Trim((char)92)} wind={r.Find("Wind.Speed", false)?.Value}";
            if (!kinds.TryGetValue(k, out var l)) kinds[k] = l = new();
            l.Add(i);
        }
        foreach (var (k, l) in kinds) GD.Print($"[weathertable] {k} first={l[0]} count={l.Count}");
    }

    public static string Describe(Interp it)
    {
        string id = "?";
        if (it.Globals.TryGetValue("Weathers", out var ws) && ws.Arr != null)
        {
            int n = GInt(it, "iCurWeatherNum");
            if (n >= 0 && n < ws.Arr.Length) id = ws.Arr[n].Val.Attr?.Get("id")?.Value ?? "?";
        }
        string sky = "", drops = "0", fog = "", wind = "", storm = GInt(it, "bWeatherIsStorm").ToString();
        foreach (var e in it.Entities)
        {
            if (e.Deleted) continue;
            if (e.Class.Equals("Sky", StringComparison.OrdinalIgnoreCase)) sky = e.Root.Get("Dir")?.Value ?? "";
            else if (e.Class.Equals("rain", StringComparison.OrdinalIgnoreCase)) drops = e.Root.Get("NumDrops")?.Value ?? "0";
        }
        if (it.Globals.TryGetValue("Weather", out var w) && w.Val.Attr is { } wa) { fog = (wa.Find("Fog.Density", false)?.Value ?? ""); wind = F(wa, "Wind.Speed", 0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "@" + F(wa, "Wind.Angle", 0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }
        string sun = "";
        if (it.Globals.TryGetValue("Weather", out var w2) && w2.Val.Attr is { } wb) sun = F(wb, "Sun.HeightAngle", 0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return $"num={GInt(it, "iCurWeatherNum")} hour={GInt(it, "iCurWeatherHour")} id='{id}' storm={storm} night={GInt(it, "bWeatherIsNight")} rain={drops} wind={wind} fog={fog} sun={sun} sky={sky.Trim((char)92)}";
    }

    void Log(Interp it, string what)
    {
        string t = it.Globals.TryGetValue("Environment", out var e) && e.Val.Attr is { } ea ? ea.Find("time", false)?.Value ?? "" : "";
        GD.Print($"[weather] {what}: time={t} {Describe(it)}");
    }

    // The records give one fixed sun position per weather (Blue Sky: 7 - 17 h, height 54 deg). The sun is moved along a day arc inside the record's hour range:
    // lower and further east/west at its start and end, the record's own value at the middle; every reader (sky, sea glitter, glow, character light, shadows) reads Weather.Sun.*.
    string? arcWrittenH, arcWrittenAz; float arcBaseH, arcBaseAz;
    void SunArc(Interp it, Attr weather, Attr env)
    {
        var hAttr = weather.Find("Sun.HeightAngle", false); var azAttr = weather.Find("Sun.AzimuthAngle", false);
        if (hAttr?.Value == null || azAttr?.Value == null) return;
        if (hAttr.Value != arcWrittenH || azAttr.Value != arcWrittenAz) { arcBaseH = F(weather, "Sun.HeightAngle", 0.9f); arcBaseAz = F(weather, "Sun.AzimuthAngle", 0f); }   // a fresh record was written by the script
        int n = GInt(it, "iCurWeatherNum");
        if (!it.Globals.TryGetValue("Weathers", out var ws) || ws.Arr == null || n < 0 || n >= ws.Arr.Length || ws.Arr[n].Val.Attr is not { } rec) return;
        float min = F(rec, "Hour.Min", 0f), max = F(rec, "Hour.Max", 24f), t = F(env, "time", 12f);
        float span = ((max - min) % 24f + 24f) % 24f + 1f;
        float f = Math.Clamp((((t - min) % 24f + 24f) % 24f) / span, 0f, 1f);
        float h = Math.Max(0.1f, arcBaseH * (0.55f + 0.45f * MathF.Sin(MathF.PI * f)));
        float az = arcBaseAz + (f - 0.5f) * 1.5f;
        arcWrittenH = h.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture); arcWrittenAz = az.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);
        hAttr.Value = arcWrittenH; azAttr.Value = arcWrittenAz;
    }

    // ---- when and how the weather record may change while the game runs (docs/VERIFIED.md W1): the original picked it once when the sea / location was created.
    /// <summary>Real seconds the sky, fog, sun, rain and swell take to glide to a new record (settings.ini WeatherBlendSeconds, env SEADOGS_WXBLEND).</summary>
    public static float BlendSeconds = 90f;
    /// <summary>A new record is taken at sea only after this many game hours and this many real seconds since the last one (settings.ini WeatherRepickHours; env SEADOGS_WXHOURS / SEADOGS_WXSEC for tests).</summary>
    public static float RepickHours = 3.5f, RepickSeconds = 240f, SchemeSeconds = 300f;
    public static bool Transitioning => SeaWaves.Tau > 3f;
    float transEnd = -1f, pickT = -1000f, hoursSincePick, lastClock = -1f, combatT = -1000f, schemeT = -1000f, blockLogT = -1000f;
    bool alarmNow, pendingScheme;

    static bool Flag(Attr rec, string k) => rec.Get(k)?.Value is { Length: > 0 } v && v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase);
    static Attr? Rec(Interp it, int n) => it.Globals.TryGetValue("Weathers", out var ws) && ws.Arr != null && n >= 0 && n < ws.Arr.Length ? ws.Arr[n].Val.Attr : null;
    static string RecId(Interp it, int n) => Rec(it, n)?.Get("id")?.Value ?? "?";
    static bool HourIn(Attr rec, int hour)
    {
        int mn = (int)F(rec, "Hour.Min", 0f), mx = (int)F(rec, "Hour.Max", 24f);
        if (mn == mx) return mn == hour;
        return mn < mx ? hour >= mn && hour <= mx : !(hour < mn && hour > mx);
    }

    /// <summary>The record the sea moves to: of the script's table rules for this hour (Hour.Min..Max, Skip, same storm kind), those of the same family as the current one first
    /// (same night / day, same rain / dry): clear -> storm -> night never jumps. Returns -1 when nothing but the current record fits (it then simply stays).</summary>
    int PickFamily(Interp it, int hour)
    {
        int cur = GInt(it, "iCurWeatherNum"); var o = Rec(it, cur);
        if (o == null || !it.Globals.TryGetValue("Weathers", out var ws) || ws.Arr == null) return -1;
        bool oStorm = Flag(o, "Storm"), oNight = Flag(o, "Night"), oRain = F(o, "Rain.NumDrops", 0f) > 0f;
        // a record whose hours are over (a day record at 22 h after a long voyage or a wait) is replaced by one of the hour: day / night follow the clock then, not the old record
        bool stale = !HourIn(o, hour);
        var t1 = new List<int>(); var t2 = new List<int>();
        for (int i = 0; i < ws.Arr.Length; i++)
        {
            var r = ws.Arr[i].Val.Attr;
            if (r == null || r.Get("hour") == null || Flag(r, "Skip") || Flag(r, "Storm") != oStorm || Flag(r, "Tornado") || !HourIn(r, hour)) continue;
            if (!stale && Flag(r, "Night") != oNight) continue;
            ((F(r, "Rain.NumDrops", 0f) > 0f) == oRain ? t1 : t2).Add(i);
        }
        var pool = t1.Count > 0 ? t1 : t2;
        if (stale && pool.Count == 0)                                   // nothing of the same storm kind for this hour: any record of the hour
            for (int i = 0; i < ws.Arr.Length; i++)
                if (ws.Arr[i].Val.Attr is { } r && r.Get("hour") != null && !Flag(r, "Skip") && !Flag(r, "Tornado") && HourIn(r, hour)) pool.Add(i);
        if (HourIn(o, hour) && !pool.Contains(cur)) return -1;           // the current record is still valid for this hour and nothing of its own family is: stay
        return pool.Count == 0 ? -1 : pool[Random.Shared.Next(pool.Count)];
    }

    void CycleWeather(Interp it)
    {
        if (!it.Globals.TryGetValue("Environment", out var env) || env.Val.Attr is not { } ea || !it.Globals.ContainsKey("iCurWeatherNum")) return;
        bool hasWeather = false, atSea = false;
        foreach (var e in it.Entities)
        {
            if (e.Deleted) continue;
            if (e.Class.Equals("Weather", StringComparison.OrdinalIgnoreCase)) hasWeather = true;
            else if (e.Class.Equals("sea", StringComparison.OrdinalIgnoreCase)) atSea = true;
        }
        wxHas = hasWeather; wxSea = atSea; wxWeather = it.Globals.TryGetValue("Weather", out var wgl) ? wgl.Val.Attr : null;
        if (transEnd > 0f && time >= transEnd) { transEnd = -1f; SeaWaves.Tau = 2f; Log(it, "transition end"); }
        if (!hasWeather) { lastHour = -1; lastClock = -1f; if (transEnd > 0f) { transEnd = -1f; SeaWaves.Tau = 2f; } return; }
        if (it.Globals.TryGetValue("Weather", out var wg) && wg.Val.Attr is { } wattr) SunArc(it, wattr, ea);
        float clock = F(ea, "time", 0f);
        if (lastClock >= 0f) { float dh = ((clock - lastClock) % 24f + 24f) % 24f; if (dh < 12f) hoursSincePick += dh; }
        lastClock = clock;
        // fight state: the engine's sea alarm (an enemy ship / fort is hostile and active); the weather is frozen while it lasts and for a while after
        bool alarm = GInt(it, "seaAlarmed") != 0;
        if (alarm != alarmNow) { alarmNow = alarm; GD.Print($"[weather] combat {(alarm ? "start" : "end")}"); }
        if (alarm) combatT = time;
        bool sail = atSea && LocKey == null;           // the open sea (a port seen from the dock has the sea entity too, but a location: the old hourly rule)
        int hour = (int)MathF.Floor(clock);
        if (lastHour < 0) { lastHour = hour; pickT = time; hoursSincePick = 0f; Log(it, "begin"); return; }
        if (pendingScheme && sail && !alarm && time - schemeT >= SchemeSeconds) { pendingScheme = false; schemeT = time; it.CallTop("SetSchemeForSea"); }
        if (hour == lastHour) return;
        if (GInt(it, "iCurWeatherHour") == hour) { lastHour = hour; return; }
        if (sail)
        {
            // never "too soon" or "combat" for a record that does not belong to this hour any more: the deck of a night boarding was lit by the noon sun of a stale record
            bool stale = Rec(it, GInt(it, "iCurWeatherNum")) is { } curRec && !HourIn(curRec, hour);
            string why = stale ? "" : alarm || time - combatT < 120f ? "combat" : hoursSincePick < RepickHours ? "too soon (game hours)" : time - pickT < RepickSeconds ? "too soon (real seconds)" : "";
            if (why.Length > 0) { if (time - blockLogT > 20f) { blockLogT = time; GD.Print($"[weather] repick blocked: {why} (hour {hour}, {hoursSincePick:0.0} h since the last record)"); } return; }
        }
        lastHour = hour;
        int oldNum = GInt(it, "iCurWeatherNum"); string oldLight = GStr(it, "sLightingPath");
        bool wasRain = GInt(it, "bWeatherIsRain") != 0, wasStorm = GInt(it, "bWeatherIsStorm") != 0;
        if (sail)
        {
            int pick = PickFamily(it, hour);
            if (pick < 0 || pick == oldNum) { it.Globals["iCurWeatherHour"].Val = V.Int(hour); pickT = time; hoursSincePick = 0f; Log(it, "record stays"); return; }
            if (it.Globals.TryGetValue("iNextWeatherNum", out var nx)) nx.Val = V.Int(pick);
        }
        SeaWaves.Tau = Math.Max(5f, BlendSeconds / 3.5f); transEnd = time + BlendSeconds * 1.5f;      // sky, fog, sun, rain, swell glide (time constant = a third of the transition)
        pickT = time; hoursSincePick = 0f;
        Apply(it);
        GD.Print($"[weather] transition start duration={BlendSeconds:0} s from='{RecId(it, oldNum)}' to='{RecId(it, GInt(it, "iCurWeatherNum"))}' hour={hour}");
        if (atSea && (GInt(it, "bWeatherIsRain") != 0) != wasRain && GInt(it, "bWeatherIsStorm") == (wasStorm ? 1 : 0)) pendingScheme = true;     // rain loop on / off: at most once per SchemeSeconds, never in a fight
        if (pendingScheme && !alarm && time - schemeT >= SchemeSeconds) { pendingScheme = false; schemeT = time; it.CallTop("SetSchemeForSea"); }
        // the baked light (.col of the hour the scene was loaded at) is re-tinted by TintSync, so land and islands follow the new record too
        if (atSea && it.Globals.TryGetValue("Island", out var isl) && isl.Val.Attr is { } ia) ia.GetOrCreate("LightingPath").Value = GStr(it, "sLightingPath");
        TintSync(0f);
        Log(it, "hour changed" + TintLog(hour));
    }

    void SyncRings(Interp it, Camera3D? cam, bool on)
    {
        bool sea = false;
        foreach (var e in it.Entities) if (!e.Deleted && e.Class.Equals("sea", StringComparison.OrdinalIgnoreCase)) { sea = true; break; }
        if (!on || !sea || cam == null) { if (rings != null) { rings.QueueFree(); rings = null; ringMat = null; } return; }
        if (rings == null)
        {
            ringMat = new ShaderMaterial { Shader = new Shader { Code = RingShader }, RenderPriority = 1 };
            rings = new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(64, 64), SubdivideWidth = 63, SubdivideDepth = 63 }, MaterialOverride = ringMat, Name = "RainRings", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-40, -10, -40), new Vector3(80, 20, 80)) };
            AddChild(rings);
        }
        rings.GlobalPosition = new Vector3(MathF.Round(cam.GlobalPosition.X), 0f, MathF.Round(cam.GlobalPosition.Z));
        ringMat!.SetShaderParameter("t", SeaWaves.Time);
        ringMat.SetShaderParameter("density", rainDensity * Math.Clamp(rainBlend, 0f, 1f));
        ringMat.SetShaderParameter("cam", cam.GlobalPosition);
        ringMat.SetShaderParameter("col", new Vector3(0.85f, 0.9f, 0.95f));
        bool roof = !Indoor && RainRoof.Sync((LocKey as LocationView)?.Receivers());
        ringMat.SetShaderParameter("has_roof", roof);
        if (roof) { ringMat.SetShaderParameter("roof_tex", RainRoof.Texture); ringMat.SetShaderParameter("roof_map", RainRoof.Map); ringMat.SetShaderParameter("roof_span", RainRoof.Span); }
        ringMat.SetShaderParameter("wave_k", (float[])SeaWaves.K.Clone()); ringMat.SetShaderParameter("wave_w", (float[])SeaWaves.Phase.Clone());
        ringMat.SetShaderParameter("wave_a", (float[])SeaWaves.A.Clone()); ringMat.SetShaderParameter("wave_dir", (Vector2[])SeaWaves.Dir.Clone());
    }

    MeshInstance3D BuildRain(int n)
    {
        var rnd = new Random(7);
        var verts = new Vector3[n * 2]; var uv = new Vector2[n * 2]; var col = new Color[n * 2];
        for (int i = 0; i < n; i++)
        {
            float bx = (float)rnd.NextDouble(), by = (float)rnd.NextDouble(), bz = (float)rnd.NextDouble(), rk = (float)rnd.NextDouble();
            for (int k = 0; k < 2; k++)
            {
                verts[i * 2 + k] = Vector3.Zero;
                uv[i * 2 + k] = new Vector2(k, 0);
                col[i * 2 + k] = new Color(bx, by, bz, rk);        // the drop's base position in the unit cube travels in the vertex colour
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts; arrays[(int)Mesh.ArrayType.TexUV] = uv; arrays[(int)Mesh.ArrayType.Color] = col;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
        rainMat = new ShaderMaterial { Shader = new Shader { Code = RainShader } };
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = rainMat, Name = "Rain", CustomAabb = new Aabb(new Vector3(-2000, -2000, -2000), new Vector3(4000, 4000, 4000)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>Message 54000 of the Lightning entity: (id, subtexture, name, time, flicker, size, scaleX, scaleY, x, y, z, flash name, flash size, flash time).</summary>
    public V OnLightning(V[] d)
    {
        if (d.Length < 11 || Conv.ToInt(d[0]) != 54000 || Indoor) return V.Int(1);   // fmt llsflffffffsff
        int sub = Conv.ToInt(d[1]);
        float t = Math.Max(0.15f, Conv.ToFloat(d[3])), size = Conv.ToFloat(d[5]), sy = Conv.ToFloat(d[7]);
        var pos = new Vector3(Conv.ToFloat(d[8]), Conv.ToFloat(d[9]), -Conv.ToFloat(d[10]));
        var tex = GameAssets.Texture(boltTexture.Length > 0 ? boltTexture : "Weather\\lightning\\lightning_storm.tga");
        if (tex != null)
        {
            float cw = tex.GetWidth() / (float)subX, ch = tex.GetHeight() / (float)subY;
            var s = new Sprite3D
            {
                Texture = new AtlasTexture { Atlas = tex, Region = new Rect2((sub % subX) * cw, (sub / subX) * ch, cw, ch) },
                Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Shaded = false, Transparent = true, DoubleSided = true,
                PixelSize = Math.Max(0.01f, size * Math.Max(0.2f, sy) / ch), Position = pos, TopLevel = true,
            };
            AddChild(s);
            bolts.Add((s, t + 0.2f, t + 0.2f));
        }
        float dist = new Vector2(pos.X, pos.Z).Length();
        float amp = Math.Clamp(0.6f - dist / 6000f, 0.14f, 0.6f);
        GD.Print($"[weather] lightning bolt at {dist:0} m, flash {amp:0.00}, thunder in {dist / 333f:0.0} s");
        flashAlpha = Math.Max(flashAlpha, amp);
        flashQueue.Add((0.13f, amp * 0.8f)); flashQueue.Add((0.27f, amp * 0.55f));      // the bolt flickers: main flash and two weaker returns
        return V.Int(1);
    }
}
