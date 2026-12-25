using System.Collections.Generic;

namespace System.Collections.Immutable
{
    /// <summary>
    /// A persistent list: an AVL tree by position, so every operation is
    /// O(log n) and an old version is never disturbed by a new one.
    /// </summary>
    public sealed class ImmutableList<T> : IImmutableList<T>, IList<T>, IReadOnlyList<T>
    {
        public static readonly ImmutableList<T> Empty = new ImmutableList<T>(null);

        internal readonly ListNode<T> Root;

        internal ImmutableList(ListNode<T> root) { Root = root; }

        internal static ImmutableList<T> Wrap(ListNode<T> root) => root == null ? Empty : new ImmutableList<T>(root);

        internal static ImmutableList<T> FromArray(T[] items, int count) => Wrap(ListNode<T>.FromArray(items, 0, count));

        public int Count => ListNode<T>.C(Root);
        public bool IsEmpty => Root == null;

        public T this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
                return ListNode<T>.Get(Root, index);
            }
        }

        public ref readonly T ItemRef(int index)
        {
            if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
            return ref ListNode<T>.NodeAt(Root, index).Key;
        }

        public ImmutableList<T> Clear() => Empty;

        public ImmutableList<T> Add(T value) => new ImmutableList<T>(ListNode<T>.Insert(Root, Count, value));

        public ImmutableList<T> AddRange(IEnumerable<T> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (Root == null && items is ImmutableList<T> list) return list;
            return InsertRange(Count, items);
        }

        public ImmutableList<T> Insert(int index, T item)
        {
            if (index < 0 || index > Count) throw Errors.OutOfRange(nameof(index));
            return new ImmutableList<T>(ListNode<T>.Insert(Root, index, item));
        }

        public ImmutableList<T> InsertRange(int index, IEnumerable<T> items)
        {
            if (index < 0 || index > Count) throw Errors.OutOfRange(nameof(index));
            if (items == null) throw new ArgumentNullException(nameof(items));
            var added = new List<T>(items);
            if (added.Count == 0) return this;
            int count = Count;
            if (added.Count * 16 < count)
            {
                var root = Root;
                for (int i = 0; i < added.Count; i++) root = ListNode<T>.Insert(root, index + i, added[i]);
                return new ImmutableList<T>(root);
            }
            var all = new T[count + added.Count];
            var existing = ListNode<T>.ToArray(Root);
            Array.Copy(existing, 0, all, 0, index);
            for (int i = 0; i < added.Count; i++) all[index + i] = added[i];
            Array.Copy(existing, index, all, index + added.Count, count - index);
            return FromArray(all, all.Length);
        }

        public ImmutableList<T> Remove(T value) => Remove(value, EqualityComparer<T>.Default);

        public ImmutableList<T> Remove(T value, IEqualityComparer<T> equalityComparer)
        {
            int index = IndexOf(value, 0, Count, equalityComparer);
            return index < 0 ? this : RemoveAt(index);
        }

        public ImmutableList<T> RemoveAll(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            var kept = new List<T>();
            bool removed = false;
            foreach (var item in this)
            {
                if (match(item)) removed = true;
                else kept.Add(item);
            }
            return removed ? FromArray(kept.ToArray(), kept.Count) : this;
        }

        public ImmutableList<T> RemoveAt(int index)
        {
            if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
            return Wrap(ListNode<T>.RemoveAt(Root, index));
        }

        public ImmutableList<T> RemoveRange(int index, int count)
        {
            if (index < 0 || index > Count) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Count) throw Errors.OutOfRange(nameof(count));
            if (count == 0) return this;
            var all = ListNode<T>.ToArray(Root);
            var kept = new T[all.Length - count];
            Array.Copy(all, 0, kept, 0, index);
            Array.Copy(all, index + count, kept, index, all.Length - index - count);
            return FromArray(kept, kept.Length);
        }

        public ImmutableList<T> RemoveRange(IEnumerable<T> items) => RemoveRange(items, EqualityComparer<T>.Default);

        public ImmutableList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var result = this;
            foreach (var item in items) result = result.Remove(item, equalityComparer ?? EqualityComparer<T>.Default);
            return result;
        }

        public ImmutableList<T> Replace(T oldValue, T newValue) => Replace(oldValue, newValue, EqualityComparer<T>.Default);

        public ImmutableList<T> Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer)
        {
            int index = IndexOf(oldValue, 0, Count, equalityComparer);
            if (index < 0) throw new ArgumentException("Cannot find the old value", nameof(oldValue));
            return SetItem(index, newValue);
        }

        public ImmutableList<T> SetItem(int index, T value)
        {
            if (index < 0 || index >= Count) throw Errors.OutOfRange(nameof(index));
            return new ImmutableList<T>(ListNode<T>.SetItem(Root, index, value));
        }

        public ImmutableList<T> Reverse()
        {
            var all = ListNode<T>.ToArray(Root);
            Array.Reverse(all);
            return FromArray(all, all.Length);
        }

        public ImmutableList<T> Reverse(int index, int count)
        {
            if (index < 0) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Count) throw Errors.OutOfRange(nameof(count));
            var all = ListNode<T>.ToArray(Root);
            Array.Reverse(all, index, count);
            return FromArray(all, all.Length);
        }

        public ImmutableList<T> Sort() => Sort(0, Count, Comparer<T>.Default);
        public ImmutableList<T> Sort(IComparer<T> comparer) => Sort(0, Count, comparer);

        public ImmutableList<T> Sort(Comparison<T> comparison)
        {
            if (comparison == null) throw new ArgumentNullException(nameof(comparison));
            var all = ListNode<T>.ToArray(Root);
            Sorting.Sort(all, 0, all.Length, comparison);
            return FromArray(all, all.Length);
        }

        public ImmutableList<T> Sort(int index, int count, IComparer<T> comparer)
        {
            if (index < 0) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Count) throw Errors.OutOfRange(nameof(count));
            var all = ListNode<T>.ToArray(Root);
            Sorting.Sort(all, index, count, comparer);
            return FromArray(all, all.Length);
        }

        public ImmutableList<T> GetRange(int index, int count)
        {
            if (index < 0) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Count) throw Errors.OutOfRange(nameof(count));
            var all = ListNode<T>.ToArray(Root);
            var part = new T[count];
            Array.Copy(all, index, part, 0, count);
            return FromArray(part, count);
        }

        public ImmutableList<TOutput> ConvertAll<TOutput>(Func<T, TOutput> converter)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            var all = ListNode<T>.ToArray(Root);
            var converted = new TOutput[all.Length];
            for (int i = 0; i < all.Length; i++) converted[i] = converter(all[i]);
            return ImmutableList<TOutput>.FromArray(converted, converted.Length);
        }

        public ImmutableList<T> FindAll(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            var found = new List<T>();
            foreach (var item in this)
            {
                if (match(item)) found.Add(item);
            }
            return FromArray(found.ToArray(), found.Count);
        }

        public bool Contains(T value) => IndexOf(value) >= 0;
        public bool Exists(Predicate<T> match) => FindIndex(match) >= 0;

        public bool TrueForAll(Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            foreach (var item in this)
            {
                if (!match(item)) return false;
            }
            return true;
        }

        public T Find(Predicate<T> match)
        {
            int i = FindIndex(match);
            return i < 0 ? default : this[i];
        }

        public T FindLast(Predicate<T> match)
        {
            int i = FindLastIndex(match);
            return i < 0 ? default : this[i];
        }

        public int FindIndex(Predicate<T> match) => FindIndex(0, Count, match);
        public int FindIndex(int startIndex, Predicate<T> match) => FindIndex(startIndex, Count - startIndex, match);
        public int FindIndex(int startIndex, int count, Predicate<T> match) => ListSearch.FindIndex(ListNode<T>.ToArray(Root), startIndex, count, match);

        public int FindLastIndex(Predicate<T> match) => Count == 0 ? -1 : FindLastIndex(Count - 1, Count, match);
        public int FindLastIndex(int startIndex, Predicate<T> match) => Count == 0 && startIndex == -1 ? -1 : FindLastIndex(startIndex, startIndex + 1, match);
        public int FindLastIndex(int startIndex, int count, Predicate<T> match) => ListSearch.FindLastIndex(ListNode<T>.ToArray(Root), startIndex, count, match);

        public int IndexOf(T value) => IndexOf(value, 0, Count, EqualityComparer<T>.Default);
        public int IndexOf(T item, int index, int count, IEqualityComparer<T> equalityComparer)
            => ListSearch.IndexOf(ListNode<T>.ToArray(Root), item, index, count, equalityComparer);

        public int LastIndexOf(T item, int index, int count, IEqualityComparer<T> equalityComparer)
            => ListSearch.LastIndexOf(ListNode<T>.ToArray(Root), item, index, count, equalityComparer);

        public int BinarySearch(T item) => BinarySearch(0, Count, item, null);
        public int BinarySearch(T item, IComparer<T> comparer) => BinarySearch(0, Count, item, comparer);

        public int BinarySearch(int index, int count, T item, IComparer<T> comparer)
        {
            if (index < 0) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > Count) throw Errors.OutOfRange(nameof(count));
            return ListSearch.BinarySearch(ListNode<T>.ToArray(Root), index, count, item, comparer);
        }

        public void CopyTo(T[] array) => CopyTo(array, 0);

        public void CopyTo(T[] array, int arrayIndex)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            var all = ListNode<T>.ToArray(Root);
            Array.Copy(all, 0, array, arrayIndex, all.Length);
        }

        public void CopyTo(int index, T[] array, int arrayIndex, int count)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            var all = ListNode<T>.ToArray(Root);
            Array.Copy(all, index, array, arrayIndex, count);
        }

        public void ForEach(Action<T> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            foreach (var item in this) action(item);
        }

        public Builder ToBuilder() => new Builder(this);

        public Enumerator GetEnumerator() => new Enumerator(Root);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(Root);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(Root);

        // ── the interfaces ─────────────────────────────────────────────────

        IImmutableList<T> IImmutableList<T>.Clear() => Clear();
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

        T IList<T>.this[int index]
        {
            get => this[index];
            set => throw Errors.ReadOnly();
        }

        bool ICollection<T>.IsReadOnly => true;
        void IList<T>.Insert(int index, T item) => throw Errors.ReadOnly();
        void IList<T>.RemoveAt(int index) => throw Errors.ReadOnly();
        void ICollection<T>.Add(T item) => throw Errors.ReadOnly();
        void ICollection<T>.Clear() => throw Errors.ReadOnly();
        bool ICollection<T>.Remove(T item) => throw Errors.ReadOnly();

        public struct Enumerator : IEnumerator<T>
        {
            private ListWalk<T> _walk;

            internal Enumerator(ListNode<T> root) { _walk = new ListWalk<T>(root); }

            public T Current
            {
                get
                {
                    if (!_walk.Started) throw new InvalidOperationException();
                    return _walk.Current;
                }
            }

            object IEnumerator.Current => Current;
            public bool MoveNext() => _walk.MoveNext();
            public void Reset() => _walk.Reset();
            public void Dispose() { }
        }

        /// <summary>A mutable view that produces an immutable list without copying.</summary>
        public sealed class Builder : IList<T>, IReadOnlyList<T>
        {
            private ListNode<T> _root;
            private ImmutableList<T> _immutable;

            internal Builder(ImmutableList<T> list)
            {
                _root = list.Root;
                _immutable = list;
            }

            private ImmutableList<T> Current => _immutable ?? (_immutable = Wrap(_root));

            private void Set(ImmutableList<T> list)
            {
                _root = list.Root;
                _immutable = list;
            }

            public int Count => ListNode<T>.C(_root);
            bool ICollection<T>.IsReadOnly => false;

            public T this[int index]
            {
                get => Current[index];
                set => Set(Current.SetItem(index, value));
            }

            public ImmutableList<T> ToImmutable() => Current;

            public ref readonly T ItemRef(int index) => ref Current.ItemRef(index);

            public void Add(T item) => Set(Current.Add(item));
            public void AddRange(IEnumerable<T> items) => Set(Current.AddRange(items));
            public void Clear() => Set(Empty);
            public void Insert(int index, T item) => Set(Current.Insert(index, item));
            public void InsertRange(int index, IEnumerable<T> items) => Set(Current.InsertRange(index, items));
            public void RemoveAt(int index) => Set(Current.RemoveAt(index));
            public void RemoveRange(int index, int count) => Set(Current.RemoveRange(index, count));
            public void RemoveRange(IEnumerable<T> items) => Set(Current.RemoveRange(items));
            public void RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer) => Set(Current.RemoveRange(items, equalityComparer));
            public void Replace(T oldValue, T newValue) => Set(Current.Replace(oldValue, newValue));
            public void Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer) => Set(Current.Replace(oldValue, newValue, equalityComparer));
            public void Reverse() => Set(Current.Reverse());
            public void Reverse(int index, int count) => Set(Current.Reverse(index, count));
            public void Sort() => Set(Current.Sort());
            public void Sort(IComparer<T> comparer) => Set(Current.Sort(comparer));
            public void Sort(Comparison<T> comparison) => Set(Current.Sort(comparison));
            public void Sort(int index, int count, IComparer<T> comparer) => Set(Current.Sort(index, count, comparer));

            public bool Remove(T item) => Remove(item, EqualityComparer<T>.Default);

            public bool Remove(T item, IEqualityComparer<T> equalityComparer)
            {
                int index = Current.IndexOf(item, 0, Count, equalityComparer);
                if (index < 0) return false;
                RemoveAt(index);
                return true;
            }

            public int RemoveAll(Predicate<T> match)
            {
                int before = Count;
                Set(Current.RemoveAll(match));
                return before - Count;
            }

            public bool Contains(T item) => Current.Contains(item);
            public bool Exists(Predicate<T> match) => Current.Exists(match);
            public bool TrueForAll(Predicate<T> match) => Current.TrueForAll(match);
            public T Find(Predicate<T> match) => Current.Find(match);
            public T FindLast(Predicate<T> match) => Current.FindLast(match);
            public ImmutableList<T> FindAll(Predicate<T> match) => Current.FindAll(match);
            public ImmutableList<T> GetRange(int index, int count) => Current.GetRange(index, count);
            public ImmutableList<TOutput> ConvertAll<TOutput>(Func<T, TOutput> converter) => Current.ConvertAll(converter);
            public int FindIndex(Predicate<T> match) => Current.FindIndex(match);
            public int FindIndex(int startIndex, Predicate<T> match) => Current.FindIndex(startIndex, match);
            public int FindIndex(int startIndex, int count, Predicate<T> match) => Current.FindIndex(startIndex, count, match);
            public int FindLastIndex(Predicate<T> match) => Current.FindLastIndex(match);
            public int FindLastIndex(int startIndex, Predicate<T> match) => Current.FindLastIndex(startIndex, match);
            public int FindLastIndex(int startIndex, int count, Predicate<T> match) => Current.FindLastIndex(startIndex, count, match);
            public int IndexOf(T item) => Current.IndexOf(item);
            public int IndexOf(T item, int index) => Current.IndexOf(item, index, Count - index, EqualityComparer<T>.Default);
            public int IndexOf(T item, int index, int count) => Current.IndexOf(item, index, count, EqualityComparer<T>.Default);
            public int IndexOf(T item, int index, int count, IEqualityComparer<T> equalityComparer) => Current.IndexOf(item, index, count, equalityComparer);
            public int LastIndexOf(T item) => Count == 0 ? -1 : Current.LastIndexOf(item, Count - 1, Count, EqualityComparer<T>.Default);
            public int LastIndexOf(T item, int startIndex) => Count == 0 && startIndex == 0 ? -1 : Current.LastIndexOf(item, startIndex, startIndex + 1, EqualityComparer<T>.Default);
            public int LastIndexOf(T item, int startIndex, int count) => Current.LastIndexOf(item, startIndex, count, EqualityComparer<T>.Default);
            public int LastIndexOf(T item, int startIndex, int count, IEqualityComparer<T> equalityComparer) => Current.LastIndexOf(item, startIndex, count, equalityComparer);
            public int BinarySearch(T item) => Current.BinarySearch(item);
            public int BinarySearch(T item, IComparer<T> comparer) => Current.BinarySearch(item, comparer);
            public int BinarySearch(int index, int count, T item, IComparer<T> comparer) => Current.BinarySearch(index, count, item, comparer);
            public void CopyTo(T[] array) => Current.CopyTo(array);
            public void CopyTo(T[] array, int arrayIndex) => Current.CopyTo(array, arrayIndex);
            public void CopyTo(int index, T[] array, int arrayIndex, int count) => Current.CopyTo(index, array, arrayIndex, count);
            public void ForEach(Action<T> action) => Current.ForEach(action);

            public Enumerator GetEnumerator() => new Enumerator(_root);
            IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(_root);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_root);
        }
    }

    /// <summary>Searches over an array snapshot, with .NET's argument rules.</summary>
    internal static class ListSearch
    {
        internal static int IndexOf<T>(T[] items, T item, int index, int count, IEqualityComparer<T> comparer)
        {
            if (index < 0 || (items.Length > 0 && index >= items.Length) || (items.Length == 0 && index > 0)) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || index + count > items.Length) throw Errors.OutOfRange(nameof(count));
            comparer = comparer ?? EqualityComparer<T>.Default;
            for (int i = index; i < index + count; i++)
            {
                if (comparer.Equals(items[i], item)) return i;
            }
            return -1;
        }

        internal static int LastIndexOf<T>(T[] items, T item, int index, int count, IEqualityComparer<T> comparer)
        {
            if (items.Length == 0) return -1;
            if (index < 0 || index >= items.Length) throw Errors.OutOfRange(nameof(index));
            if (count < 0 || count > index + 1) throw Errors.OutOfRange(nameof(count));
            comparer = comparer ?? EqualityComparer<T>.Default;
            for (int i = index; i > index - count; i--)
            {
                if (comparer.Equals(items[i], item)) return i;
            }
            return -1;
        }

        internal static int FindIndex<T>(T[] items, int start, int count, Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            if (start < 0 || start > items.Length) throw Errors.OutOfRange("startIndex");
            if (count < 0 || start + count > items.Length) throw Errors.OutOfRange(nameof(count));
            for (int i = start; i < start + count; i++)
            {
                if (match(items[i])) return i;
            }
            return -1;
        }

        internal static int FindLastIndex<T>(T[] items, int start, int count, Predicate<T> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            if (items.Length == 0) return -1;
            if (start < 0 || start >= items.Length) throw Errors.OutOfRange("startIndex");
            if (count < 0 || start - count + 1 < 0) throw Errors.OutOfRange(nameof(count));
            for (int i = start; i > start - count; i--)
            {
                if (match(items[i])) return i;
            }
            return -1;
        }

        internal static int BinarySearch<T>(T[] items, int index, int count, T item, IComparer<T> comparer)
        {
            comparer = comparer ?? Comparer<T>.Default;
            int lo = index, hi = index + count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int c = comparer.Compare(items[mid], item);
                if (c == 0) return mid;
                if (c < 0) lo = mid + 1;
                else hi = mid - 1;
            }
            return ~lo;
        }
    }

    public static class ImmutableList
    {
        public static ImmutableList<T> Create<T>() => ImmutableList<T>.Empty;
        public static ImmutableList<T> Create<T>(T item) => ImmutableList<T>.Empty.Add(item);

        public static ImmutableList<T> Create<T>(params T[] items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var copy = (T[])items.Clone();
            return ImmutableList<T>.FromArray(copy, copy.Length);
        }

        public static ImmutableList<T> Create<T>(ReadOnlySpan<T> items)
        {
            var copy = new T[items.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = items[i];
            return ImmutableList<T>.FromArray(copy, copy.Length);
        }

        public static ImmutableList<T> CreateRange<T>(IEnumerable<T> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (items is ImmutableList<T> list) return list;
            var all = System.Linq.Enumerable.ToArray(items);
            return ImmutableList<T>.FromArray(all, all.Length);
        }

        public static ImmutableList<T>.Builder CreateBuilder<T>() => ImmutableList<T>.Empty.ToBuilder();

        public static ImmutableList<TSource> ToImmutableList<TSource>(this IEnumerable<TSource> source)
        {
            if (source is ImmutableList<TSource> list) return list;
            return CreateRange(source);
        }

        public static ImmutableList<TSource> ToImmutableList<TSource>(this ImmutableList<TSource>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.ToImmutable();
        }

        public static IImmutableList<T> Replace<T>(this IImmutableList<T> list, T oldValue, T newValue)
            => list.Replace(oldValue, newValue, EqualityComparer<T>.Default);

        public static IImmutableList<T> Remove<T>(this IImmutableList<T> list, T value)
            => list.Remove(value, EqualityComparer<T>.Default);

        public static IImmutableList<T> RemoveRange<T>(this IImmutableList<T> list, IEnumerable<T> items)
            => list.RemoveRange(items, EqualityComparer<T>.Default);

        public static int IndexOf<T>(this IImmutableList<T> list, T item)
            => list.IndexOf(item, 0, list.Count, EqualityComparer<T>.Default);

        public static int IndexOf<T>(this IImmutableList<T> list, T item, IEqualityComparer<T> equalityComparer)
            => list.IndexOf(item, 0, list.Count, equalityComparer);

        public static int IndexOf<T>(this IImmutableList<T> list, T item, int startIndex)
            => list.IndexOf(item, startIndex, list.Count - startIndex, EqualityComparer<T>.Default);

        public static int IndexOf<T>(this IImmutableList<T> list, T item, int startIndex, int count)
            => list.IndexOf(item, startIndex, count, EqualityComparer<T>.Default);

        public static int LastIndexOf<T>(this IImmutableList<T> list, T item)
            => list.Count == 0 ? -1 : list.LastIndexOf(item, list.Count - 1, list.Count, EqualityComparer<T>.Default);

        public static int LastIndexOf<T>(this IImmutableList<T> list, T item, IEqualityComparer<T> equalityComparer)
            => list.Count == 0 ? -1 : list.LastIndexOf(item, list.Count - 1, list.Count, equalityComparer);

        public static int LastIndexOf<T>(this IImmutableList<T> list, T item, int startIndex)
            => list.Count == 0 && startIndex == 0 ? -1 : list.LastIndexOf(item, startIndex, startIndex + 1, EqualityComparer<T>.Default);

        public static int LastIndexOf<T>(this IImmutableList<T> list, T item, int startIndex, int count)
            => list.LastIndexOf(item, startIndex, count, EqualityComparer<T>.Default);
    }
}
