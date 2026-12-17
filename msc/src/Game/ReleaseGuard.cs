using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace PerkeleRim.Game
{
    // Every state of MSC's FSMs that waits for a mouse button to be let go (a GetMouseButtonUp with an event: the
    // Satsuma's IgnitionSatsuma :: UseNew "Motor starting", a door's "Open door"), watched while Skyrim has handed the
    // player to MSC: one that was entered with the button down and still waits after it was let go missed the
    // release (MissedRelease), and gets the event the release would have sent. The playtest's key cranked on with
    // MSC's IGNITION prompt up wherever the player looked. Found once a scene, when first handed over
    // (an FSM that comes later, a spawned item's, isn't watched); one not started yet (its object off, or a
    // prefab's) can't have its actions read, so it is looked at again every RetryEvery seconds until it can.
    sealed class ReleaseGuard
    {
        sealed class Waiting
        {
            public PlayMakerFSM Fsm;
            public FsmState State;
            public KeyCode Button;
            public FsmEvent Event;
            public readonly MissedRelease Release = new MissedRelease();
        }

        const float RetryEvery = 2f;

        readonly System.Action<string> log;
        readonly List<Waiting> waiting = new List<Waiting>();
        readonly List<PlayMakerFSM> notStarted = new List<PlayMakerFSM>();
        float retryAt;
        GameObject marker;  // made with the scene's list, gone with the scene: a load (the same GAME scene again too) finds them afresh

        public ReleaseGuard(System.Action<string> log) { this.log = log; }

        public void Step(bool handedOver)
        {
            if (!handedOver || !InputShim.Active) return;
            if (marker == null) Find();
            else if (notStarted.Count > 0 && Time.realtimeSinceStartup >= retryAt) Retry();
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var w = waiting[i];
                if (w.Fsm == null) { waiting.RemoveAt(i); continue; }  // destroyed (an item eaten, a part swapped)
                // Off (its object or the FSM itself), it hears nothing: as it was until it runs again, the release it
                // missed meanwhile counted then.
                if (!w.Fsm.enabled || !w.Fsm.gameObject.activeInHierarchy) continue;
                if (!w.Release.Step(w.Fsm.Fsm.ActiveState == w.State, InputShim.Keys.Contains(w.Button))) continue;
                log($"input: {Path(w.Fsm.transform)} :: {w.Fsm.FsmName} still in {w.State.Name} after its button was let go, sent {w.Event.Name}");
                w.Fsm.Fsm.Event(w.Event);
            }
        }

        void Find()
        {
            marker = new GameObject("PerkeleRim.ReleaseGuard") { hideFlags = HideFlags.HideInHierarchy };
            waiting.Clear();
            notStarted.Clear();
            float start = Time.realtimeSinceStartup;
            int fsms = 0;
            foreach (PlayMakerFSM fsm in Resources.FindObjectsOfTypeAll(typeof(PlayMakerFSM)))
            {
                fsms++;
                Read(fsm);
            }
            retryAt = Time.realtimeSinceStartup + RetryEvery;
            log($"input: {waiting.Count} of MSC's states wait for a mouse button to be let go, in {fsms} FSMs ({notStarted.Count} not started yet), found in {(Time.realtimeSinceStartup - start) * 1000f:0} ms");
        }

        void Retry()
        {
            retryAt = Time.realtimeSinceStartup + RetryEvery;
            var again = notStarted.ToArray();
            notStarted.Clear();
            int before = waiting.Count;
            foreach (var fsm in again) Read(fsm);
            if (waiting.Count > before) log($"input: {waiting.Count - before} more states wait for a mouse button to be let go, in FSMs started since");
        }

        // A state's actions are read on first use, which needs its FSM started (initialized): before, it throws.
        void Read(PlayMakerFSM fsm)
        {
            if (fsm == null || fsm.gameObject == null || fsm.Fsm == null) return;
            if (!fsm.Fsm.Initialized) { notStarted.Add(fsm); return; }
            if (fsm.FsmStates == null) return;
            try
            {
                foreach (var state in fsm.FsmStates)
                {
                    if (state == null || state.Fsm == null || state.Actions == null) continue;
                    foreach (var action in state.Actions)
                    {
                        // MSC's GetMouseButtonUp checks every frame (OnUpdate, no everyFrame switch), so the state
                        // leaves on the frame the button comes up whatever else it runs: one still in it missed that.
                        var up = action as GetMouseButtonUp;
                        if (up == null || !up.Enabled || up.sendEvent == null || string.IsNullOrEmpty(up.sendEvent.Name)) continue;
                        waiting.Add(new Waiting { Fsm = fsm, State = state, Button = KeyCode.Mouse0 + (int)up.button, Event = up.sendEvent });
                    }
                }
            }
            catch (System.Exception e)
            {
                log($"input: {fsm.name} :: {fsm.FsmName} couldn't be read ({e.GetType().Name}), not watched");
            }
        }

        static string Path(Transform t)
        {
            var path = t.name;
            for (int i = 0; i < 2 && t.parent != null; i++) { t = t.parent; path = t.name + "/" + path; }
            return path;
        }
    }
}
