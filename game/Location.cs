using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using StormScript.Formats;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The engine's "location" class: static models of a location, its locators (labels of the loaded models), patches.
/// Coordinates stay in Direct3D space for the script (locator attributes); only rendering converts (z is negated).
/// </summary>
public partial class LocationView : Node3D
{
    readonly Interp it;
    public readonly Entity Ent;
    string modelsPath = "", texturesPath = "", lightPath = "", shadowPath = "";
    GmFile? lastModel;
    Node3D? lastNode;
    readonly Dictionary<string, Dictionary<string, GmFile.Label>> locators = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, float> groupRadius = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string, string), float> locRadius = new();
    Aabb bounds;
    bool hasBounds;
    public FlyCam? Cam;
    public PtcFile? Patch;
    static readonly HashSet<string> warned = new();

    readonly List<(Node3D node, Vector3 speed)> spinners = new();
    readonly List<(List<StandardMaterial3D> mats, Vector2 speed)> sliders = new();
    float animTime;
    SunShadows? sunShadows;

    public LocationView(Interp it, Entity ent) { this.it = it; Ent = ent; Name = "Location"; LocationWater.SurfaceY = 0f; LandFlags.EnsureEntity(it); }

    /// <summary>Interiors have no weather (loc.environment.weather != "true"): the characters get an indoor ambient.</summary>
    public bool Indoor => Ent.Root.Find("environment.weather", false)?.Value != "true";

    public override void _ExitTree() => LocationLights.RemoveOwned(this);

    static List<StandardMaterial3D> ModelMaterials(Node3D n)
    {
        var r = new List<StandardMaterial3D>();
        foreach (var c in n.GetChildren())
            if (c is MeshInstance3D { Mesh: { } mesh })
                for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                    if (mesh.SurfaceGetMaterial(i) is StandardMaterial3D m && !r.Contains(m)) r.Add(m);
        return r;
    }

    /// <summary>Animated models: rotating parts (MODEL_SET_ROT) and sliding textures of water falls and rivers (MODEL_SET_UVS).</summary>
    public override void _Process(double delta)
    {
        float dt = (float)delta;
        animTime += dt;
        if (grassLog > 0f && (grassLog -= dt) <= 0f) GD.Print($"[grass] state location={Ent.Root.Get("id")?.Value} blades={grass?.BladeCount ?? 0} total={GrassView.Blades} indoor={Indoor}");
        LandFlags.Tick(it);
        LocationLamps.Tick(this, it, dt);
        TickAutoGrass();
        IndoorLights.Tick(this, it, dt);
        NightGlow.Tick(this, dt);
        BoardingLights.Tick(this, it, dt);
        foreach (var (node, sp) in spinners) node.Rotation += sp * dt;
        foreach (var (mats, sp) in sliders)
        {
            var off = new Vector3((sp.X * animTime) % 1f, (sp.Y * animTime) % 1f, 0);
            foreach (var m in mats) m.Uv1Offset = off;
        }
    }

    static void Warn(string s) { if (warned.Add(s)) GD.Print("[location] not implemented: " + s); }

    string ModelFile(string name, string ext) => GameAssets.Resource("MODELS\\" + modelsPath.TrimEnd((char)92) + "\\" + name + ext);

    public V OnMessage(string fmt, V[] d)
    {
        int msg = d.Length > 0 ? Conv.ToInt(d[0]) : 0;
        string S(int i) => i < d.Length ? Conv.ToStr(d[i]) : "";
        switch (msg)
        {
            case 30140: modelsPath = S(1); return V.Int(1);
            case 30141: texturesPath = S(1); return V.Int(1);
            case 30142: lightPath = S(1).Trim((char)92, '/'); return V.Int(1);
            case 30143: shadowPath = S(1); return V.Int(1);
            case 30100: return V.Int(AddModel(S(1)) ? 1 : 0);                    // ADD_MODEL "lssl"
            case 30101:                                                          // GET_MODEL "le": the last added model as an object (the loader hands it to the Flag class)
                if (lastNode == null || lastModel == null || d.Length < 2 || d[1].Attr is not { } mref) return V.Int(0);
                it.CreateEntity(mref, "locmodel");
                if (mref.Entity != null) LandFlags.Register(mref.Entity, lastNode, lastModel);
                return V.Int(1);
            case 30110: PlaceLastModel(S(1), S(2)); return V.Int(1);             // MODEL_SET_POS
            case 30111:                                                          // MODEL_SET_ROT "lfff": spin speed (rad/s) around the model's own axes
                if (lastNode == null) return V.Int(0);
                // D3D -> Godot mirrors z: rotations about x and y change sign
                spinners.Add((lastNode, new Vector3(-Conv.ToFloat(d[1]), -Conv.ToFloat(d[2]), Conv.ToFloat(d[3]))));
                GD.Print($"[location] {lastNode.Name}: rotates {spinners[^1].speed} rad/s");
                return V.Int(1);
            case 30112:                                                          // MODEL_SET_UVS "lffff": texture slide speed u0,v0 (stage 0), u1,v1 (stage 1)
            {
                if (lastNode == null) return V.Int(0);
                var sp = new Vector2(Conv.ToFloat(d[1]), Conv.ToFloat(d[2]));
                // only the first texture stage is drawn: the second stage's slide (sea-bottom caustics, light rays) has nothing to move here
                if (sp != Vector2.Zero) sliders.Add((ModelMaterials(lastNode), sp));
                GD.Print($"[location] {lastNode.Name}: uv slide {sp} (stage 1: {Conv.ToFloat(d[3])}, {Conv.ToFloat(d[4])})");
                return V.Int(1);
            }
            case 30113: case 30114: return V.Int(1);                             // MODEL_LAMPS (unused by the scripts: commented out), MODEL_REFLECTION
            case 30120:                                                          // SET_CHRS_PATCH: walkable surface
                try { Patch = PtcFile.Parse(File.ReadAllBytes(ModelFile(S(1), ".ptc"))); GD.Print($"[location] patch {S(1)}: {Patch.Tris.Length} triangles"); return V.Int(1); }
                catch (Exception e) { GD.PrintErr($"[location] patch {S(1)}: {e.Message}"); return V.Int(0); }
            case 30121: return V.Int(1);
            case 30123: return V.Int(LoadGrass(S(1), S(2)) ? 1 : 0);                    // SET_GRS_PATCH "lss": the grass density map (*.grs) and its texture
            case 30122: return V.Int(LoadJumpPatch(S(1)) ? 1 : 0);                       // SET_JMP_PATCH
            case 30125: groupRadius[S(1)] = Conv.ToFloat(d[2]); return V.Int(1);
            case 30126: locRadius[(S(1).ToLowerInvariant(), S(2).ToLowerInvariant())] = Conv.ToFloat(d[3]); return V.Int(1);
            case 30128:                                                          // ADD_LIGHT "lsfff": light type (lights.ini), position
                return V.Int(LocationLights.Add(this, S(1), Conv.ToFloat(d[2]), Conv.ToFloat(d[3]), Conv.ToFloat(d[4])) ? 1 : 0);
            case 30130: UpdateLocators(); return V.Int(1);
            case 30152:                                                          // SETCHRPOSITIONS: remember where everybody stands (for a save)
            {
                var store = Ent.Root.GetOrCreate("chrpos");
                foreach (var cv in CharacterView.All.Values)
                    if (cv.Placed && cv.Ent.Root.Get("index")?.Value is { } idx) store.GetOrCreate("c" + idx).Value = cv.PositionText();
                return V.Int(1);
            }
            case 30153:                                                          // TLPCHRPOSITIONS: put everybody back (after a load)
            {
                var store = Ent.Root.Get("chrpos");
                if (store != null)
                    foreach (var cv in CharacterView.All.Values)
                        if (cv.Ent.Root.Get("index")?.Value is { } idx && store.Get("c" + idx)?.Value is { } pos) cv.RestorePosition(pos);
                return V.Int(1);
            }
            case 30154: Ent.Root.Remove("chrpos"); return V.Int(1);              // CLRCHRPOSITIONS
            case 30150: case 30151: return V.Int(1);
            case 30155: return V.Int(ExMessage(d));                              // EX_MSG ("AddFlys", "AddEagle", ...)
        }
        Warn($"message {msg} ({fmt})");
        return V.Int(0);
    }

    /// <summary>The jump patch (Location::LoadJumpPatch): a model, never drawn, whose triangles mark the places where the hero may step off a ledge (Character::TestJump).</summary>
    public TriSoup? JumpPatch;

    bool LoadJumpPatch(string name)
    {
        string file = ModelFile(name, ".gm");
        if (!File.Exists(file)) return false;
        try
        {
            var g = GmFile.Parse(File.ReadAllBytes(file));
            var soup = new TriSoup();
            foreach (var o in g.Objects)
                if (g.ExtractObject(o) is { } m) soup.Add(m.Pos, m.Index);
            JumpPatch = soup;
            GD.Print($"[location] jump patch {name}: {soup.Count} triangles, {soup.BoundsText}");
            if (System.Environment.GetEnvironmentVariable("SEADOGS_JUMPLOG") != null && Patch != null) CharacterView.ScanLedges(Patch, soup);
            return true;
        }
        catch (Exception e) { GD.PrintErr($"[location] jump patch {name}: {e.Message}"); return false; }
    }

    GrassView? grass;
    float grassLog = 1.5f;
    bool LoadGrass(string name, string tex)
    {
        grass?.QueueFree(); grass = null;
        if (name.Length == 0) return true;
        var g = new GrassView(it);
        if (!g.Load(ModelFile(name, ".grs"), tex)) { g.Free(); return false; }
        AddChild(g); grass = g;
        if (autoGrass != null) { autoGrass.QueueFree(); autoGrass = null; autoGrassWait = 2; }       // rebuilt around the level's grass
        return true;
    }

    // AutoGrass: real blades on the green ground of the outdoor models, built a couple of frames after the last model (the level grass is known by then)
    GrassView? autoGrass;
    readonly List<Node3D> autoGrassModels = new();
    int autoGrassWait = -1;
    void TickAutoGrass()
    {
        if (autoGrassWait < 0 || --autoGrassWait > 0) return;
        autoGrassWait = -1;
        autoGrassModels.RemoveAll(m => !IsInstanceValid(m) || !m.IsInsideTree());
        autoGrass?.QueueFree(); autoGrass = null;
        if (autoGrassModels.Count == 0 || Indoor) return;
        autoGrass = AutoGrass.Build(it, autoGrassModels, grass, null);
        if (autoGrass != null) AddChild(autoGrass);
    }

    LocAnimals? animals;
    LocAnimals Animals() => animals ??= AddAndReturn(new LocAnimals(Patch, () => CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer && c.Placed)?.Position));
    LocAnimals AddAndReturn(LocAnimals a) { AddChild(a); return a; }

    /// <summary>MSG_LOCATION_EX_MSG 30155: sub-commands by name (location.cpp). Returns what the script sees (1 = done).</summary>
    int ExMessage(V[] d)
    {
        string cmd = d.Length > 1 ? Conv.ToStr(d[1]) : "";
        float F(int i) => i < d.Length ? Conv.ToFloat(d[i]) : 0f;
        switch (cmd.ToLowerInvariant())
        {
            case "getpatchmiddlepos":                                             // "lseee": out x, y, z of the middle of the walking patch
            {
                var m = LocAnimals.PatchMiddle(Patch);
                if (d.Length >= 5) { it.WriteRef(d[2], V.Float(m.X)); it.WriteRef(d[3], V.Float(m.Y)); it.WriteRef(d[4], V.Float(m.Z)); }
                return 1;
            }
            case "addrats": Animals().AddRats(d.Length > 2 ? Conv.ToInt(d[2]) : 1); return 1;
            case "addlizards": Animals().AddLizards(); return 1;
            case "addeagle": Animals().AddEagle(); return 1;
            case "addflys": Animals().AddFlys(F(2), F(3), F(4)); return 1;
            case "delflys": animals?.DelFlys(); return 1;
            case "setgrassparams": grass?.SetParams(F(2), F(3), F(4), F(5), F(6), F(7)); return 1;
        }
        return 0;
    }

    bool AddModel(string name)
    {
        string file = ModelFile(name, ".gm");
        if (!File.Exists(file)) { GD.PrintErr("[location] model not found: " + file); return false; }
        long tModel = System.Diagnostics.Stopwatch.GetTimestamp(); double texBefore = GameAssets.DecodeMs;
        GmFile g;
        try { g = GmFile.Parse(File.ReadAllBytes(file)); }
        catch (Exception e) { GD.PrintErr($"[location] {name}: {e.Message}"); return false; }

        Color[]? cols = null;
        if (lightPath.Length > 0)
        {
            string colFile = ModelFile(name + "_" + lightPath, ".col");
            if (File.Exists(colFile))
            {
                var b = File.ReadAllBytes(colFile);
                cols = new Color[b.Length / 4];
                // outdoors in the evening / at night the baked light loses its hue (the pink-lilac of the evening sets mixed with the warm lamps into a grey-lilac look): the colour of the night comes from NightGrade alone
                float dsat = Indoor || NightGrade.Off || !lightPath.StartsWith("evening", StringComparison.OrdinalIgnoreCase) ? 0f : NightGrade.NightAmount(LocationLamps.Hour(it)) * 0.7f;      // only the pink evening sets: the night1 set keeps its own (neutral, warm round the lamps) baked light
                for (int i = 0; i < cols.Length; i++)
                {
                    var c0 = new Color(b[i * 4 + 2] / 255f, b[i * 4 + 1] / 255f, b[i * 4] / 255f);
                    if (dsat > 0f) { float lm = 0.299f * c0.R + 0.587f * c0.G + 0.114f * c0.B; c0 = c0.Lerp(new Color(lm, lm, lm), dsat); }
                    cols[i] = c0;
                }
            }
        }
        GD.Print($"[location] model {name}: {g.Objects.Count} objects, {g.Labels.Count} labels, {g.TotalVertices} vertices, light={(cols != null)}");
        GD.Print($"[location] paths: textures='{texturesPath}' light='{lightPath}' shadow='{shadowPath}'");
        var node = ModelFactory.Build(g, name, texturesPath, cols, shadowPath.Length > 0 ? "lighting" + (char)92 + shadowPath.Trim((char)92) + (char)92 + modelsPath.Trim((char)92) : null);
        if (GameAssets.Prof) GD.Print($"[load] model {name}: {(System.Diagnostics.Stopwatch.GetTimestamp() - tModel) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms (textures {GameAssets.DecodeMs - texBefore:0} ms; textures so far {GameAssets.DecodeCount}, {GameAssets.DecodeMs:0} ms)");
        // "<model>_fl": the light cones of a lighthouse (models.night.light, texture mayak_light.tga: orange fading to black). The engine draws them blended; as opaque
        // geometry the black ends of the cones were solid dark wedges. Additive, unlit, no depth write, both faces
        if (name.EndsWith("_fl", StringComparison.OrdinalIgnoreCase) && System.Environment.GetEnvironmentVariable("SEADOGS_NOFLARE") == null)
            foreach (var c in node.GetChildren())
                if (c is MeshInstance3D { Mesh: { } fm } fmi)
                    for (int si = 0; si < fm.GetSurfaceCount(); si++)
                    {
                        var old = fm.SurfaceGetMaterial(si) as BaseMaterial3D;
                        fmi.SetSurfaceOverrideMaterial(si, new StandardMaterial3D
                        {
                            AlbedoTexture = old?.AlbedoTexture, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, DisableReceiveShadows = true,
                            AlbedoColor = new Color(1f, 1f, 1f, 0.8f),
                        });
                        fmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    }
        bool foamModel = IsFoamModel(name);
        if (foamModel) LocationWater.PrepareSeabed(node);   // shore/sea-bottom mesh under the sea: feeds the water shader's depth (colour, shore foam)
        // the "<model>_l" file only carries the locator labels; its stub geometry (one triangle with the "govno.tga" placeholder texture) is never drawn
        if (name.EndsWith("_l", StringComparison.OrdinalIgnoreCase) && System.Environment.GetEnvironmentVariable("SEADOGS_SHOWLOC") == null) node.Visible = false;
        if (System.Environment.GetEnvironmentVariable("SEADOGS_WATERDBG") == "1")
            foreach (var c in node.GetChildren())
                if (c is MeshInstance3D dm && dm.Mesh != null) GD.Print($"[mesh] {name}/{dm.Name}: aabb y {dm.Mesh.GetAabb().Position.Y:0.00}..{dm.Mesh.GetAabb().End.Y:0.00} x {dm.Mesh.GetAabb().Position.X:0.0}..{dm.Mesh.GetAabb().End.X:0.0} z {dm.Mesh.GetAabb().Position.Z:0.0}..{dm.Mesh.GetAabb().End.Z:0.0}");
        if (SunShadows.Enabled)
        {
            if (sunShadows == null) { sunShadows = new SunShadows(this); AddChild(sunShadows); }      // indoors too: its WorldEnvironment brings the ambient light the shaded characters need
            if (!Indoor) SunShadows.Prepare(node, name, foamModel);
        }
        NightGlow.Prepare(this, node, name);
        AddChild(node);
        // collision for the follow camera (it must not look through walls): triangle meshes of the visible parts, no characters
        if (node.Visible && !foamModel && !name.EndsWith("_l", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var c in node.GetChildren())
                if (c is MeshInstance3D { Visible: true } mi && mi.Mesh != null && mi.Mesh.GetSurfaceCount() > 0) mi.CreateTrimeshCollision();
            shadowModels.Add(node); receivers = null;
            if (AutoGrass.Enabled && !Indoor && !name.StartsWith("plan_", StringComparison.OrdinalIgnoreCase)) { autoGrassModels.Add(node); autoGrassWait = 2; }
        }
        lastModel = g;
        lastNode = node;

        foreach (var l in g.Labels)
        {
            if (!locators.TryGetValue(l.Group, out var grp)) locators[l.Group] = grp = new(StringComparer.OrdinalIgnoreCase);
            grp[l.Name] = l;
        }
        var bb = ModelFactory.Bounds(node);
        if (bb.Size != Vector3.Zero) { bounds = hasBounds ? bounds.Merge(bb) : bb; hasBounds = true; }
        return true;
    }

    /// <summary>models.always.sb = "..._sb" with .foam = "1": the sea-bottom mesh of a harbour, drawn by the engine under the transparent sea - hidden here (our sea is opaque).</summary>
    bool IsFoamModel(string name)
    {
        var models = Ent.Root.Find("models", false);
        if (models == null) return false;
        foreach (var grp in new[] { "always", "day", "night", "back" })
        {
            var g = models.Find(grp, false);
            if (g == null) continue;
            for (int i = 0; i < g.Count; i++)
                if (g.ChildAt(i) is { } n && string.Equals(n.Value, name, StringComparison.OrdinalIgnoreCase) && n.Find("foam", false)?.Value == "1" && n.Name.Equals("sb", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public IEnumerable<GmFile.Label> LocatorsOfGroup(string group)
        => locators.TryGetValue(group, out var g) ? g.Values : Enumerable.Empty<GmFile.Label>();

    public GmFile.Label? FindLocator(string group, string name)
        => locators.TryGetValue(group, out var g) && g.TryGetValue(name, out var l) ? l : null;

    void PlaceLastModel(string group, string name)
    {
        if (lastNode == null || !locators.TryGetValue(group, out var grp) || !grp.TryGetValue(name, out var l)) return;
        lastNode.Position = new Vector3(l.X, l.Y, -l.Z);
        receivers = null;
    }

    readonly List<Node3D> shadowModels = new();
    ReceiverGrid? receivers;

    /// <summary>The static models as a triangle grid: where the characters' shadows may fall (built on first use, again after a model was added or moved).</summary>
    public ReceiverGrid Receivers()
    {
        if (receivers != null) return receivers;
        receivers = new ReceiverGrid();
        foreach (var n in shadowModels)
            foreach (var c in n.GetChildren())
                if (c is MeshInstance3D { Visible: true } mi && mi.IsInsideTree()) receivers.Add(mi);
        GD.Print($"[shadow] receiver grid: {receivers.Count} triangles of {shadowModels.Count} models");
        return receivers;
    }

    /// <summary>Copies all locators into the location's attributes: locators.group.name.{radius,x,y,z,vx,vy,vz}.</summary>
    void UpdateLocators()
    {
        var root = Ent.Root;
        root.Remove("locators");
        var loc = root.GetOrCreate("locators");
        string F(float v) => Conv.ToStr(V.Float(v));
        foreach (var (gname, grp) in locators)
        {
            var g = loc.GetOrCreate(gname);
            float gr = groupRadius.TryGetValue(gname, out var r0) ? r0 : 1f;
            foreach (var (lname, l) in grp)
            {
                var n = g.GetOrCreate(lname);
                float r = locRadius.TryGetValue((gname.ToLowerInvariant(), lname.ToLowerInvariant()), out var r1) ? r1 : gr;
                n.GetOrCreate("radius").Value = F(r);
                n.GetOrCreate("x").Value = F(l.M[12]);
                n.GetOrCreate("y").Value = F(l.M[13]);
                n.GetOrCreate("z").Value = F(l.M[14]);
                foreach (var (an, o) in new[] { ("vx", 0), ("vy", 4), ("vz", 8) })
                {
                    var v = n.GetOrCreate(an);
                    v.GetOrCreate("x").Value = F(l.M[o]);
                    v.GetOrCreate("y").Value = F(l.M[o + 1]);
                    v.GetOrCreate("z").Value = F(l.M[o + 2]);
                }
            }
        }
        GD.Print($"[location] {locators.Sum(g => g.Value.Count)} locators in {locators.Count} groups");
        FitCamera();
    }

    void FitCamera()
    {
        if (!hasBounds || Cam != null) return;
        Cam = new FlyCam { Name = "FlyCam", Far = 5000, Near = 0.05f, CullMask = 0xFFFFFu & ~CharShadow.CasterLayer };      // the silhouette twins of the characters belong to the shadow cameras
        AddChild(Cam);
        var c = bounds.GetCenter();
        float dist = Math.Max(bounds.Size.Length() * 0.45f, 3f);
        Cam.Position = c + new Vector3(0.5f, 0.45f, 0.9f).Normalized() * dist;
        Cam.LookAt(c);
        Cam.MakeCurrent();
    }
}

/// <summary>Debug camera: WASD/QE move, hold right mouse button to look, Shift = fast.</summary>
public partial class FlyCam : Camera3D
{
    float yaw, pitch;
    bool look;
    public bool Enabled = true;     // off while the follow camera is in charge

    public override void _Ready()
    {
        var e = Rotation;
        yaw = e.Y; pitch = e.X;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Enabled) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right } mb) look = mb.Pressed;
        else if (e is InputEventMouseMotion mm && look)
        {
            yaw -= mm.Relative.X * 0.004f;
            pitch = Math.Clamp(pitch - mm.Relative.Y * 0.004f, -1.5f, 1.5f);
            Rotation = new Vector3(pitch, yaw, 0);
        }
    }

    public override void _Process(double delta)
    {
        if (!Enabled) return;
        var dir = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) dir -= GlobalTransform.Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.S)) dir += GlobalTransform.Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.A)) dir -= GlobalTransform.Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.D)) dir += GlobalTransform.Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.E)) dir += Vector3.Up;
        if (Input.IsPhysicalKeyPressed(Key.Q)) dir -= Vector3.Up;
        float speed = Input.IsPhysicalKeyPressed(Key.Shift) ? 20f : 5f;
        GlobalPosition += dir * speed * (float)delta;
    }
}
