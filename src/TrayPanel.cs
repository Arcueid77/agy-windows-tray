using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel : Form
    {
        private const int PanelWidth = 396, ListTop = 132, RowHeight = 44, FooterHeight = 62, QuotaHeight = 46;
        private readonly PanelArt art = new PanelArt();
        private readonly ToolTip tips = new ToolTip { ShowAlways = true, InitialDelay = 450, ReshowDelay = 100 };
        private readonly Action<PanelCommand, WindowIdentity> execute;
        private readonly PanelButton settings, sort, quiet, light, restore, hide, startSearch, clearSearch;
        private readonly TextBox filter = new TextBox { BorderStyle = BorderStyle.None, MaxLength = 120, Visible = false };
        private PanelTheme palette = new PanelTheme(PanelTheme.Fallback());
        private bool searching;
        private Font searchFont;
        private readonly List<PanelButton> entries = new List<PanelButton>(), hideButtons = new List<PanelButton>();
        private PanelData data = new PanelData();
        private List<PanelRow> rows = new List<PanelRow>();
        private bool tasks = true, showQuota, dragging, hasDuration;
        private int firstRow, slots, footer, wheel, searchTop;
        private long dismissed;
        private float factor = 1;
        private Rectangle area;
        private Point anchor;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        private static string T(string en, string zh) { return Program.Text(en, zh); }
        private int Px(float value) { return (int)Math.Round(value * factor); }
        private bool BusyWithRow { get { return dragging || entries.Any(b => b.Capture) || hideButtons.Any(b => b.Capture); } }

        internal TrayPanel(Action<PanelCommand, WindowIdentity> execute)
        {
            this.execute = execute;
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
            settings = Command(T("Settings and more", "设置与更多操作"), 2, PanelCommand.Settings,
                (g,w,h) => PanelArt.Icon(g, "more", palette.Ink, w / 2, h / 2, 20));
            quiet = Command(T("Do not disturb", "免打扰"), 3, PanelCommand.Quiet,
                (g,w,h) => PanelArt.Icon(g, data.Quiet ? "quiet" : "bell", data.Quiet ? palette.Primary : palette.Ink, w / 2, h / 2, 18));
            light = Command(T("Lightweight", "轻量模式"), 31, PanelCommand.Light, DrawLight);
            restore = Command(T("Restore all", "恢复全部"), 32, PanelCommand.RestoreAll, DrawRestore);
            hide = Command(T("Hide all", "隐藏全部"), 33, PanelCommand.HideAll, (g,w,h) =>
                PanelArt.Label(g, hide.AccessibleName, art.Body, hide.Enabled ? palette.Ink : palette.Dim, 0,-1,w,h,StringAlignment.Center));
            tips.SetToolTip(settings, settings.AccessibleName);
            tips.SetToolTip(sort, T("Switch between task and hidden-window priority", "切换任务优先或隐藏优先"));
            clearSearch = MakeButton(T("Clear search", "清除搜索"), 35, EndSearch,
                (g,w,h) => PanelArt.Icon(g, "clear", palette.Muted, w / 2, h / 2, 17));
            filter.AccessibleName = startSearch.AccessibleName;
            filter.TabIndex = 0;
            filter.TextChanged += delegate {
                if (!searching) return;
                firstRow = wheel = 0;
                UpdateData(data);
            };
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

        private PanelButton MakeButton(string name, int index, Action click, Action<Graphics, float, float> draw)
        {
            var button = new PanelButton { AccessibleName = name, TabIndex = index, Render = draw,
                Factor = factor, Palette = palette, BackColor = palette.Background };
            button.Click += delegate { click(); };
            Controls.Add(button);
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
            entry = MakeButton("", 4 + index * 2, () => RowAction(entry, PanelCommand.Select),
                (g,w,h) => DrawEntry(g,w,h,entry.Row));
            PanelButton eye = null;
            eye = MakeButton("", 5 + index * 2,
                () => RowAction(eye, eye.Row != null && eye.Row.Hidden ? PanelCommand.Select : PanelCommand.Hide),
                (g,w,h) => {
                    if (eye.Row != null) PanelArt.Icon(g, eye.Row.Hidden ? "hidden" : "eye",
                        eye.Row.Hidden ? palette.Dim : palette.Ink, w / 2, h / 2, 17);
                });
            entries.Add(entry);
            hideButtons.Add(eye);
        }

        private void RowAction(PanelButton button, PanelCommand command)
        {
            if (button.Row != null) execute(command, button.Row.Window);
        }

        internal Point SettingsAnchor { get { return PointToScreen(new Point(settings.Left, settings.Bottom)); } }

        internal bool RecentlyDismissed
        {
            get
            {
                return dismissed != 0 && Stopwatch.GetTimestamp() - dismissed <
                    Stopwatch.Frequency * (SystemInformation.DoubleClickTime + 180L) / 1000;
            }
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
            startSearch.Focus();
        }

        internal void ArrangeFor(Point point, Rectangle work, float scale, PanelData snapshot)
        {
            anchor = point;
            area = work;
            firstRow = wheel = 0;
            factor = Math.Min(scale, Math.Min(work.Width / (PanelWidth + 16f),
                work.Height / (ListTop + RowHeight + FooterHeight + 24f)));
            UpdateData(snapshot);
        }

        private void BeginSearch()
        {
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

        internal void UpdateData(PanelData snapshot)
        {
            // Freeze hit targets for the whole mouse gesture, even as reports re-sort the list.
            if (BusyWithRow) return;
            var focused = ActiveControl as PanelButton;
            var selected = focused == null ? null : focused.Row;
            data = snapshot;
            rows = data.Rows(tasks);
            ApplyTheme(data.Theme);
            string query = filter.Text.Trim();
            if (query.Length > 0)
                rows = rows.Where(r => r.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            hasDuration = rows.Any(r => r.Seconds >= 0 && (r.State >= Activity.Running || r.Finished));
            int available = (int)(area.Height / factor) - ListTop - FooterHeight - 24;
            showQuota = (data.FiveHour.HasValue || data.Weekly.HasValue) && available >= RowHeight + QuotaHeight;
            if (showQuota) available -= QuotaHeight;
            int wanted = data.Windows.Count == 0 ? 2 : Math.Max(1, rows.Count);
            slots = Math.Min(Math.Min(9, Math.Max(1, available / RowHeight)), wanted);
            firstRow = Math.Min(firstRow, Math.Max(0, rows.Count - slots));
            int focusIndex = selected == null ? -1 : rows.FindIndex(r => r.Window.Matches(selected.Window));
            if (focusIndex >= 0) BringIntoView(focusIndex);
            footer = ListTop + slots * RowHeight + 8 + (showQuota ? QuotaHeight : 0);
            var size = new Size(Px(PanelWidth), Px(footer + FooterHeight));
            int border = Px(8);
            var x = Math.Max(area.Left + border, Math.Min(anchor.X - size.Width / 2, area.Right - size.Width - border));
            int y = anchor.Y > area.Top + area.Height / 2 ? anchor.Y - size.Height - border : anchor.Y + border;
            // Keep the field stationary while filtering, even on a bottom taskbar.
            if (searching) y = searchTop;
            y = Math.Max(area.Top + border, Math.Min(y, area.Bottom - size.Height - border));

            SuspendLayout();
            if (size != Size || Region == null)
            {
                using (var shape = PanelArt.Curve(0, 0, size.Width, size.Height, Px(15)))
                    Region = new Region(shape);
            }
            Bounds = new Rectangle(x, y, size.Width, size.Height);
            Place(settings, 348, 10, 34, 34);
            Place(quiet, 311, 10, 34, 34);
            Place(startSearch, 16, 54, 364, 38);
            Place(clearSearch, 345, 57, 30, 32);
            Place(sort, 253, 99, 129, 30);
            sort.AccessibleName = tasks ? T("Task priority", "任务优先") : T("Hidden first", "隐藏优先");
            startSearch.Visible = !searching;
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
            filter.Bounds = new Rectangle(Px(50), Px(73) - filter.PreferredHeight / 2, Px(287), filter.PreferredHeight);
            quiet.Selected = data.Quiet;
            quiet.AccessibleDescription = data.Quiet ? T("On", "开启") : T("Off", "关闭");
            string quietTip = data.Quiet ? T("Resume task notifications", "关闭免打扰") : T("Do not disturb", "开启免打扰");
            if (tips.GetToolTip(quiet) != quietTip) tips.SetToolTip(quiet, quietTip);
            light.AccessibleDescription = data.Light ? T("On", "开启") : T("Off", "关闭");
            light.Selected = data.Light;
            light.Enabled = !data.ForceLight;
            string tip = data.ForceLight ? T("Locked by --lightweight", "命令行已强制启用轻量模式") :
                T("Disable input hooks, CDP and task-only hiding", "切换轻量模式，停用键鼠钩子、页面连接和仅任务时自动隐藏");
            if (tips.GetToolTip(light) != tip) tips.SetToolTip(light, tip);
            Place(light, 12, footer + 14, 124, 34);
            Place(restore, 277, footer + 14, 102, 34);
            Place(hide, 184, footer + 14, 86, 34);
            restore.Enabled = data.Windows.Count > 0;
            hide.Enabled = data.Windows.Any(r => !r.Hidden);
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
                entry.Visible = single.Visible = valid;
                entry.Selected = searching && i == 0 && filter.TextLength > 0 && ActiveControl == filter;
                if (!valid) { entry.AccessibleName = single.AccessibleName = ""; tips.SetToolTip(entry, ""); continue; }
                int y = ListTop + i * RowHeight;
                Place(entry, 9, y + 1, 336, RowHeight - 2);
                Place(single, 347, y + 4, 36, 36);
                entry.AccessibleName = row.Title + ", " + row.Status + ", " + row.Placement + " " + row.Duration;
                single.AccessibleName = (row.Hidden ? T("Restore ", "恢复 ") : T("Hide ", "隐藏 ")) + row.Title;
                string tip = row.Title + "\n" + row.Placement + "   ·   " + row.Status + (row.Duration.Length > 0 ?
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
            if (e.Button == MouseButtons.Left && rows.Count > slots && e.X >= Px(PanelWidth - 9) &&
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
            if (keyData == Keys.Escape)
            {
                if (searching) EndSearch();
                else Hide();
                return true;
            }
            if (keyData == (Keys.Control | Keys.K)) { BeginSearch(); return true; }
            if (keyData == Keys.Enter && ActiveControl == filter)
            {
                if (rows.Count > firstRow) execute(PanelCommand.Select, rows[firstRow].Window);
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
            if (Visible)
            {
                dismissed = Stopwatch.GetTimestamp();
                Hide();
            }
            base.OnDeactivate(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible || Disposing || IsDisposed) return;
            dragging = false;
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
