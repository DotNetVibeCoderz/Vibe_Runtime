using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace System.Globalization
{
    /// <summary>
    /// Compares text as a person sorts it. The order is the invariant culture's
    /// for every culture; what the options leave out (accents, symbols, width,
    /// the two kana) is taken out of both sides first.
    /// </summary>
    public sealed class CompareInfo
    {
        const CompareOptions Folded = CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;
        const CompareOptions Search = CompareOptions.IgnoreCase | Folded;

        readonly string _name;
        internal CompareInfo(string name) { _name = name; }
        public string Name => _name;
        public int LCID => new CultureInfo(_name).LCID;
        public static CompareInfo GetCompareInfo(string name) => new CompareInfo(new CultureInfo(name ?? throw new ArgumentNullException(nameof(name))).Name);
        public static CompareInfo GetCompareInfo(int culture) => new CompareInfo(new CultureInfo(culture).Name);
        public static CompareInfo GetCompareInfo(string name, Assembly assembly) => GetCompareInfo(name);
        public static CompareInfo GetCompareInfo(int culture, Assembly assembly) => GetCompareInfo(culture);
        /// <summary>CultureInfo.CompareInfo.</summary>
        public static CompareInfo Of(CultureInfo culture) => new CompareInfo(culture.Name);

        static StringComparison How(CompareOptions o)
        {
            if (o == CompareOptions.Ordinal) return StringComparison.Ordinal;
            if (o == CompareOptions.OrdinalIgnoreCase) return StringComparison.OrdinalIgnoreCase;
            return (o & CompareOptions.IgnoreCase) != 0 ? StringComparison.InvariantCultureIgnoreCase : StringComparison.InvariantCulture;
        }

        static void Check(CompareOptions o, CompareOptions may)
        {
            if (o != CompareOptions.Ordinal && o != CompareOptions.OrdinalIgnoreCase && (o & ~may) != 0) throw new ArgumentException("Value of flags is invalid.", "options");
        }

        /// <summary>The text without what the options say to ignore, and where each character of it was.</summary>
        static string Fold(string s, CompareOptions o, List<int> from = null)
        {
            if ((o & Folded) == 0 || o == CompareOptions.OrdinalIgnoreCase || o == CompareOptions.Ordinal) return s;
            var kept = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length;)
            {
                int n = i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1]) ? 2 : 1;
                string one = s.Substring(i, n);
                if ((o & CompareOptions.IgnoreNonSpace) != 0 && (n == 2 || one[0] > 0x7F)) one = one.Normalize(NormalizationForm.FormD);
                foreach (char ch in one)
                {
                    char c = ch;
                    int kind = (int)char.GetUnicodeCategory(c);
                    if ((o & CompareOptions.IgnoreNonSpace) != 0 && kind is 5 or 6 or 7) continue;
                    if ((o & CompareOptions.IgnoreSymbols) != 0 && (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c) || char.IsControl(c))) continue;
                    if ((o & CompareOptions.IgnoreWidth) != 0 && c >= 0xFF01 && c <= 0xFF5E) c = (char)(c - 0xFEE0);
                    if ((o & CompareOptions.IgnoreWidth) != 0 && c == 0x3000) c = ' ';
                    if ((o & CompareOptions.IgnoreKanaType) != 0 && c >= 0x30A1 && c <= 0x30F6) c = (char)(c - 0x60);
                    kept.Append(c);
                    from?.Add(i);
                }
                i += n;
            }
            return kept.ToString();
        }

        public int Compare(string string1, string string2) => Compare(string1, string2, CompareOptions.None);

        public int Compare(string string1, string string2, CompareOptions options)
        {
            Check(options, Search | CompareOptions.StringSort | (CompareOptions)32);
            if (string1 == null || string2 == null) return string1 == string2 ? 0 : string1 == null ? -1 : 1;
            return string.Compare(Fold(string1, options), Fold(string2, options), How(options));
        }

        public int Compare(ReadOnlySpan<char> string1, ReadOnlySpan<char> string2, CompareOptions options = CompareOptions.None) => Compare(string1.ToString(), string2.ToString(), options);
        public int Compare(string string1, int offset1, string string2, int offset2) => Compare(string1, offset1, string2, offset2, CompareOptions.None);
        public int Compare(string string1, int offset1, string string2, int offset2, CompareOptions options) => Compare(string1?.Substring(offset1), string2?.Substring(offset2), options);
        public int Compare(string string1, int offset1, int length1, string string2, int offset2, int length2) => Compare(string1, offset1, length1, string2, offset2, length2, CompareOptions.None);
        public int Compare(string string1, int offset1, int length1, string string2, int offset2, int length2, CompareOptions options) => Compare(string1?.Substring(offset1, length1), string2?.Substring(offset2, length2), options);

        static string Given(string s, string name) => s ?? throw new ArgumentNullException(name);

        public bool IsPrefix(string source, string prefix) => IsPrefix(source, prefix, CompareOptions.None);
        public bool IsPrefix(string source, string prefix, CompareOptions options) => IsPrefix(Given(source, nameof(source)).AsSpan(), Given(prefix, nameof(prefix)).AsSpan(), options, out _);
        public bool IsPrefix(ReadOnlySpan<char> source, ReadOnlySpan<char> prefix, CompareOptions options = CompareOptions.None) => IsPrefix(source, prefix, options, out _);

        public bool IsPrefix(ReadOnlySpan<char> source, ReadOnlySpan<char> prefix, CompareOptions options, out int matchLength)
        {
            Check(options, Search);
            matchLength = 0;
            var at = new List<int>();
            string text = source.ToString(), all = Fold(text, options, at), part = Fold(prefix.ToString(), options);
            if (!all.StartsWith(part, How(options))) return false;
            matchLength = at.Count == 0 ? part.Length : part.Length < at.Count ? at[part.Length] : text.Length;
            return true;
        }

        public bool IsSuffix(string source, string suffix) => IsSuffix(source, suffix, CompareOptions.None);
        public bool IsSuffix(string source, string suffix, CompareOptions options) => IsSuffix(Given(source, nameof(source)).AsSpan(), Given(suffix, nameof(suffix)).AsSpan(), options, out _);
        public bool IsSuffix(ReadOnlySpan<char> source, ReadOnlySpan<char> suffix, CompareOptions options = CompareOptions.None) => IsSuffix(source, suffix, options, out _);

        public bool IsSuffix(ReadOnlySpan<char> source, ReadOnlySpan<char> suffix, CompareOptions options, out int matchLength)
        {
            Check(options, Search);
            matchLength = 0;
            var at = new List<int>();
            string text = source.ToString(), all = Fold(text, options, at), part = Fold(suffix.ToString(), options);
            if (!all.EndsWith(part, How(options))) return false;
            matchLength = at.Count == 0 ? part.Length : part.Length == 0 ? 0 : text.Length - at[at.Count - part.Length];
            return true;
        }

        int Find(string source, string value, CompareOptions options, bool last, out int matchLength)
        {
            Check(options, Search);
            matchLength = 0;
            var at = new List<int>();
            string all = Fold(source, options, at), part = Fold(value, options);
            if (part.Length == 0) return last ? source.Length : 0;
            int found = last ? all.LastIndexOf(part, How(options)) : all.IndexOf(part, How(options));
            if (found < 0) return -1;
            if (at.Count == 0) { matchLength = part.Length; return found; }
            int start = at[found], end = found + part.Length < at.Count ? at[found + part.Length] : source.Length;
            matchLength = end - start;
            return start;
        }

        public int IndexOf(string source, char value) => IndexOf(source, value, CompareOptions.None);
        public int IndexOf(string source, string value) => IndexOf(source, value, CompareOptions.None);
        public int IndexOf(string source, char value, CompareOptions options) => IndexOf(source, value.ToString(), options);
        public int IndexOf(string source, string value, CompareOptions options) => Find(Given(source, nameof(source)), Given(value, nameof(value)), options, false, out _);
        public int IndexOf(string source, char value, int startIndex) => IndexOf(source, value.ToString(), startIndex, CompareOptions.None);
        public int IndexOf(string source, string value, int startIndex) => IndexOf(source, value, startIndex, CompareOptions.None);
        public int IndexOf(string source, char value, int startIndex, CompareOptions options) => IndexOf(source, value.ToString(), startIndex, options);
        public int IndexOf(string source, string value, int startIndex, CompareOptions options) => IndexOf(source, value, startIndex, Given(source, nameof(source)).Length - startIndex, options);
        public int IndexOf(string source, char value, int startIndex, int count) => IndexOf(source, value.ToString(), startIndex, count, CompareOptions.None);
        public int IndexOf(string source, string value, int startIndex, int count) => IndexOf(source, value, startIndex, count, CompareOptions.None);
        public int IndexOf(string source, char value, int startIndex, int count, CompareOptions options) => IndexOf(source, value.ToString(), startIndex, count, options);

        public int IndexOf(string source, string value, int startIndex, int count, CompareOptions options)
        {
            Given(value, nameof(value));
            if ((uint)startIndex > (uint)Given(source, nameof(source)).Length) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if ((uint)count > (uint)(source.Length - startIndex)) throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive and count must refer to a location within the string/array/collection.");
            int at = Find(source.Substring(startIndex, count), value, options, false, out _);
            return at < 0 ? -1 : at + startIndex;
        }

        public int IndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options = CompareOptions.None) => Find(source.ToString(), value.ToString(), options, false, out _);
        public int IndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options, out int matchLength) => Find(source.ToString(), value.ToString(), options, false, out matchLength);
        public int LastIndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options = CompareOptions.None) => Find(source.ToString(), value.ToString(), options, true, out _);
        public int LastIndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options, out int matchLength) => Find(source.ToString(), value.ToString(), options, true, out matchLength);

        public int LastIndexOf(string source, char value) => LastIndexOf(source, value, CompareOptions.None);
        public int LastIndexOf(string source, string value) => LastIndexOf(source, value, CompareOptions.None);
        public int LastIndexOf(string source, char value, CompareOptions options) => LastIndexOf(source, value.ToString(), options);
        public int LastIndexOf(string source, string value, CompareOptions options) => Find(Given(source, nameof(source)), Given(value, nameof(value)), options, true, out _);
        public int LastIndexOf(string source, char value, int startIndex) => LastIndexOf(source, value.ToString(), startIndex, startIndex + 1, CompareOptions.None);
        public int LastIndexOf(string source, string value, int startIndex) => LastIndexOf(source, value, startIndex, startIndex + 1, CompareOptions.None);
        public int LastIndexOf(string source, char value, int startIndex, CompareOptions options) => LastIndexOf(source, value.ToString(), startIndex, startIndex + 1, options);
        public int LastIndexOf(string source, string value, int startIndex, CompareOptions options) => LastIndexOf(source, value, startIndex, startIndex + 1, options);
        public int LastIndexOf(string source, char value, int startIndex, int count) => LastIndexOf(source, value.ToString(), startIndex, count, CompareOptions.None);
        public int LastIndexOf(string source, string value, int startIndex, int count) => LastIndexOf(source, value, startIndex, count, CompareOptions.None);
        public int LastIndexOf(string source, char value, int startIndex, int count, CompareOptions options) => LastIndexOf(source, value.ToString(), startIndex, count, options);

        public int LastIndexOf(string source, string value, int startIndex, int count, CompareOptions options)
        {
            Given(value, nameof(value));
            if (Given(source, nameof(source)).Length == 0 && startIndex is -1 or 0) return value.Length == 0 ? 0 : -1;
            if (startIndex == source.Length) { startIndex--; if (count > 0) count--; }
            if ((uint)startIndex >= (uint)source.Length) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            int from = startIndex - count + 1;
            if (count < 0 || from < 0) throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive and count must refer to a location within the string/array/collection.");
            int at = Find(source.Substring(from, count), value, options, true, out _);
            return at < 0 ? -1 : at + from;
        }

        public SortKey GetSortKey(string source) => GetSortKey(source, CompareOptions.None);

        public SortKey GetSortKey(string source, CompareOptions options)
        {
            Check(options, Search | CompareOptions.StringSort);
            if (options is CompareOptions.Ordinal or CompareOptions.OrdinalIgnoreCase) throw new ArgumentException("Value of flags is invalid.", nameof(options));
            return new SortKey(this, Given(source, nameof(source)), options, Key(source, options));
        }

        /// <summary>
        /// Bytes that are the same for text that compares equal: the letters
        /// without their accents and case, then what was taken from them.
        /// </summary>
        static byte[] Key(string source, CompareOptions options)
        {
            string s = Fold(source, options), plain = Fold(s, CompareOptions.IgnoreNonSpace).ToLowerInvariant();
            bool cased = (options & CompareOptions.IgnoreCase) == 0;
            var key = new List<byte>(Encoding.BigEndianUnicode.GetBytes(plain));
            key.Add(1);
            string rest = cased ? s : s.ToLowerInvariant();
            if (rest != plain) key.AddRange(Encoding.BigEndianUnicode.GetBytes(rest));
            key.Add(0);
            return key.ToArray();
        }

        public int GetSortKeyLength(ReadOnlySpan<char> source, CompareOptions options = CompareOptions.None) => Key(source.ToString(), options).Length;

        public int GetSortKey(ReadOnlySpan<char> source, Span<byte> destination, CompareOptions options = CompareOptions.None)
        {
            byte[] key = Key(source.ToString(), options);
            if (key.Length > destination.Length) throw new ArgumentException("Destination is too short.", nameof(destination));
            key.AsSpan().CopyTo(destination);
            return key.Length;
        }

        public int GetHashCode(string source, CompareOptions options)
        {
            Given(source, nameof(source));
            if (options == CompareOptions.Ordinal) return source.GetHashCode();
            if (options == CompareOptions.OrdinalIgnoreCase) return source.ToUpperInvariant().GetHashCode();
            string s = Fold(source, options);
            return ((options & CompareOptions.IgnoreCase) != 0 ? s.ToUpperInvariant() : s).GetHashCode();
        }

        public int GetHashCode(ReadOnlySpan<char> source, CompareOptions options) => GetHashCode(source.ToString(), options);
        public static bool IsSortable(char ch) => !char.IsSurrogate(ch) && (int)char.GetUnicodeCategory(ch) is not (17 or 29);
        public static bool IsSortable(Rune value) => (int)CharUnicodeInfo.GetUnicodeCategory(value.Value) is not (17 or 29);
        public static bool IsSortable(string text) => IsSortable(Given(text, nameof(text)).AsSpan());

        public static bool IsSortable(ReadOnlySpan<char> text)
        {
            if (text.Length == 0) return false;
            for (int i = 0; i < text.Length;)
            {
                if (Rune.DecodeFromUtf16(text.Slice(i), out Rune r, out int used) != System.Buffers.OperationStatus.Done || !IsSortable(r)) return false;
                i += used;
            }
            return true;
        }

        public SortVersion Version => new SortVersion(0, new Guid("00000001-57ee-1e5c-00b4-d0000bb1e11e"));
        public override bool Equals(object value) => value is CompareInfo c && c._name == _name;
        public override int GetHashCode() => _name.GetHashCode();
        public override string ToString() => "CompareInfo - " + _name;
    }

    /// <summary>Text ready to be compared again and again.</summary>
    public sealed class SortKey
    {
        readonly CompareInfo _by;
        readonly CompareOptions _options;
        readonly byte[] _key;
        internal SortKey(CompareInfo by, string text, CompareOptions options, byte[] key) { _by = by; OriginalString = text; _options = options; _key = key; }
        public string OriginalString { get; }
        public byte[] KeyData => (byte[])_key.Clone();

        public static int Compare(SortKey sortkey1, SortKey sortkey2)
        {
            if (sortkey1 == null) throw new ArgumentNullException(nameof(sortkey1));
            if (sortkey2 == null) throw new ArgumentNullException(nameof(sortkey2));
            return sortkey1._by.Compare(sortkey1.OriginalString, sortkey2.OriginalString, sortkey1._options);
        }

        public override bool Equals(object value) => value is SortKey other && _key.AsSpan().SequenceEqual(other._key);
        public override int GetHashCode() { var h = new HashCode(); foreach (byte b in _key) h.Add(b); return h.ToHashCode(); }
        public override string ToString() => "SortKey - " + _by.Name + ", " + _options + ", " + OriginalString;
    }

    public sealed class SortVersion : IEquatable<SortVersion>
    {
        public SortVersion(int fullVersion, Guid sortId) { FullVersion = fullVersion; SortId = sortId; }
        public int FullVersion { get; }
        public Guid SortId { get; }
        public bool Equals(SortVersion other) => other is not null && other.FullVersion == FullVersion && other.SortId == SortId;
        public override bool Equals(object obj) => Equals(obj as SortVersion);
        public override int GetHashCode() => FullVersion * 7 | SortId.GetHashCode();
        public static bool operator ==(SortVersion left, SortVersion right) => left is null ? right is null : left.Equals(right);
        public static bool operator !=(SortVersion left, SortVersion right) => !(left == right);
    }
}
