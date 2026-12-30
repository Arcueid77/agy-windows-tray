using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed class PanelRow
    {
        internal WindowIdentity Window;
        internal string Title;
        internal bool Hidden, Minimized, Finished;
        internal Activity State;
        internal long Seconds = -1;

        internal static string CleanTitle(string caption)
        {
            string title = PageMap.Normalize(caption).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            const string suffix = " - Antigravity";
            if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                title = title.Substring(0, title.Length - suffix.Length).Trim();
            return title.Length == 0 ? "Antigravity" : title;
        }

        internal string Status
        {
            get
            {
                if (Finished) return Program.Text("Task ended", "任务已结束");
                switch (State)
                {
                    case Activity.Waiting: return Program.Text("Needs input", "等待确认");
                    case Activity.Error: return Program.Text("Agent error", "执行异常");
                    case Activity.Running: return Program.Text("Agent running", "Agent 运行中");
                    case Activity.Unread: return Program.Text("Unread results", "有未读结果");
                    case Activity.Idle: return Program.Text("Idle", "空闲");
                    default: return Program.Text("Window only", "仅窗口");
                }
            }
        }

        internal string Placement
        {
            get
            {
                if (Hidden) return Program.Text("Hidden", "已隐藏");
                return Minimized ? Program.Text("Minimized", "已最小化") : Program.Text("Open", "已打开");
            }
        }

        internal string Duration
        {
            get
            {
                if (Seconds < 0 || State == Activity.Unknown || (State == Activity.Idle && !Finished)) return "";
                if (Seconds < 60) return Seconds + "s";
                if (Seconds < 3600) return Seconds / 60 + "m";
                if (Seconds < 86400) return Seconds / 3600 + "h " + Seconds % 3600 / 60 + "m";
                return Seconds / 86400 + "d " + Seconds % 86400 / 3600 + "h";
            }
        }
    }

    internal sealed class PanelData
    {
        internal string Theme;
        internal readonly List<PanelRow> Windows = new List<PanelRow>();
        internal bool Quiet, Light, ForceLight;
        internal int Unread;
        internal int? FiveHour, Weekly;
        private long quotaAt;

        internal void ReadQuota(Report report, long now)
        {
            if (report.quotaAt <= quotaAt || report.quotaAt > now || now - report.quotaAt >= 300000) return;
            int? five = ValidPercent(report.fiveHour), week = ValidPercent(report.weekly);
            if (!five.HasValue && !week.HasValue) return;
            // Use one complete sample. Different pages can reflect different accounts.
            quotaAt = report.quotaAt;
            FiveHour = five;
            Weekly = week;
        }

        private static int? ValidPercent(int? value)
        {
            return value >= 0 && value <= 100 ? value : null;
        }

        internal List<PanelRow> Rows(bool tasks)
        {
            if (!tasks) return Windows.OrderByDescending(r => r.Hidden).ToList();
            return Windows.OrderByDescending(r => r.State).ThenByDescending(r => r.Finished).ToList();
        }
    }

    internal enum PanelCommand { Settings, Select, Hide, Quiet, Light, RestoreAll, HideAll }

    internal sealed partial class Tray
    {
        private TrayPanel panel;

        private PanelData ReadPanel()
        {
            var data = new PanelData { Quiet = options.Quiet, Light = Light, ForceLight = forceLight };
            long now = Stopwatch.GetTimestamp();
            long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var windowItem in AllWindows())
            {
                if (!Windows.Same(windowItem)) continue;
                bool hidden = recovery.Owns(windowItem);
                if (!hidden && !Windows.IsWindowVisible(windowItem.Hwnd)) continue;
                string title = Windows.Title(windowItem.Hwnd);
                var page = pages.For(windowItem);
                if (page != null && !PageMap.TitlesMatch(title, page.Report.title)) page = null;
                var row = new PanelRow {
                    Window = windowItem, Hidden = hidden, Minimized = !hidden && Windows.IsIconic(windowItem.Hwnd),
                    Title = PanelRow.CleanTitle(page == null ? title : page.Report.title)
                };
                int unread = page == null ? PageMap.UnreadFrom(title) : page.Report.unread;
                data.Unread = Math.Max(data.Unread, unread);
                if (page != null)
                {
                    if (page.Report.theme != null && (data.Theme == null || page.Report.focused))
                        data.Theme = page.Report.theme;
                    row.State = page.Report.Status;
                    row.Seconds = Math.Max(0, now - page.StateSince) / Stopwatch.Frequency;
                    row.Finished = page.JustFinished && row.Seconds < 300;
                    data.ReadQuota(page.Report, utc);
                }
                if (unread > 0 && (row.State == Activity.Unknown || row.State == Activity.Idle)) row.State = Activity.Unread;
                data.Windows.Add(row);
            }
            // Keep duplicate captions distinguishable even when their text is ellipsized.
            foreach (var group in data.Windows.GroupBy(r => r.Title).Where(g => g.Count() > 1))
            {
                int number = 0;
                foreach (var row in group.OrderBy(r => r.Window.Handle))
                    row.Title = "#" + (++number) + "  " + row.Title;
            }
            return data;
        }

        private void OnSingleClick(Point anchor)
        {
            if (options.RestoreRecent) { Restore(); return; }
            if (panel != null)
            {
                if (panel.Visible) { panel.Hide(); return; }
                // The shell can dismiss the active form before delivering its mouse-up.
                if (panel.RecentlyDismissed) return;
            }
            OpenPanel(anchor);
        }

        private void OpenPanel(Point anchor)
        {
            if (!window.Ready || menu.Visible || quitting) return;
            if (panel == null || panel.IsDisposed) panel = new TrayPanel(PanelAction);
            visible = targets.DesktopWindows();
            panel.Open(anchor, ReadPanel());
        }

        private void DismissPanel()
        {
            if (panel != null && panel.Visible) panel.Hide();
        }

        private void RefreshPanel()
        {
            if (panel != null && panel.Visible) panel.UpdateData(ReadPanel());
        }

        private void PanelAction(PanelCommand command, WindowIdentity item)
        {
            if (quitting || !window.Ready) { DismissPanel(); return; }
            switch (command)
            {
                case PanelCommand.Quiet:
                    ChangeOption((s,b) => s.Quiet = b, !options.Quiet);
                    break;
                case PanelCommand.Light:
                    if (!forceLight) ChangeOption(SetLight, !Light);
                    break;
                case PanelCommand.Settings: ShowMenu(true, panel.SettingsAnchor); return;
                case PanelCommand.Select: DismissPanel(); SelectWindow(item); return;
                case PanelCommand.Hide: Hide(item); break;
                case PanelCommand.HideAll: DismissPanel(); HideAll(); return;
                case PanelCommand.RestoreAll: DismissPanel(); RestoreWindows(null); return;
            }
            nextIcon = 0;
            RefreshPanel();
        }
    }
}
