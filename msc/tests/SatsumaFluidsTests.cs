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
        public void TheElectricalBoltsAreTheBatterysAndEveryWiringPartsOwn()
        {
            Assert.That(SatsumaFluids.ElectricalBolt("MiscParts/pivot_battery/battery(Clone)/Bolts/BoltPM"));
            Assert.That(SatsumaFluids.ElectricalBolt("Wiring/Parts/battery_terminal_plus(xxxxx)/Bolts/BoltPM"));
            Assert.That(SatsumaFluids.ElectricalBolt("Wiring/Parts/wiring_starter(xxxxx)/BoltPM"), "the starter cable's nut: the starter wants WiringStarter bolted");
            Assert.That(SatsumaFluids.ElectricalBolt("MiscParts/radiator(xxxxx)/Bolts/BoltPM"), Is.False);
            Assert.That(SatsumaFluids.ElectricalBolt("Wiring/Triggers/StarterBattery/BoltPM"), Is.False, "a wire end's trigger isn't a part");
        }

        [Test]
        public void RemovePicksPartsWithEveryWord()
        {
            Assert.That(SatsumaFluids.NameHas("battery(Clone)", new[] { "battery" }));
            Assert.That(SatsumaFluids.NameHas("door left(Clone)", new[] { "door", "left" }));
            Assert.That(SatsumaFluids.NameHas("door right(Clone)", new[] { "door", "left" }), Is.False);
            Assert.That(SatsumaFluids.NameHas("battery(Clone)", new string[0]), Is.False, "no words take nothing off");
        }
    

        [Test]
        public void ElectricsWantTheBatteryInAndBothCablesBolted()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var c in SatsumaFluids.ElectricsChecks) names.Add(c.Object + ":" + c.Bool);
            Assert.That(names, Is.EqualTo(new[] { "db_Battery:Installed", "db_BatteryPlus:Bolted", "db_BatteryMinus:Bolted", "db_IgnitionWire:Installed", "db_Relay:Installed" }),
                "as MSC's Electrics FSM reads them in its Wiring state");
        }

        [Test]
        public void ElectricsMissingNamesWhatIsntMet()
        {
            Assert.That(SatsumaFluids.ElectricsMissing(new bool?[] { true, true, true, true, true }), Is.Empty);
            Assert.That(SatsumaFluids.ElectricsMissing(new bool?[] { false, true, true, true, true }), Is.EqualTo("the battery in"),
                "the first in-game try: the battery forced on before its plus cable, so MSC never counted it in");
            Assert.That(SatsumaFluids.ElectricsMissing(new bool?[] { true, false, false, true, true }), Is.EqualTo("the plus cable bolted, the minus cable bolted"));
            Assert.That(SatsumaFluids.ElectricsMissing(new bool?[] { true, true, true, null, true }), Is.EqualTo("the ignition wire (not read)"));
            Assert.That(SatsumaFluids.ElectricsMissing(null), Does.StartWith("the battery in (not read)"));
        }

        [Test]
        public void ReadyGetsWhatTheStarterSaveLacksFromTheShop()
        {
            Assert.That(System.Array.ConvertAll(SatsumaFluids.ShopParts, p => p.Spawner + " x" + p.Count), Is.EqualTo(new[] { "Sparkplug x4", "Alternatorbelt x1", "Lightbulb x2" }));
            var plugs = SatsumaFluids.ShopParts[0];
            Assert.That(SatsumaFluids.ShopNeeded(plugs, 0), Is.EqualTo(4));
            Assert.That(SatsumaFluids.ShopNeeded(plugs, 3), Is.EqualTo(1));
            Assert.That(SatsumaFluids.ShopNeeded(plugs, 6), Is.EqualTo(0), "more than enough already: nothing bought");
        }

        [Test]
        public void ALevelSetFromOutsideScalesWhatsInTheTank()
        {
            var fluids = new[] { 0f, 0f, 36f, 0f, 0f };  // coolant, diesel, gasoline, oil, urine
            SatsumaFluids.ScaleFluids(fluids, 36f, 18f, 2);
            Assert.That(fluids[2], Is.EqualTo(18f), "half the level, half the gasoline (the fuel the money didn't cover taken back)");
            fluids = new[] { 0f, 10f, 30f, 0f, 0f };
            SatsumaFluids.ScaleFluids(fluids, 40f, 20f, 2);
            Assert.That(fluids, Is.EqualTo(new[] { 0f, 5f, 15f, 0f, 0f }), "a mix keeps its share");
            fluids = new[] { 0f, 0f, 0f, 0f, 0f };
            SatsumaFluids.ScaleFluids(fluids, 0f, 30f, 2);
            Assert.That(fluids[2], Is.EqualTo(30f), "an empty tank given a level (a save's snapshot): gasoline, not a tank of nothing");
            fluids = new[] { 0f, 0f, 36f, 0f, 0f };
            SatsumaFluids.ScaleFluids(fluids, 36f, 0f, 2);
            Assert.That(fluids[2], Is.EqualTo(0f));
        }

        [Test]
        public void TheAlternatorSwingsOutToWhereTheBeltIsQuiet()
        {
            // MSC's belt squeals at a volume of 7 less the alternator's Rotation, which a player can set from 0 to 8 by 0.5.
            Assert.That(SatsumaFluids.BeltRotation, Is.EqualTo(7f));
            Assert.That(SatsumaFluids.BeltRotation, Is.GreaterThanOrEqualTo(4f), "under 4 the belt comes off by hand");
        }

        [Test]
        public void TheCarburettorsAirScrewTurnsTowardSixteen()
        {
            Assert.That(SatsumaFluids.CarburettorTurn(20.47f), Is.EqualTo("TIGHTEN"), "the starter save's: super rich");
            Assert.That(SatsumaFluids.CarburettorTurn(12f), Is.EqualTo("UNTIGHTEN"));
            Assert.That(SatsumaFluids.CarburettorTurn(16.05f), Is.Null, "within a step (0.2) of it");
            Assert.That((20.47f - SatsumaFluids.CarburettorAir) / 0.2f, Is.LessThan(SatsumaFluids.CarburettorTurns), "enough turns from the save's");
        }

        [Test]
        public void TheToeLineSaysWhatEachWheelHad()
        {
            Assert.That(SatsumaFluids.ToeLine(-0.2580852f, 1.376666f), Is.EqualTo("toe FL -0.26 -> 0, FR 1.38 -> 0"));
            Assert.That(SatsumaFluids.ToeLine(0f, null), Is.EqualTo("toe FL 0 -> 0, FR not found, left as it is"));
            Assert.That(SatsumaFluids.ToeLine(null, null), Is.EqualTo("toe not found, left as it is"));
        }

        [Test]
        public void TheStarterWantsItsCableBoltedTheGroundAndItself()
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var c in SatsumaFluids.StarterChecks) names.Add(c.Object + ":" + c.Bool);
            Assert.That(names, Is.EqualTo(new[] { "db_Required5:Bolted", "db_Required7:Bolted", "db_Required8:Installed", "db_Required3:Installed" }),
                "as MSC's Starter FSM reads them in its Wiring state (WiringStarter, WiringBatteryMinus, WiringGround1, Starter)");
            Assert.That(SatsumaFluids.StarterMissing(new bool?[] { false, true, true, true }), Is.EqualTo("the starter cable bolted"),
                "the third in-game try: its nut never turned in");
            Assert.That(SatsumaFluids.StarterMissing(new bool?[] { true, true, true, true }), Is.Empty);
        }

        [Test]
        public void ReadyFailsLoudlyWhenMscSaysTheBatteryIsntIn()
        {
            var all = new bool?[] { true, true, true, true, true };
            var starter = new bool?[] { true, true, true, true };
            Assert.That(SatsumaFluids.BatteryIn(all), Is.True);
            Assert.That(SatsumaFluids.BatteryIn(null), Is.Null);
            Assert.That(SatsumaFluids.ReadyVerdict(all, starter), Is.Empty, "everything MSC checks: no verdict line");
            var playtest = SatsumaFluids.ReadyVerdict(new bool?[] { false, true, true, true, true }, starter);
            Assert.That(playtest, Is.EqualTo("FAILED: MSC says the battery isn't in"),
                "the playtest: the battery in its tray, Installed false, and ready said \"battery on the car\"; named once");
            Assert.That(SatsumaFluids.ReadyVerdict(new bool?[] { true, false, true, true, true }, starter), Is.EqualTo("FAILED: its electrics miss the plus cable bolted"));
            Assert.That(SatsumaFluids.ReadyVerdict(all, new bool?[] { false, true, true, true }), Is.EqualTo("FAILED: its starter misses the starter cable bolted"));
            Assert.That(SatsumaFluids.ReadyVerdict(null, null), Does.StartWith("FAILED: MSC's battery entry not read; no Electrics FSM; no Starter FSM"));
        }
    }
}
