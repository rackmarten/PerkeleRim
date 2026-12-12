using System;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The build's hold on the Satsuma's body (SatsumaParts.HoldUp): Step runs every physics step, before the step, and keeps
    // the body kinematic, upright and where the build wants it, whatever the build's coroutine is doing. A component on
    // the car so it runs in FixedUpdate (an Update re-hold let MSC's own Assemble drop the car for a step) and goes with it.
    public sealed class BuildHold : MonoBehaviour
    {
        public Action Step;

        void FixedUpdate()
        {
            var step = Step;
            if (step != null) step();
        }
    }

    // A let-down's soft release (SatsumaParts.SetDown): the body let go with a high drag that eases back to its own over
    // Seconds of game time, so it sinks onto its springs rather than dropping onto them. A component on the car, so the
    // drag goes back even when the build that let it down is stopped or its owner destroyed.
    public sealed class SoftLanding : MonoBehaviour
    {
        public const float Drag = 10f;       // 1/s, linear and angular
        public const float Seconds = 1f;
        Rigidbody body;
        float drag, angularDrag, from;

        public static void Begin(Rigidbody body)
        {
            if (body == null) return;
            foreach (var old in body.GetComponents<SoftLanding>()) old.Restore();
            var soft = body.gameObject.AddComponent<SoftLanding>();
            soft.body = body;
            soft.drag = body.drag;
            soft.angularDrag = body.angularDrag;
            soft.from = Time.time;
            body.drag = Mathf.Max(body.drag, Drag);
            body.angularDrag = Mathf.Max(body.angularDrag, Drag);
        }

        void FixedUpdate()
        {
            if (body == null) { Destroy(this); return; }
            float t = (Time.time - from) / Seconds;
            if (t >= 1f) { Restore(); return; }
            body.drag = Mathf.Lerp(Mathf.Max(drag, Drag), drag, t);
            body.angularDrag = Mathf.Lerp(Mathf.Max(angularDrag, Drag), angularDrag, t);
        }

        void Restore()
        {
            if (body != null) { body.drag = drag; body.angularDrag = angularDrag; }
            body = null;
            Destroy(this);
        }

        void OnDestroy()
        {
            if (body != null) { body.drag = drag; body.angularDrag = angularDrag; }
        }
    }
}
