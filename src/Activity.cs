using System;
using System.Collections.Generic;
using System.Linq;

namespace AgyWindowsTray
{
    internal sealed partial class Tray
    {
        private List<WindowIdentity> AllWindows()
        {
            return visible.Concat(recovery.Hidden).GroupBy(w => w.Handle).Select(g => g.Last()).ToList();
        }

        private void OnReport(Report data)
        {
            if (data.kind == "stop") { ExitThread(); return; }
            if (!bridgeActive || data.id <= 0) return;
            if (data.kind == "gone") { pages.Remove(data.id); events.Dirty = true; return; }
            Page old = pages.Find(data.id);
            if (data.kind == "close")
            {
                bool ok = old != null && data.seq > 0 && options.HideOnClose && !closing.ContainsKey(data.id) &&
                    Automatic(old.Window) && PageMap.Normalize(Windows.Title(old.Window.Hwnd)) == PageMap.Normalize(old.Report.title) &&
                    Hide(old.Window);
                if (ok)
                    closing[data.id] = new PendingClose { Window = old.Window, Sequence = data.seq, Deadline = time.ElapsedMilliseconds + 2400 };
                else Ack(data.id, data.seq, false);
                return;
            }
            if (data.kind != "status") return;
            var current = pages.Update(data, AllWindows());
            bool arm = current != null && options.HideOnClose && window.Ready && Automatic(current.Window);
            bridge.Send("arm " + data.id + (arm ? " 1" : " 0"));
            if (current == null) return;
            if (old == null || old.Report.busy != data.busy) events.Dirty = true;
            if (!data.changed && old != null && old.Window.Matches(current.Window) && options.Notify && !options.Quiet &&
                Windows.GetForegroundWindow() != current.Window.Hwnd)
            {
                string message = Transition(old.Report, data);
                if (message != null && time.ElapsedMilliseconds >= nextNotification)
                {
                    notification = current.Window;
                    window.Notify(message);
                    nextNotification = time.ElapsedMilliseconds + 1800;
                }
            }
            nextIcon = 0;
        }

        private long nextNotification;
        internal static string Transition(Report old, Report next)
        {
            if (next.Status == Activity.Waiting && old.Status != Activity.Waiting)
                return T("An agent needs your input.", "Agent 正在等待你确认。");
            if (next.Status == Activity.Error && old.Status != Activity.Error)
                return T("An agent reported an error.", "Agent 报告了错误。");
            if (next.unread > old.unread && next.Status != Activity.Error)
                return T("New unread results. Click to return.", "有新的未读结果，点击返回窗口。");
            if (old.Status == Activity.Running && next.Status == Activity.Idle && next.state == "idle")
                return T("A task stopped running. Click to return.", "任务已结束，点击返回窗口。");
            return null;
        }

        private void Ack(int id, int seq, bool done)
        {
            bridge.Send("ack " + id + " " + seq + (done ? " 1" : " 0"));
        }

        private void CheckCloses(long now)
        {
            if (closing.Count == 0) return;
            foreach (var item in closing.ToArray())
            {
                var pending = item.Value;
                bool hidden = !Windows.IsWindowVisible(pending.Window.Hwnd) && recovery.Owns(pending.Window);
                if (!hidden && now < pending.Deadline) continue;
                Ack(item.Key, pending.Sequence, hidden);
                closing.Remove(item.Key);
            }
        }

        private static string StateName(Activity state)
        {
            switch (state)
            {
                case Activity.Waiting: return T("Needs input", "待确认");
                case Activity.Error: return T("Error", "错误");
                case Activity.Running: return T("Running", "运行中");
                case Activity.Unread: return T("Unread", "未读");
                case Activity.Idle: return T("Idle", "空闲");
                default: return T("Window only", "仅窗口");
            }
        }

        private Activity StateOf(WindowIdentity item, out int unread)
        {
            var page = pages.For(item);
            unread = page == null ? PageMap.UnreadFrom(Windows.Title(item.Hwnd)) : Math.Max(0, page.Report.unread);
            var status = page == null ? Activity.Unknown : page.Report.Status;
            if (unread > 0 && status < Activity.Unread) return Activity.Unread;
            return status;
        }

        private void UpdateIcon()
        {
            int unread = 0;
            var top = Activity.Unknown;
            foreach (var item in AllWindows())
            {
                int count;
                var state = StateOf(item, out count);
                // Same account total can be reported by multiple Antigravity windows.
                unread = Math.Max(unread, count);
                if (state > top) top = state;
            }
            string details = String.Format(T("{0} hidden · {1} unread · {2} min", "隐藏 {0} · 未读 {1} · 已运行 {2} 分钟"),
                recovery.Hidden.Count(), unread, (long)time.Elapsed.TotalMinutes);
            window.Display("Antigravity · " + StateName(top) + "\n" + details, top, pulse = !pulse);
        }
    }
}
