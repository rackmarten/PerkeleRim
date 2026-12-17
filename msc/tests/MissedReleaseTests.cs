using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class MissedReleaseTests
    {
        [Test]
        public void AReleaseTheStateSawSendsNothing()
        {
            var r = new MissedRelease();
            Assert.That(r.Step(true, true), Is.False);   // the key turned, cranking
            Assert.That(r.Step(true, true), Is.False);
            Assert.That(r.Step(true, false), Is.False);  // let go: MSC's own release takes it out
            Assert.That(r.Step(false, false), Is.False);
        }

        [Test]
        public void AMissedReleaseSendsTheEventOnce()
        {
            var r = new MissedRelease();
            r.Step(true, true);
            for (int i = 1; i < MissedRelease.ReleasedFrames; i++) Assert.That(r.Step(true, false), Is.False);
            Assert.That(r.Step(true, false), Is.True);
            Assert.That(r.Step(true, false), Is.False);
            Assert.That(r.Step(true, false), Is.False);
        }

        [Test]
        public void AStateEnteredWithoutTheButtonIsLeftAlone()
        {
            var r = new MissedRelease();
            for (int i = 0; i < 10; i++) Assert.That(r.Step(true, false), Is.False);  // waiting for a whole click
            Assert.That(r.Step(true, true), Is.False);
            for (int i = 0; i < 10; i++) Assert.That(r.Step(true, false), Is.False);
        }

        [Test]
        public void HeldAgainStartsTheCountOver()
        {
            var r = new MissedRelease();
            r.Step(true, true);
            r.Step(true, false);
            r.Step(true, false);
            r.Step(true, true);  // a flicker of the button: still held
            for (int i = 1; i < MissedRelease.ReleasedFrames; i++) Assert.That(r.Step(true, false), Is.False);
            Assert.That(r.Step(true, false), Is.True);
        }

        [Test]
        public void EnteringAgainCountsAgain()
        {
            var r = new MissedRelease();
            r.Step(true, true);
            for (int i = 0; i < MissedRelease.ReleasedFrames; i++) r.Step(true, false);
            r.Step(false, false);
            r.Step(true, true);  // cranking again
            for (int i = 1; i < MissedRelease.ReleasedFrames; i++) Assert.That(r.Step(true, false), Is.False);
            Assert.That(r.Step(true, false), Is.True);
        }
    }
}
