using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SatsumaCallTests
    {
        [Test]
        public void ComesWhenNothingHoldsIt()
        {
            Assert.That(SatsumaCall.Check(false, false, false, false, false), Is.EqualTo(SatsumaCall.Refusal.None));
            Assert.That(SatsumaCall.Line(SatsumaCall.Refusal.None), Is.Null);
        }

        [Test]
        public void EachRuleRefusesOnItsOwn()
        {
            Assert.That(SatsumaCall.Check(true, false, false, false, false), Is.EqualTo(SatsumaCall.Refusal.Seated));
            Assert.That(SatsumaCall.Check(false, true, false, false, false), Is.EqualTo(SatsumaCall.Refusal.Building));
            Assert.That(SatsumaCall.Check(false, false, true, false, false), Is.EqualTo(SatsumaCall.Refusal.Jack));
            Assert.That(SatsumaCall.Check(false, false, false, true, false), Is.EqualTo(SatsumaCall.Refusal.Hoist));
            Assert.That(SatsumaCall.Check(false, false, false, false, true), Is.EqualTo(SatsumaCall.Refusal.Stand));
        }

        [Test]
        public void SeatedComesFirstThenTheBuild()
        {
            Assert.That(SatsumaCall.Check(true, true, true, true, true), Is.EqualTo(SatsumaCall.Refusal.Seated));
            Assert.That(SatsumaCall.Check(false, true, true, true, true), Is.EqualTo(SatsumaCall.Refusal.Building));
            Assert.That(SatsumaCall.Check(false, false, true, true, true), Is.EqualTo(SatsumaCall.Refusal.Jack));
        }

        [Test]
        public void EveryRefusalSaysWhy()
        {
            foreach (SatsumaCall.Refusal r in System.Enum.GetValues(typeof(SatsumaCall.Refusal)))
                if (r != SatsumaCall.Refusal.None) Assert.That(SatsumaCall.Line(r), Is.Not.Null.And.Not.Empty, r.ToString());
        }

        [Test]
        public void AtTheCarWithinItsFootprint()
        {
            Assert.That(SatsumaCall.AtCar(0f, -0.3f, 0f, 1f, 2.3f), Is.True);                       // under its middle
            Assert.That(SatsumaCall.AtCar(1.2f, -0.3f, -2.5f, 1f, 2.3f), Is.True);                  // under a corner, within the margin
            Assert.That(SatsumaCall.AtCar(1f + SatsumaCall.Margin + 0.1f, 0f, 0f, 1f, 2.3f), Is.False);   // beside it
            Assert.That(SatsumaCall.AtCar(0f, 0f, 2.3f + SatsumaCall.Margin + 0.1f, 1f, 2.3f), Is.False); // in front of it
            Assert.That(SatsumaCall.AtCar(0f, -SatsumaCall.Below - 0.1f, 0f, 1f, 2.3f), Is.False);       // far below (the pit's floor)
            Assert.That(SatsumaCall.AtCar(0f, SatsumaCall.Above + 0.1f, 0f, 1f, 2.3f), Is.False);        // high over its roof
        }

        [Test]
        public void TheJackOnlyWhenRaisedUnderIt()
        {
            Assert.That(SatsumaCall.OnJack(0.2f, true), Is.True);
            Assert.That(SatsumaCall.OnJack(0f, true), Is.False);     // let down under it
            Assert.That(SatsumaCall.OnJack(0.2f, false), Is.False);  // raised beside it
            Assert.That(SatsumaCall.OnJack(SatsumaCall.JackRaised, true), Is.False);
        }

        [Test]
        public void SpotsGoAheadFirstThenAroundThenFurther()
        {
            var spots = SatsumaCall.Spots();
            Assert.That(spots.Count, Is.EqualTo(SatsumaCall.Rings.Length * 8));
            Assert.That(spots[0].x, Is.EqualTo(0f).Within(1e-3));   // 5 m ahead first
            Assert.That(spots[0].z, Is.EqualTo(5f).Within(1e-3));
            Assert.That(spots[1].x, Is.GreaterThan(0f));             // then ahead to the right and the left
            Assert.That(spots[1].z, Is.GreaterThan(0f));
            Assert.That(spots[2].x, Is.LessThan(0f));
            Assert.That(spots[7].z, Is.EqualTo(-5f).Within(1e-3));  // behind last on the ring
            Assert.That(spots[8].z, Is.EqualTo(8f).Within(1e-3));   // then the next ring, ahead again
            for (int i = 1; i < spots.Count; i++)
            {
                float before = (float)System.Math.Sqrt(spots[i - 1].x * spots[i - 1].x + spots[i - 1].z * spots[i - 1].z);
                float now = (float)System.Math.Sqrt(spots[i].x * spots[i].x + spots[i].z * spots[i].z);
                Assert.That(now, Is.GreaterThanOrEqualTo(before - 1e-3f), $"spot {i} nearer than the one before");
            }
        }

        [Test]
        public void NoSpotSetsTheCarOnKumpo()
        {
            foreach (var s in SatsumaCall.Spots())
                Assert.That(SatsumaCall.Gap(s.x, s.z, 1f, 2.3f), Is.GreaterThanOrEqualTo(SatsumaCall.KeepOff), $"({s.x}, {s.z})");
        }

        [Test]
        public void GapToTheFootprint()
        {
            Assert.That(SatsumaCall.Gap(0f, 5f, 1f, 2.3f), Is.EqualTo(2.7f).Within(1e-4));  // its back bumper 2.7 m ahead of him
            Assert.That(SatsumaCall.Gap(5f, 0f, 1f, 2.3f), Is.EqualTo(4f).Within(1e-4));    // its side 4 m to his right
            Assert.That(SatsumaCall.Gap(0.5f, 1f, 1f, 2.3f), Is.EqualTo(0f));               // over him
        }

        [Test]
        public void ComesDryOnlyWhenNear()
        {
            Assert.That(SatsumaCall.Unstick(5f), Is.True);                            // in the garage with it
            Assert.That(SatsumaCall.Unstick(SatsumaCall.UnstickReach), Is.True);
            Assert.That(SatsumaCall.Unstick(SatsumaCall.UnstickReach + 1f), Is.False);  // further: the fuel rules (towed)
        }

        [Test]
        public void TheHoistOnlyWhenItWorksOverIt()
        {
            Assert.That(SatsumaCall.UnderHoist(true, true, false, false), Is.True);    // the block on its hook over the car
            Assert.That(SatsumaCall.UnderHoist(true, false, true, false), Is.True);    // its hook at the block in the car
            Assert.That(SatsumaCall.UnderHoist(true, false, false, true), Is.True);    // its hook bolted
            Assert.That(SatsumaCall.UnderHoist(true, false, false, false), Is.False);  // an empty hook over it
            Assert.That(SatsumaCall.UnderHoist(false, true, true, true), Is.False);    // working elsewhere
        }
    }
}
