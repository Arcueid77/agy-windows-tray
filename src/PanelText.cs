using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace AgyWindowsTray
{
    // Owned by one tray panel on its UI thread. Reuse the bitmap and the panel's
    // formats, never retain layouts containing window titles or search results.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class PanelText : IDWriteTextRenderer, IDisposable
    {
        private readonly Dictionary<Font, IntPtr> formats = new Dictionary<Font, IntPtr>();
        private IntPtr factory, parameters, surface, memory;
        private int width, height, ink;
        private float scale;
        private bool disabled;
        private DirectWrite.DrawGlyphs drawGlyphs;
        private DirectWrite.GetTransform getTransform;

        internal bool TryDraw(Graphics g, string text, Font font, Color color, RectangleF bounds, StringAlignment align)
        {
            if (disabled || color.A != 255) return false;
            if (!g.IsVisible(bounds)) return true;
            var corners = new[] { bounds.Location, new PointF(bounds.Right, bounds.Bottom) };
            // GetHdc already includes the child viewport origin during WM_PRINT.
            // Apply the panel's DPI scale and scrolling exactly once.
            using (var transform = g.Transform) transform.TransformPoints(corners);
            float factor = (corners[1].Y - corners[0].Y) / bounds.Height;
            var rect = Rectangle.FromLTRB((int)Math.Round(corners[0].X), (int)Math.Round(corners[0].Y),
                (int)Math.Round(corners[1].X), (int)Math.Round(corners[1].Y));
            // Match DrawString's side bearings, including centered and trailing labels.
            rect.Inflate(-(int)Math.Round(font.Size * factor / 6), 0);
            if (rect.Width <= 0 || rect.Height <= 0) return false;
            try
            {
                if (factory == IntPtr.Zero)
                {
                    factory = DirectWrite.CreateFactory();
                    parameters = DirectWrite.CreateParams(factory);
                }
                if (Math.Abs(scale - factor) > .0001f)
                {
                    ResetScale();
                    scale = factor;
                }
                IntPtr format;
                if (!formats.TryGetValue(font, out format))
                {
                    format = DirectWrite.CreateTextFormat(factory, font.Name, font.Size * scale);
                    formats.Add(font, format);
                }
                var dc = g.GetHdc();
                try
                {
                    EnsureSurface(dc, rect.Width, rect.Height);
                    // Composite against the actual background (hover, focus, quota or selected row).
                    if (!DirectWrite.BitBlt(memory, 0, 0, rect.Width, rect.Height, dc, rect.X, rect.Y, DirectWrite.Copy))
                        return false;
                    ink = ColorTranslator.ToWin32(color);
                    int alignment = align == StringAlignment.Center ? 2 : align == StringAlignment.Far ? 1 : 0;
                    DirectWrite.Draw(factory, format, text, rect.Width, rect.Height, alignment, this);
                    return DirectWrite.BitBlt(dc, rect.X, rect.Y, rect.Width, rect.Height, memory, 0, 0, DirectWrite.Copy);
                }
                finally { g.ReleaseHdc(dc); }
            }
            catch (Exception ex)
            {
                if (!(ex is ExternalException || ex is DllNotFoundException || ex is EntryPointNotFoundException ||
                    ex is InvalidCastException || ex is ArgumentException || ex is NotSupportedException)) throw;
                // Keep every tray action usable even when DirectWrite is unavailable.
                Dispose();
                return false;
            }
        }

        private void EnsureSurface(IntPtr dc, int w, int h)
        {
            if (surface != IntPtr.Zero && width >= w && height >= h) return;
            DirectWrite.Release(ref surface);
            width = Math.Max(w, width);
            height = Math.Max(h, height);
            surface = DirectWrite.CreateSurface(factory, dc, width, height);
            drawGlyphs = DirectWrite.Method<DirectWrite.DrawGlyphs>(surface, 3);
            getTransform = DirectWrite.Method<DirectWrite.GetTransform>(surface, 7);
            memory = DirectWrite.Method<DirectWrite.GetMemoryDC>(surface, 4)(surface);
        }

        int IDWriteTextRenderer.IsPixelSnappingDisabled(IntPtr context, out int value) { value = 0; return 0; }
        int IDWriteTextRenderer.GetCurrentTransform(IntPtr context, IntPtr matrix) { return getTransform(surface, matrix); }
        int IDWriteTextRenderer.GetPixelsPerDip(IntPtr context, out float value) { value = 1; return 0; }
        int IDWriteTextRenderer.DrawGlyphRun(IntPtr context, float x, float y, int mode,
            IntPtr glyphs, IntPtr description, IntPtr effect)
        {
            return drawGlyphs(surface, x, y, mode, glyphs, parameters, ink, IntPtr.Zero);
        }
        int IDWriteTextRenderer.DrawInlineObject(IntPtr context, float x, float y, IntPtr item, int sideways, int rtl, IntPtr effect)
        {
            // DirectWrite supplies the ellipsis as an inline object.
            return DirectWrite.Method<DirectWrite.DrawInline>(item, 3)(item, context, this, x, y, sideways, rtl, effect);
        }
        int IDWriteTextRenderer.DrawUnderline(IntPtr context, float x, float y, IntPtr line, IntPtr effect) { return 0; }
        int IDWriteTextRenderer.DrawStrikethrough(IntPtr context, float x, float y, IntPtr line, IntPtr effect) { return 0; }

        private void ResetScale()
        {
            foreach (var format in formats.Values) Marshal.Release(format);
            formats.Clear();
            DirectWrite.Release(ref surface);
            width = height = 0;
            memory = IntPtr.Zero;
        }

        public void Dispose()
        {
            disabled = true;
            ResetScale();
            DirectWrite.Release(ref parameters);
            DirectWrite.Release(ref factory);
        }
    }
}
