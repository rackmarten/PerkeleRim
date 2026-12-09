using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The Satsuma's bolted parts held on while Skyrim has handed the player to MSC (DeathGuard runs it with the driver
    // seats). Skyrim's roads are rougher than MSC's, and a built Satsuma shook its parts off on every bump: a part
    // whose bolts are all the way in has its joint held unbreakable (JointHold, which also decides "all the way in"),
    // one with a bolt even partly out keeps the break force MSC set from its bolts and still comes off on a hard hit.
    // Crashes no longer knock a bolted part off. MSC mounts most parts with a HingeJoint; the latch joints next to that
    // mount (the FixedJoints a door's Use FSM adds to keep it shut or open) are MSC's own and never held. MSC's break forces go back on as Skyrim takes the player back, and
    // before MSC saves (its SAVEGAME event), so its save is as MSC would have it.
    public static class SatsumaHold
    {
        sealed class Part
        {
            public Joint Joint;
            public string Name;
            public FsmFloat Tightness, Full;  // its BoltCheck's Tightness and BoltedYES
            public readonly List<FsmInt> Stages = new List<FsmInt>();  // its own bolts' Screw stages
            public bool AgainLogged;
        }

        static readonly JointHold<Joint> hold = new JointHold<Joint>();
        static readonly List<Part> parts = new List<Part>();
        static readonly HashSet<Joint> known = new HashSet<Joint>();  // seen by Seen this handover, parts or not
        static readonly List<int> stages = new List<int>();
        static readonly List<string> held = new List<string>(), letGo = new List<string>();
        static Action<string> log;
        static bool saved;  // MSC saved: held no more until the next handover, or until that Satsuma is gone (a new scene)
        static Transform savedCar;

        // Starts or ends a handover: MSC's break forces back on every held joint, then nothing held until Seen finds
        // the parts again.
        public static void Hold(bool on, Action<string> logTo)
        {
            log = logTo;
            Release(on ? "a new handover" : "Skyrim took the player back");
            saved = false;
        }

        // MSC is saving its game (SAVEGAME): its own break forces back on for the save, and held no more this handover.
        public static void Saving()
        {
            if (saved) return;
            foreach (var p in parts)
                if (p.Joint != null) { savedCar = p.Joint.transform.root; break; }
            saved = savedCar != null;  // nothing held, nothing to keep from coming back
            Release("MSC saves its game");
        }

        // A joint DeathGuard's scan found (every active joint, every few seconds): a part on the Satsuma with a
        // BoltCheck at or above it is watched from now on.
        public static void Seen(Joint joint)
        {
            if (saved || joint == null || known.Contains(joint)) return;
            var root = joint.transform.root;
            if (root.name != SatsumaModel.ObjectName || joint.transform == root) return;
            // A latch, not a mount: MSC mounts most parts with a HingeJoint, and any other joint next to that mount is a
            // latch its FSMs add and break (a door's Use FSM adds a FixedJoint to hold it shut or wide open; closing pushes
            // it until the open latch, torque 140, breaks, so a held one kept the door open for good). They stay MSC's.
            if (!(joint is HingeJoint) && joint.GetComponent<HingeJoint>() != null) return;
            known.Add(joint);
            // The part the joint hangs: the nearest object at or above it with a BoltCheck, unless an object with a
            // Removal FSM (a part with no bolts of its own) comes first. Not the driver's seat, DeathGuard's own
            // (HoldSeats), nor anything of the player's seated in it.
            Transform owner = null;
            for (var t = joint.transform; t != null && t != root; t = t.parent)
                if (t.name == "DriverHeadPivot" || t.name == "PLAYER") return;
            for (var t = joint.transform; t != null && t != root && owner == null; t = t.parent)
            {
                bool removal = false;
                foreach (var fsm in t.GetComponents<PlayMakerFSM>())
                {
                    if (fsm.FsmName == "BoltCheck") owner = t;
                    else if (fsm.FsmName == "Removal") removal = true;
                }
                if (owner == null && removal) return;
            }
            if (owner == null) return;
            var part = new Part { Joint = joint, Name = owner == joint.transform ? joint.name : $"{owner.name}/{joint.name}" };
            var check = PartLink.ReadBolts(owner.gameObject, part.Stages);
            part.Tightness = check.FsmVariables.FindFsmFloat("Tightness");
            part.Full = check.FsmVariables.FindFsmFloat("BoltedYES");
            parts.Add(part);
        }

        // The car was moved or let go and settles (VehicleLink: its call, its ground hold letting go): every joint MSC can
        // break that hangs a part on it is held unbreakable until Settled (JointHold.Settle), tight or not. MSC breaks a
        // part with every bolt out at 0, and waking the car shook those off. Keep lets them go once it has settled, and
        // Saving and the hand-back put MSC's values back as for the bolted ones. Not while MSC's values are back for its
        // save (saved), nor outside a handover. Returns how many joints are held for it.
        public static int Settle(Transform car)
        {
            if (saved || !DeathGuard.Active || car == null) return 0;
            int n = 0;
            foreach (var joint in car.GetComponentsInChildren<Joint>())
            {
                var other = joint.connectedBody;
                if (joint.transform == car || other == null || !other.transform.IsChildOf(car)) continue;  // a tow, the world
                if (!(joint is HingeJoint) && joint.GetComponent<HingeJoint>() != null) continue;  // a latch (Seen): MSC's
                bool player = false;
                for (var t = joint.transform; t != null && t != car && !player; t = t.parent)
                    player = t.name == "DriverHeadPivot" || t.name == "PLAYER";
                if (player) continue;
                Seen(joint);  // a part with bolts: watched from now on
                if (parts.Find(p => p.Joint == joint) == null)
                {
                    known.Add(joint);
                    parts.Add(new Part { Joint = joint, Name = joint.name });  // no BoltCheck: never tight, held only to settle
                }
                // Held unbreakable for a moment by VehicleTune's brace (its colliders filtered again): taken over here, or
                // the brace would put MSC's value back while the car still settles.
                TakeOverBrace(joint);
                float force = joint.breakForce, torque = joint.breakTorque;
                if (!hold.Settle(joint, ref force, ref torque)) continue;
                joint.breakForce = force;
                joint.breakTorque = torque;
                n++;
            }
            return n;
        }

        // The car has settled (or is held still again): what was held only for that breaks as MSC has it again, at once
        // (the car has just been put to sleep: let go a frame later, something could have woken it meanwhile).
        public static void Settled()
        {
            hold.Settled();
            if (DeathGuard.Active) Keep();
        }

        // Every frame while handed over, after MSC's scripts and before the next physics step: MSC sets a part's break
        // force again whenever one of its bolts turns, so the hold goes back on each time.
        public static void Keep()
        {
            if (saved && savedCar == null) saved = false;  // MSC loaded its scene again (quit to the menu and back)
            if (saved) return;
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                var p = parts[i];
                if (p.Joint == null)
                {
                    // Taken off (MSC's Remove part destroys the joint), or broken before it was bolted tight.
                    hold.Forget(p.Joint);
                    known.Remove(p.Joint);
                    parts.RemoveAt(i);
                    continue;
                }
                stages.Clear();
                foreach (var s in p.Stages) stages.Add(s.Value);
                bool tight = JointHold<Joint>.AllTight(p.Tightness != null ? p.Tightness.Value : 0f, p.Full != null ? p.Full.Value : 0f, stages);
                float force = p.Joint.breakForce, torque = p.Joint.breakTorque;
                var change = hold.Keep(p.Joint, tight, ref force, ref torque);
                if (change == JointHold<Joint>.Change.None) continue;
                // Held from now on, or again: one VehicleTune's brace holds too is this hold's alone from now on, or the
                // brace ending would put back what the part had before it (a bolt tightened meanwhile) or, for one this
                // hold first saw braced, leave it breakable for a step.
                if (change != JointHold<Joint>.Change.LetGo) TakeOverBrace(p.Joint);
                p.Joint.breakForce = force;
                p.Joint.breakTorque = torque;
                hold.Wanted(p.Joint, out force, out torque);
                if (change == JointHold<Joint>.Change.Held) held.Add($"{p.Name} {Value(force)}/{Value(torque)}");
                else if (change == JointHold<Joint>.Change.LetGo) letGo.Add($"{p.Name} {Value(force)}/{Value(torque)}");
                else if (!p.AgainLogged)
                {
                    p.AgainLogged = true;
                    log($"death: MSC set the Satsuma's {p.Name} to break at {Value(force)}/{Value(torque)}, held unbreakable again");
                }
            }
            if (held.Count > 0)
                log($"death: the Satsuma's bolted parts held on unbreakable ({held.Count}; MSC's break force/torque, put back later): {string.Join(", ", held.ToArray())}");
            if (letGo.Count > 0)
                log($"death: the Satsuma's parts with a bolt out (or held only while it settled) break as MSC has them again ({letGo.Count}): {string.Join(", ", letGo.ToArray())}");
            held.Clear();
            letGo.Clear();
        }

        // A joint VehicleTune's brace holds unbreakable, handed over to this hold (JointHold.TakeOver): the brace puts
        // nothing back for it when it ends.
        static void TakeOverBrace(Joint joint)
        {
            float force, torque;
            if (VehicleTune.Unbrace(joint, out force, out torque)) hold.TakeOver(joint, force, torque);
        }

        static void Release(string why)
        {
            var back = new List<string>();
            int n = hold.Release((joint, force, torque) =>
            {
                if (joint == null) return;
                joint.breakForce = JointHold<Joint>.Back(joint.breakForce, force);
                joint.breakTorque = JointHold<Joint>.Back(joint.breakTorque, torque);
                back.Add($"{joint.name} {Value(joint.breakForce)}/{Value(joint.breakTorque)}");
            });
            parts.Clear();
            known.Clear();
            if (n > 0 && log != null)
                log($"death: {why}: the Satsuma's held parts break as MSC has them again ({back.Count}): {string.Join(", ", back.ToArray())}");
        }

        static string Value(float v) => v >= JointHold<Joint>.Unbreakable ? "inf" : v.ToString("0");
    }
}
