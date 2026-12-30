using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal static class PanelTests
    {
        private static PanelRow Example(long id, string title, Activity state, long seconds, bool hidden)
        {
            return new PanelRow { Window = new WindowIdentity { Handle = id }, Title = title, State = state,
                Seconds = seconds, Hidden = hidden };
        }

        private static void Render(TrayPanel panel, string folder, string name)
        {
            Application.DoEvents();
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                if (bitmap.GetPixel(8, 80).ToArgb() != panel.BackColor.ToArgb())
                    throw new Exception("Panel did not render");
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

        internal static void Run(string folder)
        {
            var data = new PanelData { Unread = 2, Theme = PanelTheme.DefaultDark, Quiet = true };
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
            PanelCommand command = PanelCommand.Settings;
            WindowIdentity selected = null;
            using (var panel = new TrayPanel((kind, window) => { command = kind; selected = window; }))
            {
                panel.ArrangeFor(anchor, work, 1, data);
                panel.Show();
                var buttons = panel.Controls.OfType<PanelButton>().ToList();
                Render(panel, folder, "tasks");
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
                data.Theme = "not-a-color";
                panel.UpdateData(data);
                if (panel.BackColor.ToArgb() != Color.White.ToArgb()) throw new Exception("Invalid theme");
                data.Theme = PanelTheme.DefaultDark;
                foreach (float zoom in new[] { 1.25f, 1.5f, 2f })
                {
                    panel.ArrangeFor(anchor, work, zoom, data);
                    if (!work.Contains(panel.Bounds)) throw new Exception("Panel escaped monitor");
                    Render(panel, folder, "tasks-" + (int)(zoom * 100));
                }
                var standalone = new PanelData { ForceLight = true, Light = true };
                standalone.Windows.Add(Example(9, new String('W', 511), Activity.Unknown, -1, false));
                panel.ArrangeFor(new Point(-1920, -80), work, 1, standalone);
                Render(panel, folder, "lightweight");
                if (buttons.Single(b => b.TabIndex == 31).Enabled) throw new Exception("Forced light switch enabled");
                if (!buttons.Single(b => b.TabIndex == 4).Visible) throw new Exception("Window-only row disappeared");
                buttons.Single(b => b.TabIndex == 5).PerformClick();
                if (command != PanelCommand.Hide || selected.Handle != 9) throw new Exception("Window hide button");
                for (int i = 0; i < 30; i++)
                    standalone.Windows.Add(Example(10 + i, "Window " + i, Activity.Unknown, -1, false));
                var small = new Rectangle(-800, 0, 540, 480);
                panel.ArrangeFor(new Point(-800, 0), small, 1.25f, standalone);
                Render(panel, folder, "small-screen");
                if (!small.Contains(panel.Bounds)) throw new Exception("Oversized window on short work area");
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
            Console.WriteLine("PASS native panel rendering, DPI, monitor bounds, actions, themes, search, sorting, quota and empty states");
        }
    }
}
