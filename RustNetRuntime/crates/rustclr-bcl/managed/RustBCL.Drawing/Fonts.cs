using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace System.Drawing
{
    public sealed class FontFamily : MarshalByRefObject, IDisposable
    {
        public FontFamily(string name)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Parameter is not valid.");
            Name = name;
        }
        public FontFamily(GenericFontFamilies genericFamily)
        {
            Name = genericFamily == GenericFontFamilies.Serif ? "Times New Roman" : genericFamily == GenericFontFamilies.Monospace ? "Courier New" : "Microsoft Sans Serif";
        }
        public FontFamily(string name, FontCollection fontCollection) : this(name) { }

        public string Name { get; }
        public static FontFamily GenericSansSerif => new FontFamily(GenericFontFamilies.SansSerif);
        public static FontFamily GenericSerif => new FontFamily(GenericFontFamilies.Serif);
        public static FontFamily GenericMonospace => new FontFamily(GenericFontFamilies.Monospace);
        public static FontFamily[] Families => new[] { GenericSansSerif, GenericSerif, GenericMonospace };

        public bool IsStyleAvailable(FontStyle style) => true;

        float[] Metrics(FontStyle style) => CanvasPal.FontMetrics(CanvasPal.Font(Name, (int)style & 3));
        public int GetEmHeight(FontStyle style) => 2048;
        public int GetCellAscent(FontStyle style) => (int)Math.Round(Metrics(style)[0] * 2048);
        public int GetCellDescent(FontStyle style) => (int)Math.Round(Metrics(style)[1] * 2048);
        public int GetLineSpacing(FontStyle style)
        {
            float[] m = Metrics(style);
            return (int)Math.Round((m[0] + m[1] + m[2]) * 2048);
        }
        public string GetName(int language) => Name;
        public void Dispose() { }
        public override bool Equals(object obj) => obj is FontFamily f && string.Equals(f.Name, Name, StringComparison.OrdinalIgnoreCase);
        public override int GetHashCode() => Name.ToLowerInvariant().GetHashCode();
        public override string ToString() => "[FontFamily: Name=" + Name + "]";
    }

    public sealed class Font : MarshalByRefObject, ICloneable, IDisposable
    {
        int id = int.MinValue;

        public Font(Font prototype, FontStyle newStyle) : this(prototype.FontFamily, prototype.Size, newStyle, prototype.Unit) { }
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit) : this(family, emSize, style, unit, 1, false) { }
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet) : this(family, emSize, style, unit, gdiCharSet, false) { }
        public Font(FontFamily family, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont)
        {
            FontFamily = family ?? throw new ArgumentNullException(nameof(family));
            if (float.IsNaN(emSize) || float.IsInfinity(emSize) || emSize <= 0) throw new ArgumentException("Value of '" + emSize + "' is not valid for 'emSize'. 'emSize' should be greater than 0 and less than or equal to System.Single.MaxValue.", nameof(emSize));
            Size = emSize; Style = style; Unit = unit; GdiCharSet = gdiCharSet; GdiVerticalFont = gdiVerticalFont;
            if (unit == GraphicsUnit.Display) throw new ArgumentException("Parameter is not valid.");
        }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet) : this(new FontFamily(Fallback(familyName)), emSize, style, unit, gdiCharSet, false) { OriginalFontName = familyName; }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit, byte gdiCharSet, bool gdiVerticalFont) : this(new FontFamily(Fallback(familyName)), emSize, style, unit, gdiCharSet, gdiVerticalFont) { OriginalFontName = familyName; }
        public Font(FontFamily family, float emSize, FontStyle style) : this(family, emSize, style, GraphicsUnit.Point) { }
        public Font(FontFamily family, float emSize, GraphicsUnit unit) : this(family, emSize, FontStyle.Regular, unit) { }
        public Font(FontFamily family, float emSize) : this(family, emSize, FontStyle.Regular, GraphicsUnit.Point) { }
        public Font(string familyName, float emSize, FontStyle style, GraphicsUnit unit) : this(new FontFamily(Fallback(familyName)), emSize, style, unit) { OriginalFontName = familyName; }
        public Font(string familyName, float emSize, FontStyle style) : this(familyName, emSize, style, GraphicsUnit.Point) { }
        public Font(string familyName, float emSize, GraphicsUnit unit) : this(familyName, emSize, FontStyle.Regular, unit) { }
        public Font(string familyName, float emSize) : this(familyName, emSize, FontStyle.Regular, GraphicsUnit.Point) { }

        static string Fallback(string name) => string.IsNullOrEmpty(name) ? "Microsoft Sans Serif" : name;

        public FontFamily FontFamily { get; }
        public string Name => FontFamily.Name;
        public float Size { get; }
        public FontStyle Style { get; }
        public GraphicsUnit Unit { get; }
        public byte GdiCharSet { get; }
        public bool GdiVerticalFont { get; }
        public string OriginalFontName { get; private set; }
        public string SystemFontName { get; internal set; } = "";
        public bool IsSystemFont => !string.IsNullOrEmpty(SystemFontName);
        public bool Bold => (Style & FontStyle.Bold) != 0;
        public bool Italic => (Style & FontStyle.Italic) != 0;
        public bool Underline => (Style & FontStyle.Underline) != 0;
        public bool Strikeout => (Style & FontStyle.Strikeout) != 0;
        public float SizeInPoints => Unit == GraphicsUnit.Point ? Size : Pixels * 72f / 96f;

        /// <summary>The em size in pixels at 96 dpi.</summary>
        internal float Pixels
        {
            get
            {
                switch (Unit)
                {
                    case GraphicsUnit.Point: return Size * 96f / 72f;
                    case GraphicsUnit.Inch: return Size * 96f;
                    case GraphicsUnit.Document: return Size * 96f / 300f;
                    case GraphicsUnit.Millimeter: return Size * 96f / 25.4f;
                    default: return Size;
                }
            }
        }

        internal int Id
        {
            get
            {
                if (id == int.MinValue) id = CanvasPal.Font(Name, (int)Style & 3);
                return id;
            }
        }

        internal float LineSpacingPixels
        {
            get
            {
                float[] m = CanvasPal.FontMetrics(Id);
                return (m[0] + m[1] + m[2]) * Pixels;
            }
        }

        public int Height => (int)Math.Ceiling(LineSpacingPixels);
        public float GetHeight() => LineSpacingPixels;
        public float GetHeight(float dpi) => LineSpacingPixels * dpi / 96f;
        public float GetHeight(Graphics graphics) => LineSpacingPixels;

        public object Clone() => new Font(FontFamily, Size, Style, Unit, GdiCharSet, GdiVerticalFont);
        public void Dispose() { }
        public override bool Equals(object obj) => obj is Font f && f.FontFamily.Equals(FontFamily) && f.Size == Size && f.Style == Style && f.Unit == Unit;
        public override int GetHashCode() => Name.GetHashCode() ^ Size.GetHashCode() ^ (int)Style * 31;
        public override string ToString() => "[Font: Name=" + Name + ", Size=" + Size + ", Units=" + (int)Unit + ", GdiCharSet=" + GdiCharSet + ", GdiVerticalFont=" + (GdiVerticalFont ? "True" : "False") + "]";
    }

    public static class SystemFonts
    {
        static Font Make(string name, float size, string sys) { Font f = new Font(name, size); f.SystemFontName = sys; return f; }
        public static Font DefaultFont => Make("Microsoft Sans Serif", 8.25f, "DefaultFont");
        public static Font DialogFont => Make("Tahoma", 8f, "DialogFont");
        public static Font MessageBoxFont => Make("Segoe UI", 9f, "MessageBoxFont");
        public static Font MenuFont => Make("Segoe UI", 9f, "MenuFont");
        public static Font CaptionFont => Make("Segoe UI", 9f, "CaptionFont");
        public static Font SmallCaptionFont => Make("Segoe UI", 9f, "SmallCaptionFont");
        public static Font StatusFont => Make("Segoe UI", 9f, "StatusFont");
        public static Font IconTitleFont => Make("Segoe UI", 9f, "IconTitleFont");
        public static Font GetFontByName(string systemFontName)
        {
            switch (systemFontName)
            {
                case "DefaultFont": return DefaultFont;
                case "DialogFont": return DialogFont;
                case "MessageBoxFont": return MessageBoxFont;
                case "MenuFont": return MenuFont;
                case "CaptionFont": return CaptionFont;
                case "SmallCaptionFont": return SmallCaptionFont;
                case "StatusFont": return StatusFont;
                case "IconTitleFont": return IconTitleFont;
                default: return null;
            }
        }
    }

    public sealed class StringFormat : MarshalByRefObject, ICloneable, IDisposable
    {
        bool typographic;

        public StringFormat() { }
        public StringFormat(StringFormatFlags options) { FormatFlags = options; }
        public StringFormat(StringFormatFlags options, int language) { FormatFlags = options; }
        public StringFormat(StringFormat format)
        {
            if (format == null) throw new ArgumentNullException(nameof(format));
            Alignment = format.Alignment; LineAlignment = format.LineAlignment; FormatFlags = format.FormatFlags;
            Trimming = format.Trimming; HotkeyPrefix = format.HotkeyPrefix; typographic = format.typographic;
        }

        public StringAlignment Alignment { get; set; }
        public StringAlignment LineAlignment { get; set; }
        public StringFormatFlags FormatFlags { get; set; }
        public StringTrimming Trimming { get; set; } = StringTrimming.Character;
        public HotkeyPrefix HotkeyPrefix { get; set; }
        public StringDigitSubstitute DigitSubstitutionMethod { get; private set; }
        public int DigitSubstitutionLanguage { get; private set; }

        public static StringFormat GenericDefault => new StringFormat();
        public static StringFormat GenericTypographic => new StringFormat(StringFormatFlags.FitBlackBox | StringFormatFlags.LineLimit | StringFormatFlags.NoClip) { Trimming = StringTrimming.None, typographic = true };

        public void SetTabStops(float firstTabOffset, float[] tabStops) { }
        public float[] GetTabStops(out float firstTabOffset) { firstTabOffset = 0; return new float[0]; }
        public void SetDigitSubstitution(int language, StringDigitSubstitute substitute) { DigitSubstitutionLanguage = language; DigitSubstitutionMethod = substitute; }
        internal CharacterRange[] Measurable = new CharacterRange[0];
        // GDI+ takes at most 32 ranges per format.
        public void SetMeasurableCharacterRanges(CharacterRange[] ranges)
        {
            if (ranges == null) throw new ArgumentNullException(nameof(ranges));
            if (ranges.Length > 32) throw new OverflowException("Overflow error.");
            Measurable = (CharacterRange[])ranges.Clone();
        }

        public object Clone() => new StringFormat(this);
        public void Dispose() { }
        public override string ToString() => "[StringFormat, FormatFlags=" + FormatFlags + "]";

        /// <summary>GDI+'s default padding: 1/6 em on the left and right.</summary>
        internal static float Pad(StringFormat f, float em) => f != null && f.typographic ? 0 : em / 6f;

        /// <summary>The engine's placement record for a layout box.</summary>
        // Near/Far follow the reading direction: right to left mirrors them (GDI+).
        internal static int HAlign(StringFormat f)
        {
            if (f == null) return 0;
            int a = (int)f.Alignment;
            if ((f.FormatFlags & StringFormatFlags.DirectionRightToLeft) != 0 && a != 1) a = 2 - a;
            return a;
        }

        internal static float[] Place(StringFormat f, RectangleF box, float em, int style)
        {
            bool noWrap = f != null && (f.FormatFlags & StringFormatFlags.NoWrap) != 0;
            return new float[]
            {
                box.X, box.Y, noWrap ? 0 : box.Width, box.Height,
                HAlign(f), f == null ? 0 : (int)f.LineAlignment,
                0, (style & 4) != 0 ? 1 : 0, (style & 8) != 0 ? 1 : 0, Pad(f, em),
            };
        }
    }

    public struct CharacterRange
    {
        public CharacterRange(int First, int Length) { this.First = First; this.Length = Length; }
        public int First { get; set; }
        public int Length { get; set; }
    }

    /// <summary>A region kept as its construction: a start shape and combine
    /// operations, turned into a coverage mask when it clips a Graphics.</summary>
    public sealed class Region : MarshalByRefObject, IDisposable
    {
        internal struct Op
        {
            internal CombineMode Mode;
            internal float[] Path;   // null = infinite
            internal bool EvenOdd;
        }

        internal List<Op> Ops = new List<Op>();

        public Region() { MakeInfinite(); }
        public Region(RectangleF rect) { Ops.Add(new Op { Mode = CombineMode.Replace, Path = RectPath(rect) }); }
        public Region(Rectangle rect) : this((RectangleF)rect) { }
        public Region(GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            Ops.Add(new Op { Mode = CombineMode.Replace, Path = path.Commands, EvenOdd = path.FillMode == FillMode.Alternate });
        }

        internal static float[] RectPath(RectangleF r) => new float[] { 7, r.X, r.Y, r.Width, r.Height };

        public Region Clone() { Region r = new Region(); r.Ops = new List<Op>(Ops); return r; }
        public void Dispose() { }
        public void MakeInfinite() { Ops.Clear(); Ops.Add(new Op { Mode = CombineMode.Replace, Path = null }); }
        public void MakeEmpty() { Ops.Clear(); Ops.Add(new Op { Mode = CombineMode.Replace, Path = new float[0] }); }

        void Add(CombineMode m, float[] path, bool eo) => Ops.Add(new Op { Mode = m, Path = path, EvenOdd = eo });
        void Add(CombineMode m, Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            // Simple case: the other region is one shape.
            if (region.Ops.Count == 1) { Op o = region.Ops[0]; Add(m, o.Path, o.EvenOdd); return; }
            // A union of shapes (what MeasureCharacterRanges returns) unioned in:
            // each shape joins exactly, no bounding box.
            if (m == CombineMode.Union && region.Ops[0].Mode == CombineMode.Replace && region.Ops[0].Path != null)
            {
                bool unions = true;
                for (int k = 1; k < region.Ops.Count; k++) unions &= region.Ops[k].Mode == CombineMode.Union && region.Ops[k].Path != null;
                if (unions)
                {
                    foreach (Op o in region.Ops) if (o.Path.Length > 0) Add(CombineMode.Union, o.Path, o.EvenOdd);
                    return;
                }
            }
            // General case: flatten through a mask-free approximation (bounds).
            RectangleF b = region.Bounds();
            Add(m, RectPath(b), false);
        }

        public void Intersect(RectangleF rect) => Add(CombineMode.Intersect, RectPath(rect), false);
        public void Intersect(Rectangle rect) => Intersect((RectangleF)rect);
        public void Intersect(GraphicsPath path) => Add(CombineMode.Intersect, path.Commands, path.FillMode == FillMode.Alternate);
        public void Intersect(Region region) => Add(CombineMode.Intersect, region);
        public void Union(RectangleF rect) => Add(CombineMode.Union, RectPath(rect), false);
        public void Union(Rectangle rect) => Union((RectangleF)rect);
        public void Union(GraphicsPath path) => Add(CombineMode.Union, path.Commands, path.FillMode == FillMode.Alternate);
        public void Union(Region region) => Add(CombineMode.Union, region);
        public void Xor(RectangleF rect) => Add(CombineMode.Xor, RectPath(rect), false);
        public void Xor(Rectangle rect) => Xor((RectangleF)rect);
        public void Xor(GraphicsPath path) => Add(CombineMode.Xor, path.Commands, path.FillMode == FillMode.Alternate);
        public void Xor(Region region) => Add(CombineMode.Xor, region);
        public void Exclude(RectangleF rect) => Add(CombineMode.Exclude, RectPath(rect), false);
        public void Exclude(Rectangle rect) => Exclude((RectangleF)rect);
        public void Exclude(GraphicsPath path) => Add(CombineMode.Exclude, path.Commands, path.FillMode == FillMode.Alternate);
        public void Exclude(Region region) => Add(CombineMode.Exclude, region);
        public void Complement(RectangleF rect) => Add(CombineMode.Complement, RectPath(rect), false);
        public void Complement(Rectangle rect) => Complement((RectangleF)rect);
        public void Complement(GraphicsPath path) => Add(CombineMode.Complement, path.Commands, path.FillMode == FillMode.Alternate);
        public void Complement(Region region) => Add(CombineMode.Complement, region);

        public void Translate(float dx, float dy) => Transform(new Matrix(1, 0, 0, 1, dx, dy));
        public void Translate(int dx, int dy) => Translate((float)dx, dy);
        public void Transform(Matrix matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            for (int i = 0; i < Ops.Count; i++)
            {
                Op o = Ops[i];
                if (o.Path != null && o.Path.Length > 0) o.Path = CanvasPal.PathTransform(o.Path, matrix.ToArray());
                Ops[i] = o;
            }
        }

        internal bool Infinite => Ops.Count == 1 && Ops[0].Path == null;

        public bool IsInfinite(Graphics g) => Infinite;
        public bool IsEmpty(Graphics g) => Ops.Count == 1 && Ops[0].Path != null && Ops[0].Path.Length == 0;

        public bool IsVisible(float x, float y)
        {
            bool inside = false;
            foreach (Op o in Ops)
            {
                bool p = o.Path == null || (o.Path.Length > 0 && CanvasPal.PathContains(o.Path, x, y, o.EvenOdd));
                switch (o.Mode)
                {
                    case CombineMode.Replace: inside = p; break;
                    case CombineMode.Intersect: inside = inside && p; break;
                    case CombineMode.Union: inside = inside || p; break;
                    case CombineMode.Xor: inside = inside != p; break;
                    case CombineMode.Exclude: inside = inside && !p; break;
                    case CombineMode.Complement: inside = !inside && p; break;
                }
            }
            return inside;
        }
        public bool IsVisible(PointF point) => IsVisible(point.X, point.Y);
        public bool IsVisible(float x, float y, Graphics g) => IsVisible(x, y);
        public bool IsVisible(PointF point, Graphics g) => IsVisible(point.X, point.Y);
        public bool IsVisible(int x, int y, Graphics g) => IsVisible((float)x, y);
        public bool IsVisible(Point point) => IsVisible((float)point.X, point.Y);
        public bool IsVisible(Point point, Graphics g) => IsVisible((float)point.X, point.Y);
        public bool IsVisible(RectangleF rect) => IsVisible(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        public bool IsVisible(Rectangle rect) => IsVisible((RectangleF)rect);
        public bool IsVisible(RectangleF rect, Graphics g) => IsVisible(rect);
        public bool IsVisible(Rectangle rect, Graphics g) => IsVisible((RectangleF)rect);

        internal RectangleF Bounds()
        {
            if (Infinite) return new RectangleF(-4194304, -4194304, 8388608, 8388608);
            RectangleF acc = RectangleF.Empty;
            bool first = true;
            foreach (Op o in Ops)
            {
                RectangleF b = o.Path == null ? new RectangleF(-4194304, -4194304, 8388608, 8388608) : Box(o.Path);
                if (o.Mode == CombineMode.Replace || first) { acc = b; first = false; }
                else if (o.Mode == CombineMode.Intersect) acc = RectangleF.Intersect(acc, b);
                else if (o.Mode == CombineMode.Union || o.Mode == CombineMode.Xor) acc = Join(acc, b);
                else if (o.Mode == CombineMode.Complement) acc = b;
            }
            return acc;
        }

        // An empty side adds nothing (RectangleF.Union would stretch to 0,0).
        static RectangleF Join(RectangleF a, RectangleF b)
        {
            if (a.Width <= 0 || a.Height <= 0) return b;
            if (b.Width <= 0 || b.Height <= 0) return a;
            return RectangleF.Union(a, b);
        }

        static RectangleF Box(float[] p)
        {
            if (p.Length == 0) return RectangleF.Empty;
            float[] b = CanvasPal.PathBounds(p);
            return new RectangleF(b[0], b[1], b[2], b[3]);
        }

        public RectangleF GetBounds(Graphics g) => Bounds();

        /// <summary>The region as a coverage mask over a w x h target.</summary>
        internal byte[] Mask(int w, int h, float[] xf, bool aa)
        {
            if (Infinite) return null;
            byte[] m = null;
            foreach (Op o in Ops)
            {
                float[] path = o.Path ?? new float[] { 7, -4194304, -4194304, 8388608, 8388608 };
                m = CanvasPal.Mask(w, h, o.Mode == CombineMode.Replace ? null : m, path, o.EvenOdd, o.Path == null ? null : xf, aa, (int)o.Mode);
            }
            return m;
        }

        public bool Equals(Region region, Graphics g) => region != null && region.Bounds() == Bounds();
        public override string ToString() => "Region";
    }
}

namespace System.Drawing.Text
{
    public abstract class FontCollection : IDisposable
    {
        internal FontCollection() { }
        // A private collection lists only what was added to it.
        internal List<FontFamily> added;
        public FontFamily[] Families => added != null ? added.ToArray() : FontFamily.Families;
        public void Dispose() { }
    }

    public sealed class InstalledFontCollection : FontCollection
    {
        public InstalledFontCollection() { }
    }

    public sealed class PrivateFontCollection : FontCollection
    {
        public PrivateFontCollection() { added = new List<FontFamily>(); }
        public void AddFontFile(string filename)
        {
            if (!System.IO.File.Exists(filename)) throw new System.IO.FileNotFoundException("File not found.", filename);
            Add(System.IO.File.ReadAllBytes(filename), System.IO.Path.GetFileNameWithoutExtension(filename));
        }

        public void AddMemoryFont(IntPtr memory, int length)
        {
            byte[] data = new byte[length];
            System.Runtime.InteropServices.Marshal.Copy(memory, data, 0, length);
            Add(data, "Memory font");
        }

        // The file's own family name (from its `name` table), registered so a
        // `new Font(thatName, ...)` finds these bytes.
        void Add(byte[] data, string fallback)
        {
            int probe = CanvasPal.FontData(data, fallback, 0);
            if (probe < 0) throw new System.IO.FileNotFoundException("Not a font file.", fallback);
            string family = CanvasPal.FontFamily(probe) ?? fallback;
            if (!string.Equals(family, fallback, StringComparison.OrdinalIgnoreCase)) CanvasPal.FontData(data, family, 0);
            foreach (FontFamily f in added) if (string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase)) return;
            added.Add(new FontFamily(family));
        }
    }
}
