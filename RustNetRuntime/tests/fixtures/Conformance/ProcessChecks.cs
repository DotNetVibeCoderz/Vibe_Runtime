using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

// Other programs: started, talked to, waited for and ended. The shell of the
// system is the other program, so that the answers are the same everywhere.
static partial class Program
{
    static readonly bool s_windows = OperatingSystem.IsWindows();

    /// <summary>`windows` for cmd.exe, `others` for sh.</summary>
    static ProcessStartInfo Shell(string windows, string others)
    {
        var s = new ProcessStartInfo(s_windows ? "cmd.exe" : "/bin/sh") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        if (s_windows) s.Arguments = "/d /c " + windows;
        else { s.ArgumentList.Add("-c"); s.ArgumentList.Add(others); }
        return s;
    }

    static string Flat(string text) => text.Replace("\r", "").TrimEnd('\n').Replace("\n", "|");

    static void ProcessChecks()
    {
        try
        {
            using Process p = Process.Start(Shell("echo satu& echo dua& exit 3", "echo satu; echo dua; exit 3"));
            string text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            CheckStr("Process: output and exit code", $"{Flat(text)}|{p.ExitCode}|{p.HasExited}|{p.Id > 0}|{p.ExitTime >= p.StartTime}", "satu|dua|3|True|True|True");
        }
        catch (PlatformNotSupportedException) { return; } // a device without other programs

        ProcessStartInfo talk = s_windows ? new ProcessStartInfo("sort.exe") : new ProcessStartInfo("sort");
        talk.RedirectStandardInput = talk.RedirectStandardOutput = true;
        using (Process p = Process.Start(talk))
        {
            p.StandardInput.WriteLine("nangka");
            p.StandardInput.Write("durian\nmangga\n");
            p.StandardInput.Close();
            CheckStr("Process: input", $"{Flat(p.StandardOutput.ReadToEnd())}|{p.WaitForExit(20000)}|{p.ExitCode}", "durian|mangga|nangka|True|0");
        }

        ProcessStartInfo both = Shell("echo keluar& echo salah 1>&2", "echo keluar; echo salah 1>&2");
        both.RedirectStandardError = true;
        var said = new List<string>();
        using (var p = new Process { StartInfo = both, EnableRaisingEvents = true })
        {
            using var exited = new ManualResetEventSlim();
            p.Exited += (_, _) => exited.Set();
            p.OutputDataReceived += (_, e) => { lock (said) said.Add(e.Data?.Trim() ?? "-"); };
            p.ErrorDataReceived += (_, e) => { lock (said) said.Add(e.Data?.Trim() ?? "-"); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            // (which of the two told it is the host's: Buitenzorg has one stream for both)
            CheckStr("Process: lines told, Exited", $"{string.Join(",", said.OrderBy(s => s, StringComparer.Ordinal))}|{exited.Wait(20000)}", "-,-,keluar,salah|True");
        }

        string dir = Path.Combine(Path.GetTempPath(), "rclr-pr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "ADA.TXT"), "x");
            ProcessStartInfo where = Shell("dir /b& echo %UJI%", "ls; echo \"$UJI\"");
            where.WorkingDirectory = dir;
            where.Environment["UJI"] = "teh manis";
            using Process p = Process.Start(where);
            CheckStr("Process: folder and environment", Flat(p.StandardOutput.ReadToEnd()), "ADA.TXT|teh manis");
        }
        finally { Directory.Delete(dir, true); }

        string how = "";
        try { Process.Start(new ProcessStartInfo("tidak-ada-program-ini") { UseShellExecute = false }); }
        catch (Win32Exception e) { how = $"{e.NativeErrorCode}|{e.Message.Contains("'tidak-ada-program-ini'")}"; }
        CheckStr("Process: no such program", how, "2|True");
        how = "";
        try { new Process().Start(); } catch (InvalidOperationException) { how = "no name"; }
        try { _ = new Process().Id; } catch (InvalidOperationException) { how += "|no process"; }
        CheckStr("Process: nothing to start", how, "no name|no process");

        ProcessAsyncChecks().GetAwaiter().GetResult();
        using Process me = Process.GetCurrentProcess();
        CheckStr("Process: this one", $"{me.Id == Environment.ProcessId}|{me.HasExited}|{me.ProcessName.Length > 0}", "True|False|True");
    }

    static async Task ProcessAsyncChecks()
    {
        using (Process p = Process.Start(Shell("echo satu", "echo satu")))
        {
            Task<string> text = p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            CheckStr("Process.WaitForExitAsync", $"{Flat(await text)}|{p.ExitCode}", "satu|0");
        }

        // one that does not end by itself
        ProcessStartInfo longer = s_windows ? new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") : new ProcessStartInfo("sleep", "60");
        longer.RedirectStandardOutput = true;
        long t0 = Environment.TickCount64;
        using (Process p = Process.Start(longer))
        {
            using var soon = new CancellationTokenSource(200);
            string how = "";
            try { await p.WaitForExitAsync(soon.Token); } catch (OperationCanceledException) { how = "cancelled"; }
            how += $"|{p.WaitForExit(20)}|{p.HasExited}";
            try { _ = p.ExitCode; } catch (InvalidOperationException) { how += "|no code yet"; }
            p.Kill(entireProcessTree: true);
            how += $"|{p.WaitForExit(20000)}|{p.HasExited}|{p.ExitCode != 0}|{Environment.TickCount64 - t0 < 30000}";
            p.Kill();
            CheckStr("Process.Kill", how, "cancelled|False|False|no code yet|True|True|True|True");
        }
    }
}
