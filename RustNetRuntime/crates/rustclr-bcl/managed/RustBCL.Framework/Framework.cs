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
//   is the pointer `fixed` would give.

using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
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

    public sealed class InvalidProgramException : SystemException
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

    public sealed class AppDomain : MarshalByRefObject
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
            foreach (var a in Loaded()) if (entry == null || a != entry) list.Add(a);
            return list.ToArray();
        }

        /// <summary>The program's own assemblies: not the framework's parts.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern System.Reflection.Assembly[] Loaded();

        /// <summary>Asked for an assembly nothing else has. An image out of memory
        /// is bound whole when it is loaded, so what it refers to is asked for
        /// then, not when a method first needs it.</summary>
        public event ResolveEventHandler AssemblyResolve;
        public event AssemblyLoadEventHandler AssemblyLoad;

        internal static System.Reflection.Assembly Ask(string name)
        {
            var asked = s_current.AssemblyResolve;
            if (asked == null) return null;
            var args = new ResolveEventArgs(name);
            foreach (ResolveEventHandler h in asked.GetInvocationList())
                if (h(s_current, args) is System.Reflection.Assembly found) return found;
            return null;
        }

        internal static void Told(System.Reflection.Assembly loaded) => s_current.AssemblyLoad?.Invoke(s_current, new AssemblyLoadEventArgs(loaded));
#pragma warning disable CS0067
        public event UnhandledExceptionEventHandler UnhandledException;
        public event EventHandler ProcessExit;
        public event EventHandler DomainUnload;
        public event ResolveEventHandler TypeResolve;
        public event ResolveEventHandler ResourceResolve;
        public event ResolveEventHandler ReflectionOnlyAssemblyResolve;
#pragma warning restore CS0067
    }

    public delegate System.Reflection.Assembly ResolveEventHandler(object sender, ResolveEventArgs args);
    public delegate void AssemblyLoadEventHandler(object sender, AssemblyLoadEventArgs args);

    public class ResolveEventArgs : EventArgs
    {
        public ResolveEventArgs(string name) : this(name, null) { }
        public ResolveEventArgs(string name, System.Reflection.Assembly requestingAssembly) { Name = name; RequestingAssembly = requestingAssembly; }
        public string Name { get; }
        public System.Reflection.Assembly RequestingAssembly { get; }
    }

    public class AssemblyLoadEventArgs : EventArgs
    {
        public AssemblyLoadEventArgs(System.Reflection.Assembly loadedAssembly) => LoadedAssembly = loadedAssembly;
        public System.Reflection.Assembly LoadedAssembly { get; }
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

namespace System.Runtime
{
    /// <summary>An object and what is to live as long as it does. Both are
    /// held until the handle is disposed of, like the target of a
    /// <see cref="WeakReference"/>.</summary>
    public struct DependentHandle : IDisposable
    {
        sealed class Pair
        {
            public object Target, Dependent;
        }

        Pair _pair;

        public DependentHandle(object target, object dependent) => _pair = new Pair { Target = target, Dependent = target == null ? null : dependent };

        public readonly bool IsAllocated => _pair != null;

        public object Target
        {
            readonly get => Held().Target;
            set
            {
                Pair pair = Held();
                if (value != null) throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
                pair.Target = pair.Dependent = null;
            }
        }

        public object Dependent
        {
            readonly get => Held().Dependent;
            set
            {
                Pair pair = Held();
                if (pair.Target == null) throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
                pair.Dependent = value;
            }
        }

        public readonly (object Target, object Dependent) TargetAndDependent => (Held().Target, _pair.Dependent);

        readonly Pair Held() => _pair ?? throw new InvalidOperationException("Handle is not initialized.");

        public void Dispose() => _pair = null;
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
        int _count, _version;

        public LinkedList() { }
        public LinkedList(IEnumerable<T> collection) { if (collection == null) throw new ArgumentNullException(nameof(collection)); foreach (T t in collection) AddLast(t); }

        public int Count => _count;
        public LinkedListNode<T> First => _first;
        public LinkedListNode<T> Last => _last;
        bool ICollection<T>.IsReadOnly => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;

        void Link(LinkedListNode<T> node, LinkedListNode<T> prev, LinkedListNode<T> next)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node._list != null) throw new InvalidOperationException("The LinkedList node already belongs to a LinkedList.");
            node._list = this;
            node._prev = prev;
            node._next = next;
            if (prev != null) prev._next = node; else _first = node;
            if (next != null) next._prev = node; else _last = node;
            _count++;
            _version++;
        }

        void Mine(LinkedListNode<T> node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node._list != this) throw new InvalidOperationException("The LinkedList node does not belong to current LinkedList.");
        }

        public LinkedListNode<T> AddFirst(T value) { var n = new LinkedListNode<T>(value); Link(n, null, _first); return n; }
        public void AddFirst(LinkedListNode<T> node) => Link(node, null, _first);
        public LinkedListNode<T> AddLast(T value) { var n = new LinkedListNode<T>(value); Link(n, _last, null); return n; }
        public void AddLast(LinkedListNode<T> node) => Link(node, _last, null);
        public LinkedListNode<T> AddBefore(LinkedListNode<T> node, T value) { Mine(node); var n = new LinkedListNode<T>(value); Link(n, node._prev, node); return n; }
        public void AddBefore(LinkedListNode<T> node, LinkedListNode<T> newNode) { Mine(node); Link(newNode, node._prev, node); }
        public LinkedListNode<T> AddAfter(LinkedListNode<T> node, T value) { Mine(node); var n = new LinkedListNode<T>(value); Link(n, node, node._next); return n; }
        public void AddAfter(LinkedListNode<T> node, LinkedListNode<T> newNode) { Mine(node); Link(newNode, node, node._next); }
        void ICollection<T>.Add(T item) => AddLast(item);

        public void Remove(LinkedListNode<T> node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node._list != this) throw new InvalidOperationException("The LinkedList node does not belong to current LinkedList.");
            if (node._prev != null) node._prev._next = node._next; else _first = node._next;
            if (node._next != null) node._next._prev = node._prev; else _last = node._prev;
            node._list = null;
            node._next = null;
            node._prev = null;
            _count--;
            _version++;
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
            _version++;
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

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<T>, IEnumerator
        {
            readonly LinkedList<T> _list;
            LinkedListNode<T> _next;
            readonly int _version;
            T _current;
            int _at; // 0 before the first, -1 past the last

            internal Enumerator(LinkedList<T> list) { _list = list; _next = list._first; _version = list._version; _current = default; _at = 0; }

            public T Current => _current;

            object IEnumerator.Current
            {
                get
                {
                    if (_at <= 0) throw new InvalidOperationException("Enumeration has either not started or has already finished.");
                    return _current;
                }
            }

            public bool MoveNext()
            {
                if (_version != _list._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                if (_next == null) { _at = -1; return false; }
                _at++;
                _current = _next.Value;
                _next = _next._next;
                return true;
            }

            void IEnumerator.Reset()
            {
                if (_version != _list._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                _next = _list._first;
                _current = default;
                _at = 0;
            }

            public void Dispose() { }
        }
    }

    /// <summary>What an untyped member of a sorted collection is given, as its type.</summary>
    static class Untyped
    {
        internal static T Of<T>(object value, string name)
        {
            if (value == null && default(T) != null) throw new ArgumentNullException(name);
            return value is T || value == null ? (T)value
                : throw new ArgumentException($"The value '{value}' is not of type '{typeof(T)}' and cannot be used in this generic collection.", name);
        }
    }

    public class SortedList<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IDictionary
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

        bool IDictionary.IsFixedSize => false;
        bool IDictionary.IsReadOnly => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        ICollection IDictionary.Keys => (ICollection)Keys;
        ICollection IDictionary.Values => (ICollection)Values;
        bool IDictionary.Contains(object key) => key is TKey k && ContainsKey(k);
        IDictionaryEnumerator IDictionary.GetEnumerator() => new Entries(GetEnumerator());

        object IDictionary.this[object key]
        {
            get => key is TKey k && TryGetValue(k, out TValue value) ? value : null;
            set => this[Untyped.Of<TKey>(key, nameof(key))] = Untyped.Of<TValue>(value, nameof(value));
        }

        void IDictionary.Add(object key, object value) => Add(Untyped.Of<TKey>(key, nameof(key)), Untyped.Of<TValue>(value, nameof(value)));

        void IDictionary.Remove(object key)
        {
            if (key is TKey k) Remove(k);
        }

        void ICollection.CopyTo(Array array, int index)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            foreach (var pair in this)
                array.SetValue(array is DictionaryEntry[] ? new DictionaryEntry(pair.Key, pair.Value) : pair, index++);
        }

        sealed class Entries : IDictionaryEnumerator
        {
            readonly IEnumerator<KeyValuePair<TKey, TValue>> _pairs;
            public Entries(IEnumerator<KeyValuePair<TKey, TValue>> pairs) { _pairs = pairs; }
            public DictionaryEntry Entry => new DictionaryEntry(_pairs.Current.Key, _pairs.Current.Value);
            public object Key => _pairs.Current.Key;
            public object Value => _pairs.Current.Value;
            public object Current => Entry;
            public bool MoveNext() => _pairs.MoveNext();
            public void Reset() => _pairs.Reset();
        }
    }
}

namespace System.Collections
{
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

    public interface IPinnable
    {
        MemoryHandle Pin(int elementIndex);
        void Unpin();
    }

    public abstract class MemoryManager<T> : IMemoryOwner<T>, IPinnable
    {
        public virtual Memory<T> Memory => Window(GetSpan());
        public abstract Span<T> GetSpan();
        protected Memory<T> CreateMemory(int length) => Window(GetSpan().Slice(0, length));
        protected Memory<T> CreateMemory(int start, int length) => Window(GetSpan().Slice(start, length));
        protected internal virtual bool TryGetArray(out ArraySegment<T> segment) { segment = default; return false; }
        // Memory here holds what the span was over, not who gave it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern Memory<T> Window(Span<T> span);
        public abstract MemoryHandle Pin(int elementIndex = 0);
        public abstract void Unpin();
        void IDisposable.Dispose() { Dispose(true); }
        protected abstract void Dispose(bool disposing);
    }

    public unsafe struct MemoryHandle : IDisposable
    {
        void* _pointer;
        public MemoryHandle(void* pointer, Runtime.InteropServices.GCHandle handle = default, IPinnable pinnable = null) { _pointer = pointer; }
        public void* Pointer => _pointer;
        public void Dispose() { _pointer = null; }
    }
}

namespace System
{
    public interface IProgress<in T>
    {
        void Report(T value);
    }

    /// <summary>Reports on the context it was made on, or on the thread pool.</summary>
    public class Progress<T> : IProgress<T>
    {
        readonly Threading.SynchronizationContext _context = Threading.SynchronizationContext.Current ?? new Threading.SynchronizationContext();
        readonly Action<T> _handler;

        public Progress() { }
        public Progress(Action<T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handler = handler;
        }

        public event EventHandler<T> ProgressChanged;

        protected virtual void OnReport(T value)
        {
            if (_handler == null && ProgressChanged == null) return;
            _context.Post(v =>
            {
                T given = (T)v;
                _handler?.Invoke(given);
                ProgressChanged?.Invoke(this, given);
            }, value);
        }

        void IProgress<T>.Report(T value) => OnReport(value);
    }
}

namespace System.Threading
{
    public delegate void SendOrPostCallback(object state);
    public delegate void ContextCallback(object state);
    public delegate void TimerCallback(object state);

    public class SynchronizationContext
    {
        // An await asks for it: the runtime keeps it.
        public static extern SynchronizationContext Current { [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)] get; }
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        public static extern void SetSynchronizationContext(SynchronizationContext syncContext);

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

    public abstract class WaitHandle : MarshalByRefObject, IDisposable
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
            long end = Environment.TickCount64 + millisecondsTimeout;
            for (int i = 0; i < waitHandles.Length; i++)
            {
                int left = millisecondsTimeout < 0 ? -1 : (int)Math.Max(0, end - Environment.TickCount64);
                if (waitHandles[i].WaitOne(left)) continue;
                // All or none: what was taken goes back.
                while (--i >= 0) waitHandles[i].Return();
                return false;
            }
            return true;
        }

        // Gives back what one successful wait took.
        internal virtual void Return() => Signal();
        internal virtual void Signal() { }

        public static bool WaitAll(WaitHandle[] waitHandles) => WaitAll(waitHandles, -1);
        public static bool WaitAll(WaitHandle[] waitHandles, TimeSpan timeout) => WaitAll(waitHandles, (int)timeout.TotalMilliseconds);
        public static bool WaitAll(WaitHandle[] waitHandles, int millisecondsTimeout, bool exitContext) => WaitAll(waitHandles, millisecondsTimeout);
        public static bool WaitAll(WaitHandle[] waitHandles, TimeSpan timeout, bool exitContext) => WaitAll(waitHandles, timeout);
        public static int WaitAny(WaitHandle[] waitHandles, TimeSpan timeout) => WaitAny(waitHandles, (int)timeout.TotalMilliseconds);
        public static int WaitAny(WaitHandle[] waitHandles, int millisecondsTimeout, bool exitContext) => WaitAny(waitHandles, millisecondsTimeout);
        public static int WaitAny(WaitHandle[] waitHandles, TimeSpan timeout, bool exitContext) => WaitAny(waitHandles, timeout);
        public virtual bool WaitOne(TimeSpan timeout, bool exitContext) => WaitOne(timeout);
        public static bool SignalAndWait(WaitHandle toSignal, WaitHandle toWaitOn) => SignalAndWait(toSignal, toWaitOn, -1, false);
        public static bool SignalAndWait(WaitHandle toSignal, WaitHandle toWaitOn, TimeSpan timeout, bool exitContext) => SignalAndWait(toSignal, toWaitOn, (int)timeout.TotalMilliseconds, exitContext);
        public static bool SignalAndWait(WaitHandle toSignal, WaitHandle toWaitOn, int millisecondsTimeout, bool exitContext)
        {
            toSignal.Signal();
            return toWaitOn.WaitOne(millisecondsTimeout);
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

        internal override void Signal() => Set();
        internal override void Return() { if (_auto) Set(); }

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

    /// <summary>A lock its thread may take again. A name reaches no further than this process.</summary>
    public sealed class Mutex : WaitHandle
    {
        sealed class State { public Thread Owner; public int Depth; }
        static readonly System.Collections.Generic.Dictionary<string, State> s_named = new System.Collections.Generic.Dictionary<string, State>();
        readonly State _state;

        public Mutex() : this(false) { }
        public Mutex(bool initiallyOwned) { _state = new State(); if (initiallyOwned) WaitOne(-1); }
        public Mutex(bool initiallyOwned, string name) : this(initiallyOwned, name, out _) { }

        public Mutex(bool initiallyOwned, string name, out bool createdNew)
        {
            createdNew = true;
            if (string.IsNullOrEmpty(name)) _state = new State();
            else lock (s_named)
            {
                createdNew = !s_named.TryGetValue(name, out _state);
                if (createdNew) s_named[name] = _state = new State();
            }
            if (initiallyOwned && createdNew) WaitOne(-1);
        }

        internal override void Signal() => ReleaseMutex();

        Mutex(State state) { _state = state; }

        public static bool TryOpenExisting(string name, out Mutex result)
        {
            lock (s_named)
            {
                bool found = s_named.TryGetValue(name, out State state);
                result = found ? new Mutex(state) : null;
                return found;
            }
        }

        public static Mutex OpenExisting(string name)
            => TryOpenExisting(name, out Mutex m) ? m : throw new ApplicationException("No handle of the given name exists.");

        public override bool WaitOne(int millisecondsTimeout)
        {
            if (millisecondsTimeout < -1) throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
            lock (_state)
            {
                long end = Environment.TickCount64 + millisecondsTimeout;
                while (_state.Owner != null && _state.Owner != Thread.CurrentThread)
                {
                    // Whoever holds it and is gone will not give it back.
                    if (!_state.Owner.IsAlive) { _state.Owner = null; _state.Depth = 0; break; }
                    long left = millisecondsTimeout < 0 ? 100 : Math.Min(100, end - Environment.TickCount64);
                    if (left <= 0) return false;
                    Monitor.Wait(_state, (int)left);
                }
                _state.Owner = Thread.CurrentThread;
                _state.Depth++;
                return true;
            }
        }

        public void ReleaseMutex()
        {
            lock (_state)
            {
                if (_state.Owner != Thread.CurrentThread) throw new ApplicationException("Object synchronization method was called from an unsynchronized block of code.");
                if (--_state.Depth > 0) return;
                _state.Owner = null;
                Monitor.Pulse(_state);
            }
        }
    }

    public sealed class Semaphore : WaitHandle
    {
        sealed class State { public int Count, Most; }
        static readonly System.Collections.Generic.Dictionary<string, State> s_named = new System.Collections.Generic.Dictionary<string, State>();
        readonly State _state;

        public Semaphore(int initialCount, int maximumCount) : this(initialCount, maximumCount, null, out _) { }
        public Semaphore(int initialCount, int maximumCount, string name) : this(initialCount, maximumCount, name, out _) { }

        public Semaphore(int initialCount, int maximumCount, string name, out bool createdNew)
        {
            if (initialCount < 0) throw new ArgumentOutOfRangeException(nameof(initialCount), "Non-negative number required.");
            if (maximumCount < 1) throw new ArgumentOutOfRangeException(nameof(maximumCount), "Positive number required.");
            if (initialCount > maximumCount) throw new ArgumentException("The initial count for the semaphore must be greater than or equal to zero and less than the maximum count.");
            createdNew = true;
            _state = new State { Count = initialCount, Most = maximumCount };
            if (string.IsNullOrEmpty(name)) return;
            lock (s_named)
            {
                createdNew = !s_named.TryGetValue(name, out State known);
                if (createdNew) s_named[name] = _state; else _state = known;
            }
        }

        Semaphore(State state) { _state = state; }

        internal override void Signal() => Release();

        public static bool TryOpenExisting(string name, out Semaphore result)
        {
            lock (s_named)
            {
                bool found = s_named.TryGetValue(name, out State state);
                result = found ? new Semaphore(state) : null;
                return found;
            }
        }

        public static Semaphore OpenExisting(string name)
            => TryOpenExisting(name, out Semaphore s) ? s : throw new ApplicationException("No handle of the given name exists.");

        public override bool WaitOne(int millisecondsTimeout)
        {
            if (millisecondsTimeout < -1) throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
            lock (_state)
            {
                long end = Environment.TickCount64 + millisecondsTimeout;
                while (_state.Count == 0)
                {
                    long left = millisecondsTimeout < 0 ? -1 : end - Environment.TickCount64;
                    if (millisecondsTimeout >= 0 && left <= 0) return false;
                    if (left < 0) Monitor.Wait(_state); else Monitor.Wait(_state, (int)left);
                }
                _state.Count--;
                return true;
            }
        }

        public int Release() => Release(1);

        public int Release(int releaseCount)
        {
            if (releaseCount < 1) throw new ArgumentOutOfRangeException(nameof(releaseCount), "Non-negative number required.");
            lock (_state)
            {
                if (_state.Most - _state.Count < releaseCount) throw new SemaphoreFullException();
                int before = _state.Count;
                _state.Count += releaseCount;
                Monitor.PulseAll(_state);
                return before;
            }
        }
    }

    public sealed class Timer : ITimer
    {
        readonly TimerCallback _callback;
        readonly object _state;
        readonly ExecutionContext _context = ExecutionContext.Capture();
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
            t.UnsafeStart();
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
                try
                {
                    if (_context == null) _callback(_state);
                    else ExecutionContext.Run(_context, s => _callback(s), _state);
                }
                catch (Exception) { }
                if (period <= 0) return;
                wait = period;
            }
        }

        public void Dispose()
        {
            lock (_gate) { _disposed = true; _generation++; }
        }

        public System.Threading.Tasks.ValueTask DisposeAsync()
        {
            Dispose();
            return default;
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
                case Array { Length: 0 }: return IntPtr.Zero;
                case bool[] or ushort[] or uint[] or ulong[] or float[] or double[] or nint[] or nuint[]:
                    return Marshal.UnsafeAddrOfPinnedArrayElement((Array)Target, 0);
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
        // The uses, by four, one of them its own until it is disposed of; 1 is
        // closed and 2 disposed. A call into a library counts as one
        // (`rustclr-interop` changes this field too).
        int _state;
        readonly bool _owns;

        protected SafeHandle(IntPtr invalidHandleValue, bool ownsHandle) { handle = invalidHandleValue; _owns = ownsHandle; _state = 4; }
        public abstract bool IsInvalid { get; }
        public bool IsClosed => (_state & 1) != 0;
        public IntPtr DangerousGetHandle() => handle;
        protected void SetHandle(IntPtr value) { handle = value; }
        public void SetHandleAsInvalid() { Interlocked.Or(ref _state, 1); }
        public void Close() => Dispose();
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) => Release(true);
        public void DangerousRelease() => Release(false);

        Exception Closed() => new ObjectDisposedException(GetType().FullName);
        // For a call into a library that is given a closed one.
        void ThrowClosed() => throw Closed();

        public void DangerousAddRef(ref bool success)
        {
            int was;
            do
            {
                was = Volatile.Read(ref _state);
                if ((was & 1) != 0) throw Closed();
            }
            while (Interlocked.CompareExchange(ref _state, was + 4, was) != was);
            success = true;
        }

        void Release(bool dispose)
        {
            int was, now;
            bool last;
            do
            {
                was = Volatile.Read(ref _state);
                if (dispose && (was & 2) != 0) return;
                if (was >> 2 == 0) throw Closed();
                last = was >> 2 == 1 && (was & 1) == 0 && _owns && !IsInvalid;
                now = was - 4;
                if (was >> 2 == 1) now |= 1;
                if (dispose) now |= 2;
            }
            while (Interlocked.CompareExchange(ref _state, now, was) != was);
            if (!last) return;
            int error = Marshal.GetLastPInvokeError();
            ReleaseHandle();
            Marshal.SetLastPInvokeError(error);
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
        /// <summary>Windows 0, Linux 1, macOS 2; 3 is a device's own system, which is none of them.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int System();
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern int Machine();

        public static bool IsOSPlatform(OSPlatform osPlatform) => System() switch
        {
            0 => osPlatform == OSPlatform.Windows,
            1 => osPlatform == OSPlatform.Linux,
            2 => osPlatform == OSPlatform.OSX,
            _ => false,
        };

        public static Architecture ProcessArchitecture => (Architecture)Machine();
        public static Architecture OSArchitecture => ProcessArchitecture;
        public static string FrameworkDescription => "RustCLR";
        public static string OSDescription => "RustCLR";
        public static string RuntimeIdentifier => System() switch { 0 => "win-", 1 => "linux-", 2 => "osx-", _ => "buitenzorg-" } + ProcessArchitecture.ToString().ToLowerInvariant();
    }

    public static class NativeLibrary
    {
        [MethodImpl(MethodImplOptions.InternalCall)] static extern IntPtr Open(string name, int assembly);
        [MethodImpl(MethodImplOptions.InternalCall)] static extern IntPtr Symbol(IntPtr library, string name);
        [MethodImpl(MethodImplOptions.InternalCall)] static extern void Close(IntPtr library);
        [MethodImpl(MethodImplOptions.InternalCall)] static extern void Resolves();
        [MethodImpl(MethodImplOptions.InternalCall)] static extern string Missing(string name);
        [MethodImpl(MethodImplOptions.InternalCall)] static extern int Index(Assembly assembly);

        static Dictionary<int, (Assembly, DllImportResolver)> s_resolvers;

        public static IntPtr Load(string libraryPath) => TryLoad(libraryPath, out IntPtr handle) ? handle : throw new DllNotFoundException(Missing(libraryPath));

        public static IntPtr Load(string libraryName, Assembly assembly, DllImportSearchPath? searchPath) =>
            TryLoad(libraryName, assembly, searchPath, out IntPtr handle) ? handle : throw new DllNotFoundException(Missing(libraryName));

        public static bool TryLoad(string libraryPath, out IntPtr handle)
        {
            ArgumentNullException.ThrowIfNull(libraryPath);
            return (handle = Open(libraryPath, -1)) != IntPtr.Zero;
        }

        public static bool TryLoad(string libraryName, Assembly assembly, DllImportSearchPath? searchPath, out IntPtr handle)
        {
            ArgumentNullException.ThrowIfNull(libraryName);
            ArgumentNullException.ThrowIfNull(assembly);
            return (handle = Open(libraryName, Index(assembly))) != IntPtr.Zero;
        }

        public static IntPtr GetExport(IntPtr handle, string name) =>
            TryGetExport(handle, name, out IntPtr address) ? address : throw new EntryPointNotFoundException("Unable to find an entry point named '" + name + "' in DLL.");

        public static bool TryGetExport(IntPtr handle, string name, out IntPtr address)
        {
            if (handle == IntPtr.Zero) throw new ArgumentNullException(nameof(handle));
            ArgumentNullException.ThrowIfNull(name);
            return (address = Symbol(handle, name)) != IntPtr.Zero;
        }

        public static void Free(IntPtr handle) { if (handle != IntPtr.Zero) Close(handle); }
        public static IntPtr GetMainProgramHandle() => throw new PlatformNotSupportedException();

        public static void SetDllImportResolver(Assembly assembly, DllImportResolver resolver)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            ArgumentNullException.ThrowIfNull(resolver);
            s_resolvers ??= new Dictionary<int, (Assembly, DllImportResolver)>();
            lock (s_resolvers)
            {
                if (!s_resolvers.TryAdd(Index(assembly), (assembly, resolver))) throw new InvalidOperationException("A resolver is already set for the assembly.");
            }
            Resolves();
        }

        /// <summary>What a program's own resolver says; the runtime asks before it looks itself.</summary>
        static IntPtr Resolve(string library, int assembly)
        {
            (Assembly, DllImportResolver) found;
            lock (s_resolvers)
            {
                if (!s_resolvers.TryGetValue(assembly, out found)) return IntPtr.Zero;
            }
            return found.Item2(library, found.Item1, null);
        }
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
        // A trace belongs to the throw here: the exception is handed on as it is.
        public static Exception SetCurrentStackTrace(Exception source) => source ?? throw new ArgumentNullException(nameof(source));
        public static Exception SetRemoteStackTrace(Exception source, string stackTrace)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return stackTrace == null ? throw new ArgumentNullException(nameof(stackTrace)) : source;
        }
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
}

// System.ComponentModel.DataAnnotations is RustBCL.Annotations: validation that
// runs, rather than stubs here that would answer "valid" for everything.

namespace System.Threading.Tasks
{
    public static class TaskExtensions
    {
        public static Task Unwrap(this Task<Task> task) => Inner(task ?? throw new ArgumentNullException(nameof(task)));
        public static Task<TResult> Unwrap<TResult>(this Task<Task<TResult>> task) => Inner(task ?? throw new ArgumentNullException(nameof(task)));
        static async Task Inner(Task<Task> task) => await (await task.ConfigureAwait(false)).ConfigureAwait(false);
        static async Task<TResult> Inner<TResult>(Task<Task<TResult>> task) => await (await task.ConfigureAwait(false)).ConfigureAwait(false);
    }
}

namespace System.Globalization
{
    public static class CharUnicodeInfo
    {
        public static UnicodeCategory GetUnicodeCategory(char ch) => char.GetUnicodeCategory(ch);
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        public static extern UnicodeCategory GetUnicodeCategory(int codePoint);
        public static UnicodeCategory GetUnicodeCategory(string s, int index) => char.GetUnicodeCategory(s, index);
        public static double GetNumericValue(char ch) => char.GetNumericValue(ch);
        public static double GetNumericValue(string s, int index) => char.GetNumericValue(s, index);
        public static int GetDecimalDigitValue(char ch) => char.IsDigit(ch) ? (int)char.GetNumericValue(ch) : -1;
        public static int GetDecimalDigitValue(string s, int index) => GetDecimalDigitValue(s[index]);

        public static int GetDigitValue(char ch)
        {
            double value = char.GetNumericValue(ch);
            return value is >= 0 and <= 9 && value == (int)value && GetUnicodeCategory(ch) is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber ? (int)value : -1;
        }
        public static int GetDigitValue(string s, int index) => GetDigitValue(s[index]);

        /// <summary>Which way a character is written: 0 to the right, 1 to the left, 2 with neither.</summary>
        internal static int GetBidiCategory(int c)
        {
            if (c is >= 0x590 and <= 0x8FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFE or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF) return 1;
            return c < 0x10000 && !char.IsLetter((char)c) ? 2 : 0;
        }
        internal static int GetBidiCategory(string s, int index) => GetBidiCategory(char.ConvertToUtf32(s, index));
        internal static int GetBidiCategory(System.Text.StringBuilder s, int index) => GetBidiCategory(s[index]);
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
