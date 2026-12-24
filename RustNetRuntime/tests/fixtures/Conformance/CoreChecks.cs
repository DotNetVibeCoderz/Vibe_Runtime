using System;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Conformance;

// Uri, DateOnly, TimeOnly, Version, and the reflection a serializer does.
internal static partial class Program
{
    [AttributeUsage(AttributeTargets.All)]
    sealed class NoteAttribute(string text) : Attribute { public string Text { get; } = text; }

    enum Tone : byte { Light, Dark = 200 }

    interface IShaped<T> { T Shape { get; } }

    class Box<T> : IShaped<T>
    {
        public List<T> Items { get; set; } = new();
        public T Shape { get; private set; }
        public T[] Field;
        public readonly int Fixed = 3;
        protected int Hidden { get; set; }
    }

    [Note("derived")]
    class Crate : Box<Dictionary<string, int>>, IComparable<Crate>
    {
        public int CompareTo(Crate other) => 0;
    }

    class Optional
    {
        public string Text;
        private Optional() { }
        public Optional(int n, string s = "dflt", Tone shade = Tone.Dark, int? maybe = null, double d = 1.5, bool b = true)
            => Text = $"{n}|{s}|{shade}|{maybe}|{d.ToString(CultureInfo.InvariantCulture)}|{b}";
    }

    static string Tried(Func<object> f)
    {
        try { return Convert.ToString(f(), CultureInfo.InvariantCulture); }
        catch (Exception e) { return e.GetType().Name; }
    }

    static void UriChecks()
    {
        var u = new Uri("HTTPS://User@Example.com:8443/a/./b/../c d/é?q=1&r=a b#frag");
        CheckStr("uri parts", $"{u.Scheme} {u.Host} {u.Port} {u.Authority} {u.UserInfo} {u.AbsolutePath} {u.Query} {u.Fragment} {u.PathAndQuery} {u.IsDefaultPort}",
            "https example.com 8443 example.com:8443 User /a/c%20d/%C3%A9 ?q=1&r=a%20b #frag /a/c%20d/%C3%A9?q=1&r=a%20b False");
        CheckStr("uri text", $"{new Uri("http://a.b")} {new Uri("http://a.b:80/x y").AbsoluteUri} {new Uri("http://a.b/x y")} {new Uri("http://a.b").OriginalString} {new Uri("mailto:me@x.org").Scheme}",
            "http://a.b/ http://a.b/x%20y http://a.b/x y http://a.b mailto");
        var root = new Uri("http://h/api/v1/");
        CheckStr("uri resolution", $"{new Uri(root, "items?x=1")} {new Uri(root, "/top")} {new Uri(root, "../v2")} {new Uri(root, new Uri("z", UriKind.Relative))} {new Uri(root, "https://other/")}",
            "http://h/api/v1/items?x=1 http://h/top http://h/api/v2 http://h/api/v1/z https://other/");
        CheckStr("uri kinds", $"{Uri.TryCreate("nope", UriKind.Absolute, out _)} {Uri.TryCreate("nope", UriKind.RelativeOrAbsolute, out var rel)} {rel.IsAbsoluteUri} {rel} {Tried(() => new Uri("nope"))} {Tried(() => rel.Host)}",
            "False True False nope UriFormatException InvalidOperationException");
        CheckStr("uri equality", $"{new Uri("http://A/x") == new Uri("http://a/x#f")} {new Uri("http://a/x").Equals(new Uri("http://a/y"))} {new HashSet<Uri> { new Uri("http://a"), new Uri("http://a/") }.Count} {new Uri("http://h/a/b/c").MakeRelativeUri(new Uri("http://h/a/d"))} {string.Join("|", new Uri("http://h/a/b").Segments)}",
            "True False 1 ../d /|a/|b");
    }

    static void DateOnlyChecks()
    {
        var inv = CultureInfo.InvariantCulture;
        var d = new DateOnly(2024, 2, 29);
        CheckStr("DateOnly", $"{d.ToString("yyyy-MM-dd", inv)} {d.ToString(inv)} {d.AddYears(1).ToString("o", inv)} {d.AddDays(1).Month} {d.DayOfWeek} {d.DayNumber} {d.DayOfYear} {d.ToDateTime(new TimeOnly(8, 5)).ToString("s", inv)}",
            "2024-02-29 02/29/2024 2025-02-28 3 Thursday 738944 60 2024-02-29T08:05:00");
        CheckStr("DateOnly parsing", $"{DateOnly.Parse("2026-12-02", inv) > d} {DateOnly.TryParse("2026-13-02", inv, out _)} {DateOnly.TryParseExact("02/12/2026", "dd/MM/yyyy", inv, DateTimeStyles.None, out var e)} {e.Month} {Tried(() => DateOnly.Parse("x", inv))} {DateOnly.FromDateTime(new DateTime(2020, 1, 2, 3, 4, 5)).Day}",
            "True False True 12 FormatException 2");
        CheckStr("DateOnly in collections", string.Join(" ", new[] { d.AddDays(2), d, d.AddDays(1) }.OrderBy(x => x).Select(x => x.Day)) + " " + new HashSet<DateOnly> { d, new(2024, 2, 29) }.Count + " " + (DateOnly.MaxValue == new DateOnly(9999, 12, 31)) + " " + default(DateOnly).Equals(DateOnly.MinValue), "29 1 2 1 True True");
        var t = new TimeOnly(22, 30, 15, 250);
        CheckStr("TimeOnly", $"{t.ToString("HH:mm:ss.fff", inv)} {t.ToString(inv)} {t.AddHours(3).ToString("HH:mm", inv)} {t.Add(TimeSpan.FromHours(3), out var days).Hour}+{days} {t.IsBetween(new(22, 0), new(2, 0))} {new TimeOnly(1, 0) - new TimeOnly(23, 0)} {TimeOnly.Parse("07:45", inv).Minute} {TimeOnly.TryParse("25:00", inv, out _)} {t.Millisecond}",
            "22:30:15.250 22:30 01:30 1+1 True 02:00:00 45 False 250");
        CheckStr("Version", $"{new Version(1, 2)} {new Version("1.2.3.4")} {Version.Parse("1.10.0") > new Version(1, 9)} {Version.TryParse("1", out _)} {new Version(1, 2).Build} {new Version(1, 2, 0) == new Version(1, 2)} {new Version(1, 2, 3).ToString(2)}",
            "1.2 1.2.3.4 True False -1 False 1.2");
    }

    static void DescriptionChecks()
    {
        CheckStr("a member's type in a construction",
            $"{Args(typeof(Box<int>).GetProperty("Items").PropertyType)} {Args(typeof(Box<int>).GetProperty("Shape").PropertyType)} {Args(typeof(Box<string>).GetField("Field").FieldType)} {Args(typeof(Crate).GetProperty("Items").PropertyType)}",
            "List<Int32> Int32 String[] List<Dictionary<String,Int32>>");
        var shape = typeof(Box<int>).GetProperty("Shape");
        CheckStr("accessors", $"{shape.GetMethod.IsPublic} {shape.SetMethod.IsPublic} {shape.GetSetMethod() is null} {shape.GetSetMethod(true) is null} {typeof(Box<int>).GetField("Fixed").IsInitOnly} {typeof(Box<int>).GetField("Field").IsPublic}",
            "True False True False True True");
        CheckStr("interfaces", string.Join(" ", typeof(Crate).GetInterfaces().Select(Args).OrderBy(n => n, StringComparer.Ordinal)), "IComparable<Crate> IShaped<Dictionary<String,Int32>>");
        var c = typeof(Optional).GetConstructors().Single();
        var ps = c.GetParameters();
        CheckStr("parameter defaults", string.Join(" ", ps.Select(p => p.Name + "=" + (p.HasDefaultValue ? Convert.ToString(p.DefaultValue, CultureInfo.InvariantCulture) : "none"))),
            "n=none s=dflt shade=Dark maybe= d=1.5 b=True");
        CheckStr("a constructor with its defaults", ((Optional)c.Invoke(ps.Select(p => p.HasDefaultValue ? p.DefaultValue : 7).ToArray())).Text, "7|dflt|Dark||1.5|True");
        CheckStr("typed attributes", $"{typeof(Crate).GetCustomAttribute<NoteAttribute>()?.Text} {typeof(Box<int>).GetCustomAttribute<NoteAttribute>() is null} {typeof(Crate).GetCustomAttributes<NoteAttribute>().Count()} {typeof(Crate).IsDefined(typeof(NoteAttribute))}", "derived True 1 True");
        CheckStr("enums by type", $"{Enum.GetUnderlyingType(typeof(Tone)).Name} {Enum.TryParse(typeof(Tone), "dark", true, out var v)} {v} {Enum.ToObject(typeof(Tone), 200)} {Enum.TryParse(typeof(Tone), "nope", false, out _)}", "Byte True Dark Dark False");
        CheckStr("small integers", $"{byte.TryParse("300", out _)} {byte.Parse("255")} {Tried(() => byte.Parse("256"))} {Tried(() => byte.Parse("x"))} {sbyte.Parse("-128")} {ushort.TryParse("65535", out var us)} {us} {uint.Parse("4294967295")} {ulong.Parse("18446744073709551615")} {ulong.TryParse("-1", out _)} {short.TryParse("40000", out _)} {uint.Parse("ff", NumberStyles.HexNumber)} {((ushort)7).ToString(CultureInfo.InvariantCulture)}",
            "False 255 OverflowException FormatException -128 True 65535 4294967295 18446744073709551615 False False 255 7");
        CheckStr("boxed conversions", $"{Convert.ToInt64((object)Tone.Dark)} {Convert.ToInt64((object)long.MaxValue)} {Convert.ToUInt64((object)ulong.MaxValue)} {Convert.ToInt32((object)"12")} {Convert.ToInt64((object)2.5)} {Convert.ToInt32((object)true)}",
            "200 9223372036854775807 18446744073709551615 12 2 1");
    }

    readonly struct Rank(int n) : IComparable<Rank> { public int N => n; public int CompareTo(Rank other) => other.N.CompareTo(N); }
    sealed class Named(string name) : IComparable { public string Name => name; public int CompareTo(object o) => string.CompareOrdinal(name, ((Named)o).Name); }
    sealed class Unordered { }
    sealed record Duo(int N, string S);

    static void OrderingChecks()
    {
        var ranks = new[] { new Rank(1), new Rank(3), new Rank(2) };
        CheckStr("ordering by IComparable", $"{string.Join(",", ranks.OrderBy(r => r).Select(r => r.N))} {string.Join(",", ranks.OrderByDescending(r => r).Select(r => r.N))} {ranks.Max().N} {string.Join(",", new[] { "b", "c", "a" }.Select(n => new Named(n)).OrderBy(n => n).Select(n => n.Name))}", "3,2,1 1,2,3 1 a,b,c");
        var list = ranks.ToList();
        list.Sort();
        CheckStr("sorting by IComparable", string.Join(",", list.Select(r => r.N)), "3,2,1");
        CheckStr("ordering by tuple, date, nullable and null", string.Join(" ",
            string.Join(",", new[] { (2, "a"), (1, "b"), (1, "a") }.OrderBy(t => t).Select(t => t.Item1 + t.Item2)),
            string.Join(",", new int?[] { 2, null, 1 }.OrderBy(n => n).Select(n => n?.ToString() ?? "-")),
            string.Join(",", new[] { "b", null, "a" }.OrderBy(n => n).Select(n => n ?? "-")),
            string.Join(",", new[] { new DateTime(2021, 1, 1), new DateTime(2020, 1, 1) }.OrderBy(d => d).Select(d => d.Year)),
            string.Join(",", new[] { long.MaxValue, long.MaxValue - 1 }.OrderBy(n => n).Select(n => n == long.MaxValue))),
            "1a,1b,2a -,1,2 -,a,b 2020,2021 False,True");
        CheckStr("what cannot be ordered is refused", Tried(() => new[] { new Unordered(), new Unordered() }.OrderBy(u => u).ToList()), "InvalidOperationException");
        var pairs = new List<Duo> { new(1, "a"), new(2, "b") };
        CheckStr("records found by value", $"{pairs.Contains(new(2, "b"))} {pairs.IndexOf(new(2, "b"))} {pairs.ToArray().Contains(new Duo(1, "a"))} {pairs.Concat(pairs.Select(p => p with { })).Distinct().Count()} {new HashSet<Duo>(pairs) { new(1, "a") }.Count} {new Dictionary<Duo, int> { [new(1, "a")] = 5 }[new(1, "a")]} {Array.IndexOf(pairs.ToArray(), new Duo(2, "b"))} {pairs.GroupBy(p => p with { N = 1, S = "a" }).Count()} {pairs.Remove(new(1, "a"))}",
            "True 1 True 2 2 5 1 1 True");
        Tone? tone = Tone.Dark;
        CheckStr("a boxed nullable enum", $"{new { tone }.GetType().GetProperty("tone").GetValue(new { tone })} {typeof(MaybeTone).GetProperty("Tone").GetValue(new MaybeTone { Tone = Tone.Dark }).GetType().Name}", "Dark Tone");
    }

    sealed class SameLength : IEqualityComparer<string> { public bool Equals(string a, string b) => a.Length == b.Length; public int GetHashCode(string s) => s.Length; }
    sealed class Remainder : EqualityComparer<int> { public override bool Equals(int a, int b) => a % 10 == b % 10; public override int GetHashCode(int n) => n % 10; }
    readonly struct Spot(int x, string name) { public readonly int X = x; public readonly string Name = name; }
    readonly record struct Cell(int X, string Name);
    sealed class Hidden : IEquatable<Hidden> { public int N; public bool Equals(Hidden other) => other != null && other.N == N; public override bool Equals(object o) => Equals(o as Hidden); public override int GetHashCode() => N; }

    readonly struct Sealed(string text) { private readonly string _text = text; public static explicit operator int(Sealed s) => 5; public static explicit operator string(Sealed s) => s._text; public sealed class Deep; }
    static int Lengths(params ReadOnlySpan<string> xs) => xs.Length * 10 + (xs.Length > 0 ? xs[0].Length : 0);

    struct Purse { public decimal Amount { get; set; } public Guid Id { get; set; } public int Plain; public decimal Twice() => Amount * 2; }

    static string Joined<T>(IEnumerable<T> values) => string.Join(",", values);

    // Hands out three bytes at a time, later: what a network body looks like.
    sealed class Trickle(byte[] bytes) : System.IO.Stream
    {
        int _at;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _at; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("sync");
        public override async System.Threading.Tasks.Task<int> ReadAsync(byte[] buffer, int offset, int count, System.Threading.CancellationToken cancellationToken)
        {
            await System.Threading.Tasks.Task.Delay(1);
            int n = Math.Min(Math.Min(3, count), bytes.Length - _at);
            Array.Copy(bytes, _at, buffer, offset, n);
            _at += n;
            return n;
        }
        public override async System.Threading.Tasks.ValueTask<int> ReadAsync(Memory<byte> buffer, System.Threading.CancellationToken cancellationToken = default)
        {
            var part = new byte[Math.Min(3, buffer.Length)];
            int n = await ReadAsync(part, 0, part.Length, cancellationToken);
            part.AsSpan(0, n).CopyTo(buffer.Span);
            return n;
        }
    }

    static async System.Threading.Tasks.Task<string> Trickled()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("satu €uro\r\ndua\n\ntiga 😀 é");
        var lines = new List<string>();
        using (var reader = new System.IO.StreamReader(new Trickle(bytes)))
            while (await reader.ReadLineAsync() is { } line) lines.Add("[" + line + "]");
        var rest = new System.IO.StreamReader(new Trickle(bytes));
        await rest.ReadLineAsync();
        var copy = new System.IO.MemoryStream();
        await new Trickle(bytes).CopyToAsync(copy);
        await using var memory = new System.IO.MemoryStream(bytes);
        var part = new byte[4];
        int n = await memory.ReadAsync(part.AsMemory(1, 2));
        return string.Concat(lines) + (await rest.ReadToEndAsync()).Length + " " + (copy.Length == bytes.Length) + " " + n + Joined(part);
    }

    static void KeyChecks()
    {
        string tail = "b" + 1.ToString();
        var cells = new Dictionary<Cell, int> { [new(1, "b1")] = 7 };
        var spots = new Dictionary<Spot, int> { [new Spot(1, "b1")] = 8 };
        var tuples = new Dictionary<(int, string), int> { [(1, "b1")] = 9 };
        CheckStr("struct and tuple keys", $"{cells[new(1, tail)]} {spots[new Spot(1, tail)]} {tuples[(1, tail)]} {cells.ContainsKey(new(2, tail))} {new HashSet<Hidden> { new() { N = 1 }, new() { N = 1 }, new() { N = 2 } }.Count} {new HashSet<object> { 1, 1, "a", "a", new Cell(1, "a"), new Cell(1, "a") }.Count}", "7 8 9 False 2 3");
        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Alpha"] = 1 };
        names["ALPHA"] = 2;
        CheckStr("a dictionary with a string comparer", $"{names.Count} {names["alpha"]} {Joined(names.Keys)} {names.Comparer == StringComparer.OrdinalIgnoreCase} {Tried(() => { names.Add("aLPHA", 3); return 0; })} {new Dictionary<string, int>(names, StringComparer.Ordinal).ContainsKey("alpha")} {names.Remove("alpha")} {names.Count}", "1 2 Alpha True ArgumentException False True 0");
        names.Clear();
        names["x"] = 1;
        CheckStr("the comparer outlives Clear", names.ContainsKey("X").ToString(), "True");
        var lengths = new HashSet<string>(new SameLength()) { "a", "b", "cc" };
        CheckStr("a set with a written comparer", $"{Joined(lengths)} {lengths.Contains("zz")} {lengths.SetEquals(new[] { "x", "yy" })} {Joined(new HashSet<int>(new Remainder()) { 1, 11, 2 })}", "a,cc True True 1,2");
        var removal = new Dictionary<int, int>();
        for (int n = 0; n < 40; n++) removal[n] = n;
        for (int n = 0; n < 40; n += 3) removal.Remove(n);
        CheckStr("a dictionary after removals", $"{removal.Count} {removal.ContainsKey(3)} {removal.Where(p => p.Key != p.Value).Count()} {removal.Keys.All(k => removal[k] == k)}", "26 False 0 True");
        var set = new HashSet<int> { 1, 2, 3 };
        set.SymmetricExceptWith(new[] { 3, 4 });
        CheckStr("set relations", $"{Joined(set)} {set.IsProperSubsetOf(new[] { 1, 2, 4, 5 })} {set.IsProperSupersetOf(new[] { 1, 2, 4 })} {set.IsSubsetOf(new[] { 1, 2, 4 })} {set.Overlaps(new[] { 9 })}", "1,2,4 True False True False");
        // one member, two shapes: ICollection<T>.Add gives nothing, ISet<T>.Add an answer
        ICollection<char> asCollection = new HashSet<char>();
        asCollection.Add('a');
        ISet<char> asSet = (ISet<char>)asCollection;
        CheckStr("a set as a collection and as a set", $"{asSet.Add('a')} {asSet.Add('b')} {asCollection.Count}", "False True 2");
        ISet<long> first = new HashSet<long>();
        bool added = first.Add(1);
        ((ICollection<long>)first).Add(1);
        ((ICollection<long>)first).Add(2);
        CheckStr("a set as a set and as a collection", $"{added} {first.Count}", "True 2");
        CheckStr("a dictionary's keys are read-only", $"{Tried(() => { ((ICollection<string>)names.Keys).Add("y"); return 0; })} {Tried(() => { ((ICollection<int>)names.Values).Clear(); return 0; })} {names.Count}", "NotSupportedException NotSupportedException 1");
        int[] a = { 1, 2, 2, 3, 4 }, b = { 2, 4, 4, 5 };
        CheckStr("set operators", $"{Joined(a.Union(b))} {Joined(a.Intersect(b))} {Joined(a.Except(b))} {Joined(new[] { 1, 1, 2 }.Except(new[] { 2 }))}", "1,2,3,4,5 2,4 1,3 1");
        string[] words = { "One", "two", "ONE", "three", "Two" };
        CheckStr("set operators with a comparer", $"{Joined(words.Distinct(StringComparer.OrdinalIgnoreCase))} {Joined(words.Except(new[] { "one" }, StringComparer.OrdinalIgnoreCase))} {Joined(words.Intersect(new[] { "TWO" }, StringComparer.OrdinalIgnoreCase))} {words.Contains("THREE", StringComparer.OrdinalIgnoreCase)} {Joined(words.Union(new[] { "four", "ONE" }, new SameLength()))}", "One,two,three two,three two True One,three,four");
        CheckStr("set operators by key", $"{Joined(words.DistinctBy(w => w.Length))} {Joined(words.ExceptBy(new[] { 3 }, w => w.Length))} {Joined(words.IntersectBy(new[] { 5 }, w => w.Length))} {Joined(words.UnionBy(new[] { "four" }, w => w.Length))}", "One,three three three One,three,four");
        CheckStr("GroupBy in every shape", string.Join(" ",
            Joined(words.GroupBy(w => w.Length, w => w[0]).Select(g => g.Key + ":" + string.Concat(g))),
            Joined(words.GroupBy(w => w.Length, (k, g) => k + "x" + g.Count())),
            Joined(words.GroupBy(w => w, StringComparer.OrdinalIgnoreCase).Select(g => g.Key + g.Count())),
            Joined(words.GroupBy(w => w, w => w.Length, (k, g) => k + g.Sum())),
            Joined(words.GroupBy(w => w, w => w.Length, (k, g) => k + g.Sum(), StringComparer.OrdinalIgnoreCase))),
            "3:OtOT,5:t 3x4,5x1 One2,two2,three1 One3,two3,ONE3,three5,Two3 One6,two6,three5");
        CheckStr("conversions with a comparer", $"{words.ToHashSet(StringComparer.OrdinalIgnoreCase).Contains("TWO")} {words.Take(2).ToDictionary(w => w, StringComparer.OrdinalIgnoreCase)["ONE"]} {words.Take(2).ToDictionary(w => w, w => w.Length, StringComparer.OrdinalIgnoreCase)["TWO"]} {words.ToLookup(w => w, StringComparer.OrdinalIgnoreCase)["one"].Count()} {new[] { (1, "a") }.ToDictionary()[1]} {new Dictionary<int, string> { [2] = "b" }.ToDictionary()[2]} {Tried(() => words.ToDictionary(w => w.Length))}", "True One 3 2 a b ArgumentException");
        ReadOnlySpan<int> run = a;
        ReadOnlySpan<byte> literal = "héy!"u8;
        byte[] copied = new byte[7];
        literal[1..].CopyTo(copied.AsSpan(2));
        Span<byte> stacked = stackalloc byte[3];
        literal[..3].CopyTo(stacked);
        CheckStr("spans over literals and the stack", $"{Joined(literal.ToArray())} {literal.ToArray().GetType().Name} {Joined(copied)} {Joined(stacked.ToArray())} {literal.IndexOf((byte)33)} {"abcd".AsSpan()[1..3].ToString()} {Joined("abcd".AsSpan(2).ToArray())} {System.Text.Encoding.UTF8.GetString(literal)}", "104,195,169,121,33 Byte[] 0,0,195,169,121,33,0 104,195,169 4 bc c,d héy!");
        CheckStr("searches over spans", $"{run.IndexOf(2)} {run.LastIndexOf(2)} {run.IndexOf([2, 3])} {run.Count(2)} {run.StartsWith([1, 2])} {run.EndsWith([4, 4])} {run.SequenceEqual(a)} {run.Contains(9)} {a.SequenceEqual(b)} {run.IndexOf(9)} {"Hello".AsSpan().StartsWith("hE", StringComparison.OrdinalIgnoreCase)} {"Hello".AsSpan().StartsWith("hE", StringComparison.Ordinal)} {"Hello".AsSpan().EndsWith("lo")}", "1 2 2 2 True False True False False -1 True False True");
        CheckStr("streams that are only asynchronous", Trickled().GetAwaiter().GetResult(), "[satu €uro][dua][][tiga 😀 é]14 True 20,115,97,0");
        static IEnumerable<int> Counted(int n) { for (int i = 0; i < n; i++) yield return i % 3; }
        static IEnumerable<KeyValuePair<string, int>> Paired() { yield return new("a", 1); yield return new("B", 2); }
        CheckStr("tables from an iterator", $"{new HashSet<int>(Counted(7)).Count} {new HashSet<int>(Counted(7), new Remainder()).Count} {new Dictionary<string, int>(Paired())["B"]} {new Dictionary<string, int>(Paired(), StringComparer.OrdinalIgnoreCase)["b"]}", "3 3 2 2");
        object five = 5, three = (byte)3, half = 1.5f, big = ulong.MaxValue, none = double.NaN, letter = 'A';
        CheckStr("Equals on boxed primitives", $"{five.Equals(5)} {five.Equals(5L)} {three.Equals((byte)3)} {three.Equals(3)} {((byte)3).Equals(three)} {half.Equals(1.5f)} {half.Equals(1.5)} {big.Equals(ulong.MaxValue)} {big.Equals(-1L)} {none.Equals(double.NaN)} {letter.Equals('A')} {letter.Equals(65)} {5L.Equals(5)} {five.Equals(null)}", "True False True False True True False True False True True False True False");
        object purse = new Purse { Amount = 5 };
        typeof(Purse).GetProperty("Amount").SetValue(purse, 8m);
        typeof(Purse).GetField("Plain").SetValue(purse, 9);
        CheckStr("reflection on a boxed struct", $"{typeof(Purse).GetProperty("Amount").GetValue(purse)} {typeof(Purse).GetField("Plain").GetValue(purse)} {((Purse)purse).Amount} {((Purse)purse).Plain} {typeof(Purse).GetProperty("Id").GetValue(purse) is Guid} {typeof(Purse).GetMethod("Twice").Invoke(purse, null) is decimal} {Activator.CreateInstance(typeof(DateTime)).GetType().Name}", "8 9 8 9 True True DateTime");
        Type shown = typeof(Dictionary<string, int[]>);
        CheckStr("boxed defaults", $"{Activator.CreateInstance(typeof(DayOfWeek)).Equals(DayOfWeek.Sunday)} {Activator.CreateInstance(typeof(decimal)).Equals(typeof(Purse).GetProperty("Amount").GetValue(new Purse()))} {((object)new Purse().Amount).Equals(0m)} {Activator.CreateInstance(typeof(DayOfWeek)).GetHashCode()}", "True True True 0");
        CheckStr("one item for a params span", $"{Lengths("abc")} {Lengths()} {Lengths("a", "b")} {(int)new Sealed("w")}{(string)new Sealed("w")}", "13 0 21 5w");
        CheckStr("names of nested types", $"{typeof(Sealed.Deep)} {typeof(Sealed.Deep).FullName} {typeof(Sealed.Deep).Name} {typeof(Sealed.Deep).DeclaringType.Name} {new Sealed.Deep()} {typeof(Sealed.Deep).IsNested}", typeof(Program).FullName + "+Sealed+Deep " + typeof(Program).FullName + "+Sealed+Deep Deep Sealed " + typeof(Program).FullName + "+Sealed+Deep True");
        CheckStr("a type as text", $"{shown} {typeof(int)} " + typeof(List<DateTime>), "System.Collections.Generic.Dictionary`2[System.String,System.Int32[]] System.Int32 System.Collections.Generic.List`1[System.DateTime]");
        CheckStr("negative zero", $"{-0.0} {0.0 * -1} {-0.0f} {0.0}", "-0 -0 -0 0");
        var utf16 = System.Text.Encoding.Unicode;
        CheckStr("encodings", $"{Joined(utf16.GetBytes("hé"))} {utf16.GetString(utf16.GetBytes("hé€"))} {System.Text.Encoding.Latin1.GetString(new byte[] { 104, 233 })} {Joined(System.Text.Encoding.Latin1.GetBytes("é€"))} {System.Text.Encoding.GetEncoding("utf-16").WebName} {System.Text.Encoding.UTF8.WebName} {new System.Text.UTF8Encoding(false).GetByteCount("é")} {Joined(System.Text.Encoding.UTF8.GetBytes(new[] { 'a', 'b' }))} {Joined(System.Text.Encoding.UTF8.GetChars(new byte[] { 195, 169 }))} {Tried(() => System.Text.Encoding.GetEncoding("nonsense"))}", "104,0,233,0 hé€ hé 233,63 utf-16 utf-8 2 97,98 é ArgumentException");
        CheckStr("joins with a comparer", $"{Joined(words.Join(new[] { "ONE!", "tWo!" }, w => w, n => n[..3], (w, n) => w + n, StringComparer.OrdinalIgnoreCase))} {Joined(words.GroupJoin(new[] { 3, 3, 5 }, w => w.Length, n => n, (w, g) => g.Count()))} {words.SequenceEqual(words.Select(w => w.ToUpper()), StringComparer.OrdinalIgnoreCase)}", "OneONE!,twotWo!,ONEONE!,TwotWo! 2,2,2,1,2 True");
    }

    static void DateKindChecks()
    {
        var inv = CultureInfo.InvariantCulture;
        var utc = new DateTime(2026, 3, 9, 14, 5, 7, 250, DateTimeKind.Utc);
        var plain = new DateTime(2026, 3, 9, 14, 5, 7);
        CheckStr("date kinds", $"{utc.Kind} {plain.Kind} {DateTime.Now.Kind} {DateTime.UtcNow.Kind} {DateTime.Today.Kind} {DateTime.UnixEpoch.Kind} {default(DateTime).Kind} {DateTime.MaxValue.Kind}", "Utc Unspecified Local Utc Local Utc Unspecified Unspecified");
        CheckStr("a kind survives arithmetic", $"{utc.AddDays(1).Kind} {utc.AddMonths(1).Kind} {utc.Date.Kind} {(utc + TimeSpan.FromHours(1)).Kind} {(utc - TimeSpan.FromHours(1)).Kind} {utc.Subtract(plain)} {DateTime.SpecifyKind(plain, DateTimeKind.Utc).Kind}", "Utc Utc Utc Utc Utc 00:00:00.2500000 Utc");
        CheckStr("dates print their kind", $"{utc:o} {plain:O} {utc.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFK", inv)} {plain.ToString("HH:mmK", inv)} {utc.ToString("zzz", inv)} {utc:u}", "2026-03-09T14:05:07.2500000Z 2026-03-09T14:05:07.0000000 2026-03-09T14:05:07.25Z 14:05 +00:00 2026-03-09 14:05:07Z");
        CheckStr("a local date prints an offset", DateTime.SpecifyKind(plain, DateTimeKind.Local).ToString("o", inv).Length.ToString(), "33");
        var round = DateTime.Parse("2026-03-09T14:05:07.1234567Z", inv, DateTimeStyles.RoundtripKind);
        CheckStr("parsing a UTC date", $"{round.Kind} {round:o} {DateTime.Parse("2026-03-09T14:05:07Z", inv).Kind} {DateTime.Parse("2026-03-09T14:05:07Z", inv).ToUniversalTime():o} {DateTime.Parse("2026-03-09T21:05:07+07:00", inv, DateTimeStyles.AdjustToUniversal):o}", "Utc 2026-03-09T14:05:07.1234567Z Local 2026-03-09T14:05:07.0000000Z 2026-03-09T14:05:07.0000000Z");
        CheckStr("parsing with styles", $"{DateTime.Parse("2026-03-09 10:00", inv).Kind} {DateTime.Parse("2026-03-09 10:00", inv, DateTimeStyles.AssumeLocal).Kind} {DateTime.Parse("2026-03-09 10:00", inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal):o} {DateTime.ParseExact("2026-03-09T10:00:00-02:30", "yyyy-MM-ddTHH:mm:ssK", inv, DateTimeStyles.AdjustToUniversal):o}", "Unspecified Local 2026-03-09T10:00:00.0000000Z 2026-03-09T12:30:00.0000000Z");
        CheckStr("kinds convert", $"{utc.ToLocalTime().ToUniversalTime() == utc} {utc.ToLocalTime().Kind} {utc.ToUniversalTime() == utc} {new DateTimeOffset(utc).Offset} {new DateTimeOffset(utc).UtcDateTime.Kind} {DateTimeOffset.UtcNow.LocalDateTime.Kind} {DateTimeOffset.UtcNow.DateTime.Kind} {new DateTimeOffset(plain).DateTime == plain}", "True Local True 00:00:00 Utc Local Unspecified True");
        CheckStr("dates order whatever their kind", $"{Joined(new[] { DateTime.Now, DateTime.MaxValue, DateTime.MinValue, utc }.OrderBy(d => d).Select(d => d.Year > 9000 ? "max" : d.Year < 2 ? "min" : d == utc ? "utc" : "now"))} {utc > plain} {utc.Equals(DateTime.SpecifyKind(utc, DateTimeKind.Local))} {utc.CompareTo((object)plain)}", (DateTime.Now < utc ? "min,now,utc,max" : "min,utc,now,max") + " True True 1");
        CheckStr("more date constructors", $"{new DateTime(5, DateTimeKind.Utc).Kind} {new DateTime(new DateOnly(2026, 1, 2), new TimeOnly(3, 4)):s} {new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local).Kind} {new DateTime(2026, 1, 2, 3, 4, 5, 6).Millisecond} {new DateTime(2026, 1, 2, 3, 4, 5, 6, 7, DateTimeKind.Utc):o}", "Utc 2026-01-02T03:04:00 Local 6 2026-01-02T03:04:05.0060070Z");
    }

    sealed class MaybeTone { public Tone? Tone { get; set; } }

    static void CoreChecks()
    {
        OrderingChecks();
        KeyChecks();
        DateKindChecks();
        UriChecks();
        DateOnlyChecks();
        DescriptionChecks();
        NullableTextChecks();
        ExceptionChecks();
        IdentityChecks();
        GenericBaseChecks();
    }

    static string Shown<T>(T value) => $"[{value}]";
    static string ShownMaybe<T>(T? value) where T : struct => $"{value}" + "," + value + "," + value.GetValueOrDefault() + "," + ((object?)value)?.GetType();

    static void NullableTextChecks()
    {
        TimeSpan? span = TimeSpan.FromMinutes(2), none = null;
        DateTime? date = new DateTime(2026, 1, 2);
        DayOfWeek? day = DayOfWeek.Friday;
        CheckStr("nullable interpolated", $"{span} {date:yyyy-MM-dd} {day} [{none}] {(char?)'c'} {(bool?)true} {(float?)0.1f}", "00:02:00 2026-01-02 Friday [] c True 0.1");
        CheckStr("nullable concatenated", span + "|" + day + "|" + none + "|", "00:02:00|Friday||");
        CheckStr("nullable as a type argument", Shown(span) + Shown(day) + Shown(none), "[00:02:00][Friday][]");
        CheckStr("nullable of a type parameter", ShownMaybe(day) + " " + ShownMaybe<long>(null), "Friday,Friday,Friday,System.DayOfWeek ,,0,");
        CheckStr("nullable object members", $"{none.GetHashCode()} {none.Equals(null)} {span.Equals(span.Value)} {none.Equals(span)} {day.GetHashCode()}", "0 True True False 5");
        CheckStr("nullable default", $"{none.GetValueOrDefault()} {((double?)null).GetValueOrDefault() + 0.5}", "00:00:00 0.5");
    }

    sealed class AllAlike : IServiceProvider
    {
        public override int GetHashCode() => 7;
        public override bool Equals(object? obj) => obj is AllAlike;
        public object? GetService(Type serviceType) => serviceType == typeof(IServiceProvider) ? this : null;
    }

    static void IdentityChecks()
    {
        var one = new AllAlike();
        var two = new AllAlike();
        var hash = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one);
        CheckStr("RuntimeHelpers.GetHashCode", $"{hash == System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one)} {hash == System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(two)} {System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(null)}", "True False 0");
        var hashes = new HashSet<int>();
        for (var n = 0; n < 100; n++) hashes.Add(new object().GetHashCode());
        Check("objects hash apart", hashes.Count > 90);
        var text = "";
        foreach (Array array in new Array[] { new[] { 1, 2 }, new[] { "a", null }, new[] { DayOfWeek.Friday } })
            foreach (var item in array) text += (item ?? "null") + " " + item?.GetType().Name + ";";
        CheckStr("foreach over an Array", text, "1 Int32;2 Int32;a String;null ;Friday DayOfWeek;");
        IServiceProvider services = one;
        CheckStr("IServiceProvider", $"{typeof(IServiceProvider).Name} {typeof(IServiceProvider) == typeof(object)} {ReferenceEquals(services.GetService(typeof(IServiceProvider)), one)} {services.GetService(typeof(string)) is null}", "IServiceProvider False True True");
    }

    enum Pay { Cash, Card }

    static async Task<string> AwaitedFormat(object o)
    {
        var first = $"{1} {((Measured)o).ToString("", null)} {"a"} {((Measured)o).ToString("", null)} {await Later()} {"x"}";
        return first;
    }

    static async Task<string> Later()
    {
        await Task.Yield();
        return "done";
    }

    readonly struct Measured(int n) : IFormattable
    {
        private readonly int _n = n;
        public string ToString(string? format, IFormatProvider? provider) => _n + format;
    }

    class BaseFields
    {
        public int Base;
        protected int Shared;
        private int _hidden;
        public int Sum() => Base + Shared + _hidden++;
    }

    class SwappedFields : BaseFields
    {
        public int Own;
        private int _own;
        public int All() => Own + _own++;
    }

    abstract class ValueHolder<T>
    {
        public static int Made;
        public T Value = default!;
        public T Kept { get; set; } = default!;
        public string Shown => Kept + " " + Boxed(Kept)!.GetType().Name;
        public object? Boxed(T value) => value;
        public bool Is(object o) => o is T;
        public string Name => typeof(T).Name;
        public ValueHolder() => Made++;
    }

    class MiddleHolder<T> : ValueHolder<T> { }
    class Swapped<TKey, TValue> : MiddleHolder<TValue> { public string Both => typeof(TKey).Name + " " + Name; }
    class Listed<T> : ValueHolder<T[]> { }
    class ClosedHolder : MiddleHolder<Pay> { }
    class Itself<T> : ValueHolder<Itself<T>> { }

    static void GenericBaseChecks()
    {
        ValueHolder<Pay> one = new MiddleHolder<Pay> { Value = Pay.Card }, two = new Swapped<int, Pay> { Value = Pay.Card }, three = new ClosedHolder { Value = Pay.Card };
        CheckStr("T in a generic base", $"{one.Boxed(one.Value)} {two.Boxed(two.Value)} {three.Boxed(three.Value)} {one.Name} {two.Name} {three.Name}", "Card Card Card Pay Pay Pay");
        CheckStr("T through two bases", new Swapped<int, string>().Both, "Int32 String");
        CheckStr("is T in a generic base", $"{two.Is(Pay.Cash)} {two.Is(1)} {new Swapped<Pay, string>().Is("a")} {new Swapped<Pay, string>().Is(Pay.Cash)}", "True False True False");
        CheckStr("T is an array, or the type itself", $"{new Listed<int>().Name} {new Itself<int>().Name}", "Int32[] Itself`1");
        object o = two;
        CheckStr("T is a nullable", $"{new MiddleHolder<decimal?>().Boxed(1.5m)} {new MiddleHolder<Pay?>().Boxed(Pay.Card)} {new MiddleHolder<DateTime?>().Boxed(new DateTime(2026, 1, 2))?.GetType().Name} {new MiddleHolder<long?>().Boxed(5)?.GetType().Name} {new MiddleHolder<int?>().Boxed(null) is null} {new MiddleHolder<int?>().Is(3)}", "1.5 Card DateTime Int64 True True");
        var text = "";
        foreach (var (made, value) in new (object, object)[] { (new MiddleHolder<decimal?>(), 2.5m), (new MiddleHolder<Pay?>(), Pay.Card), (new MiddleHolder<object>(), 7), (new MiddleHolder<long>(), 8L) })
        {
            var f = made.GetType().GetField("Value")!;
            var p = made.GetType().GetProperty("Kept")!;
            f.SetValue(made, value);
            p.SetValue(made, value);
            text += $"{f.GetValue(made)} {p.GetValue(made)} {made.GetType().GetProperty("Shown")!.GetValue(made)};";
            if (made is MiddleHolder<long>) continue;
            p.SetValue(made, null);
            text += $"{p.GetValue(made) is null};";
        }
        CheckStr("reflection sets a member of type T", text, "2.5 2.5 2.5 Decimal;True;Card Card Card Pay;True;7 7 7 Int32;True;8 8 8 Int64;");
        object yes = true;
        CheckStr("bool.CompareTo", $"{true.CompareTo(false)} {false.CompareTo(true)} {true.CompareTo(true)} {yes is bool?} {yes is int?}", "1 -1 0 True False");
        var on = new DateOnly(2027, 2, 3);
        DateOnly? maybe = on;
        CheckStr("a format for a type of C#'s own", $"{on:yyyy-MM-dd} {maybe:yyyy-MM-dd} {string.Format("{0:yyyy}", on)} {new Measured(3):cm}|{new Measured(4),8:m}", "2027-02-03 2027-02-03 2027 3cm|      4m");
        CheckStr("string.Format", string.Format("{0:N2}|{1,5}|{2:yyyy}|{3:X2}|{{}}", 1.5, 3, new DateTime(2026, 1, 1), 255) + string.Format(CultureInfo.InvariantCulture, "{0}{1}{2}{3}", 1, "a", null, 'c') + new System.Text.StringBuilder().AppendFormat("{0}{1}{2}{3}", 1, 2, 3, 4).AppendFormat(CultureInfo.InvariantCulture, "-{0}", 5), "1.50|    3|2026|FF|{}1ac1234-5");
        CheckStr("an await among many arguments", AwaitedFormat(new Measured(3)).Result, "1 3 a 3 done x");
        CheckStr("GetFields", string.Join(",", typeof(SwappedFields).GetFields().Select(f => f.Name)) + "|" + string.Join(",", typeof(SwappedFields).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Select(f => f.Name)) + "|" + string.Join(",", typeof(SwappedFields).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Select(f => f.Name)), "Own,Base|_own,Shared|Own");
        CheckStr("is a base construction", $"{o is ValueHolder<Pay>} {o is MiddleHolder<Pay>} {o is MiddleHolder<int>} {o is ValueHolder<int>}", "True True False False");
        CheckStr("BaseType", $"{typeof(Swapped<int, Pay>).BaseType == typeof(MiddleHolder<Pay>)} {typeof(ClosedHolder).BaseType!.BaseType == typeof(ValueHolder<Pay>)}", "True True");
        CheckStr("statics of a generic base", $"{ValueHolder<Pay>.Made} {ValueHolder<string>.Made} {ValueHolder<int[]>.Made} {ValueHolder<sbyte>.Made}", "3 3 1 0");
    }

    static void ExceptionChecks()
    {
        CheckStr("http date", $"{DateTime.ParseExact("Wed, 02 Dec 2026 03:04:05 GMT", "r", CultureInfo.InvariantCulture):s}", "2026-12-02T03:04:05");
        CheckStr("exception default messages", new InvalidOperationException().Message + "|" + new TimeoutException().Message + "|" + new TaskCanceledException().Message + "|" + new IndexOutOfRangeException().Message,
            "Operation is not valid due to the current state of the object.|The operation has timed out.|A task was canceled.|Index was outside the bounds of the array.");
        using var source = new CancellationTokenSource();
        var inner = new TimeoutException("late");
        var full = new TaskCanceledException("stopped", inner, source.Token);
        CheckStr("canceled exception", $"{full.Message} {full.InnerException == inner} {full.CancellationToken == source.Token} {new OperationCanceledException(source.Token).CancellationToken == source.Token} {new OperationCanceledException("x").CancellationToken.CanBeCanceled}", "stopped True True True False");
        source.Cancel();
        string seen = "";
        try { source.Token.ThrowIfCancellationRequested(); }
        catch (OperationCanceledException e) { seen += e.CancellationToken == source.Token; }
        try { Task.Delay(1000, source.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException e) { seen += e.CancellationToken == source.Token; }
        CheckStr("canceled by a token", seen, "TrueTrue");
        var target = new int[5];
        new List<int> { 1, 2, 3 }.CopyTo(target, 1);
        new List<int> { 7, 8, 9 }.CopyTo(1, target, 0, 1);
        var letters = new char[4];
        "abcdef".CopyTo(2, letters, 1, 3);
        letters[0] = '-';
        CheckStr("copy to", string.Join(",", target) + new string(letters), "8,1,2,3,0-cde");
    }
}
