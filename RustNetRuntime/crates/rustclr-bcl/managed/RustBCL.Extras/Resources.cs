// System.Resources: ResourceManager over the .resources files embedded in an
// assembly and in its satellites (CULTURE/NAME.resources.dll beside it), and
// the reader and writer of the format: strings, the primitive types, byte
// arrays and streams.
#nullable disable
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace System.Resources
{
    public class ResourceManager
    {
        protected Assembly MainAssembly;
        protected string BaseNameField;
        readonly Dictionary<string, ResourceSet> _sets = new Dictionary<string, ResourceSet>();
        string _neutral;

        protected ResourceManager() { }
        public ResourceManager(Type resourceSource)
        {
            if (resourceSource == null) throw new ArgumentNullException(nameof(resourceSource));
            (BaseNameField, MainAssembly) = (resourceSource.FullName, resourceSource.Assembly);
        }
        public ResourceManager(string baseName, Assembly assembly)
        {
            if (baseName == null) throw new ArgumentNullException(nameof(baseName));
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            (BaseNameField, MainAssembly) = (baseName, assembly);
        }
        public ResourceManager(string baseName, Assembly assembly, Type usingResourceSet) : this(baseName, assembly) { }

        public virtual string BaseName => BaseNameField;
        public virtual bool IgnoreCase { get; set; }

        /// <summary>The culture whose texts the assembly itself has.</summary>
        string Neutral => _neutral ??= GetNeutralResourcesLanguage(MainAssembly).Name;

        /// <summary>The texts of exactly this culture, or null.</summary>
        ResourceSet Of(CultureInfo culture)
        {
            string name = culture.Name;
            lock (_sets)
            {
                if (_sets.TryGetValue(name, out ResourceSet known)) return known;
                Assembly from = MainAssembly;
                if (name.Length > 0)
                    try { from = MainAssembly?.GetSatelliteAssembly(culture); }
                    catch (IOException) { from = null; }
                Stream s = from?.GetManifestResourceStream(GetResourceFileName(culture));
                return _sets[name] = s == null ? null : new ResourceSet(s);
            }
        }

        object Get(string name, CultureInfo culture, bool text)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            for (CultureInfo c = culture ?? CultureInfo.CurrentUICulture; ; c = c.Parent)
            {
                // the assembly's own language is in the assembly itself
                bool last = c.Name.Length == 0 || c.Name == Neutral;
                ResourceSet set = InternalGetResourceSet(last ? CultureInfo.InvariantCulture : c, true, false);
                object found = set == null ? null : text ? set.GetString(name, IgnoreCase) : set.GetObject(name, IgnoreCase);
                if (found != null) return found;
                if (!last) continue;
                if (set == null && !Ours()) throw new MissingManifestResourceException("Could not find the resource \"" + BaseName + ".resources\" among the resources \"" + string.Join("\", \"", MainAssembly.GetManifestResourceNames()) + "\" embedded in the assembly \"" + MainAssembly.GetName().Name + "\", nor among the resources in any satellite assemblies for the specified culture. Perhaps the resources were embedded with an incorrect name.");
                return null;
            }
        }

        // The framework's assemblies come without their texts: the SR classes
        // compilers generate then show the key.
        bool Ours()
        {
            string name = MainAssembly?.GetName().Name;
            return name == null || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("RustBCL", StringComparison.Ordinal);
        }

        public virtual string GetString(string name) => GetString(name, null);
        public virtual string GetString(string name, CultureInfo culture) => (string)Get(name, culture, true);
        public virtual object GetObject(string name) => GetObject(name, null);
        public virtual object GetObject(string name, CultureInfo culture) => Get(name, culture, false);
        public UnmanagedMemoryStream GetStream(string name) => GetStream(name, null);
        public UnmanagedMemoryStream GetStream(string name, CultureInfo culture) => GetObject(name, culture) switch
        {
            null => null,
            UnmanagedMemoryStream s => s,
            _ => throw new InvalidOperationException("Resource '" + name + "' was not a Stream - call GetObject instead."),
        };

        public virtual ResourceSet GetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents)
        {
            if (culture == null) throw new ArgumentNullException(nameof(culture));
            return InternalGetResourceSet(culture, createIfNotExists, tryParents);
        }

        protected virtual ResourceSet InternalGetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents)
        {
            for (CultureInfo c = culture; ; c = c.Parent)
            {
                if (Of(c) is ResourceSet set) return set;
                if (!tryParents || c.Name.Length == 0) return null;
            }
        }

        protected static CultureInfo GetNeutralResourcesLanguage(Assembly a)
        {
            string name = Told(a, "NeutralResourcesLanguageAttribute", "CultureName");
            return name == null ? CultureInfo.InvariantCulture : new CultureInfo(name);
        }
        protected static Version GetSatelliteContractVersion(Assembly a)
        {
            string version = Told(a, "SatelliteContractVersionAttribute", "Version");
            return version == null ? null : new Version(version);
        }
        // The attributes come from an assembly above this one.
        static string Told(Assembly a, string attribute, string property)
        {
            if (a != null)
                foreach (object d in a.GetCustomAttributes(false))
                    if (d.GetType().Name == attribute) return d.GetType().GetProperty(property)?.GetValue(d) as string;
            return null;
        }
        protected virtual string GetResourceFileName(CultureInfo culture) => BaseName + (culture.Name.Length == 0 ? "" : "." + culture.Name) + ".resources";
        public virtual Type ResourceSetType => typeof(ResourceSet);
        public static readonly int MagicNumber = unchecked((int)0xBEEFCACE);
        public static readonly int HeaderVersionNumber = 1;
        public virtual void ReleaseAllResources() { lock (_sets) _sets.Clear(); }
    }

    public interface IResourceReader : IEnumerable, IDisposable
    {
        void Close();
        new IDictionaryEnumerator GetEnumerator();
    }

    public interface IResourceWriter : IDisposable
    {
        void AddResource(string name, string value);
        void AddResource(string name, object value);
        void AddResource(string name, byte[] value);
        void Close();
        void Generate();
    }

    public sealed class ResourceReader : IResourceReader
    {
        ResourceSet _set;

        public ResourceReader(string fileName) : this(new MemoryStream(File.ReadAllBytes(fileName))) { }
        public ResourceReader(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            _set = new ResourceSet(stream);
        }

        ResourceSet Open => _set ?? throw new InvalidOperationException("ResourceReader is closed.");
        public IDictionaryEnumerator GetEnumerator() => Open.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void GetResourceData(string resourceName, out string resourceType, out byte[] resourceData)
        {
            if (resourceName == null) throw new ArgumentNullException(nameof(resourceName));
            if (!Open.Raw(resourceName, out resourceType, out resourceData)) throw new ArgumentException("The specified resource name \"" + resourceName + "\" does not exist in the resource file.");
        }
        public void Close() => _set = null;
        public void Dispose() => _set = null;
    }

    /// <summary>Writes the .resources format, version 2, byte for byte as .NET does.</summary>
    public sealed class ResourceWriter : IResourceWriter
    {
        sealed class Held
        {
            internal string Type;   // with it, Data is what AddResourceData was given
            internal object Value;
            internal byte[] Data;
        }

        readonly SortedDictionary<string, Held> _all = new SortedDictionary<string, Held>(StringComparer.Ordinal);
        readonly HashSet<string> _folded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Stream _to;
        bool _done;

        public ResourceWriter(string fileName) { _to = new FileStream(fileName ?? throw new ArgumentNullException(nameof(fileName)), FileMode.Create, FileAccess.Write, FileShare.None); }
        public ResourceWriter(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (!stream.CanWrite) throw new ArgumentException("Stream was not writable.");
            _to = stream;
        }

        public Func<Type, string> TypeNameConverter { get; set; }

        void Add(string name, Held value)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (_done || _to == null) throw new InvalidOperationException("The resource writer has already been closed and cannot be edited.");
            if (!_folded.Add(name)) throw new ArgumentException("Item has already been added. Key in dictionary: '" + name + "'  Key being added: '" + name + "'");
            _all.Add(name, value);
        }

        public void AddResource(string name, string value) => Add(name, new Held { Value = value });
        public void AddResource(string name, byte[] value) => Add(name, new Held { Value = value });
        public void AddResource(string name, Stream value) => AddResource(name, value, false);
        public void AddResource(string name, Stream value, bool closeAfterWrite) => AddResource(name, (object)value, closeAfterWrite);
        public void AddResource(string name, object value) => AddResource(name, value, false);

        void AddResource(string name, object value, bool close)
        {
            if (value is Stream s)
            {
                if (!s.CanSeek) throw new ArgumentException("Stream does not support seeking.");
                using var copy = new MemoryStream();
                long at = s.Position;
                s.Position = 0;
                s.CopyTo(copy);
                s.Position = at;
                if (close) s.Dispose();
                value = new MemoryStream(copy.ToArray(), false);
            }
            Add(name, new Held { Value = value });
        }

        public void AddResourceData(string name, string typeName, byte[] serializedData)
        {
            if (typeName == null) throw new ArgumentNullException(nameof(typeName));
            if (serializedData == null) throw new ArgumentNullException(nameof(serializedData));
            Add(name, new Held { Type = typeName, Data = serializedData });
        }

        static void Number(BinaryWriter w, int n) { for (; n >= 0x80; n >>= 7) w.Write((byte)(n | 0x80)); w.Write((byte)n); }

        static int Put(BinaryWriter w, Held held, List<string> types)
        {
            if (held.Type != null)
            {
                int known = types.IndexOf(held.Type);
                if (known < 0) { known = types.Count; types.Add(held.Type); }
                Number(w, 64 + known);
                w.Write(held.Data);
                return 0;
            }
            switch (held.Value)
            {
                case null: w.Write((byte)0); break;
                case string s: w.Write((byte)1); w.Write(s); break;
                case bool b: w.Write((byte)2); w.Write(b); break;
                case char c: w.Write((byte)3); w.Write((ushort)c); break;
                case byte b: w.Write((byte)4); w.Write(b); break;
                case sbyte b: w.Write((byte)5); w.Write(b); break;
                case short n: w.Write((byte)6); w.Write(n); break;
                case ushort n: w.Write((byte)7); w.Write(n); break;
                case int n: w.Write((byte)8); w.Write(n); break;
                case uint n: w.Write((byte)9); w.Write(n); break;
                case long n: w.Write((byte)10); w.Write(n); break;
                case ulong n: w.Write((byte)11); w.Write(n); break;
                case float n: w.Write((byte)12); w.Write(n); break;
                case double n: w.Write((byte)13); w.Write(n); break;
                case decimal n: w.Write((byte)14); w.Write(n); break;
                case DateTime d: w.Write((byte)15); w.Write(d.ToBinary()); break;
                case TimeSpan t: w.Write((byte)16); w.Write(t.Ticks); break;
                case byte[] all: w.Write((byte)32); w.Write(all.Length); w.Write(all); break;
                case MemoryStream m: byte[] data = m.ToArray(); w.Write((byte)33); w.Write(data.Length); w.Write(data); break;
                default: throw new PlatformNotSupportedException("Resources of type '" + held.Value.GetType() + "' cannot be written: it is not a primitive type.");
            }
            return 0;
        }

        public void Generate()
        {
            if (_done || _to == null) throw new InvalidOperationException("The resource writer has already been closed and cannot be edited.");
            using var whole = new MemoryStream();
            var w = new BinaryWriter(whole, Encoding.UTF8);
            w.Write(ResourceManager.MagicNumber);
            w.Write(ResourceManager.HeaderVersionNumber);
            var kinds = new MemoryStream();
            var k = new BinaryWriter(kinds, Encoding.UTF8);
            k.Write("System.Resources.ResourceReader, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            k.Write("System.Resources.RuntimeResourceSet");
            w.Write((int)kinds.Length);
            w.Write(kinds.ToArray());
            w.Write(2);
            w.Write(_all.Count);
            var types = new List<string>();
            int[] hashes = new int[_all.Count], places = new int[_all.Count];
            var names = new MemoryStream();
            var n = new BinaryWriter(names, Encoding.Unicode);
            var data = new MemoryStream();
            var d = new BinaryWriter(data, Encoding.UTF8);
            int i = 0;
            foreach (KeyValuePair<string, Held> r in _all)
            {
                hashes[i] = ResourceSet.Hash(r.Key);
                places[i++] = (int)names.Length;
                n.Write(r.Key);
                n.Write((int)data.Length);
                Put(d, r.Value, types);
            }
            w.Write(types.Count);
            foreach (string t in types) w.Write(t);
            Array.Sort(hashes, places);
            int over = (int)whole.Length & 7;
            for (int p = 0; over > 0 && p < 8 - over; p++) w.Write((byte)"PAD"[p % 3]);
            foreach (int h in hashes) w.Write(h);
            foreach (int p in places) w.Write(p);
            w.Write((int)(whole.Length + names.Length + 4));
            w.Write(names.ToArray());
            w.Write(data.ToArray());
            whole.Position = 0;
            whole.CopyTo(_to);
            _to.Flush();
            _done = true;
        }

        public void Close() => Dispose();
        public void Dispose()
        {
            if (_to == null) return;
            if (!_done) Generate();
            _to.Dispose();
            _to = null;
        }
    }

    public class ResourceSet : IDisposable, IEnumerable
    {
        // The file as it is; a name is found by its hash when it is asked for.
        readonly byte[] _file;
        readonly Dictionary<string, object> _known = new Dictionary<string, object>();
        readonly string[] _types;
        readonly int _count, _hashes, _positions, _names, _data, _version;

        protected ResourceSet() { _file = Array.Empty<byte>(); _types = Array.Empty<string>(); }
        public ResourceSet(string fileName) : this(new MemoryStream(File.ReadAllBytes(fileName))) { }
        public ResourceSet(IResourceReader reader) : this()
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            IDictionaryEnumerator e = reader.GetEnumerator();
            while (e.MoveNext()) _known[(string)e.Key] = e.Value;
        }

        internal static int Hash(string name)
        {
            uint hash = 5381;
            foreach (char c in name) hash = ((hash << 5) + hash) ^ c;
            return (int)hash;
        }

        /// <summary>A resource as its type's name and its bytes.</summary>
        internal bool Raw(string name, out string type, out byte[] data)
        {
            (type, data) = (null, null);
            int at = Find(name);
            if (at < 0) return false;
            // up to the next one, or to the end
            int end = _file.Length;
            for (int i = 0; i < _count; i++) { NameAt(i, out int other); if (other > at && other < end) end = other; }
            int kind = Packed(ref at);
            type = _version == 1 ? kind < 0 ? "ResourceTypeCode.Null" : _types[kind] : kind >= 64 ? _types[kind - 64] : "ResourceTypeCode." + Codes[kind];
            data = _file.AsSpan(at, end - at).ToArray();
            return true;
        }

        static readonly string[] Codes = { "Null", "String", "Boolean", "Char", "Byte", "SByte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double", "Decimal", "DateTime", "TimeSpan",
            "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "ByteArray", "Stream" };

        public ResourceSet(Stream stream)
        {
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                _file = copy.ToArray();
            }
            if (_file.Length < 12 || (uint)Int(0) != 0xBEEFCACE) throw new ArgumentException("Stream is not a valid resource file.");
            int at = 12 + Int(8);
            _version = Int(at);
            _count = Int(at + 4);
            _types = new string[Int(at + 8)];
            at += 12;
            for (int i = 0; i < _types.Length; i++)
            {
                int n = Packed(ref at);
                _types[i] = Encoding.UTF8.GetString(_file, at, n);
                at += n;
            }
            at = (at + 7) & ~7;
            _hashes = at;
            _positions = at + 4 * _count;
            _data = Int(_positions + 4 * _count);
            _names = _positions + 4 * _count + 4;
        }

        int Int(int at) => _file[at] | _file[at + 1] << 8 | _file[at + 2] << 16 | _file[at + 3] << 24;
        long Long(int at) => (uint)Int(at) | (long)Int(at + 4) << 32;

        int Packed(ref int at)
        {
            int n = 0, shift = 0;
            while (true)
            {
                byte b = _file[at++];
                n |= (b & 0x7F) << shift;
                if (b < 0x80) return n;
                shift += 7;
            }
        }

        string NameAt(int index, out int value)
        {
            int at = _names + Int(_positions + 4 * index), n = Packed(ref at);
            string name = Encoding.Unicode.GetString(_file, at, n);
            value = _data + Int(at + n);
            return name;
        }

        int Find(string name)
        {
            int want = Hash(name), low = 0, high = _count - 1;
            while (low <= high)
            {
                int mid = (low + high) >> 1, h = Int(_hashes + 4 * mid);
                if (h < want) { low = mid + 1; continue; }
                if (h > want) { high = mid - 1; continue; }
                while (mid > 0 && Int(_hashes + 4 * (mid - 1)) == want) mid--;
                for (; mid < _count && Int(_hashes + 4 * mid) == want; mid++)
                    if (NameAt(mid, out int value) == name) return value;
                return -1;
            }
            return -1;
        }

        object Read(int at)
        {
            int kind = Packed(ref at);
            if (_version == 1)
            {
                if (kind < 0) return null;
                string type = _types[kind];
                int end = type.IndexOf(',');
                kind = Array.IndexOf(s_first, end < 0 ? type : type.Substring(0, end));
                if (kind < 0) throw new NotSupportedException("A resource of type " + type + " is not supported.");
            }
            switch (kind)
            {
                case 0: return null;
                case 1: int n = Packed(ref at); return Encoding.UTF8.GetString(_file, at, n);
                case 2: return _file[at] != 0;
                case 3: return (char)(_file[at] | _file[at + 1] << 8);
                case 4: return _file[at];
                case 5: return (sbyte)_file[at];
                case 6: return (short)(_file[at] | _file[at + 1] << 8);
                case 7: return (ushort)(_file[at] | _file[at + 1] << 8);
                case 8: return Int(at);
                case 9: return (uint)Int(at);
                case 10: return Long(at);
                case 11: return (ulong)Long(at);
                case 12: return BitConverter.Int32BitsToSingle(Int(at));
                case 13: return BitConverter.Int64BitsToDouble(Long(at));
                case 14: int flags = Int(at + 12); return new decimal(Int(at), Int(at + 4), Int(at + 8), flags < 0, (byte)(flags >> 16));
                case 15: long d = Long(at); return new DateTime(d & 0x3FFFFFFFFFFFFFFF, (DateTimeKind)((ulong)d >> 62 & 3));
                case 16: return new TimeSpan(Long(at));
                case 32:
                case 33:
                    var bytes = new byte[Int(at)];
                    Array.Copy(_file, at + 4, bytes, 0, bytes.Length);
                    return kind == 32 ? bytes : Pinned(bytes);
                default: throw new NotSupportedException("A resource of type " + (kind >= 64 && kind - 64 < _types.Length ? _types[kind - 64] : kind.ToString()) + " is not supported.");
            }
        }

        // What a stream resource points into lives as long as the stream.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UnmanagedMemoryStream, byte[]> s_held = new();

        static unsafe UnmanagedMemoryStream Pinned(byte[] bytes)
        {
            byte[] room = bytes.Length == 0 ? new byte[1] : bytes;
            UnmanagedMemoryStream s;
            fixed (byte* p = room) s = new UnmanagedMemoryStream(p, bytes.Length);
            s_held.Add(s, room);
            return s;
        }

        static readonly string[] s_first = { null, "System.String", "System.Boolean", "System.Char", "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64", "System.UInt64", "System.Single", "System.Double", "System.Decimal", "System.DateTime", "System.TimeSpan" };

        public virtual object GetObject(string name) => GetObject(name, false);
        public virtual object GetObject(string name, bool ignoreCase)
        {
            lock (_known)
            {
                if (_known.TryGetValue(name, out object known)) return known;
                int at = Find(name);
                if (at < 0 && ignoreCase)
                    for (int i = 0; i < _count && at < 0; i++)
                        if (string.Equals(NameAt(i, out int value), name, StringComparison.OrdinalIgnoreCase)) at = value;
                object found = at < 0 ? null : Read(at);
                if (found is not Stream) _known[name] = found; // a stream is read once
                return found;
            }
        }
        public virtual string GetString(string name) => GetString(name, false);
        public virtual string GetString(string name, bool ignoreCase) => GetObject(name, ignoreCase) is object o ? o as string ?? throw new InvalidOperationException("Resource '" + name + "' was not a String - call GetObject instead.") : null;

        public IDictionaryEnumerator GetEnumerator()
        {
            var all = new Hashtable();
            if (_count == 0) foreach (KeyValuePair<string, object> k in _known) all[k.Key] = k.Value;
            for (int i = 0; i < _count; i++) { string name = NameAt(i, out int at); all[name] = Read(at); }
            return all.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public virtual void Close() => Dispose();
        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool disposing) { }
        public virtual Type GetDefaultReader() => typeof(ResourceReader);
        public virtual Type GetDefaultWriter() => typeof(ResourceWriter);
    }

    public class MissingManifestResourceException : SystemException
    {
        public MissingManifestResourceException() : base("Unable to find manifest resource.") { }
        public MissingManifestResourceException(string message) : base(message) { }
        public MissingManifestResourceException(string message, Exception inner) : base(message, inner) { }
    }

    public class MissingSatelliteAssemblyException : SystemException
    {
        public MissingSatelliteAssemblyException() : base("Resource lookup fell back to the ultimate fallback resources in a satellite assembly, but that satellite either was not found or could not be loaded. Please consider reinstalling or repairing the application.") { }
        public MissingSatelliteAssemblyException(string message) : base(message) { }
        public MissingSatelliteAssemblyException(string message, string cultureName) : base(message) => CultureName = cultureName;
        public MissingSatelliteAssemblyException(string message, Exception inner) : base(message, inner) { }
        public string CultureName { get; }
    }
}
