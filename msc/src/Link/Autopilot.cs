using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // The test kit's driver (spike "autodrive"): drives the vehicle Kumpo sits in through waypoints by holding
    // MSC's own driving keys, as a player would, so a scenario can take the Satsuma out of the garage, down its
    // ramp and along the road. First gear only: in neutral it holds the clutch, shifts up once and lets the clutch
    // out as it gives gas. Steers toward the next waypoint, throttles up to the speed asked for, brakes above it
    // and near the last waypoint, and holds the brake and handbrake once there. Unity-free, so the tests cover it.
    public static class Autopilot
    {
        // MSC's default bindings (Unity KeyCodes; docs/FSM_MAP.md, cInput bindings).
        public const int Throttle = 119, Brake = 115, Left = 97, Right = 100, Clutch = 120, ShiftUp = 103, Handbrake = 32;

        public const float Reached = 8f * 70f;   // Skyrim units (8 m) from a waypoint that count as there
        public const float SteerDeadband = 4f;   // degrees of heading error left alone
        public const float SlowFor = 25f * 70f;  // Skyrim units before the last waypoint it slows down from
        public const float Crawl = 8f;           // km/h near the last waypoint
        public const float ClutchOutSeconds = 1.2f;

        public struct Step
        {
            public float X, Y;          // the vehicle's middle, Skyrim world units
            public float Heading;       // its forward's angle, degrees, 0 = +Y (north), 90 = +X (east), as Skyrim's
            public float Speed;         // km/h along its forward (negative backing up)
            public bool InNeutral;      // MSC's gearbox in neutral
            public float SinceShift;    // seconds since it shifted into first, large when it didn't
        }

        // The heading (degrees, Skyrim's: 0 north, clockwise) from (x, y) toward (tx, ty).
        public static float Bearing(float x, float y, float tx, float ty) =>
            (float)(Math.Atan2(tx - x, ty - y) * 180.0 / Math.PI);

        // a - b folded into -180..180: positive means b has to turn right (clockwise) to face a.
        public static float Turn(float a, float b)
        {
            float d = (a - b) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        // The keys to hold this frame toward waypoint (tx, ty), the last one when last; speed in km/h.
        public static List<int> Keys(Step s, float tx, float ty, bool last, float speed)
        {
            var keys = new List<int>();
            float dx = tx - s.X, dy = ty - s.Y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (last && distance <= Reached)
            {
                keys.Add(Brake);
                keys.Add(Handbrake);
                return keys;
            }
            float turn = Turn(Bearing(s.X, s.Y, tx, ty), s.Heading);
            if (turn > SteerDeadband) keys.Add(Right);
            else if (turn < -SteerDeadband) keys.Add(Left);
            if (s.InNeutral)
            {
                keys.Add(Clutch);
                keys.Add(ShiftUp);
                return keys;
            }
            float want = speed;
            if (last && distance < SlowFor) want = Math.Min(want, Crawl);
            if (Math.Abs(turn) > 60f) want = Math.Min(want, Crawl);  // a sharp corner, or turning round
            if (s.SinceShift < ClutchOutSeconds) keys.Add(Clutch);  // the clutch let out a moment after the shift
            if (s.Speed < want) keys.Add(Throttle);
            else if (s.Speed > want + 5f) keys.Add(Brake);
            return keys;
        }

        // The waypoint to head for: the first one not yet reached, from index on.
        public static int Next(IList<float[]> points, int index, float x, float y)
        {
            while (index < points.Count - 1)
            {
                float dx = points[index][0] - x, dy = points[index][1] - y;
                if (dx * dx + dy * dy > Reached * Reached) break;
                index++;
            }
            return index;
        }
    }
}
