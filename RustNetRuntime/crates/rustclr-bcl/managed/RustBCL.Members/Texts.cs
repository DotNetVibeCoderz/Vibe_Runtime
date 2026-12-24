using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RustBCL.Members;

static class System_Text_Encoding
{
    public static byte[] Convert(Encoding srcEncoding, Encoding dstEncoding, byte[] bytes) => Convert(srcEncoding, dstEncoding, bytes ?? throw new ArgumentNullException("bytes"), 0, bytes.Length);

    public static byte[] Convert(Encoding srcEncoding, Encoding dstEncoding, byte[] bytes, int index, int count)
    {
        Wrong.Null(srcEncoding, "srcEncoding");
        Wrong.Null(dstEncoding, "dstEncoding");
        Wrong.Null(bytes, "bytes");
        return dstEncoding.GetBytes(srcEncoding.GetChars(bytes, index, count));
    }

    public static int get_WindowsCodePage(Encoding e) => e.CodePage == 1200 || e.CodePage == 1201 || e.CodePage == 12000 || e.CodePage == 65001 ? 1200 : 1252;
    public static bool get_IsBrowserDisplay(Encoding e) => e.CodePage is 65001 or 28591;
    public static bool get_IsBrowserSave(Encoding e) => e.CodePage is 65001 or 28591 or 1200;
    public static bool get_IsMailNewsDisplay(Encoding e) => e.CodePage is 65001 or 28591 or 20127;
    public static bool get_IsMailNewsSave(Encoding e) => e.CodePage is 65001 or 28591 or 20127;
    public static bool get_IsReadOnly(Encoding e) => true;
    public static object Clone(Encoding e) => e;
    public static Encoding GetEncoding(int codepage, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => Encoding.GetEncoding(codepage);
    public static Encoding GetEncoding(string name, EncoderFallback encoderFallback, DecoderFallback decoderFallback) => Encoding.GetEncoding(name);
    public static bool IsAlwaysNormalized(Encoding e) => false;
}

static class System_Text_StringBuilder
{
    public static StringBuilder Insert(StringBuilder b, int index, char[] value, int startIndex, int charCount)
    {
        if ((uint)index > (uint)b.Length) throw Wrong.Start("index");
        if (value == null) return startIndex == 0 && charCount == 0 ? b : throw new ArgumentNullException("value", "String reference not set to an instance of a String.");
        if (startIndex < 0) throw new ArgumentOutOfRangeException("startIndex", "StartIndex cannot be less than zero.");
        if (charCount < 0) throw new ArgumentOutOfRangeException("charCount", "Value must be positive.");
        return startIndex > value.Length - charCount ? throw Wrong.Start() : b.Insert(index, new string(value, startIndex, charCount));
    }
}

static class System_Text_RegularExpressions_Regex
{
    public static bool get_RightToLeft(Regex regex) => (regex.Options & RegexOptions.RightToLeft) != 0;
    public static TimeSpan get_MatchTimeout(Regex regex) => Regex.InfiniteMatchTimeout;
    public static int get_CacheSize() => 15;
    public static void set_CacheSize(int value) { if (value < 0) throw new ArgumentOutOfRangeException("value"); }
    public static int Count(Regex regex, string input) => regex.Matches(input).Count;
    public static int Count(string input, string pattern) => Regex.Matches(input, pattern).Count;
    public static int Count(string input, string pattern, RegexOptions options) => Regex.Matches(input, pattern, options).Count;
    public static int Count(string input, string pattern, RegexOptions options, TimeSpan matchTimeout) => Regex.Matches(input, pattern, options).Count;
    public static int[] GetGroupNumbers(Regex regex) => Array.ConvertAll(regex.GetGroupNames(), regex.GroupNumberFromName);

    public static string GroupNameFromNumber(Regex regex, int i)
    {
        foreach (string name in regex.GetGroupNames()) if (regex.GroupNumberFromName(name) == i) return name;
        return "";
    }
}

static class System_Text_RegularExpressions_GroupCollection
{
    public static bool get_IsReadOnly(GroupCollection groups) => true;
    public static bool get_IsSynchronized(GroupCollection groups) => false;
    public static object get_SyncRoot(GroupCollection groups) => groups;
    public static IEnumerable<string> get_Keys(GroupCollection groups) { for (int i = 0; i < groups.Count; i++) yield return groups[i].Name; }
    public static IEnumerable<Group> get_Values(GroupCollection groups) { for (int i = 0; i < groups.Count; i++) yield return groups[i]; }

    public static bool TryGetValue(GroupCollection groups, string key, out Group value)
    {
        for (int i = 0; i < groups.Count; i++) if (groups[i].Name == key) { value = groups[i]; return true; }
        value = null;
        return false;
    }

    public static void CopyTo(GroupCollection groups, Group[] array, int arrayIndex) => CopyTo(groups, (Array)array, arrayIndex);
    public static void CopyTo(GroupCollection groups, Array array, int arrayIndex)
    {
        Wrong.Null(array, "array");
        for (int i = 0; i < groups.Count; i++) array.SetValue(groups[i], arrayIndex + i);
    }
}

static class System_Text_RegularExpressions_MatchCollection
{
    public static bool get_IsReadOnly(MatchCollection matches) => true;
    public static bool get_IsSynchronized(MatchCollection matches) => false;
    public static object get_SyncRoot(MatchCollection matches) => matches;
    public static void CopyTo(MatchCollection matches, Match[] array, int arrayIndex) => CopyTo(matches, (Array)array, arrayIndex);
    public static void CopyTo(MatchCollection matches, Array array, int arrayIndex)
    {
        Wrong.Null(array, "array");
        for (int i = 0; i < matches.Count; i++) array.SetValue(matches[i], arrayIndex + i);
    }
}

static class System_Text_RegularExpressions_Match
{
    public static Match Synchronized(Match inner) => inner ?? throw new ArgumentNullException("inner");
}

static class System_Text_RegularExpressions_Group
{
    public static Group Synchronized(Group inner) => inner ?? throw new ArgumentNullException("inner");
}

static class System_Net_WebUtility
{
    public static void HtmlEncode(string value, System.IO.TextWriter output) => (output ?? throw new ArgumentNullException("output")).Write(WebUtility.HtmlEncode(value));
    public static void HtmlDecode(string value, System.IO.TextWriter output) => (output ?? throw new ArgumentNullException("output")).Write(WebUtility.HtmlDecode(value));

    static byte[] Part(byte[] value, int offset, int count)
    {
        if (offset < 0 || offset > value.Length) throw new ArgumentOutOfRangeException("offset");
        if (count < 0 || count > value.Length - offset) throw new ArgumentOutOfRangeException("count");
        return value.AsSpan(offset, count).ToArray();
    }

    public static byte[] UrlEncodeToBytes(byte[] value, int offset, int count) => value == null && count == 0 ? null : Encoding.ASCII.GetBytes(Encoded(Part(value, offset, count)));

    static string Encoded(byte[] bytes)
    {
        var text = new StringBuilder();
        foreach (byte b in bytes)
        {
            char c = (char)b;
            if (c == ' ') text.Append('+');
            else if (char.IsAsciiLetterOrDigit(c) || "-_.!*()".IndexOf(c) >= 0) text.Append(c);
            else text.Append('%').Append(b.ToString("X2"));
        }
        return text.ToString();
    }

    public static byte[] UrlDecodeToBytes(byte[] value, int offset, int count)
    {
        if (value == null && count == 0) return null;
        byte[] part = Part(value, offset, count);
        var made = new List<byte>();
        for (int i = 0; i < part.Length; i++)
        {
            if (part[i] == '%' && i + 2 < part.Length && char.IsAsciiHexDigit((char)part[i + 1]) && char.IsAsciiHexDigit((char)part[i + 2]))
            {
                made.Add(System.Convert.ToByte(new string([(char)part[i + 1], (char)part[i + 2]]), 16));
                i += 2;
            }
            else made.Add(part[i] == '+' ? (byte)' ' : part[i]);
        }
        return made.ToArray();
    }
}

static class System_Uri
{
    public static bool IsBaseOf(Uri uri, Uri other)
    {
        Wrong.Null(other, "uri");
        if (!uri.IsAbsoluteUri) return false;
        if (!other.IsAbsoluteUri) other = new Uri(uri, other);
        if (!string.Equals(uri.Scheme, other.Scheme, StringComparison.OrdinalIgnoreCase) || !string.Equals(uri.Host, other.Host, StringComparison.OrdinalIgnoreCase) || uri.Port != other.Port) return false;
        string folder = uri.AbsolutePath.Substring(0, uri.AbsolutePath.LastIndexOf('/') + 1);
        return other.AbsolutePath.StartsWith(folder, uri.IsFile || uri.IsUnc ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public static bool get_IsUnc(Uri uri) => uri.IsFile && uri.Host.Length > 0;
    public static bool get_UserEscaped(Uri uri) => false;
    public static UriHostNameType get_HostNameType(Uri uri) => uri.Host.Length == 0 ? UriHostNameType.Basic : CheckHostName(uri.Host);
    public static bool IsWellFormedOriginalString(Uri uri) => Uri.IsWellFormedUriString(uri.OriginalString, uri.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative);

    public static UriHostNameType CheckHostName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 32767) return UriHostNameType.Unknown;
        string inner = name[0] == '[' && name[^1] == ']' ? name[1..^1] : name;
        if (inner.IndexOf(':') >= 0) return IPAddress.TryParse(inner, out _) ? UriHostNameType.IPv6 : UriHostNameType.Unknown;
        string[] parts = name.Split('.');
        if (parts.Length == 4 && Array.TrueForAll(parts, p => p.Length is > 0 and < 4 && int.TryParse(p, out int n) && n is >= 0 and < 256)) return UriHostNameType.IPv4;
        bool dns = true;
        foreach (string label in name.EndsWith('.') ? parts[..^1] : parts)
            if (label.Length is 0 or > 63 || !char.IsLetterOrDigit(label[0]) || !Array.TrueForAll(label.ToCharArray(), c => char.IsLetterOrDigit(c) || c is '-' or '_')) dns = false;
        if (dns) return UriHostNameType.Dns;
        return Array.TrueForAll(name.ToCharArray(), c => char.IsLetterOrDigit(c) || "-_.~%!$&'()*+,;=".IndexOf(c) >= 0) ? UriHostNameType.Basic : UriHostNameType.Unknown;
    }

    public static string HexEscape(char character) => character > 255 ? throw new ArgumentOutOfRangeException("character") : "%" + ((int)character).ToString("X2");
    public static bool IsHexEncoding(string pattern, int index) => pattern.Length - index >= 3 && pattern[index] == '%' && char.IsAsciiHexDigit(pattern[index + 1]) && char.IsAsciiHexDigit(pattern[index + 2]);
    public static int FromHex(char digit) => char.IsAsciiHexDigit(digit) ? digit <= '9' ? digit - '0' : (digit | 32) - 'a' + 10 : throw new ArgumentException(null, "digit");

    public static char HexUnescape(string pattern, ref int index)
    {
        if (index < 0 || index >= pattern.Length) throw new ArgumentOutOfRangeException("index");
        if (!IsHexEncoding(pattern, index)) return pattern[index++];
        index += 3;
        return (char)(FromHex(pattern[index - 2]) << 4 | FromHex(pattern[index - 1]));
    }

    public static string EscapeDataString(ReadOnlySpan<char> charsToEscape) => Uri.EscapeDataString(charsToEscape.ToString());
    public static string UnescapeDataString(ReadOnlySpan<char> charsToUnescape) => Uri.UnescapeDataString(charsToUnescape.ToString());
    public static bool TryEscapeDataString(ReadOnlySpan<char> charsToEscape, Span<char> destination, out int charsWritten) => Put(Uri.EscapeDataString(charsToEscape.ToString()), destination, out charsWritten);
    public static bool TryUnescapeDataString(ReadOnlySpan<char> charsToUnescape, Span<char> destination, out int charsWritten) => Put(Uri.UnescapeDataString(charsToUnescape.ToString()), destination, out charsWritten);

    static bool Put(string text, Span<char> destination, out int charsWritten)
    {
        bool fits = text.AsSpan().TryCopyTo(destination);
        charsWritten = fits ? text.Length : 0;
        return fits;
    }

    public static string MakeRelative(Uri uri, Uri toUri) => uri.MakeRelativeUri(toUri).ToString();

    public static string GetComponents(Uri uri, UriComponents components, UriFormat format)
    {
        string Text(string s) => format switch { UriFormat.UriEscaped => s, _ => Uri.UnescapeDataString(s) };
        bool lone = (components & components - 1) == 0;
        var text = new StringBuilder();
        if (components == UriComponents.SerializationInfoString) return uri.OriginalString;
        if ((components & UriComponents.Scheme) != 0) text.Append(uri.Scheme).Append(lone ? "" : "://");
        if ((components & UriComponents.UserInfo) != 0 && uri.UserInfo.Length > 0) text.Append(Text(uri.UserInfo)).Append(lone ? "" : "@");
        if ((components & UriComponents.Host) != 0) text.Append(uri.Host);
        if ((components & UriComponents.StrongPort) != 0 || (components & UriComponents.Port) != 0 && !uri.IsDefaultPort) text.Append(components is UriComponents.Port or UriComponents.StrongPort ? "" : ":").Append(uri.Port);
        if ((components & UriComponents.Path) != 0)
            text.Append(lone && (components & UriComponents.KeepDelimiter) == 0 || components == UriComponents.Path ? Text(uri.AbsolutePath).TrimStart('/') : Text(uri.AbsolutePath));
        if ((components & UriComponents.Query) != 0 && uri.Query.Length > 0) text.Append(Text(lone ? uri.Query[1..] : uri.Query));
        if ((components & UriComponents.Fragment) != 0 && uri.Fragment.Length > 0) text.Append(Text(lone ? uri.Fragment[1..] : uri.Fragment));
        return text.ToString();
    }

    public static int Compare(Uri uri1, Uri uri2, UriComponents partsToCompare, UriFormat compareFormat, StringComparison comparisonType) =>
        uri1 == null ? uri2 == null ? 0 : -1 : uri2 == null ? 1 : string.Compare(GetComponents(uri1, partsToCompare, compareFormat), GetComponents(uri2, partsToCompare, compareFormat), comparisonType);
}

static class System_AggregateException
{
    public static Exception GetBaseException(AggregateException e)
    {
        Exception inner = e;
        while (inner is AggregateException { InnerExceptions.Count: 1 } a) inner = a.InnerExceptions[0];
        return inner;
    }
}

static class System_HashCode
{
    public static int GetHashCode(HashCode code) => throw new NotSupportedException("HashCode is a mutable struct and should not be compared with other HashCodes. Use ToHashCode to retrieve the computed hash code.");
    public static bool Equals(HashCode code, object other) => throw new NotSupportedException("HashCode is a mutable struct and should not be compared with other HashCodes.");
}
