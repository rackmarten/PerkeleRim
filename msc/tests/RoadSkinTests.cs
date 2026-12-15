using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace PerkeleRim.Tests
{
    public class RoadSkinTests
    {
        const float Size = 2048f / 70f;  // a chunk's side in island meters
        const float RoadZ = Size / 2f, HalfWidth = 3f;

        // A chunk's ground as the island has it: 33 x 33 points over the square, two triangles a cell.
        static void Ground(Func<float, float, float> height, out Vec3[] vertices, out int[] triangles)
        {
            const int n = 33;
            float step = Size / (n - 1);
            vertices = new Vec3[n * n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    vertices[i * n + j] = new Vec3(i * step, height(i * step, j * step), j * step);
            var t = new List<int>();
            for (int i = 0; i + 1 < n; i++)
                for (int j = 0; j + 1 < n; j++)
                {
                    int v00 = i * n + j, v10 = v00 + n, v01 = v00 + 1, v11 = v10 + 1;
                    t.AddRange(new[] { v00, v01, v11, v00, v11, v10 });
                }
            triangles = t.ToArray();
        }

        // A road along x through the middle of the chunk, 6 m wide, as two triangles.
        static float[] Road()
        {
            float a = RoadZ - HalfWidth, b = RoadZ + HalfWidth;
            return new[] { -1f, a, Size + 1f, a, Size + 1f, b, -1f, a, Size + 1f, b, -1f, b };
        }

        static int Skin(Func<float, float, float> height, out Vec3[] vertices, out int[] triangles, out int ground)
        {
            Ground(height, out vertices, out triangles);
            ground = triangles.Length;
            return RoadSkin.Add(ref vertices, ref triangles, Road(), 0f, 0f, Size, Size);
        }

        // The skin's triangles well inside the road and away from the chunk's edges.
        static SurfaceKinks.Result InnerKinks(Vec3[] v, int[] t, int from)
        {
            var k = new SurfaceKinks();
            float margin = RoadSkin.Fade + RoadSkin.Blur;
            for (int i = from; i + 2 < t.Length; i += 3)
            {
                Vec3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                float x = (a.x + b.x + c.x) / 3f, z = (a.z + b.z + c.z) / 3f;
                if (x < margin || x > Size - margin || Math.Abs(z - RoadZ) > HalfWidth - 1f) continue;
                k.Add(a, b, c, 0);
            }
            return k.Measure();
        }

        [Test]
        public void NoRoadsNoSkin()
        {
            Vec3[] v; int[] t;
            Ground((x, z) => 0f, out v, out t);
            int count = t.Length;
            Assert.That(RoadSkin.Add(ref v, ref t, new float[0], 0f, 0f, Size, Size), Is.EqualTo(0));
            Assert.That(RoadSkin.Add(ref v, ref t, null, 0f, 0f, Size, Size), Is.EqualTo(0));
            Assert.That(t.Length, Is.EqualTo(count));
        }

        [Test]
        public void ASlopingRoadGetsAFlatSkinLiftAboveIt()
        {
            Vec3[] v; int[] t; int ground;
            Func<float, float, float> h = (x, z) => 0.05f * x + 0.02f * z;
            Assert.That(Skin(h, out v, out t, out ground), Is.GreaterThan(0));
            var r = InnerKinks(v, t, ground);
            Assert.That(r.Triangles, Is.GreaterThan(100));
            Assert.That(SurfaceKinks.Percentile(r.Kinks, 100f), Is.LessThan(0.05f));
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.x < RoadSkin.Fade || p.x > Size - RoadSkin.Fade || Math.Abs(p.z - RoadZ) > HalfWidth - 0.5f) continue;
                Assert.That(p.y - h(p.x, p.z), Is.EqualTo(RoadSkin.Lift).Within(0.002f), $"at {p.x}, {p.z}");
            }
        }

        [Test]
        public void AFacetedRoadIsSmoothedAndStaysOverTheGround()
        {
            // Skyrim's land as the island samples it: a facet every 0.9 m, 4 degrees between each two.
            float cellSize = Size / 32f, rise = (float)Math.Tan(2.0 * Math.PI / 180.0) * cellSize;
            Func<float, float, float> h = (x, z) => ((int)Math.Round(x / cellSize) % 2) * rise + 0.03f * x;
            Vec3[] v; int[] t; int ground;
            Skin(h, out v, out t, out ground);

            var raw = new SurfaceKinks();
            for (int i = 0; i + 2 < ground; i += 3)
            {
                Vec3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                if (Math.Abs((a.z + b.z + c.z) / 3f - RoadZ) < HalfWidth - 1f) raw.Add(a, b, c, 0);
            }
            Assert.That(SurfaceKinks.Percentile(raw.Measure().Kinks, 90f), Is.GreaterThan(3.5f), "the ground is faceted");

            var skin = InnerKinks(v, t, ground);
            Assert.That(SurfaceKinks.Percentile(skin.Kinks, 90f), Is.LessThan(0.5f));
            Assert.That(SurfaceKinks.Percentile(skin.Kinks, 100f), Is.LessThan(1f));

            // Every crest is under the skin (the crests are on the skin's grid points).
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.x < RoadSkin.Fade || p.x > Size - RoadSkin.Fade || Math.Abs(p.z - RoadZ) > HalfWidth) continue;
                Assert.That(p.y, Is.GreaterThanOrEqualTo(h(p.x, p.z) + 0.005f), $"at {p.x}, {p.z}");
            }
        }

        [Test]
        public void TheSkinComesDownToTheGroundAtTheChunksEdges()
        {
            Vec3[] v; int[] t; int ground;
            Func<float, float, float> h = (x, z) => ((int)Math.Round(x / (Size / 32f)) % 2) * 0.03f;
            Skin(h, out v, out t, out ground);
            int edges = 0;
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.x > 0.01f && p.x < Size - 0.01f) continue;
                edges++;
                Assert.That(p.y, Is.EqualTo(h(p.x, p.z)).Within(0.001f), $"at {p.x}, {p.z}");
            }
            Assert.That(edges, Is.GreaterThan(0));
        }

        [Test]
        public void AWallBesideTheRoadStaysOutOfIt()
        {
            // A 1 m wall right at the road's north edge (inside its margin), flat road.
            Vec3[] v; int[] t; int ground;
            Func<float, float, float> h = (x, z) => z > RoadZ + HalfWidth + 0.3f ? 1f : 0f;
            Assert.That(Skin(h, out v, out t, out ground), Is.GreaterThan(0));
            Assert.That(LiftedAwayFrom(v, t, ground, p => p.z < RoadZ + HalfWidth - 1f, p => 0f), Is.GreaterThan(100));
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                Assert.That(p.y, Is.LessThanOrEqualTo(RoadSkin.Lift + 0.001f), $"at {p.x}, {p.z}");
            }
        }

        // Checks that the skin's inner points that far picks out, away from a wall or a deck's
        // edge, still lie Lift over the ground (the skin comes down only next to them); returns
        // how many it checked.
        static int LiftedAwayFrom(Vec3[] v, int[] t, int ground, Func<Vec3, bool> far, Func<Vec3, float> height)
        {
            int count = 0;
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.x < RoadSkin.Fade || p.x > Size - RoadSkin.Fade || Math.Abs(p.z - RoadZ) > HalfWidth - 1f || !far(p)) continue;
                count++;
                Assert.That(p.y - height(p), Is.EqualTo(RoadSkin.Lift).Within(0.002f), $"at {p.x}, {p.z}");
            }
            return count;
        }

        [Test]
        public void ABlockJustOffTheRoadDoesntLiftIt()
        {
            // A 0.25 m block from 0.1 m past the road's north edge (inside its margin), flat road.
            float edge = RoadZ + HalfWidth;
            Vec3[] v; int[] t; int ground;
            Func<float, float, float> h = (x, z) => z > edge + 0.1f && z < edge + 1.5f ? 0.25f : 0f;
            Assert.That(Skin(h, out v, out t, out ground), Is.GreaterThan(0));
            float flat = edge - Size / 32f;  // the ground is level up to its last point before the block
            int checkedPoints = 0;
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.z > flat + 0.01f) continue;
                checkedPoints++;
                Assert.That(p.y, Is.LessThanOrEqualTo(RoadSkin.Lift + 0.002f), $"at {p.x}, {p.z}");
            }
            Assert.That(checkedPoints, Is.GreaterThan(0));
        }

        [Test]
        public void ADeckOverTheRoadIsntJoinedToIt()
        {
            // A bridge deck 4 m up across the road, a static over the land: the island samples the
            // ground under it as the deck's top, and the deck's edge has no face between the two.
            Vec3[] v; int[] t;
            Ground((x, z) => 0.02f * x, out v, out t);
            float x0 = 12.1f, x1 = 15.9f, y = 4f;
            int d = v.Length;
            var deck = new Vec3[d + 4];
            Array.Copy(v, deck, d);
            deck[d] = new Vec3(x0, y, 0f); deck[d + 1] = new Vec3(x0, y, Size);
            deck[d + 2] = new Vec3(x1, y, Size); deck[d + 3] = new Vec3(x1, y, 0f);
            var tris = new List<int>(t) { d, d + 1, d + 2, d, d + 2, d + 3 };
            v = deck;
            t = tris.ToArray();
            int ground = t.Length;
            Assert.That(RoadSkin.Add(ref v, ref t, Road(), 0f, 0f, Size, Size), Is.GreaterThan(0));
            float apart = 2f * Size / 64f + RoadSkin.Blur;  // two grid steps past the plane fit's reach
            Assert.That(LiftedAwayFrom(v, t, ground, p => p.x < x0 - apart || p.x > x1 + apart, p => 0.02f * p.x), Is.GreaterThan(100));
            for (int i = ground; i + 2 < t.Length; i += 3)
            {
                float a = v[t[i]].y, b = v[t[i + 1]].y, c = v[t[i + 2]].y;
                float spread = Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c));
                Assert.That(spread, Is.LessThan(RoadSkin.MaxStep), $"near {v[t[i]].x}, {v[t[i]].z}");
            }

            // Where the skin stops, at the deck's edges too, it has come down onto the ground: no
            // step across the road for a wheel coming out from under the bridge.
            Func<float, float> under = x => x >= x0 && x <= x1 ? y : 0.02f * x;
            var edges = new Dictionary<long, int>();
            for (int i = ground; i + 2 < t.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int p = t[i + k], q = t[i + (k + 1) % 3];
                    long key = (long)Math.Min(p, q) << 32 | (uint)Math.Max(p, q);
                    int seen;
                    edges.TryGetValue(key, out seen);
                    edges[key] = seen + 1;
                }
            int open = 0;
            foreach (var e in edges)
            {
                if (e.Value != 1) continue;
                open++;
                foreach (int k in new[] { (int)(e.Key >> 32), (int)(e.Key & 0xffffffff) })
                    Assert.That(v[k].y, Is.EqualTo(under(v[k].x)).Within(0.005f), $"at {v[k].x}, {v[k].z}");
            }
            Assert.That(open, Is.GreaterThan(0));
        }

        [TestCase(28f, 0f, TestName = "ATwentyEightDegreeHillIsSkinned")]
        [TestCase(25f, 45f, TestName = "ASteepDiagonalIsSkinned")]
        [TestCase(25f, 90f, TestName = "ACamberedRoadIsSkinned")]
        public void ASteepRoadIsSkinned(float degrees, float heading)
        {
            // The ground rises by degrees towards heading (0 along the road, x; 90 across it, z).
            double g = Math.Tan(degrees * Math.PI / 180.0), a = heading * Math.PI / 180.0;
            float gx = (float)(g * Math.Cos(a)), gz = (float)(g * Math.Sin(a));
            Func<float, float, float> h = (x, z) => gx * x + gz * z;
            Vec3[] v; int[] t; int ground;
            Assert.That(Skin(h, out v, out t, out ground), Is.GreaterThan(0));
            // The kink probe leaves out triangles steeper than its UpCos (about 26 degrees), so past
            // that only the heights below say the skin is smooth.
            if (1.0 / Math.Sqrt(1 + gx * gx + gz * gz) >= SurfaceKinks.UpCos)
            {
                var r = InnerKinks(v, t, ground);
                Assert.That(r.Triangles, Is.GreaterThan(100));
                Assert.That(SurfaceKinks.Percentile(r.Kinks, 100f), Is.LessThan(0.05f));
            }
            int inner = 0;
            for (int i = ground; i < t.Length; i++)
            {
                var p = v[t[i]];
                if (p.x < RoadSkin.Fade || p.x > Size - RoadSkin.Fade || Math.Abs(p.z - RoadZ) > HalfWidth - 0.5f) continue;
                inner++;
                Assert.That(p.y - h(p.x, p.z), Is.EqualTo(RoadSkin.Lift).Within(0.002f), $"at {p.x}, {p.z}");
            }
            Assert.That(inner, Is.GreaterThan(500));
        }
    }
}
