using System.Collections.Generic;

namespace System.Drawing.Drawing2D
{
    /// <summary>A 3x2 affine matrix in GDI+'s row-vector convention:
    /// (x, y) -> (m11 x + m21 y + dx, m12 x + m22 y + dy).</summary>
    public sealed class Matrix : MarshalByRefObject, IDisposable
    {
        internal float m11 = 1, m12, m21, m22 = 1, dx, dy;

        public Matrix() { }
        public Matrix(float m11, float m12, float m21, float m22, float dx, float dy)
        {
            this.m11 = m11; this.m12 = m12; this.m21 = m21; this.m22 = m22; this.dx = dx; this.dy = dy;
        }

        public Matrix(RectangleF rect, PointF[] plgpts)
        {
            if (plgpts == null) throw new ArgumentNullException(nameof(plgpts));
            if (plgpts.Length != 3) throw new ArgumentException("Parameter is not valid.");
            // Maps rect's top-left, top-right, bottom-left onto the three points.
            float sx = rect.Width == 0 ? 1 : rect.Width, sy = rect.Height == 0 ? 1 : rect.Height;
            m11 = (plgpts[1].X - plgpts[0].X) / sx; m12 = (plgpts[1].Y - plgpts[0].Y) / sx;
            m21 = (plgpts[2].X - plgpts[0].X) / sy; m22 = (plgpts[2].Y - plgpts[0].Y) / sy;
            dx = plgpts[0].X - m11 * rect.X - m21 * rect.Y;
            dy = plgpts[0].Y - m12 * rect.X - m22 * rect.Y;
        }

        public Matrix(Rectangle rect, Point[] plgpts)
            : this((RectangleF)rect, plgpts == null ? null : new PointF[] { plgpts[0], plgpts.Length > 1 ? plgpts[1] : default, plgpts.Length > 2 ? plgpts[2] : default })
        {
            if (plgpts != null && plgpts.Length != 3) throw new ArgumentException("Parameter is not valid.");
        }

        public float[] Elements => new float[] { m11, m12, m21, m22, dx, dy };
        public float OffsetX => dx;
        public float OffsetY => dy;
        public bool IsIdentity => m11 == 1 && m12 == 0 && m21 == 0 && m22 == 1 && dx == 0 && dy == 0;
        public bool IsInvertible => Det() != 0;

        float Det() => m11 * m22 - m12 * m21;

        public void Dispose() { }
        public Matrix Clone() => new Matrix(m11, m12, m21, m22, dx, dy);
        public void Reset() { m11 = 1; m12 = 0; m21 = 0; m22 = 1; dx = 0; dy = 0; }

        // this := a * b (a applied first)
        void Set(float a11, float a12, float a21, float a22, float adx, float ady, float b11, float b12, float b21, float b22, float bdx, float bdy)
        {
            float r11 = a11 * b11 + a12 * b21, r12 = a11 * b12 + a12 * b22;
            float r21 = a21 * b11 + a22 * b21, r22 = a21 * b12 + a22 * b22;
            float rdx = adx * b11 + ady * b21 + bdx, rdy = adx * b12 + ady * b22 + bdy;
            m11 = r11; m12 = r12; m21 = r21; m22 = r22; dx = rdx; dy = rdy;
        }

        void Combine(float a11, float a12, float a21, float a22, float adx, float ady, MatrixOrder order)
        {
            if (order == MatrixOrder.Prepend) Set(a11, a12, a21, a22, adx, ady, m11, m12, m21, m22, dx, dy);
            else Set(m11, m12, m21, m22, dx, dy, a11, a12, a21, a22, adx, ady);
        }

        public void Multiply(Matrix matrix) => Multiply(matrix, MatrixOrder.Prepend);
        public void Multiply(Matrix matrix, MatrixOrder order)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            Combine(matrix.m11, matrix.m12, matrix.m21, matrix.m22, matrix.dx, matrix.dy, order);
        }
        public void Translate(float offsetX, float offsetY) => Translate(offsetX, offsetY, MatrixOrder.Prepend);
        public void Translate(float offsetX, float offsetY, MatrixOrder order) => Combine(1, 0, 0, 1, offsetX, offsetY, order);
        public void Scale(float scaleX, float scaleY) => Scale(scaleX, scaleY, MatrixOrder.Prepend);
        public void Scale(float scaleX, float scaleY, MatrixOrder order) => Combine(scaleX, 0, 0, scaleY, 0, 0, order);
        public void Rotate(float angle) => Rotate(angle, MatrixOrder.Prepend);
        public void Rotate(float angle, MatrixOrder order)
        {
            double r = angle * Math.PI / 180.0;
            float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            Combine(c, s, -s, c, 0, 0, order);
        }
        public void RotateAt(float angle, PointF point) => RotateAt(angle, point, MatrixOrder.Prepend);
        public void RotateAt(float angle, PointF point, MatrixOrder order)
        {
            if (order == MatrixOrder.Prepend)
            {
                Translate(point.X, point.Y, order);
                Rotate(angle, order);
                Translate(-point.X, -point.Y, order);
            }
            else
            {
                Translate(-point.X, -point.Y, order);
                Rotate(angle, order);
                Translate(point.X, point.Y, order);
            }
        }
        public void Shear(float shearX, float shearY) => Shear(shearX, shearY, MatrixOrder.Prepend);
        public void Shear(float shearX, float shearY, MatrixOrder order) => Combine(1, shearY, shearX, 1, 0, 0, order);

        public void Invert()
        {
            float d = Det();
            if (d == 0) throw new ArgumentException("Matrix is not invertible.");
            float i11 = m22 / d, i12 = -m12 / d, i21 = -m21 / d, i22 = m11 / d;
            float idx = -(dx * i11 + dy * i21), idy = -(dx * i12 + dy * i22);
            m11 = i11; m12 = i12; m21 = i21; m22 = i22; dx = idx; dy = idy;
        }

        internal PointF Apply(float x, float y) => new PointF(m11 * x + m21 * y + dx, m12 * x + m22 * y + dy);

        public void TransformPoints(PointF[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            for (int i = 0; i < pts.Length; i++) pts[i] = Apply(pts[i].X, pts[i].Y);
        }
        public void TransformPoints(Point[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            for (int i = 0; i < pts.Length; i++) pts[i] = Point.Round(Apply(pts[i].X, pts[i].Y));
        }
        public void TransformVectors(PointF[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(m11 * pts[i].X + m21 * pts[i].Y, m12 * pts[i].X + m22 * pts[i].Y);
        }
        public void TransformVectors(Point[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            for (int i = 0; i < pts.Length; i++) pts[i] = Point.Round(new PointF(m11 * pts[i].X + m21 * pts[i].Y, m12 * pts[i].X + m22 * pts[i].Y));
        }
        public void VectorTransformPoints(Point[] pts) => TransformVectors(pts);

        internal float[] ToArray() => new float[] { m11, m12, m21, m22, dx, dy };

        public override bool Equals(object obj) => obj is Matrix m && m.m11 == m11 && m.m12 == m12 && m.m21 == m21 && m.m22 == m22 && m.dx == dx && m.dy == dy;
        public override int GetHashCode() => m11.GetHashCode() ^ m12.GetHashCode() * 3 ^ m21.GetHashCode() * 7 ^ m22.GetHashCode() * 11 ^ dx.GetHashCode() * 13 ^ dy.GetHashCode() * 17;
    }

    public sealed class Blend
    {
        public Blend() { Factors = new float[1]; Positions = new float[1]; }
        public Blend(int count) { Factors = new float[count]; Positions = new float[count]; }
        public float[] Factors { get; set; }
        public float[] Positions { get; set; }
    }

    public sealed class ColorBlend
    {
        public ColorBlend() { Colors = new Color[1]; Positions = new float[1]; }
        public ColorBlend(int count) { Colors = new Color[count]; Positions = new float[count]; }
        public Color[] Colors { get; set; }
        public float[] Positions { get; set; }
    }

    public sealed class GraphicsState : MarshalByRefObject
    {
        internal readonly Graphics.State Saved;
        internal GraphicsState(Graphics.State s) { Saved = s; }
    }

    public sealed class GraphicsContainer : MarshalByRefObject
    {
        internal readonly Graphics.State Saved;
        internal GraphicsContainer(Graphics.State s) { Saved = s; }
    }

    public sealed class PathData
    {
        public PathData() { }
        public PointF[] Points { get; set; }
        public byte[] Types { get; set; }
    }

    /// <summary>Figures of lines, Beziers, arcs and closed shapes, with the GDI+
    /// figure rules: inside an open figure each Add* connects to the last point.</summary>
    public sealed class GraphicsPath : MarshalByRefObject, ICloneable, IDisposable
    {
        internal System.Drawing.PathBuffer Cmds = new System.Drawing.PathBuffer();
        bool open;
        PointF last;
        PointF figureStart;

        public GraphicsPath() : this(FillMode.Alternate) { }
        public GraphicsPath(FillMode fillMode) { FillMode = fillMode; }
        public GraphicsPath(PointF[] pts, byte[] types) : this(pts, types, FillMode.Alternate) { }
        public GraphicsPath(Point[] pts, byte[] types) : this(ToF(pts), types, FillMode.Alternate) { }
        public GraphicsPath(Point[] pts, byte[] types, FillMode fillMode) : this(ToF(pts), types, fillMode) { }
        public GraphicsPath(PointF[] pts, byte[] types, FillMode fillMode)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            if (types == null || types.Length != pts.Length) throw new ArgumentException("Parameter is not valid.");
            FillMode = fillMode;
            for (int i = 0; i < pts.Length; i++)
            {
                int t = types[i] & 7;
                if (t == 0) { Cmds.MoveTo(pts[i].X, pts[i].Y); figureStart = pts[i]; }
                else if (t == 3 && i + 2 < pts.Length)
                {
                    Cmds.CubicTo(pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y, pts[i + 2].X, pts[i + 2].Y);
                    i += 2;
                }
                else Cmds.LineTo(pts[i].X, pts[i].Y);
                last = pts[i];
                open = true;
                if ((types[i] & 0x80) != 0) { Cmds.Close(); open = false; last = figureStart; }
            }
        }

        static PointF[] ToF(Point[] p)
        {
            if (p == null) throw new ArgumentNullException("points");
            PointF[] r = new PointF[p.Length];
            for (int i = 0; i < p.Length; i++) r[i] = p[i];
            return r;
        }

        public FillMode FillMode { get; set; }

        internal float[] Commands => Cmds.ToArray();

        public object Clone()
        {
            GraphicsPath p = new GraphicsPath(FillMode);
            p.Cmds.Append(Commands);
            p.open = open; p.last = last; p.figureStart = figureStart;
            return p;
        }
        public void Dispose() { }
        public void Reset() { Cmds.Clear(); open = false; FillMode = FillMode.Alternate; }
        public void StartFigure() { open = false; }
        public void CloseFigure() { if (open) { Cmds.Close(); open = false; last = figureStart; } }
        public void CloseAllFigures() => CloseFigure();
        public void SetMarkers() { }
        public void ClearMarkers() { }
        public void Reverse()
        {
            // Reverses each figure's point order (as GDI+ does for its point list).
            PointF[] pts = PathPoints;
            byte[] types = PathTypes;
            if (pts.Length == 0) return;
            Array.Reverse(pts);
            Array.Reverse(types);
            byte[] fixedTypes = new byte[types.Length];
            for (int i = 0; i < types.Length; i++) fixedTypes[i] = (byte)(i == 0 ? 0 : (types[i - 1] & 7) == 0 ? 1 : types[i - 1] & 7);
            GraphicsPath r = new GraphicsPath(pts, fixedTypes, FillMode);
            Cmds = r.Cmds; open = true; last = pts[pts.Length - 1];
        }

        public PointF GetLastPoint() => last;

        public int PointCount => PathPoints.Length;

        /// <summary>Control points: moves, lines and (cubic) Bezier points, arcs
        /// and ellipses expanded as GDI+ stores them.</summary>
        public PointF[] PathPoints
        {
            get
            {
                Expand(out PointF[] pts, out byte[] _);
                return pts;
            }
        }

        public byte[] PathTypes
        {
            get
            {
                Expand(out PointF[] _, out byte[] types);
                return types;
            }
        }

        public System.Drawing.Drawing2D.PathData PathData => new System.Drawing.Drawing2D.PathData { Points = PathPoints, Types = PathTypes };

        void Expand(out PointF[] pts, out byte[] types)
        {
            float[] c = CanvasPal.PathTransform(Commands, null);
            List<PointF> p = new List<PointF>();
            List<byte> t = new List<byte>();
            PointF cur = default;
            int i = 0;
            while (i < c.Length)
            {
                int v = (int)c[i++];
                switch (v)
                {
                    case 0: cur = new PointF(c[i], c[i + 1]); p.Add(cur); t.Add(0); i += 2; break;
                    case 1: cur = new PointF(c[i], c[i + 1]); p.Add(cur); t.Add(1); i += 2; break;
                    case 2:
                        {
                            PointF q = new PointF(c[i], c[i + 1]), e = new PointF(c[i + 2], c[i + 3]);
                            p.Add(new PointF(cur.X + 2f / 3f * (q.X - cur.X), cur.Y + 2f / 3f * (q.Y - cur.Y))); t.Add(3);
                            p.Add(new PointF(e.X + 2f / 3f * (q.X - e.X), e.Y + 2f / 3f * (q.Y - e.Y))); t.Add(3);
                            p.Add(e); t.Add(3); cur = e; i += 4; break;
                        }
                    case 3:
                        p.Add(new PointF(c[i], c[i + 1])); t.Add(3);
                        p.Add(new PointF(c[i + 2], c[i + 3])); t.Add(3);
                        cur = new PointF(c[i + 4], c[i + 5]); p.Add(cur); t.Add(3); i += 6; break;
                    case 4: if (t.Count > 0) t[t.Count - 1] = (byte)(t[t.Count - 1] | 0x80); break;
                    default: i = c.Length; break;
                }
            }
            pts = p.ToArray();
            types = t.ToArray();
        }

        public bool IsVisible(float x, float y) => CanvasPal.PathContains(Commands, x, y, FillMode == FillMode.Alternate);
        public bool IsVisible(PointF point) => IsVisible(point.X, point.Y);
        public bool IsVisible(float x, float y, Graphics graphics) => IsVisible(x, y);
        public bool IsVisible(PointF pt, Graphics graphics) => IsVisible(pt.X, pt.Y);
        public bool IsVisible(int x, int y) => IsVisible((float)x, y);
        public bool IsVisible(Point point) => IsVisible((float)point.X, point.Y);
        public bool IsVisible(int x, int y, Graphics graphics) => IsVisible((float)x, y);
        public bool IsVisible(Point pt, Graphics graphics) => IsVisible((float)pt.X, pt.Y);

        public bool IsOutlineVisible(float x, float y, Pen pen)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            float[] w = CanvasPal.PathWiden(Commands, pen.StrokeRecord(1f), null);
            return CanvasPal.PathContains(w, x, y, false);
        }
        public bool IsOutlineVisible(PointF point, Pen pen) => IsOutlineVisible(point.X, point.Y, pen);
        public bool IsOutlineVisible(float x, float y, Pen pen, Graphics graphics) => IsOutlineVisible(x, y, pen);
        public bool IsOutlineVisible(PointF pt, Pen pen, Graphics graphics) => IsOutlineVisible(pt.X, pt.Y, pen);
        public bool IsOutlineVisible(int x, int y, Pen pen) => IsOutlineVisible((float)x, y, pen);
        public bool IsOutlineVisible(Point point, Pen pen) => IsOutlineVisible((float)point.X, point.Y, pen);
        public bool IsOutlineVisible(int x, int y, Pen pen, Graphics graphics) => IsOutlineVisible((float)x, y, pen);
        public bool IsOutlineVisible(Point pt, Pen pen, Graphics graphics) => IsOutlineVisible((float)pt.X, pt.Y, pen);

        void Begin(float x, float y)
        {
            if (!open) { Cmds.MoveTo(x, y); figureStart = new PointF(x, y); open = true; }
            else if (last.X != x || last.Y != y) Cmds.LineTo(x, y);
            last = new PointF(x, y);
        }

        void To(float x, float y) { Cmds.LineTo(x, y); last = new PointF(x, y); }

        public void AddLine(PointF pt1, PointF pt2) => AddLine(pt1.X, pt1.Y, pt2.X, pt2.Y);
        public void AddLine(float x1, float y1, float x2, float y2) { Begin(x1, y1); To(x2, y2); }
        public void AddLine(Point pt1, Point pt2) => AddLine(pt1.X, pt1.Y, pt2.X, pt2.Y);
        public void AddLine(int x1, int y1, int x2, int y2) => AddLine((float)x1, y1, x2, y2);
        public void AddLines(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length == 0) throw new ArgumentException("Parameter is not valid.");
            Begin(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++) To(points[i].X, points[i].Y);
        }
        public void AddLines(ReadOnlySpan<PointF> points) => AddLines(points.ToArray());
        public void AddLines(Point[] points) => AddLines(ToF(points));
        public void AddLines(ReadOnlySpan<Point> points) => AddLines(points.ToArray());

        public void AddArc(RectangleF rect, float startAngle, float sweepAngle) => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void AddArc(Rectangle rect, float startAngle, float sweepAngle) => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void AddArc(int x, int y, int width, int height, float startAngle, float sweepAngle) => AddArc((float)x, y, width, height, startAngle, sweepAngle);
        public void AddArc(float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            bool connect = open;
            if (!open) open = true;
            Cmds.Arc(x, y, width, height, startAngle, sweepAngle, connect);
            last = ArcPoint(x, y, width, height, startAngle + sweepAngle);
            if (!connect) figureStart = ArcPoint(x, y, width, height, startAngle);
        }

        static PointF ArcPoint(float x, float y, float w, float h, float deg)
        {
            double a = deg * Math.PI / 180, rx = w / 2.0, ry = h / 2.0;
            double t = Math.Atan2(rx * Math.Sin(a), ry * Math.Cos(a));
            return new PointF((float)(x + rx + rx * Math.Cos(t)), (float)(y + ry + ry * Math.Sin(t)));
        }

        public void AddBezier(PointF pt1, PointF pt2, PointF pt3, PointF pt4) => AddBezier(pt1.X, pt1.Y, pt2.X, pt2.Y, pt3.X, pt3.Y, pt4.X, pt4.Y);
        public void AddBezier(Point pt1, Point pt2, Point pt3, Point pt4) => AddBezier(pt1.X, pt1.Y, pt2.X, pt2.Y, pt3.X, pt3.Y, pt4.X, pt4.Y);
        public void AddBezier(int x1, int y1, int x2, int y2, int x3, int y3, int x4, int y4) => AddBezier((float)x1, y1, x2, y2, x3, y3, x4, y4);
        public void AddBezier(float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4)
        {
            Begin(x1, y1);
            Cmds.CubicTo(x2, y2, x3, y3, x4, y4);
            last = new PointF(x4, y4);
        }
        public void AddBeziers(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 4 || (points.Length - 1) % 3 != 0) throw new ArgumentException("Parameter is not valid.");
            Begin(points[0].X, points[0].Y);
            for (int i = 1; i + 2 < points.Length; i += 3)
            {
                Cmds.CubicTo(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y, points[i + 2].X, points[i + 2].Y);
                last = points[i + 2];
            }
        }
        public void AddBeziers(ReadOnlySpan<PointF> points) => AddBeziers(points.ToArray());
        public void AddBeziers(Point[] points) => AddBeziers(ToF(points));
        public void AddBeziers(ReadOnlySpan<Point> points) => AddBeziers(points.ToArray());

        /// <summary>Cardinal spline through the points, as Bezier segments.</summary>
        internal static void Cardinal(PointF[] p, int offset, int segments, float tension, bool closed, Action<PointF> begin, Action<PointF, PointF, PointF> cubic)
        {
            int n = p.Length;
            float t = tension / 3f;
            Func<int, PointF> at = k => closed ? p[((k % n) + n) % n] : p[Math.Max(0, Math.Min(n - 1, k))];
            begin(p[offset]);
            int count = closed ? n : segments;
            for (int i = offset; i < offset + count; i++)
            {
                PointF p0 = at(i - 1), p1 = at(i), p2 = at(i + 1), p3 = at(i + 2);
                PointF c1 = new PointF(p1.X + t * (p2.X - p0.X), p1.Y + t * (p2.Y - p0.Y));
                PointF c2 = new PointF(p2.X - t * (p3.X - p1.X), p2.Y - t * (p3.Y - p1.Y));
                cubic(c1, c2, p2);
            }
        }

        public void AddCurve(PointF[] points) => AddCurve(points, 0.5f);
        public void AddCurve(PointF[] points, float tension)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            AddCurve(points, 0, points.Length - 1, tension);
        }
        public void AddCurve(PointF[] points, int offset, int numberOfSegments, float tension)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 2 || offset < 0 || numberOfSegments < 1 || offset + numberOfSegments >= points.Length) throw new ArgumentException("Parameter is not valid.");
            Cardinal(points, offset, numberOfSegments, tension, false, s => Begin(s.X, s.Y), (a, b, e) => { Cmds.CubicTo(a.X, a.Y, b.X, b.Y, e.X, e.Y); last = e; });
        }
        public void AddCurve(ReadOnlySpan<PointF> points) => AddCurve(points.ToArray());
        public void AddCurve(ReadOnlySpan<PointF> points, float tension) => AddCurve(points.ToArray(), tension);
        public void AddCurve(Point[] points) => AddCurve(ToF(points));
        public void AddCurve(Point[] points, float tension) => AddCurve(ToF(points), tension);
        public void AddCurve(Point[] points, int offset, int numberOfSegments, float tension) => AddCurve(ToF(points), offset, numberOfSegments, tension);
        public void AddCurve(ReadOnlySpan<Point> points) => AddCurve(points.ToArray());
        public void AddCurve(ReadOnlySpan<Point> points, float tension) => AddCurve(points.ToArray(), tension);

        public void AddClosedCurve(PointF[] points) => AddClosedCurve(points, 0.5f);
        public void AddClosedCurve(PointF[] points, float tension)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 3) throw new ArgumentException("Parameter is not valid.");
            open = false;
            Cardinal(points, 0, points.Length, tension, true, s => Begin(s.X, s.Y), (a, b, e) => { Cmds.CubicTo(a.X, a.Y, b.X, b.Y, e.X, e.Y); last = e; });
            CloseFigure();
        }
        public void AddClosedCurve(ReadOnlySpan<PointF> points) => AddClosedCurve(points.ToArray());
        public void AddClosedCurve(ReadOnlySpan<PointF> points, float tension) => AddClosedCurve(points.ToArray(), tension);
        public void AddClosedCurve(Point[] points) => AddClosedCurve(ToF(points));
        public void AddClosedCurve(Point[] points, float tension) => AddClosedCurve(ToF(points), tension);
        public void AddClosedCurve(ReadOnlySpan<Point> points) => AddClosedCurve(points.ToArray());
        public void AddClosedCurve(ReadOnlySpan<Point> points, float tension) => AddClosedCurve(points.ToArray(), tension);

        public void AddRectangle(RectangleF rect)
        {
            if (rect.Width == 0 || rect.Height == 0) return;
            open = false;
            Cmds.Rect(rect.X, rect.Y, rect.Width, rect.Height);
            last = figureStart = rect.Location;
        }
        public void AddRectangle(Rectangle rect) => AddRectangle((RectangleF)rect);
        public void AddRectangles(RectangleF[] rects) { if (rects == null) throw new ArgumentNullException(nameof(rects)); foreach (RectangleF r in rects) AddRectangle(r); }
        public void AddRectangles(ReadOnlySpan<RectangleF> rects) => AddRectangles(rects.ToArray());
        public void AddRectangles(Rectangle[] rects) { if (rects == null) throw new ArgumentNullException(nameof(rects)); foreach (Rectangle r in rects) AddRectangle(r); }
        public void AddRectangles(ReadOnlySpan<Rectangle> rects) => AddRectangles(rects.ToArray());

        public void AddRoundedRectangle(Rectangle rect, Size radius) => AddRoundedRectangle((RectangleF)rect, radius);
        public void AddRoundedRectangle(RectangleF rect, SizeF radius)
        {
            open = false;
            Cmds.Add(8, rect.X, rect.Y);
            Cmds.Add(rect.Width, rect.Height, radius.Width / 2);
            Cmds.Add(radius.Height / 2);
            last = figureStart = rect.Location;
        }

        public void AddEllipse(RectangleF rect) => AddEllipse(rect.X, rect.Y, rect.Width, rect.Height);
        public void AddEllipse(Rectangle rect) => AddEllipse(rect.X, rect.Y, rect.Width, rect.Height);
        public void AddEllipse(int x, int y, int width, int height) => AddEllipse((float)x, y, width, height);
        public void AddEllipse(float x, float y, float width, float height)
        {
            open = false;
            Cmds.Oval(x, y, width, height);
            last = figureStart = new PointF(x + width, y + height / 2);
        }

        public void AddPie(Rectangle rect, float startAngle, float sweepAngle) => AddPie(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);
        public void AddPie(int x, int y, int width, int height, float startAngle, float sweepAngle) => AddPie((float)x, y, width, height, startAngle, sweepAngle);
        public void AddPie(float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            open = false;
            Cmds.Pie(x, y, width, height, startAngle, sweepAngle);
            last = figureStart = new PointF(x + width / 2, y + height / 2);
        }

        public void AddPolygon(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 3) throw new ArgumentException("Parameter is not valid.");
            open = false;
            Begin(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++) To(points[i].X, points[i].Y);
            CloseFigure();
        }
        public void AddPolygon(ReadOnlySpan<PointF> points) => AddPolygon(points.ToArray());
        public void AddPolygon(Point[] points) => AddPolygon(ToF(points));
        public void AddPolygon(ReadOnlySpan<Point> points) => AddPolygon(points.ToArray());

        public void AddPath(GraphicsPath addingPath, bool connect)
        {
            if (addingPath == null) throw new ArgumentNullException(nameof(addingPath));
            float[] c = addingPath.Commands;
            if (connect && open && c.Length >= 3 && c[0] == 0) c[0] = 1;
            Cmds.Append(c);
            open = addingPath.open || (connect && open);
            last = addingPath.last;
        }

        public void AddString(string s, FontFamily family, int style, float emSize, PointF origin, StringFormat format) =>
            AddString(s, family, style, emSize, new RectangleF(origin.X, origin.Y, 0, 0), format);
        public void AddString(string s, FontFamily family, int style, float emSize, Point origin, StringFormat format) =>
            AddString(s, family, style, emSize, new RectangleF(origin.X, origin.Y, 0, 0), format);
        public void AddString(string s, FontFamily family, int style, float emSize, Rectangle layoutRect, StringFormat format) =>
            AddString(s, family, style, emSize, (RectangleF)layoutRect, format);
        public void AddString(string s, FontFamily family, int style, float emSize, RectangleF layoutRect, StringFormat format)
        {
            if (family == null) throw new ArgumentNullException(nameof(family));
            if (string.IsNullOrEmpty(s)) return;
            int id = CanvasPal.Font(family.Name, style & 3);
            float[] place = StringFormat.Place(format, layoutRect, emSize, style);
            open = false;
            Cmds.Append(CanvasPal.TextPath(id, s, emSize, place));
        }

        public void Transform(Matrix matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            if (matrix.IsIdentity) return;
            float[] c = CanvasPal.PathTransform(Commands, matrix.ToArray());
            Cmds.Clear();
            Cmds.Append(c);
            last = matrix.Apply(last.X, last.Y);
            figureStart = matrix.Apply(figureStart.X, figureStart.Y);
        }

        public RectangleF GetBounds() => GetBounds(null, null);
        public RectangleF GetBounds(Matrix matrix) => GetBounds(matrix, null);
        public RectangleF GetBounds(Matrix matrix, Pen pen)
        {
            float[] c = Commands;
            if (matrix != null) c = CanvasPal.PathTransform(c, matrix.ToArray());
            if (pen != null) c = CanvasPal.PathWiden(c, pen.StrokeRecord(1f), null);
            float[] b = CanvasPal.PathBounds(c);
            return new RectangleF(b[0], b[1], b[2], b[3]);
        }

        public void Flatten() => Flatten(null, 0.25f);
        public void Flatten(Matrix matrix) => Flatten(matrix, 0.25f);
        public void Flatten(Matrix matrix, float flatness)
        {
            float[] c = Commands;
            if (matrix != null) c = CanvasPal.PathTransform(c, matrix.ToArray());
            c = CanvasPal.PathFlatten(c, flatness);
            Cmds.Clear();
            Cmds.Append(c);
        }

        public void Widen(Pen pen) => Widen(pen, null, 0.25f);
        public void Widen(Pen pen, Matrix matrix) => Widen(pen, matrix, 0.25f);
        public void Widen(Pen pen, Matrix matrix, float flatness)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            float[] c = CanvasPal.PathWiden(Commands, pen.StrokeRecord(1f), matrix?.ToArray());
            Cmds.Clear();
            Cmds.Append(c);
            FillMode = FillMode.Winding;
        }

        public void Warp(PointF[] destPoints, RectangleF srcRect) => Warp(destPoints, srcRect, null, WarpMode.Perspective, 0.25f);
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix matrix) => Warp(destPoints, srcRect, matrix, WarpMode.Perspective, 0.25f);
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix matrix, WarpMode warpMode) => Warp(destPoints, srcRect, matrix, warpMode, 0.25f);
        /// <summary>Bilinear warp of the flattened path into the destination quad
        /// (perspective is approximated by the bilinear map).</summary>
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix matrix, WarpMode warpMode, float flatness)
        {
            if (destPoints == null) throw new ArgumentNullException(nameof(destPoints));
            if (destPoints.Length < 3) throw new ArgumentException("Parameter is not valid.");
            float[] c = Commands;
            if (matrix != null) c = CanvasPal.PathTransform(c, matrix.ToArray());
            c = CanvasPal.PathFlatten(c, flatness);
            PointF p0 = destPoints[0], p1 = destPoints[1], p2 = destPoints[2];
            PointF p3 = destPoints.Length > 3 ? destPoints[3] : new PointF(p1.X + p2.X - p0.X, p1.Y + p2.Y - p0.Y);
            for (int i = 0; i < c.Length;)
            {
                int v = (int)c[i++];
                if (v == 0 || v == 1)
                {
                    float u = srcRect.Width == 0 ? 0 : (c[i] - srcRect.X) / srcRect.Width;
                    float w = srcRect.Height == 0 ? 0 : (c[i + 1] - srcRect.Y) / srcRect.Height;
                    c[i] = (1 - u) * (1 - w) * p0.X + u * (1 - w) * p1.X + (1 - u) * w * p2.X + u * w * p3.X;
                    c[i + 1] = (1 - u) * (1 - w) * p0.Y + u * (1 - w) * p1.Y + (1 - u) * w * p2.Y + u * w * p3.Y;
                    i += 2;
                }
            }
            Cmds.Clear();
            Cmds.Append(c);
        }
    }
}
