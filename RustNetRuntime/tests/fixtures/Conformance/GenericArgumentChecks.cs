using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance.Given;

class Fruit { public string N = "x"; }
class Pear : Fruit { }

// An object of a framework generic knows what it was made as, whoever made it:
// `new`, `new T()`, reflection, a query. Expected values were produced by dotnet.
static class GenericArgumentChecks
{
    static readonly StringBuilder s_said = new();
    static void Say(string line)
    {
        s_said.Append(line);
        while (s_said.Length > 0 && s_said[^1] == ' ') s_said.Length--;
        s_said.Append('\n');
    }

    static void Is(string name, Func<object> make, string expected)
    {
        string type;
        try { type = make().GetType().ToString().Replace("Conformance.Given.", ""); }
        catch (Exception e) { type = e.GetType().Name + ": " + e.Message; }
        Program.CheckStr("made as: " + name, type, expected);
    }

    static T New<T>() where T : new() => new T();
    static List<T> Lst<T>(params T[] a) => new List<T>(a);
    static object Box<T>(T v) => new KeyValuePair<string, T>("k", v);
    static Dictionary<K, V> Dic<K, V>() => new Dictionary<K, V>();
    static async Task<T> Later<T>(T v) { await Task.Yield(); return v; }

    public static void Run()
    {
        var words = new[] { "aa", "b", "cc" }; var nums = new List<int> { 3, 1, 2 };
        Is("new<T>", () => New<List<int>>(), "System.Collections.Generic.List`1[System.Int32]");
        Is("new<T>2", () => New<Dictionary<string, List<Fruit>>>(), "System.Collections.Generic.Dictionary`2[System.String,System.Collections.Generic.List`1[Fruit]]");
        Is("activator", () => Activator.CreateInstance(typeof(List<Fruit>)), "System.Collections.Generic.List`1[Fruit]");
        Is("activator<>", () => Activator.CreateInstance<HashSet<Fruit>>(), "System.Collections.Generic.HashSet`1[Fruit]");
        Is("activator args", () => Activator.CreateInstance(typeof(List<int>), new List<int> { 1 }), "System.Collections.Generic.List`1[System.Int32]");
        Is("make", () => Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), typeof(Fruit))), "System.Collections.Generic.Dictionary`2[System.String,Fruit]");
        Is("ctor", () => typeof(List<Pear>).GetConstructor(Type.EmptyTypes).Invoke(null), "System.Collections.Generic.List`1[Pear]");
        Is("lst", () => Lst(1.5, 2), "System.Collections.Generic.List`1[System.Double]");
        Is("dic", () => Dic<int, Fruit>(), "System.Collections.Generic.Dictionary`2[System.Int32,Fruit]");
        Is("kv", () => Box(new Fruit()), "System.Collections.Generic.KeyValuePair`2[System.String,Fruit]");
        Is("tolist", () => words.ToList(), "System.Collections.Generic.List`1[System.String]");
        Is("toarray", () => nums.ToArray(), "System.Int32[]");
        Is("todict", () => words.ToDictionary(w => w, w => w.Length), "System.Collections.Generic.Dictionary`2[System.String,System.Int32]");
        Is("todict1", () => words.ToDictionary(w => w), "System.Collections.Generic.Dictionary`2[System.String,System.String]");
        Is("toset", () => words.ToHashSet(), "System.Collections.Generic.HashSet`1[System.String]");
        Is("select.tolist", () => words.Select(w => w.Length).ToList(), "System.Collections.Generic.List`1[System.Int32]");
        Is("where.tolist", () => nums.Where(n => n > 1).ToList(), "System.Collections.Generic.List`1[System.Int32]");
        Is("groupby", () => words.GroupBy(w => w.Length).ToList(), "System.Collections.Generic.List`1[System.Linq.IGrouping`2[System.Int32,System.String]]");
        Is("group", () => words.GroupBy(w => w.Length).First().Key, "System.Int32");
        Is("zip", () => words.Zip(nums).ToList(), "System.Collections.Generic.List`1[System.ValueTuple`2[System.String,System.Int32]]");
        Is("chunk", () => nums.Chunk(2).ToList(), "System.Collections.Generic.List`1[System.Int32[]]");
        Is("orderby", () => nums.OrderBy(n => n).ToList(), "System.Collections.Generic.List`1[System.Int32]");
        Is("getrange", () => nums.GetRange(0, 1), "System.Collections.Generic.List`1[System.Int32]");
        Is("findall", () => nums.FindAll(n => n > 1), "System.Collections.Generic.List`1[System.Int32]");
        Is("convertall", () => nums.ConvertAll(n => n.ToString()), "System.Collections.Generic.List`1[System.String]");
        Is("asreadonly", () => nums.AsReadOnly(), "System.Collections.ObjectModel.ReadOnlyCollection`1[System.Int32]");
        Is("stack", () => new Stack<int>(), "System.Collections.Generic.Stack`1[System.Int32]");
        Is("queue", () => new Queue<string>(), "System.Collections.Generic.Queue`1[System.String]");
        Is("sorted", () => new SortedDictionary<string, int>(), "System.Collections.Generic.SortedDictionary`2[System.String,System.Int32]");
        Is("sortedset", () => new SortedSet<int>(), "System.Collections.Generic.SortedSet`1[System.Int32]");
        Is("sortedlist", () => new SortedList<string, int>(), "System.Collections.Generic.SortedList`2[System.String,System.Int32]");
        Is("linked", () => new LinkedList<int>(nums), "System.Collections.Generic.LinkedList`1[System.Int32]");
        Is("node", () => new LinkedList<int>(nums).First, "System.Collections.Generic.LinkedListNode`1[System.Int32]");
        Is("pq", () => new PriorityQueue<string, int>(), "System.Collections.Generic.PriorityQueue`2[System.String,System.Int32]");
        Is("conc", () => new ConcurrentDictionary<string, int>(), "System.Collections.Concurrent.ConcurrentDictionary`2[System.String,System.Int32]");
        Is("cq", () => new ConcurrentQueue<int>(), "System.Collections.Concurrent.ConcurrentQueue`1[System.Int32]");
        Is("cb", () => new ConcurrentBag<int>(), "System.Collections.Concurrent.ConcurrentBag`1[System.Int32]");
        Is("obs", () => new ObservableCollection<int>(nums), "System.Collections.ObjectModel.ObservableCollection`1[System.Int32]");
        Is("coll", () => new Collection<int>(), "System.Collections.ObjectModel.Collection`1[System.Int32]");
        Is("roc", () => new ReadOnlyCollection<int>(nums), "System.Collections.ObjectModel.ReadOnlyCollection`1[System.Int32]");
        Is("rod", () => new ReadOnlyDictionary<string, int>(new Dictionary<string, int>()), "System.Collections.ObjectModel.ReadOnlyDictionary`2[System.String,System.Int32]");
        Is("tuple", () => Tuple.Create(1, "a"), "System.Tuple`2[System.Int32,System.String]");
        Is("vtuple", () => (1, "a"), "System.ValueTuple`2[System.Int32,System.String]");
        Is("vtuple2", () => (new Fruit(), 2.5, 'c'), "System.ValueTuple`3[Fruit,System.Double,System.Char]");
        Is("lazy", () => new Lazy<int>(() => 3), "System.Lazy`1[System.Int32]");
        Is("wr", () => new WeakReference<Fruit>(new Fruit()), "System.WeakReference`1[Fruit]");
        Is("task", () => Task.FromResult(3), "System.Threading.Tasks.Task`1[System.Int32]");
        Is("later", () => { var t = Later("x"); t.Wait(); return t.Result; }, "System.String");
        Is("run", () => { var t = Task.Run(() => 4); t.Wait(); return t.Result; }, "System.Int32");
        Is("tcs", () => new TaskCompletionSource<int>(), "System.Threading.Tasks.TaskCompletionSource`1[System.Int32]");
        Is("tcs.task", () => new TaskCompletionSource<string>().Task, "System.Threading.Tasks.Task`1[System.String]");
        Is("tlocal", () => new ThreadLocal<int>(), "System.Threading.ThreadLocal`1[System.Int32]");
        Is("alocal", () => new AsyncLocal<string>(), "System.Threading.AsyncLocal`1[System.String]");
        Is("imm", () => ImmutableList.Create(1, 2), "System.Collections.Immutable.ImmutableList`1[System.Int32]");
        Is("immarr", () => ImmutableArray.Create(1, 2), "System.Collections.Immutable.ImmutableArray`1[System.Int32]");
        Is("immdict", () => ImmutableDictionary<string, int>.Empty, "System.Collections.Immutable.ImmutableDictionary`2[System.String,System.Int32]");
        Is("toimm", () => words.ToImmutableList(), "System.Collections.Immutable.ImmutableList`1[System.String]");
        Is("keys", () => words.ToDictionary(w => w, w => 1).Keys, "System.Collections.Generic.Dictionary`2+KeyCollection[System.String,System.Int32]");
        Is("values", () => words.ToDictionary(w => w, w => 1).Values, "System.Collections.Generic.Dictionary`2+ValueCollection[System.String,System.Int32]");
        Is("enum", () => nums.GetEnumerator(), "System.Collections.Generic.List`1+Enumerator[System.Int32]");
        Is("nullable", () => (int?)3, "System.Int32");
        Is("seg", () => new ArraySegment<int>(new int[3]), "System.ArraySegment`1[System.Int32]");
        Is("mem", () => new Memory<byte>(new byte[3]), "System.Memory`1[System.Byte]");
        Is("rmem", () => new ReadOnlyMemory<char>(new char[3]), "System.ReadOnlyMemory`1[System.Char]");
        Is("cmp", () => new List<Comparer<int>> { Comparer<int>.Default }, "System.Collections.Generic.List`1[System.Collections.Generic.Comparer`1[System.Int32]]");
        Is("func", () => (Func<int, string>)(n => ""), "System.Func`2[System.Int32,System.String]");
        Is("action", () => (Action<Fruit>)(n => { }), "System.Action`1[Fruit]");
        Is("prog", () => new Progress<int>(), "System.Progress`1[System.Int32]");
        Is("nested", () => new List<Dictionary<string, int?[]>>(), "System.Collections.Generic.List`1[System.Collections.Generic.Dictionary`2[System.String,System.Nullable`1[System.Int32][]]]");
        Is("elem", () => new List<List<Fruit>> { new() }[0], "System.Collections.Generic.List`1[Fruit]");
        Is("spread", () => { List<int> l = [.. nums, 4]; return l; }, "System.Collections.Generic.List`1[System.Int32]");
        Is("ienum", () => { IEnumerable<int> l = [1, 2]; return l.ToList(); }, "System.Collections.Generic.List`1[System.Int32]");
        Is("union", () => words.Union(words).ToList(), "System.Collections.Generic.List`1[System.String]");
        Is("agg", () => words.Aggregate(new List<char>(), (a, w) => { a.AddRange(w); return a; }), "System.Collections.Generic.List`1[System.Char]");
        object o = nums; Say($"{o is List<int>} {o is List<string>} {o is IList<int>} {o is IList<string>} {o is IEnumerable<object>} {o is IReadOnlyList<int>} {o is ICollection<long>} {o is IList} {o as List<Fruit> == null}");
        object p = new List<Pear>(); Say($"{p is IEnumerable<Fruit>} {p is List<Fruit>} {p is IReadOnlyList<Fruit>} {p is IList<Fruit>} {p is IEnumerable<object>} {p is IReadOnlyCollection<string>}");
        object d = new Dictionary<string, Pear>(); Say($"{d is IDictionary<string, Pear>} {d is IDictionary<string, Fruit>} {d is Dictionary<string, Fruit>} {d is IEnumerable<KeyValuePair<string, Pear>>} {d is IReadOnlyDictionary<string, Pear>}");
        foreach (var ty in new[] { typeof(IEnumerable<int>), typeof(List<int>), typeof(IList<string>), typeof(IEnumerable<object>) }) s_said.Append(ty.IsInstanceOfType(nums) + " " + ty.IsAssignableFrom(nums.GetType()) + ", "); Say("");
        foreach (var ty in new[] { typeof(IEnumerable<int>), typeof(List<int>), typeof(IList<string>) }) { var l = words.Select(w => w.Length).ToList(); s_said.Append(ty.IsInstanceOfType(l) + " "); } Say("");
        try { var bad = (List<string>)o; Say("cast ok"); } catch (InvalidCastException e) { Say("cast fails " + e.Message.Split(' ')[^1]); }
        switch (o) { case List<string> s: Say("strings"); break; case List<int> i: Say("ints " + i.Count); break; }
        var by = new Dictionary<Type, string> { [typeof(List<int>)] = "ints", [typeof(List<string>)] = "strings", [typeof(Dictionary<string, int>)] = "dict" };
        Say(by[nums.GetType()] + by[words.ToList().GetType()] + by[words.ToDictionary(w => w, w => 1).GetType()] + by.ContainsKey(typeof(List<>)) + (nums.GetType() == typeof(List<string>)) + nums.GetType().Equals(typeof(List<int>)) + (words.ToList().GetType() == nums.GetType()));
        Say(string.Join(",", nums.GetType().GetGenericArguments().Select(t => t.Name)) + nums.GetType().GetElementType() + nums.GetType().IsConstructedGenericType + nums.GetType().ContainsGenericParameters + nums.GetType().GetProperty("Item").PropertyType + nums.GetType().GetMethod("Add").GetParameters()[0].ParameterType);
        var clone = (IList)Activator.CreateInstance(words.ToList().GetType()); clone.Add("z"); Say(clone.GetType() + " " + clone.Count);
        string[] expected =
        [
            "True False True False False True False True True",
            "True False True False True False",
            "True False False True True",
            "True True, True True, False False, False False,",
            "True True False",
            "cast fails 'System.Collections.Generic.List`1[System.String]'.",
            "ints 3",
            "intsstringsdictFalseFalseTrueFalse",
            "Int32TrueFalseSystem.Int32System.Int32",
            "System.Collections.Generic.List`1[System.String] 1",
        ];
        string[] said = s_said.ToString().Split('\n');
        for (int n = 0; n < expected.Length; n++) Program.CheckStr("made as, asked " + n, said[n], expected[n]);
        int seen = 0;
        using var done = new ManualResetEventSlim();
        IProgress<int> progress = new Progress<int>(v => { seen = v; done.Set(); });
        progress.Report(7);
        Program.CheckStr("progress", done.Wait(5000) + " " + seen, "True 7");
        IList<int> view = nums.AsReadOnly();
        nums.Add(9);
        Program.CheckStr("a read-only view", $"{view.Count} {view[3]} {view.IsReadOnly} {view.Contains(9)}", "4 9 True True");
        // Avalonia's MultiBinding hands its converter such a view of an array.
        var slots = new object[2];
        var live = new System.Collections.ObjectModel.ReadOnlyCollection<object>(slots);
        slots[0] = true;
        slots[1] = "b";
        Program.CheckStr("a read-only view of an array", $"{live.Count} {live[0]} {live[1]} {live.IndexOf("b")} {string.Join("+", live)}", "2 True b 1 True+b");
        var bytes = new byte[3];
        var small = new System.Collections.ObjectModel.ReadOnlyCollection<byte>(bytes);
        bytes[2] = 200;
        int sum = 0;
        foreach (byte b in small) sum += b;
        var copy = new byte[4];
        small.CopyTo(copy, 1);
        Program.CheckStr("and of bytes", $"{small[2]} {small.Contains(200)} {sum} {copy[3]} {small.Last()}", "200 True 200 200 200");
        var dates = new DateTime[2];
        IReadOnlyList<DateTime> days = new System.Collections.ObjectModel.ReadOnlyCollection<DateTime>(dates);
        dates[1] = new DateTime(2027, 1, 1);
        Program.CheckStr("and of structs", $"{days[1].Year} {days.Count(d => d.Year == 2027)}", "2027 1");
        var shelf = new System.Collections.ObjectModel.ObservableCollection<string> { "a" };
        var shown = new System.Collections.ObjectModel.ReadOnlyCollection<string>(shelf);
        var twice = new System.Collections.ObjectModel.ReadOnlyCollection<string>(shown);
        shelf.Add("b");
        shelf[0] = "c";
        Program.CheckStr("and of a collection", string.Join("", shown) + " " + string.Join("", twice), "cb cb");
    }
}
