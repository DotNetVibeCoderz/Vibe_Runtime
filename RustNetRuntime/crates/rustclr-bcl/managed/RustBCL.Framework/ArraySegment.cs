using System.Collections;
using System.Collections.Generic;

namespace System
{
    /// <summary>A window onto an array: the array, where the window starts,
    /// and how many elements it covers.</summary>
    public readonly struct ArraySegment<T> : IList<T>, IReadOnlyList<T>
    {
        // Field order is relied on by MemoryMarshal.TryGetArray (gaps.rs).
        readonly T[] _array;
        readonly int _offset;
        readonly int _count;

        public ArraySegment(T[] array)
        {
            _array = array ?? throw new ArgumentNullException(nameof(array));
            _offset = 0;
            _count = array.Length;
        }

        public ArraySegment(T[] array, int offset, int count)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            if (offset < 0 || count < 0 || array.Length - offset < count) throw new ArgumentOutOfRangeException(nameof(offset));
            _array = array;
            _offset = offset;
            _count = count;
        }

        public static ArraySegment<T> Empty => new ArraySegment<T>(new T[0]);
        public T[] Array => _array;
        public int Offset => _offset;
        public int Count => _count;

        public T this[int index]
        {
            get { if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index)); return _array[_offset + index]; }
            set { if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index)); _array[_offset + index] = value; }
        }

        public ArraySegment<T> Slice(int index) => new ArraySegment<T>(_array, _offset + index, _count - index);
        public ArraySegment<T> Slice(int index, int count) => new ArraySegment<T>(_array, _offset + index, count);
        public T[] ToArray()
        {
            T[] copy = new T[_count];
            if (_count > 0) System.Array.Copy(_array, _offset, copy, 0, _count);
            return copy;
        }
        public void CopyTo(T[] destination) => CopyTo(destination, 0);
        public void CopyTo(T[] destination, int destinationIndex) { if (_count > 0) System.Array.Copy(_array, _offset, destination, destinationIndex, _count); }
        public void CopyTo(ArraySegment<T> destination) => CopyTo(destination._array, destination._offset);

        public Span<T> AsSpan() => new Span<T>(_array, _offset, _count);
        public Memory<T> AsMemory() => new Memory<T>(_array, _offset, _count);

        public static implicit operator ArraySegment<T>(T[] array) => array == null ? default : new ArraySegment<T>(array);
        public static implicit operator ReadOnlySpan<T>(ArraySegment<T> segment) => new ReadOnlySpan<T>(segment._array, segment._offset, segment._count);
        public static implicit operator Span<T>(ArraySegment<T> segment) => new Span<T>(segment._array, segment._offset, segment._count);
        public static implicit operator ReadOnlyMemory<T>(ArraySegment<T> segment) => new ReadOnlyMemory<T>(segment._array, segment._offset, segment._count);
        public static implicit operator Memory<T>(ArraySegment<T> segment) => new Memory<T>(segment._array, segment._offset, segment._count);

        public bool Equals(ArraySegment<T> obj) => (object)obj._array == (object)_array && obj._offset == _offset && obj._count == _count;
        public override bool Equals(object obj) => obj is ArraySegment<T> s && Equals(s);
        public override int GetHashCode() => (_array == null ? 0 : _array.GetHashCode()) ^ _offset * 31 ^ _count;
        public static bool operator ==(ArraySegment<T> a, ArraySegment<T> b) => a.Equals(b);
        public static bool operator !=(ArraySegment<T> a, ArraySegment<T> b) => !a.Equals(b);

        public Enumerator GetEnumerator() => new Enumerator(this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        public struct Enumerator : IEnumerator<T>
        {
            readonly T[] _array;
            readonly int _start, _end;
            int _at;
            internal Enumerator(ArraySegment<T> of) { _array = of._array; _start = of._offset; _end = of._offset + of._count; _at = _start - 1; }
            public bool MoveNext() { if (_at < _end) _at++; return _at < _end; }
            public readonly T Current => _at < _start ? throw new InvalidOperationException("Enumeration has not started. Call MoveNext.") : _at >= _end ? throw new InvalidOperationException("Enumeration already finished.") : _array[_at];
            readonly object IEnumerator.Current => Current;
            void IEnumerator.Reset() { _at = _start - 1; }
            public readonly void Dispose() { }
        }

        int IList<T>.IndexOf(T item)
        {
            for (int i = 0; i < _count; i++) if (EqualityComparer<T>.Default.Equals(_array[_offset + i], item)) return i;
            return -1;
        }
        void IList<T>.Insert(int index, T item) => throw new NotSupportedException();
        void IList<T>.RemoveAt(int index) => throw new NotSupportedException();
        bool ICollection<T>.IsReadOnly => true;
        void ICollection<T>.Add(T item) => throw new NotSupportedException();
        void ICollection<T>.Clear() => throw new NotSupportedException();
        bool ICollection<T>.Contains(T item) => ((IList<T>)this).IndexOf(item) >= 0;
        bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    }
}
