using System;
using System.Runtime.CompilerServices;

namespace SkiaSharp
{
    /// <summary>
    /// The rustclr-canvas natives (crates/rustclr-bcl/src/drawing.rs). Pixels
    /// are premultiplied RGBA words; colours crossing here are 0xAARRGGBB.
    /// Paths are float command streams (see rustclr-canvas geom.rs).
    /// </summary>
    internal static class CanvasPal
    {
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool Fill(int[] px, int w, int h, float[] path, bool evenOdd, float[] xf, float[] paint, int[] colors, int[] image, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool Stroke(int[] px, int w, int h, float[] path, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Clear(int[] px, int w, int h, int argb);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void ClearMasked(int[] px, int w, int h, int argb, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool DrawImage(int[] px, int w, int h, int[] src, int sw, int sh, float[] rects, float[] xf, float opacity, int quality, int blend, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Mask(int w, int h, byte[] existing, float[] path, bool evenOdd, float[] xf, bool aa, int op);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void CopyRect(int[] src, int sw, int sh, int[] dst, int dw, int dh, int sx, int sy, int w, int h, int dx, int dy);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Font(string family, int style);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string FontFamily(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] FontMetrics(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] MeasureText(int font, string text, float size, float maxWidth);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool DrawText(int[] px, int w, int h, int font, string text, float size, float[] place, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] TextPath(int font, string text, float size, float[] place);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] Advances(int font, string text, float size);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathBounds(float[] path);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool PathContains(float[] path, float x, float y, bool evenOdd);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathTransform(float[] path, float[] xf);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathWiden(float[] path, float[] stroke, float[] xf);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathFlatten(float[] path, float tolerance);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathOp(float[] a, bool aEvenOdd, float[] b, bool bEvenOdd, int op, float tolerance);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathEffect(float[] path, float[] effect);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool Noise(int[] px, int w, int h, int x0, int y0, int x1, int y1, float[] xf, float[] spec);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int SkslCompile(string source);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string SkslError();
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string SkslInfo(int id);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string SkslShade(int id, int[] px, int w, int h, int x0, int y0, int x1, int y1, float[] xf, float[] uniforms, int[] children);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string SkslFilter(int id, int[] px, int count, float[] uniforms);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string SkslBlend(int id, int[] src, int[] dst, int count, float[] uniforms);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool ColorTable(int[] px, int count, byte[] tables);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Zlib(byte[] data);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string PdfPath(float[] path, float[] xf, int decimals);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Plane(int[] px, bool alpha);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long PictureKey(int[] px);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] TextGlyphs(int font, string text, float size, float[] place);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int[] GlyphCharacters(int font, int[] glyphs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] FontSubset(int font, int[] glyphs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int FontKind(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool Morphology(int[] px, int w, int h, int rx, int ry, bool dilate);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long ImageInfo(byte[] data);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool ImageDecode(byte[] data, int frame, int[] px);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int ImageFrameDelay(byte[] data, int frame);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int ImageFormat(byte[] data);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] ImageEncode(int[] px, int w, int h, int format, int quality);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void ToArgb(int[] px, int[] argb, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void FromArgb(int[] argb, int[] px, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Recolor(int[] px, int count, int from, int to, int tolerance);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void ColorMatrix(int[] px, int count, float[] m);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Blur(int[] px, int w, int h, float sigmaX, float sigmaY);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int FontData(byte[] data, string family, int style);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int[] FontUnits(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int GlyphIndex(int font, int codepoint);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int[] GlyphAdvances(int font, int[] glyphs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int[] GlyphBounds(int font, int glyph);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Kerning(int font, int left, int right);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] FontTable(int font, int tag);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int[] FontTableTags(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] FontBytes(int font);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] GlyphsPath(int font, int[] glyphs, float[] positions, float size);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern IntPtr Memory(int bytes);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool PixelsToPtr(int[] px, int w, int h, IntPtr dst, int rowBytes, int bgra);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool PtrToPixels(IntPtr src, int rowBytes, int[] px, int w, int h, int bgra);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool BytesToPtr(byte[] src, int offset, int count, IntPtr dst);

        static readonly int[] NoUnits = { 2048, 1900, -500, 0, 65535, -200, 100, 600, 100, 1400, 1000, 400, 0 };
        /// <summary>FontUnits with a stand-in when there is no font at all.</summary>
        internal static int[] Units(int font) => FontUnits(font) ?? NoUnits;

        // Surfaces on a GPU (rustclr-bcl/src/gpu.rs); false = not one for it.
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string GpuName();
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int GpuOpen(int w, int h);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void GpuClose(int id);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuClear(int id, int argb);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuDraw(int id, float[] path, bool evenOdd, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, float blur, int[] clip, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuText(int id, int font, string text, float size, float[] place, float[] xf, float[] paint, int[] colors, int[] clip, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuPicture(int id, int[] src, int sw, int sh, float[] rects, float[] xf, float opacity, int quality, int[] clip, byte[] mask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuLayer(int id, int[] px, float opacity, int[] clip);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuRead(int id, int[] px);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuFlush(int id);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool GpuPresent(int id, int window, int x, int y);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int GpuCount(int what);

        /// <summary>0xAARRGGBB -> premultiplied word (managed; for single pixels).</summary>
        internal static int Premul(uint argb)
        {
            uint a = argb >> 24, r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
            r = (r * a + 127) / 255; g = (g * a + 127) / 255; b = (b * a + 127) / 255;
            return (int)(a << 24 | b << 16 | g << 8 | r);
        }

        /// <summary>Premultiplied word -> 0xAARRGGBB.</summary>
        internal static uint Unpremul(int px)
        {
            uint p = (uint)px;
            uint r = p & 0xFF, g = (p >> 8) & 0xFF, b = (p >> 16) & 0xFF, a = p >> 24;
            if (a == 0) return 0;
            if (a == 255) return 0xFF000000 | r << 16 | g << 8 | b;
            r = Math.Min(255u, (r * 255 + a / 2) / a); g = Math.Min(255u, (g * 255 + a / 2) / a); b = Math.Min(255u, (b * 255 + a / 2) / a);
            return a << 24 | r << 16 | g << 8 | b;
        }
    }
}
