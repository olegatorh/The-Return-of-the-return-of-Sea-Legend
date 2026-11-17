using System;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The wave field of the sea: a sum of N travelling sine waves taken from Sea.Harmonics (the script's weather sets them) capped by Sea.MaxSeaHeight.
/// The same function displaces the sea mesh in the shader and lifts, pitches and rolls the ships, so a ship rides the water it floats on.
/// Coordinates are Godot world coordinates (x, z = -engine z).
/// </summary>
public static class SeaWaves
{
    public const int N = 6;
    public static float Time;
    public static readonly float[] K = { 0.14f, 0.12f, 0.18f, 0.5f, 0.7f, 0.9f }, W = new float[N], A = { 0.1f, 0.1f, 0.05f, 0, 0, 0 };
    public static readonly Vector2[] Dir = { new(0.72f, -0.69f), new(0.72f, 0.69f), new(0.3f, 0.95f), new(1f, 0f), new(0f, 1f), new(0.7f, 0.7f) };
    /// <summary>settings.ini [game] WaveScale: the script's wave heights are used at half size; this factor (default 1.35) makes the swell a little bigger for looks, the cap of Sea.MaxSeaHeight still applies.</summary>
    public static float WaveScale = 1.35f;
    /// <summary>Land locations (ports seen from the dock): the swell is a little bigger for looks and two short wind-chop waves (normal-only, below the mesh resolution) fill the last slots.</summary>
    public static bool Land;
    public static float MaxAmp, TotalAmp;      // the cap given by Sea.MaxSeaHeight and the resulting sum of the amplitudes (the crest height above the mean level)

    // The script's harmonics (what Configure reads) are only the TARGET: the waves in use glide to it (Tau seconds) so a weather change never pops the swell, and every wave keeps its own
    // phase accumulator (Phase += W dt) so a changing wavelength / speed does not jump the water either. All consumers (shaders, ship rocking) use Phase, not W * Time.
    static readonly float[] tK = new float[N], tA = new float[N]; static readonly Vector2[] tDir = new Vector2[N];
    public static readonly float[] Phase = new float[N];
    static float tTotal, lastTarget = -1f; static bool inited, lastLand;
    /// <summary>Time constant (s) of the glide towards the script's harmonics; WeatherFx raises it for the length of a weather transition.</summary>
    public static float Tau = 2f;
    /// <summary>The next Configure takes the script's values at once (sea created, land / sea switch).</summary>
    public static void Snap() { inited = false; }

    static SeaWaves() { for (int i = 0; i < N; i++) { tK[i] = K[i]; tA[i] = A[i]; tDir[i] = Dir[i]; W[i] = MathF.Sqrt(9.81f * K[i]); } }

    /// <summary>
    /// Reads the harmonics of the script's sea entity (called each frame, cheap). The weather script (Weather\Init\*.c) writes Sea.Harmonics.h1..h10 =
    /// "phase, frequency, amplitude, speed, direction in degrees"; the NOISIEST N harmonics (largest amplitude) are used: the wave length is 450 / frequency m,
    /// the amplitude is half the script's value, and the sum of the amplitudes is capped by half of Sea.MaxSeaHeight (3 m at sea, 1.2 m on a deck, like the original
    /// sea.cpp that scales the amplitudes down to MaxSeaHeight). A storm (h2, h3 = 2.1..2.2) therefore gives 1.5 m crests, a calm day 0.1..0.5 m.
    /// </summary>
    public static void Configure(Attr? sea, float dt)
    {
        if (sea == null) return;
        float cap = Conv.ParseFloatPrefix(sea.Find("MaxSeaHeight", false)?.Value);
        if (cap <= 0f) cap = 3f;
        var list = new System.Collections.Generic.List<(float amp, float len, float ang)>();
        for (int i = 0; i < 16; i++)
        {
            var hv = sea.Find("Harmonics.h" + i, false)?.Value;
            if (hv == null) continue;
            var p = hv.Split(',');
            if (p.Length < 5) continue;
            float f(int j) => float.TryParse(p[j].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0f;
            float fr = Math.Max(f(1), 1f);
            list.Add((f(2) * 0.5f * WaveScale, Math.Clamp(450f / fr, 6f, 120f), f(4) * MathF.PI / 180f));
        }
        if (list.Count == 0) return;
        list.Sort((x, y) => y.amp.CompareTo(x.amp));
        float total = 0f;
        for (int i = 0; i < N && i < list.Count; i++) total += list[i].amp;
        MaxAmp = cap * 0.5f;
        float scale = total > MaxAmp ? MaxAmp / total : 1f;
        tTotal = total * scale;
        for (int i = 0; i < N; i++)
        {
            if (i >= list.Count) { tA[i] = 0f; continue; }
            var (amp, len, ang) = list[i];
            tK[i] = MathF.Tau / len;
            tA[i] = amp * scale * (Land ? 1.4f : 1f);
            tDir[i] = new Vector2(MathF.Sin(ang), -MathF.Cos(ang));      // engine (sin, cos) with z flipped: Godot z = -engine z
        }
        if (Land)
        {
            float swell = 0f; for (int i = 0; i < N - 2; i++) swell += tA[i];
            float chop = 0.025f + 0.07f * Math.Min(swell, 1.2f);
            for (int j = 0; j < 2; j++)
            {
                int i = N - 2 + j; float len = j == 0 ? 7.5f : 12f;
                var d0 = tDir[0]; float a = (j == 0 ? 0.45f : -0.5f);
                tDir[i] = new Vector2(d0.X * MathF.Cos(a) - d0.Y * MathF.Sin(a), d0.X * MathF.Sin(a) + d0.Y * MathF.Cos(a));
                tK[i] = MathF.Tau / len; tA[i] = chop * (j == 0 ? 0.7f : 1f);
            }
        }
        tTotal = TotalAmpOf(tA);
        if (MathF.Abs(tTotal - lastTarget) > 0.01f && System.Environment.GetEnvironmentVariable("SEADOGS_WAVECORR") == "1") CorrelationReport();
        if (MathF.Abs(tTotal - lastTarget) > 0.01f) { lastTarget = tTotal; GD.Print($"[waves] {list.Count} harmonics, cap {cap}, crest amplitude target {tTotal:0.00} m, wave lengths {string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(list, N), l => l.len.ToString("0")))} tau {Tau:0}"); }
        if (Land != lastLand) { lastLand = Land; inited = false; }
        if (!inited)
        {
            inited = true; Array.Copy(tK, K, N); Array.Copy(tA, A, N); Array.Copy(tDir, Dir, N); TotalAmp = tTotal;
            for (int i = 0; i < N; i++) { W[i] = MathF.Sqrt(9.81f * K[i]); Phase[i] = W[i] * Time; }
            return;
        }
        float g = 1f - MathF.Exp(-Math.Max(dt, 0f) / Math.Max(Tau, 0.05f));
        for (int i = 0; i < N; i++)
        {
            K[i] += (tK[i] - K[i]) * g; A[i] += (tA[i] - A[i]) * g;
            var d = Dir[i].Lerp(tDir[i], g); Dir[i] = d.LengthSquared() < 1e-4f ? tDir[i] : d.Normalized();
            W[i] = MathF.Sqrt(9.81f * K[i]);
            Phase[i] = (Phase[i] + W[i] * Math.Max(dt, 0f)) % (MathF.Tau * 4096f);
        }
        TotalAmp = TotalAmpOf(A);
    }
    static float TotalAmpOf(float[] a) { float s = 0f; for (int i = 0; i < N; i++) s += a[i]; return s; }

    // ---- natural look of the wave field: the sum of N pure sines is a regular lattice (a "chessboard" of crest crossings, autocorrelation 1.0 at some lag), so
    //  * the position is domain-warped by two slow fields (~470 / 216 m and ~90 / 125 m periods, 14 m and 4.5 m): wave length and direction drift by ~20 % over a few hundred metres;
    //  * every wave has its own slowly varying amplitude (0.6..1.0 of A) and its own phase offset (+-1.8 rad over ~1 km), so the pattern never repeats.
    // The shaders (game/water/boujie/sea_boujie.gdshader, GlslWarp below for SeaFx / WeatherFx) carry the same formulas: keep them in sync, ships ride this function.
    // Measured with SEADOGS_WAVECORR=1 (see CorrelationReport): peak autocorrelation of the field at a lag of 60..500 m 1.00 -> ~0.2.
    const float W1 = 14f, W2 = 4.5f, MaskDepth = 0.2f, PhaseAmp = 1.8f;

    /// <summary>q = p + warp(p) and its Jacobian (dqx/dx, dqx/dz, dqz/dx, dqz/dz).</summary>
    public static void Warp(float x, float z, out float qx, out float qz, out float jxx, out float jxz, out float jzx, out float jzz)
    {
        float a1 = 0.0113f * x + 0.0071f * z + 1.3f, a2 = 0.0231f * z - 0.0173f * x + 4.0f, a3 = 0.0097f * z - 0.0061f * x + 2.1f, a4 = 0.0197f * x + 0.0149f * z + 0.5f;
        float a5 = 0.047f * x - 0.031f * z + 0.7f, a6 = 0.067f * z + 0.039f * x + 3.3f, a7 = 0.041f * z + 0.053f * x + 5.1f, a8 = 0.071f * x - 0.049f * z + 1.9f;
        qx = x + W1 * (MathF.Sin(a1) + 0.55f * MathF.Sin(a2)) + W2 * (MathF.Sin(a5) + 0.6f * MathF.Sin(a6));
        qz = z + W1 * (MathF.Sin(a3) + 0.55f * MathF.Sin(a4)) + W2 * (MathF.Sin(a7) + 0.6f * MathF.Sin(a8));
        float c1 = MathF.Cos(a1), c2 = MathF.Cos(a2), c3 = MathF.Cos(a3), c4 = MathF.Cos(a4), c5 = MathF.Cos(a5), c6 = MathF.Cos(a6), c7 = MathF.Cos(a7), c8 = MathF.Cos(a8);
        jxx = 1f + W1 * (0.0113f * c1 - 0.55f * 0.0173f * c2) + W2 * (0.047f * c5 + 0.6f * 0.039f * c6);
        jxz = W1 * (0.0071f * c1 + 0.55f * 0.0231f * c2) + W2 * (-0.031f * c5 + 0.6f * 0.067f * c6);
        jzx = W1 * (-0.0061f * c3 + 0.55f * 0.0197f * c4) + W2 * (0.053f * c7 + 0.6f * 0.071f * c8);
        jzz = 1f + W1 * (0.0097f * c3 + 0.55f * 0.0149f * c4) + W2 * (0.041f * c7 - 0.6f * 0.049f * c8);
    }

    static float MaskArg(int i, float x, float z) => 0.0061f * (1f + 0.37f * i) * x - 0.0053f * (1f + 0.23f * i) * z + 1.9f * i;
    /// <summary>Amplitude factor of wave i at p (1 - MaskDepth .. 1).</summary>
    public static float Mask(int i, float x, float z) => 1f - MaskDepth + MaskDepth * MathF.Sin(MaskArg(i, x, z));
    /// <summary>Phase offset (rad) of wave i at p and its gradient.</summary>
    public static float PhaseOff(int i, float x, float z, out float gx, out float gz)
    {
        float m = MaskArg(i, x, z) + 1f, c = PhaseAmp * MathF.Cos(m);
        gx = c * 0.0061f * (1f + 0.37f * i); gz = -c * 0.0053f * (1f + 0.23f * i);
        return PhaseAmp * MathF.Sin(m);
    }

    public static float Height(float x, float z)
    {
        Warp(x, z, out float qx, out float qz, out _, out _, out _, out _);
        float h = 0f;
        for (int i = 0; i < N; i++) h += A[i] * Mask(i, x, z) * MathF.Sin(K[i] * (Dir[i].X * qx + Dir[i].Y * qz) - Phase[i] + PhaseOff(i, x, z, out _, out _));
        return h;
    }

    /// <summary>d height / dx, d height / dz.</summary>
    public static Vector2 Slope(float x, float z)
    {
        Warp(x, z, out float qx, out float qz, out float jxx, out float jxz, out float jzx, out float jzz);
        float sx = 0f, sz = 0f;
        for (int i = 0; i < N; i++)
        {
            float po = PhaseOff(i, x, z, out float pgx, out float pgz);
            float c = A[i] * Mask(i, x, z) * MathF.Cos(K[i] * (Dir[i].X * qx + Dir[i].Y * qz) - Phase[i] + po);
            float gx = K[i] * Dir[i].X, gz = K[i] * Dir[i].Y;
            sx += c * (jxx * gx + jzx * gz + pgx); sz += c * (jxz * gx + jzz * gz + pgz);
        }
        return new Vector2(sx, sz);
    }

    /// <summary>Test hook (env SEADOGS_WAVECORR=1, logged as [wavecorr]): how regular is the wave field? Normalised autocorrelation of the static height over a 1 km square;
    /// the largest value at a lag of 60..500 m is the "chessboard" measure (1.0 = the pattern repeats exactly, ~0.2 = no repetition). Reported for the plain sum of sines (the old field)
    /// and for the field in use (domain warp + amplitude mask), on the TARGET waves of the script's weather.</summary>
    static void CorrelationReport()
    {
        const int G = 96; const float step = 10f;
        float Field(bool natural, float x, float z)
        {
            float qx = x, qz = z;
            if (natural) Warp(x, z, out qx, out qz, out _, out _, out _, out _);
            float h = 0f;
            for (int i = 0; i < N; i++) h += tA[i] * (natural ? Mask(i, x, z) : 1f) * MathF.Sin(tK[i] * (tDir[i].X * qx + tDir[i].Y * qz) + (natural ? PhaseOff(i, x, z, out _, out _) : 0f));
            return h;
        }
        var res = new float[2]; var res150 = new float[2]; var lagAt = new float[2];
        for (int mode = 0; mode < 2; mode++)
        {
            var f = new float[G * G]; double mean = 0;
            for (int j = 0; j < G; j++) for (int i = 0; i < G; i++) { float v = Field(mode == 1, 3000f + i * step, -2000f + j * step); f[j * G + i] = v; mean += v; }
            mean /= f.Length; double var = 0;
            for (int k = 0; k < f.Length; k++) { f[k] -= (float)mean; var += f[k] * f[k]; }
            float best = 0f, best150 = 0f, bestLag = 0f;
            for (int lz = 0; lz <= 50; lz++) for (int lx = -50; lx <= 50; lx++)
            {
                float d = MathF.Sqrt(lx * lx + lz * lz) * step; if (d < 60f || d > 500f) continue;
                double sum = 0, n = 0, va = 0, vb = 0;
                for (int j = 0; j + lz < G; j++) for (int i = Math.Max(0, -lx); i < G && i + lx < G; i++) { float a = f[j * G + i], b = f[(j + lz) * G + i + lx]; sum += a * b; va += a * a; vb += b * b; n++; }
                if (n < 500) continue;
                float c = (float)(sum / Math.Sqrt(va * vb + 1e-12)); if (c > best) { best = c; bestLag = d; } if (d >= 150f && c > best150) best150 = c;
            }
            res[mode] = best; res150[mode] = best150; lagAt[mode] = bestLag;
        }
        GD.Print(FormattableString.Invariant($"[wavecorr] waves={Array.FindAll(tA, a => a > 0.001f).Length} plain sines peak {res[0]:0.00} (lag>=150 m: {res150[0]:0.00}), warped + masked peak {res[1]:0.00} at {lagAt[1]:0} m (lag>=150 m: {res150[1]:0.00}) verdict {(res[1] < 0.6f ? "OK" : "REPEATING")}"));
    }

    /// <summary>GLSL twin of Warp / Mask / Height for the small shaders that must follow the surface (needs the uniforms wave_k, wave_w, wave_a, wave_dir).</summary>
    public const string GlslWarp = @"
vec2 sea_warp(vec2 p) {
    return p + 14.0 * vec2(sin(0.0113 * p.x + 0.0071 * p.y + 1.3) + 0.55 * sin(0.0231 * p.y - 0.0173 * p.x + 4.0),
                           sin(0.0097 * p.y - 0.0061 * p.x + 2.1) + 0.55 * sin(0.0197 * p.x + 0.0149 * p.y + 0.5))
             + 4.5 * vec2(sin(0.047 * p.x - 0.031 * p.y + 0.7) + 0.6 * sin(0.067 * p.y + 0.039 * p.x + 3.3),
                          sin(0.041 * p.y + 0.053 * p.x + 5.1) + 0.6 * sin(0.071 * p.x - 0.049 * p.y + 1.9));
}
// x = amplitude factor of wave i at p, y = its phase offset
vec2 sea_mp2(int i, vec2 p) { float fi = float(i); float a = 0.0061 * (1.0 + 0.37 * fi) * p.x - 0.0053 * (1.0 + 0.23 * fi) * p.y + 1.9 * fi; return vec2(0.8 + 0.2 * sin(a), 1.8 * sin(a + 1.0)); }
float sea_h(vec2 p) {
    vec2 q = sea_warp(p);
    float h = 0.0;
    for (int i = 0; i < 6; i++) { vec2 mp = sea_mp2(i, p); h += wave_a[i] * mp.x * sin(wave_k[i] * dot(wave_dir[i], q) - wave_w[i] + mp.y); }
    return h;
}
";
}
