using System;
using System.Collections.Generic;
using PerkeleRim.Protocol;

namespace PerkeleRim
{
    // One Skyrim actor from ActorList as an upright capsule on the collision island: Unity axes,
    // meters, island space.
    public struct ActorBody
    {
        public uint Id;
        public Vec3 Feet;
        public Vec3 Velocity;  // meters per second
        public float Radius;
        public float Height;
        public float Mass;     // kilograms (ActorPose.mass)

        // The capsule's axis, between the centers of its end spheres (one point for a squat capsule).
        public Vec3 Bottom => new Vec3(Feet.x, Feet.y + Math.Min(Radius, Height * 0.5f), Feet.z);
        public Vec3 Top => new Vec3(Feet.x, Feet.y + Math.Max(Height - Radius, Height * 0.5f), Feet.z);
    }

    // Skyrim's actors near the player on the island, and what MSC's punch lands on. Unity-free.
    public static class Actors
    {
        // The list's actors on the island, closest first as Skyrim sent them. Empty when the list is
        // for another anchor than the island's.
        public static unsafe List<ActorBody> FromList(ref ActorList list, Island island)
        {
            var bodies = new List<ActorBody>();
            if (!island.HasAnchor || list.generation != island.Generation) return bodies;
            int count = (int)Math.Min(list.count, Wire.ActorCapacity);
            for (int i = 0; i < count; i++)
            {
                var a = list.Get(i);
                if (a.id == 0) continue;
                bodies.Add(new ActorBody
                {
                    Id = a.id,
                    Feet = island.SkyrimToIsland(new Vec3(a.position[0], a.position[1], a.position[2])),
                    Velocity = Coords.SkyrimToUnity(new Vec3(a.velocity[0], a.velocity[1], a.velocity[2])),
                    Radius = (float)(a.radius * Coords.MetersPerUnit),
                    Height = (float)(a.height * Coords.MetersPerUnit),
                    Mass = a.mass,
                });
            }
            return bodies;
        }

        // How high above its feet a punch or a push still reaches a small creature (a mudcrab, a
        // skeever): its capsule counts up to here for the hand, so a standing player hits it looking a
        // little down. Its collision stays its own size.
        public const float ReachTop = 1.1f;  // meters

        // The body a punch from origin along direction (unit) lands on: the first whose capsule a fist
        // of radius fist touches within reach meters. -1 when it hits nothing; distance is how far
        // along the punch the fist gets closest to that body's axis. topMin: each capsule's axis
        // reaches at least this high above its feet (ReachTop for the hand, 0 for things thrown).
        // blocked: meters along the punch to the first solid thing in its way (a counter, a door, a
        // fence); a body whose capsule meets the punch's line only there or past it isn't hit (one
        // pressed against a door or standing behind a counter).
        public static int Punch(Vec3 origin, Vec3 direction, float reach, float fist, IList<ActorBody> bodies, out float distance, float topMin = 0f, float blocked = float.MaxValue)
        {
            int best = -1;
            distance = float.MaxValue;
            var end = Add(origin, Scale(direction, reach));
            for (int i = 0; i < bodies.Count; i++)
            {
                float s, t;
                var b = bodies[i];
                var top = b.Top;
                if (top.y < b.Feet.y + topMin) top = new Vec3(top.x, b.Feet.y + topMin, top.z);
                float d = SegmentDistance(origin, end, b.Bottom, top, out s, out t);
                if (d > bodies[i].Radius + fist || s * reach >= distance) continue;
                if (blocked < reach && Touches(origin, direction, b.Bottom, top, b.Radius) >= blocked) continue;
                best = i;
                distance = s * reach;
            }
            return best;
        }

        // Meters along a punch's line (direction unit, not cut at its reach) where it first comes within
        // touch of a capsule's axis from bottom to top (the same point for a sphere). Along the line the
        // gap to the axis grows with the sine of the angle between them.
        public static float Touches(Vec3 origin, Vec3 direction, Vec3 bottom, Vec3 top, float touch)
        {
            const float Line = 1000f;  // meters: the punch's line, as good as endless
            float s, t;
            float d = SegmentDistance(origin, Add(origin, Scale(direction, Line)), bottom, top, out s, out t);
            float closest = s * Line;
            var axis = Sub(top, bottom);
            float sine = 1f;
            float length = Length(axis);
            if (length > 1e-4f)
            {
                float cosine = Dot(direction, axis) / length;
                sine = (float)Math.Sqrt(Math.Max(0f, 1f - cosine * cosine));
            }
            sine = Math.Max(sine, 0.2f);  // nearly along the axis: from a point above it, not along it
            float inside = Math.Max(0f, touch * touch - d * d);
            return Math.Max(0f, closest - (float)Math.Sqrt(inside) / sine);
        }

        // MSC's push stance (both hands up): how far past the two capsules' edges the hands reach,
        // how far in front (cosine of the angle off the way the player faces) and how far up or down.
        public const float PushReach = 0.45f;     // meters
        public const float PushInFront = 0.3f;    // about 70 degrees either side
        public const float PushHeight = 1.5f;     // meters between the feet

        // The bodies the hands touch while the player at feet (radius playerRadius) faces forward
        // (level, unit) in the push stance, added to touched. Each comes with the level way from the
        // player to it (unit), what it is shoved along.
        public static void Touching(Vec3 feet, Vec3 forward, float playerRadius, IList<ActorBody> bodies, List<KeyValuePair<int, Vec3>> touched)
        {
            touched.Clear();
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (Math.Abs(b.Feet.y - feet.y) > PushHeight) continue;
                float dx = b.Feet.x - feet.x, dz = b.Feet.z - feet.z;
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d > playerRadius + b.Radius + PushReach) continue;
                var way = d > 1e-4f ? new Vec3(dx / d, 0f, dz / d) : forward;
                if (Dot(way, forward) < PushInFront) continue;
                touched.Add(new KeyValuePair<int, Vec3>(i, way));
            }
        }

        // Closest distance between segments p0-p1 and q0-q1; s and t are where on each (0..1).
        public static float SegmentDistance(Vec3 p0, Vec3 p1, Vec3 q0, Vec3 q1, out float s, out float t)
        {
            var d1 = Sub(p1, p0);
            var d2 = Sub(q1, q0);
            var r = Sub(p0, q0);
            float a = Dot(d1, d1), e = Dot(d2, d2), f = Dot(d2, r);
            const float eps = 1e-8f;
            if (a <= eps && e <= eps) { s = t = 0f; return Length(r); }
            if (a <= eps)
            {
                s = 0f;
                t = Clamp01(f / e);
            }
            else
            {
                float c = Dot(d1, r);
                if (e <= eps)
                {
                    t = 0f;
                    s = Clamp01(-c / a);
                }
                else
                {
                    float b = Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > eps ? Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Clamp01((b - c) / a); }
                }
            }
            return Length(Sub(Add(p0, Scale(d1, s)), Add(q0, Scale(d2, t))));
        }

        static Vec3 Add(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
        static Vec3 Sub(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
        static Vec3 Scale(Vec3 a, float k) => new Vec3(a.x * k, a.y * k, a.z * k);
        static float Dot(Vec3 a, Vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        static float Length(Vec3 a) => (float)Math.Sqrt(Dot(a, a));
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
