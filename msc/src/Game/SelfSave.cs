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
    // The player closing MSC itself is MSC's own business: nothing here saves for it (its quit has no save behind it).
    public class SelfSave : MonoBehaviour
    {
        // Longest wait (real seconds) for MSC's save to reach its main menu before it closes anyway.
        const float SaveTimeout = 30f;
        // MSC's main menu has to settle before its Continue button works (the spike's autoload waits as long).
        const float MenuSettle = 2f;
        // How long (real seconds) Continue is tried while its button isn't there yet.
        const float ContinueTries = 10f;

        enum After { None, Menu, Quit }

        Action<string> log;
        readonly SkyrimWatch watch = new SkyrimWatch();
        PeerProcess process = new PeerProcess();
        After after;
        float savingSince = -1f;   // real time the save began, -1 when none runs
        bool continueWanted;       // Skyrim went into a game while MSC sat at the menu its save went to
        bool atMenuFromSave;       // MSC is at its main menu because of a save here
        float menuSince = -1f;     // the first frame seen at that menu, -1 before
        float continueSince = -1f; // the first try of its Continue button, -1 before
        uint menuPid;              // Skyrim's process when MSC went to its menu (0: unknown)
        float nextPidCheck;
        bool appQuitting;

        // MSC's main menu load destroys every object, this one and the whole link with it, and MSCLoader's menu
        // setup makes them again. A save that reached the menu finishes as this one goes (OnDestroy) and leaves
        // what the next one needs here: that MSC is at its menu from a save, whether Skyrim is in a game already,
        // and Skyrim's process (its handle kept, so a reused id can't stand in for it).
        static bool carriedAtMenu;
        static bool carriedContinue;
        static uint carriedPid;
        static PeerProcess carriedProcess;
        static float carriedAt;
        const float CarryFor = 60f;  // the menu load ends in seconds, then its new link comes; an older carry is stale

        public void Init(Action<string> log)
        {
            this.log = log;
            if (!carriedAtMenu) return;
            carriedAtMenu = false;
            if (Time.realtimeSinceStartup - carriedAt > CarryFor || Application.loadedLevelName != "MainMenu")
            {
                carriedProcess?.Dispose();
                carriedProcess = null;
                log("save: an old mark of MSC at its menu from a save dropped");
                return;
            }
            atMenuFromSave = true;
            continueWanted = carriedContinue;
            menuPid = carriedPid;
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
                Save(After.Quit);
            }
            if (atMenuFromSave) AtMenu(link, now);
            if (savingSince >= 0f) Saving(now);
            else if (continueWanted) ContinueWhenReady(now);
        }

        // Skyrim went to its main menu with a game loaded.
        public void OnSkyrimMainMenu()
        {
            log("save: Skyrim went to its main menu, MSC saves its game and waits at its own");
            Save(After.Menu);
        }

        // Skyrim is in a game (loading a save, a new game, its anchor or collision): MSC goes back into its game if a
        // save here left it at its menu. Cheap when it didn't: chunks come every frame. what: for the log. loading: a
        // load (LoadReset, MscLoad); an anchor or a chunk counts only once MSC waits at its menu, behind a new link that
        // dropped what was queued, since one sent just as Skyrim's menu opened can still come while MSC saves.
        public void OnSkyrimInGame(string what, bool loading)
        {
            if (after == After.Quit || continueWanted) return;
            if (atMenuFromSave || (loading && savingSince >= 0f && after == After.Menu))
            {
                continueWanted = true;
                log($"save: {what}, MSC continues its game");
            }
        }

        // At MSC's main menu after a save here: when it settled, and Skyrim's process ending before a link found it.
        void AtMenu(Link link, float now)
        {
            if (Application.loadedLevelName == "MainMenu")
            {
                if (menuSince < 0f) menuSince = now;
            }
            else if (menuSince >= 0f)
            {
                ClearMenu();  // back in its game some other way
                return;
            }
            if (link.IsUp || menuPid == 0 || now < nextPidCheck) return;  // linked: SkyrimWatch has it
            nextPidCheck = now + SkyrimWatch.CheckEvery;
            if (process.Exited(menuPid) != true) return;
            log($"save: Skyrim's process ({menuPid}) ended while MSC waited at its main menu, MSC closes");
            ClearMenu();
            after = After.Quit;
            Done();
        }

        void ClearMenu()
        {
            atMenuFromSave = false;
            continueWanted = false;
            menuSince = -1f;
            continueSince = -1f;
            menuPid = 0;
        }

        void Save(After then)
        {
            if (then == After.Quit || after == After.None) after = then;
            if (savingSince >= 0f) return;  // one save at a time; a quit asked meanwhile closes MSC once it's written
            continueWanted = false;
            if (Application.loadedLevelName != "GAME")
            {
                log($"save: MSC isn't in its game ({Application.loadedLevelName}), nothing to save");
                Done();
                return;
            }
            savingSince = Time.realtimeSinceStartup;
            string how = StartSave();
            log($"save: MSC's own save started ({how})");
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

        void Saving(float now)
        {
            if (Application.loadedLevelName == "MainMenu")
            {
                log($"save: MSC's own save written in {now - savingSince:0.0} s");
                savingSince = -1f;
                atMenuFromSave = true;
                menuPid = watch.Pid;
                Done();
            }
            else if (now - savingSince > SaveTimeout)
            {
                log($"save: MSC's own save didn't reach its main menu in {SaveTimeout:0} s");
                savingSince = -1f;
                Done();
            }
        }

        void Done()
        {
            if (after == After.Quit)
            {
                log("save: MSC closes");
                Application.Quit();
                return;
            }
            after = After.None;
        }

        void ContinueWhenReady(float now)
        {
            if (!atMenuFromSave)
            {
                continueWanted = false;
                return;
            }
            if (menuSince < 0f || now - menuSince < MenuSettle) return;
            if (continueSince < 0f) continueSince = now;
            if (MainMenu.Continue())
            {
                log("save: MSC continues its game from its main menu");
                ClearMenu();
            }
            else if (now - continueSince > ContinueTries)
            {
                log($"save: MSC's Continue button wasn't there in {ContinueTries:0} s, it stays at its main menu");
                ClearMenu();
            }
        }

        // MSC closing. Closed by the player (its window's X) while Skyrim is linked, it isn't saved here: its own quit
        // has no save behind it, and Skyrim's saves keep their snapshots. Logged so a lost MSC game can be told apart.
        // LinkHost calls it before it closes the link.
        public void OnQuitting()
        {
            if (log == null || after == After.Quit) return;
            var link = LinkHost.Current;
            if (link != null && link.IsUp)
                log("save: MSC closes while Skyrim runs (its window closed): MSC's own game isn't saved, Skyrim's saves keep their snapshots");
        }

        void OnApplicationQuit() => appQuitting = true;

        void OnDestroy()
        {
            if (!appQuitting && log != null && savingSince >= 0f)
            {
                // Destroyed mid-save by the menu load the save leads to: MSC's FSMs wrote their values before it.
                log($"save: MSC's own save written in {Time.realtimeSinceStartup - savingSince:0.0} s");
                savingSince = -1f;
                if (after == After.Quit)
                {
                    log("save: MSC closes");
                    process.Dispose();
                    Application.Quit();
                    return;
                }
                atMenuFromSave = true;
                menuPid = watch.Pid;
            }
            if (!appQuitting && atMenuFromSave)
            {
                carriedAtMenu = true;
                carriedContinue = continueWanted;
                carriedPid = menuPid;
                carriedAt = Time.realtimeSinceStartup;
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
