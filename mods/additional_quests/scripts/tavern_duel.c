// Mod "tavern_duel": a sword duel in the street outside a tavern (see mods/tavern_duel/README.md).
// The dialog answers come from patches/*.patch (Common_Tavern.c, Habitue_dialog.c) and call TavDuel_Node; the fight itself is driven by a small
// state machine ticking every 300 ms (event evnt_TavDuel_Tick). State lives in Characters[0].TavernDuel.* (saved with the game):
//   state: "" (none) / go (dialog accepted) / walk (reloading to the street) / wait (countdown) / fight / yield (opponent asks mercy) / lost (the player is down)
// Mod_Log lines are ASCII (tests grep them); everything the player sees (Log_Info, dialogs) is Ukrainian.

#event_handler("evnt_TavDuel_Tick", "TavDuel_Tick");

void TavDuel_Init()
{
	Mod_Log("tavern duel: ready");
}

int TavDuel_Cfg(string key, int def)
{
	return sti(Mod_Config("additional_quests", "TavernDuel." + key, "" + def));
}

string TavDuel_State()
{
	ref PChar = GetMainCharacter();
	if (!CheckAttribute(PChar, "TavernDuel.state")) return "";
	return PChar.TavernDuel.state;
}

// stake of a level 1..3 in gold (level 4 = honour, no gold); grows with the rank of the player: +RankPct per cent per rank, at most MaxPct
int TavDuel_Stake(int level)
{
	ref PChar = GetMainCharacter();
	int base = 0;
	int step = 10;
	int pct;
	int v;
	if (level == 1) { base = TavDuel_Cfg("Stake1", 100); step = 10; }
	if (level == 2) { base = TavDuel_Cfg("Stake2", 500); step = 50; }
	if (level == 3) { base = TavDuel_Cfg("Stake3", 2000); step = 100; }
	if (base <= 0) return 0;
	pct = 100 + (sti(PChar.rank) - 1) * TavDuel_Cfg("RankPct", 10);
	if (pct > TavDuel_Cfg("MaxPct", 350)) pct = TavDuel_Cfg("MaxPct", 350);
	v = base * pct / 100;
	v = (v / step) * step;
	if (v < step) v = step;
	return v;
}

// days left until the next duel is allowed (0 = allowed)
int TavDuel_CooldownLeft()
{
	ref PChar = GetMainCharacter();
	int left;
	if (!CheckAttribute(PChar, "TavernDuel.control_day")) return 0;
	left = TavDuel_Cfg("Cooldown", 3) - GetQuestPastDayParam("TavernDuel");
	if (left < 0) left = 0;
	return left;
}

void TavDuel_StartCooldown()
{
	SaveCurrentQuestDateParam("TavernDuel");
}

// the way from a tavern to the street: the first reload that leads to a location of type "town"; stored in PChar.TavernDuel.town / emerge / door
int TavDuel_FindExit(string tavern)
{
	ref PChar = GetMainCharacter();
	int li = FindLocation(tavern);
	int n;
	int i;
	int gi;
	aref rls;
	aref rl;
	string go;
	if (li < 0) return 0;
	if (findSubStr(tavern, "brothel", 0) >= 0) return 0;
	makearef(rls, Locations[li].reload);
	n = GetAttributesNum(rls);
	for (i = 0; i < n; i++)
	{
		rl = GetAttributeN(rls, i);
		go = "";
		if (CheckAttribute(rl, "go")) go = rl.go;
		if (go == "") continue;
		if (!CheckAttribute(rl, "emerge")) continue;
		gi = FindLocation(go);
		if (gi < 0) continue;
		if (!CheckAttribute(&Locations[gi], "type")) continue;
		if (Locations[gi].type != "town") continue;
		PChar.TavernDuel.town = go;
		PChar.TavernDuel.emerge = rl.emerge;
		PChar.TavernDuel.door = rl.name;
		return 1;
	}
	return 0;
}

// "ok" or the reason why a duel cannot be offered now: active / noblade / cooldown / enemy / noexit
string TavDuel_Check(ref NPChar)
{
	ref PChar = GetMainCharacter();
	string st = TavDuel_State();
	if (st != "")
	{
		// a dialog is open, so a duel that is "in progress" can only be a leftover (a loaded save, a failed reload): sweep it
		TavDuel_Sweep(1);
		if (TavDuel_State() != "") return "active";
	}
	if (!CheckAttribute(PChar, "equip.blade")) return "noblade";
	if (TavDuel_CooldownLeft() > 0) return "cooldown";
	if (CheckAttribute(NPChar, "nation"))
	{
		if (GetNationRelation2MainCharacter(sti(NPChar.nation)) == RELATION_ENEMY) return "enemy";
	}
	if (TavDuel_FindExit(PChar.location) == 0) return "noexit";
	return "ok";
}

string TavDuel_RefuseText(string why)
{
	if (why == "active") return "Ти ж уже домовився про дуель! Нічого не плутай, капітане.";
	if (why == "noblade") return "Ти ж без клинка! Спершу озбройся, а тоді шукай охочих до дуелі.";
	if (why == "cooldown") return "Не так швидко, капітане. Після останньої дуелі ще не минуло й " + TavDuel_Cfg("Cooldown", 3) + " днів, а в нас тут не бійня. Заходь згодом.";
	if (why == "enemy") return "З тобою? Тебе в цьому місті розшукує варта. Хто стане битися з ворогом короны, коли поруч стоять солдати?";
	return "Тут нікуди вийти на дуель. Знайди інше місце.";
}

// A hot head who wants a duel for the stake: a dialog node of the tavern keeper or of a patron (the patches call this).
void TavDuel_Node(string node, ref d, aref Link, ref NPChar)
{
	ref PChar = GetMainCharacter();
	string why;
	int lvl = 0;
	int stake;
	bool hab = false;
	if (CheckAttribute(NPChar, "Dialog.Filename"))
	{
		if (NPChar.Dialog.Filename == "Habitue_dialog.c") hab = true;
	}

	if (node == "tavduel_h_insult")
	{
		d.Text = "Що-о?! Рвань?! Ти назвав мене рванню, сухопутний щуре?! Ну все, тепер тільки шпагами! Виходь надвір, я навчу тебе ввічливості!";
		Link.l1 = "Ходімо. Але чесно: тільки шпаги, і по ставці.";
		Link.l1.go = "tavduel_stakes";
		Link.l2 = "Охолонь, друже. З п'яницями я не б'юся.";
		Link.l2.go = "exit";
		return;
	}

	if (node == "tavduel_stakes")
	{
		why = TavDuel_Check(NPChar);
		if (why != "ok")
		{
			d.Text = TavDuel_RefuseText(why);
			Mod_Log("tavern duel: offer refused (" + why + ")");
			Link.l1 = "Зрозуміло.";
			Link.l1.go = "exit";
			return;
		}
		if (hab) d.Text = "Хочеш спробувати мою шпагу? Гаразд, але не тут: я не люблю бруду на підлозі. Виходь на вулицю, де нас ніхто не зупинить. Тільки клинки, без пістолів; кому першому стане кепсько, той і програв. Яка ставка?";
		else d.Text = "Дуель? У моїй залі - ні за що, шпаги й посуд погано сумісні. Але на вулиці коло дверей завжди знайдеться хтось, у кого свербить рука. Тільки клинки, без пістолів; хто першим опуститься до кривавої межі, той програв, і ставка — переможцю. Яка ставка?";
		Link.l1 = "Дрібна: " + TavDuel_Stake(1) + " золотих.";
		Link.l1.go = "tavduel_pick1";
		Link.l2 = "Серйозна: " + TavDuel_Stake(2) + " золотих.";
		Link.l2.go = "tavduel_pick2";
		Link.l3 = "Велика: " + TavDuel_Stake(3) + " золотих.";
		Link.l3.go = "tavduel_pick3";
		Link.l4 = "Без грошей, за честь. Проти найславетнішого фехтувальника острова.";
		Link.l4.go = "tavduel_pick4";
		Link.l5 = "Я передумав.";
		Link.l5.go = "exit";
		return;
	}

	if (node == "tavduel_pick1") lvl = 1;
	if (node == "tavduel_pick2") lvl = 2;
	if (node == "tavduel_pick3") lvl = 3;
	if (node == "tavduel_pick4") lvl = 4;
	if (lvl > 0)
	{
		stake = TavDuel_Stake(lvl);
		if (stake > 0 && sti(PChar.money) < stake)
		{
			d.Text = "Постривай! У тебе при собі лише " + sti(PChar.money) + " золотих, а ставка — " + stake + ". Гроші наперед, капітане: на вулиці розмовляти про борги ніколи.";
			Mod_Log("tavern duel: offer refused (not enough gold)");
			Link.l1 = "Маєш рацію.";
			Link.l1.go = "tavduel_stakes";
			Link.l2 = "Гаразд, піду.";
			Link.l2.go = "exit";
			return;
		}
		PChar.TavernDuel.pickLevel = lvl;
		if (lvl == 4) d.Text = "Честь і слава, без жодної монети! Проти нього виходять лише ті, хто певен у собі: це найсильніший шпажист у цих водах. Переможеш — про тебе заговорять у кожній таверні, програєш — теж заговорять. Згоден?";
		else d.Text = "Домовились: ставка " + stake + " золотих, гроші віддаєш, як вийдеш на вулицю. Правила прості: тільки шпаги, пістолі секунданти заберуть, тікати не можна — хто втече, той програв і ставка його. Коли суперник просить пощади — вирішуєш ти. Згоден?";
		Link.l1 = "Згоден. Веди.";
		Link.l1.go = "tavduel_go";
		Link.l2 = "Ні, я передумав.";
		Link.l2.go = "exit";
		return;
	}
}

// the patron's own answer: shown for a drunk (the brawler type) who is able to fight, 1 = offer the duel
int TavDuel_HabitueOffer(ref NPChar)
{
	if (AQ_On("TavernDuel") == 0) return 0;
	if (!CheckAttribute(NPChar, "quest.last_theme")) return 0;
	if (NPChar.quest.last_theme != "0") return 0;
	if (TavDuel_Check(NPChar) != "ok") return 0;
	return 1;
}

// a drunk who was called "rabble" by the player may take offence and challenge him: the node the refusal of a drink leads to
string TavDuel_RefuseDrinkNode(ref NPChar)
{
	if (AQ_On("TavernDuel") == 0) return "exit";
	if (TavDuel_Check(NPChar) != "ok") return "exit";
	if (rand(99) >= TavDuel_Cfg("ProvokePct", 40)) return "exit";
	return "tavduel_h_insult";
}

// ---------------------------------------------------------------------------------------------------------------------
// the gun of the player is taken for the duel (swords only) and given back afterwards
void TavDuel_TakeGun()
{
	ref PChar = GetMainCharacter();
	if (CheckAttribute(PChar, "equip.gun"))
	{
		PChar.TavernDuel.gun = PChar.equip.gun;
		RemoveCharacterEquip(PChar, GUN_ITEM_TYPE);
		Mod_Log("tavern duel: the pistol is taken for the duel");
		Log_Info("Секунданти забрали ваш пістоль: у дуелі тільки шпаги.");
	}
}

void TavDuel_ReturnGun()
{
	ref PChar = GetMainCharacter();
	string g;
	if (!CheckAttribute(PChar, "TavernDuel.gun")) return;
	g = PChar.TavernDuel.gun;
	if (g != "")
	{
		if (CheckCharacterItem(PChar, g) && !CheckAttribute(PChar, "equip.gun")) EquipCharacterByItem(PChar, g);
	}
	DeleteAttribute(PChar, "TavernDuel.gun");
	Mod_Log("tavern duel: the pistol is returned");
}

// the officers stand still during the duel (otherwise they would help)
void TavDuel_HoldOfficers(int hold)
{
	ref PChar = GetMainCharacter();
	int i;
	int idx;
	for (i = 1; i < 4; i++)
	{
		idx = GetOfficersIndex(PChar, i);
		if (idx < 0) continue;
		if (Characters[idx].location != PChar.location) continue;
		if (hold == 1)
		{
			LAi_SetStayType(GetCharacter(idx));
			PChar.TavernDuel.held = "1";
		}
		else
		{
			if (CheckAttribute(PChar, "TavernDuel.held")) LAi_SetOfficerType(GetCharacter(idx));
		}
	}
	if (hold == 0) DeleteAttribute(PChar, "TavernDuel.held");
}

void TavDuel_ClearPlayer()
{
	ref PChar = GetMainCharacter();
	if (CheckAttribute(PChar, "chr_ai.hpchecker")) LAi_RemoveCheckMinHP(PChar);
	if (CheckAttribute(PChar, "TavernDuel.checker"))
	{
		LAi_SetImmortal(PChar, false);       // the checker made the player unhurtable when it fired
		DeleteAttribute(PChar, "TavernDuel.checker");
	}
}

int TavDuel_OppIdx()
{
	ref PChar = GetMainCharacter();
	int idx;
	if (!CheckAttribute(PChar, "TavernDuel.oppIdx")) return -1;
	idx = sti(PChar.TavernDuel.oppIdx);
	if (idx < 0) return -1;
	if (Characters[idx].id != PChar.TavernDuel.oppId) return -1;
	if (Characters[idx].location != PChar.TavernDuel.town) return -1;
	return idx;
}

// release the spectators (they stood still as actors)
void TavDuel_ReleaseSpectators()
{
	ref PChar = GetMainCharacter();
	int i;
	int idx;
	string an;
	string an2;
	for (i = 0; i < 6; i++)
	{
		an = "spec" + i;
		an2 = "specId" + i;
		if (!CheckAttribute(PChar, "TavernDuel." + an)) continue;
		idx = sti(PChar.TavernDuel.(an));
		if (Characters[idx].id == PChar.TavernDuel.(an2) && Characters[idx].location == PChar.location)
		{
			LAi_SetCitizenType(GetCharacter(idx));
		}
	}
}

// the end of every duel: gear back, flags off, the state erased; refund = 1 gives the stake back (a void duel)
void TavDuel_Cleanup(int refund)
{
	ref PChar = GetMainCharacter();
	int pot = 0;
	if (CheckAttribute(PChar, "TavernDuel.pot")) pot = sti(PChar.TavernDuel.pot);
	if (refund == 1 && pot > 0) AddMoneyToCharacter(PChar, pot);
	TavDuel_ClearPlayer();
	TavDuel_ReturnGun();
	TavDuel_HoldOfficers(0);
	if (TavDuel_State() != "" && PChar.location == PChar.TavernDuel.town) TavDuel_ReleaseSpectators();
	DeleteAttribute(PChar, "TavernDuel.state");
	DeleteAttribute(PChar, "TavernDuel.pot");
	DeleteAttribute(PChar, "TavernDuel.oppIdx");
	DeleteAttribute(PChar, "TavernDuel.oppId");
	DeleteAttribute(PChar, "TavernDuel.spec0");
	DeleteAttribute(PChar, "TavernDuel.spec1");
	DeleteAttribute(PChar, "TavernDuel.spec2");
	DeleteAttribute(PChar, "TavernDuel.spec3");
	DeleteAttribute(PChar, "TavernDuel.spec4");
	DeleteAttribute(PChar, "TavernDuel.spec5");
}

// a leftover state of an unfinished duel (the engine events do not survive a load): cancel it, the stake comes back
int TavDuel_Sweep(int force)
{
	ref PChar = GetMainCharacter();
	string st = TavDuel_State();
	int stale = 0;
	if (st == "") return 0;
	if (force == 1)
	{
		if (st == "go" || st == "walk" || st == "wake") stale = 1;      // these last a moment and never overlap with an open dialog
		if (st == "wait" || st == "fight" || st == "yield" || st == "lost")
		{
			if (PChar.location != PChar.TavernDuel.town) stale = 1;
			else { if (TavDuel_OppIdx() < 0) stale = 1; }
		}
	}
	if (stale == 1)
	{
		Mod_Log("tavern duel: a leftover duel (state " + st + ") is cancelled, stake returned");
		TavDuel_Cleanup(1);
		return 1;
	}
	return 0;
}

// ---------------------------------------------------------------------------------------------------------------------
// accepted in the dialog: the real work starts after the dialog is closed (AddDialogExitQuest -> CallFunctionParam)
void TavDuel_Commit(ref NPChar)
{
	ref PChar = GetMainCharacter();
	int lvl = sti(PChar.TavernDuel.pickLevel);
	int stake = TavDuel_Stake(lvl);
	if (TavDuel_State() != "") return;
	if (stake > 0 && sti(PChar.money) < stake) return;
	if (TavDuel_FindExit(PChar.location) == 0) return;
	PChar.TavernDuel.state = "go";
	PChar.TavernDuel.level = lvl;
	PChar.TavernDuel.stake = stake;
	PChar.TavernDuel.tavern = PChar.location;
	PChar.TavernDuel.byPatron = "0";
	if (CheckAttribute(NPChar, "Dialog.Filename"))
	{
		if (NPChar.Dialog.Filename == "Habitue_dialog.c") PChar.TavernDuel.byPatron = "1";
	}
	PChar.GenQuest.CallFunctionParam = "TavDuel_ToStreet";
	AddDialogExitQuest("CallFunctionParam");
	Mod_Log("tavern duel: accepted, level " + lvl + ", stake " + stake);
}

void TavDuel_ToStreet()
{
	ref PChar = GetMainCharacter();
	int stake = sti(PChar.TavernDuel.stake);
	if (TavDuel_State() != "go") return;
	if (stake > 0 && sti(PChar.money) < stake)
	{
		TavDuel_Cleanup(0);
		return;
	}
	AddMoneyToCharacter(PChar, -stake);
	PChar.TavernDuel.pot = stake;
	TavDuel_TakeGun();
	PChar.TavernDuel.state = "walk";
	Log_Info("Ви виходите на вулицю.");
	PChar.GenQuest.CallFunctionParam = "TavDuel_Arrive";
	if (DoQuestReloadToLocation(PChar.TavernDuel.town, "reload", PChar.TavernDuel.emerge, "CallFunctionParam") == false)
	{
		Mod_Log("tavern duel: reload to the street failed, duel cancelled");
		TavDuel_Cleanup(1);
	}
}

// a locator of the group "goto" whose distance from (px, pz) is closest to want; used = "|name|name|" are skipped
string TavDuel_PickLocator(float px, float pz, float want, string used)
{
	string at = "locators.goto";
	aref grp;
	int num;
	int i;
	int j = -1;
	float best = 1000000000.0;
	float lx;
	float ly;
	float lz;
	float dx;
	float dz;
	float dd;
	aref loc;
	string nm;
	if (IsEntity(loadedLocation) != true) return "";
	if (CheckAttribute(loadedLocation, at) == 0) return "";
	makearef(grp, loadedLocation.(at));
	num = GetAttributesNum(grp);
	for (i = 0; i < num; i++)
	{
		loc = GetAttributeN(grp, i);
		nm = GetAttributeName(loc);
		if (findSubStr(used, "|" + nm + "|", 0) >= 0) continue;
		lx = stf(loc.x);
		ly = stf(loc.y);
		lz = stf(loc.z);
		if (!CheckLocationPosition(loadedLocation, lx, ly, lz)) continue;
		dx = px - lx;
		dz = pz - lz;
		dd = dx * dx + dz * dz - want * want;
		if (dd < 0.0) dd = -dd;
		if (dd < best)
		{
			best = dd;
			j = i;
		}
	}
	if (j < 0) return "";
	return GetAttributeName(GetAttributeN(grp, j));
}

// called right after the street is loaded: the opponent and the spectators appear, a short countdown follows
void TavDuel_Arrive()
{
	ref PChar = GetMainCharacter();
	ref sld;
	ref sp;
	int lvl = sti(PChar.TavernDuel.level);
	int bonus = 0;
	int i;
	int nSpec;
	int idx;
	float px;
	float py;
	float pz;
	float ox;
	float oz;
	float mx;
	float mz;
	string loc;
	string loc2;
	string used = "|";
	string model;
	string an;
	string an2;
	if (TavDuel_State() != "walk") return;
	if (PChar.location != PChar.TavernDuel.town)
	{
		Mod_Log("tavern duel: the street is not loaded, duel cancelled");
		TavDuel_Cleanup(1);
		return;
	}
	GetCharacterPos(PChar, &px, &py, &pz);
	loc = TavDuel_PickLocator(px, pz, 9.0, used);
	if (loc == "")
	{
		Mod_Log("tavern duel: no place for the opponent, duel cancelled");
		TavDuel_Cleanup(1);
		return;
	}
	used = used + loc + "|";
	// the model: a brawler (pirate types) or the famous fencer (an officer of the nation of the town)
	model = "pirat" + (1 + rand(8));
	if (lvl == 4)
	{
		model = "corsair1_" + (1 + rand(2));
		i = GetLocationNation(loadedLocation);
		if (i >= 0 && i != PIRATE) model = "offic_" + NationShortName(i);
	}
	sld = LAi_CreateFantomCharacter(model, "goto", loc);
	if (CheckAttribute(sld, "location.locator") == 0 || sld.location.locator == "")
	{
		Mod_Log("tavern duel: the opponent could not be created, duel cancelled");
		TavDuel_Cleanup(1);
		return;
	}
	// skills scale with the rank of the player (CalculateAppropriateSkills), the stake level adds a bonus; swords only, no potions
	if (lvl == 1) bonus = TavDuel_Cfg("Bonus1", -2);
	if (lvl == 2) bonus = TavDuel_Cfg("Bonus2", 0);
	if (lvl == 3) bonus = TavDuel_Cfg("Bonus3", 3);
	if (lvl == 4) bonus = TavDuel_Cfg("Bonus4", 6);
	sld.RankBonus = bonus;
	CalculateAppropriateSkills(sld);
	DeleteAttribute(sld, "RankBonus");
	SetFantomHP(sld);
	DeleteAttribute(sld, "Items");
	LAi_NPC_Equip(sld, sti(sld.rank), true, false);
	for (i = 1; i < 6; i++) DeleteAttribute(sld, "items.potion" + i);
	DeleteAttribute(sld, "items.pistol1");
	LAi_NoRebirthEnable(sld);
	sld.Dialog.Filename = "TavernDuel_dialog.c";
	sld.Dialog.CurrentNode = "First time";
	sld.Dialog.TempNode = "First time";
	sld.greeting = "";
	LAi_SetActorType(sld);
	LAi_group_MoveCharacter(sld, "TAVDUEL");
	LAi_ActorTurnToCharacter(sld, PChar);
	idx = sti(sld.index);
	PChar.TavernDuel.oppIdx = idx;
	PChar.TavernDuel.oppId = sld.id;
	if (lvl == 4) Log_Info("На вас чекає славетний фехтувальник " + GetFullName(sld) + ". Ставка — честь.");
	else Log_Info("На вас чекає " + GetFullName(sld) + ". Ставка: " + PChar.TavernDuel.stake + " золотих.");
	Mod_Log("tavern duel: opponent " + idx + " rank " + sld.rank + " blade " + sld.equip.blade + " at " + loc);

	// spectators: citizens on the ring around the middle of the duel
	GetCharacterPos(sld, &ox, &py, &oz);
	mx = (px + ox) / 2.0;
	mz = (pz + oz) / 2.0;
	nSpec = TavDuel_Cfg("Spectators", 3);
	if (nSpec > 6) nSpec = 6;
	for (i = 0; i < nSpec; i++)
	{
		loc2 = TavDuel_PickLocator(mx, mz, 7.0, used);
		if (loc2 == "") break;
		used = used + loc2 + "|";
		sp = LAi_CreateFantomCharacter("man" + (1 + rand(5)), "goto", loc2);
		if (CheckAttribute(sp, "location.locator") == 0 || sp.location.locator == "") continue;
		LAi_SetActorType(sp);
		LAi_ActorTurnToCharacter(sp, sld);
		an = "spec" + i;
		an2 = "specId" + i;
		PChar.TavernDuel.(an) = sp.index;
		PChar.TavernDuel.(an2) = sp.id;
	}
	Mod_Log("tavern duel: spectators placed");
	TavDuel_HoldOfficers(1);
	PChar.TavernDuel.state = "wait";
	PChar.TavernDuel.t = TavDuel_Cfg("CountdownSec", 4);
	PostEvent("evnt_TavDuel_Tick", 300);
}

// both fighters get a hit-point floor (the yield threshold): at that point the blow is stopped, the fighter becomes unhurtable and the state machine notices
void TavDuel_Begin()
{
	ref PChar = GetMainCharacter();
	int oi = TavDuel_OppIdx();
	ref sld;
	float pct = TavDuel_Cfg("YieldPct", 15) / 100.0;
	if (oi < 0)
	{
		Mod_Log("tavern duel: opponent lost before the start, duel void");
		TavDuel_Cleanup(1);
		return;
	}
	sld = GetCharacter(oi);
	LAi_SetCheckMinHP(PChar, LAi_GetCharacterMaxHP(PChar) * pct, true, "");
	PChar.TavernDuel.checker = "1";
	LAi_SetCheckMinHP(sld, LAi_GetCharacterMaxHP(sld) * pct, true, "");
	PChar.TavernDuel.state = "fight";
	LAi_group_MoveCharacter(sld, "TAVDUEL");
	LAi_SetFightMode(PChar, true);
	LAi_group_FightGroups("TAVDUEL", LAI_GROUP_PLAYER, true);
	Log_Info("Дуель почалася! Клинки з піхов!");
	Mod_Log("tavern duel: the fight begins");
}

// ---------------------------------------------------------------------------------------------------------------------
// the opponent is hurt to the threshold: he stops and asks for mercy (dialog TavernDuel_dialog.c)
void TavDuel_OppDown()
{
	ref PChar = GetMainCharacter();
	int oi = TavDuel_OppIdx();
	ref sld;
	if (oi < 0) return;
	sld = GetCharacter(oi);
	PChar.TavernDuel.state = "yield";
	PChar.TavernDuel.t = 0;
	TavDuel_ClearPlayer();
	LAi_SetFightMode(PChar, false);
	LAi_group_SetRelation("TAVDUEL", LAI_GROUP_PLAYER, LAI_GROUP_NEITRAL);
	LAi_group_MoveCharacter(sld, "TAVDUEL_END");
	LAi_SetActorType(sld);
	sld.Dialog.CurrentNode = "First time";
	Mod_Log("tavern duel: the opponent yields");
	LAi_ActorDialogNow(sld, PChar, "", -1);
}

// the player is hurt to the threshold: the duel is lost
void TavDuel_PlayerDown()
{
	ref PChar = GetMainCharacter();
	int oi = TavDuel_OppIdx();
	ref sld;
	PChar.TavernDuel.state = "lost";
	PChar.TavernDuel.t = 0;
	LAi_SetImmortal(PChar, true);
	PChar.TavernDuel.checker = "1";
	LAi_SetFightMode(PChar, false);
	LAi_group_SetRelation("TAVDUEL", LAI_GROUP_PLAYER, LAI_GROUP_NEITRAL);
	Mod_Log("tavern duel: the player is down");
	if (oi < 0)
	{
		TavDuel_LostExit();
		return;
	}
	sld = GetCharacter(oi);
	LAi_group_MoveCharacter(sld, "TAVDUEL_END");
	LAi_SetActorType(sld);
	sld.Dialog.CurrentNode = "Victor";
	LAi_ActorDialogNow(sld, PChar, "", -1);
}

// the opponent's dialog closed after the defeat: the player wakes up in the tavern
void TavDuel_LostExit()
{
	ref PChar = GetMainCharacter();
	if (TavDuel_State() != "lost") return;
	PChar.TavernDuel.state = "wake";
	PChar.GenQuest.CallFunctionParam = "TavDuel_WakeUp";
	if (DoQuestReloadToLocation(PChar.TavernDuel.tavern, "reload", PChar.TavernDuel.door, "CallFunctionParam") == false)
	{
		Mod_Log("tavern duel: reload to the tavern failed");
		TavDuel_WakeUp();
	}
}

void TavDuel_WakeUp()
{
	ref PChar = GetMainCharacter();
	int lvl = sti(PChar.TavernDuel.level);
	int pot = sti(PChar.TavernDuel.pot);
	float mx;
	if (TavDuel_State() != "wake") return;
	TavDuel_ClearPlayer();
	mx = LAi_GetCharacterMaxHP(PChar);
	LAi_SetCurHP(PChar, mx * 0.4);
	TavDuel_ReturnGun();
	TavDuel_HoldOfficers(0);
	WaitDate("", 0, 0, 0, 3, 0);
	if (lvl == 4) ChangeCharacterReputation(PChar, -TavDuel_Cfg("HonourLoseRep", 2));
	if (pot > 0) Log_Info("Ви приходите до тями в таверні: голова гуде, кишеня легша на " + pot + " золотих.");
	else Log_Info("Ви приходите до тями в таверні: болить усе, а слава фехтувальника дістається іншому.");
	TavDuel_StartCooldown();
	Mod_Log("tavern duel: the player lost, woke up in the tavern, stake " + pot + " lost");
	TavDuel_Cleanup(0);
}

// mercy dialog result: 1 = spared, 0 = finished off
void TavDuel_Win(int spare)
{
	ref PChar = GetMainCharacter();
	int lvl = sti(PChar.TavernDuel.level);
	int pot = sti(PChar.TavernDuel.pot);
	int oi = TavDuel_OppIdx();
	ref sld;
	int exp;
	if (TavDuel_State() != "yield") return;
	if (pot > 0) AddMoneyToCharacter(PChar, pot * 2);
	exp = 25 * lvl;
	AddCharacterExpToSkill(PChar, "Fencing", exp);
	if (lvl == 4) ChangeCharacterReputation(PChar, TavDuel_Cfg("HonourWinRep", 3));
	if (oi >= 0)
	{
		sld = GetCharacter(oi);
		LAi_SetImmortal(sld, false);
		if (CheckAttribute(sld, "chr_ai.hpchecker")) LAi_RemoveCheckMinHP(sld);
		if (spare == 1)
		{
			ChangeCharacterReputation(PChar, TavDuel_Cfg("SpareRep", 2));
			sld.Dialog.CurrentNode = "After";
			sld.Dialog.TempNode = "After";
			LAi_SetCitizenType(sld);
			LAi_group_MoveCharacter(sld, "TAVDUEL_END");
		}
		else
		{
			ChangeCharacterReputation(PChar, -TavDuel_Cfg("KillRep", 3));
			LAi_KillCharacter(sld);
		}
	}
	if (pot > 0) Log_Info("Ви виграли дуель і забрали " + pot * 2 + " золотих (вашу ставку й ставку суперника).");
	else Log_Info("Ви виграли дуель. Про ваше мистецтво заговорять у таверні.");
	if (spare == 1) Mod_Log("tavern duel: the player won, spared the opponent, payout " + pot * 2);
	else Mod_Log("tavern duel: the player won, finished the opponent, payout " + pot * 2);
	TavDuel_StartCooldown();
	TavDuel_Cleanup(0);
}

void TavDuel_Spare()
{
	TavDuel_Win(1);
}

void TavDuel_Kill()
{
	TavDuel_Win(0);
}

// the player ran away: the duel is lost, the stake is gone, the name is soiled
void TavDuel_Fled()
{
	ref PChar = GetMainCharacter();
	int pot = sti(PChar.TavernDuel.pot);
	Log_Info("Ви втекли з поля дуелі. Усі бачили вашу ганьбу: ставку програно, а честь заплямовано.");
	ChangeCharacterReputation(PChar, -TavDuel_Cfg("FleeRep", 2));
	Mod_Log("tavern duel: the player fled, stake " + pot + " lost");
	TavDuel_StartCooldown();
	TavDuel_Cleanup(0);
}

void TavDuel_Void(string why, string code)
{
	ref PChar = GetMainCharacter();
	Log_Info("Дуель скасовано: " + why + ". Ставку повернуто.");
	Mod_Log("tavern duel: void (" + code + "), stake returned");
	TavDuel_StartCooldown();
	TavDuel_Cleanup(1);
}

// ---------------------------------------------------------------------------------------------------------------------
void TavDuel_Tick()
{
	ref PChar = GetMainCharacter();
	string st = TavDuel_State();
	int oi;
	ref sld;
	float t;
	if (st == "" || st == "go" || st == "walk" || st == "wake") return;      // nothing to watch (the chain restarts at the next arrival)

	if (st == "wait" || st == "fight")
	{
		if (PChar.location != PChar.TavernDuel.town)
		{
			if (st == "wait") TavDuel_Cleanup(1);
			else TavDuel_Fled();
			return;
		}
		oi = TavDuel_OppIdx();
		if (oi < 0)
		{
			TavDuel_Void("суперник зник", "opponent gone");
			return;
		}
		sld = GetCharacter(oi);
		if (LAi_IsDead(sld))
		{
			TavDuel_Void("суперника вбито стороннім", "opponent killed by a third party");
			return;
		}
	}

	if (st == "wait")
	{
		t = stf(PChar.TavernDuel.t) - 0.3;
		PChar.TavernDuel.t = t;
		if (t <= 0.0) TavDuel_Begin();
	}
	else
	{
		if (st == "fight")
		{
			// swords only: a pistol the player put back on is taken away again
			if (CheckAttribute(PChar, "equip.gun"))
			{
				if (!CheckAttribute(PChar, "TavernDuel.gun")) PChar.TavernDuel.gun = PChar.equip.gun;
				RemoveCharacterEquip(PChar, GUN_ITEM_TYPE);
				Log_Info("У дуелі пістолі заборонені.");
				Mod_Log("tavern duel: a pistol is taken away again");
			}
			if (!CheckAttribute(PChar, "chr_ai.hpchecker")) TavDuel_PlayerDown();
			else
			{
				if (!CheckAttribute(sld, "chr_ai.hpchecker")) TavDuel_OppDown();
			}
		}
		else
		{
			// yield / lost: the dialog must close by itself; if it never opened, finish the duel in the player's favour (or his defeat)
			PChar.TavernDuel.t = stf(PChar.TavernDuel.t) + 0.3;
			if (stf(PChar.TavernDuel.t) > 40.0)
			{
				Mod_Log("tavern duel: the end dialog never closed, resolving by hand");
				if (st == "yield") TavDuel_Win(1);
				else TavDuel_LostExit();
			}
		}
	}
	if (TavDuel_State() != "") PostEvent("evnt_TavDuel_Tick", 300);
}

// ---------------------------------------------------------------------------------------------------------------------
// test hooks (tools/godot_args.ps1 --call=...): hurt the player (who 0) or the opponent (who 1) by dmg hit points; kill the opponent "from outside"
void TavDuel_Test_Hurt(int who, int dmg)
{
	ref PChar = GetMainCharacter();
	int oi = TavDuel_OppIdx();
	if (who == 0) LAi_ApplyCharacterDamage(PChar, dmg);
	else
	{
		if (oi >= 0) LAi_ApplyCharacterDamage(GetCharacter(oi), dmg);
	}
	Mod_Log("tavern duel test: hurt " + who + " by " + dmg);
}

void TavDuel_Test_KillOpp()
{
	int oi = TavDuel_OppIdx();
	if (oi >= 0) LAi_KillCharacter(GetCharacter(oi));
	Mod_Log("tavern duel test: the opponent is killed");
}

void TavDuel_Test_Dump()
{
	ref PChar = GetMainCharacter();
	int oi = TavDuel_OppIdx();
	string s = "tavern duel test: state '" + TavDuel_State() + "' money " + PChar.money + " rep " + PChar.reputation + " hp " + PChar.chr_ai.hp + "/" + PChar.chr_ai.hp_max + " loc " + PChar.location;
	if (oi >= 0) s = s + " opp hp " + Characters[oi].chr_ai.hp + "/" + Characters[oi].chr_ai.hp_max + " rank " + Characters[oi].rank;
	if (CheckAttribute(PChar, "equip.gun")) s = s + " gun " + PChar.equip.gun;
	else s = s + " gun none";
	s = s + " cooldownLeft " + TavDuel_CooldownLeft();
	Mod_Log(s);
}
