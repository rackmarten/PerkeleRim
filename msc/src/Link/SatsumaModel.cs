using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // What makes up the Satsuma for Skyrim (Game/SatsumaParts): MSC's car is a body with parts on it,
    // and each part that is on is drawn from a model of its own (PartSet), so a part going on or
    // coming off changes only that part. Unity-free, so the tests cover it.
    //
    // MSC puts a part on in one of two ways (its triggers' Assembly FSMs, docs/FSM_MAP.md): most parts
    // have a copy under the car named "<part>(xxxxx)" that it switches on (the loose "<part>(Clone)" is
    // destroyed), and the rest (doors, fenders, the hood, wheels) are the loose part itself hung under
    // one of the car's pivots. Either way the part has a Removal FSM for taking it off, or that name.
    public static class SatsumaModel
    {
        public const string ObjectName = "SATSUMA(557kg, 248)";
        public const string Name = "Satsuma";  // its body's model and PlayerCurrentVehicle
        // Its fuel tank is a part: the level is in MSC's database, this object's Data FSM (FuelLevel).
        public const string TankPath = "Database/DatabaseMechanics/FuelTank";

        // The body shell itself (and its mass) is a copy like the parts' but always there: the body.
        static readonly string[] Body = { "car body(xxxxx)", "car body masse(xxxxx)" };

        // Whether an object below the car is a part of it (on or not): named like one, or with a
        // Removal FSM (the wheels are "wheel_regula").
        public static bool IsPart(string name, bool hasRemoval)
        {
            if (name == null) return false;
            foreach (var b in Body)
                if (name == b) return false;
            return hasRemoval || name.EndsWith("(xxxxx)") || name.EndsWith("(Clone)");
        }

        // Whether an object below one of the car's parts, not a part itself, is a moving piece of that
        // part: something MSC moves on its own inside the part, so it is drawn as an entry of its own
        // (PartSet, AttachedPart.parent) and moves in Skyrim too. What the player opens, folds or turns
        // (a Use or Knob FSM on it: a seat's back `seattop`, the glovebox lid, a door's opener), and a
        // bolt: a Screw FSM turns it in and out by moving its mesh (`<part>/Bolts/BoltPM/bolt1`), so the
        // mesh is the piece, the meshed object with the Screw FSM or right below it (a filler cap's
        // thread too). One with nothing drawn below it (a handle's trigger) draws nothing.
        public static bool IsPiece(IEnumerable<string> fsmNames, IEnumerable<string> parentFsmNames, bool hasMesh)
        {
            if (Has(fsmNames, "Use") || Has(fsmNames, "Knob")) return true;
            return hasMesh && (Has(fsmNames, "Screw") || Has(parentFsmNames, "Screw"));
        }

        // Most of what MSC moves inside a part has no such FSM of its own: a gauge's needle (`Gauges/Speedometer/needle_large`),
        // a dashboard knob's mesh turned or pulled by the knob's trigger (`Knobs/KnobLights/knob`), the handbrake
        // lever's mesh below its Use FSM. So an object below a part that is seen moving relative to its parent (its local
        // pose changed since it was first seen) becomes a piece from then on (Game/SatsumaParts watches them).
        public const float MoveMeters = 0.002f;
        public const float TurnDegrees = 0.5f;

        // Whether a local pose (position, rotation) has moved from the one first seen, past the bits a pose never set
        // again keeps (an unmoved one compares equal).
        public static bool Moved(Vec3 restPosition, Quat restRotation, Vec3 position, Quat rotation)
        {
            float dx = position.x - restPosition.x, dy = position.y - restPosition.y, dz = position.z - restPosition.z;
            if (dx * dx + dy * dy + dz * dz > MoveMeters * MoveMeters) return true;
            double dot = Math.Abs((double)restRotation.x * rotation.x + (double)restRotation.y * rotation.y +
                (double)restRotation.z * rotation.z + (double)restRotation.w * rotation.w);
            double degrees = 2.0 * Math.Acos(Math.Min(1.0, dot)) * 180.0 / Math.PI;
            return degrees > TurnDegrees;
        }

        static bool Has(IEnumerable<string> names, string name)
        {
            if (names == null) return false;
            foreach (var n in names)
                if (n == name) return true;
            return false;
        }

        // The part at or above t below root (the car), or null for the body's own objects.
        public static T PartOf<T>(T t, T root, Func<T, T> parent, Func<T, bool> isPart) where T : class
        {
            for (var p = t; p != null && p != root; p = parent(p))
                if (isPart(p)) return p;
            return null;
        }

        // Whose model draws t: the nearest moving piece at or above it when that is below a part (a
        // bolt's mesh, the seat's back), else the nearest part, or null for the body (bolts on the body
        // itself are the body's: its own model moves each of its objects).
        public static T Owner<T>(T t, T root, Func<T, T> parent, Func<T, bool> isPart, Func<T, bool> isPiece) where T : class
        {
            T piece = null;
            for (var p = t; p != null && p != root; p = parent(p))
            {
                if (isPart(p)) return piece ?? p;
                if (piece == null && isPiece(p)) piece = p;
            }
            return null;
        }

        // The triggers the spike command "satsuma half" puts parts on through, as a player would: the
        // body panels, the front seats, the dashboard and the radiator (half a car, seen from outside).
        public static readonly string[] HalfBuilt =
        {
            "trigger_door_left", "trigger_door_right", "trigger_fender_left", "trigger_fender_right", "trigger_hood",
            "trigger_bootlid", "trigger_bumper_front", "trigger_bumper_rear", "trigger_grille", "trigger_seat_driver",
            "trigger_seat_passenger", "trigger_dashboard", "trigger_radiator",
        };

        // The aftermarket choices for a place that has a stock part of its own, by the trigger's name: rally and long
        // coil springs, rally shocks, bucket seats, the racing and twin carburettors, racing headers, exhaust and
        // muffler, the dual tip, the subwoofer panel (the racing harness is an extra, IsExtra). "satsuma full" builds a
        // stock car, so it
        // leaves these places to their stock trigger (trigger_coilspring_rl, trigger_seat_driver, trigger_carburator,
        // trigger_steel, ...). A trigger taking one of two parts takes the stock one through its HandChild (the
        // radiator: the other is HandChild2; the gear stick's HandChild1, the GT console its HandChild2).
        static readonly string[] AftermarketWords = { "_rally", "long_coilspring", "bucket_seat", "racing", "carburator_su", "dual_tip", "panel_subwoofer" };

        public static bool IsAftermarketChoice(string trigger)
        {
            if (trigger == null || trigger.IndexOf("harness", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return HasWord(trigger, AftermarketWords);
        }

        // The aftermarket extras, places with no stock part of their own, by the trigger's name: the xmas lights, seat,
        // wheel and dash covers, the amplifier and subwoofers, the racing harness, the extinguisher and n2o, window
        // wrap and grille, spoilers, fender flares, side skirts, the turbo, the extra gauges and the radar buster.
        // "satsuma full" builds a stock car, so they stay where they lie (the bay's shelves) even when the player has them.
        static readonly string[] ExtraWords =
        {
            "xmas_lights", "seat_cover", "wheel_cover", "dash_cover", "amplifier", "subwoofer", "harness", "extinguisher",
            "n2o", "black_wrap", "window_grille", "spoiler", "flare_", "sideskirt", "turbo", "tachometer", "extra_gauges",
            "fuel_mix_gauge", "radar_buster",
        };

        public static bool IsExtra(string trigger) => trigger != null && HasWord(trigger, ExtraWords);

        // A place "satsuma full" (a stock build) leaves empty, and doesn't take a half mounted part off.
        public static bool NotStock(string trigger) => IsAftermarketChoice(trigger) || IsExtra(trigger);

        static bool HasWord(string s, string[] words)
        {
            foreach (var w in words)
                if (s.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Whether a Screw FSM's object is a bolt (BoltPM, a wheel's nut), not a filler cap's thread (OpenCap).
        public static bool IsBolt(string name) => name != null && name.IndexOf("bolt", System.StringComparison.OrdinalIgnoreCase) >= 0;

        // Whether an FSM on an object named so is a bolt's own Screw: the one that moves the bolt's mesh in and out (a wheel's
        // nut too), not a filler cap's thread (OpenCap).
        public static bool IsBoltScrew(string fsmName, string objectName) => fsmName == "Screw" && IsBolt(objectName);

        // Whether a Screw FSM's object is turned in like a bolt when a car is built: a bolt, a spark plug or the oil
        // filter (their Screw takes MSC's TIGHTEN the same way). A plug left at 0 misfires half the time (MSC's
        // Cylinders: a plug's Tightness under 8), and the built engine, on two cylinders, stalled pulling away.
        public static bool IsTightened(string name) => IsBolt(name) || name == "spark plug(Clone)" || name == "oil filter(Clone)";
    }
}
