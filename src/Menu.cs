using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class Tray
    {
        private static ToolStripMenuItem Item(string caption, Action action)
        {
            var item = new ToolStripMenuItem(caption);
            item.Click += delegate { action(); };
            return item;
        }

        private void ChangeOption(Action<SettingsFile, bool> change, bool value, bool minimize = false)
        {
            var next = options.Copy();
            change(next, value);
            if (next.Hotkey && !options.Hotkey && !window.SetShortcut(true))
            {
                window.Notify(T("Ctrl+Alt+A is already in use.", "Ctrl+Alt+A 已被占用。"));
                return;
            }
            try { settings.Save(next); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                window.SetShortcut(options.Hotkey);
                window.Notify(T("Unable to save settings. No changes applied.", "设置保存失败，已保留原设置。"));
                return;
            }
            if (minimize) monitor.SetHideOnMinimize(next.HideOnMinimize);
            options = next;
            ApplyOptions();
        }

        private static void SetLight(SettingsFile settings, bool enabled)
        {
            settings.Lightweight = enabled;
            if (enabled) settings.OnlyWhenBusy = false;
        }

        private void Toggle(ToolStripMenuItem parent, string caption, bool current, Action<SettingsFile, bool> change, bool enabled = true, bool minimize = false)
        {
            var item = Item(caption, () => ChangeOption(change, !current, minimize));
            item.Checked = current;
            item.Enabled = enabled;
            parent.DropDownItems.Add(item);
        }

        private ToolStripMenuItem Preferences()
        {
            var prefs = new ToolStripMenuItem(T("Settings", "设置"));
            Toggle(prefs, T("Hide on minimize", "最小化时隐藏"), monitor.HideOnMinimize, (s,b) => s.HideOnMinimize = b, minimize: true);
            Toggle(prefs, T("Hide on close (×)", "点击关闭 × 时隐藏"), options.HideOnClose, (s,b) => s.HideOnClose = b, !Light);
            Toggle(prefs, T("Hide on Alt+F4", "Alt+F4 时隐藏"), options.HideOnAltF4, (s,b) => s.HideOnAltF4 = b, !Light);
            Toggle(prefs, T("Only auto-hide during tasks", "仅在任务进行时自动隐藏"), options.OnlyWhenBusy, (s,b) => s.OnlyWhenBusy = b, !Light && bridge != null);
            Toggle(prefs, T("Hide on startup", "启动时隐藏"), options.HideAtStartup, (s,b) => s.HideAtStartup = b);
            Toggle(prefs, T("Single click restores most recent (skip panel)", "单击直接恢复最近窗口（跳过面板）"), options.RestoreRecent, (s,b) => s.RestoreRecent = b);
            Toggle(prefs, T("Restore with Ctrl+Alt+A", "Ctrl+Alt+A 唤醒"), options.Hotkey, (s,b) => s.Hotkey = b);
            prefs.DropDownItems.Add(new ToolStripSeparator());
            Toggle(prefs, T("Task notifications", "任务状态通知"), options.Notify, (s,b) => s.Notify = b, !Light && bridge != null);
            Toggle(prefs, T("Do not disturb", "免打扰"), options.Quiet, (s,b) => s.Quiet = b);
            Toggle(prefs, T("Lightweight mode (no input hooks or CDP)", "轻量模式（关闭键鼠钩子和 CDP）"), Light, SetLight, !forceLight);
            return prefs;
        }

        private void Popup()
        {
            ShowMenu(false, Cursor.Position);
        }

        private void ShowMenu(bool preferencesOnly, System.Drawing.Point anchor)
        {
            if (menu.Visible) return;
            DismissPanel();
            var previous = menu.Items.Cast<ToolStripItem>().ToArray();
            menu.Items.Clear();
            foreach (var old in previous) old.Dispose();
            if (preferencesOnly)
            {
                using (var prefs = Preferences())
                    menu.Items.AddRange(prefs.DropDownItems.Cast<ToolStripItem>().ToArray());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(Item(T("Diagnostics", "运行诊断"), Diagnostics));
                menu.Items.Add(Item(T("Exit helper and restore", "退出助手并恢复窗口"), ExitThread));
            }
            else PopulateMenu(anchor);
            Windows.SetForegroundWindow(window.Handle);
            menu.Show(anchor);
            Windows.PostMessage(window.Handle, Windows.WmNull, IntPtr.Zero, IntPtr.Zero);
        }

        private void PopulateMenu(System.Drawing.Point anchor)
        {
            visible = targets.DesktopWindows();
            var windows = AllWindows();
            menu.Items.Add(Item(T("Open panel", "打开快捷面板"), () => Post(() => OpenPanel(anchor))));
            menu.Items.Add(Item(T("Restore all", "恢复全部窗口"), () => RestoreWindows(null)));
            menu.Items.Add(Item(T("Restore most recent", "恢复最近窗口"), () => RestoreWindows(recovery.Hidden.LastOrDefault())));
            if (windows.Count > 0) menu.Items.Add(new ToolStripSeparator());
            foreach (var item in windows)
            {
                var target = item;
                int unread;
                string state = StateName(StateOf(item, out unread));
                string label = Windows.Title(item.Hwnd).Replace("&", "&&").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                if (label.Length > 54) label = label.Substring(0, 53) + "…";
                string status = recovery.Owns(item) ? T("Hidden", "已隐藏") : T("Open", "已打开");
                string caption = (label.Length == 0 ? "Antigravity" : label) + "   ·   " + status + " / " + state;
                menu.Items.Add(Item(caption, () => SelectWindow(target)));
            }
            menu.Items.Add(Item(T("Hide all", "隐藏全部窗口"), HideAll));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Preferences());
            menu.Items.Add(Item(T("Diagnostics", "运行诊断"), Diagnostics));
            menu.Items.Add(Item(T("Restart helper", "重启托盘助手"), delegate { restart = true; ExitThread(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item(T("Exit helper and restore", "退出助手并恢复窗口"), ExitThread));
            menu.Items.Add(Item(T("Quit Antigravity", "退出 Antigravity"), QuitAntigravity));
        }

        private void HideAll()
        {
            foreach (var item in targets.DesktopWindows()) Hide(item);
        }

        private void Diagnostics()
        {
            string health = hooks == null ? T("Off", "关闭") : hooks.Healthy ? T("Active", "已启用") : T("Unavailable", "不可用");
            string version = typeof(Tray).Assembly.GetName().Version.ToString(3);
            string text = "v" + version + " · " + String.Format(T(
                "{0} min\nVisible {1} · Recovery records {2}\nWindow events {3} · Input hooks {4}\nSidecar {5} · Matched pages {6}\nShortcut {7} · Settings loaded {8}\nClient found {9}",
                "已运行 {0} 分钟\n可见窗口 {1} · 待恢复 {2}\n窗口事件 {3} · 键鼠钩子 {4}\n本机桥接 {5} · 已匹配页面 {6}\n快捷键 {7} · 设置读取正常 {8}\n检测到客户端 {9}"),
                (long)time.Elapsed.TotalMinutes, visible.Count, recovery.Hidden.Count(), events.Available,
                health, bridgeActive, pages.Count, window.Shortcut, !settings.LoadFailed, targets.PrimaryImagePath != null);
            MessageBox.Show(text, Program.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
