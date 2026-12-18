using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Timers;
using System.Windows.Forms;
using Newtonsoft.Json;
using Exception = System.Exception;
using Timer = System.Timers.Timer;

namespace MusicBeePlugin
{
    [SuppressMessage("ReSharper", "UnusedMember.Global")]
    // ReSharper disable once ClassNeverInstantiated.Global
    public partial class Plugin
    {
        private const long UpdateIntervalMs = 100L;
        private const string SettingsFileName = "desktopLyrics.json";
        private const string SettingsFileName2 = "desktopLyrics_Window.set";

        // MB related
        private MusicBeeApiInterface _mbApiInterface;
        private readonly PluginInfo _about = new PluginInfo();
        private string SettingsPath => Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), SettingsFileName);
        private string SettingsPath2 => Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), SettingsFileName2);
        // Customed
        private volatile SettingsObj _settings;
        private volatile FrmLyrics _frmLyrics;
        private Timer _timer;
        private LyricsController _lyricsCtrl;
        private readonly object _lock = new object();

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            var versions = Assembly.GetExecutingAssembly().GetName().Version.ToString().Split('.');

            _mbApiInterface = new MusicBeeApiInterface();
            _mbApiInterface.Initialise(apiInterfacePtr);
            _about.PluginInfoVersion = PluginInfoVersion;
            _about.Name = "Desktop Lyrics";
            _about.Description = "Display lyrics on your desktop!";
            _about.Author = "Charlie Jiang";
            _about.TargetApplication = "";   // current only applies to artwork, lyrics or instant messenger name that appears in the provider drop down selector or target Instant Messenger
            _about.Type = PluginType.General;
            _about.VersionMajor = short.Parse(versions[0]);  // your plugin version
            _about.VersionMinor = short.Parse(versions[1]);
            _about.Revision = short.Parse(versions[2]);
            _about.MinInterfaceVersion = MinInterfaceVersion;
            _about.MinApiRevision = MinApiRevision;
            _about.ReceiveNotifications = ReceiveNotificationFlags.PlayerEvents;
            _about.ConfigurationPanelHeight = 0;   // height in pixels that musicbee should reserve in a panel for config settings. When set, a handle to an empty panel will be passed to the Configure function

            _lyricsCtrl = new LyricsController(_mbApiInterface);
            return _about;
        }

        // ReSharper disable once UnusedParameter.Global
        public bool Configure(IntPtr panelHandle)
        {
            var settingsForm = new FrmSettings(_settings);
            settingsForm.SettingsChanged += (sender, settings) => ApplySettings(settings);
            settingsForm.ShowDialog();
            SaveSettings(_settings);
            LyricParser.PreserveSlash = _settings.PreserveSlash;
            _lyricsCtrl.NextLineWhenNoTranslation = _settings.NextLineWhenNoTranslation;
            var frm = _frmLyrics;
            if (frm != null && !frm.IsDisposed)
            {
                frm.Invoke(new Action(() => ApplySettings(_settings)));
            }
            return true;
        }

        /// <summary>
        /// 设置面板里的任何更改都会走这里。除了重绘歌词，还要立刻重新应用播放状态：
        /// 否则在暂停/停止时勾选或取消 "Hide lyrics..."，要等到下一次播放状态变化才生效。
        /// </summary>
        private void ApplySettings(SettingsObj settings)
        {
            var frm = _frmLyrics;
            if (frm == null || frm.IsDisposed) return;
            frm.UpdateFromSettings(settings);
            UpdatePlayState(_mbApiInterface.Player_GetPlayState());
        }

        private void SaveSettings(SettingsObj settings)
        {
            File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(settings));
        }

        public void SaveSettings()
        {
            // Still, we've saved all settings already.
        }

        // MusicBee is closing the plugin (plugin is being disabled by user or MusicBee is shutting down)
        // ReSharper disable once UnusedParameter.Global
        public void Close(PluginCloseReason reason)
        {
            _timer.Stop();
            _frmLyrics?.Invoke(new Action(() =>
            {
                _frmLyrics?.Hide();
                _frmLyrics = null;
            }));
            SaveSettings(_settings);
        }
        
        public void Uninstall()
        {
            if (File.Exists(SettingsPath)) File.Delete(SettingsPath);
            if (File.Exists(SettingsPath2)) File.Delete(SettingsPath2); 
        }

        // ReSharper disable once UnusedParameter.Global
        public void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            // perform some action depending on the notification type
            // ReSharper disable once SwitchStatementMissingSomeCases
            switch (type)
            {
                case NotificationType.PluginStartup:
                    // while (!Debugger.IsAttached) System.Threading.Thread.Sleep(1);
                    try
                    {
                        try
                        {
                            _settings = JsonConvert.DeserializeObject<SettingsObj>(File.ReadAllText(SettingsPath));
                        }
                        catch (Exception)
                        {
                            _settings = SettingsObj.GenerateDefault();
                        }

                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);

                        StartupMenuItem();
                        if (!_settings.HideOnStartup)
                            StartupForm();

                        if (_timer != null && _timer.Enabled) _timer.Enabled = false;
                        _timer = new Timer(UpdateIntervalMs) {AutoReset = false};
                        _timer.Elapsed += TimerTick;
                        _timer.Start();
                    }
                    catch (Exception e)
                    {
                        _mbApiInterface.MB_Trace(e.ToString());
                    }
                    break;
                case NotificationType.PlayStateChanged:
                    UpdatePlayState(_mbApiInterface.Player_GetPlayState());
                    break;
                case NotificationType.NowPlayingLyricsReady:
                    try
                    {
                        UpdateLyrics(force: true);
                    }
                    catch (Exception e)
                    {
                        _mbApiInterface.MB_Trace(e.ToString());
                    }
                    break;
                case NotificationType.TagsChanged:
                    try
                    {
                        UpdateLyrics(force: true);
                    }
                    catch (Exception e)
                    {
                        _mbApiInterface.MB_Trace(e.ToString());
                    }
                    break;
            }
        }

        // Change form according to play state
        private void UpdatePlayState(PlayState state)
        {
            var settings = _settings;
            var frm = _frmLyrics;
            if (settings == null || frm == null || frm.IsDisposed) return;

            // "Hide lyrics when paused or stopped" 开关统一控制暂停与停止两种状态。
            // 关闭开关时，即使从暂停/停止恢复设置，也要把歌词重新显示出来。
            var hide = settings.AutoHide && (state == PlayState.Paused || state == PlayState.Stopped);
            var show = !settings.AutoHide || state == PlayState.Playing;
            if (!hide && !show) return; // Loading / Undefined：状态未定，保持现状

            // 播放状态通知不一定在 UI 线程上；窗口可见性必须回到创建它的线程修改。
            if (frm.InvokeRequired)
            {
                try
                {
                    frm.BeginInvoke(new Action(() => SetLyricsVisible(frm, show)));
                }
                catch (InvalidOperationException)
                {
                    // 窗口在这期间已被销毁/隐藏（例如菜单关闭了 Desktop Lyrics），ObjectDisposedException 也归此类。
                }
                return;
            }

            SetLyricsVisible(frm, show);
        }

        private static void SetLyricsVisible(FrmLyrics frm, bool visible)
        {
            if (frm == null || frm.IsDisposed || frm.Disposing) return;
            if (frm.Visible != visible) frm.Visible = visible;
        }

        private void StartupMenuItem()
        {
            // MenuItem will only be returned before we construct the handler lambda expression, so we have to use a "slot"
            // (which will be filled after MB_AddMenuItem returns) to hold the menuItem to be referred in the closure.
            var menuItemSlot = new ToolStripMenuItem[] { null };

            var menuItem = (ToolStripMenuItem) _mbApiInterface.MB_AddMenuItem(
                "mnuView/Desktop Lyrics", "Toggle Desktop Lyrics visibility.",
                ToggleLyrics);
            menuItemSlot[0] = menuItem;
            menuItem.Checked = !_settings.HideOnStartup;
            return;

            void ToggleLyrics(object sender, EventArgs args)
            {
                var menuItem2 = menuItemSlot[0];
                if (menuItem2 == null) return; // BUG: multithread race condition

                menuItem2.Checked = !menuItem2.Checked;
                if (!menuItem2.Checked)
                    _frmLyrics?.Dispose();
                else
                    StartupForm();
                _settings.HideOnStartup = !menuItem2.Checked;
                SaveSettings(_settings);
            }
        }

        private void StartupForm()
        {
            _frmLyrics?.Dispose();
            var f = (Form)Control.FromHandle(_mbApiInterface.MB_GetWindowHandle());
            f.Invoke(new Action(() =>
            {
                _frmLyrics = new FrmLyrics(_settings);
                _frmLyrics.Show();
                try
                {
                    UpdateLyrics(force: true);
                }
                catch (Exception e)
                {
                    _mbApiInterface.MB_Trace(e.ToString());
                }
                // 启动/通过菜单重新打开歌词时也按开关同步：AutoHide 开启且当前暂停/停止时不应先把歌词晾出来。
                UpdatePlayState(_mbApiInterface.Player_GetPlayState());
            }));
        }

        private void TimerTick(object sender, ElapsedEventArgs args)
        {
            Debug.Assert(sender is Timer);
            try
            {
                UpdateLyrics();
            }
            catch (Exception e)
            {
                _mbApiInterface.MB_Trace(e.ToString());
            }
            ((Timer) sender).Start();
        }

        private string _line1, _line2;

        // 自动淡出用的状态：记录"当前这句是从歌曲哪个位置开始显示的"。
        // 按播放进度计时而不是墙钟，暂停、拖动进度都不会误判。
        private double _lineStartMs;
        private double _lineEntryTimeMs = double.NaN;
        private bool _autoCleared;

        private void UpdateLyrics(bool force = false)
        {
            lock (_lock)
            {
                if (_frmLyrics == null) return;
                var entry = _lyricsCtrl.UpdateLyrics(!_settings.HideWhenUnavailable);
                if (entry == null && _line1 != "")
                {
                    _line1 = "";
                    _line2 = null;
                    ResetAutoClear();
                    _frmLyrics.Clear();
                    return;
                }

                if (entry == null) return;

                var position = _mbApiInterface.Player_GetPosition();   // ms
                var autoClearMs = _settings.AutoClearSeconds > 0 ? _settings.AutoClearSeconds * 1000.0 : 0.0;

                // "还是同一句"：文本相同而且时间戳相同。同一句歌词重复出现时时间戳不同，按新的一句处理。
                var sameLine = !force
                               && entry.LyricLine1 == _line1
                               && entry.LyricLine2 == _line2
                               && !double.IsNaN(_lineEntryTimeMs)
                               && Math.Abs(entry.TimeMs - _lineEntryTimeMs) < 0.5;

                if (sameLine)
                {
                    if (autoClearMs <= 0) return;

                    if (position + 500 < _lineStartMs)
                    {
                        // 用户往回拖了：这一句重新出场
                        _lineStartMs = position;
                        _autoCleared = false;
                        ShowLine(entry);
                        return;
                    }

                    if (!_autoCleared && position - _lineStartMs > autoClearMs)
                    {
                        _autoCleared = true;
                        var frmToFade = _frmLyrics;
                        if (frmToFade != null) frmToFade.BeginInvoke(new Action(frmToFade.FadeOutLine));
                    }
                    return;
                }

                _lineStartMs = position;
                _lineEntryTimeMs = entry.TimeMs;
                _autoCleared = false;
                ShowLine(entry);
                _line1 = entry.LyricLine1;
                _line2 = entry.LyricLine2;
            }
        }

        private void ShowLine(LyricsController.LyricView entry)
        {
            var frm = _frmLyrics;
            if (frm == null) return;
            frm.BeginInvoke(new Action<string, string>(frm.UpdateLyrics), entry.LyricLine1, entry.LyricLine2);
        }

        private void ResetAutoClear()
        {
            _lineStartMs = 0;
            _lineEntryTimeMs = double.NaN;
            _autoCleared = false;
        }

        public string[] GetProviders() { return null; }
   }
}
