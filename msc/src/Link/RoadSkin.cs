using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // A smooth skin a couple of centimeters over the island's roads, so MSC's raycast wheels roll on
    // something like MSC's own asphalt instead of Skyrim's land as the island samples it.
    //
    // The island's ground is Skyrim's land sampled every 64 units (about 0.9 m) plus the statics on
    // it. On a road that makes a facet every 0.9 m with a few degrees between neighbors (a median of
    // 3.5 against MSC's asphalt's 0.1), and the odd short step where a static's edge meets the land.
    // A wheel crossing a kink at speed gets a kick of about speed times the angle in one physics
    // step, so above 40 km/h the cars hopped from facet to facet with their wheels off the ground.
    //
    // The chunk's top surface is sampled on a grid of Cell (the chunk's side over 64, about 0.46 m).
    // Every road point takes the highest road within one cell around it, over the road's own slope
    // there (so a crest or a step's top is mostly kept; the plane can still sit a centimeter or
    // two under a sharp one), then a plane is fitted through those around it within Blur and the
    // skin is that plane's height there, Lift above. Only points inside a road count, and of those
    // only the ones within MaxStep of the road point, so a kerb, a wall, a ditch or a bridge deck
    // over the road doesn't pull the skin up or down. A grid square with a corner more than
    // MaxStep off a raised corner's slope keeps the ground instead, and the skin around it comes
    // down onto the ground there: no skin climbs a wall or joins the road to a deck over it (the
    // road under a deck keeps the ground's facets). Off the roads the skin comes down to the ground
    // itself. At a chunk's edges (Seams) the first chunk's skin sets the height along its border and
    // a neighbor's skin leans over to that height in the last Fade, so a car crosses a seam on the
    // skin, not on the ground's facets; with no Seams the skin comes down to the ground there.
    // Unity-free, island meters, y up; triangles face up the way Unity expects.
    public static class RoadSkin
    {
        public const float Blur = 1.5f;
        public const float Lift = 0.02f;
        public const float MaxStep = 0.3f;
        public const float Fade = 1.5f;
        const int Side = 64;            // cells along a chunk's side
        const float Raised = 0.005f;    // a grid square with no corner this far over the ground isn't skin
        const int MaxVertices = 65000;  // a Unity 5 mesh indexes with 16 bits; past this the chunk keeps its ground

        // The skin's height on the chunks' borders, shared by the chunks that meet there, so two
        // chunks' skins meet each other at a seam instead of both coming down to the ground. Each
        // chunk samples only its own triangles, and a static that crosses a seam belongs to one chunk
        // (by its middle) without being cut, so the two sides' grounds can differ by a few
        // centimeters along a seam. Points are keyed on the grid of every chunk, counted from Origin
        // (a chunk's corner). Every chunk keeps its own heights there and reads its neighbors': a
        // chunk built again (resent with better sampling, a door moved) meets the neighbors as they
        // are built, and a dropped chunk's heights go with it (Forget).
        public sealed class Seams
        {
            public readonly float OriginX, OriginZ;
            readonly Dictionary<long, List<KeyValuePair<long, float>>> heights = new Dictionary<long, List<KeyValuePair<long, float>>>();
            readonly Dictionary<long, List<long>> keptBy = new Dictionary<long, List<long>>();

            public Seams(float originX, float originZ)
            {
                OriginX = originX;
                OriginZ = originZ;
            }

            // How many border points have a height kept.
            public int Count { get { return heights.Count; } }

            internal static long Pack(long i, long j) { return (i << 32) ^ (j & 0xffffffffL); }

            internal long Chunk(float minX, float minZ, float size)
            {
                return Pack((long)Math.Round((minX - OriginX) / size), (long)Math.Round((minZ - OriginZ) / size));
            }

            // The height another chunk than this one keeps at the point.
            internal bool TryGet(long chunk, long key, out float y)
            {
                List<KeyValuePair<long, float>> list;
                if (heights.TryGetValue(key, out list))
                    foreach (var kv in list)
                        if (kv.Key != chunk) { y = kv.Value; return true; }
                y = 0;
                return false;
            }

            internal void Keep(long chunk, long key, float y)
            {
                List<KeyValuePair<long, float>> list;
                if (!heights.TryGetValue(key, out list)) heights[key] = list = new List<KeyValuePair<long, float>>(2);
                list.Add(new KeyValuePair<long, float>(chunk, y));
                List<long> keys;
                if (!keptBy.TryGetValue(chunk, out keys)) keptBy[chunk] = keys = new List<long>();
                keys.Add(key);
            }

            internal void Forget(long chunk)
            {
                List<long> keys;
                if (!keptBy.TryGetValue(chunk, out keys)) return;
                foreach (long key in keys)
                {
                    List<KeyValuePair<long, float>> list;
                    if (!heights.TryGetValue(key, out list)) continue;
                    list.RemoveAll(kv => kv.Key == chunk);
                    if (list.Count == 0) heights.Remove(key);
                }
                keptBy.Remove(chunk);
            }

            // Drops the heights the chunk over the square (island x, z from x0, z0 to x1, z1) kept,
            // when the chunk itself is dropped.
            public void Forget(float x0, float z0, float x1, float z1)
            {
                float size = Math.Abs(x1 - x0);
                if (size > 0) Forget(Chunk(Math.Min(x0, x1), Math.Min(z0, z1), size));
            }
        }

        // Appends the skin over the road triangles inside the chunk's square (island x, z from x0, z0
        // to x1, z1) to vertices and triangles; returns how many triangles it added. With seams, the
        // skin meets the skins already on the chunk's borders (Seams) and leaves its own border there
        // for the chunks to come; without, it comes down to the ground in the last Fade to the border.
        public static int Add(ref Vec3[] vertices, ref int[] triangles, float[] roads, float x0, float z0, float x1, float z1, Seams seams = null)
        {
            float minX = Math.Min(x0, x1), minZ = Math.Min(z0, z1), size = Math.Abs(x1 - x0);
            if (size <= 0 || Math.Abs(Math.Abs(z1 - z0) - size) > 0.01f * size) return 0;
            float cell = size / Side;
            int n = Side + 1;
            long chunkX = 0, chunkZ = 0, chunk = 0;
            if (seams != null)
            {
                chunkX = (long)Math.Round((minX - seams.OriginX) / size);
                chunkZ = (long)Math.Round((minZ - seams.OriginZ) / size);
                chunk = seams.Chunk(minX, minZ, size);
                seams.Forget(chunk);
            }
            if (triangles.Length < 3 || roads == null || roads.Length < 6) return 0;

            var h = Fillets.Sample(vertices, triangles, minX, minZ, n, n, cell);
            var road = Fillets.RoadMask(roads, minX, minZ, n, n, cell);

            // The ground's slope around each road point: a plane through the road within Blur. Only
            // points inside a road count here and below: a kerb or a block just off the road isn't road.
            int reach = (int)Math.Ceiling(Blur / cell);
            var slopeX = new float[n * n];
            var slopeZ = new float[n * n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int s = i * n + j;
                    double p, q, r;
                    if (road[s] == Fillets.OnRoad && !float.IsNaN(h[s]) && Fit(h, road, h[s], i, j, n, reach, cell, out p, out q, out r))
                    {
                        slopeX[s] = (float)q;
                        slopeZ[s] = (float)r;
                    }
                }

            // The highest ground within a cell around each road point, over that slope (so a crest
            // or a step's top isn't cut through, and a plain slope isn't lifted).
            var top = new float[n * n];
            for (int s = 0; s < top.Length; s++) top[s] = float.NaN;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int s = i * n + j;
                    if (road[s] != Fillets.OnRoad || float.IsNaN(h[s])) continue;
                    float over = 0;
                    for (int a = Math.Max(0, i - 1); a <= Math.Min(n - 1, i + 1); a++)
                        for (int b = Math.Max(0, j - 1); b <= Math.Min(n - 1, j + 1); b++)
                        {
                            float t = h[a * n + b];
                            if (road[a * n + b] != Fillets.OnRoad || float.IsNaN(t) || Math.Abs(t - h[s]) > MaxStep) continue;
                            over = Math.Max(over, t - h[s] - slopeX[s] * (a - i) * cell - slopeZ[s] * (b - j) * cell);
                        }
                    top[s] = h[s] + over;
                }

            // A plane through the tops within Blur of each road point.
            var f = (float[])h.Clone();
            var planed = new bool[n * n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int s = i * n + j;
                    double plane, q, r;
                    if (road[s] != Fillets.OnRoad || float.IsNaN(top[s]) || !Fit(top, road, h[s], i, j, n, reach, cell, out plane, out q, out r)) continue;
                    planed[s] = true;
                    float w = 1f;
                    if (seams == null) w = Math.Min(1f, Math.Min(Math.Min(i, n - 1 - i), Math.Min(j, n - 1 - j)) * cell / Fade);
                    f[s] = h[s] + w * ((float)plane + Lift - h[s]);
                }

            // Welded: the border points a neighbor's skin already set take that height, and the skin
            // leans over to them in the last Fade before the border. A height more than MaxStep off is
            // a wall or a deck on the neighbor's side, not the same road: that point stays as it is.
            // A road point with no plane of its own (too little road around it) takes the neighbor's
            // height too, so the neighbor's skin comes down onto this chunk's ground over one grid
            // step instead of ending in a Lift-high step.
            if (seams != null)
            {
                var off = new float[n * n];
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        int s = i * n + j;
                        float y;
                        if ((i != 0 && j != 0 && i != n - 1 && j != n - 1) || !seams.TryGet(chunk, Key(i, j), out y)) continue;
                        if (planed[s] && Math.Abs(y - f[s]) <= MaxStep) off[s] = y - f[s];
                        else if (!planed[s] && road[s] == Fillets.OnRoad && !float.IsNaN(h[s]) && Math.Abs(y - h[s]) <= MaxStep)
                        {
                            f[s] = y;
                            planed[s] = true;
                        }
                    }
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        int s = i * n + j;
                        if (!planed[s]) continue;
                        // The nearest border point, straight out.
                        int bi = i, bj = j, edge = i;
                        if (n - 1 - i < edge) { edge = n - 1 - i; }
                        if (j < edge) { edge = j; }
                        if (n - 1 - j < edge) { edge = n - 1 - j; }
                        if (edge == i) bi = 0;
                        else if (edge == n - 1 - i) bi = n - 1;
                        else if (edge == j) bj = 0;
                        else bj = n - 1;
                        float w = Math.Min(1f, edge * cell / Fade);
                        f[s] += (1f - w) * off[bi * n + bj];
                    }
            }
            var index = new Dictionary<int, int>();
            int raised = 0;
            for (int s = 0; s < f.Length; s++)
                if (planed[s] && f[s] - h[s] >= Raised) raised++;
            if (raised == 0) { KeepBorder(false); return 0; }

            // Grid squares with a corner raised become the skin; the others keep the ground. So does a
            // square with a corner more than MaxStep off a raised corner's slope: it spans a wall, a
            // kerb's top or a deck's edge (the ground under a bridge samples as the deck's top).
            // Such a square's corners come down onto the ground, so the skin squares around it slope
            // down to it over one cell instead of ending in a Lift-high step across the road (where
            // a road comes out from under a bridge, say). Bringing a corner down can put a square
            // next to it over MaxStep too, so again until none is.
            var down = new List<int>();
            for (int pass = 0; pass < n; pass++)
            {
                down.Clear();
                for (int i = 0; i + 1 < n; i++)
                    for (int j = 0; j + 1 < n; j++)
                    {
                        int c00 = i * n + j, c10 = c00 + n, c01 = c00 + 1, c11 = c10 + 1;
                        if (float.IsNaN(h[c00]) || float.IsNaN(h[c10]) || float.IsNaN(h[c01]) || float.IsNaN(h[c11])) continue;
                        if (Steps(c00, c10, c01, c11) || Steps(c10, c00, c01, c11) || Steps(c01, c00, c10, c11) || Steps(c11, c00, c10, c01))
                        {
                            down.Add(c00); down.Add(c10); down.Add(c01); down.Add(c11);
                        }
                    }
                if (down.Count == 0) break;
                foreach (int c in down) f[c] = h[c];
            }

            var newVertices = new List<Vec3>();
            var newTriangles = new List<int>();
            int baseIndex = vertices.Length;
            for (int i = 0; i + 1 < n; i++)
                for (int j = 0; j + 1 < n; j++)
                {
                    int c00 = i * n + j, c10 = c00 + n, c01 = c00 + 1, c11 = c10 + 1;
                    if (float.IsNaN(h[c00]) || float.IsNaN(h[c10]) || float.IsNaN(h[c01]) || float.IsNaN(h[c11])) continue;
                    if (f[c00] - h[c00] < Raised && f[c10] - h[c10] < Raised && f[c01] - h[c01] < Raised && f[c11] - h[c11] < Raised) continue;
                    if (Steps(c00, c10, c01, c11) || Steps(c10, c00, c01, c11) || Steps(c01, c00, c10, c11) || Steps(c11, c00, c10, c01)) continue;
                    int v00 = Vertex(c00), v10 = Vertex(c10), v01 = Vertex(c01), v11 = Vertex(c11);
                    newTriangles.Add(v00); newTriangles.Add(v01); newTriangles.Add(v11);
                    newTriangles.Add(v00); newTriangles.Add(v11); newTriangles.Add(v10);
                }

            if (newTriangles.Count == 0 || vertices.Length + newVertices.Count > MaxVertices) { KeepBorder(false); return 0; }
            KeepBorder(true);
            var v = new Vec3[vertices.Length + newVertices.Count];
            Array.Copy(vertices, v, vertices.Length);
            newVertices.CopyTo(v, vertices.Length);
            var tr = new int[triangles.Length + newTriangles.Count];
            Array.Copy(triangles, tr, triangles.Length);
            newTriangles.CopyTo(tr, triangles.Length);
            vertices = v;
            triangles = tr;
            return newTriangles.Count / 3;

            // Whether raised corner c has one of its square's other corners more than MaxStep off its slope.
            bool Steps(int c, int d, int e, int g)
            {
                return f[c] - h[c] >= Raised && (Off(c, d) || Off(c, e) || Off(c, g));
            }

            bool Off(int c, int d)
            {
                float expected = f[c] + slopeX[c] * (d / n - c / n) * cell + slopeZ[c] * (d % n - c % n) * cell;
                return Math.Abs(f[d] - expected) > MaxStep;
            }

            // The neighbors' skins meet this chunk's surface at its border: the skin where a skin
            // square touches the point, the ground elsewhere on the road (and all of it when the
            // chunk got no skin).
            void KeepBorder(bool withSkin)
            {
                if (seams == null) return;
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        int s = i * n + j;
                        if ((i != 0 && j != 0 && i != n - 1 && j != n - 1) || road[s] != Fillets.OnRoad || float.IsNaN(h[s])) continue;
                        seams.Keep(chunk, Key(i, j), withSkin && index.ContainsKey(s) ? f[s] : h[s]);
                    }
            }

            long Key(int i, int j)
            {
                return Seams.Pack(chunkX * Side + i, chunkZ * Side + j);
            }

            int Vertex(int c)
            {
                int k;
                if (index.TryGetValue(c, out k)) return k;
                k = baseIndex + newVertices.Count;
                newVertices.Add(new Vec3(minX + (c / n) * cell, f[c], minZ + (c % n) * cell));
                index[c] = k;
                return k;
            }
        }

        // The least-squares plane y = p + q dx + r dz through the road points of y within Blur of
        // (i, j) and within MaxStep of level (NaN points left out); their mean, level, when they're
        // all on a line.
        static bool Fit(float[] y, byte[] road, float level, int i, int j, int n, int reach, float cell, out double p, out double q, out double r)
        {
            double sw = 0, sx = 0, sz = 0, sxx = 0, sxz = 0, szz = 0, sy = 0, sxy = 0, szy = 0;
            for (int a = Math.Max(0, i - reach); a <= Math.Min(n - 1, i + reach); a++)
                for (int b = Math.Max(0, j - reach); b <= Math.Min(n - 1, j + reach); b++)
                {
                    float t = y[a * n + b];
                    if (road[a * n + b] != Fillets.OnRoad || float.IsNaN(t) || Math.Abs(t - level) > MaxStep) continue;
                    double dx = (a - i) * cell, dz = (b - j) * cell;
                    if (dx * dx + dz * dz > Blur * Blur) continue;
                    sw += 1; sx += dx; sz += dz; sxx += dx * dx; sxz += dx * dz; szz += dz * dz;
                    sy += t; sxy += dx * t; szy += dz * t;
                }
            p = q = r = 0;
            if (sw < 1) return false;
            // | sw  sx  sz  | |p|   |sy |
            // | sx  sxx sxz | |q| = |sxy|
            // | sz  sxz szz | |r|   |szy|
            double det = sw * (sxx * szz - sxz * sxz) - sx * (sx * szz - sxz * sz) + sz * (sx * sxz - sxx * sz);
            if (Math.Abs(det) < 1e-6 * Math.Max(1, sw * sw * sw) * cell * cell * cell * cell) { p = sy / sw; return true; }
            p = (sy * (sxx * szz - sxz * sxz) - sx * (sxy * szz - sxz * szy) + sz * (sxy * sxz - sxx * szy)) / det;
            q = (sw * (sxy * szz - sxz * szy) - sy * (sx * szz - sxz * sz) + sz * (sx * szy - sxy * sz)) / det;
            r = (sw * (sxx * szy - sxy * sxz) - sx * (sx * szy - sxy * sz) + sy * (sx * sxz - sxx * sz)) / det;
            return true;
        }
    }
}
