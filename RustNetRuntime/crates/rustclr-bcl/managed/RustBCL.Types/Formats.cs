using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security;
using System.Text;
using System.Text.Unicode;
using System.Threading;

// More of the framework's members, those that read from or write to a span.
// See Further.cs.
namespace RustBCL.Further
{
    static class Put
    {
        internal static bool In(string s, Span<char> to, out int written)
        {
            bool fits = s.TryCopyTo(to);
            written = fits ? s.Length : 0;
            return fits;
        }

        internal static bool In(string s, Span<byte> to, out int written)
        {
            if (Utf8.FromUtf16(s, to, out _, out written) == OperationStatus.Done) return true;
            written = 0;
            return false;
        }

        internal static string Text(ReadOnlySpan<byte> s) => Encoding.UTF8.GetString(s);
    }

    static partial class System_DateOnly
    {
        public static DateOnly New(int year, int month, int day, Calendar calendar) => DateOnly.FromDateTime(calendar.ToDateTime(year, month, day, 0, 0, 0, 0));
        public static DateOnly Parse(ReadOnlySpan<char> s, IFormatProvider provider) => DateOnly.Parse(s.ToString(), provider);
        public static DateOnly Parse(ReadOnlySpan<char> s, IFormatProvider provider, DateTimeStyles style) => DateOnly.Parse(s.ToString(), provider, style);
        public static DateOnly ParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, IFormatProvider provider, DateTimeStyles style) => DateOnly.ParseExact(s.ToString(), format.ToString(), provider, style);
        public static DateOnly ParseExact(ReadOnlySpan<char> s, string[] formats) => DateOnly.ParseExact(s.ToString(), formats);
        public static DateOnly ParseExact(ReadOnlySpan<char> s, string[] formats, IFormatProvider provider, DateTimeStyles style) => DateOnly.ParseExact(s.ToString(), formats, provider, style);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out DateOnly result) => DateOnly.TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, DateTimeStyles style, out DateOnly result) => DateOnly.TryParse(s.ToString(), provider, style, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, out DateOnly result) => DateOnly.TryParseExact(s.ToString(), format.ToString(), out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, IFormatProvider provider, DateTimeStyles style, out DateOnly result) => DateOnly.TryParseExact(s.ToString(), format.ToString(), provider, style, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, string[] formats, out DateOnly result) => DateOnly.TryParseExact(s.ToString(), formats, null, DateTimeStyles.None, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, string[] formats, IFormatProvider provider, DateTimeStyles style, out DateOnly result) => DateOnly.TryParseExact(s.ToString(), formats, provider, style, out result);
        public static bool TryParseExact(string s, string[] formats, out DateOnly result) => DateOnly.TryParseExact(s, formats, null, DateTimeStyles.None, out result);
        static string Shown(DateOnly d, ReadOnlySpan<char> format, IFormatProvider provider) => d.ToString(format.Length == 0 ? "d" : format.ToString(), provider);
        public static bool TryFormat(DateOnly d, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(Shown(d, format, provider), destination, out charsWritten);
        public static bool TryFormat(DateOnly d, Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(Shown(d, format, provider), utf8Destination, out bytesWritten);
    }

    static class System_TimeOnly
    {
        public static TimeOnly New(int hour, int minute, int second, int millisecond, int microsecond)
        {
            if ((uint)microsecond > 999) throw new ArgumentOutOfRangeException(null, "Hour, Minute, and Second parameters describe an un-representable DateTime.");
            return new TimeOnly(new TimeOnly(hour, minute, second, millisecond).Ticks + microsecond * TimeSpan.TicksPerMicrosecond);
        }

        public static int get_Microsecond(TimeOnly t) => (int)(t.Ticks / TimeSpan.TicksPerMicrosecond % 1000);
        public static int get_Nanosecond(TimeOnly t) => (int)(t.Ticks % TimeSpan.TicksPerMicrosecond * TimeSpan.NanosecondsPerTick);
        public static TimeOnly AddHours(TimeOnly t, double value, out int wrappedDays) => t.Add(TimeSpan.FromHours(value), out wrappedDays);
        public static TimeOnly AddMinutes(TimeOnly t, double value, out int wrappedDays) => t.Add(TimeSpan.FromMinutes(value), out wrappedDays);
        public static void Deconstruct(TimeOnly t, out int hour, out int minute) => (hour, minute) = (t.Hour, t.Minute);
        public static void Deconstruct(TimeOnly t, out int hour, out int minute, out int second) => (hour, minute, second) = (t.Hour, t.Minute, t.Second);
        public static void Deconstruct(TimeOnly t, out int hour, out int minute, out int second, out int millisecond) => (hour, minute, second, millisecond) = (t.Hour, t.Minute, t.Second, t.Millisecond);
        public static void Deconstruct(TimeOnly t, out int hour, out int minute, out int second, out int millisecond, out int microsecond) => (hour, minute, second, millisecond, microsecond) = (t.Hour, t.Minute, t.Second, t.Millisecond, get_Microsecond(t));
        public static TimeOnly Parse(ReadOnlySpan<char> s, IFormatProvider provider) => TimeOnly.Parse(s.ToString(), provider);
        public static TimeOnly Parse(ReadOnlySpan<char> s, IFormatProvider provider, DateTimeStyles style) => TimeOnly.Parse(s.ToString(), provider, style);
        public static TimeOnly ParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, IFormatProvider provider, DateTimeStyles style) => TimeOnly.ParseExact(s.ToString(), format.ToString(), provider, style);
        public static TimeOnly ParseExact(ReadOnlySpan<char> s, string[] formats) => TimeOnly.ParseExact(s.ToString(), formats);
        public static TimeOnly ParseExact(ReadOnlySpan<char> s, string[] formats, IFormatProvider provider, DateTimeStyles style) => TimeOnly.ParseExact(s.ToString(), formats, provider, style);
        public static bool TryParse(ReadOnlySpan<char> s, out TimeOnly result) => TimeOnly.TryParse(s.ToString(), out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, out TimeOnly result) => TimeOnly.TryParse(s.ToString(), provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider provider, DateTimeStyles style, out TimeOnly result) => TimeOnly.TryParse(s.ToString(), provider, style, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, out TimeOnly result) => TimeOnly.TryParseExact(s.ToString(), format.ToString(), out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, ReadOnlySpan<char> format, IFormatProvider provider, DateTimeStyles style, out TimeOnly result) => TimeOnly.TryParseExact(s.ToString(), format.ToString(), provider, style, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, string[] formats, out TimeOnly result) => TimeOnly.TryParseExact(s.ToString(), formats, null, DateTimeStyles.None, out result);
        public static bool TryParseExact(ReadOnlySpan<char> s, string[] formats, IFormatProvider provider, DateTimeStyles style, out TimeOnly result) => TimeOnly.TryParseExact(s.ToString(), formats, provider, style, out result);
        public static bool TryParseExact(string s, string[] formats, out TimeOnly result) => TimeOnly.TryParseExact(s, formats, null, DateTimeStyles.None, out result);
        static string Shown(TimeOnly t, ReadOnlySpan<char> format, IFormatProvider provider) => t.ToString(format.Length == 0 ? "t" : format.ToString(), provider);
        public static bool TryFormat(TimeOnly t, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(Shown(t, format, provider), destination, out charsWritten);
        public static bool TryFormat(TimeOnly t, Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(Shown(t, format, provider), utf8Destination, out bytesWritten);
    }

    static class System_Version
    {
        public static short get_MajorRevision(Version v) => (short)(v.Revision >> 16);
        public static short get_MinorRevision(Version v) => (short)v.Revision;
        public static Version Parse(ReadOnlySpan<char> input) => Version.Parse(input.ToString());
        public static Version Parse(ReadOnlySpan<byte> utf8Text) => Version.Parse(Put.Text(utf8Text));
        public static bool TryParse(ReadOnlySpan<char> input, out Version result) => Version.TryParse(input.ToString(), out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Version result) => Version.TryParse(Put.Text(utf8Text), out result);
        public static bool TryFormat(Version v, Span<char> destination, out int charsWritten) => Put.In(v.ToString(), destination, out charsWritten);
        public static bool TryFormat(Version v, Span<char> destination, int fieldCount, out int charsWritten) => Put.In(v.ToString(fieldCount), destination, out charsWritten);
        public static bool TryFormat(Version v, Span<byte> utf8Destination, out int bytesWritten) => Put.In(v.ToString(), utf8Destination, out bytesWritten);
        public static bool TryFormat(Version v, Span<byte> utf8Destination, int fieldCount, out int bytesWritten) => Put.In(v.ToString(fieldCount), utf8Destination, out bytesWritten);
    }

    static class System_Text_Rune
    {
        public static bool TryFormat(Rune r, Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(r.ToString(), destination, out charsWritten);
        public static bool TryFormat(Rune r, Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider) => Put.In(r.ToString(), utf8Destination, out bytesWritten);
        public static OperationStatus DecodeFromUtf8(ReadOnlySpan<byte> source, out Rune result, out int bytesConsumed)
        {
            var done = Utf8.Read(source, out int value, out bytesConsumed);
            result = new Rune(value);
            return done;
        }

        public static OperationStatus DecodeLastFromUtf8(ReadOnlySpan<byte> source, out Rune value, out int bytesConsumed)
        {
            // The last that is whole, or else the last byte by itself.
            for (int n = 1; n <= 4 && n <= source.Length; n++)
            {
                if ((source[^n] & 0xC0) == 0x80 && n < 4 && n < source.Length) continue;
                var done = DecodeFromUtf8(source[^n..], out value, out bytesConsumed);
                if (done == OperationStatus.Done && bytesConsumed == n || done == OperationStatus.NeedMoreData && bytesConsumed == n) return done;
                break;
            }
            value = Rune.ReplacementChar;
            bytesConsumed = source.Length == 0 ? 0 : 1;
            return source.Length == 0 ? OperationStatus.NeedMoreData : OperationStatus.InvalidData;
        }

        public static OperationStatus DecodeLastFromUtf16(ReadOnlySpan<char> source, out Rune result, out int charsConsumed)
        {
            result = Rune.ReplacementChar;
            charsConsumed = source.Length == 0 ? 0 : 1;
            if (source.Length == 0) return OperationStatus.NeedMoreData;
            char last = source[^1];
            if (Rune.TryCreate(last, out var one)) { result = one; return OperationStatus.Done; }
            if (char.IsHighSurrogate(last)) return OperationStatus.NeedMoreData;
            if (source.Length < 2 || !Rune.TryCreate(source[^2], last, out var two)) return OperationStatus.InvalidData;
            result = two;
            charsConsumed = 2;
            return OperationStatus.Done;
        }

        public static double GetNumericValue(Rune value) => CharUnicodeInfo.GetNumericValue(value.ToString(), 0);
        public static UnicodeCategory GetUnicodeCategory(Rune value) => CharUnicodeInfo.GetUnicodeCategory(value.Value);
        public static Rune ToLower(Rune value, CultureInfo culture) => value.IsBmp ? new Rune(char.ToLower((char)value.Value, culture)) : Rune.ToLowerInvariant(value);
        public static Rune ToUpper(Rune value, CultureInfo culture) => value.IsBmp ? new Rune(char.ToUpper((char)value.Value, culture)) : Rune.ToUpperInvariant(value);
    }

    static class System_Net_IPAddress
    {
        internal static bool Equals(IPAddress a, IPAddress b) => a.Equals((object)b);
        public static bool IsValid(ReadOnlySpan<char> ipSpan) => IPAddress.TryParse(ipSpan.ToString(), out _);
        public static bool IsValidUtf8(ReadOnlySpan<byte> utf8Text) => IPAddress.TryParse(Put.Text(utf8Text), out _);
        public static IPAddress Parse(ReadOnlySpan<char> ipSpan) => IPAddress.Parse(ipSpan.ToString());
        public static IPAddress Parse(ReadOnlySpan<byte> utf8Text) => IPAddress.Parse(Put.Text(utf8Text));
        public static bool TryParse(ReadOnlySpan<char> ipSpan, out IPAddress address) => IPAddress.TryParse(ipSpan.ToString(), out address);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out IPAddress result) => IPAddress.TryParse(Put.Text(utf8Text), out result);
        public static bool TryFormat(IPAddress a, Span<char> destination, out int charsWritten) => Put.In(a.ToString(), destination, out charsWritten);
        public static bool TryFormat(IPAddress a, Span<byte> utf8Destination, out int bytesWritten) => Put.In(a.ToString(), utf8Destination, out bytesWritten);

        public static bool TryWriteBytes(IPAddress a, Span<byte> destination, out int bytesWritten)
        {
            byte[] b = a.GetAddressBytes();
            bool fits = b.AsSpan().TryCopyTo(destination);
            bytesWritten = fits ? b.Length : 0;
            return fits;
        }
    }

    static class System_Diagnostics_StackTrace
    {
        internal static string ToString(System.Diagnostics.StackTrace trace, object how) => trace.ToString();
    }

    static class System_AppDomain
    {
        public static object GetData(AppDomain domain, string name) => AppContext.GetData(name);
        public static void SetData(AppDomain domain, string name, object data) => AppContext.SetData(name, data);
        public static bool get_IsFullyTrusted(AppDomain domain) => true;
        public static bool get_IsHomogenous(AppDomain domain) => true;
        public static bool get_ShadowCopyFiles(AppDomain domain) => false;
        public static bool IsDefaultAppDomain(AppDomain domain) => true;
    }

    static class System_Buffers_ArrayPool_1
    {
        internal static void Return<T>(ArrayPool<T> pool, T[] array, int lengthToClear)
        {
            if (lengthToClear > 0) Array.Clear(array, 0, lengthToClear);
            pool.Return(array);
        }
    }

    static class System_Collections_Hashtable
    {
        // What was written is a list of the keys and a list of the values.
        public static void New(Hashtable table, SerializationInfo info, StreamingContext context)
        {
            table.Clear();
            var keys = (object[])info.GetValue("Keys", typeof(object[]));
            var values = (object[])info.GetValue("Values", typeof(object[]));
            for (int i = 0; i < keys.Length; i++) table[keys[i]] = values[i];
        }

        public static void GetObjectData(Hashtable table, SerializationInfo info, StreamingContext context)
        {
            ArgumentNullException.ThrowIfNull(info);
            var keys = new object[table.Count];
            var values = new object[table.Count];
            table.Keys.CopyTo(keys, 0);
            table.Values.CopyTo(values, 0);
            info.AddValue("LoadFactor", 1f);
            info.AddValue("Version", 0);
            info.AddValue("HashSize", table.Count);
            info.AddValue("Keys", keys, typeof(object[]));
            info.AddValue("Values", values, typeof(object[]));
        }

        public static void OnDeserialization(Hashtable table, object sender) { }
    }

    static class System_Threading_CancellationTokenRegistration
    {
        public static bool op_Equality(CancellationTokenRegistration left, CancellationTokenRegistration right) => left.Equals(right);
        public static bool op_Inequality(CancellationTokenRegistration left, CancellationTokenRegistration right) => !left.Equals(right);
    }

    static class System_Runtime_InteropServices_Marshal
    {
        public static readonly int SystemDefaultCharSize = 2, SystemMaxDBCSCharSize = OperatingSystem.IsWindows() ? 1 : 3;

        public static bool IsComObject(object o) => o == null ? throw new ArgumentNullException(nameof(o)) : false;
        public static int GetHRForException(Exception e) => e?.HResult ?? 0;
        [ThreadStatic] static int t_invoke, t_system;
        public static int GetLastPInvokeError() => t_invoke;
        public static void SetLastPInvokeError(int error) => t_invoke = error;
        public static int GetLastSystemError() => t_system;
        public static void SetLastSystemError(int error) => t_system = error;
        public static int GetLastWin32Error() => t_invoke;
        public static string GetLastPInvokeErrorMessage() => GetPInvokeErrorMessage(t_invoke);
        public static string GetPInvokeErrorMessage(int error) => error == 0 ? "Success" : "Error " + error;
        public static int GetHRForLastWin32Error() => t_invoke <= 0 ? t_invoke : unchecked((int)0x80070000) | t_invoke & 0xFFFF;
        public static Exception GetExceptionForHR(int errorCode) => errorCode >= 0 ? null : errorCode switch
        {
            unchecked((int)0x80004001) => new NotImplementedException(),
            unchecked((int)0x80004002) => new InvalidCastException(),
            unchecked((int)0x80070002) => new System.IO.FileNotFoundException(),
            unchecked((int)0x80070005) => new UnauthorizedAccessException(),
            unchecked((int)0x8007000E) => new OutOfMemoryException(),
            unchecked((int)0x80070057) => new ArgumentException(),
            _ => new System.Runtime.InteropServices.COMException(null, errorCode),
        };
        public static Exception GetExceptionForHR(int errorCode, nint errorInfo) => GetExceptionForHR(errorCode);
        public static void ThrowExceptionForHR(int errorCode) { if (errorCode < 0) throw GetExceptionForHR(errorCode); }
        public static void ThrowExceptionForHR(int errorCode, nint errorInfo) => ThrowExceptionForHR(errorCode);
        public static bool AreComObjectsAvailableForCleanup() => false;
        static Exception None() => new PlatformNotSupportedException("COM Interop is not supported on this platform.");
        public static int Release(nint pUnk) => throw None();
        public static int AddRef(nint pUnk) => throw None();
        public static nint GetIUnknownForObject(object o) => throw None();
        public static object GetObjectForIUnknown(nint pUnk) => throw None();

        public static unsafe nint UnsafeAddrOfPinnedArrayElement(Array arr, int index) =>
            arr == null ? throw new ArgumentNullException(nameof(arr)) : (nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(arr)) + index * (Buffer.ByteLength(arr) / Math.Max(arr.Length, 1));
        public static unsafe nint UnsafeAddrOfPinnedArrayElement<T>(T[] arr, int index) =>
            arr == null ? throw new ArgumentNullException(nameof(arr)) : (nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref arr[index]);
        public static void InitHandle(System.Runtime.InteropServices.SafeHandle safeHandle, nint handle) =>
            typeof(System.Runtime.InteropServices.SafeHandle).GetMethod("SetHandle", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(safeHandle, new object[] { handle });
        public static void WriteInt16(nint ptr, char val) => System.Runtime.InteropServices.Marshal.WriteInt16(ptr, (short)val);
        public static void WriteInt16(nint ptr, int ofs, char val) => System.Runtime.InteropServices.Marshal.WriteInt16(ptr, ofs, (short)val);

        static unsafe nint Wide(SecureString s, bool task)
        {
            ArgumentNullException.ThrowIfNull(s);
            string text = s.Text;
            char* p = (char*)(task ? System.Runtime.InteropServices.Marshal.AllocCoTaskMem(2 * text.Length + 2) : System.Runtime.InteropServices.Marshal.AllocHGlobal(2 * text.Length + 2));
            for (int i = 0; i < text.Length; i++) p[i] = text[i];
            p[text.Length] = '\0';
            return (nint)p;
        }

        static unsafe void Wipe(nint s) { for (char* p = (char*)s; *p != 0; p++) *p = '\0'; }
        public static nint SecureStringToGlobalAllocUnicode(SecureString s) => Wide(s, false);
        static unsafe void Wipe8(nint s) { for (byte* p = (byte*)s; *p != 0; p++) *p = 0; }
        public static nint SecureStringToGlobalAllocAnsi(SecureString s) => s == null ? throw new ArgumentNullException(nameof(s)) : System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(s.Text);
        public static nint SecureStringToCoTaskMemAnsi(SecureString s) => SecureStringToGlobalAllocAnsi(s);
        public static void ZeroFreeGlobalAllocAnsi(nint s) { if (s == 0) return; Wipe8(s); System.Runtime.InteropServices.Marshal.FreeHGlobal(s); }
        public static void ZeroFreeCoTaskMemAnsi(nint s) => ZeroFreeGlobalAllocAnsi(s);
        public static void ZeroFreeCoTaskMemUTF8(nint s) => ZeroFreeGlobalAllocAnsi(s);
        public static nint SecureStringToCoTaskMemUnicode(SecureString s) => Wide(s, true);
        public static void ZeroFreeGlobalAllocUnicode(nint s) { if (s == 0) return; Wipe(s); System.Runtime.InteropServices.Marshal.FreeHGlobal(s); }
        public static void ZeroFreeCoTaskMemUnicode(nint s) { if (s == 0) return; Wipe(s); System.Runtime.InteropServices.Marshal.FreeCoTaskMem(s); }
    }

    static class System_Runtime_Serialization_SerializationInfo
    {
        internal static bool get_AsyncDeserializationInProgress() => false;
        /// <summary>What the token undoes is only counted by .NET.</summary>
        public static object StartDeserialization() => default(DeserializationToken);
    }

    static class System_ValueType
    {
        public static string ToString(ValueType value) => value.GetType().ToString();
        public static int GetHashCode(ValueType value)
        {
            // By its fields, as Equals compares it.
            var hash = new HashCode();
            foreach (var f in value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) hash.Add(f.GetValue(value));
            return hash.ToHashCode();
        }
    }
}
