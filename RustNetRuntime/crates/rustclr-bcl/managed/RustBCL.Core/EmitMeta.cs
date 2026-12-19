// System.Reflection.Emit beyond the in-memory path: generic parameters,
// instantiations over builders, nested types, value types and enums, events,
// custom attributes, constants and parameter names -- everything a type needs
// as real metadata. `EmitWriter` serialises a module's builders; the runtime
// (`EmitPal.WriteImage`, emit_image.rs) turns that into an ECMA-335 image,
// which `PersistedAssemblyBuilder.Save` writes out and a run-time
// `TypeBuilder.CreateType` loads with `Assembly.Load`.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Reflection.Emit
{
    internal static partial class EmitPalImage
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern byte[] WriteImage(byte[] spec, object[] refs);
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int BindImage(object builder, Type type, int kind, int index);

        // `typeof(List<>).MakeGenericType(T)` with T a builder: the runtime calls this.
        internal static Type Instantiate(Type definition, Type[] arguments) => new EmitInstantiation(definition, arguments);
    }

    /// <summary>The parts of <see cref="Type"/> every builder-made type shares: it is not a runtime type yet.</summary>
    public abstract class EmitTypeBase : Type
    {
        public override Guid GUID => Guid.Empty;
        public override Assembly Assembly => throw new NotSupportedException("The type is not created yet.");
        public override Module Module => throw new NotSupportedException("The type is not created yet.");
        public override string? AssemblyQualifiedName => FullName;
        public override Type UnderlyingSystemType => this;
        protected override TypeAttributes GetAttributeFlagsImpl() => TypeAttributes.Public;
        protected override bool IsArrayImpl() => false;
        protected override bool IsByRefImpl() => false;
        protected override bool IsPointerImpl() => false;
        protected override bool IsPrimitiveImpl() => false;
        protected override bool IsCOMObjectImpl() => false;
        protected override bool HasElementTypeImpl() => false;
        public override Type? GetElementType() => null;
        public override Type[] GetInterfaces() => Type.EmptyTypes;
        public override Type? GetInterface(string name, bool ignoreCase) => null;
        protected override ConstructorInfo? GetConstructorImpl(BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[] types, ParameterModifier[]? modifiers) => throw new NotSupportedException();
        public override ConstructorInfo[] GetConstructors(BindingFlags bindingAttr) => throw new NotSupportedException();
        protected override MethodInfo? GetMethodImpl(string name, BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[]? types, ParameterModifier[]? modifiers) => throw new NotSupportedException();
        public override MethodInfo[] GetMethods(BindingFlags bindingAttr) => throw new NotSupportedException();
        public override FieldInfo? GetField(string name, BindingFlags bindingAttr) => throw new NotSupportedException();
        public override FieldInfo[] GetFields(BindingFlags bindingAttr) => throw new NotSupportedException();
        protected override PropertyInfo? GetPropertyImpl(string name, BindingFlags bindingAttr, Binder? binder, Type? returnType, Type[]? types, ParameterModifier[]? modifiers) => throw new NotSupportedException();
        public override PropertyInfo[] GetProperties(BindingFlags bindingAttr) => throw new NotSupportedException();
        public override EventInfo? GetEvent(string name, BindingFlags bindingAttr) => throw new NotSupportedException();
        public override EventInfo[] GetEvents(BindingFlags bindingAttr) => throw new NotSupportedException();
        public override Type? GetNestedType(string name, BindingFlags bindingAttr) => throw new NotSupportedException();
        public override Type[] GetNestedTypes(BindingFlags bindingAttr) => throw new NotSupportedException();
        public override MemberInfo[] GetMembers(BindingFlags bindingAttr) => throw new NotSupportedException();
        public override object? InvokeMember(string name, BindingFlags invokeAttr, Binder? binder, object? target, object?[]? args, ParameterModifier[]? modifiers, CultureInfo? culture, string[]? namedParameters) => throw new NotSupportedException();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override Type MakeArrayType() => new EmitDerivedType(this, EmitDerivedType.SzArray, 1);
        public override Type MakeArrayType(int rank) => new EmitDerivedType(this, EmitDerivedType.MdArray, rank);
        public override Type MakeByRefType() => new EmitDerivedType(this, EmitDerivedType.ByRef, 0);
        public override Type MakePointerType() => new EmitDerivedType(this, EmitDerivedType.Pointer, 0);
        public override string ToString() => FullName ?? Name;
    }

    /// <summary>A generic parameter of a TypeBuilder or a MethodBuilder.</summary>
    public sealed class GenericTypeParameterBuilder : EmitTypeBase
    {
        internal readonly TypeBuilder? OwnerType;
        internal readonly MethodBuilder? OwnerMethod;
        internal readonly int Position;
        private readonly string _name;
        internal Type? BaseConstraint;
        internal Type[] InterfaceConstraints = Type.EmptyTypes;
        internal GenericParameterAttributes Flags;
        internal readonly List<CustomAttributeBuilder> Attributes = new List<CustomAttributeBuilder>();

        internal GenericTypeParameterBuilder(TypeBuilder? type, MethodBuilder? method, int position, string name)
        {
            OwnerType = type; OwnerMethod = method; Position = position; _name = name;
        }

        public override string Name => _name;
        public override string? Namespace => null;
        public override string? FullName => null;
        public override Type? BaseType => BaseConstraint ?? typeof(object);
        public override bool IsGenericParameter => true;
        public override bool IsGenericTypeParameter => OwnerMethod == null;
        public override bool IsGenericMethodParameter => OwnerMethod != null;
        public override int GenericParameterPosition => Position;
        public override Type? DeclaringType => OwnerType ?? OwnerMethod?.Owner;
        public override MethodBase? DeclaringMethod => OwnerMethod;
        public override GenericParameterAttributes GenericParameterAttributes => Flags;
        public override bool ContainsGenericParameters => true;
        public override Type[] GetGenericParameterConstraints()
        {
            var list = new List<Type>();
            if (BaseConstraint != null) list.Add(BaseConstraint);
            list.AddRange(InterfaceConstraints);
            return list.ToArray();
        }
        public void SetBaseTypeConstraint(Type? baseTypeConstraint) => BaseConstraint = baseTypeConstraint;
        public void SetInterfaceConstraints(params Type[]? interfaceConstraints) => InterfaceConstraints = interfaceConstraints ?? Type.EmptyTypes;
        public void SetGenericParameterAttributes(GenericParameterAttributes genericParameterAttributes) => Flags = genericParameterAttributes;
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => Attributes.Add(customBuilder);
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => Attributes.Add(new CustomAttributeBuilder(con, binaryAttribute));
        public override string ToString() => _name;
    }

    /// <summary>An array, by-ref or pointer of a builder-made type.</summary>
    public sealed class EmitDerivedType : EmitTypeBase
    {
        internal const int SzArray = 0, MdArray = 1, ByRef = 2, Pointer = 3;
        internal readonly Type Element;
        internal readonly int Kind;
        internal readonly int Rank;
        internal EmitDerivedType(Type element, int kind, int rank) { Element = element; Kind = kind; Rank = rank; }
        private string Suffix => Kind switch { SzArray => "[]", MdArray => "[" + new string(',', Rank - 1) + "]", ByRef => "&", _ => "*" };
        public override string Name => Element.Name + Suffix;
        public override string? Namespace => Element.Namespace;
        public override string? FullName => Element.FullName == null ? null : Element.FullName + Suffix;
        public override Type? BaseType => Kind <= MdArray ? typeof(Array) : null;
        protected override bool IsArrayImpl() => Kind <= MdArray;
        protected override bool IsByRefImpl() => Kind == ByRef;
        protected override bool IsPointerImpl() => Kind == Pointer;
        protected override bool HasElementTypeImpl() => true;
        public override Type? GetElementType() => Element;
        public override int GetArrayRank() => Kind <= MdArray ? Rank : throw new ArgumentException("The type is not an array.");
        public override bool ContainsGenericParameters => Element.ContainsGenericParameters;
    }

    /// <summary>A generic type instantiated with builder-made types (or a generic TypeBuilder with any types).</summary>
    public sealed class EmitInstantiation : EmitTypeBase
    {
        internal readonly Type Definition;
        internal readonly Type[] Arguments;
        internal EmitInstantiation(Type definition, Type[] arguments) { Definition = definition; Arguments = arguments; }
        public override string Name => Definition.Name;
        public override string? Namespace => Definition.Namespace;
        public override string? FullName => null;
        public override Type? BaseType => Definition.BaseType;
        public override bool IsGenericType => true;
        public override bool IsConstructedGenericType => true;
        public override bool ContainsGenericParameters
        {
            get { foreach (var a in Arguments) if (a.ContainsGenericParameters) return true; return false; }
        }
        public override Type GetGenericTypeDefinition() => Definition;
        public override Type[] GetGenericArguments() => (Type[])Arguments.Clone();
        protected override bool IsValueTypeImpl() => Definition.IsValueType;
        public override string ToString() => Definition.Name + "[" + string.Join(",", (object[])Arguments) + "]";
    }

    /// <summary>A method of an instantiated generic type (<see cref="TypeBuilder.GetMethod(Type, MethodInfo)"/>).</summary>
    public sealed class EmitMethodOnType : MethodInfo
    {
        internal readonly Type Parent;
        internal readonly MethodBase Method;
        internal EmitMethodOnType(Type parent, MethodBase method) { Parent = parent; Method = method; }
        public override string Name => Method.Name;
        public override Type? DeclaringType => Parent;
        public override Type? ReflectedType => Parent;
        public override MethodAttributes Attributes => Method.Attributes;
        public override Type ReturnType => (Method as MethodInfo)?.ReturnType ?? typeof(void);
        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();
        public override ICustomAttributeProvider ReturnTypeCustomAttributes => throw new NotSupportedException();
        public override MethodInfo GetBaseDefinition() => this;
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException();
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture) => throw new NotSupportedException();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
    }

    /// <summary>A constructor of an instantiated generic type.</summary>
    public sealed class EmitConstructorOnType : ConstructorInfo
    {
        internal readonly Type Parent;
        internal readonly ConstructorInfo Constructor;
        internal EmitConstructorOnType(Type parent, ConstructorInfo ctor) { Parent = parent; Constructor = ctor; }
        public override string Name => Constructor.Name;
        public override Type? DeclaringType => Parent;
        public override Type? ReflectedType => Parent;
        public override MethodAttributes Attributes => Constructor.Attributes;
        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException();
        public override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture) => throw new NotSupportedException();
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture) => throw new NotSupportedException();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
    }

    /// <summary>A field of an instantiated generic type.</summary>
    public sealed class EmitFieldOnType : FieldInfo
    {
        internal readonly Type Parent;
        internal readonly FieldInfo Field;
        internal EmitFieldOnType(Type parent, FieldInfo field) { Parent = parent; Field = field; }
        public override string Name => Field.Name;
        public override Type? DeclaringType => Parent;
        public override Type? ReflectedType => Parent;
        public override FieldAttributes Attributes => Field.Attributes;
        public override Type FieldType => Field.FieldType;
        public override RuntimeFieldHandle FieldHandle => throw new NotSupportedException();
        public override object? GetValue(object? obj) => throw new NotSupportedException();
        public override void SetValue(object? obj, object? value, BindingFlags invokeAttr, Binder? binder, CultureInfo? culture) => throw new NotSupportedException();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
    }

    /// <summary>A generic MethodBuilder instantiated (<see cref="MethodBuilder.MakeGenericMethod"/>).</summary>
    public sealed class EmitMethodInstantiation : MethodInfo
    {
        internal readonly MethodInfo Method;
        internal readonly Type[] Arguments;
        internal EmitMethodInstantiation(MethodInfo method, Type[] args) { Method = method; Arguments = args; }
        public override string Name => Method.Name;
        public override Type? DeclaringType => Method.DeclaringType;
        public override Type? ReflectedType => Method.DeclaringType;
        public override MethodAttributes Attributes => Method.Attributes;
        public override Type ReturnType => Method.ReturnType;
        public override bool IsGenericMethod => true;
        public override Type[] GetGenericArguments() => (Type[])Arguments.Clone();
        public override MethodInfo GetGenericMethodDefinition() => Method;
        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();
        public override ICustomAttributeProvider ReturnTypeCustomAttributes => throw new NotSupportedException();
        public override MethodInfo GetBaseDefinition() => this;
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException();
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture) => throw new NotSupportedException();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
    }

    public class ParameterBuilder
    {
        internal readonly int Seq;
        internal readonly ParameterAttributes Flags;
        internal readonly string? ParamName;
        internal object? Default;
        internal bool HasDefault;
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal ParameterBuilder(int position, ParameterAttributes attributes, string? name) { Seq = position; Flags = attributes; ParamName = name; }
        public virtual int Position => Seq;
        public virtual string? Name => ParamName;
        public virtual int Attributes => (int)Flags;
        public bool IsIn => (Flags & ParameterAttributes.In) != 0;
        public bool IsOut => (Flags & ParameterAttributes.Out) != 0;
        public bool IsOptional => (Flags & ParameterAttributes.Optional) != 0;
        public virtual void SetConstant(object? defaultValue) { Default = defaultValue; HasDefault = true; }
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder);
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));
    }

    public sealed class EventBuilder
    {
        internal readonly string Name;
        internal readonly EventAttributes Flags;
        internal readonly Type EventType;
        internal MethodBuilder? Add, Remove, Raise;
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal EventBuilder(string name, EventAttributes attributes, Type type) { Name = name; Flags = attributes; EventType = type; }
        public void SetAddOnMethod(MethodBuilder mdBuilder) => Add = mdBuilder ?? throw new ArgumentNullException(nameof(mdBuilder));
        public void SetRemoveOnMethod(MethodBuilder mdBuilder) => Remove = mdBuilder ?? throw new ArgumentNullException(nameof(mdBuilder));
        public void SetRaiseMethod(MethodBuilder mdBuilder) => Raise = mdBuilder ?? throw new ArgumentNullException(nameof(mdBuilder));
        public void AddOtherMethod(MethodBuilder mdBuilder) { }
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder);
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));
    }

    /// <summary>An attribute to attach to a builder: its constructor and the encoded arguments (ECMA-335 II.23.3).</summary>
    public class CustomAttributeBuilder
    {
        internal readonly ConstructorInfo Constructor;
        internal readonly byte[] Blob;

        internal CustomAttributeBuilder(ConstructorInfo con, byte[] blob) { Constructor = con; Blob = blob; }

        public CustomAttributeBuilder(ConstructorInfo con, object?[] constructorArgs)
            : this(con, constructorArgs, new PropertyInfo[0], new object?[0], new FieldInfo[0], new object?[0]) { }
        public CustomAttributeBuilder(ConstructorInfo con, object?[] constructorArgs, PropertyInfo[] namedProperties, object?[] propertyValues)
            : this(con, constructorArgs, namedProperties, propertyValues, new FieldInfo[0], new object?[0]) { }
        public CustomAttributeBuilder(ConstructorInfo con, object?[] constructorArgs, FieldInfo[] namedFields, object?[] fieldValues)
            : this(con, constructorArgs, new PropertyInfo[0], new object?[0], namedFields, fieldValues) { }
        public CustomAttributeBuilder(ConstructorInfo con, object?[] constructorArgs, PropertyInfo[] namedProperties, object?[] propertyValues, FieldInfo[] namedFields, object?[] fieldValues)
        {
            if (con == null) throw new ArgumentNullException(nameof(con));
            Constructor = con;
            var types = ParameterTypesOf(con);
            if (constructorArgs.Length != types.Length) throw new ArgumentException("The constructor takes " + types.Length + " argument(s).");
            if (namedProperties.Length != propertyValues.Length || namedFields.Length != fieldValues.Length) throw new ArgumentException("Each named member needs one value.");
            var w = new EmitBytes();
            w.U16(1);
            for (int k = 0; k < types.Length; k++) Fixed(w, types[k], constructorArgs[k]);
            w.U16((ushort)(namedProperties.Length + namedFields.Length));
            for (int k = 0; k < namedProperties.Length; k++) Named(w, 0x54, namedProperties[k].PropertyType, namedProperties[k].Name, propertyValues[k]);
            for (int k = 0; k < namedFields.Length; k++) Named(w, 0x53, namedFields[k].FieldType, namedFields[k].Name, fieldValues[k]);
            Blob = w.ToArray();
        }

        internal static Type[] ParameterTypesOf(MethodBase m)
        {
            var cb = m as ConstructorBuilder;
            if (cb != null) return cb.ParameterTypes;
            var mb = m as MethodBuilder;
            if (mb != null) return mb.ParameterTypes;
            var ps = m.GetParameters();
            var r = new Type[ps.Length];
            for (int k = 0; k < ps.Length; k++) r[k] = ps[k].ParameterType;
            return r;
        }

        private static void Named(EmitBytes w, byte kind, Type type, string name, object? value)
        {
            w.U8(kind);
            FieldOrPropType(w, type == typeof(object) && value != null ? value.GetType() : type, type == typeof(object));
            w.SerString(name);
            if (type == typeof(object)) Boxed(w, value); else Fixed(w, type, value);
        }

        private static void FieldOrPropType(EmitBytes w, Type t, bool boxed)
        {
            if (boxed) { w.U8(0x51); return; }
            if (t.IsArray) { w.U8(0x1D); FieldOrPropType(w, t.GetElementType()!, false); return; }
            if (t.IsEnum) { w.U8(0x55); w.SerString(t.FullName); return; }
            w.U8(ElementType(t));
        }

        private static byte ElementType(Type t)
        {
            if (t == typeof(bool)) return 0x02;
            if (t == typeof(char)) return 0x03;
            if (t == typeof(sbyte)) return 0x04;
            if (t == typeof(byte)) return 0x05;
            if (t == typeof(short)) return 0x06;
            if (t == typeof(ushort)) return 0x07;
            if (t == typeof(int)) return 0x08;
            if (t == typeof(uint)) return 0x09;
            if (t == typeof(long)) return 0x0A;
            if (t == typeof(ulong)) return 0x0B;
            if (t == typeof(float)) return 0x0C;
            if (t == typeof(double)) return 0x0D;
            if (t == typeof(string)) return 0x0E;
            if (t == typeof(Type)) return 0x50;
            if (t == typeof(object)) return 0x51;
            throw new ArgumentException("An attribute argument cannot be of type " + t.Name + ".");
        }

        private static void Boxed(EmitBytes w, object? value)
        {
            if (value == null) { w.U8(0x0E); w.SerString(null); return; }
            var t = value.GetType();
            if (value is Type) t = typeof(Type);
            FieldOrPropType(w, t, false);
            Fixed(w, t, value);
        }

        private static void Fixed(EmitBytes w, Type t, object? value)
        {
            if (t == typeof(object)) { Boxed(w, value); return; }
            if (t.IsArray)
            {
                if (value == null) { w.U32(0xFFFFFFFF); return; }
                var arr = (Array)value;
                w.U32((uint)arr.Length);
                for (int k = 0; k < arr.Length; k++) Fixed(w, t.GetElementType()!, arr.GetValue(k));
                return;
            }
            if (t.IsEnum) { w.Number(Enum.GetUnderlyingType(t), value!); return; }
            if (t == typeof(string)) { w.SerString((string?)value); return; }
            if (t == typeof(Type))
            {
                var ty = (Type?)value;
                w.SerString(ty == null ? null : (ty.Assembly == typeof(object).Assembly ? ty.FullName : ty.AssemblyQualifiedName ?? ty.FullName));
                return;
            }
            w.Number(t, value!);
        }
    }

    /// <summary>A little-endian byte writer.</summary>
    internal sealed class EmitBytes
    {
        private byte[] _b = new byte[256];
        private int _n;
        internal int Length => _n;
        internal void U8(byte v) { if (_n == _b.Length) Array.Resize(ref _b, _b.Length * 2); _b[_n++] = v; }
        internal void U16(ushort v) { U8((byte)v); U8((byte)(v >> 8)); }
        internal void U32(uint v) { U16((ushort)v); U16((ushort)(v >> 16)); }
        internal void U64(ulong v) { U32((uint)v); U32((uint)(v >> 32)); }
        internal void I32(int v) => U32((uint)v);
        internal void Raw(byte[] b) { for (int k = 0; k < b.Length; k++) U8(b[k]); }
        internal void Bytes(byte[]? b) { if (b == null) { I32(-1); return; } I32(b.Length); Raw(b); }
        internal void Str(string? s) => Bytes(s == null ? null : Utf8(s));
        internal byte[] ToArray() { var r = new byte[_n]; Array.Copy(_b, r, _n); return r; }

        internal static byte[] Utf8(string s)
        {
            var w = new EmitBytes();
            for (int k = 0; k < s.Length; k++)
            {
                int c = s[k];
                if (c >= 0xD800 && c <= 0xDBFF && k + 1 < s.Length && s[k + 1] >= 0xDC00 && s[k + 1] <= 0xDFFF)
                {
                    c = 0x10000 + ((c - 0xD800) << 10) + (s[k + 1] - 0xDC00);
                    k++;
                }
                if (c < 0x80) w.U8((byte)c);
                else if (c < 0x800) { w.U8((byte)(0xC0 | (c >> 6))); w.U8((byte)(0x80 | (c & 0x3F))); }
                else if (c < 0x10000) { w.U8((byte)(0xE0 | (c >> 12))); w.U8((byte)(0x80 | ((c >> 6) & 0x3F))); w.U8((byte)(0x80 | (c & 0x3F))); }
                else { w.U8((byte)(0xF0 | (c >> 18))); w.U8((byte)(0x80 | ((c >> 12) & 0x3F))); w.U8((byte)(0x80 | ((c >> 6) & 0x3F))); w.U8((byte)(0x80 | (c & 0x3F))); }
            }
            return w.ToArray();
        }

        internal void Compressed(int v)
        {
            if (v < 0x80) U8((byte)v);
            else if (v < 0x4000) { U8((byte)(0x80 | (v >> 8))); U8((byte)v); }
            else { U8((byte)(0xC0 | (v >> 24))); U8((byte)(v >> 16)); U8((byte)(v >> 8)); U8((byte)v); }
        }

        internal void SerString(string? s)
        {
            if (s == null) { U8(0xFF); return; }
            var b = Utf8(s);
            Compressed(b.Length);
            Raw(b);
        }

        internal void Number(Type t, object v)
        {
            if (t == typeof(bool)) U8((bool)v ? (byte)1 : (byte)0);
            else if (t == typeof(char)) U16((char)v);
            else if (t == typeof(sbyte)) U8((byte)Convert.ToSByte(v));
            else if (t == typeof(byte)) U8(Convert.ToByte(v));
            else if (t == typeof(short)) U16((ushort)Convert.ToInt16(v));
            else if (t == typeof(ushort)) U16(Convert.ToUInt16(v));
            else if (t == typeof(int)) I32(Convert.ToInt32(v));
            else if (t == typeof(uint)) U32(Convert.ToUInt32(v));
            else if (t == typeof(long)) U64((ulong)Convert.ToInt64(v));
            else if (t == typeof(ulong)) U64(Convert.ToUInt64(v));
            else if (t == typeof(float)) U32((uint)BitConverter.SingleToInt32Bits(Convert.ToSingle(v)));
            else if (t == typeof(double)) U64((ulong)BitConverter.DoubleToInt64Bits(Convert.ToDouble(v)));
            else throw new ArgumentException("A value of type " + t.Name + " cannot be encoded here.");
        }

        /// <summary>A Constant row's (type, value) for <paramref name="v"/>, read as <paramref name="declared"/>.</summary>
        internal static void Constant(object? v, Type? declared, out int kind, out byte[] bytes)
        {
            var w = new EmitBytes();
            if (v == null) { kind = 0x12; w.U32(0); bytes = w.ToArray(); return; }
            var t = v.GetType();
            if (t.IsEnum) t = Enum.GetUnderlyingType(t);
            if (declared != null && declared.IsEnum && !(declared is EmitTypeBase)) t = Enum.GetUnderlyingType(declared);
            if (v is string s)
            {
                kind = 0x0E;
                for (int k = 0; k < s.Length; k++) w.U16(s[k]);
                bytes = w.ToArray();
                return;
            }
            kind = t == typeof(bool) ? 0x02 : t == typeof(char) ? 0x03 : t == typeof(sbyte) ? 0x04 : t == typeof(byte) ? 0x05
                : t == typeof(short) ? 0x06 : t == typeof(ushort) ? 0x07 : t == typeof(int) ? 0x08 : t == typeof(uint) ? 0x09
                : t == typeof(long) ? 0x0A : t == typeof(ulong) ? 0x0B : t == typeof(float) ? 0x0C : t == typeof(double) ? 0x0D : -1;
            if (kind < 0) throw new ArgumentException("A constant of type " + t.Name + " is not supported.");
            w.Number(t, v);
            bytes = w.ToArray();
        }
    }

    /// <summary>Serialises a set of TypeBuilders (one image) for the runtime's writer.</summary>
    internal sealed class EmitWriter
    {
        private readonly List<TypeBuilder> _types;
        private readonly List<object> _refs = new List<object>();
        private readonly EmitBytes _w = new EmitBytes();
        private readonly List<(int kind, int a, int b, CustomAttributeBuilder attr)> _attrs = new List<(int, int, int, CustomAttributeBuilder)>();

        internal EmitWriter(List<TypeBuilder> types) { _types = types; }

        private int Ref(object o)
        {
            for (int k = 0; k < _refs.Count; k++) if (ReferenceEquals(_refs[k], o)) return k;
            _refs.Add(o);
            return _refs.Count - 1;
        }

        internal byte[] Write(AssemblyName name, string assembly, string module, List<CustomAttributeBuilder>? assemblyAttributes, List<CustomAttributeBuilder>? moduleAttributes)
        {
            _w.Str(assembly);
            var version = name.Version;
            _w.I32(version != null ? version.Major : 0); _w.I32(version != null ? version.Minor : 0);
            _w.I32(version != null ? Math.Max(0, version.Build) : 0); _w.I32(version != null ? Math.Max(0, version.Revision) : 0);
            _w.Str(module);
            _w.I32(_types.Count);
            for (int k = 0; k < _types.Count; k++) WriteType(k, _types[k]);
            if (assemblyAttributes != null) foreach (var a in assemblyAttributes) _attrs.Add((0, 0, 0, a));
            if (moduleAttributes != null) foreach (var a in moduleAttributes) _attrs.Add((7, 0, 0, a));
            _w.I32(_attrs.Count);
            foreach (var (kind, a, b, attr) in _attrs)
            {
                _w.I32(kind); _w.I32(a); _w.I32(b);
                Method(attr.Constructor);
                _w.Bytes(attr.Blob);
            }
            return EmitPalImage.WriteImage(_w.ToArray(), _refs.ToArray());
        }

        private void Gps(GenericTypeParameterBuilder[]? gps)
        {
            if (gps == null) { _w.I32(0); return; }
            _w.I32(gps.Length);
            foreach (var g in gps)
            {
                _w.Str(g.Name);
                _w.I32((int)g.Flags);
                var cs = g.GetGenericParameterConstraints();
                _w.I32(cs.Length);
                foreach (var c in cs) TypeExpr(c);
            }
        }

        private void Constant(bool has, object? value, Type? declared)
        {
            if (!has) { _w.I32(-1); _w.Bytes(new byte[0]); return; }
            EmitBytes.Constant(value, declared, out int kind, out byte[] bytes);
            _w.I32(kind);
            _w.Bytes(bytes);
        }

        private void WriteType(int index, TypeBuilder t)
        {
            t.PrepareForImage();
            _w.Str(t.Name);
            _w.Str(t.EnclosingBuilder != null ? "" : (t.Namespace ?? ""));
            _w.I32((int)t.Attributes);
            _w.I32(t.EnclosingBuilder != null ? _types.IndexOf(t.EnclosingBuilder) : -1);
            if ((t.Attributes & TypeAttributes.Interface) != 0) _w.U8(8); else TypeExpr(t.BaseType ?? typeof(object));
            Gps(t.GenericParameters);
            var ifaces = t.GetInterfaces();
            _w.I32(ifaces.Length);
            foreach (var i in ifaces) TypeExpr(i);
            foreach (var a in t.CustomAttributes) _attrs.Add((1, index, 0, a));

            _w.I32(t.Fields.Count);
            for (int f = 0; f < t.Fields.Count; f++)
            {
                var fb = t.Fields[f];
                _w.Str(fb.Name);
                _w.I32((int)fb.Attributes);
                TypeExpr(fb.DeclaredType);
                Constant(fb.HasDefault, fb.Default, fb.DeclaredType);
                foreach (var a in fb.CustomAttributes) _attrs.Add((2, index, f, a));
            }

            _w.I32(t.Methods.Count);
            for (int m = 0; m < t.Methods.Count; m++)
            {
                var mb = t.Methods[m] as MethodBuilder;
                var cb = t.Methods[m] as ConstructorBuilder;
                string name = mb != null ? mb.Name : cb!.Name;
                _w.Str(name);
                _w.I32((int)(mb != null ? mb.Attributes : cb!.Attributes));
                _w.I32((int)(mb != null ? mb.ImplFlags : cb!.ImplFlags));
                Gps(mb?.GenericParameters);
                if (mb != null) TypeExpr(mb.DeclaredReturnType ?? typeof(void)); else TypeExpr(typeof(void));
                var ps = mb != null ? mb.ParameterTypes : cb!.ParameterTypes;
                _w.I32(ps.Length);
                foreach (var p in ps) TypeExpr(p);
                var defs = mb != null ? mb.ParameterDefs : cb!.ParameterDefs;
                _w.I32(defs.Count);
                for (int d = 0; d < defs.Count; d++)
                {
                    var pd = defs[d];
                    _w.I32(pd.Seq);
                    _w.I32((int)pd.Flags);
                    _w.Str(pd.ParamName ?? "");
                    Type? declared = pd.Seq >= 1 && pd.Seq <= ps.Length ? ps[pd.Seq - 1] : null;
                    Constant(pd.HasDefault, pd.Default, declared);
                    foreach (var a in pd.CustomAttributes) _attrs.Add((6, index, (m << 16) | d, a));
                }
                var il = mb != null ? mb.Generator : cb!.Generator;
                bool isAbstract = ((mb != null ? mb.Attributes : cb!.Attributes) & MethodAttributes.Abstract) != 0;
                bool runtimeImpl = ((mb != null ? mb.ImplFlags : cb!.ImplFlags) & MethodImplAttributes.Runtime) != 0;
                if (il == null && !isAbstract && !runtimeImpl)
                    throw new InvalidOperationException("Method '" + name + "' on type '" + t.FullName + "' does not have a method body.");
                if (il != null && !isAbstract)
                {
                    il.Bake();
                    _w.I32(1);
                    var bytes = new byte[il.Length];
                    Array.Copy(il.Bytes, bytes, il.Length);
                    _w.Bytes(bytes);
                    _w.I32(il.MaxStack);
                    _w.I32((mb != null ? mb.InitLocals : cb!.InitLocals) ? 1 : 0);
                    var locals = il.LocalTypes;
                    _w.I32(locals.Length);
                    foreach (var l in locals) TypeExpr(l);
                    _w.I32(il.ClauseCount);
                    for (int c = 0; c < il.ClauseCount * 6; c++) _w.I32(il.Clauses[c]);
                }
                else _w.I32(0);
                foreach (var a in (mb != null ? mb.CustomAttributes : cb!.CustomAttributes)) _attrs.Add((3, index, m, a));
            }

            _w.I32(t.Properties.Count);
            for (int p = 0; p < t.Properties.Count; p++)
            {
                var pb = t.Properties[p];
                _w.Str(pb.Name);
                _w.I32((int)pb.Flags);
                TypeExpr(pb.PropertyType);
                _w.I32(pb.IndexTypes.Length);
                foreach (var it in pb.IndexTypes) TypeExpr(it);
                _w.I32(pb.Getter != null ? t.Methods.IndexOf(pb.Getter) : -1);
                _w.I32(pb.Setter != null ? t.Methods.IndexOf(pb.Setter) : -1);
                Constant(pb.HasDefault, pb.Default, pb.PropertyType);
                foreach (var a in pb.CustomAttributes) _attrs.Add((4, index, p, a));
            }

            _w.I32(t.Events.Count);
            for (int e = 0; e < t.Events.Count; e++)
            {
                var eb = t.Events[e];
                _w.Str(eb.Name);
                _w.I32((int)eb.Flags);
                TypeExpr(eb.EventType);
                _w.I32(eb.Add != null ? t.Methods.IndexOf(eb.Add) : -1);
                _w.I32(eb.Remove != null ? t.Methods.IndexOf(eb.Remove) : -1);
                _w.I32(eb.Raise != null ? t.Methods.IndexOf(eb.Raise) : -1);
                foreach (var a in eb.CustomAttributes) _attrs.Add((5, index, e, a));
            }

            _w.I32(t.OverrideBodies.Count);
            for (int o = 0; o < t.OverrideBodies.Count; o++)
            {
                _w.I32(t.Methods.IndexOf(t.OverrideBodies[o]));
                Method(t.OverrideDeclarations[o]);
            }

            _w.I32(t.Tokens.Count);
            for (int k = 0; k < t.Tokens.Count; k++)
            {
                var o = t.Tokens.Items[k];
                if (o is string s) { _w.U8(3); _w.Str(s); }
                else if (o is Type ty) { _w.U8(0); TypeExpr(ty); }
                else if (o is FieldInfo fi) { _w.U8(2); Field(fi); }
                else if (o is MethodBase mbase) { _w.U8(1); Method(mbase); }
                else throw new NotSupportedException("A token of type " + o.GetType().Name + " cannot be written.");
            }
        }

        private int Own(TypeBuilder t) => _types.IndexOf(t);

        internal void TypeExpr(Type? t)
        {
            if (t == null || t == typeof(void)) { _w.U8(8); return; }
            var eb = t as EnumBuilder;
            if (eb != null) t = eb.Builder;
            var tb = t as TypeBuilder;
            if (tb != null)
            {
                int k = Own(tb);
                if (k >= 0) { _w.U8(1); _w.I32(k); return; }
                if (tb.RuntimeType != null) { _w.U8(0); _w.I32(Ref(tb.RuntimeType)); return; }
                throw new NotSupportedException("TypeBuilder: create '" + tb.FullName + "' before another type uses it.");
            }
            var gp = t as GenericTypeParameterBuilder;
            if (gp != null) { _w.U8((byte)(gp.OwnerMethod != null ? 3 : 2)); _w.I32(gp.Position); return; }
            var d = t as EmitDerivedType;
            if (d != null)
            {
                switch (d.Kind)
                {
                    case EmitDerivedType.SzArray: _w.U8(4); break;
                    case EmitDerivedType.ByRef: _w.U8(5); break;
                    case EmitDerivedType.Pointer: _w.U8(7); break;
                    default: _w.U8(9); _w.I32(d.Rank); break;
                }
                TypeExpr(d.Element);
                return;
            }
            var inst = t as EmitInstantiation;
            if (inst != null)
            {
                _w.U8(6);
                TypeExpr(inst.Definition);
                _w.I32(inst.Arguments.Length);
                foreach (var a in inst.Arguments) TypeExpr(a);
                return;
            }
            if (t is EmitTypeBase) throw new NotSupportedException("The type " + t.Name + " cannot be written.");
            _w.U8(0);
            _w.I32(Ref(t));
        }

        private void Method(MethodBase m)
        {
            var mb = m as MethodBuilder;
            if (mb != null)
            {
                int k = Own(mb.Owner);
                if (k >= 0) { _w.U8(1); _w.I32(k); _w.I32(mb.Index); return; }
                if (!mb.Owner.IsCreated() || mb.Owner.RuntimeType == null) throw new NotSupportedException("Create '" + mb.Owner.FullName + "' before another type uses its methods.");
                _w.U8(0); _w.I32(Ref(mb));
                return;
            }
            var cb = m as ConstructorBuilder;
            if (cb != null)
            {
                int k = Own(cb.Owner);
                if (k >= 0) { _w.U8(1); _w.I32(k); _w.I32(cb.Index); return; }
                if (!cb.Owner.IsCreated() || cb.Owner.RuntimeType == null) throw new NotSupportedException("Create '" + cb.Owner.FullName + "' before another type uses its constructors.");
                _w.U8(0); _w.I32(Ref(cb));
                return;
            }
            var inst = m as EmitMethodInstantiation;
            if (inst != null)
            {
                _w.U8(3);
                Method(inst.Method);
                _w.I32(inst.Arguments.Length);
                foreach (var a in inst.Arguments) TypeExpr(a);
                return;
            }
            MethodBase? inner = null;
            Type? parent = null;
            var onType = m as EmitMethodOnType;
            if (onType != null) { inner = onType.Method; parent = onType.Parent; }
            var ctorOnType = m as EmitConstructorOnType;
            if (ctorOnType != null) { inner = ctorOnType.Constructor; parent = ctorOnType.Parent; }
            if (inner != null)
            {
                var ownM = inner as MethodBuilder;
                var ownC = inner as ConstructorBuilder;
                TypeBuilder? owner = ownM?.Owner ?? ownC?.Owner;
                if (owner != null && Own(owner) >= 0)
                {
                    _w.U8(2); TypeExpr(parent); _w.I32(Own(owner)); _w.I32(ownM != null ? ownM.Index : ownC!.Index);
                    return;
                }
                _w.U8(4); TypeExpr(parent); _w.I32(Ref(inner));
                return;
            }
            if (m is DynamicMethod) throw new NotSupportedException("A DynamicMethod cannot be called from a type written as an assembly.");
            _w.U8(0); _w.I32(Ref(m));
        }

        private void Field(FieldInfo f)
        {
            var fb = f as FieldBuilder;
            if (fb != null)
            {
                int k = Own(fb.Owner);
                if (k >= 0) { _w.U8(1); _w.I32(k); _w.I32(fb.Index); return; }
                if (!fb.Owner.IsCreated() || fb.Owner.RuntimeType == null) throw new NotSupportedException("Create '" + fb.Owner.FullName + "' before another type uses its fields.");
                _w.U8(0); _w.I32(Ref(fb));
                return;
            }
            var on = f as EmitFieldOnType;
            if (on != null)
            {
                var own = on.Field as FieldBuilder;
                if (own != null && Own(own.Owner) >= 0) { _w.U8(2); TypeExpr(on.Parent); _w.I32(Own(own.Owner)); _w.I32(own.Index); return; }
                _w.U8(4); TypeExpr(on.Parent); _w.I32(Ref(on.Field));
                return;
            }
            _w.U8(0); _w.I32(Ref(f));
        }
    }

    /// <summary>An assembly that can be written to a file or a stream (.NET 9's persisted Reflection.Emit).</summary>
    public sealed class PersistedAssemblyBuilder : AssemblyBuilder
    {
        public PersistedAssemblyBuilder(AssemblyName name, Assembly coreAssembly, IEnumerable<CustomAttributeBuilder>? assemblyAttributes = null)
            : base(name, true)
        {
            if (coreAssembly == null) throw new ArgumentNullException(nameof(coreAssembly));
            if (assemblyAttributes != null) foreach (var a in assemblyAttributes) SetCustomAttribute(a);
        }

        public void Save(string assemblyFileName)
        {
            if (assemblyFileName == null) throw new ArgumentNullException(nameof(assemblyFileName));
            File.WriteAllBytes(assemblyFileName, Image());
        }

        public void Save(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            var b = Image();
            stream.Write(b, 0, b.Length);
        }

        private byte[] Image()
        {
            var types = new List<TypeBuilder>();
            ModuleBuilder? module = null;
            foreach (var m in Modules)
            {
                module ??= m;
                foreach (var t in m.AllTypes()) if (t.EnclosingBuilder == null) t.AddWithNested(types);
            }
            var name = GetName();
            return new EmitWriter(types).Write(name, name.Name ?? "Emitted", module?.Name ?? (name.Name + ".dll"), AttributeList, module?.AttributeList);
        }
    }

    /// <summary>An enum built at run time: a value type with a value__ field and literal fields.</summary>
    public sealed class EnumBuilder : EmitTypeBase
    {
        internal readonly TypeBuilder Builder;
        private readonly FieldBuilder _value;
        internal EnumBuilder(TypeBuilder builder, Type underlying)
        {
            Builder = builder;
            _value = builder.DefineField("value__", underlying, FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
            UnderlyingTypeOfEnum = underlying;
        }
        internal readonly Type UnderlyingTypeOfEnum;
        public FieldBuilder UnderlyingField => _value;
        public FieldBuilder DefineLiteral(string literalName, object? literalValue)
        {
            var f = Builder.DefineField(literalName, this, FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal);
            f.SetConstant(literalValue);
            return f;
        }
        public Type? CreateType() => Builder.CreateType();
        public TypeInfo? CreateTypeInfo() => Builder.CreateTypeInfo();
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => Builder.SetCustomAttribute(customBuilder);
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => Builder.SetCustomAttribute(con, binaryAttribute);
        public override string Name => Builder.Name;
        public override string? Namespace => Builder.Namespace;
        public override string? FullName => Builder.FullName;
        public override Type? BaseType => typeof(Enum);
        protected override bool IsValueTypeImpl() => true;
        public override bool IsEnum => true;
        public override Type GetEnumUnderlyingType() => UnderlyingTypeOfEnum;
        protected override TypeAttributes GetAttributeFlagsImpl() => Builder.Attributes;
    }
}
