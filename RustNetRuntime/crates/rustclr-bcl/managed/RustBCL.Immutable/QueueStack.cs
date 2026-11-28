using System.Collections.Generic;

namespace System.Collections.Immutable
{
    /// <summary>A persistent stack: a linked list whose head is the top.</summary>
    public sealed class ImmutableStack<T> : IImmutableStack<T>
    {
        private static readonly ImmutableStack<T> s_empty = new ImmutableStack<T>();

        private readonly T _head;
        private readonly ImmutableStack<T> _tail;

        private ImmutableStack() { }

        private ImmutableStack(T head, ImmutableStack<T> tail)
        {
            _head = head;
            _tail = tail;
        }

        public static ImmutableStack<T> Empty => s_empty;

        public bool IsEmpty => _tail == null;

        public ImmutableStack<T> Clear() => s_empty;

        public T Peek()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            return _head;
        }

        public ref readonly T PeekRef()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            return ref _head;
        }

        public ImmutableStack<T> Push(T value) => new ImmutableStack<T>(value, this);

        public ImmutableStack<T> Pop()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            return _tail;
        }

        public ImmutableStack<T> Pop(out T value)
        {
            value = Peek();
            return Pop();
        }

        internal ImmutableStack<T> Reverse()
        {
            var result = s_empty;
            for (var s = this; !s.IsEmpty; s = s._tail) result = result.Push(s._head);
            return result;
        }

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Boxed(this);
        IEnumerator IEnumerable.GetEnumerator() => new Boxed(this);

        IImmutableStack<T> IImmutableStack<T>.Clear() => Clear();
        IImmutableStack<T> IImmutableStack<T>.Push(T value) => Push(value);
        IImmutableStack<T> IImmutableStack<T>.Pop() => Pop();

        public struct Enumerator
        {
            private readonly ImmutableStack<T> _origin;
            private ImmutableStack<T> _remaining;

            internal Enumerator(ImmutableStack<T> stack)
            {
                _origin = stack;
                _remaining = null;
            }

            public T Current
            {
                get
                {
                    if (_remaining == null) throw new InvalidOperationException();
                    return _remaining.Peek();
                }
            }

            public bool MoveNext()
            {
                if (_remaining == null)
                {
                    _remaining = _origin;
                }
                else if (!_remaining.IsEmpty)
                {
                    _remaining = _remaining.Pop();
                }
                return !_remaining.IsEmpty;
            }
        }

        private sealed class Boxed : IEnumerator<T>
        {
            private readonly ImmutableStack<T> _origin;
            private Enumerator _inner;

            internal Boxed(ImmutableStack<T> origin)
            {
                _origin = origin;
                _inner = new Enumerator(origin);
            }

            public T Current => _inner.Current;
            object IEnumerator.Current => Current;
            public bool MoveNext() => _inner.MoveNext();
            public void Reset() => _inner = new Enumerator(_origin);
            public void Dispose() { }
        }
    }

    /// <summary>A persistent queue: two stacks, the back reversed onto the front when it runs out.</summary>
    public sealed class ImmutableQueue<T> : IImmutableQueue<T>
    {
        private static readonly ImmutableQueue<T> s_empty = new ImmutableQueue<T>(ImmutableStack<T>.Empty, ImmutableStack<T>.Empty);

        private readonly ImmutableStack<T> _forwards;
        private readonly ImmutableStack<T> _backwards;

        private ImmutableQueue(ImmutableStack<T> forwards, ImmutableStack<T> backwards)
        {
            _forwards = forwards;
            _backwards = backwards;
        }

        public static ImmutableQueue<T> Empty => s_empty;

        public bool IsEmpty => _forwards.IsEmpty;

        public ImmutableQueue<T> Clear() => s_empty;

        public T Peek()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            return _forwards.Peek();
        }

        public ref readonly T PeekRef()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            return ref _forwards.PeekRef();
        }

        public ImmutableQueue<T> Enqueue(T value)
        {
            if (IsEmpty) return new ImmutableQueue<T>(ImmutableStack<T>.Empty.Push(value), ImmutableStack<T>.Empty);
            return new ImmutableQueue<T>(_forwards, _backwards.Push(value));
        }

        public ImmutableQueue<T> Dequeue()
        {
            if (IsEmpty) throw new InvalidOperationException(Errors.EmptyInstance);
            var rest = _forwards.Pop();
            if (!rest.IsEmpty) return new ImmutableQueue<T>(rest, _backwards);
            if (_backwards.IsEmpty) return s_empty;
            return new ImmutableQueue<T>(_backwards.Reverse(), ImmutableStack<T>.Empty);
        }

        public ImmutableQueue<T> Dequeue(out T value)
        {
            value = Peek();
            return Dequeue();
        }

        internal T[] ToArray()
        {
            var result = new List<T>();
            for (var s = _forwards; !s.IsEmpty; s = s.Pop()) result.Add(s.Peek());
            for (var s = _backwards.Reverse(); !s.IsEmpty; s = s.Pop()) result.Add(s.Peek());
            return result.ToArray();
        }

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new ArrayEnumerator<T>(ToArray());
        IEnumerator IEnumerable.GetEnumerator() => new ArrayEnumerator<T>(ToArray());

        IImmutableQueue<T> IImmutableQueue<T>.Clear() => Clear();
        IImmutableQueue<T> IImmutableQueue<T>.Enqueue(T value) => Enqueue(value);
        IImmutableQueue<T> IImmutableQueue<T>.Dequeue() => Dequeue();

        public struct Enumerator
        {
            private readonly T[] _items;
            private int _index;

            internal Enumerator(ImmutableQueue<T> queue)
            {
                _items = queue.ToArray();
                _index = -1;
            }

            public T Current
            {
                get
                {
                    if (_index < 0 || _index >= _items.Length) throw new InvalidOperationException();
                    return _items[_index];
                }
            }

            public bool MoveNext() => ++_index < _items.Length;
        }
    }

    public static class ImmutableStack
    {
        public static ImmutableStack<T> Create<T>() => ImmutableStack<T>.Empty;
        public static ImmutableStack<T> Create<T>(T item) => ImmutableStack<T>.Empty.Push(item);

        public static ImmutableStack<T> Create<T>(params T[] items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var result = ImmutableStack<T>.Empty;
            foreach (var item in items) result = result.Push(item);
            return result;
        }

        public static ImmutableStack<T> Create<T>(ReadOnlySpan<T> items)
        {
            var result = ImmutableStack<T>.Empty;
            for (int i = 0; i < items.Length; i++) result = result.Push(items[i]);
            return result;
        }

        public static ImmutableStack<T> CreateRange<T>(IEnumerable<T> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var result = ImmutableStack<T>.Empty;
            foreach (var item in items) result = result.Push(item);
            return result;
        }

        public static IImmutableStack<T> Pop<T>(this IImmutableStack<T> stack, out T value)
        {
            if (stack == null) throw new ArgumentNullException(nameof(stack));
            value = stack.Peek();
            return stack.Pop();
        }
    }

    public static class ImmutableQueue
    {
        public static ImmutableQueue<T> Create<T>() => ImmutableQueue<T>.Empty;
        public static ImmutableQueue<T> Create<T>(T item) => ImmutableQueue<T>.Empty.Enqueue(item);

        public static ImmutableQueue<T> Create<T>(params T[] items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var result = ImmutableQueue<T>.Empty;
            foreach (var item in items) result = result.Enqueue(item);
            return result;
        }

        public static ImmutableQueue<T> Create<T>(ReadOnlySpan<T> items)
        {
            var result = ImmutableQueue<T>.Empty;
            for (int i = 0; i < items.Length; i++) result = result.Enqueue(items[i]);
            return result;
        }

        public static ImmutableQueue<T> CreateRange<T>(IEnumerable<T> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var result = ImmutableQueue<T>.Empty;
            foreach (var item in items) result = result.Enqueue(item);
            return result;
        }

        public static IImmutableQueue<T> Dequeue<T>(this IImmutableQueue<T> queue, out T value)
        {
            if (queue == null) throw new ArgumentNullException(nameof(queue));
            value = queue.Peek();
            return queue.Dequeue();
        }
    }
}
