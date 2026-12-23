// Lists the public members of the framework types RustCLR implements natively,
// for reflection: those types have no metadata of their own. One line a member;
// `+` starts a static one, `.` a property (`.w` a writable one), `new` a constructor.

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

Type[] types =
{
    typeof(object), typeof(string), typeof(bool), typeof(char), typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint),
    typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(DateTime), typeof(TimeSpan), typeof(DateTimeOffset), typeof(Guid),
    typeof(Math), typeof(Convert), typeof(Array), typeof(Nullable<>), typeof(Exception), typeof(Uri), typeof(StringBuilder),
    typeof(List<>), typeof(Dictionary<,>), typeof(HashSet<>), typeof(Queue<>), typeof(Stack<>), typeof(LinkedList<>), typeof(KeyValuePair<,>),
    typeof(IEnumerable<>), typeof(IEnumerator<>), typeof(ICollection<>), typeof(IList<>), typeof(IDictionary<,>), typeof(ISet<>),
    typeof(IReadOnlyCollection<>), typeof(IReadOnlyList<>), typeof(IReadOnlyDictionary<,>), typeof(IEnumerable), typeof(IEnumerator), typeof(ICollection),
    typeof(IList), typeof(IDictionary), typeof(IDisposable), typeof(IComparable), typeof(IFormattable), typeof(Task), typeof(Task<>),
};

var words = new Dictionary<Type, string>
{
    [typeof(object)] = "object", [typeof(string)] = "string", [typeof(bool)] = "bool", [typeof(char)] = "char", [typeof(sbyte)] = "sbyte", [typeof(byte)] = "byte",
    [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long", [typeof(ulong)] = "ulong",
    [typeof(float)] = "float", [typeof(double)] = "double", [typeof(void)] = "void",
};

string? Spell(Type t)
{
    if (t.IsByRef) return Spell(t.GetElementType()!) is string of ? of + "&" : null;
    if (t.IsPointer || t.IsByRefLike || t.IsGenericMethodParameter) return null;
    if (words.TryGetValue(t, out string? w)) return w;
    if (t.IsGenericTypeParameter) return "!" + t.GenericParameterPosition;
    if (t.IsArray) return t.GetArrayRank() == 1 && Spell(t.GetElementType()!) is string e ? e + "[]" : null;
    if (!t.IsGenericType) return t.FullName;
    var args = t.GetGenericArguments().Select(Spell).ToArray();
    return args.Contains(null) ? null : t.GetGenericTypeDefinition().FullName + "<" + string.Join(",", args) + ">";
}

string? Params(ParameterInfo[] ps)
{
    var all = ps.Select(p => Spell(p.ParameterType)).ToArray();
    return all.Contains(null) ? null : string.Join(";", all);
}

const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
var output = new StringBuilder();
foreach (Type t in types)
{
    output.Append('@').Append(t.FullName).Append('\n');
    foreach (var c in t.GetConstructors()) if (Params(c.GetParameters()) is string p) output.Append("new(").Append(p).Append(")\n");
    foreach (var x in t.GetProperties(Declared))
    {
        if (x.PropertyType.IsByRef || Spell(x.PropertyType) is not string type || x.GetIndexParameters().Length > 0 && Params(x.GetIndexParameters()) is null || x.GetGetMethod() is not MethodInfo get) continue;
        output.Append(get.IsStatic ? "+." : ".").Append(x.GetSetMethod() != null ? "w" : "").Append(x.Name).Append('(').Append(Params(x.GetIndexParameters())).Append(')').Append(type).Append('\n');
    }
    foreach (var m in t.GetMethods(Declared))
    {
        if (m.IsGenericMethodDefinition || m.IsSpecialName && !m.Name.StartsWith("op_") || Params(m.GetParameters()) is not string p || m.ReturnType.IsByRef || Spell(m.ReturnType) is not string r) continue;
        output.Append(m.IsStatic ? "+" : "").Append(m.Name).Append('(').Append(p).Append(')').Append(r).Append('\n');
    }
}
using var stdout = Console.OpenStandardOutput();
stdout.Write(Encoding.UTF8.GetBytes(output.ToString()));
