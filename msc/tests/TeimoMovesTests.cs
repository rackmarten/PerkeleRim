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
        public void ASeamTriangleGoesWithEveryBoneWeighingOnACornerSoThePiecesOverlap()
        {
            // As above: vertex 2 is the seam, 0.3 on bone 0 and 0.7 on bone 1. Vertex 4 has 0.1 of bone 2, too little.
            var bones = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 1, 2, 0, 0 };
            var weights = new[] { 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0.3f, 0.7f, 0f, 0f, 1f, 0f, 0f, 0f, 0.9f, 0.1f, 0f, 0f };
            var triangles = new[] { 0, 1, 2, 1, 2, 3, 2, 3, 3, 3, 3, 4 };
            var result = RigidSkin.TrianglePieces(triangles, bones, weights, 3);
            Assert.That(result[0], Is.EqualTo(new[] { 0, 1 }));  // bone 0's, and bone 1's for its 0.7 corner
            Assert.That(result[1], Is.EqualTo(new[] { 1, 0 }));  // bone 1's first, and bone 0's for its 0.3 corner
            Assert.That(result[2], Is.EqualTo(new[] { 1, 0 }));
            Assert.That(result[3], Is.EqualTo(new[] { 1 }));     // 0.1 of bone 2 is under the share
        }

        [Test]
        public void APieceReachesRingsPastTheJointIntoTheBoneAboveOrBelowOnly()
        {
            // A strip of 20 triangles along vertices 0..21 (triangle t has corners t, t+1, t+2, so it shares a corner
            // with t-2..t+2): vertices 0..3 all on bone 0, 4..21 all on bone 1 (bone 0's child). Bone 2 (joined to
            // neither) on the last vertex alone, under the share.
            const int count = 20, vertexCount = count + 2;
            var bones = new int[vertexCount * 4];
            var weights = new float[vertexCount * 4];
            for (int v = 0; v < vertexCount; v++)
            {
                bones[v * 4] = v < 4 ? 0 : 1;
                weights[v * 4] = 1f;
            }
            bones[(vertexCount - 1) * 4 + 1] = 2;
            weights[(vertexCount - 1) * 4] = 0.9f;
            weights[(vertexCount - 1) * 4 + 1] = 0.1f;
            var triangles = new int[count * 3];
            for (int t = 0; t < count; t++) { triangles[t * 3] = t; triangles[t * 3 + 1] = t + 1; triangles[t * 3 + 2] = t + 2; }
            var plain = RigidSkin.TrianglePieces(triangles, bones, weights, 3);
            var grown = RigidSkin.TrianglePieces(triangles, bones, weights, 3, new[] { -1, 0, -1 });
            Assert.That(plain[2], Is.EqualTo(new[] { 0, 1 }));  // the seam: bone 0 weighs most, bone 1 on a corner
            Assert.That(plain[3], Is.EqualTo(new[] { 1, 0 }));
            Assert.That(plain[4], Is.EqualTo(new[] { 1 }));
            // Grown: bone 1's piece reaches into bone 0's triangles, and bone 0's Reach rings (two triangles of the
            // strip each) into bone 1's.
            Assert.That(grown[0], Is.EqualTo(new[] { 0, 1 }));
            Assert.That(grown[3 + 2 * RigidSkin.Reach], Is.EqualTo(new[] { 1, 0 }));
            Assert.That(grown[4 + 2 * RigidSkin.Reach], Is.EqualTo(new[] { 1 }));  // past bone 0's reach
            Assert.That(grown[count - 1], Is.EqualTo(new[] { 1 }));                 // bone 2 isn't joined to bone 1
            for (int t = 0; t < count; t++) Assert.That(grown[t][0], Is.EqualTo(plain[t][0]));  // the bone weighing most stays first
        }

        [Test]
        public void NoTriangleABoneWeighsOnIsLeftOut()
        {
            var random = new System.Random(7);
            const int vertices = 200, boneCount = 6;
            var bones = new int[vertices * 4];
            var weights = new float[vertices * 4];
            for (int v = 0; v < vertices; v++)
            {
                float left = 1f;
                for (int k = 0; k < 4; k++)
                {
                    bones[v * 4 + k] = random.Next(boneCount);
                    float w = k == 3 ? left : (float)random.NextDouble() * left;
                    weights[v * 4 + k] = w;
                    left -= w;
                }
            }
            var triangles = new int[300 * 3];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = random.Next(vertices);
            var best = RigidSkin.TriangleBones(triangles, bones, weights, boneCount);
            var pieces = RigidSkin.TrianglePieces(triangles, bones, weights, boneCount);
            for (int t = 0; t < pieces.Length; t++)
            {
                Assert.That(pieces[t], Is.Not.Empty);
                Assert.That(pieces[t][0], Is.EqualTo(best[t]));
                Assert.That(pieces[t], Is.Unique);
            }
        }

        [Test]
        public void ALongBonePathLosesItsStartNotTheBonesName()
        {
            Assert.That(RigidSkin.NodeName("Pivot/Teimo/skeleton/pelvis"), Is.EqualTo("Pivot/Teimo/skeleton/pelvis"));
            var path = "Pivot/Teimo/skeleton/pelvis/spine_middle/spine_upper/collar_right/shoulder_right/head";
            var name = RigidSkin.NodeName(path);
            Assert.That(name.Length, Is.LessThanOrEqualTo((int)PerkeleRim.Protocol.Wire.ModelNodeNameMax - 1));
            Assert.That(path.EndsWith("/" + name), Is.True);
            Assert.That(name, Does.EndWith("/head"));
            Assert.That(name, Does.Not.StartWith("/"));
        }

        [Test]
        public void HisNeckAndHeadAreStraightenedNotTheirEnds()
        {
            Assert.That(RigidSkin.IsNeckOrHead("Neck"), Is.True);
            Assert.That(RigidSkin.IsNeckOrHead("Bip01 Head"), Is.True);
            Assert.That(RigidSkin.IsNeckOrHead("HeadTop_End"), Is.False);
            Assert.That(RigidSkin.IsNeckOrHead("Spine1"), Is.False);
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
