# Live, end-to-end verification of the patched Desktop Lyrics plugin.
#
#   powershell -ExecutionPolicy Bypass -File .\live-verify.ps1
#
# Sequence:
#   1. find the real "Desktop Lyrics" window
#   2. strip WS_EX_TOPMOST (this is the degraded state the upstream build gets stuck in)
#   3. raise an ordinary, non-topmost window exactly over the lyrics strip
#      (that is what DSH / a browser / a game launcher does to it)
#   4. poll for up to 5 s: does the plugin promote the lyrics window again?
#
# Exit code 0 = PASS, 1 = FAIL, 2 = lyrics window not found.
# Run from a 64-bit PowerShell: a 32-bit process gets ACCESS_DENIED on another
# process's window under UIPI, which would make the test inconclusive.

Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public static class LyricsLive
{
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr p);
    private delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

    private static bool IsTopmost(IntPtr h) { return ((long)GetWindowLongPtrW(h, -20) & 0x8) != 0; }

    private static IntPtr FindLyrics()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr p)
        {
            if (!IsWindowVisible(h)) return true;
            var t = new StringBuilder(256); GetWindowTextW(h, t, 256);
            if (t.ToString() != "Desktop Lyrics") return true;
            var c = new StringBuilder(256); GetClassNameW(h, c, 256);
            if (!c.ToString().StartsWith("WindowsForms10.")) return true;
            found = h; return false;
        }, IntPtr.Zero);
        return found;
    }

    public static int Run()
    {
        var lyrics = FindLyrics();
        if (lyrics == IntPtr.Zero)
        {
            Console.WriteLine("RESULT : FAIL - Desktop Lyrics window not found (MusicBee running? plugin enabled?)");
            return 2;
        }

        uint pid; GetWindowThreadProcessId(lyrics, out pid);
        RECT r; GetWindowRect(lyrics, out r);
        Console.WriteLine("lyrics : hwnd=0x" + lyrics.ToString("X8") + " ownerPid=" + pid +
                          " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                          " topmost=" + IsTopmost(lyrics));

        // 1. degrade exactly like the upstream build ends up
        var demoted = false;
        for (var i = 0; i < 5 && !demoted; i++)
        {
            SetWindowPos(lyrics, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
            System.Threading.Thread.Sleep(40);
            demoted = !IsTopmost(lyrics);
        }
        Console.WriteLine("STEP 1 : demoted=" + demoted + " topmost=" + IsTopmost(lyrics));
        if (!demoted)
        {
            Console.WriteLine("RESULT : INCONCLUSIVE - could not strip WS_EX_TOPMOST (run this from 64-bit PowerShell)");
            return 1;
        }

        // 2. put an ordinary window on top of the strip
        var blocker = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(r.Left, r.Top, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top)),
            BackColor = Color.Black,
            ShowInTaskbar = false,
            Text = "LIVE-VERIFY BLOCKER"
        };
        blocker.Show();
        SetWindowPos(blocker.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
        SetForegroundWindow(blocker.Handle);
        Console.WriteLine("STEP 2 : ordinary window raised over the lyrics strip");

        // 3. does the plugin promote itself back?
        var sw = Stopwatch.StartNew();
        var promoted = false;
        while (sw.ElapsedMilliseconds < 5000)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(50);
            if (IsTopmost(lyrics)) { promoted = true; break; }
        }
        var took = sw.ElapsedMilliseconds;
        Console.WriteLine("STEP 3 : topmost=" + promoted + " after " + took + " ms");

        blocker.Close();

        if (!promoted)
        {
            SetWindowPos(lyrics, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
            Console.WriteLine("RESULT : FAIL - lyrics stayed degraded (patch not active); restored topmost manually");
            return 1;
        }

        Console.WriteLine("RESULT : PASS - plugin promoted the lyrics window " + took + " ms after being covered");
        return 0;
    }
}
"@

exit [LyricsLive]::Run()
