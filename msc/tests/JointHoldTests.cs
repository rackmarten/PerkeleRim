using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class JointHoldTests
    {
        sealed class Joint
        {
            public string Name;
            public float Force, Torque;
            public override string ToString() => Name;
        }

        const float Inf = float.PositiveInfinity;

        static JointHold<Joint>.Change Keep(JointHold<Joint> hold, Joint j, bool tight)
        {
            float f = j.Force, t = j.Torque;
            var change = hold.Keep(j, tight, ref f, ref t);
            j.Force = f;
            j.Torque = t;
            return change;
        }

        [Test]
        public void APartIsTightWithEveryBoltAllTheWayIn()
        {
            // The door: MSC counts it bolted at 28, its four bolts at 8 each make 32.
            Assert.That(JointHold<Joint>.AllTight(32f, 28f, new[] { 8, 8, 8, 8 }), Is.True);
            // Bolted as far as MSC goes (28 of 32), but a bolt is half out: it keeps MSC's break force.
            Assert.That(JointHold<Joint>.AllTight(28f, 28f, new[] { 8, 8, 8, 4 }), Is.False);
            // Not bolted at all.
            Assert.That(JointHold<Joint>.AllTight(10f, 28f, new[] { 8, 2, 0, 0 }), Is.False);
            // A part whose bolts aren't its own children (the engine block's mounts) goes by its BoltCheck alone.
            Assert.That(JointHold<Joint>.AllTight(2f, 2f, new int[0]), Is.True);
            Assert.That(JointHold<Joint>.AllTight(2f, 2f, null), Is.True);
            Assert.That(JointHold<Joint>.AllTight(1f, 2f, null), Is.False);
            // No BoltedYES read (no BoltCheck values): never held.
            Assert.That(JointHold<Joint>.AllTight(0f, 0f, new[] { 8 }), Is.False);
        }

        [Test]
        public void ABoltedPartIsHeldAndALooseOneKeepsMscsBreakForce()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 3200f, Torque = Inf };
            var fender = new Joint { Name = "fender", Force = 1500f, Torque = Inf };

            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.Held));
            Assert.That(door.Force, Is.EqualTo(Inf));
            Assert.That(door.Torque, Is.EqualTo(Inf));
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.None));
            Assert.That(fender.Force, Is.EqualTo(1500f), "a part with a bolt out still breaks as in MSC");
            Assert.That(hold.HeldCount, Is.EqualTo(1));

            // Held, frame after frame: nothing new.
            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.None));
            Assert.That(door.Force, Is.EqualTo(Inf));
        }

        [Test]
        public void WhatMscSetsWhileHeldIsWhatGoesBack()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 2800f, Torque = 500f };
            Keep(hold, door, true);
            // A bolt turned in further: MSC's BoltCheck sets Tightness x 1000 again.
            door.Force = 3200f;
            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.HeldAgain));
            Assert.That(door.Force, Is.EqualTo(Inf));
            Assert.That(hold.Wanted(door, out var f, out var t), Is.True);
            Assert.That(f, Is.EqualTo(3200f));
            Assert.That(t, Is.EqualTo(500f));

            var put = new Dictionary<Joint, float[]>();
            Assert.That(hold.Release((j, force, torque) => put[j] = new[] { force, torque }), Is.EqualTo(1));
            Assert.That(put[door], Is.EqualTo(new[] { 3200f, 500f }));
            Assert.That(hold.Count, Is.EqualTo(0));
        }

        [Test]
        public void ABoltTurnedOutLetsGoOfThePart()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 3200f, Torque = Inf };
            Keep(hold, door, true);
            // A bolt turned out without MSC setting a new break force: the last one MSC set goes back on.
            Assert.That(Keep(hold, door, false), Is.EqualTo(JointHold<Joint>.Change.LetGo));
            Assert.That(door.Force, Is.EqualTo(3200f));
            Assert.That(door.Torque, Is.EqualTo(Inf));
            // Then MSC sets its own (Tightness x 1000) as it unbolts: left alone.
            door.Force = 2400f;
            Assert.That(Keep(hold, door, false), Is.EqualTo(JointHold<Joint>.Change.None));
            Assert.That(door.Force, Is.EqualTo(2400f));
            Assert.That(hold.HeldCount, Is.EqualTo(0));
            // Turned tight again: held, and 2400 is what goes back.
            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.Held));
            Assert.That(hold.Wanted(door, out var f, out _), Is.True);
            Assert.That(f, Is.EqualTo(2400f));
        }

        [Test]
        public void ReleasePutsBackOnlyTheHeldOnesAndForgetsAll()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 3200f, Torque = Inf };
            var hood = new Joint { Name = "hood", Force = 2000f, Torque = 900f };
            var fender = new Joint { Name = "fender", Force = 1500f, Torque = Inf };
            Keep(hold, door, true);
            Keep(hold, hood, true);
            Keep(hold, fender, false);
            var put = new List<string>();
            int n = hold.Release((j, force, torque) => { j.Force = force; j.Torque = torque; put.Add(j.Name); });
            Assert.That(n, Is.EqualTo(2));
            Assert.That(put, Is.EquivalentTo(new[] { "door", "hood" }));
            Assert.That(door.Force, Is.EqualTo(3200f));
            Assert.That(hood.Force, Is.EqualTo(2000f));
            Assert.That(hood.Torque, Is.EqualTo(900f));
            Assert.That(fender.Force, Is.EqualTo(1500f));
            Assert.That(hold.Count, Is.EqualTo(0));
            Assert.That(hold.Knows(door), Is.False);
            // Released twice (Skyrim took the player back, then MSC saved): nothing more to put back.
            Assert.That(hold.Release((j, force, torque) => Assert.Fail("nothing held")), Is.EqualTo(0));
        }

        [Test]
        public void AReleasedJointKeepsAValueMscSetInTheSameFrame()
        {
            // Held: the joint has the hold's infinity, MSC's 3200 goes back.
            Assert.That(JointHold<Joint>.Back(Inf, 3200f), Is.EqualTo(3200f));
            Assert.That(JointHold<Joint>.Back(float.MaxValue, 3200f), Is.EqualTo(3200f));
            // A bolt turned out in the frame the hold ends: MSC's new 2400 stays.
            Assert.That(JointHold<Joint>.Back(2400f, 3200f), Is.EqualTo(2400f));
        }

        [Test]
        public void AJointGoneIsForgottenWithNothingToPutBack()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 3200f, Torque = Inf };
            Keep(hold, door, true);
            hold.Forget(door);
            Assert.That(hold.Count, Is.EqualTo(0));
            Assert.That(hold.Release((j, force, torque) => Assert.Fail("forgotten")), Is.EqualTo(0));
        }

        static bool Settle(JointHold<Joint> hold, Joint j)
        {
            float f = j.Force, t = j.Torque;
            bool held = hold.Settle(j, ref f, ref t);
            j.Force = f;
            j.Torque = t;
            return held;
        }

        static void PutBack(JointHold<Joint> hold) =>
            hold.Release((j, force, torque) => { j.Force = JointHold<Joint>.Back(j.Force, force); j.Torque = JointHold<Joint>.Back(j.Torque, torque); });

        [Test]
        public void ALoosePartIsHeldWhileItsCarSettlesThenBreaksAsInMsc()
        {
            // Every bolt out: MSC breaks it at 0, so waking the car shook it off.
            var hold = new JointHold<Joint>();
            var fender = new Joint { Name = "fender", Force = 0f, Torque = Inf };
            Assert.That(Settle(hold, fender), Is.True);
            Assert.That(fender.Force, Is.EqualTo(Inf));
            Assert.That(hold.IsSettling(fender), Is.True);
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.None), "still settling");
            Assert.That(fender.Force, Is.EqualTo(Inf));

            hold.Settled();
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.LetGo));
            Assert.That(fender.Force, Is.EqualTo(0f));
            Assert.That(fender.Torque, Is.EqualTo(Inf));
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.None));
        }

        [Test]
        public void BoltedWhileSettlingItGoesBackAsMscLastSetIt()
        {
            var hold = new JointHold<Joint>();
            var door = new Joint { Name = "door", Force = 0f, Torque = Inf };
            var fender = new Joint { Name = "fender", Force = 0f, Torque = Inf };
            Settle(hold, door);
            Settle(hold, fender);

            // The player bolts the door all the way in and the fender half way: MSC sets their break forces.
            door.Force = 32000f;
            fender.Force = 8000f;
            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.HeldAgain));
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.HeldAgain));
            Assert.That(door.Force, Is.EqualTo(Inf));
            Assert.That(fender.Force, Is.EqualTo(Inf));

            // Settled again (a second call meanwhile records nothing older).
            Settle(hold, fender);
            hold.Settled();
            Assert.That(Keep(hold, door, true), Is.EqualTo(JointHold<Joint>.Change.None), "tight: still held");
            Assert.That(door.Force, Is.EqualTo(Inf));
            Assert.That(Keep(hold, fender, false), Is.EqualTo(JointHold<Joint>.Change.LetGo));
            Assert.That(fender.Force, Is.EqualTo(8000f), "MSC's latest, not the 0 seen when it was called");

            // The hand-back: the door gets MSC's 32000, not the 0 it had when the car was called.
            PutBack(hold);
            Assert.That(door.Force, Is.EqualTo(32000f));
            Assert.That(fender.Force, Is.EqualTo(8000f));
        }

        [Test]
        public void ASaveOrTheHandBackWhileSettlingPutsMscsValuesBack()
        {
            foreach (var bolted in new[] { false, true })
            {
                var hold = new JointHold<Joint>();
                var door = new Joint { Name = "door", Force = 32000f, Torque = Inf };
                var bumper = new Joint { Name = "bumper", Force = 0f, Torque = Inf };
                if (bolted) Keep(hold, door, true);
                Settle(hold, door);
                Settle(hold, bumper);
                Assert.That(door.Force, Is.EqualTo(Inf));

                // MSC saves (SatsumaHold.Saving) or Skyrim takes the player back: the same Release.
                PutBack(hold);
                Assert.That(door.Force, Is.EqualTo(32000f));
                Assert.That(bumper.Force, Is.EqualTo(0f));
                Assert.That(hold.IsSettling(bumper), Is.False);
                Assert.That(hold.Count, Is.EqualTo(0));

                // Settled after it: nothing left to let go of, nothing held again.
                hold.Settled();
                Assert.That(Keep(hold, bumper, false), Is.EqualTo(JointHold<Joint>.Change.None));
                Assert.That(bumper.Force, Is.EqualTo(0f));
            }
        }

        [Test]
        public void SomeoneElsesUnbreakableJointIsLeftAlone()
        {
            // DeathGuard's driver seat: unbreakable, not known here.
            var hold = new JointHold<Joint>();
            var seat = new Joint { Name = "seat", Force = Inf, Torque = Inf };
            Assert.That(Settle(hold, seat), Is.False);
            Assert.That(hold.Knows(seat), Is.False);
            Assert.That(hold.Release((j, force, torque) => Assert.Fail("not ours")), Is.EqualTo(0));
        }
    }
}
