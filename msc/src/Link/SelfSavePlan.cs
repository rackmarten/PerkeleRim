using System;

namespace PerkeleRim
{
    // What MSC's own save does when Skyrim goes away (Game/SelfSave carries it out): when to start, when it's written,
    // what comes after (MSC closes, or waits at its main menu and continues once Skyrim is in a game again), and what is
    // carried across the menu load that destroys the link. Unity-free, so the tests cover it.
    //  - A save asked for waits while a restore pass of the Satsuma runs (it stops between parts once a save is wanted),
    //    up to PassWaitMax, so MSC's save never writes a car half put back.
    //  - Written: MSC's main menu loaded. Not there after SaveTimeout, it's finished here (SAVEGAME sent if MSC's sign
    //    never got to it, then the menu loaded), so MSC never stays in its game with its FSMs acting as if quitting;
    //    still not there after as long again, a quit closes MSC and a menu save is given up.
    public sealed class SelfSavePlan
    {
        public const float SaveTimeout = 30f;   // real seconds for MSC's save to reach its main menu
        public const float PassWaitMax = 30f;   // longest a save waits for a restore pass to stop
        public const float MenuSettle = 2f;     // MSC's main menu settling before its Continue button works
        public const float ContinueTries = 10f; // how long Continue is tried while its button isn't there yet
        public const float ContinueEvery = 1f;
        public const float CarryFor = 60f;      // the menu load ends in seconds, then its new link comes; an older carry is stale

        public enum After { None, Menu, Quit }

        // What the host does this frame.
        public enum Step
        {
            None,
            StartSave,       // start MSC's save (its sign's FSM, or SAVEGAME and the menu load)
            SaveHereAndMenu, // the save stalled before SAVEGAME: send it, then load MSC's main menu
            LoadMenu,        // the save stalled after SAVEGAME: load MSC's main menu
            Continue,        // press MSC's Continue (then Continued says whether it was there)
            Quit,            // close MSC
        }

        // Carried across MSC's menu load (static in the host): MSC at its menu from a save here.
        public struct Carry
        {
            public bool Continue;  // Skyrim went into a game already
            public uint Pid;       // Skyrim's process when MSC went to its menu (0: unknown)
            public float At;       // real seconds it was carried
        }

        readonly Action<string> log;
        float askedAt = -1f;       // a save asked for and not started yet (waiting for a restore pass)
        float savingSince = -1f;   // the save started
        bool finishing;            // it stalled and is being finished here
        bool waitLogged;
        float menuSince = -1f;     // the first frame seen at MSC's menu after a save here
        float continueSince = -1f; // the first try of its Continue button
        float nextContinue;
        float nextPidCheck;

        public SelfSavePlan(Action<string> log) { this.log = log; }

        public After Then { get; private set; }
        // A save is asked for or running: MSC's game must keep its own time (a Skyrim pause would stall the save) and no
        // restore pass may start.
        public bool Wants => askedAt >= 0f || savingSince >= 0f;
        public bool AtMenuFromSave { get; private set; }
        public bool ContinueWanted { get; private set; }
        public uint MenuPid { get; private set; }
        // MSC's SAVEGAME went through (DeathGuard sees it) since the save started.
        public bool SaveGameSeen { get; set; }

        // A save asked for: after Skyrim went to its main menu (Menu) or away for good (Quit). A quit asked meanwhile
        // takes over (MSC closes once it's written); one save at a time.
        public void Ask(After then, float now)
        {
            if (then == After.Quit || Then == After.None) Then = then;
            if (Wants) return;
            ContinueWanted = false;
            askedAt = now;
            waitLogged = false;
            SaveGameSeen = false;  // only a SAVEGAME from this save on counts
        }

        // Skyrim is in a game. loading: a load (LoadReset, MscLoad); an anchor or a collision chunk counts only once
        // MSC waits at its menu, since one sent just as Skyrim's menu opened can still come while MSC saves.
        public void InGame(string what, bool loading)
        {
            if (Then == After.Quit || ContinueWanted) return;
            if (AtMenuFromSave || (loading && Wants && Then == After.Menu))
            {
                ContinueWanted = true;
                log($"save: {what}, MSC continues its game");
            }
        }

        // Once per frame. level: MSC's loaded level; passRunning: a restore pass of the Satsuma runs; skyrimPid: the
        // last one linked (SkyrimWatch.Pid); linkUp: the link is up now; exited: whether a process ended (null: can't tell).
        public Step Tick(float now, string level, bool passRunning, uint skyrimPid, bool linkUp, Func<uint, bool?> exited)
        {
            if (AtMenuFromSave)
            {
                var atMenu = AtMenu(now, level, linkUp, exited);
                if (atMenu != Step.None) return atMenu;
            }
            if (askedAt >= 0f) return Asked(now, level, passRunning);
            if (savingSince >= 0f) return Saving(now, level, skyrimPid);
            if (ContinueWanted) return ContinueWhenReady(now);
            return Step.None;
        }

        Step Asked(float now, string level, bool passRunning)
        {
            if (level != "GAME")
            {
                askedAt = -1f;
                log($"save: MSC isn't in its game ({level}), nothing to save");
                return Done();
            }
            if (passRunning && now - askedAt < PassWaitMax)
            {
                if (!waitLogged) log("save: waits for the Satsuma's restore pass to stop between parts");
                waitLogged = true;
                return Step.None;
            }
            if (waitLogged)
                log(passRunning ? $"save: the restore pass still runs after {PassWaitMax:0} s, MSC saves anyway"
                                : $"save: the restore pass stopped after {now - askedAt:0.0} s");
            askedAt = -1f;
            savingSince = now;
            finishing = false;
            SaveGameSeen = false;
            return Step.StartSave;
        }

        Step Saving(float now, string level, uint skyrimPid)
        {
            if (level == "MainMenu")
            {
                Written(now, skyrimPid);
                return Done();
            }
            if (!finishing && now - savingSince > SaveTimeout)
            {
                finishing = true;
                log($"save: MSC's own save didn't reach its main menu in {SaveTimeout:0} s ({(SaveGameSeen ? "SAVEGAME went through" : "no SAVEGAME yet")}), finished here");
                return SaveGameSeen ? Step.LoadMenu : Step.SaveHereAndMenu;
            }
            if (finishing && now - savingSince > 2f * SaveTimeout)
            {
                savingSince = -1f;
                finishing = false;
                log($"save: MSC's own save still isn't at its main menu after {2f * SaveTimeout:0} s, given up (its sign may have muted MSC and set its quitting state; MSC's own menu or a restart puts that right)");
                return Done();
            }
            return Step.None;
        }

        void Written(float now, uint skyrimPid)
        {
            log($"save: MSC's own save written in {now - savingSince:0.0} s");
            savingSince = -1f;
            finishing = false;
            AtMenuFromSave = true;
            MenuPid = skyrimPid;
            menuSince = now;  // at its menu from this frame
        }

        Step Done()
        {
            if (Then == After.Quit)
            {
                log("save: MSC closes");
                return Step.Quit;
            }
            Then = After.None;
            return Step.None;
        }

        // At MSC's main menu after a save here: when it settled, and Skyrim's process ending before a link found it.
        Step AtMenu(float now, string level, bool linkUp, Func<uint, bool?> exited)
        {
            if (level == "MainMenu")
            {
                if (menuSince < 0f) menuSince = now;
            }
            else if (menuSince >= 0f)
            {
                ClearMenu();  // back in its game some other way
                return Step.None;
            }
            if (linkUp || MenuPid == 0 || now < nextPidCheck || exited == null) return Step.None;  // linked: SkyrimWatch has it
            nextPidCheck = now + SkyrimWatch.CheckEvery;
            if (exited(MenuPid) != true) return Step.None;
            log($"save: Skyrim's process ({MenuPid}) ended while MSC waited at its main menu, MSC closes");
            ClearMenu();
            Then = After.Quit;
            return Done();
        }

        void ClearMenu()
        {
            AtMenuFromSave = false;
            ContinueWanted = false;
            menuSince = -1f;
            continueSince = -1f;
            nextContinue = 0f;
            MenuPid = 0;
        }

        Step ContinueWhenReady(float now)
        {
            if (!AtMenuFromSave)
            {
                ContinueWanted = false;
                return Step.None;
            }
            if (menuSince < 0f || now - menuSince < MenuSettle || now < nextContinue) return Step.None;
            if (continueSince < 0f) continueSince = now;
            nextContinue = now + ContinueEvery;
            return Step.Continue;
        }

        // After Step.Continue: whether MSC's Continue button was there and pressed.
        public void Continued(bool pressed, float now)
        {
            if (pressed)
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

        public enum Leave { Nothing, Quit, Carry }

        // The host destroyed by MSC's menu load (not by MSC closing). A save started here, or one the player made at MSC's
        // sign meanwhile (SAVEGAME seen), is written by then. A save not yet started with no SAVEGAME seen means the
        // player left MSC without saving: nothing is carried, so MSC won't continue an older save. Quit: close MSC;
        // Carry: keep carry for the next host (Arrive).
        public Leave Leaving(float now, uint skyrimPid, out Carry carry)
        {
            carry = default(Carry);
            if (Wants && savingSince < 0f && !SaveGameSeen)
            {
                askedAt = -1f;
                log("save: MSC went to its main menu before its own save started, without saving; nothing to continue");
                return Done() == Step.Quit ? Leave.Quit : Leave.Nothing;
            }
            if (Wants)
            {
                if (savingSince < 0f) savingSince = askedAt;
                askedAt = -1f;
                Written(now, skyrimPid);
                if (Done() == Step.Quit) return Leave.Quit;
            }
            if (!AtMenuFromSave) return Leave.Nothing;
            carry = new Carry { Continue = ContinueWanted, Pid = MenuPid, At = now };
            return Leave.Carry;
        }

        // The next host made at MSC's menu: picks up what the last one carried. False for a stale carry (MSC continued
        // by hand, or a long while since), which is dropped.
        public bool Arrive(Carry carry, float now, string level)
        {
            if (now - carry.At > CarryFor || level != "MainMenu")
            {
                log("save: an old mark of MSC at its menu from a save dropped");
                return false;
            }
            AtMenuFromSave = true;
            ContinueWanted = carry.Continue;
            MenuPid = carry.Pid;
            return true;
        }
    }
}
