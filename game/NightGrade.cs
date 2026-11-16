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

    // (hour, outdoor multiplier) - linear light
    static readonly (float h, float f)[] Curve =
    {
        (0f, 0.42f), (4.5f, 0.42f), (6.0f, 0.68f), (7.5f, 1f), (17f, 1f), (18.5f, 0.84f), (20f, 0.62f), (21.5f, 0.44f), (24f, 0.42f),
    };

    public static float Outdoor(float hour)
    {
        hour = ((hour % 24f) + 24f) % 24f;
        for (int i = 1; i < Curve.Length; i++)
            if (hour <= Curve[i].h) { float t = (hour - Curve[i - 1].h) / Math.Max(1e-4f, Curve[i].h - Curve[i - 1].h); return Mathf.Lerp(Curve[i - 1].f, Curve[i].f, t); }
        return 1f;
    }

    /// <summary>Interiors go much darker than the outdoors: about half of the outdoor multiplier at night (0.42 -> 0.10).</summary>
    public static float Indoor(float hour) => Math.Clamp(1f - (1f - Outdoor(hour)) * 1.7f, 0.10f, 1f);

    /// <summary>The linear light multiplier now (1 by day).</summary>
    public static float Linear = 1f;
    /// <summary>The same as an sRGB albedo colour channel (StandardMaterial3D.AlbedoColor is converted to linear by Forward+).</summary>
    public static float AlbedoFactor = 1f;

    public static void Update(float hour, bool indoor)
    {
        Linear = Off ? 1f : indoor ? Indoor(hour) : Outdoor(hour);
        AlbedoFactor = ModelFactory.ForwardPlus ? MathF.Pow(Linear, 1f / 2.2f) : Linear;
        RenderingServer.GlobalShaderParameterSet("night_dark", MathF.Pow(Linear, 0.8f));      // the water (a little gentler: it carries the moon / sky reflection)
    }
}
