using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace System
{
    /// <summary>The base of System.Drawing's handle types (RustBCL has no
    /// remoting; this is just the type).</summary>
    public abstract class MarshalByRefObject
    {
        protected MarshalByRefObject() { }
    }
}

namespace System.Drawing
{
    /// <summary>The engine's paint record (see rustclr-canvas `Paint`).</summary>
    internal struct PaintSpec
    {
        internal float[] Pf;
        internal int[] Colors;
        internal int[] Image;
    }

    public abstract class Brush : MarshalByRefObject, ICloneable, IDisposable
    {
        public abstract object Clone();
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }

        /// <summary>The paint for this brush; header [kind, aa, blend, spread, opacity, quality].</summary>
        internal abstract PaintSpec Paint(bool aa, int blend);

        internal static float[] Header(int kind, bool aa, int blend, int spread, int extra)
        {
            float[] pf = new float[6 + extra];
            pf[0] = kind; pf[1] = aa ? 1 : 0; pf[2] = blend; pf[3] = spread; pf[4] = 1; pf[5] = 1;
            return pf;
        }

        internal static int Spread(WrapMode m) => m == WrapMode.Clamp ? 0 : (m == WrapMode.Tile ? 1 : 2);

        internal static void PutMatrix(float[] pf, int at, Matrix m)
        {
            if (m == null) { pf[at] = 1; pf[at + 1] = 0; pf[at + 2] = 0; pf[at + 3] = 1; pf[at + 4] = 0; pf[at + 5] = 0; return; }
            pf[at] = m.m11; pf[at + 1] = m.m12; pf[at + 2] = m.m21; pf[at + 3] = m.m22; pf[at + 4] = m.dx; pf[at + 5] = m.dy;
        }
    }

    public sealed class SolidBrush : Brush
    {
        public SolidBrush(Color color) { Color = color; }
        public Color Color { get; set; }
        public override object Clone() => new SolidBrush(Color);
        internal override PaintSpec Paint(bool aa, int blend) =>
            new PaintSpec { Pf = Header(0, aa, blend, 0, 0), Colors = new int[] { Color.ToArgb() } };
    }

    public sealed class TextureBrush : Brush
    {
        readonly Image image;
        Matrix transform = new Matrix();

        public TextureBrush(Image bitmap) : this(bitmap, WrapMode.Tile) { }
        public TextureBrush(Image image, WrapMode wrapMode) { this.image = Crop(image, Rectangle.Empty); WrapMode = wrapMode; }
        public TextureBrush(Image image, WrapMode wrapMode, Rectangle dstRect) { this.image = Crop(image, dstRect); WrapMode = wrapMode; }
        public TextureBrush(Image image, WrapMode wrapMode, RectangleF dstRect) : this(image, wrapMode, Rectangle.Round(dstRect)) { }
        public TextureBrush(Image image, Rectangle dstRect) : this(image, WrapMode.Tile, dstRect) { }
        public TextureBrush(Image image, RectangleF dstRect) : this(image, WrapMode.Tile, Rectangle.Round(dstRect)) { }
        public TextureBrush(Image image, Rectangle dstRect, ImageAttributes imageAttr) : this(image, WrapMode.Tile, dstRect) { }
        public TextureBrush(Image image, RectangleF dstRect, ImageAttributes imageAttr) : this(image, WrapMode.Tile, Rectangle.Round(dstRect)) { }

        static Image Crop(Image img, Rectangle r)
        {
            if (img == null) throw new ArgumentNullException("image");
            Bitmap b = img as Bitmap ?? new Bitmap(img);
            if (r.IsEmpty) return b;
            return b.Clone(r, b.PixelFormat);
        }

        public Image Image => image;
        public WrapMode WrapMode { get; set; }
        public Matrix Transform { get => transform.Clone(); set => transform = (value ?? throw new ArgumentNullException(nameof(value))).Clone(); }
        public void ResetTransform() => transform.Reset();
        public void MultiplyTransform(Matrix matrix) => transform.Multiply(matrix);
        public void MultiplyTransform(Matrix matrix, MatrixOrder order) => transform.Multiply(matrix, order);
        public void TranslateTransform(float dx, float dy) => transform.Translate(dx, dy);
        public void TranslateTransform(float dx, float dy, MatrixOrder order) => transform.Translate(dx, dy, order);
        public void ScaleTransform(float sx, float sy) => transform.Scale(sx, sy);
        public void ScaleTransform(float sx, float sy, MatrixOrder order) => transform.Scale(sx, sy, order);
        public void RotateTransform(float angle) => transform.Rotate(angle);
        public void RotateTransform(float angle, MatrixOrder order) => transform.Rotate(angle, order);
        public override object Clone() { TextureBrush t = new TextureBrush(image, WrapMode); t.transform = transform.Clone(); return t; }

        internal override PaintSpec Paint(bool aa, int blend)
        {
            Bitmap b = (Bitmap)image;
            float[] pf = Header(4, aa, blend, WrapMode == WrapMode.Clamp ? 0 : WrapMode == WrapMode.Tile ? 1 : 2, 8);
            pf[6] = b.Width; pf[7] = b.Height;
            PutMatrix(pf, 8, transform);
            return new PaintSpec { Pf = pf, Colors = new int[0], Image = b.Pixels };
        }
    }

    public static class Brushes
    {
        static SolidBrush Of(Color c) => new SolidBrush(c);
        public static Brush Transparent => Of(Color.Transparent);
        public static Brush AliceBlue => Of(Color.AliceBlue);
        public static Brush AntiqueWhite => Of(Color.AntiqueWhite);
        public static Brush Aqua => Of(Color.Aqua);
        public static Brush Aquamarine => Of(Color.Aquamarine);
        public static Brush Azure => Of(Color.Azure);
        public static Brush Beige => Of(Color.Beige);
        public static Brush Bisque => Of(Color.Bisque);
        public static Brush Black => Of(Color.Black);
        public static Brush BlanchedAlmond => Of(Color.BlanchedAlmond);
        public static Brush Blue => Of(Color.Blue);
        public static Brush BlueViolet => Of(Color.BlueViolet);
        public static Brush Brown => Of(Color.Brown);
        public static Brush BurlyWood => Of(Color.BurlyWood);
        public static Brush CadetBlue => Of(Color.CadetBlue);
        public static Brush Chartreuse => Of(Color.Chartreuse);
        public static Brush Chocolate => Of(Color.Chocolate);
        public static Brush Coral => Of(Color.Coral);
        public static Brush CornflowerBlue => Of(Color.CornflowerBlue);
        public static Brush Cornsilk => Of(Color.Cornsilk);
        public static Brush Crimson => Of(Color.Crimson);
        public static Brush Cyan => Of(Color.Cyan);
        public static Brush DarkBlue => Of(Color.DarkBlue);
        public static Brush DarkCyan => Of(Color.DarkCyan);
        public static Brush DarkGoldenrod => Of(Color.DarkGoldenrod);
        public static Brush DarkGray => Of(Color.DarkGray);
        public static Brush DarkGreen => Of(Color.DarkGreen);
        public static Brush DarkKhaki => Of(Color.DarkKhaki);
        public static Brush DarkMagenta => Of(Color.DarkMagenta);
        public static Brush DarkOliveGreen => Of(Color.DarkOliveGreen);
        public static Brush DarkOrange => Of(Color.DarkOrange);
        public static Brush DarkOrchid => Of(Color.DarkOrchid);
        public static Brush DarkRed => Of(Color.DarkRed);
        public static Brush DarkSalmon => Of(Color.DarkSalmon);
        public static Brush DarkSeaGreen => Of(Color.DarkSeaGreen);
        public static Brush DarkSlateBlue => Of(Color.DarkSlateBlue);
        public static Brush DarkSlateGray => Of(Color.DarkSlateGray);
        public static Brush DarkTurquoise => Of(Color.DarkTurquoise);
        public static Brush DarkViolet => Of(Color.DarkViolet);
        public static Brush DeepPink => Of(Color.DeepPink);
        public static Brush DeepSkyBlue => Of(Color.DeepSkyBlue);
        public static Brush DimGray => Of(Color.DimGray);
        public static Brush DodgerBlue => Of(Color.DodgerBlue);
        public static Brush Firebrick => Of(Color.Firebrick);
        public static Brush FloralWhite => Of(Color.FloralWhite);
        public static Brush ForestGreen => Of(Color.ForestGreen);
        public static Brush Fuchsia => Of(Color.Fuchsia);
        public static Brush Gainsboro => Of(Color.Gainsboro);
        public static Brush GhostWhite => Of(Color.GhostWhite);
        public static Brush Gold => Of(Color.Gold);
        public static Brush Goldenrod => Of(Color.Goldenrod);
        public static Brush Gray => Of(Color.Gray);
        public static Brush Green => Of(Color.Green);
        public static Brush GreenYellow => Of(Color.GreenYellow);
        public static Brush Honeydew => Of(Color.Honeydew);
        public static Brush HotPink => Of(Color.HotPink);
        public static Brush IndianRed => Of(Color.IndianRed);
        public static Brush Indigo => Of(Color.Indigo);
        public static Brush Ivory => Of(Color.Ivory);
        public static Brush Khaki => Of(Color.Khaki);
        public static Brush Lavender => Of(Color.Lavender);
        public static Brush LavenderBlush => Of(Color.LavenderBlush);
        public static Brush LawnGreen => Of(Color.LawnGreen);
        public static Brush LemonChiffon => Of(Color.LemonChiffon);
        public static Brush LightBlue => Of(Color.LightBlue);
        public static Brush LightCoral => Of(Color.LightCoral);
        public static Brush LightCyan => Of(Color.LightCyan);
        public static Brush LightGoldenrodYellow => Of(Color.LightGoldenrodYellow);
        public static Brush LightGreen => Of(Color.LightGreen);
        public static Brush LightGray => Of(Color.LightGray);
        public static Brush LightPink => Of(Color.LightPink);
        public static Brush LightSalmon => Of(Color.LightSalmon);
        public static Brush LightSeaGreen => Of(Color.LightSeaGreen);
        public static Brush LightSkyBlue => Of(Color.LightSkyBlue);
        public static Brush LightSlateGray => Of(Color.LightSlateGray);
        public static Brush LightSteelBlue => Of(Color.LightSteelBlue);
        public static Brush LightYellow => Of(Color.LightYellow);
        public static Brush Lime => Of(Color.Lime);
        public static Brush LimeGreen => Of(Color.LimeGreen);
        public static Brush Linen => Of(Color.Linen);
        public static Brush Magenta => Of(Color.Magenta);
        public static Brush Maroon => Of(Color.Maroon);
        public static Brush MediumAquamarine => Of(Color.MediumAquamarine);
        public static Brush MediumBlue => Of(Color.MediumBlue);
        public static Brush MediumOrchid => Of(Color.MediumOrchid);
        public static Brush MediumPurple => Of(Color.MediumPurple);
        public static Brush MediumSeaGreen => Of(Color.MediumSeaGreen);
        public static Brush MediumSlateBlue => Of(Color.MediumSlateBlue);
        public static Brush MediumSpringGreen => Of(Color.MediumSpringGreen);
        public static Brush MediumTurquoise => Of(Color.MediumTurquoise);
        public static Brush MediumVioletRed => Of(Color.MediumVioletRed);
        public static Brush MidnightBlue => Of(Color.MidnightBlue);
        public static Brush MintCream => Of(Color.MintCream);
        public static Brush MistyRose => Of(Color.MistyRose);
        public static Brush Moccasin => Of(Color.Moccasin);
        public static Brush NavajoWhite => Of(Color.NavajoWhite);
        public static Brush Navy => Of(Color.Navy);
        public static Brush OldLace => Of(Color.OldLace);
        public static Brush Olive => Of(Color.Olive);
        public static Brush OliveDrab => Of(Color.OliveDrab);
        public static Brush Orange => Of(Color.Orange);
        public static Brush OrangeRed => Of(Color.OrangeRed);
        public static Brush Orchid => Of(Color.Orchid);
        public static Brush PaleGoldenrod => Of(Color.PaleGoldenrod);
        public static Brush PaleGreen => Of(Color.PaleGreen);
        public static Brush PaleTurquoise => Of(Color.PaleTurquoise);
        public static Brush PaleVioletRed => Of(Color.PaleVioletRed);
        public static Brush PapayaWhip => Of(Color.PapayaWhip);
        public static Brush PeachPuff => Of(Color.PeachPuff);
        public static Brush Peru => Of(Color.Peru);
        public static Brush Pink => Of(Color.Pink);
        public static Brush Plum => Of(Color.Plum);
        public static Brush PowderBlue => Of(Color.PowderBlue);
        public static Brush Purple => Of(Color.Purple);
        public static Brush Red => Of(Color.Red);
        public static Brush RosyBrown => Of(Color.RosyBrown);
        public static Brush RoyalBlue => Of(Color.RoyalBlue);
        public static Brush SaddleBrown => Of(Color.SaddleBrown);
        public static Brush Salmon => Of(Color.Salmon);
        public static Brush SandyBrown => Of(Color.SandyBrown);
        public static Brush SeaGreen => Of(Color.SeaGreen);
        public static Brush SeaShell => Of(Color.SeaShell);
        public static Brush Sienna => Of(Color.Sienna);
        public static Brush Silver => Of(Color.Silver);
        public static Brush SkyBlue => Of(Color.SkyBlue);
        public static Brush SlateBlue => Of(Color.SlateBlue);
        public static Brush SlateGray => Of(Color.SlateGray);
        public static Brush Snow => Of(Color.Snow);
        public static Brush SpringGreen => Of(Color.SpringGreen);
        public static Brush SteelBlue => Of(Color.SteelBlue);
        public static Brush Tan => Of(Color.Tan);
        public static Brush Teal => Of(Color.Teal);
        public static Brush Thistle => Of(Color.Thistle);
        public static Brush Tomato => Of(Color.Tomato);
        public static Brush Turquoise => Of(Color.Turquoise);
        public static Brush Violet => Of(Color.Violet);
        public static Brush Wheat => Of(Color.Wheat);
        public static Brush White => Of(Color.White);
        public static Brush WhiteSmoke => Of(Color.WhiteSmoke);
        public static Brush Yellow => Of(Color.Yellow);
        public static Brush YellowGreen => Of(Color.YellowGreen);
    }

    public static class Pens
    {
        static Pen Of(Color c) => new Pen(c);
        public static Pen Transparent => Of(Color.Transparent);
        public static Pen Black => Of(Color.Black);
        public static Pen White => Of(Color.White);
        public static Pen Red => Of(Color.Red);
        public static Pen Green => Of(Color.Green);
        public static Pen Blue => Of(Color.Blue);
        public static Pen Yellow => Of(Color.Yellow);
        public static Pen Orange => Of(Color.Orange);
        public static Pen Purple => Of(Color.Purple);
        public static Pen Gray => Of(Color.Gray);
        public static Pen DarkGray => Of(Color.DarkGray);
        public static Pen LightGray => Of(Color.LightGray);
        public static Pen Silver => Of(Color.Silver);
        public static Pen DimGray => Of(Color.DimGray);
        public static Pen Cyan => Of(Color.Cyan);
        public static Pen Magenta => Of(Color.Magenta);
        public static Pen Lime => Of(Color.Lime);
        public static Pen Navy => Of(Color.Navy);
        public static Pen Maroon => Of(Color.Maroon);
        public static Pen Olive => Of(Color.Olive);
        public static Pen Teal => Of(Color.Teal);
        public static Pen Brown => Of(Color.Brown);
        public static Pen Pink => Of(Color.Pink);
        public static Pen Gold => Of(Color.Gold);
        public static Pen Crimson => Of(Color.Crimson);
        public static Pen DarkBlue => Of(Color.DarkBlue);
        public static Pen DarkGreen => Of(Color.DarkGreen);
        public static Pen DarkRed => Of(Color.DarkRed);
        public static Pen DarkOrange => Of(Color.DarkOrange);
        public static Pen SkyBlue => Of(Color.SkyBlue);
        public static Pen SteelBlue => Of(Color.SteelBlue);
        public static Pen Tomato => Of(Color.Tomato);
        public static Pen CornflowerBlue => Of(Color.CornflowerBlue);
        public static Pen ForestGreen => Of(Color.ForestGreen);
        public static Pen Indigo => Of(Color.Indigo);
        public static Pen Violet => Of(Color.Violet);
        public static Pen WhiteSmoke => Of(Color.WhiteSmoke);
        public static Pen Wheat => Of(Color.Wheat);
        public static Pen YellowGreen => Of(Color.YellowGreen);
    }

    public sealed class Pen : MarshalByRefObject, ICloneable, IDisposable
    {
        Brush brush;
        float[] dashPattern;

        public Pen(Color color) : this(color, 1f) { }
        public Pen(Color color, float width) { brush = new SolidBrush(color); Width = width; }
        public Pen(Brush brush) : this(brush, 1f) { }
        public Pen(Brush brush, float width) { this.brush = (Brush)(brush ?? throw new ArgumentNullException(nameof(brush))).Clone(); Width = width; }

        public float Width { get; set; }
        public LineCap StartCap { get; set; }
        public LineCap EndCap { get; set; }
        public DashCap DashCap { get; set; }
        public LineJoin LineJoin { get; set; }
        public float MiterLimit { get; set; } = 10f;
        public PenAlignment Alignment { get; set; }
        public DashStyle DashStyle { get; set; }
        public float DashOffset { get; set; }
        public float[] CompoundArray { get; set; } = new float[0];
        public Matrix Transform { get; set; } = new Matrix();
        public CustomLineCap CustomStartCap { get; set; }
        public CustomLineCap CustomEndCap { get; set; }

        public PenType PenType => brush is SolidBrush ? PenType.SolidColor : brush is TextureBrush ? PenType.TextureFill : brush is HatchBrush ? PenType.HatchFill : brush is LinearGradientBrush ? PenType.LinearGradient : PenType.PathGradient;

        public Color Color
        {
            get => brush is SolidBrush s ? s.Color : Color.Empty;
            set => brush = new SolidBrush(value);
        }

        public Brush Brush
        {
            get => (Brush)brush.Clone();
            set => brush = (Brush)(value ?? throw new ArgumentNullException(nameof(value))).Clone();
        }

        public float[] DashPattern
        {
            get => dashPattern ?? (DashStyle == DashStyle.Solid ? throw new OutOfMemoryException() : Dashes());
            set
            {
                if (value == null || value.Length == 0) throw new ArgumentException("Parameter is not valid.");
                dashPattern = (float[])value.Clone();
                DashStyle = DashStyle.Custom;
            }
        }

        float[] Dashes()
        {
            switch (DashStyle)
            {
                case DashStyle.Dash: return new float[] { 3, 1 };
                case DashStyle.Dot: return new float[] { 1, 1 };
                case DashStyle.DashDot: return new float[] { 3, 1, 1, 1 };
                case DashStyle.DashDotDot: return new float[] { 3, 1, 1, 1, 1, 1 };
                case DashStyle.Custom: return dashPattern ?? new float[] { 1 };
                default: return null;
            }
        }

        public void SetLineCap(LineCap startCap, LineCap endCap, DashCap dashCap) { StartCap = startCap; EndCap = endCap; DashCap = dashCap; }
        public void ResetTransform() => Transform = new Matrix();
        public void MultiplyTransform(Matrix matrix) => Transform.Multiply(matrix);
        public void MultiplyTransform(Matrix matrix, MatrixOrder order) => Transform.Multiply(matrix, order);
        public void TranslateTransform(float dx, float dy) => Transform.Translate(dx, dy);
        public void TranslateTransform(float dx, float dy, MatrixOrder order) => Transform.Translate(dx, dy, order);
        public void ScaleTransform(float sx, float sy) => Transform.Scale(sx, sy);
        public void ScaleTransform(float sx, float sy, MatrixOrder order) => Transform.Scale(sx, sy, order);
        public void RotateTransform(float angle) => Transform.Rotate(angle);
        public void RotateTransform(float angle, MatrixOrder order) => Transform.Rotate(angle, order);

        public object Clone()
        {
            Pen p = new Pen(brush, Width)
            {
                StartCap = StartCap, EndCap = EndCap, DashCap = DashCap, LineJoin = LineJoin, MiterLimit = MiterLimit,
                Alignment = Alignment, DashStyle = DashStyle, DashOffset = DashOffset, Transform = Transform.Clone(),
            };
            p.dashPattern = dashPattern;
            return p;
        }
        public void Dispose() { }

        static int Cap(LineCap c)
        {
            switch (c)
            {
                case LineCap.Round: case LineCap.RoundAnchor: return 1;
                case LineCap.Square: case LineCap.SquareAnchor: return 2;
                default: return 0;
            }
        }

        /// <summary>The engine's stroke record: width, cap, join, miter, offset, dashes...</summary>
        internal float[] StrokeRecord(float scale)
        {
            float w = Width;
            float[] dashes = Dashes();
            int cap = Math.Max(Cap(StartCap), Cap(EndCap));
            int join = LineJoin == LineJoin.Round ? 1 : LineJoin == LineJoin.Bevel ? 2 : LineJoin == LineJoin.MiterClipped ? 3 : 0;
            if (dashes == null) return new float[] { w, cap, join, MiterLimit };
            float unit = Math.Max(w, 1f);
            float[] r = new float[5 + Math.Max(2, dashes.Length)];
            r[0] = w; r[1] = cap; r[2] = join; r[3] = MiterLimit; r[4] = DashOffset * unit;
            for (int i = 0; i < dashes.Length; i++) r[5 + i] = dashes[i] * unit;
            if (dashes.Length == 1) r[6] = dashes[0] * unit;
            return r;
        }

        internal PaintSpec Paint(bool aa, int blend) => brush.Paint(aa, blend);
    }

    public class CustomLineCap : MarshalByRefObject, ICloneable, IDisposable
    {
        public CustomLineCap(GraphicsPath fillPath, GraphicsPath strokePath) { }
        public CustomLineCap(GraphicsPath fillPath, GraphicsPath strokePath, LineCap baseCap) { BaseCap = baseCap; }
        public CustomLineCap(GraphicsPath fillPath, GraphicsPath strokePath, LineCap baseCap, float baseInset) { BaseCap = baseCap; BaseInset = baseInset; }
        public LineCap BaseCap { get; set; }
        public float BaseInset { get; set; }
        public float WidthScale { get; set; } = 1;
        public LineJoin StrokeJoin { get; set; }
        public object Clone() => MemberwiseClone();
        public void Dispose() { }
    }
}

namespace System.Drawing.Drawing2D
{
    public sealed class AdjustableArrowCap : CustomLineCap
    {
        public AdjustableArrowCap(float width, float height) : this(width, height, true) { }
        public AdjustableArrowCap(float width, float height, bool isFilled) : base(null, null) { Width = width; Height = height; Filled = isFilled; }
        public float Height { get; set; }
        public float Width { get; set; }
        public float MiddleInset { get; set; }
        public bool Filled { get; set; }
    }

    public sealed class HatchBrush : Brush
    {
        public HatchBrush(HatchStyle hatchstyle, Color foreColor) : this(hatchstyle, foreColor, Color.Black) { }
        public HatchBrush(HatchStyle hatchstyle, Color foreColor, Color backColor)
        {
            HatchStyle = hatchstyle; ForegroundColor = foreColor; BackgroundColor = backColor;
        }
        public HatchStyle HatchStyle { get; }
        public Color ForegroundColor { get; }
        public Color BackgroundColor { get; }
        public override object Clone() => new HatchBrush(HatchStyle, ForegroundColor, BackgroundColor);
        internal override PaintSpec Paint(bool aa, int blend)
        {
            float[] pf = Header(5, aa, blend, 1, 1);
            pf[6] = (int)HatchStyle;
            return new PaintSpec { Pf = pf, Colors = new int[] { ForegroundColor.ToArgb(), BackgroundColor.ToArgb() } };
        }
    }

    public sealed class LinearGradientBrush : Brush
    {
        PointF p1, p2;
        Color[] linear;
        Blend blend;
        ColorBlend interp;
        Matrix transform = new Matrix();

        public LinearGradientBrush(PointF point1, PointF point2, Color color1, Color color2)
        {
            p1 = point1; p2 = point2; linear = new[] { color1, color2 };
            Rectangle = RectangleF.FromLTRB(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y), Math.Max(p1.X, p2.X), Math.Max(p1.Y, p2.Y));
            WrapMode = WrapMode.Tile;
        }
        public LinearGradientBrush(Point point1, Point point2, Color color1, Color color2) : this((PointF)point1, (PointF)point2, color1, color2) { }
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, LinearGradientMode linearGradientMode)
            : this(rect, color1, color2, linearGradientMode == LinearGradientMode.Horizontal ? 0f : linearGradientMode == LinearGradientMode.Vertical ? 90f : linearGradientMode == LinearGradientMode.ForwardDiagonal ? 45f : 135f, false) { }
        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, LinearGradientMode linearGradientMode) : this((RectangleF)rect, color1, color2, linearGradientMode) { }
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, float angle) : this(rect, color1, color2, angle, false) { }
        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, float angle) : this((RectangleF)rect, color1, color2, angle, false) { }
        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, float angle, bool isAngleScaleable) : this((RectangleF)rect, color1, color2, angle, isAngleScaleable) { }
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, float angle, bool isAngleScaleable)
        {
            if (rect.Width == 0 || rect.Height == 0) throw new ArgumentException("Rectangle '" + rect + "' cannot have a width or height equal to 0.");
            linear = new[] { color1, color2 };
            Rectangle = rect;
            WrapMode = WrapMode.Tile;
            // The gradient runs along the angle so that the rectangle's corners
            // fall on the 0 and 1 lines.
            double a = angle * Math.PI / 180;
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            float half = (Math.Abs(rect.Width * c) + Math.Abs(rect.Height * s)) / 2;
            float cx = rect.X + rect.Width / 2, cy = rect.Y + rect.Height / 2;
            p1 = new PointF(cx - c * half, cy - s * half);
            p2 = new PointF(cx + c * half, cy + s * half);
        }

        public Color[] LinearColors { get => (Color[])linear.Clone(); set { if (value == null || value.Length < 2) throw new ArgumentException("Parameter is not valid."); linear = new[] { value[0], value[1] }; } }
        public RectangleF Rectangle { get; }
        public bool GammaCorrection { get; set; }
        public Blend Blend { get => blend; set { blend = value; interp = null; } }
        public ColorBlend InterpolationColors
        {
            get => interp ?? throw new ArgumentException("Property must be set to a valid ColorBlend object to use interpolation colors.");
            set
            {
                if (value == null || value.Colors == null || value.Positions == null || value.Colors.Length != value.Positions.Length || value.Colors.Length < 2) throw new ArgumentException("Parameter is not valid.");
                interp = value; blend = null;
            }
        }
        public WrapMode WrapMode { get; set; }
        public Matrix Transform { get => transform.Clone(); set => transform = (value ?? throw new ArgumentNullException(nameof(value))).Clone(); }

        public override object Clone()
        {
            LinearGradientBrush b = (LinearGradientBrush)MemberwiseClone();
            b.transform = transform.Clone();
            return b;
        }

        public void SetSigmaBellShape(float focus) => SetSigmaBellShape(focus, 1f);
        public void SetSigmaBellShape(float focus, float scale)
        {
            Blend b = new Blend(33);
            for (int i = 0; i <= 32; i++)
            {
                float x = i / 32f;
                double d = x <= focus ? (focus == 0 ? 1 : x / focus) : (focus == 1 ? 1 : (1 - x) / (1 - focus));
                b.Positions[i] = x;
                b.Factors[i] = scale * (float)(0.5 - 0.5 * Math.Cos(Math.PI * d));
            }
            Blend = b;
        }
        public void SetBlendTriangularShape(float focus) => SetBlendTriangularShape(focus, 1f);
        public void SetBlendTriangularShape(float focus, float scale)
        {
            Blend b = new Blend(3);
            b.Positions[0] = 0; b.Factors[0] = 0;
            b.Positions[1] = focus; b.Factors[1] = scale;
            b.Positions[2] = 1; b.Factors[2] = 0;
            Blend = b;
        }
        public void ResetTransform() => transform.Reset();
        public void MultiplyTransform(Matrix matrix) => transform.Multiply(matrix);
        public void MultiplyTransform(Matrix matrix, MatrixOrder order) => transform.Multiply(matrix, order);
        public void TranslateTransform(float dx, float dy) => transform.Translate(dx, dy);
        public void TranslateTransform(float dx, float dy, MatrixOrder order) => transform.Translate(dx, dy, order);
        public void ScaleTransform(float sx, float sy) => transform.Scale(sx, sy);
        public void ScaleTransform(float sx, float sy, MatrixOrder order) => transform.Scale(sx, sy, order);
        public void RotateTransform(float angle) => transform.Rotate(angle);
        public void RotateTransform(float angle, MatrixOrder order) => transform.Rotate(angle, order);

        internal static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t + 0.5f), (int)(a.R + (b.R - a.R) * t + 0.5f), (int)(a.G + (b.G - a.G) * t + 0.5f), (int)(a.B + (b.B - a.B) * t + 0.5f));
        }

        /// <summary>Stops from the colours and the blend (or interpolation colours).</summary>
        internal static void Stops(Color c0, Color c1, Blend blend, ColorBlend interp, out int[] colors, out float[] pos)
        {
            if (interp != null)
            {
                colors = new int[interp.Colors.Length];
                pos = new float[interp.Colors.Length];
                for (int i = 0; i < colors.Length; i++) { colors[i] = interp.Colors[i].ToArgb(); pos[i] = interp.Positions[i]; }
            }
            else if (blend != null && blend.Factors != null && blend.Positions != null && blend.Factors.Length == blend.Positions.Length && blend.Factors.Length > 1)
            {
                colors = new int[blend.Factors.Length];
                pos = new float[blend.Factors.Length];
                for (int i = 0; i < colors.Length; i++) { colors[i] = Lerp(c0, c1, blend.Factors[i]).ToArgb(); pos[i] = blend.Positions[i]; }
            }
            else
            {
                colors = new[] { c0.ToArgb(), c1.ToArgb() };
                pos = new[] { 0f, 1f };
            }
        }

        internal override PaintSpec Paint(bool aa, int blendMode)
        {
            Stops(linear[0], linear[1], blend, interp, out int[] colors, out float[] pos);
            float[] pf = Header(1, aa, blendMode, Spread(WrapMode), 10 + pos.Length);
            pf[6] = p1.X; pf[7] = p1.Y; pf[8] = p2.X; pf[9] = p2.Y;
            PutMatrix(pf, 10, transform);
            for (int i = 0; i < pos.Length; i++) pf[16 + i] = pos[i];
            return new PaintSpec { Pf = pf, Colors = colors };
        }
    }

    /// <summary>A gradient from the centre colour out to the path's boundary,
    /// rendered as an elliptical radial gradient over the path's bounds.</summary>
    public sealed class PathGradientBrush : Brush
    {
        Matrix transform = new Matrix();

        public PathGradientBrush(PointF[] points) : this(points, WrapMode.Clamp) { }
        public PathGradientBrush(ReadOnlySpan<PointF> points) : this(points.ToArray(), WrapMode.Clamp) { }
        public PathGradientBrush(WrapMode wrapMode, ReadOnlySpan<PointF> points) : this(points.ToArray(), wrapMode) { }
        public PathGradientBrush(Point[] points) : this(ToF(points), WrapMode.Clamp) { }
        public PathGradientBrush(ReadOnlySpan<Point> points) : this(ToF(points.ToArray()), WrapMode.Clamp) { }
        public PathGradientBrush(Point[] points, WrapMode wrapMode) : this(ToF(points), wrapMode) { }
        public PathGradientBrush(WrapMode wrapMode, ReadOnlySpan<Point> points) : this(ToF(points.ToArray()), wrapMode) { }
        public PathGradientBrush(PointF[] points, WrapMode wrapMode)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            GraphicsPath p = new GraphicsPath();
            p.AddPolygon(points);
            Init(p);
            WrapMode = wrapMode;
        }
        public PathGradientBrush(GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            Init(path);
            WrapMode = WrapMode.Clamp;
        }

        static PointF[] ToF(Point[] p)
        {
            if (p == null) throw new ArgumentNullException("points");
            PointF[] r = new PointF[p.Length];
            for (int i = 0; i < p.Length; i++) r[i] = p[i];
            return r;
        }

        void Init(GraphicsPath path)
        {
            Rectangle = path.GetBounds();
            CenterPoint = new PointF(Rectangle.X + Rectangle.Width / 2, Rectangle.Y + Rectangle.Height / 2);
            CenterColor = Color.Black;
            SurroundColors = new[] { Color.White };
        }

        public Color CenterColor { get; set; }
        public Color[] SurroundColors { get; set; }
        public PointF CenterPoint { get; set; }
        public RectangleF Rectangle { get; private set; }
        public Blend Blend { get; set; }
        public ColorBlend InterpolationColors { get; set; }
        public PointF FocusScales { get; set; }
        public WrapMode WrapMode { get; set; }
        public Matrix Transform { get => transform.Clone(); set => transform = (value ?? throw new ArgumentNullException(nameof(value))).Clone(); }
        public override object Clone() { PathGradientBrush b = (PathGradientBrush)MemberwiseClone(); b.transform = transform.Clone(); return b; }
        public void SetSigmaBellShape(float focus) { }
        public void SetSigmaBellShape(float focus, float scale) { }
        public void SetBlendTriangularShape(float focus) { }
        public void SetBlendTriangularShape(float focus, float scale) { }
        public void ResetTransform() => transform.Reset();
        public void MultiplyTransform(Matrix matrix) => transform.Multiply(matrix);
        public void MultiplyTransform(Matrix matrix, MatrixOrder order) => transform.Multiply(matrix, order);
        public void TranslateTransform(float dx, float dy) => transform.Translate(dx, dy);
        public void TranslateTransform(float dx, float dy, MatrixOrder order) => transform.Translate(dx, dy, order);
        public void ScaleTransform(float sx, float sy) => transform.Scale(sx, sy);
        public void ScaleTransform(float sx, float sy, MatrixOrder order) => transform.Scale(sx, sy, order);
        public void RotateTransform(float angle) => transform.Rotate(angle);
        public void RotateTransform(float angle, MatrixOrder order) => transform.Rotate(angle, order);

        internal override PaintSpec Paint(bool aa, int blendMode)
        {
            Color outer = SurroundColors != null && SurroundColors.Length > 0 ? SurroundColors[0] : Color.White;
            int[] colors; float[] pos;
            if (InterpolationColors != null && InterpolationColors.Colors != null && InterpolationColors.Colors.Length > 1)
            {
                // GDI+: position 0 is the boundary, 1 the centre.
                int n = InterpolationColors.Colors.Length;
                colors = new int[n]; pos = new float[n];
                for (int i = 0; i < n; i++) { colors[i] = InterpolationColors.Colors[n - 1 - i].ToArgb(); pos[i] = 1 - InterpolationColors.Positions[n - 1 - i]; }
            }
            else LinearGradientBrush.Stops(CenterColor, outer, Blend == null ? null : Invert(Blend), null, out colors, out pos);
            // Unit circle at the centre, stretched to the bounds by the shader matrix.
            float rx = Math.Max(Rectangle.Width / 2, 0.5f), ry = Math.Max(Rectangle.Height / 2, 0.5f);
            float cx = Rectangle.X + rx, cy = Rectangle.Y + ry;
            Matrix m = new Matrix(rx, 0, 0, ry, cx, cy);
            m.Multiply(transform, MatrixOrder.Append);
            float[] pf = Header(2, aa, blendMode, 0, 11 + pos.Length);
            pf[6] = 0; pf[7] = 0; pf[8] = 1;
            pf[9] = (CenterPoint.X - cx) / rx; pf[10] = (CenterPoint.Y - cy) / ry;
            PutMatrix(pf, 11, m);
            for (int i = 0; i < pos.Length; i++) pf[17 + i] = pos[i];
            return new PaintSpec { Pf = pf, Colors = colors };
        }

        static Blend Invert(Blend b)
        {
            // GDI+ blend positions run from the boundary (0) to the centre (1).
            int n = b.Factors.Length;
            Blend r = new Blend(n);
            for (int i = 0; i < n; i++) { r.Positions[i] = 1 - b.Positions[n - 1 - i]; r.Factors[i] = 1 - b.Factors[n - 1 - i]; }
            return r;
        }
    }
}
