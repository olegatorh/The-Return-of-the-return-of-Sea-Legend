using Godot;

namespace SeaDogs;

/// <summary>
/// A darker night at sea and on the open boarding decks (mod sea_lights, setting NightDim): the brightness adjustment of the current 3D world environment goes down with the lamp level
/// (LocationLamps.Eased: 0 by day, 1 in the night), so the water, sky, ships and sails get dark together; the light effects of the mod (lanterns, torches, muzzle flashes) are made brighter
/// by <see cref="Boost"/> so that they keep their strength against the dark world. The HUD is not touched (it is drawn after the world).
/// </summary>
public static class SeaNightDim
{
    public static float Amount;                 // the configured depth of the night, 0 = off (0.6: the world is at 40 % in the deep night)
    public static float Boost = 1f;             // multiplier for the self-lit effects while the world is dimmed
    static Godot.Environment? held;
    static ulong usedFrame;

    /// <summary>Dims the environment of the viewport of <paramref name="ctx"/> by <see cref="Amount"/> x <paramref name="level"/> (call every frame while the scene wants it).</summary>
    public static void Apply(Node ctx, float level, float share = 1f)
    {
        if (Amount <= 0.001f) return;
        var env = ctx.GetViewport()?.World3D?.Environment;
        if (env == null) return;
        if (!ReferenceEquals(env, held)) { Release(); held = env; }
        float b = 1f - Amount * share * System.Math.Clamp(level, 0f, 1f);
        env.AdjustmentEnabled = b < 0.995f;
        env.AdjustmentBrightness = b;
        Boost = 1f / System.Math.Max(0.3f, b);
        usedFrame = Engine.GetProcessFrames();
    }

    /// <summary>Gives the environment back (the scene left the sea / the deck); called every frame by the owners, it acts only when nobody dimmed for a few frames.</summary>
    public static void ReleaseIfIdle()
    {
        if (held != null && Engine.GetProcessFrames() - usedFrame > 6) Release();
    }

    static void Release()
    {
        if (held != null && GodotObject.IsInstanceValid(held)) { held.AdjustmentEnabled = false; held.AdjustmentBrightness = 1f; }
        held = null; Boost = 1f;
    }
}
