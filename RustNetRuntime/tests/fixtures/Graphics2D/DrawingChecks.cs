using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class DrawingChecks
{
    internal static int fails, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL DrawingChecks: " + what); } }
    static bool Near(Color a, Color b, int tol = 8) => Math.Abs(a.A - b.A) <= tol && Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
    static string S(Color c) => c.A + "," + c.R + "," + c.G + "," + c.B;

    static Bitmap MakeBitmap(int w, int h) => new Bitmap(w, h);

    internal static int Run(string dir)
    {
        // Primitives
        Check(Color.Red.ToArgb() == unchecked((int)0xFFFF0000), "Color.Red argb");
        Check(Color.Red != Color.FromArgb(255, 255, 0, 0), "named != argb");
        Check(Color.FromArgb(255, 255, 0, 0).ToArgb() == Color.Red.ToArgb(), "argb equal");
        Check(Color.Red.Name == "Red" && Color.FromArgb(0x10, 0x20, 0x30).Name == "ff102030", "names " + Color.FromArgb(0x10, 0x20, 0x30).Name);
        Check(Color.FromName("cornflowerblue").ToArgb() == Color.CornflowerBlue.ToArgb(), "FromName");
        Check(Math.Abs(Color.FromArgb(255, 0, 0).GetHue() - 0) < 0.01 && Math.Abs(Color.FromArgb(0, 255, 0).GetHue() - 120) < 0.01, "hue");
        Check(Color.Red.ToString() == "Color [Red]" && Color.FromArgb(1, 2, 3, 4).ToString() == "Color [A=1, R=2, G=3, B=4]", "ToString " + Color.FromArgb(1, 2, 3, 4));
        Check(ColorTranslator.FromHtml("#1A2B3C").ToArgb() == Color.FromArgb(0x1A, 0x2B, 0x3C).ToArgb() && ColorTranslator.ToHtml(Color.FromArgb(1, 2, 3)) == "#010203", "html");
        Check(Rectangle.Intersect(new Rectangle(0, 0, 10, 10), new Rectangle(5, 5, 10, 10)) == new Rectangle(5, 5, 5, 5), "intersect");
        Check(new Rectangle(1, 2, 3, 4).ToString() == "{X=1,Y=2,Width=3,Height=4}", "rect ToString");
        Check(new Point(3, 4).ToString() == "{X=3,Y=4}" && new Size(5, 6).ToString() == "{Width=5, Height=6}", "pt/size ToString");

        // Image.Width/Height are not virtual in .NET: `x?.Height` compiles to a direct call
        Check((MakeBitmap(7, 5)?.Height ?? 0) == 5 && (MakeBitmap(7, 5)?.Width ?? 0) == 7, "Image.Height through ?.");
        // right to left: Near is the right edge
        using (var rtl = new Bitmap(120, 30))
        using (var g = Graphics.FromImage(rtl))
        {
            g.Clear(Color.White);
            var f = new StringFormat(StringFormatFlags.DirectionRightToLeft) { Alignment = StringAlignment.Near };
            using var font = new Font(FontFamily.GenericSansSerif, 14, GraphicsUnit.Pixel);
            g.DrawString("ab", font, Brushes.Black, new RectangleF(0, 0, 120, 30), f);
            bool right = false, left = false;
            for (int y = 0; y < 30; y++)
                for (int x = 0; x < 120; x++)
                    if (rtl.GetPixel(x, y).R < 128) { if (x >= 80) right = true; if (x < 40) left = true; }
            Check(right && !left, "DirectionRightToLeft puts Near at the right edge");
        }
        // MeasureCharacterRanges: one region per range, where the characters are drawn
        using (var probe = new Bitmap(300, 60))
        using (var g = Graphics.FromImage(probe))
        using (var font = new Font(FontFamily.GenericSansSerif, 20, GraphicsUnit.Pixel))
        {
            var f = new StringFormat();
            f.SetMeasurableCharacterRanges(new[] { new CharacterRange(0, 1), new CharacterRange(4, 3), new CharacterRange(0, 7) });
            Region[] rs = g.MeasureCharacterRanges("abc def", font, new RectangleF(10, 5, 280, 50), f);
            Check(rs.Length == 3, "three regions for three ranges");
            RectangleF a = rs[0].GetBounds(g), d = rs[1].GetBounds(g), all = rs[2].GetBounds(g);
            Check(a.Width > 2 && a.Height > 10 && a.X >= 10 && a.X < 20, "first letter cell " + a);
            Check(d.X > a.Right && Math.Abs(d.Right - all.Right) < 1.5f, "'def' ends where the line ends " + d + " / " + all);
            Check(Math.Abs(all.X - a.X) < 0.5f, "the whole range starts at the first letter");
            // two regions unioned stay two shapes: the gap between them is outside
            Region both = rs[0].Clone();
            both.Union(rs[1]);
            float midY = a.Y + a.Height / 2;
            Check(both.IsVisible(a.X + a.Width / 2, midY) && both.IsVisible(d.X + d.Width / 2, midY) && !both.IsVisible((a.Right + d.X) / 2, midY),
                "a union of character regions keeps the gap between them");
            bool threw = false;
            try { f.SetMeasurableCharacterRanges(new CharacterRange[33]); } catch (OverflowException) { threw = true; }
            Check(threw, "more than 32 ranges is an OverflowException");
            Check(g.MeasureCharacterRanges("abc", font, new RectangleF(0, 0, 100, 30), new StringFormat()).Length == 0, "no ranges set: no regions");
        }
        // Arabic shaping: lam + alef join into one ligature, narrower than the two letters apart
        string arial = OperatingSystem.IsWindows() ? @"C:\Windows\Fonts\arial.ttf" : "";
        if (arial.Length > 0 && File.Exists(arial))
        {
            using var pfc = new System.Drawing.Text.PrivateFontCollection();
            pfc.AddFontFile(arial);
            Check(pfc.Families.Length == 1 && pfc.Families[0].Name == "Arial", "PrivateFontCollection lists the file's own family");
            using var probe = new Bitmap(10, 10);
            using var pg = Graphics.FromImage(probe);
            using var af = new Font(pfc.Families[0], 40, GraphicsUnit.Pixel);
            var nf = StringFormat.GenericTypographic;
            float lig = pg.MeasureString("\u0644\u0627", af, PointF.Empty, nf).Width;
            float apart = pg.MeasureString("\u0644", af, PointF.Empty, nf).Width + pg.MeasureString("\u0627", af, PointF.Empty, nf).Width;
            Check(lig > 0 && lig < apart * 0.9f, "lam-alef ligature (" + lig + " vs " + apart + ")");
            // in right-to-left text the first word is drawn on the right
            var rf = new StringFormat(StringFormatFlags.DirectionRightToLeft);
            string two = "\u0633\u0644\u0627\u0645 \u0634\u0643\u0631";
            rf.SetMeasurableCharacterRanges(new[] { new CharacterRange(0, 4), new CharacterRange(5, 3) });
            Region[] ar = pg.MeasureCharacterRanges(two, af, new RectangleF(0, 0, 400, 60), rf);
            Check(ar.Length == 2 && ar[0].GetBounds(pg).X > ar[1].GetBounds(pg).X, "Arabic: the first word's cells lie right of the second's");
        }

        using var bmp = new Bitmap(200, 150);
        Check(bmp.GetPixel(0, 0).ToArgb() == 0, "new bitmap transparent");
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.FillRectangle(Brushes.Red, 10, 10, 20, 20);
            g.DrawLine(Pens.Blue, 0, 50, 199, 50);
            g.FillEllipse(new SolidBrush(Color.FromArgb(0, 128, 0)), 60, 10, 40, 40);
            using var pen3 = new Pen(Color.Black, 3);
            g.DrawRectangle(pen3, 120, 10, 30, 30);
            g.FillPolygon(Brushes.Orange, new[] { new Point(10, 70), new Point(50, 70), new Point(30, 100) });
            using var lg = new LinearGradientBrush(new Rectangle(60, 70, 100, 20), Color.Black, Color.White, LinearGradientMode.Horizontal);
            g.FillRectangle(lg, 60, 70, 100, 20);
            g.TranslateTransform(170, 120);
            g.RotateTransform(45);
            g.FillRectangle(Brushes.Purple, -5, -5, 10, 10);
            g.ResetTransform();
            g.SetClip(new Rectangle(0, 110, 50, 40));
            g.FillEllipse(Brushes.Teal, 0, 110, 100, 40);
            g.ResetClip();
            using var font = new Font("Arial", 12);
            g.DrawString("Halo", font, Brushes.Black, 60, 110);
            var sz = g.MeasureString("Halo", font);
            Console.WriteLine("MeasureString(Halo, Arial 12) = " + sz + ", font.Height=" + font.Height);
            Check(sz.Width > 25 && sz.Width < 60 && sz.Height > 14 && sz.Height < 24, "measure " + sz);
        }
        Check(bmp.GetPixel(20, 20) == Color.FromArgb(255, 255, 0, 0), "fill rect " + S(bmp.GetPixel(20, 20)));
        Check(bmp.GetPixel(9, 20).ToArgb() == Color.White.ToArgb() && bmp.GetPixel(10, 20).ToArgb() == Color.Red.ToArgb() && bmp.GetPixel(29, 20).ToArgb() == Color.Red.ToArgb() && bmp.GetPixel(30, 20).ToArgb() == Color.White.ToArgb(), "rect edges " + S(bmp.GetPixel(9, 20)) + " " + S(bmp.GetPixel(10, 20)) + " " + S(bmp.GetPixel(29, 20)) + " " + S(bmp.GetPixel(30, 20)));
        Check(bmp.GetPixel(100, 50).ToArgb() == Color.Blue.ToArgb() && bmp.GetPixel(100, 49).ToArgb() == Color.White.ToArgb() && bmp.GetPixel(100, 51).ToArgb() == Color.White.ToArgb(), "line row " + S(bmp.GetPixel(100, 49)) + " " + S(bmp.GetPixel(100, 50)) + " " + S(bmp.GetPixel(100, 51)));
        Check(Near(bmp.GetPixel(80, 30), Color.FromArgb(0, 128, 0)), "ellipse " + S(bmp.GetPixel(80, 30)));
        Check(bmp.GetPixel(120, 25).ToArgb() == Color.Black.ToArgb() && bmp.GetPixel(135, 25).ToArgb() == Color.White.ToArgb(), "pen3 " + S(bmp.GetPixel(120, 25)));
        Check(Near(bmp.GetPixel(30, 80), Color.Orange), "polygon " + S(bmp.GetPixel(30, 80)));
        int mid = bmp.GetPixel(110, 80).R;
        Check(mid > 100 && mid < 155, "gradient mid " + mid);
        Check(bmp.GetPixel(61, 80).R < 20 && bmp.GetPixel(158, 80).R > 235, "gradient ends " + bmp.GetPixel(61, 80).R + " " + bmp.GetPixel(158, 80).R);
        Check(Near(bmp.GetPixel(170, 120), Color.Purple), "rotated " + S(bmp.GetPixel(170, 120)));
        Check(Near(bmp.GetPixel(40, 130), Color.Teal) && bmp.GetPixel(60, 130).ToArgb() == Color.White.ToArgb(), "clip " + S(bmp.GetPixel(60, 130)));
        int dark = 0;
        for (int y = 110; y < 130; y++) for (int x = 60; x < 100; x++) if (bmp.GetPixel(x, y).R < 100) dark++;
        Check(dark > 30, "text drawn: " + dark + " dark pixels");

        // Path, matrix, region
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(0, 0, 100, 50);
            Check(path.IsVisible(50, 25) && !path.IsVisible(2, 2), "path visible");
            var b = path.GetBounds();
            Check(Math.Abs(b.Width - 100) < 1 && Math.Abs(b.Height - 50) < 1, "bounds " + b);
            path.AddLine(0, 0, 10, 10);
            Console.WriteLine("ellipse+line PointCount=" + path.PointCount);
        }
        var m = new Matrix();
        m.Translate(10, 20);
        m.Rotate(90);
        var pts = new[] { new PointF(1, 0) };
        m.TransformPoints(pts);
        Check(Math.Abs(pts[0].X - 10) < 0.01 && Math.Abs(pts[0].Y - 21) < 0.01, "matrix " + pts[0]);
        var r = new Region(new Rectangle(0, 0, 10, 10));
        r.Union(new Rectangle(20, 0, 10, 10));
        Check(r.IsVisible(25, 5) && !r.IsVisible(15, 5), "region");

        // Save/load round trip
        string file = Path.Combine(Path.GetTempPath(), "drawcheck.png");
        bmp.Save(file, ImageFormat.Png);
        using (var back = new Bitmap(file))
        {
            Check(back.Width == 200 && back.Height == 150 && back.GetPixel(20, 20).ToArgb() == Color.Red.ToArgb(), "png round trip");
            Check(back.RawFormat.Equals(ImageFormat.Png), "raw format png");
        }
        using (var clone = bmp.Clone(new Rectangle(10, 10, 20, 20), PixelFormat.Format32bppArgb))
            Check(clone.GetPixel(5, 5).ToArgb() == Color.Red.ToArgb(), "clone rect");
        using (var tall = new Bitmap(4, 2))
        {
            tall.SetPixel(0, 0, Color.Red);
            tall.RotateFlip(RotateFlipType.Rotate90FlipNone);
            Check(tall.Width == 2 && tall.Height == 4 && tall.GetPixel(1, 0).ToArgb() == Color.Red.ToArgb(), "rotate90 " + tall.Width + "x" + tall.Height);
        }
        var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Jpeg);
        ms.Position = 0;
        using (var j = (Bitmap)Image.FromStream(ms))
            Check(j.Width == 200 && Near(j.GetPixel(20, 20), Color.Red, 40), "jpeg " + S(j.GetPixel(20, 20)));
        bmp.Save(Path.Combine(dir, "drawcheck-out.png"));
        
        return fails;
    }
}
