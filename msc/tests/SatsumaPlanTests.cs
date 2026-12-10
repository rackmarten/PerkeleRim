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

        [Test]
        public void BoltsTurnTowardTheirSavedStage()
        {
            Assert.That(SatsumaPlan.Turn(0, 8), Is.EqualTo("TIGHTEN"));
            Assert.That(SatsumaPlan.Turn(8, 3), Is.EqualTo("UNTIGHTEN"));
            Assert.That(SatsumaPlan.Turn(5, 5), Is.Null);
        }
    }
}
