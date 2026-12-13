using System.Linq;
using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class CarStuffTests
    {
        [Test]
        public void EveryIdMakesItsOwnItem()
        {
            Assert.That(CarStuff.Items.Length, Is.EqualTo((int)Wire.SpawnHoist + 1));
            var spawners = new[]
            {
                (Wire.SpawnMotorOil, "MotorOil"), (Wire.SpawnCoolant, "Coolant"), (Wire.SpawnBrakeFluid, "BrakeFluid"),
                (Wire.SpawnTwoStroke, "TwoStroke"), (Wire.SpawnSparkplugs, "Sparkplug"), (Wire.SpawnAlternatorBelt, "Alternatorbelt"),
                (Wire.SpawnLightBulbs, "Lightbulb"), (Wire.SpawnBattery, "Battery"), (Wire.SpawnOilFilter, "Oilfilter"),
                (Wire.SpawnFuses, "FusePackage"), (Wire.SpawnNitrous, "N2OBottle"), (Wire.SpawnExtinguisher, "FireExtinguisher"),
            };
            foreach (var (id, spawner) in spawners)
            {
                Assert.That(CarStuff.Items[(int)id].Spawner, Is.EqualTo(spawner));
                Assert.That(CarStuff.Items[(int)id].Tool, Is.Null);
            }
            Assert.That(CarStuff.Items[(int)Wire.SpawnSpannerSet].Tool, Is.EqualTo(SatsumaBay.SpannerSet));
            Assert.That(CarStuff.Items[(int)Wire.SpawnFloorJack].Tool, Is.EqualTo(SatsumaBay.FloorJack));
            Assert.That(CarStuff.Items[(int)Wire.SpawnHoist].Tool, Is.EqualTo(SatsumaBay.MotorHoist));
        }

        [Test]
        public void EveryBayToolCanBeAskedFor()
        {
            var tools = CarStuff.Items.Where(i => i.Tool != null).ToList();
            Assert.That(tools.Select(i => i.Tool), Is.EquivalentTo(SatsumaBay.Tools.Select(t => t.Name)));
            Assert.That(tools.All(i => i.Spawner == null && i.Count == 1), Is.True);
            Assert.That(CarStuff.Items.All(i => i.Tool != null || (i.Spawner != null && i.Count >= 1)), Is.True);
        }

        [Test]
        public void PlugsAndBulbsComeAsManyAsAStockCarTakes()
        {
            foreach (var part in SatsumaFluids.ShopParts)
                Assert.That(CarStuff.Items.Single(i => i.Spawner == part.Spawner).Count, Is.EqualTo(part.Count), part.Spawner);
        }

        [Test]
        public void OnlyItsOwnActionsSpawn()
        {
            Assert.That(CarStuff.IsSpawn(Wire.WorkshopSpawn - 1), Is.False);
            Assert.That(CarStuff.IsSpawn(Wire.WorkshopSpawn + Wire.SpawnMotorOil), Is.True);
            Assert.That(CarStuff.IsSpawn(Wire.WorkshopSpawn + Wire.SpawnHoist), Is.True);
            Assert.That(CarStuff.IsSpawn(Wire.WorkshopSpawn + Wire.SpawnHoist + 1), Is.False);
            Assert.That(CarStuff.IsSpawn(Wire.WorkshopFillNeeds), Is.False);
            Assert.That(CarStuff.For(Wire.WorkshopSpawn + Wire.SpawnCoolant).Name, Is.EqualTo("coolant"));
        }

        [Test]
        public void AToolThatExistsComesAndAGoneOneIsMade()
        {
            Assert.That(ToolReturn.Decide(exists: true, inHand: false, raised: false), Is.EqualTo(ToolReturn.Plan.Move));
            Assert.That(ToolReturn.Decide(exists: false, inHand: false, raised: false), Is.EqualTo(ToolReturn.Plan.Make));
        }

        [Test]
        public void ACarriedOrRaisedToolIsLeft()
        {
            Assert.That(ToolReturn.Decide(exists: true, inHand: true, raised: false), Is.EqualTo(ToolReturn.Plan.InHand));
            Assert.That(ToolReturn.Decide(exists: true, inHand: false, raised: true), Is.EqualTo(ToolReturn.Plan.Raised));
        }
    }
}
