// What running ASP.NET Core found: members of values that `default` made,
// pairs as keys, attributes read as data, overrides that return more than
// their base, and the choices of the default binder.
#nullable enable
using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading.Tasks;
using P = System.Collections.Generic.KeyValuePair<string, object?>;

namespace Checked
{

static class FoundChecks
{
    public static void Run()
    {
        Printed.Compare("covariant returns", Body1, """
            a Oak 1
            7 1
            a YoungOak 2
            a YoungOak 2
            a YoungOak 1
            a YoungOak
            List`1
            YoungOak YoungOak
            Oak Oak
            Tree Tree
            """);
        Printed.Compare("the default binder", Body2, """
            vt ctor: Void .ctor(System.Object)
            vt ctor task: Void .ctor(System.Threading.Tasks.Task`1[System.Object])
            vt ctor none: null
            vt new: isi
            array empty: System.Object[] Empty[Object]()
            array empty call: 0
            ilist item: System.Object Item [Int32]
            ilist get: dua
            pool return: Void Return(Char[], Boolean)
            pool shared: System.Buffers.ArrayPool`1[System.Char] Shared
            nullempty: Boolean IsNullOrEmpty(System.String)
            try: Boolean TryParse(System.String, Int32 ByRef)
            try3: Boolean TryParse(System.String, System.IFormatProvider, Int32 ByRef)
            try guid: Boolean TryParse(System.String, System.IFormatProvider, System.Guid ByRef)
            try dt: Boolean TryParse(System.String, System.IFormatProvider, System.Globalization.DateTimeStyles, System.DateTime ByRef)
            try num: Boolean TryParse(System.String, System.Globalization.NumberStyles, System.IFormatProvider, Double ByRef)
            iparsable: True
            task ctor: Void .ctor()
            base ctor: Void .ctor(System.Object)
            amb: Void .ctor(System.Collections.Generic.IEnumerable`1[System.Char])
            derived meth: Void F(System.Collections.Generic.IEnumerable`1[System.Int32])
            int widen: Void G(Int64)
            await: System.Runtime.CompilerServices.TaskAwaiter`1[System.String] GetAwaiter()
            getter: System.String get_Nama()
            ctors: Void .ctor(Int32)
            nullctx: Nullable
            param null: NotNull Nullable
            loop: 5
            out: 42
            lambda method: System.String b
            """);
        Printed.Compare("defaults of pairs", Body3, """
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
        Printed.Compare("attributes as data", Body4, """
            prop: 
            prop2: NullableAttribute(Byte[]=[(Byte)1/(Byte)2]|)
            tipe: NullableContextAttribute(Byte=2|) ; NullableAttribute(Byte=0|) ; DescriptionAttribute(String=anak|)
            meth: NullableContextAttribute(Byte=1|)
            par0: 
            par1: NullableAttribute(Byte=2|)
            mod: 
            Nama: Nullable Nullable System.String  
            Wajib: NotNull NotNull System.String  
            Banyak: NotNull NotNull System.Collections.Generic.List`1[System.String] Nullable 
            N: NotNull NotNull System.Int32  
            M: Nullable Nullable System.Nullable`1[System.Int32]  
            A: NotNull NotNull System.String[]  Nullable
            K: Nullable Nullable System.Collections.Generic.Dictionary`2[System.String,System.Object] NotNull,Nullable 
            a: NotNull
            b: Nullable
            d: NotNull
            l: NotNull
            lambda a: NotNull
            lambda b: Nullable
            lambda d: NotNull
            lambda e: NotNull
            ret: Nullable
            field: Nullable
            hias: [System.Runtime.CompilerServices.NullableContextAttribute((Byte)2)]
            [System.Runtime.CompilerServices.NullableAttribute((Byte)0)]
            [Checked.TandaAttribute("x"y", (Checked.Suhu)5, new Object[6] { (Int32)1, "dua", (String)null, typeof(System.Int32), (Checked.Suhu)0, new Int64[2] { 1, 2 } }, T = typeof(System.Collections.Generic.List`1), S = 0, Isi = new Int32[2] { 3, 4 })]
            hias2: [System.ComponentModel.DataAnnotations.RequiredAttribute(ErrorMessage = "wajib")]
            [System.ComponentModel.DisplayNameAttribute("Nama lengkap")]
            [System.Xml.Serialization.XmlIgnoreAttribute()]
            hias3: NullableContextAttribute(Byte=2|) ; NullableAttribute(Byte=0|) ; TandaAttribute(String=x"y,Suhu=5,Object[]=[(Int32)1/"dua"/(String)null/typeof(System.Int32)/(Checked.Suhu)0/new Int64[2] { 1, 2 }]|T=System.Collections.Generic.List`1[T],S=0,Isi=System.Collections.ObjectModel.ReadOnlyCollection`1[System.Reflection.CustomAttributeTypedArgument])
            hias4: RequiredAttribute,DisplayNameAttribute,XmlIgnoreAttribute
            ctor: Void .ctor(System.String, Checked.Suhu, System.Object[]) True Checked.Suhu S
            """);
        Printed.Compare("enums from text", Body5, """
            System.Object[] Empty[Object]()
            Int32[] Empty[Int32]()
            System.Collections.Generic.List`1[System.Int32][] Empty[List`1]()
            System.DateTime[] Empty[DateTime]()
            Int32[][] Empty[Int32[]]()
            System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[System.Int32]][] Empty[Dictionary`2]()
            System.Nullable`1[System.Int32][] Empty[Nullable`1]()
            Y[] Empty[Y]()
            T[] Empty[T]()
            System.Collections.Generic.IEnumerable`1[Checked.X] Select[Int32,X](System.Collections.Generic.IEnumerable`1[System.Int32], System.Func`2[System.Int32,Checked.X])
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
    }

    static void Body1()
    {
        Tree t = new Oak(); Printed.Say(t.Grow() + " " + t.Kind.Count); Oak o = new Oak(); Printed.Say(o.Grow().Rings + " " + o.Kind.Count);
        Tree y = new YoungOak(); Printed.Say(y.Grow() + " " + y.Kind.Count); Oak yo = new YoungOak(); Printed.Say(yo.Grow() + " " + yo.Kind.Count);
        Tree p = new PlainOak(); Printed.Say(p.Grow() + " " + p.Kind.Count); IGrow g = new YoungOak(); Printed.Say(g.Grow());
        Copier c = new ListCopier(); Printed.Say(c.Copy("x").GetType().Name);
        foreach (var m in typeof(YoungOak).GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "Grow")) Printed.Say(m.DeclaringType!.Name + " " + m.ReturnType.Name);
    }

    static void Body2()
    {
        void Try(string n, Func<object?> f) { try { var v = f(); Printed.Say(n + ": " + (v ?? "null")); } catch (Exception e) { Printed.Say(n + ": " + e.GetType().Name + " " + e.Message.Split('\n')[0]); } }
        const BindingFlags SP = BindingFlags.Static | BindingFlags.Public;
        Try("vt ctor", () => typeof(ValueTask<object>).GetConstructor(new[] { typeof(string) }));
        Try("vt ctor task", () => typeof(ValueTask<object>).GetConstructor(new[] { typeof(Task<object>) }));
        Try("vt ctor none", () => typeof(ValueTask<int>).GetConstructor(new[] { typeof(string) }));
        Try("vt new", () => Expression.Lambda<Func<ValueTask<object>>>(Expression.New(typeof(ValueTask<object>).GetConstructor(new[] { typeof(string) })!, Expression.Constant("isi"))).Compile()().Result);
        Try("array empty", () => typeof(Array).GetMethod("Empty", SP)!.MakeGenericMethod(typeof(object)));
        Try("array empty call", () => ((object[])Expression.Lambda<Func<object>>(Expression.Call(typeof(Array).GetMethod("Empty", SP)!.MakeGenericMethod(typeof(object)))).Compile()()).Length);
        Try("ilist item", () => typeof(IList<object>).GetProperty("Item"));
        Try("ilist get", () => Expression.Lambda<Func<object>>(Expression.MakeIndex(Expression.Constant(new List<object> { 1, "dua" }, typeof(IList<object>)), typeof(IList<object>).GetProperty("Item"), new[] { Expression.Constant(1) })).Compile()());
        Try("pool return", () => typeof(ArrayPool<char>).GetMethod("Return"));
        Try("pool shared", () => typeof(ArrayPool<char>).GetProperty("Shared"));
        Try("nullempty", () => typeof(string).GetMethod("IsNullOrEmpty", SP));
        Try("try", () => typeof(int).GetMethod("TryParse", SP, new[] { typeof(string), typeof(int).MakeByRefType() }));
        Try("try3", () => typeof(int).GetMethod("TryParse", SP, new[] { typeof(string), typeof(IFormatProvider), typeof(int).MakeByRefType() }));
        Try("try guid", () => typeof(Guid).GetMethod("TryParse", SP, new[] { typeof(string), typeof(IFormatProvider), typeof(Guid).MakeByRefType() }));
        Try("try dt", () => typeof(DateTime).GetMethod("TryParse", SP, new[] { typeof(string), typeof(IFormatProvider), typeof(System.Globalization.DateTimeStyles), typeof(DateTime).MakeByRefType() }));
        Try("try num", () => typeof(double).GetMethod("TryParse", SP, new[] { typeof(string), typeof(System.Globalization.NumberStyles), typeof(IFormatProvider), typeof(double).MakeByRefType() }));
        Try("iparsable", () => typeof(int).GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IParsable<>)));
        Try("task ctor", () => typeof(TaskCompletionSource<string>).GetConstructor(Type.EmptyTypes));
        Try("base ctor", () => typeof(Turunan).GetConstructor(new[] { typeof(string) }));
        Try("amb", () => typeof(Dua).GetConstructor(new[] { typeof(string) }));
        Try("derived meth", () => typeof(Dua).GetMethod("F", new[] { typeof(List<int>) }));
        Try("int widen", () => typeof(Dua).GetMethod("G", new[] { typeof(int) }));
        Try("await", () => typeof(Task<string>).GetMethod("GetAwaiter"));
        Try("getter", () => typeof(Turunan).GetProperty("Nama")!.GetGetMethod());
        Try("ctors", () => string.Join(";", typeof(Turunan).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Select(c => c.ToString())));
        Try("nullctx", () => new NullabilityInfoContext().Create(typeof(Turunan).GetProperty("Nama")!).ReadState);
        Try("param null", () => new NullabilityInfoContext().Create(typeof(Turunan).GetMethod("Sapa")!.GetParameters()[0]).ReadState + " " + new NullabilityInfoContext().Create(typeof(Turunan).GetMethod("Sapa")!.GetParameters()[1]).ReadState);
        Try("loop", () => { var i = Expression.Variable(typeof(int), "i"); var end = Expression.Label(typeof(int)); return Expression.Lambda<Func<int>>(Expression.Block(new[] { i }, Expression.Assign(i, Expression.Constant(0)), Expression.Loop(Expression.IfThenElse(Expression.LessThan(i, Expression.Constant(5)), Expression.PostIncrementAssign(i), Expression.Break(end, i)), end))).Compile()(); });
        Try("out", () => { var v = Expression.Variable(typeof(int)); return Expression.Lambda<Func<int>>(Expression.Block(new[] { v }, Expression.Call(typeof(int).GetMethod("TryParse", SP, new[] { typeof(string), typeof(int).MakeByRefType() })!, Expression.Constant("41"), v), Expression.Add(v, Expression.Constant(1)))).Compile()(); });
        Try("lambda method", () => ((Delegate)((int a, string? b) => a + b)).Method.GetParameters()[1]);
    }

    static void Body3()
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

    static void Body4()
    {
        void Try(string n, Func<object?> f) { try { var v = f(); Printed.Say(n + ": " + (v ?? "null")); } catch (Exception e) { Printed.Say(n + ": " + e.GetType().Name + " " + e.Message.Split('\n')[0]); } }
        string D(IList<CustomAttributeData> l) => string.Join(" ; ", l.Select(d => d.AttributeType.Name + "(" + string.Join(",", d.ConstructorArguments.Select(a => a.ArgumentType.Name + "=" + (a.Value is System.Collections.IEnumerable e and not string ? "[" + string.Join("/", e.Cast<object>()) + "]" : a.Value))) + "|" + string.Join(",", d.NamedArguments.Select(a => a.MemberName + "=" + a.TypedValue.Value)) + ")"));
        Try("prop", () => D(typeof(Anak).GetProperty("Nama")!.GetCustomAttributesData()));
        Try("prop2", () => D(typeof(Anak).GetProperty("Banyak")!.GetCustomAttributesData()));
        Try("tipe", () => D(typeof(Anak).GetCustomAttributesData()));
        Try("meth", () => D(typeof(Anak).GetMethod("Sapa")!.GetCustomAttributesData()));
        Try("par0", () => D(typeof(Anak).GetMethod("Sapa")!.GetParameters()[0].GetCustomAttributesData()));
        Try("par1", () => D(typeof(Anak).GetMethod("Sapa")!.GetParameters()[1].GetCustomAttributesData()));
        Try("mod", () => D(typeof(Anak).Module.GetCustomAttributesData().Where(x => x.AttributeType.Name.StartsWith("Null")).ToList()));
        var c = new NullabilityInfoContext();
        foreach (var p in typeof(Anak).GetProperties()) Try(p.Name, () => { var i = c.Create(p); return i.ReadState + " " + i.WriteState + " " + i.Type + " " + string.Join(",", i.GenericTypeArguments.Select(g => g.ReadState)) + " " + i.ElementType?.ReadState; });
        foreach (var p in typeof(Anak).GetMethod("Sapa")!.GetParameters()) Try(p.Name!, () => c.Create(p).ReadState);
        foreach (var p in ((Delegate)((int a, string? b, string d, List<string?> e) => a + b)).Method.GetParameters()) Try("lambda " + p.Name, () => c.Create(p).ReadState);
        Try("ret", () => c.Create(typeof(Anak).GetMethod("Balik")!.ReturnParameter).ReadState); Try("field", () => c.Create(typeof(Anak).GetField("F")!).ReadState);
        Try("hias", () => string.Join("\n", typeof(Dihias).GetCustomAttributesData())); Try("hias2", () => string.Join("\n", typeof(Dihias).GetProperty("P")!.CustomAttributes)); Try("hias3", () => D(typeof(Dihias).GetCustomAttributesData()));
        Try("hias4", () => string.Join(",", typeof(Dihias).GetProperty("P")!.GetCustomAttributes(true).Select(x => x.GetType().Name)));
        Try("ctor", () => typeof(Dihias).GetCustomAttributesData().Last().Constructor + " " + typeof(Dihias).GetCustomAttributesData().Last().NamedArguments[0].IsField + " " + typeof(Dihias).GetCustomAttributesData().Last().NamedArguments[1].MemberInfo);
    }

    static void Body5()
    {
        var m = typeof(Array).GetMethod("Empty")!; foreach (var t in new[] { typeof(object), typeof(int), typeof(List<int>), typeof(DateTime), typeof(int[]), typeof(Dictionary<string, List<int>>), typeof(int?), typeof(X.Y) }) Printed.Say(m.MakeGenericMethod(t));
        Printed.Say(m); Printed.Say(typeof(Enumerable).GetMethods().First(x => x.Name == "Select").MakeGenericMethod(typeof(int), typeof(X)));
        Printed.Say(Enum.TryParse<DayOfWeek>("monday".AsSpan(), true, out var d) + " " + d + " " + Enum.TryParse("Friday".AsSpan(), out d) + " " + d + " " + Enum.TryParse(typeof(DayOfWeek), "Sunday".AsSpan(), out var o) + " " + o);
        void Try(Func<object?> f) { try { Printed.Say(f() ?? "null"); } catch (Exception e) { Printed.Say(e.GetType().Name + ": " + e.Message); } }
        Try(() => Enum.Parse<B>("Satu, Dua")); Try(() => Enum.Parse<B>("300")); Try(() => Enum.Parse<B>(" +4 ")); Try(() => Enum.Parse<B>("-1")); Try(() => Enum.Parse<B>("")); Try(() => Enum.Parse<B>(null!)); Try(() => Enum.Parse<B>("satu")); Try(() => Enum.Parse<B>("satu", true)); Try(() => Enum.Parse(typeof(B), "Empat")); Try(() => Enum.Parse(typeof(B), "EMPAT", true)); Try(() => Enum.Parse<B>("Dua".AsSpan())); Try(() => Enum.Parse<B>("dua".AsSpan(), true)); Try(() => Enum.Parse(typeof(B), "Dua,Empat".AsSpan())); Try(() => Enum.Parse<B>("1,Dua")); Try(() => Enum.Parse<B>("7")); Try(() => Enum.Parse(typeof(int), "7"));
        Try(() => Enum.TryParse<B>("x", out var b) + " " + b); Try(() => Enum.TryParse<B>("256", out var b) + " " + b); Try(() => Enum.TryParse(typeof(B), "x", out var b) + " " + (b ?? "null")); Try(() => Enum.TryParse(typeof(B), "DUA", true, out var b) + " " + b); Try(() => Enum.TryParse<B>(null, out var b) + " " + b); Try(() => Enum.TryParse<B>("dua".AsSpan(), true, out var b) + " " + b);
    }
}

interface IGrow { Tree Grow(); }
abstract class Tree : IGrow { public abstract Tree Grow(); public abstract IReadOnlyList<object> Kind { get; } public override string ToString() => "a " + GetType().Name; }
class Oak : Tree { public int Rings = 7; public override Oak Grow() => this; public override IReadOnlyList<string> Kind => ["quercus"]; }
class YoungOak : Oak { public override YoungOak Grow() => new YoungOak { Rings = 1 }; public override string[] Kind => ["q", "r"]; }
class PlainOak : Oak { public override Oak Grow() => new YoungOak(); }
class Copier { public virtual object Copy<T>(T x) => x!; }
class ListCopier : Copier { public override List<int> Copy<T>(T x) => [1]; }
class Induk { public Induk(object o) { } }
class Turunan : Induk { public Turunan(object o) : base(o) { } internal Turunan(int n) : base(n) { } public string? Nama { get; set; } public void Sapa(string a, string? b) { } }
class Dua { public Dua(object o) { } public Dua(IEnumerable<char> o) { } public void F(object o) { } public void F(IEnumerable<int> o) { } public void G(long a) { } public void G(double a) { } }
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
#nullable disable
class Lama { public string S { get; set; } }
#nullable enable
[System.ComponentModel.Description("anak")] class Anak { public string? Nama { get; set; } public string Wajib { get; set; } = ""; public List<string?> Banyak { get; set; } = []; public int N { get; set; } public int? M { get; set; } public string?[] A { get; set; } = []; public string? F = null; public Dictionary<string, object?>? K { get; set; } public void Sapa(string a, string? b, int d, Lama l) { } public string? Balik() => null; }
enum Suhu { Dingin, Panas = 5 }
class TandaAttribute(string a, Suhu s, params object?[] sisa) : Attribute { public string A = a; public Suhu S { get; set; } = s; public Type? T; public int[]? Isi { get; set; } public object?[] Sisa = sisa; }
[Tanda("x\"y", Suhu.Panas, 1, "dua", null, typeof(int), Suhu.Dingin, new[] { 1L, 2 }, T = typeof(List<>), Isi = new[] { 3, 4 }, S = Suhu.Dingin)] class Dihias { [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "wajib")][System.ComponentModel.DisplayName("Nama lengkap")][System.Xml.Serialization.XmlIgnore] public string? P { get; set; } }
class X { public class Y { } }
enum B : byte { Nol, Satu, Dua = 2, Empat = 4 }

}
