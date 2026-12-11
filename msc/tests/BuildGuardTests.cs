using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class BuildGuardTests
    {
        [Test]
        public void TheDoorsHoodAndBootlidAreLidsOtherPartsAreNot()
        {
            Assert.That(BuildGuard.IsLid("door right(Clone)"));
            Assert.That(BuildGuard.IsLid("door left(Clone)"));
            Assert.That(BuildGuard.IsLid("hood(Clone)"));
            Assert.That(BuildGuard.IsLid("bootlid(Clone)"));
            Assert.That(BuildGuard.IsLid("fender right(Clone)"), Is.False);
            Assert.That(BuildGuard.IsLid(null), Is.False);
        }

        [Test]
        public void ALidSwungOpenOrHungUnboltedCountsAsOpen()
        {
            Assert.That(BuildGuard.Open(0f, 4, 4), Is.False);
            Assert.That(BuildGuard.Open(2.5f, 4, 4), Is.False);
            Assert.That(BuildGuard.Open(-2.5f, 4, 4), Is.False);
            Assert.That(BuildGuard.Open(80f, 4, 4));
            Assert.That(BuildGuard.Open(-5f, 4, 4));
            // Shut but on its hinge with no bolts in (refit by hand): it swings and breaks off at the first knock.
            Assert.That(BuildGuard.Open(0f, 0, 4));
            Assert.That(BuildGuard.NeedsBolting(3, 4));
            // A lid with no bolts at all (none found) is never held for them.
            Assert.That(BuildGuard.NeedsBolting(0, 0), Is.False);
        }

        [Test]
        public void TheBlowupTripsTheGuardTheCarSettlingDoesNot()
        {
            // Let down onto its springs, a corner thrown up as a wheel goes on.
            Assert.That(BuildGuard.Blowup(0f, 0f, 0.6f, 1.2f), Is.False);
            Assert.That(BuildGuard.Blowup(0.6f, 1.2f, 0.3f, 0.5f), Is.False);
            // The playtest's: 86 m/s and 147 rad/s in one step.
            Assert.That(BuildGuard.Blowup(0f, 0f, 86f, 147f));
            // A jump that hasn't reached the limits yet.
            Assert.That(BuildGuard.Blowup(0.1f, 0f, 3.5f, 0f));
            Assert.That(BuildGuard.Blowup(0f, 0.2f, 0f, 4.5f));
            // Fast but steady (never during a build, but no jump either way): still over the limit.
            Assert.That(BuildGuard.Blowup(7f, 0f, 7f, 0f));
        }

        [Test]
        public void ACarOnItsSideOrRoofStandsUprightBeforeItsWheelsASlopeDoesNot()
        {
            Assert.That(BuildGuard.UprightFirst(1f), Is.False);
            Assert.That(BuildGuard.UprightFirst(0.95f), Is.False);  // about 18 degrees: the bay's ramp
            Assert.That(BuildGuard.UprightFirst(0.7f));             // about 45 degrees
            Assert.That(BuildGuard.UprightFirst(0f));               // on its side
            Assert.That(BuildGuard.UprightFirst(-1f));              // the playtest's: rolled 177
        }

        [Test]
        public void StandingItUprightRisesThenTurnsThenComesDown()
        {
            float y, turn;
            BuildGuard.UprightPath(0f, 10f, 10.5f, out y, out turn);
            Assert.That(y, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(turn, Is.EqualTo(0f));
            // A third in: up clear of the ground, not turned yet.
            BuildGuard.UprightPath(0.33f, 10f, 10.5f, out y, out turn);
            Assert.That(turn, Is.EqualTo(0f));
            Assert.That(y, Is.GreaterThan(11.6f));
            // Halfway: turning up there.
            BuildGuard.UprightPath(0.5f, 10f, 10.5f, out y, out turn);
            Assert.That(y, Is.EqualTo(10.5f + BuildGuard.UprightRise).Within(1e-4f));
            Assert.That(turn, Is.EqualTo(0.5f).Within(1e-3f));
            // Upright before it comes down, and down at the end.
            BuildGuard.UprightPath(0.7f, 10f, 10.5f, out y, out turn);
            Assert.That(turn, Is.EqualTo(1f));
            BuildGuard.UprightPath(1f, 10f, 10.5f, out y, out turn);
            Assert.That(y, Is.EqualTo(10.5f).Within(1e-4f));
            Assert.That(turn, Is.EqualTo(1f));
        }

        [Test]
        public void OnTheJackItsLowestHubHangsATyreAndClearanceOverTheGround()
        {
            // Hubs 0.1 m under the body's middle, the stock tyre: the middle at ground + 0.2715 + 0.12 + 0.1.
            Assert.That(BuildGuard.JackHeight(5f, -0.1f, 0.2715f), Is.EqualTo(5f + 0.2715f + BuildGuard.HubClearance + 0.1f).Within(1e-4f));
        }

        [Test]
        public void StoodUprightOverThePitItNeverEndsInsideTheFloorItLayOn()
        {
            // Its wheel places over the floor at 5 (either side of the pit): as JackHeight.
            float jack = BuildGuard.UprightHeight(5f, -0.1f, 0.2715f, 5f, -0.3f);
            Assert.That(jack, Is.EqualTo(BuildGuard.JackHeight(5f, -0.1f, 0.2715f)).Within(1e-4f));
            // The rays found only the pit's floor, 1.5 m down: its belly is still held over the floor it lay on.
            jack = BuildGuard.UprightHeight(3.5f, -0.1f, 0.2715f, 5f, -0.4f);
            Assert.That(jack - 0.4f, Is.GreaterThanOrEqualTo(5f + BuildGuard.HubClearance - 1e-4f));
        }

        [Test]
        public void LetDownFromTheJackItsLowestPointStaysOverWhereItLay()
        {
            // Wheels hang JackLift and more over the floor: the full JackLift down is allowed.
            Assert.That(BuildGuard.UprightFloor(6f, 0.35f, 5f, -0.4f), Is.EqualTo(5.65f).Within(1e-4f));
            // Close over the floor: only down to its belly on the floor.
            Assert.That(BuildGuard.UprightFloor(5.5f, 0.35f, 5f, -0.4f), Is.EqualTo(5.4f).Within(1e-4f));
            // Never higher than where the jack holds it.
            Assert.That(BuildGuard.UprightFloor(5.2f, 0.35f, 5f, -0.4f), Is.EqualTo(5.2f).Within(1e-4f));
        }

        [Test]
        public void TheGuardHoldsLongerTheMoreItTrips()
        {
            Assert.That(BuildGuard.HoldFor(1), Is.EqualTo(BuildGuard.HoldSteps));
            Assert.That(BuildGuard.HoldFor(3), Is.EqualTo(3 * BuildGuard.HoldSteps));
            Assert.That(BuildGuard.HoldFor(100), Is.EqualTo(BuildGuard.MaxTrips * BuildGuard.HoldSteps));
        }

        [Test]
        public void LooseLightBodiesAreClearedTheCarsPartsTheHandsAndTheToolsAreNot()
        {
            Assert.That(BuildGuard.Clearable("fender right(Clone)", 8f, false, false, false));
            Assert.That(BuildGuard.Clearable("fender right(Clone)", 8f, true, false, false), Is.False);   // held still
            Assert.That(BuildGuard.Clearable("fender right(Clone)", 8f, false, true, false), Is.False);   // on the car
            Assert.That(BuildGuard.Clearable("door right(Clone)", 19f, false, false, true), Is.False);    // in the hand
            Assert.That(BuildGuard.Clearable("floor jack(itemx)", 20f, false, false, false), Is.False);
            Assert.That(BuildGuard.Clearable("motor hoist(itemx)", 50f, false, false, false), Is.False);
            Assert.That(BuildGuard.Clearable("SATSUMA(557kg, 248)", 557f, false, false, false), Is.False);
            Assert.That(BuildGuard.IsTool("motor hoist(itemx)"));
            Assert.That(BuildGuard.IsTool("hook"), Is.False);  // a piece of one: SatsumaParts checks its parents
        }

        static Vec3 V(float x, float y, float z) => new Vec3(x, y, z);

        [Test]
        public void ABodyLyingInAPlaceIsPushedOutTheShortWayAlongItsDirection()
        {
            // The place 1 m across at the origin; a fender overlapping its +x side by 0.3 m.
            var aMin = V(-0.5f, 0f, -0.5f);
            var aMax = V(0.5f, 1f, 0.5f);
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0.2f, 0f, -0.2f), V(1.2f, 0.5f, 0.2f), 1f, 0f, 0.05f), Is.EqualTo(0.35f).Within(1e-4f));
            // Pushed the other way it has the whole place to cross.
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0.2f, 0f, -0.2f), V(1.2f, 0.5f, 0.2f), -1f, 0f, 0.05f), Is.EqualTo(1.75f).Within(1e-4f));
            // Diagonally, whichever axis clears first: z needs 0.5 + 0.2 = 0.7 along z, x needs 0.3 along x; at 45 degrees x
            // clears after 0.3 / 0.707.
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0.2f, 0f, -0.2f), V(1.2f, 0.5f, 0.2f), 1f, 1f, 0f), Is.EqualTo(0.3f / 0.7071f).Within(1e-3f));
            // Apart (beside it, or above it): nothing to move.
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0.6f, 0f, 0f), V(1f, 1f, 0.2f), 1f, 0f, 0.05f), Is.EqualTo(0f));
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0f, 1.1f, 0f), V(0.2f, 1.5f, 0.2f), 1f, 0f, 0.05f), Is.EqualTo(0f));
            // No direction (its middle right over the car's): along +x.
            Assert.That(BuildGuard.PushOut(aMin, aMax, V(0.2f, 0f, -0.2f), V(1.2f, 0.5f, 0.2f), 0f, 0f, 0f), Is.EqualTo(0.3f).Within(1e-4f));
        }
    }
}
