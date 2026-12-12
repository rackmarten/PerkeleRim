using System;
using System.Collections;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Spike "satsuma ready": the Satsuma built ("satsuma full") and then made to run as far as MSC allows,
    // for testing and filming the drive: every wire MSC offers connected through its own wiring triggers
    // (SATSUMA/Wiring/Triggers/<group>/<end> :: Assemble to its Finish assembly state, where MSC's wiring tool and
    // the use key would take it: the wire marked installed in MSC's database and shown), the fluids and the
    // fuel filled and the battery charged in MSC's own FSM floats (SatsumaFluids has which), the fan belt tensioned, the
    // tyres put at full health and the front wheels' toe at 0. MSC still decides
    // whether it starts, from its parts, wiring, fluids and fuel. As a player does it: the battery into its tray if the
    // build left it out (MSC's own Assembly, as "fit trigger_battery" does), then the wires, then their bolts (MSC's
    // TIGHTEN); the log says what MSC's Electrics and Starter read then, and a "satsuma ready: FAILED: ..." line when they
    // miss anything (the battery not in by MSC's database, a cable unbolted).
    // Also "satsuma remove <words>": the parts on
    // the car with those words in their name taken off through their Removal FSM (the battery, for a car that
    // won't start).
    public class SatsumaReady
    {
        const int WiringPasses = 4;  // a wire's far end only shows once its near end is on

        readonly Action<string> log;

        public SatsumaReady(Action<string> log)
        {
            this.log = log;
        }

        // build: the steps that put the parts on (SatsumaParts.AssembleAll); fit: SatsumaParts.Assemble, for the
        // battery; then the rest here.
        public IEnumerator Ready(Func<Transform> car, IEnumerator build, Func<string[], IEnumerator> fit)
        {
            var before = car();
            if (before != null) FromShop(before);
            for (int i = 0; i < 10; i++) yield return null;  // the new parts settle beside the car
            while (build.MoveNext()) yield return build.Current;
            var root = car();
            if (root == null) { log("satsuma ready: not found"); yield break; }
            log($"satsuma ready: after the build, {BatteryState(root)}");
            // As a player does: the battery into its tray first (MSC's battery place takes it only while neither cable's
            // clamp is bolted), then every wire (the battery cables' clamps among them), then their bolts, so the battery
            // hears its cables bolted in MSC's own order. MSC's Electrics wants the battery in, both cables bolted, the
            // ignition wire and the relay; its Starter the starter cable bolted too.
            // Whether it is in is MSC's word (its Electrics' db_Battery Installed), not where the battery object hangs: after
            // a handover the battery lay in its tray under pivot_battery, Installed false, and ready took it for fitted.
            // Fitting turns a bolted clamp out first (SatsumaParts.LoosenFirst); Tighten below turns it in again.
            if (SatsumaFluids.BatteryIn(Read(root, SatsumaFluids.ElectricsPath, "Electrics", SatsumaFluids.ElectricsChecks)) != true)
            {
                var steps = fit(new[] { SatsumaFluids.BatteryTrigger });
                while (steps.MoveNext()) yield return steps.Current;
                for (int i = 0; i < 30; i++) yield return null;  // a part counts as on once it stayed hung
                root = car();
                if (root == null) { log("satsuma ready: the car went away while fitting the battery"); yield break; }
            }
            var wire = Wire(root);
            while (wire.MoveNext()) yield return wire.Current;
            var tighten = Tighten(root);
            while (tighten.MoveNext()) yield return tighten.Current;
            log($"satsuma ready: at the end, {BatteryState(root)}");
            var electrics = Read(root, SatsumaFluids.ElectricsPath, "Electrics", SatsumaFluids.ElectricsChecks);
            var starter = Read(root, SatsumaFluids.StarterPath, "Starter", SatsumaFluids.StarterChecks);
            var battery = SatsumaFluids.BatteryIn(electrics);
            log($"satsuma ready: battery {(battery == true ? "in" : battery == false ? "NOT in" : "not read")} (MSC's database); electrics read {Electrics(root)}");
            var verdict = SatsumaFluids.ReadyVerdict(electrics, starter);
            log(verdict.Length == 0 ? "satsuma ready: MSC's electrics and starter have everything they check" : "satsuma ready: " + verdict);
            Fill(root);
            var tune = TuneCarburettor(root);
            while (tune.MoveNext()) yield return tune.Current;
            TensionBelt(root);
            Tyres(root);
            ZeroToe();
            log($"satsuma ready: {Camshaft(root)}");
            log($"satsuma ready: parts with bolts not all in: {UnderBolted(root)}");
            log($"satsuma ready: installed with a Tightness under 8 in MSC's database: {LooseInDatabase()}");
        }

        // Every installed part whose database entry (Database/.../<entry> :: Data) has a Tightness under 8, with it: MSC
        // reads that, not the bolts (a spark plug's under 8 misfires). Parts without bolts read 0 and show here too.
        static string LooseInDatabase()
        {
            var db = GameObject.Find("Database");
            if (db == null) return "no Database";
            var loose = new List<string>();
            foreach (var f in db.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (f.FsmName != "Data") continue;
                var tight = f.FsmVariables.FindFsmFloat("Tightness");
                var installed = f.FsmVariables.FindFsmBool("Installed");
                if (tight == null || installed == null || !installed.Value || tight.Value >= 8f) continue;
                loose.Add($"{f.name} {tight.Value:0}");
            }
            return loose.Count == 0 ? "none" : string.Join(", ", loose.ToArray());
        }

        // Every fitted part's own bolts (their Screw FSMs, hidden ones too: a part on top hides them), in at stage 8 of
        // all, by part: the parts where some aren't, so a car that won't drive names the part before it's cranked.
        static string UnderBolted(Transform root)
        {
            var names = new List<string>();
            var tight = new List<int>();
            var total = new List<int>();
            var index = new Dictionary<Transform, int>();
            foreach (var f in root.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (f.FsmName != "Screw" || !SatsumaModel.IsTightened(f.name)) continue;
                var part = BoltOwner(f.transform, root);
                if (part == null || part == root || !part.gameObject.activeInHierarchy) continue;
                var stage = f.FsmVariables.FindFsmInt("Stage");
                if (stage == null) continue;
                int i;
                if (!index.TryGetValue(part, out i))
                {
                    i = names.Count;
                    index[part] = i;
                    names.Add(part.name);
                    tight.Add(0);
                    total.Add(0);
                }
                total[i]++;
                if (stage.Value >= 8) tight[i]++;
            }
            return SatsumaBuild.UnderBolted(names, tight, total);
        }

        // The part a bolt belongs to: the nearest object above it with a BoltCheck FSM (as SatsumaParts reads it).
        static Transform BoltOwner(Transform bolt, Transform root)
        {
            for (var t = bolt.parent; t != null && t != root; t = t.parent)
                foreach (var f in t.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "BoltCheck") return t;
            return null;
        }

        // The carburettor's air screw set as a player sets it with the screwdriver (SatsumaFluids.CarburettorTurn), a turn
        // every 0.1 s, its database IdleAdjust read back after each.
        IEnumerator TuneCarburettor(Transform root)
        {
            PlayMakerFSM screw = null;
            foreach (var f in root.GetComponentsInChildren<PlayMakerFSM>())
                if (f.FsmName == "Screw" && f.name == "BoltPM" && f.transform.parent != null && f.transform.parent.name == "carburator(Clone)") screw = f;
            var entry = screw != null ? screw.FsmVariables.FindFsmGameObject("db_PartRequired") : null;
            PlayMakerFSM data = null;
            if (entry != null && entry.Value != null)
                foreach (var f in entry.Value.GetComponents<PlayMakerFSM>()) if (f.FsmName == "Data") data = f;
            var air = data != null ? data.FsmVariables.FindFsmFloat("IdleAdjust") : null;
            if (air == null) { log("satsuma ready: the carburettor's air screw not found, left as it is"); yield break; }
            float from = air.Value;
            int turns = 0;
            string turn;
            while ((turn = SatsumaFluids.CarburettorTurn(air.Value)) != null && turns < SatsumaFluids.CarburettorTurns)
            {
                screw.SendEvent(turn);
                turns++;
                for (float next = Time.realtimeSinceStartup + 0.1f; Time.realtimeSinceStartup < next; ) yield return null;
            }
            log($"satsuma ready: carburettor's air screw from {from:0.00} to {air.Value:0.00} in {turns} turns");
        }

        // The fan belt tensioned as a player does it by hand: the alternator swung out on its pivot to
        // SatsumaFluids.BeltRotation, where MSC's belt stops squealing and wearing. What its Pivot :: HandRotate does with a
        // scroll (its Clockwise and Counterwise states: the pivot's own angle about x, then the alternator's BoltCheck
        // Rotation), done here at once: HandRotate only runs while the alternator's bolts are out, and full bolts them in.
        void TensionBelt(Transform root)
        {
            PlayMakerFSM hand = null, check = null;
            foreach (var f in root.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (f.FsmName == "HandRotate" && f.transform.parent != null && f.transform.parent.name == "alternator(Clone)") hand = f;
                if (f.FsmName == "BoltCheck" && f.name == "alternator(Clone)") check = f;
            }
            var rotation = check != null ? check.FsmVariables.FindFsmFloat("Rotation") : null;
            if (hand == null || rotation == null) { log("satsuma ready: the alternator's pivot not found, the fan belt left as it is"); return; }
            var pivot = hand.transform;
            float from = rotation.Value, angle = pivot.localEulerAngles.x;
            var e = pivot.localEulerAngles;
            e.x = SatsumaFluids.BeltRotation;
            pivot.localEulerAngles = e;
            rotation.Value = SatsumaFluids.BeltRotation;
            var handRotation = hand.FsmVariables.FindFsmFloat("Rotation");
            if (handRotation != null) handRotation.Value = SatsumaFluids.BeltRotation;
            log($"satsuma ready: fan belt tension (the alternator's Rotation) from {from:0.0} (its pivot at {angle:0.0}) to {rotation.Value:0.0}");
        }

        // Every fitted tyre's health (its rim's Use :: TireHealth) to SatsumaFluids.TyreHealth: the starter save's old tyres
        // are a breath from puncturing. Then the rim's Use is sent RESETWHEEL (a global event of its FSM), which runs its
        // corner's state and Check wear again, now not flat. The health alone left a flat tyre flat: the rim's Use checks wear
        // only as the wheel goes on, and its Flat state (health under 1) had put the tyre flat for good.
        void Tyres(Transform root)
        {
            var said = new List<string>();
            foreach (var f in root.GetComponentsInChildren<PlayMakerFSM>())
            {
                if (f.FsmName != "Use") continue;
                var health = f.FsmVariables.FindFsmFloat("TireHealth");
                if (health == null) continue;
                var corner = f.FsmVariables.FindFsmString("Corner");
                // On its corner: hung under the car's wheel pivot (pivot_wheel_standard or _offset, where its Assembly puts
                // it) with no body of its own. A rim lying loose keeps the Corner it last had, and never gets the event.
                bool fitted = corner != null && corner.Value.Length > 0 && OnWheelPivot(f.transform, root);
                var wheel = f.FsmVariables.FindFsmGameObject("WheelCurrent");
                var condition = wheel != null && wheel.Value != null ? Fsm(wheel.Value.transform, "Condition") : null;
                string was = $"{(fitted ? corner.Value : f.name)} {health.Value:0.##} -> {SatsumaFluids.TyreHealth:0}" +
                    $" (Use {f.ActiveStateName}, Condition {(condition != null ? condition.ActiveStateName : "not found")}";
                health.Value = SatsumaFluids.TyreHealth;
                bool resets = false;
                foreach (var t in f.FsmGlobalTransitions ?? new HutongGames.PlayMaker.FsmTransition[0])
                    if (t.EventName == "RESETWHEEL") { resets = true; break; }
                if (fitted && resets) f.SendEvent("RESETWHEEL");
                said.Add(was + (!fitted ? ", not on its corner, no event)" : resets ? ", RESETWHEEL sent)" : ", its Use has no RESETWHEEL)"));
            }
            log(said.Count > 0 ? "satsuma ready: tyres " + string.Join(", ", said.ToArray()) : "satsuma ready: no tyres on the car");
        }

        static bool OnWheelPivot(Transform rim, Transform car)
        {
            if (rim.GetComponent<Rigidbody>() != null) return false;
            for (var t = rim.parent; t != null && t != car; t = t.parent)
                if (t.name.StartsWith("pivot_wheel", StringComparison.Ordinal)) return true;
            return false;
        }

        static PlayMakerFSM Fsm(Transform t, string name)
        {
            foreach (var f in t.GetComponents<PlayMakerFSM>())
                if (f.FsmName == name) return f;
            return null;
        }

        // The front wheels' toe at 0, as Fleetari's job leaves it (REPAIRSHOP/Jobs/ToeAdjust, its Wait1 state): each
        // steering rod's database Alignment, which MSC saves, and its wheel turned straight, which steers the car. A rod
        // never fitted has whatever MSC rolled for it, up to 6 degrees, and the car pulls.
        void ZeroToe() => log("satsuma ready: " + SatsumaFluids.ToeLine(
            ZeroToe(SatsumaFluids.SteeringRodLeftPath), ZeroToe(SatsumaFluids.SteeringRodRightPath)));

        // What that rod's Alignment was; null: not found, nothing touched.
        internal static float? ZeroToe(string path)
        {
            var entry = GameObject.Find(path);
            if (entry == null) return null;
            foreach (var f in entry.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName != "Data") continue;
                var alignment = f.FsmVariables.FindFsmFloat("Alignment");
                var wheel = f.FsmVariables.FindFsmGameObject("Wheel");
                if (alignment == null || wheel == null || wheel.Value == null) return null;
                float was = alignment.Value;
                alignment.Value = 0f;
                var turn = wheel.Value.transform.localEulerAngles;
                turn.y = 0f;
                wheel.Value.transform.localEulerAngles = turn;
                return was;
            }
            return null;
        }

        // The camshaft gear's angle as MSC's Combustion reads it (its database entry's Data Angle; SatsumaBuild.CamshaftTimed):
        // logged last, before the scenario cranks, so an untimed engine shows before it starts and stalls.
        static string Camshaft(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>())
            {
                if (t.name != "camshaft gear(Clone)") continue;
                foreach (var f in t.GetComponents<PlayMakerFSM>())
                {
                    if (f.FsmName != "BoltCheck") continue;
                    var entry = f.FsmVariables.FindFsmGameObject("db_ThisPart");
                    if (entry == null || entry.Value == null) break;
                    foreach (var d in entry.Value.GetComponents<PlayMakerFSM>())
                    {
                        if (d.FsmName != "Data") continue;
                        var angle = d.FsmVariables.FindFsmFloat("Angle");
                        if (angle == null) break;
                        return $"camshaft gear at {angle.Value} ({(SatsumaBuild.CamshaftTimed(angle.Value) ? "timed" : "NOT timed, MSC wants 0")})";
                    }
                }
                return "camshaft gear on, its angle not read";
            }
            return "no camshaft gear on the car";
        }

        // The parts a player buys at Teimo's that the car still lacks (SatsumaFluids.ShopParts), made the way the shop
        // makes a bought one (ShelfStocker.Spawn), free, and laid beside the car for the build to put on.
        void FromShop(Transform root)
        {
            var got = new List<string>();
            int n = 0;
            foreach (var part in SatsumaFluids.ShopParts)
            {
                int have = 0;
                foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                    if (t.name == part.Name && t.gameObject.activeInHierarchy && (t.IsChildOf(root) || OnLoosePart(t))) have++;
                int need = SatsumaFluids.ShopNeeded(part, have);
                for (int i = 0; i < need; i++)
                {
                    var made = ShelfStocker.Spawn(part.Spawner, log);
                    if (made == null) break;
                    var at = root.position + root.right * 1.6f + root.forward * (0.4f * n++ - 1f) + Vector3.up * 0.8f;
                    made.transform.position = at;
                    var body = made.GetComponent<Rigidbody>();
                    if (body != null) { body.position = at; body.velocity = Vector3.zero; }
                    got.Add(made.name);
                }
            }
            log(got.Count > 0 ? $"satsuma ready: from the shop: {string.Join(", ", got.ToArray())}" : "satsuma ready: nothing needed from the shop");
        }

        // Loose (MSC tags a loose part PART), or fitted on a part that is: a bulb in a headlight lying off the car, a plug in
        // the loose engine block. Counted as had, so a second ready buys none for it.
        static bool OnLoosePart(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
                if (p.CompareTag("PART")) return true;
            return false;
        }

        // How the battery hangs, for the log: MSC's battery Removal takes it straight back out (Remove part: the trigger on
        // again, the database entry out) the moment it has no FixedJoint, so its joint, what that holds, its body and its
        // Removal and Use FSMs.
        static string BatteryState(Transform root)
        {
            Transform battery = null;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                if (t.name == SatsumaFluids.Battery && t.gameObject.activeInHierarchy && (battery == null || t.IsChildOf(root))) battery = t;
            if (battery == null) return "no battery";
            var joint = battery.GetComponent<FixedJoint>();
            var body = battery.GetComponent<Rigidbody>();
            string removal = "none", use = "none";
            foreach (var f in battery.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName == "Removal") removal = $"{(f.enabled ? "on" : "off")} in '{f.ActiveStateName}'";
                if (f.FsmName == "Use") { var i = f.FsmVariables.FindFsmBool("Installed"); use = $"in '{f.ActiveStateName}', Installed {(i != null ? i.Value.ToString() : "?")}"; }
            }
            return $"battery under {(battery.parent != null ? battery.parent.name : "nothing")}, tag {battery.tag}, " +
                $"joint {(joint == null ? "none" : "to " + (joint.connectedBody != null ? joint.connectedBody.name : "the world") + $", breaks at {joint.breakForce}")}, " +
                $"body {(body == null ? "none" : (body.isKinematic ? "kinematic" : "dynamic"))}, Removal {removal}, Use {use}";
        }

        // Every wire end MSC offers connected, pass after pass (a wire's far end only shows once its near end is on).
        IEnumerator Wire(Transform root)
        {
            int wired = 0;
            for (int pass = 0; pass < WiringPasses; pass++)
            {
                int n = 0;
                foreach (var fsm in WireEnds(root))
                {
                    var state = fsm.Fsm.GetState(SatsumaFluids.WireDone);
                    if (state == null || SaveSync.SwitchState == null) continue;
                    SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                    n++;
                    yield return null;
                    yield return null;
                }
                wired += n;
                if (n == 0) break;
                for (int i = 0; i < 10; i++) yield return null;
            }
            var left = new List<string>();
            foreach (var fsm in WireEnds(root)) left.Add(fsm.transform.parent.name + "/" + fsm.name);
            log($"satsuma ready: {wired} wire ends connected, {left.Count} still open{(left.Count > 0 ? ": " + string.Join(", ", left.ToArray()) : "")}");
        }

        // The battery's bolts and every wiring part's (SatsumaFluids.ElectricalBolt) turned all the way in by MSC's
        // TIGHTEN, a stage every 0.35 s.
        IEnumerator Tighten(Transform root)
        {
            var bolts = new List<PlayMakerFSM>();
            foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(false))
            {
                if (fsm.FsmName != "Screw" || fsm.name != "BoltPM") continue;
                var path = Path(fsm.transform, root);
                if (SatsumaFluids.ElectricalBolt(path)) bolts.Add(fsm);
            }
            for (int turn = 0; turn < 8 && bolts.Count > 0; turn++)
            {
                foreach (var b in bolts) if (b != null) b.SendEvent("TIGHTEN");
                yield return new WaitForSeconds(0.35f);
            }
            var names = new List<string>();
            foreach (var b in bolts) if (b != null) names.Add(b.transform.parent != null && b.transform.parent.parent != null ? b.transform.parent.parent.name : b.name);
            log($"satsuma ready: {bolts.Count} battery and wiring bolts turned in{(names.Count > 0 ? ": " + string.Join(", ", names.ToArray()) : "")}");
        }

        // What MSC's Electrics FSM checks before the key powers anything and its Starter before it cranks
        // (SatsumaFluids.ElectricsChecks, StarterChecks), as their database objects have it now; for the log. The
        // Electrics FSM itself only runs with the key on (the ignition's Test state switches it on).
        static string Electrics(Transform root)
        {
            var electrics = Read(root, SatsumaFluids.ElectricsPath, "Electrics", SatsumaFluids.ElectricsChecks);
            var starter = Read(root, SatsumaFluids.StarterPath, "Starter", SatsumaFluids.StarterChecks);
            var e = electrics == null ? "no Electrics FSM" : SatsumaFluids.ElectricsMissing(electrics);
            var st = starter == null ? "no Starter FSM" : SatsumaFluids.StarterMissing(starter);
            return $"{(e.Length == 0 ? "everything it checks there" : "missing " + e)}; starter wiring {(st.Length == 0 ? "all there" : "missing " + st)}";
        }

        // Those checks' bools as the FSM at path (below the car) names their database objects; null without that FSM.
        public static bool?[] Read(Transform root, string path, string fsmName, SatsumaFluids.ElectricsCheck[] checks)
        {
            var t = root != null ? root.Find(path) : null;
            PlayMakerFSM fsm = null;
            if (t != null) foreach (var f in t.GetComponents<PlayMakerFSM>()) if (f.FsmName == fsmName) fsm = f;
            if (fsm == null) return null;
            var values = new bool?[checks.Length];
            for (int i = 0; i < checks.Length; i++)
            {
                var go = fsm.FsmVariables.FindFsmGameObject(checks[i].Object);
                if (go == null || go.Value == null) continue;
                foreach (var f in go.Value.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Data")
                    {
                        var v = f.FsmVariables.FindFsmBool(checks[i].Bool);
                        if (v != null) values[i] = v.Value;
                    }
            }
            return values;
        }

        // The wire ends MSC offers now: an active trigger under SATSUMA/Wiring/Triggers whose Assemble FSM
        // waits in its first state (MSC switches a trigger on once the parts at both ends are on).
        static List<PlayMakerFSM> WireEnds(Transform car)
        {
            var found = new List<PlayMakerFSM>();
            var triggers = car.Find("Wiring/Triggers");
            if (triggers == null) return found;
            foreach (var fsm in triggers.GetComponentsInChildren<PlayMakerFSM>(false))
                if (fsm.FsmName == "Assemble" && fsm.gameObject.activeInHierarchy && SatsumaFluids.WireOpen(fsm.ActiveStateName)) found.Add(fsm);
            return found;
        }

        // Every fluid, the fuel and the battery's charge to what SatsumaFluids says, each logged.
        void Fill(Transform car)
        {
            var said = new List<string>();
            foreach (var f in SatsumaFluids.Fills)
            {
                var go = f.OnCar ? Below(car, f.Path) : GameObject.Find(f.Path);
                FsmFloat value = null, max = null;
                if (go != null)
                    foreach (var fsm in go.GetComponents<PlayMakerFSM>())
                    {
                        if (fsm.FsmName != f.Fsm) continue;
                        value = value ?? fsm.FsmVariables.FindFsmFloat(f.Variable);
                        if (f.MaxVariable != null) max = max ?? fsm.FsmVariables.FindFsmFloat(f.MaxVariable);
                    }
                if (value == null) { said.Add($"{f.Name} missing ({f.Path} :: {f.Fsm} {f.Variable})"); continue; }
                float was = value.Value;
                value.Value = SatsumaFluids.Amount(f, max != null ? max.Value : float.NaN);
                said.Add($"{f.Name} {was:0.##} -> {value.Value:0.##}");
            }
            log("satsuma ready: " + string.Join(", ", said.ToArray()));
        }

        static string Path(Transform t, Transform root)
        {
            var path = t.name;
            for (var p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        static GameObject Below(Transform car, string name)
        {
            foreach (var t in car.GetComponentsInChildren<Transform>(false))
                if (t.name == name) return t.gameObject;
            return null;
        }

        // Spike "satsuma remove <words>": each part on the car whose name has all those words, off through
        // its Removal FSM's Remove part state, as a right click on its disassemble icon does.
        public void Remove(Transform car, string words)
        {
            if (car == null) { log("satsuma remove: not found"); return; }
            var want = words.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (want.Length == 0) { log("satsuma remove: which part?"); return; }
            var off = new List<string>();
            foreach (var fsm in car.GetComponentsInChildren<PlayMakerFSM>(false))
            {
                if (fsm.FsmName != "Removal" || !SatsumaFluids.NameHas(fsm.name, want)) continue;
                var state = fsm.Fsm.GetState("Remove part");
                if (state == null || SaveSync.SwitchState == null) continue;
                SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state });
                off.Add(fsm.name);
            }
            log(off.Count > 0 ? $"satsuma remove: took off {string.Join(", ", off.ToArray())}" : $"satsuma remove: no part on the car named like '{words}'");
        }
    }
}
