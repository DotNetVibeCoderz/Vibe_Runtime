using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RustBCL.Secure
{
    /// <summary>The engine in `tls.rs`: a TLS session by its number, signatures
    /// made by a certificate's key, Mozilla's roots, and PKCS #12's ciphers.
    /// "Packed" is byte strings behind one another, each after its length in
    /// four bytes.</summary>
    static class TlsPal
    {
        internal const int Open_ = 1, PeerClosed = 2, Failed = 4, ToSend = 8, ToRead = 16, Partial = 32;

        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Open(string host, int versions, byte[] alpn, byte[] chain, byte[] pkcs8, bool ask);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Step(long session, byte[] wire, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Send(long session, byte[] plain, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Goodbye(long session);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Take(long session);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Plain(long session, int most);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Tell(long session, int what);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern void Free(long session);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern int Check(byte[] spki, byte[] algorithm, byte[] message, byte[] signature);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Roots(byte[] subject);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Pbe(byte[] algorithm, string password, byte[] data, bool encrypt);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Mac(int hash, string password, byte[] salt, int turns, byte[] data);

        internal static byte[] Pack(List<byte[]> parts)
        {
            int n = 0;
            foreach (byte[] p in parts) n += 4 + p.Length;
            var all = new byte[n];
            n = 0;
            foreach (byte[] p in parts)
            {
                for (int i = 0; i < 4; i++) all[n++] = (byte)(p.Length >> i * 8);
                p.CopyTo(all, n);
                n += p.Length;
            }
            return all;
        }

        internal static List<byte[]> Unpack(byte[] all)
        {
            var parts = new List<byte[]>();
            for (int at = 0; at + 4 <= all.Length;)
            {
                int n = all[at] | all[at + 1] << 8 | all[at + 2] << 16 | all[at + 3] << 24;
                parts.Add(all.AsSpan(at + 4, n).ToArray());
                at += 4 + n;
            }
            return parts;
        }
    }

    /// <summary>A certificate taken apart as far as a chain needs it.</summary>
    static class Vouch
    {
        /// <summary>Did the holder of `issuer` sign `of`? 1 yes, 0 no, -1 made in a way nobody
        /// here can check; `weak` when it was over SHA-1 or MD5.</summary>
        internal static int Signed(X509Certificate2 of, X509Certificate2 issuer, out bool weak)
        {
            var whole = Der.Read(of._raw).Parts();
            return Check(issuer.PublicKey, whole[1], whole[0].Whole, whole[2].Bits, out weak);
        }

        internal static int Check(PublicKey key, Der algorithm, byte[] message, byte[] signature, out bool weak)
        {
            var way = algorithm.Parts();
            string oid = way[0].Oid;
            HashAlgorithmName hash = oid switch { "1.2.840.113549.1.1.5" => HashAlgorithmName.SHA1, "1.2.840.113549.1.1.4" => HashAlgorithmName.MD5, _ => default };
            RSASignaturePadding padding = RSASignaturePadding.Pkcs1;
            weak = hash.Name != null;
            if (oid == "1.2.840.113549.1.1.10")
            {
                // PSS says its hash and the length of its salt; written with or without the NULLs.
                string name = "1.3.14.3.2.26";
                int salt = 20;
                if (way.Count > 1)
                    foreach (Der p in way[1].Parts())
                    {
                        if (p.Tag == 0xA0) name = p.Inside().Parts()[0].Oid;
                        if (p.Tag == 0xA2) salt = p.Inside()[0];
                    }
                (hash, int length) = name switch
                {
                    "2.16.840.1.101.3.4.2.1" => (HashAlgorithmName.SHA256, 32), "2.16.840.1.101.3.4.2.2" => (HashAlgorithmName.SHA384, 48), "2.16.840.1.101.3.4.2.3" => (HashAlgorithmName.SHA512, 64),
                    _ => (HashAlgorithmName.SHA1, 20),
                };
                if (salt != length) return -1;
                weak = length == 20;
                padding = RSASignaturePadding.Pss;
            }
            if (hash.Name == null) return TlsPal.Check(key.ExportSubjectPublicKeyInfo(), algorithm.Content, message, signature);
            using RSA rsa = key.GetRSAPublicKey();
            return rsa == null ? 0 : rsa.VerifyData(message, signature, hash, padding) ? 1 : 0;
        }

        internal static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
        internal static bool Alone(X509Certificate2 c) => Same(c.SubjectName.RawData, c.IssuerName.RawData);

        internal static byte[] Extension(X509Certificate2 c, string oid)
        {
            foreach (var e in c.Extensions) if (e.Oid.Value == oid) return e.RawData;
            return null;
        }

        /// <summary>Does the identifier of the issuer's key in one fit the other? Yes where either is silent.</summary>
        internal static bool KeyFits(X509Certificate2 of, X509Certificate2 issuer)
        {
            byte[] a = Extension(of, "2.5.29.35"), s = Extension(issuer, "2.5.29.14");
            if (a == null || s == null) return true;
            foreach (Der d in Der.Read(a).Parts()) if (d.Tag == 0x80) return Same(d.Content, Der.Read(s).Content);
            return true;
        }

        // ---- what an authority may speak for (RFC 5280, 4.2.1.10)

        static bool Within(Der limit, Der name)
        {
            byte[] l = limit.Content, n = name.Content;
            switch (limit.Tag)
            {
                case 0x82:
                case 0x81:
                case 0x86:
                    string want = Encoding.ASCII.GetString(l), has = Encoding.ASCII.GetString(n);
                    if (want.Length == 0) return true;
                    if (limit.Tag == 0x81 && want.IndexOf('@') < 0) has = has.Substring(has.IndexOf('@') + 1);
                    if (string.Equals(has, want, StringComparison.OrdinalIgnoreCase)) return !(limit.Tag != 0x82 && want[0] == '.');
                    return has.EndsWith(want[0] == '.' ? want : "." + want, StringComparison.OrdinalIgnoreCase) && (limit.Tag == 0x82 || want[0] == '.');
                case 0x87:
                    if (l.Length != 2 * n.Length) return false;
                    for (int i = 0; i < n.Length; i++) if ((n[i] & l[n.Length + i]) != (l[i] & l[n.Length + i])) return false;
                    return true;
                case 0xA4:
                    var a = limit.Inside().Parts();
                    var b = name.Inside().Parts();
                    if (a.Count > b.Count) return false;
                    for (int i = 0; i < a.Count; i++) if (!Same(a[i].Whole, b[i].Whole)) return false;
                    return true;
                default: return false;
            }
        }

        internal static X509ChainStatusFlags Named(byte[] limits, X509Certificate2 leaf)
        {
            var names = new List<Der>();
            if (Extension(leaf, "2.5.29.17") is { } alternatives) names.AddRange(Der.Read(alternatives).Parts());
            if (Der.Read(leaf.SubjectName.RawData).Length > 0) names.Add(Der.Read(Der.Make(0xA4, leaf.SubjectName.RawData)));
            foreach (Der side in Der.Read(limits).Parts())
            {
                bool permitted = side.Tag == 0xA0;
                foreach (Der name in names)
                {
                    bool asked = false, inside = false;
                    foreach (Der tree in side.Parts())
                    {
                        Der limit = tree.Inside();
                        if (limit.Tag != name.Tag) continue;
                        asked = true;
                        inside |= Within(limit, name);
                    }
                    if (permitted && asked && !inside) return X509ChainStatusFlags.HasNotPermittedNameConstraint;
                    if (!permitted && inside) return X509ChainStatusFlags.HasExcludedNameConstraint;
                }
            }
            return 0;
        }
    }

    /// <summary>The certificates trusted from the start: Mozilla's, which the runtime carries,
    /// or those of the file `SSL_CERT_FILE` names, as with OpenSSL.</summary>
    static class Trusted
    {
        static List<X509Certificate2> s_file;
        static bool s_looked;

        static List<X509Certificate2> FromFile()
        {
            if (s_looked) return s_file;
            string path = Environment.GetEnvironmentVariable("SSL_CERT_FILE");
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var all = new List<X509Certificate2>();
                foreach (byte[] c in Pem.All(File.ReadAllText(path), "CERTIFICATE")) all.Add(new X509Certificate2(c));
                s_file = all;
            }
            s_looked = true;
            return s_file;
        }

        internal static List<X509Certificate2> Of(byte[] subject)
        {
            var all = new List<X509Certificate2>();
            if (FromFile() is { } file)
            {
                foreach (var c in file) if (subject == null || Vouch.Same(c.SubjectName.RawData, subject)) all.Add(c);
                return all;
            }
            byte[] packed;
            try { packed = TlsPal.Roots(subject); }
            catch (MissingMethodException) { return all; } // a runtime built without the engine
            foreach (byte[] raw in TlsPal.Unpack(packed)) all.Add(new X509Certificate2(raw));
            return all;
        }
    }
}
