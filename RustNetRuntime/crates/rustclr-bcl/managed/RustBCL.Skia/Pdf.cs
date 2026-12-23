using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SkiaSharp
{
    /// <summary>One clip on top of another, in device space. A canvas keeps the
    /// innermost; restoring goes back to an earlier one.</summary>
    internal sealed class PdfClip
    {
        internal PdfClip Parent;
        internal SKRect Rect;       // used when Path is null
        internal string Path;
        internal bool EvenOdd;
    }

    /// <summary>
    /// The objects of a PDF file. Pages, pictures, fonts and graphics states
    /// are shared through here: a picture drawn on every page is stored once,
    /// and a font holds the glyphs that all pages use.
    /// </summary>
    internal sealed class PdfWriter
    {
        readonly List<byte[]> objects = new List<byte[]>();
        readonly Dictionary<string, int> same = new Dictionary<string, int>();
        readonly Dictionary<int, PdfFont> fonts = new Dictionary<int, PdfFont>();
        readonly Dictionary<string, int> pictures = new Dictionary<string, int>();
        internal readonly float RasterScale;
        internal readonly int JpegQuality;

        internal PdfWriter(float rasterScale, int jpegQuality) { RasterScale = rasterScale; JpegQuality = jpegQuality; }

        internal int Count => objects.Count;
        internal int Add(string text) => Add(Encoding.Latin1.GetBytes(text));
        internal int Add(byte[] body) { objects.Add(body); return objects.Count; }
        internal int Reserve() { objects.Add(null); return objects.Count; }
        internal void Set(int id, string text) => objects[id - 1] = Encoding.Latin1.GetBytes(text);
        internal void Set(int id, byte[] body) => objects[id - 1] = body;

        /// <summary>An object that may be needed again with the same text.</summary>
        internal int Shared(string text)
        {
            if (!same.TryGetValue(text, out int id)) same[text] = id = Add(text);
            return id;
        }

        internal static byte[] Stream(string dict, byte[] data, bool deflate = true)
        {
            if (deflate) { data = CanvasPal.Zlib(data); dict += " /Filter /FlateDecode"; }
            byte[] head = Encoding.ASCII.GetBytes("<< " + dict + " /Length " + data.Length + " >>\nstream\n");
            byte[] tail = Encoding.ASCII.GetBytes("\nendstream");
            byte[] r = new byte[head.Length + data.Length + tail.Length];
            Array.Copy(head, r, head.Length);
            Array.Copy(data, 0, r, head.Length, data.Length);
            Array.Copy(tail, 0, r, head.Length + data.Length, tail.Length);
            return r;
        }
        internal static byte[] Stream(string dict, string text) => Stream(dict, Encoding.Latin1.GetBytes(text));

        internal static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        internal static string F(params float[] v)
        {
            StringBuilder b = new StringBuilder();
            foreach (float x in v) { if (b.Length > 0) b.Append(' '); b.Append(F(x)); }
            return b.ToString();
        }
        /// <summary>A matrix in PDF's order; it may be small, so more decimals.</summary>
        internal static string M(SKMatrix m)
        {
            float[] x = m.ToXf();
            StringBuilder b = new StringBuilder();
            foreach (float v in x) { if (b.Length > 0) b.Append(' '); b.Append(v.ToString("0.########", CultureInfo.InvariantCulture)); }
            return b.ToString();
        }

        internal static string Text(string s)
        {
            if (s == null) return "()";
            bool ascii = true;
            foreach (char ch in s) if (ch > 126 || ch < 32) ascii = false;
            if (ascii) return "(" + s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";
            StringBuilder b = new StringBuilder("<FEFF");
            foreach (char ch in s) b.Append(((int)ch).ToString("X4"));
            return b.Append('>').ToString();
        }
        internal static string Date(DateTime d) => "(D:" + d.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z)";

        internal PdfFont Font(int id)
        {
            if (!fonts.TryGetValue(id, out PdfFont f)) fonts[id] = f = new PdfFont(id, this);
            return f;
        }

        /// <summary>An image object for premultiplied pixels.</summary>
        internal int Picture(int[] px, int w, int h, bool smooth)
        {
            string key = CanvasPal.PictureKey(px) + " " + w + " " + h + " " + smooth;
            if (pictures.TryGetValue(key, out int id)) return id;
            string size = "/Type /XObject /Subtype /Image /Width " + w + " /Height " + h + " /BitsPerComponent 8";
            string more = smooth ? " /Interpolate true" : "";
            byte[] alpha = CanvasPal.Plane(px, true);
            if (alpha != null) more += " /SMask " + Add(Stream(size + more + " /ColorSpace /DeviceGray", alpha)) + " 0 R";
            byte[] rgb = CanvasPal.Plane(px, false);
            byte[] packed = null;
            if (alpha == null && JpegQuality <= 100)
            {
                int[] argb = new int[px.Length];
                CanvasPal.ToArgb(px, argb, argb.Length);
                packed = CanvasPal.ImageEncode(argb, w, h, (int)SKEncodedImageFormat.Jpeg, Math.Max(1, JpegQuality));
            }
            id = packed != null
                ? Add(Stream(size + more + " /ColorSpace /DeviceRGB /Filter /DCTDecode", packed, false))
                : Add(Stream(size + more + " /ColorSpace /DeviceRGB", rgb));
            return pictures[key] = id;
        }

        /// <summary>The whole file.</summary>
        internal byte[] Finish(int catalog, int info)
        {
            foreach (PdfFont f in fonts.Values) f.Finish();
            MemoryStream ms = new MemoryStream();
            void Put(string s) { byte[] b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
            Put("%PDF-1.4\n"); ms.Write(new byte[] { 37, 0xE2, 0xE3, 0xCF, 0xD3, 10 }, 0, 6);
            long[] offsets = new long[objects.Count];
            for (int i = 0; i < objects.Count; i++)
            {
                offsets[i] = ms.Position;
                Put((i + 1) + " 0 obj\n");
                byte[] body = objects[i] ?? Encoding.ASCII.GetBytes("null");
                ms.Write(body, 0, body.Length);
                Put("\nendobj\n");
            }
            long xref = ms.Position;
            Put("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
            foreach (long o in offsets) Put(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Put("trailer\n<< /Size " + (objects.Count + 1) + " /Root " + catalog + " 0 R /Info " + info + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            return ms.ToArray();
        }
    }

    /// <summary>A font in the file: written by glyph number (Identity-H), with
    /// the characters the glyphs stand for beside it, so that the text can be
    /// searched and copied.</summary>
    internal sealed class PdfFont
    {
        readonly int id;
        readonly PdfWriter file;
        readonly Dictionary<int, string> used = new Dictionary<int, string>();
        readonly Dictionary<int, float> widths = new Dictionary<int, float>();
        internal readonly int Object;
        internal readonly bool TrueType, Usable;
        readonly int upem;

        internal PdfFont(int id, PdfWriter file)
        {
            this.id = id; this.file = file;
            upem = Math.Max(1, CanvasPal.Units(id)[0]);
            int kind = id < 0 ? 0 : CanvasPal.FontKind(id);
            TrueType = kind == 1;
            Usable = kind != 0;
            if (Usable) Object = file.Reserve();
        }

        /// <summary>The glyph's width in thousandths of the size, as the file has it.</summary>
        internal float Use(int glyph, string text)
        {
            if (!used.TryGetValue(glyph, out string had) || had == null) used[glyph] = text;
            if (!widths.TryGetValue(glyph, out float w))
            {
                w = (float)Math.Round(CanvasPal.GlyphAdvances(id, new[] { glyph })[0] * 1000.0 / upem, 2);
                widths[glyph] = w;
            }
            return w;
        }

        internal void Finish()
        {
            if (!Usable) return;
            int[] glyphs = new int[used.Count];
            int n = 0;
            foreach (int g in used.Keys) glyphs[n++] = g;
            Array.Sort(glyphs);
            string family = CanvasPal.FontFamily(id) ?? "Font";
            StringBuilder name = new StringBuilder();
            // six letters that tell this subset from another of the same font
            uint tag = 17;
            foreach (int g in glyphs) tag = tag * 31 + (uint)g;
            for (int i = 0; i < 6; i++) { name.Append((char)('A' + tag % 26)); tag /= 26; }
            name.Append('+');
            foreach (char c in family) if (c > ' ' && c < 127 && "()<>[]{}/%#".IndexOf(c) < 0) name.Append(c);

            byte[] data = TrueType ? CanvasPal.FontSubset(id, glyphs) : CanvasPal.FontTable(id, 0x43464620);
            int program = file.Add(TrueType
                ? PdfWriter.Stream("/Length1 " + data.Length, data)
                : PdfWriter.Stream("/Subtype /CIDFontType0C", data));
            int[] u = CanvasPal.Units(id);
            string E(int units) => PdfWriter.F(units * 1000f / upem);
            byte[] head = CanvasPal.FontTable(id, 0x68656164);
            string box = "0 " + E(u[2]) + " 1000 " + E(u[1]);
            if (head != null && head.Length >= 44)
            {
                int S(int at) => (short)(head[at] << 8 | head[at + 1]);
                box = E(S(36)) + " " + E(S(38)) + " " + E(S(40)) + " " + E(S(42));
            }
            int descriptor = file.Add("<< /Type /FontDescriptor /FontName /" + name + " /Flags " + (u[12] != 0 ? 5 : 4) +
                " /FontBBox [" + box + "] /ItalicAngle 0 /Ascent " + E(u[1]) + " /Descent " + E(u[2]) +
                " /CapHeight " + E(u[9]) + " /StemV " + (u[11] >= 600 ? 140 : 80) + (TrueType ? " /FontFile2 " : " /FontFile3 ") + program + " 0 R >>");
            StringBuilder w = new StringBuilder();
            foreach (int g in glyphs) w.Append(g).Append(" [").Append(PdfWriter.F(widths[g])).Append("] ");
            int descendant = file.Add("<< /Type /Font /Subtype /CIDFontType" + (TrueType ? "2" : "0") + " /BaseFont /" + name +
                " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor " + descriptor +
                " 0 R /DW 0 /W [" + w + "]" + (TrueType ? " /CIDToGIDMap /Identity" : "") + " >>");
            file.Set(Object, "<< /Type /Font /Subtype /Type0 /BaseFont /" + name + " /Encoding /Identity-H /DescendantFonts [" + descendant +
                " 0 R] /ToUnicode " + file.Add(PdfWriter.Stream("", Characters(glyphs))) + " 0 R >>");
        }

        string Characters(int[] glyphs)
        {
            // glyphs drawn by number only: the font knows a character for most
            List<int> unknown = new List<int>();
            foreach (int g in glyphs) if (used[g] == null) unknown.Add(g);
            if (unknown.Count > 0)
            {
                int[] ask = unknown.ToArray(), c = CanvasPal.GlyphCharacters(id, ask);
                for (int i = 0; i < ask.Length; i++) if (c[i] != 0) used[ask[i]] = char.ConvertFromUtf32(c[i]);
            }
            List<string> lines = new List<string>();
            foreach (int g in glyphs)
            {
                string t = used[g];
                if (string.IsNullOrEmpty(t)) continue;
                StringBuilder hex = new StringBuilder("<" + g.ToString("X4") + "> <");
                foreach (char ch in t) hex.Append(((int)ch).ToString("X4"));
                lines.Add(hex.Append(">\n").ToString());
            }
            StringBuilder b = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
                "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n" +
                "1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            for (int i = 0; i < lines.Count; i += 100)
            {
                int n = Math.Min(100, lines.Count - i);
                b.Append(n).Append(" beginbfchar\n");
                for (int k = 0; k < n; k++) b.Append(lines[i + k]);
                b.Append("endbfchar\n");
            }
            return b.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
        }
    }

    /// <summary>A stream of operators being written, and what it refers to: the
    /// page, a layer, or a part that was set aside to be drawn as a whole.</summary>
    internal sealed class PdfContent
    {
        internal readonly StringBuilder Text = new StringBuilder();
        internal readonly HashSet<int> Fonts = new HashSet<int>(), Forms = new HashSet<int>(), States = new HashSet<int>();
        internal readonly Dictionary<int, (SKMatrix matrix, string rest)> Patterns = new Dictionary<int, (SKMatrix, string)>();
        PdfClip open;
        bool any;
        string gs, fill, stroke, line;

        internal bool IsEmpty => Text.Length == 0;

        internal void Clip(PdfClip clip)
        {
            if (any && open == clip) return;
            Close();
            Text.Append("q\n");
            Write(clip);
            open = clip; any = true;
        }
        void Write(PdfClip clip)
        {
            if (clip == null) return;
            Write(clip.Parent);
            if (clip.Path != null) Text.Append(clip.Path).Append(clip.EvenOdd ? "W* n\n" : "W n\n");
            else Text.Append(PdfWriter.F(clip.Rect.Left, clip.Rect.Top, clip.Rect.Width, clip.Rect.Height)).Append(" re W n\n");
        }
        internal void Close()
        {
            if (any) Text.Append("Q\n");
            any = false; gs = fill = stroke = line = null;
        }

        internal void Paint(PdfInk ink)
        {
            void Now(ref string had, string want)
            {
                if (want == null || had == want) return;
                Text.Append(want).Append('\n');
                had = want;
            }
            string state = "/G" + ink.State + " gs";
            States.Add(ink.State);
            Now(ref gs, state); Now(ref fill, ink.Fill); Now(ref stroke, ink.Stroke); Now(ref line, ink.Line);
        }

        internal string Resources()
        {
            StringBuilder b = new StringBuilder("<<");
            void Put(string kind, char letter, IEnumerable<int> all)
            {
                bool first = true;
                List<int> ids = new List<int>(all);
                ids.Sort();
                foreach (int i in ids) { if (first) b.Append(" /").Append(kind).Append(" <<"); first = false; b.Append(" /").Append(letter).Append(i).Append(' ').Append(i).Append(" 0 R"); }
                if (!first) b.Append(" >>");
            }
            Put("Font", 'F', Fonts); Put("XObject", 'X', Forms); Put("ExtGState", 'G', States); Put("Pattern", 'P', Patterns.Keys);
            return b.Append(" >>").ToString();
        }

        /// <summary>Writes the patterns: their matrix leads to the space the
        /// stream starts in, which for a page has y going up.</summary>
        internal void Place(PdfWriter file, SKMatrix start)
        {
            foreach (var p in Patterns) file.Set(p.Key, "<< /Type /Pattern /PatternType 2 /Matrix [" + PdfWriter.M(SKMatrix.Concat(start, p.Value.matrix)) + "] " + p.Value.rest + " >>");
        }
    }

    /// <summary>What the next shape is painted with.</summary>
    internal struct PdfInk
    {
        internal int State;
        internal string Fill, Stroke, Line;
    }

    /// <summary>
    /// A page of a PDF, as a canvas draws it (<see cref="SKCanvas"/> hands its
    /// operations here): shapes become paths, gradients shadings, text glyphs
    /// of an embedded font. What PDF has no operator for (blurs and other
    /// filters, shaders with a program, sweep gradients) is drawn as pixels,
    /// for the area it covers only, at the document's raster resolution.
    /// Coordinates are points from the top left, y down.
    /// </summary>
    internal sealed class PdfPage
    {
        internal readonly PdfWriter File;
        internal readonly float Width, Height;
        readonly Stack<PdfContent> outer = new Stack<PdfContent>();
        PdfContent here = new PdfContent();
        internal readonly StringBuilder Annotations = new StringBuilder();
        internal readonly List<(string name, SKPoint at)> Destinations = new List<(string, SKPoint)>();

        internal PdfPage(PdfWriter file, float width, float height) { File = file; Width = width; Height = height; }

        internal SKRect Area => SKRect.Create(Width, Height);
        SKMatrix Up => new SKMatrix(1, 0, 0, 0, -1, Height, 0, 0, 1);

        // ---- the end of a page ----

        internal int Finish(int pages)
        {
            while (outer.Count > 0) PopLayer(null, 1, 3);
            here.Close();
            here.Place(File, Up);
            int contents = File.Add(PdfWriter.Stream("", PdfWriter.M(Up) + " cm\n" + here.Text));
            return File.Add("<< /Type /Page /Parent " + pages + " 0 R /MediaBox [0 0 " + PdfWriter.F(Width, Height) + "] /Group << /S /Transparency /CS /DeviceRGB >> /Resources " +
                here.Resources() + " /Contents " + contents + " 0 R" + (Annotations.Length > 0 ? " /Annots [" + Annotations + "]" : "") + " >>");
        }

        // ---- forms, masks and blending ----

        int Form(PdfContent c, string group = "/CS /DeviceRGB")
        {
            c.Close();
            c.Place(File, SKMatrix.Identity);
            return File.Add(PdfWriter.Stream("/Type /XObject /Subtype /Form /BBox [" + PdfWriter.F(-Width, -Height, 2 * Width, 2 * Height) + "] /Group << /S /Transparency /I true " + group + " >> /Resources " + c.Resources(), c.Text.ToString()));
        }

        static readonly string[] Modes =
        {
            null, null, null, "Normal", null, null, null, null, null, null, null, null,
            "Normal" /* Plus: PDF has nothing like it */, null, "Screen", "Overlay", "Darken", "Lighten",
            "ColorDodge", "ColorBurn", "HardLight", "SoftLight", "Difference", "Exclusion", "Multiply", "Hue", "Saturation", "Color", "Luminosity",
        };

        int State(float opacity, int mode, string mask = "/None") =>
            File.Shared("<< /Type /ExtGState /ca " + PdfWriter.F(opacity) + " /CA " + PdfWriter.F(opacity) + " /BM /" + (Modes[mode] ?? "Normal") + " /SMask " + mask + " >>");

        string AlphaOf(int form, bool inverse) =>
            "<< /Type /Mask /S /Alpha /G " + form + " 0 R" + (inverse ? " /TR " + File.Shared("<< /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>") + " 0 R" : "") + " >>";

        void DrawForm(PdfContent to, int form, int state)
        {
            to.Paint(new PdfInk { State = state });
            to.Forms.Add(form);
            to.Text.Append("/X").Append(form).Append(" Do\n");
        }

        /// <summary>Puts <paramref name="body"/> on the page. The modes that
        /// look at what is under them (Src, DstIn, ...) take what the stream
        /// has so far as one part and put the two together with masks.
        /// <paramref name="cover"/> is the area the body reaches.</summary>
        void Put(PdfClip clip, int mode, PdfInk ink, Action<PdfContent> body, Action<PdfContent> cover)
        {
            if (mode == 2) return;
            if (mode >= 12 && mode != 13 || mode == 3)
            {
                here.Clip(clip); here.Paint(ink); body(here);
                return;
            }
            int plain = State(1, 3);
            PdfContent source = new PdfContent();
            source.Clip(clip); source.Paint(ink); body(source);
            int s = Form(source);
            PdfContent area = new PdfContent();
            area.Clip(clip); area.Paint(new PdfInk { State = plain, Fill = "0 g", Stroke = "0 G", Line = ink.Line }); cover(area);
            int c = Form(area);
            int d = Form(here);
            here = new PdfContent();
            here.Clip(null);
            void Whole(int form) => DrawForm(here, form, plain);
            void In(int form, int mask, bool inverse) => DrawForm(here, form, State(1, 3, AlphaOf(mask, inverse)));
            // what the shape does not touch stays
            if (mode <= 1 || mode == 5 || mode == 6 || mode == 7 || mode == 10 || mode == 13) In(d, c, true);
            switch (mode)
            {
                case 1: Whole(s); break;                                    // Src
                case 4: Whole(s); Whole(d); break;                          // DstOver
                case 5: In(s, d, false); break;                             // SrcIn
                case 6: In(d, s, false); break;                             // DstIn
                case 7: In(s, d, true); break;                              // SrcOut
                case 8: In(d, s, true); break;                              // DstOut
                case 9: Whole(d); In(s, d, false); break;                   // SrcATop
                case 10: In(s, d, true); In(d, s, false); break;            // DstATop
                case 11: In(d, s, true); In(s, d, true); break;             // Xor
                case 13:                                                    // Modulate
                    PdfContent both = new PdfContent();
                    both.Clip(null);
                    DrawForm(both, d, plain);
                    DrawForm(both, s, State(1, 24, AlphaOf(d, false)));
                    In(Form(both), s, false);
                    break;
            }
        }

        internal void PushLayer() { outer.Push(here); here = new PdfContent(); }

        internal void PopLayer(PdfClip clip, float opacity, int mode)
        {
            PdfContent layer = here;
            here = outer.Pop();
            if (layer.IsEmpty && mode >= 3 && mode != 5 && mode != 6 && mode != 7 && mode != 10) return;
            int form = Form(layer);
            Put(clip, mode, new PdfInk { State = State(opacity, mode) }, c => { c.Forms.Add(form); c.Text.Append("/X").Append(form).Append(" Do\n"); }, Everything);
        }
        void Everything(PdfContent c) => c.Text.Append(PdfWriter.F(0, 0, Width, Height)).Append(" re f\n");

        // ---- colours and gradients ----

        static string Rgb(SKColor c) => PdfWriter.F(c.Red / 255f, c.Green / 255f, c.Blue / 255f);

        /// <summary>The paint as fill and stroke colour, or false when it has
        /// to be drawn as pixels.</summary>
        bool Ink(SKPaint paint, SKMatrix ctm, SKRect area, int mode, out PdfInk ink)
        {
            ink = default;
            SKColorFilter filter = paint.ColorFilter != null && !paint.ColorFilter.IsMatrix ? paint.ColorFilter : null;
            paint.Build(out float[] pf, out int[] colors, out _);
            int kind = paint.Shader?.Kind ?? 0;
            if (kind == 0 && paint.Shader?.Filter == null)
            {
                SKColor c = new SKColor((uint)colors[0]);
                if (filter != null) c = filter.Filter(c);
                ink.State = State(c.Alpha / 255f, mode);
                ink.Fill = Rgb(c) + " rg"; ink.Stroke = Rgb(c) + " RG";
                return true;
            }
            if (kind != 1 && kind != 2 || paint.Shader.Filter != null || filter != null || colors.Length == 0) return false;
            int at = kind == 1 ? 10 : 11;
            SKMatrix local = new SKMatrix(pf[at], pf[at + 2], pf[at + 4], pf[at + 1], pf[at + 3], pf[at + 5], 0, 0, 1);
            SKMatrix total = SKMatrix.Concat(ctm, local);
            if (!total.TryInvert(out SKMatrix back)) return false;
            float[] g = new float[at - 6];
            Array.Copy(pf, 6, g, 0, g.Length);
            float[] pos = new float[colors.Length];
            Array.Copy(pf, at + 6, pos, 0, pos.Length);
            float low = 0, high = 1;
            if (pf[3] != 0 && !Reach(kind, g, back.MapRect(area), out low, out high)) return false;
            List<(float at, uint color)> stops = Stops(pos, colors, (int)pf[3], low, high);
            string coords;
            if (kind == 1)
            {
                float dx = g[2] - g[0], dy = g[3] - g[1];
                coords = PdfWriter.F(g[0] + low * dx, g[1] + low * dy, g[0] + high * dx, g[1] + high * dy);
            }
            else
            {
                // circles that grow from the focus (at 0) to the given one (at 1)
                float dx = g[0] - g[3], dy = g[1] - g[4], r = Math.Max(g[2], 0.001f);
                coords = PdfWriter.F(g[3] + low * dx, g[4] + low * dy, low * r, g[3] + high * dx, g[4] + high * dy, high * r);
            }
            string Shading(bool alpha) => "/Shading << /ShadingType " + (kind + 1) + " /ColorSpace /Device" + (alpha ? "Gray" : "RGB") + " /Coords [" + coords + "] /Domain [" + PdfWriter.F(low, high) +
                "] /Extend [true true] /Function " + Blend(stops, alpha) + " >>";
            int pattern = File.Reserve();
            ink.Fill = "/Pattern cs /P" + pattern + " scn"; ink.Stroke = "/Pattern CS /P" + pattern + " SCN";
            pending = (pattern, total, Shading(false));
            bool clear = false;
            foreach (var s in stops) if (s.color >> 24 != 255) clear = true;
            string mask = "/None";
            if (clear)
            {
                // how opaque it is, as the brightness of a grey gradient
                PdfContent m = new PdfContent();
                int grey = File.Reserve();
                m.Patterns[grey] = (total, Shading(true));
                m.Clip(null);
                m.Text.Append("/Pattern cs /P").Append(grey).Append(" scn\n").Append(PdfWriter.F(0, 0, Width, Height)).Append(" re f\n");
                mask = "<< /Type /Mask /S /Luminosity /G " + Form(m, "/CS /DeviceGray") + " 0 R >>";
            }
            ink.State = State(pf[4], mode, mask);
            return true;
        }
        /// <summary>The pattern of the last <see cref="Ink"/>: it belongs to the stream it is used in.</summary>
        (int id, SKMatrix matrix, string rest) pending;
        void Attach(PdfContent c) { if (pending.id != 0) c.Patterns[pending.id] = (pending.matrix, pending.rest); }

        /// <summary>Which part of a repeating gradient a rectangle shows.</summary>
        static bool Reach(int kind, float[] g, SKRect r, out float low, out float high)
        {
            low = 0; high = 1;
            SKPoint[] corners = { new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Top), new SKPoint(r.Left, r.Bottom), new SKPoint(r.Right, r.Bottom) };
            if (kind == 1)
            {
                float dx = g[2] - g[0], dy = g[3] - g[1], n = dx * dx + dy * dy;
                if (n <= 0) return false;
                low = float.MaxValue; high = float.MinValue;
                foreach (SKPoint p in corners)
                {
                    float t = ((p.X - g[0]) * dx + (p.Y - g[1]) * dy) / n;
                    low = Math.Min(low, t); high = Math.Max(high, t);
                }
            }
            else
            {
                // the circle at t holds every point within t * (r - |centre - focus|) of the focus
                float slow = g[2] - SKPoint.Distance(new SKPoint(g[0], g[1]), new SKPoint(g[3], g[4]));
                if (slow <= 0) return false;
                foreach (SKPoint p in corners) high = Math.Max(high, SKPoint.Distance(p, new SKPoint(g[3], g[4])) / slow);
            }
            low = (float)Math.Floor(low); high = (float)Math.Ceiling(high);
            return high - low <= 256;
        }

        static List<(float at, uint color)> Stops(float[] pos, int[] colors, int spread, float low, float high)
        {
            List<(float, uint)> one = new List<(float, uint)>();
            float last = 0;
            if (pos[0] > 0) one.Add((0, (uint)colors[0]));
            for (int i = 0; i < colors.Length; i++) { last = Math.Max(last, Math.Min(1, Math.Max(0, pos[i]))); one.Add((last, (uint)colors[i])); }
            if (last < 1) one.Add((1, (uint)colors[colors.Length - 1]));
            if (spread == 0) return one;
            List<(float, uint)> all = new List<(float, uint)>();
            for (int k = (int)low; k < high; k++)
            {
                bool back = spread == 2 && (k & 1) != 0;
                for (int i = 0; i < one.Count; i++)
                {
                    var (at, c) = back ? one[one.Count - 1 - i] : one[i];
                    all.Add((k + (back ? 1 - at : at), c));
                }
            }
            return all;
        }

        static string Blend(List<(float at, uint color)> stops, bool alpha)
        {
            string C(uint c) => alpha ? PdfWriter.F((c >> 24) / 255f) : Rgb(new SKColor(c));
            StringBuilder parts = new StringBuilder(), bounds = new StringBuilder(), encode = new StringBuilder();
            int n = 0;
            for (int i = 1; i < stops.Count; i++)
            {
                if (stops[i].at - stops[i - 1].at < 1e-5f) continue;
                if (n++ > 0) bounds.Append(PdfWriter.F(stops[i - 1].at)).Append(' ');
                parts.Append("<< /FunctionType 2 /Domain [0 1] /C0 [").Append(C(stops[i - 1].color)).Append("] /C1 [").Append(C(stops[i].color)).Append("] /N 1 >> ");
                encode.Append("0 1 ");
            }
            return "<< /FunctionType 3 /Domain [" + PdfWriter.F(stops[0].at, stops[stops.Count - 1].at) + "] /Functions [" + parts + "] /Bounds [" + bounds + "] /Encode [" + encode + "] >>";
        }

        // ---- shapes ----

        /// <summary>The scale of a matrix that keeps shapes similar, or 0.</summary>
        static float Even(SKMatrix m)
        {
            float a = m.ScaleX, b = m.SkewY, c = m.SkewX, d = m.ScaleY, x = a * a + b * b, y = c * c + d * d;
            return Math.Abs(a * c + b * d) <= 1e-4f * (x + y) && Math.Abs(x - y) <= 1e-4f * (x + y) ? (float)Math.Sqrt(x) : 0;
        }

        static string Line(float[] rec, float scale)
        {
            StringBuilder b = new StringBuilder();
            b.Append(PdfWriter.F(rec[0] * scale)).Append(" w ").Append((int)rec[1]).Append(" J ").Append((int)rec[2]).Append(" j ").Append(PdfWriter.F(Math.Max(1, rec[3]))).Append(" M [");
            float sum = 0;
            for (int i = 5; i < rec.Length; i++) sum += rec[i];
            if (sum > 0) for (int i = 5; i < rec.Length; i++) b.Append(PdfWriter.F(rec[i] * scale)).Append(' ');
            return b.Append("] ").Append(PdfWriter.F(sum > 0 ? rec[4] * scale : 0)).Append(" d").ToString();
        }

        internal void Shape(SKCanvas canvas, float[] path, bool evenOdd, SKPaint paint, SKPaintStyle style, float[] stroke)
        {
            SKMatrix ctm = canvas.TotalMatrix;
            int mode = paint.Mode;
            float[] xf = ctm.ToXf();
            float[] b = CanvasPal.PathBounds(CanvasPal.PathTransform(path, xf));
            float pad = style == SKPaintStyle.Fill ? 0 : Math.Max(stroke[0], 1) * Largest(ctm) * Math.Max(stroke[3], 1.5f);
            SKRect area = SKRect.Inflate(SKRect.Create(b[0], b[1], b[2], b[3]), pad, pad);
            SKRect seen = SKRect.Intersect(SKRect.Inflate(area, 1, 1), SKRect.Intersect(canvas.PdfClipBounds, Area));
            bool effects = paint.MaskFilter != null && paint.MaskFilter.Sigma > 0 || paint.ImageFilter != null;
            if (!effects && (seen.Width <= 0 || seen.Height <= 0)) return;

            bool fill = style != SKPaintStyle.Stroke, line = style != SKPaintStyle.Fill;
            PdfInk ink = default;
            pending = default;
            if (effects || !Ink(paint, ctm, seen, mode, out ink))
            {
                SKPaint alone = paint.Clone();
                alone.BlendMode = SKBlendMode.SrcOver; alone.Blender = null; alone.PathEffect = null;
                if (!effects)
                {
                    // the colours as pixels, the outline as it is
                    alone.Style = SKPaintStyle.Fill;
                    Pixels(canvas, seen, 0, out SKCanvas k);
                    k.DrawPaint(alone);
                    int pic = File.Picture(k.PdfPixels, k.PdfWidth, k.PdfHeight, true);
                    foreach (bool outline in new[] { false, true })
                    {
                        if (!(outline ? line : fill)) continue;
                        string clip = outline ? CanvasPal.PdfPath(CanvasPal.PathWiden(path, stroke, null), xf, 3) : CanvasPal.PdfPath(path, xf, 3);
                        bool eo = evenOdd && !outline;
                        SKRect where = k.PdfArea;
                        Put(canvas.PdfClip, mode, new PdfInk { State = State(1, mode) },
                            c => { c.Text.Append("q\n").Append(clip).Append(eo ? "W* n\n" : "W n\n"); Do(c, pic, where, SKMatrix.Identity); c.Text.Append("Q\n"); },
                            c => c.Text.Append(clip).Append(eo ? "f*\n" : "f\n"));
                    }
                    return;
                }
                alone.Style = style;
                float reach = 0;
                if (paint.MaskFilter != null) reach += 3 * paint.MaskFilter.Sigma * (paint.MaskFilter.RespectCtm ? Largest(ctm) : 1) + 1;
                if (paint.ImageFilter != null) reach += paint.ImageFilter.Reach(Largest(ctm));
                float[] keep = stroke;
                AsPixels(canvas, area, reach, mode, k => k.PdfShape(path, evenOdd, alone, style, keep));
                return;
            }

            if (fill)
            {
                string ops = CanvasPal.PdfPath(path, xf, 3) + (evenOdd ? "f*\n" : "f\n");
                Put(canvas.PdfClip, mode, new PdfInk { State = ink.State, Fill = ink.Fill }, c => { Attach(c); c.Text.Append(ops); }, c => c.Text.Append(ops));
            }
            if (line)
            {
                float scale = Even(ctm);
                string ops = scale > 0
                    ? CanvasPal.PdfPath(path, xf, 3) + "S\n"
                    : "q " + PdfWriter.M(ctm) + " cm\n" + CanvasPal.PdfPath(path, null, 5) + "S Q\n";
                Put(canvas.PdfClip, mode, new PdfInk { State = ink.State, Stroke = ink.Stroke, Line = Line(stroke, scale > 0 ? scale : 1) }, c => { Attach(c); c.Text.Append(ops); }, c => c.Text.Append(ops));
            }
        }

        static float Largest(SKMatrix m) => (float)Math.Sqrt(Math.Max(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY, m.SkewX * m.SkewX + m.ScaleY * m.ScaleY));

        /// <summary>One colour over the whole clip (Clear, DrawColor).</summary>
        internal void Color(PdfClip clip, SKColor color, int mode)
        {
            if (mode == 1 && clip == null)
            {
                // nothing drawn so far shows any more
                here = new PdfContent();
                if (color.Alpha == 0) return;
                mode = 3;
            }
            if (mode == 1 && color.Alpha == 255) mode = 3;
            Put(clip, mode, new PdfInk { State = State(color.Alpha / 255f, mode), Fill = Rgb(color) + " rg" }, Everything, Everything);
        }

        // ---- pictures ----

        static void Do(PdfContent c, int picture, SKRect to, SKMatrix ctm)
        {
            SKMatrix unit = new SKMatrix(to.Width, 0, to.Left, 0, -to.Height, to.Bottom, 0, 0, 1);
            c.Forms.Add(picture);
            c.Text.Append("q ").Append(PdfWriter.M(SKMatrix.Concat(ctm, unit))).Append(" cm /X").Append(picture).Append(" Do Q\n");
        }

        internal void Picture(SKCanvas canvas, int[] src, int sw, int sh, SKRect s, SKRect d, SKPaint paint, int quality)
        {
            if (sw <= 0 || sh <= 0 || s.Width == 0 || s.Height == 0 || d.Width == 0 || d.Height == 0) return;
            SKMatrix ctm = canvas.TotalMatrix;
            SKRect area = ctm.MapRect(d);
            int mode = paint?.Mode ?? 3;
            if (paint != null && (paint.MaskFilter != null && paint.MaskFilter.Sigma > 0 || paint.ImageFilter != null))
            {
                SKPaint alone = paint.Clone();
                alone.BlendMode = SKBlendMode.SrcOver; alone.Blender = null; alone.ColorFilter = null;
                float reach = (paint.MaskFilter != null ? 3 * paint.MaskFilter.Sigma * Largest(ctm) + 1 : 0) + (paint.ImageFilter?.Reach(Largest(ctm)) ?? 0);
                AsPixels(canvas, area, reach, mode, k => k.PdfPicture(src, sw, sh, s, d, alone, quality));
                return;
            }
            if (!area.IntersectsWith(canvas.PdfClipBounds)) return;
            // the part of the picture that is shown, in whole pixels
            SKRectI part = SKRectI.Intersect(new SKRectI((int)Math.Floor(s.Left), (int)Math.Floor(s.Top), (int)Math.Ceiling(s.Right), (int)Math.Ceiling(s.Bottom)), SKRectI.Create(0, 0, sw, sh));
            if (part.IsEmpty) return;
            float fx = d.Width / s.Width, fy = d.Height / s.Height;
            SKRect to = new SKRect(d.Left + (part.Left - s.Left) * fx, d.Top + (part.Top - s.Top) * fy, d.Left + (part.Right - s.Left) * fx, d.Top + (part.Bottom - s.Top) * fy);
            if (part.Width != sw || part.Height != sh)
            {
                int[] cut = new int[part.Width * part.Height];
                CanvasPal.CopyRect(src, sw, sh, cut, part.Width, part.Height, part.Left, part.Top, part.Width, part.Height, 0, 0);
                src = cut;
            }
            int pic = File.Picture(src, part.Width, part.Height, quality > 0);
            string box = CanvasPal.PdfPath(new float[] { 7, d.Left, d.Top, d.Width, d.Height }, ctm.ToXf(), 3);
            bool whole = to.Left >= d.Left - 0.01f && to.Top >= d.Top - 0.01f && to.Right <= d.Right + 0.01f && to.Bottom <= d.Bottom + 0.01f;
            Put(canvas.PdfClip, mode, new PdfInk { State = State(paint == null ? 1 : paint.Color.Alpha / 255f, mode) },
                c =>
                {
                    if (!whole) c.Text.Append("q\n").Append(box).Append("W n\n");
                    Do(c, pic, to, ctm);
                    if (!whole) c.Text.Append("Q\n");
                },
                c => c.Text.Append(box).Append("f\n"));
        }

        /// <summary>A canvas of pixels over part of the page, at the raster
        /// resolution, that draws as <paramref name="canvas"/> does now.</summary>
        internal void Pixels(SKCanvas canvas, SKRect area, float reach, out SKCanvas pixels)
        {
            float f = File.RasterScale;
            area = SKRect.Intersect(SKRect.Inflate(area, reach, reach), SKRect.Inflate(SKRect.Intersect(canvas.PdfClipBounds, Area), reach, reach));
            int x = (int)Math.Floor(area.Left * f), y = (int)Math.Floor(area.Top * f);
            int w = Math.Max(1, (int)Math.Ceiling(area.Right * f) - x), h = Math.Max(1, (int)Math.Ceiling(area.Bottom * f) - y);
            SKBitmap bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            pixels = new SKCanvas(bitmap, new SKMatrix(f, 0, -x, 0, f, -y, 0, 0, 1), SKRect.Create(x / f, y / f, w / f, h / f));
            pixels.PdfFollow(canvas.TotalMatrix);
        }

        void AsPixels(SKCanvas canvas, SKRect area, float reach, int mode, Action<SKCanvas> draw)
        {
            if (float.IsInfinity(reach)) { area = Area; reach = 0; }
            SKRect seen = SKRect.Intersect(SKRect.Inflate(area, reach, reach), SKRect.Inflate(SKRect.Intersect(canvas.PdfClipBounds, Area), reach, reach));
            if (seen.Width <= 0 || seen.Height <= 0) return;
            Pixels(canvas, area, reach, out SKCanvas k);
            draw(k);
            Place(canvas.PdfClip, k, 1, mode);
        }

        /// <summary>What a canvas of pixels holds, as a picture where it belongs.</summary>
        internal void Place(PdfClip clip, SKCanvas k, float opacity, int mode)
        {
            int pic = File.Picture(k.PdfPixels, k.PdfWidth, k.PdfHeight, true);
            SKRect where = k.PdfArea;
            Put(clip, mode, new PdfInk { State = State(opacity, mode) }, c => Do(c, pic, where, SKMatrix.Identity), Everything);
        }

        // ---- text ----

        /// <summary>Glyphs at places (x, y pairs, y the baseline) as text; false
        /// when the font or the paint asks for outlines. With
        /// <paramref name="hidden"/> the text is there to be found, not seen.</summary>
        internal bool Glyphs(SKCanvas canvas, int font, float size, SKMatrix shape, int[] glyphs, float[] places, string[] texts, bool slanted, SKPaint paint, bool hidden)
        {
            PdfFont f = File.Font(font);
            if (!f.Usable || size <= 0 || glyphs.Length == 0) return false;
            SKMatrix ctm = canvas.TotalMatrix;
            bool stroke = paint.Style != SKPaintStyle.Fill;
            float scale = Even(ctm);
            PdfInk ink = default;
            pending = default;
            int mode = paint.Mode;
            if (hidden) { ink.State = State(1, 3); mode = 3; }
            else
            {
                if (paint.PathEffect != null && !paint.PathEffect.IsDashOnly || paint.ImageFilter != null || paint.MaskFilter != null && paint.MaskFilter.Sigma > 0 || stroke && scale == 0) return false;
                float[] m = CanvasPal.FontMetrics(font);
                float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
                for (int i = 0; i < glyphs.Length; i++)
                {
                    left = Math.Min(left, places[i * 2]); right = Math.Max(right, places[i * 2]);
                    top = Math.Min(top, places[i * 2 + 1]); bottom = Math.Max(bottom, places[i * 2 + 1]);
                }
                SKRect area = SKRect.Inflate(ctm.MapRect(shape.MapRect(new SKRect(left - size, top - (m[0] + 1) * size, right + 2 * size, bottom + (m[1] + 1) * size))), 2, 2);
                area = SKRect.Intersect(area, SKRect.Intersect(canvas.PdfClipBounds, Area));
                if (area.Width <= 0 || area.Height <= 0) return true;
                if (!Ink(paint, ctm, area, mode, out ink)) return false;
                if (stroke) ink.Line = Line(paint.StrokeRecord(), scale); else ink.Stroke = null;
                if (paint.Style == SKPaintStyle.Stroke) ink.Fill = null;
            }
            // glyphs are drawn with y up, and may lean
            SKMatrix flip = new SKMatrix(1, slanted ? 0.21f : 0, 0, 0, -1, 0, 0, 0, 1);
            StringBuilder b = new StringBuilder("BT\n/F" + f.Object + " " + PdfWriter.F(size) + " Tf\n");
            int render = hidden ? 3 : paint.Style == SKPaintStyle.Fill ? 0 : paint.Style == SKPaintStyle.Stroke ? 1 : 2;
            if (render != 0) b.Append(render).Append(" Tr\n");
            for (int i = 0; i < glyphs.Length;)
            {
                float x = places[i * 2], y = places[i * 2 + 1], pen = x;
                SKPoint o = shape.MapPoint(x, y);
                SKMatrix line = SKMatrix.Concat(SKMatrix.CreateTranslation(o.X, o.Y), new SKMatrix(shape.ScaleX, shape.SkewX, 0, shape.SkewY, shape.ScaleY, 0, 0, 0, 1));
                b.Append(PdfWriter.M(ctm.PreConcat(line).PreConcat(flip))).Append(" Tm\n[<");
                for (; i < glyphs.Length && places[i * 2 + 1] == y; i++)
                {
                    int move = (int)Math.Round((pen - places[i * 2]) * 1000 / size);
                    if (move != 0) { b.Append("> ").Append(move).Append(" <"); pen -= move * size / 1000; }
                    b.Append(glyphs[i].ToString("X4"));
                    pen += f.Use(glyphs[i], texts?[i]) * size / 1000;
                }
                b.Append(">] TJ\n");
            }
            if (render != 0) b.Append("0 Tr\n");
            string ops = b.Append("ET\n").ToString();
            Put(canvas.PdfClip, mode, ink, c => { Attach(c); c.Fonts.Add(f.Object); c.Text.Append(ops); }, c => { c.Fonts.Add(f.Object); c.Text.Append(ops); });
            return true;
        }

        // ---- links ----

        internal void Link(SKCanvas canvas, SKRect r, string action)
        {
            r = canvas.TotalMatrix.MapRect(r);
            Annotations.Append(File.Add("<< /Type /Annot /Subtype /Link /Border [0 0 0] /Rect [" + PdfWriter.F(r.Left, Height - r.Bottom, r.Right, Height - r.Top) + "] " + action + " >>")).Append(" 0 R ");
        }
    }
}
