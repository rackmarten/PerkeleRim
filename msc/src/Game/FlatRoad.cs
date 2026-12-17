using System;
using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Spike "road flat on|off": a smooth road for a test drive, to tell the car from the island's ground. A wide flat box
    // follows the driven vehicle across, level, Clear meters over the island ground under it and up to Ahead meters
    // ahead, rising and sinking with it slowly (a spring of about Tau seconds, at most MaxRise m/s), so the wheels roll
    // on a surface with no kinks or seams, as smooth as a test track. It copies the island's ground (layer, tag,
    // material) for the same grip. It starts at the ground under the car and lifts it to Clear over a few seconds.
    public class FlatRoad : MonoBehaviour
    {
        public Transform Car;
        public Func<Vector3, List<float>> Surfaces;  // island surfaces at a point, top first (PlayerLink.IslandSurfaces)
        public Action<string> Log;

        const float Size = 80f, Thick = 1f;
        const float Clear = 3f;     // meters over the ground: a rock or a log up to this stays under it
        const float Ahead = 50f;    // meters of ground looked at ahead
        const float Tau = 1.5f;     // seconds
        const float MaxRise = 1.5f; // m/s
        GameObject box;
        float y, vy, nextLog, lowest = float.MaxValue, highest = float.MinValue;

        public void Begin(Collider ground, Action<Collider> built)
        {
            if (Car == null) { Say("no vehicle"); enabled = false; return; }
            box = new GameObject("PerkeleRim.FlatRoad");
            var collider = box.AddComponent<BoxCollider>();
            collider.size = new Vector3(Size, Thick, Size);
            if (ground != null)
            {
                box.layer = ground.gameObject.layer;
                box.tag = ground.tag;
                collider.sharedMaterial = ground.sharedMaterial;
            }
            float? under = GroundNear(Car.position, Car.position.y);
            y = under.HasValue ? under.Value - 0.05f : Car.position.y - 1f;
            vy = 0f;
            Place();
            if (built != null) built(collider);
            Say($"on, from {y:0.00} m, {Clear:0} m over the ground {Ahead:0} m ahead, layer {box.layer} tag {box.tag}");
        }

        public void End()
        {
            if (box != null) Destroy(box);
            box = null;
            if (lowest <= highest) Say($"off, it went from {lowest:0.0} to {highest:0.0} m");
            enabled = false;
        }

        void OnDestroy() { if (box != null) Destroy(box); }

        void FixedUpdate()
        {
            if (box == null) return;
            if (Car == null) { End(); return; }
            var forward = Car.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();
            var side = new Vector3(forward.z, 0f, -forward.x);
            float target = float.MinValue;
            for (float d = -5f; d <= Ahead; d += 5f)
                for (int s = -1; s <= 1; s++)
                {
                    var p = Car.position + forward * d + side * (2f * s);
                    float? g = GroundNear(p, y - Clear);
                    if (g.HasValue) target = Math.Max(target, g.Value + Clear);
                }
            if (target > float.MinValue)
            {
                float dt = Time.fixedDeltaTime, w = 1f / Tau;
                vy += (w * w * (target - y) - 2f * w * vy) * dt;
                vy = Mathf.Clamp(vy, -MaxRise, MaxRise);
                y += vy * dt;
            }
            Place();
            lowest = Math.Min(lowest, y);
            highest = Math.Max(highest, y);
            if (Time.realtimeSinceStartup >= nextLog)
            {
                nextLog = Time.realtimeSinceStartup + 5f;
                float? g = GroundNear(Car.position, y - Clear);
                Say($"at {y:0.00} m, {(g.HasValue ? (y - g.Value).ToString("0.0") : "?")} m over the ground under the car, rising {vy:0.00} m/s");
            }
        }

        // The island surface at p closest to the height near.
        float? GroundNear(Vector3 p, float near)
        {
            float? best = null;
            foreach (var h in Surfaces(new Vector3(p.x, near, p.z)))
                if (best == null || Math.Abs(h - near) < Math.Abs(best.Value - near)) best = h;
            return best;
        }

        void Place()
        {
            var at = Car.position;
            box.transform.position = new Vector3(at.x, y - Thick * 0.5f, at.z);
            box.transform.rotation = Quaternion.identity;
        }

        void Say(string text) { if (Log != null) Log("flat road: " + text); }
    }
}
