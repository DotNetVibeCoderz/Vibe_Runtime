using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

// File's Async members and the ones that work by line: the task has the
// result, a missing file faults it, a cancelled token cancels it.
static partial class Program
{
    static void FileAsyncChecks() => FileAsyncRun().GetAwaiter().GetResult();

    static async Task FileAsyncRun()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rclr-fa-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string at = Path.Combine(dir, "a.txt");
        try
        {
            await File.WriteAllTextAsync(at, "satu\n");
            await File.AppendAllTextAsync(at, "dua\n", Encoding.UTF8);
            await File.AppendAllTextAsync(at, "tiga\n", CancellationToken.None);
            CheckStr("File.WriteAllTextAsync / AppendAllTextAsync / ReadAllTextAsync",
                $"{(await File.ReadAllTextAsync(at)).Replace("\n", "|")}{(await File.ReadAllTextAsync(at, Encoding.UTF8)).Length}", "satu|dua|tiga|14");
            byte[] bytes = await File.ReadAllBytesAsync(at);
            await File.WriteAllBytesAsync(at, bytes.Reverse().ToArray());
            CheckStr("File.ReadAllBytesAsync / WriteAllBytesAsync", $"{bytes.Length}|{(await File.ReadAllBytesAsync(at, CancellationToken.None))[1]}", "14|97");

            await File.WriteAllLinesAsync(at, new[] { "a", "b" });
            await File.AppendAllLinesAsync(at, new List<string> { "c", "" });
            File.AppendAllLines(at, Enumerable.Range(1, 2).Select(n => "n" + n));
            string[] lines = await File.ReadAllLinesAsync(at);
            var seen = new List<string>();
            await foreach (string line in File.ReadLinesAsync(at)) seen.Add(line);
            CheckStr("lines written, appended and read", $"{string.Join(",", lines)}|{lines.SequenceEqual(seen)}|{File.ReadLines(at).Count()}", "a,b,c,,n1,n2|True|6");
            File.WriteAllLines(at, new List<string> { "x", "y" });
            CheckStr("File.WriteAllLines(IEnumerable)", string.Join(",", File.ReadAllLines(at)), "x,y");

            string raw = Path.Combine(dir, "b.bin");
            File.AppendAllBytes(raw, new byte[] { 1, 2 });
            await File.AppendAllBytesAsync(raw, new byte[] { 3 });
            CheckStr("File.AppendAllBytes(Async)", string.Join(",", File.ReadAllBytes(raw)), "1,2,3");

            string how = "";
            Task<string> missing = File.ReadAllTextAsync(Path.Combine(dir, "none.txt"));
            try { await missing; } catch (FileNotFoundException) { how = "FileNotFound"; }
            var gone = new CancellationTokenSource();
            gone.Cancel();
            Task cancelled = File.WriteAllTextAsync(at, "never", gone.Token);
            string cancel = "";
            try { await cancelled; } catch (OperationCanceledException) { cancel = "cancelled"; }
            string nothing = "";
            try { _ = File.ReadAllBytesAsync(null!); } catch (ArgumentNullException) { nothing = "null refused"; }
            CheckStr("File.*Async: missing, cancelled, null", $"{how}|{missing.IsFaulted}|{cancel}|{cancelled.IsCanceled}|{File.ReadAllLines(at).Length}|{nothing}",
                "FileNotFound|True|cancelled|True|2|null refused");

            // many at once, each with its own content
            var writes = Enumerable.Range(0, 8).Select(i => File.WriteAllTextAsync(Path.Combine(dir, i + ".txt"), new string((char)('a' + i), 1000 + i))).ToArray();
            await Task.WhenAll(writes);
            string[] back = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => File.ReadAllTextAsync(Path.Combine(dir, i + ".txt"))));
            CheckStr("eight files written and read at once", string.Join(",", back.Select((t, i) => t.Length - 1000 == i && t.All(c => c == 'a' + i))), "True,True,True,True,True,True,True,True");
        }
        finally { Directory.Delete(dir, true); }
    }
}
