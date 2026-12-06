# Quest lines: where each one ends, what is broken, how it is tested

Static facts come from three audits (all stdlib Python, comments stripped, run from `port/`):

| Tool | Answers |
|---|---|
| `python tools/audit_quest_headers.py` | every quest-book header: closed or not, number of records, is the NPC that opens it ever created |
| `python tools/audit_quest_states.py [regex]` | state machine of one attribute (default `questTemp.State`): values set but never read / read but never set |
| `python tools/audit_quest_flags.py [regex]` | the same per flag (`quest.Story_*`); weak heuristic (many flags are read through `CheckAttribute`/`sti`), use only as a pointer |
| `python tools/audit_dead_quest_hooks.py` | triggers whose handler does not exist (see `docs/DEAD_QUEST_HOOKS.md`) |

"Broken" below means: the original scripts cannot get there (content that was cut from the original game), or the port fails there. Anything that is the
original's own gap is listed as **original gap**; port faults are listed as **port defect** (none known at the time of writing).

## 1. What the game really contains

| Line | Starts | Ends | State | Tests |
|---|---|---|---|---|
| **English line** (governor of Port Royal, 13 steps) | `questTemp.State == ""`, Eng_guber `work_1`, step 1 Albermal | `questTemp.State = "EndOfQuestLine"` (Step_12_6: knighthood, 2 000 000, `bWorldAlivePause=false`); `QuestLineBreake` (step 6, Willams kills Albermal) = dead end by design | **complete, consistent** (0 states without a setter; 4 transient states without a reader, see 2) | one scenario per step, see 2 |
| French / Dutch / Spanish nation lines | `work_1` of Fra_guber / Hol_guber / Spa_guber | never: the dialog answers "no tasks for a corsair" | **original gap** (stub) | - |
| **Blaze main story** (Silehard, Danielle, Rheims, incas collection, Isenbrandt letter) | NPCs `Robert Christopher Silehard`, `danielle`, `Clair Larrouse`, `zaid murro`, ... | never: their characters are not created anywhere (`tools/audit_quest_headers.py`: NO CHARACTER CREATED for 13 headers); 45 `quest.main_line` values are read but never set | **original gap** (unfinished storyline) | - |
| Pirate line (Jurcksen -> Ford -> captive; Grin, Le Rosh, Berangere...) | `Begin_Quests_Pirate`, Isenbrandt Jurcksen | Ford captive, then the Grin / Le Rosh / Necronomicon / cursed coins steps are separate dialogs | first part works; later steps are loose flags | `q_pirate`, `q_fordshore`, `q_necro` |
| Black Pearl (map encounter) | `BlackPearlOnMap` | `BlackPearl_Dead` video | works | `q_pearl` (flaky) |
| Head hunters / prison | `Land_HuntersBegin` | cell | works (+ `prison_plus` mod) | `q_hunters`, `tools/test_prison_plus.ps1` |
| Side quests with a character that exists | see 3 | see 3 | see 3 | none yet |

## 2. English line, step by step

`questTemp.CurQuestNumber` selects the step when `State == "empty"`; each step ends by setting the next number and `Waiting_time`.

| Step | Driver | End state / next | Scenario (`run_tests.ps1 -Quests`) |
|---|---|---|---|
| 1 Albermal to Oxbay | Eng_guber `Step_1_*`, event `goto_Oxbay_Albermal`, Spanish attack ship | `Albermal_good_time` / `Albermal_late` -> `empty`, 50 000 / 20 000 | `q_albermal`, `q_engsea` |
| 2 pirates (Mansfield) | `go_talks_with_pirates` -> `after_talks_with_pirates` | `empty`, 115 000 | `q_eng2` |
| 3 Cumana (Morgan) | `AttackCumana_GoOn` | `empty`, number 4 (3 late variant: `Step_3_8`, 50 000) | `q_eng3`, `q_eng3late` |
| 4 Curacao intelligence | `Intelligence_Curasao_*` (tavern, usurer, boarding / sink) | `empty`, number 5 | `q_eng4` |
| 5 Fort Orange | `AttackFortOrange_GoToFort` -> `WeWin` | number 6 | `q_eng5` |
| 6 Morris Williams | `MorrisWillams_*` (23 records, several branches; `QuestLineBreake` when Willams' ship kills Albermal) | number 7 | `q_eng6` (up to `ModifordPolitic`; the usurer / father / pinnace branches are not driven) |
| 7 seven treasures | `SevenTreasures_GoOn` | number 8, 170 000 | `q_eng7` |
| 8 Mansfield / galleon | `ToMansfield_*` | number 9 | `q_eng8`, `q_eng8sea` |
| 9 Santiago | `AttackSantiago_*` | number 10 | `q_eng9`, `q_eng9sea` |
| 10 Spanish attack on Port Royal | `SpanishAttack_*` | number 11 | `q_eng10` |
| 11 Puerto Rico / Santo Domingo | `PuertoRico_GoOn`, forts `Q11_*` | number 12 | `q_eng11` |
| 12 Colonel Linch / Modiford | `ColonelLinch_*` | number 13, `Step_12_5/6`, **`EndOfQuestLine`**, 2 100 000 | `q_eng12` |

States set but not read by a `switch` of the governor (`Intelligence_Curasao_GaveMoneyYozef`, `MorrisWillams_CatchUpPinnace`,
`SpanishAttack_ShipsInShore`, `to_Albermal`) are in-progress states: the governor falls through to the generic "carry out the task" line, which is the intended
behaviour, not a break.

The scenarios start each step from a quick save with the state injected; a single run of the whole line is not practical (sea battles in 8 steps). The
chain is therefore checked by `python tools/test_quest_chain.py` (static, seconds): per step it prints the scenario(s) and whether one of them asserts the
number/state the step hands over. At the time of writing every step is proven to its end by at least one scenario (step 1: `q_eng1end_good_time` / `_late`;
step 2: `q_eng2`; step 6: `q_eng6_bye`, `_pay`, `_board`, `_nfbye`).

Step 6 still has branches that are **not driven** (state injection only covers the Albermal dialog tails):
* `Step_E_10` after a real pinnace boarding at sea (the sea chase, `MorrisWillams_CheckTimeForForward` / `PinnaceBoard` etc. are triggered by hand);
* the arrest branch: `Step_E_12/13` -> `MorrisWillams_GoToHimselfBussines` -> `MorrisWillams_Arrest` -> Eng_guber `Step_6_6/6_7` -> usurer `Step_E_6` -> `ArrestedSeekInfo` ->
  tavern `ArrestedSeekInfoFather` -> cave fight (`SeekCirassa`, `AfterFightInShore`, `AftreFightingInCave`) -> `AfterFightGoRedmond` -> usurer `Step_E_10..13`;
* the Martinique cuirass side quest (`MorrisWillams_SeekCirassa` at `Falaise_shore_ship`) that `q_eng6_board` only starts.

## 3. Side quests with an existing character

| Header | NPC | Closed | Test |
|---|---|---|---|
| Ascold (13 records; `questTemp.Ascold`, 30+ states) | Peter Blowhorn (store of Quebradas Costillas), Ascold, Havana tavern, Cap_attack | yes (several endings, `BreakeQuest` / `Ascold_OverBusiness`) | `q_side_ascold_ask`, `q_side_ascold_found` (offer and the recommendation to Ascold); the rest (mummy, grave, Havana, ships) not driven |
| Church_help (14) | priest of Redmond (`PR_church.c`), Barbados church / tavern | yes | `q_side_church` (offer, record 1); the Greenford / Barbados steps not driven |
| ANIMISTS (35; about 25 states over six islands) | Unhappy women (Douwesen), Hol_guber, PR_church, Gheraed Drabbe, Greenford, Muelle, Jordano, Dark Teacher | yes | `q_side_anim_shore_fight` / `_give` (Muelle shore: three mystery men, group check, or hand over the letter), `q_side_anim_church` (church fight, end of the group check) and `q_side_anim_church_talk` (the priest's talk, state `first_time_Masse`). Not driven: the opening (women, Hol_guber, Drabbe), the Greenford prison, the Muelle town fight, the final battle with the Dark Teacher, the frigate. **Open:** killing `father Gareth` with the test hook (`LAi_KillCharacter`) unloads the Redmond church a few seconds later (the other three men are fine, also with a warrior type and placed in the church); the real fight was not driven, so it may be a hook artefact |
| gambled_girl (16; the original comments it "does not work, partly lost", but every step runs in the port) | Habitue (random tavern guest, 20 dice wins), Virginie d'Espivant, Raymond Bouchez, Fra_guber (Tortuga) | yes | `q_side_girl_room` (offer, room upstairs, gamble: `gambled`), `q_side_girl_story` / `_prisoner` / `_leave` (Virginie: take her to Falaise / keep her / let her go), `q_side_girl_falaise` (the scene in the Falaise tavern, state `to_hovernor`), `q_side_girl_end_ok` / `_forgive` / `_ransom` (governor: 8000 / 4000 / 15000, `done`). Not driven: the entry (20 dice wins + random mood of the guest, the test starts at the offer node), the fight branch in the room (`fight_in_upstairs_for_girl`), Le Moigne's dialog (the second governor branch), the `girl_for_sale` ambush |
| chest (5) | Oweyn McDorey (Oxbay shipyard) | opened | none: reachable only after `Quest.Story_OxbayCaptured` which nothing sets (belongs to the unfinished Blaze story) |
| ContractWithHell (1) | Azzy | header deleted at the end | none |

## 4. Unreachable (original gap) - do not spend time on these without new content

`Blaze_search_Rheims`, `Blaze_out_from_silehard`, `Blaze_to_Isenbrandt`, `blaze_to_incas_collection`, `Story_2ndTask`, `move_prisoner_from_greenford`,
`again_find_rheims`, `Capture_greenford`, `revenge_for_silehard`, `larrouse`, `mendes`, `nurro`, `resque_researcher`, `Talk_with_Ralph_Fawn_in_quest_tavern`.
Their NPCs (Silehard, Danielle, Clair Larrouse, Zaid Murro, Vigila Mendes, ...) are never created, so the dialogs never run. Details: `docs/DEAD_QUEST_HOOKS.md`.
