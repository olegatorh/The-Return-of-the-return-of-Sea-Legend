using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "RescueOp" (quest RescueOp of the mod additional_quests, scripts/rescue_op.c): the sea side of the rescue operation a tavern keeper gives. The state lives in the attributes Characters[0].rescueop.* (saved with the game):
    /// while the job is "active" and the player's ship is in the sea of the wreck island (Characters[0].curIslandId), this module keeps (total - rescued) swimmers at the wreck point (rescueop.x / z) and
    /// shows the course to it every few seconds. A ship that sails up to a swimmer takes him aboard: the script RescueOp_Picked counts him (the rescued are NOT crew and NOT slaves, they are handed over in the port
    /// of the keeper and paid for). The script RescueOp_Check is called every few seconds (the date may have passed the deadline), when the job is over the swimmers drown.
    /// The messages about the deadline (time is over, days left) come from the script (rescue.c, texts in patches/messages.patch): this module only ticks while the sea is shown. It reuses the look of the swimmers of SeaSurvivors (same models and swim animation) but not its logic:
    /// sea_survivors may be switched off, and its random choices (crew / slave / hostage) must not touch these people.
    /// Settings (mod.ini [config] of the mod "additional_quests"): RescueOp (1/0 switch of the quest: 0 = this module does nothing), RescueOp.PickupLength (reach in ship lengths), RescueOp.HintSeconds (how often the course is shown).
    /// </summary>
    sealed class RescueOpMod : SeaMod
    {
        sealed class Swimmer { public CharacterRig Rig = null!; public float X, Z, Vx, Vz, Yaw, Turn, Sink; public bool Drown; }

        readonly List<Swimmer> swimmers = new();
        readonly Random rnd = new();
        float pickLen, hintSec, pickT, hintT, checkT, reconT;
        bool announced, on = true;
        static readonly string[] Dirs = { "північ", "північний схід", "схід", "південний схід", "південь", "південний захід", "захід", "північний захід" };

        public override void Start()
        {
            on = B("RescueOp", true);
            if (!on) { Log("rescue operation off (RescueOp = 0)"); return; }
            pickLen = C("RescueOp.PickupLength", 0.8f); hintSec = C("RescueOp.HintSeconds", 25f);
            Log($"rescue operation: swimmers are taken aboard within {pickLen:0.00} ship lengths, the course to the wreck is shown every {hintSec:0} s");
        }

        static string Str(Attr? a, string path) => a?.Find(path, false)?.Value ?? "";
        V CallScript(string fn, params V[] args) => Sea.it.CallTop(fn, args);

        void Clear() { foreach (var s in swimmers) if (GodotObject.IsInstanceValid(s.Rig)) s.Rig.QueueFree(); swimmers.Clear(); announced = false; }

        public override void Tick(float dt)
        {
            if (!on) return;
            dt = Math.Min(dt, 0.1f);
            var chr = Sea.PlayerChar;
            string state = Str(chr, "rescueop.state");
            if (!Sea.Active || chr == null) { if (swimmers.Count > 0 || announced) Clear(); return; }
            var player = Sea.ships.FirstOrDefault(s => s.IsPlayer && !s.Dying);
            if (player == null) return;

            checkT += dt;
            if (state == "active" && checkT >= 4f)
            {
                checkT = 0f;
                try { CallScript("RescueOp_Check"); } catch (Exception e) { Log("check failed: " + e.Message); }
                state = Str(chr, "rescueop.state");
            }
            bool here = state == "active" && string.Equals(Str(chr, "curIslandId"), Str(chr, "rescueop.island"), StringComparison.OrdinalIgnoreCase);
            float cx = F(chr, "rescueop.x"), cz = F(chr, "rescueop.z");
            reconT += dt;
            if (here && reconT >= 1f) { reconT = 0f; Reconcile(chr, cx, cz); }
            if (!here) foreach (var s in swimmers) s.Drown = true;                       // the job is over (time, given up) or the sea is another one: they go under

            pickT += dt;
            bool pick = here && pickT >= 0.4f;
            if (pick) pickT = 0f;
            int picked = 0;
            for (int i = swimmers.Count - 1; i >= 0; i--)
            {
                var w = swimmers[i];
                if (w.Drown) w.Sink += dt;
                if (w.Sink > 4f || !GodotObject.IsInstanceValid(w.Rig)) { if (GodotObject.IsInstanceValid(w.Rig)) w.Rig.QueueFree(); swimmers.RemoveAt(i); continue; }
                w.Yaw += w.Turn * dt; w.X += w.Vx * dt; w.Z += w.Vz * dt;
                float y = SeaWaves.Height(w.X, -w.Z) - 0.9f - w.Sink * 0.5f;
                w.Rig.Position = new Vector3(w.X, y, -w.Z);
                w.Rig.Rotation = new Vector3(0f, w.Yaw, 0f);
                float d = MathF.Sqrt((player.X - w.X) * (player.X - w.X) + (player.Z - w.Z) * (player.Z - w.Z));
                w.Rig.Visible = d < 700f;
                if (pick && !w.Drown && d <= player.Length * pickLen + 4f)
                {
                    try
                    {
                        CallScript("RescueOp_Picked");
                        w.Rig.QueueFree(); swimmers.RemoveAt(i); picked++;
                    }
                    catch (Exception e) { Log("pickup failed: " + e.Message); }
                }
            }
            if (picked > 0) AnnouncePick(chr, picked);
            else if (here && swimmers.Count(s => !s.Drown) > 0)
            {
                hintT -= dt;
                if (hintT <= 0f) { hintT = hintSec; Hint(player); }
            }
        }

        /// <summary>The script's counters decide how many swimmers there must be: total - rescued (so a reload of the save or a second visit to the island puts the remaining ones back).</summary>
        void Reconcile(Attr chr, float cx, float cz)
        {
            int want = Math.Max(0, (int)F(chr, "rescueop.total") - (int)F(chr, "rescueop.rescued"));
            int live = swimmers.Count(s => !s.Drown);
            int added = 0;
            for (; live < want; live++)
            {
                var rig = CharacterRig.Create(HiSailorModels[rnd.Next(HiSailorModels.Length)], "man", null);
                if (rig == null) break;
                float a = (float)(rnd.NextDouble() * Math.Tau), r = 4f + 22f * (float)rnd.NextDouble();
                var w = new Swimmer
                {
                    Rig = rig, X = cx + MathF.Cos(a) * r, Z = cz + MathF.Sin(a) * r, Yaw = (float)(rnd.NextDouble() * Math.Tau), Turn = ((float)rnd.NextDouble() - 0.5f) * 0.3f,
                    Vx = ((float)rnd.NextDouble() - 0.5f) * 0.2f, Vz = ((float)rnd.NextDouble() - 0.5f) * 0.2f,
                };
                Sea.AddChild(rig);
                if (!rig.Play("swim", true)) rig.Play("stand", true);
                swimmers.Add(w);
                added++;
            }
            if (added > 0)
            {
                Log($"{added} survivors of '{Str(chr, "rescueop.ship")}' swim at the wreck ({cx:0}, {cz:0}), {live} in the water, rescued {(int)F(chr, "rescueop.rescued")} of {(int)F(chr, "rescueop.total")}");
                hintT = 0f;
                if (!announced) { announced = true; Sea.ModMessage($"Ви біля острова {Str(chr, "rescueop.islandName")}: десь тут мають триматися на воді потерпілі ({want} чол.). Шукайте їх."); }
            }
        }

        void Hint(ShipRt player)
        {
            var nearest = swimmers.Where(s => !s.Drown).OrderBy(s => (s.X - player.X) * (s.X - player.X) + (s.Z - player.Z) * (s.Z - player.Z)).FirstOrDefault();
            if (nearest == null) return;
            float dx = nearest.X - player.X, dz = nearest.Z - player.Z, dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 40f) return;
            int dir = ((int)MathF.Round(MathF.Atan2(dx, dz) / (MathF.PI / 4f)) + 8) % 8;                  // engine: +z is the north, +x the east
            string msg = $"Місце аварії: {dist:0} м на {Dirs[dir]}. У воді ще {swimmers.Count(s => !s.Drown)} чол.";
            Log("hint: " + msg);
            Sea.ModMessage(msg);
        }

        void AnnouncePick(Attr chr, int picked)
        {
            int rescued = (int)F(chr, "rescueop.rescued"), total = (int)F(chr, "rescueop.total");
            bool all = Str(chr, "rescueop.state") == "aboard";
            Log($"{picked} taken aboard, rescued {rescued} of {total}{(all ? ", all aboard" : "")}");
            Sea.ModMessage(all ? $"Усіх потерпілих піднято на борт ({total} чол.). Поверніться в порт до замовника по нагороду."
                               : $"З води піднято людей: {picked}. Усього врятовано {rescued} із {total}.");
        }
    }
}
