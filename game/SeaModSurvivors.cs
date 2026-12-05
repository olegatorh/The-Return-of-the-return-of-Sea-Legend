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
    /// Settings (mod.ini [config]): Rate (share of the crew that survives), MaxPerShip, MinCrew (a smaller crew leaves nobody), Seconds (how long they swim), PickupLength (reach in ship lengths of the
    /// rescuing ship), Hostile (1 = survivors of enemy ships are picked up too; 0 = only of friendly / neutral ones).
    /// </summary>
    sealed class SeaSurvivorsMod : SeaMod
    {
        sealed class Swimmer { public CharacterRig Rig = null!; public float X, Z, Vx, Vz, Yaw, Turn, Life, Sink; public int FromIndex; public bool Enemy; }

        readonly List<Swimmer> swimmers = new();
        readonly HashSet<ShipRt> seen = new();
        readonly Random rnd = new();
        float rate, seconds, pickLen, pickT, msgT;
        int maxPer, minCrew, rescued, pending;
        bool hostile;
        float testT = -1f;
        static readonly bool ShowNear = System.Environment.GetEnvironmentVariable("SEADOGS_SURVIVORS_NEAR") != null;
        static readonly bool TestSink = System.Environment.GetEnvironmentVariable("SEADOGS_SURVIVORS_SINK") != null;

        public override void Start()
        {
            rate = C("Rate", 0.2f); maxPer = (int)C("MaxPerShip", 8f); minCrew = (int)C("MinCrew", 6f); seconds = C("Seconds", 240f); pickLen = C("PickupLength", 0.6f); hostile = B("Hostile", true);
            Log($"survivors: {rate:0.00} of the crew (at most {maxPer}, crews under {minCrew} leave nobody), swim {seconds:0} s, reach {pickLen:0.00} ship lengths");
        }

        void Clear() { foreach (var s in swimmers) if (GodotObject.IsInstanceValid(s.Rig)) s.Rig.QueueFree(); swimmers.Clear(); seen.Clear(); pending = 0; }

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
            if (pending > 0 && (msgT -= dt) <= 0f)
            {
                msgT = 3f;
                Sea.ModMessage(pending == 1 ? "З води піднято матроса." : $"З води піднято матросів: {pending}.");
                pending = 0;
            }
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
            Log($"{s.Chr.Get("id")?.Value} sank with a crew of {crew:0}: {made} survivors swim in the water");
        }

        /// <summary>The ship takes a swimmer aboard if there is a place in the crew (the script's maximum crew of the ship type) and he is not an enemy (unless Hostile).</summary>
        bool TakeAboard(ShipRt player, Swimmer w)
        {
            try
            {
                int max = Conv.ToInt(Sea.it.CallTop("GetMaxCrewQuantity", V.A(player.Chr))), cur = Conv.ToInt(Sea.it.CallTop("GetCrewQuantity", V.A(player.Chr)));
                if (cur >= max || (!hostile && w.Enemy)) return false;
                Sea.it.CallTop("AddCharacterCrew", V.A(player.Chr), V.Int(1));
                rescued++; pending++;
                Log($"a survivor is taken aboard {player.Chr.Get("id")?.Value}: crew {cur} -> {cur + 1} (max {max}), rescued so far {rescued}");
                return true;
            }
            catch (Exception e) { Log("pickup failed: " + e.Message); return false; }
        }
    }
}
