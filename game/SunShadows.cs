using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>
/// Real-time sun shadows of the land locations (Forward+ only; a deliberate addition: the original has the light baked into the vertex colours and only a blob
/// under each character, see docs/CHANGES_FROM_ORIGINAL.md). The baked look stays the base: the world materials are switched from unshaded to shaded with
/// ambient = 1 - 0.64 k and ONE DirectionalLight3D of energy k, so a sunlit ground keeps today's brightness (amb + k N.L = 1) and a shadowed one drops to amb.
/// k follows the weather's sun (none at night, little in the overcast / rain, none indoors). The characters (CharShading, own unshaded lighting) get the same term
/// by being shaded as well (same ambient + the same directional light).
/// SEADOGS_NOSUNSHADOWS=1 reverts to the old look (and the old blob shadow of the characters).
/// </summary>
public sealed partial class SunShadows : Node3D
{
    public static readonly bool Enabled = ModelFactory.ForwardPlus && System.Environment.GetEnvironmentVariable("SEADOGS_NOSUNSHADOWS") == null;
    public static float Strength;                          // 0..1: how much real sun the location has now (the old blob of the characters fades in below ~0.25)
    static readonly float KMax = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_SUNK"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var kk) ? kk : 0.75f;
    const float MoonCut = 0.9f;                            // the moon light is this much weaker than the sun (share of k)
    const float NLAvg = 0.64f;                             // average N.L of a lit surface (ground at ~40 degrees of sun height)
    const float MinElevation = 0.42f;                      // sin of the lowest sun height used for shadows (long grazing shadows are all acne and no beauty)
    static readonly bool Log = System.Environment.GetEnvironmentVariable("SEADOGS_SUNLOG") != null;

    readonly LocationView owner;
    readonly DirectionalLight3D light;
    readonly Godot.Environment env = new() { BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White };
    float strength;                                        // eased towards the target
    float logT;

    public SunShadows(LocationView owner)
    {
        this.owner = owner; Name = "SunShadows";
        light = new DirectionalLight3D
        {
            ShadowEnabled = true, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits, DirectionalShadowMaxDistance = 75f,
            DirectionalShadowSplit1 = 0.06f, DirectionalShadowSplit2 = 0.2f, DirectionalShadowSplit3 = 0.5f, DirectionalShadowBlendSplits = true,
            ShadowBias = 0.06f, ShadowNormalBias = 1.4f, ShadowBlur = 1.6f, LightEnergy = 0f, Visible = false,
            LightCullMask = 0xFFFFFu & ~CharShadow.CasterLayer,                         // not the silhouette twins of the old blob shadow
            LightSpecular = 0f,
        };
        AddChild(light);
        // on land the sea's WorldEnvironment is gone (OutdoorEnv frees it): this node brings its own, with the ambient light of the shaded world and ambient occlusion
        AddChild(new WorldEnvironment { Environment = env });
        if (!SsaoOff) { env.SsaoEnabled = true; env.SsaoRadius = 1.0f; env.SsaoIntensity = 0.8f; env.SsaoPower = 1.0f; env.SsaoDetail = 0.4f; }
    }

    static readonly bool SsaoOff = System.Environment.GetEnvironmentVariable("SEADOGS_NOSSAO") != null;

    static float Luma(Color c) => 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        float target = 0f;
        if (!owner.Indoor)
        {
            float sun = Luma(LocationLights.SunColor), amb = Luma(LocationLights.Ambient);
            target = Math.Clamp(sun / Math.Max(0.05f, sun + amb) * 2.2f - 0.2f, 0f, 1f);     // the share of the direct sun in the scene light
        }
        strength += (target - strength) * Math.Min(dt * 1.5f, 1f);
        Strength = strength;
        // at night the "sun" of the record is the moon: a faint deep-blue light with little contrast (a white N.L term made the houses flat grey-white and faceted)
        float nw = owner.Indoor || NightGrade.Old ? 0f : NightGrade.W;
        float k = KMax * strength * (1f - MoonCut * nw);
        {
            var amb = Colors.White.Lerp(new Color(0.88f, 0.94f, 1.0f), nw);
            env.AmbientLightColor = System.Environment.GetEnvironmentVariable("SEADOGS_AMBDBG") != null ? new Color(1f, 0f, 0f) : amb;
            env.AmbientLightEnergy = 1f - NLAvg * k;
        }
        light.Visible = strength > 0.02f;
        light.LightColor = Colors.White.Lerp(new Color(0.30f, 0.48f, 1.0f), nw);
        light.LightEnergy = k;
        // the ray: the weather's SunDir points to the sun; flattened no lower than MinElevation
        var d = -LocationLights.SunDir;
        if (d.Y > -MinElevation)
        {
            float h = MathF.Sqrt(Math.Max(1e-4f, 1f - MinElevation * MinElevation)), xz = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            d = xz < 1e-4f ? new Vector3(0.3f, -MinElevation, 0.3f).Normalized() : new Vector3(d.X / xz * h, -MinElevation, d.Z / xz * h);
        }
        d = d.Normalized();
        var up = MathF.Abs(d.Y) > 0.98f ? Vector3.Forward : Vector3.Up;
        light.Basis = Basis.LookingAt(d, up);
        if (Log && (logT += dt) > 2f) { logT = 0f; GD.Print($"[sunshadow] strength {strength:0.00} k {k:0.00} amb {1f - NLAvg * k:0.00} sun {LocationLights.SunColor} ambient {LocationLights.Ambient} dir {d} env {env.AmbientLightEnergy:0.00}"); }
    }

    public override void _ExitTree()
    {
        Strength = 0f;
    }

    /// <summary>Shaded, flat-lit (no highlights, no metal) version of a world material: the Forward+ lights then only add the sun term and the shadow.</summary>
    public static void MakeShaded(StandardMaterial3D m)
    {
        m.ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel;
        m.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Lambert;
        m.SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled;
        m.Roughness = 1f; m.MetallicSpecular = 0f; m.Metallic = 0f;
        // relief from the texture itself (GameAssets.NormalMap): the sun term gets the grooves and bumps of the ground, walls and planks
        if (m.HasMeta("rel") && !m.NormalEnabled && GameAssets.NormalMap(m.GetMeta("rel").AsString()) is { } nm)
        {
            m.NormalEnabled = true; m.NormalTexture = nm; m.NormalScale = 1f;
        }
        if (m.HasMeta("rel") && !m.HeightmapEnabled && GameAssets.HeightMap(m.GetMeta("rel").AsString()) is { } hm)
        {
            m.HeightmapEnabled = true; m.HeightmapTexture = hm; m.HeightmapScale = GameAssets.ParallaxScale;
            m.HeightmapDeepParallax = true; m.HeightmapMinLayers = 8; m.HeightmapMaxLayers = 24;
        }
    }

    /// <summary>A freshly built location model: its materials become shaded and its meshes cast shadows (ground layers, sea bottom, sky planes only receive).</summary>
    public static void Prepare(Node3D model, string name, bool foam)
    {
        bool plane = foam || name.StartsWith("plan_", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_l", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_fl", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_sb", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_refl", StringComparison.OrdinalIgnoreCase);
        var done = new HashSet<StandardMaterial3D>();
        foreach (var c in model.GetChildren())
            if (c is MeshInstance3D { Mesh: { } mesh } mi)
            {
                for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                    if (mesh.SurfaceGetMaterial(i) is StandardMaterial3D sm && !plane && done.Add(sm)) MakeShaded(sm);
                mi.CastShadow = plane ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
            }
        int relief = 0; foreach (var m in done) if (m.NormalEnabled) relief++;
        if (done.Count > 0) GD.Print($"[relief] {name}: {relief}/{done.Count} materials with a relief map");
    }
}
