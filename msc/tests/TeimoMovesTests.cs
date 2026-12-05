using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class TeimoMovesTests
    {
        [Test]
        public void ATriangleGoesWithTheBoneWeighingMostOnItsCorners()
        {
            // Vertices 0 and 1 all on bone 0, vertex 2 split 0.3 / 0.7 between bones 0 and 1, vertex 3 all on 1.
            var bones = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0 };
            var weights = new[] { 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0.3f, 0.7f, 0f, 0f, 1f, 0f, 0f, 0f };
            var triangles = new[] { 0, 1, 2, 1, 2, 3, 2, 3, 3 };
            var result = RigidSkin.TriangleBones(triangles, bones, weights, 2);
            Assert.That(result, Is.EqualTo(new[] { 0, 1, 1 }));  // 2.3 to 0.7; 1.3 to 1.7; 0.3 to 2.7
        }

        [Test]
        public void ATriangleNoBoneWeighsOnGoesWithNone()
        {
            var bones = new[] { 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };  // bone 5 is past the count
            var weights = new[] { 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f };
            Assert.That(RigidSkin.TriangleBones(new[] { 0, 1, 2 }, bones, weights, 2), Is.EqualTo(new[] { -1 }));
        }

        [Test]
        public void InsultsMakeHimAngryAndPayingRingsTheTill()
        {
            Assert.That(TeimoGestures.ForLine("maksa_vahinko2"), Is.EqualTo(new[] { "teimo_angry_in", "teimo_angry", "teimo_angry", "teimo_angry_out" }));
            Assert.That(TeimoGestures.ForLine("keskari3")[0], Is.EqualTo("teimo_angry_in"));
            Assert.That(TeimoGestures.ForLine("kustaan_teimon_naamaan")[0], Is.EqualTo("teimo_angry_in"));
            Assert.That(TeimoGestures.ForLine("paivaa2"), Is.Empty);
            Assert.That(TeimoGestures.ForLine(null), Is.Empty);
            Assert.That(TeimoGestures.ForTill("cash_register_2"), Is.EqualTo(new[] { "teimo_cash_register" }));
            Assert.That(TeimoGestures.ForTill("cash_register_1"), Is.Empty);  // a good onto the bill: no gesture
        }

        [Test]
        public void IdleGesturesComeEvery12To25Seconds()
        {
            Assert.That(TeimoGestures.IdleWait(0.0), Is.EqualTo(12f));
            Assert.That(TeimoGestures.IdleWait(1.0), Is.EqualTo(25f));
            Assert.That(TeimoGestures.Idle(0.1), Is.EqualTo(new[] { "teimo_lean_table_in", "teimo_lean_table_out" }));
            Assert.That(TeimoGestures.Idle(0.9), Is.EqualTo(new[] { "teimo_lean_bring_food" }));
        }

        [Test]
        public void ARunOfClipsBlendsInAndOutAtItsEnds()
        {
            Assert.That(TeimoGestures.Weight(0f, 2f), Is.EqualTo(0f));
            Assert.That(TeimoGestures.Weight(0.125f, 2f), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(TeimoGestures.Weight(1f, 2f), Is.EqualTo(1f));
            Assert.That(TeimoGestures.Weight(1.875f, 2f), Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(TeimoGestures.Weight(2.5f, 2f), Is.EqualTo(0f));
        }
    }
}
