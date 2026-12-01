using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class EngineStateTests
    {
        [Test]
        public void TheStarterTurningIsCrankingWhateverTheRevs()
        {
            Assert.That(EngineState.Flags(0f, true), Is.EqualTo(Wire.VehicleCranking));
            Assert.That(EngineState.Flags(450f, true), Is.EqualTo(Wire.VehicleCranking), "cranking past the running revs isn't running yet");
        }

        [Test]
        public void AnIdlingEngineRunsAStalledOneDoesnt()
        {
            Assert.That(EngineState.Flags(800f, false), Is.EqualTo(Wire.VehicleEngine));
            Assert.That(EngineState.Flags(EngineState.RunningRpm, false), Is.EqualTo(Wire.VehicleEngine));
            Assert.That(EngineState.Flags(120f, false), Is.EqualTo(0u), "spinning down after a stall");
            Assert.That(EngineState.Flags(0f, false), Is.EqualTo(0u));
        }
    }
}
