using System.Collections.Generic;

namespace System.Collections
{
    /// <summary>
    /// A list of objects, of its own or over another: Adapter, ReadOnly,
    /// FixedSize and Synchronized give one that shows what they were given.
    /// </summary>
    public class ArrayList : IList, ICloneable
    {
        enum Kind { Plain, Adapter, Fixed, ReadOnly, Shared }

        readonly List<object> _items;
        readonly IList _over;
        readonly Kind _kind;

        public ArrayList() { _items = new List<object>(); }

        public ArrayList(int capacity)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity), "'capacity' must be non-negative.");
            _items = new List<object>(capacity);
        }

        public ArrayList(ICollection c)
        {
            _items = new List<object>(c?.Count ?? throw new ArgumentNullException(nameof(c), "Collection cannot be null."));
            foreach (object o in c) _items.Add(o);
        }

        ArrayList(IList over, Kind kind) { _over = over; _kind = kind; _items = over is ArrayList a ? a._items : null; }

        public static ArrayList Adapter(IList list) => new ArrayList(Given(list, nameof(list)), Kind.Adapter);
        public static ArrayList ReadOnly(ArrayList list) => new ArrayList(Given(list, nameof(list)), Kind.ReadOnly);
        public static IList ReadOnly(IList list) => new ArrayList(Given(list, nameof(list)), Kind.ReadOnly);
        public static ArrayList FixedSize(ArrayList list) => new ArrayList(Given(list, nameof(list)), Kind.Fixed);
        public static IList FixedSize(IList list) => new ArrayList(Given(list, nameof(list)), Kind.Fixed);
        public static ArrayList Synchronized(ArrayList list) => new ArrayList(Given(list, nameof(list)), Kind.Shared);
        public static IList Synchronized(IList list) => new ArrayList(Given(list, nameof(list)), Kind.Shared);

        public static ArrayList Repeat(object value, int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Non-negative number required.");
            var r = new ArrayList(count);
            for (int i = 0; i < count; i++) r.Add(value);
            return r;
        }

        static T Given<T>(T value, string name) where T : class => value ?? throw new ArgumentNullException(name);

        // What the changes go to. Whether they may is asked first.
        IList On => _over ?? _items;
        void Grows() { if (_kind is Kind.Fixed or Kind.ReadOnly) throw new NotSupportedException(_kind == Kind.ReadOnly ? "Collection is read-only." : "Collection was of a fixed size."); }
        void Changes() { if (_kind == Kind.ReadOnly) throw new NotSupportedException("Collection is read-only."); }

        void Range(int index, int count)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index), "Non-negative number required.");
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Non-negative number required.");
            if (Count - index < count) throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        public virtual int Count => On.Count;

        public virtual int Capacity
        {
            get => _over is ArrayList a ? a.Capacity : _over != null ? _over.Count : _items.Capacity;
            set
            {
                Grows();
                if (value < Count) throw new ArgumentOutOfRangeException(nameof(value), "capacity was less than the current size.");
                if (_over is ArrayList a) a.Capacity = value;
                else if (_over == null) _items.Capacity = value;
            }
        }

        public virtual bool IsReadOnly => _kind == Kind.ReadOnly || _over != null && _over.IsReadOnly;
        public virtual bool IsFixedSize => _kind is Kind.Fixed or Kind.ReadOnly || _over != null && _over.IsFixedSize;
        public virtual bool IsSynchronized => _kind == Kind.Shared || _over != null && _over.IsSynchronized;
        public virtual object SyncRoot => _over != null ? _over.SyncRoot : this;

        public virtual object this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than the size of the collection.");
                return On[index];
            }
            set
            {
                Changes();
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than the size of the collection.");
                if (_kind == Kind.Shared) lock (SyncRoot) On[index] = value;
                else On[index] = value;
            }
        }

        public virtual int Add(object value)
        {
            Grows();
            if (_kind == Kind.Shared) lock (SyncRoot) return On.Add(value);
            if (_over != null) return _over.Add(value);
            _items.Add(value);
            return _items.Count - 1;
        }

        public virtual void AddRange(ICollection c) => InsertRange(Count, c);

        public virtual void Insert(int index, object value)
        {
            Grows();
            if ((uint)index > (uint)Count) throw new ArgumentOutOfRangeException(nameof(index), "Insertion index was out of range. Must be non-negative and less than or equal to size.");
            if (_kind == Kind.Shared) lock (SyncRoot) On.Insert(index, value);
            else On.Insert(index, value);
        }

        public virtual void InsertRange(int index, ICollection c)
        {
            Given(c, nameof(c));
            Grows();
            if ((uint)index > (uint)Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            var more = new List<object>(c.Count);
            foreach (object o in c) more.Add(o);
            if (_over == null) _items.InsertRange(index, more);
            else if (_over is ArrayList a) { lock (SyncRoot) a.InsertRange(index, more); }
            else foreach (object o in more) _over.Insert(index++, o);
        }

        public virtual void SetRange(int index, ICollection c)
        {
            Given(c, nameof(c));
            Changes();
            if (index < 0 || index > Count - c.Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            foreach (object o in c) this[index++] = o;
        }

        public virtual void Clear()
        {
            Grows();
            if (_kind == Kind.Shared) lock (SyncRoot) On.Clear();
            else On.Clear();
        }

        public virtual void Remove(object obj) { Grows(); int i = IndexOf(obj); if (i >= 0) RemoveAt(i); }

        public virtual void RemoveAt(int index)
        {
            Grows();
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than the size of the collection.");
            if (_kind == Kind.Shared) lock (SyncRoot) On.RemoveAt(index);
            else On.RemoveAt(index);
        }

        public virtual void RemoveRange(int index, int count)
        {
            Grows();
            Range(index, count);
            if (_over == null) _items.RemoveRange(index, count);
            else for (; count > 0; count--) RemoveAt(index);
        }

        public virtual bool Contains(object item) => IndexOf(item) >= 0;
        public virtual int IndexOf(object value) => IndexOf(value, 0);

        public virtual int IndexOf(object value, int startIndex)
        {
            if ((uint)startIndex > (uint)Count) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            return IndexOf(value, startIndex, Count - startIndex);
        }

        public virtual int IndexOf(object value, int startIndex, int count)
        {
            if ((uint)startIndex > (uint)Count) throw new ArgumentOutOfRangeException(nameof(startIndex), "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (count < 0 || startIndex > Count - count) throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive and count must refer to a location within the string/array/collection.");
            IList on = On;
            for (int i = startIndex; i < startIndex + count; i++) if (Equals(on[i], value)) return i;
            return -1;
        }

        public virtual int LastIndexOf(object value) => Count == 0 ? -1 : LastIndexOf(value, Count - 1, Count);
        public virtual int LastIndexOf(object value, int startIndex) => LastIndexOf(value, startIndex, startIndex + 1);

        public virtual int LastIndexOf(object value, int startIndex, int count)
        {
            if (Count == 0) return -1;
            if ((uint)startIndex >= (uint)Count || count < 0 || count > startIndex + 1) throw new ArgumentOutOfRangeException(startIndex < 0 || startIndex >= Count ? nameof(startIndex) : nameof(count), "Larger than collection size.");
            IList on = On;
            for (int i = startIndex; i > startIndex - count; i--) if (Equals(on[i], value)) return i;
            return -1;
        }

        public virtual void Reverse() => Reverse(0, Count);

        public virtual void Reverse(int index, int count)
        {
            Changes();
            Range(index, count);
            if (_over == null) { _items.Reverse(index, count); return; }
            for (int i = index, j = index + count - 1; i < j; i++, j--) (On[i], On[j]) = (On[j], On[i]);
        }

        public virtual void Sort() => Sort(0, Count, null);
        public virtual void Sort(IComparer comparer) => Sort(0, Count, comparer);

        sealed class By : IComparer<object>
        {
            readonly IComparer _by;
            internal By(IComparer by) { _by = by; }
            public int Compare(object a, object b) => _by.Compare(a, b);
        }

        public virtual void Sort(int index, int count, IComparer comparer)
        {
            Changes();
            Range(index, count);
            var by = new By(comparer ?? Comparer.Default);
            if (_over == null) { _items.Sort(index, count, by); return; }
            var part = new List<object>(count);
            for (int i = 0; i < count; i++) part.Add(On[index + i]);
            part.Sort(by);
            for (int i = 0; i < count; i++) On[index + i] = part[i];
        }

        public virtual int BinarySearch(object value) => BinarySearch(0, Count, value, null);
        public virtual int BinarySearch(object value, IComparer comparer) => BinarySearch(0, Count, value, comparer);

        public virtual int BinarySearch(int index, int count, object value, IComparer comparer)
        {
            Range(index, count);
            comparer ??= Comparer.Default;
            int low = index, high = index + count - 1;
            while (low <= high)
            {
                int mid = low + (high - low >> 1), c = comparer.Compare(On[mid], value);
                if (c == 0) return mid;
                if (c < 0) low = mid + 1; else high = mid - 1;
            }
            return ~low;
        }

        /// <summary>A part of the list: changing it changes the list.</summary>
        sealed class Part : IList
        {
            readonly ArrayList _of;
            readonly int _from;
            int _count;
            internal Part(ArrayList of, int from, int count) { _of = of; _from = from; _count = count; }
            int At(int index) => (uint)index < (uint)_count ? _from + index : throw new ArgumentOutOfRangeException(nameof(index), "Index was out of range. Must be non-negative and less than the size of the collection.");
            public object this[int index] { get => _of[At(index)]; set => _of[At(index)] = value; }
            public int Count => _count;
            public bool IsReadOnly => _of.IsReadOnly;
            public bool IsFixedSize => _of.IsFixedSize;
            public bool IsSynchronized => _of.IsSynchronized;
            public object SyncRoot => _of.SyncRoot;
            public int Add(object value) { _of.Insert(_from + _count, value); return _count++; }
            public void Insert(int index, object value) { _of.Insert(_from + index, value); _count++; }
            public void RemoveAt(int index) { _of.RemoveAt(At(index)); _count--; }
            public void Remove(object value) { int i = IndexOf(value); if (i >= 0) RemoveAt(i); }
            public void Clear() { _of.RemoveRange(_from, _count); _count = 0; }
            public bool Contains(object value) => IndexOf(value) >= 0;
            public int IndexOf(object value) { int i = _of.IndexOf(value, _from, _count); return i < 0 ? -1 : i - _from; }
            public void CopyTo(Array array, int index) => _of.CopyTo(_from, array, index, _count);
            public IEnumerator GetEnumerator() { for (int i = 0; i < _count; i++) yield return this[i]; }
        }

        public virtual ArrayList GetRange(int index, int count) { Range(index, count); return new ArrayList(new Part(this, index, count), Kind.Adapter); }

        public virtual void CopyTo(Array array) => CopyTo(array, 0);
        public virtual void CopyTo(Array array, int arrayIndex) => CopyTo(0, array, arrayIndex, Count);

        public virtual void CopyTo(int index, Array array, int arrayIndex, int count)
        {
            Range(index, count);
            if (array != null && array.Rank != 1) throw new ArgumentException("Only single dimensional arrays are supported for the requested action.", nameof(array));
            if (Given(array, nameof(array)).Length - arrayIndex < count) throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            for (int i = 0; i < count; i++) array.SetValue(On[index + i], arrayIndex + i);
        }

        public virtual object[] ToArray() { var a = new object[Count]; for (int i = 0; i < a.Length; i++) a[i] = On[i]; return a; }
        public virtual Array ToArray(Type type) { var a = Array.CreateInstance(Given(type, nameof(type)), Count); CopyTo(a); return a; }
        public virtual void TrimToSize() { Grows(); if (_over == null) _items.TrimExcess(); }
        public virtual object Clone() => _over == null || _over is not ArrayList a ? new ArrayList(On) : new ArrayList((ArrayList)a.Clone(), _kind);
        public virtual IEnumerator GetEnumerator() => On.GetEnumerator();

        public virtual IEnumerator GetEnumerator(int index, int count)
        {
            Range(index, count);
            return new Part(this, index, count).GetEnumerator();
        }
    }
}
