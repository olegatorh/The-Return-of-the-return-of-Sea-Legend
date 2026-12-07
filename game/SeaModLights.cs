using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "ShipLights" (mods/sea_lights): the lanterns of the ships at night, and the ability "Put out the lights".
    /// Every ship carries a stern lantern, a masthead lamp, a bow lamp and two waist lanterns: warm glow sprites (they grow with the distance, so a ship is a glowing dot far off)
    /// and, for the few ships nearest to the camera, light pools on the deck, the hull and the sails (the world materials are unshaded, so the pools are the same depth-buffer
    /// light volumes as the street lamps use, IndoorLights.MakePool). The lanterns follow the clock (LocationLamps.Level) and flicker.
    /// The ability (Abilities menu of every ship of the squadron, only at night) puts the ship's lights out. Effects: STEALTH (an enemy ship notices a dark ship only within DarkRange,
    /// it keeps the contact until the distance is DarkKeep times larger, and for ShotSeconds after the ship's salvo it sees the flashes up to ShotRange; a ship that does not notice its enemy
    /// stops attacking and firing) and WORSE AIM (the shot dispersion of the dark ship is multiplied by DarkSpread: the gunners cannot see the target). By day, or with the lights on, nothing changes.
    /// Settings (mod.ini [config]): Lanterns (1/0), Pools (max ships with deck pools), PoolGain, PoolRadius, GlowSize, DarkRange, DarkKeep, ShotRange, ShotSeconds, DarkSpread, NightLevel,
    /// Boarding (1/0: torches on the decks of the boarding locations, BoardingLights.cs), Muzzle (1/0: the flash of every cannon shot), MuzzleSize, MuzzleSeconds, MuzzlePools (flashes that light the scene at once).
    /// </summary>
    sealed class ShipLightsMod : SeaMod
    {
        sealed class Lamp { public LanternModel Model = null!; public MeshInstance3D Glow = null!; public ShaderMaterial GlowMat = null!; public float Phase; public bool Pool; public MeshInstance3D? PoolNode; public ShaderMaterial? PoolMat; public float PoolK; }
        sealed class Set { public Node3D Root = null!; public readonly List<Lamp> Lamps = new(); public float K; }

        bool lanterns = true, muzzle = true;
        float muzzleSize, muzzleSeconds; int muzzlePools;
        int poolShips;
        float poolGain, poolRadius, glowSize, darkRange, darkKeep, shotRange, shotSeconds, darkSpread, nightLevel;
        float level;                                              // the smoothed lamp level of the sea (0 day .. 1 night)
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShipRt, Set> sets = new();
        readonly HashSet<ShipRt> dark = new();
        readonly Dictionary<ShipRt, float> shotAt = new();
        readonly HashSet<(ShipRt, ShipRt)> noticed = new();
        static Shader? glowShader;
        Texture2D? iconOut, iconOutSel, iconOn, iconOnSel;
        int lastLit = -1, lastPools = -1;
        bool forceDark = System.Environment.GetEnvironmentVariable("SEADOGS_LIGHTSOUT") == "1";

        static float Now => Time.GetTicksMsec() / 1000f;

        public override void Start()
        {
            lanterns = B("Lanterns", true);
            muzzle = B("Muzzle", true); muzzleSize = C("MuzzleSize", 1f); muzzleSeconds = Math.Max(0.05f, C("MuzzleSeconds", 0.22f)); muzzlePools = (int)C("MuzzlePools", 5f);
            poolShips = (int)C("Pools", 3f); poolGain = C("PoolGain", 1.0f); poolRadius = C("PoolRadius", 6.5f); glowSize = C("GlowSize", 1f);
            darkRange = float.TryParse(System.Environment.GetEnvironmentVariable("SEADOGS_DARKRANGE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dr) ? dr : C("DarkRange", 420f); darkKeep = Math.Max(1f, C("DarkKeep", 1.6f)); shotRange = C("ShotRange", 900f); shotSeconds = C("ShotSeconds", 25f);
            darkSpread = Math.Max(1f, C("DarkSpread", 1.35f)); nightLevel = Math.Clamp(C("NightLevel", 0.35f), 0.05f, 1f);
            BoardingLights.Configure(B("Boarding", true), C("BoardingGain", 1f), (int)C("BoardingTorches", 5f), C("NightDim", 0.6f));
            Log($"ship lights: lanterns {(lanterns ? "on" : "off")}, deck pools on {poolShips} ships; lights out: seen within {darkRange:0} m (keeps {darkKeep:0.0}x, {shotRange:0} m for {shotSeconds:0} s after a salvo), dispersion x{darkSpread:0.00}; boarding torches {(BoardingLights.Enabled ? "on" : "off")}; muzzle flashes {(muzzle ? "on" : "off")}");
        }

        /// <summary>The ship has its lights put out (the ability).</summary>
        public bool IsDark(ShipRt s) => dark.Contains(s);

        /// <summary>Night enough for the lights to matter (the stealth works only then).</summary>
        bool Night => level >= nightLevel;

        public override void Tick(float dt)
        {
            if (!Sea.Active || !Sea.HasPlayerShip) { SeaNightDim.ReleaseIfIdle(); if (dark.Count > 0) { dark.Clear(); noticed.Clear(); shotAt.Clear(); } level = 0f; return; }
            dt = Math.Min(dt, 0.1f);
            float tgt = LocationLamps.Level(LocationLamps.Hour(Sea.it));
            float prev = level;
            level += (tgt - level) * (1f - MathF.Exp(-dt / 1.4f));
            if (Math.Abs(tgt - level) < 0.002f) level = tgt;
            SeaNightDim.Apply(Sea, level);                                                 // a darker night at sea
            // the ability lapses at day: the lights of the next night are on again
            if (tgt <= 0.02f && dark.Count > 0) { dark.Clear(); noticed.Clear(); Log("day: the lights of the ships are on again"); }
            if (forceDark && Night && Sea.ships.FirstOrDefault(x => x.IsPlayer) is { } pl && !dark.Contains(pl)) { forceDark = false; SetDark(pl, true); }       // test hook SEADOGS_LIGHTSOUT=1
            TickFlashes(dt);
            if (!lanterns) return;
            var cam = Sea.Cam;
            var ranked = Sea.ships.Where(s => !s.Dying && GodotObject.IsInstanceValid(s.Node) && s.Node.Visible).OrderBy(s => cam.GlobalPosition.DistanceSquaredTo(s.Node.GlobalPosition)).ToList();
            int lit = 0, pools = 0;
            foreach (var s in ranked)
            {
                var set = SetOf(s);
                if (set == null) continue;
                float want = level * (dark.Contains(s) ? 0f : 1f);
                set.K += (want - set.K) * (1f - MathF.Exp(-dt / 0.6f));
                if (Math.Abs(want - set.K) < 0.003f) set.K = want;
                bool poolsOn = ranked.IndexOf(s) < poolShips && set.K > 0.01f;
                foreach (var l in set.Lamps)
                {
                    float fl = 0.88f + 0.12f * MathF.Sin(Now * 7.3f + l.Phase) * MathF.Sin(Now * 3.1f + l.Phase * 1.7f);
                    float k = set.K * fl;
                    l.Glow.Visible = set.K > 0.01f;
                    l.Model.SetLevel(set.K > 0.01f ? k : 0f, 1f - 0.55f * level, SeaNightDim.Boost);
                    if (l.Glow.Visible) { l.GlowMat.SetShaderParameter("level", k * SeaNightDim.Boost); lit++; }
                    if (l.PoolNode != null && l.PoolMat != null)
                    {
                        l.PoolNode.Visible = poolsOn;
                        if (poolsOn)
                        {
                            l.PoolMat.SetShaderParameter("gain", k * l.PoolK * poolGain * 2.6f * SeaNightDim.Boost);       // the strength of the street lamps of the towns
                            l.PoolMat.SetShaderParameter("lpos", l.PoolNode.GlobalPosition);
                            IndoorLights.SetTint(l.PoolMat, true);
                            pools++;
                        }
                    }
                }
            }
            if (lit != lastLit || pools != lastPools) { lastLit = lit; lastPools = pools; if (lit > 0 || prev > 0) Log($"{lit} lanterns glow, {pools} deck pools (lamp level {level:0.00}, {dark.Count} ship(s) dark)"); }
        }

        readonly HashSet<ShipRt> broken = new();

        Set? SetOf(ShipRt s)
        {
            if (sets.TryGetValue(s, out var set) && GodotObject.IsInstanceValid(set.Root)) return set;
            if (s.Node.GetChildCount() == 0 || broken.Contains(s)) return null;
            try { set = Build(s); }
            catch (Exception e)
            {
                // never retry every frame: a failing build added a new node and printed a stack trace per frame (the game froze, report 2026-12-07)
                broken.Add(s);
                foreach (var n in s.Node.GetChildren()) if (n.Name.ToString().StartsWith("ShipLights", StringComparison.Ordinal)) n.QueueFree();
                Log($"no lanterns for {s.TypeName}: {e.GetType().Name} {e.Message}");
                return null;
            }
            sets.AddOrUpdate(s, set);
            return set;
        }

        /// <summary>The lanterns of a ship, placed from its model: the bow is where the bowsprit is, the stern the other end of the hull; every lantern stands on the real deck height under it.</summary>
        Set Build(ShipRt s)
        {
            glowShader ??= new Shader { Code = GlowCode };
            var set = new Set { Root = new Node3D { Name = "ShipLights" } };
            s.Node.AddChild(set.Root);
            // the hull box in the node's space (the first child is the hull "korpus"), and its upward-facing triangles (the decks) to find the floor under a lantern
            Aabb box = default; bool have = false;
            var deckTris = new List<(Vector3 a, Vector3 b, Vector3 c)>();
            var hullV = new List<Vector3>();
            var hullNode = s.Node.GetChildren().OfType<Node3D>().FirstOrDefault(n => n.Name != "ShipLights");
            if (hullNode != null)
            {
                var meshes = hullNode.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
                if (hullNode is MeshInstance3D hm) meshes.Add(hm);
                foreach (var mi in meshes)
                {
                    if (mi.Mesh == null || mi.Name.ToString().StartsWith("Flag", StringComparison.Ordinal) || mi.Name.ToString() == "Wake") continue;
                    var xf = ReferenceEquals(mi, hullNode) ? mi.Transform : hullNode.Transform * mi.Transform;
                    var b = xf * mi.GetAabb();
                    box = have ? box.Merge(b) : b; have = true;
                    for (int sf = 0; sf < mi.Mesh.GetSurfaceCount(); sf++)
                    {
                        var arr = mi.Mesh.SurfaceGetArrays(sf);
                        var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                        foreach (var hv in verts) hullV.Add(xf * hv);
                        var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                        for (int t = 0; t + 2 < idx.Length; t += 3)
                        {
                            var va = xf * verts[idx[t]]; var vb = xf * verts[idx[t + 1]]; var vc = xf * verts[idx[t + 2]];
                            var nrm = (vb - va).Cross(vc - va);
                            if (Math.Abs(nrm.Y) > 0.5f * nrm.Length() && nrm.LengthSquared() > 1e-8f) deckTris.Add((va, vb, vc));      // a floor / roof face (up or down: the winding is not trusted)
                        }
                    }
                }
            }
            if (!have) box = new Aabb(new Vector3(-s.Width / 2, -1, -s.Length / 2), new Vector3(s.Width, s.Height * 0.4f, s.Length));
            var masts = s.Masts.Where(m => GodotObject.IsInstanceValid(m.Node)).ToList();        // a shot-away mast is freed: its node must not be touched
            var bowsprit = masts.FirstOrDefault(m => m.Bowsprit);
            var main = masts.Where(m => !m.Bowsprit).OrderByDescending(m => m.Top).FirstOrDefault();
            // direction to the stern in the ship's space (along z): away from the bowsprit
            float sternSign = 1f;
            if (bowsprit != null && main != null) sternSign = main.Node.Position.Z >= bowsprit.Node.Position.Z ? 1f : -1f;
            else if (bowsprit != null) sternSign = bowsprit.Node.Position.Z >= box.GetCenter().Z ? -1f : 1f;
            float zStern = sternSign > 0 ? box.End.Z : box.Position.Z, zBow = sternSign > 0 ? box.Position.Z : box.End.Z;
            float deckY = masts.Count > 0 ? masts.Where(m => !m.Bowsprit).Select(m => m.Node.Position.Y).DefaultIfEmpty(box.Position.Y + box.Size.Y * 0.5f).Max() : box.Position.Y + box.Size.Y * 0.5f;
            float hw = Math.Max(0.5f, box.Size.X * 0.5f);
            float L = Math.Abs(zStern - zBow);
            float sternZ = zStern - sternSign * L * 0.07f, bowZ = zBow + sternSign * L * 0.06f;
            // the highest floor under (x, z) within a small neighbourhood (a lantern stands on the highest deck / rail there), else the deck height of the masts
            float FloorAt(float x, float z, float def)
            {
                float best = float.MinValue;
                foreach (var (ta, tb, tc) in deckTris)
                {
                    float d = (tb.Z - tc.Z) * (ta.X - tc.X) + (tc.X - tb.X) * (ta.Z - tc.Z);
                    if (Math.Abs(d) < 1e-6f) continue;
                    float u = ((tb.Z - tc.Z) * (x - tc.X) + (tc.X - tb.X) * (z - tc.Z)) / d, v = ((tc.Z - ta.Z) * (x - tc.X) + (ta.X - tc.X) * (z - tc.Z)) / d, w = 1f - u - v;
                    if (u < 0f || v < 0f || w < 0f) continue;
                    float y = u * ta.Y + v * tb.Y + w * tc.Y;
                    if (y > best && y < box.Position.Y + box.Size.Y * 0.95f) best = y;
                }
                return best > float.MinValue ? best : def;
            }
            float scale = Math.Clamp(L / 28f, 0.8f, 2.2f);                                    // larger ships carry larger lanterns
            float hs = 0.62f * scale;                                                         // the stern lantern
            // the taffrail: the aftmost hull points near the middle line above the stern deck, and their top
            float sternFloor = FloorAt(0f, sternZ, deckY);
            var aft = hullV.Where(v => Math.Abs(v.X) < Math.Max(0.6f, hw * 0.3f) && v.Y > sternFloor + 0.15f && v.Y < sternFloor + 3f).Select(v => v.Z * sternSign).OrderBy(z => z).ToList();
            float tz = aft.Count > 4 ? aft[(int)(aft.Count * 0.95f)] * sternSign : zStern;
            float ttop = hullV.Where(v => Math.Abs(v.X) < Math.Max(0.6f, hw * 0.3f) && Math.Abs(v.Z - tz) < 0.8f && v.Y > sternFloor && v.Y < sternFloor + 3f).Select(v => v.Y).DefaultIfEmpty(sternFloor + 1f).Max();
            // the stern lantern hangs aft of the taffrail on a bracket fixed to it
            {
                float arm = 0.55f * scale;
                var toWall = new Vector3(0f, 0f, -sternSign);
                var pos = new Vector3(0f, ttop + hs * 0.15f, tz + sternSign * arm);
                AddLamp(set, pos, hs, toWall, arm, LanternModel.ArmHeight(hs) + hs * 0.15f + 0.5f * scale, new Color(1f, 0.72f, 0.36f), true, 1.0f, 1.0f);
            }
            // a small lantern on every mast, on its aft side at about head height, hung on a short arm from the mast (no staffs on the deck; only the main mast's lantern lights a pool)
            float hm2 = 0.3f * scale, mastR = 0.22f * scale;
            var placed = new List<Vector3>();
            foreach (var m in masts.Where(m => !m.Bowsprit && main != null && m.Top > main.Top * 0.4f && Math.Abs(m.Node.Position.Z - (zStern + zBow) / 2f) < L * 0.42f).OrderBy(m => m.Node.Position.Y))       // the real masts (tall, inside the hull), not flagstaffs
            {
                var mp = m.Node.Position;
                if (placed.Any(q => new Vector2(q.X - mp.X, q.Z - mp.Z).Length() < 1.5f)) continue;   // a topmast stands on its lower mast: one lantern per mast
                placed.Add(mp);
                float floor = FloorAt(mp.X, mp.Z + sternSign * (mastR + 0.5f), deckY);
                float arm = 0.32f * scale;
                var pos = new Vector3(mp.X, floor + 2.0f, mp.Z + sternSign * (mastR + arm));
                AddLamp(set, pos, hm2, new Vector3(0f, 0f, -sternSign), arm, 0f, new Color(1f, 0.66f, 0.3f), ReferenceEquals(m, main), 0.9f, 0.85f);
            }
            Log($"lanterns of {s.TypeName}: {set.Lamps.Count} lanterns (masts at {string.Join(" ", placed.Select(q => q.ToString("0.0")))}), hull y {box.Position.Y:0.0}..{box.End.Y:0.0} z {box.Position.Z:0.0}..{box.End.Z:0.0}, stern at {(sternSign > 0 ? "+z" : "-z")}, deck y {deckY:0.0}, {deckTris.Count} floor faces, stern floor {FloorAt(0f, sternZ, deckY):0.0}");
            return set;
        }

        /// <summary>One lantern: an iron cage lantern (LanternModel) on a bracket fixed to the bulwark / taffrail (<paramref name="toWall"/>, <paramref name="arm"/>), plus a small halo sprite.</summary>
        void AddLamp(Set set, Vector3 pos, float h, Vector3 toWall, float arm, float staffDown, Color col, bool pool, float poolK, float radiusScale)
        {
            var lamp = new Lamp { Phase = Random.Shared.NextSingle() * 20f };
            lamp.Model = LanternModel.Build(set.Root, pos, h, toWall, arm, staffDown, col);
            lamp.GlowMat = new ShaderMaterial { Shader = glowShader, RenderPriority = 12 };
            lamp.GlowMat.SetShaderParameter("col", new Vector3(col.R, col.G, col.B));
            lamp.GlowMat.SetShaderParameter("size", h * 1.4f * glowSize);
            lamp.GlowMat.SetShaderParameter("level", 0f);
            lamp.Glow = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = lamp.GlowMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 50f, Visible = false, Name = "Glow" };
            lamp.Glow.Position = lamp.Model.FlameLocal;
            lamp.Model.Root.AddChild(lamp.Glow);
            if (pool)
            {
                var (node, mat) = IndoorLights.MakePool(lamp.Model.Root, "ShipLightPool", new Color(1f, 0.52f, 0.14f), new Vector3(0.3f, 2.2f, 0.35f), poolRadius * radiusScale, 0.02f);        // the town street lamp pool (IndoorLights outdoors)
                node.Position = lamp.Model.FlameLocal;
                IndoorLights.SetShadows(mat, 16, 0.2f, 1.2f, 0.4f * h / 0.45f);
                lamp.PoolNode = node; lamp.PoolMat = mat; lamp.PoolK = poolK; lamp.Pool = true;
            }
            set.Lamps.Add(lamp);
        }

        // ----- the fire of the cannons: a flash at the muzzle for a fraction of a second (the original has only the smoke "cancloud") -----
        sealed class Flash { public Node3D Root = null!; public ShaderMaterial Core = null!, Tongue = null!; public ShaderMaterial? PoolMat; public MeshInstance3D? Pool; public float Age; public float Bias; }
        readonly List<Flash> flashes = new();
        static Shader? flashShader;
        float lastFlashLog = -10f; int flashCount;

        public override void CannonShot(ShipRt s, Vector3 muzzleP, float dir, float elev)
        {
            if (!muzzle || !Sea.Active) return;
            if (flashes.Count > 60) return;                                                // a huge broadside: the rest stays smoke only
            flashShader ??= new Shader { Code = FlashCode };
            var dirG = new Vector3(MathF.Sin(dir) * MathF.Cos(elev), MathF.Sin(elev), -MathF.Cos(dir) * MathF.Cos(elev));
            var pos = new Vector3(muzzleP.X, muzzleP.Y, -muzzleP.Z) + dirG * 0.7f;
            var f = new Flash { Root = new Node3D { Name = "MuzzleFlash", Position = pos }, Bias = Random.Shared.NextSingle() };
            Sea.AddChild(f.Root);
            f.Core = MakeFlash(new Color(1f, 0.93f, 0.7f), 2.4f * muzzleSize, Vector3.Zero, f.Root);
            f.Tongue = MakeFlash(new Color(1f, 0.5f, 0.12f), 3.2f * muzzleSize, dirG * 1.6f, f.Root);
            float night = Math.Clamp(level, 0f, 1f);
            if (night > 0.05f && flashes.Count(x => x.Pool != null) < muzzlePools && (Sea.Cam.GlobalPosition - pos).LengthSquared() < 600f * 600f)
            {
                var (node, mat) = IndoorLights.MakePool(f.Root, "MuzzlePool", new Color(1f, 0.72f, 0.38f), new Vector3(0.3f, 1.2f, 0.15f), 14f, 0.03f);
                node.Visible = true; f.Pool = node; f.PoolMat = mat;
            }
            flashes.Add(f);
            flashCount++;
            if (Now - lastFlashLog > 3f) Log($"muzzle flash at {s.Chr.Get("id")?.Value} (night {night:0.00}, {flashes.Count(x => x.Pool != null)} light pools)");
            lastFlashLog = Now;
        }

        static ShaderMaterial MakeFlash(Color col, float size, Vector3 offset, Node3D parent)
        {
            var m = new ShaderMaterial { Shader = flashShader, RenderPriority = 13 };
            m.SetShaderParameter("col", new Vector3(col.R, col.G, col.B)); m.SetShaderParameter("size", size); m.SetShaderParameter("age", 0f);
            parent.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = m, Position = offset, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 30f });
            return m;
        }

        void TickFlashes(float dt)
        {
            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                var f = flashes[i];
                f.Age += dt;
                float a = f.Age / muzzleSeconds;
                if (a >= 1f || !GodotObject.IsInstanceValid(f.Root)) { if (GodotObject.IsInstanceValid(f.Root)) f.Root.QueueFree(); flashes.RemoveAt(i); continue; }
                f.Core.SetShaderParameter("age", a); f.Tongue.SetShaderParameter("age", a); f.Core.SetShaderParameter("gain", SeaNightDim.Boost); f.Tongue.SetShaderParameter("gain", SeaNightDim.Boost);
                if (f.PoolMat != null && f.Pool != null)
                {
                    f.PoolMat.SetShaderParameter("gain", (1f - a) * (1f - a) * 3.0f * Math.Clamp(level * 1.4f, 0f, 1f) * SeaNightDim.Boost);
                    f.PoolMat.SetShaderParameter("lpos", f.Pool.GlobalPosition);
                    IndoorLights.SetTint(f.PoolMat, true);
                }
            }
        }

        const string FlashCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, fog_disabled, cull_disabled;
uniform vec3 col = vec3(1.0, 0.7, 0.3);
uniform float size = 2.0;
uniform float age = 0.0;
uniform float gain = 1.0;
void vertex() {
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    VERTEX *= size * (0.55 + 1.1 * age);
}
void fragment() {
    float r = length(UV * 2.0 - 1.0);
    float fade = (1.0 - age) * (1.0 - age);
    float halo = pow(max(1.0 - r, 0.0), 1.7);
    float core = smoothstep(0.55, 0.0, r);
    ALBEDO = col * (halo * 0.8 + core * 1.6) * fade * gain;
    ALPHA = 1.0;
}";

        // ----- the ability and its effects -----
        public override void Abilities(ShipRt s, List<ModAbility> list)
        {
            bool isDark = dark.Contains(s);
            if (!isDark && !Night) return;                          // by day there is nothing to put out
            MakeIcons();
            list.Add(new ModAbility
            {
                Id = "mod:lights",
                Label = isDark ? "Запалити вогні" : "Погасити вогні",
                Icon = isDark ? iconOn : iconOut, IconSelected = isDark ? iconOnSel : iconOutSel,
            });
        }

        public override bool UseAbility(string id, ShipRt s)
        {
            if (id != "mod:lights") return false;
            SetDark(s, !dark.Contains(s));
            return true;
        }

        /// <summary>Puts the lights of a ship out / on (the ability; also a test hook).</summary>
        public void SetDark(ShipRt s, bool on)
        {
            if (on) dark.Add(s); else dark.Remove(s);
            noticed.RemoveWhere(k => ReferenceEquals(k.Item2, s));
            string name = s.Chr.Get("id")?.Value ?? "?";
            Log($"{name}: lights {(on ? "out" : "on")}");
            if (s.IsPlayer || true) Sea.ModMessage(on ? (s.IsPlayer ? "Вогні погашено: у темряві нас помітять лише зблизька, але цілитися важче." : "Корабель гасить вогні.") : (s.IsPlayer ? "Ліхтарі запалено." : "Корабель запалює вогні."));
        }

        public override bool Unseen(ShipRt viewer, ShipRt target)
        {
            if (!Night || !dark.Contains(target)) return false;
            float d = Dist(viewer, target);
            float range = darkRange;
            if (shotAt.TryGetValue(target, out var t) && Now - t < shotSeconds) range = Math.Max(range, shotRange);        // the flashes of its guns give it away
            var key = (viewer, target);
            if (d <= range) { noticed.Add(key); return false; }
            if (noticed.Contains(key) && d <= range * darkKeep) return false;                                                // a contact is kept until the target is clearly gone
            noticed.Remove(key);
            return true;
        }

        public override float Spread(ShipRt s) => Night && dark.Contains(s) ? darkSpread : 1f;

        public override void Fired(ShipRt s) { if (dark.Contains(s)) shotAt[s] = Now; }

        // ----- the icon of the menu item: a lantern, drawn here (the game's ability atlas has no free cell) -----
        void MakeIcons()
        {
            if (iconOut != null) return;
            var proto = Sea.CmdIcon(6, 0, false);
            int w = proto != null ? Math.Max(24, (int)proto.GetSize().X) : 64, h = proto != null ? Math.Max(24, (int)proto.GetSize().Y) : 64;
            iconOut = Draw(w, h, true, false); iconOutSel = Draw(w, h, true, true);
            iconOn = Draw(w, h, false, false); iconOnSel = Draw(w, h, false, true);
        }

        static Texture2D Draw(int w, int h, bool lit, bool sel)
        {
            var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
            var frame = sel ? new Color(0.95f, 0.8f, 0.4f) : new Color(0.62f, 0.7f, 0.82f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float t = y / (float)h;
                    var c = new Color(0.07f + 0.04f * t, 0.12f + 0.06f * t, 0.28f + 0.1f * t);
                    int bw = Math.Max(2, w / 24);
                    if (x < bw || y < bw || x >= w - bw || y >= h - bw) c = frame;
                    img.SetPixel(x, y, c);
                }
            float cx = w / 2f, top = h * 0.2f, bot = h * 0.78f;
            var metal = new Color(0.16f, 0.14f, 0.13f);
            var glass = lit ? new Color(1f, 0.78f, 0.38f) : new Color(0.28f, 0.3f, 0.36f);
            // the ring on top, the roof, the glass body, the base
            for (int y = (int)(h * 0.14f); y < (int)(h * 0.2f); y++) for (int x = (int)(cx - w * 0.08f); x < (int)(cx + w * 0.08f); x++) img.SetPixel(x, y, metal);
            for (int y = (int)top; y < (int)(h * 0.3f); y++)
            {
                float half = w * (0.1f + 0.2f * (y - top) / (h * 0.1f));
                for (int x = (int)(cx - half); x < (int)(cx + half); x++) img.SetPixel(x, y, metal);
            }
            for (int y = (int)(h * 0.3f); y < (int)bot; y++)
            {
                float k = (y - h * 0.3f) / (bot - h * 0.3f);
                float half = w * (0.3f - 0.05f * k);
                for (int x = (int)(cx - half); x < (int)(cx + half); x++)
                {
                    bool bar = Math.Abs(x - cx) < 1.2f || Math.Abs(Math.Abs(x - cx) - half) < 1.5f;
                    float glow = lit ? 1f - 0.45f * Math.Abs(x - cx) / half : 1f;
                    img.SetPixel(x, y, bar ? metal : new Color(glass.R * glow, glass.G * glow, glass.B * glow));
                }
            }
            for (int y = (int)bot; y < (int)(h * 0.86f); y++) for (int x = (int)(cx - w * 0.33f); x < (int)(cx + w * 0.33f); x++) img.SetPixel(x, y, metal);
            if (lit)                                                                // a slash across: "put out"
            {
                for (int i = -2; i <= 2; i++)
                    for (int s2 = 0; s2 < Math.Min(w, h) * 0.9f; s2++)
                    {
                        int x = (int)(w * 0.06f + s2), y = (int)(h * 0.94f - s2) + i;
                        if (x >= 0 && x < w && y >= 0 && y < h) img.SetPixel(x, y, new Color(0.9f, 0.2f, 0.18f));
                    }
            }
            return ImageTexture.CreateFromImage(img);
        }

        const string GlowCode = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, fog_disabled, cull_disabled;
uniform vec3 col = vec3(1.0, 0.7, 0.35);
uniform float size = 1.0;
uniform float level = 1.0;
void vertex() {
    vec3 c = MODEL_MATRIX[3].xyz;
    float d = length(c - CAMERA_POSITION_WORLD);
    float k = max(1.0, d * 0.012 - 0.4);                 // a small halo close up; it grows with the distance so that a far lantern stays a visible point of light
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    VERTEX *= size * k;
}
void fragment() {
    float r = length(UV * 2.0 - 1.0);
    float halo = pow(max(1.0 - r, 0.0), 2.4);
    float core = smoothstep(0.22, 0.0, r);
    ALBEDO = col * (halo * 0.55 + core * 0.6) * level;
    ALPHA = 1.0;
}";
    }
}
