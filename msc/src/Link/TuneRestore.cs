namespace PerkeleRim
{
    // What a tuned value goes back to when VehicleTune's Pause undoes a tune (Skyrim took the player back): MSC's own
    // value from before the tune while it is still as tuned, or the value MSC set meanwhile (a new shock absorber, a
    // tire swapped) when it isn't, so the hand-back never undoes MSC's own change. Unity-free, so the tests cover it.
    public static class TuneRestore
    {
        // Within this share of the tuned value (and 1e-4 absolute near zero) a value counts as still tuned: a float
        // written and read back through Unity's properties may come back a few ulps off.
        public const float Tolerance = 1e-4f;

        public static bool StillTuned(float now, float tuned) =>
            System.Math.Abs(now - tuned) <= Tolerance * System.Math.Max(1f, System.Math.Abs(tuned));

        // Each value back: was[i] where now[i] is still tuned[i], else now[i]; kept counts the ones MSC changed. Arrays
        // of different lengths go back as far as the shortest, the rest as now has them.
        public static float[] Back(float[] was, float[] tuned, float[] now, out int kept)
        {
            kept = 0;
            var back = (float[])now.Clone();
            int n = System.Math.Min(now.Length, System.Math.Min(was.Length, tuned.Length));
            for (int i = 0; i < n; i++)
            {
                if (StillTuned(now[i], tuned[i])) back[i] = was[i];
                else kept++;
            }
            return back;
        }
    }
}
