using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class SkyrimWatchTests
    {
        static bool? Never(uint pid) => false;
        static bool? Always(uint pid) => true;

        [Test]
        public void NothingBeforeTheLinkWasEverUp()
        {
            var w = new SkyrimWatch();
            Assert.That(w.Tick(false, 0, 0f, Always), Is.EqualTo(SkyrimWatch.Gone.No));
            Assert.That(w.Tick(false, 1234, 5f, Always), Is.EqualTo(SkyrimWatch.Gone.No));  // a stale PeerInfo, never linked
            Assert.That(w.Pid, Is.EqualTo(0u));
        }

        [Test]
        public void ADetachedPluginIsAQuitOnce()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            Assert.That(w.Pid, Is.EqualTo(1234u));
            Assert.That(w.Tick(false, 0, 1f, Never), Is.EqualTo(SkyrimWatch.Gone.Quit));
            Assert.That(w.Tick(false, 0, 2f, Never), Is.EqualTo(SkyrimWatch.Gone.No));
        }

        [Test]
        public void AStalledHeartbeatIsNotGoneWhileTheProcessRuns()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            for (float t = 2f; t < 120f; t += 0.1f)
                Assert.That(w.Tick(false, 1234, t, Never), Is.EqualTo(SkyrimWatch.Gone.No));  // a long load screen
            Assert.That(w.Tick(true, 1234, 120f, Never), Is.EqualTo(SkyrimWatch.Gone.No));     // and back
        }

        [Test]
        public void AnEndedProcessIsGoneOnce()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            Assert.That(w.Tick(false, 1234, 2f, Never), Is.EqualTo(SkyrimWatch.Gone.No));
            uint asked = 0;
            Assert.That(w.Tick(false, 1234, 3.5f, p => { asked = p; return true; }), Is.EqualTo(SkyrimWatch.Gone.Ended));
            Assert.That(asked, Is.EqualTo(1234u));
            Assert.That(w.Tick(false, 1234, 5f, Always), Is.EqualTo(SkyrimWatch.Gone.No));
        }

        [Test]
        public void TheProcessIsAskedAtMostOnceASecond()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            int asks = 0;
            for (float t = 2f; t < 4.95f; t += 0.1f) w.Tick(false, 1234, t, p => { asks++; return false; });
            Assert.That(asks, Is.EqualTo(3));  // 2.0, 3.0, 4.0
        }

        [Test]
        public void AnUnknownAnswerIsNotGone()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            Assert.That(w.Tick(false, 1234, 2f, p => null), Is.EqualTo(SkyrimWatch.Gone.No));
        }

        [Test]
        public void ANewSkyrimStartsOver()
        {
            var w = new SkyrimWatch();
            w.Tick(true, 1234, 0f, Never);
            Assert.That(w.Tick(false, 0, 1f, Never), Is.EqualTo(SkyrimWatch.Gone.Quit));
            w.Tick(true, 5678, 60f, Never);
            Assert.That(w.Pid, Is.EqualTo(5678u));
            Assert.That(w.Tick(false, 5678, 62f, Always), Is.EqualTo(SkyrimWatch.Gone.Ended));
        }
    }
}
