using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class EngineStateTests
    {
        [Test]
        public void TheKeyHeldWithoutTheEngineCatchingIsCranking()
        {
            Assert.That(EngineState.Flags(0f, false, true), Is.EqualTo(Wire.VehicleCranking));
            Assert.That(EngineState.Flags(150f, true, true), Is.EqualTo(Wire.VehicleCranking), "turning over, not yet running");
        }

        [Test]
        public void AnEngineThatCaughtRunsEvenWithTheKeyStillHeld()
        {
            Assert.That(EngineState.Flags(1537f, true, true), Is.EqualTo(Wire.VehicleEngine), "the van caught at 1537 rpm before the key was let go");
            Assert.That(EngineState.Flags(1007f, true, false), Is.EqualTo(Wire.VehicleEngine));
            Assert.That(EngineState.Flags(EngineState.RunningRpm, true, false), Is.EqualTo(Wire.VehicleEngine));
        }

        [Test]
        public void AStalledOrSwitchedOffEngineDoesntRun()
        {
            Assert.That(EngineState.Flags(120f, true, false), Is.EqualTo(0u), "spinning down after a stall");
            Assert.That(EngineState.Flags(0f, false, false), Is.EqualTo(0u));
            Assert.That(EngineState.Flags(900f, false, false), Is.EqualTo(0u), "MSC's drivetrain off: what revs it shows isn't an engine running");
        }
    }
}
