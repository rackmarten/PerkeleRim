using System;
using System.Collections.Generic;
using UnityEngine;

namespace PerkeleRim.Spike
{
    // "trace <seconds> <words>": for a while, every change to a part on the car (the first rigidbody whose path has every
    // word, door left(Clone)) logged frame by frame: its parent, its joints and their break forces, how many of its bolts
    // are switched on, its FSMs' states, whether it and the car are kinematic; and what touches it (each collision's
    // other collider and speed, a joint breaking and with what force), with where the player is. For a part that leaves
    // the car between two scenario steps with nobody touching it.
    public sealed class PartTrace : MonoBehaviour
    {
        float until;
        Transform player;
        Rigidbody car;
        string last;

        public static void Begin(string text)
        {
            var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            float seconds;
            if (words.Length < 2 || !float.TryParse(words[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds))
            { SpikeLog.Write("cmd: trace <seconds> <words in a part's path>"); return; }
            // The shortest path that has every word: the part itself, not a body below it.
            Rigidbody found = null;
            int shortest = int.MaxValue;
            foreach (var body in FindObjectsOfType<Rigidbody>())
            {
                var path = Path(body.transform);
                bool all = true;
                for (int i = 1; i < words.Length; i++) all &= path.IndexOf(words[i], StringComparison.OrdinalIgnoreCase) >= 0;
                if (all && path.Length < shortest) { found = body; shortest = path.Length; }
            }
            if (found == null) { SpikeLog.Write($"cmd: trace: no rigidbody with '{string.Join(" ", words, 1, words.Length - 1)}' in its path"); return; }
            var trace = found.GetComponent<PartTrace>() ?? found.gameObject.AddComponent<PartTrace>();
            trace.until = Time.realtimeSinceStartup + seconds;
            trace.player = GameObject.Find("PLAYER")?.transform;
            // The Satsuma's body, whether "freeze" holds it: the part may still be in MSC's hand as the trace starts.
            var satsuma = GameObject.Find("SATSUMA(557kg, 248)");
            trace.car = satsuma != null ? satsuma.GetComponent<Rigidbody>() : null;
            trace.last = null;
            trace.enabled = true;
            SpikeLog.Write($"cmd: trace: {Path(found.transform)} for {seconds:0.#} s");
        }

        void FixedUpdate() => Check("physics");

        void Update()
        {
            Check("frame");
            if (Time.realtimeSinceStartup > until)
            {
                SpikeLog.Write($"trace: done, {State()}");
                enabled = false;
            }
        }

        void Check(string when)
        {
            var now = State();
            if (now == last) return;
            last = now;
            SpikeLog.Write($"trace: ({when} {Time.frameCount}) {now}{Where()}");
        }

        string State()
        {
            var parts = new List<string>();
            parts.Add("in " + (transform.parent != null ? transform.parent.name : "nothing"));
            foreach (var j in GetComponents<Joint>())
                parts.Add($"{j.GetType().Name} to {(j.connectedBody != null ? j.connectedBody.name : "the world")} bf {j.breakForce:0}");
            int bolts = 0, on = 0;
            foreach (var f in GetComponentsInChildren<PlayMakerFSM>(true))
                if (f.FsmName == "Screw") { bolts++; if (f.gameObject.activeInHierarchy) on++; }
            parts.Add($"bolts {on}/{bolts} on");
            foreach (var f in GetComponents<PlayMakerFSM>())
                parts.Add($"{f.FsmName} {(f.enabled ? f.ActiveStateName : "off")}");
            var body = GetComponent<Rigidbody>();
            if (body != null) parts.Add(body.isKinematic ? "kinematic" : "dynamic");
            if (car != null) parts.Add(car.isKinematic ? "car held" : "car free");
            return string.Join(", ", parts.ToArray());
        }

        string Where()
        {
            var body = GetComponent<Rigidbody>();
            return $"; at {transform.position}, {(body != null ? body.velocity.magnitude : 0f):0.00} m/s, player at {(player != null ? player.position.ToString() : "?")}";
        }

        void OnCollisionEnter(Collision c)
        {
            if (!enabled) return;
            SpikeLog.Write($"trace: hit by {Path(c.collider.transform)} (layer {LayerMask.LayerToName(c.collider.gameObject.layer)}) at {c.relativeVelocity.magnitude:0.00} m/s{Where()}");
        }

        // Logged after the trace is over too: a part's joint breaking later is worth a line whenever it happens.
        void OnJointBreak(float force)
        {
            SpikeLog.Write($"trace: a joint broke at {force:0} (frame {Time.frameCount}){Where()}");
        }

        static string Path(Transform t) => PerkeleRim.Game.ItemLink.Path(t);
    }
}
