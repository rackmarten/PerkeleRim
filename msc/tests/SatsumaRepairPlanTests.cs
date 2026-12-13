using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaRepairPlanTests
    {
        [Test]
        public void RepairsOnlyFittedPartsThatNeedIt()
        {
            Assert.That(SatsumaRepairPlan.Repairs(true, true, null), Is.True);
            Assert.That(SatsumaRepairPlan.Repairs(true, false, 15f), Is.True);
            Assert.That(SatsumaRepairPlan.Repairs(true, true, 100f), Is.True);
            Assert.That(SatsumaRepairPlan.Repairs(true, false, 100f), Is.False);
            Assert.That(SatsumaRepairPlan.Repairs(true, false, null), Is.False);
        }

        [Test]
        public void LeavesPartsThatFellOffAlone()
        {
            Assert.That(SatsumaRepairPlan.Repairs(false, true, 0f), Is.False);
            Assert.That(SatsumaRepairPlan.Repairs(false, false, 10f), Is.False);
        }

        [Test]
        public void UnityAnglesBecomeSignedBends()
        {
            Assert.That(SatsumaRepairPlan.Signed(0f), Is.EqualTo(0f));
            Assert.That(SatsumaRepairPlan.Signed(4f), Is.EqualTo(4f));
            Assert.That(SatsumaRepairPlan.Signed(357f), Is.EqualTo(-3f).Within(1e-4));
            Assert.That(SatsumaRepairPlan.Signed(-357f), Is.EqualTo(3f).Within(1e-4));
            Assert.That(SatsumaRepairPlan.Signed(360f), Is.EqualTo(0f));
        }

        [Test]
        public void ABentCornerIsOffZeroOnAnyAxis()
        {
            Assert.That(SatsumaRepairPlan.Bent(new Vec3(0, 0, 0)), Is.False);
            Assert.That(SatsumaRepairPlan.Bent(new Vec3(359.99f, 0.01f, 0)), Is.False);
            Assert.That(SatsumaRepairPlan.Bent(new Vec3(0, 4, 357)), Is.True);
            Assert.That(SatsumaRepairPlan.Bent(new Vec3(0, 0, 355)), Is.True);
            Assert.That(SatsumaRepairPlan.Bent(new Vec3(0.2f, 0, 0)), Is.True);
        }

        [Test]
        public void DistanceIsMeanAndLargestVertexGap()
        {
            var a = new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 };
            var b = new float[] { 0, 0, 0, 1, 0, 0.03f, 0, 1, 0.0001f };
            var gap = SatsumaRepairPlan.Distance(a, b).Value;
            Assert.That(gap.Max, Is.EqualTo(0.03f).Within(1e-6));
            Assert.That(gap.Mean, Is.EqualTo(0.0301f / 3).Within(1e-6));
            Assert.That(gap.Moved, Is.EqualTo(1), "the 0.1 mm one is under Moves");
        }

        [Test]
        public void DifferentVertexCountsAreNoMatch()
        {
            Assert.That(SatsumaRepairPlan.Distance(new float[] { 0, 0, 0 }, new float[] { 0, 0, 0, 1, 1, 1 }), Is.Null);
            Assert.That(SatsumaRepairPlan.Distance(null, new float[] { 0, 0, 0 }), Is.Null);
        }

        [Test]
        public void UndamagedWithinAMillimetreOnEveryVertex()
        {
            Assert.That(SatsumaRepairPlan.Undamaged(new SatsumaRepairPlan.Gap { Mean = 0, Max = 0 }), Is.True);
            Assert.That(SatsumaRepairPlan.Undamaged(new SatsumaRepairPlan.Gap { Mean = 0.0001f, Max = 0.0009f }), Is.True);
            Assert.That(SatsumaRepairPlan.Undamaged(new SatsumaRepairPlan.Gap { Mean = 0.0001f, Max = 0.03f }), Is.False);
        }

        static float[] Shifted(float[] v, float by, int vertices)
        {
            var o = (float[])v.Clone();
            for (int i = 0; i < vertices * 3; i += 3) o[i + 2] += by;
            return o;
        }

        static readonly float[] Panel = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0 };

        [Test]
        public void ADentedPanelFindsItsNearestUndamagedMesh()
        {
            var dented = Shifted(Panel, -0.04f, 1);  // one corner pushed in 4 cm
            var candidates = new List<SatsumaRepairPlan.Candidate>
            {
                new SatsumaRepairPlan.Candidate { Name = "other_panel", Triangles = 2, Vertices = Shifted(Panel, 0.03f, 4) },
                new SatsumaRepairPlan.Candidate { Name = "door_left", Triangles = 2, Vertices = Panel },
            };
            int i = SatsumaRepairPlan.Nearest(dented, 2, candidates, out var gap);
            Assert.That(i, Is.EqualTo(1));
            Assert.That(gap.Max, Is.EqualTo(0.04f).Within(1e-6));
            Assert.That(gap.Moved, Is.EqualTo(1));
        }

        [Test]
        public void NearestSkipsOtherTriangleAndVertexCounts()
        {
            var candidates = new List<SatsumaRepairPlan.Candidate>
            {
                new SatsumaRepairPlan.Candidate { Name = "same_vertices_other_faces", Triangles = 3, Vertices = Panel },
                new SatsumaRepairPlan.Candidate { Name = "fewer_vertices", Triangles = 2, Vertices = new float[] { 0, 0, 0 } },
            };
            Assert.That(SatsumaRepairPlan.Nearest(Panel, 2, candidates, out _), Is.EqualTo(-1));
        }

        [Test]
        public void ABadlyCrushedPanelTakesTheOnlyMeshWithItsCounts()
        {
            var crushed = Shifted(Panel, 0.2f, 4);  // every corner 20 cm off, within Loosest
            var only = new List<SatsumaRepairPlan.Candidate>
            {
                new SatsumaRepairPlan.Candidate { Name = "other_faces", Triangles = 3, Vertices = Panel },
                new SatsumaRepairPlan.Candidate { Name = "hood", Triangles = 2, Vertices = Panel },
            };
            Assert.That(SatsumaRepairPlan.Nearest(crushed, 2, only, out var gap), Is.EqualTo(1));
            Assert.That(gap.Max, Is.EqualTo(0.2f).Within(1e-6));

            var two = new List<SatsumaRepairPlan.Candidate>
            {
                new SatsumaRepairPlan.Candidate { Name = "door_left", Triangles = 2, Vertices = Panel },
                new SatsumaRepairPlan.Candidate { Name = "door_right", Triangles = 2, Vertices = Shifted(Panel, 0.5f, 4) },
            };
            Assert.That(SatsumaRepairPlan.Nearest(crushed, 2, two, out _), Is.EqualTo(-1), "too far to tell which of two it is");

            var other = Shifted(Panel, 0.4f, 4);  // past Loosest: more likely another mesh with the same counts
            Assert.That(SatsumaRepairPlan.Nearest(other, 2, only, out var none), Is.EqualTo(-1));
            Assert.That(none.Max, Is.EqualTo(0f));
        }

        [Test]
        public void TheCarIsRepairedOnlyStandingStill()
        {
            Assert.That(SatsumaRepairPlan.Still(0f, 0f), Is.True);
            Assert.That(SatsumaRepairPlan.Still(0.2f, 0.1f), Is.True, "settling on its springs");
            Assert.That(SatsumaRepairPlan.Still(2f, 0f), Is.False, "rolling");
            Assert.That(SatsumaRepairPlan.Still(0f, 1f), Is.False, "spinning");
            Assert.That(SatsumaRepairPlan.MovingLine(2.345f),
                Is.EqualTo("satsuma repair: not now, the car is moving (2.345 m/s); repair it standing still"));
        }

        [Test]
        public void OnlyTheGamesOwnMeshesAreUndamagedSources()
        {
            Assert.That(SatsumaRepairPlan.IsAsset("datsun_body"), Is.True);
            Assert.That(SatsumaRepairPlan.IsAsset("datsun_body Instance"), Is.False);
            Assert.That(SatsumaRepairPlan.IsAsset(" Instance"), Is.False, "a loaded save's mesh, copied by its renderer");
            Assert.That(SatsumaRepairPlan.IsAsset(""), Is.False, "a loaded save's mesh");
            Assert.That(SatsumaRepairPlan.IsAsset(null), Is.False);
            Assert.That(SatsumaRepairPlan.IsAsset("door_left(Clone)"), Is.False);
        }

        [Test]
        public void UpkeepLinesAreSaidByTheRepair()
        {
            Assert.That(SatsumaRepairPlan.Said("satsuma upkeep: FL toe 2 -> 0"), Is.EqualTo("satsuma repair: FL toe 2 -> 0"));
            Assert.That(SatsumaRepairPlan.Said("something else"), Is.EqualTo("something else"));
        }

        [Test]
        public void Lines()
        {
            Assert.That(SatsumaRepairPlan.PanelLine("door left(Clone)", "door_left",
                    new SatsumaRepairPlan.Gap { Mean = 0.003f, Max = 0.0661f, Moved = 252 }),
                Is.EqualTo("satsuma repair: door left(Clone) back to door_left (252 vertices moved, up to 0.066 m)"));
            Assert.That(SatsumaRepairPlan.CornerLine("FL", new Vec3(0, 4, 357)),
                Is.EqualTo("satsuma repair: FL suspension straightened (was 0, 4, -3)"));
            Assert.That(SatsumaRepairPlan.PartLine("Bumper_Front", true, null),
                Is.EqualTo("satsuma repair: Bumper_Front repaired, damage cleared"));
            Assert.That(SatsumaRepairPlan.PartLine("Headgasket", true, 15f),
                Is.EqualTo("satsuma repair: Headgasket repaired, damage cleared, wear 15 -> 100"));
            Assert.That(SatsumaRepairPlan.PartLine("Piston1", false, 27f),
                Is.EqualTo("satsuma repair: Piston1 repaired, wear 27 -> 100"));
            Assert.That(SatsumaRepairPlan.DoneLine(10, 1, 2),
                Is.EqualTo("satsuma repair: done, 10 panels, 1 suspension corners, 2 parts"));
            Assert.That(SatsumaRepairPlan.DoneLine(9, 0, 0, 1),
                Is.EqualTo("satsuma repair: done, 9 panels, 0 suspension corners, 0 parts, 1 panels left dented (no undamaged mesh found)"));
            Assert.That(SatsumaRepairPlan.NoPristineLine("grille(Clone)", 799),
                Is.EqualTo("satsuma repair: grille(Clone) has no undamaged mesh to go back to (799 vertices), left as it is"));
        }

        [Test]
        public void TheWorkshopMenuShowsAShortLine()
        {
            Assert.That(SatsumaRepairPlan.HudLine(10, 1, 2),
                Is.EqualTo("The Satsuma is repaired: 10 panels, 1 suspension corner, 2 parts."));
            Assert.That(SatsumaRepairPlan.HudLine(1, 0, 1, 2),
                Is.EqualTo("The Satsuma is repaired: 1 panel, 0 suspension corners, 1 part. 2 panels stay dented."));
            Assert.That(SatsumaRepairPlan.HudLine(0, 0, 0), Is.EqualTo(SatsumaRepairPlan.NothingHudLine));
            Assert.That(SatsumaRepairPlan.HudLine(0, 0, 0, 1),
                Is.EqualTo("Nothing on the Satsuma needed repairing. 1 panel stays dented."));
        }

        [Test]
        public void TheMenuSaysDoneOnlyWhenSomethingWasRepaired()
        {
            Assert.That(SatsumaRepairPlan.Repaired(0, 0, 0), Is.False);
            Assert.That(SatsumaRepairPlan.Repaired(0, 0, 1), Is.True);
            Assert.That(SatsumaRepairPlan.Repaired(0, 1, 0), Is.True);
            Assert.That(SatsumaRepairPlan.Repaired(1, 0, 0), Is.True);
        }
    }
}
