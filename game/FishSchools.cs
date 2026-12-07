using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using StormScript.Formats;

namespace SeaDogs;

/// <summary>
/// Fish schools of the "Animals" class (libs/animals/src/t_fish_schools.cpp, model MODELS\fish01.gm): FISHSCHOOLS_SHOW (77106, CreateSeaAnimals in animals.c) puts
/// schools round the camera at sea; each one swims at 1 m/s (TDynamicObject: unit velocity) with a slow side-to-side sway (amplitude, timeDivider) just under the
/// waves and is respawned near the camera when it falls too far behind (RESPAWN_DISTANCE 70).
/// Port differences (docs/CHANGES_FROM_ORIGINAL.md 10.21): fewer schools, kept within ~90 m (the original scattered animals.ini count = 30 over ±800 m, so one was
/// rarely seen); also a few schools in the harbour water of land locations (ports, bays: locations with a sea-bottom mesh), which the original never had.
/// The sea of this port refracts the screen and fogs it by depth (and draws shore foam where something is shallow below it), so an opaque fish would either vanish
/// in the fog or get a foam ring: the fish are drawn after the sea instead, as a dim tinted overlay that tests itself against the opaque depth (the sea bottom,
/// hulls and land hide it). SEADOGS_NOFISH=1 switches them off.
/// </summary>
public partial class FishSchools : Node3D
{
    sealed class School
    {
        public Node3D Node = null!;
        public Vector3 Pos, Vel, Home;
        public float Depth, Amp, Divider, Time, Wander;
        public readonly List<(Node3D Node, Vector3 Off, float Phase, float Rate)> Fish = new();
    }

    static readonly bool Dbg = System.Environment.GetEnvironmentVariable("SEADOGS_FISHDBG") is "1" or "2";     // test: harbour schools right in front of the camera
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOFISH") == "1";
    const int SeaCount = 10, PortCount = 5;
    const float SeaNear = 12f, SeaFar = 60f, SeaRespawn = 80f, PortRadius = 9f, PortFar = 90f;

    readonly List<School> schools = new();
    readonly RandomNumberGenerator rng = new();
    bool seaOn;
    ulong portBed;                       // instance id of the sea-bottom node the harbour schools were placed on
    List<Vector3>? deepSpots;            // sea-bottom vertices deep enough for a school (world coordinates)
    Node3D? proto;
    ShaderMaterial? mat;

    const string ShaderCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, blend_mix, depth_test_disabled, depth_draw_never, fog_disabled, shadows_disabled;
uniform sampler2D tex : source_color, filter_linear_mipmap;
uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform float fade = 1.0;
uniform float dbg = 0.0;
global uniform float night_dark;
global uniform float lin;
varying float vdist;
void vertex() { vdist = length((MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz); }
void fragment() {
    // the opaque scene (sea bottom, hulls, land) in front of the fish hides it; the sea itself is transparent and not in this depth
    float raw = textureLod(depth_texture, SCREEN_UV, 0.0).r;
    vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, lin > 0.5 ? raw : raw * 2.0 - 1.0, 1.0);
    v.xyz /= v.w;
    if (dbg < 0.5 && -v.z < -VERTEX.z - 0.02) discard;
    vec4 c = texture(tex, UV);
    if (c.a < 0.35) discard;
    vec3 water = vec3(0.02, 0.10, 0.11);
    float nd = clamp(night_dark, 0.0, 1.0);
    ALBEDO = mix(c.rgb * 0.45, water, 0.5) * max(nd * nd, 0.01);              // at night a dark shape, never lighter than the dark sea
    ALPHA = 0.62 * mix(0.45, 1.0, nd) * fade * (1.0 - smoothstep(30.0, 70.0, vdist));
}";

    public FishSchools() { Name = "FishSchools"; rng.Randomize(); }

    /// <summary>FISHSCHOOLS_SHOW / HIDE.</summary>
    public void SetSea(bool on)
    {
        if (on == seaOn) return;
        seaOn = on;
        Clear();
    }

    public void Clear() { foreach (var s in schools) s.Node.QueueFree(); schools.Clear(); portBed = 0; deepSpots = null; }

    Node3D? NewFish()
    {
        if (proto == null)
        {
            string f = GameAssets.Resource("MODELS\\fish01.gm");
            if (!File.Exists(f)) return null;
            try { proto = ModelFactory.Build(GmFile.Parse(File.ReadAllBytes(f)), "fish01", "", null); }
            catch (Exception e) { GD.PrintErr("[fish] fish01: " + e.Message); return null; }
            mat = new ShaderMaterial { Shader = new Shader { Code = ShaderCode }, RenderPriority = -90 };   // right after the sea (-100), before wakes and foam
            mat.SetShaderParameter("tex", GameAssets.Texture("fish01.tga"));
            if (System.Environment.GetEnvironmentVariable("SEADOGS_FISHDBG") == "2") mat.SetShaderParameter("dbg", 1f);
            foreach (var mi in Meshes(proto)) { mi.MaterialOverride = mat; mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; }
            var box = new Aabb(); foreach (var mi in Meshes(proto)) box = box.Merge(mi.Transform * mi.GetAabb());
            GD.Print($"[fish] fish01 model {box.Size.X:0.00} x {box.Size.Y:0.00} x {box.Size.Z:0.00} m");
        }
        return (Node3D)proto.Duplicate();
    }

    static IEnumerable<MeshInstance3D> Meshes(Node n)
    {
        if (n is MeshInstance3D mi) yield return mi;
        foreach (var c in n.GetChildren()) foreach (var m in Meshes(c)) yield return m;
    }

    School? Add(Vector3 pos, float depth, float big)
    {
        // a school of FISHSCHOOL_FISH_COUNT (10) fish of MODELSish01.gm (one 0.26 m fish) within FISHSCHOOL_FISH_MAX_RADIUS, here an ellipse stretched along the course
        var node = new Node3D();
        int n = (int)((8 + rng.RandiRange(0, 6)) * big);
        float len = (1.2f + rng.Randf() * 1.6f) * big, wid = (0.5f + rng.Randf() * 0.7f) * big, size = (1.0f + rng.Randf() * 0.6f) * big;
        var fish = new List<(Node3D, Vector3, float, float)>();
        for (int i = 0; i < n; i++)
        {
            var f = NewFish();
            if (f == null) return null;
            var off = new Vector3((rng.Randf() - 0.5f) * 2f * wid, (rng.Randf() - 0.5f) * 0.4f, (rng.Randf() - 0.5f) * 2f * len);
            f.Position = off;
            f.Scale = Vector3.One * size * (0.85f + rng.Randf() * 0.3f);
            node.AddChild(f);
            fish.Add((f, off, rng.Randf() * Mathf.Tau, 5f + rng.Randf() * 4f));
        }
        AddChild(node);
        var s = new School
        {
            Node = node, Pos = pos, Home = pos, Depth = depth,
            Vel = new Vector3(rng.Randf() - 0.5f, 0, rng.Randf() - 0.5f).Normalized(),
            Amp = 0.05f + rng.Randf() * 0.15f, Divider = 0.6f + rng.Randf() * 1.2f, Time = rng.Randf() * 10f, Wander = rng.Randf() * 3f,
        };
        s.Fish.AddRange(fish);
        schools.Add(s);
        return s;
    }

    Vector3 Around(Vector3 c, float rMin, float rMax, Vector3? ahead)
    {
        float a = rng.Randf() * Mathf.Tau;
        if (ahead is { } f && f.LengthSquared() > 1e-4f) a = Mathf.Atan2(f.Z, f.X) + (rng.Randf() - 0.5f) * 2.2f;   // a moving ship meets schools ahead, not behind
        float r = rMin + rng.Randf() * (rMax - rMin);
        return new Vector3(c.X + Mathf.Cos(a) * r, 0, c.Z + Mathf.Sin(a) * r);
    }

    public override void _Process(double delta)
    {
        if (Off) return;
        float dt = Math.Min((float)delta, 0.1f);
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        var cp = cam.GlobalPosition;
        if (seaOn) TickSea(dt, cp, cam);
        else TickPort(dt, cp);
    }

    Vector3 lastCam;
    void TickSea(float dt, Vector3 cp, Camera3D cam)
    {
        var move = new Vector3(cp.X - lastCam.X, 0, cp.Z - lastCam.Z);
        lastCam = cp;
        if (schools.Count == 0)
        {
            for (int i = 0; i < SeaCount; i++) Add(Around(cp, SeaNear, SeaFar, null), 0.6f + rng.Randf() * 1.0f, 1.8f);   // open-sea fish are bigger (jacks, tuna) and the schools larger
            GD.Print($"[fish] {schools.Count} schools round the camera at sea");
        }
        foreach (var s in schools)
        {
            if (new Vector2(s.Pos.X - cp.X, s.Pos.Z - cp.Z).Length() > SeaRespawn) { s.Pos = Around(cp, SeaNear * 2f, SeaFar, move.LengthSquared() > 1e-3f ? move : -cam.GlobalBasis.Z); s.Node.Visible = false; }
            Steer(s, dt, null);
            float y = SeaWaves.Height(s.Pos.X, -s.Pos.Z) - s.Depth;
            Place(s, y);
        }
    }

    void TickPort(float dt, Vector3 cp)
    {
        var bed = LocationWater.Seabed;
        if (bed == null || !IsInstanceValid(bed) || !bed.IsInsideTree() || !bed.Visible)
        {
            if (schools.Count > 0) Clear();
            return;
        }
        if (portBed != bed.GetInstanceId())
        {
            Clear();
            portBed = bed.GetInstanceId();
            deepSpots = new List<Vector3>();
            float level = LocationWater.SurfaceY;
            foreach (var mi in Meshes(bed))
            {
                if (mi.Mesh is not ArrayMesh am || am.GetSurfaceCount() == 0) continue;
                var xf = mi.GlobalTransform;
                var arr = am.SurfaceGetArrays(0);
                var vs = arr[(int)Mesh.ArrayType.Vertex].As<Vector3[]>();
                var ix = arr[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Index].As<int[]>();
                int tris = (ix?.Length ?? vs.Length) / 3;
                // the sea bottom is a coarse mesh: random points inside its triangles (about one per 40 m2), kept where the water is 2..30 m deep
                for (int t = 0; t < tris; t++)
                {
                    Vector3 a = xf * vs[ix?[3 * t] ?? 3 * t], b = xf * vs[ix?[3 * t + 1] ?? 3 * t + 1], c = xf * vs[ix?[3 * t + 2] ?? 3 * t + 2];
                    int k = Math.Clamp((int)((b - a).Cross(c - a).Length() * 0.5f / 40f), 1, 30);
                    for (int j = 0; j < k; j++)
                    {
                        float u = rng.Randf(), v = rng.Randf();
                        if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                        var w = a + (b - a) * u + (c - a) * v;
                        if (level - w.Y > 2f && level - w.Y < 30f) deepSpots.Add(w);
                    }
                }
            }
            GD.Print($"[fish] harbour: {deepSpots.Count} sea-bottom points 2..30 m deep");
        }
        if (deepSpots == null || deepSpots.Count == 0) return;
        var focus = new Vector3(cp.X, 0, cp.Z);
        if (schools.Count == 0)
        {
            for (int i = 0; i < PortCount; i++)
            {
                var spot = PickSpot(focus);
                if (spot is { } h) Add(h, 0.5f + rng.Randf() * 0.8f, 1f);
            }
            float near = float.MaxValue;
            foreach (var s in schools) near = Math.Min(near, s.Pos.DistanceTo(focus));
            GD.Print($"[fish] {schools.Count} schools in the harbour, nearest {near:0} m from the camera");
        }
        foreach (var s in schools)
        {
            if (new Vector2(s.Home.X - cp.X, s.Home.Z - cp.Z).Length() > PortFar && PickSpot(focus) is { } h) { s.Home = s.Pos = h; s.Node.Visible = false; }
            Steer(s, dt, s.Home);
            Place(s, LocationWater.SurfaceY - s.Depth);
            if (Dbg && Engine.GetFramesDrawn() % 300 == 0 && GetViewport().GetCamera3D() is { } dc2)
                GD.Print($"[fish] dbg school at {s.Node.GlobalPosition} screen {dc2.UnprojectPosition(s.Node.GlobalPosition)} behind {dc2.IsPositionBehind(s.Node.GlobalPosition)} cam {dc2.GlobalPosition}");
        }
    }

    /// <summary>A random deep sea-bottom point, preferring ones within PortFar of the camera.</summary>
    Vector3? PickSpot(Vector3 focus)
    {
        if (Dbg && GetViewport().GetCamera3D() is { } dc)
        {
            var f = -dc.GlobalBasis.Z; f.Y = 0; f = f.Normalized();
            var want = dc.GlobalPosition + f * 14f;
            Vector3 bestD = deepSpots[0];
            foreach (var q in deepSpots) if (new Vector2(q.X - want.X, q.Z - want.Z).Length() < new Vector2(bestD.X - want.X, bestD.Z - want.Z).Length()) bestD = q;
            return new Vector3(bestD.X + (rng.Randf() - 0.5f) * 3f, 0, bestD.Z + (rng.Randf() - 0.5f) * 3f);
        }
        if (deepSpots == null || deepSpots.Count == 0) return null;
        Vector3 best = deepSpots[rng.RandiRange(0, deepSpots.Count - 1)];
        for (int t = 0; t < 40; t++)
        {
            var p = deepSpots[rng.RandiRange(0, deepSpots.Count - 1)];
            if (new Vector2(p.X - focus.X, p.Z - focus.Z).Length() < 45f) return new Vector3(p.X, 0, p.Z);
        }
        return new Vector3(best.X, 0, best.Z);
    }

    /// <summary>Unit-speed swimming with a slow random turn; a harbour school is pulled back to its home spot (it stays over deep water).</summary>
    void Steer(School s, float dt, Vector3? home)
    {
        s.Wander -= dt;
        if (s.Wander <= 0)
        {
            s.Wander = 2f + rng.Randf() * 4f;
            s.Vel = (s.Vel + new Vector3(rng.Randf() - 0.5f, 0, rng.Randf() - 0.5f) * 0.9f).Normalized();
        }
        if (home is { } h)
        {
            var back = new Vector3(h.X - s.Pos.X, 0, h.Z - s.Pos.Z);
            float d = back.Length();
            if (d > PortRadius * 0.5f) s.Vel = (s.Vel + back / d * dt * (d / PortRadius)).Normalized();
        }
        s.Pos += s.Vel * dt;
        s.Time += dt;
    }

    void Place(School s, float y)
    {
        // the original's sway: the school swings sideways and yaws with sin/cos(time / timeDivider)
        float heading = Mathf.Atan2(s.Vel.X, s.Vel.Z);
        float tt = s.Time / s.Divider;
        var side = new Vector3(Mathf.Cos(heading), 0, -Mathf.Sin(heading));
        var p = s.Pos + side * (s.Amp * Mathf.Sin(tt));
        s.Node.Position = new Vector3(p.X, y, p.Z);
        s.Node.Rotation = new Vector3(0, heading + Mathf.Pi + (s.Amp * (Mathf.Pi / 20f) / 0.1f) * Mathf.Cos(tt), 0);
        s.Node.Visible = true;
        foreach (var (f, off, ph, rate) in s.Fish)            // each fish weaves a little and wags (the model has no animation)
        {
            float w = s.Time * rate + ph;
            f.Position = off + new Vector3(Mathf.Sin(w * 0.23f) * 0.12f, Mathf.Sin(w * 0.17f) * 0.05f, Mathf.Sin(w * 0.11f) * 0.15f);
            f.Rotation = new Vector3(0, Mathf.Sin(w) * 0.22f, 0);
        }
    }
}
