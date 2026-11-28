using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Conformance;

// Milestone 8.6: System.Collections.Immutable, which Akka.NET reaches for in
// its first static constructor. RustBCL supplies it as C# (managed/
// RustBCL.Immutable). Orders are checked with int keys, whose hash is
// themselves — .NET randomises string hashes per process, so a string-keyed
// order is not something two runs of dotnet agree on either.
static partial class Program
{
    sealed class GridKey : IEquatable<GridKey>
    {
        public readonly int X, Y;
        public GridKey(int x, int y) { X = x; Y = y; }
        public bool Equals(GridKey other) => other != null && other.X == X && other.Y == Y;
        public override bool Equals(object obj) => Equals(obj as GridKey);
        public override int GetHashCode() => X * 31 + Y;
        public override string ToString() => $"({X},{Y})";
    }

    static string Join<T>(IEnumerable<T> items) => string.Join(",", items);

    static string Throws(Action action)
    {
        try { action(); return "none"; }
        catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
    }

    static void ImmutableChecks()
    {
        // The comparer the hashed collections lean on must hash as .NET does,
        // or every hashed order below comes out different.
        CheckEq("EqualityComparer<int>.Default hashes an int as itself", EqualityComparer<int>.Default.GetHashCode(42), 42);
        CheckEq("and a user type through its own GetHashCode", EqualityComparer<GridKey>.Default.GetHashCode(new GridKey(2, 3)), 65);
        CheckEq("and a long by folding its halves", EqualityComparer<long>.Default.GetHashCode(0x1_0000_0002L), 3);

        ImmutableArrayChecks();
        ImmutableListChecks();
        ImmutableHashedChecks();
        ImmutableSortedChecks();
        ImmutableQueueStackChecks();
        ImmutableInterlockedChecks();
    }

    static void ImmutableArrayChecks()
    {
        var empty = ImmutableArray<int>.Empty;
        var a = ImmutableArray.Create(3, 1, 2);
        var b = a.Add(5).Insert(0, 9);
        CheckStr("ImmutableArray Add/Insert leave the original alone", Join(a) + "|" + Join(b), "3,1,2|9,3,1,2,5");
        CheckStr("Sort, Remove, RemoveAt, SetItem", Join(b.Sort()) + "|" + Join(b.Remove(1)) + "|" + Join(b.RemoveAt(0)) + "|" + Join(b.SetItem(1, 7)), "1,2,3,5,9|9,3,2,5|3,1,2,5|9,7,1,2,5");
        CheckStr("RemoveRange removes one match per item", Join(ImmutableArray.Create(1, 2, 1, 3, 1).RemoveRange(new[] { 1, 1 })), "2,3,1");
        CheckStr("RemoveAll, Replace, Slice, InsertRange", Join(b.RemoveAll(x => x > 2)) + "|" + Join(b.Replace(3, 4)) + "|" + Join(b.Slice(1, 2)) + "|" + Join(a.InsertRange(1, new[] { 7, 8 })), "1,2|9,4,1,2,5|3,1|3,7,8,1,2");
        CheckStr("IndexOf, LastIndexOf, Contains", $"{b.IndexOf(1)} {ImmutableArray.Create(1, 2, 1).LastIndexOf(1)} {b.Contains(5)} {b.Contains(6)}", "2 2 True False");
        Check("an array already sorted comes back as itself", ImmutableArray.Create(1, 2, 3) is var sorted && sorted.Sort() == sorted);
        Check("== compares the underlying array", a == a && a != ImmutableArray.Create(3, 1, 2));
        CheckStr("Empty, default, IsDefaultOrEmpty", $"{empty.IsEmpty} {empty.Length} {default(ImmutableArray<int>).IsDefault} {default(ImmutableArray<int>).IsDefaultOrEmpty} {empty.IsDefault}", "True 0 True True False");
        CheckStr("a default array throws on Length", Throws(() => { var d = default(ImmutableArray<int>); _ = d.Length; }), "NullReferenceException: Object reference not set to an instance of an object.");
        CheckStr("an index outside it throws IndexOutOfRange", Throws(() => _ = a[3]), "IndexOutOfRangeException: Index was outside the bounds of the array.");
        CheckStr("LINQ runs over one", Join(a.Where(x => x != 1).Select(x => x * 10)) + " " + a.Sum(), "30,20 6");
        int total = 0;
        foreach (var x in b) total += x;
        CheckEq("the struct enumerator walks it", total, 20);
        CheckStr("ToImmutableArray and CreateRange", Join(new List<int> { 4, 5 }.ToImmutableArray()) + "|" + Join(ImmutableArray.CreateRange(a, x => x.ToString() + "!")), "4,5|3!,1!,2!");
        CheckStr("AsSpan reads the same elements", $"{a.AsSpan().Length} {a.AsSpan()[2]} {a.AsSpan(1, 2)[0]}", "3 2 1");
        CheckEq("BinarySearch over a sorted one", ImmutableArray.Create(1, 3, 5, 7).BinarySearch(5), 2);
        CheckEq("and the complement where it would go", ImmutableArray.Create(1, 3, 5, 7).BinarySearch(4), ~2);

        var builder = ImmutableArray.CreateBuilder<string>();
        builder.Add("c");
        builder.Add("a");
        builder.Insert(1, "b");
        builder.Sort();
        CheckStr("ImmutableArray.Builder adds, inserts, sorts", Join(builder.ToImmutable()) + " " + builder.Count, "a,b,c 3");
        builder.RemoveAt(0);
        builder[0] = "B";
        CheckStr("and stays usable after ToImmutable", Join(builder) + " " + builder.IndexOf("c"), "B,c 1");
        var fixedSize = ImmutableArray.CreateBuilder<int>(2);
        fixedSize.Add(1);
        CheckStr("MoveToImmutable needs Count == Capacity", Throws(() => fixedSize.MoveToImmutable()), "InvalidOperationException: MoveToImmutable can only be performed when Count equals Capacity.");
        fixedSize.Add(2);
        var moved = fixedSize.MoveToImmutable();
        CheckStr("and then hands the storage over", Join(moved) + " " + fixedSize.Count + " " + fixedSize.Capacity, "1,2 0 0");
        var cast = ImmutableArray<object>.CastUp(ImmutableArray.Create("x", "y"));
        CheckStr("CastUp and As", cast.Length + " " + cast.As<string>().IsDefault + " " + cast.As<GridKey>().IsDefault, "2 False True");
        IImmutableList<int> asInterface = a;
        CheckStr("through IImmutableList", Join(asInterface.Add(4)) + " " + asInterface.Count, "3,1,2,4 3");
    }

    static void ImmutableListChecks()
    {
        var list = ImmutableList<int>.Empty;
        for (int i = 0; i < 100; i++) list = list.Add(i);
        CheckStr("ImmutableList of 100 by Add", $"{list.Count} {list[0]} {list[50]} {list[99]} {list.Sum()}", "100 0 50 99 4950");
        var removed = list.RemoveAt(50).RemoveAt(0).Insert(10, -1);
        CheckStr("RemoveAt and Insert by position", $"{removed.Count} {removed[0]} {removed[9]} {removed[10]} {removed[11]} {removed[49]} {removed[50]}", "99 1 10 -1 11 49 51");
        Check("the original is untouched", list.Count == 100 && list[50] == 50);
        var words = ImmutableList.Create("pear", "fig", "apple", "kiwi");
        CheckStr("Sort, Reverse, SetItem, Replace", Join(words.Sort()) + "|" + Join(words.Reverse()) + "|" + Join(words.SetItem(1, "plum")) + "|" + Join(words.Replace("kiwi", "lime")), "apple,fig,kiwi,pear|kiwi,apple,fig,pear|pear,plum,apple,kiwi|pear,fig,apple,lime");
        CheckStr("Sort by a Comparison", Join(words.Sort((x, y) => x.Length.CompareTo(y.Length))), "fig,pear,kiwi,apple");
        CheckStr("FindAll, Find, FindIndex, Exists, TrueForAll", Join(words.FindAll(w => w.Contains('i'))) + $" {words.Find(w => w.StartsWith("a"))} {words.FindIndex(w => w.Length == 4)} {words.FindLastIndex(w => w.Length == 4)} {words.Exists(w => w == "fig")} {words.TrueForAll(w => w.Length > 2)}", "fig,kiwi apple 0 3 True True");
        CheckStr("GetRange, RemoveRange, RemoveAll, InsertRange", Join(list.GetRange(10, 3)) + "|" + Join(list.RemoveRange(2, 97)) + "|" + list.RemoveAll(x => x % 2 == 0).Count + "|" + Join(words.InsertRange(2, new[] { "x", "y" })), "10,11,12|0,1,99|50|pear,fig,x,y,apple,kiwi");
        CheckStr("ConvertAll, IndexOf, Contains, BinarySearch", Join(words.ConvertAll(w => w.Length)) + $" {words.IndexOf("apple")} {words.Contains("plum")} {list.BinarySearch(73)}", "4,3,5,4 2 False 73");
        CheckStr("an index outside it throws", Throws(() => _ = words[4]), "ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'index')");
        CheckStr("Replace of a missing value throws", Throws(() => words.Replace("plum", "x")), "ArgumentException: Cannot find the old value (Parameter 'oldValue')");
        var builder = words.ToBuilder();
        builder.Add("date");
        builder.Remove("fig");
        builder.Sort();
        builder[0] = "APPLE";
        CheckStr("ImmutableList.Builder", Join(builder.ToImmutable()) + " " + Join(words), "APPLE,date,kiwi,pear pear,fig,apple,kiwi");
        CheckStr("ToImmutableList over LINQ", Join(Enumerable.Range(1, 5).Where(x => x % 2 == 1).ToImmutableList()), "1,3,5");
        IImmutableList<string> asInterface = words;
        CheckStr("the IImmutableList extensions", Join(asInterface.Remove("fig")) + " " + asInterface.IndexOf("kiwi"), "pear,apple,kiwi 3");
    }

    static void ImmutableHashedChecks()
    {
        var map = ImmutableDictionary<int, string>.Empty.Add(5, "five").Add(-3, "minus three").Add(10, "ten").Add(0, "zero");
        CheckStr("ImmutableDictionary enumerates by signed hash", Join(map.Select(p => p.Key)), "-3,0,5,10");
        CheckStr("indexer, TryGetValue, ContainsKey, Count", $"{map[10]} {map.TryGetValue(7, out var none)} {none == null} {map.ContainsKey(-3)} {map.Count}", "ten False True True 4");
        var changed = map.SetItem(5, "FIVE").Remove(0).Add(7, "seven");
        CheckStr("SetItem, Remove, Add make a new map", Join(changed.Select(p => p.Key + "=" + p.Value)) + " " + map[5], "-3=minus three,5=FIVE,7=seven,10=ten five");
        Check("Add of the same key and value is no change", ReferenceEquals(map.Add(5, "five"), map));
        CheckStr("Add of the same key with another value throws", Throws(() => map.Add(5, "cinq")), "ArgumentException: An element with the same key but a different value already exists. Key: '5'");
        CheckStr("a missing key throws KeyNotFound", Throws(() => _ = map[42]), "KeyNotFoundException: The given key '42' was not present in the dictionary.");
        CheckStr("a null key throws", Throws(() => ImmutableDictionary<string, int>.Empty.Add(null, 1)), "ArgumentNullException: Value cannot be null. (Parameter 'key')");
        CheckStr("Keys and Values", Join(map.Keys) + "|" + Join(map.Values), "-3,0,5,10|minus three,zero,five,ten");
        CheckStr("AddRange, SetItems, RemoveRange", Join(map.AddRange(new Dictionary<int, string> { [1] = "one" }).Keys) + "|" + Join(map.SetItems(new[] { KeyValuePair.Create(10, "TEN") }).Values) + "|" + Join(map.RemoveRange(new[] { 5, 10, 99 }).Keys), "-3,0,1,5,10|minus three,zero,five,TEN|-3,0");
        CheckStr("ContainsValue, Contains(pair), TryGetKey", $"{map.ContainsValue("zero")} {map.Contains(KeyValuePair.Create(0, "zero"))} {map.Contains(KeyValuePair.Create(0, "nil"))} {map.TryGetKey(10, out var actual)} {actual}", "True True False True 10");

        var points = ImmutableDictionary<GridKey, string>.Empty.Add(new GridKey(1, 2), "a").Add(new GridKey(0, 1), "b").Add(new GridKey(3, 0), "c");
        CheckStr("a user key is found by its Equals and hashed by its GetHashCode", points[new GridKey(1, 2)] + " " + Join(points.Keys), "a (0,1),(1,2),(3,0)");
        var nocase = ImmutableDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase).Add("Alpha", 1);
        CheckStr("a key comparer is honoured", $"{nocase["ALPHA"]} {nocase.ContainsKey("alpha")} {nocase.KeyComparer == StringComparer.OrdinalIgnoreCase}", "1 True True");

        var builder = map.ToBuilder();
        builder[20] = "twenty";
        builder.Remove(-3);
        builder.Add(1, "one");
        CheckStr("ImmutableDictionary.Builder", Join(builder.ToImmutable().Keys) + " " + builder.Count + " " + map.Count, "0,1,5,10,20 5 4");
        var fromLinq = Enumerable.Range(1, 4).ToImmutableDictionary(x => x * x, x => x.ToString());
        CheckStr("ToImmutableDictionary with selectors", Join(fromLinq.Select(p => p.Key + ":" + p.Value)), "1:1,4:2,9:3,16:4");
        IImmutableDictionary<int, string> asInterface = map;
        CheckStr("through IImmutableDictionary", asInterface.GetValueOrDefault(99, "?") + " " + asInterface.Remove(5).Count + " " + asInterface.Contains(10, "ten"), "? 3 True");

        var set = ImmutableHashSet.Create(8, -1, 3, 8, 0);
        CheckStr("ImmutableHashSet drops duplicates and orders by hash", Join(set) + " " + set.Count, "-1,0,3,8 4");
        CheckStr("Union, Intersect, Except, SymmetricExcept", Join(set.Union(new[] { 2, 3 })) + "|" + Join(set.Intersect(new[] { 3, 8, 9 })) + "|" + Join(set.Except(new[] { 0 })) + "|" + Join(set.SymmetricExcept(new[] { 3, 4 })), "-1,0,2,3,8|3,8|-1,3,8|-1,0,4,8");
        CheckStr("set relations", $"{set.IsSubsetOf(new[] { -1, 0, 3, 8, 9 })} {set.IsProperSubsetOf(new[] { -1, 0, 3, 8 })} {set.IsSupersetOf(new[] { 3, 8 })} {set.IsProperSupersetOf(new[] { -1, 0, 3, 8 })} {set.Overlaps(new[] { 7, 8 })} {set.SetEquals(new[] { 8, 3, 0, -1, 3 })}", "True False True False True True");
        Check("Add of a member is no change", ReferenceEquals(set.Add(3), set) && ReferenceEquals(set.Remove(99), set));
        var setBuilder = set.ToBuilder();
        CheckStr("ImmutableHashSet.Builder", $"{setBuilder.Add(5)} {setBuilder.Add(5)} {setBuilder.Remove(-1)} " + Join(setBuilder.ToImmutable()), "True False True 0,3,5,8");
        CheckStr("ToImmutableHashSet with a comparer", ImmutableHashSet.CreateRange(StringComparer.OrdinalIgnoreCase, new[] { "a", "A", "b" }).Count.ToString(), "2");
    }

    static void ImmutableSortedChecks()
    {
        var sorted = ImmutableSortedDictionary<string, int>.Empty.Add("pear", 1).Add("apple", 2).Add("fig", 3);
        CheckStr("ImmutableSortedDictionary orders by key", Join(sorted.Keys) + " " + Join(sorted.Values), "apple,fig,pear 2,3,1");
        CheckStr("SetItem, Remove, ContainsKey", Join(sorted.SetItem("fig", 30).Remove("pear").Select(p => p.Key + "=" + p.Value)) + $" {sorted.ContainsKey("fig")}", "apple=2,fig=30 True");
        CheckStr("a missing key throws", Throws(() => _ = sorted["kiwi"]), "KeyNotFoundException: The given key 'kiwi' was not present in the dictionary.");
        var descending = ImmutableSortedDictionary.Create<int, string>(Comparer<int>.Create((x, y) => y.CompareTo(x))).Add(1, "a").Add(3, "c").Add(2, "b");
        CheckStr("with a comparer of its own", Join(descending.Keys), "3,2,1");
        var big = ImmutableSortedDictionary<int, int>.Empty;
        for (int i = 0; i < 200; i++) big = big.Add((i * 37) % 200, i);
        for (int i = 0; i < 200; i += 2) big = big.Remove(i);
        CheckStr("stays sorted through many adds and removes", $"{big.Count} {big.Keys.First()} {big.Keys.Last()} {big.Keys.Zip(big.Keys.Skip(1), (x, y) => x < y).All(ok => ok)}", "100 1 199 True");

        var set = ImmutableSortedSet.Create(5, 1, 4, 1, 3);
        CheckStr("ImmutableSortedSet", Join(set) + $" {set.Count} {set.Min} {set.Max} {set[2]} {set.IndexOf(4)} {set.IndexOf(2)}", "1,3,4,5 4 1 5 4 2 -2");
        CheckStr("Reverse, Union, Intersect, Except", Join(set.Reverse()) + "|" + Join(set.Union(new[] { 2, 9 })) + "|" + Join(set.Intersect(new[] { 4, 5, 6 })) + "|" + Join(set.Except(new[] { 1 })), "5,4,3,1|1,2,3,4,5,9|4,5|3,4,5");
        var sortedBuilder = set.ToBuilder();
        sortedBuilder.Add(0);
        sortedBuilder.Remove(5);
        CheckStr("ImmutableSortedSet.Builder", Join(sortedBuilder.ToImmutable()) + $" {sortedBuilder.Min} {sortedBuilder.Max}", "0,1,3,4 0 4");
        CheckStr("ToImmutableSortedSet with a comparer", Join(new[] { "b", "C", "a" }.ToImmutableSortedSet(StringComparer.Ordinal)), "C,a,b");
    }

    static void ImmutableQueueStackChecks()
    {
        var stack = ImmutableStack<int>.Empty.Push(1).Push(2).Push(3);
        CheckStr("ImmutableStack is last in, first out", Join(stack) + $" {stack.Peek()} " + Join(stack.Pop()), "3,2,1 3 2,1");
        var popped = stack.Pop(out int top);
        CheckStr("Pop(out) hands back the top", $"{top} {Join(popped)} {ImmutableStack.Create(1, 2, 3).Peek()}", "3 2,1 3");
        CheckStr("an empty stack refuses Peek", Throws(() => ImmutableStack<int>.Empty.Peek()), "InvalidOperationException: This operation does not apply to an empty instance.");
        Check("Empty is shared", ReferenceEquals(ImmutableStack<int>.Empty, stack.Clear()) && ImmutableStack<int>.Empty.IsEmpty);

        var queue = ImmutableQueue<string>.Empty.Enqueue("a").Enqueue("b").Enqueue("c");
        var rest = queue.Dequeue(out var first).Enqueue("d");
        CheckStr("ImmutableQueue is first in, first out", Join(queue) + $" {first} " + Join(rest) + " " + Join(rest.Dequeue().Dequeue()), "a,b,c a b,c,d d");
        CheckStr("an empty queue refuses Dequeue", Throws(() => ImmutableQueue<string>.Empty.Dequeue()), "InvalidOperationException: This operation does not apply to an empty instance.");
        IImmutableQueue<string> asInterface = queue;
        asInterface = asInterface.Dequeue(out var head);
        CheckStr("the IImmutableQueue extension", head + " " + Join(asInterface), "a b,c");
    }

    static ImmutableDictionary<string, int> sharedCounts = ImmutableDictionary<string, int>.Empty;
    static ImmutableList<int> sharedList = ImmutableList<int>.Empty;
    static ImmutableArray<int> sharedArray;

    static void ImmutableInterlockedChecks()
    {
        Check("ImmutableInterlocked.TryAdd adds once", ImmutableInterlocked.TryAdd(ref sharedCounts, "a", 1) && !ImmutableInterlocked.TryAdd(ref sharedCounts, "a", 2));
        CheckEq("GetOrAdd returns what is there", ImmutableInterlocked.GetOrAdd(ref sharedCounts, "a", 9), 1);
        CheckEq("or adds what the factory makes", ImmutableInterlocked.GetOrAdd(ref sharedCounts, "bb", k => k.Length), 2);
        CheckEq("AddOrUpdate updates", ImmutableInterlocked.AddOrUpdate(ref sharedCounts, "a", 0, (k, v) => v + 10), 11);
        Check("TryUpdate only on the expected value", !ImmutableInterlocked.TryUpdate(ref sharedCounts, "a", 5, 1) && ImmutableInterlocked.TryUpdate(ref sharedCounts, "a", 5, 11));
        Check("TryRemove hands the value back", ImmutableInterlocked.TryRemove(ref sharedCounts, "a", out int was) && was == 5 && sharedCounts.Count == 1);
        Check("Update swaps in the new version", ImmutableInterlocked.Update(ref sharedList, l => l.Add(4)) && !ImmutableInterlocked.Update(ref sharedList, l => l));
        Check("InterlockedInitialize sets a default array once", ImmutableInterlocked.InterlockedInitialize(ref sharedArray, ImmutableArray.Create(1)) && !ImmutableInterlocked.InterlockedInitialize(ref sharedArray, ImmutableArray.Create(2)) && sharedArray[0] == 1);
        Check("Update on an ImmutableArray", ImmutableInterlocked.Update(ref sharedArray, a => a.Add(2)) && sharedArray.Length == 2);

        var counts = ImmutableDictionary<int, int>.Empty;
        var threads = new System.Threading.Thread[4];
        for (int t = 0; t < threads.Length; t++)
        {
            threads[t] = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 250; i++) ImmutableInterlocked.AddOrUpdate(ref counts, i % 10, 1, (k, v) => v + 1);
            });
            threads[t].Start();
        }
        foreach (var thread in threads) thread.Join();
        CheckStr("four threads lose no update", $"{counts.Count} {counts.Values.Sum()} {counts[3]}", "10 1000 100");
    }
}
