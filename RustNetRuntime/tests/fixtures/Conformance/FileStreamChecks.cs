using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Conformance;

// FileStream: what is buffered and what is in the file, two streams on one
// file, places, lengths, modes and refusals.
static partial class Program
{
    static void FileStreamChecks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rclr-fs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string at = Path.Combine(dir, "a.bin");
        string Bytes(string path) => string.Join(",", File.ReadAllBytes(path));
        // the file as it is now, with the writer still open
        string Now(string path)
        {
            using var see = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var all = new byte[see.Length];
            see.ReadExactly(all, 0, all.Length);
            return all.Length > 20 ? all.Length + ":" + all.Sum(b => (long)b) : string.Join(",", all);
        }
        string Refused(Action what)
        {
            try { what(); return "done"; } catch (Exception e) { return e.GetType().Name; }
        }
        try
        {
            using (var one = new FileStream(at, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                one.Write(new byte[] { 1, 2, 3 }, 0, 3);
                one.WriteByte(4);
                string before = Now(at);
                one.Flush();
                string flushed = Now(at);
                using (var two = new FileStream(at, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    two.Seek(-1, SeekOrigin.End);
                    two.WriteByte(9);
                }
                CheckStr("FileStream: buffered until Flush, two streams on one file",
                    $"[{before}] [{flushed}] [{Now(at)}] {one.Position} {one.Length}", "[] [1,2,3,4] [1,2,3,9] 4 4");
                one.Position = 1;
                int a = one.ReadByte(), b = one.ReadByte();
                one.WriteByte(7);
                int end = one.ReadByte();
                one.Seek(-2, SeekOrigin.Current);
                one.Write(new byte[] { 5, 6, 8 });
                CheckStr("FileStream: reading and writing in turn", $"{a} {b} {end} {one.Position} {one.Length} [{Now(at)}]", "2 3 -1 5 5 [1,2,3,7]");
                one.SetLength(7);
                string longer = Now(at);
                one.SetLength(2);
                CheckStr("FileStream.SetLength", $"[{longer}] [{Now(at)}] {one.Position} {one.ReadByte()}", "[1,2,5,6,8,0,0] [1,2] 2 -1");
                one.Position = 4;
                CheckStr("FileStream: a gap is zeros", $"{one.Length} {one.Read(new byte[3], 0, 3)}", "2 0");
                one.WriteByte(1);
                CheckStr("FileStream.Length counts what is buffered", $"{one.Length} [{Now(at)}]", "5 [1,2]");
            }
            CheckStr("FileStream: Dispose writes", Bytes(at), "1,2,0,0,1");

            // more than the buffer, in pieces of every size
            string big = Path.Combine(dir, "b.bin");
            var model = new List<byte>();
            var dice = new Random(7);
            using (var s = new FileStream(big, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 64))
            {
                for (int n = 0; n < 400; n++)
                {
                    int place = dice.Next(model.Count + 1), size = dice.Next(n % 9 == 0 ? 200 : 30);
                    if (n % 3 != 0) place = (int)s.Position;
                    s.Position = place;
                    if (n % 4 == 3)
                    {
                        var got = new byte[size];
                        int read = s.Read(got, 0, size);
                        if (!got.Take(read).SequenceEqual(model.Skip(place).Take(size))) { Check("FileStream: reads and writes at random, round " + n, false); break; }
                        continue;
                    }
                    var piece = new byte[size];
                    dice.NextBytes(piece);
                    if (n % 2 == 0) s.Write(piece.AsSpan()); else s.Write(piece, 0, size);
                    while (model.Count < place + size) model.Add(0);
                    for (int k = 0; k < size; k++) model[place + k] = piece[k];
                }
                Check("FileStream: Length after them", s.Length == model.Count);
            }
            Check("FileStream: reads and writes at random", File.ReadAllBytes(big).SequenceEqual(model));

            // from one end to the other, a byte and a few at a time
            using (var s = new FileStream(big, FileMode.Create))
            {
                for (int n = 0; n < 60000; n++) s.WriteByte((byte)(n * 7));
                for (int n = 0; n < 9000; n++) s.Write(BitConverter.GetBytes(n), 0, 4);
                s.Position = 0;
                bool same = true;
                for (int n = 0; n < 60000; n++) same &= s.ReadByte() == (byte)(n * 7);
                var four = new byte[4];
                for (int n = 0; n < 9000; n++) { s.ReadExactly(four, 0, 4); same &= BitConverter.ToInt32(four, 0) == n; }
                Check("FileStream: a long file in small pieces", same && s.ReadByte() == -1 && s.Position == 96000);
            }
            using (var s = new FileStream(big + "2", FileMode.Create))
            {
                var piece = new byte[4096];
                long sum = 0;
                for (int n = 0; n < 60; n++) { Array.Fill(piece, (byte)(n + 1)); s.Write(piece, 0, n % 7 == 6 ? 100 : 4096); }
                long length = s.Length;
                s.Position = 0;
                int got;
                while ((got = s.Read(piece, 0, 1000)) > 0) for (int k = 0; k < got; k++) sum += piece[k];
                CheckStr("FileStream: many pieces of the buffer's size", $"{length} {sum} {new FileInfo(big + "2").Length}", "213792 6488688 213792");
            }
            using (var s = File.OpenRead(big))
            {
                int pieces = 0;
                while (s.Position < s.Length) { s.Seek(999, SeekOrigin.Current); pieces += s.ReadByte() >= 0 ? 1 : 0; }
                CheckStr("FileStream: Position up to Length", $"{pieces} {s.Position}", "96 96000");
            }

            using (var s = new FileStream(at, FileMode.Append))
            {
                s.WriteByte(3);
                CheckStr("FileMode.Append", $"{s.Position} {s.CanRead} {Refused(() => s.Seek(0, SeekOrigin.Begin))} {Refused(() => s.SetLength(1))} {Refused(() => s.ReadByte())}",
                    "6 False IOException IOException NotSupportedException");
            }
            string open;
            using (var s = File.OpenWrite(at)) { s.WriteByte(8); open = $"{s.Length} {s.CanRead} {s.CanWrite}"; }
            CheckStr("File.OpenWrite writes over", $"{open} {Bytes(at)}", "6 False True 8,2,0,0,1,3");
            using (var s = new FileStream(at, FileMode.Truncate)) CheckStr("FileMode.Truncate", $"{s.Length} {new FileInfo(at).Length}", "0 0");

            string none = Path.Combine(dir, "none.bin"), far = Path.Combine(dir, "no", "a.bin");
            CheckStr("FileStream: refusals", string.Join(" ",
                Refused(() => new FileStream(none, FileMode.Open)), Refused(() => new FileStream(none, FileMode.Truncate)), Refused(() => new FileStream(far, FileMode.Create)),
                Refused(() => new FileStream(at, FileMode.CreateNew)), Refused(() => new FileStream(dir, FileMode.Open)), Refused(() => new FileStream(at, FileMode.Create, FileAccess.Read)),
                Refused(() => new FileStream(at, FileMode.Append, FileAccess.ReadWrite)), Refused(() => new FileStream(at, FileMode.Open, FileAccess.Read, FileShare.Read, -1)), File.Exists(none)),
                "FileNotFoundException FileNotFoundException DirectoryNotFoundException IOException UnauthorizedAccessException ArgumentException ArgumentException ArgumentOutOfRangeException False");
            var closed = new FileStream(at, FileMode.Open);
            closed.Dispose();
            closed.Dispose();
            CheckStr("FileStream: closed", $"{closed.CanRead} {closed.CanWrite} {closed.CanSeek} {Refused(() => closed.ReadByte())} {Refused(() => _ = closed.Length)} {Refused(closed.Flush)} {closed.Name == Path.GetFullPath(at)}",
                "False False False ObjectDisposedException ObjectDisposedException ObjectDisposedException True");

            // the same path, another file
            string moved = Path.Combine(dir, "d.bin"), next = Path.Combine(dir, "e.bin");
            string All(string path) { using var s = File.OpenRead(path); var b = new byte[s.Length]; s.ReadExactly(b); return string.Join(",", b); }
            File.WriteAllBytes(moved, new byte[] { 1, 2 });
            File.WriteAllBytes(next, new byte[] { 3 });
            string first = All(moved);
            File.Delete(moved);
            File.Move(next, moved);
            string second = All(moved);
            File.WriteAllBytes(moved, new byte[] { 4, 5, 6 });
            CheckStr("FileStream: a path that names another file now", $"{first} {second} {All(moved)} {File.Exists(next)}", "1,2 3 4,5,6 False");

            string gone = Path.Combine(dir, "c.bin");
            using (var s = new FileStream(gone, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose)) { s.WriteByte(1); s.Flush(); }
            Check("FileOptions.DeleteOnClose", !File.Exists(gone));

            string text = Path.Combine(dir, "log.txt");
            using (var log = new StreamWriter(new FileStream(text, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true })
            using (var tail = new StreamReader(new FileStream(text, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                var seen = new List<string?>();
                for (int n = 0; n < 3; n++) { log.WriteLine("baris " + n); seen.Add(tail.ReadLine()); seen.Add(tail.ReadLine()); }
                CheckStr("a reader follows a writer", string.Join("|", seen.Select(l => l ?? "-")), "baris 0|-|baris 1|-|baris 2|-");
            }
            object asStream = new FileStream(text, FileMode.Open);
            ((IDisposable)asStream).Dispose();
            Check("a FileStream is no MemoryStream", asStream is Stream && asStream is not MemoryStream);
        }
        finally { Directory.Delete(dir, true); }
    }
}
