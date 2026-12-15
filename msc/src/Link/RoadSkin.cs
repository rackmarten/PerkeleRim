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
    // road under a deck keeps the ground's facets). Off the roads, and in the last Fade before
    // the chunk's edges, the skin comes down to the ground itself (so the ground's facets are back
    // for a meter or so at each seam): two chunks' skins meet on the ground where their chunks do,
    // whichever loads first.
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

        // Appends the skin over the road triangles inside the chunk's square (island x, z from x0, z0
        // to x1, z1) to vertices and triangles; returns how many triangles it added.
        public static int Add(ref Vec3[] vertices, ref int[] triangles, float[] roads, float x0, float z0, float x1, float z1)
        {
            if (triangles.Length < 3 || roads == null || roads.Length < 6) return 0;
            float minX = Math.Min(x0, x1), minZ = Math.Min(z0, z1), size = Math.Abs(x1 - x0);
            if (size <= 0 || Math.Abs(Math.Abs(z1 - z0) - size) > 0.01f * size) return 0;
            float cell = size / Side;
            int n = Side + 1;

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
            int raised = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int s = i * n + j;
                    double plane, q, r;
                    if (road[s] != Fillets.OnRoad || float.IsNaN(top[s]) || !Fit(top, road, h[s], i, j, n, reach, cell, out plane, out q, out r)) continue;
                    float edge = Math.Min(Math.Min(i, n - 1 - i), Math.Min(j, n - 1 - j)) * cell;
                    float w = Math.Min(1f, edge / Fade);
                    f[s] = h[s] + w * ((float)plane + Lift - h[s]);
                    if (f[s] - h[s] >= Raised) raised++;
                }
            if (raised == 0) return 0;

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
            var index = new Dictionary<int, int>();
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

            if (newTriangles.Count == 0 || vertices.Length + newVertices.Count > MaxVertices) return 0;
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
