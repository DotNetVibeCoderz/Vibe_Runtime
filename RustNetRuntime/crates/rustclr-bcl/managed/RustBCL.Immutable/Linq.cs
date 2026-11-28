using System.Collections.Generic;
using System.Collections.Immutable;

namespace System.Linq
{
    /// <summary>
    /// LINQ over an <see cref="ImmutableArray{T}"/> without boxing it. These
    /// win overload resolution over <c>Enumerable</c>'s for an ImmutableArray
    /// receiver, so a program compiled against .NET names them — and where an
    /// answer is "no such element", the error is <c>Enumerable</c>'s own,
    /// as on .NET.
    /// </summary>
    public static class ImmutableArrayExtensions
    {
        public static IEnumerable<TResult> Select<T, TResult>(this ImmutableArray<T> immutableArray, Func<T, TResult> selector)
        {
            var array = immutableArray.array;
            if (array == null) throw new NullReferenceException();
            if (selector == null) throw new ArgumentNullException(nameof(selector));
            return Enumerable.Select(array, selector);
        }

        public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this ImmutableArray<TSource> immutableArray, Func<TSource, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            var array = immutableArray.array;
            if (array == null) throw new NullReferenceException();
            if (collectionSelector == null) throw new ArgumentNullException(nameof(collectionSelector));
            if (resultSelector == null) throw new ArgumentNullException(nameof(resultSelector));
            return Enumerable.SelectMany(array, collectionSelector, resultSelector);
        }

        public static IEnumerable<T> Where<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            var array = immutableArray.array;
            if (array == null) throw new NullReferenceException();
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return Enumerable.Where(array, predicate);
        }

        public static bool Any<T>(this ImmutableArray<T> immutableArray) => immutableArray.Length > 0;

        public static bool Any<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            foreach (var item in immutableArray.array)
            {
                if (predicate(item)) return true;
            }
            return false;
        }

        public static bool All<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            foreach (var item in immutableArray.array)
            {
                if (!predicate(item)) return false;
            }
            return true;
        }

        public static bool SequenceEqual<TDerived, TBase>(this ImmutableArray<TBase> immutableArray, ImmutableArray<TDerived> items, IEqualityComparer<TBase> comparer = null) where TDerived : TBase
        {
            var self = immutableArray.array;
            var other = items.array;
            if (self == null || other == null) throw new NullReferenceException();
            if (ReferenceEquals(self, other)) return true;
            if (self.Length != other.Length) return false;
            comparer = comparer ?? EqualityComparer<TBase>.Default;
            for (int i = 0; i < self.Length; i++)
            {
                if (!comparer.Equals(self[i], other[i])) return false;
            }
            return true;
        }

        public static bool SequenceEqual<TDerived, TBase>(this ImmutableArray<TBase> immutableArray, IEnumerable<TDerived> items, IEqualityComparer<TBase> comparer = null) where TDerived : TBase
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var self = immutableArray.array;
            if (self == null) throw new NullReferenceException();
            comparer = comparer ?? EqualityComparer<TBase>.Default;
            int i = 0;
            foreach (var item in items)
            {
                if (i == self.Length || !comparer.Equals(self[i], item)) return false;
                i++;
            }
            return i == self.Length;
        }

        public static bool SequenceEqual<TDerived, TBase>(this ImmutableArray<TBase> immutableArray, ImmutableArray<TDerived> items, Func<TBase, TBase, bool> predicate) where TDerived : TBase
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            var self = immutableArray.array;
            var other = items.array;
            if (self == null || other == null) throw new NullReferenceException();
            if (ReferenceEquals(self, other)) return true;
            if (self.Length != other.Length) return false;
            for (int i = 0; i < self.Length; i++)
            {
                if (!predicate(self[i], other[i])) return false;
            }
            return true;
        }

        public static T Aggregate<T>(this ImmutableArray<T> immutableArray, Func<T, T, T> func)
        {
            if (func == null) throw new ArgumentNullException(nameof(func));
            var array = immutableArray.array;
            if (array.Length == 0) return default;
            T result = array[0];
            for (int i = 1; i < array.Length; i++) result = func(result, array[i]);
            return result;
        }

        public static TAccumulate Aggregate<TAccumulate, T>(this ImmutableArray<T> immutableArray, TAccumulate seed, Func<TAccumulate, T, TAccumulate> func)
        {
            if (func == null) throw new ArgumentNullException(nameof(func));
            TAccumulate result = seed;
            foreach (var item in immutableArray.array) result = func(result, item);
            return result;
        }

        public static TResult Aggregate<TAccumulate, TResult, T>(this ImmutableArray<T> immutableArray, TAccumulate seed, Func<TAccumulate, T, TAccumulate> func, Func<TAccumulate, TResult> resultSelector)
        {
            if (resultSelector == null) throw new ArgumentNullException(nameof(resultSelector));
            return resultSelector(Aggregate(immutableArray, seed, func));
        }

        public static T ElementAt<T>(this ImmutableArray<T> immutableArray, int index) => immutableArray[index];

        public static T ElementAtOrDefault<T>(this ImmutableArray<T> immutableArray, int index)
            => index < 0 || index >= immutableArray.Length ? default : immutableArray[index];

        public static T First<T>(this ImmutableArray<T> immutableArray)
            => immutableArray.Length > 0 ? immutableArray[0] : Enumerable.First(immutableArray.array);

        public static T First<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return Enumerable.First(immutableArray.array, predicate);
        }

        public static T FirstOrDefault<T>(this ImmutableArray<T> immutableArray)
            => immutableArray.array.Length > 0 ? immutableArray.array[0] : default;

        public static T FirstOrDefault<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            foreach (var item in immutableArray.array)
            {
                if (predicate(item)) return item;
            }
            return default;
        }

        public static T Last<T>(this ImmutableArray<T> immutableArray)
            => immutableArray.Length > 0 ? immutableArray[immutableArray.Length - 1] : Enumerable.Last(immutableArray.array);

        public static T Last<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return Enumerable.Last(immutableArray.array, predicate);
        }

        public static T LastOrDefault<T>(this ImmutableArray<T> immutableArray)
        {
            var array = immutableArray.array;
            return array.Length > 0 ? array[array.Length - 1] : default;
        }

        public static T LastOrDefault<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            var array = immutableArray.array;
            for (int i = array.Length - 1; i >= 0; i--)
            {
                if (predicate(array[i])) return array[i];
            }
            return default;
        }

        public static T Single<T>(this ImmutableArray<T> immutableArray) => Enumerable.Single(immutableArray.array);

        public static T Single<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return Enumerable.Single(immutableArray.array, predicate);
        }

        public static T SingleOrDefault<T>(this ImmutableArray<T> immutableArray) => Enumerable.SingleOrDefault(immutableArray.array);

        public static T SingleOrDefault<T>(this ImmutableArray<T> immutableArray, Func<T, bool> predicate)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return Enumerable.SingleOrDefault(immutableArray.array, predicate);
        }

        public static Dictionary<TKey, T> ToDictionary<TKey, T>(this ImmutableArray<T> immutableArray, Func<T, TKey> keySelector)
            => ToDictionary(immutableArray, keySelector, EqualityComparer<TKey>.Default);

        public static Dictionary<TKey, T> ToDictionary<TKey, T>(this ImmutableArray<T> immutableArray, Func<T, TKey> keySelector, IEqualityComparer<TKey> comparer)
        {
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            var result = new Dictionary<TKey, T>(immutableArray.Length, comparer);
            foreach (var item in immutableArray.array) result.Add(keySelector(item), item);
            return result;
        }

        public static Dictionary<TKey, TElement> ToDictionary<TKey, TElement, T>(this ImmutableArray<T> immutableArray, Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
            => ToDictionary(immutableArray, keySelector, elementSelector, EqualityComparer<TKey>.Default);

        public static Dictionary<TKey, TElement> ToDictionary<TKey, TElement, T>(this ImmutableArray<T> immutableArray, Func<T, TKey> keySelector, Func<T, TElement> elementSelector, IEqualityComparer<TKey> comparer)
        {
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            if (elementSelector == null) throw new ArgumentNullException(nameof(elementSelector));
            var result = new Dictionary<TKey, TElement>(immutableArray.Length, comparer);
            foreach (var item in immutableArray.array) result.Add(keySelector(item), elementSelector(item));
            return result;
        }

        public static T[] ToArray<T>(this ImmutableArray<T> immutableArray)
        {
            var array = immutableArray.array;
            if (array == null) throw new NullReferenceException();
            return array.Length == 0 ? array : (T[])array.Clone();
        }

        public static bool Any<T>(this ImmutableArray<T>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.Count > 0;
        }

        public static T First<T>(this ImmutableArray<T>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (builder.Count == 0) throw new InvalidOperationException("Sequence contains no elements");
            return builder[0];
        }

        public static T FirstOrDefault<T>(this ImmutableArray<T>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.Count > 0 ? builder[0] : default;
        }

        public static T Last<T>(this ImmutableArray<T>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (builder.Count == 0) throw new InvalidOperationException("Sequence contains no elements");
            return builder[builder.Count - 1];
        }

        public static T LastOrDefault<T>(this ImmutableArray<T>.Builder builder)
        {
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            return builder.Count > 0 ? builder[builder.Count - 1] : default;
        }
    }
}
