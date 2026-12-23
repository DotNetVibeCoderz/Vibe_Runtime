// The enumerators and lookups .NET has as structs of their own, many of them
// nested in a type that is native here: `X__of__Y_n` is `Y`n+X` to the loader.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace System.Text
{
    public ref struct SpanLineEnumerator : IEnumerator<ReadOnlySpan<char>>
    {
        ReadOnlySpan<char> rest, now;
        bool more;
        internal SpanLineEnumerator(ReadOnlySpan<char> buffer) { rest = buffer; now = default; more = true; }
        public readonly ReadOnlySpan<char> Current => now;
        public readonly SpanLineEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (!more) { now = default; return false; }
            for (int i = 0; i < rest.Length; i++)
            {
                char c = rest[i];
                if (c is not ('\n' or '\r' or '\f' or '\u0085' or '\u2028' or '\u2029')) continue;
                now = rest.Slice(0, i);
                rest = rest.Slice(i + (c == '\r' && i + 1 < rest.Length && rest[i + 1] == '\n' ? 2 : 1));
                return true;
            }
            now = rest;
            rest = default;
            more = false;
            return true;
        }

        readonly object IEnumerator.Current => throw new NotSupportedException();
        readonly void IEnumerator.Reset() => throw new NotSupportedException();
        readonly void IDisposable.Dispose() { }
    }

    public ref struct SpanRuneEnumerator : IEnumerator<Rune>
    {
        ReadOnlySpan<char> rest;
        Rune now;
        internal SpanRuneEnumerator(ReadOnlySpan<char> buffer) { rest = buffer; now = default; }
        public readonly Rune Current => now;
        public readonly SpanRuneEnumerator GetEnumerator() => this;
        public bool MoveNext()
        {
            if (rest.IsEmpty) { now = default; return false; }
            Rune.DecodeFromUtf16(rest, out now, out int used);
            rest = rest.Slice(used);
            return true;
        }
        readonly object IEnumerator.Current => now;
        readonly void IEnumerator.Reset() => throw new NotSupportedException();
        readonly void IDisposable.Dispose() { }
    }

    public struct StringRuneEnumerator : IEnumerable<Rune>, IEnumerator<Rune>
    {
        readonly string text;
        Rune now;
        int at;
        internal StringRuneEnumerator(string value) { text = value; now = default; at = 0; }
        public readonly Rune Current => now;
        public readonly StringRuneEnumerator GetEnumerator() => this;
        public bool MoveNext()
        {
            if ((uint)at >= (uint)text.Length) { now = default; return false; }
            char c = text[at++];
            if (char.IsHighSurrogate(c) && at < text.Length && char.IsLowSurrogate(text[at])) now = new Rune(c, text[at++]);
            else now = char.IsSurrogate(c) ? Rune.ReplacementChar : new Rune(c);
            return true;
        }
        readonly object IEnumerator.Current => now;
        void IEnumerator.Reset() { now = default; at = 0; }
        readonly void IDisposable.Dispose() { }
        readonly IEnumerator IEnumerable.GetEnumerator() => this;
        readonly IEnumerator<Rune> IEnumerable<Rune>.GetEnumerator() => this;
    }
}

namespace System.Text.Unicode
{
    /// <summary>What a reader takes for one character: a letter with its marks, a syllable, an emoji of several parts.</summary>
    static class TextSegmentationUtility
    {
        internal static int GetLengthOfFirstUtf16ExtendedGraphemeCluster(ReadOnlySpan<char> input)
        {
            if (input.Length < 2) return input.Length;
            Rune.DecodeFromUtf16(input, out Rune first, out int at);
            if (first.Value == '\r') return input[1] == '\n' ? 2 : 1;
            if (Ends(first)) return at;
            Rune last = first;
            int flags = Flag(first) ? 1 : 0;
            bool picture = Picture(first), joined = false;
            while (at < input.Length)
            {
                Rune.DecodeFromUtf16(input.Slice(at), out Rune next, out int used);
                bool goes = next.Value == 0x200D || Extends(next)
                    || joined && Picture(next)
                    || Flag(next) && (flags & 1) == 1
                    || Hangul(last, next);
                if (!goes) break;
                joined = next.Value == 0x200D && picture;
                if (Picture(next)) picture = true;
                if (Flag(next)) flags++;
                last = next;
                at += used;
            }
            return at;
        }

        static bool Ends(Rune r) => (int)Rune.GetUnicodeCategory(r) is >= 12 and <= 14;    // Zl, Zp, Cc
        static bool Extends(Rune r) => r.Value is 0x200C or >= 0x1F3FB and <= 0x1F3FF or >= 0xE0020 and <= 0xE007F or 0xFF9E or 0xFF9F
            || (int)Rune.GetUnicodeCategory(r) is >= 5 and <= 7;    // Mn, Mc, Me
        static bool Flag(Rune r) => r.Value is >= 0x1F1E6 and <= 0x1F1FF;
        static bool Picture(Rune r) => r.Value is 0xA9 or 0xAE or 0x203C or 0x2049 or 0x2122 or 0x2139 or >= 0x2194 and <= 0x21AA or >= 0x231A and <= 0x23FF or >= 0x25AA and <= 0x27BF
            or 0x2934 or 0x2935 or >= 0x2B05 and <= 0x2B55 or 0x3030 or 0x303D or 0x3297 or 0x3299 or >= 0x1F000 and <= 0x1FAFF && !(r.Value is >= 0x1F1E6 and <= 0x1F1FF or >= 0x1F3FB and <= 0x1F3FF);

        /// <summary>L, V and T jamo that make one syllable.</summary>
        static bool Hangul(Rune a, Rune b)
        {
            int x = a.Value, y = b.Value;
            bool lead = x is >= 0x1100 and <= 0x115F, lv = x is >= 0xAC00 and <= 0xD7A3 && (x - 0xAC00) % 28 == 0, lvt = x is >= 0xAC00 and <= 0xD7A3 && !lv;
            bool vowel = y is >= 0x1160 and <= 0x11A7, tail = y is >= 0x11A8 and <= 0x11FF;
            if (lead) return y is >= 0x1100 and <= 0x115F or >= 0xAC00 and <= 0xD7A3 || vowel;
            if (lv || x is >= 0x1160 and <= 0x11A7) return vowel || tail;
            return (lvt || x is >= 0x11A8 and <= 0x11FF) && tail;
        }
    }
}

namespace System.Text.RegularExpressions
{
    public readonly ref struct ValueMatch
    {
        internal ValueMatch(int index, int length) { Index = index; Length = length; }
        public int Index { get; }
        public int Length { get; }
    }

    public ref struct ValueMatchEnumerator__of__Regex : IEnumerator<ValueMatch>
    {
        Match next, now;
        internal ValueMatchEnumerator__of__Regex(Regex regex, ReadOnlySpan<char> input, int start) { next = regex.Match(input.ToString(), start); now = null; }
        public readonly ValueMatchEnumerator__of__Regex GetEnumerator() => this;
        public readonly ValueMatch Current => new ValueMatch(now.Index, now.Length);
        public bool MoveNext()
        {
            if (!next.Success) return false;
            now = next;
            next = next.NextMatch();
            return true;
        }
        readonly object IEnumerator.Current => throw new NotSupportedException();
        readonly void IEnumerator.Reset() => throw new NotSupportedException();
        readonly void IDisposable.Dispose() { }
    }

    public ref struct ValueSplitEnumerator__of__Regex : IEnumerator<Range>
    {
        Match next;
        Range now;
        readonly int length;
        int left, from;
        internal ValueSplitEnumerator__of__Regex(Regex regex, ReadOnlySpan<char> input, int count, int start) { next = regex.Match(input.ToString(), start); length = input.Length; left = count == 0 ? int.MaxValue : count; from = 0; now = default; }
        public readonly ValueSplitEnumerator__of__Regex GetEnumerator() => this;
        public readonly Range Current => now;
        public bool MoveNext()
        {
            if (from > length) return false;
            if (left <= 1 || !next.Success) { now = from..length; from = length + 1; return true; }
            left--;
            now = from..next.Index;
            from = next.Index + next.Length;
            next = next.NextMatch();
            return true;
        }
        readonly object IEnumerator.Current => now;
        readonly void IEnumerator.Reset() => throw new NotSupportedException();
        readonly void IDisposable.Dispose() { }
    }

    /// <summary>What generated code derives from. Its pattern is run by the runtime's own engine.</summary>
    public abstract class RegexRunner
    {
        protected internal int runtextbeg, runtextend, runtextstart, runtextpos, runtrackpos, runstackpos, runcrawlpos, runtrackcount;
        protected internal string runtext;
        protected internal int[] runtrack, runstack, runcrawl;
        protected internal Match runmatch;
        protected internal Regex runregex;
        protected RegexRunner() { }
        protected internal virtual void Scan(ReadOnlySpan<char> text) => throw new NotSupportedException();
        protected virtual void Go() => throw new NotSupportedException();
        protected virtual bool FindFirstChar() => throw new NotSupportedException();
        protected virtual void InitTrackCount() { }
        protected void CheckTimeout() { }
        protected void Capture(int capnum, int start, int end) => throw new NotSupportedException();
        protected void TransferCapture(int capnum, int uncapnum, int start, int end) => throw new NotSupportedException();
        protected void Uncapture() => throw new NotSupportedException();
        protected bool IsMatched(int cap) => throw new NotSupportedException();
        protected int MatchIndex(int cap) => throw new NotSupportedException();
        protected int MatchLength(int cap) => throw new NotSupportedException();
        protected int Crawlpos() => throw new NotSupportedException();
        protected int Popcrawl() => throw new NotSupportedException();
        protected void Crawl(int i) => throw new NotSupportedException();
        protected bool IsBoundary(int index, int startpos, int endpos) => throw new NotSupportedException();
        protected bool IsECMABoundary(int index, int startpos, int endpos) => throw new NotSupportedException();
        protected static bool CharInClass(char ch, string charClass) => throw new NotSupportedException();
        protected static bool CharInSet(char ch, string @set, string category) => throw new NotSupportedException();
    }

    public abstract class RegexRunnerFactory
    {
        protected RegexRunnerFactory() { }
        protected internal abstract RegexRunner CreateInstance();
    }
}

namespace System
{
    public ref struct SpanSplitEnumerator__of__MemoryExtensions<T> : IEnumerator<Range> where T : IEquatable<T>
    {
        readonly ReadOnlySpan<T> text, wanted;
        readonly System.Buffers.SearchValues<T> set;
        readonly int width;     // Of a separator; 0 for any one of `wanted`.
        int from, to, next;

        internal SpanSplitEnumerator__of__MemoryExtensions(ReadOnlySpan<T> source, ReadOnlySpan<T> separators, int width, System.Buffers.SearchValues<T> set)
        {
            text = source;
            wanted = separators;
            this.width = width;
            this.set = set;
            from = to = next = 0;
        }

        public readonly SpanSplitEnumerator__of__MemoryExtensions<T> GetEnumerator() => this;
        public readonly ReadOnlySpan<T> Source => text;
        public readonly Range Current => new Range(from, to);

        public bool MoveNext()
        {
            if (next > text.Length || next < 0) return false;
            var rest = text.Slice(next);
            int at = set != null ? set.Find(rest, false, false) : width > 0 ? rest.IndexOf(wanted) : width == 0 && wanted.Length > 0 ? rest.IndexOfAny(wanted) : -1;
            from = next;
            if (at < 0) { to = text.Length; next = -1; }
            else { to = next + at; next = to + (width > 0 ? width : 1); }
            return true;
        }

        readonly object IEnumerator.Current => Current;
        readonly void IEnumerator.Reset() => throw new NotSupportedException();
        readonly void IDisposable.Dispose() { }
    }

    /// <summary>`span.TryWrite($"...")`.</summary>
    public ref struct TryWriteInterpolatedStringHandler__of__MemoryExtensions
    {
        readonly Span<char> to;
        readonly IFormatProvider provider;
        internal int Used;
        internal bool Fits;

        public TryWriteInterpolatedStringHandler__of__MemoryExtensions(int literalLength, int formattedCount, Span<char> destination, out bool shouldAppend) : this(literalLength, formattedCount, destination, null, out shouldAppend) { }
        public TryWriteInterpolatedStringHandler__of__MemoryExtensions(int literalLength, int formattedCount, Span<char> destination, IFormatProvider provider, out bool shouldAppend)
        {
            to = destination;
            this.provider = provider;
            Used = 0;
            Fits = shouldAppend = destination.Length >= literalLength;
        }

        bool Put(scoped ReadOnlySpan<char> text)
        {
            if (!Fits || text.Length > to.Length - Used) return Fits = false;
            text.CopyTo(to.Slice(Used));
            Used += text.Length;
            return true;
        }

        bool Put(string text, int alignment)
        {
            text ??= "";
            return Put(alignment > 0 ? text.PadLeft(alignment) : alignment < 0 ? text.PadRight(-alignment) : text);
        }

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
}

namespace System.Collections.Generic
{
    public interface IAlternateEqualityComparer<in TAlternate, T> where TAlternate : allows ref struct where T : allows ref struct
    {
        bool Equals(TAlternate alternate, T other);
        int GetHashCode(TAlternate alternate);
        T Create(TAlternate alternate);
    }

    /// <summary>The key is made each time: what .NET saves by not making one is memory, not meaning.</summary>
    static class Alternate
    {
        /// <summary>How a comparer turns another type into its keys; null when it cannot.</summary>
        internal static Func<TAlternate, TKey> Maker<TKey, TAlternate>(object comparer) where TAlternate : allows ref struct
        {
            if (comparer is IAlternateEqualityComparer<TAlternate, TKey> able) return able.Create;
            // Every comparer of .NET's own takes characters for a string.
            if (typeof(TKey) == typeof(string) && typeof(TAlternate) == typeof(ReadOnlySpan<char>) && (comparer == null || comparer is StringComparer || comparer.GetType().Namespace?.StartsWith("System", StringComparison.Ordinal) != false))
                return (Func<TAlternate, TKey>)(object)(Func<ReadOnlySpan<char>, string>)(s => s.ToString());
            return null;
        }

        internal static Func<TAlternate, TKey> Need<TKey, TAlternate>(object comparer) where TAlternate : allows ref struct
            => Maker<TKey, TAlternate>(comparer) ?? throw new InvalidOperationException("The collection's comparer does not support the requested operation.");
    }

    public readonly struct AlternateLookup__of__Dictionary_2<TKey, TValue, TAlternateKey> where TAlternateKey : allows ref struct
    {
        readonly Func<TAlternateKey, TKey> key;
        internal AlternateLookup__of__Dictionary_2(Dictionary<TKey, TValue> dictionary, Func<TAlternateKey, TKey> make) { Dictionary = dictionary; key = make; }
        public Dictionary<TKey, TValue> Dictionary { get; }
        public TValue this[TAlternateKey k] { get => Dictionary[key(k)]; set => Dictionary[key(k)] = value; }
        public bool ContainsKey(TAlternateKey k) => Dictionary.ContainsKey(key(k));
        public bool Remove(TAlternateKey k) => Dictionary.Remove(key(k));
        public bool Remove(TAlternateKey k, out TKey actualKey, out TValue value) { Actual(k, out actualKey); return Dictionary.Remove(key(k), out value); }
        public bool TryAdd(TAlternateKey k, TValue value) => Dictionary.TryAdd(key(k), value);
        public bool TryGetValue(TAlternateKey k, out TValue value) => Dictionary.TryGetValue(key(k), out value);
        public bool TryGetValue(TAlternateKey k, out TKey actualKey, out TValue value) { Actual(k, out actualKey); return Dictionary.TryGetValue(key(k), out value); }

        void Actual(TAlternateKey k, out TKey actual)
        {
            TKey made = key(k);
            actual = default;
            if (!Dictionary.ContainsKey(made)) return;
            foreach (TKey x in Dictionary.Keys) if (Dictionary.Comparer.Equals(x, made)) { actual = x; return; }
        }
    }

    public readonly struct AlternateLookup__of__HashSet_1<T, TAlternate> where TAlternate : allows ref struct
    {
        readonly Func<TAlternate, T> make;
        internal AlternateLookup__of__HashSet_1(HashSet<T> set, Func<TAlternate, T> make) { Set = set; this.make = make; }
        public HashSet<T> Set { get; }
        public bool Add(TAlternate item) => Set.Add(make(item));
        public bool Remove(TAlternate item) => Set.Remove(make(item));
        public bool Contains(TAlternate item) => Set.Contains(make(item));
        public bool TryGetValue(TAlternate equalValue, out T actualValue) => Set.TryGetValue(make(equalValue), out actualValue);
    }
}

namespace System.Collections.Concurrent
{
    using System.Collections.Generic;

    public readonly struct AlternateLookup__of__ConcurrentDictionary_2<TKey, TValue, TAlternateKey> where TAlternateKey : allows ref struct
    {
        readonly Func<TAlternateKey, TKey> key;
        internal AlternateLookup__of__ConcurrentDictionary_2(ConcurrentDictionary<TKey, TValue> dictionary, Func<TAlternateKey, TKey> make) { Dictionary = dictionary; key = make; }
        public ConcurrentDictionary<TKey, TValue> Dictionary { get; }
        public TValue this[TAlternateKey k] { get => Dictionary[key(k)]; set => Dictionary[key(k)] = value; }
        public bool ContainsKey(TAlternateKey k) => Dictionary.ContainsKey(key(k));
        public bool TryAdd(TAlternateKey k, TValue value) => Dictionary.TryAdd(key(k), value);
        public bool TryGetValue(TAlternateKey k, out TValue value) => Dictionary.TryGetValue(key(k), out value);
        public bool TryRemove(TAlternateKey k, out TValue value) => Dictionary.TryRemove(key(k), out value);
    }
}

namespace System
{
    // `foreach` over a span is compiled to indexing; these are for a program
    // that asks for the enumerator itself.
    public ref struct Enumerator__of__ReadOnlySpan_1<T>
    {
        readonly ReadOnlySpan<T> all;
        int at;
        internal Enumerator__of__ReadOnlySpan_1(ReadOnlySpan<T> span) { all = span; at = -1; }
        public bool MoveNext() { int next = at + 1; if (next >= all.Length) return false; at = next; return true; }
        public readonly ref readonly T Current => ref all[at];
    }

    public ref struct Enumerator__of__Span_1<T>
    {
        readonly Span<T> all;
        int at;
        internal Enumerator__of__Span_1(Span<T> span) { all = span; at = -1; }
        public bool MoveNext() { int next = at + 1; if (next >= all.Length) return false; at = next; return true; }
        public readonly ref T Current => ref all[at];
    }
}

namespace RustBCL.Further
{
    using System.Buffers;

    static class System_ReadOnlySpan_1 { public static Enumerator__of__ReadOnlySpan_1<T> GetEnumerator<T>(ReadOnlySpan<T> span) => new(span); }
    static class System_Span_1 { public static Enumerator__of__Span_1<T> GetEnumerator<T>(Span<T> span) => new(span); }

    static class System_Text_RegularExpressions_Regex
    {
        public static ValueMatchEnumerator__of__Regex EnumerateMatches(Regex regex, ReadOnlySpan<char> input) => new(regex, input, regex.RightToLeft ? input.Length : 0);
        public static ValueMatchEnumerator__of__Regex EnumerateMatches(Regex regex, ReadOnlySpan<char> input, int startat) => new(regex, input, startat);
        public static ValueMatchEnumerator__of__Regex EnumerateMatches(ReadOnlySpan<char> input, string pattern) => EnumerateMatches(new Regex(pattern), input);
        public static ValueMatchEnumerator__of__Regex EnumerateMatches(ReadOnlySpan<char> input, string pattern, RegexOptions options) => EnumerateMatches(new Regex(pattern, options), input);
        public static ValueMatchEnumerator__of__Regex EnumerateMatches(ReadOnlySpan<char> input, string pattern, RegexOptions options, TimeSpan matchTimeout) => EnumerateMatches(new Regex(pattern, options, matchTimeout), input);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(Regex regex, ReadOnlySpan<char> input) => new(regex, input, 0, 0);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(Regex regex, ReadOnlySpan<char> input, int count) => new(regex, input, count, 0);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(Regex regex, ReadOnlySpan<char> input, int count, int startat) => new(regex, input, count, startat);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(ReadOnlySpan<char> input, string pattern) => new(new Regex(pattern), input, 0, 0);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(ReadOnlySpan<char> input, string pattern, RegexOptions options) => new(new Regex(pattern, options), input, 0, 0);
        public static ValueSplitEnumerator__of__Regex EnumerateSplits(ReadOnlySpan<char> input, string pattern, RegexOptions options, TimeSpan matchTimeout) => new(new Regex(pattern, options), input, 0, 0);
        public static bool IsMatch(Regex regex, ReadOnlySpan<char> input) => regex.IsMatch(input.ToString());
        public static bool IsMatch(Regex regex, ReadOnlySpan<char> input, int startat) => regex.IsMatch(input.ToString(), startat);
        public static bool IsMatch(ReadOnlySpan<char> input, string pattern) => Regex.IsMatch(input.ToString(), pattern);
        public static bool IsMatch(ReadOnlySpan<char> input, string pattern, RegexOptions options) => Regex.IsMatch(input.ToString(), pattern, options);
        public static bool IsMatch(ReadOnlySpan<char> input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Regex.IsMatch(input.ToString(), pattern, options);
        public static int Count(Regex regex, ReadOnlySpan<char> input) => regex.Matches(input.ToString()).Count;
        public static int Count(Regex regex, ReadOnlySpan<char> input, int startat) => regex.Matches(input.ToString(), startat).Count;
        public static int Count(ReadOnlySpan<char> input, string pattern) => Regex.Matches(input.ToString(), pattern).Count;
        public static int Count(ReadOnlySpan<char> input, string pattern, RegexOptions options) => Regex.Matches(input.ToString(), pattern, options).Count;
        public static int Count(ReadOnlySpan<char> input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Regex.Matches(input.ToString(), pattern, options).Count;
    }

    static class System_Collections_Generic_Dictionary_2
    {
        public static AlternateLookup__of__Dictionary_2<TKey, TValue, TAlternateKey> GetAlternateLookup<TKey, TValue, TAlternateKey>(Dictionary<TKey, TValue> dictionary) where TAlternateKey : allows ref struct => new(dictionary, Alternate.Need<TKey, TAlternateKey>(dictionary.Comparer));
        public static bool TryGetAlternateLookup<TKey, TValue, TAlternateKey>(Dictionary<TKey, TValue> dictionary, out AlternateLookup__of__Dictionary_2<TKey, TValue, TAlternateKey> lookup) where TAlternateKey : allows ref struct
        {
            var make = Alternate.Maker<TKey, TAlternateKey>(dictionary.Comparer);
            lookup = make == null ? default : new(dictionary, make);
            return make != null;
        }
    }

    static class System_Collections_Generic_HashSet_1
    {
        public static AlternateLookup__of__HashSet_1<T, TAlternate> GetAlternateLookup<T, TAlternate>(HashSet<T> set) where TAlternate : allows ref struct => new(set, Alternate.Need<T, TAlternate>(set.Comparer));
        public static bool TryGetAlternateLookup<T, TAlternate>(HashSet<T> set, out AlternateLookup__of__HashSet_1<T, TAlternate> lookup) where TAlternate : allows ref struct
        {
            var make = Alternate.Maker<T, TAlternate>(set.Comparer);
            lookup = make == null ? default : new(set, make);
            return make != null;
        }
    }

    static class System_Collections_Concurrent_ConcurrentDictionary_2
    {
        public static AlternateLookup__of__ConcurrentDictionary_2<TKey, TValue, TAlternateKey> GetAlternateLookup<TKey, TValue, TAlternateKey>(ConcurrentDictionary<TKey, TValue> dictionary) where TAlternateKey : allows ref struct => new(dictionary, Alternate.Need<TKey, TAlternateKey>(dictionary.Comparer));
        public static bool TryGetAlternateLookup<TKey, TValue, TAlternateKey>(ConcurrentDictionary<TKey, TValue> dictionary, out AlternateLookup__of__ConcurrentDictionary_2<TKey, TValue, TAlternateKey> lookup) where TAlternateKey : allows ref struct
        {
            var make = Alternate.Maker<TKey, TAlternateKey>(dictionary.Comparer);
            lookup = make == null ? default : new(dictionary, make);
            return make != null;
        }
    }
}
