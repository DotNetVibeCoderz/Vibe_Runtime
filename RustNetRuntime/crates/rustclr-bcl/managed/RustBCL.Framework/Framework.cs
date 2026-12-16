// The framework types a UI toolkit reaches for beyond the basics: weak
// references, synchronization contexts, timers, wait handles, the remaining
// collections, buffers, component-model plumbing and the file-system info
// classes. Written over what RustBCL already supplies (Monitor, Thread,
// Dictionary, File, Directory).
//
// Two deliberate simplifications, stated in docs/limitations.md:
// * a WeakReference and a ConditionalWeakTable hold their targets strongly,
//   because the collector has no weak handles. A program sees every target
//   alive for as long as the reference is reachable.
// * a GCHandle pins only arrays of primitives and strings: AddrOfPinnedObject
//   is the pointer `fixed` would give, not a machine address.

using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System
{
    public class WeakReference
    {
        object _target;
        public WeakReference(object target) { _target = target; }
        public WeakReference(object target, bool trackResurrection) { _target = target; }
        public virtual bool IsAlive => _target != null;
        public virtual object Target { get => _target; set => _target = value; }
        public virtual bool TrackResurrection => false;
    }

    public sealed class WeakReference<T> where T : class
    {
        T _target;
        public WeakReference(T target) { _target = target; }
        public WeakReference(T target, bool trackResurrection) { _target = target; }
        public void SetTarget(T target) { _target = target; }
        public bool TryGetTarget([MaybeNullWhen(false)] out T target) { target = _target; return target != null; }
    }

    public interface IObserver<in T>
    {
        void OnNext(T value);
        void OnError(Exception error);
        void OnCompleted();
    }

    public interface IObservable<out T>
    {
        IDisposable Subscribe(IObserver<T> observer);
    }

    // Func`10..16 and Action`9..16 (Roslyn binds parameters with an 11-argument Func):
    // the runtime supplies the narrower ones natively.
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14);
    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, out TResult>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15);
    public delegate void Action<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, in T16>(T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10, T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16);

    public delegate TResult Func<in T1, in T2, in T3, in T4, in T5, in T6, in T7, in T8, in T9, in T10, in T11, in T12, in T13, in T14, in T15, in T16, out TResult>(
        T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5, T6 arg6, T7 arg7, T8 arg8, T9 arg9, T10 arg10,
        T11 arg11, T12 arg12, T13 arg13, T14 arg14, T15 arg15, T16 arg16);

    public class InvalidProgramException : SystemException
    {
        public InvalidProgramException() : base("Common Language Runtime detected an invalid program.") { }
        public InvalidProgramException(string message) : base(message) { }
        public InvalidProgramException(string message, Exception inner) : base(message, inner) { }
    }

    // Metadata readers (System.Reflection.Metadata, Roslyn) throw these two.
    public class BadImageFormatException : SystemException
    {
        public BadImageFormatException() : base("Format of the executable (.exe) or library (.dll) is invalid.") { }
        public BadImageFormatException(string message) : base(message) { }
        public BadImageFormatException(string message, Exception inner) : base(message, inner) { }
        public BadImageFormatException(string message, string fileName) : base(message) { FileName = fileName; }
        public BadImageFormatException(string message, string fileName, Exception inner) : base(message, inner) { FileName = fileName; }
        public string FileName { get; }
    }

    public sealed class InsufficientExecutionStackException : SystemException
    {
        public InsufficientExecutionStackException() : base("Insufficient stack to continue executing the program safely.") { }
        public InsufficientExecutionStackException(string message) : base(message) { }
        public InsufficientExecutionStackException(string message, Exception inner) : base(message, inner) { }
    }

    public class RankException : SystemException
    {
        public RankException() : base("Attempted to operate on an array with the incorrect number of dimensions.") { }
        public RankException(string message) : base(message) { }
        public RankException(string message, Exception inner) : base(message, inner) { }
    }

    public class ArrayTypeMismatchException : SystemException
    {
        public ArrayTypeMismatchException() : base("Attempted to access an element as a type incompatible with the array.") { }
        public ArrayTypeMismatchException(string message) : base(message) { }
        public ArrayTypeMismatchException(string message, Exception inner) : base(message, inner) { }
    }

    public class PlatformNotSupportedException : NotSupportedException
    {
        public PlatformNotSupportedException() : base("Operation is not supported on this platform.") { }
        public PlatformNotSupportedException(string message) : base(message) { }
        public PlatformNotSupportedException(string message, Exception inner) : base(message, inner) { }
    }

    public sealed class AppDomain
    {
        static readonly AppDomain s_current = new AppDomain();
        public static AppDomain CurrentDomain => s_current;
        public string FriendlyName => "Buitenzorg";
        public string BaseDirectory => AppContext.BaseDirectory;
        public System.Reflection.Assembly[] GetAssemblies()
        {
            var list = new List<System.Reflection.Assembly>();
            var entry = System.Reflection.Assembly.GetEntryAssembly();
            if (entry != null) list.Add(entry);
            return list.ToArray();
        }
#pragma warning disable CS0067
        public event UnhandledExceptionEventHandler UnhandledException;
        public event EventHandler ProcessExit;
#pragma warning restore CS0067
    }

    public class UnhandledExceptionEventArgs : EventArgs
    {
        public UnhandledExceptionEventArgs(object exception, bool isTerminating) { ExceptionObject = exception; IsTerminating = isTerminating; }
        public object ExceptionObject { get; }
        public bool IsTerminating { get; }
    }

    public delegate void UnhandledExceptionEventHandler(object sender, UnhandledExceptionEventArgs e);

    public class UriParser
    {
        static readonly List<string> s_registered = new List<string>();

        public static bool IsKnownScheme(string schemeName)
        {
            if (schemeName == null) throw new ArgumentNullException(nameof(schemeName));
            string s = schemeName.ToLowerInvariant();
            switch (s)
            {
                case "http": case "https": case "file": case "ftp": case "mailto": case "net.tcp":
                case "net.pipe": case "ws": case "wss": case "gopher": case "news": case "nntp": case "ldap":
                case "telnet": case "uuid":
                    return true;
            }
            lock (s_registered) return s_registered.Contains(s);
        }

        public static void Register(UriParser uriParser, string schemeName, int defaultPort)
        {
            if (schemeName == null) throw new ArgumentNullException(nameof(schemeName));
            lock (s_registered)
            {
                string s = schemeName.ToLowerInvariant();
                if (!s_registered.Contains(s)) s_registered.Add(s);
            }
        }
    }

    public enum GenericUriParserOptions
    {
        Default = 0, GenericAuthority = 1, AllowEmptyAuthority = 2, NoUserInfo = 4, NoPort = 8,
        NoQuery = 16, NoFragment = 32, DontConvertPathBackslashes = 64, DontCompressPath = 128,
        DontUnescapePathDotsAndSlashes = 256, Idn = 512, IriParsing = 1024,
    }

    public class GenericUriParser : UriParser
    {
        public GenericUriParser(GenericUriParserOptions options) { }
    }

    public class UriBuilder
    {
        public UriBuilder() { }
        public UriBuilder(string uri) : this(new Uri(uri)) { }

        public UriBuilder(Uri uri)
        {
            Scheme = uri.Scheme;
            Host = uri.Host;
            Port = uri.IsDefaultPort ? -1 : uri.Port;
            Path = uri.AbsolutePath;
            Query = uri.Query;
            Fragment = uri.Fragment;
        }

        public UriBuilder(string scheme, string host) { Scheme = scheme; Host = host; }
        public UriBuilder(string scheme, string host, int port) { Scheme = scheme; Host = host; Port = port; }
        public UriBuilder(string scheme, string host, int port, string path) { Scheme = scheme; Host = host; Port = port; Path = path; }

        public string Scheme { get; set; } = "http";
        public string Host { get; set; } = "localhost";
        public int Port { get; set; } = -1;
        public string Path { get; set; } = "/";
        public string Query { get; set; } = "";
        public string Fragment { get; set; } = "";
        public string UserName { get; set; } = "";
        public string Password { get; set; } = "";

        public Uri Uri => new Uri(ToString());

        public override string ToString()
        {
            string path = Path ?? "";
            if (path.Length > 0 && path[0] != '/') path = "/" + path;
            string s = Scheme + "://" + Host + (Port >= 0 ? ":" + Port : "") + path;
            if (!string.IsNullOrEmpty(Query)) s += Query[0] == '?' ? Query : "?" + Query;
            if (!string.IsNullOrEmpty(Fragment)) s += Fragment[0] == '#' ? Fragment : "#" + Fragment;
            return s;
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public sealed class ConditionalWeakTable<TKey, TValue> : IEnumerable<KeyValuePair<TKey, TValue>>
        where TKey : class
        where TValue : class
    {
        readonly Dictionary<object, TValue> _map = new Dictionary<object, TValue>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

        public delegate TValue CreateValueCallback(TKey key);

        public void Add(TKey key, TValue value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_map)
            {
                if (_map.ContainsKey(key)) throw new ArgumentException("An entry with the same key already exists.");
                _map[key] = value;
            }
        }

        public void AddOrUpdate(TKey key, TValue value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_map) _map[key] = value;
        }

        public bool TryAdd(TKey key, TValue value)
        {
            lock (_map)
            {
                if (_map.ContainsKey(key)) return false;
                _map[key] = value;
                return true;
            }
        }

        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_map) return _map.TryGetValue(key, out value);
        }

        public bool Remove(TKey key)
        {
            lock (_map) return _map.Remove(key);
        }

        public void Clear()
        {
            lock (_map) _map.Clear();
        }

        public TValue GetValue(TKey key, CreateValueCallback createValueCallback)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            lock (_map)
            {
                if (_map.TryGetValue(key, out TValue v)) return v;
            }
            TValue made = createValueCallback(key);
            lock (_map)
            {
                if (_map.TryGetValue(key, out TValue v)) return v;
                _map[key] = made;
                return made;
            }
        }

        public TValue GetOrAdd(TKey key, TValue value)
        {
            lock (_map)
            {
                if (_map.TryGetValue(key, out TValue v)) return v;
                _map[key] = value;
                return value;
            }
        }

        public TValue GetOrCreateValue(TKey key) => GetValue(key, k => (TValue)Activator.CreateInstance(typeof(TValue)));

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
        {
            List<KeyValuePair<TKey, TValue>> copy = new List<KeyValuePair<TKey, TValue>>();
            lock (_map)
            {
                foreach (var kv in _map) copy.Add(new KeyValuePair<TKey, TValue>((TKey)kv.Key, kv.Value));
            }
            return copy.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

namespace System.Collections.Generic
{
    public sealed class ReferenceEqualityComparer : IEqualityComparer<object>, IEqualityComparer
    {
        ReferenceEqualityComparer() { }
        public static ReferenceEqualityComparer Instance { get; } = new ReferenceEqualityComparer();
        public new bool Equals(object x, object y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }

    public sealed class LinkedListNode<T>
    {
        internal LinkedList<T> _list;
        internal LinkedListNode<T> _next;
        internal LinkedListNode<T> _prev;
        public LinkedListNode(T value) { Value = value; }
        public LinkedList<T> List => _list;
        public LinkedListNode<T> Next => _next;
        public LinkedListNode<T> Previous => _prev;
        public T Value { get; set; }
        public ref T ValueRef => throw new NotSupportedException();
    }

    public class LinkedList<T> : ICollection<T>, IReadOnlyCollection<T>, ICollection
    {
        LinkedListNode<T> _first;
        LinkedListNode<T> _last;
        int _count;

        public LinkedList() { }
        public LinkedList(IEnumerable<T> collection) { foreach (T t in collection) AddLast(t); }

        public int Count => _count;
        public LinkedListNode<T> First => _first;
        public LinkedListNode<T> Last => _last;
        bool ICollection<T>.IsReadOnly => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;

        void Link(LinkedListNode<T> node, LinkedListNode<T> prev, LinkedListNode<T> next)
        {
            if (node._list != null) throw new InvalidOperationException("The LinkedList node already belongs to a LinkedList.");
            node._list = this;
            node._prev = prev;
            node._next = next;
            if (prev != null) prev._next = node; else _first = node;
            if (next != null) next._prev = node; else _last = node;
            _count++;
        }

        public LinkedListNode<T> AddFirst(T value) { var n = new LinkedListNode<T>(value); Link(n, null, _first); return n; }
        public void AddFirst(LinkedListNode<T> node) => Link(node, null, _first);
        public LinkedListNode<T> AddLast(T value) { var n = new LinkedListNode<T>(value); Link(n, _last, null); return n; }
        public void AddLast(LinkedListNode<T> node) => Link(node, _last, null);
        public LinkedListNode<T> AddBefore(LinkedListNode<T> node, T value) { var n = new LinkedListNode<T>(value); Link(n, node._prev, node); return n; }
        public void AddBefore(LinkedListNode<T> node, LinkedListNode<T> newNode) => Link(newNode, node._prev, node);
        public LinkedListNode<T> AddAfter(LinkedListNode<T> node, T value) { var n = new LinkedListNode<T>(value); Link(n, node, node._next); return n; }
        public void AddAfter(LinkedListNode<T> node, LinkedListNode<T> newNode) => Link(newNode, node, node._next);
        void ICollection<T>.Add(T item) => AddLast(item);

        public void Remove(LinkedListNode<T> node)
        {
            if (node._list != this) throw new InvalidOperationException("The LinkedList node does not belong to current LinkedList.");
            if (node._prev != null) node._prev._next = node._next; else _first = node._next;
            if (node._next != null) node._next._prev = node._prev; else _last = node._prev;
            node._list = null;
            node._next = null;
            node._prev = null;
            _count--;
        }

        public bool Remove(T value)
        {
            LinkedListNode<T> n = Find(value);
            if (n == null) return false;
            Remove(n);
            return true;
        }

        public void RemoveFirst()
        {
            if (_first == null) throw new InvalidOperationException("The LinkedList is empty.");
            Remove(_first);
        }

        public void RemoveLast()
        {
            if (_last == null) throw new InvalidOperationException("The LinkedList is empty.");
            Remove(_last);
        }

        public void Clear()
        {
            LinkedListNode<T> n = _first;
            while (n != null)
            {
                LinkedListNode<T> next = n._next;
                n._list = null; n._next = null; n._prev = null;
                n = next;
            }
            _first = null; _last = null; _count = 0;
        }

        public LinkedListNode<T> Find(T value)
        {
            EqualityComparer<T> c = EqualityComparer<T>.Default;
            for (LinkedListNode<T> n = _first; n != null; n = n._next)
                if (c.Equals(n.Value, value)) return n;
            return null;
        }

        public LinkedListNode<T> FindLast(T value)
        {
            EqualityComparer<T> c = EqualityComparer<T>.Default;
            for (LinkedListNode<T> n = _last; n != null; n = n._prev)
                if (c.Equals(n.Value, value)) return n;
            return null;
        }

        public bool Contains(T value) => Find(value) != null;

        public void CopyTo(T[] array, int index)
        {
            for (LinkedListNode<T> n = _first; n != null; n = n._next) array[index++] = n.Value;
        }

        void ICollection.CopyTo(Array array, int index)
        {
            for (LinkedListNode<T> n = _first; n != null; n = n._next) array.SetValue(n.Value, index++);
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (LinkedListNode<T> n = _first; n != null; n = n._next) yield return n.Value;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class SortedList<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        readonly List<TKey> _keys = new List<TKey>();
        readonly List<TValue> _values = new List<TValue>();
        readonly IComparer<TKey> _comparer;

        public SortedList() : this((IComparer<TKey>)null) { }
        public SortedList(int capacity) : this((IComparer<TKey>)null) { }
        public SortedList(IComparer<TKey> comparer) { _comparer = comparer ?? Comparer<TKey>.Default; }
        public SortedList(int capacity, IComparer<TKey> comparer) : this(comparer) { }

        public SortedList(IDictionary<TKey, TValue> dictionary) : this((IComparer<TKey>)null)
        {
            foreach (var kv in dictionary) Add(kv.Key, kv.Value);
        }

        public int Count => _keys.Count;
        public int Capacity { get => _keys.Count; set { } }
        public IComparer<TKey> Comparer => _comparer;
        public IList<TKey> Keys => _keys.AsReadOnly();
        public IList<TValue> Values => _values.AsReadOnly();
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => _keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => _values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => _keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => _values;
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

        int Search(TKey key)
        {
            int lo = 0, hi = _keys.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int c = _comparer.Compare(_keys[mid], key);
                if (c == 0) return mid;
                if (c < 0) lo = mid + 1; else hi = mid - 1;
            }
            return ~lo;
        }

        public int IndexOfKey(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            int i = Search(key);
            return i >= 0 ? i : -1;
        }

        public int IndexOfValue(TValue value) => _values.IndexOf(value);

        public void Add(TKey key, TValue value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            int i = Search(key);
            if (i >= 0) throw new ArgumentException("An entry with the same key already exists.");
            _keys.Insert(~i, key);
            _values.Insert(~i, value);
        }

        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

        public TValue this[TKey key]
        {
            get
            {
                int i = IndexOfKey(key);
                if (i < 0) throw new KeyNotFoundException("The given key was not present in the dictionary.");
                return _values[i];
            }
            set
            {
                if (key == null) throw new ArgumentNullException(nameof(key));
                int i = Search(key);
                if (i >= 0) _values[i] = value;
                else { _keys.Insert(~i, key); _values.Insert(~i, value); }
            }
        }

        public TKey GetKeyAtIndex(int index) => _keys[index];
        public TValue GetValueAtIndex(int index) => _values[index];
        public void SetValueAtIndex(int index, TValue value) => _values[index] = value;
        public bool ContainsKey(TKey key) => IndexOfKey(key) >= 0;
        public bool ContainsValue(TValue value) => _values.IndexOf(value) >= 0;

        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            int i = IndexOfKey(key);
            if (i >= 0) { value = _values[i]; return true; }
            value = default;
            return false;
        }

        public bool Remove(TKey key)
        {
            int i = IndexOfKey(key);
            if (i < 0) return false;
            RemoveAt(i);
            return true;
        }

        public void RemoveAt(int index)
        {
            _keys.RemoveAt(index);
            _values.RemoveAt(index);
        }

        public void Clear() { _keys.Clear(); _values.Clear(); }
        public void TrimExcess() { }

        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
            TryGetValue(item.Key, out TValue v) && EqualityComparer<TValue>.Default.Equals(v, item.Value);

        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)this).Contains(item) && Remove(item.Key);

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            for (int i = 0; i < _keys.Count; i++) array[index + i] = new KeyValuePair<TKey, TValue>(_keys[i], _values[i]);
        }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
        {
            for (int i = 0; i < _keys.Count; i++) yield return new KeyValuePair<TKey, TValue>(_keys[i], _values[i]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

namespace System.Collections
{
    public class Hashtable : IDictionary
    {
        readonly Dictionary<object, object> _map = new Dictionary<object, object>();

        public Hashtable() { }
        public Hashtable(int capacity) { }
        public Hashtable(IDictionary d) { foreach (DictionaryEntry e in d) _map[e.Key] = e.Value; }

        public object this[object key]
        {
            get { if (key == null) throw new ArgumentNullException(nameof(key)); return _map.TryGetValue(key, out object v) ? v : null; }
            set { if (key == null) throw new ArgumentNullException(nameof(key)); _map[key] = value; }
        }

        public int Count => _map.Count;
        public bool IsFixedSize => false;
        public bool IsReadOnly => false;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public ICollection Keys => new List<object>(_map.Keys);
        public ICollection Values => new List<object>(_map.Values);

        public void Add(object key, object value)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (_map.ContainsKey(key)) throw new ArgumentException("Item has already been added.");
            _map[key] = value;
        }

        public void Clear() => _map.Clear();
        public bool Contains(object key) => key != null && _map.ContainsKey(key);
        public bool ContainsKey(object key) => Contains(key);
        public bool ContainsValue(object value) { foreach (var v in _map.Values) if (Equals(v, value)) return true; return false; }
        public void Remove(object key) { if (key != null) _map.Remove(key); }

        public void CopyTo(Array array, int index)
        {
            foreach (var kv in _map) array.SetValue(new DictionaryEntry(kv.Key, kv.Value), index++);
        }

        public IDictionaryEnumerator GetEnumerator() => new Enumerator(new List<KeyValuePair<object, object>>(_map));
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        sealed class Enumerator : IDictionaryEnumerator
        {
            readonly List<KeyValuePair<object, object>> _items;
            int _i = -1;
            public Enumerator(List<KeyValuePair<object, object>> items) { _items = items; }
            public bool MoveNext() => ++_i < _items.Count;
            public void Reset() => _i = -1;
            public DictionaryEntry Entry => new DictionaryEntry(_items[_i].Key, _items[_i].Value);
            public object Key => _items[_i].Key;
            public object Value => _items[_i].Value;
            public object Current => Entry;
        }
    }
}

namespace System.Buffers
{
    public abstract class ArrayPool<T>
    {
        static readonly ArrayPool<T> s_shared = new PlainPool();
        public static ArrayPool<T> Shared => s_shared;
        public static ArrayPool<T> Create() => new PlainPool();
        public static ArrayPool<T> Create(int maxArrayLength, int maxArraysPerBucket) => new PlainPool();
        public abstract T[] Rent(int minimumLength);
        public abstract void Return(T[] array, bool clearArray = false);

        // Renting allocates: the collector reclaims a returned array like any
        // other, so a pool would only keep memory alive for nothing.
        sealed class PlainPool : ArrayPool<T>
        {
            public override T[] Rent(int minimumLength) => minimumLength == 0 ? Array.Empty<T>() : new T[minimumLength];
            public override void Return(T[] array, bool clearArray = false)
            {
                if (array == null) throw new ArgumentNullException(nameof(array));
                if (clearArray) Array.Clear(array, 0, array.Length);
            }
        }
    }

    public interface IMemoryOwner<T> : IDisposable
    {
        Memory<T> Memory { get; }
    }

    public abstract class MemoryPool<T> : IDisposable
    {
        static readonly MemoryPool<T> s_shared = new ArrayMemoryPool();
        public static MemoryPool<T> Shared => s_shared;
        public virtual int MaxBufferSize => int.MaxValue;
        public abstract IMemoryOwner<T> Rent(int minBufferSize = -1);
        public void Dispose() { Dispose(true); }
        protected abstract void Dispose(bool disposing);

        sealed class ArrayMemoryPool : MemoryPool<T>
        {
            public override IMemoryOwner<T> Rent(int minBufferSize = -1) => new Owner(new T[minBufferSize < 0 ? 4096 : minBufferSize]);
            protected override void Dispose(bool disposing) { }
        }

        sealed class Owner : IMemoryOwner<T>
        {
            T[] _array;
            public Owner(T[] array) { _array = array; }
            public Memory<T> Memory => new Memory<T>(_array);
            public void Dispose() { _array = null; }
        }
    }

    public abstract class MemoryManager<T> : IMemoryOwner<T>
    {
        public virtual Memory<T> Memory => new Memory<T>(GetSpan().ToArray());
        public abstract Span<T> GetSpan();
        public abstract MemoryHandle Pin(int elementIndex = 0);
        public abstract void Unpin();
        void IDisposable.Dispose() { Dispose(true); }
        protected abstract void Dispose(bool disposing);
    }

    public unsafe struct MemoryHandle : IDisposable
    {
        void* _pointer;
        public MemoryHandle(void* pointer) { _pointer = pointer; }
        public void* Pointer => _pointer;
        public void Dispose() { _pointer = null; }
    }
}

namespace System.Buffers.Binary
{
    public static class BinaryPrimitives
    {
        public static short ReadInt16BigEndian(ReadOnlySpan<byte> s) => (short)((s[0] << 8) | s[1]);
        public static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> s) => (ushort)((s[0] << 8) | s[1]);
        public static int ReadInt32BigEndian(ReadOnlySpan<byte> s) => (s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3];
        public static uint ReadUInt32BigEndian(ReadOnlySpan<byte> s) => (uint)ReadInt32BigEndian(s);
        public static long ReadInt64BigEndian(ReadOnlySpan<byte> s) => ((long)ReadUInt32BigEndian(s) << 32) | ReadUInt32BigEndian(s.Slice(4));
        public static ulong ReadUInt64BigEndian(ReadOnlySpan<byte> s) => (ulong)ReadInt64BigEndian(s);
        public static short ReadInt16LittleEndian(ReadOnlySpan<byte> s) => (short)(s[0] | (s[1] << 8));
        public static ushort ReadUInt16LittleEndian(ReadOnlySpan<byte> s) => (ushort)(s[0] | (s[1] << 8));
        public static int ReadInt32LittleEndian(ReadOnlySpan<byte> s) => s[0] | (s[1] << 8) | (s[2] << 16) | (s[3] << 24);
        public static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> s) => (uint)ReadInt32LittleEndian(s);
        public static long ReadInt64LittleEndian(ReadOnlySpan<byte> s) => ReadUInt32LittleEndian(s) | ((long)ReadUInt32LittleEndian(s.Slice(4)) << 32);
        public static ulong ReadUInt64LittleEndian(ReadOnlySpan<byte> s) => (ulong)ReadInt64LittleEndian(s);

        public static void WriteInt16BigEndian(Span<byte> d, short v) { d[0] = (byte)(v >> 8); d[1] = (byte)v; }
        public static void WriteUInt16BigEndian(Span<byte> d, ushort v) { d[0] = (byte)(v >> 8); d[1] = (byte)v; }
        public static void WriteInt32BigEndian(Span<byte> d, int v) { d[0] = (byte)(v >> 24); d[1] = (byte)(v >> 16); d[2] = (byte)(v >> 8); d[3] = (byte)v; }
        public static void WriteUInt32BigEndian(Span<byte> d, uint v) => WriteInt32BigEndian(d, (int)v);
        public static void WriteInt16LittleEndian(Span<byte> d, short v) { d[0] = (byte)v; d[1] = (byte)(v >> 8); }
        public static void WriteUInt16LittleEndian(Span<byte> d, ushort v) { d[0] = (byte)v; d[1] = (byte)(v >> 8); }
        public static void WriteInt32LittleEndian(Span<byte> d, int v) { d[0] = (byte)v; d[1] = (byte)(v >> 8); d[2] = (byte)(v >> 16); d[3] = (byte)(v >> 24); }
        public static void WriteUInt32LittleEndian(Span<byte> d, uint v) => WriteInt32LittleEndian(d, (int)v);

        public static short ReverseEndianness(short v) => (short)ReverseEndianness((ushort)v);
        public static ushort ReverseEndianness(ushort v) => (ushort)((v >> 8) | (v << 8));
        public static int ReverseEndianness(int v) => (int)ReverseEndianness((uint)v);
        public static uint ReverseEndianness(uint v) => (v >> 24) | ((v >> 8) & 0xFF00) | ((v << 8) & 0xFF0000) | (v << 24);
        public static ulong ReverseEndianness(ulong v) => ((ulong)ReverseEndianness((uint)v) << 32) | ReverseEndianness((uint)(v >> 32));
    }
}

namespace System.Threading
{
    public delegate void SendOrPostCallback(object state);
    public delegate void ContextCallback(object state);
    public delegate void TimerCallback(object state);

    public class SynchronizationContext
    {
        [ThreadStatic] static SynchronizationContext t_current;

        public static SynchronizationContext Current => t_current;
        public static void SetSynchronizationContext(SynchronizationContext syncContext) { t_current = syncContext; }

        bool _waitNotification;
        protected void SetWaitNotificationRequired() { _waitNotification = true; }
        public bool IsWaitNotificationRequired() => _waitNotification;

        public virtual void Send(SendOrPostCallback d, object state) => d(state);

        public virtual void Post(SendOrPostCallback d, object state)
        {
            ThreadPool.QueueUserWorkItem(s => d(s), state);
        }

        public virtual void OperationStarted() { }
        public virtual void OperationCompleted() { }
        public virtual SynchronizationContext CreateCopy() => new SynchronizationContext();

        public virtual int Wait(IntPtr[] waitHandles, bool waitAll, int millisecondsTimeout) => 0;
    }

    public sealed class ExecutionContext : IDisposable
    {
        static readonly ExecutionContext s_default = new ExecutionContext();
        ExecutionContext() { }
        public static ExecutionContext Capture() => s_default;
        public static void Run(ExecutionContext executionContext, ContextCallback callback, object state) => callback(state);
        public static bool IsFlowSuppressed() => false;
        public static AsyncFlowControl SuppressFlow() => default;
        public static void RestoreFlow() { }
        public ExecutionContext CreateCopy() => this;
        public void Dispose() { }
    }

    public struct AsyncFlowControl : IDisposable
    {
        public void Undo() { }
        public void Dispose() { }
    }

    public abstract class WaitHandle : IDisposable
    {
        public const int WaitTimeout = 258;
        public virtual bool WaitOne() => WaitOne(-1);
        public virtual bool WaitOne(TimeSpan timeout) => WaitOne((int)timeout.TotalMilliseconds);
        public abstract bool WaitOne(int millisecondsTimeout);
        public virtual bool WaitOne(int millisecondsTimeout, bool exitContext) => WaitOne(millisecondsTimeout);
        public virtual void Close() { Dispose(); }
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool explicitDisposing) { }

        public static int WaitAny(WaitHandle[] waitHandles, int millisecondsTimeout)
        {
            long end = Environment.TickCount64 + millisecondsTimeout;
            while (true)
            {
                for (int i = 0; i < waitHandles.Length; i++)
                    if (waitHandles[i].WaitOne(0)) return i;
                if (millisecondsTimeout >= 0 && Environment.TickCount64 >= end) return WaitTimeout;
                Thread.Sleep(1);
            }
        }

        public static int WaitAny(WaitHandle[] waitHandles) => WaitAny(waitHandles, -1);

        public static bool WaitAll(WaitHandle[] waitHandles, int millisecondsTimeout)
        {
            foreach (WaitHandle h in waitHandles)
                if (!h.WaitOne(millisecondsTimeout)) return false;
            return true;
        }
    }

    public enum EventResetMode { AutoReset, ManualReset }

    public class EventWaitHandle : WaitHandle
    {
        readonly object _gate = new object();
        readonly bool _auto;
        bool _set;

        public EventWaitHandle(bool initialState, EventResetMode mode) { _set = initialState; _auto = mode == EventResetMode.AutoReset; }
        public EventWaitHandle(bool initialState, EventResetMode mode, string name) : this(initialState, mode) { }

        public bool Set()
        {
            lock (_gate)
            {
                _set = true;
                if (_auto) Monitor.Pulse(_gate); else Monitor.PulseAll(_gate);
            }
            return true;
        }

        public bool Reset()
        {
            lock (_gate) _set = false;
            return true;
        }

        public override bool WaitOne(int millisecondsTimeout)
        {
            lock (_gate)
            {
                if (!_set)
                {
                    if (millisecondsTimeout == 0) return false;
                    long end = Environment.TickCount64 + millisecondsTimeout;
                    while (!_set)
                    {
                        if (millisecondsTimeout < 0) Monitor.Wait(_gate);
                        else
                        {
                            long left = end - Environment.TickCount64;
                            if (left <= 0) return false;
                            Monitor.Wait(_gate, (int)left);
                        }
                    }
                }
                if (_auto) _set = false;
                return true;
            }
        }
    }

    public sealed class AutoResetEvent : EventWaitHandle
    {
        public AutoResetEvent(bool initialState) : base(initialState, EventResetMode.AutoReset) { }
    }

    public sealed class ManualResetEvent : EventWaitHandle
    {
        public ManualResetEvent(bool initialState) : base(initialState, EventResetMode.ManualReset) { }
    }

    public sealed class Timer : IDisposable
    {
        readonly TimerCallback _callback;
        readonly object _state;
        readonly object _gate = new object();
        long _due;
        long _period;
        int _generation;
        bool _disposed;

        public Timer(TimerCallback callback) : this(callback, null, -1, -1) { }
        public Timer(TimerCallback callback, object state, int dueTime, int period) : this(callback, state, (long)dueTime, period) { }
        public Timer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
            : this(callback, state, (long)dueTime.TotalMilliseconds, (long)period.TotalMilliseconds) { }
        public Timer(TimerCallback callback, object state, uint dueTime, uint period) : this(callback, state, (long)dueTime, (long)period) { }

        public Timer(TimerCallback callback, object state, long dueTime, long period)
        {
            _callback = callback ?? throw new ArgumentNullException(nameof(callback));
            _state = state;
            Change(dueTime, period);
        }

        public bool Change(int dueTime, int period) => Change((long)dueTime, (long)period);
        public bool Change(TimeSpan dueTime, TimeSpan period) => Change((long)dueTime.TotalMilliseconds, (long)period.TotalMilliseconds);
        public bool Change(uint dueTime, uint period) => Change((long)dueTime, (long)period);

        public bool Change(long dueTime, long period)
        {
            int generation;
            lock (_gate)
            {
                if (_disposed) return false;
                _due = dueTime;
                _period = period;
                generation = ++_generation;
            }
            if (dueTime < 0) return true;
            Thread t = new Thread(() => Run(generation));
            t.IsBackground = true;
            t.Start();
            return true;
        }

        void Run(int generation)
        {
            long wait;
            lock (_gate) wait = _due;
            while (true)
            {
                if (wait > 0) Thread.Sleep((int)wait);
                long period;
                lock (_gate)
                {
                    if (_disposed || _generation != generation) return;
                    period = _period;
                }
                try { _callback(_state); }
                catch (Exception) { }
                if (period <= 0) return;
                wait = period;
            }
        }

        public void Dispose()
        {
            lock (_gate) { _disposed = true; _generation++; }
        }

        public bool Dispose(WaitHandle notifyObject)
        {
            Dispose();
            if (notifyObject is EventWaitHandle e) e.Set();
            return true;
        }
    }
}

namespace System.Runtime.InteropServices
{
    public enum GCHandleType { Weak = 0, WeakTrackResurrection = 1, Normal = 2, Pinned = 3 }

    public struct GCHandle : IEquatable<GCHandle>
    {
        static readonly Dictionary<long, object> s_table = new Dictionary<long, object>();
        static long s_next;
        readonly long _id;

        GCHandle(long id) { _id = id; }

        public static GCHandle Alloc(object value) => Alloc(value, GCHandleType.Normal);

        public static GCHandle Alloc(object value, GCHandleType type)
        {
            lock (s_table)
            {
                long id = ++s_next;
                s_table[id] = value;
                return new GCHandle(id);
            }
        }

        public bool IsAllocated { get { lock (s_table) return _id != 0 && s_table.ContainsKey(_id); } }

        public object Target
        {
            get
            {
                lock (s_table)
                {
                    if (_id == 0 || !s_table.TryGetValue(_id, out object o)) throw new InvalidOperationException("Handle is not initialized.");
                    return o;
                }
            }
            set
            {
                lock (s_table)
                {
                    if (_id == 0 || !s_table.ContainsKey(_id)) throw new InvalidOperationException("Handle is not initialized.");
                    s_table[_id] = value;
                }
            }
        }

        public void Free()
        {
            lock (s_table)
            {
                if (_id == 0 || !s_table.Remove(_id)) throw new InvalidOperationException("Handle is not initialized.");
            }
        }

        // An array or a string: the pointer `fixed` gives to its first
        // element, which RustCLR can turn back into the array from the number
        // (System.Reflection.Metadata reads metadata from a pinned byte[]).
        public unsafe IntPtr AddrOfPinnedObject()
        {
            switch (Target)
            {
                case null: return IntPtr.Zero;
                case byte[] b: if (b.Length == 0) return IntPtr.Zero; fixed (byte* p = b) return (IntPtr)p;
                case sbyte[] sb: if (sb.Length == 0) return IntPtr.Zero; fixed (sbyte* p = sb) return (IntPtr)p;
                case char[] c: if (c.Length == 0) return IntPtr.Zero; fixed (char* p = c) return (IntPtr)p;
                case short[] h: if (h.Length == 0) return IntPtr.Zero; fixed (short* p = h) return (IntPtr)p;
                case int[] n: if (n.Length == 0) return IntPtr.Zero; fixed (int* p = n) return (IntPtr)p;
                case long[] l: if (l.Length == 0) return IntPtr.Zero; fixed (long* p = l) return (IntPtr)p;
                case string s: fixed (char* p = s) return (IntPtr)p;
            }
            throw new NotSupportedException("Only arrays of primitives and strings can be pinned under RustCLR.");
        }

        public static IntPtr ToIntPtr(GCHandle value) => new IntPtr(value._id);
        public static GCHandle FromIntPtr(IntPtr value) => new GCHandle(value.ToInt64());
        public static explicit operator IntPtr(GCHandle value) => ToIntPtr(value);
        public static explicit operator GCHandle(IntPtr value) => FromIntPtr(value);
        public static bool operator ==(GCHandle a, GCHandle b) => a._id == b._id;
        public static bool operator !=(GCHandle a, GCHandle b) => a._id != b._id;
        public bool Equals(GCHandle other) => _id == other._id;
        public override bool Equals(object o) => o is GCHandle h && h._id == _id;
        public override int GetHashCode() => _id.GetHashCode();
    }

    public abstract class SafeHandle : System.Runtime.ConstrainedExecution.CriticalFinalizerObject, IDisposable
    {
        protected IntPtr handle;
        bool _closed;
        readonly bool _owns;

        protected SafeHandle(IntPtr invalidHandleValue, bool ownsHandle) { handle = invalidHandleValue; _owns = ownsHandle; }
        public abstract bool IsInvalid { get; }
        public bool IsClosed => _closed;
        public IntPtr DangerousGetHandle() => handle;
        protected void SetHandle(IntPtr value) { handle = value; }
        public void SetHandleAsInvalid() { _closed = true; }
        public void DangerousAddRef(ref bool success) { success = true; }
        public void DangerousRelease() { }
        public void Close() => Dispose();
        public void Dispose() { Dispose(true); }

        protected virtual void Dispose(bool disposing)
        {
            if (_closed) return;
            _closed = true;
            if (_owns && !IsInvalid) ReleaseHandle();
        }

        protected abstract bool ReleaseHandle();
    }

    public enum Architecture { X86, X64, Arm, Arm64, Wasm, S390x, LoongArch64, Armv6, Ppc64le, RiscV64 }

    public readonly struct OSPlatform : IEquatable<OSPlatform>
    {
        readonly string _name;
        OSPlatform(string name) { _name = name; }
        public static OSPlatform Windows { get; } = new OSPlatform("WINDOWS");
        public static OSPlatform Linux { get; } = new OSPlatform("LINUX");
        public static OSPlatform OSX { get; } = new OSPlatform("OSX");
        public static OSPlatform FreeBSD { get; } = new OSPlatform("FREEBSD");
        public static OSPlatform Create(string osPlatform) => new OSPlatform(osPlatform.ToUpperInvariant());
        public bool Equals(OSPlatform other) => string.Equals(_name, other._name);
        public override bool Equals(object obj) => obj is OSPlatform p && Equals(p);
        public override int GetHashCode() => _name == null ? 0 : _name.GetHashCode();
        public override string ToString() => _name ?? "";
        public static bool operator ==(OSPlatform a, OSPlatform b) => a.Equals(b);
        public static bool operator !=(OSPlatform a, OSPlatform b) => !a.Equals(b);
    }

    public static class RuntimeInformation
    {
        // The interpreter runs the same IL on every host: no platform is
        // "the" one, so none is reported, which steers platform-specific code
        // paths to their portable fallback.
        public static bool IsOSPlatform(OSPlatform osPlatform) => false;
        public static Architecture ProcessArchitecture => IntPtr.Size == 8 ? Architecture.X64 : Architecture.X86;
        public static Architecture OSArchitecture => ProcessArchitecture;
        public static string FrameworkDescription => "RustCLR";
        public static string OSDescription => "RustCLR";
        public static string RuntimeIdentifier => "rustclr";
    }

    public static class NativeLibrary
    {
        public static IntPtr Load(string libraryPath) => throw new DllNotFoundException("Unable to load native library '" + libraryPath + "' under RustCLR.");
        public static bool TryLoad(string libraryPath, out IntPtr handle) { handle = IntPtr.Zero; return false; }
        public static IntPtr GetExport(IntPtr handle, string name) => throw new EntryPointNotFoundException(name);
        public static bool TryGetExport(IntPtr handle, string name, out IntPtr address) { address = IntPtr.Zero; return false; }
        public static void Free(IntPtr handle) { }
    }
}

namespace System.Runtime.ConstrainedExecution
{
    public abstract class CriticalFinalizerObject
    {
        protected CriticalFinalizerObject() { }
        ~CriticalFinalizerObject() { }
    }
}

namespace System.Runtime.ExceptionServices
{
    public sealed class ExceptionDispatchInfo
    {
        readonly Exception _source;
        ExceptionDispatchInfo(Exception source) { _source = source; }
        public Exception SourceException => _source;
        public static ExceptionDispatchInfo Capture(Exception source) =>
            new ExceptionDispatchInfo(source ?? throw new ArgumentNullException(nameof(source)));
        [DoesNotReturn] public void Throw() => throw _source;
        [DoesNotReturn] public static void Throw(Exception source) => throw source;
    }
}

namespace System.Runtime.Serialization
{
    public class SerializationException : SystemException
    {
        public SerializationException() : base("Serialization error.") { }
        public SerializationException(string message) : base(message) { }
        public SerializationException(string message, Exception inner) : base(message, inner) { }
    }
}

namespace System.Security
{
    public class SecurityException : SystemException
    {
        public SecurityException() : base("Security error.") { }
        public SecurityException(string message) : base(message) { }
        public SecurityException(string message, Exception inner) : base(message, inner) { }
    }
}

namespace System.Windows.Input
{
    public interface ICommand
    {
        event EventHandler CanExecuteChanged;
        bool CanExecute(object parameter);
        void Execute(object parameter);
    }
}

namespace System.ComponentModel
{
    public class CancelEventArgs : EventArgs
    {
        public CancelEventArgs() { }
        public CancelEventArgs(bool cancel) { Cancel = cancel; }
        public bool Cancel { get; set; }
    }

    public delegate void CancelEventHandler(object sender, CancelEventArgs e);

    public interface ISupportInitialize
    {
        void BeginInit();
        void EndInit();
    }

    public class DataErrorsChangedEventArgs : EventArgs
    {
        public DataErrorsChangedEventArgs(string propertyName) { PropertyName = propertyName; }
        public virtual string PropertyName { get; }
    }

    public interface INotifyDataErrorInfo
    {
        bool HasErrors { get; }
        event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;
        IEnumerable GetErrors(string propertyName);
    }

    public class InvalidEnumArgumentException : ArgumentException
    {
        public InvalidEnumArgumentException() : base("Invalid enum argument.") { }
        public InvalidEnumArgumentException(string message) : base(message) { }
        public InvalidEnumArgumentException(string argumentName, int invalidValue, Type enumClass)
            : base("The value of argument '" + argumentName + "' (" + invalidValue + ") is invalid for Enum type '" + enumClass.Name + "'.") { }
    }

    public interface ITypeDescriptorContext : IServiceProvider
    {
        object Instance { get; }
    }

    public class TypeConverter
    {
        public bool CanConvertFrom(Type sourceType) => CanConvertFrom(null, sourceType);
        public virtual bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => false;
        public bool CanConvertTo(Type destinationType) => CanConvertTo(null, destinationType);
        public virtual bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string);
        public object ConvertFrom(object value) => ConvertFrom(null, System.Globalization.CultureInfo.CurrentCulture, value);

        public virtual object ConvertFrom(ITypeDescriptorContext context, System.Globalization.CultureInfo culture, object value) =>
            throw GetConvertFromException(value);

        public object ConvertFromString(string text) => ConvertFrom(text);
        public object ConvertFromInvariantString(string text) => ConvertFrom(null, System.Globalization.CultureInfo.InvariantCulture, text);
        public object ConvertTo(object value, Type destinationType) => ConvertTo(null, null, value, destinationType);

        public virtual object ConvertTo(ITypeDescriptorContext context, System.Globalization.CultureInfo culture, object value, Type destinationType)
        {
            if (destinationType == typeof(string)) return value == null ? "" : value.ToString();
            throw GetConvertToException(value, destinationType);
        }

        public string ConvertToString(object value) => (string)ConvertTo(value, typeof(string));
        public string ConvertToInvariantString(object value) => ConvertToString(value);

        protected Exception GetConvertFromException(object value) =>
            new NotSupportedException(GetType().Name + " cannot convert from " + (value == null ? "(null)" : value.GetType().FullName) + ".");

        protected Exception GetConvertToException(object value, Type destinationType) =>
            new NotSupportedException("'" + GetType().Name + "' is unable to convert '" + (value == null ? "(null)" : value.GetType().FullName) + "' to '" + destinationType.FullName + "'.");
    }

    public class TimeSpanConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string);

        public override object ConvertFrom(ITypeDescriptorContext context, System.Globalization.CultureInfo culture, object value)
        {
            if (value is string s) return TimeSpan.Parse(s.Trim(), culture);
            return base.ConvertFrom(context, culture, value);
        }
    }

    [AttributeUsage(AttributeTargets.All)]
    public sealed class TypeConverterAttribute : Attribute
    {
        public TypeConverterAttribute() { ConverterTypeName = ""; }
        public TypeConverterAttribute(Type type) { ConverterTypeName = type.AssemblyQualifiedName; ConverterType = type; }
        public TypeConverterAttribute(string typeName) { ConverterTypeName = typeName; }
        public string ConverterTypeName { get; }
        internal Type ConverterType { get; }
    }

    public static class TypeDescriptor
    {
        public static TypeConverter GetConverter(Type type)
        {
            if (type == typeof(TimeSpan)) return new TimeSpanConverter();
            foreach (object a in type.GetCustomAttributes(typeof(TypeConverterAttribute), true))
            {
                var t = (TypeConverterAttribute)a;
                Type ct = t.ConverterType ?? Type.GetType(t.ConverterTypeName);
                if (ct != null) return (TypeConverter)Activator.CreateInstance(ct);
            }
            return new TypeConverter();
        }

        public static TypeConverter GetConverter(object component) => GetConverter(component.GetType());
    }
}

// System.ComponentModel.DataAnnotations is RustBCL.Annotations: validation that
// runs, rather than stubs here that would answer "valid" for everything.

namespace System.Diagnostics
{
    public static class Trace
    {
        public static void WriteLine(string message) => Debug.WriteLine(message);
        public static void WriteLine(object value) => Debug.WriteLine(value == null ? "" : value.ToString());
        public static void WriteLine(string message, string category) => Debug.WriteLine(category + ": " + message);
        public static void Write(string message) => Debug.Write(message);
        public static void TraceError(string message) => Debug.WriteLine(message);
        public static void TraceWarning(string message) => Debug.WriteLine(message);
        public static void TraceInformation(string message) => Debug.WriteLine(message);
        public static void Assert(bool condition) => Debug.Assert(condition);
        public static void Assert(bool condition, string message) => Debug.Assert(condition, message);
    }

    public enum ActivityKind { Internal, Server, Client, Producer, Consumer }

    // Tracing is off: no listener can be attached, so StartActivity returns
    // null exactly as it does on .NET when nobody listens.
    public sealed class ActivitySource : IDisposable
    {
        public ActivitySource(string name) { Name = name; }
        public ActivitySource(string name, string version) { Name = name; Version = version; }
        public string Name { get; }
        public string Version { get; }
        public bool HasListeners() => false;
        public Activity StartActivity(string name = "", ActivityKind kind = ActivityKind.Internal) => null;
        public void Dispose() { }
    }

    public class Activity : IDisposable
    {
        public Activity(string operationName) { OperationName = operationName; }
        public string OperationName { get; }
        public Activity AddTag(string key, string value) => this;
        public Activity AddTag(string key, object value) => this;
        public Activity SetTag(string key, object value) => this;
        public static Activity Current { get; set; }
        public void Dispose() { }
    }
}

namespace System.Diagnostics.Metrics
{
    public class Meter : IDisposable
    {
        public Meter(string name) { Name = name; }
        public Meter(string name, string version) { Name = name; Version = version; }
        public string Name { get; }
        public string Version { get; }
        public Histogram<T> CreateHistogram<T>(string name, string unit = null, string description = null) where T : struct => new Histogram<T>(this, name);
        public Counter<T> CreateCounter<T>(string name, string unit = null, string description = null) where T : struct => new Counter<T>(this, name);
        public void Dispose() { }
    }

    public abstract class Instrument
    {
        protected Instrument(Meter meter, string name) { Meter = meter; Name = name; }
        public Meter Meter { get; }
        public string Name { get; }
        public bool Enabled => false;
    }

    public abstract class Instrument<T> : Instrument where T : struct
    {
        protected Instrument(Meter meter, string name) : base(meter, name) { }
    }

    public sealed class Histogram<T> : Instrument<T> where T : struct
    {
        internal Histogram(Meter meter, string name) : base(meter, name) { }
        public void Record(T value) { }
        public void Record(T value, KeyValuePair<string, object> tag) { }
        public void Record(T value, KeyValuePair<string, object> tag1, KeyValuePair<string, object> tag2) { }
        public void Record(T value, params KeyValuePair<string, object>[] tags) { }
    }

    public sealed class Counter<T> : Instrument<T> where T : struct
    {
        internal Counter(Meter meter, string name) : base(meter, name) { }
        public void Add(T delta) { }
        public void Add(T delta, KeyValuePair<string, object> tag) { }
        public void Add(T delta, params KeyValuePair<string, object>[] tags) { }
    }
}

namespace System.Threading.Tasks
{
    public static class TaskExtensions
    {
        public static Task Unwrap(this Task<Task> task) => task.ContinueWith(t => t.Result).Result;
        public static Task<TResult> Unwrap<TResult>(this Task<Task<TResult>> task) => task.Result;
    }
}

namespace System.IO
{
    public class InvalidDataException : SystemException
    {
        public InvalidDataException() : base("Found invalid data while decoding.") { }
        public InvalidDataException(string message) : base(message) { }
        public InvalidDataException(string message, Exception inner) : base(message, inner) { }
    }

    public abstract class FileSystemInfo
    {
        protected string FullPath;
        protected string OriginalPath;

        protected FileSystemInfo() { }
        public virtual string FullName => FullPath;
        public virtual string Name => Path.GetFileName(FullPath.TrimEnd('/', '\\'));
        public string Extension => Path.GetExtension(FullPath);
        public abstract bool Exists { get; }
        public abstract void Delete();
        public DateTime CreationTime => LastWriteTime;
        public DateTime CreationTimeUtc => LastWriteTimeUtc;
        public DateTime LastWriteTime => File.Exists(FullPath) ? File.GetLastWriteTime(FullPath) : DateTime.MinValue;
        public DateTime LastWriteTimeUtc => LastWriteTime.ToUniversalTime();
        public DateTime LastAccessTime => LastWriteTime;
        public DateTime LastAccessTimeUtc => LastWriteTimeUtc;
        public FileAttributes Attributes => this is DirectoryInfo ? FileAttributes.Directory : FileAttributes.Normal;
        public void Refresh() { }
        public override string ToString() => OriginalPath ?? FullPath;
    }

    public sealed class FileInfo : FileSystemInfo
    {
        public FileInfo(string fileName)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            OriginalPath = fileName;
            FullPath = Path.GetFullPath(fileName);
        }

        public override bool Exists => File.Exists(FullPath);
        public long Length => Exists ? File.ReadAllBytes(FullPath).LongLength : throw new FileNotFoundException("Could not find file '" + FullPath + "'.");
        public string DirectoryName => Path.GetDirectoryName(FullPath);
        public DirectoryInfo Directory => new DirectoryInfo(DirectoryName);
        public bool IsReadOnly { get => false; set { } }
        public override void Delete() { if (Exists) File.Delete(FullPath); }
        public FileStream Create() => File.Create(FullPath);
        public FileStream OpenRead() => File.OpenRead(FullPath);
        public FileStream OpenWrite() => File.OpenWrite(FullPath);
        public StreamReader OpenText() => new StreamReader(FullPath);
        public StreamWriter CreateText() => new StreamWriter(FullPath);
        public StreamWriter AppendText() => new StreamWriter(FullPath, true);
        public FileInfo CopyTo(string destFileName) { File.Copy(FullPath, destFileName); return new FileInfo(destFileName); }
        public FileInfo CopyTo(string destFileName, bool overwrite) { File.Copy(FullPath, destFileName, overwrite); return new FileInfo(destFileName); }

        public void MoveTo(string destFileName)
        {
            File.Move(FullPath, destFileName);
            OriginalPath = destFileName;
            FullPath = Path.GetFullPath(destFileName);
        }

        public void MoveTo(string destFileName, bool overwrite)
        {
            if (overwrite && File.Exists(destFileName)) File.Delete(destFileName);
            MoveTo(destFileName);
        }
    }

    public sealed class DirectoryInfo : FileSystemInfo
    {
        public DirectoryInfo(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            OriginalPath = path;
            FullPath = Path.GetFullPath(path);
        }

        public override bool Exists => Directory.Exists(FullPath);

        public DirectoryInfo Parent
        {
            get
            {
                string p = Path.GetDirectoryName(FullPath.TrimEnd('/', '\\'));
                return string.IsNullOrEmpty(p) ? null : new DirectoryInfo(p);
            }
        }

        public DirectoryInfo Root => new DirectoryInfo(Path.GetPathRoot(FullPath) ?? "/");
        public void Create() => Directory.CreateDirectory(FullPath);
        public DirectoryInfo CreateSubdirectory(string path)
        {
            string p = Path.Combine(FullPath, path);
            Directory.CreateDirectory(p);
            return new DirectoryInfo(p);
        }
        public override void Delete() => Directory.Delete(FullPath);
        public void Delete(bool recursive) => Directory.Delete(FullPath, recursive);

        public void MoveTo(string destDirName)
        {
            Directory.Move(FullPath, destDirName);
            OriginalPath = destDirName;
            FullPath = Path.GetFullPath(destDirName);
        }

        public FileInfo[] GetFiles() => GetFiles("*");
        public FileInfo[] GetFiles(string searchPattern)
        {
            var list = new List<FileInfo>();
            foreach (string f in Directory.GetFiles(FullPath, searchPattern)) list.Add(new FileInfo(f));
            return list.ToArray();
        }

        public DirectoryInfo[] GetDirectories() => GetDirectories("*");
        public DirectoryInfo[] GetDirectories(string searchPattern)
        {
            var list = new List<DirectoryInfo>();
            foreach (string d in Directory.GetDirectories(FullPath, searchPattern)) list.Add(new DirectoryInfo(d));
            return list.ToArray();
        }

        public IEnumerable<FileInfo> EnumerateFiles() => GetFiles();
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern) => GetFiles(searchPattern);
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern, SearchOption searchOption) => GetFiles(searchPattern);
        public IEnumerable<DirectoryInfo> EnumerateDirectories() => GetDirectories();
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern) => GetDirectories(searchPattern);
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern, SearchOption searchOption) => GetDirectories(searchPattern);
    }
}

namespace System.Globalization
{
    public static class CharUnicodeInfo
    {
        public static UnicodeCategory GetUnicodeCategory(char ch) => char.GetUnicodeCategory(ch);
        public static UnicodeCategory GetUnicodeCategory(int codePoint) =>
            codePoint < 0x10000 ? char.GetUnicodeCategory((char)codePoint) : UnicodeCategory.OtherLetter;
        public static UnicodeCategory GetUnicodeCategory(string s, int index) => char.GetUnicodeCategory(s, index);
        public static double GetNumericValue(char ch) => char.GetNumericValue(ch);
    }
}

namespace System.Reflection
{
    [Flags]
    public enum MemberTypes
    {
        Constructor = 1, Event = 2, Field = 4, Method = 8, Property = 16, TypeInfo = 32,
        Custom = 64, NestedType = 128, All = 191,
    }
}

namespace System.Threading
{
    public enum ApartmentState { STA = 0, MTA = 1, Unknown = 2 }
}
