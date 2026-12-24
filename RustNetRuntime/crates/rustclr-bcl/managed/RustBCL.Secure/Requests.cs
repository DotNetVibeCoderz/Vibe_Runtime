using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using RustBCL.Secure;

namespace System.Security.Cryptography.X509Certificates
{
    /// <summary>Who signs a certificate, and how it is said.</summary>
    public abstract class X509SignatureGenerator
    {
        PublicKey _key;
        public PublicKey PublicKey => _key ??= BuildPublicKey();
        protected abstract PublicKey BuildPublicKey();
        public abstract byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm);
        public abstract byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm);
        public static X509SignatureGenerator CreateForECDsa(ECDsa key) => new Ec(key ?? throw new ArgumentNullException(nameof(key)));
        public static X509SignatureGenerator CreateForRSA(RSA key, RSASignaturePadding signaturePadding) => new Rsa(key ?? throw new ArgumentNullException(nameof(key)), signaturePadding ?? throw new ArgumentNullException(nameof(signaturePadding)));

        static Exception Unknown(HashAlgorithmName h) => new ArgumentOutOfRangeException("hashAlgorithm", "'" + h.Name + "' is not a known hash algorithm.");

        sealed class Ec : X509SignatureGenerator
        {
            readonly ECDsa _of;
            internal Ec(ECDsa of) { _of = of; }
            protected override PublicKey BuildPublicKey() => new PublicKey(_of);
            public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm) => _of.SignData(data, hashAlgorithm, DSASignatureFormat.Rfc3279DerSequence);
            public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm) => Der.Make(0x30, Der.MakeOid(hashAlgorithm.Name switch
            {
                "SHA256" => "1.2.840.10045.4.3.2", "SHA384" => "1.2.840.10045.4.3.3", "SHA512" => "1.2.840.10045.4.3.4", _ => throw Unknown(hashAlgorithm),
            }));
        }

        sealed class Rsa : X509SignatureGenerator
        {
            readonly RSA _of;
            readonly RSASignaturePadding _padding;
            internal Rsa(RSA of, RSASignaturePadding padding) { (_of, _padding) = (of, padding); }
            protected override PublicKey BuildPublicKey() => new PublicKey(_of);
            public override byte[] SignData(byte[] data, HashAlgorithmName hashAlgorithm) => _of.SignData(data, hashAlgorithm, _padding);
            public override byte[] GetSignatureAlgorithmIdentifier(HashAlgorithmName hashAlgorithm)
            {
                byte[] none = { 5, 0 };
                (int length, string oid) = hashAlgorithm.Name switch
                {
                    "SHA256" => (32, "1.2.840.113549.1.1.11"), "SHA384" => (48, "1.2.840.113549.1.1.12"), "SHA512" => (64, "1.2.840.113549.1.1.13"), _ => throw Unknown(hashAlgorithm),
                };
                if (_padding == RSASignaturePadding.Pkcs1) return Der.Make(0x30, Der.MakeOid(oid), none);
                byte[] hash = Der.Make(0x30, Der.MakeOid(Pfx.HashOid(hashAlgorithm.Name)), none);
                return Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.1.10"), Der.Make(0x30, Der.Make(0xA0, hash), Der.Make(0xA1, Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.1.8"), hash)), Der.Make(0xA2, Der.Make(2, new[] { (byte)length }))));
            }
        }
    }

    /// <summary>A certificate to be: made and signed here, or asked of an authority (PKCS #10).</summary>
    public sealed class CertificateRequest
    {
        readonly AsymmetricAlgorithm _key;
        readonly X509SignatureGenerator _signer;
        readonly RSASignaturePadding _padding;

        public CertificateRequest(string subjectName, ECDsa key, HashAlgorithmName hashAlgorithm) : this(new X500DistinguishedName(subjectName ?? throw new ArgumentNullException(nameof(subjectName))), key, hashAlgorithm) { }
        public CertificateRequest(X500DistinguishedName subjectName, ECDsa key, HashAlgorithmName hashAlgorithm) : this(subjectName, hashAlgorithm)
        {
            _key = key ?? throw new ArgumentNullException(nameof(key));
            _signer = X509SignatureGenerator.CreateForECDsa(key);
            PublicKey = _signer.PublicKey;
        }
        public CertificateRequest(string subjectName, RSA key, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) : this(new X500DistinguishedName(subjectName ?? throw new ArgumentNullException(nameof(subjectName))), key, hashAlgorithm, padding) { }
        public CertificateRequest(X500DistinguishedName subjectName, RSA key, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) : this(subjectName, hashAlgorithm)
        {
            _key = key ?? throw new ArgumentNullException(nameof(key));
            _signer = X509SignatureGenerator.CreateForRSA(key, padding);
            _padding = padding;
            PublicKey = _signer.PublicKey;
        }
        public CertificateRequest(X500DistinguishedName subjectName, PublicKey publicKey, HashAlgorithmName hashAlgorithm) : this(subjectName, hashAlgorithm) { PublicKey = publicKey ?? throw new ArgumentNullException(nameof(publicKey)); }
        public CertificateRequest(X500DistinguishedName subjectName, PublicKey publicKey, HashAlgorithmName hashAlgorithm, RSASignaturePadding rsaSignaturePadding) : this(subjectName, publicKey, hashAlgorithm) { _padding = rsaSignaturePadding; }

        CertificateRequest(X500DistinguishedName subjectName, HashAlgorithmName hashAlgorithm)
        {
            SubjectName = subjectName ?? throw new ArgumentNullException(nameof(subjectName));
            if (string.IsNullOrEmpty(hashAlgorithm.Name)) throw new ArgumentException("The hash algorithm name cannot be null or empty.", nameof(hashAlgorithm));
            HashAlgorithm = hashAlgorithm;
        }

        public Collection<X509Extension> CertificateExtensions { get; } = new();
        public Collection<AsnEncodedData> OtherRequestAttributes { get; } = new();
        public HashAlgorithmName HashAlgorithm { get; }
        public PublicKey PublicKey { get; }
        public X500DistinguishedName SubjectName { get; }

        static byte[] Moment(DateTimeOffset at)
        {
            DateTime t = at.UtcDateTime;
            return t.Year is >= 1950 and < 2050 ? Der.Make(0x17, Encoding.ASCII.GetBytes(t.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + "Z"))
                : Der.Make(0x18, Encoding.ASCII.GetBytes(t.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z"));
        }

        byte[] Extensions()
        {
            var all = new List<byte[]>();
            var seen = new HashSet<string>();
            foreach (var e in CertificateExtensions)
            {
                if (e == null) continue;
                if (!seen.Add(e.Oid.Value)) throw new InvalidOperationException("An X509Extension with OID '" + e.Oid.Value + "' has already been specified.");
                all.Add(Der.Make(0x30, Der.MakeOid(e.Oid.Value), e.Critical ? new byte[] { 1, 1, 0xFF } : new byte[0], Der.Make(4, e.RawData)));
            }
            return all.Count == 0 ? new byte[0] : Der.Make(0x30, all.ToArray());
        }

        public X509Certificate2 Create(X500DistinguishedName issuerName, X509SignatureGenerator generator, DateTimeOffset notBefore, DateTimeOffset notAfter, byte[] serialNumber)
        {
            ArgumentNullException.ThrowIfNull(issuerName);
            ArgumentNullException.ThrowIfNull(generator);
            if (notAfter < notBefore) throw new ArgumentException("The provided notBefore value is later than the notAfter value.");
            if (serialNumber == null || serialNumber.Length < 1) throw new ArgumentException("Array may not be empty or null.", nameof(serialNumber));
            int from = 0;
            while (from < serialNumber.Length - 1 && serialNumber[from] == 0) from++;
            byte[] serial = serialNumber.AsSpan(from).ToArray();
            byte[] way = generator.GetSignatureAlgorithmIdentifier(HashAlgorithm), more = Extensions();
            byte[] body = Der.Make(0x30, Der.Make(0xA0, new byte[] { 2, 1, 2 }), serial[0] >= 0x80 ? Der.Make(2, new byte[1], serial) : Der.Make(2, serial), way, issuerName.RawData,
                Der.Make(0x30, Moment(notBefore), Moment(notAfter)), SubjectName.RawData, PublicKey.ExportSubjectPublicKeyInfo(), more.Length == 0 ? more : Der.Make(0xA3, more));
            return new X509Certificate2(Der.Make(0x30, body, way, Der.Make(3, new byte[1], generator.SignData(body, HashAlgorithm))));
        }
        public X509Certificate2 Create(X500DistinguishedName issuerName, X509SignatureGenerator generator, DateTimeOffset notBefore, DateTimeOffset notAfter, ReadOnlySpan<byte> serialNumber) => Create(issuerName, generator, notBefore, notAfter, serialNumber.ToArray());

        public X509Certificate2 Create(X509Certificate2 issuerCertificate, DateTimeOffset notBefore, DateTimeOffset notAfter, byte[] serialNumber)
        {
            ArgumentNullException.ThrowIfNull(issuerCertificate);
            if (!issuerCertificate.HasPrivateKey) throw new ArgumentException("The provided issuer certificate does not have an associated private key.", nameof(issuerCertificate));
            if (notAfter < notBefore) throw new ArgumentException("The provided notBefore value is later than the notAfter value.");
            if (issuerCertificate.Extensions["2.5.29.19"] is not X509BasicConstraintsExtension { CertificateAuthority: true })
                throw new ArgumentException(issuerCertificate.Extensions["2.5.29.19"] == null ? "The issuer certificate does not have a Basic Constraints extension." : "The issuer certificate does not have an appropriate value for the Basic Constraints extension.", nameof(issuerCertificate));
            if (issuerCertificate.Extensions["2.5.29.15"] is X509KeyUsageExtension use && (use.KeyUsages & X509KeyUsageFlags.KeyCertSign) == 0) throw new ArgumentException("The issuer certificate's Key Usage extension is present but does not contain the KeyCertSign flag.", nameof(issuerCertificate));
            if (notBefore.UtcDateTime < issuerCertificate.It.From) throw new ArgumentException("The requested notBefore value (" + notBefore + ") is earlier than the issuer notBefore value.", nameof(notBefore));
            if (notAfter.UtcDateTime > issuerCertificate.It.To) throw new ArgumentException("The requested notAfter value (" + notAfter + ") is later than the issuer notAfter value.", nameof(notAfter));
            if (issuerCertificate.PublicKey.Oid.Value != PublicKey.Oid.Value) throw new ArgumentException("The issuer certificate public key algorithm (" + issuerCertificate.PublicKey.Oid.Value + ") does not match the value for this certificate request (" + PublicKey.Oid.Value + "), use the X509SignatureGenerator overload.", nameof(issuerCertificate));
            using AsymmetricAlgorithm key = issuerCertificate.OwnKey();
            if (key is RSA && _padding == null) throw new InvalidOperationException("The issuer certificate uses an RSA key but no RSASignaturePadding was provided.");
            var generator = key is RSA rsa ? X509SignatureGenerator.CreateForRSA(rsa, _padding) : X509SignatureGenerator.CreateForECDsa((ECDsa)key);
            return Create(issuerCertificate.SubjectName, generator, notBefore, notAfter, serialNumber);
        }
        public X509Certificate2 Create(X509Certificate2 issuerCertificate, DateTimeOffset notBefore, DateTimeOffset notAfter, ReadOnlySpan<byte> serialNumber) => Create(issuerCertificate, notBefore, notAfter, serialNumber.ToArray());

        public X509Certificate2 CreateSelfSigned(DateTimeOffset notBefore, DateTimeOffset notAfter)
        {
            if (_key == null) throw new InvalidOperationException("This method cannot be used since no signing key was provided via a constructor, use an overload accepting an X509SignatureGenerator instead.");
            byte[] serial = RandomNumberGenerator.GetBytes(8);
            serial[0] = (byte)(serial[0] & 0x7F | 1);
            using X509Certificate2 made = Create(SubjectName, _signer, notBefore, notAfter, serial);
            return made.With(_key);
        }

        // ---- PKCS #10

        public byte[] CreateSigningRequest() => CreateSigningRequest(_signer ?? throw new InvalidOperationException("This method cannot be used since no signing key was provided via a constructor, use an overload accepting an X509SignatureGenerator instead."));
        public byte[] CreateSigningRequest(X509SignatureGenerator signatureGenerator)
        {
            ArgumentNullException.ThrowIfNull(signatureGenerator);
            var attributes = new List<byte[]>();
            byte[] more = Extensions();
            if (more.Length > 0) attributes.Add(Der.Make(0x30, Der.MakeOid("1.2.840.113549.1.9.14"), Der.Make(0x31, more)));
            foreach (var a in OtherRequestAttributes) attributes.Add(Der.Make(0x30, Der.MakeOid(a.Oid.Value), Der.Make(0x31, a.RawData)));
            byte[] body = Der.Make(0x30, new byte[] { 2, 1, 0 }, SubjectName.RawData, PublicKey.ExportSubjectPublicKeyInfo(), Der.Make(0xA0, attributes.ToArray()));
            return Der.Make(0x30, body, signatureGenerator.GetSignatureAlgorithmIdentifier(HashAlgorithm), Der.Make(3, new byte[1], signatureGenerator.SignData(body, HashAlgorithm)));
        }
        public string CreateSigningRequestPem() => Pem.Write("CERTIFICATE REQUEST", CreateSigningRequest());
        public string CreateSigningRequestPem(X509SignatureGenerator signatureGenerator) => Pem.Write("CERTIFICATE REQUEST", CreateSigningRequest(signatureGenerator));

        public static CertificateRequest LoadSigningRequest(byte[] pkcs10, HashAlgorithmName signerHashAlgorithm, CertificateRequestLoadOptions options = CertificateRequestLoadOptions.Default, RSASignaturePadding signerSignaturePadding = null)
        {
            ArgumentNullException.ThrowIfNull(pkcs10);
            var whole = Der.Read(pkcs10).Parts();
            var p = whole[0].Parts();
            var key = PublicKey.From(p[2]);
            if ((options & CertificateRequestLoadOptions.SkipSignatureValidation) == 0 && Vouch.Check(key, whole[1], whole[0].Whole, whole[2].Bits, out _) != 1)
                throw new CryptographicException("The public key within the PKCS#10 request did not verify the embedded signature.");
            var made = new CertificateRequest(new X500DistinguishedName(p[1].Whole), key, signerHashAlgorithm, signerSignaturePadding);
            for (int i = 3; i < p.Count; i++)
                foreach (Der a in p[i].Parts())
                {
                    var one = a.Parts();
                    string oid = one[0].Oid;
                    if (oid != "1.2.840.113549.1.9.14") { made.OtherRequestAttributes.Add(new AsnEncodedData(new Oid(oid), one[1].Inside().Whole)); continue; }
                    if ((options & CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions) == 0) continue;
                    foreach (Der e in one[1].Inside().Parts())
                    {
                        var x = e.Parts();
                        made.CertificateExtensions.Add(X509Extension.Make(new Oid(x[0].Oid), x[^1].Content, x.Count > 2 && x[1][0] != 0));
                    }
                }
            return made;
        }
        public static CertificateRequest LoadSigningRequest(ReadOnlySpan<byte> pkcs10, HashAlgorithmName signerHashAlgorithm, out int bytesConsumed, CertificateRequestLoadOptions options = CertificateRequestLoadOptions.Default, RSASignaturePadding signerSignaturePadding = null)
        {
            byte[] all = pkcs10.ToArray();
            bytesConsumed = Der.Read(all).End;
            return LoadSigningRequest(all, signerHashAlgorithm, options, signerSignaturePadding);
        }
        public static CertificateRequest LoadSigningRequestPem(string pkcs10Pem, HashAlgorithmName signerHashAlgorithm, CertificateRequestLoadOptions options = CertificateRequestLoadOptions.Default, RSASignaturePadding signerSignaturePadding = null) =>
            LoadSigningRequest(Pem.Find(pkcs10Pem ?? throw new ArgumentNullException(nameof(pkcs10Pem)), "CERTIFICATE REQUEST") ?? Pem.Find(pkcs10Pem, "NEW CERTIFICATE REQUEST") ?? throw new CryptographicException("The input does not contain a PEM with a CERTIFICATE REQUEST label."), signerHashAlgorithm, options, signerSignaturePadding);
        public static CertificateRequest LoadSigningRequestPem(ReadOnlySpan<char> pkcs10Pem, HashAlgorithmName signerHashAlgorithm, CertificateRequestLoadOptions options = CertificateRequestLoadOptions.Default, RSASignaturePadding signerSignaturePadding = null) => LoadSigningRequestPem(pkcs10Pem.ToString(), signerHashAlgorithm, options, signerSignaturePadding);
    }
}
