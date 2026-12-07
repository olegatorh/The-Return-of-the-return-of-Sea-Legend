using System;
using System.Collections.Generic;
using Godot;

namespace SeaDogs;

/// <summary>The triangles of a location's static models in world space on a 4 m grid: the surfaces a character's shadow can fall on (the engine's SHADOW layer).</summary>
public sealed class ReceiverGrid
{
    const float Cell = 4f;
    readonly List<Vector3> v = new();
    readonly Dictionary<long, List<int>> cells = new();
    static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

    public int Count => v.Count / 3;
    /// <summary>All triangles, world space, 3 vertices each (RainRoof builds its map from them).</summary>
    public IReadOnlyList<Vector3> Tris => v;

    public void Add(MeshInstance3D mi)
    {
        if (mi.Mesh == null) return;
        var faces = mi.Mesh.GetFaces();
        var xf = mi.GlobalTransform;
        for (int i = 0; i + 2 < faces.Length; i += 3)
        {
            var a = xf * faces[i]; var b = xf * faces[i + 1]; var c = xf * faces[i + 2];
            int t = v.Count / 3;
            v.Add(a); v.Add(b); v.Add(c);
            int x0 = (int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) / Cell), x1 = (int)MathF.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) / Cell);
            int z0 = (int)MathF.Floor(Math.Min(a.Z, Math.Min(b.Z, c.Z)) / Cell), z1 = (int)MathF.Floor(Math.Max(a.Z, Math.Max(b.Z, c.Z)) / Cell);
            if ((x1 - x0 + 1) * (z1 - z0 + 1) > 64) continue;        // a huge sheet (sky, sea bottom): not a receiver
            for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    long k = Key(cx, cz);
                    if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<int>();
                    l.Add(t);
                }
        }
    }

    /// <summary>The triangles within <paramref name="r"/> metres (in x and z) of a point, each listed once.</summary>
    public void Query(Vector3 p, float r, List<int> result, HashSet<int> seen)
    {
        result.Clear(); seen.Clear();
        int x0 = (int)MathF.Floor((p.X - r) / Cell), x1 = (int)MathF.Floor((p.X + r) / Cell), z0 = (int)MathF.Floor((p.Z - r) / Cell), z1 = (int)MathF.Floor((p.Z + r) / Cell);
        for (int cx = x0; cx <= x1; cx++)
            for (int cz = z0; cz <= z1; cz++)
                if (cells.TryGetValue(Key(cx, cz), out var l))
                    foreach (var t in l) if (seen.Add(t)) result.Add(t);
    }

    public (Vector3 a, Vector3 b, Vector3 c) Tri(int t) => (v[t * 3], v[t * 3 + 1], v[t * 3 + 2]);
}

/// <summary>
/// The engine's "shadow" class (src/libs/shadow/shadow.cpp) for one character. Like the original: the silhouette of the model seen from the light is drawn into
/// a small texture (the engine: 128 x 128, blurred 3 x 3), then the location's polygons near the character that face the light are drawn with that texture
/// projected along the light (here a mesh rebuilt from the static models, with the projection in its UVs, exactly what the engine's AddPoly does). The light is
/// the weather sun, its slope limited to 0.6 downwards; the density is the script's Shadow.Density (0x60 of 255); the shadow fades between 8 and 16 m from the
/// camera and weakens to 0.2 while the body is not lit by the sun (ten rays from the body to the light, smoothed over a second).
/// </summary>
public sealed partial class CharShadow : Node3D
{
    public const uint CasterLayer = 1u << 19;       // silhouette copies of the meshes: drawn only by the shadow camera
    public const uint BodyLayer = 1u << 18;
    const int TexSize = 64;
    const float FarBlend = 16f;                     // shadow.cpp farBlend (nearBlend 8 is in the shader)
    const float Density = 96f / 255f;               // Shadow.Density.Foot / Head: argb(255, 96, 96, 64..96)
    const float Capture = 2.8f;                     // metres covered by the silhouette texture (the engine fits the object radius x 1.2)
    const int MaxVerts = 1024;                      // vbuff_size

    public static Func<ReceiverGrid?>? ReceiversOf;
    static readonly bool Debug = System.Environment.GetEnvironmentVariable("SEADOGS_SHADOWDEBUG") != null;
    static readonly bool Off = System.Environment.GetEnvironmentVariable("SEADOGS_NOSHADOW") != null;
    public static int Active, Polys;                // shadows drawn this frame / polygons they use (statistics)
    static ulong frameCounter;

    const string ShaderCode = @"
shader_type spatial;
render_mode unshaded, depth_draw_never, cull_disabled, blend_mix;
uniform sampler2D tex : filter_linear, repeat_disable;
uniform float density = 0.376;
varying float view_d;
void vertex() {
    vec4 v = VIEW_MATRIX * vec4(VERTEX, 1.0);
    v.xyz -= normalize(v.xyz) * 0.04;
    view_d = length(v.xyz);
    POSITION = PROJECTION_MATRIX * v;
}
void fragment() {
    float a = (UV.x < 0.0 || UV.x > 1.0 || UV.y < 0.0 || UV.y > 1.0) ? 0.0 : texture(tex, UV).a;
    ALBEDO = vec3(0.0);
    ALPHA = a * density * (1.0 - smoothstep(8.0, 16.0, view_d));
}";
    static Shader? shader;

    readonly CharacterView owner;
    readonly SubViewport vp;
    readonly Camera3D cam;
    readonly MeshInstance3D receivers;
    readonly ShaderMaterial mat;
    readonly ArrayMesh mesh = new();
    readonly List<int> tris = new();
    readonly HashSet<int> seen = new();
    float shading = 1f;
    int tick;
    Vector3 builtAt = new(1e9f, 0, 0), builtDir;
    bool hasSurface;

    public static CharShadow? Create(CharacterView owner, CharacterRig rig)
    {
        if (Off) return null;
        if (rig.MakeShadowCasters(CasterLayer, BodyLayer) == 0) return null;
        return new CharShadow(owner);
    }

    CharShadow(CharacterView owner)
    {
        this.owner = owner;
        Name = "CharShadow";
        TopLevel = true;
        vp = new SubViewport
        {
            Size = new Vector2I(TexSize, TexSize), TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            Msaa3D = System.Environment.GetEnvironmentVariable("SEADOGS_SHADOWMSAA") != null ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Disabled, GuiDisableInput = true,
        };
        cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = Capture, Near = 0.1f, Far = 12f, CullMask = CasterLayer, Environment = new Godot.Environment() };
        vp.AddChild(cam);
        AddChild(vp);
        shader ??= new Shader { Code = ShaderCode };
        mat = new ShaderMaterial { Shader = shader, RenderPriority = 10 };      // after the light pools (9): the lamp's light does not fill the shadow back in
        receivers = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, ExtraCullMargin = 100f, Name = "ShadowPolys" };
        AddChild(receivers);
    }

    public override void _Ready()
    {
        mat.SetShaderParameter("tex", vp.GetTexture());         // a viewport texture needs the viewport in the tree
        receivers.GlobalTransform = Transform3D.Identity;
    }

    public override void _Process(double delta)
    {
        if (frameCounter != Engine.GetProcessFrames()) { frameCounter = Engine.GetProcessFrames(); Active = 0; Polys = 0; }
        var camera = GetViewport().GetCamera3D();
        bool show = owner.Placed && owner.IsVisibleInTree() && camera != null && owner.Visible && !(SunShadows.Enabled && SunShadows.Strength > 0.25f);       // real sun shadows replace the blob
        receivers.Visible = show;
        if (!show) return;
        var feet = owner.GlobalPosition;
        var center = feet + new Vector3(0f, CharacterView.CharHeight * 0.5f, 0f);
        float dist = camera!.GlobalPosition.DistanceTo(center);
        if (dist > FarBlend + 1f) { receivers.Visible = false; return; }
        Active++;

        // the sun's ray, flattened no more than the engine allows: light_pos.y > -0.6 -> -0.6
        var l = -LocationLights.SunDir;
        if (l.Y > -0.6f) l.Y = -0.6f;
        l = l.Normalized();
        // port addition: at night next to a lamp the shadow is thrown by the lamp (away from it), not by the moon that the ceiling / the night hides
        float lampK = 0f;
        if (LampOn && tick % 6 == 0) PickVisibleLamp(center);
        var lamp = LampOn ? StrongestLamp(center, out lampK, hiddenLamps) : null;
        if (lamp == null) lampK = 0f;
        lampMix += ((lamp != null ? 1f : 0f) - lampMix) * Math.Min((float)delta * 4f, 1f);
        if (lamp != null) lampAt = lamp.Pos;
        if (lampMix > 0.01f)
        {
            var ll = center - lampAt;
            ll.Y = Math.Min(ll.Y, -0.45f * new Vector2(ll.X, ll.Z).Length());          // a lamp at the height of the body: the shadow still lies on the floor
            if (ll.LengthSquared() < 1e-4f) ll = Vector3.Down;
            l = l.Lerp(ll.Normalized(), lampMix).Normalized();
            if (l.LengthSquared() < 1e-4f) l = ll.Normalized();
            lampDens += (lampK - lampDens) * Math.Min((float)delta * 4f, 1f);
        }
        if (smoothL.LengthSquared() < 0.5f) smoothL = l;
        smoothL = smoothL.Lerp(l, Math.Min((float)delta * 6f, 1f)).Normalized();          // no jump when the nearest lamp changes
        l = smoothL;

        // the silhouette camera looks along the light: xc to the right, yc up in the picture, zc back to the light
        var zc = -l;
        var xc = Vector3.Up.Cross(zc);
        if (xc.LengthSquared() < 1e-6f) xc = Vector3.Right;
        xc = xc.Normalized();
        var yc = zc.Cross(xc).Normalized();
        cam.GlobalTransform = new Transform3D(new Basis(xc, yc, zc), center + zc * 5f);

        tick++;
        int interval = dist < 5f ? 1 : dist < 11f ? 2 : 3;
        if (tick % interval == 0) vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        if (tick % 6 == 0) { UpdateShading(feet, l, (float)delta * 6f); if (lampMix > 0.01f) UpdateLampShading(feet, (float)delta * 6f); }
        // the lamp's shadow: as dense as the lamp is strong here, only while the lamp sees the body; mixed with the sun's as the lamp fades in / out
        // a lamp the body does not fully see still leaves a faint shadow (0.25): the room round it is lit by that lamp
        float dens = Density * shading * (1f - lampMix) + LampDensity * (0.6f + 0.4f * lampDens) * (0.25f + 0.75f * lampSeen) * lampMix;
        mat.SetShaderParameter("density", Debug ? 1f : dens);
        if (ShadowLog && owner.IsPlayer && tick % 120 == 0)
            GD.Print($"[charshadow] lamp {(lamp != null ? lamp.Type.Name + " d=" + lamp.Pos.DistanceTo(center).ToString("0.0") : "-")} k={lampK:0.00} mix={lampMix:0.00} seen={lampSeen:0.00} sun={shading:0.00} dir={l.X:0.00},{l.Y:0.00},{l.Z:0.00} density={dens:0.00}");

        // the polygons that receive the shadow: rebuilt when the character or the light moved
        if (builtAt.DistanceSquaredTo(feet) > 0.0004f || builtDir.DistanceSquaredTo(l) > 1e-5f || !hasSurface)
        {
            builtAt = feet; builtDir = l;
            Rebuild(center, l, xc, yc, camera.GlobalPosition);
        }
        Polys += mesh.GetSurfaceCount() > 0 ? mesh.SurfaceGetArrayLen(0) / 3 : 0;
    }

    /// <summary>shadow.cpp AddPoly: polygons facing the light (the camera and the light on the same side of the plane, the object on the light's side), inside the projector box.</summary>
    void Rebuild(Vector3 center, Vector3 l, Vector3 xc, Vector3 yc, Vector3 camPos)
    {
        mesh.ClearSurfaces();
        hasSurface = true;
        var grid = ReceiversOf?.Invoke();
        if (grid == null) return;
        var lightPos = center - l * 100f;
        grid.Query(center, Capture * 0.5f + 2.4f, tris, seen);
        var verts = new List<Vector3>(256);
        var uvs = new List<Vector2>(256);
        float half = Capture * 0.5f;
        var p = new Vector3[3];
        var uv = new Vector2[3];
        foreach (int t in tris)
        {
            if (verts.Count + 3 > MaxVerts) break;
            var (a, b, c) = grid.Tri(t);
            var n = (b - a).Cross(c - a);
            if (n.LengthSquared() < 1e-12f) continue;
            n = n.Normalized();
            float d = n.Dot(a);
            float dc = n.Dot(camPos) - d, dl = n.Dot(lightPos) - d, d0 = n.Dot(center) - d;
            if (dc * dl < 0f) continue;                       // seen from behind
            if (d0 * dl < 0f) continue;                       // the object is under it: a roof, not a floor
            // the projector box: x and y of the light view within +-half, depth along the light not beyond 6 m
            p[0] = a; p[1] = b; p[2] = c;
            int outX0 = 0, outX1 = 0, outY0 = 0, outY1 = 0, far = 0;
            for (int i = 0; i < 3; i++)
            {
                var r = p[i] - center;
                float px = r.Dot(xc), py = r.Dot(yc), depth = r.Dot(l);
                uv[i] = new Vector2(px / Capture + 0.5f, 0.5f - py / Capture);
                if (px < -half) outX0++; else if (px > half) outX1++;
                if (py < -half) outY0++; else if (py > half) outY1++;
                if (depth > 6f) far++;
            }
            if (outX0 == 3 || outX1 == 3 || outY0 == 3 || outY1 == 3 || far == 3) continue;
            for (int i = 0; i < 3; i++) { verts.Add(p[i]); uvs.Add(uv[i]); }
        }
        if (verts.Count == 0) return;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    }

    // ---- the lamp's shadow (port addition; the original casts the shadow from the sun / moon only, and the port's light pools washed it out) ----
    static readonly bool ShadowLog = System.Environment.GetEnvironmentVariable("SEADOGS_SHADOWLOG") != null;
    static readonly bool LampOff =System.Environment.GetEnvironmentVariable("SEADOGS_NOLAMPSHADOW") != null;
    const float LampDensity = 0.55f;                // a lamp is the only light of its corner: a darker shadow than the sun's 96/255
    float lampMix, lampDens, lampSeen = 1f;
    Vector3 lampAt, smoothL;
    static bool LampOn => !LampOff && LocationLamps.Eased > 0.05f;

    /// <summary>The strongest burning lamp at the body (lights.ini attenuation x flicker x switch level), and its strength 0..1 there; null when none matters.</summary>
    static LocationLights.PointLight? StrongestLamp(Vector3 at, out float k, HashSet<LocationLights.PointLight>? skip = null)
    {
        LocationLights.PointLight? best = null; float bw = 0f;
        foreach (var lt in LocationLights.Lights)
        {
            var t = lt.Type;
            float g = lt.K * lt.Gain;
            if (g < 0.02f || (skip != null && skip.Contains(lt))) continue;
            float d = lt.Pos.DistanceTo(at);
            if (d > t.Range || d < 0.3f) continue;
            float w = (t.Color.R + t.Color.G + t.Color.B) / 3f * g / Math.Max(t.Att0 + d * t.Att1 + d * d * t.Att2, 0.05f);
            w *= 1f - Math.Clamp((d - 0.7f * t.Range) / (0.3f * t.Range), 0f, 1f);
            if (w > bw) { bw = w; best = lt; }
        }
        k = Math.Clamp(bw / 0.5f, 0f, 1f) * LocationLamps.Eased;
        return k > 0.08f ? best : null;
    }

    readonly HashSet<LocationLights.PointLight> hiddenLamps = new();

    /// <summary>The lamps the chest does not see (a hearth's fire deep in its fireplace, a lamp behind a wall) are passed over for the next strongest one that it
    /// sees (a tavern: the candle on the counter instead of the fire behind the chimney breast); when none is seen the strongest one stays.</summary>
    void PickVisibleLamp(Vector3 center)
    {
        hiddenLamps.Clear();
        var space = GetWorld3D()?.DirectSpaceState;
        if (space == null) return;
        var chest = center + new Vector3(0f, CharacterView.CharHeight * 0.2f, 0f);
        for (int i = 0; i < 4; i++)
        {
            var lt = StrongestLamp(center, out _, hiddenLamps);
            if (lt == null) break;
            var to = lt.Pos + (chest - lt.Pos).Normalized() * 0.5f;
            var q = PhysicsRayQueryParameters3D.Create(chest, to);
            q.HitBackFaces = false;
            if (space.IntersectRay(q).Count == 0) return;
            hiddenLamps.Add(lt);
        }
        hiddenLamps.Clear();
    }

    /// <summary>Rays from the body to the lamp: no shadow from a lamp behind a wall / a beam (the share of the body the lamp sees, smoothed).</summary>
    void UpdateLampShading(Vector3 feet, float dt)
    {
        var space = GetWorld3D()?.DirectSpaceState;
        if (space == null) return;
        float seen = 0f;
        for (int i = 0; i < 5; i++)
        {
            var from = feet + new Vector3(0f, CharacterView.CharHeight * (0.15f + 0.17f * i), 0f);
            var to = lampAt + (from - lampAt).Normalized() * 0.35f;                 // stop short of the lamp's own cage / bracket
            var q = PhysicsRayQueryParameters3D.Create(from, to);
            q.HitBackFaces = false;
            if (space.IntersectRay(q).Count == 0) seen += 0.2f;
        }
        lampSeen += Math.Clamp(seen - lampSeen, -dt, dt);
    }

    /// <summary>Ten rays from the body to the light: the part of the body in the sun; in the shade the shadow weakens to 0.2 (shading moves by one per second).</summary>
    void UpdateShading(Vector3 feet, Vector3 l, float dt)
    {
        var space = GetWorld3D()?.DirectSpaceState;
        if (space == null) return;
        float lit = 0f;
        for (int i = 0; i < 10; i++)
        {
            var from = feet + new Vector3(0f, CharacterView.CharHeight * 0.1f * i + 0.05f, 0f);
            var q = PhysicsRayQueryParameters3D.Create(from, from - l * 100f);
            q.HitBackFaces = false;                      // the walk patch lies a little under the drawn floor: its underside must not count
            if (space.IntersectRay(q).Count == 0) lit += 0.1f;
        }
        shading += (lit <= 0.5f ? -1f : 1f) * dt;
        shading = Math.Max(0.2f, Math.Max(lit, Math.Min(shading, 1f)));
    }
}
