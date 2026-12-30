using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel
    {
        // A child flyout keeps the tray panel active and shares its theme and DPI.
        private Panel menu;
        private bool menuOpen;
        private readonly List<PanelButton> menuItems = new List<PanelButton>();

        private void AddMenuItem(PanelCommand command, string caption)
        {
            var item = MakeButton(caption, menuItems.Count, delegate {
                CloseMenu();
                execute(command, null);
            }, (g,w,h) => art.Label(g, caption, art.Body,
                command == PanelCommand.Quit ? palette.Tone(Activity.Error) : palette.Ink,
                12, -1, w - 24, h), menu);
            menuItems.Add(item);
        }

        private void ToggleMenu()
        {
            if (menuOpen) { CloseMenu(); return; }
            if (menu == null)
            {
                menu = new Panel { Visible = false };
                Controls.Add(menu);
                menu.Paint += delegate(object sender, PaintEventArgs e) {
                    PanelArt.Prepare(e.Graphics, factor);
                    using (var pen = new Pen(palette.Border))
                    using (var border = PanelArt.Curve(.5f, .5f, 225, 153, 12))
                    {
                        e.Graphics.DrawPath(pen, border);
                        e.Graphics.DrawLine(pen, 14, 110, 212, 110);
                    }
                };
                AddMenuItem(PanelCommand.Diagnostics, T("Run diagnostics", "运行诊断"));
                AddMenuItem(PanelCommand.Restart, T("Restart tray helper", "重启托盘助手"));
                AddMenuItem(PanelCommand.Exit, T("Exit helper and restore", "退出助手并恢复窗口"));
                AddMenuItem(PanelCommand.Quit, quit.AccessibleName);
            }
            menuOpen = more.Selected = true;
            more.Invalidate();
            menu.Bounds = new Rectangle(Px(154), Px(47), Px(226), Px(154));
            using (var shape = PanelArt.Curve(0, 0, menu.Width, menu.Height, Px(12)))
                menu.Region = new Region(shape);
            menu.BackColor = palette.Subtle;
            for (int i = 0; i < menuItems.Count; ++i)
            {
                var item = menuItems[i];
                item.Palette = palette;
                item.BackColor = menu.BackColor;
                Place(item, 6, 6 + 34 * i + (i == 3 ? 6 : 0), 214, 34);
            }
            menu.BringToFront();
            menu.Visible = true;
            menuItems[0].Focus();
        }

        private void CloseMenu()
        {
            if (!menuOpen) return;
            menuOpen = more.Selected = false;
            menu.Visible = false;
            more.Invalidate();
            if (Visible) more.Focus();
        }

        private bool MenuKey(Keys key)
        {
            if (key == Keys.Escape) { CloseMenu(); return true; }
            int index = menuItems.IndexOf(ActiveControl as PanelButton);
            if (key == Keys.Enter || key == Keys.Space)
            {
                if (index >= 0) menuItems[index].PerformClick();
                return true;
            }
            bool previous = key == Keys.Up || key == (Keys.Shift | Keys.Tab);
            if (previous || key == Keys.Down || key == Keys.Tab || key == Keys.Home || key == Keys.End)
            {
                int count = menuItems.Count;
                int target = key == Keys.Home ? 0 : key == Keys.End ? count - 1 :
                    (index + count + (previous ? -1 : 1)) % count;
                menuItems[target].Focus();
                return true;
            }
            return false;
        }
    }
}
