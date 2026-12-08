using System;
using HutongGames.PlayMaker;
using UnityEngine;

namespace PerkeleRim.Game
{
    // MSC's floor jack moved by MSC's hand never pumps or lets down. MSC's hand takes the jack with a left click on its
    // body (Hand :: PickUp, "Tool picked": a joint drags it) and lets go of it with a left or right click; its handle
    // (ITEMS/floor jack(itemx)/Trigger :: Use) pumps the lift 1.5 cm on a left click and lets it down on a right one
    // (docs/FSM_MAP.md, "The floor jack and the engine hoist"). The handle sticks up over the body, so the click that
    // takes the jack can go through the handle's trigger as well (the hand's pick looks past it), and while it is held
    // the click that lets go easily lands on the handle: either pumps the jack, and a raised jack can't be taken again
    // ("LOWER JACK FULLY TO MOVE"; seen in the 0.3 playtest). So while the hand holds the jack its handle's trigger is
    // off, and a pump that came with the click that took it is let down again at once (its Use FSM's own Down state).
    public class JackHandle
    {
        const string UseFsm = "Use";
        const float FindEvery = 5f;
        const float Settled = 0.3f;  // Y unchanged this long, s: no click of the moment has pumped it

        readonly Action<string> log;
        GameObject jack;
        Collider handle;
        PlayMakerFSM use;
        FsmFloat pumped;      // Use's Y: where the handle's clicks send the lift (0 to 0.38)
        float pumpedBefore;   // Y last settled while the hand didn't hold it (the hand takes it a few frames after the click)
        float lastPumped = float.NaN, pumpedChangedAt;
        bool held, handleOff;
        float nextFind;

        public JackHandle(Action<string> log)
        {
            this.log = log;
        }

        // MSC's hand holds that tool (the jack, the hoist): its PickUp FSM in "Tool picked" with it.
        public static bool InHand(GameObject tool)
        {
            var hand = PocketLink.PickUp();
            if (hand == null || tool == null || hand.ActiveStateName != "Tool picked") return false;
            var picked = hand.FsmVariables.FindFsmGameObject("PickedObject");
            return picked != null && picked.Value != null
                && (picked.Value == tool || picked.Value.transform.IsChildOf(tool.transform));
        }

        // Every LateUpdate (after MSC's FSMs took the frame's clicks). playing: MSC has the player.
        public void Update(bool playing)
        {
            if (!playing || !Found())
            {
                Let();
                held = false;
                return;
            }
            float time = Time.realtimeSinceStartup;
            if (pumped != null && pumped.Value != lastPumped)
            {
                lastPumped = pumped.Value;
                pumpedChangedAt = time;
            }
            bool now = InHand(jack);
            bool taken = now && !held, letGo = !now && held;
            held = now;  // before anything below can throw, so it runs once a grab
            if (taken)
            {
                handle.enabled = false;
                handleOff = true;
                if (pumped != null && pumped.Value > pumpedBefore + 0.001f) LetDown();
                else log("tools: floor jack taken by MSC's hand, its handle off until the hand lets go");
            }
            else if (letGo)
            {
                Let();
                log("tools: floor jack let go by MSC's hand, its handle on again");
            }
            // A raised jack can't be taken (CheckLift tags it DontPickThis above 0.01, 30 ms after a pump), so a rise
            // since Y last settled can only be the click that took it.
            if (!held && pumped != null && time - pumpedChangedAt >= Settled) pumpedBefore = pumped.Value;
        }

        // The click that took it pumped it too: down again, as a right click on the handle does.
        void LetDown()
        {
            var down = use.Fsm.GetState("Down");
            if (down == null || SaveSync.SwitchState == null)
            {
                log($"tools: floor jack taken by MSC's hand; the click also pumped it ({pumped.Value:0.###}) and its Use FSM has no Down to let it down with");
                return;
            }
            try
            {
                SaveSync.SwitchState.Invoke(use.Fsm, new object[] { down });
                log($"tools: floor jack taken by MSC's hand; the click also pumped it ({pumped.Value:0.###}), let down again");
            }
            catch (Exception ex)
            {
                log($"tools: floor jack taken by MSC's hand; letting down the pump of that click failed: {ex.GetBaseException().Message}");
            }
        }

        // The handle's trigger on again, if this turned it off.
        void Let()
        {
            if (handleOff && handle != null) handle.enabled = true;
            handleOff = false;
        }

        bool Found()
        {
            if (jack != null && handle != null && use != null) return true;
            float now = Time.realtimeSinceStartup;
            if (now < nextFind) return false;
            nextFind = now + FindEvery;
            jack = GarageMover.FindTool(SatsumaBay.FloorJack);
            var trigger = jack != null ? jack.transform.Find("Trigger") : null;
            handle = trigger != null ? trigger.GetComponent<Collider>() : null;
            use = null;
            if (trigger != null)
                foreach (var f in trigger.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == UseFsm) use = f;
            pumped = use != null ? use.FsmVariables.FindFsmFloat("Y") : null;
            pumpedBefore = pumped != null ? pumped.Value : 0f;
            lastPumped = float.NaN;
            handleOff = false;
            return jack != null && handle != null && use != null;
        }
    }
}
