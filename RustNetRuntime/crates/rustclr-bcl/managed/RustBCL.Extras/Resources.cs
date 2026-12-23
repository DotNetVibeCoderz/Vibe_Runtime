// System.Resources.ResourceManager over the .resources files embedded in an
// assembly: strings, the primitive types and byte arrays. There is one set of
// texts, the neutral one: satellite assemblies are not looked for. A resource
// that is not there answers null, and the SR classes compilers generate then
// show its key.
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
        readonly Assembly _assembly;
        ResourceSet _set;
        bool _looked;

        protected ResourceManager() { }
        public ResourceManager(Type resourceSource) { BaseName = resourceSource.FullName; _assembly = resourceSource.Assembly; }
        public ResourceManager(string baseName, Assembly assembly) { BaseName = baseName; _assembly = assembly; }
        public ResourceManager(string baseName, Assembly assembly, Type usingResourceSet) : this(baseName, assembly) { }

        public virtual string BaseName { get; }
        public virtual bool IgnoreCase { get; set; }

        ResourceSet Set
        {
            get
            {
                if (_looked) return _set;
                Stream s = _assembly?.GetManifestResourceStream(BaseName + ".resources");
                if (s != null) _set = new ResourceSet(s);
                _looked = true;
                return _set;
            }
        }

        public virtual string GetString(string name) => GetString(name, null);
        public virtual string GetString(string name, CultureInfo culture)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            return Set?.GetString(name, IgnoreCase);
        }
        public virtual object GetObject(string name) => GetObject(name, null);
        public virtual object GetObject(string name, CultureInfo culture)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            return Set?.GetObject(name, IgnoreCase);
        }
        public Stream GetStream(string name) => GetStream(name, null);
        public Stream GetStream(string name, CultureInfo culture) => GetObject(name, culture) is byte[] b ? new MemoryStream(b, false) : null;
        public virtual ResourceSet GetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents) => tryParents || culture.Name.Length == 0 ? Set : null;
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
            foreach (object d in a.GetCustomAttributes(false))
                if (d.GetType().Name == attribute) return d.GetType().GetProperty(property)?.GetValue(d) as string;
            return null;
        }
        protected virtual string GetResourceFileName(CultureInfo culture) => BaseName + (culture.Name.Length == 0 ? "" : "." + culture.Name) + ".resources";
        protected virtual ResourceSet InternalGetResourceSet(CultureInfo culture, bool createIfNotExists, bool tryParents) => GetResourceSet(culture, createIfNotExists, tryParents);
        public virtual Type ResourceSetType => typeof(ResourceSet);
        public static readonly int MagicNumber = unchecked((int)0xBEEFCACE);
        public static readonly int HeaderVersionNumber = 1;
        public virtual void ReleaseAllResources() { _set = null; _looked = false; }
    }

    public class ResourceSet : IDisposable, IEnumerable
    {
        // The file as it is; a name is found by its hash when it is asked for.
        readonly byte[] _file;
        readonly Dictionary<string, object> _known = new Dictionary<string, object>();
        readonly string[] _types;
        readonly int _count, _hashes, _positions, _names, _data, _version;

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
            uint hash = 5381;
            foreach (char c in name) hash = ((hash << 5) + hash) ^ c;
            int want = (int)hash, low = 0, high = _count - 1;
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
                    return bytes;
                default: throw new NotSupportedException("A resource of type " + (kind >= 64 && kind - 64 < _types.Length ? _types[kind - 64] : kind.ToString()) + " is not supported.");
            }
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
                _known[name] = found;
                return found;
            }
        }
        public virtual string GetString(string name) => GetString(name, false);
        public virtual string GetString(string name, bool ignoreCase) => GetObject(name, ignoreCase) is object o ? o as string ?? throw new InvalidOperationException("Resource '" + name + "' was not a String - call GetObject instead.") : null;

        public IDictionaryEnumerator GetEnumerator()
        {
            var all = new Hashtable();
            for (int i = 0; i < _count; i++) { string name = NameAt(i, out int at); all[name] = Read(at); }
            return all.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public virtual void Close() { }
        public void Dispose() { }
    }

    public class MissingManifestResourceException : SystemException
    {
        public MissingManifestResourceException() : base("Unable to find manifest resource.") { }
        public MissingManifestResourceException(string message) : base(message) { }
        public MissingManifestResourceException(string message, Exception inner) : base(message, inner) { }
    }
}
