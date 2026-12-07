# UI views: catalog for the UI upgrade

Every view the player can see, with where it comes from and how to open it, so each one can be reviewed and tracked while the UI is modernised
(the original layouts are 4:3, made for 640x480 / 800x600 CRTs).

**Screenshots:** `powershell -ExecutionPolicy Bypass -File tools\capture_ui.ps1` (needs `saves\quicksave.sdsave` made in the town port `QC_port`;
~25 min, one Godot run per view; `-Only '<regex>'` re-captures some views, `-SheetOnly` rebuilds the sheet and the gallery). Output in `ui_shots\`
(git-ignored): `<view>.png`, `index.html` (gallery by group), `contact_sheet.png` (all views on one picture), `index.tsv` (view, ok, ini files opened,
problems), `logs\`. The view names below are the file names. Mods are off in the captures.

**Text audit:** capture with `SEADOGS_TEXTAUDIT=1` (`game/TextAudit.cs` logs every visible Label / Button / RichTextLabel: font size in screen pixels,
box, overflow, overlaps), then `python -I tools/text_audit.py` writes `ui_shots/text_audit.md` (per view: sizes, texts under 12 px, overflowing or overlapping
texts). Texts drawn by custom views (formatted lists, key glyphs, HUD drawing) are not covered.

## How the UI is built (what an upgrade has to touch)
| Kind | Layout source | Drawn by | Notes |
|---|---|---|---|
| **Interface screens** (`xinterface`) | `RESOURCE/INI/INTERFACES/<name>.ini`: node list in a 640x480 virtual screen; logic in `PROGRAM/INTERFACE/<name>.c` | `game/XInterface.cs` (+ `ScrollImage`, `FourImages`, `Slider`, `FormattedListView`, `ScrollerView`, `ScrollBarView`, `EditBox`, `KeyChooserView`, `ContextHelp`) | The port shows the 640x480 core on a 720x540 canvas, centred on a wide window (`game/UiLayout.cs`): the screen stays a 4:3 block, the 3D scene shows at the sides. **vanilla+** (the port's only UI, replaces the original layout): the whole block at `settings.ini [ui] InterfaceScale` (0.85; 1 = the original size) of the window height; edge-following nodes (`bAbsoluteRectangle`), full-area pictures and frames reach the window edges (`XView.ApplySnaps`) |
| **HUDs** | pixel positions written by the scripts (`BATTLE_INTERFACE/*.c`), designed for 800x600 | `LandHud`, `LogHud`, `BattleInterface`, `SeaHud`, `SeaNavigator`, `SeaMiniMap`, `SeaTelescope`, `SeaCommands`, `ActivePerks` | Scaled by 540/600 (`UiLayout.Hud`), anchored to the real screen edges |
| **Dialog window** | engine class `dialog`; text and answers from the script | `game/Dialog.cs`, `DialogHead.cs` | |
| **World map UI** | no ini: the engine draws it | `game/WorldMap.cs`, `WorldMapUi.cs` | Info panel and key hints are new in the port |
| **Port-only screens** | C# | `ModsScreen.cs`, `ShipCosmeticsPage.cs` (mod), key binding pages (`KeyBindings.cs`, `KeyConflicts.cs`, `KeyGlyphs.cs`) | Not in the original game |

The original scripts must stay unchanged (CLAUDE.md, hard rule 1), so a new look comes from the engine side: how `XInterface.cs` lays out and draws
the nodes of an ini (or a replacement layout chosen by the port), and the C# HUDs.

## Catalog
Columns: **#** = number on the contact sheet; **Opened by** = how the player gets there (the script function in brackets); **Layout** = interface ini or
C# class; **Review** = state for the UI work (`todo` / `in review` / `redesigned` / `done`).

### Main menu and game setup
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 1 | `mainmenu` | Main menu | game start (`LaunchMainMenu`) | `mainmenu.ini` | todo | |
| 2 | `mods` | Моди | main menu → Моди | `ModsScreen.cs` | todo | port-only page, a different look from the original screens |
| 3 | `newgame` | Вибір героя | main menu → Нова гра (`LaunchSelectCharacter`) | `boal_newchar.ini` | todo | |
| 4 | `escmenu` | Main menu in game | Esc | `mainmenu.ini` | todo | same screen as 1, other buttons enabled |
| 5 | `options` | Налаштування | main menu → Налаштування (`LaunchOptionScreen`) | `option_screen.ini` | todo | sub-pages (graphics, game, sound, controls, cheats) not captured separately |
| 6 | `save` | Збереження гри | main menu → Зберегти (`LaunchSaveGame`) | `save_load.ini` | todo | |
| 7 | `load` | Завантаження гри | main menu → Завантажити (`LaunchLoadGame`) | `save_load.ini` | todo | |
| 8 | `help` | Довідка | the help control, per context: sea / world map / dialog / land (`RunHelpChooser` → `LaunchHelpScreen`) | `helpscreen.ini` | todo | |
| 53 | `addonteam` | Команда add-on'а | main menu → Автори (`LaunchAddonTeamScreen`) | `addon_team.ini` | todo | credits |
| 54 | `setup` | Налаштування гри | hero choice → Налаштування, or options → Налаштування гри (`LaunchBoalSetupScreen`) | `boal_setup.ini` | todo | difficulty, sailing mode, ... |
| 55 | `beta` | Налаштування гри (cheats) | options → Режим супер-читів (`LaunchBoalBetaScreen`) | `boal_beta.ini` | todo | |

### Captain's book (F2; tabs at the top: `I_CHARACTER`, `I_SHIP`, `I_ITEMS`, `I_QUESTBOOK`, ...)
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 9 | `character` | Персонаж | F2 (`LaunchCharacter`) | `character.ini` | todo | dense tables, small icons |
| 10 | `perks_self` | Здібності | character → abilities (`LaunchPerksScreen(self)`) | `perks.ini` | todo | |
| 11 | `perks_ship` | Здібності (ship) | character → ship abilities (`LaunchPerksScreen(ship)`) | `perks.ini` | todo | |
| 12 | `items` | Предмети | book tab (`LaunchItems`) | `items.ini` | todo | |
| 13 | `shipstate` | Корабель | book tab (`LaunchShipState`) | `ship.ini` | todo | |
| 14 | `shiphold` | Трюм | book tab (`LaunchShipHold`) | `shiphold.ini` | todo | |
| 15 | `passengers` | Пасажири | book tab (`LaunchPassengers`) | `passengers.ini` | todo | |
| 16 | `questbook` | Судновий журнал | book tab (`LaunchBOALQuestBook`) | `boal_questbook.ini` | todo | |
| 17 | `tradebook` | Журнал торгівлі | book tab (`LaunchTradeBook`) | `tradebook.ini` | todo | |
| 18 | `nations` | Стосунки | book tab (`LaunchNationRelation`) | `NationRelation.ini` | todo | |
| 19 | `statistic` | Статистика | book tab (`LaunchBoalStatisticScreen`) | `boal_statistic.ini` | todo | |
| 20 | `pricelist` | Ціни на товари | book tab (`LaunchPriceList`) | `boal_price.ini` | todo | |
| 29 | `freehero` | Суперники | book tab `I_MAPS` (`LaunchFreeHeroList`) | `boal_hero.ini` | todo | |
| 22 | `mapcabin` | Map of the Caribbean | book / cabin (`LaunchMapGood_cabin`) | `map_cabin.ini` | todo | full-screen map picture |

### Towns: trade and services (opened from NPC dialogs)
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 23 | `store` | Магазин | storekeeper dialog (`LaunchStore`) | `ship.ini`, then `store.ini` | todo | the capture shows the first step (choose the ship to trade from); the goods page `store.ini` is not captured yet |
| 24 | `itemstrade` | Торгівля предметами | trader dialog (`LaunchItemsTrade`) | `itemstrade.ini` | todo | |
| 25 | `officeritems` | Обмін предметами | officer dialog, chest, body (`LaunchCharacterItemChange`, `LaunchItemsBox`) | `itemsbox.ini` | todo | chests and looting use the same layout |
| 26 | `shipyard` | Верф | shipyard dialog (`LaunchShipyard`) | `shipyard.ini` | todo | |
| 27 | `cannons` | Гармати | shipyard dialog (`LaunchCannons`) | `cannons.ini` | todo | |
| 28 | `hirecrew` | Найм команди | tavern keeper (`LaunchHireCrew`) | `hirecrew.ini` | todo | |
| 31 | `materials` | Облік матеріалів | builder quest (`LaunchMaterialsBuild`) | `materials.ini` | todo | |
| 32 | `repayment` | Викуп за колонію | relation agent dialog (`LaunchRepaymentColony`) | `repayment_colony.ini` | todo | **empty in the capture**: script error `call stack too deep in GetCharacterIndex` (FortsUtilite.c) when opened without a colony; check in a real game |
| 33 | `salary` | День зарплати | monthly, at sea / next day (`LaunchSalayScreen`) | `salary.ini` | todo | |
| 34 | `nationlegend` | Історичні події | nation events (`LaunchNationLegend`) | `NationLegend.ini` | todo | |
| 35 | `cards` | Cards | tavern / governor dialog (`LaunchCardsGame`) | `boal_cards.ini` | todo | mini-game |
| 36 | `dice` | Dice | tavern / governor dialog (`LaunchDiceGame`) | `boal_dice.ini` | todo | mini-game |
| 30 | `frameform` | Frame form | character utilities (`LaunchFrameForm`) | `boal_frame.ini` | todo | **nothing visible** in the capture (only the location); find what fills it |

### Boarding, transfer, capture
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 37 | `transfermain` | Перевантаження | sea: own ship alongside (`LaunchTransferMain`) | `transfer_main.ini` | todo | |
| 38 | `transfergoods` | Товари | transfer → goods (`LaunchTransferGoods`) | `transfer_goods.ini` | todo | |
| 39 | `transfercrew` | Команда | transfer → crew (`LaunchTransferCrew`) | `transfer_crew.ini` | todo | |
| 40 | `transferchars` | Перевантаження (officers) | transfer → characters (`LaunchTransferCharacter`) | `transfer_main.ini` | todo | registered with `transfer_characters.ini` but opens `transfer_main.ini` |
| 41 | `ransackmain` | Грабунок | after a won boarding (`LaunchRansackMain`) | `transfer_main.ini` | todo | |
| 42 | `ransackcrew` | Грабунок (crew) | ransack → crew (`LaunchRansackCrew`) | `ransack_crew.ini` | todo | |
| 43 | `ransackcaptain` | Грабунок (captain) | ransack → captain (`LaunchRansackCaptain`) | `ransack_captain.ini` | todo | |
| 44 | `ransackjoin` | Грабунок (join) | ransack → enemy crew wants to join (`LaunchRansackJoin`) | `ransack_join.ini` | todo | |
| 45 | `fortcapture` | Захоплення форту | fort taken (`LaunchFortCapture`) | `fortcapture.ini` | todo | |
| 46 | `citycapture` | Місто захоплено | town taken (`LaunchCityCapture`) | `citycapture.ini` | todo | full-screen picture |
| 47 | `munitycapture` | Місто захоплено (mutiny) | (`LaunchMunityCapture`) | `Munitycapture.ini` | todo | |
| 48 | `colonycapture` | Вісті з колонії | own colony captured (`LaunchColonyCapture`) | `colony_Capture.ini` | todo | |
| 49 | `colonymunity` | Вісті з колонії | uprising in a colony (`LaunchColonyMunity`) | `colony_Munity.ini` | todo | |
| 50 | `colonysiege` | Вісті з колонії | colony under siege (`LaunchColonySiege`) | `colony_Siege.ini` | todo | |
| 51 | `fortsescadr` | Військові дії | squadron attacks a colony (`LaunchFortsEscadr`) | `Forts_Escadr.ini` | todo | |
| 52 | `fortsendsiege` | Військові дії | siege ended (`LaunchFortsEndSiege`) | `Forts_Siege.ini` | todo | |

### World map
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 64 | `worldmap` | World map | at sea, M (`BI_MapEnter`) | `WorldMap.cs`, `WorldMapUi.cs` | todo | the capture is at night (dark); info panel top right, key hints at the bottom |
| 21 | `boalmap` | Вітрила на обрії | an encounter on the map (`LaunchBoalMapScreen`) | `boal_map.ini` | todo | attack / sail away |
| 65 | `worldmap_event` | Event window (storm, encounter) | map events (`wdmMessage`) | `WorldMapUi.cs` | todo | **capture not right yet**: shows the plain map (daylight) |

### HUDs and the dialog window
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 58 | `land_hud` | Land HUD + message log | on land | `LandHud.cs`, `LogHud.cs` | todo | portrait and action icon bottom left |
| 59 | `land_commands` | Land command menu | Enter on land | `LandHud.cs` | todo | |
| 60 | `dialog` | Dialog window | talk to an NPC | `Dialog.cs`, `DialogHead.cs` | in review | vanilla+: the original carved frame over the whole window width at `[ui] DialogScale` 0.7 |
| 61 | `sea_hud` | Sea HUD | at sea | `BattleInterface.cs`, `SeaHud.cs`, `SeaNavigator.cs`, `SeaMiniMap.cs` | todo | squadron top left, navigator top right |
| 63 | `sea_commands` | Sea command bar | Enter at sea | `SeaCommands.cs` | todo | |
| 62 | `sea_telescope` | Telescope | telescope at sea | `SeaTelescope.cs` | todo | **capture not right yet**: zoomed view, no ship information |

### Debug screens (cheat mode only)
| # | View | Title in game | Opened by | Layout | Review | Notes |
|---|---|---|---|---|---|---|
| 56 | `debug1` | Налагоджувач | F-key in beta-test mode (`LaunchBoalDebugScreen`) | `boal_debug.ini` | low priority | |
| 57 | `debug2` | Налагоджувач 2 | F-key in beta-test mode (`LaunchBoalDebugScreenSecond`) | `boal_debug.ini` | low priority | |

## Not captured yet
| View | Why | How it could be reached |
|---|---|---|
| Store goods page (`store.ini`) | `LaunchStore` opens the ship choice first | click a ship, then OK |
| Options sub-pages, key binding page | one shot of the first page only | `--click` on the page buttons |
| Map item screens (`map_show.ini`, `map_read.ini`) | need an item reference (`LaunchMapShow(ref item)`) | open from the items screen with a map item |
| Loading screen, videos (`VideoView.cs`), fader, quest movie bars (`WideScreen.cs`), rest notice (`TimeSkipNotice.cs`), active perk icons (`ActivePerks.cs`) | short-lived or need a situation | |
| Ship cosmetics page (`ShipCosmeticsPage.cs`) | mod `ship_cosmetics`, captures run without mods | shipyard with the mod on |

Registered by the scripts but never opened in the game (commented out, or the ini does not exist): `select_menu`, `playgame`, `Items_cabin`, `hunter`,
`flags`, and `INTERFACE_CONTROLS` (`boal_newgame.ini`, missing). Ini files that no screen uses: `controls`, `endgame`, `languageselect`,
`questbook` (the addon uses `boal_questbook`), `selectcharacter`, and the shared `defaultnode`, `interfaces`, `pictures`.

## First observations (from the contact sheet)
* Almost every interface screen is the same 4:3 block in the middle of a 16:9 window, with the 3D scene undimmed at the sides.
* The blue panels with gold frames carry a lot of empty space, while the text inside is small and dense (character, statistic, price list, debug).
* The port's own screens (Mods, world map panel and hints) already use a different, flatter style: there is no common style yet.
