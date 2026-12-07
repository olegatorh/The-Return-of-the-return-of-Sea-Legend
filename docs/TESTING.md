# Test hooks (Godot user args) and debug env vars

`run_tests.ps1 -Quiet` prints only failures and the verdict (`ALL OK` / `FAILED (n)`): use it for full-suite runs to save tokens.

Moved out of `CLAUDE.md` (2026-11-09) to keep the entry point short. How to run the suites: `CLAUDE.md`, section Build / run / test.

## Headless runs (invisible and silent)

Every scripted run starts the real game (rendering on, so `--shot` screenshots work) on a **private Windows desktop**: nothing appears on the screen, the taskbar or
the Alt+Tab list, and the dummy audio driver keeps it silent. Godot's own `--headless` is not used: it renders nothing, so no screenshots. An off-screen
`--position` was not enough either (the window still showed in a screen corner).

* **One run with your own hooks:** `tools/godot_args.ps1` starts the game, waits for it to quit (`--shot` ends it) and prints the log lines that match `-Grep`:
  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\godot_args.ps1 -ArgText "--ctl=Quick_Load@200;--dump=Characters[#Henry+Morgan].x@400;--shot-frame=500" -Grep "dump|errors"
  ```
  `-ArgText` = user args separated by `;`. Options: `-Visible` (window at 320,180 with sound, to watch), `-Resolution 1280x720`, `-Timeout 300` (s, then the
  process is killed), `-Max 60` (log lines printed), `-ShotName tool_run.png`, `-LogName tool_run` (log: `game\<LogName>.log` + `.err`), `-Engine "..."` (Godot args before `--`).
  Test runs keep their own options (`SEADOGS_OPTIONS_DIR` = `saves_test`) and run with mods off unless `SEADOGS_MODS` / `SEADOGS_MODS_USER` say otherwise.
* **Suites and UI captures:** `run_tests.ps1` and `tools/capture_ui.ps1` run hidden by default; `-Show` puts the window on screen with sound.
* **From your own script:** dot-source `tools/HiddenDesktop.ps1` and call
  `Start-Hidden <exe> <arg array> <stdout log> <stderr log> [desktop]`; it returns the `Process` (wait with `WaitForExit`, kill on timeout). Default desktop
  name: `seadogs_tests`. How it works: `CreateDesktopW` + `CreateProcessW` with `STARTUPINFO.lpDesktop = "WinSta0\seadogs_tests"` and the output redirected to
  inheritable file handles; the process inherits the caller's environment (set `$env:SEADOGS_*` before the call).
* A hidden run cannot be clicked or seen while it runs: drive it with the hooks below and read the log / the screenshot afterwards. A run that hangs stays
  invisible: the scripts kill it on timeout; by hand: `Get-Process Godot* | Stop-Process`.

**Manual test hooks** (Godot *user args* after `--`; frames are counted from start; the game window runs at ~60 fps, 1280x960):
| Arg | Effect |
|---|---|
| `--click=NODE@N` | click interface node at frame N (e.g. `B_NEWGAME`, `RUNGAME`): a direct call, bypasses the input system |
| `--mouse=NODE@N` | the same through a REAL mouse click (motion + press + release) in the middle of the node; `--key=Space@N` sends a real key. Env `SEADOGS_KEYLOG=1` logs every key with the UI state |
| `--type=Text@N` | real key presses with characters (text inputs: ship rename); `+` = space, `%XXXX` = Unicode hex (`%0457` = ї) |
| `--answer=1@N` | choose dialog answer 1 at frame N |
| `--ctl=Name@N` | send a control to the script (`Quick_Save`, `Quick_Load`, `Interface`, `MainMenuDouble`, `ChrAction`) |
| `--goto=group.locator@N` | teleport the player to a locator (e.g. `reload.reload3_back`) |
| `--call=Func(arg,..)@N` | call a script function; ints, strings (`+` = space), `#CharacterId` |
| `--set=var=value@N`, `--dump=Global[i].path@N` | set / print script variables; `Characters[#Henry+Morgan].x` is resolved to the index with `GetCharacterIndex` (no hard-coded indexes) |
| `--dialog=Id_with_underscores@N` | start a dialog with a character |
| `--fuzz@N` | talk to everyone in the location, click the first answer; prints missing engine functions |
| `--shot=path.png --shot-frame=N` | save a screenshot (path **without spaces**) and print diagnostics, then quit |
| `--camdist=N`, `--move=X,Y@A-B`, `--control@N` | camera distance, hold a move direction (at sea: X = steering), give control to the player |
| `--sail=+1@N`, `--act@N` | sea: sail state up/down; execute the offered sea action (Moor...). Env `SEADOGS_SEACAM=dist,pitch,yawOffset` fixes the sea camera; `SEADOGS_SCOPE=1` (or `=N`: from frame N) holds the telescope up; `--ctl=Sea_CameraSwitch@N` = deck camera (Tab), `SEADOGS_DECKCAM=yaw,pitch` its view |
| `--duel@N` (env `SEADOGS_DUELDIST`, default 80 m), `--killgroup=brdenemy@N` | sea: park the first enemy ship abeam (25 m = close enough for boarding); land: kill every living member of a script group (boarding decks, test `board`) |
| `--mousemove=dx,dy@A-B`, `--btn=L+@N` | raw mouse motion per frame (ChrTurnH / ChrCamTurnV, ShipCamera_Turn_*: through the control service, needs no captured mouse); a real mouse button press (`L`/`R`/`M`, `+` down, `-` up). Env `SEADOGS_CTLLOG=1`: key group + locked controls every 100 frames. Controls: docs/CONTROLS.md |
| `--classic`, `--look@N`, `--at=x,y,z,ay@N`, `--jump@N` | land: the original control scheme (mouse turns the hero; with it `--move=turn,fwd`: turn x 0.12 rad per frame, fwd = +-1); Tab (first person) at frame N; stand at a point of the walk patch (engine coordinates); jump forward at frame N. Env `SEADOGS_CAMLOG=1` (camera radius/yaw every 50 frames), `SEADOGS_JUMPLOG=1` (ledge scan, jumps, swimming), `SEADOGS_NOSHADOW=1`, `SEADOGS_SHADOWDEBUG=1` |
| `--mappos=x,z,ay@N`, `--mapstorm=dx,dz@N`, `--mapmeet@N` | world map: place the ship; a storm at ship + (dx, dz) (`0,0` = sail into it); put the ship next to the first encounter ship |
| `--mastfall@N`, `--sailholes@N` (`=me@N`: own ship) | sea: break the main mast / put balls through 8 sails of the nearest other ship through the script events (game/SeaSails.cs) |
| `--shipfire@N`, `--shipboom@N` (`=me@N`: own ship) | sea: set 3 fire places of the nearest other ship on fire (ShpActFirePlace + ShpFDamage) / explode it (Ship_Serious_Boom: blast + debris). Env `SEADOGS_PSLOG=1` logs particle systems (game/Particles.cs, SeaFires.cs) |
| `--periscope@N` (sea: the periscope near the ship; env `SEADOGS_PERISCOPE=1` shows it 3 s after entering the sea), `--sharks[=jump]@N`, `--blot@N`, `--splash@N` | sea: a shark abeam of the ship (pinned; `=jump` starts the jump); three balls through the nearest fort wall (Martinique duel recipe) and the ship moved in front of it; three BallSplash effects abeam. Env `SEADOGS_LOOKSUN=<pitch offset deg>` aims the sea camera at the sun, `SEADOGS_NOSUNFX=1` turns the sun glow off |

Sea test recipe (from a save made in the town port): `--ctl=Quick_Load@200 --call=initTutMainCharacterShip()@300 --call=SetPlayerShipLocation(184)@320 --goto=reload.reload1@400 --ctl=ChrAction@450`
(184 = index of the port location in `Locations[]`); `run_tests.ps1 -Sea` does exactly this.

Env vars: `SEADOGS_BRDLOG=1` (boarding: spawn locator/heading `[brd] place`, per-second group/task/distance table), `SEADOGS_BRDCHECK=3,6` (+ `SEADOGS_BRDHUNT=loc8`) `[brdcheck]` idle-enemy counts, `SEADOGS_OLDTARGET=1` (old look-only target rule), `SEADOGS_TRACE=Func1,Func2` (log script calls), `SEADOGS_MATLOG`, `SEADOGS_DETECTLOG`, `SEADOGS_RIGLOG`, `SEADOGS_SOUNDLOG`.
UI (override `settings.ini [ui]`): `SEADOGS_UISCALE=0.85` (interface screens, 1 = the original size), `SEADOGS_DIALOGSCALE=0.7`, `SEADOGS_NOUIBACK=1` (no animated TextureSequence background under the screens: the 3D scene shows).

## Lighting gallery (owner review "good / not good" per scene)
`powershell -ExecutionPolicy Bypass -File tools/light_gallery.ps1` renders fixed reference scenes (same place, camera, hour, mods every time;
deck lanterns, captain's cabin, tavern, port day/night, sea day/night) off-screen and builds `light_gallery/sheet.png` (git-ignored):
one row per scene, "approved | now". The owner answers by number ("3 - too dark, 5 - ok"); `-Approve [-Only 5]` makes the current pictures the
approved ones, `-Only 1,4` re-renders some scenes, `-Env 'SEADOGS_OLDPOOLS=1'` renders an A/B of a switch, `-List` prints the scenes (~1.5 min per scene).
New scene from a place the owner saw: in the game press **F8**; `reports/<time>/state.txt` has a `gallery:` line (hour, location, hero spot and heading,
camera distance) ready to paste as `Args` of a new `$Scenes` entry (the reload locator is `reload1`; on ships use `goto,goto1` and add the
`initTutMainCharacterShip()` call as the deck scenes do).
