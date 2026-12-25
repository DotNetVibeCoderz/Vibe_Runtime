using System.Buffers;
using System.Collections.Generic;
using System.Globalization;

namespace System.Text
{
    // What an encoding does with a character or byte it has no other for.

    public abstract class EncoderFallback
    {
        static EncoderFallback replace, complain;
        public static EncoderFallback ReplacementFallback => replace ??= new EncoderReplacementFallback();
        public static EncoderFallback ExceptionFallback => complain ??= new EncoderExceptionFallback();
        public abstract EncoderFallbackBuffer CreateFallbackBuffer();
        public abstract int MaxCharCount { get; }
    }

    public abstract class EncoderFallbackBuffer
    {
        public abstract bool Fallback(char charUnknown, int index);
        public abstract bool Fallback(char charUnknownHigh, char charUnknownLow, int index);
        public abstract char GetNextChar();
        public abstract bool MovePrevious();
        public abstract int Remaining { get; }
        public virtual void Reset() { while (GetNextChar() != '\0') { } }
    }

    public sealed class EncoderReplacementFallback : EncoderFallback
    {
        public EncoderReplacementFallback() : this("?") { }
        public EncoderReplacementFallback(string replacement) { DefaultString = Whole.Check(replacement); }
        public string DefaultString { get; }
        public override int MaxCharCount => DefaultString.Length;
        public override EncoderFallbackBuffer CreateFallbackBuffer() => new EncoderReplacementFallbackBuffer(this);
        public override bool Equals(object value) => value is EncoderReplacementFallback o && o.DefaultString == DefaultString;
        public override int GetHashCode() => DefaultString.GetHashCode();
    }

    public sealed class EncoderReplacementFallbackBuffer : EncoderFallbackBuffer
    {
        readonly string text;
        string now = "";
        int at;

        public EncoderReplacementFallbackBuffer(EncoderReplacementFallback fallback) { text = fallback.DefaultString + fallback.DefaultString; }

        bool Say(string s)
        {
            if (Remaining > 0) throw new ArgumentException("Recursive fallback not allowed.");
            now = s;
            at = 0;
            return s.Length > 0;
        }

        public override bool Fallback(char charUnknown, int index) => Say(text.Substring(0, text.Length / 2));

        public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index)
        {
            if (!char.IsHighSurrogate(charUnknownHigh)) throw new ArgumentOutOfRangeException(nameof(charUnknownHigh));
            if (!char.IsLowSurrogate(charUnknownLow)) throw new ArgumentOutOfRangeException(nameof(charUnknownLow));
            return Say(text);
        }

        public override char GetNextChar() => at < now.Length ? now[at++] : '\0';
        public override bool MovePrevious() { if (at == 0) return false; at--; return true; }
        public override int Remaining => now.Length - at;
        public override void Reset() { now = ""; at = 0; }
    }

    public sealed class EncoderExceptionFallback : EncoderFallback
    {
        public override int MaxCharCount => 0;
        public override EncoderFallbackBuffer CreateFallbackBuffer() => new EncoderExceptionFallbackBuffer();
        public override bool Equals(object value) => value is EncoderExceptionFallback;
        public override int GetHashCode() => 654;
    }

    public sealed class EncoderExceptionFallbackBuffer : EncoderFallbackBuffer
    {
        public override bool Fallback(char charUnknown, int index)
            => throw new EncoderFallbackException("Unable to translate Unicode character \\\\u" + ((int)charUnknown).ToString("X4") + " at index " + index + " to specified code page.", charUnknown, index);

        public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index)
            => throw new EncoderFallbackException("Unable to translate Unicode character \\\\u" + char.ConvertToUtf32(charUnknownHigh, charUnknownLow).ToString("X4") + " at index " + index + " to specified code page.", charUnknownHigh, charUnknownLow, index);

        public override char GetNextChar() => '\0';
        public override bool MovePrevious() => false;
        public override int Remaining => 0;
    }

    public sealed class EncoderFallbackException : ArgumentException
    {
        public EncoderFallbackException() : base("Value does not fall within the expected range.") { }
        public EncoderFallbackException(string message) : base(message) { }
        public EncoderFallbackException(string message, Exception innerException) : base(message, innerException) { }
        internal EncoderFallbackException(string message, char c, int index) : base(message) { CharUnknown = c; Index = index; }
        internal EncoderFallbackException(string message, char high, char low, int index) : base(message) { CharUnknownHigh = high; CharUnknownLow = low; Index = index; }
        public char CharUnknown { get; }
        public char CharUnknownHigh { get; }
        public char CharUnknownLow { get; }
        public int Index { get; }
        public bool IsUnknownSurrogate() => CharUnknownHigh != '\0';
    }

    public abstract class DecoderFallback
    {
        static DecoderFallback replace, complain;
        public static DecoderFallback ReplacementFallback => replace ??= new DecoderReplacementFallback();
        public static DecoderFallback ExceptionFallback => complain ??= new DecoderExceptionFallback();
        public abstract DecoderFallbackBuffer CreateFallbackBuffer();
        public abstract int MaxCharCount { get; }
    }

    public abstract class DecoderFallbackBuffer
    {
        public abstract bool Fallback(byte[] bytesUnknown, int index);
        public abstract char GetNextChar();
        public abstract bool MovePrevious();
        public abstract int Remaining { get; }
        public virtual void Reset() { while (GetNextChar() != '\0') { } }
    }

    public sealed class DecoderReplacementFallback : DecoderFallback
    {
        public DecoderReplacementFallback() : this("?") { }
        public DecoderReplacementFallback(string replacement) { DefaultString = Whole.Check(replacement); }
        public string DefaultString { get; }
        public override int MaxCharCount => DefaultString.Length;
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new DecoderReplacementFallbackBuffer(this);
        public override bool Equals(object value) => value is DecoderReplacementFallback o && o.DefaultString == DefaultString;
        public override int GetHashCode() => DefaultString.GetHashCode();
    }

    public sealed class DecoderReplacementFallbackBuffer : DecoderFallbackBuffer
    {
        readonly string text;
        int at;

        public DecoderReplacementFallbackBuffer(DecoderReplacementFallback fallback) { text = fallback.DefaultString; at = text.Length; }

        public override bool Fallback(byte[] bytesUnknown, int index)
        {
            if (Remaining > 0) throw new ArgumentException("Recursive fallback not allowed.");
            at = 0;
            return text.Length > 0;
        }

        public override char GetNextChar() => at < text.Length ? text[at++] : '\0';
        public override bool MovePrevious() { if (at == 0) return false; at--; return true; }
        public override int Remaining => text.Length - at;
        public override void Reset() { at = text.Length; }
    }

    public sealed class DecoderExceptionFallback : DecoderFallback
    {
        public override int MaxCharCount => 0;
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new DecoderExceptionFallbackBuffer();
        public override bool Equals(object value) => value is DecoderExceptionFallback;
        public override int GetHashCode() => 879;
    }

    public sealed class DecoderExceptionFallbackBuffer : DecoderFallbackBuffer
    {
        public override bool Fallback(byte[] bytesUnknown, int index)
        {
            var s = new StringBuilder();
            for (int i = 0; i < bytesUnknown.Length && i < 20; i++) s.Append('[').Append(bytesUnknown[i].ToString("X2")).Append(']');
            if (bytesUnknown.Length > 20) s.Append(" ...");
            throw new DecoderFallbackException("Unable to translate bytes " + s + " at index " + index + " from specified code page to Unicode.", bytesUnknown, index);
        }

        public override char GetNextChar() => '\0';
        public override bool MovePrevious() => false;
        public override int Remaining => 0;
    }

    public sealed class DecoderFallbackException : ArgumentException
    {
        public DecoderFallbackException() : base("Value does not fall within the expected range.") { }
        public DecoderFallbackException(string message) : base(message) { }
        public DecoderFallbackException(string message, Exception innerException) : base(message, innerException) { }
        public DecoderFallbackException(string message, byte[] bytesUnknown, int index) : base(message) { BytesUnknown = bytesUnknown; Index = index; }
        public byte[] BytesUnknown { get; }
        public int Index { get; }
    }

    static class Whole
    {
        /// <summary>A replacement that has no half of a pair in it.</summary>
        public static string Check(string s)
        {
            ArgumentNullException.ThrowIfNull(s, "replacement");
            for (int i = 0; i < s.Length; i++)
            {
                if (!char.IsSurrogate(s[i])) continue;
                if (i + 1 == s.Length || !char.IsSurrogatePair(s[i], s[i + 1])) throw new ArgumentException("String contains invalid Unicode code points.", "replacement");
                i++;
            }
            return s;
        }
    }

    public sealed class EncodingInfo
    {
        public EncodingInfo(EncodingProvider provider, int codePage, string name, string displayName)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(displayName);
            Provider = provider;
            CodePage = codePage;
            Name = name;
            DisplayName = displayName;
        }

        EncodingProvider Provider { get; }
        public int CodePage { get; }
        public string Name { get; }
        public string DisplayName { get; }
        public Encoding GetEncoding() => Provider?.GetEncoding(CodePage) ?? Encoding.GetEncoding(CodePage);
        public override bool Equals(object value) => value is EncodingInfo o && o.CodePage == CodePage;
        public override int GetHashCode() => CodePage;
    }

    public abstract class EncodingProvider
    {
        public abstract Encoding GetEncoding(string name);
        public abstract Encoding GetEncoding(int codepage);
        public virtual Encoding GetEncoding(string name, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => GetEncoding(name);
        public virtual Encoding GetEncoding(int codepage, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => GetEncoding(codepage);
        public virtual IEnumerable<EncodingInfo> GetEncodings() => Array.Empty<EncodingInfo>();
    }

    public static class Ascii
    {
        static int Lower(int c) => (uint)(c - 'A') < 26 ? c | 0x20 : c;
        static int Upper(int c) => (uint)(c - 'a') < 26 ? c & ~0x20 : c;

        public static bool IsValid(byte value) => value < 128;
        public static bool IsValid(char value) => value < 128;
        public static bool IsValid(ReadOnlySpan<byte> value) { foreach (byte b in value) if (b > 127) return false; return true; }
        public static bool IsValid(ReadOnlySpan<char> value) { foreach (char b in value) if (b > 127) return false; return true; }

        public static bool Equals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (left[i] != right[i] || left[i] > 127) return false;
            return true;
        }

        public static bool Equals(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (left[i] != right[i] || left[i] > 127) return false;
            return true;
        }

        public static bool Equals(ReadOnlySpan<byte> left, ReadOnlySpan<char> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (left[i] != right[i] || left[i] > 127) return false;
            return true;
        }

        public static bool Equals(ReadOnlySpan<char> left, ReadOnlySpan<byte> right) => Equals(right, left);

        public static bool EqualsIgnoreCase(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (Lower(left[i]) != Lower(right[i]) || left[i] > 127) return false;
            return true;
        }

        public static bool EqualsIgnoreCase(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (Lower(left[i]) != Lower(right[i]) || left[i] > 127) return false;
            return true;
        }

        public static bool EqualsIgnoreCase(ReadOnlySpan<byte> left, ReadOnlySpan<char> right)
        {
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (Lower(left[i]) != Lower(right[i]) || left[i] > 127) return false;
            return true;
        }

        public static bool EqualsIgnoreCase(ReadOnlySpan<char> left, ReadOnlySpan<byte> right) => EqualsIgnoreCase(right, left);

        // 0 as it is, 1 upper, 2 lower.
        static OperationStatus Turn(ReadOnlySpan<byte> from, Span<byte> to, int how, out int written)
        {
            int n = Math.Min(from.Length, to.Length);
            for (written = 0; written < n; written++)
            {
                int c = from[written];
                if (c > 127) return OperationStatus.InvalidData;
                to[written] = (byte)(how == 1 ? Upper(c) : how == 2 ? Lower(c) : c);
            }
            return n < from.Length ? OperationStatus.DestinationTooSmall : OperationStatus.Done;
        }

        static OperationStatus Turn(ReadOnlySpan<char> from, Span<char> to, int how, out int written)
        {
            int n = Math.Min(from.Length, to.Length);
            for (written = 0; written < n; written++)
            {
                int c = from[written];
                if (c > 127) return OperationStatus.InvalidData;
                to[written] = (char)(how == 1 ? Upper(c) : how == 2 ? Lower(c) : c);
            }
            return n < from.Length ? OperationStatus.DestinationTooSmall : OperationStatus.Done;
        }

        static OperationStatus Turn(ReadOnlySpan<byte> from, Span<char> to, int how, out int written)
        {
            int n = Math.Min(from.Length, to.Length);
            for (written = 0; written < n; written++)
            {
                int c = from[written];
                if (c > 127) return OperationStatus.InvalidData;
                to[written] = (char)(how == 1 ? Upper(c) : how == 2 ? Lower(c) : c);
            }
            return n < from.Length ? OperationStatus.DestinationTooSmall : OperationStatus.Done;
        }

        static OperationStatus Turn(ReadOnlySpan<char> from, Span<byte> to, int how, out int written)
        {
            int n = Math.Min(from.Length, to.Length);
            for (written = 0; written < n; written++)
            {
                int c = from[written];
                if (c > 127) return OperationStatus.InvalidData;
                to[written] = (byte)(how == 1 ? Upper(c) : how == 2 ? Lower(c) : c);
            }
            return n < from.Length ? OperationStatus.DestinationTooSmall : OperationStatus.Done;
        }

        public static OperationStatus ToUpper(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => Turn(source, destination, 1, out bytesWritten);
        public static OperationStatus ToUpper(ReadOnlySpan<char> source, Span<char> destination, out int charsWritten) => Turn(source, destination, 1, out charsWritten);
        public static OperationStatus ToUpper(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => Turn(source, destination, 1, out charsWritten);
        public static OperationStatus ToUpper(ReadOnlySpan<char> source, Span<byte> destination, out int bytesWritten) => Turn(source, destination, 1, out bytesWritten);
        public static OperationStatus ToLower(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => Turn(source, destination, 2, out bytesWritten);
        public static OperationStatus ToLower(ReadOnlySpan<char> source, Span<char> destination, out int charsWritten) => Turn(source, destination, 2, out charsWritten);
        public static OperationStatus ToLower(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => Turn(source, destination, 2, out charsWritten);
        public static OperationStatus ToLower(ReadOnlySpan<char> source, Span<byte> destination, out int bytesWritten) => Turn(source, destination, 2, out bytesWritten);
        public static OperationStatus ToUpperInPlace(Span<byte> value, out int bytesWritten) => Turn((ReadOnlySpan<byte>)value, value, 1, out bytesWritten);
        public static OperationStatus ToUpperInPlace(Span<char> value, out int charsWritten) => Turn((ReadOnlySpan<char>)value, value, 1, out charsWritten);
        public static OperationStatus ToLowerInPlace(Span<byte> value, out int bytesWritten) => Turn((ReadOnlySpan<byte>)value, value, 2, out bytesWritten);
        public static OperationStatus ToLowerInPlace(Span<char> value, out int charsWritten) => Turn((ReadOnlySpan<char>)value, value, 2, out charsWritten);
        public static OperationStatus ToUtf16(ReadOnlySpan<byte> source, Span<char> destination, out int charsWritten) => Turn(source, destination, 0, out charsWritten);
        public static OperationStatus FromUtf16(ReadOnlySpan<char> source, Span<byte> destination, out int bytesWritten) => Turn(source, destination, 0, out bytesWritten);

        static bool Blank(int c) => c == ' ' || (uint)(c - 9) < 5;

        public static Range Trim(ReadOnlySpan<byte> value)
        {
            int from = 0, to = value.Length;
            while (from < to && Blank(value[from])) from++;
            while (to > from && Blank(value[to - 1])) to--;
            return from..to;
        }

        public static Range Trim(ReadOnlySpan<char> value)
        {
            int from = 0, to = value.Length;
            while (from < to && Blank(value[from])) from++;
            while (to > from && Blank(value[to - 1])) to--;
            return from..to;
        }

        public static Range TrimStart(ReadOnlySpan<byte> value) { int from = 0; while (from < value.Length && Blank(value[from])) from++; return from..value.Length; }
        public static Range TrimStart(ReadOnlySpan<char> value) { int from = 0; while (from < value.Length && Blank(value[from])) from++; return from..value.Length; }
        public static Range TrimEnd(ReadOnlySpan<byte> value) { int to = value.Length; while (to > 0 && Blank(value[to - 1])) to--; return 0..to; }
        public static Range TrimEnd(ReadOnlySpan<char> value) { int to = value.Length; while (to > 0 && Blank(value[to - 1])) to--; return 0..to; }
    }
}

namespace System.Text.Unicode
{
    /// <summary>`Utf8.TryWrite(bytes, $"...", out n)`.</summary>
    public ref struct TryWriteInterpolatedStringHandler__of__Utf8
    {
        readonly Span<byte> to;
        readonly IFormatProvider provider;
        internal int Used;
        internal bool Fits;

        public TryWriteInterpolatedStringHandler__of__Utf8(int literalLength, int formattedCount, Span<byte> destination, out bool shouldAppend) : this(literalLength, formattedCount, destination, null, out shouldAppend) { }
        public TryWriteInterpolatedStringHandler__of__Utf8(int literalLength, int formattedCount, Span<byte> destination, IFormatProvider provider, out bool shouldAppend)
        {
            to = destination;
            this.provider = provider;
            Used = 0;
            Fits = shouldAppend = destination.Length >= literalLength;
        }

        bool Put(scoped ReadOnlySpan<char> text)
        {
            if (!Fits || Utf8.FromUtf16(text, to.Slice(Used), out _, out int written) != System.Buffers.OperationStatus.Done) return Fits = false;
            Used += written;
            return true;
        }

        bool Put(string text, int alignment)
        {
            text ??= "";
            return Put(alignment > 0 ? text.PadLeft(alignment) : alignment < 0 ? text.PadRight(-alignment) : text);
        }

        public bool AppendFormatted(scoped ReadOnlySpan<byte> utf8Value)
        {
            if (!Fits || !utf8Value.TryCopyTo(to.Slice(Used))) return Fits = false;
            Used += utf8Value.Length;
            return true;
        }
        public bool AppendFormatted(scoped ReadOnlySpan<byte> utf8Value, int alignment = 0, string format = null) => Put(Encoding.UTF8.GetString(utf8Value), alignment);
        public bool AppendLiteral(string value) => Put(value);
        public bool AppendFormatted(scoped ReadOnlySpan<char> value) => Put(value);
        public bool AppendFormatted(scoped ReadOnlySpan<char> value, int alignment = 0, string format = null) => Put(value.ToString(), alignment);
        public bool AppendFormatted(string value) => Put(value ?? "");
        public bool AppendFormatted(string value, int alignment = 0, string format = null) => Put(value, alignment);
        public bool AppendFormatted(object value, int alignment = 0, string format = null) => AppendFormatted<object>(value, alignment, format);
        public bool AppendFormatted<T>(T value) => AppendFormatted(value, 0, null);
        public bool AppendFormatted<T>(T value, string format) => AppendFormatted(value, 0, format);
        public bool AppendFormatted<T>(T value, int alignment) => AppendFormatted(value, alignment, null);
        public bool AppendFormatted<T>(T value, int alignment, string format)
        {
            string text = provider?.GetFormat(typeof(ICustomFormatter)) is ICustomFormatter custom ? custom.Format(format, value, provider)
                : value is IFormattable f ? f.ToString(format, provider) : value?.ToString();
            return Put(text, alignment);
        }
    }

    public static class Utf8
    {
        public static bool TryWrite(Span<byte> destination, ref TryWriteInterpolatedStringHandler__of__Utf8 handler, out int bytesWritten) { bytesWritten = handler.Fits ? handler.Used : 0; return handler.Fits; }
        public static bool TryWrite(Span<byte> destination, IFormatProvider provider, ref TryWriteInterpolatedStringHandler__of__Utf8 handler, out int bytesWritten) => TryWrite(destination, ref handler, out bytesWritten);

        /// <summary>One character out of UTF-8, or how long the wrong part is.</summary>
        internal static OperationStatus Read(ReadOnlySpan<byte> s, out int value, out int used)
        {
            value = 0xFFFD;
            used = 1;
            if (s.Length == 0) { used = 0; return OperationStatus.NeedMoreData; }
            int b = s[0];
            if (b < 0x80) { value = b; return OperationStatus.Done; }
            int more, low = 0x80, high = 0xBF;
            if (b < 0xC2 || b > 0xF4) return OperationStatus.InvalidData;
            if (b < 0xE0) { more = 1; b &= 0x1F; }
            else if (b < 0xF0) { more = 2; if (b == 0xE0) low = 0xA0; if (b == 0xED) high = 0x9F; b &= 0x0F; }
            else { more = 3; if (b == 0xF0) low = 0x90; if (b == 0xF4) high = 0x8F; b &= 0x07; }
            for (int i = 1; i <= more; i++)
            {
                if (i == s.Length) { used = i; return OperationStatus.NeedMoreData; }
                int c = s[i];
                if (c < low || c > high) { used = i; return OperationStatus.InvalidData; }
                low = 0x80;
                high = 0xBF;
                b = b << 6 | c & 0x3F;
            }
            value = b;
            used = more + 1;
            return OperationStatus.Done;
        }

        public static bool IsValid(ReadOnlySpan<byte> value)
        {
            int at = 0;
            while (at < value.Length)
            {
                if (value[at] < 0x80) { at++; continue; }
                if (Read(value.Slice(at), out _, out int used) != OperationStatus.Done) return false;
                at += used;
            }
            return true;
        }

        public static OperationStatus ToUtf16(ReadOnlySpan<byte> source, Span<char> destination, out int bytesRead, out int charsWritten, bool replaceInvalidSequences = true, bool isFinalBlock = true)
        {
            bytesRead = charsWritten = 0;
            while (bytesRead < source.Length)
            {
                byte b = source[bytesRead];
                if (b < 0x80)
                {
                    if (charsWritten == destination.Length) return OperationStatus.DestinationTooSmall;
                    destination[charsWritten++] = (char)b;
                    bytesRead++;
                    continue;
                }
                var r = Read(source.Slice(bytesRead), out int c, out int used);
                if (r == OperationStatus.NeedMoreData && !isFinalBlock) return r;
                if (r != OperationStatus.Done && !replaceInvalidSequences) return OperationStatus.InvalidData;
                if (destination.Length - charsWritten < (c > 0xFFFF ? 2 : 1)) return OperationStatus.DestinationTooSmall;
                if (c > 0xFFFF) { destination[charsWritten++] = (char)((c - 0x10000 >> 10) + 0xD800); destination[charsWritten++] = (char)((c & 0x3FF) + 0xDC00); }
                else destination[charsWritten++] = (char)c;
                bytesRead += used;
            }
            return OperationStatus.Done;
        }

        public static OperationStatus FromUtf16(ReadOnlySpan<char> source, Span<byte> destination, out int charsRead, out int bytesWritten, bool replaceInvalidSequences = true, bool isFinalBlock = true)
        {
            charsRead = bytesWritten = 0;
            while (charsRead < source.Length)
            {
                int c = source[charsRead], used = 1;
                if (c >= 0xD800 && c < 0xE000)
                {
                    if (c < 0xDC00 && charsRead + 1 == source.Length && !isFinalBlock) return OperationStatus.NeedMoreData;
                    if (c < 0xDC00 && charsRead + 1 < source.Length && char.IsLowSurrogate(source[charsRead + 1])) { c = (c - 0xD800 << 10) + source[charsRead + 1] - 0xDC00 + 0x10000; used = 2; }
                    else if (!replaceInvalidSequences) return OperationStatus.InvalidData;
                    else c = 0xFFFD;
                }
                int size = c < 0x80 ? 1 : c < 0x800 ? 2 : c < 0x10000 ? 3 : 4;
                if (destination.Length - bytesWritten < size) return OperationStatus.DestinationTooSmall;
                for (int i = size - 1; i > 0; i--, c >>= 6) destination[bytesWritten + i] = (byte)(c & 0x3F | 0x80);
                destination[bytesWritten] = (byte)(size == 1 ? c : c | 0xF00 >> size);
                bytesWritten += size;
                charsRead += used;
            }
            return OperationStatus.Done;
        }
    }
}
