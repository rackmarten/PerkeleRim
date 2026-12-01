using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaFluidsTests
    {
        [Test]
        public void AFillTakesTheMostItHoldsWhenKnown()
        {
            var fuel = System.Array.Find(SatsumaFluids.Fills, f => f.Name == "fuel");
            Assert.That(SatsumaFluids.Amount(fuel, 36f), Is.EqualTo(36f));
            Assert.That(SatsumaFluids.Amount(fuel, float.NaN), Is.EqualTo(fuel.Amount), "no MaxCapacity read");
            Assert.That(SatsumaFluids.Amount(fuel, 0f), Is.EqualTo(fuel.Amount), "a capacity of nothing isn't believed");
        }

        [Test]
        public void EveryFillNamesWhereItGoes()
        {
            foreach (var f in SatsumaFluids.Fills)
            {
                Assert.That(f.Path, Is.Not.Empty, f.Name);
                Assert.That(f.Fsm, Is.Not.Empty, f.Name);
                Assert.That(f.Variable, Is.Not.Empty, f.Name);
                Assert.That(f.Amount, Is.GreaterThan(0f), f.Name);
            }
        }

        [Test]
        public void AWireEndIsOpenUntilItAssembles()
        {
            Assert.That(SatsumaFluids.WireOpen("State 1"));
            Assert.That(SatsumaFluids.WireOpen("Init"));
            Assert.That(SatsumaFluids.WireOpen("Assemble"), "the tool there, waiting for the use key");
            Assert.That(SatsumaFluids.WireOpen("Sound"), Is.False);
            Assert.That(SatsumaFluids.WireOpen("Finish assembly"), Is.False);
        }

        [Test]
        public void TheBatterysBoltsAreItsOwnAndTheTerminals()
        {
            Assert.That(SatsumaFluids.BatteryBolt("MiscParts/pivot_battery/battery(Clone)/Bolts/BoltPM"));
            Assert.That(SatsumaFluids.BatteryBolt("Wiring/battery_terminal_plus(xxxxx)/Bolts/BoltPM"));
            Assert.That(SatsumaFluids.BatteryBolt("MiscParts/radiator(xxxxx)/Bolts/BoltPM"), Is.False);
        }

        [Test]
        public void RemovePicksPartsWithEveryWord()
        {
            Assert.That(SatsumaFluids.NameHas("battery(Clone)", new[] { "battery" }));
            Assert.That(SatsumaFluids.NameHas("door left(Clone)", new[] { "door", "left" }));
            Assert.That(SatsumaFluids.NameHas("door right(Clone)", new[] { "door", "left" }), Is.False);
            Assert.That(SatsumaFluids.NameHas("battery(Clone)", new string[0]), Is.False, "no words take nothing off");
        }
    }
}
