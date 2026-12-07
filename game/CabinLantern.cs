using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using StormScript.Formats;
using MeshData = StormScript.Formats.GmFile.MeshData;

namespace SeaDogs;

/// <summary>
/// The original wall lantern of the captain's cabin (RESOURCE/MODELS/Locations/decks/Cap/cap_fn.gm: six brass lanterns of the cabin, each a body of 96 triangles
/// with its hook and a glass / candle part, texture fonar.tga). One lantern (the one on the +x wall) is cut out of the model once and used as a template by the mod
/// sea_lights: the hook end that goes into the wall is the origin, local +x points into the wall. The world is unshaded, so the body is tinted every frame
/// (<see cref="SetLevel"/>: the night of the world plus a little of its own flame) and the glass glows.
/// </summary>
public sealed class CabinLantern
{
    public Node3D Root = null!;
    public Vector3 FlameLocal;                         // the candle in the root's space
    StandardMaterial3D body = null!;
    ShaderMaterial glass = null!;
    StandardMaterial3D iron = null!;

    static bool loaded;
    static ArrayMesh? bodyMesh, glassMesh;
    static StandardMaterial3D? bodyProto;
    static Texture2D? glassTex;
    static Vector3 flameAt;
    static Shader? glassShader;
    public static float Height { get; private set; } = 0.67f;
    public static float HalfWidth { get; private set; } = 0.1f;          // from the hook (the axis of the lantern) to its wall side

    /// <summary>The template could be read from the game (false: the mod falls back to its own lantern).</summary>
    public static bool Available { get { Load(); return bodyMesh != null; } }

    /// <summary>A cabin lantern hung by its hook at <paramref name="hook"/> (parent space) from an iron bracket that reaches <paramref name="arm"/> metres to a wall in
    /// direction <paramref name="toWall"/> (horizontal): a plate on the wall, an arm, a short drop to the hook.</summary>
    public static CabinLantern? Build(Node3D parent, Vector3 hook, Vector3 toWall, float arm)
    {
        Load();
        if (bodyMesh == null || bodyProto == null) return null;
        var c = new CabinLantern();
        var dir = new Vector3(toWall.X, 0f, toWall.Z).Normalized();
        c.Root = new Node3D { Name = "CabinLantern", Position = hook, Rotation = new Vector3(0f, MathF.Atan2(-dir.Z, dir.X), 0f) };
        parent.AddChild(c.Root);
        c.body = (StandardMaterial3D)bodyProto.Duplicate();
        LeavePools(c.body);
        c.Root.AddChild(new MeshInstance3D { Mesh = bodyMesh, MaterialOverride = c.body, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "Body" });
        glassShader ??= new Shader { Code = GlassCode };
        c.glass = new ShaderMaterial { Shader = glassShader, RenderPriority = 11 };
        if (glassTex != null) c.glass.SetShaderParameter("tex", glassTex);
        if (glassMesh != null) c.Root.AddChild(new MeshInstance3D { Mesh = glassMesh, MaterialOverride = c.glass, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "Glass" });
        c.FlameLocal = flameAt;
        // the bracket (the cabin model has its own on the cabin walls; here it is made): local +x is the wall
        var iron = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.16f, 0.13f, 0.1f) };
        LeavePools(iron);
        c.iron = iron;
        void Box(Vector3 size, Vector3 at) => c.Root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = iron, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        const float T = 0.022f, Rise = 0.06f;
        Box(new Vector3(T, Rise + T, T), new Vector3(0f, Rise / 2f, 0f));                                   // the drop from the arm to the hook
        Box(new Vector3(arm + T, T, T * 1.2f), new Vector3(arm / 2f, Rise, 0f));                            // the arm
        Box(new Vector3(0.012f, 0.16f, 0.07f), new Vector3(arm, Rise - 0.03f, 0f));                         // the plate on the wall
        Box(new Vector3(T * 0.8f, T * 0.8f, T * 0.8f) + new Vector3(arm * 0.6f, 0f, 0f), new Vector3(arm * 0.7f, Rise - 0.07f, 0f));    // the brace under the arm
        return c;
    }

    /// <summary>Flame level <paramref name="k"/> (0 out .. 1 burning), world brightness <paramref name="world"/> (the night tint of the scene).</summary>
    public void SetLevel(float k, float world, float boost)
    {
        // the body is lit like the walls round it, with only a touch of its candle (as the cabin's own lanterns, cap_fn.gm, look in the game): a bright orange
        // body (world + 0.6 k) made the lantern glow like a toy on the dark deck
        body.AlbedoColor = new Color(world * (1f + 0.35f * k), world * (1f + 0.15f * k), world * (1f - 0.1f * k));
        iron.AlbedoColor = new Color(0.16f, 0.13f, 0.1f) * (world + 0.15f * k);
        glass.SetShaderParameter("level", k * boost);
        glass.SetShaderParameter("world", world);
    }

    /// <summary>The lantern writes the characters' stencil value: the light pools (IndoorLights.LeaveCharacters) skip it, so its own pool does not light it up bright orange.</summary>
    static void LeavePools(StandardMaterial3D m)
    {
        m.StencilMode = BaseMaterial3D.StencilModeEnum.Custom;
        m.StencilFlags = (int)BaseMaterial3D.StencilFlagsEnum.Write;
        m.StencilCompare = BaseMaterial3D.StencilCompareEnum.Always;
        m.StencilReference = CharShading.Stencil;
    }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            string f = GameAssets.Resource("MODELS\\Locations\\decks\\Cap\\cap_fn.gm");
            if (!File.Exists(f)) { GD.Print("[cabinlantern] model not found: " + f); return; }
            var g = GmFile.Parse(File.ReadAllBytes(f));
            // the parts of the lantern on the +x wall: the vertices within 0.5 m of the right-most body vertex (the model holds six lanterns, 3 m apart)
            var parts = new List<(MeshData m, int mat)>();
            foreach (var o in g.Objects) if (g.ExtractObject(o) is { } m) parts.Add((m, o.Material));
            if (parts.Count == 0) return;
            Vector3 P(MeshData m, int i) => new(m.Pos[i * 3], m.Pos[i * 3 + 1], -m.Pos[i * 3 + 2]);
            var main = parts.OrderByDescending(p => p.m.Index.Length).First();
            int nMain = main.m.Pos.Length / 3;
            var right = Enumerable.Range(0, nMain).Select(i => P(main.m, i)).OrderByDescending(v => v.X).First();
            bool Near(Vector3 v) => Math.Abs(v.X - right.X) < 0.5f && Math.Abs(v.Z - right.Z) < 0.5f && Math.Abs(v.Y - right.Y) < 1.0f;
            var bodyV = Enumerable.Range(0, nMain).Select(i => P(main.m, i)).Where(Near).ToList();
            // the hook: the top of the lantern on its wall side
            float top = bodyV.Max(v => v.Y), wallX = bodyV.Max(v => v.X);
            var centre = new Vector3((bodyV.Min(v => v.X) + wallX) / 2f, 0f, (bodyV.Min(v => v.Z) + bodyV.Max(v => v.Z)) / 2f);
            var origin = new Vector3(centre.X, top, centre.Z);                          // the top of the hook, on the axis of the lantern
            HalfWidth = wallX - centre.X;
            Height = top - bodyV.Min(v => v.Y);
            ArrayMesh? Cut(MeshData m)
            {
                int n = m.Pos.Length / 3;
                var map = new Dictionary<int, int>(); var vs = new List<Vector3>(); var ns = new List<Vector3>(); var uvs = new List<Vector2>(); var idx = new List<int>();
                for (int t = 0; t + 2 < m.Index.Length; t += 3)
                {
                    int a = m.Index[t], b = m.Index[t + 1], c = m.Index[t + 2];
                    if (!Near(P(m, a)) || !Near(P(m, b)) || !Near(P(m, c))) continue;
                    foreach (int i in new[] { a, b, c })
                    {
                        if (!map.TryGetValue(i, out int j))
                        {
                            j = vs.Count; map[i] = j;
                            vs.Add(P(m, i) - origin); ns.Add(new Vector3(m.Normal[i * 3], m.Normal[i * 3 + 1], -m.Normal[i * 3 + 2])); uvs.Add(new Vector2(m.Uv[i * 2], m.Uv[i * 2 + 1]));
                        }
                        idx.Add(j);
                    }
                }
                if (idx.Count == 0) return null;
                var arr = new Godot.Collections.Array(); arr.Resize((int)Mesh.ArrayType.Max);
                arr[(int)Mesh.ArrayType.Vertex] = vs.ToArray(); arr[(int)Mesh.ArrayType.Normal] = ns.ToArray(); arr[(int)Mesh.ArrayType.TexUV] = uvs.ToArray(); arr[(int)Mesh.ArrayType.Index] = idx.ToArray();
                var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
                return mesh;
            }
            bodyMesh = Cut(main.m);
            bodyProto = ModelFactory.MakeMaterial(g, main.mat, null, false);
            bodyProto.VertexColorUseAsAlbedo = false;
            var gl = parts.FirstOrDefault(p => !ReferenceEquals(p.m, main.m));
            if (gl.m != null)
            {
                glassMesh = Cut(gl.m);
                glassTex = ModelFactory.MakeMaterial(g, gl.mat, null, false).AlbedoTexture;
                var gv = Enumerable.Range(0, gl.m.Pos.Length / 3).Select(i => P(gl.m, i)).Where(Near).ToList();
                if (gv.Count > 0) flameAt = new Vector3(gv.Average(v => v.X), gv.Average(v => v.Y), gv.Average(v => v.Z)) - origin;
            }
            if (flameAt == Vector3.Zero) flameAt = new Vector3(centre.X - origin.X, -Height * 0.55f, 0f);
            GD.Print($"[cabinlantern] template from cap_fn.gm: {bodyMesh?.GetFaces().Length / 3} + {glassMesh?.GetFaces().Length / 3} triangles, height {Height:0.00} m, candle at {flameAt.ToString("0.00")}");
        }
        catch (Exception e) { GD.Print("[cabinlantern] " + e.Message); bodyMesh = null; }
    }

    const string GlassCode = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
stencil_mode write, compare_always, 64;
uniform sampler2D tex : source_color, filter_linear_mipmap;
uniform float level = 0.0;
uniform float world = 1.0;
void fragment() {
    vec3 t = texture(tex, UV).rgb;
    // candle light through the glass (fonar.tga, a pale beige texture that the cabin's light paints deep orange-red): amber, the pane shading kept, never white
    // linear colour: (1, 0.22, 0.06) shows as the deep orange of the cabin's lanterns (sRGB ~0.85, 0.4, 0.1); a milder tint showed pale peach
    vec3 c = t * vec3(1.0, 0.22, 0.06) * (world * 0.3 + level * 0.5);
    ALBEDO = c / max(1.0, max(c.r, max(c.g, c.b)));
}";
}
