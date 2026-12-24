using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

// What an object-relational mapper asks of the runtime: queries that are data,
// methods that are the same object however they were found, comparers with two
// `Equals`, and the shapes of the framework's own types.
namespace Checked
{

static class QueryChecks
{
    public static void Run()
    {
        Printed.Compare("queries as data", Queries, """
            Tree Constant
            .Where(t => (t.Height > 20)).OrderByDescending(t => t.Height).Select(t => new <>f__AnonymousType1`2(Name = t.Name, H = (t.Height * 2)))
            { Name = Meranti, H = 84.5 }
            { Name = Kenari, H = 61 }
            { Name = Ulin, H = 50 }
            4 2 True 7728 29.125 42.25 Jati
            Kenari Tree { Name = Jati, Height = 18.75, Year = 2001, Garden = Purwodadi } Tree { Name = Jati, Height = 18.75, Year = 2001, Garden = Purwodadi } True
            Bogor: Kenari,Meranti
            Cibodas: Ulin
            Purwodadi: Jati
            { k = Bogor, n = 2, m = 42.25 }
            { k = Cibodas, n = 1, m = 25 }
            { k = Purwodadi, n = 1, m = 18.75 }
            Kenari@1817 Meranti@1817 Ulin@1852
            K,M,U,a
            3Jati,2Ulin,1Meranti,0Kenari KMUJ Ulin
            Meranti,Kenari,Ulin,Jati
            True True 1920,1817,2001,1,2 Jati 3|1 4
            Jati,Ulin,Kenari,Meranti t => t.Height
            Kenari Meranti Ulin Jati Tree
            3991 2
            Sequence contains no matching element
            KenariBogor,MerantiCibodas 4 24
            """);
        Printed.Compare("one method, one object", Methods, """
            True True True Boolean StartsWith(System.String)
            True True True Boolean StartsWith(Char)
            True True True System.String ToUpper()
            True True True System.String Concat(System.String, System.String)
            True True True System.Decimal Abs(System.Decimal)
            True True True System.DateTime AddDays(Double)
            True True True Boolean Contains(Int32)
            True True True System.String ToString()
            True True True Boolean Any[Int32](System.Collections.Generic.IEnumerable`1[System.Int32])
            True True True Int32 Count[Int32](System.Linq.IQueryable`1[System.Int32])
            True True True
            True True
            """);
        Printed.Compare("methods by their type parameters", Counted, """
            Boolean TryParse[TEnum](System.String, TEnum ByRef)
            Boolean TryParse(System.Type, System.String, System.Object ByRef)
            Boolean TryParse[TEnum](System.String, Boolean, TEnum ByRef)
            !!0 !!0& True
            Int32 IndexOf[T](T[], T)
            Int32 Count[TSource](System.Collections.Generic.IEnumerable`1[TSource])
            Void Two[A,B](B, A) Void Two(Int32, Int32) True
            """);
        Printed.Compare("overrides through two generic classes", Overrides, """
            -2147482646:Int32True -32766:Int16True 00000001-0002-0003-0000-000000000000:GuidTrue s1:StringTrue
            -2147482645:Int32True -32765:Int16True 00000002-0002-0003-0000-000000000000:GuidTrue s2:StringTrue
            -2147482644:Int32True -32764:Int16True 00000003-0002-0003-0000-000000000000:GuidTrue s3:StringTrue
            Int32 Next(Entry) _c True Boolean Temporary
            TU mine
            """);
        Printed.Compare("members that only look alike", Alike, """
            named default kind renamed own kind named
            7 box of Int32 8 9 box of Int64
            True new True
            """);
        Printed.Compare("comparers with two Equals", Comparers, """
            ttt 2 3 False
            1,2 True
            b,z
            tTrue 1
            """);
        Printed.Compare("lambdas as arguments of calls", Quotes, """
            Quote Expression`1 42
            Quote Expression`1 x => (x + 2)
            42 12
            Multiply MemberAccess Value 15 Quote
            Expression of type arg0
            """);
        Printed.Compare("assignments and nodes of one's own", Nodes, """
            [(x + 1)] [(9 + 1)] Marked 10 True
            Set 5 (h.Set = 5)
            Fixed Expression must be writeable (Parameter 'left')
            Get Expression must be writeable (Parameter 'left')
            Both 5 (h.Both = 5)
            """);
        Printed.Compare("keys and values of a dictionary", Keys, """
            True True True TrueFalseTrueTrueFalse
            ICollection`1<String> IEnumerable`1<String> IReadOnlyCollection`1<String>
            True True System.ValueType
            """);
        Printed.Compare("shapes of the framework's types", Shapes, """
            Stream abstract : MarshalByRefObject
            MemoryStream : Stream
            TimeSpan sealed value : ValueType
            DateTimeOffset sealed value : ValueType
            Guid sealed value : ValueType
            Math abstract sealed : Object
            StringComparer abstract : Object
            Array abstract : Object
            Int32[] sealed : Array
            CancellationToken sealed value : ValueType
            Expression abstract : Object
            TextWriter abstract : MarshalByRefObject
            Random : Object
            String sealed : Object
            Nullable`1 sealed value : ValueType
            Lazy`1 : Object
            Lazy`1 : Object
            ArraySegment`1 sealed value : ValueType
            OperationCanceledException < SystemException < Exception
            TaskCanceledException < OperationCanceledException < SystemException < Exception
            SocketException < Win32Exception < ExternalException < SystemException < Exception
            TargetParameterCountException < ApplicationException < Exception
            InvalidDataException < SystemException < Exception
            FileNotFoundException < IOException < SystemException < Exception
            AggregateException < Exception
            """);
        Printed.Compare("members of types", Members, """
            garden.trees nm 2 varchar(9) True Computed Name
            True True True False True Name True
            Empty:System.ReadOnlySpan`1[System.Char] IsEmpty:System.Boolean Item:System.Char& Length:System.Int32
            Empty:System.Memory`1[System.Int32] IsEmpty:System.Boolean Length:System.Int32 Span:System.Span`1[System.Int32]
            4 1
            """);
        Printed.Compare("value tasks and objects without constructors", Values, """
            True 5 6 True True True
            0 True 0 0 Point
            ArgumentException
            MemberAccessException
            """);
        Printed.Compare("a struct made while others collect", Collecting, """
            0
            """);
    }

    record Tree(string Name, double Height, int Year, string Garden);

    static readonly List<Tree> s_trees = [new("Kenari", 30.5, 1920, "Bogor"), new("Meranti", 42.25, 1817, "Bogor"), new("Ulin", 25, 1990, "Cibodas"), new("Jati", 18.75, 2001, "Purwodadi")];

    static void Queries()
    {
        IQueryable<Tree> q = s_trees.AsQueryable();
        Printed.Say(q.ElementType.Name + " " + q.Expression.NodeType);
        var w = q.Where(t => t.Height > 20).OrderByDescending(t => t.Height).Select(t => new { t.Name, H = t.Height * 2 });
        Printed.Say(w.Expression.ToString().Substring(w.Expression.ToString().IndexOf(".Where")));
        foreach (var x in w) Printed.Say(x);
        Printed.Say(q.Count() + " " + q.Count(t => t.Year < 1950) + " " + q.Any(t => t.Name == "Ulin") + " " + q.Sum(t => t.Year) + " " + q.Average(t => t.Height) + " " + q.Max(t => t.Height) + " " + q.Min(t => t.Name));
        Printed.Say(q.First(t => t.Garden == "Bogor").Name + " " + q.Single(t => t.Year == 2001) + " " + q.LastOrDefault() + " " + (q.FirstOrDefault(t => t.Year == 1) == null));
        foreach (var g in q.GroupBy(t => t.Garden).OrderBy(g => g.Key)) Printed.Say(g.Key + ": " + string.Join(",", g.Select(t => t.Name)));
        foreach (var x in q.GroupBy(t => t.Garden, (k, v) => new { k, n = v.Count(), m = v.Max(t => t.Height) }).OrderBy(x => x.k)) Printed.Say(x);
        var gardens = new[] { ("Bogor", 1817), ("Cibodas", 1852) }.AsQueryable();
        Printed.Say(string.Join(" ", q.Join(gardens, t => t.Garden, g => g.Item1, (t, g) => t.Name + "@" + g.Item2).OrderBy(x => x)));
        Printed.Say(string.Join(",", q.SelectMany(t => t.Name.Substring(0, 2)).Distinct().OrderBy(c => c).Skip(1).Take(4)));
        Printed.Say(string.Join(",", q.Select((t, i) => i + t.Name).Reverse()) + " " + q.Aggregate("", (a, t) => a + t.Name[0]) + " " + q.ElementAt(2).Name);
        Printed.Say(string.Join(",", q.OrderBy(t => t.Garden).ThenByDescending(t => t.Name).Select(t => t.Name)));
        Printed.Say(q.All(t => t.Height > 1) + " " + q.Contains(s_trees[1]) + " " + string.Join(",", q.Select(t => t.Year).Union(new[] { 1, 2 }).Except(new[] { 1990 })) + " " + q.MaxBy(t => t.Year).Name + " " + string.Join("|", q.Chunk(3).Select(c => c.Length)) + " " + q.Cast<object>().OfType<Tree>().Count());
        var p = Expression.Parameter(typeof(Tree), "t");
        var by = Expression.Lambda<Func<Tree, double>>(Expression.Property(p, "Height"), p);
        Printed.Say(string.Join(",", q.OrderBy(by).Select(t => t.Name)) + " " + by);
        IQueryable u = s_trees.AsQueryable();
        foreach (Tree t in (IEnumerable)u) Printed.Put(t.Name + " ");
        Printed.Say(u.ElementType.Name);
        Printed.Say(s_trees.Select(t => t.Year).AsQueryable().Where(y => y > 1950).Sum() + " " + q.Where(t => t.Name.StartsWith("M") || t.Name.Contains("li")).Count());
        try { q.First(t => t.Year == 5); } catch (InvalidOperationException e) { Printed.Say(e.Message); }
        Printed.Say(string.Join(",", q.Zip(gardens, (a, b) => a.Name + b.Item1)) + " " + q.DefaultIfEmpty().Count() + " " + q.TakeWhile(t => t.Height > 26).Count() + q.LongCount());
    }

    static MethodInfo Called(Expression<Func<string, object>> e)
    {
        var b = e.Body;
        while (b is UnaryExpression u) b = u.Operand;
        return ((MethodCallExpression)b).Method;
    }

    static void Same(MethodInfo a, MethodInfo b) => Printed.Say((a == b) + " " + a.Equals(b) + " " + (b != null && a.GetHashCode() == b.GetHashCode()) + " " + a);

    static void Methods()
    {
        var s = typeof(string);
        Same(Called(x => x.StartsWith("a")), s.GetRuntimeMethod("StartsWith", [typeof(string)]));
        Same(Called(x => x.StartsWith('a')), s.GetMethod("StartsWith", [typeof(char)]));
        Same(Called(x => x.ToUpper()), s.GetRuntimeMethod("ToUpper", Type.EmptyTypes));
        Same(Called(x => string.Concat(x, "b")), s.GetRuntimeMethod("Concat", [typeof(string), typeof(string)]));
        Same(Called(x => Math.Abs(5m)), typeof(Math).GetRuntimeMethod("Abs", [typeof(decimal)]));
        Same(Called(x => DateTime.Now.AddDays(1)), typeof(DateTime).GetRuntimeMethod("AddDays", [typeof(double)]));
        Same(Called(x => new List<int>().Contains(4)), typeof(List<int>).GetRuntimeMethod("Contains", [typeof(int)]));
        Same(Called(x => 5.ToString()), typeof(int).GetRuntimeMethod("ToString", Type.EmptyTypes));
        Same(Called(x => new[] { 1 }.Any()), typeof(Enumerable).GetMethods().Single(m => m.Name == "Any" && m.GetParameters().Length == 1).MakeGenericMethod(typeof(int)));
        Same(Called(x => new[] { 1 }.AsQueryable().Count()), typeof(Queryable).GetMethods().Single(m => m.Name == "Count" && m.GetParameters().Length == 1).MakeGenericMethod(typeof(int)));
        PropertyInfo Read<T, U>(Expression<Func<T, U>> e) => (PropertyInfo)((MemberExpression)e.Body).Member;
        Printed.Say((Read((string x) => x.Length) == s.GetProperty("Length")) + " " + (Read((List<int> x) => x.Count) == typeof(List<int>).GetProperty("Count")) + " " + (Read((IGrouping<int, string> x) => x.Key) == typeof(IGrouping<int, string>).GetProperty("Key")));
        Func<int, bool> even = n => n % 2 == 0;
        Printed.Say((even.Method == even.GetMethodInfo()) + " " + (((Func<string, bool>)string.IsNullOrEmpty).Method == s.GetMethod("IsNullOrEmpty")));
    }

    class Pair { public void Two<A, B>(A a, B b) { } public void Two<A, B>(B a, A b) { } public void Two(int a, int b) { } }

    static void Counted()
    {
        Type T0 = Type.MakeGenericMethodParameter(0), T1 = Type.MakeGenericMethodParameter(1);
        Printed.Say(typeof(Enum).GetMethod("TryParse", 1, [typeof(string), T0.MakeByRefType()]));
        Printed.Say(typeof(Enum).GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, [typeof(Type), typeof(string), typeof(object).MakeByRefType()]));
        Printed.Say(typeof(Enum).GetMethod("TryParse", 1, [typeof(string), typeof(bool), T0.MakeByRefType()]));
        Printed.Say(T0 + " " + T0.MakeByRefType() + " " + T1.IsGenericMethodParameter);
        Printed.Say(typeof(Array).GetMethod("IndexOf", 1, [T0.MakeArrayType(), T0]));
        Printed.Say(typeof(Enumerable).GetMethod("Count", 1, [typeof(IEnumerable<>).MakeGenericType(T0)]));
        Printed.Say(typeof(Pair).GetMethod("Two", 2, [T1, T0]) + " " + typeof(Pair).GetMethod("Two", 0, [typeof(int), typeof(int)]) + " " + (typeof(Pair).GetMethod("Two", 2, [T1.MakeByRefType(), typeof(int)]) == null));
    }

    class Entry(int n) { public int N = n; }
    abstract class Gen { protected abstract object NextValue(Entry e); public virtual object Next(Entry e) => NextValue(e); public abstract bool Temporary { get; } }
    abstract class Gen<T> : Gen { public new abstract T Next(Entry e); protected override object NextValue(Entry e) => Next(e); }
    abstract class Number<T> : Gen<T> { public override bool Temporary => true; }
    class Ints : Number<int> { int _c = -2147482647; public override int Next(Entry e) => Interlocked.Increment(ref _c); }
    class Shorts : Number<short> { int _c = -32767; public override short Next(Entry e) => (short)Interlocked.Increment(ref _c); }
    class Guids : Number<Guid> { int _n; public override Guid Next(Entry e) => new Guid(++_n, 2, 3, new byte[8]); }
    class Texts : Number<string> { int _n; public override string Next(Entry e) => "s" + ++_n; }
    class Two<T, U> { public virtual string Which(T a, U b) => "TU"; public virtual string Which(U a, T b) => "UT"; }
    class Swapped<X> : Two<X, string> { public override string Which(string a, X b) => "mine"; }

    static void Overrides()
    {
        Gen[] all = [new Ints(), new Shorts(), new Guids(), new Texts()];
        for (int round = 0; round < 3; round++) Printed.Say(string.Join(" ", all.Select(g => { object v = g.Next(new Entry(1)); return v + ":" + v.GetType().Name + g.Temporary; })));
        var t = typeof(Ints).GetTypeInfo();
        Printed.Say((t.GetDeclaredMethod("Next")?.ToString() ?? "-") + " " + (t.GetDeclaredField("_c")?.Name ?? "-") + " " + (t.GetDeclaredProperty("Temporary") == null) + " " + typeof(Number<int>).GetTypeInfo().GetDeclaredProperty("Temporary"));
        Two<int, string> two = new Swapped<int>();
        Printed.Say(two.Which(1, "a") + " " + two.Which("a", 1));
    }

    interface IName { string Name(); string Kind() => "default kind"; }
    class Named : IName { public string Name() => "named"; public int Kind() => 5; }
    class Renamed : Named, IName { public new string Name() => "renamed"; string IName.Kind() => "own kind"; }
    interface IBox<T> { T Get(); string Say() => "box of " + typeof(T).Name; }
    class IntBox : IBox<int> { public int Get() => 7; protected string Say() => "hidden"; }
    class LongBox : IntBox, IBox<long>, IBox<int> { public new long Get() => 9; int IBox<int>.Get() => 8; }
    class Loud { public new string ToString() => "new"; }

    static void Alike()
    {
        IName a = new Named(), b = new Renamed();
        Printed.Say(a.Name() + " " + a.Kind() + " " + b.Name() + " " + b.Kind() + " " + ((Named)b).Name());
        IBox<int> i = new IntBox(), j = new LongBox();
        Printed.Say(i.Get() + " " + i.Say() + " " + j.Get() + " " + ((IBox<long>)j).Get() + " " + ((IBox<long>)j).Say());
        object loud = new Loud();
        Printed.Say((loud.ToString() == typeof(Loud).FullName) + " " + new Loud().ToString() + " " + $"{loud}".Contains("Loud"));
    }

    class Key(string s) { public string S = s; }
    class ByText : IEqualityComparer<Key>, IEqualityComparer, IComparer<Key>, IComparer
    {
        public bool Equals(Key a, Key b) { Printed.Put("t"); return a?.S == b?.S; }
        public int GetHashCode(Key k) => k.S.Length;
        bool IEqualityComparer.Equals(object a, object b) { Printed.Put("o"); return Equals((Key)a, (Key)b); }
        int IEqualityComparer.GetHashCode(object k) => GetHashCode((Key)k);
        public int Compare(Key a, Key b) => string.CompareOrdinal(a.S, b.S);
        int IComparer.Compare(object a, object b) => Compare((Key)a, (Key)b);
    }
    class Loose : IEqualityComparer<object>, IEqualityComparer<int>
    {
        public new bool Equals(object a, object b) => object.Equals(a, b);
        public int GetHashCode(object o) => throw new InvalidCastException("the one for objects");
        public bool Equals(int a, int b) => a % 10 == b % 10;
        public int GetHashCode(int n) => n % 10;
    }

    static void Comparers()
    {
        var by = new ByText();
        var d = new Dictionary<Key, int>(by) { [new("a")] = 1, [new("bb")] = 2 };
        d[new("a")] = 3;
        Printed.Say(" " + d.Count + " " + d[new("a")] + " " + d.ContainsKey(new("cc")));
        var set = new HashSet<int>(new Loose()) { 1, 11, 2, 21 };
        Printed.Say(string.Join(",", set) + " " + set.Contains(31));
        var sorted = new SortedDictionary<Key, int>(by) { [new("z")] = 1, [new("b")] = 2 };
        Printed.Say(string.Join(",", sorted.Keys.Select(k => k.S)));
        var hash = new HashCode();
        hash.Add(12, (IEqualityComparer<int>)new Loose());
        var again = new HashCode();
        again.Add(2, (IEqualityComparer<int>)new Loose());
        Printed.Say((hash.ToHashCode() == again.ToHashCode()) + " " + new[] { new Key("q"), new Key("q") }.Distinct(by).Count());
    }

    static string Shown(Expression e) => e.NodeType + " " + e.Type.Name;
    static int Apply(Expression<Func<int, int>> f, int n) => f.Compile()(n);

    static void Quotes()
    {
        var x = Expression.Parameter(typeof(int), "x");
        var add = Expression.Lambda<Func<int, int>>(Expression.Add(x, Expression.Constant(2)), x);
        var call = Expression.Call(typeof(QueryChecks).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static), add, Expression.Constant(40));
        Printed.Say(Shown(call.Arguments[0]) + " " + Expression.Lambda<Func<int>>(call).Compile()());
        var array = Expression.NewArrayInit(typeof(Expression<Func<int, int>>), add);
        Printed.Say(Shown(array.Expressions[0]) + " " + Expression.Lambda<Func<Expression<Func<int, int>>[]>>(array).Compile()()[0]);
        // A quoted lambda that uses a variable of the one around it.
        var y = Expression.Parameter(typeof(int), "y");
        var inner = Expression.Lambda<Func<int, int>>(Expression.Multiply(x, y), x);
        var outer = Expression.Lambda<Func<int, int>>(Expression.Call(typeof(QueryChecks).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static), Expression.Quote(inner), Expression.Constant(6)), y);
        Printed.Say(outer.Compile()(7) + " " + outer.Compile()(2));
        var given = Expression.Lambda<Func<int, Expression<Func<int, int>>>>(inner, y);
        var made = Expression.Lambda<Func<int, Expression<Func<int, int>>>>(Expression.Quote(inner), y).Compile()(3);
        Printed.Say(made.Body.NodeType + " " + ((BinaryExpression)made.Body).Right.NodeType + " " + ((MemberExpression)((BinaryExpression)made.Body).Right).Member.Name + " " + made.Compile()(5) + " " + given.Body.NodeType);
        try { Expression.Call(typeof(QueryChecks).GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static), Expression.Constant("a"), Expression.Constant(1)); }
        catch (ArgumentException e) { Printed.Say(e.Message.Split('\'')[0] + e.ParamName); }
    }

    class Marked(Expression inside) : Expression
    {
        public Expression Inside = inside;
        public override ExpressionType NodeType => ExpressionType.Extension;
        public override Type Type => Inside.Type;
        public override bool CanReduce => true;
        public override Expression Reduce() => Inside;
        protected override Expression VisitChildren(ExpressionVisitor visitor)
        {
            var other = visitor.Visit(Inside);
            return other == Inside ? this : new Marked(other);
        }
        public override string ToString() => "[" + Inside + "]";
    }
    class Swap(Expression from, Expression to) : ExpressionVisitor { public override Expression Visit(Expression e) => e == from ? to : base.Visit(e); }
    class Holder { public int Set; public readonly int Fixed = 1; public int Get => 2; public int Both { get; set; } }

    static void Nodes()
    {
        var x = Expression.Parameter(typeof(int), "x");
        var tree = new Marked(Expression.Add(x, Expression.Constant(1)));
        var swapped = new Swap(x, Expression.Constant(9)).Visit(tree);
        Printed.Say(tree + " " + swapped + " " + swapped.GetType().Name + " " + Expression.Lambda<Func<int>>(swapped).Compile()() + " " + ReferenceEquals(new Swap(tree, tree).Visit(tree), tree));
        var h = Expression.Parameter(typeof(Holder), "h");
        foreach (string name in (string[])["Set", "Fixed", "Get", "Both"])
            try
            {
                var assign = Expression.Assign(Expression.PropertyOrField(h, name), Expression.Constant(5));
                var run = Expression.Lambda<Func<Holder, int>>(assign, h).Compile();
                Printed.Say(name + " " + run(new Holder()) + " " + assign);
            }
            catch (ArgumentException e) { Printed.Say(name + " " + e.Message); }
    }

    static void Keys()
    {
        var d = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        Printed.Say(ReferenceEquals(d.Keys, d.Keys) + " " + d.Keys.Equals(d.Keys) + " " + (d.Values == d.Values) + " " + (d.Keys is ICollection<string>) + (d.Keys is IEnumerable<KeyValuePair<string, int>>) + (d.Values is ICollection<int>) + (d.Keys is IReadOnlyCollection<string>) + (d.Values is ICollection<string>));
        Printed.Say(string.Join(" ", d.Keys.GetType().GetInterfaces().Where(i => i.IsGenericType).Select(i => i.Name + "<" + i.GetGenericArguments()[0].Name + ">").OrderBy(n => n, StringComparer.Ordinal)));
        Printed.Say(typeof(KeyValuePair<string, object>).IsValueType + " " + typeof(KeyValuePair<,>).IsValueType + " " + typeof(KeyValuePair<string, object>).BaseType);
    }

    static string Shape(Type t) => t.Name + (t.IsAbstract ? " abstract" : "") + (t.IsSealed ? " sealed" : "") + (t.IsValueType ? " value" : "") + " : " + t.BaseType?.Name;

    static void Shapes()
    {
        foreach (Type t in (Type[])[typeof(Stream), typeof(MemoryStream), typeof(TimeSpan), typeof(DateTimeOffset), typeof(Guid), typeof(Math), typeof(StringComparer), typeof(Array), typeof(int[]), typeof(CancellationToken), typeof(Expression), typeof(TextWriter), typeof(Random), typeof(string), typeof(Nullable<>), typeof(Lazy<>), typeof(Lazy<int>), typeof(ArraySegment<byte>)])
            Printed.Say(Shape(t));
        foreach (Type t in (Type[])[typeof(OperationCanceledException), typeof(TaskCanceledException), typeof(System.Net.Sockets.SocketException), typeof(TargetParameterCountException), typeof(InvalidDataException), typeof(FileNotFoundException), typeof(AggregateException)])
        {
            var chain = new List<string>();
            for (Type b = t; b != typeof(object); b = b.BaseType) chain.Add(b.Name);
            Printed.Say(string.Join(" < ", chain));
        }
    }

    [Table("trees", Schema = "garden")]
    class Mapped { [Column("nm", Order = 2, TypeName = "varchar(9)")] public string Name { get; set; } [NotMapped] public int Skip { get; set; } [DatabaseGenerated(DatabaseGeneratedOption.Computed)] public int Made { get; } [ForeignKey("Name")] public int Other { get; private set; } }

    static void Members()
    {
        var t = typeof(Mapped);
        var table = t.GetCustomAttribute<TableAttribute>();
        var column = t.GetProperty("Name").GetCustomAttribute<ColumnAttribute>();
        Printed.Say(table.Schema + "." + table.Name + " " + column.Name + " " + column.Order + " " + column.TypeName + " " + t.GetProperty("Skip").IsDefined(typeof(NotMappedAttribute)) + " " + t.GetProperty("Made").GetCustomAttribute<DatabaseGeneratedAttribute>().DatabaseGeneratedOption + " " + t.GetProperty("Other").GetCustomAttribute<ForeignKeyAttribute>().Name);
        Printed.Say(t.GetProperty("Other").CanWrite + " " + (t.GetProperty("Other").GetSetMethod() == null) + " " + t.GetProperty("Other").GetSetMethod(true).IsPrivate + " " + t.GetProperty("Made").CanWrite + " " + (t.GetProperty("name") == null) + " " + t.GetProperty("name", BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance).Name + " " + (t.GetProperty("Name", BindingFlags.Static | BindingFlags.Public) == null));
        Printed.Say(string.Join(" ", typeof(ReadOnlySpan<char>).GetProperties().Select(p => p.Name + ":" + p.PropertyType).OrderBy(n => n, StringComparer.Ordinal)));
        Printed.Say(string.Join(" ", typeof(Memory<int>).GetProperties().Select(p => p.Name + ":" + p.PropertyType).OrderBy(n => n, StringComparer.Ordinal)));
        Printed.Say(typeof(MemoryExtensions).GetMethods().Count(m => m.Name == "Contains") + " " + typeof(MemoryExtensions).GetMethods().Where(m => m.Name == "AsSpan" && m.IsGenericMethod).Select(m => m.GetParameters().Length).Order().First());
    }

    class Plain { public int N = 5; public string S = "set"; public Plain() => Printed.Say("constructed"); }
    struct Point { public int X; public Point() => X = 9; }

    static void Values()
    {
        ValueTask<int> v = ValueTask.FromResult(5), w = new(Task.FromResult(6));
        Printed.Say(v.IsCompletedSuccessfully + " " + v.Result + " " + w.Result + " " + ValueTask.FromCanceled(new CancellationToken(true)).IsCanceled + " " + ValueTask.FromException<int>(new FormatException("x")).IsFaulted + " " + ValueTask.CompletedTask.IsCompleted);
        var p = (Plain)RuntimeHelpers.GetUninitializedObject(typeof(Plain));
        Printed.Say(p.N + " " + (p.S == null) + " " + ((Point)RuntimeHelpers.GetUninitializedObject(typeof(Point))).X + " " + RuntimeHelpers.GetUninitializedObject(typeof(int)) + " " + RuntimeHelpers.GetUninitializedObject(typeof(Point?)).GetType().Name);
        try { RuntimeHelpers.GetUninitializedObject(typeof(string)); } catch (ArgumentException e) { Printed.Say(e.GetType().Name); }
        try { RuntimeHelpers.GetUninitializedObject(typeof(Stream)); } catch (MemberAccessException e) { Printed.Say(e.GetType().Name); }
    }

    // `new Guid(span)` is C# standing in for the framework's: while it ran,
    // nothing held the variable its answer goes to.
    static unsafe Guid Read(byte[] from)
    {
        fixed (byte* p = from) return new Guid(new ReadOnlySpan<byte>(p + 4, sizeof(Guid)));
    }

    static void Collecting()
    {
        int wrong = 0;
        var all = new Thread[6];
        for (int k = 0; k < all.Length; k++)
            (all[k] = new Thread(() =>
            {
                var id = Guid.NewGuid();
                byte[] bytes = [1, 2, 3, 4, .. id.ToByteArray()];
                for (int n = 0; n < 1500; n++)
                {
                    try { if (Read(bytes) != id) Interlocked.Increment(ref wrong); }
                    catch (NullReferenceException) { Interlocked.Increment(ref wrong); }
                    var junk = new object[16];
                    junk[n % 16] = new byte[600];
                }
            })).Start();
        foreach (var t in all) t.Join();
        Printed.Say(wrong);
    }
}

}
