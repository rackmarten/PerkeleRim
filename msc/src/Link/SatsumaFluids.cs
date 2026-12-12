using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerkeleRim
{
    // What "satsuma ready" (Game/SatsumaReady) fills in MSC's FSMs so the built Satsuma can run: its fluids, its
    // fuel and its battery's charge, each an FSM float on an object of MSC's (its database entry under
    // Database/, or the part on the car), and which wire ends still wait to be connected. The names and the
    // amounts are MSC's (its Data FSMs clamp oil to 3, coolant to 5.4, brake fluid to 1 a circuit, clutch fluid to
    // 0.5; the tank holds MaxCapacity, 36 L, of gasoline; the battery's database Charge, of about 130, has to be over
    // 97 for the Electrics to switch on and over 80 for the Starter to keep cranking). Unity-free, so the tests cover it.
    public static class SatsumaFluids
    {
        public struct Fill
        {
            public string Name;         // for the log
            public string Path;         // GameObject.Find path of the object with the FSM, or with OnCar its name below the car
            public bool OnCar;          // Path is the name of an object below the car (a part on it)
            public string Fsm;          // its FSM's name
            public string Variable;     // the float set
            public string MaxVariable;  // a float in the same FSM holding the most it takes, null = Amount alone
            public float Amount;        // litres (or charge) put in: without MaxVariable, or with it unreadable
        }

        // The battery: hung on the car as the loose part itself (pivot_battery), put on through trigger_battery; its
        // own bolts and the terminals' (battery_terminal_plus/minus(xxxxx), BoltCheck) want turning in.
        public const string Battery = "battery(Clone)";
        public const string BatteryTrigger = "trigger_battery";
        // The battery's own bolts and every wiring part's (Wiring/Parts: the battery cables' clamps, the starter cable's
        // nut): MSC's electrics want both battery cables bolted, its starter the starter cable (WiringStarter Bolted).
        // They only exist once wired, after "satsuma full" has turned its bolts.
        public static bool ElectricalBolt(string pathBelowCar) =>
            pathBelowCar != null && (pathBelowCar.IndexOf(Battery + "/", StringComparison.Ordinal) >= 0 || pathBelowCar.StartsWith("Wiring/Parts/", StringComparison.Ordinal));

        // MSC's Electrics FSM (ElectricsPath :: Electrics): what it checks before the key powers anything, each a
        // GameObject variable naming a database object and the bool of its Data FSM. Its starter cranks only once
        // ElectricsOK is true (its charge over 97 for that; the Starter then cranks while it stays over 80).
        public const string ElectricsPath = "CarSimulation/Car/Electrics";
        public struct ElectricsCheck
        {
            public string Object;  // the Electrics FSM's GameObject variable
            public string Bool;    // on that object's Data FSM
            public string Name;    // for the log
        }
        public static readonly ElectricsCheck[] ElectricsChecks =
        {
            new ElectricsCheck { Object = "db_Battery", Bool = "Installed", Name = "the battery in" },
            new ElectricsCheck { Object = "db_BatteryPlus", Bool = "Bolted", Name = "the plus cable bolted" },
            new ElectricsCheck { Object = "db_BatteryMinus", Bool = "Bolted", Name = "the minus cable bolted" },
            new ElectricsCheck { Object = "db_IgnitionWire", Bool = "Installed", Name = "the ignition wire" },
            new ElectricsCheck { Object = "db_Relay", Bool = "Installed", Name = "the relay" },
        };

        // MSC's Starter FSM (StarterPath :: Starter), its Wiring state once the key is held to start: the starter
        // cable and the battery's minus cable bolted, the ground wire and the starter in, or it doesn't crank.
        public const string StarterPath = "CarSimulation/Car/Starter";
        public static readonly ElectricsCheck[] StarterChecks =
        {
            new ElectricsCheck { Object = "db_Required5", Bool = "Bolted", Name = "the starter cable bolted" },
            new ElectricsCheck { Object = "db_Required7", Bool = "Bolted", Name = "the minus cable bolted" },
            new ElectricsCheck { Object = "db_Required8", Bool = "Installed", Name = "the ground wire" },
            new ElectricsCheck { Object = "db_Required3", Bool = "Installed", Name = "the starter" },
        };

        // The front steering rods' database entries (Data: Alignment, the toe in degrees, and Wheel, the object it
        // turns), which "satsuma ready" sets to 0 as Fleetari's ToeAdjust job does (docs/FSM_MAP.md, "Toe").
        public const string SteeringRodLeftPath = "Database/DatabaseBody/SteeringRod_FL";
        public const string SteeringRodRightPath = "Database/DatabaseBody/SteeringRod_FR";

        // "satsuma ready"'s toe line, from what each rod's Alignment was; null: that rod's wasn't found.
        public static string ToeLine(float? left, float? right) =>
            left == null && right == null ? "toe not found, left as it is" : $"toe {Toe("FL", left)}, {Toe("FR", right)}";

        static string Toe(string wheel, float? was) =>
            was == null ? wheel + " not found, left as it is" : $"{wheel} {was.Value.ToString("0.##", CultureInfo.InvariantCulture)} -> 0";

        // The checks not met, by name ("" when all are; null for one that couldn't be read, also not met).
        public static string Missing(ElectricsCheck[] checks, bool?[] values)
        {
            var missing = new List<string>();
            for (int i = 0; i < checks.Length; i++)
            {
                var v = values != null && i < values.Length ? values[i] : null;
                if (v != true) missing.Add(checks[i].Name + (v == null ? " (not read)" : ""));
            }
            return string.Join(", ", missing.ToArray());
        }
        public static string ElectricsMissing(bool?[] values) => Missing(ElectricsChecks, values);

        // Whether MSC's database has the battery in: the Electrics check on db_Battery's Installed (ElectricsChecks[0]),
        // what MSC itself reads before the key powers anything. Null when not read.
        public static bool? BatteryIn(bool?[] electrics) => electrics != null && electrics.Length > 0 ? electrics[0] : null;

        // "satsuma ready"'s closing verdict, from what MSC reads (never from where the battery object hangs: the
        // playtest's ready said "battery on the car" with the battery lying in its tray, Installed false, and the dash
        // stayed dark). "" when MSC's electrics and starter have everything they check; else a line that starts with
        // FAILED and names what MSC misses.
        public static string ReadyVerdict(bool?[] electrics, bool?[] starter)
        {
            var problems = new List<string>();
            var battery = BatteryIn(electrics);
            if (battery != true) problems.Add(battery == null ? "MSC's battery entry not read" : "MSC says the battery isn't in");
            if (electrics == null) problems.Add("no Electrics FSM");
            else
            {
                // The battery said once, above: the rest of what the Electrics checks.
                var rest = new ElectricsCheck[ElectricsChecks.Length - 1];
                var values = new bool?[rest.Length];
                System.Array.Copy(ElectricsChecks, 1, rest, 0, rest.Length);
                System.Array.Copy(electrics, 1, values, 0, System.Math.Min(values.Length, System.Math.Max(0, electrics.Length - 1)));
                var e = Missing(rest, values);
                if (e.Length > 0) problems.Add("its electrics miss " + e);
            }
            if (starter == null) problems.Add("no Starter FSM");
            else
            {
                var s = StarterMissing(starter);
                if (s.Length > 0) problems.Add("its starter misses " + s);
            }
            return problems.Count == 0 ? "" : "FAILED: " + string.Join("; ", problems.ToArray());
        }
        public static string StarterMissing(bool?[] values) => Missing(StarterChecks, values);

        // Parts of a stock car the starter save has none of, which a player buys at Teimo's: "satsuma ready" gets them
        // the way the shop does (Spawner/CreateItems :: <Spawner>, SPAWNITEM; ShelfStocker.Spawn), free, next to the car.
        public struct ShopPart
        {
            public string Spawner;  // its Spawner/CreateItems FSM
            public string Name;     // the part it makes, as its place wants it
            public int Count;       // how many a stock car takes
        }
        public static readonly ShopPart[] ShopParts =
        {
            new ShopPart { Spawner = "Sparkplug", Name = "spark plug(Clone)", Count = 4 },
            new ShopPart { Spawner = "Alternatorbelt", Name = "alternator belt(Clone)", Count = 1 },
            // The headlights' bulbs (trigger_bulb1, trigger_bulb2 on the headlights): without them MSC's beams never come on.
            new ShopPart { Spawner = "Lightbulb", Name = "light bulb(Clone)", Count = 2 },
        };

        // How many more of a shop part to get: what the car takes, less those already on it or lying loose.
        public static int ShopNeeded(ShopPart part, int onOrLoose) => Math.Max(0, part.Count - onOrLoose);

        // The carburettor's air screw (carburator(Clone)/BoltPM :: Screw, its database IdleAdjust, MSC's Mixture AirRatio):
        // each TIGHTEN takes 0.2 off, each UNTIGHTEN adds 0.2. MSC's Mixture multiplies it by the choke (capped at 22), so
        // the starter save's 20.47 ran super rich with the choke all the way in (air-fuel 12) and the engine lugged to a
        // stall on the climb; at 16 it reads about 15 cold with the choke in, 12 with it out a third.
        public const float CarburettorAir = 16f;
        public const int CarburettorTurns = 80;

        // A database tank (the Satsuma's FuelTank :: Data) keeps its level and what's in it (FluidGasoline, FluidDiesel,
        // ...): a level set from outside (a save's snapshot, the fuel the money didn't cover taken back) scales what's in it
        // with it, so the two still agree. An empty tank's new level goes in as gasoline (the Satsuma's 98). fluids: the
        // Fluid* amounts, in place; gasoline: the index of FluidGasoline in it, or -1.
        public static void ScaleFluids(float[] fluids, float from, float to, int gasoline)
        {
            if (fluids == null || fluids.Length == 0) return;
            to = Math.Max(0f, to);
            float sum = 0f;
            foreach (var f in fluids) sum += Math.Max(0f, f);
            if (from > 0f && sum > 0f)
            {
                for (int i = 0; i < fluids.Length; i++) fluids[i] = Math.Max(0f, fluids[i]) * to / sum;
                return;
            }
            for (int i = 0; i < fluids.Length; i++) fluids[i] = 0f;
            if (gasoline >= 0 && gasoline < fluids.Length) fluids[gasoline] = to;
        }

        // The turn toward CarburettorAir from air, or null within a step of it.
        public static string CarburettorTurn(float air) =>
            air > CarburettorAir + 0.1f ? "TIGHTEN" : air < CarburettorAir - 0.1f ? "UNTIGHTEN" : null;

        // The fan belt's tension: how far the alternator is swung out on its pivot (alternator(Clone)/Pivot :: HandRotate, a
        // player's scroll by hand while its bolts are out, 0.5 a turn between 0 and 8, kept in alternator(Clone) :: BoltCheck
        // Rotation). MSC's belt (AlternatorBelt/Animations :: Jumping) squeals at a volume of 7 less that and wears by
        // |7 - it| / 200 a beat, so 7 is quiet and keeps it; the starter save's alternator sits at 2. Under 4 the belt slips
        // off by hand.
        public const float BeltRotation = 7f;

        // A tyre's health (a rim's Use :: TireHealth, 0 to 100, the wheel's Condition wears it with slip): under 1 it
        // punctures. Some of the starter save's rims are saved with old tyres at about 1.1 (FR 1.09, RL 1.13),
        // so a little slip let one go flat; "satsuma ready" puts them at 100, as MSC's own tyre change does
        // (Use :: Reset), and sends the rim's Use RESETWHEEL, as taking the wheel off does: the Use checks wear only as
        // the wheel goes on, so the health alone left a flat tyre flat.
        public const float TyreHealth = 100f;

        public static readonly Fill[] Fills =
        {
            new Fill { Name = "oil", Path = "Database/DatabaseMotor/Oilpan", Fsm = "Data", Variable = "Oil", Amount = 3f },
            new Fill { Name = "coolant", Path = "Database/DatabaseMechanics/Radiator", Fsm = "Data", Variable = "Water", Amount = 5.4f },
            new Fill { Name = "brake fluid front", Path = "Database/DatabaseMechanics/BrakeMasterCylinder", Fsm = "Data", Variable = "BrakeFluidF", Amount = 1f },
            new Fill { Name = "brake fluid rear", Path = "Database/DatabaseMechanics/BrakeMasterCylinder", Fsm = "Data", Variable = "BrakeFluidR", Amount = 1f },
            new Fill { Name = "clutch fluid", Path = "Database/DatabaseMechanics/ClutchMasterCylinder", Fsm = "Data", Variable = "ClutchFluid", Amount = 0.5f },
            new Fill { Name = "fuel", Path = SatsumaModel.TankPath, Fsm = "Data", Variable = "FuelLevel", MaxVariable = "MaxCapacity", Amount = 36f },
            new Fill { Name = "gasoline in it", Path = SatsumaModel.TankPath, Fsm = "Data", Variable = "FluidGasoline", MaxVariable = "MaxCapacity", Amount = 36f },
            new Fill { Name = "battery", Path = Battery, OnCar = true, Fsm = "Use", Variable = "Charge", MaxVariable = "ChargeMax", Amount = 125f },
            new Fill { Name = "battery in the database", Path = "Database/PartsStatus/Battery", Fsm = "Data", Variable = "Charge", Amount = 125f },
        };

        // What goes in: the most it takes when that's known and sane, else the fill's own amount.
        public static float Amount(Fill f, float max) =>
            !float.IsNaN(max) && !float.IsInfinity(max) && max > 0f ? max : f.Amount;

        // A wiring trigger's Assemble FSM still waiting for its wire (State 1: MSC's wiring tool not within 10 cm;
        // Assemble: there, waiting for the use key), not yet connecting. "satsuma ready" sends it to Finish assembly,
        // which marks the wire installed in MSC's database, shows it and switches both its ends off.
        public const string WireDone = "Finish assembly";
        public static bool WireOpen(string activeState) => activeState != "Sound" && activeState != WireDone;

        // Whether a part's name has every one of the words (lower case), as "satsuma remove battery" picks it.
        public static bool NameHas(string name, string[] words)
        {
            if (string.IsNullOrEmpty(name) || words == null || words.Length == 0) return false;
            var lower = name.ToLowerInvariant();
            foreach (var w in words)
                if (lower.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }
    }
}
