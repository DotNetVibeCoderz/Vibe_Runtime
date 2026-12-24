using System;
using SkiaSharp;

/// Surfaces made with a GRContext show what the same calls show on a surface
/// in memory. Where there is no GPU for the program (dotnet without an OpenGL
/// context, RustCLR on most hosts) CreateGl gives null and both are in memory:
/// the checks then only hold the calls together.
static class SkiaGpuChecks
{
    internal static int fails, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL SkiaGpuChecks: " + what); } }

    const int W = 320, H = 240;
    static readonly SKImageInfo info = new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul);
    static GRContext context;

    static GRContext Context()
    {
        try { return GRContext.CreateGl(); }
        catch (Exception) { return null; }
    }

    static SKSurface Surface(bool gpu) => gpu && context != null ? SKSurface.Create(context, true, info) : SKSurface.Create(info);

    static uint[] Pixels(SKSurface s)
    {
        using SKImage i = s.Snapshot();
        using SKBitmap b = SKBitmap.FromImage(i);
        uint[] p = new uint[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) p[y * W + x] = (uint)b.GetPixel(x, y);
        return p;
    }

    /// Draws the same on both and compares: how far a channel may be off, and
    /// how many pixels may be off further (edges a triangle covers a little
    /// differently from the exact share).
    static void Same(string what, int near, int more, Action<SKCanvas> draw)
    {
        using SKSurface a = Surface(false), b = Surface(true);
        draw(a.Canvas);
        draw(b.Canvas);
        uint[] p = Pixels(a), q = Pixels(b);
        int worst = 0, off = 0, at = 0;
        for (int i = 0; i < p.Length; i++)
        {
            int d = 0;
            for (int k = 0; k < 32; k += 8) d = Math.Max(d, Math.Abs((int)(p[i] >> k & 255) - (int)(q[i] >> k & 255)));
            if (d > near) off++;
            if (d > worst) { worst = d; at = i; }
        }
        Check(off <= more, what + ": " + off + " pixels off, the worst by " + worst + " at " + at % W + "," + at / W + " (" + p[at].ToString("X8") + " / " + q[at].ToString("X8") + ")");
    }

    static SKPaint Paint(uint color, bool smooth = true) => new SKPaint { Color = new SKColor(color), IsAntialias = smooth };
    static SKPaint Line(uint color, float width) => new SKPaint { Color = new SKColor(color), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width };

    static SKBitmap Picture()
    {
        var b = new SKBitmap(new SKImageInfo(40, 30, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (int y = 0; y < 30; y++) for (int x = 0; x < 40; x++) b.SetPixel(x, y, new SKColor((byte)(x * 6), (byte)(y * 8), 90, (byte)(x < 20 ? 255 : 120)));
        return b;
    }

    /// Which pixels a white picture of 40 x 30 covers: "left,top..right,bottom".
    static string Covered(Action<SKCanvas, SKBitmap> draw)
    {
        using SKSurface s = Surface(false);
        using var white = new SKBitmap(new SKImageInfo(40, 30, SKColorType.Rgba8888, SKAlphaType.Premul));
        white.Erase(SKColors.White);
        s.Canvas.Clear(SKColors.Black);
        draw(s.Canvas, white);
        uint[] p = Pixels(s);
        int l = W, t = H, r = -1, b = -1;
        for (int i = 0; i < p.Length; i++)
            if (p[i] != 0xFF000000) { l = Math.Min(l, i % W); r = Math.Max(r, i % W); t = Math.Min(t, i / W); b = Math.Max(b, i / W); }
        return r < 0 ? "none" : l + "," + t + ".." + r + "," + b;
    }

    /// A picture between two pixels goes to the nearer ones, and is softened
    /// at its edges only when the paint says so.
    static void Edges()
    {
        foreach (var (at, want) in new[] { (60f, "60,60..99,89"), (60.25f, "60,60..99,89"), (60.5f, "61,61..100,90"), (60.75f, "61,61..100,90"), (-15f, "0,0..24,14") })
        {
            string there = Covered((c, b) => c.DrawBitmap(b, at, at));
            string moved = Covered((c, b) => { c.Translate(at, at); c.DrawBitmap(b, 0, 0); });
            Check(there == want && moved == want, "a picture at " + at + " covers " + there + " / " + moved);
        }
        Check(Covered((c, b) => c.DrawBitmap(b, -39.6f, 5)) == "none", "a picture almost outside");
        Check(Covered((c, b) => c.DrawBitmap(b, new SKRect(10.25f, 10.75f, 30.25f, 25.75f))) == "10,11..29,25", "a picture scaled between pixels");
        using SKPaint smooth = new SKPaint { IsAntialias = true };
        Check(Covered((c, b) => c.DrawBitmap(b, 5.5f, 5.25f, smooth)) == "5,5..45,35", "a picture with smooth edges");
    }

    internal static int Run()
    {
        Edges();
        context = Context();
        Check(context == null || !context.IsAbandoned && context.Backend == GRBackend.OpenGL, "a context that works");

        Same("rectangles", 2, 0, c =>
        {
            c.Clear(new SKColor(0xFF204060));
            c.DrawRect(10, 10, 100, 60, Paint(0xFFFFFFFF, false));
            c.DrawRect(20.25f, 20.5f, 60.5f, 30.75f, Paint(0xFF802010));
            c.DrawRect(60, 40, 90, 70, Paint(0x8040C020));
            c.DrawRect(200.25f, 10.25f, 0.5f, 100, Paint(0xFFFFFFFF));
            c.DrawRect(-20, 200, 400, 100, Paint(0x40FFFFFF, false));
        });
        Same("gradients", 3, 0, c =>
        {
            c.Clear(SKColors.Black);
            using var g = SKShader.CreateLinearGradient(new SKPoint(20, 0), new SKPoint(180, 100), new[] { SKColors.Red, SKColors.Yellow, SKColors.Blue }, new[] { 0.1f, 0.4f, 1f }, SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = g };
            c.DrawRect(0, 0, 200, 110, p);
            c.Save(); c.Translate(100, 120); c.Scale(0.5f, 1); c.DrawRect(0, 0, 400, 110, p); c.Restore();
            using var r = SKShader.CreateRadialGradient(new SKPoint(60, 180), 50, new[] { SKColors.White, SKColors.Transparent }, null, SKShaderTileMode.Clamp);
            using var q = new SKPaint { Shader = r };
            c.DrawRect(5, 120, 90, 110, q);
        });
        Same("round shapes", 24, 30, c =>
        {
            c.Clear(SKColors.White);
            c.DrawCircle(80, 90, 70.5f, Paint(0xFF206040));
            c.DrawCircle(200.3f, 40.7f, 9, Paint(0xC0A02020));
            c.DrawRoundRect(170, 70, 130.5f, 90, 14, 14, Paint(0xFF3050A0));
            c.DrawOval(new SKRect(100, 150, 300, 230), Paint(0x80E0A000));
            c.Save(); c.RotateDegrees(20, 160, 120); c.DrawRect(130, 80, 90, 70, Paint(0x60000000)); c.Restore();
        });
        Same("words and lines", 24, 12, c =>
        {
            c.Clear(new SKColor(0xFFF4F0E8));
            using var f = new SKFont(SKTypeface.Default, 18);
            c.DrawText("Buitenzorg 0123", 12, 30, f, Paint(0xFF1A3A2A));
            c.DrawText("Buitenzorg 0123", 12, 60, f, Paint(0xFF1A3A2A));
            c.DrawText("miring", 150.5f, 80.25f, f, Paint(0x90AA2020));
            c.DrawLine(10, 100, 300, 180, Line(0xFF2040C0, 3));
            c.DrawLine(10.5f, 200, 10.5f, 235, Line(0xFF2040C0, 1));
            using var cap = Line(0xFF208040, 12); cap.StrokeCap = SKStrokeCap.Square;
            c.DrawLine(250, 30, 300, 60, cap);
            cap.StrokeCap = SKStrokeCap.Round;
            c.DrawLine(250, 90, 300, 90, cap);
            using var path = new SKPath();
            path.MoveTo(30, 220); path.LineTo(80, 130); path.LineTo(130, 220); path.LineTo(20, 160); path.LineTo(140, 160); path.Close();
            c.DrawPath(path, Paint(0xFF805020));
            c.DrawPath(path, Line(0xFF000000, 1.5f));
            c.DrawRoundRect(180, 150, 120, 70, 10, 10, Line(0xFF404040, 2));
        });
        Same("clips", 24, 12, c =>
        {
            c.Clear(SKColors.LightGray);
            c.Save();
            c.ClipRect(new SKRect(20, 20, 150, 120));
            c.DrawCircle(60, 60, 60, Paint(0xFFCC3300));
            c.Save(); c.ClipRect(new SKRect(100, 0, 300, 90)); c.Clear(SKColors.Navy); c.Restore();
            c.DrawRect(140, 100, 100, 100, Paint(0xFF00AA44));
            c.Restore();
            c.Save();
            using var r = new SKPath(); r.AddRoundRect(new SKRect(170, 30, 300, 130), 30, 30);
            c.ClipPath(r, SKClipOperation.Intersect, true);
            c.DrawRect(160, 20, 150, 60, Paint(0xFF114488));
            c.DrawCircle(230, 100, 45, Paint(0xFFEEDD22));
            using (SKBitmap b = Picture()) c.DrawBitmap(b, 165, 25);
            c.ClipRect(new SKRect(200, 60, 260, 240));
            c.DrawPaint(Paint(0x60FFFFFF));
            c.Restore();
            c.DrawRect(0, 200, 320, 40, Paint(0xFF333333));
        });
        Same("pictures", 3, 0, c =>
        {
            c.Clear(new SKColor(0xFF506070));
            using SKBitmap b = Picture();
            c.DrawBitmap(b, 10, 10);
            c.DrawBitmap(b, new SKRect(10, 5, 30, 25), new SKRect(70, 10, 90, 30));
            c.DrawBitmap(b, new SKRect(0, 0, 40, 30), new SKRect(120, 10, 240, 100));
            c.DrawBitmap(b, 60.5f, 60.25f, Paint(0x80000000));
            c.Save(); c.Translate(200, 130); c.RotateDegrees(30); c.DrawBitmap(b, 0, 0); c.Restore();
            c.DrawBitmap(b, -15, 220);
            c.DrawBitmap(b, 300, 200);
        });
        Same("layers, blurs and filters", 24, 12, c =>
        {
            c.Clear(SKColors.White);
            using (SKPaint half = Paint(0x80000000))
            {
                c.SaveLayer(half);
                c.DrawRect(20, 20, 100, 60, Paint(0xFFFF0000));
                c.DrawCircle(120, 80, 40, Paint(0xFF0000FF));
                c.Restore();
            }
            using (var blur = Paint(0xA0000000))
            using (blur.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6))
            {
                c.DrawRoundRect(180, 30, 100, 70, 8, 8, blur);
                c.DrawRoundRect(180, 130, 100, 70, 8, 8, blur);
            }
            c.DrawRoundRect(176, 24, 100, 70, 8, 8, Paint(0xFFFFFFFF));
            using (var drop = Paint(0xFF226622))
            using (drop.ImageFilter = SKImageFilter.CreateDropShadow(5, 5, 3, 3, new SKColor(0x80000000)))
                c.DrawCircle(60, 170, 40, drop);
        });
        Same("what only memory does, and back", 24, 12, c =>
        {
            c.Clear(SKColors.Teal);
            c.DrawCircle(100, 100, 60, Paint(0xFFFFFFFF));
            using (var p = Paint(0xFF808000)) { p.BlendMode = SKBlendMode.Multiply; c.DrawRect(60, 60, 120, 120, p); }
            c.DrawRect(150, 150, 60, 60, Paint(0x80FF0000));
            using (var p = Paint(0xFF000000)) { p.BlendMode = SKBlendMode.Clear; c.DrawRect(10, 10, 40, 40, p); }
        });
        Same("a frame after another", 24, 12, c =>
        {
            for (int i = 0; i < 4; i++)
            {
                c.Clear(new SKColor((byte)(i * 40), 60, 90));
                c.DrawCircle(40 + i * 30, 100, 30, Paint(0xFFFFFF00));
                using var f = new SKFont(SKTypeface.Default, 14);
                c.DrawText("gerak", 20 + i * 11, 200, f, Paint(0xFFFFFFFF));
                if (i == 1) c.Clear(SKColors.Transparent);
            }
            c.DrawPaint(Paint(0xFF102030));
            c.DrawRect(5, 5, 20, 20, Paint(0xFFFFFFFF));
        });
        Same("nothing opaque under it", 2, 0, c =>
        {
            c.Clear(SKColors.Transparent);
            c.DrawRect(30, 30, 100, 100, Paint(0x80FF8000));
        });

        // the picture taken half-way stays as it was, and drawing goes on
        using (SKSurface s = Surface(true))
        {
            s.Canvas.Clear(SKColors.Red);
            using SKImage early = s.Snapshot();
            s.Canvas.DrawRect(0, 0, 160, 240, Paint(0xFF0000FF, false));
            using SKPixmap now = s.PeekPixels();
            using SKBitmap was = SKBitmap.FromImage(early);
            Check(was.GetPixel(10, 10) == SKColors.Red && was.GetPixel(200, 10) == SKColors.Red, "a snapshot stays as it was");
            Check(now.GetPixelColor(10, 10) == SKColors.Blue && now.GetPixelColor(200, 10) == SKColors.Red, "the pixels are the latest");
            s.Canvas.DrawRect(100, 100, 150, 50, Paint(0xFF00FF00, false));
            using SKSurface other = Surface(true);
            other.Canvas.Clear(SKColors.White);
            other.Canvas.DrawSurface(s, 50, 0);
            s.Flush();
            uint[] p = Pixels(other);
            Check(p[10 * W + 10] == 0xFFFFFFFF && p[10 * W + 60] == 0xFF0000FF && p[120 * W + 160] == 0xFF00FF00 && p[10 * W + 300] == 0xFFFF0000, "a surface drawn on another");
        }
        context?.Dispose();
        return fails;
    }
}
