using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaPlanTests
    {
        [Test]
        public void DuplicatePathsAreNumberedInOrder()
        {
            var paths = SatsumaPlan.Numbered(new[] { "a/bolt", "a/nut", "a/bolt", "b/bolt", "a/bolt" });
            Assert.That(paths, Is.EqualTo(new[] { "a/bolt", "a/nut", "a/bolt#2", "b/bolt", "a/bolt#3" }));
        }

        [Test]
        public void TopsCountWhatIsBelowEach()
        {
            // As the car has them: a Numbered path's number is at its end, so the second sub frame's block is
            // "Chassis/sub frame(xxxxx)/block(Clone)#2", below "Chassis/sub frame(xxxxx)#2" and not the first one.
            var parent = new Dictionary<string, string> {
                { "Chassis/sub frame(xxxxx)/block(Clone)", "Chassis/sub frame(xxxxx)" },
                { "Chassis/sub frame(xxxxx)/block(Clone)/oilpan(Clone)", "Chassis/sub frame(xxxxx)/block(Clone)" },
                { "Chassis/sub frame(xxxxx)/block(Clone)#2", "Chassis/sub frame(xxxxx)#2" },
            };
            System.Func<string, string, bool> under = (child, of) =>
            {
                string up;
                for (var p = child; parent.TryGetValue(p, out up); p = up) if (up == of) return true;
                return false;
            };
            var tops = SatsumaPlan.Tops(new List<string> {
                "Chassis/sub frame(xxxxx)/block(Clone)/oilpan(Clone)",
                "Chassis/sub frame(xxxxx)",
                "Chassis/sub frame(xxxxx)/block(Clone)",
                "Chassis/sub frame(xxxxx)#2",
                "Chassis/sub frame(xxxxx)/block(Clone)#2",
                "MiscParts/pivot_battery/battery(Clone)",
            }, under);
            Assert.That(tops.Count, Is.EqualTo(3));
            Assert.That(tops[0].Key, Is.EqualTo("Chassis/sub frame(xxxxx)"));
            Assert.That(tops[0].Value, Is.EqualTo(2));
            Assert.That(tops[1].Key, Is.EqualTo("Chassis/sub frame(xxxxx)#2"));
            Assert.That(tops[1].Value, Is.EqualTo(1));
            Assert.That(tops[2].Value, Is.EqualTo(0));
        }

        [Test]
        public void LastNameDropsTheNumberOnly()
        {
            Assert.That(SatsumaPlan.LastName("Body/pivot_door_left/door left(Clone)"), Is.EqualTo("door left(Clone)"));
            Assert.That(SatsumaPlan.LastName("Chassis/sub frame(xxxxx)#2"), Is.EqualTo("sub frame(xxxxx)"));
            Assert.That(SatsumaPlan.LastName("bolt #x"), Is.EqualTo("bolt #x"));  // not a number: part of the name
            Assert.That(SatsumaPlan.LastName("block(Clone)"), Is.EqualTo("block(Clone)"));
        }

        [Test]
        public void FittedCopiesGoByTheirLooseName()
        {
            Assert.That(SatsumaPlan.LooseName("sub frame(xxxxx)"), Is.EqualTo("sub frame(Clone)"));
            Assert.That(SatsumaPlan.LooseName("door left(Clone)"), Is.EqualTo("door left(Clone)"));
            Assert.That(SatsumaPlan.LooseName("coil spring(rlxxx)"), Is.EqualTo("coil spring(Clone)"));
            Assert.That(SatsumaPlan.LooseName("discbrake(flxxx)"), Is.EqualTo("discbrake(Clone)"));
            Assert.That(SatsumaPlan.LooseName("rearlight(leftx)"), Is.EqualTo("rearlight(Clone)"));
            Assert.That(SatsumaPlan.LooseName("rearlight(right)"), Is.EqualTo("rearlight(Clone)"));
            Assert.That(SatsumaPlan.LooseName("wheel_regula"), Is.EqualTo("wheel_regula"));
        }

        [Test]
        public void ThePlacesNameTheLoosePartWhereTheNameDoesNot()
        {
            var looseOf = SatsumaPlan.PlaceNames(new[]
            {
                new KeyValuePair<string, string>("rearlight(leftx)", "rear light left(Clone)"),
                new KeyValuePair<string, string>("halfshaft(xxxxx)", "halfshaft(Clone)"),
                new KeyValuePair<string, string>("halfshaft(xxxxx)", "halfshaft(Clone)"),
                new KeyValuePair<string, string>("odd(xxxxx)", "odd a(Clone)"),
                new KeyValuePair<string, string>("odd(xxxxx)", "odd b(Clone)"),
            });
            var saved = new List<string> { "Body/rearlight(leftx)", "FL/halfshaft(xxxxx)", "FR/halfshaft(xxxxx)", "odd(xxxxx)", "coil spring(rlxxx)" };
            var plan = SatsumaPlan.Compare(saved, new List<string>(), looseOf);
            Assert.That(plan.Fit["rear light left(Clone)"], Is.EqualTo(1));
            Assert.That(plan.Fit["halfshaft(Clone)"], Is.EqualTo(2));
            Assert.That(plan.Fit["odd(Clone)"], Is.EqualTo(1));  // its places disagree: by its name
            Assert.That(plan.Fit["coil spring(Clone)"], Is.EqualTo(1));  // no place named it: by its name
        }

        [Test]
        public void ComparePutsOnWhatIsMissingAndTakesOffTheRestDeepestFirst()
        {
            var saved = new List<string> { "Chassis/sub frame(xxxxx)", "Chassis/sub frame(xxxxx)/pivot/steering rack(xxxxx)", "Wheels/wheel(Clone)", "Wheels/wheel(Clone)#2" };
            var now = new List<string> { "Chassis/sub frame(xxxxx)", "Body/bumper(Clone)", "Body/bumper(Clone)/plate(xxxxx)" };
            var plan = SatsumaPlan.Compare(saved, now);
            Assert.That(plan.Kept, Is.EqualTo(1));
            Assert.That(plan.Remove, Is.EqualTo(new[] { "Body/bumper(Clone)/plate(xxxxx)", "Body/bumper(Clone)" }));
            Assert.That(plan.Missing.Count, Is.EqualTo(3));
            Assert.That(plan.Fit["steering rack(Clone)"], Is.EqualTo(1));
            Assert.That(plan.Fit["wheel(Clone)"], Is.EqualTo(2));
        }

        [Test]
        public void TheSameBuildNeedsNothing()
        {
            var parts = new List<string> { "a(xxxxx)", "a(xxxxx)/b(xxxxx)" };
            var plan = SatsumaPlan.Compare(parts, new List<string>(parts));
            Assert.That(plan.Remove, Is.Empty);
            Assert.That(plan.Fit, Is.Empty);
            Assert.That(plan.Kept, Is.EqualTo(2));
        }

        [Test]
        public void ABareCarOnEitherSideIsTheSameCar()
        {
            var built = new List<string> { "a(xxxxx)" };
            Assert.That(SatsumaPlan.SameCar(built, new List<string>()), Is.True);
            Assert.That(SatsumaPlan.SameCar(new List<string>(), built), Is.True);
            Assert.That(SatsumaPlan.SameCar(built, new List<string> { "a(xxxxx)", "b(xxxxx)" }), Is.True);
            Assert.That(SatsumaPlan.SameCar(built, new List<string> { "c(xxxxx)" }), Is.False);
        }

        static bool Under(string child, string parent) => child.StartsWith(parent + "/", System.StringComparison.Ordinal);

        [Test]
        public void ExtraPartsComeOffDeepestFirstAndSavedOnesStay()
        {
            // At the save: the block and its head. Since: a cover on the head, a fender and its mudflap.
            var saved = new List<string> { "block(Clone)", "block(Clone)/head(xxxxx)" };
            var now = new List<string>
            {
                "block(Clone)", "block(Clone)/head(xxxxx)", "block(Clone)/head(xxxxx)/cover(xxxxx)",
                "fender(Clone)", "fender(Clone)/mudflap(xxxxx)",
            };
            var plan = SatsumaPlan.Compare(saved, now);
            var staying = new List<string>();
            var off = SatsumaPlan.Removal(plan.Remove, p => true, Under, staying);
            Assert.That(off, Is.EqualTo(new[] { "fender(Clone)/mudflap(xxxxx)", "fender(Clone)", "block(Clone)/head(xxxxx)/cover(xxxxx)" }));
            Assert.That(staying, Is.Empty);
            Assert.That(off, Has.None.Matches<string>(p => saved.Contains(p)));
        }

        [Test]
        public void APartThatCantComeOffKeepsWhatIsOnIt()
        {
            // The save had a bare car; now the block is in (no Remove part) with a head on it, and a seat is on.
            var now = new List<string> { "block(Clone)", "block(Clone)/head(xxxxx)", "block(Clone)/head(xxxxx)/cover(xxxxx)", "seat(Clone)" };
            var plan = SatsumaPlan.Compare(new List<string> { "seat(Clone)" }, now);
            var staying = new List<string>();
            var off = SatsumaPlan.Removal(plan.Remove, p => p != "block(Clone)", Under, staying);
            Assert.That(off, Is.Empty);
            Assert.That(staying, Is.EqualTo(new[] { "block(Clone)" }));
        }

        [Test]
        public void APartThatCantComeOffGoesWithAParentThatDoes()
        {
            var remove = new List<string> { "b(xxxxx)/c(xxxxx)", "b(xxxxx)", "a(xxxxx)/x(xxxxx)", "a(xxxxx)" };  // deepest first
            var staying = new List<string>();
            var holding = new List<string>();
            var off = SatsumaPlan.Removal(remove, p => p != "a(xxxxx)/x(xxxxx)", Under, staying, holding);
            Assert.That(off, Is.EqualTo(new[] { "b(xxxxx)/c(xxxxx)", "b(xxxxx)", "a(xxxxx)" }));
            Assert.That(staying, Is.Empty);
            Assert.That(holding, Is.Empty);
        }

        [Test]
        public void AnAnchorKeepsWhatItSitsOn()
        {
            var remove = new List<string> { "b(xxxxx)/c(xxxxx)", "b(xxxxx)", "a(xxxxx)/x(xxxxx)", "a(xxxxx)" };  // deepest first
            var staying = new List<string>();
            var holding = new List<string>();
            var off = SatsumaPlan.Removal(remove, p => p != "a(xxxxx)/x(xxxxx)", Under, staying, holding, p => p == "a(xxxxx)/x(xxxxx)");
            Assert.That(off, Is.EqualTo(new[] { "b(xxxxx)/c(xxxxx)", "b(xxxxx)" }));
            Assert.That(staying, Is.EqualTo(new[] { "a(xxxxx)/x(xxxxx)" }));
            Assert.That(holding, Is.EqualTo(new[] { "a(xxxxx)" }));
        }

        [Test]
        public void ARestoreKeepsTheSubFrameUnderTheBlock()
        {
            // The save had a seat on a bare car; now the sub frame is on with the block in it (no Remove part) and a head
            // on the block, a radiator hose on the sub frame beside it, and a fender. The sub frame used to come off and
            // switch the block off with its copy, lost to every restore after. A cover on the fender, with no Remove part
            // of its own, still comes off with the fender.
            const string Sub = "sub frame(xxxxx)", Block = Sub + "/CarMotorPivot/block(Clone)";
            var now = new List<string> { "seat(Clone)", Sub, Block, Block + "/head(xxxxx)", Sub + "/hose(xxxxx)", "fender(Clone)", "fender(Clone)/cover(xxxxx)" };
            var plan = SatsumaPlan.Compare(new List<string> { "seat(Clone)" }, now);
            var staying = new List<string>();
            var holding = new List<string>();
            var off = SatsumaPlan.Removal(plan.Remove, p => p != Block && p != "fender(Clone)/cover(xxxxx)", Under, staying, holding,
                p => SatsumaPlan.LastName(p) == "block(Clone)");
            Assert.That(off, Is.EqualTo(new[] { "fender(Clone)", Sub + "/hose(xxxxx)" }));
            Assert.That(staying, Is.EqualTo(new[] { Block }));
            Assert.That(holding, Is.EqualTo(new[] { Sub }));
        }

        [Test]
        public void PartsAnAnchorSitsOnStayParentsFirst()
        {
            var remove = new List<string> { "a(xxxxx)/b(xxxxx)/x(xxxxx)", "a(xxxxx)/b(xxxxx)", "a(xxxxx)/y(xxxxx)", "a(xxxxx)" };  // deepest first
            var staying = new List<string>();
            var holding = new List<string>();
            var off = SatsumaPlan.Removal(remove, p => p != "a(xxxxx)/b(xxxxx)/x(xxxxx)", Under, staying, holding, p => true);
            Assert.That(off, Is.EqualTo(new[] { "a(xxxxx)/y(xxxxx)" }));
            Assert.That(staying, Is.EqualTo(new[] { "a(xxxxx)/b(xxxxx)/x(xxxxx)" }));
            Assert.That(holding, Is.EqualTo(new[] { "a(xxxxx)", "a(xxxxx)/b(xxxxx)" }));
        }

        [Test]
        public void OnlyTheStuckPartsBranchStays()
        {
            var remove = new List<string> { "b(xxxxx)/c(xxxxx)", "b(xxxxx)", "a(xxxxx)/x(xxxxx)", "a(xxxxx)" };  // deepest first
            var staying = new List<string>();
            var off = SatsumaPlan.Removal(remove, p => p != "a(xxxxx)", Under, staying);
            Assert.That(off, Is.EqualTo(new[] { "b(xxxxx)/c(xxxxx)", "b(xxxxx)" }));
            Assert.That(staying, Is.EqualTo(new[] { "a(xxxxx)" }));
        }

        [Test]
        public void BoltsTurnTowardTheirSavedStage()
        {
            Assert.That(SatsumaPlan.Turn(0, 8), Is.EqualTo("TIGHTEN"));
            Assert.That(SatsumaPlan.Turn(8, 3), Is.EqualTo("UNTIGHTEN"));
            Assert.That(SatsumaPlan.Turn(5, 5), Is.Null);
        }

        [Test]
        public void AHangingPartSavedUnboltedKeepsItsTightestBolt()
        {
            // door: hangs, bolted now, saved with every bolt out; seat: hangs, saved with one bolt in; radiator: no
            // joint; fender: hangs, already all out now.
            var part = new List<string> { "door", "door", "seat", "seat", "radiator", "radiator", "fender" };
            var now = new List<int> { 5, 8, 8, 8, 8, 8, 0 };
            var target = new List<int> { 0, 0, 0, 3, 0, 0, 0 };
            int kept = SatsumaPlan.KeepHanging(now, target, part, p => p != "radiator");
            Assert.That(kept, Is.EqualTo(1));
            Assert.That(target, Is.EqualTo(new[] { 0, 8, 0, 3, 0, 0, 0 }));
        }
    }
}
