// Mod "Courier of letters" (courier). NOTE: this file is saved in cp1251 (the engine reads scripts in that code page); the Ukrainian texts below are cp1251 letters.
// To edit it:  iconv -f cp1251 -t utf-8 courier.c > x.c ... iconv -f utf-8 -t cp1251 x.c > courier.c   (Mod_Log lines stay ASCII).
//
// What it does: the tavern keeper gives a sealed letter (an inventory item "courier_letter") for a tavern keeper / mayor / port official of another colony.
// The player can break the seal on the Items page and read it (news inside: true or false). Delivered with the seal broken the addressee may react
// (bounty of his nation +, the hero is thrown into jail through the original hunters' jail flow). Late = less pay, lost letter = small reputation loss.
// State lives in attributes of Characters[0]: courier.* (the job) and courierTip.* (a true tip about a merchant ship); test overrides: courierTest.*
// (rcpt city / type, outcome = jail|lucky, tip = true|false, kind = trade|war|merchant|gossip, force = 1: the tavern keeper always has a letter).

#event_handler("NextDay", "Courier_NextDay");

void Courier_Init()
{
	Mod_Log("courier: loaded");
}

// ------------------------------------------------------------------------------------------------ small helpers
int Courier_Cfg(string key, int def)
{
	return sti(Mod_Config("additional_quests", "Courier." + key, "" + def));
}

string Courier_Test(string key)
{
	ref pc = GetMainCharacter();
	if (CheckAttribute(pc, "courierTest." + key)) return pc.courierTest.(key);
	return "";
}

int Courier_Active()
{
	ref pc = GetMainCharacter();
	if (CheckAttribute(pc, "courier.active"))
	{
		if (sti(pc.courier.active) == 1) return 1;
	}
	return 0;
}

int Courier_HasLetter()
{
	if (CheckCharacterItem(GetMainCharacter(), "courier_letter")) return 1;
	return 0;
}

int Courier_DaysPast()
{
	return GetQuestPastDayParam("courier");
}

// the letter item lives in the last slot of the Items array (the mod patch grew ITEMS_QUANTITY by one); a save of the plain game has it empty
void Courier_EnsureItem()
{
	ref itm;
	if (GetItemIndex("courier_letter") >= 0) return;
	makeref(itm, Items[ITEMS_QUANTITY - 1]);
	if (itm.id != "" && itm.id != "item" + ITEMS_QUANTITY)
	{
		Mod_Log("courier: NO FREE ITEM SLOT (last slot holds " + itm.id + ")");
		return;
	}
	itm.id = "courier_letter";
	itm.name = "itmname_courier_letter";
	itm.describe = "itmdescr_courier_letter";
	itm.model = "";
	itm.picIndex = 10;
	itm.picTexture = "ITEMS_4";
	itm.price = 0;
	itm.Weight = 0.1;
	itm.ItemType = "QUESTITEMS";
	itm.shown = false;
	Mod_Log("courier: item registered in slot " + (ITEMS_QUANTITY - 1));
}

void Courier_ItemLook(int opened)
{
	int i = GetItemIndex("courier_letter");
	if (i < 0) return;
	if (opened == 1) Items[i].picIndex = 16;
	else Items[i].picIndex = 10;
}

// "tavern" / "gov" / "port" for a character that may take a letter (a real, living, accessible, non-pirate, non-story person), else ""
string Courier_NpcType(ref ch)
{
	if (!CheckAttribute(ch, "id")) return "";
	if (ch.id == "") return "";
	if (!CheckAttribute(ch, "city")) return "";
	if (ch.city == "" || ch.city == "Nevis") return "";
	if (!CheckAttribute(ch, "nation")) return "";
	if (sti(ch.nation) == PIRATE) return "";
	if (!CheckAttribute(ch, "Dialog.Filename")) return "";
	if (!CheckAttribute(ch, "location")) return "";
	if (ch.location == "" || ch.location == "none") return "";
	if (LAi_IsDead(ch)) return "";
	if (CheckAttribute(ch, "TavernMan")) return "tavern";
	if (CheckAttribute(ch, "Portman") && ch.Dialog.Filename == "portman_dialog.c") return "port";
	if (CheckAttribute(ch, "Cityclass") && CheckAttribute(ch, "MainDialog"))
	{
		if (ch.Cityclass == "Gover" && findsubstr(ch.Dialog.Filename, "govenor", 0) >= 0) return "gov";
	}
	return "";
}

string Courier_RoleName(string tp)
{
	if (tp == "tavern") return "господар таверни";
	if (tp == "gov") return "мер";
	return "начальник порту";
}

string Courier_NationShort(int nat)
{
	return NationShortName(nat);
}

string Courier_City(string city)
{
	return GetCityName(city);
}

void Courier_Say(string text)
{
	Dialog.Text = text;
}

void Courier_Answer(int n, string text, string go)
{
	aref lnk;
	string a = "l" + n;
	makearef(lnk, Dialog.Links);
	lnk.(a) = text;
	lnk.(a).go = go;
}

// ------------------------------------------------------------------------------------------------ choosing the addressee
int Courier_PickRecipient(string fromCity)
{
	ref pc = GetMainCharacter();
	ref ch;
	int other[300];
	int any[300];
	int nOther = 0;
	int nAny = 0;
	int n;
	string tp;
	string wantType = Courier_Test("type");
	string wantCity = Courier_Test("city");
	string fromIsland = GetIslandByCityName(fromCity);

	for (n = 1; n < MAX_CHARACTERS; n++)
	{
		makeref(ch, Characters[n]);
		tp = Courier_NpcType(ch);
		if (tp == "") continue;
		if (ch.city == fromCity) continue;
		if (wantCity != "" && ch.city != wantCity) continue;
		if (wantType != "" && tp != wantType) continue;
		if (GetNationRelation2MainCharacter(sti(ch.nation)) == RELATION_ENEMY) continue;
		if (ChangeCharacterHunterScore(pc, NationShortName(sti(ch.nation)) + "hunter", 0) >= 22) continue;
		if (nAny < 300)
		{
			any[nAny] = n;
			nAny++;
		}
		if (nOther < 300 && GetIslandByCityName(ch.city) != fromIsland)
		{
			other[nOther] = n;
			nOther++;
		}
	}
	if (nOther > 0) return other[rand(nOther - 1)];
	if (nAny > 0) return any[rand(nAny - 1)];
	return -1;
}

// ------------------------------------------------------------------------------------------------ the news in the letter
string Courier_ShipName()
{
	switch (rand(11))
	{
		case 0: return "Санта-Марія"; break;
		case 1: return "Золота Чайка"; break;
		case 2: return "Вірна Присяга"; break;
		case 3: return "Морський Вовк"; break;
		case 4: return "Королева Анна"; break;
		case 5: return "Біла Лілія"; break;
		case 6: return "Доброчинність"; break;
		case 7: return "Нептун"; break;
		case 8: return "Сан-Хуан"; break;
		case 9: return "Весела Вдова"; break;
		case 10: return "Тріумф"; break;
	}
	return "Сімейна Справа";
}

string Courier_Gossip()
{
	switch (rand(8))
	{
		case 0: return "Кажуть, біля мису бачили морського змія завбільшки з добрий галеон. Я не вірю, але моряки з'їли усі свічки з церкви.";
		case 1: return "Мій кузен клянеться, що дух старого капітана ходить по палубі «Нептуна» і вимагає рому. Рому, звісно, ніхто не шкодує.";
		case 2: return "У нас тут переконані, що завтра пролунає великий гуркіт, але це, певно, лише гармата нового коменданта: він дуже любить салюти.";
		case 3: return "Кажуть, на сусідньому острові закопано скарб, а карту до нього розірвано на дев'ять частин. Я бачив уже одинадцять.";
		case 4: return "Один моряк божиться, що бачив, як чайка вкрала капелюха в самого губернатора. Губернатор, кажуть, поклявся помститися всім чайкам.";
		case 5: return "Тутешній цирульник стверджує, що коли ромові бочки лягають на північний бік, вітер міняється на південь. Бочок у нього, правда, жодної.";
		case 6: return "Мені розповіли, що десь у протоках живе біла акула, яка не їсть нікого, хто вчасно сплатив борги. Тому на пристані стало тісно.";
		case 7: return "Кажуть, іспанці вирішили перейти на чай. Ніхто не знає, чи це правда, але на всякий випадок в мене вже склав запас сухарів.";
	}
	return "Подейкують, що завтра повернеться Ной і збере по парі усіх, хто лишився на рейді. Тож пильнуйте, щоб Ваш корабель не опинився в списку.";
}

// the tip: kind trade / war / merchant / gossip; the truth is decided here and written to pc.courier.tip*
// returns the text of the postscript (Ukrainian)
string Courier_MakeTip(string fromCity)
{
	ref pc = GetMainCharacter();
	ref ch;
	ref st;
	string kind = Courier_Test("kind");
	string truth = Courier_Test("tip");
	int wantTrue = 0;
	int n;
	int g;
	int tt;
	int tries;
	int a;
	int b;
	int nat;
	int found;
	int cnt;
	int cand[60];
	int nats[4];
	string gn;
	string txt;
	string cityA;
	string cityB;

	if (rand(99) < Courier_Cfg("TipTruePct", 55)) wantTrue = 1;
	if (truth == "true") wantTrue = 1;
	if (truth == "false") wantTrue = 0;
	if (kind == "")
	{
		n = rand(99);
		kind = "gossip";
		if (n < 30) kind = "trade";
		else if (n < 55) kind = "war";
		else if (n < 80) kind = "merchant";
	}

	nats[0] = ENGLAND;
	nats[1] = FRANCE;
	nats[2] = SPAIN;
	nats[3] = HOLLAND;

	// a place where the price of a good is really high (import) or really low (export): the stores of the game know it
	if (kind == "trade")
	{
		cnt = 0;
		for (n = 1; n < MAX_CHARACTERS; n++)
		{
			makeref(ch, Characters[n]);
			if (!CheckAttribute(ch, "StoreNum")) continue;
			if (!CheckAttribute(ch, "city")) continue;
			if (ch.city == "" || ch.city == fromCity) continue;
			if (ch.city == "Smugglers_Lair" || ch.city == "FortBucaniers" || ch.city == "PirFort") continue;
			if (!CheckAttribute(ch, "nation") || sti(ch.nation) == PIRATE) continue;
			if (cnt < 60)
			{
				cand[cnt] = n;
				cnt++;
			}
		}
		found = 0;
		for (tries = 0; tries < 60 && cnt > 0 && found == 0; tries++)
		{
			makeref(ch, Characters[cand[rand(cnt - 1)]]);
			st = &stores[sti(ch.StoreNum)];
			g = GOOD_WHEAT + rand(GOOD_OIL - GOOD_WHEAT);
			gn = Goods[g].Name;
			if (!CheckAttribute(st, "Goods." + gn)) continue;
			if (sti(st.Goods.(gn).NotUsed) == 1) continue;
			tt = sti(st.Goods.(gn).TradeType);
			if (wantTrue == 1 && tt != TRADE_TYPE_IMPORT) continue;
			if (wantTrue == 0 && tt != TRADE_TYPE_EXPORT) continue;
			found = 1;
		}
		if (found == 1)
		{
			pc.courier.tipKind = "trade";
			pc.courier.tipTrue = wantTrue;
			pc.courier.tipWhere = ch.city;
			pc.courier.tipGood = gn;
			Mod_Log("courier: tip trade true=" + wantTrue + " city=" + ch.city + " good=" + gn + " tradetype=" + tt);
			return "Ще одне, суто між нами: у місті " + Courier_City(ch.city) + " торговці просто виривають одне в одного товар «" + XI_ConvertString(gn) + "», і ціни там зараз просто небесні. Хто довезе трюм цього добра, не пошкодує.";
		}
		kind = "war";
	}

	// two nations that really are at war (a true tip) / are not (a false one): "a squadron is going to attack the colony Y"
	if (kind == "war")
	{
		found = 0;
		for (tries = 0; tries < 60 && found == 0; tries++)
		{
			a = nats[rand(3)];
			b = nats[rand(3)];
			if (a == b) continue;
			tt = GetNationRelation(a, b);
			if (wantTrue == 1 && tt != RELATION_ENEMY) continue;
			if (wantTrue == 0 && tt == RELATION_ENEMY) continue;
			found = 1;
		}
		cnt = 0;
		if (found == 1)
		{
			for (n = 1; n < MAX_CHARACTERS; n++)
			{
				makeref(ch, Characters[n]);
				if (Courier_NpcType(ch) != "gov") continue;
				if (sti(ch.nation) != b) continue;
				if (cnt < 60)
				{
					cand[cnt] = n;
					cnt++;
				}
			}
		}
		if (found == 1 && cnt > 0)
		{
			makeref(ch, Characters[cand[rand(cnt - 1)]]);
			pc.courier.tipKind = "war";
			pc.courier.tipTrue = wantTrue;
			pc.courier.tipWhere = ch.city;
			Mod_Log("courier: tip war true=" + wantTrue + " attacker=" + a + " target=" + ch.city + " targetnation=" + b + " relation=" + GetNationRelation(a, b));
			return "І ще: в порту шепочуться, що ескадра " + NationNameGenitive(a) + " вже збирається напасти на місто " + Courier_City(ch.city) + ". Хто тримає там товар чи гроші, нехай подумає завчасно. Жодного слова нікому.";
		}
		kind = "merchant";
	}

	// a merchant ship: if the tip is true, the first merchant of that nation that the hero meets at sea carries this cargo under this name (hook in SEA_AI/AIFantom.c)
	if (kind == "merchant")
	{
		cnt = 0;
		nat = nats[rand(3)];
		for (n = 1; n < MAX_CHARACTERS; n++)
		{
			makeref(ch, Characters[n]);
			if (Courier_NpcType(ch) != "gov") continue;
			if (sti(ch.nation) != nat) continue;
			if (cnt < 60)
			{
				cand[cnt] = n;
				cnt++;
			}
		}
		if (cnt >= 2)
		{
			a = cand[rand(cnt - 1)];
			b = cand[rand(cnt - 1)];
			if (a == b) b = cand[(rand(cnt - 2) + 1 + cnt - 1) % cnt];
			cityA = Characters[a].city;
			cityB = Characters[b].city;
			g = GOOD_WHEAT + rand(GOOD_OIL - GOOD_WHEAT);
			gn = Goods[g].Name;
			txt = Courier_ShipName();
			pc.courier.tipKind = "merchant";
			pc.courier.tipTrue = wantTrue;
			pc.courier.tipWhere = cityA;
			pc.courier.tipGood = gn;
			pc.courier.tipShip = txt;
			if (wantTrue == 1)
			{
				DeleteAttribute(pc, "courierTip");
				pc.courierTip.nation = nat;
				pc.courierTip.ship = txt;
				pc.courierTip.good = g;
				pc.courierTip.goodName = gn;
				SaveCurrentQuestDateParam("courierTip");
			}
			Mod_Log("courier: tip merchant true=" + wantTrue + " ship=" + g + " nation=" + nat + " from=" + cityA + " to=" + cityB + " good=" + gn);
			return "Тепер про справи: із міста " + Courier_City(cityA) + " до міста " + Courier_City(cityB) + " вийшов торговий корабель «" + txt + "» під прапором " + NationNameGenitive(nat) + ", трюм повний товару «" + XI_ConvertString(gn) + "», а охорони, кажуть, нема. Тільки не кажіть, що це від мене.";
		}
	}

	pc.courier.tipKind = "gossip";
	pc.courier.tipTrue = -1;
	Mod_Log("courier: tip gossip");
	return Courier_Gossip();
}

// the five parts of the letter: pc.courier.p1 .. p5
void Courier_MakeLetter(ref rcpt, ref sender, string fromCity)
{
	ref pc = GetMainCharacter();
	string tp = Courier_NpcType(rcpt);
	string body;
	switch (rand(4))
	{
		case 0: body = "Дякую Вам за ту послугу минулого року. Бочки з ромом дійшли цілими, а ось мій компаньйон і досі мені винен. Якщо матимете нагоду, нагадайте йому про борг, тільки без свідків."; break;
		case 1: body = "Повідомляю, що борг, про який ми домовлялися, буде сплачено сповна до кінця сезону дощів. Прошу не квапити мене й не розпускати чуток про мої справи, бо моя репутація дорожча за золото."; break;
		case 2: body = "Мій небіж нарешті отримав місце писаря й просить передати Вам вітання. Рахунки за пиво й свічки я надішлю окремо, коли знайду надійну людину."; break;
		case 3: body = "Минулого тижня до нас заходила шхуна з Вашого боку. Моряки розповідали про Вас усяке, однак я не вірю чуткам: Ви завжди були людиною слова."; break;
		case 4: body = "Нагадую, що мій обов'язок перед Вами лишається в силі, а ось Ваш удвічі більший. Відповіді не потребую, але буду вдячний за добре слово при нагоді."; break;
	}
	pc.courier.p1 = "Високоповажному панові " + GetFullName(rcpt) + ", " + Courier_RoleName(tp) + " міста " + Courier_City(rcpt.city) + ".";
	pc.courier.p2 = body;
	pc.courier.p3 = Courier_MakeTip(fromCity);
	pc.courier.p4 = "З щирою повагою,";
	pc.courier.p5 = GetFullName(sender) + ", місто " + Courier_City(fromCity);
}

// ------------------------------------------------------------------------------------------------ the offer and the acceptance (tavern dialog)
string Courier_LinkGo(ref npchar)
{
	ref pc = GetMainCharacter();
	if (AQ_On("Courier") == 0) return "";
	if (Courier_Active() == 1)
	{
		if (pc.courier.rcpt == npchar.id) return "courier_deliver";
		return "";
	}
	if (Courier_NpcType(npchar) != "tavern") return "";
	return "courier_offer";
}

string Courier_LinkText(ref npchar)
{
	ref pc = GetMainCharacter();
	if (Courier_Active() == 1)
	{
		return "Я привіз" + GetSexPhrase("", "ла") + " вам лист від " + pc.courier.senderName + " з міста " + Courier_City(pc.courier.fromCity) + ".";
	}
	return "Чи нема листа, який треба доправити в інше місто?";
}

void Courier_OfferNode(ref npchar)
{
	ref pc = GetMainCharacter();
	ref rcpt;
	int idx;
	int days;
	int reward;
	string tp;
	string who;

	Courier_Answer(1, "Зрозуміло. Піду.", "exit");
	if (Courier_Active() == 1)
	{
		Courier_Say("Ти ж уже везеш один лист. Спершу віддай його, а тоді приходь.");
		return;
	}
	if (Courier_Test("force") != "1")
	{
		if (!CheckNPCQuestDate(npchar, "courier"))
		{
			Courier_Say("Я ж тобі сказав: на сьогодні листів більше нема.");
			return;
		}
		SetNPCQuestDate(npchar, "courier");
	}
	if (GetNationRelation2MainCharacter(sti(npchar.nation)) == RELATION_ENEMY || ChangeCharacterHunterScore(pc, NationShortName(sti(npchar.nation)) + "hunter", 0) >= 22)
	{
		Courier_Say("Листи я довіряю лише тим, кому довіряю. А ти для нашої корони ворог. Іди собі.");
		return;
	}
	if (isBadReputation(pc, 40))
	{
		Courier_Say("Листа тобі? Та в тебе руки по лікоть у крові. Хто ж довірить тобі папери!");
		return;
	}
	if (Courier_Test("force") != "1" && rand(99) >= Courier_Cfg("OfferChance", 75))
	{
		Courier_Say("Сьогодні нічого нема. Зазирни іншим разом.");
		return;
	}
	idx = Courier_PickRecipient(npchar.city);
	if (idx < 0)
	{
		Courier_Say("Було б що доправити, та нікому зараз туди їхати. Приходь пізніше.");
		return;
	}
	rcpt = GetCharacter(idx);
	tp = Courier_NpcType(rcpt);
	days = Courier_Cfg("DaysMin", 8) + rand(Courier_Cfg("DaysMax", 16) - Courier_Cfg("DaysMin", 8));
	if (Courier_Test("days") != "") days = sti(Courier_Test("days"));
	reward = Courier_Cfg("RewardMin", 300) + rand(Courier_Cfg("RewardMax", 900) - Courier_Cfg("RewardMin", 300));
	reward = reward + reward * 2 * sti(pc.rank) / 100;
	if (GetIslandByCityName(rcpt.city) != GetIslandByCityName(npchar.city)) reward = reward + reward / 4;
	reward = (reward / 10) * 10;

	DeleteAttribute(pc, "courierOffer");
	pc.courierOffer.rcpt = rcpt.id;
	pc.courierOffer.type = tp;
	pc.courierOffer.city = rcpt.city;
	pc.courierOffer.days = days;
	pc.courierOffer.reward = reward;
	pc.courierOffer.fromCity = npchar.city;
	pc.courierOffer.sender = npchar.id;

	who = Courier_RoleName(tp) + " " + GetFullName(rcpt);
	Courier_Say("Саме вчасно! Треба передати листа: " + who + " у місті " + Courier_City(rcpt.city) + ". Лист запечатаний, і краще, щоб печатка дійшла цілою: таке адресати не люблять. Дам " + reward + " піастрів, якщо довезеш за " + days + " днів. Згода?");
	Courier_Answer(1, "Згода, давайте лист.", "courier_accept");
	Courier_Answer(2, "Ні, це не для мене.", "exit");
}

void Courier_AcceptNode(ref npchar)
{
	ref pc = GetMainCharacter();
	Courier_Answer(1, "Усе ясно.", "exit");
	if (Courier_Active() == 1 || !CheckAttribute(pc, "courierOffer.rcpt"))
	{
		Courier_Say("Що саме? Ми ж ні про що не домовлялися.");
		return;
	}
	Courier_Start(npchar);
	Courier_Say("Ось лист. Тримай його при собі й не губи, інакше про тебе скажуть недобре. Дорога вільна, " + GetAddress_Form(npchar) + ".");
}

void Courier_Start(ref npchar)
{
	ref pc = GetMainCharacter();
	ref rcpt = CharacterFromID(pc.courierOffer.rcpt);
	string rid = pc.courierOffer.rcpt;
	string tp = pc.courierOffer.type;
	string fromCity = pc.courierOffer.fromCity;
	int days = sti(pc.courierOffer.days);
	int reward = sti(pc.courierOffer.reward);

	Courier_EnsureItem();
	DeleteAttribute(pc, "courier");
	pc.courier.active = 1;
	pc.courier.rcpt = rid;
	pc.courier.type = tp;
	pc.courier.rcptCity = rcpt.city;
	pc.courier.nation = rcpt.nation;
	pc.courier.fromCity = fromCity;
	pc.courier.senderName = GetFullName(npchar);
	pc.courier.days = days;
	pc.courier.reward = reward;
	pc.courier.opened = 0;
	SaveCurrentQuestDateParam("courier");
	Courier_MakeLetter(rcpt, npchar, fromCity);
	DeleteAttribute(pc, "courierOffer");
	Courier_ItemLook(0);
	GiveItem2Character(pc, "courier_letter");
	Mod_Log("courier: job taken, rcpt=" + rid + " type=" + tp + " city=" + rcpt.city + " days=" + days + " reward=" + reward + " letter=" + Courier_HasLetter());
}

// ------------------------------------------------------------------------------------------------ the letter item: text, button, seal
string Courier_ItemText(string nl)
{
	ref pc = GetMainCharacter();
	string s;
	int left;
	if (Courier_Active() == 0) return "Порожній конверт без адреси." + nl + nl + "Вага: 0.1";
	left = sti(pc.courier.days) - Courier_DaysPast();
	if (sti(pc.courier.opened) == 0)
	{
		s = "Запечатаний лист." + nl + nl + "Адресат: " + GetFullName(CharacterFromID(pc.courier.rcpt)) + ", " + Courier_RoleName(pc.courier.type) + " міста " + Courier_City(pc.courier.rcptCity) + "." + nl;
		s = s + "Від: " + pc.courier.senderName + " (" + Courier_City(pc.courier.fromCity) + ")." + nl;
		s = s + "Плата за доставку: " + pc.courier.reward + " піастрів." + nl;
		if (left >= 0) s = s + "Лишилося днів: " + left + "." + nl;
		else s = s + "Термін минув " + (0 - left) + " дн. тому: плата менша." + nl;
		s = s + nl + "Печатка ціла. Якщо її зламати, лист можна буде прочитати, але адресат помітить це." + nl + nl + "Вага: 0.1";
		return s;
	}
	s = "Лист (печатку зламано)" + nl + nl + pc.courier.p1 + nl + nl + pc.courier.p2 + nl + nl + pc.courier.p3 + nl + nl + pc.courier.p4 + nl + pc.courier.p5 + nl + nl;
	if (left >= 0) s = s + "Лишилося днів: " + left + ". Плата " + pc.courier.reward + " піастрів." + nl;
	else s = s + "Термін минув " + (0 - left) + " дн. тому: плата менша." + nl;
	s = s + "Адресат побачить зламану печатку." + nl + nl + "Вага: 0.1";
	return s;
}

void Courier_ItemButton()
{
	ref pc = GetMainCharacter();
	if (Courier_Active() == 1 && sti(pc.courier.opened) == 0)
	{
		SetSelectable("EQUIP_BUTTON", true);
		SendMessage(&GameInterface, "lsls", MSG_INTERFACE_MSG_TO_NODE, "EQUIP_BUTTON", 0, "Зламати печатку й прочитати");
	}
	else
	{
		SetSelectable("EQUIP_BUTTON", false);
		SendMessage(&GameInterface, "lsls", MSG_INTERFACE_MSG_TO_NODE, "EQUIP_BUTTON", 0, "Лист уже прочитано");
	}
}

// the Items page: the button / Enter on the item. Returns 1 if the item is the letter (nothing else to do with it there)
int Courier_ItemPress(string itmName)
{
	if (itmName != "courier_letter") return 0;
	if (Courier_Active() == 0) return 1;
	if (sti(GetMainCharacter().courier.opened) == 0) Courier_Open();
	return 1;
}

void Courier_Open()
{
	ref pc = GetMainCharacter();
	pc.courier.opened = 1;
	Courier_ItemLook(1);
	Log_SetStringToLog("Ви зламали печатку й прочитали лист.");
	Mod_Log("courier: seal broken, tip kind=" + pc.courier.tipKind + " true=" + pc.courier.tipTrue);
}

// ------------------------------------------------------------------------------------------------ the end of a job
void Courier_Finish(string how)
{
	ref pc = GetMainCharacter();
	if (Courier_HasLetter() == 1) TakeItemFromCharacter(pc, "courier_letter");
	DeleteAttribute(pc, "courier");
	Courier_ItemLook(0);
	Mod_Log("courier: job over: " + how);
}

void Courier_Fail(string why)
{
	int pen = 1;
	if (why == "lost") pen = 2;
	Log_SetStringToLog("Доручення з листом провалено.");
	ChangeCharacterReputation(GetMainCharacter(), 0 - pen);
	Courier_Finish("failed " + why);
}

int Courier_Pay(int late)
{
	ref pc = GetMainCharacter();
	int pct = 100 - Courier_Cfg("LatePct", 20) * late;
	int sum;
	if (pct < 0) pct = 0;
	sum = sti(pc.courier.reward) * pct / 100;
	if (sum > 0) AddMoneyToCharacter(pc, sum);
	ChangeCharacterReputation(pc, 1);
	return sum;
}

int Courier_JailRoll(ref npchar)
{
	ref pc = GetMainCharacter();
	string force = Courier_Test("outcome");
	int chance;
	if (force == "jail") return 1;
	if (force == "lucky") return 0;
	chance = Courier_Cfg("JailChance", 45) - Courier_Cfg("SneakRelief", 3) * GetCharacterSkillToOld(pc, SKILL_SNEAK);
	if (chance < Courier_Cfg("JailMin", 10)) chance = Courier_Cfg("JailMin", 10);
	if (rand(99) < chance) return 1;
	return 0;
}

// the prison commander of the addressee's town (else of his nation); -1 if none
int Courier_FindPrison(ref npchar)
{
	ref ch;
	int n;
	int byNation = -1;
	for (n = 1; n < MAX_CHARACTERS; n++)
	{
		makeref(ch, Characters[n]);
		if (!CheckAttribute(ch, "PrisonCommander")) continue;
		if (!CheckAttribute(ch, "city") || !CheckAttribute(ch, "nation")) continue;
		if (ch.city == npchar.city) return n;
		if (byNation < 0 && sti(ch.nation) == sti(npchar.nation)) byNation = n;
	}
	return byNation;
}

void Courier_DeliverNode(ref npchar)
{
	ref pc = GetMainCharacter();
	int late;
	int sum;
	int jail;
	int prison;
	int nat = sti(npchar.nation);
	string tp = Courier_NpcType(npchar);
	string hello = "Лист? Ну, давайте подивимось.";
	string late_txt = "";

	Courier_Answer(1, "Бувайте.", "exit");
	if (Courier_Active() == 0 || pc.courier.rcpt != npchar.id)
	{
		Courier_Say("Який лист? Ви, мабуть, помилилися адресою.");
		return;
	}
	if (Courier_HasLetter() == 0)
	{
		Courier_Say("Де ж лист? Ви його загубили? Тоді мені нема про що з Вами говорити.");
		Courier_Fail("lost");
		return;
	}
	late = Courier_DaysPast() - sti(pc.courier.days);
	if (late < 0) late = 0;
	if (late > Courier_Cfg("Grace", 4))
	{
		Courier_Say("Цей лист чекали давно. Тепер він уже нікому не потрібен, і платити за нього я не стану.");
		Courier_Fail("expired");
		return;
	}
	if (late > 0) late_txt = " Ви запізнилися на " + late + " дн., тож і плата менша.";

	if (sti(pc.courier.opened) == 0)
	{
		sum = Courier_Pay(late);
		if (tp == "gov") Courier_Say("Печатка ціла, усе гаразд. Дякую, що доставили лист вчасно й не пхали носа в чужі справи." + late_txt + " Ось Ваші " + sum + " піастрів.");
		else Courier_Say("Печатка ціла, усе, як слід. Дякую." + late_txt + " Ось Ваші " + sum + " піастрів.");
		Mod_Log("courier: delivered sealed, paid " + sum + " late=" + late);
		Courier_Finish("delivered sealed");
		return;
	}

	jail = Courier_JailRoll(npchar);
	if (jail == 0)
	{
		sum = Courier_Pay(late);
		Courier_Say("Хм, печатку наче нарізано, але, можливо, це дорога. Не буду з'ясовувати." + late_txt + " Ось Ваші " + sum + " піастрів. Але надалі будьте охайнішим.");
		Mod_Log("courier: delivered opened, lucky, paid " + sum + " late=" + late);
		Courier_Finish("delivered opened lucky");
		return;
	}

	// the addressee sees the broken seal: the bounty of his nation rises, the hero goes to jail (the original hunters' flow, QUESTS/quests_reaction.c Hunters_GoToPrison)
	ChangeCharacterHunterScore(pc, NationShortName(nat) + "hunter", Courier_Cfg("BountyRise", 15));
	ChangeCharacterReputation(pc, -1);
	prison = Courier_FindPrison(npchar);
	if (prison > 0)
	{
		pc.GenQuest.ToPrisonCmdIdx = prison;
		AddDialogExitQuest("Hunters_GoToPrison");
		Courier_Say("Печатка зламана! Ви читали чужий лист? Це державна справа, пане! Варто! Відведіть цього шпигуна до в'язниці, нехай посидить і подумає.");
	}
	else
	{
		AddMoneyToCharacter(pc, 0 - MakeInt(sti(pc.Money) / 10));
		Courier_Say("Печатка зламана! Ви читали чужий лист? Це державна справа, пане! Геть звідси, поки я не покликав варту, і платні Вам не бачити.");
	}
	Mod_Log("courier: delivered opened, CAUGHT: bounty +" + Courier_Cfg("BountyRise", 15) + " nation=" + nat + " prison=" + prison);
	Courier_Finish("delivered opened jail");
}

// ------------------------------------------------------------------------------------------------ time: a letter that lapses, a lost letter, a stale tip
void Courier_NextDay()
{
	ref pc = GetMainCharacter();
	int past;
	if (CheckAttribute(pc, "courierTip.nation"))
	{
		if (GetQuestPastDayParam("courierTip") > Courier_Cfg("TipDays", 25))
		{
			DeleteAttribute(pc, "courierTip");
			Mod_Log("courier: merchant tip expired");
		}
	}
	if (Courier_Active() == 0) return;
	if (CheckAttribute(pc, "GenQuest.PrisonDay")) return;
	if (Courier_HasLetter() == 0)
	{
		Courier_Fail("lost");
		return;
	}
	past = Courier_DaysPast();
	if (past > sti(pc.courier.days) + Courier_Cfg("Grace", 4))
	{
		Courier_Fail("expired");
	}
}

// ------------------------------------------------------------------------------------------------ the real merchant of a true tip (called from Fantom_SetGoods, SEA_AI/AIFantom.c, patches/items.patch)
void Courier_OnFantomGoods(ref rFantom, string sFantomType)
{
	ref pc = GetMainCharacter();
	int i;
	int g;
	if (!CheckAttribute(pc, "courierTip.nation")) return;
	if (findsubstr(sFantomType, "trade", 0) < 0) return;
	if (sti(rFantom.nation) != sti(pc.courierTip.nation)) return;
	if (GetQuestPastDayParam("courierTip") > Courier_Cfg("TipDays", 25)) return;
	g = sti(pc.courierTip.good);
	for (i = GOOD_WHEAT; i < GOODS_QUANTITY; i++) DeleteAttribute(rFantom, "Ship.Cargo.Goods." + Goods[i].Name);
	RecalculateCargoLoad(rFantom);
	Fantom_SetCharacterGoods(rFantom, g, 100000);
	rFantom.Ship.Name = pc.courierTip.ship;
	Mod_Log("courier: the merchant of the tip is at sea: " + pc.courierTip.ship + " nation=" + rFantom.nation + " cargo=" + pc.courierTip.goodName + " x" + GetCargoGoods(rFantom, g));
	DeleteAttribute(pc, "courierTip");
}

// test helper: makes a fantom merchant of the nation like Ship_Add2Sea does and runs the cargo hook through Fantom_SetGoods
void Courier_TestFantom(int nat)
{
	ref pc = GetMainCharacter();
	ref f = Fantom_GetNextFantom();
	if (nat < 0 && CheckAttribute(pc, "courierTip.nation")) nat = sti(pc.courierTip.nation);   // -1: the nation of the tip (it is picked at random)
	f.nation = nat;
	f.Ship.Type = pc.Ship.Type;
	SetBaseShipData(f);
	Ship_SetFantomData(f);
	Fantom_SetBalls(f, "trade");
	Fantom_SetGoods(f, "trade");
	Mod_Log("courier: test fantom nation=" + f.nation + " ship name=" + f.Ship.Name);
}

// test helpers: save and load a private slot (never the quick save)
void Courier_TestSave()
{
	SaveEngineState("SAVE\courier_tmp");
	Mod_Log("courier: test saved");
}

void Courier_TestLoad()
{
	SetEventHandler("evntLoad", "LoadGame", 1);
	PostEvent("evntLoad", 0, "s", "SAVE\courier_tmp");
	Event("evntPreLoad");
}

// test helper: the letter is lost (stolen, thrown away)
void Courier_TestLose()
{
	TakeItemFromCharacter(GetMainCharacter(), "courier_letter");
}
