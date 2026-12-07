using System;
using Godot;

namespace SeaDogs;

/// <summary>
/// A ship's lantern of the mod sea_lights: an iron cage (corner posts, bands, middle bars, plates, an arched roof and a ring) with glass panes and a candle inside,
/// hung on a bracket that is fixed to a wall or a bulwark (a staff along the wall and an arm over the lantern). The iron and the wax have procedural textures
/// (made once in code: rusty dark iron, wax), no downloaded assets. The world is unshaded, so the lantern is unshaded too and its parts are tinted every frame
/// (<see cref="SetLevel"/>): the iron gets the night tint of the world plus a little of its own flame, the glass and the flame glow.
/// </summary>
public sealed class LanternModel
{
    public Node3D Root = null!;
    public Vector3 FlameLocal;                         // the flame in the root's space (the light / halo sits there)
    StandardMaterial3D iron = null!, wax = null!;
    ShaderMaterial glass = null!, flame = null!;
    MeshInstance3D flameNode = null!;

    static Shader? glassShader, flameShader;
    static ImageTexture? ironTex, waxTex;
    static readonly Color IronColor = new(1f, 1f, 1f), WaxColor = new(0.95f, 0.86f, 0.62f);

    /// <summary>Height of the bracket arm above the lantern's centre (body height <paramref name="h"/>), as <see cref="Build"/> makes it.</summary>
    public static float ArmHeight(float h) => h * 0.3f + h * 0.04f + h * 0.5f * 0.32f + h * 0.075f * 2.2f;

    /// <summary>
    /// Builds a lantern of body height <paramref name="h"/> centred at <paramref name="pos"/> (parent space). <paramref name="toWall"/>: horizontal unit vector from the lantern to the
    /// wall it hangs from (zero: no bracket), <paramref name="arm"/> the distance to the wall, <paramref name="staffDown"/> how far the staff goes down the wall below the arm.
    /// </summary>
    public static LanternModel Build(Node3D parent, Vector3 pos, float h, Vector3 toWall, float arm, float staffDown, Color flameCol)
    {
        var m = new LanternModel();
        m.Make(parent, pos, h, toWall, arm, staffDown, flameCol);
        return m;
    }

    void Make(Node3D parent, Vector3 pos, float h, Vector3 toWall, float arm, float staffDown, Color flameCol)
    {
        glassShader ??= new Shader { Code = GlassCode };
        flameShader ??= new Shader { Code = FlameCode };
        iron = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = IronTexture(), Uv1Triplanar = true, Uv1Scale = new Vector3(6f, 6f, 6f) / Math.Max(h, 0.2f), AlbedoColor = IronColor * 0.4f };
        wax = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoTexture = WaxTexture(), AlbedoColor = WaxColor * 0.4f };
        glass = new ShaderMaterial { Shader = glassShader, RenderPriority = 11 };
        glass.SetShaderParameter("col", new Vector3(flameCol.R, flameCol.G, flameCol.B));
        flame = new ShaderMaterial { Shader = flameShader, RenderPriority = 12 };
        flame.SetShaderParameter("size", h * 0.3f);

        Root = new Node3D { Name = "Lantern", Position = pos };
        parent.AddChild(Root);
        float w = h * 0.5f, bh = h * 0.6f, t = h * 0.045f, b = h * 0.03f;
        float y0 = -bh / 2f, y1 = bh / 2f;
        MeshInstance3D Part(Mesh mesh, Material mat, Vector3 at, Node3D? under = null)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            (under ?? Root).AddChild(mi);
            return mi;
        }
        Box(new Vector3(w * 1.12f, h * 0.05f, w * 1.12f), new Vector3(0f, y0 - h * 0.025f, 0f));             // the bottom plate
        Box(new Vector3(w * 1.12f, h * 0.04f, w * 1.12f), new Vector3(0f, y1 + h * 0.02f, 0f));              // the top plate
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                Box(new Vector3(t, bh, t), new Vector3(sx * w / 2f, 0f, sz * w / 2f));                       // the corner posts
        for (int s = -1; s <= 1; s += 2)
        {
            Box(new Vector3(b, bh, b), new Vector3(s * w / 2f, 0f, 0f));                                     // the middle bars
            Box(new Vector3(b, bh, b), new Vector3(0f, 0f, s * w / 2f));
            foreach (float yb in new[] { -bh / 6f, bh / 6f })
            {
                Box(new Vector3(w, b, b), new Vector3(0f, yb, s * w / 2f));                                  // the bands
                Box(new Vector3(b, b, w), new Vector3(s * w / 2f, yb, 0f));
            }
        }
        float roofY = y1 + h * 0.04f, rise = w * 0.32f;
        Part(ArchRoof(w * 1.12f, w * 0.56f, rise), iron, new Vector3(0f, roofY, 0f));                         // the arched roof
        float ringR = h * 0.075f;
        Part(new TorusMesh { InnerRadius = ringR * 0.6f, OuterRadius = ringR, Rings = 12, RingSegments = 6 }, iron, new Vector3(0f, roofY + rise + ringR * 0.8f, 0f)).RotationDegrees = new Vector3(90f, 0f, 0f);
        Part(new BoxMesh { Size = new Vector3(w * 0.97f, bh * 0.98f, w * 0.97f) }, glass, Vector3.Zero);   // the glass panes
        float ch = bh * 0.42f;
        Part(new CylinderMesh { TopRadius = w * 0.13f, BottomRadius = w * 0.14f, Height = ch, RadialSegments = 10, Rings = 1 }, wax, new Vector3(0f, y0 + ch / 2f, 0f));     // the candle
        FlameLocal = new Vector3(0f, y0 + ch + h * 0.07f, 0f);
        flameNode = Part(new QuadMesh { Size = Vector2.One }, flame, FlameLocal);
        flameNode.ExtraCullMargin = 2f;

        // the bracket: a staff along the wall, an arm from its top over the lantern and a short hook down to the ring
        if (toWall.LengthSquared() > 0.01f && arm > 0.02f)
        {
            var dir = new Vector3(toWall.X, 0f, toWall.Z).Normalized();
            float armY = roofY + rise + ringR * 2.2f;
            var wallTop = new Vector3(dir.X * arm, armY, dir.Z * arm);
            Bar(new Vector3(0f, roofY + rise + ringR * 1.6f, 0f), new Vector3(0f, armY, 0f), b * 1.2f);      // the hook
            Bar(new Vector3(0f, armY, 0f), wallTop + dir * t * 0.5f, t * 1.1f);                             // the arm
            if (staffDown > 0.01f)                                                                          // the taffrail lantern: a staff along the rail and a strut
            {
                Bar(wallTop - new Vector3(0f, staffDown, 0f), wallTop + new Vector3(0f, t, 0f), t * 1.3f);  // the staff on the wall
                Bar(wallTop - new Vector3(0f, Math.Min(staffDown, arm) * 0.8f, 0f), new Vector3(dir.X * arm * 0.35f, armY, dir.Z * arm * 0.35f), b * 1.1f);   // the strut
                Box(new Vector3(t * 0.6f, h * 0.22f, h * 0.16f), wallTop - new Vector3(0f, staffDown * 0.5f, 0f), dir);                                          // the plate on the wall
            }
            else Box(new Vector3(t * 0.6f, h * 0.2f, h * 0.14f), wallTop, dir);                                // a mast lantern: only a plate on the mast, no staff
        }

        void Box(Vector3 size, Vector3 at, Vector3? face = null)
        {
            var mi = Part(new BoxMesh { Size = size }, iron, at);
            if (face is { } f && f.LengthSquared() > 0.01f) mi.Rotation = new Vector3(0f, MathF.Atan2(-f.Z, f.X), 0f);
        }
        void Bar(Vector3 a, Vector3 c, float th)
        {
            var d = c - a; float len = d.Length();
            if (len < 1e-4f) return;
            var mi = Part(new BoxMesh { Size = new Vector3(th, len, th) }, iron, (a + c) / 2f);
            var up = d / len;
            var side = Math.Abs(up.Dot(Vector3.Forward)) > 0.95f ? Vector3.Right : Vector3.Forward;
            var x = up.Cross(side).Normalized(); var z = x.Cross(up).Normalized();
            mi.Basis = new Basis(x, up, z);
        }
    }

    /// <summary>The lantern at flame level <paramref name="k"/> (0 out .. 1 burning, flicker included) in a world of brightness <paramref name="world"/> (the night tint of the scene).</summary>
    public void SetLevel(float k, float world, float boost)
    {
        bool on = k > 0.01f;
        flameNode.Visible = on;
        flame.SetShaderParameter("level", k * boost);
        glass.SetShaderParameter("level", k * boost);
        var warm = new Color(1f, 0.62f, 0.3f) * (0.22f * k);
        iron.AlbedoColor = new Color(IronColor.R * world + warm.R, IronColor.G * world + warm.G, IronColor.B * world + warm.B);
        wax.AlbedoColor = new Color(WaxColor.R * (world + 0.85f * k), WaxColor.G * (world + 0.75f * k), WaxColor.B * (world + 0.55f * k));
    }

    /// <summary>A half cylinder roof (axis along x) of length <paramref name="len"/>, half width <paramref name="r"/> and height <paramref name="rise"/>, with its end caps.</summary>
    static ArrayMesh ArchRoof(float len, float r, float rise)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int N = 10;
        for (int i = 0; i < N; i++)
        {
            float a0 = MathF.PI * i / N, a1 = MathF.PI * (i + 1) / N;
            var p0 = new Vector3(0f, MathF.Sin(a0) * rise, MathF.Cos(a0) * r); var p1 = new Vector3(0f, MathF.Sin(a1) * rise, MathF.Cos(a1) * r);
            var hx = new Vector3(len / 2f, 0f, 0f);
            Quad(st, p0 - hx, p0 + hx, p1 + hx, p1 - hx, (float)i / N, (float)(i + 1) / N);
            foreach (float sx in new[] { -1f, 1f })
            {
                var c = new Vector3(sx * len / 2f, 0f, 0f);
                st.SetUV(new Vector2(0.5f, 0f)); st.AddVertex(c);
                st.SetUV(new Vector2(p0.Z / r * 0.5f + 0.5f, p0.Y / rise)); st.AddVertex(c + p0);
                st.SetUV(new Vector2(p1.Z / r * 0.5f + 0.5f, p1.Y / rise)); st.AddVertex(c + p1);
            }
        }
        st.GenerateNormals();
        return st.Commit();
    }

    static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1)
    {
        st.SetUV(new Vector2(u0, 0f)); st.AddVertex(a); st.SetUV(new Vector2(u0, 1f)); st.AddVertex(b); st.SetUV(new Vector2(u1, 1f)); st.AddVertex(c);
        st.SetUV(new Vector2(u0, 0f)); st.AddVertex(a); st.SetUV(new Vector2(u1, 1f)); st.AddVertex(c); st.SetUV(new Vector2(u1, 0f)); st.AddVertex(d);
    }

    /// <summary>Dark forged iron with rust patches and pitting (seamless noise, 128 x 128, made once).</summary>
    static ImageTexture IronTexture()
    {
        if (ironTex != null) return ironTex;
        var n1 = new FastNoiseLite { Seed = 11, Frequency = 0.06f, FractalOctaves = 4 };
        var n2 = new FastNoiseLite { Seed = 29, Frequency = 0.025f, FractalOctaves = 3 };
        var n3 = new FastNoiseLite { Seed = 5, Frequency = 0.35f, NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular };
        const int N = 128;
        var img = Image.CreateEmpty(N, N, false, Image.Format.Rgb8);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float a = Seam(n1, x, y, N) * 0.5f + 0.5f, r = Seam(n2, x, y, N) * 0.5f + 0.5f, p = Seam(n3, x, y, N);
                var baseC = new Color(0.20f, 0.20f, 0.21f) * (0.75f + 0.5f * a);
                float rust = Math.Clamp((r - 0.55f) * 4f, 0f, 1f);
                var c = baseC.Lerp(new Color(0.40f, 0.21f, 0.09f) * (0.8f + 0.4f * a), rust * 0.85f);
                if (p > 0.55f) c *= 0.7f;                                                    // pitting
                img.SetPixel(x, y, c);
            }
        img.GenerateMipmaps();
        return ironTex = ImageTexture.CreateFromImage(img);
    }

    /// <summary>Wax: warm cream with soft vertical drips.</summary>
    static ImageTexture WaxTexture()
    {
        if (waxTex != null) return waxTex;
        var n = new FastNoiseLite { Seed = 3, Frequency = 0.08f };
        const int N = 64;
        var img = Image.CreateEmpty(N, N, false, Image.Format.Rgb8);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float v = n.GetNoise2D(x * 3f, y * 0.4f) * 0.5f + 0.5f;
                img.SetPixel(x, y, new Color(1f, 1f, 1f) * (0.82f + 0.18f * v));
            }
        img.GenerateMipmaps();
        return waxTex = ImageTexture.CreateFromImage(img);
    }

    /// <summary>Seamless 2-D noise: four samples blended across the tile edges.</summary>
    static float Seam(FastNoiseLite n, int x, int y, int N)
    {
        float u = (float)x / N, v = (float)y / N;
        float a = n.GetNoise2D(x, y), b = n.GetNoise2D(x - N, y), c = n.GetNoise2D(x, y - N), d = n.GetNoise2D(x - N, y - N);
        return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
    }

    const string GlassCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, fog_disabled;
uniform vec3 col = vec3(1.0, 0.7, 0.36);
uniform float level = 0.0;
void fragment() {
    // lit glass: brightest in the middle of a pane, a little smoky at its edges
    vec2 e = abs(UV - 0.5) * 2.0;
    float g = 0.55 + 0.45 * (1.0 - max(e.x, e.y));
    vec3 c = vec3(1.0, 0.55, 0.12) * g * 0.75 * level;                      // warm yellow candle light, never past white
    ALBEDO = c / max(1.0, max(c.r, max(c.g, c.b)));
}";

    const string FlameCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, fog_disabled, cull_disabled;
uniform float size = 0.1;
uniform float level = 0.0;
void vertex() {
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    VERTEX *= size;
}
void fragment() {
    // a candle flame: a teardrop, white-yellow core, orange edge
    vec2 p = UV * 2.0 - 1.0;
    p.y = -p.y;
    float w = mix(0.42, 0.05, clamp((p.y + 0.6) / 1.5, 0.0, 1.0));
    float d = length(vec2(p.x / max(w, 0.02), (p.y + 0.25) * 0.75));
    float body = smoothstep(1.0, 0.55, d);
    float core = smoothstep(0.6, 0.0, d);
    vec3 c = mix(vec3(1.0, 0.45, 0.1), vec3(1.0, 0.95, 0.75), core);
    ALBEDO = c * (body * 1.4 + core * 1.2) * level;
}";
}
