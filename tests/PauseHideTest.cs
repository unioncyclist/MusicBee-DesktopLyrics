// PauseHideTest — offline regression checks for the 1.13.0 pause/stop auto-hide fix.
//
// Build (x86 so the UI matches MusicBee):
//   csc -nologo -target:exe -platform:x86 -out:PauseHideTest.exe ^
//       -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Core.dll PauseHideTest.cs
// Run:
//   PauseHideTest.exe <path-to-mb_DesktopLyrics.dll>

using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq.Expressions;
using System.Reflection;
using System.Windows.Forms;

internal static class PauseHideTest
{
    private static int _checks;
    private static int _failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
        if (!ok) _failures++;
        Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + name + (detail != "" ? "  [" + detail + "]" : ""));
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
    }

    private static object ParseState(Type stateType, string name)
    {
        return Enum.Parse(stateType, name);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception e)
        {
            for (var x = e; x != null; x = x.InnerException)
                Console.WriteLine("EXCEPTION: " + x.GetType().FullName + ": " + x.Message + "\n" + x.StackTrace);
            return 4;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("usage: PauseHideTest.exe <path-to-mb_DesktopLyrics.dll>");
            return 2;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (o, e) =>
        {
            Console.WriteLine("UNHANDLED: " + e.Exception);
            Environment.Exit(3);
        };
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var asm = Assembly.Load(System.IO.File.ReadAllBytes(args[0]));
        Console.WriteLine("version: " + asm.GetName().Version);
        var versionOk = asm.GetName().Version.ToString() == "1.13.0.0";
        Check("assembly version is 1.13.0.0", versionOk, asm.GetName().Version.ToString());

        var settingsType = asm.GetType("MusicBeePlugin.SettingsObj", true);
        var settings = settingsType.GetMethod("GenerateDefault", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
        var autoHideField = settingsType.GetField("AutoHide");
        autoHideField.SetValue(settings, true);

        var formType = asm.GetType("MusicBeePlugin.FrmLyrics", true);
        var form = (Form)Activator.CreateInstance(formType, new object[] { settings });
        form.StartPosition = FormStartPosition.Manual;
        form.Bounds = new Rectangle(80, 240, 900, 90);
        form.Show();
        Pump(500);

        var pluginType = asm.GetType("MusicBeePlugin.Plugin", true);
        var plugin = Activator.CreateInstance(pluginType);
        pluginType.GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(plugin, settings);
        pluginType.GetField("_frmLyrics", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(plugin, form);

        var stateType = asm.GetType("MusicBeePlugin.Plugin+PlayState", true);
        var updatePlayState = pluginType.GetMethod("UpdatePlayState", BindingFlags.NonPublic | BindingFlags.Instance);

        Action<string> send = name => updatePlayState.Invoke(plugin, new[] { ParseState(stateType, name) });

        Console.WriteLine("UI-thread state matrix:");
        Check("initial form visible", form.Visible);
        send("Paused"); Check("AutoHide=true, Paused -> hidden", !form.Visible, "Visible=" + form.Visible);
        send("Playing"); Check("AutoHide=true, Playing -> visible", form.Visible, "Visible=" + form.Visible);
        send("Stopped"); Check("AutoHide=true, Stopped -> hidden", !form.Visible, "Visible=" + form.Visible);
        send("Loading"); Check("AutoHide=true, Loading while hidden -> stays hidden", !form.Visible, "Visible=" + form.Visible);
        send("Playing"); Check("AutoHide=true, Playing after Stopped -> visible", form.Visible, "Visible=" + form.Visible);
        send("Undefined"); Check("AutoHide=true, Undefined while visible -> stays visible", form.Visible, "Visible=" + form.Visible);
        send("Paused"); Check("AutoHide=true, Paused again -> hidden", !form.Visible, "Visible=" + form.Visible);

        autoHideField.SetValue(settings, false);
        send("Paused"); Check("AutoHide=false, Paused -> visible", form.Visible, "Visible=" + form.Visible);
        send("Stopped"); Check("AutoHide=false, Stopped -> visible", form.Visible, "Visible=" + form.Visible);
        send("Playing"); Check("AutoHide=false, Playing -> visible", form.Visible, "Visible=" + form.Visible);
        send("Loading"); Check("AutoHide=false, Loading -> visible", form.Visible, "Visible=" + form.Visible);

        autoHideField.SetValue(settings, true);
        send("Paused"); Check("AutoHide re-enabled while paused -> hidden", !form.Visible, "Visible=" + form.Visible);

        Console.WriteLine("cross-thread notifications (BeginInvoke path):");
        var workerPause = new System.Threading.Thread(() => send("Playing"));
        workerPause.Start(); workerPause.Join(); Pump(400);
        Check("worker thread Playing -> visible", form.Visible, "Visible=" + form.Visible);
        var workerPaused = new System.Threading.Thread(() => send("Paused"));
        workerPaused.Start(); workerPaused.Join(); Pump(400);
        Check("worker thread Paused -> hidden", !form.Visible, "Visible=" + form.Visible);
        var workerStopped = new System.Threading.Thread(() => send("Playing"));
        workerStopped.Start(); workerStopped.Join(); Pump(400);
        Check("worker thread Playing again -> visible", form.Visible, "Visible=" + form.Visible);

        // Give Plugin a fake MusicBee API whose Player_GetPlayState always reports Paused,
        // so the real ApplySettings -> UpdatePlayState path can be exercised offline.
        var apiType = asm.GetType("MusicBeePlugin.Plugin+MusicBeeApiInterface", true);
        var api = Activator.CreateInstance(apiType);
        var getStateDelegateType = asm.GetType("MusicBeePlugin.Plugin+Player_GetPlayStateDelegate", true);
        var pausedState = ParseState(stateType, "Paused");
        var fakeGetState = Expression.Lambda(getStateDelegateType, Expression.Constant(pausedState, stateType)).Compile();
        apiType.GetField("Player_GetPlayState", BindingFlags.Public | BindingFlags.Instance).SetValue(api, fakeGetState);
        pluginType.GetField("_mbApiInterface", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(plugin, api);
        var applySettings = pluginType.GetMethod("ApplySettings", BindingFlags.NonPublic | BindingFlags.Instance);
        autoHideField.SetValue(settings, true);
        send("Paused");
        Pump(100);
        Check("fake API path prepared: AutoHide=true + Paused -> hidden", !form.Visible, "Visible=" + form.Visible);

        Console.WriteLine("settings dialog binding:");
        var dlgType = asm.GetType("MusicBeePlugin.FrmSettings", true);
        var dlg = (Form)Activator.CreateInstance(dlgType, new object[] { settings });
        dlg.Show();
        Pump(500);
        var checkBox = (CheckBox)dlgType.GetField("checkBoxAutoHide", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(dlg);
        Check("checkbox text describes paused and stopped", checkBox.Text == "Hide lyrics when paused or stopped", checkBox.Text);
        Check("checkbox initially reflects AutoHide=true", checkBox.Checked);
        Check("checkbox is fully inside the settings dialog", checkBox.Right < dlg.ClientSize.Width && checkBox.Bottom < dlg.ClientSize.Height,
              "checkbox=" + checkBox.Bounds + " client=" + dlg.ClientSize);
        // Event is EventHandler<SettingsObj>; attach dynamically without referencing private plugin types at compile time.
        var eventField = dlgType.GetField("SettingsChanged", BindingFlags.NonPublic | BindingFlags.Instance);
        var eventType = eventField.FieldType;
        var slot = new EventHandlerProxy();
        slot.Callback = s => applySettings.Invoke(plugin, new[] { s });
        var d = Delegate.CreateDelegate(eventType, slot, typeof(EventHandlerProxy).GetMethod("OnSettingsChanged"));
        eventField.SetValue(dlg, Delegate.Combine((Delegate)eventField.GetValue(dlg), d));

        checkBox.Checked = false; Pump(150);
        Check("unchecking updates settings.AutoHide=false", !(bool)autoHideField.GetValue(settings));
        Check("unchecking immediately shows lyrics while paused (live SettingsChanged binding)", form.Visible, "Visible=" + form.Visible);
        checkBox.Checked = true; Pump(150);
        Check("checking updates settings.AutoHide=true", (bool)autoHideField.GetValue(settings));
        Check("checking immediately hides lyrics while paused (live SettingsChanged binding)", !form.Visible, "Visible=" + form.Visible);
        Check("SettingsChanged fires on each toggle", slot.Calls == 2, "calls=" + slot.Calls);

        var shot = new Bitmap(dlg.Width, dlg.Height);
        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(dlg.Location, Point.Empty, dlg.Size);
        shot.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-1.13.0.png"));
        shot.Dispose();
        Console.WriteLine("  saved screenshot: settings-1.13.0.png");
        dlg.Close();
        Pump(150);

        form.Close();
        Pump(250);

        Console.WriteLine("RESULT : " + (_failures == 0 ? "PASS" : "FAIL") + " (" + (_checks - _failures) + "/" + _checks + " checks)");
        return _failures == 0 ? 0 : 1;
    }

    private sealed class EventHandlerProxy
    {
        public int Calls;
        public Action<object> Callback;
        public void OnSettingsChanged(object sender, object settings) { Calls++; if (Callback != null) Callback(settings); }
    }
}
