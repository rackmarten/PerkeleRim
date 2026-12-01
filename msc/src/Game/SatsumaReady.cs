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
    // whether it starts, from its parts, wiring, fluids and fuel. Also "satsuma remove <words>": the parts on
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

        // build: the steps that put the parts on (SatsumaParts.AssembleAll), then the rest here.
        public IEnumerator Ready(Func<Transform> car, IEnumerator build)
        {
            while (build.MoveNext()) yield return build.Current;
            var root = car();
            if (root == null) { log("satsuma ready: not found"); yield break; }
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
