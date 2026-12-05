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
    
        [Test]
        public void TheWaitStartsWhenGroundFirstComes()
        {
            // Held for minutes without ground (Kumpo away), then the terrain under the floor arrives: the wait starts now.
            var w = new GroundWait();
            Assert.That(w.LetGo(false, true, false, 0f), Is.False);
            Assert.That(w.LetGo(false, true, false, 300f), Is.False);
            Assert.That(w.Waiting, Is.False);
            Assert.That(w.LetGo(true, true, false, 400f), Is.False);
            Assert.That(w.LetGo(true, true, false, 400f + HeldGround.Wait - 1f), Is.False);
            Assert.That(w.For(410f), Is.EqualTo(10f));
            Assert.That(w.LetGo(true, true, false, 400f + HeldGround.Wait), Is.True);
        }

        [Test]
        public void GroundLostStartsTheWaitAfresh()
        {
            var w = new GroundWait();
            w.LetGo(true, true, false, 0f);
            Assert.That(w.LetGo(false, true, false, 15f), Is.False);  // the chunk dropped again
            Assert.That(w.Waiting, Is.False);
            Assert.That(w.LetGo(true, true, false, 25f), Is.False);  // back at 25: 20 s from there, not from 0
            Assert.That(w.LetGo(true, true, false, 44f), Is.False);
            Assert.That(w.LetGo(true, true, false, 45f), Is.True);
        }

        [Test]
        public void HeldAnewOrPutBackRestartsTheWait()
        {
            var w = new GroundWait();
            w.LetGo(true, true, false, 0f);
            w.Restart();  // Hold(true) or PutBack: a new pose
            Assert.That(w.Waiting, Is.False);
            Assert.That(w.For(100f), Is.EqualTo(0f));
            Assert.That(w.LetGo(true, true, false, 100f), Is.False);
            Assert.That(w.LetGo(true, true, true, 100.1f), Is.True);  // its own surface came: at once
        }
    }
}
