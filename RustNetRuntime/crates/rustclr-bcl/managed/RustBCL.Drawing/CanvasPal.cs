using System.Runtime.CompilerServices;

namespace System.Drawing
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
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] CharacterRanges(int font, string text, float size, float[] place, int[] ranges);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathBounds(float[] path);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool PathContains(float[] path, float x, float y, bool evenOdd);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathTransform(float[] path, float[] xf);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathWiden(float[] path, float[] stroke, float[] xf);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern float[] PathFlatten(float[] path, float tolerance);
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
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool LockOut(int[] px, int w, int h, int rx, int ry, int rw, int rh, IntPtr dst, int stride, int format);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool LockIn(IntPtr src, int stride, int[] px, int w, int h, int rx, int ry, int rw, int rh, int format);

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

    /// <summary>A float command stream under construction (see geom.rs).</summary>
    internal sealed class PathBuffer
    {
        internal float[] Data = new float[32];
        internal int Count;

        internal void Add(float v)
        {
            if (Count == Data.Length) Array.Resize(ref Data, Data.Length * 2);
            Data[Count++] = v;
        }
        internal void Add(float a, float b) { Add(a); Add(b); }
        internal void Add(float a, float b, float c) { Add(a); Add(b); Add(c); }
        internal void MoveTo(float x, float y) { Add(0, x, y); }
        internal void LineTo(float x, float y) { Add(1, x, y); }
        internal void CubicTo(float a, float b, float c, float d, float e, float f) { Add(3, a, b); Add(c, d, e); Add(f); }
        internal void Close() { Add(4); }
        internal void Oval(float x, float y, float w, float h) { Add(5, x, y); Add(w, h); }
        internal void Rect(float x, float y, float w, float h) { Add(7, x, y); Add(w, h); }
        internal void Arc(float x, float y, float w, float h, float start, float sweep, bool connect) { Add(6, x, y); Add(w, h, start); Add(sweep, connect ? 1 : 0); }
        internal void Pie(float x, float y, float w, float h, float start, float sweep) { Add(12, x, y); Add(w, h, start); Add(sweep); }
        internal void Clear() { Count = 0; }
        internal void Append(float[] cmds) { if (cmds != null) for (int i = 0; i < cmds.Length; i++) Add(cmds[i]); }

        internal float[] ToArray()
        {
            float[] r = new float[Count];
            Array.Copy(Data, r, Count);
            return r;
        }

        internal static float[] Of(Action<PathBuffer> build)
        {
            PathBuffer p = new PathBuffer();
            build(p);
            return p.ToArray();
        }
    }
}
