// FadeSettingsTest — offline checks for the 1.12.0 auto-fade feature.
//
//   1. assembly version
//   2. SettingsObj.AutoClearSeconds default (this is what makes an OLD
//      desktopLyrics.json without the key behave as 10 instead of 0)
//   3. real fade-out: draw a line, capture the pixels, FadeOutLine(), capture again
//   4. the settings dialog actually grows and shows a NumericUpDown
//
// Build: csc -nologo -target:exe -platform:x86 -out:FadeSettingsTest.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll FadeSettingsTest.cs

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

internal static class FadeSettingsTest
{
    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
    }

    /// <summary>Pixels in the captured region that differ from pure black.</summary>
    private static long Ink(Rectangle r, string saveAs = null)
    {
        using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            if (saveAs != null) bmp.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, saveAs), ImageFormat.Png);
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = Math.Abs(data.Stride) * data.Height;
                var buf = new byte[bytes];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buf, 0, bytes);
                long n = 0;
                for (var i = 0; i < bytes; i += 4)
                    if (buf[i] > 40 || buf[i + 1] > 40 || buf[i + 2] > 40) n++;
                return n;
            }
            finally { bmp.UnlockBits(data); }
        }
    }

    private static NumericUpDown FindNumeric(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            var n = c as NumericUpDown;
            if (n != null) return n;
            var nested = FindNumeric(c);
            if (nested != null) return nested;
        }
        return null;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("usage: FadeSettingsTest.exe <mb_DesktopLyrics.dll>"); return 2; }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (o, e) =>
        {
            Console.WriteLine("UNHANDLED: " + e.Exception);
            Environment.Exit(3);
        };
        AppDomain.CurrentDomain.UnhandledException += (o, e) =>
        {
            Console.WriteLine("UNHANDLED: " + e.ExceptionObject);
            Environment.Exit(3);
        };

        Application.EnableVisualStyles();
        var asm = Assembly.Load(System.IO.File.ReadAllBytes(args[0]));
        Console.WriteLine("1) version            : " + asm.GetName().Version);

        var settingsType = asm.GetType("MusicBeePlugin.SettingsObj", true);
        // raw instance = field initializers only; this is what an OLD desktopLyrics.json
        // (no AutoClearSeconds key) ends up with after deserialization
        var raw = Activator.CreateInstance(settingsType);
        var def = settingsType.GetField("AutoClearSeconds").GetValue(raw);
        Console.WriteLine("2) default AutoClear  : " + def + "   (expected 10)");

        // the form needs the full default object (real Font), like Plugin does on a fresh config
        var fresh = settingsType.GetMethod("GenerateDefault", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);

        var formType = asm.GetType("MusicBeePlugin.FrmLyrics", true);
        var form = (Form)Activator.CreateInstance(formType, new object[] { fresh });
        form.StartPosition = FormStartPosition.Manual;
        form.Bounds = new Rectangle(100, 300, 900, 90);
        form.Show();
        Pump(400);

        var update = formType.GetMethod("UpdateLyrics", new[] { typeof(string), typeof(string) });
        update.Invoke(form, new object[] { "La La La La La 永不停息的音乐", null });
        Pump(400);

        // FrmLyrics_Load repositions itself, so capture wherever it actually ended up.
        var region = form.Bounds;

        // black backdrop behind the strip so "ink" only counts the lyric glyphs
        var backdrop = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(region.X - 10, region.Y - 10, region.Width + 20, region.Height + 20),
            BackColor = Color.Black,
            ShowInTaskbar = false,
            TopMost = true
        };
        backdrop.Show();   // must stay ABOVE every other normal window, else we measure their UI
        // Both windows are now topmost; re-assert the lyrics form as the topmost-group leader
        // so the black backdrop sits immediately behind the strip, not over it.
        form.TopMost = false;
        form.TopMost = true;
        Pump(300);
        Console.WriteLine("   form bounds        : " + form.Bounds);
        var before = Ink(region, "fade-1-before.png");
        Console.WriteLine("3) ink before fade    : " + before + " px");

        var fade = formType.GetMethod("FadeOutLine", BindingFlags.Public | BindingFlags.Instance);
        fade.Invoke(form, null);
        Pump(700);
        var after = Ink(region, "fade-2-after.png");
        Console.WriteLine("   ink after fade     : " + after + " px");

        // a new line must come back at full opacity
        update.Invoke(form, new object[] { "新的一句 NEW LINE", null });
        Pump(400);
        var revived = Ink(region, "fade-3-revived.png");
        Console.WriteLine("   ink after new line : " + revived + " px");

        var fadeOk = before > 500 && after < before / 10 && revived > 500;
        Console.WriteLine("   fade test          : " + (fadeOk ? "PASS" : "FAIL"));

        // 4) settings dialog
        var settingsFormType = asm.GetType("MusicBeePlugin.FrmSettings", true);
        var dlg = (Form)Activator.CreateInstance(settingsFormType, new object[] { fresh });
        dlg.Show();
        Pump(600);
        NumericUpDown numeric = FindNumeric(dlg);
        Console.WriteLine("4) settings ClientSize: " + dlg.ClientSize.Width + "x" + dlg.ClientSize.Height);
        Console.WriteLine("   numeric parent     : " + (numeric != null ? numeric.Parent.GetType().Name : "-"));
        if (numeric != null) Console.WriteLine("   numeric in client  : " + (numeric.Bottom < dlg.ClientSize.Height ? "yes" : "CLIPPED"));
        Console.WriteLine("   numeric found      : " + (numeric != null ? "yes, value=" + numeric.Value : "NO"));
        if (numeric != null) Console.WriteLine("   control bounds     : " + numeric.Bounds);
        Pump(300);
        using (var shot = new Bitmap(dlg.Width, dlg.Height))
        {
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(dlg.Location, Point.Empty, dlg.Size);
            shot.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-1.12.0.png"), ImageFormat.Png);
        }
        Console.WriteLine("   screenshot         : settings-1.12.0.png");
        dlg.Close();

        backdrop.Close();
        form.Close();
        Pump(200);

        var ok = fadeOk && Equals(def, 10) && numeric != null;
        Console.WriteLine(ok ? "RESULT : PASS" : "RESULT : FAIL");
        return ok ? 0 : 1;
    }
}
