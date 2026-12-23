// System.Runtime.Serialization: what serializers in NuGet packages name. The
// data contract attributes, and SerializationInfo with its helpers. There is
// no BinaryFormatter behind it, nor in .NET 9 and later.

using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace System.Runtime.Serialization
{
    [Flags]
    public enum StreamingContextStates { CrossProcess = 1, CrossMachine = 2, File = 4, Persistence = 8, Remoting = 16, Other = 32, Clone = 64, CrossAppDomain = 128, All = 255 }

    public readonly struct StreamingContext
    {
        readonly object _context;
        readonly StreamingContextStates _state;
        public StreamingContext(StreamingContextStates state) : this(state, null) { }
        public StreamingContext(StreamingContextStates state, object additional) { _state = state; _context = additional; }
        public StreamingContextStates State => _state;
        public object Context => _context;
        public override bool Equals(object obj) => obj is StreamingContext c && c._context == _context && c._state == _state;
        public override int GetHashCode() => (int)_state;
    }

    public interface ISerializable { void GetObjectData(SerializationInfo info, StreamingContext context); }
    public interface IDeserializationCallback { void OnDeserialization(object sender); }
    public interface IObjectReference { object GetRealObject(StreamingContext context); }

    public interface IFormatterConverter
    {
        object Convert(object value, Type type);
        object Convert(object value, TypeCode typeCode);
        bool ToBoolean(object value);
        char ToChar(object value);
        sbyte ToSByte(object value);
        byte ToByte(object value);
        short ToInt16(object value);
        ushort ToUInt16(object value);
        int ToInt32(object value);
        uint ToUInt32(object value);
        long ToInt64(object value);
        ulong ToUInt64(object value);
        float ToSingle(object value);
        double ToDouble(object value);
        decimal ToDecimal(object value);
        DateTime ToDateTime(object value);
        string ToString(object value);
    }

    public class FormatterConverter : IFormatterConverter
    {
        static CultureInfo C => CultureInfo.InvariantCulture;
        public object Convert(object value, Type type) => System.Convert.ChangeType(value, type, C);
        public object Convert(object value, TypeCode typeCode) => System.Convert.ChangeType(value, typeCode, C);
        public bool ToBoolean(object value) => System.Convert.ToBoolean(value, C);
        public char ToChar(object value) => System.Convert.ToChar(value, C);
        public sbyte ToSByte(object value) => System.Convert.ToSByte(value, C);
        public byte ToByte(object value) => System.Convert.ToByte(value, C);
        public short ToInt16(object value) => System.Convert.ToInt16(value, C);
        public ushort ToUInt16(object value) => System.Convert.ToUInt16(value, C);
        public int ToInt32(object value) => System.Convert.ToInt32(value, C);
        public uint ToUInt32(object value) => System.Convert.ToUInt32(value, C);
        public long ToInt64(object value) => System.Convert.ToInt64(value, C);
        public ulong ToUInt64(object value) => System.Convert.ToUInt64(value, C);
        public float ToSingle(object value) => System.Convert.ToSingle(value, C);
        public double ToDouble(object value) => System.Convert.ToDouble(value, C);
        public decimal ToDecimal(object value) => System.Convert.ToDecimal(value, C);
        public DateTime ToDateTime(object value) => System.Convert.ToDateTime(value, C);
        public string ToString(object value) => System.Convert.ToString(value, C);
    }

    public readonly struct SerializationEntry
    {
        internal SerializationEntry(string name, object value, Type type) { Name = name; Value = value; ObjectType = type; }
        public string Name { get; }
        public object Value { get; }
        public Type ObjectType { get; }
    }

    public sealed class SerializationInfoEnumerator : IEnumerator
    {
        readonly List<SerializationEntry> _entries;
        int _at = -1;
        internal SerializationInfoEnumerator(List<SerializationEntry> entries) { _entries = entries; }
        public bool MoveNext() => _at + 1 < _entries.Count && ++_at >= 0;
        public void Reset() { _at = -1; }
        public SerializationEntry Current => _at >= 0 ? _entries[_at] : throw new InvalidOperationException("Enumeration has either not started or has already finished.");
        object IEnumerator.Current => Current;
        public string Name => Current.Name;
        public object Value => Current.Value;
        public Type ObjectType => Current.ObjectType;
    }

    public sealed class SerializationInfo
    {
        readonly List<SerializationEntry> _entries = new List<SerializationEntry>();
        readonly IFormatterConverter _converter;

        public SerializationInfo(Type type, IFormatterConverter converter)
        {
            if (type == null || converter == null) throw new ArgumentNullException(type == null ? nameof(type) : nameof(converter));
            ObjectType = type;
            FullTypeName = type.FullName;
            AssemblyName = type.Assembly.FullName;
            _converter = converter;
        }

        public Type ObjectType { get; private set; }
        public string FullTypeName { get; set; }
        public string AssemblyName { get; set; }
        public bool IsFullTypeNameSetExplicit => false;
        public bool IsAssemblyNameSetExplicit => false;
        public int MemberCount => _entries.Count;
        public void SetType(Type type) { ObjectType = type ?? throw new ArgumentNullException(nameof(type)); FullTypeName = type.FullName; AssemblyName = type.Assembly.FullName; }
        public SerializationInfoEnumerator GetEnumerator() => new SerializationInfoEnumerator(_entries);

        public void AddValue(string name, object value, Type type)
        {
            if (name == null || type == null) throw new ArgumentNullException(name == null ? nameof(name) : nameof(type));
            foreach (var e in _entries) if (e.Name == name) throw new SerializationException("Cannot add the same member twice to a SerializationInfo object.");
            _entries.Add(new SerializationEntry(name, value, type));
        }
        public void AddValue(string name, object value) => AddValue(name, value, value?.GetType() ?? typeof(object));
        public void AddValue(string name, bool value) => AddValue(name, value, typeof(bool));
        public void AddValue(string name, char value) => AddValue(name, value, typeof(char));
        public void AddValue(string name, sbyte value) => AddValue(name, value, typeof(sbyte));
        public void AddValue(string name, byte value) => AddValue(name, value, typeof(byte));
        public void AddValue(string name, short value) => AddValue(name, value, typeof(short));
        public void AddValue(string name, ushort value) => AddValue(name, value, typeof(ushort));
        public void AddValue(string name, int value) => AddValue(name, value, typeof(int));
        public void AddValue(string name, uint value) => AddValue(name, value, typeof(uint));
        public void AddValue(string name, long value) => AddValue(name, value, typeof(long));
        public void AddValue(string name, ulong value) => AddValue(name, value, typeof(ulong));
        public void AddValue(string name, float value) => AddValue(name, value, typeof(float));
        public void AddValue(string name, double value) => AddValue(name, value, typeof(double));
        public void AddValue(string name, decimal value) => AddValue(name, value, typeof(decimal));
        public void AddValue(string name, DateTime value) => AddValue(name, value, typeof(DateTime));

        object Find(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            foreach (var e in _entries) if (e.Name == name) return e.Value;
            throw new SerializationException("Member '" + name + "' was not found.");
        }

        public object GetValue(string name, Type type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            object value = Find(name);
            return value == null || type.IsInstanceOfType(value) ? value : _converter.Convert(value, type);
        }
        public bool GetBoolean(string name) => Find(name) is bool b ? b : _converter.ToBoolean(Find(name));
        public char GetChar(string name) => _converter.ToChar(Find(name));
        public sbyte GetSByte(string name) => _converter.ToSByte(Find(name));
        public byte GetByte(string name) => _converter.ToByte(Find(name));
        public short GetInt16(string name) => _converter.ToInt16(Find(name));
        public ushort GetUInt16(string name) => _converter.ToUInt16(Find(name));
        public int GetInt32(string name) => Find(name) is int n ? n : _converter.ToInt32(Find(name));
        public uint GetUInt32(string name) => _converter.ToUInt32(Find(name));
        public long GetInt64(string name) => _converter.ToInt64(Find(name));
        public ulong GetUInt64(string name) => _converter.ToUInt64(Find(name));
        public float GetSingle(string name) => _converter.ToSingle(Find(name));
        public double GetDouble(string name) => _converter.ToDouble(Find(name));
        public decimal GetDecimal(string name) => _converter.ToDecimal(Find(name));
        public DateTime GetDateTime(string name) => _converter.ToDateTime(Find(name));
        public string GetString(string name) => Find(name) is object v ? v as string ?? _converter.ToString(v) : null;
    }

    public abstract class SerializationBinder
    {
        public virtual void BindToName(Type serializedType, out string assemblyName, out string typeName) { assemblyName = null; typeName = null; }
        public abstract Type BindToType(string assemblyName, string typeName);
    }

    public static class FormatterServices
    {
        public static object GetUninitializedObject(Type type) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        public static object GetSafeUninitializedObject(Type type) => GetUninitializedObject(type);
        public static Type GetTypeFromAssembly(System.Reflection.Assembly assem, string name) => assem.GetType(name);
    }

    [AttributeUsage(AttributeTargets.Method, Inherited = false)] public sealed class OnSerializingAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method, Inherited = false)] public sealed class OnSerializedAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method, Inherited = false)] public sealed class OnDeserializingAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method, Inherited = false)] public sealed class OnDeserializedAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Field, Inherited = false)] public sealed class OptionalFieldAttribute : Attribute { public int VersionAdded { get; set; } = 1; }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum, Inherited = false)]
    public sealed class DataContractAttribute : Attribute
    {
        string _name, _namespace;
        bool _reference;
        public string Name { get => _name; set { _name = value; IsNameSetExplicitly = true; } }
        public string Namespace { get => _namespace; set { _namespace = value; IsNamespaceSetExplicitly = true; } }
        public bool IsReference { get => _reference; set { _reference = value; IsReferenceSetExplicitly = true; } }
        public bool IsNameSetExplicitly { get; private set; }
        public bool IsNamespaceSetExplicitly { get; private set; }
        public bool IsReferenceSetExplicitly { get; private set; }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
    public sealed class DataMemberAttribute : Attribute
    {
        string _name;
        int _order = -1;
        public string Name { get => _name; set { _name = value; IsNameSetExplicitly = true; } }
        public bool IsNameSetExplicitly { get; private set; }
        public int Order { get => _order; set => _order = value >= 0 ? value : throw new InvalidDataContractException("Property 'Order' in DataMemberAttribute attribute cannot be a negative number."); }
        public bool IsRequired { get; set; }
        public bool EmitDefaultValue { get; set; } = true;
    }

    [AttributeUsage(AttributeTargets.Field, Inherited = false)]
    public sealed class EnumMemberAttribute : Attribute
    {
        string _value;
        public string Value { get => _value; set { _value = value; IsValueSetExplicitly = true; } }
        public bool IsValueSetExplicitly { get; private set; }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)] public sealed class IgnoreDataMemberAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true)]
    public sealed class KnownTypeAttribute : Attribute
    {
        public KnownTypeAttribute(Type type) { Type = type; }
        public KnownTypeAttribute(string methodName) { MethodName = methodName; }
        public Type Type { get; }
        public string MethodName { get; }
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class CollectionDataContractAttribute : Attribute
    {
        public string Name { get; set; }
        public string Namespace { get; set; }
        public string ItemName { get; set; }
        public string KeyName { get; set; }
        public string ValueName { get; set; }
        public bool IsReference { get; set; }
    }

    public class InvalidDataContractException : Exception
    {
        public InvalidDataContractException() { }
        public InvalidDataContractException(string message) : base(message) { }
        public InvalidDataContractException(string message, Exception innerException) : base(message, innerException) { }
    }
}

namespace System.Runtime.Serialization.Formatters
{
    public enum FormatterAssemblyStyle { Simple, Full }
    public enum FormatterTypeStyle { TypesWhenNeeded, TypesAlways, XsdString }
    public enum TypeFilterLevel { Low = 2, Full = 3 }
}
