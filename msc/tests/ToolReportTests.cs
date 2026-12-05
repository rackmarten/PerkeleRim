using System;
using NUnit.Framework;
using PerkeleRim.Protocol;

namespace PerkeleRim.Tests
{
    public class ToolReportTests
    {
        static ToolReport Jack() => new ToolReport
        {
            Tool = Wire.ToolJack,
            Flags = Wire.ToolPlaced,
            Generation = 4,
            Position = new Vec3(14800f, -14300f, -4774f),
            Point = new Vec3(14820f, -14310f, -4770f),
            Heading = 1.2f,
            Lift = 0.15f,
        };

        [Test]
        public void RoundTrips()
        {
            var hoist = new ToolReport
            {
                Tool = Wire.ToolHoist, Flags = Wire.ToolPlaced | Wire.ToolHooked | Wire.ToolHookBolted, Generation = 2,
                Position = new Vec3(1f, 2f, 3f), Point = new Vec3(4f, 5f, 6f), Heading = -0.5f, Lift = 352f, Tightness = 16f, TightnessFull = 10f,
            };
            var payload = hoist.Encode();
            Assert.That(payload.Length, Is.EqualTo(ToolReport.Size));
            var back = ToolReport.Decode(payload, payload.Length);
            Assert.That(back, Is.Not.Null);
            Assert.That(back.Value.Tool, Is.EqualTo(Wire.ToolHoist));
            Assert.That(back.Value.Flags, Is.EqualTo(Wire.ToolPlaced | Wire.ToolHooked | Wire.ToolHookBolted));
            Assert.That(back.Value.Generation, Is.EqualTo(2u));
            Assert.That(back.Value.Position.z, Is.EqualTo(3f));
            Assert.That(back.Value.Point.y, Is.EqualTo(5f));
            Assert.That(back.Value.Heading, Is.EqualTo(-0.5f));
            Assert.That(back.Value.Lift, Is.EqualTo(352f));
            Assert.That(back.Value.Tightness, Is.EqualTo(16f));
            Assert.That(back.Value.TightnessFull, Is.EqualTo(10f));
        }

        [Test]
        public void TheFieldsSitWhereTheHeaderHasThem()
        {
            var payload = Jack().Encode();
            Assert.That(System.BitConverter.ToUInt32(payload, 0), Is.EqualTo(Wire.ToolJack));
            Assert.That(System.BitConverter.ToUInt32(payload, 8), Is.EqualTo(4u));
            Assert.That(System.BitConverter.ToSingle(payload, 24), Is.EqualTo(14820f));
            Assert.That(System.BitConverter.ToSingle(payload, 40), Is.EqualTo(0.15f));
        }

        [Test]
        public void MalformedIsRefused()
        {
            var payload = Jack().Encode();
            Assert.That(ToolReport.Decode(payload, payload.Length - 1), Is.Null);
            Assert.That(ToolReport.Decode(null, ToolReport.Size), Is.Null);
            var unknown = Jack();
            unknown.Tool = 3;
            payload = unknown.Encode();
            Assert.That(ToolReport.Decode(payload, payload.Length), Is.Null);
        }

        [Test]
        public void SentWhenSomethingWorthTellingChanged()
        {
            var jack = Jack();
            Assert.That(ToolReport.ShouldSend(null, jack), Is.True);
            Assert.That(ToolReport.ShouldSend(jack, jack), Is.False);

            var pumped = jack;
            pumped.Lift += 0.015f;  // one pump of the handle
            Assert.That(ToolReport.ShouldSend(jack, pumped), Is.True);
            var nudged = jack;
            nudged.Lift += 0.005f;
            Assert.That(ToolReport.ShouldSend(jack, nudged), Is.False);

            var raised = jack;
            raised.Flags |= Wire.ToolRaised;
            Assert.That(ToolReport.ShouldSend(jack, raised), Is.True);

            var rolled = jack;
            rolled.Position = new Vec3(jack.Position.x + 20f, jack.Position.y, jack.Position.z);
            Assert.That(ToolReport.ShouldSend(jack, rolled), Is.True);
            var shaken = jack;
            shaken.Point = new Vec3(jack.Point.x + 5f, jack.Point.y, jack.Point.z);
            Assert.That(ToolReport.ShouldSend(jack, shaken), Is.False);

            var turned = jack;
            turned.Heading += 0.1f;  // turned in place
            Assert.That(ToolReport.ShouldSend(jack, turned), Is.True);
            var wobbled = jack;
            wobbled.Heading += 0.02f;
            Assert.That(ToolReport.ShouldSend(jack, wobbled), Is.False);
            var roundTheBack = jack;
            roundTheBack.Heading = jack.Heading + 2f * (float)Math.PI - 0.01f;  // the same way, counted the long way round
            Assert.That(ToolReport.ShouldSend(jack, roundTheBack), Is.False);

            var away = jack;
            away.Flags = 0;  // not on the island: where it is says nothing
            var awayMoved = away;
            awayMoved.Position = new Vec3(0f, 0f, 0f);
            Assert.That(ToolReport.ShouldSend(away, awayMoved), Is.False);

            var newAnchor = jack;
            newAnchor.Generation++;
            Assert.That(ToolReport.ShouldSend(jack, newAnchor), Is.True);

            var bolting = jack;
            bolting.Tightness = 2f;
            Assert.That(ToolReport.ShouldSend(jack, bolting), Is.True);

            var held = jack;
            held.Flags |= Wire.ToolHeld;
            Assert.That(ToolReport.ShouldSend(jack, held), Is.True);
        }

        [Test]
        public void TheLiftGoesOutOnceItComesToRest()
        {
            // Let down from one pump: Raised clears at 0.008 on the way down, which goes out with the flag; the lift then
            // comes to rest at 0, less than ToolLiftMoved further on.
            var lowering = Jack();
            lowering.Lift = 0.008f;
            var down = lowering;
            down.Lift = 0f;
            Assert.That(ToolReport.ShouldSend(lowering, down), Is.False, "no read before: can't tell it stopped");
            Assert.That(ToolReport.ShouldSend(lowering, down, 0.004f), Is.False, "still moving");
            Assert.That(ToolReport.ShouldSend(lowering, down, 0f), Is.True, "at rest, 8 mm from what went out");
            Assert.That(ToolReport.ShouldSend(down, down, 0f), Is.False, "at rest where it went out");
            var settled = down;
            settled.Lift = 0.0002f;
            Assert.That(ToolReport.ShouldSend(down, settled, 0.0002f), Is.False, "within LiftAtRest of what went out");
        }

        [Test]
        public void AtRestNeedsTwoReads()
        {
            Assert.That(ToolReport.AtRest(float.NaN, 0f), Is.False);
            Assert.That(ToolReport.AtRest(0.33f, 0.33f), Is.True);
            Assert.That(ToolReport.AtRest(0.32f, 0.33f), Is.False);
        }
    }
}
