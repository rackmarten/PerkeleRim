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
    // fuel filled and the battery charged in MSC's own FSM floats (SatsumaFluids has which). MSC still decides
    // whether it starts, from its parts, wiring, fluids and fuel. The battery goes on first if the build left it off
    // (MSC's own Assembly, as "fit trigger_battery" does), its bolts and the terminals' turned in by MSC's TIGHTEN.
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
            while (build.MoveNext()) yield return build.Current;
            var root = car();
            if (root == null) { log("satsuma ready: not found"); yield break; }
            if (Below(root, SatsumaFluids.Battery) == null)
            {
                var steps = fit(new[] { SatsumaFluids.BatteryTrigger });
                while (steps.MoveNext()) yield return steps.Current;
                for (int i = 0; i < 30; i++) yield return null;  // a part counts as on once it stayed hung
            }
            var battery = Below(root, SatsumaFluids.Battery);
            var bolts = new List<PlayMakerFSM>();
            foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(false))
                if (fsm.FsmName == "Screw" && fsm.name == "BoltPM" && SatsumaFluids.BatteryBolt(Path(fsm.transform, root))) bolts.Add(fsm);
            for (int turn = 0; turn < 8 && bolts.Count > 0; turn++)
            {
                foreach (var b in bolts) if (b != null) b.SendEvent("TIGHTEN");
                yield return new WaitForSeconds(0.35f);
            }
            log($"satsuma ready: battery {(battery != null ? "on the car" : "not on the car (none loose at home or on the island?)")}, {bolts.Count} of its and its terminals' bolts turned in");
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
            Fill(root);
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
