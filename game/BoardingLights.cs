using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Torches and lanterns on the decks of the boarding locations (a deliberate addition of the mod sea_lights, part Boarding; the original decks have no lights: at night the fight
/// is in the dark). The open decks (weather on) get torches on stands along the edge of the walkable patch in the evening and at night (LocationLamps.Eased); the decks below
/// keep what the original has (its lamps and the baked light). Every torch is a flame sprite and a warm light pool (IndoorLights.MakePool: the materials of the world are unshaded,
/// so a pool is a depth-buffer light volume), flickering. Locations of type "deck" (boarding, own cabin / deck, the deck near the ship) are covered.
/// </summary>
public static class BoardingLights
{
    public static bool Enabled { get; private set; }
    static float gain = 1f; static int count = 5;
    public static int Lit;                                  // torches burning now (test log)

    public static void Configure(bool on, float g, int n, float dim) { Enabled = on; gain = Math.Max(0f, g); count = Math.Clamp(n, 1, 14); SeaNightDim.Amount = Math.Clamp(dim, 0f, 0.9f); }

    sealed class Torch { public MeshInstance3D Glow = null!; public ShaderMaterial GlowMat = null!; public MeshInstance3D Pool = null!; public ShaderMaterial PoolMat = null!; public float Phase; }
    sealed class State { public bool Built, Logged; public readonly List<Torch> Torches = new(); public MeshInstance3D? Hero; public ShaderMaterial? HeroMat; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();
    static Shader? shader;

    const string FlameCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, fog_disabled, cull_disabled;
uniform vec3 col = vec3(1.0, 0.62, 0.25);
uniform float size = 1.0;
uniform float level = 1.0;
void vertex() {
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    VERTEX *= size;
}
void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    float halo = pow(max(1.0 - r, 0.0), 2.4);
    float core = smoothstep(0.35, 0.0, length(p * vec2(1.6, 0.9) + vec2(0.0, 0.1)));
    ALBEDO = col * (halo * 0.8 + core * 1.5) * level;
    ALPHA = 1.0;
}";

    public static void Tick(LocationView loc, Interp it, float dt)
    {
        if (!Enabled || !ModelFactory.ForwardPlus || loc.Patch == null) return;
        var root = loc.Ent.Root;
        bool deck = root.Find("type", false)?.Value?.Equals("deck", StringComparison.OrdinalIgnoreCase) == true || root.Find("boarding", false)?.Value == "true";
        if (!deck || loc.Indoor) { SeaNightDim.ReleaseIfIdle(); return; }                          // below deck the original has its own lamps and a baked light: only the open decks get torches
        var st = states.GetOrCreateValue(loc);
        if (!st.Built) { st.Built = true; Build(loc, st); }
        if (st.Torches.Count == 0) return;
        float lvl = LocationLamps.Eased;                          // the torches follow the evening
        SeaNightDim.Apply(loc, lvl, 0.6f);                         // and the deck gets a darker night (less than the open sea: the deck must stay readable)
        int lit = 0;
        float t = Time.GetTicksMsec() / 1000f;
        foreach (var q in st.Torches)
        {
            float fl = 0.86f + 0.14f * MathF.Sin(t * 9.1f + q.Phase) * MathF.Sin(t * 4.3f + q.Phase * 1.9f) + 0.05f * MathF.Sin(t * 23f + q.Phase);
            float k = lvl * fl;
            bool on = lvl > 0.01f;
            q.Glow.Visible = on; q.Pool.Visible = on;
            if (!on) continue;
            lit++;
            q.GlowMat.SetShaderParameter("level", k * SeaNightDim.Boost);
            q.PoolMat.SetShaderParameter("gain", k * gain * 3.6f * SeaNightDim.Boost);          // a little stronger than the street lamps of the towns (IndoorLights.OutdoorK 2.6): the deck is darker
            q.PoolMat.SetShaderParameter("lpos", q.Pool.GlobalPosition);
            IndoorLights.SetTint(q.PoolMat, true);
        }
        Lit = lit;
        // the hero's own small reach of warm light (as in the dark rooms of the towns, IndoorLights): the deck round the fighter stays readable between the torches
        var hero = CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer && c.Placed);
        if (hero != null)
        {
            if (st.Hero == null) { var (hn, hm) = IndoorLights.MakePool(loc, "BoardingHeroLight", new Color(1.1f, 0.6f, 0.3f), new Vector3(1.0f, 0.5f, 0.12f), 5.5f, 0.04f); st.Hero = hn; st.HeroMat = hm; }
            st.Hero.GlobalPosition = hero.GlobalPosition + new Vector3(0f, 1.6f, 0f);
            st.Hero.Visible = lvl > 0.01f;
            st.HeroMat!.SetShaderParameter("gain", lvl * 0.5f * gain * SeaNightDim.Boost);
            st.HeroMat.SetShaderParameter("lpos", st.Hero.GlobalPosition);
            IndoorLights.SetTint(st.HeroMat, true);
        }
        if (!st.Logged && lit > 0) { st.Logged = true; GD.Print($"[boardinglights] {root.Get("id")?.Value}: {st.Torches.Count} torches, level {lvl:0.00}"); }
    }

    /// <summary>The torches: along the free edge of the walkable patch (the walls and the rail), at least 6 m from each other, the first ones nearest to the middle.</summary>
    static void Build(LocationView loc, State st)
    {
        var p = loc.Patch!;
        if (p.Tris.Length == 0) return;
        var cand = new List<(Vector3 pos, Vector3 inward)>();
        var mid = new Vector3((p.Min[0] + p.Max[0]) / 2f, (p.Min[1] + p.Max[1]) / 2f, (p.Min[2] + p.Max[2]) / 2f);
        foreach (var tr in p.Tris)
        {
            int[] v = { tr.A, tr.B, tr.C }; short[] nb = { tr.N0, tr.N1, tr.N2 };
            for (int e = 0; e < 3; e++)
            {
                if (nb[e] >= 0) continue;
                int a = v[e], b = v[(e + 1) % 3];
                var pa = new Vector3(p.Vx[a], p.Vy[a], p.Vz[a]); var pb = new Vector3(p.Vx[b], p.Vy[b], p.Vz[b]);
                var m = (pa + pb) / 2f;
                var to = new Vector3(mid.X - m.X, 0f, mid.Z - m.Z);
                cand.Add((m, to.LengthSquared() > 0.0001f ? to.Normalized() : Vector3.Zero));
            }
        }
        if (cand.Count == 0) return;
        const float Spacing = 8f;
        var chosen = new List<(Vector3 pos, Vector3 inward)>();
        foreach (var c in cand.OrderBy(c => new Vector3(c.pos.X - mid.X, 0f, c.pos.Z - mid.Z).LengthSquared() + (c.pos.Y - mid.Y) * (c.pos.Y - mid.Y) * 4f))
        {
            if (chosen.Count >= count) break;
            if (chosen.Any(o => (o.pos - c.pos).Length() < Spacing)) continue;
            chosen.Add(c);
        }
        shader ??= new Shader { Code = FlameCode };
        var wood = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.09f, 0.06f, 0.04f) };
        foreach (var (pos, inward) in chosen)
        {
            var foot = pos + inward * 0.45f;
            var holder = new Node3D { Name = "Torch", Position = foot };
            loc.AddChild(holder);
            holder.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.06f, Height = 1.55f, RadialSegments = 6 }, MaterialOverride = wood, Position = new Vector3(0f, 0.78f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            holder.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.05f, Height = 0.14f, RadialSegments = 8 }, MaterialOverride = wood, Position = new Vector3(0f, 1.58f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            var gm = new ShaderMaterial { Shader = shader, RenderPriority = 12 };
            gm.SetShaderParameter("size", 0.95f); gm.SetShaderParameter("level", 0f);
            var glow = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = gm, Position = new Vector3(0f, 1.82f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false, Name = "Flame" };
            holder.AddChild(glow);
            var (pn, pm) = IndoorLights.MakePool(holder, "TorchPool", new Color(1f, 0.6f, 0.26f), new Vector3(0.3f, 2.2f, 0.35f), 6.5f, 0.02f);        // the same pool as a town street lamp (IndoorLights: radius 6.5, att 0.3 / 2.2 / 0.35)
            pn.Position = new Vector3(0f, 1.9f, 0f);
            st.Torches.Add(new Torch { Glow = glow, GlowMat = gm, Pool = pn, PoolMat = pm, Phase = Random.Shared.NextSingle() * 30f });
        }
        GD.Print($"[boardinglights] {loc.Ent.Root.Get("id")?.Value}: {st.Torches.Count} torch stands from {cand.Count} free edges, first at {(chosen.Count > 0 ? chosen[0].pos.ToString("0.0") : "-")}, patch y {p.Min[1]:0.0}..{p.Max[1]:0.0}");
    }
}
