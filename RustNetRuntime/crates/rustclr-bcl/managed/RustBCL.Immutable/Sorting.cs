using System.Collections.Generic;

namespace System.Collections.Immutable
{
    /// <summary>
    /// .NET's introspective sort (<c>ArraySortHelper&lt;T&gt;</c>), step for step.
    /// </summary>
    /// <remarks>
    /// The sort is not stable, so two items that compare equal can come out
    /// either way round — and which way is decided by the algorithm. Using
    /// the runtime's own sort would order such items differently from .NET,
    /// observably, in any list of records sorted by one field. The same
    /// pivots, the same threshold and the same heap fallback give the same
    /// answer.
    /// </remarks>
    internal static class Sorting
    {
        private const int InsertionThreshold = 16;

        internal static void Sort<T>(T[] keys, int index, int count, IComparer<T> comparer)
        {
            comparer = comparer ?? Comparer<T>.Default;
            Sort(keys, index, count, comparer.Compare);
        }

        internal static void Sort<T>(T[] keys, int index, int count, Comparison<T> comparison)
        {
            if (count < 2) return;
            int log2 = 0;
            for (uint n = (uint)count; n > 1; n >>= 1) log2++;
            IntroSort(keys, index, count, 2 * (log2 + 1), comparison);
        }

        private static void IntroSort<T>(T[] keys, int lo, int size, int depthLimit, Comparison<T> c)
        {
            while (size > 1)
            {
                if (size <= InsertionThreshold)
                {
                    if (size == 2)
                    {
                        SwapIfGreater(keys, c, lo, lo + 1);
                        return;
                    }
                    if (size == 3)
                    {
                        SwapIfGreater(keys, c, lo, lo + 1);
                        SwapIfGreater(keys, c, lo, lo + 2);
                        SwapIfGreater(keys, c, lo + 1, lo + 2);
                        return;
                    }
                    InsertionSort(keys, lo, size, c);
                    return;
                }
                if (depthLimit == 0)
                {
                    HeapSort(keys, lo, size, c);
                    return;
                }
                depthLimit--;
                int p = PickPivotAndPartition(keys, lo, size, c);
                IntroSort(keys, lo + p + 1, size - (p + 1), depthLimit, c);
                size = p;
            }
        }

        private static void SwapIfGreater<T>(T[] keys, Comparison<T> c, int i, int j)
        {
            if (c(keys[i], keys[j]) > 0)
            {
                T t = keys[i];
                keys[i] = keys[j];
                keys[j] = t;
            }
        }

        private static void Swap<T>(T[] keys, int i, int j)
        {
            T t = keys[i];
            keys[i] = keys[j];
            keys[j] = t;
        }

        /// <returns>The pivot's index relative to <paramref name="lo"/>.</returns>
        private static int PickPivotAndPartition<T>(T[] keys, int lo, int size, Comparison<T> c)
        {
            int hi = size - 1;
            int middle = hi >> 1;
            SwapIfGreater(keys, c, lo, lo + middle);
            SwapIfGreater(keys, c, lo, lo + hi);
            SwapIfGreater(keys, c, lo + middle, lo + hi);
            T pivot = keys[lo + middle];
            Swap(keys, lo + middle, lo + hi - 1);
            int left = 0, right = hi - 1;
            while (left < right)
            {
                while (c(keys[lo + ++left], pivot) < 0) { }
                while (c(pivot, keys[lo + --right]) < 0) { }
                if (left >= right) break;
                Swap(keys, lo + left, lo + right);
            }
            if (left != hi - 1) Swap(keys, lo + left, lo + hi - 1);
            return left;
        }

        private static void HeapSort<T>(T[] keys, int lo, int n, Comparison<T> c)
        {
            for (int i = n >> 1; i >= 1; i--) DownHeap(keys, lo, i, n, c);
            for (int i = n; i > 1; i--)
            {
                Swap(keys, lo, lo + i - 1);
                DownHeap(keys, lo, 1, i - 1, c);
            }
        }

        private static void DownHeap<T>(T[] keys, int lo, int i, int n, Comparison<T> c)
        {
            T d = keys[lo + i - 1];
            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && c(keys[lo + child - 1], keys[lo + child]) < 0) child++;
                if (!(c(d, keys[lo + child - 1]) < 0)) break;
                keys[lo + i - 1] = keys[lo + child - 1];
                i = child;
            }
            keys[lo + i - 1] = d;
        }

        private static void InsertionSort<T>(T[] keys, int lo, int size, Comparison<T> c)
        {
            for (int i = 0; i < size - 1; i++)
            {
                T t = keys[lo + i + 1];
                int j = i;
                while (j >= 0 && c(t, keys[lo + j]) < 0)
                {
                    keys[lo + j + 1] = keys[lo + j];
                    j--;
                }
                keys[lo + j + 1] = t;
            }
        }
    }
}
