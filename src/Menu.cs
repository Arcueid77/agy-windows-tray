using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class Tray
    {
        private void ChangeOption(PanelOption option)
        {
            if (!option.Available(Light, forceLight, bridge != null)) return;
            var next = options.Copy();
            bool current = option.Command == PanelCommand.Minimize ? monitor.HideOnMinimize : option.Read(options);
            option.Write(next, !current);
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
            if (option.Command == PanelCommand.Minimize) monitor.SetHideOnMinimize(next.HideOnMinimize);
            options = next;
            ApplyOptions();
        }

        private void Popup()
        {
            if (!window.Ready || quitting) return;
            DismissPanel();
            OpenPanel(Cursor.Position);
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
