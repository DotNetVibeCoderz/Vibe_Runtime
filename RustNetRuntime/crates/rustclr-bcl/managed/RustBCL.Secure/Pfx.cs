using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using RustBCL.Secure;

namespace RustBCL.Secure
{
    /// <summary>PKCS #12 files (`.pfx`, `.p12`): certificates and their keys under a password (RFC 7292).</summary>
    static class Pfx
    {
        const string Data = "1.2.840.113549.1.7.1", Encrypted = "1.2.840.113549.1.7.6", Bag = "1.2.840.113549.1.12.10.1.",
            CertificateOid = "1.2.840.113549.1.9.22.1", FriendlyName = "1.2.840.113549.1.9.20", LocalKey = "1.2.840.113549.1.9.21";

        internal static bool Is(byte[] data)
        {
            if (data.Length < 8 || data[0] != 0x30) return false;
            try { return Der.Read(data).Parts() is { Count: >= 2 } p && p[0].Tag == 2 && p[1].Tag == 0x30; }
            catch (CryptographicException) { return false; }
        }

        static Exception Wrong() => new CryptographicException("The certificate data cannot be read with the provided password, the password may be incorrect.");
        static Exception Bad() => new CryptographicException("Cannot find the requested object.");

        static (string Hash, int Number) Digest(string oid) => oid switch
        {
            "1.3.14.3.2.26" => ("SHA1", 1), "2.16.840.1.101.3.4.2.1" => ("SHA256", 2), "2.16.840.1.101.3.4.2.2" => ("SHA384", 3), "2.16.840.1.101.3.4.2.3" => ("SHA512", 4),
            _ => throw new CryptographicException("The hash algorithm '" + oid + "' of the file is not supported."),
        };

        static int Int(Der d) { int n = 0; foreach (byte b in d.Content) n = n << 8 | b; return n; }

        struct Found { public byte[] Id; public string Name; public byte[] Value; }

        internal static List<X509Certificate2> Read(byte[] file, string password, Pkcs12LoaderLimits limits = null)
        {
            var whole = Der.Read(file).Parts();
            var outer = whole[1].Parts();
            if (outer[0].Oid != Data) throw Bad();
            byte[] safe = outer[1].Inside().Content;
            if (whole.Count > 2)
            {
                var mac = whole[2].Parts();
                var digest = mac[0].Parts();
                int number = Digest(digest[0].Parts()[0].Oid).Number, turns = mac.Count > 2 ? Int(mac[2]) : 1;
                if (limits?.MacIterationLimit is { } most && turns > most) throw new Pkcs12LoadLimitExceededException(nameof(Pkcs12LoaderLimits.MacIterationLimit));
                byte[] said = digest[1].Content, salt = mac[1].Content;
                // No password and an empty one are two things to PKCS #12, and one to most programs.
                if (!Vouch.Same(TlsPal.Mac(number, password, salt, turns, safe), said))
                {
                    if (!string.IsNullOrEmpty(password)) throw Wrong();
                    password = password == null ? "" : null;
                    if (!Vouch.Same(TlsPal.Mac(number, password, salt, turns, safe), said)) throw Wrong();
                }
            }

            List<Found> keys = new(), certificates = new();
            foreach (Der part in Der.Read(safe).Parts())
            {
                var info = part.Parts();
                byte[] bags;
                if (info[0].Oid == Data) bags = info[1].Inside().Content;
                else if (info[0].Oid == Encrypted)
                {
                    if (limits is { IgnoreEncryptedAuthSafes: true }) continue;
                    var content = info[1].Inside().Parts()[1].Parts();
                    bags = TlsPal.Pbe(content[1].Whole, password, content[2].Content, false) ?? throw Wrong();
                }
                else continue;
                foreach (Der bag in Der.Read(bags).Parts()) Take(bag, password, keys, certificates, limits);
            }

            if (limits?.MaxKeys is { } k && keys.Count > k) throw new Pkcs12LoadLimitExceededException(nameof(Pkcs12LoaderLimits.MaxKeys));
            if (limits?.MaxCertificates is { } m && certificates.Count > m) throw new Pkcs12LoadLimitExceededException(nameof(Pkcs12LoaderLimits.MaxCertificates));
            var all = new List<X509Certificate2>();
            foreach (Found c in certificates)
            {
                var made = new X509Certificate2(c.Value) { FriendlyName = c.Name ?? "" };
                foreach (Found key in keys)
                {
                    if (key.Id != null && c.Id != null && !Vouch.Same(key.Id, c.Id)) continue;
                    if (!Fits(made, key.Value)) continue;
                    made._pkcs8 = key.Value;
                    break;
                }
                all.Add(made);
            }
            return all;
        }

        /// <summary>Is that private key the one of the certificate?</summary>
        internal static bool Fits(X509Certificate2 c, byte[] pkcs8)
        {
            try
            {
                using AsymmetricAlgorithm key = Open(c.PublicKey.Oid.Value, pkcs8);
                return key != null && Vouch.Same(PublicKey.CreateFromSubjectPublicKeyInfo(key.ExportSubjectPublicKeyInfo(), out _).EncodedKeyValue.RawData, c.PublicKey.EncodedKeyValue.RawData);
            }
            catch (CryptographicException) { return false; }
        }

        internal static AsymmetricAlgorithm Open(string algorithm, byte[] pkcs8)
        {
            AsymmetricAlgorithm key = algorithm switch { "1.2.840.113549.1.1.1" => RSA.Create(), "1.2.840.10045.2.1" => ECDsa.Create(), _ => null };
            key?.ImportPkcs8PrivateKey(pkcs8, out _);
            return key;
        }

        static void Take(Der bag, string password, List<Found> keys, List<Found> certificates, Pkcs12LoaderLimits limits)
        {
            var p = bag.Parts();
            string oid = p[0].Oid;
            if (!oid.StartsWith(Bag, StringComparison.Ordinal)) return;
            Der value = p[1].Inside();
            var found = new Found();
            if (p.Count > 2)
                foreach (Der a in p[2].Parts())
                {
                    var one = a.Parts();
                    if (one[0].Oid == LocalKey) found.Id = one[1].Inside().Content;
                    if (one[0].Oid == FriendlyName) found.Name = one[1].Inside().Text;
                }
            switch (oid.Substring(Bag.Length))
            {
                case "1":
                    if (limits is { IgnorePrivateKeys: true }) break;
                    found.Value = value.Whole;
                    keys.Add(found);
                    break;
                case "2":
                    if (limits is { IgnorePrivateKeys: true }) break;
                    var sealedKey = value.Parts();
                    found.Value = TlsPal.Pbe(sealedKey[0].Whole, password, sealedKey[1].Content, false) ?? throw Wrong();
                    keys.Add(found);
                    break;
                case "3":
                    var c = value.Parts();
                    if (c[0].Oid != CertificateOid) break;
                    found.Value = c[1].Inside().Content;
                    certificates.Add(found);
                    break;
                case "6":
                    foreach (Der inside in value.Parts()) Take(inside, password, keys, certificates, limits);
                    break;
            }
        }

        // ---- writing

        static byte[] Number(int n)
        {
            var b = new List<byte>();
            do { b.Insert(0, (byte)n); n >>= 8; } while (n > 0);
            if (b[0] >= 0x80) b.Insert(0, 0);
            return Der.Make(2, b.ToArray());
        }

        static readonly byte[] Null = { 5, 0 };
        internal static string HashOid(string name) => name switch
        {
            "SHA1" => "1.3.14.3.2.26", "SHA256" => "2.16.840.1.101.3.4.2.1", "SHA384" => "2.16.840.1.101.3.4.2.2", "SHA512" => "2.16.840.1.101.3.4.2.3",
            _ => throw new CryptographicException("'" + name + "' is not a known hash algorithm."),
        };

        static byte[] Way(PbeParameters p)
        {
            byte[] salt = Der.Make(4, RandomNumberGenerator.GetBytes(p.EncryptionAlgorithm == PbeEncryptionAlgorithm.TripleDes3KeyPkcs12 ? 8 : 16)), turns = Number(p.IterationCount);
            if (p.EncryptionAlgorithm == PbeEncryptionAlgorithm.TripleDes3KeyPkcs12) return Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.12.1.3"), Der.Make(0x30, salt, turns));
            string cipher = p.EncryptionAlgorithm switch
            {
                PbeEncryptionAlgorithm.Aes128Cbc => "2.16.840.1.101.3.4.1.2", PbeEncryptionAlgorithm.Aes192Cbc => "2.16.840.1.101.3.4.1.22", PbeEncryptionAlgorithm.Aes256Cbc => "2.16.840.1.101.3.4.1.42",
                _ => throw new CryptographicException("The algorithm '" + p.EncryptionAlgorithm + "' is not supported."),
            };
            string prf = p.HashAlgorithm.Name switch { "SHA1" => "1.2.840.113549.2.7", "SHA256" => "1.2.840.113549.2.9", "SHA384" => "1.2.840.113549.2.10", "SHA512" => "1.2.840.113549.2.11", _ => throw new CryptographicException("'" + p.HashAlgorithm.Name + "' is not a known hash algorithm.") };
            return Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.5.13"), Der.Make(0x30,
                Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.5.12"), Der.Make(0x30, salt, turns, Der.Make(0x30, Der.MakeOid(prf), Null))),
                Der.Make(0x30, Der.MakeOid(cipher), Der.Make(4, RandomNumberGenerator.GetBytes(16)))));
        }

        static byte[] Attributes(int id, string name)
        {
            var all = new List<byte[]>();
            if (id > 0) all.Add(Der.Make(0x30, Der.MakeOid(LocalKey), Der.Make(0x31, Der.Make(4, new byte[] { (byte)id, 0, 0, 0 }))));
            if (!string.IsNullOrEmpty(name)) all.Add(Der.Make(0x30, Der.MakeOid(FriendlyName), Der.Make(0x31, Der.Make(0x1E, Encoding.BigEndianUnicode.GetBytes(name)))));
            return all.Count == 0 ? new byte[0] : Der.Make(0x31, all.ToArray());
        }

        internal static readonly PbeParameters Usual = new(PbeEncryptionAlgorithm.TripleDes3KeyPkcs12, HashAlgorithmName.SHA1, 2000);

        internal static byte[] Write(IEnumerable<X509Certificate> of, string password, PbeParameters way)
        {
            List<byte[]> keys = new(), certificates = new();
            int id = 0;
            foreach (X509Certificate c in of)
            {
                string name = (c as X509Certificate2)?.FriendlyName;
                int mine = 0;
                if (c._pkcs8 != null)
                {
                    mine = ++id;
                    byte[] a = Way(way), body = TlsPal.Pbe(a, password, c._pkcs8, true) ?? throw new CryptographicException("The key could not be encrypted.");
                    keys.Add(Der.Make(0x30, Der.MakeOid(Bag + "2"), Der.Make(0xA0, Der.Make(0x30, a, Der.Make(4, body))), Attributes(mine, name)));
                }
                certificates.Add(Der.Make(0x30, Der.MakeOid(Bag + "3"), Der.Make(0xA0, Der.Make(0x30, Der.MakeOid(CertificateOid), Der.Make(0xA0, Der.Make(4, c._raw)))), Attributes(mine, name)));
            }
            var parts = new List<byte[]>();
            if (keys.Count > 0) parts.Add(Der.Make(0x30, Der.MakeOid(Data), Der.Make(0xA0, Der.Make(4, Der.Make(0x30, keys.ToArray())))));
            byte[] w = Way(way), hidden = TlsPal.Pbe(w, password, Der.Make(0x30, certificates.ToArray()), true) ?? throw new CryptographicException("The certificates could not be encrypted.");
            parts.Add(Der.Make(0x30, Der.MakeOid(Encrypted), Der.Make(0xA0, Der.Make(0x30, Number(0), Der.Make(0x30, Der.MakeOid(Data), w, Der.Make(0x80, hidden))))));
            byte[] safe = Der.Make(0x30, parts.ToArray()), salt = RandomNumberGenerator.GetBytes(20);
            string hash = way.EncryptionAlgorithm == PbeEncryptionAlgorithm.TripleDes3KeyPkcs12 ? "SHA1" : way.HashAlgorithm.Name;
            byte[] mac = TlsPal.Mac(Digest(HashOid(hash)).Number, password, salt, way.IterationCount, safe);
            return Der.Make(0x30, Number(3), Der.Make(0x30, Der.MakeOid(Data), Der.Make(0xA0, Der.Make(4, safe))),
                Der.Make(0x30, Der.Make(0x30, Der.Make(0x30, Der.MakeOid(HashOid(hash)), Null), Der.Make(4, mac)), Der.Make(4, salt), Number(way.IterationCount)));
        }
    }
}

namespace System.Security.Cryptography.X509Certificates
{
    public sealed class Pkcs12LoadLimitExceededException : CryptographicException
    {
        public Pkcs12LoadLimitExceededException(string propertyName) : base("The PKCS#12/PFX violated the '" + propertyName + "' limit.") { }
    }

    public sealed class Pkcs12LoaderLimits
    {
        public static Pkcs12LoaderLimits Defaults { get; } = new();
        public static Pkcs12LoaderLimits DangerousNoLimits { get; } = new()
        {
            MacIterationLimit = null, IndividualKdfIterationLimit = null, TotalKdfIterationLimit = null, MaxCertificates = null, MaxKeys = null,
            PreserveStorageProvider = true, PreserveKeyName = true, PreserveCertificateAlias = true, PreserveUnknownAttributes = true,
        };
        public Pkcs12LoaderLimits() { }
        public Pkcs12LoaderLimits(Pkcs12LoaderLimits copyFrom)
        {
            ArgumentNullException.ThrowIfNull(copyFrom);
            (MacIterationLimit, IndividualKdfIterationLimit, TotalKdfIterationLimit, MaxCertificates, MaxKeys) = (copyFrom.MacIterationLimit, copyFrom.IndividualKdfIterationLimit, copyFrom.TotalKdfIterationLimit, copyFrom.MaxCertificates, copyFrom.MaxKeys);
            (PreserveStorageProvider, PreserveKeyName, PreserveCertificateAlias, PreserveUnknownAttributes) = (copyFrom.PreserveStorageProvider, copyFrom.PreserveKeyName, copyFrom.PreserveCertificateAlias, copyFrom.PreserveUnknownAttributes);
            (IgnorePrivateKeys, IgnoreEncryptedAuthSafes) = (copyFrom.IgnorePrivateKeys, copyFrom.IgnoreEncryptedAuthSafes);
        }
        public bool IsReadOnly => ReferenceEquals(this, Defaults) || ReferenceEquals(this, DangerousNoLimits);
        public void MakeReadOnly() { }
        public int? MacIterationLimit { get; set; } = 300_000;
        public int? IndividualKdfIterationLimit { get; set; } = 300_000;
        public int? TotalKdfIterationLimit { get; set; } = 1_000_000;
        public int? MaxCertificates { get; set; } = 200;
        public int? MaxKeys { get; set; } = 200;
        public bool PreserveStorageProvider { get; set; }
        public bool PreserveKeyName { get; set; }
        public bool PreserveCertificateAlias { get; set; }
        public bool PreserveUnknownAttributes { get; set; }
        public bool IgnorePrivateKeys { get; set; }
        public bool IgnoreEncryptedAuthSafes { get; set; }
    }

    public static class X509CertificateLoader
    {
        static byte[] Need(byte[] data) => data ?? throw new ArgumentNullException(nameof(data));

        public static X509Certificate2 LoadCertificate(byte[] data)
        {
            if (Pfx.Is(Need(data))) throw new CryptographicException("Cannot find the requested object.");
            return new X509Certificate2(data);
        }
        public static X509Certificate2 LoadCertificate(ReadOnlySpan<byte> data) => LoadCertificate(data.ToArray());
        public static X509Certificate2 LoadCertificateFromFile(string path) => LoadCertificate(File.ReadAllBytes(path ?? throw new ArgumentNullException(nameof(path))));

        public static X509Certificate2 LoadPkcs12(byte[] data, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null)
        {
            if (!Pfx.Is(Need(data))) throw new CryptographicException("Cannot find the requested object.");
            return One(Pfx.Read(data, password, loaderLimits ?? Pkcs12LoaderLimits.Defaults));
        }
        public static X509Certificate2 LoadPkcs12(ReadOnlySpan<byte> data, ReadOnlySpan<char> password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12(data.ToArray(), password.ToString(), keyStorageFlags, loaderLimits);
        public static X509Certificate2 LoadPkcs12FromFile(string path, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12(File.ReadAllBytes(path ?? throw new ArgumentNullException(nameof(path))), password, keyStorageFlags, loaderLimits);
        public static X509Certificate2 LoadPkcs12FromFile(string path, ReadOnlySpan<char> password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12FromFile(path, password.ToString(), keyStorageFlags, loaderLimits);
        public static X509Certificate2Collection LoadPkcs12Collection(byte[] data, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null)
        {
            if (!Pfx.Is(Need(data))) throw new CryptographicException("Cannot find the requested object.");
            return new X509Certificate2Collection(Pfx.Read(data, password, loaderLimits ?? Pkcs12LoaderLimits.Defaults).ToArray());
        }
        public static X509Certificate2Collection LoadPkcs12Collection(ReadOnlySpan<byte> data, ReadOnlySpan<char> password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12Collection(data.ToArray(), password.ToString(), keyStorageFlags, loaderLimits);
        public static X509Certificate2Collection LoadPkcs12CollectionFromFile(string path, string password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12Collection(File.ReadAllBytes(path ?? throw new ArgumentNullException(nameof(path))), password, keyStorageFlags, loaderLimits);
        public static X509Certificate2Collection LoadPkcs12CollectionFromFile(string path, ReadOnlySpan<char> password, X509KeyStorageFlags keyStorageFlags = X509KeyStorageFlags.DefaultKeySet, Pkcs12LoaderLimits loaderLimits = null) => LoadPkcs12CollectionFromFile(path, password.ToString(), keyStorageFlags, loaderLimits);

        /// <summary>The certificate a file is about: the one its key belongs to.</summary>
        internal static X509Certificate2 One(List<X509Certificate2> all)
        {
            foreach (var c in all) if (c.HasPrivateKey) return c;
            return all.Count > 0 ? all[0] : throw new CryptographicException("The PKCS#12/PFX has no certificates in it.");
        }
    }

    public static class RSACertificateExtensions
    {
        public static RSA GetRSAPublicKey(this X509Certificate2 certificate) => (certificate ?? throw new ArgumentNullException(nameof(certificate))).PublicKey.GetRSAPublicKey();
        public static RSA GetRSAPrivateKey(this X509Certificate2 certificate) => (certificate ?? throw new ArgumentNullException(nameof(certificate))).OwnKey() as RSA;
        public static X509Certificate2 CopyWithPrivateKey(this X509Certificate2 certificate, RSA privateKey) => certificate.With(privateKey);
    }

    public static class ECDsaCertificateExtensions
    {
        public static ECDsa GetECDsaPublicKey(this X509Certificate2 certificate) => (certificate ?? throw new ArgumentNullException(nameof(certificate))).PublicKey.GetECDsaPublicKey();
        public static ECDsa GetECDsaPrivateKey(this X509Certificate2 certificate) => (certificate ?? throw new ArgumentNullException(nameof(certificate))).OwnKey() as ECDsa;
        public static X509Certificate2 CopyWithPrivateKey(this X509Certificate2 certificate, ECDsa privateKey) => certificate.With(privateKey);
    }
}
