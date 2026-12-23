using System.Globalization;

namespace System.Drawing
{
    /// <summary>An ARGB colour, optionally named, with the .NET semantics: two
    /// colours are equal only when value, name and known-ness agree
    /// (Color.Red != Color.FromArgb(255, 255, 0, 0)).</summary>
    [System.ComponentModel.TypeConverter("System.Drawing.ColorConverter, System.ComponentModel.TypeConverter")]
    public readonly partial struct Color : IEquatable<Color>
    {
        public static readonly Color Empty = default;

        const short StateKnownColorValid = 1, StateARGBValueValid = 2, StateNameValid = 8;
        const int FirstSystem = 1, LastSystemLow = 26, FirstSystemHigh = 168;

        readonly string name;
        readonly long value;
        readonly short knownColor;
        readonly short state;

        Color(long value, short state, string name, KnownColor knownColor)
        {
            this.value = value;
            this.state = state;
            this.name = name;
            this.knownColor = unchecked((short)knownColor);
        }

        internal Color(KnownColor knownColor)
        {
            value = 0;
            state = StateKnownColorValid;
            name = null;
            this.knownColor = unchecked((short)knownColor);
        }

        public byte R => unchecked((byte)(Value >> 16));
        public byte G => unchecked((byte)(Value >> 8));
        public byte B => unchecked((byte)Value);
        public byte A => unchecked((byte)(Value >> 24));

        public bool IsKnownColor => (state & StateKnownColorValid) != 0;
        public bool IsEmpty => state == 0;
        public bool IsNamedColor => (state & StateNameValid) != 0 || IsKnownColor;
        public bool IsSystemColor => IsKnownColor && (knownColor <= LastSystemLow || knownColor >= FirstSystemHigh);

        long Value
        {
            get
            {
                if ((state & StateARGBValueValid) != 0) return value;
                if (IsKnownColor && knownColor > 0 && knownColor < KnownArgb.Length) return KnownArgb[knownColor];
                return 0;
            }
        }

        public string Name
        {
            get
            {
                if ((state & StateNameValid) != 0) return name;
                if (IsKnownColor) return ((KnownColor)knownColor).ToString();
                return value.ToString("x");
            }
        }

        static void Check(int v, string name)
        {
            if (v < 0 || v > 255) throw new ArgumentException("Value of '" + v + "' is not valid for '" + name + "'. '" + name + "' should be greater than or equal to 0 and less than or equal to 255.", name);
        }

        public static Color FromArgb(int argb) => new Color(argb & 0xFFFFFFFFL, StateARGBValueValid, null, 0);

        public static Color FromArgb(int alpha, int red, int green, int blue)
        {
            Check(alpha, "alpha"); Check(red, "red"); Check(green, "green"); Check(blue, "blue");
            return new Color(((long)(uint)(alpha << 24 | red << 16 | green << 8 | blue)), StateARGBValueValid, null, 0);
        }

        public static Color FromArgb(int alpha, Color baseColor)
        {
            Check(alpha, "alpha");
            return FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B);
        }

        public static Color FromArgb(int red, int green, int blue) => FromArgb(255, red, green, blue);

        public static Color FromKnownColor(KnownColor color)
        {
            int k = (int)color;
            if (k <= 0 || k >= KnownArgb.Length) return FromName(color.ToString());
            return new Color(color);
        }

        static string[] knownNames;

        public static Color FromName(string name)
        {
            if (knownNames == null)
            {
                string[] names = new string[KnownArgb.Length];
                foreach (KnownColor k in (KnownColor[])Enum.GetValues(typeof(KnownColor)))
                    if ((int)k > 0 && (int)k < names.Length) names[(int)k] = k.ToString();
                knownNames = names;
            }
            for (int i = 1; i < knownNames.Length; i++)
                if (knownNames[i] != null && string.Equals(knownNames[i], name, StringComparison.OrdinalIgnoreCase))
                    return new Color((KnownColor)i);
            return new Color(0, StateNameValid, name, 0);
        }

        public float GetBrightness()
        {
            int r = R, g = G, b = B;
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            return (max + min) / (byte.MaxValue * 2f);
        }

        public float GetHue()
        {
            int r = R, g = G, b = B;
            if (r == g && g == b) return 0f;
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float delta = max - min;
            float hue;
            if (r == max) hue = (g - b) / delta;
            else if (g == max) hue = (b - r) / delta + 2f;
            else hue = (r - g) / delta + 4f;
            hue *= 60f;
            if (hue < 0f) hue += 360f;
            return hue;
        }

        public float GetSaturation()
        {
            int r = R, g = G, b = B;
            if (r == g && g == b) return 0f;
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            int div = max + min;
            if (div > byte.MaxValue) div = byte.MaxValue * 2 - max - min;
            return (max - min) / (float)div;
        }

        public int ToArgb() => unchecked((int)Value);

        public KnownColor ToKnownColor() => (KnownColor)knownColor;

        public override string ToString()
        {
            if (IsNamedColor) return "Color [" + Name + "]";
            if ((state & StateARGBValueValid) != 0) return "Color [A=" + A + ", R=" + R + ", G=" + G + ", B=" + B + "]";
            return "Color [Empty]";
        }

        public static bool operator ==(Color left, Color right) =>
            left.value == right.value && left.state == right.state && left.knownColor == right.knownColor && string.Equals(left.name, right.name);

        public static bool operator !=(Color left, Color right) => !(left == right);

        public override bool Equals(object obj) => obj is Color other && this == other;
        public bool Equals(Color other) => this == other;
        public override int GetHashCode()
        {
            if (name != null && !IsKnownColor) return name.GetHashCode();
            return unchecked((int)value ^ state * 31 ^ knownColor * 977);
        }
    }

    public static class ColorTranslator
    {
        public static int ToWin32(Color c) => c.R | c.G << 8 | c.B << 16;
        public static int ToOle(Color c) => ToWin32(c);
        public static Color FromOle(int oleColor) => FromWin32(oleColor);
        public static Color FromWin32(int win32Color) => Color.FromArgb(win32Color & 0xFF, (win32Color >> 8) & 0xFF, (win32Color >> 16) & 0xFF);

        public static Color FromHtml(string htmlColor)
        {
            if (string.IsNullOrEmpty(htmlColor)) return Color.Empty;
            string s = htmlColor.Trim();
            if (s[0] == '#')
            {
                s = s.Substring(1);
                if (s.Length == 3)
                {
                    int r = Hex(s[0]), g = Hex(s[1]), b = Hex(s[2]);
                    return Color.FromArgb(r * 17, g * 17, b * 17);
                }
                if (s.Length == 6)
                    return Color.FromArgb(int.Parse(s.Substring(0, 2), NumberStyles.HexNumber), int.Parse(s.Substring(2, 2), NumberStyles.HexNumber), int.Parse(s.Substring(4, 2), NumberStyles.HexNumber));
                throw new Exception(htmlColor + " is not a valid value for Int32.");
            }
            if (string.Equals(s, "LightGrey", StringComparison.OrdinalIgnoreCase)) return Color.LightGray;
            Color c = Color.FromName(s);
            if (!c.IsKnownColor) throw new Exception(htmlColor + " is not a valid value for Int32.");
            return c;
        }

        static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            c = char.ToLowerInvariant(c);
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            throw new Exception("Invalid hex digit.");
        }

        public static string ToHtml(Color c)
        {
            if (c.IsEmpty) return "";
            if (c.IsKnownColor && !c.IsSystemColor) return c.Name;
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }
    }

    [System.ComponentModel.TypeConverter("System.Drawing.PointConverter, System.ComponentModel.TypeConverter")]
    public struct Point : IEquatable<Point>
    {
        public static readonly Point Empty = default;
        int x, y;

        public Point(int x, int y) { this.x = x; this.y = y; }
        public Point(Size sz) { x = sz.Width; y = sz.Height; }
        public Point(int dw) { x = (short)(dw & 0xFFFF); y = (short)((dw >> 16) & 0xFFFF); }

        public readonly bool IsEmpty => x == 0 && y == 0;
        public int X { readonly get => x; set => x = value; }
        public int Y { readonly get => y; set => y = value; }

        public static implicit operator PointF(Point p) => new PointF(p.X, p.Y);
        public static explicit operator Size(Point p) => new Size(p.X, p.Y);
        public static Point operator +(Point pt, Size sz) => Add(pt, sz);
        public static Point operator -(Point pt, Size sz) => Subtract(pt, sz);
        public static bool operator ==(Point left, Point right) => left.X == right.X && left.Y == right.Y;
        public static bool operator !=(Point left, Point right) => !(left == right);
        public static Point Add(Point pt, Size sz) => new Point(unchecked(pt.X + sz.Width), unchecked(pt.Y + sz.Height));
        public static Point Subtract(Point pt, Size sz) => new Point(unchecked(pt.X - sz.Width), unchecked(pt.Y - sz.Height));
        public static Point Ceiling(PointF value) => new Point((int)Math.Ceiling(value.X), (int)Math.Ceiling(value.Y));
        public static Point Truncate(PointF value) => new Point((int)value.X, (int)value.Y);
        public static Point Round(PointF value) => new Point((int)Math.Round(value.X), (int)Math.Round(value.Y));
        public override readonly bool Equals(object obj) => obj is Point p && Equals(p);
        public readonly bool Equals(Point other) => this == other;
        public override readonly int GetHashCode() => unchecked(x * 397 ^ y);
        public void Offset(int dx, int dy) { unchecked { x += dx; y += dy; } }
        public void Offset(Point p) => Offset(p.X, p.Y);
        public override readonly string ToString() => "{X=" + X + ",Y=" + Y + "}";
    }

    public struct PointF : IEquatable<PointF>
    {
        public static readonly PointF Empty = default;
        float x, y;

        public PointF(float x, float y) { this.x = x; this.y = y; }

        public readonly bool IsEmpty => x == 0f && y == 0f;
        public float X { readonly get => x; set => x = value; }
        public float Y { readonly get => y; set => y = value; }

        public static PointF operator +(PointF pt, Size sz) => Add(pt, sz);
        public static PointF operator -(PointF pt, Size sz) => Subtract(pt, sz);
        public static PointF operator +(PointF pt, SizeF sz) => Add(pt, sz);
        public static PointF operator -(PointF pt, SizeF sz) => Subtract(pt, sz);
        public static bool operator ==(PointF left, PointF right) => left.X == right.X && left.Y == right.Y;
        public static bool operator !=(PointF left, PointF right) => !(left == right);
        public static PointF Add(PointF pt, Size sz) => new PointF(pt.X + sz.Width, pt.Y + sz.Height);
        public static PointF Subtract(PointF pt, Size sz) => new PointF(pt.X - sz.Width, pt.Y - sz.Height);
        public static PointF Add(PointF pt, SizeF sz) => new PointF(pt.X + sz.Width, pt.Y + sz.Height);
        public static PointF Subtract(PointF pt, SizeF sz) => new PointF(pt.X - sz.Width, pt.Y - sz.Height);
        public override readonly bool Equals(object obj) => obj is PointF p && Equals(p);
        public readonly bool Equals(PointF other) => this == other;
        public override readonly int GetHashCode() => x.GetHashCode() * 397 ^ y.GetHashCode();
        public override readonly string ToString() => "{X=" + x + ", Y=" + y + "}";
    }

    [System.ComponentModel.TypeConverter("System.Drawing.SizeConverter, System.ComponentModel.TypeConverter")]
    public struct Size : IEquatable<Size>
    {
        public static readonly Size Empty = default;
        int width, height;

        public Size(Point pt) { width = pt.X; height = pt.Y; }
        public Size(int width, int height) { this.width = width; this.height = height; }

        public readonly bool IsEmpty => width == 0 && height == 0;
        public int Width { readonly get => width; set => width = value; }
        public int Height { readonly get => height; set => height = value; }

        public static implicit operator SizeF(Size p) => new SizeF(p.Width, p.Height);
        public static explicit operator Point(Size size) => new Point(size.Width, size.Height);
        public static Size operator +(Size sz1, Size sz2) => Add(sz1, sz2);
        public static Size operator -(Size sz1, Size sz2) => Subtract(sz1, sz2);
        public static Size operator *(int left, Size right) => new Size(unchecked(left * right.width), unchecked(left * right.height));
        public static Size operator *(Size left, int right) => right * left;
        public static Size operator /(Size left, int right) => new Size(unchecked(left.width / right), unchecked(left.height / right));
        public static SizeF operator *(float left, Size right) => new SizeF(left * right.width, left * right.height);
        public static SizeF operator *(Size left, float right) => right * left;
        public static SizeF operator /(Size left, float right) => new SizeF(left.width / right, left.height / right);
        public static bool operator ==(Size sz1, Size sz2) => sz1.Width == sz2.Width && sz1.Height == sz2.Height;
        public static bool operator !=(Size sz1, Size sz2) => !(sz1 == sz2);
        public static Size Add(Size sz1, Size sz2) => new Size(unchecked(sz1.Width + sz2.Width), unchecked(sz1.Height + sz2.Height));
        public static Size Subtract(Size sz1, Size sz2) => new Size(unchecked(sz1.Width - sz2.Width), unchecked(sz1.Height - sz2.Height));
        public static Size Ceiling(SizeF value) => new Size((int)Math.Ceiling(value.Width), (int)Math.Ceiling(value.Height));
        public static Size Truncate(SizeF value) => new Size((int)value.Width, (int)value.Height);
        public static Size Round(SizeF value) => new Size((int)Math.Round(value.Width), (int)Math.Round(value.Height));
        public override readonly bool Equals(object obj) => obj is Size s && Equals(s);
        public readonly bool Equals(Size other) => this == other;
        public override readonly int GetHashCode() => unchecked(width * 397 ^ height);
        public override readonly string ToString() => "{Width=" + width + ", Height=" + height + "}";
    }

    [System.ComponentModel.TypeConverter("System.Drawing.SizeFConverter, System.ComponentModel.TypeConverter")]
    public struct SizeF : IEquatable<SizeF>
    {
        public static readonly SizeF Empty = default;
        float width, height;

        public SizeF(SizeF size) { width = size.width; height = size.height; }
        public SizeF(PointF pt) { width = pt.X; height = pt.Y; }
        public SizeF(float width, float height) { this.width = width; this.height = height; }

        public readonly bool IsEmpty => width == 0 && height == 0;
        public float Width { readonly get => width; set => width = value; }
        public float Height { readonly get => height; set => height = value; }

        public static SizeF operator +(SizeF sz1, SizeF sz2) => Add(sz1, sz2);
        public static SizeF operator -(SizeF sz1, SizeF sz2) => Subtract(sz1, sz2);
        public static SizeF operator *(float left, SizeF right) => new SizeF(left * right.width, left * right.height);
        public static SizeF operator *(SizeF left, float right) => right * left;
        public static SizeF operator /(SizeF left, float right) => new SizeF(left.width / right, left.height / right);
        public static bool operator ==(SizeF sz1, SizeF sz2) => sz1.Width == sz2.Width && sz1.Height == sz2.Height;
        public static bool operator !=(SizeF sz1, SizeF sz2) => !(sz1 == sz2);
        public static explicit operator PointF(SizeF size) => new PointF(size.Width, size.Height);
        public static SizeF Add(SizeF sz1, SizeF sz2) => new SizeF(sz1.Width + sz2.Width, sz1.Height + sz2.Height);
        public static SizeF Subtract(SizeF sz1, SizeF sz2) => new SizeF(sz1.Width - sz2.Width, sz1.Height - sz2.Height);
        public override readonly bool Equals(object obj) => obj is SizeF s && Equals(s);
        public readonly bool Equals(SizeF other) => this == other;
        public override readonly int GetHashCode() => width.GetHashCode() * 397 ^ height.GetHashCode();
        public readonly PointF ToPointF() => (PointF)this;
        public readonly Size ToSize() => Size.Truncate(this);
        public override readonly string ToString() => "{Width=" + width + ", Height=" + height + "}";
    }

    [System.ComponentModel.TypeConverter("System.Drawing.RectangleConverter, System.ComponentModel.TypeConverter")]
    public struct Rectangle : IEquatable<Rectangle>
    {
        public static readonly Rectangle Empty = default;
        int x, y, width, height;

        public Rectangle(int x, int y, int width, int height) { this.x = x; this.y = y; this.width = width; this.height = height; }
        public Rectangle(Point location, Size size) { x = location.X; y = location.Y; width = size.Width; height = size.Height; }

        public static Rectangle FromLTRB(int left, int top, int right, int bottom) => new Rectangle(left, top, unchecked(right - left), unchecked(bottom - top));

        public Point Location { readonly get => new Point(X, Y); set { X = value.X; Y = value.Y; } }
        public Size Size { readonly get => new Size(Width, Height); set { Width = value.Width; Height = value.Height; } }
        public int X { readonly get => x; set => x = value; }
        public int Y { readonly get => y; set => y = value; }
        public int Width { readonly get => width; set => width = value; }
        public int Height { readonly get => height; set => height = value; }
        public readonly int Left => X;
        public readonly int Top => Y;
        public readonly int Right => unchecked(X + Width);
        public readonly int Bottom => unchecked(Y + Height);
        public readonly bool IsEmpty => height == 0 && width == 0 && x == 0 && y == 0;

        public override readonly bool Equals(object obj) => obj is Rectangle r && Equals(r);
        public readonly bool Equals(Rectangle other) => this == other;
        public static bool operator ==(Rectangle left, Rectangle right) => left.X == right.X && left.Y == right.Y && left.Width == right.Width && left.Height == right.Height;
        public static bool operator !=(Rectangle left, Rectangle right) => !(left == right);

        public static Rectangle Ceiling(RectangleF value) => new Rectangle((int)Math.Ceiling(value.X), (int)Math.Ceiling(value.Y), (int)Math.Ceiling(value.Width), (int)Math.Ceiling(value.Height));
        public static Rectangle Truncate(RectangleF value) => new Rectangle((int)value.X, (int)value.Y, (int)value.Width, (int)value.Height);
        public static Rectangle Round(RectangleF value) => new Rectangle((int)Math.Round(value.X), (int)Math.Round(value.Y), (int)Math.Round(value.Width), (int)Math.Round(value.Height));

        public readonly bool Contains(int x, int y) => X <= x && x < X + Width && Y <= y && y < Y + Height;
        public readonly bool Contains(Point pt) => Contains(pt.X, pt.Y);
        public readonly bool Contains(Rectangle rect) => X <= rect.X && rect.X + rect.Width <= X + Width && Y <= rect.Y && rect.Y + rect.Height <= Y + Height;
        public override readonly int GetHashCode() => unchecked(((X * 397 ^ Y) * 397 ^ Width) * 397 ^ Height);

        public void Inflate(int width, int height)
        {
            unchecked { X -= width; Y -= height; Width += 2 * width; Height += 2 * height; }
        }
        public void Inflate(Size size) => Inflate(size.Width, size.Height);
        public static Rectangle Inflate(Rectangle rect, int x, int y) { Rectangle r = rect; r.Inflate(x, y); return r; }

        public void Intersect(Rectangle rect) => this = Intersect(rect, this);
        public static Rectangle Intersect(Rectangle a, Rectangle b)
        {
            int x1 = Math.Max(a.X, b.X), x2 = Math.Min(a.X + a.Width, b.X + b.Width);
            int y1 = Math.Max(a.Y, b.Y), y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
            if (x2 >= x1 && y2 >= y1) return new Rectangle(x1, y1, x2 - x1, y2 - y1);
            return Empty;
        }
        public readonly bool IntersectsWith(Rectangle rect) => rect.X < X + Width && X < rect.X + rect.Width && rect.Y < Y + Height && Y < rect.Y + rect.Height;
        public static Rectangle Union(Rectangle a, Rectangle b)
        {
            int x1 = Math.Min(a.X, b.X), x2 = Math.Max(a.X + a.Width, b.X + b.Width);
            int y1 = Math.Min(a.Y, b.Y), y2 = Math.Max(a.Y + a.Height, b.Y + b.Height);
            return new Rectangle(x1, y1, x2 - x1, y2 - y1);
        }
        public void Offset(Point pos) => Offset(pos.X, pos.Y);
        public void Offset(int x, int y) { unchecked { X += x; Y += y; } }
        public override readonly string ToString() => "{X=" + X + ",Y=" + Y + ",Width=" + Width + ",Height=" + Height + "}";
    }

    public struct RectangleF : IEquatable<RectangleF>
    {
        public static readonly RectangleF Empty = default;
        float x, y, width, height;

        public RectangleF(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
        public RectangleF(PointF location, SizeF size) { x = location.X; y = location.Y; width = size.Width; height = size.Height; }

        public static RectangleF FromLTRB(float left, float top, float right, float bottom) => new RectangleF(left, top, right - left, bottom - top);

        public PointF Location { readonly get => new PointF(X, Y); set { X = value.X; Y = value.Y; } }
        public SizeF Size { readonly get => new SizeF(Width, Height); set { Width = value.Width; Height = value.Height; } }
        public float X { readonly get => x; set => x = value; }
        public float Y { readonly get => y; set => y = value; }
        public float Width { readonly get => width; set => width = value; }
        public float Height { readonly get => height; set => height = value; }
        public readonly float Left => X;
        public readonly float Top => Y;
        public readonly float Right => X + Width;
        public readonly float Bottom => Y + Height;
        public readonly bool IsEmpty => (Width <= 0) || (Height <= 0);

        public override readonly bool Equals(object obj) => obj is RectangleF r && Equals(r);
        public readonly bool Equals(RectangleF other) => this == other;
        public static bool operator ==(RectangleF left, RectangleF right) => left.X == right.X && left.Y == right.Y && left.Width == right.Width && left.Height == right.Height;
        public static bool operator !=(RectangleF left, RectangleF right) => !(left == right);

        public readonly bool Contains(float x, float y) => X <= x && x < X + Width && Y <= y && y < Y + Height;
        public readonly bool Contains(PointF pt) => Contains(pt.X, pt.Y);
        public readonly bool Contains(RectangleF rect) => X <= rect.X && rect.X + rect.Width <= X + Width && Y <= rect.Y && rect.Y + rect.Height <= Y + Height;
        public override readonly int GetHashCode() => ((X.GetHashCode() * 397 ^ Y.GetHashCode()) * 397 ^ Width.GetHashCode()) * 397 ^ Height.GetHashCode();

        public void Inflate(float x, float y) { X -= x; Y -= y; Width += 2 * x; Height += 2 * y; }
        public void Inflate(SizeF size) => Inflate(size.Width, size.Height);
        public static RectangleF Inflate(RectangleF rect, float x, float y) { RectangleF r = rect; r.Inflate(x, y); return r; }

        public void Intersect(RectangleF rect) => this = Intersect(rect, this);
        public static RectangleF Intersect(RectangleF a, RectangleF b)
        {
            float x1 = Math.Max(a.X, b.X), x2 = Math.Min(a.X + a.Width, b.X + b.Width);
            float y1 = Math.Max(a.Y, b.Y), y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
            if (x2 >= x1 && y2 >= y1) return new RectangleF(x1, y1, x2 - x1, y2 - y1);
            return Empty;
        }
        public readonly bool IntersectsWith(RectangleF rect) => rect.X < X + Width && X < rect.X + rect.Width && rect.Y < Y + Height && Y < rect.Y + rect.Height;
        public static RectangleF Union(RectangleF a, RectangleF b)
        {
            float x1 = Math.Min(a.X, b.X), x2 = Math.Max(a.X + a.Width, b.X + b.Width);
            float y1 = Math.Min(a.Y, b.Y), y2 = Math.Max(a.Y + a.Height, b.Y + b.Height);
            return new RectangleF(x1, y1, x2 - x1, y2 - y1);
        }
        public void Offset(PointF pos) => Offset(pos.X, pos.Y);
        public void Offset(float x, float y) { X += x; Y += y; }
        public static implicit operator RectangleF(Rectangle r) => new RectangleF(r.X, r.Y, r.Width, r.Height);
        public override readonly string ToString() => "{X=" + X + ",Y=" + Y + ",Width=" + Width + ",Height=" + Height + "}";
    }
}
