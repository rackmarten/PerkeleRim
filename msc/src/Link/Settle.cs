using System;

namespace PerkeleRim
{
    // How a vehicle's body settles on its springs (the spike's "settle", SettleProbe): one signal (its pitch or roll in
    // degrees, or how deep its wheels are in their travel) sampled each physics step for a few seconds after a bump, a
    // stop or while it stands. Where it ends up is the mean of the last quarter; it has settled once it stays within a
    // band of that; an overshoot is a swing past the end value beyond the band, the other way from the swing before it.
    // A well damped car comes to rest within about a second with one overshoot at most; the Satsuma on MSC's 1000 Ns/m
    // dampers under a stiffer spring kept swinging. Unity-free, so the tests cover it.
    public static class Settle
    {
        public struct Result
        {
            public float SettledAfter;  // seconds from the first sample to the last one outside the band (0: never left it)
            public int Overshoots;      // swings past the end value, after the first one away from it
            public float Span;          // the largest minus the smallest sample
            public float EndSpan;       // the same over the last quarter: still moving at the end
            public float End;           // the end value
        }

        public static Result Analyze(float[] values, float step, float band)
        {
            var r = new Result();
            int n = values == null ? 0 : values.Length;
            if (n == 0) return r;
            int tail = Math.Max(1, n / 4);
            double sum = 0;
            for (int i = n - tail; i < n; i++) sum += values[i];
            r.End = (float)(sum / tail);
            float min = float.MaxValue, max = float.MinValue, endMin = float.MaxValue, endMax = float.MinValue;
            int lastOut = -1, side = 0, swings = 0;
            for (int i = 0; i < n; i++)
            {
                float v = values[i];
                min = Math.Min(min, v);
                max = Math.Max(max, v);
                if (i >= n - tail) { endMin = Math.Min(endMin, v); endMax = Math.Max(endMax, v); }
                float off = v - r.End;
                if (Math.Abs(off) <= band) continue;
                lastOut = i;
                int s = off > 0 ? 1 : -1;
                if (s != side) { swings++; side = s; }
            }
            r.SettledAfter = lastOut < 0 ? 0f : (lastOut + 1) * step;
            r.Overshoots = Math.Max(0, swings - 1);
            r.Span = max - min;
            r.EndSpan = endMax - endMin;
            return r;
        }

        // The log's text for one signal: "pitch settled after 0.42 s, 1 overshoot, span 1.20, still 0.02".
        public static string Text(string what, Result r) =>
            $"{what} settled after {r.SettledAfter.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} s, " +
            $"{r.Overshoots} overshoot{(r.Overshoots == 1 ? "" : "s")}, " +
            $"span {r.Span.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}, " +
            $"still {r.EndSpan.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
