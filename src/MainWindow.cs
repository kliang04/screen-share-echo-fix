using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RouteQuiet
{
    internal sealed class MainWindow : Form
    {
        private static readonly Color Background = Color.FromArgb(13, 22, 31);
        private static readonly Color Surface = Color.FromArgb(23, 36, 48);
        private static readonly Color Inset = Color.FromArgb(17, 28, 38);
        private static readonly Color Border = Color.FromArgb(48, 67, 80);
        private static readonly Color Foreground = Color.FromArgb(240, 246, 249);
        private static readonly Color Secondary = Color.FromArgb(179, 198, 210);
        private static readonly Color Accent = Color.FromArgb(107, 222, 200);
        private static readonly Color Selection = Color.FromArgb(31, 79, 81);

        private readonly Font brandFont = new Font("Segoe UI", 26, FontStyle.Bold);
        private readonly Font headingFont = new Font("Segoe UI", 15, FontStyle.Bold);
        private readonly Font emphasisFont = new Font("Segoe UI", 10, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Segoe UI", 10);
        private readonly Font smallFont = new Font("Segoe UI", 9);
        private readonly ToolTip tips = new ToolTip();
        private readonly Label protectionState;
        private readonly Label targetApplication;
        private readonly Label targetEndpoint;
        private readonly Label inventorySummary;
        private readonly Label emptyTable;
        private readonly Label selectionNote;
        private readonly Label statusLabel;
        private readonly Button protectionButton;
        private readonly Button clearButton;
        private readonly Button refreshButton;
        private readonly Button selectButton;
        private readonly CheckBox startupCheck;
        private readonly ComboBox endpointFilter;
        private readonly DataGridView sessionTable;

        private AudioSnapshot snapshot;
        private List<AudioSessionInfo> visibleSessions = new List<AudioSessionInfo>();
        private MuteRule savedRule;
        private bool applyingSnapshot;
        private bool updatingStartup;
        private bool isBusy;

        public MainWindow()
        {
            Text = "RouteQuiet";
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Background;
            ForeColor = Foreground;
            Font = bodyFont;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1060, 690);
            MinimumSize = new Size(850, 655);

            protectionState = CreateLabel("No target saved", bodyFont, Secondary);
            targetApplication = CreateLabel("No session selected", emphasisFont, Foreground);
            targetEndpoint = CreateLabel("Choose a session from the table.", smallFont, Secondary);
            inventorySummary = CreateLabel("Waiting for the playback inventory", smallFont, Secondary);
            inventorySummary.AccessibleName = "Playback inventory summary";
            emptyTable = CreateLabel("Discovering playback sessions.", bodyFont, Secondary);
            emptyTable.TextAlign = ContentAlignment.MiddleCenter;
            emptyTable.Padding = new Padding(16);
            emptyTable.BackColor = Inset;
            selectionNote = CreateLabel("Select a session to set the mute target.", smallFont, Secondary);
            statusLabel = CreateLabel("Starting RouteQuiet…", smallFont, Foreground);
            statusLabel.AccessibleName = "RouteQuiet status";

            protectionButton = CreateButton("&Start protection", false);
            clearButton = CreateButton("&Clear target", false);
            refreshButton = CreateButton("&Refresh", false);
            selectButton = CreateButton("&Use selected session", true);
            startupCheck = new CheckBox
            {
                Text = "Launch at sign-&in",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = Surface,
                ForeColor = Foreground,
                Font = bodyFont
            };
            startupCheck.FlatAppearance.BorderColor = Secondary;

            endpointFilter = new ComboBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 7, 0, 2),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed,
                FlatStyle = FlatStyle.Flat,
                BackColor = Inset,
                ForeColor = Foreground,
                Font = bodyFont,
                ItemHeight = 23,
                MaxDropDownItems = 12,
                AccessibleName = "Filter by playback device"
            };
            endpointFilter.DrawItem += DrawEndpointChoice;
            endpointFilter.Items.Add(new EndpointChoice(null, "All playback devices"));
            endpointFilter.SelectedIndex = 0;
            sessionTable = CreateSessionTable();

            SuspendLayout();
            var root = CreateLayout(1, 3, Background);
            root.Padding = new Padding(20, 0, 20, 16);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.Controls.Add(CreateHeader(), 0, 0);

            var content = CreateLayout(2, 1, Background);
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 256));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.Controls.Add(CreateSidebar(), 0, 0);
            content.Controls.Add(CreateInventory(), 1, 0);
            root.Controls.Add(content, 0, 1);
            root.Controls.Add(CreateStatusBar(), 0, 2);
            Controls.Add(root);

            refreshButton.Click += delegate { Raise(RefreshRequested); };
            protectionButton.Click += delegate { Raise(ProtectionToggleRequested); };
            clearButton.Click += delegate { Raise(ClearRuleRequested); };
            selectButton.Click += delegate
            {
                AudioSessionInfo session = SelectedSession();
                Action<AudioSessionInfo> handler = RuleSelected;
                if (!isBusy && CanSaveTarget(session) && handler != null)
                    handler(session);
            };
            startupCheck.CheckedChanged += delegate
            {
                Action<bool> handler = StartupToggled;
                if (!updatingStartup && !isBusy && handler != null)
                    handler(startupCheck.Checked);
            };
            endpointFilter.SelectedIndexChanged += delegate
            {
                if (!applyingSnapshot)
                    SynchronizeSessions();
            };
            sessionTable.SelectionChanged += delegate
            {
                if (!applyingSnapshot)
                    UpdateSelection();
            };

            UpdateState(null, false, 0, false, "Starting RouteQuiet…", true);
            ResumeLayout(true);
        }

        public event Action RefreshRequested;
        public event Action<AudioSessionInfo> RuleSelected;
        public event Action ClearRuleRequested;
        public event Action ProtectionToggleRequested;
        public event Action<bool> StartupToggled;

        public void ShowForUser()
        {
            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Activate();
        }

        public void ApplySnapshot(AudioSnapshot newSnapshot)
        {
            snapshot = newSnapshot;
            applyingSnapshot = true;
            try
            {
                SynchronizeEndpoints();
            }
            finally
            {
                applyingSnapshot = false;
            }
            SynchronizeSessions();
        }

        public void UpdateState(MuteRule rule, bool enabled, int mutedCount, bool startupEnabled, string status, bool busy)
        {
            isBusy = busy;
            bool hasRule = rule != null && !string.IsNullOrWhiteSpace(rule.Application)
                && !string.IsNullOrWhiteSpace(rule.EndpointId);
            savedRule = hasRule ? rule : null;

            if (!hasRule)
                protectionState.Text = "No target saved";
            else if (!enabled)
                protectionState.Text = "Protection stopped";
            else if (mutedCount == 0)
                protectionState.Text = "Protection enabled";
            else
                protectionState.Text = mutedCount == 1 ? "1 matching session muted" : mutedCount + " matching sessions muted";

            protectionState.ForeColor = hasRule && enabled ? Accent : Secondary;
            targetApplication.Text = hasRule ? rule.Application : "No target saved";
            targetEndpoint.Text = hasRule
                ? DeviceName(rule.EndpointName)
                : "Choose a session from the table.";
            SetToolTip(targetApplication);
            SetToolTip(targetEndpoint);

            protectionButton.Text = hasRule && enabled ? "&Stop protection" : "&Start protection";
            protectionButton.Enabled = !busy && hasRule;
            clearButton.Enabled = !busy && hasRule;
            refreshButton.Enabled = !busy;
            startupCheck.Enabled = !busy;
            updatingStartup = true;
            try
            {
                startupCheck.Checked = startupEnabled;
            }
            finally
            {
                updatingStartup = false;
            }

            statusLabel.Text = status ?? "";
            SetToolTip(statusLabel);
            UpdateSelection();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                tips.Dispose();
                brandFont.Dispose();
                headingFont.Dispose();
                emphasisFont.Dispose();
                bodyFont.Dispose();
                smallFont.Dispose();
            }
        }

        private Control CreateHeader()
        {
            var header = CreateLayout(2, 1, Background);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var mark = new Panel
            {
                Size = new Size(42, 42),
                Anchor = AnchorStyles.Left,
                Margin = Padding.Empty,
                BackColor = Selection
            };
            mark.Paint += PaintMark;
            header.Controls.Add(mark, 0, 0);

            var title = CreateLayout(1, 2, Background);
            title.Padding = new Padding(0, 9, 0, 8);
            title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            title.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            title.Controls.Add(CreateLabel("RouteQuiet", brandFont, Foreground), 0, 0);
            title.Controls.Add(CreateLabel("Windows playback session control", bodyFont, Secondary), 0, 1);
            header.Controls.Add(title, 1, 0);
            return header;
        }

        private static void PaintMark(object sender, PaintEventArgs e)
        {
            Control mark = (Control)sender;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float unit = Math.Min(mark.ClientSize.Width, mark.ClientSize.Height) / 42f;
            e.Graphics.ScaleTransform(unit, unit);
            using (var pen = new Pen(Accent, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawLine(pen, 11, 18, 11, 24);
                e.Graphics.DrawLine(pen, 18, 12, 18, 30);
                e.Graphics.DrawLine(pen, 25, 16, 25, 26);
                e.Graphics.DrawLine(pen, 31, 21, 31.5f, 21);
            }
        }

        private Control CreateSidebar()
        {
            var sidebar = CreateLayout(1, 4, Background);
            sidebar.Margin = new Padding(0, 0, 12, 0);
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 129));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 153));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var protection = CreateLayout(1, 4, Surface);
            protection.Padding = new Padding(14, 12, 14, 12);
            protection.Margin = new Padding(0, 0, 0, 12);
            protection.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            protection.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            protection.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            protection.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            protection.Controls.Add(CreateLabel("Protection", emphasisFont, Foreground), 0, 0);
            protection.Controls.Add(protectionState, 0, 1);
            protection.Controls.Add(protectionButton, 0, 3);
            sidebar.Controls.Add(protection, 0, 0);

            var target = CreateLayout(1, 5, Surface);
            target.Padding = new Padding(14, 12, 14, 12);
            target.Margin = new Padding(0, 0, 0, 12);
            target.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            target.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            target.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            target.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            target.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            target.Controls.Add(CreateLabel("Saved target", smallFont, Secondary), 0, 0);
            target.Controls.Add(targetApplication, 0, 1);
            target.Controls.Add(targetEndpoint, 0, 2);
            target.Controls.Add(clearButton, 0, 4);
            sidebar.Controls.Add(target, 0, 1);

            var launch = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Surface,
                Margin = new Padding(0, 0, 0, 12),
                Padding = new Padding(14, 0, 14, 0)
            };
            launch.Controls.Add(startupCheck);
            sidebar.Controls.Add(launch, 0, 2);

            var caution = CreateLabel("RouteQuiet mutes the entire matching session, including local audio.", smallFont, Secondary);
            caution.AutoEllipsis = false;
            caution.TextAlign = ContentAlignment.TopLeft;
            caution.Padding = new Padding(14, 3, 14, 0);
            sidebar.Controls.Add(caution, 0, 3);
            return sidebar;
        }

        private Control CreateInventory()
        {
            var inventory = CreateLayout(1, 6, Surface);
            inventory.Padding = new Padding(16, 14, 16, 14);
            inventory.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            inventory.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            inventory.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            inventory.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            inventory.RowStyles.Add(new RowStyle(SizeType.Absolute, 9));
            inventory.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            var toolbar = CreateLayout(2, 1, Surface);
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            toolbar.Controls.Add(CreateLabel("Playback sessions", headingFont, Foreground), 0, 0);
            toolbar.Controls.Add(refreshButton, 1, 0);
            inventory.Controls.Add(toolbar, 0, 0);

            var filters = CreateLayout(2, 1, Surface);
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filters.Controls.Add(CreateLabel("Playback device", smallFont, Secondary), 0, 0);
            filters.Controls.Add(endpointFilter, 1, 0);
            inventory.Controls.Add(filters, 0, 1);
            inventory.Controls.Add(inventorySummary, 0, 2);

            var tableHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Inset };
            tableHost.Controls.Add(sessionTable);
            tableHost.Controls.Add(emptyTable);
            sessionTable.Visible = false;
            inventory.Controls.Add(tableHost, 0, 3);

            var actions = CreateLayout(2, 1, Surface);
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
            selectionNote.Margin = new Padding(0, 0, 10, 0);
            selectionNote.AutoEllipsis = false;
            actions.Controls.Add(selectionNote, 0, 0);
            actions.Controls.Add(selectButton, 1, 0);
            inventory.Controls.Add(actions, 0, 5);
            return inventory;
        }

        private Control CreateStatusBar()
        {
            var bar = CreateLayout(2, 1, Inset);
            bar.Margin = new Padding(0, 10, 0, 0);
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 3));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Accent, Margin = Padding.Empty }, 0, 0);
            statusLabel.Padding = new Padding(12, 0, 12, 0);
            bar.Controls.Add(statusLabel, 1, 0);
            return bar;
        }

        private DataGridView CreateSessionTable()
        {
            var grid = new DataGridView
            {
                AccessibleName = "Playback sessions",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                BackgroundColor = Inset,
                BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 32,
                EnableHeadersVisualStyles = false,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = Border,
                RowHeadersVisible = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                StandardTab = true
            };
            grid.RowTemplate.Height = 33;
            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Inset,
                ForeColor = Foreground,
                SelectionBackColor = Selection,
                SelectionForeColor = Foreground,
                Font = smallFont,
                Padding = new Padding(5, 0, 4, 0)
            };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Surface,
                ForeColor = Secondary,
                SelectionBackColor = Surface,
                SelectionForeColor = Foreground,
                Font = smallFont,
                Padding = new Padding(5, 0, 4, 0)
            };
            grid.Columns.Add(CreateColumn("Application", 30, 104));
            grid.Columns.Add(CreateColumn("Playback device", 36, 117));
            grid.Columns.Add(CreateColumn("PID", 10, 50));
            grid.Columns.Add(CreateColumn("State", 12, 65));
            grid.Columns.Add(CreateColumn("Audio", 12, 68));
            return grid;
        }

        private void DrawEndpointChoice(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= endpointFilter.Items.Count)
                return;

            bool editing = (args.State & DrawItemState.ComboBoxEdit) != 0;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected && !editing ? Selection : Inset))
                args.Graphics.FillRectangle(fill, args.Bounds);

            Rectangle textBounds = Rectangle.Inflate(args.Bounds, -6, 0);
            TextRenderer.DrawText(args.Graphics, endpointFilter.Items[args.Index].ToString(), bodyFont,
                textBounds, Foreground, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            args.DrawFocusRectangle();
        }

        private void SynchronizeEndpoints()
        {
            EndpointChoice selected = endpointFilter.SelectedItem as EndpointChoice;
            string selectedId = selected == null ? null : selected.Id;
            int endpointCount = snapshot == null ? 0 : snapshot.Endpoints.Count;
            bool unchanged = endpointFilter.Items.Count == endpointCount + 1;
            for (int i = 0; unchanged && i < endpointCount; i++)
            {
                AudioEndpointInfo endpoint = snapshot.Endpoints[i];
                EndpointChoice choice = (EndpointChoice)endpointFilter.Items[i + 1];
                unchanged = SameEndpoint(choice.Id, endpoint.Id) && choice.Text == DeviceName(endpoint.Name);
            }
            if (unchanged)
                return;

            endpointFilter.BeginUpdate();
            try
            {
                endpointFilter.Items.Clear();
                endpointFilter.Items.Add(new EndpointChoice(null, "All playback devices"));
                int matchingIndex = 0;
                if (snapshot != null)
                {
                    foreach (AudioEndpointInfo endpoint in snapshot.Endpoints)
                    {
                        int index = endpointFilter.Items.Add(new EndpointChoice(endpoint.Id, DeviceName(endpoint.Name)));
                        if (selectedId != null && SameEndpoint(endpoint.Id, selectedId))
                            matchingIndex = index;
                    }
                }
                endpointFilter.SelectedIndex = matchingIndex;
            }
            finally
            {
                endpointFilter.EndUpdate();
            }
        }

        private void SynchronizeSessions()
        {
            AudioSessionInfo selected = SelectedSession();
            EndpointChoice device = endpointFilter.SelectedItem as EndpointChoice;
            var sessions = new List<AudioSessionInfo>();
            if (snapshot != null)
            {
                foreach (AudioSessionInfo session in snapshot.Sessions)
                {
                    if (device == null || device.Id == null || SameEndpoint(session.EndpointId, device.Id))
                        sessions.Add(session);
                }
            }

            bool sameRows = sessions.Count == visibleSessions.Count;
            for (int i = 0; sameRows && i < sessions.Count; i++)
                sameRows = SameSession(visibleSessions[i], sessions[i]);

            applyingSnapshot = true;
            try
            {
                if (sameRows)
                {
                    for (int i = 0; i < sessions.Count; i++)
                        RefreshRow(sessionTable.Rows[i], sessions[i]);
                }
                else
                {
                    RebuildRows(sessions, selected);
                }
                visibleSessions = sessions;
            }
            finally
            {
                applyingSnapshot = false;
            }

            emptyTable.Visible = sessions.Count == 0;
            sessionTable.Visible = sessions.Count != 0;
            UpdateInventorySummary(device, sessions.Count);
            UpdateSelection();
        }

        private void RebuildRows(List<AudioSessionInfo> sessions, AudioSessionInfo previouslySelected)
        {
            int scrollIndex = sessionTable.FirstDisplayedScrollingRowIndex;
            AudioSessionInfo topSession = scrollIndex >= 0 ? visibleSessions[scrollIndex] : null;
            int matchingIndex = -1;
            sessionTable.SuspendLayout();
            try
            {
                sessionTable.Rows.Clear();
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo session = sessions[i];
                    sessionTable.Rows.Add(RowValues(session));
                    if (SameSession(previouslySelected, session))
                        matchingIndex = i;
                    if (SameSession(topSession, session))
                        scrollIndex = i;
                }

                sessionTable.CurrentCell = matchingIndex >= 0 ? sessionTable.Rows[matchingIndex].Cells[0] : null;
                sessionTable.ClearSelection();
                if (matchingIndex >= 0)
                    sessionTable.Rows[matchingIndex].Selected = true;
                if (sessionTable.Visible && scrollIndex >= 0 && sessions.Count > 0)
                    sessionTable.FirstDisplayedScrollingRowIndex = Math.Min(scrollIndex, sessions.Count - 1);
            }
            finally
            {
                sessionTable.ResumeLayout();
            }
        }

        private static void RefreshRow(DataGridViewRow row, AudioSessionInfo session)
        {
            object[] values = RowValues(session);
            for (int i = 0; i < values.Length; i++)
            {
                if (!Equals(row.Cells[i].Value, values[i]))
                    row.Cells[i].Value = values[i];
            }
        }

        private static object[] RowValues(AudioSessionInfo session)
        {
            return new object[]
            {
                string.IsNullOrWhiteSpace(session.Application) ? "Unknown application" : session.Application,
                DeviceName(session.EndpointName),
                session.ProcessId > 0 ? session.ProcessId.ToString() : "—",
                session.Active ? "Active" : "Inactive",
                session.IsMuted ? "Muted" : "Unmuted"
            };
        }

        private void UpdateInventorySummary(EndpointChoice device, int visibleCount)
        {
            if (snapshot == null)
                return;

            bool filtered = device != null && device.Id != null;
            string count = NumberAndLabel(visibleCount, "session", "sessions");
            inventorySummary.Text = filtered
                ? count + " on this device"
                : count + "   \u00b7   " + NumberAndLabel(snapshot.Endpoints.Count, "playback device", "playback devices");
            if (snapshot.SkippedEndpoints > 0)
                inventorySummary.Text += "   \u00b7   " + NumberAndLabel(snapshot.SkippedEndpoints, "device unavailable", "devices unavailable");
            SetToolTip(inventorySummary);

            if (snapshot.SkippedEndpoints > 0)
                emptyTable.Text = "No sessions were found in this view. Some playback devices could not be inspected.";
            else if (snapshot.Endpoints.Count == 0)
                emptyTable.Text = "Windows reported no playback devices.";
            else if (filtered)
                emptyTable.Text = "No sessions on this device. Play audio in the application to create a session.";
            else
                emptyTable.Text = "No playback sessions found. Play audio in an application to create a session.";
        }

        private void UpdateSelection()
        {
            AudioSessionInfo session = SelectedSession();
            bool canSaveTarget = CanSaveTarget(session);
            selectButton.Text = savedRule == null ? "&Use selected session" : "&Replace target";
            selectButton.Enabled = !isBusy && canSaveTarget;
            if (session == null)
                selectionNote.Text = "Select a session to set the mute target.";
            else if (!CanTarget(session))
                selectionNote.Text = "RouteQuiet needs an application name and playback device to save this target.";
            else if (!canSaveTarget)
                selectionNote.Text = "This application and device already match the saved target.";
            else
                selectionNote.Text = "Save this application and device, then start protection.";
        }

        private AudioSessionInfo SelectedSession()
        {
            if (sessionTable.SelectedRows.Count == 0)
                return null;

            int index = sessionTable.SelectedRows[0].Index;
            return index >= 0 && index < visibleSessions.Count ? visibleSessions[index] : null;
        }

        private static bool CanTarget(AudioSessionInfo session)
        {
            return session != null && !string.IsNullOrWhiteSpace(session.Application)
                && !string.IsNullOrWhiteSpace(session.EndpointId);
        }

        private bool CanSaveTarget(AudioSessionInfo session)
        {
            return CanTarget(session) && (savedRule == null || !savedRule.Matches(session));
        }

        private void SetToolTip(Label label)
        {
            if (tips.GetToolTip(label) != label.Text)
                tips.SetToolTip(label, label.Text);
        }

        private static bool SameSession(AudioSessionInfo first, AudioSessionInfo second)
        {
            if (first == null || second == null || !SameEndpoint(first.EndpointId, second.EndpointId))
                return false;
            if (!string.IsNullOrEmpty(first.InstanceId) || !string.IsNullOrEmpty(second.InstanceId))
                return string.Equals(first.InstanceId, second.InstanceId, StringComparison.Ordinal);
            return first.ProcessId == second.ProcessId
                && string.Equals(first.Application, second.Application, StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameEndpoint(string first, string second)
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }

        private static string DeviceName(string name)
        {
            return string.IsNullOrWhiteSpace(name) ? "Unknown playback device" : name;
        }

        private static string NumberAndLabel(int count, string singular, string plural)
        {
            return count + " " + (count == 1 ? singular : plural);
        }

        private static void Raise(Action handler)
        {
            if (handler != null)
                handler();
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
            return layout;
        }

        private static Label CreateLabel(string text, Font font, Color color)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Font = font,
                ForeColor = color,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                AutoEllipsis = true
            };
        }

        private Button CreateButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Surface,
                ForeColor = primary ? Background : Foreground,
                Font = emphasisFont,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(139, 237, 219) : Border;
            if (primary)
                button.EnabledChanged += delegate { button.BackColor = button.Enabled ? Accent : Border; };
            return button;
        }

        private static DataGridViewTextBoxColumn CreateColumn(string title, int weight, int minimum)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = title,
                FillWeight = weight,
                MinimumWidth = minimum,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
        }

        private sealed class EndpointChoice
        {
            public readonly string Id;
            public readonly string Text;

            public EndpointChoice(string id, string text)
            {
                Id = id;
                Text = text;
            }

            public override string ToString()
            {
                return Text;
            }
        }
    }
}
