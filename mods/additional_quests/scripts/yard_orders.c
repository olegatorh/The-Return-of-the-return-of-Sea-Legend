// Mod "Yard orders" (yard_orders): the shipbuilder asks for a captured ship of a given kind and pays well above the usual sell price.
//
// The dialog answer and the nodes are added to DIALOGS/Common_shipyard.c by patches/yard.patch (the nodes just call YardOrd_Dialog below).
// State (it must survive save/load, so it lives in attributes, not in script variables):
//   NPChar.yo.state     "" | "offered" | "active" | "cooldown"
//   NPChar.yo.ship      ShipsTypes[].Name of the demanded kind (for example "Frigate1"), NPChar.yo.class its class
//   NPChar.yo.nation    demanded nation (the "style" of the kind: ShipsTypes[].Nation) or -1 = any
//   NPChar.yo.days      days given for the order, NPChar.yo.deadline = absolute day of the deadline
//   NPChar.yo.nextDay   absolute day from which a new order may be offered (state "cooldown")
//   NPChar.yo.pick      slot (1..3) of the squadron ship chosen for the handover
//   PChar.yo.npc        id of the shipbuilder whose order the player has taken (one order at a time)
// Mod_Log lines (ASCII) are what the tests look at.

void ModYardOrders_Init()
{
	Mod_Log("yard_orders: ready");
}

// ---------------------------------------------------------------- small helpers
int YardOrd_CfgI(string key, int def)
{
	return sti(Mod_Config("additional_quests", "YardOrders." + key, "" + def));
}

float YardOrd_CfgF(string key, float def)
{
	return stf(Mod_Config("additional_quests", "YardOrders." + key, "" + def));
}

// absolute day number (the calendar of the game has no leap years): differences between two dates are exact
int YardOrd_Day()
{
	return GetPastTime("day", 1500, 1, 1, 0.0, GetDataYear(), GetDataMonth(), GetDataDay(), 0.0);
}

string YardOrd_NationAdj(int n)
{
	if (n == ENGLAND) return "англійської";
	if (n == FRANCE) return "французької";
	if (n == SPAIN) return "іспанської";
	if (n == HOLLAND) return "голландської";
	if (n == PIRATE) return "піратської";
	return "";
}

// "Frigate1" + nation -> "Фрегат іспанської будови"
string YardOrd_Title(string shipName, int nation)
{
	string s = XI_ConvertString(shipName);
	if (nation >= 0) s = s + " " + YardOrd_NationAdj(nation) + " будови";
	return s;
}

string YardOrd_OrderTitle(ref NPChar)
{
	return YardOrd_Title(NPChar.yo.ship, sti(NPChar.yo.nation));
}

bool YardOrd_TypeOK(int st)
{
	if (st < 0 || st >= SHIP_TYPES_QUANTITY) return false;
	if (st == SHIP_BOAT || st == SHIP_FORT) return false;
	ref rs = GetShipByType(st);
	if (!CheckAttribute(rs, "Class") || !CheckAttribute(rs, "Name") || !CheckAttribute(rs, "Price")) return false;
	if (!CheckAttribute(rs, "CanEncounter") || sti(rs.CanEncounter) != 1) return false;
	return true;
}

int YardOrd_ClassWeight(int c)
{
	if (c == 7) return 1;
	if (c == 6) return 4;
	if (c == 5) return 9;
	if (c == 4) return 12;
	if (c == 3) return 12;
	if (c == 2) return 7;
	if (c == 1) return 3;
	return 0;
}

float YardOrd_ShipCostRate(ref NPChar)
{
	if (CheckAttribute(NPChar, "ShipCostRate")) return stf(NPChar.ShipCostRate);
	return 1.0;
}

// the cheapest ship type of the kind (the nation counts when it is demanded): the price of the order is shown for it
int YardOrd_KindPrice(ref NPChar, string shipName, int nation)
{
	int best = 0;
	for (int st = 0; st < SHIP_TYPES_QUANTITY; st++)
	{
		if (!YardOrd_TypeOK(st)) continue;
		ref rs = GetShipByType(st);
		if (rs.Name != shipName) continue;
		if (nation >= 0)
		{
			if (!CheckAttribute(rs, "Nation") || sti(rs.Nation) != nation) continue;
		}
		int p = makeint(YardOrd_ShipCostRate(NPChar) * stf(rs.Price));
		if (best == 0 || p < best) best = p;
	}
	return best;
}

// ---------------------------------------------------------------- the order itself
// choose a kind of ship (class by weights, then a kind of the class, then maybe a nation) and make the offer
void YardOrd_MakeOrder(ref NPChar, string forceShip, int forceNation)
{
	string nm = "";
	int cls = 0;
	int nat = -1;
	int st, i, r, n;
	ref rs;

	if (forceShip != "")
	{
		for (st = 0; st < SHIP_TYPES_QUANTITY; st++)
		{
			if (!YardOrd_TypeOK(st)) continue;
			rs = GetShipByType(st);
			if (rs.Name == forceShip) { nm = forceShip; cls = sti(rs.Class); break; }
		}
	}
	if (nm == "")
	{
		int total = 0;
		for (i = 1; i <= 7; i++) total = total + YardOrd_ClassWeight(i);
		r = rand(total - 1);
		cls = 7;
		for (i = 7; i >= 1; i--)
		{
			r = r - YardOrd_ClassWeight(i);
			if (r < 0) { cls = i; break; }
		}
		string fam[80];
		int fn = 0;
		for (st = 0; st < SHIP_TYPES_QUANTITY; st++)
		{
			if (!YardOrd_TypeOK(st)) continue;
			rs = GetShipByType(st);
			if (sti(rs.Class) != cls) continue;
			bool have = false;
			for (i = 0; i < fn; i++)
			{
				if (fam[i] == rs.Name) { have = true; break; }
			}
			if (!have && fn < 80) { fam[fn] = rs.Name; fn++; }
		}
		if (fn == 0) { nm = "Sloop1"; cls = 5; }
		else { nm = fam[rand(fn - 1)]; }
	}

	// the "style": only for kinds that exist in several nations
	int has[5];
	for (i = 0; i < 5; i++) has[i] = 0;
	for (st = 0; st < SHIP_TYPES_QUANTITY; st++)
	{
		if (!YardOrd_TypeOK(st)) continue;
		rs = GetShipByType(st);
		if (rs.Name != nm) continue;
		if (CheckAttribute(rs, "Nation"))
		{
			n = sti(rs.Nation);
			if (n >= 0 && n < 5) has[n] = 1;
		}
	}
	int nn = 0;
	for (i = 0; i < 5; i++) nn = nn + has[i];
	if (forceNation >= 0 && forceNation < 5 && has[forceNation] == 1) nat = forceNation;
	else
	{
		if (forceShip == "" && nn >= 2 && rand(99) < YardOrd_CfgI("NationChance", 40))
		{
			r = rand(nn - 1);
			for (i = 0; i < 5; i++)
			{
				if (has[i] == 1)
				{
					if (r == 0) { nat = i; break; }
					r--;
				}
			}
		}
	}

	DeleteAttribute(NPChar, "yo");
	NPChar.yo.state = "offered";
	NPChar.yo.ship = nm;
	NPChar.yo.class = cls;
	NPChar.yo.nation = nat;
	NPChar.yo.days = YardOrd_CfgI("BaseDays", 14) + YardOrd_CfgI("DaysPerClass", 4) * (7 - cls);
	Mod_Log("yard_orders: offer " + nm + " class " + cls + " nation " + nat + " days " + NPChar.yo.days);
}

// the pay for the ship chref of the squadron (or 0 if it does not suit the order)
float YardOrd_HullPercent(ref chref)
{
	return GetHullPercent(chref);
}

bool YardOrd_CannonsIntact(ref chref)
{
	int st = GetCharacterShipType(chref);
	if (st == SHIP_NOTUSED) return false;
	if (sti(ShipsTypes[st].CannonsQuantity) <= 0) return false;
	if (GetCaracterShipCannonsType(chref) == CANNON_TYPE_NONECANNON) return false;
	string borts[4];
	borts[0] = "cannonl"; borts[1] = "cannonr"; borts[2] = "cannonf"; borts[3] = "cannonb";
	aref arD, arA;
	for (int k = 0; k < 4; k++)
	{
		string path = "Ship.Cannons.Borts." + borts[k] + ".damages";
		if (!CheckAttribute(chref, path)) continue;
		makearef(arD, chref.Ship.Cannons.Borts.(borts[k]).damages);
		int num = GetAttributesNum(arD);
		for (int j = 0; j < num; j++)
		{
			arA = GetAttributeN(arD, j);
			if (stf(GetAttributeValue(arA)) >= 1.0) return false;
		}
	}
	return true;
}

bool YardOrd_Match(ref NPChar, ref chref)
{
	int st = GetCharacterShipType(chref);
	if (st == SHIP_NOTUSED) return false;
	ref rs = GetShipByType(st);
	if (rs.Name != NPChar.yo.ship) return false;
	int nat = sti(NPChar.yo.nation);
	if (nat >= 0)
	{
		if (!CheckAttribute(rs, "Nation") || sti(rs.Nation) != nat) return false;
	}
	return true;
}

bool YardOrd_CanHandOver(ref chref)
{
	if (!GetRemovable(chref)) return false;
	return GetShipRemovable(chref);
}

// the factor of the price for the condition of the hull: 1 from HullThreshold per cent up, down to 0.5 at a wrecked hull
float YardOrd_HullFactor(ref chref)
{
	float hull = YardOrd_HullPercent(chref);
	float thr = makefloat(YardOrd_CfgI("HullThreshold", 50));
	if (thr > 0.0 && hull < thr) return 0.5 + 0.5 * hull / thr;
	return 1.0;
}

// the additions to the pay: a good hull, a full set of guns, the demanded nation
float YardOrd_Bonus(ref NPChar, ref chref)
{
	float bonus = 0.0;
	if (YardOrd_HullPercent(chref) >= makefloat(YardOrd_CfgI("BonusHullFrom", 80))) bonus = bonus + YardOrd_CfgF("BonusHull", 0.08);
	if (YardOrd_CannonsIntact(chref)) bonus = bonus + YardOrd_CfgF("BonusCannons", 0.06);
	if (sti(NPChar.yo.nation) >= 0) bonus = bonus + YardOrd_CfgF("BonusNation", 0.08);
	return bonus;
}

int YardOrd_Pay(ref NPChar, ref chref)
{
	int st = GetCharacterShipType(chref);
	if (st == SHIP_NOTUSED) return 0;
	ref rs = GetShipByType(st);
	float price = YardOrd_ShipCostRate(NPChar) * stf(rs.Price);
	return makeint(price * YardOrd_CfgF("Pay", 0.7) * YardOrd_HullFactor(chref) * (1.0 + YardOrd_Bonus(NPChar, chref)));
}

string YardOrd_PayInfo(ref NPChar, ref chref)
{
	return "hull " + makeint(YardOrd_HullPercent(chref)) + " hullfactor1000 " + makeint(YardOrd_HullFactor(chref) * 1000.0) + " bonus1000 " + makeint(YardOrd_Bonus(NPChar, chref) * 1000.0) + " guns " + YardOrd_CannonsIntact(chref) + " pay " + YardOrd_Pay(NPChar, chref) + " usual " + YardOrd_UsualPrice(NPChar, chref);
}

// what the yard would pay for the same ship by the usual sale (shipyard.c GetSellPrice without the skill terms): for the comparison in the log
int YardOrd_UsualPrice(ref NPChar, ref chref)
{
	int st = GetCharacterShipType(chref);
	if (st == SHIP_NOTUSED) return 0;
	float price = YardOrd_ShipCostRate(NPChar) * stf(ShipsTypes[st].Price);
	float dmg = 100.0 - YardOrd_HullPercent(chref);
	price = price - 1.5 * price * 0.2 * dmg / 100.0;
	return makeint(price / 3.0);
}

// ---------------------------------------------------------------- state: today, expiry, cooldown
// an accepted order whose time is over turns into a cooldown (once); returns true if it has just expired
bool YardOrd_CheckExpired(ref NPChar)
{
	if (!CheckAttribute(NPChar, "yo.state")) return false;
	if (NPChar.yo.state != "active") return false;
	if (YardOrd_Day() <= sti(NPChar.yo.deadline)) return false;
	NPChar.yo.state = "cooldown";
	NPChar.yo.nextDay = YardOrd_Day() + YardOrd_CfgI("CooldownFail", 5);
	ref PChar = GetMainCharacter();
	if (CheckAttribute(PChar, "yo.npc") && PChar.yo.npc == NPChar.id) DeleteAttribute(PChar, "yo.npc");
	Mod_Log("yard_orders: expired " + NPChar.id);
	return true;
}

int YardOrd_DaysLeft(ref NPChar)
{
	return sti(NPChar.yo.deadline) - YardOrd_Day();
}

// the squadron ships (slots 1..3, not the flagship) that suit the order
int YardOrd_Candidates(ref NPChar, ref PChar, aref slots)
{
	int n = 0;
	for (int i = 1; i < 4; i++)
	{
		int cn = GetCompanionIndex(PChar, i);
		if (cn < 0) continue;
		ref chref = GetCharacter(cn);
		if (!YardOrd_Match(NPChar, chref)) continue;
		if (!YardOrd_CanHandOver(chref)) continue;
		n++;
		string a = "s" + n;
		slots.(a) = i;
	}
	return n;
}

// goods (not ammunition: it stays with the ship) of the ship chref that do not fit into the rest of the squadron (chref itself excluded): 0 = everything fits
int YardOrd_CargoOverflow(ref chref)
{
	ref PChar = GetMainCharacter();
	int fr[4];
	int k, g, q, fq, t;
	for (k = 0; k < 4; k++)
	{
		fr[k] = -1;
		int cn = GetCompanionIndex(PChar, k);
		if (cn < 0) continue;
		if (cn == sti(chref.index)) continue;
		if (!GetRemovable(&Characters[cn])) continue;
		fr[k] = GetCargoFreeSpace(&Characters[cn]);
		if (fr[k] < 0) fr[k] = 0;
	}
	int over = 0;
	for (g = GOOD_FOOD; g < GOODS_QUANTITY; g++)
	{
		q = GetCargoGoods(chref, g);
		if (q <= 0) continue;
		for (k = 0; k < 4; k++)
		{
			if (fr[k] < 0) continue;
			fq = GetGoodQuantityByWeight(g, fr[k]);
			t = q;
			if (fq < t) t = fq;
			if (t > 0)
			{
				fr[k] = fr[k] - GetGoodWeightByType(g, t);
				if (fr[k] < 0) fr[k] = 0;
				q = q - t;
			}
			if (q <= 0) break;
		}
		over = over + q;
	}
	return over;
}

// ---------------------------------------------------------------- the handover: the same removal as the yard sale, without leaks
// slot 1..3 of the squadron; keepLost = 1: goods that do not fit go away with the ship. Returns the pay (0 = nothing happened)
int YardOrd_Handover(ref NPChar, int slot, int keepLost)
{
	ref PChar = GetMainCharacter();
	if (!CheckAttribute(NPChar, "yo.state") || NPChar.yo.state != "active") return 0;
	if (slot < 1 || slot > 3) return 0;
	int cn = GetCompanionIndex(PChar, slot);
	if (cn < 0) return 0;
	ref chref = GetCharacter(cn);
	if (!YardOrd_Match(NPChar, chref) || !YardOrd_CanHandOver(chref)) return 0;
	int over = YardOrd_CargoOverflow(chref);
	if (over > 0 && keepLost == 0) return 0;

	int pay = YardOrd_Pay(NPChar, chref);
	string info = YardOrd_PayInfo(NPChar, chref);
	string shipName = YardOrd_ShipTitleOf(chref);

	// the ship leaves the squadron (the captain becomes a passenger, as in the yard sale / FireCaptain)
	RemoveCharacterCompanion(PChar, chref);
	AddPassenger(PChar, chref, false);
	for (int i = 1; i < 4; i++)
	{
		int oi = GetOfficersIndex(chref, i);
		if (oi > 0)
		{
			ref npc = GetCharacter(oi);
			AddPassenger(PChar, npc, false);
			RemovePassenger(chref, npc);
		}
	}
	// the goods go to the rest of the squadron (ammunition stays with the ship), the crew to the flagship as far as it fits
	for (int g = GOOD_FOOD; g < GOODS_QUANTITY; g++)
	{
		int q = GetCargoGoods(chref, g);
		if (q <= 0) continue;
		RemoveCharacterGoodsSelf(chref, g, q);
		AddCharacterGoods(PChar, g, q);
	}
	int crew = GetCrewQuantity(chref);
	int freeCrew = GetFreeCrewQuantity(PChar);
	int toMove = crew;
	if (toMove > freeCrew) toMove = freeCrew;
	if (toMove > 0) AddCharacterCrew(PChar, toMove);

	// the ship is empty now: the same state the yard sale leaves (ClampShipToEmpty)
	DeleteAttribute(chref, "ship");
	chref.ship.type = SHIP_NOTUSED;
	SetRandomNameToShip(chref);

	AddMoneyToCharacter(PChar, pay);
	AddCharacterExpToSkill(PChar, "Commerce", pay / 1200);
	Statistic_AddValue(PChar, "SellShip", 1);

	NPChar.yo.state = "cooldown";
	NPChar.yo.nextDay = YardOrd_Day() + YardOrd_CfgI("CooldownDone", 3);
	DeleteAttribute(NPChar, "yo.pick");
	DeleteAttribute(PChar, "yo");
	Log_SetStringToLog("Корабель " + shipName + " передано замовнику. Отримано " + pay + " золотих.");
	Mod_Log("yard_orders: delivered " + NPChar.yo.ship + " " + info + " moved_crew " + toMove + " goods_not_fitting " + over);
	return pay;
}

// ---------------------------------------------------------------- the dialog (nodes yo_* of the shipbuilder, see patches/yard.patch)
string YardOrd_ShipTitleOf(ref chref)
{
	return XI_ConvertString(GetShipTypeName(chref)) + " " + chref.Ship.Name;
}

string YardOrd_ShipLine(ref chref, int pay)
{
	return YardOrd_ShipTitleOf(chref) + ", корпус " + makeint(YardOrd_HullPercent(chref)) + "%, " + pay + " золотих";
}

void YardOrd_NodeBack(aref Link, string text)
{
	Link.l9 = text;
	Link.l9.go = "shipyard";
}

void YardOrd_NodeStart(ref NPChar, aref Link, ref d)
{
	ref PChar = GetMainCharacter();
	bool expired = YardOrd_CheckExpired(NPChar);
	if (expired)
	{
		d.Text = "Ти не встиг: час замовлення минув, замовник знайшов інший корабель. Нове замовлення в мене буде не раніше ніж через " + YardOrd_CfgI("CooldownFail", 5) + " дн.";
		YardOrd_NodeBack(Link, "Шкода. Що ж, інша справа.");
		return;
	}
	// the player has taken an order of another shipbuilder
	if (CheckAttribute(PChar, "yo.npc") && PChar.yo.npc != NPChar.id)
	{
		ref other = CharacterFromID(PChar.yo.npc);
		bool otherExpired = YardOrd_CheckExpired(other);
		if (!otherExpired)
		{
			d.Text = "Ти ж уже взявся за замовлення майстра " + GetFullName(other) + ". Спершу закінчи з ним чи відмовся від нього, а тоді приходь до мене.";
			YardOrd_NodeBack(Link, "Добре, ще побачимось.");
			return;
		}
	}
	string state = "";
	if (CheckAttribute(NPChar, "yo.state")) state = NPChar.yo.state;
	if (state == "active")
	{
		d.Text = "Ну що, як моє замовлення? Мені потрібен корабель: " + YardOrd_OrderTitle(NPChar) + ", клас " + NPChar.yo.class + ". Залишилось: " + YardOrd_DaysLeft(NPChar) + " дн.";
		Link.l1 = "Я пригнав корабель, який ти просив.";
		Link.l1.go = "yo_deliver";
		Link.l2 = "Я відмовляюсь від цього замовлення.";
		Link.l2.go = "yo_cancel_ask";
		YardOrd_NodeBack(Link, "Я ще працюю над цим.");
		return;
	}
	if (state == "cooldown")
	{
		if (YardOrd_Day() < sti(NPChar.yo.nextDay))
		{
			d.Text = "Зараз нових замовлень нема. Зазирни до мене через " + (sti(NPChar.yo.nextDay) - YardOrd_Day()) + " дн.";
			YardOrd_NodeBack(Link, "Зазирну пізніше.");
			return;
		}
		state = "";
	}
	if (state != "offered")
	{
		YardOrd_MakeOrder(NPChar, Mod_Config("additional_quests", "YardOrders.ForceShip", ""), YardOrd_CfgI("ForceNation", -1));
	}
	int nat = sti(NPChar.yo.nation);
	float bsum = makefloat(YardOrd_KindPrice(NPChar, NPChar.yo.ship, nat)) * YardOrd_CfgF("Pay", 0.7);
	int lo = makeint(bsum);
	float allb = YardOrd_CfgF("BonusHull", 0.08) + YardOrd_CfgF("BonusCannons", 0.06);
	if (nat >= 0) allb = allb + YardOrd_CfgF("BonusNation", 0.08);
	int hi = makeint(bsum * (1.0 + allb));
	d.Text = "Так, є одна справа. Мені замовили корабель: " + YardOrd_OrderTitle(NPChar) + ", клас " + NPChar.yo.class + ". Пригони такий, захоплений у бою, - і я заплачу від " + lo + " до " + hi + " золотих. Це набагато більше, ніж верф дає за корабель при звичайному продажу. Непошкоджений корпус і цілі гармати додадуть до ціни, дуже побитий - зменшать. Строк: " + NPChar.yo.days + " дн. Береш замовлення?";
	Link.l1 = "Беру. Корабель буде.";
	Link.l1.go = "yo_accept";
	YardOrd_NodeBack(Link, "Не зараз.");
}

void YardOrd_NodeAccept(ref NPChar, aref Link, ref d)
{
	ref PChar = GetMainCharacter();
	string state = "";
	if (CheckAttribute(NPChar, "yo.state")) state = NPChar.yo.state;
	if (state == "active")
	{
		Mod_Log("yard_orders: accept ignored, already active " + NPChar.id);
		d.Text = "Ми вже домовились: чекаю на мій корабель - " + YardOrd_OrderTitle(NPChar) + ". Залишилось: " + YardOrd_DaysLeft(NPChar) + " дн.";
		Link.l1 = "Пам'ятаю.";
		Link.l1.go = "exit";
		return;
	}
	if (state != "offered")
	{
		Mod_Log("yard_orders: accept ignored, nothing offered " + NPChar.id);
		d.Text = "Яке замовлення? Зараз я нічого не пропонував.";
		YardOrd_NodeBack(Link, "Вибач, помилився.");
		return;
	}
	if (CheckAttribute(PChar, "yo.npc") && PChar.yo.npc != NPChar.id)
	{
		Mod_Log("yard_orders: accept refused, another order " + PChar.yo.npc);
		d.Text = "Ти вже взявся за замовлення в іншого майстра. Закінчи з ним.";
		YardOrd_NodeBack(Link, "Гаразд.");
		return;
	}
	NPChar.yo.state = "active";
	NPChar.yo.deadline = YardOrd_Day() + sti(NPChar.yo.days);
	PChar.yo.npc = NPChar.id;
	Mod_Log("yard_orders: accepted " + NPChar.yo.ship + " nation " + NPChar.yo.nation + " deadline day " + NPChar.yo.deadline);
	d.Text = "Домовились. Чекаю на корабель: " + YardOrd_OrderTitle(NPChar) + ". Строк: " + NPChar.yo.days + " дн. Захопи його в бою й приведи в мою гавань, потім поговоримо про гроші.";
	Link.l1 = "Буде зроблено.";
	Link.l1.go = "exit";
}

void YardOrd_NodeCancelAsk(ref NPChar, aref Link, ref d)
{
	d.Text = "Ти точно відмовляєшся? Тоді нове замовлення в мене буде не раніше ніж через " + YardOrd_CfgI("CooldownCancel", 2) + " дн.";
	Link.l1 = "Так, відмовляюсь.";
	Link.l1.go = "yo_cancel";
	Link.l2 = "Ні, я ще впораюсь.";
	Link.l2.go = "shipyard";
}

void YardOrd_NodeCancel(ref NPChar, aref Link, ref d)
{
	ref PChar = GetMainCharacter();
	if (CheckAttribute(NPChar, "yo.state") && NPChar.yo.state == "active")
	{
		NPChar.yo.state = "cooldown";
		NPChar.yo.nextDay = YardOrd_Day() + YardOrd_CfgI("CooldownCancel", 2);
		DeleteAttribute(NPChar, "yo.pick");
		if (CheckAttribute(PChar, "yo.npc") && PChar.yo.npc == NPChar.id) DeleteAttribute(PChar, "yo");
		Mod_Log("yard_orders: cancelled " + NPChar.id);
		d.Text = "Шкода, але що ж. Я знайду іншого виконавця.";
	}
	else
	{
		Mod_Log("yard_orders: cancel ignored " + NPChar.id);
		d.Text = "Нічого скасовувати: ми ні про що не домовлялись.";
	}
	YardOrd_NodeBack(Link, "Бувай.");
}

void YardOrd_NodeDeliver(ref NPChar, aref Link, ref d)
{
	ref PChar = GetMainCharacter();
	if (YardOrd_CheckExpired(NPChar) || !CheckAttribute(NPChar, "yo.state") || NPChar.yo.state != "active")
	{
		Mod_Log("yard_orders: deliver refused, no active order " + NPChar.id);
		d.Text = "Яке замовлення? У нас зараз немає домовленостей про корабель.";
		YardOrd_NodeBack(Link, "Вибач.");
		return;
	}
	object slots;
	aref arSlots;
	makearef(arSlots, slots);
	int n = YardOrd_Candidates(NPChar, PChar, arSlots);
	if (n == 0)
	{
		bool flag = YardOrd_Match(NPChar, PChar);
		bool sameKind = false;
		bool sameClass = false;
		bool locked = false;
		for (int i = 1; i < 4; i++)
		{
			int cn = GetCompanionIndex(PChar, i);
			if (cn < 0) continue;
			ref chref = GetCharacter(cn);
			int st = GetCharacterShipType(chref);
			if (st == SHIP_NOTUSED) continue;
			ref rs = GetShipByType(st);
			if (rs.Name == NPChar.yo.ship)
			{
				if (!YardOrd_CanHandOver(chref)) locked = true;
				else sameKind = true;
			}
			else
			{
				if (sti(rs.Class) == sti(NPChar.yo.class)) sameClass = true;
			}
		}
		if (flag)
		{
			Mod_Log("yard_orders: deliver refused, only the flagship matches");
			d.Text = "Але ж це корабель, на якому ти сам ходиш! Флагман я не візьму. Приведи окремий корабель у своїй ескадрі.";
		}
		else
		{
			if (locked)
			{
				Mod_Log("yard_orders: deliver refused, the matching ship cannot be handed over");
				d.Text = "Такий корабель у тебе є, але він не твій, щоб його віддавати. Мені потрібен інший.";
			}
			else
			{
				if (sameKind)
				{
					Mod_Log("yard_orders: deliver refused, wrong nation");
					d.Text = "Корабель того ж типу, та не тієї будови: мені потрібен " + YardOrd_OrderTitle(NPChar) + ".";
				}
				else
				{
					if (sameClass)
					{
						Mod_Log("yard_orders: deliver refused, wrong kind (same class)");
						d.Text = "Клас той самий, та це не те, що замовлено. Мені потрібен " + YardOrd_OrderTitle(NPChar) + ".";
					}
					else
					{
						Mod_Log("yard_orders: deliver refused, no matching ship");
						d.Text = "У твоїй ескадрі немає того, що мені потрібно. Мені потрібен " + YardOrd_OrderTitle(NPChar) + ", клас " + NPChar.yo.class + ".";
					}
				}
			}
		}
		YardOrd_NodeBack(Link, "Тоді я ще пошукаю.");
		return;
	}
	d.Text = "Дай погляну. Який із кораблів ти пропонуєш?";
	for (int k = 1; k <= n; k++)
	{
		string a = "s" + k;
		int slot = sti(slots.(a));
		ref sh = GetCharacter(GetCompanionIndex(PChar, slot));
		string l = "l" + k;
		Link.(l) = YardOrd_ShipLine(sh, YardOrd_Pay(NPChar, sh));
		Link.(l).go = "yo_pick_" + slot;
	}
	YardOrd_NodeBack(Link, "Передумав.");
}

void YardOrd_NodePick(ref NPChar, aref Link, ref d, int slot)
{
	ref PChar = GetMainCharacter();
	int cn = GetCompanionIndex(PChar, slot);
	if (!CheckAttribute(NPChar, "yo.state") || NPChar.yo.state != "active" || cn < 0)
	{
		Mod_Log("yard_orders: pick refused");
		d.Text = "Щось не так: цього корабля вже нема.";
		YardOrd_NodeBack(Link, "Вибач.");
		return;
	}
	ref chref = GetCharacter(cn);
	if (!YardOrd_Match(NPChar, chref) || !YardOrd_CanHandOver(chref))
	{
		Mod_Log("yard_orders: pick refused, the ship does not suit");
		d.Text = "Цей корабель мені не підходить.";
		YardOrd_NodeBack(Link, "Вибач.");
		return;
	}
	NPChar.yo.pick = slot;
	int pay = YardOrd_Pay(NPChar, chref);
	int hull = makeint(YardOrd_HullPercent(chref));
	string t = "Дивлюсь: " + YardOrd_ShipTitleOf(chref) + ", корпус " + hull + "%";
	if (YardOrd_CannonsIntact(chref)) t = t + ", гармати цілі";
	else t = t + ", гармати не в повному порядку";
	t = t + ". Плачу " + pay + " золотих (звичайна ціна верфі була б близько " + YardOrd_UsualPrice(NPChar, chref) + "). Боєзапас лишається на кораблі, решту вантажу з трюму й матросів ти забираєш на свої кораблі.";
	int over = YardOrd_CargoOverflow(chref);
	if (over > 0)
	{
		t = t + " Але в твоїх трюмах не вистачає місця для його вантажу. Звільни місце, або віддай корабель разом із вантажем: тоді те, що не влізає, пропаде.";
		d.Text = t;
		Link.l1 = "Віддаю разом із вантажем.";
		Link.l1.go = "yo_do_cargo";
		Link.l2 = "Піду розвантажусь і повернусь.";
		Link.l2.go = "shipyard";
		return;
	}
	d.Text = t + " Згоден?";
	Link.l1 = "Згоден, забирай.";
	Link.l1.go = "yo_do";
	Link.l2 = "Ні, я ще подумаю.";
	Link.l2.go = "shipyard";
}

void YardOrd_NodeDo(ref NPChar, aref Link, ref d, int keepLost)
{
	int slot = 0;
	if (CheckAttribute(NPChar, "yo.pick")) slot = sti(NPChar.yo.pick);
	int pay = YardOrd_Handover(NPChar, slot, keepLost);
	if (pay > 0)
	{
		d.Text = "Чудово! Ось твої " + pay + " золотих. З тобою приємно мати справу.";
		Link.l1 = "Дякую, і тобі всього найкращого.";
		Link.l1.go = "exit";
	}
	else
	{
		Mod_Log("yard_orders: handover failed");
		d.Text = "Не виходить: щось змінилося з кораблем, чи з вантажем, чи з нашою домовленістю. Давай спершу.";
		YardOrd_NodeBack(Link, "Добре.");
	}
}

// one entry for all yo_* nodes of the dialog
void YardOrd_Dialog(ref NPChar, aref Link, ref d)
{
	string node = Dialog.CurrentNode;
	if (node == "yo_start") { YardOrd_NodeStart(NPChar, Link, d); return; }
	if (node == "yo_accept") { YardOrd_NodeAccept(NPChar, Link, d); return; }
	if (node == "yo_cancel_ask") { YardOrd_NodeCancelAsk(NPChar, Link, d); return; }
	if (node == "yo_cancel") { YardOrd_NodeCancel(NPChar, Link, d); return; }
	if (node == "yo_deliver") { YardOrd_NodeDeliver(NPChar, Link, d); return; }
	if (node == "yo_pick_1") { YardOrd_NodePick(NPChar, Link, d, 1); return; }
	if (node == "yo_pick_2") { YardOrd_NodePick(NPChar, Link, d, 2); return; }
	if (node == "yo_pick_3") { YardOrd_NodePick(NPChar, Link, d, 3); return; }
	if (node == "yo_do") { YardOrd_NodeDo(NPChar, Link, d, 0); return; }
	if (node == "yo_do_cargo") { YardOrd_NodeDo(NPChar, Link, d, 1); return; }
}

// ---------------------------------------------------------------- test helpers (the tests drive the real dialog; these only prepare the squadron)
// puts a ship of the kind shipName (ShipsTypes name) and nation (-1 = the first one) under the character charId and into the squadron of the hero
void YardOrd_TestShip(string charId, string shipName, int nation, int hullPct)
{
	ref PChar = GetMainCharacter();
	int found = -1;
	for (int st = 0; st < SHIP_TYPES_QUANTITY; st++)
	{
		if (!YardOrd_TypeOK(st)) continue;
		ref rs = GetShipByType(st);
		if (rs.Name != shipName) continue;
		if (nation >= 0)
		{
			if (!CheckAttribute(rs, "Nation") || sti(rs.Nation) != nation) continue;
		}
		found = st;
		break;
	}
	if (found < 0)
	{
		Mod_Log("yard_orders: test: no ship type " + shipName + " nation " + nation);
		return;
	}
	ref chref = CharacterFromID(charId);
	DeleteAttribute(chref, "Ship");
	chref.Ship.Type = found;
	SetRandomNameToShip(chref);
	SetBaseShipData(chref);
	chref.Ship.HP = makefloat(sti(ShipsTypes[found].HP)) * makefloat(hullPct) / 100.0;
	SetCompanionIndex(PChar, -1, sti(chref.index));
	Mod_Log("yard_orders: test ship " + shipName + " type " + found + " hull " + makeint(GetHullPercent(chref)) + " for " + charId + " cargo load " + GetCargoLoad(chref) + " crew " + GetCrewQuantity(chref));
}

// the same for the flagship of the hero
void YardOrd_TestFlagship(string shipName, int nation, int hullPct)
{
	ref PChar = GetMainCharacter();
	int found = -1;
	for (int st = 0; st < SHIP_TYPES_QUANTITY; st++)
	{
		if (!YardOrd_TypeOK(st)) continue;
		ref rs = GetShipByType(st);
		if (rs.Name != shipName) continue;
		if (nation >= 0)
		{
			if (!CheckAttribute(rs, "Nation") || sti(rs.Nation) != nation) continue;
		}
		found = st;
		break;
	}
	if (found < 0) return;
	PChar.Ship.Type = found;
	SetBaseShipData(PChar);
	PChar.Ship.HP = makefloat(sti(ShipsTypes[found].HP)) * makefloat(hullPct) / 100.0;
	Mod_Log("yard_orders: test flagship " + shipName + " type " + found);
}

// the state of the order of a shipbuilder, of the squadron and of the money
void YardOrd_TestDump(string npcId)
{
	ref PChar = GetMainCharacter();
	ref npc = CharacterFromID(npcId);
	string state = "none";
	if (CheckAttribute(npc, "yo.state")) state = npc.yo.state;
	string s = "yard_orders: DUMP state " + state;
	if (CheckAttribute(npc, "yo.ship")) s = s + " ship " + npc.yo.ship + " class " + npc.yo.class + " nation " + npc.yo.nation + " days " + npc.yo.days;
	if (CheckAttribute(npc, "yo.deadline")) s = s + " deadline " + npc.yo.deadline;
	if (CheckAttribute(npc, "yo.nextDay")) s = s + " nextDay " + npc.yo.nextDay;
	s = s + " today " + YardOrd_Day() + " money " + PChar.money + " pchar.yo.npc ";
	if (CheckAttribute(PChar, "yo.npc")) s = s + PChar.yo.npc; else s = s + "-";
	s = s + " squadron";
	for (int i = 0; i < 4; i++)
	{
		int cn = GetCompanionIndex(PChar, i);
		if (cn < 0) { s = s + " [" + i + ":-]"; continue; }
		ref ch = GetCharacter(cn);
		s = s + " [" + i + ":" + ch.id + " type " + GetCharacterShipType(ch);
		if (GetCharacterShipType(ch) != SHIP_NOTUSED) s = s + " " + ShipsTypes[GetCharacterShipType(ch)].Name + " load " + GetCargoLoad(ch) + " crew " + GetCrewQuantity(ch);
		s = s + "]";
	}
	s = s + " passengers " + GetPassengersQuantity(PChar) + " flagload " + GetCargoLoad(PChar) + " flagcap " + GetCargoMaxSpace(PChar) + " flagcrew " + GetCrewQuantity(PChar);
	Mod_Log(s);
}

// the pay for the ship of the character charId under the order of the shipbuilder npcId
void YardOrd_TestPay(string npcId, string charId)
{
	ref npc = CharacterFromID(npcId);
	ref chref = CharacterFromID(charId);
	Mod_Log("yard_orders: payinfo " + charId + " match " + YardOrd_Match(npc, chref) + " " + YardOrd_PayInfo(npc, chref));
}

// an order for the test: the kind, the nation (-1 = any) and the days
void YardOrd_TestOrder(string npcId, string shipName, int nation)
{
	ref npc = CharacterFromID(npcId);
	YardOrd_MakeOrder(npc, shipName, nation);
}

// how many ship kinds the random choice can pick per class (a check of the data the mod relies on)
void YardOrd_TestKinds()
{
	int cnt[8];
	int i, st;
	for (i = 0; i < 8; i++) cnt[i] = 0;
	for (st = 0; st < SHIP_TYPES_QUANTITY; st++)
	{
		if (!YardOrd_TypeOK(st)) continue;
		cnt[sti(ShipsTypes[st].Class)]++;
	}
	Mod_Log("yard_orders: kinds quantity " + SHIP_TYPES_QUANTITY + " by class 1:" + cnt[1] + " 2:" + cnt[2] + " 3:" + cnt[3] + " 4:" + cnt[4] + " 5:" + cnt[5] + " 6:" + cnt[6] + " 7:" + cnt[7]);
}

// 200 random orders: how often each class and nation comes up
void YardOrd_TestRandom(string npcId, int count)
{
	ref npc = CharacterFromID(npcId);
	int cls[8];
	int nat = 0;
	int i;
	for (i = 0; i < 8; i++) cls[i] = 0;
	for (i = 0; i < count; i++)
	{
		YardOrd_MakeOrder(npc, "", -1);
		cls[sti(npc.yo.class)]++;
		if (sti(npc.yo.nation) >= 0) nat++;
	}
	Mod_Log("yard_orders: random " + count + " class1:" + cls[1] + " class2:" + cls[2] + " class3:" + cls[3] + " class4:" + cls[4] + " class5:" + cls[5] + " class6:" + cls[6] + " class7:" + cls[7] + " withNation:" + nat);
}
