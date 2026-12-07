using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Formats;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// Lanterns on the walls of the open boarding decks (a deliberate addition of the mod sea_lights, part Boarding; the original decks have no lights: at night the fight
/// is in the dark). In the evening and at night (LocationLamps.Eased) the open decks (type "deck" / boarding, not indoor) get the original wall lantern of the captain's cabin (CabinLantern, cap_fn.gm)
/// hung by its hook on a wall higher than the head (not on a bulwark) next to the edge of the walkable patch: the wall is found by tracing the location's own geometry outward from a free patch edge, so a lantern
/// is never left standing in the open. Each lantern lights its surroundings with a small pool (IndoorLights.MakePool, the world materials are unshaded) with crisp screen-space
/// shadows (characters, guns, barrels throw shadows away from it) and is also a point light for the characters (LocationLights.Lights, so the fighters are lit warm on one side).
/// The decks below keep what the original has (its lamps and the baked light).
/// </summary>
public static class BoardingLights
{
    public static bool Enabled { get; private set; }
    static float gain = 1f; static int count = 6;
    public static int Lit;                                  // lanterns burning now (test log)

    public static void Configure(bool on, float g, int n, float dim) { Enabled = on; gain = Math.Max(0f, g); count = Math.Clamp(n, 1, 14); SeaNightDim.Amount = Math.Clamp(dim, 0f, 0.9f); }

    sealed class Lamp
    {
        public CabinLantern Model = null!; public MeshInstance3D Halo = null!; public ShaderMaterial HaloMat = null!;
        public MeshInstance3D Pool = null!; public ShaderMaterial PoolMat = null!; public LocationLights.PointLight Light = null!; public float Phase;
    }
    sealed class State { public bool Built, Logged; public readonly List<Lamp> Lamps = new(); }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationView, State> states = new();
    static Shader? haloShader;
    // the light of the lantern on the characters (CharShading): the deck pool leaves the characters out, so this term alone matches their brightness to the
    // pool-lit deck round them (x CharK; the shader's soft knee keeps a close lantern from blowing them out). Linear colour: the pool's hue (1, 0.52, 0.14)
    static readonly float CharK = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_LANTERNCHARK"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ck) ? ck : 2.8f;
    static readonly LocationLights.LightType LampType = new() { Name = "sea_lights_lantern", Color = new Color(1f * CharK, 0.52f * CharK, 0.14f * CharK), Att0 = 0.5f, Att1 = 0.35f, Att2 = 0.12f, Range = 7f };


    const string HaloCode = @"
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
    float r = length(UV * 2.0 - 1.0);
    ALBEDO = col * pow(max(1.0 - r, 0.0), 3.0) * 0.5 * level;
}";

    static bool IsDeck(LocationView loc)
    {
        var root = loc.Ent.Root;
        return root.Find("type", false)?.Value?.Equals("deck", StringComparison.OrdinalIgnoreCase) == true || root.Find("boarding", false)?.Value == "true";
    }

    /// <summary>The location's own lights (the script's lamps / candles of the decks below, the captain's cabin): the mod adds no lantern of its own there.</summary>
    static int OwnLamps(LocationView loc) => LocationLights.Lights.Count(l => ReferenceEquals(l.Owner, loc) && l.Type != LampType);

    /// <summary>The location script gives it a lamp model (models.day/night.fonar: cabins, the decks below, the hold, the forts): it has lamps of its own.</summary>
    static bool HasFonar(LocationView loc)
    {
        var root = loc.Ent.Root;
        return !string.IsNullOrEmpty(root.Find("models.night.fonar", false)?.Value) || !string.IsNullOrEmpty(root.Find("models.day.fonar", false)?.Value);
    }

    static bool OwnLight(LocationView loc) => HasFonar(loc) || OwnLamps(loc) > 0;

    /// <summary>sea_lights is on and this deck / cabin lights itself with its own lamps: no mod lantern there; IndoorLights gives every own lamp (candles too) an
    /// indoor pool that leaves the characters out.</summary>
    public static bool UsesOwnLamps(LocationView loc) => Enabled && ModelFactory.ForwardPlus && !loc.Indoor && IsDeck(loc) && OwnLight(loc);

    public static void Tick(LocationView loc, Interp it, float dt)
    {
        if (!Enabled || !ModelFactory.ForwardPlus || loc.Patch == null) return;
        var root = loc.Ent.Root;
        if (!IsDeck(loc) || loc.Indoor) { SeaNightDim.ReleaseIfIdle(); return; }                          // below deck the original has its own lamps and a baked light
        var st = states.GetOrCreateValue(loc);
        if (!st.Built)
        {
            st.Built = true;
            if (OwnLight(loc)) GD.Print($"[boardinglights] {root.Get("id")?.Value}: own lamps of the location (fonar {HasFonar(loc)}, lights {OwnLamps(loc)}), no lanterns added");      // the existing lamps light the deck
            else Build(loc, st);
        }
        else if (st.Lamps.Count > 0 && OwnLamps(loc) > 0)                                       // the script's lights came after the lanterns were hung: take them down
        {
            foreach (var q in st.Lamps) { LocationLights.Lights.Remove(q.Light); if (GodotObject.IsInstanceValid(q.Model.Root)) q.Model.Root.QueueFree(); }
            st.Lamps.Clear();
            GD.Print($"[boardinglights] {root.Get("id")?.Value}: own lamps appeared, lanterns removed");
        }
        if (st.Lamps.Count == 0) { SeaNightDim.ReleaseIfIdle(); return; }                     // no lanterns: the world is not dimmed (the deck before may have dimmed it)
        float lvl = LocationLamps.Eased;                          // the lanterns follow the evening
        SeaNightDim.Apply(loc, lvl, 0.8f);                         // a dark deck: the light lies in pools round the lanterns
        float world = 1f - 0.6f * lvl;
        int lit = 0;
        float t = Time.GetTicksMsec() / 1000f;
        foreach (var q in st.Lamps)
        {
            float fl = 0.9f + 0.1f * MathF.Sin(t * 9.1f + q.Phase) * MathF.Sin(t * 4.3f + q.Phase * 1.9f) + 0.03f * MathF.Sin(t * 23f + q.Phase);
            float k = lvl * fl;
            bool on = lvl > 0.01f;
            q.Model.SetLevel(on ? k : 0f, world, SeaNightDim.Boost);
            q.Halo.Visible = on; q.Pool.Visible = on;
            q.Light.Gain = on ? k * gain * SeaNightDim.Boost : 0f;          // the characters are dimmed with the world: their lantern light keeps its strength like the pool's
            q.Light.Pos = q.Pool.GlobalPosition;
            if (!on) continue;
            lit++;
            q.HaloMat.SetShaderParameter("level", k * 0.3f * SeaNightDim.Boost);          // a faint halo only: a strong one added to the lit glass turned it white
            q.PoolMat.SetShaderParameter("gain", k * gain * 7f * SeaNightDim.Boost);
            q.PoolMat.SetShaderParameter("lpos", q.Pool.GlobalPosition);
            IndoorLights.SetTint(q.PoolMat, true);
        }
        Lit = lit;
        if (!st.Logged && lit > 0) { st.Logged = true; GD.Print($"[boardinglights] {root.Get("id")?.Value}: {st.Lamps.Count} lanterns, level {lvl:0.00}"); }
    }

    /// <summary>The lanterns: at free edges of the walkable patch where a wall / bulwark stands right behind the edge (traced in the location's geometry), at least 7 m apart, nearest to the middle first.</summary>
    static void Build(LocationView loc, State st)
    {
        var p = loc.Patch!;
        if (p.Tris.Length == 0) return;
        Vector3 V(int i) => new(p.Vx[i], p.Vy[i], -p.Vz[i]);                                     // the patch is in the engine's space (z flipped against Godot)
        var cand = new List<(Vector3 pos, Vector3 outward)>();
        var mid = new Vector3((p.Min[0] + p.Max[0]) / 2f, (p.Min[1] + p.Max[1]) / 2f, -(p.Min[2] + p.Max[2]) / 2f);
        foreach (var tr in p.Tris)
        {
            int[] v = { tr.A, tr.B, tr.C }; short[] nb = { tr.N0, tr.N1, tr.N2 };
            for (int e = 0; e < 3; e++)
            {
                if (nb[e] >= 0) continue;
                Vector3 pa = V(v[e]), pb = V(v[(e + 1) % 3]), pc = V(v[(e + 2) % 3]);
                if (pa.DistanceTo(pb) < 0.4f) continue;
                var m = (pa + pb) / 2f;
                var o = new Vector3(pb.Z - pa.Z, 0f, pa.X - pb.X).Normalized();
                if (o.Dot(pc - m) > 0f) o = -o;                                                  // away from the inside of the patch
                cand.Add((m, o));
            }
        }
        if (cand.Count == 0) return;
        var soup = Geometry(loc);
        const float Spacing = 7f;
        var chosen = new List<(Vector3 wall, Vector3 outward, float floorY)>();
        int traced = 0;
        foreach (var c in cand.OrderBy(c => new Vector3(c.pos.X - mid.X, 0f, c.pos.Z - mid.Z).LengthSquared() + (c.pos.Y - mid.Y) * (c.pos.Y - mid.Y) * 4f))
        {
            if (chosen.Count >= count || traced > 400) break;
            if (chosen.Any(o => (o.wall - c.pos).Length() < Spacing)) continue;
            traced++;
            // a wall right behind the edge: a hit at knee and at chest height within 1.5 m, nearly at the same distance (not a rope or a rail post)
            var s0 = c.pos + new Vector3(0f, 0.8f, 0f) - c.outward * 0.15f; var e0 = s0 + c.outward * 1.6f;
            float k0 = soup.Trace(s0.X, s0.Y, s0.Z, e0.X, e0.Y, e0.Z);
            if (k0 > 1f) continue;
            var s1 = c.pos + new Vector3(0f, 1.95f, 0f) - c.outward * 0.15f; var e1 = s1 + c.outward * 1.6f;     // a wall up to above the head (not a bulwark): the lantern hangs on it
            float k1 = soup.Trace(s1.X, s1.Y, s1.Z, e1.X, e1.Y, e1.Z);
            if (k1 > 1f || Math.Abs(k1 - k0) * 1.6f > 0.35f) continue;
            var wall = s1 + (e1 - s1) * k1;                                                     // the wall at head height: the bracket is fixed there
            chosen.Add((new Vector3(wall.X, c.pos.Y, wall.Z), c.outward, c.pos.Y));
        }
        haloShader ??= new Shader { Code = HaloCode };
        foreach (var (wall, outward, floorY) in chosen)
        {
            float arm = CabinLantern.HalfWidth + 0.07f;                                         // the lantern hangs just clear of the wall
            var hook = wall - outward * arm + new Vector3(0f, 2.1f, 0f);
            var model = CabinLantern.Build(loc, hook, outward, arm);
            if (model == null) break;
            var pos = model.Root.ToGlobal(model.FlameLocal);
            var hm = new ShaderMaterial { Shader = haloShader, RenderPriority = 12 };
            hm.SetShaderParameter("size", 0.55f); hm.SetShaderParameter("level", 0f);
            var halo = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = hm, Position = model.FlameLocal, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false, Name = "Halo" };
            model.Root.AddChild(halo);
            var (pn, pm) = IndoorLights.MakePool(model.Root, "LanternPool", new Color(1f, 0.52f, 0.14f), new Vector3(0.25f, 1.1f, 0.3f), 5.5f, 0.025f);
            pm.SetShaderParameter("tex_k", 24f);                                                   // the night deck is almost black: the light must bring its texture back
            pn.Position = model.FlameLocal;
            IndoorLights.SetShadows(pm, 16, 0.18f, 1.2f, 0.4f);
            var light = new LocationLights.PointLight { Type = LampType, Pos = pos, Owner = loc, Gain = 0f, Origin = "mod sea_lights: a lantern on the bulwark of a boarding deck" };
            LocationLights.Lights.Add(light);
            st.Lamps.Add(new Lamp { Model = model, Halo = halo, HaloMat = hm, Pool = pn, PoolMat = pm, Light = light, Phase = Random.Shared.NextSingle() * 30f });
        }
        GD.Print($"[boardinglights] {loc.Ent.Root.Get("id")?.Value}: {st.Lamps.Count} cabin lanterns on the walls from {cand.Count} free edges ({traced} traced, {soup.Count} wall triangles), first at {(chosen.Count > 0 ? chosen[0].wall.ToString("0.0") : "-")}");
    }

    /// <summary>The location's own geometry (the visible models, in the location's space) as a triangle soup for tracing; characters, effects and huge planes are left out.</summary>
    static TriSoup Geometry(LocationView loc)
    {
        var soup = new TriSoup();
        var inv = loc.GlobalTransform.AffineInverse();
        foreach (var mi in loc.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh == null || !mi.IsVisibleInTree()) continue;
            bool skip = false;
            for (Node? n = mi.GetParent(); n != null && n != loc; n = n.GetParent()) if (n is CharacterView) { skip = true; break; }
            if (skip) continue;
            var mat = mi.MaterialOverride ?? (mi.Mesh.GetSurfaceCount() > 0 ? mi.Mesh.SurfaceGetMaterial(0) : null);
            if (mat is not StandardMaterial3D) continue;                                          // effects and sprites are shader materials
            var xf = inv * mi.GlobalTransform;
            var box = xf * mi.GetAabb();
            if (box.Size.X > 400f || box.Size.Z > 400f) continue;
            for (int sf = 0; sf < mi.Mesh.GetSurfaceCount(); sf++)
            {
                if (mi.Mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(sf) != Mesh.PrimitiveType.Triangles) continue;
                var arr = mi.Mesh.SurfaceGetArrays(sf);
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (idx.Length == 0) idx = Enumerable.Range(0, verts.Length).ToArray();
                var pos = new float[verts.Length * 3];
                for (int i = 0; i < verts.Length; i++) { var w = xf * verts[i]; pos[i * 3] = w.X; pos[i * 3 + 1] = w.Y; pos[i * 3 + 2] = w.Z; }
                soup.Add(pos, idx);
            }
        }
        return soup;
    }
}
