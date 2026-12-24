using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal static class Program
    {
        internal const string PluginId = "agy-powertools-mods-windows-tray";
        internal const string Caption = "Antigravity Windows Tray";
        internal const string WindowMarker = PluginId + ".recovery.v1";
        internal static readonly bool Chinese = Thread.CurrentThread.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        internal static string Text(string en, string zh)
        {
            return Chinese ? zh : en;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool consoleMode = Array.Exists(args, arg => arg == "--restore" || arg == "--help");
            if (consoleMode) Windows.AttachConsole(0xffffffff);
            try
            {
                int code = Run(args);
                if (code != 75 || Array.IndexOf(args, "--sidecar") >= 0) return code;
                Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    Environment.CommandLine.Substring(FirstArgumentEnd(Environment.CommandLine))) { UseShellExecute = false });
                return 0;
            }
            catch (Exception error)
            {
                if (consoleMode) Console.Error.WriteLine(error.Message);
                else MessageBox.Show(error.Message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int FirstArgumentEnd(string command)
        {
            int stop = command.StartsWith("\"", StringComparison.Ordinal) ? command.IndexOf('"', 1) + 1 : command.IndexOf(' ');
            return stop <= 0 ? command.Length : stop;
        }

        private static int Run(string[] args)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string executable = null;
            bool restore = false;
            bool hideForeground = false;
            bool bridge = false, lightweight = false;
            bool? hideOnMinimizeOverride = null;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--restore": restore = true; break;
                    case "--sidecar": bridge = true; break;
                    case "--lightweight": lightweight = true; break;
                    case "--hide-foreground": hideForeground = true; break;
                    case "--hide-on-minimize": hideOnMinimizeOverride = true; break;
                    case "--no-hide-on-minimize": hideOnMinimizeOverride = false; break;
                    case "--home": home = Next(args, ref i); break;
                    case "--antigravity-exe": executable = Next(args, ref i); break;
                    case "--help":
                        Console.WriteLine("AgyWindowsTray.exe [--antigravity-exe <absolute path>] [--home <absolute path>] [--no-hide-on-minimize | --hide-on-minimize] [--lightweight]");
                        Console.WriteLine("AgyWindowsTray.exe --restore [--home <absolute path>]");
                        Console.WriteLine("AgyWindowsTray.exe --hide-foreground [--home <absolute path>]");
                        return 0;
                    default: throw new ArgumentException("Unknown argument: " + args[i]);
                }
            }

            if (restore && hideForeground) throw new ArgumentException("Choose one action.");
            try { Windows.SetThreadDpiAwarenessContext(new IntPtr(-4)); }
            catch (EntryPointNotFoundException) { }
            home = LocalPaths.FullPath(home);
            var journal = new Journal(home);
            string sid;
            using (var user = WindowsIdentity.GetCurrent()) sid = user.User.Value;
            string key;
            using (var sha = SHA256.Create())
                key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sid + "|" + home.ToUpperInvariant()))).Replace("-", "");
            string name = @"Local\" + PluginId + "." + key;

            using (var mutex = new Mutex(false, name + ".mutex"))
            using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".stop"))
            using (var hide = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".hide"))
            {
                if (!TakeMutex(mutex, 0))
                {
                    if (hideForeground)
                    {
                        hide.Set();
                        return 0;
                    }
                    if (!restore) return 0;
                    stop.Set();
                    if (!TakeMutex(mutex, 7000))
                    {
                        Console.Error.WriteLine("The tray assistant is still running. Recovery records were kept.");
                        return 2;
                    }
                }
                else if (hideForeground)
                {
                    mutex.ReleaseMutex();
                    return 1;
                }
                try
                {
                    journal.Load();
                    var recovery = new Recovery(journal);
                    if (restore)
                    {
                        bool complete = recovery.RestoreAll(false);
                        if (!complete) Console.Error.WriteLine("Some windows could not be confirmed restored. Recovery records were kept.");
                        return complete ? 0 : 2;
                    }

                    var settings = new SettingsStore(home);
                    var preferences = settings.Load();
                    var targets = new Targets(executable);
                    var monitor = new MinimizeMonitor(recovery, hideOnMinimizeOverride ?? preferences.HideOnMinimize);
                    Application.EnableVisualStyles();
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    using (var tray = new Tray(targets, monitor, recovery, settings, preferences, stop, hide, bridge, lightweight))
                    {
                        try { Application.Run(tray); }
                        finally
                        {
                            if (!recovery.RestoreAll(false))
                                MessageBox.Show(Text("Some windows are still pending recovery. Run AgyWindowsTray.exe --restore.",
                                    "仍有窗口待恢复。可运行 AgyWindowsTray.exe --restore。"), Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return tray.Restart ? 75 : 0;
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static string Next(string[] args, ref int index)
        {
            if (++index >= args.Length) throw new ArgumentException("A path is required.");
            return args[index];
        }

        private static bool TakeMutex(Mutex mutex, int timeout)
        {
            try { return mutex.WaitOne(timeout); }
            catch (AbandonedMutexException) { return true; }
        }
    }

    internal static class LocalPaths
    {
        internal static string FullPath(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("A local path is required.");
            string full = Path.GetFullPath(value);
            if (value.Length < 3 || !Char.IsLetter(value[0]) || value[1] != ':' ||
                (value[2] != '\\' && value[2] != '/') || full.IndexOf(':', 2) >= 0)
                throw new ArgumentException("Use an absolute path on a local drive.");
            var driveType = new DriveInfo(Path.GetPathRoot(full)).DriveType;
            if (driveType != DriveType.Fixed && driveType != DriveType.Removable && driveType != DriveType.Ram)
                throw new ArgumentException("Use an absolute path on a local drive.");
            return full.Length == 3 ? full : full.TrimEnd('\\');
        }

        internal static void CheckDirectoryChain(string path)
        {
            var chain = new System.Collections.Generic.Stack<DirectoryInfo>();
            for (var directory = new DirectoryInfo(path); directory != null; directory = directory.Parent)
                chain.Push(directory);
            foreach (var directory in chain) CheckAttributes(directory.FullName, true);
        }

        internal static void CheckAttributes(string path, bool directory)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                ((attributes & FileAttributes.Directory) != 0) != directory)
                throw new IOException("Unexpected file, directory, or link at " + path);
        }
    }
}
