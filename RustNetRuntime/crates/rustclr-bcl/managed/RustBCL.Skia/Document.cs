using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SkiaSharp
{
    public struct SKDocumentPdfMetadata
    {
        public const float DefaultRasterDpi = 72f;
        public const int DefaultEncodingQuality = 101;
        public static readonly SKDocumentPdfMetadata Default = new SKDocumentPdfMetadata { RasterDpi = DefaultRasterDpi, EncodingQuality = DefaultEncodingQuality };

        public SKDocumentPdfMetadata(float rasterDpi) : this() { RasterDpi = rasterDpi; EncodingQuality = DefaultEncodingQuality; }
        public SKDocumentPdfMetadata(int encodingQuality) : this() { RasterDpi = DefaultRasterDpi; EncodingQuality = encodingQuality; }
        public SKDocumentPdfMetadata(float rasterDpi, int encodingQuality) : this() { RasterDpi = rasterDpi; EncodingQuality = encodingQuality; }

        public string Title { get; set; }
        public string Author { get; set; }
        public string Subject { get; set; }
        public string Keywords { get; set; }
        public string Creator { get; set; }
        public string Producer { get; set; }
        public DateTime? Creation { get; set; }
        public DateTime? Modified { get; set; }
        public float RasterDpi { get; set; }
        public bool PdfA { get; set; }
        public int EncodingQuality { get; set; }
    }

    /// <summary>
    /// A multi-page document. PDF pages are drawn with the normal raster
    /// canvas and stored as one image per page (FlateDecode, with an alpha
    /// mask where the page is not opaque): the PDF looks like what was drawn,
    /// but its text is not selectable and it does not scale like vectors.
    /// The raster resolution is twice <see cref="SKDocumentPdfMetadata.RasterDpi"/>
    /// (144 dpi by default).
    /// XPS documents are the same idea in XPS's own form: an OPC package
    /// (a ZIP) whose fixed pages each fill their area with one PNG of what
    /// was drawn, rendered at twice the given dpi. Page sizes are in points,
    /// as for PDF, and become XPS's 1/96-inch units.
    /// </summary>
    public class SKDocument : SKObject
    {
        readonly SKWStream output;
        readonly SKDocumentPdfMetadata meta;
        readonly float scale;
        readonly List<byte[]> objects = new List<byte[]>();
        readonly List<int> pageIds = new List<int>();
        readonly bool xps;
        readonly List<(byte[] png, int w, int h, float pw, float ph)> xpsPages = new List<(byte[], int, int, float, float)>();
        SKBitmap page;
        SKCanvas canvas;
        float pageW, pageH;
        bool closed;

        SKDocument(SKWStream output, SKDocumentPdfMetadata meta, bool xps = false)
        {
            this.output = output;
            this.meta = meta;
            this.xps = xps;
            float dpi = meta.RasterDpi > 0 ? meta.RasterDpi : SKDocumentPdfMetadata.DefaultRasterDpi;
            scale = Math.Max(1f, Math.Min(8f, 2f * dpi / 72f));
        }

        public static SKDocument CreatePdf(SKWStream stream) => CreatePdf(stream, SKDocumentPdfMetadata.Default);
        public static SKDocument CreatePdf(SKWStream stream, float dpi) => CreatePdf(stream, new SKDocumentPdfMetadata(dpi));
        public static SKDocument CreatePdf(SKWStream stream, SKDocumentPdfMetadata metadata)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return new SKDocument(stream, metadata);
        }
        public static SKDocument CreatePdf(Stream stream) => CreatePdf(new SKManagedWStream(stream));
        public static SKDocument CreatePdf(Stream stream, float dpi) => CreatePdf(new SKManagedWStream(stream), dpi);
        public static SKDocument CreatePdf(Stream stream, SKDocumentPdfMetadata metadata) => CreatePdf(new SKManagedWStream(stream), metadata);
        public static SKDocument CreatePdf(string path) => CreatePdf(new SKFileWStream(path));
        public static SKDocument CreatePdf(string path, float dpi) => CreatePdf(new SKFileWStream(path), dpi);
        public static SKDocument CreatePdf(string path, SKDocumentPdfMetadata metadata) => CreatePdf(new SKFileWStream(path), metadata);
        public const float DefaultRasterDpi = SKDocumentPdfMetadata.DefaultRasterDpi;
        public static SKDocument CreateXps(SKWStream stream) => CreateXps(stream, DefaultRasterDpi);
        public static SKDocument CreateXps(SKWStream stream, float dpi)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return new SKDocument(stream, new SKDocumentPdfMetadata(dpi), xps: true);
        }
        public static SKDocument CreateXps(Stream stream) => CreateXps(new SKManagedWStream(stream));
        public static SKDocument CreateXps(Stream stream, float dpi) => CreateXps(new SKManagedWStream(stream), dpi);
        public static SKDocument CreateXps(string path) => CreateXps(new SKFileWStream(path));
        public static SKDocument CreateXps(string path, float dpi) => CreateXps(new SKFileWStream(path), dpi);

        public SKCanvas BeginPage(float width, float height) => BeginPage(width, height, SKRect.Create(width, height));
        public SKCanvas BeginPage(float width, float height, SKRect content)
        {
            if (closed) throw new InvalidOperationException("The document is closed.");
            if (canvas != null) EndPage();
            pageW = width; pageH = height;
            int w = Math.Max(1, (int)Math.Ceiling(width * scale)), h = Math.Max(1, (int)Math.Ceiling(height * scale));
            page = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            canvas = new SKCanvas(page);
            canvas.Scale(scale);
            canvas.Translate(content.Left, content.Top);
            canvas.ClipRect(SKRect.Create(content.Width, content.Height));
            return canvas;
        }

        int Add(string text) => Add(Encoding.ASCII.GetBytes(text));
        int Add(byte[] body) { objects.Add(body); return objects.Count; }
        int Reserve() { objects.Add(null); return objects.Count; }

        static byte[] Stream(string dict, byte[] data)
        {
            byte[] head = Encoding.ASCII.GetBytes("<< " + dict + " /Length " + data.Length + " >>\nstream\n");
            byte[] tail = Encoding.ASCII.GetBytes("\nendstream");
            byte[] r = new byte[head.Length + data.Length + tail.Length];
            Array.Copy(head, r, head.Length);
            Array.Copy(data, 0, r, head.Length, data.Length);
            Array.Copy(tail, 0, r, head.Length + data.Length, tail.Length);
            return r;
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        public void EndPage()
        {
            if (canvas == null) return;
            int w = page.Width, h = page.Height;
            if (xps)
            {
                canvas.Dispose();
                byte[] png = page.Encode(SKEncodedImageFormat.Png, 100).ToArray();
                xpsPages.Add((png, w, h, pageW, pageH));
                canvas = null; page = null;
                return;
            }
            byte[] rgb = new byte[w * h * 3];
            byte[] alpha = new byte[w * h];
            bool opaque = true;
            int[] argb = new int[w * h];
            CanvasPal.ToArgb(page.Px, argb, argb.Length);
            for (int i = 0; i < argb.Length; i++)
            {
                uint c = (uint)argb[i];
                rgb[i * 3] = (byte)(c >> 16); rgb[i * 3 + 1] = (byte)(c >> 8); rgb[i * 3 + 2] = (byte)c;
                byte a = (byte)(c >> 24);
                alpha[i] = a;
                if (a != 255) opaque = false;
            }
            int smask = 0;
            if (!opaque)
                smask = Add(Stream("/Type /XObject /Subtype /Image /Width " + w + " /Height " + h + " /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode", CanvasPal.Zlib(alpha)));
            int image = Add(Stream("/Type /XObject /Subtype /Image /Width " + w + " /Height " + h + " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode" + (smask != 0 ? " /SMask " + smask + " 0 R" : ""), CanvasPal.Zlib(rgb)));
            byte[] content = Encoding.ASCII.GetBytes("q " + F(pageW) + " 0 0 " + F(pageH) + " 0 0 cm /Im0 Do Q\n");
            int contents = Add(Stream("", content));
            int pageId = Add("<< /Type /Page /Parent PAGES /MediaBox [0 0 " + F(pageW) + " " + F(pageH) + "] /Resources << /XObject << /Im0 " + image + " 0 R >> >> /Contents " + contents + " 0 R >>");
            pageIds.Add(pageId);
            canvas.Dispose();
            canvas = null; page = null;
        }

        static string Text(string s)
        {
            if (s == null) return "()";
            bool ascii = true;
            foreach (char ch in s) if (ch > 126) ascii = false;
            if (ascii) return "(" + s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";
            StringBuilder b = new StringBuilder("<FEFF");
            foreach (char ch in s) b.Append(((int)ch).ToString("X4"));
            return b.Append('>').ToString();
        }

        static string Date(DateTime d) => "(D:" + d.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z)";

        public void Close()
        {
            if (closed) return;
            EndPage();
            closed = true;
            if (xps)
            {
                byte[] package = XpsPackage();
                output.WriteBytes(package, 0, package.Length);
                output.Flush();
                return;
            }
            int pages = Reserve();
            StringBuilder kids = new StringBuilder();
            foreach (int p in pageIds) kids.Append(p).Append(" 0 R ");
            objects[pages - 1] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [" + kids + "] /Count " + pageIds.Count + " >>");
            foreach (int p in pageIds)
                objects[p - 1] = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(objects[p - 1]).Replace("/Parent PAGES", "/Parent " + pages + " 0 R"));
            int catalog = Add("<< /Type /Catalog /Pages " + pages + " 0 R >>");
            StringBuilder info = new StringBuilder("<< /Producer " + Text(meta.Producer ?? "RustBCL SkiaSharp"));
            if (meta.Title != null) info.Append(" /Title ").Append(Text(meta.Title));
            if (meta.Author != null) info.Append(" /Author ").Append(Text(meta.Author));
            if (meta.Subject != null) info.Append(" /Subject ").Append(Text(meta.Subject));
            if (meta.Keywords != null) info.Append(" /Keywords ").Append(Text(meta.Keywords));
            if (meta.Creator != null) info.Append(" /Creator ").Append(Text(meta.Creator));
            if (meta.Creation.HasValue) info.Append(" /CreationDate ").Append(Date(meta.Creation.Value));
            if (meta.Modified.HasValue) info.Append(" /ModDate ").Append(Date(meta.Modified.Value));
            int infoId = Add(info.Append(" >>").ToString());

            MemoryStream ms = new MemoryStream();
            void Put(string s) { byte[] b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
            Put("%PDF-1.4\n"); ms.Write(new byte[] { 37, 0xE2, 0xE3, 0xCF, 0xD3, 10 }, 0, 6);
            long[] offsets = new long[objects.Count];
            for (int i = 0; i < objects.Count; i++)
            {
                offsets[i] = ms.Position;
                Put((i + 1) + " 0 obj\n");
                ms.Write(objects[i], 0, objects[i].Length);
                Put("\nendobj\n");
            }
            long xref = ms.Position;
            Put("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
            foreach (long o in offsets) Put(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Put("trailer\n<< /Size " + (objects.Count + 1) + " /Root " + catalog + " 0 R /Info " + infoId + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            byte[] all = ms.ToArray();
            output.WriteBytes(all, 0, all.Length);
            output.Flush();
        }

        const string XpsNs = "http://schemas.microsoft.com/xps/2005/06";
        const string RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        static string Dip(float points) => (points * 96f / 72f).ToString("0.###", CultureInfo.InvariantCulture);

        /// The OPC package: content types, the root relationship to the fixed
        /// document sequence, one fixed document, and per page a FixedPage
        /// whose rectangle is filled by an ImageBrush of its PNG (with the
        /// required-resource relationship XPS viewers look for).
        byte[] XpsPackage()
        {
            var parts = new List<(string name, byte[] data)>();
            void Xml(string name, string text) => parts.Add((name, Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + text)));
            Xml("[Content_Types].xml",
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"fdseq\" ContentType=\"application/vnd.ms-package.xps-fixeddocumentsequence+xml\"/>" +
                "<Default Extension=\"fdoc\" ContentType=\"application/vnd.ms-package.xps-fixeddocument+xml\"/>" +
                "<Default Extension=\"fpage\" ContentType=\"application/vnd.ms-package.xps-fixedpage+xml\"/>" +
                "<Default Extension=\"png\" ContentType=\"image/png\"/></Types>");
            Xml("_rels/.rels",
                "<Relationships xmlns=\"" + RelNs + "\"><Relationship Id=\"R0\" Type=\"http://schemas.microsoft.com/xps/2005/06/fixedrepresentation\" Target=\"/FixedDocumentSequence.fdseq\"/></Relationships>");
            Xml("FixedDocumentSequence.fdseq",
                "<FixedDocumentSequence xmlns=\"" + XpsNs + "\"><DocumentReference Source=\"/Documents/1/FixedDocument.fdoc\"/></FixedDocumentSequence>");
            StringBuilder doc = new StringBuilder("<FixedDocument xmlns=\"" + XpsNs + "\">");
            for (int i = 0; i < xpsPages.Count; i++)
            {
                var (png, w, h, pw, ph) = xpsPages[i];
                int n = i + 1;
                string W = Dip(pw), H = Dip(ph);
                string image = "/Documents/1/Resources/Images/" + n + ".png";
                doc.Append("<PageContent Source=\"/Documents/1/Pages/" + n + ".fpage\" Width=\"" + W + "\" Height=\"" + H + "\"/>");
                // A PNG without a pHYs chunk counts as 96 dpi: its Viewbox is its pixels.
                Xml("Documents/1/Pages/" + n + ".fpage",
                    "<FixedPage xmlns=\"" + XpsNs + "\" Width=\"" + W + "\" Height=\"" + H + "\" xml:lang=\"und\">" +
                    "<Path Data=\"M 0,0 L " + W + ",0 " + W + "," + H + " 0," + H + " Z\"><Path.Fill>" +
                    "<ImageBrush ImageSource=\"" + image + "\" Viewbox=\"0,0," + w + "," + h + "\" ViewboxUnits=\"Absolute\" Viewport=\"0,0," + W + "," + H + "\" ViewportUnits=\"Absolute\"/>" +
                    "</Path.Fill></Path></FixedPage>");
                Xml("Documents/1/Pages/_rels/" + n + ".fpage.rels",
                    "<Relationships xmlns=\"" + RelNs + "\"><Relationship Id=\"I" + n + "\" Type=\"http://schemas.microsoft.com/xps/2005/06/required-resource\" Target=\"" + image + "\"/></Relationships>");
                parts.Add(("Documents/1/Resources/Images/" + n + ".png", png));
            }
            Xml("Documents/1/FixedDocument.fdoc", doc.Append("</FixedDocument>").ToString());
            return StoredZip(parts);
        }

        /// A ZIP of stored (uncompressed) entries: the pages are PNGs already,
        /// and the XML is small.
        static byte[] StoredZip(List<(string name, byte[] data)> parts)
        {
            MemoryStream ms = new MemoryStream();
            void U16(int v) { ms.WriteByte((byte)v); ms.WriteByte((byte)(v >> 8)); }
            void U32(uint v) { U16((int)(v & 0xFFFF)); U16((int)(v >> 16)); }
            var central = new List<(byte[] name, uint crc, int size, uint offset)>();
            foreach (var (name, data) in parts)
            {
                byte[] n = Encoding.UTF8.GetBytes(name);
                uint crc = Crc32(data);
                uint offset = (uint)ms.Position;
                U32(0x04034b50); U16(20); U16(0x0800); U16(0); U16(0); U16(0x21);
                U32(crc); U32((uint)data.Length); U32((uint)data.Length);
                U16(n.Length); U16(0);
                ms.Write(n, 0, n.Length);
                ms.Write(data, 0, data.Length);
                central.Add((n, crc, data.Length, offset));
            }
            uint dir = (uint)ms.Position;
            foreach (var (n, crc, size, offset) in central)
            {
                U32(0x02014b50); U16(20); U16(20); U16(0x0800); U16(0); U16(0); U16(0x21);
                U32(crc); U32((uint)size); U32((uint)size);
                U16(n.Length); U16(0); U16(0); U16(0); U16(0); U32(0); U32(offset);
                ms.Write(n, 0, n.Length);
            }
            uint dirSize = (uint)ms.Position - dir;
            U32(0x06054b50); U16(0); U16(0); U16(central.Count); U16(central.Count);
            U32(dirSize); U32(dir); U16(0);
            return ms.ToArray();
        }

        static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++)
                    crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
            return ~crc;
        }

        public void Abort() { closed = true; canvas = null; page = null; }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed) Close();
            base.Dispose(disposing);
        }
    }
}
