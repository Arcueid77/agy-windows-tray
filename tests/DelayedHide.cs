// Reuses the test window definition from tests/Fixture.cs, MIT (see LICENSE).
// No Explorer, keyboard/mouse hooks, Sidecar, or real Antigravity process.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal static class DelayedHide
    {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
        [DllImport("user32.dll", SetLastError=true)]
        private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);

        private static IntPtr testDesktop;
        private static readonly ManualResetEvent ready = new ManualResetEvent(false);
        private static readonly ManualResetEvent pump = new ManualResetEvent(false);
        private static volatile bool stop;
        private static Exception failure;
        private static int count, failed;

        private static string previewDirectory;
        private static string previewCulture;

        public static int Main(string[] args)
        {
            if (args.Length > 0) previewDirectory = args[0];
            if (args.Length > 1) previewCulture = args[1];
            // No permission to switch the visible desktop. Only test threads use this desktop.
            testDesktop = CreateDesktop("TrayTest" + Guid.NewGuid().ToString("N"),
                IntPtr.Zero, IntPtr.Zero, 0, 0x00c3, IntPtr.Zero);
            if (testDesktop == IntPtr.Zero)
            {
                Console.Error.WriteLine(new Win32Exception(Marshal.GetLastWin32Error()));
                return 2;
            }
            try
            {
                var runner = new Thread(Run) { IsBackground = true };
                runner.Start();
                if (!runner.Join(35000)) { Console.Error.WriteLine("Test timeout"); return 2; }
                if (failure != null) { Console.Error.WriteLine(failure); return 2; }
                Console.WriteLine("{0} of {1} cases failed", failed, count);
                return failed == 0 ? 0 : 1;
            }
            finally { CloseDesktop(testDesktop); }
        }

        private static void BindDesktop()
        {
            if (!SetThreadDesktop(testDesktop)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        private static void Run()
        {
            try
            {
                BindDesktop();
                if (!String.IsNullOrEmpty(previewCulture))
                    Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(previewCulture);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) {
                    Console.Error.WriteLine(e.Exception.GetType().FullName);
                    Console.Error.WriteLine(e.Exception.Message);
                    Console.Error.WriteLine(e.Exception.StackTrace);
                    Environment.Exit(3);
                };
                Application.EnableVisualStyles();
                Console.WriteLine("Rendering native panel on isolated desktop");
                PanelTests.Run(previewDirectory);
                CheckPreferences();
                CheckCaptionMapping();
                foreach (int delay in new[] { 100, 1300, 1300 })
                {
                    ready.Reset();
                    pump.Reset();
                    stop = false;
                    var worker = new Thread(RunFixture) { IsBackground = true };
                    worker.Start();
                    try
                    {
                        if (!ready.WaitOne(4000)) throw new TimeoutException("Fixture startup");
                        if (failure != null) return;
                        CheckDelay(delay);
                    }
                    finally
                    {
                        stop = true;
                        pump.Set();
                        if (!worker.Join(5000)) throw new TimeoutException("Fixture exit");
                    }
                    if (failure != null) return;
                }
            }
            catch (Exception ex) { failure = ex; }
        }

        private static void CheckPreferences()
        {
            var home = Path.GetDirectoryName(typeof(DelayedHide).Assembly.Location);
            var store = new SettingsStore(home);
            var defaults = store.Load();
            if (!defaults.HideOnClose || !defaults.HideOnAltF4 || !defaults.HideOnMinimize || defaults.Lightweight || defaults.ClickPanel)
                throw new Exception("Incorrect defaults");
            defaults.HideOnClose = false;
            defaults.Quiet = defaults.Lightweight = defaults.ClickPanel = true;
            store.Save(defaults);
            var saved = store.Load();
            if (saved.HideOnClose || !saved.Quiet || !saved.Lightweight || !saved.ClickPanel) throw new Exception("Settings round trip");
            var file = Path.Combine(home, ".gemini", "antigravity", "plugin_data", Program.PluginId, "settings.json");
            File.WriteAllText(file, "{\"SchemaVersion\":1,\"HideOnMinimize\":false}");
            var migrated = store.Load();
            if (migrated.ClickPanel || migrated.HideOnMinimize || !migrated.HideOnClose || !migrated.HideOnAltF4) throw new Exception("Settings v1");
            File.WriteAllText(file, "{");
            if (!store.Load().HideOnMinimize || !store.LoadFailed) throw new Exception("Corrupt settings");
            File.Delete(file);
            var running = new Report { state = "running" };
            if (Tray.Transition(running, running) != null || Tray.Transition(running, new Report { state = "waiting" }) == null ||
                Tray.Transition(running, new Report { state = "unknown" }) != null) throw new Exception("Notification transitions");
            Console.WriteLine("PASS settings migration, corruption fallback and transitions");
        }

        private static void CheckCaptionMapping()
        {
            const string full = "检查本地插件更新 - workspace - Antigravity";
            const string shortTitle = "(1) 检查本地插件更新 - workspace ...";
            if (!PageMap.TitlesMatch(full, "(1) " + full) ||
                !PageMap.TitlesMatch(shortTitle, full) ||
                !PageMap.TitlesMatch("检查本地插件更新 - workspace - An...", full) ||
                !PageMap.TitlesMatch("检查本地插件更新 - workspace - An…", full))
                throw new Exception("Close recheck rejected a matching window");
            if (PageMap.TitlesMatch("", "") || PageMap.TitlesMatch(null, full) ||
                PageMap.TitlesMatch("(1) ...", full) || PageMap.TitlesMatch("检查本地...", full) ||
                PageMap.TitlesMatch("检查本地插件更新", full) || PageMap.TitlesMatch(full, shortTitle) ||
                PageMap.TitlesMatch("检查本地插件更新 - other...", full) ||
                PageMap.TitlesMatch(shortTitle, "检查本地插件更新 - workspace") ||
                PageMap.TitlesMatch("Workspace...", "workspace - Antigravity"))
                throw new Exception("Close recheck accepted an unrelated or incomplete title");
            // These windows belong to this thread on the private test desktop.
            var first = CreateWindowEx(0, "STATIC", shortTitle, 0, 0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var second = CreateWindowEx(0, "STATIC", full, 0, 0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            try
            {
                WindowIdentity a, b;
                if (!Windows.TryReadIdentity(first, out a) || !Windows.TryReadIdentity(second, out b))
                    throw new Exception("Caption fixture setup");
                var pages = new PageMap();
                var report = new Report { id = 1, title = "(2) " + full };
                var page = pages.Update(report, new[] { a });
                if (page == null || !page.Window.Matches(a)) throw new Exception("Truncated caption was not armed");
                long baseline = page.StateSince;
                Thread.Sleep(2);
                if (pages.Update(report, new[] { a }).StateSince != baseline) throw new Exception("Poll reset the state clock");
                var busy = pages.Update(new Report { id = 1, title = full, state = "running" }, new[] { a });
                if (busy.StateSince <= baseline) throw new Exception("Activity must reset the state clock");
                if (!pages.Update(new Report { id = 1, title = full, state = "idle" }, new[] { a }).JustFinished)
                    throw new Exception("Running to idle did not record the end of activity");
                var changed = pages.Update(new Report { id = 1, title = full, state = "idle", changed = true }, new[] { a });
                if (changed.JustFinished || changed.StateSince != changed.Updated)
                    throw new Exception("Navigation carried over duration or completion");
                if (pages.Update(new Report { id = 2, title = full }, new[] { a }) != null)
                    throw new Exception("A second page stole an owned window");
                page = pages.Update(report, new[] { b, a });
                if (page == null || !page.Window.Matches(a)) throw new Exception("A new window displaced an existing binding");
                pages.Clear();
                page = pages.Update(report, new[] { a, b });
                if (page == null || !page.Window.Matches(b)) throw new Exception("Exact caption must take priority");
                pages.Clear();
                if (!SetWindowText(second, "检查本地插件更新 - workspace - An…"))
                    throw new Exception("Could not change the test caption");
                if (pages.Update(report, new[] { a, b }) != null)
                    throw new Exception("Ambiguous caption picked a window without focus");
                if (pages.Update(report, new[] { b }) == null)
                    throw new Exception("Single ellipsis was not recognized");
                Console.WriteLine("PASS truncated Win32 titles, unread counts, exact preference, ownership and collisions");
            }
            finally
            {
                if (first != IntPtr.Zero) DestroyWindow(first);
                if (second != IntPtr.Zero) DestroyWindow(second);
            }
        }

        private static void CheckDelay(int delay)
        {
            WindowIdentity identity;
            if (!Windows.TryReadIdentity(window, out identity) ||
                !Windows.IsDesktopWindow(window) || !Windows.IsWindowVisible(window))
                throw new InvalidOperationException("Invalid test window");
            var home = Path.GetDirectoryName(typeof(DelayedHide).Assembly.Location);
            var journal = new Journal(home);
            var recovery = new Recovery(journal);
            var placement = MinimizeMonitor.CaptureNormalPlacement(window);

            // Same path as close-to-tray, not an already-minimized window.
            recovery.Hide(identity, placement, () => true, false);
            if (!recovery.HasEntries) throw new InvalidOperationException("Hide was not scheduled");
            var elapsed = Stopwatch.StartNew();
            for (int tick = 250; tick < delay; tick += 250)
            {
                Thread.Sleep(Math.Max(0, tick - (int)elapsed.ElapsedMilliseconds));
                recovery.ReleaseStaleOrShown();
            }
            Thread.Sleep(Math.Max(0, delay - (int)elapsed.ElapsedMilliseconds));
            if (!Windows.IsWindowVisible(window)) throw new InvalidOperationException("Fixture was already hidden");
            long actual = elapsed.ElapsedMilliseconds;
            pump.Set();
            if (!SpinWait.SpinUntil(() => !Windows.IsWindowVisible(window), 2000))
                throw new TimeoutException("Queued hide was not executed");
            recovery.ReleaseStaleOrShown();
            int entries = journal.Entries.Count;
            bool marked = Windows.GetProp(window, Program.WindowMarker) != IntPtr.Zero;
            bool success = recovery.RestoreAll(false);
            bool visible = SpinWait.SpinUntil(() => Windows.IsWindowVisible(window) && !Windows.IsIconic(window), 500);
            bool ok = entries == 1 && marked && success && visible && !recovery.HasEntries;
            count++;
            if (!ok) failed++;
            Console.WriteLine("{0}  delay={1}ms  entriesAfterHide={2}  marker={3}  RestoreAll={4}  visibleAfterRestore={5}",
                ok ? "PASS" : "FAIL", actual, entries, marked, success, visible);
        }

        private static void RunFixture()
        {
            try
            {
                BindDesktop();
                title = "Isolated tray test";
                module = GetModuleHandle(null);
                var spec = new WindowClassSpec { Instance = module, Class = WindowClass, Procedure = Callback };
                RegisterClass(ref spec);
                Create(false);
                ready.Set();
                if (!pump.WaitOne(8000)) throw new TimeoutException("Message pump gate");
                while (!stop) { Application.DoEvents(); Thread.Sleep(2); }
            }
            catch (Exception ex) { failure = ex; ready.Set(); }
            finally
            {
                if (window != IntPtr.Zero) DestroyWindow(window);
                window = IntPtr.Zero;
            }
        }

        private const string WindowClass = "Chrome_WidgetWin_1";
        private static readonly WindowProc Callback = DefWindowProc;
        private static string title;
        private static IntPtr window, module;
        private static void Create(bool iconic)
        {
            window = CreateWindowEx(0, WindowClass, title, 0x00cf0000, 88, 100, 630, 450,
                IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
            if (window == IntPtr.Zero) throw new InvalidOperationException("Could not create the fixture window.");
            ShowWindow(window, iconic ? 7 : 4);
        }

        private delegate IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClassSpec
        {
            internal uint Style;
            internal WindowProc Procedure;
            internal int ClassExtra, WindowExtra;
            internal IntPtr Instance, Icon, Cursor, Brush;
            internal string Menu, Class;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string module);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WindowClassSpec spec);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint style, string name, string title,
            uint type, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message,
            IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr hwnd, string text);
    }
}
