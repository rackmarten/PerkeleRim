using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Tyres as new, for "satsuma ready" (the car's own) and the Workshop's "Fix the tyres" (every rim in the scene, loose
    // ones too). A rim's Use :: TireHealth goes to SatsumaFluids.TyreHealth: the starter save's old tyres are a breath from
    // puncturing. Then a rim on its corner is sent RESETWHEEL (a global event of its FSM), which runs its corner's state
    // and Check wear again, now not flat: the health alone left a flat tyre flat, since the rim's Use checks wear only as
    // the wheel goes on and its Flat state (health under 1) had put the tyre flat for good.
    public static class Tyres
    {
        const string Health = "TireHealth";
        const string Reset = "RESETWHEEL";

        // The rims among fsms (car: the Satsuma, or null), and a line for each: where, its health before and whether it
        // was sent the event.
        public static List<string> Fix(IEnumerable<PlayMakerFSM> fsms, Transform car)
        {
            var said = new List<string>();
            foreach (var f in fsms)
            {
                if (f.FsmName != "Use") continue;
                var health = f.FsmVariables.FindFsmFloat(Health);
                if (health == null) continue;
                var corner = f.FsmVariables.FindFsmString("Corner");
                // On its corner: hung under the car's wheel pivot (pivot_wheel_standard or _offset, where its Assembly puts
                // it) with no body of its own. A rim lying loose keeps the Corner it last had, and never gets the event.
                bool fitted = corner != null && corner.Value.Length > 0 && car != null && OnWheelPivot(f.transform, car);
                var wheel = f.FsmVariables.FindFsmGameObject("WheelCurrent");
                var condition = wheel != null && wheel.Value != null ? Condition(wheel.Value.transform) : null;
                string was = $"{(fitted ? corner.Value : f.name)} {health.Value:0.##} -> {SatsumaFluids.TyreHealth:0}" +
                    $" (Use {f.ActiveStateName}, Condition {(condition != null ? condition.ActiveStateName : "not found")}";
                health.Value = SatsumaFluids.TyreHealth;
                bool resets = false;
                foreach (var t in f.FsmGlobalTransitions ?? new FsmTransition[0])
                    if (t.EventName == Reset) { resets = true; break; }
                if (fitted && resets) f.SendEvent(Reset);
                said.Add(was + (!fitted ? ", not on its corner, no event)" : resets ? $", {Reset} sent)" : $", its Use has no {Reset})"));
            }
            return said;
        }

        static bool OnWheelPivot(Transform rim, Transform car)
        {
            if (!rim.IsChildOf(car) || rim.GetComponent<Rigidbody>() != null) return false;
            for (var t = rim.parent; t != null && t != car; t = t.parent)
                if (t.name.StartsWith("pivot_wheel", StringComparison.Ordinal)) return true;
            return false;
        }

        // A wheel's own FSM: its flat tyre's grip and sound (State 1 when the tyre holds air).
        static PlayMakerFSM Condition(Transform wheel)
        {
            foreach (var f in wheel.GetComponents<PlayMakerFSM>())
                if (f.FsmName == "Condition") return f;
            return null;
        }
    }
}
