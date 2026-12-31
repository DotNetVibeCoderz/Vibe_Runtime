// Lists the public members of the framework types RustCLR implements natively,
// for reflection: those types have no metadata of their own. One line a member:
//
//   +Join(separator:string;*value:object[])string      `+` static, `*` params
//   Split(separator:char;options:System.X=0)string[]   `=` a default value
//   +Where<TSource>(source:...<!!0>;...)...            a generic method
//   .wCapacity()int                                    a property, `w` writable
//   new(capacity:int)                                  a constructor
//
// types.txt lists the types: `cargo run --example native_types`. shapes.txt says
// what each is: `a` abstract, `s` sealed, `v` a value type.

using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

string runtime = RuntimeEnvironment.GetRuntimeDirectory();
var known = new Dictionary<string, Type>();
foreach (string file in Directory.GetFiles(runtime, "System*.dll").Append(Path.Combine(runtime, "mscorlib.dll")))
{
    Assembly a;
    try { a = Assembly.Load(Path.GetFileNameWithoutExtension(file)); } catch (Exception e) when (e is BadImageFormatException or FileNotFoundException) { continue; }
    foreach (Type t in a.GetExportedTypes()) known.TryAdd(t.FullName!, t);
}
// What a program has no use for, or RustBCL keeps for itself.
bool Skipped(string name) => name.StartsWith("System.Text.StringBuilder+") || name.StartsWith("System.Runtime.") && name is not ("System.Runtime.CompilerServices.RuntimeHelpers" or "System.Runtime.CompilerServices.ITuple") && !(name.Contains("Awaitable") || name.Contains("Awaiter"))
    || name.StartsWith("System.Reflection.Assembly") && name.EndsWith("Attribute") || name is "System.RuntimeTypeHandle" or "System.Threading.Volatile";
string[] more =
[
    "System.Collections.IEnumerator", "System.Collections.Generic.IEnumerator`1", "System.Collections.Generic.ISet`1", "System.Collections.Generic.IReadOnlySet`1", "System.Collections.Generic.LinkedList`1",
    "System.Collections.Generic.IComparer`1", "System.Collections.Generic.IEqualityComparer`1", "System.IDisposable", "System.IAsyncDisposable", "System.IFormattable", "System.ICloneable", "System.IEquatable`1",
    "System.Linq.IGrouping`2", "System.Linq.ILookup`2", "System.Linq.IOrderedEnumerable`1",
    "System.Runtime.CompilerServices.INotifyCompletion", "System.Runtime.CompilerServices.ICriticalNotifyCompletion",
    "System.Predicate`1", "System.Comparison`1", "System.Converter`2", "System.EventHandler", "System.EventHandler`1", "System.AsyncCallback", "System.Threading.ThreadStart", "System.Threading.ParameterizedThreadStart",
    "System.Action", .. Enumerable.Range(1, 16).Select(n => "System.Action`" + n), .. Enumerable.Range(1, 17).Select(n => "System.Func`" + n),
];
string here = args.Length > 0 ? args[0] : ".";
string Shape(Type t) => (t.IsAbstract ? "a" : "") + (t.IsSealed ? "s" : "") + (t.IsValueType ? "v" : "");
var shapes = File.ReadAllLines(Path.Combine(here, "types.txt")).Concat(more).Distinct().Where(known.ContainsKey).Order(StringComparer.Ordinal).Select(n => n + " " + Shape(known[n]) + "\n");
File.WriteAllText(Path.Combine(here, "shapes.txt"), string.Concat(shapes));
Type[] types = [.. File.ReadAllLines(Path.Combine(here, "types.txt")).Where(n => !Skipped(n)).Concat(more).Distinct().Where(known.ContainsKey).Select(n => known[n])];

var words = new Dictionary<Type, string>
{
    [typeof(object)] = "object", [typeof(string)] = "string", [typeof(bool)] = "bool", [typeof(char)] = "char", [typeof(sbyte)] = "sbyte", [typeof(byte)] = "byte",
    [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long", [typeof(ulong)] = "ulong",
    [typeof(float)] = "float", [typeof(double)] = "double", [typeof(void)] = "void",
};

// A span is spelled out in its own members and a Memory's. Elsewhere those with
// one in them are left out: reflection cannot call them.
Type[] spans = [typeof(Span<>), typeof(ReadOnlySpan<>), typeof(Memory<>), typeof(ReadOnlyMemory<>)];
bool amongSpans = false;

string Spell(Type t)
{
    if (t.IsByRef) return Spell(t.GetElementType()!) is string of ? of + "&" : null;
    if (t.IsPointer || t.IsByRefLike && !t.IsGenericParameter && !(amongSpans && t.IsGenericType && spans.Contains(t.GetGenericTypeDefinition())) || t.IsFunctionPointer) return null;
    if (words.TryGetValue(t, out string w)) return w;
    if (t.IsGenericMethodParameter) return "!!" + t.GenericParameterPosition;
    if (t.IsGenericTypeParameter) return "!" + t.GenericParameterPosition;
    if (t.IsArray) return t.GetArrayRank() == 1 && Spell(t.GetElementType()!) is string e ? e + "[]" : null;
    if (!t.IsGenericType) return t.FullName;
    var args = t.GetGenericArguments().Select(Spell).ToArray();
    return args.Contains(null) ? null : t.GetGenericTypeDefinition().FullName + "<" + string.Join(",", args) + ">";
}

string Params(ParameterInfo[] ps)
{
    var all = ps.Select(p => Spell(p.ParameterType) is string t ? (p.IsDefined(typeof(ParamArrayAttribute)) ? "*" : "") + p.Name + ":" + t + Default(p) : null).ToArray();
    return all.Contains(null) ? null : string.Join(";", all);
}

// `=n` null, `=5` a number, `=sText`; one of another kind is left out.
string Default(ParameterInfo p) => !p.HasDefaultValue ? "" : p.RawDefaultValue switch
{
    null => "=n", bool b => b ? "=b1" : "=b0", char c => "=c" + (int)c, string s => "=s" + s, int or uint or long or ulong or short or ushort or byte or sbyte => "=" + Convert.ToString(p.RawDefaultValue, CultureInfo.InvariantCulture), _ => "",
};

string Generic(MethodInfo m) => m.IsGenericMethodDefinition ? "<" + string.Join(",", m.GetGenericArguments().Select(g => g.Name)) + ">" : "";

const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
var output = new StringBuilder();
foreach (Type t in types)
{
    amongSpans = spans.Contains(t) || t == typeof(MemoryExtensions);
    output.Append('@').Append(t.FullName).Append('\n');
    foreach (var c in typeof(Delegate).IsAssignableFrom(t) ? [] : t.GetConstructors()) if (Params(c.GetParameters()) is string p) output.Append("new(").Append(p).Append(")\n");
    foreach (var x in t.GetProperties(Declared))
    {
        if (x.PropertyType.IsByRef && !amongSpans || Spell(x.PropertyType) is not string type || x.GetIndexParameters().Length > 0 && Params(x.GetIndexParameters()) is null || x.GetGetMethod() is not MethodInfo get) continue;
        output.Append(get.IsStatic ? "+." : ".").Append(x.GetSetMethod() != null ? "w" : "").Append(x.Name).Append('(').Append(Params(x.GetIndexParameters())).Append(')').Append(type).Append('\n');
    }
    foreach (var m in t.GetMethods(Declared))
    {
        if (m.IsSpecialName && !m.Name.StartsWith("op_") || Params(m.GetParameters()) is not string p || m.ReturnType.IsByRef || Spell(m.ReturnType) is not string r) continue;
        output.Append(m.IsStatic ? "+" : "").Append(m.Name).Append(Generic(m)).Append('(').Append(p).Append(')').Append(r).Append('\n');
    }
}
using var stdout = Console.OpenStandardOutput();
stdout.Write(Encoding.UTF8.GetBytes(output.ToString()));
