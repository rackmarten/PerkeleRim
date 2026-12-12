using System;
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
            float jack = BuildGuard.UprightHeight(BuildGuard.JackHeight(5f, -0.1f, 0.2715f), 5f, -0.3f);
            Assert.That(jack, Is.EqualTo(BuildGuard.JackHeight(5f, -0.1f, 0.2715f)).Within(1e-4f));
            // The rays found only the pit's floor, 1.5 m down: its belly is still held over the floor it lay on.
            jack = BuildGuard.UprightHeight(BuildGuard.JackHeight(3.5f, -0.1f, 0.2715f), 5f, -0.4f);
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
        public void ALevelCarIsLiftedStraightATiltedOneHigherToLevelIt()
        {
            Assert.That(BuildGuard.LevelRise(1f), Is.EqualTo(0f).Within(1e-4f));
            // 5 degrees: one end turns down about 18 cm as it is levelled.
            Assert.That(BuildGuard.LevelRise(0.9962f), Is.EqualTo(BuildGuard.HalfLength * 0.0872f).Within(2e-3f));
            Assert.That(BuildGuard.LevelRise(0.5f), Is.EqualTo(BuildGuard.MaxLevelRise));
            // No rise: straight up to its height, then levelled there (nothing left to come down).
            float y, turn;
            BuildGuard.TurnPath(1f / 3f, 10f, 10.4f, 0f, out y, out turn);
            Assert.That(y, Is.EqualTo(10.4f).Within(1e-4f));
            Assert.That(turn, Is.EqualTo(0f).Within(1e-4f));
            BuildGuard.TurnPath(1f, 10f, 10.4f, 0f, out y, out turn);
            Assert.That(y, Is.EqualTo(10.4f).Within(1e-4f));
            Assert.That(turn, Is.EqualTo(1f));
            // The rolled car's path is the same with UprightRise.
            float y2, turn2;
            BuildGuard.UprightPath(0.5f, 10f, 10.4f, out y, out turn);
            BuildGuard.TurnPath(0.5f, 10f, 10.4f, BuildGuard.UprightRise, out y2, out turn2);
            Assert.That(y, Is.EqualTo(y2));
            Assert.That(turn, Is.EqualTo(turn2));
        }

        [Test]
        public void TheHoldLiftsFromTheGroundUnderItsWheelPlacesNotThePitFloor()
        {
            // Over the bay's pit: the wheel places' ground is the floor at 5, the ray from the middle found the pit at 3.5.
            float jack = BuildGuard.JackHeight(5f, -0.1f, 0.2715f);
            float over = BuildGuard.HoldHeight(jack, 4.7f, -0.3f, 4.9f, false);
            Assert.That(over, Is.EqualTo(jack).Within(1e-4f));
            Assert.That(over - 0.2715f + -0.1f, Is.EqualTo(5f + BuildGuard.HubClearance).Within(1e-4f));
            // Up on something higher already: never pushed down into it.
            Assert.That(BuildGuard.HoldHeight(jack, 4.7f, -0.3f, 6f, false), Is.EqualTo(6f));
            // Rolled: stood upright at its height wherever its origin lay, its belly never under the floor it lay on.
            Assert.That(BuildGuard.HoldHeight(jack, 5f, -0.3f, 6f, true), Is.EqualTo(BuildGuard.UprightHeight(jack, 5f, -0.3f)).Within(1e-4f));
            Assert.That(BuildGuard.HoldHeight(BuildGuard.JackHeight(3.5f, -0.1f, 0.2715f), 5f, -0.6f, 5.2f, true), Is.EqualTo(5f + BuildGuard.HubClearance + 0.6f).Within(1e-4f));
        }

        [Test]
        public void OnASlopeTheGroundUnderItsWheelsIsAPlaneItIsHeldTiltedTo()
        {
            // The bay's ramp: 7.3 degrees down along x, the wheel places 1.2 m either way along it and 0.65 m across.
            float slope = (float)Math.Tan(7.3 * Math.PI / 180.0);
            var x = new[] { -1.2f, -1.2f, 1.2f, 1.2f };
            var z = new[] { -0.65f, 0.65f, -0.65f, 0.65f };
            var y = new float[4];
            for (int i = 0; i < 4; i++) y[i] = 10f - slope * x[i];
            float a, b, c;
            Assert.That(BuildGuard.GroundPlane(x, y, z, out a, out b, out c));
            Assert.That(a, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(b, Is.EqualTo(-slope).Within(1e-4f));
            Assert.That(c, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(BuildGuard.PlaneDegrees(b, c), Is.EqualTo(7.3f).Within(1e-3f));
            // Level ground: a level plane.
            Assert.That(BuildGuard.GroundPlane(x, new[] { 5f, 5f, 5f, 5f }, z, out a, out b, out c));
            Assert.That(BuildGuard.PlaneDegrees(b, c), Is.EqualTo(0f).Within(1e-4f));
            // A rough road on the ramp: one place 0.24 m up on a stone, each place 0.06 m off the plane (5 cm fell back to
            // level). Still a plane, tipped a few degrees more with the stone (11.3 on the 7.3 ramp).
            for (int i = 0; i < 4; i++) y[i] = 10f - slope * x[i];
            y[0] += 0.24f;
            Assert.That(BuildGuard.GroundPlane(x, y, z, out a, out b, out c));
            Assert.That(BuildGuard.PlaneDegrees(b, c), Is.EqualTo(11.3f).Within(0.5f));
            // A tyre over the pit's edge, its ray finding the pit's floor: no plane, held level.
            Assert.That(BuildGuard.GroundPlane(x, new[] { 5f, 5f, 5f, 3.5f }, z, out a, out b, out c), Is.False);
            // A place not found (three points), or the points in a line: no plane either.
            Assert.That(BuildGuard.GroundPlane(new[] { -1.2f, 1.2f, 1.2f }, new[] { 5f, 5f, 5f }, new[] { 0f, -0.65f, 0.65f }, out a, out b, out c), Is.False);
            Assert.That(BuildGuard.GroundPlane(new[] { 0f, 0f, 0f, 0f }, new[] { 5f, 5f, 5f, 5f }, new[] { -1f, 0f, 1f, 2f }, out a, out b, out c), Is.False);
            // Steeper than MaxPlaneDegrees (a wall, a car's side): held level.
            float steep = (float)Math.Tan(20 * Math.PI / 180.0);
            for (int i = 0; i < 4; i++) y[i] = 10f - steep * x[i];
            Assert.That(BuildGuard.GroundPlane(x, y, z, out a, out b, out c), Is.False);
        }

        [Test]
        public void HeldTiltedEachHubHangsATyreAndClearanceOverTheGroundUnderIt()
        {
            // Turned with a 7.3 degree slope, the uphill hubs 0.15 m higher relative to the body's middle and the ground under
            // them 0.15 m higher too: every tyre the same clearance over its ground.
            var ground = new[] { 10.15f, 10.15f, 9.85f, 9.85f };
            var hubs = new[] { 0.05f, 0.05f, -0.25f, -0.25f };
            float y = BuildGuard.JackHeight(ground, hubs, 0.2715f);
            for (int i = 0; i < 4; i++)
                Assert.That(y + hubs[i] - 0.2715f - ground[i], Is.EqualTo(BuildGuard.HubClearance).Within(1e-4f));
            // Uneven: the one that needs it highest decides, the others hang a little more.
            ground[0] = 10.2f;
            Assert.That(BuildGuard.JackHeight(ground, hubs, 0.2715f), Is.EqualTo(BuildGuard.JackHeight(10.2f, 0.05f, 0.2715f)).Within(1e-4f));
        }

        [Test]
        public void TheGroundComingUpOrTiltingIsActedOnOnlyOnceTwoLooksSaySo()
        {
            Assert.That(BuildGuard.Steady(1), Is.False);
            Assert.That(BuildGuard.Steady(BuildGuard.SteadyChecks));
        }

        [Test]
        public void TheHoldLetsGoOnceTheBuildStopsSteppingButNotInMscsPause()
        {
            Assert.That(BuildGuard.HoldOn(100f, 99f, 5f, 60, false));
            Assert.That(BuildGuard.HoldOn(100f, 94f, 5f, 300, false), Is.False);
            // A build that ended (buildingAt back at -10) or never stepped.
            Assert.That(BuildGuard.HoldOn(100f, -10f, 5f, 300, false), Is.False);
            // MSC's pause: its physics steps every few minutes, the build with them.
            Assert.That(BuildGuard.HoldOn(100f, 20f, 5f, 300, true));
            // A hitch of over idle seconds in one frame: the build hasn't had the frames to step yet.
            Assert.That(BuildGuard.HoldOn(100f, 90f, 5f, 1, false));
            Assert.That(BuildGuard.HoldOn(100f, 90f, 5f, BuildGuard.IdleFrames, false), Is.False);
        }

        [Test]
        public void AHeldCarNudgedIsPutBackOneCarriedOffIsHeldWhereItWent()
        {
            Assert.That(BuildGuard.Moved(0f, 0.01f, 0f), Is.EqualTo(BuildGuard.Drift.None));
            Assert.That(BuildGuard.Moved(0.03f, 0f, 0f), Is.EqualTo(BuildGuard.Drift.PutBack));
            Assert.That(BuildGuard.Moved(0f, -0.4f, 0f), Is.EqualTo(BuildGuard.Drift.PutBack));
            // Straight down a long way: put away below the map (VehicleLink), held where it went.
            Assert.That(BuildGuard.Moved(0f, -3f, 0f), Is.EqualTo(BuildGuard.Drift.Rebase));
            Assert.That(BuildGuard.Moved(0f, 4000f, 0f), Is.EqualTo(BuildGuard.Drift.Rebase));
            Assert.That(BuildGuard.Moved(0.4f, 0f, 0.4f), Is.EqualTo(BuildGuard.Drift.Rebase));
        }

        [Test]
        public void TheHoldSaysOnlyItsFirstRepeatedLineSoABuildLogsFiveAtMost()
        {
            Assert.That(BuildGuard.SayRepeat(0));
            Assert.That(BuildGuard.SayRepeat(1), Is.False);
        }

        [Test]
        public void TheCarIsSetDownAtTheEndAndOffItsStandOnlyWithAllFourWheels()
        {
            Assert.That(BuildGuard.OffTheStand(0), Is.False);
            Assert.That(BuildGuard.OffTheStand(1), Is.False);
            Assert.That(BuildGuard.OffTheStand(3), Is.False);
            Assert.That(BuildGuard.OffTheStand(4));
        }

        [Test]
        public void ALetDownGivesUpOnlyWhenItsStepsRanOutStillLoweringOrLevelling()
        {
            Assert.That(BuildGuard.GaveUp(BuildGuard.LetDown.Lower));
            Assert.That(BuildGuard.GaveUp(BuildGuard.LetDown.Relevel));
            foreach (var letGo in new[] { BuildGuard.LetDown.LetGoTyres, BuildGuard.LetDown.LetGoFlags, BuildGuard.LetDown.LetGoSunk,
                         BuildGuard.LetDown.LetGoFloor, BuildGuard.LetDown.LetGoBelly })
                Assert.That(BuildGuard.GaveUp(letGo), Is.False, letGo.ToString());
        }

        static readonly float[] None = new float[0];

        [Test]
        public void TheCarIsLetGoOnceThreeTyresAreDownByTheirRaycastsWhateverTheFlagsSay()
        {
            Assert.That(BuildGuard.NextLetDown(new[] { 0.005f, 0.008f, 0.01f, 0.03f }, 4, 0, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.LetGoTyres));
            Assert.That(BuildGuard.NextLetDown(new[] { 0.48f, 0.48f, 0.49f, 0.5f }, 4, 4, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));   // four flagged, 48 cm up
            Assert.That(BuildGuard.NextLetDown(new[] { 0.02f, 0.02f, 0.03f, 0.04f }, 4, 4, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));
        }

        [Test]
        public void OneTyreSunkWithFewerDownTurnsTheCarLevelAgainThenLetsGo()
        {
            // The stand's let-down after a restart: two flagged, one tyre 3 cm in, the others up.
            var tipping = new[] { -0.03f, 0.005f, 0.04f, 0.06f };
            Assert.That(BuildGuard.NextLetDown(tipping, 4, 2, 0.34f, 0), Is.EqualTo(BuildGuard.LetDown.Relevel));
            Assert.That(BuildGuard.NextLetDown(tipping, 4, 2, 0.34f, 1), Is.EqualTo(BuildGuard.LetDown.Relevel));
            Assert.That(BuildGuard.NextLetDown(tipping, 4, 2, 0.34f, BuildGuard.MaxRelevels), Is.EqualTo(BuildGuard.LetDown.LetGoSunk));
            // Sunk with three down: down.
            Assert.That(BuildGuard.NextLetDown(new[] { -0.03f, 0.005f, 0.01f, 0.06f }, 4, 2, 0.34f, 0), Is.EqualTo(BuildGuard.LetDown.LetGoTyres));
        }

        [Test]
        public void ItIsLoweredPastItsFloorWhileFewerAreDownButNoFurtherThanPastFloor()
        {
            var up = new[] { 0.05f, 0.05f, 0.06f, 0.07f };
            Assert.That(BuildGuard.NextLetDown(up, 4, 0, 0f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));
            Assert.That(BuildGuard.NextLetDown(up, 4, 0, -0.1f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));
            Assert.That(BuildGuard.NextLetDown(up, 4, 0, -BuildGuard.PastFloor, 0), Is.EqualTo(BuildGuard.LetDown.LetGoFloor));
            Assert.That(BuildGuard.RoomToLower(4, 4, 0.2f), Is.EqualTo(0.2f + BuildGuard.PastFloor).Within(1e-6));
            Assert.That(BuildGuard.RoomToLower(2, 4, 0.2f), Is.EqualTo(0.2f).Within(1e-6));
        }

        [Test]
        public void WithTooFewReadingsTheFlagsDecideAsBefore()
        {
            Assert.That(BuildGuard.NextLetDown(None, 4, 3, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.LetGoFlags));
            Assert.That(BuildGuard.NextLetDown(None, 4, 2, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));
            Assert.That(BuildGuard.NextLetDown(new[] { 0.2f, 0.2f }, 4, 3, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));  // two read, clearly up
            Assert.That(BuildGuard.NextLetDown(new[] { -0.04f }, 4, 1, 0.3f, 0), Is.EqualTo(BuildGuard.LetDown.LetGoSunk));
            Assert.That(BuildGuard.NextLetDown(None, 4, -1, 0.001f, 0), Is.EqualTo(BuildGuard.LetDown.LetGoFloor));
            Assert.That(BuildGuard.NextLetDown(None, 4, -1, 0.1f, 0), Is.EqualTo(BuildGuard.LetDown.Lower));
        }

        [Test]
        public void ItIsRaisedFirstWhileATyreIsNearTheGroundByItsRaycast()
        {
            Assert.That(BuildGuard.RaiseFirst(new[] { 0.02f, 0.2f, 0.2f, 0.2f }, 4, 0));
            Assert.That(BuildGuard.RaiseFirst(new[] { 0.06f, 0.2f, 0.2f, 0.2f }, 4, 4), Is.False);  // the flags lag: clear by the rays
            Assert.That(BuildGuard.RaiseFirst(None, 4, 1));
            Assert.That(BuildGuard.RaiseFirst(None, 4, 0), Is.False);
        }

        [Test]
        public void ReleveledTheTyresAllHaveTheRoomAtItsMiddle()
        {
            // Rims at (+-0.65, +-1.2) about (10, 20); the room rising 2 cm per m across x.
            var x = new[] { 9.35f, 10.65f, 9.35f, 10.65f };
            var z = new[] { 18.8f, 18.8f, 21.2f, 21.2f };
            var room = new float[4];
            for (int i = 0; i < 4; i++) room[i] = 0.05f + 0.02f * (x[i] - 10f);
            float b, c, mid;
            Assert.That(BuildGuard.Relevel(x, room, z, 10f, 20f, out b, out c, out mid));
            Assert.That(b, Is.EqualTo(0.02f).Within(1e-4));
            Assert.That(c, Is.EqualTo(0f).Within(1e-4));
            Assert.That(mid, Is.EqualTo(0.05f).Within(1e-4));
            for (int i = 0; i < 4; i++) Assert.That(room[i] - (b * (x[i] - 10f) + c * (z[i] - 20f)), Is.EqualTo(mid).Within(1e-4));
            // Steeper than RelevelDegrees, or three read: left as it is.
            for (int i = 0; i < 4; i++) room[i] = 0.05f + 0.2f * (x[i] - 10f);
            Assert.That(BuildGuard.Relevel(x, room, z, 10f, 20f, out b, out c, out mid), Is.False);
            Assert.That(BuildGuard.Relevel(new[] { 9.35f, 10.65f, 9.35f }, new[] { 0f, 0f, 0f }, new[] { 18.8f, 18.8f, 21.2f }, 10f, 20f, out b, out c, out mid), Is.False);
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
