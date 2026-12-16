using System;
using System.IO;

static class Program
{
    static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : Path.GetTempPath();
        DrawingChecks.Run(dir);
        SkiaChecks.Run(dir);
        SkiaAdvancedChecks.Run(dir);
        int checks = DrawingChecks.checks + SkiaChecks.checks + SkiaAdvancedChecks.checks;
        int failed = DrawingChecks.fails + SkiaChecks.fails + SkiaAdvancedChecks.fails;
        Console.WriteLine("Graphics2D: checks=" + checks + " failed=" + failed);
        return failed;
    }
}
