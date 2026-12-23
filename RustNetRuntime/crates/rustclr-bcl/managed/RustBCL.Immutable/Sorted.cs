using System.Collections.Generic;

namespace System.Collections.Immutable
{
    public sealed class ImmutableSortedDictionary<TKey, TValue> : IImmutableDictionary<TKey, TValue>, IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        public static readonly ImmutableSortedDictionary<TKey, TValue> Empty =
            new ImmutableSortedDictionary<TKey, TValue>(null, Comparer<TKey>.Default, EqualityComparer<TValue>.Default);

        internal readonly SortedNode<TKey, TValue> Root;
        private readonly IComparer<TKey> _keyComparer;
        private readonly IEqualityComparer<TValue> _valueComparer;

        internal ImmutableSortedDictionary(SortedNode<TKey, TValue> root, IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            Root = root;
            _keyComparer = keyComparer;
            _valueComparer = valueComparer;
        }

        public int Count => SortedNode<TKey, TValue>.C(Root);
        public bool IsEmpty => Root == null;
        public IComparer<TKey> KeyComparer => _keyComparer;
        public IEqualityComparer<TValue> ValueComparer => _valueComparer;

        private ImmutableSortedDictionary<TKey, TValue> With(SortedNode<TKey, TValue> root)
            => root == Root ? this : new ImmutableSortedDictionary<TKey, TValue>(root, _keyComparer, _valueComparer);

        private SortedNode<TKey, TValue> Node(TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            return SortedNode<TKey, TValue>.Find(Root, key, _keyComparer);
        }

        public TValue this[TKey key]
        {
            get
            {
                var node = Node(key);
                if (node == null) throw Errors.KeyNotFound(key);
                return node.Value;
            }
        }

        public ref readonly TValue ValueRef(TKey key)
        {
            var node = Node(key);
            if (node == null) throw Errors.KeyNotFound(key);
            return ref node.Value;
        }

        public IEnumerable<TKey> Keys
        {
            get
            {
                var keys = new List<TKey>(Count);
                foreach (var node in SortedNode<TKey, TValue>.InOrder(Root, false)) keys.Add(node.Key);
                return keys;
            }
        }

        public IEnumerable<TValue> Values
        {
            get
            {
                var values = new List<TValue>(Count);
                foreach (var node in SortedNode<TKey, TValue>.InOrder(Root, false)) values.Add(node.Value);
                return values;
            }
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            var node = Node(key);
            value = node == null ? default : node.Value;
            return node != null;
        }

        public bool TryGetKey(TKey equalKey, out TKey actualKey)
        {
            var node = Node(equalKey);
            actualKey = node == null ? equalKey : node.Key;
            return node != null;
        }

        public bool ContainsKey(TKey key) => Node(key) != null;

        public bool Contains(KeyValuePair<TKey, TValue> pair)
        {
            var node = Node(pair.Key);
            return node != null && _valueComparer.Equals(node.Value, pair.Value);
        }

        public bool ContainsValue(TValue value)
        {
            foreach (var node in SortedNode<TKey, TValue>.InOrder(Root, false))
            {
                if (_valueComparer.Equals(node.Value, value)) return true;
            }
            return false;
        }

        private SortedNode<TKey, TValue> Put(SortedNode<TKey, TValue> root, TKey key, TValue value, bool overwrite)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            var existing = SortedNode<TKey, TValue>.Find(root, key, _keyComparer);
            if (existing != null)
            {
                if (_valueComparer.Equals(existing.Value, value)) return root;
                if (!overwrite) throw Errors.DuplicateKey(key);
            }
            return SortedNode<TKey, TValue>.Set(root, key, value, _keyComparer);
        }

        private SortedNode<TKey, TValue> Take(SortedNode<TKey, TValue> root, TKey key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (SortedNode<TKey, TValue>.Find(root, key, _keyComparer) == null) return root;
            return SortedNode<TKey, TValue>.Remove(root, key, _keyComparer);
        }

        public ImmutableSortedDictionary<TKey, TValue> Add(TKey key, TValue value) => With(Put(Root, key, value, false));
        public ImmutableSortedDictionary<TKey, TValue> SetItem(TKey key, TValue value) => With(Put(Root, key, value, true));

        public ImmutableSortedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var root = Root;
            foreach (var pair in items) root = Put(root, pair.Key, pair.Value, false);
            return With(root);
        }

        public ImmutableSortedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var root = Root;
            foreach (var pair in items) root = Put(root, pair.Key, pair.Value, true);
            return With(root);
        }

        public ImmutableSortedDictionary<TKey, TValue> Remove(TKey value) => With(Take(Root, value));

        public ImmutableSortedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            var root = Root;
            foreach (var key in keys) root = Take(root, key);
            return With(root);
        }

        public ImmutableSortedDictionary<TKey, TValue> Clear()
            => Root == null ? this : new ImmutableSortedDictionary<TKey, TValue>(null, _keyComparer, _valueComparer);

        public ImmutableSortedDictionary<TKey, TValue> WithComparers(IComparer<TKey> keyComparer) => WithComparers(keyComparer, _valueComparer);

        public ImmutableSortedDictionary<TKey, TValue> WithComparers(IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            keyComparer = keyComparer ?? Comparer<TKey>.Default;
            valueComparer = valueComparer ?? EqualityComparer<TValue>.Default;
            if (keyComparer == _keyComparer)
            {
                if (valueComparer == _valueComparer) return this;
                return new ImmutableSortedDictionary<TKey, TValue>(Root, keyComparer, valueComparer);
            }
            return new ImmutableSortedDictionary<TKey, TValue>(null, keyComparer, valueComparer).AddRange(this);
        }

        public Builder ToBuilder() => new Builder(this);

        public Enumerator GetEnumerator() => new Enumerator(Root);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => new Enumerator(Root);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Root);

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
            private TreeWalk<TKey, TValue> _walk;

            internal Enumerator(SortedNode<TKey, TValue> root) { _walk = new TreeWalk<TKey, TValue>(root); }

            public KeyValuePair<TKey, TValue> Current
            {
                get
                {
                    var node = _walk.Current;
                    if (node == null) throw new InvalidOperationException();
                    return new KeyValuePair<TKey, TValue>(node.Key, node.Value);
                }
            }

            object IEnumerator.Current => Current;
            public bool MoveNext() => _walk.MoveNext();
            public void Reset() => _walk.Reset();
            public void Dispose() { }
        }

        public sealed class Builder : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
        {
            private ImmutableSortedDictionary<TKey, TValue> _current;

            internal Builder(ImmutableSortedDictionary<TKey, TValue> map) { _current = map; }

            public int Count => _current.Count;
            bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

            public IComparer<TKey> KeyComparer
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

            public ref readonly TValue ValueRef(TKey key) => ref _current.ValueRef(key);

            public IEnumerable<TKey> Keys => _current.Keys;
            public IEnumerable<TValue> Values => _current.Values;
            ICollection<TKey> IDictionary<TKey, TValue>.Keys => new List<TKey>(_current.Keys);
            ICollection<TValue> IDictionary<TKey, TValue>.Values => new List<TValue>(_current.Values);

            public ImmutableSortedDictionary<TKey, TValue> ToImmutable() => _current;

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

            public bool Remove(KeyValuePair<TKey, TValue> item) => _current.Contains(item) && Remove(item.Key);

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

    public sealed class ImmutableSortedSet<T> : IImmutableSet<T>, ISet<T>, IReadOnlySet<T>, IList<T>, IReadOnlyList<T>
    {
        public static readonly ImmutableSortedSet<T> Empty = new ImmutableSortedSet<T>(null, Comparer<T>.Default);

        internal readonly SortedNode<T, bool> Root;
        private readonly IComparer<T> _comparer;

        internal ImmutableSortedSet(SortedNode<T, bool> root, IComparer<T> comparer)
        {
            Root = root;
            _comparer = comparer;
        }

        public int Count => SortedNode<T, bool>.C(Root);
        public bool IsEmpty => Root == null;
        public IComparer<T> KeyComparer => _comparer;

        private ImmutableSortedSet<T> With(SortedNode<T, bool> root)
            => root == Root ? this : new ImmutableSortedSet<T>(root, _comparer);

        public T this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
                return SortedNode<T, bool>.At(Root, index).Key;
            }
        }

        public ref readonly T ItemRef(int index)
        {
            if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
            return ref SortedNode<T, bool>.At(Root, index).Key;
        }

        public T Min
        {
            get
            {
                if (Root == null) return default;
                var node = Root;
                while (node.Left != null) node = node.Left;
                return node.Key;
            }
        }

        public T Max
        {
            get
            {
                if (Root == null) return default;
                var node = Root;
                while (node.Right != null) node = node.Right;
                return node.Key;
            }
        }

        public int IndexOf(T item) => SortedNode<T, bool>.IndexOf(Root, item, _comparer);

        public bool Contains(T value) => SortedNode<T, bool>.Find(Root, value, _comparer) != null;

        public bool TryGetValue(T equalValue, out T actualValue)
        {
            var node = SortedNode<T, bool>.Find(Root, equalValue, _comparer);
            actualValue = node == null ? equalValue : node.Key;
            return node != null;
        }

        private SortedNode<T, bool> Put(SortedNode<T, bool> root, T value)
            => SortedNode<T, bool>.Find(root, value, _comparer) != null ? root : SortedNode<T, bool>.Set(root, value, true, _comparer);

        private SortedNode<T, bool> Take(SortedNode<T, bool> root, T value)
            => SortedNode<T, bool>.Find(root, value, _comparer) == null ? root : SortedNode<T, bool>.Remove(root, value, _comparer);

        public ImmutableSortedSet<T> Add(T value) => With(Put(Root, value));
        public ImmutableSortedSet<T> Remove(T value) => With(Take(Root, value));
        public ImmutableSortedSet<T> Clear() => Root == null ? this : new ImmutableSortedSet<T>(null, _comparer);

        public ImmutableSortedSet<T> Union(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            var root = Root;
            foreach (var item in other) root = Put(root, item);
            return With(root);
        }

        public ImmutableSortedSet<T> Except(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            var root = Root;
            foreach (var item in other) root = Take(root, item);
            return With(root);
        }

        public ImmutableSortedSet<T> Intersect(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            SortedNode<T, bool> root = null;
            foreach (var item in other)
            {
                if (Contains(item)) root = Put(root, item);
            }
            return new ImmutableSortedSet<T>(root, _comparer);
        }

        public ImmutableSortedSet<T> SymmetricExcept(IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            var otherSet = new ImmutableSortedSet<T>(null, _comparer).Union(other);
            SortedNode<T, bool> root = null;
            foreach (var item in this)
            {
                if (!otherSet.Contains(item)) root = Put(root, item);
            }
            foreach (var item in otherSet)
            {
                if (!Contains(item)) root = Put(root, item);
            }
            return new ImmutableSortedSet<T>(root, _comparer);
        }

        public ImmutableSortedSet<T> WithComparer(IComparer<T> comparer)
        {
            comparer = comparer ?? Comparer<T>.Default;
            if (comparer == _comparer) return this;
            return new ImmutableSortedSet<T>(null, comparer).Union(this);
        }

        public IEnumerable<T> Reverse()
        {
            var result = new List<T>(Count);
            foreach (var node in SortedNode<T, bool>.InOrder(Root, true)) result.Add(node.Key);
            return result;
        }

        public bool SetEquals(IEnumerable<T> other) => SetLogic.SetEquals(this, other, new OrderEquality<T>(_comparer));
        public bool IsSubsetOf(IEnumerable<T> other) => SetLogic.IsSubsetOf(this, other, new OrderEquality<T>(_comparer));
        public bool IsProperSubsetOf(IEnumerable<T> other) => SetLogic.IsProperSubsetOf(this, other, new OrderEquality<T>(_comparer));
        public bool IsSupersetOf(IEnumerable<T> other) => SetLogic.IsSupersetOf(this, other);
        public bool IsProperSupersetOf(IEnumerable<T> other) => SetLogic.IsProperSupersetOf(this, other, new OrderEquality<T>(_comparer));
        public bool Overlaps(IEnumerable<T> other) => SetLogic.Overlaps(this, other);

        public Builder ToBuilder() => new Builder(this);

        public Enumerator GetEnumerator() => new Enumerator(Root);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(Root);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Root);

        IImmutableSet<T> IImmutableSet<T>.Clear() => Clear();
        IImmutableSet<T> IImmutableSet<T>.Add(T value) => Add(value);
        IImmutableSet<T> IImmutableSet<T>.Remove(T value) => Remove(value);
        IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) => Intersect(other);
        IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) => Except(other);
        IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) => SymmetricExcept(other);
        IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) => Union(other);

        T IList<T>.this[int index]
        {
            get => this[index];
            set => throw Errors.ReadOnly();
        }

        bool ICollection<T>.IsReadOnly => true;
        void IList<T>.Insert(int index, T item) => throw Errors.ReadOnly();
        void IList<T>.RemoveAt(int index) => throw Errors.ReadOnly();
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
            private TreeWalk<T, bool> _walk;

            internal Enumerator(SortedNode<T, bool> root) { _walk = new TreeWalk<T, bool>(root); }

            public T Current
            {
                get
                {
                    var node = _walk.Current;
                    if (node == null) throw new InvalidOperationException();
                    return node.Key;
                }
            }

            object IEnumerator.Current => Current;
            public bool MoveNext() => _walk.MoveNext();
            public void Reset() => _walk.Reset();
            public void Dispose() { }
        }

        public sealed class Builder : ISet<T>, IReadOnlyCollection<T>
        {
            private ImmutableSortedSet<T> _current;

            internal Builder(ImmutableSortedSet<T> set) { _current = set; }

            public int Count => _current.Count;
            bool ICollection<T>.IsReadOnly => false;
            public T this[int index] => _current[index];
            public ref readonly T ItemRef(int index) => ref _current.ItemRef(index);
            public T Min => _current.Min;
            public T Max => _current.Max;

            public IComparer<T> KeyComparer
            {
                get => _current.KeyComparer;
                set => _current = _current.WithComparer(value);
            }

            public ImmutableSortedSet<T> ToImmutable() => _current;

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
            public int IndexOf(T item) => _current.IndexOf(item);
            public bool TryGetValue(T equalValue, out T actualValue) => _current.TryGetValue(equalValue, out actualValue);
            public IEnumerable<T> Reverse() => _current.Reverse();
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

    public static class ImmutableSortedDictionary
    {
        public static ImmutableSortedDictionary<TKey, TValue> Create<TKey, TValue>() => ImmutableSortedDictionary<TKey, TValue>.Empty;
        public static ImmutableSortedDictionary<TKey, TValue> Create<TKey, TValue>(IComparer<TKey> keyComparer) => ImmutableSortedDictionary<TKey, TValue>.Empty.WithComparers(keyComparer);
        public static ImmutableSortedDictionary<TKey, TValue> Create<TKey, TValue>(IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer) => ImmutableSortedDictionary<TKey, TValue>.Empty.WithComparers(keyComparer, valueComparer);

        public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> items) => Create<TKey, TValue>().AddRange(items);
        public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(IComparer<TKey> keyComparer, IEnumerable<KeyValuePair<TKey, TValue>> items) => Create<TKey, TValue>(keyComparer).AddRange(items);
        public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer, IEnumerable<KeyValuePair<TKey, TValue>> items) => Create(keyComparer, valueComparer).AddRange(items);

        public static ImmutableSortedDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>() => Create<TKey, TValue>().ToBuilder();
        public static ImmutableSortedDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(IComparer<TKey> keyComparer) => Create<TKey, TValue>(keyComparer).ToBuilder();
        public static ImmutableSortedDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer) => Create(keyComparer, valueComparer).ToBuilder();

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) => ToImmutableSortedDictionary(source, null, null);
        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source, IComparer<TKey> keyComparer) => ToImmutableSortedDictionary(source, keyComparer, null);

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source, IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source is ImmutableSortedDictionary<TKey, TValue> existing) return existing.WithComparers(keyComparer, valueComparer);
            return Create(keyComparer, valueComparer).AddRange(source);
        }

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(this ImmutableSortedDictionary<TKey, TValue>.Builder source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return source.ToImmutable();
        }

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector)
            => ToImmutableSortedDictionary(source, keySelector, elementSelector, null, null);

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector, IComparer<TKey> keyComparer)
            => ToImmutableSortedDictionary(source, keySelector, elementSelector, keyComparer, null);

        public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TSource, TKey, TValue>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector, IComparer<TKey> keyComparer, IEqualityComparer<TValue> valueComparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            if (elementSelector == null) throw new ArgumentNullException(nameof(elementSelector));
            var result = Create(keyComparer, valueComparer);
            foreach (var item in source) result = result.Add(keySelector(item), elementSelector(item));
            return result;
        }
    }

    public static class ImmutableSortedSet
    {
        public static ImmutableSortedSet<T> Create<T>() => ImmutableSortedSet<T>.Empty;
        public static ImmutableSortedSet<T> Create<T>(IComparer<T> comparer) => ImmutableSortedSet<T>.Empty.WithComparer(comparer);
        public static ImmutableSortedSet<T> Create<T>(T item) => ImmutableSortedSet<T>.Empty.Add(item);
        public static ImmutableSortedSet<T> Create<T>(IComparer<T> comparer, T item) => Create(comparer).Add(item);
        public static ImmutableSortedSet<T> Create<T>(params T[] items) => ImmutableSortedSet<T>.Empty.Union(items);
        public static ImmutableSortedSet<T> Create<T>(IComparer<T> comparer, params T[] items) => Create(comparer).Union(items);
        public static ImmutableSortedSet<T> Create<T>(ReadOnlySpan<T> items) => Create(null, items);

        public static ImmutableSortedSet<T> Create<T>(IComparer<T> comparer, ReadOnlySpan<T> items)
        {
            var result = Create(comparer);
            for (int i = 0; i < items.Length; i++) result = result.Add(items[i]);
            return result;
        }

        public static ImmutableSortedSet<T> CreateRange<T>(IEnumerable<T> items) => ImmutableSortedSet<T>.Empty.Union(items);
        public static ImmutableSortedSet<T> CreateRange<T>(IComparer<T> comparer, IEnumerable<T> items) => Create(comparer).Union(items);

        public static ImmutableSortedSet<T>.Builder CreateBuilder<T>() => Create<T>().ToBuilder();
        public static ImmutableSortedSet<T>.Builder CreateBuilder<T>(IComparer<T> comparer) => Create(comparer).ToBuilder();

        public static ImmutableSortedSet<TSource> ToImmutableSortedSet<TSource>(this IEnumerable<TSource> source) => ToImmutableSortedSet(source, null);

        public static ImmutableSortedSet<TSource> ToImmutableSortedSet<TSource>(this IEnumerable<TSource> source, IComparer<TSource> comparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source is ImmutableSortedSet<TSource> existing) return existing.WithComparer(comparer);
            return Create(comparer).Union(source);
        }

        public static ImmutableSortedSet<TSource> ToImmutableSortedSet<TSource>(this ImmutableSortedSet<TSource>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.ToImmutable();
        }
    }
}
