namespace System.Collections
{
    /// <summary>Bits, 32 in each number; those past the length are kept zero.</summary>
    public sealed class BitArray : ICollection, ICloneable
    {
        int[] _bits;
        int _length, _version;

        public BitArray(int length) : this(length, false) { }

        public BitArray(int length, bool defaultValue)
        {
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), "Non-negative number required.");
            _bits = new int[Words(length)];
            _length = length;
            if (defaultValue) SetAll(true);
        }

        public BitArray(bool[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            _bits = new int[Words(values.Length)];
            _length = values.Length;
            for (int i = 0; i < values.Length; i++) if (values[i]) _bits[i >> 5] |= 1 << (i & 31);
        }

        public BitArray(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            _length = bytes.Length * 8;
            _bits = new int[Words(_length)];
            for (int i = 0; i < bytes.Length; i++) _bits[i >> 2] |= bytes[i] << ((i & 3) * 8);
        }

        public BitArray(int[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            _bits = (int[])values.Clone();
            _length = values.Length * 32;
        }

        public BitArray(BitArray bits)
        {
            if (bits == null) throw new ArgumentNullException(nameof(bits));
            _bits = (int[])bits._bits.Clone();
            _length = bits._length;
        }

        static int Words(int length) => (int)(((uint)length + 31) >> 5);

        /// <summary>The bits of the last number that count.</summary>
        void Trim() { if ((_length & 31) != 0) _bits[_length >> 5] &= (1 << (_length & 31)) - 1; }

        public bool this[int index] { get => Get(index); set => Set(index, value); }

        public bool Get(int index)
        {
            if ((uint)index >= (uint)_length) throw Outside();
            return (_bits[index >> 5] & (1 << (index & 31))) != 0;
        }

        public void Set(int index, bool value)
        {
            if ((uint)index >= (uint)_length) throw Outside();
            if (value) _bits[index >> 5] |= 1 << (index & 31);
            else _bits[index >> 5] &= ~(1 << (index & 31));
            _version++;
        }

        static Exception Outside() => new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than the size of the collection.");

        public void SetAll(bool value)
        {
            for (int i = 0; i < _bits.Length; i++) _bits[i] = value ? -1 : 0;
            Trim();
            _version++;
        }

        int[] Other(BitArray value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value._length != _length) throw new ArgumentException("Array lengths must be the same.");
            _version++;
            return value._bits;
        }

        public BitArray And(BitArray value) { var o = Other(value); for (int i = 0; i < _bits.Length; i++) _bits[i] &= o[i]; return this; }
        public BitArray Or(BitArray value) { var o = Other(value); for (int i = 0; i < _bits.Length; i++) _bits[i] |= o[i]; return this; }
        public BitArray Xor(BitArray value) { var o = Other(value); for (int i = 0; i < _bits.Length; i++) _bits[i] ^= o[i]; return this; }
        public BitArray Not() { for (int i = 0; i < _bits.Length; i++) _bits[i] = ~_bits[i]; Trim(); _version++; return this; }

        /// <summary>Towards index 0.</summary>
        public BitArray RightShift(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Non-negative number required.");
            int words = count >> 5, bits = count & 31;
            for (int i = 0; i < _bits.Length; i++)
            {
                uint low = i + words < _bits.Length ? (uint)_bits[i + words] : 0, high = i + words + 1 < _bits.Length ? (uint)_bits[i + words + 1] : 0;
                _bits[i] = (int)(bits == 0 ? low : low >> bits | high << (32 - bits));
            }
            _version++;
            return this;
        }

        public BitArray LeftShift(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Non-negative number required.");
            int words = count >> 5, bits = count & 31;
            for (int i = _bits.Length - 1; i >= 0; i--)
            {
                uint high = i >= words ? (uint)_bits[i - words] : 0, low = i > words ? (uint)_bits[i - words - 1] : 0;
                _bits[i] = (int)(bits == 0 ? high : high << bits | low >> (32 - bits));
            }
            Trim();
            _version++;
            return this;
        }

        public bool HasAnySet()
        {
            foreach (int word in _bits) if (word != 0) return true;
            return false;
        }

        public bool HasAllSet()
        {
            int whole = _length >> 5, rest = _length & 31;
            for (int i = 0; i < whole; i++) if (_bits[i] != -1) return false;
            return rest == 0 || _bits[whole] == (1 << rest) - 1;
        }

        public int Count => _length;
        public object SyncRoot => this;
        public bool IsSynchronized => false;
        public bool IsReadOnly => false;

        public int Length
        {
            get => _length;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
                Array.Resize(ref _bits, Words(value));
                _length = value;
                Trim();
                _version++;
            }
        }

        public object Clone() => new BitArray(this);

        public void CopyTo(Array array, int index)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index), "Non-negative number required.");
            const string Room = "Destination array is not long enough to copy all the items in the collection. Check array index and length.";
            switch (array)
            {
                case int[] ints:
                    if (ints.Length - index < _bits.Length) throw new ArgumentException(Room);
                    Array.Copy(_bits, 0, ints, index, _bits.Length);
                    break;
                case byte[] bytes:
                    int n = (_length + 7) >> 3;
                    if (bytes.Length - index < n) throw new ArgumentException(Room);
                    for (int i = 0; i < n; i++) bytes[index + i] = (byte)(_bits[i >> 2] >> ((i & 3) * 8));
                    break;
                case bool[] bools:
                    if (bools.Length - index < _length) throw new ArgumentException(Room);
                    for (int i = 0; i < _length; i++) bools[index + i] = Get(i);
                    break;
                default:
                    throw new ArgumentException("Only supported array types for CopyTo on BitArrays are Boolean[], Int32[] and Byte[].", nameof(array));
            }
        }

        public IEnumerator GetEnumerator()
        {
            int version = _version;
            for (int i = 0; i < _length; i++)
            {
                if (version != _version) throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                yield return Get(i);
            }
        }
    }
}
