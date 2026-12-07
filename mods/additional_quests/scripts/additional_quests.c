// Mod "Additional quests" (additional_quests): seven job types in one mod (tavern hunt, live ransom, rescue operation, courier, yard orders, tavern duel, multi convoy).
// ASCII only (script files are read as cp1251). The rules of every quest live in its own file (tavern_hunt.c, live_ransom.c, rescue_op.c, courier.c, yard_orders.c, tavern_duel.c, multi_convoy.c).
//
// One switch per quest in mod.ini [config] (like Wind / Fog of the mod sea_weather): TavernHunt, LiveRansom, RescueOp, Courier, YardOrders, TavernDuel, MultiConvoy; 0 = the quest is not offered.
// How the switch works: the patches (patches/*.patch) stay applied, but the answers they add to the original dialogs are put under "if (AQ_On(...) == 1)" (or the function that makes the answer
// returns nothing / "exit" for a switched-off quest), so a switched-off quest leaves the original dialog as it was. The engine modules (RescueOp, ConvoyEscort) read the same switch.
// Every other setting of a quest has the prefix of the quest: Mod_Config("additional_quests", "TavernHunt.Days", ...).

// 1 if the quest is switched on in mod.ini (an absent key = on); quest = TavernHunt | LiveRansom | RescueOp | Courier | YardOrders | TavernDuel | MultiConvoy
int AQ_On(string quest)
{
	string v = Mod_Config("additional_quests", quest, "1");
	if (v == "0" || v == "off" || v == "false" || v == "no") return 0;
	return 1;
}

// the init function of the mod (mod.ini init =): the init functions of the quests that are on (they only log)
void AQ_Init()
{
	Mod_Log("additional_quests: TavernHunt " + AQ_On("TavernHunt") + ", LiveRansom " + AQ_On("LiveRansom") + ", RescueOp " + AQ_On("RescueOp") + ", Courier " + AQ_On("Courier") +
	        ", YardOrders " + AQ_On("YardOrders") + ", TavernDuel " + AQ_On("TavernDuel") + ", MultiConvoy " + AQ_On("MultiConvoy") + ", NightRun " + AQ_On("NightRun"));
	if (AQ_On("LiveRansom") == 1) LiveRansom_Init();
	if (AQ_On("Courier") == 1) Courier_Init();
	if (AQ_On("YardOrders") == 1) ModYardOrders_Init();
	if (AQ_On("TavernDuel") == 1) TavDuel_Init();
	if (AQ_On("MultiConvoy") == 1) ModMultiConvoy_Init();
}
