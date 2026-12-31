using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Conformance;

// Milestone 8.8: what an embedder's apps reached for and RustBCL lacked --
// System.Net.Sockets (RustBCL.Net over Host::socket), System.Security.
// Cryptography (RustBCL.Security over rustclr-crypto), Span -> ReadOnlySpan,
// in-place string searches from a start index, Assembly.Load of a loaded name.
static partial class Program
{
    static string HexOf(byte[] b)
    {
        var sb = new StringBuilder();
        foreach (var x in b) sb.Append(x.ToString("x2"));
        return sb.ToString();
    }

    static void EmbedderGapChecks()
    {
        // ---- sockets ----
        CheckStr("IPAddress.Parse round trip (v4, v6 compressed)",
            IPAddress.Parse("10.0.2.15") + "|" + IPAddress.Parse("2001:0db8:0:0:0:0:0:1"), "10.0.2.15|2001:db8::1");
        CheckStr("IPEndPoint.ToString", new IPEndPoint(IPAddress.Loopback, 8080).ToString(), "127.0.0.1:8080");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = new Thread(() =>
        {
            using var c = listener.AcceptTcpClient();
            var s = c.GetStream();
            var buf = new byte[64];
            int n = s.Read(buf, 0, buf.Length);
            s.Write(buf, 0, n);
        });
        server.Start();
        string echoed;
        using (var client = new TcpClient())
        {
            client.Connect(IPAddress.Loopback, port);
            var s = client.GetStream();
            var msg = Encoding.ASCII.GetBytes("kebun raya");
            s.Write(msg, 0, msg.Length);
            var back = new byte[64];
            int got = 0;
            while (got < msg.Length) { int n = s.Read(back, got, back.Length - got); if (n == 0) break; got += n; }
            echoed = Encoding.ASCII.GetString(back, 0, got);
        }
        server.Join();
        listener.Stop();
        CheckStr("TcpListener + TcpClient echo over loopback", echoed, "kebun raya");
        using (var a = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var b = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            var to = (IPEndPoint)b.Client.LocalEndPoint!;
            a.Send(new byte[] { 1, 2, 3 }, 3, to);
            var from = new IPEndPoint(IPAddress.Any, 0);
            CheckStr("UdpClient datagram", string.Join(",", b.Receive(ref from)), "1,2,3");
        }
        try { new TcpClient().Connect(IPAddress.Loopback, 1); Check("refused connect throws", false); }
        catch (SocketException e) { Check("refused connect throws SocketException", e.SocketErrorCode == SocketError.ConnectionRefused); }

        // ---- cryptography ----
        var abc = Encoding.ASCII.GetBytes("abc");
        CheckStr("SHA1.HashData", HexOf(SHA1.HashData(abc)), "a9993e364706816aba3e25717850c26c9cd0d89d");
        CheckStr("SHA256.HashData", HexOf(SHA256.HashData(abc)), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        using (var file = new System.IO.MemoryStream(abc))
            CheckStr("SHA256.HashDataAsync", HexOf(SHA256.HashDataAsync(file).AsTask().GetAwaiter().GetResult())[..8] + "|" + SHA256.HashDataAsync(file, new System.Threading.CancellationToken(true)).AsTask().IsCanceled, "ba7816bf|True");
        CheckStr("MD5.HashData", HexOf(MD5.HashData(abc)), "900150983cd24fb0d6963f7d28e17f72");
        CheckStr("HMACSHA256.HashData", HexOf(HMACSHA256.HashData(Encoding.ASCII.GetBytes("Jefe"), Encoding.ASCII.GetBytes("what do ya want for nothing?"))),
            "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843");
        CheckStr("Rfc2898DeriveBytes.Pbkdf2", HexOf(Rfc2898DeriveBytes.Pbkdf2("password", Encoding.ASCII.GetBytes("salt"), 2, HashAlgorithmName.SHA1, 20)),
            "ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957");
        using (var aes = Aes.Create())
        {
            aes.Key = new byte[16];
            var iv = new byte[16];
            var plain = Encoding.UTF8.GetBytes("tiga puluh tujuh byte, kurang lebih.");
            Check("AES-CBC PKCS7 round trip", Encoding.UTF8.GetString(aes.DecryptCbc(aes.EncryptCbc(plain, iv), iv)) == "tiga puluh tujuh byte, kurang lebih.");
        }
        using (var gcm = new AesGcm(new byte[16], 16))
        {
            var nonce = new byte[12]; var p = new byte[] { 9, 8, 7 }; var c = new byte[3]; var t = new byte[16]; var back = new byte[3];
            gcm.Encrypt(nonce, p, c, t);
            gcm.Decrypt(nonce.AsSpan(), c.AsSpan(), t.AsSpan(), back.AsSpan());
            CheckStr("AesGcm round trip (span overload)", string.Join(",", back), "9,8,7");
        }
        using (var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var msg = Encoding.UTF8.GetBytes("kebun raya bogor");
            var sig = ec.SignData(msg, HashAlgorithmName.SHA256);
            var pub = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = ec.ExportParameters(false).Q });
            Check("ECDsa P-256 sign + verify with the exported public key",
                sig.Length == 64 && pub.VerifyData(msg, sig, HashAlgorithmName.SHA256) && !pub.VerifyData(Encoding.UTF8.GetBytes("lain"), sig, HashAlgorithmName.SHA256));
        }
        using (var rsa = RSA.Create())
        {
            rsa.ImportParameters(new RSAParameters
            {
                Modulus = Convert.FromHexString("e87cbf244f4ce04f71fff18b772f3348d90df817a3cb18b7693132df4bd01c139c1b631ee09dda310686a8e4459cad221c976eb6722686611836cf3ba644b0e519dc8eb7418d15b820b38224c9b9a63f07145a6799e4025993188328d6d3e4dda9337e2fc020120f9cba253269bafa0efec316c939c1eb36de7572865471d753"),
                Exponent = new byte[] { 1, 0, 1 },
            });
            var sig = Convert.FromHexString("4397b3c1d8db30b32356ba2aeed3888028d1c63792dedfddaeae57df8ee5337ff36a6fdd11a4122efc4f72fcbbcb38806a398c94cb31e9b5f64a5c6b525de8ae0b39d3993ef286409936393c28b943fe51367988f771b71b2b17a7cf767f8d48870ff39ec4114de06421b4cecb683adacacc52c9c79b510c677871baa2b870fe");
            Check("RSA PKCS#1 v1.5 SHA-256 verify (signature by Python cryptography)",
                rsa.KeySize == 1024
                && rsa.VerifyData(Encoding.UTF8.GetBytes("Buitenzorg"), sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                && !rsa.VerifyData(Encoding.UTF8.GetBytes("buitenzorg"), sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        var r = RandomNumberGenerator.GetBytes(16);
        Check("RandomNumberGenerator gives bytes", r.Length == 16 && Array.Exists(r, x => x != 0));

        // ---- spans, strings, reflection ----
        Span<byte> span = new byte[] { 1, 2, 3 };
        ReadOnlySpan<byte> ro = span;
        Check("Span<T> converts to ReadOnlySpan<T>", ro.Length == 3 && ro[2] == 3);
        var big = new string('a', 20000) + "kebun" + new string('b', 20000) + "kebun";
        int hits = 0, at = -1;
        while ((at = big.IndexOf('k', at + 1)) >= 0) hits++;
        CheckStr("IndexOf(char, start) walks a long string", hits + "|" + big.IndexOf("kebun", 20001) + "|" + big.IndexOf('k', 10, 5),
            "2|40005|-1");
        Check("Contains / StartsWith / EndsWith on a long string", big.Contains("bkebun") && big.StartsWith("aaa") && big.EndsWith("bkebun"));
        var self = typeof(Program).Assembly.GetName().Name!;
        Check("Assembly.Load of a loaded assembly", Assembly.Load(self).GetName().Name == self);
    }
}
