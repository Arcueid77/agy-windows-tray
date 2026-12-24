using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;

namespace AgyWindowsTray
{
    [DataContract]
    internal sealed class RecoveryEntry
    {
        [DataMember(IsRequired = true)] internal WindowIdentity Window;
        [DataMember(IsRequired = true)] internal long Marker;
        [DataMember(IsRequired = true)] internal Placement Placement;
    }

    [DataContract]
    internal sealed class RecoveryFile
    {
        [DataMember(IsRequired = true)] internal int SchemaVersion;
        [DataMember(IsRequired = true)] internal List<RecoveryEntry> Windows;
    }

    internal sealed class Journal
    {
        internal const int MaximumEntries = 64;
        private const int MaximumBytes = 65536;
        private readonly string directory;
        private readonly string path;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(RecoveryFile));
        internal List<RecoveryEntry> Entries { get; private set; }

        internal Journal(string home)
        {
            directory = Path.Combine(home, ".gemini", "antigravity", "plugin_data", Program.PluginId);
            path = Path.Combine(directory, "recovery-" + Targets.Session + ".json");
            Entries = new List<RecoveryEntry>();
        }

        internal void Load()
        {
            CheckPaths();
            // An interrupted replacement cannot have authorized a new hide.
            if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
            if (!File.Exists(path)) return;
            using (var file = File.OpenRead(path))
            {
                if (file.Length > MaximumBytes) throw new IOException("Recovery journal is too large.");
                var content = (RecoveryFile)serializer.ReadObject(file);
                if (!IsValid(content)) throw new IOException("Invalid recovery journal. It was kept for inspection.");
                Entries = content.Windows;
            }
        }

        internal void Save(List<RecoveryEntry> entries)
        {
            CheckPaths();
            if (entries.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else
            {
                Directory.CreateDirectory(directory);
                CheckPaths();
                string temp = path + ".tmp";
                try
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        serializer.WriteObject(file, new RecoveryFile { SchemaVersion = 1, Windows = entries });
                        if (file.Length > MaximumBytes) throw new IOException("Recovery journal is too large.");
                        file.Flush(true);
                    }
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                }
                finally { File.Delete(temp); }
            }
            Entries = entries;
        }

        private void CheckPaths()
        {
            LocalPaths.CheckDirectoryChain(directory);
            LocalPaths.CheckAttributes(path, false);
            LocalPaths.CheckAttributes(path + ".tmp", false);
        }

        private static bool IsValid(RecoveryFile content)
        {
            if (content == null || content.SchemaVersion != 1 || content.Windows == null || content.Windows.Count > MaximumEntries)
                return false;
            var handles = new HashSet<long>();
            foreach (RecoveryEntry entry in content.Windows)
            {
                if (entry == null || entry.Window == null || entry.Marker <= 0 || !entry.Placement.IsUsable) return false;
                WindowIdentity window = entry.Window;
                if (window.Handle <= 0 || window.Pid == 0 || window.Thread == 0 || window.ProcessCreated <= 0 ||
                    !handles.Add(window.Handle) || !String.Equals(Path.GetFileName(window.ImagePath), "Antigravity.exe",
                        StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
    }

    internal sealed class Recovery
    {
        private enum Verification { Match, Stale, Unavailable }
        private readonly Journal journal;
        // SW_HIDE is queued, not completed. Never retire an unseen hide on elapsed time.
        private readonly HashSet<long> pending = new HashSet<long>();
        private readonly HashSet<long> restoring = new HashSet<long>();
        internal bool HasEntries { get { return journal.Entries.Count > 0; } }

        internal Recovery(Journal journal)
        {
            this.journal = journal;
            foreach (var entry in journal.Entries) pending.Add(entry.Window.Handle);
        }

        internal IEnumerable<WindowIdentity> Hidden
        {
            get { return journal.Entries.Where(e => Verify(e) == Verification.Match).Select(e => e.Window); }
        }

        internal bool Owns(WindowIdentity window)
        {
            return journal.Entries.Any(e => e.Window.Matches(window) && Verify(e) == Verification.Match);
        }

        internal bool Hide(WindowIdentity window, Placement normal, Func<bool> trayReady, bool requireIconic)
        {
            if (journal.Entries.Count >= Journal.MaximumEntries ||
                journal.Entries.Any(saved => saved.Window.Handle == window.Handle) ||
                Windows.GetProp(window.Hwnd, Program.WindowMarker) != IntPtr.Zero ||
                !normal.IsUsable || !CanHide(window, requireIconic) || !trayReady()) return false;
            var entry = new RecoveryEntry { Window = window, Marker = NewMarker(), Placement = normal };
            var next = new List<RecoveryEntry>(journal.Entries) { entry };
            journal.Save(next);

            // The property belongs to this HWND's lifetime. A re-used HWND
            // doesn't inherit it, even inside the original process.
            if (CanHide(window, requireIconic) && Windows.SetProp(window.Hwnd, Program.WindowMarker, new IntPtr(entry.Marker)) &&
                Verify(entry) == Verification.Match && trayReady() && Windows.ShowWindowAsync(window.Hwnd, 0))
            {
                pending.Add(window.Handle);
                return true;
            }
            if (ClearMarker(entry)) Forget(entry);
            return false;
        }

        internal void ReleaseStaleOrShown()
        {
            if (!HasEntries) return;
            var remaining = new List<RecoveryEntry>();
            foreach (var entry in journal.Entries)
            {
                long key = entry.Window.Handle;
                Verification check = Verify(entry);
                if (check == Verification.Match)
                {
                    if (!Windows.IsWindowVisible(entry.Window.Hwnd)) pending.Remove(key);
                    // A restore can overtake our observation of the hide. Only accept a
                    // still-visible window after an explicit restore and a responsive UI.
                    bool done = !pending.Contains(key) ||
                        (restoring.Contains(key) && Windows.Responds(entry.Window.Hwnd));
                    if (done && IsRestored(entry) && ClearMarker(entry)) check = Verification.Stale;
                }
                if (check != Verification.Stale) remaining.Add(entry);
                else { pending.Remove(key); restoring.Remove(key); }
            }
            if (remaining.Count != journal.Entries.Count) journal.Save(remaining);
        }

        // Non-blocking for the tray. Entries are released on the next observation.
        internal WindowIdentity RequestRestore(WindowIdentity selected)
        {
            WindowIdentity last = null;
            foreach (var entry in journal.Entries)
            {
                if (selected != null && !entry.Window.Matches(selected)) continue;
                if (Verify(entry) != Verification.Match) continue;
                if (!Windows.IsWindowVisible(entry.Window.Hwnd)) pending.Remove(entry.Window.Handle);
                if (!Windows.QueueRestore(entry.Window.Hwnd, entry.Placement)) continue;
                restoring.Add(entry.Window.Handle);
                last = entry.Window;
            }
            return last;
        }

        internal bool RestoreAll(bool activate, IEnumerable<WindowIdentity> fallbackWindows = null)
        {
            var target = RequestRestore(null);
            var wait = Stopwatch.StartNew();
            do
            {
                ReleaseStaleOrShown();
                if (!HasEntries || restoring.Count == 0) break;
                Thread.Sleep(35);
            } while (wait.ElapsedMilliseconds < 1800);
            if (activate)
            {
                if (target == null && fallbackWindows != null) target = fallbackWindows.FirstOrDefault();
                if (target != null) Windows.Activate(target);
            }
            return !HasEntries;
        }

        private static bool CanHide(WindowIdentity window, bool requireIconic)
        {
            WindowIdentity current;
            if (!Windows.IsWindowVisible(window.Hwnd) || !Windows.IsWindowEnabled(window.Hwnd) ||
                !Windows.IsDesktopWindow(window.Hwnd)) return false;
            if (requireIconic && !Windows.IsIconic(window.Hwnd)) return false;
            return Windows.TryReadIdentity(window.Hwnd, out current) && window.Matches(current);
        }

        private static Verification Verify(RecoveryEntry entry)
        {
            WindowIdentity expected = entry.Window;
            uint pid;
            uint thread = Windows.GetWindowThreadProcessId(expected.Hwnd, out pid);
            if (thread != expected.Thread || pid != expected.Pid ||
                Windows.GetProp(expected.Hwnd, Program.WindowMarker).ToInt64() != entry.Marker) return Verification.Stale;
            WindowIdentity current;
            if (!Windows.TryReadIdentity(expected.Hwnd, out current)) return Verification.Unavailable;
            return expected.Matches(current) ? Verification.Match : Verification.Stale;
        }

        private static bool IsRestored(RecoveryEntry entry)
        {
            return Windows.IsWindowVisible(entry.Window.Hwnd) && !Windows.IsIconic(entry.Window.Hwnd);
        }

        private static bool ClearMarker(RecoveryEntry entry)
        {
            Verification verification = Verify(entry);
            if (verification == Verification.Stale) return true;
            return verification == Verification.Match &&
                Windows.RemoveProp(entry.Window.Hwnd, Program.WindowMarker).ToInt64() == entry.Marker;
        }

        private void Forget(RecoveryEntry entry)
        {
            pending.Remove(entry.Window.Handle);
            restoring.Remove(entry.Window.Handle);
            var next = new List<RecoveryEntry>(journal.Entries);
            next.Remove(entry);
            journal.Save(next);
        }

        private static long NewMarker()
        {
            var bytes = new byte[8];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            // Nonzero pointer-sized value below the x64 signed range.
            return (BitConverter.ToInt64(bytes, 0) & 0x7fffffff) + 1;
        }
    }

    internal sealed class MinimizeMonitor
    {
        private readonly Recovery recovery;
        private bool hideOnMinimize;
        private Dictionary<long, Observation> observations = new Dictionary<long, Observation>();
        internal bool HideOnMinimize { get { return hideOnMinimize; } }

        private sealed class Observation
        {
            internal WindowIdentity Window;
            internal bool WasNormal;
            internal Placement Placement;
        }

        internal MinimizeMonitor(Recovery recovery, bool hideOnMinimize = true)
        {
            this.recovery = recovery;
            this.hideOnMinimize = hideOnMinimize;
        }

        internal void SetHideOnMinimize(bool enabled)
        {
            if (hideOnMinimize == enabled) return;
            hideOnMinimize = enabled;
            observations.Clear();
        }

        internal void Reset()
        {
            observations.Clear();
        }

        internal static Placement CaptureNormalPlacement(IntPtr hwnd)
        {
            Placement normal = Placement.Sized();
            if (!Windows.GetWindowPlacement(hwnd, ref normal)) return new Placement();
            normal.Show = Windows.IsZoomed(hwnd) ? 3u : 1u;
            return normal;
        }

        internal void Poll(Func<bool> trayReady, IEnumerable<WindowIdentity> windows)
        {
            recovery.ReleaseStaleOrShown();
            if (!hideOnMinimize) return;
            var current = new Dictionary<long, Observation>();
            foreach (WindowIdentity window in windows)
            {
                if (Windows.IsIconic(window.Hwnd))
                {
                    Observation previous;
                    if (observations.TryGetValue(window.Handle, out previous) && previous.WasNormal &&
                        previous.Window.Matches(window) && trayReady())
                        recovery.Hide(window, previous.Placement, trayReady, true);
                    current[window.Handle] = new Observation { Window = window };
                    continue;
                }
                Placement normal = CaptureNormalPlacement(window.Hwnd);
                current[window.Handle] = new Observation { Window = window, WasNormal = normal.IsUsable, Placement = normal };
            }
            observations = current;
        }
    }
}
