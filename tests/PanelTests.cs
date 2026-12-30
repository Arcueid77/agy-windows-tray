using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal static class PanelTests
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        private static PanelRow Example(long id, string title, Activity state, long seconds, bool hidden)
        {
            return new PanelRow { Window = new WindowIdentity { Handle = id }, Title = title, State = state,
                Seconds = seconds, Hidden = hidden };
        }

        private static int Ink(Bitmap image, Rectangle area, Color background)
        {
            int count = 0;
            for (int y = area.Top; y < area.Bottom; ++y)
                for (int x = area.Left; x < area.Right; ++x)
                    if (image.GetPixel(x, y).ToArgb() != background.ToArgb()) ++count;
            return count;
        }

        private static void CheckText()
        {
            using (var art = new PanelArt())
            using (var renderer = new PanelText())
            using (var image = new Bitmap(360, 112, PixelFormat.Format32bppRgb))
            using (var g = Graphics.FromImage(image))
            {
                if (art.Body.Size != 14f || art.Small.Size != 12.5f) throw new Exception("Changed tray text sizes");
                var bounds = new RectangleF(6, 2, 136, 32);
                foreach (float factor in new[] { 1f, 1.25f, 1.5f, 2f, 1f })
                {
                    g.ResetTransform();
                    g.TranslateTransform(12, 8);
                    PanelArt.Prepare(g, factor);
                    foreach (var alignment in new[] { StringAlignment.Near, StringAlignment.Center, StringAlignment.Far })
                    {
                        g.Clear(Color.Black);
                        if (!renderer.TryDraw(g, "Ag 托盘", art.Body, Color.White, bounds, alignment))
                            throw new Exception("DirectWrite unavailable during panel test");
                        g.Flush();
                        int third = (int)(bounds.Width * factor / 3);
                        int left = 12 + (int)(bounds.Left * factor) + (int)alignment * third;
                        var region = new Rectangle(left, 8, third, (int)(34 * factor));
                        if (Ink(image, region, Color.Black) < 20) throw new Exception("Text alignment " + alignment);
                    }
                    g.Clear(Color.White);
                    if (!renderer.TryDraw(g, new String('W', 511), art.Small, Color.Black, bounds, StringAlignment.Near))
                        throw new Exception("DirectWrite trimming failed");
                    g.Flush();
                    int edge = (int)Math.Ceiling(12 + bounds.Right * factor);
                    if (Ink(image, new Rectangle(12, 8, edge - 12, (int)(34 * factor)), Color.White) < 50 ||
                        Ink(image, new Rectangle(edge, 0, image.Width - edge, image.Height), Color.White) != 0)
                        throw new Exception("Truncated text escaped label bounds");
                }
                g.ResetTransform();
                g.Clear(Color.Black);
                var translucent = Color.FromArgb(220, Color.White);
                if (renderer.TryDraw(g, "ABC", art.Body, translucent, bounds, StringAlignment.Near))
                    throw new Exception("Unsupported alpha sent to opaque renderer");
                art.Label(g, "ABC", art.Body, translucent, 6, 2, 136, 32);
                g.Flush();
                if (Ink(image, Rectangle.Round(bounds), Color.Black) < 20) throw new Exception("Text fallback failed");
            }
            Console.WriteLine("PASS DirectWrite, mixed text, scale changes, alignment, clipping and GDI+ fallback");
        }

        private static void Render(TrayPanel panel, string folder, string name)
        {
            Application.DoEvents();
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                // WM_PRINT paints siblings in reverse Z order. For an overlapping
                // flyout, render the actual topmost child last, just as Windows does.
                if (name == "more")
                {
                    var top = panel.GetChildAtPoint(new Point(191, 70));
                    if (!(top is Panel) || panel.Controls.GetChildIndex(top) != 0)
                        throw new Exception("Action flyout is behind another control");
                    top.DrawToBitmap(bitmap, top.Bounds);
                }
                // Sample the empty gutter at the same logical height at every scale.
                if (bitmap.GetPixel(8, 80 * panel.Width / 396).ToArgb() != panel.BackColor.ToArgb())
                    throw new Exception("Panel did not render: " + name);
                // WM_PRINT applies a child viewport origin. A double translation loses button labels.
                if (name == "tasks" && Ink(bitmap, new Rectangle(59, 60, 135, 25), bitmap.GetPixel(210, 72)) < 40)
                    throw new Exception("Missing search label");
                if (name == "settings" && Ink(bitmap, new Rectangle(18, 84, 238, 28), panel.BackColor) < 40)
                    throw new Exception("Missing nested settings label");
                if (String.IsNullOrWhiteSpace(folder)) return;
                Directory.CreateDirectory(folder);
                bitmap.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
            }
        }

        private static void Key(Control button, Keys key)
        {
            var message = Message.Create(button.Handle, 0x100, (IntPtr)key, IntPtr.Zero);
            if (!button.PreProcessMessage(ref message)) throw new Exception("Unprocessed panel key " + key);
        }

        // DrawToBitmap supplies a clean background, unlike the shared WinForms paint buffer.
        private static void CheckRepaint(PanelButton button)
        {
            using (var buffer = new Bitmap(button.Width, button.Height))
            using (var graphics = Graphics.FromImage(buffer))
            using (var args = new PaintEventArgs(graphics, button.ClientRectangle))
            {
                graphics.Clear(Color.Magenta);
                var paint = typeof(PanelButton).GetMethod("OnPaint",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                paint.Invoke(button, new object[] { args });
                if (buffer.GetPixel(0, 0).ToArgb() != button.BackColor.ToArgb())
                    throw new Exception("Leftover pixels on " + button.AccessibleName);
            }
        }

        private static void CheckSettingsEnd(Panel body, PanelButton back, PanelButton last)
        {
            Key(back, Keys.End);
            if (body.AutoScroll || body.VerticalScroll.Visible || !last.Focused || !body.ClientRectangle.Contains(last.Bounds))
                throw new Exception("Last settings action is not fully visible after End");
        }

        internal static void Run(string folder)
        {
            CheckText();
            var data = new PanelData { Unread = 2, Theme = PanelTheme.DefaultDark, Quiet = true, HasBridge = true };
            data.Windows.Add(Example(1, "Windows Tray", Activity.Idle, 7300, false));
            data.Windows.Add(Example(2, "Orbit Notes", Activity.Running, 1120, true));
            data.Windows.Add(Example(3, "Atlas API", Activity.Waiting, 138, true));
            data.Windows.Add(Example(4, "Canvas Studio", Activity.Unread, 33, true));
            data.Windows.Add(Example(5, "Agent Workbench", Activity.Error, 344, false));
            if (data.Rows(false)[0].Window.Handle != 2 || data.Rows(true)[0].Window.Handle != 5 ||
                data.Rows(true)[1].State != Activity.Waiting || data.Rows(true)[3].Duration != "18m")
                throw new Exception("Task or window ordering");
            if (PanelRow.CleanTitle("(2) X\tY - Antigravity") != "X Y") throw new Exception("Title normalization");
            data.ReadQuota(new Report { quotaAt = 2, fiveHour = 90 }, 300002);
            data.ReadQuota(new Report { quotaAt = 300008, fiveHour = 90 }, 300006);
            data.ReadQuota(new Report { quotaAt = 300001, weekly = 101, fiveHour = -1 }, 300006);
            if (data.FiveHour != null || data.Weekly != null) throw new Exception("Unusable quota was displayed");
            data.ReadQuota(new Report { quotaAt = 300004, fiveHour = 78, weekly = 43 }, 300006);
            data.ReadQuota(new Report { quotaAt = 300003, fiveHour = 31 }, 300006);
            if (data.FiveHour != 78 || data.Weekly != 43) throw new Exception("Combined quota from different pages");

            var work = new Rectangle(-1920, -80, 1920, 1080);
            var anchor = new Point(-3, 1005);
            PanelCommand command = PanelCommand.RestoreAll;
            WindowIdentity selected = null;
            PanelRow opened = null;
            using (var panel = new TrayPanel((kind, window) => { command = kind; selected = window; }, row => opened = row))
            {
                panel.ArrangeFor(anchor, work, 1, data);
                panel.Show();
                var buttons = panel.Controls.OfType<PanelButton>().ToList();
                Render(panel, folder, "tasks");
                foreach (var button in buttons.Where(b => b.Visible)) CheckRepaint(button);
                var gear = buttons.Single(b => b.TabIndex == 2);
                var home = panel.Bounds;
                gear.PerformClick();
                Render(panel, folder, "settings");
                var body = panel.Controls.OfType<Panel>().Single();
                var back = panel.Controls.OfType<PanelButton>().Single(b => b.TabIndex == 50);
                var controls = body.Controls.OfType<PanelButton>().OrderBy(b => b.TabIndex).ToList();
                var commands = new[] { PanelCommand.Minimize, PanelCommand.Close, PanelCommand.AltF4,
                    PanelCommand.WhenBusy, PanelCommand.Startup, PanelCommand.ClickPanel, PanelCommand.RecentOnly, PanelCommand.Hotkey,
                    PanelCommand.Notify, PanelCommand.Quiet, PanelCommand.Light, PanelCommand.RestoreLatest,
                    PanelCommand.Diagnostics, PanelCommand.Restart, PanelCommand.Exit, PanelCommand.Quit };
                if (gear.Visible || !back.Visible || controls.Count != commands.Length || !work.Contains(panel.Bounds))
                    throw new Exception("Settings layout");
                for (int i = 0; i < controls.Count; i++)
                {
                    var button = controls[i];
                    if (!button.Visible || !button.Enabled || !body.ClientRectangle.Contains(button.Bounds))
                        throw new Exception("Unavailable setting " + commands[i]);
                    CheckRepaint(button);
                    button.PerformClick();
                    if (command != commands[i]) throw new Exception("Wrong setting " + commands[i]);
                }
                data.Options.ClickPanel = true;
                panel.UpdateData(data);
                if (controls[6].Enabled || controls[5].AccessibleDescription != Program.Text("Panel", "面板")) throw new Exception("Left click preference");
                data.HasBridge = false;
                panel.UpdateData(data);
                if (controls[3].Enabled || controls[8].Enabled || !controls[1].Enabled)
                    throw new Exception("Missing Sidecar was ignored");
                data.HasBridge = true;
                data.Light = true;
                panel.UpdateData(data);
                if (controls[1].Enabled || controls[2].Enabled || controls[3].Enabled || controls[8].Enabled || !controls[10].Enabled)
                    throw new Exception("Lightweight settings");
                data.Light = false;
                panel.UpdateData(data);
                back.PerformClick();
                if (!gear.Visible || body.Visible || home != panel.Bounds) throw new Exception("Return from settings");
                buttons.Single(b => b.TabIndex == 4).PerformClick();
                if (command != PanelCommand.Select || selected.Handle != 5)
                    throw new Exception("First task did not target the error window");
                var sort = buttons.Single(b => b.TabIndex == 1);
                sort.PerformClick();
                Render(panel, folder, "windows");
                buttons.Single(b => b.TabIndex == 4).PerformClick();
                if (selected.Handle != 2) throw new Exception("Hidden priority");
                sort.PerformClick();
                Key(sort, Keys.Control | Keys.K);
                var filter = panel.Controls.OfType<TextBox>().Single();
                if (!filter.Visible) throw new Exception("Search did not open");
                filter.Text = "ATLas";
                Render(panel, folder, "search");
                gear.PerformClick();
                if (filter.Visible) throw new Exception("Search still visible in settings");
                Key(back, Keys.Escape);
                if (!filter.Visible || filter.Text != "ATLas") throw new Exception("Settings lost search");
                Key(filter, Keys.Enter);
                if (selected.Handle != 3) throw new Exception("Filtered selection");
                filter.Text = "no match";
                Render(panel, folder, "no-match");
                if (buttons.Single(b => b.TabIndex == 4).Visible) throw new Exception("Missing filter");
                Key(filter, Keys.Escape);
                if (filter.Visible || filter.TextLength > 0) throw new Exception("Search wasn't cleared");
                data.Theme = PanelTheme.DefaultLight;
                panel.UpdateData(data);
                Render(panel, folder, "light");
                if (panel.BackColor.ToArgb() != Color.White.ToArgb()) throw new Exception("Light theme");
                Key(sort, Keys.Control | Keys.K);
                filter.Text = "搜索 Atlas";
                Render(panel, folder, "search-light");
                Key(filter, Keys.Escape);
                data.Theme = "not-a-color";
                panel.UpdateData(data);
                if (panel.BackColor.ToArgb() != Color.White.ToArgb()) throw new Exception("Invalid theme");
                data.Theme = PanelTheme.DefaultDark;
                foreach (float zoom in new[] { 1.25f, 1.5f, 2f })
                {
                    panel.ArrangeFor(anchor, work, zoom, data);
                    if (!work.Contains(panel.Bounds)) throw new Exception("Panel escaped monitor");
                    Render(panel, folder, "tasks-" + (int)(zoom * 100));
                    gear.PerformClick();
                    Render(panel, folder, "settings-" + (int)(zoom * 100));
                    // Windows can cap the form height below the simulated monitor's work area.
                    // Compare the actual client height to the full 700 logical pixels at this DPI.
                    bool needsScroll = panel.ClientSize.Height < (int)Math.Round(700 * zoom);
                    if (!work.Contains(panel.Bounds) || body.HorizontalScroll.Visible ||
                        body.AutoScroll || body.VerticalScroll.Visible)
                        throw new Exception(String.Format("Settings at {0}: form {1}, body {2}, content {3}, H={4}, V={5}",
                            zoom, panel.ClientSize, body.ClientSize, body.AutoScrollMinSize,
                            body.HorizontalScroll.Visible, body.VerticalScroll.Visible));
                    if (needsScroll) CheckSettingsEnd(body, back, controls.Last());
                    back.PerformClick();
                }
                var one = new PanelData { Theme = PanelTheme.DefaultDark, HasBridge = true, Unread = 1,
                    FiveHour = 76, Weekly = 42 };
                var windowRow = Example(6, "Antigravity", Activity.Idle, 12, false);
                windowRow.WindowNumber = 1;
                one.Windows.Add(windowRow);
                var sample = new Report { id = 7, canNavigate = true, sessions = new[] {
                    new SessionReport { op = 31, title = "搜索结果排序与键盘交互", state = "running", current = true, seconds = 248 },
                    new SessionReport { op = 32, title = "Atlas API · 发布检查", state = "waiting", seconds = 83 },
                    new SessionReport { op = 33, title = "设计新手引导", state = "unread", seconds = 302 },
                    new SessionReport { op = 34, title = "Windows Tray · 回归测试", state = "error", seconds = 41 },
                    new SessionReport { op = 35, title = "整理更新日志", state = "finished", seconds = 110 },
                    new SessionReport { op = 36, title = "主题配色", state = "idle", seconds = 3652 },
                    new SessionReport { op = 0, title = "Invalid", state = "idle" },
                    new SessionReport { op = 36, title = "Duplicate", state = "idle" },
                    new SessionReport { op = 37, title = new String('a', 73), state = "idle" },
                    new SessionReport { op = 38, title = "Invalid", state = "unsupported" },
                    new SessionReport { op = 39, title = "Invalid", state = "idle", seconds = -5 }
                } };
                windowRow.ReadSessions(sample);
                if (one.Rows(true).Count != 6 || one.Rows(true)[0].Operation != 34 || one.Rows(false)[0].Operation != 31)
                    throw new Exception("Session payload validation or order");
                panel.ArrangeFor(anchor, work, 1, one);
                var rowButton = buttons.Single(b => b.TabIndex == 4);
                var eyeButton = buttons.Single(b => b.TabIndex == 5);
                var quit = buttons.Single(b => b.TabIndex == 31);
                var restore = buttons.Single(b => b.TabIndex == 32);
                var hide = buttons.Single(b => b.TabIndex == 33);
                var more = buttons.Single(b => b.TabIndex == 30);
                Render(panel, folder, "sessions");
                one.Light = true;
                if (!one.Compact || one.Rows(true).Any(b => b.IsSession)) throw new Exception("Leaked sessions in lightweight mode");
                one.Light = one.HasBridge = false;
                if (!one.Compact || one.Rows(true).Any(b => b.IsSession)) throw new Exception("Leaked sessions after disconnect");
                one.HasBridge = true;
                if (eyeButton.Visible || restore.Visible || restore.Enabled || !hide.Visible || !hide.Enabled)
                    throw new Exception("Single window with sessions should offer Hide window only");
                rowButton.PerformClick();
                if (opened == null || opened.Operation != 34 || opened.PageId != 7 || opened.Window.Handle != 6)
                    throw new Exception("Session click selected wrong operation");
                sort.PerformClick();
                rowButton.PerformClick();
                if (opened.Operation != 31) throw new Exception("Recent session sort");
                sort.PerformClick();
                Key(sort, Keys.Control | Keys.K);
                filter.Text = "Atlas";
                Key(filter, Keys.Enter);
                if (opened.Operation != 32) throw new Exception("Session search");
                Key(filter, Keys.Escape);
                foreach (var row in windowRow.Sessions) row.CanNavigate = false;
                panel.UpdateData(one);
                Render(panel, folder, "sessions-readonly");
                if (rowButton.AccessibleDescription != Program.Text("Status only. Click to wake the window.", "仅展示状态，点击唤醒窗口"))
                    throw new Exception("Missing session fallback notice");
                more.PerformClick();
                Render(panel, folder, "more");
                var flyout = panel.Controls.OfType<Panel>().Single(b => b.Visible);
                var options = flyout.Controls.OfType<PanelButton>().OrderBy(b => b.TabIndex).ToList();
                var quick = new[] { PanelCommand.Diagnostics, PanelCommand.Restart, PanelCommand.Exit, PanelCommand.Quit };
                Key(options[0], Keys.Escape);
                if (flyout.Visible) throw new Exception("Escape left flyout open");
                for (int i = 0; i < quick.Length; i++)
                {
                    more.PerformClick();
                    options[i].PerformClick();
                    if (command != quick[i] || flyout.Visible) throw new Exception("Quick action " + i);
                }
                hide.PerformClick();
                if (command != PanelCommand.HideAll) throw new Exception("Wrong single hide action");
                quit.PerformClick();
                if (command != PanelCommand.Quit) throw new Exception("Wrong quit action");
                var other = Example(7, "Secondary", Activity.Idle, -1, false);
                one.Windows.Add(other);
                panel.UpdateData(one);
                Render(panel, folder, "mixed");
                if (!eyeButton.Visible || one.Rows(true).Count != 7) throw new Exception("Window fallback for unmatched page");
                eyeButton.PerformClick();
                if (command != PanelCommand.Hide || selected.Handle != 6) throw new Exception("Session eye target");
                one.Windows.Remove(other);
                Key(sort, Keys.Control | Keys.K);
                filter.Text = "missing";
                windowRow.Sessions.Clear();
                windowRow.Hidden = true;
                panel.UpdateData(one);
                Render(panel, folder, "single-window");
                if (sort.Visible || filter.Visible || !rowButton.Visible || !restore.Visible || !restore.Enabled || hide.Visible)
                    throw new Exception("Single-window fallback or restore state");
                Key(rowButton, Keys.Control | Keys.K);
                if (filter.Visible) throw new Exception("Search visible in compact mode");
                restore.PerformClick();
                if (command != PanelCommand.RestoreAll) throw new Exception("Wrong restore action");
                var standalone = new PanelData { ForceLight = true, Light = true };
                standalone.Windows.Add(Example(9, new String('W', 511), Activity.Unknown, -1, false));
                panel.ArrangeFor(new Point(-1920, -80), work, 1, standalone);
                Render(panel, folder, "lightweight");
                standalone.Unread = 121;
                panel.UpdateData(standalone);
                Render(panel, folder, "lightweight-unread");
                standalone.Unread = 0;
                if (!quit.Enabled || sort.Visible || !hide.Visible || restore.Visible || eyeButton.Visible)
                    throw new Exception("Lightweight compact layout");
                if (!buttons.Single(b => b.TabIndex == 4).Visible) throw new Exception("Window-only row disappeared");
                for (int i = 0; i < 30; i++)
                    standalone.Windows.Add(Example(10 + i, "Window " + i, Activity.Unknown, -1, false));
                var small = new Rectangle(-800, 0, 540, 480);
                panel.ArrangeFor(new Point(-800, 0), small, 1.25f, standalone);
                Render(panel, folder, "small-screen");
                eyeButton.PerformClick();
                if (command != PanelCommand.Hide || selected.Handle != 9) throw new Exception("Window hide button");
                if (!small.Contains(panel.Bounds)) throw new Exception("Oversized window on short work area");
                gear.PerformClick();
                Render(panel, folder, "settings-small");
                if (controls[10].Enabled || !small.Contains(panel.Bounds) || body.VerticalScroll.Visible || body.AutoScroll)
                    throw new Exception("Forced lightweight or short settings page");
                int initialTop = controls[0].Top;
                SendMessage(controls[0].Handle, 0x020A, (IntPtr)(-120 << 16), IntPtr.Zero);
                Application.DoEvents();
                if (controls[0].Top >= initialTop) throw new Exception("Settings wheel from row did not scroll");
                Key(back, Keys.Home);
                foreach (var target in controls.Where(b => b.Enabled))
                {
                    Key(panel.ActiveControl, Keys.Down);
                    if (!target.Focused || !body.ClientRectangle.Contains(target.Bounds))
                        throw new Exception("Invisible settings focus " + target.AccessibleName);
                }
                Key(controls.Last(), Keys.Home);
                Key(back, Keys.PageDown);
                if (controls[0].Top >= initialTop) throw new Exception("PageDown did not scroll");
                Render(panel, folder, "settings-small-middle");
                Key(panel.ActiveControl, Keys.PageUp);
                if (controls[0].Top != initialTop) throw new Exception("PageUp did not scroll");
                CheckSettingsEnd(body, back, controls.Last());
                Render(panel, folder, "settings-small-bottom");
                Key(controls.Last(), Keys.Home);
                if (controls[0].Top != initialTop || !back.Focused) throw new Exception("Home did not scroll");
                Key(back, Keys.Escape);
                if (!gear.Visible || body.Visible) throw new Exception("Escape from settings");
                var firstRow = buttons.Single(b => b.TabIndex == 4);
                Key(firstRow, Keys.End);
                Key(panel.ActiveControl, Keys.Enter);
                if (command != PanelCommand.Select || selected.Handle != 39) throw new Exception("Last row keyboard activation");
                Key(panel.ActiveControl, Keys.Home);
                Key(panel.ActiveControl, Keys.Down);
                Key(panel.ActiveControl, Keys.Enter);
                if (selected.Handle != 10) throw new Exception("Keyboard scroll");
                panel.ArrangeFor(anchor, work, 1, new PanelData());
                Render(panel, folder, "empty");
                if (buttons.Single(b => b.TabIndex == 33).Enabled) throw new Exception("Empty hide all enabled");
                panel.Hide();
            }
            Console.WriteLine("PASS panel repaint, DPI, monitor bounds, settings, actions, themes, search, sorting, quota and empty states");
        }
    }
}
