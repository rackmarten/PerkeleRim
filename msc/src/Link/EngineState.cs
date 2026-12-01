using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // Whether an MSC vehicle's engine runs, for VehicleState's flags (v62), from its UnityCar Drivetrain:
    // its starter turning the engine (startEngine, which MSC's Starter FSMs set while cranking) and the
    // engine's revs. A stalled or never started engine sits at 0 rpm; MSC's engines idle at 700 to 900.
    // Unity-free, so the tests cover it.
    public static class EngineState
    {
        // Revs from which an engine the starter has let go of counts as running.
        public const float RunningRpm = 300f;

        public static uint Flags(float rpm, bool starting)
        {
            if (starting) return Wire.VehicleCranking;
            return rpm >= RunningRpm ? Wire.VehicleEngine : 0u;
        }
    }
}
