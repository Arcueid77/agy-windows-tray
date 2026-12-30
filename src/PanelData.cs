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
        internal SettingsFile Options = new SettingsFile();
        internal bool ForceLight, HasBridge;
        internal bool Quiet { get { return Options.Quiet; } set { Options.Quiet = value; } }
        internal bool Light { get { return Options.Lightweight; } set { Options.Lightweight = value; } }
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

    internal enum PanelCommand
    {
        Select, Hide, RestoreAll, HideAll, RestoreLatest, Diagnostics, Restart, Exit, Quit,
        Minimize, Close, AltF4, WhenBusy, Startup, RecentOnly, Hotkey, Notify, Quiet, Light
    }

    internal sealed class PanelOption
    {
        internal readonly PanelCommand Command;
        internal readonly string Caption;
        internal readonly Func<SettingsFile, bool> Read;
        internal readonly Action<SettingsFile, bool> Write;

        private PanelOption(PanelCommand command, string english, string chinese,
            Func<SettingsFile, bool> read, Action<SettingsFile, bool> write)
        {
            Command = command;
            Caption = Program.Text(english, chinese);
            Read = read;
            Write = write;
        }

        internal bool Available(bool light, bool forced, bool bridge)
        {
            switch (Command)
            {
                case PanelCommand.Light: return !forced;
                case PanelCommand.Close:
                case PanelCommand.AltF4: return !light;
                case PanelCommand.Notify:
                case PanelCommand.WhenBusy: return !light && bridge;
                default: return true;
            }
        }

        internal static readonly PanelOption[] All = {
            new PanelOption(PanelCommand.Minimize, "Hide on minimize", "最小化时隐藏", s => s.HideOnMinimize, (s,b) => s.HideOnMinimize = b),
            new PanelOption(PanelCommand.Close, "Hide on close (×)", "点击关闭 × 时隐藏", s => s.HideOnClose, (s,b) => s.HideOnClose = b),
            new PanelOption(PanelCommand.AltF4, "Hide on Alt+F4", "按 Alt+F4 时隐藏", s => s.HideOnAltF4, (s,b) => s.HideOnAltF4 = b),
            new PanelOption(PanelCommand.WhenBusy, "Only auto-hide during tasks", "仅在任务进行时自动隐藏", s => s.OnlyWhenBusy, (s,b) => s.OnlyWhenBusy = b),
            new PanelOption(PanelCommand.Startup, "Hide on startup", "启动时隐藏", s => s.HideAtStartup, (s,b) => s.HideAtStartup = b),
            new PanelOption(PanelCommand.RecentOnly, "Single click restores only the latest", "单击只恢复最近隐藏的窗口", s => s.RestoreRecent, (s,b) => s.RestoreRecent = b),
            new PanelOption(PanelCommand.Hotkey, "Restore with Ctrl+Alt+A", "Ctrl+Alt+A 唤醒", s => s.Hotkey, (s,b) => s.Hotkey = b),
            new PanelOption(PanelCommand.Notify, "Task notifications", "任务状态通知", s => s.Notify, (s,b) => s.Notify = b),
            new PanelOption(PanelCommand.Quiet, "Do not disturb", "免打扰", s => s.Quiet, (s,b) => s.Quiet = b),
            new PanelOption(PanelCommand.Light, "Lightweight mode", "轻量模式", s => s.Lightweight,
                (s,b) => { s.Lightweight = b; if (b) s.OnlyWhenBusy = false; })
        };
    }

    internal sealed partial class Tray
    {
        private TrayPanel panel;

        private PanelData ReadPanel()
        {
            var data = new PanelData { Options = options.Copy(), ForceLight = forceLight, HasBridge = bridge != null };
            data.Light = Light;
            data.Options.HideOnMinimize = monitor.HideOnMinimize;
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

        private void OpenPanel(Point anchor)
        {
            if (!window.Ready || quitting) return;
            // A right-click can arrive after a restore but before the next monitor tick.
            // Keep focus on the new panel and show the current eye actions.
            activate = null;
            recovery.ReleaseStaleOrShown();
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
                case PanelCommand.RestoreLatest: DismissPanel(); RestoreWindows(recovery.Hidden.LastOrDefault()); return;
                case PanelCommand.Diagnostics: DismissPanel(); Diagnostics(); return;
                case PanelCommand.Restart: DismissPanel(); restart = true; ExitThread(); return;
                case PanelCommand.Exit: DismissPanel(); ExitThread(); return;
                case PanelCommand.Quit:
                    DismissPanel();
                    if (MessageBox.Show(T("Restore all hidden windows and quit Antigravity?", "恢复所有隐藏窗口并退出 Antigravity？"),
                        Program.Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                        QuitAntigravity();
                    return;
                case PanelCommand.Select: DismissPanel(); SelectWindow(item); return;
                case PanelCommand.Hide: Hide(item); break;
                case PanelCommand.HideAll: DismissPanel(); HideAll(); return;
                case PanelCommand.RestoreAll: DismissPanel(); RestoreWindows(null); return;
                default:
                    ChangeOption(PanelOption.All.Single(o => o.Command == command));
                    break;
            }
            nextIcon = 0;
            RefreshPanel();
        }
    }
}
