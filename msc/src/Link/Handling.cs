using System;
using System.Globalization;

namespace PerkeleRim
{
    // How a vehicle holds the road at speed (the spike's "handling", HandlingProbe): each physics step while it drives,
    // its speed, yaw rate, sideslip (the angle between where the body points and where it goes) and roll, and how many
    // of its wheels are in the air, on the ground but carrying next to nothing (UnityCar's raycast wheel: its spring
    // minus its rebound damper went to zero, so the tire has no grip), or at the end of their travel. Tallied by speed
    // band, so 20, 40 and 60 km/h can be compared, and a dart (the sideslip going past DartSlip after being under it)
    // counted once each. Unity-free, so the tests cover it.
    public static class Handling
    {
        // Lower edges of the speed bands (km/h); the last one is open.
        public static readonly float[] BandFrom = { 0f, 20f, 40f, 60f };
        // A wheel carries next to nothing under this share of its part of the vehicle's weight.
        public const float UnloadedShare = 0.1f;
        // A wheel is at the end of its travel from this share of it.
        public const float BottomedShare = 0.95f;
        // Sideslip (degrees) past which the car is going sideways: a dart.
        public const float DartSlip = 6f;
        // Under this speed (km/h) the sideslip means nothing (parked, creeping) and isn't counted.
        public const float SlipFromKmh = 8f;

        public struct Sample
        {
            public float Kmh;       // speed along the ground
            public float YawRate;   // degrees per second about the body's up
            public float SideSlip;  // degrees, + to the right
            public float Roll;      // degrees
            public int Wheels, Airborne, Unloaded, Bottomed;
        }

        public sealed class Band
        {
            public float From, To;  // km/h, To = infinity for the last
            public int Steps, WheelSteps, Airborne, Unloaded, Bottomed, Darts, SlipSteps;
            public int AllLoadedSteps;   // steps with every wheel on the ground and carrying
            public float MaxSlip, MaxYaw, MaxRoll;
            public double SlipSum;
        }

        public sealed class Tally
        {
            public readonly Band[] Bands;
            bool sliding;

            public Tally()
            {
                Bands = new Band[BandFrom.Length];
                for (int i = 0; i < Bands.Length; i++)
                    Bands[i] = new Band { From = BandFrom[i], To = i + 1 < BandFrom.Length ? BandFrom[i + 1] : float.PositiveInfinity };
            }

            public static int BandOf(float kmh)
            {
                int b = 0;
                for (int i = 0; i < BandFrom.Length; i++) if (kmh >= BandFrom[i]) b = i;
                return b;
            }

            // Adds one step; true when a dart starts on it.
            public bool Add(Sample s)
            {
                var b = Bands[BandOf(s.Kmh)];
                b.Steps++;
                b.WheelSteps += s.Wheels;
                b.Airborne += s.Airborne;
                b.Unloaded += s.Unloaded;
                b.Bottomed += s.Bottomed;
                if (s.Airborne == 0 && s.Unloaded == 0) b.AllLoadedSteps++;
                b.MaxYaw = Math.Max(b.MaxYaw, Math.Abs(s.YawRate));
                b.MaxRoll = Math.Max(b.MaxRoll, Math.Abs(s.Roll));
                if (s.Kmh < SlipFromKmh) { sliding = false; return false; }
                float slip = Math.Abs(s.SideSlip);
                b.MaxSlip = Math.Max(b.MaxSlip, slip);
                b.SlipSum += slip;
                b.SlipSteps++;
                bool dart = slip > DartSlip && !sliding;
                // Back under two thirds of DartSlip before another one counts, so a slip wavering at the line is one.
                if (dart) { sliding = true; b.Darts++; }
                else if (sliding && slip < DartSlip * 2f / 3f) sliding = false;
                return dart;
            }
        }

        // Sideslip in degrees from the body's velocity along its forward and its right (+ to the right); 0 when it
        // barely moves forward or backward.
        public static float SideSlip(float forward, float right)
        {
            if (Math.Abs(forward) < 0.5f) return 0f;
            return (float)(Math.Atan2(right, Math.Abs(forward)) * 180.0 / Math.PI);
        }

        static string F(float v, string f) => v.ToString(f, CultureInfo.InvariantCulture);

        static string Pct(int part, int whole) => whole > 0 ? F(100f * part / whole, "0.0") + "%" : "-";

        // The log's text for one band: "20-40 km/h, 812 steps: wheel-steps airborne 1.2%, unloaded 6.0%, bottomed 0.4%,
        // all four carrying 78.1%; sideslip 2.1 deg mean, 9.4 most, 3 darts; yaw 41 deg/s most; roll 8.2 deg most".
        public static string Text(Band b)
        {
            string range = float.IsPositiveInfinity(b.To) ? $"{F(b.From, "0")}+ km/h" : $"{F(b.From, "0")}-{F(b.To, "0")} km/h";
            if (b.Steps == 0) return $"{range}: none";
            return $"{range}, {b.Steps} steps: wheel-steps airborne {Pct(b.Airborne, b.WheelSteps)}, unloaded {Pct(b.Unloaded, b.WheelSteps)}, " +
                $"bottomed {Pct(b.Bottomed, b.WheelSteps)}, all carrying {Pct(b.AllLoadedSteps, b.Steps)}; " +
                $"sideslip {F(b.SlipSteps > 0 ? (float)(b.SlipSum / b.SlipSteps) : 0f, "0.0")} deg mean, {F(b.MaxSlip, "0.0")} most, " +
                $"{b.Darts} dart{(b.Darts == 1 ? "" : "s")}; yaw {F(b.MaxYaw, "0")} deg/s most; roll {F(b.MaxRoll, "0.0")} deg most";
        }

        // UnityCar's damper (Wheel.SuspensionForce): rate up to transition (m/s), above it fast x rate on the rest.
        // Positive speed compresses, negative extends (rebound, a negative force).
        public static float Damper(float speed, float bump, float rebound, float transition, float fastBump, float fastRebound)
        {
            if (speed > 0f)
                return speed < transition ? speed * bump : (speed - transition) * bump * fastBump + transition * bump;
            return speed > -transition ? speed * rebound : (speed + transition) * rebound * fastRebound - transition * rebound;
        }

        // How fast (m/s) a wheel may extend before its rebound damper cancels a spring carrying loadN, so the wheel
        // carries nothing and its tire has no grip though it touches the road; infinity when it never does.
        public static float UnloadSpeed(float loadN, float rebound, float transition, float fastRebound)
        {
            if (loadN <= 0f) return 0f;
            if (rebound <= 0f) return float.PositiveInfinity;
            if (loadN <= transition * rebound) return loadN / rebound;
            if (fastRebound <= 0f) return float.PositiveInfinity;
            return transition + (loadN - transition * rebound) / (rebound * fastRebound);
        }
    }
}
