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
        // presets of the panel: (caption, value); the value is what is written to the attribute ("" = the original look)
        public static readonly (string name, string value)[] Hulls =
        {
            ("Без фарби (оригінал)", ""), ("Чорний", "70,70,78"), ("Червоний", "205,95,80"), ("Синій", "95,135,215"),
            ("Білий", "240,236,222"), ("Зелений", "100,170,110"), ("Жовтий", "235,200,100"), ("Бордовий", "150,60,70"),
        };
        public static readonly (string name, string value)[] Sails =
        {
            ("Без змін (оригінал)", ""), ("Чорні", "60,60,66"), ("Червоні", "215,85,75"), ("Сині", "100,140,220"),
            ("Жовті", "240,205,95"), ("Зелені", "120,185,120"), ("Кремові", "235,220,185"),
        };
        // the atlas flagall.tga: 8 tiles of one row; 6 and 7 are empty
        public static readonly (string name, string value)[] Flags =
        {
            ("За державою (оригінал)", ""), ("Англія", "1"), ("Франція", "2"), ("Іспанія", "4"), ("Голландія", "0"), ("Піратський (чорний)", "5"), ("Червоний прапор (без пощади)", "3"),
        };

        readonly Dictionary<ShipRt, string> applied = new();
        float pollT;
        ShipPaintPanel? panel;
        bool defaultsDone;

        public override void Start()
        {
            Log("ship cosmetics: F7 at sea opens the paint panel (hull, sails, flag)");
        }

        static Color? ParseColor(string? v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var p = v.Split(',');
            if (p.Length != 3 || !int.TryParse(p[0], out int r) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int b)) return null;
            return new Color(Math.Clamp(r, 0, 255) / 255f, Math.Clamp(g, 0, 255) / 255f, Math.Clamp(b, 0, 255) / 255f);
        }

        static string Key(ShipRt s) => $"{s.Chr.Find("Ship.modHull", false)?.Value}|{s.Chr.Find("Ship.modSails", false)?.Value}|{s.Chr.Find("Ship.modFlag", false)?.Value}";

        public override void ShipBuilt(ShipRt s) { applied.Remove(s); Apply(s); }

        public override void Tick(float dt)
        {
            if (!Sea.Active) { if (panel != null) ClosePanel(); return; }
            // test hook: env SEADOGS_PAINT="hull;sails;flag" (r,g,b / r,g,b / tile) paints the player's ship once
            if (!defaultsDone && Sea.ships.FirstOrDefault(x => x.IsPlayer) is { } pl && System.Environment.GetEnvironmentVariable("SEADOGS_PAINT")?.Split(';') is { Length: 3 } pp)
            {
                defaultsDone = true;
                Set(pl, "modHull", pp[0]); Set(pl, "modSails", pp[1]); Set(pl, "modFlag", pp[2]);
            }
            if ((pollT += dt) < 0.5f) return;
            pollT = 0f;
            foreach (var s in Sea.ships.ToArray()) if (s.IsPlayer && (!applied.TryGetValue(s, out var k) || k != Key(s))) Apply(s);
            foreach (var dead in applied.Keys.Where(x => !GodotObject.IsInstanceValid(x.Node)).ToList()) applied.Remove(dead);
        }

        public void Set(ShipRt s, string field, string value)
        {
            var a = s.Chr.Find("Ship." + field, true)!;
            a.Value = value;
            Apply(s);
        }

        void Apply(ShipRt s)
        {
            if (!GodotObject.IsInstanceValid(s.Node)) return;
            string key = Key(s);
            applied[s] = key;
            var hullTint = ParseColor(s.Chr.Find("Ship.modHull", false)?.Value);
            var sailTint = ParseColor(s.Chr.Find("Ship.modSails", false)?.Value);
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
            Log($"{s.Chr.Get("id")?.Value}: hull '{s.Chr.Find("Ship.modHull", false)?.Value}', sails '{s.Chr.Find("Ship.modSails", false)?.Value}', flag '{flag}'");
        }

        // ------------------------------------------------------------------ the panel (F7)
        public void TogglePanel()
        {
            if (panel != null) { ClosePanel(); return; }
            var pl = Sea.ships.FirstOrDefault(x => x.IsPlayer);
            if (pl == null) return;
            panel = new ShipPaintPanel(this, pl) { Name = "ShipPaintPanel" };
            Sea.AddChild(panel);
        }

        public void ClosePanel() { if (panel != null && GodotObject.IsInstanceValid(panel)) panel.QueueFree(); panel = null; }
    }

    sealed partial class ShipPaintPanel : CanvasLayer
    {
        public ShipPaintPanel(ShipCosmeticsMod mod, ShipRt ship)
        {
            Layer = 70;
            var box = new PanelContainer { Position = new Vector2(24f, 120f) };
            var v = new VBoxContainer();
            v.AddThemeConstantOverride("separation", 8);
            box.AddChild(v);
            v.AddChild(new Label { Text = "Фарбування корабля" });
            void Row(string caption, (string name, string value)[] items, string field)
            {
                var h = new HBoxContainer();
                h.AddThemeConstantOverride("separation", 8);
                h.AddChild(new Label { Text = caption, CustomMinimumSize = new Vector2(80f, 0f) });
                var ob = new OptionButton { CustomMinimumSize = new Vector2(250f, 0f) };
                string cur = ship.Chr.Find("Ship." + field, false)?.Value ?? "";
                int sel = 0;
                for (int i = 0; i < items.Length; i++) { ob.AddItem(items[i].name); if (items[i].value == cur) sel = i; }
                ob.Select(sel);
                ob.ItemSelected += idx => mod.Set(ship, field, items[(int)idx].value);
                h.AddChild(ob);
                v.AddChild(h);
            }
            Row("Корпус", ShipCosmeticsMod.Hulls, "modHull");
            Row("Вітрила", ShipCosmeticsMod.Sails, "modSails");
            Row("Прапор", ShipCosmeticsMod.Flags, "modFlag");
            var close = new Button { Text = "Закрити (F7)" };
            close.Pressed += mod.ClosePanel;
            v.AddChild(close);
            AddChild(box);
        }
    }

    /// <summary>F7 at sea: the paint panel of the ShipCosmetics mod (nothing happens when no mod switched it on).</summary>
    public void TogglePaintPanel() => ModOf<ShipCosmeticsMod>()?.TogglePanel();
    public bool HasPaintMod => ModOf<ShipCosmeticsMod>() != null;
}
