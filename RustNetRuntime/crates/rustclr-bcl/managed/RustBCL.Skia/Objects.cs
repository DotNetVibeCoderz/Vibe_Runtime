using System;
using System.Collections.Generic;
using System.IO;

namespace SkiaSharp
{
    public abstract class SKNativeObject : IDisposable
    {
        internal SKNativeObject() { }
        public virtual IntPtr Handle { get => IntPtr.Zero; protected set { } }
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { DisposeManaged(); DisposeNative(); }
        protected virtual void DisposeManaged() { }
        protected virtual void DisposeNative() { }
    }

    public abstract class SKObject : SKNativeObject
    {
        internal SKObject() { }
    }

    public sealed class SKData : SKObject
    {
        internal readonly byte[] Bytes;
        SKData(byte[] b) { Bytes = b; }

        public static SKData Empty => new SKData(new byte[0]);
        public bool IsEmpty => Bytes.Length == 0;
        public long Size => Bytes.Length;

        public static SKData CreateCopy(byte[] bytes) => new SKData((byte[])(bytes ?? throw new ArgumentNullException(nameof(bytes))).Clone());
        public static SKData CreateCopy(byte[] bytes, ulong length)
        {
            byte[] b = new byte[(int)length];
            Array.Copy(bytes, b, b.Length);
            return new SKData(b);
        }
        public static SKData Create(int size) => new SKData(new byte[size]);
        public static SKData Create(SKStream stream) => stream == null ? null : new SKData(stream.ReadAll());
        public static SKData Create(SKStream stream, int length) { if (stream == null) return null; byte[] b = new byte[length]; stream.Read(b, length); return new SKData(b); }
        public static SKData Create(long size) => new SKData(new byte[size]);
        public static SKData Create(ulong size) => new SKData(new byte[size]);
        public static SKData Create(string filename) => File.Exists(filename) ? new SKData(File.ReadAllBytes(filename)) : null;
        public static SKData Create(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            MemoryStream ms = new MemoryStream();
            stream.CopyTo(ms);
            return new SKData(ms.ToArray());
        }
        public static SKData Create(Stream stream, int length) => Create(stream, (long)length);
        public static SKData Create(Stream stream, ulong length) => Create(stream, (long)length);
        public static SKData Create(Stream stream, long length)
        {
            byte[] b = new byte[length];
            int got = 0;
            while (got < b.Length) { int n = stream.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
            return new SKData(b);
        }
        internal static SKData Wrap(byte[] b) => new SKData(b);

        public SKData Subset(ulong offset, ulong length)
        {
            byte[] b = new byte[(int)length];
            Array.Copy(Bytes, (int)offset, b, 0, b.Length);
            return new SKData(b);
        }
        public byte[] ToArray() => (byte[])Bytes.Clone();
        public Stream AsStream() => new MemoryStream(Bytes, false);
        public Stream AsStream(bool streamDisposesData) => AsStream();
        public void SaveTo(Stream target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.Write(Bytes, 0, Bytes.Length);
        }
    }

    public sealed class SKFontStyle : SKObject
    {
        public SKFontStyle() : this(SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) { }
        public SKFontStyle(SKFontStyleWeight weight, SKFontStyleWidth width, SKFontStyleSlant slant) : this((int)weight, (int)width, slant) { }
        public SKFontStyle(int weight, int width, SKFontStyleSlant slant) { Weight = weight; Width = width; Slant = slant; }
        public int Weight { get; }
        public int Width { get; }
        public SKFontStyleSlant Slant { get; }
        public static SKFontStyle Normal => new SKFontStyle();
        public static SKFontStyle Bold => new SKFontStyle(SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        public static SKFontStyle Italic => new SKFontStyle(SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Italic);
        public static SKFontStyle BoldItalic => new SKFontStyle(SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Italic);
        internal int Bits => (Weight >= 600 ? 1 : 0) | (Slant != SKFontStyleSlant.Upright ? 2 : 0);
    }

    public sealed class SKTypeface : SKObject
    {
        readonly string family;
        readonly SKFontStyle style;
        int id = int.MinValue;

        SKTypeface(string family, SKFontStyle style, int id)
        {
            this.family = string.IsNullOrEmpty(family) ? "sans-serif" : family;
            this.style = style ?? SKFontStyle.Normal;
            this.id = id;
        }

        static SKTypeface def;
        public static SKTypeface Default => def ?? (def = new SKTypeface("sans-serif", SKFontStyle.Normal, int.MinValue));
        public static SKTypeface CreateDefault() => Default;

        internal int Id
        {
            get
            {
                if (id == int.MinValue) id = CanvasPal.Font(family, style.Bits);
                return id;
            }
        }

        internal int IdFor(bool embolden) => embolden && !IsBold ? CanvasPal.Font(family, style.Bits | 1) : Id;

        public string FamilyName => CanvasPal.FontFamily(Id) ?? family;
        public SKFontStyle FontStyle => style;
        public int FontWeight => style.Weight;
        public int FontWidth => style.Width;
        public SKFontStyleSlant FontSlant => style.Slant;
        public bool IsBold => style.Weight >= 600;
        public bool IsItalic => style.Slant != SKFontStyleSlant.Upright;
        public bool IsFixedPitch => CanvasPal.Units(Id)[12] != 0 || family.IndexOf("mono", StringComparison.OrdinalIgnoreCase) >= 0 || family.IndexOf("courier", StringComparison.OrdinalIgnoreCase) >= 0 || family.IndexOf("consol", StringComparison.OrdinalIgnoreCase) >= 0;
        public int UnitsPerEm => CanvasPal.Units(Id)[0];
        public int GlyphCount => CanvasPal.Units(Id)[4];
        public string PostScriptName => FamilyName.Replace(" ", "");
        public int TableCount => GetTableTags().Length;
        public bool HasGetKerningPairAdjustments => true;

        public static SKTypeface FromFamilyName(string familyName) => new SKTypeface(familyName, SKFontStyle.Normal, int.MinValue);
        public static SKTypeface FromFamilyName(string familyName, SKFontStyle style) => new SKTypeface(familyName, style, int.MinValue);
        public static SKTypeface FromFamilyName(string familyName, int weight, int width, SKFontStyleSlant slant) => new SKTypeface(familyName, new SKFontStyle(weight, width, slant), int.MinValue);
        public static SKTypeface FromFamilyName(string familyName, SKFontStyleWeight weight, SKFontStyleWidth width, SKFontStyleSlant slant) => new SKTypeface(familyName, new SKFontStyle(weight, width, slant), int.MinValue);

        public static SKTypeface FromFile(string path, int index = 0)
        {
            if (!File.Exists(path)) return null;
            return FromBytes(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));
        }
        public static SKTypeface FromStream(Stream stream, int index = 0) => stream == null ? null : FromBytes(SKData.Create(stream).Bytes, "stream-font");
        public static SKTypeface FromStream(SKStreamAsset stream, int index = 0) => stream == null ? null : FromBytes(stream.ReadAll(), "stream-font");
        public static SKTypeface FromData(SKData data, int index = 0) => data == null ? null : FromBytes(data.Bytes, "data-font");

        static int counter;
        static SKTypeface FromBytes(byte[] b, string hint)
        {
            string key = "#" + hint + "#" + (++counter);
            int id = CanvasPal.FontData(b, key, 0);
            if (id < 0) return null;
            return new SKTypeface(key, SKFontStyle.Normal, id);
        }

        /// <summary>The typeface whose tables were asked for last (HarfBuzzSharp's
        /// Face finds its font through the table callback this way).</summary>
        [ThreadStatic] internal static SKTypeface LastTableOwner;

        public uint[] GetTableTags()
        {
            int[] t = CanvasPal.FontTableTags(Id);
            uint[] r = new uint[t.Length];
            for (int i = 0; i < t.Length; i++) r[i] = (uint)t[i];
            return r;
        }
        public bool TryGetTableTags(out uint[] tags) { tags = GetTableTags(); return tags.Length > 0; }
        public int GetTableSize(uint tag)
        {
            LastTableOwner = this;
            return CanvasPal.FontTable(Id, (int)tag)?.Length ?? 0;
        }
        public byte[] GetTableData(uint tag) => CanvasPal.FontTable(Id, (int)tag) ?? new byte[0];
        public bool TryGetTableData(uint tag, out byte[] tableData)
        {
            LastTableOwner = this;
            tableData = CanvasPal.FontTable(Id, (int)tag);
            return tableData != null;
        }
        public bool TryGetTableData(uint tag, int offset, int length, IntPtr tableData)
        {
            LastTableOwner = this;
            byte[] t = CanvasPal.FontTable(Id, (int)tag);
            if (t == null || offset < 0 || length < 0 || offset + length > t.Length) return false;
            return CanvasPal.BytesToPtr(t, offset, length, tableData);
        }
        public SKStreamAsset OpenStream() => OpenStream(out _);
        public SKStreamAsset OpenStream(out int ttcIndex)
        {
            ttcIndex = 0;
            byte[] b = CanvasPal.FontBytes(Id);
            return b == null ? null : new SKMemoryStream(b);
        }
        public int CountGlyphs(string str) => str?.Length ?? 0;
        public int CountGlyphs(byte[] str, SKTextEncoding encoding) => str?.Length ?? 0;
        public ushort GetGlyph(int codepoint) => (ushort)CanvasPal.GlyphIndex(Id, codepoint);
        public ushort[] GetGlyphs(string text) => SKFont.GlyphsOf(Id, text);
        public bool ContainsGlyph(int codepoint) => GetGlyph(codepoint) != 0;
        public bool ContainsGlyphs(string text) { foreach (ushort g in GetGlyphs(text)) if (g == 0) return false; return true; }
        public SKFont ToFont() => new SKFont(this);
        public SKFont ToFont(float size, float scaleX = 1, float skewX = 0) => new SKFont(this, size, scaleX, skewX);
    }

    public sealed class SKFontManager : SKObject
    {
        static SKFontManager def;
        public static SKFontManager Default => def ?? (def = new SKFontManager());
        public static SKFontManager CreateDefault() => Default;
        public string[] FontFamilies => new[] { "sans-serif", "serif", "monospace" };
        public int FontFamilyCount => 3;
        public string GetFamilyName(int index) => FontFamilies[index];
        public string[] GetFontFamilies() => FontFamilies;
        public SKTypeface MatchFamily(string familyName) => SKTypeface.FromFamilyName(familyName);
        public SKTypeface MatchFamily(string familyName, SKFontStyle style) => SKTypeface.FromFamilyName(familyName, style);
        public SKTypeface MatchTypeface(SKTypeface face, SKFontStyle style) => SKTypeface.FromFamilyName(face?.FamilyName, style);
        public SKTypeface MatchCharacter(char character) => SKTypeface.Default;
        public SKTypeface MatchCharacter(int character) => SKTypeface.Default;
        public SKTypeface MatchCharacter(string familyName, int character) => SKTypeface.FromFamilyName(familyName);
        /// <summary>A typeface that has a glyph for the character: the family asked
        /// for, then the default; null when neither has one.</summary>
        public SKTypeface MatchCharacter(string familyName, SKFontStyle style, string[] bcp47, int character)
        {
            SKTypeface t = SKTypeface.FromFamilyName(familyName ?? "sans-serif", style ?? SKFontStyle.Normal);
            if (t.ContainsGlyph(character)) return t;
            SKTypeface d = SKTypeface.Default;
            return d.ContainsGlyph(character) ? d : null;
        }
        public SKFontStyleSet GetFontStyles(string familyName) => new SKFontStyleSet(familyName);
        public SKFontStyleSet GetFontStyles(int index) => new SKFontStyleSet(GetFamilyName(index));
        public SKTypeface CreateTypeface(string path, int index = 0) => SKTypeface.FromFile(path, index);
        public SKTypeface CreateTypeface(Stream stream, int index = 0) => SKTypeface.FromStream(stream, index);
        public SKTypeface CreateTypeface(SKData data, int index = 0) => SKTypeface.FromData(data, index);
    }

    public sealed class SKFont : SKObject
    {
        public SKFont() : this(SKTypeface.Default, 12f, 1f, 0f) { }
        public SKFont(SKTypeface typeface, float size = 12f, float scaleX = 1f, float skewX = 0f)
        {
            Typeface = typeface ?? SKTypeface.Default; Size = size; ScaleX = scaleX; SkewX = skewX; Edging = SKFontEdging.Antialias;
        }

        public bool ForceAutoHinting { get; set; }
        public bool EmbeddedBitmaps { get; set; }
        public bool Subpixel { get; set; }
        public bool LinearMetrics { get; set; }
        public bool Embolden { get; set; }
        public bool BaselineSnap { get; set; } = true;
        public SKFontEdging Edging { get; set; }
        public SKFontHinting Hinting { get; set; } = SKFontHinting.Normal;
        public SKTypeface Typeface { get; set; }
        public float Size { get; set; }
        public float ScaleX { get; set; }
        public float SkewX { get; set; }

        internal int Id => (Typeface ?? SKTypeface.Default).IdFor(Embolden);

        public float Spacing
        {
            get
            {
                float[] m = CanvasPal.FontMetrics(Id);
                return (m[0] + m[1] + m[2]) * Size;
            }
        }

        float[] known; // of the font `knownId`, for size 1
        int knownId;

        public SKFontMetrics Metrics { get { GetFontMetrics(out SKFontMetrics m); return m; } }

        public float GetFontMetrics(out SKFontMetrics metrics)
        {
            int id = Id;
            if (known == null || knownId != id) { known = CanvasPal.FontMetrics(id); knownId = id; }
            float[] m = known;
            float s = Size;
            metrics = new SKFontMetrics
            {
                ascent = -m[0] * s, descent = m[1] * s, leading = m[2] * s,
                top = -m[0] * s * 1.05f, bottom = m[1] * s * 1.05f,
                capHeight = m[3] * s, xHeight = m[4] * s,
                avgCharWidth = s * 0.5f, maxCharWidth = s,
                xMin = -s * 0.1f, xMax = s,
                underlinePosition = m[5] * s, underlineThickness = m[6] * s,
                strikeoutPosition = -m[7] * s, strikeoutThickness = m[8] * s,
            };
            return (m[0] + m[1] + m[2]) * s;
        }

        internal static ushort[] Codes(string text)
        {
            if (string.IsNullOrEmpty(text)) return new ushort[0];
            ushort[] r = new ushort[text.Length];
            for (int i = 0; i < r.Length; i++) r[i] = text[i];
            return r;
        }

        /// <summary>Glyph ids of a string's code points (surrogate pairs joined).</summary>
        internal static ushort[] GlyphsOf(int font, string text)
        {
            if (string.IsNullOrEmpty(text)) return new ushort[0];
            var r = new System.Collections.Generic.List<ushort>(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { cp = char.ConvertToUtf32(text[i], text[i + 1]); i++; }
                r.Add((ushort)CanvasPal.GlyphIndex(font, cp));
            }
            return r.ToArray();
        }

        public ushort GetGlyph(int codepoint) => (ushort)CanvasPal.GlyphIndex(Id, codepoint);
        public ushort[] GetGlyphs(string text) => GlyphsOf(Id, text);
        public bool ContainsGlyph(int codepoint) => GetGlyph(codepoint) != 0;
        public bool ContainsGlyphs(string text) { foreach (ushort g in GetGlyphs(text)) if (g == 0) return false; return true; }

        /// <summary>Advance widths (pixels) and bounds of glyph ids at this size.</summary>
        public void GetGlyphWidths(ReadOnlySpan<ushort> glyphs, Span<float> widths, Span<SKRect> bounds, SKPaint paint = null)
        {
            int[] ids = new int[glyphs.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = glyphs[i];
            int[] adv = CanvasPal.GlyphAdvances(Id, ids);
            float scale = Size / Math.Max(1, CanvasPal.Units(Id)[0]);
            for (int i = 0; i < ids.Length; i++)
            {
                if (i < widths.Length) widths[i] = adv[i] * scale * ScaleX;
                if (i < bounds.Length)
                {
                    int[] b = CanvasPal.GlyphBounds(Id, ids[i]);
                    bounds[i] = b == null ? SKRect.Empty : new SKRect(b[0] * scale, -b[3] * scale, b[2] * scale, -b[1] * scale);
                }
            }
        }
        public float[] GetGlyphWidths(ushort[] glyphs, SKPaint paint = null)
        {
            float[] w = new float[glyphs?.Length ?? 0];
            if (w.Length > 0) GetGlyphWidths(glyphs, w, Span<SKRect>.Empty, paint);
            return w;
        }
        public float[] GetGlyphWidths(ReadOnlySpan<ushort> glyphs, SKPaint paint = null)
        {
            float[] w = new float[glyphs.Length];
            GetGlyphWidths(glyphs, w, Span<SKRect>.Empty, paint);
            return w;
        }
        public float GetGlyphWidth(ushort glyph, SKPaint paint = null) => GetGlyphWidths(new[] { glyph }, paint)[0];
        public float MeasureText(ReadOnlySpan<ushort> glyphs, SKPaint paint = null) { float t = 0; foreach (float w in GetGlyphWidths(glyphs, paint)) t += w; return t; }
        public int CountGlyphs(string text) => text?.Length ?? 0;

        internal float Width(string text) => string.IsNullOrEmpty(text) ? 0 : CanvasPal.MeasureText(Id, text, Size, 0)[0] * ScaleX;

        public float MeasureText(string text, SKPaint paint = null) => Width(text);
        public float MeasureText(string text, out SKRect bounds, SKPaint paint = null)
        {
            float w = Width(text);
            if (string.IsNullOrEmpty(text)) { bounds = SKRect.Empty; return 0; }
            float[] path = CanvasPal.TextPath(Id, text, Size, new float[] { 0, 0, 0, 0, 0, 0, 1, 0, 0, 0 });
            float[] b = CanvasPal.PathBounds(path);
            bounds = SKRect.Create(b[0], b[1], b[2], b[3]);
            return w;
        }

        public int BreakText(string text, float maxWidth, SKPaint paint = null) => BreakText(text, maxWidth, out _, paint);
        public int BreakText(string text, float maxWidth, out float measuredWidth, SKPaint paint = null)
        {
            measuredWidth = 0;
            if (string.IsNullOrEmpty(text)) return 0;
            float[] adv = CanvasPal.Advances(Id, text, Size);
            int n = 0;
            float w = 0;
            for (int i = 0; i < adv.Length && i < text.Length; i++)
            {
                if (w + adv[i] > maxWidth) break;
                w += adv[i];
                n++;
            }
            measuredWidth = w;
            return n;
        }

        public float[] GetGlyphWidths(string text, SKPaint paint = null) => string.IsNullOrEmpty(text) ? new float[0] : CanvasPal.Advances(Id, text, Size);
        public float[] GetGlyphWidths(string text, out SKRect[] bounds, SKPaint paint = null)
        {
            float[] w = GetGlyphWidths(text, paint);
            bounds = new SKRect[w.Length];
            for (int i = 0; i < w.Length; i++) bounds[i] = new SKRect(0, -Size * 0.8f, w[i], Size * 0.2f);
            return w;
        }
        public float[] GetGlyphOffsets(string text, float origin = 0)
        {
            float[] w = GetGlyphWidths(text);
            float[] r = new float[w.Length];
            float x = origin;
            for (int i = 0; i < w.Length; i++) { r[i] = x; x += w[i]; }
            return r;
        }
        public SKPoint[] GetGlyphPositions(string text, SKPoint origin = default)
        {
            float[] o = GetGlyphOffsets(text, origin.X);
            SKPoint[] r = new SKPoint[o.Length];
            for (int i = 0; i < r.Length; i++) r[i] = new SKPoint(o[i], origin.Y);
            return r;
        }

        public SKPath GetGlyphPath(ushort glyph)
        {
            SKPath p = new SKPath();
            p.AppendCommands(CanvasPal.GlyphsPath(Id, new int[] { glyph }, new float[] { 0, 0 }, Size));
            return p;
        }
        internal float[] GlyphsPath(ushort[] glyphs, SKPoint[] positions, float x, float y)
        {
            int[] ids = new int[glyphs.Length];
            float[] pos = new float[glyphs.Length * 2];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = glyphs[i];
                SKPoint p = positions != null && i < positions.Length ? positions[i] : default;
                pos[i * 2] = x + p.X; pos[i * 2 + 1] = y + p.Y;
            }
            return CanvasPal.GlyphsPath(Id, ids, pos, Size);
        }
        public SKPath GetTextPath(string text, SKPoint origin = default)
        {
            SKPath p = new SKPath();
            if (!string.IsNullOrEmpty(text))
                p.AppendCommands(CanvasPal.TextPath(Id, text, Size, new float[] { origin.X, origin.Y, 0, 0, 0, 0, 1, 0, 0, 0 }));
            return p;
        }
        public SKPath GetTextPathOnPath(string text, SKPath path, SKTextAlign textAlign = SKTextAlign.Left, SKPoint origin = default) => GetTextPath(text, origin);
    }

    public sealed class SKPaint : SKObject
    {
        SKColor color = SKColors.Black;

        public SKPaint() { }
        public SKPaint(SKFont font) { if (font != null) { Typeface = font.Typeface; TextSize = font.Size; TextScaleX = font.ScaleX; TextSkewX = font.SkewX; FakeBoldText = font.Embolden; } }

        public bool IsAntialias { get; set; }
        public bool IsDither { get; set; }
        public bool IsLinearText { get; set; }
        public bool SubpixelText { get; set; }
        public bool LcdRenderText { get; set; }
        public bool IsEmbeddedBitmapText { get; set; }
        public bool IsAutohinted { get; set; }
        public SKPaintHinting HintingLevel { get; set; } = SKPaintHinting.Normal;
        public bool FakeBoldText { get; set; }
        public bool IsStroke { get => Style == SKPaintStyle.Stroke; set => Style = value ? SKPaintStyle.Stroke : SKPaintStyle.Fill; }
        public SKPaintStyle Style { get; set; }
        public SKColor Color { get => color; set => color = value; }
        public SKColorF ColorF { get => color; set => color = value; }
        public float StrokeWidth { get; set; }
        public float StrokeMiter { get; set; } = 4f;
        public SKStrokeCap StrokeCap { get; set; }
        public SKStrokeJoin StrokeJoin { get; set; }
        public SKShader Shader { get; set; }
        public SKMaskFilter MaskFilter { get; set; }
        public SKColorFilter ColorFilter { get; set; }
        public SKImageFilter ImageFilter { get; set; }
        public SKBlendMode BlendMode { get; set; } = SKBlendMode.SrcOver;
        public SKBlender Blender { get; set; }
        /// <summary>The blend mode in force: a blender goes first.</summary>
        internal int Mode => (int)(Blender != null && Blender.Effect == null ? Blender.Mode : BlendMode);
        public SKFilterQuality FilterQuality { get; set; }
        public SKTypeface Typeface { get; set; }
        public float TextSize { get; set; } = 12f;
        public SKTextAlign TextAlign { get; set; }
        public SKTextEncoding TextEncoding { get; set; } = SKTextEncoding.Utf16;
        public float TextScaleX { get; set; } = 1f;
        public float TextSkewX { get; set; }
        public SKPathEffect PathEffect { get; set; }

        public SKFont ToFont() => new SKFont(Typeface ?? SKTypeface.Default, TextSize, TextScaleX, TextSkewX) { Embolden = FakeBoldText };
        public float FontSpacing => ToFont().Spacing;
        public SKFontMetrics FontMetrics => ToFont().Metrics;
        public float GetFontMetrics(out SKFontMetrics metrics) => ToFont().GetFontMetrics(out metrics);

        public void Reset()
        {
            SKPaint d = new SKPaint();
            IsAntialias = false; Style = SKPaintStyle.Fill; color = SKColors.Black; StrokeWidth = 0; StrokeMiter = 4; StrokeCap = 0; StrokeJoin = 0;
            Shader = null; MaskFilter = null; ColorFilter = null; ImageFilter = null; BlendMode = SKBlendMode.SrcOver; Typeface = null; TextSize = 12;
            TextAlign = SKTextAlign.Left; PathEffect = null; FakeBoldText = false; TextScaleX = 1; TextSkewX = 0;
        }

        public SKPaint Clone() => (SKPaint)MemberwiseClone();

        public float MeasureText(string text) => ToFont().MeasureText(text);
        public float MeasureText(byte[] text) => MeasureText(System.Text.Encoding.UTF8.GetString(text));
        public float MeasureText(string text, ref SKRect bounds) { float w = ToFont().MeasureText(text, out SKRect b); bounds = b; return w; }
        public float MeasureText(byte[] text, ref SKRect bounds) => MeasureText(System.Text.Encoding.UTF8.GetString(text), ref bounds);
        public long BreakText(string text, float maxWidth) => ToFont().BreakText(text, maxWidth);
        public long BreakText(string text, float maxWidth, out float measuredWidth) => ToFont().BreakText(text, maxWidth, out measuredWidth);
        public long BreakText(string text, float maxWidth, out float measuredWidth, out string measuredText)
        {
            int n = ToFont().BreakText(text, maxWidth, out measuredWidth);
            measuredText = text?.Substring(0, n) ?? "";
            return n;
        }
        public long BreakText(byte[] text, float maxWidth) => BreakText(System.Text.Encoding.UTF8.GetString(text), maxWidth);
        public long BreakText(byte[] text, float maxWidth, out float measuredWidth) => BreakText(System.Text.Encoding.UTF8.GetString(text), maxWidth, out measuredWidth);
        public SKPath GetTextPath(string text, float x, float y) => ToFont().GetTextPath(text, new SKPoint(x, y));
        public SKPath GetTextPath(byte[] text, float x, float y) => GetTextPath(System.Text.Encoding.UTF8.GetString(text), x, y);
        public int CountGlyphs(string text) => text?.Length ?? 0;
        public int CountGlyphs(byte[] text) => text?.Length ?? 0;
        public ushort[] GetGlyphs(string text) => SKFont.Codes(text);
        public bool ContainsGlyphs(string text) => true;
        public SKPoint[] GetGlyphPositions(string text, SKPoint origin = default) => ToFont().GetGlyphPositions(text, origin);
        public float[] GetGlyphOffsets(string text, float origin = 0) => ToFont().GetGlyphOffsets(text, origin);
        public float[] GetGlyphWidths(string text) => ToFont().GetGlyphWidths(text);
        public float[] GetGlyphWidths(string text, out SKRect[] bounds) => ToFont().GetGlyphWidths(text, out bounds);

        public SKPath GetFillPath(SKPath src) => GetFillPath(src, 1f);
        public SKPath GetFillPath(SKPath src, float resScale)
        {
            SKPath dst = new SKPath();
            return GetFillPath(src, dst, resScale) ? dst : null;
        }
        public SKPath GetFillPath(SKPath src, SKMatrix matrix) => GetFillPath(src, 1f);
        public SKPath GetFillPath(SKPath src, SKRect cullRect) => GetFillPath(src, 1f);
        public SKPath GetFillPath(SKPath src, SKRect cullRect, float resScale) => GetFillPath(src, resScale);
        public SKPath GetFillPath(SKPath src, SKRect cullRect, SKMatrix matrix) => GetFillPath(src, 1f);
        public bool GetFillPath(SKPath src, SKPath dst) => GetFillPath(src, dst, 1f);
        public bool GetFillPath(SKPath src, SKPath dst, SKMatrix matrix) => GetFillPath(src, dst, 1f);
        public bool GetFillPath(SKPath src, SKPath dst, SKRect cullRect) => GetFillPath(src, dst, 1f);
        public bool GetFillPath(SKPath src, SKPath dst, SKRect cullRect, float resScale) => GetFillPath(src, dst, resScale);
        public bool GetFillPath(SKPath src, SKPath dst, SKRect cullRect, SKMatrix matrix) => GetFillPath(src, dst, 1f);
        public bool GetFillPath(SKPath src, SKPath dst, float resScale)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            dst.Reset();
            float[] cmds = src.Commands;
            SKPaintStyle style = Style;
            float[] rec = StrokeRecord();
            if (PathEffect != null && !PathEffect.IsDashOnly)
            {
                cmds = PathEffect.Apply(cmds, out float lineWidth);
                if (lineWidth == -2) style = SKPaintStyle.Fill;
                else if (lineWidth >= 0) { style = SKPaintStyle.Stroke; rec = new float[] { lineWidth, (int)StrokeCap, (int)StrokeJoin, StrokeMiter }; }
            }
            if (style == SKPaintStyle.Fill) { dst.AppendCommands(cmds); return true; }
            dst.AppendCommands(CanvasPal.PathWiden(cmds, rec, null));
            if (style == SKPaintStyle.StrokeAndFill) dst.AppendCommands(cmds);
            return true;
        }

        internal float[] StrokeRecord()
        {
            float[] dash = PathEffect != null && PathEffect.IsDashOnly ? PathEffect.Dash : null;
            if (dash == null) return new float[] { StrokeWidth, (int)StrokeCap, (int)StrokeJoin, StrokeMiter };
            float[] r = new float[5 + Math.Max(2, dash.Length)];
            r[0] = StrokeWidth; r[1] = (int)StrokeCap; r[2] = (int)StrokeJoin; r[3] = StrokeMiter; r[4] = PathEffect.Phase;
            for (int i = 0; i < dash.Length; i++) r[5 + i] = dash[i];
            return r;
        }

        /// <summary>The engine paint: [kind, aa, blend, spread, opacity, quality, ...].</summary>
        internal void Build(out float[] pf, out int[] colors, out int[] image)
        {
            int blend = Mode;
            float[] cf = ColorFilter != null && ColorFilter.IsMatrix ? ColorFilter.Matrix : null;
            image = null;
            if (Shader == null || Shader.Kind == 0 || Shader.Kind >= 5)
            {
                SKColor c = Shader != null ? (Shader.Kind >= 5 ? SKColors.Transparent : Shader.Solid) : color;
                if (Shader != null) c = c.WithAlpha((byte)(c.Alpha * color.Alpha / 255));
                if (cf != null) c = SKColorFilter.Apply(cf, c);
                pf = new float[] { 0, IsAntialias ? 1 : 0, blend, 0, 1, 1 };
                colors = new int[] { unchecked((int)(uint)c) };
                return;
            }
            SKShader s = Shader;
            pf = new float[6 + s.Tail.Length];
            pf[0] = s.Kind; pf[1] = IsAntialias ? 1 : 0; pf[2] = blend; pf[3] = s.Spread; pf[4] = color.Alpha / 255f;
            pf[5] = FilterQuality == SKFilterQuality.None ? 0 : FilterQuality == SKFilterQuality.High ? 2 : 1;
            if (s.Kind == 4 && s.Sampling >= 0) pf[5] = s.Sampling;
            Array.Copy(s.Tail, 0, pf, 6, s.Tail.Length);
            colors = s.Colors == null ? new int[0] : (int[])s.Colors.Clone();
            if (cf != null)
                for (int i = 0; i < colors.Length; i++) colors[i] = unchecked((int)(uint)SKColorFilter.Apply(cf, new SKColor((uint)colors[i])));
            if (s.Kind == 4)
            {
                image = s.Pixels;
                if (cf != null) { image = (int[])image.Clone(); CanvasPal.ColorMatrix(image, image.Length, SKColorFilter.ToEngine(cf)); }
            }
        }
    }

    public sealed class SKShader : SKObject
    {
        internal int Kind;          // 0 solid, 1 linear, 2 radial, 3 sweep, 4 image, 5 noise, 6 runtime, 7 blend
        internal float[] NoiseSpec;
        internal SKRuntimeEffect Effect;
        internal float[] Uniforms;
        internal SKShader[] Kids;
        internal SKShader A, B;
        internal SKBlendMode Mode;
        internal SKMatrix Local = SKMatrix.Identity;
        internal SKColorFilter Filter;
        /// <summary>Procedural or filtered: drawn into pixels before use.</summary>
        internal bool NeedsPixels => Kind >= 5 || Filter != null;
        internal SKShader Copy() => (SKShader)MemberwiseClone();
        internal float[] Tail = new float[0];
        internal int[] Colors;
        internal SKColor Solid;
        internal int Spread;
        internal int[] Pixels;
        internal int Sampling = -1;

        SKShader() { }

        static int Tile(SKShaderTileMode m) => m == SKShaderTileMode.Repeat ? 1 : m == SKShaderTileMode.Mirror ? 2 : 0;

        static float[] Positions(int n, float[] colorPos)
        {
            float[] p = new float[n];
            for (int i = 0; i < n; i++) p[i] = colorPos != null && i < colorPos.Length ? colorPos[i] : (n > 1 ? i / (float)(n - 1) : 0);
            return p;
        }

        static int[] Argb(SKColor[] colors)
        {
            if (colors == null || colors.Length == 0) throw new ArgumentNullException(nameof(colors));
            int[] r = new int[colors.Length];
            for (int i = 0; i < r.Length; i++) r[i] = unchecked((int)(uint)colors[i]);
            return r;
        }

        static void Put(float[] tail, int at, SKMatrix m)
        {
            float[] x = (m == SKMatrix.Empty ? SKMatrix.Identity : m).ToXf();
            Array.Copy(x, 0, tail, at, 6);
        }

        public static SKShader CreateEmpty() => new SKShader { Kind = 0, Solid = SKColors.Transparent };
        public static SKShader CreateColor(SKColor color) => new SKShader { Kind = 0, Solid = color };

        public static SKShader CreateLinearGradient(SKPoint start, SKPoint end, SKColor[] colors, SKShaderTileMode mode) => CreateLinearGradient(start, end, colors, null, mode, SKMatrix.Identity);
        public static SKShader CreateLinearGradient(SKPoint start, SKPoint end, SKColor[] colors, float[] colorPos, SKShaderTileMode mode) => CreateLinearGradient(start, end, colors, colorPos, mode, SKMatrix.Identity);
        public static SKShader CreateLinearGradient(SKPoint start, SKPoint end, SKColor[] colors, float[] colorPos, SKShaderTileMode mode, SKMatrix localMatrix)
        {
            float[] pos = Positions(colors?.Length ?? 0, colorPos);
            float[] t = new float[10 + pos.Length];
            t[0] = start.X; t[1] = start.Y; t[2] = end.X; t[3] = end.Y;
            Put(t, 4, localMatrix);
            Array.Copy(pos, 0, t, 10, pos.Length);
            return new SKShader { Kind = 1, Tail = t, Colors = Argb(colors), Spread = Tile(mode) };
        }

        public static SKShader CreateRadialGradient(SKPoint center, float radius, SKColor[] colors, SKShaderTileMode mode) => CreateRadialGradient(center, radius, colors, null, mode, SKMatrix.Identity);
        public static SKShader CreateRadialGradient(SKPoint center, float radius, SKColor[] colors, float[] colorPos, SKShaderTileMode mode) => CreateRadialGradient(center, radius, colors, colorPos, mode, SKMatrix.Identity);
        public static SKShader CreateRadialGradient(SKPoint center, float radius, SKColor[] colors, float[] colorPos, SKShaderTileMode mode, SKMatrix localMatrix) =>
            Radial(center, radius, center, colors, Positions(colors?.Length ?? 0, colorPos), mode, localMatrix);

        static SKShader Radial(SKPoint center, float radius, SKPoint focal, SKColor[] colors, float[] pos, SKShaderTileMode mode, SKMatrix local)
        {
            float[] t = new float[11 + pos.Length];
            t[0] = center.X; t[1] = center.Y; t[2] = radius; t[3] = focal.X; t[4] = focal.Y;
            Put(t, 5, local);
            Array.Copy(pos, 0, t, 11, pos.Length);
            return new SKShader { Kind = 2, Tail = t, Colors = Argb(colors), Spread = Tile(mode) };
        }

        public static SKShader CreateTwoPointConicalGradient(SKPoint start, float startRadius, SKPoint end, float endRadius, SKColor[] colors, SKShaderTileMode mode) =>
            CreateTwoPointConicalGradient(start, startRadius, end, endRadius, colors, null, mode, SKMatrix.Identity);
        public static SKShader CreateTwoPointConicalGradient(SKPoint start, float startRadius, SKPoint end, float endRadius, SKColor[] colors, float[] colorPos, SKShaderTileMode mode) =>
            CreateTwoPointConicalGradient(start, startRadius, end, endRadius, colors, colorPos, mode, SKMatrix.Identity);
        public static SKShader CreateTwoPointConicalGradient(SKPoint start, float startRadius, SKPoint end, float endRadius, SKColor[] colors, float[] colorPos, SKShaderTileMode mode, SKMatrix localMatrix)
        {
            // tiny-skia's two-point gradient starts from a point; a start
            // radius is folded into the stop positions.
            float[] pos = Positions(colors?.Length ?? 0, colorPos);
            float k = endRadius > 0 ? Math.Max(0, Math.Min(1, startRadius / endRadius)) : 0;
            for (int i = 0; i < pos.Length; i++) pos[i] = k + pos[i] * (1 - k);
            return Radial(end, endRadius, start, colors, pos, mode, localMatrix);
        }

        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors) => CreateSweepGradient(center, colors, null, SKShaderTileMode.Clamp, 0, 360, SKMatrix.Identity);
        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors, float[] colorPos) => CreateSweepGradient(center, colors, colorPos, SKShaderTileMode.Clamp, 0, 360, SKMatrix.Identity);
        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors, float[] colorPos, SKMatrix localMatrix) => CreateSweepGradient(center, colors, colorPos, SKShaderTileMode.Clamp, 0, 360, localMatrix);
        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors, SKShaderTileMode tileMode, float startAngle, float endAngle) => CreateSweepGradient(center, colors, null, tileMode, startAngle, endAngle, SKMatrix.Identity);
        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors, float[] colorPos, SKShaderTileMode tileMode, float startAngle, float endAngle) => CreateSweepGradient(center, colors, colorPos, tileMode, startAngle, endAngle, SKMatrix.Identity);
        public static SKShader CreateSweepGradient(SKPoint center, SKColor[] colors, float[] colorPos, SKShaderTileMode tileMode, float startAngle, float endAngle, SKMatrix localMatrix)
        {
            float[] pos = Positions(colors?.Length ?? 0, colorPos);
            float[] t = new float[10 + pos.Length];
            t[0] = center.X; t[1] = center.Y; t[2] = startAngle; t[3] = endAngle;
            Put(t, 4, localMatrix);
            Array.Copy(pos, 0, t, 10, pos.Length);
            return new SKShader { Kind = 3, Tail = t, Colors = Argb(colors), Spread = Tile(tileMode) };
        }

        internal static SKShader Image(int[] px, int w, int h, SKShaderTileMode tmx, SKShaderTileMode tmy, int sampling, SKMatrix local)
        {
            float[] t = new float[8];
            t[0] = w; t[1] = h;
            Put(t, 2, local);
            return new SKShader { Kind = 4, Tail = t, Colors = new int[0], Spread = Tile(tmx), Pixels = px, Sampling = sampling };
        }

        public static SKShader CreateBitmap(SKBitmap src) => CreateBitmap(src, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.Identity);
        public static SKShader CreateBitmap(SKBitmap src, SKShaderTileMode tmx, SKShaderTileMode tmy) => CreateBitmap(src, tmx, tmy, SKMatrix.Identity);
        public static SKShader CreateBitmap(SKBitmap src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKMatrix localMatrix)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            return Image(src.Px, src.Width, src.Height, tmx, tmy, -1, localMatrix);
        }
        public static SKShader CreateImage(SKImage src) => CreateImage(src, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.Identity);
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy) => CreateImage(src, tmx, tmy, SKMatrix.Identity);
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKSamplingOptions sampling) => Image(src.Px, src.Width, src.Height, tmx, tmy, sampling.Quality, SKMatrix.Identity);
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKFilterQuality quality) => Image(src.Px, src.Width, src.Height, tmx, tmy, quality == SKFilterQuality.None ? 0 : 1, SKMatrix.Identity);
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKMatrix localMatrix)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            return Image(src.Px, src.Width, src.Height, tmx, tmy, -1, localMatrix);
        }
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKSamplingOptions sampling, SKMatrix localMatrix) => Image(src.Px, src.Width, src.Height, tmx, tmy, sampling.Quality, localMatrix);
        public static SKShader CreateImage(SKImage src, SKShaderTileMode tmx, SKShaderTileMode tmy, SKFilterQuality quality, SKMatrix localMatrix) => Image(src.Px, src.Width, src.Height, tmx, tmy, quality == SKFilterQuality.None ? 0 : 1, localMatrix);

        /// <summary>Perlin noise as SVG feTurbulence defines it (Skia's algorithm).</summary>
        static SKShader Noise(bool fractal, float fx, float fy, int octaves, float seed, float tw, float th) =>
            new SKShader { Kind = 5, NoiseSpec = new float[] { fractal ? 1 : 0, fx, fy, Math.Max(0, Math.Min(255, octaves)), seed, tw, th } };
        public static SKShader CreatePerlinNoiseFractalNoise(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed) => Noise(true, baseFrequencyX, baseFrequencyY, numOctaves, seed, 0, 0);
        public static SKShader CreatePerlinNoiseFractalNoise(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed, SKPointI tileSize) => Noise(true, baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize.X, tileSize.Y);
        public static SKShader CreatePerlinNoiseFractalNoise(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed, SKSizeI tileSize) => Noise(true, baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize.Width, tileSize.Height);
        public static SKShader CreatePerlinNoiseTurbulence(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed) => Noise(false, baseFrequencyX, baseFrequencyY, numOctaves, seed, 0, 0);
        public static SKShader CreatePerlinNoiseTurbulence(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed, SKPointI tileSize) => Noise(false, baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize.X, tileSize.Y);
        public static SKShader CreatePerlinNoiseTurbulence(float baseFrequencyX, float baseFrequencyY, int numOctaves, float seed, SKSizeI tileSize) => Noise(false, baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize.Width, tileSize.Height);
        public static SKShader CreatePerlinNoiseImprovedNoise(float baseFrequencyX, float baseFrequencyY, int numOctaves, float z) => Noise(true, baseFrequencyX, baseFrequencyY, numOctaves, z, 0, 0);

        /// <summary>Two shaders blended per pixel (A = destination, B = source).</summary>
        public static SKShader CreateCompose(SKShader shaderA, SKShader shaderB) => CreateBlend(SKBlendMode.SrcOver, shaderA, shaderB);
        public static SKShader CreateCompose(SKShader shaderA, SKShader shaderB, SKBlendMode mode) => CreateBlend(mode, shaderA, shaderB);
        public static SKShader CreateBlend(SKBlendMode mode, SKShader shaderA, SKShader shaderB)
        {
            if (shaderA == null) throw new ArgumentNullException(nameof(shaderA));
            if (shaderB == null) throw new ArgumentNullException(nameof(shaderB));
            return new SKShader { Kind = 7, A = shaderA, B = shaderB, Mode = mode };
        }
        public static SKShader CreateBlend(SKBlender blender, SKShader shaderA, SKShader shaderB)
        {
            if (blender?.Effect != null)
            {
                SKShader s = CreateBlend(SKBlendMode.SrcOver, shaderA, shaderB);
                s.Effect = blender.Effect; s.Uniforms = blender.Uniforms;
                return s;
            }
            return CreateBlend(blender?.Mode ?? SKBlendMode.SrcOver, shaderA, shaderB);
        }
        internal static SKShader Runtime(SKRuntimeEffect effect, float[] uniforms, SKShader[] kids, SKMatrix local) =>
            new SKShader { Kind = 6, Effect = effect, Uniforms = uniforms, Kids = kids, Local = local };

        public static SKShader CreateColorFilter(SKShader shader, SKColorFilter filter)
        {
            if (shader == null || filter == null) return shader;
            SKShader s = (SKShader)shader.MemberwiseClone();
            if (shader.Kind >= 5 || !filter.IsMatrix) { s.Filter = filter; return s; }
            if (s.Kind == 0) s.Solid = SKColorFilter.Apply(filter.Matrix, s.Solid);
            else if (s.Colors != null)
            {
                s.Colors = (int[])s.Colors.Clone();
                for (int i = 0; i < s.Colors.Length; i++) s.Colors[i] = unchecked((int)(uint)SKColorFilter.Apply(filter.Matrix, new SKColor((uint)s.Colors[i])));
            }
            if (s.Pixels != null) { s.Pixels = (int[])s.Pixels.Clone(); CanvasPal.ColorMatrix(s.Pixels, s.Pixels.Length, SKColorFilter.ToEngine(filter.Matrix)); }
            return s;
        }
        public static SKShader CreateLocalMatrix(SKShader shader, SKMatrix localMatrix) => shader?.WithLocalMatrix(localMatrix);

        public SKShader WithColorFilter(SKColorFilter filter) => CreateColorFilter(this, filter);
        public SKShader WithLocalMatrix(SKMatrix localMatrix)
        {
            SKShader s = (SKShader)MemberwiseClone();
            if (Kind >= 5) { s.Local = SKMatrix.Concat(localMatrix, Local); return s; }
            int at = Kind == 1 ? 4 : Kind == 2 ? 5 : Kind == 3 ? 4 : Kind == 4 ? 2 : -1;
            if (at < 0) return s;
            s.Tail = (float[])Tail.Clone();
            float[] cur = { s.Tail[at], s.Tail[at + 1], s.Tail[at + 2], s.Tail[at + 3], s.Tail[at + 4], s.Tail[at + 5] };
            SKMatrix existing = new SKMatrix(cur[0], cur[2], cur[4], cur[1], cur[3], cur[5], 0, 0, 1);
            Put(s.Tail, at, SKMatrix.Concat(localMatrix, existing));
            return s;
        }
    }

    /// <summary>Path effects, applied by the engine to the path before it is
    /// filled or stroked (rustclr-canvas effects.rs). A plain dash keeps the
    /// engine's dasher (exact caps); every other effect, and combinations,
    /// turn curves into short lines first.</summary>
    public sealed class SKPathEffect : SKObject
    {
        internal float[] Dash;
        internal float Phase;
        internal float[] Spec;
        SKPathEffect() { }

        internal bool IsDashOnly => Dash != null && Spec[0] == 1;

        static float[] Join(float kind, float[] a, float[] b)
        {
            float[] r = new float[1 + a.Length + b.Length];
            r[0] = kind;
            Array.Copy(a, 0, r, 1, a.Length);
            Array.Copy(b, 0, r, 1 + a.Length, b.Length);
            return r;
        }
        static float[] WithPath(float[] head, SKPath path)
        {
            float[] c = path?.Commands ?? new float[0];
            float[] r = new float[head.Length + 1 + c.Length];
            Array.Copy(head, r, head.Length);
            r[head.Length] = c.Length;
            Array.Copy(c, 0, r, head.Length + 1, c.Length);
            return r;
        }
        static float[] M(SKMatrix m) => m.ToXf();

        /// <summary>The effect applied to a command stream: the new stream and
        /// the stroke width a 2D line effect asks for (or -1).</summary>
        internal float[] Apply(float[] path, out float strokeWidth)
        {
            float[] r = CanvasPal.PathEffect(path, Spec);
            strokeWidth = r.Length > 0 ? r[0] : -1;
            float[] c = new float[Math.Max(0, r.Length - 1)];
            if (c.Length > 0) Array.Copy(r, 1, c, 0, c.Length);
            return c;
        }

        public static SKPathEffect CreateDash(float[] intervals, float phase)
        {
            if (intervals == null) throw new ArgumentNullException(nameof(intervals));
            if (intervals.Length % 2 != 0) throw new ArgumentException("The intervals must have an even number of entries.", nameof(intervals));
            float[] spec = new float[3 + intervals.Length];
            spec[0] = 1; spec[1] = phase; spec[2] = intervals.Length;
            Array.Copy(intervals, 0, spec, 3, intervals.Length);
            return new SKPathEffect { Dash = (float[])intervals.Clone(), Phase = phase, Spec = spec };
        }
        public static SKPathEffect CreateCompose(SKPathEffect outer, SKPathEffect inner)
        {
            if (outer == null) return inner;
            if (inner == null) return outer;
            return new SKPathEffect { Spec = Join(8, outer.Spec, inner.Spec) };
        }
        public static SKPathEffect CreateSum(SKPathEffect first, SKPathEffect second)
        {
            if (first == null) return second;
            if (second == null) return first;
            return new SKPathEffect { Spec = Join(9, first.Spec, second.Spec) };
        }
        public static SKPathEffect CreateDiscrete(float segLength, float deviation, uint seedAssist = 0) => new SKPathEffect { Spec = new float[] { 3, segLength, deviation, seedAssist } };
        public static SKPathEffect CreateCorner(float radius) => radius <= 0 ? null : new SKPathEffect { Spec = new float[] { 2, radius } };
        public static SKPathEffect Create1DPath(SKPath path, float advance, float phase, SKPath1DPathEffectStyle style)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return advance <= 0 ? null : new SKPathEffect { Spec = WithPath(new float[] { 4, advance, phase, (int)style }, path) };
        }
        public static SKPathEffect Create2DLine(float width, SKMatrix matrix)
        {
            float[] m = M(matrix);
            return new SKPathEffect { Spec = new float[] { 5, width, m[0], m[1], m[2], m[3], m[4], m[5] } };
        }
        public static SKPathEffect Create2DPath(SKMatrix matrix, SKPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            float[] m = M(matrix);
            return new SKPathEffect { Spec = WithPath(new float[] { 6, m[0], m[1], m[2], m[3], m[4], m[5] }, path) };
        }
        public static SKPathEffect CreateTrim(float start, float stop) => CreateTrim(start, stop, SKTrimPathEffectMode.Normal);
        public static SKPathEffect CreateTrim(float start, float stop, SKTrimPathEffectMode mode) => new SKPathEffect { Spec = new float[] { 7, start, stop, (int)mode } };
    }

    /// <summary>A colour filter as a 4x5 Skia colour matrix (row-major, the
    /// translation column in 0..1).</summary>
    public sealed class SKColorFilter : SKObject
    {
        public const int ColorMatrixSize = 20;
        public const int TableMaxLength = 256;
        internal float[] Matrix;
        internal byte[] Tables;              // 4 x 256: A, R, G, B
        internal SKRuntimeEffect Effect;     // runtime colour filter
        internal float[] Uniforms;
        internal SKColorFilter Outer, Inner; // a composition with a non-matrix part
        SKBlendMode? blend;                  // a colour blended over the pixels
        SKColor blendColor;
        SKColorFilter(float[] m) { Matrix = m; }
        SKColorFilter() { }

        /// <summary>A plain colour matrix (applied while building the paint);
        /// other filters run on the drawn pixels.</summary>
        internal bool IsMatrix => Matrix != null;

        /// <summary>Applies the filter to premultiplied pixels in place.</summary>
        internal void ApplyTo(int[] px, int count)
        {
            if (Matrix != null) { CanvasPal.ColorMatrix(px, count, ToEngine(Matrix)); return; }
            if (Tables != null) { CanvasPal.ColorTable(px, count, Tables); return; }
            if (blend != null)
            {
                CanvasPal.Fill(px, count, 1, new float[] { 7, 0, 0, count, 1 }, false, null, new float[] { 0, 0, (int)blend, 0, 1, 1 }, new int[] { unchecked((int)(uint)blendColor) }, null, null);
                return;
            }
            if (Effect != null)
            {
                string err = CanvasPal.SkslFilter(Effect.Id, px, count, Uniforms ?? new float[0]);
                if (err != null) throw new InvalidOperationException("SkSL colour filter: " + err);
                return;
            }
            Inner?.ApplyTo(px, count);
            Outer?.ApplyTo(px, count);
        }

        /// <summary>One colour through the filter.</summary>
        internal SKColor Filter(SKColor c)
        {
            if (Matrix != null) return Apply(Matrix, c);
            int[] one = { CanvasPal.Premul((uint)c) };
            ApplyTo(one, 1);
            return new SKColor(CanvasPal.Unpremul(one[0]));
        }

        internal static SKColorFilter Runtime(SKRuntimeEffect effect, float[] uniforms) => new SKColorFilter { Effect = effect, Uniforms = uniforms };

        static float[] Identity() => new float[] { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0 };

        public static SKColorFilter CreateColorMatrix(float[] matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            if (matrix.Length != 20) throw new ArgumentException("Matrix must have a length of 20.", nameof(matrix));
            return new SKColorFilter((float[])matrix.Clone());
        }

        public static SKColorFilter CreateBlendMode(SKColor c, SKBlendMode mode)
        {
            float r = c.Red / 255f, g = c.Green / 255f, b = c.Blue / 255f, a = c.Alpha / 255f;
            switch (mode)
            {
                // these are colour matrices (which work on colours without their alpha)
                case SKBlendMode.SrcIn:
                    return new SKColorFilter(new float[] { 0, 0, 0, 0, r, 0, 0, 0, 0, g, 0, 0, 0, 0, b, 0, 0, 0, a, 0 });
                case SKBlendMode.SrcATop:
                    float keep = 1 - a;
                    return new SKColorFilter(new float[] { keep, 0, 0, 0, a * r, 0, keep, 0, 0, a * g, 0, 0, keep, 0, a * b, 0, 0, 0, 1, 0 });
                case SKBlendMode.Modulate:
                    return new SKColorFilter(new float[] { r, 0, 0, 0, 0, 0, g, 0, 0, 0, 0, 0, b, 0, 0, 0, 0, 0, a, 0 });
                case SKBlendMode.Dst:
                    return new SKColorFilter(Identity());
                case SKBlendMode.Src:
                    return new SKColorFilter(new float[] { 0, 0, 0, 0, r, 0, 0, 0, 0, g, 0, 0, 0, 0, b, 0, 0, 0, 0, a });
                default:
                    return new SKColorFilter { blend = mode, blendColor = c };
            }
        }

        public static SKColorFilter CreateLighting(SKColor mul, SKColor add) => new SKColorFilter(new float[]
        {
            mul.Red / 255f, 0, 0, 0, add.Red / 255f,
            0, mul.Green / 255f, 0, 0, add.Green / 255f,
            0, 0, mul.Blue / 255f, 0, add.Blue / 255f,
            0, 0, 0, 1, 0,
        });

        public static SKColorFilter CreateCompose(SKColorFilter outer, SKColorFilter inner)
        {
            if (outer == null) return inner;
            if (inner == null) return outer;
            if (!outer.IsMatrix || !inner.IsMatrix) return new SKColorFilter { Outer = outer, Inner = inner };
            float[] o = outer.Matrix, i = inner.Matrix, r = new float[20];
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    float v = 0;
                    for (int k = 0; k < 4; k++) v += o[row * 5 + k] * i[k * 5 + col];
                    r[row * 5 + col] = v;
                }
                float t = o[row * 5 + 4];
                for (int k = 0; k < 4; k++) t += o[row * 5 + k] * i[k * 5 + 4];
                r[row * 5 + 4] = t;
            }
            return new SKColorFilter(r);
        }

        public static SKColorFilter CreateLerp(float weight, SKColorFilter filter0, SKColorFilter filter1)
        {
            if (filter0 != null && !filter0.IsMatrix || filter1 != null && !filter1.IsMatrix) return weight < 0.5f ? filter0 : filter1;
            float[] a = filter0?.Matrix ?? Identity(), b = filter1?.Matrix ?? Identity(), r = new float[20];
            for (int k = 0; k < 20; k++) r[k] = a[k] + (b[k] - a[k]) * weight;
            return new SKColorFilter(r);
        }

        public static SKColorFilter CreateSrgbToLinearGamma() => new SKColorFilter(Identity());
        public static SKColorFilter CreateLinearToSrgbGamma() => new SKColorFilter(Identity());
        public static SKColorFilter CreateLumaColor() => new SKColorFilter(new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.2126f, 0.7152f, 0.0722f, 0, 0 });
        public static SKColorFilter CreateTable(byte[] table) => CreateTable(table, table, table, table);
        public static SKColorFilter CreateTable(byte[] tableA, byte[] tableR, byte[] tableG, byte[] tableB)
        {
            byte[] t = new byte[1024];
            byte[][] all = { tableA, tableR, tableG, tableB };
            for (int k = 0; k < 4; k++)
            {
                byte[] src = all[k];
                if (src != null && src.Length < TableMaxLength) throw new ArgumentException("Table must have a length of 256.");
                for (int i = 0; i < 256; i++) t[k * 256 + i] = src == null ? (byte)i : src[i];
            }
            return new SKColorFilter { Tables = t };
        }
        public static SKColorFilter CreateHighContrast(bool grayscale, SKHighContrastConfigInvertStyle invertStyle, float contrast)
        {
            if (!grayscale) return new SKColorFilter(Identity());
            return new SKColorFilter(new float[] { 0.2126f, 0.7152f, 0.0722f, 0, 0, 0.2126f, 0.7152f, 0.0722f, 0, 0, 0.2126f, 0.7152f, 0.0722f, 0, 0, 0, 0, 0, 1, 0 });
        }

        internal static SKColor Apply(float[] m, SKColor c)
        {
            float[] v = { c.Red / 255f, c.Green / 255f, c.Blue / 255f, c.Alpha / 255f };
            float[] o = new float[4];
            for (int row = 0; row < 4; row++)
                o[row] = Math.Max(0, Math.Min(1, m[row * 5] * v[0] + m[row * 5 + 1] * v[1] + m[row * 5 + 2] * v[2] + m[row * 5 + 3] * v[3] + m[row * 5 + 4]));
            return new SKColor((byte)Math.Round(o[0] * 255), (byte)Math.Round(o[1] * 255), (byte)Math.Round(o[2] * 255), (byte)Math.Round(o[3] * 255));
        }

        /// <summary>Skia's 4x5 (column vectors) -> the engine's 5x5 (row vectors).</summary>
        internal static float[] ToEngine(float[] m)
        {
            float[] e = new float[25];
            for (int col = 0; col < 4; col++)
            {
                for (int row = 0; row < 4; row++) e[row * 5 + col] = m[col * 5 + row];
                e[20 + col] = m[col * 5 + 4];
            }
            e[24] = 1;
            return e;
        }
    }

    public sealed class SKMaskFilter : SKObject
    {
        public const int TableMaxLength = 256;
        internal float Sigma;
        internal SKBlurStyle Style;
        internal bool RespectCtm = true;
        SKMaskFilter() { }
        public static float ConvertRadiusToSigma(float radius) => radius > 0 ? 0.57735f * radius + 0.5f : 0f;
        public static float ConvertSigmaToRadius(float sigma) => sigma > 0.5f ? (sigma - 0.5f) / 0.57735f : 0f;
        public static SKMaskFilter CreateBlur(SKBlurStyle blurStyle, float sigma) => new SKMaskFilter { Sigma = sigma, Style = blurStyle };
        public static SKMaskFilter CreateBlur(SKBlurStyle blurStyle, float sigma, bool respectCTM) => new SKMaskFilter { Sigma = sigma, Style = blurStyle, RespectCtm = respectCTM };
        public static SKMaskFilter CreateTable(byte[] table) => new SKMaskFilter();
        public static SKMaskFilter CreateGamma(float gamma) => new SKMaskFilter();
        public static SKMaskFilter CreateClip(byte min, byte max) => new SKMaskFilter();
    }

    /// <summary>Image filters: blur, drop shadow, offset and colour filter are
    /// applied; the others pass the image through (a documented limit).</summary>
    public sealed class SKImageFilter : SKObject
    {
        /// <summary>What was drawn shows next to its shadow.</summary>
        internal bool KeepsSource => Kind == K.Shadow;
        internal enum K { Pass, Blur, Shadow, ShadowOnly, Offset, Color, Dilate, Erode, Merge, Blend, Matrix }
        internal SKImageFilter Second;
        internal SKBlendMode BlendMode;
        internal SKMatrix Transform;
        internal K Kind;
        internal float A, B, C, D;
        internal SKColor Color;
        internal SKColorFilter ColorFilter;
        internal SKImageFilter Input;
        SKImageFilter() { }

        static SKImageFilter Pass(SKImageFilter input = null) => new SKImageFilter { Kind = K.Pass, Input = input };

        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY) => CreateBlur(sigmaX, sigmaY, null);
        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY, SKImageFilter input) => new SKImageFilter { Kind = K.Blur, A = sigmaX, B = sigmaY, Input = input };
        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY, SKImageFilter input, SKRect cropRect) => CreateBlur(sigmaX, sigmaY, input);
        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY, SKShaderTileMode tileMode) => CreateBlur(sigmaX, sigmaY, null);
        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY, SKShaderTileMode tileMode, SKImageFilter input) => CreateBlur(sigmaX, sigmaY, input);
        public static SKImageFilter CreateBlur(float sigmaX, float sigmaY, SKShaderTileMode tileMode, SKImageFilter input, SKRect cropRect) => CreateBlur(sigmaX, sigmaY, input);
        public static SKImageFilter CreateDropShadow(float dx, float dy, float sigmaX, float sigmaY, SKColor color) => CreateDropShadow(dx, dy, sigmaX, sigmaY, color, null);
        public static SKImageFilter CreateDropShadow(float dx, float dy, float sigmaX, float sigmaY, SKColor color, SKImageFilter input) => new SKImageFilter { Kind = K.Shadow, A = dx, B = dy, C = sigmaX, D = sigmaY, Color = color, Input = input };
        public static SKImageFilter CreateDropShadow(float dx, float dy, float sigmaX, float sigmaY, SKColor color, SKImageFilter input, SKRect cropRect) => CreateDropShadow(dx, dy, sigmaX, sigmaY, color, input);
        public static SKImageFilter CreateDropShadowOnly(float dx, float dy, float sigmaX, float sigmaY, SKColor color) => CreateDropShadowOnly(dx, dy, sigmaX, sigmaY, color, null);
        public static SKImageFilter CreateDropShadowOnly(float dx, float dy, float sigmaX, float sigmaY, SKColor color, SKImageFilter input) => new SKImageFilter { Kind = K.ShadowOnly, A = dx, B = dy, C = sigmaX, D = sigmaY, Color = color, Input = input };
        public static SKImageFilter CreateDropShadowOnly(float dx, float dy, float sigmaX, float sigmaY, SKColor color, SKImageFilter input, SKRect cropRect) => CreateDropShadowOnly(dx, dy, sigmaX, sigmaY, color, input);
        public static SKImageFilter CreateOffset(float radiusX, float radiusY) => CreateOffset(radiusX, radiusY, null);
        public static SKImageFilter CreateOffset(float radiusX, float radiusY, SKImageFilter input) => new SKImageFilter { Kind = K.Offset, A = radiusX, B = radiusY, Input = input };
        public static SKImageFilter CreateOffset(float radiusX, float radiusY, SKImageFilter input, SKRect cropRect) => CreateOffset(radiusX, radiusY, input);
        public static SKImageFilter CreateColorFilter(SKColorFilter cf) => CreateColorFilter(cf, null);
        public static SKImageFilter CreateColorFilter(SKColorFilter cf, SKImageFilter input) => new SKImageFilter { Kind = K.Color, ColorFilter = cf, Input = input };
        public static SKImageFilter CreateColorFilter(SKColorFilter cf, SKImageFilter input, SKRect cropRect) => CreateColorFilter(cf, input);
        public static SKImageFilter CreateCompose(SKImageFilter outer, SKImageFilter inner)
        {
            if (outer == null) return inner;
            SKImageFilter o = (SKImageFilter)outer.MemberwiseClone();
            o.Input = o.Input == null ? inner : CreateCompose(o.Input, inner);
            return o;
        }
        public static SKImageFilter CreateMerge(SKImageFilter first, SKImageFilter second) => new SKImageFilter { Kind = K.Merge, Input = first, Second = second };
        public static SKImageFilter CreateMerge(SKImageFilter first, SKImageFilter second, SKRect cropRect) => CreateMerge(first, second);
        public static SKImageFilter CreateMerge(SKImageFilter[] filters)
        {
            if (filters == null || filters.Length == 0) return null;
            SKImageFilter r = filters[0];
            for (int i = 1; i < filters.Length; i++) r = CreateMerge(r, filters[i]);
            return filters.Length == 1 ? CreateMerge(r, null) : r;
        }
        public static SKImageFilter CreateDilate(float radiusX, float radiusY) => CreateDilate(radiusX, radiusY, null);
        public static SKImageFilter CreateDilate(float radiusX, float radiusY, SKImageFilter input) => new SKImageFilter { Kind = K.Dilate, A = radiusX, B = radiusY, Input = input };
        public static SKImageFilter CreateDilate(int radiusX, int radiusY) => CreateDilate((float)radiusX, radiusY, null);
        public static SKImageFilter CreateErode(float radiusX, float radiusY) => CreateErode(radiusX, radiusY, null);
        public static SKImageFilter CreateErode(float radiusX, float radiusY, SKImageFilter input) => new SKImageFilter { Kind = K.Erode, A = radiusX, B = radiusY, Input = input };
        public static SKImageFilter CreateErode(int radiusX, int radiusY) => CreateErode((float)radiusX, radiusY, null);
        public static SKImageFilter CreateMatrix(SKMatrix matrix) => new SKImageFilter { Kind = K.Matrix, Transform = matrix };
        public static SKImageFilter CreateMatrix(SKMatrix matrix, SKSamplingOptions sampling, SKImageFilter input) => new SKImageFilter { Kind = K.Matrix, Transform = matrix, Input = input };
        public static SKImageFilter CreateTile(SKRect src, SKRect dst) => Pass();
        public static SKImageFilter CreateTile(SKRect src, SKRect dst, SKImageFilter input) => Pass(input);
        public static SKImageFilter CreateBlendMode(SKBlendMode mode, SKImageFilter background) => CreateBlendMode(mode, background, null);
        public static SKImageFilter CreateBlendMode(SKBlendMode mode, SKImageFilter background, SKImageFilter foreground) =>
            new SKImageFilter { Kind = K.Blend, BlendMode = mode, Input = background, Second = foreground };

        /// <summary>Applies the filter chain to a layer (premultiplied pixels) in place.</summary>
        /// <param name="scale">Of the canvas: sizes of the filter are in its units.</param>
        /// <param name="device">Pixels per unit of a page drawn as pixels, else 1.</param>
        internal void Apply(int[] layer, int w, int h, float scale, float device = 1)
        {
            if (Kind == K.Merge || Kind == K.Blend)
            {
                // two inputs from the same source, combined
                int[] first = (int[])layer.Clone(), second = (int[])layer.Clone();
                Input?.Apply(first, w, h, scale, device);
                Second?.Apply(second, w, h, scale, device);
                int mode = Kind == K.Merge ? 3 : (int)BlendMode;
                CanvasPal.DrawImage(first, w, h, second, w, h, new float[] { 0, 0, w, h, 0, 0, w, h }, null, 1, 0, mode, null);
                Array.Copy(first, layer, layer.Length);
                return;
            }
            Input?.Apply(layer, w, h, scale, device);
            switch (Kind)
            {
                case K.Dilate:
                case K.Erode:
                    CanvasPal.Morphology(layer, w, h, (int)Math.Round(A * scale), (int)Math.Round(B * scale), Kind == K.Dilate);
                    break;
                case K.Matrix:
                    {
                        int[] src = (int[])layer.Clone();
                        Array.Clear(layer, 0, layer.Length);
                        CanvasPal.DrawImage(layer, w, h, src, w, h, new float[] { 0, 0, w, h, 0, 0, w, h },
                            new SKMatrix(Transform.ScaleX, Transform.SkewX, Transform.TransX * device, Transform.SkewY, Transform.ScaleY, Transform.TransY * device, 0, 0, 1).ToXf(), 1, 1, 3, null);
                        break;
                    }
                case K.Blur:
                    CanvasPal.Blur(layer, w, h, A * scale, B * scale);
                    break;
                case K.Offset:
                    Shift(layer, w, h, (int)Math.Round(A * scale), (int)Math.Round(B * scale));
                    break;
                case K.Color:
                    ColorFilter?.ApplyTo(layer, layer.Length);
                    break;
                case K.Shadow:
                case K.ShadowOnly:
                    {
                        int[] shadow = (int[])layer.Clone();
                        float r = Color.Red / 255f, g = Color.Green / 255f, b = Color.Blue / 255f, a = Color.Alpha / 255f;
                        CanvasPal.ColorMatrix(shadow, shadow.Length, new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, r, g, b, a, 0, 0, 0, 0, 0, 1 });
                        CanvasPal.Blur(shadow, w, h, C * scale, D * scale);
                        Shift(shadow, w, h, (int)Math.Round(A * scale), (int)Math.Round(B * scale));
                        if (Kind == K.Shadow)
                            CanvasPal.DrawImage(shadow, w, h, layer, w, h, new float[] { 0, 0, w, h, 0, 0, w, h }, null, 1, 0, 3, null);
                        Array.Copy(shadow, layer, layer.Length);
                        break;
                    }
            }
        }

        /// <summary>How far outside a shape the filter draws; infinite when
        /// it moves things about.</summary>
        internal float Reach(float scale)
        {
            float own = Kind switch
            {
                K.Blur => 3 * Math.Max(A, B),
                K.Shadow or K.ShadowOnly => 3 * Math.Max(C, D) + Math.Max(Math.Abs(A), Math.Abs(B)),
                K.Offset => Math.Max(Math.Abs(A), Math.Abs(B)),
                K.Dilate => Math.Max(A, B),
                K.Matrix => float.PositiveInfinity,
                _ => 0,
            };
            return own * scale + 1 + Math.Max(Input?.Reach(scale) ?? 0, Second?.Reach(scale) ?? 0);
        }

        static void Shift(int[] px, int w, int h, int dx, int dy)
        {
            if (dx == 0 && dy == 0) return;
            int[] src = (int[])px.Clone();
            Array.Clear(px, 0, px.Length);
            CanvasPal.CopyRect(src, w, h, px, w, h, Math.Max(0, -dx), Math.Max(0, -dy), w, h, Math.Max(0, dx), Math.Max(0, dy));
        }
    }

    /// <summary>A blend mode, or a runtime blender (SkSL, also used for the
    /// arithmetic blender) applied to the drawn pixels.</summary>
    public sealed class SKBlender : SKObject
    {
        internal SKBlendMode Mode = SKBlendMode.SrcOver;
        internal SKRuntimeEffect Effect;
        internal float[] Uniforms;
        SKBlender() { }
        internal static SKBlender Runtime(SKRuntimeEffect effect, float[] uniforms) => new SKBlender { Effect = effect, Uniforms = uniforms };
        public static SKBlender CreateBlendMode(SKBlendMode mode) => new SKBlender { Mode = mode };

        static SKRuntimeEffect arithmetic;
        const string ArithmeticSksl =
            "uniform float4 k; uniform float pm;\n" +
            "half4 main(half4 src, half4 dst) {\n" +
            "  half4 c = saturate(k.x * src * dst + k.y * src + k.z * dst + k.w);\n" +
            "  if (pm != 0) c.rgb = min(c.rgb, c.a);\n" +
            "  return c;\n}";
        public static SKBlender CreateArithmetic(float k1, float k2, float k3, float k4, bool enforcePMColor)
        {
            arithmetic ??= SKRuntimeEffect.CreateBlender(ArithmeticSksl, out _);
            return Runtime(arithmetic, new float[] { k1, k2, k3, k4, enforcePMColor ? 1 : 0 });
        }
    }
}
