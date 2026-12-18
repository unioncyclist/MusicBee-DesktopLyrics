// TopmostProbe — offline A/B test for the Desktop Lyrics topmost patch.
//
// Loads a given mb_DesktopLyrics.dll by reflection (works for both the upstream
// 1.10.0 build and our patched 1.11.0), creates the real FrmLyrics window,
// deliberately reproduces the reported failure (demote the lyrics window to the
// normal z-order band and put an overlapping window on top of it), then waits and
// reports whether the window climbed back above that blocker.
//
// Exit code 0 = recovered (patch works), 1 = stayed covered (patch missing/broken).
//
// Build:  csc /target:exe /out:TopmostProbe.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll TopmostProbe.cs
// Run:    TopmostProbe.exe <path-to-mb_DesktopLyrics.dll>

using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;

internal static class TopmostProbe
{
    private const uint GW_HWNDNEXT = 2;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;

    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    // 32-bit user32 has no GetWindowLongPtr export; pick the right one at runtime.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLongW(IntPtr hWnd, int index);
    private static long ExStyle(IntPtr hWnd)
    {
        return IntPtr.Size == 8 ? (long)GetWindowLongPtrW(hWnd, -20) : GetWindowLongW(hWnd, -20);
    }

    /// <summary>0-based position in the real z-order chain (0 = topmost window on screen).</summary>
    private static int ZIndex(IntPtr target)
    {
        if (target == IntPtr.Zero) return -1;
        int i = 0;
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
        {
            if (h == target) return i;
            i++;
        }
        return -1;
    }

    private static bool IsTopmost(IntPtr hwnd)
    {
        return (ExStyle(hwnd) & 0x8) != 0;
    }

    private static string Style(IntPtr hwnd)
    {
        var ex = ExStyle(hwnd);
        return "ex=0x" + ex.ToString("X8") + " topmost=" + ((ex & 0x8) != 0);
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("usage: TopmostProbe.exe <mb_DesktopLyrics.dll>");
            return 2;
        }

        var dllPath = args[0];
        Console.WriteLine("plugin : " + dllPath);

        // Assembly.LoadFrom refuses files carrying the Mark-of-the-Web in .NET Framework
        // (FileLoadException 0x80131515), so read the image and load it from bytes.
        var asm = Assembly.Load(System.IO.File.ReadAllBytes(dllPath));
        Console.WriteLine("version: " + asm.GetName().Version);

        Application.EnableVisualStyles();

        // Control experiment: does topmost work at all in THIS process?
        var ctl = new Form { Width = 200, Height = 80, Text = "CONTROL" };
        ctl.Show();
        Pump(100);
        ctl.TopMost = true;
        Pump(100);
        Console.WriteLine("CONTROL: plain form in this process -> " + Style(ctl.Handle));
        ctl.Close();
        Pump(100);

        var settingsType = asm.GetType("MusicBeePlugin.SettingsObj", true);
        var settings = settingsType.GetMethod("GenerateDefault",
            BindingFlags.Public | BindingFlags.Static).Invoke(null, null);

        var formType = asm.GetType("MusicBeePlugin.FrmLyrics", true);
        var lyrics = (Form)Activator.CreateInstance(formType, new object[] { settings });

        // Trace the ex-style across the plugin's own Load handler, then sample every 50 ms.
        var loadEvent = typeof(Form).GetEvent("Load");
        loadEvent.AddEventHandler(lyrics, new EventHandler(delegate
        {
            Console.WriteLine("TRACE Load END      : " + Style(lyrics.Handle));
        }));
        lyrics.Load += delegate { };

        lyrics.Show();
        Console.WriteLine("TRACE after Show() : " + Style(lyrics.Handle));
        var prevStyle = Style(lyrics.Handle);
        for (var i = 1; i <= 20; i++)
        {
            Pump(50);
            var cur = Style(lyrics.Handle);
            if (cur != prevStyle)
            {
                Console.WriteLine("TRACE change @" + (i * 50) + "ms : " + cur);
                prevStyle = cur;
            }
        }

        Console.WriteLine("DEBUG-B: " + Style(lyrics.Handle));
        var update = formType.GetMethod("UpdateLyrics", new[] { typeof(string), typeof(string) });
        update.Invoke(lyrics, new object[] { "TOPMOST PROBE 置顶探针", null });
        Pump(500);

        var lyricsHwnd = lyrics.Handle;
        Console.WriteLine("DEBUG-A: WinForms.TopMost=" + lyrics.TopMost + " visible=" + lyrics.Visible +
                          " handleCreated=" + lyrics.IsHandleCreated + " hwnd=0x" + lyricsHwnd.ToString("X8") +
                          " " + Style(lyricsHwnd));
        var bounds = lyrics.Bounds;

        // --- diagnostics: does SetWindowPos on THIS window work at all? ---
        Console.WriteLine("DIAG1 own SetWindowPos -> " + SetWindowPos(lyricsHwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE) + " err=" + Marshal.GetLastWin32Error() + " " + Style(lyricsHwnd));
        Pump(200);
        Console.WriteLine("DIAG2 after 200ms       " + Style(lyricsHwnd) + " hwnd=0x" + lyrics.Handle.ToString("X8"));
        Pump(1500);
        Console.WriteLine("DIAG3 after 1.5s (timer?) " + Style(lyricsHwnd) + " hwnd=0x" + lyrics.Handle.ToString("X8"));
        Console.WriteLine("lyrics : hwnd=0x" + lyricsHwnd.ToString("X8") + " bounds=" + bounds +
                          " topmost=" + IsTopmost(lyricsHwnd) + " z=" + ZIndex(lyricsHwnd));

        // Overlapping blocker, normal (non-topmost) window -> simulates DSH/browser/game launcher.
        var blocker = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Bounds = bounds,
            BackColor = Color.Black,
            ShowInTaskbar = false,
            Text = "TOPMOST PROBE BLOCKER"
        };
        blocker.Show();
        var blockerHwnd = blocker.Handle;

        // Reproduce the failure: kick the lyrics window out of the topmost band, then
        // put the blocker on top of it (this is exactly what a window switch did to it).
        SetWindowPos(lyricsHwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SetWindowPos(blockerHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
        SetForegroundWindow(blockerHwnd);
        Pump(400);

        int zBefore = ZIndex(lyricsHwnd), bBefore = ZIndex(blockerHwnd);
        Console.WriteLine("REPRO  : lyrics z=" + zBefore + " blocker z=" + bBefore +
                          "  covered=" + (zBefore > bBefore));

        // The patched build re-asserts once a second; the upstream build never does.
        Pump(2600);

        int zAfter = ZIndex(lyricsHwnd), bAfter = ZIndex(blockerHwnd);
        bool recovered = zAfter >= 0 && zAfter < bAfter;
        Console.WriteLine("AFTER  : lyrics z=" + zAfter + " blocker z=" + bAfter +
                          " topmost=" + IsTopmost(lyricsHwnd) + "  recovered=" + recovered);

        blocker.Close();
        lyrics.Close();
        Pump(200);

        Console.WriteLine(recovered ? "RESULT : PASS (lyrics reclaimed the top)" : "RESULT : FAIL (lyrics stayed covered)");
        return recovered ? 0 : 1;
    }
}
