using System;
using System.Globalization;

namespace SkiaSharp
{
    public readonly struct SKColor : IEquatable<SKColor>
    {
        public static readonly SKColor Empty = default;
        readonly uint color;

        public SKColor(uint value) { color = value; }
        public SKColor(byte red, byte green, byte blue, byte alpha) { color = (uint)(alpha << 24 | red << 16 | green << 8 | blue); }
        public SKColor(byte red, byte green, byte blue) { color = 0xFF000000u | (uint)(red << 16 | green << 8 | blue); }

        public byte Alpha => (byte)(color >> 24);
        public byte Red => (byte)(color >> 16);
        public byte Green => (byte)(color >> 8);
        public byte Blue => (byte)color;
        public float Hue { get { ToHsv(out float h, out _, out _); return h; } }

        public SKColor WithRed(byte red) => new SKColor(red, Green, Blue, Alpha);
        public SKColor WithGreen(byte green) => new SKColor(Red, green, Blue, Alpha);
        public SKColor WithBlue(byte blue) => new SKColor(Red, Green, blue, Alpha);
        public SKColor WithAlpha(byte alpha) => new SKColor(Red, Green, Blue, alpha);

        public static SKColor FromHsl(float h, float s, float l, byte a = 255)
        {
            s /= 100f; l /= 100f;
            float c = (1 - Math.Abs(2 * l - 1)) * s;
            float x = c * (1 - Math.Abs(h / 60f % 2 - 1));
            float m = l - c / 2;
            Rgb(h, c, x, out float r, out float g, out float b);
            return new SKColor((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255), a);
        }

        public static SKColor FromHsv(float h, float s, float v, byte a = 255)
        {
            s /= 100f; v /= 100f;
            float c = v * s;
            float x = c * (1 - Math.Abs(h / 60f % 2 - 1));
            float m = v - c;
            Rgb(h, c, x, out float r, out float g, out float b);
            return new SKColor((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255), a);
        }

        static void Rgb(float h, float c, float x, out float r, out float g, out float b)
        {
            h = ((h % 360) + 360) % 360;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
        }

        public void ToHsl(out float h, out float s, out float l)
        {
            float r = Red / 255f, g = Green / 255f, b = Blue / 255f;
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            h = 0; s = 0; l = (max + min) / 2;
            if (d != 0)
            {
                s = d / (1 - Math.Abs(2 * l - 1));
                h = HueOf(r, g, b, max, d);
            }
            s *= 100; l *= 100;
        }

        public void ToHsv(out float h, out float s, out float v)
        {
            float r = Red / 255f, g = Green / 255f, b = Blue / 255f;
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float d = max - min;
            h = d == 0 ? 0 : HueOf(r, g, b, max, d);
            s = max == 0 ? 0 : d / max * 100;
            v = max * 100;
        }

        static float HueOf(float r, float g, float b, float max, float d)
        {
            float h;
            if (max == r) h = (g - b) / d % 6;
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
            return h < 0 ? h + 360 : h;
        }

        public override string ToString() => "#" + color.ToString("x8");
        public bool Equals(SKColor obj) => obj.color == color;
        public override bool Equals(object other) => other is SKColor c && c.color == color;
        public static bool operator ==(SKColor left, SKColor right) => left.color == right.color;
        public static bool operator !=(SKColor left, SKColor right) => left.color != right.color;
        public override int GetHashCode() => color.GetHashCode();
        public static implicit operator SKColor(uint color) => new SKColor(color);
        public static explicit operator uint(SKColor color) => color.color;

        public static SKColor Parse(string hexString)
        {
            if (!TryParse(hexString, out SKColor c)) throw new ArgumentException("Invalid hexadecimal color string.", nameof(hexString));
            return c;
        }

        public static bool TryParse(string hexString, out SKColor color)
        {
            color = Empty;
            if (string.IsNullOrWhiteSpace(hexString)) return false;
            string s = hexString.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
            switch (s.Length)
            {
                case 3: color = new SKColor((byte)(((v >> 8) & 0xF) * 17), (byte)(((v >> 4) & 0xF) * 17), (byte)((v & 0xF) * 17)); return true;
                case 4: color = new SKColor((byte)(((v >> 8) & 0xF) * 17), (byte)(((v >> 4) & 0xF) * 17), (byte)((v & 0xF) * 17), (byte)(((v >> 12) & 0xF) * 17)); return true;
                case 6: color = new SKColor(0xFF000000u | v); return true;
                case 8: color = new SKColor(v); return true;
                default: return false;
            }
        }
    }

    public readonly struct SKColorF : IEquatable<SKColorF>
    {
        public static readonly SKColorF Empty = default;
        public SKColorF(float red, float green, float blue) { Red = red; Green = green; Blue = blue; Alpha = 1f; }
        public SKColorF(float red, float green, float blue, float alpha) { Red = red; Green = green; Blue = blue; Alpha = alpha; }
        public float Red { get; }
        public float Green { get; }
        public float Blue { get; }
        public float Alpha { get; }
        public SKColorF WithAlpha(float alpha) => new SKColorF(Red, Green, Blue, alpha);
        public static implicit operator SKColor(SKColorF c) => new SKColor(B(c.Red), B(c.Green), B(c.Blue), B(c.Alpha));
        public static implicit operator SKColorF(SKColor c) => new SKColorF(c.Red / 255f, c.Green / 255f, c.Blue / 255f, c.Alpha / 255f);
        static byte B(float v) => (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
        public bool Equals(SKColorF obj) => obj.Red == Red && obj.Green == Green && obj.Blue == Blue && obj.Alpha == Alpha;
        public override bool Equals(object obj) => obj is SKColorF f && Equals(f);
        public override int GetHashCode() => Red.GetHashCode() ^ Green.GetHashCode() * 3 ^ Blue.GetHashCode() * 7 ^ Alpha.GetHashCode() * 11;
        public static bool operator ==(SKColorF left, SKColorF right) => left.Equals(right);
        public static bool operator !=(SKColorF left, SKColorF right) => !left.Equals(right);
        public override string ToString() => ((SKColor)this).ToString();
    }

    public struct SKPoint : IEquatable<SKPoint>
    {
        public static readonly SKPoint Empty = default;
        float x, y;
        public SKPoint(float x, float y) { this.x = x; this.y = y; }
        public readonly bool IsEmpty => this == Empty;
        public readonly float Length => (float)Math.Sqrt(x * x + y * y);
        public readonly float LengthSquared => x * x + y * y;
        public float X { readonly get => x; set => x = value; }
        public float Y { readonly get => y; set => y = value; }
        public void Offset(SKPoint p) { x += p.x; y += p.y; }
        public void Offset(float dx, float dy) { x += dx; y += dy; }
        public static SKPoint Normalize(SKPoint point) { float l = point.Length; return l == 0 ? Empty : new SKPoint(point.x / l, point.y / l); }
        public static float Distance(SKPoint point, SKPoint other) => (point - other).Length;
        public static float DistanceSquared(SKPoint point, SKPoint other) => (point - other).LengthSquared;
        public static SKPoint Reflect(SKPoint point, SKPoint normal)
        {
            float d = 2 * (point.x * normal.x + point.y * normal.y);
            return new SKPoint(point.x - d * normal.x, point.y - d * normal.y);
        }
        public static SKPoint Add(SKPoint pt, SKSize sz) => pt + sz;
        public static SKPoint Add(SKPoint pt, SKPoint other) => pt + other;
        public static SKPoint Subtract(SKPoint pt, SKSize sz) => pt - sz;
        public static SKPoint Subtract(SKPoint pt, SKPoint other) => pt - other;
        public static SKPoint operator +(SKPoint pt, SKSize sz) => new SKPoint(pt.x + sz.Width, pt.y + sz.Height);
        public static SKPoint operator +(SKPoint pt, SKPoint sz) => new SKPoint(pt.x + sz.x, pt.y + sz.y);
        public static SKPoint operator +(SKPoint pt, SKPointI sz) => new SKPoint(pt.x + sz.X, pt.y + sz.Y);
        public static SKPoint operator -(SKPoint pt, SKSize sz) => new SKPoint(pt.x - sz.Width, pt.y - sz.Height);
        public static SKPoint operator -(SKPoint pt, SKPoint sz) => new SKPoint(pt.x - sz.x, pt.y - sz.y);
        public static SKPoint operator -(SKPoint pt, SKPointI sz) => new SKPoint(pt.x - sz.X, pt.y - sz.Y);
        public static SKPoint operator *(SKPoint pt, float scale) => new SKPoint(pt.x * scale, pt.y * scale);
        public static SKPoint operator /(SKPoint pt, float scale) => new SKPoint(pt.x / scale, pt.y / scale);
        public static SKPoint operator -(SKPoint pt) => new SKPoint(-pt.x, -pt.y);
        public static bool operator ==(SKPoint left, SKPoint right) => left.x == right.x && left.y == right.y;
        public static bool operator !=(SKPoint left, SKPoint right) => !(left == right);
        public static implicit operator SKPoint(SKPointI p) => new SKPoint(p.X, p.Y);
        public readonly bool Equals(SKPoint obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKPoint p && this == p;
        public override readonly int GetHashCode() => x.GetHashCode() * 397 ^ y.GetHashCode();
        public override readonly string ToString() => "{X=" + x + ", Y=" + y + "}";
    }

    public struct SKPointI : IEquatable<SKPointI>
    {
        public static readonly SKPointI Empty = default;
        int x, y;
        public SKPointI(SKSizeI sz) { x = sz.Width; y = sz.Height; }
        public SKPointI(int x, int y) { this.x = x; this.y = y; }
        public readonly bool IsEmpty => this == Empty;
        public readonly int Length => (int)Math.Sqrt(x * x + y * y);
        public readonly int LengthSquared => x * x + y * y;
        public int X { readonly get => x; set => x = value; }
        public int Y { readonly get => y; set => y = value; }
        public void Offset(SKPointI p) { x += p.x; y += p.y; }
        public void Offset(int dx, int dy) { x += dx; y += dy; }
        public static SKPointI Ceiling(SKPoint value) => new SKPointI((int)Math.Ceiling(value.X), (int)Math.Ceiling(value.Y));
        public static SKPointI Round(SKPoint value) => new SKPointI((int)Math.Round(value.X), (int)Math.Round(value.Y));
        public static SKPointI Truncate(SKPoint value) => new SKPointI((int)value.X, (int)value.Y);
        public static SKPointI operator +(SKPointI pt, SKSizeI sz) => new SKPointI(pt.x + sz.Width, pt.y + sz.Height);
        public static SKPointI operator +(SKPointI pt, SKPointI sz) => new SKPointI(pt.x + sz.x, pt.y + sz.y);
        public static SKPointI operator -(SKPointI pt, SKSizeI sz) => new SKPointI(pt.x - sz.Width, pt.y - sz.Height);
        public static SKPointI operator -(SKPointI pt, SKPointI sz) => new SKPointI(pt.x - sz.x, pt.y - sz.y);
        public static bool operator ==(SKPointI left, SKPointI right) => left.x == right.x && left.y == right.y;
        public static bool operator !=(SKPointI left, SKPointI right) => !(left == right);
        public static explicit operator SKSizeI(SKPointI p) => new SKSizeI(p.x, p.y);
        public readonly bool Equals(SKPointI obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKPointI p && this == p;
        public override readonly int GetHashCode() => x * 397 ^ y;
        public override readonly string ToString() => "{X=" + x + ",Y=" + y + "}";
    }

    public struct SKPoint3 : IEquatable<SKPoint3>
    {
        public static readonly SKPoint3 Empty = default;
        public SKPoint3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public readonly bool IsEmpty => X == 0 && Y == 0 && Z == 0;
        public readonly bool Equals(SKPoint3 obj) => obj.X == X && obj.Y == Y && obj.Z == Z;
        public override readonly bool Equals(object obj) => obj is SKPoint3 p && Equals(p);
        public override readonly int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode() * 3 ^ Z.GetHashCode() * 7;
        public static bool operator ==(SKPoint3 left, SKPoint3 right) => left.Equals(right);
        public static bool operator !=(SKPoint3 left, SKPoint3 right) => !left.Equals(right);
    }

    public struct SKSize : IEquatable<SKSize>
    {
        public static readonly SKSize Empty = default;
        float w, h;
        public SKSize(float width, float height) { w = width; h = height; }
        public SKSize(SKPoint pt) { w = pt.X; h = pt.Y; }
        public readonly bool IsEmpty => this == Empty;
        public float Width { readonly get => w; set => w = value; }
        public float Height { readonly get => h; set => h = value; }
        public readonly SKPoint ToPoint() => new SKPoint(w, h);
        public readonly SKSizeI ToSizeI() => new SKSizeI((int)w, (int)h);
        public static SKSize Add(SKSize sz1, SKSize sz2) => sz1 + sz2;
        public static SKSize Subtract(SKSize sz1, SKSize sz2) => sz1 - sz2;
        public static SKSize operator +(SKSize sz1, SKSize sz2) => new SKSize(sz1.w + sz2.w, sz1.h + sz2.h);
        public static SKSize operator -(SKSize sz1, SKSize sz2) => new SKSize(sz1.w - sz2.w, sz1.h - sz2.h);
        public static explicit operator SKPoint(SKSize size) => new SKPoint(size.w, size.h);
        public static implicit operator SKSize(SKSizeI size) => new SKSize(size.Width, size.Height);
        public static bool operator ==(SKSize sz1, SKSize sz2) => sz1.w == sz2.w && sz1.h == sz2.h;
        public static bool operator !=(SKSize sz1, SKSize sz2) => !(sz1 == sz2);
        public readonly bool Equals(SKSize obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKSize s && this == s;
        public override readonly int GetHashCode() => w.GetHashCode() * 397 ^ h.GetHashCode();
        public override readonly string ToString() => "{Width=" + w + ", Height=" + h + "}";
    }

    public struct SKSizeI : IEquatable<SKSizeI>
    {
        public static readonly SKSizeI Empty = default;
        int w, h;
        public SKSizeI(int width, int height) { w = width; h = height; }
        public SKSizeI(SKPointI pt) { w = pt.X; h = pt.Y; }
        public readonly bool IsEmpty => this == Empty;
        public int Width { readonly get => w; set => w = value; }
        public int Height { readonly get => h; set => h = value; }
        public readonly SKPointI ToPointI() => new SKPointI(w, h);
        public static SKSizeI operator +(SKSizeI sz1, SKSizeI sz2) => new SKSizeI(sz1.w + sz2.w, sz1.h + sz2.h);
        public static SKSizeI operator -(SKSizeI sz1, SKSizeI sz2) => new SKSizeI(sz1.w - sz2.w, sz1.h - sz2.h);
        public static bool operator ==(SKSizeI sz1, SKSizeI sz2) => sz1.w == sz2.w && sz1.h == sz2.h;
        public static bool operator !=(SKSizeI sz1, SKSizeI sz2) => !(sz1 == sz2);
        public readonly bool Equals(SKSizeI obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKSizeI s && this == s;
        public override readonly int GetHashCode() => w * 397 ^ h;
        public override readonly string ToString() => "{Width=" + w + ", Height=" + h + "}";
    }

    public struct SKRect : IEquatable<SKRect>
    {
        public static readonly SKRect Empty = default;
        float left, top, right, bottom;

        public SKRect(float left, float top, float right, float bottom) { this.left = left; this.top = top; this.right = right; this.bottom = bottom; }

        public float Left { readonly get => left; set => left = value; }
        public float Top { readonly get => top; set => top = value; }
        public float Right { readonly get => right; set => right = value; }
        public float Bottom { readonly get => bottom; set => bottom = value; }
        public readonly float MidX => left + Width / 2f;
        public readonly float MidY => top + Height / 2f;
        public readonly float Width => right - left;
        public readonly float Height => bottom - top;
        public readonly bool IsEmpty => this == Empty;
        public SKSize Size { readonly get => new SKSize(Width, Height); set { right = left + value.Width; bottom = top + value.Height; } }
        public SKPoint Location { readonly get => new SKPoint(left, top); set => this = Create(value, Size); }
        public readonly SKRect Standardized => new SKRect(Math.Min(left, right), Math.Min(top, bottom), Math.Max(left, right), Math.Max(top, bottom));

        public static SKRect Create(SKPoint location, SKSize size) => Create(location.X, location.Y, size.Width, size.Height);
        public static SKRect Create(SKSize size) => Create(0, 0, size.Width, size.Height);
        public static SKRect Create(float width, float height) => new SKRect(0, 0, width, height);
        public static SKRect Create(float x, float y, float width, float height) => new SKRect(x, y, x + width, y + height);

        public readonly SKRect AspectFit(SKSize size) => Aspect(size, true);
        public readonly SKRect AspectFill(SKSize size) => Aspect(size, false);
        readonly SKRect Aspect(SKSize size, bool fit)
        {
            if (size.Width == 0 || size.Height == 0 || Width == 0 || Height == 0) return Create(MidX, MidY, 0, 0);
            float s = fit ? Math.Min(Width / size.Width, Height / size.Height) : Math.Max(Width / size.Width, Height / size.Height);
            float w = size.Width * s, h = size.Height * s;
            return Create(MidX - w / 2, MidY - h / 2, w, h);
        }

        public static SKRect Inflate(SKRect rect, float x, float y) { SKRect r = rect; r.Inflate(x, y); return r; }
        public void Inflate(SKSize size) => Inflate(size.Width, size.Height);
        public void Inflate(float x, float y) { left -= x; top -= y; right += x; bottom += y; }
        public static SKRect Intersect(SKRect a, SKRect b) => a.IntersectsWithInclusive(b) ? new SKRect(Math.Max(a.left, b.left), Math.Max(a.top, b.top), Math.Min(a.right, b.right), Math.Min(a.bottom, b.bottom)) : Empty;
        public void Intersect(SKRect rect) => this = Intersect(this, rect);
        public static SKRect Union(SKRect a, SKRect b) => new SKRect(Math.Min(a.left, b.left), Math.Min(a.top, b.top), Math.Max(a.right, b.right), Math.Max(a.bottom, b.bottom));
        public void Union(SKRect rect) => this = Union(this, rect);
        public static implicit operator SKRect(SKRectI r) => new SKRect(r.Left, r.Top, r.Right, r.Bottom);
        public readonly bool Contains(float x, float y) => x >= left && x < right && y >= top && y < bottom;
        public readonly bool Contains(SKPoint pt) => Contains(pt.X, pt.Y);
        public readonly bool Contains(SKRect rect) => left <= rect.left && right >= rect.right && top <= rect.top && bottom >= rect.bottom;
        public readonly bool IntersectsWith(SKRect rect) => left < rect.right && right > rect.left && top < rect.bottom && bottom > rect.top;
        public readonly bool IntersectsWithInclusive(SKRect rect) => left <= rect.right && right >= rect.left && top <= rect.bottom && bottom >= rect.top;
        public void Offset(SKPoint pos) => Offset(pos.X, pos.Y);
        public void Offset(float x, float y) { left += x; top += y; right += x; bottom += y; }
        public readonly SKRectI Round() => SKRectI.Round(this);
        public override readonly string ToString() => "{Left=" + left + ",Top=" + top + ",Width=" + Width + ",Height=" + Height + "}";
        public readonly bool Equals(SKRect obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKRect r && this == r;
        public static bool operator ==(SKRect left, SKRect right) => left.left == right.left && left.top == right.top && left.right == right.right && left.bottom == right.bottom;
        public static bool operator !=(SKRect left, SKRect right) => !(left == right);
        public override readonly int GetHashCode() => left.GetHashCode() ^ top.GetHashCode() * 3 ^ right.GetHashCode() * 7 ^ bottom.GetHashCode() * 11;
    }

    public struct SKRectI : IEquatable<SKRectI>
    {
        public static readonly SKRectI Empty = default;
        int left, top, right, bottom;
        public SKRectI(int left, int top, int right, int bottom) { this.left = left; this.top = top; this.right = right; this.bottom = bottom; }
        public int Left { readonly get => left; set => left = value; }
        public int Top { readonly get => top; set => top = value; }
        public int Right { readonly get => right; set => right = value; }
        public int Bottom { readonly get => bottom; set => bottom = value; }
        public readonly int MidX => left + Width / 2;
        public readonly int MidY => top + Height / 2;
        public readonly int Width => right - left;
        public readonly int Height => bottom - top;
        public readonly bool IsEmpty => this == Empty;
        public SKSizeI Size { readonly get => new SKSizeI(Width, Height); set { right = left + value.Width; bottom = top + value.Height; } }
        public SKPointI Location { readonly get => new SKPointI(left, top); set => this = Create(value, Size); }
        public readonly SKRectI Standardized => new SKRectI(Math.Min(left, right), Math.Min(top, bottom), Math.Max(left, right), Math.Max(top, bottom));
        public static SKRectI Create(SKSizeI size) => Create(0, 0, size.Width, size.Height);
        public static SKRectI Create(SKPointI location, SKSizeI size) => Create(location.X, location.Y, size.Width, size.Height);
        public static SKRectI Create(int width, int height) => new SKRectI(0, 0, width, height);
        public static SKRectI Create(int x, int y, int width, int height) => new SKRectI(x, y, x + width, y + height);
        public static SKRectI Ceiling(SKRect value) => new SKRectI((int)Math.Ceiling(value.Left), (int)Math.Ceiling(value.Top), (int)Math.Ceiling(value.Right), (int)Math.Ceiling(value.Bottom));
        public static SKRectI Round(SKRect value) => new SKRectI((int)Math.Round(value.Left), (int)Math.Round(value.Top), (int)Math.Round(value.Right), (int)Math.Round(value.Bottom));
        public static SKRectI Floor(SKRect value) => new SKRectI((int)Math.Floor(value.Left), (int)Math.Floor(value.Top), (int)Math.Floor(value.Right), (int)Math.Floor(value.Bottom));
        public static SKRectI Truncate(SKRect value) => new SKRectI((int)value.Left, (int)value.Top, (int)value.Right, (int)value.Bottom);
        public static SKRectI Intersect(SKRectI a, SKRectI b) => a.IntersectsWithInclusive(b) ? new SKRectI(Math.Max(a.left, b.left), Math.Max(a.top, b.top), Math.Min(a.right, b.right), Math.Min(a.bottom, b.bottom)) : Empty;
        public void Intersect(SKRectI rect) => this = Intersect(this, rect);
        public static SKRectI Union(SKRectI a, SKRectI b) => new SKRectI(Math.Min(a.left, b.left), Math.Min(a.top, b.top), Math.Max(a.right, b.right), Math.Max(a.bottom, b.bottom));
        public void Union(SKRectI rect) => this = Union(this, rect);
        public readonly bool Contains(int x, int y) => x >= left && x < right && y >= top && y < bottom;
        public readonly bool Contains(SKPointI pt) => Contains(pt.X, pt.Y);
        public readonly bool Contains(SKRectI rect) => left <= rect.left && right >= rect.right && top <= rect.top && bottom >= rect.bottom;
        public readonly bool IntersectsWith(SKRectI rect) => left < rect.right && right > rect.left && top < rect.bottom && bottom > rect.top;
        public readonly bool IntersectsWithInclusive(SKRectI rect) => left <= rect.right && right >= rect.left && top <= rect.bottom && bottom >= rect.top;
        public void Inflate(int width, int height) { left -= width; top -= height; right += width; bottom += height; }
        public void Inflate(SKSizeI size) => Inflate(size.Width, size.Height);
        public static SKRectI Inflate(SKRectI rect, int x, int y) { SKRectI r = rect; r.Inflate(x, y); return r; }
        public void Offset(int x, int y) { left += x; top += y; right += x; bottom += y; }
        public void Offset(SKPointI pos) => Offset(pos.X, pos.Y);
        public override readonly string ToString() => "{Left=" + left + ",Top=" + top + ",Width=" + Width + ",Height=" + Height + "}";
        public readonly bool Equals(SKRectI obj) => this == obj;
        public override readonly bool Equals(object obj) => obj is SKRectI r && this == r;
        public static bool operator ==(SKRectI left, SKRectI right) => left.left == right.left && left.top == right.top && left.right == right.right && left.bottom == right.bottom;
        public static bool operator !=(SKRectI left, SKRectI right) => !(left == right);
        public override readonly int GetHashCode() => left ^ top * 3 ^ right * 7 ^ bottom * 11;
    }

    /// <summary>A 3x3 matrix, column-vector convention:
    /// x' = ScaleX*x + SkewX*y + TransX, y' = SkewY*x + ScaleY*y + TransY.</summary>
    public struct SKMatrix : IEquatable<SKMatrix>
    {
        public static readonly SKMatrix Empty = default;
        public static readonly SKMatrix Identity = new SKMatrix(1, 0, 0, 0, 1, 0, 0, 0, 1);

        float scaleX, skewX, transX, skewY, scaleY, transY, persp0, persp1, persp2;

        public SKMatrix(float[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (values.Length != 9) throw new ArgumentException("The matrix array must have a length of 9.", nameof(values));
            scaleX = values[0]; skewX = values[1]; transX = values[2];
            skewY = values[3]; scaleY = values[4]; transY = values[5];
            persp0 = values[6]; persp1 = values[7]; persp2 = values[8];
        }

        public SKMatrix(float scaleX, float skewX, float transX, float skewY, float scaleY, float transY, float persp0, float persp1, float persp2)
        {
            this.scaleX = scaleX; this.skewX = skewX; this.transX = transX;
            this.skewY = skewY; this.scaleY = scaleY; this.transY = transY;
            this.persp0 = persp0; this.persp1 = persp1; this.persp2 = persp2;
        }

        public float ScaleX { readonly get => scaleX; set => scaleX = value; }
        public float SkewX { readonly get => skewX; set => skewX = value; }
        public float TransX { readonly get => transX; set => transX = value; }
        public float SkewY { readonly get => skewY; set => skewY = value; }
        public float ScaleY { readonly get => scaleY; set => scaleY = value; }
        public float TransY { readonly get => transY; set => transY = value; }
        public float Persp0 { readonly get => persp0; set => persp0 = value; }
        public float Persp1 { readonly get => persp1; set => persp1 = value; }
        public float Persp2 { readonly get => persp2; set => persp2 = value; }

        public readonly bool IsIdentity => this == Identity;
        public readonly bool IsInvertible => Det() != 0;

        public float[] Values
        {
            readonly get => new float[] { scaleX, skewX, transX, skewY, scaleY, transY, persp0, persp1, persp2 };
            set => this = new SKMatrix(value);
        }

        public readonly void GetValues(float[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            float[] v = Values;
            Array.Copy(v, values, 9);
        }

        readonly float Det() => scaleX * scaleY - skewX * skewY;

        public static SKMatrix CreateIdentity() => Identity;
        public static SKMatrix CreateTranslation(float x, float y) => new SKMatrix(1, 0, x, 0, 1, y, 0, 0, 1);
        public static SKMatrix CreateScale(float x, float y) => new SKMatrix(x, 0, 0, 0, y, 0, 0, 0, 1);
        public static SKMatrix CreateScale(float x, float y, float pivotX, float pivotY) => new SKMatrix(x, 0, pivotX - x * pivotX, 0, y, pivotY - y * pivotY, 0, 0, 1);
        public static SKMatrix CreateRotation(float radians)
        {
            float s = (float)Math.Sin(radians), c = (float)Math.Cos(radians);
            return new SKMatrix(c, -s, 0, s, c, 0, 0, 0, 1);
        }
        public static SKMatrix CreateRotation(float radians, float pivotX, float pivotY)
        {
            float s = (float)Math.Sin(radians), c = (float)Math.Cos(radians);
            return new SKMatrix(c, -s, s * pivotY + (1 - c) * pivotX, s, c, -s * pivotX + (1 - c) * pivotY, 0, 0, 1);
        }
        public static SKMatrix CreateRotationDegrees(float degrees) => CreateRotation(degrees * (float)Math.PI / 180f);
        public static SKMatrix CreateRotationDegrees(float degrees, float pivotX, float pivotY) => CreateRotation(degrees * (float)Math.PI / 180f, pivotX, pivotY);
        public static SKMatrix CreateSkew(float x, float y) => new SKMatrix(1, x, 0, y, 1, 0, 0, 0, 1);
        public static SKMatrix CreateScaleTranslation(float sx, float sy, float tx, float ty) => new SKMatrix(sx, 0, tx, 0, sy, ty, 0, 0, 1);

        /// <summary>first * second: <paramref name="second"/> is applied first.</summary>
        public static void Concat(ref SKMatrix target, SKMatrix first, SKMatrix second) => target = Concat(first, second);
        public static void Concat(ref SKMatrix target, ref SKMatrix first, ref SKMatrix second) => target = Concat(first, second);
        public static void PreConcat(ref SKMatrix target, SKMatrix matrix) => target = Concat(target, matrix);
        public static void PostConcat(ref SKMatrix target, SKMatrix matrix) => target = Concat(matrix, target);
        public static SKMatrix Concat(SKMatrix first, SKMatrix second) => new SKMatrix(
            first.scaleX * second.scaleX + first.skewX * second.skewY,
            first.scaleX * second.skewX + first.skewX * second.scaleY,
            first.scaleX * second.transX + first.skewX * second.transY + first.transX,
            first.skewY * second.scaleX + first.scaleY * second.skewY,
            first.skewY * second.skewX + first.scaleY * second.scaleY,
            first.skewY * second.transX + first.scaleY * second.transY + first.transY,
            0, 0, 1);

        public readonly SKMatrix PreConcat(SKMatrix matrix) => Concat(this, matrix);
        public readonly SKMatrix PostConcat(SKMatrix matrix) => Concat(matrix, this);

        public readonly bool TryInvert(out SKMatrix inverse)
        {
            float d = Det();
            if (d == 0) { inverse = Empty; return false; }
            float a = scaleY / d, b = -skewX / d, c = -skewY / d, e = scaleX / d;
            inverse = new SKMatrix(a, b, -(a * transX + b * transY), c, e, -(c * transX + e * transY), 0, 0, 1);
            return true;
        }
        public readonly SKMatrix Invert() => TryInvert(out SKMatrix i) ? i : Empty;

        public readonly SKPoint MapPoint(SKPoint point) => MapPoint(point.X, point.Y);
        public readonly SKPoint MapPoint(float x, float y) => new SKPoint(scaleX * x + skewX * y + transX, skewY * x + scaleY * y + transY);
        public readonly SKPoint[] MapPoints(SKPoint[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            SKPoint[] r = new SKPoint[points.Length];
            for (int i = 0; i < r.Length; i++) r[i] = MapPoint(points[i]);
            return r;
        }
        public readonly void MapPoints(SKPoint[] result, SKPoint[] points)
        {
            for (int i = 0; i < points.Length && i < result.Length; i++) result[i] = MapPoint(points[i]);
        }
        public readonly SKPoint MapVector(SKPoint vector) => MapVector(vector.X, vector.Y);
        public readonly SKPoint MapVector(float x, float y) => new SKPoint(scaleX * x + skewX * y, skewY * x + scaleY * y);
        public readonly SKPoint[] MapVectors(SKPoint[] vectors)
        {
            SKPoint[] r = new SKPoint[vectors.Length];
            for (int i = 0; i < r.Length; i++) r[i] = MapVector(vectors[i]);
            return r;
        }
        public readonly SKRect MapRect(SKRect source)
        {
            SKPoint a = MapPoint(source.Left, source.Top), b = MapPoint(source.Right, source.Top), c = MapPoint(source.Left, source.Bottom), d = MapPoint(source.Right, source.Bottom);
            return new SKRect(Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)), Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)),
                Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)), Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
        }
        public readonly float MapRadius(float radius)
        {
            SKPoint a = MapVector(radius, 0), b = MapVector(0, radius);
            return (float)Math.Sqrt(a.Length * b.Length);
        }

        /// <summary>The engine's GDI+-order elements.</summary>
        internal readonly float[] ToXf() => new float[] { scaleX, skewY, skewX, scaleY, transX, transY };

        public readonly bool Equals(SKMatrix obj) => scaleX == obj.scaleX && skewX == obj.skewX && transX == obj.transX && skewY == obj.skewY && scaleY == obj.scaleY && transY == obj.transY && persp0 == obj.persp0 && persp1 == obj.persp1 && persp2 == obj.persp2;
        public override readonly bool Equals(object obj) => obj is SKMatrix m && Equals(m);
        public static bool operator ==(SKMatrix left, SKMatrix right) => left.Equals(right);
        public static bool operator !=(SKMatrix left, SKMatrix right) => !left.Equals(right);
        public override readonly int GetHashCode() => scaleX.GetHashCode() ^ skewX.GetHashCode() * 3 ^ transX.GetHashCode() * 7 ^ skewY.GetHashCode() * 11 ^ scaleY.GetHashCode() * 13 ^ transY.GetHashCode() * 17;
    }

    public struct SKImageInfo : IEquatable<SKImageInfo>
    {
        public static readonly SKImageInfo Empty = default;
        public static readonly SKColorType PlatformColorType = SKColorType.Bgra8888;
        public static readonly int PlatformColorAlphaShift = 24;
        public static readonly int PlatformColorRedShift = 16;
        public static readonly int PlatformColorGreenShift = 8;
        public static readonly int PlatformColorBlueShift = 0;

        public SKImageInfo(int width, int height) : this(width, height, PlatformColorType, SKAlphaType.Premul) { }
        public SKImageInfo(int width, int height, SKColorType colorType) : this(width, height, colorType, SKAlphaType.Premul) { }
        public SKImageInfo(int width, int height, SKColorType colorType, SKAlphaType alphaType)
        {
            Width = width; Height = height; ColorType = colorType; AlphaType = alphaType;
        }

        public int Width { get; set; }
        public int Height { get; set; }
        public SKColorType ColorType { get; set; }
        public SKAlphaType AlphaType { get; set; }
        public readonly int BytesPerPixel
        {
            get
            {
                switch (ColorType)
                {
                    case SKColorType.Unknown: return 0;
                    case SKColorType.Alpha8: case SKColorType.Gray8: return 1;
                    case SKColorType.Rgb565: case SKColorType.Argb4444: return 2;
                    case SKColorType.RgbaF16: case SKColorType.RgbaF16Clamped: return 8;
                    case SKColorType.RgbaF32: return 16;
                    default: return 4;
                }
            }
        }
        public readonly int BitShiftPerPixel => BytesPerPixel switch { 1 => 0, 2 => 1, 4 => 2, 8 => 3, 16 => 4, _ => 0 };
        public readonly int BitsPerPixel => BytesPerPixel * 8;
        public readonly int BytesSize => Width * Height * BytesPerPixel;
        public readonly long BytesSize64 => (long)Width * Height * BytesPerPixel;
        public readonly int RowBytes => Width * BytesPerPixel;
        public readonly long RowBytes64 => (long)Width * BytesPerPixel;
        public readonly bool IsEmpty => Width <= 0 || Height <= 0;
        public readonly bool IsOpaque => AlphaType == SKAlphaType.Opaque;
        public readonly SKSizeI Size => new SKSizeI(Width, Height);
        public readonly SKRectI Rect => SKRectI.Create(Width, Height);

        public readonly SKImageInfo WithSize(SKSizeI size) => WithSize(size.Width, size.Height);
        public readonly SKImageInfo WithSize(int width, int height) => new SKImageInfo(width, height, ColorType, AlphaType);
        public readonly SKImageInfo WithColorType(SKColorType newColorType) => new SKImageInfo(Width, Height, newColorType, AlphaType);
        public readonly SKImageInfo WithAlphaType(SKAlphaType newAlphaType) => new SKImageInfo(Width, Height, ColorType, newAlphaType);

        public readonly bool Equals(SKImageInfo obj) => obj.Width == Width && obj.Height == Height && obj.ColorType == ColorType && obj.AlphaType == AlphaType;
        public override readonly bool Equals(object obj) => obj is SKImageInfo i && Equals(i);
        public static bool operator ==(SKImageInfo left, SKImageInfo right) => left.Equals(right);
        public static bool operator !=(SKImageInfo left, SKImageInfo right) => !left.Equals(right);
        public override readonly int GetHashCode() => Width * 397 ^ Height ^ (int)ColorType * 31 ^ (int)AlphaType * 7;
    }

    public struct SKFontMetrics : IEquatable<SKFontMetrics>
    {
        internal float top, ascent, descent, bottom, leading, avgCharWidth, maxCharWidth, xMin, xMax, xHeight, capHeight;
        internal float? underlineThickness, underlinePosition, strikeoutThickness, strikeoutPosition;

        public readonly float Top => top;
        public readonly float Ascent => ascent;
        public readonly float Descent => descent;
        public readonly float Bottom => bottom;
        public readonly float Leading => leading;
        public readonly float AverageCharacterWidth => avgCharWidth;
        public readonly float MaxCharacterWidth => maxCharWidth;
        public readonly float XMin => xMin;
        public readonly float XMax => xMax;
        public readonly float XHeight => xHeight;
        public readonly float CapHeight => capHeight;
        public readonly float? UnderlineThickness => underlineThickness;
        public readonly float? UnderlinePosition => underlinePosition;
        public readonly float? StrikeoutThickness => strikeoutThickness;
        public readonly float? StrikeoutPosition => strikeoutPosition;

        public readonly bool Equals(SKFontMetrics obj) => obj.ascent == ascent && obj.descent == descent && obj.leading == leading && obj.top == top && obj.bottom == bottom;
        public override readonly bool Equals(object obj) => obj is SKFontMetrics m && Equals(m);
        public static bool operator ==(SKFontMetrics left, SKFontMetrics right) => left.Equals(right);
        public static bool operator !=(SKFontMetrics left, SKFontMetrics right) => !left.Equals(right);
        public override readonly int GetHashCode() => ascent.GetHashCode() ^ descent.GetHashCode() * 3 ^ leading.GetHashCode() * 7;
    }

    public readonly struct SKCubicResampler : IEquatable<SKCubicResampler>
    {
        public static readonly SKCubicResampler Mitchell = new SKCubicResampler(1f / 3f, 1f / 3f);
        public static readonly SKCubicResampler CatmullRom = new SKCubicResampler(0f, 0.5f);
        public SKCubicResampler(float b, float c) { B = b; C = c; }
        public float B { get; }
        public float C { get; }
        public bool Equals(SKCubicResampler obj) => obj.B == B && obj.C == C;
        public override bool Equals(object obj) => obj is SKCubicResampler r && Equals(r);
        public override int GetHashCode() => B.GetHashCode() ^ C.GetHashCode();
        public static bool operator ==(SKCubicResampler left, SKCubicResampler right) => left.Equals(right);
        public static bool operator !=(SKCubicResampler left, SKCubicResampler right) => !left.Equals(right);
    }

    public readonly struct SKSamplingOptions : IEquatable<SKSamplingOptions>
    {
        public static readonly SKSamplingOptions Default = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);

        public SKSamplingOptions(SKFilterMode filter, SKMipmapMode mipmap) { Filter = filter; Mipmap = mipmap; UseCubic = false; Cubic = default; MaxAniso = 0; }
        public SKSamplingOptions(SKFilterMode filter) : this(filter, SKMipmapMode.None) { }
        public SKSamplingOptions(SKCubicResampler resampler) { Filter = SKFilterMode.Linear; Mipmap = SKMipmapMode.None; UseCubic = true; Cubic = resampler; MaxAniso = 0; }
        public SKSamplingOptions(int maxAniso) { Filter = SKFilterMode.Linear; Mipmap = SKMipmapMode.Linear; UseCubic = false; Cubic = default; MaxAniso = maxAniso; }

        public bool UseCubic { get; }
        public SKFilterMode Filter { get; }
        public SKMipmapMode Mipmap { get; }
        public SKCubicResampler Cubic { get; }
        public int MaxAniso { get; }
        public bool IsAniso => MaxAniso > 0;

        internal int Quality => UseCubic ? 2 : Filter == SKFilterMode.Linear ? 1 : 0;

        public bool Equals(SKSamplingOptions obj) => obj.Filter == Filter && obj.Mipmap == Mipmap && obj.UseCubic == UseCubic && obj.MaxAniso == MaxAniso;
        public override bool Equals(object obj) => obj is SKSamplingOptions s && Equals(s);
        public override int GetHashCode() => (int)Filter ^ (int)Mipmap * 3 ^ (UseCubic ? 7 : 0);
        public static bool operator ==(SKSamplingOptions left, SKSamplingOptions right) => left.Equals(right);
        public static bool operator !=(SKSamplingOptions left, SKSamplingOptions right) => !left.Equals(right);
    }
}
