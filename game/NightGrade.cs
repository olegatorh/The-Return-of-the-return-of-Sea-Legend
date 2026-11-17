using System;
using Godot;

namespace SeaDogs;

/// <summary>
/// Night grading (a deliberate departure, see docs/CHANGES_FROM_ORIGINAL.md): on top of the baked evening / night light the scene is darkened further so that a night is
/// dark (stars, moon, silhouettes and lamp / candle light stay readable). One LINEAR light multiplier by the hour: outdoors (land, islands, the sea water, characters)
/// and indoors (stronger: the lamp and candle pools of IndoorLights are the readable islands). Day is exactly unchanged (1.0).
/// SEADOGS_NODARKNIGHT=1 turns it off.
/// </summary>
public static class NightGrade
{
    public static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NODARKNIGHT") != null;

    static readonly float NightMin = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_NIGHTMIN"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var nm) ? nm : 0.36f;       // outdoor night multiplier (0.42 was too dark: nothing readable; 0.72 gives about 3/4 of the baked night brightness)
    // (hour, outdoor multiplier) - linear light
    static readonly (float h, float f)[] Curve = BuildCurve();
    static (float h, float f)[] BuildCurve() => new (float, float)[]
    {
        (0f, NightMin), (4.5f, NightMin), (5.8f, 0.62f), (6.8f, 0.86f), (7.5f, 1f), (17f, 1f), (18.3f, 0.86f), (19.4f, 0.64f), (20.4f, 0.46f), (21.4f, NightMin), (24f, NightMin),
    };

    public static float Outdoor(float hour)
    {
        hour = ((hour % 24f) + 24f) % 24f;
        for (int i = 1; i < Curve.Length; i++)
            if (hour <= Curve[i].h) { float t = (hour - Curve[i - 1].h) / Math.Max(1e-4f, Curve[i].h - Curve[i - 1].h); return Mathf.Lerp(Curve[i - 1].f, Curve[i].f, t); }
        return 1f;
    }

    /// <summary>Interiors go much darker than the outdoors: about half of the outdoor multiplier at night (0.42 -> 0.10).</summary>
    public static float Indoor(float hour) => Math.Clamp(1f - (1f - Outdoor(hour)) * 1.5f, 0.40f, 1f);

    /// <summary>0 by day .. 1 in the deep night: how much of the moonlight grading applies.</summary>
    public static float NightAmount(float hour) => Math.Clamp((1f - Outdoor(hour)) / (1f - NightMin), 0f, 1f);

    /// <summary>The linear light multiplier now (1 by day).</summary>
    public static float Linear = 1f;
    /// <summary>The same as an sRGB albedo colour channel (StandardMaterial3D.AlbedoColor is converted to linear by Forward+).</summary>
    public static float AlbedoFactor = 1f;
    /// <summary>Per channel albedo factor: the night is cool (moonlight: red down, blue up), so the dark scene reads blue rather than black / grey.</summary>
    public static Color AlbedoTint = Colors.White;
    static readonly float MoonK = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_MOON"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mk) ? mk : 1f;
    /// <summary>Moonlight fill added to the world materials as a textured emission (baked night vertex light is almost black in a jungle): the shapes of ground and walls stay readable.</summary>
    public static Color Fill = Colors.Black;
    static readonly float FillK = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_MOONFILL"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fk) ? fk : 1f;
    static readonly Color Moon = new(1f - 0.04f * MoonK, 1f, 1f + 0.05f * MoonK);

    static float easedLinear = 1f, easedW;
    /// <summary>0 by day .. 1 in the deep night (eased like the grade): the sun shadow light turns into a faint blue moon with it.</summary>
    public static float W => easedW;
    /// <summary>The game hour of the last <see cref="Update"/> (a location being built reads it to desaturate its baked evening light).</summary>
    public static float HourNow = 12f;
    /// <summary>SEADOGS_OLDNIGHT=1: the lighting of the first night builds (white moon light, strong white-ish pools): only to measure before / after.</summary>
    public static readonly bool Old = System.Environment.GetEnvironmentVariable("SEADOGS_OLDNIGHT") != null;
    static readonly bool Log = System.Environment.GetEnvironmentVariable("SEADOGS_GRADELOG") != null;
    static float logT;

    /// <summary>Called every frame. The grade follows the clock EASED (a sleep / wait jumps the hour: the light must fade once, not pop and then creep); a new location
    /// (<paramref name="snap"/>) takes the value at once (the fader hides the load).</summary>
    public static void Update(float hour, bool indoor, float dt, bool snap)
    {
        HourNow = hour;
        float tgt = Off ? 1f : indoor ? Indoor(hour) : Outdoor(hour);
        float tw = Off ? 0f : NightAmount(hour) * (indoor ? 0.5f : 1f);
        if (snap) { easedLinear = tgt; easedW = tw; }
        else { float k = 1f - MathF.Exp(-dt / 1.4f); easedLinear += (tgt - easedLinear) * k; easedW += (tw - easedW) * k; }
        Linear = easedLinear;
        Fill = indoor || Off ? Colors.Black : Old ? new Color(0.105f * easedW * 0.75f, 0.14f * easedW * 0.75f, 0.217f * easedW * 0.75f) : new Color(0.006f * easedW * FillK, 0.012f * easedW * FillK, 0.034f * easedW * FillK);
        AlbedoFactor = ModelFactory.ForwardPlus ? MathF.Pow(Linear, 1f / 2.2f) : Linear;
        AlbedoTint = new Color(AlbedoFactor * Mathf.Lerp(1f, Moon.R, easedW), AlbedoFactor * Mathf.Lerp(1f, Moon.G, easedW), AlbedoFactor * Mathf.Lerp(1f, Moon.B, easedW));
        RenderingServer.GlobalShaderParameterSet("night_dark", MathF.Pow(Linear, 0.8f));
        RenderingServer.GlobalShaderParameterSet("night_w", easedW);      // the water (a little gentler: it carries the moon / sky reflection)
        if (Log && (logT += dt) > 0.25f) { logT = 0f; GD.Print($"[grade] hour {hour:0.00} indoor {indoor} target {tgt:0.00} linear {Linear:0.00} w {easedW:0.00} snap {snap} sunshadow {SunShadows.Strength:0.00} lamps {LocationLamps.Eased:0.00}"); }
    }
}
