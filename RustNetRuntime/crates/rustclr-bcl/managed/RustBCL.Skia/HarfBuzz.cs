using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;

// HarfBuzzSharp under its real names, in the same assembly as SkiaSharp (the
// loader claims the name "HarfBuzzSharp" for it, so the package's DLL and its
// native libHarfBuzzSharp are not loaded). Shaping is simple: the cmap gives
// each code point a glyph, hmtx its advance, the `kern` table pair kerning;
// default-ignorable code points become zero-width spaces. That is right for
// Latin, Greek, Cyrillic and the like; scripts that need GSUB/GPOS (Arabic
// joining, Indic reordering, mark positioning) are not shaped
// (docs/limitations.md).

namespace HarfBuzzSharp
{
    public abstract class NativeObject : IDisposable
    {
        internal NativeObject() { }
        public virtual IntPtr Handle { get => IntPtr.Zero; protected set { } }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { DisposeHandler(); }
        protected virtual void DisposeHandler() { }
    }

    public delegate Blob GetTableDelegate(Face face, Tag tag);
    public delegate void ReleaseDelegate();

    public enum MemoryMode { Duplicate = 0, ReadOnly = 1, Writeable = 2, ReadOnlyMayMakeWriteable = 3 }
    public enum Direction { Invalid = 0, LeftToRight = 4, RightToLeft = 5, TopToBottom = 6, BottomToTop = 7 }
    public enum ClusterLevel { MonotoneGraphemes = 0, MonotoneCharacters = 1, Characters = 2, Default = 0 }
    public enum ContentType { Invalid = 0, Unicode = 1, Glyphs = 2 }
    [Flags] public enum BufferFlags { Default = 0, BeginningOfText = 1, EndOfText = 2, PreserveDefaultIgnorables = 4, RemoveDefaultIgnorables = 8, DoNotInsertDottedCircle = 16 }

    public enum OpenTypeMetricsTag : uint
    {
        HorizontalAscender = 0x68617363, HorizontalDescender = 0x68647363, HorizontalLineGap = 0x686C6770,
        HorizontalClippingAscent = 0x68636C61, HorizontalClippingDescent = 0x68636C64,
        CapHeight = 0x63706874, XHeight = 0x78686774,
        UnderlineSize = 0x756E6473, UnderlineOffset = 0x756E646F,
        StrikeoutSize = 0x73747273, StrikeoutOffset = 0x7374726F,
    }

    public struct Tag : IEquatable<Tag>
    {
        readonly uint value;
        public Tag(uint value) { this.value = value; }
        public Tag(char c1, char c2, char c3, char c4) { value = (uint)((byte)c1 << 24 | (byte)c2 << 16 | (byte)c3 << 8 | (byte)c4); }
        public static readonly Tag None = new Tag(0u);
        public static readonly Tag Max = new Tag(uint.MaxValue);
        public static Tag Parse(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return None;
            char[] c = new char[4];
            for (int i = 0; i < 4; i++) c[i] = i < tag.Length ? tag[i] : ' ';
            return new Tag(c[0], c[1], c[2], c[3]);
        }
        public static implicit operator uint(Tag tag) => tag.value;
        public static implicit operator Tag(uint tag) => new Tag(tag);
        public override string ToString() => new string(new[] { (char)(value >> 24 & 0xFF), (char)(value >> 16 & 0xFF), (char)(value >> 8 & 0xFF), (char)(value & 0xFF) });
        public bool Equals(Tag other) => value == other.value;
        public override bool Equals(object obj) => obj is Tag t && t.value == value;
        public override int GetHashCode() => (int)value;
        public static bool operator ==(Tag a, Tag b) => a.value == b.value;
        public static bool operator !=(Tag a, Tag b) => a.value != b.value;
    }

    public struct Feature
    {
        public Feature(Tag tag) : this(tag, 1u, 0u, uint.MaxValue) { }
        public Feature(Tag tag, uint value) : this(tag, value, 0u, uint.MaxValue) { }
        public Feature(Tag tag, uint value, uint start, uint end) { Tag = tag; Value = value; Start = start; End = end; }
        public Tag Tag { get; set; }
        public uint Value { get; set; }
        public uint Start { get; set; }
        public uint End { get; set; }
        public static Feature Parse(string s) => TryParse(s, out Feature f) ? f : throw new FormatException("Unrecognized feature string format.");
        public static bool TryParse(string s, out Feature feature)
        {
            feature = default;
            if (string.IsNullOrEmpty(s)) return false;
            bool off = s[0] == '-';
            string name = s.TrimStart('+', '-');
            int eq = name.IndexOf('=');
            uint v = off ? 0u : 1u;
            if (eq >= 0) { uint.TryParse(name.Substring(eq + 1), out v); name = name.Substring(0, eq); }
            feature = new Feature(Tag.Parse(name), v);
            return true;
        }
        public override string ToString() => Tag.ToString() + (Value == 1 ? "" : "=" + Value);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GlyphInfo
    {
        public uint Codepoint { get; set; }
        public uint Mask { get; set; }
        public uint Cluster { get; set; }
        uint var1;
        uint var2;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GlyphPosition
    {
        public int XAdvance { get; set; }
        public int YAdvance { get; set; }
        public int XOffset { get; set; }
        public int YOffset { get; set; }
        uint var;
    }

    public struct GlyphExtents
    {
        public int XBearing { get; set; }
        public int YBearing { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public struct FontExtents
    {
        public int Ascender { get; set; }
        public int Descender { get; set; }
        public int LineGap { get; set; }
    }

    public class Language : NativeObject
    {
        public Language(CultureInfo culture) : this(culture?.TwoLetterISOLanguageName) { }
        public Language(string name) { Name = string.IsNullOrEmpty(name) ? "en" : name; }
        public string Name { get; }
        public static Language Default { get; } = new Language("en");
        public override string ToString() => Name;
        public override bool Equals(object obj) => obj is Language l && l.Name == Name;
        public override int GetHashCode() => Name.GetHashCode();
    }

    public class Blob : NativeObject
    {
        internal readonly byte[] Data;
        readonly ReleaseDelegate release;
        public Blob(IntPtr data, int length, MemoryMode mode) : this(data, length, mode, null) { }
        public Blob(IntPtr data, int length, MemoryMode mode, ReleaseDelegate releaseDelegate) { Length = length; release = releaseDelegate; }
        internal Blob(byte[] data) { Data = data; Length = data.Length; }
        public int Length { get; }
        public bool IsImmutable => true;
        public void MakeImmutable() { }
        public static Blob Empty { get; } = new Blob(new byte[0]);
        public static Blob FromFile(string fileName) => new Blob(System.IO.File.ReadAllBytes(fileName));
        public static Blob FromStream(System.IO.Stream stream) { var m = new System.IO.MemoryStream(); stream.CopyTo(m); return new Blob(m.ToArray()); }
        public ReadOnlySpan<byte> AsSpan() => Data ?? new byte[0];
        protected override void DisposeHandler() { release?.Invoke(); }
    }

    public class Face : NativeObject
    {
        internal readonly int FontId;
        int unitsPerEm;

        /// <summary>A face over a table callback. The font behind it is found by
        /// asking the callback for 'head': with Avalonia.Skia the callback reads
        /// an SKTypeface, which records itself as the owner of the table.</summary>
        public Face(GetTableDelegate getTable)
        {
            if (getTable == null) throw new ArgumentNullException(nameof(getTable));
            SKTypeface.LastTableOwner = null;
            try { getTable(this, Tag.Parse("head"))?.Dispose(); } catch { }
            SKTypeface owner = SKTypeface.LastTableOwner ?? SKTypeface.Default;
            FontId = owner.Id;
            unitsPerEm = owner.UnitsPerEm;
        }
        public Face(GetTableDelegate getTable, ReleaseDelegate destroy) : this(getTable) { }
        public Face(Blob blob, int index)
        {
            SKTypeface t = blob?.Data != null ? SKTypeface.FromData(SKData.CreateCopy(blob.Data)) : null;
            t = t ?? SKTypeface.Default;
            FontId = t.Id;
            unitsPerEm = t.UnitsPerEm;
            Index = index;
        }
        public Face(Blob blob, uint index) : this(blob, (int)index) { }

        public int Index { get; set; }
        public int UnitsPerEm { get => unitsPerEm; set => unitsPerEm = value; }
        public int GlyphCount => CanvasPal.Units(FontId)[4];
        public Tag[] Tables { get { int[] t = CanvasPal.FontTableTags(FontId); var r = new Tag[t.Length]; for (int i = 0; i < r.Length; i++) r[i] = new Tag((uint)t[i]); return r; } }
        public Blob ReferenceTable(Tag table) { byte[] b = CanvasPal.FontTable(FontId, (int)(uint)table); return b == null ? Blob.Empty : new Blob(b); }
        public bool IsImmutable => true;
        public void MakeImmutable() { }
    }

    public class Font : NativeObject
    {
        readonly Face face;
        int xScale, yScale;
        readonly Dictionary<uint, int> advances = new Dictionary<uint, int>();

        public Font(Face face)
        {
            this.face = face ?? throw new ArgumentNullException(nameof(face));
            xScale = yScale = face.UnitsPerEm;
            OpenTypeMetrics = new OpenTypeMetrics(this);
        }
        public Font(Font parent) : this(parent?.face ?? throw new ArgumentNullException(nameof(parent))) { xScale = parent.xScale; yScale = parent.yScale; }

        internal int Id => face.FontId;
        public Font Parent => null;
        public OpenTypeMetrics OpenTypeMetrics { get; }
        public string[] SupportedShapers => new[] { "ot", "fallback" };

        public void SetFunctionsOpenType() { }
        public void GetScale(out int xScale, out int yScale) { xScale = this.xScale; yScale = this.yScale; }
        public void SetScale(int xScale, int yScale) { this.xScale = xScale; this.yScale = yScale; advances.Clear(); }

        int Upem => Math.Max(1, face.UnitsPerEm);
        int Scaled(int units) => (int)((long)units * xScale / Upem);

        public bool TryGetGlyph(uint unicode, out uint glyph) => TryGetGlyph(unicode, 0, out glyph);
        public bool TryGetGlyph(uint unicode, uint variationSelector, out uint glyph)
        {
            glyph = (uint)CanvasPal.GlyphIndex(Id, (int)unicode);
            return glyph != 0;
        }
        public bool TryGetNominalGlyph(uint unicode, out uint glyph) => TryGetGlyph(unicode, out glyph);
        public bool TryGetVariationGlyph(uint unicode, uint variationSelector, out uint glyph) => TryGetGlyph(unicode, variationSelector, out glyph);

        public int GetHorizontalGlyphAdvance(uint glyph)
        {
            if (advances.TryGetValue(glyph, out int a)) return a;
            a = Scaled(CanvasPal.GlyphAdvances(Id, new[] { (int)glyph })[0]);
            advances[glyph] = a;
            return a;
        }
        public int[] GetHorizontalGlyphAdvances(ReadOnlySpan<uint> glyphs)
        {
            int[] ids = new int[glyphs.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = (int)glyphs[i];
            int[] units = CanvasPal.GlyphAdvances(Id, ids);
            for (int i = 0; i < units.Length; i++) units[i] = Scaled(units[i]);
            return units;
        }
        public int[] GetHorizontalGlyphAdvances(uint[] glyphs) => GetHorizontalGlyphAdvances(new ReadOnlySpan<uint>(glyphs));
        public int GetVerticalGlyphAdvance(uint glyph) => -Scaled(Upem);

        public bool TryGetGlyphExtents(uint glyph, out GlyphExtents extents)
        {
            extents = default;
            int[] b = CanvasPal.GlyphBounds(Id, (int)glyph);
            if (b == null) return CanvasPal.Units(Id)[4] > (int)glyph; // an empty glyph (space) has no box
            extents = new GlyphExtents { XBearing = Scaled(b[0]), YBearing = Scaled(b[3]), Width = Scaled(b[2] - b[0]), Height = Scaled(b[1] - b[3]) };
            return true;
        }

        public bool TryGetHorizontalFontExtents(out FontExtents extents)
        {
            int[] u = CanvasPal.Units(Id);
            extents = new FontExtents { Ascender = Scaled(u[1]), Descender = Scaled(u[2]), LineGap = Scaled(u[3]) };
            return true;
        }
        public FontExtents GetFontExtentsForDirection(Direction direction) { TryGetHorizontalFontExtents(out FontExtents e); return e; }

        public bool TryGetGlyphName(uint glyph, out string name) { name = "gid" + glyph; return true; }
        public string GlyphToString(uint glyph) => "gid" + glyph;

        static bool DefaultIgnorable(uint cp) =>
            cp == 0x00AD || cp == 0x034F || cp == 0x061C || cp == 0x180E || (cp >= 0x200B && cp <= 0x200F) ||
            (cp >= 0x202A && cp <= 0x202E) || (cp >= 0x2060 && cp <= 0x206F) || cp == 0xFEFF || (cp >= 0xFE00 && cp <= 0xFE0F);

        public void Shape(Buffer buffer, params Feature[] features) => Shape(buffer, (IReadOnlyList<Feature>)features);
        public void Shape(Buffer buffer, IReadOnlyList<Feature> features, IReadOnlyList<string> shapers = null)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            int n = buffer.Length;
            GlyphInfo[] infos = buffer.Infos;
            GlyphPosition[] positions = new GlyphPosition[n];
            uint space = 0;
            TryGetGlyph(' ', out space);
            int[] ids = new int[n];
            bool[] hidden = new bool[n];
            for (int i = 0; i < n; i++)
            {
                uint cp = infos[i].Codepoint;
                if (DefaultIgnorable(cp)) { hidden[i] = true; ids[i] = (int)space; continue; }
                ids[i] = CanvasPal.GlyphIndex(Id, (int)cp);
            }
            int[] adv = CanvasPal.GlyphAdvances(Id, ids);
            bool kern = true;
            if (features != null) foreach (Feature f in features) if (f.Tag == Tag.Parse("kern") && f.Value == 0) kern = false;
            for (int i = 0; i < n; i++)
            {
                GlyphInfo info = infos[i];
                info.Codepoint = (uint)ids[i];
                infos[i] = info;
                int a = hidden[i] ? 0 : adv[i];
                if (kern && !hidden[i] && i + 1 < n && !hidden[i + 1]) a += CanvasPal.Kerning(Id, ids[i], ids[i + 1]);
                positions[i] = new GlyphPosition { XAdvance = Scaled(a) };
            }
            buffer.Positions = positions;
            buffer.ContentType = ContentType.Glyphs;
            if (buffer.Direction == Direction.Invalid) buffer.Direction = Direction.LeftToRight;
        }
    }

    public struct OpenTypeMetrics
    {
        readonly Font font;
        internal OpenTypeMetrics(Font font) { this.font = font; }
        public bool TryGetPosition(OpenTypeMetricsTag metricsTag, out int position)
        {
            position = 0;
            if (font == null) return false;
            int[] u = CanvasPal.Units(font.Id);
            int units = metricsTag switch
            {
                OpenTypeMetricsTag.HorizontalAscender => u[1],
                OpenTypeMetricsTag.HorizontalDescender => u[2],
                OpenTypeMetricsTag.HorizontalLineGap => u[3],
                OpenTypeMetricsTag.HorizontalClippingAscent => u[1],
                OpenTypeMetricsTag.HorizontalClippingDescent => -u[2],
                OpenTypeMetricsTag.UnderlineOffset => u[5],
                OpenTypeMetricsTag.UnderlineSize => u[6],
                OpenTypeMetricsTag.StrikeoutOffset => u[7],
                OpenTypeMetricsTag.StrikeoutSize => u[8],
                OpenTypeMetricsTag.CapHeight => u[9],
                OpenTypeMetricsTag.XHeight => u[10],
                _ => 0,
            };
            font.GetScale(out int xs, out _);
            position = (int)((long)units * xs / Math.Max(1, u[0]));
            return units != 0;
        }
        public float GetVariation(OpenTypeMetricsTag metricsTag) => 0;
        public int GetXVariation(OpenTypeMetricsTag metricsTag) => 0;
        public int GetYVariation(OpenTypeMetricsTag metricsTag) => 0;
    }

    public class Buffer : NativeObject
    {
        internal GlyphInfo[] Infos = new GlyphInfo[0];
        internal GlyphPosition[] Positions = new GlyphPosition[0];
        int count;

        public Buffer() { }

        public Direction Direction { get; set; }
        public Language Language { get; set; } = Language.Default;
        public uint Script { get; set; }
        public ClusterLevel ClusterLevel { get; set; }
        public ContentType ContentType { get; set; }
        public BufferFlags Flags { get; set; }
        public uint InvisibleGlyph { get; set; }
        public uint ReplacementCodepoint { get; set; } = 0xFFFD;
        public int Length { get => count; set { if (value < count) count = value; } }

        void Grow(int extra)
        {
            if (count + extra <= Infos.Length) return;
            Array.Resize(ref Infos, Math.Max(count + extra, Infos.Length * 2 + 8));
        }

        void Add(uint codepoint, uint cluster)
        {
            Grow(1);
            Infos[count++] = new GlyphInfo { Codepoint = codepoint, Cluster = cluster };
            ContentType = ContentType.Unicode;
        }
        public void Add(int codepoint, int cluster) => Add((uint)codepoint, (uint)cluster);
        public void Add(uint codepoint, int cluster) => Add(codepoint, (uint)cluster);

        /// <summary>Adds text[itemOffset .. itemOffset + itemLength] as code points;
        /// each one's cluster is its UTF-16 index in text.</summary>
        public void AddUtf16(ReadOnlySpan<char> text, int itemOffset = 0, int itemLength = -1)
        {
            if (itemLength < 0) itemLength = text.Length - itemOffset;
            int end = Math.Min(text.Length, itemOffset + itemLength);
            for (int i = itemOffset; i < end; i++)
            {
                char c = text[i];
                uint cp = c;
                if (char.IsHighSurrogate(c) && i + 1 < end && char.IsLowSurrogate(text[i + 1])) { Add((uint)char.ConvertToUtf32(c, text[i + 1]), (uint)i); i++; continue; }
                if (char.IsSurrogate(c)) cp = ReplacementCodepoint;
                Add(cp, (uint)i);
            }
        }
        public void AddUtf16(string text) => AddUtf16(text.AsSpan(), 0, -1);
        public void AddUtf16(string text, int itemOffset, int itemLength) => AddUtf16(text.AsSpan(), itemOffset, itemLength);
        public void AddUtf8(string text) => AddUtf16(text);
        public void AddUtf8(ReadOnlySpan<byte> text, int itemOffset = 0, int itemLength = -1)
        {
            string s = System.Text.Encoding.UTF8.GetString(text.ToArray());
            AddUtf16(s);
        }
        public void AddUtf32(ReadOnlySpan<uint> text, int itemOffset = 0, int itemLength = -1)
        {
            if (itemLength < 0) itemLength = text.Length - itemOffset;
            for (int i = itemOffset; i < itemOffset + itemLength && i < text.Length; i++) Add(text[i], (uint)i);
        }
        public void AddCodepoints(ReadOnlySpan<int> text, int itemOffset = 0, int itemLength = -1)
        {
            if (itemLength < 0) itemLength = text.Length - itemOffset;
            for (int i = itemOffset; i < itemOffset + itemLength && i < text.Length; i++) Add((uint)text[i], (uint)i);
        }

        public void GuessSegmentProperties()
        {
            if (Direction == Direction.Invalid) Direction = Direction.LeftToRight;
        }
        public void ClearContents() { count = 0; Positions = new GlyphPosition[0]; ContentType = ContentType.Invalid; }
        public void Reset() { ClearContents(); Direction = Direction.Invalid; Language = Language.Default; Script = 0; Flags = BufferFlags.Default; }

        public void Reverse() => ReverseRange(0, count);
        public void ReverseRange(int start, int end)
        {
            Array.Reverse(Infos, start, end - start);
            if (Positions.Length >= end) Array.Reverse(Positions, start, end - start);
        }
        public void ReverseClusters() => Reverse();

        public ReadOnlySpan<GlyphInfo> GetGlyphInfoSpan() => new ReadOnlySpan<GlyphInfo>(Infos, 0, count);
        public ReadOnlySpan<GlyphPosition> GetGlyphPositionSpan() => new ReadOnlySpan<GlyphPosition>(Positions, 0, Math.Min(count, Positions.Length));
        public GlyphInfo[] GlyphInfos => GetGlyphInfoSpan().ToArray();
        public GlyphPosition[] GlyphPositions => GetGlyphPositionSpan().ToArray();
        public void NormalizeGlyphs() { }
        public void Append(Buffer buffer) => Append(buffer, 0, buffer.Length);
        public void Append(Buffer buffer, int start, int end) { for (int i = start; i < end; i++) Add(buffer.Infos[i].Codepoint, buffer.Infos[i].Cluster); }
        public string SerializeGlyphs() { var sb = new System.Text.StringBuilder(); for (int i = 0; i < count; i++) sb.Append(i == 0 ? "[" : "|").Append(Infos[i].Codepoint).Append('=').Append(Infos[i].Cluster); return sb.Append(']').ToString(); }
    }
}
