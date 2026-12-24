using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RustBCL.Further
{
    static partial class System_MemoryExtensions
    {
        static ReadOnlySpan<T> Read<T>(Span<T> span) => span;

        public static void CopyTo<T>(T[] source, Span<T> destination) => new ReadOnlySpan<T>(source).CopyTo(destination);
        public static void CopyTo<T>(T[] source, Memory<T> destination) => new ReadOnlySpan<T>(source).CopyTo(destination.Span);

        // ---- values between two others

        static int InRange<T>(ReadOnlySpan<T> span, T low, T high, bool outside, bool last) where T : IComparable<T>
        {
            if (low == null || high == null) throw new ArgumentNullException(low == null ? "lowInclusive" : "highInclusive");
            int step = last ? -1 : 1;
            for (int i = last ? span.Length - 1 : 0; (uint)i < (uint)span.Length; i += step)
                if ((span[i] != null && span[i].CompareTo(low) >= 0 && span[i].CompareTo(high) <= 0) != outside) return i;
            return -1;
        }

        public static int IndexOfAnyInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, false);
        public static int IndexOfAnyInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, false);
        public static int IndexOfAnyExceptInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, false);
        public static int IndexOfAnyExceptInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, false);
        public static int LastIndexOfAnyInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, true);
        public static int LastIndexOfAnyInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, true);
        public static int LastIndexOfAnyExceptInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, true);
        public static int LastIndexOfAnyExceptInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, true);
        public static bool ContainsAnyInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, false) >= 0;
        public static bool ContainsAnyInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, false, false) >= 0;
        public static bool ContainsAnyExceptInRange<T>(ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, false) >= 0;
        public static bool ContainsAnyExceptInRange<T>(Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => InRange<T>(span, lowInclusive, highInclusive, true, false) >= 0;

        // ---- one value; the rest of these are natives

        static int Other<T>(ReadOnlySpan<T> span, T value, bool last)
        {
            var same = EqualityComparer<T>.Default;
            int step = last ? -1 : 1;
            for (int i = last ? span.Length - 1 : 0; (uint)i < (uint)span.Length; i += step) if (!same.Equals(span[i], value)) return i;
            return -1;
        }

        public static int IndexOfAnyExcept<T>(ReadOnlySpan<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, false);
        public static int IndexOfAnyExcept<T>(Span<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, false);
        public static int LastIndexOfAnyExcept<T>(ReadOnlySpan<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, true);
        public static int LastIndexOfAnyExcept<T>(Span<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, true);
        public static bool ContainsAnyExcept<T>(ReadOnlySpan<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, false) >= 0;
        public static bool ContainsAnyExcept<T>(Span<T> span, T value) where T : IEquatable<T> => Other<T>(span, value, false) >= 0;

        public static bool StartsWith<T>(ReadOnlySpan<T> span, T value) where T : IEquatable<T> => span.Length != 0 && EqualityComparer<T>.Default.Equals(span[0], value);
        public static bool EndsWith<T>(ReadOnlySpan<T> span, T value) where T : IEquatable<T> => span.Length != 0 && EqualityComparer<T>.Default.Equals(span[^1], value);
        public static bool StartsWith<T>(ReadOnlySpan<T> span, T value, IEqualityComparer<T> comparer) => span.Length != 0 && (comparer ?? EqualityComparer<T>.Default).Equals(span[0], value);
        public static bool EndsWith<T>(ReadOnlySpan<T> span, T value, IEqualityComparer<T> comparer) => span.Length != 0 && (comparer ?? EqualityComparer<T>.Default).Equals(span[^1], value);

        public static int CountAny<T>(ReadOnlySpan<T> span, params ReadOnlySpan<T> values) where T : IEquatable<T> => CountAny(span, values, null);
        public static int CountAny<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> values, IEqualityComparer<T> comparer)
        {
            comparer ??= EqualityComparer<T>.Default;
            int n = 0;
            foreach (T v in span) foreach (T w in values) if (comparer.Equals(v, w)) { n++; break; }
            return n;
        }

        // ---- two spans

        public static int CommonPrefixLength<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other) => CommonPrefixLength(span, other, null);
        public static int CommonPrefixLength<T>(Span<T> span, ReadOnlySpan<T> other) => CommonPrefixLength(Read(span), other, null);
        public static int CommonPrefixLength<T>(Span<T> span, ReadOnlySpan<T> other, IEqualityComparer<T> comparer) => CommonPrefixLength(Read(span), other, comparer);
        public static int CommonPrefixLength<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other, IEqualityComparer<T> comparer)
        {
            comparer ??= EqualityComparer<T>.Default;
            int n = Math.Min(span.Length, other.Length), i = 0;
            while (i < n && comparer.Equals(span[i], other[i])) i++;
            return i;
        }

        public static int SequenceCompareTo<T>(Span<T> span, ReadOnlySpan<T> other) where T : IComparable<T> => SequenceCompareTo(Read(span), other, null);
        public static int SequenceCompareTo<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other) where T : IComparable<T> => SequenceCompareTo(span, other, null);
        public static int SequenceCompareTo<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other, IComparer<T> comparer)
        {
            comparer ??= Comparer<T>.Default;
            int n = Math.Min(span.Length, other.Length);
            for (int i = 0; i < n; i++)
            {
                int c = comparer.Compare(span[i], other[i]);
                if (c != 0) return c;
            }
            return span.Length.CompareTo(other.Length);
        }

        static bool Overlap<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other, out int elementOffset)
        {
            elementOffset = 0;
            if (span.IsEmpty || other.IsEmpty) return false;
            long far = Unsafe.ByteOffset(ref MemoryMarshal.GetReference(span), ref MemoryMarshal.GetReference(other)), size = Unsafe.SizeOf<T>();
            if (far >= span.Length * size || far <= -(other.Length * size)) return false;
            if (far % size != 0) throw new ArgumentException("Overlapping spans have mismatching alignment.");
            elementOffset = (int)(far / size);
            return true;
        }

        public static bool Overlaps<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other) => Overlap(span, other, out _);
        public static bool Overlaps<T>(Span<T> span, ReadOnlySpan<T> other) => Overlap(Read(span), other, out _);
        public static bool Overlaps<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> other, out int elementOffset) => Overlap(span, other, out elementOffset);
        public static bool Overlaps<T>(Span<T> span, ReadOnlySpan<T> other, out int elementOffset) => Overlap(Read(span), other, out elementOffset);

        // ---- one value for another

        static void Room(int from, int to) { if (to < from) throw new ArgumentException("Destination is too short.", "destination"); }

        public static void Replace<T>(Span<T> span, T oldValue, T newValue) where T : IEquatable<T> => Replace(span, span, oldValue, newValue, null);
        public static void Replace<T>(Span<T> span, T oldValue, T newValue, IEqualityComparer<T> comparer) => Replace(span, span, oldValue, newValue, comparer);
        public static void Replace<T>(ReadOnlySpan<T> source, Span<T> destination, T oldValue, T newValue) where T : IEquatable<T> => Replace(source, destination, oldValue, newValue, null);
        public static void Replace<T>(ReadOnlySpan<T> source, Span<T> destination, T oldValue, T newValue, IEqualityComparer<T> comparer)
        {
            Room(source.Length, destination.Length);
            comparer ??= EqualityComparer<T>.Default;
            for (int i = 0; i < source.Length; i++) destination[i] = comparer.Equals(source[i], oldValue) ? newValue : source[i];
        }

        public static void ReplaceAny<T>(ReadOnlySpan<T> source, Span<T> destination, SearchValues<T> values, T newValue) where T : IEquatable<T>
        {
            Room(source.Length, destination.Length);
            for (int i = 0; i < source.Length; i++) destination[i] = values.Contains(source[i]) ? newValue : source[i];
        }

        public static void ReplaceAnyExcept<T>(ReadOnlySpan<T> source, Span<T> destination, SearchValues<T> values, T newValue) where T : IEquatable<T>
        {
            Room(source.Length, destination.Length);
            for (int i = 0; i < source.Length; i++) destination[i] = values.Contains(source[i]) ? source[i] : newValue;
        }

        // ---- sorting

        static void Sorted<T>(Span<T> span, IComparer<T> comparer)
        {
            T[] all = span.ToArray();
            Array.Sort(all, comparer);
            all.AsSpan().CopyTo(span);
        }

        static void Sorted<K, V>(Span<K> keys, Span<V> items, IComparer<K> comparer)
        {
            if (keys.Length != items.Length) throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.");
            K[] k = keys.ToArray();
            V[] v = items.ToArray();
            Array.Sort(k, v, comparer);
            k.AsSpan().CopyTo(keys);
            v.AsSpan().CopyTo(items);
        }

        public static void Sort<T>(Span<T> span) => Sorted(span, null);
        public static void Sort<T>(Span<T> span, Comparison<T> comparison) => Sorted(span, Comparer<T>.Create(comparison));
        public static void Sort<T, C>(Span<T> span, C comparer) where C : IComparer<T> => Sorted(span, comparer);
        public static void Sort<K, V>(Span<K> keys, Span<V> items) => Sorted(keys, items, null);
        public static void Sort<K, V>(Span<K> keys, Span<V> items, Comparison<K> comparison) => Sorted(keys, items, Comparer<K>.Create(comparison));
        public static void Sort<K, V, C>(Span<K> keys, Span<V> items, C comparer) where C : IComparer<K> => Sorted(keys, items, comparer);

        // ---- trimming

        static bool Has<T>(ReadOnlySpan<T> set, T value)
        {
            var same = EqualityComparer<T>.Default;
            foreach (T v in set) if (same.Equals(v, value)) return true;
            return false;
        }

        static (int, int) Kept<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> set, int ends)
        {
            int from = 0, to = span.Length;
            if ((ends & 1) != 0) while (from < to && Has(set, span[from])) from++;
            if ((ends & 2) != 0) while (to > from && Has(set, span[to - 1])) to--;
            return (from, to - from);
        }

        static (int, int) Kept<T>(ReadOnlySpan<T> span, T value, int ends) => Kept(span, new[] { value }.AsSpan(), ends);
        static readonly char[] Blank = "\t\n\v\f\r\u0020\u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000".ToCharArray();
        /// <summary>What .NET takes for an empty set of characters: white space.</summary>
        static ReadOnlySpan<char> Chars(ReadOnlySpan<char> set) => set.IsEmpty ? Blank : set;

        public static ReadOnlySpan<char> Trim(ReadOnlySpan<char> span, char trimChar) { var (a, n) = Kept(span, trimChar, 3); return span.Slice(a, n); }
        public static ReadOnlySpan<char> Trim(ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars) { var (a, n) = Kept(span, Chars(trimChars), 3); return span.Slice(a, n); }
        public static Span<T> Trim<T>(Span<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElement, 3); return span.Slice(a, n); }
        public static Span<T> Trim<T>(Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElements, 3); return span.Slice(a, n); }
        public static ReadOnlySpan<T> Trim<T>(ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(span, trimElement, 3); return span.Slice(a, n); }
        public static ReadOnlySpan<T> Trim<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(span, trimElements, 3); return span.Slice(a, n); }
        public static Memory<T> Trim<T>(Memory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElement, 3); return memory.Slice(a, n); }
        public static Memory<T> Trim<T>(Memory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElements, 3); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> Trim<T>(ReadOnlyMemory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElement, 3); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> Trim<T>(ReadOnlyMemory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElements, 3); return memory.Slice(a, n); }
        public static Memory<char> Trim(Memory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 3); return memory.Slice(a, n); }
        public static ReadOnlyMemory<char> Trim(ReadOnlyMemory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 3); return memory.Slice(a, n); }
        public static ReadOnlySpan<char> TrimStart(ReadOnlySpan<char> span, char trimChar) { var (a, n) = Kept(span, trimChar, 1); return span.Slice(a, n); }
        public static ReadOnlySpan<char> TrimStart(ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars) { var (a, n) = Kept(span, Chars(trimChars), 1); return span.Slice(a, n); }
        public static Span<T> TrimStart<T>(Span<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElement, 1); return span.Slice(a, n); }
        public static Span<T> TrimStart<T>(Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElements, 1); return span.Slice(a, n); }
        public static ReadOnlySpan<T> TrimStart<T>(ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(span, trimElement, 1); return span.Slice(a, n); }
        public static ReadOnlySpan<T> TrimStart<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(span, trimElements, 1); return span.Slice(a, n); }
        public static Memory<T> TrimStart<T>(Memory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElement, 1); return memory.Slice(a, n); }
        public static Memory<T> TrimStart<T>(Memory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElements, 1); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> TrimStart<T>(ReadOnlyMemory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElement, 1); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> TrimStart<T>(ReadOnlyMemory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElements, 1); return memory.Slice(a, n); }
        public static Memory<char> TrimStart(Memory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 1); return memory.Slice(a, n); }
        public static ReadOnlyMemory<char> TrimStart(ReadOnlyMemory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 1); return memory.Slice(a, n); }
        public static ReadOnlySpan<char> TrimEnd(ReadOnlySpan<char> span, char trimChar) { var (a, n) = Kept(span, trimChar, 2); return span.Slice(a, n); }
        public static ReadOnlySpan<char> TrimEnd(ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars) { var (a, n) = Kept(span, Chars(trimChars), 2); return span.Slice(a, n); }
        public static Span<T> TrimEnd<T>(Span<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElement, 2); return span.Slice(a, n); }
        public static Span<T> TrimEnd<T>(Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)span, trimElements, 2); return span.Slice(a, n); }
        public static ReadOnlySpan<T> TrimEnd<T>(ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(span, trimElement, 2); return span.Slice(a, n); }
        public static ReadOnlySpan<T> TrimEnd<T>(ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(span, trimElements, 2); return span.Slice(a, n); }
        public static Memory<T> TrimEnd<T>(Memory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElement, 2); return memory.Slice(a, n); }
        public static Memory<T> TrimEnd<T>(Memory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept((ReadOnlySpan<T>)memory.Span, trimElements, 2); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> TrimEnd<T>(ReadOnlyMemory<T> memory, T trimElement) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElement, 2); return memory.Slice(a, n); }
        public static ReadOnlyMemory<T> TrimEnd<T>(ReadOnlyMemory<T> memory, ReadOnlySpan<T> trimElements) where T : IEquatable<T> { var (a, n) = Kept(memory.Span, trimElements, 2); return memory.Slice(a, n); }
        public static Memory<char> TrimEnd(Memory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 2); return memory.Slice(a, n); }
        public static ReadOnlyMemory<char> TrimEnd(ReadOnlyMemory<char> memory) { var (a, n) = Kept<char>(memory.Span, Blank, 2); return memory.Slice(a, n); }

        // ---- text

        public static bool EqualsOrdinalIgnoreCase(ReadOnlySpan<char> span, ReadOnlySpan<char> value) => span.Equals(value, StringComparison.OrdinalIgnoreCase);
        public static bool EqualsOrdinal(ReadOnlySpan<char> span, ReadOnlySpan<char> value) => span.SequenceEqual(value);
        public static int CompareTo(ReadOnlySpan<char> span, ReadOnlySpan<char> other, StringComparison comparisonType) => string.Compare(span.ToString(), other.ToString(), comparisonType);
        public static bool Contains(ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType) => span.ToString().IndexOf(value.ToString(), comparisonType) >= 0;
        public static int IndexOf(ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType) => span.ToString().IndexOf(value.ToString(), comparisonType);
        public static int LastIndexOf(ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType) => span.ToString().LastIndexOf(value.ToString(), comparisonType);
        public static bool StartsWith(ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType) => span.ToString().StartsWith(value.ToString(), comparisonType);
        public static bool EndsWith(ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType) => span.ToString().EndsWith(value.ToString(), comparisonType);

        static int Cased(ReadOnlySpan<char> source, Span<char> destination, string cased)
        {
            if (destination.Length < source.Length) return -1;
            cased.AsSpan().CopyTo(destination);
            return source.Length;
        }

        public static int ToLower(ReadOnlySpan<char> source, Span<char> destination, CultureInfo culture) => Cased(source, destination, source.ToString().ToLower(culture ?? CultureInfo.CurrentCulture));
        public static int ToUpper(ReadOnlySpan<char> source, Span<char> destination, CultureInfo culture) => Cased(source, destination, source.ToString().ToUpper(culture ?? CultureInfo.CurrentCulture));
        public static int ToLowerInvariant(ReadOnlySpan<char> source, Span<char> destination) => Cased(source, destination, source.ToString().ToLowerInvariant());
        public static int ToUpperInvariant(ReadOnlySpan<char> source, Span<char> destination) => Cased(source, destination, source.ToString().ToUpperInvariant());

        // ---- where the pieces of a text are

        static int Pieces(ReadOnlySpan<char> source, Span<Range> destination, StringSplitOptions options, Func<string, int, int> separator)
        {
            if (((int)options & ~3) != 0) throw new ArgumentException("Value of flags is invalid.", "options");
            if (destination.IsEmpty) return 0;
            string text = source.ToString();
            bool trim = (options & StringSplitOptions.TrimEntries) != 0, none = (options & StringSplitOptions.RemoveEmptyEntries) != 0;
            int found = 0, from = 0, at = 0;
            while (true)
            {
                // The last place holds all that is left.
                int long1 = 0;
                while (at < text.Length && (long1 = separator(text, at)) <= 0) at++;
                bool last = found == destination.Length - 1;
                int start = from, end = last ? text.Length : at;
                if (last && none)
                {
                    // Empty pieces before it are not part of it.
                    int e = at;
                    int a = start;
                    if (trim) while (a < e && char.IsWhiteSpace(text[a])) a++;
                    if (a == e && at < text.Length) { from = at += long1; continue; }
                }
                if (trim)
                {
                    while (start < end && char.IsWhiteSpace(text[start])) start++;
                    while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
                }
                if (start < end || !none) destination[found++] = new Range(start, end);
                if (last || at >= text.Length) return found;
                from = at += long1;
            }
        }

        public static int Split(ReadOnlySpan<char> source, Span<Range> destination, char separator, StringSplitOptions options = StringSplitOptions.None)
            => Pieces(source, destination, options, (s, i) => s[i] == separator ? 1 : 0);

        public static int Split(ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<char> separator, StringSplitOptions options = StringSplitOptions.None)
        {
            string by = separator.ToString();
            return Pieces(source, destination, options, (s, i) => by.Length > 0 && string.CompareOrdinal(s, i, by, 0, by.Length) == 0 ? by.Length : 0);
        }

        public static int SplitAny(ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<char> separators, StringSplitOptions options = StringSplitOptions.None)
        {
            string by = separators.ToString();
            return Pieces(source, destination, options, (s, i) => by.Length == 0 ? char.IsWhiteSpace(s[i]) ? 1 : 0 : by.IndexOf(s[i]) >= 0 ? 1 : 0);
        }

        public static int SplitAny(ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<string> separators, StringSplitOptions options = StringSplitOptions.None)
        {
            string[] by = separators.ToArray();
            return Pieces(source, destination, options, (s, i) =>
            {
                if (by.Length == 0) return char.IsWhiteSpace(s[i]) ? 1 : 0;
                foreach (string b in by) if (!string.IsNullOrEmpty(b) && string.CompareOrdinal(s, i, b, 0, b.Length) == 0) return b.Length;
                return 0;
            });
        }
    }
}
