using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace System.Drawing
{
    /// <summary>A drawing surface over a <see cref="Bitmap"/>. Everything is
    /// rasterised by rustclr-canvas (tiny-skia) straight into the bitmap's
    /// pixels.
    ///
    /// Pixel placement follows GDI+'s default PixelOffsetMode: integer
    /// coordinates are pixel centres for strokes (a 1-pixel line at y = 0
    /// lights row 0) while fills cover [x, x + w) exactly. Anti-aliased edges
    /// therefore come out crisp where GDI+ blurs them by half a pixel.</summary>
    public sealed class Graphics : MarshalByRefObject, IDisposable
    {
        public delegate bool DrawImageAbort(IntPtr callbackdata);

        internal sealed class State
        {
            internal Matrix Transform;
            internal Region Clip;      // device space; null = infinite
            internal byte[] Mask;
            internal SmoothingMode Smoothing;
            internal TextRenderingHint TextHint;
            internal InterpolationMode Interpolation;
            internal CompositingMode Compositing;
            internal CompositingQuality CompositingQuality;
            internal PixelOffsetMode PixelOffset;
            internal GraphicsUnit PageUnit;
            internal float PageScale;
        }

        readonly Bitmap target;
        Matrix transform = new Matrix();
        Region clip;          // device space, null = no clip
        byte[] mask;
        bool disposed;
        SmoothingMode smoothing = SmoothingMode.None;
        PixelOffsetMode pixelOffset = PixelOffsetMode.Default;
        float pageScale = 1f;
        GraphicsUnit pageUnit = GraphicsUnit.Display;

        Graphics(Bitmap target) { this.target = target; }

        public static Graphics FromImage(Image image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Bitmap b = image as Bitmap ?? throw new ArgumentException("Parameter is not valid.");
            PixelFormat f = b.PixelFormat;
            if (f == PixelFormat.Format8bppIndexed || f == PixelFormat.Format4bppIndexed || f == PixelFormat.Format1bppIndexed)
                throw new ArgumentException("A Graphics object cannot be created from an image that has an indexed pixel format.", nameof(image));
            return new Graphics(b);
        }

        public static Graphics FromHwnd(IntPtr hwnd) => throw new PlatformNotSupportedException("Window handles do not exist on this platform; draw into a Bitmap.");
        public static Graphics FromHdc(IntPtr hdc) => throw new PlatformNotSupportedException("Device contexts do not exist on this platform; draw into a Bitmap.");

        public void Dispose() { disposed = true; }
        public void Flush() { }
        public void Flush(FlushIntention intention) { }

        void Check() { if (disposed) throw new ArgumentException("Parameter is not valid."); }

        int W => target.Width;
        int H => target.Height;

        // ---- state -----------------------------------------------------------

        public CompositingMode CompositingMode { get; set; }
        public CompositingQuality CompositingQuality { get; set; }
        public InterpolationMode InterpolationMode { get; set; } = InterpolationMode.Bilinear;
        public TextRenderingHint TextRenderingHint { get; set; }
        public int TextContrast { get; set; } = 4;
        public Point RenderingOrigin { get; set; }
        public float DpiX => 96f;
        public float DpiY => 96f;

        public SmoothingMode SmoothingMode
        {
            get => smoothing;
            set
            {
                if (value == SmoothingMode.Invalid) throw new ArgumentException("Parameter is not valid.");
                smoothing = value;
            }
        }

        public PixelOffsetMode PixelOffsetMode
        {
            get => pixelOffset;
            set
            {
                if (value == PixelOffsetMode.Invalid) throw new ArgumentException("Parameter is not valid.");
                pixelOffset = value;
            }
        }

        public float PageScale
        {
            get => pageScale;
            set
            {
                if (value <= 0 || value > 1000000032) throw new ArgumentException("Parameter is not valid.");
                pageScale = value;
            }
        }

        public GraphicsUnit PageUnit
        {
            get => pageUnit;
            set
            {
                if (value < GraphicsUnit.World || value > GraphicsUnit.Millimeter) throw new ArgumentException("Parameter is not valid.");
                if (value == GraphicsUnit.World) throw new ArgumentException("Parameter is not valid.");
                pageUnit = value;
            }
        }

        public Matrix Transform
        {
            get => transform.Clone();
            set => transform = (value ?? throw new ArgumentNullException(nameof(value))).Clone();
        }

        public void ResetTransform() => transform.Reset();
        public void MultiplyTransform(Matrix matrix) => MultiplyTransform(matrix, MatrixOrder.Prepend);
        public void MultiplyTransform(Matrix matrix, MatrixOrder order)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            transform.Multiply(matrix, order);
        }
        public void TranslateTransform(float dx, float dy) => transform.Translate(dx, dy);
        public void TranslateTransform(float dx, float dy, MatrixOrder order) => transform.Translate(dx, dy, order);
        public void ScaleTransform(float sx, float sy) => transform.Scale(sx, sy);
        public void ScaleTransform(float sx, float sy, MatrixOrder order) => transform.Scale(sx, sy, order);
        public void RotateTransform(float angle) => transform.Rotate(angle);
        public void RotateTransform(float angle, MatrixOrder order) => transform.Rotate(angle, order);

        float PageFactor
        {
            get
            {
                float unit;
                switch (pageUnit)
                {
                    case GraphicsUnit.Point: unit = 96f / 72f; break;
                    case GraphicsUnit.Inch: unit = 96f; break;
                    case GraphicsUnit.Document: unit = 96f / 300f; break;
                    case GraphicsUnit.Millimeter: unit = 96f / 25.4f; break;
                    default: unit = 1f; break;
                }
                return unit * pageScale;
            }
        }

        /// <summary>World -> device, as GDI+ Matrix elements.</summary>
        Matrix Device()
        {
            Matrix m = transform.Clone();
            float f = PageFactor;
            if (f != 1f) m.Scale(f, f, MatrixOrder.Append);
            return m;
        }

        float[] FillXf() => Device().ToArray();

        float[] StrokeXf()
        {
            float[] x = FillXf();
            if (pixelOffset != PixelOffsetMode.Half && pixelOffset != PixelOffsetMode.HighQuality) { x[4] += 0.5f; x[5] += 0.5f; }
            return x;
        }

        bool Aa => smoothing == SmoothingMode.AntiAlias || smoothing == SmoothingMode.HighQuality;
        int BlendMode => CompositingMode == CompositingMode.SourceCopy ? 1 : 3;
        bool TextAa => TextRenderingHint != TextRenderingHint.SingleBitPerPixel && TextRenderingHint != TextRenderingHint.SingleBitPerPixelGridFit;
        int Quality => InterpolationMode == InterpolationMode.NearestNeighbor ? 0 : (InterpolationMode == InterpolationMode.HighQualityBicubic || InterpolationMode == InterpolationMode.Bicubic || InterpolationMode == InterpolationMode.High) ? 2 : 1;

        public GraphicsState Save() => new GraphicsState(Snapshot());
        public void Restore(GraphicsState gstate) { if (gstate != null) Apply(gstate.Saved); }
        public GraphicsContainer BeginContainer() => new GraphicsContainer(Snapshot());
        public GraphicsContainer BeginContainer(RectangleF dstrect, RectangleF srcrect, GraphicsUnit unit)
        {
            GraphicsContainer c = new GraphicsContainer(Snapshot());
            if (srcrect.Width != 0 && srcrect.Height != 0)
            {
                transform.Translate(dstrect.X, dstrect.Y);
                transform.Scale(dstrect.Width / srcrect.Width, dstrect.Height / srcrect.Height);
                transform.Translate(-srcrect.X, -srcrect.Y);
            }
            return c;
        }
        public GraphicsContainer BeginContainer(Rectangle dstrect, Rectangle srcrect, GraphicsUnit unit) => BeginContainer((RectangleF)dstrect, (RectangleF)srcrect, unit);
        public void EndContainer(GraphicsContainer container) { if (container != null) Apply(container.Saved); }

        State Snapshot() => new State
        {
            Transform = transform.Clone(), Clip = clip?.Clone(), Mask = mask, Smoothing = smoothing, TextHint = TextRenderingHint,
            Interpolation = InterpolationMode, Compositing = CompositingMode, CompositingQuality = CompositingQuality,
            PixelOffset = pixelOffset, PageUnit = pageUnit, PageScale = pageScale,
        };

        void Apply(State s)
        {
            transform = s.Transform.Clone(); clip = s.Clip?.Clone(); mask = s.Mask; smoothing = s.Smoothing; TextRenderingHint = s.TextHint;
            InterpolationMode = s.Interpolation; CompositingMode = s.Compositing; CompositingQuality = s.CompositingQuality;
            pixelOffset = s.PixelOffset; pageUnit = s.PageUnit; pageScale = s.PageScale;
        }

        // ---- clipping --------------------------------------------------------

        void SetDeviceClip(Region worldRegion, CombineMode mode)
        {
            Region dev = worldRegion.Clone();
            dev.Transform(Device());
            if (mode == CombineMode.Replace || clip == null && mode != CombineMode.Complement && mode != CombineMode.Exclude)
            {
                if (mode == CombineMode.Replace || mode == CombineMode.Intersect) clip = dev;
                else clip = dev; // union/xor with "everything" stays everything only for union; good enough
                if (mode == CombineMode.Union) clip = null;
            }
            else
            {
                Region cur = clip ?? new Region();
                if (dev.Ops.Count == 1)
                {
                    Region.Op o = dev.Ops[0];
                    cur.Ops.Add(new Region.Op { Mode = mode, Path = o.Path, EvenOdd = o.EvenOdd });
                }
                else
                {
                    RectangleF b = dev.Bounds();
                    cur.Ops.Add(new Region.Op { Mode = mode, Path = Region.RectPath(b) });
                }
                clip = cur;
            }
            mask = clip == null ? null : clip.Mask(W, H, null, true);
        }

        public Region Clip
        {
            get
            {
                if (clip == null) return new Region();
                Region r = clip.Clone();
                Matrix inv = Device();
                if (inv.IsInvertible) { inv.Invert(); r.Transform(inv); }
                return r;
            }
            set => SetClip(value ?? throw new ArgumentNullException(nameof(value)), CombineMode.Replace);
        }

        public RectangleF ClipBounds => Clip.GetBounds(this);
        public RectangleF VisibleClipBounds
        {
            get
            {
                RectangleF all = WorldBounds();
                return clip == null ? all : RectangleF.Intersect(all, ClipBounds);
            }
        }

        RectangleF WorldBounds()
        {
            Matrix inv = Device();
            if (!inv.IsInvertible) return RectangleF.Empty;
            inv.Invert();
            PointF[] c = { new PointF(0, 0), new PointF(W, 0), new PointF(0, H), new PointF(W, H) };
            inv.TransformPoints(c);
            float x0 = Math.Min(Math.Min(c[0].X, c[1].X), Math.Min(c[2].X, c[3].X)), x1 = Math.Max(Math.Max(c[0].X, c[1].X), Math.Max(c[2].X, c[3].X));
            float y0 = Math.Min(Math.Min(c[0].Y, c[1].Y), Math.Min(c[2].Y, c[3].Y)), y1 = Math.Max(Math.Max(c[0].Y, c[1].Y), Math.Max(c[2].Y, c[3].Y));
            return RectangleF.FromLTRB(x0, y0, x1, y1);
        }

        public bool IsClipEmpty => clip != null && clip.Bounds().IsEmpty;
        public bool IsVisibleClipEmpty => VisibleClipBounds.IsEmpty;

        public void SetClip(Graphics g) => SetClip(g, CombineMode.Replace);
        public void SetClip(Graphics g, CombineMode combineMode)
        {
            if (g == null) throw new ArgumentNullException(nameof(g));
            if (g.clip == null) { if (combineMode == CombineMode.Replace) ResetClip(); return; }
            SetDeviceClip(g.Clip, combineMode);
        }
        public void SetClip(Rectangle rect) => SetClip(new Region(rect), CombineMode.Replace);
        public void SetClip(Rectangle rect, CombineMode combineMode) => SetClip(new Region(rect), combineMode);
        public void SetClip(RectangleF rect) => SetClip(new Region(rect), CombineMode.Replace);
        public void SetClip(RectangleF rect, CombineMode combineMode) => SetClip(new Region(rect), combineMode);
        public void SetClip(GraphicsPath path) => SetClip(new Region(path), CombineMode.Replace);
        public void SetClip(GraphicsPath path, CombineMode combineMode) => SetClip(new Region(path), combineMode);
        public void SetClip(Region region, CombineMode combineMode)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            if (region.Infinite && combineMode == CombineMode.Replace) { ResetClip(); return; }
            SetDeviceClip(region, combineMode);
        }
        public void IntersectClip(Rectangle rect) => SetClip(new Region(rect), CombineMode.Intersect);
        public void IntersectClip(RectangleF rect) => SetClip(new Region(rect), CombineMode.Intersect);
        public void IntersectClip(Region region) => SetClip(region, CombineMode.Intersect);
        public void ExcludeClip(Rectangle rect) => SetClip(new Region(rect), CombineMode.Exclude);
        public void ExcludeClip(Region region) => SetClip(region, CombineMode.Exclude);
        public void ResetClip() { clip = null; mask = null; }
        public void TranslateClip(float dx, float dy)
        {
            if (clip == null) return;
            Matrix d = Device();
            PointF v = new PointF(d.m11 * dx + d.m21 * dy, d.m12 * dx + d.m22 * dy);
            clip.Translate(v.X, v.Y);
            mask = clip.Mask(W, H, null, true);
        }
        public void TranslateClip(int dx, int dy) => TranslateClip((float)dx, dy);

        public bool IsVisible(int x, int y) => IsVisible((float)x, y);
        public bool IsVisible(Point point) => IsVisible((float)point.X, point.Y);
        public bool IsVisible(PointF point) => IsVisible(point.X, point.Y);
        public bool IsVisible(float x, float y)
        {
            PointF d = Device().Apply(x, y);
            if (d.X < 0 || d.Y < 0 || d.X >= W || d.Y >= H) return false;
            return clip == null || clip.IsVisible(d.X, d.Y);
        }
        public bool IsVisible(int x, int y, int width, int height) => IsVisible(new RectangleF(x, y, width, height));
        public bool IsVisible(Rectangle rect) => IsVisible((RectangleF)rect);
        public bool IsVisible(float x, float y, float width, float height) => IsVisible(new RectangleF(x, y, width, height));
        public bool IsVisible(RectangleF rect) => VisibleClipBounds.IntersectsWith(rect);

        // ---- primitive dispatch ---------------------------------------------

        void FillCmds(Brush brush, float[] path, bool evenOdd)
        {
            Check();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            PaintSpec p = brush.Paint(Aa, BlendMode);
            CanvasPal.Fill(target.Pixels, W, H, path, evenOdd, FillXf(), p.Pf, p.Colors, p.Image, mask);
        }

        void StrokeCmds(Pen pen, float[] path)
        {
            Check();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            PaintSpec p = pen.Paint(Aa, BlendMode);
            float[] xf = StrokeXf();
            if (!pen.Transform.IsIdentity)
            {
                // The pen's transform shapes the stroke only: widen in pen space.
                float[] widened = CanvasPal.PathWiden(path, pen.StrokeRecord(1f), null);
                CanvasPal.Fill(target.Pixels, W, H, widened, false, xf, p.Pf, p.Colors, p.Image, mask);
                return;
            }
            CanvasPal.Stroke(target.Pixels, W, H, path, xf, p.Pf, p.Colors, p.Image, pen.StrokeRecord(1f), mask);
        }

        static float[] Poly(PointF[] pts, bool close)
        {
            if (pts == null) throw new ArgumentNullException("points");
            float[] r = new float[pts.Length * 3 + (close ? 1 : 0)];
            for (int i = 0; i < pts.Length; i++) { r[i * 3] = i == 0 ? 0 : 1; r[i * 3 + 1] = pts[i].X; r[i * 3 + 2] = pts[i].Y; }
            if (close) r[r.Length - 1] = 4;
            return r;
        }

        static PointF[] ToF(Point[] p)
        {
            if (p == null) throw new ArgumentNullException("points");
            PointF[] r = new PointF[p.Length];
            for (int i = 0; i < p.Length; i++) r[i] = p[i];
            return r;
        }

        /// <summary>DestinationOver fill of the whole surface (used to make a bitmap opaque).</summary>
        internal void FillRectangleBehind(Color c)
        {
            PaintSpec p = new SolidBrush(c).Paint(false, 4);
            CanvasPal.Fill(target.Pixels, W, H, new float[] { 7, 0, 0, W, H }, false, null, p.Pf, p.Colors, null, null);
        }

        public void Clear(Color color)
        {
            Check();
            uint argb = unchecked((uint)color.ToArgb());
            if (target.Opaque) argb |= 0xFF000000;
            if (mask == null) { CanvasPal.Clear(target.Pixels, W, H, unchecked((int)argb)); return; }
            // Inside a clip Clear replaces the pixels (GDI+), weighted by the clip's coverage.
            CanvasPal.ClearMasked(target.Pixels, W, H, unchecked((int)argb), mask);
        }

        public Color GetNearestColor(Color color) => color;

        // ---- lines and outlines ----------------------------------------------

        public void DrawLine(Pen pen, float x1, float y1, float x2, float y2) => StrokeCmds(pen, new float[] { 0, x1, y1, 1, x2, y2 });
        public void DrawLine(Pen pen, PointF pt1, PointF pt2) => DrawLine(pen, pt1.X, pt1.Y, pt2.X, pt2.Y);
        public void DrawLine(Pen pen, int x1, int y1, int x2, int y2) => DrawLine(pen, (float)x1, y1, x2, y2);
        public void DrawLine(Pen pen, Point pt1, Point pt2) => DrawLine(pen, (float)pt1.X, pt1.Y, pt2.X, pt2.Y);
        public void DrawLines(Pen pen, PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 2) throw new ArgumentException("Parameter is not valid.");
            StrokeCmds(pen, Poly(points, false));
        }
        public void DrawLines(Pen pen, Point[] points) => DrawLines(pen, ToF(points));
        public void DrawLines(Pen pen, ReadOnlySpan<PointF> points) => DrawLines(pen, points.ToArray());
        public void DrawLines(Pen pen, ReadOnlySpan<Point> points) => DrawLines(pen, ToF(points.ToArray()));

        public void DrawRectangle(Pen pen, float x, float y, float width, float height) => StrokeCmds(pen, new float[] { 7, x, y, width, height });
        public void DrawRectangle(Pen pen, RectangleF rect) => DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawRectangle(Pen pen, Rectangle rect) => DrawRectangle(pen, (float)rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawRectangle(Pen pen, int x, int y, int width, int height) => DrawRectangle(pen, (float)x, y, width, height);
        public void DrawRectangles(Pen pen, RectangleF[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            foreach (RectangleF r in rects) DrawRectangle(pen, r);
        }
        public void DrawRectangles(Pen pen, Rectangle[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            foreach (Rectangle r in rects) DrawRectangle(pen, r);
        }
        public void DrawRoundedRectangle(Pen pen, Rectangle rect, Size radius) => DrawRoundedRectangle(pen, (RectangleF)rect, radius);
        public void DrawRoundedRectangle(Pen pen, RectangleF rect, SizeF radius) =>
            StrokeCmds(pen, new float[] { 8, rect.X, rect.Y, rect.Width, rect.Height, radius.Width / 2, radius.Height / 2 });

        public void DrawEllipse(Pen pen, float x, float y, float width, float height) => StrokeCmds(pen, new float[] { 5, x, y, width, height });
        public void DrawEllipse(Pen pen, RectangleF rect) => DrawEllipse(pen, rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawEllipse(Pen pen, Rectangle rect) => DrawEllipse(pen, (float)rect.X, rect.Y, rect.Width, rect.Height);
        public void DrawEllipse(Pen pen, int x, int y, int width, int height) => DrawEllipse(pen, (float)x, y, width, height);

        public void DrawArc(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle) =>
            StrokeCmds(pen, new float[] { 6, x, y, width, height, startAngle, sweepAngle, 0 });
        public void DrawArc(Pen pen, RectangleF rect, float startAngle, float sweepAngle) => DrawArc(pen, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void DrawArc(Pen pen, int x, int y, int width, int height, int startAngle, int sweepAngle) => DrawArc(pen, (float)x, y, width, height, startAngle, sweepAngle);
        public void DrawArc(Pen pen, Rectangle rect, float startAngle, float sweepAngle) => DrawArc(pen, (float)rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        public void DrawPie(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle) =>
            StrokeCmds(pen, new float[] { 12, x, y, width, height, startAngle, sweepAngle });
        public void DrawPie(Pen pen, RectangleF rect, float startAngle, float sweepAngle) => DrawPie(pen, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void DrawPie(Pen pen, Rectangle rect, float startAngle, float sweepAngle) => DrawPie(pen, (float)rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void DrawPie(Pen pen, int x, int y, int width, int height, int startAngle, int sweepAngle) => DrawPie(pen, (float)x, y, width, height, startAngle, sweepAngle);

        public void DrawPolygon(Pen pen, PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 2) throw new ArgumentException("Parameter is not valid.");
            StrokeCmds(pen, Poly(points, true));
        }
        public void DrawPolygon(Pen pen, Point[] points) => DrawPolygon(pen, ToF(points));
        public void DrawPolygon(Pen pen, ReadOnlySpan<PointF> points) => DrawPolygon(pen, points.ToArray());
        public void DrawPolygon(Pen pen, ReadOnlySpan<Point> points) => DrawPolygon(pen, ToF(points.ToArray()));

        public void DrawBezier(Pen pen, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4) =>
            StrokeCmds(pen, new float[] { 0, x1, y1, 3, x2, y2, x3, y3, x4, y4 });
        public void DrawBezier(Pen pen, PointF pt1, PointF pt2, PointF pt3, PointF pt4) => DrawBezier(pen, pt1.X, pt1.Y, pt2.X, pt2.Y, pt3.X, pt3.Y, pt4.X, pt4.Y);
        public void DrawBezier(Pen pen, Point pt1, Point pt2, Point pt3, Point pt4) => DrawBezier(pen, pt1.X, pt1.Y, pt2.X, pt2.Y, pt3.X, pt3.Y, pt4.X, pt4.Y);
        public void DrawBeziers(Pen pen, PointF[] points)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddBeziers(points);
            StrokeCmds(pen, p.Commands);
        }
        public void DrawBeziers(Pen pen, Point[] points) => DrawBeziers(pen, ToF(points));

        public void DrawCurve(Pen pen, PointF[] points) => DrawCurve(pen, points, 0.5f);
        public void DrawCurve(Pen pen, PointF[] points, float tension)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddCurve(points, tension);
            StrokeCmds(pen, p.Commands);
        }
        public void DrawCurve(Pen pen, PointF[] points, int offset, int numberOfSegments) => DrawCurve(pen, points, offset, numberOfSegments, 0.5f);
        public void DrawCurve(Pen pen, PointF[] points, int offset, int numberOfSegments, float tension)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddCurve(points, offset, numberOfSegments, tension);
            StrokeCmds(pen, p.Commands);
        }
        public void DrawCurve(Pen pen, Point[] points) => DrawCurve(pen, ToF(points));
        public void DrawCurve(Pen pen, Point[] points, float tension) => DrawCurve(pen, ToF(points), tension);
        public void DrawCurve(Pen pen, Point[] points, int offset, int numberOfSegments, float tension) => DrawCurve(pen, ToF(points), offset, numberOfSegments, tension);

        public void DrawClosedCurve(Pen pen, PointF[] points) => DrawClosedCurve(pen, points, 0.5f, FillMode.Alternate);
        public void DrawClosedCurve(Pen pen, PointF[] points, float tension, FillMode fillmode)
        {
            GraphicsPath p = new GraphicsPath(fillmode);
            p.AddClosedCurve(points, tension);
            StrokeCmds(pen, p.Commands);
        }
        public void DrawClosedCurve(Pen pen, Point[] points) => DrawClosedCurve(pen, ToF(points));
        public void DrawClosedCurve(Pen pen, Point[] points, float tension, FillMode fillmode) => DrawClosedCurve(pen, ToF(points), tension, fillmode);

        public void DrawPath(Pen pen, GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            StrokeCmds(pen, path.Commands);
        }

        // ---- fills -----------------------------------------------------------

        public void FillRectangle(Brush brush, float x, float y, float width, float height) => FillCmds(brush, new float[] { 7, x, y, width, height }, false);
        public void FillRectangle(Brush brush, RectangleF rect) => FillRectangle(brush, rect.X, rect.Y, rect.Width, rect.Height);
        public void FillRectangle(Brush brush, Rectangle rect) => FillRectangle(brush, (float)rect.X, rect.Y, rect.Width, rect.Height);
        public void FillRectangle(Brush brush, int x, int y, int width, int height) => FillRectangle(brush, (float)x, y, width, height);
        public void FillRectangles(Brush brush, RectangleF[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            PathBuffer p = new PathBuffer();
            foreach (RectangleF r in rects) p.Rect(r.X, r.Y, r.Width, r.Height);
            FillCmds(brush, p.ToArray(), false);
        }
        public void FillRectangles(Brush brush, Rectangle[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            PathBuffer p = new PathBuffer();
            foreach (Rectangle r in rects) p.Rect(r.X, r.Y, r.Width, r.Height);
            FillCmds(brush, p.ToArray(), false);
        }
        public void FillRoundedRectangle(Brush brush, Rectangle rect, Size radius) => FillRoundedRectangle(brush, (RectangleF)rect, radius);
        public void FillRoundedRectangle(Brush brush, RectangleF rect, SizeF radius) =>
            FillCmds(brush, new float[] { 8, rect.X, rect.Y, rect.Width, rect.Height, radius.Width / 2, radius.Height / 2 }, false);

        public void FillEllipse(Brush brush, float x, float y, float width, float height) => FillCmds(brush, new float[] { 5, x, y, width, height }, false);
        public void FillEllipse(Brush brush, RectangleF rect) => FillEllipse(brush, rect.X, rect.Y, rect.Width, rect.Height);
        public void FillEllipse(Brush brush, Rectangle rect) => FillEllipse(brush, (float)rect.X, rect.Y, rect.Width, rect.Height);
        public void FillEllipse(Brush brush, int x, int y, int width, int height) => FillEllipse(brush, (float)x, y, width, height);

        public void FillPie(Brush brush, float x, float y, float width, float height, float startAngle, float sweepAngle) =>
            FillCmds(brush, new float[] { 12, x, y, width, height, startAngle, sweepAngle }, false);
        public void FillPie(Brush brush, Rectangle rect, float startAngle, float sweepAngle) => FillPie(brush, (float)rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void FillPie(Brush brush, RectangleF rect, float startAngle, float sweepAngle) => FillPie(brush, rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void FillPie(Brush brush, int x, int y, int width, int height, int startAngle, int sweepAngle) => FillPie(brush, (float)x, y, width, height, startAngle, sweepAngle);

        public void FillPolygon(Brush brush, PointF[] points) => FillPolygon(brush, points, FillMode.Alternate);
        public void FillPolygon(Brush brush, PointF[] points, FillMode fillMode)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 3) return;
            FillCmds(brush, Poly(points, true), fillMode == FillMode.Alternate);
        }
        public void FillPolygon(Brush brush, Point[] points) => FillPolygon(brush, ToF(points), FillMode.Alternate);
        public void FillPolygon(Brush brush, Point[] points, FillMode fillMode) => FillPolygon(brush, ToF(points), fillMode);
        public void FillPolygon(Brush brush, ReadOnlySpan<PointF> points) => FillPolygon(brush, points.ToArray(), FillMode.Alternate);
        public void FillPolygon(Brush brush, ReadOnlySpan<Point> points) => FillPolygon(brush, ToF(points.ToArray()), FillMode.Alternate);

        public void FillClosedCurve(Brush brush, PointF[] points) => FillClosedCurve(brush, points, FillMode.Alternate, 0.5f);
        public void FillClosedCurve(Brush brush, PointF[] points, FillMode fillmode) => FillClosedCurve(brush, points, fillmode, 0.5f);
        public void FillClosedCurve(Brush brush, PointF[] points, FillMode fillmode, float tension)
        {
            GraphicsPath p = new GraphicsPath(fillmode);
            p.AddClosedCurve(points, tension);
            FillCmds(brush, p.Commands, fillmode == FillMode.Alternate);
        }
        public void FillClosedCurve(Brush brush, Point[] points) => FillClosedCurve(brush, ToF(points));
        public void FillClosedCurve(Brush brush, Point[] points, FillMode fillmode) => FillClosedCurve(brush, ToF(points), fillmode);
        public void FillClosedCurve(Brush brush, Point[] points, FillMode fillmode, float tension) => FillClosedCurve(brush, ToF(points), fillmode, tension);

        public void FillPath(Brush brush, GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            FillCmds(brush, path.Commands, path.FillMode == FillMode.Alternate);
        }

        public void FillRegion(Brush brush, Region region)
        {
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (region == null) throw new ArgumentNullException(nameof(region));
            Check();
            Region dev = region.Clone();
            dev.Transform(Device());
            byte[] m = dev.Mask(W, H, null, Aa);
            if (m == null) m = mask;
            else if (mask != null)
            {
                for (int i = 0; i < m.Length; i++) m[i] = (byte)(m[i] * mask[i] / 255);
            }
            PaintSpec p = brush.Paint(Aa, BlendMode);
            CanvasPal.Fill(target.Pixels, W, H, new float[] { 7, 0, 0, W, H }, false, null, p.Pf, p.Colors, p.Image, m);
        }

        // ---- text ------------------------------------------------------------

        static float[] Paint3(Brush brush, bool aa, int blend, out int[] colors, out int[] image)
        {
            PaintSpec p = brush.Paint(aa, blend);
            colors = p.Colors;
            image = p.Image;
            return p.Pf;
        }

        public void DrawString(string s, Font font, Brush brush, float x, float y) => DrawString(s, font, brush, new RectangleF(x, y, 0, 0), null);
        public void DrawString(string s, Font font, Brush brush, PointF point) => DrawString(s, font, brush, new RectangleF(point.X, point.Y, 0, 0), null);
        public void DrawString(string s, Font font, Brush brush, float x, float y, StringFormat format) => DrawString(s, font, brush, new RectangleF(x, y, 0, 0), format);
        public void DrawString(string s, Font font, Brush brush, PointF point, StringFormat format) => DrawString(s, font, brush, new RectangleF(point.X, point.Y, 0, 0), format);
        public void DrawString(string s, Font font, Brush brush, RectangleF layoutRectangle) => DrawString(s, font, brush, layoutRectangle, null);
        public void DrawString(string s, Font font, Brush brush, RectangleF layoutRectangle, StringFormat format)
        {
            Check();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (string.IsNullOrEmpty(s)) return;
            float em = font.Pixels;
            float[] place = StringFormat.Place(format, layoutRectangle, em, (int)font.Style);
            // A point origin with centre/far alignment aligns on the point (GDI+).
            if (layoutRectangle.Width == 0 && StringFormat.HAlign(format) != 0)
            {
                SizeF sz = MeasureString(s, font, PointF.Empty, format);
                place[0] -= StringFormat.HAlign(format) == 1 ? sz.Width / 2 : sz.Width;
            }
            if (layoutRectangle.Height == 0 && format != null && format.LineAlignment != StringAlignment.Near)
            {
                SizeF sz = MeasureString(s, font, PointF.Empty, format);
                place[1] -= format.LineAlignment == StringAlignment.Center ? sz.Height / 2 : sz.Height;
            }
            float[] pf = Paint3(brush, TextAa, BlendMode, out int[] colors, out int[] image);
            float[] xf = FillXf();
            if (layoutRectangle.Width > 0 && layoutRectangle.Height > 0 && (format == null || (format.FormatFlags & StringFormatFlags.NoClip) == 0))
            {
                // GDI+ clips text to its layout rectangle.
                byte[] m = CanvasPal.Mask(W, H, mask, new float[] { 7, layoutRectangle.X, layoutRectangle.Y, layoutRectangle.Width, layoutRectangle.Height }, false, xf, false, mask == null ? 0 : 1);
                CanvasPal.DrawText(target.Pixels, W, H, font.Id, s, em, place, xf, pf, colors, image, null, m);
            }
            else CanvasPal.DrawText(target.Pixels, W, H, font.Id, s, em, place, xf, pf, colors, image, null, mask);
        }

        public SizeF MeasureString(string text, Font font) => MeasureString(text, font, new SizeF(0, 0), null);
        public SizeF MeasureString(string text, Font font, int width) => MeasureString(text, font, new SizeF(width, 0), null);
        public SizeF MeasureString(string text, Font font, int width, StringFormat format) => MeasureString(text, font, new SizeF(width, 0), format);
        public SizeF MeasureString(string text, Font font, SizeF layoutArea) => MeasureString(text, font, layoutArea, null);
        public SizeF MeasureString(string text, Font font, PointF origin, StringFormat stringFormat) => MeasureString(text, font, new SizeF(0, 0), stringFormat);
        public SizeF MeasureString(string text, Font font, SizeF layoutArea, StringFormat stringFormat)
        {
            int c = 0, l = 0;
            return MeasureString(text, font, layoutArea, stringFormat, ref c, ref l);
        }
        public SizeF MeasureString(string text, Font font, SizeF layoutArea, StringFormat stringFormat, ref int charactersFitted, ref int linesFilled)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (string.IsNullOrEmpty(text)) { charactersFitted = 0; linesFilled = 0; return SizeF.Empty; }
            float em = font.Pixels;
            float pad = StringFormat.Pad(stringFormat, em);
            bool noWrap = stringFormat != null && (stringFormat.FormatFlags & StringFormatFlags.NoWrap) != 0;
            float max = layoutArea.Width > 0 && !noWrap ? Math.Max(1f, layoutArea.Width - 2 * pad) : 0;
            float[] m = CanvasPal.MeasureText(font.Id, text, em, max);
            charactersFitted = text.Length;
            linesFilled = (int)m[2];
            float w = m[0] + 2 * pad, h = m[1];
            if (layoutArea.Width > 0) w = Math.Min(w, layoutArea.Width);
            if (layoutArea.Height > 0 && h > layoutArea.Height)
            {
                int fit = Math.Max(1, (int)(layoutArea.Height / m[3]));
                linesFilled = fit;
                h = fit * m[3];
            }
            return new SizeF(w, h);
        }

        public Region[] MeasureCharacterRanges(string text, Font font, RectangleF layoutRect, StringFormat stringFormat)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            text = text ?? "";
            CharacterRange[] want = stringFormat == null ? new CharacterRange[0] : stringFormat.Measurable;
            var result = new Region[want.Length];
            if (want.Length == 0) return result;
            float em = font.Pixels;
            float[] place = StringFormat.Place(stringFormat, layoutRect, em, (int)font.Style);
            // the same origin adjustment DrawString makes for a point layout
            if (layoutRect.Width == 0 && StringFormat.HAlign(stringFormat) != 0)
            {
                SizeF sz = MeasureString(text, font, PointF.Empty, stringFormat);
                place[0] -= StringFormat.HAlign(stringFormat) == 1 ? sz.Width / 2 : sz.Width;
            }
            if (layoutRect.Height == 0 && stringFormat.LineAlignment != StringAlignment.Near)
            {
                SizeF sz = MeasureString(text, font, PointF.Empty, stringFormat);
                place[1] -= stringFormat.LineAlignment == StringAlignment.Center ? sz.Height / 2 : sz.Height;
            }
            int[] pairs = new int[want.Length * 2];
            for (int k = 0; k < want.Length; k++)
            {
                if (want[k].First < 0 || want[k].Length < 0 || want[k].First + want[k].Length > text.Length)
                    throw new ArgumentException("Parameter is not valid.");
                pairs[2 * k] = want[k].First;
                pairs[2 * k + 1] = want[k].Length;
            }
            float[] v = CanvasPal.CharacterRanges(font.Id, text, em, place, pairs);
            int at = 0;
            for (int k = 0; k < want.Length; k++)
            {
                int n = at < v.Length ? (int)v[at++] : 0;
                Region r = new Region();
                r.MakeEmpty();
                for (int j = 0; j < n; j++, at += 4) r.Union(new RectangleF(v[at], v[at + 1], v[at + 2], v[at + 3]));
                result[k] = r;
            }
            return result;
        }

        // ---- images ----------------------------------------------------------

        void DrawBitmap(Image image, RectangleF src, RectangleF dst, ImageAttributes attr, float[] extra)
        {
            Check();
            if (image == null) throw new ArgumentNullException(nameof(image));
            Bitmap b = image as Bitmap ?? throw new ArgumentException("Parameter is not valid.");
            int[] px = attr == null ? b.Pixels : attr.Apply(b.Pixels);
            float[] xf = FillXf();
            if (extra != null)
            {
                Matrix m = new Matrix(extra[0], extra[1], extra[2], extra[3], extra[4], extra[5]);
                m.Multiply(new Matrix(xf[0], xf[1], xf[2], xf[3], xf[4], xf[5]), MatrixOrder.Append);
                xf = m.ToArray();
            }
            float[] rects = { src.X, src.Y, src.Width, src.Height, dst.X, dst.Y, dst.Width, dst.Height };
            CanvasPal.DrawImage(target.Pixels, W, H, px, b.Width, b.Height, rects, xf, 1f, Quality, BlendMode, mask);
        }

        RectangleF Full(Image image) => new RectangleF(0, 0, image.Width, image.Height);

        // DrawImage at a point honours the image's resolution, as GDI+ does.
        RectangleF AtPoint(Image image, float x, float y) =>
            new RectangleF(x, y, image.Width * 96f / Math.Max(1f, image.HorizontalResolution), image.Height * 96f / Math.Max(1f, image.VerticalResolution));

        public void DrawImage(Image image, PointF point) => DrawImage(image, point.X, point.Y);
        public void DrawImage(Image image, float x, float y) { if (image == null) throw new ArgumentNullException(nameof(image)); DrawBitmap(image, Full(image), AtPoint(image, x, y), null, null); }
        public void DrawImage(Image image, RectangleF rect) { if (image == null) throw new ArgumentNullException(nameof(image)); DrawBitmap(image, Full(image), rect, null, null); }
        public void DrawImage(Image image, float x, float y, float width, float height) => DrawImage(image, new RectangleF(x, y, width, height));
        public void DrawImage(Image image, Point point) => DrawImage(image, (float)point.X, point.Y);
        public void DrawImage(Image image, int x, int y) => DrawImage(image, (float)x, y);
        public void DrawImage(Image image, Rectangle rect) => DrawImage(image, (RectangleF)rect);
        public void DrawImage(Image image, int x, int y, int width, int height) => DrawImage(image, new RectangleF(x, y, width, height));

        public void DrawImageUnscaled(Image image, Point point) => DrawImageUnscaled(image, point.X, point.Y);
        public void DrawImageUnscaled(Image image, int x, int y) { if (image == null) throw new ArgumentNullException(nameof(image)); DrawBitmap(image, Full(image), new RectangleF(x, y, image.Width, image.Height), null, null); }
        public void DrawImageUnscaled(Image image, Rectangle rect) => DrawImageUnscaled(image, rect.X, rect.Y);
        public void DrawImageUnscaled(Image image, int x, int y, int width, int height) => DrawImageUnscaled(image, x, y);
        public void DrawImageUnscaledAndClipped(Image image, Rectangle rect)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            int w = Math.Min(rect.Width, image.Width), h = Math.Min(rect.Height, image.Height);
            DrawBitmap(image, new RectangleF(0, 0, w, h), new RectangleF(rect.X, rect.Y, w, h), null, null);
        }

        public void DrawImage(Image image, float x, float y, RectangleF srcRect, GraphicsUnit srcUnit) => DrawBitmap(image, srcRect, new RectangleF(x, y, srcRect.Width, srcRect.Height), null, null);
        public void DrawImage(Image image, int x, int y, Rectangle srcRect, GraphicsUnit srcUnit) => DrawBitmap(image, srcRect, new RectangleF(x, y, srcRect.Width, srcRect.Height), null, null);
        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit) => DrawBitmap(image, srcRect, destRect, null, null);
        public void DrawImage(Image image, Rectangle destRect, Rectangle srcRect, GraphicsUnit srcUnit) => DrawBitmap(image, srcRect, destRect, null, null);
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, null, null);
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttrs) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttrs, null);
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttrs, DrawImageAbort callback) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttrs, null);
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttrs, DrawImageAbort callback, IntPtr callbackData) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttrs, null);
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, null, null);
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttr, null);
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr, DrawImageAbort callback) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttr, null);
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttrs, DrawImageAbort callback, IntPtr callbackData) =>
            DrawBitmap(image, new RectangleF(srcX, srcY, srcWidth, srcHeight), destRect, imageAttrs, null);

        /// <summary>The image's source rectangle mapped onto the parallelogram
        /// (upper-left, upper-right, lower-left).</summary>
        void DrawParallelogram(Image image, PointF[] pts, RectangleF src, ImageAttributes attr)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (pts == null) throw new ArgumentNullException("destPoints");
            if (pts.Length != 3 && pts.Length != 4) throw new ArgumentException("Destination points must be an array with a length of 3 or 4. A length of 3 defines a parallelogram with the upper-left, upper-right, and lower-left corners. A length of 4 defines a quadrilateral with the fourth element of the array specifying the lower-right coordinate.");
            Matrix m = new Matrix(src, new[] { pts[0], pts[1], pts[2] });
            DrawBitmap(image, src, src, attr, m.ToArray());
        }

        public void DrawImage(Image image, PointF[] destPoints) => DrawParallelogram(image, destPoints, image == null ? RectangleF.Empty : Full(image), null);
        public void DrawImage(Image image, Point[] destPoints) => DrawImage(image, ToF(destPoints));
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit) => DrawParallelogram(image, destPoints, srcRect, null);
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr) => DrawParallelogram(image, destPoints, srcRect, imageAttr);
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr, DrawImageAbort callback) => DrawParallelogram(image, destPoints, srcRect, imageAttr);
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr, DrawImageAbort callback, int callbackData) => DrawParallelogram(image, destPoints, srcRect, imageAttr);
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit) => DrawParallelogram(image, ToF(destPoints), srcRect, null);
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr) => DrawParallelogram(image, ToF(destPoints), srcRect, imageAttr);
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr, DrawImageAbort callback) => DrawParallelogram(image, ToF(destPoints), srcRect, imageAttr);
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit, ImageAttributes imageAttr, DrawImageAbort callback, int callbackData) => DrawParallelogram(image, ToF(destPoints), srcRect, imageAttr);

        public void DrawIcon(Icon icon, int x, int y) { if (icon == null) throw new ArgumentNullException(nameof(icon)); DrawImage(icon.ToBitmap(), x, y); }
        public void DrawIcon(Icon icon, Rectangle targetRect) { if (icon == null) throw new ArgumentNullException(nameof(icon)); DrawImage(icon.ToBitmap(), targetRect); }
        public void DrawIconUnstretched(Icon icon, Rectangle targetRect) { if (icon == null) throw new ArgumentNullException(nameof(icon)); DrawImageUnscaledAndClipped(icon.ToBitmap(), targetRect); }

        // ---- coordinate spaces --------------------------------------------

        public void TransformPoints(CoordinateSpace destSpace, CoordinateSpace srcSpace, PointF[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            if (destSpace == srcSpace) return;
            Matrix toDevice = Device();
            Matrix world = transform.Clone();
            // World -> Page = world transform; Page -> Device = page scale.
            Matrix m;
            if (srcSpace == CoordinateSpace.World && destSpace == CoordinateSpace.Device) m = toDevice;
            else if (srcSpace == CoordinateSpace.World && destSpace == CoordinateSpace.Page) m = world;
            else if (srcSpace == CoordinateSpace.Page && destSpace == CoordinateSpace.Device) m = new Matrix(PageFactor, 0, 0, PageFactor, 0, 0);
            else if (srcSpace == CoordinateSpace.Device && destSpace == CoordinateSpace.World) { m = toDevice; m.Invert(); }
            else if (srcSpace == CoordinateSpace.Page && destSpace == CoordinateSpace.World) { m = world; m.Invert(); }
            else { m = new Matrix(1 / PageFactor, 0, 0, 1 / PageFactor, 0, 0); }
            m.TransformPoints(pts);
        }
        public void TransformPoints(CoordinateSpace destSpace, CoordinateSpace srcSpace, Point[] pts)
        {
            PointF[] f = ToF(pts);
            TransformPoints(destSpace, srcSpace, f);
            for (int i = 0; i < pts.Length; i++) pts[i] = Point.Round(f[i]);
        }

        public void CopyFromScreen(Point upperLeftSource, Point upperLeftDestination, Size blockRegionSize) => throw new PlatformNotSupportedException("Screen capture is not available to Graphics here.");
        public void CopyFromScreen(int sourceX, int sourceY, int destinationX, int destinationY, Size blockRegionSize) => throw new PlatformNotSupportedException("Screen capture is not available to Graphics here.");
        public void CopyFromScreen(Point upperLeftSource, Point upperLeftDestination, Size blockRegionSize, CopyPixelOperation copyPixelOperation) => throw new PlatformNotSupportedException("Screen capture is not available to Graphics here.");
        public void CopyFromScreen(int sourceX, int sourceY, int destinationX, int destinationY, Size blockRegionSize, CopyPixelOperation copyPixelOperation) => throw new PlatformNotSupportedException("Screen capture is not available to Graphics here.");

        public object GetContextInfo() => null;
        public void GetContextInfo(out PointF offset) { offset = PointF.Empty; }
        public void GetContextInfo(out PointF offset, out Region clip) { offset = PointF.Empty; clip = Clip; }
        public void AddMetafileComment(byte[] data) { }
    }

    /// <summary>An icon as a bitmap (decoded from PNG/BMP data or a Bitmap).</summary>
    public sealed class Icon : MarshalByRefObject, ICloneable, IDisposable
    {
        readonly Bitmap bitmap;
        public Icon(string fileName) { bitmap = new Bitmap(fileName); }
        public Icon(System.IO.Stream stream) { bitmap = new Bitmap(stream); }
        public Icon(Icon original, int width, int height) { bitmap = new Bitmap(original.bitmap, width, height); }
        public Icon(Icon original, Size size) : this(original, size.Width, size.Height) { }
        Icon(Bitmap b) { bitmap = b; }
        public static Icon FromHandle(IntPtr handle) => throw new PlatformNotSupportedException("Icon handles do not exist on this platform.");
        public static Icon ExtractAssociatedIcon(string filePath) => null;
        public int Width => bitmap.Width;
        public int Height => bitmap.Height;
        public Size Size => bitmap.Size;
        public IntPtr Handle => IntPtr.Zero;
        public Bitmap ToBitmap() => (Bitmap)bitmap.Clone();
        public object Clone() => new Icon((Bitmap)bitmap.Clone());
        public void Dispose() { }
        public void Save(System.IO.Stream outputStream) => bitmap.Save(outputStream, ImageFormat.Png);
        public override string ToString() => "(Icon)";
    }
}
