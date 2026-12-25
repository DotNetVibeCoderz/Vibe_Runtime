using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace System.Globalization
{
    [Flags]
    public enum CompareOptions { None = 0, IgnoreCase = 1, IgnoreNonSpace = 2, IgnoreSymbols = 4, IgnoreKanaType = 8, IgnoreWidth = 16, NumericOrdering = 32, StringSort = 0x20000000, Ordinal = 0x40000000, OrdinalIgnoreCase = 0x10000000 }

    /// <summary>Comparing as String.Compare does; of the options, ignoring case
    /// and comparing ordinally.</summary>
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

    public sealed class TargetParameterCountException : ApplicationException
    {
        public TargetParameterCountException() { }
        public TargetParameterCountException(string message) : base(message) { }
        public TargetParameterCountException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>What an attribute was written with, read without making the
    /// attribute.</summary>
    public class CustomAttributeData
    {
        ConstructorInfo _constructor;
        Type _type;
        IList<CustomAttributeTypedArgument> _arguments = Array.Empty<CustomAttributeTypedArgument>();
        IList<CustomAttributeNamedArgument> _named = Array.Empty<CustomAttributeNamedArgument>();

        protected CustomAttributeData() { }
        public virtual Type AttributeType => _type;
        public virtual ConstructorInfo Constructor => _constructor;
        public virtual IList<CustomAttributeTypedArgument> ConstructorArguments => _arguments;
        public virtual IList<CustomAttributeNamedArgument> NamedArguments => _named;
        public static IList<CustomAttributeData> GetCustomAttributes(MemberInfo target) => Of(target);
        public static IList<CustomAttributeData> GetCustomAttributes(Assembly target) => Of(target);
        public static IList<CustomAttributeData> GetCustomAttributes(Module target) => Of(target);
        public static IList<CustomAttributeData> GetCustomAttributes(ParameterInfo target) => Of(target);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern object[] Read(object target);

        /// <summary>Five values an attribute: see attribute_data.rs.</summary>
        public static IList<CustomAttributeData> Of(object target)
        {
            ArgumentNullException.ThrowIfNull(target);
            object[] raw = Read(target);
            var found = new CustomAttributeData[raw.Length / 5];
            for (int n = 0; n < found.Length; n++)
            {
                var type = (Type)raw[5 * n + 1];
                object[] types = (object[])raw[5 * n + 2], values = (object[])raw[5 * n + 3], named = (object[])raw[5 * n + 4];
                var arguments = new CustomAttributeTypedArgument[values.Length];
                for (int k = 0; k < values.Length; k++) arguments[k] = Argument((Type)types[k], values[k]);
                var names = new CustomAttributeNamedArgument[named.Length / 4];
                for (int k = 0; k < names.Length; k++)
                    names[k] = new CustomAttributeNamedArgument(Member(type, (string)named[4 * k], (bool)named[4 * k + 1]), Argument((Type)named[4 * k + 2], named[4 * k + 3]));
                // .NET gives them in the order the type declares them.
                Array.Sort(names, (a, b) => Order(type, a.MemberInfo) - Order(type, b.MemberInfo));
                found[n] = new CustomAttributeData { _constructor = (ConstructorInfo)raw[5 * n], _type = type, _arguments = Array.AsReadOnly(arguments), _named = Array.AsReadOnly(names) };
            }
            return Array.AsReadOnly(found);
        }

        static int Order(Type type, MemberInfo member)
        {
            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            return member is FieldInfo f ? Array.IndexOf(type.GetFields(All), f) : 1000 + Array.IndexOf(type.GetProperties(All), (PropertyInfo)member);
        }

        static MemberInfo Member(Type type, string name, bool field)
        {
            for (Type t = type; t != null; t = t.BaseType)
            {
                const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                MemberInfo m = field ? t.GetField(name, Own) : t.GetProperty(name, Own);
                if (m != null) return m;
            }
            return null;
        }

        static CustomAttributeTypedArgument Argument(Type type, object value)
        {
            if (!type.IsArray || value is not object[] parts) return new CustomAttributeTypedArgument(type, value);
            var elements = new CustomAttributeTypedArgument[parts.Length / 2];
            for (int n = 0; n < elements.Length; n++) elements[n] = Argument((Type)parts[2 * n], parts[2 * n + 1]);
            return new CustomAttributeTypedArgument(type, Array.AsReadOnly(elements));
        }

        public override string ToString()
        {
            var parts = new List<string>();
            foreach (var a in ConstructorArguments) parts.Add(a.ToString());
            foreach (var a in NamedArguments) parts.Add(a.ToString());
            return "[" + AttributeType.FullName + "(" + string.Join(", ", parts) + ")]";
        }
    }

    public readonly struct CustomAttributeTypedArgument : IEquatable<CustomAttributeTypedArgument>
    {
        public CustomAttributeTypedArgument(Type argumentType, object value) { ArgumentType = argumentType ?? throw new ArgumentNullException(nameof(argumentType)); Value = value; }
        public CustomAttributeTypedArgument(object value) { Value = value ?? throw new ArgumentNullException(nameof(value)); ArgumentType = value.GetType(); }
        public Type ArgumentType { get; }
        public object Value { get; }
        public bool Equals(CustomAttributeTypedArgument other) => ArgumentType == other.ArgumentType && object.Equals(Value, other.Value);
        public override bool Equals(object obj) => obj is CustomAttributeTypedArgument other && Equals(other);
        public override int GetHashCode() => (Value?.GetHashCode() ?? 0) ^ (ArgumentType?.GetHashCode() ?? 0);
        public static bool operator ==(CustomAttributeTypedArgument left, CustomAttributeTypedArgument right) => left.Equals(right);
        public static bool operator !=(CustomAttributeTypedArgument left, CustomAttributeTypedArgument right) => !left.Equals(right);
        public override string ToString() => Text(false);

        internal string Text(bool typed)
        {
            if (ArgumentType == null) return "";
            if (ArgumentType.IsEnum) return typed ? Value.ToString() : "(" + ArgumentType.FullName + ")" + Value;
            if (Value == null) return typed ? "null" : "(" + ArgumentType.Name + ")null";
            if (ArgumentType == typeof(string)) return "\"" + Value + "\"";
            if (ArgumentType == typeof(char)) return "'" + Value + "'";
            if (Value is Type t) return "typeof(" + t.FullName + ")";
            if (Value is IList<CustomAttributeTypedArgument> list)
            {
                Type element = ArgumentType.GetElementType();
                var parts = new string[list.Count];
                for (int n = 0; n < parts.Length; n++) parts[n] = list[n].Text(element != typeof(object));
                return "new " + (element.IsEnum ? element.FullName : element.Name) + "[" + parts.Length + "] { " + string.Join(", ", parts) + " }";
            }
            return typed ? Value.ToString() : "(" + ArgumentType.Name + ")" + Value;
        }
    }

    public readonly struct CustomAttributeNamedArgument : IEquatable<CustomAttributeNamedArgument>
    {
        public CustomAttributeNamedArgument(MemberInfo memberInfo, object value) : this(memberInfo, new CustomAttributeTypedArgument(TypeOf(memberInfo), value)) { }
        public CustomAttributeNamedArgument(MemberInfo memberInfo, CustomAttributeTypedArgument typedArgument) { MemberInfo = memberInfo ?? throw new ArgumentNullException(nameof(memberInfo)); TypedValue = typedArgument; }
        static Type TypeOf(MemberInfo member) => member switch { FieldInfo f => f.FieldType, PropertyInfo p => p.PropertyType, null => throw new ArgumentNullException("memberInfo"), _ => throw new ArgumentException("The member must be either a field or a property.") };
        public MemberInfo MemberInfo { get; }
        public string MemberName => MemberInfo.Name;
        public bool IsField => MemberInfo is FieldInfo;
        public CustomAttributeTypedArgument TypedValue { get; }
        public bool Equals(CustomAttributeNamedArgument other) => MemberInfo == other.MemberInfo && TypedValue == other.TypedValue;
        public override bool Equals(object obj) => obj is CustomAttributeNamedArgument other && Equals(other);
        public override int GetHashCode() => MemberInfo?.GetHashCode() ?? 0;
        public static bool operator ==(CustomAttributeNamedArgument left, CustomAttributeNamedArgument right) => left.Equals(right);
        public static bool operator !=(CustomAttributeNamedArgument left, CustomAttributeNamedArgument right) => !left.Equals(right);
        public override string ToString() => MemberInfo == null ? "" : MemberInfo.Name + " = " + TypedValue.Text(TypeOf(MemberInfo) != typeof(object));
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

        public static MemberInfo[] GetMember(Type t, string name) => GetMember(t, name, Public);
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

        public static MethodInfo BaseDefinition(MethodInfo m) => AsDeclared(Introduced(m));

        /// <summary>The method as its own type lists it, whoever it was asked of.</summary>
        static MethodInfo AsDeclared(MethodInfo m)
        {
            if (m.ReflectedType == m.DeclaringType) return m;
            foreach (var o in m.DeclaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (o.Name == m.Name && o.MetadataToken == m.MetadataToken) return o;
            return m;
        }

        static MethodInfo Introduced(MethodInfo m)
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
            MemberInfo m => CustomAttributeExtensions.GetCustomAttributes(m, type ?? typeof(Attribute), inherit).ToArray(),
            _ => throw new ArgumentNullException(nameof(element)),
        };
        public static Attribute AttributeOf(object element, Type type, bool inherit)
        {
            var found = AttributesOf(element, type, inherit);
            return found.Length == 0 ? null : found.Length == 1 ? found[0] : throw new AmbiguousMatchException("Multiple custom attributes of the same type found.");
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public static class IsVolatile { }

    // How the native code behind `delegate* unmanaged[...]` is called.
    public class CallConvCdecl { }
    public class CallConvFastcall { }
    public class CallConvMemberFunction { }
    public class CallConvStdcall { }
    public class CallConvSuppressGCTransition { }
    public class CallConvSwift { }
    public class CallConvThiscall { }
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
        protected void WriteEvent(int eventId, int arg1, string arg2) { }
        protected void WriteEvent(int eventId, long arg1, long arg2, long arg3) { }
        protected void WriteEvent(int eventId, long arg1, byte[] arg2) { }
        protected void WriteEvent(int eventId, byte[] arg1) { }
        protected void WriteEvent(int eventId, params object[] args) { }
        protected unsafe void WriteEventCore(int eventId, int eventDataCount, EventData* data) { }
        protected unsafe void WriteEventWithRelatedActivityIdCore(int eventId, Guid* relatedActivityId, int eventDataCount, EventData* data) { }
        protected void WriteEventWithRelatedActivityId(int eventId, Guid relatedActivityId, params object[] args) { }
        public void Write(string eventName, EventSourceOptions options) { }
        public void Write<T>(string eventName, T data) { }
        public void Write<T>(string eventName, EventSourceOptions options, T data) { }
        public static void SetCurrentThreadActivityId(Guid activityId) { }
        public static void SetCurrentThreadActivityId(Guid activityId, out Guid oldActivityThatWillContinue) { oldActivityThatWillContinue = default; }
        public static Guid CurrentThreadActivityId => default;
        public static IEnumerable<EventSource> GetSources() => new EventSource[0];
        public static void SendCommand(EventSource eventSource, EventCommand command, IDictionary<string, string> commandArguments) { }
        public bool IsEnabled(EventLevel level, EventKeywords keywords, EventChannel channel) => false;
        public string GetTrait(string key) => null;
        public event EventHandler<EventCommandEventArgs> EventCommandExecuted { add { } remove { } }
        public override string ToString() => "EventSource(" + Name + ", " + Guid + ")";

        public struct EventData
        {
            public IntPtr DataPointer { get; set; }
            public int Size { get; set; }
        }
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
            public static implicit operator EventSourcePrimitive(sbyte value) => default;
            public static implicit operator EventSourcePrimitive(char value) => default;
            public static implicit operator EventSourcePrimitive(short value) => default;
            public static implicit operator EventSourcePrimitive(ushort value) => default;
            public static implicit operator EventSourcePrimitive(float value) => default;
            public static implicit operator EventSourcePrimitive(decimal value) => default;
            public static implicit operator EventSourcePrimitive(nint value) => default;
            public static implicit operator EventSourcePrimitive(byte[] value) => default;
            public static implicit operator EventSourcePrimitive(Enum value) => default;
        }
    }
}
