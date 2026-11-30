using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RouteQuiet
{
    internal sealed class MainWindow : Form
    {
        private const string AppName = "Screen Share Echo Fix";
        private static readonly Color Background = Color.FromArgb(34, 34, 43);
        private static readonly Color Inset = Color.FromArgb(25, 25, 34);
        private static readonly Color SettingsSurface = Color.FromArgb(42, 41, 55);
        private static readonly Color Foreground = Color.FromArgb(244, 243, 252);
        private static readonly Color Secondary = Color.FromArgb(190, 187, 206);
        private static readonly Color Violet = Color.FromArgb(192, 182, 255);
        private static readonly Color Indigo = Color.FromArgb(83, 72, 175);
        private static readonly Color Accent = Color.FromArgb(144, 223, 172);

        private readonly Font titleFont = new Font("Segoe UI", 20, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Segoe UI", 10);
        private readonly ToolTip statusTip = new ToolTip();
        private readonly Label statusText;
        private readonly Panel stateDot;
        private readonly CheckBox autoFixCheck;
        private readonly CheckBox startupCheck;
        private readonly CheckBox trayCheck;
        private bool applyingSettings;

        public MainWindow()
        {
            Text = AppName;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Background;
            ForeColor = Foreground;
            Font = bodyFont;
            MaximizeBox = false;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(440, 336);
            MinimumSize = new Size(432, 363);

            var root = CreateLayout(1, 3, Background);
            root.Padding = new Padding(24, 19, 24, 22);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
            root.Controls.Add(CreateHeader(), 0, 0);

            var statusCard = CreateLayout(2, 1, Inset);
            statusCard.Margin = new Padding(0, 8, 0, 13);
            statusCard.Padding = new Padding(16, 8, 14, 8);
            statusCard.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 21));
            statusCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            stateDot = new Panel { Size = new Size(8, 8), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            stateDot.Paint += PaintDot;
            statusText = CreateLabel("", bodyFont, Foreground);
            statusText.AccessibleRole = AccessibleRole.StaticText;
            statusCard.Controls.Add(stateDot, 0, 0);
            statusCard.Controls.Add(statusText, 1, 0);
            root.Controls.Add(statusCard, 0, 1);

            autoFixCheck = CreateSetting("&Automatically detect and mute", 0);
            startupCheck = CreateSetting("Start &with Windows", 1);
            trayCheck = CreateSetting("Start in system &tray", 2);
            autoFixCheck.CheckedChanged += delegate { RaiseSettingChange(AutoFixChanged, autoFixCheck); };
            startupCheck.CheckedChanged += delegate { RaiseSettingChange(StartupChanged, startupCheck); };
            trayCheck.CheckedChanged += delegate { RaiseSettingChange(StartInTrayChanged, trayCheck); };

            var settings = CreateLayout(1, 3, SettingsSurface);
            settings.Padding = new Padding(13, 5, 13, 5);
            settings.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
            settings.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
            settings.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
            settings.Controls.Add(autoFixCheck, 0, 0);
            settings.Controls.Add(startupCheck, 0, 1);
            settings.Controls.Add(trayCheck, 0, 2);
            root.Controls.Add(settings, 0, 2);
            Controls.Add(root);
            UpdateState(false, false, false, true, 0, "Starting " + AppName + "\u2026");
        }

        public event Action<bool> AutoFixChanged;
        public event Action<bool> StartupChanged;
        public event Action<bool> StartInTrayChanged;

        public void UpdateState(bool autoFix, bool launchAtSignIn, bool startInTray, bool busy, int mutedCount, string status)
        {
            applyingSettings = true;
            try
            {
                autoFixCheck.Checked = autoFix;
                startupCheck.Checked = launchAtSignIn;
                trayCheck.Checked = startInTray;
                autoFixCheck.Enabled = !busy;
                startupCheck.Enabled = !busy;
                trayCheck.Enabled = !busy;
            }
            finally
            {
                applyingSettings = false;
            }

            stateDot.ForeColor = autoFix ? (mutedCount > 0 ? Accent : Violet) : Secondary;
            statusText.Text = status ?? "";
            if (statusTip.GetToolTip(statusText) != statusText.Text)
                statusTip.SetToolTip(statusText, statusText.Text);
        }

        public void ShowForUser()
        {
            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                titleFont.Dispose();
                bodyFont.Dispose();
                statusTip.Dispose();
            }
        }

        private Control CreateHeader()
        {
            var header = CreateLayout(2, 1, Background);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var waveform = new Panel
            {
                Size = new Size(44, 44),
                Anchor = AnchorStyles.Left,
                Margin = Padding.Empty,
                BackColor = Color.FromArgb(57, 52, 91)
            };
            waveform.Paint += PaintWaveform;
            header.Controls.Add(waveform, 0, 0);

            var brand = CreateLayout(1, 2, Background);
            brand.Padding = new Padding(0, 1, 0, 6);
            brand.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            brand.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            brand.Controls.Add(CreateLabel(AppName, titleFont, Foreground), 0, 0);
            brand.Controls.Add(CreateLabel("For SteelSeries GG Sonar + Discord", bodyFont, Secondary), 0, 1);
            header.Controls.Add(brand, 1, 0);
            return header;
        }

        private static TableLayoutPanel CreateLayout(int columns, int rows, Color color)
        {
            var layout = new TableLayoutPanel
            {
                ColumnCount = columns,
                RowCount = rows,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                BackColor = color
            };
            if (rows == 1)
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (columns == 1)
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return layout;
        }

        private static Label CreateLabel(string value, Font font, Color color)
        {
            return new Label
            {
                Text = value,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Font = font,
                ForeColor = color,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
        }

        private CheckBox CreateSetting(string text, int tabIndex)
        {
            var checkbox = new CheckBox
            {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(4, 0, 0, 0),
                TabIndex = tabIndex,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = SettingsSurface,
                ForeColor = Foreground,
                Font = bodyFont
            };
            checkbox.FlatAppearance.BorderColor = Secondary;
            checkbox.FlatAppearance.CheckedBackColor = Indigo;
            checkbox.FlatAppearance.MouseOverBackColor = Color.FromArgb(57, 52, 91);
            return checkbox;
        }

        private void RaiseSettingChange(Action<bool> handler, CheckBox checkbox)
        {
            if (!applyingSettings && checkbox.Enabled && handler != null)
                handler(checkbox.Checked);
        }

        private static void PaintWaveform(object sender, PaintEventArgs args)
        {
            Control mark = (Control)sender;
            float scale = Math.Min(mark.ClientSize.Width, mark.ClientSize.Height) / 44f;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            args.Graphics.ScaleTransform(scale, scale);
            using (var pen = new Pen(Violet, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                args.Graphics.DrawLine(pen, 12, 19, 12, 25);
                args.Graphics.DrawLine(pen, 19, 13, 19, 31);
                args.Graphics.DrawLine(pen, 26, 17, 26, 27);
                args.Graphics.DrawLine(pen, 33, 22, 33.5f, 22);
            }
        }

        private static void PaintDot(object sender, PaintEventArgs args)
        {
            Control dot = (Control)sender;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(dot.ForeColor))
                args.Graphics.FillEllipse(fill, dot.ClientRectangle);
        }
    }
}
