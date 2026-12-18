using System.Collections.Generic;
using NUnit.Framework;
using Step = PerkeleRim.SelfSavePlan.Step;
using After = PerkeleRim.SelfSavePlan.After;

namespace PerkeleRim.Tests
{
    public class SelfSavePlanTests
    {
        readonly List<string> lines = new List<string>();
        static bool? Running(uint pid) => false;
        static bool? Ended(uint pid) => true;

        SelfSavePlan Plan()
        {
            lines.Clear();
            return new SelfSavePlan(lines.Add);
        }

        static Step Tick(SelfSavePlan p, float now, string level = "GAME", bool pass = false, bool up = true) =>
            p.Tick(now, level, pass, 1234, up, Running);

        [Test]
        public void NothingUntilASaveIsAsked()
        {
            var p = Plan();
            Assert.That(Tick(p, 0f), Is.EqualTo(Step.None));
            Assert.That(p.Wants, Is.False);
        }

        [Test]
        public void AMenuSaveStartsThenWaitsAtTheMenu()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Assert.That(p.Wants, Is.True);
            Assert.That(Tick(p, 0.1f), Is.EqualTo(Step.StartSave));
            Assert.That(Tick(p, 5f), Is.EqualTo(Step.None));
            Assert.That(Tick(p, 9f, "MainMenu"), Is.EqualTo(Step.None));
            Assert.That(p.Wants, Is.False);
            Assert.That(p.AtMenuFromSave, Is.True);
            Assert.That(p.MenuPid, Is.EqualTo(1234u));
            Assert.That(p.Then, Is.EqualTo(After.None));
        }

        [Test]
        public void AQuitSaveClosesMscOnceWritten()
        {
            var p = Plan();
            p.Ask(After.Quit, 0f);
            Assert.That(Tick(p, 0f), Is.EqualTo(Step.StartSave));
            Assert.That(Tick(p, 14f, "MainMenu"), Is.EqualTo(Step.Quit));
        }

        [Test]
        public void AQuitTakesOverFromAMenuSave()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Assert.That(Tick(p, 0f), Is.EqualTo(Step.StartSave));
            p.Ask(After.Quit, 2f);  // Skyrim's process ended meanwhile
            Assert.That(p.Then, Is.EqualTo(After.Quit));
            Assert.That(Tick(p, 3f), Is.EqualTo(Step.None));  // still one save
            Assert.That(Tick(p, 8f, "MainMenu"), Is.EqualTo(Step.Quit));
        }

        [Test]
        public void AMenuSaveDoesNotTakeOverFromAQuit()
        {
            var p = Plan();
            p.Ask(After.Quit, 0f);
            p.Ask(After.Menu, 0f);
            Assert.That(p.Then, Is.EqualTo(After.Quit));
        }

        [Test]
        public void NothingToSaveOutsideItsGame()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Assert.That(Tick(p, 0f, "MainMenu"), Is.EqualTo(Step.None));
            Assert.That(p.Wants, Is.False);
            Assert.That(p.AtMenuFromSave, Is.False);
            p.Ask(After.Quit, 1f);
            Assert.That(Tick(p, 1f, "MainMenu"), Is.EqualTo(Step.Quit));  // Skyrim closed while MSC sat at its menu
        }

        [Test]
        public void ASaveWaitsForARestorePassToStop()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Assert.That(Tick(p, 0f, pass: true), Is.EqualTo(Step.None));
            Assert.That(p.Wants, Is.True);  // MSC keeps its time, no new pass starts
            Assert.That(Tick(p, 3f, pass: true), Is.EqualTo(Step.None));
            Assert.That(Tick(p, 4f), Is.EqualTo(Step.StartSave));
            Assert.That(lines, Has.Some.Contains("restore pass stopped after 4"));
        }

        [Test]
        public void ARestorePassThatRunsOnIsWaitedForAtMost30Seconds()
        {
            var p = Plan();
            p.Ask(After.Quit, 0f);
            for (float t = 0f; t < SelfSavePlan.PassWaitMax; t += 1f)
                Assert.That(Tick(p, t, pass: true), Is.EqualTo(Step.None));
            Assert.That(Tick(p, SelfSavePlan.PassWaitMax + 0.1f, pass: true), Is.EqualTo(Step.StartSave));
            Assert.That(lines, Has.Some.Contains("still runs after 30 s"));
        }

        [Test]
        public void AStalledSaveBeforeSaveGameIsFinishedHere()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Assert.That(Tick(p, 0f), Is.EqualTo(Step.StartSave));
            Assert.That(Tick(p, SelfSavePlan.SaveTimeout), Is.EqualTo(Step.None));
            Assert.That(Tick(p, SelfSavePlan.SaveTimeout + 0.1f), Is.EqualTo(Step.SaveHereAndMenu));
            Assert.That(Tick(p, SelfSavePlan.SaveTimeout + 1f), Is.EqualTo(Step.None));  // once
            Assert.That(Tick(p, SelfSavePlan.SaveTimeout + 2f, "MainMenu"), Is.EqualTo(Step.None));
            Assert.That(p.AtMenuFromSave, Is.True);  // Skyrim's next game continues it
        }

        [Test]
        public void AStalledSaveAfterSaveGameOnlyLoadsTheMenu()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            p.SaveGameSeen = true;
            Assert.That(Tick(p, SelfSavePlan.SaveTimeout + 0.1f), Is.EqualTo(Step.LoadMenu));
        }

        [Test]
        public void ASaveNeverAtItsMenuClosesMscOrIsGivenUp()
        {
            var quit = Plan();
            quit.Ask(After.Quit, 0f);
            Tick(quit, 0f);
            Tick(quit, SelfSavePlan.SaveTimeout + 0.1f);
            Assert.That(Tick(quit, 2f * SelfSavePlan.SaveTimeout + 0.1f), Is.EqualTo(Step.Quit));

            var menu = Plan();
            menu.Ask(After.Menu, 0f);
            Tick(menu, 0f);
            Tick(menu, SelfSavePlan.SaveTimeout + 0.1f);
            Assert.That(Tick(menu, 2f * SelfSavePlan.SaveTimeout + 0.1f), Is.EqualTo(Step.None));
            Assert.That(menu.Wants, Is.False);
            Assert.That(menu.Then, Is.EqualTo(After.None));
            Assert.That(menu.AtMenuFromSave, Is.False);
        }

        [Test]
        public void OnlyALoadContinuesWhileTheSaveRuns()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            p.InGame("an anchor", false);  // sent just as Skyrim's menu opened
            Assert.That(p.ContinueWanted, Is.False);
            p.InGame("Skyrim loaded a save", true);
            Assert.That(p.ContinueWanted, Is.True);
        }

        [Test]
        public void AnythingInGameContinuesOnceAtTheMenu()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Tick(p, 5f, "MainMenu");
            p.InGame("a collision chunk", false);
            Assert.That(p.ContinueWanted, Is.True);
        }

        [Test]
        public void NothingContinuesAQuit()
        {
            var p = Plan();
            p.Ask(After.Quit, 0f);
            Tick(p, 0f);
            p.InGame("Skyrim loaded a save", true);
            Assert.That(p.ContinueWanted, Is.False);
        }

        [Test]
        public void NothingContinuesWithoutASave()
        {
            var p = Plan();
            p.InGame("Skyrim loaded a save", true);
            Assert.That(p.ContinueWanted, Is.False);
        }

        [Test]
        public void ContinueWaitsForTheMenuToSettleAndRetriesEachSecond()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Tick(p, 5f, "MainMenu");
            p.InGame("Skyrim loaded a save", true);
            Assert.That(Tick(p, 6f, "MainMenu"), Is.EqualTo(Step.None));  // settling
            Assert.That(Tick(p, 7f, "MainMenu"), Is.EqualTo(Step.Continue));
            p.Continued(false, 7f);
            Assert.That(Tick(p, 7.5f, "MainMenu"), Is.EqualTo(Step.None));
            Assert.That(Tick(p, 8f, "MainMenu"), Is.EqualTo(Step.Continue));
            p.Continued(true, 8f);
            Assert.That(p.AtMenuFromSave, Is.False);
            Assert.That(p.ContinueWanted, Is.False);
            Assert.That(lines, Has.Some.Contains("MSC continues its game from its main menu"));
        }

        [Test]
        public void ContinueGivesUpAfterTenSeconds()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Tick(p, 1f, "MainMenu");
            p.InGame("Skyrim loaded a save", true);
            float t = 3f;
            for (; t <= 4f + SelfSavePlan.ContinueTries; t += 1f)
            {
                Assert.That(Tick(p, t, "MainMenu"), Is.EqualTo(Step.Continue));
                p.Continued(false, t);
            }
            Assert.That(p.Wants || p.ContinueWanted || p.AtMenuFromSave, Is.False);
            Assert.That(Tick(p, t + 1f, "MainMenu"), Is.EqualTo(Step.None));
        }

        [Test]
        public void SkyrimEndingWhileMscWaitsAtItsMenuClosesIt()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Tick(p, 5f, "MainMenu");
            Assert.That(p.Tick(6f, "MainMenu", false, 1234, false, Running), Is.EqualTo(Step.None));
            Assert.That(p.Tick(7f, "MainMenu", false, 1234, true, Ended), Is.EqualTo(Step.None));  // linked: SkyrimWatch has it
            Assert.That(p.Tick(8f, "MainMenu", false, 1234, false, Ended), Is.EqualTo(Step.Quit));
        }

        [Test]
        public void BackInItsGameSomeOtherWayEndsTheMenuMark()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Tick(p, 5f, "MainMenu");
            Tick(p, 9f, "GAME");  // the player pressed Continue
            Assert.That(p.AtMenuFromSave, Is.False);
        }

        [Test]
        public void TheMenuLoadCarriesTheSaveToTheNextLink()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            p.InGame("Skyrim loaded a save", true);
            Assert.That(p.Leaving(9f, 1234, out var carry), Is.EqualTo(SelfSavePlan.Leave.Carry));
            Assert.That(lines, Has.Some.Contains("written in 9"));
            Assert.That(carry.Continue, Is.True);
            Assert.That(carry.Pid, Is.EqualTo(1234u));

            var next = Plan();
            Assert.That(next.Arrive(carry, 15f, "MainMenu"), Is.True);
            Assert.That(next.AtMenuFromSave, Is.True);
            Assert.That(next.ContinueWanted, Is.True);
            Assert.That(next.MenuPid, Is.EqualTo(1234u));
            Assert.That(next.Tick(18f, "MainMenu", false, 0, false, Running), Is.EqualTo(Step.None));  // settling
            Assert.That(next.Tick(20.1f, "MainMenu", false, 0, false, Running), Is.EqualTo(Step.Continue));
        }

        [Test]
        public void ASaveStillWaitingForAPassIsWrittenByTheMenuLoadToo()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f, pass: true);
            p.SaveGameSeen = true;  // the player saved at MSC's sign meanwhile
            Assert.That(p.Leaving(3f, 1234, out var carry), Is.EqualTo(SelfSavePlan.Leave.Carry));
            Assert.That(p.Then, Is.EqualTo(After.None));
        }

        // A new Skyrim game after quitting to its main menu: its LoadReset came before MSC's new link was up (lost), the
        // Helgen cart and its skip take about 80 s, and nothing else comes until MSC has the player. Skyrim's SkyrimInGame
        // (every 2 s while MSC isn't in its game) is what continues it, however late.
        [Test]
        public void ANewGameLongAfterTheMenuLoadStillContinues()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            Assert.That(p.Leaving(9f, 1234, out var carry), Is.EqualTo(SelfSavePlan.Leave.Carry));
            Assert.That(carry.Continue, Is.False);  // no load seen: the new game's LoadReset went by while MSC had no link

            var next = Plan();
            Assert.That(next.Arrive(carry, 15f, "MainMenu"), Is.True);
            for (float t = 15f; t < 95f; t += 1f)
                Assert.That(next.Tick(t, "MainMenu", false, 0, true, Running), Is.EqualTo(Step.None), "waits at its menu at " + t);
            Assert.That(next.AtMenuFromSave, Is.True);
            Assert.That(next.ContinueWanted, Is.False);

            next.InGame("Skyrim is in a game", true);  // the repeated SkyrimInGame
            Assert.That(next.ContinueWanted, Is.True);
            Assert.That(next.Tick(95f, "MainMenu", false, 0, true, Running), Is.EqualTo(Step.Continue));
            next.InGame("Skyrim is in a game", true);  // the next ones before MSC's game is up change nothing
            Assert.That(lines, Has.Exactly(1).Contains("MSC continues its game"));
            next.Continued(true, 95f);
            Assert.That(next.AtMenuFromSave, Is.False);
            next.InGame("Skyrim is in a game", true);  // and once it continued, they are ignored
            Assert.That(next.ContinueWanted, Is.False);
        }

        [Test]
        public void SkyrimInAGameDuringTheSaveContinuesItAtTheMenu()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f);
            p.InGame("Skyrim is in a game", true);  // a new game started while MSC still saves
            Assert.That(p.ContinueWanted, Is.True);
        }

        [Test]
        public void SkyrimInAGameAloneContinuesNothing()
        {
            var p = Plan();
            p.InGame("Skyrim is in a game", true);  // MSC never saved: it isn't at its menu from a save
            Assert.That(p.ContinueWanted, Is.False);
        }

        [Test]
        public void LeavingWithoutAnySaveCarriesNothing()
        {
            var p = Plan();
            p.Ask(After.Menu, 0f);
            Tick(p, 0f, pass: true);  // the player quit MSC without saving meanwhile
            Assert.That(p.Leaving(3f, 1234, out _), Is.EqualTo(SelfSavePlan.Leave.Nothing));
            Assert.That(p.AtMenuFromSave, Is.False);
            Assert.That(p.Wants, Is.False);
            Assert.That(lines, Has.Some.Contains("without saving"));

            var q = Plan();
            q.Ask(After.Quit, 0f);
            Tick(q, 0f, pass: true);
            Assert.That(q.Leaving(3f, 1234, out _), Is.EqualTo(SelfSavePlan.Leave.Quit));
        }

        [Test]
        public void AQuitSaveClosesMscAsTheMenuLoadEndsIt()
        {
            var p = Plan();
            p.Ask(After.Quit, 0f);
            Tick(p, 0f);
            Assert.That(p.Leaving(14f, 1234, out _), Is.EqualTo(SelfSavePlan.Leave.Quit));
        }

        [Test]
        public void NothingCarriedWithoutASave()
        {
            var p = Plan();
            Assert.That(p.Leaving(1f, 1234, out _), Is.EqualTo(SelfSavePlan.Leave.Nothing));
        }

        [Test]
        public void AStaleCarryIsDropped()
        {
            var carry = new SelfSavePlan.Carry { Continue = true, Pid = 1234, At = 10f };
            var late = Plan();
            Assert.That(late.Arrive(carry, 10f + SelfSavePlan.CarryFor + 1f, "MainMenu"), Is.False);
            Assert.That(late.AtMenuFromSave, Is.False);
            Assert.That(lines, Has.Some.Contains("dropped"));

            var inGame = Plan();  // continued by hand before the new link came
            Assert.That(inGame.Arrive(carry, 20f, "GAME"), Is.False);
            Assert.That(inGame.AtMenuFromSave, Is.False);
        }
    }
}
