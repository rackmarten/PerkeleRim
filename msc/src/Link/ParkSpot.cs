using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // Where a vehicle parked or called next to the player is tried, and what it stands on when no
    // spot is flat. Unity-free: the caller checks the ground, the tests cover the order.
    public static class ParkSpot
    {
        // How far (meters) the vehicle's footprint stays from the player's feet.
        public const float PlayerClear = 1f;

        // Offsets from the player's feet in the player's frame (x right, z ahead), nearest first: the
        // vehicle's own offset, then a few steps from it (further ahead for one parked ahead, then to
        // either side; ahead, back and outward for one parked to the side), then rings around its own
        // offset (ClearSpot.Offsets) that stay on its side, so the van and the moped never pick the
        // same one and a vehicle parked ahead (a called one) never goes behind the player, and that
        // keep the footprint off the player.
        // The Gifu, called onto a slope with no flat spot among the first four, was dropped onto it
        // with its ends in the hill and thrown over.
        public static List<Vec3> Offsets(Vec3 park, float halfWidth, float halfLength)
        {
            var list = park.x == 0f
                ? new List<Vec3>
                {
                    park,
                    new Vec3(park.x, park.y, park.z + 3f),
                    new Vec3(park.x + 3f, park.y, park.z),
                    new Vec3(park.x - 3f, park.y, park.z),
                }
                : new List<Vec3>
                {
                    park,
                    new Vec3(park.x, park.y, park.z + 4f),
                    new Vec3(park.x, park.y, park.z - 4f),
                    new Vec3(park.x + Math.Sign(park.x) * 3f, park.y, park.z),
                };
            foreach (var ring in ClearSpot.Offsets())
            {
                var offset = new Vec3(park.x + ring.x, park.y, park.z + ring.z);
                if (park.x == 0f ? offset.z <= 0f : Math.Sign(offset.x) != Math.Sign(park.x)) continue;
                if (Covers(offset, halfWidth, halfLength)) continue;
                if (list.Exists(o => Math.Abs(o.x - offset.x) < 0.01f && Math.Abs(o.z - offset.z) < 0.01f)) continue;
                list.Add(offset);
            }
            return list;
        }

        // Whether the footprint parked at offset comes within PlayerClear of the player's feet.
        public static bool Covers(Vec3 offset, float halfWidth, float halfLength) =>
            Math.Abs(offset.x) < halfWidth + PlayerClear && Math.Abs(offset.z) < halfLength + PlayerClear;

        // The height to set the vehicle down on when no spot is flat: the highest ground under its
        // footprint, so none of it starts inside the hill. Null when no point has ground yet.
        public static float? Highest(IEnumerable<float?> grounds)
        {
            float? top = null;
            foreach (var g in grounds)
                if (g.HasValue && (!top.HasValue || g.Value > top.Value)) top = g.Value;
            return top;
        }

        // The grid SettlesOn reads, in its order: 3 across (-halfWidth, 0, halfWidth) by 5 along (-halfLength to
        // halfLength), local x and z of each point.
        public static IEnumerable<KeyValuePair<float, float>> Grid(float halfWidth, float halfLength)
        {
            for (int i = -1; i <= 1; i++)
                for (int j = -2; j <= 2; j++)
                    yield return new KeyValuePair<float, float>(i * halfWidth, j * halfLength / 2f);
        }

        // How far (meters) the ground may stand off the plane through it, and how steep that plane may be across and
        // along, for a vehicle set down where the ground isn't flat. The Gifu called by the garage was set over its
        // stone foundation (a 1.5 m step under its length, nothing in the way over the floor's height) and rolled onto
        // its side; a plain slope like the Satsuma's ramp (7 degrees) it stands on.
        public const float MaxStep = 0.35f;
        public const float MaxAcross = 0.21f;  // tan 12 degrees: the Gifu's center of mass is high
        public const float MaxAlong = 0.27f;   // tan 15 degrees

        // Whether a vehicle set down over the highest of grounds (Grid's points, null where there is none) comes to
        // stand on its wheels: every point has ground, and it is close to one plane, not too steep. Null when it does,
        // else why not.
        public static string SettlesOn(IList<float?> grounds, float halfWidth, float halfLength)
        {
            var points = new List<KeyValuePair<float, float>>(Grid(halfWidth, halfLength));
            if (grounds.Count != points.Count) throw new ArgumentException("one ground per grid point");
            double mean = 0;
            foreach (var g in grounds)
            {
                if (!g.HasValue) return "no ground under part of it";
                mean += g.Value;
            }
            mean /= grounds.Count;
            // The grid is symmetric: the least-squares plane's slopes come apart.
            double xh = 0, xx = 0, zh = 0, zz = 0;
            for (int k = 0; k < points.Count; k++)
            {
                double x = points[k].Key, z = points[k].Value, h = grounds[k].Value - mean;
                xh += x * h; xx += x * x; zh += z * h; zz += z * z;
            }
            double across = xx > 0 ? xh / xx : 0, along = zz > 0 ? zh / zz : 0;
            double step = 0;
            for (int k = 0; k < points.Count; k++)
                step = Math.Max(step, Math.Abs(grounds[k].Value - mean - across * points[k].Key - along * points[k].Value));
            if (step > MaxStep) return $"a step of {step:0.00} m under it";
            if (Math.Abs(across) > MaxAcross) return $"too steep across ({Math.Atan(Math.Abs(across)) * 180 / Math.PI:0} deg)";
            if (Math.Abs(along) > MaxAlong) return $"too steep along ({Math.Atan(Math.Abs(along)) * 180 / Math.PI:0} deg)";
            return null;
        }

        // Where along a footprint of halfLength the spheres of radius that look for something in its way go (its
        // length, z): from end to end, no more than two radii apart, so nothing as thick as a wall slips between two.
        // Three along the 9.2 m Gifu stood 4.1 m apart, and one called in the garage was set down through its wall.
        public static List<float> Along(float halfLength, float radius)
        {
            float along = Math.Max(0f, halfLength - radius);
            int steps = Math.Max(1, (int)Math.Ceiling(along / radius));
            var list = new List<float>(steps + 1);
            for (int j = 0; j <= steps; j++) list.Add(-along + 2f * along * j / steps);
            return list;
        }
    }
}
