using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace System.Threading
{
    public readonly struct AsyncLocalValueChangedArgs<T>
    {
        internal AsyncLocalValueChangedArgs(T previous, T current, bool changed) { PreviousValue = previous; CurrentValue = current; ThreadContextChanged = changed; }
        public T PreviousValue { get; }
        public T CurrentValue { get; }
        public bool ThreadContextChanged { get; }
    }

    /// <summary>A value for this thread. It does not go along into a task or a
    /// thread that is started: see docs/limitations.md.</summary>
    public sealed class AsyncLocal<T>
    {
        readonly ThreadLocal<T> _value = new ThreadLocal<T>();
        readonly Action<AsyncLocalValueChangedArgs<T>> _changed;
        public AsyncLocal() { }
        public AsyncLocal(Action<AsyncLocalValueChangedArgs<T>> valueChangedHandler) { _changed = valueChangedHandler; }
        public T Value
        {
            get => _value.Value;
            set
            {
                T old = _value.Value;
                _value.Value = value;
                if (_changed != null && !EqualityComparer<T>.Default.Equals(old, value)) _changed(new AsyncLocalValueChangedArgs<T>(old, value, false));
            }
        }
    }
}

namespace System.Globalization
{
    [Flags]
    public enum CompareOptions { None = 0, IgnoreCase = 1, IgnoreNonSpace = 2, IgnoreSymbols = 4, IgnoreKanaType = 8, IgnoreWidth = 16, NumericOrdering = 32, StringSort = 0x20000000, Ordinal = 0x40000000, OrdinalIgnoreCase = 0x10000000 }

    /// <summary>Comparing as String.Compare does; of the options, ignoring case
    /// and comparing ordinally.</summary>
    public sealed class CompareInfo
    {
        readonly string _name;
        internal CompareInfo(string name) { _name = name; }
        public string Name => _name;
        public int LCID => 127;
        public static CompareInfo GetCompareInfo(string name) => new CompareInfo(name);
        /// <summary>CultureInfo.CompareInfo.</summary>
        public static CompareInfo Of(CultureInfo culture) => new CompareInfo(culture.Name);

        static StringComparison How(CompareOptions o)
        {
            if (o == CompareOptions.Ordinal) return StringComparison.Ordinal;
            if (o == CompareOptions.OrdinalIgnoreCase) return StringComparison.OrdinalIgnoreCase;
            return (o & CompareOptions.IgnoreCase) != 0 ? StringComparison.InvariantCultureIgnoreCase : StringComparison.InvariantCulture;
        }

        public int Compare(string string1, string string2) => string.Compare(string1, string2, StringComparison.InvariantCulture);
        public int Compare(string string1, string string2, CompareOptions options) => string.Compare(string1, string2, How(options));
        public int Compare(string string1, int offset1, string string2, int offset2) => Compare(string1.Substring(offset1), string2.Substring(offset2));
        public int Compare(string string1, int offset1, int length1, string string2, int offset2, int length2) => Compare(string1.Substring(offset1, length1), string2.Substring(offset2, length2));
        public int Compare(string string1, int offset1, int length1, string string2, int offset2, int length2, CompareOptions options) => Compare(string1.Substring(offset1, length1), string2.Substring(offset2, length2), options);
        public bool IsPrefix(string source, string prefix) => source.StartsWith(prefix, StringComparison.InvariantCulture);
        public bool IsPrefix(string source, string prefix, CompareOptions options) => source.StartsWith(prefix, How(options));
        public bool IsSuffix(string source, string suffix) => source.EndsWith(suffix, StringComparison.InvariantCulture);
        public bool IsSuffix(string source, string suffix, CompareOptions options) => source.EndsWith(suffix, How(options));
        public int IndexOf(string source, char value) => source.IndexOf(value);
        public int IndexOf(string source, string value) => source.IndexOf(value, StringComparison.InvariantCulture);
        public int IndexOf(string source, char value, CompareOptions options) => source.IndexOf(value.ToString(), How(options));
        public int IndexOf(string source, string value, CompareOptions options) => source.IndexOf(value, How(options));
        public int IndexOf(string source, string value, int startIndex, CompareOptions options) => source.IndexOf(value, startIndex, How(options));
        public int IndexOf(string source, string value, int startIndex, int count, CompareOptions options) => source.IndexOf(value, startIndex, count, How(options));
        public int LastIndexOf(string source, char value) => source.LastIndexOf(value);
        public int LastIndexOf(string source, string value) => source.LastIndexOf(value, StringComparison.InvariantCulture);
        public int LastIndexOf(string source, string value, CompareOptions options) => source.LastIndexOf(value, How(options));
        public int GetHashCode(string source, CompareOptions options) => (options & (CompareOptions.IgnoreCase | CompareOptions.OrdinalIgnoreCase)) != 0 ? source.ToUpperInvariant().GetHashCode() : source.GetHashCode();
        public static bool IsSortable(string text) => text.Length > 0;
        public override bool Equals(object value) => value is CompareInfo c && c._name == _name;
        public override int GetHashCode() => _name.GetHashCode();
        public override string ToString() => "CompareInfo - " + _name;
    }

    public class CultureNotFoundException : ArgumentException
    {
        public CultureNotFoundException() { }
        public CultureNotFoundException(string message) : base(message) { }
        public CultureNotFoundException(string message, Exception innerException) : base(message, innerException) { }
        public CultureNotFoundException(string paramName, string message) : base(message, paramName) { }
        public CultureNotFoundException(string paramName, string invalidCultureName, string message) : base(message, paramName) { InvalidCultureName = invalidCultureName; }
        public virtual string InvalidCultureName { get; }
        public virtual int? InvalidCultureId => null;
    }
}

namespace System.Reflection
{
    public delegate bool TypeFilter(Type m, object filterCriteria);
    public delegate bool MemberFilter(MemberInfo m, object filterCriteria);

    public class TargetParameterCountException : ApplicationException
    {
        public TargetParameterCountException() { }
        public TargetParameterCountException(string message) : base(message) { }
        public TargetParameterCountException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>What an attribute was written with. Not kept: a member answers
    /// with an empty list, and the attributes themselves by GetCustomAttributes.</summary>
    public class CustomAttributeData
    {
        protected CustomAttributeData() { }
        public virtual Type AttributeType => null;
        public virtual ConstructorInfo Constructor => null;
        public virtual IList<CustomAttributeTypedArgument> ConstructorArguments => new List<CustomAttributeTypedArgument>();
        public virtual IList<CustomAttributeNamedArgument> NamedArguments => new List<CustomAttributeNamedArgument>();
        public static IList<CustomAttributeData> GetCustomAttributes(MemberInfo target) => new List<CustomAttributeData>();
        public static IList<CustomAttributeData> GetCustomAttributes(Assembly target) => new List<CustomAttributeData>();
        public static IList<CustomAttributeData> GetCustomAttributes(ParameterInfo target) => new List<CustomAttributeData>();
        public static IList<CustomAttributeData> None(object target) => new List<CustomAttributeData>();
    }

    public readonly struct CustomAttributeTypedArgument
    {
        public CustomAttributeTypedArgument(Type argumentType, object value) { ArgumentType = argumentType; Value = value; }
        public Type ArgumentType { get; }
        public object Value { get; }
    }

    public readonly struct CustomAttributeNamedArgument
    {
        public CustomAttributeNamedArgument(MemberInfo memberInfo, object value) { MemberInfo = memberInfo; TypedValue = new CustomAttributeTypedArgument(value?.GetType(), value); }
        public MemberInfo MemberInfo { get; }
        public string MemberName => MemberInfo.Name;
        public CustomAttributeTypedArgument TypedValue { get; }
    }

    public sealed class ConstructorInvoker
    {
        readonly ConstructorInfo _of;
        ConstructorInvoker(ConstructorInfo of) { _of = of; }
        public static ConstructorInvoker Create(ConstructorInfo constructor) => new ConstructorInvoker(constructor ?? throw new ArgumentNullException(nameof(constructor)));
        public object Invoke() => _of.Invoke(new object[0]);
        public object Invoke(object arg1) => _of.Invoke(new[] { arg1 });
        public object Invoke(object arg1, object arg2) => _of.Invoke(new[] { arg1, arg2 });
        public object Invoke(object arg1, object arg2, object arg3) => _of.Invoke(new[] { arg1, arg2, arg3 });
        public object Invoke(object arg1, object arg2, object arg3, object arg4) => _of.Invoke(new[] { arg1, arg2, arg3, arg4 });
        public object Invoke(Span<object> arguments) => _of.Invoke(arguments.ToArray());
    }

    public sealed class MethodInvoker
    {
        readonly MethodBase _of;
        MethodInvoker(MethodBase of) { _of = of; }
        public static MethodInvoker Create(MethodBase method) => new MethodInvoker(method ?? throw new ArgumentNullException(nameof(method)));
        public object Invoke(object obj) => _of.Invoke(obj, new object[0]);
        public object Invoke(object obj, object arg1) => _of.Invoke(obj, new[] { arg1 });
        public object Invoke(object obj, object arg1, object arg2) => _of.Invoke(obj, new[] { arg1, arg2 });
        public object Invoke(object obj, object arg1, object arg2, object arg3) => _of.Invoke(obj, new[] { arg1, arg2, arg3 });
        public object Invoke(object obj, object arg1, object arg2, object arg3, object arg4) => _of.Invoke(obj, new[] { arg1, arg2, arg3, arg4 });
        public object Invoke(object obj, Span<object> arguments) => _of.Invoke(obj, arguments.ToArray());
    }

    public static class RuntimeReflectionExtensions
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        public static IEnumerable<PropertyInfo> GetRuntimeProperties(this Type type) => type.GetProperties(All);
        public static IEnumerable<FieldInfo> GetRuntimeFields(this Type type) => type.GetFields(All);
        public static IEnumerable<MethodInfo> GetRuntimeMethods(this Type type) => type.GetMethods(All);
        public static PropertyInfo GetRuntimeProperty(this Type type, string name) => type.GetProperty(name);
        public static FieldInfo GetRuntimeField(this Type type, string name) => type.GetField(name);
        public static MethodInfo GetRuntimeMethod(this Type type, string name, Type[] parameters) => type.GetMethod(name, parameters);
        public static MethodInfo GetRuntimeBaseDefinition(this MethodInfo method) => method.GetBaseDefinition();
        public static MethodInfo GetMethodInfo(this Delegate del) => del.Method;
    }

    /// <summary>What stands for an argument left out.</summary>
    public sealed class Missing
    {
        Missing() { }
        public static readonly Missing Value = new Missing();
    }

    /// <summary>Members of System.Type and its relatives that are made of
    /// others; the natives of those names forward here.</summary>
    public static class TypeExtras
    {
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        public static Type GetInterface(Type t, string name) => GetInterface(t, name, false);
        public static Type GetInterface(Type t, string name, bool ignoreCase)
        {
            var how = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (Type i in t.GetInterfaces()) if (i.Name.Equals(name, how) || name.Contains('.') && (i.FullName ?? "").Equals(name, how)) return i;
            return null;
        }

        public static Type[] FindInterfaces(Type t, TypeFilter filter, object criteria)
        {
            var found = new List<Type>();
            foreach (Type i in t.GetInterfaces()) if (filter(i, criteria)) found.Add(i);
            return found.ToArray();
        }

        public static MemberInfo[] GetMembers(Type t) => GetMembers(t, Public);
        public static MemberInfo[] GetMembers(Type t, BindingFlags flags)
        {
            var all = new List<MemberInfo>();
            foreach (var m in t.GetMethods(flags)) all.Add(m);
            foreach (var c in t.GetConstructors(flags)) all.Add(c);
            foreach (var p in t.GetProperties(flags)) all.Add(p);
            foreach (var e in t.GetEvents(flags)) all.Add(e);
            foreach (var f in t.GetFields(flags)) all.Add(f);
            return all.ToArray();
        }

        public static MemberInfo[] GetMember(Type t, string name, BindingFlags flags) => Named(GetMembers(t, flags), name, MemberTypes.All, (flags & BindingFlags.IgnoreCase) != 0);
        public static MemberInfo[] GetMember(Type t, string name, MemberTypes type, BindingFlags flags) => Named(GetMembers(t, flags), name, type, (flags & BindingFlags.IgnoreCase) != 0);
        static MemberInfo[] Named(MemberInfo[] all, string name, MemberTypes type, bool ignoreCase)
        {
            var found = new List<MemberInfo>();
            bool start = name.EndsWith('*');
            if (start) name = name.Substring(0, name.Length - 1);
            var how = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var m in all) if ((m.MemberType & type) != 0 && (start ? m.Name.StartsWith(name, how) : m.Name.Equals(name, how))) found.Add(m);
            return found.ToArray();
        }

        public static PropertyInfo GetProperty(Type t, string name, Type returnType) => t.GetProperty(name) is PropertyInfo p && (returnType == null || p.PropertyType == returnType) ? p : null;
        public static PropertyInfo GetProperty(Type t, string name, Type returnType, Type[] types) => Pick(t, name, Public, returnType, types);
        public static PropertyInfo GetProperty(Type t, string name, Type returnType, Type[] types, object modifiers) => Pick(t, name, Public, returnType, types);
        public static PropertyInfo GetProperty(Type t, string name, BindingFlags flags, object binder, Type returnType, Type[] types, object modifiers) => Pick(t, name, flags, returnType, types);
        static PropertyInfo Pick(Type t, string name, BindingFlags flags, Type returnType, Type[] types)
        {
            var how = (flags & BindingFlags.IgnoreCase) != 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var p in t.GetProperties(flags))
            {
                if (!p.Name.Equals(name, how) || returnType != null && p.PropertyType != returnType) continue;
                var index = p.GetIndexParameters();
                if (index.Length != (types?.Length ?? 0)) continue;
                bool same = true;
                for (int i = 0; i < index.Length; i++) same &= index[i].ParameterType == types[i];
                if (same) return p;
            }
            return null;
        }

        public static bool IsSubclassOf(Type t, Type c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            for (Type b = t.BaseType; b != null; b = b.BaseType) if (b == c) return true;
            return false;
        }

        public static object NoDefault(bool optional) => optional ? Missing.Value : DBNull.Value;
        public static TypeCode GetTypeCode(Type t) => ConvertObjects.Code(t);
        public static Type[] GenericTypeArguments(Type t) => IsConstructed(t) ? t.GetGenericArguments() : new Type[0];
        public static bool IsConstructed(Type t) => t.IsGenericType && !t.IsGenericTypeDefinition;
        public static string QualifiedName(Type t) => t.FullName == null ? null : t.FullName + ", " + t.Assembly.FullName;
        public static Type GetType(string name, bool throwOnError) => GetType(name, throwOnError, false);
        public static Type GetType(string name, bool throwOnError, bool ignoreCase) => Type.GetType(name) ?? (throwOnError ? throw new TypeLoadException("Could not load type '" + name + "'.") : null);
        public static Type GetTypeOf(Assembly a, string name, bool throwOnError) => a.GetType(name) ?? (throwOnError ? throw new TypeLoadException("Could not load type '" + name + "' from assembly '" + a.FullName + "'.") : null);
        public static int Rank(Type t)
        {
            if (!t.IsArray) throw new ArgumentException("Must be an array type.");
            string n = t.Name;
            int rank = 1;
            for (int i = n.LastIndexOf('['); i < n.Length; i++) if (n[i] == ',') rank++;
            return rank;
        }
        public static TypeAttributes Attributes(Type t) =>
            (t.IsPublic ? TypeAttributes.Public : 0) | (t.IsAbstract ? TypeAttributes.Abstract : 0) | (t.IsSealed ? TypeAttributes.Sealed : 0) | (t.IsInterface ? TypeAttributes.Interface | TypeAttributes.Abstract : 0);

        public static Type[] ExportedTypes(Assembly a)
        {
            var types = new List<Type>();
            foreach (Type t in a.GetTypes()) if (t.IsPublic || t.IsNested && t.DeclaringType.IsPublic && t.IsNestedPublic) types.Add(t);
            return types.ToArray();
        }

        public static MethodInfo BaseDefinition(MethodInfo m)
        {
            if (!m.IsVirtual) return m;
            var mine = m.GetParameters();
            MethodInfo first = m;
            for (Type t = m.DeclaringType.BaseType; t != null; t = t.BaseType)
                foreach (var o in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (o.Name != m.Name || !o.IsVirtual) continue;
                    var theirs = o.GetParameters();
                    bool same = theirs.Length == mine.Length;
                    for (int i = 0; same && i < mine.Length; i++) same = theirs[i].ParameterType == mine[i].ParameterType;
                    if (same) first = o;
                }
            return first;
        }

        public static IEnumerable<ConstructorInfo> DeclaredConstructors(Type t) => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        public static IEnumerable<MethodInfo> DeclaredMethods(Type t) => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        public static IEnumerable<MethodInfo> DeclaredMethods(Type t, string name) { foreach (var m in DeclaredMethods(t)) if (m.Name == name) yield return m; }
        public static IEnumerable<PropertyInfo> DeclaredProperties(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        public static IEnumerable<FieldInfo> DeclaredFields(Type t) => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        public static IEnumerable<Type> ImplementedInterfaces(Type t) => t.GetInterfaces();

        // System.Attribute's static lookups: the element is any of these.
        public static Attribute[] AttributesOf(object element, Type type, bool inherit) => element switch
        {
            Assembly a => a.GetCustomAttributes(type ?? typeof(Attribute)).ToArray(),
            Module m => m.GetCustomAttributes(type ?? typeof(Attribute)).ToArray(),
            ParameterInfo p => p.GetCustomAttributes(type ?? typeof(Attribute)).ToArray(),
            MemberInfo m => m.GetCustomAttributes(type ?? typeof(Attribute)).ToArray(),
            _ => throw new ArgumentNullException(nameof(element)),
        };
        public static Attribute AttributeOf(object element, Type type, bool inherit)
        {
            var found = AttributesOf(element, type, inherit);
            return found.Length == 0 ? null : found.Length == 1 ? found[0] : throw new AmbiguousMatchException("Multiple custom attributes of the same type found.");
        }

        public static int BinarySearch(Array a, object value) => BinarySearch(a, value, null);
        public static int BinarySearch(Array a, object value, System.Collections.IComparer comparer)
        {
            int low = 0, high = a.Length - 1;
            while (low <= high)
            {
                int mid = low + ((high - low) >> 1);
                object o = a.GetValue(mid);
                int c = comparer != null ? comparer.Compare(o, value) : o == null ? (value == null ? 0 : -1) : ((IComparable)o).CompareTo(value);
                if (c == 0) return mid;
                if (c < 0) low = mid + 1; else high = mid - 1;
            }
            return ~low;
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public static class IsVolatile { }
}

namespace System.Diagnostics.Tracing
{
    public enum EventLevel { LogAlways, Critical, Error, Warning, Informational, Verbose }
    [Flags] public enum EventKeywords : long { None = 0, All = -1 }
    public enum EventCommand { Update = 0, SendManifest = -1, Enable = -2, Disable = -3 }
    public enum EventOpcode { Info = 0, Start = 1, Stop = 2 }
    public enum EventTask { None = 0 }
    [Flags] public enum EventSourceSettings { Default = 0, ThrowOnEventWriteErrors = 1, EtwManifestEventFormat = 4, EtwSelfDescribingEventFormat = 8 }

    [AttributeUsage(AttributeTargets.Class)] public sealed class EventSourceAttribute : Attribute { public string Name { get; set; } public string Guid { get; set; } public string LocalizationResources { get; set; } }
    [AttributeUsage(AttributeTargets.Method)] public sealed class NonEventAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class EventAttribute : Attribute
    {
        public EventAttribute(int eventId) { EventId = eventId; }
        public int EventId { get; }
        public EventLevel Level { get; set; } = EventLevel.Informational;
        public EventKeywords Keywords { get; set; }
        public EventOpcode Opcode { get; set; }
        public EventTask Task { get; set; }
        public string Message { get; set; }
        public byte Version { get; set; }
    }

    public class EventCommandEventArgs : EventArgs
    {
        internal EventCommandEventArgs() { }
        public EventCommand Command => EventCommand.Disable;
        public IDictionary<string, string> Arguments => null;
    }

    /// <summary>Nobody listens here: an event source is never enabled, and what
    /// it writes goes nowhere.</summary>
    public class EventSource : IDisposable
    {
        protected EventSource() { Name = GetType().Name; }
        protected EventSource(bool throwOnEventWriteErrors) : this() { }
        protected EventSource(EventSourceSettings settings) : this() { }
        protected EventSource(EventSourceSettings settings, params string[] traits) : this() { }
        public EventSource(string eventSourceName) { Name = eventSourceName; }
        public EventSource(string eventSourceName, EventSourceSettings config) { Name = eventSourceName; }
        public string Name { get; }
        public Guid Guid => default;
        public Exception ConstructionException => null;
        public EventSourceSettings Settings => EventSourceSettings.Default;
        public bool IsEnabled() => false;
        public bool IsEnabled(EventLevel level, EventKeywords keywords) => false;
        protected virtual void OnEventCommand(EventCommandEventArgs command) { }
        public void Write(string eventName) { }
        protected void WriteEvent(int eventId) { }
        protected void WriteEvent(int eventId, int arg1) { }
        protected void WriteEvent(int eventId, int arg1, int arg2) { }
        protected void WriteEvent(int eventId, int arg1, int arg2, int arg3) { }
        protected void WriteEvent(int eventId, long arg1) { }
        protected void WriteEvent(int eventId, long arg1, long arg2) { }
        protected void WriteEvent(int eventId, long arg1, string arg2) { }
        protected void WriteEvent(int eventId, string arg1) { }
        protected void WriteEvent(int eventId, string arg1, int arg2) { }
        protected void WriteEvent(int eventId, string arg1, int arg2, int arg3) { }
        protected void WriteEvent(int eventId, string arg1, long arg2) { }
        protected void WriteEvent(int eventId, string arg1, string arg2) { }
        protected void WriteEvent(int eventId, string arg1, string arg2, string arg3) { }
        protected void WriteEvent(int eventId, params object[] args) { }
        protected void WriteEvent(int eventId, params EventSourcePrimitive[] args) { }
        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool disposing) { }

        public readonly struct EventSourcePrimitive
        {
            public static implicit operator EventSourcePrimitive(bool value) => default;
            public static implicit operator EventSourcePrimitive(byte value) => default;
            public static implicit operator EventSourcePrimitive(int value) => default;
            public static implicit operator EventSourcePrimitive(uint value) => default;
            public static implicit operator EventSourcePrimitive(long value) => default;
            public static implicit operator EventSourcePrimitive(ulong value) => default;
            public static implicit operator EventSourcePrimitive(double value) => default;
            public static implicit operator EventSourcePrimitive(string value) => default;
            public static implicit operator EventSourcePrimitive(Guid value) => default;
            public static implicit operator EventSourcePrimitive(DateTime value) => default;
        }
    }
}
