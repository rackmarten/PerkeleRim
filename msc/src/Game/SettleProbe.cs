using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The spike's "settle <vehicle> rest|kick|stop [seconds]" (VehicleTune.Settle): how the body settles on its springs.
    // Each physics step for some seconds it records the body's pitch and roll (degrees), how deep the wheels are on
    // average (heave, cm), the deepest wheel's share of its travel, the wheels on the ground and the cushion's push, then
    // logs Settle's verdict for pitch, roll and heave and the steps themselves:
    //   rest: from now, as it stands (a car that hops parked never settles);
    //   kick: from now, after a push down at its front of 0.6 m/s on the whole body, the same bump every time;
    //   stop: armed until it has gone faster than 5 km/h and then slowed under 1 km/h, from there (a minute and a half at most).
    public class SettleProbe : MonoBehaviour
    {
        const float KickSpeed = 0.6f;     // m/s down at the front axle
        const float MovingKmh = 5f, StoppedKmh = 1f, ArmedFor = 90f;
        const int PerLine = 50;           // steps per trace line

        public Action<string> Log;
        public string Vehicle;
        Rigidbody body;
        Wheel[] wheels;
        ProgressiveSprings springs;
        string mode;
        float seconds, armedUntil;
        bool moved, recording;
        int n, count;
        float[] pitch, roll, heave, deepest, ground, push;

        // The mode of the probe still arming or recording, or null when there's none.
        public string Busy => enabled ? mode : null;

        public void Begin(string mode, float seconds)
        {
            body = GetComponent<Rigidbody>();
            var axles = GetComponent<Axles>();
            wheels = axles != null ? axles.allWheels : null;
            springs = GetComponent<ProgressiveSprings>();
            this.mode = mode;
            this.seconds = Mathf.Clamp(seconds, 0.5f, 20f);
            count = Mathf.CeilToInt(this.seconds / Time.fixedDeltaTime);
            pitch = new float[count]; roll = new float[count]; heave = new float[count];
            deepest = new float[count]; ground = new float[count]; push = new float[count];
            n = 0;
            moved = false;
            recording = mode != "stop";
            armedUntil = Time.time + ArmedFor;
            enabled = true;
            if (body == null || wheels == null || wheels.Length == 0) { Say("no body or wheels, nothing to record"); enabled = false; return; }
            if (mode == "kick")
            {
                var front = transform.position + transform.forward * FrontReach();
                body.AddForceAtPosition(-transform.up * body.mass * KickSpeed, front, ForceMode.Impulse);
            }
            Say(recording ? $"recording {this.seconds:0.#} s" : $"armed for its next stop, {ArmedFor:0} s at most");
        }

        // How far ahead of the body's position its front wheels are (along its forward), 1.2 m if it has none ahead.
        float FrontReach()
        {
            float most = 0f;
            foreach (var w in wheels)
                if (w != null) most = Mathf.Max(most, Vector3.Dot(w.transform.position - transform.position, transform.forward));
            return most > 0.3f ? most : 1.2f;
        }

        void FixedUpdate()
        {
            if (body == null) { enabled = false; return; }
            float kmh = body.velocity.magnitude * 3.6f;
            if (!recording)
            {
                if (kmh > MovingKmh) moved = true;
                else if (moved && kmh < StoppedKmh) { recording = true; Say($"stopped, recording {seconds:0.#} s"); }
                else if (Time.time > armedUntil) { Say("no stop came, nothing recorded"); enabled = false; return; }
                if (!recording) return;
            }
            pitch[n] = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            roll[n] = Mathf.Asin(Mathf.Clamp(transform.right.y, -1f, 1f)) * Mathf.Rad2Deg;
            float sum = 0f, deep = 0f;
            int on = 0, all = 0;
            foreach (var w in wheels)
            {
                if (w == null) continue;
                all++;
                sum += w.compression;
                if (w.onGroundDown) on++;
                if (w.suspensionTravel > 1e-4f) deep = Mathf.Max(deep, w.compression / w.suspensionTravel);
            }
            heave[n] = all > 0 ? sum / all * 100f : 0f;
            deepest[n] = deep * 100f;
            ground[n] = on;
            push[n] = springs != null ? springs.LastPush : 0f;
            if (++n < count) return;
            enabled = false;
            Report();
        }

        void Report()
        {
            float step = Time.fixedDeltaTime;
            var p = Settle.Analyze(pitch, step, Band(pitch, 0.15f));
            var r = Settle.Analyze(roll, step, Band(roll, 0.15f));
            var h = Settle.Analyze(heave, step, Band(heave, 0.3f));
            float deep = 0f, pushMost = 0f, groundLeast = float.MaxValue;
            for (int i = 0; i < n; i++) { deep = Mathf.Max(deep, deepest[i]); pushMost = Mathf.Max(pushMost, push[i]); groundLeast = Mathf.Min(groundLeast, ground[i]); }
            Say($"over {seconds:0.#} s: {Settle.Text("pitch", p)}; {Settle.Text("roll", r)}; {Settle.Text("heave", h)} cm, at {h.End:0.0} cm; " +
                $"deepest wheel {deep:0}%, wheels on the ground {groundLeast:0} at least, cushion {pushMost:0.00} weights at most");
            var dynamics = GetComponent<CarDynamics>();
            var ws = new StringBuilder();
            foreach (var w in wheels)
                if (w != null)
                    ws.Append($"; {w.name} rate {w.suspensionRate:0} bump {w.bumpRate:0}/{w.fastBumpFactor:0.##} rebound {w.reboundRate:0}/{w.fastReboundFactor:0.##} travel {w.suspensionTravel:0.###} pressure {w.pressure:0}");
            if (dynamics != null)
                Say($"wheels as UnityCar has them: damper fast over {dynamics.transitionDamperVelo:0.##} m/s, tire pressure {(dynamics.tirePressureEnabled ? "on" : "off")}{ws}");
            Trace("pitch", pitch, "0.00");
            Trace("roll", roll, "0.00");
            Trace("heave", heave, "0.0");
            Trace("deepest", deepest, "0");
            Trace("cushion", push, "0.00");
        }

        // The band a signal has settled in: a tenth of its whole swing, no tighter than the floor.
        static float Band(float[] v, float floor)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var x in v) { min = Mathf.Min(min, x); max = Mathf.Max(max, x); }
            return Mathf.Max(floor, (max - min) * 0.1f);
        }

        void Trace(string what, float[] v, string format)
        {
            for (int start = 0; start < n; start += PerLine)
            {
                var sb = new StringBuilder();
                for (int i = start; i < Math.Min(n, start + PerLine); i++) sb.Append(i == start ? "" : " ").Append(v[i].ToString(format, CultureInfo.InvariantCulture));
                Say($"trace {what} from step {start}: {sb}");
            }
        }

        void Say(string text) => Log?.Invoke($"settle: {Vehicle} {mode} {text}");
    }
}
