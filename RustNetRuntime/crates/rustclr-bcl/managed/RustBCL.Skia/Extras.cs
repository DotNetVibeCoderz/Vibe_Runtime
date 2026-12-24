using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

// The SkiaSharp surface a UI toolkit (Avalonia.Skia) reaches beyond plain
// drawing: text blobs of shaped glyph ids, streams, codecs, pictures, path
// measuring, pixmaps, and the GPU types, which exist so the toolkit links
// and report "no GPU" (every GR factory returns null, so it stays on the
// raster path).

namespace SkiaSharp
{
    // -- text blobs ------------------------------------------------------------

    public class SKRunBuffer
    {
        internal readonly ushort[] Glyphs;
        internal SKRunBuffer(int count) { Glyphs = new ushort[count]; }
        public int Size => Glyphs.Length;
        public Span<ushort> GetGlyphSpan() => Glyphs;
        public void SetGlyphs(ReadOnlySpan<ushort> glyphs) => glyphs.CopyTo(Glyphs);
        public void SetGlyphs(ushort[] glyphs) => SetGlyphs(new ReadOnlySpan<ushort>(glyphs));
    }

    public sealed class SKHorizontalRunBuffer : SKRunBuffer
    {
        internal readonly float[] Xs;
        internal SKHorizontalRunBuffer(int count) : base(count) { Xs = new float[count]; }
        public Span<float> GetPositionSpan() => Xs;
        public void SetPositions(ReadOnlySpan<float> positions) => positions.CopyTo(Xs);
    }

    public sealed class SKPositionedRunBuffer : SKRunBuffer
    {
        internal readonly SKPoint[] Positions;
        internal SKPositionedRunBuffer(int count) : base(count) { Positions = new SKPoint[count]; }
        public Span<SKPoint> GetPositionSpan() => Positions;
        public void SetPositions(ReadOnlySpan<SKPoint> positions) => positions.CopyTo(Positions);
        public void SetPositions(SKPoint[] positions) => SetPositions(new ReadOnlySpan<SKPoint>(positions));
    }

    /// <summary>One run of a text blob: a font, glyph ids, and their positions
    /// relative to the blob's origin.</summary>
    internal sealed class TextRun
    {
        internal SKFont Font;
        internal SKRunBuffer Buffer;
        internal float X, Y;

        internal SKPoint[] Points()
        {
            int n = Buffer.Glyphs.Length;
            SKPoint[] p = new SKPoint[n];
            if (Buffer is SKPositionedRunBuffer pos) { for (int i = 0; i < n; i++) p[i] = new SKPoint(X + pos.Positions[i].X, Y + pos.Positions[i].Y); }
            else if (Buffer is SKHorizontalRunBuffer h) { for (int i = 0; i < n; i++) p[i] = new SKPoint(X + h.Xs[i], Y); }
            else
            {
                float[] w = Font.GetGlyphWidths(Buffer.Glyphs);
                float x = X;
                for (int i = 0; i < n; i++) { p[i] = new SKPoint(x, Y); x += w[i]; }
            }
            return p;
        }
    }

    public sealed class SKTextBlob : SKObject
    {
        internal readonly List<TextRun> Runs;
        internal SKTextBlob(List<TextRun> runs) { Runs = runs; UniqueId = ++ids; }
        static uint ids;

        public uint UniqueId { get; }
        public SKRect Bounds
        {
            get
            {
                SKRect r = SKRect.Empty;
                bool any = false;
                foreach (TextRun run in Runs)
                {
                    SKFontMetrics m = run.Font.Metrics;
                    SKPoint[] p = run.Points();
                    if (p.Length == 0) continue;
                    float right = p[p.Length - 1].X + run.Font.GetGlyphWidth(run.Buffer.Glyphs[p.Length - 1]);
                    SKRect b = new SKRect(p[0].X, p[0].Y + m.Ascent, right, p[0].Y + m.Descent);
                    r = any ? SKRect.Union(r, b) : b;
                    any = true;
                }
                return r;
            }
        }

        public static SKTextBlob Create(string text, SKFont font, SKPoint origin = default)
        {
            if (string.IsNullOrEmpty(text) || font == null) return null;
            var builder = new SKTextBlobBuilder();
            ushort[] glyphs = font.GetGlyphs(text);
            SKRunBuffer run = builder.AllocateRun(font, glyphs.Length, origin.X, origin.Y);
            run.SetGlyphs(glyphs);
            return builder.Build();
        }
        public static SKTextBlob CreatePositioned(string text, SKFont font, SKPoint[] positions)
        {
            if (string.IsNullOrEmpty(text) || font == null) return null;
            var builder = new SKTextBlobBuilder();
            ushort[] glyphs = font.GetGlyphs(text);
            SKPositionedRunBuffer run = builder.AllocatePositionedRun(font, glyphs.Length);
            run.SetGlyphs(glyphs);
            run.SetPositions(positions);
            return builder.Build();
        }

        /// <summary>Where the glyphs cross a horizontal band (underlines skip
        /// descenders with this). Not computed: no intercepts.</summary>
        public float[] GetIntercepts(float upperBounds, float lowerBounds, SKPaint paint = null) => new float[0];
        public int CountIntercepts(float upperBounds, float lowerBounds, SKPaint paint = null) => 0;

        /// <summary>The whole blob as path commands at (x, y).</summary>
        internal float[] Path(float x, float y)
        {
            var all = new List<float>();
            foreach (TextRun run in Runs)
            {
                SKPoint[] p = run.Points();
                all.AddRange(run.Font.GlyphsPath(run.Buffer.Glyphs, p, x, y));
            }
            return all.ToArray();
        }
    }

    public sealed class SKTextBlobBuilder : SKObject
    {
        List<TextRun> runs = new List<TextRun>();

        public SKTextBlob Build()
        {
            if (runs.Count == 0) return null;
            var blob = new SKTextBlob(runs);
            runs = new List<TextRun>();
            return blob;
        }

        static SKFont Copy(SKFont f) => new SKFont(f.Typeface, f.Size, f.ScaleX, f.SkewX) { Embolden = f.Embolden, Edging = f.Edging, Subpixel = f.Subpixel, LinearMetrics = f.LinearMetrics, Hinting = f.Hinting };

        public SKRunBuffer AllocateRun(SKFont font, int count, float x, float y, SKRect? bounds = null)
        {
            var b = new SKRunBuffer(count);
            runs.Add(new TextRun { Font = Copy(font), Buffer = b, X = x, Y = y });
            return b;
        }
        public SKHorizontalRunBuffer AllocateHorizontalRun(SKFont font, int count, float y, SKRect? bounds = null)
        {
            var b = new SKHorizontalRunBuffer(count);
            runs.Add(new TextRun { Font = Copy(font), Buffer = b, Y = y });
            return b;
        }
        public SKPositionedRunBuffer AllocatePositionedRun(SKFont font, int count, SKRect? bounds = null)
        {
            var b = new SKPositionedRunBuffer(count);
            runs.Add(new TextRun { Font = Copy(font), Buffer = b });
            return b;
        }
        public void AddRun(ReadOnlySpan<ushort> glyphs, SKFont font, float x = 0, float y = 0) => AllocateRun(font, glyphs.Length, x, y).SetGlyphs(glyphs);
        public void AddPositionedRun(ReadOnlySpan<ushort> glyphs, SKFont font, ReadOnlySpan<SKPoint> positions)
        {
            SKPositionedRunBuffer b = AllocatePositionedRun(font, glyphs.Length);
            b.SetGlyphs(glyphs);
            b.SetPositions(positions);
        }
    }

    public sealed class SKFontStyleSet : SKObject, IEnumerable<SKFontStyle>, IReadOnlyCollection<SKFontStyle>, IReadOnlyList<SKFontStyle>
    {
        readonly string family;
        readonly List<SKFontStyle> styles = new List<SKFontStyle> { SKFontStyle.Normal, SKFontStyle.Bold, SKFontStyle.Italic, SKFontStyle.BoldItalic };
        internal SKFontStyleSet(string family) { this.family = family ?? "sans-serif"; }
        public int Count => styles.Count;
        public SKFontStyle this[int index] => styles[index];
        public string GetStyleName(int index) => index switch { 0 => "Regular", 1 => "Bold", 2 => "Italic", _ => "Bold Italic" };
        public SKTypeface CreateTypeface(int index) => SKTypeface.FromFamilyName(family, styles[index]);
        public SKTypeface CreateTypeface(SKFontStyle style) => SKTypeface.FromFamilyName(family, style);
        public IEnumerator<SKFontStyle> GetEnumerator() => styles.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => styles.GetEnumerator();
    }

    // -- streams -----------------------------------------------------------------

    public abstract class SKStream : SKObject
    {
        public abstract int Length { get; }
        public abstract int Position { get; set; }
        public bool IsAtEnd => Position >= Length;
        public abstract int Read(byte[] buffer, int size);
        public int Read(IntPtr buffer, int size) => 0;
        public int Skip(int size) { int n = Math.Min(size, Length - Position); Position += n; return n; }
        public bool Rewind() { Position = 0; return true; }
        public bool Seek(int position) { Position = Math.Max(0, Math.Min(Length, position)); return true; }
        public bool Move(int offset) => Seek(Position + offset);
        public bool HasPosition => true;
        public bool HasLength => true;

        internal byte[] ReadAll()
        {
            byte[] all = new byte[Math.Max(0, Length - Position)];
            Read(all, all.Length);
            return all;
        }
    }

    public abstract class SKStreamRewindable : SKStream { }
    public abstract class SKStreamSeekable : SKStreamRewindable { }
    public abstract class SKStreamAsset : SKStreamSeekable { }
    public abstract class SKStreamMemory : SKStreamAsset { }

    public class SKMemoryStream : SKStreamMemory
    {
        readonly byte[] data;
        int position;
        public SKMemoryStream() : this(new byte[0]) { }
        public SKMemoryStream(byte[] data) { this.data = data ?? new byte[0]; }
        public SKMemoryStream(SKData data) : this(data?.ToArray()) { }
        public override int Length => data.Length;
        public override int Position { get => position; set => position = Math.Max(0, Math.Min(data.Length, value)); }
        public override int Read(byte[] buffer, int size)
        {
            int n = Math.Min(size, data.Length - position);
            if (n <= 0) return 0;
            if (buffer != null) Array.Copy(data, position, buffer, 0, n);
            position += n;
            return n;
        }
    }

    public abstract class SKAbstractManagedStream : SKStreamAsset { }

    public class SKManagedStream : SKAbstractManagedStream
    {
        readonly Stream stream;
        readonly bool dispose;
        public SKManagedStream(Stream managedStream) : this(managedStream, false) { }
        public SKManagedStream(Stream managedStream, bool disposeManagedStream) { stream = managedStream ?? throw new ArgumentNullException(nameof(managedStream)); dispose = disposeManagedStream; }
        public override int Length => (int)stream.Length;
        public override int Position { get => (int)stream.Position; set => stream.Position = value; }
        public override int Read(byte[] buffer, int size)
        {
            if (buffer == null) { int skip = Math.Min(size, Length - Position); Position += skip; return skip; }
            int total = 0;
            while (total < size)
            {
                int n = stream.Read(buffer, total, size - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }
        public int CopyTo(SKWStream destination) => 0;
        protected override void Dispose(bool disposing) { if (disposing && dispose) stream.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>A write stream; the concrete ones write to a .NET Stream.</summary>
    public abstract class SKWStream : SKObject
    {
        internal abstract void WriteBytes(byte[] buffer, int offset, int count);
        public virtual int BytesWritten => 0;
        public bool Write(byte[] buffer, int size) { WriteBytes(buffer, 0, size); return true; }
        public bool NewLine() { WriteBytes(new byte[] { 10 }, 0, 1); return true; }
        public virtual void Flush() { }
        public bool Write8(byte value) { WriteBytes(new[] { value }, 0, 1); return true; }
        public bool Write16(ushort value) { WriteBytes(BitConverter.GetBytes(value), 0, 2); return true; }
        public bool Write32(uint value) { WriteBytes(BitConverter.GetBytes(value), 0, 4); return true; }
        public bool WriteScalar(float value) { WriteBytes(BitConverter.GetBytes(value), 0, 4); return true; }
        public bool WriteBool(bool value) => Write8((byte)(value ? 1 : 0));
        public bool WriteDecimalAsTest(int value) => WriteText(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public bool WriteBigDecimalAsText(long value, int minDigits) => WriteText(value.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(minDigits, '0'));
        public bool WriteHexAsText(uint value, int minDigits) => WriteText(value.ToString("X").PadLeft(minDigits, '0'));
        public bool WriteScalarAsText(float value) => WriteText(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public bool WritePackedUInt32(uint value)
        {
            if (value < 0xFE) return Write8((byte)value);
            if (value <= 0xFFFF) return Write8(0xFE) && Write16((ushort)value);
            return Write8(0xFF) && Write32(value);
        }
        public static int GetSizeOfPackedUInt32(uint value) => value < 0xFE ? 1 : value <= 0xFFFF ? 3 : 5;
        public bool WriteStream(SKStream input, int length) { if (input == null) return false; byte[] b = new byte[length]; int n = input.Read(b, length); WriteBytes(b, 0, n); return n == length; }
        public bool WriteText(string value) { byte[] b = System.Text.Encoding.UTF8.GetBytes(value ?? ""); WriteBytes(b, 0, b.Length); return true; }
    }

    public class SKManagedWStream : SKWStream
    {
        readonly Stream stream;
        readonly bool dispose;
        int written;
        public SKManagedWStream(Stream managedStream) : this(managedStream, false) { }
        public SKManagedWStream(Stream managedStream, bool disposeManagedStream)
        {
            stream = managedStream ?? throw new ArgumentNullException(nameof(managedStream));
            dispose = disposeManagedStream;
        }
        internal override void WriteBytes(byte[] buffer, int offset, int count) { stream.Write(buffer, offset, count); written += count; }
        public override int BytesWritten => written;
        public override void Flush() => stream.Flush();
        protected override void Dispose(bool disposing) { if (disposing && dispose) stream.Dispose(); base.Dispose(disposing); }
    }

    public class SKFileWStream : SKManagedWStream
    {
        public SKFileWStream(string path) : base(File.Create(path), true) { }
        public bool IsValid => true;
    }

    public class SKDynamicMemoryWStream : SKWStream
    {
        readonly MemoryStream ms = new MemoryStream();
        internal override void WriteBytes(byte[] buffer, int offset, int count) => ms.Write(buffer, offset, count);
        public override int BytesWritten => (int)ms.Length;
        public SKData CopyToData() => SKData.CreateCopy(ms.ToArray());
        public SKData DetachAsData() { SKData d = SKData.CreateCopy(ms.ToArray()); ms.SetLength(0); return d; }
        public SKStreamAsset DetachAsStream() => new SKMemoryStream(DetachAsData());
        public bool CopyTo(Stream destination) { if (destination == null) throw new ArgumentNullException(nameof(destination)); ms.Position = 0; ms.CopyTo(destination); return true; }
        public void CopyTo(Span<byte> data) => ms.ToArray().AsSpan(0, Math.Min(data.Length, (int)ms.Length)).CopyTo(data);
        public bool CopyTo(SKWStream destination) { if (destination == null) throw new ArgumentNullException(nameof(destination)); byte[] b = ms.ToArray(); destination.WriteBytes(b, 0, b.Length); return true; }
    }

    // -- codec -------------------------------------------------------------------

    public sealed class SKCodec : SKObject
    {
        internal readonly byte[] Data;
        readonly SKImageInfo info;
        SKCodec(byte[] data, SKImageInfo info) { Data = data; this.info = info; }

        public static SKCodec Create(SKData data) => data == null ? null : Create(data.ToArray());
        public static SKCodec Create(SKStream stream) => stream == null ? null : Create(stream.ReadAll());
        public static SKCodec Create(Stream stream) { if (stream == null) return null; var m = new MemoryStream(); stream.CopyTo(m); return Create(m.ToArray()); }
        public static SKCodec Create(string filename) => File.Exists(filename) ? Create(File.ReadAllBytes(filename)) : null;
        static SKCodec Create(byte[] bytes)
        {
            long packed = CanvasPal.ImageInfo(bytes);
            if (packed == 0) return null;
            int w = (int)(packed & 0xFFFFF), h = (int)((packed >> 20) & 0xFFFFF);
            return new SKCodec(bytes, new SKImageInfo(w, h));
        }

        public SKImageInfo Info => info;
        public int FrameCount => Math.Max(1, (int)((CanvasPal.ImageInfo(Data) >> 40) & 0xFFFF));
        public SKEncodedImageFormat EncodedFormat => CanvasPal.ImageFormat(Data) switch { 1 => SKEncodedImageFormat.Bmp, 3 => SKEncodedImageFormat.Jpeg, 4 => SKEncodedImageFormat.Gif, _ => SKEncodedImageFormat.Png };
        public SKEncodedOrigin EncodedOrigin => SKEncodedOrigin.TopLeft;
        public SKSizeI GetScaledDimensions(float desiredScale) => new SKSizeI(Math.Max(1, (int)Math.Ceiling(info.Width * desiredScale)), Math.Max(1, (int)Math.Ceiling(info.Height * desiredScale)));

        internal SKBitmap Decode()
        {
            SKBitmap b = new SKBitmap(info);
            CanvasPal.ImageDecode(Data, 0, b.Px);
            return b;
        }
    }

    public sealed class SKColorSpace : SKObject
    {
        SKColorSpace(bool linear) { IsGammaLinear = linear; }
        static SKColorSpace srgb, srgbLinear;
        public static SKColorSpace CreateSrgb() => srgb ?? (srgb = new SKColorSpace(false));
        public static SKColorSpace CreateSrgbLinear() => srgbLinear ?? (srgbLinear = new SKColorSpace(true));
        public bool IsGammaLinear { get; }
        public bool IsGammaCloseToSrgb => !IsGammaLinear;
        public bool IsSrgb => !IsGammaLinear;
    }

    // -- path measuring ----------------------------------------------------------

    public sealed class SKPathMeasure : SKObject
    {
        // The current contour, flattened: points and cumulative lengths.
        readonly List<List<SKPoint>> contours = new List<List<SKPoint>>();
        readonly List<bool> closedFlags = new List<bool>();
        int contour;
        List<SKPoint> pts = new List<SKPoint>();
        float[] dist = new float[0];

        public SKPathMeasure() { }
        public SKPathMeasure(SKPath path, bool forceClosed = false, float resScale = 1) { SetPath(path, forceClosed); }

        public void SetPath(SKPath path) => SetPath(path, false);
        public void SetPath(SKPath path, bool forceClosed)
        {
            contours.Clear(); closedFlags.Clear(); contour = 0;
            if (path != null)
            {
                float[] flat = CanvasPal.PathFlatten(path.Commands, 0.25f);
                List<SKPoint> cur = null;
                bool closed = false;
                for (int i = 0; i < flat.Length;)
                {
                    int v = (int)flat[i++];
                    if (v == 0) { if (cur != null && cur.Count > 1) { contours.Add(cur); closedFlags.Add(closed || forceClosed); } cur = new List<SKPoint> { new SKPoint(flat[i], flat[i + 1]) }; closed = false; i += 2; }
                    else if (v == 1) { (cur ??= new List<SKPoint>()).Add(new SKPoint(flat[i], flat[i + 1])); i += 2; }
                    else if (v == 4) { closed = true; }
                    else break;
                }
                if (cur != null && cur.Count > 1) { contours.Add(cur); closedFlags.Add(closed || forceClosed); }
            }
            Load();
        }

        void Load()
        {
            pts = contour < contours.Count ? new List<SKPoint>(contours[contour]) : new List<SKPoint>();
            if (contour < closedFlags.Count && closedFlags[contour] && pts.Count > 1) pts.Add(pts[0]);
            dist = new float[pts.Count];
            for (int i = 1; i < pts.Count; i++) dist[i] = dist[i - 1] + SKPoint.Distance(pts[i - 1], pts[i]);
        }

        public float Length => dist.Length == 0 ? 0 : dist[dist.Length - 1];
        public bool IsClosed => contour < closedFlags.Count && closedFlags[contour];
        public bool NextContour() { if (contour + 1 >= contours.Count) return false; contour++; Load(); return true; }

        int Segment(float d, out float t)
        {
            t = 0;
            if (pts.Count < 2) return -1;
            d = Math.Max(0, Math.Min(Length, d));
            for (int i = 1; i < dist.Length; i++)
            {
                if (d <= dist[i] || i == dist.Length - 1)
                {
                    float seg = dist[i] - dist[i - 1];
                    t = seg > 0 ? (d - dist[i - 1]) / seg : 0;
                    return i - 1;
                }
            }
            return -1;
        }

        public bool GetPosition(float distance, out SKPoint position)
        {
            position = default;
            int s = Segment(distance, out float t);
            if (s < 0) return false;
            SKPoint a = pts[s], b = pts[s + 1];
            position = new SKPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            return true;
        }
        public bool GetTangent(float distance, out SKPoint tangent)
        {
            tangent = default;
            int s = Segment(distance, out _);
            if (s < 0) return false;
            SKPoint a = pts[s], b = pts[s + 1];
            float len = SKPoint.Distance(a, b);
            tangent = len > 0 ? new SKPoint((b.X - a.X) / len, (b.Y - a.Y) / len) : new SKPoint(1, 0);
            return true;
        }
        public bool GetPositionAndTangent(float distance, out SKPoint position, out SKPoint tangent)
        {
            bool ok = GetPosition(distance, out position);
            GetTangent(distance, out tangent);
            return ok;
        }
        public bool GetMatrix(float distance, out SKMatrix matrix, SKPathMeasureMatrixFlags flags)
        {
            matrix = SKMatrix.Identity;
            if (!GetPositionAndTangent(distance, out SKPoint p, out SKPoint t)) return false;
            matrix = new SKMatrix(t.X, -t.Y, p.X, t.Y, t.X, p.Y, 0, 0, 1);
            return true;
        }
        public bool GetSegment(float start, float stop, SKPath dst, bool startWithMoveTo)
        {
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            if (pts.Count < 2 || stop <= start) return false;
            GetPosition(start, out SKPoint a);
            if (startWithMoveTo) dst.MoveTo(a); else dst.LineTo(a);
            for (int i = 1; i < dist.Length; i++)
                if (dist[i] > start && dist[i] < stop) dst.LineTo(pts[i]);
            GetPosition(stop, out SKPoint b);
            dst.LineTo(b);
            return true;
        }
        public SKPath GetSegment(float start, float stop, bool startWithMoveTo)
        {
            var p = new SKPath();
            return GetSegment(start, stop, p, startWithMoveTo) ? p : null;
        }
    }

    // -- pictures (recorded to a bitmap of the cull rect) ------------------------

    public sealed class SKPicture : SKObject
    {
        internal readonly SKBitmap Bitmap;
        internal SKPicture(SKBitmap bitmap, SKRect cull) { Bitmap = bitmap; CullRect = cull; UniqueId = ++ids; }
        static uint ids;
        public SKRect CullRect { get; }
        public uint UniqueId { get; }
        public int ApproximateOperationCount => 1;
        public SKShader ToShader() => ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.Identity, CullRect);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy) => ToShader(tmx, tmy, SKMatrix.Identity, CullRect);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKRect tile) => ToShader(tmx, tmy, SKMatrix.Identity, tile);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKMatrix localMatrix, SKRect tile)
        {
            SKMatrix m = SKMatrix.Concat(localMatrix, SKMatrix.CreateTranslation(CullRect.Left, CullRect.Top));
            return SKShader.Image(Bitmap.Px, Bitmap.Width, Bitmap.Height, tmx, tmy, 1, m);
        }
    }

    public sealed class SKPictureRecorder : SKObject
    {
        SKBitmap bitmap;
        SKRect cull;
        SKCanvas canvas;

        public SKCanvas RecordingCanvas => canvas;
        public SKCanvas BeginRecording(SKRect cullRect) => BeginRecording(cullRect, false);
        public SKCanvas BeginRecording(SKRect cullRect, bool useRTree)
        {
            cull = cullRect;
            int w = Math.Max(1, (int)Math.Ceiling(cullRect.Width)), h = Math.Max(1, (int)Math.Ceiling(cullRect.Height));
            bitmap = new SKBitmap(new SKImageInfo(w, h, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            canvas = new SKCanvas(bitmap);
            canvas.Translate(-cullRect.Left, -cullRect.Top);
            return canvas;
        }
        public SKPicture EndRecording()
        {
            if (bitmap == null) return null;
            var p = new SKPicture(bitmap, cull);
            bitmap = null; canvas = null;
            return p;
        }
        public SKDrawable EndRecordingAsDrawable() => null;
    }

    public abstract class SKDrawable : SKObject { }

    // -- pixmaps -----------------------------------------------------------------

    public sealed class SKPixmap : SKObject
    {
        internal readonly SKBitmap Bitmap;
        internal SKPixmap(SKBitmap b) { Bitmap = b; }
        public SKPixmap() { Bitmap = new SKBitmap(); }
        public SKPixmap(SKImageInfo info, IntPtr addr, int rowBytes)
        {
            Bitmap = new SKBitmap(info);
            CanvasPal.PtrToPixels(addr, rowBytes, Bitmap.Px, info.Width, info.Height, info.ColorType == SKColorType.Bgra8888 ? 1 : 0);
        }
        public SKImageInfo Info => Bitmap.Info;
        public int Width => Bitmap.Width;
        public int Height => Bitmap.Height;
        public SKColorType ColorType => Bitmap.ColorType;
        public SKAlphaType AlphaType => Bitmap.AlphaType;
        public int RowBytes => Bitmap.RowBytes;
        public int BytesSize => Bitmap.ByteCount;
        public SKColor GetPixelColor(int x, int y) => Bitmap.GetPixel(x, y);
        public bool ScalePixels(SKPixmap destination, SKFilterQuality quality)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            Bitmap.ScalePixels(destination.Bitmap, quality);
            return true;
        }
        public SKData Encode(SKEncodedImageFormat format, int quality) => Bitmap.Encode(format, quality);
        public bool Erase(SKColor color) { Bitmap.Erase(color); return true; }
    }

    // -- GPU ----------------------------------------------------------------------
    //
    // `GRContext.CreateGl` gives a context where the host has a GPU for us
    // (rustclr_core::host::Host::gpu: Buitenzorg OS with a 3D driver), and null
    // everywhere else, which is what SkiaSharp does without OpenGL. There is no
    // OpenGL behind it: `GRGlInterface` only stands for "there is a GPU".

    public delegate IntPtr GRGlGetProcedureAddressDelegate(string name);
    public delegate IntPtr GRVkGetProcedureAddressDelegate(string name, IntPtr instance, IntPtr device);
    public delegate void SKBitmapReleaseDelegate(IntPtr address, object context);

    public sealed class GRGlInterface : SKObject
    {
        GRGlInterface() { }
        public static GRGlInterface Create() => CanvasPal.GpuName() == null ? null : new GRGlInterface();
        public static GRGlInterface Create(GRGlGetProcedureAddressDelegate get) => Create();
        public static GRGlInterface CreateOpenGl(GRGlGetProcedureAddressDelegate get) => Create();
        public static GRGlInterface CreateGles(GRGlGetProcedureAddressDelegate get) => Create();
        public static GRGlInterface CreateAngle() => null;
        public static GRGlInterface CreateAngle(GRGlGetProcedureAddressDelegate get) => null;
        public static GRGlInterface CreateWebGl(GRGlGetProcedureAddressDelegate get) => null;
        public bool Validate() => true;
    }

    public sealed class GRContextOptions
    {
        public bool AvoidStencilBuffers { get; set; }
        public int RuntimeProgramCacheSize { get; set; }
        public int GlyphCacheTextureMaximumBytes { get; set; }
        public bool AllowPathMaskCaching { get; set; }
        public bool DoManualMipmapping { get; set; }
        public int BufferMapThreshold { get; set; }
    }

    public class GRRecordingContext : SKObject
    {
        internal GRRecordingContext() { }
        public GRBackend Backend => GRBackend.OpenGL;
        public int GetMaxSurfaceSampleCount(SKColorType colorType) => 1;
        public virtual bool IsAbandoned => false;
        public int MaxTextureSize => CanvasPal.GpuCount(6);
        public int MaxRenderTargetSize => CanvasPal.GpuCount(6);
    }

    public sealed class GRContext : GRRecordingContext
    {
        GRContext() { }
        bool abandoned;
        public override bool IsAbandoned => abandoned;
        public new int GetMaxSurfaceSampleCount(SKColorType colorType) => 1;
        public static GRContext CreateGl() => CanvasPal.GpuName() == null ? null : new GRContext();
        public static GRContext CreateGl(GRGlInterface backendContext) => CreateGl();
        public static GRContext CreateGl(GRGlInterface backendContext, GRContextOptions options) => CreateGl();
        public static GRContext CreateGl(GRContextOptions options) => CreateGl();
        public static GRContext CreateVulkan(GRVkBackendContext backendContext) => null;
        public static GRContext CreateVulkan(GRVkBackendContext backendContext, GRContextOptions options) => null;
        public void AbandonContext(bool releaseResources = false) => abandoned = true;
        public void Flush() { }
        public void Flush(bool submit, bool synchronous = false) { }
        public void Submit(bool synchronous = false) { }
        public void ResetContext(GRBackendState state = GRBackendState.All) { }
        public void ResetContext(uint state) { }
        // What the surfaces keep is bounded in gpu.rs, not here.
        long limit = 4 * 1024 * 1024;
        public void SetResourceCacheLimit(long maxResourceBytes) => limit = maxResourceBytes;
        public long GetResourceCacheLimit() => limit;
        public void GetResourceCacheUsage(out int maxResources, out long maxResourceBytes) { maxResources = CanvasPal.GpuCount(7); maxResourceBytes = CanvasPal.GpuCount(8); }
        public new GRBackend Backend => GRBackend.OpenGL;
        public void PurgeUnlockedResources(bool scratchResourcesOnly) { }
        public void PurgeUnlockedResources(long bytesToPurge, bool preferScratchResources) { }
        public void PurgeResources() { }
        public void PurgeUnusedResources(long milliseconds) { }
    }

    public struct GRGlFramebufferInfo
    {
        public GRGlFramebufferInfo(uint fboId) { FramebufferObjectId = fboId; Format = 0; Protected = false; }
        public GRGlFramebufferInfo(uint fboId, uint format) { FramebufferObjectId = fboId; Format = format; Protected = false; }
        public uint FramebufferObjectId { get; set; }
        public uint Format { get; set; }
        public bool Protected { get; set; }
    }

    public struct GRGlTextureInfo
    {
        public GRGlTextureInfo(uint target, uint id) { Target = target; Id = id; Format = 0; Protected = false; }
        public GRGlTextureInfo(uint target, uint id, uint format) { Target = target; Id = id; Format = format; Protected = false; }
        public uint Target { get; set; }
        public uint Id { get; set; }
        public uint Format { get; set; }
        public bool Protected { get; set; }
    }

    public struct GRVkAlloc
    {
        public ulong Memory { get; set; }
        public ulong Offset { get; set; }
        public ulong Size { get; set; }
        public uint Flags { get; set; }
    }

    public struct GRVkImageInfo
    {
        public ulong Image { get; set; }
        public GRVkAlloc Alloc { get; set; }
        public uint ImageTiling { get; set; }
        public uint ImageLayout { get; set; }
        public uint Format { get; set; }
        public uint ImageUsageFlags { get; set; }
        public uint SampleCount { get; set; }
        public uint LevelCount { get; set; }
        public uint CurrentQueueFamily { get; set; }
        public bool Protected { get; set; }
        public uint SharingMode { get; set; }
    }

    public class GRVkBackendContext : IDisposable
    {
        public IntPtr VkInstance { get; set; }
        public IntPtr VkPhysicalDevice { get; set; }
        public IntPtr VkDevice { get; set; }
        public IntPtr VkQueue { get; set; }
        public uint GraphicsQueueIndex { get; set; }
        public uint MaxAPIVersion { get; set; }
        public bool ProtectedContext { get; set; }
        public GRVkGetProcedureAddressDelegate GetProcedureAddress { get; set; }
        public void Dispose() { }
    }

    public sealed class GRBackendRenderTarget : SKObject
    {
        public GRBackendRenderTarget(int width, int height, int sampleCount, int stencilBits, GRGlFramebufferInfo glInfo) { Width = width; Height = height; }
        public GRBackendRenderTarget(int width, int height, int sampleCount, GRVkImageInfo vkImageInfo) { Width = width; Height = height; }
        public int Width { get; }
        public int Height { get; }
        public bool IsValid => false;
    }

    public sealed class GRBackendTexture : SKObject
    {
        public GRBackendTexture(int width, int height, bool mipmapped, GRGlTextureInfo glInfo) { Width = width; Height = height; }
        public GRBackendTexture(int width, int height, GRVkImageInfo vkInfo) { Width = width; Height = height; }
        public int Width { get; }
        public int Height { get; }
        public bool IsValid => false;
    }

    public static class SkiaExtensions
    {
        // GL_RGBA8 / GL_BGRA8_EXT / GL_RGB565 / GL_ALPHA8 sized formats.
        public static uint ToGlSizedFormat(this SKColorType colorType) => colorType switch
        {
            SKColorType.Rgba8888 => 0x8058,
            SKColorType.Bgra8888 => 0x93A1,
            SKColorType.Rgb565 => 0x8D62,
            SKColorType.Alpha8 => 0x803C,
            _ => 0,
        };
    }
}
