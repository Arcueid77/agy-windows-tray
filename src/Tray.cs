using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class Tray : ApplicationContext
    {
        private readonly Targets targets;
        private readonly MinimizeMonitor monitor;
        private readonly Recovery recovery;
        private readonly SettingsStore settings;
        private SettingsFile options;
        private readonly EventWaitHandle stop;
        private readonly Control dispatcher = new Control();
        private readonly RegisteredWaitHandle hideWait;
        private readonly TrayWindow window;
        private readonly WindowEvents events = new WindowEvents();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 125 };
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly Icon appIcon;
        private readonly Stopwatch time = Stopwatch.StartNew();
        private readonly bool forceLight;
        private readonly Bridge bridge;
        private readonly PageMap pages = new PageMap();
        private InputHooks hooks;
        private List<WindowIdentity> visible = new List<WindowIdentity>();
        private WindowIdentity activate, notification, recent;
        private long nextCapture, nextScan, nextIcon, followUp, focusDeadline;
        private bool startup, quitting, pulse, restart, bridgeActive;
        private readonly Dictionary<int, PendingClose> closing = new Dictionary<int, PendingClose>();

        private sealed class PendingClose
        {
            internal WindowIdentity Window;
            internal int Sequence;
            internal long Deadline;
        }
        internal bool Restart { get { return restart; } }
        private bool Light { get { return forceLight || options.Lightweight; } }
        private static string T(string en, string zh) { return Program.Text(en, zh); }

        internal Tray(Targets targets, MinimizeMonitor monitor, Recovery recovery, SettingsStore settings,
            SettingsFile preferences, EventWaitHandle stop, EventWaitHandle hide, bool useBridge, bool lightweight)
        {
            this.targets = targets;
            this.monitor = monitor;
            this.recovery = recovery;
            this.settings = settings;
            this.stop = stop;
            options = preferences;
            forceLight = lightweight;
            startup = options.HideAtStartup && !recovery.HasEntries;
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

            var unused = dispatcher.Handle;
            window = new TrayWindow(appIcon != null ? appIcon.Handle : SystemIcons.Application.Handle, Restore, Popup, ExitThread);
            window.SingleClick = OnSingleClick;
            window.DoubleClick = delegate { DismissPanel(); RestoreWindows(null); };
            window.NotificationClick = delegate { if (notification != null) SelectWindow(notification); };
            window.Resume = delegate { events.Dirty = true; Resume(); };
            recovery.RequestRestore(null);
            if (useBridge) bridge = new Bridge(report => Post(delegate { OnReport(report); }));
            if (hide != null)
                hideWait = ThreadPool.RegisterWaitForSingleObject(hide, delegate { Post(HideForeground); }, null, -1, false);
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        private void Post(Action callback)
        {
            try { dispatcher.BeginInvoke(new Action(delegate { if (!quitting) callback(); })); }
            catch (InvalidOperationException) { }
        }

        private void SetBridge(bool enabled)
        {
            if (bridge == null) return;
            bridgeActive = enabled;
            if (!enabled) { pages.Clear(); closing.Clear(); notification = null; }
            bridge.Send(enabled ? "on" : "off");
        }

        private void Resume()
        {
            DismissPanel();
            RemoveHooks();
            pages.Clear();
            if (bridgeActive) bridge.Send("reconnect");
            nextScan = 0;
        }

        private void Tick()
        {
            if (quitting) return;
            if (stop.WaitOne(0)) { ExitThread(); return; }
            long now = time.ElapsedMilliseconds;
            if (!window.EnsureRegistered())
            {
                DismissPanel();
                if (bridgeActive) SetBridge(false);
                RemoveHooks();
                monitor.Reset();
                if (recovery.HasEntries && now >= nextScan)
                {
                    recovery.RequestRestore(null);
                    recovery.ReleaseStaleOrShown();
                    nextScan = now + 1000;
                }
                return;
            }
            if (window.RegistrationChanged)
            {
                DismissPanel();
                window.RegistrationChanged = false;
                monitor.Reset();
                ApplyOptions();
                if (settings.LoadFailed) window.Notify(T("Settings unavailable. Using defaults.", "未能读取设置，已使用默认值。"));
            }
            if (events.Dirty || now >= nextScan || now < followUp)
            {
                events.Dirty = false;
                Scan();
                nextScan = now + (events.Available ? 2000 : 400);
            }
            else if (monitor.HideOnMinimize && visible.Count > 0 && now >= nextCapture)
            {
                // Sample placement on cached handles without a desktop-wide enumeration.
                monitor.Poll(() => window.Ready, visible.Where(w => Windows.IsWindowVisible(w.Hwnd) && Automatic(w)));
                nextCapture = now + 400;
            }
            CheckCloses(now);
            if (activate != null)
            {
                if (Windows.IsWindowVisible(activate.Hwnd) && !Windows.IsIconic(activate.Hwnd))
                {
                    Windows.Activate(activate);
                    activate = null;
                }
                else if (now > focusDeadline) activate = null;
            }
            if (now >= nextIcon)
            {
                pages.Expire();
                UpdateIcon();
                RefreshPanel();
                nextIcon = now + 1000;
            }
        }

        private void Scan()
        {
            visible = targets.DesktopWindows();
            var foreground = Windows.GetForegroundWindow();
            var active = visible.FirstOrDefault(w => w.Hwnd == foreground);
            if (active != null) recent = active;
            monitor.Poll(() => window.Ready, visible.Where(Automatic));
            if (startup && visible.Count > 0 && (Light || !options.OnlyWhenBusy || pages.Count > 0))
            {
                startup = false;
                foreach (var item in visible.Where(w => !Windows.IsIconic(w.Hwnd) && Automatic(w))) Hide(item);
            }
            RefreshHooks();
        }

        private bool Automatic(WindowIdentity item)
        {
            if (Light || !options.OnlyWhenBusy) return true;
            var page = pages.For(item);
            return page != null && page.Report.busy;
        }

        private void RemoveHooks()
        {
            if (hooks != null) { hooks.Dispose(); hooks = null; }
        }

        private void RefreshHooks()
        {
            if (quitting || Light || visible.Count == 0 || !window.Ready || (!options.HideOnClose && !options.HideOnAltF4))
            {
                RemoveHooks();
                return;
            }
            if (hooks == null)
                hooks = new InputHooks(options.HideOnClose, options.HideOnAltF4,
                    item => Post(delegate { if (!Light && Automatic(item)) Hide(item); }));
            hooks.Observe(visible.Where(Automatic));
        }

        private void ApplyOptions()
        {
            RemoveHooks();
            if (!window.SetShortcut(options.Hotkey))
                window.Notify(T("Ctrl+Alt+A is already in use.", "Ctrl+Alt+A 已被占用。"));
            SetBridge(!Light && window.Ready);
            if (bridgeActive && !options.HideOnClose) bridge.Send("disarm");
            monitor.Reset();
            events.Dirty = true;
            followUp = time.ElapsedMilliseconds + 500;
        }

        private void HideForeground()
        {
            var candidates = targets.DesktopWindows();
            var front = Windows.GetForegroundWindow();
            var item = candidates.FirstOrDefault(w => w.Hwnd == front);
            if (item == null && candidates.Count == 1) item = candidates[0];
            if (item != null) Hide(item);
        }

        private bool Hide(WindowIdentity item)
        {
            WindowIdentity actual;
            if (quitting || !window.Ready || !targets.IsTargetWindow(item.Hwnd, out actual) ||
                !item.Matches(actual) || !Windows.IsWindowVisible(item.Hwnd)) return false;
            var placement = MinimizeMonitor.CaptureNormalPlacement(item.Hwnd);
            if (!recovery.Hide(item, placement, () => window.Ready, false)) return false;
            followUp = time.ElapsedMilliseconds + 600;
            nextIcon = 0;
            return true;
        }

        private void Restore()
        {
            DismissPanel();
            RestoreWindows(options.RestoreRecent ? recovery.Hidden.LastOrDefault() : null);
        }

        private void SelectWindow(WindowIdentity item)
        {
            if (!Windows.Same(item)) return;
            if (recovery.Owns(item)) RestoreWindows(item);
            else if (Windows.IsWindowVisible(item.Hwnd)) Windows.Activate(item);
        }

        private void RestoreWindows(WindowIdentity selected)
        {
            var chosen = recovery.RequestRestore(selected);
            if (chosen != null)
            {
                activate = chosen;
                focusDeadline = time.ElapsedMilliseconds + 2200;
            }
            else if (selected == null && !recovery.HasEntries)
            {
                var candidates = targets.DesktopWindows();
                var first = candidates.FirstOrDefault(w => recent != null && recent.Matches(w)) ?? candidates.FirstOrDefault();
                if (first != null) Windows.Activate(first);
            }
            monitor.Reset();
            followUp = time.ElapsedMilliseconds + 650;
            nextIcon = 0;
        }

        private void QuitAntigravity()
        {
            RemoveHooks();
            SetBridge(false);
            if (!recovery.RestoreAll(false))
            {
                ApplyOptions();
                window.Notify(T("Could not restore every window. Quit cancelled.", "仍有窗口待恢复，已取消退出。"));
                return;
            }
            foreach (var item in targets.DesktopWindows())
                if (Windows.Same(item)) Windows.PostMessage(item.Hwnd, Windows.WmClose, IntPtr.Zero, IntPtr.Zero);
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            quitting = true;
            timer.Stop();
            RemoveHooks();
            SetBridge(false);
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                quitting = true;
                if (hideWait != null) hideWait.Unregister(null);
                RemoveHooks();
                events.Dispose();
                if (bridge != null) bridge.Dispose();
                timer.Dispose();
                if (panel != null) panel.Dispose();
                menu.Dispose();
                window.Dispose();
                if (appIcon != null) appIcon.Dispose();
                dispatcher.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
