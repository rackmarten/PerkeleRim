using System;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class HandlingTests
    {
        static Handling.Sample At(float kmh, float slip = 0f, int airborne = 0, int unloaded = 0, int bottomed = 0) =>
            new Handling.Sample { Kmh = kmh, SideSlip = slip, Wheels = 4, Airborne = airborne, Unloaded = unloaded, Bottomed = bottomed };

        [Test]
        public void SamplesGoToTheirSpeedBand()
        {
            Assert.That(Handling.Tally.BandOf(0f), Is.EqualTo(0));
            Assert.That(Handling.Tally.BandOf(19.9f), Is.EqualTo(0));
            Assert.That(Handling.Tally.BandOf(20f), Is.EqualTo(1));
            Assert.That(Handling.Tally.BandOf(45f), Is.EqualTo(2));
            Assert.That(Handling.Tally.BandOf(130f), Is.EqualTo(3));
        }

        [Test]
        public void WheelStatesAreCountedPerWheelStep()
        {
            var t = new Handling.Tally();
            t.Add(At(30f, airborne: 1));
            t.Add(At(30f, unloaded: 2));
            t.Add(At(30f, bottomed: 1));
            t.Add(At(30f));
            var b = t.Bands[1];
            Assert.That(b.Steps, Is.EqualTo(4));
            Assert.That(b.WheelSteps, Is.EqualTo(16));
            Assert.That(b.Airborne, Is.EqualTo(1));
            Assert.That(b.Unloaded, Is.EqualTo(2));
            Assert.That(b.Bottomed, Is.EqualTo(1));
            Assert.That(b.AllLoadedSteps, Is.EqualTo(2), "a bottomed wheel still carries");
            Assert.That(Handling.Text(b), Does.Contain("unloaded 12.5%"));
        }

        [Test]
        public void ADartCountsOnceWhileTheSlipWavers()
        {
            var t = new Handling.Tally();
            Assert.That(t.Add(At(40f, 2f)), Is.False);
            Assert.That(t.Add(At(40f, 7f)), Is.True);
            Assert.That(t.Add(At(40f, 5.5f)), Is.False);
            Assert.That(t.Add(At(40f, -8f)), Is.False, "still the same slide");
            Assert.That(t.Add(At(40f, 1f)), Is.False);
            Assert.That(t.Add(At(40f, 9f)), Is.True, "a new one after it came back");
            Assert.That(t.Bands[2].Darts, Is.EqualTo(2));
            Assert.That(t.Bands[2].MaxSlip, Is.EqualTo(9f));
        }

        [Test]
        public void SlipIsNotCountedWhileCreeping()
        {
            var t = new Handling.Tally();
            Assert.That(t.Add(At(5f, 40f)), Is.False);
            Assert.That(t.Bands[0].MaxSlip, Is.EqualTo(0f));
            Assert.That(t.Bands[0].Darts, Is.EqualTo(0));
        }

        [Test]
        public void SideSlipIsTheAngleOffTheNose()
        {
            Assert.That(Handling.SideSlip(10f, 0f), Is.EqualTo(0f));
            Assert.That(Handling.SideSlip(10f, 10f), Is.EqualTo(45f).Within(1e-3f));
            Assert.That(Handling.SideSlip(-10f, -10f), Is.EqualTo(-45f).Within(1e-3f), "reversing, by the same rule");
            Assert.That(Handling.SideSlip(0.1f, 3f), Is.EqualTo(0f), "barely moving");
        }

        [Test]
        public void TheDamperIsLinearThenFlatter()
        {
            Assert.That(Handling.Damper(0.2f, 1000f, 2000f, 0.3f, 0.3f, 0.3f), Is.EqualTo(200f).Within(1e-3f));
            Assert.That(Handling.Damper(0.5f, 1000f, 2000f, 0.3f, 0.3f, 0.3f), Is.EqualTo(300f + 0.2f * 300f).Within(1e-3f));
            Assert.That(Handling.Damper(-0.2f, 1000f, 2000f, 0.3f, 0.3f, 0.3f), Is.EqualTo(-400f).Within(1e-3f));
            Assert.That(Handling.Damper(-0.5f, 1000f, 2000f, 0.3f, 0.3f, 0.3f), Is.EqualTo(-600f - 0.2f * 600f).Within(1e-3f));
        }

        // The Satsuma's numbers from MSC's log: about 1114 N on each wheel (454 kg), damper fast over 0.3 m/s at 0.3.
        // MSC's 1000 Ns/m rebound lets a wheel extend at 3 m/s before it carries nothing; the tune's 2681 at 0.69 m/s,
        // which a road falling away by 3.5 degrees does at 40 km/h.
        [Test]
        public void TheTunedReboundUnloadsAWheelAtAFifthOfMscsSpeed()
        {
            float load = 454.4f * 9.81f / 4f;
            float msc = Handling.UnloadSpeed(load, 1000f, 0.3f, 0.3f);
            float tuned = Handling.UnloadSpeed(load, 2681f, 0.3f, 0.3f);
            Assert.That(msc, Is.EqualTo(3.01f).Within(0.02f));
            Assert.That(tuned, Is.EqualTo(0.685f).Within(0.01f));
            Assert.That(-Handling.Damper(-tuned, 1609f, 2681f, 0.3f, 0.3f, 0.3f), Is.EqualTo(load).Within(0.5f));
            Assert.That(Handling.UnloadSpeed(load, 2681f, 0.3f, 0f), Is.EqualTo(float.PositiveInfinity), "a flat fast rebound never cancels it");
            Assert.That(Handling.UnloadSpeed(200f, 2681f, 0.3f, 0.3f), Is.EqualTo(200f / 2681f).Within(1e-5f), "a light load, in the slow part");
        }
    }
}
