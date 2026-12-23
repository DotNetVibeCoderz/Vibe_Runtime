// Structs as bytes: built-in ones in stack memory, unions, packing, fixed
// buffers, pointers to variables; and arrays made from a type.
namespace Checked
{

static class LayoutChecks
{
    public static void Run()
    {
        Printed.Compare("built-in structs in stack memory", Stack.Passage.Body, """
            2024 1
            00:00:03 00:00:00
            00112233-4455-6677-8899-aabbccddeeff 00000000-0000-0000-0000-000000000000
            12.5 0
            1..^2 0..0
            ^2 0
            (3, 4) (0, 0)
            5 False
            2 1
            3 0
            07:00:00 1
            170141183460469231731687303715884105727 0
            1.5 0
            3
            2 0
            x 0
            -4 0
            8,8,16,16,8,4,16,8,4,8,16,16,2,8,12,4
            """);
        Printed.Compare("unions and packing", Unions.Passage.Body, """
            1
            40000000 0
            40000001
            4 12 6 24 8 32 12 16
            0 7060504 8 12 12
            0 4030201 6
            256 b0a0908 1716151413121110
            3020100 0 3.8204714E-37
            9
            8
            3020109 7060504 706050403020109
            103020109
            24 2 5
            55667788 11223344
            1122334400000000
            8589934593
            5
            12884901888
            12884901895
            3ff8000000000000
            """);
        Printed.Compare("fixed buffers", Fixed.Passage.Body, """
            15 40 0
            15 1
            10 10
            68 68
            21
            11
            16 10
            99
            0
            50462983
            0 4
            40
            7
            4 6
            0061
            """);
        Printed.Compare("pointers to variables", Pointers.Passage.Body, """
            7 7 True False
            9
            3FC00000
            3.1415927
            4004000000000000
            1
            1 2 3 4
            403FF01
            ABCDFF01
            -1
            342
            6
            77
            300
            8 4 6 2
            4
            18
            40490FDB 9
            12
            0
            11111111
            1111
            4 1
            3
            9000000
            255 255 0
            FFFF0000
            z
            1
            1
            A
            7
            256
            C0000000
            1
            4294967303
            100010007
            4000000100010007 8 7
            40000001FFFFFFFF
            22
            16000000
            0
            3
            1 2
            12 3 1,0,0,0,2,0,0,0,3,0,0,0
            50
            11 1065353216
            3
            65535
            False True True
            0
            A
            12
            9
            True
            """);
        Printed.Compare("arrays from their type", Grids.Passage.Body, """
            System.Int32[,]
            6
            System.Int32[,] 26
            4
            """);
        Printed.Compare("what an object is", Tested.Passage.Body, """
            False False False True False False True False False
            False False False True False False True False False
            False False False True False False True False False
            False False False True False False True False False
            System.Collections.Generic.ICollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.Int32]],System.Collections.Generic.IDictionary`2[System.Int32,System.Int32],System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.Int32]],System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.Int32]],System.Collections.Generic.IReadOnlyDictionary`2[System.Int32,System.Int32],System.Collections.ICollection,System.Collections.IDictionary,System.Collections.IEnumerable
            Names 110110000000000000000000000011001100
            Ann 000000000000001000010000000000000000
            Two 110001000000011000000000000000000000
            Cmp 000000000111100000000000000000000000
            Gen`1 110000000000000000000000000011000011
            Gen`1 100000110000000000000000000010100001
            Gen`1 000001000000000000000000000000010000
            Str 000000000001000000000000000000000000
            List`1 110110000000000000000000000000000000
            List`1 000001000000000000000000000000000000
            String[] 111110000000000000000000000000000000
            Int32[] 000001000000000000000000000000000000
            Func`1 000000000000000000000110000000000000
            Action`1 000000000000000000000001100000000000
            Func`2 000000000000000000000000001100000000
            Dog 000000000000000011000000000000000000
            """);
        Printed.Compare("bases, interfaces and patterns", Based.Passage.Body, """
            Names : System.Collections.Generic.List`1[System.String] : System.Object : System.Collections.Generic.ICollection`1[System.String] System.Collections.Generic.IEnumerable`1[System.String] System.Collections.Generic.IList`1[System.String] System.Collections.Generic.IReadOnlyCollection`1[System.String] System.Collections.Generic.IReadOnlyList`1[System.String] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Ann : System.Collections.Generic.Dictionary`2[System.String,System.Object] : System.Object : System.Collections.Generic.ICollection`1[System.Collections.Generic.KeyValuePair`2[System.String,System.Object]] System.Collections.Generic.IDictionary`2[System.String,System.Object] System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.String,System.Object]] System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.KeyValuePair`2[System.String,System.Object]] System.Collections.Generic.IReadOnlyDictionary`2[System.String,System.Object] System.Collections.ICollection System.Collections.IDictionary System.Collections.IEnumerable System.IEquatable`1[System.Int32]
            Deep : Checked.Based.Names : System.Collections.Generic.List`1[System.String] : System.Collections.Generic.ICollection`1[System.String] System.Collections.Generic.IEnumerable`1[System.String] System.Collections.Generic.IList`1[System.String] System.Collections.Generic.IReadOnlyCollection`1[System.String] System.Collections.Generic.IReadOnlyList`1[System.String] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList System.IEquatable`1[System.String]
            Deep`1 : Checked.Based.Gen2`1[System.Collections.Generic.List`1[System.Int32]] : System.Collections.Generic.List`1[System.Collections.Generic.List`1[System.Int32]] : System.Collections.Generic.ICollection`1[System.Collections.Generic.List`1[System.Int32]] System.Collections.Generic.IEnumerable`1[System.Collections.Generic.List`1[System.Int32]] System.Collections.Generic.IList`1[System.Collections.Generic.List`1[System.Int32]] System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.List`1[System.Int32]] System.Collections.Generic.IReadOnlyList`1[System.Collections.Generic.List`1[System.Int32]] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Gen2`1 : System.Collections.Generic.List`1[System.String] : System.Object : System.Collections.Generic.ICollection`1[System.String] System.Collections.Generic.IEnumerable`1[System.String] System.Collections.Generic.IList`1[System.String] System.Collections.Generic.IReadOnlyCollection`1[System.String] System.Collections.Generic.IReadOnlyList`1[System.String] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Str : System.Collections.Generic.Comparer`1[Checked.Based.Animal] : System.Object : System.Collections.Generic.IComparer`1[Checked.Based.Animal] System.Collections.IComparer
            StrEq : System.Collections.Generic.EqualityComparer`1[System.String] : System.Object : System.Collections.Generic.IEqualityComparer`1[System.String] System.Collections.IEqualityComparer
            Kc : System.Collections.ObjectModel.KeyedCollection`2[System.String,Checked.Based.Animal] : System.Collections.ObjectModel.Collection`1[Checked.Based.Animal] : System.Collections.Generic.ICollection`1[Checked.Based.Animal] System.Collections.Generic.IEnumerable`1[Checked.Based.Animal] System.Collections.Generic.IList`1[Checked.Based.Animal] System.Collections.Generic.IReadOnlyCollection`1[Checked.Based.Animal] System.Collections.Generic.IReadOnlyList`1[Checked.Based.Animal] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Ro : System.Collections.ObjectModel.ReadOnlyCollection`1[System.Int32] : System.Object : System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IList`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.Generic.IReadOnlyList`1[System.Int32] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Coll : System.Collections.ObjectModel.ObservableCollection`1[System.Int32] : System.Collections.ObjectModel.Collection`1[System.Int32] : System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IList`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.Generic.IReadOnlyList`1[System.Int32] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList System.Collections.Specialized.INotifyCollectionChanged System.ComponentModel.INotifyPropertyChanged
            List`1 : System.Object :  : System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IList`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.Generic.IReadOnlyList`1[System.Int32] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList
            Comparer`1 : System.Object :  : System.Collections.Generic.IComparer`1[System.Int32] System.Collections.IComparer
            EqualityComparer`1 : System.Object :  : System.Collections.Generic.IEqualityComparer`1[System.Int32] System.Collections.IEqualityComparer
            Two : System.Object :  : System.IComparable`1[Checked.Based.Two] System.IComparable`1[System.String] System.IEquatable`1[Checked.Based.Two] System.IEquatable`1[System.Int32]
            SortedList`2 : System.Object :  : System.Collections.Generic.ICollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IDictionary`2[System.Int32,System.String] System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyDictionary`2[System.Int32,System.String] System.Collections.ICollection System.Collections.IDictionary System.Collections.IEnumerable
            Int32[] : System.Array : System.Object : System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IList`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.Generic.IReadOnlyList`1[System.Int32] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList System.Collections.IStructuralComparable System.Collections.IStructuralEquatable System.ICloneable
            String[] : System.Array : System.Object : System.Collections.Generic.ICollection`1[System.String] System.Collections.Generic.IEnumerable`1[System.String] System.Collections.Generic.IList`1[System.String] System.Collections.Generic.IReadOnlyCollection`1[System.String] System.Collections.Generic.IReadOnlyList`1[System.String] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList System.Collections.IStructuralComparable System.Collections.IStructuralEquatable System.ICloneable
            Dictionary`2 : System.Object :  : System.Collections.Generic.ICollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IDictionary`2[System.Int32,System.String] System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyDictionary`2[System.Int32,System.String] System.Collections.ICollection System.Collections.IDictionary System.Collections.IEnumerable
            100100000000000100000
            100100000000000001000
            100000001000000000000
            000000000000000000010
            100100110000000001100
            000000000000000000000
            100100001000000001000
            110000000100000000000
            100000010000000000001
            110000000100000000000
            001001000001000000000
            001001000001000000000
            000000000001000000000
            000000000000100000000
            000000000000100000000
            000000000000010000000
            000000000000010000000
            000000000000001000000
            001001000000000000000
            1101 0000 1000 1011 0000 1101 1101
            no
            Unable to cast object of type 'System.Int32[]' to type 'System.Collections.Generic.IList`1[System.String]'.
            3 2 3
            strings 1
            """);
        Printed.Compare("what interfaces derive from", Derived.Passage.Body, """
            IList`1: System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.IEnumerable
            ICollection`1: System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.IEnumerable
            IReadOnlyList`1: System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.IEnumerable
            IReadOnlyCollection`1: System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.IEnumerable
            IReadOnlySet`1: System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.Generic.IReadOnlyCollection`1[System.Int32] System.Collections.IEnumerable
            ISet`1: System.Collections.Generic.ICollection`1[System.Int32] System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.IEnumerable
            IDictionary`2: System.Collections.Generic.ICollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.IEnumerable
            IReadOnlyDictionary`2: System.Collections.Generic.IEnumerable`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyCollection`1[System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]] System.Collections.IEnumerable
            IGrouping`2: System.Collections.Generic.IEnumerable`1[System.String] System.Collections.IEnumerable
            ILookup`2: System.Collections.Generic.IEnumerable`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.IEnumerable
            IOrderedEnumerable`1: System.Collections.Generic.IEnumerable`1[System.Int32] System.Collections.IEnumerable
            IEnumerator`1: System.Collections.IEnumerator System.IDisposable
            IEnumerable`1: System.Collections.IEnumerable
            IList: System.Collections.ICollection System.Collections.IEnumerable
            IDictionary: System.Collections.ICollection System.Collections.IEnumerable
            ICollection: System.Collections.IEnumerable
            IDictionaryEnumerator: System.Collections.IEnumerator
            IComparer`1:
            IGrouping`2[]: System.Collections.Generic.ICollection`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.Generic.IEnumerable`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.Generic.IList`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyCollection`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.Generic.IReadOnlyList`1[System.Linq.IGrouping`2[System.Int32,System.String]] System.Collections.ICollection System.Collections.IEnumerable System.Collections.IList System.Collections.IStructuralComparable System.Collections.IStructuralEquatable System.ICloneable
            IDictionary`2 1010000100000
            IReadOnlyDictionary`2 1010000010000
            IGrouping`2 1100010000010
            ILookup`2 1101100000100
            IOrderedEnumerable`1 1100010000000
            IEnumerator`1 0000000001000
            Dictionary`2 1010000110000
            List`1 1101100000000
            IList`1 1100100000000
            True True False True True True True
            """);
        Printed.Compare("utf-7 and small members", Seven.Passage.Body, """
            Hi Mom -+Jjo--+ACE- 19 19 True 11 35 19
            Hi Mom -+Jjo--! 15 15 True 11 35 15
            A+ImIDkQ-. 10 10 True 4 14 10
            A+ImIDkQ-. 10 10 True 4 14 10
            +ZeVnLIqe- 10 10 True 3 11 10
            +ZeVnLIqe- 10 10 True 3 11 10
            Item 3 is +AKM-1. 17 17 True 13 41 17
            Item 3 is +AKM-1. 17 17 True 13 41 17
            1 +- 1 +AD0- 2 14 14 True 9 29 14
            1 +- 1 = 2 10 10 True 9 29 10
            +- 2 2 True 1 5 2
            +- 2 2 True 1 5 2
            - 1 1 True 1 5 1
            - 1 1 True 1 5 1
             0 0 True 0 2 1
             0 0 True 0 2 1
            a+AOk-b 7 7 True 3 11 7
            a+AOk-b 7 7 True 3 11 7
            a+AOk--b 8 8 True 4 14 8
            a+AOk--b 8 8 True 4 14 8
            +AOkAKw- 8 8 True 2 8 8
            +AOkAKw- 8 8 True 2 8 8
            +2D3eAA- ok 11 11 True 5 17 11
            +2D3eAA- ok 11 11 True 5 17 11
            +AH4AXA- 8 8 True 2 8 8
            +AH4AXA- 8 8 True 2 8 8
            +AHs-x+AH0- 11 11 True 3 11 11
            {x} 3 3 True 3 11 3
            +AOkA6QDp-/ 11 11 True 4 14 11
            +AOkA6QDp-/ 11 11 True 4 14 11
            +AAA- 5 5 True 1 5 5
            +AAA- 5 5 True 1 5 5
            a+AOk- b 8 8 True 4 14 8
            a+AOk- b 8 8 True 4 14 8
            +AOkAIQ- 8 8 True 2 8 8
            +AOk-! 6 6 True 2 8 6
            1:
            2:2B
            4:E9
            5:E9
            5:E9
            3:
            2:21
            7:61,E9,21,62
            6:E9
            1:80
            9:E9,E9,E9
            8:D83D,DE00
            utf-7 65000 Unicode (UTF-7) utf-7 utf-7 True False False 0 1200
            Ambiguous match found.
            iTrueTrueTrue
            True
            caf+AOk- +ZeVnLA-
            7
            """);
        Printed.Compare("structs on pool threads and a collection", Cells.Passage.Body, """
            0 11200 2000
            1 11200 2000
            2 11200 2000
            3 11200 2000
            """);
        Printed.Compare("structs made in their variable, boxed numbers", Made.Passage.Body, """
            7:12/24/2026 00:00:00
            7:12/24/2026 00:00:00
            7:01:02:03
            7:01:02:03
            7:-1.5
            7:-1.5
            7:00000000-0000-0000-0000-000000000005
            7:00000000-0000-0000-0000-000000000005
            7:[1, x]
            7:[1, x]
            System.Collections.Generic.KeyValuePair`2[System.Int32,System.String]
            7:2026
            7:1
            7:<1, 2, 3>
            7:<1, 2, 3>
            7:5
            7:5
            7:2
            7:1
            7:3
            7:4
            7:1
            7:2
            7:77
            7:77
            7:2024
            7:1
            7:0
            3.1415927
            0.10.20.3-0NaN1E+101.5E-07-57-3655350.1200xTrue5429496729518446744073709551615
            0.1    0.1 0.2    0.2 0.3    0.3 -0     -0 NaN    NaN 1E+10  1E+10 1.5E-07 1.5E-07 -5     -5 7      7 -3     -3 65535  65535 0.1    0.1 200    200 x      x True   True 5      5 4294967295 4294967295 18446744073709551615 18446744073709551615
            0.70.10.10.1 0.30.1,0.2,0.3,-0,NaN,1E+10,1.5E-07,-5,7,-3,65535,0.1,200,x,True,5,4294967295,184467440737095516150.1
            (0.1, 0.2)
            { F = 0.1, H = 0.3 }
            R { F = 0.1, H = 0.3 }
            [0.1, 0.2]
            0.1
            0.10.1
            0.1 0.2
            5 -5 5 4 -2147483648 5 -3 -3 200 65535 7 7864440 1 0 1036831949 0 0 -1507852285 0 0 2146435072 65551 65551 -2147483528 13517 -877229275 -1424705656 572662306 5 4 738886 -1454705656 3 270548991 200
            4 1036831949 -1507852285 7864440 -3 65551 -877229275 -1424705656 0
            """);
    }
}

namespace Stack
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    static class Passage
    {
        internal static void Body()
        {
            Span<DateTime> a = stackalloc DateTime[2]; a[1] = new DateTime(2024, 1, 2); Printed.Say(a[1].Year + " " + a[0].Year);
            Span<TimeSpan> b = stackalloc TimeSpan[2]; b[1] = TimeSpan.FromSeconds(3); Printed.Say(b[1] + " " + b[0]);
            Span<Guid> c = stackalloc Guid[2]; c[1] = new Guid("00112233-4455-6677-8899-aabbccddeeff"); Printed.Say(c[1] + " " + c[0]);
            Span<decimal> d = stackalloc decimal[2]; d[1] = 12.5m; Printed.Say(d[1] + " " + d[0]);
            Span<Range> e = stackalloc Range[2]; e[1] = 1..^2; Printed.Say(e[1] + " " + e[0]);
            Span<Index> f = stackalloc Index[2]; f[1] = ^2; Printed.Say(f[1] + " " + f[0]);
            Span<(int, long)> g = stackalloc (int, long)[2]; g[1] = (3, 4); Printed.Say(g[1] + " " + g[0]);
            Span<int?> h = stackalloc int?[2]; h[1] = 5; Printed.Say(h[1] + " " + h[0].HasValue);
            Span<DateOnly> i = stackalloc DateOnly[2]; i[1] = new DateOnly(2024, 1, 2); Printed.Say(i[1].DayOfYear + " " + i[0].Year);
            Span<TimeOnly> j = stackalloc TimeOnly[2]; j[1] = new TimeOnly(3, 4); Printed.Say(j[1].Hour + " " + j[0].Hour);
            Span<DateTimeOffset> k = stackalloc DateTimeOffset[2]; k[1] = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.FromHours(7)); Printed.Say(k[1].Offset + " " + k[0].Year);
            Span<Int128> l = stackalloc Int128[2]; l[1] = Int128.MaxValue; Printed.Say(l[1] + " " + l[0]);
            Span<Half> m = stackalloc Half[2]; m[1] = (Half)1.5; Printed.Say(m[1] + " " + m[0]);
            Span<P<short>> n = stackalloc P<short>[2]; n[1] = new P<short> { A = 1, B = 2 }; Printed.Say(n[1].A + n[1].B + n[0].A);
            Span<System.Numerics.Vector3> o = stackalloc System.Numerics.Vector3[2]; o[1] = new(1, 2, 3); Printed.Say(o[1].Y + " " + o[0].Y);
            Span<System.Text.Rune> q = stackalloc System.Text.Rune[2]; q[1] = new('x'); Printed.Say(q[1] + " " + q[0].Value);
            Span<nint> r = stackalloc nint[2]; r[1] = -4; Printed.Say(r[1] + " " + r[0]);
            Printed.Say(string.Join(",", Unsafe.SizeOf<DateTime>(), Unsafe.SizeOf<TimeSpan>(), Unsafe.SizeOf<Guid>(), Unsafe.SizeOf<decimal>(), Unsafe.SizeOf<Range>(), Unsafe.SizeOf<Index>(), Unsafe.SizeOf<(int, long)>(), Unsafe.SizeOf<int?>(), Unsafe.SizeOf<DateOnly>(), Unsafe.SizeOf<TimeOnly>(), Unsafe.SizeOf<DateTimeOffset>(), Unsafe.SizeOf<Int128>(), Unsafe.SizeOf<Half>(), Unsafe.SizeOf<P<short>>(), Unsafe.SizeOf<System.Numerics.Vector3>(), Unsafe.SizeOf<System.Text.Rune>()));
        }
    }

    struct P<T> { public T A; public int B; }
}

namespace Unions
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    static unsafe class Passage
    {
        internal static void Body()
        {
            U u = default; u.I = 0x3F800000; Printed.Say(u.F); u.F = 2f; Printed.Say(u.I.ToString("x") + " " + u.B); u.B = 1; Printed.Say(u.I.ToString("x"));
            Printed.Say(Unsafe.SizeOf<U>() + " " + Unsafe.SizeOf<Pad>() + " " + Unsafe.SizeOf<Tight>() + " " + Unsafe.SizeOf<Nest>() + " " + Unsafe.SizeOf<Two>() + " " + Unsafe.SizeOf<Big>() + " " + Marshal.SizeOf<Pad>() + " " + Unsafe.SizeOf<Au>());
            unsafe {
                byte* p = stackalloc byte[64]; for (int i = 0; i < 64; i++) p[i] = (byte)i; Pad* q = (Pad*)p; Printed.Say(q->A + " " + q->B.ToString("x") + " " + q->C + " " + q[1].A + " " + sizeof(Pad)); Tight* t = (Tight*)p; Printed.Say(t->A + " " + t->B.ToString("x") + " " + t[1].A); Nest* n = (Nest*)p; Printed.Say(n->X + " " + n->P.B.ToString("x") + " " + n->L.ToString("x"));
                U* w = (U*)p; Printed.Say(w->I.ToString("x") + " " + w->B + " " + w->F); w->B = 9; Printed.Say(p[0]); Big* b = (Big*)p; Printed.Say(b->Y); Two* o = (Two*)p; Printed.Say(o->Lo.ToString("x") + " " + o->Hi.ToString("x") + " " + o->All.ToString("x")); o->Hi = 1; Printed.Say(o->All.ToString("x"));
            }
            var a = new Pad[2]; a[1].B = 5; a[1].A = 2; var bytes = MemoryMarshal.AsBytes(a.AsSpan()); Printed.Say(bytes.Length + " " + bytes[12] + " " + bytes[16]); var two = new Two { All = 0x1122334455667788 }; Printed.Say(two.Lo.ToString("x") + " " + two.Hi.ToString("x")); two.Lo = 0; Printed.Say(two.All.ToString("x")); Printed.Say(new Two { Lo = 1, Hi = 2 }.All);
            var arr = new Two[2]; arr[1].All = 5; Printed.Say(arr[1].Lo); var h = new Holder { T = { Hi = 3 } }; Printed.Say(h.T.All); ref int rr = ref h.T.Lo; rr = 7; Printed.Say(h.T.All); Printed.Say(Conv.ToInt(1.5).ToString("x"));
        }
    }

    [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public int I; [FieldOffset(0)] public float F; [FieldOffset(0)] public byte B; }
    struct Pad { public byte A; public int B; public byte C; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Tight { public byte A; public int B; public byte C; }
    struct Nest { public short X; public Pad P; public long L; }
    [StructLayout(LayoutKind.Explicit)] struct Two { [FieldOffset(0)] public int Lo; [FieldOffset(4)] public int Hi; [FieldOffset(0)] public long All; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] struct Big { [FieldOffset(8)] public byte Y; }
    [StructLayout(LayoutKind.Auto)] struct Au { public byte A; public long B; public byte C; }
    class Holder { public Two T; }
    [StructLayout(LayoutKind.Explicit)] struct Conv { [FieldOffset(0)] double d; [FieldOffset(0)] long l; public static long ToInt(double x) { Conv c = default; c.d = x; return c.l; } }
}

namespace Fixed
{
    using System;
    using System.Runtime.InteropServices;
    using System.Runtime.CompilerServices;

    static unsafe class Passage
    {
        internal static void Body()
        {
            unsafe {
             var h = new Holder(); h.Set(3, 7); h.Set(9, 40); h.Or(3, 8); Printed.Say(h.Get(3) + " " + h.Get(9) + " " + h.Get(0)); var c = h; c.Set(3, 1); Printed.Say(h.Get(3) + " " + c.Get(3));
             var o = new Obj(); o.H.Set(2, 5); o.H.Set(2, o.H.Get(2) * 2); Printed.Say(o.H.Get(2) + " " + o.Sum()); Printed.Say(sizeof(Holder) + " " + Unsafe.SizeOf<Holder>());
             fixed (uint* p = o.H.Bits) { p[1] = 11; Printed.Say(p[1] + p[2]); } Printed.Say(o.H.Get(1)); var s = o.H.All(); Printed.Say(s.Length + " " + s[2]); s[0] = 99; Printed.Say(o.H.Get(0)); s.Clear(); Printed.Say(o.Sum());
             var b = new Bytes(); for (int i = 0; i < 8; i++) b.B[i] = (byte)i; Printed.Say(b.B[7] + *(int*)b.B); var arr = new Holder[2]; arr[1].Set(4, 4); Printed.Say(arr[0].Get(4) + " " + arr[1].Get(4)); var ro = new RO(h); Printed.Say(ro.Get(9));
             var i4 = new Four(); i4[2] = 6; i4[3]++; Printed.Say(i4[2] + i4[3]); Span<int> si = i4; Printed.Say(si.Length + " " + si[2]); foreach (var x in i4) Printed.Put(x); Printed.Say();
            }
        }
    }

    unsafe struct Holder { public fixed uint Bits[16]; public int After; public void Set(int i, uint v) { Bits[i] = v; } public void Or(int i, uint v) { Bits[i] |= v; } public readonly uint Get(int i) => Bits[i]; public Span<uint> All() => MemoryMarshal.CreateSpan(ref Bits[0], 16); }
    unsafe struct Bytes { public fixed byte B[8]; }
    class Obj { public Holder H; public uint Sum() { uint t = 0; for (int i = 0; i < 16; i++) t += H.Get(i); return t; } }
    readonly struct RO { readonly Holder h; public RO(Holder x) { h = x; } public uint Get(int i) => h.Get(i); }
    [InlineArray(4)] struct Four { int e; }
}

namespace Pointers
{
    using System;
    using System.Runtime.InteropServices;
    using System.Runtime.CompilerServices;
    using System.Threading;

    static unsafe class Passage
    {
        internal static void Body()
        {
            unsafe {
             int x = 5; int* p = &x; *p = 6; (*p)++; Printed.Say(x + " " + *p + " " + (p != null) + " " + (p == null)); x = 9; Printed.Say(*p);
             float f = 1.5f; Printed.Say((*(int*)&f).ToString("X")); int bits = 0x40490FDB; Printed.Say(*(float*)&bits); double d = 2.5; Printed.Say((*(long*)&d).ToString("X")); *(ulong*)&d = 0x3FF0000000000000; Printed.Say(d);
             int n = 0x04030201; byte* b = (byte*)&n; for (int i = 0; i < 4; i++) Printed.Put(b[i] + " "); Printed.Say(); b[1] = 0xFF; Printed.Say(n.ToString("X")); ushort* s = (ushort*)&n; s[1] = 0xABCD; Printed.Say(n.ToString("X")); Printed.Say(((sbyte*)&n)[1]);
             var pt = new P { X = 1, Y = 2, Z = 300 }; P* pp = &pt; pp->Y = 20; Printed.Say(pp->X + pp->Y + pp->Sum()); pp->Add(5); Printed.Say(pt.X); int* px = &pp->X; px[1] = 77; Printed.Say(pt.Y); Printed.Say(*(short*)((byte*)pp + 8));
             var ps = new P[3]; fixed (P* q = ps) { q[1].X = 4; (q + 2)->Y = 6; q->Z = 8; for (P* e = q; e < q + 3; e++) Printed.Put(e->Sum() + " "); Printed.Say((q + 2) - q); int* raw = (int*)q; Printed.Say(raw[3]); } Printed.Say(ps[1].X + ps[2].Y + ps[0].Z);
             Swap(&x, &bits); Printed.Say(x.ToString("X") + " " + bits); int** pq = &p; **pq = 12; Printed.Say(x); Fill((byte*)&d, 8, 0); Printed.Say(d); Unsafe.InitBlock(&n, 0x11, 4); Printed.Say(n.ToString("X")); int copy; Buffer.MemoryCopy(&n, &copy, 4, 2); Printed.Say(copy.ToString("X"));
             var h = new Holder(); fixed (int* a = &h.A) { *a = 3; } fixed (byte* c = h.Data) { *(int*)(c + 4) = 0x01020304; Printed.Say(c[4] + " " + c[7]); } Printed.Say(h.A);
             var o = new Fix(); o.B[3] = 9; int* bi = (int*)o.B; Printed.Say(bi[0].ToString("X")); *(long*)(o.B + 8) = -1; Printed.Say(o.B[8] + " " + o.B[15] + " " + o.B[7]); int* mid = (int*)(o.B + 6); Printed.Say(mid->ToString("X"));
             decimal m = 1.25m; char ch = 'A'; char* cp = &ch; *cp = 'z'; Printed.Say(ch); bool t = true; Printed.Say(*(byte*)&t); E en = E.B; Printed.Say(*(int*)&en); *(int*)&en = 0; Printed.Say(en); Guid g = new Guid("00112233-4455-6677-8899-aabbccddeeff"); nint np = 5; nint* npp = &np; *npp += 2; Printed.Say(np); long big = 1L << 40; int* hi = (int*)&big + 1; Printed.Say(*hi);
            }
            {
             float f = -2f; Printed.Say(Unsafe.As<float, uint>(ref f).ToString("X")); Unsafe.As<float, int>(ref f) = 0x3F800000; Printed.Say(f); long l = 0; Unsafe.As<long, int>(ref l) = 7; Unsafe.Add(ref Unsafe.As<long, int>(ref l), 1) = 1; Printed.Say(l); ref byte lb = ref Unsafe.As<long, byte>(ref l); Unsafe.Add(ref lb, 2) = 1; Printed.Say(l.ToString("X"));
             var sp = MemoryMarshal.CreateSpan(ref lb, 8); sp[7] = 0x40; Printed.Say(l.ToString("X") + " " + sp.Length + " " + sp.IndexOf((byte)0x40)); var ints = MemoryMarshal.Cast<byte, int>(sp); ints[0] = -1; Printed.Say(l.ToString("X")); int v = 10; var one = new Span<int>(ref v); one[0]++; one.Fill(one[0] * 2); Printed.Say(v); var by = MemoryMarshal.AsBytes(one); by.Reverse(); Printed.Say(v.ToString("X")); Printed.Say(MemoryMarshal.Read<short>(by)); MemoryMarshal.Write(by, 3); Printed.Say(v);
             var p = new P { X = 1, Y = 2, Z = 3 }; Printed.Say(Unsafe.As<P, int>(ref p) + " " + Unsafe.Add(ref Unsafe.As<P, int>(ref p), 1)); var pb = MemoryMarshal.AsBytes(new Span<P>(ref p)); Printed.Say(pb.Length + " " + pb[8] + " " + string.Join(",", pb.ToArray())); pb[4] = 50; Printed.Say(p.Y); Printed.Say(Get<int>(5) + Get<long>(6L) + " " + Get<float>(1f)); Printed.Say(Unsafe.ReadUnaligned<short>(ref Unsafe.As<int, byte>(ref v))); Unsafe.WriteUnaligned(ref Unsafe.As<int, byte>(ref v), (short)-1); Printed.Say(v);
             Printed.Say(RuntimeHelpers.IsReferenceOrContainsReferences<P>() + " " + RuntimeHelpers.IsReferenceOrContainsReferences<string>() + " " + RuntimeHelpers.IsReferenceOrContainsReferences<(int, string)>()); Printed.Say(Unsafe.ByteOffset(ref p.X, ref p.X)); E e = E.B; Interlocked.Exchange(ref Unsafe.As<E, int>(ref e), 0); Printed.Say(e); var arr = new P[2]; arr[1].X = 6; Printed.Say(Unsafe.Add(ref arr[0], 1).X + MemoryMarshal.Cast<P, int>(arr)[3]); MemoryMarshal.AsBytes(arr.AsSpan())[12] = 9; Printed.Say(arr[1].X); ref int nul = ref Unsafe.NullRef<int>(); Printed.Say(Unsafe.IsNullRef(ref nul));
            }
            static unsafe void Swap(int* a, int* b) { int t = *a; *a = *b; *b = t; } static unsafe void Fill(byte* p, int n, byte v) { while (n-- > 0) *p++ = v; }
            static long Get<T>(T v) => typeof(T) == typeof(int) ? Unsafe.As<T, int>(ref v) : typeof(T) == typeof(long) ? Unsafe.As<T, long>(ref v) : typeof(T) == typeof(float) ? Unsafe.As<T, int>(ref v) : -1;
        }
    }

    enum E { A, B } struct P { public int X, Y, Z; public int Sum() => X + Y + Z; public void Add(int n) { X += n; } } class Holder { public int A; public byte[] Data = new byte[16]; } unsafe struct Fix { public fixed byte B[16]; }
}

namespace Grids
{
    using System;

    static class Passage
    {
        internal static void Body()
        {
             var x = Activator.CreateInstance(typeof(int[,]), 2, 3); Printed.Say(x.GetType()); Printed.Say(((int[,])x).Length); var y = Array.CreateInstance(typeof(int), new[] { 2, 3 }); Printed.Say(y.GetType() + " " + y.Rank + ((int[,])y).Length); Printed.Say(((string[])Array.CreateInstance(typeof(string), 4)).Length);
        }
    }
}

namespace Tested
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Concurrent;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            object o = new SortedList<int, int>(), c = new ConcurrentDictionary<int, int>(), d = new Dictionary<int, int>(), e = new My();
            foreach (var x in new[] { o, c, d, e }) { Printed.Say((x is IEnumerable<object>) + " " + typeof(IEnumerable<object>).IsInstanceOfType(x) + " " + typeof(IEnumerable<object>).IsAssignableFrom(x.GetType()) + " " + (x is IEnumerable<KeyValuePair<int, int>>) + " " + (x is IEnumerable<KeyValuePair<int, string>>) + " " + (x is IEnumerable<int>) + " " + (x is ICollection<KeyValuePair<int, int>>) + " " + (x is ICollection<KeyValuePair<object, int>>) + " " + typeof(IEnumerable<KeyValuePair<int, string>>).IsInstanceOfType(x)); }
            Printed.Say(string.Join(",", o.GetType().GetInterfaces().Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal)));
            foreach (object x in new object[] { new Names(), new Ann(), new Two(), new Cmp(), new Gen<string>(), new Gen<Dog>(), new Gen<int>(), new Str(), new List<string>(), new List<int>(), new string[1], new int[1], (Func<string>)(() => ""), (Action<object>)(_ => { }), (Func<object, string>)(_ => ""), new Dog() }) {
             Printed.Say(x.GetType().Name + " " + B(x is IEnumerable<object>, x is IEnumerable<string>, x is IList<object>, x is IList<string>, x is IReadOnlyList<object>, x is IEnumerable<int>, x is IEnumerable<Animal>, x is IEnumerable<Dog>, x is ICollection<Dog>, x is IComparer<string>, x is IComparer<object>, x is IComparer<Dog>, x is IComparer<int>, x is IEquatable<Two>, x is IEquatable<Dog>, x is IEquatable<int>, x is IComparable<Dog>, x is IComparable<Animal>, x is IComparable<int>, x is IDictionary<string, object>, x is IDictionary<string, string>, x is Func<object>, x is Func<string>, x is Action<string>, x is Action<object>, x is Action<int>, x is Func<string, object>, x is Func<object, string>, x is IGet<object>, x is IGet<string>, x is IGet<Animal>, x is IGet<int>, x is IPut<string>, x is IPut<object>, x is IObserver<string>, x is IObservable<object>)); }
            static string B(params bool[] b) => string.Concat(b.Select(x => x ? '1' : '0'));
        }
    }

    interface IGet<out T> { } interface IPut<in T> { } class Animal : IComparable<Animal> { public int CompareTo(Animal a) => 0; } class Dog : Animal { }
    class Names : List<string>, IGet<string>, IPut<object> { } class Ann : Dictionary<string, object>, IEquatable<Dog> { public bool Equals(Dog d) => false; }
    class Two : IEquatable<Two>, IEquatable<Dog>, IEnumerable<string>, IEnumerable<int> { public bool Equals(Two t) => true; public bool Equals(Dog t) => true; IEnumerator<int> IEnumerable<int>.GetEnumerator() { yield break; } IEnumerator<string> IEnumerable<string>.GetEnumerator() { yield break; } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; }
    class Cmp : IComparer<object>, IComparer<int> { public int Compare(object a, object b) => 0; public int Compare(int a, int b) => 0; }
    class Gen<T> : IEnumerable<T>, IGet<T>, IObserver<T>, IObservable<T> { public IEnumerator<T> GetEnumerator() { yield break; } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; public void OnCompleted() { } public void OnError(Exception e) { } public void OnNext(T t) { } public IDisposable Subscribe(IObserver<T> o) => null; }
    class Str : Comparer<Animal> { public override int Compare(Animal a, Animal b) => 0; }
    class My : List<KeyValuePair<int, int>> { }
}

namespace Based
{
    using System;
    using System.Linq;
    using System.Collections.Generic;
    using System.Collections;
    using System.Collections.ObjectModel;

    static class Passage
    {
        internal static void Body()
        {
            foreach (var t in new[] { typeof(Names), typeof(Ann), typeof(Deep), typeof(Deep<int>), typeof(Gen2<string>), typeof(Str), typeof(StrEq), typeof(Kc), typeof(Ro), typeof(Coll), typeof(List<int>), typeof(Comparer<int>), typeof(EqualityComparer<int>), typeof(Two), typeof(SortedList<int, string>), typeof(int[]), typeof(string[]), typeof(Dictionary<int, string>) }) {
              Printed.Say(t.Name + " : " + t.BaseType + " : " + (t.BaseType?.BaseType) + " : " + string.Join(" ", t.GetInterfaces().Where(i => !i.Name.StartsWith("ISer") && !i.Name.StartsWith("IDes")).Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal))); }
            object[] os = { new List<object> { 1 }, new object[] { "a" }, new List<Animal>(), new Dictionary<string, object>(), new int[2][], new string[2, 2], new Animal[1], Enumerable.Range(1, 3).Select(x => x.ToString()), new List<int> { 1 }.GroupBy(x => x), new HashSet<string>(), Enumerable.Empty<int>(), new[] { DayOfWeek.Monday }, new List<DayOfWeek>(), new List<int?>(), new int?[1], new List<(int, string)>(), new[] { (1, "a") }, "text", new ArraySegment<int>(new int[2]) };
            foreach (var x in os) Printed.Say(string.Concat(new[] { x is IEnumerable<object>, x is IEnumerable<string>, x is IEnumerable<int>, x is IList<object>, x is IList<string>, x is IList<int>, x is IEnumerable<int[]>, x is IEnumerable<IEnumerable<int>>, x is IEnumerable<Animal>, x is IEnumerable<IComparable>, x is IEnumerable<Enum>, x is IEnumerable<DayOfWeek>, x is IEnumerable<int?>, x is IEnumerable<(int, string)>, x is IEnumerable<char>, x is List<object>, x is List<int>, x is object[], x is int[][], x is IEnumerable<KeyValuePair<string, object>>, x is IEnumerable<IGrouping<int, int>> }.Select(b => b ? '1' : '0')));
            Printed.Say(Test<string>(new Names()) + Test<int>(new Names()) + Test<object>(new Names()) + Test<string>(new[] { "a" }) + Test<int>(new[] { "a" }) + Test<int>(new List<int>()) + Test<string>(new Gen2<string>()));
            try { var bad = (object)new Names(); Printed.Say("no"); } catch (InvalidCastException e) { Printed.Say(e.Message.Split(',')[0]); }
            try { var bad = (IList<string>)(object)new int[1]; Printed.Say("no"); } catch (InvalidCastException e) { Printed.Say(e.Message.Split(',')[0]); }
            IEnumerable src = new object[] { new Names(), new[] { "x" }, new int[1], new List<string>(), new List<int>() }; Printed.Say(src.OfType<IEnumerable<string>>().Count() + " " + src.OfType<IList<int>>().Count() + " " + src.OfType<IEnumerable<object>>().Count());
            object n = new Names { "q" }; Printed.Say(n switch { IEnumerable<int> => "ints", List<object> => "objects", IList<string> s => "strings " + s.Count, _ => "?" });
            static string Test<T>(object o) => (o is IEnumerable<T> ? "1" : "0") + (o is List<T> ? "1" : "0") + (o is T[] ? "1" : "0") + (o as ICollection<T> != null ? "1" : "0") + " ";
        }
    }

    class Animal { } class Names : List<string> { } class Ann : Dictionary<string, object>, IEquatable<int> { public bool Equals(int d) => false; }
    class Deep : Names, IEquatable<string> { public bool Equals(string d) => false; } class Deep<T> : Gen2<List<T>> { } class Gen2<T> : List<T> { }
    class Str : Comparer<Animal> { public override int Compare(Animal a, Animal b) => 0; } class StrEq : EqualityComparer<string> { public override bool Equals(string a, string b) => true; public override int GetHashCode(string s) => 0; }
    class Kc : KeyedCollection<string, Animal> { protected override string GetKeyForItem(Animal a) => ""; } class Ro : ReadOnlyCollection<int> { public Ro() : base(new int[0]) { } } class Coll : ObservableCollection<int> { }
    class Two : IEquatable<Two>, IEquatable<int>, IComparable<Two>, IComparable<string> { public bool Equals(Two t) => true; public bool Equals(int t) => true; public int CompareTo(Two t) => 0; public int CompareTo(string t) => 0; }
}

namespace Derived
{
    using System;
    using System.Linq;
    using System.Collections.Generic;
    using System.Collections;

    static class Passage
    {
        internal static void Body()
        {
            foreach (var t in new[] { typeof(IList<int>), typeof(ICollection<int>), typeof(IReadOnlyList<int>), typeof(IReadOnlyCollection<int>), typeof(IReadOnlySet<int>), typeof(ISet<int>), typeof(IDictionary<int, string>), typeof(IReadOnlyDictionary<int, string>), typeof(IGrouping<int, string>), typeof(ILookup<int, string>), typeof(IOrderedEnumerable<int>), typeof(IEnumerator<int>), typeof(IEnumerable<int>), typeof(IList), typeof(IDictionary), typeof(ICollection), typeof(IDictionaryEnumerator), typeof(IComparer<int>), typeof(IGrouping<int, string>[]) }) Printed.Say(t.Name + ": " + string.Join(" ", t.GetInterfaces().Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal)));
            Type[] ts = { typeof(IEnumerable), typeof(IEnumerable<object>), typeof(IEnumerable<KeyValuePair<int, string>>), typeof(IEnumerable<IGrouping<int, string>>), typeof(IEnumerable<IEnumerable<string>>), typeof(IEnumerable<string>), typeof(IEnumerable<int>), typeof(ICollection<KeyValuePair<int, string>>), typeof(IReadOnlyCollection<KeyValuePair<int, string>>), typeof(IDisposable), typeof(ILookup<int, string>), typeof(IGrouping<int, object>), typeof(IGrouping<object, string>) };
            foreach (var t in new[] { typeof(IDictionary<int, string>), typeof(IReadOnlyDictionary<int, string>), typeof(IGrouping<int, string>), typeof(ILookup<int, string>), typeof(IOrderedEnumerable<string>), typeof(IEnumerator<int>), typeof(Dictionary<int, string>), typeof(List<IGrouping<int, string>>), typeof(IList<List<string>>) }) Printed.Say(t.Name + " " + string.Concat(ts.Select(x => x.IsAssignableFrom(t) ? '1' : '0')));
            var g = new[] { "a", "bb", "cc" }.GroupBy(s => s.Length); Printed.Say((g is IEnumerable<IEnumerable<string>>) + " " + (g is IEnumerable<IEnumerable<object>>) + " " + (g is IEnumerable<IEnumerable<int>>) + " " + (g.First() is IGrouping<int, object>) + " " + (g.First() is IEnumerable<object>) + " " + ((object)new[] { "a" }.ToLookup(s => s.Length) is ILookup<int, string>) + " " + ((object)new[] { "a" }.ToLookup(s => s.Length) is IEnumerable<IEnumerable<string>>));
        }
    }
}

namespace Seven
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Text;

    static class Passage
    {
        internal static void Body()
        {
            var e = new UTF7Encoding(); var o = new UTF7Encoding(true);
            string[] ts = { "Hi Mom -\u263A-!", "A\u2262\u0391.", "\u65E5\u672C\u8A9E", "Item 3 is \u00A31.", "1 + 1 = 2", "+", "-", "", "a\u00e9b", "a\u00e9-b", "\u00e9+", "\ud83d\ude00 ok", "~\\", "{x}", "\u00e9\u00e9\u00e9/", "\0", "a\u00e9 b", "\u00e9!" };
            foreach (var t in ts) foreach (var x in new Encoding[] { e, o }) { var b = x.GetBytes(t); Printed.Say(Encoding.ASCII.GetString(b).Replace("\0", "\\0") + " " + b.Length + " " + x.GetByteCount(t) + " " + (x.GetString(b) == t) + " " + x.GetCharCount(b) + " " + x.GetMaxByteCount(t.Length) + " " + x.GetMaxCharCount(b.Length)); }
            foreach (var s in new[] { "+", "+-", "+AOk", "+AOk-", "+AOkA", "+A-", "+!", "a+AOk!b", "+AOk+-", "\u0080", "+AOkA6QDp", "+2D3eAA-" }) { var b = s.Select(c => (byte)c).ToArray(); Printed.Say(s.Length + ":" + string.Join(",", e.GetString(b).Select(c => ((int)c).ToString("X")))); }
            Printed.Say(e.WebName + " " + e.CodePage + " " + e.EncodingName + " " + e.HeaderName + " " + e.BodyName + " " + e.Equals(new UTF7Encoding()) + " " + e.Equals(o) + " " + e.IsSingleByte + " " + e.GetPreamble().Length + " " + e.WindowsCodePage);
            try { throw new AmbiguousMatchException(); } catch (AmbiguousMatchException x) { Printed.Say(x.Message); }
            Printed.Say(new AmbiguousMatchException("m", new Exception("i")).InnerException.Message + AppDomain.CurrentDomain.IsFullyTrusted + AppDomain.CurrentDomain.IsHomogenous + AppDomain.CurrentDomain.IsDefaultAppDomain());
            Printed.Say((Assembly.LoadWithPartialName("nothing.here") == null));
            var ms = new MemoryStream(); using (var w = new StreamWriter(ms, e, 64, true)) { w.Write("caf\u00e9 "); w.Write("\u65e5\u672c"); } Printed.Say(Encoding.ASCII.GetString(ms.ToArray())); ms.Position = 0; Printed.Say(new StreamReader(ms, e).ReadToEnd().Length);
        }
    }
}

namespace Cells
{
    using System;
    using System.Linq;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    static class Passage
    {
        internal static void Body()
        {
            for (int round = 0; round < 4; round++) {
              int sum = Task.WhenAll(Enumerable.Range(0, 8).Select(n => Task.Run(() => { int s = 0; for (int i = 0; i < 50; i++) s += new Pair(n, new Pair(i, null)).Sum(); Thread.Sleep(2); return s; }))).Result.Sum();
              Thread.Sleep(20); GC.Collect(); var junk = new List<object>(); for (int i = 0; i < 2000; i++) junk.Add(new[] { i }); GC.Collect();
              Printed.Say(round + " " + sum + " " + junk.Count); }
        }
    }

    struct Pair { public int A; public object B; public Pair(int a, object b) { A = a; B = b; if (a < 0) throw new Exception(); } public int Sum() => A + (B is Pair p ? p.Sum() : 0); }
}

namespace Made
{
    using System;
    using System.Text;
    using System.Numerics;
    using System.Collections.Generic;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var g = new A(); var a = new DateTime(2026,12,24); Printed.Say(g.Z(a)); Printed.Say(g.Z(a));
            var g1 = new A(); var b = new TimeSpan(1, 2, 3); Printed.Say(g1.Z(b)); Printed.Say(g1.Z(b));
            var g2 = new A(); var c = new decimal(15, 0, 0, true, 1); Printed.Say(g2.Z(c)); Printed.Say(g2.Z(c));
            var g3 = new A(); var d = new Guid("00000000-0000-0000-0000-000000000005"); Printed.Say(g3.Z(d)); Printed.Say(g3.Z(d));
            var g4 = new A(); var e = new KeyValuePair<int, string>(1, "x"); Printed.Say(g4.Z(e)); Printed.Say(g4.Z(e)); Printed.Say(((object)e).GetType());
            var g5 = new A(); var f = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); Printed.Say(g5.Z(f.Year)); Printed.Say(g5.Z(f.Month));
            var g6 = new A(); var h = new Vector3(1, 2, 3); Printed.Say(g6.Z(h)); Printed.Say(g6.Z(h));
            var g7 = new A(); var i = new int?(5); Printed.Say(g7.Z(i)); Printed.Say(g7.Z(i));
            var g8 = new A(); var j = new ArraySegment<int>(new int[3], 1, 2); Printed.Say(g8.Z(j.Count)); Printed.Say(g8.Z(j.Offset));
            var g9 = new A(); var k = new Memory<int>(new int[3]); Printed.Say(g9.Z(k.Length)); Printed.Say(g9.Z(k.Length + 1));
            var gb = new A(); var m = new Complex(1, 2); Printed.Say(gb.Z(m.Real)); Printed.Say(gb.Z(m.Imaginary));
            var gc = new A(); var n = new BigInteger(77); Printed.Say(gc.Z(n)); Printed.Say(gc.Z(n));
            var gd = new A(); var o = new Half(); var p = new DateOnly(2024, 5, 6); var q = new TimeOnly(1, 2); Printed.Say(gd.Z(p.Year)); Printed.Say(gd.Z(q.Hour)); Printed.Say(gd.Z(o));
            object fl = 3.1415927f; Printed.Say(fl); object[] all = { 0.1f, 0.2, (Half)0.3, -0f, float.NaN, 1e10f, 1.5e-7f, (nint)(-5), (nuint)7, (sbyte)-3, (ushort)65535, 0.1m, (byte)200, 'x', true, 5UL, uint.MaxValue, ulong.MaxValue };
            Printed.Say(string.Concat(all)); foreach (var x in all) Printed.Put($"{x} {x,6} "); Printed.Say(); Printed.Say(new StringBuilder().Append(all[0]).AppendFormat("{0} {1}", all[0], all[2]).AppendJoin(',', all).Append(0.1f).Insert(0, all[0]).Insert(0, 0.7f));
            Printed.Say((0.1f, 0.2)); Printed.Say(new { F = 0.1f, H = (Half)0.3 }); Printed.Say(new R(0.1f, (Half)0.3)); Printed.Say(KeyValuePair.Create(0.1f, 0.2f)); float? fq = 0.1f; Printed.Say(fq); Printed.Say("" + fq + all[0]); Printed.Say(string.Join(" ", new List<float> { 0.1f, 0.2f }.Select(x => (object)x)));
            object[] codes = { 5, -5, 5L, -5L, long.MaxValue, 5UL, (short)-3, (sbyte)-3, (byte)200, (ushort)65535, 7u, 'x', true, false, 0.1f, 0.0f, -0.0f, 0.1, 0.0, -0.0, double.NaN, 1.5m, 1.50m, -120m, (Half)0.3, new DateTime(2024, 1, 2), new TimeSpan(1, 2, 3), new Guid("00112233-4455-6677-8899-aabbccddeeff"), DayOfWeek.Friday, (nint)(-5), new DateOnly(2024, 1, 2), new TimeOnly(1, 2), new Index(3), new Version(1, 2, 3), (B)200 };
            Printed.Say(string.Join(" ", codes.Select(x => x.GetHashCode()))); Printed.Say((-5L).GetHashCode() + " " + 0.1f.GetHashCode() + " " + 0.1.GetHashCode() + " " + 'x'.GetHashCode() + " " + ((short)-3).GetHashCode() + " " + 1.5m.GetHashCode() + " " + new DateTime(2024, 1, 2).GetHashCode() + " " + new TimeSpan(1, 2, 3).GetHashCode() + " " + ulong.MaxValue.GetHashCode());
        }
    }

    class A { int v = 7; public virtual string Z(object x) => v + ":" + x; } record R(float F, Half H); enum B : byte { }
}

}
