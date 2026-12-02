using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // Whether an MSC vehicle's engine runs, for VehicleState's flags (v62): its UnityCar Drivetrain, which MSC's
    // Starter FSM switches on as the engine catches (Start engine) and whose revs fall to 0 when it stalls, and
    // that FSM's Starting bool, true while the key is held in its start position (the starter turning). MSC's
    // engines idle at 700 to 1000 rpm; the van caught at 1537. Drivetrain.startEngine is never set by MSC.
    // Unity-free, so the tests cover it.
    public static class EngineState
    {
        // Revs from which an engine with its drivetrain on counts as running.
        public const float RunningRpm = 300f;

        public static uint Flags(float rpm, bool drivetrainOn, bool starting)
        {
            if (drivetrainOn && rpm >= RunningRpm) return Wire.VehicleEngine;
            return starting ? Wire.VehicleCranking : 0u;
        }
    }
}
