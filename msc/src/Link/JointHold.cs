using System;
using System.Collections.Generic;

namespace PerkeleRim
{
    // Joints held unbreakable while Skyrim has handed the player to MSC (Game/DeathGuard), and the break force and
    // torque MSC wants for each, which they get back when Skyrim takes the player again or MSC saves. Unity-free, so
    // the tests cover it; T is the joint.
    //
    // The Satsuma's parts hang on the car by joints whose break force MSC sets from their bolts (BoltCheck: Tightness
    // x 1000 at BoltedYES: a door at 32 breaks at 32000). Skyrim's roads are rougher than MSC's, and a built Satsuma shook its parts off on every
    // bump: a part with every bolt all the way in is held, one with a bolt even partly out keeps MSC's break force
    // and still comes off on a hard hit, as in MSC.
    //
    // A second reason to hold one: its car settling after it was moved or let go (Settle, Settled). MSC breaks a part
    // with every bolt out at 0, so it stays on only while the car sleeps, and waking the car shook it off. One record per
    // joint whatever the reason, so what goes back is MSC's latest value, once, however the hold ends.
    public sealed class JointHold<T> where T : class
    {
        public const float Unbreakable = 1e30f;  // PhysX keeps Mathf.Infinity as float.MaxValue: a value this high is the hold's
        public const int TightStage = 8;          // a bolt's Screw Stage all the way in (0..8)

        public enum Change
        {
            None,       // as it was
            Held,       // held unbreakable from now on
            HeldAgain,  // MSC set a break force again (a bolt turned, its BoltCheck ran): that goes back later, held again now
            LetGo,      // a bolt came out: MSC's break force back on it
        }

        sealed class Entry
        {
            public float Force, Torque;  // what MSC wants
            public bool Held;
            public bool Settling;  // held while its car settles (Settle), tight or not
        }

        readonly Dictionary<T, Entry> entries = new Dictionary<T, Entry>();

        // Every bolt all the way in: MSC's BoltCheck has it bolted (Tightness at BoltedYES or more) and none of its own
        // bolts' Screw stages is short of TightStage. MSC counts a part bolted a few turns short of tight (the door
        // at 28 of 32); a part with no bolts of its own to read goes by its BoltCheck alone.
        public static bool AllTight(float tightness, float boltedYes, IList<int> stages)
        {
            if (boltedYes <= 0f || tightness < boltedYes) return false;
            if (stages != null)
                foreach (var stage in stages)
                    if (stage < TightStage) return false;
            return true;
        }

        public int Count => entries.Count;

        public int HeldCount
        {
            get
            {
                int n = 0;
                foreach (var e in entries.Values) if (e.Held) n++;
                return n;
            }
        }

        public bool Knows(T joint) => joint != null && entries.ContainsKey(joint);

        // What MSC wants the joint to break at (false: not known).
        public bool Wanted(T joint, out float force, out float torque)
        {
            force = torque = 0f;
            if (joint == null || !entries.TryGetValue(joint, out var e)) return false;
            force = e.Force;
            torque = e.Torque;
            return true;
        }

        public bool IsSettling(T joint) => joint != null && entries.TryGetValue(joint, out var e) && e.Settling;

        // Holds the joint while its car settles, with force and torque as the joint has them now; sets them to
        // unbreakable. False, leaving them as they are, for one already unbreakable that isn't known here (someone
        // else's hold: DeathGuard's driver seat).
        public bool Settle(T joint, ref float force, ref float torque)
        {
            if (joint == null) throw new ArgumentNullException(nameof(joint));
            if (!entries.TryGetValue(joint, out var e))
            {
                if (force >= Unbreakable && torque >= Unbreakable) return false;
                e = new Entry { Force = force, Torque = torque };
                entries.Add(joint, e);
            }
            if (force < Unbreakable) e.Force = force;
            if (torque < Unbreakable) e.Torque = torque;
            e.Settling = true;
            e.Held = true;
            force = torque = float.PositiveInfinity;
            return true;
        }

        // A joint another hold had unbreakable for a moment (VehicleTune's brace; force and torque what it had before
        // that), taken over by this one, which then holds it (Keep, Settle): for each half this hold has no value of
        // MSC's for (not known, or first seen while the other held it), the other's is what goes back later. The caller
        // drops the joint from the other hold, so nothing older is put back over this one's. One unknown here and
        // unbreakable in the other too stays as it is (someone else's hold: DeathGuard's driver seat).
        public void TakeOver(T joint, float force, float torque)
        {
            if (joint == null) throw new ArgumentNullException(nameof(joint));
            if (!entries.TryGetValue(joint, out var e))
            {
                if (force >= Unbreakable && torque >= Unbreakable) return;
                entries.Add(joint, new Entry { Force = force, Torque = torque });
                return;
            }
            if (e.Force >= Unbreakable) e.Force = force;
            if (e.Torque >= Unbreakable) e.Torque = torque;
        }

        // The car has settled: Keep lets go of each joint held only for that (LetGo, MSC's value back) at its next call.
        public void Settled()
        {
            foreach (var e in entries.Values) e.Settling = false;
        }

        // Once a frame for each joint, with force and torque as the joint has them now; sets them to what the joint
        // gets: held while tight or settling. A value under Unbreakable is MSC's (first seen, or set again since): that
        // is what goes back later.
        public Change Keep(T joint, bool tight, ref float force, ref float torque)
        {
            if (joint == null) throw new ArgumentNullException(nameof(joint));
            if (!entries.TryGetValue(joint, out var e))
            {
                e = new Entry { Force = force, Torque = torque };
                entries.Add(joint, e);
            }
            bool mscSet = force < Unbreakable || torque < Unbreakable;
            if (force < Unbreakable) e.Force = force;
            if (torque < Unbreakable) e.Torque = torque;
            if (tight || e.Settling)
            {
                var change = !e.Held ? Change.Held : mscSet ? Change.HeldAgain : Change.None;
                e.Held = true;
                force = torque = float.PositiveInfinity;
                return change;
            }
            if (!e.Held) return Change.None;
            e.Held = false;
            force = e.Force;
            torque = e.Torque;
            return Change.LetGo;
        }

        // What a released joint gets: MSC's value as last seen, unless MSC has set its own since (under Unbreakable:
        // a bolt turned in the frame the hold ends), which stays.
        public static float Back(float now, float wanted) => now < Unbreakable ? now : wanted;

        // A joint gone (its part taken off): forgotten, nothing to put back.
        public void Forget(T joint)
        {
            if (joint != null) entries.Remove(joint);
        }

        // Puts MSC's break force and torque back on every held joint (put: the joint, force, torque) and forgets them
        // all. Returns how many were put back.
        public int Release(Action<T, float, float> put)
        {
            int n = 0;
            foreach (var pair in entries)
            {
                if (!pair.Value.Held) continue;
                put(pair.Key, pair.Value.Force, pair.Value.Torque);
                n++;
            }
            entries.Clear();
            return n;
        }
    }
}
