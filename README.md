# The Return of the Return of the Sea Legend

A re-implementation of the **Storm Engine** (Akella, 2003) in **Godot 4 (C#)**, so that the old game *Pirates of the Caribbean / Sea Dogs 2* with the addon
*Return of the Sea Legend* (v1.06) runs on a modern, readable engine, playable **in Ukrainian**.

The approach is OpenMW-style: the **original game scripts (Storm Script) are kept unchanged and interpreted**; only the engine (the C++ part) is rewritten.
New features are **mods** (`mods/<id>`), not edits of the original scripts.

> **Українською, коротко.** Це порт гри «Пірати Карибського моря» (Sea Dogs 2 + додаток «Повернення морської легенди») на Godot 4. Оригінальні скрипти
> гри не змінюються, їх виконує власний інтерпретатор Storm Script; рушій переписано. Гра йде українською. Потрібна ваша власна копія гри: цей
> репозиторій не містить жодних файлів оригіналу. Як грати: [ЯК_ГРАТИ.md](ЯК_ГРАТИ.md).

## What you need
* Your own copy of the game: base **v1.03 + the addon v1.06**. This repository is expected to sit **inside** the game folder as `port/`. It contains no game files and never will.
* Windows, PowerShell, .NET 9 SDK, Godot 4.7 .NET (mono) in `godot/` (git-ignored).
* The addon scripts live inside `stormex2.dll`; build the merged script tree once with `tools/unpack_stormex2.py` and `tools/merge_addon.py`.

## Run
```powershell
./run_game.ps1          # builds game/SeaDogs.csproj and starts Godot
```
Controls, mods page, standalone mode (copy of the game data): [ЯК_ГРАТИ.md](ЯК_ГРАТИ.md).

## What works
The whole game loop is playable: new game and intro, towns and interiors, dialogs, quest book, sea (ships, wind, weather, cannons, boarding, forts,
sharks), world map with encounters, prison and hunters, economy and trade, save/load. Accuracy of every subsystem and the weak spots:
[docs/STATUS.md](docs/STATUS.md) (generated, subsystem mean 78 %). Every deliberate difference from the original game and how to switch it off:
[docs/CHANGES_FROM_ORIGINAL.md](docs/CHANGES_FROM_ORIGINAL.md).

### Quests
* **English line** (13 steps, from Albermal to the knighthood) is complete in the original and works; each step has an automated scenario.
* The French, Dutch and Spanish nation lines are stubs **in the original** ("no tasks for a corsair").
* The **Blaze main story** (Silehard, Danielle, Rheims...) is unfinished **in the original**: its characters are never created, so it cannot start.
* Pirate line (Jurcksen, Ford), Necronomicon, Black Pearl, head hunters and several side quests work.

Where each line ends, what is unreachable and what is tested: [docs/QUEST_LINES.md](docs/QUEST_LINES.md) (audits: `tools/audit_quest_*.py`,
`tools/test_quest_chain.py`; dead triggers: [docs/DEAD_QUEST_HOOKS.md](docs/DEAD_QUEST_HOOKS.md)).

### Mods (`mods/`, switch them in the main menu -> Mods)
| Mod | What |
|---|---|
| `additional_quests` | seven extra tasks: tavern manhunt, live ransom, rescue operation, letter courier, shipyard order, tavern duel, merchant convoy |
| `prison_plus` | longer jail term, cell actions, court at the execution yard, mutiny and leaving officers ([docs/PRISON_PLUS.md](docs/PRISON_PLUS.md)) |
| `sea_weather` | changing wind with gusts, heeling, fog |
| `sea_survivors` | survivors in the water after a ship sinks |
| `sea_lights` | ship lanterns at night, flames from the cannons, cabin lanterns on the walls of boarding decks, a darker night at sea, the ability "put out the lights" (stealth, worse aim) |
| `ship_cosmetics` | ship detail constructor at the shipyard: hull (waterline, sides, rail), masts, yards, sails (colour sliders), flag |

How to write one: [docs/MODDING.md](docs/MODDING.md); template: `tools/new_mod.ps1`.

## Tests
```powershell
powershell -ExecutionPolicy Bypass -File run_tests.ps1                 # unit tests + build (seconds)
powershell -ExecutionPolicy Bypass -File run_tests.ps1 -Smoke -Hidden  # + game boots, no [errors]/[unresolved] (window off-screen)
powershell -ExecutionPolicy Bypass -File run_tests.ps1 -Sea -Quests -Contracts -Hidden -Quiet
```
`StormScript.Tests` (xunit, 94 tests) covers the interpreter and the file formats; the game scenarios drive the real game through test hooks
([docs/TESTING.md](docs/TESTING.md)). Engine-contract audit: `-Contracts` writes [docs/CONTRACTS.md](docs/CONTRACTS.md).

## Layout
| Path | What |
|---|---|
| `StormScript/` | lexer, preprocessor, parser, interpreter, readers of the original formats (`.tx`, `.gm`, `.an`, `.ptc`) |
| `game/` | the Godot project: engine classes as Godot nodes (entry `Main.cs`) |
| `mods/` | mods (`mod.ini`, `scripts/*.c`, `patches/*.patch`) |
| `lang/ukrainian/` | translation layers |
| `tools/` | converters, translation pipeline, audits, test helpers |
| `docs/` | architecture, status, changes from the original, handoff, roadmap |
| `reference/` | (git-ignored) the open-sourced Storm Engine C++ used as the specification of engine behaviour |

## Start here when you contribute
[CLAUDE.md](CLAUDE.md) (rules, layout, how to run and test; also for AI assistants) -> [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) ->
[docs/HANDOFF.md](docs/HANDOFF.md) (where the work stopped) -> [docs/ROADMAP.md](docs/ROADMAP.md). The long chronological log of the early discoveries
(formats, translation, first boot): [docs/DEV_LOG.md](docs/DEV_LOG.md). Rules for pull requests: [CONTRIBUTING.md](CONTRIBUTING.md).

## Legal
The code and docs of this repository are MIT ([LICENSE](LICENSE)). The game, its data and scripts belong to their owners and are **not** distributed here.
