// Keys, certificates and TLS, and what a database driver asks of a socket.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace Checked
{

static class SecureChecks
{
    public static void Run()
    {
        Printed.Compare("keys", Crypto, """
            rsa Pkcs1 SHA1 256 True False False
            rsa Pkcs1 SHA256 256 True False False
            rsa Pkcs1 SHA384 256 True False False
            rsa Pkcs1 SHA512 256 True False False
            rsa Pss SHA1 256 True False False
            rsa Pss SHA256 256 True False False
            rsa Pss SHA384 256 True False False
            rsa Pss SHA512 256 True False False
            rsa enc Pkcs1 kebun raya bogor
            rsa enc OaepSHA1 kebun raya bogor
            rsa enc OaepSHA256 kebun raya bogor
            rsa enc OaepSHA512 kebun raya bogor
            CryptographicException
            pkcs8 pem True 2048
            rsa pem True
            public pem True CryptographicException
            encrypted pem Aes256Cbc True
            encrypted pem Aes128Cbc True
            encrypted pem TripleDes3KeyPkcs12 True
            CryptographicException
            xml True
            True RSA RSA
            ec 256 SHA256 64 True 30 True False
            ec 256 SHA384 64 True 30 True False
            ec 256 SHA512 64 True 30 True False
            ec pem True 256 nistP256
            ec pkcs8 True 121 91
            ecdh True True 32
            ec 384 SHA256 96 True 30 True False
            ec 384 SHA384 96 True 30 True False
            ec 384 SHA512 96 True 30 True False
            ec pem True 384 nistP384
            ec pkcs8 True 167 120
            ecdh True True 48
            3des 225D2A93A9B98149217AEF9FC488A27154299FE8A46039D6 64 192
            3des back kebun raya bogor
            aes D97124ACA78AA1FE9F2E33020283FACFE27D64FD22D88D8CA48D3BC7B1C2B08D 128-256/64
            2..40 -----BEGIN A-----|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA|AAAAAAAAAAAAAAAA|-----END A-----
            """);
        Printed.Compare("chains", Chains, """
            good True  daun.kebun.test < Kebun Mid CA < Kebun CA
            no middle False PartialChain daun.kebun.test
            untrusted False UntrustedRoot daun.kebun.test < Kebun Mid CA < Kebun CA[UntrustedRoot]
            allowed True UntrustedRoot daun.kebun.test < Kebun Mid CA < Kebun CA[UntrustedRoot]
            late False NotTimeValid daun.kebun.test
            usage False NotValidForUsage daun.kebun.test[NotValidForUsage] < Kebun Mid CA < Kebun CA
            self True  Kebun CA
            not an authority False InvalidBasicConstraints palsu < daun.kebun.test[InvalidBasicConstraints] < Kebun Mid CA[InvalidBasicConstraints] < Kebun CA
            forged False
            names True True True False False True False
            InvalidOperationException: The certificate already has an associated private key.
            ArgumentException: The provided key does not match the public key for this certificate. (Parameter 'privateKey')
            """);
        Printed.Compare("tls", () => Tls().GetAwaiter().GetResult(), """
            talk server Tls12 alpn=http/1.1 mutual=False remote= target=daun.kebun.test True => True sync end 0
            talk client Tls12 alpn=http/1.1 mutual=False remote=CN=daun.kebun.test target=daun.kebun.test False
            mutual server Tls12 alpn= mutual=True remote=CN=tamu target=x.taman.test True
            mutual client Tls12 alpn= mutual=True remote=CN=daun.kebun.test target=x.taman.test False
            wrong name AuthenticationException: The remote certificate is invalid according to the validation procedure: RemoteCertificateNameMismatch
            untrusted AuthenticationException: The remote certificate is invalid because of errors in the certificate chain: PartialChain
            """);
        Printed.Compare("sockets and pem", Sockets, """
            0 1 0
            0 True
            1 True
            ArgumentNullException
            0
            True KEBUN AQID 3 3..49
            38
            """);
    }

    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    static string Try(Func<string> f) { try { return f(); } catch (Exception e) { return e.GetType().Name + ": " + e.Message + (e.InnerException is { } i ? " <- " + i.GetType().Name : ""); } }
    static readonly DateTimeOffset From = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), To = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    static (X509Certificate2 Ca, X509Certificate2 Mid, X509Certificate2 Leaf, X509Certificate2 Client) Family(bool ec)
    {
        CertificateRequest Ask(string name, out AsymmetricAlgorithm key)
        {
            if (ec) { var k = ECDsa.Create(name.Contains("CA") ? ECCurve.NamedCurves.nistP384 : ECCurve.NamedCurves.nistP256); key = k; return new CertificateRequest(name, k, HashAlgorithmName.SHA256); }
            var r = RSA.Create(2048); key = r; return new CertificateRequest(name, r, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        X509Certificate2 With(X509Certificate2 c, AsymmetricAlgorithm k) => k is RSA r ? c.CopyWithPrivateKey(r) : c.CopyWithPrivateKey((ECDsa)k);
        var ca = Ask("CN=Kebun CA, O=Gravicode, C=ID", out _);
        ca.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        ca.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        ca.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(ca.PublicKey, false));
        var top = ca.CreateSelfSigned(From, To);
        var mid = Ask("CN=Kebun Mid CA", out var midKey);
        mid.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        mid.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(mid.PublicKey, false));
        mid.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier((X509SubjectKeyIdentifierExtension)ca.CertificateExtensions[2]));
        var middle = With(mid.Create(top, From, To, new byte[] { 2, 3, 4 }), midKey);
        var leaf = Ask("CN=daun.kebun.test", out var leafKey);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("daun.kebun.test"); san.AddDnsName("*.taman.test"); san.AddIpAddress(IPAddress.Loopback);
        leaf.CertificateExtensions.Add(san.Build());
        leaf.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        leaf.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        var bottom = With(leaf.Create(middle, From, To, new byte[] { 0x81, 7 }), leafKey);
        var client = Ask("CN=tamu", out var clientKey);
        client.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.2") }, false));
        return (top, middle, bottom, With(client.Create(top, From, To, new byte[] { 9 }), clientKey));
    }

    static void Crypto()
    {
        using var rsa = RSA.Create(2048);
        byte[] data = B("kebun raya bogor");
        foreach (var pad in new[] { RSASignaturePadding.Pkcs1, RSASignaturePadding.Pss })
            foreach (var h in new[] { HashAlgorithmName.SHA1, HashAlgorithmName.SHA256, HashAlgorithmName.SHA384, HashAlgorithmName.SHA512 })
            {
                byte[] s = rsa.SignData(data, h, pad);
                bool good = rsa.VerifyData(data, s, h, pad), other = rsa.VerifyData(B("lain"), s, h, pad);
                s[5] ^= 1;
                Printed.Say($"rsa {pad} {h.Name} {s.Length} {good} {other} {rsa.VerifyData(data, s, h, pad)}");
            }
        foreach (var pad in new[] { RSAEncryptionPadding.Pkcs1, RSAEncryptionPadding.OaepSHA1, RSAEncryptionPadding.OaepSHA256, RSAEncryptionPadding.OaepSHA512 })
            Printed.Say($"rsa enc {pad} {Encoding.UTF8.GetString(rsa.Decrypt(rsa.Encrypt(data, pad), pad))}");
        Printed.Say(Try(() => { rsa.Encrypt(new byte[300], RSAEncryptionPadding.Pkcs1); return "long?"; }).Split(':')[0]);
        using var again = RSA.Create();
        again.ImportFromPem(rsa.ExportPkcs8PrivateKeyPem());
        Printed.Say("pkcs8 pem " + again.ExportRSAPrivateKey().AsSpan().SequenceEqual(rsa.ExportRSAPrivateKey()) + " " + again.KeySize);
        again.ImportFromPem(rsa.ExportRSAPrivateKeyPem()); Printed.Say("rsa pem " + again.ExportPkcs8PrivateKey().AsSpan().SequenceEqual(rsa.ExportPkcs8PrivateKey()));
        again.ImportFromPem(rsa.ExportSubjectPublicKeyInfoPem()); Printed.Say("public pem " + again.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(rsa.ExportSubjectPublicKeyInfo()) + " " + Try(() => again.ExportRSAPrivateKey().Length + "").Split(':')[0].Replace("WindowsCryptographicException", "CryptographicException"));
        foreach (var way in new[] { new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000), new PbeParameters(PbeEncryptionAlgorithm.Aes128Cbc, HashAlgorithmName.SHA1, 1000), new PbeParameters(PbeEncryptionAlgorithm.TripleDes3KeyPkcs12, HashAlgorithmName.SHA1, 1000) })
        {
            again.ImportFromEncryptedPem(rsa.ExportEncryptedPkcs8PrivateKeyPem("rahasia", way), "rahasia");
            Printed.Say("encrypted pem " + way.EncryptionAlgorithm + " " + again.ExportRSAPrivateKey().AsSpan().SequenceEqual(rsa.ExportRSAPrivateKey()));
        }
        Printed.Say(Try(() => { again.ImportFromEncryptedPem(rsa.ExportEncryptedPkcs8PrivateKeyPem("rahasia", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)), "salah"); return "?"; }).Split(':')[0].Replace("WindowsCryptographicException", "CryptographicException"));
        again.FromXmlString(rsa.ToXmlString(true)); Printed.Say("xml " + again.ExportRSAPrivateKey().AsSpan().SequenceEqual(rsa.ExportRSAPrivateKey()));
        Printed.Say(string.Join(" ", rsa.LegalKeySizes.Select(k => k.MinSize > 0)) + " " + rsa.KeyExchangeAlgorithm + " " + rsa.SignatureAlgorithm);

        foreach (var curve in new[] { ECCurve.NamedCurves.nistP256, ECCurve.NamedCurves.nistP384 })
        {
            using var ec = ECDsa.Create(curve);
            foreach (var h in new[] { HashAlgorithmName.SHA256, HashAlgorithmName.SHA384, HashAlgorithmName.SHA512 })
            {
                byte[] s = ec.SignData(data, h), d = ec.SignData(data, h, DSASignatureFormat.Rfc3279DerSequence);
                Printed.Say($"ec {ec.KeySize} {h.Name} {s.Length} {ec.VerifyData(data, s, h)} {d[0]:x} {ec.VerifyData(data, d, h, DSASignatureFormat.Rfc3279DerSequence)} {ec.VerifyData(B("lain"), s, h)}");
            }
            using var two = ECDsa.Create();
            two.ImportFromPem(ec.ExportECPrivateKeyPem()); Printed.Say("ec pem " + two.ExportPkcs8PrivateKey().AsSpan().SequenceEqual(ec.ExportPkcs8PrivateKey()) + " " + two.KeySize + " " + two.ExportParameters(false).Curve.Oid.FriendlyName);
            two.ImportPkcs8PrivateKey(ec.ExportPkcs8PrivateKey(), out int read); Printed.Say("ec pkcs8 " + (read == ec.ExportPkcs8PrivateKey().Length) + " " + two.ExportECPrivateKey().Length + " " + ec.ExportSubjectPublicKeyInfo().Length);
            using ECDiffieHellman x = ECDiffieHellman.Create(curve), y = ECDiffieHellman.Create(curve);
            Printed.Say("ecdh " + x.DeriveKeyMaterial(y.PublicKey).AsSpan().SequenceEqual(y.DeriveKeyMaterial(x.PublicKey)) + " " + x.DeriveKeyFromHmac(y.PublicKey, HashAlgorithmName.SHA256, B("k")).AsSpan().SequenceEqual(y.DeriveKeyFromHmac(x.PublicKey, HashAlgorithmName.SHA256, B("k"))) + " " + x.DeriveRawSecretAgreement(y.PublicKey).Length);
        }
        using var des = TripleDES.Create();
        des.Key = Convert.FromHexString("0123456789ABCDEF23456789ABCDEF01456789ABCDEF0123"); des.IV = new byte[8];
        Printed.Say("3des " + Convert.ToHexString(des.EncryptCbc(data, des.IV)) + " " + des.BlockSize + " " + des.KeySize);
        using var enc = des.CreateEncryptor(); byte[] sealed_ = enc.TransformFinalBlock(data, 0, data.Length);
        using var dec = des.CreateDecryptor(); Printed.Say("3des back " + Encoding.UTF8.GetString(dec.TransformFinalBlock(sealed_, 0, sealed_.Length)));
        using var aes = Aes.Create(); aes.Key = new byte[32]; Printed.Say("aes " + Convert.ToHexString(aes.EncryptCbc(data, new byte[16])) + " " + string.Join(",", aes.LegalKeySizes.Select(k => k.MinSize + "-" + k.MaxSize + "/" + k.SkipSize)));
        Printed.Say(PemEncoding.Find("x\n-----BEGIN A-----\nAAEC\n-----END A-----\n").Location + " " + PemEncoding.WriteString("A", new byte[60]).Replace("\n", "|"));
    }

    static void Chains()
    {
        var (ca, mid, leaf, client) = Family(true);
        string Look(X509Certificate2 c, Action<X509ChainPolicy> set)
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            set(chain.ChainPolicy);
            return chain.Build(c) + " " + string.Join("|", chain.ChainStatus.Select(s => s.Status).Order()) + " " + string.Join(" < ", chain.ChainElements.Select(e => e.Certificate.GetNameInfo(X509NameType.SimpleName, false) + string.Concat(e.ChainElementStatus.Select(s => "[" + s.Status + "]"))));
        }
        Printed.Say("good " + Look(leaf, p => { p.CustomTrustStore.Add(ca); p.ExtraStore.Add(mid); }));
        // Which certificate a status is shown on differs between .NET on Windows and on Linux.
        Printed.Say("no middle " + Look(leaf, p => p.CustomTrustStore.Add(ca)).Split('[')[0]);
        Printed.Say("untrusted " + Look(leaf, p => { p.ExtraStore.Add(ca); p.ExtraStore.Add(mid); }));
        Printed.Say("allowed " + Look(leaf, p => { p.ExtraStore.Add(ca); p.ExtraStore.Add(mid); p.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority; }));
        Printed.Say("late " + Look(leaf, p => { p.CustomTrustStore.Add(ca); p.ExtraStore.Add(mid); p.VerificationTime = new DateTime(2031, 1, 1); }).Split('[')[0]);
        Printed.Say("usage " + Look(leaf, p => { p.CustomTrustStore.Add(ca); p.ExtraStore.Add(mid); p.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.2")); }));
        Printed.Say("self " + Look(ca, p => p.CustomTrustStore.Add(ca)));
        // a leaf signing another
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var bad = new CertificateRequest("CN=palsu", k, HashAlgorithmName.SHA256).Create(leaf.SubjectName, X509SignatureGenerator.CreateForECDsa(leaf.GetECDsaPrivateKey()), From, To, new byte[] { 1 });
        Printed.Say("not an authority " + Look(bad, p => { p.CustomTrustStore.Add(ca); p.ExtraStore.Add(mid); p.ExtraStore.Add(leaf); }));
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged = new CertificateRequest("CN=palsu", k, HashAlgorithmName.SHA256).Create(ca.SubjectName, X509SignatureGenerator.CreateForECDsa(other), From, To, new byte[] { 1 });
        Printed.Say("forged " + Look(forged, p => p.CustomTrustStore.Add(ca)).Split(' ')[0]);
        Printed.Say("names " + string.Join(" ", new[] { "daun.kebun.test", "DAUN.kebun.test", "x.taman.test", "x.y.taman.test", "taman.test", "127.0.0.1", "127.0.0.2" }.Select(h => leaf.MatchesHostname(h))));
        Printed.Say(Try(() => leaf.CopyWithPrivateKey(k).Subject));
        Printed.Say(Try(() => new X509Certificate2(leaf.RawData).CopyWithPrivateKey(k).Subject));
    }

    static async Task<(string Server, string Client)> Talk(SslServerAuthenticationOptions so, SslClientAuthenticationOptions co, Func<SslStream, SslStream, Task<string>> then = null, ServerOptionsSelectionCallback choose = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var c = new TcpClient(); var connecting = c.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var s = await listener.AcceptTcpClientAsync(); await connecting; listener.Stop();
        using SslStream ss = new(s.GetStream()), cs = new(c.GetStream());
        string Tell(SslStream x) => $"{x.SslProtocol} alpn={x.NegotiatedApplicationProtocol} mutual={x.IsMutuallyAuthenticated} remote={x.RemoteCertificate?.Subject} target={x.TargetHostName} {x.IsServer}";
        async Task<string> Side(SslStream x, Task t) { try { await t; return Tell(x); } catch (Exception e) { x.Dispose(); return e.GetType().Name + ": " + e.Message; } }
        var server = Side(ss, choose != null ? ss.AuthenticateAsServerAsync(choose, null) : ss.AuthenticateAsServerAsync(so)); var client = Side(cs, cs.AuthenticateAsClientAsync(co));
        var said = (await server, await client);
        if (then != null && ss.IsAuthenticated && cs.IsAuthenticated) said.Item1 += " => " + await then(ss, cs);
        return said;
    }

    static async Task Tls()
    {
        var (ca, mid, leaf, client) = Family(true);
        // schannel wants keys that live in a file
        leaf = new X509Certificate2(leaf.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.Exportable);
        client = new X509Certificate2(client.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.Exportable);
        var trust = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        trust.CustomTrustStore.Add(ca); trust.ExtraStore.Add(mid);
        async Task<string> Echo(SslStream s, SslStream c)
        {
            byte[] big = new byte[100_000]; new Random(5).NextBytes(big);
            Task send = c.WriteAsync(big).AsTask(); byte[] got = new byte[big.Length]; await s.ReadExactlyAsync(got); await send;
            c.Write(B("sync")); byte[] small = new byte[4]; int n = 0; while (n < 4) n += s.Read(small, n, 4 - n);
            await c.ShutdownAsync(); int end = await s.ReadAsync(small);
            return got.AsSpan().SequenceEqual(big) + " " + Encoding.UTF8.GetString(small) + " end " + end;
        }
        void Both(string name, (string Server, string Client) said) { Printed.Say(name + " server " + said.Server); Printed.Say(name + " client " + said.Client); }
        Both("talk", await Talk(new() { ServerCertificate = leaf, EnabledSslProtocols = SslProtocols.Tls12, ApplicationProtocols = new() { SslApplicationProtocol.Http2, SslApplicationProtocol.Http11 } }, new() { TargetHost = "daun.kebun.test", CertificateChainPolicy = trust, EnabledSslProtocols = SslProtocols.Tls12, ApplicationProtocols = new() { SslApplicationProtocol.Http11 } }, Echo));
        Both("mutual", await Talk(new() { ServerCertificate = leaf, EnabledSslProtocols = SslProtocols.Tls12, ClientCertificateRequired = true, RemoteCertificateValidationCallback = (_, c, _, _) => c?.Subject == "CN=tamu" }, new() { TargetHost = "x.taman.test", CertificateChainPolicy = trust, ClientCertificates = new() { client } }));
        Printed.Say("wrong name " + (await Talk(new() { ServerCertificate = leaf, EnabledSslProtocols = SslProtocols.Tls12 }, new() { TargetHost = "lain.test", CertificateChainPolicy = trust })).Client);
        Printed.Say("untrusted " + (await Talk(new() { ServerCertificate = leaf, EnabledSslProtocols = SslProtocols.Tls12 }, new() { TargetHost = "daun.kebun.test" })).Client);
    }

    static void Sockets()
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0)); listener.Listen();
        using var one = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        one.Connect(listener.LocalEndPoint);
        using Socket other = listener.Accept();
        List<Socket> read = new() { one }, write = new() { one }, error = new() { one };
        Socket.Select(read, write, error, 0);
        Printed.Say(read.Count + " " + write.Count + " " + error.Count);
        read.Add(one); read.Add(other);
        long t = Environment.TickCount64;
        Socket.Select(read, null, null, 60_000);
        Printed.Say(read.Count + " " + (Environment.TickCount64 - t >= 40));
        other.Send(new byte[] { 1 }); read.Add(other); read.Add(one);
        Socket.Select(read, null, null, TimeSpan.FromSeconds(5));
        Printed.Say(read.Count + " " + (read[0] == one));
        Printed.Say(Try(() => { Socket.Select(null, null, new List<Socket>(), 0); return "?"; }).Split(':')[0]);
        Printed.Say((int)one.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error));
        byte[] pem = B("é\n" + PemEncoding.WriteString("KEBUN", new byte[] { 1, 2, 3 }));
        Printed.Say(PemEncoding.TryFindUtf8(pem, out PemFields f) + " " + Encoding.UTF8.GetString(pem[f.Label]) + " " + Encoding.UTF8.GetString(pem[f.Base64Data]) + " " + f.DecodedDataLength + " " + f.Location);
        Printed.Say(PemEncoding.WriteUtf8("A"u8, new byte[] { 9 }).Length);
    }
}

}
