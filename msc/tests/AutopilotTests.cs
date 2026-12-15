using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class AutopilotTests
    {
        static Autopilot.Step Rolling(float heading, float speed) =>
            new Autopilot.Step { X = 0f, Y = 0f, Heading = heading, Speed = speed, SinceShift = 100f };

        [Test]
        public void BearingsAreSkyrimsNorthClockwise()
        {
            Assert.That(Autopilot.Bearing(0f, 0f, 0f, 100f), Is.EqualTo(0f).Within(0.01f));
            Assert.That(Autopilot.Bearing(0f, 0f, 100f, 0f), Is.EqualTo(90f).Within(0.01f));
            Assert.That(Autopilot.Turn(10f, 350f), Is.EqualTo(20f).Within(0.01f), "across north");
            Assert.That(Autopilot.Turn(350f, 10f), Is.EqualTo(-20f).Within(0.01f));
        }

        [Test]
        public void ItSteersTowardTheWaypointAndGivesGasBelowTheSpeed()
        {
            var keys = Autopilot.Keys(Rolling(0f, 5f), 1000f, 1000f, false, 20f);
            Assert.That(keys, Does.Contain(Autopilot.Right), "the waypoint is north-east, 45 degrees right");
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            keys = Autopilot.Keys(Rolling(0f, 30f), -10f, 5000f, false, 20f);
            Assert.That(keys, Does.Not.Contain(Autopilot.Left), "within the deadband");
            Assert.That(keys, Does.Contain(Autopilot.Brake), "too fast");
        }

        [Test]
        public void ItLetsGoOfTheKeyBeforeTheHeadingGetsThere()
        {
            var s = Rolling(0f, 20f);
            var keys = Autopilot.Keys(s, 100f, 1000f, false, 20f);  // about 6 degrees right
            Assert.That(keys, Does.Contain(Autopilot.Right), "not turning yet");
            s.YawRate = 30f;  // turning right fast: 7.5 degrees of lead
            keys = Autopilot.Keys(s, 100f, 1000f, false, 20f);
            Assert.That(keys, Does.Not.Contain(Autopilot.Right), "it would get there on its own");
            Assert.That(keys, Does.Contain(Autopilot.Left), "and past it: a touch the other way");
        }

        [Test]
        public void AtSpeedItTurnsNoHarderThanItsSidewaysLimit()
        {
            var s = Rolling(0f, 45f);
            var keys = Autopilot.Keys(s, 1000f, 1000f, false, 45f);  // 45 degrees right
            Assert.That(keys, Does.Contain(Autopilot.Right), "not turning yet");
            s.YawRate = 20f;  // over 0.4 g at 45 km/h (about 18 deg/s)
            keys = Autopilot.Keys(s, 1000f, 1000f, false, 45f);
            Assert.That(keys, Does.Not.Contain(Autopilot.Right), "turning as hard as it should");
            Assert.That(keys, Does.Not.Contain(Autopilot.Left), "and not back the other way either");
            Assert.That(Autopilot.MostYaw(2f), Is.EqualTo(float.MaxValue), "a crawl turns as hard as it likes");
        }

        [Test]
        public void LuggingInGearItGivesGasAndClutchesOnlyAboutToStall()
        {
            var s = Rolling(0f, 9f);
            s.Rpm = 740f;
            var keys = Autopilot.Keys(s, 0f, 5000f, false, 8f);
            Assert.That(keys, Does.Contain(Autopilot.Throttle), "gas even above the speed asked for: the built Satsuma stalled on a bump leaving the bay");
            Assert.That(keys, Does.Not.Contain(Autopilot.Clutch), "clutching at 900 it drove in pulses at a walk");
            s.Rpm = 500f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 8f);
            Assert.That(keys, Does.Not.Contain(Autopilot.Clutch), "still pushing at 500 (the bay's front kerb: clutching at 600 it never climbed it)");
            s.Rpm = 300f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 8f);
            Assert.That(keys, Does.Contain(Autopilot.Clutch), "about to stall");
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            s.Rpm = 2000f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 8f);
            Assert.That(keys, Does.Not.Contain(Autopilot.Clutch));
            Assert.That(keys, Does.Not.Contain(Autopilot.Throttle), "above the speed asked for");
            s.Rpm = 0f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f), Does.Not.Contain(Autopilot.Clutch), "revs not known");
            s.Rpm = 700f;
            Assert.That(Autopilot.Keys(s, 0f, 100f, true, 8f), Does.Contain(Autopilot.Clutch), "stopping at the last point in gear");
        }

        [Test]
        public void SlowAndWantingToGoItRevsAndSlipsTheClutchAsADriverClimbsAStep()
        {
            // The bay's floor step: in first gear at a crawl, losing speed.
            var s = Rolling(0f, 2f);
            s.Rpm = 1200f;
            s.Accel = -2f;
            var keys = Autopilot.Keys(s, 0f, 5000f, false, 15f);
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            Assert.That(keys, Does.Contain(Autopilot.Clutch), "under the slip revs: the clutch down so they rise");
            s.Rpm = 2100f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 15f);
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            Assert.That(keys, Does.Not.Contain(Autopilot.Clutch), "over them: let out, the car pushed");
            // Gaining speed at a crawl on a flat road: the clutch stays out (slipping there, it crept at 4 km/h).
            s.Rpm = 1200f;
            s.Accel = 1.5f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 15f);
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            Assert.That(keys, Does.Not.Contain(Autopilot.Clutch), "speeding up: no slipping");
            // Rolling at speed, the same revs: no slipping (only below SlipBelow).
            s = Rolling(0f, 10f);
            s.Rpm = 1200f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 15f), Does.Not.Contain(Autopilot.Clutch));
            // At the speed asked for, crawling on purpose (a sharp turn, the last point): no slipping either.
            s = Rolling(0f, 4f);
            s.Rpm = 1200f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 4.5f), Does.Not.Contain(Autopilot.Clutch), "already at the speed it wants");
        }

        [Test]
        public void CreepingItBrakesALittleOverTheSpeed()
        {
            // Over the speed asked for: off the gas; a little more (rolling down the ramp): the brake, sooner than without creep.
            var s = Rolling(0f, 9f);
            s.Rpm = 1800f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f, creep: true), Does.Not.Contain(Autopilot.Throttle));
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f, creep: true), Does.Not.Contain(Autopilot.Brake));
            s.Speed = 11f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f, creep: true), Does.Contain(Autopilot.Brake));
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f), Does.Not.Contain(Autopilot.Brake));
        }

        [Test]
        public void LaunchingItSlipsTheClutchWhileTheRevsSagEvenGainingSpeed()
        {
            var s = Rolling(0f, 1.5f);
            s.SinceShift = 2f;
            s.Rpm = 1200f;
            s.Accel = 1f;
            var keys = Autopilot.Keys(s, 0f, 5000f, false, 15f);
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
            Assert.That(keys, Does.Contain(Autopilot.Clutch), "slipped, the revs held up");
            s.Rpm = 2000f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 15f), Does.Not.Contain(Autopilot.Clutch), "let out above SlipRpm");
            // Past the launch, gaining speed: no slipping (it would crawl on it).
            s.Rpm = 1200f;
            s.SinceShift = Autopilot.LaunchSeconds + 1f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 15f), Does.Not.Contain(Autopilot.Clutch));
            // Creeping too, past the launch and losing speed under the slip revs: the clutch slipped as without creep.
            s.Accel = -2f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 8f, creep: true), Does.Contain(Autopilot.Clutch));
        }

        [Test]
        public void InNeutralItClutchesAndShiftsBeforeGas()
        {
            var s = Rolling(0f, 0f);
            s.InNeutral = true;
            var keys = Autopilot.Keys(s, 0f, 5000f, false, 20f);
            Assert.That(keys, Is.EquivalentTo(new[] { Autopilot.Clutch, Autopilot.ShiftUp }));
            s.InNeutral = false;
            s.SinceShift = 0.3f;
            keys = Autopilot.Keys(s, 0f, 5000f, false, 20f);
            Assert.That(keys, Does.Contain(Autopilot.Clutch), "just shifted: the clutch still in");
            Assert.That(keys, Does.Contain(Autopilot.Throttle));
        }

        [Test]
        public void AtTheLastWaypointItCrawlsThenStops()
        {
            var keys = Autopilot.Keys(Rolling(0f, 20f), 0f, Autopilot.SlowFor - 100f, true, 30f);
            Assert.That(keys, Does.Contain(Autopilot.Brake), "slowing to a crawl near the end");
            keys = Autopilot.Keys(Rolling(0f, 3f), 0f, 100f, true, 30f);
            Assert.That(keys, Is.EquivalentTo(new[] { Autopilot.Brake, Autopilot.Handbrake }));
        }

        [Test]
        public void ReachedWaypointsArePassedButNeverTheLast()
        {
            var points = new List<float[]> { new[] { 0f, 100f }, new[] { 0f, 5000f }, new[] { 0f, 9000f } };
            Assert.That(Autopilot.Next(points, 0, 0f, 0f), Is.EqualTo(1));
            Assert.That(Autopilot.Next(points, 1, 0f, 5000f), Is.EqualTo(2));
            Assert.That(Autopilot.Next(points, 2, 0f, 9000f), Is.EqualTo(2), "the last stays, to stop at");
        }

        [Test]
        public void ASmallerReachKeepsPointsCloseTogetherButPassesOnesBehind()
        {
            // The curve to the Satsuma's signpost: points 2 to 4 m apart, the car 4 m short of the first, heading east.
            var curve = new List<float[]> { new[] { 17350f, -13820f }, new[] { 17480f, -13760f }, new[] { 17540f, -13560f }, new[] { 17550f, -13300f } };
            Assert.That(Autopilot.Next(curve, 0, 17070f, -13828f), Is.EqualTo(3), "8 m: all three skipped, the curve cut");
            Assert.That(Autopilot.Next(curve, 0, 17070f, -13828f, 3f * 70f, 90f), Is.EqualTo(0), "3 m: the corner first");
            // A point missed by a little (4 m off, outside a 3 m reach) and now behind: passed, not driven back to.
            var line = new List<float[]> { new[] { 0f, 0f }, new[] { 0f, 1000f }, new[] { 0f, 2000f } };
            Assert.That(Autopilot.Next(line, 0, 50f, 300f, 3f * 70f, 0f), Is.EqualTo(1), "4 m past it heading on: passed");
            Assert.That(Autopilot.Next(line, 0, 50f, 300f, 3f * 70f, 180f), Is.EqualTo(0), "facing it: still ahead");
            Assert.That(Autopilot.Next(line, 0, 50f, 300f, 3f * 70f), Is.EqualTo(0), "heading not known: only the reach counts");
        }

        [Test]
        public void FirstGearOnlyUnlessMoreGearsAreAsked()
        {
            var s = Rolling(0f, 30f);
            s.Gear = 1;
            s.Rpm = 5000f;
            Assert.That(Autopilot.Shift(s, 60f, 1), Is.EqualTo(0), "gears=1, the default: first only");
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 60f), Does.Not.Contain(Autopilot.ShiftUp));
            Assert.That(Autopilot.Shift(s, 60f, 3), Is.EqualTo(1));
            Assert.That(Autopilot.Shift(s, 31f, 3), Is.EqualTo(0), "about at the speed asked for, it stays");
            s.Gear = 3;
            Assert.That(Autopilot.Shift(s, 60f, 3), Is.EqualTo(0), "the top gear asked for");
            s.Rpm = 1200f;
            Assert.That(Autopilot.Shift(s, 60f, 3), Is.EqualTo(-1), "lugging, down one");
            s.SinceShift = 0.5f;
            Assert.That(Autopilot.Shift(s, 60f, 3), Is.EqualTo(0), "one shift at a time");
            s.SinceShift = 100f;
            Assert.That(Autopilot.Shift(s, 60f, 3, creep: true), Is.EqualTo(0), "creeping stays in first");
        }

        [Test]
        public void AShiftClutchesFirstThenTapsTheKey()
        {
            var s = Rolling(0f, 30f);
            s.Gear = 2;
            s.Rpm = 5000f;
            var keys = Autopilot.Keys(s, 0f, 5000f, false, 60f, gears: 4);
            Assert.That(keys, Does.Contain(Autopilot.Clutch));
            Assert.That(keys, Does.Not.Contain(Autopilot.Throttle), "the gas off for the shift");
            Assert.That(keys, Does.Not.Contain(Autopilot.ShiftUp), "the clutch not down yet");
            s.ClutchHeld = 0.35f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 60f, gears: 4), Does.Contain(Autopilot.ShiftUp));
            s.ClutchHeld = 0.6f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 60f, gears: 4), Does.Not.Contain(Autopilot.ShiftUp), "let go, so a retry is a new press");
            s.ClutchHeld = 1.32f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 60f, gears: 4), Does.Contain(Autopilot.ShiftUp), "again a second on");
            s.Rpm = 1000f;
            s.ClutchHeld = 0.35f;
            Assert.That(Autopilot.Keys(s, 0f, 5000f, false, 60f, gears: 4), Does.Contain(Autopilot.ShiftDown));
        }
    }
}
