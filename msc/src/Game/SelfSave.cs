using System;
using UnityEngine;

namespace PerkeleRim.Game
{
    // MSC writes its own save when Skyrim goes away, the way the SAVE AND QUIT TO MENU sign at its houses does,
    // so a Skyrim quit or crash keeps MSC's game as it was and the next start has nothing to put back.
    //  - Skyrim closed (its plugin detached) or its process ended (a crash, killed): MSC saves, then closes itself.
    //  - Skyrim went back to its main menu (SkyrimMainMenu): MSC saves and stays at its own main menu; the next sign of
    //    Skyrim in a game (LoadReset, MscLoad, an anchor or collision chunk: one is missed while MSC's save stalls its
    //    link) continues MSC's game, and SaveSync's load waits for it as after a start. Skyrim's process ending while
    //    MSC waits there closes MSC.
    // The decisions are SelfSavePlan's (tested); this carries them out in MSC.
    // The player closing MSC itself is MSC's own business: nothing here saves for it (its quit has no save behind it).
    public class SelfSave : MonoBehaviour
    {
        Action<string> log;
        SelfSavePlan plan;
        readonly SkyrimWatch watch = new SkyrimWatch();
        PeerProcess process = new PeerProcess();
        PlayerLink player;
        readonly object audioOwner = new object();
        bool audioHeld;
        bool appQuitting;

        // MSC's main menu load destroys every object, this one and the whole link with it, and MSCLoader's menu
        // setup makes them again. A save that reached the menu finishes as this one goes (OnDestroy) and leaves
        // what the next one needs here (SelfSavePlan.Carry) with Skyrim's process (its handle kept, so a reused id
        // can't stand in for it).
        static SelfSavePlan.Carry? carried;
        static PeerProcess carriedProcess;

        // A save asked for or running: MSC keeps its own time through a Skyrim pause, and no restore pass starts.
        public bool Wants => plan != null && plan.Wants;

        // This main menu is the one MSC waits at after a save here (Skyrim quit to its own menu): SelfSave continues it
        // once Skyrim is in a game again, not the autoload marker (which the dev loop leaves in place).
        public bool OwnsMenu { get; private set; }

        public void Init(Action<string> log)
        {
            this.log = log;
            plan = new SelfSavePlan(log);
            player = GetComponent<PlayerLink>();
            if (carried == null) return;
            var carry = carried.Value;
            carried = null;
            if (plan.Arrive(carry, Time.realtimeSinceStartup, Application.loadedLevelName)) OwnsMenu = true;
            else
            {
                carriedProcess?.Dispose();
                carriedProcess = null;
                return;
            }
            if (carriedProcess != null)
            {
                process.Dispose();
                process = carriedProcess;
                carriedProcess = null;
            }
        }

        void Update()
        {
            var link = LinkHost.Current;
            if (link == null || log == null) return;
            float now = Time.realtimeSinceStartup;
            if (link.IsUp && link.PeerPid != 0) process.Hold(link.PeerPid);
            var gone = watch.Tick(link.IsUp, link.PeerPid, now, process.Exited);
            if (gone != SkyrimWatch.Gone.No)
            {
                log(gone == SkyrimWatch.Gone.Quit
                    ? "save: Skyrim closed, MSC saves its game and closes"
                    : $"save: Skyrim's process ({watch.Pid}) ended without closing its link, MSC saves its game and closes");
                plan.Ask(SelfSavePlan.After.Quit, now);
            }
            if (player == null) player = GetComponent<PlayerLink>();
            bool passRunning = player != null && player.RestorePassRunning;
            var step = plan.Tick(now, Application.loadedLevelName, passRunning, watch.Pid, link.IsUp, process.Exited);
            switch (step)
            {
                case SelfSavePlan.Step.StartSave:
                    log($"save: MSC's own save started ({StartSave()})");
                    break;
                case SelfSavePlan.Step.SaveHereAndMenu:
                    PlayMakerFSM.BroadcastEvent("SAVEGAME");
                    StartCoroutine(MenuSoon());
                    break;
                case SelfSavePlan.Step.LoadMenu:
                    Application.LoadLevel("MainMenu");
                    break;
                case SelfSavePlan.Step.Continue:
                    plan.Continued(MainMenu.Continue(), now);
                    break;
                case SelfSavePlan.Step.Quit:
                    Quit();
                    break;
            }
            // MSC's sound stays as its save sign left it while the save runs: a restore pass ending meanwhile doesn't
            // unmute it (RestoreAudio). Let go once no save is wanted (a save given up).
            if (plan.Wants && !audioHeld) RestoreAudio.Hold(audioOwner);
            else if (!plan.Wants && audioHeld) RestoreAudio.Unmute(audioOwner, log);
            audioHeld = plan.Wants;
        }

        // Skyrim went to its main menu with a game loaded.
        public void OnSkyrimMainMenu()
        {
            log("save: Skyrim went to its main menu, MSC saves its game and waits at its own");
            plan.Ask(SelfSavePlan.After.Menu, Time.realtimeSinceStartup);
        }

        // Skyrim is in a game (loading a save, a new game, its anchor or collision): MSC goes back into its game if a
        // save here left it at its menu. Cheap when it didn't: chunks come every frame. what: for the log. loading: a
        // load (LoadReset, MscLoad) rather than an anchor or a chunk (SelfSavePlan.InGame).
        public void OnSkyrimInGame(string what, bool loading) => plan?.InGame(what, loading);

        // MSC's SAVEGAME went through (DeathGuard).
        public void OnSaveGame()
        {
            if (plan != null && plan.Wants) plan.SaveGameSeen = true;
        }

        // Starts MSC's save: one of its SAVE AND QUIT TO MENU signs taken to the state its click leads to (it mutes the
        // audio, broadcasts SAVEGAME so every FSM writes its ES2 values, then loads the main menu). Without an active one,
        // the same broadcast and menu load done here.
        string StartSave()
        {
            PlayMakerFSM sign = null;
            foreach (var fsm in Resources.FindObjectsOfTypeAll<PlayMakerFSM>())
            {
                if (fsm == null || fsm.FsmName != "Button" || fsm.gameObject.name != "SAVEGAME") continue;
                if (!fsm.enabled || !fsm.gameObject.activeInHierarchy) continue;
                sign = fsm;
                break;
            }
            var mute = sign != null ? sign.Fsm.GetState("Mute audio") : null;
            if (mute != null)
            {
                try
                {
                    SaveSync.SwitchState.Invoke(sign.Fsm, new object[] { mute });
                    return $"{Path(sign.transform)} :: Button";
                }
                catch (Exception e) { log("save: the save sign's FSM failed: " + e.Message); }
            }
            PlayMakerFSM.BroadcastEvent("SAVEGAME");
            StartCoroutine(MenuSoon());
            return "no save sign active: SAVEGAME broadcast here";
        }

        System.Collections.IEnumerator MenuSoon()
        {
            float until = Time.realtimeSinceStartup + 0.7f;  // the sign's 0.3 s and 0.4 s waits
            while (Time.realtimeSinceStartup < until) yield return null;
            Application.LoadLevel("MainMenu");
        }

        void Quit()
        {
            process.Dispose();
            Application.Quit();
        }

        // MSC closing. Closed by the player (its window's X) while Skyrim is linked, it isn't saved here: its own quit
        // has no save behind it, and Skyrim's saves keep their snapshots. Logged so a lost MSC game can be told apart.
        // LinkHost calls it before it closes the link.
        public void OnQuitting()
        {
            if (log == null || plan.Then == SelfSavePlan.After.Quit) return;
            var link = LinkHost.Current;
            if (link != null && link.IsUp)
                log("save: MSC closes while Skyrim runs (its window closed): MSC's own game isn't saved, Skyrim's saves keep their snapshots");
        }

        void OnApplicationQuit() => appQuitting = true;

        void OnDestroy()
        {
            if (appQuitting || plan == null)
            {
                process.Dispose();
                return;
            }
            SelfSavePlan.Carry carry;
            switch (plan.Leaving(Time.realtimeSinceStartup, watch.Pid, out carry))
            {
                case SelfSavePlan.Leave.Quit:
                    Quit();
                    return;
                case SelfSavePlan.Leave.Carry:
                    carried = carry;
                    carriedProcess?.Dispose();
                    carriedProcess = process;  // the next SelfSave keeps holding it
                    return;
            }
            process.Dispose();
        }

        static string Path(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }
    }

    // MSC's main menu.
    public static class MainMenu
    {
        // Continues the saved game: the Continue button's FSM put into the state its click leads to (it resets the
        // player globals and loads the GAME scene). SwitchState is private in PlayMaker 1.6. False without the button.
        public static bool Continue()
        {
            var button = GameObject.Find("Interface/Buttons/ButtonContinue");
            PlayMakerFSM fsm = null;
            if (button != null)
                foreach (var f in button.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "SetSize") fsm = f;
            var state = fsm != null ? fsm.Fsm.GetState("Reset globals 2") : null;
            if (state == null) return false;
            try { SaveSync.SwitchState.Invoke(fsm.Fsm, new object[] { state }); }
            catch (Exception) { return false; }
            return true;
        }
    }
}
