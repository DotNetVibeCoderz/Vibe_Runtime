using System;
using System.Collections.Generic;
using System.IO;

namespace SkiaSharp
{
    public class SKBitmap : SKObject
    {
        internal int[] Px = new int[0];
        SKImageInfo info;
        bool immutable;

        public SKBitmap() { }
        public SKBitmap(int width, int height, bool isOpaque = false) : this(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, isOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul)) { }
        public SKBitmap(int width, int height, SKColorType colorType, SKAlphaType alphaType) : this(new SKImageInfo(width, height, colorType, alphaType)) { }
        public SKBitmap(SKImageInfo info) { if (!TryAllocPixels(info)) throw new Exception("Unable to allocate pixels for the bitmap."); }
        public SKBitmap(SKImageInfo info, int rowBytes) : this(info) { }
        public SKBitmap(SKImageInfo info, SKBitmapAllocFlags flags) : this(info) { }

        internal static SKBitmap Wrap(int[] px, int w, int h)
        {
            SKBitmap b = new SKBitmap();
            b.info = new SKImageInfo(w, h);
            b.Px = px;
            return b;
        }

        public bool ReadyToDraw => Px.Length > 0;
        public SKImageInfo Info => info;
        public int Width => info.Width;
        public int Height => info.Height;
        public SKColorType ColorType => info.ColorType;
        public SKAlphaType AlphaType => info.AlphaType;
        public int BytesPerPixel => info.BytesPerPixel;
        public int RowBytes => info.RowBytes;
        public int ByteCount => info.BytesSize;
        public bool IsEmpty => info.IsEmpty;
        public bool IsNull => Px.Length == 0;
        public bool DrawsNothing => IsEmpty || IsNull;
        public bool IsImmutable => immutable;
        internal bool Opaque => info.AlphaType == SKAlphaType.Opaque;

        public bool TryAllocPixels(SKImageInfo info)
        {
            if (info.Width < 0 || info.Height < 0 || (long)info.Width * info.Height > 64L * 1024 * 1024) return false;
            this.info = info;
            Px = new int[info.Width * info.Height];
            if (Opaque) CanvasPal.Clear(Px, info.Width, info.Height, unchecked((int)0xFF000000));
            return true;
        }
        public bool TryAllocPixels(SKImageInfo info, int rowBytes) => TryAllocPixels(info);
        public bool TryAllocPixels(SKImageInfo info, SKBitmapAllocFlags flags) => TryAllocPixels(info);
        public void Reset() { info = SKImageInfo.Empty; Px = new int[0]; }
        public void SetImmutable() => immutable = true;

        public void Erase(SKColor color)
        {
            uint c = (uint)color;
            if (Opaque) c |= 0xFF000000;
            CanvasPal.Clear(Px, Width, Height, unchecked((int)c));
        }
        public void Erase(SKColor color, SKRectI rect)
        {
            using (SKCanvas cv = new SKCanvas(this))
            {
                cv.ClipRect(rect);
                cv.Clear(color);
            }
        }

        public SKColor GetPixel(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return SKColor.Empty;
            return new SKColor(CanvasPal.Unpremul(Px[y * Width + x]));
        }

        public void SetPixel(int x, int y, SKColor color)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            uint c = (uint)color;
            if (Opaque) c |= 0xFF000000;
            Px[y * Width + x] = CanvasPal.Premul(c);
        }

        /// <summary>Unpremultiplied colours, row by row.</summary>
        public SKColor[] Pixels
        {
            get
            {
                int[] argb = new int[Px.Length];
                CanvasPal.ToArgb(Px, argb, Px.Length);
                SKColor[] r = new SKColor[argb.Length];
                for (int i = 0; i < r.Length; i++) r[i] = new SKColor((uint)argb[i]);
                return r;
            }
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                int[] argb = new int[Math.Min(value.Length, Px.Length)];
                for (int i = 0; i < argb.Length; i++) argb[i] = unchecked((int)(uint)value[i]);
                CanvasPal.FromArgb(argb, Px, argb.Length);
            }
        }

        /// <summary>The pixel bytes in the bitmap's colour type (Bgra8888 or
        /// Rgba8888, premultiplied unless the alpha type says otherwise).</summary>
        public byte[] Bytes
        {
            get
            {
                int n = Px.Length;
                byte[] b = new byte[n * 4];
                bool unpremul = info.AlphaType == SKAlphaType.Unpremul;
                int[] src = Px;
                if (unpremul) { src = new int[n]; CanvasPal.ToArgb(Px, src, n); }
                for (int i = 0; i < n; i++)
                {
                    uint p = (uint)src[i];
                    byte r, g, bl, a;
                    if (unpremul) { a = (byte)(p >> 24); r = (byte)(p >> 16); g = (byte)(p >> 8); bl = (byte)p; }
                    else { r = (byte)p; g = (byte)(p >> 8); bl = (byte)(p >> 16); a = (byte)(p >> 24); }
                    if (info.ColorType == SKColorType.Rgba8888) { b[i * 4] = r; b[i * 4 + 1] = g; b[i * 4 + 2] = bl; }
                    else { b[i * 4] = bl; b[i * 4 + 1] = g; b[i * 4 + 2] = r; }
                    b[i * 4 + 3] = a;
                }
                return b;
            }
        }

        public bool CanCopyTo(SKColorType colorType) => colorType == SKColorType.Bgra8888 || colorType == SKColorType.Rgba8888;
        public SKBitmap Copy() => Copy(ColorType);
        public SKBitmap Copy(SKColorType colorType)
        {
            SKBitmap b = new SKBitmap(info.WithColorType(colorType));
            Array.Copy(Px, b.Px, Px.Length);
            return b;
        }
        public bool CopyTo(SKBitmap destination) => CopyTo(destination, ColorType);
        public bool CopyTo(SKBitmap destination, SKColorType colorType)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.TryAllocPixels(info.WithColorType(colorType));
            Array.Copy(Px, destination.Px, Px.Length);
            return true;
        }
        public bool ExtractSubset(SKBitmap destination, SKRectI subset)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            SKRectI r = SKRectI.Intersect(subset, SKRectI.Create(Width, Height));
            if (r.IsEmpty) return false;
            destination.TryAllocPixels(info.WithSize(r.Width, r.Height));
            CanvasPal.CopyRect(Px, Width, Height, destination.Px, r.Width, r.Height, r.Left, r.Top, r.Width, r.Height, 0, 0);
            return true;
        }
        public bool ExtractAlpha(SKBitmap destination) => ExtractAlpha(destination, out _);
        public bool ExtractAlpha(SKBitmap destination, out SKPointI offset)
        {
            offset = SKPointI.Empty;
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.TryAllocPixels(new SKImageInfo(Width, Height, SKColorType.Alpha8));
            for (int i = 0; i < Px.Length; i++) destination.Px[i] = (int)((uint)Px[i] & 0xFF000000) | 0;
            return true;
        }
        public bool ExtractAlpha(SKBitmap destination, SKPaint paint) => ExtractAlpha(destination);
        public bool ExtractAlpha(SKBitmap destination, SKPaint paint, out SKPointI offset) => ExtractAlpha(destination, out offset);

        public static SKImageInfo DecodeBounds(Stream stream) => DecodeBounds(SKData.Create(stream).Bytes);
        public static SKImageInfo DecodeBounds(SKData data) => DecodeBounds(data?.Bytes);
        public static SKImageInfo DecodeBounds(string filename) => File.Exists(filename) ? DecodeBounds(File.ReadAllBytes(filename)) : SKImageInfo.Empty;
        public static SKImageInfo DecodeBounds(byte[] buffer)
        {
            if (buffer == null) return SKImageInfo.Empty;
            long i = CanvasPal.ImageInfo(buffer);
            return i == 0 ? SKImageInfo.Empty : new SKImageInfo((int)(i & 0xFFFFF), (int)((i >> 20) & 0xFFFFF));
        }

        public static SKBitmap Decode(SKCodec codec) => codec?.Decode();
        public static SKBitmap Decode(SKCodec codec, SKImageInfo bitmapInfo)
        {
            SKBitmap b = codec?.Decode();
            if (b == null) return null;
            return b.Width == bitmapInfo.Width && b.Height == bitmapInfo.Height ? b : b.Resize(bitmapInfo, SKFilterQuality.Medium);
        }

        // The pixels as raw memory (GetPixels): a byte buffer in the bitmap's
        // color type, refreshed from the bitmap on every GetPixels and copied
        // back by NotifyPixelsChanged -- the order every SkiaSharp client
        // follows (Avalonia's WriteableBitmap: Lock = GetPixels, unlock =
        // NotifyPixelsChanged). There is no shared address underneath.
        IntPtr mirror;
        int mirrorBytes;
        // Handed out and not yet given back: the caller may be writing it, so
        // the memory is the truth until NotifyPixelsChanged. Avalonia reads
        // Address (= GetPixels) once per row while copying into a bitmap;
        // refreshing it from Px each time wiped the rows already copied.
        bool handedOut;

        public IntPtr GetPixels() => GetPixels(out _);
        public IntPtr GetPixels(out IntPtr length)
        {
            int bytes = Math.Max(4, RowBytes * Height);
            if (mirror == IntPtr.Zero || mirrorBytes != bytes)
            {
                if (mirror != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(mirror);
                mirror = System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes);
                mirrorBytes = bytes;
                handedOut = false;
            }
            if (!handedOut)
            {
                CanvasPal.PixelsToPtr(Px, Width, Height, mirror, RowBytes, ColorType == SKColorType.Bgra8888 ? 1 : 0);
                handedOut = true;
            }
            length = (IntPtr)bytes;
            return mirror;
        }
        public void NotifyPixelsChanged()
        {
            if (mirror != IntPtr.Zero) SKSurface.FlushOver(mirror);
            handedOut = false;
            if (mirror != IntPtr.Zero)
                CanvasPal.PtrToPixels(mirror, RowBytes, Px, Width, Height, ColorType == SKColorType.Bgra8888 ? 1 : 0);
        }
        /// <summary>Copies pixels from the pointer (the bitmap keeps its own).</summary>
        public bool InstallPixels(SKImageInfo info, IntPtr pixels) => InstallPixels(info, pixels, info.RowBytes, null, null);
        public bool InstallPixels(SKImageInfo info, IntPtr pixels, int rowBytes) => InstallPixels(info, pixels, rowBytes, null, null);
        public bool InstallPixels(SKImageInfo info, IntPtr pixels, int rowBytes, SKBitmapReleaseDelegate releaseProc) => InstallPixels(info, pixels, rowBytes, releaseProc, null);
        public bool InstallPixels(SKImageInfo info, IntPtr pixels, int rowBytes, SKBitmapReleaseDelegate releaseProc, object context)
        {
            if (!TryAllocPixels(info)) return false;
            bool ok = CanvasPal.PtrToPixels(pixels, rowBytes, Px, info.Width, info.Height, info.ColorType == SKColorType.Bgra8888 ? 1 : 0);
            releaseProc?.Invoke(pixels, context);
            return ok;
        }
        public bool InstallPixels(SKPixmap pixmap) { if (pixmap == null || !TryAllocPixels(pixmap.Info)) return false; Array.Copy(pixmap.Bitmap.Px, Px, Px.Length); return true; }
        public SKPixmap PeekPixels() => new SKPixmap(this);
        public bool PeekPixels(SKPixmap pixmap) => pixmap != null;

        public static SKBitmap Decode(Stream stream) => stream == null ? throw new ArgumentNullException(nameof(stream)) : Decode(SKData.Create(stream).Bytes);
        public static SKBitmap Decode(Stream stream, SKImageInfo bitmapInfo) => Decode(stream)?.Resize(bitmapInfo, SKFilterQuality.Medium);
        public static SKBitmap Decode(SKData data) => data == null ? throw new ArgumentNullException(nameof(data)) : Decode(data.Bytes);
        public static SKBitmap Decode(SKData data, SKImageInfo bitmapInfo) => Decode(data)?.Resize(bitmapInfo, SKFilterQuality.Medium);
        public static SKBitmap Decode(string filename) => File.Exists(filename) ? Decode(File.ReadAllBytes(filename)) : null;
        public static SKBitmap Decode(string filename, SKImageInfo bitmapInfo) => Decode(filename)?.Resize(bitmapInfo, SKFilterQuality.Medium);
        public static SKBitmap Decode(byte[] buffer, SKImageInfo bitmapInfo) => Decode(buffer)?.Resize(bitmapInfo, SKFilterQuality.Medium);
        public static SKBitmap Decode(byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            long i = CanvasPal.ImageInfo(buffer);
            if (i == 0) return null;
            int w = (int)(i & 0xFFFFF), h = (int)((i >> 20) & 0xFFFFF);
            SKBitmap b = new SKBitmap(new SKImageInfo(w, h));
            CanvasPal.ImageDecode(buffer, 0, b.Px);
            return b;
        }

        public SKBitmap Resize(SKImageInfo info, SKFilterQuality quality) => Scaled(info.Width, info.Height, quality == SKFilterQuality.None ? 0 : quality == SKFilterQuality.High ? 2 : 1);
        public SKBitmap Resize(SKSizeI size, SKFilterQuality quality) => Scaled(size.Width, size.Height, quality == SKFilterQuality.None ? 0 : quality == SKFilterQuality.High ? 2 : 1);
        public SKBitmap Resize(SKImageInfo info, SKSamplingOptions sampling) => Scaled(info.Width, info.Height, sampling.Quality);
        public SKBitmap Resize(SKSizeI size, SKSamplingOptions sampling) => Scaled(size.Width, size.Height, sampling.Quality);
        SKBitmap Scaled(int w, int h, int quality)
        {
            if (w <= 0 || h <= 0) return null;
            SKBitmap b = new SKBitmap(info.WithSize(w, h));
            CanvasPal.DrawImage(b.Px, w, h, Px, Width, Height, new float[] { 0, 0, Width, Height, 0, 0, w, h }, null, 1, quality, 1, null);
            return b;
        }
        public bool ScalePixels(SKBitmap destination, SKFilterQuality quality)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            CanvasPal.DrawImage(destination.Px, destination.Width, destination.Height, Px, Width, Height, new float[] { 0, 0, Width, Height, 0, 0, destination.Width, destination.Height }, null, 1, quality == SKFilterQuality.None ? 0 : 1, 1, null);
            return true;
        }
        public bool ScalePixels(SKBitmap destination, SKSamplingOptions sampling) => ScalePixels(destination, sampling.Quality == 0 ? SKFilterQuality.None : SKFilterQuality.Medium);

        public static SKBitmap FromImage(SKImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            SKBitmap b = new SKBitmap(image.Info);
            Array.Copy(image.Px, b.Px, b.Px.Length);
            return b;
        }

        internal static int Format(SKEncodedImageFormat f) => f == SKEncodedImageFormat.Bmp ? 1 : f == SKEncodedImageFormat.Jpeg ? 3 : 2;

        public SKData Encode(SKEncodedImageFormat format, int quality) => SKData.Wrap(CanvasPal.ImageEncode(Px, Width, Height, Format(format), quality));
        public bool Encode(Stream dst, SKEncodedImageFormat format, int quality)
        {
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            byte[] b = CanvasPal.ImageEncode(Px, Width, Height, Format(format), quality);
            dst.Write(b, 0, b.Length);
            return b.Length > 0;
        }

        public SKShader ToShader() => SKShader.CreateBitmap(this);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy) => SKShader.CreateBitmap(this, tmx, tmy);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKMatrix localMatrix) => SKShader.CreateBitmap(this, tmx, tmy, localMatrix);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKSamplingOptions sampling) => SKShader.Image(Px, Width, Height, tmx, tmy, sampling.Quality, SKMatrix.Identity);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKFilterQuality quality) => SKShader.Image(Px, Width, Height, tmx, tmy, quality == SKFilterQuality.None ? 0 : 1, SKMatrix.Identity);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKSamplingOptions sampling, SKMatrix localMatrix) => SKShader.Image(Px, Width, Height, tmx, tmy, sampling.Quality, localMatrix);
        public SKShader ToShader(SKShaderTileMode tmx, SKShaderTileMode tmy, SKFilterQuality quality, SKMatrix localMatrix) => SKShader.Image(Px, Width, Height, tmx, tmy, quality == SKFilterQuality.None ? 0 : 1, localMatrix);
    }

    public sealed class SKImage : SKObject
    {
        internal int[] Px;
        readonly SKImageInfo info;
        readonly byte[] encoded;
        static uint ids;

        SKImage(int[] px, SKImageInfo info, byte[] encoded) { Px = px; this.info = info; this.encoded = encoded; UniqueId = ++ids; }

        public int Width => info.Width;
        public int Height => info.Height;
        public uint UniqueId { get; }
        public SKAlphaType AlphaType => info.AlphaType;
        public SKColorType ColorType => info.ColorType;
        public bool IsAlphaOnly => info.ColorType == SKColorType.Alpha8;
        public SKData EncodedData => encoded == null ? null : SKData.CreateCopy(encoded);
        public SKImageInfo Info => info;
        public bool IsTextureBacked => false;
        public bool IsLazyGenerated => false;

        public static SKImage Create(SKImageInfo info) => new SKImage(new int[info.Width * info.Height], info, null);
        public static SKImage FromBitmap(SKBitmap bitmap)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            return new SKImage((int[])bitmap.Px.Clone(), bitmap.Info, null);
        }
        internal static SKImage FromPixels(int[] px, int w, int h) => new SKImage(px, new SKImageInfo(w, h), null);

        public static SKImage FromEncodedData(byte[] data)
        {
            SKBitmap b = data == null ? null : SKBitmap.Decode(data);
            return b == null ? null : new SKImage(b.Px, b.Info, (byte[])data.Clone());
        }
        public static SKImage FromEncodedData(SKData data) => data == null ? null : FromEncodedData(data.Bytes);
        public static SKImage FromEncodedData(SKData data, SKRectI subset) => FromEncodedData(data)?.Subset(subset);
        public static SKImage FromEncodedData(Stream data) => data == null ? null : FromEncodedData(SKData.Create(data).Bytes);
        public static SKImage FromEncodedData(string filename) => File.Exists(filename) ? FromEncodedData(File.ReadAllBytes(filename)) : null;

        public static SKImage FromPixelCopy(SKImageInfo info, byte[] pixels) => FromPixelCopy(info, pixels, info.RowBytes);
        public static SKImage FromPixelCopy(SKImageInfo info, byte[] pixels, int rowBytes)
        {
            if (pixels == null) throw new ArgumentNullException(nameof(pixels));
            int n = info.Width * info.Height;
            int[] argb = new int[n];
            bool rgba = info.ColorType == SKColorType.Rgba8888;
            for (int y = 0; y < info.Height; y++)
                for (int x = 0; x < info.Width; x++)
                {
                    int o = y * rowBytes + x * 4;
                    if (o + 3 >= pixels.Length) break;
                    byte c0 = pixels[o], c1 = pixels[o + 1], c2 = pixels[o + 2], a = pixels[o + 3];
                    byte r = rgba ? c0 : c2, b = rgba ? c2 : c0;
                    argb[y * info.Width + x] = a << 24 | r << 16 | c1 << 8 | b;
                }
            int[] px = new int[n];
            if (info.AlphaType == SKAlphaType.Unpremul) CanvasPal.FromArgb(argb, px, n);
            else
                for (int i = 0; i < n; i++)
                {
                    uint p = (uint)argb[i];
                    px[i] = (int)((p & 0xFF000000) | (p & 0xFF) << 16 | (p & 0xFF00) | (p >> 16) & 0xFF);
                }
            return new SKImage(px, info, null);
        }
        public static SKImage FromPixelCopy(SKImageInfo info, Stream pixels) => FromPixelCopy(info, SKData.Create(pixels).Bytes);
        public static SKImage FromPixelCopy(SKImageInfo info, Stream pixels, int rowBytes) => FromPixelCopy(info, SKData.Create(pixels).Bytes, rowBytes);
        public static SKImage FromPixels(SKImageInfo info, IntPtr pixels) => FromPixels(info, pixels, info.RowBytes);
        public static SKImage FromPixels(SKImageInfo info, IntPtr pixels, int rowBytes)
        {
            int[] px = new int[info.Width * info.Height];
            if (!CanvasPal.PtrToPixels(pixels, rowBytes, px, info.Width, info.Height, info.ColorType == SKColorType.Bgra8888 ? 1 : 0)) return null;
            return new SKImage(px, info, null);
        }
        public static SKImage FromPixelCopy(SKImageInfo info, IntPtr pixels) => FromPixels(info, pixels, info.RowBytes);
        public static SKImage FromPixelCopy(SKImageInfo info, IntPtr pixels, int rowBytes) => FromPixels(info, pixels, rowBytes);
        public static SKImage FromPixels(SKPixmap pixmap) => pixmap == null ? null : FromBitmap(pixmap.Bitmap);
        public static SKImage FromPicture(SKPicture picture, SKSizeI dimensions) => FromPicture(picture, dimensions, SKMatrix.Identity, null);
        public static SKImage FromPicture(SKPicture picture, SKSizeI dimensions, SKMatrix matrix) => FromPicture(picture, dimensions, matrix, null);
        public static SKImage FromPicture(SKPicture picture, SKSizeI dimensions, SKPaint paint) => FromPicture(picture, dimensions, SKMatrix.Identity, paint);
        public static SKImage FromPicture(SKPicture picture, SKSizeI dimensions, SKMatrix matrix, SKPaint paint)
        {
            if (picture == null) throw new ArgumentNullException(nameof(picture));
            SKBitmap b = new SKBitmap(new SKImageInfo(dimensions.Width, dimensions.Height));
            using (SKCanvas c = new SKCanvas(b))
            {
                c.SetMatrix(matrix);
                c.DrawPicture(picture, paint);
            }
            return FromBitmap(b);
        }
        public bool ScalePixels(SKPixmap dst, SKFilterQuality quality)
        {
            if (dst == null) throw new ArgumentNullException(nameof(dst));
            CanvasPal.DrawImage(dst.Bitmap.Px, dst.Width, dst.Height, Px, Width, Height, new float[] { 0, 0, Width, Height, 0, 0, dst.Width, dst.Height }, null, 1, quality == SKFilterQuality.None ? 0 : 1, 1, null);
            return true;
        }
        public bool ScalePixels(SKPixmap dst, SKSamplingOptions sampling) => ScalePixels(dst, sampling.Quality == 0 ? SKFilterQuality.None : SKFilterQuality.Medium);
        public bool ReadPixels(SKImageInfo dstInfo, IntPtr dstPixels) => ReadPixels(dstInfo, dstPixels, dstInfo.RowBytes, 0, 0, SKImageCachingHint.Allow);
        public bool ReadPixels(SKImageInfo dstInfo, IntPtr dstPixels, int dstRowBytes) => ReadPixels(dstInfo, dstPixels, dstRowBytes, 0, 0, SKImageCachingHint.Allow);
        public bool ReadPixels(SKImageInfo dstInfo, IntPtr dstPixels, int dstRowBytes, int srcX, int srcY) => ReadPixels(dstInfo, dstPixels, dstRowBytes, srcX, srcY, SKImageCachingHint.Allow);
        public bool ReadPixels(SKImageInfo dstInfo, IntPtr dstPixels, int dstRowBytes, int srcX, int srcY, SKImageCachingHint cachingHint)
        {
            int w = Math.Min(dstInfo.Width, Width - srcX), h = Math.Min(dstInfo.Height, Height - srcY);
            if (w <= 0 || h <= 0) return false;
            int[] part = Px;
            if (srcX != 0 || srcY != 0 || w != Width)
            {
                part = new int[w * h];
                CanvasPal.CopyRect(Px, Width, Height, part, w, h, srcX, srcY, w, h, 0, 0);
            }
            return CanvasPal.PixelsToPtr(part, w, h, dstPixels, dstRowBytes, dstInfo.ColorType == SKColorType.Bgra8888 ? 1 : 0);
        }
        public static SKImage FromPixels(SKImageInfo info, SKData data) => FromPixelCopy(info, data.Bytes);
        public static SKImage FromPixels(SKImageInfo info, SKData data, int rowBytes) => FromPixelCopy(info, data.Bytes, rowBytes);

        public SKData Encode() => encoded != null ? SKData.CreateCopy(encoded) : Encode(SKEncodedImageFormat.Png, 100);
        public SKData Encode(SKEncodedImageFormat format, int quality) => SKData.Wrap(CanvasPal.ImageEncode(Px, Width, Height, SKBitmap.Format(format), quality));

        public SKImage Subset(SKRectI subset)
        {
            SKRectI r = SKRectI.Intersect(subset, SKRectI.Create(Width, Height));
            if (r.IsEmpty) return null;
            int[] px = new int[r.Width * r.Height];
            CanvasPal.CopyRect(Px, Width, Height, px, r.Width, r.Height, r.Left, r.Top, r.Width, r.Height, 0, 0);
            return new SKImage(px, info.WithSize(r.Width, r.Height), null);
        }
        public SKImage ToRasterImage() => this;
        public SKImage ToRasterImage(bool ensurePixelData) => this;

        public SKShader ToShader() => SKShader.CreateImage(this);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY) => SKShader.CreateImage(this, tileX, tileY);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKMatrix localMatrix) => SKShader.CreateImage(this, tileX, tileY, localMatrix);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKSamplingOptions sampling) => SKShader.CreateImage(this, tileX, tileY, sampling);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKFilterQuality quality) => SKShader.CreateImage(this, tileX, tileY, quality);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKSamplingOptions sampling, SKMatrix localMatrix) => SKShader.CreateImage(this, tileX, tileY, sampling, localMatrix);
        public SKShader ToShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKFilterQuality quality, SKMatrix localMatrix) => SKShader.CreateImage(this, tileX, tileY, quality, localMatrix);
        public SKShader ToRawShader() => ToShader();
        public SKShader ToRawShader(SKShaderTileMode tileX, SKShaderTileMode tileY) => ToShader(tileX, tileY);
        public SKShader ToRawShader(SKShaderTileMode tileX, SKShaderTileMode tileY, SKMatrix localMatrix) => ToShader(tileX, tileY, localMatrix);

        public SKImage ApplyImageFilter(SKImageFilter filter, SKRectI subset, SKRectI clipBounds, out SKRectI outSubset, out SKPointI outOffset)
        {
            int[] px = (int[])Px.Clone();
            filter?.Apply(px, Width, Height, 1f);
            outSubset = SKRectI.Create(Width, Height);
            outOffset = SKPointI.Empty;
            return new SKImage(px, info, null);
        }
    }

    public class SKSurface : SKObject
    {
        readonly SKBitmap bitmap;
        readonly SKCanvas canvas;

        SKSurface(SKBitmap b) { bitmap = b; canvas = new SKCanvas(b) { Owner = this }; }

        // A surface over caller memory (SKSurface.Create(info, IntPtr, rowBytes)):
        // drawn in the bitmap, copied out on Flush and Dispose.
        IntPtr target;
        int targetRowBytes;
        bool targetBgra;

        public static SKSurface Create(SKImageInfo info, IntPtr pixels) => Create(info, pixels, info.RowBytes, null);
        public static SKSurface Create(SKImageInfo info, IntPtr pixels, int rowBytes) => Create(info, pixels, rowBytes, null);
        public static SKSurface Create(SKImageInfo info, IntPtr pixels, int rowBytes, SKSurfaceProperties props)
        {
            SKSurface s = Create(info);
            if (s == null) return null;
            s.target = pixels; s.targetRowBytes = rowBytes; s.targetBgra = info.ColorType == SKColorType.Bgra8888;
            CanvasPal.PtrToPixels(pixels, rowBytes, s.bitmap.Px, info.Width, info.Height, s.targetBgra ? 1 : 0);
            lock (overPointers) overPointers.Add(s);
            return s;
        }
        public static SKSurface Create(SKImageInfo info, IntPtr pixels, int rowBytes, SKSurfaceReleaseDelegate releaseProc, object context) => Create(info, pixels, rowBytes, null);
        public static SKSurface Create(SKImageInfo info, IntPtr pixels, int rowBytes, SKSurfaceReleaseDelegate releaseProc, object context, SKSurfaceProperties props) => Create(info, pixels, rowBytes, props);
        public static SKSurface Create(SKPixmap pixmap) => pixmap == null ? null : Over(pixmap.Bitmap);
        public static SKSurface Create(SKPixmap pixmap, SKSurfaceProperties props) => Create(pixmap);

        // A surface of a GRContext: drawn by the GPU as far as it can, see
        // "on the GPU" in SKCanvas. There is no OpenGL framebuffer or texture
        // to wrap, so surfaces over those are not made.
        static SKSurface Aboard(GRRecordingContext context, SKImageInfo info)
        {
            SKSurface s = context == null ? null : Create(info);
            if (s == null) return null;
            s.Context = context;
            s.canvas.Board(CanvasPal.GpuOpen(info.Width, info.Height));
            return s;
        }
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info) => Aboard(context, info);
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info, int sampleCount) => Aboard(context, info);
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info, int sampleCount, GRSurfaceOrigin origin) => Aboard(context, info);
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info, SKSurfaceProperties props) => Aboard(context, info);
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info, int sampleCount, SKSurfaceProperties props) => Aboard(context, info);
        public static SKSurface Create(GRContext context, bool budgeted, SKImageInfo info, int sampleCount, GRSurfaceOrigin origin, SKSurfaceProperties props, bool shouldCreateWithMips) => Aboard(context, info);
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, SKColorType colorType) => null;
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType) => null;
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKColorSpace colorspace) => null;
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKColorSpace colorspace, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, SKColorType colorType) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, SKColorType colorType) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKColorSpace colorspace) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKColorSpace colorspace, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info, int sampleCount) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info, int sampleCount, GRSurfaceOrigin origin) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info, SKSurfaceProperties props) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info, int sampleCount, SKSurfaceProperties props) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, bool budgeted, SKImageInfo info, int sampleCount, GRSurfaceOrigin origin, SKSurfaceProperties props, bool shouldCreateWithMips) => Aboard(context, info);
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, SKColorType colorType) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKColorSpace colorspace) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendRenderTarget renderTarget, GRSurfaceOrigin origin, SKColorType colorType, SKColorSpace colorspace, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, SKColorType colorType) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, SKColorType colorType) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKColorSpace colorspace) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKSurfaceProperties props) => null;
        public static SKSurface Create(GRRecordingContext context, GRBackendTexture texture, GRSurfaceOrigin origin, int sampleCount, SKColorType colorType, SKColorSpace colorspace, SKSurfaceProperties props) => null;

        public GRRecordingContext Context { get; private set; }

        /// <summary>Shows the surface in window <paramref name="window"/> of
        /// Buitenzorg OS straight from the GPU; false when it is not there
        /// (then draw its pixels). Called by Buitenzorg.App.</summary>
        internal bool Present(int window, int x, int y) => canvas.Present(window, x, y);


        // Surfaces drawing over caller memory. Skia writes such memory as it
        // draws; here the bitmap is copied out when the memory's owner says it
        // is done with it (SKBitmap.NotifyPixelsChanged on that memory) or
        // the surface is flushed or disposed.
        static readonly System.Collections.Generic.List<SKSurface> overPointers = new System.Collections.Generic.List<SKSurface>();

        internal static void FlushOver(IntPtr memory)
        {
            SKSurface[] all;
            lock (overPointers) all = overPointers.ToArray();
            foreach (SKSurface s in all)
                if (s.target == memory) s.CopyOut();
        }

        void CopyOut()
        {
            if (target != IntPtr.Zero) CanvasPal.PixelsToPtr(bitmap.Px, bitmap.Width, bitmap.Height, target, targetRowBytes, targetBgra ? 1 : 0);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) CopyOut();
            canvas.Ashore();
            if (target != IntPtr.Zero) lock (overPointers) overPointers.Remove(this);
            target = IntPtr.Zero;
            base.Dispose(disposing);
        }
        public bool ReadPixels(SKImageInfo dstInfo, IntPtr dstPixels, int dstRowBytes, int srcX, int srcY) => Snapshot().ReadPixels(dstInfo, dstPixels, dstRowBytes, srcX, srcY);
        public SKPixmap PeekPixels() => new SKPixmap(Bitmap);

        public SKCanvas Canvas => canvas;
        public SKSurfaceProperties SurfaceProperties { get; } = new SKSurfaceProperties(SKPixelGeometry.Unknown);
        /// <summary>The pixels, brought back from the GPU to stay.</summary>
        internal SKBitmap Bitmap { get { canvas.Land(); return bitmap; } }

        public static SKSurface Create(SKImageInfo info)
        {
            if (info.Width <= 0 || info.Height <= 0) return null;
            SKBitmap b = new SKBitmap();
            return b.TryAllocPixels(info) ? new SKSurface(b) : null;
        }
        public static SKSurface Create(SKImageInfo info, int rowBytes) => Create(info);
        public static SKSurface Create(SKImageInfo info, SKSurfaceProperties props) => Create(info);
        public static SKSurface Create(SKImageInfo info, int rowBytes, SKSurfaceProperties props) => Create(info);
        public static SKSurface CreateNull(int width, int height) => Create(new SKImageInfo(width, height));
        /// <summary>A surface over an existing bitmap's pixels (RustBCL addition, also how SKCanvas(SKBitmap) works).</summary>
        internal static SKSurface Over(SKBitmap b) => new SKSurface(b);

        public SKImage Snapshot()
        {
            int[] now = canvas.Copy();
            return now == null ? SKImage.FromBitmap(bitmap) : SKImage.FromPixels(now, bitmap.Width, bitmap.Height);
        }
        public SKImage Snapshot(SKRectI bounds) => Snapshot().Subset(bounds);
        public void Draw(SKCanvas canvas, float x, float y, SKPaint paint)
        {
            if (canvas == null) throw new ArgumentNullException(nameof(canvas));
            canvas.DrawBitmap(Bitmap, x, y, paint);
        }
        public void Flush() { canvas.Flush(); CopyOut(); }
        public void Flush(bool submit, bool synchronous = false) => Flush();
    }

    public delegate void SKSurfaceReleaseDelegate(IntPtr address, object context);

    public sealed class SKSurfaceProperties : SKObject
    {
        public SKSurfaceProperties(SKPixelGeometry pixelGeometry) { PixelGeometry = pixelGeometry; }
        public SKSurfaceProperties(uint flags, SKPixelGeometry pixelGeometry) { PixelGeometry = pixelGeometry; Flags = (SKSurfacePropsFlags)flags; }
        public SKSurfaceProperties(SKSurfacePropsFlags flags, SKPixelGeometry pixelGeometry) { PixelGeometry = pixelGeometry; Flags = flags; }
        public SKSurfacePropsFlags Flags { get; }
        public SKPixelGeometry PixelGeometry { get; }
        public bool IsUseDeviceIndependentFonts => (Flags & SKSurfacePropsFlags.UseDeviceIndependentFonts) != 0;
    }

    public class SKCanvas : SKObject
    {
        sealed class State
        {
            internal SKMatrix Matrix;
            internal byte[] Mask;
            internal SKRectI? Square;
            internal SKRect ClipBounds;
            internal int[] Layer;          // SaveLayer: the layer this state started
            internal int[] LayerParent;
            internal SKPaint LayerPaint;
            internal PdfClip PdfClip;
            internal bool PdfLayer, PdfPixels;
        }

        readonly SKBitmap target;
        int[] px;
        SKMatrix matrix = SKMatrix.Identity;
        byte[] mask;
        SKRect clipBounds;
        readonly Stack<State> saved = new Stack<State>();
        internal SKSurface Owner;

        public SKCanvas(SKBitmap bitmap)
        {
            target = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
            px = bitmap.Px;
            clipBounds = SKRect.Create(bitmap.Width, bitmap.Height);
        }

        // ---- on the GPU ------------------------------------------------------
        //
        // A surface of a GRContext has a target there (`gpu`) besides its
        // bitmap. An opaque Clear of all of it makes the target the one that
        // counts (`aloft`), and drawing goes there. Whatever the GPU does not
        // do, and whoever wants the pixels, first brings the picture back
        // (`Land`), and drawing goes on in the bitmap until the next Clear.
        // Layers are drawn in memory and laid over it when they are done.

        int gpu;
        bool aloft;
        // The clip while it is a rectangle of whole pixels; `mask` is then made
        // only when something in memory needs it.
        SKRectI? square;

        internal void Board(int id) => gpu = id;
        internal void Ashore() { if (gpu != 0) CanvasPal.GpuClose(gpu); gpu = 0; aloft = false; }

        /// <summary>Drawing now goes to the GPU.</summary>
        bool Up => aloft && px == target.Px;

        internal void Land()
        {
            if (!aloft) return;
            aloft = false;
            CanvasPal.GpuRead(gpu, target.Px);
        }

        /// <summary>The picture as it is, which stays on the GPU; null when
        /// it is not there.</summary>
        internal int[] Copy()
        {
            if (!aloft) return null;
            int[] now = new int[W * H];
            return CanvasPal.GpuRead(gpu, now) ? now : null;
        }

        internal bool Present(int window, int x, int y) => aloft && CanvasPal.GpuPresent(gpu, window, x, y);

        byte[] Mask()
        {
            if (mask == null && square is SKRectI r) mask = CanvasPal.Mask(W, H, null, new float[] { 7, r.Left, r.Top, r.Width, r.Height }, false, null, false, 1);
            return mask;
        }

        int[] Area()
        {
            SKRectI r = square ?? (mask == null ? SKRectI.Create(W, H) : SKRectI.Ceiling(SKRect.Inflate(clipBounds, 1, 1)));
            return new int[] { r.Left, r.Top, r.Right, r.Bottom };
        }
        byte[] OddMask => square == null ? mask : null;

        /// <summary>Whether this paint is one the GPU can lay over the picture
        /// from the shape alone; a plain blur among them.</summary>
        static bool Simple(SKPaint p, SKPaintStyle style, out bool blurred)
        {
            blurred = p.MaskFilter != null && p.MaskFilter.Sigma > 0;
            return p.Mode == 3 && p.Blender?.Effect == null && p.ImageFilter == null && (p.ColorFilter == null || p.ColorFilter.IsMatrix)
                && (!blurred || p.MaskFilter.Style == SKBlurStyle.Normal && style != SKPaintStyle.StrokeAndFill);
        }

        /// <summary>Starts the picture anew on the GPU, if this covers all of it.</summary>
        bool Cover(uint argb)
        {
            if (gpu == 0 || px != target.Px || OddMask != null) return false;
            if (square is SKRectI r && (r.Left > 0 || r.Top > 0 || r.Right < W || r.Bottom < H)) return false;
            aloft = CanvasPal.GpuClear(gpu, unchecked((int)argb));
            return aloft;
        }

        /// <summary>One opaque colour everywhere inside the clip.</summary>
        bool Flood(uint argb) => gpu != 0 && argb >> 24 == 255 && (Cover(argb) || Up &&
            CanvasPal.GpuDraw(gpu, new float[] { 7, 0, 0, W, H }, false, null, new float[] { 0, 0, 3, 0, 1, 1 }, new int[] { unchecked((int)argb) }, null, null, 0, Area(), OddMask));

        int W => target != null ? target.Width : (int)Math.Ceiling(pdf.Width);
        int H => target != null ? target.Height : (int)Math.Ceiling(pdf.Height);

        // ---- a page of a PDF (Pdf.cs) ----------------------------------------
        //
        // A canvas over a page has no pixels: what is drawn goes to the page as
        // operators. A layer with a filter is drawn on a second canvas that has
        // them (`pixels`), which follows this one until the layer ends.

        readonly PdfPage pdf;
        SKCanvas pixels;
        PdfClip pdfClip;
        // For such a second canvas: from the page to its pixels, and the part
        // of the page it covers.
        readonly SKMatrix basis;
        readonly float device = 1;
        internal readonly SKRect PdfArea;

        internal SKCanvas(PdfPage page) { pdf = page; clipBounds = page.Area; }
        internal SKCanvas(SKBitmap bitmap, SKMatrix basis, SKRect area) : this(bitmap) { this.basis = basis; device = basis.ScaleX; PdfArea = area; }

        internal PdfClip PdfClip => pdfClip;
        internal SKRect PdfClipBounds => clipBounds;
        internal int[] PdfPixels => target.Px;
        internal int PdfWidth => target.Width;
        internal int PdfHeight => target.Height;
        internal void PdfFollow(SKMatrix m) => matrix = basis.PreConcat(m);
        internal void PdfShape(float[] path, bool evenOdd, SKPaint paint, SKPaintStyle style, float[] stroke) => Outline(path, evenOdd, paint, style, stroke);
        internal void PdfPicture(int[] src, int sw, int sh, SKRect s, SKRect d, SKPaint paint, int quality) => Pixels(src, sw, sh, s, d, paint, quality);

        /// <summary>The second canvas, about to draw as this one would; null
        /// when there is none.</summary>
        SKCanvas Following()
        {
            pixels?.PdfFollow(matrix);
            return pixels;
        }

        int PdfSaveLayer(SKPaint paint)
        {
            State s = new State { Matrix = matrix, ClipBounds = clipBounds, PdfClip = pdfClip, LayerPaint = paint?.Clone() };
            if (pixels != null) Following().SaveLayer(paint);
            else if (paint != null && (paint.ImageFilter != null || paint.ColorFilter != null))
            {
                float reach = paint.ImageFilter?.Reach(Scale()) ?? 0;
                bool all = float.IsInfinity(reach);
                pdf.Pixels(this, pdf.Area, all ? 0 : reach, out pixels);
                SKPaint alone = paint.Clone();
                alone.BlendMode = SKBlendMode.SrcOver; alone.Blender = null;
                pixels.SaveLayer(alone);
                s.PdfPixels = true;
            }
            else { pdf.PushLayer(); s.PdfLayer = true; }
            saved.Push(s);
            return saved.Count;
        }

        void PdfRestore(State s)
        {
            if (s.PdfPixels)
            {
                SKCanvas k = Following();
                k.RestoreToCount(1);
                pixels = null;
                pdf.Place(s.PdfClip, k, 1, s.LayerPaint.Mode);
            }
            else if (pixels != null) Following().Restore();
            else if (s.PdfLayer) pdf.PopLayer(s.PdfClip, s.LayerPaint == null ? 1 : s.LayerPaint.Color.Alpha / 255f, s.LayerPaint?.Mode ?? 3);
            matrix = s.Matrix; clipBounds = s.ClipBounds; pdfClip = s.PdfClip;
        }

        void PdfClipTo(float[] path, bool evenOdd, SKClipOperation op, bool aa)
        {
            Following()?.Clip(path, evenOdd, op, aa);
            float[] xf = matrix.ToXf();
            if (op == SKClipOperation.Difference)
            {
                SKRect all = SKRect.Inflate(clipBounds, 1, 1);
                path = CanvasPal.PathOp(new float[] { 7, all.Left, all.Top, all.Width, all.Height }, false, CanvasPal.PathTransform(path, xf), evenOdd, (int)SKPathOp.Difference, 0.02f);
                pdfClip = Within(CanvasPal.PdfPath(path, null, 3), false);
                return;
            }
            float[] b = CanvasPal.PathBounds(CanvasPal.PathTransform(path, xf));
            SKRect box = SKRect.Create(b[0], b[1], b[2], b[3]);
            clipBounds = SKRect.Intersect(clipBounds, box);
            bool upright = matrix.SkewX == 0 && matrix.SkewY == 0 || matrix.ScaleX == 0 && matrix.ScaleY == 0;
            if (path.Length != 5 || path[0] != 7 || !upright) pdfClip = Within(CanvasPal.PdfPath(path, xf, 3), evenOdd);
            else if (box.Left > 0 || box.Top > 0 || box.Right < pdf.Width || box.Bottom < pdf.Height)
                pdfClip = pdfClip != null && pdfClip.Path == null
                    ? new PdfClip { Parent = pdfClip.Parent, Rect = SKRect.Intersect(pdfClip.Rect, box) }
                    : new PdfClip { Parent = pdfClip, Rect = box };
        }
        PdfClip Within(string path, bool evenOdd) => path.Length == 0 ? new PdfClip { Parent = pdfClip } : new PdfClip { Parent = pdfClip, Path = path, EvenOdd = evenOdd };

        /// <summary>Text as text: true when the page took it.</summary>
        bool PdfText(string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint, bool hidden)
        {
            float[] g = CanvasPal.TextGlyphs(font.Id, text, font.Size, new float[] { x, y, 0, 0, (int)align, 0, 1, 0, 0, 0 });
            int n = (g.Length - 2) / 4;
            if (n == 0) return true;
            int[] glyphs = new int[n], from = new int[n];
            float[] places = new float[n * 2];
            for (int i = 0; i < n; i++) { glyphs[i] = (int)g[2 + i * 4]; places[i * 2] = g[3 + i * 4]; places[i * 2 + 1] = g[4 + i * 4]; from[i] = (int)g[5 + i * 4]; }
            // what a glyph stands for: the text up to where the next one starts
            int[] starts = (int[])from.Clone();
            Array.Sort(starts);
            HashSet<int> given = new HashSet<int>();
            string[] texts = new string[n];
            for (int i = 0; i < n; i++)
            {
                if (!given.Add(from[i])) { texts[i] = ""; continue; }
                int k = 0;
                while (k < n && starts[k] <= from[i]) k++;
                texts[i] = text.Substring(from[i], (k < n ? starts[k] : text.Length) - from[i]).Trim('\r', '\n', '\t');
            }
            SKMatrix shape = new SKMatrix(font.ScaleX, font.SkewX, x - font.ScaleX * x - font.SkewX * y, 0, 1, 0, 0, 0, 1);
            return pdf.Glyphs(this, font.Id, font.Size, shape, glyphs, places, texts, g[1] != 0, paint, hidden);
        }

        static byte[] Named(SKData value)
        {
            byte[] b = value?.ToArray() ?? new byte[0];
            int n = b.Length;
            while (n > 0 && b[n - 1] == 0) n--;
            byte[] r = new byte[n];
            Array.Copy(b, r, n);
            return r;
        }
        static SKData Said(string value) => value == null ? SKData.Empty : SKData.CreateCopy(System.Text.Encoding.UTF8.GetBytes(value));
        static string Name(string s)
        {
            var b = new System.Text.StringBuilder("/");
            foreach (byte c in System.Text.Encoding.UTF8.GetBytes(s))
                if (c > 32 && c < 127 && "()<>[]{}/%#".IndexOf((char)c) < 0) b.Append((char)c); else b.Append('#').Append(c.ToString("X2"));
            return b.ToString();
        }

        public SKSurface Surface => Owner;
        public SKMatrix TotalMatrix => matrix;
        public int SaveCount => saved.Count + 1;
        public SKRect LocalClipBounds
        {
            get
            {
                if (!matrix.TryInvert(out SKMatrix inv)) return SKRect.Empty;
                return inv.MapRect(clipBounds);
            }
        }
        public SKRectI DeviceClipBounds => SKRectI.Ceiling(clipBounds);
        public bool IsClipEmpty => clipBounds.Width <= 0 || clipBounds.Height <= 0;
        public bool IsClipRect => true;
        public bool GetLocalClipBounds(out SKRect bounds) { bounds = LocalClipBounds; return !IsClipEmpty; }
        public bool GetDeviceClipBounds(out SKRectI bounds) { bounds = DeviceClipBounds; return !IsClipEmpty; }
        public bool QuickReject(SKRect rect) => !matrix.MapRect(rect).IntersectsWith(clipBounds);
        public bool QuickReject(SKPath path) => path == null || QuickReject(path.Bounds);
        public void Discard() { }
        public void Flush() { if (aloft) CanvasPal.GpuFlush(gpu); }
        public GRRecordingContext Context => Owner?.Context;

        public int Save()
        {
            Following()?.Save();
            saved.Push(new State { Matrix = matrix, Mask = mask, Square = square, ClipBounds = clipBounds, PdfClip = pdfClip });
            return saved.Count;
        }

        public int SaveLayer(SKRect limit, SKPaint paint) => SaveLayer(paint);
        public int SaveLayer() => SaveLayer(null);
        public int SaveLayer(SKPaint paint)
        {
            if (pdf != null) return PdfSaveLayer(paint);
            int[] layer = new int[W * H];
            saved.Push(new State { Matrix = matrix, Mask = mask, Square = square, ClipBounds = clipBounds, Layer = layer, LayerParent = px, LayerPaint = paint });
            px = layer;
            return saved.Count;
        }

        public void Restore()
        {
            if (saved.Count == 0) return;
            State s = saved.Pop();
            float within = Scale();
            if (pdf != null) { PdfRestore(s); return; }
            matrix = s.Matrix; mask = s.Mask; square = s.Square; clipBounds = s.ClipBounds;
            if (s.Layer != null)
            {
                // Composite the layer onto its parent with the layer paint's alpha, blend and filters.
                float scale = within;
                int[] layer = px;
                px = s.LayerParent;
                SKPaint p = s.LayerPaint;
                if (p?.ImageFilter != null) p.ImageFilter.Apply(layer, W, H, scale, device);
                p?.ColorFilter?.ApplyTo(layer, layer.Length);
                float opacity = p == null ? 1f : p.Color.Alpha / 255f;
                Lay(layer, opacity, p?.Mode ?? 3);
            }
        }

        /// <summary>A canvas-size picture over this one, inside the clip.</summary>
        void Lay(int[] layer, float opacity, int blend)
        {
            float[] all = { 0, 0, W, H, 0, 0, W, H };
            if (Up && blend == 3)
            {
                if (OddMask != null)
                {
                    int[] clipped = new int[W * H];
                    CanvasPal.DrawImage(clipped, W, H, layer, W, H, all, null, opacity, 0, 3, mask);
                    layer = clipped; opacity = 1;
                }
                if (CanvasPal.GpuLayer(gpu, layer, opacity, Area())) return;
            }
            if (Up) Land();
            CanvasPal.DrawImage(px, W, H, layer, W, H, all, null, opacity, 0, blend, Mask());
        }

        public void RestoreToCount(int count)
        {
            while (saved.Count >= Math.Max(1, count) && saved.Count > 0) Restore();
        }

        public void Translate(float dx, float dy) => matrix = matrix.PreConcat(SKMatrix.CreateTranslation(dx, dy));
        public void Translate(SKPoint point) => Translate(point.X, point.Y);
        public void Scale(float s) => Scale(s, s);
        public void Scale(float sx, float sy) => matrix = matrix.PreConcat(SKMatrix.CreateScale(sx, sy));
        public void Scale(SKPoint size) => Scale(size.X, size.Y);
        public void Scale(float sx, float sy, float px, float py) => matrix = matrix.PreConcat(SKMatrix.CreateScale(sx, sy, px, py));
        public void RotateDegrees(float degrees) => matrix = matrix.PreConcat(SKMatrix.CreateRotationDegrees(degrees));
        public void RotateRadians(float radians) => matrix = matrix.PreConcat(SKMatrix.CreateRotation(radians));
        public void RotateDegrees(float degrees, float px, float py) => matrix = matrix.PreConcat(SKMatrix.CreateRotationDegrees(degrees, px, py));
        public void RotateRadians(float radians, float px, float py) => matrix = matrix.PreConcat(SKMatrix.CreateRotation(radians, px, py));
        public void Skew(float sx, float sy) => matrix = matrix.PreConcat(SKMatrix.CreateSkew(sx, sy));
        public void Skew(SKPoint skew) => Skew(skew.X, skew.Y);
        public void Concat(ref SKMatrix m) => matrix = matrix.PreConcat(m);
        public void ResetMatrix() => matrix = SKMatrix.Identity;
        public void SetMatrix(SKMatrix matrix) => this.matrix = matrix;
        public void SetMatrix(ref SKMatrix matrix) => this.matrix = matrix;

        float Scale() => (float)Math.Sqrt(Math.Abs(matrix.ScaleX * matrix.ScaleY - matrix.SkewX * matrix.SkewY));

        void Clip(float[] path, bool evenOdd, SKClipOperation op, bool aa)
        {
            if (pdf != null) { PdfClipTo(path, evenOdd, op, aa); return; }
            float[] xf = matrix.ToXf();
            int combine = op == SKClipOperation.Difference ? 4 : 1;
            if (gpu != 0 && op == SKClipOperation.Intersect && OddMask == null && path.Length == 5 && path[0] == 7 && Squared(path, aa) is SKRectI whole)
            {
                square = square is SKRectI was ? SKRectI.Intersect(was, whole) : SKRectI.Intersect(SKRectI.Create(W, H), whole);
                mask = null;
            }
            else
            {
                mask = CanvasPal.Mask(W, H, Mask(), path, evenOdd, xf, aa, combine);
                square = null;
            }
            if (op == SKClipOperation.Intersect)
            {
                float[] b = CanvasPal.PathBounds(CanvasPal.PathTransform(path, xf));
                clipBounds = SKRect.Intersect(clipBounds, SKRect.Create(b[0], b[1], b[2], b[3]));
            }
        }

        /// <summary>The pixels a rectangle clips to; null when it is turned, or
        /// smooth and not on whole pixels.</summary>
        SKRectI? Squared(float[] rect, bool aa)
        {
            if (matrix.SkewX != 0 || matrix.SkewY != 0 || matrix.Persp0 != 0 || matrix.Persp1 != 0) return null;
            SKRect d = matrix.MapRect(SKRect.Create(rect[1], rect[2], rect[3], rect[4]));
            if (!(Math.Abs(d.Left) < 1e6f && Math.Abs(d.Top) < 1e6f && Math.Abs(d.Right) < 1e6f && Math.Abs(d.Bottom) < 1e6f)) return null;
            float[] side = { d.Left, d.Top, d.Right, d.Bottom };
            int[] at = new int[4];
            for (int i = 0; i < 4; i++)
            {
                // a pixel is in when its centre is
                at[i] = (int)Math.Ceiling(side[i] - 0.5f);
                if (aa && Math.Abs(side[i] - at[i]) > 1f / 256) return null;
            }
            return new SKRectI(at[0], at[1], Math.Max(at[0], at[2]), Math.Max(at[1], at[3]));
        }

        public void ClipRect(SKRect rect, SKClipOperation operation = SKClipOperation.Intersect, bool antialias = false) =>
            Clip(new float[] { 7, rect.Left, rect.Top, rect.Width, rect.Height }, false, operation, antialias);
        public void ClipRoundRect(SKRoundRect rect, SKClipOperation operation = SKClipOperation.Intersect, bool antialias = false)
        {
            if (rect == null) throw new ArgumentNullException(nameof(rect));
            Clip(rect.Commands, false, operation, antialias);
        }
        public void ClipPath(SKPath path, SKClipOperation operation = SKClipOperation.Intersect, bool antialias = false)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            Clip(path.Commands, path.EvenOdd, operation, antialias);
        }
        public void ClipRegion(SKRegion region, SKClipOperation operation = SKClipOperation.Intersect)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            SKMatrix keep = matrix;
            matrix = SKMatrix.Identity;
            Clip(region.Path.Commands, false, operation, false);
            matrix = keep;
        }

        // ---- the drawing core ------------------------------------------------

        void Shape(float[] path, bool evenOdd, SKPaint paint, bool forceFill = false)
        {
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            if (pixels != null) { Following().Shape(path, evenOdd, paint, forceFill); return; }
            SKPaintStyle style = forceFill ? SKPaintStyle.Fill : paint.Style;
            float[] strokeRec = paint.StrokeRecord();
            if (paint.PathEffect != null && !paint.PathEffect.IsDashOnly && !forceFill)
            {
                path = paint.PathEffect.Apply(path, out float lineWidth);
                if (lineWidth == -2) style = SKPaintStyle.Fill; // path stamps are filled
                else if (lineWidth >= 0)
                {
                    // a 2D line effect hands back lines drawn with its width
                    style = SKPaintStyle.Stroke;
                    strokeRec = new float[] { lineWidth, (int)paint.StrokeCap, (int)paint.StrokeJoin, paint.StrokeMiter };
                }
                if (path.Length == 0) return;
            }
            if (pdf != null) pdf.Shape(this, path, evenOdd, paint, style, strokeRec);
            else Outline(path, evenOdd, paint, style, strokeRec);
        }

        void Outline(float[] path, bool evenOdd, SKPaint paint, SKPaintStyle style, float[] strokeRec)
        {
            float[] xf = matrix.ToXf();
            bool runtimeBlend = paint.Blender?.Effect != null;
            bool filterLayer = paint.ColorFilter != null && !paint.ColorFilter.IsMatrix;
            bool layered = paint.MaskFilter != null && paint.MaskFilter.Sigma > 0 || paint.ImageFilter != null || runtimeBlend || filterLayer;
            bool blurred = false;
            bool up = Up && Simple(paint, style, out blurred);
            if (Up && !up && !layered) Land();
            int[] dst = px;
            byte[] m = null;
            SKPaint use = paint;
            if (paint.Shader != null && paint.Shader.NeedsPixels)
            {
                // procedural shaders are rendered for the area the shape covers
                float[] dev = CanvasPal.PathBounds(CanvasPal.PathTransform(path, xf));
                float pad = style == SKPaintStyle.Fill ? 2 : Math.Max(paint.StrokeWidth, 1) * Math.Max(1, Scale()) * Math.Max(paint.StrokeMiter, 1) + 2;
                SKRectI r = SKRectI.Intersect(SKRectI.Ceiling(SKRect.Create(dev[0] - pad, dev[1] - pad, dev[2] + 2 * pad, dev[3] + 2 * pad)), SKRectI.Ceiling(clipBounds));
                if (r.IsEmpty) return;
                int[] img = Realize(paint.Shader, r, matrix);
                use = paint.Clone();
                SKMatrix inv = matrix.TryInvert(out SKMatrix i) ? i : SKMatrix.Identity;
                use.Shader = SKShader.Image(img, W, H, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, 0, inv);
            }
            use.Build(out float[] pf, out int[] colors, out int[] image);
            if (layered) pf[2] = 3; // the blend mode is for the layer as a whole
            bool filled = style == SKPaintStyle.Stroke, lined = style == SKPaintStyle.Fill;
            if (up)
            {
                float blur = blurred ? paint.MaskFilter.Sigma * (paint.MaskFilter.RespectCtm ? Scale() : device) : 0;
                if (!filled) filled = CanvasPal.GpuDraw(gpu, path, evenOdd, xf, pf, colors, image, null, blur, Area(), OddMask);
                if (filled && !lined) lined = CanvasPal.GpuDraw(gpu, path, false, xf, pf, colors, image, strokeRec, blur, Area(), OddMask);
                if (filled && lined) return;
                if (!layered) Land();
            }
            if (layered) dst = new int[W * H]; else m = Mask();
            if (!filled)
                CanvasPal.Fill(dst, W, H, path, evenOdd, xf, pf, colors, image, m);
            if (!lined)
                CanvasPal.Stroke(dst, W, H, path, xf, pf, colors, image, strokeRec, m);
            if (layered) Composite(dst, paint);
        }

        /// <summary>A shader drawn into a canvas-size image over the device
        /// rectangle <paramref name="r"/> (premultiplied pixels).</summary>
        internal int[] Realize(SKShader s, SKRectI r, SKMatrix ctm)
        {
            int[] img = new int[W * H];
            SKMatrix total = SKMatrix.Concat(ctm, s.Local);
            if (s.Kind == 5)
            {
                CanvasPal.Noise(img, W, H, r.Left, r.Top, r.Right, r.Bottom, total.ToXf(), s.NoiseSpec);
            }
            else if (s.Kind == 6)
            {
                SKShader[] kids = s.Kids ?? new SKShader[0];
                int[] all = new int[W * H * kids.Length];
                for (int k = 0; k < kids.Length; k++)
                {
                    if (kids[k] == null) continue;
                    // a child is sampled anywhere the parent asks: render it over the whole canvas
                    int[] child = Realize(kids[k], SKRectI.Create(0, 0, W, H), total);
                    Array.Copy(child, 0, all, k * W * H, W * H);
                }
                string err = CanvasPal.SkslShade(s.Effect.Id, img, W, H, r.Left, r.Top, r.Right, r.Bottom, total.ToXf(), s.Uniforms ?? new float[0], all);
                if (err != null) throw new InvalidOperationException("SkSL shader: " + err);
            }
            else if (s.Kind == 7)
            {
                img = Realize(s.A, r, total);
                int[] src = Realize(s.B, r, total);
                if (s.Effect != null)
                {
                    string err = CanvasPal.SkslBlend(s.Effect.Id, src, img, img.Length, s.Uniforms ?? new float[0]);
                    if (err != null) throw new InvalidOperationException("SkSL blender: " + err);
                }
                else CanvasPal.DrawImage(img, W, H, src, W, H, new float[] { 0, 0, W, H, 0, 0, W, H }, null, 1, 0, (int)s.Mode, null);
            }
            else
            {
                // gradient, image or colour: fill the rectangle with it
                SKShader plain = s.Copy();
                plain.Filter = null;
                SKPaint p = new SKPaint { Shader = plain, IsAntialias = false, BlendMode = SKBlendMode.Src };
                p.Build(out float[] pf, out int[] colors, out int[] image);
                SKMatrix inv = ctm.TryInvert(out SKMatrix i) ? i : SKMatrix.Identity;
                float[] local = CanvasPal.PathTransform(new float[] { 7, r.Left, r.Top, r.Width, r.Height }, inv.ToXf());
                CanvasPal.Fill(img, W, H, local, false, ctm.ToXf(), pf, colors, image, null);
            }
            s.Filter?.ApplyTo(img, img.Length);
            return img;
        }

        void Composite(int[] layer, SKPaint paint)
        {
            if (paint.MaskFilter != null && paint.MaskFilter.Sigma > 0)
            {
                float s = paint.MaskFilter.Sigma * (paint.MaskFilter.RespectCtm ? Scale() : device);
                int[] sharp = paint.MaskFilter.Style == SKBlurStyle.Solid || paint.MaskFilter.Style == SKBlurStyle.Outer ? (int[])layer.Clone() : null;
                CanvasPal.Blur(layer, W, H, s, s);
                if (paint.MaskFilter.Style == SKBlurStyle.Solid)
                    CanvasPal.DrawImage(layer, W, H, sharp, W, H, new float[] { 0, 0, W, H, 0, 0, W, H }, null, 1, 0, 3, null);
                else if (paint.MaskFilter.Style == SKBlurStyle.Outer)
                    CanvasPal.DrawImage(layer, W, H, sharp, W, H, new float[] { 0, 0, W, H, 0, 0, W, H }, null, 1, 0, 8, null);
                else if (paint.MaskFilter.Style == SKBlurStyle.Inner)
                {
                    // keep the blur only inside the original shape: approximated as the normal blur
                }
            }
            if (paint.ColorFilter != null && !paint.ColorFilter.IsMatrix) paint.ColorFilter.ApplyTo(layer, layer.Length);
            paint.ImageFilter?.Apply(layer, W, H, Scale(), device);
            if (paint.Blender?.Effect != null)
            {
                if (Up) Land();
                if (Mask() != null)
                {
                    // the clip applies to the source before the blender sees it
                    int[] clipped = new int[W * H];
                    CanvasPal.DrawImage(clipped, W, H, layer, W, H, new float[] { 0, 0, W, H, 0, 0, W, H }, null, 1, 0, 3, mask);
                    layer = clipped;
                }
                string err = CanvasPal.SkslBlend(paint.Blender.Effect.Id, layer, px, px.Length, paint.Blender.Uniforms ?? new float[0]);
                if (err != null) throw new InvalidOperationException("SkSL blender: " + err);
                return;
            }
            Lay(layer, 1, paint.Mode);
        }

        public void Clear() => Clear(SKColors.Transparent);
        public void Clear(SKColorF color) => Clear((SKColor)color);
        public void Clear(SKColor color)
        {
            if (pdf != null) { DrawColorFill(color, SKBlendMode.Src); return; }
            uint c = (uint)color;
            if (target.Opaque && px == target.Px) c |= 0xFF000000;
            if (Flood(c)) return;
            if (Up) Land();
            if (Mask() == null) { CanvasPal.Clear(px, W, H, unchecked((int)c)); return; }
            CanvasPal.ClearMasked(px, W, H, unchecked((int)c), mask);
        }

        public void DrawColor(SKColor color, SKBlendMode mode = SKBlendMode.Src)
        {
            if ((mode == SKBlendMode.Src || mode == SKBlendMode.SrcOver) && Flood((uint)color)) return;
            if (Up) Land();
            if (mode == SKBlendMode.Src && Mask() != null) { CanvasPal.ClearMasked(px, W, H, unchecked((int)(uint)color), mask); return; }
            DrawColorFill(color, mode);
        }
        void DrawColorFill(SKColor color, SKBlendMode mode)
        {
            if (pixels != null) { Following().DrawColor(color, mode); return; }
            if (pdf != null) { pdf.Color(pdfClip, color, (int)mode); return; }
            CanvasPal.Fill(px, W, H, new float[] { 7, 0, 0, W, H }, false, null, new float[] { 0, 0, (int)mode, 0, 1, 1 }, new int[] { unchecked((int)(uint)color) }, null, Mask());
        }
        public void DrawColor(SKColorF color, SKBlendMode mode = SKBlendMode.Src) => DrawColor((SKColor)color, mode);

        public void DrawPaint(SKPaint paint)
        {
            if (!matrix.TryInvert(out SKMatrix inv)) return;
            if (gpu != 0 && paint != null && paint.Shader == null && paint.ColorFilter == null && Simple(paint, SKPaintStyle.Fill, out bool blurred) && !blurred && Flood((uint)paint.Color)) return;
            SKRect r = inv.MapRect(SKRect.Create(W, H));
            Shape(new float[] { 7, r.Left, r.Top, r.Width, r.Height }, false, paint, true);
        }

        public void DrawLine(SKPoint p0, SKPoint p1, SKPaint paint) => DrawLine(p0.X, p0.Y, p1.X, p1.Y, paint);
        public void DrawLine(float x0, float y0, float x1, float y1, SKPaint paint)
        {
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            SKPaintStyle keep = paint.Style;
            paint.Style = SKPaintStyle.Stroke;
            try { Shape(new float[] { 0, x0, y0, 1, x1, y1 }, false, paint); }
            finally { paint.Style = keep; }
        }

        public void DrawRect(float x, float y, float w, float h, SKPaint paint) => Shape(new float[] { 7, x, y, w, h }, false, paint);
        public void DrawRect(SKRect rect, SKPaint paint) => DrawRect(rect.Left, rect.Top, rect.Width, rect.Height, paint);
        public void DrawRoundRect(SKRoundRect rect, SKPaint paint)
        {
            if (rect == null) throw new ArgumentNullException(nameof(rect));
            Shape(rect.Commands, false, paint);
        }
        public void DrawRoundRect(float x, float y, float w, float h, float rx, float ry, SKPaint paint) => Shape(new float[] { 8, x, y, w, h, rx, ry }, false, paint);
        public void DrawRoundRect(SKRect rect, float rx, float ry, SKPaint paint) => DrawRoundRect(rect.Left, rect.Top, rect.Width, rect.Height, rx, ry, paint);
        public void DrawRoundRect(SKRect rect, SKSize r, SKPaint paint) => DrawRoundRect(rect, r.Width, r.Height, paint);
        public void DrawRoundRectDifference(SKRoundRect outer, SKRoundRect inner, SKPaint paint)
        {
            float[] o = outer.Commands, i = inner.Commands;
            float[] both = new float[o.Length + i.Length];
            Array.Copy(o, both, o.Length);
            Array.Copy(i, 0, both, o.Length, i.Length);
            Shape(both, true, paint, true);
        }
        public void DrawOval(float cx, float cy, float rx, float ry, SKPaint paint) => Shape(new float[] { 5, cx - rx, cy - ry, 2 * rx, 2 * ry }, false, paint);
        public void DrawOval(SKPoint c, SKSize r, SKPaint paint) => DrawOval(c.X, c.Y, r.Width, r.Height, paint);
        public void DrawOval(SKRect rect, SKPaint paint) => Shape(new float[] { 5, rect.Left, rect.Top, rect.Width, rect.Height }, false, paint);
        public void DrawCircle(float cx, float cy, float radius, SKPaint paint) => Shape(new float[] { 9, cx, cy, radius }, false, paint);
        public void DrawCircle(SKPoint c, float radius, SKPaint paint) => DrawCircle(c.X, c.Y, radius, paint);
        public void DrawArc(SKRect oval, float startAngle, float sweepAngle, bool useCenter, SKPaint paint)
        {
            float[] p = useCenter
                ? new float[] { 12, oval.Left, oval.Top, oval.Width, oval.Height, startAngle, sweepAngle }
                : new float[] { 6, oval.Left, oval.Top, oval.Width, oval.Height, startAngle, sweepAngle, 0 };
            Shape(p, false, paint);
        }
        public void DrawPath(SKPath path, SKPaint paint)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            Shape(path.Commands, path.EvenOdd, paint);
        }
        public void DrawRegion(SKRegion region, SKPaint paint)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            DrawPath(region.Path, paint);
        }

        public void DrawPoints(SKPointMode mode, SKPoint[] points, SKPaint paint)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            if (mode == SKPointMode.Points)
            {
                float r = Math.Max(paint.StrokeWidth, 1f) / 2f;
                foreach (SKPoint p in points)
                    if (paint.StrokeCap == SKStrokeCap.Round) Shape(new float[] { 9, p.X, p.Y, r }, false, paint, true);
                    else Shape(new float[] { 7, p.X - r, p.Y - r, 2 * r, 2 * r }, false, paint, true);
                return;
            }
            PathBuffer b = new PathBuffer();
            if (mode == SKPointMode.Lines)
                for (int i = 0; i + 1 < points.Length; i += 2) { b.MoveTo(points[i].X, points[i].Y); b.LineTo(points[i + 1].X, points[i + 1].Y); }
            else
                for (int i = 0; i < points.Length; i++) { if (i == 0) b.MoveTo(points[i].X, points[i].Y); else b.LineTo(points[i].X, points[i].Y); }
            SKPaintStyle keep = paint.Style;
            paint.Style = SKPaintStyle.Stroke;
            try { Shape(b.ToArray(), false, paint); }
            finally { paint.Style = keep; }
        }
        public void DrawPoint(SKPoint p, SKPaint paint) => DrawPoints(SKPointMode.Points, new[] { p }, paint);
        public void DrawPoint(float x, float y, SKPaint paint) => DrawPoint(new SKPoint(x, y), paint);
        public void DrawPoint(SKPoint p, SKColor color) => DrawPoint(p, new SKPaint { Color = color });
        public void DrawPoint(float x, float y, SKColor color) => DrawPoint(new SKPoint(x, y), color);

        // ---- images ------------------------------------------------------

        void Pixels(int[] src, int sw, int sh, SKRect s, SKRect d, SKPaint paint, int quality)
        {
            if (pixels != null) { Following().Pixels(src, sw, sh, s, d, paint, quality); return; }
            float[] xf = matrix.ToXf();
            float opacity = paint == null ? 1f : paint.Color.Alpha / 255f;
            int blend = paint?.Mode ?? 3;
            if (paint?.ColorFilter != null)
            {
                src = (int[])src.Clone();
                paint.ColorFilter.ApplyTo(src, src.Length);
            }
            if (quality < 0) quality = paint == null || paint.FilterQuality == SKFilterQuality.None ? 0 : paint.FilterQuality == SKFilterQuality.High ? 2 : 1;
            if (pdf != null) { pdf.Picture(this, src, sw, sh, s, d, paint, quality); return; }
            quality |= paint != null && paint.IsAntialias ? 16 : 32; // edges between pixels
            bool layered = paint != null && (paint.MaskFilter != null && paint.MaskFilter.Sigma > 0 || paint.ImageFilter != null);
            float[] rects = { s.Left, s.Top, s.Width, s.Height, d.Left, d.Top, d.Width, d.Height };
            if (!layered)
            {
                if (Up && blend == 3 && paint?.Blender?.Effect == null && CanvasPal.GpuPicture(gpu, src, sw, sh, rects, xf, opacity, quality, Area(), OddMask)) return;
                if (Up) Land();
                CanvasPal.DrawImage(px, W, H, src, sw, sh, rects, xf, opacity, quality, blend, Mask());
                return;
            }
            int[] layer = new int[W * H];
            CanvasPal.DrawImage(layer, W, H, src, sw, sh, rects, xf, opacity, quality, 3, null);
            Composite(layer, paint);
        }

        public void DrawImage(SKImage image, SKPoint p, SKPaint paint = null) => DrawImage(image, p.X, p.Y, paint);
        public void DrawImage(SKImage image, SKPoint p, SKSamplingOptions sampling, SKPaint paint = null) => DrawImage(image, p.X, p.Y, sampling, paint);
        public void DrawImage(SKImage image, float x, float y, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, SKRect.Create(image.Width, image.Height), SKRect.Create(x, y, image.Width, image.Height), paint, -1);
        }
        public void DrawImage(SKImage image, float x, float y, SKSamplingOptions sampling, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, SKRect.Create(image.Width, image.Height), SKRect.Create(x, y, image.Width, image.Height), paint, sampling.Quality);
        }
        public void DrawImage(SKImage image, SKRect dest, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, SKRect.Create(image.Width, image.Height), dest, paint, -1);
        }
        public void DrawImage(SKImage image, SKRect dest, SKSamplingOptions sampling, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, SKRect.Create(image.Width, image.Height), dest, paint, sampling.Quality);
        }
        public void DrawImage(SKImage image, SKRect source, SKRect dest, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, source, dest, paint, -1);
        }
        public void DrawImage(SKImage image, SKRect source, SKRect dest, SKSamplingOptions sampling, SKPaint paint = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Pixels(image.Px, image.Width, image.Height, source, dest, paint, sampling.Quality);
        }

        public void DrawBitmap(SKBitmap bitmap, SKPoint p, SKPaint paint = null) => DrawBitmap(bitmap, p.X, p.Y, paint);
        public void DrawBitmap(SKBitmap bitmap, float x, float y, SKPaint paint = null)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            Pixels(bitmap.Px, bitmap.Width, bitmap.Height, SKRect.Create(bitmap.Width, bitmap.Height), SKRect.Create(x, y, bitmap.Width, bitmap.Height), paint, -1);
        }
        public void DrawBitmap(SKBitmap bitmap, SKRect dest, SKPaint paint = null)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            Pixels(bitmap.Px, bitmap.Width, bitmap.Height, SKRect.Create(bitmap.Width, bitmap.Height), dest, paint, -1);
        }
        public void DrawBitmap(SKBitmap bitmap, SKRect source, SKRect dest, SKPaint paint = null)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            Pixels(bitmap.Px, bitmap.Width, bitmap.Height, source, dest, paint, -1);
        }
        public void DrawSurface(SKSurface surface, SKPoint p, SKPaint paint = null) => DrawSurface(surface, p.X, p.Y, paint);
        public void DrawSurface(SKSurface surface, float x, float y, SKPaint paint = null)
        {
            if (surface == null) throw new ArgumentNullException(nameof(surface));
            DrawBitmap(surface.Bitmap, x, y, paint);
        }

        // ---- text ------------------------------------------------------------

        void Text(string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
        {
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (string.IsNullOrEmpty(text)) return;
            bool page = pdf != null && pixels == null;
            if (page && PdfText(text, x, y, align, font, paint, false)) return;
            float[] place = { x, y, 0, 0, (int)align, 0, 1, 0, 0, 0 };
            if (Up && paint.Style == SKPaintStyle.Fill && paint.Shader == null && paint.PathEffect == null && font.SkewX == 0 && font.ScaleX == 1
                && Simple(paint, SKPaintStyle.Fill, out bool blurred) && !blurred)
            {
                paint.Build(out float[] pf, out int[] colors, out _);
                if (font.Edging != SKFontEdging.Alias) pf[1] = 1;
                if (CanvasPal.GpuText(gpu, font.Id, text, font.Size, place, matrix.ToXf(), pf, colors, Area(), OddMask)) return;
            }
            float[] path = CanvasPal.TextPath(font.Id, text, font.Size, place);
            if (path.Length == 0) return;
            if (font.SkewX != 0 || font.ScaleX != 1)
            {
                // scale/skew about the origin, as Skia applies them to the glyphs
                SKMatrix m = new SKMatrix(font.ScaleX, font.SkewX, x - font.ScaleX * x - font.SkewX * y, 0, 1, 0, 0, 0, 1);
                path = CanvasPal.PathTransform(path, m.ToXf());
            }
            bool keepAa = paint.IsAntialias;
            paint.IsAntialias = keepAa || font.Edging != SKFontEdging.Alias;
            try { Shape(path, false, paint); }
            finally { paint.IsAntialias = keepAa; }
            // drawn as outlines: the text goes along, unseen, to be found
            if (page && paint.MaskFilter == null && (paint.ImageFilter == null || paint.ImageFilter.KeepsSource)) PdfText(text, x, y, align, font, paint, true);
        }

        public void DrawText(SKTextBlob text, float x, float y, SKPaint paint)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            if (pdf != null && pixels == null && PdfBlob(text, x, y, paint)) return;
            float[] path = text.Path(x, y);
            if (path.Length == 0) return;
            bool keepAa = paint.IsAntialias;
            paint.IsAntialias = true;
            try { Shape(path, false, paint); }
            finally { paint.IsAntialias = keepAa; }
        }

        bool PdfBlob(SKTextBlob text, float x, float y, SKPaint paint)
        {
            foreach (TextRun run in text.Runs)
            {
                SKPoint[] p = run.Points();
                ushort[] of = run.Buffer.Glyphs;
                int n = Math.Min(p.Length, of.Length);
                int[] glyphs = new int[n];
                float[] places = new float[n * 2];
                for (int i = 0; i < n; i++) { glyphs[i] = of[i]; places[i * 2] = x + p[i].X; places[i * 2 + 1] = y + p[i].Y; }
                bool slanted = CanvasPal.TextGlyphs(run.Font.Id, "", run.Font.Size, new float[10])[1] != 0;
                if (pdf.Glyphs(this, run.Font.Id, run.Font.Size, SKMatrix.Identity, glyphs, places, null, slanted, paint, false)) continue;
                float[] path = run.Font.GlyphsPath(of, p, x, y);
                if (path.Length > 0) Shape(path, false, paint);
            }
            return true;
        }

        public void DrawPicture(SKPicture picture, SKPaint paint = null)
        {
            if (picture == null) throw new ArgumentNullException(nameof(picture));
            SKRect c = picture.CullRect;
            DrawBitmap(picture.Bitmap, SKRect.Create(c.Left, c.Top, picture.Bitmap.Width, picture.Bitmap.Height), paint);
        }
        public void DrawPicture(SKPicture picture, float x, float y, SKPaint paint = null) { Save(); Translate(x, y); DrawPicture(picture, paint); Restore(); }
        public void DrawPicture(SKPicture picture, SKPoint p, SKPaint paint = null) => DrawPicture(picture, p.X, p.Y, paint);
        public void DrawPicture(SKPicture picture, ref SKMatrix matrix, SKPaint paint = null) { Save(); Concat(ref matrix); DrawPicture(picture, paint); Restore(); }
        public void DrawPicture(SKPicture picture, SKMatrix matrix, SKPaint paint = null) => DrawPicture(picture, ref matrix, paint);

        public void DrawText(string text, SKPoint p, SKPaint paint) => DrawText(text, p.X, p.Y, paint);
        public void DrawText(string text, float x, float y, SKPaint paint)
        {
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            Text(text, x, y, paint.TextAlign, paint.ToFont(), paint);
        }
        public void DrawText(string text, SKPoint p, SKFont font, SKPaint paint) => Text(text, p.X, p.Y, SKTextAlign.Left, font, paint);
        public void DrawText(string text, SKPoint p, SKTextAlign textAlign, SKFont font, SKPaint paint) => Text(text, p.X, p.Y, textAlign, font, paint);
        public void DrawText(string text, float x, float y, SKFont font, SKPaint paint) => Text(text, x, y, SKTextAlign.Left, font, paint);
        public void DrawText(string text, float x, float y, SKTextAlign textAlign, SKFont font, SKPaint paint) => Text(text, x, y, textAlign, font, paint);

        /// <summary>Text along a path: each glyph placed at its arc length,
        /// rotated to the path's direction there.</summary>
        void TextOnPath(string text, SKPath path, float hOffset, float vOffset, SKTextAlign align, SKFont font, SKPaint paint)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (string.IsNullOrEmpty(text)) return;
            float[] flat = CanvasPal.PathFlatten(path.Commands, 0.25f);
            List<SKPoint> pts = new List<SKPoint>();
            for (int i = 0; i + 2 < flat.Length + 1 && i < flat.Length;)
            {
                int v = (int)flat[i++];
                if (v == 0 || v == 1) { pts.Add(new SKPoint(flat[i], flat[i + 1])); i += 2; }
                else if (v == 4) continue;
                else break;
            }
            if (pts.Count < 2) return;
            float[] adv = font.GetGlyphWidths(text);
            float total = 0;
            foreach (float a in adv) total += a;
            float length = 0;
            for (int i = 1; i < pts.Count; i++) length += SKPoint.Distance(pts[i - 1], pts[i]);
            float d = hOffset + (align == SKTextAlign.Center ? (length - total) / 2 : align == SKTextAlign.Right ? length - total : 0);
            SKMatrix keep = matrix;
            for (int k = 0; k < text.Length && k < adv.Length; k++)
            {
                float mid = d + adv[k] / 2;
                if (mid >= 0 && mid <= length && At(pts, mid, out SKPoint at, out float angle))
                {
                    matrix = keep.PreConcat(SKMatrix.CreateTranslation(at.X, at.Y)).PreConcat(SKMatrix.CreateRotation(angle));
                    Text(text[k].ToString(), -adv[k] / 2, vOffset, SKTextAlign.Left, font, paint);
                }
                d += adv[k];
            }
            matrix = keep;
        }

        static bool At(List<SKPoint> pts, float dist, out SKPoint at, out float angle)
        {
            for (int i = 1; i < pts.Count; i++)
            {
                float l = SKPoint.Distance(pts[i - 1], pts[i]);
                if (dist <= l || i == pts.Count - 1)
                {
                    float t = l == 0 ? 0 : Math.Min(1, dist / l);
                    at = new SKPoint(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * t, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * t);
                    angle = (float)Math.Atan2(pts[i].Y - pts[i - 1].Y, pts[i].X - pts[i - 1].X);
                    return true;
                }
                dist -= l;
            }
            at = SKPoint.Empty; angle = 0;
            return false;
        }

        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, paint.TextAlign, paint.ToFont(), paint);
        public void DrawTextOnPath(string text, SKPath path, float hOffset, float vOffset, SKPaint paint) => TextOnPath(text, path, hOffset, vOffset, paint.TextAlign, paint.ToFont(), paint);
        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, bool warpGlyphs, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, paint.TextAlign, paint.ToFont(), paint);
        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, SKFont font, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, SKTextAlign.Left, font, paint);
        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, SKTextAlign textAlign, SKFont font, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, textAlign, font, paint);
        public void DrawTextOnPath(string text, SKPath path, float hOffset, float vOffset, SKFont font, SKPaint paint) => TextOnPath(text, path, hOffset, vOffset, SKTextAlign.Left, font, paint);
        public void DrawTextOnPath(string text, SKPath path, float hOffset, float vOffset, SKTextAlign textAlign, SKFont font, SKPaint paint) => TextOnPath(text, path, hOffset, vOffset, textAlign, font, paint);
        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, bool warpGlyphs, SKFont font, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, SKTextAlign.Left, font, paint);
        public void DrawTextOnPath(string text, SKPath path, SKPoint offset, bool warpGlyphs, SKTextAlign textAlign, SKFont font, SKPaint paint) => TextOnPath(text, path, offset.X, offset.Y, textAlign, font, paint);

        /// <summary>Triangles with per-vertex colours are filled flat with the
        /// average of their three colours (no Gouraud interpolation).</summary>
        public void DrawVertices(SKVertexMode vmode, SKPoint[] vertices, SKColor[] colors, SKPaint paint) => DrawVertices(vmode, vertices, null, colors, null, paint);
        public void DrawVertices(SKVertexMode vmode, SKPoint[] vertices, SKPoint[] texs, SKColor[] colors, SKPaint paint) => DrawVertices(vmode, vertices, texs, colors, null, paint);
        public void DrawVertices(SKVertexMode vmode, SKPoint[] vertices, SKPoint[] texs, SKColor[] colors, SKBlendMode mode, ushort[] indices, SKPaint paint) => DrawVertices(vmode, vertices, texs, colors, indices, paint);
        public void DrawVertices(SKVertexMode vmode, SKPoint[] vertices, SKPoint[] texs, SKColor[] colors, ushort[] indices, SKPaint paint)
        {
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            if (paint == null) throw new ArgumentNullException(nameof(paint));
            int n = indices?.Length ?? vertices.Length;
            Func<int, int> at = k => indices != null ? indices[k] : k;
            SKPaint p = paint.Clone();
            p.Style = SKPaintStyle.Fill;
            for (int t = 0; t + 2 < n || (vmode != SKVertexMode.Triangles && t + 2 < n); t += vmode == SKVertexMode.Triangles ? 3 : 1)
            {
                int a, b, c;
                if (vmode == SKVertexMode.Triangles) { a = at(t); b = at(t + 1); c = at(t + 2); }
                else if (vmode == SKVertexMode.TriangleStrip) { a = at(t); b = at(t + 1); c = at(t + 2); }
                else { a = at(0); b = at(t + 1); c = at(t + 2); }
                if (colors != null && colors.Length > Math.Max(a, Math.Max(b, c)) && p.Shader == null)
                {
                    SKColor ca = colors[a], cb = colors[b], cc = colors[c];
                    p.Color = new SKColor((byte)((ca.Red + cb.Red + cc.Red) / 3), (byte)((ca.Green + cb.Green + cc.Green) / 3), (byte)((ca.Blue + cb.Blue + cc.Blue) / 3), (byte)((ca.Alpha + cb.Alpha + cc.Alpha) / 3));
                }
                Shape(new float[] { 0, vertices[a].X, vertices[a].Y, 1, vertices[b].X, vertices[b].Y, 1, vertices[c].X, vertices[c].Y, 4 }, false, p, true);
            }
        }

        // Links: only a page of a PDF has a place for them.
        public void DrawAnnotation(SKRect rect, string key, SKData value)
        {
            if (key == "SkAnnotationKey_URL") DrawUrlAnnotation(rect, value);
            else if (key == "SkAnnotationKey_Define_Named_Dest") DrawNamedDestinationAnnotation(rect.Location, value);
            else if (key == "SkAnnotationKey_Link_Named_Dest") DrawLinkDestinationAnnotation(rect, value);
        }
        public void DrawUrlAnnotation(SKRect rect, SKData value) => pdf?.Link(this, rect, "/A << /S /URI /URI " + PdfWriter.Text(System.Text.Encoding.UTF8.GetString(Named(value))) + " >>");
        public SKData DrawUrlAnnotation(SKRect rect, string value) { SKData d = Said(value); DrawUrlAnnotation(rect, d); return d; }
        public void DrawNamedDestinationAnnotation(SKPoint point, SKData value) => pdf?.Destinations.Add((Name(System.Text.Encoding.UTF8.GetString(Named(value))), matrix.MapPoint(point)));
        public SKData DrawNamedDestinationAnnotation(SKPoint point, string value) { SKData d = Said(value); DrawNamedDestinationAnnotation(point, d); return d; }
        public void DrawLinkDestinationAnnotation(SKRect rect, SKData value) => pdf?.Link(this, rect, "/Dest " + Name(System.Text.Encoding.UTF8.GetString(Named(value))));
        public SKData DrawLinkDestinationAnnotation(SKRect rect, string value) { SKData d = Said(value); DrawLinkDestinationAnnotation(rect, d); return d; }
    }

    public class SKAutoCanvasRestore : IDisposable
    {
        readonly SKCanvas canvas;
        readonly int count;
        public SKAutoCanvasRestore(SKCanvas canvas) : this(canvas, true) { }
        public SKAutoCanvasRestore(SKCanvas canvas, bool doSave)
        {
            this.canvas = canvas;
            count = canvas?.SaveCount ?? 0;
            if (doSave) canvas?.Save();
        }
        public void Restore() => canvas?.RestoreToCount(count);
        public void Dispose() => Restore();
    }

    /// <summary>A region kept as a path; set operations are exact boolean
    /// path operations (SKPath.Op). The rect iterator yields the bounds.</summary>
    public class SKRegion : SKObject
    {
        internal SKPath Path = new SKPath();
        public SKRegion() { }
        public SKRegion(SKRegion region) { Path = new SKPath(region.Path); }
        public SKRegion(SKRectI rect) { SetRect(rect); }
        public SKRegion(SKPath path) { SetPath(path); }
        public bool IsEmpty => Path.IsEmpty;
        public bool IsRect => Path.IsRect;
        public bool IsComplex => !Path.IsRect && !Path.IsEmpty;
        public SKRectI Bounds => SKRectI.Round(Path.Bounds);
        public SKPath GetBoundaryPath() => new SKPath(Path);
        public bool Contains(SKPath path) => path != null && Contains(SKRectI.Round(path.Bounds));
        public bool Contains(SKRectI rect) => Path.Contains(rect.Left, rect.Top) && Path.Contains(rect.Right - 1, rect.Bottom - 1);
        public bool Contains(SKRegion src) => src != null && Contains(src.Bounds);
        public bool Contains(SKPointI xy) => Path.Contains(xy.X, xy.Y);
        public bool Contains(int x, int y) => Path.Contains(x, y);
        public bool QuickContains(SKRectI rect) => Contains(rect);
        public bool QuickReject(SKRectI rect) => !Bounds.IntersectsWith(rect);
        public bool QuickReject(SKRegion region) => region == null || QuickReject(region.Bounds);
        public bool Intersects(SKPath path) => path != null && Bounds.IntersectsWith(SKRectI.Round(path.Bounds));
        public bool Intersects(SKRegion region) => region != null && Bounds.IntersectsWith(region.Bounds);
        public bool Intersects(SKRectI rect) => Bounds.IntersectsWith(rect);
        public void SetEmpty() => Path.Reset();
        public bool SetRegion(SKRegion region) { Path = new SKPath(region.Path); return !IsEmpty; }
        public bool SetRect(SKRectI rect) { Path.Reset(); Path.AddRect(rect); return !IsEmpty; }
        public bool SetRects(SKRectI[] rects) { Path.Reset(); foreach (SKRectI r in rects) Path.AddRect(r); return !IsEmpty; }
        public bool SetPath(SKPath path, SKRegion clip) => SetPath(path);
        public bool SetPath(SKPath path) { Path = new SKPath(path); return !IsEmpty; }
        public void Translate(int x, int y) => Path.Offset(x, y);
        public RectIterator CreateRectIterator() => new RectIterator(this);
        public ClipIterator CreateClipIterator(SKRectI clip) => new ClipIterator(this, clip);
        public SpanIterator CreateSpanIterator(int y, int left, int right) => new SpanIterator(this, y, left, right);

        /// <summary>The region as Skia's run-length form: bands of rows with
        /// the same spans, each span a rectangle. Pixels are in the region when
        /// their centre is inside the path (non-anti-aliased coverage).</summary>
        internal List<(int Top, int Bottom, int[] Spans)> Bands()
        {
            var bands = new List<(int, int, int[])>();
            if (IsEmpty) return bands;
            SKRectI b = Bounds;
            int w = b.Width, h = b.Height;
            if (w <= 0 || h <= 0) return bands;
            if ((long)w * h > 16L * 1024 * 1024) { bands.Add((b.Top, b.Bottom, new[] { b.Left, b.Right })); return bands; }
            byte[] m = CanvasPal.Mask(w, h, null, Path.Commands, Path.FillType == SKPathFillType.EvenOdd || Path.FillType == SKPathFillType.InverseEvenOdd,
                new float[] { 1, 0, 0, 1, -b.Left, -b.Top }, false, 0);
            var row = new List<int>();
            int[] prev = null;
            int start = 0;
            for (int y = 0; y <= h; y++)
            {
                int[] spans = null;
                if (y < h)
                {
                    row.Clear();
                    int o = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (m[o + x] < 128) continue;
                        int x0 = x;
                        while (x < w && m[o + x] >= 128) x++;
                        row.Add(b.Left + x0); row.Add(b.Left + x);
                    }
                    spans = row.ToArray();
                }
                bool same = prev != null && spans != null && prev.Length == spans.Length;
                if (same) for (int k = 0; k < spans.Length; k++) if (prev[k] != spans[k]) { same = false; break; }
                if (same) continue;
                if (prev != null && prev.Length > 0) bands.Add((b.Top + start, b.Top + y, prev));
                prev = spans; start = y;
            }
            return bands;
        }

        public class RectIterator : SKObject
        {
            readonly List<SKRectI> rects = new List<SKRectI>();
            int next;
            internal RectIterator(SKRegion r)
            {
                foreach (var band in r.Bands())
                    for (int k = 0; k + 1 < band.Spans.Length; k += 2)
                        rects.Add(new SKRectI(band.Spans[k], band.Top, band.Spans[k + 1], band.Bottom));
            }
            public bool Next(out SKRectI rect)
            {
                if (next >= rects.Count) { rect = SKRectI.Empty; return false; }
                rect = rects[next++];
                return true;
            }
        }
        public class ClipIterator : SKObject
        {
            readonly List<SKRectI> rects = new List<SKRectI>();
            int next;
            internal ClipIterator(SKRegion r, SKRectI clip)
            {
                var it = new RectIterator(r);
                while (it.Next(out SKRectI k))
                {
                    SKRectI c = SKRectI.Intersect(k, clip);
                    if (!c.IsEmpty) rects.Add(c);
                }
            }
            public bool Next(out SKRectI r)
            {
                if (next >= rects.Count) { r = SKRectI.Empty; return false; }
                r = rects[next++];
                return true;
            }
        }
        public class SpanIterator : SKObject
        {
            readonly List<int> spans = new List<int>();
            int next;
            internal SpanIterator(SKRegion r, int y, int l, int rt)
            {
                foreach (var band in r.Bands())
                {
                    if (y < band.Top || y >= band.Bottom) continue;
                    for (int k = 0; k + 1 < band.Spans.Length; k += 2)
                    {
                        int a = Math.Max(l, band.Spans[k]), b = Math.Min(rt, band.Spans[k + 1]);
                        if (a < b) { spans.Add(a); spans.Add(b); }
                    }
                }
            }
            public bool Next(out int l, out int r)
            {
                if (next + 1 >= spans.Count) { l = r = 0; return false; }
                l = spans[next]; r = spans[next + 1]; next += 2;
                return true;
            }
        }

        public bool Op(SKRectI rect, SKRegionOperation op) => Op(new SKRegion(rect), op);
        public bool Op(int left, int top, int right, int bottom, SKRegionOperation op) => Op(new SKRectI(left, top, right, bottom), op);
        public bool Op(SKPath path, SKRegionOperation op) => Op(new SKRegion(path), op);
        public bool Op(SKRegion region, SKRegionOperation op)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            if (op == SKRegionOperation.Replace) { Path = new SKPath(region.Path); return !IsEmpty; }
            SKPathOp pop = op switch
            {
                SKRegionOperation.Union => SKPathOp.Union,
                SKRegionOperation.Intersect => SKPathOp.Intersect,
                SKRegionOperation.Difference => SKPathOp.Difference,
                SKRegionOperation.ReverseDifference => SKPathOp.ReverseDifference,
                _ => SKPathOp.Xor,
            };
            Path = Path.Op(region.Path, pop) ?? new SKPath();
            return !IsEmpty;
        }
    }
}
