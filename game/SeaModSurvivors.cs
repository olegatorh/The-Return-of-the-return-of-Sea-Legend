using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "SeaSurvivors": when a ship sinks, part of its crew is left swimming in the water around the wreck. They tread water for a few minutes; a ship that sails up
    /// to them takes them aboard (+1 crew each, up to the maximum crew of the ship; the script's AddCharacterCrew), the rest drown when the time is up.
    /// A rescued sailor chooses by himself (JoinChance): joins the crew or prefers to be a slave (+1 slave in the hold). The captain of a sunk roaming ship may swim too (CaptainChance): taken aboard he becomes a hostage
    /// (the original prisoner: ransom, sale, release; SetCharToPrisoner) or offers to serve (CaptainServiceChance: nation becomes pirate, so the original prisoner dialog offers to take him as an officer). The decisions are made by mods/sea_survivors/scripts/survivors.c.
    /// Settings (mod.ini [config]): Rate (share of the crew that survives), MaxPerShip, MinCrew (a smaller crew leaves nobody), Seconds (how long they swim), PickupLength (reach in ship lengths of the
    /// rescuing ship), Hostile (1 = survivors of enemy ships are picked up too; 0 = only of friendly / neutral ones).
    /// </summary>
    sealed class SeaSurvivorsMod : SeaMod
    {
        sealed class Swimmer { public CharacterRig Rig = null!; public float X, Z, Vx, Vz, Yaw, Turn, Life, Sink; public int FromIndex; public bool Enemy, Captain; public string Name = ""; }

        readonly List<Swimmer> swimmers = new();
        readonly HashSet<ShipRt> seen = new();
        readonly Random rnd = new();
        float rate, seconds, pickLen, pickT, msgT;
        int maxPer, minCrew, rescued, pendingCrew, pendingSlave, joinPct, servicePct;
        float captainChance;
        bool hostile, allowStory;
        float testT = -1f;
        static readonly bool ShowNear = System.Environment.GetEnvironmentVariable("SEADOGS_SURVIVORS_NEAR") != null;
        static readonly bool TestCaptain = System.Environment.GetEnvironmentVariable("SEADOGS_SURVIVORS_CAPTAIN") != null;
        static readonly bool TestSink = System.Environment.GetEnvironmentVariable("SEADOGS_SURVIVORS_SINK") != null;

        public override void Start()
        {
            rate = C("Rate", 0.2f); maxPer = (int)C("MaxPerShip", 8f); minCrew = (int)C("MinCrew", 6f); seconds = C("Seconds", 240f); pickLen = C("PickupLength", 0.6f); hostile = B("Hostile", true);
            joinPct = (int)MathF.Round(100f * C("JoinChance", 0.6f)); servicePct = (int)MathF.Round(100f * C("CaptainServiceChance", 0.35f)); captainChance = C("CaptainChance", 0.3f); allowStory = B("StoryCaptains", false);
            if (TestCaptain) { captainChance = 1f; allowStory = true; }
            Log($"survivors: {rate:0.00} of the crew (at most {maxPer}, crews under {minCrew} leave nobody), swim {seconds:0} s, reach {pickLen:0.00} ship lengths; sailors serve {joinPct} %, the rest are slaves; captain survives {captainChance:0.00}, offers to serve {servicePct} %");
        }

        void Clear() { foreach (var s in swimmers) if (GodotObject.IsInstanceValid(s.Rig)) s.Rig.QueueFree(); swimmers.Clear(); seen.Clear(); pendingCrew = pendingSlave = 0; }

        public override void Tick(float dt)
        {
            if (!Sea.Active) { if (swimmers.Count > 0 || seen.Count > 0) Clear(); testT = -1f; return; }
            dt = Math.Min(dt, 0.1f);
            var player = Sea.ships.FirstOrDefault(s => s.IsPlayer && !s.Dying);
            if (TestSink && player != null && Sea.ships.FirstOrDefault(s => !s.IsPlayer && !s.Dying) is { } victim)
            {
                testT = testT < 0f ? 0f : testT + dt;
                if (testT > 3f) { SetF(victim.Chr.Find("Ship", true)!, "HP", 0f); testT = -2000f; Log($"test: {victim.Chr.Get("id")?.Value} is sunk"); }
            }
            foreach (var s in Sea.ships.ToArray())
                if (s.Dying && !s.IsPlayer && seen.Add(s)) Spawn(s);
            pickT += dt;
            bool pick = pickT >= 0.5f;
            if (pick) pickT = 0f;
            for (int i = swimmers.Count - 1; i >= 0; i--)
            {
                var w = swimmers[i];
                w.Life -= dt;
                if (w.Life <= 0f) w.Sink += dt;
                if (w.Sink > 4f || !GodotObject.IsInstanceValid(w.Rig)) { if (GodotObject.IsInstanceValid(w.Rig)) w.Rig.QueueFree(); swimmers.RemoveAt(i); continue; }
                w.Yaw += w.Turn * dt; w.X += w.Vx * dt; w.Z += w.Vz * dt;
                float y = SeaWaves.Height(w.X, -w.Z) - 0.9f - w.Sink * 0.5f;                      // the body hangs in the water, head and shoulders show
                w.Rig.Position = new Vector3(w.X, y, -w.Z);
                w.Rig.Rotation = new Vector3(0f, w.Yaw, 0f);
                if (player != null)
                {
                    float d = MathF.Sqrt((player.X - w.X) * (player.X - w.X) + (player.Z - w.Z) * (player.Z - w.Z));
                    w.Rig.Visible = d < 700f;
                    if (pick && w.Sink <= 0f && d <= player.Length * pickLen && TakeAboard(player, w)) { w.Rig.QueueFree(); swimmers.RemoveAt(i); }
                }
            }
            if (pendingCrew + pendingSlave > 0 && (msgT -= dt) <= 0f)
            {
                msgT = 3f;
                Sea.ModMessage(Report(pendingCrew, pendingSlave));
                pendingCrew = pendingSlave = 0;
            }
        }

        /// <summary>The line for the log: who of the rescued sailors went over to the player's side and who preferred to be a slave.</summary>
        static string Report(int crew, int slaves)
        {
            if (crew == 1 && slaves == 0) return "Врятований матрос вирішив перейти на вашу сторону і приєднався до екіпажу.";
            if (crew == 0 && slaves == 1) return "Врятований матрос вирішив, що краще бути рабом, і його відвели в трюм.";
            if (slaves == 0) return $"З води піднято матросів: {crew}. Усі вони вирішили перейти на вашу сторону.";
            if (crew == 0) return $"З води піднято матросів: {slaves}. Усі вони вирішили, що краще бути рабами.";
            return $"З води піднято матросів: {crew + slaves}. {crew} перейшли на вашу сторону, {slaves} вирішили, що краще бути рабами.";
        }

        void Spawn(ShipRt s)
        {
            float crew = F(s.Chr, "Ship.Crew.Quantity", 0f);
            if (crew < minCrew) return;
            int n = Math.Clamp((int)MathF.Round(crew * rate) + rnd.Next(-1, 2), 1, Math.Max(1, maxPer));
            var pl = Sea.ships.FirstOrDefault(x => x.IsPlayer);
            float sn = MathF.Sin(s.Ay), cs = MathF.Cos(s.Ay);
            float cx = s.X, cz = s.Z;
            if (ShowNear && pl != null) { cx = pl.X + MathF.Sin(pl.Ay) * 12f + MathF.Cos(pl.Ay) * 16f; cz = pl.Z + MathF.Cos(pl.Ay) * 12f - MathF.Sin(pl.Ay) * 16f; }          // test: the swimmers appear beside the player's bow
            int made = 0;
            bool enemy = pl != null && Sea.Relation(pl.Index, s.Index) == 2;
            for (int k = 0; k < n; k++)
            {
                var rig = CharacterRig.Create(HiSailorModels[rnd.Next(HiSailorModels.Length)], "man", null);
                if (rig == null) break;
                float lx = ((float)rnd.NextDouble() - 0.5f) * s.Width * 2.2f, lz = ((float)rnd.NextDouble() - 0.5f) * s.Length * 1.1f;
                var w = new Swimmer
                {
                    Rig = rig, X = cx + lx * cs + lz * sn, Z = cz - lx * sn + lz * cs, Yaw = (float)(rnd.NextDouble() * Math.Tau), Turn = ((float)rnd.NextDouble() - 0.5f) * 0.3f,
                    Vx = ((float)rnd.NextDouble() - 0.5f) * 0.25f, Vz = ((float)rnd.NextDouble() - 0.5f) * 0.25f, Life = seconds * (0.75f + 0.5f * (float)rnd.NextDouble()), FromIndex = s.Index, Enemy = enemy,
                };
                Sea.AddChild(rig);
                if (!rig.Play("swim", true)) rig.Play("stand", true);
                swimmers.Add(w);
                made++;
            }
            bool captainSwims = false;
            if (rnd.NextDouble() < captainChance && Conv.ToInt(CallScript("SeaSurvivors_CaptainOk", V.Int(s.Index), V.Int(allowStory ? 1 : 0))) == 1)
            {
                string model = s.Chr.Get("model")?.Value ?? "";
                var rig = (model.Length > 0 ? CharacterRig.Create(model, "man", null) : null) ?? CharacterRig.Create(HiSailorModels[0], "man", null);
                if (rig != null)
                {
                    var w = new Swimmer
                    {
                        Rig = rig, X = cx, Z = cz, Yaw = (float)(rnd.NextDouble() * Math.Tau), Turn = ((float)rnd.NextDouble() - 0.5f) * 0.3f, Vx = ((float)rnd.NextDouble() - 0.5f) * 0.2f, Vz = ((float)rnd.NextDouble() - 0.5f) * 0.2f,
                        Life = seconds * 1.2f, FromIndex = s.Index, Enemy = enemy, Captain = true, Name = Conv.ToStr(CallScript("GetFullName", V.A(s.Chr))),
                    };
                    Sea.AddChild(rig);
                    if (!rig.Play("swim", true)) rig.Play("stand", true);
                    swimmers.Add(w);
                    captainSwims = true;
                }
            }
            Log($"{s.Chr.Get("id")?.Value} sank with a crew of {crew:0}: {made} survivors swim in the water{(captainSwims ? ", the captain among them" : "")}");
        }

        V CallScript(string fn, params V[] args) => Sea.it.CallTop(fn, args);

        /// <summary>The ship takes a swimmer aboard (not an enemy unless Hostile). The script decides what he does (SeaSurvivors_Rescue in mods/sea_survivors/scripts/survivors.c): a sailor joins the crew or
        /// prefers to be a slave, a captain becomes a hostage (to ransom / sell, the original prisoner dialog) or offers to serve; false = no room, he stays in the water.</summary>
        bool TakeAboard(ShipRt player, Swimmer w)
        {
            if (!hostile && w.Enemy) return false;
            try
            {
                int r = Conv.ToInt(CallScript("SeaSurvivors_Rescue", V.Int(w.Captain ? 1 : 0), V.Int(w.FromIndex), V.Int(joinPct), V.Int(servicePct), V.Int(allowStory ? 1 : 0)));
                if (r == 0) return false;
                rescued++;
                switch (r)
                {
                    case 1: pendingCrew++; break;
                    case 2: pendingSlave++; break;
                    case 3: Sea.ModMessage($"З води піднято капітана {w.Name}. Він у ваших заручниках: можна вимагати викуп або продати."); break;
                    case 4: Sea.ModMessage($"З води піднято капітана {w.Name}. Він вдячний за порятунок і готовий піти до вас на службу: поговоріть із ним у списку пасажирів."); break;
                }
                Log($"a {(w.Captain ? "captain" : "sailor")} is taken aboard, outcome {r} ({new[] { "", "joined the crew", "slave", "hostage", "offers to serve" }[r]}), rescued so far {rescued}");
                return true;
            }
            catch (Exception e) { Log("pickup failed: " + e.Message); return false; }
        }
    }
}
