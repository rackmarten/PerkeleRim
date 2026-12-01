using System;

namespace PerkeleRim
{
    // What "satsuma ready" (Game/SatsumaReady) fills in MSC's FSMs so the built Satsuma can run: its fluids, its
    // fuel and its battery's charge, each an FSM float on an object of MSC's (its database entry under
    // Database/, or the part on the car), and which wire ends still wait to be connected. The names and the
    // amounts are MSC's (its Data FSMs clamp oil to 3, coolant to 5.4, brake fluid to 1 a circuit, clutch fluid to
    // 0.5; the tank holds MaxCapacity, 36 L, of gasoline; the Starter cranks only with the battery's database
    // Charge over 80, of about 130). Unity-free, so the tests cover it.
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
        public static bool BatteryBolt(string pathBelowCar) =>
            pathBelowCar != null && (pathBelowCar.IndexOf(Battery + "/", StringComparison.Ordinal) >= 0 || pathBelowCar.IndexOf("battery_terminal", StringComparison.Ordinal) >= 0);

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
