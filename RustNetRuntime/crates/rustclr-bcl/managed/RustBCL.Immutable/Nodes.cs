using System.Collections.Generic;

namespace System.Collections.Immutable
{
    // The persistent trees every collection here is built on. A node never
    // changes once made; an operation copies the path from the root to what
    // it touched and shares everything else, so an old version stays valid
    // and costs nothing to keep. `null` is the empty tree.

    /// <summary>An AVL tree addressed by position — ImmutableList's shape.</summary>
    internal sealed class ListNode<T>
    {
        internal readonly T Key;
        internal readonly ListNode<T> Left;
        internal readonly ListNode<T> Right;
        internal readonly int Height;
        internal readonly int Count;

        internal ListNode(T key, ListNode<T> left, ListNode<T> right)
        {
            Key = key;
            Left = left;
            Right = right;
            int hl = left == null ? 0 : left.Height;
            int hr = right == null ? 0 : right.Height;
            Height = 1 + (hl > hr ? hl : hr);
            Count = 1 + (left == null ? 0 : left.Count) + (right == null ? 0 : right.Count);
        }

        internal static int H(ListNode<T> n) => n == null ? 0 : n.Height;
        internal static int C(ListNode<T> n) => n == null ? 0 : n.Count;

        private static ListNode<T> Balance(T key, ListNode<T> l, ListNode<T> r)
        {
            int hl = H(l), hr = H(r);
            if (hl > hr + 1)
            {
                if (H(l.Left) >= H(l.Right))
                    return new ListNode<T>(l.Key, l.Left, new ListNode<T>(key, l.Right, r));
                var lr = l.Right;
                return new ListNode<T>(lr.Key, new ListNode<T>(l.Key, l.Left, lr.Left), new ListNode<T>(key, lr.Right, r));
            }
            if (hr > hl + 1)
            {
                if (H(r.Right) >= H(r.Left))
                    return new ListNode<T>(r.Key, new ListNode<T>(key, l, r.Left), r.Right);
                var rl = r.Left;
                return new ListNode<T>(rl.Key, new ListNode<T>(key, l, rl.Left), new ListNode<T>(r.Key, rl.Right, r.Right));
            }
            return new ListNode<T>(key, l, r);
        }

        internal static ListNode<T> NodeAt(ListNode<T> node, int index)
        {
            while (true)
            {
                int lc = C(node.Left);
                if (index < lc) node = node.Left;
                else if (index > lc) { index -= lc + 1; node = node.Right; }
                else return node;
            }
        }

        internal static T Get(ListNode<T> node, int index)
        {
            while (true)
            {
                int lc = C(node.Left);
                if (index < lc) node = node.Left;
                else if (index > lc) { index -= lc + 1; node = node.Right; }
                else return node.Key;
            }
        }

        internal static ListNode<T> Insert(ListNode<T> node, int index, T item)
        {
            if (node == null) return new ListNode<T>(item, null, null);
            int lc = C(node.Left);
            if (index <= lc) return Balance(node.Key, Insert(node.Left, index, item), node.Right);
            return Balance(node.Key, node.Left, Insert(node.Right, index - lc - 1, item));
        }

        internal static ListNode<T> RemoveAt(ListNode<T> node, int index)
        {
            int lc = C(node.Left);
            if (index < lc) return Balance(node.Key, RemoveAt(node.Left, index), node.Right);
            if (index > lc) return Balance(node.Key, node.Left, RemoveAt(node.Right, index - lc - 1));
            if (node.Left == null) return node.Right;
            if (node.Right == null) return node.Left;
            T successor = Get(node.Right, 0);
            return Balance(successor, node.Left, RemoveAt(node.Right, 0));
        }

        internal static ListNode<T> SetItem(ListNode<T> node, int index, T item)
        {
            int lc = C(node.Left);
            if (index < lc) return new ListNode<T>(node.Key, SetItem(node.Left, index, item), node.Right);
            if (index > lc) return new ListNode<T>(node.Key, node.Left, SetItem(node.Right, index - lc - 1, item));
            return new ListNode<T>(item, node.Left, node.Right);
        }

        /// <summary>A balanced tree of <paramref name="count"/> items from <paramref name="start"/>.</summary>
        internal static ListNode<T> FromArray(T[] items, int start, int count)
        {
            if (count == 0) return null;
            int half = count / 2;
            return new ListNode<T>(items[start + half], FromArray(items, start, half), FromArray(items, start + half + 1, count - half - 1));
        }

        internal static T[] ToArray(ListNode<T> node)
        {
            var result = new T[C(node)];
            int i = 0;
            Fill(node, result, ref i);
            return result;
        }

        private static void Fill(ListNode<T> node, T[] into, ref int i)
        {
            while (node != null)
            {
                Fill(node.Left, into, ref i);
                into[i++] = node.Key;
                node = node.Right;
            }
        }
    }

    /// <summary>
    /// An AVL tree ordered by a comparer — the sorted collections, and the
    /// hashed ones keyed by hash code. Each node knows its subtree's size, so
    /// a sorted set can be indexed.
    /// </summary>
    internal sealed class SortedNode<TKey, TValue>
    {
        internal readonly TKey Key;
        internal readonly TValue Value;
        internal readonly SortedNode<TKey, TValue> Left;
        internal readonly SortedNode<TKey, TValue> Right;
        internal readonly int Height;
        internal readonly int Count;

        internal SortedNode(TKey key, TValue value, SortedNode<TKey, TValue> left, SortedNode<TKey, TValue> right)
        {
            Key = key;
            Value = value;
            Left = left;
            Right = right;
            int hl = left == null ? 0 : left.Height;
            int hr = right == null ? 0 : right.Height;
            Height = 1 + (hl > hr ? hl : hr);
            Count = 1 + (left == null ? 0 : left.Count) + (right == null ? 0 : right.Count);
        }

        internal static int H(SortedNode<TKey, TValue> n) => n == null ? 0 : n.Height;
        internal static int C(SortedNode<TKey, TValue> n) => n == null ? 0 : n.Count;

        private static SortedNode<TKey, TValue> Make(SortedNode<TKey, TValue> n, SortedNode<TKey, TValue> l, SortedNode<TKey, TValue> r)
            => new SortedNode<TKey, TValue>(n.Key, n.Value, l, r);

        private static SortedNode<TKey, TValue> Balance(SortedNode<TKey, TValue> n, SortedNode<TKey, TValue> l, SortedNode<TKey, TValue> r)
        {
            int hl = H(l), hr = H(r);
            if (hl > hr + 1)
            {
                if (H(l.Left) >= H(l.Right)) return Make(l, l.Left, Make(n, l.Right, r));
                var lr = l.Right;
                return Make(lr, Make(l, l.Left, lr.Left), Make(n, lr.Right, r));
            }
            if (hr > hl + 1)
            {
                if (H(r.Right) >= H(r.Left)) return Make(r, Make(n, l, r.Left), r.Right);
                var rl = r.Left;
                return Make(rl, Make(n, l, rl.Left), Make(r, rl.Right, r.Right));
            }
            return Make(n, l, r);
        }

        internal static SortedNode<TKey, TValue> Find(SortedNode<TKey, TValue> node, TKey key, IComparer<TKey> comparer)
        {
            while (node != null)
            {
                int c = comparer.Compare(key, node.Key);
                if (c == 0) return node;
                node = c < 0 ? node.Left : node.Right;
            }
            return null;
        }

        /// <summary>Adds <paramref name="key"/>, or replaces the node already holding it.</summary>
        internal static SortedNode<TKey, TValue> Set(SortedNode<TKey, TValue> node, TKey key, TValue value, IComparer<TKey> comparer)
        {
            if (node == null) return new SortedNode<TKey, TValue>(key, value, null, null);
            int c = comparer.Compare(key, node.Key);
            if (c < 0) return Balance(node, Set(node.Left, key, value, comparer), node.Right);
            if (c > 0) return Balance(node, node.Left, Set(node.Right, key, value, comparer));
            return new SortedNode<TKey, TValue>(node.Key, value, node.Left, node.Right);
        }

        /// <summary>Removes <paramref name="key"/>, which must be present.</summary>
        internal static SortedNode<TKey, TValue> Remove(SortedNode<TKey, TValue> node, TKey key, IComparer<TKey> comparer)
        {
            int c = comparer.Compare(key, node.Key);
            if (c < 0) return Balance(node, Remove(node.Left, key, comparer), node.Right);
            if (c > 0) return Balance(node, node.Left, Remove(node.Right, key, comparer));
            if (node.Left == null) return node.Right;
            if (node.Right == null) return node.Left;
            var successor = node.Right;
            while (successor.Left != null) successor = successor.Left;
            return Balance(successor, node.Left, RemoveMin(node.Right));
        }

        private static SortedNode<TKey, TValue> RemoveMin(SortedNode<TKey, TValue> node)
        {
            if (node.Left == null) return node.Right;
            return Balance(node, RemoveMin(node.Left), node.Right);
        }

        internal static SortedNode<TKey, TValue> At(SortedNode<TKey, TValue> node, int index)
        {
            while (true)
            {
                int lc = C(node.Left);
                if (index < lc) node = node.Left;
                else if (index > lc) { index -= lc + 1; node = node.Right; }
                else return node;
            }
        }

        /// <summary>
        /// The index of <paramref name="key"/>, or the bitwise complement of
        /// the index it would take — as <c>List&lt;T&gt;.BinarySearch</c> answers.
        /// </summary>
        internal static int IndexOf(SortedNode<TKey, TValue> node, TKey key, IComparer<TKey> comparer)
        {
            int before = 0;
            while (node != null)
            {
                int c = comparer.Compare(key, node.Key);
                if (c == 0) return before + C(node.Left);
                if (c < 0) node = node.Left;
                else { before += C(node.Left) + 1; node = node.Right; }
            }
            return ~before;
        }

        /// <summary>A balanced tree from keys already sorted and distinct.</summary>
        internal static SortedNode<TKey, TValue> FromSorted(TKey[] keys, TValue[] values, int start, int count)
        {
            if (count == 0) return null;
            int half = count / 2;
            int mid = start + half;
            return new SortedNode<TKey, TValue>(
                keys[mid], values == null ? default : values[mid],
                FromSorted(keys, values, start, half),
                FromSorted(keys, values, mid + 1, count - half - 1));
        }

        /// <summary>The nodes in order, or in reverse.</summary>
        internal static SortedNode<TKey, TValue>[] InOrder(SortedNode<TKey, TValue> node, bool reverse)
        {
            var result = new SortedNode<TKey, TValue>[C(node)];
            int i = 0;
            Fill(node, result, ref i);
            if (reverse) Array.Reverse(result);
            return result;
        }

        private static void Fill(SortedNode<TKey, TValue> node, SortedNode<TKey, TValue>[] into, ref int i)
        {
            while (node != null)
            {
                Fill(node.Left, into, ref i);
                into[i++] = node;
                node = node.Right;
            }
        }
    }

    /// <summary>Orders hash codes as signed integers, as .NET's hashed collections do.</summary>
    internal sealed class HashOrder : IComparer<int>
    {
        internal static readonly HashOrder Instance = new HashOrder();
        public int Compare(int x, int y) => x < y ? -1 : x > y ? 1 : 0;
    }

    /// <summary>A walk over a tree that is read one node at a time.</summary>
    internal struct TreeWalk<TKey, TValue>
    {
        private readonly SortedNode<TKey, TValue> _root;
        private SortedNode<TKey, TValue>[] _stack;
        private int _depth;
        private SortedNode<TKey, TValue> _current;

        internal TreeWalk(SortedNode<TKey, TValue> root)
        {
            _root = root;
            _stack = null;
            _depth = 0;
            _current = null;
            Reset();
        }

        internal SortedNode<TKey, TValue> Current => _current;

        internal void Reset()
        {
            _stack = new SortedNode<TKey, TValue>[SortedNode<TKey, TValue>.H(_root) + 1];
            _depth = 0;
            _current = null;
            PushLeft(_root);
        }

        private void PushLeft(SortedNode<TKey, TValue> node)
        {
            while (node != null)
            {
                _stack[_depth++] = node;
                node = node.Left;
            }
        }

        internal bool MoveNext()
        {
            if (_stack == null || _depth == 0)
            {
                _current = null;
                return false;
            }
            var node = _stack[--_depth];
            _current = node;
            PushLeft(node.Right);
            return true;
        }
    }

    /// <summary>The same walk over a positional tree.</summary>
    internal struct ListWalk<T>
    {
        private readonly ListNode<T> _root;
        private ListNode<T>[] _stack;
        private int _depth;
        private ListNode<T> _current;

        internal ListWalk(ListNode<T> root)
        {
            _root = root;
            _stack = null;
            _depth = 0;
            _current = null;
            Reset();
        }

        internal T Current => _current.Key;
        internal bool Started => _current != null;

        internal void Reset()
        {
            _stack = new ListNode<T>[ListNode<T>.H(_root) + 1];
            _depth = 0;
            _current = null;
            var node = _root;
            while (node != null)
            {
                _stack[_depth++] = node;
                node = node.Left;
            }
        }

        internal bool MoveNext()
        {
            if (_stack == null || _depth == 0)
            {
                _current = null;
                return false;
            }
            var node = _stack[--_depth];
            _current = node;
            var right = node.Right;
            while (right != null)
            {
                _stack[_depth++] = right;
                right = right.Left;
            }
            return true;
        }
    }

    /// <summary>The messages .NET's implementation throws with.</summary>
    internal static class Errors
    {
        internal const string EmptyInstance = "This operation does not apply to an empty instance.";

        internal static Exception DuplicateKey(object key)
            => new ArgumentException("An element with the same key but a different value already exists. Key: '" + key + "'");

        internal static Exception KeyNotFound(object key)
            => new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");

        internal static Exception OutOfRange(string parameter)
            => new ArgumentOutOfRangeException(parameter);

        internal static Exception ReadOnly() => new NotSupportedException("Collection is read-only.");
    }
}
