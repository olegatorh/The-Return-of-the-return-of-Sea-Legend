// Mod "Multi convoy" (multi_convoy): the tavern offers to escort a GROUP of 2-3 merchants to one colony.
// It reuses the machinery of the original single convoy (Common_Tavern.c "convoy", CharacterUtilite.c GenerateConvoyQuest / GenerateDestination / SetShipMerchant,
// quests_reaction.c "convoy_agreeded": the merchant becomes a COMPANION that cannot be dismissed, he turns hostile if the player fires at him,
// TraderHunterOnMap() sends the hunters). The merchants are companions, so they take places of the squadron (COMPANION_MAX = 4 with the flagship),
// exactly like the single convoy, and they follow the flagship at sea and on the world map through the normal companion machinery of the sea AI.
//
// State (saved with the game, all in Characters[0]):  MultiConvoy.offer / .active / .count / .city / .port / .days / .dl.year|month|day / .paytotal / .bonus / .flag
//   MultiConvoy.mK.idx (character index), .id, .state (go | dead | left | lost | arrived), .pay, .far (seconds far from the flagship)
// The merchants are characters in free slots of Characters[] above MAX_CHARACTERS (like the prisoners, which use FANTOM_PRISON_CHARACTERS), flag Characters[i].mcConvoy.
// THIS FILE IS SAVED IN cp1251 (the script loader reads mod scripts like the originals): edit it with a cp1251-aware tool. Player texts are Ukrainian; Mod_Log lines are ASCII.

int mcFrames = 0;

void ModMultiConvoy_Init()
{
	Mod_Log("multi_convoy: ready, MaxShips " + MC_Num("MaxShips", 3));
}

int MC_Num(string key, int def)
{
	return sti(Mod_Config("additional_quests", "MultiConvoy." + key, "" + def));
}

bool MC_IsActive()
{
	ref pc = GetMainCharacter();
	if (!CheckAttribute(pc, "MultiConvoy.active")) return false;
	return sti(pc.MultiConvoy.active) == 1;
}

// number (1..count) of the merchant with this character index, 0 = none of ours
int MC_FindByIndex(int idx)
{
	ref pc = GetMainCharacter();
	int n, k;
	string sk;
	if (!CheckAttribute(pc, "MultiConvoy.count")) return 0;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		if (!CheckAttribute(pc, "MultiConvoy." + sk + ".idx")) continue;
		if (sti(pc.MultiConvoy.(sk).idx) == idx) return k;
	}
	return 0;
}

string MC_State(int k)
{
	ref pc = GetMainCharacter();
	string sk = "m" + k;
	return pc.MultiConvoy.(sk).state;
}

// merchants that still sail with us
int MC_Alive()
{
	ref pc = GetMainCharacter();
	int n, k, a;
	string sk;
	if (!CheckAttribute(pc, "MultiConvoy.count")) return 0;
	n = sti(pc.MultiConvoy.count);
	a = 0;
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		if (pc.MultiConvoy.(sk).state == "go") a++;
	}
	return a;
}

// ---------------------------------------------------------------- slots of the merchant characters
int MC_FindFreeSlot()
{
	int i;
	ref ch;
	for (i = 1299; i >= MAX_CHARACTERS; i--)
	{
		makeref(ch, Characters[i]);
		if (CheckAttribute(ch, "name")) continue;
		if (CheckAttribute(ch, "mcConvoy")) continue;
		return i;
	}
	return -1;
}

void MC_ClearSlot(int i)
{
	ref ch;
	makeref(ch, Characters[i]);
	DeleteAttribute(ch, "");
	ch.index = i;
	ch.id = "";
	ch.location = "none";
	ch.location.group = "";
	ch.location.locator = "";
}

// slots of finished jobs whose ships could not be cleared at once (they were still at sea)
void MC_CollectGarbage()
{
	int i;
	ref ch;
	if (bSeaActive) return;
	for (i = 1299; i >= MAX_CHARACTERS; i--)
	{
		makeref(ch, Characters[i]);
		if (!CheckAttribute(ch, "mcConvoy")) continue;
		if (ch.mcConvoy != "old") continue;
		if (IsCompanion(ch)) continue;
		MC_ClearSlot(i);
	}
}

// ---------------------------------------------------------------- the offer
// 0 = the tavern keeper may offer the job; otherwise the reason (the dialog explains it):
// 1 a convoy is already under way, 2 fewer than 2 free places in the squadron, 3 his nation hates us, 4 bad reputation, 5 nothing found, 7 no ship
int MC_CheckOffer(ref npc)
{
	ref pc = GetMainCharacter();
	if (MC_IsActive()) return 1;
	if (CheckQuestAttribute("generate_convoy_quest_progress", "begin")) return 1;
	if (sti(pc.Ship.Type) == SHIP_NOTUSED) return 7;
	if (COMPANION_MAX - GetCompanionQuantity(pc) < 2) return 2;
	if (sti(npc.nation) != PIRATE && GetNationRelation2MainCharacter(sti(npc.nation)) == RELATION_ENEMY) return 3;
	if (isBadReputation(pc, 40)) return 4;
	if (MC_FindFreeSlot() < 0) return 5;
	return 0;
}

// forget an offer that was not accepted (clears the characters it had created)
void MC_DropOffer()
{
	ref pc = GetMainCharacter();
	int n, k;
	string sk;
	if (!CheckAttribute(pc, "MultiConvoy.offer")) return;
	if (sti(pc.MultiConvoy.offer) != 1) return;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		MC_ClearSlot(sti(pc.MultiConvoy.(sk).idx));
	}
	DeleteAttribute(pc, "MultiConvoy");
}

void MC_MakeMerchant(int slot, int k, int nation)
{
	ref sld, tmpl;
	aref aTo, aFrom;
	tmpl = characterFromID("Quest trader");
	makeref(sld, Characters[slot]);
	DeleteAttribute(sld, "");
	makearef(aTo, sld);
	makearef(aFrom, tmpl);
	CopyAttributes(aTo, aFrom);
	sld.index = slot;
	sld.id = "mc_trader_" + k;
	sld.mcConvoy = "1";
	DeleteAttribute(sld, "prev_nation");
	DeleteAttribute(sld, "NonRemovable");
	DeleteAttribute(sld, "CompanionEnemyEnable");
	DeleteAttribute(sld, "Fellows");
	sld.nation = nation;
	sld.BakNation = nation;
	sld.location = "none";
	SetFantomParam(sld);
	SetCaptanModelByEncType(sld, "trade");
	SetRandomNameToCharacter(sld);
	DeleteAttribute(sld, "Ship");
	SetShipMerchant(sld, true);
}

// creates the group (2..MaxShips, limited by the free places of the squadron) and its terms; returns the number of merchants, 0 = nothing found
int MC_MakeOffer(ref npc)
{
	ref pc = GetMainCharacter();
	ref sld;
	int nFree, maxn, n, k, slot, nation, pay, total;
	string sIsl, sOld, sDest, sPort, sk;

	MC_DropOffer();
	MC_CollectGarbage();

	nFree = COMPANION_MAX - GetCompanionQuantity(pc);
	maxn = MC_Num("MaxShips", 3);
	if (maxn > nFree) maxn = nFree;
	if (maxn < 2) return 0;
	n = 2 + rand(maxn - 2);

	nation = sti(npc.nation);
	if (nation == PIRATE)
	{
		nation = rand(3);
		if (nation == PIRATE) nation = HOLLAND;
	}

	// the destination: GenerateDestination() takes the island of the tavern from pchar.quest.destination (as GenerateConvoyQuest does)
	sOld = "";
	if (CheckAttribute(pc, "quest.destination")) sOld = pc.quest.destination;
	pc.quest.destination = GetIslandByCityName(npc.city);
	sDest = GenerateDestination(npc, nation);
	if (sOld == "") DeleteAttribute(pc, "quest.destination");
	else pc.quest.destination = sOld;
	if (sDest == "") sDest = "Nevis";
	sPort = GetPortByCityName(sDest);
	if (sPort == "") return 0;

	pc.MultiConvoy = "";
	pc.MultiConvoy.offer = 1;
	pc.MultiConvoy.active = 0;
	pc.MultiConvoy.count = n;
	pc.MultiConvoy.city = sDest;
	pc.MultiConvoy.port = sPort;
	pc.MultiConvoy.days = MC_Num("DaysMin", 20) + rand(MC_Num("DaysSpread", 10));

	total = 0;
	for (k = 1; k <= n; k++)
	{
		slot = MC_FindFreeSlot();
		if (slot < 0)
		{
			pc.MultiConvoy.count = k - 1;
			n = k - 1;
			break;
		}
		MC_MakeMerchant(slot, k, nation);
		makeref(sld, Characters[slot]);
		pay = sti(pc.rank) * 500 + sti(sld.rank) * 200 + rand(30) * 20;
		pay = pay * MC_Num("PayFactor", 100) / 100;
		sk = "m" + k;
		pc.MultiConvoy.(sk).idx = slot;
		pc.MultiConvoy.(sk).id = sld.id;
		pc.MultiConvoy.(sk).state = "go";
		pc.MultiConvoy.(sk).pay = pay;
		pc.MultiConvoy.(sk).far = 0.0;
		total = total + pay;
	}
	if (n < 2)
	{
		pc.MultiConvoy.count = n;
		MC_DropOffer();
		return 0;
	}
	pc.MultiConvoy.paytotal = total;
	pc.MultiConvoy.bonus = total * MC_Num("BonusPercent", 25) / 100;
	Mod_Log("offer: " + n + " merchants to " + sDest + ", " + pc.MultiConvoy.days + " days, pay " + total + " + bonus " + pc.MultiConvoy.bonus);
	return n;
}

// the player agreed: the merchants join the squadron, the deadline starts, the hunters may be sent
void MC_Accept()
{
	ref pc = GetMainCharacter();
	ref sld;
	int n, k, chance;
	string sk;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		sld = GetCharacter(sti(pc.MultiConvoy.(sk).idx));
		SetCompanionIndex(pc, -1, sti(sld.index));
		SetCharacterRemovable(sld, false);
		sld.CompanionEnemyEnable = true;
	}
	pc.MultiConvoy.offer = 0;
	pc.MultiConvoy.active = 1;
	pc.MultiConvoy.dl.year = GetAddingDataYear(0, 0, sti(pc.MultiConvoy.days));
	pc.MultiConvoy.dl.month = GetAddingDataMonth(0, 0, sti(pc.MultiConvoy.days));
	pc.MultiConvoy.dl.day = GetAddingDataDay(0, 0, sti(pc.MultiConvoy.days));
	// the original convoy jobs of all taverns look at this flag: only one convoy at a time
	pc.quest.generate_convoy_quest_progress = "begin";
	pc.convoy_quest = pc.MultiConvoy.city;
	pc.MultiConvoy.flag = 1;
	chance = MC_Num("HunterBase", 10) + MC_Num("HunterPerShip", 20) * n;
	if (rand(99) < chance)
	{
		TraderHunterOnMap();
		pc.MultiConvoy.hunters = 1;
		Mod_Log("hunters sent (chance " + chance + ")");
	}
	Mod_Log("accepted: " + n + " merchants to " + pc.MultiConvoy.city + ", squadron " + GetCompanionQuantity(pc));
}

// ---------------------------------------------------------------- end of a merchant / of the job
// a merchant leaves the squadron alive (arrived, left, lost): the original removal + his own nation back + out of the sea group, runs away
void MC_ReleaseShip(ref ch)
{
	string sGrp;
	RemoveCharacterCompanion(GetMainCharacter(), ch);
	// SetCompanionIndex gave the merchant the player's nation: his own comes back (a nation at war with the player makes him hostile, as for any ship)
	if (CheckAttribute(ch, "prev_nation")) ch.nation = ch.prev_nation;
	if (CheckAttribute(ch, "SeaAI.Group.Name"))
	{
		Group_DelCharacter(ch.SeaAI.Group.Name, ch.id);
		if (bSeaActive && CheckAttribute(ch, "Ship.Pos.x") && !CharacterIsDead(ch))
		{
			sGrp = "mc_free_" + ch.index;
			ch.SeaAI.Group.Name = sGrp;
			Group_AddCharacter(sGrp, ch.id);
			Group_SetGroupCommander(sGrp, ch.id);
			Group_SetTaskRunaway(sGrp);
			Group_DeleteAtEnd(sGrp);
		}
	}
}

void MC_Finish(string how)
{
	ref pc = GetMainCharacter();
	ref ch;
	int n, k, idx;
	string sk;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		idx = sti(pc.MultiConvoy.(sk).idx);
		makeref(ch, Characters[idx]);
		if (pc.MultiConvoy.(sk).state == "go")
		{
			MC_ReleaseShip(ch);
			pc.MultiConvoy.(sk).state = "left";
		}
		else
		{
			if (CheckAttribute(ch, "SeaAI.Group.Name") && !CharacterIsDead(ch)) Group_DelCharacter(ch.SeaAI.Group.Name, ch.id);
		}
		if (bSeaActive) ch.mcConvoy = "old";
		else MC_ClearSlot(idx);
	}
	if (CheckAttribute(pc, "MultiConvoy.flag"))
	{
		pc.quest.generate_convoy_quest_progress = "";
		DeleteAttribute(pc, "convoy_quest");
	}
	DeleteAttribute(pc, "MultiConvoy");
	Mod_Log("finished: " + how);
}

// merchant k is out: how = dead (sunk) | left (broke the agreement) | lost (we sailed away from him)
void MC_Lose(int k, string how)
{
	ref pc = GetMainCharacter();
	ref ch;
	string sk, nm, sSh, txt;
	sk = "m" + k;
	makeref(ch, Characters[sti(pc.MultiConvoy.(sk).idx)]);
	nm = GetFullName(ch);
	sSh = "";
	if (CheckAttribute(ch, "Ship.Name")) sSh = ch.Ship.Name;
	pc.MultiConvoy.(sk).state = how;
	if (how == "dead") txt = "Торговця " + nm + " ('" + sSh + "') потоплено!";
	if (how == "left") txt = "Торговець " + nm + " ('" + sSh + "') розірвав угоду й покинув ескадру.";
	if (how == "lost") txt = "Торговця " + nm + " ('" + sSh + "') загублено: ви відірвалися від групи.";
	Log_SetStringToLog(txt);
	if (how == "dead") RemoveCharacterCompanion(pc, ch);
	else MC_ReleaseShip(ch);
	ChangeCharacterReputation(pc, MC_Num("LossReputation", -5));
	OfficersReaction("bad");
	Mod_Log("merchant " + k + " out: " + how + ", " + MC_Alive() + " of " + pc.MultiConvoy.count + " left");
	if (MC_Alive() == 0)
	{
		Log_SetStringToLog("Усіх торговців втрачено. Угоду з купцями провалено.");
		MC_Finish("all lost");
		return;
	}
	Log_SetStringToLog("Лишилося торговців: " + MC_Alive() + " із " + pc.MultiConvoy.count + ".");
}

// ---------------------------------------------------------------- arrival at the destination port
void MC_Arrive()
{
	ref pc = GetMainCharacter();
	ref ch;
	int n, k, arrived, total, bonus, gold;
	string sk;
	n = sti(pc.MultiConvoy.count);
	arrived = 0;
	total = 0;
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		if (pc.MultiConvoy.(sk).state != "go") continue;
		makeref(ch, Characters[sti(pc.MultiConvoy.(sk).idx)]);
		if (CharacterIsDead(ch)) { MC_Lose(k, "dead"); if (!MC_IsActive()) return; continue; }
		if (GetCompanionNumber(pc, sti(ch.index)) < 0) { MC_Lose(k, "left"); if (!MC_IsActive()) return; continue; }
		MC_ReleaseShip(ch);
		pc.MultiConvoy.(sk).state = "arrived";
		arrived++;
		total = total + sti(pc.MultiConvoy.(sk).pay);
	}
	if (arrived == 0)
	{
		MC_Finish("nobody arrived");
		return;
	}
	bonus = 0;
	if (arrived == n) bonus = sti(pc.MultiConvoy.bonus);
	gold = total + bonus;
	AddMoneyToCharacter(pc, gold);
	AddCharacterExpToSkill(pc, "Sailing", 40 * arrived);
	AddCharacterExpToSkill(pc, "Leadership", 20 * arrived);
	if (arrived == n)
	{
		ChangeCharacterReputation(pc, 1);
		OfficersReaction("good");
		Log_SetStringToLog("Конвой прибув до " + GetCityName(pc.MultiConvoy.city) + ": дійшли всі " + n + " торговці. Нагорода " + gold + " золотих (премія " + bonus + ").");
	}
	else
	{
		Log_SetStringToLog("Конвой прибув до " + GetCityName(pc.MultiConvoy.city) + ": дійшли " + arrived + " із " + n + " торговців. Нагорода " + gold + " золотих.");
	}
	Mod_Log("arrived " + arrived + " of " + n + ", paid " + gold + " (bonus " + bonus + ")");
	MC_Finish("arrived " + arrived + "/" + n);
}

// the deadline: the same test as the "Timer" quest condition
bool MC_DeadlineReached()
{
	ref pc = GetMainCharacter();
	if (GetDataYear() < sti(pc.MultiConvoy.dl.year)) return false;
	if (GetDataYear() > sti(pc.MultiConvoy.dl.year)) return true;
	if (GetDataMonth() < sti(pc.MultiConvoy.dl.month)) return false;
	if (GetDataMonth() > sti(pc.MultiConvoy.dl.month)) return true;
	if (GetDataDay() < sti(pc.MultiConvoy.dl.day)) return false;
	return true;
}

// time is up: like the timeout of the single convoy (hunter score of the merchants' nation, reputation, officers), the merchants disperse
void MC_Timeout()
{
	ref pc = GetMainCharacter();
	ref ch;
	int n, k;
	string sk;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		if (pc.MultiConvoy.(sk).state != "go") continue;
		makeref(ch, Characters[sti(pc.MultiConvoy.(sk).idx)]);
		ChangeCharacterHunterScore(pc, NationShortName(sti(ch.BakNation)) + "hunter", 10 + rand(10));
		break;
	}
	OfficersReaction("bad");
	ChangeCharacterReputation(pc, -10);
	Log_SetStringToLog("Строк вийшов: купці не дочекалися вас і розійшлися. Угоду провалено.");
	MC_Finish("timeout");
}

// ---------------------------------------------------------------- engine events
#event_handler("ShpDead", "MC_OnShipDead");
void MC_OnShipDead()
{
	int idx = GetEventData();
	int k;
	if (!MC_IsActive()) return;
	if (idx == GetMainCharacterIndex())
	{
		Log_SetStringToLog("Ваш корабель потоплено: купці лишилися без охорони, угоду провалено.");
		MC_Finish("flagship sunk");
		return;
	}
	k = MC_FindByIndex(idx);
	if (k == 0) return;
	if (MC_State(k) != "go") return;
	MC_Lose(k, "dead");
}

#event_handler("EventLoadLocation", "MC_OnLocationLoad");
void MC_OnLocationLoad()
{
	ref pc = GetMainCharacter();
	if (!MC_IsActive()) return;
	if (pc.location != pc.MultiConvoy.port) return;
	if (CharacterIsDead(pc)) return;
	MC_Arrive();
}

#event_handler("NextDay", "MC_OnNextDay");
void MC_OnNextDay()
{
	if (!MC_IsActive()) return;
	if (MC_DeadlineReached()) MC_Timeout();
}

// at sea, about twice a second: a merchant that is no longer our companion (he turned hostile after our fire) or stays far behind is lost
#event_handler("frame", "MC_OnFrame");
void MC_OnFrame()
{
	if (!bSeaActive) return;
	mcFrames++;
	if (mcFrames < 30) return;
	mcFrames = 0;
	if (!MC_IsActive()) return;
	MC_CheckGroup();
}

void MC_CheckGroup()
{
	ref pc = GetMainCharacter();
	ref ch;
	int n, k;
	float d, fFar;
	string sk;
	n = sti(pc.MultiConvoy.count);
	for (k = 1; k <= n; k++)
	{
		sk = "m" + k;
		if (pc.MultiConvoy.(sk).state != "go") continue;
		makeref(ch, Characters[sti(pc.MultiConvoy.(sk).idx)]);
		if (CharacterIsDead(ch)) continue;
		if (GetCompanionNumber(pc, sti(ch.index)) < 0)
		{
			MC_Lose(k, "left");
			if (!MC_IsActive()) return;
			continue;
		}
		if (!CheckAttribute(ch, "Ship.Pos.x")) continue;
		d = Ship_GetDistance2D(pc, ch);
		fFar = stf(pc.MultiConvoy.(sk).far);
		if (d > MC_Num("AbandonDistance", 3000)) fFar = fFar + 0.48;
		else fFar = 0.0;
		pc.MultiConvoy.(sk).far = fFar;
		if (fFar > MC_Num("AbandonSeconds", 120))
		{
			MC_Lose(k, "lost");
			if (!MC_IsActive()) return;
		}
	}
}

// ---------------------------------------------------------------- texts for the dialogs
string MC_StatusText()
{
	ref pc = GetMainCharacter();
	string s;
	s = "Я веду " + pc.MultiConvoy.count + " торговців до міста " + GetCityName(pc.MultiConvoy.city) + ". Строк - до " + pc.MultiConvoy.dl.day + "." + pc.MultiConvoy.dl.month + "." + pc.MultiConvoy.dl.year +
		". Живих: " + MC_Alive() + " із " + pc.MultiConvoy.count + ". Нагорода: " + pc.MultiConvoy.paytotal + " золотих" + ", премія " + pc.MultiConvoy.bonus + ", якщо дійдуть усі.";
	return s;
}

// ---------------------------------------------------------------- test helpers (docs/TESTING.md hooks: --call=...)
void MC_TestSave(string name)
{
	SaveEngineState(name);
}

void MC_TestLoad(string name)
{
	SetEventHandler("evntLoad", "LoadGame", 1);
	PostEvent("evntLoad", 0, "s", "SAVE\" + name);
	Event("evntPreLoad");
}
