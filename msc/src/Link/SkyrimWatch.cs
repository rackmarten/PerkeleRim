using System;

namespace PerkeleRim
{
    // Whether Skyrim went away for good while linked (Game/SelfSave), not just stalled: a long load screen or a pause
    // keeps its process, and its heartbeat comes back. Gone is its plugin detaching (Skyrim closing: its link's
    // destructor sets PeerInfo.pid to 0) or, with the heartbeat stopped, its process having ended (a crash, killed).
    // Unity-free, so the tests cover it.
    public sealed class SkyrimWatch
    {
        public enum Gone
        {
            No,
            Quit,   // its plugin detached: Skyrim closed
            Ended,  // the heartbeat stopped and its process ended (a crash, killed)
        }

        // How often (seconds) a stopped heartbeat asks whether the process ended.
        public const float CheckEvery = 1f;

        uint pid;          // Skyrim's process while linked, 0 before it ever was
        bool told;         // this time away was reported already
        float nextCheck;

        // Skyrim's process id, the last one the link was up with (0: never linked).
        public uint Pid => pid;

        // Once per frame. up: the link is up; peerPid: what Skyrim's PeerInfo has now (Link.PeerPid, 0 once it
        // detached); now: seconds; exited: whether that process ended (null: can't tell, taken as not). Says Quit or
        // Ended once per time away; a link up again starts over.
        public Gone Tick(bool up, uint peerPid, float now, Func<uint, bool?> exited)
        {
            if (up)
            {
                if (peerPid != 0) pid = peerPid;
                told = false;
                nextCheck = 0f;
                return Gone.No;
            }
            if (pid == 0 || told) return Gone.No;
            if (peerPid == 0)
            {
                told = true;
                return Gone.Quit;
            }
            if (now < nextCheck) return Gone.No;
            nextCheck = now + CheckEvery;
            if (exited != null && exited(pid) == true)
            {
                told = true;
                return Gone.Ended;
            }
            return Gone.No;
        }
    }
}
