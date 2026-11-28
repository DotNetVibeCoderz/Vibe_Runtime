using System.Collections.Generic;
using System.Threading;

namespace System.Collections.Immutable
{
    /// <summary>
    /// Lock-free updates to a shared field holding an immutable collection:
    /// read it, compute the next version, and swap it in only if no one else
    /// swapped first — otherwise go round again.
    /// </summary>
    public static class ImmutableInterlocked
    {
        public static bool Update<T>(ref T location, Func<T, T> transformer) where T : class
        {
            if (transformer == null) throw new ArgumentNullException(nameof(transformer));
            T old = Volatile.Read(ref location);
            while (true)
            {
                T next = transformer(old);
                if (ReferenceEquals(old, next)) return false;
                T seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static bool Update<T, TArg>(ref T location, Func<T, TArg, T> transformer, TArg transformerArgument) where T : class
        {
            if (transformer == null) throw new ArgumentNullException(nameof(transformer));
            T old = Volatile.Read(ref location);
            while (true)
            {
                T next = transformer(old, transformerArgument);
                if (ReferenceEquals(old, next)) return false;
                T seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static bool Update<T>(ref ImmutableArray<T> location, Func<ImmutableArray<T>, ImmutableArray<T>> transformer)
        {
            if (transformer == null) throw new ArgumentNullException(nameof(transformer));
            T[] old = Volatile.Read(ref location.array);
            while (true)
            {
                T[] next = transformer(new ImmutableArray<T>(old)).array;
                if (ReferenceEquals(old, next)) return false;
                T[] seen = Interlocked.CompareExchange(ref location.array, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static bool Update<T, TArg>(ref ImmutableArray<T> location, Func<ImmutableArray<T>, TArg, ImmutableArray<T>> transformer, TArg transformerArgument)
        {
            if (transformer == null) throw new ArgumentNullException(nameof(transformer));
            T[] old = Volatile.Read(ref location.array);
            while (true)
            {
                T[] next = transformer(new ImmutableArray<T>(old), transformerArgument).array;
                if (ReferenceEquals(old, next)) return false;
                T[] seen = Interlocked.CompareExchange(ref location.array, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static ImmutableArray<T> InterlockedExchange<T>(ref ImmutableArray<T> location, ImmutableArray<T> value)
            => new ImmutableArray<T>(Interlocked.Exchange(ref location.array, value.array));

        public static ImmutableArray<T> InterlockedCompareExchange<T>(ref ImmutableArray<T> location, ImmutableArray<T> value, ImmutableArray<T> comparand)
            => new ImmutableArray<T>(Interlocked.CompareExchange(ref location.array, value.array, comparand.array));

        public static bool InterlockedInitialize<T>(ref ImmutableArray<T> location, ImmutableArray<T> value)
            => InterlockedCompareExchange(ref location, value, default).IsDefault;

        public static TValue GetOrAdd<TKey, TValue, TArg>(ref ImmutableDictionary<TKey, TValue> location, TKey key, Func<TKey, TArg, TValue> valueFactory, TArg factoryArgument)
        {
            if (valueFactory == null) throw new ArgumentNullException(nameof(valueFactory));
            var map = Volatile.Read(ref location);
            if (map == null) throw new ArgumentNullException(nameof(location));
            if (map.TryGetValue(key, out var value)) return value;
            value = valueFactory(key, factoryArgument);
            return GetOrAdd(ref location, key, value);
        }

        public static TValue GetOrAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, Func<TKey, TValue> valueFactory)
        {
            if (valueFactory == null) throw new ArgumentNullException(nameof(valueFactory));
            var map = Volatile.Read(ref location);
            if (map == null) throw new ArgumentNullException(nameof(location));
            if (map.TryGetValue(key, out var value)) return value;
            value = valueFactory(key);
            return GetOrAdd(ref location, key, value);
        }

        public static TValue GetOrAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, TValue value)
        {
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            while (true)
            {
                if (old.TryGetValue(key, out var existing)) return existing;
                var next = old.Add(key, value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return value;
                old = seen;
            }
        }

        public static TValue AddOrUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, Func<TKey, TValue> addValueFactory, Func<TKey, TValue, TValue> updateValueFactory)
        {
            if (addValueFactory == null) throw new ArgumentNullException(nameof(addValueFactory));
            if (updateValueFactory == null) throw new ArgumentNullException(nameof(updateValueFactory));
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            while (true)
            {
                TValue value = old.TryGetValue(key, out var existing) ? updateValueFactory(key, existing) : addValueFactory(key);
                var next = old.SetItem(key, value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return value;
                old = seen;
            }
        }

        public static TValue AddOrUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, TValue addValue, Func<TKey, TValue, TValue> updateValueFactory)
        {
            if (updateValueFactory == null) throw new ArgumentNullException(nameof(updateValueFactory));
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            while (true)
            {
                TValue value = old.TryGetValue(key, out var existing) ? updateValueFactory(key, existing) : addValue;
                var next = old.SetItem(key, value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return value;
                old = seen;
            }
        }

        public static bool TryAdd<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, TValue value)
        {
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            while (true)
            {
                if (old.ContainsKey(key)) return false;
                var next = old.Add(key, value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static bool TryUpdate<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, TValue newValue, TValue comparisonValue)
        {
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            var comparer = EqualityComparer<TValue>.Default;
            while (true)
            {
                if (!old.TryGetValue(key, out var existing) || !comparer.Equals(existing, comparisonValue)) return false;
                var next = old.SetItem(key, newValue);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static bool TryRemove<TKey, TValue>(ref ImmutableDictionary<TKey, TValue> location, TKey key, out TValue value)
        {
            var old = Volatile.Read(ref location);
            if (old == null) throw new ArgumentNullException(nameof(location));
            while (true)
            {
                if (!old.TryGetValue(key, out value)) return false;
                var next = old.Remove(key);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static void Push<T>(ref ImmutableStack<T> location, T value)
        {
            var old = Volatile.Read(ref location);
            while (true)
            {
                var next = old.Push(value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return;
                old = seen;
            }
        }

        public static bool TryPop<T>(ref ImmutableStack<T> location, out T value)
        {
            var old = Volatile.Read(ref location);
            while (true)
            {
                if (old.IsEmpty)
                {
                    value = default;
                    return false;
                }
                var next = old.Pop(out value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }

        public static void Enqueue<T>(ref ImmutableQueue<T> location, T value)
        {
            var old = Volatile.Read(ref location);
            while (true)
            {
                var next = old.Enqueue(value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return;
                old = seen;
            }
        }

        public static bool TryDequeue<T>(ref ImmutableQueue<T> location, out T value)
        {
            var old = Volatile.Read(ref location);
            while (true)
            {
                if (old.IsEmpty)
                {
                    value = default;
                    return false;
                }
                var next = old.Dequeue(out value);
                var seen = Interlocked.CompareExchange(ref location, next, old);
                if (ReferenceEquals(seen, old)) return true;
                old = seen;
            }
        }
    }
}
