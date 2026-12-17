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
