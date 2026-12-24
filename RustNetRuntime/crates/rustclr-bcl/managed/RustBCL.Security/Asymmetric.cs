using System;
using System.IO;

namespace System.Security.Cryptography
{
    public sealed class RSASignaturePadding : IEquatable<RSASignaturePadding>
    {
        RSASignaturePadding(RSASignaturePaddingMode mode) { Mode = mode; }
        public static RSASignaturePadding Pkcs1 { get; } = new RSASignaturePadding(RSASignaturePaddingMode.Pkcs1);
        public static RSASignaturePadding Pss { get; } = new RSASignaturePadding(RSASignaturePaddingMode.Pss);
        public RSASignaturePaddingMode Mode { get; }
        public bool Equals(RSASignaturePadding other) => (object)other != null && Mode == other.Mode;
        public override bool Equals(object obj) => obj is RSASignaturePadding p && Equals(p);
        public override int GetHashCode() => (int)Mode;
        public static bool operator ==(RSASignaturePadding left, RSASignaturePadding right) => (object)left == null ? (object)right == null : left.Equals(right);
        public static bool operator !=(RSASignaturePadding left, RSASignaturePadding right) => !(left == right);
        public override string ToString() => Mode.ToString();
    }

    public sealed class RSAEncryptionPadding : IEquatable<RSAEncryptionPadding>
    {
        RSAEncryptionPadding(RSAEncryptionPaddingMode mode, HashAlgorithmName oaep) { Mode = mode; OaepHashAlgorithm = oaep; }
        public static RSAEncryptionPadding Pkcs1 { get; } = new(RSAEncryptionPaddingMode.Pkcs1, default);
        public static RSAEncryptionPadding OaepSHA1 { get; } = CreateOaep(HashAlgorithmName.SHA1);
        public static RSAEncryptionPadding OaepSHA256 { get; } = CreateOaep(HashAlgorithmName.SHA256);
        public static RSAEncryptionPadding OaepSHA384 { get; } = CreateOaep(HashAlgorithmName.SHA384);
        public static RSAEncryptionPadding OaepSHA512 { get; } = CreateOaep(HashAlgorithmName.SHA512);
        public static RSAEncryptionPadding CreateOaep(HashAlgorithmName hashAlgorithm) =>
            string.IsNullOrEmpty(hashAlgorithm.Name) ? throw new ArgumentException("The hash algorithm name cannot be null or empty.", nameof(hashAlgorithm)) : new(RSAEncryptionPaddingMode.Oaep, hashAlgorithm);
        public RSAEncryptionPaddingMode Mode { get; }
        public HashAlgorithmName OaepHashAlgorithm { get; }
        internal int Code => Mode == RSAEncryptionPaddingMode.Pkcs1 ? -1 : CryptoPal.Of(OaepHashAlgorithm);
        public bool Equals(RSAEncryptionPadding other) => (object)other != null && Mode == other.Mode && OaepHashAlgorithm == other.OaepHashAlgorithm;
        public override bool Equals(object obj) => obj is RSAEncryptionPadding p && Equals(p);
        public override int GetHashCode() => (int)Mode * 31 + OaepHashAlgorithm.GetHashCode();
        public static bool operator ==(RSAEncryptionPadding left, RSAEncryptionPadding right) => (object)left == null ? (object)right == null : left.Equals(right);
        public static bool operator !=(RSAEncryptionPadding left, RSAEncryptionPadding right) => !(left == right);
        public override string ToString() => Mode.ToString() + OaepHashAlgorithm.Name;
    }

    public enum RSASignaturePaddingMode { Pkcs1 = 0, Pss = 1 }
    public enum RSAEncryptionPaddingMode { Pkcs1 = 0, Oaep = 1 }
    public enum DSASignatureFormat { IeeeP1363FixedFieldConcatenation = 0, Rfc3279DerSequence = 1 }

    public struct RSAParameters
    {
        public byte[] Modulus;
        public byte[] Exponent;
        public byte[] D;
        public byte[] P;
        public byte[] Q;
        public byte[] DP;
        public byte[] DQ;
        public byte[] InverseQ;
    }

    /// <summary>RSA, over the `rsa` crate. A key is made the first time one is needed.</summary>
    public abstract class RSA : AsymmetricAlgorithm
    {
        protected RSA() { }
        public static new RSA Create() => new RSAImpl(2048);
        public static new RSA Create(string algName) => algName is "RSA" or "System.Security.Cryptography.RSA" ? Create() : null;
        public static RSA Create(int keySizeInBits) => new RSAImpl(keySizeInBits);
        public static RSA Create(RSAParameters parameters)
        {
            var r = new RSAImpl(2048);
            r.ImportParameters(parameters);
            return r;
        }

        public override string KeyExchangeAlgorithm => "RSA";
        public override string SignatureAlgorithm => "RSA";
        public abstract RSAParameters ExportParameters(bool includePrivateParameters);
        public abstract void ImportParameters(RSAParameters parameters);

        // ---- signatures

        public virtual byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => throw new NotImplementedException();
        public virtual bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => throw new NotImplementedException();
        public byte[] SignHash(ReadOnlySpan<byte> hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => SignHash(CryptoPal.Copy(hash), hashAlgorithm, padding);
        public int SignHash(ReadOnlySpan<byte> hash, Span<byte> destination, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => TrySignHash(hash, destination, hashAlgorithm, padding, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));
        public virtual bool TrySignHash(ReadOnlySpan<byte> hash, Span<byte> destination, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding, out int bytesWritten) => FitBytes(SignHash(CryptoPal.Copy(hash), hashAlgorithm, padding), destination, out bytesWritten);
        public virtual bool VerifyHash(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => VerifyHash(CryptoPal.Copy(hash), CryptoPal.Copy(signature), hashAlgorithm, padding);

        protected virtual byte[] HashData(byte[] data, int offset, int count, HashAlgorithmName hashAlgorithm) => CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), data, offset, count);
        protected virtual byte[] HashData(Stream data, HashAlgorithmName hashAlgorithm) { byte[] all = CryptoPal.ReadAll(data); return HashData(all, 0, all.Length, hashAlgorithm); }

        static void Need(HashAlgorithmName hashAlgorithm, RSASignaturePadding padding)
        {
            if (string.IsNullOrEmpty(hashAlgorithm.Name)) throw new ArgumentException("The hash algorithm name cannot be null or empty.", nameof(hashAlgorithm));
            ArgumentNullException.ThrowIfNull(padding);
        }

        public byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); return SignData(data, 0, data.Length, hashAlgorithm, padding); }
        public virtual byte[] SignData(byte[] data, int offset, int count, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm, padding); return SignHash(HashData(data, offset, count, hashAlgorithm), hashAlgorithm, padding); }
        public virtual byte[] SignData(Stream data, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm, padding); return SignHash(HashData(data, hashAlgorithm), hashAlgorithm, padding); }
        public byte[] SignData(ReadOnlySpan<byte> data, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => SignData(CryptoPal.Copy(data), hashAlgorithm, padding);
        public int SignData(ReadOnlySpan<byte> data, Span<byte> destination, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => TrySignData(data, destination, hashAlgorithm, padding, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));
        public virtual bool TrySignData(ReadOnlySpan<byte> data, Span<byte> destination, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding, out int bytesWritten) => FitBytes(SignData(CryptoPal.Copy(data), hashAlgorithm, padding), destination, out bytesWritten);

        public bool VerifyData(byte[] data, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); return VerifyData(data, 0, data.Length, signature, hashAlgorithm, padding); }
        public virtual bool VerifyData(byte[] data, int offset, int count, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(signature); Need(hashAlgorithm, padding); return VerifyHash(HashData(data, offset, count, hashAlgorithm), signature, hashAlgorithm, padding); }
        public bool VerifyData(Stream data, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm, padding); return VerifyHash(HashData(data, hashAlgorithm), signature, hashAlgorithm, padding); }
        public virtual bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => VerifyData(CryptoPal.Copy(data), CryptoPal.Copy(signature), hashAlgorithm, padding);

        // ---- encryption

        public virtual byte[] Encrypt(byte[] data, RSAEncryptionPadding padding) => throw new NotImplementedException();
        public virtual byte[] Decrypt(byte[] data, RSAEncryptionPadding padding) => throw new NotImplementedException();
        public byte[] Encrypt(ReadOnlySpan<byte> data, RSAEncryptionPadding padding) => Encrypt(CryptoPal.Copy(data), padding);
        public byte[] Decrypt(ReadOnlySpan<byte> data, RSAEncryptionPadding padding) => Decrypt(CryptoPal.Copy(data), padding);
        public int Encrypt(ReadOnlySpan<byte> data, Span<byte> destination, RSAEncryptionPadding padding) => TryEncrypt(data, destination, padding, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));
        public int Decrypt(ReadOnlySpan<byte> data, Span<byte> destination, RSAEncryptionPadding padding) => TryDecrypt(data, destination, padding, out int n) ? n : throw new ArgumentException("Destination is too short.", nameof(destination));
        public virtual bool TryEncrypt(ReadOnlySpan<byte> data, Span<byte> destination, RSAEncryptionPadding padding, out int bytesWritten) => FitBytes(Encrypt(CryptoPal.Copy(data), padding), destination, out bytesWritten);
        public virtual bool TryDecrypt(ReadOnlySpan<byte> data, Span<byte> destination, RSAEncryptionPadding padding, out int bytesWritten) => FitBytes(Decrypt(CryptoPal.Copy(data), padding), destination, out bytesWritten);
        public int GetMaxOutputSize() => (KeySize + 7) / 8;

        // ---- keys

        public virtual byte[] ExportRSAPrivateKey() => Private(ExportParameters(true));
        public virtual byte[] ExportRSAPublicKey() => Public(ExportParameters(false));
        public string ExportRSAPrivateKeyPem() => PemEncoding.WriteString("RSA PRIVATE KEY", ExportRSAPrivateKey());
        public string ExportRSAPublicKeyPem() => PemEncoding.WriteString("RSA PUBLIC KEY", ExportRSAPublicKey());
        public virtual bool TryExportRSAPrivateKey(Span<byte> destination, out int bytesWritten) => FitBytes(ExportRSAPrivateKey(), destination, out bytesWritten);
        public virtual bool TryExportRSAPublicKey(Span<byte> destination, out int bytesWritten) => FitBytes(ExportRSAPublicKey(), destination, out bytesWritten);
        public override byte[] ExportPkcs8PrivateKey() => Asn.Sequence(Asn.Integer(0), Asn.Sequence(Asn.Make(6, Asn.Rsa), Asn.Null), Asn.Octets(ExportRSAPrivateKey()));
        public override byte[] ExportSubjectPublicKeyInfo() => Asn.Sequence(Asn.Sequence(Asn.Make(6, Asn.Rsa), Asn.Null), Asn.BitString(ExportRSAPublicKey()));

        internal static byte[] Public(RSAParameters k) => Asn.Sequence(Asn.Integer(k.Modulus), Asn.Integer(k.Exponent));
        internal static byte[] Private(RSAParameters k) => Asn.Sequence(Asn.Integer(0), Asn.Integer(k.Modulus), Asn.Integer(k.Exponent), Asn.Integer(k.D), Asn.Integer(k.P), Asn.Integer(k.Q), Asn.Integer(k.DP), Asn.Integer(k.DQ), Asn.Integer(k.InverseQ));

        static byte[] Wide(byte[] n, int length)
        {
            if (n.Length == length) return n;
            if (n.Length > length) throw Asn.Bad();
            var w = new byte[length];
            Array.Copy(n, 0, w, length - n.Length, n.Length);
            return w;
        }

        internal static RSAParameters FromPrivate(Asn key)
        {
            var p = key.Parts();
            if (p.Count < 9) throw Asn.Bad();
            byte[] n = p[1].Number;
            int half = (n.Length + 1) / 2;
            return new RSAParameters
            {
                Modulus = n, Exponent = p[2].Number, D = Wide(p[3].Number, n.Length), P = Wide(p[4].Number, half), Q = Wide(p[5].Number, half),
                DP = Wide(p[6].Number, half), DQ = Wide(p[7].Number, half), InverseQ = Wide(p[8].Number, half),
            };
        }

        static RSAParameters FromPublic(Asn key)
        {
            var p = key.Parts();
            if (p.Count < 2) throw Asn.Bad();
            return new RSAParameters { Modulus = p[0].Number, Exponent = p[1].Number };
        }

        public virtual void ImportRSAPrivateKey(ReadOnlySpan<byte> source, out int bytesRead) => ImportParameters(FromPrivate(Asn.Read(source, out bytesRead)));
        public virtual void ImportRSAPublicKey(ReadOnlySpan<byte> source, out int bytesRead) => ImportParameters(FromPublic(Asn.Read(source, out bytesRead)));

        public override void ImportPkcs8PrivateKey(ReadOnlySpan<byte> source, out int bytesRead)
        {
            var p = Asn.Read(source, out int length).Parts();
            if (p.Count < 3 || !p[1].Parts()[0].Is(Asn.Rsa)) throw new CryptographicException("The provided data is tagged with an algorithm that is not RSA.");
            ImportParameters(FromPrivate(Asn.Read(p[2].Content)));
            bytesRead = length;
        }

        public override void ImportSubjectPublicKeyInfo(ReadOnlySpan<byte> source, out int bytesRead)
        {
            var p = Asn.Read(source, out int length).Parts();
            if (p.Count < 2 || !p[0].Parts()[0].Is(Asn.Rsa)) throw new CryptographicException("The provided data is tagged with an algorithm that is not RSA.");
            ImportParameters(FromPublic(Asn.Read(p[1].Bits)));
            bytesRead = length;
        }

        internal override bool Reads(string label) => label is "RSA PRIVATE KEY" or "RSA PUBLIC KEY";
        internal override bool ImportOwn(string label, byte[] key)
        {
            if (label == "RSA PRIVATE KEY") ImportRSAPrivateKey(key, out _); else ImportRSAPublicKey(key, out _);
            return true;
        }

        public override string ToXmlString(bool includePrivateParameters)
        {
            RSAParameters k = ExportParameters(includePrivateParameters);
            string s = "<RSAKeyValue>" + Tag("Modulus", k.Modulus) + Tag("Exponent", k.Exponent);
            if (includePrivateParameters) s += Tag("P", k.P) + Tag("Q", k.Q) + Tag("DP", k.DP) + Tag("DQ", k.DQ) + Tag("InverseQ", k.InverseQ) + Tag("D", k.D);
            return s + "</RSAKeyValue>";
        }
        static string Tag(string name, byte[] value) => "<" + name + ">" + Convert.ToBase64String(value) + "</" + name + ">";

        public override void FromXmlString(string xmlString)
        {
            ArgumentNullException.ThrowIfNull(xmlString);
            byte[] Of(string name)
            {
                int at = xmlString.IndexOf("<" + name + ">", StringComparison.Ordinal);
                if (at < 0) return null;
                at += name.Length + 2;
                int end = xmlString.IndexOf("</" + name + ">", at, StringComparison.Ordinal);
                return end < 0 ? null : Convert.FromBase64String(xmlString.Substring(at, end - at).Trim());
            }
            ImportParameters(new RSAParameters { Modulus = Of("Modulus"), Exponent = Of("Exponent"), D = Of("D"), P = Of("P"), Q = Of("Q"), DP = Of("DP"), DQ = Of("DQ"), InverseQ = Of("InverseQ") });
        }
    }

    /// <summary>What the kinds of RSA share: a key held as its parameters and as the
    /// encodings the natives take.</summary>
    internal struct RsaKey
    {
        internal RSAParameters Of;
        internal byte[] Private, Public;

        internal int Set(RSAParameters k)
        {
            if (k.Modulus == null || k.Exponent == null) throw new CryptographicException("The specified RSA parameters are not valid. Exponent and Modulus are required. If D is present, it must have the same length as Modulus. If D is present, P, Q, DP, DQ, and InverseQ are required and must have half the length of Modulus, rounded up, otherwise they must be omitted.");
            if (k.D != null && (k.P == null || k.Q == null || k.DP == null || k.DQ == null || k.InverseQ == null)) throw new CryptographicException("The specified RSA parameters are not valid. Exponent and Modulus are required. If D is present, it must have the same length as Modulus. If D is present, P, Q, DP, DQ, and InverseQ are required and must have half the length of Modulus, rounded up, otherwise they must be omitted.");
            Of = Copy(k, true);
            Public = RSA.Public(Of);
            Private = Of.D == null ? null : RSA.Private(Of);
            int bits = Of.Modulus.Length * 8, at = 0;
            while (at < Of.Modulus.Length && Of.Modulus[at] == 0) { at++; bits -= 8; }
            for (int top = at < Of.Modulus.Length ? Of.Modulus[at] : 0x80; top < 0x80; top <<= 1) bits--;
            return bits;
        }

        internal static RSAParameters Copy(RSAParameters k, bool secret)
        {
            static byte[] C(byte[] b) => (byte[])b?.Clone();
            var c = new RSAParameters { Modulus = C(k.Modulus), Exponent = C(k.Exponent) };
            if (secret) (c.D, c.P, c.Q, c.DP, c.DQ, c.InverseQ) = (C(k.D), C(k.P), C(k.Q), C(k.DP), C(k.DQ), C(k.InverseQ));
            return c;
        }

        internal int New(int bits) => Set(RSA.FromPrivate(Asn.Read(KeyPal.RsaNew(bits) ?? throw new CryptographicException("The key could not be made."))));

        internal RSAParameters Export(bool secret)
        {
            if (secret && Private == null) throw new CryptographicException("Key not valid for use in specified state.");
            return Copy(Of, secret);
        }

        internal byte[] Sign(byte[] hash, HashAlgorithmName name, RSASignaturePadding padding)
        {
            int alg = CryptoPal.Of(name);
            if (Private == null) throw new CryptographicException("An operation that needs a private key was asked of a public one.");
            if (hash.Length != CryptoPal.Length(alg)) throw new CryptographicException("The provided hash value is not the expected size for the specified hash algorithm.");
            return KeyPal.RsaSign(Private, alg, hash, padding == RSASignaturePadding.Pss) ?? throw new CryptographicException("Signing failed.");
        }

        internal bool Verify(byte[] hash, byte[] signature, HashAlgorithmName name, RSASignaturePadding padding) =>
            KeyPal.RsaCheck(Public, CryptoPal.Of(name), hash, signature, padding == RSASignaturePadding.Pss);

        internal byte[] Encrypt(byte[] data, RSAEncryptionPadding padding) =>
            KeyPal.RsaEncrypt(Public, data, padding.Code) ?? throw new CryptographicException("The message exceeds the maximum allowable length for the chosen options.");

        internal byte[] Decrypt(byte[] data, RSAEncryptionPadding padding)
        {
            if (Private == null) throw new CryptographicException("An operation that needs a private key was asked of a public one.");
            if (data.Length != Of.Modulus.Length) throw new CryptographicException("The length of the data to decrypt is not valid for the size of this key.");
            return KeyPal.RsaDecrypt(Private, data, padding.Code) ?? throw new CryptographicException("The parameter is incorrect.");
        }
    }

    sealed class RSAImpl : RSA
    {
        RsaKey _key;

        internal RSAImpl(int bits) { LegalKeySizesValue = new[] { new KeySizes(512, 16384, 64) }; base.KeySize = bits; }

        public override int KeySize { get => KeySizeValue; set { if (value == KeySizeValue) return; base.KeySize = value; _key = default; } }
        void Ensure() { if (_key.Public == null) KeySizeValue = _key.New(KeySizeValue); }
        public override RSAParameters ExportParameters(bool includePrivateParameters) { Ensure(); return _key.Export(includePrivateParameters); }
        public override void ImportParameters(RSAParameters parameters) { KeySizeValue = _key.Set(parameters); }
        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(hash); ArgumentNullException.ThrowIfNull(padding); Ensure(); return _key.Sign(hash, hashAlgorithm, padding); }
        public override bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(hash); ArgumentNullException.ThrowIfNull(signature); ArgumentNullException.ThrowIfNull(padding); Ensure(); return _key.Verify(hash, signature, hashAlgorithm, padding); }
        public override byte[] Encrypt(byte[] data, RSAEncryptionPadding padding) { ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(padding); Ensure(); return _key.Encrypt(data, padding); }
        public override byte[] Decrypt(byte[] data, RSAEncryptionPadding padding) { ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(padding); Ensure(); return _key.Decrypt(data, padding); }
    }

    /// <summary>The older class programs still name; the key is not kept anywhere.</summary>
    public sealed class RSACryptoServiceProvider : RSA
    {
        RsaKey _key;

        public RSACryptoServiceProvider() : this(1024) { }
        public RSACryptoServiceProvider(int dwKeySize) { LegalKeySizesValue = new[] { new KeySizes(384, 16384, 8) }; KeySizeValue = dwKeySize; }
        public bool PersistKeyInCsp { get; set; }
        public bool PublicOnly => _key.Public != null && _key.Private == null;
        public static bool UseMachineKeyStore { get; set; }
        void Ensure() { if (_key.Public == null) KeySizeValue = _key.New(KeySizeValue); }
        public override RSAParameters ExportParameters(bool includePrivateParameters) { Ensure(); return _key.Export(includePrivateParameters); }
        public override void ImportParameters(RSAParameters parameters) { KeySizeValue = _key.Set(parameters); }
        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(hash); Ensure(); return _key.Sign(hash, hashAlgorithm, padding); }
        public override bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) { ArgumentNullException.ThrowIfNull(hash); ArgumentNullException.ThrowIfNull(signature); Ensure(); return _key.Verify(hash, signature, hashAlgorithm, padding); }
        public override byte[] Encrypt(byte[] data, RSAEncryptionPadding padding) { ArgumentNullException.ThrowIfNull(data); Ensure(); return _key.Encrypt(data, padding); }
        public override byte[] Decrypt(byte[] data, RSAEncryptionPadding padding) { ArgumentNullException.ThrowIfNull(data); Ensure(); return _key.Decrypt(data, padding); }
        public byte[] Encrypt(byte[] rgb, bool fOAEP) => Encrypt(rgb, fOAEP ? RSAEncryptionPadding.OaepSHA1 : RSAEncryptionPadding.Pkcs1);
        public byte[] Decrypt(byte[] rgb, bool fOAEP) => Decrypt(rgb, fOAEP ? RSAEncryptionPadding.OaepSHA1 : RSAEncryptionPadding.Pkcs1);

        static HashAlgorithmName Named(object halg) => halg switch
        {
            string s => new HashAlgorithmName(s switch { "1.3.14.3.2.26" => "SHA1", "2.16.840.1.101.3.4.2.1" => "SHA256", "2.16.840.1.101.3.4.2.2" => "SHA384", "2.16.840.1.101.3.4.2.3" => "SHA512", "1.2.840.113549.2.5" => "MD5", _ => s.ToUpperInvariant().Replace("-", "") }),
            MD5 => HashAlgorithmName.MD5, SHA1 => HashAlgorithmName.SHA1, SHA256 => HashAlgorithmName.SHA256, SHA384 => HashAlgorithmName.SHA384, SHA512 => HashAlgorithmName.SHA512,
            null => throw new ArgumentNullException(nameof(halg)),
            _ => throw new ArgumentException("Value was invalid.", nameof(halg)),
        };
        public byte[] SignData(byte[] buffer, object halg) => SignData(buffer, Named(halg), RSASignaturePadding.Pkcs1);
        public byte[] SignData(byte[] buffer, int offset, int count, object halg) => SignData(buffer, offset, count, Named(halg), RSASignaturePadding.Pkcs1);
        public byte[] SignData(Stream inputStream, object halg) => SignData(inputStream, Named(halg), RSASignaturePadding.Pkcs1);
        public bool VerifyData(byte[] buffer, object halg, byte[] signature) => VerifyData(buffer, signature, Named(halg), RSASignaturePadding.Pkcs1);
        public byte[] SignHash(byte[] rgbHash, string str) => SignHash(rgbHash, Named(str), RSASignaturePadding.Pkcs1);
        public bool VerifyHash(byte[] rgbHash, string str, byte[] rgbSignature) => VerifyHash(rgbHash, rgbSignature, Named(str), RSASignaturePadding.Pkcs1);
    }
}
