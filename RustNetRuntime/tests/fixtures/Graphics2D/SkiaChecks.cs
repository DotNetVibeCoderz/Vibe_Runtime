using System;
using System.IO;
using SkiaSharp;

static class SkiaChecks
{
    internal static int fails, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL SkiaChecks: " + what); } }
    static bool Near(SKColor a, SKColor b, int tol = 8) => Math.Abs(a.Alpha - b.Alpha) <= tol && Math.Abs(a.Red - b.Red) <= tol && Math.Abs(a.Green - b.Green) <= tol && Math.Abs(a.Blue - b.Blue) <= tol;

    internal static int Run(string dir)
    {
        Check(SKColors.Red == new SKColor(255, 0, 0) && SKColors.Red.ToString() == "#ffff0000", "SKColors " + SKColors.Red);
        Check(SKColor.Parse("#80123456") == new SKColor(0x12, 0x34, 0x56, 0x80), "parse");
        var hsv = SKColor.FromHsv(120, 100, 100);
        Check(hsv == new SKColor(0, 255, 0), "hsv " + hsv);
        var m = SKMatrix.CreateTranslation(10, 20).PreConcat(SKMatrix.CreateRotationDegrees(90));
        var pt = m.MapPoint(1, 0);
        Check(Math.Abs(pt.X - 10) < 0.01 && Math.Abs(pt.Y - 21) < 0.01, "matrix " + pt);
        Check(SKRect.Create(10, 10, 20, 30).ToString() == "{Left=10,Top=10,Width=20,Height=30}", "rect " + SKRect.Create(10, 10, 20, 30));

        // Clear inside a clip replaces only the clipped pixels (Avalonia's
        // dirty-rect redraws rely on it; a fast path once cleared the whole row).
        {
            var clipBmp = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var cc = new SKCanvas(clipBmp);
            cc.Clear(SKColors.Green);
            cc.Save();
            cc.ClipRect(new SKRect(2, 2, 30, 18));
            cc.Clear(SKColors.Transparent);
            cc.Restore();
            Check(clipBmp.GetPixel(29, 10).Alpha == 0 && clipBmp.GetPixel(30, 10) == SKColors.Green && clipBmp.GetPixel(1, 10) == SKColors.Green,
                "clear inside a clip " + clipBmp.GetPixel(29, 10) + " " + clipBmp.GetPixel(30, 10) + " " + clipBmp.GetPixel(1, 10));
        }

        var info = new SKImageInfo(200, 150);
        using var surface = SKSurface.Create(info);
        var c = surface.Canvas;
        c.Clear(SKColors.White);
        using (var p = new SKPaint { Color = SKColors.Red })
            c.DrawRect(10, 10, 20, 20, p);
        using (var p = new SKPaint { Color = SKColors.Blue, IsAntialias = true })
            c.DrawCircle(80, 30, 20, p);
        using (var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 3 })
            c.DrawRect(120, 10, 30, 30, p);
        using (var p = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(60, 0), new SKPoint(160, 0), new[] { SKColors.Black, SKColors.White }, SKShaderTileMode.Clamp) })
            c.DrawRect(60, 70, 100, 20, p);
        using (var path = SKPath.ParseSvgPathData("M10 70 L50 70 L30 100 Z"))
        using (var p = new SKPaint { Color = SKColors.Orange, IsAntialias = true })
            c.DrawPath(path, p);
        c.Save();
        c.Translate(170, 120);
        c.RotateDegrees(45);
        using (var p = new SKPaint { Color = SKColors.Purple })
            c.DrawRect(-5, -5, 10, 10, p);
        c.Restore();
        c.Save();
        c.ClipRect(SKRect.Create(0, 110, 50, 40));
        using (var p = new SKPaint { Color = SKColors.Teal, IsAntialias = true })
            c.DrawOval(SKRect.Create(0, 110, 100, 40), p);
        c.Restore();
        using (var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 16))
        using (var p = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        {
            c.DrawText("Halo", 60, 125, font, p);
            float w = font.MeasureText("Halo");
            Console.WriteLine("MeasureText(Halo, Arial 16) = " + w + ", spacing " + font.Spacing);
            Check(w > 25 && w < 45, "measure " + w);
        }
        using (var p = new SKPaint { Color = SKColors.Green, IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3) })
            c.DrawCircle(110, 130, 8, p);

        using var img = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(img);
        Check(bmp.GetPixel(20, 20) == SKColors.Red, "rect " + bmp.GetPixel(20, 20));
        Check(bmp.GetPixel(9, 20) == SKColors.White && bmp.GetPixel(10, 20) == SKColors.Red && bmp.GetPixel(29, 20) == SKColors.Red && bmp.GetPixel(30, 20) == SKColors.White, "rect edges");
        Check(Near(bmp.GetPixel(80, 30), SKColors.Blue), "circle " + bmp.GetPixel(80, 30));
        Check(bmp.GetPixel(120, 25) == SKColors.Black && bmp.GetPixel(135, 25) == SKColors.White, "stroke " + bmp.GetPixel(120, 25));
        int mid = bmp.GetPixel(110, 80).Red;
        Check(mid > 100 && mid < 155, "gradient mid " + mid);
        Check(Near(bmp.GetPixel(30, 80), SKColors.Orange), "path " + bmp.GetPixel(30, 80));
        Check(Near(bmp.GetPixel(170, 120), SKColors.Purple), "rotated " + bmp.GetPixel(170, 120));
        Check(Near(bmp.GetPixel(40, 130), SKColors.Teal) && bmp.GetPixel(60, 130) == SKColors.White, "clip " + bmp.GetPixel(60, 130));
        int dark = 0;
        for (int y = 108; y < 130; y++) for (int x = 60; x < 100; x++) if (bmp.GetPixel(x, y).Red < 100) dark++;
        Check(dark > 30, "text " + dark);
        var blurEdge = bmp.GetPixel(110, 141);
        Check(blurEdge.Green < 255 && blurEdge.Red < 250 && blurEdge != SKColors.White, "blur reaches past the circle " + blurEdge);

        using (var path = new SKPath())
        {
            path.AddCircle(50, 50, 40);
            Check(path.Contains(50, 50) && !path.Contains(5, 5), "contains");
            var b = path.Bounds;
            Check(Math.Abs(b.Width - 80) < 1, "bounds " + b);
        }
        var png = img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
        using (var back = SKBitmap.Decode(png))
            Check(back.Width == 200 && back.GetPixel(20, 20) == SKColors.Red, "png round trip");
        File.WriteAllBytes(Path.Combine(dir, "skiacheck-out.png"), png);
        
        return fails;
    }
}
