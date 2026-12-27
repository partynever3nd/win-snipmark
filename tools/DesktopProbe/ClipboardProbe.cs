using System;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Windows;

// Use a private, non-interactive window station for this diagnostic only.
// The normal user's clipboard is never read, cleared or used as a fallback.
internal static class ClipboardProbe
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowStation(string name, uint flags, uint access, nint attributes);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetProcessWindowStation(nint station);
    [DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint attributes);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    public static void Run()
    {
        var original = GetProcessWindowStation();
        var sequence = GetClipboardSequenceNumber();
        var name = "SnipMarkTest" + Guid.NewGuid().ToString("N");
        var station = CreateWindowStation(name, 0, 0x0000037f, 0);
        if (station == 0 || station == original || !SetProcessWindowStation(station))
            throw new Win32Exception();
        var desktop = CreateDesktop("Default", 0, 0, 0, 0x01ff, 0);
        if (desktop == 0) throw new Win32Exception();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (!SetThreadDesktop(desktop) || GetThreadDesktop(GetCurrentThreadId()) != desktop ||
                    GetProcessWindowStation() != station) throw new Win32Exception();
                var image = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr32, null,
                    new int[] { 0xff0000, 0x00ff00, 0x0000ff, 0x010203, 0x0a84ff, 0xfedcba }, 12);
                ImageOutput.Copy(image);
                // Launch an independent WinForms reader in this test station.
                var info = new STARTUPINFO { size = Marshal.SizeOf<STARTUPINFO>(), desktop = name + @"\Default" };
                var command = new System.Text.StringBuilder("powershell.exe -NoProfile -NonInteractive -STA -Command \"Add-Type -AssemblyName System.Windows.Forms; $i=[Windows.Forms.Clipboard]::GetImage(); if($null -eq $i -or $i.Width -ne 3 -or $i.Height -ne 2){exit 21}; if(($i.GetPixel(0,0).ToArgb() -band 0xffffff) -ne 0xff0000 -or ($i.GetPixel(2,1).ToArgb() -band 0xffffff) -ne 0xfedcba){exit 22};exit 0\"");
                string shell = System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                if (!CreateProcess(shell, command, 0, 0, false, 0x08000000, 0, null, ref info, out var child)) throw new Win32Exception();
                try
                {
                    if (WaitForSingleObject(child.process, 15000) != 0 || !GetExitCodeProcess(child.process, out var code))
                        throw new TimeoutException("Clipboard reader did not complete.");
                    if (code != 0) throw new InvalidOperationException($"Clipboard reader failed: {code}");
                }
                finally { CloseHandle(child.thread); CloseHandle(child.process); }
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (!SetProcessWindowStation(original)) throw new Win32Exception();
        Console.WriteLine($"Interactive clipboard unchanged: {sequence == GetClipboardSequenceNumber()}");
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        Console.WriteLine("Isolated WPF to WinForms image paste: OK");
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int size;
        public string? reserved, desktop, title;
        public uint x, y, w, h, cols, rows, fill, flags;
        public ushort show, length;
        public nint extra, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Child { public nint process, thread; public uint pid, tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string app, System.Text.StringBuilder cmd, nint procAttrs, nint threadAttrs, bool inherit, uint flags, nint env, string? dir, ref STARTUPINFO info, out Child child);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint h, uint timeout);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint h, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
}
