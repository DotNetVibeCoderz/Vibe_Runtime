using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

static partial class Program
{
    // Files in an encoding, by handle, moved; Stream.Begin/End; the state of a started task.
    static void FileTextChecks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rclr-ft-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "a.txt"), g = Path.Combine(dir, "b.txt");
            string Hex() => Convert.ToHexString(File.ReadAllBytes(f));
            string Codes(string s) => string.Join(" ", s.Select(c => ((int)c).ToString("x")));
            string Try(Func<object> a) { try { return a() + ""; } catch (Exception e) { return e.GetType().Name; } }
            const string Text = "h\u00e9\u20ac\ud83d\ude00\nb";
            string[] lines = { "satu", "d\u00fca", "" };
            string n = Convert.ToHexString(Encoding.ASCII.GetBytes(Environment.NewLine));

            File.WriteAllText(f, Text, Encoding.UTF8);
            string all = Hex() + " " + Codes(File.ReadAllText(f, Encoding.Latin1));
            File.WriteAllText(f, Text, Encoding.Unicode);
            all += "|" + Hex() + " " + (File.ReadAllText(f) == Text);
            File.AppendAllText(f, "\u00e9", Encoding.Unicode);
            all += " " + Hex()[^4..];
            File.WriteAllText(f, "a\u20ac", Encoding.BigEndianUnicode);
            all += "|" + Hex() + " " + Codes(File.ReadAllText(f));
            File.WriteAllText(f, "a\ud83d\ude00", Encoding.UTF32);
            all += "|" + Hex() + " " + Codes(File.ReadAllText(f));
            File.WriteAllText(f, Text, Encoding.Latin1);
            all += "|" + Hex() + " " + Codes(File.ReadAllText(f)) + "," + Codes(File.ReadAllText(f, Encoding.Latin1));
            File.WriteAllText(f, Text, Encoding.ASCII);
            all += "|" + Hex();
            CheckStr("File: text in an encoding", all,
                "EFBBBF68C3A9E282ACF09F98800A62 68 e9 20ac d83d de00 a 62|FFFE6800E900AC203DD800DE0A006200 True E900|FEFF006120AC 61 20ac"
                + "|FFFE00006100000000F60100 61 d83d de00|68E93F3F3F0A62 68 fffd 3f 3f 3f a 62,68 e9 3f 3f 3f a 62|683F3F3F3F0A62");

            File.WriteAllLines(f, lines, Encoding.Latin1);
            all = Hex() + " " + string.Join("|", File.ReadAllLines(f, Encoding.Latin1).Select(Codes));
            File.AppendAllLines(f, lines.Take(1), Encoding.Latin1);
            all += " " + File.ReadLines(f, Encoding.Latin1).Count();
            File.Delete(f);
            File.AppendAllLines(f, lines.Where(l => l.Length > 0), Encoding.Unicode);
            all += " " + Hex()[..8] + " " + string.Join("|", File.ReadAllLines(f));
            File.WriteAllLines(f, lines);
            all += " " + Hex();
            CheckStr("File: lines in an encoding", all, $"73617475{n}64FC61{n}{n} 73 61 74 75|64 fc 61| 4 FFFE7300 satu|d\u00fca 73617475{n}64C3BC61{n}{n}");

            File.WriteAllTextAsync(f, "z\u00e9", Encoding.Latin1).Wait();
            all = Hex() + " " + File.ReadAllTextAsync(f, Encoding.Latin1).Result;
            File.AppendAllTextAsync(f, "\u00e9", Encoding.Latin1).Wait();
            File.WriteAllLinesAsync(g, lines, Encoding.Unicode).Wait();
            all += " " + Hex() + " " + string.Join("|", File.ReadAllLinesAsync(g, Encoding.Unicode).Result);
            CheckStr("File: the Async members in an encoding", all, "7AE9 z\u00e9 7AE9E9 satu|d\u00fca|");

            File.WriteAllText(f, "a\rb\r\nc\n\nd");
            var lazy = File.ReadLines(f);
            string walked = "";
            foreach (string line in lazy) { walked += line; if (line == "b") break; }
            foreach (string line in lazy) walked += line + ".";
            CheckStr("File: where lines end, and lines one at a time", $"{string.Join("|", File.ReadAllLines(f))} {walked} {Try(() => File.ReadLines(f + "x"))}", "a|b|c||d aba.b.c..d. FileNotFoundException");
            CheckStr("File: text no encoding has bytes for", $"{Try(() => { File.WriteAllText(f, "a\ud83d"); return Hex(); })} {Try(() => { File.WriteAllText(f, "a", null!); return "?"; })} {Convert.ToHexString(Encoding.UTF8.GetBytes("\ud83da"))}", "EncoderFallbackException ArgumentNullException EFBFBD61");

            File.WriteAllText(f, "satu");
            File.Delete(g);
            File.Move(f, g);
            all = $"{File.Exists(f)} {File.ReadAllText(g)} {Try(() => { File.Move(f, g); return "?"; })}";
            File.WriteAllText(f, "dua");
            all += $" {Try(() => { File.Move(f, g); return "?"; })} {File.ReadAllText(g)}";
            File.Move(f, g, true);
            File.Move(g, g);
            all += $" {File.ReadAllText(g)} {Try(() => { File.Move(g, Path.Combine(dir, "tidak", "b.txt")); return "?"; })} {File.Exists(g)}";
            CheckStr("File.Move", all, "False satu FileNotFoundException IOException satu dua DirectoryNotFoundException True");

            using (var h = File.OpenHandle(f, FileMode.Create, FileAccess.ReadWrite))
            {
                var b = new byte[6];
                RandomAccess.Write(h, new byte[] { 1, 2, 3, 4 }, 2);
                int read = RandomAccess.Read(h, b, 1);
                RandomAccess.SetLength(h, 4);
                RandomAccess.WriteAsync(h, new byte[] { 9 }, 0).AsTask().Wait();
                var pieces = new Memory<byte>[] { new byte[3], new byte[3] };
                long total = RandomAccess.Read(h, pieces, 0);
                all = $"{read} {string.Join(",", b)} {RandomAccess.GetLength(h)} {total} {string.Join(",", pieces[0].ToArray())} {string.Join(",", pieces[1].ToArray())} {h.IsInvalid} {h.IsClosed}";
            }
            using (var s = new FileStream(f, FileMode.Create))
            {
                s.Write(new byte[] { 5, 6, 7 });
                var b = new byte[4];
                all += $" {RandomAccess.Read(s.SafeFileHandle, b, 1)} {string.Join(",", b)} {s.Position}";
            }
            CheckStr("RandomAccess", all + " " + Try(() => { using var h = File.OpenHandle(f); RandomAccess.Write(h, new byte[1], 0); return "?"; }), "5 0,1,2,3,4,0 4 4 9,0,1 2,0,0 False False 2 6,7,0,0 3 UnauthorizedAccessException");

            File.WriteAllText(f, "x");
            File.AppendAllBytes(f, new byte[] { 65 });
            File.AppendAllBytes(f, (ReadOnlySpan<byte>)new byte[] { 66 });
            File.AppendAllText(f, "cd".AsSpan());
            File.WriteAllText(g, "lama".AsSpan());
            new FileInfo(f).Replace(g, f + ".k");
            CheckStr("File: spans, bytes at the end, Replace", $"{File.ReadAllText(g)} {File.ReadAllText(f + ".k")} {File.Exists(f)}", "xABcd lama False");
        }
        finally { Directory.Delete(dir, true); }

        var memory = new MemoryStream(new byte[] { 1, 2, 3 });
        var room = new byte[4];
        string told = "";
        using var over = new ManualResetEventSlim();
        IAsyncResult asked = memory.BeginRead(room, 1, 3, r => { told += r.AsyncState; over.Set(); }, "saya");
        int got = memory.EndRead(asked);
        over.Wait();
        Task started = Task.Factory.StartNew(s => { }, 42, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        started.Wait();
        CheckStr("Stream.BeginRead and a task's state", $"{got} {string.Join(",", room)} {told} {asked.AsyncState} {started.AsyncState} {started.CreationOptions} {Task.Factory.StartNew(() => 1).AsyncState == null}", "3 0,1,2,3 saya saya 42 LongRunning True");
    }
}
