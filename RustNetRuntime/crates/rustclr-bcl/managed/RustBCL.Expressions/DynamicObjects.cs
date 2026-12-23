// Objects that say themselves what they do at a dynamic call: DynamicObject,
// for a class to derive from, and ExpandoObject, which grows members.

using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;

namespace System.Dynamic
{
    public class DynamicObject : IDynamicMetaObjectProvider
    {
        static readonly Dictionary<Type, bool> s_plain = new Dictionary<Type, bool>();

        protected DynamicObject() { }

        /// <summary>Whether its meta-object is ours, which a site needs not ask.</summary>
        internal bool Plain
        {
            get
            {
                Type type = GetType();
                lock (s_plain)
                {
                    if (!s_plain.TryGetValue(type, out bool plain))
                    {
                        plain = true;
                        for (Type t = type; plain && t != typeof(DynamicObject); t = t.BaseType)
                            plain = t.GetMethod("GetMetaObject", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) == null;
                        s_plain[type] = plain;
                    }
                    return plain;
                }
            }
        }

        public virtual bool TryGetMember(GetMemberBinder binder, out object result) { result = null; return false; }
        public virtual bool TrySetMember(SetMemberBinder binder, object value) => false;
        public virtual bool TryDeleteMember(DeleteMemberBinder binder) => false;
        public virtual bool TryInvokeMember(InvokeMemberBinder binder, object[] args, out object result) { result = null; return false; }
        public virtual bool TryConvert(ConvertBinder binder, out object result) { result = null; return false; }
        public virtual bool TryCreateInstance(CreateInstanceBinder binder, object[] args, out object result) { result = null; return false; }
        public virtual bool TryInvoke(InvokeBinder binder, object[] args, out object result) { result = null; return false; }
        public virtual bool TryBinaryOperation(BinaryOperationBinder binder, object arg, out object result) { result = null; return false; }
        public virtual bool TryUnaryOperation(UnaryOperationBinder binder, out object result) { result = null; return false; }
        public virtual bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object result) { result = null; return false; }
        public virtual bool TrySetIndex(SetIndexBinder binder, object[] indexes, object value) => false;
        public virtual bool TryDeleteIndex(DeleteIndexBinder binder, object[] indexes) => false;
        public virtual IEnumerable<string> GetDynamicMemberNames() => Array.Empty<string>();

        public virtual DynamicMetaObject GetMetaObject(Expression parameter) => new Asking(parameter, this);
    }

    /// <summary>
    /// The meta-object of the two classes here, for whoever wants one: its
    /// expressions call back to the binder's own way with the object.
    /// </summary>
    sealed class Asking : DynamicMetaObject
    {
        internal Asking(Expression expression, object value) : base(expression, BindingRestrictions.Empty, value) { }

        public static object Ask(DynamicMetaObjectBinder binder, object[] args, string error)
        {
            object got;
            bool did = args[0] is DynamicObject d ? binder.Operate(d, args, out got) : binder.Operate((ExpandoObject)args[0], args, out got);
            if (did) return got;
            throw new Microsoft.CSharp.RuntimeBinder.RuntimeBinderException(error);
        }

        DynamicMetaObject Operation(DynamicMetaObjectBinder binder, DynamicMetaObject[] args, Func<DynamicMetaObject, DynamicMetaObject> fallback)
        {
            var values = new Expression[args.Length + 1];
            values[0] = Expression.Convert(Expression, typeof(object));
            for (int i = 0; i < args.Length; i++) values[i + 1] = Expression.Convert(args[i].Expression, typeof(object));
            BindingRestrictions when = Restrictions.Merge(BindingRestrictions.GetTypeRestriction(Expression, LimitType)).Merge(BindingRestrictions.Combine(args));
            Expression ask = Expression.Call(typeof(Asking).GetMethod("Ask"), Expression.Constant(binder, typeof(DynamicMetaObjectBinder)), Expression.NewArrayInit(typeof(object), values),
                Expression.Constant("'" + Value.GetType() + "' does not support the operation"));
            if (binder.ReturnType != typeof(object) && binder.ReturnType != typeof(void)) ask = Expression.Convert(ask, binder.ReturnType);
            var asked = new DynamicMetaObject(ask, when);
            // What the class has itself comes first.
            return fallback(asked);
        }

        public override DynamicMetaObject BindGetMember(GetMemberBinder b) => Operation(b, EmptyMetaObjects, e => b.FallbackGetMember(this, e));
        public override DynamicMetaObject BindSetMember(SetMemberBinder b, DynamicMetaObject value) => Operation(b, new[] { value }, e => b.FallbackSetMember(this, value, e));
        public override DynamicMetaObject BindInvokeMember(InvokeMemberBinder b, DynamicMetaObject[] args) => Operation(b, args, e => b.FallbackInvokeMember(this, args, e));
        public override DynamicMetaObject BindInvoke(InvokeBinder b, DynamicMetaObject[] args) => Operation(b, args, e => b.FallbackInvoke(this, args, e));
        public override DynamicMetaObject BindGetIndex(GetIndexBinder b, DynamicMetaObject[] indexes) => Operation(b, indexes, e => b.FallbackGetIndex(this, indexes, e));
        public override DynamicMetaObject BindSetIndex(SetIndexBinder b, DynamicMetaObject[] indexes, DynamicMetaObject value)
        {
            var all = new List<DynamicMetaObject>(indexes) { value };
            return Operation(b, all.ToArray(), e => b.FallbackSetIndex(this, indexes, value, e));
        }
        public override DynamicMetaObject BindUnaryOperation(UnaryOperationBinder b) => Operation(b, EmptyMetaObjects, e => b.FallbackUnaryOperation(this, e));
        public override DynamicMetaObject BindBinaryOperation(BinaryOperationBinder b, DynamicMetaObject arg) => Operation(b, new[] { arg }, e => b.FallbackBinaryOperation(this, arg, e));
        public override DynamicMetaObject BindConvert(ConvertBinder b) => Value is ExpandoObject ? b.FallbackConvert(this) : Operation(b, EmptyMetaObjects, e => b.FallbackConvert(this, e));
        public override IEnumerable<string> GetDynamicMemberNames() => Value is DynamicObject d ? d.GetDynamicMemberNames() : ((IDictionary<string, object>)Value).Keys;
    }

    public sealed class ExpandoObject : IDynamicMetaObjectProvider, IDictionary<string, object>, INotifyPropertyChanged
    {
        // In the order they were added; one that is set to a new value stays.
        readonly List<string> _names = new List<string>();
        readonly List<object> _values = new List<object>();
        int _version;
        event PropertyChangedEventHandler _changed;

        public ExpandoObject() { }

        event PropertyChangedEventHandler INotifyPropertyChanged.PropertyChanged { add => _changed += value; remove => _changed -= value; }

        DynamicMetaObject IDynamicMetaObjectProvider.GetMetaObject(Expression parameter) => new Asking(parameter, this);

        int Find(string name, bool ignoreCase)
        {
            lock (_names)
            {
                int n = _names.IndexOf(name);
                if (n >= 0 || !ignoreCase) return n;
                for (int i = 0; i < _names.Count; i++)
                {
                    if (!string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (n >= 0) throw new AmbiguousMatchException("More than one key matching '" + name + "' was found in the ExpandoObject.");
                    n = i;
                }
                return n;
            }
        }

        internal bool TryGet(string name, bool ignoreCase, out object value)
        {
            lock (_names)
            {
                int n = Find(name, ignoreCase);
                value = n < 0 ? null : _values[n];
                return n >= 0;
            }
        }

        internal void Set(string name, bool ignoreCase, object value, bool add = false)
        {
            if (name == null) throw new ArgumentNullException("key");
            lock (_names)
            {
                int n = Find(name, ignoreCase);
                if (n >= 0 && add) throw new ArgumentException("An element with the same key '" + name + "' already exists in the ExpandoObject.", "key");
                _version++;
                if (n < 0) { _names.Add(name); _values.Add(value); }
                else
                {
                    object was = _values[n];
                    _values[n] = value;
                    if (ReferenceEquals(was, value)) return;
                }
            }
            _changed?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        bool Delete(string name)
        {
            if (name == null) throw new ArgumentNullException("key");
            lock (_names)
            {
                int n = Find(name, false);
                if (n < 0) return false;
                _version++;
                _names.RemoveAt(n);
                _values.RemoveAt(n);
            }
            _changed?.Invoke(this, new PropertyChangedEventArgs(name));
            return true;
        }

        ICollection<string> IDictionary<string, object>.Keys => new View<string>(this, _names);
        ICollection<object> IDictionary<string, object>.Values => new View<object>(this, _values);
        object IDictionary<string, object>.this[string key]
        {
            get => TryGet(key ?? throw new ArgumentNullException(nameof(key)), false, out object v) ? v : throw new KeyNotFoundException("The specified key '" + key + "' does not exist in the ExpandoObject.");
            set => Set(key, false, value);
        }
        void IDictionary<string, object>.Add(string key, object value) => Set(key, false, value, true);
        bool IDictionary<string, object>.ContainsKey(string key) => Find(key ?? throw new ArgumentNullException(nameof(key)), false) >= 0;
        bool IDictionary<string, object>.Remove(string key) => Delete(key);
        bool IDictionary<string, object>.TryGetValue(string key, out object value) => TryGet(key ?? throw new ArgumentNullException(nameof(key)), false, out value);

        int ICollection<KeyValuePair<string, object>>.Count => _names.Count;
        bool ICollection<KeyValuePair<string, object>>.IsReadOnly => false;
        void ICollection<KeyValuePair<string, object>>.Add(KeyValuePair<string, object> item) => Set(item.Key, false, item.Value, true);
        void ICollection<KeyValuePair<string, object>>.Clear()
        {
            string[] names;
            lock (_names) { names = _names.ToArray(); _names.Clear(); _values.Clear(); _version++; }
            foreach (string name in names) _changed?.Invoke(this, new PropertyChangedEventArgs(name));
        }
        bool ICollection<KeyValuePair<string, object>>.Contains(KeyValuePair<string, object> item) => TryGet(item.Key, false, out object v) && Equals(v, item.Value);
        void ICollection<KeyValuePair<string, object>>.CopyTo(KeyValuePair<string, object>[] array, int arrayIndex)
        {
            foreach (KeyValuePair<string, object> p in this) array[arrayIndex++] = p;
        }
        bool ICollection<KeyValuePair<string, object>>.Remove(KeyValuePair<string, object> item) => TryGet(item.Key, false, out object v) && Equals(v, item.Value) && Delete(item.Key);

        IEnumerator<KeyValuePair<string, object>> IEnumerable<KeyValuePair<string, object>>.GetEnumerator() => Pairs(_version);
        IEnumerator IEnumerable.GetEnumerator() => Pairs(_version);
        IEnumerator<KeyValuePair<string, object>> Pairs(int version)
        {
            for (int i = 0; i < _names.Count; i++)
            {
                yield return new KeyValuePair<string, object>(_names[i], _values[i]);
                if (_version != version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            }
        }

        sealed class View<T> : ICollection<T>
        {
            readonly ExpandoObject _of;
            readonly List<T> _items;
            internal View(ExpandoObject of, List<T> items) { _of = of; _items = items; }
            public int Count => _items.Count;
            public bool IsReadOnly => true;
            public void Add(T item) => throw new NotSupportedException("Collection is read-only.");
            public void Clear() => throw new NotSupportedException("Collection is read-only.");
            public bool Remove(T item) => throw new NotSupportedException("Collection is read-only.");
            public bool Contains(T item) => _items.Contains(item);
            public void CopyTo(T[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);
            public IEnumerator<T> GetEnumerator()
            {
                int version = _of._version;
                for (int i = 0; i < _items.Count; i++)
                {
                    yield return _items[i];
                    if (_of._version != version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                }
            }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
