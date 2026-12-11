using System;
using UnityEngine;

namespace PerkeleRim.Game
{
    // On the Satsuma's body while the full build runs (SatsumaParts.AssembleAllSteps, satsuma full/ready): a jump in the
    // body's speed or spin (BuildGuard.Blowup: a part snapped in inside something, the solver throwing the car at 86 m/s)
    // has the car put back where it last stood still, its velocities and those of everything hanging on it zeroed, and held
    // kinematic for a few physics steps (longer each time it trips: BuildGuard.HoldFor), then let go; past BuildGuard.MaxTrips
    // it stays held for the rest of the build. Logged with what the build was doing. Never while the car is kinematic for
    // something else (the jack, the bay's stand), and gone once the build stops stepping (a coroutine stopped from outside
    // never runs its finally), saying so and handing its trips back through Gone.
    public class BlowupGuard : MonoBehaviour
    {
        public Action<string> Log;
        public Func<string> Doing;
        public Func<bool> Building;
        public Action<int> Gone;
        public int Trips;
        // Held for a while after a trip: the build waits before it jacks the car or lets it down.
        public bool Holding => holding > 0;

        Rigidbody body;
        float lastSpeed, lastSpin;
        Vector3 lastAt;
        Quaternion lastTurn;
        bool seen, ours, stuck;
        int holding;
        float nextLog;

        void Awake() { body = GetComponent<Rigidbody>(); }

        void FixedUpdate()
        {
            if (Building != null && !Building())
            {
                if (Log != null) Log($"satsuma: full: blowup guard: off, the build stopped stepping (tripped {Trips} times)");
                Destroy(this);
                return;
            }
            if (body == null) return;
            if (stuck)
            {
                // Past MaxTrips: held in place whenever nothing else holds it (the jack takes it over: HandOver; let down
                // onto its wheels, it is held again there).
                if (!body.isKinematic) { body.isKinematic = true; ours = true; }
                return;
            }
            if (holding > 0)
            {
                if (--holding == 0 && ours) { body.isKinematic = false; ours = false; }
                return;
            }
            if (body.isKinematic) { seen = false; return; }
            float speed = body.velocity.magnitude, spin = body.angularVelocity.magnitude;
            if (seen && BuildGuard.Blowup(lastSpeed, lastSpin, speed, spin))
            {
                Trips++;
                Hold(speed, spin);
                return;
            }
            seen = true;
            lastSpeed = speed;
            lastSpin = spin;
            lastAt = body.position;
            lastTurn = body.rotation;
        }

        void Hold(float speed, float spin)
        {
            var moved = Vector3.Distance(body.position, lastAt);
            foreach (var b in GetComponentsInChildren<Rigidbody>())
            {
                if (b == null || b.isKinematic) continue;
                b.velocity = Vector3.zero;
                b.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            ours = true;
            body.position = lastAt;
            body.rotation = lastTurn;
            float fromSpeed = lastSpeed, fromSpin = lastSpin;
            // Let go from the pose it last stood still in, at rest: the first step after is checked against standing still,
            // so a car thrown again at once trips again instead of being taken as its new pose.
            lastSpeed = 0f;
            lastSpin = 0f;
            string doing = Doing != null ? Doing() : "?";
            if (Trips > BuildGuard.MaxTrips)
            {
                stuck = true;
                if (Log != null)
                    Log($"satsuma: full: blowup guard: tripped {Trips} times, the last while {doing}: the car held still for the rest of the build");
                return;
            }
            holding = BuildGuard.HoldFor(Trips);
            if (Time.realtimeSinceStartup >= nextLog && Log != null)
            {
                nextLog = Time.realtimeSinceStartup + 1f;
                Log($"satsuma: full: blowup guard: the car at {speed:0.0} m/s, {spin:0.0} rad/s (from {fromSpeed:0.0} m/s, {fromSpin:0.0} rad/s a step before, " +
                    $"{moved:0.00} m moved) while {doing}: put back, held {holding} steps (trip {Trips})");
            }
        }

        // Held still for the rest of the build and by this guard: the caller (the jack) takes the kinematic car over, and the
        // guard holds it again once it is let go.
        public bool HandOver()
        {
            if (!stuck || !ours || body == null || !body.isKinematic) return false;
            ours = false;
            return true;
        }

        void OnDestroy()
        {
            if (ours && body != null) body.isKinematic = false;
            if (Gone != null) Gone(Trips);
        }
    }
}
