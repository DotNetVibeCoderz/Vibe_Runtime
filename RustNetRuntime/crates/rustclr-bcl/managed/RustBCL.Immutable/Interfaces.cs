using System.Collections.Generic;

namespace System.Collections.Immutable
{
    // The five interfaces, member for member as .NET declares them: a program
    // compiled against the real assembly names these members in MemberRefs,
    // and a reference binds only to a matching signature.

    public interface IImmutableList<T> : IReadOnlyList<T>
    {
        IImmutableList<T> Clear();
        int IndexOf(T item, int index, int count, IEqualityComparer<T> equalityComparer);
        int LastIndexOf(T item, int index, int count, IEqualityComparer<T> equalityComparer);
        IImmutableList<T> Add(T value);
        IImmutableList<T> AddRange(IEnumerable<T> items);
        IImmutableList<T> Insert(int index, T element);
        IImmutableList<T> InsertRange(int index, IEnumerable<T> items);
        IImmutableList<T> Remove(T value, IEqualityComparer<T> equalityComparer);
        IImmutableList<T> RemoveAll(Predicate<T> match);
        IImmutableList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T> equalityComparer);
        IImmutableList<T> RemoveRange(int index, int count);
        IImmutableList<T> RemoveAt(int index);
        IImmutableList<T> SetItem(int index, T value);
        IImmutableList<T> Replace(T oldValue, T newValue, IEqualityComparer<T> equalityComparer);
    }

    public interface IImmutableDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue>
    {
        IImmutableDictionary<TKey, TValue> Clear();
        IImmutableDictionary<TKey, TValue> Add(TKey key, TValue value);
        IImmutableDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs);
        IImmutableDictionary<TKey, TValue> SetItem(TKey key, TValue value);
        IImmutableDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items);
        IImmutableDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys);
        IImmutableDictionary<TKey, TValue> Remove(TKey key);
        bool Contains(KeyValuePair<TKey, TValue> pair);
        bool TryGetKey(TKey equalKey, out TKey actualKey);
    }

    public interface IImmutableSet<T> : IReadOnlyCollection<T>
    {
        IImmutableSet<T> Clear();
        bool Contains(T value);
        IImmutableSet<T> Add(T value);
        IImmutableSet<T> Remove(T value);
        bool TryGetValue(T equalValue, out T actualValue);
        IImmutableSet<T> Intersect(IEnumerable<T> other);
        IImmutableSet<T> Except(IEnumerable<T> other);
        IImmutableSet<T> SymmetricExcept(IEnumerable<T> other);
        IImmutableSet<T> Union(IEnumerable<T> other);
        bool SetEquals(IEnumerable<T> other);
        bool IsProperSubsetOf(IEnumerable<T> other);
        bool IsProperSupersetOf(IEnumerable<T> other);
        bool IsSubsetOf(IEnumerable<T> other);
        bool IsSupersetOf(IEnumerable<T> other);
        bool Overlaps(IEnumerable<T> other);
    }

    public interface IImmutableQueue<T> : IEnumerable<T>
    {
        bool IsEmpty { get; }
        IImmutableQueue<T> Clear();
        T Peek();
        IImmutableQueue<T> Enqueue(T value);
        IImmutableQueue<T> Dequeue();
    }

    public interface IImmutableStack<T> : IEnumerable<T>
    {
        bool IsEmpty { get; }
        IImmutableStack<T> Clear();
        IImmutableStack<T> Push(T value);
        IImmutableStack<T> Pop();
        T Peek();
    }

    /// <summary>Set algebra shared by the two set types, over their own Contains.</summary>
    internal static class SetLogic
    {
        internal static bool SetEquals<T>(IImmutableSet<T> self, IEnumerable<T> other, IEqualityComparer<T> comparer)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            int matched = 0;
            var seen = new List<T>();
            foreach (var item in other)
            {
                if (!self.Contains(item)) return false;
                bool counted = false;
                foreach (var s in seen)
                {
                    if (comparer.Equals(s, item)) { counted = true; break; }
                }
                if (!counted) { seen.Add(item); matched++; }
            }
            return matched == self.Count;
        }

        /// <summary>How many distinct members of <paramref name="other"/> are in the set, and whether any is not.</summary>
        internal static void Compare<T>(IImmutableSet<T> self, IEnumerable<T> other, IEqualityComparer<T> comparer, out int inside, out bool outside)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            inside = 0;
            outside = false;
            var seen = new List<T>();
            foreach (var item in other)
            {
                if (!self.Contains(item)) { outside = true; continue; }
                bool counted = false;
                foreach (var s in seen)
                {
                    if (comparer.Equals(s, item)) { counted = true; break; }
                }
                if (!counted) { seen.Add(item); inside++; }
            }
        }

        internal static bool IsSubsetOf<T>(IImmutableSet<T> self, IEnumerable<T> other, IEqualityComparer<T> comparer)
        {
            Compare(self, other, comparer, out int inside, out _);
            return inside == self.Count;
        }

        internal static bool IsProperSubsetOf<T>(IImmutableSet<T> self, IEnumerable<T> other, IEqualityComparer<T> comparer)
        {
            Compare(self, other, comparer, out int inside, out bool outside);
            return inside == self.Count && outside;
        }

        internal static bool IsSupersetOf<T>(IImmutableSet<T> self, IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            foreach (var item in other)
            {
                if (!self.Contains(item)) return false;
            }
            return true;
        }

        internal static bool IsProperSupersetOf<T>(IImmutableSet<T> self, IEnumerable<T> other, IEqualityComparer<T> comparer)
        {
            Compare(self, other, comparer, out int inside, out bool outside);
            return !outside && inside < self.Count;
        }

        internal static bool Overlaps<T>(IImmutableSet<T> self, IEnumerable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            foreach (var item in other)
            {
                if (self.Contains(item)) return true;
            }
            return false;
        }
    }

    /// <summary>The comparer a sorted collection uses to tell equal items, built from its order.</summary>
    internal sealed class OrderEquality<T> : IEqualityComparer<T>
    {
        private readonly IComparer<T> _order;
        internal OrderEquality(IComparer<T> order) { _order = order; }
        public bool Equals(T x, T y) => _order.Compare(x, y) == 0;
        public int GetHashCode(T obj) => 0;
    }
}
