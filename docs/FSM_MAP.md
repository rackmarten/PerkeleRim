# My Summer Car: PlayMaker FSM map

Source: `PerkeleRim_fsm_GAME_index.txt` (6617 FSMs) and `PerkeleRim_fsm_GAME_detail.txt` (keywords: PLAYER, Drink, Piss, Urin, Crouch, Death, Drunk, Hunger, Thirst, Fatigue, Sleep, Mount, Seat, Drive). Game version global: `Version = 164`.

Conventions:
- Only things seen in the dumps are stated as fact. Guesses are marked `(unverified)`.
- "Global" means `FsmVariables.GlobalVariables`. "Local" means a variable on that FSM.
- Many FSMs on inactive objects dumped as "(actions failed: ...)": their states and transitions are known, their actions are not. Marked "no actions".
- Paths are `GameObject.Find` style. Objects that are inactive (for example `Systems/Death`) will not be found by `Find`; walk from the parent instead.
- Button names below are cInput action names (see the bindings table at the end). Reading uses `GetButtonDown` / `CInputGetButtonStates`.

## 1. Walking, running, crouch

| Thing | GameObject path | FSM | Notes |
|---|---|---|---|
| Crouch | `PLAYER` | `Crouch` | States: Wait key, Move down 1, Crouched 1, Move down 2, Crouched 2, Move up, Incar, Get out, Seated, Get out 2, In water, Exercise |
| Run / walk speed | `PLAYER` | `Running` | States: No run, Run |
| Apply speed to motor | `PLAYER` | `WalkSpeed` | One state, writes `{PlayerMovementSpeed}` into CharacterMotor max forward/sideways/backward speed every frame |
| Freeze player | `PLAYER` | `Stopping` | Move <-> Stop on global `PlayerStop` (property actions not readable) |
| Water | `PLAYER` | `Swim` | States: Walk, In water, Over water, Out water, Jump, Surfacing, Test drunk, Randomize, Reset, State 1 |
| Cursor / menu / car state | `PLAYER` | `Update Cursor` | Events CARENTER, CAREXIT, MENU, SLEEP, WAKE |
| Reach left (lean) | `PLAYER` | `Reach` | `ReachLeft` button, tilts Pivot 0 to 40 degrees |
| Hand actions | `PLAYER/Pivot/AnimPivot/Camera/FPSCamera` | `PlayerFunctions` | Finger, fist, push, hitchhike thumb, smoking, watch |

### Crouch (`PLAYER :: Crouch`, key `Crouch` = C)
- Verified in game (2026-10-04, scripted C presses while MSC was unfocused): `Wait key` -> `Crouched 1` -> `Crouched 2` -> `Move up` -> `Wait key`. Three positions: standing, crouch, prone.
- `Wait key` (standing). `GetButtonDown(Crouch)` -> FINISHED -> `Move down 1` -> `Crouched 1` (camera y 0.85).
- Press `Crouch` again in `Crouched 1` -> `Move down 2` -> `Crouched 2` (camera y 0.3). Press again -> `Move up` -> `Wait key`.
- `Jump` in `Crouched 1` -> `Move up`. `Jump` in `Crouched 2` -> `Exercise` (PlayerWeight -0.002, PlayerFatigue +0.05, once) -> `Move up`.
- Local vars: `CamPosStanding=1.4`, `CamPosCrouched1=0.85`, `CamPosCrouched2=0.3`, `CrouchSpeed=1`, `PositionCar=0.6`, bools `PlayerInCar`, `PlayerInWater`.
- While in `Crouched 1/2`, `SetFloatValue(PlayerMovementSpeed = CrouchSpeed)` runs every frame.
- Read: `ActiveStateName` of this FSM (`Wait key` = standing, `Crouched 1`, `Crouched 2`). Camera local y of `FPSCamera` is the continuous value.
- Trigger: `SendEvent("FINISHED")` while in `Wait key` would skip the key check (unverified; transition is `FINISHED -> Move down 1`).
- `PlayerInCar` (local, on this FSM) is set by vehicle and proximity triggers: `SetFsmBool(PLAYER, Crouch, PlayerInCar)`. `PlayerInWater` is set by `Swim`. Both force the `Incar` / `In water` states. `PlayerSeated` (global) or `PlayerComputer` forces `Seated`.
- Sits/chairs: `.../CrouchTrigger :: PlayerTrigger` objects (cottage chair, pub chair `STORE/LOD/GFX_Pub/chair_pub 2/CrouchTrigger`, `CABIN/Cabin/Ventti/Chair/CrouchTrigger`, `MAP/BusStop/CrouchTrigger`) set global `PlayerSeated` true on trigger enter and false on exit.

### Run / walk speed (`PLAYER :: Running`, key `Run` = LeftShift)
- `No run`, re-evaluated every 1 s: `MoveSpeed = clamp((280 - PlayerWeight) / 100, 0.9, 2)`, then `PlayerMovementSpeed = MoveSpeed`.
- `GetButtonDown(Run)` -> `Run`: `PlayerMovementSpeed = MoveSpeed * 1.75` (an earlier `MoveSpeed + 1.5` write is overwritten, same state).
- `Run` per second costs: `PlayerThirst += PlayerWeight/400` (local `ThristRate`), `PlayerFatigue += 0.02`, `PlayerDirtiness += 0.16`.
- `Run` exits to `No run` on button release, or if `PlayerMovementSpeed < 1.3`.
- Dump values at capture: `PlayerMovementSpeed = 2`, `PlayerWeight = 78.98`. Run speed at that weight is about 3.5 (derived).
- Read: global `PlayerMovementSpeed` (Float). `Running` active state `Run` = sprinting (unless crouch overrides the speed).
- Related: `PlayerFunctions.PlayerSpeed` (local Float, km/h) is written by vehicle triggers while driving; `Update Cursor :: Loop` resets it to 0.
- `PLAYER :: SpeedStress`: `Rate = clamp((PlayerSpeed - 120)/100, 0, 11)`; while enabled, `PlayerStress` and `PlayerFatigue` each decrease by `Rate` per second. Enabled by `Crouch :: Incar`.

### Swim (`PLAYER :: Swim`)
- Walk -> Over water (raycast hits `LAKEBED`) -> Jump when world y < -5.85 (`Swimming` object activated, `Crouch.PlayerInWater = true`).
- In water: `PlayerDirtiness -4/s`, `PlayerHunger +0.2` and `PlayerFatigue +0.3` (per frame, not per second, as dumped), `Wait 30 s -> DIE`. Leaving the water (y > -5.5) resets.
- `Test drunk`: if `PlayerDrunk > 2.5`, `Randomize` gives 5% DIE per pass. DIE sets `Activate Dead Body.Drown = true` and activates `Death`.

## 2. Drinking

| Item | Value |
|---|---|
| GameObject | `PLAYER/Pivot/AnimPivot/Camera/FPSCamera/FPSCamera/Drink` |
| FSM | `Drink` (idle state `State 4`) |
| Global flag | `PlayerDrinkOn` (Bool) true during any drink animation; `PlayerHandLeft` also true |
| Global events | `DRINKBEER` -> `Activate`, `DRINKVIINA` -> `Activate 1` (global transitions, work from any state) |
| Other events (idle `State 4` only) | `DRINKSHOT`, `DRINKJUICE`, `DRINKKILJU`, `DRINKMILK`, `DRINKCOFFEE`, `DRINKJAILMILK`, `DRINKCOFFEEGRAN`, `DRINKSPIRIT`, `DRINKCOFFEEHOME`, `MOSQUITO` |

States and per-second effects (applied `perSecond` while the state runs, so total depends on animation length, which is not in the dump):

| Event | State | Alcohol (`PlayerDrunkAdjusted`/s) | Urine/s | Thirst/s | Hunger/s | Other |
|---|---|---|---|---|---|---|
| DRINKBEER | Activate | +0.02 | +1.3 | -5.3 | -0.7 | Weight +0.0184, then stress -3, bottle thrown, Burb |
| DRINKVIINA (booze bottle) | Activate 1 | +0.45 | +2.2 | -5.3 | -0.7 | Weight +0.128, stress -180, event PARTY_TIME |
| DRINKSHOT | Activate 2 | +0.45 | +1.5 | -4 | -0.5 | Weight +0.0128, stress -40 |
| DRINKSPIRIT | Activate 8 | +1.1 | +2.2 | -5.3 | -0.9 | Weight +0.64, stress -180, 20% BLIND -> `METHANOL` event |
| DRINKKILJU | Kilju -> Calc | `+KiljuAlc` (local, x2) | +7 | -12 | -2.5 | Weight +0.07, event YEAST_FEST |
| DRINKMILK | Activate 3 | none | +1.5 | -4 | -4 | Weight +0.09 |
| DRINKJAILMILK | Activate 6 | none | +1.2 | -60 | -0.2 | Weight +0.018 |
| DRINKJUICE | Juice | none | +2 | +1 | -3 | Weight +0.0686 |
| DRINKCOFFEE | Activate 5 | none | +2 | -1 | -1 | Fatigue -6/s, FatigueRate +0.03/s, stress -1.5 |
| DRINKCOFFEEGRAN | Activate 7 | none | +0.65 | -0.3 | -0.3 | Fatigue -2/s, FatigueRate +0.01/s, stress -1.5 |
| DRINKCOFFEEHOME | HomeCoffee | none | scaled by locals `CoffeeHomeCoffee/CoffeeHomeCaffeine` | | | Formula in states |
| MOSQUITO (spray) | Activate 4 / State 1 | none | | | | Adds to `Mosquito/Move.PlayerMosquitoShield` |

(Thirst "-5.3/s" means thirst value goes down, that is the player gets less thirsty. Urine goes up.)

Drunk level computation, `PLAYER/.../FPSCamera/FPSCamera :: Drunk Mode`:
- `PlayerDrunk = PlayerDrunkAdjusted / (PlayerWeight / 83)`, clamped 0..8. `PlayerDrunkAdjusted` also clamped 0..8.
- Each `Update drunk` pass subtracts `Metabolism = 0.0053` from `PlayerDrunkAdjusted` (pass spacing is two 2 s eases, about 4 s, from `UpdateTime = 2`; unverified timing).
- Camera wobble amplitude per axis: X = 8 * PlayerDrunk, Y = 16 * PlayerDrunk, Z = 13 * PlayerDrunk (degrees, eased random target).
- Records `Statistics/Data.MaximumAlcohol`. Global event `WAKEUP` restarts it.
- Hangover (`.../FPSCamera/FPSCamera :: Hangover`): when `PlayerSleeps` true, strength `PlayerDrunk/200`, time `PlayerDrunk*1000`, camera shake, adds small hunger and stress. Saves `HangoverStrenght` and `HangoverLeft`.
- Other drunk uses: `Swim` (above), `SpeakDatabase :: Speech` compares `PlayerDrunk` with 1.5.

Triggers:
- The drink events are sent by item FSMs (`beer case(itemx) :: Use`, `booze :: Use`, `spirit(Clone) :: Use`, `.../KiljuBuyer/CanTrigger :: PlayerDrink`, granny `DrinkCoffee :: Use`). Those item FSMs dumped with "no actions", so the key that triggers them is not visible. `Use` (F) is the likely key (unverified; seen on door and pickup FSMs elsewhere).
- Mod trigger: `Drink` FSM `.SendEvent("DRINKBEER")` (global transition). For the others, send the event while the FSM is in `State 4`. This skips the item and does not consume a bottle (unverified in practice, derived from transitions).
- Read: `PlayerDrinkOn`, `PlayerDrunk`, `PlayerDrunkAdjusted`, `Drink` active state.
- Finished drink: the drinking animation state hands over to the throw: `Drink anim` → `Throw bottle` → `Burb` (beer), `Drink anim 1` → `Throw bottle 1` → `Check day` (booze), `Drink anim 2` → `Throw glass` (shot), `Drink anim 3` → `Throw milk`, `Drink anim 5` → `Throw glass 2` (coffee), `Drink anim 8` → `Throw bottle 2` (spirit), `Kilju` → `Calc`, `Juice` → `Burb`; all end in `State 4`. A new `DRINKBEER`/`DRINKVIINA` (global transitions) cuts a drink short. PerkeleRim heals on these transitions (`ConsumeWatch`).

## 3. Pissing

| Item | Value |
|---|---|
| Main FSM | `PLAYER/Pivot/AnimPivot/Camera/FPSCamera/Piss` :: `Logic` (global transition `WAKEUP -> Start urinate`) |
| Helper | same object, `DrinkPiss` (enabled during the stream) |
| Stream object | child `Fluid` of the Piss object (GameObject variable `Fluid`), sound child `PeeSound` |
| Fluid collider FSM | `PLAYER/Pivot/AnimPivot/Camera/FPSCamera/Piss/Fluid/FluidTrigger :: Pouring` (no actions, object inactive) |
| World reaction | `YARD/PissAreas :: Logic` (index only), receives `PISS` events and `PissRate` additions |
| Input | cInput `Urinate` = P |
| Globals | `PlayerUrine` (Float), `PlayerDirtiness`, `PlayerCurrentVehicle` (must be empty), `PlayerSeated`/`PlayerComputer` (block) |

State flow (`Logic`):
1. `Start urinate`: Fluid off. `PlayerSeated` or `PlayerComputer` true -> `Seated` (waits until both false). `GetButtonDown(Urinate)` -> `Check car`.
2. `Check car`: `PlayerCurrentVehicle == ""` -> `State 2`, else back to `Start urinate`.
3. `State 2`: reads `Rain/RoofCheck.RoofCheck` (local `Inside`). Not inside -> `Full power`. Inside -> `State 5`: distance to closest `PissAreas` child < 20 -> `State 3` (sends `PISS`) -> `Full power`; otherwise `Full power`. (So roofed peeing is allowed; the area check only adds the `PISS` event.)
4. `Full power`: enables `DrinkPiss`, activates `Fluid` and `PeeSound`, `Emission = 400`. Every frame: `FluidRate = PlayerUrine * 10`, `EmptyRate = FluidRate / 90`, `PlayerUrine -= EmptyRate` per second, and the same amount added to `PissAreas/Logic.PissRate`. A `SetProperty` (target hidden in the dump) uses it, likely emission rate on the particle system (unverified). No button check here: when `PlayerUrine < 15` -> `Pump`.
5. `Pump`: `PlayerUrine -= 1/s`. `Urinate` pressed again -> `State 4`. `PlayerUrine <= 0` -> `State 1`.
6. `State 4`: `Emission -= 1` per frame, `EmptyRate = Emission/130`, urine drains by `EmptyRate`. Button released, or `Emission <= 10` -> back to `Pump`. `PlayerUrine <= 0` -> `State 1`.
7. `State 1` (end): sends `STOP`, hides `Fluid`, `Radiator1/2` GUI objects, `PlayerDirtiness += 5`, back to `Start urinate`.

Other facts:
- `DrinkPiss`: if `FPSCamera` local x rotation > 276 (looking up) -> `State 2`: `PlayerThirst -= 3/s` and event `ULTIMATE_SURVIVOR`.
- `Pouring` states: Radiator (coolant cap triggers `CapTrigger_Coolant1/2`), Check heat/Steam urine (`StoveTrigger`), `FACE` (State 1), `TV` -> `DEATH` -> `State 14` (`ElectricShockPoint`). Peeing on the sauna stove or TV is a death path (actions not readable).
- Arc tracing: the `Fluid` object is the emitter (path above). Its particle component type is not in the dump (unverified). For an arc, read `Fluid` transform each frame while `Logic` is in `Full power`/`State 4`/`Pump`, or use `Emission` (local float, 400 at start).
- Mod trigger: `Logic.SendEvent("FINISHED")` in `Start urinate` jumps to `Check car` without the key (unverified, derived from transitions). Detect stream: `Logic.ActiveStateName` in {`Full power`, `Pump`, `State 4`} or `Fluid` active.

## 4. Vehicle enter and exit

Entering is by the `DrivingMode` cInput action (Return), not `Use`. The player walks into a trigger zone, a prompt shows (global `GUIinteraction` = "ENTER DRIVING MODE" or "ENTER PASSENGER MODE", `GUIdrive`/`GUIpassenger` true), then `GetButtonDown(DrivingMode)` -> `Key DOWN`.

Per-vehicle driving trigger (FSM `PlayerTrigger` on the `DriveTrigger` object):

| Vehicle | GameObject path (FSM `PlayerTrigger`) | `PlayerCurrentVehicle` | Mode |
|---|---|---|---|
| Satsuma | `SATSUMA(557kg, 248)/PlayerTrigger/DriveTrigger` | `Satsuma` | driving |
| Van (Hayosiko) | `HAYOSIKO(1500kg, 250)/LOD/PlayerTrigger/DriveTrigger` | `Hayosiko` | driving |
| Truck (Gifu) | `GIFU(750/450psi)/LOD/PlayerTrigger/DriveTrigger` | `Gifu` | driving |
| Tractor (Kekmet) | `KEKMET(350-400psi)/LOD/PlayerTrigger/DriveTrigger` | `Kekmet` | driving |
| Moped (Jonnez) | `JONNEZ ES(Clone)/LOD/PlayerTrigger/DriveTrigger` | `Jonnez` | driving |
| Ferndale | `FERNDALE(1630kg)/LOD/PlayerTrigger/DriveTrigger` | `Ferndale` | driving |
| Ruscko | `RCO_RUSCKO12(270)/LOD/PlayerTrigger/DriveTrigger` | `Ruscko` | driving |
| Boat | `BOAT/GFX/Triggers/DriveTrigger` | `Boat` | driving |
| Combine | `COMBINE(350-400psi)/LOD/PlayerTrigger/DriveTrigger` | index only, string not seen | driving (unverified) |
| Fittan (rally) | `TRAFFIC/VehiclesDirtRoad/Rally/FITTAN/PlayerTrigger/DriveTrigger` | `Fittan` | passenger |
| Bus | `NPC_CARS/BusSpawnLoppe/BUS/LOD/PlayerTrigger/DriveTrigger` | `Bus` | passenger |
| Taxi (Kuski) | `NPC_CARS/KUSKI/PlayerTrigger/DriveTrigger` | `EDM` | passenger |
| Kylajani | `NPC_CARS/Amikset/KYLAJANI/LOD/PlayerFunctions/PlayerTrigger/DriveTrigger` | index only | passenger (unverified) |

The moped is a narrow four-wheeler (`Wheels/Moped_wheelFL/FR/RL/RR`) that MSC balances by moving its `CoG` object (CarDynamics copies it onto the body every physics step), dumped live: `LOD/PlayerTrigger :: PlayerTrigger` holds it at y 0.2 every frame while nobody sits on it and drops it to -0.1 when the player gets on; `LOD/Simulation/Tipping :: Tipping1` turns the `Wheels` object level (world z 0) every frame while its speedometer reads above 2 (unit unverified), and past 40 degrees of roll tips over (CoG 0.2, `Brake`), getting up below 0.5 (CoG -0.1, swears); `Tipping2` raises it to 0.4 above 4 m/s forward; `Kickstand :: Use` shifts it x -0.01 on the stand. `Starter :: Starter` stalls the engine when its RPM falls to 50.

Common state flow (Satsuma shown, others similar; the index lists the same state names: Wait for player, Press return, Player in car, Create player, Check speed, Passout, Reset view, plus Seatbelt/Death/Speed in some):
- `Wait for player`: sends `DRIVEOFF`, `Entering = false`. Player enters trigger -> `Press return` (prompt, `Entering = true`).
- `Key DOWN` -> `Check seat` (Satsuma: needs seat part installed via `db_Required1 = Seat_Driver` or `db_Required2 = Bucket Seat Driver`, else back to `Wait for player`) -> `Regular seat` / `Racing seat` -> `Reset view` (sends `DRIVE`) -> `Player in car`.
- `Player in car` (seated): `PlayerStop = true`, `PlayerCurrentVehicle` = name above, `VehicleSpawn` = car object, `PlayerFunctions.PlayerSpeed` = speed in km/h every frame, enables FSMs `BeeDeath`, `HeadForce`, `GearIndicator`, `Clutch`, `ButtonShifter` (if `OptionsShifterButton`), pedal `Angle` FSMs, ForceFeedback if `OptionsFFB`. Activates `GUIGearObject`.
- Exit: `DrivingMode` again -> `Seatbelt` (Satsuma: if belt buckled, `Use.IsBuckled`/`Locked` -> stay seated) -> `Check speed` (all velocity axes must be <= `MinimumRequiredVelocity = 0.15`, else stay) -> `In car` -> `Create player`: `PlayerCurrentVehicle = ""`, `PlayerStop = false`, player unparented, back to `Wait for player`.
- `PASSOUT` (global event) -> `Create player 2` (Satsuma) / `Passout` (others): forces exit, clears `PlayerCurrentVehicle`, `PlayerStop = false`. Fittan also has global `DRUNKSPAWN -> Reset`.
- Satsuma `SATSUMA(557kg, 248)/PlayerTrigger :: PlayerTrigger` (separate FSM, states Wait for player, Press return, Player reset) sets `Crouch.PlayerInCar` true while the player is within ~3 m of the car and false otherwise. Gifu, Fittan have equivalents. So `Crouch.PlayerInCar` is a proximity flag as well as a car flag (as dumped).
- Fittan passenger extras while seated: `Hitchhike` (O) lift, `Swear` (N), `Finger` (M), `Drunk` (K) set Fittan `Throttle.SpeedMin/SpeedMax` (driver speed requests).

Read:
- In a vehicle: `PlayerStop == true` AND `PlayerCurrentVehicle != ""`. `PlayerCurrentVehicle` is the best single discriminator.
- `GUIdrive` / `GUIpassenger` = prompt shown, not yet inside.
- Speed: global `SpeedKMH` (Float) and `CarVelocity` (Vector3) exist; the writers were not in the dump (see gaps).
- `PlayerCarControl`, `PlayerVanControl`, `PlayerMuscleControl` (Bool) exist as globals. No FSM in the detail dump sets or reads them. Do not rely on them until re-dumped.
- Mod trigger: `DriveTrigger/PlayerTrigger.SendEvent("Key DOWN")` while in `Press return` enters (player must be inside the trigger); while `Player in car` it starts exit. Unverified in practice.

## 5. Player death

| Item | Value |
|---|---|
| GameObject | `Systems/Death` (inactive until a death; use `GameObject.Find("Systems").transform.Find("Death")`) |
| FSM | `Activate Dead Body` (start state `Permadeath 2`; no actions readable because inactive) |
| Player-side forwarder | `PLAYER/Pivot/AnimPivot/Camera/FPSCamera/FPSCamera :: Death`: global event `DEATH` -> `State 1` sends `GLOBALEVENT`, sets `Activate Dead Body.Crash = true`, activates `Death` |
| Menu/stats | `Systems/Death/GameOverScreen/Orbituary/...` (Data FSMs, no actions), `Systems/Death/PlayerBlood :: Expand/Rot` |
| Globals | `PlayerPermaDeath` (Bool, saved), `OptionsPermaDeath` (Bool, option), `DeathPhysicsForce` (300), `VehicleDeadBody` (GameObject) |

How the game triggers death: set a Bool on `Activate Dead Body`, then `ActivateGameObject(Death)`. Bool variables on the FSM: Burn, Crash, DriveBee, Drown, DrunkAxe, Electrocute, Fatigue, Gasolinefire, Hunger, InJail, Lightning, Murder, PhoneThunder, PissTV, Rally, RunOver, RunOverDrag, RunOverRally, Sewage, Stabbing, Stress, Thirst, Train, Urine, Wasp.

Seen writers:

| Cause | Who sets it | Condition |
|---|---|---|
| Thirst | `Database/PlayerDatabase :: Simulation` `State 6` | `PlayerThirst >= 200` at a 45 s tick (value reset to 0 first) |
| Hunger | `Simulation` `State 7` | `PlayerHunger >= 200` |
| Urine | `Simulation` `State 9` | `PlayerUrine >= 200` |
| Stress | `Simulation` `State 10` | `PlayerStress >= 200` and stays >= 200 for 1 s (`State 1` waits, aborts if it drops) |
| Burn | `Simulation`, event `BURN` | sender not seen |
| Drown | `PLAYER :: Swim` `State 1` | 30 s in water, or 5% per pass when `PlayerDrunk > 2.5` |
| Wasp | `.../FPSCamera/FPSCamera :: Blindness` `State 11` | `MaxAllergy > 100` after a sting |
| Train | `TRAIN/SpawnEast/TRAIN :: Player` | hit by train |
| Sewage | `JOBS/HouseShit1..5/WasteWell_2000litre/Shit/PlayerShitTrigger :: Death` | falls in septic well |
| Crash | `FPSCamera :: Death` via global `DEATH` | sent by vehicle/other FSMs; Jonnez `DriverHeadPivot :: Death` also sends `DEATH` when the head joint is gone. Vehicle `Death` states in the DriveTrigger FSMs exist (no `Death` writer seen) |
| PissTV | `Piss/Fluid/FluidTrigger :: Pouring` -> `State 14` | peeing on the TV shock point (no actions) |

- All stat deaths in `Simulation` are skipped when `OptionsPermaDeath` is false (the `Test Godmode` state routes to a clamp-only loop instead). Name suggests "godmode" but the bool is `OptionsPermaDeath` (as dumped).
- `Activate Dead Body` state graph (no actions): `Permadeath 2` (events DELETE/SAVE) -> `State 3` which fans out by event (BLOOD, RUNOVER, PHONE, SEWAGE, TRAIN, MURDER, LIGHTNING, FATIGUE, HUNGER, URINE, THIRST, STRESS, GASOLINEFIRE, FIRE, AXE, WASP, ELECTROCUTE, DRIVEBEE, RUNOVERRALLY, DRAG, TV, DROWN, INJAIL, STABBING). The Bool-to-event mapping is not readable (unverified). `State 1` -> `State 14` picks a vehicle death by event SATSUMA/HAYOSIKO/KEKMET/FERNDALE/GIFU/FITTAN/JONNEZ/RUSCKO/EDM (probably from `PlayerCurrentVehicle`, unverified). Then Car deathbody/Bloody death/Die 2/Die 3 -> `Sickness 2` -> `Take photo` -> `Save all` -> `Load menu`; with permadeath: `Delete saves` -> `Newspaper` -> `Orbituary`.
- `Activate Dead Body` `State 3` (dumped 2026-10-16) closes the options menus and destroys `PLAYER`'s `FPSInputController`, `CharacterMotor` and `CharacterController` before it fans out by cause, all in the first frame `Systems/Death` is active. Switching it off afterwards is too late. The need death states in `Simulation` (`State 6` thirst, `State 7` hunger, `State 9` urine, `State 10` stress, `Burn`) set the need to 0, set the cause, activate `Systems/Death` and have no transition out.
- Read: `Systems/Death` active; `Activate Dead Body` active state; `PlayerPermaDeath`.
- Mod trigger: replicate the game: `FsmBool Crash`(or another) `.Value = true` then `SetActive(true)`. Or send global event `DEATH` (`PlayMakerFSM.BroadcastEvent("DEATH")`). Untested.

## 6. Needs and stats

Owner of the passive simulation: `Database/PlayerDatabase :: Simulation` (also `NameFix`). It is the only passive updater found.
- Tick: `SimulationRate = 45` s real time (local Float). Each tick adds: `PlayerThirst +1.83`, `PlayerHunger +1.42`, `PlayerUrine +0.24`, `PlayerDirtiness +0.27`, `PlayerStress += PlayerStressRate`, `PlayerFatigue += PlayerFatigueRate`.
- Rates decay each tick: `PlayerStressRate -0.004` (clamp 1.2..`MaxStressRate` 8.5), `PlayerFatigueRate -0.008` (clamp 0.98..`MaxFatigueRate` 8).
- Weight: `PlayerWeight -= PlayerWeight/820000` per second (local `PlayerEnergyRate`), clamp 55..350. New-game defaults: weight 79, stress rate 1.1, fatigue rate 0.98.
- Each tick then checks (when `OptionsPermaDeath` true): thirst, hunger, fatigue, urine, stress at 100 / 150 / 200 as below. `Safe clamp` limits all needs to 0..180 (and `PlayerBurns` to 0), cigarettes 0..20. `Loop` (permadeath off) clamps to about -50..201.
- Saves to `defaultES2File.txt`: PlayerDirtiness, PlayerDrunk (from `PlayerDrunkAdjusted`), Fatigue, Hunger, Money, NetIncome, Thirst, Urine, Fines, Stress, StressRate, FatigueRate, Weight, Cigarettes, PermaDeath, Tattoo.

| Need | Global | Rises | Falls | Thresholds |
|---|---|---|---|---|
| Thirst | `PlayerThirst` | tick +1.83; running +weight/400 per s; punching +0.35; sleep +fatigue/5; sauna | drinks (table in section 2); drinking own urine -3/s | HUD red above 100. 200 = death (`Thirst`) |
| Hunger | `PlayerHunger` | tick +1.42; swim +0.2; hangover +0.007; sleep +fatigue/5 | drinks (mostly small); food (`Use` FSMs, amounts not readable) | HUD red above 100. 200 = death (`Hunger`) |
| Urine | `PlayerUrine` | tick +0.24; drinks (+1 to +7 per s) | peeing | HUD red above 100. 200 = death (`Urine`). Pee needs `PlayerCurrentVehicle` empty |
| Fatigue | `PlayerFatigue` | tick +`PlayerFatigueRate` (0.98 to 8); running +0.02/s; swim +0.3; squat +0.05 | coffee (-6/s, -2/s granny); sleep sets 0; `SpeedStress` while driving fast | HUD red above 100. Above 150 activates `FatigueEyes` (`.../FPSCamera/FPSCamera/FatigueEyes`, eyes closing). `Death.Fatigue` exists but no writer seen. Can sleep only if fatigue >= 10 |
| Stress | `PlayerStress` | tick +`PlayerStressRate` (1.2 to 8.5); hangover +0.0014 | drinks (beer -3, shot -40, bottle -180); speech -0.5; sauna; driving over 120 km/h (`SpeedStress`) | Above 100: sends `SWEARING` events. At 200 for 1 s = death (`Stress`) |
| Dirtiness | `PlayerDirtiness` | tick +0.27; running +0.16/s; peeing +5 on end; sleep +10 | swimming -4/s; shower (`YARD/Building/BATHROOM/Shower/Shower :: Distance`, index only) | `PLAYER/Flies :: Dirtiness` compares at 30/60/90/120/150/180 with CLEAN transitions (fly counts, unverified). No death |
| Drunk | `PlayerDrunk` (derived), `PlayerDrunkAdjusted` (source) | drinks | -0.0053 per `Drunk Mode` pass; sleep subtracts fatigue/5 | 1.5 speech change, 2.5 drowning risk, max 8 |
| Weight | `PlayerWeight` | drinks | ongoing burn; squats | affects walk speed, drunk level, `HungerRate` |

Sleep (`.../LOD_bedroom1/Sleep/SleepTrigger :: Activate`, same FSM on `COTTAGE/LOD/Sleep/...`, `GIFU.../LOD/Sleep/...`, `RCO_RUSCKO12.../LOD/Sleep/...`, `CARPARTS/PartsCar/seat rear(Clone)/Sleep/...`, `ITEMS/sofa(itemx)/Sleep/...`):
- Prompt "SLEEP" (global `GUIinteraction`) within ray 2; `Use` key or left mouse -> `ACTIVATE`. Blocked if `PlayerSeated` or `PlayerCurrentVehicle` not empty (except in vehicles with a sleep trigger). Requires `PlayerFatigue >= 10` (`Check sleepy`).
- Sleep length by fatigue: < 20 = 2 h, < 40 = 4 h, < 60 = 6 h, < 80 = 8 h, otherwise 10 h (events 1 to 5 map to 2/4/6/8/10).
- `Calc rates`: `Rate = PlayerFatigue/5`; `PlayerDirtiness +10`, `PlayerDrunkAdjusted -Rate`, `PlayerHunger/Thirst/Urine +Rate`, `PlayerFatigue = 0`.
- Sets global `PlayerSleeps` true while asleep, `PlayerStop` true, sends `SLEEP`, later `WAKE`. Advances `GlobalDay` (wraps after 7 to 1).
- `Systems/PlayerWanted :: Activate` (arrest/jail) applies a similar reset: `Rate = Fatigue/4`, fatigue 0, drunk 0, dirtiness 5.

Time of day (dumped 2026-10-18, `dump MAP/SUN`): `MAP/SUN/Pivot/SUN :: Color` has a state per 2-hour block (`10-12`, `12-14`, ..., `22-00`, `00-02`, ... `08-10`; `Next day` after `22-00` adds 1 to `GlobalDay`, `Check day` wraps it after 7). Entering one sets `MAP/SUN/Pivot :: Rotation.Rotation` to the block's angle (`15 * startHour + 150` mod 360: 14-16 is 0, 18-20 is 60, 00-02 is 150), local `Time` to the start hour (24 for `00-02`), `GlobalHour` to `Time`, `GlobalTime`, sends `RESETCLOCK`, zeroes local `Minutes` and adds `MinutesAdd` 0.2 per second (a block lasts `Timescale` 600 s). `Rotation` (state `Rotate`) writes `Rotation` as the pivot's X angle and adds 0.5 every 5 s. `:: Clock` has a state per hour `1`..`24` (`24` is the hour after midnight; each sets `Hours`, `HoursS`, zeroes `Minutes` that grows 0.2 per second, `TimeScale` 300 s per hour); its `State 3` (global `WAKEUP`) jumps to the hour state of `Color.Time`. The Clock and the Color block drift apart (the display clock was an hour ahead of the sun's block after a restore); both are moved by the same hours. Putting the time back (SaveSync, RestLink): switch `Color` and `Clock` state, then write `Color.Minutes`, `Clock.Hours`, `Clock.Minutes`, `Rotation`.

Transient actions a load stops (dumped 2026-10-18; `PlayerFunctions` on the FPSCamera): `PlayerFunctions` states `Initiate` (idle), `On` (push stance, shows `Hand Push`, hand flags true every frame, `Off` plays `hand_push_off` then `Deactivate`), `Finger`, `Fist`, `Finger 2`/`Thumb Up`/`Finger 3` (thumb, objects `Lift`), `Anim on`/`Watch ON`/`Watch ON 2`/`Anim off` (`Watch`), `Activate` (cigarette, object `Smoking`, local `Smoking` true). `FPSCamera/FPSCamera/Drink :: Drink` idles in `State 4`, which also clears `PlayerDrinkOn`, `PlayerHandLeft` and hides the hand and bottle objects. `FPSCamera/FPSCamera :: CameraSettings` is the zoom: `State 1` idle, `Zoom in`/`Zoomed`, `Zoom out` back to `State 1`; `Zoom in 2`/`Zoomed in`/`Zoom out 2` the computer's. `Piss :: Logic` idles in `Start urinate` (which switches `Fluid` off); `Full power` enables `DrinkPiss`. Hand :: PickUp lets go on the global events `DROP_PART`/`DROP_TOOL`.

Smoking: `PlayerFunctions` `Smoking` key `I`, needs `PlayerCigarettes > 0` ("NO CIGARETTES" otherwise), blocked if `PlayerHelmet` or `PlayerHandRight`. Flow: `Initiate` (`GetButtonDown(Smoking)`) → `Check hand 2` → `Check tobacco` (`IntCompare PlayerCigarettes` with 0) → `Activate` (activates the `Smoking` object, local `Smoking = true`) or `No cigaretes`. Effects are in `.../FPSCamera/FPSCamera/Smoking :: Start/Hand` (actions not readable while inactive): `Reset` → `Anim 1` → `Wait player`, `SMOKE` puffs (`Double` → `Anim 2` → `Inhale` → `Anim 3` → `Outhale` → `Stop smoke`), `STOP` puts it out (`Put out` → `Dump cigarette 2`); the `Explosion?` states check for a gasoline nozzle nearby. `CANT_STOP_SMOKING_NOW` achievement fires when `PlayerStressRate` is near its 8.5 max.

Middle finger (dumped 2026-10-15): `PlayerFunctions` `Finger` key `M`. `Initiate` (`GetButtonDown(Finger)` → `MIDDLEFINGER`) → `Check hand 3` (back to `Initiate` if `PlayerHandLeft`) → `Finger` (shows `MiddleFinger`, `PlayerHandLeft = true`, a random `Fuck` sound and its line in `GUIsubtitle`, `middlefinger` animation) → `Fuck singer` (hand free again; near the singer, sometimes `FUCK` → `State 2`) → `Initiate`. `Finger 2`/`Thumb Up`/`Finger 3` are the hitchhike thumb (O), not the finger.

Watch (dumped 2026-10-15): `PlayerFunctions` `Watch` key `U`. `Initiate` (`GetButtonDown(Watch)` → `WATCH`) → `Check hand 6` (back to `Initiate` if `PlayerHandLeft`) → `Anim on` (shows `Watch`, `hand_watch_on`) → `Watch ON` (`BUTTON` → `Watch ON 2` if the key is still held, else after 0.5 s `BACK`) → `Watch ON 2` (held up while the key is pressed, `PlayerHandLeft = true` every frame) → `Anim off` (`PlayerHandLeft = false`, `hand_watch_off`) → `Close` (hides `Watch`) → `Initiate`. Only the key's press in `Initiate` starts it. PerkeleRim's guard (right click, `BlockButton`) holds U for the arm.

Eating: each food item's `Use` FSM (`pizza`, `macaron box`, `sausages`, `potato chips`, `pike`, `moosemeat`) goes `Wait button` / `Wait button 2` → `USE` → `Eat` / `Eat 2` → `FINISHED` → `Destroy` (`STOP` → back to waiting). A single sausage (`sausage0 :: Use`): `USE` → `State 2` → `1` → `Grilled` or `2` → `Fresh` → `Destroy`. Bottles (`booze`, `milk`, `spirit`) pass `Eat 2` too, then `Play anim` → `Check drink`, which sends the `Drink` FSM's event. The item FSMs' actions are not readable ("actions failed"), so the hunger each food takes off is unknown.

## 7. The player's voice (MasterAudio)

Dumped 2026-10-16 with the spike's `voices` (lists every group under `MasterAudio` with its variations and clips; `voices <word>` only matching groups and clips). The player's own sounds, by group (variation = clip unless noted):

- `Swearing` (16): `swear01`..`swear16` (variations `1`..`16`), subtitled by a 16-line table in level2 ("Oh pussy!", "Oh satan!", ..., `swear09` "God of thunder!", see `ShoutLine.SwearLines`). MSC's stress swearing and the swear key.
- `PlayerMisc` (37): pain grunts `ouch1`..`ouch10` (variations `ouch0`..`ouch9`, `ouch0` = clip `ouch10`), `wasp_sting`, `puke01`..`03`, `yawn01`, `tosleep`, `breathtest3`, `can_empty`, eating/drinking (`eating`, `eat_chips`, `drinking`), and foley (`punch01`..`05`, `fisthit`, `swing_axe`, `swing_sledgehammer`, `helmet_on/off/hit`, `cigarette_lightup`, `pocket`, `meat_chop1`..`3`).
- `Fuck` (11): `fuck01`..`fuck11`, the middle finger's lines. `Shit` (7): `shit01`..`shit07`. `Drunk` (13): `drunk01`..`drunk13`. `Hangover` (7). `Burb` (3). `Yes` (27). `Death` (5): `death01`..`death05`, the death grunt (DeathGuard).
- Not under `MasterAudio`: the `Pieno-soundbank` `Human_` clips (`Human_Perkele`, `Human_Saatana`, `Human_Vittu`, `Human_Kyrpa`, also snores, burps, sneezes and farts), no subtitles.

PerkeleRim uses `swear01`..`16` and the `Human_` swears for shouts and for being hurt, `ouch1`..`10` as the hurt grunts and `Death` for Skyrim's death. Other people's voices are their own groups (`Teimo`, `Fleetari`, `Suski`, `Fighter` with `fighter_hit01`.., `Drunks`, ...).

## 8. Drunk pass-out and knockout

Not in the detail dump; read from the scene file (`level2`) by the strings around the FSM's states, so the action order is known but not every parameter.

| Item | Value |
|---|---|
| GameObjects | `Systems/PassOut`, `Systems/KnockOut` |
| FSM | `Activate` on both. PassOut idles in `Test alc`, KnockOut in `State 1` |
| Variables | `SavePlayer` (PLAYER), `SavePlayerCam`, `WakePivot`, `PlayerPos`, `Distance` |
| Threshold | `Test alc`: `PlayerDrunk` above 3.8 (FloatCompare, every frame) |

PassOut's flow: `Test alc` -> `Check hunger` (the Finnish wedding achievement, `PassingOutTime` from hunger, a wait) -> `Still drunk check` (back to `Test alc` if sober enough) -> `Pass out` (activates the blackout screen, `Data.DrunkPassingOut` +1, `sleep_on`, `GameVolume` eased down) -> `Move` (PLAYER out of any vehicle, MouseLook off, `PlayerStop`, `PlayerCurrentVehicle = ""`) -> `State 2` (`PlayerSleeps`, global `PASSOUT`) -> `Calc rates` (needs rates for the time asleep) -> `Check time of day` / `Advance day` / `Check day` / `Monday` -> `Jail?` -> `Where?` (distance to `WakePivot`, PLAYER parented to `WakePivot`, a random pick) -> `Random pos` (a random child of `Spawn`), `Cottage` or `Pena` (Fittan's `DRUNKSPAWN`) -> `Set position` (`WakePivot` to `PlayerPos`) -> `Wake up` (`sleep_off`, `WAKEUP`, volume back) -> `AnimateWake` (turns `WakePivot` to stand up) -> `State 5` (a groan, PLAYER let go, MouseLook on, `PlayerSleeps`/`PlayerSeated`/`PlayerComputer`/`PlayerStop` false, the hangover) -> `Test alc`. KnockOut has the same states from `State 1` without the alcohol and spawn checks.

PerkeleRim switches both FSMs off while the link is up and ends one that runs anyway (`msc/src/Game/PassOutGuard.cs`), and blacks the player out its own way instead: Skyrim wakes him at a random map marker (PROTOCOL.md, [Blackouts](PROTOCOL.md#blackouts)).

## 9. Teimo (the store)

Dumped 2026-11-23 with the spike's `teimo` (every Teimo in the scene, what he is made of, his clips) and `dump Teimo`. MSC has four: `STORE/TeimoInShop` behind the counter, `STORE/TeimoInBike` riding home, and the COPS' `CopTeimo1`..`3`. PerkeleRim draws the shop's (`TeimoModel`): one `SkinnedMeshRenderer` (`Pivot/Teimo/bodymesh`) on a skeleton with legacy `Animation` clips (`teimo_cash_register`, `teimo_lean_table_in/out`, `teimo_give_drink`, `teimo_cook`, `teimo_angry`, `fat_walk`, ...), his bicycle beside him (left out), and his FSMs:

| FSM | What it does |
|---|---|
| `Pivot/Speak :: Greetings` | `HELLO`: stops the `Teimo` group and plays a random `paivaa1`..`7`. `GOODBYE`: a random `kiitos1`..`5`. `PUB`: the pub lines (`pubi1`..`4`). Each sets `GUIsubtitle` |
| `Pivot/Speak :: Speak` | While the player is in the store (`Random`): the job offer if one is up, else `Is drunk`: `PlayerDrunk` >= 0.7 plays a random `teimo_huomio_kannin1`..`5` after 2 s; else waits 5 to 15 s, then, within 8 m of the player, a random story (`random1`..`20`), then waits 125 s (or until the player is past 8 m) before the next. At hour 18 (`SUN :: Color` `Time`) `kauppasulkeutuu` instead. Global `FINGER`: angry, then a random `keskari1`..`6` after 2 s |
| `Pivot/TeimoCollider :: Reaction` | `PISS` on him within 8 m of the player: a random `kusta1`..`3`, angry, the register's `PissedOff`; 20 s before it reacts again |
| `Pivot/FacePissTrigger :: Reaction` | `PISS` in his face: `kustaan_teimon_naamaan`, the same; 25 s |
| `TeimoInShop :: Animate`, `Angry` | his animations at the till and the bar, and his angry pose |

PerkeleRim's Teimo (`protocol/cpp/teimo_talk.h`) follows these: the greeting at the counter, the drunk remark from 0.7, a story 10 s after his last line and every 135 s while Kumpo stays within 8 m, the goodbye when he walks off, the finger, the piss and a hit. The stall has no till, phone, pub or closing time, so those lines are left out.

### The store

Dumped 2026-11-24 with the player at the register (`goto Register`, then `dump ActivateStore/FoodProducts ActivateStore/CarProducts StoreCashRegister ShopFunctions CreateItems STORE/Inventory`), used by Teimo's stall (PROTOCOL.md, "Shopping at Teimo's stall"):
- `STORE/LOD/ActivateStore/FoodProducts|CarProducts/<Product> :: Buy`, one per shelf product (`Beer`, `Sausages`, `Pizza`, `Chips`, `MacaronBox`, `Juice`, `Milk`, `Cigarettes`, `Coffee`, `MosquitoSpray`, `MotorOil`, ...). `Init` reads its price from `STORE/Inventory`'s `Prices` hash table by the product's name and multiplies it by `Inventory :: Logic`'s `PriceMultiplier` (inflation: +`Inflationrate` 0.054 a day, saved as `StorePrices`), into `Price` and `Notification` ("BEER 149.00 MK"; beer stays 149). `Wait button` (`MousePickEvent` 1.5 m on layer 11) shows the notification and `GUIbuy`; a left click `PURCHASE` -> `Check inventory` (stock left) -> `Register add` (`Register :: Data` `PriceTotal += Price`, `Q<Product>` + 1) -> `Remove stock` (one shelf model off) -> `Teimo` (`PURCHASE` to the register: Teimo's `teimo_cash_register` animation and `cash_register_1`, or `keskari4` "Fuck off!" while he is `PissedOff`). A right click `DEPURCHASE` takes one back off.
- `STORE/StoreCashRegister/Register :: Data`: `Wait button` (1 m) shows "PRICE TOTAL: x MK"; a left click -> `Check money`: `Total` (fuel, products, the broken window) greater than `PlayerMoney` -> `State 3` (the player swears, `GUIinteraction` "NOT ENOUGH MONEY" for 3 s) -> `Teimo` (`ei_tarpeeksi_rahaa`, "You are too poor for these purchases."); else `Purchase` (`cash_register_2`, `PlayerMoney -= Total`, `Statistics` `PurchasesStore`, the totals zeroed) and per product with a quantity its spawn state: beer cases one by one (`Spawner/CreateItems :: Beer` `SPAWNITEM` at `SpawnItemStore`), the rest into a shopping bag (`ShopFunctions/BagCreator`). No line from Teimo on a purchase; his `kiitos` lines are `Greetings`' `GOODBYE`. No check of the player's drunk level anywhere in the shop.
- The car goods' `Spawner/CreateItems` FSMs (FSM index, 2026-12-13): `MotorOil`, `Coolant`, `BrakeFluid`, `TwoStroke`, `Sparkplug`, `SparkplugBox`, `Alternatorbelt`, `Lightbulb`, `LightbulbBox`, `Battery`, `Oilfilter`, `Fuse`, `FusePackage`, `N2OBottle`, `FireExtinguisher`. The bay's tools (the spanner set, the floor jack, the engine hoist) have none.
- `Spawner/CreateItems :: <Product>`: `CreatePrefab` (the product's prefab: `beer case`, `sausages`, `cigarettes0`), `SPAWNITEM` makes one into `New` and renames it by its save id (`beercase6`); food spawners put it at the shopping bag's spawn and some parent it there.

## Global variables of interest

| Name | Type | Meaning (seen in dump) |
|---|---|---|
| `PlayerMovementSpeed` | Float | Current walk/run/crouch speed, fed to the motor |
| `PlayerWeight` | Float | kg; speed and drunk scaling, 55..350 |
| `PlayerDrunk` / `PlayerDrunkAdjusted` | Float | Drunk level 0..8 (derived / source) |
| `PlayerThirst` `PlayerHunger` `PlayerUrine` `PlayerFatigue` `PlayerStress` `PlayerDirtiness` | Float | Needs, HUD scale 0..100, death/effects at 100/150/200 |
| `PlayerStressRate` `PlayerFatigueRate` | Float | Per-45 s tick increments |
| `PlayerBurns` `PlayerAllergy` | Float | Burn and wasp allergy level (usage minimal in dump) |
| `PlayerMoney` `PlayerFines` `PlayerFinesDay` `PlayerNetIncome` | Float | Money and fines |
| `PlayerDrinkOn` | Bool | A drink animation is running |
| `PlayerHandLeft` `PlayerHandRight` | Bool | Hand busy flags (drink, push, finger, watch) |
| `PlayerSeated` | Bool | On a chair (CrouchTrigger zones) |
| `PlayerComputer` | Bool | Using the in-game computer |
| `PlayerSleeps` | Bool | Asleep |
| `PlayerStop` | Bool | Player movement frozen (in vehicle, sleeping, menus) |
| `PlayerInMenu` | Bool | A menu is open (cursor unlocked) |
| `PlayerCurrentVehicle` | String | `""` on foot, else Satsuma, Hayosiko, Gifu, Kekmet, Jonnez, Ferndale, Ruscko, Boat, Fittan, Bus, EDM |
| `PlayerWanted` | Bool | Police chase flag |
| `PlayerHelmet` | Bool | Helmet on |
| `PlayerSeatbeltsOn` | Bool | Seatbelt flag (not written in dumped FSMs) |
| `PlayerCarControl` `PlayerVanControl` `PlayerMuscleControl` | Bool | Exist, no readers/writers in dump |
| `PlayerPermaDeath` / `OptionsPermaDeath` | Bool | Permadeath state / option; gates stat deaths |
| `PlayerCigarettes` | Int | 0..20 |
| `PlayerKeySatsuma` `PlayerKeyHome` `PlayerKeyGifu` `PlayerKeyHayosiko` `PlayerKeyFerndale` `PlayerKeyRuscko` | Int | Key ownership |
| `SpeedKMH` `RPM` `CarVelocity` `PlayerVelocity` `PlayerCrashEnergy` | Float/Vector3 | Vehicle telemetry (writers not dumped) |
| `GUIinteraction` `GUIuse` `GUIdrive` `GUIpassenger` | String/Bool | On-screen prompt text and flags |
| `GlobalDay` `GlobalHour` `ClockHours` `ClockMinutes` | Int/Float | Time of day, day of week (1..7) |
| `ItemInHand` `SavePlayer` `SavePlayerCam` `POV` `TheCar` | GameObject | Handy refs (Satsuma, player, camera) |
| `PlayerDir` | Vector3 | Look direction (set by `Update Cursor`) |

The globals list also contains a service URL and credential-like strings (`WWW*`); they are deliberately not reproduced here.

## Carrying items

The hand is `PLAYER/Pivot/AnimPivot/Camera/FPSCamera/1Hand_Assemble/Hand :: PickUp` (dumped live). Idle `Look for object`: `MousePick` 1 m on layers 19/15/9 into `RaycastHitObject` every frame, left click -> `State 1` (`PickedObject = RaycastHitObject`) -> `Check moped?` -> `Check if Item` (tag `ITEM`) / `Check if Part` (tag `PART`: store items, beer cases, food, empty bottles) -> `Set pivot` (hand and `ItemPivot` moved to the object) -> `Part picked`: the object is parented to `ItemPivot`, layer 16, held by the hand's joint. There left click or Alpha2 drops (`Drop part`), right click throws, `Use` on an `ITEM` equips it. Globals `DROP_PART`/`DROP_TOOL` drop from any state; after a drop `Wait` (0.1 s) leads back to `Look for object`.

The throw (dumped 2026-10-18): in `Part picked` and `Item picked` a right click press (`GetMouseButtonDown`) goes `Drop part 2` (unparent, layer 19, joint off) -> `Throw part`: one `AddForce` (Force mode, so one physics step) of `PlayerStrenght` 80 x (mass + 1) x 2 along `PlayerDir`, i.e. a launch speed of about 3.2 x (mass + 1) / mass m/s (a 0.5 kg bottle ~9.6, a 1 kg item 6.4), then `Wait` puts the hand back at local (0, 0, 0.6). The press is the only input, so PerkeleRim's charged throw holds the click back and presses it on release (`ThrowCharge`), then scales the speed after the throw (`ActorLink`). The hand (`Hand`, owner of the FixedJoint) and `ItemPivot` (the item's parent) are siblings under `1Hand_Assemble`; both are placed once at pick-up (`Set pivot`).

Item `Use` FSMs mouse-pick on layers 19 and 16, so a carried item is used with F like one on the ground (a held beer case is drunk from). `beer case(itemx) :: Use`: `Remove bottle` destroys a random child and counts `DestroyedBottles`; empty -> `State 4` renames it `empty(itemx)`. Items have a global `GARBAGE` (case: `Is garbage`, `Consumed = true`; food: `Destroy`, `Condition = 888`): renderer and collider removed, moved to `GarbageSpawnPos`, destroyed on the next load. Spoiling food renames itself `spoiled <name>`. Store items' names: `beer case(itemx)`, `sausages(itemx)`, `pizza(itemx)`, `potato chips(itemx)`, `macaron box(itemx)`, spawned by `Spawner/CreateItems` FSMs `Beer`, `Sausages`, `Pizza`, `Chips`, `MacaronBox` (`SPAWNITEM`, result in `New`). The bottle thrown after a beer is a copy of the inactive root prefab `BottleBeerFly` (0.5 kg, `PART`), renamed `empty bottle(Clone)` by its `Go` FSM, which also tosses it; it isn't saved. A cigarette pack (`cigarettes0 :: Use`) goes into `PlayerCigarettes` when used (`Check pocket` -> `Add inventory`).

## Building the Satsuma

Dumped 2026-11-24 (`dump trigger_door_left left(Clone) Door_Left TriggerWheelFL wheel_regula TireStatus trigger_radiator radiator( DatabaseMechanics/Radiator 2Spanner SelectItem 1Hand_Assemble/Hand Partname GUI/Icons Indicators/Interaction`, and the Satsuma's and `CARPARTS`' object trees), on a save with a bare body. Used by the bolting (PROTOCOL.md, `PartState` and `LookAtText`).
- Loose parts lie under `CARPARTS/PartsCar`, `CARPARTS/PartsMotor`, `CARPARTS/PartsGT` as a save loads them, and at the scene's root once taken off (`Remove part`, below) or carried and dropped by MSC's hand (`door left(Clone)` 19.4 kg, `radiator(Clone)` 7 kg, `wheel_regula` 10 kg; tag `PART`, layer 19), carried like any item (Carrying items). A part has a trigger on the car, `SATSUMA(557kg, 248)/Body/trigger_door_left`, `MiscParts/trigger_radiator`, `FL/AckerFL/wheelFL/TriggerWheelFL_New`, with an `Assembly` FSM: `Check for Part collision` waits for an object tagged `PART` to enter the trigger, `Find correct part` checks the hand's `ItemPivot` holds a child named `HandChild` (`door left(Clone)`), then `Wait for assembly` sets global `GUIassemble` every frame and a left click (`GetMouseButtonDown` Left) assembles: sound `CarBuilding/assemble`, then (the door) the part is parented to `pivot_door_left`, gets a `HingeJoint` to `TheCar` (0 to 80 degrees), its `Data` `Installed` set, tag `Untagged`, still a dynamic body, and the trigger switched off; its `Removal` and `BoltCheck` FSMs come on. Some parts swap objects instead: `MiscParts/radiator(xxxxx)` is the fitted radiator, switched on while the loose `radiator(Clone)` goes.
- Taking a part off: its `Removal` FSM. `Mouse off` mouse-picks the part (1 m, layer 19); over it `Requirements` reads `Data.Bolted`: bolted, nothing (`Wait` 1 s); not bolted, `Mouse over` sets `GUIdisassemble` and a **right click** removes it (`Remove part`: bolts reset and hidden, `BoltCheck.Tightness` 0, sound `CarBuilding/disassemble`, joint gone, unparented, tag `PART`, `Data` `Installed` and `Bolted` false, the trigger on again).
- Bolts: `<part>/Bolts/BoltPM :: Screw` (or `<part>/BoltPM`), int `Stage` 0..8, float `BoltSize`, global events `TIGHTEN`/`UNTIGHTEN` step it. The part's `BoltCheck` adds them up in `Tightness`: at `BoltedYES` or more (the door 28) `Bolts ON` sets `Data.Bolted`, at `BoltedNO` (0) or less `Bolts OFF` clears it. A filler cap's thread is a `Screw` too (`radiator(xxxxx)/OpenCap :: Screw`), not a bolt.
- MSC's database: `Database/DatabaseBody|DatabaseMotor|DatabaseMechanics/<Name> :: Data` (`Door_Left`, `Radiator`, `Hood`, ...): bools `Installed`, `Bolted`, `Damaged`, `ThisPart` (the part's object), `Trigger`; a part MSC swaps objects for (the radiator) has `ActivateThis` (the fitted copy) and `SpawnThis` (the loose part) instead of a `ThisPart`; saved as `<part name>Installed` and so on. Wheels also have `Database/PartsStatus/TireStatus :: WheelFL..RR`.
- Tools: Alpha2 (`FPSCamera/SelectItem :: Selection`, `Check hand` refuses with the right hand busy) turns `1Hand_Assemble` off and `2Spanner` on, `PlayerHandRight` true, and puts `ToolWrenchSize` back to what it was (`OldWrench`); Alpha1 back to the hand sets `ToolWrenchSize` 0 and the aimed bolt's material back to `BOLTS`. `2Spanner/Raycast :: Check` turns the aimed bolt (below); with a ratchet (`2Spanner/Pivot/Ratchet :: Switch`, global `PlayerHasRatchet`) its `Direction` picks the way. Dumped again with the tools out (`2Spanner` active): `2Spanner/Raycast :: Raycast` mouse-picks on layer 12 (1 m) into `Check.Bolt`; `Check` takes a `BoltPM` (or `spark plug(Clone)`), reads its size as its x scale and gives its child mesh the `activebolt` material whatever the tool (`Check tool`: a size within 0.02 of `ToolWrenchSize` goes on, larger `RED`, smaller `YELLOW` stop there), then `Get Mouse scroll` sends the bolt `TIGHTEN` on a wheel up, `UNTIGHTEN` on a wheel down, every 0.28 s (with the ratchet every 0.08 s, its `Switch` picking the way); leaving the bolt or Alpha1 puts `BOLTS` back. The wrench size is picked, not scrolled: `2Spanner/Pick :: PickUp` mouse-picks a tool on layer 12 (1 m: the spanners in the opened `ITEMS/spanner set(itemx)`), shows its name less 7 characters (`(Clone)`) as `PickedPart`, and a left click takes it (`Spanner`: `ToolWrenchSize` = its `mesh` child's x scale, remembered in `SelectItem` `OldWrench`, the old tool back in the box, sound `HouseFoley/toolbox_use`; `Screwdriver` 0.65, `Sparkplug` 0.55, `Socket`, `Socket plug`, `Ruler`). Globals: `ToolWrenchSize`, `BoltScrewDistance` 1, `BoltingSpeed` 0.1.
- HUD: `GUI/Icons :: Logic` sets every GUI flag false in its `Test` state, which it goes back to 5 s after showing an icon (or when that flag goes false); `Removal`'s `Mouse over` sets `GUIdisassemble` only on entry, so over a door (its `Use` FSM keeps `GUIuse` up) the flag is gone after one cycle while the part stays removable. It shows one icon for the first of `GUIassemble`, `GUIdisassemble`, `GUIuse`, `GUIbuy`, `GUIdrive`, `GUIpassenger` that is true (its textures `gui_assemble`, `gui_disassemble`, ...); `GUI/Indicators/Partname` shows global `PickedPart` for 5 s while MSC's option `OptionsPartNames` is on.
- Doors (in game, 2026-12-07): `door left(Clone)` hangs on its `HingeJoint` (0 to 80 degrees); its `Use` FSM latches it with a `FixedJoint` it adds and destroys itself. `Open door` destroys the shut latch and pushes the door open (`AddTorque` z 120) until it is past 80 degrees, then adds the open latch (break torque `OpenLockJointTorque` 140); a left click on it again (`Open door 2`) pushes it shut (z -150), breaking that latch, until under 10 degrees, then `Close door` and `State 1` add the shut latch (`LockStrenght` 12000). Held unbreakable, the open latch keeps the door open for good, so PerkeleRim's joint hold (`SatsumaHold`) leaves a hinged part's other joints alone.
- Ignition: `Dashboard/Steering/steering_column2/IgnitionSatsuma :: UseNew` sets `GUIuse` and `GUIinteraction` IGNITION every frame in `Wait button`; a left click turns the key (`ACC on`), held past 0.4 s it cranks (`Motor starting`, `Starter.Starting`), which waits only for the left button's release (`GetMouseButtonUp`, then `Shut off`) and clears nothing meanwhile: a release it never sees leaves it cranking with the prompt up. PerkeleRim's `ReleaseGuard` sends such a state's release event once the button has been up for a few frames.
- Toe (dumped 2026-12-10, `dump SteeringRod steering ToeAdjust`): each steering rod's `Database/DatabaseBody/SteeringRod_FL|FR :: Data` holds a float `Alignment` (degrees, -6 to 6; rolled at random on a rod never fitted; saved as `steering rod fl(xxxxx)Alignment`) and its wheel's object `Wheel` (`wheelFL`/`wheelFR`, whose local yaw is that wheel's toe). The wheel takes it in that FSM's `Installed` state as a save loads, in `CarSimulation/Car/Steering :: SteeringFL|FR` once the rod is bolted and its shock on, and from the tie rod's screw (`pivot_steering_arm_fr/BoltPM :: Screw`, 0.1 a click). Fleetari's job (`REPAIRSHOP/Jobs/ToeAdjust :: Work`, state `Wait1`) sets both `Alignment`s to 0 and both wheels' local yaw to 0, which `satsuma ready` does too.

## The Satsuma's wear and repairs

Dumped 2026-12-11 on a ready car (`dump Condition Cooling DatabaseMotor DatabaseMechanics PartsSalesman Bodyfix SuspDamage`), used by the upkeep (`SatsumaUpkeep`: DESIGN.md, "Satsuma upkeep").
- Tyres: each wheel's `Condition` FSM (`wheelFL..RR`, above the rim) wears its rim's `Use :: TireHealth` (0 to 100) with slip. Under 1 it goes `PUNCTURE` -> `Check rim` -> a sound -> `Flat friction`, which sets `TireHealth` 0 and the flat tyre's grip; it goes back to `State 1` by itself (`FIXED`) once `TireHealth` is over 1.1. There is no separate puncture FSM on the wheel. A rim's `Use` takes `RESETWHEEL` (checks its corner and wear again, as after fitting it) and `CHANGETIRE` (a new tyre, `Use :: Reset`). `TireType` 0 is a bare rim.
- Damaged parts: every entry in `Database/DatabaseBody|DatabaseMotor|DatabaseMechanics/<Name> :: Data` has a bool `Damaged`. The parts salesman's repair (`RALLY/PartsSalesman/Functions/Purchase :: Data`) mends an engine part by setting its `Wear<Part>` float (`MechanicalWear`) to a fresh random value, `db_<Part> :: Data` `Damaged` false, then sending it `REPAIR` (the ranges: 30 to 80 for the alternator, 40 to 80 for the crankshaft, 50 to 80 for the head gasket and the pistons; Fleetari's jobs leave 100). The engine parts' `Data` FSMs take the global `REPAIR` (state `Activate 2`: the new model shown, the damaged one hidden) and go back to damaged if `Damaged` is still true: Starter, Piston1..4, ClutchPlate, Waterpump, Alternator, RockerShaft, Oilpan, Fuelpump, Headgasket, Gearbox, Crankshaft and Block, all in `DatabaseMotor`. Other entries (the radiator, say) only load and save their `Damaged`. `CarSimulation/MechanicalWear :: Data` holds the wear floats, named after the entries, 13 of them and no others: `WearAlternator`, `WearClutch` (the clutch plate), `WearCrankshaft`, `WearFuelpump`, `WearGearbox`, `WearHeadgasket`, `WearPiston1..4`, `WearRockershaft`, `WearStarter`, `WearWaterpump` (a new car rolls 10 to 50, 20 to 60 for the pistons, 40 to 90 for the clutch; `Clamps` keeps them at 0 to 99). Its `Wear 1..13` states damage a part (`IS_DAMAGED`, or `BREAK`) once its float is at 0 or under, so a worn-out part is damaged again there and mending one means its wear too. A worn-out gearbox also picks `GearboxDamageType` (1 to 3, 0 new) once. The block and the oil pan take `REPAIR` but don't wear there. Short of 0, a piston under 10 doesn't fire and a head gasket at 8 or under leaks water (`CarSimulation/Engine/Combustion :: Cylinders`).
- A piston also comes out on its own `BoltCheck` FSM (`pivot_piston<n>/piston<n>(Clone)`), whatever its wear: `Break off`, reached by `IS_DAMAGED`, or by chance each second the engine turns over 300 rpm with its `Tightness` under 15 (`(15 - Tightness) / 100` against 1). It damages the piston, then one of the block, the oil pan or the rocker shaft, and throws the piston out (`Removal :: Detach`, its bolts to 0). The upkeep clears the damage afterwards but doesn't put the piston back.
- Coolant: `Car/Cooling` loses water through the block damaged (0.0015 a step), the head gasket damaged (0.0001), no head gasket, loose radiator hoses (tightness under 40), the water pump not bolted, and the overheating cap (over 16 PSI it vents 0.05 a step); a damaged water pump stops the cooling. The radiator's own `Damaged` isn't read there. A healthy engine still loses a little (state `Water leak`: `WaterLeakRate` 1e-05 times the PSI a step; in game about 0.003 of the radiator's `Water` a minute at 4 PSI, cold).
- Body panels: Fleetari's `REPAIRSHOP/Jobs/Bodyfix :: Work` has a `Fix2` state per panel whose actions don't dump while the shop is inactive; nothing else resets a bent panel.
- Suspension: `CarSimulation/Symptoms/SuspDamage/Calculations :: FL|FR|RL|RR` keep each corner's bend (X/Y/Z), its `Breakforce` and the events `BEND`, `BREAK`, `PUNCTURE`; a global `REPAIR` goes `State 5` -> `State 1`. Its actions don't dump while inactive either.

## The floor jack and the engine hoist

Dumped 2026-11-30 (`dump jack(itemx) hoist(itemx) DatabaseMotor/Block`, and `tree ITEMS`) on the starter save, both in the Satsuma bay.

- Both are items under `ITEMS`, tag `TOOL`, layer `Tools`, a 9999 kg rigidbody each, moved by MSC's hand like the other tools. MSC's repair shop has a second floor jack of its own (`REPAIRSHOP/LOD/floor jack(itemx)`); the car's boot has the small scissor jack `ITEMS/car jack(itemx)`.
- The floor jack (`ITEMS/floor jack(itemx)`): its handle `Trigger :: Use` mouse-picks the handle (1 m), sets `GUIuse` and waits for a button: a **left click** (`Up`) adds 0.015 to its float `Y` (up to 0.38) and tweens `Lifter/target_position2` that high, a **right click** (`Down`) sends it back to 0. Both set `GUIinteraction` to "LOWER JACK FULLY TO MOVE". `Lifter/lift :: Movement` moves the kinematic lift pad (`lift`, layer `Parts`, with the mesh `floor_jack_step`) toward the target at 0.32 m/s and swings the arm with it (`Pivot/Move` x = the lift's height / 2.7); `Lifter/lift :: CheckLift` tags the jack `DontPickThis` while the lift is above 0.01 (`Lift UP`, the hand can't move it) and `TOOL` again once it is down. The lever (`Pivot/Move/Pivot/floor_jack_lever`) plays `lever_movement` on each pump. Moving it is the hand's (`Hand :: PickUp`, above): the root's own collider is on layer 15 and tagged `TOOL`, so a left click on its body within the hand's 1 m goes `Check if Tool` -> `Tool picked` (the hand's joint drags it, the player walks at `ToolUseSpeed` 0.8 and the Satsuma is made kinematic until it lets go), and a left or right click lets go (`Drop tool`). In game (2026-12-05): standing, MSC's eye is 1.7 m above the floor and the jack's body about 1.7 m from it, out of reach, while the handle's trigger (0.56 m up) is in reach, so a standing player's click only pumps; crouched (eye 1.2 m) the body is in reach only close by and straight down, lying down (eye 0.6 m) easily (0.56 m). The click that takes it can go through the handle's trigger too (the hand's pick skips layer 0, the handle's `MousePickEvent` sees only it), and while it is held the handle stays live, so in MSC itself that click, or the one that lets go, can pump it 1.5 cm; PerkeleRim turns the handle's trigger off while the hand holds the jack and lets a pump of the click that took it down again (`JackHandle`). Let down, `CheckLift` counts it down below 0.01 m, while the lift is still moving: the pad reaches 0 (at 0.32 m/s) a few frames later.
- The engine hoist (`ITEMS/motor hoist(itemx)`): its pump handle `Pump/Trigger :: Usage` (1 m, `GUIuse`, `GUIinteraction` "HOIST HANDLE"): a **left click** (`Down`) turns the arm (`motorhoist_arm`, x angle `Angle`, 330 to 380) by 0.07 a frame while the handle's pump animation plays, the **right button** held (`Up`) turns it the other way until it is let go or the player is more than 1 m off. The piston (`motorhoist_arm/Piston`) and the pump (`Pump`) follow by an IK script. The hook is `Hoist` (55 kg, tag `PART`) on the arm's `ChainPivot`, with the chain mesh and `Hooks`.
- Hooking the block: `Hoist/Hooks/Trigger1|2 :: Trigger` set `Hoist :: Hook`'s bools `Trigger1`, `Trigger2` while a `TOOL`-tagged collider is in them: the block's `_hoist_trigger1|2` (`CARPARTS/.../block(Clone)`). With both, `Hook` goes to `Trigger`: the hook's two bolts (`Hooks/Bolts/BoltPM :: Screw`) show; once `Hoist :: BoltCheck` has them at `BoltedYES` (10 of 16, both bolts in) it sets `Hook.HoistBolted`, and `Hook` (`Check in car`: the block isn't bolted in the car) parents the block to `Hoist` with a `FixedJoint` and sets the block's `Database/DatabaseMotor/Block :: Data` `InHoist`. Taking the bolts out again lets it go: into the car (`CarMotorPivot`, local pose reset) if the database has the block bolted there, else loose.
- Where the hook catches (in game, 2026-12-03): the triggers are spheres of 0.06 m radius; the block's `_hoist_trigger1` (cylinder head) is a 0.05 m sphere, `_hoist_trigger2` (headers, 0.1 m higher) a tiny one, so the second trigger needs its centre within about 6 cm of that point. With the arm all the way down (380) the empty hook hangs about 6 cm under the points of a block standing on the floor below it; each left click on the pump raises it about 1.7 cm (0.93 degrees), and two to four clicks up both triggers hold. The hook's bolts sit about knee high: out of a standing player's 1 m reach, in reach crouching or lying down. Lining a block up under the raised hook doesn't work: the hook moves back as the arm comes down and lands on the block beside its points.
- Into the car: `sub frame(xxxxx)/_Motor/Trigger_motor1..3 :: Assembly` each compare their distance to the block's `_Trigger1..3` with `DistanceTolerance` 0.1 every frame (`Ready`: the mount's `BoltPM` shown; further off, back to `Check for Part collision`). Its mount bolts turned in (the block's `BoltCheck` counts `Tightness` 2 as bolted), its `BoltCheck` (`Bolts ON`) makes it kinematic, parents it to `CarMotorPivot` with its local pose reset, then (`Set body`) adds a `HingeJoint` to the Satsuma's body, makes it dynamic again and sets the database's `Installed` and `Bolted`. Bolted while it still hangs on the hook's `FixedJoint` (break force 62000), the snap breaks that joint (at once, or within half a minute): `Hook` lets go as if unbolted and hides the hook's bolts, but `Hoist :: BoltCheck` keeps their tightness, so `HoistBolted` stays true; in one run the hoist then sent home from the car's nose dragged the car out of its bay. Let go before the mounts are bolted, the block drops about 0.27 m past them (nothing solid holds it at their height), out of their reach; held right on its place while they're bolted (the hook sags 4 to 6 cm on its joint within a second of a single nudge), the snap moves nothing and the hook comes off cleanly by its bolts. The block reaches the engine bay with its crankshaft along the hoist's arm, so the hoist comes at the car from its nose, not from the side. Seen in game: the block snapping onto its pivot (2 to 5 cm) broke the battery's joint (1.1e9), and taking the hook off threw it 0.65 m on its hinge before it settled.

## Fuel and the store's pumps

Dumped 2026-10-27 (`dump GasolinePump FuelNozzle FuelFiller CapTrigger FuelTank FuelUsage Pistol`), used by the gas stations (PROTOCOL.md, "Fuel").
- Tanks: `<vehicle>/FuelTank :: Data`, floats `FuelLevel` and `MaxCapacity` (Hayosiko 40, Kekmet 65, Jonnez 3.4; the Gifu's `GIFU(750/450psi)/FuelTank :: Data` has `FuelLevel` and `FuelOil` but no `MaxCapacity`; its cap trigger, `CapTrigger_FuelGifu`, holds it as `MaxCapacity` (300) with the Kekmet's states and no hatch; the Jonnez also has a reserve tap, `LOD/Dashboard/FuelTap :: Use`). The Hayosiko and the Kekmet take diesel (their `CapTrigger_Fuel<vehicle> :: Trigger` states `Diesel`, `Nozzle diesel`, `Fuel oil`); the Jonnez only two-stroke mix from a jerry can (`CapTrigger_TwoStrokeFuel`, state `Pouring`).
- Filling: `LOD/FuelFiller/Pivot/body_fuel_hatch/Trigger :: Use` opens the hatch, `LOD/FuelFiller/OpenCap :: Screw` unscrews the cap with the scroll wheel, the cap trigger takes the nozzle (`NOZZLE` event) or a jerry can.
- Pumps: `STORE/LOD/Pumps/GasolinePump98|PÖ|D/Functions/Trigger98|PÖ|D :: Use`. Locals `FuelPrice` (diesel 3.999 marks a litre), `Fuel`, `Cost`, `CashRegister` = `Register`, `PistolInHand` = `Pistol D`, `FuelHand` = the hand's `Pivot`. `Wait player` -> `Wait button` (PICK NOZZLE, `MousePickEvent` 1 m, left click) -> `Check hand` (left hand busy: nothing) -> `Check lock` (`COPS` active: locked; `STORE :: OpeningHours` `OpenStore`, else `switch_pumps :: Use` `SwitchOn` true locks) -> `Activate hand` (the other pumps and the pump's own nozzle off, `Pistol D` and the hand on, `PlayerHandLeft` true) -> `Calculate` every frame: `Cost = Fuel * FuelPrice`, `Register :: Data` `DieselPurchase = Cost`; further than 3 m from `SavePlayerCam` drops it -> `Wait drop` (DROP NOZZLE) -> `Anim drop` -> `State 2` (`Statistics :: Data` `PumpDiesel += Fuel`, everything back).
- The nozzle: `PLAYER/.../FPSCamera/FPSCamera/Fuel/Pivot/hand/.../Pistol/Pistol D/FuelNozzle :: Data`, `FuelFlow` 0.85, `FluidType` Diesel, `Pump` = `TriggerD`; states `Wait for cap`, `Begin`, `Pour`, `Wait` (actions not readable while inactive: re-dump with the nozzle in hand).
- Parking brakes (`Dashboard/ParkingBrake`, under `LOD` on the van): the van's `Use` holds the knob in `KnobPos` (0 off to 0.1 fully on; left click pulls, right click pushes, 0.5 a second), and its `Brake` FSM reads it every frame (on above 0.01, the dash light on). The Kekmet's `Use` has a bool `Brake`; `Flip` toggles it through `Anim ON` -> `On` (enables `Add Joint`, spring joints at `BrakePoint1/2`) or `Anim OFF` -> `Off`.

## cInput bindings (primary key, no secondary binds set)

| Action | Key | Action | Key |
|---|---|---|---|
| PlayerLeft / Left | A | Crouch | C |
| PlayerRight / Right | D | Jump / Handbrake | Space |
| PlayerUp / Up | W | Run | LeftShift |
| PlayerDown / Down | S | Zoom | LeftControl |
| Use | F | ReachLeft / ReachRight | Q / E |
| Urinate | P | Hitchhike | O |
| DrivingMode (enter/exit vehicle) | Return | Swear | N |
| Smoking | I | Hit (punch) | H |
| Watch | U | Push | J |
| Finger | M | Drunk (passenger "ease" request) | K |
| ThrottleOn / BrakeOn | W / S | ClutchOn | X |
| ShiftUp / ShiftDown | G / B | Range | R |
| IndicatorLeft / Right | Semicolon / Colon | HighBeam / Wipers | L / K |
| Boost | T | StartEngine, reverse, neutral, gears 1 to 6 | unbound |

Not cInput but read directly: Alpha1 and Alpha2 switch between the hand and the tools (`2Spanner`), and Alpha2 also drops what `PickUp` carries. Note `Drunk` and `Wipers` both default to K. There is no drink action: drinking is triggered by item `Use` FSMs.

## Coverage gaps and re-dump keywords

The mod's `dump <keyword...>` matches FSM path or name.
- Vehicle control/telemetry (who sets `PlayerCarControl`, `SpeedKMH`, `RPM`, starter, ignition, throttle): not covered. Try `dump Throttle Starter Ignition Dashboard CarSimulation`.
- Eating and food: state graphs known (section above); the actions (hunger taken off) are not readable. Try a dump with the item in hand.
- Washing (dirtiness down): `Shower :: Distance` is index only. Try `dump Shower Sauna Wash`.
- Drink item FSMs (`beer case`, `booze`, `spirit`) and `Systems/Death` showed "(actions failed)" because the objects were inactive. Re-dump with a bottle in hand and while dead: `dump beer booze spirit Death`.
- Smoking effects: state graph known, actions not readable while `Smoking` is inactive. Re-dump while smoking: `dump Smoking`.
- Piss emitter and area reactions: `dump Fluid PeeSound PissAreas Rain`. The particle component name needs a hierarchy or component dump, not available here.
- Vehicle death causes (who sends `DEATH`, crash thresholds): `dump Crash Collision DeathBody DriverHeadPivot`.
- Burn and fire: `dump FIRE Burn`. Passenger vehicles Kylajani and Combine: only indexed.
- Hunger/thirst/fatigue HUD files: only `Hunger`, `Urine`, `Fatigue` HUD detail exists (`Thrist`, `Stress`, `Dirty` are index-only; same Scale pattern, red above 100 verified for the three dumped).
