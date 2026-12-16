using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;

namespace System.Drawing
{
    public abstract class Image : MarshalByRefObject, ICloneable, IDisposable
    {
        public delegate bool GetThumbnailImageAbort();

        internal Image() { }

        public object Tag { get; set; }
        // Not virtual in .NET's API, so code compiled against it may `call`
        // them directly (`img?.Height` does): the type-specific part is internal.
        public int Width => ImageWidth;
        public int Height => ImageHeight;
        internal abstract int ImageWidth { get; }
        internal abstract int ImageHeight { get; }
        internal abstract PixelFormat ImagePixelFormat { get; }
        public Size Size => new Size(Width, Height);
        public SizeF PhysicalDimension => new SizeF(Width, Height);
        public float HorizontalResolution { get; internal set; } = 96f;
        public float VerticalResolution { get; internal set; } = 96f;
        public int Flags => Image.IsAlphaPixelFormat(PixelFormat) ? 2 : 0;
        public ImageFormat RawFormat { get; internal set; } = ImageFormat.MemoryBmp;
        public PixelFormat PixelFormat => ImagePixelFormat;
        public int[] PropertyIdList
        {
            get
            {
                int[] r = new int[props.Count];
                for (int i = 0; i < r.Length; i++) r[i] = props[i].Id;
                return r;
            }
        }
        public PropertyItem[] PropertyItems => props.ToArray();
        public ColorPalette Palette { get; set; } = new ColorPalette();
        public Guid[] FrameDimensionsList => new[] { FrameCount > 1 ? FrameDimension.Time.Guid : FrameDimension.Page.Guid };

        internal readonly List<PropertyItem> props = new List<PropertyItem>();
        internal virtual int FrameCount => 1;

        public static Image FromFile(string filename) => FromFile(filename, false);
        public static Image FromFile(string filename, bool useEmbeddedColorManagement)
        {
            if (!File.Exists(filename)) throw new FileNotFoundException(filename);
            return Bitmap.Decode(File.ReadAllBytes(filename));
        }
        public static Image FromStream(Stream stream) => FromStream(stream, false, true);
        public static Image FromStream(Stream stream, bool useEmbeddedColorManagement) => FromStream(stream, useEmbeddedColorManagement, true);
        public static Image FromStream(Stream stream, bool useEmbeddedColorManagement, bool validateImageData)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return Bitmap.Decode(Bitmap.ReadAll(stream));
        }

        public static Bitmap FromHbitmap(IntPtr hbitmap) => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");
        public static Bitmap FromHbitmap(IntPtr hbitmap, IntPtr hpalette) => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");

        public static bool IsExtendedPixelFormat(PixelFormat pixfmt) => (pixfmt & PixelFormat.Extended) != 0;
        public static bool IsCanonicalPixelFormat(PixelFormat pixfmt) => (pixfmt & PixelFormat.Canonical) != 0;
        public static int GetPixelFormatSize(PixelFormat pixfmt) => ((int)pixfmt >> 8) & 0xFF;
        public static bool IsAlphaPixelFormat(PixelFormat pixfmt) => (pixfmt & PixelFormat.Alpha) != 0;

        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }
        public abstract object Clone();

        public void Save(string filename) => Save(filename, FormatForName(filename) ?? (RawFormat.Equals(ImageFormat.MemoryBmp) ? ImageFormat.Png : RawFormat));
        public void Save(string filename, ImageFormat format)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (format == null) throw new ArgumentNullException(nameof(format));
            File.WriteAllBytes(filename, Encode(format, 90));
        }
        public void Save(string filename, ImageCodecInfo encoder, EncoderParameters encoderParams)
        {
            if (encoder == null) throw new ArgumentNullException(nameof(encoder));
            File.WriteAllBytes(filename, Encode(new ImageFormat(encoder.FormatID), Quality(encoderParams)));
        }
        public void Save(Stream stream, ImageFormat format)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));
            byte[] b = Encode(format, 90);
            stream.Write(b, 0, b.Length);
        }
        public void Save(Stream stream, ImageCodecInfo encoder, EncoderParameters encoderParams)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (encoder == null) throw new ArgumentNullException(nameof(encoder));
            byte[] b = Encode(new ImageFormat(encoder.FormatID), Quality(encoderParams));
            stream.Write(b, 0, b.Length);
        }
        public void SaveAdd(EncoderParameters encoderParams) => throw new NotSupportedException("Multi-frame saving is not supported.");
        public void SaveAdd(Image image, EncoderParameters encoderParams) => throw new NotSupportedException("Multi-frame saving is not supported.");

        static int Quality(EncoderParameters p)
        {
            if (p?.Param != null)
                foreach (EncoderParameter e in p.Param)
                    if (e != null && e.Encoder != null && e.Encoder.Guid == Encoder.Quality.Guid) return (int)e.Value;
            return 90;
        }

        static ImageFormat FormatForName(string name)
        {
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".png": return ImageFormat.Png;
                case ".bmp": case ".dib": return ImageFormat.Bmp;
                case ".jpg": case ".jpeg": case ".jpe": case ".jfif": return ImageFormat.Jpeg;
                case ".gif": return ImageFormat.Gif;
                default: return null;
            }
        }

        internal abstract byte[] Encode(ImageFormat format, int quality);

        public RectangleF GetBounds(ref GraphicsUnit pageUnit) { pageUnit = GraphicsUnit.Pixel; return new RectangleF(0, 0, Width, Height); }

        public Image GetThumbnailImage(int thumbWidth, int thumbHeight, GetThumbnailImageAbort callback, IntPtr callbackData) => new Bitmap(this, thumbWidth, thumbHeight);

        public int GetFrameCount(FrameDimension dimension) => FrameCount;
        public virtual int SelectActiveFrame(FrameDimension dimension, int frameIndex) => 0;

        public PropertyItem GetPropertyItem(int propid)
        {
            foreach (PropertyItem p in props) if (p.Id == propid) return p;
            throw new ArgumentException("Property cannot be found.");
        }
        public void SetPropertyItem(PropertyItem propitem) { RemovePropertyItem(propitem.Id, false); props.Add(propitem); }
        public void RemovePropertyItem(int propid) => RemovePropertyItem(propid, true);
        void RemovePropertyItem(int propid, bool must)
        {
            for (int i = 0; i < props.Count; i++) if (props[i].Id == propid) { props.RemoveAt(i); return; }
            if (must) throw new ArgumentException("Property cannot be found.");
        }

        public abstract void RotateFlip(RotateFlipType rotateFlipType);
        public EncoderParameters GetEncoderParameterList(Guid encoder) => new EncoderParameters(1) { Param = { [0] = new EncoderParameter(Encoder.Quality, 90L) } };
    }

    public sealed class Bitmap : Image
    {
        internal int[] Pixels;
        int width, height;
        PixelFormat format;
        List<int[]> frames;
        int active;

        public Bitmap(int width, int height) : this(width, height, PixelFormat.Format32bppArgb) { }
        public Bitmap(int width, int height, Graphics g) : this(width, height, PixelFormat.Format32bppArgb) { }
        public Bitmap(int width, int height, PixelFormat format)
        {
            if (width <= 0 || height <= 0 || (long)width * height > 64L * 1024 * 1024) throw new ArgumentException("Parameter is not valid.");
            this.width = width; this.height = height; this.format = format;
            Pixels = new int[width * height];
            if (!IsAlphaPixelFormat(format)) CanvasPal.Clear(Pixels, width, height, unchecked((int)0xFF000000));
        }
        /// <summary>The pixels at <paramref name="scan0"/> are copied in (GDI+
        /// would keep drawing into that memory; here the Bitmap owns its own).</summary>
        public Bitmap(int width, int height, int stride, PixelFormat format, IntPtr scan0) : this(width, height, format)
        {
            if (scan0 == IntPtr.Zero) return;
            int layout = Layout(format);
            if (layout == 0) throw new NotSupportedException("Bitmaps over memory support Format32bppArgb, Format32bppPArgb, Format32bppRgb and Format24bppRgb.");
            CanvasPal.LockIn(scan0, stride, Pixels, width, height, 0, 0, width, height, layout);
        }
        public Bitmap(string filename) : this(filename, false) { }
        public Bitmap(string filename, bool useIcm)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (!File.Exists(filename)) throw new ArgumentException("Parameter is not valid.");
            Load(File.ReadAllBytes(filename));
        }
        public Bitmap(Stream stream) : this(stream, false) { }
        public Bitmap(Stream stream, bool useIcm)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            Load(ReadAll(stream));
        }
        public Bitmap(Type type, string resource)
        {
            Stream s = type?.Assembly.GetManifestResourceStream(type, resource) ?? throw new ArgumentException("Resource '" + resource + "' cannot be found in class '" + type + "'.");
            Load(ReadAll(s));
        }
        public Bitmap(Image original) : this(original, original?.Width ?? 0, original?.Height ?? 0) { }
        public Bitmap(Image original, Size newSize) : this(original, newSize.Width, newSize.Height) { }
        public Bitmap(Image original, int width, int height) : this(width, height, PixelFormat.Format32bppArgb)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            Bitmap src = (Bitmap)original;
            if (width == src.Width && height == src.Height) Array.Copy(src.Pixels, Pixels, Pixels.Length);
            else
                using (Graphics g = Graphics.FromImage(this))
                {
                    g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(src, new Rectangle(0, 0, width, height));
                }
            HorizontalResolution = src.HorizontalResolution; VerticalResolution = src.VerticalResolution;
        }

        internal static byte[] ReadAll(Stream s)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[65536];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
            return ms.ToArray();
        }

        internal static Bitmap Decode(byte[] data)
        {
            return new Bitmap(data, true);
        }

        Bitmap(byte[] data, bool decode) { Load(data); }

        void Load(byte[] data)
        {
            long info = CanvasPal.ImageInfo(data);
            if (info == 0) throw new ArgumentException("Parameter is not valid.");
            width = (int)(info & 0xFFFFF);
            height = (int)((info >> 20) & 0xFFFFF);
            int count = (int)(info >> 40);
            int kind = CanvasPal.ImageFormat(data);
            RawFormat = kind == 1 ? ImageFormat.Bmp : kind == 2 ? ImageFormat.Png : kind == 3 ? ImageFormat.Jpeg : ImageFormat.Gif;
            format = kind == 3 ? PixelFormat.Format24bppRgb : kind == 4 ? PixelFormat.Format8bppIndexed : PixelFormat.Format32bppArgb;
            Pixels = new int[width * height];
            CanvasPal.ImageDecode(data, 0, Pixels);
            if (count > 1)
            {
                frames = new List<int[]>();
                byte[] delays = new byte[count * 4];
                for (int f = 0; f < count; f++)
                {
                    int[] px = new int[width * height];
                    CanvasPal.ImageDecode(data, f, px);
                    frames.Add(px);
                    int d = CanvasPal.ImageFrameDelay(data, f) / 10;
                    delays[f * 4] = (byte)d; delays[f * 4 + 1] = (byte)(d >> 8);
                }
                props.Add(new PropertyItem { Id = 0x5100, Type = 4, Len = delays.Length, Value = delays });
                props.Add(new PropertyItem { Id = 0x5101, Type = 3, Len = 2, Value = new byte[] { 0, 0 } });
            }
        }

        internal override int ImageWidth => width;
        internal override int ImageHeight => height;
        internal override PixelFormat ImagePixelFormat => format;
        internal override int FrameCount => frames == null ? 1 : frames.Count;
        internal bool Opaque => !IsAlphaPixelFormat(format) && format != PixelFormat.Format8bppIndexed;

        public override int SelectActiveFrame(FrameDimension dimension, int frameIndex)
        {
            if (frames == null) { if (frameIndex != 0) throw new ArgumentException("Parameter is not valid."); return 0; }
            if (frameIndex < 0 || frameIndex >= frames.Count) throw new ArgumentException("Parameter is not valid.");
            active = frameIndex;
            Array.Copy(frames[frameIndex], Pixels, Pixels.Length);
            return 0;
        }

        public static Bitmap FromHicon(IntPtr hicon) => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");
        public static Bitmap FromResource(IntPtr hinstance, string bitmapName) => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");
        public IntPtr GetHbitmap() => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");
        public IntPtr GetHbitmap(Color background) => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");
        public IntPtr GetHicon() => throw new PlatformNotSupportedException("GDI handles do not exist on this platform.");

        public Color GetPixel(int x, int y)
        {
            if (x < 0 || x >= width) throw new ArgumentOutOfRangeException(nameof(x), "Parameter must be positive and < Width.");
            if (y < 0 || y >= height) throw new ArgumentOutOfRangeException(nameof(y), "Parameter must be positive and < Height.");
            return Color.FromArgb(unchecked((int)CanvasPal.Unpremul(Pixels[y * width + x])));
        }

        public void SetPixel(int x, int y, Color color)
        {
            if (x < 0 || x >= width) throw new ArgumentOutOfRangeException(nameof(x), "Parameter must be positive and < Width.");
            if (y < 0 || y >= height) throw new ArgumentOutOfRangeException(nameof(y), "Parameter must be positive and < Height.");
            if (format == PixelFormat.Format8bppIndexed || format == PixelFormat.Format4bppIndexed || format == PixelFormat.Format1bppIndexed)
                throw new InvalidOperationException("SetPixel is not supported for images with indexed pixel formats.");
            uint argb = unchecked((uint)color.ToArgb());
            if (Opaque) argb |= 0xFF000000;
            Pixels[y * width + x] = CanvasPal.Premul(argb);
        }

        public void SetResolution(float xDpi, float yDpi) { HorizontalResolution = xDpi; VerticalResolution = yDpi; }

        public void MakeTransparent() => MakeTransparent(GetPixel(0, height - 1));
        public void MakeTransparent(Color transparentColor)
        {
            format = PixelFormat.Format32bppArgb;
            CanvasPal.Recolor(Pixels, Pixels.Length, transparentColor.ToArgb(), 0, 0);
        }

        public Bitmap Clone(RectangleF rect, PixelFormat format) => Clone(Rectangle.Round(rect), format);
        public Bitmap Clone(Rectangle rect, PixelFormat format)
        {
            if (rect.Width <= 0 || rect.Height <= 0 || rect.X < 0 || rect.Y < 0 || rect.Right > width || rect.Bottom > height)
                throw new OutOfMemoryException("Out of memory.");
            Bitmap b = new Bitmap(rect.Width, rect.Height, format);
            CanvasPal.CopyRect(Pixels, width, height, b.Pixels, b.width, b.height, rect.X, rect.Y, rect.Width, rect.Height, 0, 0);
            if (b.Opaque) b.ForceOpaque();
            b.HorizontalResolution = HorizontalResolution; b.VerticalResolution = VerticalResolution;
            return b;
        }

        internal void ForceOpaque()
        {
            using (Graphics g = Graphics.FromImage(this))
            {
                g.CompositingMode = Drawing2D.CompositingMode.SourceOver;
                g.FillRectangleBehind(Color.Black);
            }
        }

        public override object Clone()
        {
            Bitmap b = new Bitmap(width, height, format);
            Array.Copy(Pixels, b.Pixels, Pixels.Length);
            b.RawFormat = RawFormat; b.HorizontalResolution = HorizontalResolution; b.VerticalResolution = VerticalResolution;
            b.frames = frames; b.active = active;
            foreach (PropertyItem p in props) b.props.Add(p);
            return b;
        }

        // LockBits hands out a copy of the pixels in the asked layout in a
        // Marshal.AllocHGlobal buffer (on RustCLR a pointer into a managed
        // byte[]); UnlockBits copies it back when the lock allows writing.
        BitmapData locked;
        ImageLockMode lockMode;
        Rectangle lockRect;
        int lockLayout;

        static int Layout(PixelFormat f) => f switch
        {
            PixelFormat.Format32bppArgb => 1,
            PixelFormat.Format32bppPArgb => 2,
            PixelFormat.Format32bppRgb => 3,
            PixelFormat.Format24bppRgb => 4,
            _ => 0,
        };

        public BitmapData LockBits(Rectangle rect, ImageLockMode flags, PixelFormat format) => LockBits(rect, flags, format, new BitmapData());
        public BitmapData LockBits(Rectangle rect, ImageLockMode flags, PixelFormat format, BitmapData bitmapData)
        {
            if (bitmapData == null) throw new ArgumentNullException(nameof(bitmapData));
            if (locked != null) throw new InvalidOperationException("Bitmap region is already locked.");
            if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0 || rect.Right > width || rect.Bottom > height) throw new ArgumentException("Parameter is not valid.");
            int layout = Layout(format);
            if (layout == 0) throw new NotSupportedException("LockBits supports Format32bppArgb, Format32bppPArgb, Format32bppRgb and Format24bppRgb.");
            int bpp = layout == 4 ? 3 : 4;
            int stride = (rect.Width * bpp + 3) & ~3;
            IntPtr mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(stride * rect.Height);
            if ((flags & ImageLockMode.ReadOnly) != 0 || flags == ImageLockMode.UserInputBuffer)
                CanvasPal.LockOut(Pixels, width, height, rect.X, rect.Y, rect.Width, rect.Height, mem, stride, layout);
            bitmapData.Width = rect.Width; bitmapData.Height = rect.Height; bitmapData.Stride = stride;
            bitmapData.PixelFormat = format; bitmapData.Scan0 = mem;
            locked = bitmapData; lockMode = flags; lockRect = rect; lockLayout = layout;
            return bitmapData;
        }

        public void UnlockBits(BitmapData bitmapdata)
        {
            if (bitmapdata == null) throw new ArgumentNullException(nameof(bitmapdata));
            if (locked == null) return;
            if ((lockMode & ImageLockMode.WriteOnly) != 0)
            {
                CanvasPal.LockIn(bitmapdata.Scan0, bitmapdata.Stride, Pixels, width, height, lockRect.X, lockRect.Y, lockRect.Width, lockRect.Height, lockLayout);
                if (Opaque) ForceOpaque();
            }
            System.Runtime.InteropServices.Marshal.FreeHGlobal(bitmapdata.Scan0);
            locked = null;
        }
        public void ConvertFormat(PixelFormat format) { this.format = format; if (Opaque) ForceOpaque(); }

        public override void RotateFlip(RotateFlipType rotateFlipType)
        {
            int t = (int)rotateFlipType;
            int rot = t & 3;
            bool flipX = (t & 4) != 0;
            int nw = (rot & 1) != 0 ? height : width, nh = (rot & 1) != 0 ? width : height;
            // Rotate clockwise, then (for the *FlipX types) mirror horizontally.
            float a11, a12, a21, a22, adx, ady;
            switch (rot)
            {
                case 1: a11 = 0; a12 = 1; a21 = -1; a22 = 0; adx = height; ady = 0; break;
                case 2: a11 = -1; a12 = 0; a21 = 0; a22 = -1; adx = width; ady = height; break;
                case 3: a11 = 0; a12 = -1; a21 = 1; a22 = 0; adx = 0; ady = width; break;
                default: a11 = 1; a12 = 0; a21 = 0; a22 = 1; adx = 0; ady = 0; break;
            }
            if (flipX) { a11 = -a11; a21 = -a21; adx = nw - adx; }
            float[] xf = { a11, a12, a21, a22, adx, ady };
            int[] dst = new int[nw * nh];
            float[] rects = { 0, 0, width, height, 0, 0, width, height };
            CanvasPal.DrawImage(dst, nw, nh, Pixels, width, height, rects, xf, 1f, 0, 1, null);
            Pixels = dst; width = nw; height = nh;
        }

        internal override byte[] Encode(ImageFormat f, int quality)
        {
            int kind = f.Equals(ImageFormat.Bmp) || f.Equals(ImageFormat.MemoryBmp) ? 1 : f.Equals(ImageFormat.Jpeg) ? 3 : 2;
            if (f.Equals(ImageFormat.Gif) || f.Equals(ImageFormat.Tiff) || f.Equals(ImageFormat.Icon) || f.Equals(ImageFormat.Webp) || f.Equals(ImageFormat.Heif) || f.Equals(ImageFormat.Emf) || f.Equals(ImageFormat.Wmf) || f.Equals(ImageFormat.Exif))
                kind = 2; // written as PNG: no encoder for these
            return CanvasPal.ImageEncode(Pixels, width, height, kind, quality);
        }
    }
}

namespace System.Drawing.Imaging
{
    public sealed class ImageFormat
    {
        public ImageFormat(Guid guid) { Guid = guid; }
        public Guid Guid { get; }

        static readonly Guid memoryBmp = new Guid("b96b3caa-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid bmp = new Guid("b96b3cab-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid emf = new Guid("b96b3cac-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid wmf = new Guid("b96b3cad-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid jpeg = new Guid("b96b3cae-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid png = new Guid("b96b3caf-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid gif = new Guid("b96b3cb0-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid tiff = new Guid("b96b3cb1-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid exif = new Guid("b96b3cb2-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid icon = new Guid("b96b3cb5-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid heif = new Guid("b96b3cb6-0728-11d3-9d7b-0000f81ef32e");
        static readonly Guid webp = new Guid("b96b3cb7-0728-11d3-9d7b-0000f81ef32e");

        public static ImageFormat MemoryBmp => new ImageFormat(memoryBmp);
        public static ImageFormat Bmp => new ImageFormat(bmp);
        public static ImageFormat Emf => new ImageFormat(emf);
        public static ImageFormat Wmf => new ImageFormat(wmf);
        public static ImageFormat Jpeg => new ImageFormat(jpeg);
        public static ImageFormat Png => new ImageFormat(png);
        public static ImageFormat Gif => new ImageFormat(gif);
        public static ImageFormat Tiff => new ImageFormat(tiff);
        public static ImageFormat Exif => new ImageFormat(exif);
        public static ImageFormat Icon => new ImageFormat(icon);
        public static ImageFormat Heif => new ImageFormat(heif);
        public static ImageFormat Webp => new ImageFormat(webp);

        public override bool Equals(object o) => o is ImageFormat f && f.Guid == Guid;
        public override int GetHashCode() => Guid.GetHashCode();
        public override string ToString()
        {
            if (Guid == memoryBmp) return "MemoryBMP";
            if (Guid == bmp) return "Bmp";
            if (Guid == emf) return "Emf";
            if (Guid == wmf) return "Wmf";
            if (Guid == jpeg) return "Jpeg";
            if (Guid == png) return "Png";
            if (Guid == gif) return "Gif";
            if (Guid == tiff) return "Tiff";
            if (Guid == exif) return "Exif";
            if (Guid == icon) return "Icon";
            if (Guid == heif) return "Heif";
            if (Guid == webp) return "Webp";
            return "[ImageFormat: " + Guid + "]";
        }
    }

    public sealed class FrameDimension
    {
        public FrameDimension(Guid guid) { Guid = guid; }
        public Guid Guid { get; }
        public static FrameDimension Time => new FrameDimension(new Guid("6aedbd6d-3fb5-418a-83a6-7f45229dc872"));
        public static FrameDimension Resolution => new FrameDimension(new Guid("84236f7b-3bd3-428f-8dab-4ea1439ca315"));
        public static FrameDimension Page => new FrameDimension(new Guid("7462dc86-6180-4c7e-8e3f-ee7333a7a483"));
        public override bool Equals(object o) => o is FrameDimension f && f.Guid == Guid;
        public override int GetHashCode() => Guid.GetHashCode();
    }

    public sealed class PropertyItem
    {
        internal PropertyItem() { }
        public int Id { get; set; }
        public int Len { get; set; }
        public short Type { get; set; }
        public byte[] Value { get; set; }
    }

    public sealed class ColorPalette
    {
        public ColorPalette() { Entries = new Color[0]; }
        public ColorPalette(int count) { Entries = new Color[count]; }
        public int Flags { get; }
        public Color[] Entries { get; }
    }

    public sealed class BitmapData
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int Stride { get; set; }
        public PixelFormat PixelFormat { get; set; }
        public IntPtr Scan0 { get; set; }
        public int Reserved { get; set; }
    }

    public sealed class Encoder
    {
        public Encoder(Guid guid) { Guid = guid; }
        public Guid Guid { get; }
        public static readonly Encoder Compression = new Encoder(new Guid("e09d739d-ccd4-44ee-8eba-3fbf8be4fc58"));
        public static readonly Encoder ColorDepth = new Encoder(new Guid("66087055-ad66-4c7c-9a18-38a2310b8337"));
        public static readonly Encoder ScanMethod = new Encoder(new Guid("3a4e2661-3109-4e56-8536-42c156e7dcfa"));
        public static readonly Encoder Version = new Encoder(new Guid("24d18c76-814a-41a4-bf53-1c219cccf797"));
        public static readonly Encoder RenderMethod = new Encoder(new Guid("6d42c53a-229a-4825-8bb7-5c99e2b9a8b8"));
        public static readonly Encoder Quality = new Encoder(new Guid("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb"));
        public static readonly Encoder Transformation = new Encoder(new Guid("8d0eb2d1-a58e-4ea8-aa14-108074b7b6f9"));
        public static readonly Encoder LuminanceTable = new Encoder(new Guid("edb33bce-0266-4a77-b904-27216099e717"));
        public static readonly Encoder ChrominanceTable = new Encoder(new Guid("f2e455dc-09b3-4316-8260-676ada32481c"));
        public static readonly Encoder SaveFlag = new Encoder(new Guid("292266fc-ac40-47bf-8cfc-a85b89a655de"));
    }

    public sealed class EncoderParameter : IDisposable
    {
        public EncoderParameter(Encoder encoder, long value) { Encoder = encoder; Value = value; NumberOfValues = 1; }
        public EncoderParameter(Encoder encoder, byte value) { Encoder = encoder; Value = value; NumberOfValues = 1; }
        public EncoderParameter(Encoder encoder, short value) { Encoder = encoder; Value = value; NumberOfValues = 1; }
        public EncoderParameter(Encoder encoder, int numerator, int denominator) { Encoder = encoder; Value = denominator == 0 ? 0 : numerator / denominator; NumberOfValues = 1; }
        public Encoder Encoder { get; set; }
        internal long Value;
        public int NumberOfValues { get; }
        public EncoderParameterValueType Type => EncoderParameterValueType.ValueTypeLong;
        public EncoderParameterValueType ValueType => EncoderParameterValueType.ValueTypeLong;
        public void Dispose() { }
    }

    public enum EncoderParameterValueType
    {
        ValueTypeByte = 1, ValueTypeAscii = 2, ValueTypeShort = 3, ValueTypeLong = 4, ValueTypeRational = 5,
        ValueTypeLongRange = 6, ValueTypeUndefined = 7, ValueTypeRationalRange = 8, ValueTypePointer = 9,
    }

    public sealed class EncoderParameters : IDisposable
    {
        public EncoderParameters() : this(1) { }
        public EncoderParameters(int count) { Param = new EncoderParameter[count]; }
        public EncoderParameter[] Param { get; set; }
        public void Dispose() { }
    }

    public sealed class ImageCodecInfo
    {
        internal ImageCodecInfo() { }
        public Guid Clsid { get; set; }
        public Guid FormatID { get; set; }
        public string CodecName { get; set; }
        public string DllName { get; set; }
        public string FormatDescription { get; set; }
        public string FilenameExtension { get; set; }
        public string MimeType { get; set; }
        public ImageCodecFlags Flags { get; set; }
        public int Version { get; set; }
        public byte[][] SignaturePatterns { get; set; }
        public byte[][] SignatureMasks { get; set; }

        static ImageCodecInfo Make(ImageFormat f, string name, string ext, string mime, string desc, bool encoder) => new ImageCodecInfo
        {
            Clsid = f.Guid, FormatID = f.Guid, CodecName = "Built-in " + name + " Codec", FormatDescription = desc,
            FilenameExtension = ext, MimeType = mime, Version = 1,
            Flags = (encoder ? ImageCodecFlags.Encoder : 0) | ImageCodecFlags.Decoder | ImageCodecFlags.SupportBitmap | ImageCodecFlags.Builtin,
        };

        public static ImageCodecInfo[] GetImageEncoders() => new[]
        {
            Make(ImageFormat.Bmp, "BMP", "*.BMP;*.DIB;*.RLE", "image/bmp", "BMP", true),
            Make(ImageFormat.Jpeg, "JPEG", "*.JPG;*.JPEG;*.JPE;*.JFIF", "image/jpeg", "JPEG", true),
            Make(ImageFormat.Png, "PNG", "*.PNG", "image/png", "PNG", true),
        };

        public static ImageCodecInfo[] GetImageDecoders() => new[]
        {
            Make(ImageFormat.Bmp, "BMP", "*.BMP;*.DIB;*.RLE", "image/bmp", "BMP", false),
            Make(ImageFormat.Jpeg, "JPEG", "*.JPG;*.JPEG;*.JPE;*.JFIF", "image/jpeg", "JPEG", false),
            Make(ImageFormat.Gif, "GIF", "*.GIF", "image/gif", "GIF", false),
            Make(ImageFormat.Png, "PNG", "*.PNG", "image/png", "PNG", false),
        };
    }

    public sealed class ColorMatrix
    {
        internal readonly float[] M = new float[25];

        public ColorMatrix() { M[0] = M[6] = M[12] = M[18] = M[24] = 1; }
        public ColorMatrix(float[][] newColorMatrix)
        {
            if (newColorMatrix == null) throw new ArgumentNullException(nameof(newColorMatrix));
            for (int r = 0; r < 5 && r < newColorMatrix.Length; r++)
                for (int c = 0; c < 5 && c < newColorMatrix[r].Length; c++)
                    M[r * 5 + c] = newColorMatrix[r][c];
        }
        public ColorMatrix(ReadOnlySpan<float> newColorMatrix)
        {
            for (int i = 0; i < 25 && i < newColorMatrix.Length; i++) M[i] = newColorMatrix[i];
        }

        public float this[int row, int column] { get => M[row * 5 + column]; set => M[row * 5 + column] = value; }
        public float Matrix00 { get => M[0]; set => M[0] = value; }
        public float Matrix01 { get => M[1]; set => M[1] = value; }
        public float Matrix02 { get => M[2]; set => M[2] = value; }
        public float Matrix03 { get => M[3]; set => M[3] = value; }
        public float Matrix04 { get => M[4]; set => M[4] = value; }
        public float Matrix10 { get => M[5]; set => M[5] = value; }
        public float Matrix11 { get => M[6]; set => M[6] = value; }
        public float Matrix12 { get => M[7]; set => M[7] = value; }
        public float Matrix13 { get => M[8]; set => M[8] = value; }
        public float Matrix14 { get => M[9]; set => M[9] = value; }
        public float Matrix20 { get => M[10]; set => M[10] = value; }
        public float Matrix21 { get => M[11]; set => M[11] = value; }
        public float Matrix22 { get => M[12]; set => M[12] = value; }
        public float Matrix23 { get => M[13]; set => M[13] = value; }
        public float Matrix24 { get => M[14]; set => M[14] = value; }
        public float Matrix30 { get => M[15]; set => M[15] = value; }
        public float Matrix31 { get => M[16]; set => M[16] = value; }
        public float Matrix32 { get => M[17]; set => M[17] = value; }
        public float Matrix33 { get => M[18]; set => M[18] = value; }
        public float Matrix34 { get => M[19]; set => M[19] = value; }
        public float Matrix40 { get => M[20]; set => M[20] = value; }
        public float Matrix41 { get => M[21]; set => M[21] = value; }
        public float Matrix42 { get => M[22]; set => M[22] = value; }
        public float Matrix43 { get => M[23]; set => M[23] = value; }
        public float Matrix44 { get => M[24]; set => M[24] = value; }
    }

    public sealed class ImageAttributes : ICloneable, IDisposable
    {
        internal ColorMatrix Matrix;
        internal bool HasKey;
        internal Color KeyLow, KeyHigh;
        internal Drawing2D.WrapMode Wrap = Drawing2D.WrapMode.Clamp;
        internal float Gamma = 1f;

        public ImageAttributes() { }
        public void Dispose() { }
        public object Clone() => MemberwiseClone();

        public void SetColorMatrix(ColorMatrix newColorMatrix) => Matrix = newColorMatrix;
        public void SetColorMatrix(ColorMatrix newColorMatrix, ColorMatrixFlag flags) => Matrix = newColorMatrix;
        public void SetColorMatrix(ColorMatrix newColorMatrix, ColorMatrixFlag mode, ColorAdjustType type) => Matrix = newColorMatrix;
        public void ClearColorMatrix() => Matrix = null;
        public void ClearColorMatrix(ColorAdjustType type) => Matrix = null;
        public void SetColorKey(Color colorLow, Color colorHigh) { HasKey = true; KeyLow = colorLow; KeyHigh = colorHigh; }
        public void SetColorKey(Color colorLow, Color colorHigh, ColorAdjustType type) => SetColorKey(colorLow, colorHigh);
        public void ClearColorKey() => HasKey = false;
        public void ClearColorKey(ColorAdjustType type) => HasKey = false;
        public void SetWrapMode(Drawing2D.WrapMode mode) => Wrap = mode;
        public void SetWrapMode(Drawing2D.WrapMode mode, Color color) => Wrap = mode;
        public void SetWrapMode(Drawing2D.WrapMode mode, Color color, bool clamp) => Wrap = mode;
        public void SetGamma(float gamma) => Gamma = gamma;
        public void SetGamma(float gamma, ColorAdjustType type) => Gamma = gamma;
        public void ClearGamma() => Gamma = 1f;
        public void ClearGamma(ColorAdjustType type) => Gamma = 1f;

        /// <summary>The image's pixels with the key and matrix applied (a copy).</summary>
        internal int[] Apply(int[] px)
        {
            if (!HasKey && Matrix == null) return px;
            int[] copy = (int[])px.Clone();
            if (HasKey)
            {
                int r = (KeyLow.R + KeyHigh.R) / 2, g = (KeyLow.G + KeyHigh.G) / 2, b = (KeyLow.B + KeyHigh.B) / 2;
                int tol = Math.Max(Math.Abs(KeyHigh.R - KeyLow.R), Math.Max(Math.Abs(KeyHigh.G - KeyLow.G), Math.Abs(KeyHigh.B - KeyLow.B))) / 2;
                CanvasPal.Recolor(copy, copy.Length, Color.FromArgb(255, r, g, b).ToArgb(), 0, tol);
            }
            if (Matrix != null) CanvasPal.ColorMatrix(copy, copy.Length, Matrix.M);
            return copy;
        }
    }
}
