using System;
using System.Runtime.InteropServices;

namespace AgyWindowsTray
{
    // The renderer is a COM callback, called synchronously by IDWriteTextLayout.Draw.
    // Its first three methods are inherited from IDWritePixelSnapping.
    [ComVisible(true), Guid("ef8a8135-5cc6-45fe-8825-c5a0724eb819"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDWriteTextRenderer
    {
        [PreserveSig] int IsPixelSnappingDisabled(IntPtr context, out int disabled);
        [PreserveSig] int GetCurrentTransform(IntPtr context, IntPtr matrix);
        [PreserveSig] int GetPixelsPerDip(IntPtr context, out float value);
        [PreserveSig] int DrawGlyphRun(IntPtr context, float x, float y, int measuringMode,
            IntPtr glyphs, IntPtr description, IntPtr effect);
        [PreserveSig] int DrawUnderline(IntPtr context, float x, float y, IntPtr underline, IntPtr effect);
        [PreserveSig] int DrawStrikethrough(IntPtr context, float x, float y, IntPtr strike, IntPtr effect);
        [PreserveSig] int DrawInlineObject(IntPtr context, float x, float y, IntPtr item, int sideways, int rtl, IntPtr effect);
    }

    // Narrow bindings for the Windows SDK dwrite.h and dwrite_1.h interfaces.
    // COM slots are zero based, including the three IUnknown methods.
    internal static class DirectWrite
    {
        [DllImport("dwrite.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int DWriteCreateFactory(int type, ref Guid iid, out IntPtr factory);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        internal static extern bool BitBlt(IntPtr dst, int dx, int dy, int w, int h, IntPtr src, int sx, int sy, uint rop);

        internal const uint Copy = 0x00cc0020; // SRCCOPY

        internal static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1));
        }

        internal static void Release(ref IntPtr value)
        {
            if (value == IntPtr.Zero) return;
            Marshal.Release(value);
            value = IntPtr.Zero;
        }

        internal static T Method<T>(IntPtr instance, int slot) where T : class
        {
            var address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        // IDWriteFactory1
        internal static IntPtr CreateFactory()
        {
            var iid = new Guid("30572f99-dac6-41db-a16e-0486307e606a");
            IntPtr factory;
            Check(DWriteCreateFactory(0, ref iid, out factory));
            return factory;
        }

        private delegate int CustomParams(IntPtr factory, float gamma, float contrast, float grayContrast,
            float clearType, int geometry, int mode, out IntPtr parameters);
        internal static IntPtr CreateParams(IntPtr factory)
        {
            IntPtr parameters;
            // Flat pixel geometry, NATURAL_SYMMETRIC and grayscale avoid subpixel color fringes.
            Check(Method<CustomParams>(factory, 25)(factory, 2.2f, 0, 0, 0, 0, 5, out parameters));
            return parameters;
        }

        private delegate int GetInterop(IntPtr factory, out IntPtr interop);
        private delegate int CreateBitmap(IntPtr interop, IntPtr dc, int width, int height, out IntPtr target);
        private delegate int SetScale(IntPtr target, float scale);
        private delegate int SetOption(IntPtr instance, int value);

        internal static IntPtr CreateSurface(IntPtr factory, IntPtr dc, int width, int height)
        {
            IntPtr interop = IntPtr.Zero, bitmap = IntPtr.Zero, surface = IntPtr.Zero;
            try
            {
                Check(Method<GetInterop>(factory, 17)(factory, out interop));
                Check(Method<CreateBitmap>(interop, 7)(interop, dc, width, height, out bitmap));
                var iid = new Guid("791e8298-3ef3-4230-9880-c9bdecc42064"); // IDWriteBitmapRenderTarget1
                Check(Marshal.QueryInterface(bitmap, ref iid, out surface));
                Check(Method<SetScale>(surface, 6)(surface, 1f)); // Coordinates already in device pixels
                Check(Method<SetOption>(surface, 12)(surface, 1)); // DWRITE_TEXT_ANTIALIAS_MODE_GRAYSCALE
                return surface;
            }
            catch { Release(ref surface); throw; }
            finally { Release(ref bitmap); Release(ref interop); }
        }

        // IDWriteTextFormat
        [StructLayout(LayoutKind.Sequential)]
        private struct Trimming { internal int Granularity, Delimiter, Count; }
        private delegate int CreateFormat(IntPtr factory, [MarshalAs(UnmanagedType.LPWStr)] string family,
            IntPtr collection, int weight, int style, int stretch, float size,
            [MarshalAs(UnmanagedType.LPWStr)] string locale, out IntPtr format);
        private delegate int CreateSign(IntPtr factory, IntPtr format, out IntPtr sign);
        private delegate int SetTrimming(IntPtr format, ref Trimming trimming, IntPtr sign);

        internal static IntPtr CreateTextFormat(IntPtr factory, string family, float size)
        {
            IntPtr format = IntPtr.Zero, sign = IntPtr.Zero;
            try
            {
                bool semibold = family == "Segoe UI Semibold";
                Check(Method<CreateFormat>(factory, 15)(factory, semibold ? "Segoe UI" : family,
                    IntPtr.Zero, semibold ? 600 : 400, 0, 5, size, Program.Chinese ? "zh-CN" : "en-US", out format));
                Check(Method<SetOption>(format, 4)(format, 2)); // Center vertically
                Check(Method<SetOption>(format, 5)(format, 1)); // Single line
                Check(Method<CreateSign>(factory, 20)(factory, format, out sign));
                var trimming = new Trimming { Granularity = 1 }; // Character ellipsis
                Check(Method<SetTrimming>(format, 9)(format, ref trimming, sign));
                return format;
            }
            catch { Release(ref format); throw; }
            finally { Release(ref sign); }
        }

        private delegate int CreateLayout(IntPtr factory, [MarshalAs(UnmanagedType.LPWStr)] string value,
            int length, IntPtr format, float width, float height, out IntPtr layout);
        private delegate int DrawLayout(IntPtr layout, IntPtr context, IDWriteTextRenderer renderer, float x, float y);

        internal static void Draw(IntPtr factory, IntPtr format, string text, int width, int height,
            int alignment, IDWriteTextRenderer renderer)
        {
            IntPtr layout = IntPtr.Zero;
            try
            {
                Check(Method<SetOption>(format, 3)(format, alignment));
                Check(Method<CreateLayout>(factory, 18)(factory, text, text.Length, format, width, height, out layout));
                // IDWriteTextLayout inherits all 25 IDWriteTextFormat methods.
                Check(Method<DrawLayout>(layout, 58)(layout, IntPtr.Zero, renderer, 0, 0));
            }
            finally { Release(ref layout); }
        }

        internal delegate IntPtr GetMemoryDC(IntPtr target);
        internal delegate int GetTransform(IntPtr target, IntPtr transform);
        internal delegate int DrawGlyphs(IntPtr target, float x, float y, int mode, IntPtr glyphs,
            IntPtr parameters, int color, IntPtr bounds);
        internal delegate int DrawInline(IntPtr item, IntPtr context, IDWriteTextRenderer renderer,
            float x, float y, int sideways, int rtl, IntPtr effect);
    }
}
