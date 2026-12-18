using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The player half of the link, next to LinkHost:
    //  - feeds InputShim from Skyrim's InputState, so MSC's own scripts walk, look and crouch;
    //  - takes the anchor from WorldspaceChange and builds the collision island from Skyrim's
    //    CollisionChunk messages, one MeshCollider per chunk, dropping chunks the player left behind;
    //  - holds the player at a new anchor until the ground there has arrived, then puts it down;
    //  - writes PlayerState (Skyrim world space) every frame, valid only while Skyrim has handed
    //    the player over and the player stands on the current anchor's island, with the camera's
    //    pose (lean, reach, zoom) for Skyrim's first-person camera, or MSC's chase camera's
    //    (ChaseCamera, F8 in Skyrim) while that is on;
    //  - sends MSC's interaction text (LookAtText) and subtitle line (Subtitle) to Skyrim when they
    //    change, and its needs with every pose;
    //  - runs the vehicles (VehicleLink) on the same island, all drawn in Skyrim: the van on the
    //    player's right, or at the spot the anchor names (the garage); the Jonnez moped, the Kekmet
    //    tractor and the Gifu truck only once called, parked in front of the player, then left where
    //    they are (a call brings the van the same way, to wherever the player stands); the Satsuma
    //    stays in MSC's garage until its bay's move or a call; the van, the Kekmet, the Gifu and the
    //    Satsuma burn their fuel, fill up at Skyrim's dwemer oil pumps for gold and, called dry, are
    //    towed onto one (FuelLink);
    //  - does what Skyrim's Workshop menu asks (a Workshop message: call a vehicle, fill the needs,
    //    build the Satsuma or get it ready; WorkshopOrders has its refusals) and answers WorkshopDone;
    //  - puts what the player carries into Skyrim's inventory and uses it from there (Y, keys 3 to 8),
    //    and keeps MSC's cigarettes and Skyrim's the same (PocketLink);
    //  - reports the physics items around the player (ItemLink), whose models ModelSender sends;
    //  - stocks the garage's shelves with store items once per save (ShelfStocker);
    //  - puts Skyrim's actors near the player on the island as capsules and sends MSC's punches
    //    that land on them (ActorLink); H honks the driven vehicle, scattering them (VehicleHorn);
    //  - shares MSC's first-person layer (hands, drinks, tools in hand) with Skyrim (HandLayerSender);
    //  - keeps MSC's own blackouts (drunk pass-out, knockout) from moving its player while the link is
    //    up (PassOutGuard) and blacks him out its own way, for Skyrim to wake him somewhere (BlackoutLink);
    //  - keeps MSC's player alive while handed over and sends what it would have died of as
    //    PlayerDamage (DeathGuard), plays MSC's death sound on PlayerDeath, and sends MSC's blood
    //    overlay for Skyrim's death ahead of time;
    //  - yells "Perkele!" (or another swear) when the player shouts in Skyrim, grunts or swears when
    //    Skyrim hurts it or the van hits someone (PlayerVoice), and dashes it forward for Whirlwind
    //    Sprint (ShoutDash);
    //  - sends what the player drinks, smokes and eats for Skyrim to heal by (ConsumeWatch);
    //  - keeps MSC's state with Skyrim's saves and puts it back when one loads (SaveSync).
    public unsafe class PlayerLink : MonoBehaviour
    {
        // Drop the player this far above the ground so it never starts inside the collider.
        const float SpawnClearance = 0.05f;
        // Chunks further than this (in chunks, either axis) from the player's are dropped. Skyrim
        // streams 2 around the player and 2 around a point up to 2 ahead of it while driving, and
        // forgets a chunk once it is more than 3 from both, so it always resends what's dropped here.
        const int KeepRadius = 6;
        // Rays looking for the ground under a new anchor start this far above it.
        const float GroundSearch = 50f;
        // How often CatchFall looks, and how far above the feet a surface may be and still count
        // as the one the player stands on.
        const float FallCheckEvery = 0.25f;
        const float FallSlack = 0.3f;
        const float ThrownDistance = 6f;
        // On foot, rising faster than LaunchSpeed means the island threw the player (the controller
        // pushed out of a vertical face or the edge of a hole), and CatchLaunch puts it back where it
        // last stood. Measured in game: a sprint jump leaves at 8-13 m/s, a step-up is up to StepUp in
        // one physics step (25 m/s at 50 Hz), throws were 30-130 m/s. CatchFall puts the player back there too
        // when no island surface is left under the feet, if that spot is within GroundedReach.
        const float LaunchSpeed = 30f;
        // How high a step the controller climbs while MSC plays the player for Skyrim: Skyrim's rocks
        // and rubble are lumpier than MSC's ground, and the player got stuck on them. MSC's own comes
        // back when Skyrim takes the player.
        const float StepUp = 0.5f;
        const float GroundedReach = 25f;

        readonly Island island = new Island();
        public Island IslandNow => island;  // the spike's probes, for Skyrim x y in their lines
        readonly InputFrame input = new InputFrame();
        bool inputStale;
        readonly PunchButton punch = new PunchButton();
        readonly BlockButton block = new BlockButton();
        readonly ThrowCharge charge = new ThrowCharge();
        readonly ThrowWindUp windUp = new ThrowWindUp();
        readonly KeyRemap remap = new KeyRemap();
        readonly PauseClock clock = new PauseClock();
        readonly ShoutDash dash = new ShoutDash();
        Vector3 dashDirection;  // flat, the way the player faced when it shouted
        ChaseCamera chase;
        DebugView debugView;
        string shotPath;  // F11's PNG for MSC's view (ScreenshotEvent), saved at the end of this LateUpdate
        int hitKey = (int)KeyCode.H;  // MSC's Hit binding, read once the player is found
        int watchKey = (int)KeyCode.U;  // MSC's Watch binding, likewise
        Action<string> log;
        VehicleLink van, moped, kekmet, gifu;
        // The Satsuma: drawn from its parts (SatsumaParts) and driven like the others once MSC lets it run (its
        // key, fuel, calls with \, snapshots). It stays in MSC's garage with its parts (LeftAlone) until the
        // Satsuma bay's move (GarageMover) brings it, "satsuma here" or a call. MSC's weight; while
        // Skyrim has handed it over, the van's kind of tune and its low parts passing through the island (VehicleTune.Satsuma).
        VehicleLink satsuma;
        SatsumaParts satsumaParts;
        SatsumaReady ready;
        SatsumaUpkeep upkeep;  // the Satsuma doesn't wear out (SatsumaWear)
        SatsumaRepair repair;  // its body and suspension, as Fleetari's shop repairs them
        AutoDrive autoDrive;
        VehicleLink[] vehicles;
        BeerGift beer;  // spike "beer" only
        ShelfStocker shelves;
        GarageMover garage;  // the Satsuma bay: its one-time move and the garage board
        FuelLink fuel;
        PocketLink pocket;
        JunkLink junk;
        ModelSender models;
        TeimoVoice teimo;
        StallGoods stall;
        TeimoMoves teimoMoves;
        ItemLink items;
        PartLink parts;
        ToolLink tools;
        JackHandle jackHandle;
        readonly BoltFocus bolt = new BoltFocus();
        ParticleLink particles;
        ActorLink actors;
        FingerLink finger;
        PlayerVoice voice;
        VehicleHorn horn;
        bool hornHeld;  // H held while driving, read by FeedInput before it is kept from MSC
        HandLayerSender hands;
        MscMenuLink menu;  // MSC's options menu shown in Skyrim (F1)
        LookAtProbe probe;  // logs why MSC's look-at prompt is missing, if it is
        ReleaseGuard releases;  // MSC's states still waiting for a mouse button let go
        SaveSync saves;
        RestLink rest;
        BlackoutLink blackout;
        Collider asphalt;  // MSC's road (tag Concrete), found by LogSurfaces
        Collider groundTemplate;  // MSC ground the island chunks copy layer, tag and material from

        GameObject islandObject;
        readonly Dictionary<long, GameObject> chunks = new Dictionary<long, GameObject>();
        // An island chunk's collider made or given a new mesh (VehicleTune's ClearParts makes a tuned car's low parts pass
        // through it).
        public static event Action<Collider> ChunkBuilt;
        // Draws the chunks, flat-shaded and colored by slope (green flat, red at 60 degrees and
        // steeper, ramps over lips blue, Skyrim's roads bluish green), to compare the island with
        // Skyrim's ground: while MSC has the player (DebugView), or spike "island show|hide".
        public static bool ShowIsland;
        // The ramps over short steps on roads (Fillets): off, they bumped the vehicles more than they
        // helped and stood up as walls in gateways. Spike "island ramps on|off" to compare.
        public static bool RoadRamps;
        // The smooth skin over the roads (RoadSkin), so the cars don't hop from facet to facet at
        // speed. Spike "island skin on|off" to compare.
        public static bool RoadSkins = true;
        static Material islandMaterial;
        // Where each chunk mesh's ramps (Fillets) start in its triangle list; drawn blue.
        static readonly Dictionary<Mesh, int> filletFrom = new Dictionary<Mesh, int>();
        // Each chunk mesh's road triangles (CollisionChunk.Roads), in the chunk's own space.
        static readonly Dictionary<Mesh, float[]> roadsOf = new Dictionary<Mesh, float[]>();
        // Where each chunk mesh's road skin (RoadSkin) starts in its triangle list, after its ramps.
        static readonly Dictionary<Mesh, int> skinFrom = new Dictionary<Mesh, int>();
        // The skin's heights on the chunks' borders (RoadSkin.Seams), for this anchor and build.
        RoadSkin.Seams seams;
        // How many of each chunk mesh's vertices are the ground's own, before its ramps and skin.
        static readonly Dictionary<Mesh, int> vertexFrom = new Dictionary<Mesh, int>();
        float nextPrune;
        uint placedGeneration;  // island generation the player was put down for; 0 = none
        uint holdingGeneration;  // generation the player is held for while its ground loads
        float holdSince;
        float nextFallCheck;
        float lastThrownLog = -10f;
        bool holdLogged;
        Behaviour motor;
        bool motorDisabled;
        bool lastOwned;
        float nextMenuClose;

        Transform player;
        Transform fpsCamera;
        Camera viewCamera;  // the camera MSC renders with, below fpsCamera
        string lookAtSent;  // interaction prompt Skyrim last got (flags:text); null = send it again
        string subtitleSent;  // subtitle Skyrim last got; null = send it again
        string gearSent;      // gear text Skyrim last got; null = send it again
        HutongGames.PlayMaker.FsmFloat[] needs;  // PlayerState.needs globals, in Wire.Need* order

        static readonly string[] NeedGlobals =
        {
            "PlayerThirst", "PlayerHunger", "PlayerStress", "PlayerUrine", "PlayerFatigue", "PlayerDirtiness", "PlayerDrunk",
        };
        CharacterController controller;
        PlayMakerFSM crouch;
        PlayMakerFSM functions;  // PlayerFunctions (finger, fist, watch), on fpsCamera

        uint fixedFrame;
        CrashSensor crash;
        bool playing;  // as of the last LateUpdate: MSC owns the player and it stands on the current island
        bool haveLastFeet;
        Vector3 lastFeet;
        Vec3 velocity;  // Skyrim units per second
        bool haveGrounded;  // lastGrounded is where the player last stood on foot, on the current island
        Vector3 lastGrounded;
        readonly StepSmoother steps = new StepSmoother();  // the eye's height over stairs (StepWalk)
        float groundedAt;  // Time.time the player last stood on something on foot
        bool haveWalkFeet;
        Vector3 walkFeet;  // feet as of the last LateUpdate, for StepWalk

        public void Init(Action<string> log)
        {
            this.log = log;
            InputShim.Feed = FeedInput;
            Func<Vector3, Vector3?> ground = p => { Vector3 g; return FindGround(p, out g) ? g : (Vector3?)null; };
            Func<int, int, bool> hasChunk = (x, y) => chunks.ContainsKey(CollisionChunk.KeyOf(x, y));
            van = new VehicleLink("HAYOSIKO(1500kg, 250)", "Hayosiko", new Vector3(3.5f, 0f, 2f), Wire.VehicleHayosiko, false, "PlayerKeyHayosiko", VehicleTune.Van, island, ground, hasChunk, log, new Vector3(0f, 0f, 6f));
            moped = new VehicleLink("JONNEZ ES(Clone)", "Jonnez", new Vector3(0f, 0f, 2.5f), Wire.VehicleJonnez, true, null, VehicleTune.Moped, island, ground, hasChunk, log);
            kekmet = new VehicleLink("KEKMET(350-400psi)", "Kekmet", new Vector3(0f, 0f, 4.5f), Wire.VehicleKekmet, true, null, VehicleTune.Kekmet, island, ground, hasChunk, log);
            // The Gifu is 8.6 m long, 4.8 m of it behind its origin: parked well ahead, on flat ground under all of it.
            gifu = new VehicleLink("GIFU(750/450psi)", "Gifu", new Vector3(0f, 0f, 8f), Wire.VehicleGifu, true, "PlayerKeyGifu", VehicleTune.Gifu, island, ground, hasChunk, log);
            gifu.ParkHalfSize = new Vector2(1.3f, 4.6f);
            gifu.TankSize = 300f;  // its tank has no MaxCapacity; its cap trigger reads MaxCapacity=300 once its FSM is up
            satsuma = new VehicleLink(SatsumaModel.ObjectName, SatsumaModel.Name, new Vector3(0f, 0f, 5f), Wire.VehicleSatsuma, true, "PlayerKeySatsuma", VehicleTune.Satsuma, island, ground, hasChunk, log);
            satsuma.LeftAlone = true;
            satsuma.TankPath = SatsumaModel.TankPath;
            satsuma.Petrol = true;
            vehicles = new[] { van, moped, kekmet, gifu, satsuma };
            satsumaParts = new SatsumaParts(log);
            ready = new SatsumaReady(log);
            upkeep = new SatsumaUpkeep(log);
            repair = new SatsumaRepair(log);
            autoDrive = new AutoDrive(log);
            satsuma.Exclude = t => satsumaParts.Excluded(t);
            satsuma.HeldByBuild = () => satsumaParts.Holding;
            satsumaParts.YieldHold = satsuma.YieldHold;
            satsumaParts.KeepHeld = satsuma.KeepHeld;
            satsumaParts.TakeKept = satsuma.Release;
            satsumaParts.PlayerIn = () => player != null && satsuma.Carries(player);
            beer = new BeerGift(log);
            shelves = new ShelfStocker(island, ground, log);
            garage = new GarageMover(island, ground, () => satsuma, () => vehicles, () => player, log);
            moped.EndlessFuel = true;
            fuel = new FuelLink(island, log);
            junk = new JunkLink(island, log);
            pocket = new PocketLink(junk, log);
            models = new ModelSender(this, log);
            items = new ItemLink(island, models, ground, log);
            parts = new PartLink(island, log);
            tools = new ToolLink(island, log);
            jackHandle = new JackHandle(log);
            items.KeptRestored = garage.Restored;
            items.KeptCarry = garage.Carry;
            particles = new ParticleLink(island, models, () => Array.ConvertAll(vehicles, v => v.Car), log);
            actors = new ActorLink(island, charge, log, what => voice.Swear(what));
            finger = new FingerLink(log);
            voice = new PlayerVoice(log);
            teimo = new TeimoVoice(island, log);
            teimoMoves = new TeimoMoves(log);
            teimo.Moves = teimoMoves;
            stall = new StallGoods(island, ground, teimo, what => voice.Swear(what), log);
            horn = new VehicleHorn(log);
            chase = new ChaseCamera(log);
            debugView = new DebugView(SetIslandVisible, log);
            hands =new HandLayerSender(log);
            probe = new LookAtProbe(log);
            releases = new ReleaseGuard(log);
            menu = new MscMenuLink(log);
            crash = new CrashSensor(log);
            DeathGuard.Install(log);
            ConsumeWatch.Install(log);
            saves = new SaveSync(island, vehicles, items, () => playing, () => player, log);
            saves.CaptureHung = () =>
            {
                satsuma.Find();
                satsumaParts.Attach(satsuma.Car);
                return satsumaParts.Hung();
            };
            saves.Refit = hung => StartCoroutine(AfterLoad("refit", goOn => satsumaParts.Refit(hung, garage.PutOnSlot, goOn)));
            saves.CaptureBuild = s =>
            {
                satsuma.Find();
                satsumaParts.Attach(satsuma.Car);
                satsumaParts.CaptureBuild(s);
            };
            saves.Rebuild = s => StartCoroutine(RestoreAfterLoad(s));
            saves.OnStand = () => satsumaParts.OnStand;
            saves.Restand = stand =>
            {
                satsuma.Find();
                satsumaParts.Attach(satsuma.Car);
                satsumaParts.Restand(stand);
            };
            rest = new RestLink(log);
            blackout = new BlackoutLink(log);
        }

        // Spike "autodrive x y ... [kmh=15]" / "autodrive off" (AutoDrive).
        public void AutoDriveCommand(string args) => autoDrive.Set(args);

        // Spike "upkeep on|off" (SatsumaUpkeep).
        public void UpkeepCommand(bool on) => upkeep.Paused = !on;

        // A beer case next to the player (spike command "beer").
        public void GiveBeer(int count) => beer.Give(count);

        // Spike command "pocket <key>": a pocket key press (Y, 3..8).
        public void PressPocketKey(int keyCode) => pocket.Press(keyCode);
        public void HoldPocketKind(int kind) => pocket.Hold(kind);

        // Spike "shout 0|1": what PlayerShout plays (1 = Unrelenting Force).
        public void Yell(uint shout, uint words) =>
            voice.Shout(shout == 0x13E07 ? Wire.ShoutUnrelentingForce : Wire.ShoutOther, shout, words, "spike");

        // Spike "hurt <cause> [damage]": what PlayerHurt plays (Wire.Hurt*: 0 hit, 1 blocked, 2 fall, 3 crash, 4 low).
        public void Hurt(uint cause, float damage) => voice.Hurt(cause, damage, "spike");

        // Spike "intro <cue>": what IntroCue plays (Wire.Intro*: 1 blackout, 2 wake).
        public void Intro(uint cue) => voice.Intro(cue, "spike");

        // Spike "teimo say <variation>": one of Teimo's lines, from where the player stands.
        public void TeimoSay(string name) => teimo.Say(name, null);
        public TeimoMoves TeimoMoves => teimoMoves;  // the spike's "teimo play"
        // The spike's "teimo pose" and "teimo shift": he's read again at his next ask, even under a key read
        // before (Skyrim draws the newest model of his name, so an older id handed out again wouldn't reach it).
        public void TeimoReadAgain() => models?.Renew(TeimoModel.Key);
        public StallGoods Stall => stall;  // the spike's "shop"

        // Spike "garage restart" (GarageMover.SimulateRestart).
        public void GarageCommand(string what)
        {
            if (what == "restart") garage.SimulateRestart();
            else log("garage: spike commands: restart");
        }

        // Spike command "satsuma": "satsuma" lists its parts, "satsuma here" brings it in front of the
        // player as it is, "satsuma half" puts half its parts on, "satsuma full" builds and bolts a whole stock car
        // ("satsuma full loose": its bolts turned out again at the end; "satsuma full probe": with the watch and probe
        // lines; "satsuma full noengine": its engine built on its block but left loose, for the hoist), "satsuma bare"
        // takes them off, "satsuma ready" builds it whole and makes it run as far as MSC allows (SatsumaReady),
        // "satsuma tip [degrees]" rolls it onto its side (90) or roof (180) to fall where it stands (for the call's test),
        // "satsuma take <part>, <part>; <part>" puts only those loose parts on the loose engine block, a group at a time (SatsumaParts.Take),
        // "satsuma hang" hangs that block from the hoist's hook as MSC's Hook leaves it, "satsuma remove <words>" takes the parts named like that off, "satsuma halfmount <words>" leaves them half
        // mounted as a handover did in the playtest (SatsumaParts.HalfMount, for testing the recovery), "satsuma fuel <litres>" sets its tank's level as
        // the fuel the money didn't cover is taken back (VehicleLink.SetFuel) and "satsuma tank" logs the tank's floats.
        // "satsuma repair" repairs it as Fleetari's shop does (RepairSatsuma; "satsuma repair check" only logs the dented
        // panels and the undamaged meshes found for them), and for testing that, "satsuma dent [words]" dents its panels
        // (those named like that) and bends a corner, "satsuma break <words>" damages the fitted parts named like that and
        // "satsuma upkeep on|off" turns the upkeep on or off (SatsumaWear.Enabled), so it doesn't mend them first.
        public void SatsumaCommand(string what)
        {
            satsuma.Find();
            satsumaParts.Attach(satsuma.Car);
            if (what == "repair") { RepairSatsuma(); return; }
            if (what == "repair check")
            {
                if (satsuma.Car == null) log("satsuma repair check: no Satsuma");
                else repair.Panels(satsuma.Car, true);
                return;
            }
            if (what == "dent" || what.StartsWith("dent ")) { repair.Dent(satsuma.Car, what.Substring(4).Trim()); return; }
            if (what.StartsWith("break ")) { upkeep.Break(satsuma.Car, what.Substring(6).Trim()); return; }
            if (what == "upkeep on" || what == "upkeep off")
            {
                SatsumaWear.Enabled = what == "upkeep on";
                log($"satsuma: upkeep {(SatsumaWear.Enabled ? "on" : "off")}");
                return;
            }
            if (what.StartsWith("remove ")) { ready.Remove(satsuma.Car, what.Substring(7)); return; }
            float litres;
            if (what.StartsWith("fuel ") && float.TryParse(what.Substring(5), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out litres))
            {
                satsuma.SetFuel(litres);
                log($"satsuma: fuel set to {litres:0.##}:{satsuma.TankFloats()}");
                return;
            }
            if (what == "tank") { log($"satsuma: tank:{satsuma.TankFloats()}"); return; }
            if (what == "tip" || what.StartsWith("tip "))
            {
                // Rolled about its length (90 degrees by default: onto its right side; 180 onto its roof) a metre above
                // where it stands, to fall there (over the bay's pit: into it, as a playtest's load left it), for testing
                // the call (SatsumaCall). On its side it can roll back onto its wheels as it lands; on its roof it stays.
                var car = satsuma.Car;
                if (car == null) { log("satsuma: no Satsuma to tip"); return; }
                float degrees = 90f;
                if (what.Length > 4) float.TryParse(what.Substring(4), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out degrees);
                float stood = satsumaParts.LeaveStand();  // a car up on a build's stand is thrown off it, from where it lay
                satsuma.SetDown(car.position + Vector3.up * (1f - stood), car.rotation * Quaternion.Euler(0f, 0f, -degrees));
                log($"satsuma: tipped {degrees:0} degrees at ({car.position.x:0.00},{car.position.y:0.00},{car.position.z:0.00})");
                return;
            }
            if (satsumaParts.Busy && what != "here" && what != "")
            {
                log($"satsuma: still building, \"satsuma {what}\" not started");  // two at once take the hand and the parts from each other
                return;
            }
            if (what.StartsWith("halfmount ")) { satsumaParts.HalfMount(what.Substring(10)); return; }
            if (what == "hang") { satsumaParts.Hang(satsuma.Car); return; }
            if (what.StartsWith("take ")) { StartCoroutine(satsumaParts.Take(what.Substring(5).Split(';'))); return; }
            switch (what)
            {
                case "here":
                    if (player == null) log("satsuma: no player");
                    else satsuma.Summon(player, Feet());
                    break;
                case "half": StartCoroutine(satsumaParts.Assemble(SatsumaModel.HalfBuilt)); break;
                case "full": StartCoroutine(satsumaParts.AssembleAll()); break;
                case "full loose": StartCoroutine(satsumaParts.AssembleAll(true)); break;
                case "full probe": StartCoroutine(satsumaParts.AssembleAll(false, true)); break;
                case "full noengine": StartCoroutine(satsumaParts.AssembleAll(false, false, false)); break;
                case "bare": StartCoroutine(satsumaParts.Strip()); break;
                case "ready": StartCoroutine(satsumaParts.Building(satsumaParts.UnderHold(ready.Ready(() => satsuma.Car, satsumaParts.AssembleAll(), satsumaParts.Assemble)))); break;
                default: satsumaParts.Dump(); break;
            }
        }

        // Repair the Satsuma (Workshop menu "Repair the Satsuma", spike command "satsuma repair"): what Fleetari's
        // shop does, free. Its dented panels go back to undamaged (SatsumaRepair), its suspension straight and every part fitted to it
        // fresh and undamaged (SatsumaUpkeep.Repair); parts that came off stay off. Skyrim gets the new look: the
        // body's model read again under a new id, the parts asked again. Refused while the car moves (a panel put back
        // could reach into what it rests against, and the physics would shove the car out of it). hud: the menu's
        // way, which shows Skyrim a line (FuelLink.Flash) and is true only when something was repaired.
        public bool RepairSatsuma(bool hud = false)
        {
            satsuma.Find();
            var car = satsuma.Car;
            if (car == null)
            {
                log("satsuma repair: no Satsuma");
                if (hud) fuel.Flash(SatsumaRepairPlan.NoCarHudLine);
                return false;
            }
            var body = car.GetComponent<Rigidbody>();
            if (body != null && !SatsumaRepairPlan.Still(body.velocity.magnitude, body.angularVelocity.magnitude))
            {
                log(SatsumaRepairPlan.MovingLine(body.velocity.magnitude));
                if (hud) fuel.Flash(SatsumaRepairPlan.MovingHudLine);
                return false;
            }
            int panels = 0, corners = 0, parts = 0;
            try
            {
                panels = repair.Panels(car);
                corners = repair.Suspension(car);
                parts = upkeep.Repair(car);
                log(SatsumaRepairPlan.DoneLine(panels, corners, parts, repair.Unmatched));
                if (hud) fuel.Flash(SatsumaRepairPlan.HudLine(panels, corners, parts, repair.Unmatched));
                return SatsumaRepairPlan.Repaired(panels, corners, parts);
            }
            catch (Exception e)
            {
                log($"satsuma repair: stopped by an error, {repair.Swapped} panels put back before it: {e}");
                if (hud) fuel.Flash(SatsumaRepairPlan.ErrorHudLine);
                // What it fixed before the error stays fixed (and is drawn again below), so the menu says done for it.
                return repair.Swapped > 0 || SatsumaRepairPlan.Repaired(panels, corners, parts);
            }
            finally
            {
                if (repair.Swapped > 0)  // what was put back before an error is the new look too
                {
                    models.Renew(SatsumaModel.Name);
                    satsumaParts.LookAgain();
                }
            }
        }

        // Spike commands "textures" (read an object's model and log it) and "items" (what Skyrim gets).
        public void InspectModel(string name) => models.Inspect(name);
        public void ModelsAgain(bool cold) => models.Again(cold);
        public void DumpItems() => items.Dump();
        public void DumpParts(string word) => parts.Dump(word);

        // A load's Satsuma work (SatsumaParts.Refit: the parts that came off since the save put on again; SatsumaParts.Restore:
        // the car put back as built at the save, after a load in another MSC run) once the car and the items have had a
        // moment on the new island, MSC has Kumpo and his hand is empty (both hold each part in it) and no build is running
        // (it would take the hand); for the restore (awayToo), the car isn't put away in another space either (Kumpo went
        // into an interior with it). Dropped when another load comes meanwhile (its own follows), and stopped between
        // steps once Kumpo is handed back, another load comes or (the restore) the car is put away.
        const float RefitWaitMax = 120f;

        System.Collections.IEnumerator AfterLoad(string what, Func<Func<bool>, System.Collections.IEnumerator> work, float waitMax = RefitWaitMax,
            bool awayToo = false)
        {
            int load = saves.Loads;
            Func<bool> away = () => awayToo && satsuma.PutAwayElsewhere;
            // Checked again between parts. MSC saving its own game (SelfSave) stops a pass there too: its save waits for it.
            Func<bool> goOn = () => playing && saves.Loads == load && !HandHolds() && !away() && !SelfSaveWants();
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 2f || satsumaParts.Busy || !playing || HandHolds() || away() || SelfSaveWants())
            {
                if (saves.Loads != load) yield break;
                if (Time.realtimeSinceStartup - start > waitMax)
                {
                    log($"satsuma: {what} after the load: not done, after {waitMax:0} s still {(!playing ? "Skyrim has Kumpo" : satsumaParts.Busy ? "building" : away() ? "the Satsuma in another space" : SelfSaveWants() ? "MSC saving its game" : "something in Kumpo's hand")}");
                    yield break;
                }
                yield return null;
            }
            satsuma.Find();
            satsumaParts.Attach(satsuma.Car);
            var steps = work(goOn);
            passesRunning++;
            try
            {
                while (steps.MoveNext()) yield return steps.Current;
            }
            finally { passesRunning--; }
        }

        // A refit or restore pass putting parts on the Satsuma now (SelfSave waits for it before MSC saves its game).
        int passesRunning;
        public bool RestorePassRunning => passesRunning > 0;

        static bool SelfSaveWants()
        {
            var selfSave = LinkHost.SelfSave;
            return selfSave != null && selfSave.Wants;
        }

        // A load from another MSC run puts the Satsuma back as built at the save (SatsumaParts.Restore). Each pass waits
        // while the car is put away in another space and starts once the player is back there (in MSC's garage at once).
        // A pass that didn't start (Kumpo kept in Skyrim) is waited for again until another load; one that stopped between
        // parts (Kumpo handed back, something in his hand, the car put away) is carried on once he is free, up to
        // RestoreTries passes that ran, each waiting up to RestoreResumeMax. The bolt stages are put back after every pass,
        // stopped or not (a stopped pass only turns bolts in, except the last one tried: nothing comes after it). Then the
        // Satsuma's parking brake is set as saved when its lever wasn't on at the load (unless Kumpo sits in it or it
        // moves). Until the restore is done, a save writes the build as the load had it (SaveSync.BuildPutBack); done, given
        // up after RestoreTries passes or ended by an exception, a save writes the car as it is. Another load ends it too.
        const int RestoreTries = 10;
        const float RestoreResumeMax = 600f;

        // When the restore's first pass began (real seconds, -1 before it did) and whether MSC's sound was muted for one.
        float restoreBegan = -1f;
        bool restoreMuted;

        // The restore with MSC's sound groups muted while a pass runs (RestoreAudio) and unmuted however it ends, and
        // its duration logged.
        System.Collections.IEnumerator RestoreAfterLoad(Snapshot s)
        {
            restoreBegan = -1f;
            restoreMuted = false;
            var owner = new object();  // this run's mute (RestoreAudio): another run ending can't unmute it
            var steps = RestoreAfterLoadSteps(s, owner);
            try
            {
                while (steps.MoveNext()) yield return steps.Current;
            }
            finally
            {
                RestoreAudio.Unmute(owner, log);
                if (restoreBegan >= 0f)
                    log($"satsuma: restore after the load took {Time.realtimeSinceStartup - restoreBegan:0.0} s"
                        + (restoreMuted ? ", MSC's sound muted while it ran" : ""));
            }
        }

        System.Collections.IEnumerator RestoreAfterLoadSteps(Snapshot s, object owner)
        {
            int load = saves.Loads;
            Func<bool> keepOn = () => saves.Loads == load;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 2f)  // the load's vehicles placed (or put away) first
            {
                if (!keepOn()) yield break;
                yield return null;
            }
            satsuma.Find();
            bool leverAtLoad = satsuma.HasParkingBrake;  // its brake was put back with the load then
            int ranPasses = 0;
            for (int wait = 1; ; wait++)
            {
                satsuma.Find();
                if (satsuma.PutAwayElsewhere)
                {
                    log("satsuma: restore after the load: waits for the Satsuma (left in another space)");
                    while (satsuma.PutAwayElsewhere)
                    {
                        if (!keepOn()) yield break;
                        yield return null;
                    }
                }
                bool ran = false;
                bool last = ranPasses == RestoreTries - 1;
                var steps = AfterLoad("restore", goOn =>
                    {
                        ran = true;
                        if (restoreBegan < 0f) restoreBegan = Time.realtimeSinceStartup;
                        if (RestoreAudio.Mute(owner, log)) restoreMuted = true;
                        return satsumaParts.Restore(s, goOn, keepOn, last);
                    },
                    wait == 1 ? RefitWaitMax : RestoreResumeMax, true);
                bool failed = false;
                while (true)
                {
                    bool more;
                    try { more = steps.MoveNext(); }
                    catch (Exception e) { log($"satsuma: restore after the load: stopped by an error: {e}"); failed = true; break; }
                    if (!more) break;
                    yield return steps.Current;
                }
                RestoreAudio.Unmute(owner, log);  // not while it waits for Kumpo
                if (!keepOn()) yield break;
                if (failed) { saves.BuildPutBack(); yield break; }
                if (ran) ranPasses++;
                if (ran && !satsumaParts.RestoreUnfinished) break;
                if (ranPasses >= RestoreTries)
                {
                    log($"satsuma: restore after the load: given up after {RestoreTries} passes, saves keep the car as it is");
                    break;
                }
                log($"satsuma: restore after the load: {(ran ? "carries on" : "tries again")} once Kumpo is free ({ranPasses} of {RestoreTries} passes)");
            }
            if (!leverAtLoad)
                foreach (var b in s.Vehicles)
                    if (b.Name == satsuma.ObjectName)
                    {
                        try { satsuma.RestoreParkingBrake(b); }
                        catch (Exception e) { log($"satsuma: restore after the load: parking brake not put back: {e.Message}"); }
                    }
            saves.BuildPutBack();
        }

        // The Workshop's Satsuma call, on foot: the Satsuma in front of Kumpo upright with its parts on
        // (VehicleLink.SummonClear), unless SatsumaCall refuses: a build or a load's refit running (both SatsumaParts.Building), on the jack, under the hoist, held on a
        // stand. Lying on its side it can't be on the jack or under the hoist: those aren't asked. Dry, it comes as long
        // as it is near (an unstick); further off the fuel rules call it (FuelLink.Call: towed to a pump or refused).
        // False when it was refused at once (the line says why).
        bool CallSatsuma()
        {
            satsuma.Find();
            var car = satsuma.Car;
            if (car == null || player == null) { log("vehicle: no Satsuma in MSC to call"); return false; }
            bool onJack = false, underHoist = false;
            if (!Upright.Rolled(car.up.y)) tools.At(car, satsuma.ParkHalfSize, out onJack, out underHoist);
            var refusal = SatsumaCall.Check(seated: satsuma.Carries(player), building: satsumaParts.Busy, onJack: onJack,
                underHoist: underHoist, onStand: satsuma.HeldByOther);
            if (refusal != SatsumaCall.Refusal.None)
            {
                log($"vehicle: not calling the Satsuma: {refusal}");
                fuel.Flash(SatsumaCall.Line(refusal));
                return false;
            }
            var feet = Feet();
            var who = player;
            Func<bool> come = () =>
            {
                if (satsuma.SummonClear(who, feet)) return true;
                log($"vehicle: not calling the Satsuma: {SatsumaCall.Refusal.NoRoom}");
                fuel.Flash(SatsumaCall.Line(SatsumaCall.Refusal.NoRoom));
                return false;
            };
            if (SatsumaCall.Unstick((car.position - feet).magnitude)) return come();
            return fuel.Call(satsuma, player, feet, come);  // further off a dry one is towed or refused; with fuel it comes the same way
        }

        // The Workshop's call of the van, the moped, the Kekmet or the Gifu, on foot (FuelLink.Call): refused with a line
        // when no spot around Kumpo is clear of other vehicles and the island's statics (VehicleLink.NoRoom).
        bool CallVehicle(VehicleLink v)
        {
            var feet = Feet();
            var who = player;
            return fuel.Call(v, player, feet, () =>
            {
                if (v.Summon(who, feet)) return true;
                if (v.NoRoom) fuel.Flash($"No room for the {v.Name} here: move to open ground");
                return false;
            });
        }

        // An entry of Skyrim's Workshop menu (WorkshopOrders): refused with a line, or done here, then answered
        // with WorkshopDone for Skyrim (the test kit waits on it). The calls are the old call keys' code.
        void OnWorkshop(byte[] payload, int size)
        {
            uint generation, action;
            if (!WorkshopOrders.Decode(payload, size, out generation, out action))
            {
                log($"workshop: malformed Workshop ({size} bytes)");
                return;
            }
            bool driving = player != null && Driven() != null;
            // Picked for an island Skyrim has since moved on from (a handover or a load in between): refused, as
            // GarageMover drops a stale GarageBay, so nothing lands by an anchor that is gone.
            var refusal = generation != island.Generation
                ? WorkshopOrders.StaleLine
                : WorkshopOrders.Refusal(action, playing && player != null, driving, satsumaParts.Busy, HandHolds());
            int said = fuel.Flashes;
            bool ok = refusal == null;
            if (ok) ok = DoWorkshop(action);
            else if (refusal.Length > 0) fuel.Flash(refusal);
            if (!ok && fuel.Flashes == said) fuel.Flash(WorkshopOrders.FailedLine);  // never silent
            log($"workshop: {WorkshopOrders.Name(action)}: {(ok ? "done" : refusal != null && refusal.Length > 0 ? refusal : "not done")}");
            if (ok)
            {
                var line = WorkshopOrders.DoneLine(action);
                if (line != null) fuel.Flash(line);
            }
            var done = WorkshopOrders.Done(generation, action, ok);
            var bytes = new byte[sizeof(WorkshopDone)];
            fixed (byte* p = bytes) *(WorkshopDone*)p = done;
            var link = LinkHost.Current;
            if (link == null || !link.Send(MessageType.WorkshopDone, bytes, bytes.Length)) log("workshop: WorkshopDone didn't fit in the ring");
        }

        bool DoWorkshop(uint action)
        {
            switch (action)
            {
                case Wire.WorkshopCallVan: return CallVehicle(van);
                case Wire.WorkshopCallMoped: return CallVehicle(moped);
                case Wire.WorkshopCallKekmet: return CallVehicle(kekmet);
                case Wire.WorkshopCallGifu: return CallVehicle(gifu);
                case Wire.WorkshopCallSatsuma: return CallSatsuma();
                case Wire.WorkshopFillNeeds: return FillNeeds();
                case Wire.WorkshopBuildSatsuma: return BuildSatsuma("full");
                case Wire.WorkshopReadySatsuma: return BuildSatsuma("ready");
                case Wire.WorkshopRepairSatsuma: return RepairSatsuma(hud: true);
                case Wire.WorkshopFixTyres: return FixTyres();
                default: return CarStuff.IsSpawn(action) && Spawn(CarStuff.For(action));
            }
        }

        // The Workshop's "Fix the tyres": every rim in the scene, fitted or loose.
        bool FixTyres()
        {
            satsuma.Find();
            var tyres = Tyres.Fix(UnityEngine.Object.FindObjectsOfType<PlayMakerFSM>(), satsuma.Car);
            log(tyres.Count > 0 ? "workshop: tyres " + string.Join(", ", tyres.ToArray()) : "workshop: no tyres in MSC");
            return tyres.Count > 0;
        }

        // The Workshop's "Spawn car stuff" and "Bring the spanner set", in front of Kumpo: a store good from MSC's spawner,
        // or one of the bay's tools (MSC has one of each, so that one comes, or a new one when it's gone). False when
        // nothing came.
        const float ToolAhead = 2f;  // meters: the hoist is over a meter long

        const float UprightRoom = 1f;    // meters around that spot, UprightRoomUp over the floor, with nothing solid in
        const float UprightRoomUp = 1.3f;
        const float SmallRoom = 0.35f;   // and for the spanner set, which lies on the floor
        const float SmallRoomUp = 0.45f;

        bool Spawn(CarStuff.Item item)
        {
            if (player == null) return false;
            if (item.Tool == null)
            {
                var made = ItemSpawner.InFront(this, player, item.Spawner, item.Count, log);
                foreach (var go in made) log($"workshop: made {go.name} at {go.transform.position}, {(go.transform.position - player.position).magnitude:0.0} m from Kumpo");
                return made.Count > 0;
            }
            var tool = SatsumaBay.Tools[SatsumaBay.ToolIndex(item.Tool)];
            var existing = GarageMover.FindTool(tool.Name);
            Vector3 at;
            string how;
            string there = ToolSpot(tool, existing, out at, out how);
            if (there != null)
            {
                log($"workshop: no room for the {item.Name}: {there} is where it would go");
                fuel.Flash(WorkshopOrders.NoRoomLine);
                return false;
            }
            var result = garage.BringTool(tool, at, Quaternion.Euler(0f, player.eulerAngles.y, 0f));
            if (result == ToolResult.Brought)
            {
                log($"workshop: brought the {item.Name}, {(at - player.position).magnitude:0.0} m from Kumpo{(how == null ? "" : ", " + how)}");
                return true;
            }
            fuel.Flash(result == ToolResult.Left ? WorkshopOrders.ToolLeftLine : WorkshopOrders.NotMadeLine);
            return false;
        }

        // Where a tool goes: on the ground ToolAhead in front of Kumpo, wherever he is. The spanner set, which is small,
        // goes beside him or behind him when the way ahead is blocked (a car or a wall right in front of him): the others
        // want the room ahead, or they're refused. Null with the spot in at (how says when it isn't the one ahead);
        // else what stands in the way ahead. Only the spot ahead may stand where no ground is found (as before): the
        // others need it, so nothing is set down in the air.
        string ToolSpot(SatsumaBay.Tool tool, GameObject existing, out Vector3 at, out string how)
        {
            var forward = player.forward;
            forward.y = 0f;
            forward = forward.normalized;
            var right = Vector3.Cross(Vector3.up, forward);
            var offsets = new List<Vector3> { forward * ToolAhead };
            var names = new List<string> { null };
            if (!tool.Upright)
            {
                offsets.Add(forward * 1.2f); names.Add("nearer, the way ahead is blocked");
                offsets.Add(right * 1.5f); names.Add("to his right, the way ahead is blocked");
                offsets.Add(-right * 1.5f); names.Add("to his left, the way ahead is blocked");
                offsets.Add(-forward * 1.5f); names.Add("behind him, the way ahead is blocked");
            }
            string blocked = null;
            at = Feet() + offsets[0];
            how = null;
            for (int i = 0; i < offsets.Count; i++)
            {
                var spot = Feet() + offsets[i];
                Vector3 ground;
                if (FindGround(spot + Vector3.up, out ground)) spot = ground;
                else if (i > 0) continue;
                var there = SolidAt(spot, existing, tool.Upright);
                if (i == 0) { at = spot; blocked = there; }
                if (there == null)
                {
                    at = spot;
                    how = names[i];
                    return null;
                }
            }
            return blocked;
        }

        // What solid stands where a tool would go (a wall, a car, a loose part) or between Kumpo and there, null when
        // nothing does: set into something, or behind a wall, it would be thrown (the hoist and the jack weigh 9999 kg)
        // or lost.
        string SolidAt(Vector3 floor, GameObject tool, bool upright)
        {
            float up = upright ? UprightRoomUp : SmallRoomUp;
            foreach (var hit in Physics.OverlapSphere(floor + Vector3.up * up, upright ? UprightRoom : SmallRoom))
                if (Blocks(hit, tool)) return hit.name;
            var from = Feet() + Vector3.up * up;
            var to = floor + Vector3.up * up - from;
            foreach (var hit in Physics.RaycastAll(from, to.normalized, to.magnitude))
                if (Blocks(hit.collider, tool)) return hit.collider.name;
            return null;
        }

        bool Blocks(Collider hit, GameObject tool) =>
            !hit.isTrigger && !hit.transform.IsChildOf(player) && (tool == null || !hit.transform.IsChildOf(tool.transform));

        // The Workshop's builds: false with no Satsuma in MSC (SatsumaCommand would only log it).
        bool BuildSatsuma(string what)
        {
            satsuma.Find();
            if (satsuma.Car == null) { log("workshop: no Satsuma in MSC to build"); return false; }
            SatsumaCommand(what);
            return true;
        }

        bool FillNeeds()
        {
            var globals = HutongGames.PlayMaker.FsmVariables.GlobalVariables;
            bool all = true;
            foreach (var name in WorkshopOrders.NeedGlobals)
            {
                var need = globals.FindFsmFloat(name);
                if (need == null) { log($"workshop: global {name} not found"); all = false; continue; }
                need.Value = WorkshopOrders.NeedGood;
            }
            return all;
        }

        static bool HandHolds()
        {
            var pivot = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmGameObject("ItemPivot");
            return pivot != null && pivot.Value != null && pivot.Value.transform.childCount > 0;
        }

        // Spike command "fit <trigger> ...": those parts put on through MSC's own Assembly (SatsumaParts.Fit, as "satsuma
        // half" does but with the car left as it is), for a scenario's setup (the brake a wheel wants, the Stand's wheels).

        public void FitParts(string[] triggers)
        {
            satsuma.Find();
            satsumaParts.Attach(satsuma.Car);
            if (satsumaParts.Busy) { log("satsuma: still building, fit not started"); return; }
            StartCoroutine(satsumaParts.Fit(triggers));
        }
        public void DumpParticles() => particles.Dump();
        public void PuffParticles(int count) => particles.Puff(count);

        // ---- Input (runs inside the first Input call of each frame) ----

        void FeedInput()
        {
            var link = LinkHost.Current;
            InputState s;
            if (link == null || !link.ReadInput(out s))
            {
                input.Reset();
                InputShim.Active = false;
                Freeze(false);
                return;
            }

            // Keep the mouse totals current even while Skyrim owns the player, so taking over
            // doesn't start with a jump.
            input.Update(ref s, Time.realtimeSinceStartup);
            if (input.Stale != inputStale)
            {
                inputStale = input.Stale;
                log(inputStale ? $"player: Skyrim has sent no input for {InputFrame.StaleAfter:0.0} s (its window out of focus?), MSC lets go of every key"
                               : "player: Skyrim's input comes again");
            }
            // Not in the main menu: MSC loads its game there with its own time, which a Skyrim menu would stop for good.
            // Nor while MSC saves its own game (SelfSave): Skyrim's main menu pauses, and the save sign's waits run on
            // MSC's game time.
            Freeze(OptionsMenu.Freezes(input.Paused, input.MscMenu) && Application.loadedLevelName == "GAME" && !SelfSaveWants());
            InputShim.Active = input.OwnsPlayer;
            InputShim.HasCursor = input.MscMenu;
            if (!input.OwnsPlayer) { punch.Reset(); block.Reset(); charge.Reset(); return; }
            if (input.MscMenu)
            {
                // MSC's menu shown in Skyrim (F1): Skyrim's cursor, and every key and button as they are
                // (clicks, key rebinding), none of the combat, remap or pocket keys.
                float x, y;
                InputFrame.CursorPixels(input.CursorX, input.CursorY, Screen.width, Screen.height, out x, out y);
                InputShim.CursorX = x;
                InputShim.CursorY = y;
                punch.Reset(); block.Reset(); charge.Reset();
                InputShim.Keys.Clear();
                foreach (var k in input.Keys) InputShim.Keys.Add((KeyCode)k);
                InputShim.Axes.Clear();
                InputShim.Axes["Mouse X"] = input.MouseX;  // the sliders drag with it
                InputShim.Axes["Mouse Y"] = input.MouseY;
                return;
            }
            var state = functions != null ? functions.ActiveStateName : null;
            bool free = HandsFree(BlockButton.Watching(state));
            block.Apply(input.Keys, free, watchKey, hitKey, state, Time.realtimeSinceStartup);
            punch.Apply(input.Keys, free, hitKey, Time.realtimeSinceStartup);
            charge.Apply(input.Keys, PocketLink.Carrying(), Time.realtimeSinceStartup);
            var drivenNow = Driven();
            bool driving = drivenNow != null;
            remap.Apply(input.Keys, driving);
            autoDrive.Apply(input.Keys, drivenNow, island);  // the test kit's driver (spike autodrive), when on
            // Driving, H is the horn (VehicleHorn) and never reaches MSC: as its Hit key it punched in the seat.
            hornHeld = driving && input.Keys.Contains((int)VehicleHorn.Key);
            if (driving) input.Keys.RemoveAll(k => k == (int)VehicleHorn.Key || k == hitKey);
            pocket.Keys(input.Keys);

            // The pocket keys are PerkeleRim's alone.
            InputShim.Keys.Clear();
            foreach (var k in input.Keys) if (!Pocket.IsKey(k)) InputShim.Keys.Add((KeyCode)k);
            InputShim.Axes["Mouse X"] = input.MouseX;
            InputShim.Axes["Mouse Y"] = input.MouseY;
            InputShim.Axes["Mouse ScrollWheel"] = input.MouseWheel;  // radio tuning, among others
            InputShim.Axes["Horizontal"] = input.Horizontal;
            InputShim.Axes["Vertical"] = input.Vertical;
        }

        // Skyrim paused by a menu (Escape, the map): MSC's time and sound stand still until it runs
        // again (a frozen time scale alone leaves the engine and radio playing).
        void Freeze(bool paused)
        {
            bool was = clock.Frozen;
            float scale = clock.Apply(paused, Time.timeScale);
            if (scale != Time.timeScale) Time.timeScale = scale;
            if (clock.Frozen == was) return;
            AudioListener.pause = clock.Frozen;
            log(clock.Frozen ? "player: Skyrim paused, MSC's time and sound frozen" : $"player: Skyrim runs again, time scale {scale:0.##}");
        }

        // ---- Frame ----

        void FixedUpdate()
        {
            fixedFrame++;
            var driven = playing && player != null ? Driven() : null;
            crash.Step(driven);
            if (player == null) { haveLastFeet = false; return; }
            var feet = Feet();
            if (!playing || driven != null) haveGrounded = false;
            else if (CatchLaunch(feet)) return;
            if (Dash(driven)) feet = Feet();
            if (haveLastFeet)
                velocity = Coords.UnityToSkyrim(ToVec3((feet - lastFeet) / Time.fixedDeltaTime));
            lastFeet = feet;
            haveLastFeet = true;
        }

        VehicleLink Driven()
        {
            foreach (var v in vehicles) if (v.Carries(player)) return v;
            return null;
        }

        // LateUpdate: after MSC's scripts moved and turned the player this frame. Messages are
        // drained here, after this frame's input was read, so an anchor Skyrim sent together with
        // the handover is always applied before a pose for it goes out.
        void LateUpdate()
        {
            var link = LinkHost.Current;
            if (link == null) return;
            link.Receive(OnMessage);
            voice.Update();
            FindPlayer();
            PassOutGuard.Update(link.IsUp, player, log);
            foreach (var v in vehicles) v.Find();
            satsumaParts.Attach(satsuma.Car);
            UseGround();

            bool owned = link.IsUp && input.OwnsPlayer;
            if (owned != lastOwned)
            {
                lastOwned = owned;
                log(owned ? "player: Skyrim handed the player to MSC" : "player: Skyrim took the player back");
            }

            if (player != null && island.HasAnchor && placedGeneration != island.Generation)
                Settle();
            PruneChunks();

            var state = new PlayerState { frame = fixedFrame };
            menu.Update(owned && input.MscMenu);
            if (owned && !menu.Holding) CloseMenu();  // Skyrim shows it (F1): left open
            chase.Update(owned);
            debugView.Update(owned);

            playing = owned && player != null && island.HasAnchor && placedGeneration == island.Generation;
            if (playing) CatchFall();
            StepWalk();
            MotorBoost.Active = playing;
            var urine = needs != null && needs[(int)Wire.NeedUrine] != null ? needs[(int)Wire.NeedUrine].Value : 0f;
            MotorBoost.NeedScale = Needs.UrineSpeed(urine);  // a full bladder slows Kumpo
            blackout.Update(link, owned, player != null);
            DeathGuard.Active = owned;
            DeathGuard.Linked = link.IsUp;
            DeathGuard.Update();
            SendDamage(link);
            ConsumeWatch.Active = owned;
            if (!owned) ConsumeWatch.Clear();
            SendConsumed(link);
            // Skyrim has the blood ready before it is needed (shown when the player dies there).
            if (playing) models.IdForBuilt(BloodModel, () => ModelSender.Overlay(BloodModel, BloodTexture, log));
            // Teimo for his stall in Riverwood, by name; a new pose is a new model.
            uint teimoModel = playing ? models.IdForRead(TeimoModel.Key, () => TeimoModel.Read(models, log)) : 0u;
            if (playing) teimoMoves.Update(link, models.Sent(teimoModel) ? teimoModel : 0u, stall.KumpoNear);
            if (playing) FillPose(ref state);
            if (player != null) state.flags |= Wire.PlayerInGame;  // Skyrim's play mode hands over only then
            if (menu.Open) state.flags |= Wire.PlayerMscMenu;  // Skyrim closes its side when Resume closes it
            state.generation = island.Generation;
            link.WritePlayer(ref state);
            SendLookAt(link, playing);
            probe.Step(playing);
            releases.Step(playing);
            SendSubtitle(link, playing);
            SendGear(link, playing);
            foreach (var v in vehicles) v.Update(playing, player, player != null ? Feet() : Vector3.zero, viewCamera != null ? viewCamera.transform : null);
            foreach (var v in vehicles) v.SendModel(models, player);
            // The bolt MSC's wrench is on: lit on its own node when it is one of the car's (SatsumaParts),
            // else an item of its own (ItemLink: a bolt on a loose part).
            var boltMesh = playing ? bolt.Mesh() : null;
            satsumaParts.Update(link, playing && satsuma.OnIsland, island.Generation, models, player, boltMesh);
            if (playing) upkeep.Update(satsuma.Car);  // not while MSC loads or Skyrim has the player
            if (playing && Driven() == null && cInput.GetKeyDown("Push"))
                foreach (var v in vehicles) if (v.RightIfRolled(player)) break;
            fuel.Update(link, playing, player != null ? Feet() : Vector3.zero, playing ? Driven() : null, vehicles);
            if (playing) beer.Update(player, Feet());  // where the player is in Skyrim, not left behind
            shelves.Update(playing);
            stall.Update(link, playing, player != null ? Feet() : Vector3.zero);
            garage.Update(link, playing);
            pocket.Paused = input.Paused;
            junk.Update(link, playing, player);
            pocket.Update(link, playing, player != null);
            windUp.Update(charge, Time.realtimeSinceStartup);
            items.Update(link, playing, player, player != null ? Feet() : Vector3.zero, satsumaParts.DrawsLit(boltMesh) ? null : boltMesh);
            parts.Update(link, playing, player != null ? Feet() : Vector3.zero);
            jackHandle.Update(playing);
            tools.Update(link, playing, player != null ? Feet() : Vector3.zero);
            particles.Update(link, playing, player, player != null ? Feet() : Vector3.zero);
            var driven = playing ? Driven() : null;
            // MSC's push stance (J toggles it): PlayerFunctions holds both hands up in its On state.
            bool pushing = functions != null && functions.ActiveStateName == "On";
            actors.Update(link, playing, player, driven != null, driven != null ? driven.Body : null, viewCamera != null ? viewCamera.transform : null,
                pushing, player != null ? Feet() : Vector3.zero);
            finger.Update(link, playing, functions, viewCamera != null ? viewCamera.transform : null);
            horn.Update(link, driven, hornHeld);
            models.Update(link);
            hands.Update(link, playing, input.ScreenWidth, input.ScreenHeight, owned ? menu.Camera : null);
            saves.Update();
            if (shotPath != null)
            {
                ViewShot.Save(shotPath, (int)input.ScreenWidth, (int)input.ScreenHeight, log);
                shotPath = null;
            }
        }

        // MSC's blood over the view when the player dies (Systems/Death/PlayerBlood's texture), sent as
        // an overlay model; Skyrim looks it up by this name.
        const string BloodModel = "PlayerBlood";
        const string BloodTexture = "player_blood_vision";

        // What MSC would have died of goes to Skyrim's health (DeathGuard). A full ring retries next frame.
        void SendDamage(Link link)
        {
            PlayerDamage damage;
            if (!DeathGuard.TakeDamage(out damage)) return;
            var payload = new byte[sizeof(PlayerDamage)];
            fixed (byte* p = payload) *(PlayerDamage*)p = damage;
            if (link.Send(MessageType.PlayerDamage, payload, payload.Length)) DeathGuard.DamageSent();
        }

        // What the player drank, smoked or ate goes to Skyrim to heal by. A full ring retries next frame.
        void SendConsumed(Link link)
        {
            uint kind;
            while (ConsumeWatch.Peek(out kind))
            {
                var consumed = new Consumed { kind = kind };
                var payload = new byte[sizeof(Consumed)];
                fixed (byte* p = payload) *(Consumed*)p = consumed;
                if (!link.Send(MessageType.Consumed, payload, payload.Length)) return;
                ConsumeWatch.Sent();
            }
        }

        // Getting the mouse out of MSC's window takes Escape, which opens MSC's menu
        // (Systems/Options :: Open Menu sets PlayerInMenu and shows Systems/OptionsMenu) and freezes
        // the player. While Skyrim has handed the player over, close it again the way the menu's
        // Resume button does: through the button's own FSM when it's showing (that also saves the
        // options), otherwise by doing its last state's work directly.
        void CloseMenu()
        {
            var inMenu = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmBool("PlayerInMenu");
            if (inMenu == null || !inMenu.Value || Time.realtimeSinceStartup < nextMenuClose) return;
            nextMenuClose = Time.realtimeSinceStartup + 1f;  // the Resume FSM takes a frame or two

            var systems = GameObject.Find("Systems");
            var menu = systems != null ? systems.transform.Find("OptionsMenu") : null;
            var resume = menu != null ? menu.Find("Menu/Btn_Resume/Button") : null;
            if (resume != null && resume.gameObject.activeInHierarchy)
                foreach (var fsm in resume.GetComponents<PlayMakerFSM>())
                    if (fsm.FsmName == "Button")
                    {
                        fsm.SendEvent("CLICK");
                        log("player: closed MSC's menu (Resume)");
                        return;
                    }

            inMenu.Value = false;
            if (menu != null) menu.gameObject.SetActive(false);
            log("player: closed MSC's menu");
        }

        void OnMessage(MessageType type, byte[] payload, int size)
        {
            if (type == MessageType.WorldspaceChange && size >= sizeof(WorldspaceChange))
            {
                WorldspaceChange c;
                fixed (byte* p = payload) c = *(WorldspaceChange*)p;
                var anchor = new Vec3(c.spawn[0], c.spawn[1], c.spawn[2]);
                island.SetAnchor(c.generation, c.worldspace, c.cell, anchor, c.spawnHeading);
                log($"player: anchor gen {c.generation} worldspace {c.worldspace:X8} cell {c.cell:X8} at ({anchor.x:0},{anchor.y:0},{anchor.z:0}), rebuilding the island");
                if ((c.flags & Wire.AnchorVehicleSpot) != 0)
                {
                    var spot = new Vec3(c.vehicleSpot[0], c.vehicleSpot[1], c.vehicleSpot[2]);
                    van.ParkAt(c.generation, spot, c.vehicleHeading);
                    log($"player: the van parks at ({spot.x:0},{spot.y:0},{spot.z:0}) heading {c.vehicleHeading:0.00} for gen {c.generation}");
                }
                ClearChunks();
                LinkHost.SelfSave?.OnSkyrimInGame("Skyrim is in a game (its anchor came)", false);
            }
            else if (type == MessageType.CollisionChunk)
            {
                OnChunk(payload, size);
                LinkHost.SelfSave?.OnSkyrimInGame("Skyrim is in a game (its collision came)", false);
            }
            else if (type == MessageType.PocketCounts)
                pocket.OnCounts(payload, size);
            else if (type == MessageType.ConsumeEvent)
                pocket.OnConsume(payload, size);
            else if (type == MessageType.JunkOut)
                junk.OnOut(payload, size);
            else if (type == MessageType.PlayerDeath)
                DeathGuard.PlayDeathSound();
            else if (type == MessageType.PlayerShout)
            {
                voice.OnShout(payload, size);
                StartDash(payload, size);
            }
            else if (type == MessageType.PlayerHurt)
                voice.OnHurt(payload, size);
            else if (type == MessageType.IntroCue)
                voice.OnIntro(payload, size);
            else if (type == MessageType.TeimoLine)
                teimo.OnLine(payload, size);
            else if (type == MessageType.TeimoStall)
                stall.OnStall(payload, size);
            else if (type == MessageType.TeimoPay)
                stall.OnPay(payload, size);
            else if (type == MessageType.StockShelves)
                shelves.OnMessage(payload, size);
            else if (type == MessageType.GarageBay)
                garage.OnMessage(payload, size);
            else if (type == MessageType.Workshop)
                OnWorkshop(payload, size);
            else if (type == MessageType.FuelStations)
                fuel.OnStations(payload, size);
            else if (type == MessageType.LoadReset)
            {
                rest.OnLoadReset();
                blackout.Reset();
                LinkHost.SelfSave?.OnSkyrimInGame("Skyrim is loading", true);
            }
            else if (type == MessageType.SkyrimMainMenu)
                LinkHost.SelfSave?.OnSkyrimMainMenu();
            else if (type == MessageType.SkyrimInGame)
                LinkHost.SelfSave?.OnSkyrimInGame("Skyrim is in a game", true);
            else if (type == MessageType.PlayerWashed)
                rest.OnWashed();
            else if (type == MessageType.TimePassed)
            {
                rest.OnTimePassed(payload, size);
                blackout.OnTimePassed(payload, size);
            }
            else if (type == MessageType.MscSave || type == MessageType.MscLoad)
            {
                saves.OnMessage(type, payload, size);
                if (type == MessageType.MscLoad) LinkHost.SelfSave?.OnSkyrimInGame("Skyrim loaded a save", true);
            }
            else if (type == MessageType.DebugCommand)
            {
                var line = LookAt.Decode(payload, size);
                if (line == null) log($"debug: malformed DebugCommand ({size} bytes)");
#if PERKELERIM_SPIKE
                else Spike.SpikeHost.Run(line);
#endif
            }
            else if (type == MessageType.ScreenshotEvent)
            {
                if (!Screenshot.Decode(payload, size, out shotPath)) log($"shot: malformed ScreenshotEvent ({size} bytes)");
            }
        }

        void FindPlayer()
        {
            if (player != null) return;
            var go = GameObject.Find("PLAYER");
            if (go == null) return;
            player = go.transform;
            controller = go.GetComponent<CharacterController>();
            ownStepOffset = -1f;  // a new controller has its own step height
            fpsCamera = player.Find("Pivot/AnimPivot/Camera/FPSCamera");
            viewCamera = fpsCamera != null ? fpsCamera.GetComponentInChildren<Camera>() : null;
            crouch = null;
            foreach (var f in go.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "Crouch") crouch = f;
            functions = null;
            if (fpsCamera != null)
                foreach (var f in fpsCamera.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "PlayerFunctions") functions = f;
            haveLastFeet = false;
            haveGrounded = false;
            motor = go.GetComponent("CharacterMotor") as Behaviour;
            motorDisabled = false;
            ReadBindings();
            log($"player: found PLAYER (controller {(controller != null)}, camera {(fpsCamera != null)}, view camera {(viewCamera != null ? viewCamera.name : "none")}, crouch fsm {(crouch != null)})");
            LogSurfaces();
            MotorBoost.Install(go, log);
        }

        // For PunchButton and BlockButton: on foot, nothing in the hands (MSC drops what it carries on
        // a click, and lets go of a tool it drags, the floor jack or the engine hoist, on either click), no MSC prompt
        // for what the crosshair is on and nothing there MSC would pick up.
        // watching: PlayerFunctions shows the watch, so the busy left hand is the guard itself.
        static bool HandsFree(bool watching)
        {
            var g = HutongGames.PlayMaker.FsmVariables.GlobalVariables;
            var text = g.FindFsmString("GUIinteraction");
            var use = g.FindFsmBool("GUIuse");
            var assemble = g.FindFsmBool("GUIassemble");  // a part held to the car, or one to take off: the click is MSC's
            var disassemble = g.FindFsmBool("GUIdisassemble");
            var left = g.FindFsmBool("PlayerHandLeft");
            var right = g.FindFsmBool("PlayerHandRight");
            var vehicle = g.FindFsmString("PlayerCurrentVehicle");
            return (text == null || string.IsNullOrEmpty(text.Value)) && (use == null || !use.Value) &&
                   (assemble == null || !assemble.Value) && (disassemble == null || !disassemble.Value) && !RemovalUnder() &&
                   (watching || left == null || !left.Value) && (right == null || !right.Value) &&
                   (vehicle == null || string.IsNullOrEmpty(vehicle.Value)) &&
                   !PocketLink.Carrying() && !PocketLink.HoldingTool() && PocketLink.Aimed() == null;  // an item MSC picks up shows no prompt (empty bottles)
        }

        // The keys MSC's Hit action (its punch), Watch action and the remapped hand actions
        // (KeyRemap) are bound to, MSC's defaults unless the player changed them.
        void ReadBindings()
        {
            try
            {
                for (int i = 0; i < cInput.length; i++)
                {
                    var action = cInput.GetText(i, 0);
                    KeyCode key;
                    try { key = (KeyCode)Enum.Parse(typeof(KeyCode), cInput.GetText(i, 1), true); }
                    catch (ArgumentException) { continue; }  // unbound or not a KeyCode
                    if (action == "Hit") hitKey = (int)key;
                    else if (action == "Watch") watchKey = (int)key;
                    else remap.Bind(action, (int)key);
                }
            }
            catch (Exception e)
            {
                log($"player: could not read MSC's bindings, using {(KeyCode)hitKey} and {(KeyCode)watchKey} for Hit and Watch: " + e.Message);
            }
            log($"player: left click with free hands punches (MSC's Hit key {(KeyCode)hitKey}), right click guards (its Watch key {(KeyCode)watchKey})");
            log($"player: V finger ({(KeyCode)remap.KeyOf("Finger")}), middle click swear ({(KeyCode)remap.KeyOf("Swear")}), C smoke ({(KeyCode)remap.KeyOf("Smoking")}), B zoom ({(KeyCode)remap.KeyOf("Zoom")}); " +
                $"on foot X piss ({(KeyCode)remap.KeyOf("Urinate")}), G push ({(KeyCode)remap.KeyOf("Push")}), O thumb ({(KeyCode)remap.KeyOf("Hitchhike")}), Ctrl crouch ({(KeyCode)remap.KeyOf("Crouch")}); " +
                $"driving Shift gear up ({(KeyCode)remap.KeyOf("ShiftUp")}), Ctrl gear down ({(KeyCode)remap.KeyOf("ShiftDown")})");
        }

        // Every ground surface MSC's map uses (tag + physics material, with friction), once, to pick
        // the one the island copies: the wheels take their grip from it.
        void LogSurfaces()
        {
            var seen = new Dictionary<string, int>();
            var sample = new Dictionary<string, string>();
            foreach (var c in FindObjectsOfType<Collider>())
            {
                if (c.isTrigger || c.attachedRigidbody != null) continue;
                var m = c.sharedMaterial;
                string key = $"tag {c.tag} material {(m != null ? $"{m.name} (dyn {m.dynamicFriction:0.##}, static {m.staticFriction:0.##})" : "none")} layer {LayerMask.LayerToName(c.gameObject.layer)}";
                int n;
                seen.TryGetValue(key, out n);
                seen[key] = n + 1;
                if (n == 0) sample[key] = c.name;
                if (asphalt == null && c.CompareTag("Concrete") && c.gameObject.layer == LayerMask.NameToLayer("Terrain")) asphalt = c;
            }
            foreach (var kv in seen)
                if (kv.Value >= 3) log($"surface: {kv.Key} x{kv.Value} (e.g. {sample[kv.Key]})");
        }

        // ---- Island ----

        Transform IslandRoot()
        {
            if (islandObject == null)
            {
                islandObject = new GameObject("PerkeleRim.Island");
                DontDestroyOnLoad(islandObject);
            }
            return islandObject.transform;
        }

        void OnChunk(byte[] payload, int size)
        {
            if (!island.HasAnchor) return;
            string error;
            var chunk = CollisionChunk.Parse(payload, size, island, out error);
            if (chunk == null) { log("player: bad collision chunk: " + error); return; }
            if (chunk.Generation != island.Generation) return;  // for an older anchor

            var watch = System.Diagnostics.Stopwatch.StartNew();
            int sampled = chunk.Triangles.Length, sampledVertices = chunk.Vertices.Length;
            int fillets = RoadRamps ? Fillets.Add(ref chunk.Vertices, ref chunk.Triangles, chunk.Roads) : 0;
            int skinStart = chunk.Triangles.Length;
            int skin = AddSkin(ref chunk.Vertices, ref chunk.Triangles, chunk.Roads, chunk.Key);
            watch.Stop();

            var vertices = new Vector3[chunk.Vertices.Length];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = ToVector3(chunk.Vertices[i]);
            var mesh = new Mesh { name = $"PerkeleRim.Chunk {chunk.ChunkX},{chunk.ChunkY}", vertices = vertices, triangles = chunk.Triangles };
            mesh.RecalculateBounds();
            filletFrom[mesh] = sampled;
            roadsOf[mesh] = chunk.Roads;
            skinFrom[mesh] = skinStart;
            vertexFrom[mesh] = sampledVertices;

            GameObject go;
            bool rebuilt = chunks.TryGetValue(chunk.Key, out go);
            if (!rebuilt)
            {
                go = new GameObject(mesh.name);
                go.transform.parent = IslandRoot();
                chunks[chunk.Key] = go;
                chunkChanges++;
            }
            var collider = go.GetComponent<MeshCollider>();
            if (collider == null) collider = go.AddComponent<MeshCollider>();
            var old = collider.sharedMesh;
            collider.sharedMesh = mesh;
            if (old != null) { Forget(old); Destroy(old); }
            CopyGround(go);
            if (ChunkBuilt != null) ChunkBuilt(collider);
            DrawChunk(go);
            log($"player: chunk ({chunk.ChunkX},{chunk.ChunkY}) gen {chunk.Generation}: {vertices.Length} vertices, {chunk.Triangles.Length / 3} triangles ({fillets} ramp, {skin} skin), {chunk.Roads.Length / 6} road triangles, ramps and skin took {watch.Elapsed.TotalMilliseconds:0.0} ms, {(rebuilt ? "rebuilt" : "new")}");
        }

        // Makes the island look like MSC's own ground to the vehicles, once a vehicle has shown which
        // ground that is: the player walks on anything, but the wheels may only see some layers and
        // take their grip from the surface's material or tag.
        void UseGround()
        {
            // Asphalt grips best: on gravel the van couldn't climb Skyrim's hills. Otherwise whatever
            // the vehicles stand on.
            var ground = asphalt ?? moped.Ground ?? van.Ground;
            if (ground == null || ground == groundTemplate) return;
            groundTemplate = ground;
            foreach (var go in chunks.Values) CopyGround(go);
            log($"player: island chunks now copy {groundTemplate.name} (layer {groundTemplate.gameObject.layer}, tag {groundTemplate.tag}, material {(groundTemplate.sharedMaterial != null ? groundTemplate.sharedMaterial.name : "none")})");
        }

        void CopyGround(GameObject go)
        {
            if (groundTemplate == null) return;
            go.layer = groundTemplate.gameObject.layer;
            go.tag = groundTemplate.tag;
            var collider = go.GetComponent<MeshCollider>();
            if (collider != null) collider.sharedMaterial = groundTemplate.sharedMaterial;
        }

        void ClearChunks()
        {
            seams = null;
            foreach (var go in chunks.Values) DestroyChunk(go);
            chunks.Clear();
            chunkChanges++;
        }

        // Destroy only happens at the end of the frame, so take the chunk out of the island (and
        // physics) right away: FindGround must not mistake it for the new anchor's ground.
        static void DestroyChunk(GameObject go)
        {
            go.transform.parent = null;
            var collider = go.GetComponent<MeshCollider>();
            if (collider != null) collider.enabled = false;
            if (collider != null && collider.sharedMesh != null) { Forget(collider.sharedMesh); Destroy(collider.sharedMesh); }
            var filter = go.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
            Destroy(go);
        }

        static void Forget(Mesh mesh)
        {
            filletFrom.Remove(mesh);
            roadsOf.Remove(mesh);
            skinFrom.Remove(mesh);
            vertexFrom.Remove(mesh);
        }

        // The skin over a chunk's roads (RoadSkin), when RoadSkins is on; returns the triangles added.
        int AddSkin(ref Vec3[] vertices, ref int[] triangles, float[] roads, long key)
        {
            if (!RoadSkins) return 0;
            Vec3 a, b;
            ChunkSquare(key, out a, out b);
            if (seams == null)
            {
                var origin = island.SkyrimToIsland(new Vec3(0, 0, island.Anchor.z));
                seams = new RoadSkin.Seams(origin.x, origin.z);
            }
            return RoadSkin.Add(ref vertices, ref triangles, roads, a.x, a.z, b.x, b.z, seams);
        }

        // The island corners of a chunk's square.
        void ChunkSquare(long key, out Vec3 a, out Vec3 b)
        {
            int x = (int)(key >> 32), y = (int)key;
            float units = Wire.CollisionChunkUnits;
            a = island.SkyrimToIsland(new Vec3(x * units, y * units, island.Anchor.z));
            b = island.SkyrimToIsland(new Vec3((x + 1) * units, (y + 1) * units, island.Anchor.z));
        }

        // Spike "island why [m]": what the ramp pass (Fillets) made of the steep island triangles
        // within m (2) of where MSC's camera looks.
        public void LogWhy(float radius)
        {
            var cam = Camera.main;
            RaycastHit hit;
            if (cam == null || !Physics.Raycast(cam.transform.position, cam.transform.forward, out hit, 30f)
                || hit.collider.transform.parent != IslandRoot())
            {
                log("player: island why: the camera doesn't look at the island");
                return;
            }
            log($"player: island why: looking at {hit.collider.name}, {Vector3.Angle(Vector3.up, hit.normal):0} deg there, {hit.distance:0.0} m away");
            foreach (var go in chunks.Values)
            {
                var collider = go.GetComponent<MeshCollider>();
                if (collider == null || collider.sharedMesh == null) continue;
                var mesh = collider.sharedMesh;
                var at = go.transform.InverseTransformPoint(hit.point);
                if (!mesh.bounds.Intersects(new Bounds(at, Vector3.one * radius * 2))) continue;
                int sampled;
                if (!filletFrom.TryGetValue(mesh, out sampled)) sampled = mesh.triangles.Length;
                var from = mesh.vertices;
                var vertices = new Vec3[from.Length];
                for (int i = 0; i < from.Length; i++) vertices[i] = ToVec3(from[i]);
                var triangles = new int[sampled];
                Array.Copy(mesh.triangles, triangles, sampled);
                int lines = 0;
                float[] roads;
                roadsOf.TryGetValue(mesh, out roads);
                Fillets.Add(ref vertices, ref triangles, roads, (mid, reason) =>
                {
                    var off = ToVector3(mid) - at;
                    if (off.magnitude > radius || ++lines > 30) return;
                    log($"player:   ({off.x:+0.0;-0.0},{off.y:+0.00;-0.00},{off.z:+0.0;-0.0}) {reason} on {go.name}");
                });
            }
        }

        // Spike "island ramps on|off": every chunk rebuilt with or without its road ramps.
        public void SetRoadRamps(bool on)
        {
            RoadRamps = on;
            int ramps, skins;
            RebuildChunks(out ramps, out skins);
            log($"player: road ramps {(on ? "on" : "off")}, {chunks.Count} chunks rebuilt, {ramps} ramp triangles");
        }

        // Spike "island skin on|off": every chunk rebuilt with or without its road skin.
        public void SetRoadSkins(bool on)
        {
            RoadSkins = on;
            int ramps, skins;
            RebuildChunks(out ramps, out skins);
            log($"player: road skin {(on ? "on" : "off")}, {chunks.Count} chunks rebuilt, {skins} skin triangles");
        }

        void RebuildChunks(out int ramps, out int skins)
        {
            ramps = skins = 0;
            seams = null;
            foreach (var kv in chunks)
            {
                var go = kv.Value;
                var collider = go.GetComponent<MeshCollider>();
                if (collider == null || collider.sharedMesh == null) continue;
                var old = collider.sharedMesh;
                int sampled;
                if (!filletFrom.TryGetValue(old, out sampled)) sampled = old.triangles.Length;
                float[] roads;
                roadsOf.TryGetValue(old, out roads);
                var from = old.vertices;
                int sampledVertices;
                if (!vertexFrom.TryGetValue(old, out sampledVertices)) sampledVertices = from.Length;
                var vertices = new Vec3[sampledVertices];
                for (int i = 0; i < sampledVertices; i++) vertices[i] = ToVec3(from[i]);
                var triangles = new int[sampled];
                Array.Copy(old.triangles, triangles, sampled);
                if (RoadRamps) ramps += Fillets.Add(ref vertices, ref triangles, roads);
                int skinStart = triangles.Length;
                skins += AddSkin(ref vertices, ref triangles, roads, kv.Key);
                var points = new Vector3[vertices.Length];
                for (int i = 0; i < points.Length; i++) points[i] = ToVector3(vertices[i]);
                var mesh = new Mesh { name = old.name, vertices = points, triangles = triangles };
                mesh.RecalculateBounds();
                filletFrom[mesh] = sampled;
                roadsOf[mesh] = roads;
                skinFrom[mesh] = skinStart;
                vertexFrom[mesh] = sampledVertices;
                collider.sharedMesh = mesh;
                if (ChunkBuilt != null) ChunkBuilt(collider);
                Forget(old);
                Destroy(old);
                DrawChunk(go);
            }
        }

        public void SetIslandVisible(bool show)
        {
            ShowIsland = show;
            foreach (var go in chunks.Values) DrawChunk(go);
            log($"player: island {(show ? "shown" : "hidden")}, {chunks.Count} chunks");
        }

        // A render copy of the chunk's collider mesh with no shared vertices, so each triangle is
        // lit and colored on its own and a single steep cell stands out.
        static void DrawChunk(GameObject go)
        {
            var filter = go.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) Destroy(filter.sharedMesh);
            var collider = go.GetComponent<MeshCollider>();
            if (!ShowIsland || collider == null || collider.sharedMesh == null)
            {
                if (filter != null) filter.sharedMesh = null;
                return;
            }

            var source = collider.sharedMesh;
            var from = source.vertices;
            var tris = source.triangles;
            int ramps, skin;
            if (!filletFrom.TryGetValue(source, out ramps)) ramps = tris.Length;
            if (!skinFrom.TryGetValue(source, out skin)) skin = tris.Length;
            float[] roads;
            roadsOf.TryGetValue(source, out roads);
            var roadColor = new Color(0.1f, 0.85f, 0.7f);
            var vertices = new Vector3[tris.Length];
            var colors = new Color[tris.Length];
            var order = new int[tris.Length];
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = from[tris[i]], b = from[tris[i + 1]], c = from[tris[i + 2]];
                float up = Mathf.Abs(Vector3.Cross(b - a, c - a).normalized.y);
                var mid = (a + b + c) / 3f;
                var flat = i >= skin || i < ramps && Fillets.InRoad(roads, mid.x, mid.z) ? roadColor : Color.green;
                var color = i >= ramps && i < skin ? new Color(0.2f, 0.4f, 1f) : Color.Lerp(Color.red, flat, Mathf.InverseLerp(0.5f, 0.97f, up));
                vertices[i] = a; vertices[i + 1] = b; vertices[i + 2] = c;
                colors[i] = colors[i + 1] = colors[i + 2] = color;
                order[i] = i; order[i + 1] = i + 1; order[i + 2] = i + 2;
            }
            var mesh = new Mesh { name = source.name + " (drawn)", vertices = vertices, colors = colors, triangles = order };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            if (filter == null) filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = go.AddComponent<MeshRenderer>();
            if (islandMaterial == null) islandMaterial = new Material(IslandShaderSource) { name = "PerkeleRim.Island" };
            renderer.sharedMaterial = islandMaterial;
        }

        // Vertex colors, vertex lit, both sides.
        const string IslandShaderSource = @"Shader ""PerkeleRim/Island"" {
    SubShader {
        Pass {
            Material { Diffuse (1,1,1,1) Ambient (1,1,1,1) }
            Lighting On
            ColorMaterial AmbientAndDiffuse
            Cull Off
        }
    }
}";

        // Spike "surfaces x y": every upward-facing island surface at Skyrim world (x, y), in Skyrim
        // units, top first: a shelf's boards, the floor beside the bay's pit.
        public void LogSurfaces(float x, float y)
        {
            var at = island.SkyrimToIsland(new Vec3(x, y, island.Anchor.z));
            var list = IslandSurfaces(new Vector3(at.x, at.y, at.z));
            var heights = new List<string>();
            foreach (var h in list) heights.Add(island.IslandToSkyrim(new Vec3(at.x, h, at.z)).z.ToString("0"));
            log($"player: island surfaces at ({x:0},{y:0}): {(heights.Count > 0 ? string.Join(", ", heights.ToArray()) : "none")}");
        }

        // Spike "surfaces x0 y0 x1 y1 step z": the floor along that line (Skyrim units), every step: at each point the
        // highest island surface no more than 60 above the last one found (z to start with), so a roof overhead is
        // skipped and a ramp is followed down. A tile seam's lip or a ramp's foot shows as a jump between points.
        public void LogProfile(float x0, float y0, float x1, float y1, float step, float z)
        {
            float length = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            int n = step > 0f ? Mathf.Min(2000, (int)(length / step)) : 0;
            var points = new List<string>();
            for (int i = 0; i <= n; i++)
            {
                float t = n > 0 ? i / (float)n : 0f, x = x0 + (x1 - x0) * t, y = y0 + (y1 - y0) * t;
                var at = island.SkyrimToIsland(new Vec3(x, y, z));
                float? top = null;
                foreach (var h in IslandSurfaces(new Vector3(at.x, at.y, at.z)))
                {
                    float sz = island.IslandToSkyrim(new Vec3(at.x, h, at.z)).z;
                    if (sz <= z + 60f && (top == null || sz > top.Value)) top = sz;
                }
                if (top != null) z = top.Value;
                points.Add($"{(length * t).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}:{(top != null ? top.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "none")}");
            }
            log($"player: island profile ({x0:0},{y0:0}) to ({x1:0},{y1:0}) every {step.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}: {string.Join(" ", points.ToArray())}");
        }

        // Spike "island steps [radius]": the island triangles within radius (m, default 8) of the
        // player steeper than 30 degrees with their top within 1 m of the feet, steepest first, with
        // the top relative to the feet and their height, so a bridge lip
        // or road hole can be read from the log.
        public void LogSteps(float radius)
        {
            if (player == null) { log("player: island steps: no player"); return; }
            var at = Feet();
            var found = new List<KeyValuePair<float, string>>();
            foreach (var go in chunks.Values)
            {
                var collider = go.GetComponent<MeshCollider>();
                if (collider == null || collider.sharedMesh == null) continue;
                var v = collider.sharedMesh.vertices;
                var t = collider.sharedMesh.triangles;
                var to = go.transform;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = to.TransformPoint(v[t[i]]), b = to.TransformPoint(v[t[i + 1]]), c = to.TransformPoint(v[t[i + 2]]);
                    var mid = (a + b + c) / 3f;
                    if (new Vector2(mid.x - at.x, mid.z - at.z).magnitude > radius) continue;
                    float slope = Vector3.Angle(Vector3.up, Vector3.Cross(b - a, c - a).normalized);
                    if (slope > 90f) slope = 180f - slope;
                    if (slope < 30f) continue;
                    float topY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    float span = topY - Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                    if (Mathf.Abs(topY - at.y) > 1f) continue;  // walls, the bridge's sides
                    var off = mid - at;
                    found.Add(new KeyValuePair<float, string>(slope,
                        $"{slope:0} deg, top {topY - at.y:+0.00;-0.00} m from the feet, {span:0.00} m tall, at ({off.x:0.0},{off.z:0.0}) on {go.name}"));
                }
            }
            found.Sort((x, y) => y.Key.CompareTo(x.Key));
            log($"player: island steps within {radius:0} m: {found.Count} triangles over 30 deg");
            for (int i = 0; i < found.Count && i < 30; i++) log("player:   " + found[i].Value);
        }

        // Spike "road kinks [radius]": how rough the island's ground is within radius (m, default 30) of the player, all of
        // it and only where Skyrim's roads are, against MSC's own asphalt (every MeshCollider tagged as its road), by the
        // angles at the edges and the steps at the chunk seams (SurfaceKinks). "road flat on|off": a smooth flat road under
        // the driven vehicle (FlatRoad).
        public void RoadCommand(string args)
        {
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 1 && words[0] == "kinks")
            {
                float radius = 30f;
                if (words.Length > 1) float.TryParse(words[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out radius);
                LogKinks(radius);
                return;
            }
            if (words.Length >= 2 && words[0] == "flat")
            {
                var old = FindObjectOfType<FlatRoad>();
                if (old != null) { old.End(); Destroy(old); }
                if (words[1] != "on") return;
                var driven = Driven();
                if (driven == null || driven.Car == null) { log("flat road: nobody drives a vehicle"); return; }
                var flat = driven.Car.gameObject.AddComponent<FlatRoad>();
                flat.Car = driven.Car;
                flat.Surfaces = IslandSurfaces;
                flat.Log = log;
                flat.Begin(groundTemplate, c => { if (ChunkBuilt != null) ChunkBuilt(c); });
                return;
            }
            log("player: road: road kinks [radius m] | road flat on|off");
        }

        void LogKinks(float radius)
        {
            if (player == null) { log("player: road kinks: no player"); return; }
            var at = Feet();
            var all = new SurfaceKinks();
            var road = new SurfaceKinks();
            var skin = new SurfaceKinks();
            int group = 0;
            foreach (var go in chunks.Values)
            {
                group++;
                var collider = go.GetComponent<MeshCollider>();
                if (collider == null || collider.sharedMesh == null) continue;
                float[] roads;
                roadsOf.TryGetValue(collider.sharedMesh, out roads);
                int sampled, skinStart;
                if (!filletFrom.TryGetValue(collider.sharedMesh, out sampled)) sampled = int.MaxValue;
                if (!skinFrom.TryGetValue(collider.sharedMesh, out skinStart)) skinStart = int.MaxValue;
                var v = collider.sharedMesh.vertices;
                var t = collider.sharedMesh.triangles;
                var to = go.transform;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = to.TransformPoint(v[t[i]]), b = to.TransformPoint(v[t[i + 1]]), c = to.TransformPoint(v[t[i + 2]]);
                    var mid = (a + b + c) / 3f;
                    if (new Vector2(mid.x - at.x, mid.z - at.z).magnitude > radius) continue;
                    if (i >= skinStart) { skin.Add(ToVec3(a), ToVec3(b), ToVec3(c), group); continue; }
                    all.Add(ToVec3(a), ToVec3(b), ToVec3(c), group);
                    if (i < sampled && roads != null && OnRoad(roads, mid.x, mid.z)) road.Add(ToVec3(a), ToVec3(b), ToVec3(c), group);
                }
            }
            log($"player: road kinks: island within {radius:0} m: {SurfaceKinks.Text(all.Measure())}");
            log($"player: road kinks: island roads within {radius:0} m: {SurfaceKinks.Text(road.Measure())}");
            log($"player: road kinks: island road skin within {radius:0} m: {SurfaceKinks.Text(skin.Measure())}");

            var msc = new SurfaceKinks();
            int meshes = 0, others = 0, unreadable = 0;
            int terrain = LayerMask.NameToLayer("Terrain");
            foreach (var c in FindObjectsOfType<Collider>())
            {
                if (!c.CompareTag("Concrete") || c.gameObject.layer != terrain || c.isTrigger) continue;
                if (islandObject != null && c.transform.IsChildOf(islandObject.transform)) continue;
                var mc = c as MeshCollider;
                if (mc == null || mc.sharedMesh == null) { others++; continue; }
                var mesh = mc.sharedMesh;
                var v = mesh.vertices;
                if (v == null || v.Length == 0) { unreadable++; continue; }
                meshes++;
                var t = mesh.triangles;
                var to = mc.transform;
                for (int i = 0; i < t.Length; i += 3)
                    msc.Add(ToVec3(to.TransformPoint(v[t[i]])), ToVec3(to.TransformPoint(v[t[i + 1]])), ToVec3(to.TransformPoint(v[t[i + 2]])), meshes);
            }
            log($"player: road kinks: MSC asphalt ({meshes} meshes, {others} other colliders, {unreadable} unreadable): {SurfaceKinks.Text(msc.Measure())}");
        }

        // What a wheel's ray hit (HandlingProbe's hop lines): "skin", "ramp", "road ground" (in a road, no skin) or "ground" on an
        // island chunk, else the collider's name.
        internal static string SurfaceOf(RaycastHit hit)
        {
            var mc = hit.collider as MeshCollider;
            if (mc == null || mc.sharedMesh == null) return hit.collider != null ? hit.collider.name : "nothing";
            int fillets, skin, i = hit.triangleIndex * 3;
            if (!filletFrom.TryGetValue(mc.sharedMesh, out fillets)) return mc.name;
            if (skinFrom.TryGetValue(mc.sharedMesh, out skin) && i >= skin) return "skin";
            if (i >= fillets) return "ramp";
            float[] roads;
            return roadsOf.TryGetValue(mc.sharedMesh, out roads) && roads != null && OnRoad(roads, hit.point.x, hit.point.z) ? "road ground" : "ground";
        }

        // Whether x, z lies in one of a chunk's road triangles (x, z of three corners each).
        static bool OnRoad(float[] roads, float x, float z)
        {
            for (int k = 0; k + 5 < roads.Length; k += 6)
            {
                float d1 = (x - roads[k + 2]) * (roads[k + 1] - roads[k + 3]) - (roads[k] - roads[k + 2]) * (z - roads[k + 3]);
                float d2 = (x - roads[k + 4]) * (roads[k + 3] - roads[k + 5]) - (roads[k + 2] - roads[k + 4]) * (z - roads[k + 5]);
                float d3 = (x - roads[k]) * (roads[k + 5] - roads[k + 1]) - (roads[k + 4] - roads[k]) * (z - roads[k + 1]);
                bool neg = d1 < 0f || d2 < 0f || d3 < 0f, pos = d1 > 0f || d2 > 0f || d3 > 0f;
                if (!(neg && pos)) return true;
            }
            return false;
        }

        // Drops chunks the player has walked away from, once a second.
        void PruneChunks()
        {
            if (chunks.Count == 0 || player == null || placedGeneration != island.Generation || Time.realtimeSinceStartup < nextPrune) return;
            nextPrune = Time.realtimeSinceStartup + 1f;

            var at = island.IslandToSkyrim(ToVec3(Feet()));
            int cx = CollisionChunk.ChunkIndex(at.x), cy = CollisionChunk.ChunkIndex(at.y);
            var drop = new List<long>();
            foreach (var key in chunks.Keys)
            {
                int x = (int)(key >> 32), y = (int)key;
                if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) > KeepRadius) drop.Add(key);
            }
            foreach (var key in drop)
            {
                DestroyChunk(chunks[key]);
                chunks.Remove(key);
                if (seams != null)
                {
                    Vec3 a, b;
                    ChunkSquare(key, out a, out b);
                    seams.Forget(a.x, a.z, b.x, b.z);
                }
                chunkChanges++;
            }
            if (drop.Count == 0) return;
            log($"player: dropped {drop.Count} far chunks, {chunks.Count} left around ({cx},{cy})");
            foreach (var v in vehicles) v.CheckGroundNow();  // runs later this LateUpdate, before the next physics step
        }

        // Puts the player down at the anchor once the ground under it has arrived. Until then it
        // is held there with the motor off, so it doesn't fall.
        void Settle()
        {
            if (holdingGeneration != island.Generation)
            {
                holdingGeneration = island.Generation;
                holdSince = Time.realtimeSinceStartup;
                holdLogged = false;
            }

            var anchor = ToVector3(island.SkyrimToIsland(island.Anchor));
            Vector3 ground;
            bool ready = FindGround(anchor, out ground);
            var target = (ready ? ground : anchor) + Vector3.up * SpawnClearance;
            var carrier = Array.Find(vehicles, v => v.Carries(player));
            if (carrier != null)
                carrier.CarryTo(Feet(), ready ? ground : anchor);  // the player sits in it and comes along
            else
            {
                player.position += target - Feet();
                player.rotation = Quaternion.Euler(0f, Coords.SkyrimAngleToUnity(island.AnchorHeading), 0f);
            }
            var body = player.GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic) body.velocity = Vector3.zero;
            haveLastFeet = false;
            haveGrounded = false;
            velocity = new Vec3();

            if (!ready)
            {
                SetMotor(false);
                if (!holdLogged && Time.realtimeSinceStartup - holdSince > 3f)
                {
                    holdLogged = true;
                    log($"player: still waiting for the ground at the gen {island.Generation} anchor ({chunks.Count} chunks so far)");
                }
                return;
            }

            SetMotor(true);
            placedGeneration = island.Generation;
            log($"player: placed on the island for gen {island.Generation} after {Time.realtimeSinceStartup - holdSince:0.0} s, feet at ({target.x:0.00},{target.y:0.00},{target.z:0.00})");
        }

        // The island surface closest in height to p, straight above or below it.
        bool FindGround(Vector3 p, out Vector3 ground)
        {
            ground = p;
            bool found = false;
            foreach (var y in IslandSurfaces(p))
            {
                if (!found || Mathf.Abs(y - p.y) < Mathf.Abs(ground.y - p.y)) ground = new Vector3(p.x, y, p.z);
                found = true;
            }
            return found;
        }

        // Heights of every upward-facing island surface within GroundSearch above or below p, top
        // first. Cast at the island's own chunks only (Collider.Raycast, each chunk whose bounds hold p:
        // a static's triangle goes to the chunk of its middle and can reach chunks away, a bridge's deck or
        // a cliff), again from just below each hit, since a chunk holds the land and the statics in one
        // collider. A cast through the whole scene went on from just below whatever it met first: a tool
        // stood a few centimetres into the garage's floor, or the Satsuma's collider over it, left the next
        // cast starting under the floor, and the garage board set the floor jack on the terrain 1.5 m below.
        readonly List<float> surfaces = new List<float>();
        readonly List<MeshCollider> chunkColliders = new List<MeshCollider>();
        int chunkCollidersFor = -1;  // chunkChanges when chunkColliders was filled
        int chunkChanges;
        List<float> IslandSurfaces(Vector3 p)
        {
            surfaces.Clear();
            if (islandObject == null) return surfaces;
            if (chunkCollidersFor != chunkChanges)
            {
                chunkColliders.Clear();
                foreach (var kv in chunks)
                {
                    var c = kv.Value != null ? kv.Value.GetComponent<MeshCollider>() : null;
                    if (c != null) chunkColliders.Add(c);
                }
                chunkCollidersFor = chunkChanges;
            }
            float top = p.y + GroundSearch, bottom = p.y - GroundSearch;
            for (int n = 0; n < chunkColliders.Count; n++)
            {
                var collider = chunkColliders[n];
                if (collider == null || !collider.enabled) continue;
                var b = collider.bounds;
                if (p.x < b.min.x || p.x > b.max.x || p.z < b.min.z || p.z > b.max.z) continue;
                var from = new Vector3(p.x, top, p.z);
                RaycastHit hit;
                for (int i = 0; i < 32 && from.y > bottom && collider.Raycast(new Ray(from, Vector3.down), out hit, from.y - bottom); i++)
                {
                    surfaces.Add(hit.point.y);
                    from = hit.point + Vector3.down * 0.01f;
                }
            }
            surfaces.Sort();
            surfaces.Reverse();  // top first
            return surfaces;
        }

        // Puts the player back on top when it has fallen through the island: no island surface
        // under its feet any more, but one above (stepped out of a vehicle into a rock, whose
        // inside isn't solid, and slipped below the land). The nearest surface above is the land
        // or floor it fell through.
        // A seated player more than ThrownDistance from its vehicle was thrown out of it (a crash
        // flings the seat pivots; DeathGuard puts the ones it knows back) and is checked too.
        void CatchFall()
        {
            if (Time.realtimeSinceStartup < nextFallCheck) return;
            nextFallCheck = Time.realtimeSinceStartup + FallCheckEvery;
            var feet = Feet();
            var carrier = Array.Find(vehicles, v => v.Carries(player));
            if (carrier != null)
            {
                float away = Vector3.Distance(feet, carrier.Position);
                if (away < ThrownDistance) return;
                if (Time.realtimeSinceStartup - lastThrownLog > 1f)
                {
                    lastThrownLog = Time.realtimeSinceStartup;
                    log($"player: seated in the {carrier.Name} but {away:0.0} m from it, path {ItemLink.Path(player)}");
                }
            }
            // Standing on something isn't falling, even where the rays below miss the floor (next to
            // the garage's shelves they did, and the player was put on the shed's beams).
            if (carrier == null && controller != null && controller.isGrounded) return;
            // On foot, through a hole in the island or below it: back where the player last stood
            // (the lowest surface above could be a bridge or a rock top far over the hole).
            if (carrier == null && haveGrounded && feet.y < lastGrounded.y - FallSlack && Near(feet, lastGrounded) && !IslandBelow(feet))
            {
                PutBack(feet, lastGrounded);
                log($"player: fell into a hole at ({feet.x:0.00},{feet.y:0.00},{feet.z:0.00}), put back at ({lastGrounded.x:0.00},{lastGrounded.y:0.00},{lastGrounded.z:0.00})");
                return;
            }
            var heights = IslandSurfaces(feet);
            if (heights.Count == 0 || heights[heights.Count - 1] <= feet.y + FallSlack) return;  // ground below, or no island here
            float lowest = heights[heights.Count - 1];  // the lowest, all of them above the feet
            float above = FallRescue.Target(carrier == null, haveGrounded && Near(feet, lastGrounded), lastGrounded.y, feet.y, lowest);
            if (float.IsNaN(above)) return;  // on foot, only a ceiling above: not a floor fallen through
            PutBack(feet, new Vector3(feet.x, above, feet.z));
            log($"player: fell through the island at ({feet.x:0.00},{feet.y:0.00},{feet.z:0.00}), put back on top at {above:0.00}");
        }

        // On foot: snaps the player down onto the step below instead of letting it run off each one
        // into the air (down Skyrim's stairs at MotorBoost's speed it was airborne half the time), and
        // smooths the eye Skyrim's camera hangs at over the steps (StepSmoother). Not while rising (a
        // jump) or more than SnapWindow after the player last stood on something (a real fall).
        const float SnapWindow = 0.25f;
        float ownStepOffset = -1f;  // MSC's own CharacterController.stepOffset while ours is in
        void StepHeight(bool on)
        {
            if (controller == null) return;
            if (on && ownStepOffset < 0f)
            {
                ownStepOffset = controller.stepOffset;
                controller.stepOffset = Mathf.Max(ownStepOffset, Mathf.Min(StepUp, controller.height * 0.5f));
                log($"player: step height {ownStepOffset:0.00} m raised to {controller.stepOffset:0.00}");
            }
            else if (!on && ownStepOffset >= 0f)
            {
                controller.stepOffset = ownStepOffset;
                ownStepOffset = -1f;
            }
        }
        void StepWalk()
        {
            StepHeight(playing);
            if (!playing || controller == null || !controller.enabled || islandObject == null || Array.Find(vehicles, v => v.Carries(player)) != null)
            {
                steps.Reset();
                haveWalkFeet = false;
                return;
            }
            var feet = Feet();
            if (controller.isGrounded) groundedAt = Time.time;
            else if (Time.time - groundedAt < SnapWindow && haveWalkFeet && feet.y <= walkFeet.y)
            {
                RaycastHit hit;
                if (Physics.Raycast(feet + Vector3.up * 0.05f, Vector3.down, out hit, StepSmoother.MaxStep + 0.05f) && hit.collider.transform.parent == islandObject.transform)
                {
                    controller.Move(Vector3.down * (hit.distance - 0.04f));
                    feet = Feet();
                }
            }
            walkFeet = feet;
            haveWalkFeet = true;
            steps.Update(ToVec3(feet), controller.isGrounded, Time.deltaTime);
        }

        // Whirlwind Sprint (PlayerShout): on foot, the way the player faces.
        void StartDash(byte[] payload, int size)
        {
            if (size < sizeof(PlayerShout) || player == null) return;
            PlayerShout s;
            fixed (byte* p = payload) s = *(PlayerShout*)p;
            var forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
            if (!playing || Driven() != null || forward.sqrMagnitude < 1e-4f || !dash.Start(s.shout, s.words)) return;
            dashDirection = forward.normalized;
            dashLength = ShoutDash.Distance(s.words);
            dashHeld = 0f;
            dashWaiting = true;
            log($"player: Whirlwind Sprint, {s.words} words, dashing {dashLength:0} m");
        }

        // Right after a handover or a load only the collision chunk under the player is built; the
        // ones around it follow over a second or so (Skyrim builds a dash's chunks first). A dash
        // into one not built yet fell through it and CatchFall put the player back where it stood.
        // So the dash waits up to DashWait for the chunks along its whole length, then goes, and
        // stops DashEdge short of any chunk still missing instead of running off the island.
        const float DashWait = 1f;
        const float DashEdge = 0.5f;
        float dashLength;  // m, the whole dash
        float dashHeld;  // s of physics time held so far: a pause (Freeze) doesn't count
        bool dashWaiting;  // not moved yet: waiting for the chunks along it
        Func<long, bool> chunkBuilt;

        // True when the collision chunks along the dash are built for `metres` from `from`; clear is
        // how far they reach (metres when they all are).
        bool BuiltAhead(Vector3 from, float metres, out float clear)
        {
            if (chunkBuilt == null) chunkBuilt = chunks.ContainsKey;
            var at = island.IslandToSkyrim(ToVec3(from));
            var to = island.IslandToSkyrim(ToVec3(from + dashDirection));
            float dx = to.x - at.x, dy = to.y - at.y, length = (float)Math.Sqrt(dx * dx + dy * dy);
            clear = metres;
            if (length < 1e-3f) return true;
            return DashPath.Metres(at.x, at.y, dx / length, dy / length, metres, chunkBuilt, out clear);
        }

        // Moves the player along its dash this physics step, through the controller so a wall stops
        // it (it climbs steps as walking does), then down onto the ground within a step's length
        // below, so it follows a slope down and stays grounded for CatchLaunch, CatchFall and
        // StepWalk; off a ledge it flies on level. True when it moved.
        bool Dash(VehicleLink driven)
        {
            if (!dash.Active) return false;
            if (!playing || driven != null || controller == null || !controller.enabled)
            {
                dash.Stop();
                return false;
            }
            var from = Feet();
            if (dashWaiting)
            {
                float clear;
                bool whole = BuiltAhead(from, dashLength + DashEdge, out clear);
                if (!whole && dashHeld < DashWait)
                {
                    dashHeld += Time.fixedDeltaTime;
                    return false;
                }
                float waited = dashHeld;
                dashWaiting = false;
                if (!whole)
                    log($"player: Whirlwind Sprint: the ground {Mathf.Max(clear - DashEdge, 0f):0.0} m ahead still isn't built after {waited:0.0} s, dashing to its edge");
                else if (waited > 0f)
                    log($"player: Whirlwind Sprint waited {waited:0.00} s for the ground ahead");
            }
            float step = dash.Step(Time.fixedDeltaTime);
            float ahead;
            if (!BuiltAhead(from, step + DashEdge, out ahead))
            {
                step = Mathf.Max(ahead - DashEdge, 0f);
                dash.Stop();
                log("player: Whirlwind Sprint stopped at the edge of the built ground");
            }
            controller.Move(dashDirection * step);
            var moved = Vector3.ProjectOnPlane(Feet() - from, Vector3.up).magnitude;
            RaycastHit hit;
            if (!controller.isGrounded && islandObject != null && Physics.Raycast(Feet() + Vector3.up * 0.05f, Vector3.down, out hit, step + 0.05f) &&
                hit.collider.transform.parent == islandObject.transform)
                controller.Move(Vector3.down * hit.distance);
            if (dash.Active && step > 0.01f && moved < step * 0.3f)
            {
                dash.Stop();
                log("player: Whirlwind Sprint stopped by a wall");
            }
            return true;
        }

        // Remembers where the player stands on foot, and puts it back there when it shoots up
        // faster than any jump (see LaunchSpeed). True when it was put back.
        bool CatchLaunch(Vector3 feet)
        {
            if (controller != null && controller.isGrounded)
            {
                lastGrounded = feet;
                haveGrounded = true;
                return false;
            }
            if (!haveLastFeet || !haveGrounded) return false;
            float rise = (feet.y - lastFeet.y) / Time.fixedDeltaTime;
            if (rise < LaunchSpeed || !Near(feet, lastGrounded)) return false;
            PutBack(feet, lastGrounded);
            log($"player: launched up at {rise:0.0} m/s from ({feet.x:0.00},{feet.y:0.00},{feet.z:0.00}), put back at ({lastGrounded.x:0.00},{lastGrounded.y:0.00},{lastGrounded.z:0.00})");
            return true;
        }

        static bool Near(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude < GroundedReach;

        // Any island surface under p, down to HoleDepth: where there is none the player fell into
        // a hole (or off the island) rather than off a ledge.
        const float HoleDepth = 500f;
        bool IslandBelow(Vector3 p)
        {
            if (islandObject == null) return true;
            var from = p + Vector3.up * FallSlack;
            float bottom = p.y - HoleDepth;
            RaycastHit hit;
            for (int i = 0; i < 32 && from.y > bottom && Physics.Raycast(from, Vector3.down, out hit, from.y - bottom); i++)
            {
                if (hit.collider.transform.parent == islandObject.transform) return true;
                from = hit.point + Vector3.down * 0.01f;
            }
            return false;
        }

        // Moves the player's feet to `to`, standing still.
        void PutBack(Vector3 feet, Vector3 to)
        {
            player.position += to + Vector3.up * SpawnClearance - feet;
            var body = player.GetComponent<Rigidbody>();
            if (body != null && !body.isKinematic) body.velocity = Vector3.zero;
            if (motor != null)
            {
                var setVelocity = motor.GetType().GetMethod("SetVelocity", new[] { typeof(Vector3) });
                if (setVelocity != null) setVelocity.Invoke(motor, new object[] { Vector3.zero });
            }
            haveLastFeet = false;
            velocity = new Vec3();
            dash.Stop();  // not on from the rescue spot
        }

        void SetMotor(bool on)
        {
            if (motor == null) return;
            if (!on && motor.enabled)
            {
                motor.enabled = false;
                motorDisabled = true;
            }
            else if (on && motorDisabled)
            {
                motor.enabled = true;
                motorDisabled = false;
                // Drop whatever speed it had before it was stopped (falling, walking).
                var setVelocity = motor.GetType().GetMethod("SetVelocity", new[] { typeof(Vector3) });
                if (setVelocity != null) setVelocity.Invoke(motor, new object[] { Vector3.zero });
            }
        }

        // ---- Pose ----

        void FillPose(ref PlayerState s)
        {
            s.flags = Wire.PlayerValid;
            if (controller != null && controller.enabled && controller.isGrounded) s.flags |= Wire.PlayerGrounded;  // Skyrim's fall damage
            if (block.Blocking) s.flags |= Wire.PlayerBlocking;  // Skyrim's block
            if (PocketLink.ToolsOut()) s.flags |= Wire.PlayerTools;  // Skyrim shows MSC's tools icon
            var pos = island.IslandToSkyrim(ToVec3(Feet()));
            s.position[0] = pos.x;
            s.position[1] = pos.y;
            s.position[2] = pos.z;
            s.velocity[0] = velocity.x;
            s.velocity[1] = velocity.y;
            s.velocity[2] = velocity.z;
            s.heading = Coords.UnityAngleToSkyrim(player.eulerAngles.y);
            if (fpsCamera != null)
            {
                float pitch = fpsCamera.eulerAngles.x;
                if (pitch > 180f) pitch -= 360f;
                s.pitch = pitch * Mathf.Deg2Rad;
            }
            s.stance = Stance.FromCrouchState(crouch != null ? crouch.ActiveStateName : null);
            s.throwCharge = charge.WireCharge(Time.realtimeSinceStartup);  // Skyrim's HUD shows it
            var tv = chase.Active;
            var view = tv != null ? tv : viewCamera;
            if (view != null)
            {
                var cam = view.transform;
                var eye = cam.position - Feet() + (tv == null ? Vector3.up * steps.Offset : Vector3.zero);  // glides over stairs (StepWalk)
                CameraPose.Fill(ref s, ToVec3(eye), ToVec3(cam.right), ToVec3(cam.up), view.fieldOfView);
                if (tv != null) CameraPose.Chase(ref s, cam.eulerAngles.y, cam.eulerAngles.x);
                else CameraPose.View(ref s, cam.eulerAngles.y, cam.eulerAngles.x);
            }
            FillNeeds(ref s);
        }

        // MSC's needs bars (and drunk level) for Skyrim's HUD.
        void FillNeeds(ref PlayerState s)
        {
            if (needs == null)
            {
                var globals = HutongGames.PlayMaker.FsmVariables.GlobalVariables;
                needs = new HutongGames.PlayMaker.FsmFloat[NeedGlobals.Length];
                for (int i = 0; i < needs.Length; i++)
                {
                    needs[i] = globals.FindFsmFloat(NeedGlobals[i]);
                    if (needs[i] == null) log($"player: global {NeedGlobals[i]} not found");
                }
            }
            for (int i = 0; i < needs.Length; i++)
                s.needs[i] = needs[i] != null ? needs[i].Value : 0f;
            s.flags |= Wire.PlayerNeeds;
        }

        // A part under the crosshair whose Removal FSM is in "Mouse over", where a right click takes it off. MSC sets
        // GUIdisassemble only as that state starts, and its GUI/Icons clears every GUI flag each time it cycles (every 5 s
        // while a door's own use hand is up), so the flag alone came and went while the part stayed removable.
        static int removalFrame = -1;
        static bool removalUnder;

        // Once a frame (HandsFree and SendLookAt both ask): a raycast and Camera.main's tag search.
        static bool RemovalUnder()
        {
            if (removalFrame == Time.frameCount) return removalUnder;
            removalFrame = Time.frameCount;
            removalUnder = RemovalUnderNow();
            return removalUnder;
        }

        static bool RemovalUnderNow()
        {
            var cam = Camera.main;
            RaycastHit hit;
            if (cam == null || !Physics.Raycast(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), out hit, 1f, 1 << 19)) return false;
            foreach (var fsm in hit.collider.GetComponents<PlayMakerFSM>())
                if (fsm.FsmName == "Removal" && fsm.enabled && fsm.ActiveStateName == "Mouse over") return true;
            return false;
        }

        static bool GlobalBool(HutongGames.PlayMaker.FsmVariables globals, string name)
        {
            var b = globals.FindFsmBool(name);
            return b != null && b.Value;
        }

        // MSC's interaction prompt (globals GUIinteraction: "IGNITION", item names; GUIuse: the hand
        // icon on doors and hatches; GUIassemble and GUIdisassemble: a part going on or off the car), sent to Skyrim when it changes, and again from scratch each time
        // MSC gets the player. A full ring retries next frame.
        void SendLookAt(Link link, bool playing)
        {
            if (!playing) { lookAtSent = null; return; }
            var globals = HutongGames.PlayMaker.FsmVariables.GlobalVariables;
            var global = globals.FindFsmString("GUIinteraction");
            uint flags = LookAt.Flags(GlobalBool(globals, "GUIuse"), GlobalBool(globals, "GUIassemble"), GlobalBool(globals, "GUIdisassemble") || RemovalUnder());
            var partName = globals.FindFsmString("PickedPart");
            var text = LookAt.Text(global != null ? global.Value : null, partName != null ? partName.Value : null,
                GlobalBool(globals, "OptionsPartNames"), ref flags);
            var key = flags + ":" + text;
            if (key == lookAtSent) return;
            var payload = LookAt.Encode(text, flags);
            if (link.Send(MessageType.LookAtText, payload, payload.Length)) lookAtSent = key;
        }

        // MSC's subtitle line (global GUIsubtitle: the player's swearing), same rules as SendLookAt.
        void SendSubtitle(Link link, bool playing)
        {
            if (!playing) { subtitleSent = null; return; }
            var global = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmString("GUIsubtitle");
            var text = global != null && global.Value != null ? global.Value : "";
            if (text == subtitleSent) return;
            var payload = LookAt.Encode(text);
            if (link.Send(MessageType.Subtitle, payload, payload.Length)) subtitleSent = text;
        }

        // The gear MSC's GUIGearObject shows bottom right while driving (global GUIgear, set by the
        // vehicle's GearIndicator FSM: "N", "2", "3 HIGH"); nothing on foot.
        void SendGear(Link link, bool playing)
        {
            if (!playing) { gearSent = null; return; }
            string text = "";
            if (Driven() != null)
            {
                var global = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmString("GUIgear");
                if (global != null && global.Value != null) text = global.Value;
            }
            if (text == gearSent) return;
            var payload = LookAt.Encode(text);
            if (link.Send(MessageType.GearText, payload, payload.Length)) gearSent = text;
        }

        // Bottom of the player's capsule, which is what Skyrim's position means.
        Vector3 Feet()
        {
            if (controller == null) return player.position;
            var center = player.TransformPoint(controller.center);
            return center - Vector3.up * (controller.height * 0.5f * player.lossyScale.y);
        }

        // ---- Helpers ----

        static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);
        static Vector3 ToVector3(Vec3 v) => new Vector3(v.x, v.y, v.z);

        void OnApplicationFocus(bool focused) { if (probe != null) probe.Focus(focused); }

        void OnDestroy()
        {
            if (InputShim.Feed == FeedInput) InputShim.Feed = null;
            Freeze(false);
            RestoreAudio.Forget();  // a restore cut off here never ran its finally (MSC's menu load mutes and resets it)
        }
    }
}
