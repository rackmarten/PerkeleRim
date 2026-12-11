using System;
using System.Reflection;

namespace PerkeleRim.Game
{
    // MSC's sound groups (MasterAudio: the clank of every part and the click of every bolt) kept quiet while a restore
    // replays the Satsuma's build, then back. MasterAudio is MSC's own (Assembly-CSharp), reached by reflection as in
    // DeathGuard. A test session's quiet (QuietSession, the listener's volume) is separate and stays as it is.
    public static class RestoreAudio
    {
        static MethodInfo mute, unmute;
        static bool looked;
        static bool muted;

        // Mutes every time it's asked (cheap), so a mark left from a restore cut off can't stand for it.
        public static bool Mute(Action<string> log)
        {
            if (!Find(log)) return false;
            try { mute.Invoke(null, null); muted = true; }
            catch (Exception e) { log("satsuma: restore: MSC's sound not muted: " + (e.InnerException ?? e).Message); }
            return muted;
        }

        public static void Unmute(Action<string> log)
        {
            if (!muted) return;
            muted = false;
            try { unmute.Invoke(null, null); }
            catch (Exception e) { log("satsuma: restore: MSC's sound not unmuted: " + (e.InnerException ?? e).Message); }
        }

        // The restore that muted went away without its Unmute (its coroutine's object destroyed by MSC's menu load,
        // which mutes and builds its sound again anyway): nothing to put back.
        public static void Forget() => muted = false;

        static bool Find(Action<string> log)
        {
            if (looked) return mute != null && unmute != null;
            looked = true;
            Type masterAudio = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                masterAudio = assembly.GetType("MasterAudio", false);
                if (masterAudio != null) break;
            }
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public;
            mute = masterAudio?.GetMethod("MuteEverything", flags, null, Type.EmptyTypes, null);
            unmute = masterAudio?.GetMethod("UnmuteEverything", flags, null, Type.EmptyTypes, null);
            if (mute == null || unmute == null) log("satsuma: restore: MasterAudio.MuteEverything not found, the restore is heard");
            return mute != null && unmute != null;
        }
    }
}
