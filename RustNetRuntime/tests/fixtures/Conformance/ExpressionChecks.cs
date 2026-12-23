using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using E = System.Linq.Expressions.Expression;

namespace Conformance.Expressions;

// Expression trees: built by the compiler and by hand, compiled, visited and
// written out. Expected values were produced by dotnet.
static class ExpressionChecks
{
    static readonly ParameterExpression x = E.Parameter(typeof(int), "x"), y = E.Parameter(typeof(int), "y"), b = E.Parameter(typeof(Buah), "b"), s = E.Parameter(typeof(string), "s");
    static E C(object v) => E.Constant(v);
    static object Run(E body, params (ParameterExpression, object)[] ps) => E.Lambda(body, ps.Select(p => p.Item1)).Compile().DynamicInvoke(ps.Select(p => p.Item2).ToArray());

    delegate void Tambah(ref int x);

    public static void Run()
    {
        int k = 7; var bu = new Buah("salak", 80);
        T("add", () => ((Expression<Func<int, int>>)(a => a * 2 + 1)).Compile()(20), "41");
        T("closure", () => ((Expression<Func<int, int>>)(a => a + k)).Compile()(1), "8");
        T("str", () => ((Expression<Func<int, int, bool>>)((a, c) => a > c && c != 3 || a == 0)).ToString(), "(a, c) => (((a > c) AndAlso (c != 3)) OrElse (a == 0))");
        T("prop", () => ((Expression<Func<Buah, string>>)(q => q.Nama + "!" + q.Gram)).Compile()(bu), "salak!80");
        T("call", () => ((Expression<Func<Buah, int>>)(q => q.Kali(3) + Buah.S(1))).Compile()(bu), "341");
        T("strings", () => ((Expression<Func<string, bool>>)(q => q.StartsWith("a") && q.Length > 2 && q.ToUpper().Contains("BC"))).Compile()("abcd"), "True");
        T("cond", () => ((Expression<Func<int, string>>)(a => a > 5 ? "besar" : "kecil")).Compile()(6), "besar");
        T("new", () => ((Expression<Func<int, Buah>>)(a => new Buah { Nama = "x" + a, Gram = a, Isi = { 1, a } })).Compile()(5).Isi.Count, "2");
        T("anon", () => ((Expression<Func<int, object>>)(a => new { a, B = a * 2 })).Compile()(5), "{ a = 5, B = 10 }");
        T("arr", () => ((Expression<Func<int, int[]>>)(a => new[] { a, a + 1 })).Compile()(5).Sum(), "11");
        T("list", () => ((Expression<Func<int, List<int>>>)(a => new List<int> { a, 2 })).Compile()(5).Sum(), "7");
        T("idx", () => ((Expression<Func<int[], int>>)(a => a[1] + a.Length)).Compile()(new[] { 4, 5 }), "7");
        T("nested", () => ((Expression<Func<int[], int>>)(a => a.Where(z => z > k).Select(z => z * a.Length).Sum())).Compile()(new[] { 4, 8, 9 }), "51");
        T("curry", () => ((Expression<Func<int, Func<int, int>>>)(a => c => a * 10 + c)).Compile()(4)(2), "42");
        T("dec", () => ((Expression<Func<decimal, decimal>>)(a => a * 2.5m - 1)).Compile()(3m), "6.5");
        T("deccmp", () => ((Expression<Func<decimal, bool>>)(a => a > 2.5m)).Compile()(3m), "True");
        T("date", () => ((Expression<Func<DateTime, bool>>)(a => a.Year == 2024 && a < new DateTime(2025, 1, 1))).Compile()(new DateTime(2024, 3, 1)), "True");
        T("null1", () => ((Expression<Func<int?, bool>>)(a => a > 3)).Compile()(null), "False");
        T("null2", () => ((Expression<Func<int?, int?>>)(a => a + 3)).Compile()(4), "7");
        T("null3", () => ((Expression<Func<int?, int>>)(a => a ?? -1)).Compile()(null), "-1");
        T("null4", () => ((Expression<Func<Buah, bool>>)(a => a.Bobot == 5)).Compile()(new Buah { Bobot = 5 }), "True");
        T("null5", () => ((Expression<Func<int?, bool>>)(a => a.HasValue && a.Value == 5)).Compile()(5), "True");
        T("null6", () => ((Expression<Func<int?, bool>>)(a => a == null)).Compile()(null), "True");
        T("coal", () => ((Expression<Func<string, string>>)(a => a ?? "kosong")).Compile()(null), "kosong");
        T("enum", () => ((Expression<Func<Rasa, bool>>)(a => a == Rasa.Asam)).Compile()(Rasa.Asam), "True");
        T("conv", () => ((Expression<Func<double, int>>)(a => (int)a + (byte)30)).Compile()(5.9), "35");
        T("box", () => ((Expression<Func<int, object>>)(a => a)).Compile()(5), "5");
        T("struct", () => ((Expression<Func<Titik, int>>)(a => a.Jum() + a.X + a.Y)).Compile()(new Titik(3, 4)), "14");
        T("structop", () => ((Expression<Func<Titik, int>>)(a => (int)(a + a))).Compile()(new Titik(3, 4)), "6");
        T("is", () => ((Expression<Func<object, bool>>)(a => a is string)).Compile()("s"), "True");
        T("as", () => ((Expression<Func<object, string>>)(a => a as string)).Compile()(5) == null, "True");
        T("interp", () => ((Expression<Func<int, string>>)(a => string.Format("{0}-{1}", a, "z"))).Compile()(5), "5-z");
        T("block", () => { var t = E.Variable(typeof(int), "t"); return Run(E.Block(new[] { t }, E.Assign(t, E.Multiply(x, C(3))), E.AddAssign(t, C(4)), E.PostIncrementAssign(t), t), (x, 5)); }, "20");
        T("loop", () => { var t = E.Variable(typeof(int), "t"); var end = E.Label(typeof(int)); return Run(E.Block(new[] { t }, E.Assign(t, C(1)), E.Loop(E.IfThenElse(E.GreaterThan(x, C(1)), E.MultiplyAssign(t, E.PostDecrementAssign(x)), E.Break(end, t)), end)), (x, 5)); }, "120");
        T("try", () => { var e = E.Parameter(typeof(DivideByZeroException), "e"); return Run(E.Add(C(1), E.TryCatch(E.Divide(C(10), x), E.Catch(e, C(-7)))), (x, 0)); }, "-6");
        T("tryfin", () => { var t = E.Variable(typeof(int), "t"); return Run(E.Block(new[] { t }, E.TryFinally(E.Assign(t, C(2)), E.AddAssign(t, x)), t), (x, 5)); }, "7");
        T("filter", () => { var e = E.Parameter(typeof(Exception), "e"); return Run(E.TryCatch(E.Block(E.Throw(E.New(typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) }), C("rusak"))), C("ok")), E.Catch(e, C("salah"), E.Equal(E.Property(e, "Message"), C("lain"))), E.Catch(e, E.Property(e, "Message")))); }, "rusak");
        T("return", () => { var r = E.Label(typeof(string)); return Run(E.Block(E.IfThen(E.LessThan(x, C(0)), E.Return(r, C("neg"))), E.Label(r, C("pos"))), (x, -1)); }, "neg");
        T("switch", () => Run(E.Switch(x, C("?"), E.SwitchCase(C("satu"), C(1)), E.SwitchCase(C("banyak"), C(2), C(3))), (x, 3)), "banyak");
        T("switchs", () => Run(E.Switch(s, C(0), E.SwitchCase(C(1), C("a")), E.SwitchCase(C(2), C("b"))), (s, "b")), "2");
        T("setprop", () => Run(E.Block(E.Assign(E.Property(b, "Nama"), C("baru")), E.Assign(E.Field(b, "Gram"), C(3)), E.Property(b, "Nama")), (b, new Buah())), "baru");
        T("nestprop", () => Run(E.Assign(E.Property(E.Property(b, "Induk"), "Nama"), C("dalam")), (b, new Buah { Induk = new Buah() })), "dalam");
        T("ref", () => Run(E.Block(E.Call(b, typeof(Buah).GetMethod("Set"), x), x), (x, 5), (b, bu)), "85");
        T("index", () => { var q = new Buah(); q.Isi.Add(4); return Run(E.Block(E.Assign(E.Property(b, "Item", C(0)), C(9)), E.Property(b, "Item", C(0))), (b, q)); }, "9");
        T("arrset", () => { var a = E.Parameter(typeof(int[]), "a"); return Run(E.Block(E.Assign(E.ArrayAccess(a, C(0)), C(8)), E.ArrayIndex(a, C(0))), (a, new int[2])); }, "8");
        T("structset", () => { var t = E.Variable(typeof(Titik), "t"); return Run(E.Block(new[] { t }, E.Assign(E.Field(t, "X"), C(6)), E.Assign(E.Property(t, "Y"), C(2)), E.Call(t, "Jum", null))); }, "8");
        T("visitor", () => { Expression<Func<int, int>> f = a => a + 1; var g = E.Lambda<Func<int, int>>(new Tukar { Dari = f.Parameters[0], Ke = E.Multiply(x, C(2)) }.Visit(f.Body), x); return g + " " + g.Compile()(10); }, "x => ((x * 2) + 1) 21");
        T("invoke", () => { Expression<Func<int, int>> f = a => a + 1; return Run(E.Invoke(f, E.Invoke(f, x)), (x, 1)); }, "3");
        T("checked", () => Run(E.AddChecked(x, C(1)), (x, int.MaxValue)) , "TargetInvocationException Exception has been thrown by the target of an invocation.");
        T("lambda type", () => E.Lambda(E.Equal(x, y), x, y).Type == typeof(Func<int, int, bool>), "True");
        T("action", () => { int n = 0; Action<int> set = v => n = v; ((Action<int>)E.Lambda<Action<int>>(E.Invoke(C(set), E.Add(x, C(1))), x).Compile())(4); return n; }, "5");
        T("bool?", () => { var p = E.Parameter(typeof(bool?), "p"); return Run(E.AndAlso(p, E.Constant(false, typeof(bool?))), (p, null)) + "|" + (Run(E.OrElse(p, E.Constant(false, typeof(bool?))), (p, null)) ?? "null"); }, "False|null");
        T("memberinit", () => ((Expression<Func<int, Buah>>)(a => new Buah { Induk = new Buah { Nama = "i" } })).ToString(), "a => new Buah() {Induk = new Buah() {Nama = \"i\"}}");
        T("text", () => E.Lambda(E.Block(E.Convert(x, typeof(object)), E.Not(E.TypeIs(s, typeof(string)))), x, s).ToString() + E.Condition(E.Constant(true), x, y) + E.Coalesce(s, C("q")) + E.NewArrayInit(typeof(int), x, y), "(x, s) => { ... }IIF(True, x, y)(s ?? \"q\")new [] {x, y}");
        T("badop", () => E.Add(C("a"), C("b")), "InvalidOperationException The binary operator Add is not defined for the types 'System.String' and 'System.String'.");
        T("badarg", () => E.Call(typeof(Buah).GetMethod("S"), C("b")), "ArgumentException Expression of type 'System.String' cannot be used for parameter of type 'System.Int32' of method 'Int32 S(Int32)' (Parameter 'arg0')");
        T("hot", () => { var f = ((Expression<Func<int, int>>)(a => a * 3 + k)).Compile(); long t = 0; for (int i = 0; i < 200000; i++) t += f(i); return t; }, "60001100000");
        T("floats", () => ((Expression<Func<double, double, bool>>)((a, c) => a >= c || Math.Sqrt(a) < 1)).Compile()(double.NaN, 1), "False");
        T("uint", () => ((Expression<Func<uint, uint>>)(a => a / 2 + 1)).Compile()(uint.MaxValue), "2147483648");
        T("shift", () => ((Expression<Func<long, long>>)(a => (a << 3) >> 1 & 0xFF | 1)).Compile()(5), "21");
        T("ext", () => { Expression<Func<int, int>> f = a => a.Dua(); return f + " " + f.Compile()(4); }, "a => a.Dua() 8");
        T("bind", () => { Expression<Func<int, Buah>> f = a => new Buah { Induk = { Nama = "q" }, Isi = { a, 2 }, Bobot = a }; return f.ToString(); }, "a => new Buah() {Induk = {Nama = \"q\"}, Isi = {Void Add(Int32)(a), Void Add(Int32)(2)}, Bobot = Convert(a, Nullable`1)}");
        T("typedelegate", () => E.Lambda<Predicate<string>>(E.Equal(E.Property(s, "Length"), C(3)), s).Compile()("abc"), "True");
        T("manyparams", () => { var ps = Enumerable.Range(0, 6).Select(n => E.Parameter(typeof(int), "p" + n)).ToArray(); return E.Lambda(ps.Aggregate((E)C(0), (l, r) => E.Add(l, r)), ps).Compile().DynamicInvoke(1, 2, 3, 4, 5, 6); }, "21");
        T("closures", () => { var a = E.Variable(typeof(int), "a"); var inc = E.Lambda<Func<int>>(E.PreIncrementAssign(a)); var f = E.Lambda<Func<Func<int>>>(E.Block(new[] { a }, E.Assign(a, C(5)), inc)).Compile()(); f(); return f(); }, "7");
        T("deep", () => ((Expression<Func<int, Func<int, Func<int, int>>>>)(p => q => r => p * 100 + q * 10 + r)).Compile()(1)(2)(3), "123");
        T("reduce", () => E.AddAssign(x, C(1)).Reduce().ToString(), "(x = (x + 1))");
        T("update", () => { var m = (BinaryExpression)E.Add(x, y); return ReferenceEquals(m.Update(x, null, y), m); }, "True");
        T("byref", () => { var m = E.Parameter(typeof(int).MakeByRefType(), "m"); var f = (Tambah)E.Lambda<Tambah>(E.AddAssign(m, C(2)), m).Compile(); int v = 5; f(ref v); return v; }, "7");
    }

    static void T(string name, Func<object> f, string want)
    {
        string got;
        try { got = Convert.ToString(f(), CultureInfo.InvariantCulture); }
        catch (Exception e) { got = e.GetType().Name + " " + e.Message; }
        Program.CheckStr("expression: " + name, got, want);
    }
}

public class Buah { public string Nama { get; set; } = ""; public int Gram; public Buah Induk { get; set; } public List<int> Isi { get; } = new(); public Buah() { } public Buah(string n, int g) { Nama = n; Gram = g; } public int Kali(int x) => Gram * x; public static int S(int a) => a + 100; public void Set(ref int x) { x += Gram; } public int this[int i] { get => Isi[i]; set => Isi[i] = value; } public int? Bobot { get; set; } }
public struct Titik { public int X; public int Y { get; set; } public int Jum() => X + Y; public Titik(int x, int y) { X = x; Y = y; } public static Titik operator +(Titik a, Titik b) => new(a.X + b.X, a.Y + b.Y); public static explicit operator int(Titik t) => t.X; }
public enum Rasa { Manis = 1, Asam = 2 }
class Tukar : ExpressionVisitor { public ParameterExpression Dari; public E Ke; protected override E VisitParameter(ParameterExpression p) => p == Dari ? Ke : p; }
public static class Ekst { public static int Dua(this int a) => a * 2; }
