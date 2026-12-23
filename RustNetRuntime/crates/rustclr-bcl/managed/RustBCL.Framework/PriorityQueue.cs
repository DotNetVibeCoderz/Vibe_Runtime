// PriorityQueue<TElement, TPriority>: a heap where a node has four children,
// as .NET's is. Elements of the same priority come out in the order this shape
// gives them, so the shape is part of what a program sees.

using System.Diagnostics.CodeAnalysis;

namespace System.Collections.Generic
{
    public class PriorityQueue<TElement, TPriority>
    {
        TElement[] _elements;
        TPriority[] _priorities;
        int _size, _version;
        readonly IComparer<TPriority> _comparer;
        UnorderedItemsCollection _unordered;

        public PriorityQueue() : this(0, null) { }
        public PriorityQueue(int initialCapacity) : this(initialCapacity, null) { }
        public PriorityQueue(IComparer<TPriority> comparer) : this(0, comparer) { }
        public PriorityQueue(int initialCapacity, IComparer<TPriority> comparer)
        {
            if (initialCapacity < 0) throw new ArgumentOutOfRangeException(nameof(initialCapacity));
            _elements = new TElement[initialCapacity];
            _priorities = new TPriority[initialCapacity];
            _comparer = comparer ?? Comparer<TPriority>.Default;
        }
        public PriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items) : this(items, null) { }
        public PriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items, IComparer<TPriority> comparer) : this(0, comparer)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            Fill(items);
        }

        public int Count => _size;
        public int Capacity => _elements.Length;
        public IComparer<TPriority> Comparer => _comparer;
        public UnorderedItemsCollection UnorderedItems => _unordered ??= new UnorderedItemsCollection(this);

        public int EnsureCapacity(int capacity)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (_elements.Length < capacity) Grow(capacity);
            return _elements.Length;
        }

        void Grow(int least)
        {
            int size = Math.Max(Math.Max(2 * _elements.Length, _elements.Length + 4), least);
            Array.Resize(ref _elements, size);
            Array.Resize(ref _priorities, size);
        }

        void Fill(IEnumerable<(TElement Element, TPriority Priority)> items)
        {
            foreach (var (element, priority) in items)
            {
                if (_size == _elements.Length) Grow(_size + 1);
                _elements[_size] = element;
                _priorities[_size++] = priority;
            }
            if (_size > 1)
                for (int i = (_size - 2) >> 2; i >= 0; i--) Down(_elements[i], _priorities[i], i);
            _version++;
        }

        public void Enqueue(TElement element, TPriority priority)
        {
            if (_size == _elements.Length) Grow(_size + 1);
            _version++;
            Up(element, priority, _size++);
        }

        public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (_size == 0) { Fill(items); return; }
            foreach (var (element, priority) in items) Enqueue(element, priority);
        }

        public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
        {
            if (elements == null) throw new ArgumentNullException(nameof(elements));
            foreach (var element in elements) Enqueue(element, priority);
        }

        public TElement Peek() => _size > 0 ? _elements[0] : throw new InvalidOperationException("Queue empty.");
        public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        {
            if (_size == 0) { element = default; priority = default; return false; }
            element = _elements[0];
            priority = _priorities[0];
            return true;
        }

        public TElement Dequeue()
        {
            TElement first = Peek();
            TakeFirst();
            return first;
        }

        public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
        {
            if (!TryPeek(out element, out priority)) return false;
            TakeFirst();
            return true;
        }

        void TakeFirst()
        {
            int last = --_size;
            _version++;
            if (last > 0) Down(_elements[last], _priorities[last], 0);
            _elements[last] = default;
            _priorities[last] = default;
        }

        public TElement DequeueEnqueue(TElement element, TPriority priority)
        {
            TElement first = Peek();
            Down(element, priority, 0);
            _version++;
            return first;
        }

        public TElement EnqueueDequeue(TElement element, TPriority priority)
        {
            if (_size == 0 || _comparer.Compare(priority, _priorities[0]) <= 0) return element;
            return DequeueEnqueue(element, priority);
        }

        public bool Remove(TElement element, [MaybeNullWhen(false)] out TElement removedElement, [MaybeNullWhen(false)] out TPriority priority, IEqualityComparer<TElement> equalityComparer = null)
        {
            equalityComparer ??= EqualityComparer<TElement>.Default;
            for (int i = 0; i < _size; i++)
            {
                if (!equalityComparer.Equals(element, _elements[i])) continue;
                removedElement = _elements[i];
                priority = _priorities[i];
                int last = --_size;
                if (i < last)
                {
                    if (_comparer.Compare(_priorities[last], priority) < 0) Up(_elements[last], _priorities[last], i);
                    else Down(_elements[last], _priorities[last], i);
                }
                _elements[last] = default;
                _priorities[last] = default;
                _version++;
                return true;
            }
            removedElement = default;
            priority = default;
            return false;
        }

        public void Clear()
        {
            Array.Clear(_elements, 0, _size);
            Array.Clear(_priorities, 0, _size);
            _size = 0;
            _version++;
        }

        public void TrimExcess()
        {
            Array.Resize(ref _elements, _size);
            Array.Resize(ref _priorities, _size);
            _version++;
        }

        void Up(TElement element, TPriority priority, int at)
        {
            while (at > 0)
            {
                int parent = (at - 1) >> 2;
                if (_comparer.Compare(priority, _priorities[parent]) >= 0) break;
                _elements[at] = _elements[parent];
                _priorities[at] = _priorities[parent];
                at = parent;
            }
            _elements[at] = element;
            _priorities[at] = priority;
        }

        void Down(TElement element, TPriority priority, int at)
        {
            for (int child; (child = (at << 2) + 1) < _size;)
            {
                int least = child, end = Math.Min(child + 4, _size);
                while (++child < end)
                    if (_comparer.Compare(_priorities[child], _priorities[least]) < 0) least = child;
                if (_comparer.Compare(priority, _priorities[least]) <= 0) break;
                _elements[at] = _elements[least];
                _priorities[at] = _priorities[least];
                at = least;
            }
            _elements[at] = element;
            _priorities[at] = priority;
        }

        public sealed class UnorderedItemsCollection : IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
        {
            readonly PriorityQueue<TElement, TPriority> _queue;
            internal UnorderedItemsCollection(PriorityQueue<TElement, TPriority> queue) { _queue = queue; }
            public int Count => _queue._size;
            object ICollection.SyncRoot => this;
            bool ICollection.IsSynchronized => false;

            void ICollection.CopyTo(Array array, int index)
            {
                if (array == null) throw new ArgumentNullException(nameof(array));
                for (int i = 0; i < _queue._size; i++) array.SetValue((_queue._elements[i], _queue._priorities[i]), index + i);
            }

            public Enumerator GetEnumerator() => new Enumerator(_queue);
            IEnumerator<(TElement Element, TPriority Priority)> IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() => new Enumerator(_queue);
            IEnumerator IEnumerable.GetEnumerator() => new Enumerator(_queue);

            public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
            {
                readonly PriorityQueue<TElement, TPriority> _queue;
                readonly int _version;
                int _at;

                internal Enumerator(PriorityQueue<TElement, TPriority> queue) { _queue = queue; _version = queue._version; _at = -1; }
                public (TElement Element, TPriority Priority) Current => (_queue._elements[_at], _queue._priorities[_at]);
                object IEnumerator.Current => Current;
                public void Dispose() { }

                public bool MoveNext()
                {
                    if (_version != _queue._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                    if (_at + 1 >= _queue._size) return false;
                    _at++;
                    return true;
                }

                void IEnumerator.Reset() { _at = -1; }
            }
        }
    }
}
