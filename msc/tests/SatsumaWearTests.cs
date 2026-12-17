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
            Assert.That(SatsumaWear.WearLine("Piston1", 27.394f), Is.EqualTo("satsuma upkeep: Piston1 wear 27.39 -> 100"));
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
            // then tried again, quietly: the give-up line said it
            float back = 104f + SatsumaWear.HoldOff;
            Assert.That(SatsumaWear.OnLook(m, true, back), Is.EqualTo(SatsumaWear.MendStep.Mend));
        }

        [Test]
        public void APartThatCantBeMendedLogsOneLinePerHold()
        {
            var m = new SatsumaWear.Mend();
            var steps = new System.Collections.Generic.List<SatsumaWear.MendStep>();
            for (float t = 0f; t < 3 * SatsumaWear.HoldOff + 60f; t += SatsumaWear.Interval)
            {
                // MSC damages it again straight after each mend, now and then seen undamaged for a look in between
                bool damaged = (int)(t / SatsumaWear.Interval) % 3 != 1;
                var step = SatsumaWear.OnLook(m, damaged, t);
                if (step == SatsumaWear.MendStep.MendAndLog || step == SatsumaWear.MendStep.GiveUp) steps.Add(step);
            }
            Assert.That(steps, Is.EqualTo(new[] { SatsumaWear.MendStep.MendAndLog, SatsumaWear.MendStep.GiveUp,
                SatsumaWear.MendStep.GiveUp, SatsumaWear.MendStep.GiveUp, SatsumaWear.MendStep.GiveUp }));
        }

        [Test]
        public void APartThatStaysMendedAfterAHoldIsLoggedAgainNextTime()
        {
            var m = new SatsumaWear.Mend();
            SatsumaWear.OnLook(m, true, 0f);
            SatsumaWear.OnLook(m, true, 2f);
            Assert.That(SatsumaWear.OnLook(m, true, 4f), Is.EqualTo(SatsumaWear.MendStep.GiveUp));
            float back = 4f + SatsumaWear.HoldOff;
            Assert.That(SatsumaWear.OnLook(m, true, back), Is.EqualTo(SatsumaWear.MendStep.Mend));
            Assert.That(SatsumaWear.OnLook(m, false, back + SatsumaWear.BackSoon + 2f), Is.EqualTo(SatsumaWear.MendStep.Leave));
            // broken in a crash much later: said again
            Assert.That(SatsumaWear.OnLook(m, true, back + 600f), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
        }

        [Test]
        public void AWornUndamagedPartIsToppedUp()
        {
            Assert.That(SatsumaWear.OnWear(new SatsumaWear.Mend(), false, 27.39f), Is.EqualTo(SatsumaWear.WearStep.TopUpAndLog));
            Assert.That(SatsumaWear.OnWear(new SatsumaWear.Mend(), false, 0f), Is.EqualTo(SatsumaWear.WearStep.TopUpAndLog));
            Assert.That(SatsumaWear.OnWear(new SatsumaWear.Mend(), false, 89.9f), Is.EqualTo(SatsumaWear.WearStep.TopUpAndLog));
            // well before MSC's own limits: damaged at 0, a piston quits under 10, the head gasket leaks at 8
            Assert.That(SatsumaWear.WearFloor, Is.GreaterThanOrEqualTo(50f));
        }

        [Test]
        public void APartAsGoodAsFreshIsLeftAlone()
        {
            var m = new SatsumaWear.Mend();
            Assert.That(SatsumaWear.OnWear(m, false, SatsumaWear.WearFloor), Is.EqualTo(SatsumaWear.WearStep.Leave));
            Assert.That(SatsumaWear.OnWear(m, false, 99f), Is.EqualTo(SatsumaWear.WearStep.Leave));  // as MSC clamps a load
            Assert.That(SatsumaWear.OnWear(m, false, SatsumaWear.FreshWear), Is.EqualTo(SatsumaWear.WearStep.Leave));
        }

        [Test]
        public void ADamagedPartsWearIsTheMendsBusiness()
        {
            Assert.That(SatsumaWear.OnWear(new SatsumaWear.Mend(), true, 5f), Is.EqualTo(SatsumaWear.WearStep.Leave));
        }

        [Test]
        public void APartsTopUpIsSaidOnce()
        {
            var m = new SatsumaWear.Mend();
            Assert.That(SatsumaWear.OnWear(m, false, 40f), Is.EqualTo(SatsumaWear.WearStep.TopUpAndLog));
            Assert.That(SatsumaWear.OnWear(m, false, 40f), Is.EqualTo(SatsumaWear.WearStep.TopUp));
            // its damage is still mended and said as before
            Assert.That(SatsumaWear.OnLook(m, true, 100f), Is.EqualTo(SatsumaWear.MendStep.MendAndLog));
        }

        [Test]
        public void OnlyTheGearboxHasADamageType()
        {
            Assert.That(SatsumaWear.DamageTypeVariable("Gearbox"), Is.EqualTo("GearboxDamageType"));
            Assert.That(SatsumaWear.DamageTypeVariable("Headgasket"), Is.Null);
        }

        // MechanicalWear's 13 floats as MSC has them: each is a database part's.
        static readonly string[] AllWear = { "WearAlternator", "WearClutch", "WearCrankshaft", "WearFuelpump", "WearGearbox",
            "WearHeadgasket", "WearPiston1", "WearPiston2", "WearPiston3", "WearPiston4", "WearRockershaft", "WearStarter", "WearWaterpump" };

        [Test]
        public void EveryWearFloatHasItsPart()
        {
            string[] parts = { "Alternator", "ClutchPlate", "Crankshaft", "Fuelpump", "Gearbox", "Headgasket",
                "Piston1", "Piston2", "Piston3", "Piston4", "RockerShaft", "Starter", "Waterpump" };
            var found = new System.Collections.Generic.HashSet<string>();
            foreach (var p in parts) found.Add(SatsumaWear.WearVariable(p, AllWear));
            Assert.That(found, Is.EquivalentTo(AllWear));
            Assert.That(SatsumaWear.WearVariable("Oilpan", AllWear), Is.Null);
        }

        [Test]
        public void ALooseRimsUseFsmBelongsToTheRimItSitsUnder()
        {
            Assert.That(SatsumaWear.LooseRim(new[] { "wheel_regula" }), Is.EqualTo("wheel_regula"));
            Assert.That(SatsumaWear.LooseRim(new[] { "Functions", "wheel_regula" }), Is.EqualTo("wheel_regula"));
            Assert.That(SatsumaWear.LooseRim(new[] { "Functions", "door left(Clone)" }), Is.Null);
            Assert.That(SatsumaWear.LooseRim(new string[0]), Is.Null);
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
