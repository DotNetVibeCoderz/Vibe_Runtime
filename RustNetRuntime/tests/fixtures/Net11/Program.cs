// What .NET 11 and C# 15 added, checked on whichever runtime runs this.
//
//   dotnet bin/Release/net11.0/Net11.dll
//   rustnet run bin/Release/net11.0/Net11.dll
//
// must print the same bytes. Built with runtime-async=on, so every `async`
// method below is a runtime-async method: no state machine, `await` compiled
// to AsyncHelpers.Await, and the runtime suspending the frame itself.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// ── C# 15 unions ────────────────────────────────────────────────────────────
public record Cat(string Name);
public record Dog(string Name, int Age);
public union Pet(Cat, Dog);
public union Number(int, double, string);

// ── static abstract interface members (C# 11, the base of generic math) ─────
public interface IShape<TSelf> where TSelf : IShape<TSelf>
{
    static abstract string Name { get; }
    static abstract TSelf Create(int size);
    static virtual int Corners() => 0;
    int Size { get; }
}

public readonly struct Square : IShape<Square>
{
    public Square(int size) { Size = size; }
    public int Size { get; }
    public static string Name => "square";
    public static Square Create(int size) => new Square(size);
    static int IShape<Square>.Corners() => 4;
}

public sealed class Circle : IShape<Circle>
{
    public int Size { get; init; }
    public static string Name => "circle";
    public static Circle Create(int size) => new Circle { Size = size };
}

public readonly record struct Money(long Cents) : IAdditionOperators<Money, Money, Money>, IAdditiveIdentity<Money, Money>
{
    public static Money operator +(Money a, Money b) => new Money(a.Cents + b.Cents);
    public static Money AdditiveIdentity => new Money(0);
}

public static class Program
{
    static int checks;
    static int failures;
    static readonly List<string> log = new List<string>();

    static void Check(string label, bool ok)
    {
        checks++;
        if (!ok) { failures++; Console.WriteLine("FAIL " + label); }
    }

    static void Eq<T>(string label, T actual, T expected)
    {
        checks++;
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            failures++;
            Console.WriteLine("FAIL " + label + ": got " + actual + ", expected " + expected);
        }
    }

    public static async Task<int> Main()
    {
        await RuntimeAsync();
        Unions();
        LabeledLoops();
        CollectionArguments();
        Joins();
        RandomGenerics();
        Integers();
        GenericMath();
        Text();
        Runes();
        Tuples();
        Eq("multithreading", RuntimeFeature.IsMultithreadingSupported, true);
        Console.WriteLine("checks=" + checks + " failures=" + failures);
        return 0;
    }

    // ── runtime async ───────────────────────────────────────────────────────

    static async Task<int> Leaf(int x)
    {
        await Task.Yield();
        return x * 2;
    }

    static async Task<int> Middle(int x) => await Leaf(x) + await Leaf(x + 1);

    static async Task NoValue(List<string> into)
    {
        into.Add("a");
        await Task.Delay(1);
        into.Add("b");
    }

    static async ValueTask<string> Value(bool delay)
    {
        if (delay) await Task.Delay(1);
        return delay ? "delayed" : "sync";
    }

    static async Task<int> Thrower(bool before)
    {
        if (before) throw new InvalidOperationException("before");
        await Task.Delay(1);
        throw new ArgumentException("after");
    }

    static async Task<string> FinallyAcross()
    {
        var steps = new StringBuilder();
        try
        {
            steps.Append("try,");
            await Task.Delay(1);
            steps.Append("resumed,");
        }
        finally
        {
            steps.Append("finally");
        }
        return steps.ToString();
    }

    static async Task<string> AwaitInCatchAndFinally()
    {
        string seen = "";
        try
        {
            await Thrower(false);
        }
        catch (ArgumentException e)
        {
            seen += await Value(true) + ":" + e.Message;
        }
        finally
        {
            seen += "|" + await Value(false);
        }
        return seen;
    }

    static async Task<int> Loop(int n)
    {
        int total = 0;
        for (int i = 0; i < n; i++)
        {
            total += await Leaf(i);
            if (i % 3 == 0) await Task.Delay(1);
        }
        return total;
    }

    static async Task<int> Deep(int depth) => depth == 0 ? await Leaf(1) : 1 + await Deep(depth - 1);

    static async Task<T> Echo<T>(T value)
    {
        await Task.Delay(1);
        return value;
    }

    static async Task<int> Filtered()
    {
        try
        {
            await Thrower(false);
            return 0;
        }
        catch (ArgumentException e) when (e.Message == "after")
        {
            return 7;
        }
    }

    static async Task<string> Canceled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        try
        {
            await Task.Delay(1000, source.Token);
            return "not canceled";
        }
        catch (OperationCanceledException)
        {
            return "canceled";
        }
    }

    static async Task RuntimeAsync()
    {
        Eq("await chain", await Middle(3), 14);

        var into = new List<string>();
        await NoValue(into);
        Eq("Task method", string.Join("", into), "ab");

        Eq("ValueTask sync", await Value(false), "sync");
        Eq("ValueTask suspended", await Value(true), "delayed");

        try { await Thrower(true); Check("throw before await", false); }
        catch (InvalidOperationException e) { Eq("throw before await", e.Message, "before"); }
        try { await Thrower(false); Check("throw after await", false); }
        catch (ArgumentException e) { Eq("throw after await", e.Message, "after"); }

        Task<int> faulted = Thrower(true);
        Eq("faulted task status", faulted.IsFaulted, true);
        Eq("faulted inner", faulted.Exception.InnerException.Message, "before");

        Eq("finally across await", await FinallyAcross(), "try,resumed,finally");
        Eq("await in catch/finally", await AwaitInCatchAndFinally(), "delayed:after|sync");
        Eq("loop of awaits", await Loop(10), 90);
        Eq("deep chain", await Deep(60), 62);
        Eq("generic async", await Echo("echo") + await Echo(5), "echo5");
        Eq("exception filter", await Filtered(), 7);
        Eq("configured", await Echo(3).ConfigureAwait(false), 3);
        Eq("canceled", await Canceled(), "canceled");

        Func<int, Task<int>> lambda = async x => { await Task.Delay(1); return x + 1; };
        Eq("async lambda", await lambda(41), 42);

        async Task<string> Local(string s) { await Task.Yield(); return s.ToUpperInvariant(); }
        Eq("async local function", await Local("local"), "LOCAL");

        int[] all = await Task.WhenAll(Leaf(1), Leaf(2), Middle(1));
        Eq("WhenAll", string.Join(",", all), "2,4,6");
        Task<int> first = await Task.WhenAny(Echo(9));
        Eq("WhenAny", first.Result, 9);

        int shared = 0;
        var tasks = Enumerable.Range(0, 8).Select(async i =>
        {
            await Task.Delay(1);
            Interlocked.Add(ref shared, i);
        }).ToArray();
        await Task.WhenAll(tasks);
        Eq("parallel awaits", shared, 28);

        Eq("Task.Run + await", await Task.Run(() => Middle(1)), 6);
        Console.WriteLine("runtime async ok");
    }

    // ── C# 15 ───────────────────────────────────────────────────────────────

    static string Describe(Pet pet) => pet switch
    {
        Cat c => "cat " + c.Name,
        Dog d => "dog " + d.Name + " " + d.Age,
    };

    static string Kind(Number n) => n switch
    {
        int i => "int " + i,
        double d => "double " + d,
        string s => "string " + s,
    };

    static void Unions()
    {
        Eq("union cat", Describe(new Cat("Tom")), "cat Tom");
        Eq("union dog", Describe(new Dog("Rex", 3)), "dog Rex 3");
        Pet implicitly = new Dog("Fido", 1);
        Eq("union conversion", implicitly.Value is Dog, true);
        Eq("union int", Kind(42), "int 42");
        Eq("union double", Kind(2.5), "double 2.5");
        Eq("union string", Kind("s"), "string s");
        Eq("union is IUnion", ((object)implicitly) is IUnion, true);
        try
        {
            Describe(default);
            Check("default union", false);
        }
        catch (SwitchExpressionException)
        {
            Check("default union", true);
        }
        Console.WriteLine(Describe(new Cat("Felix")));
    }

    static void LabeledLoops()
    {
        var pairs = new StringBuilder();
        outer:
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                if (j > i) continue outer;
                if (i == 3) break outer;
                pairs.Append(i).Append(j).Append(' ');
            }
        }
        Eq("labeled loops", pairs.ToString(), "00 10 11 20 21 22 ");
    }

    static void CollectionArguments()
    {
        HashSet<string> names = [with(StringComparer.OrdinalIgnoreCase), "Alice", "ALICE", "Bob"];
        Eq("with comparer", names.Count, 2);
        List<int> sized = [with(capacity: 32), 1, 2, 3];
        Eq("with capacity", sized.Count, 3);
        Dictionary<string, int> map = [with(StringComparer.OrdinalIgnoreCase)];
        map["Key"] = 1;
        Eq("dictionary with comparer", map.ContainsKey("KEY"), true);
    }

    // ── .NET 11 LINQ ────────────────────────────────────────────────────────

    static void Joins()
    {
        int[] left = { 1, 2, 3, 3 };
        int[] right = { 2, 3, 4 };
        Eq("FullJoin tuple", string.Join("", left.FullJoin(right, l => l, r => r)), "(1, 0)(2, 2)(3, 3)(3, 3)(0, 4)");
        Eq("FullJoin selector", string.Join(",", left.FullJoin(right, l => l, r => r, (l, r) => l * 10 + r)), "10,22,33,33,4");
        Eq("Join tuple", string.Join("", left.Join(right, l => l, r => r)), "(2, 2)(3, 3)(3, 3)");
        Eq("LeftJoin tuple", string.Join("", left.LeftJoin(right, l => l, r => r)), "(1, 0)(2, 2)(3, 3)(3, 3)");
        Eq("RightJoin tuple", string.Join("", left.RightJoin(right, l => l, r => r)), "(2, 2)(3, 3)(3, 3)(0, 4)");

        string[] words = { "apple", "avocado", "banana", "cherry" };
        char[] initials = { 'a', 'b', 'z' };
        var grouped = initials.GroupJoin(words, c => c, w => w[0]);
        Eq("GroupJoin groupings", string.Join(";", grouped.Select(g => g.Key + ":" + string.Join(",", g))), "a:apple,avocado;b:banana;z:");

        string[] nullable = { "x", null, "y" };
        string[] other = { null, "y" };
        Eq("FullJoin null keys", string.Join("|", nullable.FullJoin(other, s => s, s => s, (a, b) => (a ?? "-") + (b ?? "-"))), "x-|--|yy|--");
    }

    // ── .NET 11 numerics ────────────────────────────────────────────────────

    static void RandomGenerics()
    {
        var r = new Random(42);
        var line = new StringBuilder();
        line.Append(r.NextInteger<int>(10)).Append(' ');
        line.Append(r.NextInteger<long>(5, 9)).Append(' ');
        line.Append(r.NextInteger<byte>()).Append(' ');
        line.Append(r.NextInteger<short>(-100, 100)).Append(' ');
        line.Append(r.NextInteger<ulong>()).Append(' ');
        line.Append(r.NextInteger<uint>(1000)).Append(' ');
        line.Append(r.NextInteger<sbyte>(sbyte.MinValue, sbyte.MaxValue)).Append(' ');
        line.Append(r.NextBinaryFloat<double>()).Append(' ');
        line.Append(r.NextBinaryFloat<float>()).Append(' ');
        line.Append(r.NextInt64(1_000_000_007L)).Append(' ');
        line.Append(r.NextInt64());
        Console.WriteLine(line);
        Eq("NextInteger zero", r.NextInteger<int>(0), 0);
        try { r.NextInteger<int>(-1); Check("NextInteger negative", false); }
        catch (ArgumentOutOfRangeException) { Check("NextInteger negative", true); }
        try { r.NextInteger<int>(5, 1); Check("NextInteger min > max", false); }
        catch (ArgumentOutOfRangeException) { Check("NextInteger min > max", true); }
    }

    static T Div<T>(T a, T b, DivisionRounding mode) where T : IBinaryInteger<T> => T.Divide(a, b, mode);
    static T Rem<T>(T a, T b, DivisionRounding mode) where T : IBinaryInteger<T> => T.Remainder(a, b, mode);
    static (T, T) DivRem<T>(T a, T b, DivisionRounding mode) where T : IBinaryInteger<T> => T.DivRem(a, b, mode);

    static void Integers()
    {
        Eq("Log10", $"{int.Log10(0)} {int.Log10(9)} {int.Log10(10)} {long.Log10(long.MaxValue)} {ulong.Log10(ulong.MaxValue)} {byte.Log10(255)}", "0 0 1 18 19 2");
        try { int.Log10(-1); Check("Log10 negative", false); }
        catch (ArgumentOutOfRangeException e) { Eq("Log10 negative", e.Message, "Non-negative number required. (Parameter 'value')"); }

        var table = new StringBuilder();
        foreach (DivisionRounding mode in Enum.GetValues<DivisionRounding>())
        {
            table.Append(mode).Append(':')
                .Append(Div(-7, 2, mode)).Append(',').Append(Rem(-7, 2, mode)).Append(',')
                .Append(Div(7, -2, mode)).Append(',').Append(Rem(7, -2, mode)).Append(',')
                .Append(Div(7u, 2u, mode)).Append(',').Append(Div(-8L, 2L, mode)).Append(' ');
        }
        Console.WriteLine(table);
        Eq("DivRem Euclidean", DivRem(-7, 2, DivisionRounding.Euclidean), (-4, 1));
        Eq("DivRem sbyte", DivRem((sbyte)-128, (sbyte)3, DivisionRounding.Floor), ((sbyte)-43, (sbyte)1));
        try { Div(1, 0, DivisionRounding.Floor); Check("Divide by zero", false); }
        catch (DivideByZeroException) { Check("Divide by zero", true); }
    }

    static T Sum<T>(IEnumerable<T> values) where T : INumber<T>
    {
        T total = T.Zero;
        foreach (T v in values) total += v;
        return total;
    }

    static T Average<T>(T[] values) where T : INumber<T> => Sum(values) / T.CreateChecked(values.Length);

    static string Shape<T>(int size) where T : IShape<T> => T.Name + T.Corners() + ":" + T.Create(size).Size;

    static T Clamp<T>(T v, T lo, T hi) where T : INumber<T> => T.Clamp(v, lo, hi);

    static void GenericMath()
    {
        Eq("Sum int", Sum(new[] { 1, 2, 3, 4 }), 10);
        Eq("Sum double", Sum(new[] { 1.5, 2.25 }), 3.75);
        Eq("Sum decimal-free long", Sum(new long[] { long.MaxValue - 1, 1 }), long.MaxValue);
        Eq("Average", Average(new[] { 2, 4, 9 }), 5);
        Eq("Average float", Average(new[] { 1f, 2f }), 1.5f);
        Eq("byte wraps", Sum(new byte[] { 200, 100 }), (byte)44);
        Eq("Clamp", Clamp(15, 0, 10) + Clamp(-3, 0, 10), 10);
        Eq("MaxValue", MaxOf<short>(), short.MaxValue);
        Eq("CreateSaturating", Saturate<byte, int>(300), (byte)255);
        Eq("CreateTruncating", Truncate<byte, int>(300), (byte)44);
        try { Checked<byte, int>(300); Check("CreateChecked overflow", false); }
        catch (OverflowException) { Check("CreateChecked overflow", true); }
        Eq("Shape square", Shape<Square>(3), "square4:3");
        Eq("Shape circle", Shape<Circle>(5), "circle0:5");
        Eq("Money", AddMoney(new[] { new Money(150), new Money(275) }), new Money(425));
        Eq("IsPow2", IsPow2(64) && !IsPow2(65), true);
        Eq("PopCount", Pop(0xF0F0u), 8u);
    }

    static T MaxOf<T>() where T : IMinMaxValue<T> => T.MaxValue;
    static T Saturate<T, TFrom>(TFrom v) where T : INumberBase<T> where TFrom : INumberBase<TFrom> => T.CreateSaturating(v);
    static T Truncate<T, TFrom>(TFrom v) where T : INumberBase<T> where TFrom : INumberBase<TFrom> => T.CreateTruncating(v);
    static T Checked<T, TFrom>(TFrom v) where T : INumberBase<T> where TFrom : INumberBase<TFrom> => T.CreateChecked(v);
    static bool IsPow2<T>(T v) where T : IBinaryInteger<T> => T.IsPow2(v);
    static T Pop<T>(T v) where T : IBinaryInteger<T> => T.PopCount(v);

    static T AddMoney<T>(T[] values) where T : IAdditionOperators<T, T, T>, IAdditiveIdentity<T, T>
    {
        T total = T.AdditiveIdentity;
        foreach (T v in values) total += v;
        return total;
    }

    // ── .NET 11 text ────────────────────────────────────────────────────────

    static string Codes(string s) => string.Join(",", s.Select(c => ((int)c).ToString("X")));

    static void Text()
    {
        Eq("ToUpperOrdinal", Codes("ßıéǅaZµſǆ".ToUpperOrdinal()), "DF,131,C9,1C4,41,5A,39C,17F,1C4");
        Eq("ToLowerOrdinal", Codes("ÀİZǅ".ToLowerOrdinal()), "E0,130,7A,1C6");
        string same = "hello";
        Eq("ToLowerOrdinal same instance", ReferenceEquals(same.ToLowerOrdinal(), same), true);
        Eq("char ordinal", $"{(int)char.ToUpperOrdinal('ı')} {(int)char.ToUpperOrdinal('q')} {(int)char.ToLowerOrdinal('İ')}", "305 81 304");
        Eq("char Equals comparison", 'a'.Equals('A', StringComparison.OrdinalIgnoreCase) && !'a'.Equals('A', StringComparison.Ordinal), true);
        Eq("StartsWith char comparison", "Hello".StartsWith('h', StringComparison.OrdinalIgnoreCase), true);
        Eq("EndsWith char comparison", "Hello".EndsWith('O', StringComparison.OrdinalIgnoreCase), true);
        Eq("IndexOf char start comparison", "Hello".IndexOf('L', 1, StringComparison.OrdinalIgnoreCase), 2);
        Eq("LastIndexOf char comparison", "Hello".LastIndexOf('L', StringComparison.OrdinalIgnoreCase), 3);
        Console.WriteLine("HELLO, world".ToLowerOrdinal());
    }

    static void Runes()
    {
        var smile = new Rune(0x1F600);
        Eq("rune lengths", $"{smile.Utf16SequenceLength} {smile.Utf8SequenceLength} {smile.IsBmp} {smile.Plane}", "2 4 False 1");
        string s = "a" + smile + "b";
        Eq("rune ToString", s.Length, 4);
        Eq("IndexOf rune", s.IndexOf(new Rune('b')), 3);
        Eq("Contains rune", s.Contains(smile), true);
        Eq("LastIndexOf rune", s.LastIndexOf(smile), 1);
        Eq("Replace rune", Codes("xax".Replace(new Rune('x'), smile)), "D83D,DE00,61,D83D,DE00");
        Eq("Trim rune", "--a--".Trim(new Rune('-')), "a");
        Eq("StartsWith rune comparison", "Abc".StartsWith(new Rune('a'), StringComparison.OrdinalIgnoreCase), true);
        Eq("IndexOf rune start", "abc".IndexOf(new Rune('c'), 1), 2);
        Eq("rune categories", $"{Rune.IsLetter(new Rune('q'))} {Rune.IsDigit(new Rune('7'))} {Rune.IsWhiteSpace(new Rune(' '))}", "True True True");
        Eq("rune casing", Rune.ToUpperInvariant(new Rune('q')).Value, 'Q');
        Eq("rune ordinal casing", Rune.ToUpperOrdinal(new Rune(0x131)).Value, 0x131);
        Eq("rune Equals comparison", new Rune('a').Equals(new Rune('A'), StringComparison.OrdinalIgnoreCase), true);
        Eq("rune compare", new Rune('a').CompareTo(new Rune('b')), -1);
        Eq("replacement char", Rune.ReplacementChar.Value, 0xFFFD);
        Eq("surrogate invalid", Rune.IsValid(0xD800), false);
        try { new Rune(0xD800); Check("rune from surrogate", false); }
        catch (ArgumentOutOfRangeException) { Check("rune from surrogate", true); }
        Span<byte> utf8 = stackalloc byte[4];
        Eq("rune utf8", smile.EncodeToUtf8(utf8) + ":" + utf8[0].ToString("X") + utf8[3].ToString("X"), "4:F080");
        Eq("GetRuneAt", Rune.GetRuneAt(s, 1).Value, 0x1F600);
    }

    static void Tuples()
    {
        var pair = (1, 2);
        Console.WriteLine(pair);
        Eq("tuple ToString", pair.ToString(), "(1, 2)");
        Eq("long tuple", (1, 2, 3, 4, 5, 6, 7, 8, 9).ToString(), "(1, 2, 3, 4, 5, 6, 7, 8, 9)");
    }
}
