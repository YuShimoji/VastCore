using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Only the child uses this desktop. Never call SwitchDesktop or activate a window
// on the interactive desktop, even while Unity creates its splash window.
public static class ExplorationDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int size;
        public string reserved, desktop, title;
        public int x, y, width, height, columns, rows, fill, flags;
        public short show, reservedSize;
        public IntPtr reservedData, stdin, stdout, stderr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr process, thread;
        public uint pid, tid;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode,
        uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string exe, StringBuilder commandLine,
        IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags,
        IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo child);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    public static int? Run(string exe, string arguments, int timeoutMs)
    {
        if (timeoutMs <= 0) throw new ArgumentOutOfRangeException("timeoutMs");
        string name = "Exploration-" + Guid.NewGuid().ToString("N");
        var desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var startup = new StartupInfo { size = Marshal.SizeOf(typeof(StartupInfo)), desktop = name };
            var command = new StringBuilder("\"" + exe + "\" " + arguments);
            ProcessInfo child;
            IntPtr foreground = GetForegroundWindow();
            if (!CreateProcess(exe, command, IntPtr.Zero, IntPtr.Zero, false, 0,
                IntPtr.Zero, null, ref startup, out child)) throw new Win32Exception();
            CloseHandle(child.thread);
            try
            {
                Console.WriteLine("Smoke PID {0}, desktop {1}", child.pid, name);
                var timer = Stopwatch.StartNew();
                int samples = 0, changed = 0;
                uint wait;
                using (var audio = new ExplorationAudioMeter())
                {
                    do
                    {
                        samples++;
                        if (GetForegroundWindow() != foreground) changed++;
                        audio.Sample(child.pid, timer.ElapsedMilliseconds);
                        wait = WaitForSingleObject(child.process, 10);
                    } while (wait == 258 && timer.ElapsedMilliseconds < timeoutMs);
                    Console.WriteLine("Foreground HWND={0}, changed samples={1}/{2}", foreground, changed, samples);
                }
                if (wait == 258) // WAIT_TIMEOUT
                {
                    if (!TerminateProcess(child.process, 2)) throw new Win32Exception();
                    WaitForSingleObject(child.process, 5000);
                    return null;
                }
                int code;
                if (wait != 0 || !GetExitCodeProcess(child.process, out code)) throw new Win32Exception();
                return code;
            }
            finally { CloseHandle(child.process); }
        }
        finally { CloseDesktop(desktop); }
    }
}
