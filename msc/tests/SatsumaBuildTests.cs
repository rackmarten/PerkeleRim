using System.Linq;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaBuildTests
    {
        static SatsumaBuild.Empty Empty(int id, string trigger, string part) => new SatsumaBuild.Empty { Id = id, Trigger = trigger, Part = part };

        [Test]
        public void APlaceWhosePartFellOffGetsOneMoreTryThenNone()
        {
            var build = new SatsumaBuild();
            Assert.That(build.ShouldTry(1));
            build.Tried(1, SatsumaBuild.Outcome.On);
            // Its part lies loose again: it fell off (clipped into the stand, or MSC let it go). Once more, after the bolting.
            Assert.That(build.ShouldTry(1));
            Assert.That(build.WhyEmpty(1), Is.EqualTo("fell off after going on"));
            build.Tried(1, SatsumaBuild.Outcome.On);
            // Off again: putting it back would never end.
            Assert.That(build.ShouldTry(1), Is.False);
            Assert.That(build.ShouldTry(1), Is.False);
            Assert.That(build.WhyEmpty(1), Is.EqualTo("fell off after going on"));
            Assert.That(build.PutOn, Is.EqualTo(2));
        }

        [Test]
        public void APartThatWentOnAndIsGoneFromNearTheCarFellOff()
        {
            var build = new SatsumaBuild();
            build.Tried(5, SatsumaBuild.Outcome.On);
            // Never seen loose again (it rolled away, or fell in the last pass): still not "no part".
            Assert.That(build.WhyEmpty(5), Is.EqualTo("fell off after going on"));
        }

        [Test]
        public void TheLatestTrySaysWhyAPlaceIsEmpty()
        {
            var build = new SatsumaBuild();
            build.Tried(7, SatsumaBuild.Outcome.On);
            Assert.That(build.ShouldTry(7), "fell off: one more try");
            build.Tried(7, SatsumaBuild.Outcome.Dropped);
            Assert.That(build.WhyEmpty(7), Does.StartWith("MSC dropped it"));
        }

        [Test]
        public void APartMscDroppedIsTriedAgainAfterTheBolting()
        {
            var build = new SatsumaBuild();
            build.Tried(2, SatsumaBuild.Outcome.Dropped);
            Assert.That(build.WhyEmpty(2), Does.StartWith("MSC dropped it"));
            Assert.That(build.ShouldTry(2), "next pass: what it hangs on may be bolted now");
            build.Tried(2, SatsumaBuild.Outcome.On);
            Assert.That(build.PutOn, Is.EqualTo(1));
        }

        [Test]
        public void APlaceWaitingForWhatItHangsOnSaysSoAndKeepsItsTries()
        {
            var build = new SatsumaBuild();
            build.Tried(6, SatsumaBuild.Outcome.Waiting, "Subframe");
            Assert.That(build.WhyEmpty(6), Is.EqualTo("waits for Subframe to be on and bolted"));
            Assert.That(build.ShouldTry(6));
            Assert.That(build.PutOn, Is.EqualTo(0));
        }

        [Test]
        public void APartLeftInTheHandSaysWhereItsFsmStayed()
        {
            var build = new SatsumaBuild();
            build.Tried(3, SatsumaBuild.Outcome.StayedInHand, "its FSM in Wait for assembly");
            Assert.That(build.WhyEmpty(3), Is.EqualTo("it stayed in the hand (its FSM in Wait for assembly)"));
            Assert.That(build.WhyEmpty(99), Is.EqualTo(SatsumaBuild.NoPart), "never tried: its part was nowhere near");
        }

        [Test]
        public void TheSummaryGroupsTheEmptyPlacesByWhyTheMissingPartsLast()
        {
            var build = new SatsumaBuild();
            build.Tried(1, SatsumaBuild.Outcome.On);
            build.Tried(2, SatsumaBuild.Outcome.Dropped);
            build.Tried(3, SatsumaBuild.Outcome.Dropped);
            var lines = build.Summary(new[]
            {
                Empty(4, "trigger_spoiler", "spoiler(Clone)"),
                Empty(2, "trigger_shock_fl", "shock fl(Clone)"),
                Empty(1, "trigger_door_left", "door left(Clone)"),
                Empty(3, "trigger_shock_fr", "shock fr(Clone)"),
            });
            Assert.That(lines, Is.EqualTo(new[]
            {
                "2 MSC dropped it (what it hangs on isn't on or bolted): trigger_shock_fl, trigger_shock_fr",
                "1 fell off after going on: trigger_door_left",
                "1 no part lies near the car: trigger_spoiler (spoiler(Clone))",
            }));
            Assert.That(build.Summary(Enumerable.Empty<SatsumaBuild.Empty>()), Is.Empty);
        }

        [Test]
        public void APlaceWithItsPartInIsntEmptyWhateverItsTriggerShows()
        {
            Assert.That(SatsumaBuild.AlreadyOn(true, 1, false), Is.True, "its own database entry installed");
            Assert.That(SatsumaBuild.AlreadyOn(null, 0, true), Is.True, "the battery: no db_ThisPart, but its Part hangs on the car with the trigger still active");
            Assert.That(SatsumaBuild.AlreadyOn(false, 1, false), Is.False);
            Assert.That(SatsumaBuild.AlreadyOn(null, 0, false), Is.False);
            Assert.That(SatsumaBuild.AlreadyOn(true, 4, false), Is.False, "an entry four places share (the hubcaps): installed after the first, the rest still empty");
            Assert.That(SatsumaBuild.AlreadyOn(true, 4, true), Is.True, "a sharing place whose own part is on the car");
            Assert.That(SatsumaBuild.AlreadyOn(true, 0, false), Is.False, "places not counted (outside full): only the part on the car says so");
        }

        [Test]
        public void APartLeftInItsTrayAfterItsRemovePartLiesOnTheCarLoose()
        {
            Assert.That(SatsumaBuild.LyingOnCar(true, true, false), Is.True, "the playtest's battery: tag PART, its body, no joint, under pivot_battery");
            Assert.That(SatsumaBuild.LyingOnCar(false, true, true), Is.False, "a fitted battery: Untagged, on its joint");
            Assert.That(SatsumaBuild.LyingOnCar(true, true, true), Is.False, "a part MSC just hung on a joint, its tag not yet changed");
            Assert.That(SatsumaBuild.LyingOnCar(false, false, false), Is.False, "a part fitted rigidly (a headlight: Untagged, no body)");
            Assert.That(SatsumaBuild.LyingOnCar(true, false, false), Is.False, "no body: not a loose part");
        }

        [Test]
        public void AnInstalledPartAwayFromItsPivotIsHalfMounted()
        {
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, true, true, 0f), Is.False, "a headlight right on its pivot");
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, true, false, 2.1f), Is.True, "the playtest's headlights: installed, 2 m behind the car");
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, true, true, 2.1f), Is.True, "still under its pivot but moved off it");
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, true, false, 0f), Is.True, "unhung from its pivot");
            Assert.That(SatsumaBuild.OffItsPlace(false, 1, true, false, 2.1f), Is.False, "not installed: a loose part, the pass fits it anyway");
            Assert.That(SatsumaBuild.OffItsPlace(true, 4, true, false, 2.1f), Is.False, "an entry four places share (the hubcaps): which part is whose isn't known");
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, false, false, 2.1f), Is.False, "a part on a joint (a door) swings off its pivot by design");
            Assert.That(SatsumaBuild.OffItsPlace(true, 1, true, true, SatsumaBuild.OffPivotMeters), Is.False, "at the tolerance");
        }

        [Test]
        public void UnderBoltedNamesEachPartWithBoltsStillOut()
        {
            Assert.That(SatsumaBuild.UnderBolted(new[] { "gearbox(Clone)" }, new[] { 7 }, new[] { 7 }), Is.EqualTo("none"));
            Assert.That(SatsumaBuild.UnderBolted(new[] { "gearbox(Clone)", "clutch cover plate(Clone)", "camshaft(Clone)" }, new[] { 7, 0, 1 }, new[] { 7, 6, 2 }),
                Is.EqualTo("clutch cover plate(Clone) 0/6, camshaft(Clone) 1/2"), "the in-game miss: the cover plate's six under the gearbox");
            Assert.That(SatsumaBuild.UnderBolted(new string[0], new int[0], new int[0]), Is.EqualTo("none"));
        }

        [Test]
        public void TheCamshaftIsTimedAtZeroAsCombustionReadsIt()
        {
            Assert.That(SatsumaBuild.CamshaftTimed(0f));
            Assert.That(SatsumaBuild.CamshaftTimed(1f), "its FloatCompare's tolerance");
            Assert.That(SatsumaBuild.CamshaftTimed(5f), Is.False, "spits");
            Assert.That(SatsumaBuild.CamshaftTimed(-5f), Is.False, "backfires");
            Assert.That(SatsumaBuild.CamshaftTimed(95f), Is.False, "the in-game try: the starter save's gear at 95, the rocker shaft worn through in seconds");
            Assert.That(SatsumaBuild.CamshaftTimed(360f), Is.False, "a full turn reads 360, not 0, to Combustion");
            Assert.That(SatsumaBuild.CamshaftTurns * 5, Is.GreaterThanOrEqualTo(360), "a whole round of the gear");
        }

        [Test]
        public void ValvesTurnTowardTheMiddleOfWhatValvesReads()
        {
            Assert.That(SatsumaBuild.ValveTarget("cyl1intake"), Is.EqualTo(7f));
            Assert.That(SatsumaBuild.ValveTarget("cyl3exhaust"), Is.EqualTo(6f));
            Assert.That(float.IsNaN(SatsumaBuild.ValveTarget("cyl3")), "neither: left alone");
            Assert.That(SatsumaBuild.ValveTurn("cyl3exhaust", 6.49f), Is.EqualTo("TIGHTEN"), "TIGHTEN takes 0.3 off");
            Assert.That(SatsumaBuild.ValveTurn("cyl1intake", 4f), Is.EqualTo("UNTIGHTEN"), "spits: opened up");
            Assert.That(SatsumaBuild.ValveTurn("cyl1intake", 7.1f), Is.Null);
            Assert.That(SatsumaBuild.ValveTurn("cyl3", 1f), Is.Null);
            // Every start in the bolt's range (3 to 9) settles inside Valves' window in ValveTurns turns, never swinging past it.
            foreach (var valve in new[] { "cyl2intake", "cyl2exhaust" })
                for (float v = 3f; v <= 9f; v += 0.07f)
                {
                    float x = v;
                    int turns = 0;
                    string turn;
                    while ((turn = SatsumaBuild.ValveTurn(valve, x)) != null && turns++ < SatsumaBuild.ValveTurns)
                        x += turn == "TIGHTEN" ? -SatsumaBuild.ValveStep : SatsumaBuild.ValveStep;
                    float t = SatsumaBuild.ValveTarget(valve);
                    Assert.That(turn, Is.Null, $"{valve} from {v}");
                    Assert.That(x, Is.InRange(t - 0.5f, t + 0.5f), $"{valve} from {v}");
                }
        }

        [Test]
        public void SparkTimingTurnsJustShortOfAdvanced()
        {
            Assert.That(SatsumaBuild.SparkTurn(13.1f), Is.EqualTo("CLOCKWISE"), "the starter save's: 87 % of the power");
            Assert.That(SatsumaBuild.SparkTurn(18f), Is.EqualTo("COUNTERWISE"), "pinging");
            Assert.That(SatsumaBuild.SparkTurn(14.6f), Is.Null);
            for (float a = 0f; a <= 20f; a += 0.13f)
            {
                float x = a;
                int turns = 0;
                string turn;
                while ((turn = SatsumaBuild.SparkTurn(x)) != null && turns++ < SatsumaBuild.SparkTurns)
                    x += turn == "CLOCKWISE" ? SatsumaBuild.SparkStep : -SatsumaBuild.SparkStep;
                Assert.That(turn, Is.Null, $"from {a}");
                Assert.That(x, Is.InRange(14f, 15f), $"from {a}: inside Combustion's 5 to 15, never over");
            }
        }
    }
}
