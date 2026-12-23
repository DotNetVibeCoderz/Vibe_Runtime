// Encoding.GetEncoder() and GetDecoder(): text in pieces, where a character's
// bytes (or the two halves of a surrogate pair) may be in two of them. What is
// left of the last piece is kept for the next one.

namespace System.Text
{
    public abstract class Encoder
    {
        public virtual void Reset() { char[] none = new char[0]; GetBytes(none, 0, 0, new byte[GetByteCount(none, 0, 0, true)], 0, true); }
        public abstract int GetByteCount(char[] chars, int index, int count, bool flush);
        public virtual int GetByteCount(ReadOnlySpan<char> chars, bool flush) => GetByteCount(chars.ToArray(), 0, chars.Length, flush);
        public abstract int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex, bool flush);
        public virtual int GetBytes(ReadOnlySpan<char> chars, Span<byte> bytes, bool flush)
        {
            byte[] made = new byte[GetByteCount(chars, flush)];
            if (made.Length > bytes.Length) throw new ArgumentException("The output byte buffer is too small to contain the encoded data.", nameof(bytes));
            GetBytes(chars.ToArray(), 0, chars.Length, made, 0, flush);
            made.AsSpan().CopyTo(bytes);
            return made.Length;
        }

        /// <summary>As many characters as there is room for.</summary>
        public virtual void Convert(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex, int byteCount, bool flush, out int charsUsed, out int bytesUsed, out bool completed)
        {
            if (chars == null || bytes == null) throw new ArgumentNullException(chars == null ? nameof(chars) : nameof(bytes));
            for (charsUsed = charCount; ; charsUsed /= 2)
            {
                bool all = charsUsed == charCount;
                if (GetByteCount(chars, charIndex, charsUsed, flush && all) <= byteCount)
                {
                    bytesUsed = GetBytes(chars, charIndex, charsUsed, bytes, byteIndex, flush && all);
                    completed = all;
                    return;
                }
                if (charsUsed <= 1) throw new ArgumentException("The output byte buffer is too small to contain the encoded data.", nameof(bytes));
            }
        }

        public virtual void Convert(ReadOnlySpan<char> chars, Span<byte> bytes, bool flush, out int charsUsed, out int bytesUsed, out bool completed)
        {
            byte[] made = new byte[bytes.Length];
            Convert(chars.ToArray(), 0, chars.Length, made, 0, made.Length, flush, out charsUsed, out bytesUsed, out completed);
            made.AsSpan(0, bytesUsed).CopyTo(bytes);
        }

        public virtual unsafe void Convert(char* chars, int charCount, byte* bytes, int byteCount, bool flush, out int charsUsed, out int bytesUsed, out bool completed)
        {
            char[] from = new char[charCount];
            for (int i = 0; i < charCount; i++) from[i] = chars[i];
            byte[] made = new byte[byteCount];
            Convert(from, 0, charCount, made, 0, byteCount, flush, out charsUsed, out bytesUsed, out completed);
            for (int i = 0; i < bytesUsed; i++) bytes[i] = made[i];
        }
    }

    public abstract class Decoder
    {
        public virtual void Reset() { GetChars(new byte[0], 0, 0, new char[8], 0, true); }
        public abstract int GetCharCount(byte[] bytes, int index, int count);
        public virtual int GetCharCount(byte[] bytes, int index, int count, bool flush) => GetCharCount(bytes, index, count);
        public virtual int GetCharCount(ReadOnlySpan<byte> bytes, bool flush) => GetCharCount(bytes.ToArray(), 0, bytes.Length, flush);
        public abstract int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex);
        public virtual int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex, bool flush) => GetChars(bytes, byteIndex, byteCount, chars, charIndex);
        public virtual int GetChars(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush)
        {
            char[] made = new char[GetCharCount(bytes, flush)];
            if (made.Length > chars.Length) throw new ArgumentException("The output char buffer is too small to contain the decoded characters.", nameof(chars));
            GetChars(bytes.ToArray(), 0, bytes.Length, made, 0, flush);
            made.AsSpan().CopyTo(chars);
            return made.Length;
        }

        /// <summary>As many bytes as there is room for the characters of.</summary>
        public virtual void Convert(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex, int charCount, bool flush, out int bytesUsed, out int charsUsed, out bool completed)
        {
            if (bytes == null || chars == null) throw new ArgumentNullException(bytes == null ? nameof(bytes) : nameof(chars));
            for (bytesUsed = byteCount; ; bytesUsed /= 2)
            {
                bool all = bytesUsed == byteCount;
                if (GetCharCount(bytes, byteIndex, bytesUsed, flush && all) <= charCount)
                {
                    charsUsed = GetChars(bytes, byteIndex, bytesUsed, chars, charIndex, flush && all);
                    completed = all;
                    return;
                }
                if (bytesUsed <= 1) throw new ArgumentException("The output char buffer is too small to contain the decoded characters.", nameof(chars));
            }
        }

        public virtual void Convert(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush, out int bytesUsed, out int charsUsed, out bool completed)
        {
            char[] made = new char[chars.Length];
            Convert(bytes.ToArray(), 0, bytes.Length, made, 0, made.Length, flush, out bytesUsed, out charsUsed, out completed);
            made.AsSpan(0, charsUsed).CopyTo(chars);
        }
    }

    /// <summary>The ones Encoding gives.</summary>
    public static class Coders
    {
        public static Encoder Encoder(Encoding encoding) => new Encoding_(encoding);
        public static Decoder Decoder(Encoding encoding) => new Decoding(encoding);

        sealed class Encoding_ : Encoder
        {
            readonly Encoding _encoding;
            char _high; // the first half of a pair, waiting for the second

            public Encoding_(Encoding encoding) { _encoding = encoding; }
            public override void Reset() { _high = '\0'; }

            byte[] Take(char[] chars, int index, int count, bool flush, out char left)
            {
                if (chars == null) throw new ArgumentNullException(nameof(chars));
                left = '\0';
                int before = _high != '\0' ? 1 : 0;
                char[] all = new char[before + count];
                if (before == 1) all[0] = _high;
                Array.Copy(chars, index, all, before, count);
                int n = all.Length;
                if (!flush && n > 0 && char.IsHighSurrogate(all[n - 1])) left = all[--n];
                return n == 0 ? new byte[0] : _encoding.GetBytes(all, 0, n);
            }

            public override int GetByteCount(char[] chars, int index, int count, bool flush) => Take(chars, index, count, flush, out _).Length;

            public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex, bool flush)
            {
                byte[] made = Take(chars, charIndex, charCount, flush, out char left);
                if (byteIndex + made.Length > bytes.Length) throw new ArgumentException("The output byte buffer is too small to contain the encoded data.", nameof(bytes));
                Array.Copy(made, 0, bytes, byteIndex, made.Length);
                _high = left;
                return made.Length;
            }
        }

        sealed class Decoding : Decoder
        {
            readonly Encoding _encoding;
            byte[] _left = new byte[0]; // the start of a character

            public Decoding(Encoding encoding) { _encoding = encoding; }
            public override void Reset() { _left = new byte[0]; }

            char[] Take(byte[] bytes, int index, int count, bool flush, out byte[] left)
            {
                if (bytes == null) throw new ArgumentNullException(nameof(bytes));
                byte[] all = new byte[_left.Length + count];
                Array.Copy(_left, 0, all, 0, _left.Length);
                Array.Copy(bytes, index, all, _left.Length, count);
                int whole = flush ? all.Length : Whole(all);
                left = new byte[all.Length - whole];
                Array.Copy(all, whole, left, 0, left.Length);
                return whole == 0 ? new char[0] : _encoding.GetChars(all, 0, whole);
            }

            /// <summary>How many bytes end with a whole character.</summary>
            int Whole(byte[] b)
            {
                int n = b.Length;
                switch (_encoding.CodePage)
                {
                    case 65001:
                        for (int back = 1; back <= 3 && back <= n; back++)
                        {
                            byte x = b[n - back];
                            if ((x & 0xC0) == 0x80) continue; // in the middle of one
                            int needs = x >= 0xF0 ? 4 : x >= 0xE0 ? 3 : x >= 0xC0 ? 2 : 1;
                            return needs > back ? n - back : n;
                        }
                        return n;
                    case 1200:
                    case 1201:
                        n &= ~1;
                        if (n >= 2 && (b[_encoding.CodePage == 1200 ? n - 1 : n - 2] & 0xFC) == 0xD8) n -= 2;
                        return n;
                    case 12000:
                    case 12001:
                        return n & ~3;
                    default:
                        return n;
                }
            }

            public override int GetCharCount(byte[] bytes, int index, int count) => GetCharCount(bytes, index, count, false);
            public override int GetCharCount(byte[] bytes, int index, int count, bool flush) => Take(bytes, index, count, flush, out _).Length;
            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => GetChars(bytes, byteIndex, byteCount, chars, charIndex, false);

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex, bool flush)
            {
                char[] made = Take(bytes, byteIndex, byteCount, flush, out byte[] left);
                if (charIndex + made.Length > chars.Length) throw new ArgumentException("The output char buffer is too small to contain the decoded characters.", nameof(chars));
                Array.Copy(made, 0, chars, charIndex, made.Length);
                _left = left;
                return made.Length;
            }
        }
    }
}
