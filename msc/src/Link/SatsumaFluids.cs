using System;

namespace PerkeleRim
{
    // What "satsuma ready" (Game/SatsumaReady) fills in MSC's FSMs so the built Satsuma can run: its fluids, its
    // fuel and its battery's charge, each an FSM float on an object of MSC's (its database entry under
    // Database/, or the part), and which wire ends still wait to be connected. Unity-free, so the tests cover it.
    public static class SatsumaFluids
    {
        public struct Fill
        {
            public string Name;         // for the log
            public string Path;         // GameObject.Find path of the object with the FSM
            public string Fsm;          // its FSM's name
            public string Variable;     // the float set
            public string MaxVariable;  // a float in the same FSM holding the most it takes, null = Amount alone
            public float Amount;        // litres (or charge) put in: without MaxVariable, or with it unreadable
        }

        public static readonly Fill[] Fills =
        {
            new Fill { Name = "oil", Path = "Database/DatabaseMotor/Oilpan", Fsm = "Data", Variable = "Oil", Amount = 3f },
            new Fill { Name = "coolant", Path = "Database/DatabaseMechanics/Radiator", Fsm = "Data", Variable = "Water", Amount = 5f },
            new Fill { Name = "brake fluid front", Path = "Database/DatabaseMechanics/BrakeMasterCylinder", Fsm = "Data", Variable = "BrakeFluidF", Amount = 1f },
            new Fill { Name = "brake fluid rear", Path = "Database/DatabaseMechanics/BrakeMasterCylinder", Fsm = "Data", Variable = "BrakeFluidR", Amount = 1f },
            new Fill { Name = "clutch fluid", Path = "Database/DatabaseMechanics/ClutchMasterCylinder", Fsm = "Data", Variable = "ClutchFluid", Amount = 0.5f },
            new Fill { Name = "fuel", Path = SatsumaModel.TankPath, Fsm = "Data", Variable = "FuelLevel", MaxVariable = "MaxCapacity", Amount = 36f },
        };

        // What goes in: the most it takes when that's known and sane, else the fill's own amount.
        public static float Amount(Fill f, float max) =>
            !float.IsNaN(max) && !float.IsInfinity(max) && max > 0f ? max : f.Amount;

        // A wiring trigger's Assemble FSM still waiting for its wire: not yet assembling or assembled.
        public static bool WireOpen(string activeState) =>
            activeState != "Assemble" && activeState != "Sound" && activeState != "Finish assembly";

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
