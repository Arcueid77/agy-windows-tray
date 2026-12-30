using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AgyWindowsTray
{
    // The bridge sends only six RRGGBB values, in this order. Derive the
    // translucent surfaces locally, never evaluate arbitrary CSS in the helper.
    internal sealed class PanelTheme
    {
        internal const string DefaultDark = "1A1B26A9B1D67AA2F77AAE66F3C949DE5555";
        internal const string DefaultLight = "FFFFFF232733265CCA428553AB7200C4413B";
        internal readonly Color Background, Ink, Primary, Green, Amber, Red, Muted, Dim, Border, Subtle, Hover, Selected;
        internal readonly string Key;

        internal static string Fallback()
        {
            try
            {
                object style = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0);
                return Object.Equals(style, 1) ? DefaultLight : DefaultDark;
            }
            catch (System.Security.SecurityException) { return DefaultDark; }
            catch (UnauthorizedAccessException) { return DefaultDark; }
            catch (System.IO.IOException) { return DefaultDark; }
        }

        internal static Color Mix(Color from, Color to, double amount)
        {
            return Color.FromArgb((int)Math.Round(from.R + (to.R - from.R) * amount),
                (int)Math.Round(from.G + (to.G - from.G) * amount), (int)Math.Round(from.B + (to.B - from.B) * amount));
        }

        private static double Channel(int value)
        {
            double v = value / 255.0;
            return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        }

        private static double Luminance(Color value)
        {
            return .2126 * Channel(value.R) + .7152 * Channel(value.G) + .0722 * Channel(value.B);
        }

        private static double Contrast(Color first, Color second)
        {
            double a = Luminance(first), b = Luminance(second);
            return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
        }

        private Color Legible(Color color, double ratio)
        {
            for (int i = 0; i < 12 && Contrast(Background, color) < ratio; i++)
                color = Mix(color, Ink, .18);
            return color;
        }

        internal PanelTheme(string key)
        {
            int[] raw = new int[6];
            if (key == null || key.Length != 36) throw new ArgumentException("Invalid panel colors");
            for (int i = 0; i < raw.Length; i++)
                if (!Int32.TryParse(key.Substring(i * 6, 6), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out raw[i])) throw new ArgumentException("Invalid RGB");
            Key = key;
            Background = Color.FromArgb(unchecked((int)0xff000000) | raw[0]);
            Ink = Color.FromArgb(unchecked((int)0xff000000) | raw[1]);
            if (Contrast(Background, Ink) < 4.5) throw new ArgumentException("Insufficient contrast");
            Primary = Legible(Color.FromArgb(unchecked((int)0xff000000) | raw[2]), 4.5);
            Green = Color.FromArgb(unchecked((int)0xff000000) | raw[3]);
            Amber = Color.FromArgb(unchecked((int)0xff000000) | raw[4]);
            Red = Color.FromArgb(unchecked((int)0xff000000) | raw[5]);
            Muted = Legible(Mix(Background, Ink, .81), 4.5);
            Dim = Legible(Mix(Background, Ink, .64), 3.2);
            Color edge = Luminance(Background) < .4 ? Color.White : Color.Black;
            Border = Mix(Background, edge, .095);
            Subtle = Mix(Background, edge, .048);
            Hover = Mix(Background, edge, .075);
            Selected = Mix(Background, Primary, .145);
        }

        internal Color Tone(Activity state)
        {
            switch (state)
            {
                case Activity.Error: return Legible(Red, 4.5);
                case Activity.Waiting: return Legible(Amber, 4.5);
                case Activity.Running: return Primary;
                case Activity.Unread: return Legible(Green, 4.5);
                default: return Muted;
            }
        }
    }

    // All geometry is in 96-DPI units. The form and its buttons share the same scale.
    internal sealed class PanelArt : IDisposable
    {
        private static readonly string Family = Program.Chinese ? "Microsoft YaHei UI" : "Segoe UI";
        internal readonly Font Brand = new Font("Segoe UI Semibold", 17.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly Font SettingsTitle = new Font(Program.Chinese ? Family : "Segoe UI Semibold", 17.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly Font Title = new Font(Program.Chinese ? Family : "Segoe UI Semibold", 14.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly Font Body = new Font(Family, 14, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly Font Small = new Font(Family, 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        internal readonly Font Number = new Font("Segoe UI Semibold", 13, FontStyle.Regular, GraphicsUnit.Pixel);

        internal static void Prepare(Graphics g, float scale)
        {
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        internal static GraphicsPath Curve(float x, float y, float w, float h, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Min(w, h), 2 * radius);
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Fill(Graphics g, Color color, float x, float y, float w, float h, float radius)
        {
            if (w <= 0 || h <= 0) return;
            using (var path = Curve(x, y, w, h, radius))
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
        }

        private readonly PanelText renderer = new PanelText();

        internal void Label(Graphics g, string text, Font font, Color color,
            float x, float y, float w, float h, StringAlignment align = StringAlignment.Near)
        {
            if (w <= 0 || h <= 0 || String.IsNullOrEmpty(text)) return;
            var bounds = new RectangleF(x, y, w, h);
            if (renderer.TryDraw(g, text, font, color, bounds, align)) return;
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.LineAlignment = StringAlignment.Center;
                format.Alignment = align;
                g.DrawString(text, font, brush, bounds, format);
            }
        }

        internal static void BrandMark(Graphics g, float x, float y)
        {
            using (var brush = new LinearGradientBrush(new PointF(x, y), new PointF(x + 2, y + 24), Color.White, Color.DodgerBlue))
            using (var path = new GraphicsPath())
            {
                brush.InterpolationColors = new ColorBlend {
                    Colors = new[] { Color.FromArgb(255, 105, 89), Color.FromArgb(255, 205, 87), Color.FromArgb(102, 216, 165), Color.FromArgb(69, 150, 255) },
                    Positions = new[] { 0f, .28f, .48f, 1f }
                };
                path.AddBezier(x + 1, y + 22, x + 6, y + 18, x + 6, y + 2, x + 13, y + 2);
                path.AddBezier(x + 13, y + 2, x + 20, y + 2, x + 20, y + 18, x + 25, y + 22);
                path.AddBezier(x + 25, y + 22, x + 20, y + 26, x + 17, y + 12, x + 13, y + 12);
                path.AddBezier(x + 13, y + 12, x + 9, y + 12, x + 6, y + 26, x + 1, y + 22);
                g.FillPath(brush, path);
            }
        }

        // Small, font-independent outlines keep controls legible on Windows 10 too.
        internal static void Icon(Graphics g, string name, Color color, float x, float y, float size)
        {
            var saved = g.Save();
            g.TranslateTransform(x - size / 2, y - size / 2);
            g.ScaleTransform(size / 24, size / 24);
            using (var p = new Pen(color, 1.85f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (name)
                {
                    case "bell":
                    case "quiet":
                        g.DrawBezier(p, 3, 17, 8, 12, 2, 4, 12, 3);
                        g.DrawBezier(p, 12, 3, 22, 4, 16, 12, 21, 17);
                        g.DrawLine(p, 3, 17, 21, 17);
                        g.DrawArc(p, 10, 18, 4, 3, 15, 150);
                        if (name == "quiet") g.DrawLine(p, 2, 2, 22, 22);
                        break;
                    case "more":
                        using (var brush = new SolidBrush(color))
                            for (int i = 0; i < 3; ++i) g.FillEllipse(brush, 2 + 8 * i, 10, 4, 4);
                        break;
                    case "forward":
                        g.DrawLines(p, new[] { new Point(9,5), new Point(16,12), new Point(9,19) });
                        break;
                    case "power":
                        g.DrawArc(p, 3, 4, 18, 18, -55, 290);
                        g.DrawLine(p, 12, 2, 12, 11);
                        break;
                    case "settings":
                        g.DrawPolygon(p, new[] {
                            new PointF(10,2), new PointF(14,2), new PointF(14.8f,4.8f), new PointF(17,6.1f),
                            new PointF(19.9f,5.4f), new PointF(21.9f,8.8f), new PointF(19.8f,10.8f), new PointF(19.8f,13.2f),
                            new PointF(21.9f,15.2f), new PointF(19.9f,18.6f), new PointF(17,17.9f), new PointF(14.8f,19.2f),
                            new PointF(14,22), new PointF(10,22), new PointF(9.2f,19.2f), new PointF(7,17.9f),
                            new PointF(4.1f,18.6f), new PointF(2.1f,15.2f), new PointF(4.2f,13.2f), new PointF(4.2f,10.8f),
                            new PointF(2.1f,8.8f), new PointF(4.1f,5.4f), new PointF(7,6.1f), new PointF(9.2f,4.8f)
                        });
                        g.DrawEllipse(p, 9, 9, 6, 6);
                        break;
                    case "back":
                        g.DrawLines(p, new[] { new Point(11,5), new Point(4,12), new Point(11,19) });
                        g.DrawLine(p, 4, 12, 20, 12);
                        break;
                    case "search":
                        g.DrawEllipse(p, 3, 3, 13, 13);
                        g.DrawLine(p, 14.5f, 14.5f, 21, 21);
                        break;
                    case "sort":
                        g.DrawLines(p, new[] { new Point(3,8), new Point(7,4), new Point(11,8) });
                        g.DrawLine(p, 7, 5, 7, 20);
                        g.DrawLines(p, new[] { new Point(13,16), new Point(17,20), new Point(21,16) });
                        g.DrawLine(p, 17, 19, 17, 4);
                        break;
                    case "clear":
                        g.DrawLine(p, 6, 6, 18, 18);
                        g.DrawLine(p, 18, 6, 6, 18);
                        break;
                    case "eye":
                    case "hidden":
                        g.DrawBezier(p, 1.5f, 12, 7, 2, 17, 2, 22.5f, 12);
                        g.DrawBezier(p, 1.5f, 12, 7, 22, 17, 22, 22.5f, 12);
                        g.DrawEllipse(p, 9, 9, 6, 6);
                        if (name == "hidden") g.DrawLine(p, 3, 3, 21, 21);
                        break;
                    case "light":
                        g.DrawBezier(p, 5, 18, 3, 9, 14, 0, 21, 3);
                        g.DrawBezier(p, 21, 3, 22, 13, 13, 21, 5, 18);
                        g.DrawLine(p, 2.5f, 21, 14, 9.5f);
                        g.DrawLine(p, 9, 14.5f, 16, 14.5f);
                        break;
                    case "Running":
                        p.Width = 2.8f;
                        g.DrawArc(p, 3, 3, 18, 18, -65, 248);
                        break;
                    case "Error":
                        g.DrawEllipse(p, 2, 2, 20, 20);
                        g.DrawLine(p, 12, 7, 12, 12.5f);
                        g.DrawLine(p, 12, 16, 12, 16.4f);
                        break;
                    case "Unread":
                        using (var brush = new SolidBrush(color)) g.FillEllipse(brush, 5, 5, 14, 14);
                        break;
                    case "Idle":
                        g.DrawEllipse(p, 6, 6, 12, 12);
                        break;
                    case "Waiting":
                        g.DrawEllipse(p, 2.5f, 2.5f, 19, 19);
                        g.DrawLine(p, 9.5f, 9, 9.5f, 15);
                        g.DrawLine(p, 14.5f, 9, 14.5f, 15);
                        break;
                    default:
                        using (var box = Curve(2, 4, 20, 16, 3)) g.DrawPath(p, box);
                        g.DrawLine(p, 3, 9, 21, 9);
                        break;
                }
            }
            g.Restore(saved);
        }

        public void Dispose()
        {
            renderer.Dispose();
            Brand.Dispose();
            SettingsTitle.Dispose();
            Title.Dispose();
            Body.Dispose();
            Small.Dispose();
            Number.Dispose();
        }
    }

    // Keep real native button semantics, Tab focus and accessible names for all actions.
    internal sealed class PanelButton : Button
    {
        private bool hot;
        internal bool Hot { get { return hot; } }
        internal float Factor;
        internal bool Selected, Tonal;
        internal PanelTheme Palette;
        internal Action<Graphics, float, float> Render;
        internal PanelRow Row;

        internal PanelButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            UseMnemonic = false;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnVisibleChanged(EventArgs e) { hot = false; base.OnVisibleChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            // Flat buttons are opaque. WinForms can lend the same buffer to the
            // next button without painting its background first.
            g.Clear(BackColor);
            var saved = g.Save();
            float w = Width / Factor, h = Height / Factor;
            PanelArt.Prepare(g, Factor);
            if (Selected || (hot && Enabled) || Tonal)
                PanelArt.Fill(g, Selected ? Palette.Selected : hot && Enabled ? Palette.Hover : Palette.Subtle, 0, 0, w, h, 9);
            if (Focused && ShowFocusCues)
            {
                using (var path = PanelArt.Curve(1, 1, w - 2, h - 2, 8))
                using (var pen = new Pen(Palette.Primary, 1.5f)) g.DrawPath(pen, path);
            }
            Render(g, w, h);
            g.Restore(saved);
        }
    }
}
