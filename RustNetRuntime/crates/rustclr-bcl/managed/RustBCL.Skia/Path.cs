using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SkiaSharp
{
    public class SKPath : SKObject
    {
        internal PathBuffer Cmd = new PathBuffer();
        SKPoint last;
        SKPoint figureStart;
        bool open;
        int verbs;

        public SKPath() { }
        public SKPath(SKPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            Cmd.Append(path.Commands);
            last = path.last; figureStart = path.figureStart; open = path.open; verbs = path.verbs; FillType = path.FillType;
        }

        internal float[] Commands => Cmd.ToArray();
        internal void AppendCommands(float[] c)
        {
            if (c == null || c.Length == 0) return;
            Cmd.Append(c);
            open = false;
            verbs += 1;
            // the last point of the appended stream
            for (int i = c.Length - 1; i >= 1; i--)
                if (c[i - 1] == 0 || c[i - 1] == 1) { last = new SKPoint(c[i], c.Length > i + 1 ? c[i + 1] : 0); break; }
        }

        public SKPathFillType FillType { get; set; }
        public SKPathConvexity Convexity => SKPathConvexity.Unknown;
        public bool IsConvex => false;
        public bool IsConcave => true;
        public bool IsEmpty => Cmd.Count == 0;
        public bool IsOval { get; private set; }
        public bool IsRoundRect { get; private set; }
        public bool IsLine => verbs == 2 && PointCount == 2;
        public bool IsRect { get; private set; }
        public SKPathSegmentMask SegmentMasks => SKPathSegmentMask.Line | SKPathSegmentMask.Cubic;
        public int VerbCount => verbs;
        public int PointCount => Points.Length;
        public SKPoint this[int index] => Points[index];
        public SKPoint LastPoint => last;
        internal bool EvenOdd => FillType == SKPathFillType.EvenOdd || FillType == SKPathFillType.InverseEvenOdd;

        public SKPoint[] Points
        {
            get
            {
                float[] c = CanvasPal.PathTransform(Commands, null);
                List<SKPoint> p = new List<SKPoint>();
                for (int i = 0; i < c.Length;)
                {
                    int v = (int)c[i++];
                    int n = v == 0 || v == 1 ? 2 : v == 2 ? 4 : v == 3 ? 6 : 0;
                    for (int k = 0; k < n; k += 2) p.Add(new SKPoint(c[i + k], c[i + k + 1]));
                    i += n;
                    if (v > 4) break;
                }
                return p.ToArray();
            }
        }

        public SKRect Bounds => TightBounds;
        public SKRect TightBounds
        {
            get
            {
                if (IsEmpty) return SKRect.Empty;
                float[] b = CanvasPal.PathBounds(Commands);
                return SKRect.Create(b[0], b[1], b[2], b[3]);
            }
        }
        public SKRect GetOvalBounds() => IsOval ? Bounds : SKRect.Empty;
        public SKRoundRect GetRoundRect() => IsRoundRect ? new SKRoundRect(Bounds) : null;
        public SKPoint[] GetLine() => IsLine ? Points : null;
        public SKRect GetRect() => IsRect ? Bounds : SKRect.Empty;
        public SKRect GetRect(out bool isClosed, out SKPathDirection direction) { isClosed = IsRect; direction = SKPathDirection.Clockwise; return GetRect(); }
        public SKPoint GetPoint(int index) => Points[index];
        public SKPoint[] GetPoints(int max)
        {
            SKPoint[] all = Points;
            SKPoint[] r = new SKPoint[Math.Min(max, all.Length)];
            Array.Copy(all, r, r.Length);
            return r;
        }
        public int GetPoints(SKPoint[] points, int max)
        {
            SKPoint[] all = Points;
            int n = Math.Min(Math.Min(max, all.Length), points.Length);
            Array.Copy(all, points, n);
            return all.Length;
        }
        public bool GetBounds(out SKRect rect) { rect = Bounds; return !IsEmpty; }
        public SKRect ComputeTightBounds() => TightBounds;
        public bool GetTightBounds(out SKRect result) { result = TightBounds; return !IsEmpty; }

        public bool Contains(float x, float y)
        {
            if (IsEmpty) return FillType == SKPathFillType.InverseWinding || FillType == SKPathFillType.InverseEvenOdd;
            bool inside = CanvasPal.PathContains(Commands, x, y, EvenOdd);
            return FillType == SKPathFillType.InverseWinding || FillType == SKPathFillType.InverseEvenOdd ? !inside : inside;
        }

        void Shape() { IsOval = false; IsRect = false; IsRoundRect = false; }

        void Ensure()
        {
            if (!open) { Cmd.MoveTo(last.X, last.Y); figureStart = last; open = true; verbs++; }
        }

        public void MoveTo(SKPoint point) => MoveTo(point.X, point.Y);
        public void MoveTo(float x, float y) { Shape(); Cmd.MoveTo(x, y); last = figureStart = new SKPoint(x, y); open = true; verbs++; }
        public void RMoveTo(SKPoint point) => RMoveTo(point.X, point.Y);
        public void RMoveTo(float dx, float dy) => MoveTo(last.X + dx, last.Y + dy);
        public void LineTo(SKPoint point) => LineTo(point.X, point.Y);
        public void LineTo(float x, float y) { Shape(); Ensure(); Cmd.LineTo(x, y); last = new SKPoint(x, y); verbs++; }
        public void RLineTo(SKPoint point) => RLineTo(point.X, point.Y);
        public void RLineTo(float dx, float dy) => LineTo(last.X + dx, last.Y + dy);
        public void QuadTo(SKPoint point0, SKPoint point1) => QuadTo(point0.X, point0.Y, point1.X, point1.Y);
        public void QuadTo(float x0, float y0, float x1, float y1) { Shape(); Ensure(); Cmd.Add(2, x0, y0); Cmd.Add(x1, y1); last = new SKPoint(x1, y1); verbs++; }
        public void RQuadTo(SKPoint point0, SKPoint point1) => RQuadTo(point0.X, point0.Y, point1.X, point1.Y);
        public void RQuadTo(float dx0, float dy0, float dx1, float dy1) => QuadTo(last.X + dx0, last.Y + dy0, last.X + dx1, last.Y + dy1);
        public void ConicTo(SKPoint point0, SKPoint point1, float w) => ConicTo(point0.X, point0.Y, point1.X, point1.Y, w);
        public void ConicTo(float x0, float y0, float x1, float y1, float w)
        {
            // A rational quadratic, approximated by one cubic.
            float k = 4f * w / (3f * (1f + w));
            SKPoint p0 = last;
            CubicTo(p0.X + k * (x0 - p0.X), p0.Y + k * (y0 - p0.Y), x1 + k * (x0 - x1), y1 + k * (y0 - y1), x1, y1);
        }
        public void RConicTo(SKPoint point0, SKPoint point1, float w) => RConicTo(point0.X, point0.Y, point1.X, point1.Y, w);
        public void RConicTo(float dx0, float dy0, float dx1, float dy1, float w) => ConicTo(last.X + dx0, last.Y + dy0, last.X + dx1, last.Y + dy1, w);
        public void CubicTo(SKPoint point0, SKPoint point1, SKPoint point2) => CubicTo(point0.X, point0.Y, point1.X, point1.Y, point2.X, point2.Y);
        public void CubicTo(float x0, float y0, float x1, float y1, float x2, float y2) { Shape(); Ensure(); Cmd.CubicTo(x0, y0, x1, y1, x2, y2); last = new SKPoint(x2, y2); verbs++; }
        public void RCubicTo(SKPoint point0, SKPoint point1, SKPoint point2) => RCubicTo(point0.X, point0.Y, point1.X, point1.Y, point2.X, point2.Y);
        public void RCubicTo(float dx0, float dy0, float dx1, float dy1, float dx2, float dy2) => CubicTo(last.X + dx0, last.Y + dy0, last.X + dx1, last.Y + dy1, last.X + dx2, last.Y + dy2);

        public void ArcTo(SKPoint r, float xAxisRotate, SKPathArcSize largeArc, SKPathDirection sweep, SKPoint xy) => ArcTo(r.X, r.Y, xAxisRotate, largeArc, sweep, xy.X, xy.Y);
        public void ArcTo(float rx, float ry, float xAxisRotate, SKPathArcSize largeArc, SKPathDirection sweep, float x, float y)
        {
            Shape(); Ensure();
            Cmd.Add(10, rx, ry); Cmd.Add(xAxisRotate, largeArc == SKPathArcSize.Large ? 1 : 0, sweep == SKPathDirection.Clockwise ? 1 : 0); Cmd.Add(x, y);
            last = new SKPoint(x, y); verbs++;
        }
        public void RArcTo(SKPoint r, float xAxisRotate, SKPathArcSize largeArc, SKPathDirection sweep, SKPoint xy) => RArcTo(r.X, r.Y, xAxisRotate, largeArc, sweep, xy.X, xy.Y);
        public void RArcTo(float rx, float ry, float xAxisRotate, SKPathArcSize largeArc, SKPathDirection sweep, float x, float y) => ArcTo(rx, ry, xAxisRotate, largeArc, sweep, last.X + x, last.Y + y);
        public void ArcTo(SKRect oval, float startAngle, float sweepAngle, bool forceMoveTo)
        {
            Shape();
            bool connect = open && !forceMoveTo;
            Cmd.Arc(oval.Left, oval.Top, oval.Width, oval.Height, startAngle, sweepAngle, connect);
            if (!connect) { figureStart = ArcPoint(oval, startAngle); }
            open = true;
            last = ArcPoint(oval, startAngle + sweepAngle);
            verbs++;
        }
        public void ArcTo(SKPoint point1, SKPoint point2, float radius) => ArcTo(point1.X, point1.Y, point2.X, point2.Y, radius);
        public void ArcTo(float x1, float y1, float x2, float y2, float radius)
        {
            Shape(); Ensure();
            Cmd.Add(11, x1, y1); Cmd.Add(x2, y2, radius);
            last = new SKPoint(x2, y2); // approximately: the arc ends on the second line
            verbs++;
        }

        static SKPoint ArcPoint(SKRect oval, float deg)
        {
            double a = deg * Math.PI / 180, rx = oval.Width / 2.0, ry = oval.Height / 2.0;
            double t = Math.Atan2(rx * Math.Sin(a), ry * Math.Cos(a));
            return new SKPoint((float)(oval.MidX + rx * Math.Cos(t)), (float)(oval.MidY + ry * Math.Sin(t)));
        }

        public void Close()
        {
            if (open) { Cmd.Close(); open = false; last = figureStart; verbs++; }
        }

        public void Rewind() => Reset();
        public void Reset() { Cmd.Clear(); open = false; last = figureStart = SKPoint.Empty; verbs = 0; FillType = SKPathFillType.Winding; Shape(); }

        public void AddRect(SKRect rect, SKPathDirection direction = SKPathDirection.Clockwise)
        {
            bool first = IsEmpty;
            if (direction == SKPathDirection.Clockwise) Cmd.Rect(rect.Left, rect.Top, rect.Width, rect.Height);
            else { Cmd.MoveTo(rect.Left, rect.Top); Cmd.LineTo(rect.Left, rect.Bottom); Cmd.LineTo(rect.Right, rect.Bottom); Cmd.LineTo(rect.Right, rect.Top); Cmd.Close(); }
            open = false; last = figureStart = new SKPoint(rect.Left, rect.Top); verbs += 5;
            Shape(); IsRect = first;
        }
        public void AddRect(SKRect rect, SKPathDirection direction, uint startIndex) => AddRect(rect, direction);
        public void AddRoundRect(SKRoundRect rect, SKPathDirection direction = SKPathDirection.Clockwise)
        {
            if (rect == null) throw new ArgumentNullException(nameof(rect));
            SKPoint r = rect.GetRadii(SKRoundRectCorner.UpperLeft);
            AddRoundRect(rect.Rect, r.X, r.Y, direction);
        }
        public void AddRoundRect(SKRoundRect rect, SKPathDirection direction, uint startIndex) => AddRoundRect(rect, direction);
        public void AddRoundRect(SKRect rect, float rx, float ry, SKPathDirection dir = SKPathDirection.Clockwise)
        {
            bool first = IsEmpty;
            Cmd.Add(8, rect.Left, rect.Top); Cmd.Add(rect.Width, rect.Height, rx); Cmd.Add(ry);
            open = false; last = figureStart = new SKPoint(rect.Left, rect.Top); verbs += 9;
            Shape(); IsRoundRect = first;
        }
        public void AddOval(SKRect rect, SKPathDirection direction = SKPathDirection.Clockwise)
        {
            bool first = IsEmpty;
            Cmd.Oval(rect.Left, rect.Top, rect.Width, rect.Height);
            open = false; last = figureStart = new SKPoint(rect.Right, rect.MidY); verbs += 6;
            Shape(); IsOval = first;
        }
        public void AddCircle(float x, float y, float radius, SKPathDirection dir = SKPathDirection.Clockwise) => AddOval(new SKRect(x - radius, y - radius, x + radius, y + radius), dir);
        public void AddArc(SKRect oval, float startAngle, float sweepAngle) => ArcTo(oval, startAngle, sweepAngle, true);
        public void AddPoly(SKPoint[] points, bool close = true)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length == 0) return;
            MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++) LineTo(points[i]);
            if (close) Close();
        }

        public void Offset(SKPoint offset) => Offset(offset.X, offset.Y);
        public void Offset(float dx, float dy) => Transform(SKMatrix.CreateTranslation(dx, dy));

        public void Transform(SKMatrix matrix) => Transform(ref matrix);
        public void Transform(ref SKMatrix matrix)
        {
            if (IsEmpty) return;
            float[] c = CanvasPal.PathTransform(Commands, matrix.ToXf());
            Cmd.Clear();
            Cmd.Append(c);
            last = matrix.MapPoint(last);
            figureStart = matrix.MapPoint(figureStart);
        }
        public void Transform(SKMatrix matrix, SKPath destination) => Transform(ref matrix, destination);
        public void Transform(ref SKMatrix matrix, SKPath destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Reset();
            destination.Cmd.Append(CanvasPal.PathTransform(Commands, matrix.ToXf()));
            destination.FillType = FillType;
            destination.last = matrix.MapPoint(last);
        }

        public void AddPath(SKPath other, float dx, float dy, SKPathAddMode mode = SKPathAddMode.Append)
        {
            SKMatrix m = SKMatrix.CreateTranslation(dx, dy);
            AddPath(other, ref m, mode);
        }
        public void AddPath(SKPath other, ref SKMatrix matrix, SKPathAddMode mode = SKPathAddMode.Append)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            float[] c = CanvasPal.PathTransform(other.Commands, matrix.ToXf());
            if (mode == SKPathAddMode.Extend && open && c.Length >= 3 && c[0] == 0) c[0] = 1;
            Cmd.Append(c);
            verbs += other.verbs;
            open = other.open;
            last = matrix.MapPoint(other.last);
            Shape();
        }
        public void AddPath(SKPath other, SKPathAddMode mode = SKPathAddMode.Append)
        {
            SKMatrix m = SKMatrix.Identity;
            AddPath(other, ref m, mode);
        }
        public void AddPathReverse(SKPath other) => AddPath(other);

        public Iterator CreateIterator(bool forceClose) => new Iterator(this, forceClose);
        public RawIterator CreateRawIterator() => new RawIterator(this);

        /// <summary>Boolean operations (rustclr-canvas pathops.rs): the result
        /// is made of line segments, its contours never cross, and its fill
        /// type is Winding.</summary>
        public bool Op(SKPath other, SKPathOp op, SKPath result)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (result == null) throw new ArgumentNullException(nameof(result));
            float[] c = CanvasPal.PathOp(Commands, EvenOdd, other.Commands, other.EvenOdd, (int)op, Tolerance(this, other));
            result.Reset();
            result.FillType = SKPathFillType.Winding;
            result.AppendCommands(c);
            return true;
        }
        public SKPath Op(SKPath other, SKPathOp op)
        {
            SKPath r = new SKPath();
            return Op(other, op, r) ? r : null;
        }

        static float Tolerance(SKPath a, SKPath b)
        {
            SKRect ra = a.IsEmpty ? SKRect.Empty : a.Bounds, rb = b == null || b.IsEmpty ? SKRect.Empty : b.Bounds;
            float size = Math.Max(Math.Max(ra.Width, ra.Height), Math.Max(rb.Width, rb.Height));
            return Math.Max(0.01f, Math.Min(0.25f, size / 1000f));
        }

        /// <summary>The same area with no overlapping contours.</summary>
        public bool Simplify(SKPath result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            float[] c = CanvasPal.PathOp(Commands, EvenOdd, new float[0], false, (int)SKPathOp.Union, Tolerance(this, null));
            result.Reset();
            result.FillType = SKPathFillType.Winding;
            result.AppendCommands(c);
            return true;
        }
        public SKPath Simplify() { SKPath p = new SKPath(); return Simplify(p) ? p : null; }

        /// <summary>Combines many paths in order (Skia's SkOpBuilder).</summary>
        public class OpBuilder : SKObject
        {
            readonly System.Collections.Generic.List<(SKPath, SKPathOp)> items = new System.Collections.Generic.List<(SKPath, SKPathOp)>();
            public void Add(SKPath path, SKPathOp op) { if (path == null) throw new ArgumentNullException(nameof(path)); items.Add((new SKPath(path), op)); }
            public bool Resolve(SKPath result)
            {
                if (result == null) throw new ArgumentNullException(nameof(result));
                SKPath acc = new SKPath();
                foreach (var (p, op) in items) acc = acc.Op(p, op) ?? new SKPath();
                result.Reset();
                result.FillType = SKPathFillType.Winding;
                result.AppendCommands(acc.Commands);
                items.Clear();
                return true;
            }
        }
        public bool ToWinding(SKPath result) { if (result == null) return false; result.Reset(); result.Cmd.Append(Commands); result.FillType = SKPathFillType.Winding; return true; }
        public SKPath ToWinding() { SKPath p = new SKPath(this) { FillType = SKPathFillType.Winding }; return p; }

        public string ToSvgPathData()
        {
            float[] c = CanvasPal.PathTransform(Commands, null);
            StringBuilder sb = new StringBuilder();
            CultureInfo ci = CultureInfo.InvariantCulture;
            for (int i = 0; i < c.Length;)
            {
                int v = (int)c[i++];
                switch (v)
                {
                    case 0: sb.Append('M').Append(c[i].ToString(ci)).Append(' ').Append(c[i + 1].ToString(ci)); i += 2; break;
                    case 1: sb.Append('L').Append(c[i].ToString(ci)).Append(' ').Append(c[i + 1].ToString(ci)); i += 2; break;
                    case 2: sb.Append('Q').Append(c[i].ToString(ci)).Append(' ').Append(c[i + 1].ToString(ci)).Append(' ').Append(c[i + 2].ToString(ci)).Append(' ').Append(c[i + 3].ToString(ci)); i += 4; break;
                    case 3:
                        sb.Append('C');
                        for (int k = 0; k < 6; k++) { if (k > 0) sb.Append(' '); sb.Append(c[i + k].ToString(ci)); }
                        i += 6; break;
                    case 4: sb.Append('Z'); break;
                    default: i = c.Length; break;
                }
            }
            return sb.ToString();
        }

        public static SKPath ParseSvgPathData(string svgPath)
        {
            if (svgPath == null) return null;
            SKPath p = new SKPath();
            int i = 0;
            char cmd = ' ';
            SKPoint lastCtrl = SKPoint.Empty;
            char prevCmd = ' ';
            string s = svgPath;
            Func<bool> more = () =>
            {
                while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                return i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.');
            };
            Func<float> num = () =>
            {
                while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                int st = i;
                if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
                bool dot = false, exp = false;
                while (i < s.Length)
                {
                    char ch = s[i];
                    if (char.IsDigit(ch)) { i++; continue; }
                    if (ch == '.' && !dot && !exp) { dot = true; i++; continue; }
                    if ((ch == 'e' || ch == 'E') && !exp) { exp = true; i++; if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++; continue; }
                    break;
                }
                if (st == i) throw new FormatException("Bad number in SVG path data.");
                return float.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
            };
            Func<float> flag = () =>
            {
                while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                return i < s.Length && s[i++] == '1' ? 1 : 0;
            };
            try
            {
                while (true)
                {
                    while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                    if (i >= s.Length) break;
                    if (char.IsLetter(s[i]) && s[i] != 'e' && s[i] != 'E') cmd = s[i++];
                    else if (cmd == ' ') return null;
                    bool rel = char.IsLower(cmd);
                    SKPoint o = rel ? p.last : SKPoint.Empty;
                    switch (char.ToUpperInvariant(cmd))
                    {
                        case 'M':
                            p.MoveTo(o.X + num(), o.Y + num());
                            cmd = rel ? 'l' : 'L';
                            break;
                        case 'L': p.LineTo(o.X + num(), o.Y + num()); break;
                        case 'H': p.LineTo((rel ? p.last.X : 0) + num(), p.last.Y); break;
                        case 'V': p.LineTo(p.last.X, (rel ? p.last.Y : 0) + num()); break;
                        case 'C':
                            {
                                float x1 = o.X + num(), y1 = o.Y + num(), x2 = o.X + num(), y2 = o.Y + num(), x = o.X + num(), y = o.Y + num();
                                p.CubicTo(x1, y1, x2, y2, x, y);
                                lastCtrl = new SKPoint(x2, y2);
                                break;
                            }
                        case 'S':
                            {
                                SKPoint c1 = "CcSs".IndexOf(prevCmd) >= 0 ? new SKPoint(2 * p.last.X - lastCtrl.X, 2 * p.last.Y - lastCtrl.Y) : p.last;
                                float x2 = o.X + num(), y2 = o.Y + num(), x = o.X + num(), y = o.Y + num();
                                p.CubicTo(c1.X, c1.Y, x2, y2, x, y);
                                lastCtrl = new SKPoint(x2, y2);
                                break;
                            }
                        case 'Q':
                            {
                                float x1 = o.X + num(), y1 = o.Y + num(), x = o.X + num(), y = o.Y + num();
                                p.QuadTo(x1, y1, x, y);
                                lastCtrl = new SKPoint(x1, y1);
                                break;
                            }
                        case 'T':
                            {
                                SKPoint c1 = "QqTt".IndexOf(prevCmd) >= 0 ? new SKPoint(2 * p.last.X - lastCtrl.X, 2 * p.last.Y - lastCtrl.Y) : p.last;
                                float x = o.X + num(), y = o.Y + num();
                                p.QuadTo(c1.X, c1.Y, x, y);
                                lastCtrl = c1;
                                break;
                            }
                        case 'A':
                            {
                                float rx = num(), ry = num(), rot = num(), large = flag(), sweep = flag(), x = o.X + num(), y = o.Y + num();
                                p.ArcTo(rx, ry, rot, large != 0 ? SKPathArcSize.Large : SKPathArcSize.Small, sweep != 0 ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise, x, y);
                                break;
                            }
                        case 'Z': p.Close(); break;
                        default: return null;
                    }
                    prevCmd = cmd;
                    if (char.ToUpperInvariant(cmd) == 'Z') { cmd = ' '; continue; }
                    if (!more()) { cmd = ' '; }
                    else if (char.ToUpperInvariant(cmd) == 'M') cmd = rel ? 'l' : 'L';
                }
            }
            catch (FormatException) { return null; }
            return p;
        }

        public static SKPoint[] ConvertConicToQuads(SKPoint p0, SKPoint p1, SKPoint p2, float w, int pow2)
        {
            // One quad per conic (the control point moved toward the chord by w).
            float k = 2 * w / (1 + w);
            SKPoint c = new SKPoint(p0.X * (1 - k) / 2 + p1.X * k + p2.X * (1 - k) / 2, p0.Y * (1 - k) / 2 + p1.Y * k + p2.Y * (1 - k) / 2);
            return new[] { p0, c, p2 };
        }
        public static int ConvertConicToQuads(SKPoint p0, SKPoint p1, SKPoint p2, float w, out SKPoint[] pts, int pow2) { pts = ConvertConicToQuads(p0, p1, p2, w, pow2); return 1; }
        public static int ConvertConicToQuads(SKPoint p0, SKPoint p1, SKPoint p2, float w, SKPoint[] pts, int pow2)
        {
            SKPoint[] q = ConvertConicToQuads(p0, p1, p2, w, pow2);
            Array.Copy(q, pts, Math.Min(q.Length, pts.Length));
            return 1;
        }

        /// <summary>Walks the path's verbs (arcs and shapes already expanded to curves).</summary>
        public class RawIterator : SKObject
        {
            readonly float[] c;
            int i;
            SKPoint cur, start;
            internal RawIterator(SKPath path) { c = CanvasPal.PathTransform(path.Commands, null); }

            public SKPathVerb Next(SKPoint[] points)
            {
                if (points == null) throw new ArgumentNullException(nameof(points));
                if (i >= c.Length) return SKPathVerb.Done;
                int v = (int)c[i++];
                switch (v)
                {
                    case 0: cur = start = points[0] = new SKPoint(c[i], c[i + 1]); i += 2; return SKPathVerb.Move;
                    case 1: points[0] = cur; cur = points[1] = new SKPoint(c[i], c[i + 1]); i += 2; return SKPathVerb.Line;
                    case 2: points[0] = cur; points[1] = new SKPoint(c[i], c[i + 1]); cur = points[2] = new SKPoint(c[i + 2], c[i + 3]); i += 4; return SKPathVerb.Quad;
                    case 3: points[0] = cur; points[1] = new SKPoint(c[i], c[i + 1]); points[2] = new SKPoint(c[i + 2], c[i + 3]); cur = points[3] = new SKPoint(c[i + 4], c[i + 5]); i += 6; return SKPathVerb.Cubic;
                    case 4: points[0] = cur; cur = start; return SKPathVerb.Close;
                    default: i = c.Length; return SKPathVerb.Done;
                }
            }
            public SKPathVerb Peek() => i >= c.Length ? SKPathVerb.Done : (SKPathVerb)(new[] { 0, 1, 2, 4, 5 }[Math.Min(4, (int)c[i])]);
            public float ConicWeight() => 1f;
        }

        public class Iterator : SKObject
        {
            readonly RawIterator raw;
            internal Iterator(SKPath path, bool forceClose) { raw = new RawIterator(path); }
            public SKPathVerb Next(SKPoint[] points) => raw.Next(points);
            public float ConicWeight() => 1f;
            public bool IsCloseLine() => false;
            public bool IsCloseContour() => false;
        }
    }

    /// <summary>A float command stream (see rustclr-canvas geom.rs).</summary>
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
        internal void Clear() { Count = 0; }
        internal void Append(float[] cmds) { if (cmds != null) for (int i = 0; i < cmds.Length; i++) Add(cmds[i]); }
        internal float[] ToArray()
        {
            float[] r = new float[Count];
            Array.Copy(Data, r, Count);
            return r;
        }
    }

    public class SKRoundRect : SKObject
    {
        SKRect rect;
        SKPoint[] radii = new SKPoint[4];

        public SKRoundRect() { }
        public SKRoundRect(SKRect rect) { SetRect(rect); }
        public SKRoundRect(SKRect rect, float radius) : this(rect, radius, radius) { }
        public SKRoundRect(SKRect rect, float xRadius, float yRadius) { SetRect(rect, xRadius, yRadius); }
        public SKRoundRect(SKRoundRect rrect) { rect = rrect.rect; radii = (SKPoint[])rrect.radii.Clone(); }

        public SKRect Rect => rect;
        public SKPoint[] Radii => (SKPoint[])radii.Clone();
        public SKRoundRectType Type => rect.IsEmpty ? SKRoundRectType.Empty : radii[0].IsEmpty ? SKRoundRectType.Rect : SKRoundRectType.Simple;
        public float Width => rect.Width;
        public float Height => rect.Height;
        public bool IsValid => rect.Width >= 0 && rect.Height >= 0;
        public bool AllCornersCircular => radii[0].X == radii[0].Y;
        public bool CheckAllCornersCircular(float tolerance) => Math.Abs(radii[0].X - radii[0].Y) <= tolerance;

        public void SetEmpty() { rect = SKRect.Empty; radii = new SKPoint[4]; }
        public void SetRect(SKRect rect) { this.rect = rect; radii = new SKPoint[4]; }
        public void SetRect(SKRect rect, float xRadius, float yRadius)
        {
            this.rect = rect;
            SKPoint r = new SKPoint(xRadius, yRadius);
            radii = new[] { r, r, r, r };
        }
        public void SetOval(SKRect rect) => SetRect(rect, rect.Width / 2, rect.Height / 2);
        public void SetNinePatch(SKRect rect, float leftRadius, float topRadius, float rightRadius, float bottomRadius) => SetRect(rect, Math.Max(leftRadius, rightRadius), Math.Max(topRadius, bottomRadius));
        public void SetRectRadii(SKRect rect, SKPoint[] radii) { this.rect = rect; this.radii = (SKPoint[])radii.Clone(); }
        public bool Contains(SKRect rect) => this.rect.Contains(rect);
        public SKPoint GetRadii(SKRoundRectCorner corner) => radii[(int)corner];
        public void Deflate(SKSize size) => Deflate(size.Width, size.Height);
        public void Deflate(float dx, float dy) => Inflate(-dx, -dy);
        public void Inflate(SKSize size) => Inflate(size.Width, size.Height);
        public void Inflate(float dx, float dy) { rect.Inflate(dx, dy); }
        public void Offset(SKPoint pos) => Offset(pos.X, pos.Y);
        public void Offset(float dx, float dy) => rect.Offset(dx, dy);
        public bool TryTransform(SKMatrix matrix, out SKRoundRect transformed) { transformed = Transform(matrix); return true; }
        public SKRoundRect Transform(SKMatrix matrix)
        {
            SKRoundRect r = new SKRoundRect(matrix.MapRect(rect));
            for (int i = 0; i < 4; i++) r.radii[i] = new SKPoint(Math.Abs(radii[i].X * matrix.ScaleX), Math.Abs(radii[i].Y * matrix.ScaleY));
            return r;
        }

        internal float[] Commands => new float[] { 8, rect.Left, rect.Top, rect.Width, rect.Height, radii[0].X, radii[0].Y };
    }
}
