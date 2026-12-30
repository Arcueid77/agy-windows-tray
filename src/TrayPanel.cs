using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel : Form
    {
        private const int PanelWidth = 396, FooterHeight = 62, QuotaHeight = 46;
        private int ListTop { get { return data.Compact ? 54 : 132; } }
        private int RowHeight { get { return data.Compact ? 80 : data.HasSessions ? 58 : 44; } }
        private readonly PanelArt art = new PanelArt();
        private readonly ToolTip tips = new ToolTip { ShowAlways = true, InitialDelay = 450, ReshowDelay = 100 };
        private readonly Action<PanelCommand, WindowIdentity> execute;
        private readonly Action<PanelRow> selectSession;
        private readonly PanelButton settings, sort, quiet, more, quit, restore, hide, startSearch, clearSearch;
        private readonly TextBox filter = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 120, Visible = false };
        private PanelTheme palette = new PanelTheme(PanelTheme.Fallback());
        private bool searching;
        private Font searchFont;
        private readonly List<PanelButton> entries = new List<PanelButton>(), hideButtons = new List<PanelButton>();
        private PanelData data = new PanelData();
        private List<PanelRow> rows = new List<PanelRow>();
        private bool tasks = true, showQuota, dragging, hasDuration;
        private int firstRow, slots, footer, wheel, searchTop, totalRows;
        private float factor = 1;
        private Rectangle area;
        private Point anchor;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        private static string T(string en, string zh) { return Program.Text(en, zh); }
        private int Px(float value) { return (int)Math.Round(value * factor); }
        private bool BusyWithRow { get { return dragging || entries.Any(b => b.Capture) || hideButtons.Any(b => b.Capture); } }

        internal TrayPanel(Action<PanelCommand, WindowIdentity> execute, Action<PanelRow> selectSession)
        {
            this.execute = execute;
            this.selectSession = selectSession;
            Text = Program.Caption + " Panel";
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = MinimizeBox = MaximizeBox = false;
            TopMost = DoubleBuffered = true;
            BackColor = palette.Background;
            startSearch = MakeButton(T("Search windows", "搜索窗口"), 0, BeginSearch, DrawSearch);
            sort = MakeButton("", 1, delegate {
                tasks = !tasks;
                firstRow = wheel = 0;
                UpdateData(data);
            }, DrawSort);
            settings = MakeButton(T("Tray settings", "托盘设置"), 2, OpenSettings,
                (g,w,h) => PanelArt.Icon(g, "settings", palette.Ink, w / 2, h / 2, 21));
            quiet = Command(T("Do not disturb", "免打扰"), 3, PanelCommand.Quiet,
                (g,w,h) => PanelArt.Icon(g, data.Quiet ? "quiet" : "bell", data.Quiet ? palette.Primary : palette.Ink, w / 2, h / 2, 18));
            more = MakeButton(T("More actions", "更多操作"), 30, ToggleMenu,
                (g,w,h) => PanelArt.Icon(g, "more", palette.Ink, w / 2, h / 2, 20));
            tips.SetToolTip(more, more.AccessibleName);
            quit = Command(T("Quit Antigravity", "退出 Antigravity"), 31, PanelCommand.Quit, DrawQuit);
            restore = Command(T("Restore all", "恢复全部"), 32, PanelCommand.RestoreAll, DrawRestore);
            hide = Command(T("Hide all", "隐藏全部"), 33, PanelCommand.HideAll, (g,w,h) =>
                art.Label(g, hide.AccessibleName, art.Body, hide.Enabled ? palette.Ink : palette.Dim, 0,-1,w,h,StringAlignment.Center));
            hide.Tonal = true;
            tips.SetToolTip(settings, settings.AccessibleName);
            clearSearch = MakeButton(T("Clear search", "清除搜索"), 35, EndSearch,
                (g,w,h) => PanelArt.Icon(g, "clear", palette.Muted, w / 2, h / 2, 17));
            filter.AccessibleName = startSearch.AccessibleName;
            filter.TabIndex = 0;
            filter.TextChanged += delegate {
                if (!searching) return;
                firstRow = wheel = 0;
                UpdateData(data);
            };
            filter.GotFocus += delegate { CloseMenu(); };
            Controls.Add(filter);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        private PanelButton MakeButton(string name, int index, Action click, Action<Graphics, float, float> draw, Control host = null)
        {
            var button = new PanelButton { AccessibleName = name, TabIndex = index, Render = draw,
                Factor = factor, Palette = palette, BackColor = palette.Background };
            button.Click += delegate {
                if (menuOpen && button != more && host != menu) { CloseMenu(); return; }
                click();
            };
            (host ?? this).Controls.Add(button);
            return button;
        }

        private PanelButton Command(string name, int index, PanelCommand command, Action<Graphics, float, float> draw)
        {
            return MakeButton(name, index, () => execute(command, null), draw);
        }

        private void AddSlot()
        {
            int index = entries.Count;
            PanelButton entry = null;
            entry = MakeButton("", 4 + index * 2, () => SelectRow(entry.Row),
                (g,w,h) => DrawEntry(g,w,h,entry.Row));
            PanelButton eye = null;
            eye = MakeButton("", 5 + index * 2,
                () => { if (eye.Row != null) execute(eye.Row.Hidden ? PanelCommand.Select : PanelCommand.Hide, eye.Row.Window); },
                (g,w,h) => {
                    if (eye.Row == null) return;
                    if (eye.Hot || eye.Focused)
                        art.Label(g, eye.Row.Hidden ? T("Show", "恢复") : T("Hide", "隐藏"), art.Small,
                            palette.Primary, 0, -1, w, h, StringAlignment.Center);
                    else PanelArt.Icon(g, eye.Row.Hidden ? "hidden" : "eye",
                        eye.Row.Hidden ? palette.Dim : palette.Ink, w / 2, h / 2, 17);
                });
            entries.Add(entry);
            hideButtons.Add(eye);
        }

        private void SelectRow(PanelRow row)
        {
            if (row == null) return;
            if (row.IsSession) selectSession(row);
            else execute(PanelCommand.Select, row.Window);
        }

        internal void Open(Point point, PanelData snapshot)
        {
            var work = Screen.FromPoint(point).WorkingArea;
            // Put the hidden HWND on the destination monitor before querying its DPI.
            Location = new Point(work.Left + work.Width / 2, work.Top + work.Height / 2);
            float dpi;
            try { dpi = GetDpiForWindow(Handle); }
            catch (EntryPointNotFoundException) { using (var g = CreateGraphics()) dpi = g.DpiX; }
            ArrangeFor(point, work, dpi > 0 ? dpi / 96f : 1, snapshot);
            Show();
            Windows.SetForegroundWindow(Handle);
            Activate();
            if (!data.Compact) startSearch.Focus();
            else if (rows.Count > 0) entries[0].Focus();
            else settings.Focus();
        }

        internal void ArrangeFor(Point point, Rectangle work, float scale, PanelData snapshot)
        {
            anchor = point;
            area = work;
            firstRow = wheel = 0;
            factor = Math.Min(scale, Math.Min(work.Width / (PanelWidth + 16f),
                work.Height / (132 + 58 + FooterHeight + 24f)));
            UpdateData(snapshot);
        }

        private void BeginSearch()
        {
            if (data.Compact) return;
            searchTop = Top;
            searching = true;
            firstRow = 0;
            UpdateData(data);
            filter.Focus();
            filter.SelectAll();
        }

        private void EndSearch()
        {
            searching = false;
            filter.Clear();
            firstRow = 0;
            UpdateData(data);
            startSearch.Focus();
        }

        private void ApplyTheme(string key)
        {
            if (key == null || key == palette.Key) return;
            try { palette = new PanelTheme(key); }
            catch (ArgumentException) { return; }
            BackColor = palette.Background;
            foreach (var button in Controls.OfType<PanelButton>())
            {
                button.Palette = palette;
                button.BackColor = palette.Background;
            }
        }

        private void SetPanelBounds(int height)
        {
            int border = Px(8);
            var size = new Size(Px(PanelWidth), Math.Min(Px(height), area.Height - border * 2));
            int x = Math.Max(area.Left + border, Math.Min(anchor.X - size.Width / 2, area.Right - size.Width - border));
            int y = anchor.Y > area.Top + area.Height / 2 ? anchor.Y - size.Height - border : anchor.Y + border;
            if (searching && !inSettings) y = searchTop;
            y = Math.Max(area.Top + border, Math.Min(y, area.Bottom - size.Height - border));
            if (size != Size || Region == null)
            {
                using (var shape = PanelArt.Curve(0, 0, size.Width, size.Height, Px(15)))
                    Region = new Region(shape);
            }
            Bounds = new Rectangle(x, y, size.Width, size.Height);
        }

        internal void UpdateData(PanelData snapshot)
        {
            // Freeze hit targets for the whole mouse gesture, even as reports re-sort the list.
            if (BusyWithRow || menuOpen || restore.Capture || hide.Capture || quit.Capture) return;
            var focused = ActiveControl as PanelButton;
            var selected = focused == null ? null : focused.Row;
            data = snapshot;
            rows = data.Rows(tasks);
            if (data.Compact && searching)
            {
                searching = false;
                filter.Clear();
                firstRow = wheel = 0;
            }
            ApplyTheme(data.Theme);
            if (inSettings) { RefreshSettings(); return; }
            totalRows = rows.Count;
            string query = filter.Text.Trim();
            if (query.Length > 0)
                rows = rows.Where(r => r.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            hasDuration = rows.Any(r => r.Seconds >= 0 && (r.State >= Activity.Running || r.Finished));
            int available = (int)(area.Height / factor) - ListTop - FooterHeight - 24;
            showQuota = (data.FiveHour.HasValue || data.Weekly.HasValue) && available >= RowHeight + QuotaHeight;
            if (showQuota) available -= QuotaHeight;
            int wanted = Math.Max(1, rows.Count);
            slots = Math.Min(Math.Min(9, Math.Max(1, available / RowHeight)), wanted);
            firstRow = Math.Min(firstRow, Math.Max(0, rows.Count - slots));
            int focusIndex = selected == null ? -1 : rows.FindIndex(r => r.SameTarget(selected));
            if (focusIndex >= 0) BringIntoView(focusIndex);
            footer = ListTop + slots * RowHeight + 8 + (showQuota ? QuotaHeight : 0);
            SuspendLayout();
            SetPanelBounds(footer + FooterHeight);
            Place(more, 348, 10, 34, 34);
            Place(settings, 311, 10, 34, 34);
            Place(quiet, 274, 10, 34, 34);
            Place(startSearch, 16, 54, 364, 38);
            Place(clearSearch, 345, 57, 30, 32);
            Place(sort, 253, 99, 129, 30);
            sort.AccessibleName = tasks ? T("Task priority", "任务优先") :
                data.HasSessions ? T("Recent first", "最近优先") : T("Hidden first", "隐藏优先");
            string orderTip = data.HasSessions ? T("Sort by priority or recency", "切换任务优先或最近优先") :
                T("Sort by task or hidden window", "切换任务优先或隐藏优先");
            if (tips.GetToolTip(sort) != orderTip) tips.SetToolTip(sort, orderTip);
            filter.AccessibleName = startSearch.AccessibleName = data.HasSessions ?
                T("Search sessions", "搜索会话") : T("Search windows", "搜索窗口");
            sort.Visible = !data.Compact;
            startSearch.Visible = !data.Compact && !searching;
            filter.Visible = clearSearch.Visible = searching;
            filter.BackColor = clearSearch.BackColor = palette.Subtle;
            filter.ForeColor = palette.Ink;
            if (searchFont == null || Math.Abs(searchFont.Size - 14 * factor) > .01)
            {
                var oldFont = searchFont;
                searchFont = new Font(art.Body.FontFamily, 14 * factor, FontStyle.Regular, GraphicsUnit.Pixel);
                filter.Font = searchFont;
                if (oldFont != null) oldFont.Dispose();
            }
            // Center the EDIT text itself, excluding the native top/bottom padding.
            int textHeight = filter.Font.Height;
            filter.Bounds = new Rectangle(Px(50), Px(71.5f) - (textHeight + 1) / 2, Px(287), filter.PreferredHeight);
            quiet.Selected = data.Quiet;
            quiet.AccessibleDescription = data.Quiet ? T("On", "开启") : T("Off", "关闭");
            string quietTip = data.Quiet ? T("Resume task notifications", "关闭免打扰") : T("Do not disturb", "开启免打扰");
            if (tips.GetToolTip(quiet) != quietTip) tips.SetToolTip(quiet, quietTip);
            Place(quit, 10, footer + 13, 166, 36);
            Place(restore, 265, footer + 13, 114, 36);
            Place(hide, 265, footer + 13, 114, 36);
            bool hidden = data.Windows.Any(r => r.Hidden);
            bool one = data.Windows.Count == 1;
            restore.AccessibleName = one ? T("Restore window", "恢复窗口") : T("Restore all", "恢复全部");
            hide.AccessibleName = one ? T("Hide window", "隐藏窗口") : T("Hide all", "隐藏全部");
            restore.Enabled = restore.Visible = hidden;
            hide.Visible = !hidden;
            hide.Enabled = !hidden && data.Windows.Count > 0;
            while (entries.Count < slots) AddSlot();
            LayoutRows();
            ResumeLayout(false);
            if (focusIndex >= 0 && Visible)
            {
                int slot = focusIndex - firstRow;
                var target = hideButtons.Contains(focused) && hideButtons[slot].Visible ? hideButtons[slot] : entries[slot];
                if (!target.Focused) target.Focus();
            }
        }

        private void Place(PanelButton button, int x, int y, int width, int height)
        {
            button.Factor = factor;
            button.Bounds = Rectangle.FromLTRB(Px(x), Px(y), Px(x + width), Px(y + height));
        }

        private void LayoutRows()
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var single = hideButtons[i];
                bool valid = i < slots && firstRow + i < rows.Count;
                var row = valid ? rows[firstRow + i] : null;
                entry.Row = single.Row = row;
                entry.Visible = valid;
                single.Visible = valid && data.Windows.Count > 1;
                entry.Tonal = data.Compact;
                entry.Selected = searching && i == 0 && filter.TextLength > 0 && ActiveControl == filter;
                if (!valid) { entry.AccessibleName = single.AccessibleName = ""; tips.SetToolTip(entry, ""); continue; }
                int y = ListTop + i * RowHeight;
                if (data.Compact) Place(entry, 16, y + 1, 364, RowHeight - 2);
                else Place(entry, 9, y + 1, data.Windows.Count > 1 ? 329 : 374, RowHeight - 2);
                Place(single, 339, y + (RowHeight - 36) / 2, 44, 36);
                entry.AccessibleName = row.Title + ", " + row.Status + ", " + row.Placement + " " + row.Duration;
                single.AccessibleName = (row.Hidden ? T("Restore ", "恢复 ") : T("Hide ", "隐藏 ")) + row.Title;
                entry.AccessibleDescription = row.Hint;
                string tip = row.Title + "\n" + row.Hint + "\n" + row.Placement + "   ·   " + row.Status + (row.Duration.Length > 0 ?
                    "\n" + T("Time since this state was first observed", "计时从首次观察到当前状态时开始") : "");
                if (tips.GetToolTip(entry) != tip) tips.SetToolTip(entry, tip);
                string action = row.Hidden ? T("Restore this window", "恢复这个窗口") : T("Hide this window", "隐藏这个窗口");
                if (tips.GetToolTip(single) != action) tips.SetToolTip(single, action);
            }
            Invalidate(true);
        }

        private void BringIntoView(int index)
        {
            if (index < firstRow) firstRow = index;
            if (index >= firstRow + slots) firstRow = index - slots + 1;
        }

        private void ScrollRows(int next)
        {
            firstRow = Math.Max(0, Math.Min(rows.Count - slots, next));
            LayoutRows();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (menuOpen) return;
            if (inSettings) { ScrollSettings(e.Delta); return; }
            if (BusyWithRow) return;
            wheel += e.Delta;
            int lines = wheel / SystemInformation.MouseWheelScrollDelta;
            wheel %= SystemInformation.MouseWheelScrollDelta;
            if (lines != 0) ScrollRows(firstRow - lines);
            base.OnMouseWheel(e);
        }

        private void ScrollToPointer(int y)
        {
            float span = slots * RowHeight;
            float thumb = Math.Max(20, span * slots / rows.Count);
            ScrollRows((int)Math.Round((y / factor - ListTop - thumb / 2) / (span - thumb) * (rows.Count - slots)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (menuOpen) { CloseMenu(); return; }
            if (!inSettings && e.Button == MouseButtons.Left && rows.Count > slots && e.X >= Px(PanelWidth - 9) &&
                e.Y >= Px(ListTop) && e.Y < Px(ListTop + slots * RowHeight))
            {
                dragging = Capture = true;
                ScrollToPointer(e.Y);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) ScrollToPointer(e.Y);
            base.OnMouseMove(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) dragging = false;
            base.OnMouseCaptureChanged(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (menuOpen) return MenuKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
            if (inSettings) return SettingsKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
            if (keyData == Keys.Escape)
            {
                if (searching) EndSearch();
                else Hide();
                return true;
            }
            if (keyData == (Keys.Control | Keys.K)) { BeginSearch(); return true; }
            if (keyData == Keys.Enter && ActiveControl == filter)
            {
                if (rows.Count > firstRow) SelectRow(rows[firstRow]);
                return true;
            }
            if (keyData == Keys.Enter && ActiveControl is PanelButton)
            {
                ((PanelButton)ActiveControl).PerformClick();
                return true;
            }
            if (rows.Count > 0 && (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Home ||
                keyData == Keys.End || keyData == Keys.PageUp || keyData == Keys.PageDown))
            {
                int i = entries.IndexOf(ActiveControl as PanelButton);
                int delta = keyData == Keys.Up ? -1 : keyData == Keys.Down ? 1 : keyData == Keys.PageUp ? -slots : slots;
                int index = i < 0 ? firstRow + (delta < 0 ? slots - 1 : 0) : firstRow + i + delta;
                index = keyData == Keys.Home ? 0 : keyData == Keys.End ? rows.Count - 1 : Math.Max(0, Math.Min(rows.Count - 1, index));
                BringIntoView(index);
                LayoutRows();
                entries[index - firstRow].Focus();
                if (searching) LayoutRows();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (Visible) Hide();
            base.OnDeactivate(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible || Disposing || IsDisposed) return;
            dragging = false;
            CloseMenu();
            if (inSettings) ShowHomeControls();
            searching = false;
            filter.Clear();
            data = new PanelData();
            rows.Clear();
            LayoutRows();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tips.Dispose();
                art.Dispose();
                if (searchFont != null) searchFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
