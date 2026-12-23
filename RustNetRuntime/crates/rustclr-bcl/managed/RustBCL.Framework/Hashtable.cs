namespace System.Collections
{
    /// <summary>
    /// Keys and values by hash. A table with one step per key, chosen by its
    /// hash, from bucket to bucket, and read from the last bucket to the first,
    /// which is the order .NET's enumerates in.
    /// </summary>
    public class Hashtable : IDictionary, ICloneable
    {
        struct Bucket
        {
            public object Key; // the table itself where one was removed from a chain
            public object Value;
            public int Hash;   // and the sign: a key went on past here
        }

        const int Passed = unchecked((int)0x80000000);

        Bucket[] _buckets;
        int _count, _occupied, _limit, _version;
        float _loadFactor;
        IEqualityComparer _comparer;
        ICollection _keys, _values;

        public Hashtable() : this(0, 1f) { }
        public Hashtable(int capacity) : this(capacity, 1f) { }

        public Hashtable(int capacity, float loadFactor)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Non-negative number required.");
            if (!(loadFactor >= 0.1f && loadFactor <= 1f)) throw new ArgumentOutOfRangeException(nameof(loadFactor), "Load factor needs to be between 0.1 and 1.0.");
            _loadFactor = 0.72f * loadFactor;
            double raw = capacity / _loadFactor;
            if (raw > int.MaxValue) throw new ArgumentException("Hashtable's capacity overflowed and went negative. Check load factor, capacity and the current size of the table.", nameof(capacity));
            Size(raw > 3 ? Prime((int)raw) : 3);
        }

        public Hashtable(int capacity, float loadFactor, IEqualityComparer equalityComparer) : this(capacity, loadFactor) { _comparer = equalityComparer; }
        public Hashtable(IEqualityComparer equalityComparer) : this(0, 1f, equalityComparer) { }
        public Hashtable(int capacity, IEqualityComparer equalityComparer) : this(capacity, 1f, equalityComparer) { }
        public Hashtable(IDictionary d) : this(d, 1f) { }
        public Hashtable(IDictionary d, float loadFactor) : this(d, loadFactor, null) { }
        public Hashtable(IDictionary d, IEqualityComparer equalityComparer) : this(d, 1f, equalityComparer) { }

        public Hashtable(IDictionary d, float loadFactor, IEqualityComparer equalityComparer) : this(d != null ? d.Count : 0, loadFactor, equalityComparer)
        {
            if (d == null) throw new ArgumentNullException(nameof(d), "Dictionary cannot be null.");
            IDictionaryEnumerator e = d.GetEnumerator();
            while (e.MoveNext()) Add(e.Key, e.Value);
        }

        void Size(int n)
        {
            _buckets = new Bucket[n];
            _limit = (int)(_loadFactor * n);
            _occupied = 0;
        }

        static readonly int[] s_primes =
        {
            3, 7, 11, 17, 23, 29, 37, 47, 59, 71, 89, 107, 131, 163, 197, 239, 293, 353, 431, 521, 631, 761, 919, 1103, 1327, 1597, 1931, 2333, 2801, 3371, 4049, 4861, 5839, 7013, 8419, 10103, 12143, 14591, 17519,
            21023, 25229, 30293, 36353, 43627, 52361, 62851, 75431, 90523, 108631, 130363, 156437, 187751, 225307, 270371, 324449, 389357, 467237, 560689, 672827, 807403, 968897, 1162687, 1395263, 1674319, 2009191,
            2411033, 2893249, 3471899, 4166287, 4999559, 5999471, 7199369,
        };

        static int Prime(int least)
        {
            foreach (int p in s_primes) if (p >= least) return p;
            for (int i = least | 1; i < int.MaxValue; i += 2)
                if ((i - 1) % 101 != 0 && IsPrime(i)) return i;
            return least;
        }

        static bool IsPrime(int n)
        {
            for (int d = 3; (long)d * d <= n; d += 2) if (n % d == 0) return false;
            return true;
        }

        protected IEqualityComparer EqualityComparer => _comparer;
        protected virtual int GetHash(object key) => _comparer != null ? _comparer.GetHashCode(key) : key.GetHashCode();

        protected virtual bool KeyEquals(object item, object key)
        {
            if (ReferenceEquals(_buckets, item)) return false;
            if (ReferenceEquals(item, key)) return true;
            return _comparer != null ? _comparer.Equals(item, key) : item != null && item.Equals(key);
        }

        static object Checked(object key) => key ?? throw new ArgumentNullException(nameof(key), "Key cannot be null.");
        static int Step(int hash, int size) => 1 + (int)((uint)hash * 101 % (uint)(size - 1));
        static int Next(int at, int step, int size) => (int)(((long)at + step) % size);

        /// <summary>The bucket with the key, or -1.</summary>
        int Find(object key)
        {
            Bucket[] b = _buckets;
            int hash = GetHash(Checked(key)) & 0x7FFFFFFF, step = Step(hash, b.Length), at = hash % b.Length;
            for (int tries = 0; tries < b.Length; tries++)
            {
                object there = b[at].Key;
                if (there == null) return -1;
                if ((b[at].Hash & 0x7FFFFFFF) == hash && KeyEquals(there, key)) return at;
                if (b[at].Hash >= 0) return -1;
                at = Next(at, step, b.Length);
            }
            return -1;
        }

        void Insert(object key, object value, bool add)
        {
            Checked(key);
            if (_count >= _limit) Rehash(Prime(2 * _buckets.Length));
            else if (_occupied > _limit && _count > 100) Rehash(_buckets.Length);
            Bucket[] b = _buckets;
            int hash = GetHash(key) & 0x7FFFFFFF, step = Step(hash, b.Length), at = hash % b.Length, free = -1;
            for (int tries = 0; tries < b.Length; tries++)
            {
                object there = b[at].Key;
                bool removed = ReferenceEquals(there, b);
                if (free < 0 && removed && b[at].Hash < 0) free = at;
                if (there == null || removed && b[at].Hash >= 0) { Put(free >= 0 ? free : at, key, value, hash); return; }
                if ((b[at].Hash & 0x7FFFFFFF) == hash && KeyEquals(there, key))
                {
                    if (add) throw new ArgumentException("Item has already been added. Key in dictionary: '" + there + "'  Key being added: '" + key + "'");
                    b[at].Value = value;
                    _version++;
                    return;
                }
                if (free < 0 && b[at].Hash >= 0) { b[at].Hash |= Passed; _occupied++; }
                at = Next(at, step, b.Length);
            }
            if (free < 0) throw new InvalidOperationException("Hashtable insert failed. Load factor too high. The most common cause is multiple threads writing to the Hashtable simultaneously.");
            Put(free, key, value, hash);
        }

        void Put(int at, object key, object value, int hash)
        {
            _buckets[at].Key = key;
            _buckets[at].Value = value;
            _buckets[at].Hash |= hash;
            _count++;
            _version++;
        }

        void Rehash(int size)
        {
            Bucket[] old = _buckets;
            Size(size);
            Bucket[] b = _buckets;
            for (int n = 0; n < old.Length; n++)
            {
                object key = old[n].Key;
                if (key == null || ReferenceEquals(key, old)) continue;
                int hash = old[n].Hash & 0x7FFFFFFF, step = Step(hash, size), at = hash % size;
                while (b[at].Key != null)
                {
                    if (b[at].Hash >= 0) { b[at].Hash |= Passed; _occupied++; }
                    at = Next(at, step, size);
                }
                b[at].Key = key;
                b[at].Value = old[n].Value;
                b[at].Hash |= hash;
            }
            _version++;
        }

        public virtual object this[object key]
        {
            get { int at = Find(key); return at < 0 ? null : _buckets[at].Value; }
            set => Insert(key, value, false);
        }

        public virtual int Count => _count;
        public virtual bool IsFixedSize => false;
        public virtual bool IsReadOnly => false;
        public virtual bool IsSynchronized => false;
        public virtual object SyncRoot => this;
        public virtual ICollection Keys => _keys ??= new Part(this, false);
        public virtual ICollection Values => _values ??= new Part(this, true);

        public virtual void Add(object key, object value) => Insert(key, value, true);
        public virtual bool Contains(object key) => Find(key) >= 0;
        public virtual bool ContainsKey(object key) => Find(key) >= 0;

        public virtual bool ContainsValue(object value)
        {
            for (int at = _buckets.Length; --at >= 0;)
                if (Used(at) && Equals(_buckets[at].Value, value)) return true;
            return false;
        }

        public virtual void Clear()
        {
            // A table whose constructor is written in RustBCL.Types.
            if (_buckets == null) { _loadFactor = 0.72f; Size(3); return; }
            if (_count == 0 && _occupied == 0) return;
            Array.Clear(_buckets, 0, _buckets.Length);
            _count = _occupied = 0;
            _version++;
        }

        public virtual void Remove(object key)
        {
            int at = Find(key);
            if (at < 0) return;
            _buckets[at].Hash &= Passed;
            _buckets[at].Key = _buckets[at].Hash != 0 ? _buckets : null;
            _buckets[at].Value = null;
            _count--;
            _version++;
        }

        public virtual object Clone()
        {
            var copy = new Hashtable(_count, _comparer) { _version = _version };
            for (int at = _buckets.Length; --at >= 0;) if (Used(at)) copy[_buckets[at].Key] = _buckets[at].Value;
            return copy;
        }

        bool Used(int at) => _buckets[at].Key is { } key && !ReferenceEquals(key, _buckets);

        public virtual void CopyTo(Array array, int arrayIndex) => Copy(array, arrayIndex, 0);

        void Copy(Array array, int index, int what)
        {
            if (array == null) throw new ArgumentNullException(nameof(array), "Array cannot be null.");
            if (array.Rank != 1) throw new ArgumentException("Only single dimensional arrays are supported for the requested action.", nameof(array));
            if (index < 0) throw new ArgumentOutOfRangeException("arrayIndex", "Non-negative number required.");
            if (array.Length - index < Count) throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");
            for (int at = _buckets.Length; --at >= 0;)
                if (Used(at)) array.SetValue(what == 0 ? new DictionaryEntry(_buckets[at].Key, _buckets[at].Value) : what == 1 ? _buckets[at].Key : _buckets[at].Value, index++);
        }

        public virtual IDictionaryEnumerator GetEnumerator() => new Walk(this, 0);
        IEnumerator IEnumerable.GetEnumerator() => new Walk(this, 0);

        public static Hashtable Synchronized(Hashtable table) => new Shared(table ?? throw new ArgumentNullException(nameof(table)));

        sealed class Part : ICollection
        {
            readonly Hashtable _of;
            readonly bool _values;
            internal Part(Hashtable of, bool values) { _of = of; _values = values; }
            public int Count => _of._count;
            public bool IsSynchronized => _of.IsSynchronized;
            public object SyncRoot => _of.SyncRoot;
            public void CopyTo(Array array, int index) => _of.Copy(array, index, _values ? 2 : 1);
            public IEnumerator GetEnumerator() => new Walk(_of, _values ? 2 : 1);
        }

        sealed class Walk : IDictionaryEnumerator, ICloneable
        {
            readonly Hashtable _of;
            readonly int _what, _version;
            int _at;
            bool _on;
            object _key, _value;

            internal Walk(Hashtable of, int what) { _of = of; _what = what; _version = of._version; _at = of._buckets.Length; }
            public object Clone() => MemberwiseClone();

            void Unchanged() { if (_version != _of._version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute."); }

            public bool MoveNext()
            {
                Unchanged();
                while (--_at >= 0)
                {
                    if (!_of.Used(_at)) continue;
                    _key = _of._buckets[_at].Key;
                    _value = _of._buckets[_at].Value;
                    return _on = true;
                }
                _at = 0;
                return _on = false;
            }

            public object Key => _on ? _key : throw new InvalidOperationException("Enumeration has not started. Call MoveNext.");
            public object Value => _on ? _value : Off();
            public DictionaryEntry Entry => _on ? new DictionaryEntry(_key, _value) : (DictionaryEntry)Off();
            public object Current => !_on ? Off() : _what == 0 ? new DictionaryEntry(_key, _value) : _what == 1 ? _key : _value;
            static object Off() => throw new InvalidOperationException("Enumeration has either not started or has already finished.");

            public void Reset() { Unchanged(); _on = false; _at = _of._buckets.Length; }
        }

        /// <summary>One thread at a time.</summary>
        sealed class Shared : Hashtable
        {
            readonly Hashtable _of;
            internal Shared(Hashtable of) { _of = of; }
            public override int Count => _of.Count;
            public override bool IsReadOnly => _of.IsReadOnly;
            public override bool IsFixedSize => _of.IsFixedSize;
            public override bool IsSynchronized => true;
            public override object SyncRoot => _of.SyncRoot;
            public override object this[object key] { get => _of[key]; set { lock (_of.SyncRoot) _of[key] = value; } }
            public override void Add(object key, object value) { lock (_of.SyncRoot) _of.Add(key, value); }
            public override void Clear() { lock (_of.SyncRoot) _of.Clear(); }
            public override bool Contains(object key) => _of.Contains(key);
            public override bool ContainsKey(object key) => _of.ContainsKey(key ?? throw new ArgumentNullException(nameof(key), "Key cannot be null."));
            public override bool ContainsValue(object value) { lock (_of.SyncRoot) return _of.ContainsValue(value); }
            public override void CopyTo(Array array, int arrayIndex) { lock (_of.SyncRoot) _of.CopyTo(array, arrayIndex); }
            public override object Clone() { lock (_of.SyncRoot) return Synchronized((Hashtable)_of.Clone()); }
            public override IDictionaryEnumerator GetEnumerator() => _of.GetEnumerator();
            public override ICollection Keys { get { lock (_of.SyncRoot) return _of.Keys; } }
            public override ICollection Values { get { lock (_of.SyncRoot) return _of.Values; } }
            public override void Remove(object key) { lock (_of.SyncRoot) _of.Remove(key); }
        }
    }
}
