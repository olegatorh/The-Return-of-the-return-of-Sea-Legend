using System;
using System.Linq;
using Godot;
using StormScript.Runtime;

namespace SeaDogs;

public partial class SeaView
{
    /// <summary>
    /// Mod module "ConvoyEscort" (quest MultiConvoy of the mod additional_quests): the escorted merchants follow the flagship at sea. The original engine gives the companions of the main group the task
    /// AITASK_DEFEND(commander) on the first execution of the group (ai_group.cpp AIGroup::Execute, bFirstExecute); this port starts them with no task, so companions stand still.
    /// Here every merchant of the convoy mod (character attribute <c>mcConvoy</c>, set by scripts/multi_convoy.c) that has no task gets AITASK_FOLLOW (2) with the player as
    /// the target: the follow slots of <c>Steer</c> (beside / behind the leader, alternating sides, each row further back) line the merchants up behind the flagship.
    /// A merchant that already has a task (the script made him run away, attack ...) is left alone.
    /// Setting (mod.ini [config] of the mod "additional_quests"): MultiConvoy (1/0 switch of the quest: 0 = this module does nothing).
    /// </summary>
    sealed class ConvoyEscortMod : SeaMod
    {
        float logT;
        int lastCount;
        bool on = true;

        public override void Start()
        {
            on = B("MultiConvoy", true);
            Log(on ? "escort: convoy merchants follow the flagship" : "escort off (MultiConvoy = 0)");
        }

        public override void Tick(float dt)
        {
            if (!on) return;
            if (!Sea.Active) { lastCount = 0; return; }
            var player = Sea.ships.FirstOrDefault(s => s.IsPlayer && !s.Dying);
            if (player == null) return;
            int n = 0;
            foreach (var s in Sea.ships)
            {
                if (s.IsPlayer || s.Dying) continue;
                if (s.Chr.Get("mcConvoy") == null) continue;
                n++;
                if (s.Task != -1 && !(s.Task == 2 && !ReferenceEquals(s.TaskTarget, player.Chr))) continue;
                s.Task = 2; s.TaskTarget = player.Chr; s.TaskGroup = null;
            }
            if (n != lastCount) { Log($"escort: {n} merchant(s) follow the flagship"); lastCount = n; }
        }
    }
}
