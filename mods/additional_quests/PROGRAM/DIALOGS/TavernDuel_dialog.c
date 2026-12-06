// Mod "tavern_duel": the dialog of the duel opponent (a fantom of the street): asks for mercy when beaten, gloats when he wins.
void ProcessDialogEvent()
{
	ref NPChar;
	aref Link, NextDiag;

	DeleteAttribute(&Dialog, "Links");

	makeref(NPChar, CharacterRef);
	makearef(Link, Dialog.Links);
	makearef(NextDiag, NPChar.Dialog);

	ref PChar;
	PChar = GetMainCharacter();

	switch (Dialog.CurrentNode)
	{
		// the opponent has been hurt to the yield threshold
		case "First time":
			Dialog.defAni = "dialog_stay1";
			Dialog.defCam = "1";
			Dialog.defLinkAni = "dialog_1";
			Dialog.defLinkCam = "1";
			Dialog.ani = "dialog_stay2";
			Dialog.cam = "1";
			Dialog.text = "Годі! Годі, ти переміг, я здаюся! Ти сильніший за мене. Не добивай мене, благаю!";
			Link.l1 = "Живи. Але затям цей день і тримай язик за зубами.";
			Link.l1.go = "tavduel_spare";
			Link.l2 = "Ти сам вийшов на дуель. Ніякої пощади.";
			Link.l2.go = "tavduel_kill";
			NextDiag.TempNode = "After";
		break;

		case "tavduel_spare":
			Dialog.text = "Дякую... Я твій боржник. Тепер усі в таверні знатимуть, що ти не тільки вмієш битися, а й милосердний.";
			Link.l1 = "Іди, поки я не передумав.";
			Link.l1.go = "tavduel_spare_exit";
		break;

		case "tavduel_spare_exit":
			NextDiag.CurrentNode = "After";
			DialogExit();
			PChar.GenQuest.CallFunctionParam = "TavDuel_Spare";
			AddDialogExitQuest("CallFunctionParam");
		break;

		case "tavduel_kill":
			Dialog.text = "Ні! Не треба! Я ж здався, ти не можеш... Ні-і!";
			Link.l1 = "Можу.";
			Link.l1.go = "tavduel_kill_exit";
		break;

		case "tavduel_kill_exit":
			NextDiag.CurrentNode = "After";
			DialogExit();
			PChar.GenQuest.CallFunctionParam = "TavDuel_Kill";
			AddDialogExitQuest("CallFunctionParam");
		break;

		// the player is down: the opponent has won
		case "Victor":
			Dialog.defAni = "dialog_stay1";
			Dialog.defCam = "1";
			Dialog.defLinkAni = "dialog_1";
			Dialog.defLinkCam = "1";
			Dialog.ani = "dialog_stay2";
			Dialog.cam = "1";
			Dialog.text = "Ось і все, капітане: ти на землі, а ставка — моя. Славна була справа. Хлопці, віднесіть його в таверну, нехай проспиться.";
			Link.l1 = "Ти... виграв. Цього разу.";
			Link.l1.go = "tavduel_lost_exit";
			NextDiag.TempNode = "After";
		break;

		case "tavduel_lost_exit":
			NextDiag.CurrentNode = "After";
			DialogExit();
			PChar.GenQuest.CallFunctionParam = "TavDuel_LostExit";
			AddDialogExitQuest("CallFunctionParam");
		break;

		// afterwards (the opponent who was spared)
		case "After":
			Dialog.text = "Ми з тобою вже рівні. Не лізь до мене, і я не лізтиму до тебе.";
			Link.l1 = "Бувай.";
			Link.l1.go = "exit";
			NextDiag.TempNode = "After";
		break;

		case "exit":
			NextDiag.CurrentNode = NextDiag.TempNode;
			DialogExit();
		break;
	}
}
