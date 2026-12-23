// SortedSet<T> and SortedDictionary<TKey, TValue>.
//
// .NET keeps them as red-black trees; here the elements are a sorted list and
// an insertion moves the ones behind it (one native copy), which is as fast up
// to some tens of thousands of elements. What a program sees is the same:
// order, the comparer deciding equality, enumerators that fail when the
// collection changes under them. One difference, stated in
// docs/limitations.md: GetViewBetween gives a copy, not a live view.

using System.Diagnostics.CodeAnalysis;

namespace System.Collections.Generic
{
    public class SortedSet<T> : ISet<T>, ICollection<T>, IReadOnlyCollection<T>, IReadOnlySet<T>, ICollection
    {
        readonly List<T> _items;
        readonly IComparer<T> _comparer;
        internal int _version;

        public SortedSet() : this((IComparer<T>)null) { }
        public SortedSet(IComparer<T> comparer) { _comparer = comparer ?? Comparer<T>.Default; _items = new List<T>(); }
        public SortedSet(IEnumerable<T> collection) : this(collection, null) { }
        public SortedSet(IEnumerable<T> collection, IComparer<T> comparer) : this(comparer)
        {
            if (collection == null) throw new ArgumentNullException(nameof(collection));
            _items.AddRange(collection);
            _items.Sort(_comparer);
            int n = 0; // one of each
            for (int i = 0; i < _items.Count; i++)
                if (n == 0 || _comparer.Compare(_items[n - 1], _items[i]) != 0) _items[n++] = _items[i];
            _items.RemoveRange(n, _items.Count - n);
        }

        public int Count => _items.Count;
        public IComparer<T> Comparer => _comparer;
        public T Min => _items.Count > 0 ? _items[0] : default;
        public T Max => _items.Count > 0 ? _items[_items.Count - 1] : default;
        bool ICollection<T>.IsReadOnly => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;

        // the index of an equal element, or ~(where it would go)
        int Search(T item)
        {
            int lo = 0, hi = _items.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int c = _comparer.Compare(_items[mid], item);
                if (c == 0) return mid;
                if (c < 0) lo = mid + 1; else hi = mid - 1;
            }
            return ~lo;
        }

        internal virtual bool AddIfNotPresent(T item) => Add(item);

        public bool Add(T item)
        {
            // most are added in order
            int n = _items.Count;
            int i = n > 0 && _comparer.Compare(_items[n - 1], item) < 0 ? ~n : Search(item);
            if (i >= 0) return false;
            _items.Insert(~i, item);
            _version++;
            return true;
        }

        void ICollection<T>.Add(T item) => Add(item);

        public bool Remove(T item)
        {
            int i = Search(item);
            if (i < 0) return false;
            _items.RemoveAt(i);
            _version++;
            return true;
        }

        public bool Contains(T item) => Search(item) >= 0;

        public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue)
        {
            int i = Search(equalValue);
            actualValue = i >= 0 ? _items[i] : default;
            return i >= 0;
        }

        public void Clear() { _items.Clear(); _version++; }

        public int RemoveWhere(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            int n = _items.RemoveAll(match);
            if (n > 0) _version++;
            return n;
        }

        public void CopyTo(T[] array) => CopyTo(array, 0, _items.Count);
        public void CopyTo(T[] array, int index) => CopyTo(array, index, _items.Count);
        public void CopyTo(T[] array, int index, int count) => _items.CopyTo(0, array, index, Math.Min(count, _items.Count));
        void ICollection.CopyTo(Array array, int index) { foreach (T item in _items) array.SetValue(item, index++); }

        public IEnumerable<T> Reverse()
        {
            int version = _version;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (version != _version) throw Changed();
                yield return _items[i];
            }
        }

        public virtual SortedSet<T> GetViewBetween(T lowerValue, T upperValue)
        {
            if (_comparer.Compare(lowerValue, upperValue) > 0) throw new ArgumentException("Must be less than or equal to upperValue.", nameof(lowerValue));
            var part = new SortedSet<T>(_comparer);
            int i = Search(lowerValue);
            for (i = i < 0 ? ~i : i; i < _items.Count && _comparer.Compare(_items[i], upperValue) <= 0; i++) part._items.Add(_items[i]);
            return part;
        }

        SortedSet<T> Sorted(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            return other is SortedSet<T> s && ReferenceEquals(s._comparer, _comparer) ? s : new SortedSet<T>(other, _comparer);
        }

        void Take(List<T> items) { _items.Clear(); _items.AddRange(items); _version++; }

        // walks both in order: 1 = only here, 2 = only there, 3 = both
        List<T> Merge(IEnumerable<T> other, int keep)
        {
            var b = Sorted(other)._items;
            var result = new List<T>();
            int i = 0, j = 0;
            while (i < _items.Count || j < b.Count)
            {
                int c = i == _items.Count ? 1 : j == b.Count ? -1 : _comparer.Compare(_items[i], b[j]);
                if (c < 0) { if ((keep & 1) != 0) result.Add(_items[i]); i++; }
                else if (c > 0) { if ((keep & 2) != 0) result.Add(b[j]); j++; }
                else { if ((keep & 4) != 0) result.Add(_items[i]); i++; j++; }
            }
            return result;
        }

        public void UnionWith(IEnumerable<T> other) => Take(Merge(other, 7));
        public void IntersectWith(IEnumerable<T> other) => Take(Merge(other, 4));
        public void ExceptWith(IEnumerable<T> other) => Take(Merge(other, 1));
        public void SymmetricExceptWith(IEnumerable<T> other) => Take(Merge(other, 3));
        public bool IsSubsetOf(IEnumerable<T> other) => Merge(other, 1).Count == 0;
        public bool IsSupersetOf(IEnumerable<T> other) => Merge(other, 2).Count == 0;
        public bool IsProperSubsetOf(IEnumerable<T> other) { var o = Sorted(other); return o.Count > Count && IsSubsetOf(o); }
        public bool IsProperSupersetOf(IEnumerable<T> other) { var o = Sorted(other); return o.Count < Count && IsSupersetOf(o); }
        public bool Overlaps(IEnumerable<T> other) => Merge(other, 4).Count > 0;
        public bool SetEquals(IEnumerable<T> other) => Merge(other, 3).Count == 0;

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        internal static InvalidOperationException Changed() => new InvalidOperationException("Collection was modified; enumeration operation may not execute.");

        public struct Enumerator : IEnumerator<T>, IEnumerator
        {
            readonly SortedSet<T> _set;
            readonly int _at;
            int _index;
            T _current;

            internal Enumerator(SortedSet<T> set) { _set = set; _at = set._version; _index = 0; _current = default; }

            public T Current => _current;
            object IEnumerator.Current => _current;

            public bool MoveNext()
            {
                if (_at != _set._version) throw Changed();
                if (_index >= _set._items.Count) { _current = default; return false; }
                _current = _set._items[_index++];
                return true;
            }

            void IEnumerator.Reset() { _index = 0; _current = default; }
            public void Dispose() { }
        }
    }

    public class SortedDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IDictionary, IReadOnlyDictionary<TKey, TValue>
    {
        readonly List<TKey> _keys = new List<TKey>();
        readonly List<TValue> _values = new List<TValue>();
        readonly IComparer<TKey> _comparer;
        KeyCollection _keyView;
        ValueCollection _valueView;
        int _version;

        public SortedDictionary() : this((IComparer<TKey>)null) { }
        public SortedDictionary(IComparer<TKey> comparer) { _comparer = comparer ?? Comparer<TKey>.Default; }
        public SortedDictionary(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }
        public SortedDictionary(IDictionary<TKey, TValue> dictionary, IComparer<TKey> comparer) : this(comparer)
        {
            if (dictionary == null) throw new ArgumentNullException(nameof(dictionary));
            foreach (var kv in dictionary) Add(kv.Key, kv.Value);
        }

        public int Count => _keys.Count;
        public IComparer<TKey> Comparer => _comparer;
        public KeyCollection Keys => _keyView ??= new KeyCollection(this);
        public ValueCollection Values => _valueView ??= new ValueCollection(this);
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        ICollection IDictionary.Keys => Keys;
        ICollection IDictionary.Values => Values;
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        bool IDictionary.IsReadOnly => false;
        bool IDictionary.IsFixedSize => false;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;

        int Search(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            int lo = 0, hi = _keys.Count - 1;
            if (hi >= 0 && _comparer.Compare(_keys[hi], key) < 0) return ~(hi + 1); // most are added in order
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int c = _comparer.Compare(_keys[mid], key);
                if (c == 0) return mid;
                if (c < 0) lo = mid + 1; else hi = mid - 1;
            }
            return ~lo;
        }

        void Insert(int at, TKey key, TValue value) { _keys.Insert(at, key); _values.Insert(at, value); _version++; }

        public TValue this[TKey key]
        {
            get
            {
                int i = Search(key);
                if (i < 0) throw new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");
                return _values[i];
            }
            set
            {
                int i = Search(key);
                if (i >= 0) { _values[i] = value; _version++; }
                else Insert(~i, key, value);
            }
        }

        public void Add(TKey key, TValue value)
        {
            int i = Search(key);
            if (i >= 0) throw new ArgumentException("An item with the same key has already been added. Key: [" + key + ", " + value + "]");
            Insert(~i, key, value);
        }

        public bool Remove(TKey key)
        {
            int i = Search(key);
            if (i < 0) return false;
            _keys.RemoveAt(i);
            _values.RemoveAt(i);
            _version++;
            return true;
        }

        public bool ContainsKey(TKey key) => Search(key) >= 0;
        public bool ContainsValue(TValue value) => _values.IndexOf(value) >= 0;

        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            int i = Search(key);
            value = i >= 0 ? _values[i] : default;
            return i >= 0;
        }

        public void Clear() { _keys.Clear(); _values.Clear(); _version++; }

        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            for (int i = 0; i < _keys.Count; i++) array[index + i] = new KeyValuePair<TKey, TValue>(_keys[i], _values[i]);
        }

        void ICollection.CopyTo(Array array, int index)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            for (int i = 0; i < _keys.Count; i++)
                array.SetValue(array is DictionaryEntry[] ? new DictionaryEntry(_keys[i], _values[i]) : new KeyValuePair<TKey, TValue>(_keys[i], _values[i]), index + i);
        }

        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
            TryGetValue(item.Key, out TValue v) && EqualityComparer<TValue>.Default.Equals(v, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)this).Contains(item) && Remove(item.Key);

        object IDictionary.this[object key]
        {
            get => key is TKey k && TryGetValue(k, out TValue v) ? v : null;
            set => this[Untyped.Of<TKey>(key, nameof(key))] = Untyped.Of<TValue>(value, nameof(value));
        }
        void IDictionary.Add(object key, object value) => Add(Untyped.Of<TKey>(key, nameof(key)), Untyped.Of<TValue>(value, nameof(value)));
        bool IDictionary.Contains(object key) => key is TKey k && ContainsKey(k);
        void IDictionary.Remove(object key) { if (key is TKey k) Remove(k); }

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);
        IDictionaryEnumerator IDictionary.GetEnumerator() => new Enumerator(this, true);

        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>, IDictionaryEnumerator
        {
            readonly SortedDictionary<TKey, TValue> _map;
            readonly int _at;
            readonly bool _entries;
            int _index;
            KeyValuePair<TKey, TValue> _current;

            internal Enumerator(SortedDictionary<TKey, TValue> map, bool entries = false) { _map = map; _at = map._version; _entries = entries; _index = 0; _current = default; }

            public KeyValuePair<TKey, TValue> Current => _current;
            object IEnumerator.Current => _entries ? new DictionaryEntry(_current.Key, _current.Value) : _current;
            DictionaryEntry IDictionaryEnumerator.Entry => new DictionaryEntry(_current.Key, _current.Value);
            object IDictionaryEnumerator.Key => _current.Key;
            object IDictionaryEnumerator.Value => _current.Value;

            public bool MoveNext()
            {
                if (_at != _map._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                if (_index >= _map._keys.Count) { _current = default; return false; }
                _current = new KeyValuePair<TKey, TValue>(_map._keys[_index], _map._values[_index]);
                _index++;
                return true;
            }

            void IEnumerator.Reset() { _index = 0; _current = default; }
            public void Dispose() { }
        }

        public sealed class KeyCollection : ICollection<TKey>, ICollection, IReadOnlyCollection<TKey>
        {
            readonly SortedDictionary<TKey, TValue> _map;
            public KeyCollection(SortedDictionary<TKey, TValue> dictionary) { _map = dictionary ?? throw new ArgumentNullException(nameof(dictionary)); }
            public int Count => _map.Count;
            public bool Contains(TKey item) => _map.ContainsKey(item);
            public void CopyTo(TKey[] array, int index) => _map._keys.CopyTo(array, index);
            void ICollection.CopyTo(Array array, int index) { foreach (TKey k in _map._keys) array.SetValue(k, index++); }
            bool ICollection<TKey>.IsReadOnly => true;
            bool ICollection.IsSynchronized => false;
            object ICollection.SyncRoot => _map;
            void ICollection<TKey>.Add(TKey item) => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");
            void ICollection<TKey>.Clear() => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");
            bool ICollection<TKey>.Remove(TKey item) => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");
            public Enumerator GetEnumerator() => new Enumerator(_map);
            IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => new Enumerator(_map);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_map);

            public struct Enumerator : IEnumerator<TKey>, IEnumerator
            {
                SortedDictionary<TKey, TValue>.Enumerator _e;
                internal Enumerator(SortedDictionary<TKey, TValue> map) { _e = map.GetEnumerator(); }
                public TKey Current => _e.Current.Key;
                object IEnumerator.Current => _e.Current.Key;
                public bool MoveNext() => _e.MoveNext();
                void IEnumerator.Reset() => ((IEnumerator)_e).Reset();
                public void Dispose() { }
            }
        }

        public sealed class ValueCollection : ICollection<TValue>, ICollection, IReadOnlyCollection<TValue>
        {
            readonly SortedDictionary<TKey, TValue> _map;
            public ValueCollection(SortedDictionary<TKey, TValue> dictionary) { _map = dictionary ?? throw new ArgumentNullException(nameof(dictionary)); }
            public int Count => _map.Count;
            public void CopyTo(TValue[] array, int index) => _map._values.CopyTo(array, index);
            void ICollection.CopyTo(Array array, int index) { foreach (TValue v in _map._values) array.SetValue(v, index++); }
            bool ICollection<TValue>.IsReadOnly => true;
            bool ICollection.IsSynchronized => false;
            object ICollection.SyncRoot => _map;
            bool ICollection<TValue>.Contains(TValue item) => _map.ContainsValue(item);
            void ICollection<TValue>.Add(TValue item) => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");
            void ICollection<TValue>.Clear() => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");
            bool ICollection<TValue>.Remove(TValue item) => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");
            public Enumerator GetEnumerator() => new Enumerator(_map);
            IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => new Enumerator(_map);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_map);

            public struct Enumerator : IEnumerator<TValue>, IEnumerator
            {
                SortedDictionary<TKey, TValue>.Enumerator _e;
                internal Enumerator(SortedDictionary<TKey, TValue> map) { _e = map.GetEnumerator(); }
                public TValue Current => _e.Current.Value;
                object IEnumerator.Current => _e.Current.Value;
                public bool MoveNext() => _e.MoveNext();
                void IEnumerator.Reset() => ((IEnumerator)_e).Reset();
                public void Dispose() { }
            }
        }
    }
}
