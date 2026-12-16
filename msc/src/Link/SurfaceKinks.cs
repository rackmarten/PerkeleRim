using System;
using System.Collections.Generic;
using System.Globalization;

namespace PerkeleRim
{
    // How rough a driving surface is as a mesh, for the spike's "road kinks": the island's road against MSC's own asphalt.
    // A wheel rolling over an edge between two triangles changes its vertical speed at once, by its speed times the angle
    // between them (a 2 degree kink at 50 km/h is 0.5 m/s in one physics step), so the angles at the edges are measured,
    // and the steps where two meshes meet (the island's chunk seams). Only upward-facing triangles count (UpCos); corners
    // within Weld of each other are one corner, so meshes that share no vertices still meet. Unity-free; meters, y up.
    public sealed class SurfaceKinks
    {
        public const float UpCos = 0.9f;  // a triangle's normal at most about 26 degrees off up
        public const float Weld = 0.01f;  // meters

        struct Edge
        {
            public Vec3 Normal;  // the first triangle's
            public int Count;
            public float Length;
        }

        readonly Dictionary<long, Dictionary<long, Edge>> edges = new Dictionary<long, Dictionary<long, Edge>>();
        readonly Dictionary<long, float[]> corners = new Dictionary<long, float[]>();  // x z key: lowest, highest y and the first group
        readonly Dictionary<long, int> cornerGroup = new Dictionary<long, int>();
        readonly HashSet<long> seams = new HashSet<long>();  // x z keys two groups share
        public int Triangles { get; private set; }

        static long Q(float v) => (long)Math.Round(v / Weld);
        static long Key(Vec3 p) => (Q(p.x) & 0x1FFFFF) | ((Q(p.y) & 0x1FFFFF) << 21) | ((Q(p.z) & 0x1FFFFF) << 42);
        static long FlatKey(Vec3 p) => (Q(p.x) & 0xFFFFFFFF) | (Q(p.z) << 32);

        // One triangle of group (a mesh, or a chunk): left out unless it faces up.
        public bool Add(Vec3 a, Vec3 b, Vec3 c, int group)
        {
            var n = Cross(Sub(b, a), Sub(c, a));
            float len = (float)Math.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (len < 1e-9f) return false;
            n = new Vec3(n.x / len, n.y / len, n.z / len);
            if (n.y < 0f) n = new Vec3(-n.x, -n.y, -n.z);  // either winding
            if (n.y < UpCos) return false;
            Triangles++;
            AddEdge(a, b, n);
            AddEdge(b, c, n);
            AddEdge(c, a, n);
            Corner(a, group);
            Corner(b, group);
            Corner(c, group);
            return true;
        }

        void AddEdge(Vec3 p, Vec3 q, Vec3 n)
        {
            long kp = Key(p), kq = Key(q);
            if (kp == kq) return;
            if (kp > kq) { var t = kp; kp = kq; kq = t; }
            Dictionary<long, Edge> from;
            if (!edges.TryGetValue(kp, out from)) edges[kp] = from = new Dictionary<long, Edge>();
            Edge e;
            if (!from.TryGetValue(kq, out e)) e = new Edge { Normal = n, Length = Distance(p, q) };
            else if (e.Count == 1) e.Normal = new Vec3(AngleDeg(e.Normal, n), 0f, 0f);  // the kink, kept in x
            e.Count++;
            from[kq] = e;
        }

        void Corner(Vec3 p, int group)
        {
            long k = FlatKey(p);
            float[] span;
            if (!corners.TryGetValue(k, out span)) { corners[k] = new[] { p.y, p.y }; cornerGroup[k] = group; return; }
            span[0] = Math.Min(span[0], p.y);
            span[1] = Math.Max(span[1], p.y);
            if (cornerGroup[k] != group) seams.Add(k);
        }

        public sealed class Result
        {
            public int Triangles;
            public float[] Kinks;    // degrees, at the edges two triangles share, sorted
            public float[] Lengths;  // meters, those edges', sorted
            public int Open;         // edges only one triangle has: the selection's rim, or a crack
            public float[] Seams;    // meters, the height between two groups' corners at one x z, sorted
        }

        public Result Measure()
        {
            var kinks = new List<float>();
            var lengths = new List<float>();
            int open = 0;
            foreach (var from in edges.Values)
                foreach (var e in from.Values)
                {
                    if (e.Count == 1) { open++; continue; }
                    if (e.Count != 2) continue;  // a fan of more: a wall's foot, not a road
                    kinks.Add(e.Normal.x);
                    lengths.Add(e.Length);
                }
            var steps = new List<float>();
            foreach (var k in seams) steps.Add(corners[k][1] - corners[k][0]);
            kinks.Sort();
            lengths.Sort();
            steps.Sort();
            return new Result { Triangles = Triangles, Kinks = kinks.ToArray(), Lengths = lengths.ToArray(), Open = open, Seams = steps.ToArray() };
        }

        public static float Percentile(float[] sorted, float p)
        {
            if (sorted == null || sorted.Length == 0) return 0f;
            int i = (int)Math.Ceiling(p / 100f * sorted.Length) - 1;
            return sorted[Math.Max(0, Math.Min(sorted.Length - 1, i))];
        }

        public static float ShareOver(float[] sorted, float limit)
        {
            if (sorted == null || sorted.Length == 0) return 0f;
            int n = 0;
            foreach (var v in sorted) if (v > limit) n++;
            return 100f * n / sorted.Length;
        }

        public static string Text(Result r)
        {
            var c = CultureInfo.InvariantCulture;
            string s = string.Format(c,
                "{0} triangles, {1} shared edges (median {2:0.00} m long), kink p50 {3:0.00} p90 {4:0.00} p99 {5:0.00} max {6:0.0} deg, over 1 deg {7:0.0}%, over 2 {8:0.0}%, over 5 {9:0.0}%, {10} open edges",
                r.Triangles, r.Kinks.Length, Percentile(r.Lengths, 50f), Percentile(r.Kinks, 50f), Percentile(r.Kinks, 90f),
                Percentile(r.Kinks, 99f), Percentile(r.Kinks, 100f), ShareOver(r.Kinks, 1f), ShareOver(r.Kinks, 2f), ShareOver(r.Kinks, 5f), r.Open);
            if (r.Seams.Length > 0)
                s += string.Format(c, "; seams: {0} shared corners, step p50 {1:0.0} p99 {2:0.0} max {3:0.0} cm, over 1 cm {4:0.0}%",
                    r.Seams.Length, Percentile(r.Seams, 50f) * 100f, Percentile(r.Seams, 99f) * 100f, Percentile(r.Seams, 100f) * 100f, ShareOver(r.Seams, 0.01f));
            return s;
        }

        static Vec3 Sub(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
        static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        static float Distance(Vec3 a, Vec3 b) { var d = Sub(a, b); return (float)Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z); }

        static float AngleDeg(Vec3 a, Vec3 b)
        {
            double dot = Math.Max(-1.0, Math.Min(1.0, a.x * b.x + a.y * b.y + a.z * b.z));
            return (float)(Math.Acos(dot) * 180.0 / Math.PI);
        }
    }
}
