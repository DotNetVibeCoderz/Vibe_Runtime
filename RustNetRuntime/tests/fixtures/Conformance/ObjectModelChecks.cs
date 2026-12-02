using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Conformance;

// System.Collections.ObjectModel and the change interfaces, which a view model
// is made of (managed/RustBCL.ObjectModel), and collection expressions for a
// list. Expected values were produced by dotnet.
static partial class Program
{
    sealed class Person : INotifyPropertyChanged
    {
        string name = "";
        public event PropertyChangedEventHandler PropertyChanged;
        public string Name
        {
            get => name;
            set { name = value; Changed(); }
        }
        void Changed([CallerMemberName] string property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    sealed class People : KeyedCollection<int, string>
    {
        protected override int GetKeyForItem(string item) => item.Length;
    }

    enum FarApart : long { Far = 5_000_000_000 }

    abstract class NotedAttribute : Attribute { public string Note { get; set; } }

    sealed class EverythingAttribute : NotedAttribute
    {
        public readonly string Text;
        public EverythingAttribute(Type type, FarApart wide, object boxed, params object[] rest) =>
            Text = $"{type.Name}|{wide}|{boxed}:{boxed.GetType().Name}|{string.Join(",", rest)}:{rest.Length}";
        public Type Other { get; set; }
        public string[] Names { get; set; }
        public DayOfWeek Day { get; set; }
        public object Any { get; set; }
    }

    [Everything(typeof(Person), FarApart.Far, 2.5, "a", 1, 'c', null, DayOfWeek.Friday, Note = "inherited",
        Other = typeof(List<int>), Names = new[] { "x", "y" }, Day = DayOfWeek.Monday, Any = 7)]
    sealed class Decorated { }

    static string Args(Type t) => t.IsArray ? Args(t.GetElementType()) + "[]"
        : t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(Args)) + ">" : t.Name;

    static string NameOf<T>() => Args(typeof(T));
    static string Forwarded<T>() => NameOf<T>() + " " + NameOf<List<T>>() + " " + NameOf<T[]>();
    static async System.Threading.Tasks.Task<string> Later<T>()
    {
        await System.Threading.Tasks.Task.Yield();
        return Forwarded<T>();
    }

    static class Slot<T> { public static string Value; public static string Name() => Args(typeof(T)); }
    static void Put<T>(string v) => Slot<T>.Value = v;
    static T New<T>() where T : new() => new T();
    static bool Is<T>(object o) => o is T;
    static T Cast<T>(object o) => (T)o;

    static void ClosedArgumentChecks()
    {
        CheckStr("a type argument keeps its own arguments",
            $"{NameOf<List<Person>>()} {Forwarded<Dictionary<string, int[]>>()} {Later<List<Person>>().Result} {NameOf<int?>()} {Slot<List<int>>.Name()}",
            "List<Person> Dictionary<String,Int32[]> List<Dictionary<String,Int32[]>> Dictionary<String,Int32[]>[] "
            + "List<Person> List<List<Person>> List<Person>[] Nullable<Int32> List<Int32>");
        Put<List<int>>("ints");
        Put<List<string>>("strings");
        CheckStr("statics of a construction over a framework generic", Slot<List<int>>.Value + "|" + Slot<List<string>>.Value, "ints|strings");
        var made = New<List<int>>();
        made.Add(4);
        object boxed = made;
        var ints = new[] { 1, 2 };
        CheckStr("execution still sees one List<T>",
            $"{made.Count}|{Is<List<int>>(boxed)}|{Is<IEnumerable<int>>(boxed)}|{Is<int[]>(ints)}|{Is<string[]>(ints)}|{Cast<List<int>>(boxed)[0]}|{Cast<int[]>(ints)[1]}|{Is<IDictionary<string, int>>(boxed)}",
            "1|True|True|True|False|4|2|False");
        CheckStr("typeof over a framework generic",
            $"{boxed.GetType() == typeof(List<int>)}|{typeof(List<int>).IsInstanceOfType(boxed)}|{typeof(IEnumerable<int>).IsAssignableFrom(typeof(List<int>))}|{typeof(IEnumerable<string>).IsAssignableFrom(typeof(List<int>))}|{typeof(List<int>) == typeof(List<string>)}|{typeof(List<int>).GetGenericTypeDefinition() == typeof(List<>)}",
            "True|True|True|False|False|True");
        var byType = new Dictionary<Type, string> { [typeof(List<int>)] = "a", [typeof(int)] = "b" };
        CheckStr("a type as a key", $"{byType[typeof(List<int>)]}{byType[boxed.GetType()]}{byType.ContainsKey(typeof(string))}", "aaFalse");
    }

    static void ObjectModelChecks()
    {
        ClosedArgumentChecks();
        CoreChecks();
        CultureChecks();
        var mark = (EverythingAttribute)typeof(Decorated).GetCustomAttributes(false)[0];
        CheckStr("every kind of attribute argument",
            $"{mark.Text} {mark.Note} {mark.Other.Name} {string.Join("+", mark.Names)} {mark.Day} {mark.Any}",
            "Person|Far|2.5:Double|a,1,c,,Friday:5 inherited List`1 x+y Monday 7");

        var log = new List<string>();
        var items = new ObservableCollection<int>(new[] { 1, 2 });
        ((INotifyPropertyChanged)items).PropertyChanged += (_, e) => log.Add(e.PropertyName);
        items.CollectionChanged += (_, e) => log.Add(
            $"{e.Action}:{(e.NewItems == null ? "-" : e.NewItems[0])}@{e.NewStartingIndex}:{(e.OldItems == null ? "-" : e.OldItems[0])}@{e.OldStartingIndex}");
        items.Add(3);
        items.Insert(0, 0);
        items[1] = 10;
        items.Remove(2);
        items.Move(0, 2);
        CheckStr("ObservableCollection contents", string.Join(",", items) + "|" + items.Count + "|" + items.IndexOf(3) + "|" + items.Sum(), "10,3,0|3|1|13");
        items.Clear();
        CheckStr("ObservableCollection events", string.Join(" ", log),
            "Count Item[] Add:3@2:-@-1 Count Item[] Add:0@0:-@-1 Item[] Replace:10@1:1@1 Count Item[] Remove:-@-1:2@2 Item[] Move:0@2:0@0 Count Item[] Reset:-@-1:-@-1");

        var person = new Person();
        var seen = "";
        person.PropertyChanged += (s, e) => seen += e.PropertyName + "=" + ((Person)s).Name + ";";
        person.Name = "Sri";
        person.Name = "Budi";
        CheckStr("INotifyPropertyChanged", seen, "Name=Sri;Name=Budi;");

        var people = new People { "a", "bb" };
        people.Remove(1);
        CheckStr("KeyedCollection", $"{people.Contains(1)}|{people.Contains(2)}|{people.Count}", "False|True|1");
        CheckStr("Collection bounds", Throws(() => new Collection<int>().Insert(1, 1)).Split(':')[0], "ArgumentOutOfRangeException");

        var source = new List<int> { 1, 2 };
        var view = new ReadOnlyCollection<int>(source);
        source.Add(3);
        CheckStr("ReadOnlyCollection is a view", $"{view.Count}|{view[2]}|{view.Contains(3)}|{string.Join(",", view)}", "3|3|True|1,2,3");
        List<int> listed = [1, 2, 3];
        List<string> spread = ["a", .. listed.Select(n => "n" + n), "z"];
        listed[1] += 5;
        CheckStr("a collection expression for a list", $"{string.Join(",", listed)}|{string.Join(",", spread)}|{listed.Count}", "1,7,3|a,n1,n2,n3,z|3");
        CheckStr("ReadOnlyCollection over an array", string.Join(",", new ReadOnlyCollection<string>(new[] { "x", "y" })), "x,y");
    }
}
