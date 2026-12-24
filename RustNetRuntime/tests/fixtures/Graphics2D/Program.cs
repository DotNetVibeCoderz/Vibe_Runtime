using System;
using System.IO;

static class Program
{
    static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : Path.GetTempPath();
        if (Array.IndexOf(args, "gpu") < 0)   // else only what a GPU can change
        {
            DrawingChecks.Run(dir);
            SkiaChecks.Run(dir);
            SkiaAdvancedChecks.Run(dir);
        }
        SkiaGpuChecks.Run();
        int checks = DrawingChecks.checks + SkiaChecks.checks + SkiaAdvancedChecks.checks + SkiaGpuChecks.checks;
        int failed = DrawingChecks.fails + SkiaChecks.fails + SkiaAdvancedChecks.fails + SkiaGpuChecks.fails;
        Console.WriteLine("Graphics2D: checks=" + checks + " failed=" + failed);
        return failed;
    }
}
