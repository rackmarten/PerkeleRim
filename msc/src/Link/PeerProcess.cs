using System;
using System.Runtime.InteropServices;

namespace PerkeleRim
{
    // The other game's process, held open while linked (SkyrimWatch's exited): a handle taken while it runs keeps
    // answering for that process even once its id is reused. Windows only.
    public sealed class PeerProcess : IDisposable
    {
        const uint Synchronize = 0x00100000;
        const uint QueryLimitedInformation = 0x1000;
        const uint WaitObject0 = 0;
        const uint WaitTimeout = 0x102;
        const int InvalidParameter = 87;  // OpenProcess: no process has that id

        IntPtr handle = IntPtr.Zero;
        uint pid;

        // Holds pid's process (letting go of another one held before); false when it can't be opened (gone already).
        public bool Hold(uint id)
        {
            if (id == pid && handle != IntPtr.Zero) return true;
            Dispose();
            if (id == 0) return false;
            handle = OpenProcess(Synchronize | QueryLimitedInformation, false, id);
            if (handle == IntPtr.Zero) return false;
            pid = id;
            return true;
        }

        // Whether pid's process ended: true it did, false it runs, null when it can't tell (not the one held, and opening
        // it now fails for another reason than there being no such process).
        public bool? Exited(uint id)
        {
            if (id != pid || handle == IntPtr.Zero)
            {
                if (!Hold(id)) return Marshal.GetLastWin32Error() == InvalidParameter ? true : (bool?)null;
            }
            uint wait = WaitForSingleObject(handle, 0);
            if (wait == WaitObject0) return true;
            if (wait == WaitTimeout) return false;
            return null;
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero) CloseHandle(handle);
            handle = IntPtr.Zero;
            pid = 0;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);
    }
}
