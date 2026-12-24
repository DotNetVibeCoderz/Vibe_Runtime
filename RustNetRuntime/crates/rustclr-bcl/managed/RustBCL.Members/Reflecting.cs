using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RustBCL.Members;

static class System_Activator
{
    public static object CreateInstance(Type type, BindingFlags bindingAttr, Binder binder, object[] args, CultureInfo culture) => CreateInstance(type, bindingAttr, binder, args, culture, null);
    public static object CreateInstance(Type type, object[] args, object[] activationAttributes) => Activator.CreateInstance(type, args);

    public static object CreateInstance(Type type, BindingFlags bindingAttr, Binder binder, object[] args, CultureInfo culture, object[] activationAttributes)
    {
        Wrong.Null(type, "type");
        if ((bindingAttr & (BindingFlags)0xFF) == 0) bindingAttr |= BindingFlags.Public | BindingFlags.Instance;
        if ((bindingAttr & BindingFlags.NonPublic) == 0) return Activator.CreateInstance(type, args);
        args ??= [];
        ConstructorInfo made = null;
        foreach (ConstructorInfo c in type.GetConstructors(bindingAttr)) if (!c.IsStatic && Suits(c.GetParameters(), args)) { made = c; break; }
        if (made == null && args.Length == 0 && type.IsValueType) return Activator.CreateInstance(type);
        return made == null ? throw new MissingMethodException("Constructor on type '" + type.FullName + "' not found.") : made.Invoke(args);
    }

    internal static bool Suits(ParameterInfo[] parameters, object[] args)
    {
        if (parameters.Length != args.Length) return false;
        for (int i = 0; i < args.Length; i++)
        {
            Type to = parameters[i].ParameterType;
            if (to.IsByRef) to = to.GetElementType();
            if (args[i] == null ? to.IsValueType && Nullable.GetUnderlyingType(to) == null : !to.IsInstanceOfType(args[i]) && !Widens(args[i].GetType(), to)) return false;
        }
        return true;
    }

    /// <summary>The conversions reflection makes on its own: an int for a long.</summary>
    static bool Widens(Type from, Type to)
    {
        if (!from.IsPrimitive || !to.IsPrimitive) return false;
        int f = (int)Type.GetTypeCode(from), t = (int)Type.GetTypeCode(to);
        return f == t || (f, t) switch
        {
            (4, 8 or 9 or 10 or 11 or 12 or 13 or 14) => true,
            (5, 7 or 9 or 11 or 13 or 14) => true,
            (6, 4 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14) => true,
            (7, 9 or 11 or 13 or 14) => true,
            (8, 9 or 10 or 11 or 12 or 13 or 14) => true,
            (9, 11 or 13 or 14) => true,
            (10, 11 or 12 or 13 or 14) => true,
            (11 or 12, 13 or 14) => true,
            (13, 14) => true,
            _ => false,
        };
    }
}

static class System_Type
{
    static bool Has(Type type, TypeAttributes mask, TypeAttributes what) => (type.Attributes & mask) == what;
    public static Type get_ReflectedType(Type type) => type.DeclaringType;
    public static Type get_UnderlyingSystemType(Type type) => type;
    public static bool get_IsTypeDefinition(Type type) => !type.HasElementType && !type.IsConstructedGenericType && !type.IsGenericParameter;
    public static bool get_IsSZArray(Type type) => type.IsArray && type.GetArrayRank() == 1;
    public static bool get_IsVariableBoundArray(Type type) => type.IsArray && type.GetArrayRank() != 1;
    public static bool get_IsFunctionPointer(Type type) => false;
    public static bool get_IsUnmanagedFunctionPointer(Type type) => false;
    public static bool get_IsImport(Type type) => Has(type, TypeAttributes.Import, TypeAttributes.Import);
    public static bool get_IsSpecialName(Type type) => Has(type, TypeAttributes.SpecialName, TypeAttributes.SpecialName);
    public static bool get_IsNestedFamANDAssem(Type type) => Has(type, TypeAttributes.VisibilityMask, TypeAttributes.NestedFamANDAssem);
    public static bool get_IsAutoLayout(Type type) => Has(type, TypeAttributes.LayoutMask, TypeAttributes.AutoLayout);
    public static bool get_IsLayoutSequential(Type type) => Has(type, TypeAttributes.LayoutMask, TypeAttributes.SequentialLayout);
    public static bool get_IsExplicitLayout(Type type) => Has(type, TypeAttributes.LayoutMask, TypeAttributes.ExplicitLayout);
    public static bool get_IsAnsiClass(Type type) => Has(type, TypeAttributes.StringFormatMask, TypeAttributes.AnsiClass);
    public static bool get_IsUnicodeClass(Type type) => Has(type, TypeAttributes.StringFormatMask, TypeAttributes.UnicodeClass);
    public static bool get_IsAutoClass(Type type) => Has(type, TypeAttributes.StringFormatMask, TypeAttributes.AutoClass);
    public static bool get_IsSignatureType(Type type) => false;
    public static bool get_IsSecurityCritical(Type type) => true;
    public static bool get_IsSecuritySafeCritical(Type type) => false;
    public static bool get_IsSecurityTransparent(Type type) => false;
    public static ConstructorInfo get_TypeInitializer(Type type)
    {
        foreach (ConstructorInfo c in type.GetConstructors(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) return c;
        return null;
    }

    public static bool IsAssignableTo(Type type, Type targetType) => targetType != null && targetType.IsAssignableFrom(type);
    public static bool IsEquivalentTo(Type type, Type other) => type == other;
    public static Type[] GetOptionalCustomModifiers(Type type) => Type.EmptyTypes;
    public static Type[] GetRequiredCustomModifiers(Type type) => Type.EmptyTypes;
    public static Type MakeArrayType(Type type, int rank) => rank <= 0 ? throw new IndexOutOfRangeException() : Array.CreateInstance(type, new int[rank]).GetType();
    public static Type[] GetTypeArray(object[] args) => args == null ? throw new ArgumentNullException("args") : Array.ConvertAll(args, a => a == null ? throw new ArgumentNullException() : a.GetType());
    public static RuntimeTypeHandle GetTypeHandle(object o) => (o ?? throw new ArgumentNullException(null, "Invalid handle.")).GetType().TypeHandle;
    static Type Enumeration(Type type) => type.IsEnum ? type : throw new ArgumentException("Type provided must be an Enum.", "enumType");
    public static Array GetEnumValues(Type type) => Enum.GetValues(Enumeration(type));
    public static Array GetEnumValuesAsUnderlyingType(Type type) => System_Enum.GetValuesAsUnderlyingType(Enumeration(type));
    public static string[] GetEnumNames(Type type) => Enum.GetNames(Enumeration(type));
    public static string GetEnumName(Type type, object value) => Enum.GetName(Enumeration(type), value ?? throw new ArgumentNullException("value"));
    public static bool IsEnumDefined(Type type, object value) => Enum.IsDefined(Enumeration(type), value ?? throw new ArgumentNullException("value"));

    public static MemberInfo[] GetDefaultMembers(Type type)
    {
        for (Type t = type; t != null; t = t.BaseType)
            foreach (object a in t.GetCustomAttributes(typeof(DefaultMemberAttribute), false)) return type.GetMember(((DefaultMemberAttribute)a).MemberName);
        // The compiler leaves the attribute on every type with an indexer; the
        // runtime's own types have only the indexer.
        foreach (PropertyInfo p in type.GetProperties())
            if (p.GetIndexParameters().Length > 0) return type.GetMember(p.Name);
        return [];
    }

    public static MemberInfo[] FindMembers(Type type, MemberTypes memberType, BindingFlags bindingAttr, MemberFilter filter, object filterCriteria)
    {
        var found = new List<MemberInfo>();
        foreach (MemberInfo m in type.GetMembers(bindingAttr)) if ((m.MemberType & memberType) != 0 && (filter == null || filter(m, filterCriteria))) found.Add(m);
        return found.ToArray();
    }

    public static object InvokeMember(Type type, string name, BindingFlags invokeAttr, Binder binder, object target, object[] args) => InvokeMember(type, name, invokeAttr, binder, target, args, null, null, null);
    public static object InvokeMember(Type type, string name, BindingFlags invokeAttr, Binder binder, object target, object[] args, CultureInfo culture) => InvokeMember(type, name, invokeAttr, binder, target, args, null, culture, null);

    public static object InvokeMember(Type type, string name, BindingFlags invokeAttr, Binder binder, object target, object[] args, ParameterModifier[] modifiers, CultureInfo culture, string[] namedParameters)
    {
        const BindingFlags What = BindingFlags.InvokeMethod | BindingFlags.CreateInstance | BindingFlags.GetField | BindingFlags.SetField | BindingFlags.GetProperty | BindingFlags.SetProperty;
        args ??= [];
        BindingFlags where = invokeAttr & (BindingFlags)0xFF;
        if ((where & (BindingFlags.Public | BindingFlags.NonPublic)) == 0) where |= BindingFlags.Public;
        if ((where & (BindingFlags.Instance | BindingFlags.Static)) == 0) where |= BindingFlags.Instance | BindingFlags.Static;
        if ((invokeAttr & What) == 0) invokeAttr |= BindingFlags.InvokeMethod;
        if ((invokeAttr & BindingFlags.CreateInstance) != 0) return System_Activator.CreateInstance(type, where & ~BindingFlags.Static, binder, args, culture, null);
        Wrong.Null(name, "name");
        if ((invokeAttr & (BindingFlags.GetField | BindingFlags.SetField)) != 0 && type.GetField(name, where) is FieldInfo field)
        {
            if ((invokeAttr & BindingFlags.GetField) != 0 && args.Length == 0) return field.GetValue(target);
            field.SetValue(target, args[0]);
            return null;
        }
        bool named = false;
        if ((invokeAttr & BindingFlags.InvokeMethod) != 0)
        {
            MethodInfo best = null;
            foreach (MethodInfo m in type.GetMethods(where))
            {
                if (!string.Equals(m.Name, name, (where & BindingFlags.IgnoreCase) != 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) continue;
                named = true;
                if (System_Activator.Suits(m.GetParameters(), args) && (best == null || Closer(m, best, args))) best = m;
            }
            if (best != null) return best.Invoke(target, args);
        }
        if ((invokeAttr & (BindingFlags.GetProperty | BindingFlags.SetProperty)) != 0)
            foreach (PropertyInfo p in type.GetProperties(where))
            {
                if (!string.Equals(p.Name, name, (where & BindingFlags.IgnoreCase) != 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) continue;
                named = true;
                int indexes = p.GetIndexParameters().Length;
                if ((invokeAttr & BindingFlags.GetProperty) != 0 && args.Length == indexes && p.CanRead) return p.GetValue(target, indexes == 0 ? null : args);
                if ((invokeAttr & BindingFlags.SetProperty) != 0 && args.Length == indexes + 1 && p.CanWrite)
                {
                    p.SetValue(target, args[indexes], indexes == 0 ? null : args[..indexes]);
                    return null;
                }
            }
        throw (named || (invokeAttr & BindingFlags.InvokeMethod) != 0 || (invokeAttr & (BindingFlags.GetField | BindingFlags.SetField)) == 0)
            ? new MissingMethodException("Method '" + type.FullName + "." + name + "' not found.") : new MissingFieldException("Field '" + type.FullName + "." + name + "' not found.");
    }

    static bool Closer(MethodInfo a, MethodInfo b, object[] args)
    {
        ParameterInfo[] x = a.GetParameters(), y = b.GetParameters();
        int score = 0;
        for (int i = 0; i < args.Length; i++)
        {
            Type p = x[i].ParameterType, q = y[i].ParameterType;
            if (p == q) continue;
            if (args[i] != null && (p == args[i].GetType() || q == args[i].GetType())) score += p == args[i].GetType() ? 1 : -1;
            else score += q.IsAssignableFrom(p) ? 1 : p.IsAssignableFrom(q) ? -1 : 0;
        }
        return score > 0;
    }
}

static class System_Reflection_MemberInfo
{
    public static bool get_IsCollectible(MemberInfo member) => false;
    public static bool HasSameMetadataDefinitionAs(MemberInfo member, MemberInfo other) => member.GetType() == other.GetType() && member.MetadataToken == other.MetadataToken && member.DeclaringType?.Assembly == other.DeclaringType?.Assembly;
}

static class System_Reflection_FieldInfo
{
    public static bool get_IsNotSerialized(FieldInfo field) => (field.Attributes & FieldAttributes.NotSerialized) != 0;
    public static bool get_IsPinvokeImpl(FieldInfo field) => (field.Attributes & FieldAttributes.PinvokeImpl) != 0;
    public static bool get_IsSpecialName(FieldInfo field) => (field.Attributes & FieldAttributes.SpecialName) != 0;
    public static bool get_IsSecurityCritical(FieldInfo field) => true;
    public static bool get_IsSecuritySafeCritical(FieldInfo field) => false;
    public static bool get_IsSecurityTransparent(FieldInfo field) => false;
    public static void SetValue(FieldInfo field, object obj, object value, BindingFlags invokeAttr, Binder binder, CultureInfo culture) => field.SetValue(obj, value);
    public static Type[] GetOptionalCustomModifiers(FieldInfo field) => Type.EmptyTypes;
    public static Type[] GetRequiredCustomModifiers(FieldInfo field) => Type.EmptyTypes;
    public static Type GetModifiedFieldType(FieldInfo field) => field.FieldType;

    public static object GetRawConstantValue(FieldInfo field)
    {
        if (!field.IsLiteral) throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
        object value = field.GetValue(null);
        return value is Enum ? Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType())) : value;
    }
}

static class System_Reflection_MethodBase
{
    public static bool get_IsConstructedGenericMethod(MethodBase method) => method.IsGenericMethod && !method.IsGenericMethodDefinition;
    public static CallingConventions get_CallingConvention(MethodBase method) => method.IsStatic ? CallingConventions.Standard : CallingConventions.Standard | CallingConventions.HasThis;
    public static MethodImplAttributes GetMethodImplementationFlags(MethodBase method) => MethodImplAttributes.IL;
    public static MethodImplAttributes get_MethodImplementationFlags(MethodBase method) => MethodImplAttributes.IL;
    public static bool get_IsSecurityCritical(MethodBase method) => true;
    public static bool get_IsSecuritySafeCritical(MethodBase method) => false;
    public static bool get_IsSecurityTransparent(MethodBase method) => false;
}

static class System_Reflection_PropertyInfo
{
    public static PropertyAttributes get_Attributes(PropertyInfo property) => PropertyAttributes.None;
    public static bool get_IsSpecialName(PropertyInfo property) => false;
    public static MethodInfo[] GetAccessors(PropertyInfo property) => GetAccessors(property, false);

    public static MethodInfo[] GetAccessors(PropertyInfo property, bool nonPublic)
    {
        MethodInfo get = property.GetGetMethod(nonPublic), set = property.GetSetMethod(nonPublic);
        return get != null ? set != null ? [get, set] : [get] : set != null ? [set] : [];
    }

    public static Type[] GetOptionalCustomModifiers(PropertyInfo property) => Type.EmptyTypes;
    public static Type[] GetRequiredCustomModifiers(PropertyInfo property) => Type.EmptyTypes;
    public static Type GetModifiedPropertyType(PropertyInfo property) => property.PropertyType;
    public static object GetValue(PropertyInfo property, object obj, BindingFlags invokeAttr, Binder binder, object[] index, CultureInfo culture) => property.GetValue(obj, index);
    public static void SetValue(PropertyInfo property, object obj, object value, BindingFlags invokeAttr, Binder binder, object[] index, CultureInfo culture) => property.SetValue(obj, value, index);
}

static class System_Reflection_ParameterInfo
{
    public static bool get_IsLcid(ParameterInfo parameter) => (parameter.Attributes & ParameterAttributes.Lcid) != 0;
    public static bool get_IsRetval(ParameterInfo parameter) => (parameter.Attributes & ParameterAttributes.Retval) != 0;
    public static Type[] GetOptionalCustomModifiers(ParameterInfo parameter) => Type.EmptyTypes;
    public static Type GetModifiedParameterType(ParameterInfo parameter) => parameter.ParameterType;
}

static class System_Reflection_EventInfo
{
    public static MethodInfo[] GetOtherMethods(EventInfo e) => [];
    public static MethodInfo[] GetOtherMethods(EventInfo e, bool nonPublic) => [];
}

static class System_Reflection_TypeInfo
{
    const BindingFlags All = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public static IEnumerable<EventInfo> get_DeclaredEvents(TypeInfo type) => type.GetEvents(All);
    public static IEnumerable<MemberInfo> get_DeclaredMembers(TypeInfo type) => type.GetMembers(All);
    public static EventInfo GetDeclaredEvent(TypeInfo type, string name) => type.GetEvent(name, All);
    public static FieldInfo GetDeclaredField(TypeInfo type, string name) => type.GetField(name, All);
    public static MethodInfo GetDeclaredMethod(TypeInfo type, string name) => type.GetMethod(name, All);
    public static PropertyInfo GetDeclaredProperty(TypeInfo type, string name) => type.GetProperty(name, All);

    public static IEnumerable<TypeInfo> get_DeclaredNestedTypes(TypeInfo type)
    {
        foreach (Type t in type.GetNestedTypes(All)) yield return t.GetTypeInfo();
    }

    public static TypeInfo GetDeclaredNestedType(TypeInfo type, string name) => type.GetNestedType(name, All)?.GetTypeInfo();
}

static class System_Reflection_Assembly
{
    public static object CreateInstance(Assembly assembly, string typeName) => CreateInstance(assembly, typeName, false);
    public static object CreateInstance(Assembly assembly, string typeName, bool ignoreCase) => assembly.GetType(typeName, false, ignoreCase) is Type t ? Activator.CreateInstance(t) : null;
    public static object CreateInstance(Assembly assembly, string typeName, bool ignoreCase, BindingFlags bindingAttr, Binder binder, object[] args, CultureInfo culture, object[] activationAttributes) =>
        assembly.GetType(typeName, false, ignoreCase) is Type t ? System_Activator.CreateInstance(t, bindingAttr, binder, args, culture, activationAttributes) : null;
    public static Assembly GetAssembly(Type type) => type == null ? throw new ArgumentNullException("type") : type.Assembly;
    public static string CreateQualifiedName(string assemblyName, string typeName) => typeName + ", " + assemblyName;
    public static Assembly LoadWithPartialName(string partialName)
    {
        try { return Assembly.Load(partialName); }
        catch (System.IO.FileNotFoundException) { return null; }
    }
    public static string get_ImageRuntimeVersion(Assembly assembly) => "v4.0.30319";
    public static bool get_ReflectionOnly(Assembly assembly) => false;
    public static bool get_IsFullyTrusted(Assembly assembly) => true;
    public static bool get_GlobalAssemblyCache(Assembly assembly) => false;
    public static long get_HostContext(Assembly assembly) => 0;
    public static Type[] GetForwardedTypes(Assembly assembly) => Type.EmptyTypes;
    public static AssemblyName GetName(Assembly assembly, bool copiedName) => assembly.GetName();
    public static Assembly LoadFile(string path) => Assembly.LoadFrom(path);
    public static Assembly UnsafeLoadFrom(string assemblyFile) => Assembly.LoadFrom(assemblyFile);
    public static IEnumerable<TypeInfo> get_DefinedTypes(Assembly assembly) => Array.ConvertAll(assembly.GetTypes(), t => t.GetTypeInfo());
    public static System.IO.Stream GetManifestResourceStream(Assembly assembly, Type type, string name) => assembly.GetManifestResourceStream(type == null ? name ?? throw new ArgumentNullException("type") : type.Namespace is string space ? space + "." + name : name);
}

static class System_Delegate
{
    public static bool get_HasSingleTarget(Delegate d) => d.GetInvocationList().Length == 1;
    public static object Clone(Delegate d) => d.GetInvocationList() is { Length: > 1 } all ? Delegate.Combine(all) : d;
    public static Delegate Combine(params Delegate[] delegates)
    {
        Delegate all = null;
        if (delegates != null) foreach (Delegate d in delegates) all = Delegate.Combine(all, d);
        return all;
    }

    public static Delegate RemoveAll(Delegate source, Delegate value)
    {
        Delegate next;
        do { next = source; source = Delegate.Remove(source, value); } while (next != source);
        return next;
    }

    public static Delegate CreateDelegate(Type type, object target, string method, bool ignoreCase, bool throwOnBindFailure) => Bind(type, target?.GetType(), target, method, ignoreCase, throwOnBindFailure, BindingFlags.Instance);
    public static Delegate CreateDelegate(Type type, Type target, string method, bool ignoreCase, bool throwOnBindFailure) => Bind(type, target, null, method, ignoreCase, throwOnBindFailure, BindingFlags.Static);

    static Delegate Bind(Type type, Type owner, object target, string method, bool ignoreCase, bool must, BindingFlags kind)
    {
        Wrong.Null(type, "type");
        Wrong.Null(owner, "target");
        Wrong.Null(method, "method");
        Type[] wanted = Array.ConvertAll(type.GetMethod("Invoke").GetParameters(), p => p.ParameterType);
        MethodInfo found = owner.GetMethod(method, kind | BindingFlags.Public | BindingFlags.NonPublic | (ignoreCase ? BindingFlags.IgnoreCase : 0), null, wanted, null);
        return found != null ? target == null ? Delegate.CreateDelegate(type, found) : Delegate.CreateDelegate(type, target, found)
            : must ? throw new ArgumentException("Cannot bind to the target method because its signature is not compatible with that of the delegate type.") : null;
    }
}

static class System_Attribute
{
    public static object get_TypeId(Attribute a) => a.GetType();
    public static bool IsDefaultAttribute(Attribute a) => false;
    public static bool Match(Attribute a, object obj) => a.Equals(obj);
}
