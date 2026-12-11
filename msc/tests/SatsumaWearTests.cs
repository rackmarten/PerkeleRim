using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaWearTests
    {
        [Test]
        public void OnWithoutAMenu()
        {
            Assert.That(SatsumaWear.Enabled, Is.True);
        }

        [Test]
        public void LooksTheCarOverEveryFewSecondsNotEveryFrame()
        {
            Assert.That(SatsumaWear.Interval, Is.InRange(1f, 5f));
            Assert.That(SatsumaWear.RimScan, Is.GreaterThan(SatsumaWear.Interval));
        }

        [Test]
        public void AWornTyreIsPutBackOnceUnderTheFloor()
        {
            Assert.That(SatsumaWear.TyreWorn(1, 0f), Is.True);
            Assert.That(SatsumaWear.TyreWorn(1, 50f), Is.True);
            Assert.That(SatsumaWear.TyreWorn(3, 98.9f), Is.True);
            // a drive's little wear waits for the floor, so it isn't logged every look
            Assert.That(SatsumaWear.TyreWorn(1, 99.5f), Is.False);
            Assert.That(SatsumaWear.TyreWorn(1, 100f), Is.False);
        }

        [Test]
        public void ABareRimHasNoTyreToMend()
        {
            Assert.That(SatsumaWear.TyreWorn(SatsumaWear.BareRim, 0f), Is.False);
        }

        [Test]
        public void RimsOnTheCarAndLooseStockOnes()
        {
            Assert.That(SatsumaWear.RimKept(true, "wheel_octo2"), Is.True);
            Assert.That(SatsumaWear.RimKept(true, "wheel_regula"), Is.True);
            Assert.That(SatsumaWear.RimKept(false, "wheel_regula"), Is.True);
            Assert.That(SatsumaWear.RimKept(false, "wheel_octo2"), Is.False);  // still in the shop's box
        }

        [Test]
        public void FlatUnderOneAsMscHasIt()
        {
            Assert.That(SatsumaWear.Flat(0f), Is.True);
            Assert.That(SatsumaWear.Flat(0.99f), Is.True);
            Assert.That(SatsumaWear.Flat(1f), Is.False);
            Assert.That(SatsumaWear.Flat(50f), Is.False);
        }

        [Test]
        public void ToeIsPutBackOnlyWhenOff()
        {
            Assert.That(SatsumaWear.ToeOff(0f), Is.False);
            Assert.That(SatsumaWear.ToeOff(0.01f), Is.False);
            Assert.That(SatsumaWear.ToeOff(3f), Is.True);
            Assert.That(SatsumaWear.ToeOff(-1.5f), Is.True);
        }

        [Test]
        public void DamageIsLookedForInTheCarsDatabase()
        {
            Assert.That(SatsumaWear.DatabaseSections, Is.EquivalentTo(new[] { "DatabaseBody", "DatabaseMotor", "DatabaseMechanics" }));
            Assert.That(SatsumaWear.DataFsm, Is.EqualTo("Data"));
            Assert.That(SatsumaWear.Repair, Is.EqualTo("REPAIR"));
        }

        [Test]
        public void LinesSayWhatChanged()
        {
            Assert.That(SatsumaWear.TyreLine("FR", 0f, true), Is.EqualTo("satsuma upkeep: FR tyre 0 -> 100, flat cleared"));
            Assert.That(SatsumaWear.TyreLine("wheel_regula", 97.456f, false), Is.EqualTo("satsuma upkeep: wheel_regula tyre 97.46 -> 100"));
            Assert.That(SatsumaWear.ToeLine("FL", 3f), Is.EqualTo("satsuma upkeep: FL toe 3 -> 0"));
            Assert.That(SatsumaWear.DamageLine("Headgasket"), Is.EqualTo("satsuma upkeep: Headgasket damage cleared"));
            Assert.That(SatsumaWear.RefitLine("RR"), Is.EqualTo("satsuma upkeep: RR still flat, tyre changed"));
        }
    }
}
