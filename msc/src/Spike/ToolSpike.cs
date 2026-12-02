using System;
using PerkeleRim.Game;
using UnityEngine;

namespace PerkeleRim.Spike
{
    // A scenario's shortcuts for rolling MSC's floor jack and engine hoist where a player would push them (MSC's hand drags
    // them, which a test can't steer): the spike commands "jack" and "hoist". Using them stays MSC's own: the scenario
    // aims at their handles ("look") and clicks.
    public static class ToolSpike
    {
        const string Satsuma = "SATSUMA(557kg, 248)";

        // "jack <fl|fr|rl|rr> [inward] [back]": the floor jack, its lift down, rolled under that corner of the Satsuma: its
        // lift pad under the body inward metres in from the wheel (0.15) and back metres toward the car's middle (0.45),
        // its handle out to the car's side.
        public static void Jack(string text)
        {
            var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var car = GameObject.Find(Satsuma);
            var jack = GameObject.Find(ToolLink.JackPath);
            if (words.Length == 0 || car == null || jack == null) { SpikeLog.Write("cmd: jack <fl|fr|rl|rr> [inward m] [back m], with the Satsuma and the floor jack in game"); return; }
            string corner = words[0].ToUpperInvariant();
            var wheel = car.transform.Find(corner);
            if (wheel == null) { SpikeLog.Write($"cmd: jack: no corner {corner} on the Satsuma (FL, FR, RL, RR)"); return; }
            float inward = words.Length > 1 ? Parse(words[1], 0.15f) : 0.15f, back = words.Length > 2 ? Parse(words[2], 0.45f) : 0.45f;
            var lift = jack.transform.Find("Lifter/lift");
            if (lift == null || lift.localPosition.y > 0.01f) { SpikeLog.Write("cmd: jack: its lift isn't down (a right click on its handle lets it down)"); return; }

            var c = car.transform;
            var local = c.InverseTransformPoint(wheel.position);
            float side = Mathf.Sign(local.x), end = Mathf.Sign(local.z);  // -x is the left, +z the front
            var at = c.TransformPoint(new Vector3(local.x - side * inward, local.y, local.z - end * back));
            var outward = Flat(c.right * side);
            var t = jack.transform;
            t.rotation = Quaternion.LookRotation(outward, Vector3.up);  // the handle (its +Z) out to the side
            var offset = lift.position - t.position;
            float floor;
            if (!Floor(at, jack.transform, car.transform, out floor)) { SpikeLog.Write("cmd: jack: no floor under that corner"); return; }
            // Its root is at its wheels' bottom. Not Bottom(t): collider bounds still hold the spot it came from until physics
            // runs, and its home spot stands higher than the floor under the car, so the jack would hang above the floor.
            t.position = new Vector3(at.x - offset.x, floor + 0.02f, at.z - offset.z);
            Still(jack);
            SpikeLog.Write($"cmd: jack: the floor jack under {corner} ({inward:0.##} m in, {back:0.##} m back), its lift pad at {lift.position}, the body above at {Above(lift.position, car.transform)}");
        }

        // "hoist <words>": the engine hoist rolled to the job. With nothing on its hook, the part with those words in its name
        // (block) is lined up under the hook, its hoist points (_hoist_trigger1, 2) under the hook's triggers, for the arm to
        // come down on it: a loose one set upright on the floor under the hook, one in the car (the Satsuma's) left where
        // it is and the hoist rolled and turned over it instead. With the block on its hook, the hoist is rolled and turned so the
        // block hangs right above the object with those words in its path (CarMotorPivot: where the block sits in the car),
        // turned as that one is, its height kept.
        public static void Hoist(string text)
        {
            var hoist = GameObject.Find(ToolLink.HoistPath);
            var hook = hoist != null ? hoist.transform.Find("Hoist") : null;
            if (text.Length == 0 || hook == null) { SpikeLog.Write("cmd: hoist <words>|check, with the engine hoist in game"); return; }
            if (text == "check") { Check(hook); return; }
            if (text == "aside") { Aside(hoist); return; }
            Transform load = null;
            foreach (Transform child in hook)
                if (child.GetComponent<Rigidbody>() != null) load = child;  // MSC hangs the block below Hoist
            if (load == null) UnderHook(text, hoist, hook);
            else OverTarget(text, hoist, load);
        }

        // "hoist aside": rolled 2.2 m to the Satsuma's left, off its lane, as a player pushes it aside to drive out. The bay
        // stands it in front of the nose with its legs toward the car (SatsumaBay.HoistX), and MSC's hoist weighs 9999 kg: the
        // car drove into its legs leaving the pit and stalled or crawled past.
        static void Aside(GameObject hoist)
        {
            var car = GameObject.Find(Satsuma);
            if (car == null) { SpikeLog.Write("cmd: hoist aside: no Satsuma"); return; }
            var left = -Flat(car.transform.right).normalized;
            hoist.transform.position += left * 2.2f;
            Still(hoist);
            SpikeLog.Write($"cmd: hoist aside: rolled 2.2 m to the Satsuma's left, now at {hoist.transform.position}");
        }

        static void UnderHook(string name, GameObject hoist, Transform hook)
        {
            Rigidbody part = null;
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
                if (body.CompareTag("PART") && body.name.StartsWith(name, StringComparison.OrdinalIgnoreCase) && FindDeep(body.transform, "_hoist_trigger1") != null)
                { part = body; break; }
            var h1 = hook.Find("Hooks/Trigger1");
            var h2 = hook.Find("Hooks/Trigger2");
            var car = GameObject.Find(Satsuma);
            if (h1 == null || h2 == null) { SpikeLog.Write("cmd: hoist: no hook triggers"); return; }
            if (part == null || (car != null && part.transform.IsChildOf(car.transform)))
            {
                Transform inCar = part != null ? part.transform : null;
                if (inCar == null && car != null)
                    foreach (var t0 in car.GetComponentsInChildren<Transform>())
                        if (t0.name.StartsWith(name, StringComparison.OrdinalIgnoreCase) && FindDeep(t0, "_hoist_trigger1") != null) { inCar = t0; break; }
                if (inCar == null) { SpikeLog.Write($"cmd: hoist: no part named {name} with hoist points, loose or in the car"); return; }
                OverPart(hoist, h1, h2, inCar);
                return;
            }
            var t = part.transform;
            var b1 = FindDeep(t, "_hoist_trigger1");
            var b2 = FindDeep(t, "_hoist_trigger2");
            // Upright as it sits in the car (MSC parents it to CarMotorPivot with no turn of its own), then turned so its
            // hoist points line up with the hook's.
            var pivot = car != null ? FindDeep(car.transform, "CarMotorPivot") : null;
            t.rotation = pivot != null ? pivot.rotation : Quaternion.identity;
            float turn = Vector3.Angle(Flat(b2.position - b1.position), Flat(h2.position - h1.position)) *
                         Mathf.Sign(Vector3.Cross(Flat(b2.position - b1.position), Flat(h2.position - h1.position)).y);
            t.rotation = Quaternion.AngleAxis(turn, Vector3.up) * t.rotation;
            var mid = (h1.position + h2.position) * 0.5f;
            var ownMid = (b1.position + b2.position) * 0.5f;
            t.position += new Vector3(mid.x - ownMid.x, 0f, mid.z - ownMid.z);
            float floor;
            if (Floor(t.position + Vector3.up, t, hoist.transform, out floor))
            {
                float bottom = Bottom(t);
                t.position += Vector3.up * (floor + 0.02f - bottom);
            }
            Still(part.gameObject);
            SpikeLog.Write($"cmd: hoist: {ItemLink.Path(t)} upright under the hook, its hoist points {Vector3.Distance(b1.position, h1.position):0.00} and {Vector3.Distance(b2.position, h2.position):0.00} m from the hook's");
        }

        // The hoist rolled and turned (about the upright through its hook) so the hook's triggers hang right above the hoist
        // points of a part that stays where it is (the block in the car), their heights kept.
        static void OverPart(GameObject hoist, Transform h1, Transform h2, Transform part)
        {
            var b1 = FindDeep(part, "_hoist_trigger1");
            var b2 = FindDeep(part, "_hoist_trigger2");
            var root = hoist.transform;
            float turn = Vector3.Angle(Flat(h2.position - h1.position), Flat(b2.position - b1.position)) *
                         Mathf.Sign(Vector3.Cross(Flat(h2.position - h1.position), Flat(b2.position - b1.position)).y);
            var spin = Quaternion.AngleAxis(turn, Vector3.up);
            var about = (h1.position + h2.position) * 0.5f;
            root.position = about + spin * (root.position - about);
            root.rotation = spin * root.rotation;
            var mid = (h1.position + h2.position) * 0.5f;
            var target = (b1.position + b2.position) * 0.5f;
            root.position += new Vector3(target.x - mid.x, 0f, target.z - mid.z);
            Still(hoist);
            SpikeLog.Write($"cmd: hoist: rolled over {ItemLink.Path(part)} in the car, turned {turn:0} degrees, its hook {((h1.position + h2.position) * 0.5f).y - target.y:0.00} m above the hoist points");
        }

        static void OverTarget(string text, GameObject hoist, Transform load)
        {
            var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Transform target = null;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                var path = ItemLink.Path(t);
                bool all = true;
                foreach (var w in words) all &= path.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
                if (all && !t.IsChildOf(hoist.transform)) { target = t; break; }
            }
            if (target == null) { SpikeLog.Write($"cmd: hoist: nothing with '{text}' in its path"); return; }
            var root = hoist.transform;
            float turn = Mathf.DeltaAngle(load.eulerAngles.y, target.eulerAngles.y);
            var spin = Quaternion.AngleAxis(turn, Vector3.up);
            var about = load.position;
            root.position = about + spin * (root.position - about);
            root.rotation = spin * root.rotation;
            root.position += new Vector3(target.position.x - load.position.x, 0f, target.position.z - load.position.z);
            Still(hoist);
            SpikeLog.Write($"cmd: hoist: rolled, {load.name} {load.position.y - target.position.y:0.00} m above {ItemLink.Path(target)}, turned {turn:0} degrees");
        }

        // "hoist check": what the hook sees, for tuning: its Hook FSM's bools, each hook trigger's nearest hoist point
        // (TOOL-tagged _hoist_trigger) and how far, the colliders' layers and sizes, and whether the bodies are kinematic.
        static void Check(Transform hook)
        {
            var fsm = hook.GetComponents<PlayMakerFSM>();
            foreach (var f in fsm)
                if (f.FsmName == "Hook")
                {
                    var go = f.FsmVariables.FindFsmGameObject("Block");
                    SpikeLog.Write($"cmd: hoist: Hook in {f.ActiveStateName}, Trigger1 {f.FsmVariables.FindFsmBool("Trigger1")?.Value}, Trigger2 {f.FsmVariables.FindFsmBool("Trigger2")?.Value}, HoistBolted {f.FsmVariables.FindFsmBool("HoistBolted")?.Value}, Block {(go != null && go.Value != null ? go.Value.name : "none")}");
                }
            var hb = hook.GetComponent<Rigidbody>();
            if (hb != null)
                SpikeLog.Write($"cmd: hoist: Hoist body kinematic {hb.isKinematic}, gravity {hb.useGravity}, sleeping {hb.IsSleeping()}, constraints {hb.constraints}, mass {hb.mass}, drag {hb.drag}/{hb.angularDrag}, velocity {hb.velocity}, at {hook.position} ({hook.localPosition} in its parent {hook.parent.name})");
            var root = hook.parent;
            var chain = root != null ? root.Find("motorhoist_arm/ChainPivot") : null;
            if (chain != null) SpikeLog.Write($"cmd: hoist: ChainPivot at {chain.position}, the hook {Vector3.Distance(chain.position, hook.position):0.000} m from it ({(chain.position - hook.position).y:0.000} m below)");
            if (root != null)
            {
                var rb = root.GetComponent<Rigidbody>();
                if (rb != null) SpikeLog.Write($"cmd: hoist: root body kinematic {rb.isKinematic}, gravity {rb.useGravity}, constraints {rb.constraints}, up {root.up}");
                foreach (var j in root.GetComponentsInChildren<Joint>(true))
                    SpikeLog.Write($"cmd: hoist: {j.GetType().Name} on {ItemLink.Path(j.transform)} to {(j.connectedBody != null ? ItemLink.Path(j.connectedBody.transform) : "the world")}, enabled {j.gameObject.activeInHierarchy}, anchor {j.anchor} (world {j.transform.TransformPoint(j.anchor)}), connected {j.connectedAnchor}{(j.connectedBody != null ? $" (world {j.connectedBody.transform.TransformPoint(j.connectedAnchor)})" : "")}, autoConnect {j.autoConfigureConnectedAnchor}");
            }
            var points = new System.Collections.Generic.List<Transform>();
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                if (t.name.StartsWith("_hoist_trigger")) points.Add(t);
            var t1 = hook.Find("Hooks/Trigger1"); var t2 = hook.Find("Hooks/Trigger2");
            Transform p1 = null, p2 = null;
            foreach (var p in points) { if (p.name == "_hoist_trigger1") p1 = p; else if (p.name == "_hoist_trigger2") p2 = p; }
            if (t1 != null && t2 != null && p1 != null && p2 != null)
                SpikeLog.Write($"cmd: hoist: the hook's triggers {Vector3.Distance(t1.position, t2.position):0.000} m apart, the block's points {Vector3.Distance(p1.position, p2.position):0.000} m apart ({(p2.position - p1.position).y:0.000} m higher at the second)");
            foreach (var name in new[] { "Hooks/Trigger1", "Hooks/Trigger2" })
            {
                var h = hook.Find(name);
                if (h == null) { SpikeLog.Write($"cmd: hoist: no {name}"); continue; }
                var hc = h.GetComponent<Collider>();
                Transform near = null;
                float best = float.MaxValue;
                foreach (var p in points)
                {
                    float d = Vector3.Distance(h.position, p.position);
                    if (d < best) { best = d; near = p; }
                }
                string pointInfo = "none";
                if (near != null)
                {
                    var pc = near.GetComponent<Collider>();
                    var body = near.GetComponentInParent<Rigidbody>();
                    pointInfo = $"{ItemLink.Path(near)} {best:0.000} m (tag {near.tag}, layer {LayerMask.LayerToName(near.gameObject.layer)}, active {near.gameObject.activeInHierarchy}, collider {(pc != null ? $"{pc.GetType().Name} enabled {pc.enabled} trigger {pc.isTrigger} size {pc.bounds.size}" : "none")}, body {(body != null ? $"{body.name} kinematic {body.isKinematic}" : "none")}, overlap {(hc != null && pc != null && hc.bounds.Intersects(pc.bounds))})";
                }
                if (near != null)
                {
                    var d = near.position - h.position;
                    var h1 = hook.Find("Hooks/Trigger1"); var h2 = hook.Find("Hooks/Trigger2");
                    var along = h1 != null && h2 != null ? Flat(h2.position - h1.position) : Vector3.forward;
                    SpikeLog.Write($"cmd: hoist: {name} to its nearest point: {d.y:0.000} m up, {Vector3.Dot(d, along):0.000} m along the hook, {Vector3.Dot(d, Vector3.Cross(Vector3.up, along)):0.000} m across");
                }
                SpikeLog.Write($"cmd: hoist: {name} (layer {LayerMask.LayerToName(h.gameObject.layer)}, collider {(hc != null ? $"{hc.GetType().Name} enabled {hc.enabled} trigger {hc.isTrigger} size {hc.bounds.size}" : "none")}, active {h.gameObject.activeInHierarchy}): nearest {pointInfo}");
            }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform child in t)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        // The highest solid surface below from (not under skip or other), as a world y.
        static bool Floor(Vector3 from, Transform skip, Transform other, out float y)
        {
            y = float.MinValue;
            float nearest = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(from + Vector3.up * 0.5f, Vector3.down, 5f))
            {
                var t = hit.collider.transform;
                if (hit.collider.isTrigger || t.IsChildOf(skip) || (other != null && t.IsChildOf(other)) || hit.collider.attachedRigidbody != null) continue;
                if (hit.distance < nearest) { nearest = hit.distance; y = hit.point.y; }
            }
            return nearest < float.MaxValue;
        }

        // How high the Satsuma's body is right above a point (its lowest collider hit from below), for the log.
        static string Above(Vector3 at, Transform car)
        {
            foreach (var hit in Physics.RaycastAll(at, Vector3.up, 1.5f))
                if (!hit.collider.isTrigger && hit.collider.transform.IsChildOf(car)) return $"{hit.distance:0.00} m up ({hit.collider.name})";
            return "nothing within 1.5 m";
        }

        static float Bottom(Transform t)
        {
            float bottom = float.MaxValue;
            foreach (var c in t.GetComponentsInChildren<Collider>())
                if (!c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
            return bottom < float.MaxValue ? bottom : t.position.y;
        }

        static void Still(GameObject go)
        {
            foreach (var b in go.GetComponentsInChildren<Rigidbody>())
            {
                b.position = b.transform.position;
                b.rotation = b.transform.rotation;
                if (b.isKinematic) continue;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
            }
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward;
        }

        static float Parse(string s, float fallback)
        {
            float v;
            return float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : fallback;
        }
    }
}
