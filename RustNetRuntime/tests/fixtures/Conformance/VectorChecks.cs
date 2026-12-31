using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Conformance;

// System.Numerics.Vector as libraries use it, most of them without asking
// whether the processor has one. How many lanes there are is the machine's
// business, so every answer here is one that does not depend on it.
static partial class Program
{
    static float Similarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var dot = Vector<float>.Zero;
        var left = Vector<float>.Zero;
        var right = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            var x = new Vector<float>(a.Slice(i, Vector<float>.Count));
            var y = new Vector<float>(b.Slice(i, Vector<float>.Count));
            dot += x * y;
            left += x * x;
            right += y * y;
        }
        float d = Vector.Sum(dot), l = Vector.Dot(left, Vector<float>.One), r = Vector.Sum(right);
        for (; i < a.Length; i++) { d += a[i] * b[i]; l += a[i] * a[i]; r += b[i] * b[i]; }
        return d / (MathF.Sqrt(l) * MathF.Sqrt(r));
    }

    /// <summary>The operations of T, each lane against the same with plain numbers; what differs is named.</summary>
    static string Lanes<T>(Func<int, T> make) where T : INumber<T>
    {
        int n = Vector<T>.Count;
        T[] a = Enumerable.Range(0, n).Select(make).ToArray(), b = Enumerable.Range(0, n).Select(i => make(i + 2)).ToArray();
        Vector<T> x = new(a), y = new(b, 0);
        var wrong = new List<string>();
        void Same(string what, Vector<T> got, Func<T, T, T> plain)
        {
            for (int i = 0; i < n; i++) if (got[i] != plain(a[i], b[i])) { wrong.Add($"{what}[{i}]={got[i]}"); break; }
        }
        Same("+", x + y, (p, q) => unchecked(p + q));
        Same("-", x - y, (p, q) => unchecked(p - q));
        Same("*", x * y, (p, q) => unchecked(p * q));
        Same("/", x / y, (p, q) => p / q);
        Same("*3", x * make(3), (p, q) => unchecked(p * make(3)));
        Same("max", Vector.Max(x, y), T.Max);
        Same("min", Vector.Min(x, y), T.Min);
        Same("abs", Vector.Abs(x - y), (p, q) => T.CreateTruncating(unchecked(p - q)) is var d && d < T.Zero ? -d : d);
        Same("select", Vector.ConditionalSelect(Vector.LessThan(x, y), x, y), (p, q) => p < q ? p : q);
        Same("equals", Vector.ConditionalSelect(Vector.Equals(x, new Vector<T>(a[1])), Vector<T>.One, Vector<T>.Zero), (p, q) => p == a[1] ? T.One : T.Zero);
        Same("bits", Vector.Xor(x, ~y) & y | Vector.AndNot(y, y), (p, q) => (x ^ ~y & y | y & ~y) is var v ? (Vector.Xor(x, ~y) & y)[Array.IndexOf(a, p)] : p);
        T sum = T.Zero, dot = T.Zero;
        for (int i = 0; i < n; i++) { sum = unchecked(sum + a[i]); dot = unchecked(dot + a[i] * b[i]); }
        if (Vector.Sum(x) != sum) wrong.Add($"sum={Vector.Sum(x)}");
        if (Vector.Dot(x, y) != dot) wrong.Add($"dot={Vector.Dot(x, y)}");
        if (!Vector.LessThanAll(x, y) || Vector.GreaterThanAny(x, y) || !Vector.EqualsAll(x, x) || x == y || !x.Equals(new Vector<T>(a)) || x.GetHashCode() != new Vector<T>(a).GetHashCode()) wrong.Add("compared");
        var copy = new T[n + 1];
        x.CopyTo(copy, 1);
        if (!copy.AsSpan(1).SequenceEqual(a)) wrong.Add("copied");
        if (x.ToString() != "<" + string.Join(System.Globalization.NumberFormatInfo.CurrentInfo.NumberGroupSeparator + " ", a) + ">") wrong.Add(x.ToString());
        return wrong.Count == 0 ? "ok" : string.Join(" ", wrong);
    }

    static void VectorChecks()
    {
        float[] a = Enumerable.Range(0, 53).Select(i => i % 7 - 2.5f).ToArray(), b = Enumerable.Range(0, 53).Select(i => i % 5 * 0.5f).ToArray();
        CheckStr("Vector: how alike two arrays are", Similarity(a, b).ToString("F4", System.Globalization.CultureInfo.InvariantCulture), "0.1535");
        CheckStr("Vector<float>", Lanes(i => i * 1.5f + 1), "ok");
        CheckStr("Vector<double>", Lanes(i => i * 0.25 + 3), "ok");
        CheckStr("Vector<int>", Lanes(i => i * 7 + 1), "ok");
        CheckStr("Vector<uint>", Lanes(i => (uint)i * 9 + 1), "ok");
        CheckStr("Vector<long>", Lanes(i => i * 70_000_000_000L + 1), "ok");
        CheckStr("Vector<short>", Lanes(i => (short)(i * 5 + 1)), "ok");
        CheckStr("Vector<byte>", Lanes(i => (byte)(i + 1)), "ok");

        // Shifts, other widths, other types.
        var whole = new Vector<int>(-300);
        Vector.Widen(whole, out Vector<long> low, out Vector<long> high);
        CheckStr("Vector: shifted and widened", $"{(whole << 3)[0]}|{(whole >> 3)[1]}|{(whole >>> 28)[1]}|{low[0] + high[1]}|{Vector.Narrow(low, high) == whole}|{Vector.NarrowWithSaturation(whole, whole)[0]}|{Vector.Narrow(whole, whole)[1]}", "-2400|-38|15|-600|True|-300|-300");
        CheckStr("Vector: converted", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Vector.ConvertToSingle(whole)[0]}|{Vector.ConvertToInt32(new Vector<float>(-7.9f))[1]}|{Vector.Floor(new Vector<float>(-7.1f))[0]}|{Vector.SquareRoot(new Vector<double>(6.25))[1]}|{Vector.AsVectorInt32(new Vector<float>(1f))[0]:X}|{Vector.Sum(Vector.AsVectorByte(new Vector<int>(1))) == Vector<int>.Count}"), "-300|-7|-8|2.5|3F800000|True");

        // The same memory seen as vectors.
        int[] many = Enumerable.Range(1, 40).ToArray();
        int seen = 0;
        foreach (Vector<int> v in MemoryMarshal.Cast<int, Vector<int>>(many.AsSpan())) seen += Vector.Sum(v);
        for (int i = many.Length / Vector<int>.Count * Vector<int>.Count; i < many.Length; i++) seen += many[i];
        CheckStr("Vector: an array cast", seen.ToString(), "820");

        static string Refused(Action does)
        {
            try { does(); return "-"; }
            catch (Exception e) { return e.GetType().Name; }
        }
        CheckStr("Vector: what does not fit", string.Join("|",
            Refused(() => new Vector<int>(new int[1])), Refused(() => new Vector<int>(new int[1].AsSpan())), Refused(() => whole.CopyTo(new int[1])),
            Refused(() => _ = whole[Vector<int>.Count]), Refused(() => _ = Vector<char>.Count), Vector<char>.IsSupported, Vector<nint>.IsSupported),
            "ArgumentOutOfRangeException|ArgumentOutOfRangeException|ArgumentException|ArgumentOutOfRangeException|NotSupportedException|False|True");
    }

    /// <summary>Directory's members with EnumerationOptions.</summary>
    static void FolderOptionChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "rustclr-folders-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string deep = Path.Combine(root, "satu", "dua", "tiga");
            Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(root, "Petunjuk Kebun.md"), "0");
            File.WriteAllText(Path.Combine(root, "satu", "Petunjuk Kebun.md"), "1");
            File.WriteAllText(Path.Combine(root, "satu", "dua", "Petunjuk Kebun.md"), "2");
            File.WriteAllText(Path.Combine(deep, "Petunjuk Kebun.md"), "3");
            File.WriteAllText(Path.Combine(root, "tanpaakhiran"), "x");
            string Found(string pattern, EnumerationOptions o) => string.Concat(Directory.EnumerateFiles(root, pattern, o).Select(File.ReadAllText).Order());
            CheckStr("EnumerationOptions: how deep", string.Join("|", Found("petunjuk*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }),
                Found("Petunjuk Kebun.md", new EnumerationOptions { RecurseSubdirectories = true }),
                Found("Petunjuk*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 })), "0|0123|01");
            CheckStr("EnumerationOptions: names", string.Join("|", Found("petunjuk*", new EnumerationOptions { MatchCasing = MatchCasing.CaseSensitive }).Length,
                Found("*.*", new EnumerationOptions()), Found("*.*", new EnumerationOptions { MatchType = MatchType.Win32 })), "0|0|0x");
            CheckStr("EnumerationOptions: folders", string.Join("|", Directory.GetDirectories(root, "*", new EnumerationOptions { RecurseSubdirectories = true }).Length,
                new DirectoryInfo(root).GetFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 0 }).Length), "3|3");
        }
        finally { Directory.Delete(root, true); }
    }
}
