using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Conformance;

// Searches in spans over arrays of every kind, strings, stackalloc memory and
// memory seen as something else, against the plain loop.
static partial class Program
{
    enum Warna : short { Merah = -1, Hijau = 300, Biru = 7 }

    static void SpanSearchChecks()
    {
        static string Same<T>(ReadOnlySpan<T> all, T one, T two, ReadOnlySpan<T> run) where T : IEquatable<T>
        {
            int a = -1, b = -1, c = -1, d = -1, e = -1, f = -1;
            for (int n = 0; n < all.Length; n++)
            {
                bool hit = all[n].Equals(one) || all[n].Equals(two);
                if (hit && a < 0) a = n;
                if (hit) b = n;
                if (!hit && c < 0) c = n;
                if (!hit) d = n;
                bool here = n + run.Length <= all.Length;
                for (int k = 0; here && k < run.Length; k++) here = all[n + k].Equals(run[k]);
                if (here && e < 0) e = n;
                if (here) f = n;
            }
            T[] set = { one, two };
            string bad = "";
            void Want(string what, int got, int want) { if (got != want) bad += $" {what}={got}/{want}"; }
            Want("IndexOfAny2", all.IndexOfAny(one, two), a);
            Want("IndexOfAny", all.IndexOfAny(set), a);
            Want("LastIndexOfAny", all.LastIndexOfAny(one, two), b);
            Want("IndexOfAnyExcept", all.IndexOfAnyExcept(one, two), c);
            Want("LastIndexOfAnyExcept", all.LastIndexOfAnyExcept(set), d);
            Want("ContainsAny", all.ContainsAny(one, two) ? 1 : 0, a >= 0 ? 1 : 0);
            Want("IndexOf", all.IndexOf(run), e);
            Want("LastIndexOf", all.LastIndexOf(run), f);
            Want("StartsWith", all.StartsWith(run) ? 1 : 0, e == 0 ? 1 : 0);
            Want("EndsWith", all.EndsWith(run) ? 1 : 0, f == all.Length - run.Length ? 1 : 0);
            Want("SequenceEqual", all.Slice(Math.Max(e, 0), e < 0 ? 0 : run.Length).SequenceEqual(run) ? 1 : 0, e >= 0 ? 1 : 0);
            return bad;
        }

        string text = "satu dua\r\ntiga, empat\r\nlima";
        char[] chars = ("xx" + text + "yy").ToCharArray();
        CheckStr("span search: char[]", Same<char>(chars.AsSpan(2, text.Length), '\r', ',', "\r\n"), "");
        CheckStr("span search: string", Same(text.AsSpan(), 'g', 'z', "ti".AsSpan()) + Same(text.AsSpan(5), 'l', '\u20ac', "\nlima".AsSpan()), "");
        CheckStr("span search: byte[]", Same<byte>(new byte[] { 1, 200, 3, 200, 3, 9 }.AsSpan(1), 3, 9, new byte[] { 200, 3 }), "");
        CheckStr("span search: sbyte, short, ushort", Same<sbyte>(new sbyte[] { 1, -2, 3, -2 }, -2, 5, new sbyte[] { 3, -2 }) + Same<short>(new short[] { -300, 2, 300 }, 300, 2, new short[] { 2, 300 })
            + Same<ushort>(new ushort[] { 65535, 2, 65535 }, 65535, 0, new ushort[] { 65535, 2 }), "");
        CheckStr("span search: int, uint, long", Same<int>(new[] { 5, -1, 70000, -1 }, -1, 9, new[] { 70000, -1 }) + Same<uint>(new[] { 5u, uint.MaxValue, 7u }, uint.MaxValue, 9u, new[] { 7u })
            + Same<long>(new[] { 5L, long.MinValue, 7L }, long.MinValue, 7L, new[] { 5L, long.MinValue }), "");
        CheckStr("span search: string[]", Same<string>(new[] { "a", "bb", "ccc" }, "bb", "x", new[] { "bb", "ccc" }) + Array.IndexOf(new[] { "a", "bb" }, "halo") + new[] { "a", "bb" }.AsSpan().IndexOf("bb") + new[] { "a" }.AsSpan().IndexOf("panjang"), "-11-1");
        double[] reals = { 0.0, double.NaN, 1.5 };
        CheckStr("span search: double", $"{reals.AsSpan().IndexOfAny(double.NaN, 9)} {reals.AsSpan().IndexOf(new[] { -0.0 })} {reals.AsSpan().SequenceEqual(new[] { -0.0, double.NaN, 1.5 })}", "1 0 True");
        var seenReals = new System.Collections.Generic.HashSet<double> { double.NaN, 0.0 };
        CheckStr("NaN equals NaN where Equals is asked", $"{seenReals.Contains(double.NaN)} {seenReals.Contains(-0.0)} {Array.IndexOf(reals, double.NaN)} {reals.Contains(double.NaN)} {double.NaN.Equals(double.NaN)} {Equals(double.NaN, float.NaN)} {(1, double.NaN).Equals((1, double.NaN))} {new System.Collections.Generic.List<float> { float.NaN }.IndexOf(float.NaN)} {reals[1] == reals[1]}", "True True 1 True True False True 0 False");
        object whole = 1, letter = 'a';
        var mixed = new System.Collections.Generic.HashSet<object> { 1, 1L, 1.0, 1f, (byte)1, 'a', 97, Warna.Biru, 7, DayOfWeek.Monday };
        CheckStr("boxes of different types are not equal", $"{whole.Equals(1L)} {whole.Equals(1)} {Equals(1, 1L)} {Equals(1.0, 1f)} {Equals(1.5, 1.5)} {letter.Equals(97)} {letter.Equals('a')} {Equals((byte)1, 1)} {Equals(Warna.Biru, (short)7)} {Equals(Warna.Biru, Warna.Biru)} {Equals(DayOfWeek.Monday, 1)} {mixed.Count} {new object[] { 1, 2 }.Contains(2L)} {new object[] { 1, 2 }.Contains(2)} {Equals(1u, 1)} {Equals(1ul, 1L)} {Equals(true, 1)}",
            "False True False False True False True False False True False 10 False True False False False");
        Span<byte> stack = stackalloc byte[6];
        for (int n = 0; n < 6; n++) stack[n] = (byte)(n * 50);
        Span<char> letters = stackalloc char[3];
        "abc".AsSpan().CopyTo(letters);
        ReadOnlySpan<short> seen = MemoryMarshal.Cast<byte, short>(stack);
        CheckStr("span search: stackalloc and Cast", Same<byte>(stack, 100, 250, stack.Slice(2, 2)) + Same<char>(letters, 'b', 'z', "bc") + Same(seen, seen[1], (short)1, seen.Slice(1, 2)), "");
        Warna[] warna = { Warna.Biru, Warna.Hijau, Warna.Merah };
        CheckStr("span search: enum", $"{warna.AsSpan().SequenceEqual(new[] { Warna.Biru, Warna.Hijau, Warna.Merah })} {warna.Contains(Warna.Merah)} {warna.AsSpan().IndexOf(Warna.Hijau)} {warna.AsSpan().StartsWith(new[] { Warna.Merah })}", "True True 1 False");
        string face = "\ud83d\ude00";
        char[] halves = ("ab" + face + "cd").ToCharArray();
        var sb = new System.Text.StringBuilder();
        sb.Append(halves, 0, 3).Append(halves, 3, 3).Append(face[0]).Append(face[1]).Append(face, 0, 1).Append(face, 1, 1).Append(face[0], 1).Append(new[] { face[1] });
        CheckStr("characters in halves", $"{sb.ToString() == "ab" + face + "cd" + face + face + face} {new string(halves, 2, 2) == face} {new string(halves, 3, 1)[0] == face[1]}", "True True True");
        var one = new System.Text.StringBuilder().AppendLine(face[..1]).Append(face, 0, 1).ToString();
        CheckStr("half a character stays one", $"{one[0] == face[0]} {one[^1] == face[0]} {new System.Text.StringBuilder().Append(face[..1]).Append(face[1..]).ToString() == face}", "True True True");
        static string Name(Action what) { try { what(); return "done"; } catch (ArgumentException e) { return e.GetType().Name[8..^9] + ":" + e.ParamName; } }
        CheckStr("string and StringBuilder: ranges of a char[]", string.Join(" ", Name(() => _ = new string(halves, -1, 1)), Name(() => _ = new string(halves, 1, -1)), Name(() => _ = new string(halves, 5, 3)),
            Name(() => _ = new string((char[])null!, 0, 0)), Name(() => sb.Append(halves, 5, 3)), Name(() => sb.Append(halves, -1, 3)), Name(() => sb.Append('a', -1)), Name(() => sb.Append((char[])null!, 0, 0)), Name(() => sb.Append((char[])null!, 0, 1))), "OutOfRange:startIndex OutOfRange:length OutOfRange:startIndex Null:value OutOfRange:charCount OutOfRange:startIndex OutOfRange:repeatCount done Null:value");
        string smile = Path.Combine(Path.GetTempPath(), "rclr-half-" + Guid.NewGuid().ToString("N") + ".txt");
        string line = new string('x', 1021) + string.Concat(Enumerable.Repeat(face, 900));
        File.WriteAllText(smile, line + "\n" + line);
        using (var r = new StreamReader(smile)) Check("ReadLine: characters across the buffer's end", r.ReadLine() == line && r.ReadToEnd() == line);
        File.Delete(smile);
        CheckStr("span search: empty", $"{"".AsSpan().IndexOfAny('a', 'b')} {text.AsSpan().IndexOf("")} {text.AsSpan().EndsWith("")} {"ab".AsSpan().StartsWith("abc")} {default(ReadOnlySpan<char>).SequenceEqual("")} {"ab".AsSpan().SequenceEqual("abc")}", "-1 0 True False True False");
    }
}
