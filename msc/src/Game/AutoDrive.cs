using System;
using System.Collections.Generic;
using System.Globalization;
using PerkeleRim.Protocol;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Spike "autodrive x y [x y ...] [kmh=15] [reach=8] [gears=1]" (gears: the top gear it shifts up to; Skyrim world units; reach: meters from a waypoint that count as
    // passing it; the last one stops it 8 m short whatever reach says, Autopilot.Reached, so a stop lands where a
    // scenario planned it): the vehicle Kumpo sits in driven through
    // those waypoints by MSC's own driving keys (Autopilot has the rules), for the test kit's drive out of the
    // garage; "autodrive ahead 40" one waypoint 40 m straight ahead of where it faces; "autodrive more x y ..." adds waypoints
    // after the last of the drive going on (a line holds about 20); "creep" among the words drives as a
    // player creeping in first (Autopilot.Keys). When the drive ends it logs, for each wheel, how many frames it was off
    // the ground (MSC's Wheel.onGroundDown: a wheel dropping into a crack or off a lip) and its peak MSC roadTorqueImpulse
    // ("autodrive: wheels ...": at full throttle that is mostly the wheel's own drive, setting off in first it reads 12
    // and more on a flat floor, so a step shows best as a wheel off the ground). "autodrive off" lets go. It stops itself
    // at the last waypoint (brake and handbrake held) and when
    // Kumpo leaves the vehicle; the keys it holds replace the player's driving keys meanwhile.
    public class AutoDrive
    {
        static readonly int[] Owned =
        {
            Autopilot.Throttle, Autopilot.Brake, Autopilot.Left, Autopilot.Right, Autopilot.Clutch, Autopilot.ShiftUp, Autopilot.ShiftDown, Autopilot.Handbrake,
        };

        readonly Action<string> log;
        readonly List<float[]> points = new List<float[]>();
        float speed = 15f;
        int index;
        bool wasNeutral = true;
        float shiftedAt = -100f;
        float nextLog;
        bool arrived;
        float ahead;  // meters ahead for the waypoint the next Apply sets, 0 = none
        bool released;  // the parking brake let off for this drive
        int spotLogs;  // "revving on the spot" detail lines logged this drive
        float lastSpeed, accel;  // km/h along its forward, last frame; its change a second, smoothed
        float reach = Autopilot.Reached;  // how near a waypoint counts as passed ("reach=" meters)
        bool creep;  // "creep": Autopilot.Keys' creep
        int gears = 1;  // "gears=N": the top gear it shifts up to (Autopilot.Shift)
        int lastGear = int.MinValue;
        float clutchSince = -1f;  // since when it has held the clutch down, -1 when it hasn't
        // Each of the car's MSC wheels this drive: frames off the ground and the peak roadTorqueImpulse, with where.
        sealed class WheelWatch
        {
            public string Name;
            public Component Wheel;
            public System.Reflection.FieldInfo Torque, Ground;
            public float Peak;
            public string PeakAt = "";
            public int Off;
            public string OffAt = "";
        }
        Transform wheelsOf;
        readonly List<WheelWatch> wheels = new List<WheelWatch>();
        bool watched;  // a frame watched since the last log
        // A stop on the way: once it has driven (over 5 km/h this drive), the throttle on and under 1 km/h for 5 s logs
        // "autodrive: stopped on the way" (a hump, a ledge or a rut it can't get over; scripts fail on it).
        bool moved;
        float stuckSince = -1f;
        bool stuckLogged;
        int stops;

        public AutoDrive(Action<string> log)
        {
            this.log = log;
        }

        public bool Active => points.Count > 0;

        public void Set(string args)
        {
            // "autodrive more x y ...": more waypoints after the drive's last, the drive and its settings going on (a
            // debug line over the link holds 255 characters, about 20 waypoints).
            var trimmed = args.Trim();
            if (trimmed.Equals("more", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("more ", StringComparison.OrdinalIgnoreCase))
            {
                if (points.Count == 0 || ahead > 0f) { log("autodrive: more: no drive with waypoints going"); return; }
                var more = new List<float>();
                foreach (var word in trimmed.Substring(4).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    float m;
                    if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out m)) more.Add(m);
                }
                for (int i = 0; i + 1 < more.Count; i += 2) points.Add(new[] { more[i], more[i + 1] });
                arrived = false;
                log($"autodrive: {more.Count / 2} more waypoints, {points.Count} in all");
                return;
            }
            LogWheels();
            points.Clear();
            index = 0;
            arrived = false;
            wasNeutral = true;
            ahead = 0f;
            released = false;
            spotLogs = 0;
            moved = false;
            stuckSince = -1f;
            stuckLogged = false;
            stops = 0;
            reach = Autopilot.Reached;
            speed = 15f;  // each drive's own kmh=, not the last one's
            creep = false;
            gears = 1;
            clutchSince = -1f;
            var numbers = new List<float>();
            foreach (var word in args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                float v;
                if (word.StartsWith("kmh=", StringComparison.OrdinalIgnoreCase) && float.TryParse(word.Substring(4), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) speed = v;
                else if (word.StartsWith("reach=", StringComparison.OrdinalIgnoreCase) && float.TryParse(word.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0f) reach = v * (float)Coords.UnitsPerMeter;
                else if (word.Equals("creep", StringComparison.OrdinalIgnoreCase)) creep = true;
                else if (word.StartsWith("gears=", StringComparison.OrdinalIgnoreCase) && float.TryParse(word.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 1f) gears = (int)v;
                else if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) numbers.Add(v);
            }
            if (args.TrimStart().StartsWith("ahead", StringComparison.OrdinalIgnoreCase) && numbers.Count > 0)
            {
                ahead = numbers[0];
                points.Add(new[] { 0f, 0f });  // set from the vehicle at the next Apply
            }
            else
                for (int i = 0; i + 1 < numbers.Count; i += 2) points.Add(new[] { numbers[i], numbers[i + 1] });
            log(points.Count > 0 ? $"autodrive: {points.Count} waypoints at {speed:0} km/h{(creep ? ", creeping" : "")}{(gears > 1 ? $", up to gear {gears}" : "")}" : "autodrive: off");
        }

        // In FeedInput, while Kumpo drives: the driving keys this frame, the player's own taken out.
        public void Apply(List<int> keys, VehicleLink driven, Island island)
        {
            if (!Active) return;
            var car = driven != null ? driven.Car : null;
            if (car == null)
            {
                log("autodrive: Kumpo isn't driving, off");
                LogWheels();
                points.Clear();
                return;
            }
            var drivetrain = car.GetComponent<Drivetrain>();
            var at = island.IslandToSkyrim(new Vec3(car.position.x, car.position.y, car.position.z));
            var f = car.forward;
            if (!released)
            {
                released = true;
                log($"autodrive: parking brake {driven.ReleaseParkingBrake()}");
                // As it sets off: the tank (its level and what's in it), the mixture and the brakes, so a drive that crawls
                // says whether it was ours (a starved tank, a brake held) or the road.
                log($"autodrive: setting off, tank:{driven.TankFloats()}{Cylinders(car)}; {Spot(car)}");
            }
            if (ahead > 0f)
            {
                var flat = new Vector2(f.x, f.z).normalized * (float)(ahead * Coords.UnitsPerMeter);
                points[0] = new[] { at.x + flat.x, at.y + flat.y };
                log($"autodrive: {ahead:0} m ahead, to ({points[0][0]:0},{points[0][1]:0})");
                ahead = 0f;
            }
            bool neutral = drivetrain != null && drivetrain.gear == drivetrain.neutral;
            int gear = drivetrain != null ? drivetrain.gear - drivetrain.neutral : 0;
            if ((wasNeutral && !neutral) || (lastGear != int.MinValue && gear != lastGear && !neutral)) shiftedAt = Time.time;  // into first, or a gear up or down
            wasNeutral = neutral;
            lastGear = gear;
            var body = driven.Body;
            var step = new Autopilot.Step
            {
                X = at.x, Y = at.y,
                Heading = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg,
                YawRate = body != null ? body.angularVelocity.y * Mathf.Rad2Deg : 0f,  // Unity's +y turns +z toward +x: right
                Speed = body != null ? Vector3.Dot(body.velocity, f) * 3.6f : 0f,
                InNeutral = neutral,
                SinceShift = Time.time - shiftedAt,
                Accel = accel,
                Rpm = drivetrain != null ? drivetrain.rpm : 0f,
                Gear = neutral ? 0 : gear,
            };
            if (Time.deltaTime > 0f) accel = Mathf.Lerp(accel, (step.Speed - lastSpeed) / Time.deltaTime, 0.1f);  // over ~10 frames
            lastSpeed = step.Speed;
            step.Accel = accel;
            index = Autopilot.Next(points, index, step.X, step.Y, reach, step.Heading);
            bool last = index == points.Count - 1;
            step.ClutchHeld = clutchSince < 0f ? 0f : Time.time - clutchSince;
            var drive = Autopilot.Keys(step, points[index][0], points[index][1], last, speed, creep, gears);
            if (!drive.Contains(Autopilot.Clutch)) clutchSince = -1f;
            else if (clutchSince < 0f) clutchSince = Time.time;
            if (!drive.Contains(Autopilot.Handbrake)) WatchWheels(car, at, step.Speed);  // the way, not the stop at its end
            keys.RemoveAll(k => Array.IndexOf(Owned, k) >= 0);
            keys.AddRange(drive);
            WatchStop(drive.Contains(Autopilot.Throttle), step, at);
            bool there = last && drive.Contains(Autopilot.Handbrake);
            if (there && !arrived)
            {
                log($"autodrive: at the last waypoint ({at.x:0},{at.y:0}), stopping");
                LogWheels();
            }
            arrived = there;
            if (Time.realtimeSinceStartup >= nextLog)
            {
                nextLog = Time.realtimeSinceStartup + 2f;
                log($"autodrive: ({at.x:0},{at.y:0}) heading {step.Heading:0}, {step.Speed:0} km/h, gear {(drivetrain != null ? drivetrain.gear : -1)}, rpm {(drivetrain != null ? drivetrain.rpm : 0f):0}{Cylinders(car)}, to waypoint {index + 1}/{points.Count}");
                // Revving on the spot (the built Satsuma at 8000 rpm in gear, 0 km/h): what MSC's car simulation has for
                // its clutch, inputs and each wheel, a few times a drive.
                bool revving = drivetrain != null && drivetrain.rpm > 2500f && Mathf.Abs(step.Speed) < 1f;
                bool crawling = drive.Contains(Autopilot.Throttle) && Mathf.Abs(step.Speed) < 3f && Time.time - shiftedAt > 3f;
                if ((revving || crawling) && spotLogs < 3)
                {
                    spotLogs++;
                    log($"autodrive: {(revving ? "on the spot" : "crawling with the throttle on")}: tank:{driven.TankFloats()}; {Spot(car)}");
                    LogWheels(false);  // so far, in case the drive never ends
                }
            }
        }

        void WatchStop(bool throttle, Autopilot.Step step, Vec3 at)
        {
            if (Mathf.Abs(step.Speed) > 5f) moved = true;
            if (!moved || !throttle || Mathf.Abs(step.Speed) >= 1f) { stuckSince = -1f; stuckLogged = false; return; }
            if (stuckSince < 0f) { stuckSince = Time.time; return; }
            if (stuckLogged || Time.time - stuckSince < 5f || stops >= 10) return;
            stuckLogged = true;
            stops++;
            log($"autodrive: stopped on the way at ({at.x:0},{at.y:0}) heading {step.Heading:0}, rpm {step.Rpm:0}, in neutral {step.InNeutral}, to waypoint {index + 1}/{points.Count}");
        }

        // Each wheel this frame (MSC's Wheel, by reflection): off the ground counted, the roadTorqueImpulse's peak kept.
        void WatchWheels(Transform car, Vec3 at, float kmh)
        {
            if (wheelsOf != car)
            {
                wheelsOf = car;
                wheels.Clear();
                foreach (var c in car.GetComponentsInChildren<Component>())
                {
                    if (c == null || c.GetType().Name != "Wheel") continue;
                    var torque = c.GetType().GetField("roadTorqueImpulse");
                    var ground = c.GetType().GetField("onGroundDown");
                    if (torque != null && torque.FieldType == typeof(float) && ground != null && ground.FieldType == typeof(bool))
                        wheels.Add(new WheelWatch { Name = c.transform.name, Wheel = c, Torque = torque, Ground = ground });
                }
                if (wheels.Count == 0) log("autodrive: no MSC Wheel with roadTorqueImpulse and onGroundDown on this vehicle, its wheels aren't watched");
            }
            foreach (var w in wheels)
            {
                if (w.Wheel == null) continue;
                watched = true;
                if (!(bool)w.Ground.GetValue(w.Wheel) && w.Off++ == 0) w.OffAt = $" from ({at.x:0},{at.y:0}) {kmh:0.0} km/h";
                float v = Mathf.Abs((float)w.Torque.GetValue(w.Wheel));
                if (v <= w.Peak) continue;
                w.Peak = v;
                w.PeakAt = $"at ({at.x:0},{at.y:0}) {kmh:0.0} km/h";
            }
        }

        // The wheels of the drive that ends, once ("so far" while it goes on): frames each was off the ground, its peak.
        void LogWheels(bool ends = true)
        {
            if (!watched) return;
            var parts = new List<string>();
            foreach (var w in wheels) parts.Add($"{w.Name} off the ground {w.Off} frames{w.OffAt}, road torque peak {w.Peak:0.00} {w.PeakAt}");
            log($"autodrive: wheels{(creep ? " creeping" : "")}{(ends ? "" : " so far")}: {string.Join("; ", parts.ToArray())}");
            if (!ends) return;
            watched = false;
            foreach (var w in wheels) { w.Off = 0; w.OffAt = ""; w.Peak = 0f; w.PeakAt = ""; }
        }

        // MSC's car simulation by reflection (its fields differ between its classes, and the CI's stubs have none of
        // them): the drivetrain's, the controller's and each wheel's clutch, input, brake, torque, ground and spin.
        static readonly string[] SpotWords = { "clutch", "throttle", "brake", "torque", "ground", "angular", "powered", "ratio", "input" };

        static string Spot(Transform car)
        {
            var parts = new List<string>();
            var body = car.GetComponent<Rigidbody>();
            if (body != null)
                parts.Add($"body {(body.isKinematic ? "kinematic" : "dynamic")}, constraints {body.constraints}, {(body.IsSleeping() ? "asleep" : "awake")}, " +
                    $"roll {car.eulerAngles.z:0}, pitch {car.eulerAngles.x:0}");
            foreach (var c in car.GetComponents<Component>())
                if (c != null && (c.GetType().Name == "Drivetrain" || c.GetType().Name.EndsWith("CarController")))
                    parts.Add(c.GetType().Name + " " + Fields(c));
            foreach (var c in car.GetComponentsInChildren<Component>())
                if (c != null && c.GetType().Name == "Wheel")
                    parts.Add(Path(c.transform, car) + " " + Fields(c));
            return string.Join("; ", parts.ToArray());
        }

        // The cylinders firing as MSC's Combustion counted them last (Cylinders :: Power, 0..4; a misfiring plug takes
        // one off) and its mixture, for a car that has them.
        static string Cylinders(Transform car)
        {
            var text = "";
            var combustion = car.Find("CarSimulation/Engine/Combustion");
            if (combustion != null)
                foreach (var f in combustion.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Cylinders")
                    {
                        var power = f.FsmVariables.FindFsmInt("Power");
                        if (power != null) text += $", cylinders {power.Value}/4";
                    }
            // MSC's mixture (Fuel :: Mixture: air-fuel 12.7 to 14 rich, under 12.7 super rich) and the engine's heat.
            var fuel = car.Find("CarSimulation/Engine/Fuel");
            if (fuel != null)
                foreach (var f in fuel.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Mixture")
                    {
                        var afr = f.FsmVariables.FindFsmFloat("AirFuelMixture");
                        var temp = f.FsmVariables.FindFsmFloat("EngineTemp");
                        if (afr != null) text += $", air-fuel {afr.Value:0.0}";
                        if (temp != null) text += $", engine {temp.Value:0} C";
                    }
            return text;
        }

        static string Path(Transform t, Transform root)
        {
            var path = t.name;
            for (var p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        static string Fields(object o)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var f in o.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                var name = f.Name.ToLowerInvariant();
                if (!Array.Exists(SpotWords, w => name.Contains(w))) continue;
                object v;
                try { v = f.GetValue(o); } catch (Exception) { continue; }
                if (v is float) sb.Append($" {f.Name}={(float)v:0.##}");
                else if (v is bool || v is int) sb.Append($" {f.Name}={v}");
                else if (v != null && v.GetType().IsArray) sb.Append($" {f.Name}=[{((Array)v).Length}]");
                else if (v != null && v.GetType().IsClass && v.GetType().Name == "Clutch") sb.Append($" {f.Name}:{Fields(v)}");
            }
            return sb.ToString().Trim();
        }
    }
}
