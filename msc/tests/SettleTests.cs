using System;
using System.Linq;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SettleTests
    {
        const float Step = 0.02f;

        // A spring on a damper kicked from 1 at rest, with the given damping ratio, 1.6 Hz like a car's body.
        static float[] Kicked(float ratio, float seconds = 4f, float hz = 1.6f)
        {
            int n = (int)(seconds / Step);
            var v = new float[n];
            double w = 2 * Math.PI * hz, x = 1, speed = 0;
            for (int i = 0; i < n; i++)
            {
                v[i] = (float)x;
                for (int k = 0; k < 20; k++)
                {
                    double dt = Step / 20.0;
                    speed += (-w * w * x - 2 * ratio * w * speed) * dt;
                    x += speed * dt;
                }
            }
            return v;
        }

        [Test]
        public void StillStaysSettled()
        {
            var r = Settle.Analyze(new float[100], Step, 0.1f);
            Assert.That(r.SettledAfter, Is.EqualTo(0f));
            Assert.That(r.Overshoots, Is.EqualTo(0));
            Assert.That(r.Span, Is.EqualTo(0f));
            Assert.That(r.EndSpan, Is.EqualTo(0f));
        }

        [Test]
        public void CriticallyDampedSettlesWithoutOvershoot()
        {
            var r = Settle.Analyze(Kicked(1f), Step, 0.1f);
            Assert.That(r.Overshoots, Is.EqualTo(0));
            Assert.That(r.SettledAfter, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.That(r.End, Is.EqualTo(0f).Within(0.01f));
        }

        [Test]
        public void WellDampedOvershootsOnceAtMost()
        {
            var r = Settle.Analyze(Kicked(0.5f), Step, 0.1f);
            Assert.That(r.Overshoots, Is.LessThanOrEqualTo(1));
            Assert.That(r.SettledAfter, Is.LessThan(1f));
        }

        // At rest for half a second, then pushed at 10/s with the same spring: the kick probe's shape, starting in the band.
        static float[] PushedFromRest(float ratio, float seconds = 4f, float hz = 1.6f)
        {
            int n = (int)(seconds / Step), rest = (int)(0.5f / Step);
            var v = new float[n];
            double w = 2 * Math.PI * hz, x = 0, speed = 10;
            for (int i = rest; i < n; i++)
            {
                v[i] = (float)x;
                for (int k = 0; k < 20; k++)
                {
                    double dt = Step / 20.0;
                    speed += (-w * w * x - 2 * ratio * w * speed) * dt;
                    x += speed * dt;
                }
            }
            return v;
        }

        [Test]
        public void APushFromRestIsNoOvershoot()
        {
            var v = PushedFromRest(1f);
            Assert.That(v[0], Is.EqualTo(0f));
            Assert.That(v.Max(), Is.GreaterThan(0.1f), "the push leaves the band");
            var r = Settle.Analyze(v, Step, 0.1f);
            Assert.That(r.Overshoots, Is.EqualTo(0));
            Assert.That(r.SettledAfter, Is.GreaterThan(0.5f).And.LessThan(1.5f));
        }

        [Test]
        public void APushFromRestCountsOnlyTheSwingBack()
        {
            var r = Settle.Analyze(PushedFromRest(0.3f), Step, 0.1f);
            Assert.That(r.Overshoots, Is.GreaterThanOrEqualTo(1));
            var once = Settle.Analyze(PushedFromRest(0.6f), Step, 0.1f);
            Assert.That(once.Overshoots, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void UnderdampedKeepsSwinging()
        {
            var r = Settle.Analyze(Kicked(0.1f), Step, 0.1f);
            Assert.That(r.Overshoots, Is.GreaterThan(3));
            Assert.That(r.SettledAfter, Is.GreaterThan(1.5f));
        }

        [Test]
        public void ASwingThatNeverDiesNeverSettles()
        {
            var v = new float[200];
            for (int i = 0; i < v.Length; i++) v[i] = (float)Math.Sin(i * Step * 2 * Math.PI * 1.5);
            var r = Settle.Analyze(v, Step, 0.1f);
            Assert.That(r.SettledAfter, Is.EqualTo(v.Length * Step).Within(Step * 3));
            Assert.That(r.EndSpan, Is.GreaterThan(1.5f));
        }

        [Test]
        public void EmptyIsNothing()
        {
            var r = Settle.Analyze(new float[0], Step, 0.1f);
            Assert.That(r.Span, Is.EqualTo(0f));
            Assert.That(Settle.Analyze(null, Step, 0.1f).Overshoots, Is.EqualTo(0));
        }

        [Test]
        public void TextReadsLikeTheLog()
        {
            var r = new Settle.Result { SettledAfter = 0.42f, Overshoots = 1, Span = 1.2f, EndSpan = 0.02f };
            Assert.That(Settle.Text("pitch", r), Is.EqualTo("pitch settled after 0.42 s, 1 overshoot, span 1.20, still 0.02"));
        }
    }
}
