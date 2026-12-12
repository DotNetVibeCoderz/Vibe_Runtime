// System.Text.Rune: one Unicode scalar value, in C#.
//
// The single field is the scalar. RustBCL's string natives read it as field 0
// for the overloads that take a Rune (`string.Contains(Rune)` and the rest
// .NET 11 added), so it must stay the first and only instance field.
//
// Category questions (IsLetter, IsDigit, ...) answer through `char` for the
// Basic Multilingual Plane. Outside it they throw NotSupportedException rather
// than guess: RustBCL carries no Unicode category table for the supplementary
// planes. IsWhiteSpace and IsControl are exact everywhere, since no white
// space or control character lies outside the BMP.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace System.Text
{
    public readonly struct Rune : IComparable, IComparable<Rune>, IEquatable<Rune>, IFormattable
    {
        private readonly uint _value;

        private Rune(uint value, bool _) { _value = value; }

        public Rune(char ch)
        {
            if (char.IsSurrogate(ch)) throw new ArgumentOutOfRangeException("ch");
            _value = ch;
        }

        public Rune(char highSurrogate, char lowSurrogate)
        {
            if (!char.IsHighSurrogate(highSurrogate)) throw new ArgumentOutOfRangeException("highSurrogate");
            if (!char.IsLowSurrogate(lowSurrogate)) throw new ArgumentOutOfRangeException("lowSurrogate");
            _value = (uint)char.ConvertToUtf32(highSurrogate, lowSurrogate);
        }

        public Rune(int value) : this((uint)value) { }

        public Rune(uint value)
        {
            if (!IsValid(value)) throw new ArgumentOutOfRangeException("value");
            _value = value;
        }

        public static Rune ReplacementChar => new Rune(0xFFFD, false);

        public int Value => (int)_value;
        public bool IsAscii => _value <= 0x7F;
        public bool IsBmp => _value <= 0xFFFF;
        public int Plane => (int)(_value >> 16);
        public int Utf16SequenceLength => _value <= 0xFFFF ? 1 : 2;
        public int Utf8SequenceLength => _value <= 0x7F ? 1 : _value <= 0x7FF ? 2 : _value <= 0xFFFF ? 3 : 4;

        public static bool IsValid(int value) => IsValid((uint)value);
        public static bool IsValid(uint value) => value <= 0x10FFFF && (value < 0xD800 || value > 0xDFFF);

        public static bool TryCreate(char ch, out Rune result)
        {
            if (char.IsSurrogate(ch)) { result = default; return false; }
            result = new Rune(ch, false);
            return true;
        }

        public static bool TryCreate(char highSurrogate, char lowSurrogate, out Rune result)
        {
            if (char.IsHighSurrogate(highSurrogate) && char.IsLowSurrogate(lowSurrogate))
            {
                result = new Rune((uint)char.ConvertToUtf32(highSurrogate, lowSurrogate), false);
                return true;
            }
            result = default;
            return false;
        }

        public static bool TryCreate(int value, out Rune result) => TryCreate((uint)value, out result);

        public static bool TryCreate(uint value, out Rune result)
        {
            if (IsValid(value)) { result = new Rune(value, false); return true; }
            result = default;
            return false;
        }

        public static Rune GetRuneAt(string input, int index)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (!TryGetRuneAt(input, index, out Rune rune)) throw new ArgumentException("Cannot extract a Unicode scalar value from the specified index in the input.", "index");
            return rune;
        }

        public static bool TryGetRuneAt(string input, int index, out Rune value)
        {
            if (input == null) throw new ArgumentNullException("input");
            if ((uint)index >= (uint)input.Length) throw new ArgumentOutOfRangeException("index");
            char c = input[index];
            if (!char.IsSurrogate(c)) { value = new Rune(c, false); return true; }
            if (char.IsHighSurrogate(c) && index + 1 < input.Length && char.IsLowSurrogate(input[index + 1]))
            {
                value = new Rune((uint)char.ConvertToUtf32(c, input[index + 1]), false);
                return true;
            }
            value = default;
            return false;
        }

        public static OperationStatus DecodeFromUtf16(ReadOnlySpan<char> source, out Rune result, out int charsConsumed)
        {
            if (source.IsEmpty) { result = ReplacementChar; charsConsumed = 0; return OperationStatus.NeedMoreData; }
            char c = source[0];
            if (!char.IsSurrogate(c)) { result = new Rune(c, false); charsConsumed = 1; return OperationStatus.Done; }
            if (char.IsHighSurrogate(c))
            {
                if (source.Length < 2) { result = ReplacementChar; charsConsumed = 1; return OperationStatus.NeedMoreData; }
                if (char.IsLowSurrogate(source[1]))
                {
                    result = new Rune((uint)char.ConvertToUtf32(c, source[1]), false);
                    charsConsumed = 2;
                    return OperationStatus.Done;
                }
            }
            result = ReplacementChar;
            charsConsumed = 1;
            return OperationStatus.InvalidData;
        }

        public int EncodeToUtf16(Span<char> destination)
        {
            if (!TryEncodeToUtf16(destination, out int written)) throw new ArgumentException("Destination is too short.", "destination");
            return written;
        }

        public bool TryEncodeToUtf16(Span<char> destination, out int charsWritten)
        {
            if (_value <= 0xFFFF)
            {
                if (destination.Length < 1) { charsWritten = 0; return false; }
                destination[0] = (char)_value;
                charsWritten = 1;
                return true;
            }
            if (destination.Length < 2) { charsWritten = 0; return false; }
            uint v = _value - 0x10000;
            destination[0] = (char)(0xD800 + (v >> 10));
            destination[1] = (char)(0xDC00 + (v & 0x3FF));
            charsWritten = 2;
            return true;
        }

        public int EncodeToUtf8(Span<byte> destination)
        {
            if (!TryEncodeToUtf8(destination, out int written)) throw new ArgumentException("Destination is too short.", "destination");
            return written;
        }

        public bool TryEncodeToUtf8(Span<byte> destination, out int bytesWritten)
        {
            int length = Utf8SequenceLength;
            if (destination.Length < length) { bytesWritten = 0; return false; }
            uint v = _value;
            switch (length)
            {
                case 1:
                    destination[0] = (byte)v;
                    break;
                case 2:
                    destination[0] = (byte)(0xC0 | (v >> 6));
                    destination[1] = (byte)(0x80 | (v & 0x3F));
                    break;
                case 3:
                    destination[0] = (byte)(0xE0 | (v >> 12));
                    destination[1] = (byte)(0x80 | ((v >> 6) & 0x3F));
                    destination[2] = (byte)(0x80 | (v & 0x3F));
                    break;
                default:
                    destination[0] = (byte)(0xF0 | (v >> 18));
                    destination[1] = (byte)(0x80 | ((v >> 12) & 0x3F));
                    destination[2] = (byte)(0x80 | ((v >> 6) & 0x3F));
                    destination[3] = (byte)(0x80 | (v & 0x3F));
                    break;
            }
            bytesWritten = length;
            return true;
        }

        private char Bmp(string what)
        {
            if (_value > 0xFFFF) throw new NotSupportedException("Rune." + what + " outside the Basic Multilingual Plane is not supported on RustCLR.");
            return (char)_value;
        }

        public static bool IsControl(Rune value) => value._value <= 0x1F || (value._value >= 0x7F && value._value <= 0x9F);
        public static bool IsWhiteSpace(Rune value) => value._value <= 0xFFFF && char.IsWhiteSpace((char)value._value);
        public static bool IsDigit(Rune value) => char.IsDigit(value.Bmp("IsDigit"));
        public static bool IsLetter(Rune value) => char.IsLetter(value.Bmp("IsLetter"));
        public static bool IsLetterOrDigit(Rune value) => char.IsLetterOrDigit(value.Bmp("IsLetterOrDigit"));
        public static bool IsLower(Rune value) => char.IsLower(value.Bmp("IsLower"));
        public static bool IsUpper(Rune value) => char.IsUpper(value.Bmp("IsUpper"));
        public static bool IsNumber(Rune value) => char.IsNumber(value.Bmp("IsNumber"));
        public static bool IsPunctuation(Rune value) => char.IsPunctuation(value.Bmp("IsPunctuation"));
        public static bool IsSymbol(Rune value) => char.IsSymbol(value.Bmp("IsSymbol"));
        public static bool IsSeparator(Rune value) => char.IsSeparator(value.Bmp("IsSeparator"));

        public static Rune ToUpperInvariant(Rune value) => new Rune(char.ToUpperInvariant(value.Bmp("ToUpperInvariant")), false);
        public static Rune ToLowerInvariant(Rune value) => new Rune(char.ToLowerInvariant(value.Bmp("ToLowerInvariant")), false);
        public static Rune ToUpperOrdinal(Rune value) => value._value > 0xFFFF ? value : new Rune(UpperOrdinal((char)value._value), false);
        public static Rune ToLowerOrdinal(Rune value) => value._value > 0xFFFF ? value : new Rune(LowerOrdinal((char)value._value), false);

        // `char.ToUpperOrdinal` is .NET 11 and this library builds against
        // .NET 10, so the casing comes from the same native directly.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern char UpperOrdinal(char c);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern char LowerOrdinal(char c);

        public bool Equals(Rune other) => _value == other._value;

        // .NET 11. The culture-sensitive comparisons answer as their ordinal
        // counterparts, as RustCLR's string comparisons do.
        public bool Equals(Rune other, StringComparison comparisonType)
        {
            if (_value == other._value) return true;
            if (((int)comparisonType & 1) == 0) return false;
            return ToUpperOrdinal(this)._value == ToUpperOrdinal(other)._value;
        }

        public override bool Equals(object obj) => obj is Rune other && _value == other._value;
        public override int GetHashCode() => (int)_value;
        public int CompareTo(Rune other) => _value < other._value ? -1 : _value > other._value ? 1 : 0;

        public int CompareTo(object obj)
        {
            if (obj == null) return 1;
            if (obj is Rune other) return CompareTo(other);
            throw new ArgumentException("Object must be of type Rune.");
        }

        public override string ToString()
        {
            if (_value <= 0xFFFF) return ((char)_value).ToString();
            uint v = _value - 0x10000;
            return new string(new[] { (char)(0xD800 + (v >> 10)), (char)(0xDC00 + (v & 0x3FF)) });
        }

        string IFormattable.ToString(string format, IFormatProvider formatProvider) => ToString();

        public static bool operator ==(Rune left, Rune right) => left._value == right._value;
        public static bool operator !=(Rune left, Rune right) => left._value != right._value;
        public static bool operator <(Rune left, Rune right) => left._value < right._value;
        public static bool operator <=(Rune left, Rune right) => left._value <= right._value;
        public static bool operator >(Rune left, Rune right) => left._value > right._value;
        public static bool operator >=(Rune left, Rune right) => left._value >= right._value;

        public static explicit operator Rune(char ch) => new Rune(ch);
        public static explicit operator Rune(uint value) => new Rune(value);
        public static explicit operator Rune(int value) => new Rune(value);
    }
}
