using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace System.Collections
{
    public class ArrayList : IList, ICloneable
    {
        readonly List<object> _items;
        public ArrayList() { _items = new List<object>(); }
        public ArrayList(int capacity) { _items = new List<object>(capacity); }
        public ArrayList(ICollection c) : this() { AddRange(c); }

        public virtual int Count => _items.Count;
        public virtual int Capacity { get => _items.Capacity; set => _items.Capacity = value; }
        public virtual bool IsReadOnly => false;
        public virtual bool IsFixedSize => false;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;
        public virtual object this[int index] { get => _items[index]; set => _items[index] = value; }
        public virtual int Add(object value) { _items.Add(value); return _items.Count - 1; }
        public virtual void AddRange(ICollection c) => InsertRange(_items.Count, c);
        public virtual void Clear() => _items.Clear();
        public virtual bool Contains(object item) => IndexOf(item) >= 0;
        public virtual int IndexOf(object value) => IndexOf(value, 0);
        public virtual int IndexOf(object value, int startIndex)
        {
            for (int i = startIndex; i < _items.Count; i++) if (Equals(_items[i], value)) return i;
            return -1;
        }
        public virtual int LastIndexOf(object value)
        {
            for (int i = _items.Count - 1; i >= 0; i--) if (Equals(_items[i], value)) return i;
            return -1;
        }
        public virtual void Insert(int index, object value) => _items.Insert(index, value);
        public virtual void InsertRange(int index, ICollection c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            var more = new List<object>();
            foreach (object o in c) more.Add(o);
            _items.InsertRange(index, more);
        }
        public virtual void Remove(object obj) { int i = IndexOf(obj); if (i >= 0) RemoveAt(i); }
        public virtual void RemoveAt(int index) => _items.RemoveAt(index);
        public virtual void RemoveRange(int index, int count) => _items.RemoveRange(index, count);
        public virtual void Reverse() => _items.Reverse();
        public virtual void Sort() => Sort(null);
        public virtual void Sort(IComparer comparer)
        {
            comparer ??= Comparer.Default;
            _items.Sort((a, b) => comparer.Compare(a, b));
        }
        public virtual int BinarySearch(object value) => BinarySearch(value, null);
        public virtual int BinarySearch(object value, IComparer comparer)
        {
            comparer ??= Comparer.Default;
            int low = 0, high = _items.Count - 1;
            while (low <= high)
            {
                int mid = (low + high) >> 1, c = comparer.Compare(_items[mid], value);
                if (c == 0) return mid;
                if (c < 0) low = mid + 1; else high = mid - 1;
            }
            return ~low;
        }
        public virtual ArrayList GetRange(int index, int count) { var r = new ArrayList(count); for (int i = 0; i < count; i++) r.Add(_items[index + i]); return r; }
        public virtual void CopyTo(Array array) => CopyTo(array, 0);
        public virtual void CopyTo(Array array, int arrayIndex) => CopyTo(0, array, arrayIndex, _items.Count);
        public virtual void CopyTo(int index, Array array, int arrayIndex, int count) { for (int i = 0; i < count; i++) array.SetValue(_items[index + i], arrayIndex + i); }
        public virtual object[] ToArray() => _items.ToArray();
        public virtual Array ToArray(Type type) { var a = Array.CreateInstance(type, _items.Count); CopyTo(a); return a; }
        public virtual void TrimToSize() => _items.TrimExcess();
        public virtual object Clone() => new ArrayList(this);
        public virtual IEnumerator GetEnumerator() => ((IEnumerable)_items).GetEnumerator();

        public static ArrayList Adapter(IList list) => new ArrayList(list);
        public static ArrayList Synchronized(ArrayList list) => list;
        public static ArrayList ReadOnly(ArrayList list) => new Fixed(list, true);
        public static ArrayList FixedSize(ArrayList list) => new Fixed(list, false);
        public static ArrayList Repeat(object value, int count) { var r = new ArrayList(count); for (int i = 0; i < count; i++) r.Add(value); return r; }

        sealed class Fixed : ArrayList
        {
            readonly bool _readOnly;
            public Fixed(ArrayList list, bool readOnly) : base(list) { _readOnly = readOnly; }
            Exception No() => new NotSupportedException(_readOnly ? "Collection is read-only." : "Collection was of a fixed size.");
            public override bool IsReadOnly => _readOnly;
            public override bool IsFixedSize => true;
            public override object this[int index] { get => _items[index]; set { if (_readOnly) throw No(); _items[index] = value; } }
            public override int Add(object value) => throw No();
            public override void InsertRange(int index, ICollection c) { if (_items.Count == 0 && !_readOnly) base.InsertRange(index, c); else if (_items.Count == 0) base.InsertRange(index, c); else throw No(); }
            public override void Clear() => throw No();
            public override void Insert(int index, object value) => throw No();
            public override void RemoveAt(int index) => throw No();
            public override void RemoveRange(int index, int count) => throw No();
        }
    }
}

namespace System.Collections.ObjectModel
{
    public class ReadOnlyDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        readonly IDictionary<TKey, TValue> _of;
        public ReadOnlyDictionary(IDictionary<TKey, TValue> dictionary) { _of = dictionary ?? throw new ArgumentNullException(nameof(dictionary)); }
        public static ReadOnlyDictionary<TKey, TValue> Empty { get; } = new ReadOnlyDictionary<TKey, TValue>(new Dictionary<TKey, TValue>());
        protected IDictionary<TKey, TValue> Dictionary => _of;
        public TValue this[TKey key] => _of[key];
        public int Count => _of.Count;
        public KeyCollection Keys => new KeyCollection(_of.Keys);
        public ValueCollection Values => new ValueCollection(_of.Values);
        public bool ContainsKey(TKey key) => _of.ContainsKey(key);
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => _of.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => _of.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _of.GetEnumerator();
        static Exception No() => new NotSupportedException("Collection is read-only.");

        TValue IDictionary<TKey, TValue>.this[TKey key] { get => _of[key]; set => throw No(); }
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => throw No();
        bool IDictionary<TKey, TValue>.Remove(TKey key) => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => throw No();
        void ICollection<KeyValuePair<TKey, TValue>>.Clear() => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => _of.Contains(item);
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => _of.CopyTo(array, arrayIndex);

        public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>
        {
            readonly ICollection<TKey> _keys;
            internal KeyCollection(ICollection<TKey> keys) { _keys = keys; }
            public int Count => _keys.Count;
            public bool Contains(TKey item) => _keys.Contains(item);
            public void CopyTo(TKey[] array, int arrayIndex) => _keys.CopyTo(array, arrayIndex);
            public IEnumerator<TKey> GetEnumerator() => _keys.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _keys.GetEnumerator();
            bool ICollection<TKey>.IsReadOnly => true;
            void ICollection<TKey>.Add(TKey item) => throw No();
            void ICollection<TKey>.Clear() => throw No();
            bool ICollection<TKey>.Remove(TKey item) => throw No();
        }

        public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
        {
            readonly ICollection<TValue> _values;
            internal ValueCollection(ICollection<TValue> values) { _values = values; }
            public int Count => _values.Count;
            bool ICollection<TValue>.Contains(TValue item) => _values.Contains(item);
            public void CopyTo(TValue[] array, int arrayIndex) => _values.CopyTo(array, arrayIndex);
            public IEnumerator<TValue> GetEnumerator() => _values.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _values.GetEnumerator();
            bool ICollection<TValue>.IsReadOnly => true;
            void ICollection<TValue>.Add(TValue item) => throw No();
            void ICollection<TValue>.Clear() => throw No();
            bool ICollection<TValue>.Remove(TValue item) => throw No();
        }
    }
}
