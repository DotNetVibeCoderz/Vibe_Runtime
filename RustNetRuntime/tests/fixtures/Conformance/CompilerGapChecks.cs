using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

// What running Roslyn (Microsoft.CodeAnalysis.CSharp) on RustCLR needed.

// IEquatable<T>.Equals wins over Equals(object), even explicitly implemented
// and on a struct nested in a generic type (Roslyn's BinderCacheKey and
// VariableIdentifier throw from Equals(object)).
readonly struct CgKey : IEquatable<CgKey>
{
    public readonly int A;
    public CgKey(int a) { A = a; }
    public bool Equals(CgKey o) => A == o.A;
    public override bool Equals(object? o) => throw new NotSupportedException();
    public override int GetHashCode() => A;
}

class CgOuter<T>
{
    public struct Ident : IEquatable<Ident>
    {
        public int A;
        bool IEquatable<Ident>.Equals(Ident o) => A == o.A;
        public override bool Equals(object? o) => throw new InvalidOperationException();
        public override int GetHashCode() => A;
    }
}

// A generic struct constructed in place (`ldloca; call .ctor`): its `new T[]`
// must be a T[] (Roslyn's SegmentedArray<int>).
readonly struct CgSegments<T>
{
    readonly T[][] _items;
    public CgSegments(int n) { _items = new T[(n + 3) / 4][]; for (int i = 0; i < _items.Length; i++) _items[i] = new T[4]; }
    public ref T this[int i] => ref _items[i >> 2][i & 3];
    public string Kind => _items[0].GetType().Name;
}

static partial class Program
{
    static void CompilerGapChecks()
    {
        var d = new Dictionary<CgKey, int> { [new CgKey(1)] = 5 };
        var d2 = new Dictionary<CgOuter<string>.Ident, int> { [new CgOuter<string>.Ident { A = 2 }] = 6 };
        Check("IEquatable<T> before Equals(object)", d[new CgKey(1)] == 5 && d2[new CgOuter<string>.Ident { A = 2 }] == 6
            && EqualityComparer<CgKey>.Default.Equals(new CgKey(3), new CgKey(3)));

        var seg = new CgSegments<int>(8);
        seg[5] = 9; ref int r = ref seg[6]; r = 4;
        CheckStr("generic struct constructed in place", $"{seg.Kind}|{seg[5]}|{seg[6]}", "Int32[]|9|4");

        var pairs = new[] { 1, 2 }.SelectMany(x => new[] { 10, 20 }, (x, y) => x * y);
        CheckStr("SelectMany with a result selector", string.Join(",", pairs), "10,20,20,40");

        var bytes = new byte[8];
        Unsafe.WriteUnaligned(ref bytes[2], 0x11223344u);
        CheckStr("Unsafe.Read/WriteUnaligned through ref byte",
            $"{BitConverter.ToString(bytes)}|{Unsafe.ReadUnaligned<uint>(ref bytes[2]):X}", "00-00-44-33-22-11-00-00|11223344");

        ReadOnlySpan<char> text = "Hi";
        CheckStr("MemoryMarshal.AsBytes", BitConverter.ToString(MemoryMarshal.AsBytes(text).ToArray()), "48-00-69-00");

        var big = new byte[100000]; big[77777] = 9;
        CheckEq("IndexOf in a large byte span", ((ReadOnlySpan<byte>)big).IndexOf((byte)9), 77777);

        object? lazy = null;
        var made = LazyInitializer.EnsureInitialized(ref lazy, () => "made");
        CheckStr("LazyInitializer", $"{made}|{LazyInitializer.EnsureInitialized(ref lazy, () => "again")}", "made|made");

        Func<int, int, int, int, int, int, int, int, int, int, int, int> eleven = (a, b, c, e, f, g, h, i, j, k, l) => a + l;
        CheckEq("Func with eleven arguments", eleven(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2), 3);

        var box = new StrongBox<int>(4); box.Value++;
        CheckEq("StrongBox<T>", box.Value, 5);

        var spin = new SpinWait(); spin.SpinOnce();
        Check("SpinWait", spin.Count == 1 && SpinWait.SpinUntil(() => true, 10));

        var cat = CharUnicodeInfo.GetUnicodeCategory('A') == UnicodeCategory.UppercaseLetter && char.GetUnicodeCategory('7') == UnicodeCategory.DecimalDigitNumber;
        Check("Unicode categories", cat);

        var sb = new StringBuilder("ab").Append("cd");
        int chunkChars = 0;
        foreach (var chunk in sb.GetChunks()) chunkChars += chunk.Length;
        CheckEq("StringBuilder.GetChunks", chunkChars, 4);

        var g = new Guid(0x0F8FAD5B, 0x5BD9, 0x469F, 0xA1, 0x65, 0x70, 0x86, 0x77, 0x28, 0x95, 0x0E);
        Span<byte> gb = stackalloc byte[16];
        Check("Guid.TryWriteBytes", g.TryWriteBytes(gb) && gb[0] == 0x5B && gb[4] == 0xD9 && gb.ToArray().SequenceEqual(g.ToByteArray()));

        var tuple = Tuple.Create(1, "x");
        CheckStr("Tuple<T1, T2>", $"{tuple.Item1}{tuple.Item2}|{tuple}|{tuple.Equals(Tuple.Create(1, "x"))}", "1x|(1, x)|True");

        unsafe
        {
            fixed (char* p = "abc") CheckEq("fixed over a string", p[1], 'b');
        }

        var pinnedBytes = new byte[] { 7, 8, 9 };
        var pin = GCHandle.Alloc(pinnedBytes, GCHandleType.Pinned);
        unsafe { CheckEq("GCHandle.AddrOfPinnedObject", ((byte*)pin.AddrOfPinnedObject())[1], (byte)8); }
        pin.Free();

        CheckStr("CompareTo of unsigned and narrow numbers",
            $"{3u.CompareTo(4u)}|{uint.MaxValue.CompareTo(1u)}|{((ushort)5).CompareTo((ushort)5)}|{'b'.CompareTo('a') > 0}|{((short)-2).CompareTo((short)1) < 0}",
            "-1|1|0|True|True");

        Check("Assembly.EntryPoint", typeof(Program).Assembly.EntryPoint?.Name == "Main");

        var opts = new ParallelOptions { MaxDegreeOfParallelism = 2 };
        int total = 0;
        Parallel.For(0, 10, opts, n => Interlocked.Add(ref total, n));
        CheckEq("Parallel.For with ParallelOptions", total, 45);
    }
}
