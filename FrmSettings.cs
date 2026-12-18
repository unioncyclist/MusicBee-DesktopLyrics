using System;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Windows.Forms;
using Cyotek.Windows.Forms;
using Newtonsoft.Json;

namespace MusicBeePlugin
{
    [SuppressMessage("ReSharper", "LocalizableElement")]
    public partial class FrmSettings : Form
    {
        private Font _font = DefaultFont;
        private readonly SettingsObj _settings;
        private readonly ColorPickerDialog _colorDialog = new ColorPickerDialog();

        public event EventHandler<SettingsObj> SettingsChanged;

        public FrmSettings(SettingsObj settings)
        {
            _settings = settings;
            InitializeComponent();
            comboBoxGradientType.SelectedIndex = 0;
        }

        private void Settings_Load(object sender, EventArgs e)
        {
            _font = _settings.Font;
            try
            {
                btnFont.Text = _font.Name + " "+ _font.Size;
                comboBoxGradientType.SelectedIndex = _settings.GradientType;
                comboBoxAlignment.SelectedIndex = _settings.AlignmentType;
                btnColor1.BackColor = _settings.Color1;
                btnColor2.BackColor = _settings.Color2;
                btnBorderColor.BackColor = _settings.BorderColor;
                barBackgroundOpacity.Value = _settings.BackgroundOpacity;
                checkBoxPreserveSlash.Checked = _settings.PreserveSlash;
                checkBoxAutoHide.Checked = _settings.AutoHide;
                checkBoxNextLineWhenNoTranslation.Checked = _settings.NextLineWhenNoTranslation;
                checkBoxHideWhenUnavailable.Checked = _settings.HideWhenUnavailable;
            }
            catch (Exception)
            {
                // ignored
            }

            BuildAutoClearRow();
        }

        private NumericUpDown numAutoClear;

        /// <summary>
        /// 运行时追加"这一句显示超过 N 秒就淡出"的设置行（0 = 关闭）。
        /// 必须加进 tableLayout 里（而不是直接挂到窗体上）：窗体所有控件都在那张布局表里，
        /// 直接挂窗体会被布局表盖住，而且不会跟随 DPI 缩放。
        /// </summary>
        private void BuildAutoClearRow()
        {
            if (numAutoClear != null) return;

            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(5, 4, 5, 0)
            };

            var label = new Label
            {
                Text = "Fade out a line after",
                AutoSize = true,
                Margin = new Padding(0, 6, 6, 0)
            };

            numAutoClear = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 3600,
                Width = 64,
                Margin = new Padding(0, 3, 6, 0),
                Value = Math.Max(0, Math.Min(3600, _settings.AutoClearSeconds))
            };
            numAutoClear.ValueChanged += (o, e) =>
            {
                _settings.AutoClearSeconds = (int) numAutoClear.Value;
                SettingsChanged?.Invoke(this, _settings);
            };

            var suffix = new Label
            {
                Text = "seconds  (0 = never)",
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 0)
            };

            row.Controls.Add(label);
            row.Controls.Add(numAutoClear);
            row.Controls.Add(suffix);

            // 这张布局表在 Designer 里是 InitializeComponent 的局部变量，只能运行时找出来
            var table = FindTableLayout(this);
            if (table != null)
            {
                table.RowCount += 1;
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                table.Controls.Add(row, 0, table.RowCount - 1);
                table.SetColumnSpan(row, 2);

                // 窗体是固定大小，多出来的一行需要额外高度
                table.PerformLayout();
                var preferred = table.PreferredSize;
                if (preferred.Height > ClientSize.Height)
                    ClientSize = new Size(Math.Max(ClientSize.Width, preferred.Width), preferred.Height);
            }
            else
            {
                Controls.Add(row);
                row.BringToFront();
            }
        }

        private static TableLayoutPanel FindTableLayout(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                var table = child as TableLayoutPanel;
                if (table != null) return table;
                var nested = FindTableLayout(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private void btnFont_Click(object sender, EventArgs e)
        {
            dlgFont.Font = _font;
            var res = dlgFont.ShowDialog();
            if (res != DialogResult.OK && res != DialogResult.Yes) return;
            var font = dlgFont.Font;
            // Force point unit
            _font = new Font(font.FontFamily, font.Size, font.Style, GraphicsUnit.Point, font.GdiCharSet);
            btnFont.Text = _font.Name + " " + _font.Size;
            _settings.Font = _font;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void btnColors_Click(object sender, EventArgs e)
        {
            var button = (Button) sender;
            _colorDialog.Color = button.BackColor;
            var res = _colorDialog.ShowDialog();
            if (res == DialogResult.OK || res == DialogResult.Yes)
                button.BackColor = _colorDialog.Color;
            _settings.Color1 = btnColor1.BackColor;
            _settings.Color2 = btnColor2.BackColor;
            _settings.BorderColor = btnBorderColor.BackColor;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void checkBoxPreserveSlash_CheckedChanged(object sender, EventArgs e)
        {
            _settings.PreserveSlash = checkBoxPreserveSlash.Checked;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void checkBoxAutoHide_CheckedChanged(object sender, EventArgs e)
        {
            _settings.AutoHide = checkBoxAutoHide.Checked;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void checkBoxNextLineWhenNoTranslation_CheckedChanged(object sender, EventArgs e)
        {
            _settings.NextLineWhenNoTranslation = checkBoxNextLineWhenNoTranslation.Checked;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void barBackgroundOpacity_Scroll(object sender, EventArgs e)
        {
            _settings.BackgroundOpacity = barBackgroundOpacity.Value;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void comboBoxGradientType_SelectedIndexChanged(object sender, EventArgs e)
        {
            _settings.GradientType = comboBoxGradientType.SelectedIndex;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void comboBoxAlignment_SelectedIndexChanged(object sender, EventArgs e)
        {
            _settings.AlignmentType = comboBoxAlignment.SelectedIndex;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void checkBoxHideWhenUnavailable_CheckedChanged(object sender, EventArgs e)
        {
            _settings.HideWhenUnavailable = checkBoxHideWhenUnavailable.Checked;
            SettingsChanged?.Invoke(this, _settings);
        }

        private void Settings_FormClosed(object sender, FormClosedEventArgs e)
        {
            _settings.Font = _font;
            _settings.Color1 = btnColor1.BackColor;
            _settings.Color2 = btnColor2.BackColor;
            _settings.BorderColor = btnBorderColor.BackColor;
            _settings.GradientType = comboBoxGradientType.SelectedIndex;
            _settings.AlignmentType = comboBoxAlignment.SelectedIndex;
            _settings.BackgroundOpacity = barBackgroundOpacity.Value;
            _settings.PreserveSlash = checkBoxPreserveSlash.Checked;
            _settings.AutoHide = checkBoxAutoHide.Checked;
            _settings.HideWhenUnavailable = checkBoxHideWhenUnavailable.Checked;
            if (numAutoClear != null) _settings.AutoClearSeconds = (int) numAutoClear.Value;
        }
    }

    public class SettingsObj
    {
        public Color Color1;
        public Color Color2;
        public Color BorderColor;
        public int GradientType;
        public int AlignmentType;
        public int BackgroundOpacity;
        public bool PreserveSlash;
        /// <summary>勾选后，暂停或停止播放时隐藏桌面歌词，恢复播放时重新显示。</summary>
        public bool AutoHide;
        public bool NextLineWhenNoTranslation;
        public bool HideOnStartup;
        public bool HideWhenUnavailable;
        /// <summary>
        /// 当前这一句显示超过这么多秒（按播放进度计）就自动淡出；0 = 关闭。
        /// 字段初始值即默认值：老配置文件里没有这个键时，反序列化会保留 10。
        /// </summary>
        public int AutoClearSeconds = 10;
        public int PosY = -1;
        public int PosX = -1;
        [JsonConverter(typeof(FontConverter))]
        public Font Font;

        public static SettingsObj GenerateDefault()
        {
            var font = new Font(FontFamily.GenericSansSerif, 34.0f, FontStyle.Regular, GraphicsUnit.Point);
            return new SettingsObj
            {
                BorderColor = Color.Black,
                Color1 = Color.GhostWhite,
                Color2 = Color.LightGray,
                Font = font,
                GradientType = 1,
                AlignmentType = 0,
                BackgroundOpacity = 40,
            };
        }
    }

    // This corresponds to items of comboBoxGradientType!
    public enum GradientType
    {
        NoGradient = 0,
        DoubleColor = 1,
        TripleColor = 2
    }

    // This corresponds to items of comboBoxAlignment!
    public enum AlignmentType
    {
        Center = 0,
        Left = 1,
        Right = 2
    }
}
