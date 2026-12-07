// Mod "Additional quests": the quest NightRun (a night delivery for the madam of the brothel in Nevis).
// ASCII only: every player-visible text lives in mod.ini [config] (UTF-8, keys NightRun.t_*) and is read with Mod_Config;
// the dialog nodes of the madam come from patches/night_run_officiant.patch, the agent of the governor talks in PROGRAM/DIALOGS/NightRun_dialog.c.
//
// What it is: now and then (rarely) the madam of the Nevis brothel (the officiant QC_brothel_officiant) offers a secret job to a hero whose reputation is
// very bad (<= LowRep) or very good (>= HighRep): take a group of girls to the governor of another colony, land them at night in a bay (the shore location of
// the island) and hand them to his agent. Only at night (NightFrom .. NightTo o'clock), the time is very short (Days days), the reward is big.
// State (attributes of Characters[0], saved with the game):
//   NightRun.state      "" / offer (told, not answered) / run (taken: the girls are aboard, the clock runs)
//   NightRun.city, .shore, .gov (character id), .women, .reward, .deadline (day number), .lastday (cooldown), .rollDay / .rollOk (the daily chance), .key (last reply)
// The arrival is caught by the usual quest condition "location" (quest.NightRun_Shore): in daylight it only tells to come back at night and arms itself again.

#define NR_GROUP	"NIGHTRUN"
#define NR_AGENT	"NightRun_Agent"

int NightRun_Today()
{
	return GetPastTime("day", STARTGAME_YEAR, STARTGAME_MONTH, STARTGAME_DAY, 0.0, GetDataYear(), GetDataMonth(), GetDataDay(), 0.0);
}

int NightRun_Cfg(string key, int def)
{
	return sti(Mod_Config("additional_quests", "NightRun." + key, "" + def));
}

string NightRun_State()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "NightRun.state")) return "";
	return pc.NightRun.state;
}

// the targets: city of the governor, the bay (shore location) and the id of the governor character
string NightRun_City(int i)
{
	if (i == 0) return "Antigua";
	if (i == 1) return "Curasao";
	if (i == 2) return "FortFrance";
	return "Cumana";
}

string NightRun_Shore(int i)
{
	if (i == 0) return "Ant_shore_01";
	if (i == 1) return "Douwesen_shore_01";
	if (i == 2) return "Falaise_de_fleur_shore";
	return "Conceicao_shore_01";
}

string NightRun_Gov(int i)
{
	if (i == 0) return "Major_Antigua";
	if (i == 1) return "Major_Curasao";
	if (i == 2) return "Major_FortFrance";
	return "Major_Cumana";
}

// 1 = the reputation of the hero is bad enough or good enough
int NightRun_Extreme()
{
	ref pc = GetMainCharacter();
	int rep = sti(pc.reputation);
	if (rep <= NightRun_Cfg("LowRep", 30)) return 1;
	if (rep >= NightRun_Cfg("HighRep", 70)) return 1;
	return 0;
}

// 1 = the madam has this job for the hero today: the daily roll (made once per day) is the rarity of the quest
int NightRun_Available()
{
	ref pc = GetMainCharacter();
	int today = NightRun_Today();
	string st = NightRun_State();
	if (st == "offer" || st == "run") return 1;
	if (NightRun_Extreme() == 0) return 0;
	if (CheckAttribute(pc, "NightRun.lastday"))
	{
		if (today - sti(pc.NightRun.lastday) < NightRun_Cfg("Cooldown", 20)) return 0;
	}
	if (!CheckAttribute(pc, "NightRun.rollDay") || sti(pc.NightRun.rollDay) != today)
	{
		pc.NightRun.rollDay = today;
		pc.NightRun.rollOk = 0;
		if (rand(99) < NightRun_Cfg("OfferChance", 10)) pc.NightRun.rollOk = 1;
		Mod_Log("night run: the roll of day " + today + " = " + pc.NightRun.rollOk);
	}
	return sti(pc.NightRun.rollOk);
}

// ------------------------------------------------------------------------------------------------ texts
string NightRun_Token(string t)
{
	ref pc = GetMainCharacter();
	int left;
	if (t == "city") return GetCityName(pc.NightRun.city);
	if (t == "gov") return GetFullName(&Characters[GetCharacterIndex(pc.NightRun.gov)]);
	if (t == "women") return pc.NightRun.women;
	if (t == "reward") return pc.NightRun.reward;
	if (t == "days") return "" + NightRun_Cfg("Days", 5);
	if (t == "from") return "" + NightRun_Cfg("NightFrom", 22);
	if (t == "to") return "" + NightRun_Cfg("NightTo", 4);
	if (t == "left")
	{
		left = sti(pc.NightRun.deadline) - NightRun_Today();
		if (left < 0) left = 0;
		return "" + left;
	}
	return "{" + t + "}";
}

string NightRun_Fmt(string tpl)
{
	string res = "";
	int pos = 0;
	int a, b;
	while (pos < strlen(tpl))
	{
		a = findsubstr(tpl, "{", pos);
		if (a < 0) { res = res + strcut(tpl, pos, strlen(tpl) - 1); break; }
		b = findsubstr(tpl, "}", a);
		if (b < 0) { res = res + strcut(tpl, pos, strlen(tpl) - 1); break; }
		if (a > pos) res = res + strcut(tpl, pos, a - 1);
		res = res + NightRun_Token(strcut(tpl, a + 1, b - 1));
		pos = b + 1;
	}
	return res;
}

string NightRun_Text(string key)
{
	ref pc = GetMainCharacter();
	if (key == "offer")
	{
		if (sti(pc.reputation) >= NightRun_Cfg("HighRep", 70)) key = "offer_good";
		else key = "offer_bad";
	}
	return NightRun_Fmt(Mod_Config("additional_quests", "NightRun.t_" + key, "[" + key + "]"));
}

// the answer in the menu of the madam ("" = she has nothing for the hero: no answer at all)
string NightRun_AskLink(ref npc)
{
	if (!CheckAttribute(npc, "id")) return "";
	if (npc.id != "QC_brothel_officiant") return "";
	if (NightRun_Available() == 0) return "";
	if (NightRun_State() == "run") return NightRun_Text("link_run");
	return NightRun_Text("link");
}

// ------------------------------------------------------------------------------------------------ the job
// the shore condition: the arrival of the hero in the bay calls NightRun_Arrive (and again after every re-arming)
void NightRun_Arm()
{
	ref pc = GetMainCharacter();
	if (NightRun_State() != "run") return;
	pc.quest.NightRun_Shore.win_condition.l1 = "location";
	pc.quest.NightRun_Shore.win_condition.l1.location = pc.NightRun.shore;
	pc.quest.NightRun_Shore.win_condition = "NightRun_Arrive";
}

void NightRun_Forget()
{
	ref pc = GetMainCharacter();
	DeleteAttribute(pc, "quest.NightRun_Shore");
	DeleteAttribute(pc, "NightRun.city");
	DeleteAttribute(pc, "NightRun.shore");
	DeleteAttribute(pc, "NightRun.gov");
	DeleteAttribute(pc, "NightRun.women");
	DeleteAttribute(pc, "NightRun.reward");
	DeleteAttribute(pc, "NightRun.deadline");
}

// the madam's answer: returns the key of the text: noship / offer / remind
string NightRun_Ask()
{
	ref pc = GetMainCharacter();
	string st = NightRun_State();
	int i, women, reward;
	NightRun_Expire();
	st = NightRun_State();
	pc.NightRun.key = "remind";
	if (st == "run") return "remind";
	if (sti(pc.Ship.Type) == SHIP_NOTUSED)
	{
		pc.NightRun.key = "noship";
		return "noship";
	}
	if (st != "offer")
	{
		i = rand(3);
		if (NightRun_Cfg("Force", -1) >= 0) i = NightRun_Cfg("Force", -1);
		women = NightRun_Cfg("WomenMin", 4) + rand(NightRun_Cfg("WomenExtra", 4));
		reward = NightRun_Cfg("PayPerGirl", 1100) * women + sti(pc.rank) * NightRun_Cfg("PayPerRank", 100);
		reward = makeint(reward * stf(Mod_Config("additional_quests", "NightRun.RewardFactor", "1.0")));
		pc.NightRun.city = NightRun_City(i);
		pc.NightRun.shore = NightRun_Shore(i);
		pc.NightRun.gov = NightRun_Gov(i);
		pc.NightRun.women = women;
		pc.NightRun.reward = reward;
		pc.NightRun.state = "offer";
		Mod_Log("night run: offer " + pc.NightRun.city + " shore " + pc.NightRun.shore + " women " + women + " reward " + reward);
	}
	pc.NightRun.key = "offer";
	return "offer";
}

void NightRun_Accept()
{
	ref pc = GetMainCharacter();
	if (NightRun_State() != "offer") return;
	pc.NightRun.state = "run";
	pc.NightRun.deadline = NightRun_Today() + NightRun_Cfg("Days", 5);
	NightRun_Arm();
	Log_Info(NightRun_Text("log_taken"));
	Mod_Log("night run: taken, deadline day " + pc.NightRun.deadline + ", shore " + pc.NightRun.shore);
}

void NightRun_Decline()
{
	ref pc = GetMainCharacter();
	if (NightRun_State() != "offer") return;
	NightRun_Forget();
	pc.NightRun.state = "";
	pc.NightRun.lastday = NightRun_Today() - NightRun_Cfg("Cooldown", 20) + NightRun_Cfg("DeclineWait", 3);
	Mod_Log("night run: declined");
}

// the time has run out: the girls are brought back, the madam is not paid
void NightRun_Expire()
{
	ref pc = GetMainCharacter();
	if (NightRun_State() != "run") return;
	if (NightRun_Today() <= sti(pc.NightRun.deadline)) return;
	Log_Info(NightRun_Text("log_expired"));
	Mod_Log("night run: expired");
	NightRun_Forget();
	pc.NightRun.state = "";
	pc.NightRun.lastday = NightRun_Today();
}

void NightRun_NextDay()
{
	NightRun_Expire();
}
#event_handler("NextDay", "NightRun_NextDay");

// 1 = the hour is inside the night window (NightFrom .. NightTo, over midnight)
int NightRun_IsNight()
{
	int h = GetHour();
	int a = NightRun_Cfg("NightFrom", 22);
	int b = NightRun_Cfg("NightTo", 4);
	if (a > b)
	{
		if (h >= a || h < b) return 1;
		return 0;
	}
	if (h >= a && h < b) return 1;
	return 0;
}

// the hero came to the bay
void NightRun_Arrive()
{
	ref pc = GetMainCharacter();
	ref sld;
	string loc;
	string model;
	float px, py, pz;
	int nat;
	if (NightRun_State() != "run") return;
	NightRun_Expire();
	if (NightRun_State() != "run") return;
	NightRun_Arm();
	if (pc.location != pc.NightRun.shore) return;
	if (NightRun_IsNight() == 0)
	{
		Log_Info(NightRun_Text("log_day"));
		Mod_Log("night run: arrived by day, nobody waits");
		return;
	}
	GetCharacterPos(pc, &px, &py, &pz);
	loc = TavDuel_PickLocator(px, pz, 8.0, "|");
	if (loc == "")
	{
		Mod_Log("night run: no place for the agent");
		return;
	}
	nat = sti(Characters[GetCharacterIndex(pc.NightRun.gov)].nation);
	model = "offic_" + NationShortName(nat);
	sld = LAi_CreateFantomCharacter(model, "goto", loc);
	if (CheckAttribute(sld, "location.locator") == 0 || sld.location.locator == "")
	{
		Mod_Log("night run: the agent could not be created");
		return;
	}
	sld.name = NightRun_Text("agent_name");
	sld.lastname = "";
	sld.Dialog.Filename = "NightRun_dialog.c";
	sld.Dialog.CurrentNode = "First time";
	sld.Dialog.TempNode = "First time";
	sld.greeting = "";
	LAi_SetActorType(sld);
	LAi_group_MoveCharacter(sld, NR_GROUP);
	LAi_ActorTurnToCharacter(sld, pc);
	pc.NightRun.agent = sld.index;
	pc.NightRun.agentId = sld.id;
	Log_Info(NightRun_Text("log_agent"));
	Mod_Log("night run: the agent waits at " + loc + " (hour " + GetHour() + ")");
	LAi_ActorDialogNow(sld, pc, "", -1);
}

// the girls are handed over: the pay (called from the dialog of the agent)
void NightRun_Deliver()
{
	ref pc = GetMainCharacter();
	int reward;
	int idx;
	if (NightRun_State() != "run") return;
	reward = sti(pc.NightRun.reward);
	AddMoneyToCharacter(pc, reward);
	AddCharacterExpToSkill(pc, "Sneak", 60);
	AddCharacterExpToSkill(pc, "Leadership", 30);
	Log_Info(NightRun_Text("log_paid"));
	Mod_Log("night run: delivered, reward " + reward);
	if (CheckAttribute(pc, "NightRun.agent"))
	{
		idx = sti(pc.NightRun.agent);
		if (Characters[idx].id == pc.NightRun.agentId) ChangeCharacterAddressGroup(&Characters[idx], "none", "", "");
		DeleteAttribute(pc, "NightRun.agent");
		DeleteAttribute(pc, "NightRun.agentId");
	}
	NightRun_Forget();
	pc.NightRun.state = "";
	pc.NightRun.lastday = NightRun_Today();
}

// ------------------------------------------------------------------------------------------------ test hooks (--call=Name(args)@frame)
void NightRun_TestForce()
{
	ref pc = GetMainCharacter();
	pc.NightRun.rollDay = NightRun_Today();
	pc.NightRun.rollOk = 1;
	DeleteAttribute(pc, "NightRun.lastday");
	Mod_Log("night run test: the offer is forced for today");
}

void NightRun_TestDump()
{
	ref pc = GetMainCharacter();
	string s = "night run test: state '" + NightRun_State() + "' hour " + GetHour() + " night " + NightRun_IsNight() + " money " + pc.money + " loc " + pc.location + " rep " + pc.reputation;
	if (CheckAttribute(pc, "NightRun.shore")) s = s + " shore " + pc.NightRun.shore + " deadline " + pc.NightRun.deadline + " today " + NightRun_Today() + " reward " + pc.NightRun.reward;
	Mod_Log(s);
}
