using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class JointBraceTests
    {
        sealed class Joint
        {
            public string Name;
            public float Force, Torque;
            public override string ToString() => Name;
        }

        const float Inf = float.PositiveInfinity;

        static bool Brace(JointBrace<Joint> brace, Joint j, float now)
        {
            float f = j.Force, t = j.Torque;
            bool braced = brace.Brace(j, now, ref f, ref t);
            j.Force = f;
            j.Torque = t;
            return braced;
        }

        static int Tick(JointBrace<Joint> brace, float now) =>
            brace.Tick(now, (j, force, torque) =>
            {
                j.Force = JointHold<Joint>.Back(j.Force, force);
                j.Torque = JointHold<Joint>.Back(j.Torque, torque);
            });

        [Test]
        public void ABracedJointIsUnbreakableUntilItsBreakForceGoesBack()
        {
            var brace = new JointBrace<Joint>();
            var battery = new Joint { Name = "battery", Force = 400f, Torque = 400f };
            Assert.That(Brace(brace, battery, 10f), Is.True);
            Assert.That(battery.Force, Is.EqualTo(Inf));
            Assert.That(battery.Torque, Is.EqualTo(Inf));
            Assert.That(brace.Active, Is.True);
            Assert.That(Tick(brace, 10f + JointBrace<Joint>.Seconds / 2f), Is.EqualTo(0));
            Assert.That(battery.Force, Is.EqualTo(Inf));
            Assert.That(Tick(brace, 10f + JointBrace<Joint>.Seconds), Is.EqualTo(1));
            Assert.That(battery.Force, Is.EqualTo(400f));
            Assert.That(battery.Torque, Is.EqualTo(400f));
            Assert.That(brace.Active, Is.False);
            Assert.That(brace.Count, Is.EqualTo(0));
            Assert.That(Tick(brace, 20f), Is.EqualTo(0), "put back once");
        }

        [Test]
        public void SomeoneElsesUnbreakableJointStaysUnbreakable()
        {
            var brace = new JointBrace<Joint>();
            var seat = new Joint { Name = "driver seat", Force = Inf, Torque = Inf };
            Assert.That(Brace(brace, seat, 0f), Is.False, "nothing to set");
            Tick(brace, 5f);
            Assert.That(seat.Force, Is.EqualTo(Inf));
            Assert.That(seat.Torque, Is.EqualTo(Inf));
        }

        [Test]
        public void AHoldLettingGoDuringTheBraceIsHeldOnThenGetsItsValue()
        {
            // SatsumaHold holds the bolted door; Skyrim takes the player back, and it puts MSC's 32000 back in the
            // middle of the brace. The brace holds it on, and the door breaks at 32000 once it is over.
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = Inf, Torque = Inf };
            Brace(brace, door, 0f);
            door.Force = door.Torque = 32000f;
            float f = door.Force, t = door.Torque;
            Assert.That(brace.Keep(door, ref f, ref t), Is.True);
            door.Force = f;
            door.Torque = t;
            Assert.That(door.Force, Is.EqualTo(Inf));
            Tick(brace, 1f);
            Assert.That(door.Force, Is.EqualTo(32000f));
            Assert.That(door.Torque, Is.EqualTo(32000f));
        }

        [Test]
        public void ABracedJointHandedOverIsNotPutBack()
        {
            // The car settles while braced: SatsumaHold takes the door over with what it had before the brace.
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = 0f, Torque = 0f };
            Brace(brace, door, 0f);
            Assert.That(brace.Forget(door, out var force, out var torque), Is.True);
            Assert.That(force, Is.EqualTo(0f));
            Assert.That(torque, Is.EqualTo(0f));
            Assert.That(brace.Forget(door, out force, out torque), Is.False, "once");
            Assert.That(Tick(brace, 1f), Is.EqualTo(0));
            Assert.That(door.Force, Is.EqualTo(Inf), "the other hold's to put back");
        }

        [Test]
        public void AHalfUnbreakableJointKeepsItsUnbreakableHalf()
        {
            var brace = new JointBrace<Joint>();
            var hinge = new Joint { Name = "hinge", Force = Inf, Torque = 140f };
            Assert.That(Brace(brace, hinge, 0f), Is.True);
            Assert.That(hinge.Torque, Is.EqualTo(Inf));
            Tick(brace, 1f);
            Assert.That(hinge.Force, Is.EqualTo(Inf));
            Assert.That(hinge.Torque, Is.EqualTo(140f));
        }

        [Test]
        public void ALaterBatchKeepsTheFirstValueAndPushesTheEndOn()
        {
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = 32000f, Torque = 32000f };
            var hubcap = new Joint { Name = "hubcap", Force = 50f, Torque = Inf };
            Brace(brace, door, 0f);
            // The second batch sees the door already braced (Infinity): nothing to set, and what goes back is still 32000.
            Assert.That(Brace(brace, door, 0.4f), Is.False);
            Assert.That(Brace(brace, hubcap, 0.4f), Is.True);
            Assert.That(Tick(brace, JointBrace<Joint>.Seconds), Is.EqualTo(0), "the second batch's brace lasts");
            Assert.That(Tick(brace, 0.4f + JointBrace<Joint>.Seconds), Is.EqualTo(2));
            Assert.That(door.Force, Is.EqualTo(32000f));
            Assert.That(hubcap.Force, Is.EqualTo(50f));
            Assert.That(hubcap.Torque, Is.EqualTo(Inf), "an unbreakable torque stays so");
        }

        [Test]
        public void AValueSetMeanwhileIsWhatGoesBack()
        {
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = 8000f, Torque = 8000f };
            Brace(brace, door, 0f);
            // A bolt turned: MSC set the door's break force again. Keep holds it and remembers MSC's.
            door.Force = door.Torque = 16000f;
            float f = door.Force, t = door.Torque;
            Assert.That(brace.Keep(door, ref f, ref t), Is.True);
            door.Force = f;
            door.Torque = t;
            Assert.That(door.Force, Is.EqualTo(Inf));
            f = door.Force;
            t = door.Torque;
            Assert.That(brace.Keep(door, ref f, ref t), Is.False, "nothing to do while it is held");
            Tick(brace, 1f);
            Assert.That(door.Force, Is.EqualTo(16000f));
        }

        [Test]
        public void AValueSetAsTheBraceEndsStays()
        {
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = 32000f, Torque = 32000f };
            Brace(brace, door, 0f);
            // When the brace ends, a value under Unbreakable set meanwhile stays (JointHold.Back): here the joint is at
            // Infinity, so the brace's value goes back.
            Tick(brace, 1f);
            Assert.That(door.Force, Is.EqualTo(32000f));
            Brace(brace, door, 2f);
            door.Force = 30000f;  // set in the frame the brace ends, before Keep saw it
            Tick(brace, 3f);
            Assert.That(door.Force, Is.EqualTo(30000f));
        }

        [Test]
        public void TheOthersGoBackWhenOneIsHandedOver()
        {
            var brace = new JointBrace<Joint>();
            var door = new Joint { Name = "door", Force = 0f, Torque = 0f };
            var battery = new Joint { Name = "battery", Force = 400f, Torque = 400f };
            Brace(brace, door, 0f);
            Brace(brace, battery, 0f);
            Assert.That(brace.Forget(door, out _, out _), Is.True);
            Assert.That(brace.Count, Is.EqualTo(1));
            Assert.That(brace.Active, Is.True);
            Assert.That(Tick(brace, 1f), Is.EqualTo(1));
            Assert.That(battery.Force, Is.EqualTo(400f));
            Assert.That(door.Force, Is.EqualTo(Inf), "the other hold's to put back");
            Assert.That(brace.Active, Is.False);
        }

        [Test]
        public void KeepIgnoresAJointNotBraced()
        {
            var brace = new JointBrace<Joint>();
            float f = 10f, t = 10f;
            Assert.That(brace.Keep(new Joint(), ref f, ref t), Is.False);
            Assert.That(f, Is.EqualTo(10f));
        }
    }
}
