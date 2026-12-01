# Windows development setup

Everything needed to build both halves of PerkeleRim, deploy them into your game installs and read their logs. Follow it top to bottom on a fresh Windows 10/11 machine.

The toolchain is deliberately small: **Build Tools for Visual Studio 2022** (compiler only, no IDE) for the C++ SKSE plugin, and the **.NET 8 SDK** for the C# MSCLoader mod. Visual Studio itself is optional.

## 1. Games

You need your own copies of both games. Nothing from them is ever committed to this repo.

### Skyrim Anniversary Edition (or Special Edition)

1. Install **The Elder Scrolls V: Skyrim Special Edition** from Steam, with the Anniversary upgrade if you own it. Keep it on the latest Steam version. To test Special Edition 1.5.97 as well, see [Testing on Skyrim Special Edition 1.5.97](#testing-on-skyrim-special-edition-1597).
2. Check the runtime version: right-click `SkyrimSE.exe` > Properties > Details > File version. This guide was written against **1.7.104**. SKSE and Address Library must match it exactly.
3. Stop Steam from updating Skyrim behind your back: Steam > Skyrim > Properties > Updates > "Only update this game when I launch it", and launch through SKSE (below), not Steam. A Skyrim update breaks SKSE until SKSE ships a matching build.
4. Install **SKSE64** for your runtime from <https://skse.silverlock.org/> (the "Current Anniversary Edition build", 2.3.1 for 1.7.104). Copy `skse64_loader.exe`, `skse64_1_7_104.dll` and the `Data` folder contents into the Skyrim folder (next to `SkyrimSE.exe`).
5. Install **Address Library for SKSE Plugins** from Nexus (<https://www.nexusmods.com/skyrimspecialedition/mods/32444>), the "All in one (Anniversary Edition)" file. Its `SKSE/Plugins/versionlib-*.bin` files go into `Data/SKSE/Plugins`. Our plugin uses it to find game addresses, so it keeps working across game updates once Address Library is updated.
6. Launch `skse64_loader.exe` once, quit, and confirm `Documents\My Games\Skyrim Special Edition\SKSE\skse64.log` exists.

### My Summer Car + MSCLoader

1. Install **My Summer Car** from Steam and start it once.
2. Download the latest **MSCLoader** release from <https://github.com/piotrulos/MSCModLoader/releases> (this guide used 1.4.2). Unpack it somewhere outside the game folder.
3. Run `MSCPatcher.exe`, point "MSC Folder" at the game folder (`...\steamapps\common\My Summer Car`), keep the Mods folder at **Game Folder** (recommended), and install.
4. Start the game once. The MSCLoader console and mod list should appear on the main menu, and `mysummercar_Data\Managed\MSCLoader.dll` should now exist. The C# mod build references that DLL.

## 2. Build tools

Run these from an elevated PowerShell. Every tool has a winget package.

```powershell
# Git (CommonLibSSE-NG is a submodule, and vcpkg fetches its registry with git)
winget install --id Git.Git -e

# Build Tools for VS 2022: MSVC, Windows SDK, CMake, Ninja and vcpkg. Compiler only, no IDE.
winget install --id Microsoft.VisualStudio.2022.BuildTools -e --override "--passive --wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended --add Microsoft.VisualStudio.Component.Vcpkg"

# .NET 8 SDK for the C# mod (it targets .NET Framework 3.5 through reference-assembly packages)
winget install --id Microsoft.DotNet.SDK.8 -e

# Pester 5 for the launcher's tests (Windows PowerShell ships only 3.4; scripts/test.ps1 skips them without it)
pwsh -NoProfile -Command "Install-Module Pester -Scope CurrentUser -Force -SkipPublisherCheck"
```

Already have Build Tools? Open **Visual Studio Installer** > Build Tools 2022 > Modify, tick **Desktop development with C++**, and make sure "C++ CMake tools for Windows" and "vcpkg package manager" are ticked on the right.

You don't need to put CMake, Ninja or vcpkg on your PATH. `scripts/build.ps1` finds the Build Tools install with `vswhere`, enters its x64 developer shell, and uses the copies bundled there (that shell also sets `VCPKG_ROOT`).

<details>
<summary>Using a standalone vcpkg instead</summary>

```powershell
git clone https://github.com/microsoft/vcpkg C:\vcpkg
C:\vcpkg\bootstrap-vcpkg.bat
[Environment]::SetEnvironmentVariable('VCPKG_ROOT', 'C:\vcpkg', 'User')
```

`scripts/build.ps1` respects an existing `VCPKG_ROOT`.
</details>

## 3. Clone and configure

```powershell
git clone --recurse-submodules https://github.com/rackmarten/PerkeleRim.git
cd PerkeleRim
Copy-Item local.props.example local.props
```

Edit `local.props` (gitignored) and set:

| Property | Example |
|---|---|
| `SkyrimPath` | `C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition` |
| `MscPath` | `C:\Program Files (x86)\Steam\steamapps\common\My Summer Car` |
| `MscModsPath` | `<MscPath>\Mods` if you kept the default; otherwise `Documents\MySummerCar\Mods` or `AppData\LocalLow\Amistech\My Summer Car\Mods` |

If you cloned without `--recurse-submodules`, `scripts/build.ps1` initialises the submodule for you.

If PowerShell refuses to run the scripts, allow local scripts once for your user:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

## 4. Build, deploy, check logs

```powershell
scripts/build.ps1                  # both halves, Release
scripts/build.ps1 -Target skse     # SKSE plugin only (-Configuration Debug for a debug build)
scripts/build.ps1 -Target msc      # MSCLoader mod only
scripts/test.ps1                   # unit tests: C++ protocol (doctest), C# link (NUnit), launcher (Pester 5, on pwsh and Windows PowerShell 5.1), no games needed
scripts/test.sh                    # the same on Linux, minus the shared memory link tests (see below)
scripts/deploy-local.ps1           # copy both DLLs, MscMenu.swf (and PerkeleRim.esp once built) into the games (close the games first)
scripts/build-esp.ps1 -Deploy       # generate PerkeleRim.esp (garage, beer drinks, drunk blur) from your Skyrim.esm, copy and enable it (close Skyrim first)
scripts/build-esp.ps1 -WriteLayout  # first write esp-gen's own computed garage site to tools/esp-gen/layout/garage.json (overwrites it; layout/README.md)
scripts/logs.ps1                   # tail of the plugin, SKSE and My Summer Car logs
scripts/package.ps1                # player release zip (launcher/ + built files + launcher/saves/MSC and Skyrim if present) in tools/out/release/ (build and build-esp first)
scripts/release-check.ps1 -Zip tools/out/release/PerkeleRim-X.Y.Z.zip -Tag vX.Y.Z  # check a release zip against its tag (see "Cutting a release")
scripts/publish-dev.ps1 -DryRun    # build a dev build of main for testers; without -DryRun, publish it to the dev pre-release (see "Dev builds")
scripts/starter-save.ps1           # copy your current MSC save into launcher/saves/MSC with thirst, hunger, urine, fatigue, stress, drunk and dirtiness at 0
scripts/starter-save.ps1 -Skyrim   # copy your newest Skyrim save (made before the first handover) into launcher/saves/Skyrim as PerkeleRim-Kumpo
scripts/launch-msc.ps1             # start MSC windowed at 640x480, lowest quality, single-threaded rendering, with no clicks (clicks Play! on the config dialog, presses past the news screen); MSC's own screen settings go back once it closes
scripts/launch-msc.ps1 -Hidden     # the same minimized and never focused, nothing clicked or pressed (MSCLoader skips the dialog and the news screen); a test session's partner
scripts/restart-games.ps1 -Build    # the old loop with both games in front: close both, build, deploy, start MSC and Skyrim (SKSE), wait for "link up"; -NoPlace skips the window layout
scripts/msc-save.ps1 snapshot NAME  # save MSC save data outside the repo; "restore NAME" puts it back
scripts/spike.ps1 -Command dump    # hidden-MSC spike tools, see docs/SPIKE_HIDDEN_MSC.md
scripts/skyrim-key.ps1 -Key F10    # press a key in Skyrim (brings it to the front); -Screenshot FILE saves its window
scripts/skyrim-key.ps1 -Console 'load PerkeleRim-Kumpo'   # type a console command (letters, digits, space, - _ .)
scripts/skytest.ps1 session        # a test session: Skyrim hidden, MSC minimized, Kumpo handed over; see "Test sessions"
scripts/hit-test.ps1               # unattended combat check in a test session, results in out/; see below
scripts/hitbox-test.ps1            # the van's hitbox with nobody at the keys, in a test session
scripts/model-read-test.ps1        # MSC's worst frame while it reads and sends its models, and the vehicles pictured, in a test session
scripts/satsuma-test.ps1           # the Satsuma bare and half built, pictured in both games, in a test session
scripts/voice-picker.ps1           # page for listening to MSC's voice lines by group and copying which one you mean (offline); see section 5
```

For a test loop with no clicks at all, create an empty `PerkeleRim_autoload.txt` in both game folders: MSC then continues its save, and Skyrim continues its most recent save from the main menu (the SKSE plugin does it once per start). Delete the files to get the main menus back. The launcher's own MSC file (text `Written by the PerkeleRim launcher.`) is for one start only: the mod deletes it once it has continued the save. Empty ones stay.

`restart-games.ps1` and `launch-msc.ps1` also lay the two windows out so you can watch both: Skyrim in the top right corner of the primary screen, My Summer Car directly left of it with the top edges aligned. The positions are worked out from the screen's working area (taskbar excluded) and the real window sizes. Pass `-NoPlace` to leave the windows where Windows puts them; `launch-msc.ps1 -Fullscreen` is never moved.

From WSL, call the same scripts through Windows PowerShell, e.g. `powershell.exe -File scripts/build.ps1`.

On Linux (no Windows at all), `scripts/test.sh` runs the same unit tests natively, except the shared memory link's own tests (C++ `test_link.cpp`, C# `LinkTests`), which call Windows' API. It needs CMake 3.21+, Ninja, a C++23 compiler (GCC 13 or a recent Clang) and the .NET 8 SDK; the `linux-tests` CMake preset downloads doctest itself, so there is no vcpkg. `scripts/test.sh cpp` or `scripts/test.sh cs` runs one side. Nothing else builds on Linux.

The first SKSE build takes a while (often 15 to 25 minutes): vcpkg builds the dependencies and CommonLibSSE-NG compiles from source. Later builds are incremental. Outputs:

- `skse/build/release/PerkeleRim.dll`, deployed to `<SkyrimPath>\Data\SKSE\Plugins\`
- `msc/bin/Release/net35/PerkeleRim.dll`, deployed to `<MscModsPath>\`

### Hello-world check

1. Start Skyrim with `skse64_loader.exe`, wait for the main menu, quit.
2. Start My Summer Car, wait for the main menu (the MSCLoader console shows `PerkeleRim loaded`), quit.
3. Run `scripts/logs.ps1`. Expect:
   - in `PerkeleRim.log`: `PerkeleRim loaded (plugin 0.2.2, Skyrim runtime 1.7.104.0)`
   - in `skse64.log`: a line saying `PerkeleRim.dll` loaded correctly
   - in `output_log.txt` (My Summer Car game folder): `PerkeleRim: PerkeleRim loaded`

### Test sessions

Checking something in game doesn't need either game in front, or anyone at the keys: [skse-test-kit](https://github.com/rackmarten/skse-test-kit) starts Skyrim hidden and never focused straight into a test state, with My Summer Car minimized beside it, and answers commands while they run. This is the default way to check in-game behaviour, for people and agents alike. The kit is a submodule that plain and recursive clones leave empty (it isn't public yet), so fetch it once:

```powershell
git submodule update --init --checkout skse/extern/skse-test-kit
scripts/build.ps1                  # links the kit into the SKSE plugin when the submodule is there (a dev build)
scripts/build-esp.ps1              # PerkeleRim.esp from your Skyrim.esm: build.ps1 doesn't make it, the session deploys it
```

The ESP matters: without it the session still starts, but the plugin finds none of its forms (`PerkeleRim.log`: `punch spells missing (PerkeleRim.esp not loaded or too old)`), so punches and throws do nothing (`hits.json` fails with no attack reaching Skyrim), drinking has no effect, and the garage and the fuel pumps are missing.

Then, from PowerShell (or `pwsh -NoProfile -File scripts/skytest.ps1 ...` from Git Bash):

```powershell
scripts/skytest.ps1 session                          # start, or reuse the session that runs this build
scripts/skytest.ps1 cmd pr.vehicle van               # one command, one line of JSON back
scripts/skytest.ps1 run scenarios/van-lights.json    # a scenario file: steps and checks, results and pictures in out/<time>-van-lights/
scripts/skytest.ps1 shot behind -Camera 'orbit pr.vehicle:van yaw=0 distance=600' -Scene 'night clear'
scripts/skytest.ps1 status
scripts/skytest.ps1 stop                             # close both games, put the game's own files back, release the lock
```

What a session does (`skytest.psd1` holds PerkeleRim's settings):

1. takes the machine's games lock (only one Skyrim at a time; `-WaitForLock <seconds>` waits for another session);
2. deploys what `scripts/build.ps1` built last into both games through `scripts/test-deploy.ps1`, which first keeps a copy of every file it overwrites (your own PerkeleRim, `plugins.txt`) and moves AhShitRim's SKSE plugin aside, since both take over the player (in `%LOCALAPPDATA%\PerkeleRim\test-session`);
3. starts My Summer Car with `scripts/launch-msc.ps1 -Hidden`: MSCLoader's own `skipConfigScreen` and `skipIntro` (in `doorstop_config.ini`, put back once the mod has started) skip Unity's dialog and the news screen, so nothing is clicked or pressed; its window is minimized and the foreground given back (Unity still takes the foreground for 3 to 4 s as MSC starts while nobody has touched the keyboard or mouse for a few minutes, as Windows allows then; never afterwards, and Skyrim never); a one-shot autoload marker has it continue its save. Its screen settings go back when it closes, as the player launcher does. A second one-shot marker (`PerkeleRim_test_session.txt`, `TestSessionMarker`) tells the mod it's a test session: MSC is muted (unless `skytest ... -Sound`, which the kit hands it as `SKYTEST_SOUND=1`) and its cursor lock calls (MSCLoader's and MSC's own) are turned into no lock at all, since Unity would otherwise keep pinning the cursor to the middle of MSC's minimized window, off screen, so Windows held it in the screen's top left corner. Mouse look doesn't need the lock: it comes over the link. A player's own start has no marker and keeps both;
4. starts Skyrim hidden, windowed 1280x720 and muted (your `SkyrimPrefs.ini` is back as soon as Skyrim has read it), loads the starter save `PerkeleRim-Kumpo` (Autoload stays out of it), and counts as ready once play mode has handed Kumpo to MSC, MSC stands him on its island and has sent its models.

`scripts/skytest.ps1 stop` closes both games and puts every file back byte for byte (`scripts/test-deploy.ps1 restore`, also after a crashed session; `scripts/test-deploy.ps1 status` lists what's kept). A start that fails cleans up the same way. Should the game's files have changed since a session deployed (one that was never stopped, and a new PerkeleRim installed meanwhile), the next deploy and `restore` refuse rather than put old files over new ones: look, then `scripts/test-deploy.ps1 restore-anyway` or `forget`. A new build restarts the session at the next `session`; everything else is a command.

A session plays the player's own My Summer Car save unless `PERKELERIM_MSC_SAVE` names another one when it starts: a folder with an MSC save, or the name of a `scripts/msc-save.ps1` snapshot (`$env:PERKELERIM_MSC_SAVE = 'satsuma-half'; scripts/skytest.ps1 session`). The deploy keeps the player's save files like its own (MSC's settings stay as they are), puts that save in, and `stop` puts the player's back; MSC rewriting its save meanwhile doesn't stop that. A session already running for the build is reused whatever the variable says: `stop` first to change saves.

Besides the kit's own commands (the console, state, waits, pause and exact single steps, screenshots from any camera, scenes, probes of lights and effects, A/B pairs, recording actors; the kit's `docs/COMMANDS.md`), PerkeleRim adds `pr.msc` (Kumpo to MSC or back, F10's job), `pr.send` (MSC's debug commands: `drunk 2`, `lightson 1`), `pr.key` (hold one of MSC's keys), `pr.shout` (a shout released, as Combat tells MSC), `pr.call`, `pr.vehicle`, `pr.fuel` (the fuel line as shown), `pr.models` (waits until MSC's models have stopped coming), `pr.load` (a save loaded in the running game, as a quickload does), `pr.lookat` (MSC's look-at prompt as Skyrim got it, with its assemble and disassemble icons), `pr.part` (the Satsuma's parts as MSC's database has them: on the car, bolted, their bolts), `pr.wheel` (MSC's scroll wheel), `pr.mscshot` (MSC's own view as a PNG), `pr.teimo`, `pr.teimo.say`, `pr.teimo.talk`, `pr.teimo.front` and `pr.teimo.reset` (Teimo at his stall in Riverwood, and shopping there), `pr.garage`, `pr.garage.ask` and `pr.garage.board` (the Satsuma bay: its one-time move, the garage board, a count of the parts on their slots), `pr.satsuma` (the Satsuma brought, half built or stripped), the camera and probe targets `pr.vehicle:<van|moped|kekmet|gifu|satsuma>`, `pr.teimo:` and `pr.part:<name>`, and the scenarios `pr.hits` and `pr.hitbox`. [scenarios/README.md](../scenarios/README.md) has them all, the scenario files and what they measured. `scripts/skyrim-key.ps1` (real key presses with Skyrim in front) is only for a game you're playing yourself.

Timings on the test desktop (13 November 2026): a session is ready about 58 s after the command (Skyrim's main menu at 12 s, the save controllable at 20 s, play mode's handover at 29 s, then about 22 s while MSC sends its 3,900 model chunks and 8 s more to see it has stopped (4 s before 23 November); MSC itself is at its menu after 7 s); `stop` takes 3 s. From a running session the hit test takes 73 to 92 s, the hitbox test 65 s, the van's lights 9 s. The old way with both games in front (`restart-games.ps1` and Autoload, on the same build) had them at their menus after 13 s and Kumpo handed over after 33 to 34 s, with a game in front 95% of the time, and every test started both games again.

### Hit test (combat, unattended)

`scripts/hit-test.ps1` checks PerkeleRim's attacks in game with nobody at the keys: it makes sure a test session runs (one up for this build is reused; one it started is stopped again unless `-Keep`) and runs `scenarios/hits.json`. That moves Kumpo onto open grass south of the garage's shack (bottles thrown inside would hit its planks) and hands him to MSC there, then runs the kit's `pr.hits` scenario, whose driver (`skse/src/debug/HitTest.cpp`) waits for MSC to finish sending its models (so the attacks run on a quiet link) and runs each scenario: it sets MSC's drunk level and what Kumpo holds over the link (the `DebugCommand` message, a line for MSC's spike commands: `drunk 2`, `hold 1`, an empty bottle into the hand without key 3's throwing stance, so nothing else comes out after the throw), turns MSC's camera level with mouse moves (again before every attack: drunk, it drifts), places a target just ahead and keeps it there until the attack goes out (Skyrim.esm's Whiterun guard, `tai` so it doesn't fight back) and presses MSC's keys (H to punch, the right button held for a full charge to throw).

The scenarios (`protocol/cpp/hit_test.h`, unit tested): `punch` (sober, three punches), `bottle` (an empty bottle from the pocket thrown three times from 3 m), `junk` (the Empty Bottles taken out of Skyrim's inventory and a cabbage added, and while it runs ThrowJunk counts one cabbage as the only junk (`ThrowJunk::OnlyOne`), so key 3's random pick always takes it and nothing comes out after the throw by itself; thrown three times from 3 m, the damage by its weight) `drunk` (punches at MSC's drunk level 2) and `drunk-bottle` and `drunker-bottle` (a bottle at drunk 1 and 2 from 3 m, by `Damage::DrunkThrow`; up to two throws, as the first may kill the guard, and a kill passes when the damage cast was at least the health it had; a throw the swaying camera sends past the guard goes again, up to twice, logged but not a row). The drunk ones go last, since MSC's camera sways on for a while after and sober throws then miss. Plus a `drunk vs punch` row checking the drunk punches against the sober ones by `Damage::DrunkPunch`. Each row says whether the hit reached Skyrim, what Combat cast against what `protocol/cpp/damage.h` says, and how far the target's health fell. Pick some with `-Scenarios punch,bottle`; `-Target <hex form id>` uses another actor base (a giant, `0003053F`, takes only two thirds of a hit, so its rows fail the health check).

Results go to `out/<time>-hits/`: `step-9-rows.csv` has a row per attack (`scenario, hit, target, landed, drunk, unarmed, speed, mass, sneak, level, armor, expected, damage, before, after, drop, pass, note`), `results.csv` the scenario's checks, with MSC's logs of the run next to them (`msc.log`, `msc-spike.log`). It exits 0 when every row passed, 1 when one didn't, 2 when Skyrim crashed, exited or hung. Nothing is saved in either game. What it doesn't cover (stagger, ragdolls, how a hit looks and sounds) stays a manual check.

### Testing on Skyrim Special Edition 1.5.97

The same `PerkeleRim.dll` loads on SE 1.5.97 and AE (CommonLibSSE-NG picks the addresses at runtime), so there is no separate SE build. Test SE on a second copy of the game so your AE install stays as it is.

1. Copy the whole Skyrim folder somewhere outside the Steam library, e.g. `C:\Games\Skyrim SE 1.5.97`, so Steam never updates it.
2. Downgrade that copy to 1.5.97 with a Skyrim downgrade patcher from Nexus, or with Steam's `download_depot` and the 1.5.97 manifests from that patcher's guide. Check `SkyrimSE.exe` > Properties > Details > File version reads `1.5.97.0`.
3. Remove the AE `skse64_1_7_104.dll` from the copy and install the SKSE64 **Special Edition build** (2.0.20, `skse64_1_5_97.dll`) from <https://skse.silverlock.org/>.
4. Install the Address Library **Special Edition** file. It puts `version-1-5-97-0.bin` (not `versionlib-*`) in `Data/SKSE/Plugins`.
5. Point `SkyrimPath` in `local.props` at the copy, then `scripts/build.ps1` and `scripts/deploy-local.ps1`. Set it back to the AE folder when you're done. Note that SE and AE share `Documents\My Games\Skyrim Special Edition`, so saves and logs land in the same place.
6. Run the release launcher against the copy once (with `SkyrimPath` in its config pointing there): it must not report Address Library as missing, and it skips the starter Skyrim save.
7. Move `PerkeleRim_autoload.txt` out of the copy if it came along: it loads your newest save, and that may be an AE save SE can't read.

Then check, in this order:

- [ ] `PerkeleRim.log` says `Skyrim runtime 1.5.97.0`, and `skse64.log` says `PerkeleRim.dll` loaded correctly.
- [ ] Main menu reached without a crash, and `PerkeleRim.log` doesn't say `PerkeleRim.esp isn't loaded` (its header must stay 1.70: 1.5.97 skips 1.71 plugins).
- [ ] A save made on SE (or a new game: `coc WhiterunStables` from the main menu console) loads. The AE-made **PerkeleRim-Kumpo** starter save is reported corrupt on 1.5.97, so the launcher doesn't add it on SE. AE saves made later in a playthrough may load, with a warning about missing Creation Club content.
- [ ] Loading a save hands over to MSC by itself, and F10 takes the player back and hands over again; walking, looking and the camera follow MSC (PlayerCharacter update hook, vfunc `0xAD`).
- [ ] Favorites, menus and activating things still behave while MSC has the player (handler hooks, vfunc `0x1`).
- [ ] Damage protection while driving: take a hit in the van (Actor `HandleHealthDamage` hook, vfunc `0x104`).
- [ ] Drive the van, drink, punch, piss; HUD bars and subtitles show; the van's lights work.
- [ ] Rest / time skip, then save and reload (cosave round trip).

Anything that fails here is an SE vs AE difference in CommonLib (a vfunc index or a runtime-data layout). Note which check failed and the last lines of `PerkeleRim.log`.

### Authoring buildings

The garage's pieces (where each vanilla wall, shelf and marker stands) live in a layout file in the repo, and `tools/esp-gen` builds `PerkeleRim.esp` from it. You arrange them in Bethesda's Creation Kit (the CK) instead of typing coordinates: the CK edits a scratch plugin, `PerkeleRimLayout.esp`, that esp-gen writes from the layout and reads back. The scratch plugin is only for this: it stays in Skyrim's `Data` folder, is never enabled in the game, never committed and never shipped.

The loop: **seed** the scratch plugin from the layout, **arrange** it in the CK, **export** it back into the layout, **preview** the result in a test session, commit the layout.

#### Once: install the CK

The Creation Kit is a free Steam tool: in Steam's Library, search for "Skyrim Special Edition: Creation Kit", install it. It lands in the game folder as `CreationKit.exe`. The CK and a running game get in each other's way (memory, and the same `Data` files), so close Skyrim before starting it and quit the CK before a test session.

#### 1. Seed the scratch plugin

```powershell
scripts/layout.ps1 seed
```

This writes `<SkyrimPath>\Data\PerkeleRimLayout.esp` with every piece of the layout as a reference, each with its layout name as its Reference Editor ID (that's how export matches them back, so leave those names alone). It refuses to overwrite a scratch plugin that has changes not exported yet; `-Force` throws them away.

#### 2. Open it in the CK

1. Start `CreationKit.exe` from the game folder (`steamapps\common\Skyrim Special Edition\CreationKit.exe` in your Steam library) or from Steam, **once**: it can take a while to show anything, and a second start leaves two copies running, one stuck with no window. If it asks to extract `Scripts.zip`, answer **No** (placing things doesn't need the scripts). If nothing appears after a minute or two, look in Task Manager for `CreationKit.exe` running twice, end both and start it once more. Startup hangs and crashes are what [Creation Kit Platform Extended](https://www.nexusmods.com/skyrimspecialedition/mods/71371) (a Nexus mod) fixes; install it if your CK keeps hanging. Four windows open: the **Object Window** (top left, every base object), the **Render Window** (the 3D view), the **Cell View** (bottom left) and a log.
2. **File > Data...** In the list, **double-click** `Skyrim.esm`, `Update.esm` and `PerkeleRimLayout.esp` so each gets a check mark. Leave `PerkeleRim.esp` unticked (it would put a second garage on top). Select `PerkeleRimLayout.esp` and click **Set as Active File**: edits go into it. Click **OK**.
3. Loading takes a minute or two and shows warning popups (missing records, bad scripts in vanilla data). They're harmless: click **Yes to All** to stop them.

#### 3. Go to the garage

1. In the **Cell View**, pick **Tamriel** in the **World Space** dropdown.
2. Type `3` in the **X** box and `-4` in the **Y** box next to it and click **Go**: the list jumps to the garage's cell, `3, -4` (cells are 4096 units square; the garage is at about 15170, -14516). If the garage has moved, divide its x and y by 4096 and round down.
3. **Double-click** that row. The Render Window loads the cell and the ones around it.
4. The right half of the Cell View lists the references in the cell. **Double-click** one of the layout's pieces (by its Editor ID) to jump the Render Window to it.

Moving around in the Render Window (click into it first):

| Do | To |
|---|---|
| mouse wheel | zoom in and out |
| hold the **middle button** (or **Space**) and move the mouse | pan |
| hold **Shift** and move the mouse (no button) | orbit around what's selected |
| **T** | look straight down from above |
| **M** | show or hide markers (the spawn, the van's spot and the others are markers) |

**Edit > Render Window Hotkeys** lists every key as your CK has them; the CK wiki has them too ([Creation Kit Keyboard Mapping](https://ck.uesp.net/wiki/Creation_Kit_Keyboard_Mapping)).

#### 4. Move, add and remove things

- **Select**: left-click a piece (it gets a red and white outline). Ctrl+click adds more.
- **Move**: drag a selected piece with the left button; it slides along the ground plane. Hold **Z** while dragging to move it up and down only, **X** or **Y** to keep to that axis.
- **Turn**: drag with the **right** button: it turns about its vertical axis.
- **Drop onto what's below**: **F** lets it fall onto the ground or the object under it.
- **Exact numbers**: **double-click** a piece. The Reference window's **3D Data** tab has its position (x, y, z) and rotation (degrees) to type in, and **Scale**. Click **OK**.
- **Add a piece**: in the **Object Window**, type part of the name into **Filter** (`SFarmShed`, `ShackWall`, `CommonShelf`; leave the category on `*All`), then drag the row into the Render Window. It lands under the cursor; then move it as above. Copy one already placed with **Ctrl+C**, **Ctrl+V** (the copy lands on top of it, drag it away). A new piece gets a layout name from export (`PerkeleRimGarage`, its base's editor id and a number); to choose one, set its **Reference Editor ID** in its Reference window. The garage board shows in the CK as a plain war map, and the Satsuma bay's signs as heading markers (press **M** to see them): their bases are PerkeleRim.esp's own. Move them like any piece; export keeps their own base.
- **Remove a layout piece**: select it and press **Delete**. Pieces with a fixed `id` in the layout (the spawn, the van's spot, the wake spot, the Satsuma bay marker and the garage board: the plugin and old saves look them up by it) can be moved but not removed: export keeps them and says so. The shelf spots MSC stocks are a list in the layout's order, so removing one takes a store item off the shelves.
- **Remove a vanilla thing in the way** (a boulder, a bush, a fence): **never Delete it**. Double-click it, tick **Initially Disabled**, **OK**. Export records it as one of Skyrim's references the layout turns off.
- **Undo**: **Ctrl+Z** (a few steps; save often instead).
- Leave the landscape alone (**Landscape Editing** in the toolbar): export takes only objects. Moving vanilla things by accident shows up in export as a warning; undo them or close without saving.

Pieces from vanilla's interior sets (`ShackWall`, `CommonShelf`, `RTDockRamp`) snap together: the toolbar's **Snap to Grid** and **Snap to Angle** buttons (with values in **File > Preferences > Movement**) help lining walls up, `64` and `15` degrees are good values.

#### 5. Save

**File > Save** (Ctrl+S). It writes `PerkeleRimLayout.esp` in the `Data` folder. The CK can stay open while you `read` and `export` (and save and export again as often as you like), but quit it (**File > Exit**) before `layout-preview.ps1` or anything else that starts the game: that's a test session.

#### 6. Export, build, preview

```powershell
scripts/layout.ps1 read          # what the CK saved: every piece, its base, position and rotation, and warnings
scripts/layout.ps1 export        # write it into the layout file (tools/esp-gen/layout/garage.json); lists what changed
git diff                         # one line per piece: only what you moved shows
scripts/layout-preview.ps1       # build PerkeleRim.esp from the layout and take pictures of the garage in a test session
```

`export` writes what it can and lists the rest as `warning:` lines (`layout.ps1` then ends with exit code 3): a piece whose base isn't from Skyrim.esm (esp-gen builds only from it, so a base you edited in the CK into a new form, or one from Update.esm, stays out), a vanilla reference moved instead of disabled, a layout piece ticked Initially Disabled (delete it instead), and changes to a piece's Persistent flag or a light's radius (edit those in the layout file). Pieces you add get their layout name at the first export and keep it at the next ones (`PerkeleRimLayout.esp.names` beside the plugin remembers it until the next seed), so you can save and export as often as you like.

`layout-preview.ps1` runs `scenarios/layout-preview.json` in a test session (see "Test sessions"; it closes nothing of yours, it waits for the games to be free): the garage from the front and the side, inside looking out and looking back, from above with the roof on and cut away, and from the pit under the van, into `out/<time>-layout-preview/`. Every camera works from the van's marker on the pit, so they follow the garage wherever it goes. `-Keep` leaves the session up to take more with `scripts/skytest.ps1 shot <name> -Camera 'orbit PerkeleRimGarageVanMarker yaw=90 distance=800'`.

The Satsuma's loose parts go onto shelf slots that `msc/src/Link/SatsumaBay.cs` (`Shelves`) measures from the bay marker, so esp-gen refuses a layout without a `CommonShelf01` where each of those shelves should be. `export` checks the same thing straight away: when you have moved a Satsuma shelf or the bay marker, it still writes the layout, then lists each shelf that no longer matches with where the nearest shelf now stands in the bay's frame, and `layout.ps1` ends with a warning (exit code 3). Either move the shelf back in the CK and export again, or, if the move was meant, put those numbers into `SatsumaBay.Shelves` (a code change: ask for it in the pull request if you don't edit C#) and run `scripts/test.ps1`. Other shelves and pieces can go anywhere.

When it looks right, commit the layout file. If the layout changed meanwhile from elsewhere (a pull, someone else's export), close the CK, export your own changes first, then `scripts/layout.ps1 seed -Force` before opening it again: seed refuses to overwrite a scratch plugin that differs from the layout, and a CK left open would save its old copy over the new one.

## 5. Debugging and inspection tools (optional)

- **Van NIF conversion** (`tools/convert-vehicle.ps1`, Blender, PyNifly, AssetStudioModCLI, texconv; see [tools/README.md](../tools/README.md)) writes the van as a NIF for NifSkope or Blender. Playing doesn't need it: the van comes from MSC's own model at runtime.

- **Voice picker** (`scripts/voice-picker.ps1`, see below) for choosing which of MSC's voice lines a feature plays.

- **VS Code** (`winget install --id Microsoft.VisualStudioCode -e`) with the **C/C++** extension (`ms-vscode.cpptools`). Debug the SKSE plugin by attaching to `SkyrimSE.exe` with the `cppvsdbg` debugger type and a Debug build (`scripts/build.ps1 -Target skse -Configuration Debug`, then deploy it). The `.pdb` is deployed next to the DLL.
- **Visual Studio Community 2022** is a reasonable upgrade later if you want a full IDE debugger. It isn't needed for anything here.
- **dnSpyEx** (<https://github.com/dnSpyEx/dnSpy/releases>) to read My Summer Car's `Assembly-CSharp.dll` and MSCLoader. Use it for reading only: never commit decompiled game code.
- **Developer Toolset** (an MSCLoader mod on Nexus Mods) is the in-game object inspector for My Summer Car. It browses the scene hierarchy and components, and views and edits **PlayMaker FSM** states, variables and events, which is where most of My Summer Car's game logic lives. Generic Unity inspectors such as UnityExplorer need BepInEx or MelonLoader rather than MSCLoader, so they're not the default here.

### Voice picker

PerkeleRim plays MSC's own voice clips from the player's install, so a feature that needs a line asks which one by name. `scripts/voice-picker.ps1` builds a local page for picking them by ear:

```powershell
pwsh -NoProfile -File scripts/voice-picker.ps1                      # export the clips and open the page
pwsh -NoProfile -File scripts/voice-picker.ps1 -Transcribe          # also run Whisper (Finnish text + English translation), searchable
pwsh -NoProfile -File scripts/voice-picker.ps1 -Transcribe -Groups Hangover,Drunk   # only some groups
```

It reads `<MscPath>\mysummercar_Data` offline (MSC doesn't run) with `tools/voice-picker/` (VoiceExport, on the AssetStudioMod libraries `tools/setup.ps1` downloads) and writes everything to `tools/out/voices/` (gitignored, never commit it): the clips as Ogg Opus (about 80 MB; WAV without ffmpeg, `winget install Gyan.FFmpeg`), `index.json` and `index.html`. The first run takes a few minutes, a rerun seconds. Clips over 60 s (music, radio, the drunk monologues) are listed without audio; `-MaxSeconds 0` exports them too.

The page groups the clips the way MSC does: MSC plays its voices through **MasterAudio**, a scene object whose children are sound groups (`Hangover` with 7 lines, `Swearing` 16, `Drunk`, `Fuck`, `Shit`, `Yes`, `PlayerMisc`, the NPCs' `Teimo`, `Fleetari`, `Suski`...) and whose children are the group's variations. A line's number is its variation's place in the group, so `Hangover #3 (hangover03)` is unambiguous; in code, the clip name (`hangover03`) is what `Resources.FindObjectsOfTypeAll<AudioClip>()` finds and the variation name is the MasterAudio child's (`msc/src/Game/PlayerVoice.cs` looks up both). Clips no MasterAudio group plays follow, under the scene object playing them (`scene: YARD`) or `(no AudioSource)` (PlayMaker and soundbanks play those, e.g. `Human_Perkele`).

Search matches group, clip and variation names, the scene paths and the transcripts. **copy** puts a line's reference on the clipboard, **pick** collects lines for **Copy picked** at the bottom. Keys: `/` search, `↓`/`↑` or `j`/`k` move, `Space` play, `c` copy, `p` pick, `Esc` stop. Picks are kept in that browser.

`-Transcribe` needs `uv` and an NVIDIA GPU: `tools/voice-picker/transcribe.py` runs faster-whisper large-v3 (about 3 GB, downloaded once into the Hugging Face cache, int8 so it fits next to a running game) for the Finnish text and again for an English translation: all 1,666 clips take about 45 minutes on an RTX 4070 (`-Groups` does a few in seconds). It skips clips it has, so reruns are cheap. The text is a guess; listen before you pick.

Agents: when a feature needs particular MSC lines, ask the user to pick them with this page and paste the references back, rather than guessing from clip names.

## Branches and releases

From 0.1.1 on there are two long-lived branches:

- **`main`** is the development version. Features and fixes for the next release go there through pull requests.
- **`production`** is what players get. A release is `main` merged into `production`, and release tags (`v0.1.1`, `v0.2.0`, ...) exist only on `production`, each on the commit its release zip is built from.
- **Hotfixes** for players branch from `production` (`fix-<slug>`), go through a pull request into `production`, are tagged there, and `production` is then merged back into `main`.

CI builds every push to either branch and every pull request. Merge pull requests into `production` with a merge commit, never squash, so `main` and `production` keep a shared history and the merge back stays small.

Repository rulesets (Settings > Rules > Rulesets) hold both branches to this:

- **main and production:** changes go through a pull request (no approval needed), `build` and `protocol-tests-linux` must pass (the branch needn't be up to date with its base), and the branch can't be force-pushed or deleted. On a pull request that only touches `docs/` and Markdown files both checks skip, which counts as passed.
- **production:** merge commits only; squash and rebase are refused.
- **Release tags (`v*`):** only admins create them, and nobody moves or deletes one.

Repository admins can bypass all three, for an emergency.

### Cutting a release

The release zip is built on your PC, not in CI: `PerkeleRim.esp` is generated from your `Skyrim.esm`, and the My Summer Car mod compiles against MSCLoader, Unity and the game's DLLs, none of which can go on GitHub. CI's stub build (`-UseStubs`) leaves the mod's whole game layer out (`src/Game`), so its DLL loads but does nothing. The `release` workflow then checks the zip against the tag and finishes the draft release.

1. On `main`, through an ordinary pull request: set the version (`VERSION` in `skse/CMakeLists.txt`, `version-semver` in `skse/vcpkg.json` and `protocol/vcpkg.json`, `<Version>` in `msc/PerkeleRim.csproj`, and `Version` in `msc/src/PerkeleRimMod.cs`), and in `CHANGELOG.md` rename `## [Unreleased]` to `## [X.Y.Z] - YYYY-MM-DD` with a new empty `## [Unreleased]` above it. Merge it.
2. Open the release pull request from `main` into `production`, wait for CI, and merge it with a merge commit:

   ```bash
   gh pr create --base production --head main --title "Release X.Y.Z" --body "Release notes: CHANGELOG.md, X.Y.Z"
   gh pr merge --merge <number>
   ```

3. Tag the merge on `production` and push the tag:

   ```bash
   git fetch origin
   git switch production
   git merge --ff-only origin/production
   git tag -a vX.Y.Z -m "PerkeleRim X.Y.Z"
   git push origin vX.Y.Z
   ```

4. Build the zip from that clean checkout (no local changes: the MSC mod records the commit it's built from, and the workflow compares it with the tag's), then put it on a draft release:

   ```powershell
   scripts/build.ps1
   scripts/build-esp.ps1
   scripts/package.ps1
   scripts/release-check.ps1 -Zip tools/out/release/PerkeleRim-X.Y.Z.zip -Tag vX.Y.Z
   gh release create vX.Y.Z --draft --verify-tag --title "PerkeleRim X.Y.Z" tools/out/release/PerkeleRim-X.Y.Z.zip
   gh workflow run release.yml -f tag=vX.Y.Z
   ```

5. The `release` workflow (`.github/workflows/release.yml`, on GitHub's windows-latest, a few minutes):
   - downloads the zip from the draft and checks it against the tag (`scripts/release-check.ps1`): the zip's name and folder, the My Summer Car mod's version and the commit it was built from, and the launcher, `.bat` files, starter saves and `LICENSE` byte for byte. Any mismatch fails the run, and the draft stays as it is;
   - uploads the zip to VirusTotal and waits for the scan (`scripts/virustotal.ps1`; skipped with a warning without the `VT_API_KEY` secret);
   - writes `SHA256SUMS.txt` with the zip and every file in it, and the notes (`scripts/release-notes.ps1`): the version's `CHANGELOG.md` section, then "Check your download" with the SHA-256, what the workflow checked and the VirusTotal result;
   - puts the notes and `SHA256SUMS.txt` on the draft.

   Read the draft on the Releases page, check the VirusTotal line (a few heuristic hits on game-hooking DLLs and PowerShell launchers happen; the notes say so), and publish it. There is no build provenance attestation: GitHub didn't build the zip, so it can't vouch for it.

Once, before the first release: add the repository secret `VT_API_KEY` (Settings > Secrets and variables > Actions) with the API key of a free VirusTotal account (virustotal.com, your profile > API key). The free key allows 4 requests a minute and 500 a day, which a release needs a dozen of.

To try the workflow without releasing anything, run it by hand with **dry run** (Actions > release > Run workflow, or `gh workflow run release.yml -f tag=v0.1.1 -f dry_run=true`): it takes the zip of any release, published ones too, only warns where the checks fail, and keeps the zip, `SHA256SUMS.txt` and the notes as the run's artifact, without VirusTotal upload or touching the release. A pull request that changes the release workflow or its scripts does a dry run against the latest release by itself.

### Dev builds

Testers (Discord) play what's merged into `main` between releases from one rolling GitHub pre-release, tag `dev`. The maintainer publishes it from a clean `main` that matches `origin/main`:

```powershell
scripts/publish-dev.ps1 -DryRun   # build and package only, nothing uploaded
scripts/publish-dev.ps1
```

`scripts/publish-dev.ps1` refuses another branch, local changes or a `main` that isn't origin's (a dry run only warns), then:

- builds both sides and the ESP (`build.ps1 -Version`, `build-esp.ps1`) and packages `tools/out/release/PerkeleRim-dev-<yyyymmdd>-<commit>.zip` (`package.ps1`), with a `DEV BUILD.txt` at the top. The My Summer Car mod's version (in bug reports) is a pre-release of the next version, `0.2.0-dev.20261029+<commit>`: the next minor once `main`'s version has its release tag, `main`'s own version once the release pull request has bumped it;
- writes `SHA256SUMS.txt` and the notes (`release-notes.ps1 -DevCommit`): the commit and date, "untested dev build of main, may break saves", the `[Unreleased]` section of `CHANGELOG.md` and the zip's SHA-256;
- the first time, creates the `dev` pre-release at the commit (never marked latest, so the README's Download link and the `release` workflow keep pointing at the real release); after that, moves the `dev` tag to the commit, uploads the zip and `SHA256SUMS.txt`, updates the notes and deletes the older dev zip.

Nothing deploys into or starts the games. The `dev` tag isn't a release tag (`v*`): the release tag ruleset doesn't cover it, so it can be moved, and the `release` workflow and `release-check.ps1` refuse it. Because it moves, `git fetch --tags` can complain that it "would clobber existing tag"; `git tag -d dev` fixes that.

### A hotfix

1. Branch from `production`, fix it, and set the patch version and its `CHANGELOG.md` section (`## [X.Y.Z+1] - YYYY-MM-DD`) on the same branch:

   ```bash
   git fetch origin
   git switch -c fix-<slug> origin/production
   ```

2. Push it and open the pull request into `production`; once CI is green, merge it with a merge commit:

   ```bash
   git push -u origin fix-<slug>
   gh pr create --base production --title "Fix: <what>"
   gh pr merge --merge <number>
   ```

3. Tag it on `production` and release it, as steps 3 to 6 of a release.
4. Merge `production` back into `main`, through a pull request so CI checks the result:

   ```bash
   git switch -c merge-production-vX.Y.Z origin/main
   git merge --no-ff origin/production -m "Merge production (vX.Y.Z) into main"
   git push -u origin merge-production-vX.Y.Z
   gh pr create --base main --title "Merge production (vX.Y.Z) into main"
   ```

   Keep `main`'s own version and `## [Unreleased]` section in the conflict, with the hotfix's changelog section below it. A hotfix should avoid changing the shared memory's layout; if it has to, it takes a `kProtocolVersion` above `main`'s, and `main` renumbers on the merge back.

Agents open feature pull requests against `main` and hotfix pull requests against `production`, and never create tags or releases: those are the maintainer's. The rolling `dev` pre-release is made only by `scripts/publish-dev.ps1`, when the maintainer runs it or explicitly tells an agent to (a `-DryRun` is always fine).

## How the builds work

### SKSE plugin (`skse/`)

- CMake + Ninja with the MSVC toolset, C++23, dependencies from vcpkg in manifest mode (`skse/vcpkg.json`, pinned by the baseline in `skse/vcpkg-configuration.json`), triplet `x64-windows-static-md`.
- **CommonLib:** [`alandtse/CommonLibSSE-NG`](https://github.com/alandtse/CommonLibSSE-NG), the `ng` branch, as a git submodule at `skse/extern/CommonLibSSE-NG`, pinned to a release tag (currently `v10.1.0`). Why this fork:
  - The original CharmedBaryon CommonLibSSE-NG, which started the "NG" single-DLL approach, stopped tracking new runtimes. It has no 1.7.x support.
  - alandtse's fork is the maintained continuation. It regularly merges powerof3's CommonLibSSE (the most actively reverse-engineered tree), already supports runtimes 1.7.99 and 1.7.104, and is what large current plugins build on.
  - It builds one DLL for SE, AE and VR, uses Address Library, integrates directly with CMake (`add_commonlibsse_plugin`), and publishes prebuilt bundles that CI uses to skip the long CommonLib compile.
  - Licence: GPL-3.0-or-later with a modding exception (`skse/extern/CommonLibSSE-NG/EXCEPTIONS.md`). Our own source stays MIT, which is GPL-compatible. A distributed plugin binary links CommonLib, so ship it with a link to this repo's source.
- To bump CommonLib: `git -C skse/extern/CommonLibSSE-NG fetch --tags && git -C skse/extern/CommonLibSSE-NG checkout <tag>`, copy its `vcpkg-configuration.json` baseline into `skse/vcpkg-configuration.json`, add any new dependencies from its `vcpkg.json` to `skse/vcpkg.json`, then rebuild.

### MSCLoader mod (`msc/`)

- SDK-style project targeting `net35` (what My Summer Car's Unity 5 Mono runs), built with `dotnet build`. The `Microsoft.NETFramework.ReferenceAssemblies` NuGet package supplies the .NET 3.5 reference assemblies, so no Visual Studio or targeting pack install is needed.
- `MSCLoader.dll` and `UnityEngine.dll` are referenced from `<MscPath>\mysummercar_Data\Managed` (read from `local.props` through `msc/Directory.Build.props`) and never copied to the output or committed.
- `msc/stubs/MSCLoader` is a compile-only stand-in for `MSCLoader.dll` with just the API surface the mod uses. Build with `-UseStubs` (or `-p:UseStubs=true`) to compile without a game install. CI does this. When the mod starts using more MSCLoader API, add matching declarations to the stub, copying names and signatures from the real MSCLoader.

### CI (`.github/workflows/build.yml`)

Runs on GitHub-hosted runners for every pull request and every push to `main` or `production`. A quick `ubuntu-latest` job runs `scripts/test.sh`. The `windows-latest` job uses the same `scripts/build.ps1` as local builds, caches vcpkg binaries, builds the C# mod against the stubs (the game's DLLs can't be redistributed), runs `scripts/test.ps1`, and uploads both DLLs as a build artifact, kept 7 days. The stub-built mod DLL is a compile check only: it has no game code, so don't install it.

Both jobs are required checks on `main` and `production`. A `changes` job looks at what a pull request touches first: if that's only `docs/` and Markdown files, both jobs skip, which GitHub counts as passed, so a docs-only PR merges at once. A newer push to the same branch cancels the run before it. The release workflow is under "Cutting a release".

## Troubleshooting

- **`... was unexpected at this time` when entering the developer shell:** a quote character in your `PATH` confuses `VsDevCmd.bat`. `scripts/build.ps1` strips quotes for its own process, but it's worth fixing the entry in System Properties > Environment Variables.
- **`MSCLoader.dll not found`:** MSCLoader isn't installed yet, or `MscPath` in `local.props` is wrong.
- **Skyrim crashes at start, or SKSE says the plugin is incompatible:** the game updated. Check the runtime version, then update SKSE and Address Library to match.
- **No prompt or hand on MSC's door handles and switches** (seen after a load until MSC's window had focus once, #988; not reproduced since): look in `output_log.txt` for `look-at:` lines (`msc/src/Game/LookAtProbe.cs`). MSC's window focus changes are logged, and when one of MSC's control surfaces (a `Use` FSM within 1 m) stays under the crosshair for a second with no prompt, one line per target gives what the look-at depends on: the FSM's state, `Camera.main`, the input shim's cursor, the keys MSC sees held, the cursor lock, the last focus change and how often Unity sends its mouse messages. A control that never has a prompt costs one such line. `scenarios/look-at.json` checks the hand on the van's driver door handle right after a session starts, after a load and with the van called, without ever focusing MSC; it passed every run in November 2026, also with MSC's window never focused at all (a session's MSC normally has the foreground for 3 to 4 s as it starts, since the app that starts it is in front).
