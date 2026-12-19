using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Conformance;

// Milestone 8.7: BCL gaps an embedder (Buitenzorg OS) met in application code
// and had to code around: missing overloads, System.IO streams, and a static
// counter that printed as an empty string until something assigned it.
static partial class Program
{
    static int neverAssignedCount;
    static double neverAssignedRatio;
    static long neverAssignedTotal;

    sealed class AccessorBox
    {
        public int Size { get; set; }
        public AccessorSpot Spot;
    }

    struct AccessorSpot
    {
        public int X { get; set; }
    }

    static void BclGapChecks()
    {
        long octal = 146;
        CheckStr("Convert.ToString with a base, every width",
            Convert.ToString(octal, 8) + " " + Convert.ToString(146, 8) + " " + Convert.ToString(-1, 16) + " "
            + Convert.ToString((short)-2, 16) + " " + Convert.ToString((byte)200, 2) + " " + Convert.ToString(-5L, 10),
            "222 222 ffffffff fffe 11001000 -5");
        CheckStr("an unassigned static int interpolates as 0", $"{neverAssignedCount}", "0");
        CheckStr("so do a double and a long", $"{neverAssignedRatio}|{neverAssignedTotal}", "0|0");

        CheckStr("string.Split(string)", string.Join("|", "a--b--c".Split("--")), "a|b|c");
        CheckStr("string.Split(string, options)", string.Join("|", "a,,b".Split(",", StringSplitOptions.RemoveEmptyEntries)), "a|b");
        // two chars bind to Split(params ReadOnlySpan<char>) on .NET 9+: a span window, not an array
        CheckStr("string.Split(params ReadOnlySpan<char>)", string.Join("|", "1,2 3,,4".Split(',', ' ')), "1|2|3||4");
        CheckStr("string.Split(char, char, char)", string.Join("|", "a;b,c d".Split(';', ',', ' ')), "a|b|c|d");
        // reflection a markup loader uses: a delegate's Invoke, an inherited method, a
        // thrown user exception's message
        var invoke = typeof(Action<string>).GetMethod("Invoke");
        Check("delegate Type.GetMethod(\"Invoke\")", invoke != null && invoke.GetParameters().Length == 1 && invoke.GetParameters()[0].ParameterType == typeof(string));
        Check("Type.GetMethod finds an inherited public method", typeof(GapDerived).GetMethod("BaseHello") != null);
        string thrown = "";
        try { throw new GapException("pesan"); } catch (Exception e) { thrown = e.Message; }
        CheckStr("user exception message through base(message)", thrown, "gap: pesan");
        var evens = new List<int> { 1, 2, 3, 4, 5, 6 };
        CheckStr("List.RemoveAll", evens.RemoveAll(x => x % 2 == 0) + ":" + string.Join(",", evens), "3:1,3,5");
        CheckStr("ToString(\"X\") / (\"x4\") / (\"X2\")", 255.ToString("X") + 255.ToString("x4") + ((byte)10).ToString("X2"), "FF00ff0A");
        CheckStr("ToString(\"0.00\")", 3.14159.ToString("0.00"), "3.14");
        CheckStr("ToString(\"F1\") / (\"F2\") on float", 2.75.ToString("F1") + "|" + 1.5f.ToString("F2"), "2.8|1.50");
        CheckStr("ToString(\"N0\") / (\"D5\") / (\"#,##0.0\")", 1234567.ToString("N0") + "|" + 42.ToString("D5") + "|" + 12345.67.ToString("#,##0.0"), "1,234,567|00042|12,345.7");
        CheckStr("a format in an interpolation hole", $"{2.75:F1}/{171:X2}", "2.8/AB");
        var original = new[] { 1, 2, 3 };
        var copy = (int[])original.Clone();
        copy[0] = 9;
        CheckStr("Array.Clone copies", original[0] + "," + copy[0], "1,9");

        // Array.Copy of one storage kind copies only the range (a slice), and
        // overlapping ranges of one array behave as memmove.
        var big = new byte[1 << 20];
        big[500_000] = 7; big[500_001] = 8;
        var few = new byte[4];
        Array.Copy(big, 500_000, few, 1, 2);
        CheckStr("Array.Copy of 2 bytes out of 1 MB", string.Join(",", few), "0,7,8,0");
        var run = new[] { 1, 2, 3, 4, 5, 6 };
        Array.Copy(run, 0, run, 2, 4);
        CheckStr("Array.Copy overlapping forwards", string.Join(",", run), "1,2,1,2,3,4");
        run = new[] { 1, 2, 3, 4, 5, 6 };
        Array.Copy(run, 2, run, 0, 4);
        CheckStr("Array.Copy overlapping backwards", string.Join(",", run), "3,4,5,6,5,6");
        var names = new[] { "a", "b", "c" };
        var named = new string[3];
        Array.Copy(names, named, 3);
        CheckStr("Array.Copy of references", string.Join(",", named), "a,b,c");
        var points = new[] { (1, 2), (3, 4) };
        var moved = new (int, int)[2];
        Array.Copy(points, moved, 2);
        moved[0].Item1 = 9;
        CheckStr("Array.Copy of structs copies the values", points[0].Item1 + "," + moved[0].Item1 + "," + moved[1].Item2, "1,9,4");
        var widened = new long[2];
        Array.Copy(new[] { 5, 6 }, widened, 2);
        CheckStr("Array.Copy int[] to long[] widens", string.Join(",", widened), "5,6");
        bool shortSource = false, shortDest = false;
        try { Array.Copy(new int[2], 1, new int[4], 0, 2); } catch (ArgumentException) { shortSource = true; }
        try { Array.Copy(new int[4], 0, new int[2], 1, 2); } catch (ArgumentException) { shortDest = true; }
        Check("Array.Copy past either end throws ArgumentException", shortSource && shortDest);

        // One-field accessors (the interpreter runs `ldarg.0; ldfld; ret` and
        // `ldarg.0; ldarg.1; stfld; ret` without a frame): through a class,
        // a struct local, an array element and a field, and a null receiver.
        var box = new AccessorBox { Size = 3 };
        box.Size = box.Size + 4;
        CheckEq("auto-property get/set on a class", box.Size, 7);
        var spot = new AccessorSpot();
        spot.X = 5;
        spot.X = spot.X * 2;
        CheckEq("auto-property get/set on a struct local", spot.X, 10);
        var spots = new AccessorSpot[2];
        spots[1].X = 6;
        CheckEq("setter on a struct array element", spots[1].X + spots[0].X, 6);
        box.Spot.X = 9; // a field of a class: the struct is changed in place
        CheckEq("setter on a struct field of a class", box.Spot.X, 9);
        AccessorBox? none = null;
        bool threw = false;
        try { int n = none!.Size; Check("unreachable", n < 0); } catch (NullReferenceException) { threw = true; }
        CheckEq("a getter on null throws NullReferenceException", threw ? 1 : 0, 1);

        // System.IO.File / Directory over the host's file system.
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rustclr-conform-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        string f = System.IO.Path.Combine(dir, "a.txt");
        CheckEq("File.Exists before writing", System.IO.File.Exists(f) ? 1 : 0, 0);
        System.IO.File.WriteAllText(f, "satu\ndua");
        System.IO.File.AppendAllText(f, "\r\ntiga\n");
        CheckEq("File.Exists after writing", System.IO.File.Exists(f) ? 1 : 0, 1);
        CheckStr("ReadAllText after AppendAllText", System.IO.File.ReadAllText(f), "satu\ndua\r\ntiga\n");
        CheckStr("ReadAllLines splits at LF and CRLF", string.Join("|", System.IO.File.ReadAllLines(f)), "satu|dua|tiga");
        string g = System.IO.Path.Combine(dir, "b.txt");
        System.IO.File.WriteAllBytes(g, new byte[] { 0xEF, 0xBB, 0xBF, 0x41, 0x42 });
        CheckEq("ReadAllBytes keeps every byte", System.IO.File.ReadAllBytes(g).Length, 5);
        CheckStr("ReadAllText drops a byte-order mark", System.IO.File.ReadAllText(g), "AB");
        System.IO.File.Copy(f, System.IO.Path.Combine(dir, "c.txt"));
        System.IO.File.Move(System.IO.Path.Combine(dir, "c.txt"), System.IO.Path.Combine(dir, "d.txt"));
        var listed = System.IO.Directory.GetFiles(dir);
        Array.Sort(listed, string.CompareOrdinal);
        var listedNames = new string[listed.Length];
        // lower-cased: a FAT volume may report an 8.3-shaped name in upper case
        for (int k = 0; k < listed.Length; k++) listedNames[k] = System.IO.Path.GetFileName(listed[k]).ToLowerInvariant();
        CheckStr("Copy + Move + GetFiles", string.Join(",", listedNames), "a.txt,b.txt,d.txt");
        bool missing = false;
        try { System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "nope.txt")); } catch (System.IO.FileNotFoundException) { missing = true; }
        CheckEq("a missing file throws FileNotFoundException", missing ? 1 : 0, 1);
        bool asIo = false;
        try { System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir, "nope.bin")); } catch (System.IO.IOException) { asIo = true; }
        CheckEq("... which is an IOException", asIo ? 1 : 0, 1);
        System.IO.File.Delete(System.IO.Path.Combine(dir, "nope.txt")); // not an error
        foreach (var n in listed) System.IO.File.Delete(n);
        System.IO.Directory.Delete(dir);
        CheckEq("Directory.Delete of the emptied folder", System.IO.Directory.Exists(dir) ? 1 : 0, 0);
        string baseDir = AppContext.BaseDirectory;
        CheckEq("AppContext.BaseDirectory ends with a separator", baseDir.EndsWith('/') || baseDir.EndsWith('\\') ? 1 : 0, 1);
        CheckEq("Path.DirectorySeparatorChar is a separator", System.IO.Path.DirectorySeparatorChar == '/' || System.IO.Path.DirectorySeparatorChar == '\\' ? 1 : 0, 1);

        CheckStr("StringBuilder.Append(string, int, int)", new StringBuilder().Append("hello world", 6, 5).ToString(), "world");
        CheckStr("StringBuilder.Append(char[], int, int)", new StringBuilder().Append(new[] { 'a', 'b', 'c', 'd' }, 1, 2).ToString(), "bc");
        CheckEq("string.CompareOrdinal(a, i, b, j, n)", string.CompareOrdinal("xabc", 1, "abc", 0, 3), 0);
        Check("string.CompareOrdinal orders by code unit", string.CompareOrdinal("abc", "abd") < 0 && string.CompareOrdinal("b", "a") > 0);
        var grid = new char[2, 3];
        grid[1, 2] = '#';
        int marks = 0, cells = 0;
        foreach (char ch in grid) { cells++; if (ch == '#') marks++; }
        Check("foreach over a 2-D array (GetLowerBound / GetUpperBound)", cells == 6 && marks == 1 && grid.GetUpperBound(0) == 1 && grid.GetUpperBound(1) == 2 && grid.GetLowerBound(1) == 0);
        CheckEq("Array.IndexOf(array, value, start, count)", Array.IndexOf(new byte[] { 1, 2, 3, 2, 1 }, (byte)2, 2, 3), 3);
        CheckEq("Array.IndexOf(array, value, start)", Array.IndexOf(new byte[] { 1, 2, 3, 2, 1 }, (byte)2, 2), 3);
        CheckEq("Array.LastIndexOf(array, value)", Array.LastIndexOf(new[] { 1, 2, 3, 2, 1 }, 2), 3);
        CheckEq("Array.LastIndexOf(array, value, start)", Array.LastIndexOf(new[] { 1, 2, 3, 2, 1 }, 2, 2), 1);

        CheckStr("Convert.ToHexString", Convert.ToHexString(new byte[] { 0xAB, 1 }), "AB01");
        CheckStr("Convert.ToHexStringLower", Convert.ToHexStringLower(new byte[] { 0xAB, 1 }), "ab01");
        CheckStr("Convert.FromHexString", string.Join(",", Convert.FromHexString("0aFF")), "10,255");
        var blockDst = new byte[3];
        Buffer.BlockCopy(new byte[] { 1, 2, 3 }, 0, blockDst, 1, 2);
        CheckStr("Buffer.BlockCopy between byte arrays", string.Join(",", blockDst), "0,1,2");
        var words = new short[2];
        Buffer.BlockCopy(new int[] { 0x00020001 }, 0, words, 0, 4);
        CheckStr("Buffer.BlockCopy across element widths", words[0] + "," + words[1], "1,2");
        CheckEq("Buffer.ByteLength", Buffer.ByteLength(new long[3]), 24);

        CheckStr("Path.GetFileNameWithoutExtension", Path.GetFileNameWithoutExtension("/disk/MUSIK/LAGU1.WAV"), "LAGU1");
        CheckStr("Distinct keeps first occurrences in order", string.Join(",", new[] { 3, 1, 3, 2, 1 }.Distinct()), "3,1,2");

        StreamChecks();
    }

    static void StreamChecks()
    {
        var m = new MemoryStream();
        m.Write(new byte[] { 1, 2, 3 }, 0, 3);
        m.WriteByte(4);
        CheckStr("MemoryStream grows as it is written", m.Length + ":" + string.Join(",", m.ToArray()), "4:1,2,3,4");
        m.Position = 1;
        var two = new byte[2];
        CheckStr("and reads from its position", m.Read(two, 0, 2) + ":" + two[0] + two[1] + ":" + m.ReadByte() + ":" + m.ReadByte(), "2:23:4:-1");
        m.Seek(-1, SeekOrigin.End);
        m.WriteByte(9);
        m.SetLength(6);
        CheckStr("Seek, overwrite and SetLength", string.Join(",", m.ToArray()), "1,2,3,9,0,0");
        var fixedStream = new MemoryStream(new byte[2]);
        Check("a MemoryStream over an array does not grow", Throws<NotSupportedException>(() => fixedStream.Write(new byte[3], 0, 3)));
        var readOnly = new MemoryStream(new byte[2], false);
        Check("nor write when made read-only", !readOnly.CanWrite && Throws<NotSupportedException>(() => readOnly.WriteByte(1)));

        var data = new MemoryStream();
        using (var w = new BinaryWriter(data, Encoding.UTF8, true))
        {
            w.Write(0x01020304);
            w.Write((short)-2);
            w.Write(true);
            w.Write(1.5);
            w.Write(2.25f);
            w.Write(long.MinValue);
            w.Write("héllo");
            w.Write('€');
            w.Write7BitEncodedInt(300);
        }
        CheckStr("BinaryWriter is little-endian", string.Join(",", data.ToArray().Take(7)), "4,3,2,1,254,255,1");
        data.Position = 0;
        using (var r = new BinaryReader(data))
        {
            CheckEq("BinaryReader.ReadInt32", r.ReadInt32(), 0x01020304);
            CheckEq("BinaryReader.ReadInt16", r.ReadInt16(), (short)-2);
            Check("BinaryReader.ReadBoolean", r.ReadBoolean());
            Check("BinaryReader.ReadDouble / ReadSingle", r.ReadDouble() == 1.5 && r.ReadSingle() == 2.25f);
            Check("BinaryReader.ReadInt64", r.ReadInt64() == long.MinValue);
            CheckStr("BinaryReader.ReadString (UTF-8, length-prefixed)", r.ReadString(), "héllo");
            CheckEq("BinaryReader.ReadChar of a three-byte character", r.ReadChar(), '€');
            CheckEq("Read7BitEncodedInt", r.Read7BitEncodedInt(), 300);
            Check("reading past the end throws EndOfStreamException", Throws<EndOfStreamException>(() => r.ReadByte()));
        }

        var text = new MemoryStream();
        using (var sw = new StreamWriter(text, leaveOpen: true))
        {
            sw.WriteLine("first");
            sw.Write("second {0}", 2);
        }
        text.Position = 0;
        using (var sr = new StreamReader(text))
        {
            CheckStr("StreamReader.ReadLine", sr.ReadLine(), "first");
            CheckStr("StreamReader.ReadToEnd", sr.ReadToEnd(), "second 2");
            Check("and then EndOfStream", sr.EndOfStream);
        }

        var lines = new StringReader("a\r\nb\nc");
        CheckStr("StringReader splits \\r\\n and \\n", lines.ReadLine() + lines.ReadLine() + lines.ReadLine() + (lines.ReadLine() ?? "<null>"), "abc<null>");
        var sw2 = new StringWriter();
        sw2.Write(42);
        sw2.Write(' ');
        sw2.Write(true);
        CheckStr("StringWriter formats what it is given", sw2.ToString(), "42 True");

        var source = new MemoryStream(Encoding.ASCII.GetBytes("copy me"));
        var target = new MemoryStream();
        source.CopyTo(target);
        CheckStr("Stream.CopyTo", Encoding.ASCII.GetString(target.ToArray()), "copy me");
    }

    static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }
}

public class GapBase { public string BaseHello() => "hi"; }
public sealed class GapDerived : GapBase { }
public sealed class GapException : Exception { public GapException(string m) : base("gap: " + m) { } }
