// Mod "Tavern hunt" (tavern_hunt): the tavern keeper tells who is wanted and roughly where he was seen.
// ASCII only: every player-visible text lives in mod.ini [config] (UTF-8) and is read with Mod_Config; the dialog nodes are added by patches/tavern.patch.
//
// State (survives save/load: attributes of Characters[0], and of the target character in a free character slot):
//   TavHunt.state   ""        nothing going on
//                   "offer"   the barman has told about a target, the player has not answered yet
//                   "tip"     the player took the job: the target sails around his island until TavHunt.deadline
//                   "done"    the target is sunk or taken: any tavern keeper pays TavHunt.reward
//   TavHunt.rot     how many targets were generated (rotates the islands, the nicknames and the character slots)
//   TavHunt.lastday day number of the last tip / refusal / payment / expiry (cooldown for the next tip)
//   TavHunt.id      id of the target character (slot TH_FIRST_SLOT + k, never a story character)
//   TavHunt.isle    island where he really is (a sea group sits there: it is logged in at every visit, like the original governor job "kill pirate")
//   TavHunt.seen    island the barman says he was last seen at; TavHunt.next  the island he is said to head to
//   TavHunt.nick / .reward / .deadline / .name / .ship / .type / .kills

#define TH_FIRST_SLOT	1292		// free character slots 1292..1299 (the original uses 0..MAX_CHARACTERS-1 and 1305+)
#define TH_SLOTS		8
#define TH_ISLES		15
#define TH_GROUP		"TavHunt_Group"

int TavHunt_Today()
{
	return GetPastTime("day", STARTGAME_YEAR, STARTGAME_MONTH, STARTGAME_DAY, 0.0, GetDataYear(), GetDataMonth(), GetDataDay(), 0.0);
}

// the original name generators leave a blank in front of names
string TavHunt_Trim(string s)
{
	while (strlen(s) > 0 && strcut(s, 0, 0) == " ") s = strcut(s, 1, strlen(s) - 1);
	return s;
}

int TavHunt_CfgInt(string key, int def)
{
	return sti(Mod_Config("additional_quests", "TavernHunt." + key, "" + def));
}

// ------------------------------------------------------------------------------------------------
// the islands of the Caribbean: id, place on the world map (the same numbers as WorldMap/worldmap_init.c), region
// ------------------------------------------------------------------------------------------------
string TavHunt_IsleId(int i)
{
	switch (i)
	{
		case 0: return "QuebradasCostillas"; break;
		case 1: return "Sent"; break;
		case 2: return "Antigua"; break;
		case 3: return "Guadelupa"; break;
		case 4: return "FalaiseDeFleur"; break;
		case 5: return "Oxbay"; break;
		case 6: return "IslaMuelle"; break;
		case 7: return "Gaity"; break;
		case 8: return "Terks"; break;
		case 9: return "Cuba"; break;
		case 10: return "Redmond"; break;
		case 11: return "Cayman"; break;
		case 12: return "Conceicao"; break;
		case 13: return "Douwesen"; break;
		case 14: return "KhaelRoa"; break;
	}
	return "Antigua";
}

float TavHunt_IsleX(int i)
{
	switch (i)
	{
		case 0: return -656.0; break;
		case 1: return -927.0; break;
		case 2: return -693.0; break;
		case 3: return -460.0; break;
		case 4: return -203.0; break;
		case 5: return 303.0; break;
		case 6: return -751.0; break;
		case 7: return -610.0; break;
		case 8: return -575.0; break;
		case 9: return -70.0; break;
		case 10: return -13.0; break;
		case 11: return 440.0; break;
		case 12: return 799.0; break;
		case 13: return 773.0; break;
		case 14: return 839.0; break;
	}
	return 0.0;
}

float TavHunt_IsleZ(int i)
{
	switch (i)
	{
		case 0: return 534.0; break;
		case 1: return 487.0; break;
		case 2: return 750.0; break;
		case 3: return 630.0; break;
		case 4: return 757.0; break;
		case 5: return 745.0; break;
		case 6: return 109.0; break;
		case 7: return -375.0; break;
		case 8: return -782.0; break;
		case 9: return -773.0; break;
		case 10: return -240.0; break;
		case 11: return -415.0; break;
		case 12: return 632.0; break;
		case 13: return 155.0; break;
		case 14: return -498.0; break;
	}
	return 0.0;
}

// 0 = Lesser Antilles, 1 = Greater Antilles, 2 = the southern coast, 3 = the western sea
int TavHunt_IsleRegion(int i)
{
	if (i <= 5) return 0;
	if (i <= 10) return 1;
	if (i <= 13) return 2;
	return 3;
}

int TavHunt_IsleIndex(string id)
{
	for (int i = 0; i < TH_ISLES; i++)
	{
		if (TavHunt_IsleId(i) == id) return i;
	}
	return -1;
}

// the k-th nearest island (k = 1: the nearest) to island a, by the world map
int TavHunt_Near(int a, int k)
{
	int i, step, best;
	float dx, dz, d, bd;
	string used = "," + a + ",";
	best = a;
	for (step = 0; step < k; step++)
	{
		best = -1;
		bd = 100000000.0;
		for (i = 0; i < TH_ISLES; i++)
		{
			if (findsubstr(used, "," + i + ",", 0) >= 0) continue;
			dx = TavHunt_IsleX(i) - TavHunt_IsleX(a);
			dz = TavHunt_IsleZ(i) - TavHunt_IsleZ(a);
			d = dx * dx + dz * dz;
			if (d < bd) { bd = d; best = i; }
		}
		if (best < 0) return a;
		used = used + best + ",";
	}
	return best;
}

// the free locator Quest_ship_N of the island for the sea group (the original job uses 6..8, they exist on every island), -1 if there is none
int TavHunt_Locator(string isleId)
{
	ref rIsland = GetIslandByID(isleId);
	int n;
	int first = 6 + rand(2);
	for (int k = 0; k < 3; k++)
	{
		n = 6 + (first - 6 + k) % 3;
		if (CheckAttribute(rIsland, "Quest_ships.Quest_ship_" + n + ".x")) return n;
	}
	for (n = 1; n <= 12; n++)
	{
		if (CheckAttribute(rIsland, "Quest_ships.Quest_ship_" + n + ".x")) return n;
	}
	return -1;
}

// ------------------------------------------------------------------------------------------------
// texts: templates from mod.ini with {tokens}
// ------------------------------------------------------------------------------------------------
string TavHunt_Token(string t)
{
	ref pc = GetMainCharacter();
	string sName = pc.TavHunt.name;
	int left;
	if (t == "nick") return Mod_Config("additional_quests", "TavernHunt.nick" + pc.TavHunt.nick, "?");
	if (t == "name") return pc.TavHunt.name;
	if (t == "ship") return pc.TavHunt.ship;
	if (t == "type") return pc.TavHunt.type;
	if (t == "reward") return pc.TavHunt.reward;
	if (t == "isle") return XI_ConvertString(pc.TavHunt.seen);
	if (t == "next") return XI_ConvertString(pc.TavHunt.next);
	if (t == "region") return Mod_Config("additional_quests", "TavernHunt.region" + TavHunt_IsleRegion(TavHunt_IsleIndex(pc.TavHunt.seen)), "?");
	if (t == "days") return "" + TavHunt_CfgInt("Days", 14);
	if (t == "left")
	{
		left = sti(pc.TavHunt.deadline) - TavHunt_Today();
		if (left < 0) left = 0;
		return "" + left;
	}
	if (t == "wait")
	{
		left = sti(pc.TavHunt.lastday) + TavHunt_CfgInt("Cooldown", 3) - TavHunt_Today();
		if (left < 1) left = 1;
		return "" + left;
	}
	return "{" + t + "}";
}

string TavHunt_Fmt(string tpl)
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
		res = res + TavHunt_Token(strcut(tpl, a + 1, b - 1));
		pos = b + 1;
	}
	return res;
}

// text of the key (tip, remind, claim, wait, noship, accept, decline, paid, ...) with the tokens of the current job filled in
string TavHunt_Text(string key)
{
	return TavHunt_Fmt(Mod_Config("additional_quests", "TavernHunt.t_" + key, "[" + key + "]"));
}

// the answer the player gets in the tavern keeper's menu: it changes with the state of the job
string TavHunt_AskLink()
{
	ref pc = GetMainCharacter();
	string st = "";
	if (CheckAttribute(pc, "TavHunt.state")) st = pc.TavHunt.state;
	if (st == "done") return TavHunt_Text("link_done");
	if (st == "tip") return TavHunt_Text("link_tip");
	return TavHunt_Text("link");
}

// ------------------------------------------------------------------------------------------------
// the job
// ------------------------------------------------------------------------------------------------
// forget the target: sea group, character slot
void TavHunt_Forget()
{
	ref pc = GetMainCharacter();
	string id;
	int idx;
	if (CheckAttribute(pc, "TavHunt.id"))
	{
		id = pc.TavHunt.id;
		idx = GetCharacterIndex(id);
		if (Group_FindGroup(TH_GROUP) >= 0)
		{
			Group_DelCharacter(TH_GROUP, id);
			Group_SetAddress(TH_GROUP, "none", "Quest_ships", "");
			Group_DeleteGroup(TH_GROUP);
		}
		if (idx >= TH_FIRST_SLOT && idx < TH_FIRST_SLOT + TH_SLOTS)
		{
			DeleteAttribute(&Characters[idx], "");
			Characters[idx].index = idx;
			Characters[idx].id = "";
		}
		DeleteAttribute(pc, "TavHunt.id");
	}
}

// make the target character in a free slot (the way GeneratePirateQuest / SetShipHunter make "Quest pirate": ship and skills by the rank of the player)
void TavHunt_CreateTarget(int slot, string id)
{
	ref ch = &Characters[slot];
	DeleteAttribute(ch, "");
	ch.index = slot;
	ch.id = id;
	ch.name = "?";
	ch.lastname = "";
	ch.model = "pirat1";
	ch.model.animation = "man";
	ch.model.height = 1.8;
	ch.FaceGroup = 0;
	ch.sex = "man";
	ch.sound_type = "pirate";
	ch.nation = PIRATE;
	ch.CanBeSailTo = true;
	ch.DontRansackCaptain = true;		// a wanted captain does not surrender: the boarding goes to the end
	ch.AlwaysEnemy = true;
	ch.location = "none";
	ch.location.group = "goto";
	ch.location.locator = "none";
	ch.Dialog.Filename = "";
	ch.greeting = "Gr_Pirate";
	ch.rank = 6;
	ch.reputation = "40";
	ch.experience = "240000";
	ch.skill.Leadership = "2";
	ch.skill.Fencing = "7";
	ch.skill.Sailing = "1";
	ch.skill.Accuracy = "6";
	ch.skill.Cannons = "5";
	ch.skill.Grappling = "1";
	ch.skill.Repair = "1";
	ch.skill.Defence = "4";
	ch.skill.Commerce = "1";
	ch.skill.Sneak = "8";
	ch.skill.Pistol = "5";
	ch.money = "10";
	LAi_SetMerchantType(ch);
	LAi_SetLoginTime(ch, 0.0, 24.0);
	LAi_SetHP(ch, 80.0, 80.0);
	LAi_NoRebirthEnable(ch);
	SetShipHunter(ch);
	Fantom_SetGoods(ch, "trade");
	SetFantomParamHunter(ch);
	SetModelPirate(ch);
}

// 0 = the target is made and the sea group is set on the island; the result is the isle index of the group, -1 when the island has no free locator
int TavHunt_PlaceGroup(string isleId)
{
	ref pc = GetMainCharacter();
	int loc = TavHunt_Locator(isleId);
	if (loc < 0) return -1;
	Group_DeleteGroup(TH_GROUP);
	Group_AddCharacter(TH_GROUP, pc.TavHunt.id);
	Group_SetGroupCommander(TH_GROUP, pc.TavHunt.id);
	Group_SetAddress(TH_GROUP, isleId, "Quest_ships", "Quest_ship_" + loc);
	Group_SetTaskAttack(TH_GROUP, PLAYER_GROUP);
	Group_LockTask(TH_GROUP);
	return loc;
}

// the barman is asked; returns the key of his answer: "tip" (a new target is offered), "remind" (the job goes on), "claim" (the reward waits),
// "wait" (nothing new yet), "noship" (the captain has no ship)
string TavHunt_Ask()
{
	ref pc = GetMainCharacter();
	string st = "";
	int today = TavHunt_Today();
	int a, b, pick, slot, rot, kill, cls, reward, loc;
	string id, isleA, isleB, real;

	if (CheckAttribute(pc, "TavHunt.state")) st = pc.TavHunt.state;
	TavHunt_Expire();
	if (CheckAttribute(pc, "TavHunt.state")) st = pc.TavHunt.state; else st = "";

	if (st == "done") return "claim";
	if (st == "tip") return "remind";
	if (st == "offer") return "tip";
	if (sti(pc.Ship.Type) == SHIP_NOTUSED) return "noship";
	if (CheckAttribute(pc, "TavHunt.lastday") && today - sti(pc.TavHunt.lastday) < TavHunt_CfgInt("Cooldown", 3)) return "wait";

	// a new target
	rot = 0;
	if (CheckAttribute(pc, "TavHunt.rot")) rot = sti(pc.TavHunt.rot);
	slot = TH_FIRST_SLOT + rot % TH_SLOTS;
	id = "TavHunt_" + rot;
	TavHunt_Forget();
	TavHunt_CreateTarget(slot, id);

	a = (rot * 4 + rand(2)) % TH_ISLES;			// the island of the rumour: the list of islands turns, a neighbour of the previous one is rare
	b = TavHunt_Near(a, 1 + rand(1));				// where he is said to head
	isleA = TavHunt_IsleId(a);
	isleB = TavHunt_IsleId(b);
	real = isleA;
	if (rand(99) >= TavHunt_CfgInt("Accuracy", 70)) real = isleB;		// the rumour is stale: he has already moved on
	pc.TavHunt.id = id;
	loc = TavHunt_PlaceGroup(real);
	if (loc < 0)
	{
		real = isleA;
		loc = TavHunt_PlaceGroup(real);
	}
	if (loc < 0)
	{
		Mod_Log("no free locator for the group at " + isleA + " and " + isleB);
		TavHunt_Forget();
		return "wait";
	}

	cls = GetCharacterShipClass(&Characters[slot]);
	reward = (7 - cls) * 300 + sti(Characters[slot].rank) * 300 + makeint(GetCharacterSkillToOld(pc, SKILL_COMMERCE)) * 100 + rand(30) * 100;
	reward = makeint(reward * stf(Mod_Config("additional_quests", "TavernHunt.RewardFactor", "1.0")));

	pc.TavHunt.state = "offer";
	pc.TavHunt.rot = rot + 1;
	pc.TavHunt.lastday = today;
	pc.TavHunt.nick = (rot * 3 + rand(2)) % 10;
	pc.TavHunt.name = TavHunt_Trim(Characters[slot].name) + " " + TavHunt_Trim(Characters[slot].lastname);
	pc.TavHunt.ship = TavHunt_Trim(Characters[slot].Ship.Name);
	pc.TavHunt.type = XI_ConvertString(ShipsTypes[sti(Characters[slot].Ship.Type)].Name);
	pc.TavHunt.seen = isleA;
	pc.TavHunt.next = isleB;
	pc.TavHunt.isle = real;
	pc.TavHunt.reward = reward;
	Mod_Log("offer " + id + " ship type " + Characters[slot].Ship.Type + " reward " + reward + " seen " + isleA + " next " + isleB + " real " + real + " locator " + loc);
	return "tip";
}

// the player takes the job: the clock starts
void TavHunt_Accept()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "TavHunt.state")) return;
	if (pc.TavHunt.state != "offer") return;
	pc.TavHunt.state = "tip";
	pc.TavHunt.deadline = TavHunt_Today() + TavHunt_CfgInt("Days", 14);
	Mod_Log("job taken, deadline day " + pc.TavHunt.deadline + ", target at " + pc.TavHunt.isle);
}

// the player refuses: the target is forgotten, the barman has nothing new for a few days
void TavHunt_Decline()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "TavHunt.state")) return;
	if (pc.TavHunt.state != "offer") return;
	TavHunt_Forget();
	pc.TavHunt.state = "";
	pc.TavHunt.lastday = TavHunt_Today();
	Mod_Log("job declined");
}

// the reward is paid by the tavern keeper (any: the tavern keepers of the Caribbean pay together); returns the sum
int TavHunt_Pay()
{
	ref pc = GetMainCharacter();
	int reward = 0;
	if (!CheckAttribute(pc, "TavHunt.state")) return 0;
	if (pc.TavHunt.state != "done") return 0;
	reward = sti(pc.TavHunt.reward);
	AddMoneyToCharacter(pc, reward);
	AddCharacterExpToSkill(pc, "Leadership", 40);
	AddCharacterExpToSkill(pc, "Commerce", 3);
	pc.TavHunt.kills = 1;
	if (CheckAttribute(pc, "TavHunt.killsTotal")) pc.TavHunt.kills = sti(pc.TavHunt.killsTotal) + 1;
	pc.TavHunt.killsTotal = pc.TavHunt.kills;
	TavHunt_Forget();
	pc.TavHunt.state = "";
	pc.TavHunt.lastday = TavHunt_Today();
	Mod_Log("reward paid " + reward + ", wanted captains brought to justice " + pc.TavHunt.killsTotal);
	return reward;
}

// the bounty has run out of time: the target is forgotten
void TavHunt_Expire()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "TavHunt.state")) return;
	if (pc.TavHunt.state != "tip") return;
	if (TavHunt_Today() <= sti(pc.TavHunt.deadline)) return;
	Log_Info(TavHunt_Text("expired"));
	Mod_Log("job expired: " + pc.TavHunt.id);
	TavHunt_Forget();
	pc.TavHunt.state = "";
	pc.TavHunt.lastday = TavHunt_Today();
}

// the target is dead (sunk) or taken (the boarding killed the captain): the reward waits in the tavern
void TavHunt_Check()
{
	ref pc = GetMainCharacter();
	int idx;
	if (!CheckAttribute(pc, "TavHunt.state")) return;
	if (pc.TavHunt.state != "tip") return;
	idx = GetCharacterIndex(pc.TavHunt.id);
	if (idx < 0)
	{
		Mod_Log("target " + pc.TavHunt.id + " is gone");
		TavHunt_Forget();
		pc.TavHunt.state = "";
		return;
	}
	if (!LAi_IsDead(&Characters[idx])) return;
	pc.TavHunt.state = "done";
	Group_DelCharacter(TH_GROUP, pc.TavHunt.id);
	Log_Info(TavHunt_Text("done"));
	Mod_Log("target " + pc.TavHunt.id + " is dead: reward " + pc.TavHunt.reward + " waits in the tavern");
}

#event_handler("ShpDead", "TavHunt_Check");
#event_handler("evntQuestsCheck", "TavHunt_Check");
#event_handler("EventSeaLogin", "TavHunt_Check");

void TavHunt_NextDay()
{
	TavHunt_Expire();
	TavHunt_Check();
}
#event_handler("NextDay", "TavHunt_NextDay");

// ------------------------------------------------------------------------------------------------
// test hooks (--call=Name(args)@frame); they only prepare a situation, the real flow is the dialog and the sea
// ------------------------------------------------------------------------------------------------
// put the player's ship next to the island of the target: the sea login of that island puts the target there
void TavHunt_TestDump()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "TavHunt.state")) { Mod_Log("dump: no state"); return; }
	Mod_Log("dump: state " + pc.TavHunt.state + " id " + pc.TavHunt.id + " isle " + pc.TavHunt.isle + " seen " + pc.TavHunt.seen + " next " + pc.TavHunt.next + " reward " + pc.TavHunt.reward + " deadline " + pc.TavHunt.deadline + " lastday " + pc.TavHunt.lastday + " today " + TavHunt_Today() + " rot " + pc.TavHunt.rot);
	if (CheckAttribute(pc, "TavHunt.id"))
	{
		int idx = GetCharacterIndex(pc.TavHunt.id);
		int g = Group_FindGroup(TH_GROUP);
		string gl = "-";
		if (g >= 0) gl = AIGroups[g].location;
		Mod_Log("dump: character index " + idx + " ship type " + Characters[idx].Ship.Type + " group " + g + " at " + gl + " dead " + LAi_IsDead(&Characters[idx]));
	}
}

void TavHunt_TestSink()
{
	ref pc = GetMainCharacter();
	int idx = GetCharacterIndex(pc.TavHunt.id);
	if (idx < 0) { Mod_Log("sink: no target"); return; }
	Mod_Log("sink: target " + pc.TavHunt.id + " hp " + Characters[idx].chr_ai.hp);
	LAi_SetCurHP(&Characters[idx], 0.0);
	TavHunt_Check();
}

// move the group of the target to the island (the test goes to sea at that island)
void TavHunt_TestPlace(string isleId)
{
	ref pc = GetMainCharacter();
	int loc = TavHunt_PlaceGroup(isleId);
	pc.TavHunt.isle = isleId;
	Mod_Log("place: " + isleId + " locator " + loc);
}

// the capture path of the original: the boarding sets the hit points of the beaten captain to 0 and posts evntQuestsCheck (INTERFACE/ransack_main.c)
void TavHunt_TestKill()
{
	ref pc = GetMainCharacter();
	int idx = GetCharacterIndex(pc.TavHunt.id);
	if (idx < 0) { Mod_Log("kill: no target"); return; }
	LAi_SetCurHP(&Characters[idx], 0.0);
	PostEvent("evntQuestsCheck", 10);
}

void TavHunt_TestMoney()
{
	Mod_Log("money " + GetMainCharacter().Money);
}

// every island has a free locator for the sea group
void TavHunt_TestLocators()
{
	string s = "";
	for (int i = 0; i < TH_ISLES; i++) s = s + TavHunt_IsleId(i) + "=" + TavHunt_Locator(TavHunt_IsleId(i)) + " ";
	Mod_Log("locators: " + s);
}
