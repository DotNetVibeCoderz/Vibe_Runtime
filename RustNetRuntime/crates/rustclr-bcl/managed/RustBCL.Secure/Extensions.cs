using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using RustBCL.Secure;

namespace System.Security.Cryptography.X509Certificates
{
    public class X509Extension : AsnEncodedData
    {
        protected X509Extension() { }
        public X509Extension(AsnEncodedData encodedExtension, bool critical) : base(encodedExtension) { Critical = critical; }
        public X509Extension(Oid oid, byte[] rawData, bool critical) : base(oid, rawData) { Critical = critical; }
        public X509Extension(Oid oid, ReadOnlySpan<byte> rawData, bool critical) : base(oid, rawData) { Critical = critical; }
        public X509Extension(string oid, byte[] rawData, bool critical) : base(oid, rawData) { Critical = critical; }
        public X509Extension(string oid, ReadOnlySpan<byte> rawData, bool critical) : base(oid, rawData) { Critical = critical; }
        public bool Critical { get; set; }
        public override void CopyFrom(AsnEncodedData asnEncodedData) { base.CopyFrom(asnEncodedData); if (asnEncodedData is X509Extension e) Critical = e.Critical; }

        internal static X509Extension Make(Oid oid, byte[] raw, bool critical) => oid.Value switch
        {
            "2.5.29.14" => new X509SubjectKeyIdentifierExtension(new AsnEncodedData(oid, raw), critical),
            "2.5.29.15" => new X509KeyUsageExtension(new AsnEncodedData(oid, raw), critical),
            "2.5.29.17" => new X509SubjectAlternativeNameExtension(raw, critical),
            "2.5.29.19" => new X509BasicConstraintsExtension(new AsnEncodedData(oid, raw), critical),
            "2.5.29.35" => new X509AuthorityKeyIdentifierExtension(raw, critical),
            "2.5.29.37" => new X509EnhancedKeyUsageExtension(new AsnEncodedData(oid, raw), critical),
            _ => new X509Extension(oid, raw, critical),
        };
    }

    public sealed class X509ExtensionCollection : ICollection, IEnumerable<X509Extension>
    {
        readonly List<X509Extension> _all = new();
        public int Count => _all.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public X509Extension this[int index] => _all[index];
        public X509Extension this[string oid]
        {
            get
            {
                string value = Names.Oid(oid) ?? oid;
                foreach (var e in _all) if (e.Oid.Value == value) return e;
                return null;
            }
        }
        public int Add(X509Extension extension) { _all.Add(extension ?? throw new ArgumentNullException(nameof(extension))); return _all.Count - 1; }
        public void CopyTo(X509Extension[] array, int index) => _all.CopyTo(array, index);
        void ICollection.CopyTo(Array array, int index) => ((ICollection)_all).CopyTo(array, index);
        public X509ExtensionEnumerator GetEnumerator() => new X509ExtensionEnumerator(_all);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        IEnumerator<X509Extension> IEnumerable<X509Extension>.GetEnumerator() => GetEnumerator();
    }

    public sealed class X509ExtensionEnumerator : IEnumerator, IEnumerator<X509Extension>
    {
        readonly List<X509Extension> _of;
        int _at = -1;
        internal X509ExtensionEnumerator(List<X509Extension> of) { _of = of; }
        public X509Extension Current => _of[_at];
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_at < _of.Count;
        public void Reset() => _at = -1;
        void IDisposable.Dispose() { }
    }

    public sealed class X509BasicConstraintsExtension : X509Extension
    {
        public X509BasicConstraintsExtension() : base("2.5.29.19", new byte[0], false) { }
        public X509BasicConstraintsExtension(AsnEncodedData encodedBasicConstraints, bool critical) : base(encodedBasicConstraints, critical) { Read(); }
        public X509BasicConstraintsExtension(bool certificateAuthority, bool hasPathLengthConstraint, int pathLengthConstraint, bool critical)
            : base("2.5.29.19", Der.Make(0x30, certificateAuthority ? Der.Make(1, new byte[] { 0xFF }) : new byte[0], hasPathLengthConstraint ? Der.Make(2, new[] { (byte)pathLengthConstraint }) : new byte[0]), critical) { Read(); }
        public static X509BasicConstraintsExtension CreateForCertificateAuthority(int? pathLengthConstraint = null) => new(true, pathLengthConstraint.HasValue, pathLengthConstraint ?? 0, true);
        public static X509BasicConstraintsExtension CreateForEndEntity(bool critical = false) => new(false, false, 0, critical);
        public bool CertificateAuthority { get; private set; }
        public bool HasPathLengthConstraint { get; private set; }
        public int PathLengthConstraint { get; private set; }
        public override void CopyFrom(AsnEncodedData asnEncodedData) { base.CopyFrom(asnEncodedData); Read(); }

        void Read()
        {
            (CertificateAuthority, HasPathLengthConstraint, PathLengthConstraint) = (false, false, 0);
            if (RawData.Length == 0) return;
            foreach (Der d in Der.Read(RawData).Parts())
            {
                if (d.Tag == 1) CertificateAuthority = d[0] != 0;
                else if (d.Tag == 2) { HasPathLengthConstraint = true; foreach (byte b in d.Content) PathLengthConstraint = PathLengthConstraint << 8 | b; }
            }
        }
    }

    public sealed class X509KeyUsageExtension : X509Extension
    {
        public X509KeyUsageExtension() : base("2.5.29.15", new byte[0], false) { }
        public X509KeyUsageExtension(AsnEncodedData encodedKeyUsage, bool critical) : base(encodedKeyUsage, critical) { }
        public X509KeyUsageExtension(X509KeyUsageFlags keyUsages, bool critical) : base("2.5.29.15", Bits(keyUsages), critical) { }

        static byte[] Bits(X509KeyUsageFlags f)
        {
            byte first = (byte)f, second = (byte)((int)f >> 8);
            byte last = second != 0 ? second : first;
            int unused = 0;
            while (last != 0 && (last & 1 << unused) == 0) unused++;
            return second != 0 ? Der.Make(3, new[] { (byte)unused, first, second }) : first != 0 ? Der.Make(3, new[] { (byte)unused, first }) : Der.Make(3, new byte[1]);
        }

        public X509KeyUsageFlags KeyUsages
        {
            get
            {
                if (RawData.Length == 0) return 0;
                byte[] bits = Der.Read(RawData).Bits;
                return (X509KeyUsageFlags)((bits.Length > 0 ? bits[0] : 0) | (bits.Length > 1 ? bits[1] << 8 : 0));
            }
        }
    }

    public sealed class X509EnhancedKeyUsageExtension : X509Extension
    {
        public X509EnhancedKeyUsageExtension() : base("2.5.29.37", new byte[0], false) { }
        public X509EnhancedKeyUsageExtension(AsnEncodedData encodedEnhancedKeyUsages, bool critical) : base(encodedEnhancedKeyUsages, critical) { }
        public X509EnhancedKeyUsageExtension(OidCollection enhancedKeyUsages, bool critical) : base("2.5.29.37", Put(enhancedKeyUsages), critical) { }

        static byte[] Put(OidCollection all)
        {
            ArgumentNullException.ThrowIfNull(all, "enhancedKeyUsages");
            var parts = new byte[all.Count][];
            for (int i = 0; i < parts.Length; i++) parts[i] = Der.MakeOid(all[i].Value);
            return Der.Make(0x30, parts);
        }

        public OidCollection EnhancedKeyUsages
        {
            get
            {
                var all = new OidCollection();
                if (RawData.Length > 0) foreach (Der d in Der.Read(RawData).Parts()) all.Add(new Oid(d.Oid));
                return all;
            }
        }
    }

    public sealed class X509SubjectKeyIdentifierExtension : X509Extension
    {
        public X509SubjectKeyIdentifierExtension() : base("2.5.29.14", new byte[0], false) { }
        public X509SubjectKeyIdentifierExtension(AsnEncodedData encodedSubjectKeyIdentifier, bool critical) : base(encodedSubjectKeyIdentifier, critical) { }
        public X509SubjectKeyIdentifierExtension(byte[] subjectKeyIdentifier, bool critical) : base("2.5.29.14", Der.Make(4, subjectKeyIdentifier), critical) { }
        public X509SubjectKeyIdentifierExtension(ReadOnlySpan<byte> subjectKeyIdentifier, bool critical) : this(subjectKeyIdentifier.ToArray(), critical) { }
        public X509SubjectKeyIdentifierExtension(string subjectKeyIdentifier, bool critical) : this(Convert.FromHexString(subjectKeyIdentifier), critical) { }
        public X509SubjectKeyIdentifierExtension(PublicKey key, bool critical) : this(key, X509SubjectKeyIdentifierHashAlgorithm.Sha1, critical) { }
        public X509SubjectKeyIdentifierExtension(PublicKey key, X509SubjectKeyIdentifierHashAlgorithm algorithm, bool critical) : this(Hash(key, algorithm), critical) { }

        static byte[] Hash(PublicKey key, X509SubjectKeyIdentifierHashAlgorithm algorithm)
        {
            byte[] value = key.EncodedKeyValue.RawData;
            switch (algorithm)
            {
                case X509SubjectKeyIdentifierHashAlgorithm.Sha1: return SHA1.HashData(value);
                case X509SubjectKeyIdentifierHashAlgorithm.CapiSha1: return SHA1.HashData(key.ExportSubjectPublicKeyInfo());
                case X509SubjectKeyIdentifierHashAlgorithm.Sha256: return SHA256.HashData(value);
                case X509SubjectKeyIdentifierHashAlgorithm.Sha384: return SHA384.HashData(value);
                case X509SubjectKeyIdentifierHashAlgorithm.Sha512: return SHA512.HashData(value);
                case X509SubjectKeyIdentifierHashAlgorithm.ShortSha1:
                    byte[] part = SHA1.HashData(value).AsSpan(12).ToArray();
                    part[0] = (byte)(part[0] & 0x0F | 0x40);
                    return part;
                default: throw new ArgumentException("Specified algorithm is not supported.", nameof(algorithm));
            }
        }

        public ReadOnlyMemory<byte> SubjectKeyIdentifierBytes => RawData.Length == 0 ? new byte[0] : Der.Read(RawData).Content;
        public string SubjectKeyIdentifier => RawData.Length == 0 ? null : Der.Hex(Der.Read(RawData).Content);
    }

    public sealed class X509AuthorityKeyIdentifierExtension : X509Extension
    {
        public X509AuthorityKeyIdentifierExtension() : base("2.5.29.35", new byte[0], false) { }
        public X509AuthorityKeyIdentifierExtension(byte[] rawData, bool critical = false) : base("2.5.29.35", rawData, critical) { }
        public X509AuthorityKeyIdentifierExtension(ReadOnlySpan<byte> rawData, bool critical = false) : base("2.5.29.35", rawData, critical) { }
        public static X509AuthorityKeyIdentifierExtension CreateFromSubjectKeyIdentifier(byte[] subjectKeyIdentifier) => new(Der.Make(0x30, Der.Make(0x80, subjectKeyIdentifier)), false);
        public static X509AuthorityKeyIdentifierExtension CreateFromSubjectKeyIdentifier(ReadOnlySpan<byte> subjectKeyIdentifier) => CreateFromSubjectKeyIdentifier(subjectKeyIdentifier.ToArray());
        public static X509AuthorityKeyIdentifierExtension CreateFromSubjectKeyIdentifier(X509SubjectKeyIdentifierExtension subjectKeyIdentifier) => CreateFromSubjectKeyIdentifier(subjectKeyIdentifier.SubjectKeyIdentifierBytes.ToArray());

        public ReadOnlyMemory<byte>? KeyIdentifier
        {
            get
            {
                if (RawData.Length > 0) foreach (Der d in Der.Read(RawData).Parts()) if (d.Tag == 0x80) return d.Content;
                return null;
            }
        }
    }

    public sealed class X509SubjectAlternativeNameExtension : X509Extension
    {
        public X509SubjectAlternativeNameExtension() : base("2.5.29.17", new byte[0], false) { }
        public X509SubjectAlternativeNameExtension(byte[] rawData, bool critical = false) : base("2.5.29.17", rawData, critical) { }
        public X509SubjectAlternativeNameExtension(ReadOnlySpan<byte> rawData, bool critical = false) : base("2.5.29.17", rawData, critical) { }
        public IEnumerable<string> EnumerateDnsNames() { foreach (Der d in Der.Read(RawData).Parts()) if (d.Tag == 0x82) yield return Encoding.Latin1.GetString(d.Content); }
        public IEnumerable<IPAddress> EnumerateIPAddresses() { foreach (Der d in Der.Read(RawData).Parts()) if (d.Tag == 0x87) yield return new IPAddress(d.Content); }
    }

    public sealed class SubjectAlternativeNameBuilder
    {
        readonly List<byte[]> _names = new();
        public void AddDnsName(string dnsName) => _names.Add(Der.Make(0x82, Encoding.ASCII.GetBytes(dnsName)));
        public void AddEmailAddress(string emailAddress) => _names.Add(Der.Make(0x81, Encoding.ASCII.GetBytes(emailAddress)));
        public void AddUri(Uri uri) => _names.Add(Der.Make(0x86, Encoding.ASCII.GetBytes(uri.AbsoluteUri)));
        public void AddIpAddress(IPAddress ipAddress) => _names.Add(Der.Make(0x87, ipAddress.GetAddressBytes()));
        public X509Extension Build(bool critical = false) => new X509SubjectAlternativeNameExtension(Der.Make(0x30, _names.ToArray()), critical);
    }
}
