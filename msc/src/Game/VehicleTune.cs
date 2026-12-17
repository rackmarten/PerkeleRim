using System;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Makes an MSC vehicle hold Skyrim's roads (MSC's cars are UnityCar: CarDynamics on the root,
    // Axles copied onto raycast Wheels): heavier, a lower center of mass, a softer and longer
    // suspension. None of this is in MSC's save, so nothing is put back. The center of mass goes
    // down from wherever MSC puts it: MSC moves some on purpose (the moped's FSMs balance it that
    // way), and a fixed center put back over theirs left the ridden moped top-heavy.
    public class VehicleTune
    {
        public struct Settings
        {
            public float Mass;        // times MSC's mass
            public float CenterDrop;  // meters the center of mass goes down
            public float Spring;      // spring rate times this (and times Mass, so it sags as before)
            public float Travel;      // suspension travel times this
            public float BottomLift;  // meters the body collider's bottom goes up
            public float Power;       // engine torque times this (Drivetrain.powerMultiplier), 0 = as MSC has it
            public float Grip;        // tire forward grip times this, 0 = as MSC has it
            public float SideGrip;    // tire sideways grip times this, 0 = as MSC has it
            public float RearBrake;   // rear axle brake torque times this, 0 = as MSC has it
            public float Bump;        // compression damping times this on top, 0 = 1
            public float Rebound;     // rebound damping times this on top, 0 = 1
            public float FastBump;    // compression damping's slope over UnityCar's transitionDamperVelo (fastBumpFactor) times this, 0 = 1
            public float FastRebound; // rebound damping's slope over it (fastReboundFactor) times this, 0 = 1
            public float FrontSpring; // front axle spring rate times this on top (its damping by the root), 0 = 1
            public float CushionFrom; // share of a wheel's travel from which it pushes back progressively (Springs), 0 = 0.6
            public float Cushion;     // that push at full travel in vehicle weights per wheel, 0 = none
            public bool Air;          // lands its jumps while ridden (AirAssist)
            public bool SoftBumps;    // small bumps make no crash sound and never stall the engine (Bumps)
            public float LeaveTipUpY; // the rider may get off while its up axis y is under this, or at a walking pace (Leaving), 0 = MSC's rule
            public bool WhilePlaying; // its collider bottom, depenetration, suspension and grip go back to MSC's while Skyrim has the player (Pause)
            public bool ClearParts;   // its solid colliders whose bottom is under the lifted body collider's pass through the island (ClearLowParts)
            public bool OnRims;       // a WhilePlaying one is tuned only while every wheel has a rim on (OnItsRims): a shell being built keeps MSC's
        }

        // A vehicle sunk into the island is pushed out by the physics at whatever speed it takes: the
        // van's nose dug into a downhill at 50 km/h and left it at 3000 km/h. The body may leave what
        // it overlaps at this speed (m/s) at most.
        const float MaxDepenetration = 4f;
        // After a WhilePlaying vehicle's hand-back its low colliders and full body collider meet the ground again in one
        // frame: one stopped on a hump, its floor pan in the ground, would be pushed out at MSC's own depenetration speed.
        // The cap stays this long (s) before MSC's comes back.
        const float DepenetrationHold = 2f;
        const float DepenetrationWatch = 1f;  // seconds the body's speed is watched once MSC's is back (the log line)

        // The van's wheels sit far behind its bumpers, so the body's overhang reached a lip or a ramp
        // before the wheels and stopped the van dead. With its bottom lifted the overhang clips into
        // the ground instead and the wheels climb. On Skyrim's steep roads the rear wheels spun uphill
        // and locked braking downhill, so the back slid out: more grip both ways, a weaker rear brake.
        // Steep hills west of Whiterun still spun the rear wheels at 1.3x: 1.8x forward grip now, the
        // sideways grip stays so it is no twitchier on roads. The body's overhang and the thin
        // TrafficTrigger collider at its nose both reached the ground before the wheels did, so both
        // have their bottom lifted.
        public static readonly Settings Van = new Settings { Mass = 1.2f, CenterDrop = 0.2f, Spring = 0.85f, Travel = 1.2f, BottomLift = 0.25f, Grip = 1.8f, SideGrip = 1.3f, RearBrake = 0.75f, Cushion = 0.5f, LeaveTipUpY = Upright.MaxTiltCos };
        // The moped keeps MSC's mass and follows MSC's center of mass moves: MSC balances it by moving the center (-0.1 m while
        // ridden, 0.4 m at speed, 0.2 m tipped over or left alone, a bit to the side on its
        // kickstand), and the extra mass stalled its little engine pulling away. Its 8 cm of travel
        // bottomed out in Skyrim's road holes and UnityCar's bump stop threw it up and onto its side,
        // and the fork sprang back from a bump and threw the rider over the handlebar: softer and
        // longer, giving way to a bump and slow to spring back. Twice the travel was too much, so
        // 1.6 times; the fork is softer still than the rear. Its center of mass still goes 15 cm
        // below wherever MSC puts it (FollowCenter), or every bump pitched it over the front wheel.
        public static readonly Settings Moped = new Settings { Mass = 1f, CenterDrop = 0.15f, Spring = 0.6f, Travel = 2f, Bump = 0.8f, Rebound = 1.5f, FrontSpring = 0.75f, Grip = 1.2f, SideGrip = 1.3f, CushionFrom = Springs.MopedFrom, Cushion = 1.5f, Air = true, SoftBumps = true, LeaveTipUpY = Leaving.TippedUpY };
        // Skyrim is all hills: the tractor gets twice the engine torque (it barely got rolling uphill
        // even in low first) and more grip to put it down. MSC's tractor has 5 cm of travel and a
        // 75000 N/m spring, and each rear wheel carries about 9 kN: it sat 12 cm deep, on its bump
        // stop, so it hopped on the road like a solid block (the van's 1.2x travel changed nothing).
        // Now 30 cm of travel and a spring 0.96x MSC's (72000 N/m, a ride of about 1.5 Hz, sagging
        // about half the travel) with the damping to match: the bump stop's 1000 Ns/m was a
        // twentieth of what such a spring needs. Too much rebound damping (6.5) made it slow to
        // settle after a turn, now 4.5. Past half its travel the progressive springs take over.
        public static readonly Settings Kekmet = new Settings { Mass = 1.2f, CenterDrop = 0.1f, Spring = 0.8f, Travel = 6f, Bump = 3.5f, Rebound = 4.5f, CushionFrom = 0.5f, Cushion = 0.7f, Power = 2f, Grip = 1.3f, LeaveTipUpY = Upright.MaxTiltCos };
        // The Gifu as MSC has it at first, with more forward grip for Skyrim's hills like the others
        // and its center of mass a bit lower (a tall cab-over with its tank up high); it gets off at
        // the van's tilt. Its engine stalled on nearly every landing (a 3700 kg truck's wheels
        // stopped by the ground), so it has the moped's soft bumps: a landing doesn't stall it, a
        // crash still does.
        public static readonly Settings Gifu = new Settings { Mass = 1f, CenterDrop = 0.2f, Spring = 1f, Travel = 1f, Grip = 1.3f, SoftBumps = true, LeaveTipUpY = Upright.MaxTiltCos };
        // The Satsuma, built, is MSC's rally car, but on the way to Riverwood it kept stopping on humps and ruts: its
        // hubcaps, sub frame and mudflaps (MSC's part colliders) reached the ground before the wheels did, and lifting
        // only its body collider changed nothing for them; with them solid a stiffer, longer suspension even stuck on a
        // hump north of Whiterun's signpost. Now they pass through the island (ClearParts) and it gets the van's kind of
        // tune: its body collider's bottom up 20 cm, a stiffer and longer suspension (MSC's 14 cm of travel and 21200 N/m),
        // cushioned, and the van's forward grip for the hills. MSC's own Suspension FSM writes its wheels' springs and
        // dampers itself every second, so until the wheels kept the tune (KeepWheels) only the cushion and grip reached
        // them: MSC's dampers (1000, a third of critical) under a cushion it sat in at rest, and the car hopped parked
        // and bounced on bumps. Now its dampers are 1.5x (bump) and 2.5x (rebound) on top, and a kick or a stop settles
        // in about a third of a second without an overshoot (the settle probe). Only while
        // handed over: Pause puts MSC's back. And only on its wheels: a bare shell being built in the garage, tuned, sank its
        // lifted bottom 20 cm into the garage floor (its floor colliders passed through it), and a bolt was then aimed at so
        // steeply that the part's own collider took the click.
        public static readonly Settings Satsuma = new Settings { Mass = 1f, Spring = 1.15f, Travel = 1.3f, Bump = 1.5f, Rebound = 2.5f, BottomLift = 0.2f, Grip = 1.8f, SideGrip = 1.2f, Cushion = 0.5f, WhilePlaying = true, ClearParts = true, OnRims = true };
        static readonly string[] BodyColliders = { "CarCollider", "TrafficTrigger" };

        // MSC sets things up in its own Start; tune after it.
        const float TuneDelay = 1f;
        const float WatchEvery = 1f;
        Settings settings;  // the spike's "tune" may change them (Command)
        readonly string name;
        readonly Action<string> log;
        Transform car;
        Rigidbody body;
        ContactProbe probe;
        AirAssist air;
        ProgressiveSprings springs;
        readonly StallGuard stallGuard = new StallGuard();
        HutongGames.PlayMaker.FsmFloat[] stallLimits;  // the Starter FSM's RPM limits, 50
        float[] stallLimitValues;
        bool guarding;
        int guardLogs;
        PlayMakerFSM starter, driveTrigger;
        float tuneAt, nextWatch;
        float nextRims;  // OnRims: when the rims are looked at again
        bool onRims;
        float depenetration0;  // the body's maxDepenetrationVelocity as MSC had it
        // Pause's hold on the cap: when MSC's comes back, when the watch after it ends, the fastest the body went in each.
        float depenetrationBackAt = float.NaN, watchedUntil = float.NaN, heldPeak, afterPeak;
        // Each lifted collider as MSC had it, for Pause: a box's center and size, a mesh collider's own mesh.
        sealed class Lifted
        {
            public Collider Collider;
            public Vector3 Center, Size;
            public Mesh Mesh, Made;  // MSC's mesh, and the lifted copy (freed by Pause)
        }
        readonly System.Collections.Generic.List<Lifted> lifted = new System.Collections.Generic.List<Lifted>();
        float liftedFloor = float.NaN;  // the lifted body collider's bottom, meters up the car's y, NaN = none lifted
        // Each axle as MSC had it and as tuned, for Pause: a value still as tuned goes back to MSC's.
        sealed class AxleWas
        {
            public Axle Axle;
            public float[] Was, Tuned;
        }
        readonly System.Collections.Generic.List<AxleWas> axlesWere = new System.Collections.Generic.List<AxleWas>();
        // A WhilePlaying one's wheels: MSC's own suspension FSM (the Satsuma's Suspension) writes each wheel's travel,
        // spring and dampers itself about once a second, over what SetWheelsParams copied from the axles. So the
        // tune is kept on the wheels (KeepWheels): MSC's latest values (Msc) times the axle's tune (Times), and Pause
        // writes MSC's latest back.
        sealed class WheelWas
        {
            public Wheel Wheel;
            public float[] Msc, Times, Set;
        }
        readonly System.Collections.Generic.List<WheelWas> wheelsWere = new System.Collections.Generic.List<WheelWas>();
        int wheelWrites;
        // ClearParts: the car's colliders under the lifted bottom, and the island chunks they pass through.
        readonly System.Collections.Generic.List<Collider> low = new System.Collections.Generic.List<Collider>();
        readonly System.Collections.Generic.List<Collider> islandChunks = new System.Collections.Generic.List<Collider>();
        bool chunkHooked;
        // Its joints held unbreakable around each of those Physics.IgnoreCollision batches (Brace).
        readonly JointBrace<Joint> brace = new JointBrace<Joint>();
        readonly System.Collections.Generic.List<Joint> braceKeep = new System.Collections.Generic.List<Joint>();
        int braceLogs;
        int fitBraceLogs;
        // The brace now running was logged as it started: its end is logged too (a fit's brace past BraceFor's 5 isn't).
        bool braceLogged;
        int touchLogs;
        float nextTouchLog;
        TouchProbe touches;
        // The touch log (TouchProbe allocates each physics step on Unity 5): only with the spike's "tune touches on", only
        // on a ClearParts vehicle while it is tuned and ridden.
        public static bool TouchLog;
        static readonly System.Collections.Generic.List<VehicleTune> all = new System.Collections.Generic.List<VehicleTune>();
        bool tuned;
        float mass0, tunedMass;
        float power0, tunedPower;  // Drivetrain.powerMultiplier as MSC had it and as tuned, 0 = not tuned
        Vector3 tunedCenter;
        int resets, moves;

        public VehicleTune(Settings settings, string name, Action<string> log)
        {
            this.settings = settings;
            this.name = name;
            this.log = log;
            // The spike's "tune" finds a vehicle here by name: one made again (a new PlayerLink) replaces the old.
            for (int i = all.Count - 1; i >= 0; i--)
                if (string.Equals(all[i].name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (all[i].chunkHooked) { PlayerLink.ChunkBuilt -= all[i].OnChunk; all[i].chunkHooked = false; }
                    if (all[i].touches != null) { UnityEngine.Object.Destroy(all[i].touches); all[i].touches = null; }
                    all.RemoveAt(i);
                }
            all.Add(this);
        }

        public void Attach(Transform car, Rigidbody body)
        {
            // A body still capped by Pause's hold gets MSC's own depenetration back before it is read again.
            if (this.body != null && !float.IsNaN(depenetrationBackAt)) this.body.maxDepenetrationVelocity = depenetration0;
            depenetrationBackAt = watchedUntil = float.NaN;
            touches = null;  // on the car before (a component of a destroyed car)
            this.car = car;
            this.body = body;
            tuned = false;
            if (body != null)
            {
                depenetration0 = body.maxDepenetrationVelocity;
                if (!settings.WhilePlaying) body.maxDepenetrationVelocity = MaxDepenetration;  // a WhilePlaying one's in Tune
            }
            lifted.Clear();
            probe = car.GetComponent<ContactProbe>();
            if (probe == null) probe = car.gameObject.AddComponent<ContactProbe>();
            if (chunkHooked) { PlayerLink.ChunkBuilt -= OnChunk; chunkHooked = false; }  // a car found again
            axlesWere.Clear();
            wheelsWere.Clear();
            low.Clear();
            islandChunks.Clear();
            liftedFloor = float.NaN;
            onRims = false;
            nextRims = 0f;
            springs = car.GetComponent<ProgressiveSprings>();
            if (springs == null) springs = car.gameObject.AddComponent<ProgressiveSprings>();
            springs.From = settings.CushionFrom > 0f ? settings.CushionFrom : 0.6f;
            springs.Strength = settings.Cushion;
            springs.Log = log;
            air = null;
            if (settings.Air)
            {
                air = car.GetComponent<AirAssist>();
                if (air == null) air = car.gameObject.AddComponent<AirAssist>();
                air.Log = log;
            }
            tuneAt = Time.realtimeSinceStartup + TuneDelay;
        }

        // What the vehicle last touched, if within the last seconds (for the crash log), else null.
        public string Contact(float within) => probe != null ? probe.Recent(within) : null;

        // Every frame the vehicle is on the island; riding: the player sits in it.
        public void Update(bool riding)
        {
            // The tune's cushion and air assist: not on a car the rims gate leaves as MSC has it (not tuned yet, or
            // Paused off its rims and waiting out TuneDelay).
            bool cushion = riding && (tuned || !settings.OnRims || !settings.WhilePlaying);
            if (air != null) air.Riding = cushion;
            if (springs != null) springs.Riding = cushion;
            if (settings.SoftBumps) KeepEngine(riding);
            if (settings.LeaveTipUpY > 0f) FreeLeave(riding);
            ReleaseDepenetration();  // the player handed over again within the hold, before it is tuned again
            KeepBrace();
            if (car == null || body == null || Time.realtimeSinceStartup < tuneAt) return;
            if (settings.OnRims && settings.WhilePlaying && !OnItsRims()) return;
            if (!tuned) Tune();
            KeepWheels();
            FollowCenter();
            if (settings.ClearParts) { KeepLow(); KeepTouchProbe(riding); }
            if (touches != null) LogTouches(riding);
            if (Time.realtimeSinceStartup >= nextWatch)
            {
                nextWatch = Time.realtimeSinceStartup + WatchEvery;
                Watch();
            }
        }

        // The driven vehicle's impacts each physics step (CrashSensor): a bump shields the engine from
        // stalling for a moment; a crash stalls it (the guard may have held it up through it).
        public void Impacts(bool inImpact, float impact)
        {
            if (!settings.SoftBumps) return;
            if (!stallGuard.Step(inImpact, impact, Time.realtimeSinceStartup)) return;
            Guard(false);
            if (Starter() != null)
            {
                starter.SendEvent("OFF");
                log($"vehicle tune: {name} crash of {impact:0.0} m/s stalls the engine");
            }
        }

        // Every frame: the engine can't stall while a bump, a hop or a slide is going on.
        void KeepEngine(bool riding)
        {
            bool hopping = air != null ? air.Airborne > 0f : WheelsOff();
            bool sliding = body != null && !body.isKinematic && Bumps.Sliding(Vector3.Dot(body.velocity, car.right));
            Guard(riding && (hopping || sliding || stallGuard.Protects(Time.realtimeSinceStartup)));
            if (!riding) stallGuard.Reset();
        }

        // MSC stalls the moped in its Starter FSM: the Motor running state sends OFF when the
        // engine's RPM (read from the speedometer) falls under 50. The guard moves that limit below
        // zero and puts it back; the physics and the Drivetrain are left alone (setting
        // Drivetrain.canStall instead made the engine's RPM infinite and crashed MSC).
        const float NeverStalls = -1f;

        void Guard(bool on)
        {
            if (on == guarding) return;
            if (Starter() == null) return;
            if (stallLimits == null)
            {
                var state = Array.Find(starter.FsmStates, st => st.Name == "Motor running");
                var found = new System.Collections.Generic.List<HutongGames.PlayMaker.FsmFloat>();
                if (state != null)
                    foreach (var action in state.Actions)
                    {
                        if (action.GetType().Name != "FloatCompare") continue;
                        var field = action.GetType().GetField("float2");
                        var limit = field != null ? field.GetValue(action) as HutongGames.PlayMaker.FsmFloat : null;
                        if (limit != null && !limit.UseVariable) found.Add(limit);
                    }
                stallLimits = found.ToArray();
                stallLimitValues = new float[stallLimits.Length];
                for (int i = 0; i < stallLimits.Length; i++) stallLimitValues[i] = stallLimits[i].Value;
                log($"vehicle tune: {name} engine stall limits found: {stallLimits.Length}");
            }
            guarding = on;
            if (guardLogs++ < 20) log($"vehicle tune: {name} engine {(on ? "shielded from stalling" : "may stall again")}");
            for (int i = 0; i < stallLimits.Length; i++) stallLimits[i].Value = on ? NeverStalls : stallLimitValues[i];
        }

        // The moped's and the van's Starter is on the root, the Kekmet's and the Gifu's under Simulation.
        PlayMakerFSM Starter()
        {
            if (starter == null && car != null) starter = FindFsm("Starter", "Starter") ?? FindFsm("Simulation/Starter", "Starter");
            return starter;
        }

        // OnRims: every wheel has a rim on, looked at once a second. Off its rims (a shell being built, a wheel taken off) it
        // is left as MSC has it, a tuned one put back as Pause does, and tuned again a second after its rims are all on.
        bool OnItsRims()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextRims) return onRims;
            bool first = nextRims == 0f;  // said once even when off its rims from the start (a shell being built)
            nextRims = now + 1f;
            var axles = car.GetComponent<Axles>();
            var wheels = axles != null ? axles.allWheels : null;
            int rims = 0, all = wheels != null ? wheels.Length : 0;
            for (int i = 0; i < all; i++)
                if (wheels[i] != null && HasRim(wheels[i].transform)) rims++;
            bool was = onRims;
            onRims = all > 0 && rims == all;
            if (onRims == was && !first) return onRims;
            log($"vehicle tune: {name} {(onRims ? "on its rims: tuned" : $"off its rims ({rims}/{all} on): left as MSC has it")}");
            if (!onRims && tuned)
            {
                Pause("off its rims");
                tuneAt = now + TuneDelay;
            }
            return onRims;
        }

        // A rim on the wheel: MSC's stock one ("wheel_regula") or any other ("wheel_offset"), under the wheel (SatsumaParts).
        static bool HasRim(Transform wheel)
        {
            foreach (var t in wheel.GetComponentsInChildren<Transform>())
                if (t.name.StartsWith("wheel_regula", StringComparison.Ordinal) || t.name.StartsWith("wheel_offset", StringComparison.Ordinal)) return true;
            return false;
        }

        // All wheels off the ground, for a vehicle without AirAssist.
        bool WheelsOff()
        {
            var axles = car != null ? car.GetComponent<Axles>() : null;
            var wheels = axles != null ? axles.allWheels : null;
            if (wheels == null || wheels.Length == 0) return false;
            foreach (var w in wheels)
                if (w != null && w.onGroundDown) return false;
            return true;
        }

        // A rider on a tipped or slow moped may step off: MSC's DriveTrigger lets the player out when
        // the vehicle's speed on every axis is under its MinimumRequiredVelocity.
        void FreeLeave(bool riding)
        {
            if (car == null || !riding) return;
            if (driveTrigger == null) driveTrigger = FindFsm("LOD/PlayerTrigger/DriveTrigger", "PlayerTrigger");
            if (driveTrigger == null) return;
            var limit = driveTrigger.FsmVariables.FindFsmFloat("MinimumRequiredVelocity");
            if (limit == null) return;
            float wanted = Leaving.Limit(car.up.y, settings.LeaveTipUpY);
            if (Mathf.Abs(limit.Value - wanted) < 1e-3f) return;
            if ((wanted >= Leaving.Anything) != (limit.Value >= Leaving.Anything))
                log($"vehicle tune: {name} {(wanted >= Leaving.Anything ? "is tipped, the rider may get off at any speed" : "stands again, the rider may get off at a walking pace")}");
            limit.Value = wanted;
        }

        PlayMakerFSM FindFsm(string path, string fsmName)
        {
            var t = car.Find(path);
            if (t == null) return null;
            foreach (var f in t.GetComponents<PlayMakerFSM>())
                if (f.FsmName == fsmName) return f;
            return null;
        }

        void Tune()
        {
            tuned = true;
            if (springs != null)
            {
                springs.From = settings.CushionFrom > 0f ? settings.CushionFrom : 0.6f;
                springs.Strength = settings.Cushion;
            }
            if (settings.SoftBumps) BumpSound.Register(car, log);
            var dynamics = car.GetComponent<CarDynamics>();
            mass0 = body.mass;
            tunedMass = mass0 * settings.Mass;
            body.mass = tunedMass;
            if (settings.WhilePlaying) body.maxDepenetrationVelocity = MaxDepenetration;
            depenetrationBackAt = watchedUntil = float.NaN;  // tuned again within Pause's hold: the cap stays
            // LiftBottom's new mesh and ClearLowParts' ignores both have PhysX filter the car's shapes again: its parts'
            // joints braced first, whatever either finds.
            if (settings.BottomLift > 0 || settings.ClearParts) Brace("its colliders are lifted");
            if (settings.BottomLift > 0) LiftBottom();
            if (settings.ClearParts) ClearLowParts();
            var center0 = body.centerOfMass;
            tunedCenter = center0 - Vector3.up * settings.CenterDrop;
            if (settings.CenterDrop > 0f) SetCenter(dynamics);
            var sb = new System.Text.StringBuilder();
            var axles = car.GetComponent<Axles>();
            if (dynamics != null && axles != null)
            {
                float damping = settings.Mass * Mathf.Sqrt(settings.Spring);
                axlesWere.Clear();
                wheelsWere.Clear();
                // The wheels as MSC has them, before SetWheelsParams copies the axles over them.
                if (settings.WhilePlaying)
                    foreach (var axle in AllAxles(axles))
                        if (axle.wheels != null)
                            foreach (var w in axle.wheels)
                                if (w != null) wheelsWere.Add(new WheelWas { Wheel = w, Msc = WheelValues(w) });
                foreach (var axle in new[] { axles.frontAxle, axles.rearAxle })
                {
                    if (axle == null) continue;
                    sb.Append($" axle {AxleText(axle)}");
                    var was = new AxleWas { Axle = axle, Was = AxleValues(axle) };
                    TuneAxle(axle, damping, axle == axles.frontAxle && settings.FrontSpring > 0f ? settings.FrontSpring : 1f);
                    if (axle == axles.rearAxle && settings.RearBrake > 0f) axle.brakeFrictionTorque *= settings.RearBrake;
                    was.Tuned = AxleValues(axle);
                    axlesWere.Add(was);
                }
                if (axles.otherAxles != null)
                    foreach (var axle in axles.otherAxles)
                        if (axle != null)
                        {
                            var was = new AxleWas { Axle = axle, Was = AxleValues(axle) };
                            TuneAxle(axle, damping, 1f);
                            was.Tuned = AxleValues(axle);
                            axlesWere.Add(was);
                        }
                dynamics.SetWheelsParams();
                foreach (var w in wheelsWere)
                {
                    var a = axlesWere.Find(x => x.Axle.wheels != null && Array.IndexOf(x.Axle.wheels, w.Wheel) >= 0);
                    w.Times = new float[WheelKeys];
                    for (int i = 0; i < WheelKeys; i++) w.Times[i] = a != null && a.Was[i] != 0f ? a.Tuned[i] / a.Was[i] : 1f;
                    SetWheel(w);
                }
                wheelWrites = 0;
            }
            var drivetrain = car.GetComponent<Drivetrain>();
            if (drivetrain != null && settings.Power > 0f)
            {
                power0 = drivetrain.powerMultiplier;
                SetPower(drivetrain, power0 * settings.Power);
                sb.Append($", engine power x{power0:0.##} -> x{tunedPower:0.##}, clutch {drivetrain.clutchMaxTorque:0} Nm");
            }
            var controller = car.GetComponent<CarController>();
            if (axles != null && axles.frontAxle != null && controller != null)
                log($"vehicle tune: {name} steering as MSC has it: front lock {axles.frontAxle.maxSteeringAngle:0.#} deg, steer time {controller.steerTime:0.##}/{controller.steerReleaseTime:0.##} s, at speed {controller.veloSteerTime:0.##}/{controller.veloSteerReleaseTime:0.##} s, assistance {controller.steerAssistance} from {controller.SteerAssistanceMinVelocity:0.#}");
            log($"vehicle tune: {name} mass {mass0:0} -> {tunedMass:0} kg, center of mass {center0} -> {tunedCenter}" +
                (dynamics == null ? ", no CarDynamics (suspension left alone)" : $", suspension x{settings.Mass * settings.Spring:0.##} rate x{settings.Travel:0.##} travel{(settings.FrontSpring > 0f ? $", front rate x{settings.FrontSpring:0.##} on top" : "")}, was{sb}"));
            if (settings.WhilePlaying && axlesWere.Count > 0)
            {
                var now = new System.Text.StringBuilder();
                foreach (var a in axlesWere) now.Append($" axle {AxleText(a.Axle)}");
                foreach (var w in wheelsWere) now.Append($"; MSC's {w.Wheel.name} travel {w.Msc[0]:0.###} rate {w.Msc[1]:0} bump {w.Msc[2]:0} rebound {w.Msc[3]:0} -> {WheelText(w)}");
                log($"vehicle tune: {name} tuned while handed over: lift {settings.BottomLift:0.00} m, cushion {settings.Cushion:0.##} from {springs.From:0.##}, now{now}");
            }
        }

        // An axle's suspension, grip and brakes, in this order (Pause puts each back).
        static float[] AxleValues(Axle a) => new[] { a.suspensionTravel, a.suspensionRate, a.bumpRate, a.reboundRate, a.forwardGripFactor, a.sidewaysGripFactor, a.brakeFrictionTorque, a.fastBumpFactor, a.fastReboundFactor };

        static void SetAxle(Axle a, float[] v)
        {
            a.suspensionTravel = v[0];
            a.suspensionRate = v[1];
            a.bumpRate = v[2];
            a.reboundRate = v[3];
            a.forwardGripFactor = v[4];
            a.sidewaysGripFactor = v[5];
            a.brakeFrictionTorque = v[6];
            a.fastBumpFactor = v[7];
            a.fastReboundFactor = v[8];
        }

        static string AxleText(Axle a) => $"travel {a.suspensionTravel:0.###} rate {a.suspensionRate:0} bump {a.bumpRate:0} rebound {a.reboundRate:0} grip {a.forwardGripFactor:0.##}/{a.sidewaysGripFactor:0.##} brake {a.brakeFrictionTorque:0} fast {a.fastBumpFactor:0.##}/{a.fastReboundFactor:0.##}";

        static System.Collections.Generic.IEnumerable<Axle> AllAxles(Axles axles)
        {
            if (axles.frontAxle != null) yield return axles.frontAxle;
            if (axles.rearAxle != null) yield return axles.rearAxle;
            if (axles.otherAxles != null)
                foreach (var a in axles.otherAxles)
                    if (a != null) yield return a;
        }

        // A wheel's suspension, in AxleValues' order: travel, spring, bump and rebound damping.
        const int WheelKeys = 4;
        static float[] WheelValues(Wheel w) => new[] { w.suspensionTravel, w.suspensionRate, w.bumpRate, w.reboundRate };

        static float WheelValue(Wheel w, int i) => i == 0 ? w.suspensionTravel : i == 1 ? w.suspensionRate : i == 2 ? w.bumpRate : w.reboundRate;

        static void PutWheel(Wheel w, float[] v)
        {
            w.suspensionTravel = v[0];
            w.suspensionRate = v[1];
            w.bumpRate = v[2];
            w.reboundRate = v[3];
        }

        static void SetWheel(WheelWas w)
        {
            if (w.Set == null) w.Set = new float[WheelKeys];
            for (int i = 0; i < WheelKeys; i++) w.Set[i] = w.Msc[i] * w.Times[i];
            PutWheel(w.Wheel, w.Set);
        }

        static string WheelText(WheelWas w) => $"{w.Wheel.name} travel {w.Set[0]:0.###} rate {w.Set[1]:0} bump {w.Set[2]:0} rebound {w.Set[3]:0}";

        // Each frame it is tuned, from PlayerLink's LateUpdate (after every FSM's Update, MSC's Suspension loop's
        // included, and before the next physics step): a value MSC wrote again (not as the tune set it) is taken as
        // MSC's own and the wheel tuned again from it, so a new shock absorber or spring counts too. Per value, so one
        // MSC didn't write keeps MSC's last and isn't multiplied again.
        void KeepWheels()
        {
            foreach (var w in wheelsWere)
            {
                if (w.Wheel == null || w.Set == null) continue;
                bool changed = false, newValues = false;
                for (int i = 0; i < WheelKeys; i++)
                {
                    float now = WheelValue(w.Wheel, i);
                    if (now == w.Set[i]) continue;
                    changed = true;
                    newValues |= now != w.Msc[i];
                    w.Msc[i] = now;
                }
                if (!changed) continue;
                SetWheel(w);
                // Logged the first times (MSC's loop) and whenever MSC's own values changed (a part fitted or removed).
                if (++wheelWrites <= wheelsWere.Count || newValues)
                    log($"vehicle tune: {name}: MSC wrote {w.Wheel.name}'s suspension again (travel {w.Msc[0]:0.###} rate {w.Msc[1]:0} bump {w.Msc[2]:0} rebound {w.Msc[3]:0}), tuned again: {WheelText(w)}");
            }
        }

        void TuneAxle(Axle axle, float damping, float spring)
        {
            damping *= Mathf.Sqrt(spring);
            axle.suspensionTravel *= settings.Travel;
            axle.suspensionRate *= settings.Mass * settings.Spring * spring;
            axle.bumpRate *= damping * (settings.Bump > 0f ? settings.Bump : 1f);
            axle.reboundRate *= damping * (settings.Rebound > 0f ? settings.Rebound : 1f);
            if (settings.Grip > 0f) axle.forwardGripFactor *= settings.Grip;
            if (settings.SideGrip > 0f) axle.sidewaysGripFactor *= settings.SideGrip;
            if (settings.FastBump > 0f) axle.fastBumpFactor *= settings.FastBump;
            if (settings.FastRebound > 0f) axle.fastReboundFactor *= settings.FastRebound;
        }

        // UnityCar scales the engine's torque, friction and inertia by powerMultiplier, and the
        // clutch's grip with it (CalcClutchTorque), so the engine pulls harder but revs the same.
        void SetPower(Drivetrain drivetrain, float multiplier)
        {
            tunedPower = multiplier;
            drivetrain.powerMultiplier = multiplier;
            drivetrain.CalcClutchTorque();
            drivetrain.CalcIdleThrottle();
        }

        // Skyrim took the player back (the vehicle isn't on the island for it now): a WhilePlaying vehicle's colliders,
        // depenetration, suspension, grip and brakes go back to MSC's, so MSC's own play (the Satsuma on a jack, a bare
        // shell on the floor, its own roads) has them as MSC made them; tuned again a second after the next handover.
        // A value MSC changed meanwhile (a new shock absorber) stays as MSC set it (TuneRestore). Its mass stays (the
        // Satsuma's is MSC's). The depenetration cap stays DepenetrationHold seconds more (each frame Skyrim has the player
        // calls this): a car handed back stopped on a hump isn't launched out of it.
        public void Pause() => Pause("Skyrim has the player");

        void Pause(string why)
        {
            ReleaseDepenetration();
            KeepBrace();  // the brace below ends while Skyrim has the player
            if (!settings.WhilePlaying || !tuned) return;
            tuned = false;
            tuneAt = float.MaxValue;
            if (springs != null) springs.Riding = false;
            if (air != null) air.Riding = false;
            if (touches != null) { UnityEngine.Object.Destroy(touches); touches = null; }
            if (lifted.Count > 0 || low.Count > 0) Brace(why);  // the bottoms going back below are filtered again too
            RestoreLowParts(why);
            if (axlesWere.Count > 0 && car != null)
            {
                var sb = new System.Text.StringBuilder();
                int kept = 0;
                foreach (var a in axlesWere)
                {
                    if (a.Axle == null) continue;
                    int changed;
                    SetAxle(a.Axle, TuneRestore.Back(a.Was, a.Tuned, AxleValues(a.Axle), out changed));
                    kept += changed;
                    sb.Append($" axle {AxleText(a.Axle)}");
                }
                KeepWheels();  // a write MSC made this frame, before the axles' copy goes over the wheels
                var dynamics = car.GetComponent<CarDynamics>();
                if (dynamics != null) dynamics.SetWheelsParams();
                // The wheels as MSC last wrote them (SetWheelsParams just copied the axles over them).
                foreach (var w in wheelsWere)
                    if (w.Wheel != null)
                    {
                        PutWheel(w.Wheel, w.Msc);
                        sb.Append($"; {w.Wheel.name} travel {w.Msc[0]:0.###} rate {w.Msc[1]:0} bump {w.Msc[2]:0} rebound {w.Msc[3]:0}");
                    }
                log($"vehicle tune: {name} {why}: suspension, grip and brakes back as MSC has them{(kept > 0 ? $" ({kept} values MSC changed meanwhile kept)" : "")}:{sb}");
                axlesWere.Clear();
                wheelsWere.Clear();
            }
            if (body != null)
            {
                body.maxDepenetrationVelocity = MaxDepenetration;  // held a while yet (ReleaseDepenetration)
                depenetrationBackAt = Time.realtimeSinceStartup + DepenetrationHold;
                watchedUntil = float.NaN;
                heldPeak = afterPeak = 0f;
            }
            int back = 0;
            foreach (var l in lifted)
            {
                if (l.Collider == null) continue;
                var box = l.Collider as BoxCollider;
                var mesh = l.Collider as MeshCollider;
                if (box != null) { box.center = l.Center; box.size = l.Size; }
                else if (mesh != null)
                {
                    mesh.sharedMesh = null;
                    mesh.sharedMesh = l.Mesh;
                    if (l.Made != null) UnityEngine.Object.Destroy(l.Made);
                }
                back++;
            }
            string meshes = "";
            foreach (var l in lifted)
            {
                var mesh = l.Collider as MeshCollider;
                if (mesh != null) meshes += $", {mesh.name} {(mesh.sharedMesh != null ? mesh.sharedMesh.name : "NO MESH")}";
            }
            log($"vehicle tune: {name} {why}: {back} collider bottoms back as MSC has them{meshes}, depenetration held at {MaxDepenetration:0} m/s for {DepenetrationHold:0} s");
            lifted.Clear();
            liftedFloor = float.NaN;
        }

        // Pause's hold on the depenetration cap, from Pause (each frame Skyrim has the player) and Update: MSC's value back
        // once it is over, then the body's speed watched a second more; the fastest it went in each, logged after.
        void ReleaseDepenetration()
        {
            if (float.IsNaN(depenetrationBackAt) && float.IsNaN(watchedUntil)) return;
            if (body == null) { depenetrationBackAt = watchedUntil = float.NaN; return; }
            float speed = body.velocity.magnitude;
            float now = Time.realtimeSinceStartup;
            if (!float.IsNaN(depenetrationBackAt))
            {
                heldPeak = Mathf.Max(heldPeak, speed);
                if (now < depenetrationBackAt) return;
                depenetrationBackAt = float.NaN;
                body.maxDepenetrationVelocity = depenetration0;
                watchedUntil = now + DepenetrationWatch;
                return;
            }
            afterPeak = Mathf.Max(afterPeak, speed);
            if (now < watchedUntil) return;
            watchedUntil = float.NaN;
            log($"vehicle tune: {name} depenetration back as MSC has it ({(depenetration0 > 1e6f ? "unlimited" : $"{depenetration0:0.#} m/s")}): the car went {heldPeak:0.0} m/s at most in the {DepenetrationHold:0} s held after the hand-back and {afterPeak:0.0} m/s in the {DepenetrationWatch:0} s after");
        }

        // The next frame on the island after Pause: tuned again after TuneDelay.
        public void Resume()
        {
            if (settings.WhilePlaying && !tuned && tuneAt == float.MaxValue) tuneAt = Time.realtimeSinceStartup + TuneDelay;
        }

        // Moves the bottom of the body colliders up by BottomLift (in the car's space), the top stays.
        // A box gets shorter; a mesh has the vertices below the new bottom moved up to it.
        void LiftBottom()
        {
            foreach (var c in car.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || Array.IndexOf(BodyColliders, c.name) < 0) continue;
                var t = c.transform;
                var box = c as BoxCollider;
                var mesh = c as MeshCollider;
                if (box != null)
                {
                    // Assumes the box is upright in the car (MSC's are); its local y is the car's.
                    float scale = Mathf.Abs(t.lossyScale.y / car.lossyScale.y);
                    float lift = Mathf.Min(settings.BottomLift / Mathf.Max(scale, 1e-4f), box.size.y * 0.5f);
                    lifted.Add(new Lifted { Collider = c, Center = box.center, Size = box.size });
                    box.center += Vector3.up * lift * 0.5f;
                    box.size -= Vector3.up * lift;
                    float boxBottom = car.InverseTransformPoint(t.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f)).y;
                    liftedFloor = float.IsNaN(liftedFloor) ? boxBottom : Mathf.Min(liftedFloor, boxBottom);
                    log($"vehicle tune: {name} {c.name} box bottom up {lift * scale:0.00} m");
                }
                else if (mesh != null && mesh.sharedMesh != null)
                {
                    Vector3[] v;
                    try { v = mesh.sharedMesh.vertices; }
                    catch (Exception e) { log($"vehicle tune: {name} {c.name} mesh not readable: {e.Message}"); continue; }
                    float bottom = float.MaxValue;
                    var inCar = new Vector3[v.Length];
                    for (int i = 0; i < v.Length; i++)
                    {
                        inCar[i] = car.InverseTransformPoint(t.TransformPoint(v[i]));
                        bottom = Mathf.Min(bottom, inCar[i].y);
                    }
                    float floor = bottom + settings.BottomLift;
                    liftedFloor = float.IsNaN(liftedFloor) ? floor : Mathf.Min(liftedFloor, floor);
                    int moved = 0;
                    for (int i = 0; i < v.Length; i++)
                        if (inCar[i].y < floor)
                        {
                            inCar[i].y = floor;
                            v[i] = t.InverseTransformPoint(car.TransformPoint(inCar[i]));
                            moved++;
                        }
                    var liftedMesh = UnityEngine.Object.Instantiate(mesh.sharedMesh);
                    liftedMesh.vertices = v;
                    liftedMesh.RecalculateBounds();
                    lifted.Add(new Lifted { Collider = c, Mesh = mesh.sharedMesh, Made = liftedMesh });
                    mesh.sharedMesh = null;  // makes PhysX cook the new mesh
                    mesh.sharedMesh = liftedMesh;
                    log($"vehicle tune: {name} {c.name} mesh bottom {bottom:0.00} -> {floor:0.00} m in the car, {moved}/{v.Length} vertices moved{(mesh.convex ? "" : ", not convex")}");
                }
                else log($"vehicle tune: {name} {c.name} is a {c.GetType().Name}, bottom left alone");
            }
        }

        // ClearParts: every solid collider of the car (OnCar: on its body or a part hung on it, not a tire's stand-in) whose bottom is under its lifted body
        // collider's bottom (-0.10 m up the Satsuma's y: its hubcaps, sub frame, mudflaps, exhaust, floor pan, the lower
        // shell, its TrafficTrigger capsule) passes through the island as the lifted part of the body
        // does: they reached a hump or a rut before the wheels did and stopped the car. The raycast wheels still see the
        // ground; everything else on the island (statics, the garage) still meets them. Only the island's chunks, with
        // Physics.IgnoreCollision: a chunk built or rebuilt later gets it from PlayerLink.ChunkBuilt, a part fitted later
        // at the next Watch, and a part that leaves the car (a hubcap knocked off) meets the island again the same frame.
        void ClearLowParts()
        {
            if (float.IsNaN(liftedFloor)) { log($"vehicle tune: {name} has no lifted body collider: its parts keep meeting the island"); return; }
            islandChunks.Clear();
            foreach (var c in UnityEngine.Object.FindObjectsOfType<MeshCollider>())
                if (IsChunk(c)) islandChunks.Add(c);
            if (!chunkHooked) { PlayerLink.ChunkBuilt += OnChunk; chunkHooked = true; }
            int found = FindLow();
            var names = new System.Text.StringBuilder();
            foreach (var c in low) names.Append(names.Length == 0 ? "" : ", ").Append(c.name);
            log($"vehicle tune: {name} {found} colliders under its lifted bottom ({liftedFloor:0.00} m) pass through the island's {islandChunks.Count} chunks: {names}");
        }

        static bool Live(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        // A collider moving with the car: on its body, or on a part's own body hung on it by joints (MSC hangs most parts
        // with a joint: a mudflap on a fender on the car). A part whose joint broke (a hubcap knocked off) isn't.
        bool OnCar(Collider c)
        {
            var rb = c.attachedRigidbody;
            for (int i = 0; i < 4 && rb != null; i++)
            {
                if (rb == body) return true;
                var joint = rb.GetComponent<Joint>();
                if (joint == null) return false;
                rb = joint.connectedBody;
            }
            return false;
        }

        static bool IsChunk(Collider c) => c != null && c.enabled && c.name.StartsWith("PerkeleRim.Chunk", StringComparison.Ordinal);

        // The car's solid colliders (not lifted, not yet in low) whose bottom is under the lifted floor, in the car's
        // space by their bounds' corners (the car upright), each made to pass through every island chunk known.
        int FindLow()
        {
            int added = 0;
            foreach (var c in car.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled || low.Contains(c) || IsLifted(c) || !OnCar(c)) continue;
                if (c.name.StartsWith("NoTireCollider", StringComparison.Ordinal)) continue;  // a wheel's stand-in without its tire: it holds that corner up
                Bounds b;
                if (!LocalBounds(c, out b)) continue;
                float bottom = float.MaxValue;
                var t = c.transform;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    bottom = Mathf.Min(bottom, car.InverseTransformPoint(t.TransformPoint(corner)).y);
                }
                if (bottom >= liftedFloor) continue;
                if (added == 0) Brace("its low colliders pass through the island");
                low.Add(c);
                added++;
                foreach (var chunk in islandChunks)
                    if (IsChunk(chunk)) Physics.IgnoreCollision(c, chunk, true);
            }
            return added;
        }

        bool IsLifted(Collider c)
        {
            foreach (var l in lifted)
                if (l.Collider == c) return true;
            return false;
        }

        // A collider's box in its own space (its world bounds grow with the car's tilt: on a slope a door or a bumper
        // would read as hanging low). False for a kind it can't tell.
        static bool LocalBounds(Collider c, out Bounds b)
        {
            var box = c as BoxCollider;
            if (box != null) { b = new Bounds(box.center, box.size); return true; }
            var sphere = c as SphereCollider;
            if (sphere != null) { b = new Bounds(sphere.center, Vector3.one * sphere.radius * 2f); return true; }
            var capsule = c as CapsuleCollider;
            if (capsule != null)
            {
                var size = Vector3.one * capsule.radius * 2f;
                size[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2f);
                b = new Bounds(capsule.center, size);
                return true;
            }
            var mesh = c as MeshCollider;
            if (mesh != null && mesh.sharedMesh != null) { b = mesh.sharedMesh.bounds; return true; }
            b = default(Bounds);
            return false;
        }

        void OnChunk(Collider chunk)
        {
            if (!tuned || !settings.ClearParts || chunk == null) return;
            islandChunks.RemoveAll(x => x == null);  // chunks the island destroyed
            if (!islandChunks.Contains(chunk)) islandChunks.Add(chunk);
            if (low.Count > 0) Brace("a new island chunk");
            foreach (var c in low)
                if (c != null && c.enabled) Physics.IgnoreCollision(c, chunk, true);
        }

        // Every frame while tuned: a low collider off the car, switched off, gone or no longer on it (OnCar: its joint broke,
        // a hubcap knocked off, before MSC moves it out of the car) meets the island again (a
        // switched off one loses its ignores anyway, and the next FindLow takes it again if it comes back on under the car).
        void KeepLow()
        {
            bool braced = false;
            for (int i = low.Count - 1; i >= 0; i--)
            {
                var c = low[i];
                if (c != null && c.enabled && c.gameObject.activeInHierarchy && c.transform.IsChildOf(car) && OnCar(c)) continue;
                if (c != null)
                {
                    if (Live(c))  // a switched off one has lost its ignores already (and Unity logs an error for it)
                    {
                        if (!braced) Brace($"{c.name} meets the island again");
                        braced = true;
                        foreach (var chunk in islandChunks)
                            if (Live(chunk)) Physics.IgnoreCollision(c, chunk, false);
                    }
                    log($"vehicle tune: {name} {c.name} left the car: it meets the island again");
                }
                low.RemoveAt(i);
            }
        }

        void RestoreLowParts(string why)
        {
            if (chunkHooked) { PlayerLink.ChunkBuilt -= OnChunk; chunkHooked = false; }
            if (low.Count == 0) return;
            Brace(why);
            foreach (var c in low)
            {
                if (!Live(c)) continue;
                foreach (var chunk in islandChunks)
                    if (Live(chunk)) Physics.IgnoreCollision(c, chunk, false);
            }
            log($"vehicle tune: {name} {why}: its {low.Count} low colliders meet the island again");
            low.Clear();
            islandChunks.Clear();
        }

        // Before a Physics.IgnoreCollision batch on the car's colliders: PhysX filters its shapes again, and the next step
        // or two put a spike through the joints hanging parts on it (a fitted battery, MSC's break at 400, broke at 1.1e9
        // with nothing hitting it and fell through the floor; a door with its bolts out swung off its bolts' reach). Each
        // of those joints MSC can break is held unbreakable for JointBrace.Seconds of physics time from the last batch,
        // then breaks as before (KeepBrace). Not a tow or the world (another body), nor the player's own.
        // Returns how many joints it braced when it starts a brace, else 0. quiet: not logged here (BraceFor's own cap).
        int Brace(string why, bool quiet = false)
        {
            if (car == null) return 0;
            int n = 0;
            bool started = !brace.Active;  // logged as it starts, not for each chunk built while it lasts
            float now = Time.fixedTime;
            foreach (var joint in car.GetComponentsInChildren<Joint>())
            {
                var other = joint.connectedBody;
                if (joint.transform == car || other == null || !other.transform.IsChildOf(car)) continue;
                bool player = false;
                for (var t = joint.transform; t != null && t != car && !player; t = t.parent)
                    player = t.name == "DriverHeadPivot" || t.name == "PLAYER";
                if (player) continue;
                // A door's latch (a joint beside its hinge, SatsumaHold.Seen): MSC's, or a door closed while braced
                // wouldn't close (MSC breaks an open latch at once to let the door swing).
                if (!(joint is HingeJoint) && joint.GetComponent<HingeJoint>() != null) continue;
                float force = joint.breakForce, torque = joint.breakTorque;
                if (!brace.Brace(joint, now, ref force, ref torque)) continue;
                joint.breakForce = force;
                joint.breakTorque = torque;
                n++;
            }
            if (started) braceLogged = false;
            if (n > 0 && started && !quiet && braceLogs < 40)
            {
                braceLogs++;
                braceLogged = true;
                log($"vehicle tune: {name} {why}: {n} joints of its parts held unbreakable for {JointBrace<Joint>.Seconds:0.0} s while its colliders are filtered again");
            }
            return started ? n : 0;
        }

        // A Physics.IgnoreCollision batch someone else runs on a vehicle's colliders (SatsumaParts fitting a part: the part
        // ignores the car while held at its place, then meets it again): the same brace, for the vehicle whose root that is.
        // A build braces for every part it fits: logged 5 times per vehicle, so the island's braces keep their own log.
        public static void BraceFor(Transform car, string why)
        {
            if (car == null) return;
            foreach (var tune in all)
                if (tune.car == car)
                {
                    int n = tune.Brace(why, true);
                    if (n > 0 && tune.fitBraceLogs < 5)
                    {
                        tune.fitBraceLogs++;
                        tune.braceLogged = true;
                        tune.log($"vehicle tune: {tune.name} {why}: {n} joints of its parts held unbreakable for {JointBrace<Joint>.Seconds:0.0} s while its colliders are filtered again");
                    }
                    return;
                }
        }

        // A joint braced on any vehicle, handed over to SatsumaHold (holding it from now on, or settling its car): what it
        // had before the brace (false: not braced), and nothing put back for it when the brace ends.
        public static bool Unbrace(Joint joint, out float force, out float torque)
        {
            foreach (var tune in all)
                if (tune.brace.Forget(joint, out force, out torque)) return true;
            force = torque = 0f;
            return false;
        }

        // Every frame (Update, Pause while Skyrim has the player, and VehicleLink while the vehicle is put away): once the
        // brace is over, each joint breaks as before (a value set meanwhile, a bolt turned, stays); while it lasts, one MSC
        // or SatsumaHold set again is held again.
        public void KeepBrace() => KeepBrace(Time.fixedTime);

        // MSC saving its game (DeathGuard: SAVEGAME, after SatsumaHold.Saving): every brace ends at once, so the save
        // has each joint's own break force and nothing SatsumaHold has just let go of is held again. MSC saves as it
        // quits, its cars made kinematic: no step left for a spike.
        public static void EndBraces()
        {
            foreach (var tune in all) tune.KeepBrace(float.PositiveInfinity);
        }

        void KeepBrace(float now)
        {
            if (!brace.Active) return;
            int n = brace.Tick(now, (joint, force, torque) =>
            {
                if (joint == null) return;  // broke anyway, or its part was taken off
                joint.breakForce = JointHold<Joint>.Back(joint.breakForce, force);
                joint.breakTorque = JointHold<Joint>.Back(joint.breakTorque, torque);
            });
            if (n > 0)
            {
                if (braceLogged) log($"vehicle tune: {name} {n} joints of its parts break as before again");
                braceLogged = false;
                return;
            }
            if (brace.Active)
            {
                braceKeep.Clear();
                braceKeep.AddRange(brace.Joints);
                foreach (var joint in braceKeep)
                {
                    if (joint == null) continue;
                    float force = joint.breakForce, torque = joint.breakTorque;
                    if (!brace.Keep(joint, ref force, ref torque)) continue;
                    joint.breakForce = force;
                    joint.breakTorque = torque;
                }
            }
        }

        // While ridden, once a second at most: which of its colliders touched something (the island, a static) in the
        // last second, so a stop on a hump says what reached the ground first. 200 lines per vehicle at most, over its
        // whole session (touchLogs isn't reset by tuning again). Only with TouchLog (KeepTouchProbe).
        void LogTouches(bool riding)
        {
            if (Time.realtimeSinceStartup < nextTouchLog) return;
            nextTouchLog = Time.realtimeSinceStartup + 1f;
            var text = touches.Take();
            if (!riding || text == null || touchLogs >= 200) return;
            touchLogs++;
            log($"vehicle tune: {name} touching at {body.velocity.magnitude * 3.6f:0} km/h: {text}");
        }

        // A ClearParts vehicle's TouchProbe: on while it is tuned, ridden and the spike's "tune touches on" says so, else
        // taken off (a disabled MonoBehaviour still gets OnCollisionStay).
        void KeepTouchProbe(bool riding)
        {
            bool want = TouchLog && riding && tuned;
            if (want && touches == null)
            {
                touches = car.GetComponent<TouchProbe>();
                if (touches == null) touches = car.gameObject.AddComponent<TouchProbe>();
            }
            else if (!want && touches != null) { UnityEngine.Object.Destroy(touches); touches = null; }
        }

        // Spike "tune touches on|off": the touch log (TouchLog). Spike "tune <vehicle> [key=value ...]": that vehicle's
        // settings changed and tuned again from MSC's values (only a WhilePlaying one, whose Pause puts MSC's back first).
        // Keys: mass, drop, spring, travel, lift, power, grip, side, rearbrake, bump, rebound, front, from, cushion, clear
        // (0 or 1). Without keys: its settings as they are.
        public static void Command(string args)
        {
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 2 && words[0].Equals("touches", StringComparison.OrdinalIgnoreCase))
            {
                TouchLog = words[1].Equals("on", StringComparison.OrdinalIgnoreCase) || words[1] == "1";
                Debug.Log($"PerkeleRim: vehicle tune: touch log {(TouchLog ? "on" : "off")}");
                return;
            }
            var t = words.Length > 0 ? all.FindLast(v => string.Equals(v.name, words[0], StringComparison.OrdinalIgnoreCase)) : null;
            if (t == null) { Debug.Log("PerkeleRim: tune: which vehicle? tune <name> [key=value ...]"); return; }
            var s = t.settings;
            for (int i = 1; i < words.Length; i++)
            {
                int eq = words[i].IndexOf('=');
                float v;
                if (eq < 1 || !float.TryParse(words[i].Substring(eq + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                { t.log($"vehicle tune: {t.name}: not key=value: {words[i]}"); return; }
                switch (words[i].Substring(0, eq).ToLowerInvariant())
                {
                    case "mass": s.Mass = v; break;
                    case "drop": s.CenterDrop = v; break;
                    case "spring": s.Spring = v; break;
                    case "travel": s.Travel = v; break;
                    case "lift": s.BottomLift = v; break;
                    case "power": s.Power = v; break;
                    case "grip": s.Grip = v; break;
                    case "side": s.SideGrip = v; break;
                    case "rearbrake": s.RearBrake = v; break;
                    case "bump": s.Bump = v; break;
                    case "rebound": s.Rebound = v; break;
                    case "fastbump": s.FastBump = v; break;
                    case "fastrebound": s.FastRebound = v; break;
                    case "front": s.FrontSpring = v; break;
                    case "from": s.CushionFrom = v; break;
                    case "cushion": s.Cushion = v; break;
                    case "clear": s.ClearParts = v != 0f; break;
                    case "rims": s.OnRims = v != 0f; break;
                    default: t.log($"vehicle tune: {t.name}: no setting {words[i]}"); return;
                }
            }
            if (words.Length > 1 && !s.WhilePlaying) { t.log($"vehicle tune: {t.name} is tuned once for good, not again"); return; }
            if (words.Length > 1 && (s.Mass != t.settings.Mass || s.CenterDrop != t.settings.CenterDrop || s.Power != t.settings.Power))
            { t.log($"vehicle tune: {t.name}: mass, drop and power aren't put back by Pause, so they can't change here"); return; }
            bool was = t.tuned;
            if (words.Length > 1) t.Pause("to be tuned again");
            t.settings = s;
            t.log($"vehicle tune: {t.name} settings{(words.Length > 1 ? $" now (tuned again {(was ? "in a second" : "at the next handover")})" : "")}: mass {s.Mass}, drop {s.CenterDrop}, spring {s.Spring}, travel {s.Travel}, lift {s.BottomLift}, power {s.Power}, grip {s.Grip}/{s.SideGrip}, rear brake {s.RearBrake}, bump {s.Bump}, rebound {s.Rebound}, fast {s.FastBump}/{s.FastRebound}, front {s.FrontSpring}, cushion {s.Cushion} from {s.CushionFrom}, clear parts {s.ClearParts}, on rims only {s.OnRims}");
        }

        // Spike "settle <vehicle> rest|kick|stop [seconds]": how its body settles on its springs (SettleProbe).
        public static void Settle(string args)
        {
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var t = words.Length > 0 ? all.FindLast(v => string.Equals(v.name, words[0], StringComparison.OrdinalIgnoreCase)) : null;
            string mode = words.Length > 1 ? words[1].ToLowerInvariant() : "";
            float seconds = 4f;
            if (t == null || t.car == null || (mode != "rest" && mode != "kick" && mode != "stop")
                || (words.Length > 2 && !float.TryParse(words[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds)))
            { Debug.Log("PerkeleRim: settle: settle <vehicle> rest|kick|stop [seconds]"); return; }
            var probe = t.car.GetComponent<SettleProbe>();
            if (probe == null) probe = t.car.gameObject.AddComponent<SettleProbe>();
            else if (probe.Busy != null) { t.log($"settle: {t.name} still on its {probe.Busy} probe, this {mode} one not started"); return; }
            probe.Log = t.log;
            probe.Vehicle = t.name;
            probe.Begin(mode, seconds);
        }

        // Spike "handling <vehicle> [seconds|off]": how it holds the road as it's driven (HandlingProbe).
        public static void Handling(string args, Island island)
        {
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var t = words.Length > 0 ? all.FindLast(v => string.Equals(v.name, words[0], StringComparison.OrdinalIgnoreCase)) : null;
            float seconds = 60f;
            bool off = words.Length > 1 && words[1].Equals("off", StringComparison.OrdinalIgnoreCase);
            if (t == null || t.car == null
                || (words.Length > 1 && !off && !float.TryParse(words[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds)))
            { Debug.Log("PerkeleRim: handling: handling <vehicle> [seconds|off]"); return; }
            var probe = t.car.GetComponent<HandlingProbe>();
            if (off) { if (probe != null) probe.End(); return; }
            if (probe == null) probe = t.car.gameObject.AddComponent<HandlingProbe>();
            else if (probe.Busy) { t.log($"handling: {t.name} still recording, this one not started"); return; }
            probe.Log = t.log;
            probe.Vehicle = t.name;
            probe.Island = island;
            probe.Begin(seconds);
        }

        void SetCenter(CarDynamics dynamics)
        {
            // CarDynamics keeps its own copy (its CoG child, x/y/zlocalPosition) and puts it back on the body.
            if (dynamics != null) dynamics.SetCenterOfMass(tunedCenter);
            else body.centerOfMass = tunedCenter;
        }

        // Every frame: MSC moved the center of mass (CarDynamics copies its CoG object onto the body
        // each physics step), so it goes down by CenterDrop from MSC's new spot.
        void FollowCenter()
        {
            if (settings.CenterDrop <= 0f) return;
            var center = body.centerOfMass;
            if ((center - tunedCenter).sqrMagnitude <= 1e-6f) return;
            tunedCenter = center - Vector3.up * settings.CenterDrop;
            SetCenter(car.GetComponent<CarDynamics>());
            if (++moves <= 5) log($"vehicle tune: {name} center of mass moved by MSC to {center}, now {tunedCenter}");
        }

        // MSC (or Unity, when colliders change) may put the mass or engine power back; tune them
        // again and say so, to learn when it happens.
        void Watch()
        {
            if (!tuned) return;
            if (settings.ClearParts && !float.IsNaN(liftedFloor))
            {
                int before = low.Count;
                int fitted = FindLow();
                if (fitted > 0)
                {
                    var names = new System.Text.StringBuilder();
                    for (int i = before; i < low.Count; i++) names.Append(names.Length == 0 ? "" : ", ").Append(low[i].name);
                    log($"vehicle tune: {name} {fitted} more colliders under its lifted bottom pass through the island ({low.Count} now): {names}");
                }
            }
            bool mass = Mathf.Abs(body.mass - tunedMass) > 0.5f && Mathf.Abs(body.mass - mass0) < 0.5f;
            var drivetrain = tunedPower > 0f ? car.GetComponent<Drivetrain>() : null;
            bool power = drivetrain != null && Mathf.Abs(drivetrain.powerMultiplier - tunedPower) > 1e-3f;
            if (!mass && !power) return;
            if (mass) body.mass = tunedMass;
            float set = power ? drivetrain.powerMultiplier : 0f;
            if (power) SetPower(drivetrain, set * settings.Power);  // MSC changed it: tune its new value
            if (++resets <= 5)
                log($"vehicle tune: {name} {(mass ? "mass " : "")}{(power ? $"engine power (MSC set x{set:0.##}) " : "")}was put back, tuned again");
        }
    }

    // Remembers the vehicle's last collision (which of its colliders, against what, where and which
    // way in its own space), so a crash or a stop on a bridge lip says what it hit.
    public class ContactProbe : MonoBehaviour
    {
        string last;
        float at = float.NegativeInfinity;

        void OnCollisionEnter(Collision collision)
        {
            if (collision.contacts.Length == 0) return;
            var c = collision.contacts[0];
            var p = transform.InverseTransformPoint(c.point);
            var n = transform.InverseTransformDirection(c.normal);
            last = $"{c.thisCollider.name} on {collision.collider.name} at ({p.x:0.00}, {p.y:0.00}, {p.z:0.00}) normal ({n.x:0.00}, {n.y:0.00}, {n.z:0.00})";
            at = Time.time;
        }

        public string Recent(float within) => Time.time - at <= within ? last : null;
    }

    // Counts, per collider of the vehicle, the physics steps it stayed in contact with something outside it, and where
    // it reached lowest (in the vehicle's space), for VehicleTune's touch log. Only the colliders on the vehicle's own
    // body: a part hung on it by a joint has a body of its own, whose contacts go to that body. Take hands the counts over and clears them.
    public class TouchProbe : MonoBehaviour
    {
        sealed class Touch
        {
            public int Steps;
            public Vector3 Lowest;
            public string On;
        }
        readonly System.Collections.Generic.Dictionary<string, Touch> touched = new System.Collections.Generic.Dictionary<string, Touch>();
        int step, counted = -1;
        readonly System.Collections.Generic.HashSet<string> thisStep = new System.Collections.Generic.HashSet<string>();

        void FixedUpdate() => step++;

        void OnCollisionStay(Collision collision)
        {
            if (step != counted) { counted = step; thisStep.Clear(); }
            foreach (var c in collision.contacts)
            {
                if (c.thisCollider == null) continue;
                var key = c.thisCollider.name;
                var p = transform.InverseTransformPoint(c.point);
                Touch t;
                if (!touched.TryGetValue(key, out t)) touched[key] = t = new Touch { Lowest = p, On = collision.collider.name };
                if (thisStep.Add(key)) t.Steps++;
                if (p.y < t.Lowest.y) { t.Lowest = p; t.On = collision.collider.name; }
            }
        }

        public string Take()
        {
            if (touched.Count == 0) return null;
            var sb = new System.Text.StringBuilder();
            foreach (var pair in touched)
                sb.Append(sb.Length == 0 ? "" : "; ").Append($"{pair.Key} {pair.Value.Steps} steps, lowest ({pair.Value.Lowest.x:0.00}, {pair.Value.Lowest.y:0.00}, {pair.Value.Lowest.z:0.00}) on {pair.Value.On}");
            touched.Clear();
            return sb.ToString();
        }
    }
}
