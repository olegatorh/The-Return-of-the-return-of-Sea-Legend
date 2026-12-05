// BOAL диалог пленников - в трюме
void ProcessDialogEvent()
{
	ref NPChar;
	aref Link, NextDiag;

	DeleteAttribute(&Dialog,"Links");

	makeref(NPChar,CharacterRef);
	makearef(Link, Dialog.Links);
	makearef(NextDiag, NPChar.Dialog);

	ref PChar;
	PChar = GetMainCharacter();

	ref offref;
    int i, cn;
    int qty;
    string attrLoc;
    
	switch(Dialog.CurrentNode)
	{
		// -----------------------------------Диалог первый - первая встреча
		case "First time":
			Dialog.defAni = "Gov_Dialog_1";
			Dialog.defCam = "1";
			Dialog.defSnd = "dialogs\0\017";
			Dialog.defLinkAni = "dialog_1";
			Dialog.defLinkCam = "1";
			Dialog.defLinkSnd = "dialogs\woman\024";
			Dialog.ani = "Gov_Dialog_2";
			Dialog.cam = "1";
			
			dialog.snd = "Voice\GRCO\GRCO001";
			if (sti(NPChar.nation) == PIRATE)
			{
                dialog.text = RandSwear() + "Я Ваш пленник, " + GetAddress_Form(NPChar) + ". Но должен сказать, что " + NationNameNominative(sti(NPChar.nation)) + " никогда не выкупает своих -  каждый сам за себя :(";
                link.l2 = "Нда.. на тебе не заработать, только если сдать тебя как преступника в каком-нибудь порту за выкуп? А может взять тебя к себе офицером?";
			    link.l2.go = "free_to_officer";
			}
			else
			{
			    dialog.text = RandSwear() + "Я Ваш пленник, " + GetAddress_Form(NPChar) + ". " + NationNameNominative(sti(NPChar.nation)) + " заплатит хорошую сумму за мою свободу.";
			}
			if (PChar.curIslandId != "")
			{
                link.l1 = "Мы сейчас у берегов острова " + XI_ConvertString(PChar.curIslandId) + ". Я мог"+ GetSexPhrase("","ла") +" бы тебя тут высадить.";
			    link.l1.go = "free_withoutFee";
			}
			else
			{
                link.l1 = "Я вот подумал"+ GetSexPhrase("","а") +" и решил"+ GetSexPhrase("","а") +" проявить милосердие. Я отпускаю тебя на все четыре стороны, " + GetFullName(NPChar) + ". Можешь убираться с моего корабля.";
			    link.l1.go = "free_in_sea";
			}
			link.l3 = "Мне не нужены пленники - мне нужны хорошие рабы!";
			link.l3.go = "Slave_1";
			link.l4 = "Молчать, пока тебя не спросили!!";
			link.l4.go = "PunishmentAction";
			link.l99 = "Я в курсе!";
			link.l99.go = "exit";
			NextDiag.TempNode = "first time";
		break;
		
		case "PunishmentAction":
            DialogExit();
            NextDiag.CurrentNode = "first time";
            pchar.GenQuest.PunishmentActionManType = "LAi_SetStayType";
            Pchar.quest.FreeRandomOfficerIdx = NPChar.index;

            AddDialogExitQuest("PunishmentAction");
            AddCharacterExpToSkill(Pchar, "Leadership", -150);
        break;
		
        case "Slave_1":
			dialog.text = "Но, " + GetAddress_Form(NPChar) + ", я же сдался на Вашу милость в бою и достоин лучшей участи.";
            link.l1 = "Что!? Это мое дело решать твою участь. Быть тебе рабом!";
			link.l1.go = "Slave_2";
			link.l99 = "Э.. ну ладно, сиди пока в трюме.";
			link.l99.go = "exit";
		break;
		
		case "Slave_2":
            OfficersReaction("bad");
            if (rand(5) == 1)
            {
    			dialog.text = "Нет!! нет!! Я лучше покончу собой прямо здесь, чем стану рабом!";
                link.l1 = "Отставить! Я приказываю! Эй.. кто-нибудь уберите тут эту кучу дерьма.";
    			link.l1.go = "free_in_sea_4";
			}
            else
            {
                if (rand(1) == 1)
                {
                    if (GetPrisonerQty() > 1 && rand(1) == 1)
                    {
                        dialog.text = "А ну-ка, парни, покажем этому 'хозяину' чей это корабль на самом деле!!";
                        link.l1 = "Что!? Бунт!? Отставить!";
            			link.l1.go = "free_in_sea_battle_all";
            			break;
                    }
                    dialog.text = "Я предпочту умереть в бою!";
                    link.l1 = "Я с удовольствием предоставлю тебе такую возможность!";
        			link.l1.go = "free_in_sea_battle_1";
    			}
    			else
    			{
                    dialog.text = "Хорошо. Это ужасно, но мне ничего не остается - я Ваш раб!";
                    link.l1 = "Вот и славно. Добро пожаловать на борт в качестве живого груза.";
        			link.l1.go = "Slave_3";
    			}
			}
		break;
		
		case "Slave_3":
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	HowPrisonerNow--;
        	LAi_SetActorType(NPChar);
        	LAi_ActorRunToLocation(NPChar, "rld", "loc0", "none", "", "", "", 4.0);
        	ChangeCharacterReputation(pchar, -6);
        	DialogExit();
        	AddCharacterGoodsSimple(pchar, GOOD_SLAVES, 1);
        break;
        
        case "free_in_sea":
			dialog.text = "Но, " + GetAddress_Form(NPChar) + ", мы же в открытом море!!! Куда я пойду?";
            link.l1 = "А мне-то что! Я сказал"+ GetSexPhrase("","а") +". Ты свободен. Убирайся прочь!";
			link.l1.go = "free_in_sea_2";
			link.l99 = "Э.. ну ладно, сиди пока в трюме.";
			link.l99.go = "exit";
		break;
		
		case "free_in_sea_2":
			dialog.text = "Это же равносильно моей казни. Вы просто хотите бросить меня на корм акулам?";
            link.l1 = "Мне плевать доплывешь ты до берега или нет! Вон с моего корабля!";
			link.l1.go = "free_in_sea_3";
			link.l99 = "Пожалуй, ты прав. Оставайся пока.";
			link.l99.go = "exit";
		break;

		case "free_in_sea_3":
            OfficersReaction("bad");
            if (rand(5) == 1)
            {
    			dialog.text = "Нет!! нет!! Я лучше покончу собой прямо здесь, чем буду кормить акул!";
                link.l1 = "Отставить! Я приказываю! Эй.. кто-нибудь уберите тут эту кучу дерьма.";
    			link.l1.go = "free_in_sea_4";
			}
            else
            {
                if (rand(1) == 1)
                {
                    if (GetPrisonerQty() > 1 && rand(1) == 1)
                    {
                        dialog.text = "А ну-ка, парни, покажем этому 'хозяину' чей это корабль на самом деле!!";
                        link.l1 = "Что!? Бунт!? Отставить!";
            			link.l1.go = "free_in_sea_battle_all";
            			break;
                    }
                    dialog.text = "Я предпочту умереть в бою!";
                    link.l1 = "Я с удовольствием предоставлю тебе такую возможность!";
        			link.l1.go = "free_in_sea_battle_1";
    			}
    			else
    			{
                    dialog.text = "Хорошо. Я ухожу. Если мы еще когда-нибудь встретимся я отомщу!";
                    link.l1 = "Ну-ну. Наверное ты прекрасный пловец?";
        			link.l1.go = "free_in_sea_5";
    			}
			}
		break;
		
		case "free_in_sea_battle_1":
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	HowPrisonerNow--;
        	
        	LAi_LocationFightDisable(&Locations[FindLocation("My_Deck")], false);
            LAi_SetFightMode(Pchar, true);
            LAi_SetWarriorType(NPChar);
            LAi_group_MoveCharacter(NPChar, LAI_GROUP_TmpEnemy);
            LAi_group_SetHearRadius(LAI_GROUP_TmpEnemy, 100.0);
            LAi_group_FightGroupsEx(LAI_GROUP_TmpEnemy, LAI_GROUP_PLAYER, true, Pchar, -1, false, false);
            LAi_group_SetRelation(LAI_GROUP_TmpEnemy, LAI_GROUP_PLAYER, LAI_GROUP_ENEMY);
            LAi_group_SetCheck(LAI_GROUP_TmpEnemy, "My_Deck_Battle_End");
            
        	DialogExit();
        break;
        
        case "free_in_sea_battle_all":
            for(i=0; i < GetPassengersQuantity(pchar); i++)
            {
                cn = GetPassenger(pchar,i);
                if(cn != -1)
                {
                    offref = GetCharacter(cn);
                    if(CheckAttribute(offref,"prisoned"))
                    {
        	            if(sti(offref.prisoned)==true && GetRemovable(offref)) // ставим только фантомов
        	            {
                            DeleteAttribute(offref,"prisoned"); // освободили пленника
                        	RemovePassenger(PChar, offref);
                        	HowPrisonerNow--;
                        	
                            LAi_SetWarriorType(offref);
                            LAi_group_MoveCharacter(offref, LAI_GROUP_TmpEnemy);
                        }
                    }
                }
            }
            LAi_LocationFightDisable(&Locations[FindLocation("My_Deck")], false);
            LAi_SetFightMode(Pchar, true);
                            
            LAi_group_SetHearRadius(LAI_GROUP_TmpEnemy, 500.0);
	        LAi_group_FightGroups(LAI_GROUP_TmpEnemy, LAI_GROUP_PLAYER, true);
	        LAi_group_SetRelation(LAI_GROUP_TmpEnemy, LAI_GROUP_PLAYER, LAI_GROUP_ENEMY);
            LAi_group_SetCheck(LAI_GROUP_TmpEnemy, "My_Deck_Battle_End");

        	DialogExit();
        break;
        
		case "free_in_sea_4":
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	HowPrisonerNow--;
            ChangeCharacterReputation(pchar, -2);
            NPChar.location = "";
	        LAi_KillCharacter(NPChar);
        	DialogExit();
        break;
        
        case "free_in_sea_5":
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	HowPrisonerNow--;
        	LAi_SetActorType(NPChar);
        	LAi_ActorRunToLocation(NPChar, "rld", "loc0", "none", "", "", "", 4.0);
        	ChangeCharacterReputation(pchar, -2);
        	DialogExit();
        break;
        
		case "free_withoutFee":
			dialog.text = "О, " + GetAddress_Form(NPChar) + ", Вы столь добры, что отпускаете меня без выкупа?";
            link.l1 = "Да, отпускаю. Ты свободен, " + GetFullName(NPChar);
			link.l1.go = "free_withoutFee_2";
			link.l99 = "Хм.. да ты прав! Я не столь добр"+ GetSexPhrase("","а") +", что бы выкидывать живые деньги. Посиди-ка в трюме еще.";
			link.l99.go = "exit";
		break;
		
		case "free_withoutFee_2":
			dialog.text = "Спасибо, "+GetFullName(PChar) + "!!!";
            link.l1 = "Ладно, проваливай пока я не передумал"+ GetSexPhrase("","а") +".";
			link.l1.go = "free_withoutFee_3";
			OfficersReaction("good");
		break;
		
		case "free_withoutFee_3":
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	HowPrisonerNow--;
        	LAi_SetActorType(NPChar);
        	LAi_ActorRunToLocation(NPChar, "rld", "loc0", "none", "", "", "", 4.0);
        	ChangeCharacterReputation(pchar, 2);
        	DialogExit();
        break;
        
        case "free_to_officer":
            // Mod sea_survivors: a captain who turned the offer down does not reconsider for a month (the original rolled again at every question)
            if (CheckAttribute(NPChar, "officerRefused.y") && GetPastTime("day", sti(NPChar.officerRefused.y), sti(NPChar.officerRefused.m), sti(NPChar.officerRefused.d), 0, GetDataYear(), GetDataMonth(), GetDataDay(), 0) < 30)
            {
                dialog.text = "Я вже відповів, " + GetAddress_Form(NPChar) + ". Не набридайте мені: якщо й передумаю, то не раніше, ніж через місяць.";
                link.l1 = "Гаразд, подумай.";
                link.l1.go = "exit";
            }
            else
            {
                if (FindFreeRandomOfficer() < 0)
                {
                    dialog.text = "Служити у вас? А місця для мене, схоже, немає, " + GetAddress_Form(NPChar) + ".";
                    link.l1 = "Добре, посидь поки в трюмі.";
                    link.l1.go = "exit";
                }
                else
                {
                    if (rand(12) > GetSummonSkillFromNameToOld(PChar, SKILL_LEADERSHIP))
                    {
                        NPChar.officerRefused.y = GetDataYear();
                        NPChar.officerRefused.m = GetDataMonth();
                        NPChar.officerRefused.d = GetDataDay();
                        dialog.text = "Служити у вас? Ні, " + GetAddress_Form(NPChar) + ", краще годувати акул! Спитайте мене через місяць, якщо ще буду живий.";
                        link.l1 = "Но-но! Договоришся, можу ж так і зробити!";
                        link.l1.go = "exit";
                    }
                    else
                    {
                        dialog.text = "Офіцером, " + GetAddress_Form(NPChar) + "? Мабуть, я згоден, бо іншого виходу в мене просто немає!";
                        link.l1 = "Домовились! Негайно приступай до своїх обов'язків.";
                        link.l1.go = "free_to_officer_Hire";
                        link.l2 = "А навіщо ти мені здався? У мене й так повний комплект.";
                        link.l2.go = "exit";
                    }
                }
            }
        break;

        case "free_to_officer_Hire":
            NPChar.Dialog.Filename = "Enc_Officer_dialog.c";
            DeleteAttribute(NPChar,"prisoned"); // освободили пленника
        	RemovePassenger(PChar, NPChar);
        	Npchar.quest.officertype = OFFIC_TYPE_FIRSTMATE;
			Pchar.quest.HiringOfficerIDX = GetCharacterIndex(Npchar.id);
			// тут трем накопивщиеся сабли и корабли 290704 BOAL -->
			DeleteAttribute(Npchar, "Ship");
            DeleteAttribute(Npchar, "Fellows"); // его офицеры
            
			AddDialogExitQuest("LandEnc_OfficerHired");
			DialogExit();
        break;
        	
		case "Exit":
			DialogExit();
			NextDiag.CurrentNode = NextDiag.TempNode;
		break;
	}
}
