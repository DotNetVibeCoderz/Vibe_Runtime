using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace RustBCL.Secure
{
    /// <summary>One element of a DER encoding: its tag and what is in it.</summary>
    readonly struct Der
    {
        readonly byte[] _all;
        readonly int _start, _at;
        public readonly int Tag, Length;

        Der(byte[] all, int start, int at, int length) { _all = all; _start = start; _at = at; Length = length; Tag = all[start]; }

        static Exception Bad() => new System.Security.Cryptography.CryptographicException("ASN1 corrupted data.");

        public static Der Read(byte[] all) => Read(all, 0, all.Length);

        static Der Read(byte[] all, int start, int end)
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
            return new Der(all, start, at, n);
        }

        /// <summary>Where the element ends in the bytes it was read from.</summary>
        public int End => _at + Length;
        public byte[] Content => _all.AsSpan(_at, Length).ToArray();
        /// <summary>The element with its tag and length.</summary>
        public byte[] Whole => _all.AsSpan(_start, End - _start).ToArray();
        public byte this[int i] => _all[_at + i];

        public List<Der> Parts()
        {
            var parts = new List<Der>();
            for (int at = _at; at < End;) { var d = Read(_all, at, End); parts.Add(d); at = d.End; }
            return parts;
        }

        public Der Inside() => Read(_all, _at, End);
        /// <summary>A bit string's bytes; the first says how many bits of the last are not used.</summary>
        public byte[] Bits => Length == 0 ? throw Bad() : _all.AsSpan(_at + 1, Length - 1).ToArray();

        public string Oid
        {
            get
            {
                var s = new StringBuilder();
                BigInteger n = 0;
                bool first = true;
                for (int i = 0; i < Length; i++)
                {
                    n = n * 128 + (this[i] & 0x7F);
                    if ((this[i] & 0x80) != 0) continue;
                    if (first)
                    {
                        int top = n < 40 ? 0 : n < 80 ? 1 : 2;
                        s.Append(top).Append('.').Append((n - top * 40).ToString());
                        first = false;
                    }
                    else s.Append('.').Append(n.ToString());
                    n = 0;
                }
                return s.ToString();
            }
        }

        public string Text => (Tag & 0x1F) switch
        {
            0x1E => Encoding.BigEndianUnicode.GetString(Content),
            0x14 => Encoding.Latin1.GetString(Content),
            _ => Encoding.UTF8.GetString(Content),
        };

        public DateTime Time
        {
            get
            {
                string t = Encoding.ASCII.GetString(Content).TrimEnd('Z');
                if (Tag == 0x17) t = (int.Parse(t.Substring(0, 2)) < 50 ? "20" : "19") + t;
                int Two(int at) => int.Parse(t.Substring(at, 2), CultureInfo.InvariantCulture);
                return new DateTime(Two(0) * 100 + Two(2), Two(4), Two(6), Two(8), Two(10), t.Length >= 14 ? Two(12) : 0, DateTimeKind.Utc);
            }
        }

        // ---- writing

        public static byte[] Make(int tag, params byte[][] parts)
        {
            int n = 0;
            foreach (var p in parts) n += p.Length;
            var head = new List<byte> { (byte)tag };
            if (n < 0x80) head.Add((byte)n);
            else
            {
                int bytes = n < 0x100 ? 1 : n < 0x10000 ? 2 : n < 0x1000000 ? 3 : 4;
                head.Add((byte)(0x80 | bytes));
                while (--bytes >= 0) head.Add((byte)(n >> bytes * 8));
            }
            var made = new byte[head.Count + n];
            head.CopyTo(made);
            int at = head.Count;
            foreach (var p in parts) { p.CopyTo(made, at); at += p.Length; }
            return made;
        }

        public static byte[] MakeOid(string oid)
        {
            string[] parts = oid.Split('.');
            var made = new List<byte>();
            void Add(BigInteger n)
            {
                int first = made.Count;
                do { made.Insert(first, (byte)((int)(n % 128) | (made.Count > first ? 0x80 : 0))); n /= 128; } while (n > 0);
            }
            Add(BigInteger.Parse(parts[0]) * 40 + BigInteger.Parse(parts[1]));
            for (int i = 2; i < parts.Length; i++) Add(BigInteger.Parse(parts[i]));
            return Make(6, made.ToArray());
        }

        public static string Hex(byte[] bytes) => Convert.ToHexString(bytes);
    }

    /// <summary>What the object identifiers met in certificates are called.</summary>
    static class Names
    {
        static readonly string[] All =
        {
            "2.5.4.3", "CN", "2.5.4.6", "C", "2.5.4.10", "O", "2.5.4.11", "OU", "2.5.4.7", "L", "2.5.4.8", "S", "2.5.4.9", "STREET", "2.5.4.12", "T",
            "2.5.4.42", "G", "2.5.4.4", "SN", "2.5.4.43", "I", "2.5.4.5", "SERIALNUMBER", "0.9.2342.19200300.100.1.25", "DC", "1.2.840.113549.1.9.1", "E",
            "1.2.840.113549.1.1.1", "RSA", "1.2.840.10045.2.1", "ECC", "1.2.840.113549.1.1.5", "sha1RSA", "1.2.840.113549.1.1.11", "sha256RSA",
            "1.2.840.113549.1.1.12", "sha384RSA", "1.2.840.113549.1.1.13", "sha512RSA", "1.2.840.113549.1.1.10", "RSASSA-PSS",
            "1.2.840.10045.4.3.2", "sha256ECDSA", "1.2.840.10045.4.3.3", "sha384ECDSA", "1.2.840.10045.4.3.4", "sha512ECDSA",
            "1.2.840.10045.3.1.7", "ECDSA_P256", "1.3.132.0.34", "ECDSA_P384", "1.3.132.0.35", "ECDSA_P521",
            "2.5.29.14", "Subject Key Identifier", "2.5.29.15", "Key Usage", "2.5.29.17", "Subject Alternative Name", "2.5.29.19", "Basic Constraints",
            "2.5.29.35", "Authority Key Identifier", "2.5.29.37", "Enhanced Key Usage", "2.5.29.31", "CRL Distribution Points", "2.5.29.32", "Certificate Policies",
            "1.3.6.1.5.5.7.1.1", "Authority Information Access", "1.3.6.1.5.5.7.3.1", "Server Authentication", "1.3.6.1.5.5.7.3.2", "Client Authentication",
            "1.3.6.1.5.5.7.3.3", "Code Signing", "1.3.6.1.5.5.7.3.4", "Secure Email", "1.3.14.3.2.26", "sha1", "2.16.840.1.101.3.4.2.1", "sha256",
            "2.16.840.1.101.3.4.2.2", "sha384", "2.16.840.1.101.3.4.2.3", "sha512", "1.2.840.113549.2.5", "md5",
        };

        public static string Of(string oid)
        {
            for (int i = 0; i < All.Length; i += 2) if (All[i] == oid) return All[i + 1];
            return null;
        }

        public static string Oid(string name)
        {
            if (name == "ST") return "2.5.4.8";
            for (int i = 1; i < All.Length; i += 2) if (string.Equals(All[i], name, StringComparison.OrdinalIgnoreCase)) return All[i - 1];
            return null;
        }
    }
}
