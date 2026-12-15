using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class WorkshopOrdersTests
    {
        [Test]
        public void AnEntryComesThroughAsSent()
        {
            var bytes = WorkshopOrders.Encode(9, Wire.WorkshopFillNeeds);
            Assert.That(bytes.Length, Is.EqualTo(WorkshopOrders.Size));
            Assert.That(bytes.Length, Is.EqualTo(System.Runtime.InteropServices.Marshal.SizeOf<Workshop>()));
            Assert.That(WorkshopOrders.Decode(bytes, bytes.Length, out var generation, out var action), Is.True);
            Assert.That(generation, Is.EqualTo(9u));
            Assert.That(action, Is.EqualTo(Wire.WorkshopFillNeeds));
            Assert.That(WorkshopOrders.Decode(bytes, bytes.Length - 1, out _, out _), Is.False);
            Assert.That(WorkshopOrders.Decode(null, 16, out _, out _), Is.False);
        }

        [Test]
        public void FillNeedsEmptiesTheSixNeedsAndLeavesDrunkennessAlone()
        {
            Assert.That(WorkshopOrders.NeedGlobals, Is.EquivalentTo(new[] { "PlayerThirst", "PlayerHunger", "PlayerStress", "PlayerUrine", "PlayerFatigue", "PlayerDirtiness" }));
            Assert.That(WorkshopOrders.NeedGood, Is.EqualTo(0f));
        }

        [Test]
        public void OnlyWithKumpoOnTheIsland()
        {
            for (uint a = Wire.WorkshopCallVan; a <= Wire.WorkshopRepairSatsuma; a++)
                Assert.That(WorkshopOrders.Refusal(a, playing: false, driving: false, building: false), Is.EqualTo(WorkshopOrders.NotPlayingLine), WorkshopOrders.Name(a));
        }

        [Test]
        public void CallsAndBuildsWaitTillHeIsOutOfTheVehicle()
        {
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopCallVan, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopCallSatsuma, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopReadySatsuma, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopFillNeeds, true, true, false), Is.Null);
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopCallVan, true, false, false), Is.Null);
        }

        [Test]
        public void SpawnsTheTyresAndTheRepairAreAllKnown()
        {
            var actions = new[]
            {
                Wire.WorkshopRepairSatsuma, Wire.WorkshopFixTyres,
                Wire.WorkshopSpawn + Wire.SpawnMotorOil, Wire.WorkshopSpawn + Wire.SpawnHoist,
            };
            foreach (var a in actions)
            {
                Assert.That(WorkshopOrders.Known(a), Is.True, WorkshopOrders.Name(a));
                Assert.That(WorkshopOrders.Refusal(a, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine), WorkshopOrders.Name(a));
            }
            Assert.That(WorkshopOrders.Known(Wire.WorkshopFixTyres + 1), Is.False);
            Assert.That(WorkshopOrders.Known(Wire.WorkshopSpawn + Wire.SpawnHoist + 1), Is.False);
        }

        [Test]
        public void TheRepairWaitsTillHeIsOutAndNoBuildRuns()
        {
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopRepairSatsuma, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopRepairSatsuma, true, false, true), Is.EqualTo(WorkshopOrders.BuildingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopRepairSatsuma, true, false, false, holding: true), Is.Null, "a repair doesn't use the hand");
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopRepairSatsuma, true, false, false), Is.Null);
            Assert.That(WorkshopOrders.DoneLine(Wire.WorkshopRepairSatsuma), Is.Null, "its line comes with what it repaired");
            Assert.That(WorkshopOrders.Name(Wire.WorkshopRepairSatsuma), Is.EqualTo("repair the Satsuma"));
        }

        [Test]
        public void OneSatsumaBuildAtATime()
        {
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopBuildSatsuma, true, false, true), Is.EqualTo(WorkshopOrders.BuildingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopReadySatsuma, true, false, true), Is.EqualTo(WorkshopOrders.BuildingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopBuildSatsuma, true, false, false), Is.Null);
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopFillNeeds, true, false, true), Is.Null);
        }

        [Test]
        public void ABuildWantsAnEmptyHand()
        {
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopBuildSatsuma, true, false, false, holding: true), Is.EqualTo(WorkshopOrders.HoldingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopReadySatsuma, true, false, false, holding: true), Is.EqualTo(WorkshopOrders.HoldingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopCallVan, true, false, false, holding: true), Is.Null);
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopFillNeeds, true, false, false, holding: true), Is.Null);
        }

        [Test]
        public void CarStuffAndTheTyresWaitTillHeIsOnFoot()
        {
            var plugs = Wire.WorkshopSpawn + Wire.SpawnSparkplugs;
            Assert.That(WorkshopOrders.Refusal(plugs, false, false, false), Is.EqualTo(WorkshopOrders.NotPlayingLine));
            Assert.That(WorkshopOrders.Refusal(plugs, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(plugs, true, false, true, holding: true), Is.Null);
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopFixTyres, true, true, false), Is.EqualTo(WorkshopOrders.DrivingLine));
            Assert.That(WorkshopOrders.Refusal(Wire.WorkshopFixTyres, true, false, true, holding: true), Is.Null);
            Assert.That(WorkshopOrders.DoneLine(plugs), Is.EqualTo("Made in front of Kumpo: spark plugs."));
            Assert.That(WorkshopOrders.DoneLine(Wire.WorkshopSpawn + Wire.SpawnFloorJack), Is.EqualTo("The floor jack is in front of Kumpo."));
            Assert.That(WorkshopOrders.DoneLine(Wire.WorkshopFixTyres), Is.EqualTo(WorkshopOrders.TyresLine));
            Assert.That(WorkshopOrders.Name(plugs), Is.EqualTo("spawn spark plugs"));
        }

        [Test]
        public void AnUnknownEntryIsRefusedQuietly()
        {
            Assert.That(WorkshopOrders.Refusal(0, true, false, false), Is.EqualTo(""));
            Assert.That(WorkshopOrders.Refusal(99, true, false, false), Is.EqualTo(""));
        }

        [Test]
        public void TheAnswerEchoesTheEntry()
        {
            var done = WorkshopOrders.Done(4, Wire.WorkshopReadySatsuma, true);
            Assert.That(done.generation, Is.EqualTo(4u));
            Assert.That(done.action, Is.EqualTo(Wire.WorkshopReadySatsuma));
            Assert.That(done.result, Is.EqualTo(Wire.WorkshopDoneOk));
            Assert.That(WorkshopOrders.Done(4, Wire.WorkshopCallVan, false).result, Is.EqualTo(Wire.WorkshopDoneRefused));
            Assert.That(WorkshopOrders.DoneLine(Wire.WorkshopCallVan), Is.Null);
            Assert.That(WorkshopOrders.DoneLine(Wire.WorkshopFillNeeds), Is.EqualTo(WorkshopOrders.NeedsLine));
        }
    }
}
