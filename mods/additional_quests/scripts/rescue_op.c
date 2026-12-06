// Mod "Rescue operation" (rescue_op): a tavern keeper reports a wreck near an island, the player picks up the swimmers and hands them over in the port.
// ASCII ONLY (script files are read as cp1251): the Ukrainian texts live in patches/tavern.patch (dialog), patches/messages.patch (RescueOp_Msg, log lines) and in the engine module game/SeaModRescue.cs (sea hints).
//
// The state of the job is kept in the attributes of Characters[0] (saved with the game):
//   rescueop.state     "offer" (proposed, not accepted) | "active" (swimmers wait at the wreck) | "aboard" (all taken aboard, go back) | "failed" (time is over)
//   rescueop.giver     id of the tavern keeper who gave the job (the reward is paid by him)
//   rescueop.island    island id of the wreck, .islandName its name (as the interface shows it), .locator berth, .x/.z the wreck on the island's sea (engine coordinates)
//   rescueop.total / .rescued, .perhead, .bonus, .days, .left (days left), .dy/.dm/.dd the deadline date, .ship (ship name), .cause (0..2)
// The engine module RescueOp (game/SeaModRescue.cs) puts total - rescued swimmers at x/z when the player's ship is in the sea of that island, calls RescueOp_Picked for every one taken aboard and
// RescueOp_Check every few seconds.

#event_handler("NextDay", "RescueOp_NextDay");

string RescueOp_State()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "rescueop.state")) return "";
	return pc.rescueop.state;
}

// 1 if the date is on or after the deadline (the rule of the original "Timer" quest condition)
int RescueOp_DateReached()
{
	ref pc = GetMainCharacter();
	if (GetDataYear() < sti(pc.rescueop.dy)) return 0;
	if (GetDataYear() > sti(pc.rescueop.dy)) return 1;
	if (GetDataMonth() < sti(pc.rescueop.dm)) return 0;
	if (GetDataMonth() > sti(pc.rescueop.dm)) return 1;
	if (GetDataDay() < sti(pc.rescueop.dd)) return 0;
	return 1;
}

// days left until the deadline (0 = the deadline day or later)
void RescueOp_UpdateLeft()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "rescueop.dy")) return;
	int left = 0;
	if (RescueOp_DateReached() == 0)
	{
		left = GetPastTime("day", GetDataYear(), GetDataMonth(), GetDataDay(), 0.0, sti(pc.rescueop.dy), sti(pc.rescueop.dm), sti(pc.rescueop.dd), 0.0);
	}
	pc.rescueop.left = left;
}

// the time is over: the swimmers are lost; whoever was already taken aboard can still be handed over
void RescueOp_Fail()
{
	ref pc = GetMainCharacter();
	if (RescueOp_State() != "active") return;
	pc.rescueop.state = "failed";
	pc.rescueop.left = 0;
	if (sti(pc.rescueop.rescued) == 0) ChangeCharacterReputation(pc, -2);
	Mod_Log("rescue: time is over, rescued " + pc.rescueop.rescued + " of " + pc.rescueop.total);
	if (sti(pc.rescueop.rescued) > 0) Log_SetStringToLog(RescueOp_Msg(2));
	else Log_SetStringToLog(RescueOp_Msg(1));
}

// the engine module calls it every few seconds at sea; the NextDay event does the same on the map
void RescueOp_Check()
{
	if (RescueOp_State() != "active") return;
	RescueOp_UpdateLeft();
	if (RescueOp_DateReached() == 1) RescueOp_Fail();
}

// every day: the deadline check and, in the last days, a reminder in the log (the text RescueOp_Msg is in patches/messages.patch)
void RescueOp_NextDay()
{
	ref pc = GetMainCharacter();
	RescueOp_Check();
	if (RescueOp_State() == "active" && sti(pc.rescueop.left) <= 3)
	{
		Log_SetStringToLog(RescueOp_Msg(3));
		Mod_Log("rescue: " + pc.rescueop.left + " days left");
	}
}

// tavern keeper's answer in the node "quest lines": 0 = no link, 1 = he has news of a wreck, 2 = the job of this keeper is running / waits for the report
int RescueOp_ShowLink(ref npc, string today)
{
	ref pc = GetMainCharacter();
	if (AQ_On("RescueOp") == 0) return 0;
	string st = RescueOp_State();
	if (st == "active" || st == "aboard" || st == "failed")
	{
		if (pc.rescueop.giver == npc.id) return 2;
		return 0;
	}
	if (sti(pc.Ship.Type) == SHIP_NOTUSED) return 0;
	if (GetNationRelation2MainCharacter(sti(npc.nation)) == RELATION_ENEMY) return 0;
	if (!CheckAttribute(npc, "rescueop_day") || npc.rescueop_day != today)
	{
		npc.rescueop_day = today;
		npc.rescueop_news = 0;
		if (rand(99) < makeint(100.0 * stf(Mod_Config("additional_quests", "RescueOp.Chance", "0.5")))) npc.rescueop_news = 1;
	}
	return sti(npc.rescueop_news);
}

// makes a new proposal: the wreck island, the berth, the people, the time, the pay
void RescueOp_Prepare(ref npc)
{
	ref pc = GetMainCharacter();
	string here = GetIslandByCityName(npc.city);
	string forced = Mod_Config("additional_quests", "RescueOp.Island", "");
	string forcedLoc = Mod_Config("additional_quests", "RescueOp.Locator", "");
	string id, sName;
	int cand[16];
	int i, n, idx, k, cnt, total, days;
	float hx, hz, dx, dz, dist, maxDist, lx, lz;
	aref arq, arl;

	hx = 0.0;
	hz = 0.0;
	if (CheckAttribute(&worldMap, "islands." + here + ".position.x"))
	{
		hx = stf(worldMap.islands.(here).position.x);
		hz = stf(worldMap.islands.(here).position.z);
	}
	maxDist = stf(Mod_Config("additional_quests", "RescueOp.MaxDist", "1100"));

	idx = -1;
	if (forced != "") idx = FindIsland(forced);
	if (idx < 0)
	{
		n = 0;
		for (i = 0; i < MAX_ISLANDS; i++)
		{
			id = Islands[i].id;
			if (id == "" || id == here) continue;
			if (!CheckAttribute(&worldMap, "islands." + id + ".position.x")) continue;
			if (!CheckAttribute(&Islands[i], "Quest_ships")) continue;
			dx = stf(worldMap.islands.(id).position.x) - hx;
			dz = stf(worldMap.islands.(id).position.z) - hz;
			if (sqrt(dx * dx + dz * dz) > maxDist) continue;
			cand[n] = i;
			n++;
			if (n >= 16) break;
		}
		if (n > 0) idx = cand[rand(n - 1)];
		else idx = FindIsland("Antigua");
	}
	id = Islands[idx].id;
	dist = 0.0;
	if (CheckAttribute(&worldMap, "islands." + id + ".position.x"))
	{
		dx = stf(worldMap.islands.(id).position.x) - hx;
		dz = stf(worldMap.islands.(id).position.z) - hz;
		dist = sqrt(dx * dx + dz * dz);
	}

	// the berth on the island's sea (the "Quest_ships" locators of the island model, the same ones the quests put their ships on)
	makearef(arq, Islands[idx].Quest_ships);
	cnt = GetAttributesNum(arq);
	k = rand(cnt - 1);
	arl = GetAttributeN(arq, k);
	sName = GetAttributeName(arl);
	if (forcedLoc != "" && CheckAttribute(arq, forcedLoc))
	{
		sName = forcedLoc;
		makearef(arl, arq.(sName));
	}
	lx = stf(arl.x);
	lz = stf(arl.z);

	total = sti(Mod_Config("additional_quests", "RescueOp.MinSurvivors", "3"));
	total = total + rand(sti(Mod_Config("additional_quests", "RescueOp.MaxSurvivors", "8")) - total);
	if (sti(Mod_Config("additional_quests", "RescueOp.Survivors", "0")) > 0) total = sti(Mod_Config("additional_quests", "RescueOp.Survivors", "0"));

	days = sti(Mod_Config("additional_quests", "RescueOp.DaysBase", "4")) + makeint(dist / stf(Mod_Config("additional_quests", "RescueOp.MapPerDay", "70")));
	if (days > sti(Mod_Config("additional_quests", "RescueOp.MaxDays", "24"))) days = sti(Mod_Config("additional_quests", "RescueOp.MaxDays", "24"));
	if (sti(Mod_Config("additional_quests", "RescueOp.Days", "0")) > 0) days = sti(Mod_Config("additional_quests", "RescueOp.Days", "0"));

	DeleteAttribute(pc, "rescueop");
	pc.rescueop.state = "offer";
	pc.rescueop.giver = npc.id;
	pc.rescueop.city = npc.city;
	pc.rescueop.island = id;
	pc.rescueop.islandName = XI_ConvertString(id);
	pc.rescueop.locator = sName;
	pc.rescueop.x = lx;
	pc.rescueop.z = lz;
	pc.rescueop.total = total;
	pc.rescueop.rescued = 0;
	pc.rescueop.days = days;
	pc.rescueop.left = days;
	pc.rescueop.perhead = sti(Mod_Config("additional_quests", "RescueOp.PayPerHead", "300")) + 20 * sti(pc.rank);
	pc.rescueop.bonus = pc.rescueop.perhead * total * sti(Mod_Config("additional_quests", "RescueOp.BonusPct", "50")) / 100;
	pc.rescueop.cause = rand(2);
	switch (rand(7))
	{
		case 0: pc.rescueop.ship = "Santa Elena"; break;
		case 1: pc.rescueop.ship = "La Esperanza"; break;
		case 2: pc.rescueop.ship = "Golden Hind"; break;
		case 3: pc.rescueop.ship = "Marie Galante"; break;
		case 4: pc.rescueop.ship = "Neptune"; break;
		case 5: pc.rescueop.ship = "Santa Catalina"; break;
		case 6: pc.rescueop.ship = "Windward"; break;
		case 7: pc.rescueop.ship = "Zeeuwse Leeuw"; break;
	}
	Mod_Log("rescue: offer " + pc.rescueop.ship + " at " + id + " " + sName + " (" + lx + ", " + lz + "), " + total + " people, " + days + " days, " + pc.rescueop.perhead + " per head, bonus " + pc.rescueop.bonus + ", dist " + makeint(dist));
}

// the dialog node "rescue_start": 1 = a new proposal, 2 = in progress and nobody taken aboard yet, 3 = somebody is aboard (can be handed over), 4 = time is over and nobody was saved
int RescueOp_Begin(ref npc)
{
	ref pc = GetMainCharacter();
	string st = RescueOp_State();
	if (st == "" || st == "offer")
	{
		RescueOp_Prepare(npc);
		return 1;
	}
	RescueOp_Check();
	RescueOp_UpdateLeft();
	if (sti(pc.rescueop.rescued) > 0) return 3;
	if (RescueOp_State() == "failed") return 4;
	return 2;
}

void RescueOp_Accept(ref npc)
{
	ref pc = GetMainCharacter();
	int days = sti(pc.rescueop.days);
	pc.rescueop.state = "active";
	pc.rescueop.dy = GetAddingDataYear(0, 0, days);
	pc.rescueop.dm = GetAddingDataMonth(0, 0, days);
	pc.rescueop.dd = GetAddingDataDay(0, 0, days);
	pc.rescueop.left = days;
	npc.rescueop_news = 0;
	Mod_Log("rescue: accepted, deadline " + pc.rescueop.dd + "." + pc.rescueop.dm + "." + pc.rescueop.dy + " (" + days + " days)");
}

// the player declines the proposal or gives up a job nobody was saved in
void RescueOp_Decline(ref npc)
{
	ref pc = GetMainCharacter();
	DeleteAttribute(pc, "rescueop");
	npc.rescueop_news = 0;
	Mod_Log("rescue: declined / given up");
}

// the engine module: one swimmer is taken aboard. Returns 1 when all are aboard, 0 otherwise (also when the job is not running)
int RescueOp_Picked()
{
	ref pc = GetMainCharacter();
	if (RescueOp_State() != "active") return 0;
	pc.rescueop.rescued = sti(pc.rescueop.rescued) + 1;
	Mod_Log("rescue: taken aboard " + pc.rescueop.rescued + " of " + pc.rescueop.total);
	if (sti(pc.rescueop.rescued) >= sti(pc.rescueop.total))
	{
		pc.rescueop.state = "aboard";
		Mod_Log("rescue: all aboard");
		return 1;
	}
	return 0;
}

// the rescued are handed over: the pay per head (+ the bonus when all of them are saved). Returns the sum. The summary stays in rescuelast.*
int RescueOp_Pay()
{
	ref pc = GetMainCharacter();
	int n = sti(pc.rescueop.rescued);
	int total = sti(pc.rescueop.total);
	int perhead = sti(pc.rescueop.perhead);
	int sum = n * perhead;
	int all = 0;
	if (n >= total && n > 0)
	{
		sum = sum + sti(pc.rescueop.bonus);
		all = 1;
	}
	AddMoneyToCharacter(pc, sum);
	ChangeCharacterReputation(pc, 1 + all);
	AddCharacterExpToSkill(pc, "Leadership", 10 + 5 * n);
	AddCharacterExpToSkill(pc, "Sailing", 10 + 5 * n);
	DeleteAttribute(pc, "rescuelast");
	pc.rescuelast.n = n;
	pc.rescuelast.total = total;
	pc.rescuelast.perhead = perhead;
	pc.rescuelast.sum = sum;
	pc.rescuelast.all = all;
	DeleteAttribute(pc, "rescueop");
	Mod_Log("rescue: handed over " + n + " of " + total + ", paid " + sum + ", all saved " + all);
	return sum;
}

// the job is over without a reward (time is over and nobody was saved): the keeper closes it
void RescueOp_Close()
{
	ref pc = GetMainCharacter();
	DeleteAttribute(pc, "rescueop");
	Mod_Log("rescue: closed");
}
