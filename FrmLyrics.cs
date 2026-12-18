using System;
using System.Drawing;
using System.Windows.Forms;
using Unmanaged;

namespace MusicBeePlugin
{
    public partial class FrmLyrics : Form
    {
        private SettingsObj _settings;
        private System.Windows.Forms.Timer _keepTopTimer;
        public FrmLyrics(SettingsObj settings)
        {
            _settings = settings;
            
            InitializeComponent();
        }
        
        private void FrmLyrics_Load(object sender, EventArgs e)
        {
            // TODO: multi-screen support
            var scrBounds = Screen.PrimaryScreen.Bounds;
            LyricsRenderer.SetDpi(DeviceDpi);
            Width = scrBounds.Width;
            Height = 150;
            if (_settings.PosY < 0)
            {
                Top = scrBounds.Height - Height - 150;
                Left = 0;
            }
            else
            {
                Top = _settings.PosY;
                Left = _settings.PosX;
            }

            TopMost = true;

            UnmanagedHelper.SetTopMost(this);
            StartKeepTopTimer();
            UpdateFromSettings(_settings);

            Move += (o, args) =>
            {
                _settings.PosX = Left;
                _settings.PosY = Top;
            };
            FormClosing += (o, args) =>
            {
                if (args.CloseReason == CloseReason.UserClosing)
                    args.Cancel = true;
            };
        }
        
        public void UpdateFromSettings(SettingsObj settings)
        {
            _settings = settings;
            LyricsRenderer.UpdateFromSettings(settings, Width);

            Redraw();
        }

        private void Redraw()
        {
            if (_line1 == null)
            {
                Clear();
                return;
            }

            if (_line2 == null)
            {
                DrawLyrics1Line(_line1);
                return;
            }
            DrawLyrics2Line(_line1, _line2);
        }

        public void Clear()
        {
            if (_line1 != "")
                DrawLyrics1Line("");
            _line1 = "";
        }

        private string _line1, _line2;
        public void UpdateLyrics(string line1, string line2)
        {
            _line1 = line1;
            _line2 = line2;
            Redraw();
        }

        private void DrawLyrics1Line(string lyrics)
        {
            using (var g = CreateGraphics())
            {
                var bitmap = LyricsRenderer.Render1LineLyrics(lyrics, g);

                if (bitmap == null)
                    return;

                StopFade();
                using (bitmap)
                {
                    if (Width != bitmap.Width) Width = bitmap.Width;
                    if (Height != bitmap.Height) Height = bitmap.Height;

                    GdiplusHelper.SetBitmap(bitmap, 255, Handle, Left, Top, Width, Height);
                    RememberFrame(bitmap);
                }
            }
        }

        private void DrawLyrics2Line(string line1, string line2)
        {
            using (var g = CreateGraphics())
            {
                var bitmap = LyricsRenderer.Render2LineLyrics(line1, line2, g);

                if (bitmap == null)
                    return;

                StopFade();
                using (bitmap)
                {
                    if (Width != bitmap.Width) Width = bitmap.Width;
                    if (Height != bitmap.Height) Height = bitmap.Height;

                    GdiplusHelper.SetBitmap(bitmap, 255, Handle, Left, Top, Width, Height);
                    RememberFrame(bitmap);
                }
            }
        }

        // ---- 自动淡出 ----------------------------------------------------------
        // 插件按"下一句的时间戳"切换歌词，所以间奏很长、或者最后一句之后没有下一句时，
        // 同一行会挂很久。这里提供"这一句显示超过 N 秒就自己淡出"的能力，
        // 由 Plugin 按播放进度判断时机后调 FadeOutLine()（详见 DesktopLyrics.cs）。
        private Bitmap _lastFrame;
        private System.Windows.Forms.Timer _fadeTimer;
        private int _fadeAlpha;

        private void RememberFrame(Bitmap bitmap)
        {
            if (_lastFrame != null)
            {
                _lastFrame.Dispose();
                _lastFrame = null;
            }
            _lastFrame = (Bitmap) bitmap.Clone();
        }

        /// <summary>把当前这一帧淡出到全透明（~320 ms），之后的歌词照常以 255 不透明度绘制。</summary>
        public void FadeOutLine()
        {
            if (IsDisposed || !IsHandleCreated || _lastFrame == null)
            {
                Clear();
                return;
            }

            StopFade();
            _fadeAlpha = 255;
            _fadeTimer = new System.Windows.Forms.Timer { Interval = 40 };
            _fadeTimer.Tick += (o, args) => FadeStep();
            _fadeTimer.Start();
        }

        private void FadeStep()
        {
            if (IsDisposed || !IsHandleCreated || _lastFrame == null)
            {
                StopFade();
                return;
            }

            _fadeAlpha -= 34;
            if (_fadeAlpha <= 0) _fadeAlpha = 0;

            try
            {
                GdiplusHelper.SetBitmap(_lastFrame, (byte) _fadeAlpha, Handle, Left, Top, Width, Height);
            }
            catch (Exception)
            {
                StopFade();
            }

            if (_fadeAlpha == 0) StopFade();
        }

        private void StopFade()
        {
            if (_fadeTimer == null) return;
            _fadeTimer.Stop();
            _fadeTimer.Dispose();
            _fadeTimer = null;
        }

        private void FrmLyrics_MouseDown(object sender, MouseEventArgs e)
        {
            if (!Visible) return;
            Unmanaged.Unmanaged.ReleaseCapture();
            if (e.Button != MouseButtons.Left) return;
            Unmanaged.Unmanaged.SendMessage(Handle, 0x00A1, new IntPtr(0x0002), null);
        }

        /// <summary>
        /// 上游插件只在 FrmLyrics_Load 里置顶一次（TopMost + SetWindowPos HWND_TOPMOST）。
        /// 之后只要有别的窗口被激活，歌词窗口就会被踩回普通 Z 序，而插件里再没有任何代码
        /// 把它抬回去 —— 这就是"刚启动 MusicBee 时歌词在最上面、切一次窗口就被遮挡"的原因。
        ///
        /// 这里每秒复查一次：只有当压在歌词上方的那个窗口"看得见、且与歌词区域有重叠"时，
        /// 才重申一次置顶。闲置时零调用，也不会去和任务栏、输入法候选框等系统置顶窗口抢位置。
        /// </summary>
        private void StartKeepTopTimer()
        {
            if (_keepTopTimer != null) return;

            _keepTopTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _keepTopTimer.Tick += (o, args) => KeepTopMost();
            _keepTopTimer.Start();

            // 菜单 View → Desktop Lyrics 关闭歌词时，插件走的是 _frmLyrics.Dispose()。
            // Form.Dispose() 只触发 Disposed、不触发 FormClosed（已实测），所以两个都挂。
            Disposed += (o, args) =>
            {
                StopKeepTopTimer();
                StopFade();
                if (_lastFrame != null)
                {
                    _lastFrame.Dispose();
                    _lastFrame = null;
                }
            };
            FormClosed += (o, args) => StopKeepTopTimer();
        }

        private void StopKeepTopTimer()
        {
            if (_keepTopTimer == null) return;
            _keepTopTimer.Stop();
            _keepTopTimer.Dispose();
            _keepTopTimer = null;
        }

        private void KeepTopMost()
        {
            if (IsDisposed || !IsHandleCreated || !Visible) return;
            if (!HasVisibleOverlappingWindowAbove()) return;

            UnmanagedHelper.TrySetTopMost(this);
        }

        /// <summary>
        /// 沿着 Z 序往上逐层找：只要上方存在"看得见 + 和歌词区域重叠"的窗口，就说明歌词被压住了。
        /// 不能只看紧邻的那一层 —— 那层往往是输入法/工具栏之类 0x0 的隐藏辅助窗口，
        /// 否则会永远判成"没人压着"，一次也不会重申置顶。
        /// </summary>
        private bool HasVisibleOverlappingWindowAbove()
        {
            var h = Handle;
            for (var i = 0; i < 128; i++)
            {
                h = Unmanaged.Unmanaged.GetWindow(h, Unmanaged.Unmanaged.GW_HWNDPREV);
                if (h == IntPtr.Zero) return false;
                if (!Unmanaged.Unmanaged.IsWindowVisible(h)) continue;
                if (OverlapsWith(h)) return true;
            }
            return false;
        }

        private bool OverlapsWith(IntPtr other)
        {
            if (!Unmanaged.Unmanaged.GetWindowRect(Handle, out var mine)) return false;
            if (!Unmanaged.Unmanaged.GetWindowRect(other, out var theirs)) return false;

            return mine.Left < theirs.Right && theirs.Left < mine.Right
                && mine.Top < theirs.Bottom && theirs.Top < mine.Bottom;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }
    }
}
