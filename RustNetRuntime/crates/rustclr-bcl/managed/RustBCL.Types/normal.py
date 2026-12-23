# Writes Normal.cs: string.Normalize. The tables come from Python's
# unicodedata, a pair per composed character, read when they are first needed.
import os, sys, unicodedata as u
here = os.path.dirname(os.path.abspath(__file__))

def quoted(text, width=150):
    out, line = [], ''
    for c in text:
        n = ord(c)
        e = '\\"' if c == '"' else '\\\\' if c == '\\' else c if 32 <= n < 127 else '\\u%04X' % n if n < 0x10000 else '\\U%08X' % n
        if len(line) + len(e) > width:
            out.append(line); line = ''
        line += e
    out.append(line)
    return ' +\n            '.join('"%s"' % l for l in out)

pairs, others, wide = '', '', ''
for n in range(0x110000):
    if 0xD800 <= n < 0xE000 or 0xAC00 <= n < 0xD7A4: continue
    c = chr(n)
    d = u.decomposition(c)
    if not d: continue
    if d[0] == '<':
        # All the way down: what it stands for has no more to give.
        wide += c + u.normalize('NFKD', c) + '\0'
        continue
    to = [chr(int(x, 16)) for x in d.split()]
    if len(to) == 2 and u.normalize('NFC', to[0] + to[1]) == c: pairs += c + to[0] + to[1]
    else: others += c + to[0] + (to[1] if len(to) > 1 else '\0')

runs, start, last = '', 0, 0
for n in range(0x110001):
    k = u.combining(chr(n)) if n < 0x110000 and not 0xD800 <= n < 0xE000 else 0
    if k != last or (k and n - start >= 0x3FF):
        if last: runs += chr(start) + chr(n - start) + chr(last)
        start, last = n, k

open(os.path.join(here, 'Normal.cs'), 'w', encoding='utf-8', newline='\n').write('''// Written by normal.py. Do not edit.
using System;
using System.Collections.Generic;
using System.Text;

namespace RustBCL.Further
{
    /// <summary>string.Normalize, by the algorithm of the Unicode standard (UAX #15).</summary>
    static class Normal
    {
        static Dictionary<int, long> apart;   // a character: the two it is, first << 32 | second
        static Dictionary<long, int> together;
        static Dictionary<int, string> stands; // a character that is another's variant: what it stands for
        static Dictionary<int, byte> classes;

        static IEnumerable<int> Runes(string s) { for (int i = 0; i < s.Length; i++) yield return char.IsHighSurrogate(s[i]) ? char.ConvertToUtf32(s[i], s[++i]) : s[i]; }

        static void Read(bool compatible)
        {
            if (classes == null)
            {
                var a = new Dictionary<int, long>();
                var t = new Dictionary<long, int>();
                for (int table = 0; table < 2; table++)
                {
                    int n = 0, c = 0;
                    long first = 0;
                    foreach (int r in Runes(table == 0 ? Pairs : Others))
                    {
                        if (n == 0) c = r;
                        else if (n == 1) first = (long)r << 32;
                        else { a[c] = first | (long)r; if (table == 0) t[first | (long)r] = c; }
                        n = (n + 1) % 3;
                    }
                }
                var k = new Dictionary<int, byte>();
                int at = 0, start = 0, length = 0;
                foreach (int r in Runes(Classes))
                {
                    if (at == 0) start = r;
                    else if (at == 1) length = r;
                    else for (int i = 0; i < length; i++) k[start + i] = (byte)r;
                    at = (at + 1) % 3;
                }
                apart = a;
                together = t;
                classes = k;
            }
            if (!compatible || stands != null) return;
            var all = new Dictionary<int, string>();
            for (int i = 0; i < Compatible.Length;)
            {
                int c = char.ConvertToUtf32(Compatible, i), from = i += c > 0xFFFF ? 2 : 1;
                while (Compatible[i] != 0) i++;
                all[c] = Compatible.Substring(from, i++ - from);
            }
            stands = all;
        }

        static void Take(int c, bool compatible, List<int> to)
        {
            if (c < 0xA0) { to.Add(c); return; }
            if (c >= 0xAC00 && c < 0xD7A4)
            {
                int s = c - 0xAC00;
                to.Add(0x1100 + s / 588);
                to.Add(0x1161 + s % 588 / 28);
                if (s % 28 != 0) to.Add(0x11A7 + s % 28);
                return;
            }
            if (apart.TryGetValue(c, out long two))
            {
                Take((int)(two >> 32), compatible, to);
                if ((int)two != 0) Take((int)two, compatible, to);
            }
            else if (compatible && stands.TryGetValue(c, out string other)) to.AddRange(Runes(other));
            else to.Add(c);
        }

        static int Class(int c) => c < 0x300 ? 0 : classes.TryGetValue(c, out byte k) ? k : 0;

        static int Join(int a, int b)
        {
            if (a >= 0x1100 && a < 0x1113 && b >= 0x1161 && b < 0x1176) return 0xAC00 + ((a - 0x1100) * 21 + b - 0x1161) * 28;
            if (a >= 0xAC00 && a < 0xD7A4 && (a - 0xAC00) % 28 == 0 && b > 0x11A7 && b < 0x11C3) return a + b - 0x11A7;
            return together.TryGetValue((long)a << 32 | (long)b, out int c) ? c : -1;
        }

        internal static string Form(string s, NormalizationForm form)
        {
            if (form is not (NormalizationForm.FormC or NormalizationForm.FormD or NormalizationForm.FormKC or NormalizationForm.FormKD)) throw new ArgumentException("Invalid or unsupported normalization form.", "normalizationForm");
            bool compatible = form >= NormalizationForm.FormKC, whole = form is NormalizationForm.FormC or NormalizationForm.FormKC;
            char least = compatible ? '\\u00A0' : whole ? '\\u0300' : '\\u00C0';
            int at = 0;
            while (at < s.Length && s[at] < least) at++;
            if (at == s.Length) return s;
            for (; at < s.Length; at++)
            {
                if (!char.IsSurrogate(s[at])) continue;
                if (at + 1 == s.Length || !char.IsSurrogatePair(s[at], s[at + 1])) throw new ArgumentException("Invalid Unicode code point found at index " + at + ".", "strInput");
                at++;
            }
            Read(compatible);

            var all = new List<int>(s.Length + 8);
            foreach (int c in Runes(s)) Take(c, compatible, all);
            // Marks on one letter, by their class and else as they came.
            for (int i = 1; i < all.Count; i++)
            {
                int c = all[i], k = Class(c), j = i;
                if (k == 0) continue;
                for (; j > 0 && Class(all[j - 1]) > k; j--) all[j] = all[j - 1];
                all[j] = c;
            }
            if (whole)
            {
                int n = 0, letter = -1, before = 0; // the class of the last mark kept since the letter
                for (int i = 0; i < all.Count; i++)
                {
                    int c = all[i], k = Class(c);
                    if (letter >= 0 && (letter == n - 1 || before < k && before != 0))
                    {
                        int one = Join(all[letter], c);
                        if (one >= 0) { all[letter] = one; continue; }
                    }
                    if (k == 0) letter = n;
                    before = k;
                    all[n++] = c;
                }
                all.RemoveRange(n, all.Count - n);
            }
            var text = new StringBuilder(all.Count);
            foreach (int c in all)
            {
                if (c > 0xFFFF) text.Append((char)((c - 0x10000 >> 10) + 0xD800)).Append((char)((c & 0x3FF) + 0xDC00));
                else text.Append((char)c);
            }
            return text.ToString();
        }

        // Each character and the two it is made of; the ones that are not put
        // together again, or are only another's double.
        const string Pairs =
            <PAIRS>;
        const string Others =
            <OTHERS>;
        const string Compatible =
            <WIDE>;
        // Where characters of one combining class start, how many, the class.
        const string Classes =
            <RUNS>;
    }
}
'''.replace('<PAIRS>', quoted(pairs)).replace('<OTHERS>', quoted(others)).replace('<WIDE>', quoted(wide)).replace('<RUNS>', quoted(runs)))
print(u.unidata_version, len(pairs), len(others), len(wide), len(runs))
