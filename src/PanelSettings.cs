using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel
    {
        private const int SettingsTop = 54, SettingsHeight = 700, ActionTop = 504;
        private sealed class SettingsBody : Panel
        {
            internal SettingsBody() { AutoScroll = false; DoubleBuffered = true; }
        }

        private int settingsOffset, settingsWheel;
        private bool movingThumb;
        private int SettingsRange { get { return Math.Max(0, Px(SettingsHeight) - Px(SettingsTop + 8) - body.Height); } }
        private float SettingsThumb
        {
            get { return Math.Max(Px(20), body.Height * (float)body.Height / (body.Height + SettingsRange)); }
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
            body.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button != MouseButtons.Left || e.X < body.Width - Px(10) || SettingsRange == 0) return;
                movingThumb = body.Capture = true;
                DragSettings(e.Y);
            };
            body.MouseMove += delegate(object sender, MouseEventArgs e) { if (movingThumb) DragSettings(e.Y); };
            body.MouseCaptureChanged += delegate { if (!body.Capture) movingThumb = false; };
            Controls.Add(body);
            foreach (var option in PanelOption.All)
            {
                var button = MakeButton(option.Caption, switches.Count,
                    () => execute(option.Command, null), (g,w,h) => DrawSwitch(g, w, h, option), body);
                button.AccessibleRole = option.Command == PanelCommand.ClickPanel ? AccessibleRole.PushButton : AccessibleRole.CheckButton;
                switches.Add(button);
            }
            AddAction(PanelCommand.RestoreLatest, T("Restore most recent", "恢复最近窗口"));
            AddAction(PanelCommand.Diagnostics, T("Diagnostics", "运行诊断"));
            AddAction(PanelCommand.Restart, T("Restart helper", "重启托盘助手"));
            AddAction(PanelCommand.Exit, T("Exit helper and restore", "退出助手并恢复窗口"));
            AddAction(PanelCommand.Quit, quit.AccessibleName);
        }

        private void AddAction(PanelCommand command, string label)
        {
            var button = MakeButton(label, 20 + actions.Count, () => execute(command, null),
                (g,w,h) => art.Label(g, label, art.Small, command == PanelCommand.Quit ?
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
            settingsOffset = settingsWheel = 0;
            ArrangeSettings();
            ResumeLayout(false);
            RefreshSettings();
            back.Focus();
        }

        private void ArrangeSettings()
        {
            body.SuspendLayout();
            int width = body.Width - Px(24);
            int half = (width - Px(8)) / 2;
            for (int i = 0; i < switches.Count; ++i)
            {
                int top = 30 + 34 * i + (i >= 5 ? 39 : 0) + (i >= 8 ? 39 : 0);
                switches[i].Bounds = new Rectangle(Px(12), Px(top) - settingsOffset, width, Px(top + 34) - Px(top));
            }
            for (int i = 0; i < actions.Count; ++i)
                actions[i].Bounds = new Rectangle(Px(12) + (i % 2) * (half + Px(8)),
                    Px(ActionTop + 43 * (i / 2)) - settingsOffset, i == 4 ? width : half, Px(35));
            // Partial buttons must neither paint clipped text nor remain clickable.
            // Keyboard traversal below scrolls a hidden target into view first.
            foreach (var button in switches.Concat(actions))
                button.Visible = body.ClientRectangle.Contains(button.Bounds);
            body.ResumeLayout(false);
            body.Invalidate(true);
        }

        private void SetSettingsOffset(int offset)
        {
            int next = Math.Min(SettingsRange, Math.Max(0, offset));
            if (settingsOffset == next) return;
            settingsOffset = next;
            ArrangeSettings();
        }

        private void EnsureSettingVisible(Control item)
        {
            if (!inSettings) return;
            if (item.Top < 0) SetSettingsOffset(settingsOffset + item.Top - Px(4));
            else if (item.Bottom > body.Height) SetSettingsOffset(settingsOffset + item.Bottom - body.Height + Px(4));
        }

        private void DragSettings(int y)
        {
            float thumb = SettingsThumb;
            if (body.Height > thumb)
                SetSettingsOffset((int)Math.Round((y - thumb / 2) * SettingsRange / (body.Height - thumb)));
        }

        private bool OptionEnabled(PanelOption option)
        {
            if (option.Command == PanelCommand.RecentOnly && data.Options.ClickPanel) return false;
            return option.Available(data.Light, data.ForceLight, data.HasBridge);
        }

        private void RefreshSettings()
        {
            body.BackColor = palette.Background;
            foreach (var button in switches.Concat(actions).Concat(new[] { back }))
            {
                button.Factor = factor;
                button.Palette = palette;
                button.BackColor = palette.Background;
            }
            for (int i = 0; i < switches.Count; ++i)
            {
                var option = PanelOption.All[i];
                var button = switches[i];
                button.Enabled = OptionEnabled(option);
                string note = !button.Enabled ? option.Command == PanelCommand.Light ?
                    T("Locked by --lightweight", "命令行已强制启用轻量模式") :
                    option.Command == PanelCommand.RecentOnly ? T("Choose Wake for left click", "左键设为唤醒后可用") :
                    data.Light ? T("Unavailable in lightweight mode", "轻量模式下不可用") :
                    T("Requires the Sidecar", "需要 Sidecar 连接") :
                    option.Command == PanelCommand.Light ? T("Disables input hooks and CDP", "关闭键鼠钩子和 CDP 连接") : "";
                button.AccessibleDescription = option.Read(data.Options) ? T("On", "开启") : T("Off", "关闭");
                if (option.Command == PanelCommand.ClickPanel)
                {
                    button.AccessibleDescription = data.Options.ClickPanel ? T("Panel", "面板") : T("Wake", "唤醒");
                    note = T("Switch between wake and panel", "切换左键唤醒窗口或打开面板");
                }
                if (tips.GetToolTip(button) != note) tips.SetToolTip(button, note);
            }
            Invalidate(true);
        }

        private void ShowHomeControls()
        {
            inSettings = false;
            body.Visible = back.Visible = false;
            settings.Visible = more.Visible = quiet.Visible = quit.Visible = true;
        }

        private void CloseSettings()
        {
            ShowHomeControls();
            UpdateData(data);
            if (searching) filter.Focus(); else settings.Focus();
        }

        private void ScrollSettings(int delta)
        {
            settingsWheel += delta;
            int lines = settingsWheel / SystemInformation.MouseWheelScrollDelta;
            settingsWheel %= SystemInformation.MouseWheelScrollDelta;
            if (lines != 0) SetSettingsOffset(settingsOffset - Px(96) * lines);
        }

        private bool SettingsKey(Keys key)
        {
            if (key == Keys.Escape || key == (Keys.Alt | Keys.Left)) { CloseSettings(); return true; }
            if (key == Keys.Enter && ActiveControl is PanelButton) { ((PanelButton)ActiveControl).PerformClick(); return true; }
            if (key == Keys.Up || key == Keys.Down || key == Keys.Tab || key == (Keys.Shift | Keys.Tab))
            {
                var order = new[] { back }.Concat(switches).Concat(actions).Where(b => b.Enabled).ToList();
                int delta = key == Keys.Down || key == Keys.Tab ? 1 : -1;
                int current = order.IndexOf(ActiveControl as PanelButton);
                var target = order[(current + delta + order.Count) % order.Count];
                if (target == back) SetSettingsOffset(0);
                else EnsureSettingVisible(target);
                return target.Focus();
            }
            if (key == Keys.Home) { SetSettingsOffset(0); return back.Focus(); }
            if (key == Keys.End) { SetSettingsOffset(SettingsRange); return actions.Last().Focus(); }
            if (key == Keys.PageUp || key == Keys.PageDown)
            {
                int step = Math.Max(Px(34), body.Height - Px(40));
                SetSettingsOffset(settingsOffset + (key == Keys.PageUp ? -step : step));
                var shown = switches.Concat(actions).Where(b => b.Enabled && b.Visible);
                var target = key == Keys.PageUp ? shown.FirstOrDefault() : shown.LastOrDefault();
                if (target != null) target.Focus();
                return true;
            }
            return false;
        }

        private void DrawSettingsHeader(Graphics g)
        {
            art.Label(g, T("Tray settings", "托盘设置"), art.SettingsTitle, palette.Ink, 51, 4, 224, 44);
            art.Label(g, "v" + typeof(Tray).Assembly.GetName().Version.ToString(3), art.Small,
                palette.Dim, 276, 5, 99, 44, StringAlignment.Far);
            using (var pen = new Pen(palette.Border)) g.DrawLine(pen, 1, SettingsTop - 1, PanelWidth - 1, SettingsTop - 1);
        }

        private void DrawSettingsGroups(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var saved = g.Save();
            g.TranslateTransform(0, -settingsOffset);
            PanelArt.Prepare(g, factor);
            DrawGroup(g, T("Hide windows", "隐藏窗口"), 2);
            DrawGroup(g, T("Restore windows", "唤醒窗口"), 209);
            DrawGroup(g, T("Notifications and mode", "通知与运行模式"), 350);
            using (var pen = new Pen(palette.Border)) g.DrawLine(pen, 16, ActionTop - 11, body.ClientSize.Width / factor - 16, ActionTop - 11);
            g.Restore(saved);
            if (SettingsRange > 0)
            {
                float thumb = SettingsThumb;
                float y = (body.Height - thumb) * settingsOffset / SettingsRange;
                PanelArt.Prepare(g, factor);
                PanelArt.Fill(g, palette.Dim, body.Width / factor - 5, y / factor, 3, thumb / factor, 2);
            }
        }

        private void DrawGroup(Graphics g, string caption, int y)
        {
            if (Px(y) >= settingsOffset && Px(y + 26) <= settingsOffset + body.Height)
                art.Label(g, caption, art.Small, palette.Primary, 18, y, 345, 26);
        }

        private void DrawSwitch(Graphics g, float width, float height, PanelOption option)
        {
            bool enabled = OptionEnabled(option);
            bool on = option.Read(data.Options);
            art.Label(g, option.Caption, art.Body, enabled ? palette.Ink : palette.Dim, 8, -1, width - 62, height);
            if (option.Command == PanelCommand.ClickPanel)
            {
                PanelArt.Fill(g, palette.Selected, width - 90, (height - 26) / 2, 82, 26, 8);
                art.Label(g, on ? T("Panel", "面板") : T("Wake", "唤醒"), art.Small, palette.Primary,
                    width - 86, -1, 52, height, StringAlignment.Center);
                PanelArt.Icon(g, "sort", palette.Primary, width - 25, height / 2, 15);
                return;
            }
            float x = width - 42, y = (height - 18) / 2;
            Color track = on ? palette.Primary : PanelTheme.Mix(palette.Background, palette.Ink, .24);
            if (!enabled) track = PanelTheme.Mix(palette.Background, track, .45);
            PanelArt.Fill(g, track, x, y, 34, 18, 9);
            using (var knob = new SolidBrush(!enabled ? palette.Dim : on ? palette.Background : palette.Ink))
                g.FillEllipse(knob, x + (on ? 18 : 2), y + 2, 14, 14);
        }
    }
}
