using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // The joints hanging parts on a vehicle held unbreakable for a moment (Game/VehicleTune's brace), and the break force
    // and torque each had, which they get back once it is over. Unity-free, so the tests cover it; T is the joint.
    //
    // Physics.IgnoreCollision on a car's colliders (VehicleTune's ClearParts: its low colliders made to pass through
    // the island's chunks, and back) has PhysX filter the car's shapes again, and the next physics step or two puts a
    // spike through the joints hanging parts on it: the battery's (MSC breaks it at 400) broke at 1.1e9 with nothing
    // hitting it, a fitted battery fell through the floor when Skyrim took the player back. Each batch braces them
    // first; the spike is over long before the brace ends.
    public sealed class JointBrace<T> where T : class
    {
        public const float Seconds = 0.5f;  // physics time each brace lasts, from the last batch

        sealed class Entry
        {
            public float Force, Torque;  // what the joint had before the brace
        }

        readonly Dictionary<T, Entry> entries = new Dictionary<T, Entry>();
        float until = float.NaN;

        public int Count => entries.Count;
        public bool Active => !float.IsNaN(until);

        // Braces the joint from now until Seconds after now (a later batch pushes the end of every brace on), with
        // force and torque as the joint has them now; sets them to unbreakable. One already unbreakable (someone
        // else's hold: SatsumaHold, DeathGuard's driver seat) is braced too, and gets that back: if its hold lets go
        // meanwhile (SatsumaHold putting MSC's values back as Skyrim takes the player), Keep holds it on through the
        // brace. A value under Unbreakable on a joint already braced is the joint's own, set meanwhile: that goes back
        // later. False when the joint was unbreakable already (nothing to set).
        public bool Brace(T joint, float now, ref float force, ref float torque)
        {
            if (joint == null) throw new ArgumentNullException(nameof(joint));
            until = float.IsNaN(until) ? now + Seconds : Math.Max(until, now + Seconds);
            if (!entries.TryGetValue(joint, out var e))
            {
                e = new Entry { Force = force, Torque = torque };
                entries.Add(joint, e);
            }
            if (force >= JointHold<T>.Unbreakable && torque >= JointHold<T>.Unbreakable) return false;
            if (force < JointHold<T>.Unbreakable) e.Force = force;
            if (torque < JointHold<T>.Unbreakable) e.Torque = torque;
            force = torque = float.PositiveInfinity;
            return true;
        }

        // Hands a braced joint over to another hold (SatsumaHold holding it from now on, or settling its car): what it
        // had before the brace, and nothing put back for it when the brace ends. Not held again here if that hold lets
        // go before the brace would have ended (a bolt out again): that is at least a step after the batch, the spike's
        // over by then. False for a joint not braced here.
        public bool Forget(T joint, out float force, out float torque)
        {
            force = torque = 0f;
            if (joint == null || !entries.TryGetValue(joint, out var e)) return false;
            force = e.Force;
            torque = e.Torque;
            entries.Remove(joint);
            return true;
        }

        // Every frame: once the brace is over, puts each joint's break force and torque back (put: the joint, force,
        // torque; the caller keeps a value set meanwhile, JointHold.Back) and forgets them all. Returns how many were
        // put back, 0 while it lasts.
        public int Tick(float now, Action<T, float, float> put)
        {
            if (float.IsNaN(until) || now < until) return 0;
            int n = 0;
            foreach (var pair in entries)
            {
                put(pair.Key, pair.Value.Force, pair.Value.Torque);
                n++;
            }
            entries.Clear();
            until = float.NaN;
            return n;
        }

        // While it lasts, each frame for each braced joint (Joints), with force and torque as the joint has them now:
        // a value someone set meanwhile (MSC: a bolt turned; SatsumaHold putting MSC's back as Skyrim takes the player)
        // is what goes back later, and the joint is held again. True when it set them.
        public bool Keep(T joint, ref float force, ref float torque)
        {
            if (joint == null || !entries.TryGetValue(joint, out var e)) return false;
            if (force >= JointHold<T>.Unbreakable && torque >= JointHold<T>.Unbreakable) return false;
            if (force < JointHold<T>.Unbreakable) e.Force = force;
            if (torque < JointHold<T>.Unbreakable) e.Torque = torque;
            force = torque = float.PositiveInfinity;
            return true;
        }

        public IEnumerable<T> Joints => entries.Keys;
    }
}
