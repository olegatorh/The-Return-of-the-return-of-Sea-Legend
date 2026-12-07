// Mod "additional_quests", quest NightRun: the dialog of the governor's agent waiting in the bay at night. ASCII only: the texts are in mod.ini (NightRun.t_*).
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
		case "First time":
			Dialog.defAni = "dialog_stay1";
			Dialog.defCam = "1";
			Dialog.defLinkAni = "dialog_1";
			Dialog.defLinkCam = "1";
			Dialog.ani = "dialog_stay2";
			Dialog.cam = "1";
			Dialog.text = NightRun_Text("agent_hello");
			Link.l1 = NightRun_Text("agent_yes");
			Link.l1.go = "nightrun_deliver";
			Link.l2 = NightRun_Text("agent_wait");
			Link.l2.go = "exit";
			NextDiag.TempNode = "First time";
		break;

		case "nightrun_deliver":
			Dialog.text = NightRun_Text("agent_paid");
			Link.l1 = NightRun_Text("agent_bye");
			Link.l1.go = "nightrun_exit";
		break;

		case "nightrun_exit":
			NextDiag.CurrentNode = "First time";
			DialogExit();
			PChar.GenQuest.CallFunctionParam = "NightRun_Deliver";
			AddDialogExitQuest("CallFunctionParam");
		break;

		case "exit":
			NextDiag.CurrentNode = NextDiag.TempNode;
			DialogExit();
		break;
	}
}
