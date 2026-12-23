using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

/// Path operations, path effects, noise, runtime effects, PDF and LockBits:
/// each check holds for libSkiaSharp/GDI+ and for RustBCL alike (pixels are
/// compared where both must agree exactly, properties elsewhere).
static class SkiaAdvancedChecks
{
    internal static int fails, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL SkiaAdvancedChecks: " + what); } }

    static SKBitmap Draw(int w, int h, Action<SKCanvas> f)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.White);
        f(c);
        return bmp;
    }

    static int Count(SKBitmap b, Func<SKColor, bool> f)
    {
        int n = 0;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (f(b.GetPixel(x, y))) n++;
        return n;
    }

    internal static int Run(string dir)
    {
        // ---- boolean path operations -----------------------------------
        using (var a = new SKPath())
        using (var b = new SKPath())
        {
            a.AddRect(SKRect.Create(0, 0, 40, 40));
            b.AddCircle(40, 40, 20);
            using var diff = a.Op(b, SKPathOp.Difference);
            using var inter = a.Op(b, SKPathOp.Intersect);
            using var uni = a.Op(b, SKPathOp.Union);
            using var xor = a.Op(b, SKPathOp.Xor);
            Check(diff != null && inter != null && uni != null && xor != null, "Op results");
            Check(diff.Contains(5, 5) && !diff.Contains(35, 35) && !diff.Contains(50, 50), "difference");
            Check(inter.Contains(35, 35) && !inter.Contains(5, 5) && !inter.Contains(50, 50), "intersect");
            Check(uni.Contains(5, 5) && uni.Contains(50, 50) && uni.Contains(35, 35), "union");
            Check(xor.Contains(5, 5) && xor.Contains(50, 50) && !xor.Contains(35, 35), "xor");
            var ib = inter.Bounds;
            Check(Math.Abs(ib.Left - 20) < 0.5 && Math.Abs(ib.Right - 40) < 0.5, "intersect bounds " + ib);
            using var builder = new SKPath.OpBuilder();
            builder.Add(a, SKPathOp.Union);
            builder.Add(b, SKPathOp.Difference);
            using var built = new SKPath();
            Check(builder.Resolve(built) && built.Contains(5, 5) && !built.Contains(35, 35), "op builder");
        }
        // overlapping contours simplify to the same area
        using (var p = new SKPath())
        {
            p.AddRect(SKRect.Create(0, 0, 20, 20));
            p.AddRect(SKRect.Create(10, 10, 20, 20));
            using var s = p.Simplify();
            Check(s != null && s.Contains(5, 5) && s.Contains(25, 25) && s.Contains(15, 15) && !s.Contains(25, 5), "simplify");
        }
        // regions: an exact intersection, not the bounds
        using (var r = new SKRegion(new SKRectI(0, 0, 20, 20)))
        {
            r.Op(new SKRectI(30, 0, 50, 20), SKRegionOperation.Union);
            r.Op(new SKRectI(10, 5, 40, 15), SKRegionOperation.Intersect);
            Check(r.Contains(15, 10) && r.Contains(35, 10) && !r.Contains(25, 10) && !r.Contains(15, 2), "region intersect");
            using (var it = r.CreateRectIterator())
            {
                var got = new System.Collections.Generic.List<SKRectI>();
                while (it.Next(out SKRectI k)) got.Add(k);
                Check(got.Count == 2 && got[0] == new SKRectI(10, 5, 20, 15) && got[1] == new SKRectI(30, 5, 40, 15), "region rectangles " + string.Join(" ", got));
            }
            using (var sp = r.CreateSpanIterator(10, 0, 100))
            {
                int n = 0;
                while (sp.Next(out int l, out int rr)) n++;
                Check(n == 2, "region spans " + n);
            }
            r.Op(new SKRectI(0, 0, 100, 100), SKRegionOperation.ReverseDifference);
            Check(r.Contains(25, 10) && !r.Contains(15, 10), "region reverse difference");
        }

        // ---- path effects ------------------------------------------------
        using (var line = new SKPath())
        {
            line.MoveTo(10, 20);
            line.LineTo(190, 20);
            using var trimmed = Draw(200, 40, c =>
            {
                using var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 6, PathEffect = SKPathEffect.CreateTrim(0, 0.5f) };
                c.DrawPath(line, p);
            });
            Check(trimmed.GetPixel(50, 20).Red < 50 && trimmed.GetPixel(150, 20).Red > 200, "trim " + trimmed.GetPixel(50, 20) + " " + trimmed.GetPixel(150, 20));
            using var stamped = Draw(200, 40, c =>
            {
                using var dot = new SKPath();
                dot.AddRect(SKRect.Create(-2, -2, 4, 4));
                using var p = new SKPaint { Color = SKColors.Black, PathEffect = SKPathEffect.Create1DPath(dot, 20, 0, SKPath1DPathEffectStyle.Translate), Style = SKPaintStyle.Stroke };
                c.DrawPath(line, p);
            });
            Check(stamped.GetPixel(10, 20).Red < 50 && stamped.GetPixel(30, 20).Red < 50 && stamped.GetPixel(20, 20).Red > 200, "1D path stamps " + stamped.GetPixel(20, 20));
            using var jagged = Draw(200, 40, c =>
            {
                using var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = SKPathEffect.CreateDiscrete(5, 6, 1) };
                c.DrawPath(line, p);
            });
            int offLine = 0;
            for (int x = 0; x < 200; x++) for (int y = 0; y < 40; y++) if (Math.Abs(y - 20) > 2 && jagged.GetPixel(x, y).Red < 128) offLine++;
            Check(offLine > 10, "discrete moves the line " + offLine);
        }
        using (var square = new SKPath())
        {
            square.AddRect(SKRect.Create(10, 10, 60, 60));
            using var rounded = Draw(80, 80, c =>
            {
                using var p = new SKPaint { Color = SKColors.Black, PathEffect = SKPathEffect.CreateCorner(20) };
                c.DrawPath(square, p);
            });
            Check(rounded.GetPixel(12, 12).Red > 200 && rounded.GetPixel(40, 40).Red < 50, "corner " + rounded.GetPixel(12, 12));
            using var hatch = Draw(80, 80, c =>
            {
                using var p = new SKPaint { Color = SKColors.Black, PathEffect = SKPathEffect.Create2DLine(1, SKMatrix.CreateScale(8, 8)) };
                c.DrawPath(square, p);
            });
            int dark = Count(hatch, k => k.Red < 128);
            Check(dark > 200 && dark < 3600 - 200, "2D line hatching " + dark);
        }

        // ---- shaders -------------------------------------------------------
        using (var noise = Draw(64, 64, c =>
        {
            using var p = new SKPaint { Shader = SKShader.CreatePerlinNoiseFractalNoise(0.05f, 0.05f, 2, 3) };
            c.DrawRect(0, 0, 64, 64, p);
        }))
        {
            var first = noise.GetPixel(0, 0);
            int differ = Count(noise, k => Math.Abs(k.Red - first.Red) > 10);
            Check(differ > 100, "perlin noise varies " + differ);
        }
        using (var both = Draw(40, 20, c =>
        {
            var a = SKShader.CreateColor(SKColors.Red);
            var b = SKShader.CreateColor(new SKColor(0, 0, 255, 128));
            using var p = new SKPaint { Shader = SKShader.CreateBlend(SKBlendMode.SrcOver, a, b) };
            c.DrawRect(0, 0, 40, 20, p);
        }))
        {
            var k = both.GetPixel(20, 10);
            Check(k.Red > 100 && k.Red < 150 && k.Blue > 100 && k.Blue < 150, "blended shaders " + k);
        }

        // ---- runtime effects (SkSL) ----------------------------------------
        const string Gradient = @"
uniform float2 size;
layout(color) uniform half4 tint;
half4 main(float2 p) {
    float2 uv = p / size;
    return half4(uv.x, 0, 1 - uv.x, 1) * tint;
}";
        var effect = SKRuntimeEffect.CreateShader(Gradient, out string errors);
        Check(effect != null && errors == null, "SkSL compiles: " + errors);
        if (effect != null)
        {
            Check(effect.Uniforms.Count == 2 && effect.Uniforms[0] == "size" && effect.Children.Count == 0, "uniforms");
            var u = new SKRuntimeEffectUniforms(effect) { ["size"] = new SKSize(100, 20), ["tint"] = SKColors.White };
            using var shader = effect.ToShader(u);
            using var img = Draw(100, 20, c => { using var p = new SKPaint { Shader = shader }; c.DrawRect(0, 0, 100, 20, p); });
            var left = img.GetPixel(2, 10);
            var right = img.GetPixel(97, 10);
            Check(left.Blue > 230 && left.Red < 25 && right.Red > 230 && right.Blue < 25, "runtime shader " + left + " " + right);
        }
        Check(SKRuntimeEffect.CreateShader("half4 main(float2 p) { return nope; }", out string bad) == null && bad != null, "SkSL error reported");
        var childFx = SKRuntimeEffect.CreateShader("uniform shader img; half4 main(float2 p) { return img.eval(p).bgra; }", out string childErr);
        Check(childFx != null && childFx.Children.Count == 1, "child shader " + childErr);
        if (childFx != null)
        {
            var kids = new SKRuntimeEffectChildren(childFx) { ["img"] = SKShader.CreateColor(SKColors.Red) };
            using var sh = childFx.ToShader(new SKRuntimeEffectUniforms(childFx), kids);
            using var img = Draw(10, 10, c => { using var p = new SKPaint { Shader = sh }; c.DrawRect(0, 0, 10, 10, p); });
            var k = img.GetPixel(5, 5);
            Check(k.Blue > 240 && k.Red < 15, "child.eval swizzled " + k);
        }
        var invert = SKRuntimeEffect.CreateColorFilter("half4 main(half4 c) { return half4(c.a - c.rgb, c.a); }", out string cfErr);
        Check(invert != null, "colour filter compiles " + cfErr);
        if (invert != null)
        {
            using var cf = invert.ToColorFilter();
            using var img = Draw(10, 10, c => { using var p = new SKPaint { Color = SKColors.Red, ColorFilter = cf }; c.DrawRect(0, 0, 10, 10, p); });
            var k = img.GetPixel(5, 5);
            Check(k.Red < 15 && k.Green > 240 && k.Blue > 240, "runtime colour filter " + k);
        }
        using (var table = Draw(10, 10, c =>
        {
            byte[] t = new byte[256], id = new byte[256];
            for (int i = 0; i < 256; i++) { t[i] = (byte)(255 - i); id[i] = (byte)i; }
            using var p = new SKPaint { Color = new SKColor(255, 0, 0), ColorFilter = SKColorFilter.CreateTable(id, t, id, id) };
            c.DrawRect(0, 0, 10, 10, p);
        }))
            Check(table.GetPixel(5, 5).Red < 10, "table colour filter " + table.GetPixel(5, 5));
        using (var arith = Draw(10, 10, c =>
        {
            c.Clear(new SKColor(0, 0, 255));
            using var p = new SKPaint { Color = new SKColor(255, 0, 0), Blender = SKBlender.CreateArithmetic(0, 0.5f, 0.5f, 0, true) };
            c.DrawRect(0, 0, 10, 10, p);
        }))
        {
            var k = arith.GetPixel(5, 5);
            Check(Math.Abs(k.Red - 128) < 8 && Math.Abs(k.Blue - 128) < 8, "arithmetic blender " + k);
        }
        using (var grown = Draw(40, 40, c =>
        {
            using var p = new SKPaint { Color = SKColors.Black, ImageFilter = SKImageFilter.CreateDilate(4, 4) };
            c.DrawRect(18, 18, 4, 4, p);
        }))
            Check(grown.GetPixel(15, 15).Red < 50 && grown.GetPixel(10, 10).Red > 200, "dilate " + grown.GetPixel(15, 15));

        // ---- PDF -----------------------------------------------------------
        var pdf = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(pdf, new SKDocumentPdfMetadata { Title = "Uji", Author = "RustCLR" }))
        {
            for (int page = 0; page < 2; page++)
            {
                var c = doc.BeginPage(200, 100);
                using var p = new SKPaint { Color = SKColors.Blue };
                c.DrawRect(10, 10, 50, 50, p);
                doc.EndPage();
            }
            doc.Close();
        }
        byte[] bytes = pdf.ToArray();
        string text = System.Text.Encoding.ASCII.GetString(bytes);
        Check(text.StartsWith("%PDF-") && text.TrimEnd().EndsWith("%%EOF") && text.Contains("/Count 2"), "PDF of two pages (" + bytes.Length + " bytes)");

        // What is drawn stays what it is: text in an embedded font that says
        // which characters its glyphs are, shapes as operators.
        var vector = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(vector))
        {
            var c = doc.BeginPage(200, 100);
            using var p = new SKPaint { Color = SKColors.Blue, IsAntialias = true };
            using var f = new SKFont(SKTypeface.Default, 20);
            c.DrawText("Buitenzorg", 10, 30, SKTextAlign.Left, f, p);
            c.DrawCircle(100, 60, 20, p);
            doc.EndPage();
            doc.Close();
        }
        byte[] made = vector.ToArray();
        string whole = System.Text.Encoding.Latin1.GetString(made), operators = "";
        for (int at = whole.IndexOf("stream\n", StringComparison.Ordinal); at >= 0; at = whole.IndexOf("stream\n", at + 1, StringComparison.Ordinal))
        {
            if (at > 2 && whole.Substring(at - 3, 3) == "end") continue;
            try
            {
                using var z = new System.IO.Compression.ZLibStream(new MemoryStream(made, at + 7, made.Length - at - 7), System.IO.Compression.CompressionMode.Decompress);
                byte[] some = new byte[20000];
                int n = 0, got;
                while (n < some.Length && (got = z.Read(some, n, some.Length - n)) > 0) n += got;
                operators += System.Text.Encoding.Latin1.GetString(some, 0, n) + "\n";
            }
            catch (InvalidDataException) { }
        }
        Check(whole.Contains("/Type0") && whole.Contains("/ToUnicode"), "PDF text has a font with characters");
        Check(operators.Contains(" Tf") && operators.Contains("beginbfchar") && operators.Contains(" c\n"), "PDF page has text and curves (" + operators.Length + " characters of operators)");

        // ---- colour filters that blend, and blenders with a mask filter -----
        SKColor Through(SKBlendMode mode, SKColor filter, SKColor content)
        {
            using var b = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var c = new SKCanvas(b);
            c.Clear(SKColors.White);
            using var p = new SKPaint { Color = content, ColorFilter = SKColorFilter.CreateBlendMode(filter, mode) };
            c.DrawRect(0, 0, 4, 4, p);
            c.Flush();
            return b.GetPixel(1, 1);
        }
        bool Near(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) < 4 && Math.Abs(a.Green - b.Green) < 4 && Math.Abs(a.Blue - b.Blue) < 4;
        var half = new SKColor(0, 200, 100, 128);
        foreach (var (mode, filter, want) in new[]
        {
            (SKBlendMode.SrcATop, SKColors.Red, new SKColor(255, 127, 127)), (SKBlendMode.SrcIn, new SKColor(255, 0, 0, 128), new SKColor(255, 191, 191)),
            (SKBlendMode.Multiply, new SKColor(128, 128, 255), new SKColor(64, 114, 177)), (SKBlendMode.SrcOver, new SKColor(255, 0, 0, 128), new SKColor(191, 113, 88)),
            (SKBlendMode.Screen, new SKColor(100, 0, 0), new SKColor(100, 100, 50)), (SKBlendMode.Dst, SKColors.Red, new SKColor(127, 227, 177)),
        })
            Check(Near(Through(mode, filter, half), want), "colour filter " + mode + " " + Through(mode, filter, half) + ", want " + want);
        using (var dark = Draw(20, 20, c =>
        {
            c.Clear(new SKColor(255, 255, 0));
            using var p = new SKPaint { Color = new SKColor(0, 255, 255), BlendMode = SKBlendMode.Multiply, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1) };
            c.DrawRect(0, 0, 20, 20, p);
        }))
            Check(Near(dark.GetPixel(10, 10), new SKColor(0, 255, 0)), "a blurred shape blends with its mode " + dark.GetPixel(10, 10));

        // ---- XPS -----------------------------------------------------------
        // Real SkiaSharp makes XPS only on Windows (null elsewhere). The
        // part names in a ZIP's headers are never compressed, so they are
        // checked on either; RustBCL stores its pages as PNGs, one decoded.
        var xpsStream = new MemoryStream();
        var xpsDoc = SKDocument.CreateXps(xpsStream);
        if (xpsDoc == null)
            Check(!OperatingSystem.IsWindows(), "CreateXps is null only off Windows");
        else
        {
            using (xpsDoc)
            {
                for (int page = 0; page < 2; page++)
                {
                    var c = xpsDoc.BeginPage(200, 100);
                    using var p = new SKPaint { Color = page == 0 ? SKColors.Blue : SKColors.Red };
                    c.DrawRect(10, 10, 50, 50, p);
                    xpsDoc.EndPage();
                }
                xpsDoc.Close();
            }
            byte[] xps = xpsStream.ToArray();
            string latin = System.Text.Encoding.Latin1.GetString(xps);
            Check(xps.Length > 4 && xps[0] == (byte)'P' && xps[1] == (byte)'K'
                && latin.Contains("[Content_Types].xml") && latin.Contains("FixedDocumentSequence.fdseq")
                && latin.Contains("Pages/1.fpage") && latin.Contains("Pages/2.fpage"), "XPS package of two pages (" + xps.Length + " bytes)");
            // the first stored PNG part, if any: page 1, blue at (35, 35) points
            for (int at = latin.IndexOf("PK\u0003\u0004", StringComparison.Ordinal); at >= 0; at = latin.IndexOf("PK\u0003\u0004", at + 4, StringComparison.Ordinal))
            {
                int method = xps[at + 8] | xps[at + 9] << 8;
                int size = BitConverter.ToInt32(xps, at + 18);
                int nameLen = xps[at + 26] | xps[at + 27] << 8, extra = xps[at + 28] | xps[at + 29] << 8;
                string name = latin.Substring(at + 30, nameLen);
                if (method != 0 || !name.EndsWith("1.png")) continue;
                byte[] png = new byte[size];
                Array.Copy(xps, at + 30 + nameLen + extra, png, 0, size);
                using var pic = SKBitmap.Decode(png);
                var px = pic.GetPixel(pic.Width * 35 / 200, pic.Height * 35 / 100);
                var bg = pic.GetPixel(pic.Width - 2, pic.Height - 2);
                Check(px.Blue > 200 && px.Red < 50 && bg.Alpha == 0, "XPS page 1 picture " + pic.Width + "x" + pic.Height + " " + px);
                break;
            }
        }

        // ---- System.Drawing LockBits ----------------------------------------
        if (OperatingSystem.IsWindows() || !OperatingSystem.IsLinux())
        {
            using var bm = new Bitmap(8, 4, PixelFormat.Format32bppArgb);
            bm.SetPixel(1, 1, Color.FromArgb(255, 10, 20, 30));
            var data = bm.LockBits(new Rectangle(0, 0, 8, 4), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            byte[] row = new byte[data.Stride * 4];
            Marshal.Copy(data.Scan0, row, 0, row.Length);
            int o = data.Stride + 4;
            Check(row[o] == 30 && row[o + 1] == 20 && row[o + 2] == 10 && row[o + 3] == 255, "LockBits reads BGRA " + row[o] + "," + row[o + 1] + "," + row[o + 2]);
            row[2 * data.Stride + 3 * 4 + 2] = 200; // red of (3, 2)
            row[2 * data.Stride + 3 * 4 + 3] = 255;
            Marshal.Copy(row, 0, data.Scan0, row.Length);
            bm.UnlockBits(data);
            Check(bm.GetPixel(3, 2).R == 200 && bm.GetPixel(3, 2).A == 255, "UnlockBits writes back " + bm.GetPixel(3, 2));
            var d24 = bm.LockBits(new Rectangle(1, 1, 2, 1), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            byte[] px = new byte[3];
            Marshal.Copy(d24.Scan0, px, 0, 3);
            bm.UnlockBits(d24);
            Check(px[0] == 30 && px[1] == 20 && px[2] == 10 && d24.Stride % 4 == 0, "24bpp sub-rectangle");
        }
        return fails;
    }
}
