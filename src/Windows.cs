using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AgyWindowsTray
{
    [DataContract]
    internal sealed class WindowIdentity
    {
        [DataMember(IsRequired = true)] internal long Handle;
        [DataMember(IsRequired = true)] internal uint Pid;
        [DataMember(IsRequired = true)] internal uint Thread;
        [DataMember(IsRequired = true)] internal long ProcessCreated;
        [DataMember(IsRequired = true)] internal string ImagePath;

        internal IntPtr Hwnd { get { return new IntPtr(Handle); } }

        internal bool Matches(WindowIdentity other)
        {
            return Handle == other.Handle && Pid == other.Pid && Thread == other.Thread &&
                ProcessCreated == other.ProcessCreated && String.Equals(ImagePath, other.ImagePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    [DataContract]
    internal struct WindowPoint
    {
        [DataMember] internal int X;
        [DataMember] internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    [DataContract]
    internal struct WindowRect
    {
        [DataMember] internal int Left;
        [DataMember] internal int Top;
        [DataMember] internal int Right;
        [DataMember] internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    [DataContract]
    internal struct Placement
    {
        internal uint Length;
        internal uint Flags;
        [DataMember(IsRequired = true)] internal uint Show;
        [DataMember] internal WindowPoint MinPosition;
        [DataMember] internal WindowPoint MaxPosition;
        [DataMember(IsRequired = true)] internal WindowRect Normal;

        internal bool IsUsable
        {
            get { return (Show == 1 || Show == 3) && Normal.Right > Normal.Left && Normal.Bottom > Normal.Top; }
        }

        internal static Placement Sized()
        {
            return new Placement { Length = (uint)Marshal.SizeOf(typeof(Placement)) };
        }
    }

    internal sealed class Targets
    {
        private readonly HashSet<string> images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly string PrimaryImagePath;
        private readonly Dictionary<uint, long> otherProcesses = new Dictionary<uint, long>();
        internal static readonly uint Session = (uint)Process.GetCurrentProcess().SessionId;

        internal Targets(string explicitPath)
        {
            if (explicitPath != null)
            {
                explicitPath = LocalPaths.FullPath(explicitPath);
                if (!VerifyExecutable(explicitPath)) throw new ArgumentException("Select a local Antigravity.exe desktop executable.");
                images.Add(explicitPath);
                PrimaryImagePath = explicitPath;
                return;
            }
            foreach (string candidate in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\antigravity\Antigravity.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Antigravity\Antigravity.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Antigravity\Antigravity.exe")
            })
            {
                if (VerifyExecutable(candidate))
                {
                    string full = LocalPaths.FullPath(candidate);
                    if (images.Add(full) && PrimaryImagePath == null) PrimaryImagePath = full;
                }
            }
        }

        internal static bool VerifyExecutable(string path)
        {
            if (!String.Equals(Path.GetFileName(path), "Antigravity.exe", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                path = LocalPaths.FullPath(path);
                LocalPaths.CheckDirectoryChain(Path.GetDirectoryName(path));
                LocalPaths.CheckAttributes(path, false);
                return File.Exists(path) && String.Equals(FileVersionInfo.GetVersionInfo(path).ProductName, "Antigravity",
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        internal bool IsTargetWindow(IntPtr hwnd, out WindowIdentity identity)
        {
            identity = null;
            if (images.Count == 0 || hwnd == IntPtr.Zero || !Windows.IsDesktopWindow(hwnd)) return false;
            if (!Windows.TryReadIdentity(hwnd, out identity) || !images.Contains(identity.ImagePath)) return false;
            if (Windows.GetProp(hwnd, Program.WindowMarker) != IntPtr.Zero) return true;
            var title = new StringBuilder(256);
            return Windows.GetWindowText(hwnd, title, title.Capacity) > 0 &&
                !title.ToString().StartsWith("DevTools", StringComparison.OrdinalIgnoreCase);
        }

        internal List<WindowIdentity> DesktopWindows()
        {
            var found = new List<WindowIdentity>();
            if (images.Count == 0) return found;
            // Cache only negative lookups and never use a cache entry to authorize a hide.
            long now = Stopwatch.GetTimestamp();
            if (otherProcesses.Count > 256) otherProcesses.Clear();
            Windows.EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                if (!Windows.IsWindowVisible(hwnd) || !Windows.IsDesktopWindow(hwnd)) return true;
                uint pid;
                long retry;
                if (Windows.GetWindowThreadProcessId(hwnd, out pid) == 0 ||
                    (otherProcesses.TryGetValue(pid, out retry) && now < retry)) return true;
                WindowIdentity identity;
                if (IsTargetWindow(hwnd, out identity)) found.Add(identity);
                else if (identity != null && !images.Contains(identity.ImagePath))
                    otherProcesses[identity.Pid] = now + 4 * Stopwatch.Frequency;
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }

    internal static class Windows
    {
        internal const uint WmClose = 0x0010, WmNull = 0, WmTray = 0x8001;
        internal const int WmLeftDown = 0x0201, WmLeftUp = 0x0202, WmLeftDblClk = 0x0203, WmRightUp = 0x0205;
        internal const int WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
        internal const uint WmNcHitTest = 0x0084;
        internal const int HtClose = 20, VkF4 = 0x73, LlkhfAltDown = 0x20;
        internal const int WhKeyboardLl = 13, WhMouseLl = 14;
        internal const uint NimAdd = 0, NimModify = 1, NimDelete = 2;
        private const int GwlStyle = -16, GwlExtendedStyle = -20, WsMinimizeBox = 0x20000, WsExToolWindow = 0x80;
        private const uint GwOwner = 4, GaRoot = 2, QueryLimitedInformation = 0x1000, AsyncPlacement = 4;
        internal delegate bool EnumWindow(IntPtr hwnd, IntPtr data);
        internal delegate IntPtr HookProc(int code, IntPtr wparam, IntPtr lparam);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            internal int X;
            internal int Y;
        }

        internal static bool IsDesktopWindow(IntPtr hwnd)
        {
            if (GetAncestor(hwnd, GaRoot) != hwnd || GetWindow(hwnd, GwOwner) != IntPtr.Zero) return false;
            if ((GetWindowLong(hwnd, GwlStyle) & WsMinimizeBox) == 0 ||
                (GetWindowLong(hwnd, GwlExtendedStyle) & WsExToolWindow) != 0) return false;
            var name = new StringBuilder(45);
            return GetClassName(hwnd, name, name.Capacity) > 0 && name.ToString() == "Chrome_WidgetWin_1";
        }

        internal static bool IsCloseButton(IntPtr hwnd, Point point)
        {
            int xy = (point.X & 0xffff) | (point.Y << 16);
            IntPtr hit;
            return SendMessageTimeout(hwnd, WmNcHitTest, IntPtr.Zero, new IntPtr(xy), 2, 20, out hit) != IntPtr.Zero &&
                hit.ToInt32() == HtClose;
        }

        internal static bool TryReadIdentity(IntPtr hwnd, out WindowIdentity identity)
        {
            identity = null;
            uint pid, session;
            uint thread = GetWindowThreadProcessId(hwnd, out pid);
            if (thread == 0 || pid == 0 || !ProcessIdToSessionId(pid, out session) || session != Targets.Session) return false;
            using (var process = OpenProcess(QueryLimitedInformation, false, pid))
            {
                uint length = 512;
                long created, exited, kernel, user;
                var path = new StringBuilder((int)length);
                if (process.IsInvalid || !GetProcessTimes(process, out created, out exited, out kernel, out user) ||
                    exited != 0) return false;
                if (!QueryFullProcessImageName(process, 0, path, ref length))
                {
                    if (Marshal.GetLastWin32Error() != 122) return false;
                    length = 32768;
                    path = new StringBuilder((int)length);
                    if (!QueryFullProcessImageName(process, 0, path, ref length)) return false;
                }
                uint confirmed;
                if (GetWindowThreadProcessId(hwnd, out confirmed) != thread || confirmed != pid) return false;
                identity = new WindowIdentity { Handle = hwnd.ToInt64(), Pid = pid, Thread = thread, ProcessCreated = created, ImagePath = path.ToString() };
                return true;
            }
        }

        internal static string Title(IntPtr hwnd)
        {
            var title = new StringBuilder(512);
            return GetWindowText(hwnd, title, title.Capacity) > 0 ? title.ToString() : "";
        }

        internal static bool Responds(IntPtr hwnd)
        {
            IntPtr ignored;
            return SendMessageTimeout(hwnd, WmNull, IntPtr.Zero, IntPtr.Zero, 2, 20, out ignored) != IntPtr.Zero;
        }

        internal static bool Same(WindowIdentity expected)
        {
            WindowIdentity actual;
            return TryReadIdentity(expected.Hwnd, out actual) && expected.Matches(actual);
        }

        internal static void Activate(WindowIdentity target)
        {
            if (!Same(target) || !IsWindowVisible(target.Hwnd)) return;
            if (IsIconic(target.Hwnd)) ShowWindowAsync(target.Hwnd, 9);
            SetForegroundWindow(target.Hwnd);
        }

        internal static bool QueueRestore(IntPtr hwnd, Placement placement)
        {
            placement.Length = (uint)Marshal.SizeOf(typeof(Placement));
            placement.Flags = AsyncPlacement;
            // Only intervene if the old monitor is gone. Preserve negative coordinates on live monitors.
            if (MonitorFromRect(ref placement.Normal, 0) == IntPtr.Zero)
            {
                WindowRect work;
                if (SystemParametersInfo(48, 0, out work, 0))
                {
                    int width = (int)Math.Min((long)placement.Normal.Right - placement.Normal.Left, work.Right - work.Left);
                    int height = (int)Math.Min((long)placement.Normal.Bottom - placement.Normal.Top, work.Bottom - work.Top);
                    int left = (work.Right - work.Left - width) / 2;
                    int top = (work.Bottom - work.Top - height) / 2;
                    placement.Normal = new WindowRect { Left = left, Top = top, Right = left + width, Bottom = top + height };
                }
            }
            return SetWindowPlacement(hwnd, ref placement);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct NotifyData
        {
            internal uint Size;
            internal IntPtr Window;
            internal uint Id, Flags, Message;
            internal IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
            internal uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
            internal uint TimeOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
            internal uint InfoFlags;
            internal Guid IconGuid;
            internal IntPtr BalloonIcon;
        }

        internal delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
            WinEventProc callback, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] internal static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref WindowRect rect, uint flags);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint param, out WindowRect rect, uint update);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr window, StringBuilder title, int size);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr window, int show);
        [DllImport("user32.dll")] internal static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
        [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr window, ref Placement placement);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool SetProp(IntPtr window, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr window, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr RemoveProp(IntPtr window, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr FindWindow(string className, string caption);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string message);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr SendMessageTimeout(IntPtr window, uint message,
            IntPtr wparam, IntPtr lparam, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] internal static extern IntPtr SetWindowsHookEx(int type, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] internal static extern bool Shell_NotifyIcon(uint message, ref NotifyData data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
        [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
            out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process,
            uint flags, StringBuilder path, ref uint length);
        [DllImport("kernel32.dll")] internal static extern bool AttachConsole(uint process);
    }
}
