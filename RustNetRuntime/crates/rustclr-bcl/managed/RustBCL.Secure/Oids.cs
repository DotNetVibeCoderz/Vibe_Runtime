using System.Collections;
using System.Collections.Generic;
using System.Text;
using RustBCL.Secure;

namespace System.Security.Cryptography
{
    public sealed class Oid
    {
        string _value, _name;

        public Oid() { }
        public Oid(string oid) { _value = Names.Oid(oid) is { } known && oid.IndexOf('.') < 0 ? known : oid; }
        public Oid(string value, string friendlyName) { _value = value; _name = friendlyName; }
        public Oid(Oid oid) { ArgumentNullException.ThrowIfNull(oid); _value = oid._value; _name = oid._name; }

        public string Value
        {
            get => _value;
            set { if (_value != null && _value != value) throw new PlatformNotSupportedException("Setting the value of an Oid that has one is not supported."); _value = value; }
        }

        public string FriendlyName
        {
            get => _name ??= _value == null ? null : Names.Of(_value);
            set { if (_name != null && _name != value) throw new PlatformNotSupportedException("Setting the name of an Oid that has one is not supported."); _name = value; if (value != null) _value ??= Names.Oid(value); }
        }

        public static Oid FromFriendlyName(string friendlyName, OidGroup group)
        {
            ArgumentNullException.ThrowIfNull(friendlyName);
            return new Oid(Names.Oid(friendlyName) ?? throw new CryptographicException("No OID value matches this name."), friendlyName);
        }

        public static Oid FromOidValue(string oidValue, OidGroup group)
        {
            ArgumentNullException.ThrowIfNull(oidValue);
            return new Oid(oidValue, Names.Of(oidValue) ?? throw new CryptographicException("The OID value is invalid."));
        }
    }

    public sealed class OidCollection : ICollection, IEnumerable
    {
        readonly List<Oid> _all = new();
        public int Add(Oid oid) { _all.Add(oid); return _all.Count - 1; }
        public Oid this[int index] => _all[index];
        public Oid this[string oid]
        {
            get
            {
                string value = Names.Oid(oid) ?? oid;
                foreach (var o in _all) if (o.Value == value) return o;
                return null;
            }
        }
        public int Count => _all.Count;
        public OidEnumerator GetEnumerator() => new OidEnumerator(_all.GetEnumerator());
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        void ICollection.CopyTo(Array array, int index) => ((ICollection)_all).CopyTo(array, index);
        public void CopyTo(Oid[] array, int index) => _all.CopyTo(array, index);
        public bool IsSynchronized => false;
        public object SyncRoot => this;
    }

    public sealed class OidEnumerator : IEnumerator
    {
        readonly IEnumerator _of;
        internal OidEnumerator(IEnumerator of) { _of = of; }
        public Oid Current => (Oid)_of.Current;
        object IEnumerator.Current => _of.Current;
        public bool MoveNext() => _of.MoveNext();
        public void Reset() => _of.Reset();
    }

    public class AsnEncodedData
    {
        byte[] _raw = new byte[0];
        protected AsnEncodedData() { }
        public AsnEncodedData(byte[] rawData) { RawData = rawData; }
        public AsnEncodedData(ReadOnlySpan<byte> rawData) { _raw = rawData.ToArray(); }
        public AsnEncodedData(string oid, byte[] rawData) : this(new Oid(oid), rawData) { }
        public AsnEncodedData(string oid, ReadOnlySpan<byte> rawData) : this(new Oid(oid), rawData) { }
        public AsnEncodedData(Oid oid, byte[] rawData) { Oid = oid; RawData = rawData; }
        public AsnEncodedData(Oid oid, ReadOnlySpan<byte> rawData) { Oid = oid; _raw = rawData.ToArray(); }
        public AsnEncodedData(AsnEncodedData asnEncodedData) { CopyFrom(asnEncodedData ?? throw new ArgumentNullException(nameof(asnEncodedData))); }
        public Oid Oid { get; set; }
        public byte[] RawData { get => _raw; set => _raw = (byte[])(value ?? throw new ArgumentNullException(nameof(value))).Clone(); }
        public virtual void CopyFrom(AsnEncodedData asnEncodedData) { ArgumentNullException.ThrowIfNull(asnEncodedData); Oid = asnEncodedData.Oid; RawData = asnEncodedData._raw; }

        public virtual string Format(bool multiLine)
        {
            var s = new StringBuilder();
            foreach (byte b in _raw) s.Append(s.Length > 0 ? " " : "").Append(b.ToString("X2"));
            return s.ToString();
        }
    }
}
