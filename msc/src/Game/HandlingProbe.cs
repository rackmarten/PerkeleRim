using System;
using System.Text;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The spike's "handling <vehicle> [seconds]" (VehicleTune.HandlingCommand): how it holds the road as it is driven.
    // Each physics step for some seconds (60 by default) it tallies Handling's speed bands: speed, yaw rate, sideslip (at the rear axle),
    // roll and each wheel in the air, on the ground carrying under a tenth of its share (UnityCar's normalForce), or at
    // the end of its travel. Once a second a line with that second's worst, and at each dart (the sideslip past
    // Handling.DartSlip) a line with every wheel's state the step it started. At the end the bands' summary and the
    // dampers as UnityCar has them. "handling <vehicle> off" ends it early with the summary. At each hop (a wheel leaving
    // the ground at HopFromKmh or more) a line with the sharpest turn of that wheel's ground over its last Track steps:
    // the angle, where (Skyrim x y), what it was on each side (PlayerLink.SurfaceOf) and how far from a chunk seam.
    // Hop and second lines give the frame time too: a long frame runs several physics steps on the same keys.
    public class HandlingProbe : MonoBehaviour
    {
        const int MaxDartLines = 40;
        const int MaxHopLines = 80;
        const float HopFromKmh = 30f;
        const int Track = 12;  // physics steps of each wheel's ground kept for the hop lines

        public Action<string> Log;
        public string Vehicle;
        public Island Island;  // for Where's Skyrim x y, null = Unity's x z
        Rigidbody body;
        Wheel[] wheels;
        Handling.Tally tally;
        float until, nextLine, share;
        int darts, hops;
        // Each wheel's ground over its last Track steps (a ring), and whether it was down the step before.
        // The hits are kept and named (PlayerLink.SurfaceOf) only when a hop is logged.
        RaycastHit[,] hit;
        bool[,] down;
        int ring;
        bool[] wasDown;
        // This second's worst.
        float kmhMost, slipMost, yawMost, rollMost, frameMost;
        int airMost, unloadedMost, bottomedMost, stepsMost;
        // The physics steps run in this frame so far (a long frame runs several in a row with the same keys).
        int frame = -1, steps;

        public bool Busy => enabled;

        public void Begin(float seconds)
        {
            body = GetComponent<Rigidbody>();
            var axles = GetComponent<Axles>();
            wheels = axles != null ? axles.allWheels : null;
            if (body == null || wheels == null || wheels.Length == 0) { Say("no body or wheels, nothing to record"); enabled = false; return; }
            seconds = Mathf.Clamp(seconds, 5f, 1800f);
            tally = new Handling.Tally();
            until = Time.time + seconds;
            nextLine = Time.time + 1f;
            darts = hops = 0;
            hit = new RaycastHit[wheels.Length, Track];
            down = new bool[wheels.Length, Track];
            wasDown = new bool[wheels.Length];
            ring = 0;
            ResetSecond();
            enabled = true;
            Say($"recording {seconds:0} s, physics step {Time.fixedDeltaTime * 1000f:0.#} ms");
        }

        public void End()
        {
            if (!enabled) return;
            enabled = false;
            Report();
        }

        // The middle of the wheels behind the body's middle, in the world.
        Vector3 RearAxle()
        {
            float mid = 0f;
            int count = 0;
            foreach (var w in wheels) if (w != null) { mid += transform.InverseTransformPoint(w.transform.position).z; count++; }
            if (count == 0) return body.worldCenterOfMass;
            mid /= count;
            Vector3 sum = Vector3.zero;
            int behind = 0;
            foreach (var w in wheels) if (w != null && transform.InverseTransformPoint(w.transform.position).z < mid) { sum += w.transform.position; behind++; }
            return behind > 0 ? sum / behind : body.worldCenterOfMass;
        }

        void ResetSecond()
        {
            kmhMost = slipMost = yawMost = rollMost = frameMost = 0f;
            airMost = unloadedMost = bottomedMost = stepsMost = 0;
        }

        void FixedUpdate()
        {
            if (body == null) { enabled = false; return; }
            if (Time.frameCount != frame) { frame = Time.frameCount; steps = 0; }
            steps++;
            stepsMost = Math.Max(stepsMost, steps);
            frameMost = Mathf.Max(frameMost, Time.unscaledDeltaTime);
            var local = transform.InverseTransformDirection(body.velocity);
            // Sideslip at the rear axle, not the centre of mass: a car turning slowly on gripping tyres has the centre
            // of mass slip a few degrees toward the inside (a 10 m turn at 20 km/h about 6) while the rear axle's is 0.
            var rear = transform.InverseTransformDirection(body.GetPointVelocity(RearAxle()));
            var s = new Handling.Sample
            {
                Kmh = new Vector2(local.x, local.z).magnitude * 3.6f,
                YawRate = Vector3.Dot(body.angularVelocity, transform.up) * Mathf.Rad2Deg,
                SideSlip = Handling.SideSlip(rear.z, rear.x),
                Roll = Mathf.Asin(Mathf.Clamp(transform.right.y, -1f, 1f)) * Mathf.Rad2Deg,
            };
            int count = 0;
            foreach (var w in wheels) if (w != null) count++;
            share = count > 0 ? body.mass * Physics.gravity.magnitude / count : 0f;
            foreach (var w in wheels)
            {
                if (w == null) continue;
                s.Wheels++;
                if (!w.onGroundDown) s.Airborne++;
                else if (w.normalForce < share * Handling.UnloadedShare) s.Unloaded++;
                if (w.onGroundDown && w.suspensionTravel > 1e-4f && w.compression / w.suspensionTravel >= Handling.BottomedShare) s.Bottomed++;
            }
            ring = (ring + 1) % Track;
            for (int i = 0; i < wheels.Length; i++)
            {
                var w = wheels[i];
                if (w == null) continue;
                down[i, ring] = w.onGroundDown;
                if (w.onGroundDown) hit[i, ring] = w.hitDown;
                if (wasDown[i] && !w.onGroundDown && s.Kmh >= HopFromKmh && ++hops <= MaxHopLines) Say($"hop at {s.Kmh:0} km/h: {w.name} at {Where()}{Sharpest(i)}, frame {Time.unscaledDeltaTime * 1000f:0} ms (step {steps})");
                wasDown[i] = w.onGroundDown;
            }
            bool dart = tally.Add(s);
            kmhMost = Mathf.Max(kmhMost, s.Kmh);
            if (s.Kmh >= Handling.SlipFromKmh && Mathf.Abs(s.SideSlip) > Mathf.Abs(slipMost)) slipMost = s.SideSlip;
            if (Mathf.Abs(s.YawRate) > Mathf.Abs(yawMost)) yawMost = s.YawRate;
            if (Mathf.Abs(s.Roll) > Mathf.Abs(rollMost)) rollMost = s.Roll;
            airMost = Math.Max(airMost, s.Airborne);
            unloadedMost = Math.Max(unloadedMost, s.Unloaded);
            bottomedMost = Math.Max(bottomedMost, s.Bottomed);
            if (dart && ++darts <= MaxDartLines) Say($"dart at {s.Kmh:0} km/h, sideslip {s.SideSlip:0.0} deg, yaw {s.YawRate:0} deg/s, roll {s.Roll:0.0} deg, at {Where()}:{WheelStates()}");
            if (Time.time >= nextLine)
            {
                nextLine = Time.time + 1f;
                Say($"second: {kmhMost:0} km/h most, sideslip {slipMost:0.0} deg, yaw {yawMost:0} deg/s, roll {rollMost:0.0} deg, wheels most at once: airborne {airMost}, unloaded {unloadedMost}, bottomed {bottomedMost}, longest frame {frameMost * 1000f:0} ms ({stepsMost} steps), at {Where()}");
                ResetSecond();
            }
            if (Time.time >= until) End();
        }

        // Where the body is, in Skyrim's x y (the island's anchor), to find the spot on the route.
        string Where()
        {
            var u = transform.position;
            if (Island == null) return $"Unity {u.x:0.0} {u.z:0.0}";
            var p = Island.IslandToSkyrim(new Vec3(u.x, u.y, u.z));
            return $"{p.x:0} {p.y:0}";
        }

        // The sharpest turn between two following steps of wheel i's ground in the ring, to find what threw it.
        string Sharpest(int i)
        {
            float most = -1f;
            int at = -1;
            for (int k = 1; k < Track; k++)
            {
                int a = (ring + k) % Track, b = (ring + k + 1) % Track;  // oldest first; b is a's next step
                if (!down[i, a] || !down[i, b]) continue;
                float angle = Vector3.Angle(hit[i, a].normal, hit[i, b].normal);
                if (angle > most) { most = angle; at = b; }
            }
            if (at < 0) return ", no ground in the last steps";
            int from = (at + Track - 1) % Track;
            var p = hit[i, at].point;
            string where = $"Unity {p.x:0.0} {p.z:0.0}", seam = "";
            if (Island != null)
            {
                var q = Island.IslandToSkyrim(new Vec3(p.x, p.y, p.z));
                where = $"{q.x:0} {q.y:0}";
                float units = PerkeleRim.Protocol.Wire.CollisionChunkUnits;
                float mx = Mathf.Repeat(q.x, units), my = Mathf.Repeat(q.y, units);
                seam = $", {Mathf.Min(Mathf.Min(mx, units - mx), Mathf.Min(my, units - my)):0} units from a seam";
            }
            float slope = Vector3.Angle(hit[i, at].normal, Vector3.up);
            return $", sharpest turn {most:0.0} deg at {where} ({PlayerLink.SurfaceOf(hit[i, from])} to {PlayerLink.SurfaceOf(hit[i, at])}, slope {slope:0.0} deg{seam})";
        }

        string WheelStates()
        {
            var sb = new StringBuilder();
            foreach (var w in wheels)
            {
                if (w == null) continue;
                float into = w.suspensionTravel > 1e-4f ? w.compression / w.suspensionTravel : 0f;
                sb.Append($" {w.name} {(w.onGroundDown ? "down" : "air")} load {w.normalForce / Mathf.Max(share, 1f):0.00} travel {into * 100f:0}% lateral slip {w.lateralSlipVelo:0.0} m/s;");
            }
            return sb.ToString();
        }

        void Report()
        {
            if (tally == null) return;
            foreach (var b in tally.Bands) Say($"over the run: {Handling.Text(b)}");
            if (hops > MaxHopLines) Say($"{hops} hops in all, the first {MaxHopLines} logged");
            if (darts > MaxDartLines) Say($"{darts} darts in all, the first {MaxDartLines} logged");
            var dynamics = GetComponent<CarDynamics>();
            var sb = new StringBuilder();
            float most = 0f, least = float.MaxValue;
            foreach (var w in wheels)
            {
                if (w == null) continue;
                float transition = dynamics != null ? dynamics.transitionDamperVelo : 0.3f;
                float unload = Handling.UnloadSpeed(share, w.reboundRate, transition, w.fastReboundFactor);
                most = Mathf.Max(most, unload);
                least = Mathf.Min(least, unload);
                sb.Append($"; {w.name} rate {w.suspensionRate:0} bump {w.bumpRate:0}/{w.fastBumpFactor:0.##} rebound {w.reboundRate:0}/{w.fastReboundFactor:0.##} travel {w.suspensionTravel:0.###}");
            }
            var axles = GetComponent<Axles>();
            if (axles != null)
                sb.Append($"; anti-roll front {(axles.frontAxle != null ? axles.frontAxle.antiRollBarRate : 0f):0} rear {(axles.rearAxle != null ? axles.rearAxle.antiRollBarRate : 0f):0} N/m");
            if (least <= most)
                Say($"dampers: fast over {(dynamics != null ? dynamics.transitionDamperVelo : 0f):0.##} m/s; a wheel carrying its share is unloaded by its rebound damper extending at {least:0.00}-{most:0.00} m/s{sb}");
        }

        void Say(string text) => Log?.Invoke($"handling: {Vehicle} {text}");
    }
}
