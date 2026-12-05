using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>The cosmetics of a ship are three attributes of the ship (saved with the game): Ship.modHull and Ship.modSails = "r,g,b" (0..255) or empty, Ship.modFlag = tile of the flag atlas or empty.</summary>
    sealed class ShipCosmeticsMod : SeaMod
    {
        readonly Dictionary<ShipRt, string> applied = new();
        float pollT;

        public override void Start()
        {
            Log("ship cosmetics: the paint is chosen in the shipyard (Cosmetics); ships are painted from their saved attributes");
        }

        static string Key(ShipRt s) => $"{s.Chr.Find("Ship.modHull", false)?.Value}|{s.Chr.Find("Ship.modSails", false)?.Value}|{s.Chr.Find("Ship.modFlag", false)?.Value}";

        public override void ShipBuilt(ShipRt s) { applied.Remove(s); Apply(s); }

        public override void Tick(float dt)
        {
            if (!Sea.Active || (pollT += dt) < 0.5f) return;
            pollT = 0f;
            // a ship is repainted when its attributes changed since it was last painted (a ship nobody ever painted is left alone)
            foreach (var s in Sea.ships.ToArray()) if (applied.TryGetValue(s, out var k) ? k != Key(s) : Key(s) != "||") Apply(s);
            foreach (var dead in applied.Keys.Where(x => !GodotObject.IsInstanceValid(x.Node)).ToList()) applied.Remove(dead);
        }

        void Apply(ShipRt s)
        {
            if (!GodotObject.IsInstanceValid(s.Node)) return;
            string key = Key(s);
            bool painted = applied.TryGetValue(s, out var old) && old != "||";
            applied[s] = key;
            if (key == "||" && !painted) return;
            ApplyLook(s);
            Log($"{s.Chr.Get("id")?.Value}: hull '{s.Chr.Find("Ship.modHull", false)?.Value}', sails '{s.Chr.Find("Ship.modSails", false)?.Value}', flag '{s.Chr.Find("Ship.modFlag", false)?.Value}'");
        }

        /// <summary>Puts the look of the ship's attributes on its model (also used for the live preview of the shipyard page).</summary>
        public static void ApplyLook(ShipRt s)
        {
            if (!GodotObject.IsInstanceValid(s.Node)) return;
            var hullTint = ShipLooks.ParseColor(s.Chr.Find("Ship.modHull", false)?.Value);
            var sailTint = ShipLooks.ParseColor(s.Chr.Find("Ship.modSails", false)?.Value);
            string flag = s.Chr.Find("Ship.modFlag", false)?.Value ?? "";
            // hull: the materials of the hull model are copied with a tinted albedo (the models share their materials, a copy keeps the other ships as they are)
            var hull = s.Node.GetChildren().OfType<Node3D>().FirstOrDefault();
            if (hull != null)
            {
                var meshes = hull.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
                if (hull is MeshInstance3D hm) meshes.Add(hm);
                foreach (var mi in meshes)
                {
                    if (mi.Name.ToString().StartsWith("Flag", StringComparison.Ordinal) || mi.Name.ToString() == "Wake" || mi.Mesh == null) continue;
                    for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
                    {
                        if (mi.Mesh.SurfaceGetMaterial(i) is not StandardMaterial3D orig) continue;
                        if (hullTint == null) { mi.SetSurfaceOverrideMaterial(i, null); continue; }
                        var m = (StandardMaterial3D)orig.Duplicate();
                        m.AlbedoColor = new Color(orig.AlbedoColor.R * hullTint.Value.R, orig.AlbedoColor.G * hullTint.Value.G, orig.AlbedoColor.B * hullTint.Value.B, orig.AlbedoColor.A);
                        mi.SetSurfaceOverrideMaterial(i, m);
                    }
                }
            }
            // sails: the cloth shader multiplies by "tint"
            foreach (var sl in s.Sails) sl.Mat.SetShaderParameter("tint", sailTint is { } c ? new Vector3(c.R, c.G, c.B) : Vector3.One);
            // flag: another tile of the flag atlas (flagall.tga, 8 tiles in a row), or the nation's own
            int tile = int.TryParse(flag, out var ft) ? ft : -1;
            if (tile < 0) tile = RiggingFx.FlagTexNum?.Invoke((int)F(s.Chr, "Nation", 3)) ?? 5;
            foreach (var fl in s.Node.FindChildren("Flag", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                if (fl.MaterialOverride is ShaderMaterial fm) fm.SetShaderParameter("tile", new Vector4(tile / 8f, 0f, 1f / 8f, 1f));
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
