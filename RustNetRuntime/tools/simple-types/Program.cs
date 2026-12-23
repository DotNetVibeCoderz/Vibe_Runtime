using System.Reflection;
using System.Text;

// simple-types <known types> <output .cs> [assemblies the library pack has ...]
//
// An enum, a delegate and an exception that only has a message are their
// declaration and nothing else, so they are written from what .NET says of
// itself rather than by hand.
if (args.Length < 2)
{
    Console.Error.WriteLine("simple-types <known types> <output .cs> [assemblies the library pack has ...]");
    return 2;
}
var known = new HashSet<string>(File.ReadLines(args[0]), StringComparer.Ordinal);
var packed = new HashSet<string>(args.Skip(2), StringComparer.Ordinal);
string[] leave =
[
    "Internal", "Microsoft", "System.Runtime.Intrinsics", "System.Runtime.InteropServices.Java", "System.Runtime.InteropServices.Swift",
    "System.Runtime.InteropServices.ObjectiveC", "System.Runtime.InteropServices.Marshalling", "System.Runtime.InteropServices.ComTypes",
    "System.Runtime.InteropServices.WindowsRuntime", "System.Diagnostics.Tracing", "System.Diagnostics.Eventing", "System.Diagnostics.SymbolStore",
    "System.Security.Cryptography", "System.Security.AccessControl", "System.Formats", "System.Net.Quic", "System.Reflection.Metadata",
    "System.Reflection.PortableExecutable", "System.Security.Permissions", "System.IO.Packaging", "System.Transactions", "System.Net.PeerToPeer",
];
bool Wanted(Type t) => !t.IsNested && !known.Contains(t.FullName) && t.Namespace != null
    && !leave.Any(l => t.Namespace == l || t.Namespace.StartsWith(l + ".", StringComparison.Ordinal));

var spaces = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
string directory = Path.GetDirectoryName(typeof(object).Assembly.Location);
int enums = 0, delegates = 0, exceptions = 0;
foreach (string file in Directory.GetFiles(directory, "System.*.dll").Order(StringComparer.Ordinal))
{
    string name = Path.GetFileNameWithoutExtension(file);
    if (packed.Contains(name)) continue;
    Type[] types;
    try { types = Assembly.Load(name).GetExportedTypes(); }
    catch (Exception e) when (e is FileNotFoundException or BadImageFormatException or FileLoadException) { continue; }
    foreach (var t in types.Where(t => t.Assembly.GetName().Name == name && Wanted(t)))
    {
        string text = t.IsEnum ? Enumeration(t) : typeof(MulticastDelegate).IsAssignableFrom(t) ? Delegation(t) : typeof(Exception).IsAssignableFrom(t) ? Problem(t) : null;
        if (text == null) continue;
        if (t.IsEnum) enums++; else if (typeof(Delegate).IsAssignableFrom(t)) delegates++; else exceptions++;
        if (!spaces.TryGetValue(t.Namespace, out var of)) spaces[t.Namespace] = of = new(StringComparer.Ordinal);
        of[t.Name] = text;
    }
}

var all = new StringBuilder("// Written by tools/simple-types from what .NET " + Environment.Version.Major + " says of itself. Do not edit.\n");
foreach (var (space, of) in spaces)
{
    all.Append("\nnamespace ").Append(space).Append("\n{\n");
    foreach (string text in of.Values) all.Append(text);
    all.Append("}\n");
}
File.WriteAllText(args[1], all.ToString());
Console.WriteLine($"{enums} enums, {delegates} delegates, {exceptions} exceptions");
return 0;

static string Enumeration(Type t)
{
    var under = Enum.GetUnderlyingType(t);
    var s = new StringBuilder();
    if (t.IsDefined(typeof(FlagsAttribute), false)) s.Append("    [Flags]\n");
    s.Append("    public enum ").Append(t.Name);
    if (under != typeof(int)) s.Append(" : ").Append(under.Name);
    s.Append(" { ");
    s.AppendJoin(", ", t.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => Escape(f.Name) + " = " + f.GetRawConstantValue()));
    return s.Append(" }\n").ToString();
}

static string Delegation(Type t)
{
    var invoke = t.GetMethod("Invoke");
    if (invoke.GetParameters().Any(p => p.ParameterType.IsPointer)) return null;
    var s = new StringBuilder("    public delegate ").Append(Name(invoke.ReturnType)).Append(' ').Append(Bare(t));
    if (t.IsGenericType) s.Append('<').AppendJoin(", ", t.GetGenericArguments().Select(a => ((a.GenericParameterAttributes & GenericParameterAttributes.VarianceMask) switch { GenericParameterAttributes.Contravariant => "in ", GenericParameterAttributes.Covariant => "out ", _ => "" }) + a.Name)).Append('>');
    s.Append('(').AppendJoin(", ", invoke.GetParameters().Select(p => (p.IsOut ? "out " : p.IsIn && p.ParameterType.IsByRef ? "in " : p.ParameterType.IsByRef ? "ref " : "") + Name(p.ParameterType) + " " + Escape(p.Name)));
    return s.Append(");\n").ToString();
}

// Only one that is a message, and maybe a cause.
static string Problem(Type t)
{
    const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    if (t.IsAbstract || t.GetProperties(Own).Length > 0) return null;
    var shapes = t.GetConstructors(Own).Where(c => c.IsPublic).Select(c => string.Join(",", c.GetParameters().Select(p => p.ParameterType.Name))).ToHashSet();
    if (shapes.Count == 0 || !shapes.IsSubsetOf(new[] { "", "String", "String,Exception" })) return null;
    string Same(string arguments) => "base(" + arguments + ")";
    var s = new StringBuilder("    public ").Append(t.IsSealed ? "sealed " : "").Append("class ").Append(t.Name).Append(" : ").Append(Name(t.BaseType)).Append("\n    {\n");
    string set = "HResult = unchecked((int)0x" + ((Exception)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t) is var x && shapes.Contains("") ? ((Exception)Activator.CreateInstance(t)).HResult : x.HResult).ToString("X8") + ");";
    if (shapes.Contains("")) s.Append($"        public {t.Name}() : {Same(Quote(((Exception)Activator.CreateInstance(t)).Message))} {{ {set} }}\n");
    if (shapes.Contains("String")) s.Append($"        public {t.Name}(string message) : {Same("message")} {{ {set} }}\n");
    if (shapes.Contains("String,Exception")) s.Append($"        public {t.Name}(string message, Exception inner) : {Same("message, inner")} {{ {set} }}\n");
    return s.Append("    }\n").ToString();
}

static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
static string Escape(string n) => Microsoft.CSharp.IsKeyword(n) ? "@" + n : n;
static string Bare(Type t) => t.Name.Split('`')[0];

static string Name(Type t)
{
    if (t == typeof(void)) return "void";
    if (t.IsByRef) return Name(t.GetElementType());
    if (t.IsArray) return Name(t.GetElementType()) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
    if (t.IsGenericParameter) return t.Name;
    string full = (t.IsNested ? Name(t.DeclaringType) + "." : "global::" + t.Namespace + ".") + Bare(t);
    return t.IsGenericType ? full + "<" + string.Join(", ", t.GetGenericArguments().Select(Name)) + ">" : full;
}

static class Microsoft
{
    public static class CSharp
    {
        static readonly HashSet<string> Keywords = [.. "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while".Split(' ')];
        public static bool IsKeyword(string n) => Keywords.Contains(n);
    }
}
