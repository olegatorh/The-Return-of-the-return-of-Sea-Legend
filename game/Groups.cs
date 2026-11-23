using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

/// <summary>
/// The engine's "CharactersGroups": who is friend, neutral or enemy of whom, alarm levels and target selection.
/// Protocol (script side: Loc_ai/LAi_groups.c): messages start with a string command: RegistryGroup, SetGroupLook/Hear/Say/Priority, SetRelation,
/// SetAlarmReaction, SetAlarm, SetAlarmDown, MoveChr, GetTrg, VldTrg, IsEnemy, Attack, AddTarget, UpdChrTrg, ClearAllTargets, LoadDataRelations, SaveData ...
/// The state is static: the script deletes and re-creates the class on every location change but expects the grudges to be remembered.
/// The relation/alarm/memory rules live in <see cref="GroupRelations"/> (StormScript, unit tested); this class adds the characters of the location and their positions.
/// </summary>
public static class GroupsState
{
    static readonly GroupRelations R = new();

    /// <summary>
    /// CharactersGroups::Execute: the alarm fades; then the script is told how things stand for the player every frame (event CharacterGroup_UpdateAlarm "fl": the highest
    /// alarm of a hostile group, and whether such a group has somebody with the sword out in an active relation) - the script turns it into the battle music, the alarm
    /// bar of the land interface and the hero's sword timeout.
    /// </summary>
    public static void Tick(Interp it, float dt)
    {
        R.DecayAlarms(dt);
        BrdIt = it;
        BrdCheck(dt);
        var members = CharacterView.All.Values.Where(c => c.Placed).ToList();
        if (members.Count > 0)
        {
            float playerAlarm = 0f; bool playerActive = false;
            foreach (var g in members.Select(c => GroupOf(c.Ent.Root)).Where(g => g.Length > 0 && !string.Equals(g, "player", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (R.Relation("player", g) != "enemy") continue;
                playerAlarm = Math.Max(playerAlarm, Math.Max(R.Alarm("player", g), R.Alarm(g, "player")));
                if ((R.IsActive("player", g) || R.IsActive(g, "player")) && members.Any(c => c.FightMode && string.Equals(GroupOf(c.Ent.Root), g, StringComparison.OrdinalIgnoreCase))) playerActive = true;
            }
            it.FireEvent("CharacterGroup_UpdateAlarm", new List<V> { V.Float(playerAlarm), V.Int(playerActive ? 1 : 0) });
        }
        R.ExpireTargets(dt);
    }

    /// <summary>Test knob (env SEADOGS_OLDTARGET=1): the previous target rule (look radius only, nearest enemy) - to show what the hear radius fixed.</summary>
    static readonly bool OldTarget = System.Environment.GetEnvironmentVariable("SEADOGS_OLDTARGET") != null;
    /// <summary>Env SEADOGS_BRDCHECK=3,8: that many seconds after the boarding crew ("brdenemy") appears log "[brdcheck] t=3s enemies=E stay=S fight=F farthest_stay=D": the number of enemies idling (task Stay) and the hero distance of the farthest one.</summary>
    static readonly float[] BrdCheckAt = (System.Environment.GetEnvironmentVariable("SEADOGS_BRDCHECK") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    static float brdT = -1f; static int brdNext; static bool brdHuntDone; static Dictionary<CharacterView, Vector3> brdPrev = new(); static Interp? BrdIt;
    /// <summary>Env SEADOGS_BRDHUNT=loc2 (with SEADOGS_BRDCHECK): 0.3 s after the enemy crew appears the hero's crew is killed and the hero is put on that locator.</summary>
    static readonly string BrdHunt = System.Environment.GetEnvironmentVariable("SEADOGS_BRDHUNT") ?? "";

    static void BrdCheck(float dt)
    {
        if (BrdCheckAt.Length == 0) return;
        var foes = CharacterView.All.Values.Where(c => c.Placed && !c.IsPlayer && c.IsAlive && string.Equals(GroupOf(c.Ent.Root), "brdenemy", StringComparison.OrdinalIgnoreCase)).ToList();
        if (foes.Count == 0) { brdT = -1f; brdNext = 0; brdHuntDone = false; return; }
        brdT = brdT < 0f ? 0f : brdT + dt;
        if (BrdHunt != "" && !brdHuntDone && brdT >= 0.3f)
        {
            // hunt test: the hero's own crew dies and the hero stands at a far locator - every enemy is farther than the look radius from every living man of the player's side
            brdHuntDone = true;
            foreach (var c in CharacterView.All.Values.Where(c => !c.IsPlayer && c.IsAlive && string.Equals(GroupOf(c.Ent.Root), "player", StringComparison.OrdinalIgnoreCase)).ToList())
                BrdIt?.CallTop("LAi_KillCharacter", V.A(c.Ent.Root));
            CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer)?.TeleportToLocator("rld", BrdHunt);
            GD.Print($"[brdcheck] hunt: crew killed, hero moved to rld.{BrdHunt}");
        }
        if (brdNext >= BrdCheckAt.Length || brdT < BrdCheckAt[brdNext]) return;
        var hero = CharacterView.All.Values.FirstOrDefault(c => c.IsPlayer);
        int stay = foes.Count(c => c.TaskName == "Stay"), fight = foes.Count(c => c.TaskName == "Fight");
        float far = 0f;
        foreach (var c in foes.Where(c => c.TaskName == "Stay")) if (hero != null) far = Math.Max(far, MathF.Sqrt((hero.ScriptPos.X - c.ScriptPos.X) * (hero.ScriptPos.X - c.ScriptPos.X) + (hero.ScriptPos.Z - c.ScriptPos.Z) * (hero.ScriptPos.Z - c.ScriptPos.Z)));
        // stuck: a fighter that runs at the hero (farther than 4 m) but has not moved 1.5 m since the previous check
        int stuck = 0; var now = new Dictionary<CharacterView, Vector3>();
        foreach (var c in foes)
        {
            now[c] = c.ScriptPos;
            if (hero != null && c.TaskName == "Fight" && brdPrev.TryGetValue(c, out var pp) && (c.ScriptPos - pp).Length() < 1.5f
                && new Vector2(hero.ScriptPos.X - c.ScriptPos.X, hero.ScriptPos.Z - c.ScriptPos.Z).Length() > 4f) { stuck++; GD.Print(FormattableString.Invariant($"[brdcheck] stuck: {c.Id} at ({c.ScriptPos.X:0.0},{c.ScriptPos.Z:0.0}) hero ({hero.ScriptPos.X:0.0},{hero.ScriptPos.Z:0.0})")); }
        }
        brdPrev = now;
        GD.Print(FormattableString.Invariant($"[brdcheck] t={BrdCheckAt[brdNext]:0}s enemies={foes.Count} stay={stay} fight={fight} stuck={stuck} farthest_stay={far:0.0}"));
        brdNext++;
    }

    static string GroupOf(Attr chr) => chr.Find("chr_ai.group", false)?.Value ?? "";
    static int IndexOf(Attr chr) => (int)Conv.ParseFloatPrefix(chr.Get("index")?.Value);

    static bool Enemy(Attr a, Attr b) => R.Relation(GroupOf(a), GroupOf(b)) == "enemy";

    /// <summary>Relation of the two characters' groups is "enemy" (or <paramref name="b"/> attacked <paramref name="a"/> a moment ago): the fight AI picks its victims among these.</summary>
    public static bool AreEnemies(Attr a, Attr b) => Enemy(a, b) || IsRemembered(a, b);

    static CharacterView? View(Attr a) => CharacterView.All.TryGetValue(a, out var v) ? v : null;

    static CharacterView? Find(int index) => CharacterView.All.Values.FirstOrDefault(c => IndexOf(c.Ent.Root) == index);

    /// <summary>
    /// The target of <paramref name="chr"/> (characters_groups.cpp CharacterVisibleCheck + MsgGetOptimalTarget): a remembered attacker first; otherwise every living enemy
    /// inside the group's look radius OR hear radius (hearing has no view angle and no visibility test; FightGroupsEx sets it to 40 000 000 for both boarding crews, so
    /// every sailor of the deck knows the whole deck) plus what a mate within the "say" radius sees; with several candidates the engine takes the one with the least
    /// squared distance * (0.5 + n * n * 0.5), n = how many others are already fighting him - the crowd spreads over the enemies instead of all running at the nearest one.
    /// </summary>
    static int Target(Attr chr)
    {
        var me = View(chr);
        if (me == null || !me.Placed) return -1;
        foreach (int a in R.Remembered(IndexOf(chr)))
            if (Find(a) is { } c && c.Placed && c.IsAlive) return a;
        var grp = R.G(GroupOf(chr));
        var cand = new HashSet<CharacterView>();
        Seen(me, OldTarget ? grp.Look : Math.Max(grp.Look, grp.Hear), cand);
        // the engine's group "say" radius: a mate within it who has detected an enemy tells the others (boarding crews across the deck find each other)
        if (cand.Count == 0)
            foreach (var m in CharacterView.All.Values)
            {
                if (ReferenceEquals(m, me) || !m.Placed || !m.IsAlive || !string.Equals(GroupOf(m.Ent.Root), GroupOf(chr), StringComparison.OrdinalIgnoreCase)) continue;
                var q = m.ScriptPos - me.ScriptPos;
                if (q.X * q.X + q.Z * q.Z > grp.Say * grp.Say) continue;
                Seen(m, OldTarget ? grp.Look : Math.Max(grp.Look, grp.Hear), cand);
            }
        if (cand.Count == 0) return -1;
        CharacterView? best = null; float bv = float.MaxValue;
        bool armed = cand.Count > 1 && !OldTarget;
        foreach (var t in cand)
        {
            if (armed && !t.HasBlade) continue;                  // MsgGetOptimalTarget skips an enemy without a weapon in hand when there is a choice
            int n = 0;
            foreach (var o in CharacterView.All.Values)
                if (!ReferenceEquals(o, t) && !ReferenceEquals(o, me) && o.Placed && o.IsAlive && ReferenceEquals(o.FightTarget, t)) n++;
            var p = t.ScriptPos - me.ScriptPos;
            float v = OldTarget ? p.X * p.X + p.Z * p.Z : (p.X * p.X + p.Y * p.Y + p.Z * p.Z) * (0.5f + n * n * 0.5f);
            if (v < bv) { bv = v; best = t; }
        }
        if (best == null) foreach (var t in cand) { var p = t.ScriptPos - me.ScriptPos; float v = p.X * p.X + p.Z * p.Z; if (v < bv) { bv = v; best = t; } }
        return best == null ? -1 : IndexOf(best.Ent.Root);
    }

    /// <summary>Adds every living enemy of <paramref name="me"/> within <paramref name="radius"/> metres (plan distance) to <paramref name="into"/>.</summary>
    static void Seen(CharacterView me, float radius, HashSet<CharacterView> into)
    {
        float r2 = radius * radius;
        foreach (var c in CharacterView.All.Values)
        {
            if (ReferenceEquals(c, me) || !c.Placed || !c.IsAlive || !Enemy(me.Ent.Root, c.Ent.Root)) continue;
            var p = c.ScriptPos - me.ScriptPos;
            if (p.X * p.X + p.Z * p.Z < r2) into.Add(c);
        }
    }

    public static V OnMessage(Interp it, V[] d)
    {
        string cmd = d.Length > 0 ? Conv.ToStr(d[0]) : "";
        string S(int i) => i < d.Length ? Conv.ToStr(d[i]) : "";
        float F(int i) => i < d.Length ? Conv.ToFloat(d[i]) : 0f;
        switch (cmd)
        {
            case "RegistryGroup": R.G(S(1)); return V.Int(1);
            case "SetGroupLook": R.G(S(1)).Look = F(2); return V.Int(1);
            case "SetGroupHear": R.G(S(1)).Hear = F(2); return V.Int(1);
            case "SetGroupSay": R.G(S(1)).Say = F(2); return V.Int(1);
            case "SetGroupPriority": R.G(S(1)).Priority = (int)F(2); return V.Int(1);
            case "SetRelation": R.SetRelation(S(1), S(2), S(3)); return V.Int(1);
            case "SetAlarmReaction": R.SetReaction(S(1), S(2), S(3), S(4)); return V.Int(1);
            case "SetAlarm": R.SetAlarm(S(1), S(2), F(3)); return V.Int(1);
            case "SetAlarmDown": R.SetAlarmDown(S(1), S(2), F(3)); return V.Int(1);
            case "GetTrg":                                                  // chr, &index
            {
                if (d.Length < 3 || d[1].Attr is not { } chr) return V.Int(0);
                int t = Target(chr);
                if (System.Environment.GetEnvironmentVariable("SEADOGS_GRPLOG") != null) GD.Print($"[grp] GetTrg {GroupOf(chr)} #{IndexOf(chr)} -> {t}");
                if (t < 0) return V.Int(0);
                it.WriteRef(d[2], V.Int(t));
                return V.Int(1);
            }
            case "VldTrg":                                                  // chr, trg
                return V.Int(d.Length > 2 && d[1].Attr is { } c1 && d[2].Attr is { } t1 && View(t1) is { IsAlive: true, Placed: true } && (Enemy(c1, t1) || IsRemembered(c1, t1)) ? 1 : 0);
            case "IsEnemy":
                return V.Int(d.Length > 2 && d[1].Attr is { } c2 && d[2].Attr is { } t2 && (Enemy(c2, t2) || IsRemembered(c2, t2)) ? 1 : 0);
            case "Attack":                                                  // group of the attacker, group of the victim: raise the alarm
                R.Attack(S(1), S(2));
                if (System.Environment.GetEnvironmentVariable("SEADOGS_GRPLOG") != null) GD.Print($"[grp] Attack {S(1)} -> {S(2)}: relation now {R.Relation(S(1), S(2))}");
                return V.Int(1);
            case "AddTarget":                                               // victim, attacker, seconds to remember
                if (d.Length > 3 && d[1].Attr is { } v && d[2].Attr is { } at) R.AddTarget(IndexOf(v), IndexOf(at), F(3));
                return V.Int(1);
            case "ClearAllTargets": R.ClearTargets(); return V.Int(1);
            case "UpdChrTrg": case "ResetWaveTime": case "LoadDataRelations": case "SaveData": case "RestoreStates": case "MoveChr":
                return V.Int(1);
        }
        return V.Int(0);
    }

    static bool IsRemembered(Attr chr, Attr trg) => R.IsRemembered(IndexOf(chr), IndexOf(trg));
}
