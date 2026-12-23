namespace System.Text
{
    /// <summary>RFC 2152: ASCII as it is, and everything else as base 64 of
    /// its UTF-16 between a <c>+</c> and a <c>-</c>.</summary>
    public class UTF7Encoding : Encoding
    {
        const string Base64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        const string Direct = "\t\n\r '(),-./0123456789:?ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        const string Optional = "!\"#$%&*;<=>@[]^_`{|}";
        readonly bool allowOptionals;

        public UTF7Encoding() : this(false) { }
        public UTF7Encoding(bool allowOptionals) : base(65000) => this.allowOptionals = allowOptionals;

        public override int CodePage => 65000;
        public override int WindowsCodePage => 1200;
        public override string EncodingName => "Unicode (UTF-7)";
        public override string WebName => "utf-7";
        public override string HeaderName => "utf-7";
        public override string BodyName => "utf-7";

        public override bool Equals(object value) =>
            value is UTF7Encoding other && other.allowOptionals == allowOptionals && EncoderFallback.Equals(other.EncoderFallback) && DecoderFallback.Equals(other.DecoderFallback);
        public override int GetHashCode() => CodePage + EncoderFallback.GetHashCode() + DecoderFallback.GetHashCode();

        public override int GetMaxByteCount(int charCount) =>
            charCount < 0 ? throw new ArgumentOutOfRangeException(nameof(charCount), "Non-negative number required.") : checked(charCount * 3 + 2);
        public override int GetMaxCharCount(int byteCount) =>
            byteCount < 0 ? throw new ArgumentOutOfRangeException(nameof(byteCount), "Non-negative number required.") : Math.Max(byteCount, 1);

        public override int GetByteCount(char[] chars, int index, int count) => Encode(chars, index, count, null, 0);
        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => Encode(chars, charIndex, charCount, bytes, byteIndex);
        public override int GetCharCount(byte[] bytes, int index, int count) => Decode(bytes, index, count, null, 0);
        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => Decode(bytes, byteIndex, byteCount, chars, charIndex);

        static void Put(byte[] to, int at, int written, int value)
        {
            if (to == null) return;
            if (at + written >= to.Length) throw new ArgumentException("The output byte buffer is too small to contain the encoded data, encoding codepage '65000' and fallback 'System.Text.EncoderReplacementFallback'.", "bytes");
            to[at + written] = (byte)value;
        }

        int Encode(char[] chars, int index, int count, byte[] to, int at)
        {
            if (chars == null) throw new ArgumentNullException(nameof(chars), "Array cannot be null.");
            if (index < 0 || count < 0) throw new ArgumentOutOfRangeException(index < 0 ? nameof(index) : nameof(count), "Non-negative number required.");
            if (chars.Length - index < count) throw new ArgumentOutOfRangeException(nameof(chars), "Index and count must refer to a location within the buffer.");
            int written = 0, bits = 0, held = -1;
            for (int n = index; n < index + count; n++)
            {
                char c = chars[n];
                bool plain = Direct.IndexOf(c) >= 0 || allowOptionals && Optional.IndexOf(c) >= 0;
                if (plain)
                {
                    if (held >= 0)
                    {
                        if (held > 0) Put(to, at, written++, Base64[bits << 6 - held & 0x3F]);
                        Put(to, at, written++, '-');
                        held = -1;
                    }
                    Put(to, at, written++, c);
                    continue;
                }
                if (held < 0 && c == '+')
                {
                    Put(to, at, written++, '+');
                    Put(to, at, written++, '-');
                    continue;
                }
                if (held < 0)
                {
                    Put(to, at, written++, '+');
                    held = 0;
                }
                bits = bits << 16 | c;
                held += 16;
                while (held >= 6)
                {
                    held -= 6;
                    Put(to, at, written++, Base64[bits >> held & 0x3F]);
                }
                bits &= 0x3F;
            }
            if (held >= 0)
            {
                if (held > 0) Put(to, at, written++, Base64[bits << 6 - held & 0x3F]);
                Put(to, at, written++, '-');
            }
            return written;
        }

        static int Decode(byte[] bytes, int index, int count, char[] to, int at)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes), "Array cannot be null.");
            if (index < 0 || count < 0) throw new ArgumentOutOfRangeException(index < 0 ? nameof(index) : nameof(count), "Non-negative number required.");
            if (bytes.Length - index < count) throw new ArgumentOutOfRangeException(nameof(bytes), "Index and count must refer to a location within the buffer.");
            int written = 0, bits = 0, held = -1;
            bool first = false;
            void Give(int c)
            {
                if (to != null)
                {
                    if (at + written >= to.Length) throw new ArgumentException("The output char buffer is too small to contain the decoded characters, encoding codepage '65000' and fallback 'System.Text.DecoderReplacementFallback'.", "chars");
                    to[at + written] = (char)c;
                }
                written++;
            }
            for (int n = index; n < index + count; n++)
            {
                int b = bytes[n];
                if (held < 0)
                {
                    if (b == '+') { held = 0; bits = 0; first = true; }
                    // Not a character of this encoding: itself, as .NET reads it.
                    else Give(b);
                    continue;
                }
                int digit = b < 0x80 ? Base64.IndexOf((char)b) : -1;
                if (digit >= 0)
                {
                    first = false;
                    bits = bits << 6 | digit;
                    held += 6;
                    if (held >= 16)
                    {
                        held -= 16;
                        Give(bits >> held & 0xFFFF);
                        bits &= (1 << held) - 1;
                    }
                    continue;
                }
                held = -1;
                if (b == '-') { if (first) Give('+'); }
                else Give(b);
            }
            return written;
        }
    }
}
