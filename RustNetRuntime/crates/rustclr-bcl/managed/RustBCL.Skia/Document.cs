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
    /// A multi-page document. A PDF page keeps what is drawn as what it is
    /// (Pdf.cs): paths, gradients, pictures at their own resolution, and text
    /// in embedded fonts that can be selected and searched. Blurs and other
    /// effects PDF has no operator for become pictures of the area they cover,
    /// at twice <see cref="SKDocumentPdfMetadata.RasterDpi"/> (144 dpi by
    /// default). Pictures without transparency are stored as JPEG when
    /// <see cref="SKDocumentPdfMetadata.EncodingQuality"/> is 100 or less.
    /// XPS documents hold pixels only: an OPC package (a ZIP) whose fixed
    /// pages each fill their area with one PNG of what was drawn, rendered at
    /// twice the given dpi. Page sizes are in points,
    /// as for PDF, and become XPS's 1/96-inch units.
    /// </summary>
    public class SKDocument : SKObject
    {
        readonly SKWStream output;
        readonly SKDocumentPdfMetadata meta;
        readonly float scale;
        readonly PdfWriter file;
        readonly int pages;
        readonly List<int> pageIds = new List<int>();
        readonly StringBuilder destinations = new StringBuilder();
        PdfPage sheet;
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
            if (!xps) { file = new PdfWriter(scale, meta.EncodingQuality == 0 ? SKDocumentPdfMetadata.DefaultEncodingQuality : meta.EncodingQuality); pages = file.Reserve(); }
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
            if (!xps)
            {
                sheet = new PdfPage(file, width, height);
                canvas = new SKCanvas(sheet);
                canvas.Translate(content.Left, content.Top);
                canvas.ClipRect(SKRect.Create(content.Width, content.Height));
                return canvas;
            }
            int w = Math.Max(1, (int)Math.Ceiling(width * scale)), h = Math.Max(1, (int)Math.Ceiling(height * scale));
            page = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            canvas = new SKCanvas(page);
            canvas.Scale(scale);
            canvas.Translate(content.Left, content.Top);
            canvas.ClipRect(SKRect.Create(content.Width, content.Height));
            return canvas;
        }

        public void EndPage()
        {
            if (canvas == null) return;
            if (xps)
            {
                canvas.Dispose();
                xpsPages.Add((page.Encode(SKEncodedImageFormat.Png, 100).ToArray(), page.Width, page.Height, pageW, pageH));
                canvas = null; page = null;
                return;
            }
            canvas.RestoreToCount(1);
            int id = sheet.Finish(pages);
            pageIds.Add(id);
            foreach (var (name, at) in sheet.Destinations)
                destinations.Append(name).Append(" [").Append(id).Append(" 0 R /XYZ ").Append(PdfWriter.F(at.X, sheet.Height - at.Y)).Append(" null] ");
            canvas.Dispose();
            canvas = null; sheet = null;
        }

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
            StringBuilder kids = new StringBuilder();
            foreach (int p in pageIds) kids.Append(p).Append(" 0 R ");
            file.Set(pages, "<< /Type /Pages /Kids [" + kids + "] /Count " + pageIds.Count + " >>");
            int catalog = file.Add("<< /Type /Catalog /Pages " + pages + " 0 R" + (destinations.Length > 0 ? " /Dests << " + destinations + ">>" : "") + " >>");
            StringBuilder info = new StringBuilder("<< /Producer " + PdfWriter.Text(meta.Producer ?? "RustBCL SkiaSharp"));
            void Say(string key, string value) { if (value != null) info.Append(" /").Append(key).Append(' ').Append(PdfWriter.Text(value)); }
            Say("Title", meta.Title); Say("Author", meta.Author); Say("Subject", meta.Subject); Say("Keywords", meta.Keywords); Say("Creator", meta.Creator);
            if (meta.Creation.HasValue) info.Append(" /CreationDate ").Append(PdfWriter.Date(meta.Creation.Value));
            if (meta.Modified.HasValue) info.Append(" /ModDate ").Append(PdfWriter.Date(meta.Modified.Value));
            byte[] all = file.Finish(catalog, file.Add(info.Append(" >>").ToString()));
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

        public void Abort() { closed = true; canvas = null; page = null; sheet = null; }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed) Close();
            base.Dispose(disposing);
        }
    }
}
