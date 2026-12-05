// Mod "Survivors" (sea_survivors): what a swimmer decides when the ship takes him aboard. Called by the engine module game/SeaModSurvivors.cs.
// (ASCII only: the player-visible texts are made by the engine module.)

// 1 if the captain of a sunk ship may be taken as a prisoner: a roaming (fantom) captain, a free place among the prisoners and the passengers.
// Story characters are left alone (their quests expect them to be dead or alive in their own way), unless allowStory = 1 (tests).
int SeaSurvivors_CaptainOk(int capIdx, int allowStory)
{
	ref rMe = GetMainCharacter();
	if (allowStory == 0)
	{
		if (capIdx < FANTOM_CHARACTERS) return 0;
		if (capIdx >= FANTOM_PRISON_CHARACTERS) return 0;
	}
	if (GetPrisonerQty() >= 7) return 0;
	if (GetPassengersQuantity(rMe) >= PASSENGERS_MAX - 1) return 0;
	return 1;
}

// kind 0 = a sailor, 1 = the captain of the sunk ship (capIdx = his character index)
// joinPct = chance (0..100) that a sailor chooses to serve; the rest prefer slavery (and are put in the hold as a slave)
// servicePct = chance (0..100) that a rescued captain offers to serve you (he is then treated like a pirate in the prisoner dialog: no ransom, "take him as an officer")
// returns 0 = no room, he stays in the water; 1 = joined the crew; 2 = became a slave; 3 = captain, hostage; 4 = captain, ready to serve
int SeaSurvivors_Rescue(int kind, int capIdx, int joinPct, int servicePct, int allowStory)
{
	ref rMe = GetMainCharacter();
	ref rCap;
	ref rPr;
	int crewRoom = 0;
	int slaveRoom = 0;
	int wantCrew = 0;
	int pIdx;

	if (kind == 0)
	{
		if (GetCrewQuantity(rMe) < GetMaxCrewQuantity(rMe)) crewRoom = 1;
		if (GetCargoFreeSpace(rMe) >= GetGoodWeightByType(GOOD_SLAVES, 1)) slaveRoom = 1;
		if (rand(99) < joinPct) wantCrew = 1;
		if (wantCrew == 0 && slaveRoom == 1)
		{
			AddCharacterGoodsSimple(rMe, GOOD_SLAVES, 1);
			Mod_Log("survivor: a sailor chose slavery");
			return 2;
		}
		if (crewRoom == 1)
		{
			AddCharacterCrew(rMe, 1);
			Mod_Log("survivor: a sailor joined the crew");
			return 1;
		}
		if (slaveRoom == 1)
		{
			AddCharacterGoodsSimple(rMe, GOOD_SLAVES, 1);
			Mod_Log("survivor: a sailor became a slave (no room in the crew)");
			return 2;
		}
		return 0;
	}

	if (SeaSurvivors_CaptainOk(capIdx, allowStory) == 0) return 0;
	rCap = GetCharacter(capIdx);
	SetCharToPrisoner(rCap);
	pIdx = GetPassenger(rMe, GetPassengersQuantity(rMe) - 1);
	rPr = GetCharacter(pIdx);
	LAi_SetCurHPMax(rPr);
	if (rand(99) < servicePct)
	{
		rPr.nation = PIRATE;
		Mod_Log("survivor: captain " + rPr.id + " offers to serve (nation set to pirate), prisoners now " + GetPrisonerQty());
		return 4;
	}
	Mod_Log("survivor: captain " + rPr.id + " is a hostage, prisoners now " + GetPrisonerQty() + ", passengers " + GetPassengersQuantity(rMe));
	return 3;
}
