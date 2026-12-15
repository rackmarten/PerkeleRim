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

        // Two chunks side by side along a faceted road, x 0 to Size and Size to 2 Size, welded at
        // x = Size. Each fits its planes to its own side only, so unwelded their skins would differ
        // there. With static, the first one's ground has a static 6 cm high over its last half meter
        // that the second's hasn't (a static belongs to the chunk that holds its middle and isn't cut
        // at the seam).
        static float Facets(float x, float z) { return 0.02f * x + 0.03f * (float)Math.Sin(x * 2.1f) + 0.01f * z; }

        static Vec3[] Welded(bool firstOneFirst, bool withStatic, out Vec3[] second)
        {
            var seams = new RoadSkin.Seams(0f, 0f);
            var road = new[] { -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth,
                               -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth, -1f, RoadZ + HalfWidth };
            Vec3[] a, b; int[] ta, tb;
            Ground((x, z) => Facets(x, z) + (withStatic && x > Size - 0.5f ? 0.06f : 0f), out a, out ta);
            Ground((x, z) => Facets(x + Size, z), out b, out tb);
            for (int i = 0; i < b.Length; i++) b[i] = new Vec3(b[i].x + Size, b[i].y, b[i].z);
            int fromA = ta.Length, fromB = tb.Length;
            if (firstOneFirst)
            {
                Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
                Assert.That(RoadSkin.Add(ref b, ref tb, road, Size, 0f, 2 * Size, Size, seams), Is.GreaterThan(0));
            }
            else
            {
                Assert.That(RoadSkin.Add(ref b, ref tb, road, Size, 0f, 2 * Size, Size, seams), Is.GreaterThan(0));
                Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
            }
            Assert.That(seams.Count, Is.GreaterThan(0));
            second = SkinVertices(b, tb, fromB);
            return SkinVertices(a, ta, fromA);
        }

        static Vec3[] SkinVertices(Vec3[] v, int[] t, int from)
        {
            var seen = new HashSet<int>();
            var list = new List<Vec3>();
            for (int i = from; i < t.Length; i++)
                if (seen.Add(t[i])) list.Add(v[t[i]]);
            return list.ToArray();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TwoChunksSkinsMeetOverTheirSeam(bool firstOneFirst)
        {
            Vec3[] b;
            var a = Welded(firstOneFirst, false, out b);
            int met = 0;
            foreach (var p in a)
            {
                if (Math.Abs(p.x - Size) > 0.001f || Math.Abs(p.z - RoadZ) > HalfWidth - 1f) continue;
                Vec3 q = default(Vec3);
                bool found = false;
                foreach (var o in b)
                    if (Math.Abs(o.x - Size) < 0.001f && Math.Abs(o.z - p.z) < 0.001f) { q = o; found = true; }
                Assert.That(found, $"no skin across the seam at z {p.z}");
                Assert.That(q.y, Is.EqualTo(p.y).Within(0.0001f), $"at z {p.z}");
                // On the skin, not down on either chunk's ground.
                Assert.That(p.y - Facets(Size, p.z), Is.GreaterThan(RoadSkin.Lift / 2f), $"at z {p.z}");
                met++;
            }
            Assert.That(met, Is.GreaterThan(5));
        }

        // The chunk with the static on its last half meter came first, so its skin set the seam's
        // height over the static, and the next chunk's skin leans down from there with no step at the
        // seam. (Had the other come first, the static would stand out of the skin by what it stands
        // over the other's ground, as it does on the bare ground.)
        [Test]
        public void ASkinOverAStaticAtTheSeamLeansDownFromIt()
        {
            Vec3[] b;
            var a = Welded(true, true, out b);
            // Along a line down the road the skin's height changes like the ground's slope, with no step at the seam.
            var line = new SortedDictionary<float, float>();
            foreach (var p in a) if (Math.Abs(p.z - RoadZ) < Size / 128f) line[p.x] = p.y;
            foreach (var p in b) if (Math.Abs(p.z - RoadZ) < Size / 128f) line[p.x] = p.y;
            float? lastX = null, lastY = null;
            int steps = 0;
            foreach (var kv in line)
            {
                if (lastX.HasValue && kv.Key - lastX.Value < Size / 32f)
                {
                    float slope = (kv.Value - lastY.Value) / (kv.Key - lastX.Value);
                    Assert.That(Math.Abs(slope - 0.02f), Is.LessThan(0.12f), $"at x {kv.Key}");
                    steps++;
                }
                lastX = kv.Key; lastY = kv.Value;
            }
            Assert.That(steps, Is.GreaterThan(100));
        }

        // A chunk built again (resent without the static, say) sets its seam anew instead of keeping
        // the height it set the first time, and the neighbor built again after it meets it there.
        [Test]
        public void AChunkBuiltAgainSetsItsSeamAnew()
        {
            var seams = new RoadSkin.Seams(0f, 0f);
            var road = new[] { -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth,
                               -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth, -1f, RoadZ + HalfWidth };
            Vec3[] a, b; int[] ta, tb;
            Ground((x, z) => Facets(x, z) + (x > Size - 0.5f ? 0.2f : 0f), out a, out ta);
            Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
            Ground((x, z) => Facets(x, z), out a, out ta);
            int fromA = ta.Length;
            Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
            Ground((x, z) => Facets(x + Size, z), out b, out tb);
            for (int i = 0; i < b.Length; i++) b[i] = new Vec3(b[i].x + Size, b[i].y, b[i].z);
            int fromB = tb.Length;
            Assert.That(RoadSkin.Add(ref b, ref tb, road, Size, 0f, 2 * Size, Size, seams), Is.GreaterThan(0));
            var sa = SkinVertices(a, ta, fromA);
            var sb = SkinVertices(b, tb, fromB);
            int met = 0;
            foreach (var p in sa)
            {
                if (Math.Abs(p.x - Size) > 0.001f || Math.Abs(p.z - RoadZ) > HalfWidth - 1f) continue;
                Assert.That(p.y - Facets(Size, p.z), Is.LessThan(0.1f), $"still over the old static at z {p.z}");
                foreach (var o in sb)
                    if (Math.Abs(o.x - Size) < 0.001f && Math.Abs(o.z - p.z) < 0.001f)
                    {
                        Assert.That(o.y, Is.EqualTo(p.y).Within(0.0001f), $"at z {p.z}");
                        met++;
                    }
            }
            Assert.That(met, Is.GreaterThan(5));
        }

        // A chunk built again after its neighbor meets the neighbor's skin, not the height it set
        // itself the first time.
        [Test]
        public void AChunkBuiltAgainMeetsTheNeighborBuiltBeforeIt()
        {
            var seams = new RoadSkin.Seams(0f, 0f);
            var road = new[] { -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth,
                               -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth, -1f, RoadZ + HalfWidth };
            Vec3[] a, b; int[] ta, tb;
            Ground((x, z) => Facets(x, z) + (x > Size - 0.5f ? 0.06f : 0f), out a, out ta);
            Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
            Ground((x, z) => Facets(x + Size, z), out b, out tb);
            for (int i = 0; i < b.Length; i++) b[i] = new Vec3(b[i].x + Size, b[i].y, b[i].z);
            int fromB = tb.Length;
            Assert.That(RoadSkin.Add(ref b, ref tb, road, Size, 0f, 2 * Size, Size, seams), Is.GreaterThan(0));
            Ground((x, z) => Facets(x, z), out a, out ta);
            int fromA = ta.Length;
            Assert.That(RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams), Is.GreaterThan(0));
            var sa = SkinVertices(a, ta, fromA);
            var sb = SkinVertices(b, tb, fromB);
            int met = 0;
            foreach (var p in sa)
            {
                if (Math.Abs(p.x - Size) > 0.001f || Math.Abs(p.z - RoadZ) > HalfWidth - 1f) continue;
                foreach (var o in sb)
                    if (Math.Abs(o.x - Size) < 0.001f && Math.Abs(o.z - p.z) < 0.001f)
                    {
                        Assert.That(p.y, Is.EqualTo(o.y).Within(0.0001f), $"at z {p.z}");
                        met++;
                    }
            }
            Assert.That(met, Is.GreaterThan(5));
        }

        // A neighbor height more than MaxStep off (a wall or a deck on its side) is left alone: the
        // skin doesn't climb to it.
        [Test]
        public void ANeighborHeightFarOffIsNotMet()
        {
            var seams = new RoadSkin.Seams(0f, 0f);
            var road = new[] { -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth,
                               -1f, RoadZ - HalfWidth, 2 * Size + 1f, RoadZ + HalfWidth, -1f, RoadZ + HalfWidth };
            Vec3[] a, b; int[] ta, tb;
            Ground((x, z) => Facets(x, z) + 1f, out a, out ta);
            RoadSkin.Add(ref a, ref ta, road, 0f, 0f, Size, Size, seams);
            Ground((x, z) => Facets(x + Size, z), out b, out tb);
            for (int i = 0; i < b.Length; i++) b[i] = new Vec3(b[i].x + Size, b[i].y, b[i].z);
            int fromB = tb.Length;
            Assert.That(RoadSkin.Add(ref b, ref tb, road, Size, 0f, 2 * Size, Size, seams), Is.GreaterThan(0));
            foreach (var p in SkinVertices(b, tb, fromB))
                Assert.That(p.y - Facets(p.x, p.z), Is.LessThan(RoadSkin.Lift + 0.05f), $"at {p.x}, {p.z}");
        }

        // Chunks are counted from the origin, below it too, and a chunk's heights go when it is
        // dropped, its corners given either way round.
        [Test]
        public void ADroppedChunkFarFromTheOriginLeavesNoHeights()
        {
            var seams = new RoadSkin.Seams(-1234.5f, 517.3f);
            float x0 = -1234.5f - 3 * Size, z0 = 517.3f - 2 * Size;
            var road = new[] { x0 - 1f, z0 + RoadZ - HalfWidth, x0 + Size + 1f, z0 + RoadZ - HalfWidth, x0 + Size + 1f, z0 + RoadZ + HalfWidth,
                               x0 - 1f, z0 + RoadZ - HalfWidth, x0 + Size + 1f, z0 + RoadZ + HalfWidth, x0 - 1f, z0 + RoadZ + HalfWidth };
            Vec3[] a; int[] ta;
            Ground((x, z) => Facets(x, z), out a, out ta);
            for (int i = 0; i < a.Length; i++) a[i] = new Vec3(a[i].x + x0, a[i].y, a[i].z + z0);
            Assert.That(RoadSkin.Add(ref a, ref ta, road, x0, z0, x0 + Size, z0 + Size, seams), Is.GreaterThan(0));
            Assert.That(seams.Count, Is.GreaterThan(0));
            seams.Forget(x0 + Size, z0 + Size, x0, z0);
            Assert.That(seams.Count, Is.EqualTo(0));
        }
    }
}
