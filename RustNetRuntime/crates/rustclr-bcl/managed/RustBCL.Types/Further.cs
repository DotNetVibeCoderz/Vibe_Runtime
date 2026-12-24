using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Members of the framework's own types that take or give a type of this
// assembly, or that .NET's library calls. See the note in Loader::stand_in.
namespace RustBCL.Further
{
    // Arrays and tuples declare these two nowhere: the registry says they
    // have them (`builtin_implements`), and this is what they do.
    static class System_Collections_IStructuralEquatable
    {
        public static bool Equals(object self, object other, IEqualityComparer comparer)
        {
            if (ReferenceEquals(self, other)) return true;
            if (!Structure.Same(self, other)) return false;
            for (int i = 0, n = Structure.Length(self); i < n; i++)
                if (!comparer.Equals(Structure.At(self, i), Structure.At(other, i))) return false;
            return true;
        }

        public static int GetHashCode(object self, IEqualityComparer comparer)
        {
            if (comparer == null) throw new ArgumentNullException(nameof(comparer));
            var hash = new HashCode();
            int n = Structure.Length(self);
            for (int i = n >= 8 ? n - 8 : 0; i < n; i++) hash.Add(comparer.GetHashCode(Structure.At(self, i)));
            return hash.ToHashCode();
        }
    }

    static class System_Collections_IStructuralComparable
    {
        public static int CompareTo(object self, object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!Structure.Same(self, other))
                throw self is Array
                    ? new ArgumentException("The object is not an array with the same number of elements as the array to compare it to.", nameof(other))
                    : new ArgumentException($"Argument must be of type {self.GetType()}.", nameof(other));
            for (int i = 0, n = Structure.Length(self); i < n; i++)
            {
                int c = comparer.Compare(Structure.At(self, i), Structure.At(other, i));
                if (c != 0) return c;
            }
            return 0;
        }
    }

    /// <summary>What a number, a string, a date or an enum says of itself.</summary>
    static class System_IConvertible
    {
        public static TypeCode GetTypeCode(object self) => Type.GetTypeCode(self.GetType());
        public static string ToString(object self, IFormatProvider provider) => Convert.ToString(self, provider);
    }

    static class System_IUtf8SpanFormattable
    {
        public static bool TryFormat(object self, Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider)
        {
            var bytes = Encoding.UTF8.GetBytes(((IFormattable)self).ToString(format.Length == 0 ? null : format.ToString(), provider));
            bool fits = bytes.AsSpan().TryCopyTo(utf8Destination);
            bytesWritten = fits ? bytes.Length : 0;
            return fits;
        }
    }

    static class System_IFormattable
    {
        // What has no format of its own: a character, a version, an address.
        public static string ToString(object self, string format, IFormatProvider provider) => self.ToString();
    }

    static class System_ISpanFormattable
    {
        public static bool TryFormat(object self, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider provider)
        {
            string text = ((IFormattable)self).ToString(format.Length == 0 ? null : format.ToString(), provider);
            bool fits = text.AsSpan().TryCopyTo(destination);
            charsWritten = fits ? text.Length : 0;
            return fits;
        }
    }

    static class Structure
    {
        internal static int Length(object o) => o is Array a ? a.Length : ((ITuple)o).Length;
        internal static object At(object o, int i) => o is Array a ? a.GetValue(i) : ((ITuple)o)[i];
        internal static bool Same(object a, object b) =>
            a is Array ? b is Array && Length(a) == Length(b) : b is ITuple && a.GetType() == b.GetType();
    }

    static class System_Exception
    {
        /// <summary>What is seldom asked for, kept beside the exception.</summary>
        sealed class Kept { internal IDictionary Data; internal string HelpLink, Source; internal int? HResult; }

        static Kept Of(Exception e, bool make) => (Kept)Known.More(e, null) ?? (make ? (Kept)Known.More(e, new Kept()) : null);

        public static IDictionary get_Data(Exception e) { var k = Of(e, true); return k.Data ??= new Hashtable(); }
        public static string get_HelpLink(Exception e) => Of(e, false)?.HelpLink;
        public static void set_HelpLink(Exception e, string value) => Of(e, true).HelpLink = value;
        public static int get_HResult(Exception e) => Of(e, false)?.HResult ?? Known.Code(e);
        public static void set_HResult(Exception e, int value) => Of(e, true).HResult = value;
        public static string get_Source(Exception e) => Of(e, false)?.Source ?? get_TargetSite(e)?.Module.Assembly.GetName().Name;
        public static void set_Source(Exception e, string value) => Of(e, true).Source = value;
        public static MethodBase get_TargetSite(Exception e) => new StackTrace(e).GetFrame(0)?.GetMethod();

        public static void New(Exception self, SerializationInfo info, StreamingContext context) { ArgumentNullException.ThrowIfNull(info); }

        public static void GetObjectData(Exception e, SerializationInfo info, StreamingContext context)
        {
            ArgumentNullException.ThrowIfNull(info);
            info.AddValue("ClassName", e.GetType().ToString(), typeof(string));
            info.AddValue("Message", e.Message, typeof(string));
            info.AddValue("Data", Of(e, false)?.Data, typeof(IDictionary));
            info.AddValue("InnerException", e.InnerException, typeof(Exception));
            info.AddValue("HelpURL", e.HelpLink, typeof(string));
            info.AddValue("StackTraceString", e.StackTrace, typeof(string));
            info.AddValue("RemoteStackTraceString", null, typeof(string));
            info.AddValue("RemoteStackIndex", 0, typeof(int));
            info.AddValue("ExceptionMethod", null, typeof(string));
            info.AddValue("HResult", e.HResult);
            info.AddValue("Source", e.Source, typeof(string));
            info.AddValue("WatsonBuckets", null, typeof(byte[]));
        }
    }

    static class System_AggregateException
    {
        public static void Handle(AggregateException e, Func<Exception, bool> predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);
            var left = new List<Exception>();
            foreach (Exception inner in e.InnerExceptions) if (!predicate(inner)) left.Add(inner);
            if (left.Count > 0) throw new AggregateException(e.Message, left);
        }
    }

    static class System_ArgumentNullException
    {
        public static unsafe void ThrowIfNull(void* argument, string paramName) { if (argument == null) throw new ArgumentNullException(paramName); }
    }

    static class System_Boolean
    {
        public static bool TryParse(ReadOnlySpan<char> value, out bool result) => bool.TryParse(value.ToString(), out result);
        public static bool Parse(string s, IFormatProvider provider) => bool.Parse(s);
        public static bool Parse(ReadOnlySpan<char> s, IFormatProvider provider) => bool.Parse(s);
        public static bool TryParse(string s, IFormatProvider provider, out bool result) => bool.TryParse(s, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out bool result) => bool.TryParse(s, out result);
    }

    static class System_String
    {
        // In the system's own encoding, which is UTF-8 on all but Windows.
        public static unsafe string New(sbyte* value) => value == null ? "" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)value);
        public static unsafe string New(sbyte* value, int startIndex, int length) => New(value, startIndex, length, null);
        public static unsafe string New(sbyte* value, int startIndex, int length, System.Text.Encoding enc)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            ArgumentOutOfRangeException.ThrowIfNegative(startIndex);
            if (value == null) return length == 0 ? "" : throw new ArgumentNullException(nameof(value));
            return (enc ?? System.Text.Encoding.UTF8).GetString((byte*)value + startIndex, length);
        }
        public static string Parse(string s, IFormatProvider provider) => s ?? throw new ArgumentNullException("s");
        public static string Parse(ReadOnlySpan<char> s, IFormatProvider provider) => s.Length > 0x3FFFFFDF ? throw new FormatException("The input string was too long.") : s.ToString();
        public static bool TryParse(string s, IFormatProvider provider, out string result) { result = s; return s != null; }
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out string result) { result = s.ToString(); return true; }
        public static void CopyTo(string s, Span<char> destination) => s.AsSpan().CopyTo(destination);
        public static bool TryCopyTo(string s, Span<char> destination) => s.AsSpan().TryCopyTo(destination);
        public static string Normalize(string s) => Normal.Form(s, NormalizationForm.FormC);
        public static string Normalize(string s, NormalizationForm normalizationForm) => Normal.Form(s, normalizationForm);
        public static bool IsNormalized(string s) => Normal.Form(s, NormalizationForm.FormC) == s;
        public static bool IsNormalized(string s, NormalizationForm normalizationForm) => Normal.Form(s, normalizationForm) == s;
        // The room offered is only to save an allocation.
        public static string Create(IFormatProvider provider, Span<char> initialBuffer, ref DefaultInterpolatedStringHandler handler) => handler.ToStringAndClear();
        public static StringRuneEnumerator EnumerateRunes(string s) => new(s);
        public static int GetHashCode(ReadOnlySpan<char> value, StringComparison comparisonType) => value.ToString().GetHashCode(comparisonType);
        internal static int GetNonRandomizedHashCode(string s) => s.GetHashCode();
        internal static int GetNonRandomizedHashCode(ReadOnlySpan<char> s) => s.ToString().GetHashCode();
        internal static int GetNonRandomizedHashCodeOrdinalIgnoreCase(string s) => s.GetHashCode(StringComparison.OrdinalIgnoreCase);
        internal static int GetNonRandomizedHashCodeOrdinalIgnoreCase(ReadOnlySpan<char> s) => s.ToString().GetHashCode(StringComparison.OrdinalIgnoreCase);
        internal static ref char GetRawStringData(string s) => ref MemoryMarshal.GetReference(s.AsSpan());
        internal static ref byte GetRawStringDataAsUInt8(string s) => ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(s.AsSpan()));
        internal static unsafe string CreateStringFromEncoding(byte* bytes, int byteLength, Encoding encoding) => encoding.GetString(new ReadOnlySpan<byte>(bytes, byteLength));
    }

    static class System_ValueTuple
    {
        public static ValueTuple<A> Create<A>(A item1) => new(item1);
        public static (A, B) Create<A, B>(A item1, B item2) => (item1, item2);
        public static (A, B, C) Create<A, B, C>(A item1, B item2, C item3) => (item1, item2, item3);
        public static (A, B, C, D) Create<A, B, C, D>(A item1, B item2, C item3, D item4) => (item1, item2, item3, item4);
        public static (A, B, C, D, E) Create<A, B, C, D, E>(A item1, B item2, C item3, D item4, E item5) => (item1, item2, item3, item4, item5);
        public static (A, B, C, D, E, F) Create<A, B, C, D, E, F>(A item1, B item2, C item3, D item4, E item5, F item6) => (item1, item2, item3, item4, item5, item6);
        public static (A, B, C, D, E, F, G) Create<A, B, C, D, E, F, G>(A item1, B item2, C item3, D item4, E item5, F item6, G item7) => (item1, item2, item3, item4, item5, item6, item7);
        public static (A, B, C, D, E, F, G, H) Create<A, B, C, D, E, F, G, H>(A item1, B item2, C item3, D item4, E item5, F item6, G item7, H item8) => (item1, item2, item3, item4, item5, item6, item7, item8);
    }

    static class System_Tuple
    {
        internal static int CombineHashCodes(int a, int b) => (a << 5) + a ^ b;
        internal static int CombineHashCodes(int a, int b, int c) => CombineHashCodes(CombineHashCodes(a, b), c);
        internal static int CombineHashCodes(int a, int b, int c, int d) => CombineHashCodes(CombineHashCodes(a, b), CombineHashCodes(c, d));
        internal static int CombineHashCodes(int a, int b, int c, int d, int e) => CombineHashCodes(CombineHashCodes(a, b, c, d), e);
        internal static int CombineHashCodes(int a, int b, int c, int d, int e, int f) => CombineHashCodes(CombineHashCodes(a, b, c, d), CombineHashCodes(e, f));
        internal static int CombineHashCodes(int a, int b, int c, int d, int e, int f, int g) => CombineHashCodes(CombineHashCodes(a, b, c, d), CombineHashCodes(e, f, g));
        internal static int CombineHashCodes(int a, int b, int c, int d, int e, int f, int g, int h) => CombineHashCodes(CombineHashCodes(a, b, c, d), CombineHashCodes(e, f, g, h));
        public static Tuple<A, B, C, D, E, F, G, Tuple<H>> Create<A, B, C, D, E, F, G, H>(A item1, B item2, C item3, D item4, E item5, F item6, G item7, H item8) => new(item1, item2, item3, item4, item5, item6, item7, new Tuple<H>(item8));
    }

    static class System_DateTime
    {
        // The two readings of an hour the clock goes through twice are one here.
        internal static DateTime New(long ticks, DateTimeKind kind, bool isAmbiguousDst) => new DateTime(ticks, kind);
        internal static bool IsAmbiguousDaylightSavingTime(DateTime value) => false;
        internal static void GetDate(DateTime value, out int year, out int month, out int day) => (year, month, day) = (value.Year, value.Month, value.Day);
        internal static void GetTime(DateTime value, out int hour, out int minute, out int second, out int millisecond) => (hour, minute, second, millisecond) = (value.Hour, value.Minute, value.Second, value.Millisecond);

        internal static bool TryCreate(int year, int month, int day, int hour, int minute, int second, int millisecond, out DateTime result)
        {
            result = default;
            if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || (uint)hour > 23 || (uint)minute > 59 || (uint)second > 59 || (uint)millisecond > 999) return false;
            result = new DateTime(year, month, day, hour, minute, second, millisecond);
            return true;
        }

        public static DateTime New(DateOnly date, TimeOnly time) => date.ToDateTime(time);
        public static DateTime New(DateOnly date, TimeOnly time, DateTimeKind kind) => date.ToDateTime(time, kind);
        public static void Deconstruct(DateTime value, out DateOnly date, out TimeOnly time) => (date, time) = (DateOnly.FromDateTime(value), TimeOnly.FromDateTime(value));
    }

    static partial class System_DateOnly
    {
        internal static DateTime GetEquivalentDateTime(DateOnly value) => value.ToDateTime(default);
    }

    static partial class System_Decimal
    {
        public static int GetBits(decimal d, Span<int> destination)
        {
            if (destination.Length < 4) throw new ArgumentException("Destination is too short.", nameof(destination));
            decimal.GetBits(d).AsSpan().CopyTo(destination);
            return 4;
        }

        public static bool TryGetBits(decimal d, Span<int> destination, out int valuesWritten)
        {
            valuesWritten = destination.Length < 4 ? 0 : 4;
            return valuesWritten != 0 && GetBits(d, destination) == 4;
        }

        public static decimal New(ReadOnlySpan<int> bits) => new decimal(bits.ToArray());
    }

    static class System_BitConverter
    {
        public static bool TryWriteBytes(Span<byte> destination, bool value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, char value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, short value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, int value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, long value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, ushort value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, uint value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, ulong value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, float value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, double value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, Half value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, Int128 value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        public static bool TryWriteBytes(Span<byte> destination, UInt128 value) => System.Runtime.InteropServices.MemoryMarshal.TryWrite(destination, in value);
        static T Of<T>(ReadOnlySpan<byte> value) where T : struct =>
            value.Length < Unsafe.SizeOf<T>() ? throw new ArgumentOutOfRangeException(nameof(value)) : System.Runtime.InteropServices.MemoryMarshal.Read<T>(value);
        public static bool ToBoolean(ReadOnlySpan<byte> value) => value.Length < 1 ? throw new ArgumentOutOfRangeException(nameof(value)) : value[0] != 0;
        public static char ToChar(ReadOnlySpan<byte> value) => (char)Of<ushort>(value);
        public static short ToInt16(ReadOnlySpan<byte> value) => Of<short>(value);
        public static int ToInt32(ReadOnlySpan<byte> value) => Of<int>(value);
        public static long ToInt64(ReadOnlySpan<byte> value) => Of<long>(value);
        public static ushort ToUInt16(ReadOnlySpan<byte> value) => Of<ushort>(value);
        public static uint ToUInt32(ReadOnlySpan<byte> value) => Of<uint>(value);
        public static ulong ToUInt64(ReadOnlySpan<byte> value) => Of<ulong>(value);
        public static float ToSingle(ReadOnlySpan<byte> value) => BitConverter.Int32BitsToSingle(Of<int>(value));
        public static double ToDouble(ReadOnlySpan<byte> value) => BitConverter.Int64BitsToDouble(Of<long>(value));
        public static short HalfToInt16Bits(Half value) => (short)value.Bits;
        public static ushort HalfToUInt16Bits(Half value) => value.Bits;
        public static Half Int16BitsToHalf(short value) => new Half((ushort)value);
        public static Half UInt16BitsToHalf(ushort value) => new Half(value);
        public static byte[] GetBytes(Half value) => BitConverter.GetBytes(value.Bits);
        public static Half ToHalf(byte[] value, int startIndex) => new Half(BitConverter.ToUInt16(value, startIndex));
        public static Half ToHalf(ReadOnlySpan<byte> value) => new Half(BitConverter.ToUInt16(value));
        public static byte[] GetBytes(UInt128 value) { var b = new byte[16]; System.Buffers.Binary.BinaryPrimitives.WriteUInt128LittleEndian(b, value); return b; }
        public static byte[] GetBytes(Int128 value) => GetBytes((UInt128)value);
        static ReadOnlySpan<byte> Part(byte[] value, int startIndex)
        {
            ArgumentNullException.ThrowIfNull(value);
            if ((uint)startIndex >= (uint)value.Length) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than the size of the collection.");
            return startIndex > value.Length - 16 ? throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.", nameof(value)) : value.AsSpan(startIndex);
        }
        public static UInt128 ToUInt128(byte[] value, int startIndex) => System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(Part(value, startIndex));
        public static Int128 ToInt128(byte[] value, int startIndex) => (Int128)ToUInt128(value, startIndex);
        public static UInt128 ToUInt128(ReadOnlySpan<byte> value) => System.Buffers.Binary.BinaryPrimitives.ReadUInt128LittleEndian(value);
        public static Int128 ToInt128(ReadOnlySpan<byte> value) => (Int128)ToUInt128(value);
    }

    static class System_Memory_1
    {
        // Nothing moves here: a pointer to the first is enough.
        public static unsafe System.Buffers.MemoryHandle Pin<T>(Memory<T> memory) =>
            memory.IsEmpty ? default : new(Unsafe.AsPointer(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(memory.Span)));
    }

    static class System_ReadOnlyMemory_1
    {
        public static unsafe System.Buffers.MemoryHandle Pin<T>(ReadOnlyMemory<T> memory) =>
            memory.IsEmpty ? default : new(Unsafe.AsPointer(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(memory.Span)));
    }

    static class System_Runtime_InteropServices_MemoryMarshal
    {
        public static Memory<T> CreateFromPinnedArray<T>(T[] array, int start, int length) => array == null ? start == 0 && length == 0 ? default : throw new ArgumentOutOfRangeException() : new Memory<T>(array, start, length);
    }

    static class System_IO_File
    {
        static IOException NoLinks() => new IOException("Symbolic links are not supported here.");
        public static FileSystemInfo CreateSymbolicLink(string path, string pathToTarget) => throw NoLinks();
        public static FileSystemInfo ResolveLinkTarget(string linkPath, bool returnFinalTarget) => null;
        public static UnixFileMode GetUnixFileMode(string path) => (UnixFileMode)0x1A4;
        public static void SetUnixFileMode(string path, UnixFileMode mode) { }
    }

    static class System_IO_Directory
    {
        public static DirectoryInfo CreateDirectory(string path, UnixFileMode unixCreateMode) => Directory.CreateDirectory(path);
        public static FileSystemInfo CreateSymbolicLink(string path, string pathToTarget) => throw new IOException("Symbolic links are not supported here.");
        public static FileSystemInfo ResolveLinkTarget(string linkPath, bool returnFinalTarget) => null;
    }

    static class System_Environment
    {
        internal static void FailFast(string message, Exception exception, string errorMessage) => Environment.FailFast(message, exception);
    }

    static class System_Text_Encoding
    {
        public static unsafe int GetBytes(Encoding e, char* chars, int charCount, byte* bytes, int byteCount) => e.GetBytes(new ReadOnlySpan<char>(chars, charCount), new Span<byte>(bytes, byteCount));
        public static void New(Encoding self) { }
        public static void New(Encoding self, int codePage) => Known.Page(self, codePage);
        public static void New(Encoding self, int codePage, EncoderFallback encoderFallback, DecoderFallback decoderFallback) { Known.Page(self, codePage); Known.Fallback(self, 2, encoderFallback); Known.Fallback(self, 3, decoderFallback); }
        public static ReadOnlySpan<byte> get_Preamble(Encoding e) => e.GetPreamble();
        public static EncoderFallback get_EncoderFallback(Encoding e) => (EncoderFallback)Known.Fallback(e, 2, null) ?? (e.CodePage is 20127 or 28591 ? EncoderFallback.ReplacementFallback : Fallbacks.Odd);
        public static DecoderFallback get_DecoderFallback(Encoding e) => (DecoderFallback)Known.Fallback(e, 3, null) ?? (e.CodePage is 20127 or 28591 ? DecoderFallback.ReplacementFallback : Fallbacks.OddBytes);
        public static void set_EncoderFallback(Encoding e, EncoderFallback value) { Writable(e); ArgumentNullException.ThrowIfNull(value); Known.Fallback(e, 2, value); }
        public static void set_DecoderFallback(Encoding e, DecoderFallback value) { Writable(e); ArgumentNullException.ThrowIfNull(value); Known.Fallback(e, 3, value); }
        static void Writable(Encoding e) { if (e.IsReadOnly) throw new InvalidOperationException("Instance is read-only."); }

        static Encoding With(Encoding e, EncoderFallback encoderFallback, DecoderFallback decoderFallback)
        {
            ArgumentNullException.ThrowIfNull(encoderFallback);
            ArgumentNullException.ThrowIfNull(decoderFallback);
            var made = (Encoding)e.Clone();
            Known.Fallback(made, 2, encoderFallback);
            Known.Fallback(made, 3, decoderFallback);
            return made;
        }

        public static Encoding GetEncoding(int codepage, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => With(Encoding.GetEncoding(codepage), encoderFallback, decoderFallback);
        public static Encoding GetEncoding(string name, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => With(Encoding.GetEncoding(name), encoderFallback, decoderFallback);
        public static bool Equals(Encoding e, object value) => ReferenceEquals(e, value) || value is Encoding o && o.CodePage == e.CodePage && o.GetType() == e.GetType() && o.GetPreamble().Length == e.GetPreamble().Length && o.EncoderFallback.Equals(e.EncoderFallback) && o.DecoderFallback.Equals(e.DecoderFallback);
        public static int GetHashCode(Encoding e) => e.CodePage;

        public static EncodingInfo[] GetEncodings()
        {
            var all = new List<EncodingInfo>();
            foreach (var (page, name, said) in new[] { (1200, "utf-16", "Unicode"), (1201, "utf-16BE", "Unicode (Big-Endian)"), (12000, "utf-32", "Unicode (UTF-32)"), (12001, "utf-32BE", "Unicode (UTF-32 Big-Endian)"), (20127, "us-ascii", "US-ASCII"), (28591, "iso-8859-1", "Western European (ISO)"), (65001, "utf-8", "Unicode (UTF-8)") })
                all.Add(new EncodingInfo(null, page, name, said));
            return all.ToArray();
        }

        public static bool TryGetBytes(Encoding e, ReadOnlySpan<char> chars, Span<byte> bytes, out int bytesWritten)
        {
            byte[] made = e.GetBytes(chars.ToArray());
            bytesWritten = 0;
            if (made.Length > bytes.Length) return false;
            made.AsSpan().CopyTo(bytes);
            bytesWritten = made.Length;
            return true;
        }

        public static bool TryGetChars(Encoding e, ReadOnlySpan<byte> bytes, Span<char> chars, out int charsWritten)
        {
            char[] made = e.GetChars(bytes.ToArray());
            charsWritten = 0;
            if (made.Length > chars.Length) return false;
            made.AsSpan().CopyTo(chars);
            charsWritten = made.Length;
            return true;
        }

        internal static void ThrowBytesOverflow(Encoding e) => throw new ArgumentException("The output byte buffer is too small to contain the encoded data, encoding codepage '" + e.CodePage + "' and fallback '" + e.EncoderFallback.GetType() + "'.", "bytes");
        internal static void ThrowCharsOverflow(Encoding e) => throw new ArgumentException("The output char buffer is too small to contain the decoded characters, encoding codepage '" + e.CodePage + "' and fallback '" + e.DecoderFallback.GetType() + "'.", "chars");
    }

    /// <summary>Conversions where something other than the replacement character is wanted.</summary>
    static class Fallbacks
    {
        internal static readonly EncoderFallback Odd = new EncoderReplacementFallback("\uFFFD");
        internal static readonly DecoderFallback OddBytes = new DecoderReplacementFallback("\uFFFD");

        internal static void Strict(Encoding e)
        {
            Known.Fallback(e, 2, EncoderFallback.ExceptionFallback);
            Known.Fallback(e, 3, DecoderFallback.ExceptionFallback);
        }

        /// <summary><paramref name="by"/> is the fallback, or an encoding of the program's own.</summary>
        internal static byte[] Encode(int page, char[] chars, object by)
        {
            if (by is Encoding own)
            {
                var made = new byte[own.GetByteCount(chars, 0, chars.Length)];
                own.GetBytes(chars, 0, chars.Length, made, 0);
                return made;
            }
            Encoding plain = Encoding.GetEncoding(page);
            EncoderFallbackBuffer buffer = ((EncoderFallback)by).CreateFallbackBuffer();
            var all = new List<byte>(chars.Length + 16);
            int at = 0;
            while (Known.Unfit(page, chars, at) is >= 0 and int found)
            {
                int bad = found >> 3, size = found & 7;
                all.AddRange(plain.GetBytes(chars, at, bad - at));
                bool more = size == 2 ? buffer.Fallback(chars[bad], chars[bad + 1], bad) : buffer.Fallback(chars[bad], bad);
                if (more)
                {
                    var instead = new StringBuilder();
                    for (char c; (c = buffer.GetNextChar()) != 0;) instead.Append(c);
                    all.AddRange(plain.GetBytes(instead.ToString()));
                }
                at = bad + size;
            }
            all.AddRange(plain.GetBytes(chars, at, chars.Length - at));
            return all.ToArray();
        }

        internal static char[] Decode(int page, byte[] bytes, object by)
        {
            if (by is Encoding own)
            {
                var made = new char[own.GetCharCount(bytes, 0, bytes.Length)];
                own.GetChars(bytes, 0, bytes.Length, made, 0);
                return made;
            }
            Encoding plain = Encoding.GetEncoding(page);
            DecoderFallbackBuffer buffer = ((DecoderFallback)by).CreateFallbackBuffer();
            var all = new StringBuilder(bytes.Length + 16);
            int at = 0;
            while (Known.Invalid(page, bytes, at) is >= 0 and int found)
            {
                int bad = found >> 3, size = found & 7;
                all.Append(plain.GetChars(bytes, at, bad - at));
                if (buffer.Fallback(bytes.AsSpan(bad, size).ToArray(), bad))
                    for (char c; (c = buffer.GetNextChar()) != 0;) all.Append(c);
                at = bad + size;
            }
            all.Append(plain.GetChars(bytes, at, bytes.Length - at));
            return all.ToString().ToCharArray();
        }
    }

    static class System_Globalization_CultureInfo
    {
        // The numbers Windows gave the cultures that have one.
        const string Numbers = "ar=1 bg=2 ca=3 zh-Hans=4 cs=5 da=6 de=7 el=8 en=9 es=10 fi=11 fr=12 he=13 hu=14 is=15 it=16 ja=17 ko=18 nl=19 nb=31764 no=20 pl=21 pt=22 ro=24 ru=25 hr=26 sk=27 sv=29 th=30 tr=31 ur=32 id=33 uk=34 be=35 sl=36 et=37 lv=38 lt=39 fa=41 vi=42 hi=57 ms=62 sw=65 bn=69 ta=73 ar-SA=1025 bg-BG=1026 ca-ES=1027 zh-TW=1028 cs-CZ=1029 da-DK=1030 de-DE=1031 el-GR=1032 en-US=1033 fi-FI=1035 fr-FR=1036 he-IL=1037 hu-HU=1038 is-IS=1039 it-IT=1040 ja-JP=1041 ko-KR=1042 nl-NL=1043 nb-NO=1044 pl-PL=1045 pt-BR=1046 ro-RO=1048 ru-RU=1049 hr-HR=1050 sk-SK=1051 sv-SE=1053 th-TH=1054 tr-TR=1055 ur-PK=1056 id-ID=1057 uk-UA=1058 be-BY=1059 sl-SI=1060 et-EE=1061 lv-LV=1062 lt-LT=1063 fa-IR=1065 vi-VN=1066 hi-IN=1081 ms-MY=1086 sw-KE=1089 bn-IN=1093 ta-IN=1097 zh-CN=2052 de-CH=2055 en-GB=2057 es-MX=2058 fr-BE=2060 it-CH=2064 nl-BE=2067 pt-PT=2070 zh-HK=3076 de-AT=3079 en-AU=3081 es-ES=3082 fr-CA=3084 zh-SG=4100 en-CA=4105 fr-CH=4108 en-NZ=5129 en-IE=6153 en-ZA=7177 en-IN=16393 en-SG=18441";
        static Dictionary<string, int> numbers;

        static Dictionary<string, int> All
        {
            get
            {
                if (numbers != null) return numbers;
                var all = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [""] = 127 };
                foreach (string one in Numbers.Split(' ')) { int at = one.IndexOf('='); all[one.Substring(0, at)] = int.Parse(one.Substring(at + 1)); }
                return numbers = all;
            }
        }

        static string Named(int culture)
        {
            if (culture < 0) throw new ArgumentOutOfRangeException(nameof(culture), "Positive number required.");
            if (culture is 0 or 1024 or 2048 or 4096) return CultureInfo.CurrentCulture.Name;
            foreach (var (name, number) in All) if (number == culture) return name;
            throw new CultureNotFoundException(nameof(culture), culture + " (0x" + culture.ToString("x4") + ") is an invalid culture identifier.", "Culture is not supported.");
        }

        public static int get_LCID(CultureInfo c) => All.TryGetValue(c.Name, out int n) ? n : 4096;
        public static void New(CultureInfo self, int culture) => Known.Cultured(self, Named(culture));
        public static void New(CultureInfo self, int culture, bool useUserOverride) => Known.Cultured(self, Named(culture));
        public static CultureInfo GetCultureInfo(int culture) => CultureInfo.GetCultureInfo(Named(culture));
        public static CultureInfo GetCultureInfoByIetfLanguageTag(string name) => CultureInfo.GetCultureInfo(name);
        public static CultureInfo CreateSpecificCulture(string name) => new CultureInfo(name.Contains('-') ? name : Specific(name));
        static string Specific(string name) { foreach (var (full, _) in All) if (full.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase)) return full; return name; }

        public static CultureInfo[] GetCultures(CultureTypes types)
        {
            var all = new List<CultureInfo>();
            foreach (string name in All.Keys)
            {
                bool specific = name.IndexOf('-') > 0 && name != "zh-Hans";
                if ((types & (specific ? CultureTypes.SpecificCultures : CultureTypes.NeutralCultures)) == 0) continue;
                try { all.Add(CultureInfo.GetCultureInfo(name)); } catch (CultureNotFoundException) { }
            }
            all.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return all.ToArray();
        }

        public static CultureTypes get_CultureTypes(CultureInfo c) => (c.IsNeutralCulture ? CultureTypes.NeutralCultures : CultureTypes.SpecificCultures) | CultureTypes.InstalledWin32Cultures;
        public static bool get_UseUserOverride(CultureInfo c) => false;
        public static int get_KeyboardLayoutId(CultureInfo c) => get_LCID(c);
        public static void ClearCachedData(CultureInfo c) { }
        public static CultureInfo GetConsoleFallbackUICulture(CultureInfo c) => c;

        // The calendars are .NET's own, which this assembly may not name: they
        // name its enums.
        static object Made(string calendar) => Activator.CreateInstance(Type.GetType("System.Globalization." + calendar, true));
        public static object get_Calendar(CultureInfo c) => Made(c.Name.StartsWith("th") ? "ThaiBuddhistCalendar" : c.Name.StartsWith("fa") ? "PersianCalendar" : c.Name == "ar-SA" ? "UmAlQuraCalendar" : "GregorianCalendar");

        public static object get_OptionalCalendars(CultureInfo c)
        {
            object own = get_Calendar(c);
            var all = Array.CreateInstance(own.GetType().BaseType.Name == "Calendar" ? own.GetType().BaseType : own.GetType().BaseType.BaseType, 1);
            all.SetValue(own, 0);
            return all;
        }
    }

    static class System_Reflection_Module
    {
        public static readonly TypeFilter FilterTypeName = (t, wanted) => System_Type.Named(t, wanted, false);
        public static readonly TypeFilter FilterTypeNameIgnoreCase = (t, wanted) => System_Type.Named(t, wanted, true);

        public static string get_ScopeName(Module m) => m.Name;
        public static string get_FullyQualifiedName(Module m) => m.Assembly.Location is { Length: > 0 } at ? at : "<Unknown>";
        public static int get_MDStreamVersion(Module m) => 0x20000;
        public static int get_MetadataToken(Module m) => 1;
        public static bool IsResource(Module m) => false;
        public static Type[] GetTypes(Module m) => m.Assembly.GetTypes();
        public static Type GetType(Module m, string className) => m.Assembly.GetType(className);
        public static Type GetType(Module m, string className, bool ignoreCase) => m.Assembly.GetType(className, false, ignoreCase);
        public static Type GetType(Module m, string className, bool throwOnError, bool ignoreCase) => m.Assembly.GetType(className, throwOnError, ignoreCase);
        public static Type[] FindTypes(Module m, TypeFilter filter, object filterCriteria) => filter == null ? m.GetTypes() : Array.FindAll(m.GetTypes(), t => filter(t, filterCriteria));

        /// <summary>The same for the same assembly, though not the number the compiler wrote.</summary>
        public static Guid get_ModuleVersionId(Module m)
        {
            string name = m.Assembly.FullName;
            var bytes = new byte[16];
            uint hash = 2166136261;
            for (int i = 0; i < 64; i++)
            {
                hash = (hash ^ name[i % name.Length]) * 16777619 + (uint)i;
                bytes[i & 15] ^= (byte)(hash >> 13);
            }
            bytes[7] = (byte)(bytes[7] & 15 | 64);
            bytes[8] = (byte)(bytes[8] & 63 | 128);
            return new Guid(bytes);
        }
    }

    /// <summary>The program that runs, and what its runtimeconfig.json says.</summary>
    static class Program
    {
        [MethodImpl((short)0x1000)] public static extern Assembly Entry();
        [MethodImpl((short)0x1000)] public static extern string Folder();

        public static Assembly Named;
        static System.Collections.Generic.Dictionary<string, object> s_data;

        public static System.Collections.Generic.Dictionary<string, object> Data()
        {
            if (Volatile.Read(ref s_data) is { } known) return known;
            var data = new System.Collections.Generic.Dictionary<string, object> { ["APP_CONTEXT_BASE_DIRECTORY"] = Folder() };
            try
            {
                if (Entry()?.Location is { Length: > 4 } file && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(file = file.Substring(0, file.Length - 4) + ".runtimeconfig.json"))
                    Properties(File.ReadAllText(file), data);
            }
            catch (IOException) { }
            return Interlocked.CompareExchange(ref s_data, data, null) ?? data;
        }

        // "configProperties": { "NAME": value, ... }, every value as its text.
        static void Properties(string json, System.Collections.Generic.Dictionary<string, object> data)
        {
            int at = json.IndexOf("\"configProperties\"", StringComparison.Ordinal);
            if (at < 0 || (at = json.IndexOf('{', at)) < 0) return;
            at++;
            while (Skip(json, ref at) == '"')
            {
                string name = Text(json, ref at);
                if (Skip(json, ref at) != ':') return;
                at++;
                if (Skip(json, ref at) == '"') data[name] = Text(json, ref at);
                else
                {
                    int from = at;
                    while (at < json.Length && json[at] is not (',' or '}' or '{' or '[')) at++;
                    data[name] = json.Substring(from, at - from).Trim();
                }
                if (Skip(json, ref at) != ',') return;
                at++;
            }
        }

        static char Skip(string json, ref int at)
        {
            while (at < json.Length && char.IsWhiteSpace(json[at])) at++;
            return at < json.Length ? json[at] : '\0';
        }

        static string Text(string json, ref int at)
        {
            var text = new System.Text.StringBuilder();
            for (at++; at < json.Length && json[at] != '"'; at++)
            {
                char c = json[at];
                if (c == '\\' && at + 1 < json.Length)
                {
                    c = json[++at];
                    if (c == 'u' && at + 4 < json.Length) { c = (char)Convert.ToInt32(json.Substring(at + 1, 4), 16); at += 4; }
                    else c = c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => c };
                }
                text.Append(c);
            }
            at++;
            return text.ToString();
        }
    }

    static class System_AppContext
    {
        static readonly System.Collections.Generic.Dictionary<string, bool> s_switches = new();

        public static string get_BaseDirectory() => GetData("APP_CONTEXT_BASE_DIRECTORY") as string ?? Program.Folder();
        public static string get_TargetFrameworkName() => ".NETCoreApp,Version=v10.0";

        public static object GetData(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            var data = Program.Data();
            lock (data) return data.TryGetValue(name, out object value) ? value : null;
        }

        public static void SetData(string name, object data)
        {
            ArgumentNullException.ThrowIfNull(name);
            var all = Program.Data();
            lock (all) all[name] = data;
        }

        public static bool TryGetSwitch(string switchName, out bool isEnabled)
        {
            ArgumentException.ThrowIfNullOrEmpty(switchName);
            lock (s_switches) if (s_switches.TryGetValue(switchName, out isEnabled)) return true;
            isEnabled = false;
            return GetData(switchName) is string text && bool.TryParse(text, out isEnabled);
        }

        public static void SetSwitch(string switchName, bool isEnabled)
        {
            ArgumentException.ThrowIfNullOrEmpty(switchName);
            lock (s_switches) s_switches[switchName] = isEnabled;
        }
    }

    static class System_Reflection_Assembly
    {
        public static Assembly GetEntryAssembly() => Program.Named ?? Program.Entry();
        public static void SetEntryAssembly(Assembly assembly) => Program.Named = assembly;
        public static Assembly Load(AssemblyName assemblyRef)
        {
            ArgumentNullException.ThrowIfNull(assemblyRef);
            return string.IsNullOrEmpty(assemblyRef.Name) ? throw new ArgumentException("The requested assembly name was neither found in the cache nor resolved.") : Assembly.Load(assemblyRef.FullName);
        }
        public static IEnumerable<Module> get_Modules(Assembly a) => GetModules(a);
        public static Module[] GetModules(Assembly a) => new[] { a.ManifestModule };
        public static Module[] GetModules(Assembly a, bool getResourceModules) => GetModules(a);
        public static Module[] GetLoadedModules(Assembly a) => GetModules(a);
        public static Module[] GetLoadedModules(Assembly a, bool getResourceModules) => GetModules(a);
        public static Module GetModule(Assembly a, string name) => string.Equals(a.ManifestModule.Name, name, StringComparison.OrdinalIgnoreCase) ? a.ManifestModule : null;
        [MethodImpl((short)8)] public static Assembly GetCallingAssembly() => new StackTrace(2, false).GetFrame(0)?.GetMethod()?.Module.Assembly ?? Assembly.GetEntryAssembly();
        static readonly System.Collections.Generic.Dictionary<string, Assembly> s_satellites = new();

        // CULTURE/NAME.resources.dll beside the assembly; beside the program for one that came as bytes.
        public static Assembly GetSatelliteAssembly(Assembly a, CultureInfo culture)
        {
            ArgumentNullException.ThrowIfNull(culture);
            string name = a.GetName().Name + ".resources", home = a.Location is { Length: > 0 } at ? Path.GetDirectoryName(at) : null;
            foreach (string folder in new[] { home, AppContext.BaseDirectory })
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string file = Path.Combine(folder, culture.Name, name + ".dll");
                lock (s_satellites)
                {
                    if (s_satellites.TryGetValue(file, out Assembly known)) return known;
                    if (File.Exists(file)) return s_satellites[file] = Assembly.LoadFrom(file);
                }
            }
            throw new FileNotFoundException("Could not load file or assembly '" + name + ", Culture=" + culture.Name + "'. The system cannot find the file specified.");
        }
        public static Assembly GetSatelliteAssembly(Assembly a, CultureInfo culture, Version version) => GetSatelliteAssembly(a, culture);
    }

    static class System_Reflection_MemberInfo
    {
        public static Module get_Module(MemberInfo m) => (m as Type ?? m.DeclaringType).Assembly.ManifestModule;
        public static bool HasSameMetadataDefinitionAs(MemberInfo m, MemberInfo other) => m.MetadataToken == other.MetadataToken && m.Module.Equals(other.Module) && m.MemberType == other.MemberType;
    }

    static class System_Reflection_MethodBase
    {
        public static Type[] GetGenericArguments(MethodBase m) => m is MethodInfo i ? i.GetGenericArguments() : throw new NotSupportedException("Derived classes must provide an implementation.");
        [MethodImpl((short)8)] public static MethodBase GetCurrentMethod() => new StackTrace(2, false).GetFrame(0)?.GetMethod();
        internal static ReadOnlySpan<ParameterInfo> GetParametersAsSpan(MethodBase m) => m.GetParameters();
    }

    static class System_Reflection_TargetInvocationException
    {
        public static void New(TargetInvocationException self, Exception inner) => Known.Made(self, "Exception has been thrown by the target of an invocation.", inner);
        public static void New(TargetInvocationException self, string message, Exception inner) => Known.Made(self, message, inner);
    }

    static class System_Type
    {
        public static readonly char Delimiter = '.';
        public static readonly MemberFilter FilterName = (m, wanted) => Named(m, wanted, false);
        public static readonly MemberFilter FilterNameIgnoreCase = (m, wanted) => Named(m, wanted, true);
        public static readonly MemberFilter FilterAttribute = (m, wanted) => wanted switch
        {
            null => throw new InvalidFilterCriteriaException("An Int32 must be provided for the filter criteria."),
            int or MethodAttributes when m is MethodBase method => Has((int)method.Attributes, (int)wanted, 7, 0x10 | 0x20 | 0x40 | 0x400 | 0x800),
            int or FieldAttributes when m is FieldInfo field => Has((int)field.Attributes, (int)wanted, 7, 0x10 | 0x20 | 0x40 | 0x80 | 0x2000),
            _ => false,
        };

        /// <summary>The access is this one, if any is asked for, and every flag that is asked for is there.</summary>
        static bool Has(int attributes, int wanted, int access, int flags) =>
            ((wanted & access) == 0 || (attributes & access) == (wanted & access)) && (attributes & wanted & flags) == (wanted & flags);

        internal static bool Named(MemberInfo m, object wanted, bool ignoreCase)
        {
            if (wanted is not string name) throw new InvalidFilterCriteriaException("A String must be provided for the filter criteria.");
            var how = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            name = name.Trim();
            return name.EndsWith('*') ? m.Name.StartsWith(name.Substring(0, name.Length - 1), how) : m.Name.Equals(name, how);
        }

        // The parameters of this method stand for any method's.
        static void Any<A, B, C, D, E, F, G, H>() { }
        public static Type MakeGenericMethodParameter(int position)
        {
            if (position < 0) throw new ArgumentException("Generic parameter position must be non-negative.", nameof(position));
            var all = typeof(System_Type).GetMethod(nameof(Any), BindingFlags.NonPublic | BindingFlags.Static).GetGenericArguments();
            return position < all.Length ? all[position] : throw new PlatformNotSupportedException();
        }

        public static MemberInfo GetMemberWithSameMetadataDefinitionAs(Type type, MemberInfo member)
        {
            ArgumentNullException.ThrowIfNull(member);
            foreach (MemberInfo m in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                if (m.MemberType == member.MemberType && m.Name == member.Name && m.MetadataToken == member.MetadataToken) return m;
            throw new ArgumentException("A MemberInfo that matches '" + member + "' could not be found.", nameof(member));
        }

        public static StructLayoutAttribute get_StructLayoutAttribute(Type type)
        {
            if (type.IsInterface || type.IsArray || type.IsPointer || type.IsGenericParameter) return null;
            var kind = (type.Attributes & TypeAttributes.LayoutMask) switch { TypeAttributes.ExplicitLayout => LayoutKind.Explicit, TypeAttributes.SequentialLayout => LayoutKind.Sequential, _ => LayoutKind.Auto };
            return new StructLayoutAttribute((short)kind) { Pack = 8 };
        }

        public static Type GetType(string typeName, Func<AssemblyName, Assembly> assemblyResolver, Func<Assembly, string, bool, Type> typeResolver) => GetType(typeName, assemblyResolver, typeResolver, false, false);
        public static Type GetType(string typeName, Func<AssemblyName, Assembly> assemblyResolver, Func<Assembly, string, bool, Type> typeResolver, bool throwOnError) => GetType(typeName, assemblyResolver, typeResolver, throwOnError, false);
        public static Type GetType(string typeName, Func<AssemblyName, Assembly> assemblyResolver, Func<Assembly, string, bool, Type> typeResolver, bool throwOnError, bool ignoreCase)
        {
            ArgumentNullException.ThrowIfNull(typeName);
            int depth = 0, comma = -1;
            for (int i = 0; i < typeName.Length && comma < 0; i++)
                if (typeName[i] == '[') depth++;
                else if (typeName[i] == ']') depth--;
                else if (typeName[i] == ',' && depth == 0) comma = i;
            string name = comma < 0 ? typeName : typeName.Substring(0, comma).Trim();
            Assembly from = comma >= 0 && assemblyResolver != null ? assemblyResolver(new AssemblyName(typeName.Substring(comma + 1).Trim())) : null;
            Type found = typeResolver != null ? typeResolver(from, name, ignoreCase) : from != null ? from.GetType(name, false, ignoreCase) : Type.GetType(typeName, false, ignoreCase);
            return found ?? (throwOnError ? throw new TypeLoadException("Could not load type '" + name + "' from assembly '" + (from?.FullName ?? "System.Private.CoreLib") + "'.") : null);
        }

        static Exception Com() => new PlatformNotSupportedException("COM Interop is not supported on this platform.");
        public static Type GetTypeFromCLSID(Guid clsid) => throw Com();
        public static Type GetTypeFromCLSID(Guid clsid, bool throwOnError) => throwOnError ? throw Com() : null;
        public static Type GetTypeFromProgID(string progID) => null;
        public static Type GetTypeFromProgID(string progID, bool throwOnError) => throwOnError ? throw Com() : null;
    }

    static class System_Attribute
    {
        static IEnumerable<object> Values(Attribute a)
        {
            for (Type t = a.GetType(); t != null && t != typeof(Attribute); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) yield return f.GetValue(a);
        }

        public static int GetHashCode(Attribute a)
        {
            foreach (object v in Values(a)) if (v != null && !v.GetType().IsArray) return v.GetHashCode();
            return a.GetType().GetHashCode();
        }

        public static bool Equals(Attribute a, object obj)
        {
            if (obj == null || obj.GetType() != a.GetType()) return false;
            using var one = Values(a).GetEnumerator();
            using var two = Values((Attribute)obj).GetEnumerator();
            while (one.MoveNext() && two.MoveNext())
            {
                if (one.Current is Array x && two.Current is Array y)
                {
                    if (x.Length != y.Length) return false;
                    for (int i = 0; i < x.Length; i++) if (!Equals(x.GetValue(i), y.GetValue(i))) return false;
                }
                else if (!object.Equals(one.Current, two.Current)) return false;
            }
            return true;
        }
    }

    static class System_Threading_Tasks_TaskFactory
    {
        public static Task ContinueWhenAll<T>(TaskFactory f, Task<T>[] tasks, Action<Task<T>[]> continuationAction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler) => Task.WhenAll(tasks).ContinueWith(_ => continuationAction(tasks), cancellationToken);
        public static Task ContinueWhenAll<T>(TaskFactory f, Task<T>[] tasks, Action<Task<T>[]> continuationAction, TaskContinuationOptions continuationOptions) => Task.WhenAll(tasks).ContinueWith(_ => continuationAction(tasks));
        public static Task ContinueWhenAll(TaskFactory f, Task[] tasks, Action<Task[]> continuationAction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler) => Task.WhenAll(tasks).ContinueWith(_ => continuationAction(tasks), cancellationToken);
        public static Task<R> ContinueWhenAll<R>(TaskFactory f, Task[] tasks, Func<Task[], R> continuationFunction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler) => Task.WhenAll(tasks).ContinueWith(_ => continuationFunction(tasks), cancellationToken);
        public static Task<R> ContinueWhenAll<R>(TaskFactory f, Task[] tasks, Func<Task[], R> continuationFunction, TaskContinuationOptions continuationOptions) => Task.WhenAll(tasks).ContinueWith(_ => continuationFunction(tasks));
        public static Task<R> ContinueWhenAll<T, R>(TaskFactory f, Task<T>[] tasks, Func<Task<T>[], R> continuationFunction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler) => Task.WhenAll(tasks).ContinueWith(_ => continuationFunction(tasks), cancellationToken);
        public static Task<R> ContinueWhenAll<T, R>(TaskFactory f, Task<T>[] tasks, Func<Task<T>[], R> continuationFunction, TaskContinuationOptions continuationOptions) => Task.WhenAll(tasks).ContinueWith(_ => continuationFunction(tasks));
    }

    static class System_Runtime_CompilerServices_DefaultInterpolatedStringHandler
    {
        // The room offered is only to save an allocation.
        public static DefaultInterpolatedStringHandler New(int literalLength, int formattedCount, IFormatProvider provider, Span<char> initialBuffer) => new(literalLength, formattedCount, provider);
        public static ReadOnlySpan<char> get_Text(DefaultInterpolatedStringHandler handler) => handler.ToString().AsSpan();
    }

    static class System_Collections_Generic_CollectionExtensions
    {
        public static void AddRange<T>(List<T> list, params ReadOnlySpan<T> source) { ArgumentNullException.ThrowIfNull(list); foreach (T item in source) list.Add(item); }
        public static void InsertRange<T>(List<T> list, int index, params ReadOnlySpan<T> source) { ArgumentNullException.ThrowIfNull(list); list.InsertRange(index, source.ToArray()); }
        public static void CopyTo<T>(List<T> list, Span<T> destination) { ArgumentNullException.ThrowIfNull(list); list.ToArray().AsSpan().CopyTo(destination); }
    }

    static class System_IO_Stream
    {
        internal static void ValidateBufferArguments(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), "Non-negative number required.");
            if ((uint)count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count), "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        internal static void ValidateCopyToArguments(Stream destination, int bufferSize)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
            if (destination.CanWrite) return;
            throw destination.CanRead ? new NotSupportedException("Stream does not support writing.") : new ObjectDisposedException(destination.GetType().Name, "Cannot access a closed Stream.");
        }

        [MethodImpl((short)8)] internal static SemaphoreSlim EnsureAsyncActiveSemaphoreInitialized(Stream s) => Gate.For(s);

        static class Gate
        {
            static readonly ConditionalWeakTable<Stream, SemaphoreSlim> gates = new();
            internal static SemaphoreSlim For(Stream s) => gates.GetValue(s, _ => new SemaphoreSlim(1, 1));
        }
    }

}
