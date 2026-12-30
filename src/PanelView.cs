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
            PanelArt.Label(g, "Antigravity", art.Brand, palette.Ink, 49, 6, 159, 39);
            if (data.Unread > 0)
            {
                string count = data.Unread > 999 ? "999+" : data.Unread.ToString();
                PanelArt.Label(g, count + T(" unread", " 条未读"), art.Small, palette.Primary, 198, 9, 104, 34, StringAlignment.Far);
            }
            if (searching)
            {
                var state = g.Save();
                g.TranslateTransform(16, 54);
                DrawSearch(g, 364, 38);
                g.Restore(state);
            }
            string summary = filter.TextLength > 0 ?
                String.Format(T("{0} of {1} windows", "匹配 {0} / {1} 个窗口"), rows.Count, data.Windows.Count) :
                String.Format(T(data.Windows.Count == 1 ? "{0} window   ·   {1} hidden" : "{0} windows   ·   {1} hidden",
                    "{0} 个窗口   ·   已隐藏 {1}"), data.Windows.Count, data.Windows.Count(r => r.Hidden));
            PanelArt.Label(g, summary, art.Small, palette.Muted, 17, 98, 231, 30);
            if (rows.Count == 0)
            {
                string empty = data.Windows.Count == 0 ? T("No Antigravity windows", "暂无 Antigravity 窗口") :
                    T("No windows match your search", "没有匹配的窗口");
                PanelArt.Label(g, empty, art.Body, palette.Muted, 8, ListTop, PanelWidth - 16, slots * RowHeight, StringAlignment.Center);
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
            PanelArt.Label(g, startSearch.AccessibleName, art.Body, palette.Muted, 33, -1, w - 112, h);
            PanelArt.Fill(g, palette.Hover, w - 62, h / 2 - 11, 51, 22, 5);
            PanelArt.Label(g, "Ctrl K", art.Small, palette.Muted, w - 62, -1, 51, h, StringAlignment.Center);
        }

        private void DrawSort(Graphics g, float w, float h)
        {
            float width = g.MeasureString(sort.AccessibleName, art.Small).Width + 3;
            PanelArt.Icon(g, "sort", palette.Muted, w - width - 18, h / 2, 15);
            PanelArt.Label(g, sort.AccessibleName, art.Small, palette.Muted, w - width - 7, -1, width, h, StringAlignment.Far);
        }

        private void DrawEntry(Graphics g, float w, float h, PanelRow row)
        {
            if (row == null) return;
            Color tone = palette.Tone(row.State);
            PanelArt.Icon(g, row.State.ToString(), row.State == Activity.Idle ? palette.Dim : tone, 18, h / 2, 17);
            string state = row.Finished ? T("Ended", "已结束") :
                row.State == Activity.Unknown ? row.Placement :
                row.State == Activity.Running ? T("Running", "运行中") :
                row.State == Activity.Unread ? T("Unread", "未读") :
                row.State == Activity.Error ? T("Error", "异常") : row.Status;
            string time = row.Duration;
            float right = w - 5;
            if (hasDuration)
            {
                float width = Math.Max(g.MeasureString(time, art.Number).Width + 3, 35);
                PanelArt.Label(g, time, art.Number, palette.Muted, right - width, -1, width, h, StringAlignment.Far);
                right -= width + 10;
            }
            float statusWidth = g.MeasureString(state, art.Small).Width + 4;
            PanelArt.Label(g, state, art.Small, tone, right - statusWidth, -1, statusWidth, h, StringAlignment.Far);
            PanelArt.Label(g, row.Title, art.Title, palette.Ink, 36, -1, right - statusWidth - 44, h);
        }

        private void DrawLight(Graphics g, float w, float h)
        {
            Color tone = light.Enabled ? data.Light ? palette.Primary : palette.Muted : palette.Dim;
            PanelArt.Icon(g, "light", tone, 15, h / 2, 17);
            PanelArt.Label(g, light.AccessibleName, art.Small, tone, 29, -1, w - 40, h);
            if (data.Light) PanelArt.Fill(g, tone, w - 13, h / 2 - 2.5f, 5, 5, 3);
        }

        private void DrawRestore(Graphics g, float w, float h)
        {
            PanelArt.Fill(g, restore.Enabled ? palette.Primary : palette.Subtle, 0, 0, w, h, h / 2);
            PanelArt.Label(g, restore.AccessibleName, art.Body, restore.Enabled ? palette.Background : palette.Dim,
                0, -1, w, h, StringAlignment.Center);
        }

        private void DrawQuota(Graphics g, int y)
        {
            using (var line = new Pen(palette.Border)) g.DrawLine(line, 18, y, PanelWidth - 18, y);
            PanelArt.Label(g, T("Quota left · cached", "最低剩余 · 缓存"), art.Small, palette.Muted, 17, y, 162, 45);
            if (data.FiveHour.HasValue) DrawMeter(g, "5h", data.Weekly.HasValue ? 187 : 293, y + 23, data.FiveHour.Value);
            if (data.Weekly.HasValue) DrawMeter(g, "7d", 293, y + 23, data.Weekly.Value);
        }

        private void DrawMeter(Graphics g, string period, int x, int y, int percent)
        {
            Color color = percent <= 10 ? palette.Red : percent <= 25 ? palette.Amber : palette.Primary;
            using (var track = new Pen(palette.Border, 2.6f)) g.DrawEllipse(track, x, y - 8, 16, 16);
            if (percent > 0)
                using (var arc = new Pen(color, 2.6f)) g.DrawArc(arc, x, y - 8, 16, 16, -90, 3.6f * percent);
            PanelArt.Label(g, period, art.Small, palette.Muted, x + 21, y - 13, 24, 24);
            PanelArt.Label(g, percent + "%", art.Number, palette.Ink, x + 45, y - 13, 44, 24);
        }
    }
}
