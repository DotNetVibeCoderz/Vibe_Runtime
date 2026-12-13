namespace System.Security.Cryptography
{
    /// <summary>Base of the public-key algorithms.</summary>
    public abstract class AsymmetricAlgorithm : IDisposable
    {
        protected int KeySizeValue;
        public virtual int KeySize { get => KeySizeValue; set => KeySizeValue = value; }
        public void Dispose() { Dispose(true); }
        public void Clear() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }
    }

    public struct ECPoint
    {
        public byte[]? X;
        public byte[]? Y;
    }

    /// <summary>A named curve. Only NIST P-256 is implemented.</summary>
    public struct ECCurve
    {
        public string? FriendlyName;
        public bool IsNamed => FriendlyName != null;

        public static ECCurve CreateFromFriendlyName(string friendlyName) => new ECCurve { FriendlyName = friendlyName };

        public static class NamedCurves
        {
            public static ECCurve nistP256 => new ECCurve { FriendlyName = "nistP256" };
            public static ECCurve nistP384 => new ECCurve { FriendlyName = "nistP384" };
            public static ECCurve nistP521 => new ECCurve { FriendlyName = "nistP521" };
        }

        internal void RequireP256()
        {
            if (FriendlyName != "nistP256" && FriendlyName != "ECDSA_P256" && FriendlyName != "secp256r1" && FriendlyName != "prime256v1")
                throw new PlatformNotSupportedException("The curve '" + FriendlyName + "' is not supported; RustBCL implements NIST P-256.");
        }
    }

    public struct ECParameters
    {
        public ECCurve Curve;
        public ECPoint Q;
        public byte[]? D;

        public void Validate()
        {
            Curve.RequireP256();
            if ((Q.X == null || Q.Y == null) && D == null) throw new CryptographicException("The key has neither a public nor a private part.");
            if (Q.X != null && (Q.X.Length != 32 || Q.Y == null || Q.Y.Length != 32)) throw new CryptographicException("The public key is not a P-256 point.");
            if (D != null && D.Length != 32) throw new CryptographicException("The private key is not 32 bytes.");
        }
    }

    public enum DSASignatureFormat { IeeeP1363FixedFieldConcatenation = 0, Rfc3279DerSequence = 1 }

    public abstract class ECAlgorithm : AsymmetricAlgorithm
    {
        public virtual ECParameters ExportParameters(bool includePrivateParameters) => throw new NotSupportedException();
        public virtual void ImportParameters(ECParameters parameters) => throw new NotSupportedException();
        public virtual void GenerateKey(ECCurve curve) => throw new NotSupportedException();
    }

    /// <summary>ECDSA over NIST P-256 (rustclr-crypto: RFC 6979 deterministic
    /// nonces; not constant time). Signatures are IEEE P1363 r||s.</summary>
    public abstract class ECDsa : ECAlgorithm
    {
        public static new ECDsa Create() => new ECDsaImpl();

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

        public abstract byte[] SignHash(byte[] hash);
        public abstract bool VerifyHash(byte[] hash, byte[] signature);

        public byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm) =>
            SignHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), 0, data.Length));

        public byte[] SignData(byte[] data, int offset, int count, HashAlgorithmName hashAlgorithm) =>
            SignHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), offset, count));

        public byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm, DSASignatureFormat format)
        {
            if (format != DSASignatureFormat.IeeeP1363FixedFieldConcatenation) throw new PlatformNotSupportedException("DER signatures are not supported.");
            return SignData(data, hashAlgorithm);
        }

        public bool VerifyData(byte[] data, byte[] signature, HashAlgorithmName hashAlgorithm) =>
            VerifyHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), 0, data.Length), CryptoPal.Check(signature, "signature"));

        public bool VerifyData(byte[] data, int offset, int count, byte[] signature, HashAlgorithmName hashAlgorithm) =>
            VerifyHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), offset, count), CryptoPal.Check(signature, "signature"));

        public bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, HashAlgorithmName hashAlgorithm)
        {
            var d = CryptoPal.Copy(data);
            return VerifyData(d, CryptoPal.Copy(signature), hashAlgorithm);
        }
    }

    sealed class ECDsaImpl : ECDsa
    {
        byte[]? _d;
        byte[]? _q;

        public ECDsaImpl() { KeySizeValue = 256; }

        public override void GenerateKey(ECCurve curve)
        {
            curve.RequireP256();
            var d = CryptoPal.EcGenerate();
            if (d == null) throw new CryptographicException("No random source for a key.");
            _d = d;
            _q = CryptoPal.EcPublic(d);
        }

        void Ensure()
        {
            if (_q == null && _d == null) GenerateKey(ECCurve.NamedCurves.nistP256);
        }

        public override ECParameters ExportParameters(bool includePrivateParameters)
        {
            Ensure();
            if (includePrivateParameters && _d == null) throw new CryptographicException("The key has no private part.");
            var x = new byte[32];
            var y = new byte[32];
            Array.Copy(_q!, 1, x, 0, 32);
            Array.Copy(_q!, 33, y, 0, 32);
            return new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = x, Y = y },
                D = includePrivateParameters ? (byte[])_d!.Clone() : null,
            };
        }

        public override void ImportParameters(ECParameters parameters)
        {
            parameters.Validate();
            _d = parameters.D == null ? null : (byte[])parameters.D.Clone();
            if (parameters.Q.X != null)
            {
                var q = new byte[65];
                q[0] = 4;
                Array.Copy(parameters.Q.X, 0, q, 1, 32);
                Array.Copy(parameters.Q.Y!, 0, q, 33, 32);
                _q = q;
            }
            else
            {
                _q = CryptoPal.EcPublic(_d!);
            }
            if (_q == null) throw new CryptographicException("The private key is not valid for P-256.");
        }

        public override byte[] SignHash(byte[] hash)
        {
            Ensure();
            if (_d == null) throw new CryptographicException("The key has no private part.");
            var s = CryptoPal.EcSign(_d, CryptoPal.Check(hash, "hash"));
            if (s == null) throw new CryptographicException("Signing failed.");
            return s;
        }

        public override bool VerifyHash(byte[] hash, byte[] signature)
        {
            Ensure();
            return CryptoPal.EcVerify(_q!, CryptoPal.Check(hash, "hash"), CryptoPal.Check(signature, "signature"));
        }
    }

    public struct RSAParameters
    {
        public byte[]? Modulus;
        public byte[]? Exponent;
        public byte[]? D;
        public byte[]? P;
        public byte[]? Q;
        public byte[]? DP;
        public byte[]? DQ;
        public byte[]? InverseQ;
    }

    public sealed class RSASignaturePadding
    {
        readonly string _name;
        RSASignaturePadding(string name) { _name = name; }
        public static RSASignaturePadding Pkcs1 { get; } = new RSASignaturePadding("Pkcs1");
        public static RSASignaturePadding Pss { get; } = new RSASignaturePadding("Pss");
        public override string ToString() => _name;
    }

    /// <summary>RSA public-key operations: PKCS#1 v1.5 signature
    /// verification. Private-key operations (signing, decryption, key
    /// generation) are not implemented and throw.</summary>
    public abstract class RSA : AsymmetricAlgorithm
    {
        public static new RSA Create() => new RSAImpl();

        public static RSA Create(RSAParameters parameters)
        {
            var r = new RSAImpl();
            r.ImportParameters(parameters);
            return r;
        }

        public abstract RSAParameters ExportParameters(bool includePrivateParameters);
        public abstract void ImportParameters(RSAParameters parameters);
        public abstract bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding);

        public virtual byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            throw new PlatformNotSupportedException("RSA signing is not implemented; RustBCL verifies RSA signatures only.");

        public bool VerifyData(byte[] data, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            VerifyHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), 0, data.Length), CryptoPal.Check(signature, "signature"), hashAlgorithm, padding);

        public bool VerifyData(byte[] data, int offset, int count, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            VerifyHash(CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(data, "data"), offset, count), CryptoPal.Check(signature, "signature"), hashAlgorithm, padding);
    }

    sealed class RSAImpl : RSA
    {
        byte[]? _n;
        byte[]? _e;

        public override RSAParameters ExportParameters(bool includePrivateParameters)
        {
            if (includePrivateParameters) throw new CryptographicException("Only a public key is held.");
            if (_n == null) throw new CryptographicException("No key was imported.");
            return new RSAParameters { Modulus = (byte[])_n.Clone(), Exponent = (byte[])_e!.Clone() };
        }

        public override void ImportParameters(RSAParameters parameters)
        {
            if (parameters.Modulus == null || parameters.Exponent == null) throw new CryptographicException("The key needs a modulus and an exponent.");
            _n = (byte[])parameters.Modulus.Clone();
            _e = (byte[])parameters.Exponent.Clone();
            int bits = _n.Length * 8;
            for (int i = 0; i < _n.Length && _n[i] == 0; i++) bits -= 8;
            KeySizeValue = bits;
        }

        public override bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding)
        {
            if (padding != RSASignaturePadding.Pkcs1) throw new PlatformNotSupportedException("Only PKCS#1 v1.5 RSA signatures are supported.");
            if (_n == null) throw new CryptographicException("No key was imported.");
            return CryptoPal.RsaVerify(_n, _e!, CryptoPal.Of(hashAlgorithm), CryptoPal.Check(hash, "hash"), CryptoPal.Check(signature, "signature"));
        }
    }
}
