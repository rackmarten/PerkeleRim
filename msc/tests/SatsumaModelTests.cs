using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaModelTests
    {
        [Test]
        public void PartsAreTheCopiesTheLooseOnesAndWhatHasARemovalFsm()
        {
            Assert.That(SatsumaModel.IsPart("radiator(xxxxx)", false), "a copy MSC switches on");
            Assert.That(SatsumaModel.IsPart("wiring_coil(xxxxx)", false), "wiring has no Removal FSM");
            Assert.That(SatsumaModel.IsPart("door left(Clone)", true), "a loose part hung on a pivot");
            Assert.That(SatsumaModel.IsPart("wheel_regula", true), "the wheels go by their Removal FSM");
        }

        [Test]
        public void TheBodyAndItsOwnObjectsAreNotParts()
        {
            Assert.That(SatsumaModel.IsPart("car body(xxxxx)", false), Is.False, "the body shell");
            Assert.That(SatsumaModel.IsPart("car body masse(xxxxx)", false), Is.False);
            Assert.That(SatsumaModel.IsPart("pivot_door_left", false), Is.False);
            Assert.That(SatsumaModel.IsPart("trigger_radiator", false), Is.False);
            Assert.That(SatsumaModel.IsPart("panel_door_left2", false), Is.False);
            Assert.That(SatsumaModel.IsPart(null, false), Is.False);
        }

        [Test]
        public void AStockBuildLeavesTheAftermarketChoicesOfAPlaceEmpty()
        {
            foreach (var t in new[] { "trigger_coilspring_rally_rl", "trigger_long_coilspring_rr", "trigger_shock_rally_fl", "trigger_bucket_seat",
                         "trigger_bucket_seat_passenger", "trigger_carburator_racing", "trigger_carburator_su", "trigger_racing",
                         "trigger_racing_muffler", "trigger_exhaust_dual_tip", "trigger_panel_subwoofer" })
                Assert.That(SatsumaModel.IsAftermarketChoice(t), t);
            foreach (var t in new[] { "trigger_coilspring_rl", "trigger_shock_fl", "trigger_seat_driver", "trigger_seat_passenger", "trigger_carburator",
                         "trigger_steel", "trigger_exhaust", "trigger_exhaust_muffler", "trigger_panel_stock", "trigger_steering_wheel",
                         "TriggerWheelFL_New", "trigger_radiator", "trigger_racing_harness" })
                Assert.That(SatsumaModel.IsAftermarketChoice(t), Is.False, t);
            Assert.That(SatsumaModel.IsAftermarketChoice(null), Is.False);
        }

        [Test]
        public void BoltsAreBoltsNotAFillerCapsThread()
        {
            Assert.That(SatsumaModel.IsBolt("BoltPM"));
            Assert.That(SatsumaModel.IsBolt("OpenCap"), Is.False);
            Assert.That(SatsumaModel.IsBolt(null), Is.False);
        }

        [Test]
        public void HalfBuiltPutsOnEachTriggerOnce()
        {
            Assert.That(SatsumaModel.HalfBuilt, Is.Unique);
            Assert.That(SatsumaModel.HalfBuilt, Has.All.StartsWith("trigger_"));
        }
    }
}
