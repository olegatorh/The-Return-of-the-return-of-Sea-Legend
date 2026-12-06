// Mod "prison_plus": the jail of the original game extended (term, money that the commandant may steal, letters, bribes, chaplain, court, mutiny, escape).
// State of an arrest: Characters[0].PP.* (saved with the game). The original cell dialog (blaze_dialog.c GenPrison_*) stays for the case the mod is off.
// Texts are Ukrainian (cp1251); Mod_Log lines are ASCII.

#define PP_ID "prison_plus"

int PP_Cfg(string key, int def)
{
	return sti(Mod_Config(PP_ID, key, "" + def));
}

int PP_Stat(string key)
{
	return Statistic_AddValue(GetMainCharacter(), key, 0);
}

void PP_Say(string text)
{
	Dialog.Text = text;
}

void PP_Ans(int n, string text, string go)
{
	aref lnk;
	string a = "l" + n;
	makearef(lnk, Dialog.Links);
	lnk.(a) = text;
	lnk.(a).go = go;
}

void PP_Msg(string text)
{
	ref pc = GetMainCharacter();
	string old = "";
	if (CheckAttribute(pc, "PP.msg")) old = pc.PP.msg;
	if (old != "") old = old + " ";
	pc.PP.msg = old + text;
	Log_SetStringToLog(text);
}

bool PP_On()
{
	return CheckAttribute(GetMainCharacter(), "PP.on");
}

// ------------------------------------------------------------------------------------------------ the node of the cell dialog
// quests_reaction.c (Prison_Cell_StartTalk) asks which node the hero starts to talk to himself
string PP_CellNode()
{
	ref pc = GetMainCharacter();
	string n;
	if (!CheckAttribute(pc, "PP.on")) return "GenPrison_Main";
	if (CheckAttribute(pc, "PP.node"))
	{
		n = pc.PP.node;
		DeleteAttribute(pc, "PP.node");
		if (n != "") return n;
	}
	return "PP_Cell";
}

// ------------------------------------------------------------------------------------------------ guilt, term, ransom
int PP_Guilt(int nat)
{
	ref pc = GetMainCharacter();
	string s = NationShortName(nat);
	int g = 3 * PP_Stat(s + "_KillShip") + 3 * PP_Stat(s + "_AbordShip") + 15 * PP_Stat(s + "_KillFort") + 40 * PP_Stat(s + "_TakeTown") + 25 * PP_Stat(s + "_GrabbingTown");
	int civ = PP_Stat("Citizen_s") + PP_Stat("Citizen_g");
	int sol = PP_Stat("Solder_s") + PP_Stat("Solder_g");
	g = g + 2 * civ + sol / 2;
	g = g + 3 * ChangeCharacterHunterScore(pc, s + "hunter", 0);
	return g;
}

int PP_Ransom(int guilt)
{
	ref pc = GetMainCharacter();
	int r = PP_Cfg("RansomPerRank", 4000) * sti(pc.rank) + PP_Cfg("RansomPerGuilt", 500) * guilt;
	if (r < PP_Cfg("RansomMin", 15000)) r = PP_Cfg("RansomMin", 15000);
	return r;
}

int PP_Term(int guilt, int hunter)
{
	int t = PP_Cfg("TermMin", 10) + guilt / 40 + hunter / 8;
	if (t > PP_Cfg("TermMax", 15)) t = PP_Cfg("TermMax", 15);
	return t;
}

// ------------------------------------------------------------------------------------------------ arrest (called from MoveToPrison_Cell)
void PP_Arrest()
{
	ref pc = GetMainCharacter();
	ref cmd = &Characters[sti(pc.GenQuest.ToPrisonCmdIdx)];
	int nat = sti(cmd.nation);
	int hunter = ChangeCharacterHunterScore(pc, NationShortName(nat) + "hunter", 0);
	int guilt = PP_Guilt(nat);
	int morale = 50;
	DeleteAttribute(pc, "PP");
	pc.PP.on = 1;
	pc.PP.nation = nat;
	pc.PP.cmd = sti(pc.GenQuest.ToPrisonCmdIdx);
	pc.PP.term = PP_Term(guilt, hunter);
	pc.PP.bars = 0;
	pc.PP.stolen = 0;
	pc.PP.shipLost = 0;
	pc.PP.bay = 0;
	pc.PP.food = 0;
	pc.PP.money0 = sti(pc.money);
	pc.PP.arrears = 0;
	if (CheckAttribute(pc, "CrewPayment")) pc.PP.arrears = 1;
	if (CheckAttribute(pc, "TmpRememberShip.Crew.Morale")) morale = sti(pc.TmpRememberShip.Crew.Morale);
	pc.PP.morale0 = morale;
	pc.PP.cell = pc.location;
	Mod_Log("arrest: nation " + nat + ", guilt " + guilt + ", term " + pc.PP.term + " days, money " + pc.money);
	// the original loop is replaced by PP_Cell: the days of the term are counted here
	pc.GenQuest.PrisonDay = 0;
}

// ------------------------------------------------------------------------------------------------ the main node
string PP_Days()
{
	ref pc = GetMainCharacter();
	int left = sti(pc.PP.term) - sti(pc.GenQuest.PrisonDay);
	if (left < 0) left = 0;
	return "" + left;
}

void PP_CellNodeBuild()
{
	ref pc = GetMainCharacter();
	string t = "";
	int day = sti(pc.GenQuest.PrisonDay);
	int n = 1;
	int bribe = PP_BribePrice();
	int food = PP_FoodPrice();
	if (CheckAttribute(pc, "PP.msg")) t = pc.PP.msg + " ";
	DeleteAttribute(pc, "PP.msg");
	if (day == 0)
	{
		t = t + "Ось я й " + GetSexPhrase("доскакався", "доскакалась") + "... Камера на кілька тижнів, і виходу немає. Треба щось придумати. ";
	}
	else
	{
		t = t + "День " + day + ". До суду ще " + PP_Days() + " діб. ";
	}
	if (sti(pc.PP.stolen) == 1) t = t + "Грошей у мене більше немає. ";
	else t = t + "У мене лишилося " + pc.money + " монет. ";
	if (sti(pc.PP.bars) > 0) t = t + "Ґрати вже піддаються (" + pc.PP.bars + " з " + PP_Cfg("BarsNeeded", 3) + "). ";
	t = t + PP_Weak();
	PP_Say(t);
	PP_Ans(n, "Чекати до ранку.", "PP_Wait"); n++;
	PP_Ans(n, "Всю ніч розхитувати ґрати.", "PP_Bars"); n++;
	PP_Ans(n, "Гукати охоронця.", "PP_Shout"); n++;
	if (!CheckAttribute(pc, "PP.letter.kind") && PP_LetterPossible()) { PP_Ans(n, "Написати листа.", "PP_Letter"); n++; }
	if (sti(pc.PP.stolen) == 0 && sti(pc.money) >= bribe) { PP_Ans(n, "Підкупити охоронця (" + bribe + ").", "PP_Bribe"); n++; }
	if (sti(pc.PP.stolen) == 0 && sti(pc.money) >= food && sti(pc.PP.food) <= 0) { PP_Ans(n, "Купити їжу, воду й ліки (" + food + ").", "PP_Food"); n++; }
}

string PP_Weak()
{
	ref pc = GetMainCharacter();
	int d = 0;
	if (CheckAttribute(pc, "PPD.total")) d = sti(pc.PPD.total);
	if (d >= 60) return "Сили на межі, ледве тримаюся на ногах.";
	if (d >= 25) return "Тіло ослабло, руки тремтять.";
	if (d >= 8) return "Втома дається взнаки.";
	return "";
}

// ------------------------------------------------------------------------------------------------ prices
int PP_BribePrice()
{
	return PP_Cfg("BribePerRank", 1500) * sti(GetMainCharacter().rank);
}

int PP_FoodPrice()
{
	return PP_Cfg("FoodPerRank", 300) * sti(GetMainCharacter().rank);
}

int PP_LetterFee()
{
	ref pc = GetMainCharacter();
	if (sti(pc.PP.stolen) == 1) return 0;
	return PP_Cfg("LetterFeePerRank", 200) * sti(pc.rank);
}

// ------------------------------------------------------------------------------------------------ one day passes
void PP_DayPass()
{
	ref pc = GetMainCharacter();
	int day;
	pc.GenQuest.PrisonDay = sti(pc.GenQuest.PrisonDay) + 1;
	day = sti(pc.GenQuest.PrisonDay);
	TavernWaitDate("wait_day");
	PP_Msg("Минула ніч.");
	PP_Decline(day);
	PP_Theft(day);
	PP_CrewDay(day);
	PP_LetterDay(day);
	if (day >= sti(pc.PP.term) && !CheckAttribute(pc, "PP.node"))
	{
		pc.PP.node = "PP_Court";
	}
	DoQuestCheckDelay("Prison_Cell_StartTalk", 8.0);
}

// ------------------------------------------------------------------------------------------------ the prison takes the strength
void PP_DeclineStat(string group, string name, int amount, int floorPct)
{
	ref pc = GetMainCharacter();
	int cur;
	int orig;
	int deb = 0;
	string a = group + "_" + name;
	if (!CheckAttribute(pc, group + "." + name)) return;
	cur = sti(pc.(group).(name));
	if (CheckAttribute(pc, "PPD." + a)) deb = sti(pc.PPD.(a));
	orig = cur + deb;
	if (cur - amount < makeint(orig * floorPct / 100)) amount = cur - makeint(orig * floorPct / 100);
	if (group == "SPECIAL" && cur - amount < 1) amount = cur - 1;
	if (amount <= 0) return;
	pc.(group).(name) = cur - amount;
	pc.PPD.(a) = deb + amount;
	if (CheckAttribute(pc, "PPD.total")) pc.PPD.total = sti(pc.PPD.total) + amount;
	else pc.PPD.total = amount;
}

void PP_Decline(int day)
{
	ref pc = GetMainCharacter();
	int i;
	int amount = PP_Cfg("SkillLossPerDay", 1);
	int floorPct = PP_Cfg("SkillFloorPct", 40);
	if (sti(pc.PP.food) > 0)
	{
		pc.PP.food = sti(pc.PP.food) - 1;
		if (day % 2 == 0) amount = 0;
	}
	if (amount > 0)
	{
		PP_DeclineStat("skill", "FencingLight", amount, floorPct);
		PP_DeclineStat("skill", "Fencing", amount, floorPct);
		PP_DeclineStat("skill", "FencingHeavy", amount, floorPct);
		PP_DeclineStat("skill", "Pistol", amount, floorPct);
		PP_DeclineStat("skill", "Fortune", amount, floorPct);
		PP_DeclineStat("skill", "Leadership", amount, floorPct);
		PP_DeclineStat("skill", "Commerce", amount, floorPct);
		PP_DeclineStat("skill", "Accuracy", amount, floorPct);
		PP_DeclineStat("skill", "Cannons", amount, floorPct);
		PP_DeclineStat("skill", "Sailing", amount, floorPct);
		PP_DeclineStat("skill", "Repair", amount, floorPct);
		PP_DeclineStat("skill", "Grappling", amount, floorPct);
		PP_DeclineStat("skill", "Defence", amount, floorPct);
		PP_DeclineStat("skill", "Sneak", amount, floorPct);
	}
	if (day % PP_Cfg("SpecialEveryDays", 4) == 0)
	{
		PP_DeclineStat("SPECIAL", "Strength", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Perception", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Endurance", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Charisma", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Intellect", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Agility", 1, floorPct);
		PP_DeclineStat("SPECIAL", "Luck", 1, floorPct);
	}
	if (CheckAttribute(pc, "PPD.total")) PP_Msg("Тіло слабшає.");
}

// every day after the release (the hook is in the daily update of the original game): the strength comes back slowly
void PP_DailyRecover()
{
	ref pc = GetMainCharacter();
	aref deb;
	aref one;
	int i, n, left, cur, tick;
	string a, group, name;
	if (!CheckAttribute(pc, "PPD")) return;
	if (CheckAttribute(pc, "PP.on")) return;
	if (sti(pc.PPD.total) <= 0)
	{
		DeleteAttribute(pc, "PPD");
		return;
	}
	tick = 0;
	if (CheckAttribute(pc, "PPD.tick")) tick = sti(pc.PPD.tick);
	tick++;
	pc.PPD.tick = tick;
	makearef(deb, pc.PPD);
	n = GetAttributesNum(deb);
	for (i = 0; i < n; i++)
	{
		one = GetAttributeN(deb, i);
		a = GetAttributeName(one);
		if (a == "total" || a == "tick") continue;
		left = sti(GetAttributeValue(one));
		if (left <= 0) continue;
		if (findsubstr(a, "skill_", 0) == 0)
		{
			group = "skill";
			name = strcut(a, 6, strlen(a) - 1);
		}
		else
		{
			group = "SPECIAL";
			name = strcut(a, 8, strlen(a) - 1);
			if (tick % PP_Cfg("SpecialBackDays", 3) != 0) continue;
		}
		cur = sti(pc.(group).(name));
		pc.(group).(name) = cur + 1;
		pc.PPD.(a) = left - 1;
		pc.PPD.total = sti(pc.PPD.total) - 1;
	}
	if (sti(pc.PPD.total) <= 0)
	{
		DeleteAttribute(pc, "PPD");
		Log_SetStringToLog("Сили повністю повернулися.");
	}
}

// ------------------------------------------------------------------------------------------------ the commandant steals
void PP_Theft(int day)
{
	ref pc = GetMainCharacter();
	int p;
	if (sti(pc.PP.stolen) == 1 && sti(pc.money) <= 0) return;
	if (sti(pc.money) <= 0) return;
	if (day < PP_Cfg("TheftFromDay", 3)) return;
	p = PP_Cfg("TheftBase", 4) + PP_Cfg("TheftStep", 2) * (day - PP_Cfg("TheftFromDay", 3));
	if (CheckAttribute(pc, "PP.guarded")) p = p / 2;
	if (p > 60) p = 60;
	if (rand(99) < p)
	{
		pc.PP.stolen = 1;
		pc.PP.stolenSum = sti(pc.money);
		pc.money = 0;
		PP_Msg("Вранці я виявив" + GetSexPhrase("", "ла") + ": кишені порожні, комендант забрав усі мої гроші.");
		Mod_Log("theft on day " + day);
	}
}

// ------------------------------------------------------------------------------------------------ the crew and the officers while the captain is in jail
int PP_MoraleNow()
{
	ref pc = GetMainCharacter();
	int m = sti(pc.PP.morale0) - sti(pc.GenQuest.PrisonDay) / 2;
	if (sti(pc.PP.arrears) == 1) m = m - 15;
	return m;
}

bool PP_CrewLoyal()
{
	ref pc = GetMainCharacter();
	if (sti(pc.PP.shipLost) == 1) return false;
	if (sti(pc.PP.arrears) == 1) return false;
	if (PP_MoraleNow() < PP_Cfg("LoyalMorale", 60)) return false;
	return true;
}

void PP_CrewDay(int day)
{
	ref pc = GetMainCharacter();
	int p, i, idx;
	string a;
	if (sti(pc.PP.shipLost) == 1) return;
	if (sti(pc.PP.bay) == 1) return;
	if (day < PP_Cfg("MutinyFromDay", 4)) return;
	p = 0;
	if (PP_MoraleNow() < PP_Cfg("LoyalMorale", 60)) p = p + (PP_Cfg("LoyalMorale", 60) - PP_MoraleNow()) / 3;
	if (sti(pc.PP.arrears) == 1) p = p + 6;
	if (p > 30) p = 30;
	if (p > 0 && rand(99) < p) PP_Mutiny();
	// the officers: each may leave
	for (i = 1; i < 4; i++)
	{
		a = "id" + i;
		if (!CheckAttribute(pc, "Fellows.Old.Officers." + a)) continue;
		idx = sti(pc.Fellows.Old.Officers.(a));
		if (idx < 0) continue;
		p = PP_Cfg("OfficerLeave", 2);
		if (sti(pc.PP.arrears) == 1) p = p + 3;
		if (PP_MoraleNow() < 40) p = p + 2;
		if (rand(99) < p) PP_OfficerLeaves(idx);
	}
}

void PP_OfficerLeaves(int idx)
{
	ref pc = GetMainCharacter();
	ref o = GetCharacter(idx);
	aref arr;
	aref one;
	int i, n;
	string a, k;
	string kill[3];
	int nk = 0;
	// out of the stored lists
	makearef(arr, pc.Fellows.Old.Officers);
	n = GetAttributesNum(arr);
	for (i = 0; i < n; i++)
	{
		one = GetAttributeN(arr, i);
		if (sti(GetAttributeValue(one)) == idx && nk < 3)
		{
			kill[nk] = GetAttributeName(one);
			nk++;
		}
	}
	for (i = 0; i < nk; i++) DeleteAttribute(pc, "Fellows.Old.Officers." + kill[i]);
	if (CheckAttribute(pc, "Fellows.Old.Passengers"))
	{
		nk = 0;
		makearef(arr, pc.Fellows.Old.Passengers);
		n = GetAttributesNum(arr);
		for (i = 0; i < n; i++)
		{
			one = GetAttributeN(arr, i);
			if (sti(GetAttributeValue(one)) == idx && nk < 3)
			{
				kill[nk] = GetAttributeName(one);
				nk++;
			}
		}
		for (i = 0; i < nk; i++) DeleteAttribute(pc, "Fellows.Old.Passengers." + kill[i]);
	}
	pc.PP.gone.(o.id) = idx;
	PP_Msg("Офіцер " + GetFullName(o) + " не дочекався мене й пішов.");
	Mod_Log("officer left: " + o.id);
}

// mutiny: the crew takes the ship and leaves (the data of the stored ship is kept for the quest of revenge)
void PP_Mutiny()
{
	ref pc = GetMainCharacter();
	pc.PP.shipLost = 1;
	pc.PP.stolenType = pc.TmpRememberShip.Type;
	pc.PP.stolenName = pc.TmpRememberShip.Name;
	pc.PP.stolenCrew = pc.TmpRememberShip.Crew.Quantity;
	DeleteAttribute(pc, "TmpRememberShip");
	PP_Msg("До мене дійшла звістка: команда збунтувалась, вкрала корабель " + pc.PP.stolenName + " й зникла.");
	Mod_Log("mutiny: ship stolen");
}

// ------------------------------------------------------------------------------------------------ the cell actions
// "bars": a night of work; a success is counted, a failure may be heard by a guard
void PP_BarsTry()
{
	ref pc = GetMainCharacter();
	int chance = 15 + 4 * makeint(GetCharacterSkillToOld(pc, SKILL_SNEAK)) + 3 * sti(pc.SPECIAL.Strength);
	bool ok;
	if (chance > 75) chance = 75;
	if (CheckAttribute(pc, "PP.file"))
	{
		DeleteAttribute(pc, "PP.file");
		chance = 100;
	}
	ok = (rand(99) < chance);
	if (ok)
	{
		pc.PP.bars = sti(pc.PP.bars) + 1;
		if (sti(pc.PP.bars) >= PP_Cfg("BarsNeeded", 3))
		{
			PP_Msg("Останній прут піддався. Шлях вільний.");
			pc.PP.node = "PP_Out";
		}
		else
		{
			PP_Msg("За ніч один прут трохи піддався.");
		}
	}
	else
	{
		PP_Msg("Нічого не вийшло, тільки руки обдер" + GetSexPhrase("", "ла") + ".");
		if (rand(99) < PP_Cfg("BarsCaught", 40))
		{
			PP_Msg("Охоронці почули шум, побили мене й додали ще один день.");
			pc.PP.term = sti(pc.PP.term) + 1;
			LAi_SetCurHP(pc, LAi_GetCharacterHP(pc) * 0.6);
		}
	}
}

// the chaplain comes (the original node of the church dialog); path: 0 = refused, 1 = wants to repent, 2 = confessed crimes
void PP_ChapNote(int path)
{
	GetMainCharacter().PP.chapPath = path;
}

// returns true when the chaplain's visit ends with the execution (the original ending), otherwise changes the sentence and returns to the cell
bool PP_ChaplainExec(int nat)
{
	ref pc = GetMainCharacter();
	int path = 0;
	int r = rand(99);
	int exec, harsh, none, d;
	if (!CheckAttribute(pc, "PP.on")) return true;
	if (CheckAttribute(pc, "PP.chapPath")) path = sti(pc.PP.chapPath);
	if (path == 1) { exec = 15; harsh = 55; none = 95; }
	else { if (path == 2) { exec = 35; harsh = 80; none = 98; } else { exec = 30; harsh = 80; none = 98; } }
	DeleteAttribute(pc, "PP.chapPath");
	if (r < exec) return true;
	if (r < harsh)
	{
		d = 2 + rand(2);
		pc.PP.term = sti(pc.PP.term) + d;
		PP_Msg("Капелан доніс коменданту, що я впираюся: строк збільшено на " + d + " діб, мене побили.");
		LAi_SetCurHP(pc, LAi_GetCharacterHP(pc) * 0.5);
	}
	else
	{
		if (r < none)
		{
			PP_Msg("Капелан довго мовчав, потім пішов, нічого не пообіцявши.");
		}
		else
		{
			d = 2 + rand(1);
			pc.PP.term = sti(pc.PP.term) - d;
			if (sti(pc.PP.term) <= sti(pc.GenQuest.PrisonDay)) pc.PP.term = sti(pc.GenQuest.PrisonDay) + 1;
			PP_Msg("Капелан замовив за мене слово: строк скорочено на " + d + " діб.");
		}
	}
	ChangeCharacterAddress(characterFromID("Death_Execution_father"), "none", "");
	DoQuestCheckDelay("Prison_Cell_StartTalk", 6.0);
	return false;
}

// "shout": the chaplain comes with a chance, otherwise nobody answers
bool PP_ShoutChaplain()
{
	if (rand(2) == 1) return true;
	return false;
}

void PP_BribeTry()
{
	ref pc = GetMainCharacter();
	int price = PP_BribePrice();
	int chance = 35 + 4 * makeint(GetCharacterSkillToOld(pc, SKILL_FORTUNE));
	int d;
	AddMoneyToCharacter(pc, -price);
	if (rand(99) < chance)
	{
		d = 1 + rand(1);
		pc.PP.term = sti(pc.PP.term) - d;
		if (sti(pc.PP.term) <= sti(pc.GenQuest.PrisonDay)) pc.PP.term = sti(pc.GenQuest.PrisonDay) + 1;
		pc.PP.guarded = 1;
		PP_Msg("Охоронець узяв гроші й пообіцяв замовити слово: строк скорочено на " + d + ", а комендантові тепер складніше зазирати до моїх кишень.");
	}
	else
	{
		PP_Msg("Охоронець узяв гроші й розсміявся мені в обличчя.");
	}
}

void PP_FoodBuy()
{
	ref pc = GetMainCharacter();
	AddMoneyToCharacter(pc, -PP_FoodPrice());
	pc.PP.food = 4;
	PP_Msg("Нормальна їжа, вода й настоянка допоможуть протягнути.");
}

// ------------------------------------------------------------------------------------------------ letters
bool PP_LetterPossible()
{
	ref pc = GetMainCharacter();
	if (sti(pc.PP.stolen) == 0) return true; // paid courier
	return (sti(pc.PP.shipLost) == 0);       // after the theft only the crew (through the guards) is left
}

bool PP_HasOfficer()
{
	ref pc = GetMainCharacter();
	int i;
	string a;
	if (sti(pc.PP.stolen) == 1) return false;
	for (i = 1; i < 4; i++)
	{
		a = "id" + i;
		if (CheckAttribute(pc, "Fellows.Old.Officers." + a) && sti(pc.Fellows.Old.Officers.(a)) >= 0) return true;
	}
	return false;
}

void PP_LetterSend(string kind)
{
	ref pc = GetMainCharacter();
	int fee = PP_LetterFee();
	int d = PP_Cfg("LetterMinDays", 4) + rand(PP_Cfg("LetterMaxDays", 6) - PP_Cfg("LetterMinDays", 4));
	if (fee > 0) AddMoneyToCharacter(pc, -fee);
	pc.PP.letter.kind = kind;
	pc.PP.letter.due = sti(pc.GenQuest.PrisonDay) + d;
	PP_Msg("Лист віддано, відповідь чекати днів зо " + d + ".");
	Mod_Log("letter " + kind + " due in " + d);
}

void PP_LetterDay(int day)
{
	ref pc = GetMainCharacter();
	string kind;
	if (!CheckAttribute(pc, "PP.letter.kind")) return;
	if (day < sti(pc.PP.letter.due)) return;
	kind = pc.PP.letter.kind;
	DeleteAttribute(pc, "PP.letter");
	PP_LetterReply(kind);
}

// the value of the stored cargo that the crew may sell (a half of the price, the guards take a share)
int PP_CargoValue()
{
	ref pc = GetMainCharacter();
	int i, q;
	float v = 0.0;
	string nm;
	if (!CheckAttribute(pc, "TmpRememberShip.Cargo.Goods")) return 0;
	for (i = 0; i < GOODS_QUANTITY; i++)
	{
		nm = Goods[i].name;
		if (!CheckAttribute(pc, "TmpRememberShip.Cargo.Goods." + nm)) continue;
		q = sti(pc.TmpRememberShip.Cargo.Goods.(nm));
		if (q <= 0) continue;
		v = v + q * stf(Goods[i].Cost) / stf(Goods[i].Units);
	}
	return makeint(v * 0.5 * 0.7);
}

void PP_CargoSellAll()
{
	ref pc = GetMainCharacter();
	int i;
	string nm;
	if (!CheckAttribute(pc, "TmpRememberShip.Cargo.Goods")) return;
	for (i = 0; i < GOODS_QUANTITY; i++)
	{
		nm = Goods[i].name;
		if (CheckAttribute(pc, "TmpRememberShip.Cargo.Goods." + nm)) pc.TmpRememberShip.Cargo.Goods.(nm) = 0;
	}
}

void PP_LetterReply(string kind)
{
	ref pc = GetMainCharacter();
	int sum, d;
	if (kind == "off")
	{
		if (!PP_HasOfficer() || rand(99) >= PP_Cfg("OfficerReply", 75))
		{
			PP_Msg("Відповіді від офіцера немає: або лист не дійшов, або він не наважився.");
			return;
		}
		pc.PP.file = 1;
		PP_Msg("Офіцер переслав у хлібі напилок: наступна спроба з ґратами вдасться.");
		return;
	}
	// to the crew
	if (!PP_CrewLoyal())
	{
		PP_Msg("Відповіді від команди немає: вони забули про мене й не ризикуватимуть шиями.");
		return;
	}
	if (kind == "guard")
	{
		d = 3 + rand(2);
		pc.PP.term = sti(pc.PP.term) - d;
		if (sti(pc.PP.term) <= sti(pc.GenQuest.PrisonDay)) pc.PP.term = sti(pc.GenQuest.PrisonDay) + 1;
		PP_Msg("Команда підкупила писаря: строк скорочено на " + d + " діб.");
		return;
	}
	if (kind == "bay")
	{
		pc.PP.bay = 1;
		PP_Msg("Команда відповіла: корабель чекатиме в бухті, поки я не вийду.");
		return;
	}
	if (kind == "sell")
	{
		sum = PP_CargoValue();
		if (sum <= 0)
		{
			PP_Msg("Команда відповіла, що продавати нічого: трюм порожній.");
			return;
		}
		PP_CargoSellAll();
		AddMoneyToCharacter(pc, sum);
		PP_Msg("Команда продала припаси й передала мені " + sum + " монет через охоронця.");
		return;
	}
}

// ------------------------------------------------------------------------------------------------ court
string PP_CourtText(int nat, int guilt)
{
	string s = NationShortName(nat);
	string t = "Мене привели в залу суду. Прокурор читає: потоплено кораблів нації - " + PP_Stat(s + "_KillShip") + ", взято на абордаж - " + PP_Stat(s + "_AbordShip") + ", знищено фортів - " + PP_Stat(s + "_KillFort") + ", захоплено міст - " + PP_Stat(s + "_TakeTown") + ", пограбовано міст - " + PP_Stat(s + "_GrabbingTown") + ". Убитих мирних - " + (PP_Stat("Citizen_s") + PP_Stat("Citizen_g")) + ", солдатів - " + (PP_Stat("Solder_s") + PP_Stat("Solder_g")) + ". ";
	return t;
}

void PP_CourtBuild()
{
	ref pc = GetMainCharacter();
	int nat = sti(pc.PP.nation);
	int guilt = PP_Guilt(nat);
	int r = PP_Ransom(guilt);
	string t = PP_CourtText(nat, guilt);
	int n = 1;
	pc.PP.guilt = guilt;
	pc.PP.ransom = r;
	if (guilt >= PP_Cfg("ExecGuilt", 600))
	{
		PP_Say(t + "Суд визнав мою провину настільки тяжкою, що милості не буде. Вирок: розстріл.");
		PP_Ans(1, "...", "PP_Exec");
		return;
	}
	t = t + "Суд призначив викуп: " + r + " монет. ";
	if (sti(pc.money) >= r)
	{
		PP_Say(t + "У мене стільки є.");
		PP_Ans(n, "Заплатити викуп.", "PP_CourtPay"); n++;
		PP_Ans(n, "Відмовитись. Хай буде що буде.", "PP_Exec");
		return;
	}
	t = t + "У мене стільки немає (" + pc.money + ").";
	if (!CheckAttribute(pc, "PP.courtDelay") && PP_CrewLoyal())
	{
		PP_Say(t + " Можна просити відстрочку на кілька днів, щоб команда зібрала гроші.");
		PP_Ans(n, "Просити відстрочку: написати команді.", "PP_CourtDelay"); n++;
		PP_Ans(n, "Відмовитись.", "PP_Exec");
		return;
	}
	PP_Say(t + " Іншого виходу немає: розстріл.");
	PP_Ans(1, "...", "PP_Exec");
}

void PP_CourtDelay()
{
	ref pc = GetMainCharacter();
	int d = PP_Cfg("LetterMinDays", 4) + rand(2);
	pc.PP.courtDelay = 1;
	pc.PP.term = sti(pc.GenQuest.PrisonDay) + d + 1;
	pc.PP.letter.kind = "sell";
	pc.PP.letter.due = sti(pc.GenQuest.PrisonDay) + d;
	PP_Msg("Суд дав відстрочку на " + (d + 1) + " діб. Лист команді відправлено: нехай продадуть усе з трюму.");
	DoQuestCheckDelay("Prison_Cell_StartTalk", 3.0);
}

void PP_CourtPay()
{
	ref pc = GetMainCharacter();
	AddMoneyToCharacter(pc, -sti(pc.PP.ransom));
	PP_Release("ransom");
}

void PP_Exec()
{
	ref pc = GetMainCharacter();
	ref cmd = &Characters[sti(pc.PP.cmd)];
	Pchar.GenQuest.Death_Execution_location = cmd.from_sea;
	DeathExecutionStart(Pchar, sti(cmd.nation));
}

// the original RestoreTempRemoveParam makes the target aref before it deletes the attribute (the port keeps a dead reference): the same, in the safe order
void PP_Restore(string param)
{
	ref pc = GetMainCharacter();
	aref dst;
	aref src;
	string tmp = "TmpRemember" + param;
	if (!CheckAttribute(pc, tmp)) return;
	DeleteAttribute(pc, param);
	pc.(param) = "";
	makearef(dst, pc.(param));
	makearef(src, pc.(tmp));
	CopyAttributes(dst, src);
	DeleteAttribute(pc, tmp);
}

// ------------------------------------------------------------------------------------------------ release (ransom paid)
void PP_Release(string how)
{
	ref pc = GetMainCharacter();
	string loc = "";
	string emerge = "";
	int nat = sti(pc.PP.nation);
	string s = NationShortName(nat);
	string gone = "";
	aref arr;
	int i, n;
	if (CheckAttribute(loadedLocation, "reload.l1.go")) loc = loadedLocation.reload.l1.go;
	if (CheckAttribute(loadedLocation, "reload.l1.emerge")) emerge = loadedLocation.reload.l1.emerge;
	// the ship, the things, the passengers
	if (sti(pc.PP.shipLost) == 0) PP_Restore("Ship");
	PP_Restore("items");
	DeleteAttribute(pc, "TmpRemembermoney");
	DeleteAttribute(pc, "Fellows.Old.Officers");
	// the officers who left are not restored: their stored ids are removed from the lists in PP_OfficerLeaves
	RestorePassengers("Blaze");
	EnableEquip(pc, BLADE_ITEM_TYPE, true);
	EnableEquip(pc, GUN_ITEM_TYPE, true);
	EquipCharacterByItem(pc, FindCharacterItemByGroup(pc, BLADE_ITEM_TYPE));
	EquipCharacterByItem(pc, FindCharacterItemByGroup(pc, GUN_ITEM_TYPE));
	EquipCharacterByItem(pc, FindCharacterItemByGroup(pc, SPYGLASS_ITEM_TYPE));
	bDisableFastReload = false;
	chrDisableReloadToLocation = false;
	ChangeCharacterHunterScore(pc, s + "hunter", -30);
	DeleteAttribute(pc, "PP.on");
	DeleteAttribute(pc, "PP.node");
	DeleteAttribute(pc, "PP.letter");
	DeleteAttribute(pc, "GenQuest.PrisonDay");
	DeleteAttribute(pc, "GenQuest.PrisonByHunters");
	Mod_Log("release: " + how + ", ship lost " + pc.PP.shipLost);
	if (sti(pc.PP.shipLost) == 1) PP_RevengeStart();
	LAi_SetPlayerType(pc);
	if (loc != "") DoReloadCharacterToLocation(loc, "reload", emerge);
	Log_SetStringToLog("Мене випустили з тюрми.");
}

// stage 3: the stolen ship (the quest of revenge)
void PP_RevengeStart()
{
}

// ------------------------------------------------------------------------------------------------ letter nodes
void PP_LetterBuild(string node)
{
	ref pc = GetMainCharacter();
	int fee = PP_LetterFee();
	string t;
	int n = 1;
	if (node == "PP_Letter")
	{
		t = "Охоронець за пару монет може пронести лист назовні. ";
		if (fee > 0) t = t + "Лист коштує " + fee + ". ";
		else t = t + "Гроші в мене забрали: лишається тільки передати слово команді через знайомого охоронця. ";
		if (sti(pc.PP.shipLost) == 0 && !PP_CrewLoyal()) t = t + "Не певен" + GetSexPhrase("", "а") + ", що команда ще вірна мені. ";
		PP_Say(t + "Відповідь прийде за кілька днів. Кому писати?");
		if (sti(pc.PP.shipLost) == 0) { PP_Ans(n, "Команді.", "PP_LetterCrew"); n++; }
		if (PP_HasOfficer()) { PP_Ans(n, "Офіцеру на волі.", "PP_LSend_off"); n++; }
		PP_Ans(n, "Не писати.", "PP_Cell");
		return;
	}
	PP_Say("Що наказати команді?");
	PP_Ans(n, "Підкупити писаря й охоронців.", "PP_LSend_guard"); n++;
	PP_Ans(n, "Чекати корабля в бухті: я збираюся втекти.", "PP_LSend_bay"); n++;
	PP_Ans(n, "Продати припаси з трюму й передати мені гроші.", "PP_LSend_sell"); n++;
	PP_Ans(n, "Передумав" + GetSexPhrase("", "ла") + ".", "PP_Cell");
}

// ------------------------------------------------------------------------------------------------ escape (stage 2)
void PP_OutBuild()
{
	PP_Say("Ґрати відхилено. Коридор порожній, але чути кроки охорони.");
	PP_Ans(1, "Вийти.", "PP_Escape");
}

void PP_EscapeStart()
{
	Mod_Log("escape: not implemented yet");
}
