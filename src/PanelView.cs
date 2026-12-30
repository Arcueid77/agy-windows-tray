using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    internal sealed partial class TrayPanel
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var saved = g.Save();
            PanelArt.Prepare(g, factor);
            using (var edge = PanelArt.Curve(.5f, .5f, PanelWidth - 1, ClientSize.Height / factor - 1, 15))
            using (var pen = new Pen(palette.Border)) g.DrawPath(pen, edge);
            if (inSettings)
            {
                DrawSettingsHeader(g);
                g.Restore(saved);
                base.OnPaint(e);
                return;
            }
            PanelArt.BrandMark(g, 17, 14);
            art.Label(g, "Antigravity", art.Brand, palette.Ink, 49, 6, 112, 39);
            if (data.Light)
            {
                bool both = data.Unread > 0;
                int left = both ? 146 : 165, width = both ? 78 : 100;
                PanelArt.Fill(g, palette.Primary, left, 14, width, 26, 13);
                art.Label(g, T(both ? "Light on" : "Lightweight on", "轻量已开启"), art.Small, palette.Background,
                    left, 13, width, 26, StringAlignment.Center);
                if (both)
                {
                    var tone = palette.Tone(Activity.Unread);
                    PanelArt.Icon(g, "Unread", tone, 235, 27, 12);
                    art.Label(g, data.Unread > 99 ? "99+" : data.Unread.ToString(), art.Number, tone, 242, 9, 32, 34);
                }
            }
            else if (data.Unread > 0)
            {
                string count = data.Unread > 999 ? "999+" : data.Unread.ToString();
                art.Label(g, count + T(" unread", " 条未读"), art.Small, palette.Tone(Activity.Unread), 158, 9, 106, 34, StringAlignment.Far);
            }
            if (searching)
            {
                var state = g.Save();
                g.TranslateTransform(16, 54);
                DrawSearch(g, 364, 38);
                g.Restore(state);
            }
            if (!data.Compact)
            {
                string summary;
                if (filter.TextLength > 0)
                    summary = String.Format(T("{0} of {1} matches", "匹配 {0} / {1}"), rows.Count, totalRows);
                else if (data.HasSessions)
                {
                    int count = data.Windows.Sum(r => r.Sessions.Count);
                    summary = String.Format(T(count == 1 ? "{0} session" : "{0} sessions", "{0} 个会话"), count);
                    if (data.Windows.Count > 1) summary += String.Format(T("  ·  {0} windows", "  ·  {0} 个窗口"), data.Windows.Count);
                    summary += String.Format(T("  ·  {0} hidden", "  ·  已隐藏 {0}"), data.Windows.Count(r => r.Hidden));
                }
                else summary = String.Format(T("{0} windows   ·   {1} hidden", "{0} 个窗口   ·   已隐藏 {1}"),
                    data.Windows.Count, data.Windows.Count(r => r.Hidden));
                art.Label(g, summary, art.Small, palette.Muted, 17, 98, 231, 30);
            }
            if (rows.Count == 0)
            {
                string empty = data.Windows.Count == 0 ? T("No Antigravity windows", "暂无 Antigravity 窗口") :
                    T("No matching results", "没有匹配的结果");
                art.Label(g, empty, art.Body, palette.Muted, 8, ListTop, PanelWidth - 16, slots * RowHeight, StringAlignment.Center);
            }
            if (rows.Count > slots)
            {
                float span = slots * RowHeight;
                float thumb = Math.Max(20, span * slots / rows.Count);
                float y = ListTop + (span - thumb) * firstRow / (rows.Count - slots);
                PanelArt.Fill(g, palette.Dim, PanelWidth - 7, y, 3, thumb, 2);
            }
            if (showQuota) DrawQuota(g, footer - QuotaHeight);
            using (var line = new Pen(palette.Border)) g.DrawLine(line, 1, footer, PanelWidth - 1, footer);
            g.Restore(saved);
            base.OnPaint(e);
        }

        private void DrawSearch(Graphics g, float w, float h)
        {
            PanelArt.Fill(g, palette.Subtle, 0, 0, w, h, 10);
            using (var outline = PanelArt.Curve(.6f, .6f, w - 1.2f, h - 1.2f, 10))
            using (var pen = new Pen(searching ? palette.Primary : palette.Border, 1.1f)) g.DrawPath(pen, outline);
            PanelArt.Icon(g, "search", palette.Muted, 18, h / 2, 17);
            if (searching) return;
            art.Label(g, startSearch.AccessibleName, art.Body, palette.Muted, 33, -1, w - 112, h);
            PanelArt.Fill(g, palette.Hover, w - 62, h / 2 - 11, 51, 22, 5);
            art.Label(g, "Ctrl K", art.Small, palette.Muted, w - 62, -1, 51, h, StringAlignment.Center);
        }

        private void DrawSort(Graphics g, float w, float h)
        {
            float width = g.MeasureString(sort.AccessibleName, art.Small).Width + 3;
            PanelArt.Icon(g, "sort", palette.Muted, w - width - 18, h / 2, 15);
            art.Label(g, sort.AccessibleName, art.Small, palette.Muted, w - width - 7, -1, width, h, StringAlignment.Far);
        }

        private void DrawEntry(Graphics g, float w, float h, PanelRow row)
        {
            if (row == null) return;
            Color tone = palette.Tone(row.State);

            string state = row.Finished ? T("Ended", "已结束") :
                row.State == Activity.Unknown ? (row.IsSession ? row.Status : row.Placement) :
                row.State == Activity.Running ? T("Running", "运行中") :
                row.State == Activity.Unread ? T("Unread", "未读") :
                row.State == Activity.Error ? T("Error", "异常") : row.Status;
            string time = row.Duration;
            if (data.Compact)
            {
                PanelArt.Fill(g, palette.Hover, 13, h / 2 - 18, 36, 36, 12);
                PanelArt.Icon(g, row.State.ToString(), tone, 31, h / 2, 20);
                art.Label(g, row.Title, art.Title, palette.Ink, 62, 12, w - 98, 27);
                string detail = row.Placement;
                if (row.State != Activity.Unknown) detail += "  ·  " + state;
                if (time.Length > 0) detail += "  ·  " + time;
                art.Label(g, detail, art.Small, tone, 62, 39, w - 98, 24);
                PanelArt.Icon(g, "forward", palette.Muted, w - 19, h / 2, 15);
                return;
            }
            PanelArt.Icon(g, row.State.ToString(), row.State == Activity.Idle ? palette.Dim : tone, 18, h / 2, 17);
            if (row.IsSession)
            {
                float status = g.MeasureString(state, art.Small).Width + 3;
                art.Label(g, row.Title, art.Title, palette.Ink, 36, 4, w - 65, 25);
                art.Label(g, state, art.Small, tone, 36, 28, status, 22);
                string detail = time;
                if (data.Windows.Count > 1) detail += T("  ·  Window ", "  ·  窗口 ") + row.WindowNumber;
                if (row.Current) detail += T("  ·  Current", "  ·  当前会话");
                if (!row.CanNavigate) detail += T("  ·  Wake only", "  ·  仅唤醒窗口");
                art.Label(g, detail, art.Small, palette.Muted, 36 + status, 28, w - status - 42, 22);
                if (row.CanNavigate) PanelArt.Icon(g, "forward", palette.Dim, w - 14, h / 2, 14);
                return;
            }
            float right = w - 5;
            if (hasDuration)
            {
                float width = Math.Max(g.MeasureString(time, art.Number).Width + 3, 35);
                art.Label(g, time, art.Number, palette.Muted, right - width, -1, width, h, StringAlignment.Far);
                right -= width + 10;
            }
            float statusWidth = g.MeasureString(state, art.Small).Width + 4;
            art.Label(g, state, art.Small, tone, right - statusWidth, -1, statusWidth, h, StringAlignment.Far);
            art.Label(g, row.Title, art.Title, palette.Ink, 36, -1, right - statusWidth - 44, h);
        }

        private void DrawQuit(Graphics g, float w, float h)
        {
            Color color = palette.Tone(Activity.Error);
            PanelArt.Icon(g, "power", color, 17, h / 2, 17);
            art.Label(g, quit.AccessibleName, art.Body, color, 33, -1, w - 34, h);
        }

        private void DrawRestore(Graphics g, float w, float h)
        {
            PanelArt.Fill(g, restore.Enabled ? palette.Primary : palette.Subtle, 0, 0, w, h, h / 2);
            art.Label(g, restore.AccessibleName, art.Body, restore.Enabled ? palette.Background : palette.Dim,
                0, -1, w, h, StringAlignment.Center);
        }

        private void DrawQuota(Graphics g, int y)
        {
            using (var line = new Pen(palette.Border)) g.DrawLine(line, 18, y, PanelWidth - 18, y);
            art.Label(g, T("Lowest quota left · cached", "额度最低剩余 · 缓存"), art.Small, palette.Muted, 17, y, 162, 45);
            if (data.FiveHour.HasValue) DrawMeter(g, "5h", data.Weekly.HasValue ? 187 : 293, y + 23, data.FiveHour.Value);
            if (data.Weekly.HasValue) DrawMeter(g, "7d", 293, y + 23, data.Weekly.Value);
        }

        private void DrawMeter(Graphics g, string period, int x, int y, int percent)
        {
            Color color = percent <= 10 ? palette.Red : percent <= 25 ? palette.Amber : palette.Primary;
            using (var track = new Pen(PanelTheme.Mix(palette.Background, palette.Ink, .24), 2.6f)) g.DrawEllipse(track, x, y - 8, 16, 16);
            if (percent > 0)
                using (var arc = new Pen(color, 2.6f)) g.DrawArc(arc, x, y - 8, 16, 16, -90, 3.6f * percent);
            art.Label(g, period, art.Small, palette.Muted, x + 21, y - 13, 24, 24);
            art.Label(g, percent + "%", art.Number, palette.Ink, x + 45, y - 13, 44, 24);
        }
    }
}
