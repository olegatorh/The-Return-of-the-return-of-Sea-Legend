using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>The cosmetics of a ship are attributes of the ship (saved with the game, the list is <see cref="ShipLooks.Attrs"/>): colours "r,g,b" (0..255, up to 382 = lighter than the texture) or empty, Ship.modFlag = tile of the flag atlas or empty, Ship.modWL = waterline in per cent.</summary>
    sealed class ShipCosmeticsMod : SeaMod
    {
        readonly Dictionary<ShipRt, string> applied = new();
        float pollT;

        public override void Start()
        {
            Log("ship cosmetics: the paint is chosen in the shipyard (Cosmetics); ships are painted from their saved attributes");
        }

        static string Key(ShipRt s) => string.Join("|", ShipLooks.Attrs.Select(a => s.Chr.Find("Ship." + a, false)?.Value ?? ""));

        public override void ShipBuilt(ShipRt s) { applied.Remove(s); Apply(s); }

        public override void Tick(float dt)
        {
            if (!Sea.Active || (pollT += dt) < 0.5f) return;
            pollT = 0f;
            // a ship is repainted when its attributes changed since it was last painted (a ship nobody ever painted is left alone)
            foreach (var s in Sea.ships.ToArray()) if (applied.TryGetValue(s, out var k) ? k != Key(s) : Key(s).Trim('|').Length > 0) Apply(s);
            foreach (var dead in applied.Keys.Where(x => !GodotObject.IsInstanceValid(x.Node)).ToList()) applied.Remove(dead);
        }

        void Apply(ShipRt s)
        {
            if (!GodotObject.IsInstanceValid(s.Node)) return;
            string key = Key(s);
            bool painted = applied.TryGetValue(s, out var old) && old.Trim('|').Length > 0;
            applied[s] = key;
            if (key.Trim('|').Length == 0 && !painted) return;
            ApplyLook(s);
            Log($"{s.Chr.Get("id")?.Value}: look {key}");
        }

        /// <summary>Puts the look of the ship's attributes on its model (also used for the live preview of the shipyard page).</summary>
        public static void ApplyLook(ShipRt s)
        {
            if (!GodotObject.IsInstanceValid(s.Node)) return;
            string A(string n) => s.Chr.Find("Ship." + n, false)?.Value ?? "";
            var all = ShipLooks.ParseColor(A("modHull"));
            var low = ShipLooks.ParseColor(A("modHullLow")) ?? all;
            var top = ShipLooks.ParseColor(A("modHullTop")) ?? all;
            var rail = ShipLooks.ParseColor(A("modRail")) ?? top;
            var masts = ShipLooks.ParseColor(A("modMasts"));
            var yards = ShipLooks.ParseColor(A("modYards")) ?? masts;
            var sailTint = ShipLooks.ParseColor(A("modSails"));
            var deck = ShipLooks.ParseColor(A("modDeck"));
            var guns = ShipLooks.ParseColor(A("modGuns"));
            var ports = ShipLooks.ParseColor(A("modPorts"));
            string flag = A("modFlag");
            float wl = ShipLooks.WaterLine(A("modWL"));
            // hull: the materials of the hull model are copied with a tinted albedo (the models share their materials, a copy keeps the other ships as they are);
            // when the zones (below the waterline / sides / rail) differ, the hull mesh is cut into one surface per zone by the height of its triangles
            var hull = s.Node.GetChildren().OfType<Node3D>().FirstOrDefault();
            if (hull != null)
            {
                var meshes = hull.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
                if (hull is MeshInstance3D hm) meshes.Add(hm);
                foreach (var mi in meshes)
                {
                    if (mi.Name.ToString().StartsWith("Flag", StringComparison.Ordinal) || mi.Name.ToString() == "Wake" || mi.Mesh == null) continue;
                    PaintHull(mi, low, top, rail, deck, ports, guns, wl, s.Cannons.Select(c => c.pos).ToList());
                }
            }
            // masts (with the bowsprit) and their yards: the masts of the model are separate nodes, the yards hang on them (nodes named rey_*)
            foreach (var m in s.Masts)
                foreach (var mi in m.Node.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                {
                    if (mi.Mesh == null || mi.MaterialOverride != null || mi.Name.ToString().StartsWith("Flag", StringComparison.Ordinal)) continue;
                    TintAll(mi, IsYard(mi, m.Node) ? yards : masts);
                }
            // sails: the cloth shader multiplies by "tint"
            foreach (var sl in s.Sails) sl.Mat.SetShaderParameter("tint", sailTint is { } c ? new Vector3(c.R, c.G, c.B) : Vector3.One);
            // flag: another tile of the flag atlas (flagall.tga, 8 tiles in a row), or the nation's own
            int tile = int.TryParse(flag, out var ft) ? ft : -1;
            if (tile < 0) tile = RiggingFx.FlagTexNum?.Invoke((int)F(s.Chr, "Nation", 3)) ?? 5;
            foreach (var fl in s.Node.FindChildren("Flag", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                if (fl.MaterialOverride is ShaderMaterial fm) fm.SetShaderParameter("tile", new Vector4(tile / 8f, 0f, 1f / 8f, 1f));
        }

        static bool IsYard(Node n, Node mastRoot)
        {
            for (Node? x = n; x != null && !ReferenceEquals(x, mastRoot); x = x.GetParent())
                if (x.Name.ToString().StartsWith("rey", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>A copy of the surface material painted with the tint (null = back to the shared original material). Full paint: the texture is replaced by its grey version levelled to a bright mean
        /// (the planks, seams and wear stay), so that the tint gives the colour itself instead of darkening a dark texture. Soft paint (deck, guns, gun ports): the original texture stays and the tint multiplies
        /// its colours, a shade over the model's own wood and brass. No channel goes below <see cref="PaintFloor"/>: a "black" is a dark tar with the grain still visible, never a flat black.</summary>
        static void TintSurface(MeshInstance3D mi, int i, Color? tint, bool soft = false)
        {
            var src = mi.Mesh!.SurfaceGetMaterial(i);
            if (ShipShading.Is(src) && src is ShaderMaterial ssh)
            {
                // the sun-lit ship material (ShipShading): the same paint through its "tex" and "tint" uniforms
                if (tint is not { } ts) { mi.SetSurfaceOverrideMaterial(i, null); return; }
                var sm = (ShaderMaterial)ssh.Duplicate();
                if (!soft && ssh.GetShaderParameter("tex").Obj is Texture2D stex && Levelled(stex) is { } sgrey) sm.SetShaderParameter("tex", sgrey);
                var t0 = ssh.GetShaderParameter("tint").Obj is Vector3 v0 ? v0 : Vector3.One;
                sm.SetShaderParameter("tint", new Vector3(t0.X * Math.Max(ts.R, PaintFloor), t0.Y * Math.Max(ts.G, PaintFloor), t0.Z * Math.Max(ts.B, PaintFloor)));
                mi.SetSurfaceOverrideMaterial(i, sm);
                return;
            }
            if (src is not StandardMaterial3D orig) return;
            if (tint is not { } t) { mi.SetSurfaceOverrideMaterial(i, null); return; }
            var m = (StandardMaterial3D)orig.Duplicate();
            if (!soft && orig.AlbedoTexture is { } tex && Levelled(tex) is { } grey) m.AlbedoTexture = grey;
            m.AlbedoColor = new Color(orig.AlbedoColor.R * Math.Max(t.R, PaintFloor), orig.AlbedoColor.G * Math.Max(t.G, PaintFloor), orig.AlbedoColor.B * Math.Max(t.B, PaintFloor), orig.AlbedoColor.A);
            m.Roughness = Math.Max(orig.Roughness, 0.8f);          // painted wood is matte, not plastic
            mi.SetSurfaceOverrideMaterial(i, m);
        }

        const float PaintFloor = 0.26f;

        static readonly Dictionary<Texture2D, ImageTexture?> levelled = new(ReferenceEqualityComparer.Instance);

        /// <summary>The grey version of a texture with its mean brightness levelled to 0.9 (alpha kept); cached per texture.</summary>
        static ImageTexture? Levelled(Texture2D tex)
        {
            if (levelled.TryGetValue(tex, out var done)) return done;
            ImageTexture? res = null;
            if (tex.GetImage() is { } src)
            {
                var img = (Image)src.Duplicate();
                if (img.IsCompressed()) img.Decompress(); if (img.HasMipmaps()) img.ClearMipmaps();
                img.Convert(Image.Format.Rgba8);
                var d = img.GetData();
                double sum = 0; long n = 0;
                for (int k = 0; k + 3 < d.Length; k += 4) if (d[k + 3] > 127) { sum += 0.299 * d[k] + 0.587 * d[k + 1] + 0.114 * d[k + 2]; n++; }
                double gain = n > 0 && sum > 0 ? 0.9 * 255.0 / (sum / n) : 1.0;
                for (int k = 0; k + 3 < d.Length; k += 4)
                {
                    byte g = (byte)Math.Clamp((0.299 * d[k] + 0.587 * d[k + 1] + 0.114 * d[k + 2]) * gain, 0, 255);
                    d[k] = d[k + 1] = d[k + 2] = g;
                }
                var o = Image.CreateFromData(img.GetWidth(), img.GetHeight(), false, Image.Format.Rgba8, d);
                o.GenerateMipmaps();
                res = ImageTexture.CreateFromImage(o);
            }
            levelled[tex] = res;
            return res;
        }

        static void TintAll(MeshInstance3D mi, Color? tint)
        {
            for (int i = 0; i < mi.Mesh!.GetSurfaceCount(); i++) TintSurface(mi, i, tint);
        }

        /// <summary>Paints the hull mesh. The hull model is ONE mesh with one texture atlas (sides, deck, guns, port frames), so it is cut into surfaces by zone (see <see cref="SplitMesh"/>): 0 below the waterline,
        /// 1 sides, 2 rail, 3 deck, 4 gun port frames, 5 guns. Deck, ports and guns are painted only when asked (a red hull does not make red guns); with nothing set the original mesh is put back.</summary>
        static void PaintHull(MeshInstance3D mi, Color? low, Color? top, Color? rail, Color? deck, Color? ports, Color? guns, float wl, List<Vector3> cannonLabels)
        {
            if (!mi.HasMeta("cos_orig")) { if (mi.Mesh is not ArrayMesh first) return; mi.SetMeta("cos_orig", first); }
            var orig = mi.GetMeta("cos_orig").As<ArrayMesh>();
            if (!low.HasValue && !top.HasValue && !rail.HasValue && !deck.HasValue && !ports.HasValue && !guns.HasValue)
            {
                if (!ReferenceEquals(mi.Mesh, orig)) { ClearOverrides(mi); mi.Mesh = orig; }
                TintAll(mi, null);
                return;
            }
            var zones = mi.HasMeta("cos_zones") ? mi.GetMeta("cos_zones").As<Godot.Collections.Array<int>>() : null;
            if (zones == null || ReferenceEquals(mi.Mesh, orig) || Math.Abs((float)mi.GetMeta("cos_wl", -1f).AsDouble() - wl) > 0.0005f)
            {
                ClearOverrides(mi);
                mi.Mesh = SplitMesh(orig, wl, cannonLabels, out var z, out string info);
                zones = z;
                mi.SetMeta("cos_zones", zones); mi.SetMeta("cos_wl", wl);
                GD.Print($"[cosmetics] hull split into {zones.Count} surfaces (waterline {wl:0.00}; {info})");
            }
            for (int i = 0; i < mi.Mesh!.GetSurfaceCount(); i++)
            {
                int z = zones[i];
                TintSurface(mi, i, z switch { 0 => low, 1 => top, 2 => rail, 3 => deck, 4 => ports, _ => guns }, soft: z >= 3);
            }
        }

        static void ClearOverrides(MeshInstance3D mi)
        {
            if (mi.Mesh == null) return;
            for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++) mi.SetSurfaceOverrideMaterial(i, null);
        }

        /// <summary>Cuts the hull mesh into zones, per triangle: the loose parts that sit near a cannon label are the cannons (barrel, carriage, wheels: small connected pieces) and the gun port frames (a small
        /// boxy piece right at the label); of the rest, the upward-facing surface above the waterline is the deck; the others go by the height of the triangle centre: below the waterline (fraction
        /// <paramref name="wl"/> of the side height), the sides, the rail (the top 12 % of the sides). Zone ids: 0 low, 1 sides, 2 rail, 3 deck, 4 ports, 5 guns.</summary>
        static ArrayMesh SplitMesh(ArrayMesh orig, float wl, List<Vector3> labels, out Godot.Collections.Array<int> zones, out string info)
        {
            var res = new ArrayMesh();
            zones = new Godot.Collections.Array<int>();
            var box = orig.GetAabb();
            float y0 = box.Position.Y;
            int nGun = 0, nPort = 0, nDeck = 0;
            for (int sf = 0; sf < orig.GetSurfaceCount(); sf++)
            {
                var arr = orig.SurfaceGetArrays(sf);
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
                var norms = arr[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var mat = orig.SurfaceGetMaterial(sf);
                // the height of the sides is measured amidships (the castles and the bow rise higher): the rail is the top 12 % of it, the waterline a fraction of it
                float zmin = float.MaxValue, zmax = float.MinValue, xmax = 0f, sideTop = float.MinValue;
                foreach (var v in verts) { zmin = Math.Min(zmin, v.Z); zmax = Math.Max(zmax, v.Z); xmax = Math.Max(xmax, Math.Abs(v.X)); }
                foreach (var v in verts) if (Math.Abs(v.Z - (zmin + zmax) / 2f) < (zmax - zmin) * 0.1f && Math.Abs(v.X) > xmax * 0.7f) sideTop = Math.Max(sideTop, v.Y);
                if (sideTop <= y0) sideTop = y0 + box.Size.Y * 0.5f;
                float h = Math.Max(0.01f, sideTop - y0), yWl = y0 + h * wl, yRail = sideTop - h * 0.12f;

                // connected pieces (vertices welded by position: the texture seams duplicate them)
                var key = new Dictionary<(int, int, int), int>(); var vid = new int[verts.Length];
                for (int i = 0; i < verts.Length; i++)
                {
                    var k = ((int)Math.Round(verts[i].X * 500), (int)Math.Round(verts[i].Y * 500), (int)Math.Round(verts[i].Z * 500));
                    if (!key.TryGetValue(k, out int id)) { id = key.Count; key[k] = id; }
                    vid[i] = id;
                }
                var par = Enumerable.Range(0, key.Count).ToArray();
                int Find(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
                for (int t = 0; t + 2 < idx.Length; t += 3) { int a = Find(vid[idx[t]]), b = Find(vid[idx[t + 1]]), c = Find(vid[idx[t + 2]]); par[b] = a; par[c] = a; }
                var comps = new Dictionary<int, List<int>>();
                for (int t = 0; t + 2 < idx.Length; t += 3) { int r = Find(vid[idx[t]]); if (!comps.TryGetValue(r, out var l)) comps[r] = l = new(); l.Add(t); }
                var compZone = new Dictionary<int, int>();
                if (labels.Count > 0)
                    foreach (var (r, l) in comps)
                    {
                        if (l.Count > 100) continue;
                        var bb = new Aabb(verts[idx[l[0]]], Vector3.Zero);
                        foreach (int t in l) for (int q = 0; q < 3; q++) bb = bb.Expand(verts[idx[t + q]]);
                        var c = bb.GetCenter(); float near = labels.Min(p => c.DistanceTo(p));
                        float mx = Math.Max(bb.Size.X, Math.Max(bb.Size.Y, bb.Size.Z)), mn = Math.Min(bb.Size.X, Math.Min(bb.Size.Y, bb.Size.Z));
                        if (l.Count <= 60 && mx <= 1.3f && mn >= 0.45f && near <= 1.1f) { compZone[r] = 4; nPort++; }      // a boxy frame right at the cannon label
                        else if (mx <= 2.8f && near <= 2.6f) { compZone[r] = 5; nGun++; }                                        // barrel, carriage, wheels, fittings
                    }

                var lists = new List<int>[6]; for (int z = 0; z < 6; z++) lists[z] = new List<int>();
                for (int t = 0; t + 2 < idx.Length; t += 3)
                {
                    float cy = (verts[idx[t]].Y + verts[idx[t + 1]].Y + verts[idx[t + 2]].Y) / 3f;
                    int zone;
                    if (compZone.TryGetValue(Find(vid[idx[t]]), out int cz)) zone = cz;
                    else
                    {
                        float ny = norms != null ? (norms[idx[t]].Y + norms[idx[t + 1]].Y + norms[idx[t + 2]].Y) / 3f : (verts[idx[t + 1]] - verts[idx[t]]).Cross(verts[idx[t + 2]] - verts[idx[t]]).Normalized().Y;
                        if (cy >= yWl && ny > 0.8f) { zone = 3; nDeck++; }
                        else zone = cy < yWl ? 0 : cy >= yRail ? 2 : 1;
                    }
                    var l = lists[zone];
                    l.Add(idx[t]); l.Add(idx[t + 1]); l.Add(idx[t + 2]);
                }
                for (int z = 0; z < 6; z++)
                {
                    if (lists[z].Count == 0) continue;
                    var part = arr.Duplicate(false);
                    part[(int)Mesh.ArrayType.Index] = lists[z].ToArray();
                    res.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, part);
                    res.SurfaceSetMaterial(res.GetSurfaceCount() - 1, mat);
                    zones.Add(z);
                }
            }
            info = $"{nGun} gun pieces, {nPort} port frames, {nDeck} deck triangles";
            return res;
        }
    }

    /// <summary>The running sea view (the shipyard's cosmetics page reaches the ship models and the mod state through it).</summary>
    public static SeaView? Current { get; private set; }

    /// <summary>True while the mod ship_cosmetics is on (its engine module is running).</summary>
    public bool HasPaintMod => ModOf<ShipCosmeticsMod>() != null;

    /// <summary>The model name of a ship type (ShipsTypes[type].Name), e.g. "LuggerVML".</summary>
    public string? ShipTypeName(int ti) => it.Globals.TryGetValue("ShipsTypes", out var st) && st.Arr != null && ti >= 0 && ti < st.Arr.Length ? st.Arr[ti].Val.Attr?.Get("Name")?.Value : null;

    /// <summary>
    /// A fresh 3D model of the ship of <paramref name="chr"/> (hull, masts, sails, flag) for the preview of the shipyard cosmetics page, sails set, with the look of the ship's attributes.
    /// <see cref="ShipPreviewModel.Reapply"/> puts the attributes on the model again after a change. Null when the mod is off or the model is missing.
    /// </summary>
    public ShipPreviewModel? BuildShipPreview(Attr chr)
    {
        if (!HasPaintMod || ShipTypeName((int)F(chr, "Ship.Type", -1)) is not { Length: > 0 } name) return null;
        var model = LoadShipModel(name, (int)F(chr, "Nation", 3));
        if (model.Root.GetChildCount() == 0) return null;
        var rt = new ShipRt
        {
            Chr = chr, Index = (int)F(chr, "index", -1), TypeName = name, Node = model.Root, Length = model.Length, Height = model.Height, Width = model.Width,
            Sails = model.Sails, Masts = model.Masts, Cannons = model.Cannons, FirePlaces = model.FirePlaces, Ropes = model.Ropes, YardNodes = model.YardNodes, FixedRopes = model.FixedRopes, YardRopes = model.YardRopes,
        };
        ApplySailTextures(rt);
        foreach (var sl in rt.Sails) { sl.Roll = 0f; sl.Mat.SetShaderParameter("roll", 0f); sl.Mat.SetShaderParameter("bulge", 0.5f); }
        ShipCosmeticsMod.ApplyLook(rt);
        return new ShipPreviewModel { Root = model.Root, Reapply = () => { ApplySailTextures(rt); ShipCosmeticsMod.ApplyLook(rt); } };
    }

    /// <summary>The player's character (Characters[0]): the original sail-pattern choice (Viper_SailsType / Viper_SailsNum) lives on it and the script reads it for the whole squadron.</summary>
    public Attr? PlayerChar => it.Globals.TryGetValue("Characters", out var chars) && chars.Arr is { Length: > 0 } ? chars.Arr[0].Val.Attr : null;

    /// <summary>The shipyard dialog of the original offers "I'd like to change the sails" (node Viper_Sails_Interface: after the dialog ENTER opens the sail icons of the land HUD). With the mod ship_cosmetics
    /// that choice is a part of the cosmetics page, so the dialog does not show the answer.</summary>
    public static bool HidesDialogAnswer(string go) => go == "Viper_Sails_Interface" && Current is { HasPaintMod: true };
}

/// <summary>The 3D model of a ship built for a preview (see <see cref="SeaView.BuildShipPreview"/>).</summary>
public sealed class ShipPreviewModel
{
    public Node3D Root = null!;
    public Action Reapply = () => { };
}
