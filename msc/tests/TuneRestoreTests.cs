using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class TuneRestoreTests
    {
        // The Satsuma's front axle as MSC has it and as tuned: travel, rate, bump, rebound, grip, side grip, brake.
        static readonly float[] Was = { 0.14f, 16000f, 1000f, 1000f, 1f, 1f, 500f };
        static readonly float[] Tuned = { 0.182f, 18400f, 1072f, 1072f, 1.8f, 1.2f, 500f };

        [Test]
        public void AStillTunedAxleGoesBackToMscsValues()
        {
            int kept;
            var back = TuneRestore.Back(Was, Tuned, (float[])Tuned.Clone(), out kept);
            Assert.That(back, Is.EqualTo(Was));
            Assert.That(kept, Is.EqualTo(0));
        }

        [Test]
        public void AValueMscChangedMeanwhileStays()
        {
            var now = (float[])Tuned.Clone();
            now[1] = 21000f;  // a new spring fitted while handed over
            now[6] = 650f;    // and new brakes
            int kept;
            var back = TuneRestore.Back(Was, Tuned, now, out kept);
            Assert.That(back[1], Is.EqualTo(21000f));
            Assert.That(back[6], Is.EqualTo(650f));
            Assert.That(back[0], Is.EqualTo(Was[0]), "the travel was still as tuned");
            Assert.That(kept, Is.EqualTo(2));
        }

        [Test]
        public void AFewUlpsOffStillCountsAsTuned()
        {
            var now = (float[])Tuned.Clone();
            now[1] = 18400.5f;  // 2.7e-5 of the value
            now[0] = 0.18201f;
            int kept;
            var back = TuneRestore.Back(Was, Tuned, now, out kept);
            Assert.That(back, Is.EqualTo(Was));
            Assert.That(kept, Is.EqualTo(0));
        }

        [Test]
        public void ShorterArraysLeaveTheRestAsNow()
        {
            int kept;
            var back = TuneRestore.Back(new[] { 1f }, new[] { 2f, 3f }, new[] { 2f, 9f }, out kept);
            Assert.That(back, Is.EqualTo(new[] { 1f, 9f }));
            Assert.That(kept, Is.EqualTo(0));
        }
    }
}
