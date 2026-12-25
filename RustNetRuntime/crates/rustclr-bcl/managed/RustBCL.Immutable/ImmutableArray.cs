using System.Collections.Generic;

namespace System.Collections.Immutable
{
    /// <summary>
    /// An array that cannot change: a struct around one <c>T[]</c> that no
    /// one else holds. <c>default(ImmutableArray&lt;T&gt;)</c> wraps no array at
    /// all, and almost everything on it throws <see cref="NullReferenceException"/>,
    /// as on .NET.
    /// </summary>
    public struct ImmutableArray<T> : IImmutableList<T>, IList<T>, IReadOnlyList<T>, IEquatable<ImmutableArray<T>>
    {
        public static readonly ImmutableArray<T> Empty = new ImmutableArray<T>(new T[0]);

        internal T[] array;

        internal ImmutableArray(T[] items) { array = items; }

        public T this[int index] => array[index];

        public ref readonly T ItemRef(int index) => ref array[index];

        public int Length => array.Length;
        public bool IsEmpty => array.Length == 0;
        public bool IsDefault => array == null;
        public bool IsDefaultOrEmpty => array == null || array.Length == 0;

        int ICollection<T>.Count => array.Length;
        int IReadOnlyCollection<T>.Count => array.Length;
        bool ICollection<T>.IsReadOnly => true;

        T IList<T>.this[int index]
        {
            get => array[index];
            set => throw Errors.ReadOnly();
        }

        public static bool operator ==(ImmutableArray<T> left, ImmutableArray<T> right) => left.array == right.array;
        public static bool operator !=(ImmutableArray<T> left, ImmutableArray<T> right) => left.array != right.array;
        public static bool operator ==(ImmutableArray<T>? left, ImmutableArray<T>? right) => left.GetValueOrDefault().array == right.GetValueOrDefault().array;
        public static bool operator !=(ImmutableArray<T>? left, ImmutableArray<T>? right) => left.GetValueOrDefault().array != right.GetValueOrDefault().array;

        public bool Equals(ImmutableArray<T> other) => array == other.array;
        public override bool Equals(object obj) => obj is ImmutableArray<T> other && array == other.array;
        public override int GetHashCode() => array == null ? 0 : array.GetHashCode();

        public Enumerator GetEnumerator()
        {
            if (array == null) throw new NullReferenceException();
            return new Enumerator(array);
        }

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new ArrayEnumerator<T>(Initialized());
        IEnumerator IEnumerable.GetEnumerator() => new ArrayEnumerator<T>(Initialized());

        private T[] Initialized()
        {
            if (array == null)
                throw new InvalidOperationException("This operation cannot be performed on a default instance of ImmutableArray<T>.  Consider initializing the array, or checking the ImmutableArray<T>.IsDefault property.");
            return array;
        }

        // ── searching ───────────────────────────────────────────────────────

        public int IndexOf(T item) => IndexOf(item, 0, Length, EqualityComparer<T>.Default);
        public int IndexOf(T item, int startIndex) => IndexOf(item, startIndex, Length - startIndex, EqualityComparer<T>.Default);
        public int IndexOf(T item, int startIndex, IEqualityComparer<T> equalityComparer) => IndexOf(item, startIndex, Length - startIndex, equalityComparer);
        public int IndexOf(T item, int startIndex, int count) => IndexOf(item, startIndex, count, EqualityComparer<T>.Default);

        public int IndexOf(T item, int startIndex, int count, IEqualityComparer<T> equalityComparer)
        {
            if (count == 0 && startIndex == 0) return -1;
            return ListSearch.IndexOf(array, item, startIndex, count, equalityComparer);
        }

        public int LastIndexOf(T item) => Length == 0 ? -1 : LastIndexOf(item, Length - 1, Length, EqualityComparer<T>.Default);
        public int LastIndexOf(T item, int startIndex) => Length == 0 && startIndex == 0 ? -1 : LastIndexOf(item, startIndex, startIndex + 1, EqualityComparer<T>.Default);
        public int LastIndexOf(T item, int startIndex, int count) => LastIndexOf(item, startIndex, count, EqualityComparer<T>.Default);

        public int LastIndexOf(T item, int startIndex, int count, IEqualityComparer<T> equalityComparer)
        {
            if (startIndex == 0 && count == 0) return -1;
            return ListSearch.LastIndexOf(array, item, startIndex, count, equalityComparer);
        }

        public bool Contains(T item) => IndexOf(item) >= 0;
        public bool Contains(T item, IEqualityComparer<T> equalityComparer) => IndexOf(item, 0, Length, equalityComparer) >= 0;

        // ── making new arrays ───────────────────────────────────────────────

        public ImmutableArray<T> Add(T item)
        {
            var result = new T[array.Length + 1];
            Array.Copy(array, result, array.Length);
            result[array.Length] = item;
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> AddRange(IEnumerable<T> items) => InsertRange(Length, items);
        public ImmutableArray<T> AddRange(T[] items) => InsertRange(Length, items);
        public ImmutableArray<T> AddRange(T[] items, int length) => InsertRange(Length, Prefix(items, length));
        public ImmutableArray<T> AddRange(ImmutableArray<T> items) => InsertRange(Length, items);
        public ImmutableArray<T> AddRange(ImmutableArray<T> items, int length) => InsertRange(Length, Prefix(items.array, length));

        public ImmutableArray<T> AddRange<TDerived>(TDerived[] items) where TDerived : T
        {
            var copy = new T[items.Length];
            for (int i = 0; i < items.Length; i++) copy[i] = items[i];
            return InsertRange(Length, copy);
        }

        public ImmutableArray<T> AddRange<TDerived>(ImmutableArray<TDerived> items) where TDerived : T => AddRange(items.array);

        private static T[] Prefix(T[] items, int length)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (length < 0 || length > items.Length) throw Errors.OutOfRange(nameof(length));
            var part = new T[length];
            Array.Copy(items, part, length);
            return part;
        }

        public ImmutableArray<T> Insert(int index, T item)
        {
            if (index < 0 || index > Length) throw Errors.OutOfRange(nameof(index));
            var result = new T[array.Length + 1];
            Array.Copy(array, 0, result, 0, index);
            result[index] = item;
            Array.Copy(array, index, result, index + 1, array.Length - index);
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> InsertRange(int index, IEnumerable<T> items)
        {
            if (index < 0 || index > Length) throw Errors.OutOfRange(nameof(index));
            if (items == null) throw new ArgumentNullException(nameof(items));
            return InsertRange(index, System.Linq.Enumerable.ToArray(items));
        }

        public ImmutableArray<T> InsertRange(int index, ImmutableArray<T> items)
        {
            if (items.array == null) throw new NullReferenceException();
            if (array.Length == 0) return items;
            return InsertRange(index, items.array);
        }

        public ImmutableArray<T> InsertRange(int index, T[] items)
        {
            if (index < 0 || index > Length) throw Errors.OutOfRange(nameof(index));
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (items.Length == 0) return this;
            var result = new T[array.Length + items.Length];
            Array.Copy(array, 0, result, 0, index);
            Array.Copy(items, 0, result, index, items.Length);
            Array.Copy(array, index, result, index + items.Length, array.Length - index);
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> SetItem(int index, T item)
        {
            if (index < 0 || index >= Length) throw Errors.OutOfRange(nameof(index));
            var result = (T[])array.Clone();
            result[index] = item;
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> Replace(T oldValue, T newValue) => Replace(oldValue, newValue, EqualityComparer<T>.Default);

        public ImmutableArray<T> Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer)
        {
            int index = IndexOf(oldValue, 0, Length, equalityComparer);
            if (index < 0) throw new ArgumentException("Cannot find the old value", nameof(oldValue));
            return SetItem(index, newValue);
        }

        public ImmutableArray<T> Remove(T item) => Remove(item, EqualityComparer<T>.Default);

        public ImmutableArray<T> Remove(T item, IEqualityComparer<T> equalityComparer)
        {
            int index = IndexOf(item, 0, Length, equalityComparer);
            return index < 0 ? this : RemoveAt(index);
        }

        public ImmutableArray<T> RemoveAt(int index) => RemoveRange(index, 1);

        public ImmutableArray<T> RemoveRange(int index, int length)
        {
            if (index < 0 || index > Length) throw Errors.OutOfRange(nameof(index));
            if (length < 0 || index + length > Length) throw Errors.OutOfRange(nameof(length));
            if (length == 0) return this;
            var result = new T[array.Length - length];
            Array.Copy(array, 0, result, 0, index);
            Array.Copy(array, index + length, result, index, array.Length - index - length);
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> RemoveRange(IEnumerable<T> items) => RemoveRange(items, EqualityComparer<T>.Default);

        /// <summary>Each item removes one matching element not already removed, as .NET does.</summary>
        public ImmutableArray<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var comparer = equalityComparer ?? EqualityComparer<T>.Default;
            var removed = new bool[Length];
            int count = 0;
            foreach (var item in items)
            {
                for (int i = 0; i < array.Length; i++)
                {
                    if (!removed[i] && comparer.Equals(array[i], item))
                    {
                        removed[i] = true;
                        count++;
                        break;
                    }
                }
            }
            return Without(removed, count);
        }

        public ImmutableArray<T> RemoveRange(ImmutableArray<T> items) => RemoveRange(items, EqualityComparer<T>.Default);
        public ImmutableArray<T> RemoveRange(ImmutableArray<T> items, IEqualityComparer<T> equalityComparer) => RemoveRange((IEnumerable<T>)items.array, equalityComparer);
        public ImmutableArray<T> RemoveRange(T[] items, IEqualityComparer<T> equalityComparer) => RemoveRange((IEnumerable<T>)items, equalityComparer);

        public ImmutableArray<T> RemoveAll(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            var removed = new bool[Length];
            int count = 0;
            for (int i = 0; i < array.Length; i++)
            {
                if (match(array[i])) { removed[i] = true; count++; }
            }
            return Without(removed, count);
        }

        private ImmutableArray<T> Without(bool[] removed, int count)
        {
            if (count == 0) return this;
            var result = new T[array.Length - count];
            int j = 0;
            for (int i = 0; i < array.Length; i++)
            {
                if (!removed[i]) result[j++] = array[i];
            }
            return new ImmutableArray<T>(result);
        }

        public ImmutableArray<T> Clear() => Empty;

        public ImmutableArray<T> Slice(int start, int length)
        {
            if (start < 0 || start > Length) throw Errors.OutOfRange(nameof(start));
            if (length < 0 || start + length > Length) throw Errors.OutOfRange(nameof(length));
            var part = new T[length];
            Array.Copy(array, start, part, 0, length);
            return new ImmutableArray<T>(part);
        }

        public ImmutableArray<T> Sort() => Sort(0, Length, Comparer<T>.Default);
        public ImmutableArray<T> Sort(IComparer<T> comparer) => Sort(0, Length, comparer);

        public ImmutableArray<T> Sort(Comparison<T> comparison)
        {
            if (comparison == null) throw new ArgumentNullException(nameof(comparison));
            return SortWith(0, Length, comparison);
        }

        public ImmutableArray<T> Sort(int index, int count, IComparer<T> comparer)
        {
            if (index < 0) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Length) throw Errors.OutOfRange(nameof(count));
            return SortWith(index, count, (comparer ?? Comparer<T>.Default).Compare);
        }

        /// <summary>An array already in order comes back as itself, as on .NET.</summary>
        private ImmutableArray<T> SortWith(int index, int count, Comparison<T> comparison)
        {
            if (count > 1)
            {
                bool outOfOrder = false;
                for (int i = index + 1; i < index + count; i++)
                {
                    if (comparison(array[i - 1], array[i]) > 0) { outOfOrder = true; break; }
                }
                if (outOfOrder)
                {
                    var copy = (T[])array.Clone();
                    Sorting.Sort(copy, index, count, comparison);
                    return new ImmutableArray<T>(copy);
                }
            }
            return this;
        }

        public void CopyTo(T[] destination) => Array.Copy(array, 0, destination, 0, array.Length);

        public void CopyTo(Span<T> destination)
        {
            if (destination.Length < array.Length) throw new ArgumentException("Destination is too short.", nameof(destination));
            for (int i = 0; i < array.Length; i++) destination[i] = array[i];
        }

        public ReadOnlySpan<T> AsSpan() => new ReadOnlySpan<T>(array);
        public ReadOnlySpan<T> AsSpan(int start, int length) => new ReadOnlySpan<T>(array, start, length);

        public ReadOnlySpan<T> AsSpan(Range range)
        {
            int start = range.Start.GetOffset(array.Length);
            int end = range.End.GetOffset(array.Length);
            if ((uint)end > (uint)array.Length || (uint)start > (uint)end) throw Errors.OutOfRange(nameof(range));
            return new ReadOnlySpan<T>(array, start, end - start);
        }

        public ReadOnlyMemory<T> AsMemory() => new ReadOnlyMemory<T>(array);

        public ImmutableArray<T> AddRange(ReadOnlySpan<T> items) => InsertRange(Length, items);

        public ImmutableArray<T> InsertRange(int index, ReadOnlySpan<T> items) => InsertRange(index, SpanCopy.ToArray(items));

        public ImmutableArray<T> RemoveRange(ReadOnlySpan<T> items, IEqualityComparer<T> equalityComparer)
            => RemoveRange((IEnumerable<T>)SpanCopy.ToArray(items), equalityComparer);
        public void CopyTo(T[] destination, int destinationIndex) => Array.Copy(array, 0, destination, destinationIndex, array.Length);
        public void CopyTo(int sourceIndex, T[] destination, int destinationIndex, int length) => Array.Copy(array, sourceIndex, destination, destinationIndex, length);

        public Builder ToBuilder()
        {
            var builder = new Builder(Length);
            builder.AddRange(this);
            return builder;
        }

        public static ImmutableArray<T> CastUp<TDerived>(ImmutableArray<TDerived> items) where TDerived : class, T
            => new ImmutableArray<T>((T[])(object)items.array);

        public ImmutableArray<TOther> CastArray<TOther>() where TOther : class
            => new ImmutableArray<TOther>((TOther[])(object)array);

        public ImmutableArray<TOther> As<TOther>() where TOther : class
            => new ImmutableArray<TOther>(array as TOther[]);

        public IEnumerable<TResult> OfType<TResult>()
        {
            var result = new List<TResult>();
            if (array == null) return result;
            foreach (var item in array)
            {
                if (item is TResult r) result.Add(r);
            }
            return result;
        }

        // ── the interfaces ─────────────────────────────────────────────────

        IImmutableList<T> IImmutableList<T>.Clear() => Empty;
        IImmutableList<T> IImmutableList<T>.Add(T value) => Add(value);
        IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) => AddRange(items);
        IImmutableList<T> IImmutableList<T>.Insert(int index, T element) => Insert(index, element);
        IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) => InsertRange(index, items);
        IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T> equalityComparer) => Remove(value, equalityComparer);
        IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) => RemoveAll(match);
        IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer) => RemoveRange(items, equalityComparer);
        IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) => RemoveRange(index, count);
        IImmutableList<T> IImmutableList<T>.RemoveAt(int index) => RemoveAt(index);
        IImmutableList<T> IImmutableList<T>.SetItem(int index, T value) => SetItem(index, value);
        IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer) => Replace(oldValue, newValue, equalityComparer);

        void IList<T>.Insert(int index, T item) => throw Errors.ReadOnly();
        void IList<T>.RemoveAt(int index) => throw Errors.ReadOnly();
        void ICollection<T>.Add(T item) => throw Errors.ReadOnly();
        void ICollection<T>.Clear() => throw Errors.ReadOnly();
        bool ICollection<T>.Remove(T item) => throw Errors.ReadOnly();

        public struct Enumerator
        {
            private readonly T[] _array;
            private int _index;

            internal Enumerator(T[] array)
            {
                _array = array;
                _index = -1;
            }

            public T Current => _array[_index];
            public bool MoveNext() => ++_index < _array.Length;
        }

        /// <summary>A growable array that hands over its storage.</summary>
        public sealed class Builder : IList<T>, IReadOnlyList<T>
        {
            private T[] _elements;
            private int _count;

            internal Builder(int capacity)
            {
                if (capacity < 0) throw Errors.OutOfRange(nameof(capacity));
                _elements = new T[capacity];
            }

            internal Builder() : this(8) { }

            public int Capacity
            {
                get => _elements.Length;
                set
                {
                    if (value < _count) throw new ArgumentException("Capacity was less than the current Count of elements.", nameof(value));
                    if (value == _elements.Length) return;
                    var grown = new T[value];
                    Array.Copy(_elements, grown, _count);
                    _elements = grown;
                }
            }

            public int Count
            {
                get => _count;
                set
                {
                    if (value < 0) throw Errors.OutOfRange(nameof(value));
                    if (value < _count)
                    {
                        for (int i = value; i < _count; i++) _elements[i] = default;
                    }
                    else if (value > _elements.Length)
                    {
                        Capacity = value;
                    }
                    _count = value;
                }
            }

            bool ICollection<T>.IsReadOnly => false;

            public T this[int index]
            {
                get
                {
                    if (index >= _count) throw new IndexOutOfRangeException();
                    return _elements[index];
                }
                set
                {
                    if (index >= _count) throw new IndexOutOfRangeException();
                    _elements[index] = value;
                }
            }

            public ref readonly T ItemRef(int index)
            {
                if (index >= _count) throw new IndexOutOfRangeException();
                return ref _elements[index];
            }

            private void EnsureCapacity(int needed)
            {
                if (needed > _elements.Length)
                {
                    int grown = _elements.Length * 2;
                    if (grown < needed) grown = needed;
                    if (grown < 4) grown = 4;
                    Capacity = grown;
                }
            }

            public void Add(T item)
            {
                EnsureCapacity(_count + 1);
                _elements[_count++] = item;
            }

            public void AddRange(IEnumerable<T> items)
            {
                if (items == null) throw new ArgumentNullException(nameof(items));
                foreach (var item in items) Add(item);
            }

            public void AddRange(T[] items) => AddRange(items, items.Length);

            public void AddRange(T[] items, int length)
            {
                if (items == null) throw new ArgumentNullException(nameof(items));
                if (length < 0 || length > items.Length) throw Errors.OutOfRange(nameof(length));
                EnsureCapacity(_count + length);
                Array.Copy(items, 0, _elements, _count, length);
                _count += length;
            }

            public void AddRange(ImmutableArray<T> items) => AddRange(items.array, items.array.Length);
            public void AddRange(ImmutableArray<T> items, int length) => AddRange(items.array, length);
            public void AddRange(Builder items) => AddRange(items._elements, items._count);

            public void AddRange<TDerived>(TDerived[] items) where TDerived : T
            {
                if (items == null) throw new ArgumentNullException(nameof(items));
                EnsureCapacity(_count + items.Length);
                for (int i = 0; i < items.Length; i++) _elements[_count++] = items[i];
            }

            public void AddRange<TDerived>(ImmutableArray<TDerived> items) where TDerived : T => AddRange(items.array);

            public void AddRange<TDerived>(ImmutableArray<TDerived>.Builder items) where TDerived : T
            {
                if (items == null) throw new ArgumentNullException(nameof(items));
                for (int i = 0; i < items.Count; i++) Add(items[i]);
            }

            public void Insert(int index, T item)
            {
                if (index < 0 || index > _count) throw Errors.OutOfRange(nameof(index));
                EnsureCapacity(_count + 1);
                Array.Copy(_elements, index, _elements, index + 1, _count - index);
                _elements[index] = item;
                _count++;
            }

            public void InsertRange(int index, IEnumerable<T> items)
            {
                if (index < 0 || index > _count) throw Errors.OutOfRange(nameof(index));
                if (items == null) throw new ArgumentNullException(nameof(items));
                var added = System.Linq.Enumerable.ToArray(items);
                EnsureCapacity(_count + added.Length);
                Array.Copy(_elements, index, _elements, index + added.Length, _count - index);
                Array.Copy(added, 0, _elements, index, added.Length);
                _count += added.Length;
            }

            public void InsertRange(int index, ImmutableArray<T> items) => InsertRange(index, (IEnumerable<T>)items.array);

            public void RemoveAt(int index)
            {
                if (index < 0 || index >= _count) throw Errors.OutOfRange(nameof(index));
                Array.Copy(_elements, index + 1, _elements, index, _count - index - 1);
                _count--;
                _elements[_count] = default;
            }

            public void RemoveRange(int index, int length)
            {
                if (index < 0 || index > _count) throw Errors.OutOfRange(nameof(index));
                if (length < 0 || index + length > _count) throw Errors.OutOfRange(nameof(length));
                Array.Copy(_elements, index + length, _elements, index, _count - index - length);
                for (int i = _count - length; i < _count; i++) _elements[i] = default;
                _count -= length;
            }

            public void RemoveRange(IEnumerable<T> items) => RemoveRange(items, EqualityComparer<T>.Default);

            public void RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer)
            {
                var result = MoveToSnapshot().RemoveRange(items, equalityComparer);
                Reload(result);
            }

            public void RemoveAll(Predicate<T> match) => Reload(MoveToSnapshot().RemoveAll(match));

            public bool Remove(T element) => Remove(element, EqualityComparer<T>.Default);

            public bool Remove(T element, IEqualityComparer<T> equalityComparer)
            {
                int index = IndexOf(element, 0, _count, equalityComparer);
                if (index < 0) return false;
                RemoveAt(index);
                return true;
            }

            public void Replace(T oldValue, T newValue) => Replace(oldValue, newValue, EqualityComparer<T>.Default);

            public void Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer)
            {
                int index = IndexOf(oldValue, 0, _count, equalityComparer);
                if (index >= 0) _elements[index] = newValue;
            }

            public void Clear() => Count = 0;

            public bool Contains(T item) => IndexOf(item) >= 0;

            public int IndexOf(T item) => IndexOf(item, 0, _count, EqualityComparer<T>.Default);
            public int IndexOf(T item, int startIndex) => IndexOf(item, startIndex, _count - startIndex, EqualityComparer<T>.Default);
            public int IndexOf(T item, int startIndex, IEqualityComparer<T> equalityComparer) => IndexOf(item, startIndex, _count - startIndex, equalityComparer);
            public int IndexOf(T item, int startIndex, int count) => IndexOf(item, startIndex, count, EqualityComparer<T>.Default);

            public int IndexOf(T item, int startIndex, int count, IEqualityComparer<T> equalityComparer)
            {
                if (count == 0 && startIndex == 0) return -1;
                return ListSearch.IndexOf(Snapshot(), item, startIndex, count, equalityComparer);
            }

            public int LastIndexOf(T item) => _count == 0 ? -1 : LastIndexOf(item, _count - 1, _count, EqualityComparer<T>.Default);
            public int LastIndexOf(T item, int startIndex) => _count == 0 && startIndex == 0 ? -1 : LastIndexOf(item, startIndex, startIndex + 1, EqualityComparer<T>.Default);
            public int LastIndexOf(T item, int startIndex, int count) => LastIndexOf(item, startIndex, count, EqualityComparer<T>.Default);

            public int LastIndexOf(T item, int startIndex, int count, IEqualityComparer<T> equalityComparer)
            {
                if (count == 0 && startIndex == 0) return -1;
                return ListSearch.LastIndexOf(Snapshot(), item, startIndex, count, equalityComparer);
            }

            public void Reverse() => Array.Reverse(_elements, 0, _count);

            public void Sort() => Sort(0, _count, Comparer<T>.Default);
            public void Sort(IComparer<T> comparer) => Sort(0, _count, comparer);

            public void Sort(Comparison<T> comparison)
            {
                if (comparison == null) throw new ArgumentNullException(nameof(comparison));
                Sorting.Sort(_elements, 0, _count, comparison);
            }

            public void Sort(int index, int count, IComparer<T> comparer)
            {
                if (index < 0) throw Errors.OutOfRange(nameof(index));
                if (count < 0 || index + count > _count) throw Errors.OutOfRange(nameof(count));
                Sorting.Sort(_elements, index, count, comparer);
            }

            public void CopyTo(T[] destination) => Array.Copy(_elements, 0, destination, 0, _count);

            public void CopyTo(Span<T> destination)
            {
                if (destination.Length < _count) throw new ArgumentException("Destination is too short.", nameof(destination));
                for (int i = 0; i < _count; i++) destination[i] = _elements[i];
            }

            public void AddRange(ReadOnlySpan<T> items)
            {
                EnsureCapacity(_count + items.Length);
                for (int i = 0; i < items.Length; i++) _elements[_count++] = items[i];
            }

            public void AddRange<TDerived>(ReadOnlySpan<TDerived> items) where TDerived : T
            {
                EnsureCapacity(_count + items.Length);
                for (int i = 0; i < items.Length; i++) _elements[_count++] = items[i];
            }
            public void CopyTo(T[] array, int index) => Array.Copy(_elements, 0, array, index, _count);
            public void CopyTo(int sourceIndex, T[] destination, int destinationIndex, int length) => Array.Copy(_elements, sourceIndex, destination, destinationIndex, length);

            public T[] ToArray() => Snapshot();

            public ImmutableArray<T> ToImmutable() => _count == 0 ? Empty : new ImmutableArray<T>(Snapshot());

            public ImmutableArray<T> MoveToImmutable()
            {
                if (Capacity != _count) throw new InvalidOperationException("MoveToImmutable can only be performed when Count equals Capacity.");
                var result = new ImmutableArray<T>(_elements);
                _elements = new T[0];
                _count = 0;
                return result;
            }

            public ImmutableArray<T> DrainToImmutable()
            {
                var result = _elements.Length == _count ? _elements : Snapshot();
                _elements = new T[0];
                _count = 0;
                return new ImmutableArray<T>(result);
            }

            public IEnumerator<T> GetEnumerator() => new ArrayEnumerator<T>(Snapshot());
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            private T[] Snapshot()
            {
                var copy = new T[_count];
                Array.Copy(_elements, copy, _count);
                return copy;
            }

            private ImmutableArray<T> MoveToSnapshot() => new ImmutableArray<T>(Snapshot());

            private void Reload(ImmutableArray<T> items)
            {
                Clear();
                AddRange(items.array, items.array.Length);
            }
        }
    }

    internal static class SpanCopy
    {
        internal static T[] ToArray<T>(ReadOnlySpan<T> items)
        {
            var copy = new T[items.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = items[i];
            return copy;
        }
    }

    /// <summary>The boxed enumerator an interface call on an array gets.</summary>
    internal sealed class ArrayEnumerator<T> : IEnumerator<T>
    {
        private readonly T[] _array;
        private int _index = -1;

        internal ArrayEnumerator(T[] array) { _array = array; }

        public T Current
        {
            get
            {
                if (_index < 0 || _index >= _array.Length) throw new InvalidOperationException();
                return _array[_index];
            }
        }

        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_index < _array.Length;
        public void Reset() => _index = -1;
        public void Dispose() { }
    }

    public static class ImmutableArray
    {
        public static ImmutableArray<T> Create<T>() => ImmutableArray<T>.Empty;
        public static ImmutableArray<T> Create<T>(T item) => new ImmutableArray<T>(new[] { item });
        public static ImmutableArray<T> Create<T>(T item1, T item2) => new ImmutableArray<T>(new[] { item1, item2 });
        public static ImmutableArray<T> Create<T>(T item1, T item2, T item3) => new ImmutableArray<T>(new[] { item1, item2, item3 });
        public static ImmutableArray<T> Create<T>(T item1, T item2, T item3, T item4) => new ImmutableArray<T>(new[] { item1, item2, item3, item4 });

        public static ImmutableArray<T> Create<T>(params T[] items)
        {
            if (items == null || items.Length == 0) return ImmutableArray<T>.Empty;
            return new ImmutableArray<T>((T[])items.Clone());
        }

        public static ImmutableArray<T> Create<T>(ReadOnlySpan<T> items)
            => items.Length == 0 ? ImmutableArray<T>.Empty : new ImmutableArray<T>(SpanCopy.ToArray(items));

        public static ImmutableArray<T> Create<T>(Span<T> items)
        {
            if (items.Length == 0) return ImmutableArray<T>.Empty;
            var copy = new T[items.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = items[i];
            return new ImmutableArray<T>(copy);
        }

        public static ImmutableArray<T> ToImmutableArray<T>(this ReadOnlySpan<T> items) => Create(items);
        public static ImmutableArray<T> ToImmutableArray<T>(this Span<T> items) => Create(items);

        public static ImmutableArray<T> Create<T>(T[] items, int start, int length)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (start < 0 || start > items.Length) throw Errors.OutOfRange(nameof(start));
            if (length < 0 || start + length > items.Length) throw Errors.OutOfRange(nameof(length));
            if (length == 0) return ImmutableArray<T>.Empty;
            var part = new T[length];
            Array.Copy(items, start, part, 0, length);
            return new ImmutableArray<T>(part);
        }

        public static ImmutableArray<T> Create<T>(ImmutableArray<T> items, int start, int length)
        {
            if (start == 0 && length == items.Length) return items;
            return Create(items.array, start, length);
        }

        public static ImmutableArray<T> CreateRange<T>(IEnumerable<T> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (items is ImmutableArray<T> already) return already;
            var all = System.Linq.Enumerable.ToArray(items);
            return all.Length == 0 ? ImmutableArray<T>.Empty : new ImmutableArray<T>(all);
        }

        public static ImmutableArray<TResult> CreateRange<TSource, TResult>(ImmutableArray<TSource> items, Func<TSource, TResult> selector)
            => CreateRange(items, 0, items.Length, selector);

        public static ImmutableArray<TResult> CreateRange<TSource, TResult>(ImmutableArray<TSource> items, int start, int length, Func<TSource, TResult> selector)
        {
            if (selector == null) throw new ArgumentNullException(nameof(selector));
            if (length == 0) return ImmutableArray<TResult>.Empty;
            var result = new TResult[length];
            for (int i = 0; i < length; i++) result[i] = selector(items[start + i]);
            return new ImmutableArray<TResult>(result);
        }

        public static ImmutableArray<TResult> CreateRange<TSource, TArg, TResult>(ImmutableArray<TSource> items, Func<TSource, TArg, TResult> selector, TArg arg)
            => CreateRange(items, 0, items.Length, selector, arg);

        public static ImmutableArray<TResult> CreateRange<TSource, TArg, TResult>(ImmutableArray<TSource> items, int start, int length, Func<TSource, TArg, TResult> selector, TArg arg)
        {
            if (selector == null) throw new ArgumentNullException(nameof(selector));
            if (length == 0) return ImmutableArray<TResult>.Empty;
            var result = new TResult[length];
            for (int i = 0; i < length; i++) result[i] = selector(items[start + i], arg);
            return new ImmutableArray<TResult>(result);
        }

        public static ImmutableArray<T>.Builder CreateBuilder<T>() => new ImmutableArray<T>.Builder();
        public static ImmutableArray<T>.Builder CreateBuilder<T>(int initialCapacity) => new ImmutableArray<T>.Builder(initialCapacity);

        public static ImmutableArray<TSource> ToImmutableArray<TSource>(this IEnumerable<TSource> items) => CreateRange(items);

        public static ImmutableArray<TSource> ToImmutableArray<TSource>(this ImmutableArray<TSource>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.ToImmutable();
        }

        public static int BinarySearch<T>(this ImmutableArray<T> array, T value) => BinarySearch(array, 0, array.Length, value, null);
        public static int BinarySearch<T>(this ImmutableArray<T> array, T value, IComparer<T> comparer) => BinarySearch(array, 0, array.Length, value, comparer);
        public static int BinarySearch<T>(this ImmutableArray<T> array, int index, int length, T value) => BinarySearch(array, index, length, value, null);

        public static int BinarySearch<T>(this ImmutableArray<T> array, int index, int length, T value, IComparer<T> comparer)
            => ListSearch.BinarySearch(array.array, index, length, value, comparer);
    }
}
