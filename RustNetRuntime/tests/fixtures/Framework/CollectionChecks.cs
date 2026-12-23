// The rest of the collections, and the views of them.
namespace Checked
{

static class CollectionChecks
{
    public static void Run()
    {
        Printed.Compare("sorted and frozen", Sorted.Passage.Body, """
            a
            1
            """);
        Printed.Compare("frozen sets", Frozen.Passage.Body, """
            True
            """);
        Printed.Compare("name-value collections", Named.Passage.Body, """
            1,2
            """);
        Printed.Compare("a value or a default", Defaults.Passage.Body, """
            1 0 7
            (2, x) (0, )(5, q)
            onenull
            7
            Value cannot be null. (Parameter 'dictionary')
            Value cannot be null. (Parameter 'key')
            """);
        Printed.Compare("stacks and other collections", Stacks.Passage.Body, """
            True False True
            -1 1 True
            True
            The object is not an array with the same number of elements as the array to compare it to. (Parameter 'other')
            1.5 1.5 2 Decimal 2 1.5 True
            2020 DateTime
            Invalid cast from 'DateTime' to 'Int32'.
            7 7Int327
            13 String
            5 Int32
            12|1.5|2.5|c|Monday|7|3|
            0,1,3False2FalseFalse
            The value "x" is not of type "System.Int32" and cannot be used in this generic collection. (Parameter 'value')
            Value cannot be null. (Parameter 'value')
            1 True2 a=1;b=2;1The value '1' is not of type 'System.String' and cannot be used in this generic collection. (Parameter 'key')
            1 True2 a=1;b=2;1The value '1' is not of type 'System.String' and cannot be used in this generic collection. (Parameter 'key')
            1 True2 a=1;b=2;1The value "1" is not of type "System.String" and cannot be used in this generic collection. (Parameter 'key')
            run
            True
            False
            -1
            """);
        Printed.Compare("members by name", Members.Passage.Body, """
            2
            0..1 2..4 1
            2  2
            4 0
            ^2 True
            v v True
            v 1 True
            k=v
            True
            True True
            True
            True True
            0,1,4,9,16
            0,1,4,9,16
            """);
        Printed.Compare("interfaces of built-in types", Interfaces.Passage.Body, """
            Int32: IConvertible IFormattable IComparable ISpanFormattable IComparable`1<Int32> IEquatable`1<Int32>
            Byte: IConvertible IFormattable IComparable ISpanFormattable
            SByte: IConvertible IFormattable IComparable ISpanFormattable
            Int16: IConvertible IFormattable IComparable ISpanFormattable
            UInt16: IConvertible IFormattable IComparable ISpanFormattable
            UInt32: IConvertible IFormattable IComparable ISpanFormattable
            Int64: IConvertible IFormattable IComparable ISpanFormattable
            UInt64: IConvertible IFormattable IComparable ISpanFormattable
            Single: IConvertible IFormattable IComparable ISpanFormattable
            Double: IConvertible IFormattable IComparable ISpanFormattable
            Decimal: IConvertible IFormattable IComparable ISpanFormattable IComparable`1<Decimal> IEquatable`1<Decimal>
            Char: IConvertible IFormattable IComparable ISpanFormattable
            Boolean: IConvertible IComparable
            String: IConvertible IComparable IEnumerable IComparable`1<String> IEquatable`1<String> IEnumerable`1<Char>
            DateTime: IConvertible IFormattable IComparable ISpanFormattable IComparable`1<DateTime>
            TimeSpan: IFormattable IComparable ISpanFormattable
            Guid: IFormattable IComparable ISpanFormattable IEquatable`1<Guid>
            DateTimeOffset: IFormattable IComparable ISpanFormattable
            DateOnly: IFormattable IComparable ISpanFormattable
            TimeOnly: IFormattable IComparable ISpanFormattable
            DayOfWeek: IConvertible IFormattable IComparable ISpanFormattable
            IntPtr: IFormattable IComparable ISpanFormattable
            UIntPtr: IFormattable IComparable ISpanFormattable
            Version: IFormattable IComparable ISpanFormattable
            BigInteger: IFormattable IComparable ISpanFormattable
            Half: IFormattable IComparable ISpanFormattable
            Index:
            Range:
            Int32[]: IEnumerable ICollection IList IStructuralEquatable IStructuralComparable IEnumerable`1<Int32> ICollection`1<Int32> IList`1<Int32> IReadOnlyList`1<Int32> IReadOnlyCollection`1<Int32>
            String[]: IEnumerable ICollection IList IStructuralEquatable IStructuralComparable IEnumerable`1<Object>
            List`1: IEnumerable ICollection IList IEnumerable`1<Int32> ICollection`1<Int32> IList`1<Int32> IReadOnlyList`1<Int32> IReadOnlyCollection`1<Int32>
            Dictionary`2: IEnumerable ICollection IDictionary
            HashSet`1: IEnumerable IEnumerable`1<Int32> ICollection`1<Int32> IReadOnlyCollection`1<Int32> ISet`1<Int32> IReadOnlySet`1<Int32>
            Queue`1: IEnumerable ICollection IEnumerable`1<Int32> IReadOnlyCollection`1<Int32>
            Stack`1: IEnumerable ICollection IEnumerable`1<Int32> IReadOnlyCollection`1<Int32>
            LinkedList`1: IEnumerable ICollection IEnumerable`1<Int32> ICollection`1<Int32> IReadOnlyCollection`1<Int32>
            SortedList`2: IEnumerable ICollection IDictionary IDictionary`2<Int32> IReadOnlyDictionary`2<Int32>
            SortedDictionary`2: IEnumerable ICollection IDictionary IDictionary`2<Int32> IReadOnlyDictionary`2<Int32>
            SortedSet`1: IEnumerable ICollection IEnumerable`1<Int32> ICollection`1<Int32> IReadOnlyCollection`1<Int32> ISet`1<Int32> IReadOnlySet`1<Int32>
            ArrayList: IEnumerable ICollection IList
            Hashtable: IEnumerable ICollection IDictionary
            BitArray: IEnumerable ICollection
            KeyValuePair`2:
            ValueTuple`2: IComparable IStructuralEquatable IStructuralComparable ITuple
            Tuple`2: IComparable IStructuralEquatable IStructuralComparable ITuple
            Action:
            Exception:
            StringBuilder:
            CultureInfo: IFormatProvider
            CancellationToken:
            MemoryStream: IDisposable IAsyncDisposable
            Random:
            Int128: IFormattable IComparable ISpanFormattable
            UInt128: IFormattable IComparable ISpanFormattable
            ArraySegment`1: IEnumerable IEnumerable`1<Int32> ICollection`1<Int32> IList`1<Int32> IReadOnlyList`1<Int32> IReadOnlyCollection`1<Int32>
            Lazy`1:
            WeakReference:
            IPAddress: IFormattable ISpanFormattable
            Enumerator: IDisposable IEnumerator
            Collection`1: IEnumerable ICollection IList IEnumerable`1<Int32> ICollection`1<Int32> IList`1<Int32> IReadOnlyList`1<Int32> IReadOnlyCollection`1<Int32>
            ConcurrentDictionary`2: IEnumerable ICollection IDictionary IDictionary`2<Int32> IReadOnlyDictionary`2<Int32>
            ConcurrentQueue`1: IEnumerable ICollection IEnumerable`1<Int32> IReadOnlyCollection`1<Int32>
            ConcurrentBag`1: IEnumerable ICollection IEnumerable`1<Int32> IReadOnlyCollection`1<Int32>
            UnorderedItemsCollection: IEnumerable ICollection
            Complex: IFormattable ISpanFormattable
            """);
    }
}

namespace Sorted
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Collections.Frozen;

    static class Passage
    {
        internal static void Body()
        {
            var s = new SortedList(); s["b"] = 1; s["a"] = 2; Printed.Say(s.GetKey(0)); var q = new Queue(); q.Enqueue(1); Printed.Say(q.Count);
        }
    }
}

namespace Frozen
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Collections.Frozen;

    static class Passage
    {
        internal static void Body()
        {
            var fs = new[] { 1, 2, 3 }.ToFrozenSet(); Printed.Say(fs.Contains(2));
        }
    }
}

namespace Named
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;

    static class Passage
    {
        internal static void Body()
        {

            var nv = new NameValueCollection { { "a", "1" }, { "a", "2" }, { "b", "3" } }; Printed.Say(nv["a"]);
        }
    }
}

namespace Defaults
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.Immutable;

    static class Passage
    {
        internal static void Body()
        {
            var d = new ConcurrentDictionary<string, int>(); d["a"] = 1; Printed.Say(d.GetValueOrDefault("a") + " " + d.GetValueOrDefault("b") + " " + d.GetValueOrDefault("b", 7)); var e = new Dictionary<int, (int, string)> { [1] = (2, "x") }; Printed.Say(e.GetValueOrDefault(1) + " " + e.GetValueOrDefault(2) + e.GetValueOrDefault(2, (5, "q")));
            var s = new SortedDictionary<int, string> { [1] = "one" }; Printed.Say(s.GetValueOrDefault(1) + (s.GetValueOrDefault(2) ?? "null")); var im = ImmutableDictionary<string, int>.Empty.Add("k", 3); Printed.Say(im.GetValueOrDefault("k") + im.GetValueOrDefault("z", 4));
            try { ((IReadOnlyDictionary<string, int>)null).GetValueOrDefault("a"); } catch (ArgumentNullException x) { Printed.Say(x.Message); } try { d.GetValueOrDefault(null); } catch (ArgumentNullException x) { Printed.Say(x.Message); }
        }
    }
}

namespace Stacks
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Collections.Concurrent;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var cmp = StructuralComparisons.StructuralEqualityComparer; var ord = StructuralComparisons.StructuralComparer;
            Printed.Say(cmp.Equals(new[] { 1, 2 }, new[] { 1, 2 }) + " " + cmp.Equals(new[] { 1, 2 }, new[] { 1, 3 }) + " " + cmp.Equals(new object[] { 1, new[] { "a" } }, new object[] { 1, new[] { "a" } }));
            Printed.Say(ord.Compare(new[] { 1, 2 }, new[] { 1, 3 }) + " " + ord.Compare((1, "b"), (1, "a")) + " " + ((IStructuralEquatable)(1, 2)).Equals((1, 2), cmp));
            Printed.Say(cmp.GetHashCode(new[] { 1, 2 }) == cmp.GetHashCode(new[] { 1, 2 }));
            try { ord.Compare(new[] { 1 }, new[] { 1, 3 }); } catch (ArgumentException e) { Printed.Say(e.Message); }
            IConvertible c = 1.5m; Printed.Say(c.ToDouble(null) + " " + c.ToDecimal(null) + " " + c.ToInt32(null) + " " + c.GetTypeCode() + " " + c.ToType(typeof(long), null) + " " + c.ToString(null) + " " + c.ToBoolean(null));
            c = new DateTime(2020, 1, 2); Printed.Say(c.ToDateTime(null).Year + " " + c.GetTypeCode()); try { c.ToInt32(null); } catch (InvalidCastException e) { Printed.Say(e.Message); }
            c = 7; Printed.Say(c.ToChar(null) + 0 + " " + c.ToString() + c.GetTypeCode() + c.ToDecimal(null)); c = "12"; Printed.Say(c.ToInt32(null) + 1 + " " + c.GetTypeCode()); c = DayOfWeek.Friday; Printed.Say(c.ToInt32(null) + " " + c.GetTypeCode());
            Span<char> room = stackalloc char[20]; foreach (ISpanFormattable f in new ISpanFormattable[] { 12, 1.5, 2.5m, 'c', DayOfWeek.Monday, 7L, (byte)3 }) { f.TryFormat(room, out int n, default, null); Printed.Put(room[..n].ToString() + "|"); } Printed.Say();
            IList l = new Collection<int> { 1, 2 }; l.Add(3); l.Insert(0, 0); l.Remove(2); Printed.Say(string.Join(",", l.Cast<int>()) + l.Contains("x") + l.IndexOf(3) + l.IsReadOnly + l.IsFixedSize); try { l.Add("x"); } catch (ArgumentException e) { Printed.Say(e.Message); } try { l.Add(null); } catch (ArgumentNullException e) { Printed.Say(e.Message); }
            foreach (IDictionary d in new IDictionary[] { new SortedList<string, int>(), new SortedDictionary<string, int>(), new Dictionary<string, int>() }) { d.Add("a", 1); d["b"] = 2; Printed.Put(d["a"] + " " + d["zz"] + d.Contains("b") + d.Keys.Count + " "); foreach (DictionaryEntry e in d) Printed.Put(e.Key + "=" + e.Value + ";"); d.Remove("a"); Printed.Put(d.Count); try { d.Add(1, 1); } catch (ArgumentException e) { Printed.Put(e.Message); } Printed.Say(); }
            ICloneable cl = (Action)(() => Printed.Say("run")); ((Action)cl.Clone())(); Printed.Say(((ICloneable)System.Globalization.CultureInfo.InvariantCulture).Clone() is System.Globalization.CultureInfo);
            object b = true; Printed.Say(b is IFormattable); Printed.Say(((IComparable)(1, 2)).CompareTo((1, 3)));
        }
    }
}

namespace Members
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Reflection;
    using System.Threading.Tasks;

    static class Passage
    {
        internal static void Body()
        {
            Span<Range> r = stackalloc Range[3]; Printed.Say("1, 2".AsSpan().Split(r, ",".AsSpan(), StringSplitOptions.None)); Printed.Say(r[0] + " " + r[1] + " " + r[0].End.GetOffset(4)); Range x = r[1]; Printed.Say(x.Start.GetOffset(4) + " " + "1, 2"[x.Start.GetOffset(4)..x.End.GetOffset(4)]);
            Span<(int, long)> tt = stackalloc (int, long)[2]; tt[1] = (3, 4L); Printed.Say(tt[1].Item2 + " " + tt[0].Item1); Span<Index> ix = stackalloc Index[2]; ix[1] = ^2; Printed.Say(ix[1] + " " + ix[1].IsFromEnd);
            var h = new Hashtable(); h["k"] = "v"; Printed.Say(h["k"] + " " + h["K".ToLowerInvariant()] + " " + h.ContainsKey("K".ToLowerInvariant())); var sd = new StringDictionary(); sd["K"] = "v"; Printed.Say(sd["k"] + " " + sd.Count + " " + sd.ContainsKey("k")); foreach (DictionaryEntry e in sd) Printed.Say(e.Key + "=" + e.Value);
            var d = new Dictionary<string, int>(); IEqualityComparer<string> c = d.Comparer; Printed.Say(((IEqualityComparer<string>)(object)d.Comparer).Equals("a", "a")); Printed.Say(Mk<string>() + " " + Mk<int>()); static bool Mk<K>() { var q = new Dictionary<K, int>(); return (object)q.Comparer is IEqualityComparer<K>; } Printed.Say(new HashSet<string>().Comparer is IEqualityComparer<string>); Printed.Say(ReferenceEquals(new Dictionary<int, int>().Comparer, EqualityComparer<int>.Default) + " " + (new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase).Comparer == StringComparer.OrdinalIgnoreCase));
            IEnumerable<Task<int>> Gen() { for (int i = 0; i < 5; i++) { int n = i; yield return Task.Run(() => n * n); } } Printed.Say(string.Join(",", Gen().ToList().Select(z => z.Result))); Printed.Say(string.Join(",", Task.WhenAll(Gen()).Result));
        }
    }
}

namespace Interfaces
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.Serialization;
    using System.Numerics;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            object[] all = { 1, (byte)1, (sbyte)1, (short)1, (ushort)1, 1u, 1L, 1UL, 1f, 1d, 1m, 'c', true, "s", DateTime.Now, TimeSpan.Zero, Guid.Empty, DateTimeOffset.Now, DateOnly.MinValue, TimeOnly.MinValue, DayOfWeek.Monday, (nint)1, (nuint)1, new Version(1, 0), new BigInteger(3), (Half)1, Index.Start, new Range(), new int[1], new string[1], new List<int>(), new Dictionary<string, int>(), new HashSet<int>(), new Queue<int>(), new Stack<int>(), new LinkedList<int>(), new SortedList<int, int>(), new SortedDictionary<int, int>(), new SortedSet<int>(), new ArrayList(), new Hashtable(), new BitArray(3), new KeyValuePair<int, int>(1, 2), (1, 2), Tuple.Create(1, 2), new Action(() => { }), new Exception(), new System.Text.StringBuilder(), System.Globalization.CultureInfo.InvariantCulture, new System.Threading.CancellationToken(), new System.IO.MemoryStream(), new Random(), new Int128(0, 1), (UInt128)1, new ArraySegment<int>(new int[1]), new Lazy<int>(1), new WeakReference(null), new System.Net.IPAddress(0), new List<int>().GetEnumerator(), new System.Collections.ObjectModel.Collection<int>(), new System.Collections.Concurrent.ConcurrentDictionary<int, int>(), new System.Collections.Concurrent.ConcurrentQueue<int>(), new System.Collections.Concurrent.ConcurrentBag<int>(), new PriorityQueue<int, int>().UnorderedItems, new Complex(1, 2) };
            Type[] ifs = { typeof(IConvertible), typeof(IFormattable), typeof(IComparable), typeof(IDisposable), typeof(IEnumerable), typeof(ICollection), typeof(IList), typeof(IDictionary), typeof(IStructuralEquatable), typeof(IStructuralComparable), typeof(IFormatProvider), typeof(IAsyncResult), typeof(IAsyncDisposable), typeof(IEnumerator), typeof(IDictionaryEnumerator), typeof(IObjectReference), typeof(ISpanFormattable), typeof(System.Runtime.CompilerServices.ITuple), typeof(IComparable<int>), typeof(IEquatable<int>), typeof(IEnumerable<int>), typeof(ICollection<int>), typeof(IList<int>), typeof(IReadOnlyList<int>), typeof(IReadOnlyCollection<int>), typeof(ISet<int>), typeof(IReadOnlySet<int>), typeof(IDictionary<int, int>), typeof(IReadOnlyDictionary<int, int>), typeof(IComparable<string>), typeof(IEquatable<string>), typeof(IEnumerable<char>), typeof(IComparable<decimal>), typeof(IEquatable<decimal>), typeof(IComparable<DateTime>), typeof(IEquatable<Guid>), typeof(ILookup<int, int>), typeof(IGrouping<int, int>), typeof(IEnumerable<object>) };
            foreach (var o in all) { Printed.Say(o.GetType().Name + ": " + string.Join(" ", ifs.Where(i => i.IsInstanceOfType(o)).Select(i => i.Name + (i.IsGenericType ? "<" + i.GetGenericArguments()[0].Name + ">" : "")))); }
        }
    }
}

}
