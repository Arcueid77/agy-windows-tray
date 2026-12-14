using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed class Tray : ApplicationContext
    {
        private readonly Targets targets;
        private readonly MinimizeMonitor monitor;
        private readonly Recovery recovery;
        private readonly SettingsStore settings;
        private readonly EventWaitHandle stop;
        private readonly Control dispatcher = new Control();
        private readonly RegisteredWaitHandle hideWait;
        private readonly TrayWindow window;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 250 };
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly Icon appIcon;
        private readonly Windows.HookProc mouseProc;
        private readonly Windows.HookProc keyProc;
        private IntPtr mouseHook, keyHook, pressedClose;
        private bool interceptedF4, quitting;

        internal Tray(Targets targets, MinimizeMonitor monitor, Recovery recovery, SettingsStore settings, EventWaitHandle stop, EventWaitHandle hide)
        {
            this.targets = targets;
            this.monitor = monitor;
            this.recovery = recovery;
            this.settings = settings;
            this.stop = stop;

            if (!String.IsNullOrEmpty(targets.PrimaryImagePath))
            {
                try
                {
                    using (var extracted = Icon.ExtractAssociatedIcon(targets.PrimaryImagePath))
                    {
                        if (extracted != null) appIcon = new Icon(extracted, SystemInformation.SmallIconSize);
                    }
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }

            var open = new ToolStripMenuItem(Program.Text("Open Antigravity", "打开 Antigravity"));
            open.Click += delegate { Restore(); };
            var hideOnMinimizeItem = new ToolStripMenuItem(Program.Text("Hide to tray on minimize", "最小化时隐藏到托盘"))
            {
                CheckOnClick = true,
                Checked = monitor.HideOnMinimize
            };
            hideOnMinimizeItem.Click += delegate {
                bool enabled = hideOnMinimizeItem.Checked;
                monitor.SetHideOnMinimize(enabled);
                try { this.settings.Save(enabled); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
            var exitHelper = new ToolStripMenuItem(Program.Text("Exit tray helper", "退出托盘助手"));
            exitHelper.Click += delegate { ExitThread(); };
            var quitApp = new ToolStripMenuItem(Program.Text("Quit Antigravity", "退出 Antigravity"));
            quitApp.Click += delegate { QuitAntigravity(); };
            menu.Items.AddRange(new ToolStripItem[] {
                open,
                new ToolStripSeparator(),
                hideOnMinimizeItem,
                new ToolStripSeparator(),
                exitHelper,
                quitApp
            });

            var unused = dispatcher.Handle;
            mouseProc = OnMouse;
            keyProc = OnKey;
            window = new TrayWindow(appIcon != null ? appIcon.Handle : SystemIcons.Application.Handle, Restore, Popup, ExitThread);
            recovery.RestoreAll(false, targets.DesktopWindows());
            EnsureHooks();
            if (hide != null)
                hideWait = ThreadPool.RegisterWaitForSingleObject(hide, delegate { BeginHideForeground(); }, null, -1, false);
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        private void Tick()
        {
            if (stop.WaitOne(0)) { ExitThread(); return; }
            bool wasReady = window.Ready;
            if (window.EnsureRegistered())
            {
                if (!wasReady || window.RegistrationChanged)
                {
                    monitor.Reset();
                    window.RegistrationChanged = false;
                }
                EnsureHooks();
                monitor.Poll(delegate { return window.Ready; });
            }
            else
            {
                monitor.Reset();
                RemoveHooks();
                if (recovery.HasEntries) recovery.RestoreAll(false, targets.DesktopWindows());
            }
        }

        private void Restore()
        {
            recovery.RestoreAll(true, targets.DesktopWindows());
            monitor.Reset();
        }

        private void QuitAntigravity()
        {
            if (quitting) return;
            quitting = true;
            RemoveHooks();
            recovery.RestoreAll(false, targets.DesktopWindows());
            foreach (WindowIdentity desktop in targets.DesktopWindows())
                Windows.PostMessage(desktop.Hwnd, Windows.WmClose, IntPtr.Zero, IntPtr.Zero);
            ExitThread();
        }

        private void Popup()
        {
            Windows.SetForegroundWindow(window.Handle);
            menu.Show(Cursor.Position);
            Windows.PostMessage(window.Handle, Windows.WmNull, IntPtr.Zero, IntPtr.Zero);
        }

        private void EnsureHooks()
        {
            if (quitting || !window.Ready) return;
            IntPtr module = Windows.GetModuleHandle(null);
            if (mouseHook == IntPtr.Zero) mouseHook = Windows.SetWindowsHookEx(Windows.WhMouseLl, mouseProc, module, 0);
            if (keyHook == IntPtr.Zero) keyHook = Windows.SetWindowsHookEx(Windows.WhKeyboardLl, keyProc, module, 0);
        }

        private void RemoveHooks()
        {
            if (mouseHook != IntPtr.Zero) Windows.UnhookWindowsHookEx(mouseHook);
            if (keyHook != IntPtr.Zero) Windows.UnhookWindowsHookEx(keyHook);
            mouseHook = IntPtr.Zero;
            keyHook = IntPtr.Zero;
            pressedClose = IntPtr.Zero;
            interceptedF4 = false;
        }

        private void BeginHideForeground()
        {
            if (quitting || !dispatcher.IsHandleCreated) return;
            try
            {
                dispatcher.BeginInvoke(new Action(delegate {
                    if (quitting || !window.Ready) return;
                    WindowIdentity identity;
                    IntPtr hwnd = Windows.GetForegroundWindow();
                    if (!targets.IsTargetWindow(hwnd, out identity))
                    {
                        var visible = targets.DesktopWindows();
                        if (visible.Count != 1) return;
                        hwnd = visible[0].Hwnd;
                        identity = visible[0];
                    }
                    Placement normal = MinimizeMonitor.CaptureNormalPlacement(hwnd);
                    if (normal.IsUsable) recovery.Hide(identity, normal, delegate { return window.Ready; }, false);
                }));
            }
            catch (InvalidOperationException) { }
        }

        private void BeginHideActive(IntPtr hwnd)
        {
            if (quitting || hwnd == IntPtr.Zero || !dispatcher.IsHandleCreated) return;
            try
            {
                dispatcher.BeginInvoke(new Action(delegate {
                    if (quitting || !window.Ready) return;
                    WindowIdentity identity;
                    if (!targets.IsTargetWindow(hwnd, out identity)) return;
                    Placement normal = MinimizeMonitor.CaptureNormalPlacement(hwnd);
                    if (normal.IsUsable) recovery.Hide(identity, normal, delegate { return window.Ready; }, false);
                }));
            }
            catch (InvalidOperationException) { }
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && !quitting && window.Ready && Marshal.ReadInt32(data) == Windows.VkF4)
            {
                int msg = message.ToInt32();
                if (interceptedF4)
                {
                    if (msg == Windows.WmKeyUp || msg == Windows.WmSysKeyUp) interceptedF4 = false;
                    return new IntPtr(1);
                }
                WindowIdentity identity;
                IntPtr foreground = Windows.GetForegroundWindow();
                if ((msg == Windows.WmKeyDown || msg == Windows.WmSysKeyDown) &&
                    (Marshal.ReadInt32(data, 8) & Windows.LlkhfAltDown) != 0 &&
                    Windows.IsWindowEnabled(foreground) && targets.IsTargetWindow(foreground, out identity))
                {
                    interceptedF4 = true;
                    BeginHideActive(foreground);
                    return new IntPtr(1);
                }
            }
            return Windows.CallNextHookEx(keyHook, code, message, data);
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            int msg = message.ToInt32();
            if (code >= 0 && !quitting && window.Ready && (msg == Windows.WmLeftDown || msg == Windows.WmLeftUp))
            {
                var point = (Windows.Point)Marshal.PtrToStructure(data, typeof(Windows.Point));
                IntPtr hwnd = Windows.GetAncestor(Windows.WindowFromPoint(point), 2);
                IntPtr previous = pressedClose;
                pressedClose = IntPtr.Zero;
                WindowIdentity identity;
                if (msg == Windows.WmLeftDown && hwnd != IntPtr.Zero && Windows.IsWindowEnabled(hwnd) &&
                    targets.IsTargetWindow(hwnd, out identity) && Windows.IsCloseButton(hwnd, point))
                {
                    pressedClose = hwnd;
                    return new IntPtr(1);
                }
                if (msg == Windows.WmLeftUp && previous != IntPtr.Zero)
                {
                    if (previous == hwnd && Windows.IsCloseButton(hwnd, point)) BeginHideActive(hwnd);
                    return new IntPtr(1);
                }
            }
            return Windows.CallNextHookEx(mouseHook, code, message, data);
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            RemoveHooks();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (hideWait != null) hideWait.Unregister(null);
                RemoveHooks();
                timer.Dispose();
                menu.Dispose();
                window.Dispose();
                if (appIcon != null) appIcon.Dispose();
                dispatcher.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class TrayWindow : NativeWindow, IDisposable
        {
            private const uint NotificationFlags = 1 | 2 | 4; // message, icon, tooltip
            private readonly uint taskbarCreated = Windows.RegisterWindowMessage("TaskbarCreated");
            private readonly Action restore, popup, exit;
            private Windows.NotifyData icon;
            private IntPtr shell;
            private uint shellPid;
            private bool registered;
            internal bool RegistrationChanged;

            internal TrayWindow(IntPtr iconHandle, Action restore, Action popup, Action exit)
            {
                this.restore = restore;
                this.popup = popup;
                this.exit = exit;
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
                registered = Windows.Shell_NotifyIcon(Windows.NimAdd, ref icon);
                if (registered) RegistrationChanged = true;
                return Ready;
            }

            protected override void WndProc(ref Message message)
            {
                if (taskbarCreated != 0 && (uint)message.Msg == taskbarCreated)
                {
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
                            if (eventId == Windows.WmLeftUp || eventId == Windows.WmLeftDblClk) restore();
                            if (eventId == Windows.WmRightUp) popup();
                        }
                        return;
                    case Windows.WmClose:
                        exit();
                        return;
                    default: base.WndProc(ref message); return;
                }
            }

            public void Dispose()
            {
                Windows.Shell_NotifyIcon(Windows.NimDelete, ref icon);
                DestroyHandle();
            }
        }
    }
}
