using System;
using System.Collections.Generic;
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
        // Who keeps it quiet: each restore run, and MSC's own save (SelfSave) while it runs, since its sign mutes too.
        // The sound comes back once the last of them lets go, so one restore ending can't unmute another's, or the save's.
        static readonly List<object> owners = new List<object>();

        // Mutes every time it's asked (cheap), so a mark left from a restore cut off can't stand for it.
        public static bool Mute(object owner, Action<string> log)
        {
            if (!owners.Contains(owner)) owners.Add(owner);
            if (!Find(log)) return false;
            try { mute.Invoke(null, null); muted = true; }
            catch (Exception e) { log("satsuma: restore: MSC's sound not muted: " + (e.InnerException ?? e).Message); }
            return muted;
        }

        // Kept quiet by owner without muting here (MSC's save sign mutes on its own).
        public static void Hold(object owner)
        {
            if (!owners.Contains(owner)) owners.Add(owner);
        }

        public static void Unmute(object owner, Action<string> log)
        {
            owners.Remove(owner);
            if (owners.Count > 0 || !muted) return;
            muted = false;
            try { unmute.Invoke(null, null); }
            catch (Exception e) { log("satsuma: restore: MSC's sound not unmuted: " + (e.InnerException ?? e).Message); }
        }

        // The restores that muted went away without their Unmute (their coroutines' object destroyed by MSC's menu load,
        // which mutes and builds its sound again anyway): nothing to put back.
        public static void Forget()
        {
            muted = false;
            owners.Clear();
        }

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
