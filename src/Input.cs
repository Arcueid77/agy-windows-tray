using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    // Hooks run on a dedicated message pump. No filesystem IO, process opens,
    // or desktop enumeration on the keyboard / mouse path.
    internal sealed class InputHooks : IDisposable
    {
        private readonly Action<WindowIdentity> dispatch;
        private readonly Thread thread;
        private readonly ManualResetEvent started = new ManualResetEvent(false);
        private Control control;
        private readonly Windows.HookProc mouseProc, keyProc;
        private IntPtr mouseHook, keyHook;
        private WindowIdentity pressed;
        private bool intercepted;
        private volatile bool stopping;
        private volatile Dictionary<IntPtr, WindowIdentity> snapshot = new Dictionary<IntPtr, WindowIdentity>();
        internal readonly bool Mouse, Keyboard;
        internal bool Healthy { get { return (!Mouse || mouseHook != IntPtr.Zero) && (!Keyboard || keyHook != IntPtr.Zero); } }

        internal InputHooks(bool mouse, bool keyboard, Action<WindowIdentity> hide)
        {
            Mouse = mouse;
            Keyboard = keyboard;
            dispatch = hide;
            mouseProc = OnMouse;
            keyProc = OnKey;
            thread = new Thread(Run) { IsBackground = true, Name = "Tray input" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            started.WaitOne();
        }

        internal void Observe(IEnumerable<WindowIdentity> windows)
        {
            var next = new Dictionary<IntPtr, WindowIdentity>();
            foreach (var window in windows) next[window.Hwnd] = window;
            snapshot = next;
        }

        private void Run()
        {
            try
            {
                Windows.SetThreadDpiAwarenessContext(new IntPtr(-4));
                using (control = new Control())
                {
                    var unused = control.Handle;
                    IntPtr module = Windows.GetModuleHandle(null);
                    if (Mouse) mouseHook = Windows.SetWindowsHookEx(Windows.WhMouseLl, mouseProc, module, 0);
                    if (Keyboard) keyHook = Windows.SetWindowsHookEx(Windows.WhKeyboardLl, keyProc, module, 0);
                    started.Set();
                    Application.Run();
                }
            }
            finally
            {
                if (mouseHook != IntPtr.Zero) Windows.UnhookWindowsHookEx(mouseHook);
                if (keyHook != IntPtr.Zero) Windows.UnhookWindowsHookEx(keyHook);
                started.Set();
            }
        }

        private bool Eligible(IntPtr hwnd, out WindowIdentity window)
        {
            uint pid;
            return snapshot.TryGetValue(hwnd, out window) &&
                Windows.GetWindowThreadProcessId(hwnd, out pid) == window.Thread && pid == window.Pid &&
                Windows.IsWindowVisible(hwnd) && Windows.IsWindowEnabled(hwnd);
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && !stopping && Marshal.ReadInt32(data) == Windows.VkF4)
            {
                int msg = message.ToInt32();
                if (intercepted)
                {
                    if (msg == Windows.WmKeyUp || msg == Windows.WmSysKeyUp) intercepted = false;
                    return new IntPtr(1);
                }
                WindowIdentity target;
                if ((msg == Windows.WmKeyDown || msg == Windows.WmSysKeyDown) &&
                    (Marshal.ReadInt32(data, 8) & Windows.LlkhfAltDown) != 0 &&
                    Eligible(Windows.GetForegroundWindow(), out target))
                {
                    intercepted = true;
                    dispatch(target);
                    return new IntPtr(1);
                }
            }
            return Windows.CallNextHookEx(keyHook, code, message, data);
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            int msg = message.ToInt32();
            if (code >= 0 && !stopping && (msg == Windows.WmLeftDown || (msg == Windows.WmLeftUp && pressed != null)))
            {
                var pt = (Windows.Point)Marshal.PtrToStructure(data, typeof(Windows.Point));
                IntPtr root = Windows.GetAncestor(Windows.WindowFromPoint(pt), 2);
                WindowIdentity target, previous = pressed;
                pressed = null;
                if (Eligible(root, out target) && Windows.IsCloseButton(root, pt))
                {
                    if (msg == Windows.WmLeftDown) pressed = target;
                    else if (previous != null && previous.Matches(target)) dispatch(target);
                    return new IntPtr(1);
                }
                if (previous != null && msg == Windows.WmLeftUp) return new IntPtr(1);
            }
            return Windows.CallNextHookEx(mouseHook, code, message, data);
        }

        public void Dispose()
        {
            stopping = true;
            if (control != null && control.IsHandleCreated)
            {
                try { control.BeginInvoke(new Action(Application.ExitThread)); }
                catch (InvalidOperationException) { }
            }
            if (thread.Join(1000)) started.Dispose();
        }
    }

    internal sealed class WindowEvents : IDisposable
    {
        private readonly Windows.WinEventProc callback;
        private readonly List<IntPtr> hooks = new List<IntPtr>();
        internal bool Dirty = true;
        internal bool Available { get { return hooks.Count == 4; } }
        internal WindowEvents()
        {
            callback = Changed;
            Watch(0x800b, 0x800b);   // location / maximize changes
            Watch(3, 3);             // foreground
            Watch(0x16, 0x17);       // minimize start/end
            Watch(0x8001, 0x8003);   // destroy, show, hide
        }
        private void Watch(uint first, uint last)
        {
            var handle = Windows.SetWinEventHook(first, last, IntPtr.Zero, callback, 0, 0, 2);
            if (handle != IntPtr.Zero) hooks.Add(handle);
        }
        private void Changed(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (obj == 0 && child == 0 && hwnd != IntPtr.Zero &&
                (type <= 0x17 || Windows.IsDesktopWindow(hwnd))) Dirty = true;
        }
        public void Dispose()
        {
            foreach (var hook in hooks) Windows.UnhookWinEvent(hook);
        }
    }
}
