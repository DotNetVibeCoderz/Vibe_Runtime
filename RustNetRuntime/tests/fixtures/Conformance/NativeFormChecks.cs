using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// What packages with a native library beside them lean on: data in the form
// native code has it, pointers kept as numbers, and pieces of large arrays.
namespace Conformance.Printed
{

static unsafe class NativeFormChecks
{
    public static void Run()
    {
        PrintedChecks.Compare("native forms", Forms, """
            6 20 32 12 13 16
            8 24 10 9
            6 7
            0100 0900000003 050000000000000004
            1 9 3 5 4
            0000000000 0
            050000000102030405066D656C61746900
            5 6 melati
            01020000000000000001000000
            3fc00000 abcd
            wrong length: ArgumentException 
            True 1
            kebun é raya
            """);
        PrintedChecks.Compare("native ints", Ints, """
            42 38 False True True 1 True 45 35
            8 28 40 40 True 0 7 15 -12
            True
            """);
        PrintedChecks.Compare("pointers as numbers", Pointers, """
            8 8 8 24 24
            True 2 0 7 50 True True 52
            True 2 5 12 45 True True 47
            True 2 3 10 47 True True 49
            True 2 0 7 50 True True 52
            True 2 0 7 50 True True 52
            2 3 True 1
            True True 2
            0 0 7
            negative: ArgumentOutOfRangeException size
            17997000 0 5999
            """);
        PrintedChecks.Compare("constant data has one address", Constants, """
            True True True True True False
            65550 keb 2 42 -1 4
            """);
        PrintedChecks.Compare("pieces of arrays", Pieces, """
            0001080706050C00
            0001000108070605
            0001080706050605
            -2 0 16 6 5
            past the source: ArgumentException 
            past the target: ArgumentException 
            negative: ArgumentOutOfRangeException srcOffset
            no source: ArgumentNullException src
            not primitive: ArgumentException src
            structs: ArgumentException array
            -2147483646 2147483650 2432 684547143393869824 1 00-80-09
            past the end: ArgumentOutOfRangeException startIndex
            too short: ArgumentException value
            before the start: ArgumentOutOfRangeException startIndex
            null: ArgumentNullException value
            4000
            b,c,,, 5
            0,2,3
            short copy: ArgumentException sourceArray
            """);
        PrintedChecks.Compare("which array goes into which", Copies, """
            +..................+++..... Boolean[]
            .+...+++++++...+...+++..... Char[]
            ..+++.+.+.++...++..+++..... SByte[]
            .+++++++++++...++..+++..... Byte[]
            ....+++.+.++...+...+++..... Int16[]
            .+..++++++++...+...+++..... UInt16[]
            ......+++.++...+...+++..... Int32[]
            ......++++++...+...+++..... UInt32[]
            ........++++.......+++..... Int64[]
            ........++++.......+++..... UInt64[]
            ..........++.......+++..... Single[]
            ...........+.......+++..... Double[]
            ............++.....+++..... IntPtr[]
            ............++.....+++..... UIntPtr[]
            ..............+....+++..... Decimal[]
            ......+++.++...+...++++.... DayOfWeek[]
            .+++++++++++...++..++++.... Small[]
            .................+.+++..... DateTime[]
            ..................++.+..... String[]
            cccccccccccccccccc+++++++++ Object[]
            cccccccccccccccccc.+++++... ValueType[]
            cccccccccccccccccc+++++.+++ IComparable[]
            ...............cc..++++.... Enum[]
            ...................++..+... Nullable`1[]
            ...................+.+..+.+ Tree[]
            ...................+.+...+. Exception[]
            ...................+.+..+.+ Palm[]
            null,2,3,null System.Int32 2,3,0,0
            4294967295,5 True -56,5 AB
            1,-,3 True System.Int32
            half way: InvalidCastException
            a True Wednesday
            ranks: RankException
            2,3,4,0 5
            negative length: ArgumentOutOfRangeException length
            negative target: ArgumentOutOfRangeException destinationIndex
            no target: ArgumentNullException destinationArray
            short target: ArgumentException destinationArray
            """);
        PrintedChecks.Compare("one comparer for several types", Comparers, """
            4 2.5 1 1 | 1 1 2.5 4
            C a b | 21 32 13 | 35 31 14 12
            2.5 1 4 | Teh kopi | 12:2 31:2
            1 1 2.5 4 | 35 31 14 12
            4 w 3 3
            """);
        PrintedChecks.Compare("negated classes ignoring case", Classes, """
            [Nama] [ama] [Nama] [$.]
            [abc] [abc] [abc] [c]
            [AbC9] [b9] [AbC] [-_C 9]
            [] [] [] []
            False True False
            """);
    }

    static void Say(object line) => PrintedChecks.Say(line);

    static void Try(string name, Action what)
    {
        try { what(); Say(name + ": ok"); }
        catch (Exception e) { Say(name + ": " + e.GetType().Name + (e is ArgumentException a ? " " + a.ParamName : "")); }
    }

    // -- forms ---------------------------------------------------------------

    struct Oid { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Id; }
    struct Named { public int A; public Oid B; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 7)] public string T; }
    [StructLayout(LayoutKind.Sequential)] class Inner { public int V = 7; public byte F = 3; public long L = 5; }
    struct Outer { public short A; public Inner I; public byte Z; }
    [StructLayout(LayoutKind.Explicit, Size = 12)] struct Either { [FieldOffset(0)] public int I; [FieldOffset(0)] public float F; [FieldOffset(8)] public ushort U; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Packed { public byte A; public long B; public bool C; }
    struct Opaque { }

    static string Bytes(IntPtr p, int n) { var b = new byte[n]; Marshal.Copy(p, b, 0, n); return Convert.ToHexString(b); }

    static void Forms()
    {
        IntPtr p = Marshal.AllocHGlobal(64);
        try
        {
            for (int i = 0; i < 64; i++) Marshal.WriteByte(p, i, (byte)i);
            Say(Marshal.SizeOf<Oid>() + " " + Marshal.SizeOf<Named>() + " " + Marshal.SizeOf<Outer>() + " " + Marshal.SizeOf<Either>() + " " + Marshal.SizeOf<Packed>() + " " + Marshal.SizeOf<Inner>());
            Say(Marshal.OffsetOf<Outer>("I") + " " + Marshal.OffsetOf<Outer>("Z") + " " + Marshal.OffsetOf<Named>("T") + " " + Marshal.OffsetOf<Packed>("C"));
            var o = Marshal.PtrToStructure<Oid>(p + 2);
            Say(o.Id.Length + " " + o.Id[5]);
            Marshal.StructureToPtr(new Outer { A = 1, I = new Inner { V = 9 }, Z = 4 }, p, false);
            Say(Bytes(p, 2) + " " + Bytes(p + 8, 5) + " " + Bytes(p + 16, 9));
            var back = Marshal.PtrToStructure<Outer>(p);
            Say(back.A + " " + back.I.V + " " + back.I.F + " " + back.I.L + " " + back.Z);
            Marshal.StructureToPtr(new Outer { Z = 9 }, p, false);
            Say(Bytes(p + 8, 5) + " " + Marshal.PtrToStructure<Outer>(p).I.V);
            Marshal.StructureToPtr(new Named { A = 5, B = new Oid { Id = new byte[] { 1, 2, 3, 4, 5, 6 } }, T = "melati putih" }, p, false);
            Say(Bytes(p, 17));
            var named = Marshal.PtrToStructure<Named>(p);
            Say(named.A + " " + named.B.Id[5] + " " + named.T);
            Marshal.StructureToPtr(new Packed { A = 1, B = 2, C = true }, p, false);
            Say(Bytes(p, Marshal.SizeOf<Packed>()));
            Marshal.StructureToPtr(new Either { F = 1.5f, U = 0xABCD }, p, false);
            Say(Marshal.ReadInt32(p).ToString("x") + " " + Marshal.ReadInt16(p, 8).ToString("x"));
            Try("wrong length", () => Marshal.StructureToPtr(new Oid { Id = new byte[2] }, Marshal.AllocHGlobal(8), false));
            Opaque* none = (Opaque*)p;
            Say(((IntPtr)none == p) + " " + sizeof(Opaque));
            Say(Marshal.PtrToStringUTF8(Marshal.StringToCoTaskMemUTF8("kebun é")) + " " + Marshal.PtrToStringUni(Marshal.StringToHGlobalUni("raya")));
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    static void Ints()
    {
        IntPtr a = 40, b = new IntPtr(2);
        Say((a + 2) + " " + (a - 2) + " " + (a == b) + " " + (a != b) + " " + (a > b) + " " + a.CompareTo(b) + " " + a.Equals((object)(IntPtr)40) + " " + IntPtr.Add(a, 5) + " " + IntPtr.Subtract(a, 5));
        Say(IntPtr.Size + " " + a.ToString("x") + " " + (long)a + " " + (int)a + " " + ((void*)a == (void*)40) + " " + IntPtr.Zero + " " + (UIntPtr)7 + " " + ((nuint)3 * 5) + " " + nint.Parse("-12"));
        object boxed = a;
        Say(boxed is nint && (nint)boxed == 40);
    }

    // -- pointers ------------------------------------------------------------

    struct Window { public byte* Next, Base; public uint Low; }

    static string Walk(Window* w, byte* src, int n)
    {
        // A compressor's window starts two bytes before its data.
        w->Next = src + n; w->Base = src - 2; w->Low = 2;
        byte* b = w->Base, start = b + w->Low;
        return (start == src) + " " + (start - b) + " " + *start + " " + b[2 + 7] + " " + (w->Next - src) + " " + (b < src) + " " + (w->Next > start) + " " + ((uint)((nuint)src - (nuint)b) + n);
    }

    static void Pointers()
    {
        Say(sizeof(void*) + " " + sizeof(int**) + " " + sizeof(delegate*<int, int>) + " " + sizeof(Window) + " " + Unsafe.SizeOf<Window>());
        Window* w = (Window*)NativeMemory.AllocZeroed((nuint)sizeof(Window));
        byte[] data = Enumerable.Range(0, 50).Select(n => (byte)n).ToArray();
        fixed (byte* p = data) { Say(Walk(w, p, 50)); Say(Walk(w, p + 5, 45)); }
        fixed (byte* p = &data[3]) Say(Walk(w, p, 47));
        byte* native = (byte*)NativeMemory.Alloc(50);
        data.AsSpan().CopyTo(new Span<byte>(native, 50));
        Say(Walk(w, native, 50));
        byte* stack = stackalloc byte[50];
        data.AsSpan().CopyTo(new Span<byte>(stack, 50));
        Say(Walk(w, stack, 50));
        int[] numbers = { 1, 2, 3 };
        fixed (int* p = &numbers[1])
        {
            int*[] some = { p, null, p + 1 };
            Say(*some[0] + " " + *some[2] + " " + (some[1] == null) + " " + (some[2] - some[0]));
        }
        void** table = stackalloc void*[4];
        table[2] = w;
        Say((table[2] == w) + " " + (table[1] == null) + " " + (&table[2] - table));
        var kept = (long*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(NativeFormChecks), 24);
        kept[2] = 7;
        Say(kept[0] + " " + kept[1] + " " + kept[2]);
        Try("negative", () => RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(NativeFormChecks), -1));
        NativeMemory.Free(native);
        NativeMemory.Free(w);
        // Thousands of blocks, known only by what another block holds.
        const int Many = 6000;
        int** all = (int**)NativeMemory.Alloc(Many, (nuint)sizeof(int*));
        for (int n = 0; n < Many; n++) { all[n] = (int*)NativeMemory.Alloc(4); *all[n] = n; }
        long sum = 0;
        for (int n = 0; n < Many; n++) sum += *all[n];
        Say(sum + " " + *all[0] + " " + *all[Many - 1]);
        for (int n = 0; n < Many; n++) NativeMemory.Free(all[n]);
        NativeMemory.Free(all);
    }

    static ReadOnlySpan<uint> Table => new uint[] { 1, 10, 100, 1000 };
    static ReadOnlySpan<byte> Text => "kebun raya"u8;
    static ReadOnlySpan<byte> One => new byte[] { 42 };
    static ReadOnlySpan<byte> Four => new byte[] { 1, 2, 3, 4 };
    static ReadOnlySpan<long> Longs => new long[] { -1 };

    static bool Same<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b) => Unsafe.AreSame(ref MemoryMarshal.GetReference(a), ref MemoryMarshal.GetReference(b));

    static void Constants()
    {
        Say(Same(Table, Table) + " " + Same(Text, Text) + " " + Same(One, One) + " " + Same(Four, Four) + " " + Same(Longs, Longs) + " " + Same(Text[2..], Text));
        // A table filled with addresses of constant data, read later.
        byte** at = stackalloc byte*[3];
        for (int n = 0; n < 3; n++) at[n] = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(Text)) + n;
        long sum = 0;
        for (int n = 0; n < 200; n++) { sum += Table[n & 3]; sum += new int[50].Length; }
        Say(sum + " " + (char)*at[0] + (char)*at[1] + (char)*at[2] + " " + (at[2] - at[0]) + " " + One[0] + " " + Longs[0] + " " + Four[3]);
    }

    // -- arrays --------------------------------------------------------------

    static void Pieces()
    {
        var ints = new[] { 0x01020304, 0x05060708, 0x090A0B0C };
        var bytes = new byte[8];
        Buffer.BlockCopy(ints, 3, bytes, 1, 6);
        Say(Convert.ToHexString(bytes));
        Buffer.BlockCopy(bytes, 0, bytes, 2, 6);
        Say(Convert.ToHexString(bytes));
        Buffer.BlockCopy(bytes, 2, bytes, 0, 6);
        Say(Convert.ToHexString(bytes));
        var doubles = new double[2];
        Buffer.BlockCopy(new[] { 1.5, -2 }, 8, doubles, 0, 8);
        Say(doubles[0] + " " + doubles[1] + " " + Buffer.ByteLength(doubles) + " " + Buffer.ByteLength(new char[3]) + " " + Buffer.ByteLength(new bool[5]));
        Try("past the source", () => Buffer.BlockCopy(ints, 8, bytes, 0, 5));
        Try("past the target", () => Buffer.BlockCopy(ints, 0, bytes, 4, 5));
        Try("negative", () => Buffer.BlockCopy(ints, -1, bytes, 0, 1));
        Try("no source", () => Buffer.BlockCopy(null, 0, bytes, 0, 1));
        Try("not primitive", () => Buffer.BlockCopy(new string[1], 0, bytes, 0, 1));
        Try("structs", () => Buffer.ByteLength(new DateTime[1]));

        var number = new byte[] { 1, 0, 0, 0, 2, 0, 0, 0x80, 9 };
        Say(BitConverter.ToInt32(number, 4) + " " + BitConverter.ToUInt32(number, 4) + " " + BitConverter.ToInt16(number, 7) + " " + BitConverter.ToInt64(number, 1) + " " + BitConverter.ToUInt16(number, 0) + " " + BitConverter.ToString(number, 6));
        Try("past the end", () => BitConverter.ToInt32(number, 9));
        Try("too short", () => BitConverter.ToInt32(number, 6));
        Try("before the start", () => BitConverter.ToInt16(number, -1));
        Try("null", () => BitConverter.ToInt32((byte[])null, 0));

        // Four bytes at a time out of four megabytes.
        var large = new byte[4 << 20];
        long sum = 0;
        for (int n = 0; n < 2000; n++)
        {
            Buffer.BlockCopy(number, 0, large, n * 2000, 9);
            sum += BitConverter.ToInt32(large, n * 2000) + Encoding.ASCII.GetString(large, n * 2000, 1).Length;
        }
        Say(sum);
        object[] objects = new string[] { "a", "b", "c" };
        var some = new object[3];
        Array.Copy(objects, 1, some, 0, 2);
        Array.Resize(ref some, 5);
        Say(string.Join(",", some) + " " + some.Length);
        long[] wide = new long[3];
        Array.Copy(new[] { 1, 2, 3 }, 1, wide, 1, 2);
        Say(string.Join(",", wide));
        Try("short copy", () => Array.Copy(new int[2], 1, wide, 0, 2));
    }

    enum Small : byte { X }
    class Tree { }
    class Palm : Tree { }

    static void Copies()
    {
        Array[] kinds = { new bool[1], new char[1], new sbyte[1], new byte[1], new short[1], new ushort[1], new int[1], new uint[1], new long[1], new ulong[1], new float[1], new double[1], new nint[1], new nuint[1], new decimal[1], new DayOfWeek[1], new Small[1], new DateTime[1], new string[1], new object[1], new ValueType[1], new IComparable[1], new Enum[1], new int?[1], new Tree[1], new Exception[1], new Palm[1] };
        foreach (Array from in kinds)
        {
            var line = "";
            foreach (Array to in kinds)
            {
                try { Array.Copy(from, to, 1); line += '+'; }
                catch (ArrayTypeMismatchException) { line += '.'; }
                catch (InvalidCastException) { line += 'c'; }
            }
            Say(line + " " + from.GetType().Name);
        }
        var objects = new object[4];
        Array.Copy(new[] { 1, 2, 3 }, 1, objects, 1, 2);
        var ints = new int[4];
        Array.Copy(objects, 1, ints, 0, 2);
        Say(string.Join(",", objects.Select(x => x ?? "null")) + " " + objects[1].GetType() + " " + string.Join(",", ints));
        var longs = new long[2];
        Array.Copy(new uint[] { uint.MaxValue, 5 }, longs, 2);
        var doubles = new double[2];
        Array.Copy(new ulong[] { ulong.MaxValue, 5 }, doubles, 2);
        var small = new sbyte[2];
        Array.Copy(new byte[] { 200, 5 }, small, 2);
        var chars = new char[2];
        Array.Copy(new byte[] { 65, 66 }, chars, 2);
        Say(string.Join(",", longs) + " " + (doubles[0] == ulong.MaxValue) + " " + string.Join(",", small) + " " + new string(chars));
        var maybe = new int?[3];
        Array.Copy(new object[] { 1, null, 3 }, maybe, 3);
        var opened = new object[3];
        maybe.CopyTo(opened, 0);
        Say(string.Join(",", maybe.Select(x => x?.ToString() ?? "-")) + " " + (opened[1] == null) + " " + opened[2].GetType());
        var strings = new string[2];
        Try("half way", () => Array.Copy(new object[] { "a", 5 }, strings, 2));
        var days = new DayOfWeek[1];
        Array.Copy(new[] { 3 }, days, 1);
        Say(strings[0] + " " + (strings[1] == null) + " " + days[0]);
        Try("ranks", () => Array.Copy(new int[2, 2], new int[4], 4));
        var grid = new int[2, 2];
        Array.Copy(new int[,] { { 1, 2 }, { 3, 4 } }, 1L, grid, 0L, 3L);
        List<int>[] lists = { new() { 5 } };
        var seen = new IList<int>[1];
        Array.Copy(lists, seen, 1);
        Say(string.Join(",", grid.Cast<int>()) + " " + seen[0][0]);
        Try("negative length", () => Array.Copy(ints, 0, ints, 0, -1));
        Try("negative target", () => Array.Copy(ints, 0, ints, -1, 1));
        Try("no target", () => Array.Copy(ints, 0, null, 0, 1));
        Try("short target", () => ints.CopyTo(new int[3], 0));
    }

    // -- comparers and patterns ----------------------------------------------

    sealed class Height : IComparable<Height> { public double V; public int CompareTo(Height o) => V.CompareTo(o.V); }
    struct Row { public int N; }

    sealed class Order : IComparer<string>, IComparer<Height>, IComparer<int>, IComparer<Row>, IEqualityComparer<string>, IEqualityComparer<Height>, IEqualityComparer<Row>
    {
        public int Compare(string a, string b) => string.CompareOrdinal(a, b);
        public int Compare(Height a, Height b) => a.V.CompareTo(b.V);
        public int Compare(int a, int b) => (a % 10).CompareTo(b % 10);
        int IComparer<Row>.Compare(Row a, Row b) => b.N.CompareTo(a.N);
        public bool Equals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(string s) => s.Length;
        public bool Equals(Height a, Height b) => a.V == b.V;
        public int GetHashCode(Height h) => (int)h.V;
        public bool Equals(Row a, Row b) => a.N / 10 == b.N / 10;
        public int GetHashCode(Row r) => r.N / 10;
    }

    static void Comparers()
    {
        var order = new Order();
        var heights = new[] { 2.5, 1, 4, 1 }.Select(v => new Height { V = v }).ToArray();
        var rows = new[] { 12, 31, 14, 35 }.Select(n => new Row { N = n }).ToArray();
        Say(string.Join(" ", heights.OrderByDescending(h => h, order).Select(h => h.V)) + " | " + string.Join(" ", heights.OrderBy(h => h, order).Select(h => h.V)));
        Say(string.Join(" ", new[] { "b", "C", "a" }.OrderBy(s => s, order)) + " | " + string.Join(" ", new[] { 21, 13, 32 }.OrderBy(n => n, order)) + " | " + string.Join(" ", rows.OrderBy(r => r, order).Select(r => r.N)));
        Say(string.Join(" ", heights.Distinct(order).Select(h => h.V)) + " | " + string.Join(" ", new[] { "Teh", "teh", "kopi" }.Distinct(order)) + " | " + string.Join(" ", rows.GroupBy(r => r, order).Select(g => g.Key.N + ":" + g.Count())));
        Array.Sort(heights, order);
        var list = new List<Row>(rows);
        list.Sort(order);
        Say(string.Join(" ", heights.Select(h => h.V)) + " | " + string.Join(" ", list.Select(r => r.N)));
        Say(heights.Max(order).V + " " + new[] { "x", null, "w" }.Where(s => s != null).Min(order) + " " + new HashSet<Height>(heights, order).Count + " " + new Dictionary<string, int>(order) { ["Teh"] = 3 }["TEH"]);
    }

    static void Classes()
    {
        foreach (var s in new[] { "$.Nama", "abc", "A-b_C 9", "" })
            Say("[" + Regex.Replace(s, "[^a-z0-9]", "", RegexOptions.IgnoreCase) + "] [" + Regex.Replace(s, "[^a-z0-9]", "") + "] [" + Regex.Replace(s, "(?i)[^A-Y-[c]]", "") + "] [" + Regex.Replace(s, "(?i)[a-y-[C]]", "") + "]");
        Say(Regex.IsMatch("É", "[^é]", RegexOptions.IgnoreCase) + " " + Regex.IsMatch("É", "[é]", RegexOptions.IgnoreCase) + " " + Regex.IsMatch("k", "(?i)[^K]"));
    }
}
}
