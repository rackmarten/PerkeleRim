# PerkeleRim: design

> A Finnish summer in Skyrim. **My Summer Car** and **Skyrim Special Edition** run at the same time: Skyrim owns the world and draws everything, while My Summer Car (MSC) runs hidden and simulates the player, the vehicles, the beer and the piss.

Author: Marek Uncik (rackmarten) · Status: concept / pre-prototype · Target game versions: Skyrim Anniversary Edition (latest, Steam), My Summer Car (latest, Steam) · Target: personal build + YouTube video

---

## 1. Inspiration

[SkyCraft](https://github.com/chasmlol/SkyCraft) couples Minecraft and Skyrim SE: Skyrim keeps its world, NPCs and saves; a hidden Minecraft instance simulates the player; an SKSE plugin and a Fabric mod talk over shared memory, and Skyrim's collision is fed into Minecraft's collision.

This project uses the same pattern with **MSC in Minecraft's role**. Read SkyCraft's `docs/DESIGN.md` and `protocol/skycraft_protocol.h` before writing code.

## 2. Why My Summer Car

- Cheap, cult classic, large and active modding community (MSCLoader).
- Built around bumpy gravel roads and forests, so its vehicles fit Skyrim's terrain.
- Unity + Mono (not IL2CPP): easy to patch with Harmony, and **runtime collision is trivial** (`Mesh` + `MeshCollider`).
- Rarely updated, so hooks don't break often.
- Has a first-person walking character with real interactions (drinking, pissing, crouching, picking up and throwing items), not just a car.

Alternatives considered: Motor Town (best trucks/drift, but early access and hard runtime collision), BeamNG (soft-body damage hates rough terrain, CPU-heavy), GTA V (popular, but no clean runtime mesh collision), Assetto Corsa (static baked tracks), MudRunner/SnowRunner/ETS2 (closed, no runtime modding).

## 3. Goals

- Spawn at a **garage near Whiterun** (flat tundra between the Whiterun stables and Pelagia Farm) with a **pre-built car**.
- MSC character walks, crouches and drives in Skyrim.
- **Crouch = Skyrim sneak** (detection + skill training).
- MSC emotes, **beer drinking** and drunk effects.
- **Pissing on Jarl Balgruuf** causes a bounty.
- Enter towns on foot, talk to NPCs, **accept and complete simple quests**.
- **Damage both ways**: enemies hurt the player; fists, thrown bottles and vehicles hurt NPCs.
- Punch bandits and **dragons**; run people over (Skyrim ragdolls).
- **Climb the Throat of the World in the Kekmet tractor.**
- Overall vibe: an actual Finnish summer in Skyrim.

## 4. Non-goals (for now)

- Delivery jobs / trucking economy (future project).
- Multiplayer of any kind.
- Using Skyrim inventory, barter or magic menus while MSC controls the player.
- Third-person MSC body (first person only at first).
- Public release with redistributed game assets (see §10).

## 5. Architecture

```
┌──────────────────────────────┐        shared memory        ┌──────────────────────────────┐
│   Skyrim SE (visible)        │ ◄─────────────────────────► │   My Summer Car (hidden)     │
│                              │                             │                              │
│  SKSE plugin (C++)           │  terrain + static collision │  MSCLoader mod (C#)          │
│  - samples collision around  │ ──────────────────────────► │  - builds MeshCollider island│
│    the player                │  NPC capsules + poses       │  - mirrors NPCs as capsules  │
│  - mirrors NPCs              │ ──────────────────────────► │  - runs player, vehicles,    │
│  - camera, rendering of MSC  │                             │    items, needs, drunkenness │
│    player/vehicles/items     │  player + vehicle poses     │  - reads PlayMaker FSM state │
│  - crime, damage, quests     │ ◄────────────────────────── │                              │
│                              │  events (hit, piss, punch)  │                              │
│                              │ ◄────────────────────────── │                              │
│                              │  damage, death, drink       │                              │
│                              │ ──────────────────────────► │                              │
└──────────────────────────────┘                             └──────────────────────────────┘
```

### Ownership rules

| Thing | Authority |
|---|---|
| World, NPCs, quests, saves, weather, time | Skyrim |
| Player movement, crouch, vehicle physics, physics items | MSC |
| Player health | Skyrim (MSC's player never dies while handed over; its deaths cost Skyrim health) |
| Drunkenness, hunger, thirst, urine, fatigue | MSC |
| Money | Skyrim (its gold; MSC's `PlayerMoney` follows both ways) |
| Crime / bounty | Skyrim (native crime system) |
| Rendering | Skyrim |

### Collision island

- The SKSE side samples terrain **and static object collision** (rocks, bridges, walls, the 7,000 Steps) in a radius around the player.
- The MSC side builds `MeshCollider` chunks on an island far away from MSC's own map and moves the player, vehicles and items there.
- Chunks rebuild as the player moves; filter out small clutter (grass, small rocks, fences) to keep driving smooth. While driving, chunks ahead of the player are streamed too.
- Chunks copy MSC's asphalt surface (layer, tag, physics material), which is where vehicle wheels take their grip from.
- On worldspace or interior change (load doors), the island is rebuilt for the new space.

### The Satsuma's build hold

Scripted builds (`satsuma ready`, `full`, `half`, a load's restore of a saved build and its refit of parts that came off) put parts on a car that may be stripped, on its belly or on its roof, so one owner holds the car for the whole build instead of several helpers taking turns (an earlier jack plus a blowup guard handed it back and forth, and a fender broke off at each handover):

- `SatsumaParts.UnderHold` wraps each build: the outermost takes the hold at its top (a refit or a restore only once it has a part to move) and ends it; a build inside another (ready's `full`) runs under the outer one's hold. A load's refit or restore with Kumpo in the driver's seat (a quickload on a road) takes no hold and fits the parts where the car stands, logging that once; the debug builds hold it all the same. Only the driver's seat counts: the Satsuma has no seat the player sits in on the passenger side (its `TriggersSeatPassenger` are the seat parts' assembly triggers, and `MassPassenger` is an NPC's weight).
- `SatsumaParts.HoldUp` makes the car kinematic, stands it upright and lifts it to its wheels' height over the ground under its wheel places (not the ground under its middle, which over the bay's pit is the pit's floor). On a slope it tilts the car with the plane through the ground under its four wheel places, so no tyre ends up in the ramp; a place up to 0.12 m off that plane (a stone on a rough road) still counts, a pit's edge doesn't and the car is held level.
- Parts lying loose on the car that the vehicle link was holding still stay held until the island is all there; only the car's body goes over to the build. A part the build has just let go of into its place isn't held still again for half a second (by time: the link looks only every 0.25 s).
- A `BuildHold` component puts it back every physics step and looks at the ground under it again every 0.5 s; anything that sets it dynamic mid-build (MSC's own Assemble does) is undone at once. Ground that came up or sloped differently moves it only after two looks in a row, eased, and the player standing at a wheel place isn't taken for ground.
- Only the build's end sets it down, onto its wheels (`SetDown`), by each fitted tyre's room over the ground, a raycast from its rim: up first while a tyre is near the ground, then turned level with the ground under its tyres, then down, creeping over the last few cm, until three tyres (or all, with fewer fitted) are within 1 cm, then pressed up to 4 cm further onto its springs (stopping at a tyre 3 cm into the ground or its body 3 cm over it: let go at the first touch, the rims hanging at droop, it dropped about 4 cm and the battery's joint broke), and let go there, softly: a high drag (`SoftLanding`) eases back to its own over 1 s, so it sinks onto them rather than drops. A tyre 3 cm into the ground while fewer are down turns it level again (twice at most, and not again after a turn under 0.1 degrees: twisted ground) rather than letting go of a car that would tip onto the others; with its tyres read it may go 0.15 m under where it was held, never further, and never with its body closer than 3 cm over the ground. MSC's own ground flags (`Wheel.onGroundDown`) decide only where too few tyres are read: they lag, and once said four were down with the tyres 48 cm up. The let-down line names the rule that let go, and the build's last line how fast it moved and spun in the 3 s after and how far it tipped from how it was let go. `scripts/satsuma-test.ps1` fails a spin over 0.75 rad/s (a clean let-down spins about 0.6, the tips seen 0.8 to 1.4), and on flat ground any rule but the tyres' raycasts and a tip over 2 degrees (`SoftLanding` damps a tip's spin, and one at 0.56 rad/s broke the battery's joint). A let-down that runs out of steps (still lowering or levelling) keeps the car up on its stand, said once, until a build or a load takes it. With fewer than four on it stays up on a stand until four are on, each able to carry it (nothing its place waits for: its brake on, as MSC's own place reads it, not bolted too, so a loose bolt never leaves a player's car hovering; only the spike's `fit` puts a wheel on a bare hub, and let down onto those the car sank 25 cm through them and broke its fenders and front bumper off), fitted by a later build or by hand, and the stand is saved with the game (a save while a load is still putting the parts back saves the load's stand). A stand put back before the island has ground under it gets its floor again once there is. A build stopped from outside lets go after 5 s (and a few frames) without a step.
- `fit`, `bare` and `tip` aren't held: `fit` is a scenario's setup that must leave the car as it is, `bare` only takes parts off where the car stands, and `tip` throws it on purpose (it takes the car off its stand first).
- While the hold has it, `VehicleLink`'s fall rescue and the island's hold keep off it (`HeldByBuild`) and a call is refused.

The rules that need no game (heights, when the hold lasts, how far it may drift) are in `msc/src/Link/BuildGuard.cs` with tests; the details are in [PROTOCOL.md](PROTOCOL.md) under the Satsuma's spike commands.

### Coordinates

- Skyrim: Z-up, game units (1 unit = 0.0142875 m, Havok's scale; about 70 per meter). Unity: Y-up, meters, left-handed.
- On the wire everything is in Skyrim world space; MSC converts and adds the island offset.
- Keep one conversion function per direction, unit-tested.

### Running MSC hidden

Proven by the hidden-MSC spike ([SPIKE_HIDDEN_MSC.md](SPIKE_HIDDEN_MSC.md)):

- MSC runs windowed at a small resolution, unfocused or minimized; the mod forces `Application.runInBackground` and physics keeps a steady 50 Hz.
- MSC can't read the keyboard and mouse while Skyrim has focus, so input is forwarded from Skyrim over the protocol and fed in by redirecting MSC's `UnityEngine.Input` calls to a shim (see [PROTOCOL.md](PROTOCOL.md#input)).
- Its logic lives mostly in **PlayMaker FSMs**; the ones we need are mapped in [FSM_MAP.md](FSM_MAP.md).
- On the Skyrim side the player is placed every frame from the MSC pose in a `PlayerCharacter::Update` hook (position, heading, zeroed controller velocity); the native controller doesn't fight it.

## 6. Protocol

One shared memory section: a versioned, packed layout in a C++ header, mirrored in C# with `StructLayout`. Latest-value slots for continuous state (input, player pose), one ring per direction for messages that must all arrive. Layout, handshake and input forwarding: see [PROTOCOL.md](PROTOCOL.md).

## 7. Feature mapping

| Feature | Implementation |
|---|---|
| Garage near Whiterun | Generated ESP (`tools/esp-gen`, Mutagen; its placements in `tools/esp-gen/layout/garage.json`, so they can be arranged in the Creation Kit): one hall from vanilla pieces for the van and the Satsuma, on a stone floor raised clear of the grass, an inspection pit under each, the bed, the shelves MSC stocks, a ramp from the road up into it, the spawn point in front of the van, the van marker over its pit. |
| Play mode | Loading a save hands the player to MSC by itself once the game has settled and MSC is in its game; without MSC Skyrim says so and waits for it. F10 is a debug toggle. See PROTOCOL.md, Handing over the player. |
| Helgen intro | A new game is the intro: Kumpo drank one beer too many in MSC and wakes up in Skyrim's own Helgen cart. On the black opening MSC plays him snoring, then his hangover line (`hangover05`); after Ralof's "Hey, you. You're finally awake." he says Perkele (`swear09`). Skyrim fades up from black again and captions each line. A few seconds after the Perkele Skyrim fades to black and skips Helgen (`protocol/cpp/helgen_skip.h`, `skse/src/intro/HelgenSkip.cpp`): Kumpo, the default Nord named Kumpo, is let off the cart, Unbound completes and Helgen is left in ruins (MQ101DragonAttack's last stage), Before the Storm starts through vanilla's own skip stage of MQ102 (1, Hadvar, or 2, Ralof, by `HelgenSide` in the launcher's ini, copied to the plugin's), and he fades back in at the garage's spawn marker, where play mode hands over with the van on the pit. The shack's wake-up on a save's first handover plays the same hangover line. |
| Finn's home | A usable bed in the garage's back corner, in the exterior worldspace (no load screen). The first handover of a save (not a new game, which already woke him at the garage's spawn marker) wakes Finn up by the bed with Skyrim's fade up from black; the van waits on the pit. The first handover near the garage has MSC stock the shelves once per save (beer cases and food from MSC's store spawner, `StockShelves`); the SKSE cosave remembers both. |
| Teimo in Riverwood | A makeshift stall from vanilla pieces in `PerkeleRim.esp` (a rough market stand, crates, a barrel, a bench, his broken cart parked beside it), in the open with no load door, and Teimo behind its counter: a Skyrim actor (essential, a voice type with no lines, a hold-position package that ignores combat) drawn as MSC's own Teimo (`PerkeleRim.Teimo`, his skinned meshes baked at runtime from the player's MSC, nothing shipped, around where he stands: his pelvis over the ground and his hips' front, so wherever MSC's Teimo is in his shop he's drawn on his spot facing the way Skyrim turns him; `msc/src/Link/StandFrame.cs`) with his Skyrim body culled while it shows, and moving as MSC's Teimo does (his own clips: the till as Kumpo pays, anger when hit, a lean on the counter now and then; `TeimoPose`, drawn smoothly between MSC's poses, his head turned to look at Kumpo); without MSC's model he is a plain Nord, wearing a vanilla Nord's face (his own record has no FaceGen, which Skyrim draws as a black head; `kFaceNpc` in `skse/src/teimo/Teimo.cpp`). He stands just behind the counter, close up to it but not in it, and turns to Kumpo within 12 m, though no more than 90 degrees from his counter: with Kumpo behind the stall he stays turned toward it, glancing over his shoulder as far as his head turns. He stays out of fights by his stall (a wolf after Kumpo, a punch from Kumpo): his package ignores combat, and a fight he is pulled into anyway is stopped at once, his anger with Kumpo and any alarm with it. While he is ragdolled, down, running from the horn or a vehicle, or more than 3 m off his spot, his Skyrim body shows instead, until he is back; idle off his spot for a moment (pushed, or back from running), or at once after a load that had him off it, he is put back on it, facing his counter, unless Kumpo stands on it. With nothing on his body (an actor reset), his outfit is put back on. A load that reverts his base record (a save before it had changed it: his outfit, an actor reset) takes his borrowed face off with it: it goes back on, and his 3D is built again. His talk follows MSC's Teimo (`protocol/cpp/teimo_talk.h`, docs/FSM_MAP.md section 9): a greeting when Kumpo walks up to the counter (4 m) or talks to him (E, which opens no Skyrim dialogue), a remark on it right after when MSC's drunk level is 0.7 or more, a story 10 s after his last line and every 135 s while Kumpo stays within 8 m, a goodbye when he walks off, and answers to the middle finger (when he looks Kumpo's way and sees him), the piss stream on him and a hit. Nothing while Kumpo sits in a vehicle: driving past isn't a visit. MSC plays its own clips from where he stands (`TeimoLine`) and Skyrim captions them in English. He sells My Summer Car's own shop goods at MSC's prices, paid in gold (MSC's money): Kumpo carries them to the counter with MSC's hand and talks to him to pay; walking off with goods unpaid is theft, a bounty in Whiterun Hold (PROTOCOL.md, "Shopping at Teimo's stall"). The Riverwood Trader stays as it is; his full shop and a pub come later. Where the stall is and the spots compared: section 14. |
| Satsuma garage | The Satsuma's lane in the garage (the left one, on the light stone floor raised clear of the grass): the Satsuma on its wheels over an inspection pit, lanterns, eight shelves grouped by system (engine, body, suspension and steering, wiring and electrics, interior) each with a sign, the floor with a slot for every loose part, room for a floor jack and an engine hoist, and the garage board (Skyrim's war map on a low table). The first time a save brings Kumpo there with My Summer Car, MSC moves the Satsuma over from its home as the player has it built (parts on the car stay on it) and lays every loose part from home on its slot; the cosave remembers it, so it happens once (`msc/src/Link/SatsumaBay.cs` has the layout and the slot map, shared with `tools/esp-gen`). A part bought or found later takes a free slot or lies on the floor. The board brings all vehicles to their spots by the garage, or every loose car part back to the bay, wherever it was left. Kumpo bolts it together there and, once MSC lets it run, drives it like the van (v62). See PROTOCOL.md, The Satsuma garage. |
| Satsuma upkeep | My Summer Car mends the Satsuma only at Fleetari's repair shop, which isn't on the island, so for now the car doesn't wear out (`SatsumaWear.Enabled`, on with no menu; a later Workshop menu turns it off). Every 2 s while MSC plays (not while it loads, nor while Skyrim has the player), `msc/src/Game/SatsumaUpkeep.cs` puts back what his jobs would: every rim's tyre on the car and every loose stock rim (`Use :: TireHealth` back to 100 under 99, so a tyre stays at 99 or over; a flat fitted one also gets `RESETWHEEL`, and its wheel lets go of the flat by itself), every damaged part in MSC's database (its `MechanicalWear` float back to 100 if it has one, and the gearbox's damage type to 0, `Damaged` false, then `REPAIR`, as MSC's own repair does) and the front wheels' toe (as `satsuma ready` sets it). An undamaged part whose `MechanicalWear` float is under 90 goes back to 100 too, before it gives trouble (MSC damages a part at 0, a piston stops firing under 10, the head gasket leaks at 8 or under); that is logged once per part a session. The rims are looked for every 30 s under the car and under `CARPARTS/PartsCar`, where a save keeps the loose stock rims; one taken off and dropped is looked after again once it is fitted. For everything else it logs one `satsuma upkeep:` line per thing it changes; a part MSC damages again straight after it was mended, twice running, is left for 5 minutes with one line per hold rather than mended every look. Bent body panels and bent suspension stay: MSC has no reset for them outside Fleetari's jobs. What drives the wear: FSM_MAP.md, "The Satsuma's wear and repairs". |
| Saves | Every Skyrim save keeps a snapshot of MSC beside it (needs, time of day, vehicles with their engine, parking brake and radio, items near the player, the Satsuma as built down to each bolt's stage), captured from memory in a few ms; MSC's own `SAVEGAME` is never sent mid-game, as it stalls MSC and acts as if quitting. A load puts it back. MSC saves its own game when Skyrim goes away (closed, crashed, or at its main menu), so after a restart MSC's last save already has the Satsuma; when it doesn't (both games killed), the Satsuma is rebuilt from the snapshot with MSC's sound muted. See PROTOCOL.md, Saves. |
| Pre-built car | Save with a finished Satsuma, or start with Hayosiko van / Gifu / Kekmet, which are drivable from the start. |
| Beer and emotes | MSC simulates; Skyrim draws arms/particles; drunk level drives Skyrim image-space effects (Skooma-style blur). |
| Needs | MSC's needs count in Skyrim from MSC's red line (100) to its death line (200): starving drains health and can kill (thirst not while he stands in water he can drink: E in it is a sip from about shin deep), fatigue slows stamina regen, stress punches harder, a full bladder slows the walk, dirt makes traders dearer. Kumpo's hands shake the longer he's been dry, a beer steadies them. See PROTOCOL.md, Needs. |
| Crouch = sneak | MSC crouch → Skyrim player sneak state. |
| Piss on Jarl → bounty | Skyrim traces the urine arc; on NPC hit, send an assault alarm credited to the player. |
| Talking / quests | Activate key → Skyrim; dialogue, doors and quest pickups work natively. Quest items go into Skyrim's inventory through the activate pass-through. |
| Damage to player | Skyrim health is authoritative. MSC's player can't die while handed over: a crash MSC would die of costs half of Skyrim's max health, falls cost Skyrim's vanilla fall damage. At 0, MSC's blood over the view and its death sound, then Skyrim's own death and reload. MSC's alcohol, cigarettes and food heal a share of it. |
| Punching | MSC's own punch (Hit key, or left click with free hands) on a capsule of a Skyrim actor; Skyrim hits it as the player (Skyrim's unarmed damage scaled up, more when drunk, stagger). See PROTOCOL.md, Combat. |
| Thrown bottles and junk | An item MSC's player throws passes through an actor's capsule → `ImpactEvent` → Skyrim hits it like a punch, by speed and weight. Key 3 takes a random piece out of Skyrim's inventory, empty bottles and junk (clutter, fruit and vegetables) alike: MSC throws a bottle-like body for it, Skyrim draws the item's own model on it and drops the real item where it lands. Bottles fly twice as fast, as a ranged attack. Holding the right button charges the throw like a bow: the item is pulled back, a tap throws half MSC's distance and a second twice (speed x sqrt of that). Piss is poison: the stream on a capsule → `ImpactEvent` → a damage over time. The driven vehicle passes through capsules and runs them over: `ImpactEvent` → knocked over, damage by speed, lethal from 50 km/h. See PROTOCOL.md, Combat. |
| Running people over | Capsule hit → impulse + damage on the real NPC; Skyrim ragdoll does the rest. |
| Cover behind vehicles | Each drawn vehicle gets keyframed Havok capsules in Skyrim's world, sized from MSC's model of it, that stop projectiles, line of sight and actors but not the player; out of the world at run-over speed. See PROTOCOL.md, Vehicle hitbox. |
| Finnish summer | Force clear weather, long bright evenings; maybe a sauna in the garage. |

## 8. Target quests

| Quest | Why it fits |
|---|---|
| Before the Storm | Travel + dialogue at Dragonsreach. |
| Dragon Rising | Kill Mirmulnir at the western watchtower with fists, bottles and the Satsuma. |
| The Way of the Voice | Kekmet tractor up the Throat of the World to High Hrothgar (shout key passes to Skyrim). |
| Small bounties / bandit camps | Combat via punching and running over. |

## 9. Known limitations

- Vehicles can't go through load doors: park at city gates; the player walks in on foot.
- The island has the land as a heightfield (0.9 m apart) and statics as their real collision, with a smooth skin a couple of centimetres over the roads so the cars don't hop from facet to facet at speed (the road under a bridge or an arch keeps the facets; PROTOCOL, "Collision chunks"); spheres and transform wrappers that don't read as a rotation are left out (counted in the log as skipped), and tree trunks are 8-sided prisms. Doors, gates and trapdoors are read again only once they have stopped moving (about 0.5 s after), so you can't slip through a double door while it is still opening as you can in Skyrim.
- While MSC controls the player, Skyrim's inventory (Tab) works for armor, food and drink, but weapons and spells can't be equipped, and the Favorites menu opens with R on foot (Q is MSC's lean).
- MSC's own options menu opens in Skyrim with F1 (Skyrim pauses, MSC's world runs on as under its own menu); its quit buttons do nothing there, quit MSC from its window after Skyrim.
- MSC is first-person only; third-person would need a body model and animation.
- MSC vehicles are fragile and can kill the player in crashes; may need patching for Skyrim terrain.
- Two games running at once: expect high CPU/GPU load.

## 10. Assets and legal

- MSC's models (the van, items, overlays) are read at runtime from the player's own running MSC and built in Skyrim's memory (protocol `ModelChunk`): nothing is converted, shipped or written to disk, so a player needs only SKSE, Address Library, MSCLoader and the release zip.
- `tools/convert-vehicle.ps1` (offline NIF conversion of the van from your own install) stays as an optional dev tool for inspecting meshes; the game doesn't use its output.
- Do **not** distribute converted MSC or Skyrim assets.

## 11. Milestones

1. **Plumbing**: SKSE terrain sampler → shared memory → MSCLoader mod builds collider; MSC player walks on Skyrim ground; Skyrim camera follows.
2. **Satsuma on the tundra**: drivable near Whiterun, drawn in Skyrim. First filmable moment.
3. **Body and booze**: beer, drunk effects, crouch-sneak, damage both ways.
4. **Talk and crime**: activate pass-through, Jarl dialogue, piss-bounty scene.
5. **Combat**: punching, bottles, running over bandits, Mirmulnir.
6. **Finale**: Kekmet tractor up the Throat of the World.
7. *(Future)* Deliveries, traffic, trucking.
8. *(Future)* Doors that update as they move: read a moving door's chunks while it swings, not only once it has stopped, so the player can run through a half-open double door as in Skyrim (costs MSC a collider rebuild every quarter second on big rooms). Left to player feedback.

## 12. Risks

| Risk | Mitigation |
|---|---|
| Rendering MSC objects in Skyrim | Start with offline NIF conversion; runtime extraction later. |
| MSC pausing or ignoring input while hidden | Prove it in an early spike before building on it; force `runInBackground`, feed input through the protocol. |
| PlayMaker FSM complexity | Map required FSMs early; isolate FSM access behind one adapter. |
| Collision quality (snags, falling through) | Stream generously around the player; prioritize terrain + large statics; filter clutter. |
| Worldspace/interior transitions | Explicit rebuild step with player frozen until the island is ready. |
| Game updates breaking hooks | Pin Skyrim version; log clear version-mismatch errors. |
| Performance with two games | MSC at minimum settings/resolution; limit chunk radius. |

## 13. Repo layout (proposal)

```
PerkeleRim/
├── docs/
│   ├── DESIGN.md
│   └── PROTOCOL.md
├── protocol/
│   ├── perkelerim_protocol.h # shared struct layout, versioned
│   ├── cpp/                  # C++ link + coordinate conversion
│   └── tests/                # C++ tests, shared conversion vectors
├── skse/                     # C++ SKSE plugin (CommonLibSSE-NG)
├── msc/                      # C# MSCLoader mod
├── skyrim-data/              # ESP, garage, scripts
└── tools/                    # mesh conversion, debugging helpers
```

## 14. Open questions

- Best way to draw MSC arms and items in Skyrim's first-person view.
- How to trigger MSC emotes from a cleaner input layer instead of raw keys.
- Teimo's stall: (24960, -41990), Teimo facing 290 degrees (across the road) and standing 27 units back from there, just behind its counter (`teimoSpotY`, `kTeimoSpotY` in `protocol/cpp/teimo_shop.h`), on the paved road between Riverwood's north gate and the bridge over the White River, at its east edge with his cart parked along it; picked in game from three spots. The others, to move it (`stallAt` and `stallHeading` in `tools/esp-gen/Program.cs`): outside the west gate on the road from Helgen, about (17600, -47450) facing north (more travellers, but MQ102's walk into Riverwood and the Civil War guard camp are close), and the east end of the main street inside the wall, about (23550, -46150) (in the village, but among the villagers' patrol and farm markers).
- Garage spot: (15170, -14516), flat tundra south-west of the Whiterun stables, open toward 31.7 degrees east of north; picked in game (the first pick at the carriage stop sat on the road). See tools/README.md to move it.

## 15. References

- SkyCraft: https://github.com/chasmlol/SkyCraft
- SKSE / CommonLibSSE-NG / Address Library (Skyrim SE plugin stack)
- MSCLoader (My Summer Car mod loader)
- PlayMaker FSM viewers for Unity mods
