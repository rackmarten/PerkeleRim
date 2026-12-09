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
            var jack = GarageMover.FindTool(SatsumaBay.FloorJack);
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
            float floor;
            if (!Floor(at, jack.transform, car.transform, out floor)) { SpikeLog.Write("cmd: jack: no floor under that corner"); return; }
            // The pad stands about 10 cm off the pit's edge with the Satsuma on its spot: pushed off it, the pad would be
            // over the pit, the jack on the pit's floor 1.5 m down under nothing.
            float wheelFloor;
            if (Floor(wheel.position, jack.transform, car.transform, out wheelFloor) && floor < wheelFloor - 0.3f)
            {
                SpikeLog.Write($"cmd: jack: under {corner} the floor is {wheelFloor - floor:0.00} m lower than under its wheel (the pit: the Satsuma isn't on its spot over it), not placed");
                return;
            }
            var t = jack.transform;
            t.rotation = Quaternion.LookRotation(outward, Vector3.up);  // the handle (its +Z) out to the side
            var offset = lift.position - t.position;
            // Its root is at its wheels' bottom, so the root goes on the floor (its home spot stands higher than the floor under
            // the car).
            t.position = new Vector3(at.x - offset.x, floor + 0.02f, at.z - offset.z);
            Still(jack);
            SpikeLog.Write($"cmd: jack: the floor jack under {corner} ({inward:0.##} m in, {back:0.##} m back), its lift pad at {lift.position}, the body above at {Above(lift.position, car.transform)}");
        }

        // "hoist <words>": the engine hoist rolled to the job. With nothing on its hook, the part with those words in its name
        // (block) is lined up under the hook, its hoist points (_hoist_trigger1, 2) under the hook's triggers: a loose one set
        // upright on the floor under the hook and lined up again while it settles (let the arm all the way down first: the
        // hook swings back as the arm comes down, so a block lined up under the raised hook is missed), one in the car (the
        // Satsuma's) left where it is and the hoist rolled and turned over it instead. With the block on its hook, the hoist
        // is rolled and turned so the block hangs right above the object with those words in its path (CarMotorPivot: where
        // the block sits in the car, rolled over again after it stops swinging, up to 3 times), turned as that one is, its height kept.
        // A loose block with no room under the hook (the car's nose there, the pit) has the hoist rolled clear first.
        public static void Hoist(string text, MonoBehaviour host)
        {
            var hoist = GarageMover.FindTool(SatsumaBay.MotorHoist);
            var hook = hoist != null ? hoist.transform.Find("Hoist") : null;
            if (text.Length == 0 || hook == null) { SpikeLog.Write("cmd: hoist <words>|seat|aside|check, with the engine hoist in game"); return; }
            if (text == "check") { Check(hook); return; }
            // Any other hoist job ends a settling still running from the last one (it would roll the hoist under this one).
            if (settling != null) { host.StopCoroutine(settling); settling = null; }
            if (text == "aside") { Aside(hoist); return; }
            Transform load = null;
            foreach (Transform child in hook)
                if (child.GetComponent<Rigidbody>() != null) load = child;  // MSC hangs the block below Hoist
            if (load == null) UnderHook(text, hoist, hook, host);
            else if (text == "seat") host.StartCoroutine(Seat(hook, load));
            else OverTarget(text, hoist, load, host);
        }

        // "hoist seat": the block hanging on the hook, let down onto its mounts, nudged (hook and all) the last few
        // centimetres and degrees onto its place in the car (CarMotorPivot) and held there, as a player holds a hanging
        // engine on its mounts by hand, until MSC takes it (its mounts bolted) or 10 s pass. Bolting the mounts makes MSC
        // snap the block onto that place while it still hangs on the hook's joint; from a few centimetres off the snap broke
        // that joint (and the battery's) and left MSC counting the hook bolted with its bolts hidden. Let go once, the hook
        // sags 4 to 6 cm on its joint within a second.
        static System.Collections.IEnumerator Seat(Transform hook, Transform load)
        {
            var car = GameObject.Find(Satsuma);
            var pivot = car != null ? FindDeep(car.transform, "CarMotorPivot") : null;
            if (pivot == null) { SpikeLog.Write("cmd: hoist seat: no CarMotorPivot"); yield break; }
            float off = Vector3.Distance(load.position, pivot.position), turned = Quaternion.Angle(load.rotation, pivot.rotation);
            if (off > 0.15f) { SpikeLog.Write($"cmd: hoist seat: the block is {off:0.00} m from its place, let it down onto its mounts first"); yield break; }
            Transform[] mounts, points;
            bool logged = false;
            int step = 0;
            for (; step < 500 && hook != null && load != null && load.parent == hook; step++)
            {
                // The rigid move that takes the block onto its place, given to the hook it hangs from (the block is its child).
                var spin = pivot.rotation * Quaternion.Inverse(load.rotation);
                hook.rotation = spin * hook.rotation;
                hook.position += pivot.position - load.position;
                Still(hook.gameObject);
                if (!logged)
                {
                    SpikeLog.Write($"cmd: hoist seat: the block nudged {off:0.000} m and {turned:0.0} degrees onto its place and held there{(Mounts(car.transform, out mounts, out points) ? ": " + MountGaps(mounts, points) : "")}");
                    logged = true;
                }
                yield return new WaitForFixedUpdate();
            }
            SpikeLog.Write($"cmd: hoist seat: let go after {step} physics steps, {(load != null && load.parent != hook ? "MSC has it on its place" : "still on the hook")}");
        }

        // "hoist aside": rolled 2.2 m to the Satsuma's left, as a player pushes it out of the way (MSC's hoist weighs 9999 kg:
        // a car drives into its legs, not through them). The bay stands it beside the lane (SatsumaBay.HoistX), so a drive
        // out doesn't need this.
        static void Aside(GameObject hoist)
        {
            var car = GameObject.Find(Satsuma);
            if (car == null) { SpikeLog.Write("cmd: hoist aside: no Satsuma"); return; }
            var left = -Flat(car.transform.right).normalized;
            hoist.transform.position += left * 2.2f;
            Still(hoist);
            SpikeLog.Write($"cmd: hoist aside: rolled 2.2 m to the Satsuma's left, now at {hoist.transform.position}");
        }

        static void UnderHook(string name, GameObject hoist, Transform hook, MonoBehaviour host)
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
            Still(hoist);  // the hook at rest, as a player waits for it to stop swinging
            // Where the hook hangs has to have room for the block on flat floor: the jack can shove the car a metre or two
            // and turn it (lifted and let down on one corner), and once its nose stood under the hook, the block set there
            // landed inside it and settled 20 to 30 cm low, out of the hook's reach. Then the hoist is rolled straight away
            // from the car, 10 cm at a time (2.5 m at most), as a player pushes it clear first, to a spot where its own legs
            // stand on the same floor with nothing in their way either.
            var hoistAt = hoist.transform.position;
            float hoistFloor;
            if (!Floor(hoistAt + Vector3.up, hoist.transform, t, out hoistFloor)) hoistFloor = float.MinValue;
            var away = car != null ? Flat((h1.position + h2.position) * 0.5f - car.transform.position) : Vector3.zero;
            string blocked = null, first = null;
            int rolls = 0;
            for (; rolls <= 25; rolls++)
            {
                if (rolls > 0)
                {
                    hoist.transform.position = hoistAt + away * (0.1f * rolls);
                    Still(hoist);
                }
                LineUp(t, b1, b2, h1, h2);
                blocked = Place(t, hoist.transform, hoistFloor);
                if (blocked == null && rolls > 0) blocked = Stands(hoist.transform, t, hoistFloor);
                if (blocked == null || away == Vector3.zero) break;
                if (first == null) first = blocked;
            }
            if (blocked != null && rolls > 0)
            {
                // Nowhere clear within reach: back where it stood, as before.
                hoist.transform.position = hoistAt;
                Still(hoist);
                LineUp(t, b1, b2, h1, h2);
                Place(t, hoist.transform, hoistFloor);
                SpikeLog.Write($"cmd: hoist: no room for the block under the hook within 2.5 m of where the hoist stands ({first}), left there");
            }
            else if (blocked != null)
                SpikeLog.Write($"cmd: hoist: no room for the block under the hook ({blocked}), and no Satsuma to roll the hoist away from");
            else if (rolls > 0)
                SpikeLog.Write($"cmd: hoist: the block had no room under the hook ({first}): the hoist rolled {0.1f * rolls:0.0} m away from the Satsuma first");
            Still(part.gameObject);
            SpikeLog.Write($"cmd: hoist: {ItemLink.Path(t)} upright under the hook, its hoist points {Vector3.Distance(b1.position, h1.position):0.00} and {Vector3.Distance(b2.position, h2.position):0.00} m from the hook's{InCar(t, car)}");
            settling = host.StartCoroutine(Settle(part, b1, b2, h1, h2, hook.GetComponent<Rigidbody>()));
        }

        // The block (lined up under the hook) set on the floor below it; null when it has room there, else why not: the
        // floor there lower than under the hoist (the pit), or something solid in its way (the car, a wall, a loose part).
        static string Place(Transform t, Transform hoist, float hoistFloor)
        {
            float floor;
            if (Floor(t.position + Vector3.up, t, hoist, out floor))
                t.position += Vector3.up * (floor + 0.01f - Bottom(t));
            else return "no floor under it";
            if (hoistFloor > float.MinValue && floor < hoistFloor - 0.05f) return $"the floor there {hoistFloor - floor:0.00} m lower than under the hoist";
            return InTheWay(t, floor, t, hoist);
        }

        // The hoist rolled to a new spot: null when it stands there on the floor it stood on, with nothing solid in the way
        // of its own colliders (a wall, the kerb, a shelf), else why not.
        static string Stands(Transform hoist, Transform block, float hoistFloor)
        {
            float floor;
            if (!Floor(hoist.position + Vector3.up, hoist, block, out floor)) return "no floor under the hoist";
            if (hoistFloor > float.MinValue && Mathf.Abs(floor - hoistFloor) > 0.05f) return $"the floor under the hoist {floor - hoistFloor:+0.00;-0.00} m off where it stood";
            return InTheWay(hoist, floor, hoist, block);
        }

        // Something solid (not a trigger, not under either skip nor the player, on a layer that collides with it) in the way
        // of one of what's solid colliders: spheres through each collider's own box, from 8 cm over the floor up (not the
        // floor itself). From the colliders' shapes and transforms as they are now, since bounds wait for physics.
        static string InTheWay(Transform what, float floor, Transform skip, Transform skip2)
        {
            var player = GameObject.Find("PLAYER");
            foreach (var mine in what.GetComponentsInChildren<Collider>())
            {
                if (mine.isTrigger || !mine.enabled) continue;
                var box = Box(mine);
                var size = box.size;
                float cell = Mathf.Clamp(Mathf.Min(size.x, size.z) / 3f, 0.05f, 0.3f);
                for (float x = box.min.x + cell * 0.5f; x < box.max.x; x += cell)
                    for (float z = box.min.z + cell * 0.5f; z < box.max.z; z += cell)
                        for (float y = Mathf.Max(box.min.y, floor + 0.08f) + cell * 0.5f; y < box.max.y; y += cell)
                            foreach (var c in Physics.OverlapSphere(new Vector3(x, y, z), cell * 0.5f))
                            {
                                var o = c.transform;
                                if (c.isTrigger || o.IsChildOf(skip) || o.IsChildOf(skip2) || (player != null && o.IsChildOf(player.transform))) continue;
                                if (Physics.GetIgnoreLayerCollision(mine.gameObject.layer, c.gameObject.layer)) continue;
                                return $"{ItemLink.Path(o)} in the way of {mine.name}";
                            }
            }
            return null;
        }

        // A collider's world box, from its shape through its transform as it is now.
        static Bounds Box(Collider c)
        {
            Bounds local;
            if (!LocalBounds(c, out local)) return c.bounds;
            var m = c.transform.localToWorldMatrix;
            var box = new Bounds(m.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                box.Encapsulate(m.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z)));
            return box;
        }

        // Turned about the upright so its hoist points run the way the hook's triggers do, then slid so their midpoints
        // meet (heights kept). Transforms move at once, so this reads true positions; only collider bounds wait for physics.
        static void LineUp(Transform t, Transform b1, Transform b2, Transform h1, Transform h2)
        {
            Vector3 own = Flat(b2.position - b1.position), hook = Flat(h2.position - h1.position);
            float turn = Vector3.Angle(own, hook) * Mathf.Sign(Vector3.Cross(own, hook).y);
            var about = (b1.position + b2.position) * 0.5f;
            var spin = Quaternion.AngleAxis(turn, Vector3.up);
            t.position = about + spin * (t.position - about);
            t.rotation = spin * t.rotation;
            var d = (h1.position + h2.position) * 0.5f - (b1.position + b2.position) * 0.5f;
            t.position += new Vector3(d.x, 0f, d.z);
        }

        // The block set down settles and slides on the floor for a moment, and the hook hangs on a joint: for up to 100
        // physics steps the block is lined up again under the hook until both stay put, then each hook trigger's offset
        // from its point is logged. The fully lowered hook hangs about 6 cm under the points; the second point's sphere is
        // tiny, so the arm is pumped up two to four clicks (about 1.7 cm each) before both triggers hold.
        static Coroutine settling;

        static System.Collections.IEnumerator Settle(Rigidbody part, Transform b1, Transform b2, Transform h1, Transform h2, Rigidbody hook)
        {
            var t = part.transform;
            int calm = 0, step = 0, moves = 0;
            for (; step < 100 && calm < 10; step++)
            {
                yield return new WaitForFixedUpdate();
                if (part == null || h1 == null) yield break;
                var d = (h1.position + h2.position) * 0.5f - (b1.position + b2.position) * 0.5f;
                d.y = 0f;
                float twist = Vector3.Angle(Flat(b2.position - b1.position), Flat(h2.position - h1.position));
                float speed = part.velocity.magnitude + (hook != null ? hook.velocity.magnitude : 0f);
                if (step == 0 || step % 10 == 0)
                    SpikeLog.Write($"cmd: hoist: settling, step {step}: the block {d.magnitude:0.000} m off the hook's line ({twist:0.0} degrees turned), block {part.velocity.magnitude:0.000} m/s, hook {(hook != null ? hook.velocity.magnitude : 0f):0.000} m/s");
                if (d.magnitude > 0.01f || twist > 1f)
                {
                    LineUp(t, b1, b2, h1, h2);
                    Still(part.gameObject);
                    moves++;
                    calm = 0;
                }
                else calm = speed < 0.02f ? calm + 1 : 0;
            }
            SpikeLog.Write($"cmd: hoist: settled after {step} physics steps ({moves} line-ups){(calm < 10 ? ", still moving" : "")}: {Offset("Trigger1", h1, b1)}; {Offset("Trigger2", h2, b2)}");
        }

        static string Offset(string name, Transform h, Transform b)
        {
            var d = b.position - h.position;
            return $"{name} {d.magnitude:0.000} m from its point ({d.y:0.000} m up, {new Vector3(d.x, 0f, d.z).magnitude:0.000} m across)";
        }

        // ", inside the Satsuma's <collider>" when the block landed in the car's body (the hook hung over it): for the log.
        static string InCar(Transform t, GameObject car)
        {
            if (car == null) return "";
            foreach (var c in Physics.OverlapSphere(t.position, 0.15f))
                if (!c.isTrigger && c.transform.IsChildOf(car.transform)) return $", inside the Satsuma's {c.name}";
            return "";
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

        static void OverTarget(string text, GameObject hoist, Transform load, MonoBehaviour host)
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
            Transform[] mounts, points;
            var car = GameObject.Find(Satsuma);
            if (target.name == "CarMotorPivot" && car != null && Mounts(car.transform, out mounts, out points) && points[0].IsChildOf(load))
            {
                // The block's three mount points (_Trigger1..3) over the car's (Trigger_motor1..3), which take it within
                // 0.1 m: turned so the first two run the same way, then slid so their middles meet. Its own origin
                // hangs tilted on the hook, so lining that up with CarMotorPivot left the points off the mounts.
                float spinBy = RollOver(root, mounts, points);
                SpikeLog.Write($"cmd: hoist: rolled and turned {spinBy:0} degrees, {load.name}'s mount points over the car's: {MountGaps(mounts, points)}");
                settling = host.StartCoroutine(SettleOver(root, load, mounts, points));
                return;
            }
            float turn = Mathf.DeltaAngle(load.eulerAngles.y, target.eulerAngles.y);
            var spin = Quaternion.AngleAxis(turn, Vector3.up);
            var about = load.position;
            root.position = about + spin * (root.position - about);
            root.rotation = spin * root.rotation;
            root.position += new Vector3(target.position.x - load.position.x, 0f, target.position.z - load.position.z);
            Still(hoist);
            SpikeLog.Write($"cmd: hoist: rolled, {load.name} {load.position.y - target.position.y:0.00} m above {ItemLink.Path(target)}, turned {turn:0} degrees");
        }

        // The hoist turned about the upright through the block's mount points and slid so they hang right over the car's.
        static float RollOver(Transform root, Transform[] mounts, Transform[] points)
        {
            Vector3 own = Flat(points[1].position - points[0].position), want = Flat(mounts[1].position - mounts[0].position);
            float spinBy = Vector3.Angle(own, want) * Mathf.Sign(Vector3.Cross(own, want).y);
            var pivotAt = Middle(points);
            var by = Quaternion.AngleAxis(spinBy, Vector3.up);
            root.position = pivotAt + by * (root.position - pivotAt);
            root.rotation = by * root.rotation;
            var d = Middle(mounts) - Middle(points);
            root.position += new Vector3(d.x, 0f, d.z);
            Still(root.gameObject);
            return spinBy;
        }

        // The block rolled over its place can still swing on the hook from pumping it up: it is left alone until it hangs
        // still (10 physics steps under 2 cm/s, counted from half a second after each roll, since a roll stops it dead
        // before it swings back), then the hoist is rolled over again should its mount points have drifted
        // off the car's (1 cm, 1 degree), up to 3 times, and 200 physics steps (4 s) in all, so the scenario's wait covers
        // it. Once it was let down still swinging and landed 13 cm and 10 degrees off its place; nudged that far onto it
        // ("hoist seat"), MSC's snap lost the hook's bolts. One roll after it hung still left it 5 cm off again, swinging
        // back to where it hung before. Rolling it over every step instead kept it swinging, and moved the pump handle out
        // from under the crosshair.
        static System.Collections.IEnumerator SettleOver(Transform root, Transform load, Transform[] mounts, Transform[] points)
        {
            var body = load.GetComponent<Rigidbody>();
            var hookAt = load.parent;
            var hook = hookAt != null ? hookAt.GetComponent<Rigidbody>() : null;
            int step = 0;
            for (int rolls = 0; ; rolls++)
            {
                int calm = 0, rolledAt = step;
                for (; step < 200 && calm < 10; step++)
                {
                    yield return new WaitForFixedUpdate();
                    if (root == null || load == null || points[0] == null || mounts[0] == null) yield break;
                    if (load.parent != hookAt) { SpikeLog.Write("cmd: hoist: the block left the hook, not rolled over again"); yield break; }
                    if (step - rolledAt < 25) continue;
                    float speed = (body != null ? body.velocity.magnitude : 0f) + (hook != null ? hook.velocity.magnitude : 0f);
                    calm = speed < 0.02f ? calm + 1 : 0;
                }
                var d = Middle(mounts) - Middle(points);
                d.y = 0f;
                float twist = Vector3.Angle(Flat(points[1].position - points[0].position), Flat(mounts[1].position - mounts[0].position));
                bool off = d.magnitude > 0.01f || twist > 1f;
                bool again = off && rolls < 3 && step < 200;
                if (again) RollOver(root, mounts, points);
                SpikeLog.Write($"cmd: hoist: {(calm < 10 ? "still swinging" : "hangs still")} after {step} physics steps, {(again ? $"rolled over again ({d.magnitude:0.000} m, {twist:0.0} degrees off)" : off ? $"left {d.magnitude:0.000} m, {twist:0.0} degrees off after {rolls} more rolls" : "still over its place")}: {MountGaps(mounts, points)}");
                if (!again) yield break;
            }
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
            var car = GameObject.Find(Satsuma);
            Transform[] mounts, mountPoints;
            if (car != null && Mounts(car.transform, out mounts, out mountPoints))
            {
                var states = new string[3];
                for (int i = 0; i < 3; i++)
                    foreach (var f in mounts[i].GetComponents<PlayMakerFSM>()) if (f.FsmName == "Assembly") states[i] = f.ActiveStateName;
                SpikeLog.Write($"cmd: hoist: the block's mount points over the car's (within 0.1 m they take it; {string.Join(", ", states)}): {MountGaps(mounts, mountPoints)}");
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
                if (near != null)
                {
                    var names = new System.Collections.Generic.List<string>();
                    foreach (var o in Physics.OverlapSphere(h.position, 0.15f)) names.Add($"{o.name}({LayerMask.LayerToName(o.gameObject.layer)}{(o.isTrigger ? ", trigger" : "")})");
                    SpikeLog.Write($"cmd: hoist: {name}: {Shape(hc)}; its point {Shape(near.GetComponent<Collider>())}; the layers {(Physics.GetIgnoreLayerCollision(h.gameObject.layer, near.gameObject.layer) ? "IGNORE" : "collide with")} each other; within 0.15 m: {string.Join(", ", names.ToArray())}");
                }
                SpikeLog.Write($"cmd: hoist: {name} (layer {LayerMask.LayerToName(h.gameObject.layer)}, collider {(hc != null ? $"{hc.GetType().Name} enabled {hc.enabled} trigger {hc.isTrigger} size {hc.bounds.size}" : "none")}, active {h.gameObject.activeInHierarchy}): nearest {pointInfo}");
            }
        }

        // The car's engine mounts (sub frame's _Motor/Trigger_motor1..3) and the block's points each waits for (its
        // Assembly FSM's Trigger: _Trigger1..3), once the sub frame is on.
        static bool Mounts(Transform car, out Transform[] mounts, out Transform[] points)
        {
            mounts = new Transform[3];
            points = new Transform[3];
            for (int i = 0; i < 3; i++)
            {
                mounts[i] = FindDeep(car, "Trigger_motor" + (i + 1));
                PlayMakerFSM assembly = null;
                if (mounts[i] != null)
                    foreach (var f in mounts[i].GetComponents<PlayMakerFSM>()) if (f.FsmName == "Assembly") assembly = f;
                var point = assembly != null ? assembly.FsmVariables.FindFsmGameObject("Trigger") : null;
                if (point == null || point.Value == null) return false;
                points[i] = point.Value.transform;
            }
            return true;
        }

        static Vector3 Middle(Transform[] ts)
        {
            var sum = Vector3.zero;
            foreach (var t in ts) sum += t.position;
            return sum / ts.Length;
        }

        // Each mount point's height above its mount and how far off it is across, for the log.
        static string MountGaps(Transform[] mounts, Transform[] points)
        {
            var parts = new string[mounts.Length];
            for (int i = 0; i < mounts.Length; i++)
            {
                var d = points[i].position - mounts[i].position;
                parts[i] = $"{i + 1}: {d.y:0.000} m up, {new Vector3(d.x, 0f, d.z).magnitude:0.000} m across";
            }
            return string.Join("; ", parts);
        }

        static string Shape(Collider c)
        {
            if (c == null) return "no collider";
            var s = c as SphereCollider;
            return $"{c.GetType().Name} {(s != null ? $"r {s.radius:0.000} at {s.center}" : "")} enabled {c.enabled} trigger {c.isTrigger} scale {c.transform.lossyScale} body {(c.attachedRigidbody != null ? c.attachedRigidbody.name : "none")}";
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

        // The lowest point of t's solid colliders, as a world y, from each collider's own shape through its transform as it is
        // now. Collider.bounds would still hold the spot t was moved from until physics runs.
        static float Bottom(Transform t)
        {
            float bottom = float.MaxValue;
            foreach (var c in t.GetComponentsInChildren<Collider>())
            {
                if (c.isTrigger || !c.enabled) continue;
                Bounds local;
                if (!LocalBounds(c, out local)) { bottom = Mathf.Min(bottom, c.bounds.min.y); continue; }
                var m = c.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y, (i & 4) == 0 ? local.min.z : local.max.z);
                    bottom = Mathf.Min(bottom, m.MultiplyPoint3x4(corner).y);
                }
            }
            return bottom < float.MaxValue ? bottom : t.position.y;
        }

        static bool LocalBounds(Collider c, out Bounds b)
        {
            var box = c as BoxCollider;
            if (box != null) { b = new Bounds(box.center, box.size); return true; }
            var sphere = c as SphereCollider;
            if (sphere != null) { b = new Bounds(sphere.center, Vector3.one * sphere.radius * 2f); return true; }
            var capsule = c as CapsuleCollider;
            if (capsule != null)
            {
                var size = Vector3.one * capsule.radius * 2f;
                size[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2f);
                b = new Bounds(capsule.center, size);
                return true;
            }
            var mesh = c as MeshCollider;
            if (mesh != null && mesh.sharedMesh != null) { b = mesh.sharedMesh.bounds; return true; }
            b = default(Bounds);
            return false;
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
