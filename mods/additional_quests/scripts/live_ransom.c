// Mod "Live ransom" (live_ransom): a governor orders a LIVE captain of a hostile nation. The dialog nodes are in patches/governor.patch (DIALOGS/Common_govenor.c);
// this file holds the rules. NOTE: this file is saved in cp1251 (the engine reads scripts in that code page), the Ukrainian texts below are cp1251 letters.
// To edit it:  iconv -f cp1251 -t utf-8 live_ransom.c > x.c ... iconv -f utf-8 -t cp1251 x.c > live_ransom.c   (Mod_Log lines stay ASCII).
//
// State (survives save / load, it lives in the attributes of Characters[0]):
//   GenQuest.LiveRansom.active 1; .giver (governor id); .giverIdx (his index); .nation, .rank (what is ordered); .days (time for it);
//   .control_day/month/year (the day of acceptance, SaveCurrentQuestDateParam).
// A governor remembers today's offer in his own attributes: liveRansom.has (1 offer, 0 none today, 2 no hostile nation), .nation, .rank, .days; QuestDate.LiveRansom = the day it was decided.
// The rule of the target: ANY prisoner (a passenger with "prisoned" that the player can remove: the same list as "hand over a prisoner") whose nation is the ordered one and
// whose rank is not below the ordered rank. How he became a prisoner does not matter (boarding, a rescue of the mod sea_survivors, a script). A captain who offered to serve
// (sea_survivors then sets his nation to PIRATE) is of the pirate nation and never fits.

#event_handler("NextDay", "LiveRansom_NextDay");

void LiveRansom_Init()
{
	Mod_Log("live_ransom: ready, offer chance " + Mod_Config("additional_quests", "LiveRansom.OfferChance", "60") + "%, pay factor " + Mod_Config("additional_quests", "LiveRansom.PayFactor", "2.0"));
}

// ------------------------------------------------------------------------------------------------ names (Ukrainian forms)
// "captain of the ___ fleet"
string LiveRansom_NationFleet(int n)
{
	if (n == ENGLAND) return "англійського";
	if (n == FRANCE) return "французького";
	if (n == SPAIN) return "іспанського";
	if (n == HOLLAND) return "голландського";
	return "піратського";
}

// a man of the nation
string LiveRansom_NationMan(int n)
{
	if (n == ENGLAND) return "англієць";
	if (n == FRANCE) return "француз";
	if (n == SPAIN) return "іспанець";
	if (n == HOLLAND) return "голландець";
	return "пірат";
}

// ------------------------------------------------------------------------------------------------ the order
int LiveRansom_Active()
{
	ref rMe = GetMainCharacter();
	if (!CheckAttribute(rMe, "GenQuest.LiveRansom.active")) return 0;
	return sti(rMe.GenQuest.LiveRansom.active);
}

// days that are still left (negative = the time is over)
int LiveRansom_DaysLeft()
{
	ref rMe = GetMainCharacter();
	return sti(rMe.GenQuest.LiveRansom.days) - GetQuestPastDayParam("GenQuest.LiveRansom");
}

// the order ends badly: why = "time" or "cancel"
void LiveRansom_Fail(string why)
{
	ref rMe = GetMainCharacter();
	string sMayor = "Mayor_" + rMe.GenQuest.LiveRansom.giverIdx;
	Mod_Log("live_ransom: order failed (" + why + ")");
	if (why == "time") Log_Info("Ви не встигли з замовленням на живого капітана: губернатор віддав його іншим.");
	else Log_Info("Ви відмовилися від замовлення на живого капітана.");
	ChangeCharacterReputation(rMe, -1);
	if (CheckAttribute(rMe, "GenQuest." + sMayor + ".Service"))
	{
		rMe.GenQuest.(sMayor).Service = sti(rMe.GenQuest.(sMayor).Service) - 1;
		if (sti(rMe.GenQuest.(sMayor).Service) < 0) rMe.GenQuest.(sMayor).Service = 0;
	}
	DeleteAttribute(rMe, "GenQuest.LiveRansom");
}

// 1 if the time of the active order ran out just now (the order is failed and deleted), otherwise 0
int LiveRansom_Expire()
{
	if (LiveRansom_Active() == 0) return 0;
	if (LiveRansom_DaysLeft() >= 0) return 0;
	LiveRansom_Fail("time");
	return 1;
}

void LiveRansom_NextDay()
{
	LiveRansom_Expire();
}

void LiveRansom_Cancel()
{
	if (LiveRansom_Active() == 0) return;
	LiveRansom_Fail("cancel");
}

// ------------------------------------------------------------------------------------------------ the offer of a governor
// 1 if the governor of nation gn may order a captain of nation n
int LiveRansom_NationOk(int gn, int n)
{
	string sList;
	if (n == gn) return 0;
	if (n == PIRATE) return 0;
	if (GetNationRelation(gn, n) != RELATION_ENEMY) return 0;
	sList = Mod_Config("additional_quests", "LiveRansom.Nations", "");
	if (sList != "")
	{
		if (findSubStr(sList, NationShortName(n), 0) < 0) return 0;
	}
	return 1;
}

// Decides ONCE PER DAY (and remembers) whether this governor has an order today and which one: NPChar.liveRansom.has / .nation / .rank / .days
void LiveRansom_TodayOffer(ref NPChar)
{
	ref rMe = GetMainCharacter();
	int i, cnt, k, n, rank, days;
	if (!CheckNPCQuestDate(NPChar, "LiveRansom")) return;
	SetNPCQuestDate(NPChar, "LiveRansom");
	NPChar.liveRansom.has = 0;
	cnt = 0;
	for (i = 0; i < MAX_NATIONS; i++)
	{
		if (LiveRansom_NationOk(sti(NPChar.nation), i) == 1) cnt++;
	}
	if (cnt == 0)
	{
		NPChar.liveRansom.has = 2;
		Mod_Log("live_ransom: governor " + NPChar.id + " has no hostile nation to order");
		return;
	}
	if (rand(99) >= sti(Mod_Config("additional_quests", "LiveRansom.OfferChance", "60")))
	{
		Mod_Log("live_ransom: governor " + NPChar.id + " has no order today");
		return;
	}
	k = rand(cnt - 1);
	n = -1;
	for (i = 0; i < MAX_NATIONS; i++)
	{
		if (LiveRansom_NationOk(sti(NPChar.nation), i) == 1)
		{
			if (k == 0 && n < 0) n = i;
			k--;
		}
	}
	rank = sti(Mod_Config("additional_quests", "LiveRansom.RankBase", "2")) + makeint(sti(rMe.rank) / 3) + rand(sti(Mod_Config("additional_quests", "LiveRansom.RankExtra", "2")));
	days = sti(Mod_Config("additional_quests", "LiveRansom.Days", "20")) + rand(sti(Mod_Config("additional_quests", "LiveRansom.DaysExtra", "10")));
	NPChar.liveRansom.has = 1;
	NPChar.liveRansom.nation = n;
	NPChar.liveRansom.rank = rank;
	NPChar.liveRansom.days = days;
	Mod_Log("live_ransom: governor " + NPChar.id + " offers nation " + n + " rank " + rank + " days " + days);
}

string LiveRansom_OfferText(ref NPChar)
{
	return "Є одна справа саме для вас, капітане. Мені потрібен ЖИВИЙ капітан " + LiveRansom_NationFleet(sti(NPChar.liveRansom.nation)) +
	       " флоту, не нижчий за ранг " + NPChar.liveRansom.rank + ". Захопіть корабель на абордаж і привезіть мені цього чоловіка в полоні, а не в труні. Строк: " +
	       NPChar.liveRansom.days + " дн. Я заплачу вдвічі більше, ніж зазвичай даю за полоненого, і зарахую вам це на добру славу. " +
	       "Годиться лише той, хто й досі під своїм прапором: капітан, що вже запропонував вам службу й зрікся прапора, не рахується.";
}

// Accepts today's offer of NPChar (1 = accepted, 0 = not possible: another order is active or there is no offer)
int LiveRansom_Accept(ref NPChar)
{
	ref rMe = GetMainCharacter();
	if (LiveRansom_Active() == 1) return 0;
	if (!CheckAttribute(NPChar, "liveRansom.has")) return 0;
	if (sti(NPChar.liveRansom.has) != 1) return 0;
	rMe.GenQuest.LiveRansom.active = 1;
	rMe.GenQuest.LiveRansom.giver = NPChar.id;
	rMe.GenQuest.LiveRansom.giverIdx = NPChar.index;
	rMe.GenQuest.LiveRansom.nation = sti(NPChar.liveRansom.nation);
	rMe.GenQuest.LiveRansom.rank = sti(NPChar.liveRansom.rank);
	rMe.GenQuest.LiveRansom.days = sti(NPChar.liveRansom.days);
	SaveCurrentQuestDateParam("GenQuest.LiveRansom");
	NPChar.liveRansom.has = 0;
	Mod_Log("live_ransom: accepted from " + NPChar.id + ": nation " + rMe.GenQuest.LiveRansom.nation + ", rank " + rMe.GenQuest.LiveRansom.rank + ", days " + rMe.GenQuest.LiveRansom.days);
	Log_Info("Замовлення: живий капітан " + LiveRansom_NationFleet(sti(rMe.GenQuest.LiveRansom.nation)) + " флоту (ранг від " + rMe.GenQuest.LiveRansom.rank + "), строк " + rMe.GenQuest.LiveRansom.days + " дн.");
	return 1;
}

// ------------------------------------------------------------------------------------------------ prisoners
// 0 = fits the order; 1 = not a prisoner; 2 = wrong nation; 3 = rank too low
int LiveRansom_Check(ref rPr)
{
	ref rMe = GetMainCharacter();
	if (!CheckAttribute(rPr, "prisoned")) return 1;
	if (sti(rPr.prisoned) == 0) return 1;
	if (sti(rPr.nation) != sti(rMe.GenQuest.LiveRansom.nation)) return 2;
	if (sti(rPr.rank) < sti(rMe.GenQuest.LiveRansom.rank)) return 3;
	return 0;
}

// how many prisoners in the hold fit the order
int LiveRansom_CountFit()
{
	ref rMe = GetMainCharacter();
	ref rPr;
	int i, cn, qty;
	qty = 0;
	if (LiveRansom_Active() == 0) return 0;
	for (i = 0; i < GetPassengersQuantity(rMe); i++)
	{
		cn = GetPassenger(rMe, i);
		if (cn != -1)
		{
			rPr = GetCharacter(cn);
			if (CheckAttribute(rPr, "prisoned"))
			{
				if (sti(rPr.prisoned) == true && GetRemovable(rPr))
				{
					if (LiveRansom_Check(rPr) == 0) qty++;
				}
			}
		}
	}
	return qty;
}

// the price this very governor would pay for this prisoner in "hand over a prisoner" (the formula of Common_govenor.c, node sell_prisoner_2), times PayFactor
int LiveRansom_Price(ref rPr, ref NPChar)
{
	ref rMe = GetMainCharacter();
	int iBase = makeint(sti(rPr.rank) * 1500 + GetCharacterSkillToOld(rPr, "Leadership") * 500 + GetCharacterSkillToOld(rMe, "commerce") * 500);
	if (sti(rPr.nation) != sti(NPChar.nation))
	{
		if (sti(rPr.nation) == PIRATE) iBase = iBase / 6;
		else iBase = iBase / 3;
	}
	return makeint(iBase * stf(Mod_Config("additional_quests", "LiveRansom.PayFactor", "2.0")));
}

string LiveRansom_StatusText()
{
	ref rMe = GetMainCharacter();
	return "Ви про моє замовлення? Мені потрібен живий капітан " + LiveRansom_NationFleet(sti(rMe.GenQuest.LiveRansom.nation)) + " флоту, ранг не нижчий за " +
	       rMe.GenQuest.LiveRansom.rank + ". Ще лишилося днів: " + LiveRansom_DaysLeft() + ". Підходящих полонених у вашому трюмі: " + LiveRansom_CountFit() + ".";
}

// The dialog helper of the nodes LiveRansom_pick_N: judges the chosen prisoner (sId) and, if he fits, pays and takes him from the hold
void LiveRansom_Pick(ref NPChar, aref Link, string sId)
{
	ref rMe = GetMainCharacter();
	ref rPr;
	int code, price;
	string sMayor;
	if (sId == "" || LiveRansom_Active() == 0)
	{
		Dialog.Text = "Не розумію, про кого ви. Подивіться ще раз.";
		Link.l1 = "Піду.";
		Link.l1.go = "exit";
		return;
	}
	rPr = CharacterFromID(sId);
	code = LiveRansom_Check(rPr);
	Mod_Log("live_ransom: handed over " + sId + " (nation " + rPr.nation + ", rank " + rPr.rank + "), verdict " + code);
	if (code != 0)
	{
		if (code == 2) Dialog.Text = "Це не той, кого я замовляв. Мені потрібен капітан " + LiveRansom_NationFleet(sti(rMe.GenQuest.LiveRansom.nation)) + " флоту, а ви привели людину іншої нації: " + LiveRansom_NationMan(sti(rPr.nation)) + ". Не годиться.";
		else Dialog.Text = "Цей капітан надто дрібна риба: ранг " + rPr.rank + ", а мені потрібен не нижчий за " + rMe.GenQuest.LiveRansom.rank + ". Привезіть когось поважнішого.";
		Link.l1 = "Тоді подивлюся ще.";
		Link.l1.go = "LiveRansom_deliver";
		Link.l2 = "Піду.";
		Link.l2.go = "exit";
		return;
	}
	price = LiveRansom_Price(rPr, NPChar);
	AddMoneyToCharacter(rMe, price);
	ChangeCharacterReputation(rMe, 2);
	AddCharacterExpToSkill(rMe, "Leadership", 40);
	AddCharacterExpToSkill(rMe, "Commerce", 10);
	ChangeCharacterHunterScore(rMe, NationShortName(sti(NPChar.nation)) + "hunter", -5);
	sMayor = "Mayor_" + NPChar.index;
	if (CheckAttribute(rMe, "GenQuest." + sMayor + ".Service")) rMe.GenQuest.(sMayor).Service = sti(rMe.GenQuest.(sMayor).Service) + 1;
	// the same as when a prisoner is sold (Common_govenor.c, sell_prisoner_3): he leaves the hold and the passenger list
	DeleteAttribute(rPr, "prisoned");
	RemovePassenger(rMe, rPr);
	HowPrisonerNow--;
	rPr.location = "";
	DeleteAttribute(rMe, "GenQuest.LiveRansom");
	Mod_Log("live_ransom: paid " + price);
	Dialog.Text = "Чудово! Живий і неушкоджений, саме як я просив. Ось ваші " + price + " золотих: вдвічі більше за звичайну ціну. Корона цього не забуде.";
	Link.l1 = "Радий служити.";
	Link.l1.go = "exit";
}
