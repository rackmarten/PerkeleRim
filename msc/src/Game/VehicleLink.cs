using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // One MSC vehicle on the collision island, driven by PlayerLink (one instance per vehicle):
    //  - when the player is put down on a new anchor on foot, the vehicle is parked next to it, or
    //    at the spot the anchor names for it (ParkAt); a vehicle on call (the moped, the Kekmet, the
    //    Gifu) is instead put away until the player calls it (Summon), which parks it in front of the
    //    player wherever it was;
    //  - when the player sits in it, the vehicle carries the player to the new anchor instead;
    //  - while there is no island ground under it, it is held (kinematic) and keeps its speed for
    //    when the ground arrives, so it never falls off the edge of the streamed area;
    //  - writes VehicleState (Skyrim world space) and VehicleParts (where every object of its model
    //    is relative to the body, and whether MSC draws it) every frame into its wire id's slot.
    public unsafe class VehicleLink
    {
        // Drop the vehicle from this high above the ground so its wheels settle on it, or from a bit
        // above the height it stood at in MSC when that is more (the Kekmet's big wheels).
        const float ParkClearance = 0.6f;
        const float RestMargin = 0.15f;
        const float GroundCheckEvery = 0.25f;
        // Half width and half length (meters) of the ground that must be flat where a vehicle parks
        // (van sized; generous for the moped), and how uneven it may be.
        static readonly Vector2 VanHalfSize = new Vector2(1f, 2.3f);
        // The parts MSC turns and spins per wheel, in VehicleState.wheelSpin order (the van's names).
        static readonly string[] WheelModels = { "wheelFL/tire", "wheelFR/tire", "wheelRL/tire", "wheelRR/tire" };

        readonly string objectName;
        readonly string driverName;   // PlayerCurrentVehicle while driving it
        readonly Vector3 parkOffset;  // from the player's feet, in the player's frame (meters); x = 0: ahead
        readonly Vector3? callOffset; // where Summon parks it instead of parkOffset, null = parkOffset
        bool calling;                 // Summon is parking it
        readonly uint wireId;         // VehicleState.vehicle
        readonly bool onCall;         // only parked by Summon, put away until then
        readonly string keyVariable;  // global Int the ignition checks, null = no key needed
        readonly Island island;
        readonly Action<string> log;
        readonly Func<Vector3, Vector3?> findGround;
        readonly Func<int, int, bool> hasChunk;  // whether the island has that chunk (CollisionChunk.ChunkIndex x, y)
        readonly VehicleTune tune;

        Transform car;
        Transform[] wheels;
        Drivetrain drivetrain;  // its engine, for VehicleState's engine flags (v62); null without one
        float clearance = ParkClearance;
        readonly VehicleModel model = new VehicleModel();
        Rigidbody body;
        uint placedGeneration;
        bool held;
        Vector3 heldVelocity, heldAngular;
        bool waitLogged;  // logged that it waits for the island under its wheels, this hold
        float nextGroundCheck;
        float nextTopUp;
        bool toppedUp;  // KeepFull logged its first top-up
        bool lastDriven;
        float nextFind;
        float nextReport;   // realtime of the next riding report
        float reportUntil;  // reports every half second until then (after righting it)
        // Where it was left in Skyrim (pose and worldspace or interior), kept up to date while it is
        // on the island; null until it was first placed. A new anchor elsewhere puts it away.
        Snapshot.Body home;
        bool away;
        // Where it last stood on its wheels (the ground under it, Skyrim units), for putting it back
        // when it sinks into the island: the nearest surface above could be a cliff.
        bool haveStood;
        Vec3 stood;
        float nextRescueLog;
        bool restoring;       // Restore placed it; before it is let go it must not be inside the island's statics
        uint spotGeneration;  // anchor generation the spot below is for, 0 = none
        Vec3 spot;            // Skyrim units, the ground under the vehicle's middle
        float spotHeading;    // Skyrim radians

        public VehicleLink(string objectName, string driverName, Vector3 parkOffset, uint wireId, bool onCall, string keyVariable,
            VehicleTune.Settings? tuning, Island island, Func<Vector3, Vector3?> findGround, Func<int, int, bool> hasChunk, Action<string> log,
            Vector3? callOffset = null)
        {
            this.callOffset = callOffset;
            this.hasChunk = hasChunk;
            this.objectName = objectName;
            this.driverName = driverName;
            this.parkOffset = parkOffset;
            this.wireId = wireId;
            this.onCall = onCall;
            this.keyVariable = keyVariable;
            this.island = island;
            this.findGround = findGround;
            this.log = log;
            tune = tuning.HasValue ? new VehicleTune(tuning.Value, driverName, log) : null;  // null: as MSC has it
        }

        // The ground the vehicle stood on before it was first moved, for the island chunks: the
        // wheels may only see some layers, and grip may come from its material or tag. Null until known.
        public Collider Ground { get; private set; }

        // For CrashSensor: the vehicle's body, its name, and a count of the times it was moved or held
        // by hand (its velocity jumps then without a hit).
        public Rigidbody Body => body;
        public string Name => driverName;
        public Transform Car => car;  // null until the vehicle is found
        public string ObjectName => objectName;
        public Vector3 Position => car != null ? car.position : Vector3.zero;
        public int Moves { get; private set; }
        // The moped keeps a full tank (MSC fills it only from a two-stroke jerry can); the van, the
        // Kekmet and the Gifu burn their diesel and fill up at Skyrim's pumps (FuelLink).
        public bool EndlessFuel { get; set; }
        // Litres, for a tank whose Data has no MaxCapacity (the Gifu's); 0 reads it from the tank.
        public float TankSize { get; set; }
        // The object whose Data FSM holds the tank's level, when it isn't the vehicle's own FuelTank child:
        // the Satsuma's tank is a part, its level in MSC's database (Database/DatabaseMechanics/FuelTank).
        public string TankPath { get; set; }
        // Burns MSC's 98 (the Satsuma), filled from its 98 pump; the rest burn diesel.
        public bool Petrol { get; set; }
        Transform tankObject;  // TankPath found
        float capLimit;  // Fuel.PourLimit read from the cap trigger, 0 = none
        bool capRead;    // read, or nothing to read
        float nextCapRead;
        // Half width and half length (meters) of the ground that must be flat where it parks, around
        // its origin: van sized unless set (the Gifu's is longer).
        public Vector2 ParkHalfSize { get; set; } = VanHalfSize;
        // Objects its model leaves out, drawn otherwise (the Satsuma's attached parts); null = none.
        public Predicate<Transform> Exclude { get; set; }
        // Left where MSC has it until something places it (SetDown, Summon): the Satsuma stays in MSC's
        // garage with its loose parts, not on the island, until the Satsuma bay's move (GarageMover) or
        // the debug command "satsuma here" brings it.
        public bool LeftAlone { get; set; }
        public string Contact(float within) => tune != null ? tune.Contact(within) : "";
        // The driven vehicle's impacts this physics step (CrashSensor), for the engine's stall guard.
        public void Impacts(bool inImpact, float impact) { if (tune != null) tune.Impacts(inImpact, impact); }

        bool PlayerDriving
        {
            get
            {
                var v = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmString("PlayerCurrentVehicle");
                return v != null && v.Value == driverName;
            }
        }

        // The active root object named name. GameObject.Find reads a '/' as a path, and the Gifu's
        // name has one (GIFU(750/450psi)), so such a name is looked up among the rigidbodies instead.
        static GameObject FindRoot(string name)
        {
            if (name.IndexOf('/') < 0) return GameObject.Find(name);
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
                if (body.transform.parent == null && body.name == name) return body.gameObject;
            return null;
        }

        public void Find()
        {
            if (car != null || Time.realtimeSinceStartup < nextFind) return;
            nextFind = Time.realtimeSinceStartup + 1f;
            var go = FindRoot(objectName);
            if (go == null) return;
            car = go.transform;
            body = go.GetComponent<Rigidbody>();
            Moves++;
            placedGeneration = 0;
            held = false;
            heldHung.Clear();
            released.Clear();
            float rest;
            Ground = ColliderBelow(car, out rest);
            clearance = Ground != null ? Mathf.Clamp(rest + RestMargin, ParkClearance, 3f) : ParkClearance;
            if (tune != null) tune.Attach(car, body);
            drivetrain = go.GetComponent<Drivetrain>();
            levelSent = null;
            starting = null;
            electrics = null;
            wheels = new Transform[WheelModels.Length];
            int found = 0;
            for (int i = 0; i < wheels.Length; i++)
                if ((wheels[i] = car.Find(WheelModels[i])) != null) found++;
            log($"vehicle: {driverName} has {found}/{wheels.Length} wheel models, parks {clearance:0.00} m up");
            // The pose goes out every rendered frame; without this it only moves on 50 Hz physics steps.
            if (body != null && body.interpolation == RigidbodyInterpolation.None)
            {
                body.interpolation = RigidbodyInterpolation.Interpolate;
                log($"vehicle: {driverName} rigidbody interpolation on");
            }
            log($"vehicle: found {objectName} (rigidbody {(body != null)}), resting on " +
                (Ground != null ? $"{Ground.name} layer {Ground.gameObject.layer} ({LayerMask.LayerToName(Ground.gameObject.layer)}) tag {Ground.tag} material {(Ground.sharedMaterial != null ? Ground.sharedMaterial.name : "none")}" : "nothing"));
            GiveKey();
            Refuel();
        }

        // The vehicle's model (VehicleModel, named like PlayerCurrentVehicle: Hayosiko, Jonnez,
        // Kekmet), sent to Skyrim once per link session: Skyrim draws the vehicle from it (VehicleView
        // finds it by name) and poses its nodes from VehicleParts.
        public void SendModel(ModelSender models, Transform player)
        {
            if (car == null || (LeftAlone && !OnIsland)) return;  // the Satsuma at MSC's home: not read until it comes over
            var at = car;
            var exclude = Exclude;
            model.Id = models.IdForRead(driverName, () => model.Read(driverName, at, player, models, log, exclude));
        }

        // The tank's level and capacity (<vehicle>/FuelTank :: Data); either may be null.
        void FuelTank(out HutongGames.PlayMaker.FsmFloat level, out HutongGames.PlayMaker.FsmFloat capacity, System.Text.StringBuilder names)
        {
            level = capacity = null;
            var tank = car == null ? null : TankPath == null ? car.Find("FuelTank") : TankObject();
            if (tank == null) return;
            foreach (var fsm in tank.GetComponents<PlayMakerFSM>())
            {
                if (fsm.FsmName != "Data") continue;
                foreach (var f in fsm.FsmVariables.FloatVariables)
                {
                    if (names != null) names.Append($" {f.Name}={f.Value:0.##}");
                    if (f.Name.IndexOf("Level", StringComparison.OrdinalIgnoreCase) >= 0) level = f;
                    else if (f.Name.IndexOf("Capacity", StringComparison.OrdinalIgnoreCase) >= 0 || f.Name.StartsWith("Max", StringComparison.OrdinalIgnoreCase)) capacity = f;
                }
            }
        }

        // TankPath's object, looked up once a second until found (GameObject.Find takes a path).
        Transform TankObject()
        {
            if (tankObject != null || Time.realtimeSinceStartup < nextTankFind) return tankObject;
            nextTankFind = Time.realtimeSinceStartup + 1f;
            var go = GameObject.Find(TankPath);
            if (go != null) tankObject = go.transform;
            return tankObject;
        }
        float nextTankFind;

        // The tank's level and capacity in litres; false when the vehicle or its tank isn't found.
        public bool Tank(out float level, out float capacity)
        {
            HutongGames.PlayMaker.FsmFloat l, c;
            FuelTank(out l, out c, null);
            level = l != null ? l.Value : 0f;
            if (c == null) ReadCapLimit();
            capacity = Fuel.Capacity(c != null ? c.Value : float.NaN, capLimit > 0f ? capLimit : TankSize);
            return l != null && capacity > 0f;
        }

        // The tank's Data floats, for the log (" FluidGasoline=36 FuelLevel=36 ...").
        public string TankFloats()
        {
            HutongGames.PlayMaker.FsmFloat l, c;
            var names = new System.Text.StringBuilder();
            FuelTank(out l, out c, names);
            return names.Length > 0 ? names.ToString() : " no tank";
        }

        public void SetFuel(float level)
        {
            HutongGames.PlayMaker.FsmFloat l, c;
            FuelTank(out l, out c, null);
            SetLevel(l, level);
        }

        // The tank's level set, and for a database tank (TankPath: the Satsuma's) what's in it scaled with it
        // (SatsumaFluids.ScaleFluids), so MSC's level and its fluids agree: a tank of nothing, or free fuel, otherwise.
        void SetLevel(HutongGames.PlayMaker.FsmFloat level, float value)
        {
            if (level == null) return;
            float from = level.Value;
            level.Value = value;
            if (TankPath == null) return;
            var tank = TankObject();
            if (tank == null) return;
            foreach (var fsm in tank.GetComponents<PlayMakerFSM>())
            {
                if (fsm.FsmName != "Data") continue;
                var floats = new List<HutongGames.PlayMaker.FsmFloat>();
                int gasoline = -1;
                foreach (var f in fsm.FsmVariables.FloatVariables)
                {
                    if (!f.Name.StartsWith("Fluid", StringComparison.Ordinal)) continue;
                    if (f.Name == "FluidGasoline") gasoline = floats.Count;
                    floats.Add(f);
                }
                var amounts = new float[floats.Count];
                for (int i = 0; i < amounts.Length; i++) amounts[i] = floats[i].Value;
                SatsumaFluids.ScaleFluids(amounts, from, value, gasoline);
                for (int i = 0; i < amounts.Length; i++) floats[i].Value = amounts[i];
            }
        }

        // Which side the fuel filler is on (+1 right, -1 left) and how far ahead of the vehicle's
        // middle (Skyrim units, negative behind); false without one.
        public bool Filler(out int side, out float forward)
        {
            side = -1;
            forward = 0f;
            var filler = car != null ? car.Find("LOD/FuelFiller") : null;
            // The Satsuma's isn't on its LOD: it comes with its fuel tank pipe (MiscParts/fuel tank pipe(xxxxx)/FuelFiller).
            if (filler == null && car != null)
                foreach (var t in car.GetComponentsInChildren<Transform>())
                    if (t.name == "FuelFiller") { filler = t; break; }
            if (filler == null) return false;
            var local = car.InverseTransformPoint(filler.position);
            side = local.x >= 0f ? 1 : -1;
            forward = (float)(local.z * Coords.UnitsPerMeter);
            return true;
        }

        // Logs the tank's floats, since their names were never dumped, and fills an endless tank to
        // its capacity, so the moped from a fresh save runs.
        void Refuel()
        {
            HutongGames.PlayMaker.FsmFloat level, capacity;
            var names = new System.Text.StringBuilder();
            FuelTank(out level, out capacity, names);
            if (names.Length > 0) log($"vehicle: {driverName} fuel tank floats:{names}");
            if (EndlessFuel && level != null && capacity != null && capacity.Value > 0f && level.Value < capacity.Value)
            {
                level.Value = capacity.Value;
                log($"vehicle: filled the {driverName} tank ({level.Name} = {capacity.Name} = {capacity.Value:0.##})");
            }
        }

        // A tank without MaxCapacity (the Gifu's): the level its cap trigger stops pouring at
        // (Fuel.PourLimit), read once its FSM is initialized (PlayMaker can't give a state's actions
        // before: the Gifu's LOD is off until Kumpo is near), tried once a second until then.
        void ReadCapLimit()
        {
            if (capRead || car == null || Time.realtimeSinceStartup < nextCapRead) return;
            nextCapRead = Time.realtimeSinceStartup + 1f;
            try { capLimit = CapLimit(); }
            catch (Exception e)
            {
                capRead = true;
                log($"vehicle: {driverName} cap trigger unreadable ({e.Message}), {TankSize:0} L assumed");
            }
        }

        float CapLimit()
        {
            var cap = car.Find("LOD/FuelFiller/OpenCap");
            if (cap == null) { capRead = true; return 0f; }
            PlayMakerFSM trigger = null;
            foreach (var fsm in cap.GetComponentsInChildren<PlayMakerFSM>(true))
                if (fsm.FsmName == "Trigger") trigger = fsm;
            if (trigger == null) { capRead = true; return 0f; }
            if (trigger.Fsm == null || !trigger.Fsm.Initialized) return 0f;
            capRead = true;
            var floats = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, float>>();
            var compares = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, float>>();
            {
                var fsm = trigger;
                foreach (var f in fsm.FsmVariables.FloatVariables)
                    floats.Add(new System.Collections.Generic.KeyValuePair<string, float>(f.Name, f.Value));
                foreach (var state in fsm.FsmStates)
                    foreach (var action in state.Actions ?? new HutongGames.PlayMaker.FsmStateAction[0])
                    {
                        if (action == null || action.GetType().Name != "FloatCompare") continue;
                        var one = action.GetType().GetField("float1")?.GetValue(action) as HutongGames.PlayMaker.FsmFloat;
                        var two = action.GetType().GetField("float2")?.GetValue(action) as HutongGames.PlayMaker.FsmFloat;
                        if (one != null && two != null && one.UseVariable && !two.UseVariable)
                            compares.Add(new System.Collections.Generic.KeyValuePair<string, float>(one.Name, two.Value));
                    }
            }
            float limit = Fuel.PourLimit(floats, compares);
            var seen = new System.Text.StringBuilder();
            foreach (var f in floats) seen.Append($" {f.Key}={f.Value:0.##}");
            foreach (var c in compares) seen.Append($" {c.Key}<>{c.Value:0.##}");
            log($"vehicle: {driverName} tank has no capacity, its cap trigger has{seen}: " +
                (limit > 0f ? $"{limit:0.#} L" : $"nothing, {TankSize:0} L assumed"));
            return limit;
        }

        // The moped's fuel is endless (EndlessFuel): topped up once a second.
        void KeepFull()
        {
            HutongGames.PlayMaker.FsmFloat level, capacity;
            FuelTank(out level, out capacity, null);
            if (level == null || capacity == null || capacity.Value <= 0f || level.Value >= capacity.Value) return;
            if (!toppedUp) log($"vehicle: {driverName} fuel kept full (was {level.Value:0.##} of {capacity.Value:0.##})");
            toppedUp = true;
            level.Value = capacity.Value;
        }

        // Newer MSC versions make you fetch the van key from your uncle first. Vehicles here are
        // ready to drive, so hand keys over the way MSC's own debug "Keys" command does (saved with the game).
        void GiveKey()
        {
            if (keyVariable == null) return;
            var key = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmInt(keyVariable);
            if (key == null || key.Value >= 1) return;
            key.Value = 1;
            log($"vehicle: gave the player the {driverName} key");
        }

        // Parks the vehicle at spot (Skyrim world space, on the ground) facing heading for that
        // anchor generation, instead of next to the player.
        public void ParkAt(uint generation, Vec3 spot, float heading)
        {
            spotGeneration = generation;
            this.spot = spot;
            spotHeading = heading;
        }

        void Remember()
        {
            if (home == null) home = new Snapshot.Body { Name = objectName, InSpace = true };
            home.Position = island.IslandToSkyrim(Vec3From(car.position));
            var r = car.rotation;
            home.Rotation = new Quat(r.x, r.y, r.z, r.w);
            home.Worldspace = island.Worldspace;
            home.Cell = island.Cell;
        }

        bool InHomeSpace() => home != null && (!home.InSpace || (home.Worldspace == island.Worldspace && home.Cell == island.Cell));

        // Back where it was left, standing still (held until the ground there has arrived).
        void PutHome()
        {
            away = false;
            var at = island.SkyrimToIsland(home.Position);
            var position = new Vector3(at.x, at.y, at.z);
            var rotation = new Quaternion(home.Rotation.x, home.Rotation.y, home.Rotation.z, home.Rotation.w);
            MoveTo(position, rotation, Vector3.zero, Vector3.zero);
            heldVelocity = heldAngular = Vector3.zero;
            nextGroundCheck = 0f;
            log($"vehicle: the {driverName} is where it was left, ({home.Position.x:0},{home.Position.y:0},{home.Position.z:0})");
        }

        // Moves the vehicle to position and rotation (island space) at once, and every body hanging on it along with it,
        // each keeping its pose relative to the vehicle's body. The Satsuma's parts MSC hangs on joints (the battery, the
        // headlights, the doors, the seats, the fenders) are bodies of their own under it, and moving the car's transform
        // left their physics behind: a handover's move broke their joints, the battery dropped off the car and the
        // headlights hung in the air behind it. velocity and angular: the vehicle's speed after the move (what hangs on
        // it moves with it, or stands still while it is held); null keeps every body's own.
        readonly List<Rigidbody> hung = new List<Rigidbody>();
        readonly List<Vector3> hungAt = new List<Vector3>();
        readonly List<Quaternion> hungTurn = new List<Quaternion>();
        readonly List<Vector3> hungMass = new List<Vector3>();  // its centre of mass from the vehicle's, the vehicle's frame
        const float FarHung = 3f;  // meters below the vehicle's body: a loose body under it without a joint this low has fallen off  // its centre of mass from the vehicle's, the vehicle's frame

        // A joint with no connected body ties its body to a fixed point of the world. MSC's parking brakes are such
        // springs (500000 N/m, no slack), added by the brake lever's Add Joint FSM once the vehicle is nearly still: the
        // Kekmet's at BrakePoint1 and BrakePoint2 (30000 N to break), the Gifu's at its ShitTank and Engine (250000 N).
        // Moving the vehicle left that point behind: on the island, kilometres away, the Gifu's first free physics step
        // pulled with about 1e9 N before they broke, and the truck flew off at 2000 m/s; and a spring carried along
        // with it held a called truck at its drop height, then let go of one end and flipped it. So a move that sets
        // the vehicle down somewhere new (a call, a park, back on its wheels) lets each such spring go slack (spring and
        // damper 0) until the vehicle has stood still BrakeStillFor, then anchors it where its body stands and gives it
        // back its force, as MSC's own brake does: the brake holds where the vehicle came to rest. A move that keeps
        // its pose (back where it was left, put away, a shift of the island) carries every joint to the world along at
        // full force, keeping its place on the vehicle: let go there, a vehicle braked on a slope would roll off. One
        // whose world point is over FarWorldJoint from its body (MSC's load put the vehicle back at its own spot after it
        // was put away) is carried at its body instead: kept, that stretch would throw it as before. (connectedAnchor reads zero while Unity works it out itself, so it is
        // set by hand from here on.)
        const float BrakeStillSpeed = 0.08f;  // MSC's Add Joint: MinimumRequiredVelocity
        const float BrakeStillFor = 0.5f;
        readonly List<Joint> worldJoints = new List<Joint>();
        readonly List<Vector3> worldAt = new List<Vector3>();  // its world point, the vehicle's frame
        readonly List<SpringJoint> slack = new List<SpringJoint>();
        readonly List<Vector2> slackForce = new List<Vector2>();  // its spring and damper
        float slackStillSince = -1f;
        const float FarWorldJoint = 1f;  // meters from its body: a brake stretches centimetres, a world point this far was left behind

        void TakeWorldJoints(Vector3 from, Quaternion back, bool setDown)
        {
            worldJoints.Clear();
            worldAt.Clear();
            foreach (var joint in car.GetComponentsInChildren<Joint>(true))
            {
                if (joint.connectedBody != null || OnPlayer(joint.transform)) continue;
                var own = joint.transform.TransformPoint(joint.anchor);
                var spring = joint as SpringJoint;
                if (setDown && spring != null && !slack.Contains(spring))
                {
                    slack.Add(spring);
                    slackForce.Add(new Vector2(spring.spring, spring.damper));
                    spring.spring = 0f;
                    spring.damper = 0f;
                    log($"vehicle: the {driverName}'s {joint.name} brake spring let go until it stands still");
                }
                worldJoints.Add(joint);
                bool atBody = (spring != null && slack.Contains(spring)) || joint.autoConfigureConnectedAnchor
                    || (joint.connectedAnchor - own).magnitude > FarWorldJoint;
                worldAt.Add(back * ((atBody ? own : joint.connectedAnchor) - from));
            }
            if (setDown) slackStillSince = -1f;
        }

        void PutWorldJoints(Vector3 position, Quaternion rotation)
        {
            for (int i = 0; i < worldJoints.Count; i++)
            {
                var joint = worldJoints[i];
                if (joint == null) continue;
                joint.autoConfigureConnectedAnchor = false;  // else Unity works it out again from where the body stands
                joint.connectedAnchor = position + rotation * worldAt[i];
            }
            worldJoints.Clear();
            worldAt.Clear();
        }

        // Every frame: the slack brake springs anchored where the vehicle has come to rest.
        void KeepBrakes()
        {
            if (slack.Count == 0) return;
            bool still = car != null && body != null && !body.isKinematic
                && body.velocity.magnitude < BrakeStillSpeed && body.angularVelocity.magnitude < BrakeStillSpeed;
            if (!still) { slackStillSince = -1f; if (car != null) return; }
            else if (slackStillSince < 0f) { slackStillSince = Time.time; return; }
            else if (Time.time - slackStillSince < BrakeStillFor) return;
            int n = 0;
            for (int i = 0; i < slack.Count; i++)
            {
                var spring = slack[i];
                if (spring == null) continue;  // the brake let off meanwhile (MSC destroys the springs)
                spring.connectedAnchor = spring.transform.TransformPoint(spring.anchor);
                spring.spring = slackForce[i].x;
                spring.damper = slackForce[i].y;
                n++;
            }
            slack.Clear();
            slackForce.Clear();
            slackStillSince = -1f;
            if (n > 0) log($"vehicle: the {driverName} stands still, its {n} brake springs hold it here");
        }

        void MoveTo(Vector3 position, Quaternion rotation, Vector3? velocity = null, Vector3? angular = null, bool setDown = false)
        {
            Moves++;
            TakeWorldJoints(body != null ? body.position : car.position, Quaternion.Inverse(body != null ? body.rotation : car.rotation), setDown);
            hung.Clear();
            hungAt.Clear();
            hungTurn.Clear();
            hungMass.Clear();
            if (body != null)
            {
                var from = body.position;
                var back = Quaternion.Inverse(body.rotation);
                foreach (var b in car.GetComponentsInChildren<Rigidbody>())
                {
                    if (b == body) continue;
                    var at = b.position;
                    var turn = b.rotation;
                    // One lying on the car without a joint (the battery in its tray after its Remove part) that has fallen
                    // off it, through the island while it was cleared: back onto the pivot it hangs below, not carried
                    // along metres under the car.
                    var pivot = b.transform.parent;
                    if (!b.isKinematic && b.GetComponent<Joint>() == null && b.CompareTag("PART") && pivot != null && pivot != car
                        && at.y < from.y - FarHung && !OnPlayer(b.transform))
                    {
                        log($"vehicle: {b.name} lay {(at - from).magnitude:0.0} m off the {driverName}, put back on its {pivot.name}");
                        at = pivot.position;
                        turn = pivot.rotation;
                    }
                    hung.Add(b);
                    hungAt.Add(back * (at - from));
                    hungTurn.Add(back * turn);
                    hungMass.Add(back * (at == b.position ? b.worldCenterOfMass - body.worldCenterOfMass : at - from));
                }
            }
            car.position = position;
            car.rotation = rotation;
            PutWorldJoints(position, rotation);
            if (body == null) return;
            body.position = position;
            body.rotation = rotation;
            var v = velocity ?? Vector3.zero;
            var w = angular ?? Vector3.zero;
            if (velocity.HasValue && !body.isKinematic)
            {
                body.velocity = v;
                body.angularVelocity = w;
            }
            for (int i = 0; i < hung.Count; i++)
            {
                var b = hung[i];
                var offset = rotation * hungAt[i];
                b.position = position + offset;
                b.rotation = rotation * hungTurn[i];
                if (!velocity.HasValue || b.isKinematic) continue;
                bool still = body.isKinematic;  // held: what hangs on it waits with it (Hold(false) lets them go together)
                b.velocity = still ? Vector3.zero : v + Vector3.Cross(w, rotation * hungMass[i]);  // about the centres of mass
                b.angularVelocity = still ? Vector3.zero : w;
            }
        }

        // Left in another worldspace or interior than the new anchor's: held far below the island,
        // out of the way, until the player is back in its space.
        void PutAway()
        {
            away = true;
            Hold(true);
            MoveTo(new Vector3(car.position.x, AwayHeight, car.position.z), car.rotation, Vector3.zero, Vector3.zero);
            heldVelocity = heldAngular = Vector3.zero;
            log($"vehicle: the {driverName} stays in worldspace {home.Worldspace:X8} cell {home.Cell:X8}, put away for gen {island.Generation}");
        }

        // On call and not called yet: held far below the island like PutAway, not sent to Skyrim.
        void Stash()
        {
            away = true;
            Hold(true);
            MoveTo(new Vector3(car.position.x, AwayHeight, car.position.z), car.rotation, Vector3.zero, Vector3.zero);
            heldVelocity = heldAngular = Vector3.zero;
            log($"vehicle: the {driverName} waits to be called, put away for gen {island.Generation}");
        }

        // The last Summon found no spot around the player clear of other vehicles and the island's statics.
        public bool NoRoom { get; private set; }

        // Called or not, whether Skyrim has it now (on the current island).
        public bool OnIsland => car != null && !away;
        // Held far below the island while the player is in another space than the one it was left in (PutAway).
        public bool PutAwayElsewhere => car != null && away && home != null;

        // Whether Skyrim has had it this session (a save's snapshot restored it, or it was placed, called or driven):
        // false only while it stands where MSC's own save left it.
        public bool HasHome => home != null;

        // The player calls the vehicle: it is parked in front of the player wherever it was (another
        // worldspace, put away, far behind). Not while the player sits in it. False, leaving it where it is,
        // when it isn't called (no car in MSC, no player, the player in it, NoRoom).
        public bool Summon(Transform player, Vector3 feet)
        {
            if (car == null || player == null) return false;
            if (Carries(player))
            {
                log($"vehicle: the player sits in the {driverName}, not calling it");
                return false;
            }
            NoRoom = false;
            calling = true;
            try
            {
                var yaw = Quaternion.Euler(0f, player.eulerAngles.y, 0f);
                bool noRoom;
                var ground = FlatSpot(feet, yaw, out noRoom);
                if (noRoom)
                {
                    // No spot is clear (or its ground is still loading): set down there anyway, it would be thrown.
                    NoRoom = true;
                    log($"vehicle: no room for the {driverName} around the player, not calling it");
                    return false;
                }
                Hold(false);
                away = false;
                Park(player, feet, ground);
            }
            finally { calling = false; }
            nextGroundCheck = 0f;  // let it go as soon as the ground under it is there
            log($"vehicle: called the {driverName}");
            return true;
        }

        // The Satsuma's call (SatsumaCall): set down on its wheels, facing the way the player does, at the first of
        // SatsumaCall.Spots around him with flat ground under its whole footprint (a grid of points, so the garage's pit or a
        // ramp's lip between its corners counts) and nothing in its way (the island's statics, another vehicle), its lowest
        // drawn point SatsumaCall.Drop above the ground: a half-built car's parts, held on by MSC's weak attach force, stay
        // on. Summon's own spots (ahead, then a little further) don't check for room. False, leaving it where it is, when no
        // spot will do.
        public bool SummonClear(Transform player, Vector3 feet)
        {
            if (car == null || player == null || Carries(player)) return false;
            var yaw = Quaternion.Euler(0f, player.eulerAngles.y, 0f);
            Vector3? found = null;
            float ground = 0f;
            Vec3 used = default(Vec3);
            int tried = 0;
            var skipped = new List<string>();  // why each spot before the one used would not do, for the log
            foreach (var o in SatsumaCall.Spots())
            {
                tried++;
                var center = feet + yaw * new Vector3(o.x, 0f, o.z);
                var spot = $"({o.x:0.#},{o.z:0.#})";
                float low, high;
                if (!FlatGrid(center, yaw, out low, out high))
                {
                    skipped.Add(low > high ? $"{spot} no ground" : $"{spot} step {high - low:0.00} m");
                    continue;
                }
                var placed = new Vector3(center.x, high + clearance, center.z);
                if (InIsland(placed, yaw)) { skipped.Add($"{spot} island"); continue; }
                var blocker = Blocked(new Vector3(center.x, high, center.z), yaw);
                if (blocker != null) { skipped.Add($"{spot} {blocker}"); continue; }
                found = placed;
                ground = high;
                used = o;
                break;
            }
            if (skipped.Count > 0)
                log($"vehicle: {driverName} call spots skipped: {string.Join("; ", skipped.ToArray())}");
            if (!found.HasValue)
            {
                log($"vehicle: no room for the {driverName} around the player ({tried} spots: none flat and clear), not calling it");
                return false;
            }
            Hold(false);
            away = false;
            Settle("called");
            MoveTo(found.Value, yaw, Vector3.zero, Vector3.zero, setDown: true);  // with the parts hung on it, so its drawn bottom can be measured
            float bottom;
            var at = found.Value;
            if (GarageMover.CarBottom(car, out bottom))
            {
                at.y += ground + SatsumaCall.Drop - bottom;
                MoveTo(at, yaw, Vector3.zero, Vector3.zero, setDown: true);
            }
            heldVelocity = heldAngular = Vector3.zero;
            nextGroundCheck = 0f;
            log($"vehicle: called the {driverName} to ({used.x:0.#},{used.z:0.#}) m from the player, its bottom {SatsumaCall.Drop:0.00} m over the ground at ({at.x:0.00},{at.y:0.00},{at.z:0.00})");
            return true;
        }

        // The Satsuma settling after its call (SummonClear) or after Hold let it go: SatsumaHold holds every joint MSC
        // can break that hangs a part on it (a part with every bolt out breaks at 0 and stays on only while the car
        // sleeps: the call's wake-up shook those off) until it has stood still for SettleStillFor; then the car and
        // what hangs on it are put to sleep and SatsumaHold puts MSC's values back, so such a part stays on until
        // something moves the car, as in MSC. Never at rest within SettleMax (rolling down a slope, a stand holding it):
        // let go anyway. Hold's own hold ends it at once (what hangs on the car is held still with it). Not while the
        // player sits in it, nor for the other vehicles (their parts aren't bolted on by MSC's BoltChecks).
        bool settling;
        float settleSince, settleStillSince = -1f;
        const float SettleMax = 10f, SettleStillFor = 1f, SettleStillSpeed = 0.05f;

        void Settle(string why)
        {
            if (car == null || body == null || car.name != SatsumaModel.ObjectName || lastDriven) return;
            int n = SatsumaHold.Settle(car);
            if (n == 0) return;
            settling = true;
            settleSince = Time.time;
            settleStillSince = -1f;
            log($"vehicle: {n} joints on the {driverName} held on while it settles ({why})");
        }

        // Every frame.
        void KeepSettling()
        {
            if (!settling) return;
            bool still = car != null && body != null && !body.isKinematic
                && body.velocity.magnitude < SettleStillSpeed && body.angularVelocity.magnitude < SettleStillSpeed;
            if (!still) settleStillSince = -1f;
            else if (settleStillSince < 0f) settleStillSince = Time.time;
            bool atRest = settleStillSince >= 0f && Time.time - settleStillSince >= SettleStillFor;
            if (atRest) Settled(true, "at rest, put to sleep");
            else if (car == null || Time.time - settleSince > SettleMax) Settled(false, "not at rest in time");
        }

        void Settled(bool sleep, string why)
        {
            if (!settling) return;
            settling = false;
            settleStillSince = -1f;
            if (sleep && car != null)
                foreach (var b in car.GetComponentsInChildren<Rigidbody>())
                    if (!b.isKinematic && !OnPlayer(b.transform)) b.Sleep();
            SatsumaHold.Settled();
            log($"vehicle: the {driverName} settled ({why}): its parts break as MSC has them again");
        }

        // Whether the ground is there and flat (ClearSpot.Flat) under the whole footprint at center: 3 points across by 5
        // along. low, high: the lowest and highest of them (low over high when a point has no ground).
        bool FlatGrid(Vector3 center, Quaternion yaw, out float low, out float high)
        {
            low = float.MaxValue;
            high = float.MinValue;
            for (int i = -1; i <= 1; i++)
                for (int j = -2; j <= 2; j++)
                {
                    var g = findGround(center + yaw * new Vector3(i * ParkHalfSize.x, 0f, j * ParkHalfSize.y / 2f));
                    if (!g.HasValue) { low = float.MaxValue; high = float.MinValue; return false; }
                    low = Mathf.Min(low, g.Value.y);
                    high = Mathf.Max(high, g.Value.y);
                }
            return ClearSpot.Flat(low, high);
        }

        // A body in the way of a car standing on ground (the highest ground point under it): spheres over its footprint (2
        // across, along it no more than a sphere apart, 0.85 m up, BlockRadius: from about 0.35 to 1.35 m over the ground;
        // MSC's Unity has no box overlap; three along left a wall across the 9 m Gifu unseen), any solid collider but the
        // car's own and the player's that is the island's statics or on a body of VehicleMass or more (another vehicle,
        // the engine hoist). Light loose things (a part, a bottle) are shoved aside.
        const float VehicleMass = 80f;
        const float BlockRadius = 0.5f;

        // The name of what's in the way, null when nothing is. sloped: each sphere stands over the ground under it, not
        // over ground's height (the highest under the footprint): down a 15 degree slope the Gifu's lower end is 1.2 m
        // lower, and spheres that high would miss a car there.
        string Blocked(Vector3 ground, Quaternion yaw, bool sloped = false)
        {
            var along = ParkSpot.Along(ParkHalfSize.y, BlockRadius);
            for (int i = -1; i <= 1; i += 2)
                foreach (var z in along)
                {
                    var at = ground + yaw * new Vector3(i * (ParkHalfSize.x - BlockRadius), 0f, z);
                    var under = sloped ? findGround(at) : null;
                    if (under.HasValue) at.y = under.Value.y;
                    foreach (var c in Physics.OverlapSphere(at + Vector3.up * 0.85f, BlockRadius))
                    {
                        if (c.isTrigger || c.transform.IsChildOf(car) || OnPlayer(c.transform)) continue;
                        if (c.transform.parent != null && c.transform.parent.name == IslandName) return c.name;
                        var b = c.attachedRigidbody;
                        if (b != null && b.mass >= VehicleMass) return b.name;
                    }
                }
            return null;
        }

        const float AwayHeight = -5000f;

        // Sets the vehicle down at rest exactly there (island space), wherever it was, and remembers it
        // as where it was left: the Satsuma over the bay's pit (GarageMover), which
        // the parking rules (ground under the wheels) would miss.
        public void SetDown(Vector3 position, Quaternion rotation)
        {
            if (car == null) return;
            away = false;
            Hold(false);
            MoveTo(position, rotation, Vector3.zero, Vector3.zero, setDown: true);
            heldVelocity = heldAngular = Vector3.zero;
            spotGeneration = 0;
            Remember();
        }

        // Tows the vehicle onto spot (Skyrim world space, on the ground) facing heading, wherever it
        // was: a dry tank called at a pump (FuelLink). Not while the player sits in it.
        public void TowTo(Transform player, Vec3 spot, float heading)
        {
            if (car == null || player == null || Carries(player)) return;
            away = false;
            spotGeneration = island.Generation;
            this.spot = spot;
            spotHeading = heading;
            Park(player, Vector3.zero);
            nextGroundCheck = 0f;
            log($"vehicle: towed the {driverName} to ({spot.x:0},{spot.y:0},{spot.z:0}) heading {heading:0.00}, parking brake {ParkingBrake()}");
        }

        // Pulls the parking brake the way its lever does (Dashboard/ParkingBrake :: Use, docs/FSM_MAP.md):
        // the van's knob all the way out (KnobPos 0.1, which its Brake FSM reads every frame), the Satsuma's lever all
        // the way up (its KnobPos, 0 to 20, as its INCREASE state leaves it; that its Brake FSM reads it is unverified), the
        // Kekmet's lever flipped by MSC's own Flip state when it is off. Says what it did, for the log.
        string ParkingBrake()
        {
            var lever = BrakeLever();
            PlayMakerFSM use = null;
            if (lever != null)
                foreach (var f in lever.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Use") use = f;
            if (use == null) return "missing";
            var knob = use.FsmVariables.FindFsmFloat("KnobPos");
            if (knob != null)
            {
                // The van's knob pulls out to 0.1; the Satsuma's lever goes up to 20 (its INCREASE state's FloatClamp).
                knob.Value = lever.name == SatsumaLever ? KnobMax(use, 20f) : 0.1f;
                return $"pulled ({knob.Value:0.##})";
            }
            var on = use.FsmVariables.FindFsmBool("Brake");
            if (on == null) return "unknown";
            if (on.Value) return "already on";
            var flip = use.Fsm.GetState("Flip");
            if (flip == null || SaveSync.SwitchState == null) return "no Flip state";
            SaveSync.SwitchState.Invoke(use.Fsm, new object[] { flip });
            return "flipped on";
        }

        const string SatsumaLever = "handbrake lever";

        // The parking brake's lever: the van's and the Kekmet's on their dashboard, the Satsuma's on its handbrake part
        // (MiscParts/HandBrake/handbrake(xxxxx)/handbrake lever), there once that is fitted.
        Transform BrakeLever()
        {
            if (car == null) return null;
            var lever = car.Find("LOD/Dashboard/ParkingBrake") ?? car.Find("Dashboard/ParkingBrake");
            if (lever == null)
                foreach (var t in car.GetComponentsInChildren<Transform>(false))
                    if (t.name == SatsumaLever) { lever = t; break; }
            return lever;
        }

        // The highest a lever's KnobPos goes (a FloatClamp on it), or fallback when none is readable.
        static float KnobMax(PlayMakerFSM use, float fallback)
        {
            float max = float.NaN;
            try
            {
                foreach (var state in use.FsmStates)
                    foreach (var action in state.Actions ?? new HutongGames.PlayMaker.FsmStateAction[0])
                    {
                        var clamp = action as HutongGames.PlayMaker.Actions.FloatClamp;
                        if (clamp == null || clamp.floatVariable == null || clamp.floatVariable.Name != "KnobPos" || clamp.maxValue == null) continue;
                        if (float.IsNaN(max) || clamp.maxValue.Value > max) max = clamp.maxValue.Value;
                    }
            }
            catch (Exception) { }  // actions not loaded
            return float.IsNaN(max) || max <= 0f ? fallback : max;
        }

        // Lets the parking brake off the way its lever does, for the test kit's driver (AutoDrive): the van's knob
        // pushed in (KnobPos 0; the Satsuma's handbrake lever too, below its handbrake part), a lever with a Brake bool (the
        // Kekmet's) flipped by MSC's own Flip state when it is on. Says what it did, for the log.
        public string ReleaseParkingBrake()
        {
            if (car == null) return "no vehicle";
            var lever = BrakeLever();
            PlayMakerFSM use = null;
            if (lever != null)
                foreach (var f in lever.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Use") use = f;
            if (use == null) return "no lever";
            var knob = use.FsmVariables.FindFsmFloat("KnobPos");
            if (knob != null)
            {
                knob.Value = 0f;
                return "knob pushed in";
            }
            var on = use.FsmVariables.FindFsmBool("Brake");
            if (on == null)
            {
                var vars = new System.Text.StringBuilder();
                foreach (var f in use.FsmVariables.FloatVariables) vars.Append($" {f.Name}={f.Value:0.##}");
                foreach (var b in use.FsmVariables.BoolVariables) vars.Append($" {b.Name}={b.Value}");
                return $"unknown lever ({use.ActiveStateName}:{vars})";
            }
            if (!on.Value) return "already off";
            var flip = use.Fsm.GetState("Flip");
            if (flip == null || SaveSync.SwitchState == null) return "no Flip state";
            SaveSync.SwitchState.Invoke(use.Fsm, new object[] { flip });
            return "flipped off";
        }

        // Where the vehicle is and how it moves, for a snapshot (SaveSync); null when not found.
        // Put away, it is where it was left.
        public Snapshot.Body Capture(Transform player)
        {
            if (car == null) return null;
            if (away && home == null) return null;  // on call and never called: nothing to keep
            if (away)
            {
                HutongGames.PlayMaker.FsmFloat tank, size;
                FuelTank(out tank, out size, null);
                return new Snapshot.Body
                {
                    Name = objectName, Position = home.Position, Rotation = home.Rotation, InSpace = true,
                    Worldspace = home.Worldspace, Cell = home.Cell, Fuel = tank != null ? tank.Value : float.NaN,
                };
            }
            var p = island.IslandToSkyrim(Vec3From(car.position));
            var r = car.rotation;
            var v = body != null ? (held ? heldVelocity : body.velocity) : Vector3.zero;
            var a = body != null ? (held ? heldAngular : body.angularVelocity) : Vector3.zero;
            HutongGames.PlayMaker.FsmFloat level, capacity;
            FuelTank(out level, out capacity, null);
            return new Snapshot.Body
            {
                Name = objectName,
                Position = p,
                Rotation = new Quat(r.x, r.y, r.z, r.w),
                Velocity = Vec3From(v),
                Angular = Vec3From(a),
                Fuel = level != null ? level.Value : float.NaN,
                Driven = player != null && Carries(player),
                InSpace = true,
                Worldspace = island.Worldspace,
                Cell = island.Cell,
                Engine = EngineNow(),
                Handbrake = ParkingBrakeNow(),
                Radio = RadioVolumeNow(),
                RadioTune = RadioTuneNow(),
            };
        }

        // ---- Radio ----
        // The van's, the Kekmet's and the Ferndale's radio: a volume knob (its Knob FSM's Volume, 0 the radio off) and a
        // tuner (Tune, 0.05 to 0.11; 0.091 is channel 1, 0.071 the folk radio). MSC saves the tuner itself; the volume
        // it doesn't, so a radio left on comes back off after MSC's own load.
        const string RadioVolumePath = "RadioPivot/Radio/ButtonsRadio/RadioVolume";
        const string RadioTunerPath = "RadioPivot/Radio/TunerPivot/RadioTuner";

        PlayMakerFSM RadioKnob(string path)
        {
            var t = car != null ? car.Find(path) : null;
            if (t == null) return null;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "Knob") return f;
            return null;
        }

        float RadioVolumeNow()
        {
            var knob = RadioKnob(RadioVolumePath);
            var volume = knob != null ? knob.FsmVariables.FindFsmFloat("Volume") : null;
            return volume != null ? Mathf.Max(0f, volume.Value) : -1f;
        }

        float RadioTuneNow()
        {
            var knob = RadioKnob(RadioTunerPath);
            var tune = knob != null ? knob.FsmVariables.FindFsmFloat("Tune") : null;
            return tune != null ? tune.Value : float.NaN;
        }

        // Turns its knobs the way the player's mouse wheel does: the tuner set and its "Wait1" (which clamps it, saves it
        // as MSC does and moves the needle), then the volume set and "Check tune" (which picks the channel and turns the
        // speaker), or, for a radio off at the save, "Decrease" from a notch up (MSC's own way to switch it off).
        void RestoreRadio(Snapshot.Body b, List<string> said)
        {
            if (b.Radio < 0f) return;
            var volumeKnob = RadioKnob(RadioVolumePath);
            var volume = volumeKnob != null ? volumeKnob.FsmVariables.FindFsmFloat("Volume") : null;
            if (volume == null) { said.Add("radio left as it is (no volume knob)"); return; }
            if (SaveSync.SwitchState == null) { said.Add("radio left as it is (no SwitchState)"); return; }
            var tunerKnob = RadioKnob(RadioTunerPath);
            var tune = tunerKnob != null ? tunerKnob.FsmVariables.FindFsmFloat("Tune") : null;
            bool retuned = false;
            if (tune != null && !float.IsNaN(b.RadioTune) && Mathf.Abs(tune.Value - b.RadioTune) > 0.0005f)
            {
                var wait1 = FindState(tunerKnob, "Wait1");
                if (wait1 != null)
                {
                    tune.Value = b.RadioTune;
                    SaveSync.SwitchState.Invoke(tunerKnob.Fsm, new object[] { wait1 });
                    retuned = true;
                }
            }
            bool wasOn = volume.Value > 0.001f, on = b.Radio > 0.001f;
            string turned = null;
            if (on && (Mathf.Abs(volume.Value - b.Radio) > 0.01f || retuned))
            {
                var check = FindState(volumeKnob, "Check tune");
                if (check == null) { said.Add("radio left as it is (no Check tune state)"); return; }
                var volumeTune = retuned ? volumeKnob.FsmVariables.FindFsmFloat("Tune") : null;
                if (tune != null && volumeTune != null) volumeTune.Value = tune.Value;
                volume.Value = b.Radio;
                SaveSync.SwitchState.Invoke(volumeKnob.Fsm, new object[] { check });
                turned = wasOn ? $"radio volume {b.Radio:0.0}" : $"radio on at {b.Radio:0.0}";
            }
            else if (!on && wasOn)
            {
                var decrease = FindState(volumeKnob, "Decrease");
                if (decrease == null) { said.Add("radio left on (no Decrease state)"); return; }
                volume.Value = 0.1f;
                SaveSync.SwitchState.Invoke(volumeKnob.Fsm, new object[] { decrease });
                turned = "radio off";
            }
            if (turned != null || retuned)
                said.Add((turned ?? "radio") + (retuned ? $", tuned to {b.RadioTune:0.000}" : "") + ", as at the save");
        }

        static Transform FindBelow(Transform t, string name)
        {
            foreach (Transform c in t)
            {
                if (c.name == name) return c;
                var below = FindBelow(c, name);
                if (below != null) return below;
            }
            return null;
        }

        static HutongGames.PlayMaker.FsmState FindState(PlayMakerFSM fsm, string name)
        {
            foreach (var st in fsm.FsmStates)
                if (st.Name == name) return st;
            return null;
        }

        // Its engine running (1) or off (0) for a snapshot, -1 without a drivetrain.
        int EngineNow()
        {
            if (drivetrain == null) return -1;
            return (EngineState.Flags(drivetrain.rpm, drivetrain.enabled, false) & Wire.VehicleEngine) != 0 ? 1 : 0;
        }

        // Its parking brake on (1) or off (0) as its lever has it, -1 without a lever (the Satsuma before its handbrake
        // part is fitted): the van's knob out past MSC's 0.01 (its Brake FSM's threshold), the Satsuma's lever up, the
        // Kekmet's Brake bool.
        int ParkingBrakeNow()
        {
            var use = BrakeUse();
            if (use == null) return -1;
            var knob = use.FsmVariables.FindFsmFloat("KnobPos");
            if (knob != null) return knob.Value > 0.01f ? 1 : 0;
            var on = use.FsmVariables.FindFsmBool("Brake");
            return on == null ? -1 : on.Value ? 1 : 0;
        }

        PlayMakerFSM BrakeUse()
        {
            var lever = BrakeLever();
            if (lever == null) return null;
            foreach (var f in lever.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "Use") return f;
            return null;
        }

        // Puts the engine, the parking brake and the radio back as a snapshot had them (old snapshots have none of them:
        // left as they are). An engine off at the save and running now is stalled the way a crash stalls it (its
        // Starter's OFF); one running at the save and off now is started (StartEngine) when the vehicle stands still.
        void RestoreEngine(Snapshot.Body b)
        {
            var said = new List<string>();
            var now = EngineNow();
            SetParkingBrake(b, said);  // as saved (on or off), before a start; StartEngine only starts it in neutral
            if (b.Engine == 0 && now == 1)
            {
                var starter = StarterFsm();
                if (starter != null)
                {
                    starter.SendEvent("OFF");
                    said.Add("engine stopped, as at the save");
                }
                else said.Add("engine runs, off at the save, but no Starter to stop it");
            }
            else if (b.Engine == 1 && now == 0) said.Add(StartEngine(b));
            RestoreRadio(b, said);
            if (said.Count > 0) log($"vehicle: the {driverName}: {string.Join(", ", said.ToArray())}");
        }

        void SetParkingBrake(Snapshot.Body b, List<string> said)
        {
            var brake = ParkingBrakeNow();
            if (b.Handbrake == 1 && brake == 0) said.Add($"parking brake {ParkingBrake()}, as at the save");
            else if (b.Handbrake == 0 && brake == 1) said.Add($"parking brake off ({ReleaseParkingBrake()}), as at the save");
        }

        // Whether it has a parking brake lever to read (the Satsuma's comes with its handbrake part).
        public bool HasParkingBrake => ParkingBrakeNow() >= 0;

        // The parking brake alone as a snapshot had it, later than the load (the Satsuma's, once its restore fitted the
        // lever): left as it is while the player sits in it or it moves, since he has had the car meanwhile.
        public void RestoreParkingBrake(Snapshot.Body b)
        {
            if (car == null || body == null) return;
            if (lastDriven || body.velocity.magnitude > 0.5f)
            {
                log($"vehicle: the {driverName}: parking brake left as it is (driven since the load)");
                return;
            }
            var said = new List<string>();
            SetParkingBrake(b, said);
            if (said.Count > 0) log($"vehicle: the {driverName}: {string.Join(", ", said.ToArray())}");
        }

        // Starts an engine that ran at the save, as turning the key does: the Starter, waiting for the key, is sent RUN
        // (its "Start engine" enables the drivetrain), then the key is left in at ACC as MSC's ignition leaves it (the
        // Starter's and the ignition's ACC, MotorOn, the dash on, the key shown and turned), so the key turned back
        // stops it as usual. Only for a vehicle standing still at the save (a moving one is left off: starting it in
        // gear could throw it) and in neutral now, with its key, its ignition and a Starter waiting for it. Returns
        // what it did, for the log.
        string StartEngine(Snapshot.Body b)
        {
            var speed = new Vector3(b.Velocity.x, b.Velocity.y, b.Velocity.z).magnitude;
            if (speed > 1f) return $"engine left off (it ran at the save, but moving at {speed:0.0} m/s)";
            // Nobody holds the clutch after a load: started in gear, it would lurch or stall.
            if (drivetrain != null && drivetrain.gear != drivetrain.neutral)
                return $"engine left off (it ran at the save, but it's in gear {drivetrain.gear})";
            if (keyVariable != null)
            {
                var key = HutongGames.PlayMaker.FsmVariables.GlobalVariables.FindFsmInt(keyVariable);
                if (key == null || key.Value < 1) return "engine left off (it ran at the save, no key)";
            }
            var starter = StarterFsm();
            if (starter == null) return "engine left off (it ran at the save, no Starter)";
            if (starter.ActiveStateName != "Wait for start")
                return $"engine left off (it ran at the save, the Starter is at {starter.ActiveStateName})";
            var ignitionAt = car.Find("LOD/Dashboard/Knobs/Ignition");
            PlayMakerFSM ignition = null;
            if (ignitionAt != null)
                foreach (var f in ignitionAt.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Use") ignition = f;
            if (ignition == null) return "engine left off (it ran at the save, no ignition)";
            starter.SendEvent("RUN");  // first, while its ACC is still off: its ACC test would leave it waiting
            var acc = starter.FsmVariables.FindFsmBool("ACC");
            if (acc != null) acc.Value = true;
            var shutOff = starter.FsmVariables.FindFsmBool("ShutOff");
            if (shutOff != null) shutOff.Value = false;
            var v = ignition.FsmVariables;
            if (v.FindFsmBool("ACC") != null) v.FindFsmBool("ACC").Value = true;
            if (v.FindFsmBool("MotorOn") != null) v.FindFsmBool("MotorOn").Value = true;
            if (v.FindFsmFloat("DashVolume") != null) v.FindFsmFloat("DashVolume").Value = 0.5f;
            var carKey = v.FindFsmGameObject("CarKey");
            if (carKey != null && carKey.Value != null) carKey.Value.SetActive(true);
            var keyhole = v.FindFsmGameObject("Keyhole");
            if (keyhole != null && keyhole.Value != null) keyhole.Value.transform.localRotation = Quaternion.Euler(0f, -30f, 0f);
            var dashboard = car.Find("LOD/Dashboard");
            var indicators = dashboard != null ? FindBelow(dashboard, "Indicators") : null;
            if (indicators != null) indicators.gameObject.SetActive(true);
            return $"engine started, as at the save (Starter {starter.ActiveStateName})";
        }

        PlayMakerFSM StarterFsm()
        {
            if (car == null) return null;
            foreach (var path in StarterPaths)
            {
                var t = car.Find(path);
                if (t == null) continue;
                foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                    if (fsm.FsmName == "Starter") return fsm;
            }
            return null;
        }

        // Puts the vehicle back where a snapshot had it (the player in it comes along), on the
        // current island. Without ground there yet it is held with that speed, as when it drives off
        // the streamed area.
        public void Restore(Snapshot.Body b)
        {
            if (car == null) return;
            if (b.InSpace && (b.Worldspace != island.Worldspace || b.Cell != island.Cell))
            {
                home = b;  // the save had it in another space; it waits there
                PutAway();
                return;
            }
            away = false;
            var at = island.SkyrimToIsland(b.Position);
            var position = new Vector3(at.x, at.y, at.z);
            var rotation = new Quaternion(b.Rotation.x, b.Rotation.y, b.Rotation.z, b.Rotation.w);
            var velocity = new Vector3(b.Velocity.x, b.Velocity.y, b.Velocity.z);
            var angular = new Vector3(b.Angular.x, b.Angular.y, b.Angular.z);
            MoveTo(position, rotation, velocity, angular);
            if (body != null && body.isKinematic)
            {
                heldVelocity = velocity;
                heldAngular = angular;
            }
            nextGroundCheck = 0f;
            restoring = true;
            HutongGames.PlayMaker.FsmFloat level, capacity;
            FuelTank(out level, out capacity, null);
            if (level != null && !float.IsNaN(b.Fuel)) SetLevel(level, b.Fuel);
            log($"vehicle: the {driverName} is back at ({b.Position.x:0},{b.Position.y:0},{b.Position.z:0}) at {velocity.magnitude * 3.6f:0} km/h" +
                (level != null && !float.IsNaN(b.Fuel) ? $", fuel {b.Fuel:0.#}" : ""));
            RestoreEngine(b);
        }

        // Its body held still by something other than this link (a stand, a build's hold): not this link's own hold.
        public bool HeldByOther => body != null && (HeldByBuild != null && HeldByBuild() || body.isKinematic && !held);

        // A scripted build holds the car (SatsumaParts.Holding): this link's own hold and its rescue of a sunk car stay out.
        public Func<bool> HeldByBuild;
        bool islandWants;  // the island hold's last say (IslandHold.Hold), for KeepHeld

        // The build takes the car: this link's own hold (the island not all there) let go of, what hangs on it by a joint
        // freed at rest (the build moves the car itself and puts parts on). What lies on it loose (the battery in its tray
        // without its joint, a part in the trunk) stays held still until the island is all there or the build lets go
        // (Hold, KeepHeld): freed with the island not all there it fell through the floor. True when it held the car.
        public bool YieldHold()
        {
            if (body == null || !held) return false;
            held = false;
            int freed = 0;
            heldHung.RemoveAll(b =>
            {
                if (b == null || !b.isKinematic || OnPlayer(b.transform)) return true;
                if (b.GetComponent<Joint>() == null) return false;  // loose: kept
                b.isKinematic = false;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
                freed++;
                return true;
            });
            heldVelocity = heldAngular = Vector3.zero;
            log($"vehicle: the {driverName} handed over to a build's hold{(freed > 0 || heldHung.Count > 0 ? $", {freed} bodies on joints freed, {heldHung.Count} lying loose on it held still" : "")}");
            return true;
        }

        // A body this link holds still taken by the build (it puts it on the car): out of the list, so nothing here frees
        // it later. True when it was held here.
        public bool Release(Rigidbody b)
        {
            if (b == null) return false;
            if (released.Count >= 64)  // bodies KeepLoose didn't meet again (destroyed, gone off the car)
                foreach (var old in new List<Rigidbody>(released.Keys))
                    if (old == null || Time.time - released[old] >= ReleasedSeconds) released.Remove(old);
            released[b] = Time.time;
            return heldHung.Remove(b);
        }

        // When each body was taken by the build (Release): KeepLoose leaves it half a second, as it goes into its place
        // (its joint still coming, or MSC's hand letting go of it). Held still then, it froze in mid-air off the car. By
        // time, not frames: KeepLoose looks only every GroundCheckEvery, so ten frames were often gone before it looked.
        readonly Dictionary<Rigidbody, float> released = new Dictionary<Rigidbody, float>();
        const float ReleasedSeconds = 0.5f;

        bool JustReleased(Rigidbody b)
        {
            float at;
            if (!released.TryGetValue(b, out at)) return false;
            if (Time.time - at < ReleasedSeconds) return true;
            released.Remove(b);
            return false;
        }

        // While a build holds the car (or its stand): what lies on it loose (no joint) held still too, unless the player
        // has it. Logged when it adds some.
        void KeepLoose(string why)
        {
            int added = 0;
            foreach (var b in car.GetComponentsInChildren<Rigidbody>())
            {
                if (b == body || b.isKinematic || b.GetComponent<Joint>() != null || OnPlayer(b.transform) || heldHung.Contains(b) || JustReleased(b)) continue;
                b.isKinematic = true;
                heldHung.Add(b);
                added++;
            }
            if (added > 0) log($"vehicle: {why ?? "no ground under the " + driverName}, the build holding it: {added} bodies lying loose on it held still");
        }

        // The loose bodies held still while a build held the car freed at rest (the island all there again, the build let go).
        void FreeLoose()
        {
            if (heldHung.Count == 0) return;
            int freed = 0;
            foreach (var b in heldHung)
            {
                if (b == null || !b.isKinematic || OnPlayer(b.transform)) continue;
                b.isKinematic = false;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
                freed++;
            }
            heldHung.Clear();
            if (freed > 0) log($"vehicle: ground under the {driverName}, {freed} bodies lying loose on it let go");
        }

        // The build lets go of the car: kept held (this link's own hold, at rest, what hangs on it held still too) when the
        // island still isn't all there under it, or it was put away far below the island meanwhile.
        public bool KeepHeld()
        {
            if (body == null) return false;
            if (!(islandWants || away)) { FreeLoose(); return false; }
            held = false;
            body.isKinematic = false;  // the build's hold had it: Hold takes over only a body nobody else holds
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            Hold(true, $"the {driverName} let go of by a build {(away ? "while put away" : "with the island not all there")}");
            return held;
        }

        // True when moving the vehicle also moves the player (sitting in it, parented to it).
        public bool Carries(Transform player) => car != null && PlayerDriving && player.IsChildOf(car);

        // Moves the vehicle (and whatever rides in it) by delta, keeping its speed.
        public void Shift(Vector3 delta)
        {
            if (car == null) return;
            MoveTo(car.position + delta, body != null ? body.rotation : car.rotation);
        }

        // Brings the vehicle the player sits in to a new anchor: across so the feet land over it, and
        // down onto its wheels at the ground there. Putting the seated feet on the ground sank the
        // vehicle into it, and the physics threw it, killing the player.
        public void CarryTo(Vector3 feet, Vector3 anchorGround)
        {
            if (car == null) return;
            var delta = anchorGround - feet;
            delta.y = anchorGround.y + clearance - car.position.y;
            Shift(delta);
        }

        // A vehicle this far (meters) below the island surface under it went through it (a hard
        // crash into a thin streamed collider). Left there it sank on, the player in it dragged
        // thousands of units under Skyrim's ground, and Skyrim took that for a teleport every frame.
        const float FellThroughDepth = 1.5f;
        // The ground where it last stood may be this far (meters) from the height it was at then.
        const float StoodDrift = 3f;

        // Remembers where the vehicle stands on its wheels: upright and about a ride height over ground.
        void RememberStood(Vector3 ground)
        {
            if (body == null || body.isKinematic || car.up.y < Upright.MaxTiltCos) return;
            float height = car.position.y - ground.y;
            if (height < clearance - 0.5f || height > clearance + 0.5f) return;
            stood = island.IslandToSkyrim(Vec3From(ground));
            haveStood = true;
        }

        // The vehicle sank into the island; nearest is the closest island surface, above it. Back where
        // it last stood when that is near, else onto the surface just above it, else left alone: that
        // surface could be a cliff, and the player in a vehicle put on top of one fell from it.
        void PutBackAfterSinking(Vector3 nearest)
        {
            Vector3? stoodGround = null;
            float distance = float.MaxValue;
            if (haveStood)
            {
                var at = island.SkyrimToIsland(stood);
                var p = new Vector3(at.x, at.y, at.z);
                var g = findGround(p);
                if (g.HasValue && Mathf.Abs(g.Value.y - p.y) <= StoodDrift)
                {
                    stoodGround = g;
                    distance = Vector3.Distance(car.position, p);
                }
            }
            var pick = FallRescue.Vehicle(stoodGround.HasValue, distance, car.position.y, nearest.y);
            if (pick == FallRescue.Pick.Stood)
            {
                SetUpright(stoodGround.Value);
                log($"vehicle: the {driverName} fell through the island, put back on its wheels where it last stood, {distance:0} m away");
            }
            else if (pick == FallRescue.Pick.Above)
            {
                SetUpright(nearest);
                log($"vehicle: the {driverName} fell through the island, put back on its wheels on top");
            }
            else if (Time.realtimeSinceStartup >= nextRescueLog)
            {
                nextRescueLog = Time.realtimeSinceStartup + 5f;
                log($"vehicle: the {driverName} is under the island, {nearest.y - car.position.y:0} m below the nearest surface and nowhere it stood within reach, left alone");
            }
        }

        // The island's statics (walls, rocks) a vehicle must not be set down in: spheres along the
        // body, above the wheels so the ground under it is not counted.
        const string IslandName = "PerkeleRim.Island";
        const float BodyRadius = 0.6f;
        static readonly Vector3[] BodySpheres = { new Vector3(0f, 1.1f, -1.7f), new Vector3(0f, 1.1f, 0f), new Vector3(0f, 1.1f, 1.7f) };

        bool InIsland(Vector3 position, Quaternion rotation)
        {
            foreach (var local in BodySpheres)
                foreach (var c in Physics.OverlapSphere(position + rotation * local, BodyRadius))
                    if (c.transform.parent != null && c.transform.parent.name == IslandName) return true;
            return false;
        }

        // A vehicle restored from a save inside a wall or rock (it came back lodged in Whiterun's gate
        // wall, on its side, and bounced) is stood upright on the nearest clear spot with flat ground
        // under it (ClearSpot, the ground rule of parking it next to the player), before it is let go.
        // True when it was moved.
        bool MoveToClearSpot()
        {
            if (!InIsland(car.position, car.rotation)) return false;
            var f = car.forward;
            var u = car.up;
            var yaw = Quaternion.Euler(0f, Upright.Heading(f.x, f.z, u.x, u.z), 0f);
            var from = car.position;
            var placed = from;
            var offset = ClearSpot.First(o =>
            {
                float high;
                var center = from + yaw * new Vector3(o.x, 0f, o.z);
                if (!FlatGround(center, yaw, out high)) return false;
                placed = new Vector3(center.x, high + clearance, center.z);
                return !InIsland(placed, yaw);
            });
            if (!offset.HasValue)
            {
                log($"vehicle: the {driverName} came back inside the island's statics and no clear spot is near, left as it is");
                return false;
            }
            MoveTo(placed, yaw, Vector3.zero, Vector3.zero, setDown: true);
            heldVelocity = heldAngular = Vector3.zero;
            log($"vehicle: the {driverName} came back inside the island's statics, stood upright {new Vector2(offset.Value.x, offset.Value.z).magnitude:0.0} m away on clear ground");
            return true;
        }

        // On its wheels at ground, facing the way it faced (its forward flattened).
        void SetUpright(Vector3 ground)
        {
            var f = car.forward;
            var u = car.up;
            MoveTo(new Vector3(ground.x, ground.y + clearance, ground.z), Quaternion.Euler(0f, Upright.Heading(f.x, f.z, u.x, u.z), 0f), Vector3.zero, Vector3.zero, setDown: true);
        }

        // MSC's push key next to the vehicle (the player on foot): a rolled vehicle that has come to
        // rest goes back on its wheels, lifted a little, facing the way it faced. MSC's own push only
        // moves one standing on its wheels.
        public bool RightIfRolled(Transform player)
        {
            if (car == null || body == null || held || away) return false;
            float distance = Vector3.Distance(player.position, car.position);
            if (!Upright.CanRight(car.up.y, body.velocity.magnitude, body.angularVelocity.magnitude, distance)) return false;
            var ground = findGround(car.position);
            if (!ground.HasValue) return false;
            SetUpright(ground.Value);
            log($"vehicle: put the {driverName} back on its wheels ({distance:0.0} m from the player)");
            reportUntil = Time.realtimeSinceStartup + 3f;
            nextReport = 0f;
            return true;
        }

        // Call every LateUpdate, after the player's pose was taken. playing: MSC owns the player and
        // it stands on the current island. view: MSC's first-person camera (its seat goes out while driven).
        public void Update(bool playing, Transform player, Vector3 playerFeet, Transform view)
        {
            var link = LinkHost.Current;
            // fuel NaN until a tank is read (PROTOCOL: NaN without one), as the state goes out away or not playing too.
            var state = new VehicleState { vehicle = wireId, generation = island.Generation, fuel = float.NaN };
            var partState = new VehicleParts { vehicle = wireId, generation = island.Generation };
            KeepSettling();
            KeepBrakes();
            // A new anchor has cleared the island under a vehicle it placed: held where it is until the player is put down
            // on the new island and it is placed for it (PutHome). Left free it fell for those frames, a second at times,
            // and the parts hung on it with it.
            if (car != null && !playing && !away && home != null && island.HasAnchor && placedGeneration != island.Generation
                && (player == null || !Carries(player)))
                Hold(true, $"the island rebuilt under the {driverName}");
            if (car == null || !playing)
            {
                if (car != null && tune != null) tune.Pause();
                if (link != null && wireId != 0)
                {
                    link.WriteVehicle(ref state);
                    link.WriteVehicleParts(ref partState);
                }
                return;
            }

            bool driven = Carries(player);
            if (driven != lastDriven)
            {
                lastDriven = driven;
                log(driven ? $"vehicle: player got in the {driverName}" : $"vehicle: player got out of the {driverName}");
            }

            if (placedGeneration != island.Generation)
            {
                placedGeneration = island.Generation;
                // A driven vehicle came along in PlayerLink.Settle already.
                if (driven) away = false;
                else if (spotGeneration == island.Generation) Park(player, playerFeet);
                else if (home == null && LeftAlone) away = true;
                else if (home == null && onCall) Stash();
                else if (home == null) Park(player, playerFeet);
                else if (InHomeSpace()) PutHome();
                else PutAway();
            }

            if (away)
            {
                // Left in another worldspace or interior: Skyrim hides it until the player is back there. A brace begun
                // as an island chunk was built still ends.
                if (tune != null) tune.KeepBrace();
                if (link != null && wireId != 0)
                {
                    link.WriteVehicle(ref state);
                    link.WriteVehicleParts(ref partState);
                }
                return;
            }
            Remember();
            if (tune != null)
            {
                tune.Resume();
                tune.Update(driven);
            }
            if (EndlessFuel && Time.realtimeSinceStartup >= nextTopUp)
            {
                nextTopUp = Time.realtimeSinceStartup + 1f;
                KeepFull();
            }

            if (Time.realtimeSinceStartup >= nextGroundCheck)
            {
                nextGroundCheck = Time.realtimeSinceStartup + GroundCheckEvery;
                var ground = findGround(car.position);
                if (ground.HasValue && restoring)
                {
                    restoring = false;
                    if (MoveToClearSpot()) ground = findGround(car.position);
                }
                // Held while the island isn't all there under it: no ground under its middle, or a chunk around it still
                // to come or dropped (IslandHold).
                bool hold = IslandHold.Hold(driven, ground.HasValue, ground.HasValue && ChunksAround());
                islandWants = hold;
                if (hold && ground.HasValue)
                {
                    if (held && !waitLogged) log($"vehicle: ground under the middle of the {driverName}, holding it until the island all around it has come");
                    waitLogged = true;
                }
                else waitLogged = false;
                Hold(hold, ground.HasValue ? $"the island not all there around the {driverName}" : null);
                if (ground.HasValue)
                {
                    // Never while something else holds it kinematic (a build's hold, the bay's stand): it can't sink then,
                    // and a Satsuma stood upright from its roof over the bay's pit was put back on top again and again
                    // against the build moving it, which broke its doors off.
                    if (ground.Value.y - car.position.y > FellThroughDepth) { if (!HeldByOther) PutBackAfterSinking(ground.Value); }
                    else RememberStood(ground.Value);
                }
            }

            Report(driven);
            state.flags = Wire.VehicleValid | (driven ? Wire.VehicleDriven : 0);
            Fill(ref state);
            if (driven && view != null) FillSeat(ref state, view);
            partState.frame = (uint)Time.frameCount;
            model.Fill(car, ref partState);
            if (link != null && wireId != 0)
            {
                link.WriteVehicle(ref state);
                link.WriteVehicleParts(ref partState);
            }
        }

        // Roughly where a vehicle's wheels touch, relative to its middle (meters).
        static readonly Vector3[] WheelCorners =
        {
            new Vector3(0.7f, 0f, 1.2f), new Vector3(-0.7f, 0f, 1.2f), new Vector3(0.7f, 0f, -1.2f), new Vector3(-0.7f, 0f, -1.2f),
        };

        // The highest ground under the wheels around spot: a vehicle parked over a gap (the garage's
        // pit) stands on its sides, not on whatever is under its middle. Null when none has arrived.
        Vector3? GroundUnderWheels(Vector3 spot, Quaternion yaw)
        {
            float? top = null;
            foreach (var corner in WheelCorners)
            {
                var g = findGround(spot + yaw * corner);
                if (g.HasValue && (!top.HasValue || g.Value.y > top.Value)) top = g.Value.y;
            }
            return top.HasValue ? new Vector3(spot.x, top.Value, spot.z) : (Vector3?)null;
        }

        // Checks the ground at its next Update, not up to GroundCheckEvery later: the island just dropped chunks. A car
        // standing across a dropped chunk's border is held before the next physics step instead of falling for a
        // quarter second (the Satsuma over its pit sank 0.2 m toward the pit that way).
        public void CheckGroundNow() => nextGroundCheck = 0f;

        // Whether the island has every chunk around it where it stands now (IslandHold.AllThere).
        bool ChunksAround()
        {
            var at = island.IslandToSkyrim(Vec3From(car.position));
            return IslandHold.AllThere(island.Cell, at.x, at.y, ParkHalfSize.x, ParkHalfSize.y, hasChunk);
        }

        // called: the ground Summon already found for it (FlatSpot), if any.
        void Park(Transform player, Vector3 feet, Vector3? called = null)
        {
            var below = ColliderBelow(car);
            if (below != null)
                log($"vehicle: {driverName} was standing on {below.name} (layer {below.gameObject.layer}, tag {below.tag}, material {(below.sharedMaterial != null ? below.sharedMaterial.name : "none")})");
            Quaternion yaw;
            Vector3 spot;
            Vector3? ground;
            if (!calling && spotGeneration == island.Generation)
            {
                var at = island.SkyrimToIsland(this.spot);
                spot = new Vector3(at.x, at.y, at.z);
                yaw = Quaternion.Euler(0f, Coords.SkyrimAngleToUnity(spotHeading), 0f);
                ground = GroundUnderWheels(spot, yaw) ?? findGround(spot);
            }
            else
            {
                yaw = Quaternion.Euler(0f, player.eulerAngles.y, 0f);
                spot = feet + yaw * Offset;
                bool noRoom;
                ground = called ?? FlatSpot(feet, yaw, out noRoom) ?? HighestGround(spot, yaw) ?? findGround(spot);
            }
            spot = (ground ?? spot) + Vector3.up * clearance;
            MoveTo(spot, yaw, Vector3.zero, Vector3.zero, setDown: true);  // with the parts hung on it (the Satsuma called mid-build)
            heldVelocity = heldAngular = Vector3.zero;
            log($"vehicle: parked the {driverName} for gen {island.Generation} at ({spot.x:0.00},{spot.y:0.00},{spot.z:0.00}){(ground.HasValue ? "" : ", no ground yet, holding it")}");
        }

        // A spot next to the player whose ground is flat under the whole vehicle: the usual one, then
        // further ahead, further back, further out, all on the vehicle's own side so the van and the
        // moped never pick the same one; a vehicle parked ahead (called) tries further ahead, then
        // ahead to either side, never behind; then rings further out (ParkSpot.Offsets). Parked over a
        // rock, the vehicle spawned inside it and was thrown, sometimes into the player. A spot with
        // another vehicle or an island static over it is skipped too (Blocked, InIsland). FlatSpot
        // returns the highest ground point there; with no flat spot clear, the first clear one's
        // (HighestGround); with none clear, null.
        Vector3 Offset => calling && callOffset.HasValue ? callOffset.Value : parkOffset;

        // Whether the ground is there and flat (ClearSpot.Flat) under the whole vehicle parked at
        // center: its middle, then its four corners. high: the highest ground point of those.
        bool FlatGround(Vector3 center, Quaternion yaw, out float high)
        {
            float low = float.MaxValue;
            high = float.MinValue;
            for (int i = 0; i < 5; i++)
            {
                var local = i == 0 ? Vector3.zero : new Vector3((i & 1) != 0 ? ParkHalfSize.x : -ParkHalfSize.x, 0f, (i & 2) != 0 ? ParkHalfSize.y : -ParkHalfSize.y);
                var g = findGround(center + yaw * local);
                if (!g.HasValue) return false;
                low = Mathf.Min(low, g.Value.y);
                high = Mathf.Max(high, g.Value.y);
            }
            return ClearSpot.Flat(low, high);
        }

        // noRoom: no spot was clear: each had something on it, was too uneven or had no ground yet (after a load or at the
        // island's edge). One without ground can't be checked for what's on it, so a call isn't set down there unchecked:
        // with the rest taken, the Gifu called in the garage just after a load would land in the van.
        Vector3? FlatSpot(Vector3 feet, Quaternion yaw, out bool noRoom)
        {
            noRoom = false;
            var parkOffset = Offset;
            var offsets = ParkSpot.Offsets(new Vec3(parkOffset.x, parkOffset.y, parkOffset.z), ParkHalfSize.x, ParkHalfSize.y);
            int blocked = 0, uneven = 0, missing = 0;
            Vector3? sloped = null;  // the first clear spot on a plain slope: where it goes when no flat one is clear
            Vector3 slopedOffset = Vector3.zero;
            foreach (var o in offsets)
            {
                var offset = new Vector3(o.x, o.y, o.z);
                var center = feet + yaw * offset;
                float high;
                bool flat = FlatGround(center, yaw, out high);
                if (!flat && sloped.HasValue) continue;
                Vector3? top;
                if (flat) top = new Vector3(center.x, high, center.z);
                else
                {
                    // Not over a step or a steep bank: set down over its top it rolls off (the Gifu by the garage's
                    // stone foundation came to rest on its side).
                    var grounds = Grounds(center, yaw);
                    if (grounds.Exists(g => !g.HasValue)) { missing++; continue; }
                    var why = ParkSpot.SettlesOn(grounds, ParkHalfSize.x, ParkHalfSize.y);
                    if (why != null)
                    {
                        if (uneven++ < 3) log($"vehicle: {why} where the {driverName} would park at offset {offset}, trying further");
                        continue;
                    }
                    top = HighestGround(center, grounds);
                }
                if (!top.HasValue) continue;
                var ground = top.Value;
                // Not on another vehicle nor into a wall: the Gifu called in the garage was set down
                // half inside the van, and both were thrown (findGround sees the island only).
                var blocker = InIsland(ground + Vector3.up * clearance, yaw) ? "a wall or rock" : Blocked(ground, yaw, !flat);
                if (blocker != null)
                {
                    if (blocked++ < 3) log($"vehicle: {blocker} in the way where the {driverName} would park at offset {offset}, trying further");
                    continue;
                }
                if (!flat)
                {
                    sloped = ground;
                    slopedOffset = offset;
                    continue;
                }
                if (offset != parkOffset) log($"vehicle: ground uneven or taken where the {driverName} parks, parking it at offset {offset}");
                return ground;
            }
            if (sloped.HasValue)
            {
                log($"vehicle: no flat, clear spot for the {driverName} around the player ({offsets.Count} tried, {blocked} in the way, {uneven} too uneven, {missing} without ground yet), setting it down over the highest ground under it at offset {slopedOffset}");
                return sloped;
            }
            noRoom = blocked + uneven + missing > 0;
            log($"vehicle: no clear spot for the {driverName} around the player ({offsets.Count} tried, {blocked} in the way, {uneven} too uneven, {missing} without ground yet){(calling ? "" : ", setting it down over the highest ground at its usual spot")}");
            return null;
        }

        // The highest ground under the footprint parked at center (3 points across by 5 along), so no
        // end of it starts inside a slope; null when none has arrived.
        Vector3? HighestGround(Vector3 center, Quaternion yaw) => HighestGround(center, Grounds(center, yaw));

        Vector3? HighestGround(Vector3 center, List<float?> grounds)
        {
            var top = ParkSpot.Highest(grounds);
            return top.HasValue ? new Vector3(center.x, top.Value, center.z) : (Vector3?)null;
        }

        // The ground's height under ParkSpot.Grid's points over the footprint, null where there is none.
        List<float?> Grounds(Vector3 center, Quaternion yaw)
        {
            var grounds = new List<float?>();
            foreach (var p in ParkSpot.Grid(ParkHalfSize.x, ParkHalfSize.y))
            {
                var g = findGround(center + yaw * new Vector3(p.Key, 0f, p.Value));
                grounds.Add(g.HasValue ? g.Value.y : (float?)null);
            }
            return grounds;
        }

        // Held kinematic (no ground under it, the island being rebuilt, put away), and every body hanging on it with it: a
        // part on a joint, and one MSC left lying on the car without its joint (the battery in its tray after its Remove
        // part), which held loose fell through the cleared island while the car waited, and was carried to the new spot
        // metres below the car. Not a car something else holds still (a build's hold): letting go of that one
        // dropped the car off the jack.
        readonly List<Rigidbody> heldHung = new List<Rigidbody>();

        // Below MSC's PLAYER: the player sat in the vehicle, and what is in his hand.
        static bool OnPlayer(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name == "PLAYER") return true;
            return false;
        }

        void Hold(bool hold, string why = null)
        {
            if (body == null) return;
            if (HeldByBuild != null && HeldByBuild())
            {
                // The build's hold (or its stand) has the car (YieldHold, KeepHeld): only what lies on it loose is this
                // link's, held still while the island isn't all there or it is put away (PutAway, Stash).
                if (hold) KeepLoose(why);
                else if (!away) FreeLoose();
                return;
            }
            if (hold == held) return;
            if (hold && body.isKinematic) return;  // someone else's hold; theirs to let go
            held = hold;
            Moves++;
            if (hold)
            {
                heldVelocity = body.velocity;
                heldAngular = body.angularVelocity;
                body.isKinematic = true;
                // Added to what is held still already (the loose bodies kept while a build held the car, KeepLoose).
                heldHung.RemoveAll(b => b == null || !b.isKinematic);
                foreach (var b in car.GetComponentsInChildren<Rigidbody>())
                {
                    if (b == body || b.isKinematic || OnPlayer(b.transform)) continue;  // not the player sat in it, nor what he holds
                    b.isKinematic = true;
                    heldHung.Add(b);
                }
                Settled(false, "held still");  // held still with it: nothing hangs on its joints until it is let go
                log($"vehicle: {why ?? "no ground under the " + driverName}, holding it{(heldHung.Count > 0 ? $" and {heldHung.Count} bodies on it" : "")}");
            }
            else
            {
                Settle("let go");
                body.isKinematic = false;
                body.velocity = heldVelocity;
                body.angularVelocity = heldAngular;
                // What hangs on it (the Satsuma's parts on joints) goes at the car's speed, not from rest: a car let go
                // moving would jolt its joints.
                foreach (var b in heldHung)
                {
                    if (b == null || !b.isKinematic || OnPlayer(b.transform)) continue;  // let go of since, or in MSC's hand now
                    b.isKinematic = false;
                    if (!b.transform.IsChildOf(car)) continue;  // taken off the car meanwhile: free, at rest
                    b.velocity = heldVelocity + Vector3.Cross(heldAngular, b.worldCenterOfMass - body.worldCenterOfMass);
                    b.angularVelocity = heldAngular;
                }
                heldHung.Clear();
                log($"vehicle: ground under the {driverName}, letting it go");
            }
        }

        void Fill(ref VehicleState s)
        {
            var pos = island.IslandToSkyrim(new Vec3(car.position.x, car.position.y, car.position.z));
            s.position[0] = pos.x;
            s.position[1] = pos.y;
            s.position[2] = pos.z;
            var r = car.rotation;
            var q = Coords.UnityToSkyrim(new Quat(r.x, r.y, r.z, r.w));
            s.rotation[0] = q.x;
            s.rotation[1] = q.y;
            s.rotation[2] = q.z;
            s.rotation[3] = q.w;
            var v = body != null ? (held ? heldVelocity : body.velocity) : Vector3.zero;
            var sv = Coords.UnityToSkyrim(new Vec3(v.x, v.y, v.z));
            s.velocity[0] = sv.x;
            s.velocity[1] = sv.y;
            s.velocity[2] = sv.z;
            FillWheels(ref s);
            if (drivetrain != null) s.flags |= EngineState.Flags(drivetrain.rpm, drivetrain.enabled, Starting());
            if (ElectricsOk()) s.flags |= Wire.VehicleElectrics;
            if (StarterWired()) s.flags |= Wire.VehicleStarterWired;
            s.fuel = FuelLevel();
        }

        // The Starter FSM's Starting bool (the key held in its start position), looked up once a second until found:
        // the moped's and the van's Starter on the root, the Kekmet's and the Gifu's under Simulation, the Satsuma's
        // under CarSimulation/Car.
        static readonly string[] StarterPaths = { "Starter", "Simulation/Starter", "CarSimulation/Car/Starter" };
        HutongGames.PlayMaker.FsmBool starting;
        float nextStarterFind;
        bool Starting()
        {
            if (starting == null && car != null && Time.realtimeSinceStartup >= nextStarterFind)
            {
                nextStarterFind = Time.realtimeSinceStartup + 1f;
                foreach (var path in StarterPaths)
                {
                    var t = car.Find(path);
                    if (t == null) continue;
                    foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                        if (fsm.FsmName == "Starter") starting = starting ?? fsm.FsmVariables.FindFsmBool("Starting");
                    if (starting != null) break;
                }
            }
            return starting != null && starting.Value;
        }

        // MSC's electrics on (the Satsuma's Electrics FSM, SatsumaFluids.ElectricsPath, active and its ElectricsOK
        // true): its ignition switches that object on with the key and off with it. The FSM is looked up once a second
        // until found and its bool read fresh each time (the FSM sets its variables up only once first active).
        PlayMakerFSM electrics;
        float nextElectricsFind;
        bool ElectricsOk()
        {
            if (electrics == null && car != null && Time.realtimeSinceStartup >= nextElectricsFind)
            {
                nextElectricsFind = Time.realtimeSinceStartup + 1f;
                var t = car.Find(SatsumaFluids.ElectricsPath);
                if (t != null)
                    foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                        if (fsm.FsmName == "Electrics") electrics = fsm;
            }
            if (electrics == null || !electrics.gameObject.activeInHierarchy) return false;
            var ok = electrics.FsmVariables.FindFsmBool("ElectricsOK");
            return ok != null && ok.Value;
        }

        // Everything MSC's Starter checks before it cranks (SatsumaFluids.StarterChecks) met, read once a second;
        // false for a vehicle without that Starter (all but the Satsuma).
        bool starterWired;
        float nextStarterWiredRead;
        bool StarterWired()
        {
            if (car != null && Time.realtimeSinceStartup >= nextStarterWiredRead)
            {
                nextStarterWiredRead = Time.realtimeSinceStartup + 1f;
                var values = SatsumaReady.Read(car, SatsumaFluids.StarterPath, "Starter", SatsumaFluids.StarterChecks);
                starterWired = values != null && SatsumaFluids.StarterMissing(values).Length == 0;
            }
            return starterWired;
        }

        // The tank's level for VehicleState, its FSM float looked up once a second until found.
        HutongGames.PlayMaker.FsmFloat levelSent;
        float nextLevelFind;
        float FuelLevel()
        {
            if (levelSent == null && Time.realtimeSinceStartup >= nextLevelFind)
            {
                nextLevelFind = Time.realtimeSinceStartup + 1f;
                HutongGames.PlayMaker.FsmFloat capacity;
                FuelTank(out levelSent, out capacity, null);
            }
            return levelSent != null ? levelSent.Value : float.NaN;
        }

        // How it rides (every 2 s while driven, every half second for a while after righting it):
        // speed, tilt, MSC's center of mass and the frame time, to tell a tip-over or a stall apart.
        void Report(bool driven)
        {
            float now = Time.realtimeSinceStartup;
            bool righted = now < reportUntil;
            if ((!driven && !righted) || now < nextReport || body == null) return;
            nextReport = now + (righted ? 0.5f : 2f);
            var e = car.eulerAngles;
            float roll = e.z > 180f ? e.z - 360f : e.z;
            float pitch = e.x > 180f ? e.x - 360f : e.x;
            var speed = held ? heldVelocity : body.velocity;
            log($"vehicle: {driverName} {(driven ? "ridden" : "righted")} {speed.magnitude * 3.6f:0} km/h, roll {roll:0}, pitch {pitch:0}, " +
                $"center of mass {body.centerOfMass}, {(body.isKinematic ? "kinematic, " : "")}frame {Time.deltaTime * 1000f:0} ms, {body.mass:0} kg");
        }

        // Where MSC's camera is in the vehicle right now (Skyrim axes and units in the vehicle's frame):
        // Skyrim hangs the driven vehicle around its own camera by this. A seat Skyrim learned while
        // stopped went stale whenever the camera moved in the vehicle (leaning, the moped's head
        // joint, its kickstand tilt), and the controls were drawn off from where MSC picks them.
        void FillSeat(ref VehicleState s, Transform view)
        {
            var local = Quaternion.Inverse(car.rotation) * (view.position - car.position);
            var seat = Coords.UnityToSkyrim(Vec3From(local));
            s.seat[0] = seat.x;
            s.seat[1] = seat.y;
            s.seat[2] = seat.z;
            s.flags |= Wire.VehicleSeat;
        }

        // Steer and spin from where MSC turned the wheel models, relative to the car (their rest pose
        // is unrotated). Unity: +X right, +Y up, +Z forward, left-handed.
        void FillWheels(ref VehicleState s)
        {
            var toCar = Quaternion.Inverse(car.rotation);
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                var q = toCar * wheels[i].rotation;
                // Spinning keeps the axle; steering (about up) turns it: axle = (cos a, 0, -sin a).
                var axle = q * Vector3.right;
                float steer = Mathf.Atan2(-axle.z, axle.x);
                if (i < 2) s.steer = steer;  // front wheels; the protocol carries one angle
                // Undo the steer; what is left turns about the axle. Rolling forward tips up toward +Z.
                var up = Quaternion.AngleAxis(-steer * Mathf.Rad2Deg, Vector3.up) * q * Vector3.up;
                s.wheelSpin[i] = Mathf.Atan2(up.z, up.y);
            }
        }

        static Vec3 Vec3From(Vector3 v) => new Vec3(v.x, v.y, v.z);

        // The first collider straight below t that isn't part of t itself.
        static Collider ColliderBelow(Transform t)
        {
            float height;
            return ColliderBelow(t, out height);
        }

        // Also how high t's origin is above it (meters).
        static Collider ColliderBelow(Transform t, out float height)
        {
            float best = float.MaxValue;
            Collider ground = null;
            foreach (var hit in Physics.RaycastAll(t.position + Vector3.up, Vector3.down, 10f))
            {
                if (hit.collider.transform.IsChildOf(t) || hit.distance >= best) continue;
                best = hit.distance;
                ground = hit.collider;
            }
            height = ground != null ? best - 1f : 0f;
            return ground;
        }
    }
}
