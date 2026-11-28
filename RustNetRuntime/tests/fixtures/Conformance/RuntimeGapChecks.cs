using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Conformance;

// Milestone 8.6: runtime gaps System.Collections.Immutable walked into. Each
// was a wrong answer rather than an error, and each is checked here in a
// program's own code, so the check does not depend on the library.
static partial class Program
{
    // The usual .NET collection shape: a public struct enumerator that
    // implements nothing, and the interface implemented explicitly.
    sealed class Trio : IEnumerable<int>
    {
        public struct Enumerator { int i; public int Current => i; public bool MoveNext() => ++i <= 3; }
        public Enumerator GetEnumerator() => new Enumerator();
        IEnumerator<int> IEnumerable<int>.GetEnumerator() { yield return 1; yield return 2; yield return 3; }
        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<int>)this).GetEnumerator();
    }

    struct TickCounter { public int n; public int Current => n; public bool MoveNext() { n++; return n <= 3; } }

    // A struct enumerator holding a struct: `MoveNext` on the box writes
    // through `this.inner`, a field of a field of the boxed value.
    sealed class NestedTrio : IEnumerable<int>
    {
        public struct Enumerator : IEnumerator<int>
        {
            TickCounter inner;
            public int Current => inner.Current;
            object IEnumerator.Current => Current;
            public bool MoveNext() => inner.MoveNext();
            public void Reset() { }
            public void Dispose() { }
        }
        public Enumerator GetEnumerator() => new Enumerator();
        IEnumerator<int> IEnumerable<int>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    sealed class Shelf<T>
    {
        public static readonly Shelf<T> Empty = new Shelf<T>(new T[0]);
        readonly T[] items;
        Shelf(T[] items) { this.items = items; }
        public Shelf<T> With(T item) { var a = new T[items.Length + 1]; Array.Copy(items, a, items.Length); a[items.Length] = item; return new Shelf<T>(a); }
        public string Show() => string.Join(",", items);
    }

    static Shelf<T> ShelfOf<T>(params T[] items)
    {
        var shelf = Shelf<T>.Empty;
        foreach (var item in items) shelf = shelf.With(item);
        return shelf;
    }

    static string SpanText<T>(ReadOnlySpan<T> items)
    {
        var parts = new List<string>();
        for (int i = 0; i < items.Length; i++) parts.Add(items[i].ToString());
        return items.Length + ":" + string.Join(",", parts);
    }

    static T[] AsArrayOf<T>(object o) where T : class => o as T[];

    static string Message(Func<Exception> make)
    {
        try { throw make(); }
        catch (Exception e) { return e.Message; }
    }

    static void RuntimeGapChecks()
    {
        CheckStr("string.Join walks a struct-enumerator collection through its interface", string.Join(",", new Trio()), "1,2,3");
        CheckEq("and so does LINQ", new Trio().Sum(), 6);
        CheckEq("and new List<T>(collection)", new List<int>(new Trio()).Count, 3);
        CheckStr("a boxed struct enumerator advances a struct field of its own", string.Join(",", new NestedTrio()), "1,2,3");

        CheckStr("a constant ReadOnlySpan<int> has its own element width", SpanText<int>([1, 2, 3]), "3:1,2,3");
        CheckStr("as does one of long", SpanText<long>([4L, 5L]), "2:4,5");
        CheckStr("and of double", SpanText<double>([1.5, 2.5]), "2:1.5,2.5");

        CheckStr("a generic static field named in a generic method is that T's own", ShelfOf(8, -1).Show(), "8,-1");
        Check("as T[] inside a generic method tests the element type", AsArrayOf<string>(new[] { "a" }) != null && AsArrayOf<Exception>(new[] { "a" }) == null);
        Check("an array of a derived type is an array of its base", AsArrayOf<object>(new[] { "a" }) != null);
        Check("array.Clone() keeps the element type", ((int[])new[] { 1, 2 }.Clone()).Length == 2);

        CheckStr("new ArgumentNullException(name)", Message(() => new ArgumentNullException("key")), "Value cannot be null. (Parameter 'key')");
        CheckStr("new ArgumentNullException(name, message)", Message(() => new ArgumentNullException("key", "Missing")), "Missing (Parameter 'key')");
        CheckStr("new ArgumentOutOfRangeException(name)", Message(() => new ArgumentOutOfRangeException("index")), "Specified argument was out of the range of valid values. (Parameter 'index')");
        CheckStr("new ArgumentException(message, name)", Message(() => new ArgumentException("Bad", "value")), "Bad (Parameter 'value')");
        CheckStr("new ArgumentException(message, inner)", Message(() => new ArgumentException("Bad", new Exception("inner"))), "Bad");
        CheckStr("new ArgumentException()", Message(() => new ArgumentException()), "Value does not fall within the expected range.");
        int[] three = { 1, 2, 3 };
        int at = 3;
        CheckStr("IndexOutOfRangeException says what .NET says", Message(() => new Exception(three[at].ToString())), "Index was outside the bounds of the array.");

        Check("StringComparer.Ordinal is one instance", ReferenceEquals(StringComparer.Ordinal, StringComparer.Ordinal) && !ReferenceEquals(StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase));
        var byLength = Comparer<string>.Create((x, y) => x.Length.CompareTo(y.Length));
        CheckStr("Comparer<T>.Create compares with the delegate", $"{byLength.Compare("aaa", "b")} {byLength.Compare("b", "cc")}", "1 -1");
        CheckStr("KeyValuePair.Create", KeyValuePair.Create("k", 7).ToString(), "[k, 7]");
    }
}
