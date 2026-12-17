using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class StandFrameTests
    {
        [Test]
        public void StandingSquareOnHisRootChangesNothing()
        {
            // As at his counter: pelvis over his root's origin, hips across his root's x.
            var f = StandFrame.Of(new Vec3(0f, -0.4f, 0f), new Vec3(-0.15f, -0.5f, 0f), new Vec3(0.15f, -0.5f, 0f));
            Assert.That(f.Facing, Is.True);
            Assert.That(f.Yaw, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(f.Offset, Is.EqualTo(0f).Within(1e-6f));
            var p = f.Into(new Vec3(0.3f, 1.2f, -0.7f));
            Assert.That(new[] { p.x, p.y, p.z }, Is.EqualTo(new[] { 0.3f, 1.2f, -0.7f }).Within(1e-5f));
        }

        [Test]
        public void MovedAndTurnedInHisShopHeStandsAtTheOriginFacingAhead()
        {
            // His pelvis 2 m along x and 1 m back from his root, his hips facing +x (Unity's yaw 90): his right hip at -z.
            var f = StandFrame.Of(new Vec3(2f, -0.4f, -1f), new Vec3(2f, -0.5f, -0.85f), new Vec3(2f, -0.5f, -1.15f));
            Assert.That(f.Yaw, Is.EqualTo(90f).Within(1e-3f));
            Assert.That(f.Offset, Is.EqualTo(2.236f).Within(1e-3f));
            var pelvis = f.Into(new Vec3(2f, -0.4f, -1f));
            Assert.That(new[] { pelvis.x, pelvis.y, pelvis.z }, Is.EqualTo(new[] { 0f, -0.4f, 0f }).Within(1e-5f));  // heights kept
            var ahead = f.Into(new Vec3(2.5f, 0f, -1f));   // half a metre in front of his hips
            Assert.That(new[] { ahead.x, ahead.z }, Is.EqualTo(new[] { 0f, 0.5f }).Within(1e-5f));
            var rightHip = f.Into(new Vec3(2f, -0.5f, -1.15f));
            Assert.That(rightHip.x, Is.GreaterThan(0f));    // his right is +x again
        }

        [Test]
        public void TurnedTheOtherWayTheYawIsNegative()
        {
            // Hips facing -x: his right hip at +z.
            var f = StandFrame.Of(new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, -0.15f), new Vec3(0f, 0f, 0.15f));
            Assert.That(f.Yaw, Is.EqualTo(-90f).Within(1e-3f));
        }

        [Test]
        public void WithoutHipsOnlyHisPelvisMoves()
        {
            var f = StandFrame.Of(new Vec3(1f, 0f, 0.5f), null, new Vec3(0.15f, 0f, 0f));
            Assert.That(f.Facing, Is.False);
            Assert.That(f.Yaw, Is.EqualTo(0f));
            var p = f.Into(new Vec3(1f, 0.2f, 1.5f));
            Assert.That(new[] { p.x, p.y, p.z }, Is.EqualTo(new[] { 0f, 0.2f, 1f }).Within(1e-5f));
            // Hips on top of each other (seen from above) tell no way either.
            Assert.That(StandFrame.Of(new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 0f), new Vec3(0f, 0.1f, 0f)).Facing, Is.False);
        }

        [Test]
        public void HisBonesByName()
        {
            Assert.That(StandFrame.IsPelvis("pelvis"), Is.True);
            Assert.That(StandFrame.IsPelvis("Bip01 Pelvis"), Is.True);
            Assert.That(StandFrame.IsPelvis("spine_middle"), Is.False);
            Assert.That(StandFrame.IsHip("thig_left", true), Is.True);
            Assert.That(StandFrame.IsHip("thig_right", false), Is.True);
            Assert.That(StandFrame.IsHip("thig_right", true), Is.False);
            Assert.That(StandFrame.IsHip("Thigh_Left", true), Is.True);
            Assert.That(StandFrame.IsHip("knee_left", true), Is.False);
            Assert.That(StandFrame.IsHip("thig_left_end", true), Is.False);
        }
    }
}
