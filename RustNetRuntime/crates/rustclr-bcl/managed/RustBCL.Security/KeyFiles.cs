using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace System.Security.Cryptography
{
    /// <summary>The public-key algorithms (rustclr-bcl `publickey.rs`). An RSA
    /// key is its PKCS #1 encoding, a curve's point `04 X Y`, a curve is named by
    /// its bits. Null means no.</summary>
    internal static class KeyPal
    {
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] RsaNew(int bits);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] RsaSign(byte[] key, int alg, byte[] hash, bool pss);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool RsaCheck(byte[] key, int alg, byte[] hash, byte[] signature, bool pss);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] RsaEncrypt(byte[] key, byte[] data, int padding);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] RsaDecrypt(byte[] key, byte[] data, int padding);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcNew(int bits);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcPublic(int bits, byte[] d);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcSign(int bits, byte[] d, byte[] hash);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool EcCheck(int bits, byte[] q, byte[] hash, byte[] signature);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcShared(int bits, byte[] d, byte[] q);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Pbe(byte[] algorithm, string password, byte[] data, bool encrypt);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Des3(byte[] key, byte[] iv, byte[] data, int mode, bool encrypt);
    }

    /// <summary>DER, as far as keys need it.</summary>
    internal readonly struct Asn
    {
        readonly byte[] _all;
        readonly int _start, _at;
        internal readonly int Tag, Length;

        Asn(byte[] all, int start, int at, int length) { _all = all; _start = start; _at = at; Length = length; Tag = all[start]; }

        internal static CryptographicException Bad() => new CryptographicException("ASN1 corrupted data.");
        internal static Asn Read(byte[] all) => Read(all, 0, all.Length);

        /// <summary>The first element of what is given, and how long it is.</summary>
        internal static Asn Read(ReadOnlySpan<byte> all, out int length)
        {
            Asn a = Read(CryptoPal.Copy(all));
            length = a.End;
            return a;
        }

        static Asn Read(byte[] all, int start, int end)
        {
            if (start + 2 > end) throw Bad();
            int at = start + 1, n = all[at++];
            if (n >= 0x80)
            {
                int bytes = n & 0x7F;
                if (bytes == 0 || bytes > 4 || at + bytes > end) throw Bad();
                for (n = 0; bytes > 0; bytes--) n = n << 8 | all[at++];
            }
            if (n < 0 || n > end - at) throw Bad();
            return new Asn(all, start, at, n);
        }

        int End => _at + Length;
        internal byte[] Content { get { var c = new byte[Length]; Array.Copy(_all, _at, c, 0, Length); return c; } }
        internal byte[] Whole { get { var c = new byte[End - _start]; Array.Copy(_all, _start, c, 0, c.Length); return c; } }
        internal byte[] Bits { get { if (Length == 0) throw Bad(); var c = new byte[Length - 1]; Array.Copy(_all, _at + 1, c, 0, c.Length); return c; } }

        /// <summary>A number without its sign's zero.</summary>
        internal byte[] Number
        {
            get
            {
                if (Tag != 2) throw Bad();
                byte[] c = Content;
                return c.Length > 1 && c[0] == 0 ? c.AsSpan(1).ToArray() : c;
            }
        }

        internal List<Asn> Parts(int tag = 0x30)
        {
            if (Tag != tag) throw Bad();
            var parts = new List<Asn>();
            for (int at = _at; at < End;) { Asn d = Read(_all, at, End); parts.Add(d); at = d.End; }
            return parts;
        }

        internal bool Is(byte[] oid) => Tag == 6 && Content.AsSpan().SequenceEqual(oid);

        // ---- writing

        internal static byte[] Make(int tag, params byte[][] parts)
        {
            int n = 0;
            foreach (var p in parts) n += p.Length;
            int more = n < 0x80 ? 0 : n < 0x100 ? 1 : n < 0x10000 ? 2 : 3;
            var made = new byte[2 + more + n];
            made[0] = (byte)tag;
            made[1] = (byte)(more == 0 ? n : 0x80 | more);
            for (int i = 0; i < more; i++) made[2 + i] = (byte)(n >> 8 * (more - 1 - i));
            int at = 2 + more;
            foreach (var p in parts) { Array.Copy(p, 0, made, at, p.Length); at += p.Length; }
            return made;
        }

        internal static byte[] Sequence(params byte[][] parts) => Make(0x30, parts);
        internal static byte[] Octets(params byte[][] parts) => Make(4, parts);
        internal static byte[] BitString(params byte[][] parts)
        {
            var all = new byte[parts.Length + 1][];
            all[0] = new byte[1];
            Array.Copy(parts, 0, all, 1, parts.Length);
            return Make(3, all);
        }

        /// <summary>A number that is never negative.</summary>
        internal static byte[] Integer(byte[] n)
        {
            int at = 0;
            while (at < n.Length - 1 && n[at] == 0) at++;
            byte[] body = n.AsSpan(at).ToArray();
            return body.Length == 0 ? Make(2, new byte[1]) : body[0] >= 0x80 ? Make(2, new byte[1], body) : Make(2, body);
        }

        internal static byte[] Integer(int n) => Integer(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n });

        internal static readonly byte[] Null = { 5, 0 };
        internal static readonly byte[] Rsa = { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 1, 1 };
        internal static readonly byte[] Ec = { 0x2A, 0x86, 0x48, 0xCE, 0x3D, 2, 1 };
        internal static readonly byte[] P256 = { 0x2A, 0x86, 0x48, 0xCE, 0x3D, 3, 1, 7 };
        internal static readonly byte[] P384 = { 0x2B, 0x81, 4, 0, 0x22 };
        internal static readonly byte[] P521 = { 0x2B, 0x81, 4, 0, 0x23 };
    }

    public enum PbeEncryptionAlgorithm { Unknown = 0, Aes128Cbc = 1, Aes192Cbc = 2, Aes256Cbc = 3, TripleDes3KeyPkcs12 = 4 }

    public sealed class PbeParameters
    {
        public PbeParameters(PbeEncryptionAlgorithm encryptionAlgorithm, HashAlgorithmName hashAlgorithm, int iterationCount)
        {
            if (iterationCount < 1) throw new ArgumentOutOfRangeException(nameof(iterationCount), "Positive number required.");
            (EncryptionAlgorithm, HashAlgorithm, IterationCount) = (encryptionAlgorithm, hashAlgorithm, iterationCount);
        }
        public PbeEncryptionAlgorithm EncryptionAlgorithm { get; }
        public HashAlgorithmName HashAlgorithm { get; }
        public int IterationCount { get; }

        /// <summary>The AlgorithmIdentifier of these choices, with a fresh salt.</summary>
        internal byte[] Algorithm()
        {
            byte[] salt = RandomNumberGenerator.GetBytes(EncryptionAlgorithm == PbeEncryptionAlgorithm.TripleDes3KeyPkcs12 ? 8 : 16);
            if (EncryptionAlgorithm == PbeEncryptionAlgorithm.TripleDes3KeyPkcs12)
            {
                if (HashAlgorithm != HashAlgorithmName.SHA1) throw new CryptographicException("The algorithm and the hash do not go together.");
                return Asn.Sequence(Asn.Make(6, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 12, 1, 3 }), Asn.Sequence(Asn.Octets(salt), Asn.Integer(IterationCount)));
            }
            byte aes = EncryptionAlgorithm switch
            {
                PbeEncryptionAlgorithm.Aes128Cbc => 2,
                PbeEncryptionAlgorithm.Aes192Cbc => 22,
                PbeEncryptionAlgorithm.Aes256Cbc => 42,
                _ => throw new CryptographicException("'" + EncryptionAlgorithm + "' is not a known algorithm."),
            };
            byte prf = HashAlgorithm.Name switch { "SHA1" => 7, "SHA256" => 9, "SHA384" => 10, "SHA512" => 11, _ => throw new CryptographicException("'" + HashAlgorithm.Name + "' is not a known hash algorithm.") };
            return Asn.Sequence(
                Asn.Make(6, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 5, 13 }),
                Asn.Sequence(
                    Asn.Sequence(
                        Asn.Make(6, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 5, 12 }),
                        Asn.Sequence(Asn.Octets(salt), Asn.Integer(IterationCount), Asn.Sequence(Asn.Make(6, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 2, prf }), Asn.Null))),
                    Asn.Sequence(Asn.Make(6, new byte[] { 0x60, 0x86, 0x48, 1, 0x65, 3, 4, 1, aes }), Asn.Octets(RandomNumberGenerator.GetBytes(16)))));
        }
    }

    public readonly struct PemFields
    {
        internal PemFields(Range label, Range base64data, Range location, int length) { Label = label; Base64Data = base64data; Location = location; DecodedDataLength = length; }
        public Range Location { get; }
        public Range Label { get; }
        public Range Base64Data { get; }
        public int DecodedDataLength { get; }
    }

    public static class PemEncoding
    {
        const string Head = "-----BEGIN ", Tail = "-----END ", Dashes = "-----";

        public static PemFields Find(ReadOnlySpan<char> pemData) => TryFind(pemData, out var fields) ? fields : throw new ArgumentException("No PEM encoded data found.", nameof(pemData));

        public static bool TryFind(ReadOnlySpan<char> pemData, out PemFields fields)
        {
            bool found = Next(pemData.ToString(), 0, out fields);
            return found;
        }

        // The places are the same: what is not ASCII is in no block.
        public static PemFields FindUtf8(ReadOnlySpan<byte> pemData) => TryFindUtf8(pemData, out var fields) ? fields : throw new ArgumentException("No PEM encoded data found.", nameof(pemData));
        public static bool TryFindUtf8(ReadOnlySpan<byte> pemData, out PemFields fields) => Next(Encoding.Latin1.GetString(pemData), 0, out fields);
        public static byte[] WriteUtf8(ReadOnlySpan<byte> utf8Label, ReadOnlySpan<byte> data) => Encoding.UTF8.GetBytes(WriteString(Encoding.UTF8.GetString(utf8Label), data));
        public static bool TryWriteUtf8(ReadOnlySpan<byte> utf8Label, ReadOnlySpan<byte> data, Span<byte> destination, out int bytesWritten)
        {
            byte[] b = WriteUtf8(utf8Label, data);
            bool fits = b.AsSpan().TryCopyTo(destination);
            bytesWritten = fits ? b.Length : 0;
            return fits;
        }

        /// <summary>The first block of the text from there on that is one.</summary>
        internal static bool Next(string s, int from, out PemFields fields)
        {
            fields = default;
            for (int at = from; (at = s.IndexOf(Head, at, StringComparison.Ordinal)) >= 0; at++)
            {
                if (at > 0 && !char.IsWhiteSpace(s[at - 1])) continue;
                int label = at + Head.Length, end = s.IndexOf(Dashes, label, StringComparison.Ordinal);
                if (end < 0) return false;
                string name = s.Substring(label, end - label);
                if (name.IndexOf('\n') >= 0) continue;
                string tail = Tail + name + Dashes;
                int data = end + Dashes.Length, stop = s.IndexOf(tail, data, StringComparison.Ordinal);
                if (stop < 0) continue;
                int first = data, last = stop, chars = 0, pad = 0;
                while (first < last && char.IsWhiteSpace(s[first])) first++;
                while (last > first && char.IsWhiteSpace(s[last - 1])) last--;
                bool good = true;
                for (int i = first; i < last && good; i++)
                {
                    char c = s[i];
                    if (char.IsWhiteSpace(c)) continue;
                    if (c == '=') pad++;
                    else good = pad == 0 && (char.IsAsciiLetterOrDigit(c) || c == '+' || c == '/');
                    chars++;
                }
                if (!good || pad > 2 || chars % 4 != 0) continue;
                fields = new PemFields(label..end, first..last, at..(stop + tail.Length), chars / 4 * 3 - pad);
                return true;
            }
            return false;
        }

        public static int GetEncodedSize(int labelLength, int dataLength)
        {
            int chars = (dataLength + 2) / 3 * 4, lines = (chars + 63) / 64;
            return Head.Length + Tail.Length + 2 * (Dashes.Length + labelLength) + 1 + chars + lines;
        }

        public static string WriteString(ReadOnlySpan<char> label, ReadOnlySpan<byte> data)
        {
            string name = label.ToString(), body = Convert.ToBase64String(CryptoPal.Copy(data));
            var s = new StringBuilder(Head).Append(name).Append(Dashes).Append('\n');
            for (int at = 0; at < body.Length; at += 64) s.Append(body, at, Math.Min(64, body.Length - at)).Append('\n');
            return s.Append(Tail).Append(name).Append(Dashes).ToString();
        }

        public static char[] Write(ReadOnlySpan<char> label, ReadOnlySpan<byte> data) => WriteString(label, data).ToCharArray();

        public static bool TryWrite(ReadOnlySpan<char> label, ReadOnlySpan<byte> data, Span<char> destination, out int charsWritten)
        {
            string s = WriteString(label, data);
            bool fits = s.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? s.Length : 0;
            return fits;
        }
    }

    /// <summary>Base of the public-key algorithms.</summary>
    public abstract class AsymmetricAlgorithm : IDisposable
    {
        protected int KeySizeValue;
        protected KeySizes[] LegalKeySizesValue;

        protected AsymmetricAlgorithm() { }
        public static AsymmetricAlgorithm Create() => throw new PlatformNotSupportedException("The default implementation of this cryptography algorithm is not supported.");
        public static AsymmetricAlgorithm Create(string algName) => algName switch { "RSA" => RSA.Create(), "ECDsa" => ECDsa.Create(), _ => null };

        public virtual int KeySize
        {
            get => KeySizeValue;
            set
            {
                foreach (var legal in LegalKeySizes)
                    if (value >= legal.MinSize && value <= legal.MaxSize && (value == legal.MinSize || legal.SkipSize > 0 && (value - legal.MinSize) % legal.SkipSize == 0)) { KeySizeValue = value; return; }
                throw new CryptographicException("Specified key is not a valid size for this algorithm.");
            }
        }

        public virtual KeySizes[] LegalKeySizes => (KeySizes[])(LegalKeySizesValue ?? new KeySizes[0]).Clone();
        public virtual string SignatureAlgorithm => throw new NotImplementedException();
        public virtual string KeyExchangeAlgorithm => throw new NotImplementedException();
        public virtual void FromXmlString(string xmlString) => throw new NotImplementedException();
        public virtual string ToXmlString(bool includePrivateParameters) => throw new NotImplementedException();
        public void Dispose() { Dispose(true); }
        public void Clear() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }

        // ---- keys as bytes

        public virtual byte[] ExportPkcs8PrivateKey() => throw new NotImplementedException();
        public virtual byte[] ExportSubjectPublicKeyInfo() => throw new NotImplementedException();
        public virtual void ImportPkcs8PrivateKey(ReadOnlySpan<byte> source, out int bytesRead) => throw new NotImplementedException();
        public virtual void ImportSubjectPublicKeyInfo(ReadOnlySpan<byte> source, out int bytesRead) => throw new NotImplementedException();

        public virtual byte[] ExportEncryptedPkcs8PrivateKey(ReadOnlySpan<char> password, PbeParameters pbeParameters)
        {
            ArgumentNullException.ThrowIfNull(pbeParameters);
            byte[] algorithm = pbeParameters.Algorithm();
            return Asn.Sequence(algorithm, Asn.Octets(KeyPal.Pbe(algorithm, password.ToString(), ExportPkcs8PrivateKey(), true)));
        }
        public virtual byte[] ExportEncryptedPkcs8PrivateKey(ReadOnlySpan<byte> passwordBytes, PbeParameters pbeParameters) => ExportEncryptedPkcs8PrivateKey(Encoding.UTF8.GetString(CryptoPal.Copy(passwordBytes)), pbeParameters);

        public virtual void ImportEncryptedPkcs8PrivateKey(ReadOnlySpan<char> password, ReadOnlySpan<byte> source, out int bytesRead)
        {
            var parts = Asn.Read(source, out int length).Parts();
            byte[] plain = parts.Count == 2 ? KeyPal.Pbe(parts[0].Whole, password.ToString(), parts[1].Content, false) : throw Asn.Bad();
            if (plain == null) throw new CryptographicException("The EncryptedPrivateKeyInfo structure was decoded but was not successfully interpreted, the password may be incorrect.");
            ImportPkcs8PrivateKey(plain, out _);
            bytesRead = length;
        }
        public virtual void ImportEncryptedPkcs8PrivateKey(ReadOnlySpan<byte> passwordBytes, ReadOnlySpan<byte> source, out int bytesRead) => ImportEncryptedPkcs8PrivateKey(Encoding.UTF8.GetString(CryptoPal.Copy(passwordBytes)), source, out bytesRead);

        static bool Fit(byte[] made, Span<byte> destination, out int bytesWritten)
        {
            bool fits = made.AsSpan().TryCopyTo(destination);
            bytesWritten = fits ? made.Length : 0;
            return fits;
        }
        static bool Fit(string made, Span<char> destination, out int charsWritten)
        {
            bool fits = made.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? made.Length : 0;
            return fits;
        }
        internal static bool FitBytes(byte[] made, Span<byte> destination, out int bytesWritten) => Fit(made, destination, out bytesWritten);

        public virtual bool TryExportPkcs8PrivateKey(Span<byte> destination, out int bytesWritten) => Fit(ExportPkcs8PrivateKey(), destination, out bytesWritten);
        public virtual bool TryExportSubjectPublicKeyInfo(Span<byte> destination, out int bytesWritten) => Fit(ExportSubjectPublicKeyInfo(), destination, out bytesWritten);
        public virtual bool TryExportEncryptedPkcs8PrivateKey(ReadOnlySpan<char> password, PbeParameters pbeParameters, Span<byte> destination, out int bytesWritten) => Fit(ExportEncryptedPkcs8PrivateKey(password, pbeParameters), destination, out bytesWritten);
        public virtual bool TryExportEncryptedPkcs8PrivateKey(ReadOnlySpan<byte> passwordBytes, PbeParameters pbeParameters, Span<byte> destination, out int bytesWritten) => Fit(ExportEncryptedPkcs8PrivateKey(passwordBytes, pbeParameters), destination, out bytesWritten);

        // ---- keys as text

        public string ExportPkcs8PrivateKeyPem() => PemEncoding.WriteString("PRIVATE KEY", ExportPkcs8PrivateKey());
        public string ExportSubjectPublicKeyInfoPem() => PemEncoding.WriteString("PUBLIC KEY", ExportSubjectPublicKeyInfo());
        public string ExportEncryptedPkcs8PrivateKeyPem(ReadOnlySpan<char> password, PbeParameters pbeParameters) => PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", ExportEncryptedPkcs8PrivateKey(password, pbeParameters));
        public string ExportEncryptedPkcs8PrivateKeyPem(ReadOnlySpan<byte> passwordBytes, PbeParameters pbeParameters) => PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", ExportEncryptedPkcs8PrivateKey(passwordBytes, pbeParameters));
        public bool TryExportPkcs8PrivateKeyPem(Span<char> destination, out int charsWritten) => Fit(ExportPkcs8PrivateKeyPem(), destination, out charsWritten);
        public bool TryExportSubjectPublicKeyInfoPem(Span<char> destination, out int charsWritten) => Fit(ExportSubjectPublicKeyInfoPem(), destination, out charsWritten);
        public bool TryExportEncryptedPkcs8PrivateKeyPem(ReadOnlySpan<char> password, PbeParameters pbeParameters, Span<char> destination, out int charsWritten) => Fit(ExportEncryptedPkcs8PrivateKeyPem(password, pbeParameters), destination, out charsWritten);

        /// <summary>A block of another label this algorithm can read.</summary>
        internal virtual bool ImportOwn(string label, byte[] key) => false;

        public virtual void ImportFromPem(ReadOnlySpan<char> input)
        {
            string s = input.ToString(), found = null;
            byte[] key = null;
            bool locked = false;
            for (int at = 0; PemEncoding.Next(s, at, out var fields); at = fields.Location.End.Value)
            {
                string label = s[fields.Label];
                if (label == "ENCRYPTED PRIVATE KEY") { locked = true; continue; }
                if (label != "PRIVATE KEY" && label != "PUBLIC KEY" && !Reads(label)) continue;
                if (found != null) throw new ArgumentException("The input contains multiple keys, but only one key can be imported.", nameof(input));
                (found, key) = (label, Convert.FromBase64String(s[fields.Base64Data]));
            }
            if (found == null && locked) throw new ArgumentException("An encrypted key was found, but no password was provided. Use ImportFromEncryptedPem to import this key.", nameof(input));
            if (found == null) throw new ArgumentException("No supported key formats were found. Check that the input represents the contents of a PEM-encoded key file, not the path to such a file.", nameof(input));
            if (found == "PRIVATE KEY") ImportPkcs8PrivateKey(key, out _);
            else if (found == "PUBLIC KEY") ImportSubjectPublicKeyInfo(key, out _);
            else ImportOwn(found, key);
        }

        internal virtual bool Reads(string label) => false;

        public virtual void ImportFromEncryptedPem(ReadOnlySpan<char> input, ReadOnlySpan<char> password)
        {
            string s = input.ToString();
            for (int at = 0; PemEncoding.Next(s, at, out var fields); at = fields.Location.End.Value)
            {
                if (s[fields.Label] != "ENCRYPTED PRIVATE KEY") continue;
                ImportEncryptedPkcs8PrivateKey(password, Convert.FromBase64String(s[fields.Base64Data]), out _);
                return;
            }
            throw new ArgumentException("No supported key formats were found. Check that the input represents the contents of a PEM-encoded key file, not the path to such a file.", nameof(input));
        }
        public virtual void ImportFromEncryptedPem(ReadOnlySpan<char> input, ReadOnlySpan<byte> passwordBytes) => ImportFromEncryptedPem(input, Encoding.UTF8.GetString(CryptoPal.Copy(passwordBytes)));
    }
}
