// What compiling and serving ASP.NET Core's templates found, each a small
// program of its own once.
#pragma warning disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Checked
{

static class TemplateChecks
{
    public static void Run()
    {
        Printed.Compare("defaults of tuples and pairs", P12.Passage.Run, """
            1 None null 0 0
            2 Defaults, Captures, CatchAll, Complex ekor 3 2
            3 Defaults null 0 2
            4 None null 0 10 None null 0 -1
            1 kosong kosong 0
            0 0 [0, 0]
            0|null
            null null
            5
            [0, ] True
            0 0 True
            """);
        Printed.Compare("a generic method over framework types", P14.Passage.Run, """
            System.Object[] Empty[Object]()
            Int32[] Empty[Int32]()
            System.Collections.Generic.List`1[System.Int32][] Empty[List`1]()
            System.DateTime[] Empty[DateTime]()
            Int32[][] Empty[Int32[]]()
            System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[System.Int32]][] Empty[Dictionary`2]()
            System.Nullable`1[System.Int32][] Empty[Nullable`1]()
            Y[] Empty[Y]()
            T[] Empty[T]()
            System.Collections.Generic.IEnumerable`1[Checked.P14.X] Select[Int32,X](System.Collections.Generic.IEnumerable`1[System.Int32], System.Func`2[System.Int32,Checked.P14.X])
            True Monday True Friday True Sunday
            3
            OverflowException: Value was either too large or too small for an unsigned byte.
            Empat
            OverflowException: Value was either too large or too small for an unsigned byte.
            ArgumentException: Must specify valid information for parsing in the string. (Parameter 'value')
            ArgumentNullException: Value cannot be null. (Parameter 'value')
            ArgumentException: Requested value 'satu' was not found.
            Satu
            Empat
            Empat
            Dua
            Dua
            6
            ArgumentException: Requested value '1,Dua' was not found.
            7
            ArgumentException: Type provided must be an Enum. (Parameter 'enumType')
            False Nol
            False Nol
            False null
            True Dua
            False Nol
            True Dua
            """);
        Printed.Compare("interfaces a type is said to have", P20.Passage.Run, """
            Checked.P20.Dasar System.IDisposable Checked.P20.Dasar System.IDisposable
              Void Dispose() -> Void Dispose() @Checked.P20.Dasar
            Checked.P20.Turun System.IDisposable Checked.P20.Turun System.IDisposable
              Void Dispose() -> Void Dispose() @Checked.P20.Dasar
            Checked.P20.Turun Checked.P20.IFoo Checked.P20.Turun Checked.P20.IFoo
              Void A() -> Void A() @Checked.P20.Turun
              Int32 B(System.String) -> Int32 B(System.String) @Checked.P20.Turun
            Checked.P20.Khusus Checked.P20.IFoo Checked.P20.Khusus Checked.P20.IFoo
              Void A() -> Void Checked.P20.IFoo.A() @Checked.P20.Khusus
              Int32 B(System.String) -> Int32 Checked.P20.IFoo.B(System.String) @Checked.P20.Khusus
            Checked.P20.Umum`1[System.Int32] Checked.P20.IBar`1[System.Int32] Checked.P20.Umum`1[System.Int32] Checked.P20.IBar`1[System.Int32]
              Int32 Ambil(Int32) -> Int32 Ambil(Int32) @Checked.P20.Umum`1[System.Int32]
            Checked.P20.Turun Checked.P20.IAwal Checked.P20.Turun Checked.P20.IAwal
              Void Halo() -> Void Halo() @Checked.P20.IAwal
            System.IO.MemoryStream System.IDisposable System.IO.MemoryStream System.IDisposable
              Void Dispose() -> Void Dispose() @System.IO.Stream
            Checked.P20.Dasar Checked.P20.Dasar Checked.P20.Turun True
            System.ArgumentException: Interface not found.
            System.ArgumentException: Type passed must be an interface.
            """);
        Printed.Compare("segments and lists of them", P26.Passage.Run, """
            1 2,3,4,0,0
            2 0,2,3,4,0
            3 5 2,3,4,50,51
            4 5 2,3,4,50,51
            1 3 3 2 5
            0 2 2 50 2
            5 2,3,4,50,51
            2,3,4,50,51 0 5
            2,3,4,50,51
            2,3 4,5 2,3,4 5
            dunia alo dunia nia
            3,4 2,3 3,4 4 2,3,4 3 4
            0 0 0
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'length')
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values.
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'start')
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'length')
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'start')
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values.
            ArgumentOutOfRangeException: Specified argument was out of the range of valid values.
            """);
        Printed.Compare("structs handed on by address", P27.Passage.Run, """
            1 1 Komponen
            1 1 1
            nama 5 4294967298 2 1 nama lain Atribut
            9 0
            12884901897
            5 Atribut 7
            9 77 nama
            baru nama 77 4
            2 class div
            2 x
            2 class
            11 12
            """);
        Printed.Compare("spans over locals", P28.Passage.Run, """
            3,1,2 1 1 System.Int32[]
            2 2,1,3
            4
            4
            1,2,3
            3,2,1
            1,2,3
            1,2,3 a,b,c
            3,2,1 c,b,a
            3,1,2 c,a,b
            ArgumentException Length of items must be same as length of keys.
            a,bb,ccc
            0 5002 True
            """);
        Printed.Compare("work that ends on another thread", () => P30.Passage.Run().GetAwaiter().GetResult(), """
            mulai True
            delay True
            yield True
            hasil True True
            true True
            false False True
            sesudah True
            nilai 1 True
            alir 0 True
            alir 1 True
            7 True
            selesai di utas UI, lanjut di kolam: False
            x True
            bungkam True
            paksa True
            ui 5 True
            pabrik True
            aksi True
            void FormatException kosong 1 1
            biasa True
            True
            2000
            The current SynchronizationContext may not be used as a TaskScheduler.
            """);
        Printed.Compare("thread statics while others collect", () => P31.Passage.Run().GetAwaiter().GetResult(), """
            0
            """);
        Printed.Compare("inherited attributes", P33.Passage.Run, """
            A: Nama(a) Banyak(a1) Banyak(a2) Sendiri Description(d) | Nama(a) Banyak(a1) Banyak(a2) Sendiri Description(d) | Banyak(a1) Banyak(a2) | Nama(a) | Nama(a) | Nama(a) Banyak(a1) Banyak(a2) Sendiri Description(d)
              TrueTrueTrueTrueTrueTrue
              Nama(ja) Banyak(ja) Sendiri | Nama(ja) Banyak(ja) Sendiri | Banyak(ja) | TrueTrue
              Nama(na) Banyak(na) | Nama(na) | Banyak(na) | TrueTrueTrue
            B: Banyak(b1) Nama(a) Banyak(a1) Banyak(a2) Description(d) | Banyak(b1) | Banyak(b1) Banyak(a1) Banyak(a2) | Nama(a) | Nama(a) | Banyak(b1)
              TrueFalseFalseTrueFalseFalse
              Banyak(jb) Nama(ja) Banyak(ja) | Banyak(jb) | Banyak(jb) Banyak(ja) | TrueFalse
              Banyak(nb) | Nama(na) | Banyak(nb) Banyak(na) | FalseTrueFalse
            C: Nama(c) Obsolete Banyak(b1) Banyak(a1) Banyak(a2) Description(d) | Nama(c) Obsolete | Banyak(b1) Banyak(a1) Banyak(a2) | Nama(c) | Nama(c) | Nama(c) Obsolete
              TrueTrueFalseTrueFalseTrue
              Banyak(jb) Nama(ja) Banyak(ja) | - | Banyak(jb) Banyak(ja) | TrueFalse
              - | Nama(na) | Banyak(nb) Banyak(na) | FalseTrueFalse
            AmbiguousMatchException
            True Nama(g) Nama(i)
            True True All
            """);
        Printed.Compare("equal delegates", P34.Passage.Run, """
            True
            True
            True
            True
            False False True True False
            True True
            True False True 1
            False True False
            0 True 1
            True True False True True
            True True 2 True True False
            False False
            True
            True False
            True
            """);
        Printed.Compare("arrays of pairs", P37.Passage.Run, """
            2 b
            1
            2b,1a
            8
            2
            True False False True False
            True False False True False
            True False False True False
            4 1 a
            True False True False
            System.Collections.Generic.KeyValuePair`2[Checked.P37.Kunci,System.Object][] FalseFalseFalseTrueFalseFalseFalseFalseFalse
            System.Collections.Generic.KeyValuePair`2[Checked.P37.Kunci,System.Object][] FalseFalseFalseTrueFalseFalseFalseFalseFalse
            System.Collections.Generic.KeyValuePair`2[Checked.P37.Kunci,System.Object][] FalseFalseFalseTrueFalseFalseFalseFalseFalse
            System.ValueTuple`2[System.Int32,System.String][] FalseFalseFalseFalseFalseTrueFalseFalseFalse
            System.Nullable`1[System.Int32][] FalseFalseFalseFalseFalseFalseFalseTrueFalse
            Checked.P37.Kunci[] FalseTrueTrueFalseFalseFalseFalseFalseFalse
            """);
        Printed.Compare("one interface several times over", P38.Passage.Run, """
            123|a1b2|ab|[a, 1][b, 2]|22a11121,2
            123|a1b2|ab|[a, 1][b, 2]|22a11121,2
            3 n4 String1 Int322 100 200 True False 2 genInt32 Int325 1 genDouble o:s o:1 4 n9 2n6
            3 n4 String1 Int322 100 200 True False 2 genInt32 Int325 1 genDouble o:s o:1 4 n9 2n6
            W: Aa1 B7b ext:C Aa2 B8bb
            W: Aa1 B7b ext:C Aa2 B8bb
            W2: ext:A 2B7 ext:B ext:C ext:A 2B8 ext:B
            W2: ext:A 2B7 ext:B ext:C ext:A 2B8 ext:B
            Visitor: ext:A ext:B ext:C ext:A ext:B
            Visitor: ext:A ext:B ext:C ext:A ext:B
            W3: 3Aa1 3B7 3C 3Aa2 3B8
            W3: 3Aa1 3B7 3C 3Aa2 3B8
            """);
    }
}
}

namespace Checked.P12
{
    using P = System.Collections.Generic.KeyValuePair<string, object?>;
    static class Passage
    {
        public static void Run()
        {
            (string, int, int) nol = default;
            Printed.Say(new Calon(1, [], [], in nol, []).ToString());
            (string, int, int) ada = ("ekor", 2, 3);
            Printed.Say(new Calon(2, [new P("a", 1), default], [("x", 1, 2)], in ada, [(new object(), 4)]).ToString());
            var l = new List<P> { default, new("b", 2) }; Printed.Say(new Calon(3, l.ToArray(), Array.Empty<(string, int, int)>(), in nol, []).ToString());
            var many = new Calon[2]; many[0] = new Calon(4, new P[1], [], in nol, []); Printed.Say(many[0].ToString() + many[1].ToString());
            ref readonly Calon c = ref many[0]; Printed.Say(c.Slots.Length + " " + (c.Slots[0].Key ?? "kosong") + " " + (c.Slots[0].Value ?? "kosong") + " " + c.CatchAll.Item2);
            KeyValuePair<int, double> kd = default; Printed.Say(kd.Key + " " + kd.Value + " " + kd); var (dk, dv) = (new KeyValuePair<long, string>[1])[0]; Printed.Say(dk + "|" + (dv ?? "null"));
            System.Collections.DictionaryEntry de = default; Printed.Say((de.Key ?? "null") + " " + (de.Value ?? "null")); de.Value = 5; Printed.Say(de.Value);
            object bk = default(KeyValuePair<int, string>); Printed.Say(bk + " " + (bk is KeyValuePair<int, string>));
            Printed.Say(new List<KeyValuePair<int, int>>().FirstOrDefault().Key + " " + new Dictionary<string, int> { ["a"] = 1 }.FirstOrDefault(x => x.Key == "z").Value + " " + new Dictionary<string, int> { ["a"] = 1 }.FirstOrDefault(x => x.Key == "z").Equals(default(KeyValuePair<string, int>)));
        }
    }

    readonly struct Calon
    {
        public readonly int Score; public readonly P[] Slots; public readonly (string parameterName, int segmentIndex, int slotIndex)[] Captures;
        public readonly (string parameterName, int segmentIndex, int slotIndex) CatchAll; public readonly (object pathSegment, int segmentIndex)[] Complex; public readonly F Flags;
        public Calon(int score, P[] slots, (string parameterName, int segmentIndex, int slotIndex)[] captures, in (string parameterName, int segmentIndex, int slotIndex) catchAll, (object, int)[] complex)
        {
            Score = score; Slots = slots; Captures = captures; CatchAll = catchAll; Complex = complex; Flags = F.None;
            for (int i = 0; i < slots.Length; i++) if (slots[i].Key != null) Flags |= F.Defaults;
            if (captures.Length != 0) Flags |= F.Captures;
            if (catchAll.parameterName != null) Flags |= F.CatchAll;
            if (complex.Length != 0) Flags |= F.Complex;
        }
        public override string ToString() => Score + " " + Flags + " " + (CatchAll.parameterName ?? "null") + " " + CatchAll.slotIndex + " " + (Slots?.Length ?? -1);
    }
    [Flags] enum F { None = 0, Defaults = 1, Captures = 2, CatchAll = 4, Complex = 8 }
}

namespace Checked.P14
{
    static class Passage
    {
        public static void Run()
        {
            var m = typeof(Array).GetMethod("Empty")!; foreach (var t in new[] { typeof(object), typeof(int), typeof(List<int>), typeof(DateTime), typeof(int[]), typeof(Dictionary<string, List<int>>), typeof(int?), typeof(X.Y) }) Printed.Say(m.MakeGenericMethod(t));
            Printed.Say(m); Printed.Say(typeof(Enumerable).GetMethods().First(x => x.Name == "Select").MakeGenericMethod(typeof(int), typeof(X)));
            Printed.Say(Enum.TryParse<DayOfWeek>("monday".AsSpan(), true, out var d) + " " + d + " " + Enum.TryParse("Friday".AsSpan(), out d) + " " + d + " " + Enum.TryParse(typeof(DayOfWeek), "Sunday".AsSpan(), out var o) + " " + o);
            void P(Func<object?> f) { try { Printed.Say(f() ?? "null"); } catch (Exception e) { Printed.Say(e.GetType().Name + ": " + e.Message); } }
            P(() => Enum.Parse<B>("Satu, Dua")); P(() => Enum.Parse<B>("300")); P(() => Enum.Parse<B>(" +4 ")); P(() => Enum.Parse<B>("-1")); P(() => Enum.Parse<B>("")); P(() => Enum.Parse<B>(null!)); P(() => Enum.Parse<B>("satu")); P(() => Enum.Parse<B>("satu", true)); P(() => Enum.Parse(typeof(B), "Empat")); P(() => Enum.Parse(typeof(B), "EMPAT", true)); P(() => Enum.Parse<B>("Dua".AsSpan())); P(() => Enum.Parse<B>("dua".AsSpan(), true)); P(() => Enum.Parse(typeof(B), "Dua,Empat".AsSpan())); P(() => Enum.Parse<B>("1,Dua")); P(() => Enum.Parse<B>("7")); P(() => Enum.Parse(typeof(int), "7"));
            P(() => Enum.TryParse<B>("x", out var b) + " " + b); P(() => Enum.TryParse<B>("256", out var b) + " " + b); P(() => Enum.TryParse(typeof(B), "x", out var b) + " " + (b ?? "null")); P(() => Enum.TryParse(typeof(B), "DUA", true, out var b) + " " + b); P(() => Enum.TryParse<B>(null, out var b) + " " + b); P(() => Enum.TryParse<B>("dua".AsSpan(), true, out var b) + " " + b);
        }
    }

    class X { public class Y { } }
    enum B : byte { Nol, Satu, Dua = 2, Empat = 4 }
}

namespace Checked.P20
{
    static class Passage
    {
        public static void Run()
        {
            foreach (var (t, i) in new[] { (typeof(Dasar), typeof(IDisposable)), (typeof(Turun), typeof(IDisposable)), (typeof(Turun), typeof(IFoo)), (typeof(Khusus), typeof(IFoo)), (typeof(Umum<int>), typeof(IBar<int>)), (typeof(Turun), typeof(IAwal)), (typeof(MemoryStream), typeof(IDisposable)) })
            {
                var m = t.GetInterfaceMap(i); Printed.Say(t + " " + i + " " + m.TargetType + " " + m.InterfaceType);
                for (int n = 0; n < m.TargetMethods.Length; n++) Printed.Say("  " + m.InterfaceMethods[n] + " -> " + m.TargetMethods[n] + " @" + m.TargetMethods[n]?.DeclaringType);
            }
            var d = typeof(Turun).GetMethod("Dispose")!; Printed.Say(d.GetBaseDefinition().DeclaringType + " " + d.DeclaringType + " " + d.ReflectedType + " " + (typeof(Dasar).GetInterfaceMap(typeof(IDisposable)).TargetMethods[0] == d.GetBaseDefinition()));
            try { typeof(Dasar).GetInterfaceMap(typeof(IFoo)); } catch (Exception x) { Printed.Say(x.GetType() + ": " + x.Message); }
            try { typeof(Dasar).GetInterfaceMap(typeof(Dasar)); } catch (Exception x) { Printed.Say(x.GetType() + ": " + x.Message); }
        }
    }

    interface IFoo { void A(); int B(string s); }
    interface IBar<T> { T Ambil(T x); }
    interface IAwal { void Halo() => Printed.Say("awal"); }
    abstract class Dasar : IDisposable { public void Dispose() { Dispose(true); } protected virtual void Dispose(bool b) { } }
    class Turun : Dasar, IFoo, IAwal { public void A() { } public int B(string s) => 1; }
    class Khusus : IFoo { void IFoo.A() { } int IFoo.B(string s) => 2; }
    class Umum<T> : IBar<T> { public T Ambil(T x) => x; }
}

namespace Checked.P26
{
    static class Passage
    {
        public static void Run()
        {
            byte[] a = [1, 2, 3, 4, 5]; var seg = new ArraySegment<byte>(a, 1, 3);
            var l = new List<ArraySegment<byte>> { seg, new(new byte[] { 50, 51 }) }; IList<ArraySegment<byte>> il = l;
            var all = new byte[5]; int n = 0;
            seg.AsSpan().CopyTo(all); Printed.Say("1 " + string.Join(",", all));
            Array.Clear(all); seg.AsSpan().CopyTo(all.AsSpan(1)); Printed.Say("2 " + string.Join(",", all));
            Array.Clear(all); foreach (var b in l) { b.AsSpan().CopyTo(all.AsSpan(n)); n += b.Count; } Printed.Say("3 " + n + " " + string.Join(",", all));
            Array.Clear(all); n = 0; foreach (var b in il) { b.AsSpan().CopyTo(all.AsSpan(n)); n += b.Count; } Printed.Say("4 " + n + " " + string.Join(",", all));
            Array.Clear(all); n = 0; foreach (var b in il) { Printed.Say(b.Offset + " " + b.Count + " " + b.AsSpan().Length + " " + b.AsSpan()[0] + " " + all.AsSpan(n).Length); b.CopyTo(all, n); n += b.Count; } Printed.Say("5 " + string.Join(",", all));
            Printed.Say(string.Join(",", Satu(il)));
            Lagi.Uji();
            static byte[] Satu(IList<ArraySegment<byte>> buffers) { int n = 0; foreach (var b in buffers) n += b.Count; var all = new byte[n]; n = 0; foreach (var b in buffers) { b.AsSpan().CopyTo(all.AsSpan(n)); n += b.Count; } var r = new ArraySegment<byte>(all); Printed.Say(string.Join(",", r) + " " + r.Offset + " " + r.Count); return r.Array!; }
        }
    }

    class Lagi { public static void Uji() {
    int[] x = [1, 2, 3, 4, 5]; string t = "halo dunia";
    Printed.Say(string.Join(",", x.AsSpan(1..3).ToArray()) + " " + string.Join(",", x.AsSpan(^2).ToArray()) + " " + string.Join(",", x.AsMemory(1..^1).ToArray()) + " " + string.Join(",", x.AsMemory(^1).ToArray()));
    Printed.Say(t.AsSpan(^5).ToString() + " " + t.AsSpan(1..4).ToString() + " " + t.AsMemory(5..).ToString() + " " + t.AsMemory(^3).ToString());
    var s = new ArraySegment<int>(x, 1, 3); Printed.Say(string.Join(",", s.AsSpan(1).ToArray()) + " " + string.Join(",", s.AsSpan(0, 2).ToArray()) + " " + string.Join(",", s.AsSpan(1..).ToArray()) + " " + string.Join(",", s.AsSpan(^1).ToArray()) + " " + string.Join(",", s.AsMemory().ToArray()) + " " + string.Join(",", s.AsMemory(1, 1).ToArray()) + " " + string.Join(",", s.AsMemory(2).ToArray()));
    Printed.Say(default(ArraySegment<int>).AsSpan().Length + " " + ((int[])null!).AsSpan().Length + " " + ((string)null!).AsSpan().Length);
    foreach (Action a in new Action[] { () => x.AsSpan(4..9), () => x.AsSpan(^6), () => s.AsSpan(4), () => s.AsSpan(1, 3), () => t.AsSpan(11), () => ((int[])null!).AsSpan(1), () => x.AsMemory(6) }) try { a(); Printed.Say("?"); } catch (Exception e) { Printed.Say(e.GetType().Name + ": " + e.Message); }
    } }
}

namespace Checked.P27
{
    static class Passage
    {
        public static void Run()
        {
            var kosong = Bingkai.Elemen(0, "").Komponen(1); Printed.Say(kosong.ElemenPanjang + " " + kosong.KomponenPanjang + " " + kosong.Jenis);
            Printed.Say(Statis.Kosong[0].ElemenPanjang + " " + Statis.Kosong[0].KomponenPanjang + " " + Statis.Kosong.Length);
            var a = new Bingkai[4]; a[1] = Bingkai.Atribut(7, "nama", 5, 0x1_0000_0002UL, "lain"); Printed.Say(a[1].Nama + " " + a[1].NilaiAtribut + " " + a[1].Penangan + " " + a[1].ElemenPanjang + " " + a[1].IdKomponen + " " + a[1].Teks + " " + a[1].Kunci3 + " " + a[1].Jenis);
            ref Bingkai r = ref a[1]; r.Penangan = 9; Printed.Say(a[1].ElemenPanjang + " " + r.IdKomponen); r.IdKomponen = 3; Printed.Say(a[1].Penangan); r.Bendera = 5; Printed.Say(r.Bendera + " " + r.Jenis + " " + r.Urutan);
            a[2] = a[1]; a[2].ElemenPanjang = 77; Printed.Say(a[1].ElemenPanjang + " " + a[2].KomponenPanjang + " " + a[2].Nama);
            a[3] = a[2] with { Teks = "baru" }; Printed.Say(a[3].Nama + " " + a[2].Nama + " " + a[3].Panjang() + " " + a[2].Elemen2(4).KomponenPanjang);
            var s = new Kumpulan(); s.Tambah(Bingkai.Elemen(1, "div")); s.Tambah(Bingkai.Atribut(2, "class", "x", 0, null)); s.Isi[0].ElemenPanjang = 2; Printed.Say(s.Isi[0].KomponenPanjang + " " + s.Isi[1].Nama + " " + s.Isi[0].Nama); Array.Copy(s.Isi, 0, a, 0, 2); Printed.Say(a[0].KomponenPanjang + " " + a[1].NilaiAtribut);
            var span = a.AsSpan(0, 2); Printed.Say(span[0].ElemenPanjang + " " + span[1].Nama); foreach (ref var f in span) f.Urutan += 10; Printed.Say(a[0].Urutan + " " + a[1].Urutan);
        }
    }

    readonly struct Lihat(Bingkai[] f, int n) { public readonly int Akhir = n + f[n].ElemenPanjang; }
    static class Statis { public static readonly Bingkai[] Kosong = new[] { Bingkai.Elemen(0, string.Empty).Komponen(1) }; }
    class Kumpulan { public Bingkai[] Isi = new Bingkai[2]; int n; public void Tambah(in Bingkai b) { if (n == Isi.Length) Array.Resize(ref Isi, n * 2); Isi[n++] = b; } }
    enum Jenis : short { Tidak, Elemen, Teks, Atribut, Komponen }
    [StructLayout(LayoutKind.Explicit, Pack = 4)]
    struct Bingkai
    {
        [FieldOffset(0)] public int Urutan;
        [FieldOffset(4)] public Jenis Jenis;
        [FieldOffset(8)] public int ElemenPanjang;
        [FieldOffset(16)] public string Nama0;
        [FieldOffset(24)] public object Kunci;
        [FieldOffset(16)] public string Teks;
        [FieldOffset(8)] public ulong Penangan;
        [FieldOffset(16)] public string Nama;
        [FieldOffset(24)] public object NilaiAtribut;
        [FieldOffset(32)] public string Kunci3;
        [FieldOffset(6)] public byte Bendera;
        [FieldOffset(8)] public int KomponenPanjang;
        [FieldOffset(12)] public int IdKomponen;
        [FieldOffset(16)] public Type JenisKomponen;
        [FieldOffset(24)] public Version Keadaan;
        [FieldOffset(32)] public object KunciKomponen;
        Bingkai(int u, int p, string n, object k) { this = default; Urutan = u; Jenis = Jenis.Elemen; ElemenPanjang = p; Nama0 = n; Kunci = k; }
        Bingkai(int u, int p, Type t, Version v, object k) { this = default; Urutan = u; Jenis = Jenis.Komponen; KomponenPanjang = p; JenisKomponen = t; KunciKomponen = k; if (v != null) { Keadaan = v; IdKomponen = v.Major; } }
        Bingkai(int u, string n, object v, ulong id, string l) { this = default; Jenis = Jenis.Atribut; Urutan = u; Nama = n; NilaiAtribut = v; Penangan = id; Kunci3 = l; }
        public static Bingkai Elemen(int u, string n) => new(u, 0, n, null);
        public static Bingkai Atribut(int u, string n, object v, ulong id, string l) => new(u, n, v, id, l);
        public Bingkai Komponen(int p) => new(Urutan, p, JenisKomponen, Keadaan, KunciKomponen);
        public Bingkai Elemen2(int p) => new(Urutan, p, Nama0, Kunci);
        public int Panjang() => new Lihat(new[] { this }, 0).Akhir;
    }
}

namespace Checked.P28
{
    static class Passage
    {
        public static void Run()
        {
            Span<int> z = [3, 1, 2]; Printed.Say(string.Join(",", z.ToArray()) + " " + z[1] + " " + z.ToArray()[1] + " " + z.ToArray().GetType()); z.Reverse(); Printed.Say(z[0] + " " + string.Join(",", z.ToArray())); z.Fill(4); Printed.Say(z[2]); int[] tujuan = new int[3]; z.CopyTo(tujuan); Printed.Say(tujuan[1]);
            Span<int> a = [3, 1, 2]; a.Sort(); Printed.Say(string.Join(",", a.ToArray()));
            a.Sort((x, y) => y - x); Printed.Say(string.Join(",", a.ToArray())); a.Sort(Comparer<int>.Create((x, y) => x - y)); Printed.Say(string.Join(",", a.ToArray()));
            int[] k = [3, 1, 2]; string[] v = ["c", "a", "b"]; k.AsSpan().Sort(v.AsSpan()); Printed.Say(string.Join(",", k) + " " + string.Join(",", v));
            k.AsSpan().Sort(v.AsSpan(), (x, y) => y - x); Printed.Say(string.Join(",", k) + " " + string.Join(",", v));
            k.AsSpan(1).Sort(v.AsSpan(1), Comparer<int>.Default); Printed.Say(string.Join(",", k) + " " + string.Join(",", v));
            try { k.AsSpan().Sort(v.AsSpan(1)); } catch (Exception e) { Printed.Say(e.GetType().Name + " " + e.Message); }
            var s = new List<string> { "bb", "a", "ccc" }; System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s).Sort((x, y) => x.Length.CompareTo(y.Length)); Printed.Say(string.Join(",", s)); s.ToArray().AsSpan().Sort(StringComparer.Ordinal);
            Span<int> kosong = default; kosong.Sort((x, y) => 0); int[] banyak = Enumerable.Range(0, 5000).Select(i => i * 7919 % 5003).ToArray(); banyak.AsSpan().Sort((x, y) => x.CompareTo(y)); Printed.Say(banyak[0] + " " + banyak[4999] + " " + banyak.Zip(banyak.Skip(1)).All(p => p.First <= p.Second));
        }
    }
}

namespace Checked.P30
{
    static class Passage
    {
        public static async Task Run()
        {
            var pompa = new Pompa(); Exception? jatuh = null;
            await Pompa.Jalankan(pompa, async () =>
            {
                int utama = Environment.CurrentManagedThreadId; bool Di() => Environment.CurrentManagedThreadId == utama && SynchronizationContext.Current == pompa;
                Printed.Say("mulai " + Di());
                await Task.Delay(20); Printed.Say("delay " + Di());
                await Task.Yield(); Printed.Say("yield " + Di());
                Printed.Say("hasil " + await Task.Run(() => { Thread.Sleep(10); return SynchronizationContext.Current is null; }) + " " + Di());
                await Task.Run(() => Thread.Sleep(10)).ConfigureAwait(true); Printed.Say("true " + Di());
                async Task Lepas() { await Task.Delay(10).ConfigureAwait(false); Printed.Say("false " + Di() + " " + (SynchronizationContext.Current is null)); }
                await Lepas(); Printed.Say("sesudah " + Di());
                async ValueTask<int> Nilai() { await Task.Delay(5); return Di() ? 1 : 0; }
                Printed.Say("nilai " + await Nilai() + " " + Di());
                await foreach (int n in Alir()) Printed.Say("alir " + n + " " + Di());
                var sumber = new TaskCompletionSource<int>(); var tunggu = sumber.Task; _ = Task.Run(() => { Thread.Sleep(10); sumber.SetResult(7); }); Printed.Say(await tunggu + " " + Di());
                var lepas = new TaskCompletionSource(); bool? diSini = null; async Task Diam() { await lepas.Task.ConfigureAwait(false); diSini = Di(); }
                Task diam = Diam(); lepas.SetResult(); await diam; Printed.Say("selesai di utas UI, lanjut di kolam: " + diSini);
                try { await Task.Run(() => throw new InvalidOperationException("x")); } catch (InvalidOperationException e) { Printed.Say(e.Message + " " + Di()); }
                await Task.Run(() => throw new InvalidOperationException("diam")).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext); Printed.Say("bungkam " + Di());
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.ContinueOnCapturedContext); Printed.Say("paksa " + Di());
                await Task.Run(() => 5).ContinueWith(t => Printed.Say("ui " + t.Result + " " + Di()), TaskScheduler.FromCurrentSynchronizationContext());
                Printed.Say("pabrik " + await Task.Factory.StartNew(() => Di(), CancellationToken.None, TaskCreationOptions.None, TaskScheduler.FromCurrentSynchronizationContext()));
                TaskAwaiter a = Task.Delay(5).GetAwaiter(); var isyarat = new TaskCompletionSource(); a.OnCompleted(() => { Printed.Say("aksi " + Di()); isyarat.SetResult(); }); await isyarat.Task;
                pompa.Tangkap = e => jatuh = e;
                async void Kosong() { await Task.Delay(5); throw new FormatException("kosong"); }
                Kosong(); for (int n = 0; n < 250 && (jatuh == null || pompa.Usai == 0); n++) await Task.Delay(20); Printed.Say("void " + jatuh?.GetType().Name + " " + jatuh?.Message + " " + pompa.Mulai + " " + pompa.Usai);
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext()); await Task.Delay(5); Printed.Say("biasa " + (SynchronizationContext.Current is null));
            });
            Printed.Say(SynchronizationContext.Current is null);
            int kali = 0; for (int i = 0; i < 2000; i++) { await Task.Yield(); kali++; } Printed.Say(kali);
            try { TaskScheduler.FromCurrentSynchronizationContext(); } catch (InvalidOperationException e) { Printed.Say(e.Message); }
            static async IAsyncEnumerable<int> Alir() { for (int i = 0; i < 2; i++) { await Task.Delay(3); yield return i; } }
        }
    }

    sealed class Pompa : SynchronizationContext
    {
        readonly BlockingCollection<(SendOrPostCallback, object?)> _antre = new(); public Action<Exception>? Tangkap; public int Mulai, Usai;
        public override void Post(SendOrPostCallback d, object? state) => _antre.Add((d, state));
        public override void OperationStarted() => Interlocked.Increment(ref Mulai);
        public override void OperationCompleted() => Interlocked.Increment(ref Usai);
        public static Task Jalankan(Pompa p, Func<Task> isi)
        {
            var selesai = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var utas = new Thread(() =>
            {
                SetSynchronizationContext(p); Task t = isi(); t.ContinueWith(_ => p._antre.CompleteAdding(), TaskScheduler.Default);
                foreach (var (d, s) in p._antre.GetConsumingEnumerable()) try { SetSynchronizationContext(p); d(s); } catch (Exception e) when (p.Tangkap is not null) { p.Tangkap(e); }
                if (t.IsFaulted) selesai.SetException(t.Exception!.InnerExceptions); else selesai.SetResult();
            }); utas.Start(); return selesai.Task;
        }
    }
}

namespace Checked.P31
{
    static class Passage
    {
        public static async Task Run()
        {
            // Thread-static objects of pool threads that sleep while others collect.
            int buruk = 0;
            for (int putaran = 0; putaran < 6; putaran++)
            {
                var semua = Enumerable.Range(0, 8).Select(n => Task.Run(() => { if (!Simpan.Benar()) Interlocked.Increment(ref buruk); Thread.Sleep(5); })).ToArray(); await Task.WhenAll(semua);
                await Task.Delay(30); object? sampah = null; for (int i = 0; i < 60000; i++) sampah = new int[20]; GC.Collect(); GC.KeepAlive(sampah);
            }
            Printed.Say(buruk);
        }
    }

    static class Simpan
    {
        [ThreadStatic] static List<string>? t_daftar; [ThreadStatic] static System.Text.StringBuilder? t_teks;
        public static bool Benar()
        {
            t_daftar ??= ["a", "b"]; t_teks ??= new System.Text.StringBuilder("isi");
            return t_daftar.Count == 2 && t_daftar[1] == "b" && t_teks.ToString() == "isi";
        }
    }
}

namespace Checked.P33
{
    static class Passage
    {
        public static void Run()
        {
            string D(IEnumerable<object> a) => string.Join(" ", a.Select(x => x is Nama n ? "Nama(" + n.Isi + ")" : x is Banyak b ? "Banyak(" + b.Isi + ")" : x is Sendiri ? "Sendiri" : x is DescriptionAttribute d ? "Description(" + d.Description + ")" : x is ObsoleteAttribute o ? "Obsolete" : null).Where(x => x is not null).DefaultIfEmpty("-"));
            foreach (Type t in new[] { typeof(A), typeof(B), typeof(C) })
            {
                Printed.Say(t.Name + ": " + D(t.GetCustomAttributes(true)) + " | " + D(t.GetCustomAttributes(false)) + " | " + D(t.GetCustomAttributes<Banyak>()) + " | " + D(t.GetCustomAttributes(typeof(Nama), true)) + " | " + D(Attribute.GetCustomAttributes(t, typeof(Nama))) + " | " + D(Attribute.GetCustomAttributes(t, false)));
                Printed.Say("  " + t.IsDefined(typeof(Nama), true) + t.IsDefined(typeof(Nama), false) + t.IsDefined(typeof(Sendiri), true) + t.IsDefined(typeof(Banyak)) + Attribute.IsDefined(t, typeof(Sendiri)) + Attribute.IsDefined(t, typeof(Nama), false));
                MethodInfo m = t.GetMethod("Jalan")!; Printed.Say("  " + D(m.GetCustomAttributes(true)) + " | " + D(m.GetCustomAttributes(false)) + " | " + D(m.GetCustomAttributes<Banyak>(true)) + " | " + m.IsDefined(typeof(Nama), true) + m.IsDefined(typeof(Nama), false));
                PropertyInfo p = t.GetProperty("Nilai")!; Printed.Say("  " + D(p.GetCustomAttributes(true)) + " | " + D(p.GetCustomAttributes<Nama>(true)) + " | " + D(Attribute.GetCustomAttributes(p, typeof(Banyak), true)) + " | " + p.IsDefined(typeof(Nama), true) + Attribute.IsDefined(p, typeof(Nama), true) + Attribute.IsDefined(p, typeof(Nama), false));
            }
            try { typeof(C).GetCustomAttribute<Banyak>(); } catch (AmbiguousMatchException e) { Printed.Say(e.GetType().Name); }
            Printed.Say(typeof(G<int>).IsDefined(typeof(Nama), true) + " " + D(typeof(H).GetCustomAttributes(true)) + " " + D(typeof(IA).GetCustomAttributes(true)));
            var u = typeof(Banyak).GetCustomAttribute<AttributeUsageAttribute>()!; Printed.Say(u.AllowMultiple + " " + u.Inherited + " " + u.ValidOn);
        }
    }

    class Nama(string isi) : Attribute { public string Isi => isi; }
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)] class Banyak(string isi) : Attribute { public string Isi => isi; }
    [AttributeUsage(AttributeTargets.All, Inherited = false)] class Sendiri : Attribute { }
    [Nama("a"), Banyak("a1"), Banyak("a2"), Sendiri, Description("d")] class A { [Nama("ja"), Banyak("ja"), Sendiri] public virtual void Jalan() { } [Nama("na"), Banyak("na")] public virtual int Nilai => 1; }
    [Banyak("b1")] class B : A { [Banyak("jb")] public override void Jalan() { } [Banyak("nb")] public override int Nilai => 2; }
    [Nama("c"), Obsolete] class C : B { public override void Jalan() { } public override int Nilai => 3; }
    [Nama("g")] class G<T> { } class H : G<string> { } [Nama("i")] interface IA { }
}

namespace Checked.P34
{
    static class Passage
    {
        public static void Run()
        {
            var o = new Benda(); var lain = new Benda();
            Action a = o.Jalan, b = o.Jalan, c = lain.Jalan, d = o.Diam, s1 = Benda.Statis, s2 = Benda.Statis; Action<int> e = o.Angka, f = o.Angka;
            object oa = a, ob = b, oc = c, od = d;
            Printed.Say(a == b); Printed.Say(a.Equals(b)); Printed.Say(oa.Equals(ob)); Printed.Say(object.Equals(oa, ob)); Printed.Say(object.Equals(oa, oc) + " " + object.Equals(oa, od) + " " + object.Equals(e, f) + " " + object.Equals(s1, s2) + " " + object.ReferenceEquals(oa, ob));
            Printed.Say((a.GetHashCode() == b.GetHashCode()) + " " + (oa.GetHashCode() == ob.GetHashCode()));
            var k = new Dictionary<object, int> { [oa] = 1 }; Printed.Say(k.ContainsKey(ob) + " " + k.ContainsKey(oc) + " " + k.TryGetValue(ob, out int v) + " " + v);
            var h = new HashSet<Action> { a }; Printed.Say(h.Add(b) + " " + h.Contains(b) + " " + h.Contains(d)); Printed.Say(new List<Action> { a }.IndexOf(b) + " " + new object[] { oa }.Contains(ob) + " " + Array.IndexOf(new object[] { oc, oa }, ob));
            Action m1 = a + d, m2 = b + d, m3 = d + a; Printed.Say((m1 == m2) + " " + object.Equals(m1, m2) + " " + m1.Equals(m3) + " " + (m1 != m3) + " " + (m1.GetHashCode() == m2.GetHashCode()));
            Printed.Say(EqualityComparer<Action>.Default.Equals(a, b) + " " + EqualityComparer<object>.Default.Equals(oa, ob) + " " + new[] { a, b, c }.Distinct().Count() + " " + (a, 1).Equals((b, 1)) + " " + new R(a).Equals(new R(b)) + " " + (new R(a) == new R(c)));
            Kustom ku = o.Jalan; Printed.Say(ku.Equals(a) + " " + object.Equals(ku, a)); int x = 1; Action l1 = Buat(), l2 = Buat(); Printed.Say(object.Equals(l1, l2)); Action Buat() => () => x++;
            Action g1 = Benda.Umum<int>, g2 = Benda.Umum<int>, g3 = Benda.Umum<string>; Printed.Say((g1 == g2) + " " + (g1 == g3)); var p = o; Action i1 = ((IJalan)p).Jalan, i2 = o.Jalan; Printed.Say(i1 == i2);
        }
    }

    interface IJalan { void Jalan(); } delegate void Kustom(); record R(Action A);
    class Benda : IJalan { public void Jalan() { } public void Diam() { } public void Angka(int n) { } public static void Statis() { } public static void Umum<T>() { } }
}

namespace Checked.P37
{
    static class Passage
    {
        public static void Run()
        {
            var a = new KeyValuePair<Kunci, object>[] { new(new Kunci(1), "a"), new(new Kunci(2), "b") };
            var im = ImmutableArray.Create(a); Printed.Say(im.Length + " " + im[1].Value);
            var im2 = ImmutableArray.Create(a, 0, 1); Printed.Say(im2.Length);
            Printed.Say(new Pemancar(a).Teks());
            var b = new KeyValuePair<Kunci, Label>[] { new(new Kunci(3), new Label("x")) }; Printed.Say(new Pemancar2(b, 5).N);
            Printed.Say(ImmutableArray.CreateRange(a).Sort((x, y) => y.Key.N - x.Key.N)[0].Key.N);
            Uji.Semua();
            Uji.Tanya();
        }
    }

    class Kunci(int n) { public int N = n; }
    class Label(string s) { public string S = s; }
    struct Pemancar { readonly ImmutableArray<KeyValuePair<Kunci, object>> _s; public Pemancar(KeyValuePair<Kunci, object>[] s) { Array.Sort(s, Banding); _s = ImmutableArray.Create(s); } static int Banding(KeyValuePair<Kunci, object> x, KeyValuePair<Kunci, object> y) => y.Key.N - x.Key.N; public string Teks() => string.Join(",", _s.Select(k => k.Key.N + "" + k.Value)); }
    struct Pemancar2 { public int N; public Pemancar2(KeyValuePair<Kunci, Label>[] s, int n) { N = ImmutableArray.Create(s)[0].Key.N + n; } }
    static class Uji
    {
        public static T[] Salin<T>(T[] a) => (T[])a.Clone();
        public static bool Ini<T>(object o) => o is T[];
        public static T[] Baru<T>(IEnumerable<T> a) { var l = new List<T>(a); return l.ToArray(); }
        public static void Tanya() { object x = Baru(new Dictionary<Kunci, object> { [new Kunci(4)] = "d" }), y = new KeyValuePair<Kunci, object>[1], z = new Dictionary<Kunci, object>().ToArray(); foreach (var o in new[] { x, y, z, new[] { (1, "a") }, new int?[1], new Kunci[1] }) { Printed.Say(o.GetType() + " " + (o is int[]) + (o is Kunci[]) + (o is object[]) + (o is KeyValuePair<Kunci, object>[]) + (o is KeyValuePair<int, int>[]) + (o is (int, string)[]) + (o is (int, int)[])+ (o is int?[])+ (o is long?[])); } }
        public static void Semua()
        {
            object x = Baru(new Dictionary<Kunci, object> { [new Kunci(4)] = "d" }), y = new KeyValuePair<Kunci, object>[1], z = new Dictionary<Kunci, object>().ToArray();
            foreach (var o in new[] { x, y, z }) Printed.Say(Ini<KeyValuePair<Kunci, object>>(o) + " " + Ini<KeyValuePair<int, object>>(o) + " " + Ini<object>(o) + " " + (o is KeyValuePair<Kunci, object>[]) + " " + (o is KeyValuePair<Kunci, string>[]));
            Printed.Say(Salin((KeyValuePair<Kunci, object>[])x)[0].Key.N + " " + Salin((KeyValuePair<Kunci, object>[])y).Length + " " + Salin(new[] { (1, "a") })[0].Item2);
            Printed.Say(Ini<(int, string)>(new[] { (1, "a") }) + " " + Ini<(int, int)>(new[] { (1, "a") }) + " " + Ini<int?>(new int?[1]) + " " + Ini<long?>(new int?[1]));
        }
    }
}

namespace Checked.P38
{
    static class Passage
    {
        public static void Run()
        {
            Kol<int, int>.Uji();
            Peta.Semua();
            var nodes = new Node[] { new A { S = "a1" }, new B { N = 7, S = "b" }, new C(), new A { S = "a2" }, new B { N = 8, S = "bb" } };
            foreach (var v in new Visitor[] { new W(), new W2(), new Visitor(), new W3() }) for (int k = 0; k < 60; k++) { v.Log.Clear(); foreach (var n in nodes) n.Accept(v); if (k is 0 or 59) Printed.Say(v.GetType().Name + ": " + string.Join(" ", v.Log)); }
        }
    }

    interface IV<T> where T : Ext { void VisitExt(T node); }
    class Node { public string S = ""; public virtual void Accept(Visitor v) => v.VisitDefault(this); }
    abstract class Ext : Node { protected static void AcceptExt<T>(T node, Visitor v) where T : Ext { if (v is IV<T> t) t.VisitExt(node); else v.VisitExt(node); } }
    class A : Ext { public override void Accept(Visitor v) => AcceptExt(this, v); }
    class B : Ext { public object? O = "o"; public int N; public override void Accept(Visitor v) => AcceptExt(this, v); }
    class C : Ext { public override void Accept(Visitor v) => AcceptExt(this, v); }
    class Visitor { public List<string> Log = new(); public virtual void VisitDefault(Node n) => Log.Add("def"); public virtual void VisitExt(Ext n) => Log.Add("ext:" + n.GetType().Name); }
    class W : Visitor, IV<A>, IV<B> { public void VisitExt(A a) => Log.Add("A" + a.S); public void VisitExt(B b) => Log.Add("B" + b.N + b.S); }
    class W2 : Visitor, IV<B> { public void VisitExt(B b) { Log.Add("2B" + b.N); base.VisitExt(b); } }
    class W3 : Visitor, IV<A>, IV<B>, IV<C> { void IV<C>.VisitExt(C c) => Log.Add("3C"); void IV<A>.VisitExt(A a) => Log.Add("3A" + a.S); public void VisitExt(B b) => Log.Add("3B" + b.N); }
    interface IMap<in K, out V> { V Get(K k); int Count { get; } }
    class Two : IMap<string, int>, IMap<int, string>, IComparable<Two>, IComparable<string>, IEquatable<Two>, IEquatable<string> { public int Get(string k) => k.Length; public string Get(int k) => "n" + k; int IMap<string, int>.Count => 1; int IMap<int, string>.Count => 2; public int CompareTo(Two? o) => 100; public int CompareTo(string? s) => 200; bool IEquatable<Two>.Equals(Two? o) => true; bool IEquatable<string>.Equals(string? o) => false; }
    class Gen<T> : IMap<T, List<T>>, IMap<Gen<T>, string> { public List<T> Get(T k) => new() { k, k }; public string Get(Gen<T> k) => "gen" + typeof(T).Name; public int Count => 5; }
    class GenKid : Gen<double>, IMap<double, List<double>> { public new List<double> Get(double k) => new() { k + 1 }; }
    class Obj : IMap<object, string> { public string Get(object o) => "o:" + o; public int Get(int i) => i; public int Count => 0; }
    static class Peta
    {
        static V Ambil<K, V>(IMap<K, V> m, K k) => m.Get(k);
        static string Cek<K, V>(IMap<K, V> m) => typeof(K).Name + m.Count;
        static int Banding<T>(IComparable<T> c, T x) => c.CompareTo(x);
        static bool Sama<T>(IEquatable<T> c, T x) => c.Equals(x);
        static Func<K, V> F<K, V>(IMap<K, V> m) => m.Get;
        public static void Semua()
        {
            var t = new Two(); var g = new Gen<int>(); var k = new GenKid();
            for (int i = 0; i < 50; i++)
            {
                string s = Ambil<string, int>(t, "abc") + " " + Ambil<int, string>(t, 4) + " " + Cek<string, int>(t) + " " + Cek<int, string>(t) + " " + Banding<Two>(t, t) + " " + Banding<string>(t, "x") + " " + Sama<Two>(t, t) + " " + Sama<string>(t, null!)
                  + " " + Ambil<int, List<int>>(g, 3).Count + " " + Ambil<Gen<int>, string>(g, g) + " " + Cek<int, List<int>>(g) + " " + Ambil<double, List<double>>(k, 1.5).Count + " " + Ambil<Gen<double>, string>(k, k) + " " + Ambil<string, string>(new Obj(), "s") + " " + Ambil<object, string>(new Obj(), 1)
                  + " " + F<string, int>(t)("abcd") + " " + F<int, string>(t)(9) + " " + ((IMap<string, int>)t).Get("zz") + ((IMap<int, string>)t).Get(6);
                if (i is 0 or 49) Printed.Say(s);
            }
        }
    }
    class Kol<K, V> : IEnumerable<KeyValuePair<K, V>>, IEnumerable<K>, IMap<K, V>, IMap<V[], K>
    {
        public List<KeyValuePair<K, V>> L = new();
        public struct Enumerator { public int I; public int Current => I; public bool MoveNext() => ++I < 4; }
        public Enumerator GetEnumerator() => default;
        IEnumerator<KeyValuePair<K, V>> IEnumerable<KeyValuePair<K, V>>.GetEnumerator() => L.GetEnumerator();
        IEnumerator<K> IEnumerable<K>.GetEnumerator() { foreach (var x in L) yield return x.Key; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => L.GetEnumerator();
        V IMap<K, V>.Get(K k) => L.First(x => Equals(x.Key, k)).Value; K IMap<V[], K>.Get(V[] v) => L.First(x => Equals(x.Value, v[0])).Key;
        int IMap<K, V>.Count => 11; int IMap<V[], K>.Count => 12;
        public static void Uji()
        {
            var k = new Kol<string, int> { L = { new("a", 1), new("b", 2) } };
            for (int i = 0; i < 40; i++)
            {
                string s = ""; foreach (var x in k) s += x; s += "|"; foreach (var x in (IEnumerable<KeyValuePair<string, int>>)k) s += x.Key + x.Value; s += "|"; foreach (var x in (IEnumerable<string>)k) s += x; s += "|"; foreach (var x in (System.Collections.IEnumerable)k) s += x;
                s += "|" + ((IEnumerable<string>)k).Count() + ((IMap<string, int>)k).Get("b") + ((IMap<int[], string>)k).Get(new[] { 1 }) + ((IMap<string, int>)k).Count + ((IMap<int[], string>)k).Count + string.Join(",", ((IEnumerable<KeyValuePair<string, int>>)k).Select(x => x.Value));
                if (i is 0 or 39) Printed.Say(s);
            }
        }
    }
}
