using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed class TrayWindow : NativeWindow, IDisposable
    {
        private const uint NotificationFlags = 1 | 2 | 4; // message, icon, tooltip
        private readonly uint taskbarCreated = Windows.RegisterWindowMessage("TaskbarCreated");
        private readonly Action restore, popup, exit;
        internal Action NotificationClick, Resume, DoubleClick;
        internal Action<Point> SingleClick;
        internal bool Shortcut;
        private IntPtr badge, original;
        private Activity drawn;
        private bool bright;
        private readonly Timer clickTimer = new Timer();
        private Point clickPoint;
        private bool ignoreRelease;
        private Windows.NotifyData icon;
        private IntPtr shell;
        private uint shellPid;
        private bool registered;
        internal bool RegistrationChanged;

        internal TrayWindow(IntPtr iconHandle, Action restore, Action popup, Action exit)
        {
            original = iconHandle;
            this.restore = restore;
            this.popup = popup;
            this.exit = exit;
            clickTimer.Tick += delegate {
                clickTimer.Stop();
                if (Ready) SingleClick(clickPoint);
            };
            // TaskbarCreated is broadcast to top-level windows.
            CreateHandle(new CreateParams { Caption = Program.Caption, ExStyle = 0x80 });
            icon = new Windows.NotifyData {
                Size = (uint)Marshal.SizeOf(typeof(Windows.NotifyData)), Window = Handle, Id = 1,
                Flags = NotificationFlags, Message = Windows.WmTray, Icon = iconHandle,
                Tip = Program.Caption
            };
        }

        internal bool Ready
        {
            get
            {
                uint pid;
                return registered && Windows.FindWindow("Shell_TrayWnd", null) == shell &&
                    Windows.GetWindowThreadProcessId(shell, out pid) != 0 && pid == shellPid;
            }
        }

        internal bool EnsureRegistered()
        {
            if (Ready) return true;
            registered = false;
            shell = Windows.FindWindow("Shell_TrayWnd", null);
            if (shell == IntPtr.Zero || Windows.GetWindowThreadProcessId(shell, out shellPid) == 0) return false;
            registered = Windows.Shell_NotifyIcon(Windows.NimAdd, ref icon) || Windows.Shell_NotifyIcon(Windows.NimModify, ref icon);
            if (registered) RegistrationChanged = true;
            return Ready;
        }

        internal bool SetShortcut(bool enabled)
        {
            if (enabled == Shortcut) return true;
            if (enabled) return Shortcut = Windows.RegisterHotKey(Handle, 73, 0x4003, 0x41);
            Windows.UnregisterHotKey(Handle, 73);
            Shortcut = false;
            return true;
        }

        internal void Display(string tooltip, Activity state, bool pulse)
        {
            if (!Ready) return;
            bool update = state != drawn || (state == Activity.Running && pulse != bright);
            if (!update && tooltip == icon.Tip) return;
            if (update)
            {
                IntPtr next = IntPtr.Zero;
                if (state >= Activity.Running)
                {
                    var color = state == Activity.Error ? Color.Tomato :
                        state == Activity.Waiting ? Color.Gold :
                        state == Activity.Unread ? Color.LimeGreen :
                        pulse ? Color.DeepSkyBlue : Color.RoyalBlue;
                    using (var image = new Bitmap(32, 32))
                    using (var canvas = Graphics.FromImage(image))
                    using (var brush = new SolidBrush(color))
                    {
                        canvas.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        using (var source = (Icon)Icon.FromHandle(original).Clone())
                            canvas.DrawIcon(source, new Rectangle(0, 0, 30, 30));
                        canvas.FillEllipse(Brushes.Black, 15, 15, 17, 17);
                        canvas.FillEllipse(brush, 17, 17, 13, 13);
                        next = image.GetHicon();
                    }
                }
                if (badge != IntPtr.Zero) Windows.DestroyIcon(badge);
                badge = next;
                icon.Icon = next == IntPtr.Zero ? original : next;
                drawn = state;
                bright = pulse;
            }
            icon.Tip = tooltip;
            if (!Windows.Shell_NotifyIcon(Windows.NimModify, ref icon)) registered = false;
        }

        internal void Notify(string text)
        {
            if (!Ready) return;
            var message = icon;
            message.Flags = 16;
            message.InfoTitle = Program.Caption;
            message.Info = text;
            message.InfoFlags = 1 | 16 | 128; // information, no sound, respect quiet time
            Windows.Shell_NotifyIcon(Windows.NimModify, ref message);
        }

        protected override void WndProc(ref Message message)
        {
            if (taskbarCreated != 0 && (uint)message.Msg == taskbarCreated)
            {
                clickTimer.Stop();
                ignoreRelease = false;
                registered = false;
                EnsureRegistered();
                return;
            }
            switch ((uint)message.Msg)
            {
                case Windows.WmTray:
                    if (message.WParam.ToInt64() == 1)
                    {
                        long eventId = message.LParam.ToInt64();
                        // Explorer sends UP, DBLCLK, UP. Do not briefly flash a panel
                        // or re-open it on the trailing release after restoring all.
                        if (eventId == Windows.WmLeftDown) ignoreRelease = false;
                        else if (eventId == Windows.WmLeftDblClk)
                        {
                            clickTimer.Stop();
                            ignoreRelease = true;
                            DoubleClick();
                        }
                        else if (eventId == Windows.WmLeftUp)
                        {
                            if (ignoreRelease) { ignoreRelease = false; return; }
                            clickPoint = Cursor.Position;
                            clickTimer.Interval = Math.Max(1, SystemInformation.DoubleClickTime);
                            clickTimer.Start();
                        }
                        else if (eventId == 0x405 || eventId == Windows.WmRightUp)
                        {
                            clickTimer.Stop();
                            ignoreRelease = false;
                            if (eventId == Windows.WmRightUp) popup();
                            else if (NotificationClick != null) NotificationClick();
                        }
                    }
                    return;
                case 0x0312: // WM_HOTKEY
                    if (Shortcut && message.WParam.ToInt32() == 73) { clickTimer.Stop(); restore(); }
                    return;
                case 0x0218: // WM_POWERBROADCAST
                    if ((message.WParam.ToInt32() == 18 || message.WParam.ToInt32() == 7) && Resume != null) Resume();
                    break;
                case 0x007e: // WM_DISPLAYCHANGE
                    if (Resume != null) Resume();
                    break;
                case Windows.WmClose:
                    exit();
                    return;
                default: base.WndProc(ref message); return;
            }
        }

        public void Dispose()
        {
            clickTimer.Dispose();
            SetShortcut(false);
            Windows.Shell_NotifyIcon(Windows.NimDelete, ref icon);
            if (badge != IntPtr.Zero) Windows.DestroyIcon(badge);
            DestroyHandle();
        }
    }
}
