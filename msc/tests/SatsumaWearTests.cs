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
            Assert.That(SatsumaWear.DamageLine("Block"), Is.EqualTo("satsuma upkeep: Block damage cleared"));
            Assert.That(SatsumaWear.DamageLine("Headgasket", 12.345f), Is.EqualTo("satsuma upkeep: Headgasket damage cleared, wear 12.35 -> 100"));
            Assert.That(SatsumaWear.GiveUpLine("Headgasket"), Is.EqualTo("satsuma upkeep: Headgasket damaged again straight after mending, left for 5 min"));
        }

        static readonly string[] WearFloats = { "Wear", "WearAlternator", "WearClutch", "WearCrankshaft", "WearHeadgasket", "WearPiston1", "WearRockershaft", "WearWaterpump" };

        [Test]
        public void AnEnginePartsWearIsFoundByItsDatabaseName()
        {
            Assert.That(SatsumaWear.WearVariable("Headgasket", WearFloats), Is.EqualTo("WearHeadgasket"));
            Assert.That(SatsumaWear.WearVariable("Piston1", WearFloats), Is.EqualTo("WearPiston1"));
            Assert.That(SatsumaWear.WearVariable("RockerShaft", WearFloats), Is.EqualTo("WearRockershaft"));
            Assert.That(SatsumaWear.WearVariable("ClutchPlate", WearFloats), Is.EqualTo("WearClutch"));
        }

        [Test]
        public void APartThatDoesntWearHasNoWearFloat()
        {
            Assert.That(SatsumaWear.WearVariable("Radiator", WearFloats), Is.Null);
            Assert.That(SatsumaWear.WearVariable("Block", WearFloats), Is.Null);
            Assert.That(SatsumaWear.WearVariable("", WearFloats), Is.Null);  // not the bare "Wear"
            Assert.That(SatsumaWear.WearVariable("Headgasket", new string[0]), Is.Null);
        }

        [Test]
        public void AnUndamagedPartIsLeftAlone()
        {
            var m = new SatsumaWear.Mend();
            Assert.That(SatsumaWear.OnLook(m, false, 100f), Is.EqualTo(SatsumaWear.MendStep.Leave));
        }

        [Test]
        public void ADamagedPartIsMendedAndLoggedOnce()
        {
            var m = new SatsumaWear.Mend();
            Assert.That(SatsumaWear.OnLook(m, true, 100f), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
            Assert.That(SatsumaWear.OnLook(m, false, 102f), Is.EqualTo(SatsumaWear.MendStep.Leave));
            // damaged again in a crash later: mended, but not logged again within the minute
            Assert.That(SatsumaWear.OnLook(m, true, 130f), Is.EqualTo(SatsumaWear.MendStep.Mend));
            Assert.That(SatsumaWear.OnLook(m, true, 200f), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
        }

        [Test]
        public void APartDamagedAgainStraightAwayIsLeftForAWhile()
        {
            var m = new SatsumaWear.Mend();
            Assert.That(SatsumaWear.OnLook(m, true, 100f), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
            Assert.That(SatsumaWear.OnLook(m, true, 102f), Is.EqualTo(SatsumaWear.MendStep.Mend));  // once more
            Assert.That(SatsumaWear.OnLook(m, true, 104f), Is.EqualTo(SatsumaWear.MendStep.GiveUp));
            // left damaged, quietly, for HoldOff
            for (float t = 106f; t < 104f + SatsumaWear.HoldOff; t += SatsumaWear.Interval)
                Assert.That(SatsumaWear.OnLook(m, true, t), Is.EqualTo(SatsumaWear.MendStep.Leave));
            // then tried again
            Assert.That(SatsumaWear.OnLook(m, true, 104f + SatsumaWear.HoldOff), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
        }

        [Test]
        public void APartDamagedNowAndThenIsAlwaysMended()
        {
            var m = new SatsumaWear.Mend();
            for (float t = 0f; t < 1000f; t += SatsumaWear.BackSoon + 1f)
                Assert.That(SatsumaWear.OnLook(m, true, t), Is.Not.EqualTo(SatsumaWear.MendStep.GiveUp));
        }
    }
}
