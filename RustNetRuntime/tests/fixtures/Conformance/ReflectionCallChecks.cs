using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance.Reflected;

// Members called through reflection: ref and out, virtual, wrapped exceptions,
// and what a member writes itself as. Expected values were produced by dotnet.
static class ReflectionCallChecks
{
    static void Last(out char c) => c = '\uffff';

    public static void Run()
    {
        T("f2", () => typeof(Func<,>).MakeGenericType(typeof(int), typeof(string)), "System.Func`2[System.Int32,System.String]");
        T("f9", () => typeof(Func<,,,,,,,,>).GetGenericArguments().Length, "9"); T("a8", () => typeof(Action<,,,,,,,>).IsGenericTypeDefinition, "True");
        T("virt", () => typeof(A).GetMethod("Halo").Invoke(new B(), null), "B"); T("iface", () => typeof(IH).GetMethod("Halo").Invoke(new B(), null), "B"); T("tostr", () => typeof(object).GetMethod("ToString").Invoke(new B(), null), "aa");
        T("virtdel", () => ((Func<string>)typeof(A).GetMethod("Halo").CreateDelegate(typeof(Func<string>), new B()))(), "B");
        T("byref", () => typeof(int).MakeByRefType() + " " + typeof(int).MakeByRefType().IsByRef + " " + typeof(int).MakeByRefType().GetElementType() + " " + (typeof(int).MakeByRefType() == typeof(int).MakeByRefType()) + " " + typeof(int).IsByRef + " " + typeof(int).MakeByRefType().Name, "System.Int32& True System.Int32 True False Int32&");
        T("out", () => { var a = new object[] { 4, null, "x" }; typeof(B).GetMethod("Out").Invoke(new B(), a); return a[1] + "" + a[2]; }, "8x!");
        T("outp", () => string.Join(",", typeof(B).GetMethod("Out").GetParameters().Select(p => p.ParameterType + ":" + p.IsOut + ":" + p.ParameterType.IsByRef)), "System.Int32:False:False,System.Int32&:True:True,System.String&:False:True");
        T("parse", () => { var m = typeof(int).GetMethod("TryParse", new[] { typeof(string), typeof(int).MakeByRefType() }); var a = new object[] { "42", null }; return m.Invoke(null, a) + " " + a[1]; }, "True 42");
        T("mstr", () => typeof(B).GetMethod("Out") + " | " + typeof(B).GetMethod("Coba") + " | " + typeof(List<int>).GetMethod("Add") + " | " + typeof(string).GetMethod("IsNullOrEmpty") + " | " + typeof(A).GetMethod("Halo"), "Void Out(Int32, Int32 ByRef, System.String ByRef) | Boolean Coba(System.String, System.DateTime ByRef) | Void Add(Int32) | Boolean IsNullOrEmpty(System.String) | System.String Halo()");
        T("pstr", () => typeof(A).GetProperties().Length + " " + typeof(string).GetProperty("Length") + " " + typeof(B).GetConstructor(Type.EmptyTypes) + " " + typeof(List<int>).GetConstructor(new[] { typeof(int) }), "0 Int32 Length Void .ctor() Void .ctor(Int32)");
        T("basedef", () => typeof(B).GetMethod("Halo").GetBaseDefinition().DeclaringType.Name, "A");
        T("anon", () => { var o = new { a = 1, B = "x" }; var c = o.GetType().GetConstructors()[0]; return string.Join(",", c.GetParameters().Select(p => p.ParameterType + " " + p.Name)) + c.Invoke(new object[] { 5, "z" }); }, "System.Int32 a,System.String B{ a = 5, B = z }");
        T("nullable", () => typeof(int?).GetProperty("Value").PropertyType + " " + typeof(int?).GetProperty("HasValue").PropertyType + " " + typeof(int?).GetProperty("Value").GetValue(5), "System.Int32 System.Boolean 5");
        T("wrapped", () => { var m = typeof(Thrower).GetMethod("Go"); string s = ""; try { m.Invoke(null, new object[] { 1 }); } catch (TargetInvocationException e) { s += e.InnerException.Message; } try { m.Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[] { 2 }, null); } catch (InvalidOperationException e) { s += "|" + e.Message; } try { Activator.CreateInstance(typeof(Thrower), 3); } catch (TargetInvocationException e) { s += "|" + e.InnerException.Message; } return s; }, "no 1|no 2|no 3");
        T("arguments", () => { var m = typeof(Thrower).GetMethod("Go"); string s = ""; try { m.Invoke(null, new object[] { "x" }); } catch (ArgumentException) { s += "argument"; } try { m.Invoke(null, new object[0]); } catch (TargetParameterCountException) { s += "|count"; } try { typeof(B).GetMethod("Halo").Invoke(null, null); } catch (TargetException) { s += "|target"; } return s; }, "argument|count|target");
        T("explicit", () => { IPick p = new Picker(); return p.Pick(5) + p.Pick("x") + p.Pick<object>(null); }, "Int32:5String:xObject:");
        T("map", () => string.Join(",", typeof(Picker).GetInterfaceMap(typeof(IPick)).TargetMethods.Select(m => m.Name)), "Conformance.Reflected.IPick.Pick");
        T("chars", () => { Last(out char c); Span<char> four = stackalloc char[4]; "abc".AsSpan().CopyTo(four); four[3] = c; return (int)c + " " + (int)four[3] + four[..3].ToString() + (c == '\uffff'); }, "65535 65535abcTrue");
        T("wide", () => { Span<long> n = stackalloc long[3]; n[1] = -5; n.Slice(1).CopyTo(n); Span<byte> small = stackalloc byte[2]; small.Fill(200); return n[0] + "," + n[1] + "," + (small[0] + small[1]) + new long[] { -5 }.AsSpan().TryCopyTo(n) + new long[4].AsSpan().TryCopyTo(n); }, "-5,0,400TrueFalse");
        T("messages", () => string.Join("|", new Exception[] { new FileNotFoundException("f", "g.txt"), new TimeoutException("t"), new KeyNotFoundException(), new InvalidCastException("c", new Exception("in")), new OverflowException("o") }.Select(e => e.Message + (e.InnerException?.Message ?? "") + (e as FileNotFoundException)?.FileName)), "fg.txt|t|The given key was not present in the dictionary.|cin|o");
        T("flags", () => $"{(Shade)3} {(F)3} {(F)7} {(F)3:D} {(F)3:X} {Big.X:X} {(Shade)3:F} {Shade.Dark:G} {F.A:D}", "3 A, B 7 3 00000003 FFFFFFFFFFFFFFFF 3 Dark 1");
        T("flagtext", () => ((Enum)(object)Shade.Dark).ToString("d") + Big.X.ToString("D") + Convert.ToInt32(Shade.Dark) + Convert.ToUInt64(Big.X) + string.Format("{0:D}|{0:x}|{0}", F.B), "1184467440737095516151184467440737095516152|00000002|B");
    }

    static void T(string name, Func<object> f, string want)
    {
        string got;
        try { got = Convert.ToString(f(), CultureInfo.InvariantCulture); }
        catch (Exception e) { got = e.GetType().Name + " " + e.Message; }
        Program.CheckStr("reflection: " + name, got, want);
    }
}

interface IH { string Halo(); }
class A : IH { public virtual string Halo() => "A"; public override string ToString() => "aa"; }
class B : A { public override string Halo() => "B"; public void Out(int a, out int b, ref string c) { b = a * 2; c += "!"; } public static bool Coba(string s, out DateTime d) { d = default; return false; } }
interface IPick { string Pick<T>(T value); }
class Picker : IPick { string IPick.Pick<T>(T value) => typeof(T).Name + ":" + value; }
class Thrower { public Thrower(int n) => throw new InvalidOperationException("no " + n); public static void Go(int n) => throw new InvalidOperationException("no " + n); }
enum Shade { Light, Dark }
[Flags] enum F { A = 1, B = 2 }
enum Big : ulong { X = ulong.MaxValue }
