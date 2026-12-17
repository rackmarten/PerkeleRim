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
        public const int Throttle = 119, Brake = 115, Left = 97, Right = 100, Clutch = 120, ShiftUp = 103, ShiftDown = 98, Handbrake = 32;

        public const float Reached = 8f * 70f;   // Skyrim units (8 m) from a waypoint that count as there
        // Degrees of heading error left alone. At 4 the built Satsuma left its pit at 50 against the lane's 46.7, drifted
        // about 0.3 m sideways and caught a wheel on the pit's edge.
        public const float SteerDeadband = 1.5f;
        // Seconds of the yaw rate taken off the heading error, so it lets go of a key before the heading gets there.
        // Steering on the error alone (a key is the full lock, MSC's steering gets there in about 0.05 s), the built
        // Satsuma wove from side to side on a straight road at 20 km/h, about 30 deg/s each way every 0.7 s.
        public const float SteerLead = 0.25f;
        // Sideways g it turns at the most: turning faster than that one way (a yaw rate of LateralG x g / speed), it
        // doesn't press that way's key, and MSC's steering lets back toward the middle. Without it, at 45 km/h the
        // Satsuma wove at 50 to 75 deg/s (over 1 g sideways) and was up on two wheels every second.
        public const float LateralG = 0.4f;
        public const float SlowFor = 25f * 70f;  // Skyrim units before the last waypoint it slows down from
        public const float Crawl = 8f;           // km/h near the last waypoint
        public const float ClutchOutSeconds = 1.2f;
        // Engine revs below which, in gear, it gives gas whatever the speed (the built Satsuma idles at about 1000 and
        // stalled on a bump leaving the bay, the throttle off above the speed asked for), and below which it also holds
        // the clutch down, about to stall. Clutching at the higher one too, it drove only in pulses at 1 to 2 km/h (at a
        // walk first gear turns the engine slower than its idle). Clutching at 600 it never climbed the bay's front kerb
        // (full throttle, the clutch down, nothing at the wheels); MSC's engine stalls only under 100.
        public const float StallRpm = 900f;
        public const float ClutchRpm = 350f;
        // Slow (under SlipBelow km/h), losing speed and wanting to go faster, in gear: as a driver climbs a step from a crawl, full gas
        // and the clutch slipped to hold the revs about SlipRpm (down below it, let out above it, every frame: MSC smooths
        // its clutch input, so that is a partly let-out clutch), not the revs sagging to the floor. A step in the bay's
        // floor stopped the built Satsuma at 8 km/h in first gear about half the time; letting the revs sag, it stalled.
        // Otherwise only while it loses speed: slipping at any crawl, it held the revs up and crept at 4 km/h on a flat road.
        // Setting off (LaunchSeconds after the shift) it slips the clutch the same way even gaining speed: on the starter
        // save's freshly built Satsuma (idling at about 875) the revs fell from 2400 to nothing in the first metre of a
        // launch on the road, still gaining speed, so the rule above never came in.
        public const float SlipBelow = 5f;
        public const float SlipRpm = 1700f;
        public const float LaunchSeconds = 5f;
        // km/h over the speed asked for at which it brakes. Creeping, a player holds the speed down the ramp: coasting
        // down it on the BrakeOver alone, the built Satsuma reached the ramp's foot at 10 to 13 km/h instead of 8 and
        // stalled where the deck meets the road and the road rises again.
        public const float BrakeOver = 5f, CreepBrakeOver = 2f;
        // Up the gears ("gears=N", first only by default): up a gear over UpRpm wanting more speed, down one under DownRpm,
        // at most one shift every ShiftGap seconds. A shift holds the clutch, the gas off, and taps the shift key once the
        // clutch has been down ShiftAfter seconds, again every second it didn't take (MSC reads the key's press, not it held).
        public const float UpRpm = 4500f, DownRpm = 1600f, ShiftGap = 1.5f, ShiftAfter = 0.3f;

        public struct Step
        {
            public float X, Y;          // the vehicle's middle, Skyrim world units
            public float Heading;       // its forward's angle, degrees, 0 = +Y (north), 90 = +X (east), as Skyrim's
            public float YawRate;       // degrees a second its heading turns (+ to the right), 0 when not known
            public float Speed;         // km/h along its forward (negative backing up)
            public bool InNeutral;      // MSC's gearbox in neutral
            public float SinceShift;    // seconds since it shifted into first, large when it didn't
            public float Rpm;           // the engine's revs, 0 when not known (no clutch for it then)
            public float Accel;         // km/h a second along its forward (negative losing speed), 0 when not known
            public int Gear;            // gears above neutral (1 first), 0 in neutral or not known
            public float ClutchHeld;    // seconds the clutch has been held down so far, 0 when it isn't
        }

        // The shift it wants: +1 up a gear, -1 down, 0 none. gears: the top gear it uses.
        public static int Shift(Step s, float want, int gears, bool creep = false)
        {
            if (creep || s.InNeutral || s.Gear < 1 || s.Rpm <= 0f || s.SinceShift < ShiftGap) return 0;
            if (s.Gear < gears && s.Rpm > UpRpm && s.Speed < want - 2f) return 1;
            if (s.Gear > 1 && s.Rpm < DownRpm) return -1;
            return 0;
        }

        // The yaw rate (degrees a second) that turns at LateralG at this speed (km/h); no limit at a crawl.
        public static float MostYaw(float speed)
        {
            float metres = Math.Abs(speed) / 3.6f;
            return metres < 1f ? float.MaxValue : (float)(LateralG * 9.81 / metres * 180.0 / Math.PI);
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

        // The keys to hold this frame toward waypoint (tx, ty), the last one when last; speed in km/h. creep: holds the
        // speed down a slope too, braking a little over it (CreepBrakeOver), as a player creeping out of the garage would.
        // A step on the way shows as a wheel off the ground (AutoDrive logs it), not as a stall: creeping without ever
        // slipping the clutch, lifting off at 8 km/h in first let the engine braking take the starter save's Satsuma
        // (idling at 875) down to a crawl it couldn't pull out of on the flat floor.
        public static List<int> Keys(Step s, float tx, float ty, bool last, float speed, bool creep = false, int gears = 1)
        {
            var keys = new List<int>();
            float dx = tx - s.X, dy = ty - s.Y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            bool lugging = s.Rpm > 0f && s.Rpm < StallRpm && !s.InNeutral;
            bool dying = lugging && s.Rpm < ClutchRpm;
            if (last && distance <= Reached)  // the stop: always Reached short of the last point (reach= is for passing them)
            {
                keys.Add(Brake);
                keys.Add(Handbrake);
                if (lugging) keys.Add(Clutch);  // stopping in gear, the clutch down, so it keeps running
                return keys;
            }
            float turn = Turn(Bearing(s.X, s.Y, tx, ty), s.Heading) - s.YawRate * SteerLead;
            float most = MostYaw(s.Speed);
            if (turn > SteerDeadband && s.YawRate < most) keys.Add(Right);
            else if (turn < -SteerDeadband && s.YawRate > -most) keys.Add(Left);
            if (s.InNeutral)
            {
                keys.Add(Clutch);
                keys.Add(ShiftUp);
                return keys;
            }
            float want = speed;
            if (last && distance < SlowFor) want = Math.Min(want, Crawl);
            if (Math.Abs(turn) > 60f) want = Math.Min(want, Crawl);  // a sharp corner, or turning round
            int shift = Shift(s, want, gears, creep);
            if (shift != 0)
            {
                keys.Add(Clutch);
                float since = s.ClutchHeld - ShiftAfter;
                if (since >= 0f && since % 1f < 0.1f) keys.Add(shift > 0 ? ShiftUp : ShiftDown);
                if (s.Speed > want + BrakeOver) keys.Add(Brake);
                return keys;
            }
            bool climbing = s.Rpm > 0f && s.Speed < SlipBelow && s.Speed < want - 1f && (s.Accel < 0f || s.SinceShift < LaunchSeconds);
            bool slip = climbing && s.Rpm < SlipRpm;
            if (s.SinceShift < ClutchOutSeconds || dying || slip) keys.Add(Clutch);  // let out after the shift; slipped climbing; down about to stall
            if (s.Speed < want || lugging || climbing) keys.Add(Throttle);
            else if (s.Speed > want + (creep ? CreepBrakeOver : BrakeOver)) keys.Add(Brake);
            return keys;
        }

        // The waypoint to head for: the first one not yet reached, from index on. reach: how near counts as there (the
        // scenario's "reach=", Reached by default); within Reached a point already behind the vehicle (heading, degrees)
        // counts too, so one missed by a little isn't driven back to. Points closer together than Reached need a smaller
        // reach: with 8 m the curve to the Satsuma's signpost was skipped point by point and cut onto the rocks.
        public static int Next(IList<float[]> points, int index, float x, float y, float reach = Reached, float? heading = null)
        {
            while (index < points.Count - 1)
            {
                float dx = points[index][0] - x, dy = points[index][1] - y;
                float d2 = dx * dx + dy * dy;
                bool there = d2 <= reach * reach;
                bool passed = heading.HasValue && d2 <= Reached * Reached && Math.Abs(Turn(Bearing(x, y, points[index][0], points[index][1]), heading.Value)) > 90f;
                if (!there && !passed) break;
                index++;
            }
            return index;
        }
    }
}
