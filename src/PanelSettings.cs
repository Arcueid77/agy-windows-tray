using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel
    {
        private const int SettingsTop = 54, SettingsHeight = 620, ActionTop = 440;
        private sealed class SettingsBody : Panel
        {
            internal SettingsBody() { AutoScroll = true; DoubleBuffered = true; }
        }

        private bool inSettings;
        private SettingsBody body;
        private PanelButton back;
        private readonly List<PanelButton> switches = new List<PanelButton>();
        private readonly List<PanelButton> actions = new List<PanelButton>();

        private void CreateSettings()
        {
            back = MakeButton(T("Back", "返回"), 50, CloseSettings,
                (g,w,h) => PanelArt.Icon(g, "back", palette.Ink, w/2, h/2, 19));
            body = new SettingsBody { TabIndex = 51 };
            body.Paint += DrawSettingsGroups;
            Controls.Add(body);
            foreach (var option in PanelOption.All)
            {
                var button = MakeButton(option.Caption, switches.Count,
                    () => execute(option.Command, null), (g,w,h) => DrawSwitch(g, w, h, option), body);
                button.AccessibleRole = AccessibleRole.CheckButton;
                switches.Add(button);
            }
            AddAction(PanelCommand.RestoreLatest, T("Restore most recent", "恢复最近窗口"));
            AddAction(PanelCommand.Diagnostics, T("Diagnostics", "运行诊断"));
            AddAction(PanelCommand.Restart, T("Restart helper", "重启托盘助手"));
            AddAction(PanelCommand.Exit, T("Exit helper and restore", "退出助手并恢复窗口"));
            AddAction(PanelCommand.Quit, T("Quit Antigravity…", "退出 Antigravity…"));
        }

        private void AddAction(PanelCommand command, string label)
        {
            var button = MakeButton(label, 20 + actions.Count, () => execute(command, null),
                (g,w,h) => PanelArt.Label(g, label, art.Small, command == PanelCommand.Quit ?
                    palette.Tone(Activity.Error) : palette.Ink, 3, -1, w - 6, h, StringAlignment.Center), body);
            button.Tonal = true;
            actions.Add(button);
        }

        private void OpenSettings()
        {
            if (inSettings) return;
            SuspendLayout();
            inSettings = true;
            foreach (Control control in Controls) control.Visible = false;
            if (body == null) CreateSettings();
            SetPanelBounds(SettingsHeight);
            Place(back, 11, 10, 34, 34);
            body.Bounds = new Rectangle(Px(2), Px(SettingsTop), Width - Px(4), Height - Px(SettingsTop + 8));
            back.Visible = body.Visible = true;
            body.AutoScrollPosition = Point.Empty;
            body.SuspendLayout();
            // Round the same two edges as body.Bounds to avoid a one-pixel scrollbar at 125% DPI.
            int full = Px(SettingsHeight) - Px(SettingsTop + 8);
            body.AutoScrollMinSize = new Size(0, full);
            int width = body.Width - Px(20) - (body.Height < full ? SystemInformation.VerticalScrollBarWidth : 0);
            int half = (width - Px(8)) / 2;
            for (int i = 0; i < switches.Count; ++i)
            {
                int top = 28 + 34 * i + (i >= 5 ? 28 : 0) + (i >= 7 ? 28 : 0);
                switches[i].Bounds = new Rectangle(Px(10), Px(top), width, Px(34));
            }
            for (int i = 0; i < actions.Count; ++i)
                actions[i].Bounds = new Rectangle(Px(10) + (i % 2) * (half + Px(8)),
                    Px(ActionTop + 40 * (i / 2)), i == 4 ? width : half, Px(34));
            body.ResumeLayout(true);
            ResumeLayout(false);
            RefreshSettings();
            back.Focus();
        }

        private void RefreshSettings()
        {
            body.BackColor = palette.Background;
            foreach (var button in switches.Concat(actions))
            {
                button.Factor = factor;
                button.Palette = palette;
                button.BackColor = palette.Background;
            }
            for (int i = 0; i < switches.Count; ++i)
            {
                var option = PanelOption.All[i];
                var button = switches[i];
                button.Enabled = option.Available(data.Light, data.ForceLight, data.HasBridge);
                string note = !button.Enabled ? option.Command == PanelCommand.Light ?
                    T("Locked by --lightweight", "命令行已强制启用轻量模式") :
                    data.Light ? T("Unavailable in lightweight mode", "轻量模式下不可用") :
                    T("Requires the Sidecar", "需要 Sidecar 连接") :
                    option.Command == PanelCommand.Light ? T("Disables input hooks and CDP", "关闭键鼠钩子和 CDP 连接") : "";
                button.AccessibleDescription = option.Read(data.Options) ? T("On", "开启") : T("Off", "关闭");
                if (tips.GetToolTip(button) != note) tips.SetToolTip(button, note);
            }
            Invalidate(true);
        }

        private void ShowHomeControls()
        {
            inSettings = false;
            body.Visible = back.Visible = false;
            settings.Visible = sort.Visible = quiet.Visible = light.Visible = hide.Visible = restore.Visible = true;
        }

        private void CloseSettings()
        {
            ShowHomeControls();
            UpdateData(data);
            if (searching) filter.Focus(); else settings.Focus();
        }

        private void ScrollSettings(int delta)
        {
            body.AutoScrollPosition = new Point(0, Math.Max(0, -body.AutoScrollPosition.Y - Px(96) * delta / 120));
        }

        private bool SettingsKey(Keys key)
        {
            if (key == Keys.Escape || key == (Keys.Alt | Keys.Left)) { CloseSettings(); return true; }
            if (key == Keys.Enter && ActiveControl is PanelButton) { ((PanelButton)ActiveControl).PerformClick(); return true; }
            if (key == Keys.Up || key == Keys.Down)
                return SelectNextControl(ActiveControl, key == Keys.Down, true, true, true);
            if (key == Keys.Home) return back.Focus();
            if (key == Keys.End) return actions.Last().Focus();
            if (key == Keys.PageUp || key == Keys.PageDown)
            {
                ScrollSettings(key == Keys.PageUp ? 360 : -360);
                return true;
            }
            return false;
        }

        private void DrawSettingsHeader(Graphics g)
        {
            PanelArt.Label(g, T("Tray settings", "托盘设置"), art.Brand, palette.Ink, 51, 4, 224, 44);
            PanelArt.Label(g, "v" + typeof(Tray).Assembly.GetName().Version.ToString(3), art.Small,
                palette.Dim, 276, 5, 99, 44, StringAlignment.Far);
            using (var pen = new Pen(palette.Border)) g.DrawLine(pen, 1, SettingsTop - 1, PanelWidth - 1, SettingsTop - 1);
        }

        private void DrawSettingsGroups(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var saved = g.Save();
            g.TranslateTransform(0, body.AutoScrollPosition.Y);
            PanelArt.Prepare(g, factor);
            PanelArt.Label(g, T("Hide windows", "隐藏窗口"), art.Small, palette.Primary, 18, 2, 345, 26);
            PanelArt.Label(g, T("Restore windows", "唤醒窗口"), art.Small, palette.Primary, 18, 200, 345, 26);
            PanelArt.Label(g, T("Notifications and mode", "通知与运行模式"), art.Small, palette.Primary, 18, 296, 345, 26);
            using (var pen = new Pen(palette.Border)) g.DrawLine(pen, 16, ActionTop - 8, body.ClientSize.Width / factor - 16, ActionTop - 8);
            g.Restore(saved);
        }

        private void DrawSwitch(Graphics g, float width, float height, PanelOption option)
        {
            bool enabled = option.Available(data.Light, data.ForceLight, data.HasBridge);
            bool on = option.Read(data.Options);
            PanelArt.Label(g, option.Caption, art.Body, enabled ? palette.Ink : palette.Dim, 8, -1, width - 62, height);
            float x = width - 42, y = (height - 18) / 2;
            Color track = on ? palette.Primary : PanelTheme.Mix(palette.Background, palette.Ink, .24);
            if (!enabled) track = PanelTheme.Mix(palette.Background, track, .45);
            PanelArt.Fill(g, track, x, y, 34, 18, 9);
            using (var knob = new SolidBrush(!enabled ? palette.Dim : on ? palette.Background : palette.Ink))
                g.FillEllipse(knob, x + (on ? 18 : 2), y + 2, 14, 14);
        }
    }
}
