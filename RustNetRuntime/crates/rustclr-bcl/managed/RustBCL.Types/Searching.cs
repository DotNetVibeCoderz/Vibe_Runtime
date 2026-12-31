using System;
using System.Collections.Generic;

namespace System.Buffers
{
    /// <summary>A set of values to look for. Bytes and characters are one bit each.</summary>
    public class SearchValues<T> where T : IEquatable<T>
    {
        internal readonly byte[] Bits;
        internal readonly HashSet<T> Set;

        internal SearchValues(byte[] bits) { Bits = bits; }
        internal SearchValues(HashSet<T> set) { Set = set; }

        public bool Contains(T value)
        {
            if (Bits == null) return Set.Contains(value);
            int n = (object)value is char c ? c : (byte)(object)value;
            return n >> 3 < Bits.Length && (Bits[n >> 3] >> (n & 7) & 1) != 0;
        }

        /// <summary>Where the first or last value is that is, or is not, in the set.</summary>
        internal int Find(ReadOnlySpan<T> span, bool outside, bool last)
        {
            if (Bits != null) return RustBCL.Further.Known.Find(span, Bits, outside, last);
            if (last)
            {
                for (int i = span.Length - 1; i >= 0; i--) if (Set.Contains(span[i]) != outside) return i;
                return -1;
            }
            for (int i = 0; i < span.Length; i++) if (Set.Contains(span[i]) != outside) return i;
            return -1;
        }
    }

    /// <summary>Strings to find inside a text.</summary>
    sealed class SearchTexts : SearchValues<string>
    {
        readonly string[] texts;
        readonly StringComparison how;

        internal SearchTexts(HashSet<string> set, StringComparison how) : base(set)
        {
            texts = new string[set.Count];
            set.CopyTo(texts);
            this.how = how;
        }

        internal int Find(ReadOnlySpan<char> span)
        {
            for (int i = 0; i <= span.Length; i++)
                foreach (string t in texts)
                    if (span.Length - i >= t.Length && span.Slice(i, t.Length).Equals(t.AsSpan(), how)) return i;
            return -1;
        }
    }

    public static class SearchValues
    {
        public static SearchValues<byte> Create(params ReadOnlySpan<byte> values)
        {
            var bits = new byte[32];
            foreach (byte b in values) bits[b >> 3] |= (byte)(1 << (b & 7));
            return new SearchValues<byte>(bits);
        }

        public static SearchValues<char> Create(params ReadOnlySpan<char> values)
        {
            int top = 0;
            foreach (char c in values) if (c > top) top = c;
            // No longer than the highest character needs; the rest is not there.
            var bits = new byte[Math.Max(16, (top >> 3) + 1)];
            foreach (char c in values) bits[c >> 3] |= (byte)(1 << (c & 7));
            return new SearchValues<char>(bits);
        }

        public static SearchValues<string> Create(ReadOnlySpan<string> values, StringComparison comparisonType)
        {
            if (comparisonType != StringComparison.Ordinal && comparisonType != StringComparison.OrdinalIgnoreCase)
                throw new ArgumentException("The SearchValues<string> can only be created with StringComparison.Ordinal or StringComparison.OrdinalIgnoreCase.", nameof(comparisonType));
            var set = new HashSet<string>(comparisonType == StringComparison.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            foreach (string s in values) set.Add(s ?? throw new ArgumentNullException(nameof(values)));
            return new SearchTexts(set, comparisonType);
        }
    }
}

namespace RustBCL.Further
{
    using System.Buffers;

    /// <summary>Natives of rustclr-bcl/src/types.rs.</summary>
    static class Known
    {
        /// <summary>The machine's memory, what is free of it, what the heap holds, its collections. 0 and -1: not known.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern long[] Memory();

        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern int Find<T>(ReadOnlySpan<T> span, byte[] bits, bool outside, bool last);

        /// <summary>Runs a body for 0, 1, 2 ... on the threads of the pool and waits for them.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern void Run(Action<int> part, int parts);

        /// <summary>The calls in progress, or the way an exception came: method, IL offset, file and line of each.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern object[] Steps(Exception e);

        /// <summary>Whether a debugger is there; and stops for it where the caller goes on.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern bool Debugged(bool stop);

        /// <summary>The object kept beside an exception; one given is put there.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern object More(Exception e, object set);

        /// <summary>The HResult .NET gives exceptions of its type.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern int Code(Exception e);

        /// <summary>Fills in what a constructor would.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern void Made(Exception e, string message, Exception inner);

        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern void Cultured(System.Globalization.CultureInfo culture, string name);

        /// <summary>An encoding's fallback, 2 for the encoder's and 3 for the decoder's; one given is put there.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern object Fallback(System.Text.Encoding e, int which, object set);

        /// <summary>Keeps the code page an encoding of the program's was made with.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern void Page(System.Text.Encoding e, int page);

        /// <summary>The next characters a code page has no bytes for: where, times eight, and how many; or -1.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern int Unfit(int page, char[] chars, int from);

        /// <summary>The next bytes that are no text in a code page, told the same way.</summary>
        [System.Runtime.CompilerServices.MethodImpl((short)4096)]
        internal static extern int Invalid(int page, byte[] bytes, int from);
    }

    static partial class System_MemoryExtensions
    {
        public static System.Text.SpanLineEnumerator EnumerateLines(ReadOnlySpan<char> span) => new(span);
        public static System.Text.SpanLineEnumerator EnumerateLines(Span<char> span) => new(span);
        public static System.Text.SpanRuneEnumerator EnumerateRunes(ReadOnlySpan<char> span) => new(span);
        public static System.Text.SpanRuneEnumerator EnumerateRunes(Span<char> span) => new(span);
        public static SpanSplitEnumerator__of__MemoryExtensions<T> Split<T>(ReadOnlySpan<T> source, T separator) where T : IEquatable<T> => new(source, new[] { separator }, 1, null);
        public static SpanSplitEnumerator__of__MemoryExtensions<T> Split<T>(ReadOnlySpan<T> source, ReadOnlySpan<T> separator) where T : IEquatable<T> => new(source, separator, separator.Length > 0 ? separator.Length : -1, null);
        public static SpanSplitEnumerator__of__MemoryExtensions<T> SplitAny<T>(ReadOnlySpan<T> source, ReadOnlySpan<T> separators) where T : IEquatable<T> => new(source, separators.Length == 0 && typeof(T) == typeof(char) ? (T[])(object)White : separators, 0, null);
        public static SpanSplitEnumerator__of__MemoryExtensions<T> SplitAny<T>(ReadOnlySpan<T> source, SearchValues<T> separators) where T : IEquatable<T> => new(source, default, 0, separators ?? throw new ArgumentNullException(nameof(separators)));
        static readonly char[] White = "\t\n\v\f\r\u0020\u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000".ToCharArray();
        public static bool TryWrite(Span<char> destination, ref TryWriteInterpolatedStringHandler__of__MemoryExtensions handler, out int charsWritten) { charsWritten = handler.Fits ? handler.Used : 0; return handler.Fits; }
        public static bool TryWrite(Span<char> destination, IFormatProvider provider, ref TryWriteInterpolatedStringHandler__of__MemoryExtensions handler, out int charsWritten) { charsWritten = handler.Fits ? handler.Used : 0; return handler.Fits; }

        public static int IndexOfAny<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, false);
        public static int IndexOfAny<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, false);
        public static int IndexOfAnyExcept<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, false);
        public static int IndexOfAnyExcept<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, false);
        public static int LastIndexOfAny<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, true);
        public static int LastIndexOfAny<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, true);
        public static int LastIndexOfAnyExcept<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, true);
        public static int LastIndexOfAnyExcept<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, true);
        public static bool ContainsAny<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, false) >= 0;
        public static bool ContainsAny<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, false, false) >= 0;
        public static bool ContainsAnyExcept<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, false) >= 0;
        public static bool ContainsAnyExcept<T>(Span<T> span, SearchValues<T> values) where T : IEquatable<T> => values.Find(span, true, false) >= 0;
        public static int IndexOfAny(ReadOnlySpan<char> span, SearchValues<string> values) => ((SearchTexts)values).Find(span);
        public static int IndexOfAny(Span<char> span, SearchValues<string> values) => ((SearchTexts)values).Find(span);
        public static bool ContainsAny(ReadOnlySpan<char> span, SearchValues<string> values) => ((SearchTexts)values).Find(span) >= 0;
        public static bool ContainsAny(Span<char> span, SearchValues<string> values) => ((SearchTexts)values).Find(span) >= 0;

        public static int CountAny<T>(ReadOnlySpan<T> span, SearchValues<T> values) where T : IEquatable<T>
        {
            int n = 0;
            foreach (T v in span) if (values.Contains(v)) n++;
            return n;
        }

        public static void ReplaceAny<T>(Span<T> span, SearchValues<T> values, T newValue) where T : IEquatable<T>
        {
            for (int i = 0; i < span.Length; i++) if (values.Contains(span[i])) span[i] = newValue;
        }

        public static void ReplaceAnyExcept<T>(Span<T> span, SearchValues<T> values, T newValue) where T : IEquatable<T>
        {
            for (int i = 0; i < span.Length; i++) if (!values.Contains(span[i])) span[i] = newValue;
        }
    }
}

namespace System.Globalization
{
    public static class GlobalizationExtensions
    {
        public static StringComparer GetStringComparer(this CompareInfo compareInfo, CompareOptions options)
        {
            ArgumentNullException.ThrowIfNull(compareInfo);
            if (options == CompareOptions.Ordinal) return StringComparer.Ordinal;
            if (options == CompareOptions.OrdinalIgnoreCase) return StringComparer.OrdinalIgnoreCase;
            const CompareOptions Known = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth | CompareOptions.NumericOrdering | CompareOptions.StringSort;
            if ((options & ~Known) != 0) throw new ArgumentException("Value of flags is invalid.", nameof(options));
            return StringComparer.Create(CultureInfo.GetCultureInfo(compareInfo.Name), options);
        }
    }
}
