using System.Collections.Generic;

namespace System.Collections.Immutable
{
    // The hashed collections are .NET's shape: an AVL tree keyed by hash
    // code, each node holding the bucket of items that share that code. They
    // therefore enumerate in ascending signed hash order, which a program can
    // see — and does, whenever it prints one. Items in a bucket keep the
    // order they were added; .NET's own bucket reorders on removal (it
    // promotes its inner tree's root), which only shows when two keys collide.

    internal static class Buckets
    {
        internal static E[] With<E>(E[] bucket, E item)
        {
            var grown = new E[bucket.Length + 1];
            Array.Copy(bucket, grown, bucket.Length);
            grown[bucket.Length] = item;
            return grown;
        }

        internal static E[] Replace<E>(E[] bucket, int index, E item)
        {
            var copy = (E[])bucket.Clone();
            copy[index] = item;
            return copy;
        }

        internal static E[] Without<E>(E[] bucket, int index)
        {
            var shrunk = new E[bucket.Length - 1];
            Array.Copy(bucket, 0, shrunk, 0, index);
            Array.Copy(bucket, index + 1, shrunk, index, bucket.Length - index - 1);
            return shrunk;
        }
    }

    public sealed class ImmutableDictionary<TKey, TValue> : IImmutableDictionary<TKey, TValue>, IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        public static readonly ImmutableDictionary<TKey, TValue> Empty =
            new ImmutableDictionary<TKey, TValue>(null, 0, EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default);

        internal readonly SortedNode<int, KeyValuePair<TKey, TValue>[]> Root;
        private readonly int _count;
        private readonly IEqualityComparer<TKey> _keyComparer;
        private readonly IEqualityComparer<TValue> _valueComparer;

        internal ImmutableDictionary(SortedNode<int, KeyValuePair<TKey, TValue>[]> root, int count, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            Root = root;
            _count = count;
            _keyComparer = keyComparer;
            _valueComparer = valueComparer;
        }

        public int Count => _count;
        public bool IsEmpty => _count == 0;
        public IEqualityComparer<TKey> KeyComparer => _keyComparer;
        public IEqualityComparer<TValue> ValueComparer => _valueComparer;

        internal ImmutableDictionary<TKey, TValue> With(SortedNode<int, KeyValuePair<TKey, TValue>[]> root, int count)
        {
            if (root == Root) return this;
            return new ImmutableDictionary<TKey, TValue>(root, count, _keyComparer, _valueComparer);
        }

        public TValue this[TKey key]
        {
            get
            {
                if (TryGetValue(key, out var value)) return value;
                throw Errors.KeyNotFound(key);
            }
        }

        public IEnumerable<TKey> Keys
        {
            get
            {
                var keys = new List<TKey>(_count);
                foreach (var pair in this) keys.Add(pair.Key);
                return keys;
            }
        }

        public IEnumerable<TValue> Values
        {
            get
            {
                var values = new List<TValue>(_count);
                foreach (var pair in this) values.Add(pair.Value);
                return values;
            }
        }

        internal int Hash(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return _keyComparer.GetHashCode(key);
        }

        internal int Find(KeyValuePair<TKey, TValue>[] bucket, TKey key)
        {
            for (int i = 0; i < bucket.Length; i++)
            {
                if (_keyComparer.Equals(bucket[i].Key, key)) return i;
            }
            return -1;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            var node = SortedNode<int, KeyValuePair<TKey, TValue>[]>.Find(Root, Hash(key), HashOrder.Instance);
            if (node != null)
            {
                int i = Find(node.Value, key);
                if (i >= 0)
                {
                    value = node.Value[i].Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        public bool TryGetKey(TKey equalKey, out TKey actualKey)
        {
            var node = SortedNode<int, KeyValuePair<TKey, TValue>[]>.Find(Root, Hash(equalKey), HashOrder.Instance);
            if (node != null)
            {
                int i = Find(node.Value, equalKey);
                if (i >= 0)
                {
                    actualKey = node.Value[i].Key;
                    return true;
                }
            }
            actualKey = equalKey;
            return false;
        }

        public bool ContainsKey(TKey key) => TryGetValue(key, out _);

        public bool Contains(KeyValuePair<TKey, TValue> pair)
            => TryGetValue(pair.Key, out var value) && _valueComparer.Equals(value, pair.Value);

        public bool ContainsValue(TValue value)
        {
            foreach (var pair in this)
            {
                if (_valueComparer.Equals(pair.Value, value)) return true;
            }
            return false;
        }

        /// <summary>
        /// Adds or replaces one key. <paramref name="overwrite"/> false is
        /// Add's rule: the same value is no change, a different one throws.
        /// </summary>
        internal static SortedNode<int, KeyValuePair<TKey, TValue>[]> Put(
            ImmutableDictionary<TKey, TValue> shape, SortedNode<int, KeyValuePair<TKey, TValue>[]> root,
            TKey key, TValue value, bool overwrite, ref int count)
        {
            int hash = shape.Hash(key);
            var node = SortedNode<int, KeyValuePair<TKey, TValue>[]>.Find(root, hash, HashOrder.Instance);
            KeyValuePair<TKey, TValue>[] bucket;
            if (node == null)
            {
                bucket = new[] { new KeyValuePair<TKey, TValue>(key, value) };
                count++;
            }
            else
            {
                int i = shape.Find(node.Value, key);
                if (i < 0)
                {
                    bucket = Buckets.With(node.Value, new KeyValuePair<TKey, TValue>(key, value));
                    count++;
                }
                else
                {
                    if (shape._valueComparer.Equals(node.Value[i].Value, value)) return root;
                    if (!overwrite) throw Errors.DuplicateKey(key);
                    bucket = Buckets.Replace(node.Value, i, new KeyValuePair<TKey, TValue>(node.Value[i].Key, value));
                }
            }
            return SortedNode<int, KeyValuePair<TKey, TValue>[]>.Set(root, hash, bucket, HashOrder.Instance);
        }

        internal static SortedNode<int, KeyValuePair<TKey, TValue>[]> Take(
            ImmutableDictionary<TKey, TValue> shape, SortedNode<int, KeyValuePair<TKey, TValue>[]> root, TKey key, ref int count)
        {
            int hash = shape.Hash(key);
            var node = SortedNode<int, KeyValuePair<TKey, TValue>[]>.Find(root, hash, HashOrder.Instance);
            if (node == null) return root;
            int i = shape.Find(node.Value, key);
            if (i < 0) return root;
            count--;
            if (node.Value.Length == 1) return SortedNode<int, KeyValuePair<TKey, TValue>[]>.Remove(root, hash, HashOrder.Instance);
            return SortedNode<int, KeyValuePair<TKey, TValue>[]>.Set(root, hash, Buckets.Without(node.Value, i), HashOrder.Instance);
        }

        public ImmutableDictionary<TKey, TValue> Add(TKey key, TValue value)
        {
            int count = _count;
            var root = Put(this, Root, key, value, false, ref count);
            return With(root, count);
        }

        public ImmutableDictionary<TKey, TValue> SetItem(TKey key, TValue value)
        {
            int count = _count;
            var root = Put(this, Root, key, value, true, ref count);
            return With(root, count);
        }

        public ImmutableDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => PutAll(pairs, false);
        public ImmutableDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => PutAll(items, true);

        private ImmutableDictionary<TKey, TValue> PutAll(IEnumerable<KeyValuePair<TKey, TValue>> pairs, bool overwrite)
        {
            if (pairs == null) throw new ArgumentNullException(overwrite ? "items" : nameof(pairs));
            int count = _count;
            var root = Root;
            foreach (var pair in pairs) root = Put(this, root, pair.Key, pair.Value, overwrite, ref count);
            return With(root, count);
        }

        public ImmutableDictionary<TKey, TValue> Remove(TKey key)
        {
            int count = _count;
            var root = Take(this, Root, key, ref count);
            return With(root, count);
        }

        public ImmutableDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            int count = _count;
            var root = Root;
            foreach (var key in keys) root = Take(this, root, key, ref count);
            return With(root, count);
        }

        public ImmutableDictionary<TKey, TValue> Clear()
            => _count == 0 ? this : new ImmutableDictionary<TKey, TValue>(null, 0, _keyComparer, _valueComparer);

        public ImmutableDictionary<TKey, TValue> WithComparers(IEqualityComparer<TKey> keyComparer)
            => WithComparers(keyComparer, _valueComparer);

        public ImmutableDictionary<TKey, TValue> WithComparers(IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            keyComparer = keyComparer ?? EqualityComparer<TKey>.Default;
            valueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
            if (keyComparer == _keyComparer)
            {
                if (valueComparer == _valueComparer) return this;
                return new ImmutableDictionary<TKey, TValue>(Root, _count, keyComparer, valueComparer);
            }
            var empty = new ImmutableDictionary<TKey, TValue>(null, 0, keyComparer, valueComparer);
            return empty.AddRange(this);
        }

        public Builder ToBuilder() => new Builder(this);

        public Enumerator GetEnumerator() => new Enumerator(Root);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => new Enumerator(Root);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Root);

        // ── the interfaces ─────────────────────────────────────────────────

        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => SetItems(items);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);

        TValue IDictionary<TKey, TValue>.this[TKey key]
        {
            get => this[key];
            set => throw Errors.ReadOnly();
        }

        ICollection<TKey> IDictionary<TKey, TValue>.Keys => new List<TKey>(Keys);
        ICollection<TValue> IDictionary<TKey, TValue>.Values => new List<TValue>(Values);
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
        void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => throw Errors.ReadOnly();
        bool IDictionary<TKey, TValue>.Remove(TKey key) => throw Errors.ReadOnly();
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => throw Errors.ReadOnly();
        void ICollection<KeyValuePair<TKey, TValue>>.Clear() => throw Errors.ReadOnly();
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => throw Errors.ReadOnly();

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            foreach (var pair in this) array[arrayIndex++] = pair;
        }

        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
        {
            private TreeWalk<int, KeyValuePair<TKey, TValue>[]> _walk;
            private KeyValuePair<TKey, TValue>[] _bucket;
            private int _index;

            internal Enumerator(SortedNode<int, KeyValuePair<TKey, TValue>[]> root)
            {
                _walk = new TreeWalk<int, KeyValuePair<TKey, TValue>[]>(root);
                _bucket = null;
                _index = -1;
            }

            public KeyValuePair<TKey, TValue> Current
            {
                get
                {
                    if (_bucket == null) throw new InvalidOperationException();
                    return _bucket[_index];
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (_bucket != null && _index + 1 < _bucket.Length)
                {
                    _index++;
                    return true;
                }
                if (_walk.MoveNext())
                {
                    _bucket = _walk.Current.Value;
                    _index = 0;
                    return true;
                }
                _bucket = null;
                return false;
            }

            public void Reset()
            {
                _walk.Reset();
                _bucket = null;
                _index = -1;
            }

            public void Dispose() { }
        }

        public sealed class Builder : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
        {
            private ImmutableDictionary<TKey, TValue> _current;

            internal Builder(ImmutableDictionary<TKey, TValue> map) { _current = map; }

            public int Count => _current.Count;
            bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

            public IEqualityComparer<TKey> KeyComparer
            {
                get => _current.KeyComparer;
                set => _current = _current.WithComparers(value, _current.ValueComparer);
            }

            public IEqualityComparer<TValue> ValueComparer
            {
                get => _current.ValueComparer;
                set => _current = _current.WithComparers(_current.KeyComparer, value);
            }

            public TValue this[TKey key]
            {
                get => _current[key];
                set => _current = _current.SetItem(key, value);
            }

            public IEnumerable<TKey> Keys => _current.Keys;
            public IEnumerable<TValue> Values => _current.Values;
            ICollection<TKey> IDictionary<TKey, TValue>.Keys => new List<TKey>(_current.Keys);
            ICollection<TValue> IDictionary<TKey, TValue>.Values => new List<TValue>(_current.Values);

            public ImmutableDictionary<TKey, TValue> ToImmutable() => _current;

            public void Add(TKey key, TValue value) => _current = _current.Add(key, value);
            public void Add(KeyValuePair<TKey, TValue> item) => _current = _current.Add(item.Key, item.Value);
            public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> items) => _current = _current.AddRange(items);
            public void Clear() => _current = _current.Clear();
            public void RemoveRange(IEnumerable<TKey> keys) => _current = _current.RemoveRange(keys);

            public bool Remove(TKey key)
            {
                var before = _current;
                _current = _current.Remove(key);
                return before != _current;
            }

            public bool Remove(KeyValuePair<TKey, TValue> item)
            {
                if (!_current.Contains(item)) return false;
                return Remove(item.Key);
            }

            public bool ContainsKey(TKey key) => _current.ContainsKey(key);
            public bool ContainsValue(TValue value) => _current.ContainsValue(value);
            public bool Contains(KeyValuePair<TKey, TValue> item) => _current.Contains(item);
            public bool TryGetValue(TKey key, out TValue value) => _current.TryGetValue(key, out value);
            public bool TryGetKey(TKey equalKey, out TKey actualKey) => _current.TryGetKey(equalKey, out actualKey);
            public TValue GetValueOrDefault(TKey key) => GetValueOrDefault(key, default);
            public TValue GetValueOrDefault(TKey key, TValue defaultValue) => _current.TryGetValue(key, out var value) ? value : defaultValue;

            void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
                => ((ICollection<KeyValuePair<TKey, TValue>>)_current).CopyTo(array, arrayIndex);

            public Enumerator GetEnumerator() => _current.GetEnumerator();
            IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => _current.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _current.GetEnumerator();
        }
    }

    public sealed class ImmutableHashSet<T> : IImmutableSet<T>, ISet<T>, IReadOnlySet<T>, IReadOnlyCollection<T>
    {
        public static readonly ImmutableHashSet<T> Empty = new ImmutableHashSet<T>(null, 0, EqualityComparer<T>.Default);

        internal readonly SortedNode<int, T[]> Root;
        private readonly int _count;
        private readonly IEqualityComparer<T> _comparer;

        internal ImmutableHashSet(SortedNode<int, T[]> root, int count, IEqualityComparer<T> comparer)
        {
            Root = root;
            _count = count;
            _comparer = comparer;
        }

        public int Count => _count;
        public bool IsEmpty => _count == 0;
        public IEqualityComparer<T> KeyComparer => _comparer;

        private ImmutableHashSet<T> With(SortedNode<int, T[]> root, int count)
            => root == Root ? this : new ImmutableHashSet<T>(root, count, _comparer);

        private int Hash(T item) => item == null ? 0 : _comparer.GetHashCode(item);

        private int Find(T[] bucket, T item)
        {
            for (int i = 0; i < bucket.Length; i++)
            {
                if (_comparer.Equals(bucket[i], item)) return i;
            }
            return -1;
        }

        private SortedNode<int, T[]> Put(SortedNode<int, T[]> root, T item, ref int count)
        {
            int hash = Hash(item);
            var node = SortedNode<int, T[]>.Find(root, hash, HashOrder.Instance);
            T[] bucket;
            if (node == null) bucket = new[] { item };
            else if (Find(node.Value, item) >= 0) return root;
            else bucket = Buckets.With(node.Value, item);
            count++;
            return SortedNode<int, T[]>.Set(root, hash, bucket, HashOrder.Instance);
        }

        private SortedNode<int, T[]> Take(SortedNode<int, T[]> root, T item, ref int count)
        {
            int hash = Hash(item);
            var node = SortedNode<int, T[]>.Find(root, hash, HashOrder.Instance);
            if (node == null) return root;
            int i = Find(node.Value, item);
            if (i < 0) return root;
            count--;
            if (node.Value.Length == 1) return SortedNode<int, T[]>.Remove(root, hash, HashOrder.Instance);
            return SortedNode<int, T[]>.Set(root, hash, Buckets.Without(node.Value, i), HashOrder.Instance);
        }

        public bool Contains(T item)
        {
            var node = SortedNode<int, T[]>.Find(Root, Hash(item), HashOrder.Instance);
            return node != null && Find(node.Value, item) >= 0;
        }

        public bool TryGetValue(T equalValue, out T actualValue)
        {
            var node = SortedNode<int, T[]>.Find(Root, Hash(equalValue), HashOrder.Instance);
            if (node != null)
            {
                int i = Find(node.Value, equalValue);
                if (i >= 0)
                {
                    actualValue = node.Value[i];
                    return true;
                }
            }
            actualValue = equalValue;
            return false;
        }

        public ImmutableHashSet<T> Add(T item)
        {
            int count = _count;
            return With(Put(Root, item, ref count), count);
        }

        public ImmutableHashSet<T> Remove(T item)
        {
            int count = _count;
            return With(Take(Root, item, ref count), count);
        }

        public ImmutableHashSet<T> Clear() => _count == 0 ? this : new ImmutableHashSet<T>(null, 0, _comparer);

        public ImmutableHashSet<T> Union(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            int count = _count;
            var root = Root;
            foreach (var item in other) root = Put(root, item, ref count);
            return With(root, count);
        }

        public ImmutableHashSet<T> Except(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            int count = _count;
            var root = Root;
            foreach (var item in other) root = Take(root, item, ref count);
            return With(root, count);
        }

        public ImmutableHashSet<T> Intersect(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            int count = 0;
            SortedNode<int, T[]> root = null;
            foreach (var item in other)
            {
                if (Contains(item)) root = Put(root, item, ref count);
            }
            return new ImmutableHashSet<T>(root, count, _comparer);
        }

        public ImmutableHashSet<T> SymmetricExcept(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            var otherSet = new ImmutableHashSet<T>(null, 0, _comparer).Union(other);
            int count = 0;
            SortedNode<int, T[]> root = null;
            foreach (var item in this)
            {
                if (!otherSet.Contains(item)) root = Put(root, item, ref count);
            }
            foreach (var item in otherSet)
            {
                if (!Contains(item)) root = Put(root, item, ref count);
            }
            return new ImmutableHashSet<T>(root, count, _comparer);
        }

        public ImmutableHashSet<T> WithComparer(IEqualityComparer<T> equalityComparer)
        {
            equalityComparer = equalityComparer ?? EqualityComparer<T>.Default;
            if (equalityComparer == _comparer) return this;
            return new ImmutableHashSet<T>(null, 0, equalityComparer).Union(this);
        }

        public bool SetEquals(IEnumerable<T> other) => SetLogic.SetEquals(this, other, _comparer);
        public bool IsSubsetOf(IEnumerable<T> other) => SetLogic.IsSubsetOf(this, other, _comparer);
        public bool IsProperSubsetOf(IEnumerable<T> other) => SetLogic.IsProperSubsetOf(this, other, _comparer);
        public bool IsSupersetOf(IEnumerable<T> other) => SetLogic.IsSupersetOf(this, other);
        public bool IsProperSupersetOf(IEnumerable<T> other) => SetLogic.IsProperSupersetOf(this, other, _comparer);
        public bool Overlaps(IEnumerable<T> other) => SetLogic.Overlaps(this, other);

        public Builder ToBuilder() => new Builder(this);

        public Enumerator GetEnumerator() => new Enumerator(Root);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(Root);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Root);

        // ── the interfaces ─────────────────────────────────────────────────

        IImmutableSet<T> IImmutableSet<T>.Clear() => Clear();
        IImmutableSet<T> IImmutableSet<T>.Add(T value) => Add(value);
        IImmutableSet<T> IImmutableSet<T>.Remove(T value) => Remove(value);
        IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) => Intersect(other);
        IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) => Except(other);
        IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) => SymmetricExcept(other);
        IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) => Union(other);

        bool ICollection<T>.IsReadOnly => true;
        bool ISet<T>.Add(T item) => throw Errors.ReadOnly();
        void ISet<T>.ExceptWith(IEnumerable<T> other) => throw Errors.ReadOnly();
        void ISet<T>.IntersectWith(IEnumerable<T> other) => throw Errors.ReadOnly();
        void ISet<T>.SymmetricExceptWith(IEnumerable<T> other) => throw Errors.ReadOnly();
        void ISet<T>.UnionWith(IEnumerable<T> other) => throw Errors.ReadOnly();
        void ICollection<T>.Add(T item) => throw Errors.ReadOnly();
        void ICollection<T>.Clear() => throw Errors.ReadOnly();
        bool ICollection<T>.Remove(T item) => throw Errors.ReadOnly();

        void ICollection<T>.CopyTo(T[] array, int arrayIndex)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            foreach (var item in this) array[arrayIndex++] = item;
        }

        public struct Enumerator : IEnumerator<T>
        {
            private TreeWalk<int, T[]> _walk;
            private T[] _bucket;
            private int _index;

            internal Enumerator(SortedNode<int, T[]> root)
            {
                _walk = new TreeWalk<int, T[]>(root);
                _bucket = null;
                _index = -1;
            }

            public T Current
            {
                get
                {
                    if (_bucket == null) throw new InvalidOperationException();
                    return _bucket[_index];
                }
            }

            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                if (_bucket != null && _index + 1 < _bucket.Length)
                {
                    _index++;
                    return true;
                }
                if (_walk.MoveNext())
                {
                    _bucket = _walk.Current.Value;
                    _index = 0;
                    return true;
                }
                _bucket = null;
                return false;
            }

            public void Reset()
            {
                _walk.Reset();
                _bucket = null;
                _index = -1;
            }

            public void Dispose() { }
        }

        public sealed class Builder : ISet<T>, IReadOnlyCollection<T>
        {
            private ImmutableHashSet<T> _current;

            internal Builder(ImmutableHashSet<T> set) { _current = set; }

            public int Count => _current.Count;
            bool ICollection<T>.IsReadOnly => false;

            public IEqualityComparer<T> KeyComparer
            {
                get => _current.KeyComparer;
                set => _current = _current.WithComparer(value);
            }

            public ImmutableHashSet<T> ToImmutable() => _current;

            public bool Add(T item)
            {
                var before = _current;
                _current = _current.Add(item);
                return before != _current;
            }

            void ICollection<T>.Add(T item) => Add(item);

            public bool Remove(T item)
            {
                var before = _current;
                _current = _current.Remove(item);
                return before != _current;
            }

            public void Clear() => _current = _current.Clear();
            public bool Contains(T item) => _current.Contains(item);
            public bool TryGetValue(T equalValue, out T actualValue) => _current.TryGetValue(equalValue, out actualValue);
            public void UnionWith(IEnumerable<T> other) => _current = _current.Union(other);
            public void ExceptWith(IEnumerable<T> other) => _current = _current.Except(other);
            public void IntersectWith(IEnumerable<T> other) => _current = _current.Intersect(other);
            public void SymmetricExceptWith(IEnumerable<T> other) => _current = _current.SymmetricExcept(other);
            public bool SetEquals(IEnumerable<T> other) => _current.SetEquals(other);
            public bool IsSubsetOf(IEnumerable<T> other) => _current.IsSubsetOf(other);
            public bool IsProperSubsetOf(IEnumerable<T> other) => _current.IsProperSubsetOf(other);
            public bool IsSupersetOf(IEnumerable<T> other) => _current.IsSupersetOf(other);
            public bool IsProperSupersetOf(IEnumerable<T> other) => _current.IsProperSupersetOf(other);
            public bool Overlaps(IEnumerable<T> other) => _current.Overlaps(other);

            void ICollection<T>.CopyTo(T[] array, int arrayIndex) => ((ICollection<T>)_current).CopyTo(array, arrayIndex);

            public Enumerator GetEnumerator() => _current.GetEnumerator();
            IEnumerator<T> IEnumerable<T>.GetEnumerator() => _current.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _current.GetEnumerator();
        }
    }

    public static class ImmutableDictionary
    {
        public static ImmutableDictionary<TKey, TValue> Create<TKey, TValue>() => ImmutableDictionary<TKey, TValue>.Empty;
        public static ImmutableDictionary<TKey, TValue> Create<TKey, TValue>(IEqualityComparer<TKey> keyComparer) => ImmutableDictionary<TKey, TValue>.Empty.WithComparers(keyComparer);
        public static ImmutableDictionary<TKey, TValue> Create<TKey, TValue>(IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer) => ImmutableDictionary<TKey, TValue>.Empty.WithComparers(keyComparer, valueComparer);

        public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> items)
            => ImmutableDictionary<TKey, TValue>.Empty.AddRange(items);

        public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(IEqualityComparer<TKey> keyComparer, IEnumerable<KeyValuePair<TKey, TValue>> items)
            => Create<TKey, TValue>(keyComparer).AddRange(items);

        public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer, IEnumerable<KeyValuePair<TKey, TValue>> items)
            => Create(keyComparer, valueComparer).AddRange(items);

        public static ImmutableDictionary<TKey, TValue> CreateRangeWithOverwrite<TKey, TValue>(ReadOnlySpan<KeyValuePair<TKey, TValue>> items)
            => CreateRangeWithOverwrite(null, items);

        public static ImmutableDictionary<TKey, TValue> CreateRangeWithOverwrite<TKey, TValue>(IEqualityComparer<TKey> keyComparer, ReadOnlySpan<KeyValuePair<TKey, TValue>> items)
        {
            var result = Create<TKey, TValue>(keyComparer);
            for (int i = 0; i < items.Length; i++) result = result.SetItem(items[i].Key, items[i].Value);
            return result;
        }

        public static ImmutableDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>() => Create<TKey, TValue>().ToBuilder();
        public static ImmutableDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(IEqualityComparer<TKey> keyComparer) => Create<TKey, TValue>(keyComparer).ToBuilder();
        public static ImmutableDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer) => Create(keyComparer, valueComparer).ToBuilder();

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source)
            => ToImmutableDictionary(source, null, null);

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey> keyComparer)
            => ToImmutableDictionary(source, keyComparer, null);

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source is ImmutableDictionary<TKey, TValue> existing) return existing.WithComparers(keyComparer, valueComparer);
            return Create(keyComparer, valueComparer).AddRange(source);
        }

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(this ImmutableDictionary<TKey, TValue>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.ToImmutable();
        }

        public static ImmutableDictionary<TKey, TSource> ToImmutableDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector)
            => ToImmutableDictionary(source, keySelector, v => v, null, null);

        public static ImmutableDictionary<TKey, TSource> ToImmutableDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey> keyComparer)
            => ToImmutableDictionary(source, keySelector, v => v, keyComparer, null);

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector)
            => ToImmutableDictionary(source, keySelector, elementSelector, null, null);

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector, IEqualityComparer<TKey> keyComparer)
            => ToImmutableDictionary(source, keySelector, elementSelector, keyComparer, null);

        public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector, IEqualityComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            if (elementSelector == null) throw new ArgumentNullException(nameof(elementSelector));
            var result = Create(keyComparer, valueComparer);
            foreach (var item in source) result = result.Add(keySelector(item), elementSelector(item));
            return result;
        }

        public static bool Contains<TKey, TValue>(this IImmutableDictionary<TKey, TValue> map, TKey key, TValue value)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            return map.Contains(new KeyValuePair<TKey, TValue>(key, value));
        }

        public static TValue GetValueOrDefault<TKey, TValue>(this IImmutableDictionary<TKey, TValue> dictionary, TKey key)
            => GetValueOrDefault(dictionary, key, default);

        public static TValue GetValueOrDefault<TKey, TValue>(this IImmutableDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue)
        {
            if (dictionary == null) throw new ArgumentNullException(nameof(dictionary));
            return dictionary.TryGetValue(key, out var value) ? value : defaultValue;
        }
    }

    public static class ImmutableHashSet
    {
        public static ImmutableHashSet<T> Create<T>() => ImmutableHashSet<T>.Empty;
        public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T> equalityComparer) => ImmutableHashSet<T>.Empty.WithComparer(equalityComparer);
        public static ImmutableHashSet<T> Create<T>(T item) => ImmutableHashSet<T>.Empty.Add(item);
        public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T> equalityComparer, T item) => Create(equalityComparer).Add(item);
        public static ImmutableHashSet<T> Create<T>(params T[] items) => ImmutableHashSet<T>.Empty.Union(items);
        public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T> equalityComparer, params T[] items) => Create(equalityComparer).Union(items);

        public static ImmutableHashSet<T> Create<T>(ReadOnlySpan<T> items) => Create(null, items);

        public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T> equalityComparer, ReadOnlySpan<T> items)
        {
            var result = Create(equalityComparer);
            for (int i = 0; i < items.Length; i++) result = result.Add(items[i]);
            return result;
        }

        public static ImmutableHashSet<T> CreateRange<T>(IEnumerable<T> items) => ImmutableHashSet<T>.Empty.Union(items);
        public static ImmutableHashSet<T> CreateRange<T>(IEqualityComparer<T> equalityComparer, IEnumerable<T> items) => Create(equalityComparer).Union(items);

        public static ImmutableHashSet<T>.Builder CreateBuilder<T>() => Create<T>().ToBuilder();
        public static ImmutableHashSet<T>.Builder CreateBuilder<T>(IEqualityComparer<T> equalityComparer) => Create(equalityComparer).ToBuilder();

        public static ImmutableHashSet<TSource> ToImmutableHashSet<TSource>(this IEnumerable<TSource> source) => ToImmutableHashSet(source, null);

        public static ImmutableHashSet<TSource> ToImmutableHashSet<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource> equalityComparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source is ImmutableHashSet<TSource> existing) return existing.WithComparer(equalityComparer);
            return Create(equalityComparer).Union(source);
        }

        public static ImmutableHashSet<TSource> ToImmutableHashSet<TSource>(this ImmutableHashSet<TSource>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.ToImmutable();
        }
    }
}
