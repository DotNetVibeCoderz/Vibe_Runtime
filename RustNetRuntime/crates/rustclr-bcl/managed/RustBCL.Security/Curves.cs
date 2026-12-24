using System;
using System.IO;

namespace System.Security.Cryptography
{
    public struct ECPoint
    {
        public byte[] X;
        public byte[] Y;
    }

    /// <summary>A curve, by name: NIST P-256 and P-384 are here.</summary>
    public struct ECCurve
    {
        public enum ECCurveType { Implicit = 0, PrimeShortWeierstrass = 1, PrimeTwistedEdwards = 2, PrimeMontgomery = 3, Characteristic2 = 4, Named = 5 }

        public byte[] A;
        public byte[] B;
        public ECPoint G;
        public byte[] Order;
        public byte[] Cofactor;
        public byte[] Seed;
        public ECCurveType CurveType;
        public HashAlgorithmName? Hash;
        public byte[] Polynomial;
        public byte[] Prime;

        public Oid Oid { get; private set; }
        public bool IsPrime => CurveType is ECCurveType.PrimeShortWeierstrass or ECCurveType.PrimeMontgomery or ECCurveType.PrimeTwistedEdwards;
        public bool IsCharacteristic2 => CurveType == ECCurveType.Characteristic2;
        public bool IsExplicit => IsPrime || IsCharacteristic2;
        public bool IsNamed => CurveType == ECCurveType.Named;

        public static ECCurve CreateFromOid(Oid curveOid)
        {
            ArgumentNullException.ThrowIfNull(curveOid);
            if (string.IsNullOrEmpty(curveOid.Value) && string.IsNullOrEmpty(curveOid.FriendlyName)) throw new ArgumentException("The specified Oid is not valid. The Oid.FriendlyName or Oid.Value property must be set.", nameof(curveOid));
            string name = curveOid.Value switch { "1.2.840.10045.3.1.7" => "nistP256", "1.3.132.0.34" => "nistP384", "1.3.132.0.35" => "nistP521", _ => null };
            return new ECCurve { CurveType = ECCurveType.Named, Oid = name == null ? curveOid : new Oid(curveOid.Value, name) };
        }
        public static ECCurve CreateFromValue(string oidValue) => CreateFromOid(new Oid(oidValue));
        public static ECCurve CreateFromFriendlyName(string oidFriendlyName)
        {
            ArgumentNullException.ThrowIfNull(oidFriendlyName);
            string value = oidFriendlyName.ToLowerInvariant() switch
            {
                "nistp256" or "ecdsa_p256" or "ecdh_p256" or "secp256r1" or "prime256v1" => "1.2.840.10045.3.1.7",
                "nistp384" or "ecdsa_p384" or "ecdh_p384" or "secp384r1" => "1.3.132.0.34",
                "nistp521" or "ecdsa_p521" or "ecdh_p521" or "secp521r1" => "1.3.132.0.35",
                _ => null,
            };
            return CreateFromOid(value == null ? new Oid(null, oidFriendlyName) : new Oid(value));
        }

        public static class NamedCurves
        {
            public static ECCurve nistP256 => CreateFromValue("1.2.840.10045.3.1.7");
            public static ECCurve nistP384 => CreateFromValue("1.3.132.0.34");
            public static ECCurve nistP521 => CreateFromValue("1.3.132.0.35");
        }

        public void Validate()
        {
            if (!IsNamed) throw new PlatformNotSupportedException("Curves given by their numbers are not supported.");
            if (Oid == null) throw new CryptographicException("The specified Oid is not valid. The Oid.FriendlyName or Oid.Value property must be set.");
        }

        /// <summary>256 or 384.</summary>
        internal int Bits
        {
            get
            {
                Validate();
                return Oid.Value switch
                {
                    "1.2.840.10045.3.1.7" => 256,
                    "1.3.132.0.34" => 384,
                    _ => throw new PlatformNotSupportedException("The curve '" + (Oid.FriendlyName ?? Oid.Value) + "' is not supported; NIST P-256 and P-384 are."),
                };
            }
        }

        internal static ECCurve Of(int bits) => bits == 384 ? NamedCurves.nistP384 : NamedCurves.nistP256;
        internal static byte[] Identifier(int bits) => bits == 384 ? Asn.P384 : Asn.P256;
        internal static int BitsOf(Asn oid) => oid.Is(Asn.P256) ? 256 : oid.Is(Asn.P384) ? 384 : throw new PlatformNotSupportedException("The curve of this key is not supported; NIST P-256 and P-384 are.");
    }

    public struct ECParameters
    {
        public ECPoint Q;
        public byte[] D;
        public ECCurve Curve;

        public void Validate()
        {
            Curve.Validate();
            bool good = D != null || Q.X != null;
            if (Q.X != null || Q.Y != null) good &= Q.X != null && Q.Y != null && Q.X.Length == Q.Y.Length;
            if (good && Curve.Oid.Value is "1.2.840.10045.3.1.7" or "1.3.132.0.34")
            {
                int n = Curve.Bits / 8;
                good &= (Q.X == null || Q.X.Length == n) && (D == null || D.Length == n);
            }
            if (!good) throw new CryptographicException("The specified key parameters are not valid. Q.X and Q.Y are required fields. Q.X, Q.Y must be the same length. If D is specified it must be the same length as Q.X and Q.Y for named curves or the same length as Order for explicit curves.");
        }
    }

    /// <summary>A key on a curve: the secret number and the point, either of them maybe absent.</summary>
    internal struct EcKey
    {
        internal int Bits;
        internal byte[] D, Q;

        internal void New(int bits)
        {
            Bits = bits;
            D = (bits == 256 ? CryptoPal.EcGenerate() : KeyPal.EcNew(bits)) ?? throw new CryptographicException("No random source for a key.");
            Q = Point(bits, D);
        }

        static byte[] Point(int bits, byte[] d) => bits == 256 ? CryptoPal.EcPublic(d) : KeyPal.EcPublic(bits, d);

        internal void Set(ECParameters k)
        {
            k.Validate();
            Bits = k.Curve.Bits;
            int n = Bits / 8;
            D = (byte[])k.D?.Clone();
            if (k.Q.X != null)
            {
                Q = new byte[1 + 2 * n];
                Q[0] = 4;
                Array.Copy(k.Q.X, 0, Q, 1, n);
                Array.Copy(k.Q.Y, 0, Q, 1 + n, n);
            }
            else Q = Point(Bits, D) ?? throw new CryptographicException("The private key is not one of this curve.");
        }

        internal ECParameters Export(bool secret)
        {
            if (secret && D == null) throw new CryptographicException("The key has no private part.");
            int n = Bits / 8;
            var q = new ECPoint { X = Q.AsSpan(1, n).ToArray(), Y = Q.AsSpan(1 + n, n).ToArray() };
            return new ECParameters { Curve = ECCurve.Of(Bits), Q = q, D = secret ? (byte[])D.Clone() : null };
        }

        /// <summary>RFC 5915; the curve is said only where nothing around it says so.</summary>
        internal byte[] Private(bool alone)
        {
            if (D == null) throw new CryptographicException("The key has no private part.");
            byte[] point = Asn.Make(0xA1, Asn.BitString(Q));
            return alone ? Asn.Sequence(Asn.Integer(1), Asn.Octets(D), Asn.Make(0xA0, Asn.Make(6, ECCurve.Identifier(Bits))), point) : Asn.Sequence(Asn.Integer(1), Asn.Octets(D), point);
        }

        internal byte[] Pkcs8() => Asn.Sequence(Asn.Integer(0), Asn.Sequence(Asn.Make(6, Asn.Ec), Asn.Make(6, ECCurve.Identifier(Bits))), Asn.Octets(Private(false)));
        internal byte[] PublicInfo() => Asn.Sequence(Asn.Sequence(Asn.Make(6, Asn.Ec), Asn.Make(6, ECCurve.Identifier(Bits))), Asn.BitString(Q));

        internal static ECParameters FromPrivate(Asn key, int bits)
        {
            var p = key.Parts();
            if (p.Count < 2) throw Asn.Bad();
            byte[] q = null;
            for (int i = 2; i < p.Count; i++)
            {
                if (p[i].Tag == 0xA0) bits = ECCurve.BitsOf(p[i].Parts(0xA0)[0]);
                if (p[i].Tag == 0xA1) q = p[i].Parts(0xA1)[0].Bits;
            }
            if (bits == 0) throw new CryptographicException("The key does not say which curve it is on.");
            int n = bits / 8;
            byte[] d = p[1].Content, whole = new byte[n];
            if (d.Length > n) throw Asn.Bad();
            Array.Copy(d, 0, whole, n - d.Length, d.Length);
            var k = new ECParameters { Curve = ECCurve.Of(bits), D = whole };
            if (q != null) k.Q = Split(q, n);
            return k;
        }

        static ECPoint Split(byte[] q, int n)
        {
            if (q.Length != 1 + 2 * n || q[0] != 4) throw new CryptographicException("Only points written out in full are supported.");
            return new ECPoint { X = q.AsSpan(1, n).ToArray(), Y = q.AsSpan(1 + n, n).ToArray() };
        }

        internal static ECParameters FromPkcs8(ReadOnlySpan<byte> source, out int length)
        {
            var p = Asn.Read(source, out length).Parts();
            var a = p.Count < 3 ? throw Asn.Bad() : p[1].Parts();
            if (!a[0].Is(Asn.Ec) || a.Count < 2) throw new CryptographicException("The provided data is tagged with an algorithm that is not that of an elliptic curve.");
            return FromPrivate(Asn.Read(p[2].Content), ECCurve.BitsOf(a[1]));
        }

        internal static ECParameters FromPublic(ReadOnlySpan<byte> source, out int length)
        {
            var p = Asn.Read(source, out length).Parts();
            var a = p.Count < 2 ? throw Asn.Bad() : p[0].Parts();
            if (!a[0].Is(Asn.Ec) || a.Count < 2) throw new CryptographicException("The provided data is tagged with an algorithm that is not that of an elliptic curve.");
            int bits = ECCurve.BitsOf(a[1]);
            return new ECParameters { Curve = ECCurve.Of(bits), Q = Split(p[1].Bits, bits / 8) };
        }
    }

    public abstract class ECAlgorithm : AsymmetricAlgorithm
    {
        protected ECAlgorithm() { }
        public virtual ECParameters ExportParameters(bool includePrivateParameters) => throw new NotSupportedException("Method not supported. Derived class must override.");
        public virtual ECParameters ExportExplicitParameters(bool includePrivateParameters) => throw new PlatformNotSupportedException("Curves given by their numbers are not supported.");
        public virtual void ImportParameters(ECParameters parameters) => throw new NotSupportedException("Method not supported. Derived class must override.");
        public virtual void GenerateKey(ECCurve curve) => throw new NotSupportedException("Method not supported. Derived class must override.");

        static EcKey Of(ECParameters k) { var key = new EcKey(); key.Set(k); return key; }
        public virtual byte[] ExportECPrivateKey() => Of(ExportParameters(true)).Private(true);
        public string ExportECPrivateKeyPem() => PemEncoding.WriteString("EC PRIVATE KEY", ExportECPrivateKey());
        public virtual bool TryExportECPrivateKey(Span<byte> destination, out int bytesWritten) => FitBytes(ExportECPrivateKey(), destination, out bytesWritten);
        public override byte[] ExportPkcs8PrivateKey() => Of(ExportParameters(true)).Pkcs8();
        public override byte[] ExportSubjectPublicKeyInfo() => Of(ExportParameters(false)).PublicInfo();
        public virtual void ImportECPrivateKey(ReadOnlySpan<byte> source, out int bytesRead) => ImportParameters(EcKey.FromPrivate(Asn.Read(source, out bytesRead), 0));
        public override void ImportPkcs8PrivateKey(ReadOnlySpan<byte> source, out int bytesRead) => ImportParameters(EcKey.FromPkcs8(source, out bytesRead));
        public override void ImportSubjectPublicKeyInfo(ReadOnlySpan<byte> source, out int bytesRead) => ImportParameters(EcKey.FromPublic(source, out bytesRead));
        internal override bool Reads(string label) => label == "EC PRIVATE KEY";
        internal override bool ImportOwn(string label, byte[] key) { ImportECPrivateKey(key, out _); return true; }
    }

    /// <summary>ECDSA over NIST P-256 (rustclr-crypto: RFC 6979 deterministic
    /// nonces; not constant time) and P-384.</summary>
    public abstract class ECDsa : ECAlgorithm
    {
        protected ECDsa() { }
        public static new ECDsa Create() => new ECDsaImpl();
        public static new ECDsa Create(string algorithm) => algorithm is "ECDsa" or "System.Security.Cryptography.ECDsa" ? Create() : null;
        public static ECDsa Create(ECCurve curve)
        {
            var e = new ECDsaImpl();
            e.GenerateKey(curve);
            return e;
        }
        public static ECDsa Create(ECParameters parameters)
        {
            var e = new ECDsaImpl();
            e.ImportParameters(parameters);
            return e;
        }

        public override string SignatureAlgorithm => "ECDsa";
        public override string KeyExchangeAlgorithm => null;

        public abstract byte[] SignHash(byte[] hash);
        public abstract bool VerifyHash(byte[] hash, byte[] signature);

        // ---- the two ways to write r and s

        internal static byte[] ToDer(byte[] both) => Asn.Sequence(Asn.Integer(both.AsSpan(0, both.Length / 2).ToArray()), Asn.Integer(both.AsSpan(both.Length / 2).ToArray()));

        internal byte[] FromDer(byte[] der)
        {
            int n = (KeySize + 7) / 8;
            var both = new byte[2 * n];
            try
            {
                var p = Asn.Read(der).Parts();
                for (int i = 0; i < 2; i++)
                {
                    byte[] one = p[i].Number;
                    if (one.Length > n) return null;
                    Array.Copy(one, 0, both, (i + 1) * n - one.Length, one.Length);
                }
            }
            catch (Exception) { return null; }
            return both;
        }

        static byte[] As(byte[] signature, DSASignatureFormat format) => format switch
        {
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation => signature,
            DSASignatureFormat.Rfc3279DerSequence => ToDer(signature),
            _ => throw new ArgumentOutOfRangeException("signatureFormat"),
        };

        protected virtual byte[] SignHashCore(ReadOnlySpan<byte> hash, DSASignatureFormat signatureFormat) => As(SignHash(CryptoPal.Copy(hash)), signatureFormat);
        protected virtual byte[] SignDataCore(ReadOnlySpan<byte> data, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat) { byte[] d = CryptoPal.Copy(data); return SignHashCore(HashData(d, 0, d.Length, hashAlgorithm), signatureFormat); }
        protected virtual bool VerifyHashCore(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, DSASignatureFormat signatureFormat)
        {
            byte[] s = CryptoPal.Copy(signature);
            if (signatureFormat == DSASignatureFormat.Rfc3279DerSequence) s = FromDer(s);
            return s != null && VerifyHash(CryptoPal.Copy(hash), s);
        }
        protected virtual byte[] HashData(byte[] data, int offset, int count, HashAlgorithmName hashAlgorithm) => CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), data, offset, count);
        protected virtual byte[] HashData(Stream data, HashAlgorithmName hashAlgorithm) { byte[] all = CryptoPal.ReadAll(data); return HashData(all, 0, all.Length, hashAlgorithm); }

        static void Need(HashAlgorithmName name) { if (string.IsNullOrEmpty(name.Name)) throw new ArgumentException("The hash algorithm name cannot be null or empty.", "hashAlgorithm"); }

        public byte[] SignHash(ReadOnlySpan<byte> hash) => SignHash(CryptoPal.Copy(hash));
        public byte[] SignHash(byte[] hash, DSASignatureFormat signatureFormat) { ArgumentNullException.ThrowIfNull(hash); return SignHashCore(hash, signatureFormat); }
        public byte[] SignHash(ReadOnlySpan<byte> hash, DSASignatureFormat signatureFormat) => SignHashCore(hash, signatureFormat);
        public virtual byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); return SignData(data, 0, data.Length, hashAlgorithm); }
        public virtual byte[] SignData(byte[] data, int offset, int count, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm); return SignHash(HashData(data, offset, count, hashAlgorithm)); }
        public virtual byte[] SignData(Stream data, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm); return SignHash(HashData(data, hashAlgorithm)); }
        public byte[] SignData(ReadOnlySpan<byte> data, HashAlgorithmName hashAlgorithm) => SignData(CryptoPal.Copy(data), hashAlgorithm);
        public byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm); return SignDataCore(data, hashAlgorithm, signatureFormat); }
        public byte[] SignData(ReadOnlySpan<byte> data, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat) { Need(hashAlgorithm); return SignDataCore(data, hashAlgorithm, signatureFormat); }
        public virtual bool TrySignHash(ReadOnlySpan<byte> hash, Span<byte> destination, out int bytesWritten) => FitBytes(SignHash(CryptoPal.Copy(hash)), destination, out bytesWritten);
        public bool TrySignHash(ReadOnlySpan<byte> hash, Span<byte> destination, DSASignatureFormat signatureFormat, out int bytesWritten) => FitBytes(SignHashCore(hash, signatureFormat), destination, out bytesWritten);
        public virtual bool TrySignData(ReadOnlySpan<byte> data, Span<byte> destination, HashAlgorithmName hashAlgorithm, out int bytesWritten) => FitBytes(SignData(CryptoPal.Copy(data), hashAlgorithm), destination, out bytesWritten);
        public bool TrySignData(ReadOnlySpan<byte> data, Span<byte> destination, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat, out int bytesWritten) => FitBytes(SignDataCore(data, hashAlgorithm, signatureFormat), destination, out bytesWritten);

        public virtual bool VerifyHash(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature) => VerifyHash(CryptoPal.Copy(hash), CryptoPal.Copy(signature));
        public bool VerifyHash(byte[] hash, byte[] signature, DSASignatureFormat signatureFormat) { ArgumentNullException.ThrowIfNull(hash); ArgumentNullException.ThrowIfNull(signature); return VerifyHashCore(hash, signature, signatureFormat); }
        public bool VerifyHash(ReadOnlySpan<byte> hash, ReadOnlySpan<byte> signature, DSASignatureFormat signatureFormat) => VerifyHashCore(hash, signature, signatureFormat);
        public bool VerifyData(byte[] data, byte[] signature, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); return VerifyData(data, 0, data.Length, signature, hashAlgorithm); }
        public virtual bool VerifyData(byte[] data, int offset, int count, byte[] signature, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(signature); Need(hashAlgorithm); return VerifyHash(HashData(data, offset, count, hashAlgorithm), signature); }
        public bool VerifyData(Stream data, byte[] signature, HashAlgorithmName hashAlgorithm) { ArgumentNullException.ThrowIfNull(data); ArgumentNullException.ThrowIfNull(signature); Need(hashAlgorithm); return VerifyHash(HashData(data, hashAlgorithm), signature); }
        public virtual bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, HashAlgorithmName hashAlgorithm) => VerifyData(CryptoPal.Copy(data), CryptoPal.Copy(signature), hashAlgorithm);
        public bool VerifyData(byte[] data, byte[] signature, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat) { ArgumentNullException.ThrowIfNull(data); Need(hashAlgorithm); return VerifyHashCore(HashData(data, 0, data.Length, hashAlgorithm), signature, signatureFormat); }
        public bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, HashAlgorithmName hashAlgorithm, DSASignatureFormat signatureFormat) => VerifyData(CryptoPal.Copy(data), CryptoPal.Copy(signature), hashAlgorithm, signatureFormat);

        public int GetMaxSignatureSize(DSASignatureFormat signatureFormat)
        {
            int n = (KeySize + 7) / 8;
            return signatureFormat == DSASignatureFormat.IeeeP1363FixedFieldConcatenation ? 2 * n : 2 * n + (n >= 61 ? 9 : 8);
        }
    }

    sealed class ECDsaImpl : ECDsa
    {
        EcKey _key;

        internal ECDsaImpl() { KeySizeValue = 256; LegalKeySizesValue = new[] { new KeySizes(256, 384, 128) }; }

        public override int KeySize { get => KeySizeValue; set { if (value == KeySizeValue) return; base.KeySize = value; _key = default; } }
        void Ensure() { if (_key.Q == null) _key.New(KeySizeValue); }
        public override void GenerateKey(ECCurve curve) { _key.New(curve.Bits); KeySizeValue = _key.Bits; }
        public override ECParameters ExportParameters(bool includePrivateParameters) { Ensure(); return _key.Export(includePrivateParameters); }
        public override void ImportParameters(ECParameters parameters) { _key.Set(parameters); KeySizeValue = _key.Bits; }

        /// <summary>A hash longer than the curve is cut to its size (SEC 1, 4.1.3).</summary>
        byte[] Fitting(byte[] hash) => hash.Length > _key.Bits / 8 ? hash.AsSpan(0, _key.Bits / 8).ToArray() : hash;

        public override byte[] SignHash(byte[] hash)
        {
            ArgumentNullException.ThrowIfNull(hash);
            Ensure();
            if (_key.D == null) throw new CryptographicException("The key has no private part.");
            return (_key.Bits == 256 ? CryptoPal.EcSign(_key.D, hash) : KeyPal.EcSign(_key.Bits, _key.D, Fitting(hash))) ?? throw new CryptographicException("Signing failed.");
        }

        public override bool VerifyHash(byte[] hash, byte[] signature)
        {
            ArgumentNullException.ThrowIfNull(hash);
            ArgumentNullException.ThrowIfNull(signature);
            Ensure();
            return _key.Bits == 256 ? CryptoPal.EcVerify(_key.Q, hash, signature) : KeyPal.EcCheck(_key.Bits, _key.Q, Fitting(hash), signature);
        }
    }

    public enum ECKeyXmlFormat { Rfc4050 = 0 }

    public abstract class ECDiffieHellmanPublicKey : IDisposable
    {
        readonly byte[] _blob;
        protected ECDiffieHellmanPublicKey() { _blob = new byte[0]; }
        protected ECDiffieHellmanPublicKey(byte[] keyBlob) { _blob = (byte[])(keyBlob ?? throw new ArgumentNullException(nameof(keyBlob))).Clone(); }
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }
        public virtual byte[] ToByteArray() => (byte[])_blob.Clone();
        public virtual ECParameters ExportParameters() => throw new NotSupportedException("Method not supported. Derived class must override.");
        public virtual ECParameters ExportExplicitParameters() => throw new PlatformNotSupportedException("Curves given by their numbers are not supported.");
        public virtual byte[] ExportSubjectPublicKeyInfo() { var k = new EcKey(); k.Set(ExportParameters()); return k.PublicInfo(); }
        public virtual bool TryExportSubjectPublicKeyInfo(Span<byte> destination, out int bytesWritten) => AsymmetricAlgorithm.FitBytes(ExportSubjectPublicKeyInfo(), destination, out bytesWritten);
    }

    sealed class EcdhPublic : ECDiffieHellmanPublicKey
    {
        readonly ECParameters _of;
        internal EcdhPublic(ECParameters of) { _of = of; }
        public override ECParameters ExportParameters() => _of;
    }

    /// <summary>Two sides agreeing on a secret, over P-256 and P-384.</summary>
    public abstract class ECDiffieHellman : ECAlgorithm
    {
        protected ECDiffieHellman() { }
        public static new ECDiffieHellman Create() => new ECDiffieHellmanImpl();
        public static new ECDiffieHellman Create(string algorithm) => algorithm is "ECDH" or "ECDiffieHellman" ? Create() : null;
        public static ECDiffieHellman Create(ECCurve curve) { var e = new ECDiffieHellmanImpl(); e.GenerateKey(curve); return e; }
        public static ECDiffieHellman Create(ECParameters parameters) { var e = new ECDiffieHellmanImpl(); e.ImportParameters(parameters); return e; }
        public override string KeyExchangeAlgorithm => "ECDiffieHellman";
        public override string SignatureAlgorithm => null;
        public abstract ECDiffieHellmanPublicKey PublicKey { get; }
        public virtual byte[] DeriveKeyMaterial(ECDiffieHellmanPublicKey otherPartyPublicKey) => DeriveKeyFromHash(otherPartyPublicKey, HashAlgorithmName.SHA256);
        public byte[] DeriveKeyFromHash(ECDiffieHellmanPublicKey otherPartyPublicKey, HashAlgorithmName hashAlgorithm) => DeriveKeyFromHash(otherPartyPublicKey, hashAlgorithm, null, null);
        public virtual byte[] DeriveKeyFromHash(ECDiffieHellmanPublicKey otherPartyPublicKey, HashAlgorithmName hashAlgorithm, byte[] secretPrepend, byte[] secretAppend)
        {
            byte[] all = Join(secretPrepend, DeriveRawSecretAgreement(otherPartyPublicKey), secretAppend);
            return CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), all, 0, all.Length);
        }
        public byte[] DeriveKeyFromHmac(ECDiffieHellmanPublicKey otherPartyPublicKey, HashAlgorithmName hashAlgorithm, byte[] hmacKey) => DeriveKeyFromHmac(otherPartyPublicKey, hashAlgorithm, hmacKey, null, null);
        public virtual byte[] DeriveKeyFromHmac(ECDiffieHellmanPublicKey otherPartyPublicKey, HashAlgorithmName hashAlgorithm, byte[] hmacKey, byte[] secretPrepend, byte[] secretAppend)
        {
            byte[] secret = DeriveRawSecretAgreement(otherPartyPublicKey), all = Join(secretPrepend, secret, secretAppend);
            return CryptoPal.Hmac(CryptoPal.Of(hashAlgorithm), hmacKey ?? secret, all, 0, all.Length);
        }
        public virtual byte[] DeriveKeyTls(ECDiffieHellmanPublicKey otherPartyPublicKey, byte[] prfLabel, byte[] prfSeed) => throw new NotSupportedException("Method not supported. Derived class must override.");
        public virtual byte[] DeriveRawSecretAgreement(ECDiffieHellmanPublicKey otherPartyPublicKey) => throw new NotImplementedException();

        static byte[] Join(byte[] a, byte[] b, byte[] c)
        {
            var all = new byte[(a?.Length ?? 0) + b.Length + (c?.Length ?? 0)];
            a?.CopyTo(all, 0);
            b.CopyTo(all, a?.Length ?? 0);
            c?.CopyTo(all, (a?.Length ?? 0) + b.Length);
            return all;
        }
    }

    sealed class ECDiffieHellmanImpl : ECDiffieHellman
    {
        EcKey _key;
        internal ECDiffieHellmanImpl() { KeySizeValue = 256; LegalKeySizesValue = new[] { new KeySizes(256, 384, 128) }; }
        public override int KeySize { get => KeySizeValue; set { if (value == KeySizeValue) return; base.KeySize = value; _key = default; } }
        void Ensure() { if (_key.Q == null) _key.New(KeySizeValue); }
        public override void GenerateKey(ECCurve curve) { _key.New(curve.Bits); KeySizeValue = _key.Bits; }
        public override ECParameters ExportParameters(bool includePrivateParameters) { Ensure(); return _key.Export(includePrivateParameters); }
        public override void ImportParameters(ECParameters parameters) { _key.Set(parameters); KeySizeValue = _key.Bits; }
        public override ECDiffieHellmanPublicKey PublicKey => new EcdhPublic(ExportParameters(false));
        public override byte[] DeriveRawSecretAgreement(ECDiffieHellmanPublicKey otherPartyPublicKey)
        {
            ArgumentNullException.ThrowIfNull(otherPartyPublicKey);
            Ensure();
            if (_key.D == null) throw new CryptographicException("The key has no private part.");
            var other = new EcKey();
            other.Set(otherPartyPublicKey.ExportParameters());
            if (other.Bits != _key.Bits) throw new ArgumentException("The keys from both parties must be the same size to generate a secret agreement.", nameof(otherPartyPublicKey));
            return KeyPal.EcShared(_key.Bits, _key.D, other.Q) ?? throw new CryptographicException("The two keys have no secret in common.");
        }
    }

    /// <summary>3DES, for what still needs it.</summary>
    public abstract class TripleDES : SymmetricAlgorithm
    {
        protected TripleDES()
        {
            (BlockSizeValue, KeySizeValue) = (64, 192);
            LegalBlockSizesValue = new[] { new KeySizes(64, 64, 0) };
            LegalKeySizesValue = new[] { new KeySizes(128, 192, 64) };
        }
        public static new TripleDES Create() => new TripleDesImpl();
    }
}
