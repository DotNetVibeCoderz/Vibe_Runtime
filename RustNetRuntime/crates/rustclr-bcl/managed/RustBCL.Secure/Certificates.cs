using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using RustBCL.Secure;

namespace System.Security.Cryptography.X509Certificates
{
    public sealed class X500DistinguishedName : AsnEncodedData
    {
        string _name;

        public X500DistinguishedName(byte[] encodedDistinguishedName) : base((Oid)null, encodedDistinguishedName) { }
        public X500DistinguishedName(ReadOnlySpan<byte> encodedDistinguishedName) : base((Oid)null, encodedDistinguishedName) { }
        public X500DistinguishedName(AsnEncodedData encodedDistinguishedName) : base(encodedDistinguishedName) { }
        public X500DistinguishedName(X500DistinguishedName distinguishedName) : base(distinguishedName) { }
        public X500DistinguishedName(string distinguishedName) : this(distinguishedName, X500DistinguishedNameFlags.Reversed) { }
        public X500DistinguishedName(string distinguishedName, X500DistinguishedNameFlags flag) : base((Oid)null, Encode(distinguishedName ?? throw new ArgumentNullException(nameof(distinguishedName)), flag)) { }

        public string Name => _name ??= Decode(X500DistinguishedNameFlags.Reversed);

        internal static List<(string Oid, string Text)> Parts(byte[] raw)
        {
            var all = new List<(string, string)>();
            foreach (Der set in Der.Read(raw).Parts())
                foreach (Der pair in set.Parts()) { var p = pair.Parts(); all.Add((p[0].Oid, p[1].Text)); }
            return all;
        }

        internal string First(string oid)
        {
            foreach (var (o, text) in Parts(RawData)) if (o == oid) return text;
            return null;
        }

        public string Decode(X500DistinguishedNameFlags flag)
        {
            var sets = Der.Read(RawData).Parts();
            if ((flag & X500DistinguishedNameFlags.Reversed) != 0) sets.Reverse();
            string between = (flag & X500DistinguishedNameFlags.UseNewLines) != 0 ? Environment.NewLine
                : (flag & X500DistinguishedNameFlags.UseSemicolons) != 0 ? "; " : ", ";
            var s = new StringBuilder();
            foreach (Der set in sets)
            {
                bool more = false;
                foreach (Der pair in set.Parts())
                {
                    if (s.Length > 0) s.Append(more ? (flag & X500DistinguishedNameFlags.DoNotUsePlusSign) != 0 ? " " : " + " : between);
                    more = true;
                    var p = pair.Parts();
                    string oid = p[0].Oid, text = p[1].Text;
                    s.Append(Names.Of(oid) ?? "OID." + oid).Append('=');
                    bool quote = (flag & X500DistinguishedNameFlags.DoNotUseQuotes) == 0
                        && (text.Length == 0 || text[0] == ' ' || text[^1] == ' ' || text.IndexOfAny(new[] { ',', '+', '=', '"', '\n', '<', '>', '#', ';' }) >= 0);
                    if (quote) s.Append('"').Append(text.Replace("\"", "\"\"")).Append('"');
                    else s.Append(text);
                }
            }
            return s.ToString();
        }

        public override string Format(bool multiLine) => Decode(X500DistinguishedNameFlags.Reversed | (multiLine ? X500DistinguishedNameFlags.UseNewLines : 0)) + (multiLine ? Environment.NewLine : "");

        static byte[] Encode(string name, X500DistinguishedNameFlags flag)
        {
            bool Between(char c) => (flag & X500DistinguishedNameFlags.UseNewLines) != 0 ? c is '\n' or '\r' : (flag & X500DistinguishedNameFlags.UseSemicolons) != 0 ? c == ';' : (flag & X500DistinguishedNameFlags.UseCommas) != 0 ? c == ',' : c is ',' or ';';
            var sets = new List<byte[]>();
            for (int at = 0; at < name.Length;)
            {
                while (at < name.Length && (name[at] == ' ' || Between(name[at]))) at++;
                if (at == name.Length) break;
                int eq = name.IndexOf('=', at);
                if (eq < 0) throw new CryptographicException("The string contains an invalid X500 name attribute key, oid, value or delimiter.");
                string key = name.Substring(at, eq - at).Trim();
                if (key.StartsWith("OID.", StringComparison.OrdinalIgnoreCase)) key = key.Substring(4);
                string oid = key.IndexOf('.') > 0 ? key : Names.Oid(key) ?? throw new CryptographicException("The string contains an invalid X500 name attribute key, oid, value or delimiter.");
                at = eq + 1;
                while (at < name.Length && name[at] == ' ') at++;
                var value = new StringBuilder();
                if (at < name.Length && name[at] == '"')
                {
                    for (at++; at < name.Length; at++)
                    {
                        if (name[at] != '"') { value.Append(name[at]); continue; }
                        if (at + 1 < name.Length && name[at + 1] == '"') { value.Append('"'); at++; continue; }
                        at++;
                        break;
                    }
                }
                else
                {
                    while (at < name.Length && !Between(name[at])) value.Append(name[at++]);
                    while (value.Length > 0 && value[^1] == ' ') value.Length--;
                }
                string text = value.ToString();
                int tag = oid is "1.2.840.113549.1.9.1" or "0.9.2342.19200300.100.1.25" ? 0x16 : oid is "2.5.4.6" or "2.5.4.5" || Printable(text) ? 0x13 : 0x0C;
                sets.Add(Der.Make(0x31, Der.Make(0x30, Der.MakeOid(oid), Der.Make(tag, Encoding.UTF8.GetBytes(text)))));
            }
            if ((flag & X500DistinguishedNameFlags.Reversed) != 0) sets.Reverse();
            return Der.Make(0x30, sets.ToArray());
        }

        static bool Printable(string s)
        {
            foreach (char c in s) if (!(char.IsAsciiLetterOrDigit(c) || " '()+,-./:=?".IndexOf(c) >= 0)) return false;
            return true;
        }
    }

    public sealed class PublicKey
    {
        public PublicKey(AsymmetricAlgorithm key)
        {
            ArgumentNullException.ThrowIfNull(key);
            PublicKey of = From(Der.Read(key.ExportSubjectPublicKeyInfo()));
            (Oid, EncodedParameters, EncodedKeyValue) = (of.Oid, of.EncodedParameters, of.EncodedKeyValue);
        }
        public PublicKey(Oid oid, AsnEncodedData parameters, AsnEncodedData keyValue) { Oid = oid; EncodedParameters = parameters; EncodedKeyValue = keyValue; }

        public Oid Oid { get; }
        public AsnEncodedData EncodedKeyValue { get; }
        public AsnEncodedData EncodedParameters { get; }
        public AsymmetricAlgorithm Key => (AsymmetricAlgorithm)GetRSAPublicKey() ?? GetECDsaPublicKey() ?? throw new NotSupportedException("The certificate key algorithm is not supported.");

        public byte[] ExportSubjectPublicKeyInfo() =>
            Der.Make(0x30, Der.Make(0x30, Der.MakeOid(Oid.Value), EncodedParameters.RawData), Der.Make(3, new byte[1], EncodedKeyValue.RawData));

        public static PublicKey CreateFromSubjectPublicKeyInfo(ReadOnlySpan<byte> source, out int bytesRead)
        {
            Der info = Der.Read(source.ToArray());
            bytesRead = info.End;
            return From(info);
        }

        internal static PublicKey From(Der info)
        {
            var parts = info.Parts();
            var algorithm = parts[0].Parts();
            var oid = new Oid(algorithm[0].Oid);
            return new PublicKey(oid, new AsnEncodedData(oid, algorithm.Count > 1 ? algorithm[1].Whole : new byte[0]), new AsnEncodedData(oid, parts[1].Bits));
        }

        static byte[] Number(Der d)
        {
            byte[] n = d.Content;
            return n.Length > 1 && n[0] == 0 ? n.AsSpan(1).ToArray() : n;
        }

        public RSA GetRSAPublicKey()
        {
            if (Oid.Value != "1.2.840.113549.1.1.1") return null;
            var parts = Der.Read(EncodedKeyValue.RawData).Parts();
            var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = Number(parts[0]), Exponent = Number(parts[1]) });
            return rsa;
        }

        public ECDiffieHellman GetECDiffieHellmanPublicKey()
        {
            if (Oid.Value != "1.2.840.10045.2.1") return null;
            var key = ECDiffieHellman.Create();
            key.ImportSubjectPublicKeyInfo(ExportSubjectPublicKeyInfo(), out _);
            return key;
        }

        public ECDsa GetECDsaPublicKey()
        {
            if (Oid.Value != "1.2.840.10045.2.1") return null;
            string curve = Der.Read(EncodedParameters.RawData).Oid;
            byte[] q = EncodedKeyValue.RawData;
            int n = (q.Length - 1) / 2;
            var ec = ECDsa.Create();
            ec.ImportParameters(new ECParameters
            {
                Curve = curve switch
                {
                    "1.2.840.10045.3.1.7" => ECCurve.NamedCurves.nistP256,
                    "1.3.132.0.34" => ECCurve.NamedCurves.nistP384,
                    "1.3.132.0.35" => ECCurve.NamedCurves.nistP521,
                    _ => throw new PlatformNotSupportedException("The curve " + curve + " is not supported."),
                },
                Q = new ECPoint { X = q.AsSpan(1, n).ToArray(), Y = q.AsSpan(1 + n, n).ToArray() },
            });
            return ec;
        }
    }

    public class X509Certificate : IDisposable
    {
        internal byte[] _raw;
        internal Parsed _parsed;
        /// <summary>The private key that goes with it, as PKCS #8, where it is known.</summary>
        internal byte[] _pkcs8;

        /// <summary>What the encoding says, read once.</summary>
        internal sealed class Parsed
        {
            public int Version;
            public byte[] Serial, SignatureParameters;
            public string SignatureOid;
            public X500DistinguishedName Issuer, Subject;
            public DateTime From, To;
            public PublicKey Key;
            public X509ExtensionCollection Extensions = new();

            public Parsed(byte[] raw)
            {
                var whole = Der.Read(raw).Parts();
                var p = whole[0].Parts();
                int at = 0;
                Version = p[0].Tag == 0xA0 ? p[at++].Inside()[0] + 1 : 1;
                Serial = p[at++].Content;
                SignatureOid = p[at++].Parts()[0].Oid;
                Issuer = new X500DistinguishedName(p[at++].Whole);
                var valid = p[at++].Parts();
                (From, To) = (valid[0].Time, valid[1].Time);
                Subject = new X500DistinguishedName(p[at++].Whole);
                Key = PublicKey.From(p[at++]);
                for (; at < p.Count; at++)
                {
                    if (p[at].Tag != 0xA3) continue;
                    foreach (Der e in p[at].Inside().Parts())
                    {
                        var x = e.Parts();
                        bool critical = x.Count > 2 && x[1][0] != 0;
                        Extensions.Add(X509Extension.Make(new Oid(x[0].Oid), x[^1].Content, critical));
                    }
                }
            }
        }

        public X509Certificate() { }
        public X509Certificate(byte[] data) { if (data == null || data.Length == 0) throw new ArgumentException("Array may not be empty or null.", nameof(data)); Take(data, null); }
        public X509Certificate(byte[] rawData, string password) { if (rawData == null || rawData.Length == 0) throw new ArgumentException("Array may not be empty or null.", nameof(rawData)); Take(rawData, password); }
        public X509Certificate(byte[] rawData, string password, X509KeyStorageFlags keyStorageFlags) : this(rawData, password) { }
        public X509Certificate(string fileName) : this(File.ReadAllBytes(fileName)) { }
        public X509Certificate(string fileName, string password) : this(File.ReadAllBytes(fileName), password) { }
        public X509Certificate(string fileName, string password, X509KeyStorageFlags keyStorageFlags) : this(File.ReadAllBytes(fileName), password) { }
        public X509Certificate(X509Certificate cert) { ArgumentNullException.ThrowIfNull(cert); (_raw, _parsed, _pkcs8) = (cert._raw, cert._parsed, cert._pkcs8); }

        void Take(byte[] data, string password)
        {
            if (data[0] == '-' || data[0] != 0x30 && Pem.Find(Encoding.Latin1.GetString(data), "CERTIFICATE") != null) data = Pem.Find(Encoding.Latin1.GetString(data), "CERTIFICATE") ?? throw new CryptographicException("Cannot find the requested object.");
            if (Pfx.Is(data))
            {
                X509Certificate2 one = X509CertificateLoader.One(Pfx.Read(data, password));
                (_raw, _parsed, _pkcs8) = (one._raw, one._parsed, one._pkcs8);
                return;
            }
            Der whole = Der.Read(data);
            _raw = data.AsSpan(0, whole.End).ToArray();
            _parsed = new Parsed(_raw);
        }

        internal Parsed It => _parsed ?? throw new CryptographicException("m_safeCertContext is an invalid handle.");

        public static X509Certificate CreateFromCertFile(string filename) => new X509Certificate(filename);
        public IntPtr Handle => IntPtr.Zero;
        public string Subject => It.Subject.Name;
        public string Issuer => It.Issuer.Name;
        public ReadOnlyMemory<byte> SerialNumberBytes => It.Serial;
        public virtual void Reset() { (_raw, _parsed, _pkcs8) = (null, null, null); }
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { if (disposing) Reset(); }

        public virtual byte[] Export(X509ContentType contentType) => Export(contentType, (string)null);
        public virtual byte[] Export(X509ContentType contentType, string password) => contentType switch
        {
            X509ContentType.Cert => GetRawCertData(),
            X509ContentType.Pkcs12 => ExportPkcs12(Pfx.Usual, password),
            _ => throw new CryptographicException("Invalid content type."),
        };
        public byte[] ExportPkcs12(PbeParameters exportParameters, string password)
        {
            ArgumentNullException.ThrowIfNull(exportParameters);
            _ = It;
            return Pfx.Write(new[] { this }, password, exportParameters);
        }
        public byte[] ExportPkcs12(Pkcs12ExportPbeParameters exportParameters, string password) =>
            ExportPkcs12(exportParameters == Pkcs12ExportPbeParameters.Pbes2Aes256Sha256 ? new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 2000) : Pfx.Usual, password);
        public virtual byte[] GetRawCertData() => (byte[])(_raw ?? throw new CryptographicException("m_safeCertContext is an invalid handle.")).Clone();
        public virtual string GetRawCertDataString() => Der.Hex(GetRawCertData());
        public virtual byte[] GetCertHash() => SHA1.HashData(_raw);
        public virtual byte[] GetCertHash(HashAlgorithmName hashAlgorithm)
        {
            using var hash = IncrementalHash.CreateHash(hashAlgorithm);
            hash.AppendData(_raw);
            return hash.GetHashAndReset();
        }
        public virtual bool TryGetCertHash(HashAlgorithmName hashAlgorithm, Span<byte> destination, out int bytesWritten)
        {
            byte[] hash = GetCertHash(hashAlgorithm);
            bool fits = hash.AsSpan().TryCopyTo(destination);
            bytesWritten = fits ? hash.Length : 0;
            return fits;
        }
        public virtual string GetCertHashString() => Der.Hex(GetCertHash());
        public virtual string GetCertHashString(HashAlgorithmName hashAlgorithm) => Der.Hex(GetCertHash(hashAlgorithm));
        public virtual string GetEffectiveDateString() => It.From.ToLocalTime().ToString();
        public virtual string GetExpirationDateString() => It.To.ToLocalTime().ToString();
        public virtual string GetFormat() => "X509";
        public virtual string GetKeyAlgorithm() => It.Key.Oid.Value;
        public virtual byte[] GetKeyAlgorithmParameters() => It.Key.EncodedParameters.RawData;
        public virtual string GetKeyAlgorithmParametersString() => Der.Hex(GetKeyAlgorithmParameters());
        public virtual byte[] GetPublicKey() => It.Key.EncodedKeyValue.RawData;
        public virtual string GetPublicKeyString() => Der.Hex(GetPublicKey());
        public virtual byte[] GetSerialNumber() { var s = (byte[])It.Serial.Clone(); Array.Reverse(s); return s; }
        public virtual string GetSerialNumberString() => Der.Hex(It.Serial);
        public virtual string GetName() => Subject;
        public virtual string GetIssuerName() => Issuer;

        public override bool Equals(object obj) => obj is X509Certificate other && Equals(other);
        public virtual bool Equals(X509Certificate other)
        {
            if (other == null) return false;
            if (_parsed == null || other._parsed == null) return _parsed == other._parsed;
            return Issuer == other.Issuer && It.Serial.AsSpan().SequenceEqual(other.It.Serial);
        }
        public override int GetHashCode()
        {
            if (_parsed == null) return 0;
            byte[] hash = GetCertHash();
            return hash[0] << 24 | hash[1] << 16 | hash[2] << 8 | hash[3];
        }

        public override string ToString() => ToString(false);
        public virtual string ToString(bool fVerbose)
        {
            if (!fVerbose || _parsed == null) return GetType().ToString();
            string n = Environment.NewLine;
            return "[Subject]" + n + "  " + Subject + n + n + "[Issuer]" + n + "  " + Issuer + n + n + "[Serial Number]" + n + "  " + GetSerialNumberString() + n + n
                + "[Not Before]" + n + "  " + It.From.ToLocalTime() + n + n + "[Not After]" + n + "  " + It.To.ToLocalTime() + n + n + "[Thumbprint]" + n + "  " + GetCertHashString() + n;
        }
    }

    public class X509Certificate2 : X509Certificate
    {
        public X509Certificate2() { }
        public X509Certificate2(byte[] rawData) : base(rawData) { }
        public X509Certificate2(byte[] rawData, string password) : base(rawData, password) { }
        public X509Certificate2(byte[] rawData, string password, X509KeyStorageFlags keyStorageFlags) : base(rawData, password) { }
        public X509Certificate2(ReadOnlySpan<byte> rawData) : base(rawData.ToArray()) { }
        public X509Certificate2(ReadOnlySpan<byte> rawData, ReadOnlySpan<char> password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet) : base(rawData.ToArray(), password.ToString()) { }
        public X509Certificate2(string fileName) : base(fileName) { }
        public X509Certificate2(string fileName, string password) : base(fileName, password) { }
        public X509Certificate2(string fileName, string password, X509KeyStorageFlags keyStorageFlags) : base(fileName, password) { }
        public X509Certificate2(X509Certificate certificate) : base(certificate) { FriendlyName = (certificate as X509Certificate2)?.FriendlyName ?? ""; }

        /// <summary>Its private key, opened anew each time: whoever asks disposes of it.</summary>
        internal AsymmetricAlgorithm OwnKey() => _pkcs8 == null ? null : Pfx.Open(PublicKey.Oid.Value, _pkcs8);

        internal X509Certificate2 With(AsymmetricAlgorithm key)
        {
            ArgumentNullException.ThrowIfNull(key, "privateKey");
            if (HasPrivateKey) throw new InvalidOperationException("The certificate already has an associated private key.");
            byte[] pkcs8 = key.ExportPkcs8PrivateKey();
            if (!Pfx.Fits(this, pkcs8)) throw new ArgumentException("The provided key does not match the public key for this certificate.", "privateKey");
            return new X509Certificate2(this) { _pkcs8 = pkcs8 };
        }

        public bool Archived { get; set; }
        public string FriendlyName { get; set; } = "";
        public X509ExtensionCollection Extensions => It.Extensions;
        public bool HasPrivateKey => _pkcs8 != null;
        public AsymmetricAlgorithm PrivateKey { get => OwnKey(); set => _pkcs8 = value?.ExportPkcs8PrivateKey(); }
        public X500DistinguishedName IssuerName => It.Issuer;
        public X500DistinguishedName SubjectName => It.Subject;
        public DateTime NotAfter => It.To.ToLocalTime();
        public DateTime NotBefore => It.From.ToLocalTime();
        public PublicKey PublicKey => It.Key;
        public byte[] RawData => GetRawCertData();
        public ReadOnlyMemory<byte> RawDataMemory => _raw;
        public string SerialNumber => GetSerialNumberString();
        public Oid SignatureAlgorithm => new Oid(It.SignatureOid);
        public string Thumbprint => GetCertHashString();
        public int Version => It.Version;
        public override string ToString() => base.ToString(true);
        public override string ToString(bool verbose) => base.ToString(verbose);

        public static X509ContentType GetCertContentType(byte[] rawData)
        {
            if (rawData == null || rawData.Length == 0) throw new ArgumentException("Array may not be empty or null.", nameof(rawData));
            if (Pem.Find(Encoding.Latin1.GetString(rawData), "CERTIFICATE") != null) return X509ContentType.Cert;
            var p = Der.Read(rawData).Parts();
            return p.Count == 0 ? X509ContentType.Unknown : p[0].Tag == 2 ? X509ContentType.Pkcs12 : p[0].Tag == 6 ? X509ContentType.Pkcs7 : X509ContentType.Cert;
        }
        public static X509ContentType GetCertContentType(ReadOnlySpan<byte> rawData) => GetCertContentType(rawData.ToArray());
        public static X509ContentType GetCertContentType(string fileName) => GetCertContentType(File.ReadAllBytes(fileName));

        internal IEnumerable<string> Alternatives(int tag)
        {
            foreach (var e in Extensions)
                if (e.Oid.Value == "2.5.29.17")
                    foreach (Der d in Der.Read(e.RawData).Parts())
                        if ((d.Tag & 0x1F) == tag) yield return tag == 7 ? new IPAddress(d.Content).ToString() : Encoding.Latin1.GetString(d.Content);
        }

        static string First(IEnumerable<string> all) { foreach (string s in all) return s; return null; }

        public string GetNameInfo(X509NameType nameType, bool forIssuer)
        {
            X500DistinguishedName of = forIssuer ? IssuerName : SubjectName;
            switch (nameType)
            {
                case X509NameType.SimpleName:
                    foreach (string oid in new[] { "2.5.4.3", "2.5.4.11", "2.5.4.10", "1.2.840.113549.1.9.1" }) if (of.First(oid) is { } found) return found;
                    var all = X500DistinguishedName.Parts(of.RawData);
                    return all.Count > 0 ? all[^1].Text : "";
                case X509NameType.EmailName: return (forIssuer ? null : First(Alternatives(1))) ?? of.First("1.2.840.113549.1.9.1") ?? "";
                case X509NameType.DnsName:
                case X509NameType.DnsFromAlternativeName: return (forIssuer ? null : First(Alternatives(2))) ?? of.First("2.5.4.3") ?? "";
                case X509NameType.UrlName: return (forIssuer ? null : First(Alternatives(6))) ?? "";
                default: return "";
            }
        }

        public bool MatchesHostname(string hostname, bool allowWildcards = true, bool allowCommonName = true)
        {
            ArgumentNullException.ThrowIfNull(hostname);
            hostname = hostname.TrimEnd('.');
            bool address = IPAddress.TryParse(hostname, out var ip), any = false;
            foreach (string name in Alternatives(address ? 7 : 2))
            {
                any = true;
                if (address ? IPAddress.Parse(name).Equals(ip) : Same(name, hostname, allowWildcards)) return true;
            }
            return !any && !address && allowCommonName && SubjectName.First("2.5.4.3") is { } cn && Same(cn, hostname, allowWildcards);
        }

        static bool Same(string pattern, string host, bool wild)
        {
            if (string.Equals(pattern, host, StringComparison.OrdinalIgnoreCase)) return true;
            int dot = host.IndexOf('.');
            return wild && pattern.StartsWith("*.") && dot > 0 && string.Equals(pattern.Substring(1), host.Substring(dot), StringComparison.OrdinalIgnoreCase);
        }

        public bool Verify() { using var chain = new X509Chain(); return chain.Build(this); }

        public static X509Certificate2 CreateFromPem(ReadOnlySpan<char> certPem) =>
            new X509Certificate2(Pem.Find(certPem.ToString(), "CERTIFICATE") ?? throw new CryptographicException("The certificate contents do not contain a PEM with a CERTIFICATE label, or the content is malformed."));
        const string NoKey = "The key contents do not contain a PEM, the content is malformed, or the key does not match the certificate.";
        static X509Certificate2 Keyed(ReadOnlySpan<char> certPem, string keyPem, string password)
        {
            using X509Certificate2 c = CreateFromPem(certPem);
            using AsymmetricAlgorithm key = c.PublicKey.Oid.Value switch { "1.2.840.113549.1.1.1" => RSA.Create(), "1.2.840.10045.2.1" => ECDsa.Create(), _ => throw new CryptographicException("The algorithm '" + c.PublicKey.Oid.Value + "' is not supported.") };
            try { if (password == null) key.ImportFromPem(keyPem); else key.ImportFromEncryptedPem(keyPem, password); }
            catch (ArgumentException e) { throw new CryptographicException(NoKey, e); }
            try { return c.With(key); }
            catch (ArgumentException e) { throw new CryptographicException(NoKey, e); }
        }
        public static X509Certificate2 CreateFromPem(ReadOnlySpan<char> certPem, ReadOnlySpan<char> keyPem) => Keyed(certPem, keyPem.ToString(), null);
        public static X509Certificate2 CreateFromEncryptedPem(ReadOnlySpan<char> certPem, ReadOnlySpan<char> keyPem, ReadOnlySpan<char> password) => Keyed(certPem, keyPem.ToString(), password.ToString());
        public static X509Certificate2 CreateFromPemFile(string certPemFilePath, string keyPemFilePath = null)
        {
            string certificate = File.ReadAllText(certPemFilePath ?? throw new ArgumentNullException(nameof(certPemFilePath)));
            return Keyed(certificate, keyPemFilePath == null ? certificate : File.ReadAllText(keyPemFilePath), null);
        }
        public static X509Certificate2 CreateFromEncryptedPemFile(string certPemFilePath, ReadOnlySpan<char> password, string keyPemFilePath = null)
        {
            string certificate = File.ReadAllText(certPemFilePath ?? throw new ArgumentNullException(nameof(certPemFilePath)));
            return Keyed(certificate, keyPemFilePath == null ? certificate : File.ReadAllText(keyPemFilePath), password.ToString());
        }
        public ECDiffieHellman GetECDiffieHellmanPublicKey() => PublicKey.GetECDiffieHellmanPublicKey();
        public ECDiffieHellman GetECDiffieHellmanPrivateKey()
        {
            if (_pkcs8 == null || PublicKey.Oid.Value != "1.2.840.10045.2.1") return null;
            var key = ECDiffieHellman.Create();
            key.ImportPkcs8PrivateKey(_pkcs8, out _);
            return key;
        }
        public X509Certificate2 CopyWithPrivateKey(ECDiffieHellman privateKey) => With(privateKey);

        public string ExportCertificatePem() => Pem.Write("CERTIFICATE", _raw);
        public bool TryExportCertificatePem(Span<char> destination, out int charsWritten)
        {
            string pem = ExportCertificatePem();
            bool fits = pem.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? pem.Length : 0;
            return fits;
        }
    }

    public class X509CertificateCollection : CollectionBase
    {
        public X509CertificateCollection() { }
        public X509CertificateCollection(X509Certificate[] value) { AddRange(value); }
        public X509CertificateCollection(X509CertificateCollection value) { AddRange(value); }
        public X509Certificate this[int index] { get => (X509Certificate)List[index]; set => List[index] = value; }
        public int Add(X509Certificate value) => List.Add(value);
        public void AddRange(X509Certificate[] value) { ArgumentNullException.ThrowIfNull(value); foreach (var c in value) Add(c); }
        public void AddRange(X509CertificateCollection value) { ArgumentNullException.ThrowIfNull(value); for (int i = 0; i < value.Count; i++) Add(value[i]); }
        public bool Contains(X509Certificate value) => IndexOf(value) >= 0;
        public int IndexOf(X509Certificate value) { for (int i = 0; i < Count; i++) if (this[i].Equals(value)) return i; return -1; }
        public void Insert(int index, X509Certificate value) => List.Insert(index, value);
        public void Remove(X509Certificate value) { int at = IndexOf(value); if (at < 0) throw new ArgumentException("Cannot remove the specified item because it was not found in the specified Collection."); RemoveAt(at); }
        public void CopyTo(X509Certificate[] array, int index) => List.CopyTo(array, index);
        public new X509CertificateEnumerator GetEnumerator() => new X509CertificateEnumerator(this);
        protected override void OnValidate(object value) { if (value is not X509Certificate) throw new ArgumentException("Argument must be of type X509Certificate.", nameof(value)); }

        public class X509CertificateEnumerator : IEnumerator
        {
            readonly IEnumerator _of;
            public X509CertificateEnumerator(X509CertificateCollection mappings) { _of = ((IEnumerable)mappings.InnerList).GetEnumerator(); }
            public X509Certificate Current => (X509Certificate)_of.Current;
            object IEnumerator.Current => _of.Current;
            public bool MoveNext() => _of.MoveNext();
            public void Reset() => _of.Reset();
        }
    }

    public class X509Certificate2Collection : X509CertificateCollection, IEnumerable<X509Certificate2>
    {
        public X509Certificate2Collection() { }
        public X509Certificate2Collection(X509Certificate2 certificate) { Add(certificate); }
        public X509Certificate2Collection(X509Certificate2[] certificates) { AddRange(certificates); }
        public X509Certificate2Collection(X509Certificate2Collection certificates) { AddRange(certificates); }
        public new X509Certificate2 this[int index] { get => (X509Certificate2)List[index]; set => List[index] = value; }
        public int Add(X509Certificate2 certificate) => List.Add(certificate ?? throw new ArgumentNullException(nameof(certificate)));
        public void AddRange(X509Certificate2[] certificates) { ArgumentNullException.ThrowIfNull(certificates); foreach (var c in certificates) Add(c); }
        public void AddRange(X509Certificate2Collection certificates) { ArgumentNullException.ThrowIfNull(certificates); for (int i = 0; i < certificates.Count; i++) Add(certificates[i]); }
        public bool Contains(X509Certificate2 certificate) => base.Contains(certificate);
        public void Insert(int index, X509Certificate2 certificate) => List.Insert(index, certificate);
        public void Remove(X509Certificate2 certificate) { int at = IndexOf(certificate); if (at >= 0) RemoveAt(at); }
        public void RemoveRange(X509Certificate2[] certificates) { foreach (var c in certificates) Remove(c); }
        public void RemoveRange(X509Certificate2Collection certificates) { for (int i = 0; i < certificates.Count; i++) Remove(certificates[i]); }
        public new X509Certificate2Enumerator GetEnumerator() => new X509Certificate2Enumerator(this);
        IEnumerator<X509Certificate2> IEnumerable<X509Certificate2>.GetEnumerator() => GetEnumerator();
        public void Import(byte[] rawData) => Import(rawData, null);
        public void Import(byte[] rawData, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet)
        {
            ArgumentNullException.ThrowIfNull(rawData);
            if (Pfx.Is(rawData)) AddRange(Pfx.Read(rawData, password).ToArray());
            else Add(new X509Certificate2(rawData));
        }
        public void Import(ReadOnlySpan<byte> rawData) => Import(rawData.ToArray(), null);
        public void Import(ReadOnlySpan<byte> rawData, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet) => Import(rawData.ToArray(), password);
        public void Import(string fileName) => Import(File.ReadAllBytes(fileName), null);
        public void Import(string fileName, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet) => Import(File.ReadAllBytes(fileName), password);
        public byte[] Export(X509ContentType contentType) => Export(contentType, null);
        public byte[] Export(X509ContentType contentType, string password)
        {
            if (contentType == X509ContentType.Cert) return Count == 0 ? null : this[Count - 1].RawData;
            if (contentType != X509ContentType.Pkcs12) throw new CryptographicException("Invalid content type.");
            var all = new List<X509Certificate>();
            foreach (var c in this) all.Add(c);
            return Pfx.Write(all, password, Pfx.Usual);
        }
        public void ImportFromPem(ReadOnlySpan<char> certPem) { foreach (byte[] c in Pem.All(certPem.ToString(), "CERTIFICATE")) Add(new X509Certificate2(c)); }
        public void ImportFromPemFile(string certPemFilePath) => ImportFromPem(File.ReadAllText(certPemFilePath));

        public string ExportCertificatePems()
        {
            var s = new StringBuilder();
            foreach (var c in this) s.Append(s.Length > 0 ? "\n" : "").Append(c.ExportCertificatePem());
            return s.ToString();
        }

        public X509Certificate2Collection Find(X509FindType findType, object findValue, bool validOnly)
        {
            ArgumentNullException.ThrowIfNull(findValue);
            var found = new X509Certificate2Collection();
            string text = findValue as string;
            bool Has(string s) => s.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            bool Is(string s) => string.Equals(s, text, StringComparison.OrdinalIgnoreCase);
            foreach (var c in this)
            {
                bool match = findType switch
                {
                    X509FindType.FindByThumbprint => Is(c.Thumbprint),
                    X509FindType.FindBySubjectName => X500DistinguishedName.Parts(c.SubjectName.RawData).Exists(p => Has(p.Text)),
                    X509FindType.FindByIssuerName => X500DistinguishedName.Parts(c.IssuerName.RawData).Exists(p => Has(p.Text)),
                    X509FindType.FindBySubjectDistinguishedName => Is(c.Subject),
                    X509FindType.FindByIssuerDistinguishedName => Is(c.Issuer),
                    X509FindType.FindBySerialNumber => Is(c.SerialNumber),
                    X509FindType.FindByTimeValid => findValue is DateTime at && c.NotBefore <= at && at <= c.NotAfter,
                    X509FindType.FindByTimeNotYetValid => findValue is DateTime at && at < c.NotBefore,
                    X509FindType.FindByTimeExpired => findValue is DateTime at && at > c.NotAfter,
                    X509FindType.FindByExtension => c.Extensions[text] != null,
                    X509FindType.FindByApplicationPolicy => c.Extensions["2.5.29.37"] is not X509EnhancedKeyUsageExtension use || use.EnhancedKeyUsages[text] != null,
                    X509FindType.FindByKeyUsage => c.Extensions["2.5.29.15"] is not X509KeyUsageExtension use || findValue is X509KeyUsageFlags f && (use.KeyUsages & f) == f,
                    X509FindType.FindBySubjectKeyIdentifier => (c.Extensions["2.5.29.14"] as X509SubjectKeyIdentifierExtension)?.SubjectKeyIdentifier is { } id && Is(id),
                    _ => throw new CryptographicException("Invalid find type."),
                };
                if (match && (!validOnly || c.Verify())) found.Add(c);
            }
            return found;
        }

        public X509Certificate2Collection FindByThumbprint(HashAlgorithmName hashAlgorithm, string thumbprintHex)
        {
            var found = new X509Certificate2Collection();
            foreach (var c in this) if (string.Equals(c.GetCertHashString(hashAlgorithm), thumbprintHex, StringComparison.OrdinalIgnoreCase)) found.Add(c);
            return found;
        }
    }

    public sealed class X509Certificate2Enumerator : IEnumerator, IEnumerator<X509Certificate2>
    {
        readonly X509Certificate2Collection _of;
        int _at = -1;
        internal X509Certificate2Enumerator(X509Certificate2Collection of) { _of = of; }
        public X509Certificate2 Current => _of[_at];
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_at < _of.Count;
        public void Reset() => _at = -1;
        void IDisposable.Dispose() { }
    }
}
