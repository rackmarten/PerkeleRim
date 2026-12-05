using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class HeldGroundTests
    {
        [Test]
        public void WithoutGroundItStaysHeld()
        {
            Assert.That(HeldGround.LetGo(false, false, false, 100f), Is.False);
            Assert.That(HeldGround.LetGo(false, true, false, 100f), Is.False);
        }

        [Test]
        public void AwayFromTheHallAnyGroundWillDo()
        {
            Assert.That(HeldGround.LetGo(true, false, false, 0f), Is.True);
        }

        [Test]
        public void OverTheHallItsOwnSurfaceLetsItGoAtOnce()
        {
            Assert.That(HeldGround.LetGo(true, true, true, 0f), Is.True);
        }

        [Test]
        public void OverTheHallOtherGroundJustArrivedKeepsItHeld()
        {
            // The playtest: held for minutes while Kumpo drove away and back, then the terrain under the floor
            // came first. The wait counts from that ground, so the part still waits for its floor.
            Assert.That(HeldGround.LetGo(true, true, false, 0f), Is.False);
            Assert.That(HeldGround.LetGo(true, true, false, HeldGround.Wait - 0.1f), Is.False);
        }

        [Test]
        public void OverTheHallOtherGroundWillDoAfterTheWait()
        {
            Assert.That(HeldGround.LetGo(true, true, false, HeldGround.Wait), Is.True);
        }
    }
}
