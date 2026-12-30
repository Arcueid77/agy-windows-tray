using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AgyWindowsTray
{
    internal enum Activity { Unknown, Idle, Running, Unread, Waiting, Error }

    // Only a small state summary crosses the private child pipes. Never accept an
    // HWND, executable, command, message body, or path from a page.
    [DataContract]
    internal sealed class SessionReport
    {
        [DataMember] internal int op { get; set; }
        [DataMember] internal string title { get; set; }
        [DataMember] internal string state { get; set; }
        [DataMember] internal int seconds { get; set; }
        [DataMember] internal bool current { get; set; }

        internal bool Valid
        {
            get
            {
                return op > 0 && title != null && title.Length <= 72 && seconds >= 0 && seconds <= 31536000 &&
                    (state == "finished" || state == "recent" || Report.ParseStatus(state) != Activity.Unknown);
            }
        }
    }

    [DataContract]
    internal sealed class Report
    {
        [DataMember] internal string kind { get; set; }
        [DataMember] internal int id { get; set; }
        [DataMember] internal int seq { get; set; }
        [DataMember] internal string title { get; set; }
        [DataMember] internal bool focused { get; set; }
        [DataMember] internal string state { get; set; }
        [DataMember] internal int unread { get; set; }
        [DataMember] internal bool busy { get; set; }
        [DataMember] internal bool changed { get; set; }
        [DataMember] internal int? fiveHour { get; set; }
        [DataMember] internal int? weekly { get; set; }
        [DataMember] internal long quotaAt { get; set; }
        [DataMember] internal string theme { get; set; }

        [DataMember] internal SessionReport[] sessions { get; set; }
        [DataMember] internal bool canNavigate { get; set; }

        internal Activity Status { get { return ParseStatus(state); } }
        internal static Activity ParseStatus(string value)
        {
            switch (value)
            {
                case "running": return Activity.Running;
                case "waiting": return Activity.Waiting;
                case "error": return Activity.Error;
                case "unread": return Activity.Unread;
                case "idle": return Activity.Idle;
                default: return Activity.Unknown;
            }
        }
    }

    internal sealed class Bridge : IDisposable
    {
        private readonly StreamWriter output;
        private volatile bool disposed;
        internal Bridge(Action<Report> dispatch)
        {
            output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var reader = new Thread(new ThreadStart(delegate {
                var serializer = new DataContractJsonSerializer(typeof(Report));
                try
                {
                    using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
                    {
                        string line;
                        while (!disposed && (line = input.ReadLine()) != null)
                        {
                            if (line.Length > 4096) continue;
                            try
                            {
                                using (var data = new MemoryStream(Encoding.UTF8.GetBytes(line)))
                                {
                                    var report = serializer.ReadObject(data) as Report;
                                    if (report != null) dispatch(report);
                                }
                            }
                            catch (SerializationException) { }
                            catch (FormatException) { }
                        }
                    }
                }
                catch (IOException) { }
                finally { if (!disposed) dispatch(new Report { kind = "stop" }); }
            })) { IsBackground = true, Name = "Tray sidecar" };
            reader.Start();
        }

        internal void Send(string command)
        {
            if (disposed) return;
            try { output.WriteLine(command); }
            catch (IOException) { }
        }
        public void Dispose()
        {
            disposed = true;
            try { output.Dispose(); } catch (IOException) { }
        }
    }

    internal sealed class Page
    {
        internal WindowIdentity Window;
        internal Report Report;
        internal long Updated, StateSince;
        internal bool JustFinished;
        internal bool Fresh { get { return Stopwatch.GetTimestamp() - Updated < Stopwatch.Frequency * 9; } }
    }

    internal sealed class PageMap
    {
        private readonly Dictionary<int, Page> pages = new Dictionary<int, Page>();
        internal int Count { get { return pages.Count; } }
        internal void Clear() { pages.Clear(); }
        internal void Remove(int id) { pages.Remove(id); }
        internal void Expire()
        {
            foreach (int key in pages.Where(pair => !pair.Value.Fresh).Select(pair => pair.Key).ToList()) pages.Remove(key);
        }
        internal Page Find(int id)
        {
            Page result;
            return pages.TryGetValue(id, out result) && result.Fresh ? result : null;
        }
        internal Page For(WindowIdentity window)
        {
            return pages.Values.FirstOrDefault(p => p.Fresh && p.Window.Matches(window));
        }

        internal static string Normalize(string title)
        {
            return Regex.Replace((title ?? "").Trim(), @"^\(\d+\)\s*", "");
        }

        internal static bool TitlesMatch(string windowTitle, string pageTitle)
        {
            bool exact;
            return TitlesMatch(windowTitle, pageTitle, out exact);
        }

        private static bool TitlesMatch(string windowTitle, string pageTitle, out bool exact)
        {
            string caption = Normalize(windowTitle);
            string page = Normalize(pageTitle);
            exact = caption.Length != 0 && caption == page;
            if (exact) return true;

            // Antigravity can shorten the native caption while leaving document.title intact.
            // Never infer a match from a bare prefix or a shortened page title.
            int suffix = caption.EndsWith("...", StringComparison.Ordinal) ? 3 :
                caption.EndsWith("\u2026", StringComparison.Ordinal) ? 1 : 0;
            if (suffix == 0) return false;
            string prefix = caption.Substring(0, caption.Length - suffix).TrimEnd();
            return prefix.Length >= 8 && page.Length > prefix.Length &&
                page.StartsWith(prefix, StringComparison.Ordinal);
        }

        internal static int UnreadFrom(string title)
        {
            var match = Regex.Match(title ?? "", @"^\((\d{1,6})\)\s*");
            return match.Success ? Int32.Parse(match.Groups[1].Value) : 0;
        }

        internal Page Update(Report next, IList<WindowIdentity> windows)
        {
            if (next.id <= 0 || next.title == null || next.title.Length > 511) return null;
            var previous = Find(next.id);
            if (Normalize(next.title).Length == 0) return null;
            var matches = new List<WindowIdentity>();
            var complete = new List<WindowIdentity>();
            foreach (var window in windows)
            {
                bool exact;
                if (!TitlesMatch(Windows.Title(window.Hwnd), next.title, out exact)) continue;
                matches.Add(window);
                if (exact) complete.Add(window);
            }
            WindowIdentity target = null;
            if (previous != null)
                target = matches.FirstOrDefault(w => previous.Window.Matches(w));
            if (previous != null && target == null && windows.Any(w => w.Matches(previous.Window)))
            {
                // The tab may have navigated before the native caption updated.
                // Do not steal another window whose old title happens to match.
                return null;
            }
            // Retain a verified binding or a focused foreground window even when
            // a second window has the same prefix. Otherwise prefer a full match.
            if (target == null && next.focused && matches.Count > 1)
            {
                IntPtr foreground = Windows.GetForegroundWindow();
                target = matches.FirstOrDefault(w => w.Hwnd == foreground);
            }
            if (target == null && complete.Count == 1) target = complete[0];
            if (target == null && matches.Count == 1) target = matches[0];
            if (target == null || !Windows.Same(target)) { Remove(next.id); return null; }
            var owner = For(target);
            if (owner != null && owner.Report.id != next.id) { Remove(next.id); return null; }
            long now = Stopwatch.GetTimestamp();
            bool samePage = previous != null && previous.Window.Matches(target) && !next.changed;
            bool sameState = samePage && previous.Report.Status == next.Status;
            var page = new Page {
                Window = target, Report = next, Updated = now,
                StateSince = sameState ? previous.StateSince : now,
                JustFinished = samePage && (next.Status == Activity.Idle || next.Status == Activity.Unread) &&
                    (previous.Report.Status == Activity.Running || (sameState && previous.JustFinished))
            };
            pages[next.id] = page;
            return page;
        }
    }
}
