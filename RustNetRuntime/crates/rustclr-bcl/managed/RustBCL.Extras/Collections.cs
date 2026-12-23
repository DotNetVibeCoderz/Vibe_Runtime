using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace System.Collections.ObjectModel
{
    public class ReadOnlyDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>
    {
        readonly IDictionary<TKey, TValue> _of;
        public ReadOnlyDictionary(IDictionary<TKey, TValue> dictionary) { _of = dictionary ?? throw new ArgumentNullException(nameof(dictionary)); }
        public static ReadOnlyDictionary<TKey, TValue> Empty { get; } = new ReadOnlyDictionary<TKey, TValue>(new Dictionary<TKey, TValue>());
        protected IDictionary<TKey, TValue> Dictionary => _of;
        public TValue this[TKey key] => _of[key];
        public int Count => _of.Count;
        public KeyCollection Keys => new KeyCollection(_of.Keys);
        public ValueCollection Values => new ValueCollection(_of.Values);
        public bool ContainsKey(TKey key) => _of.ContainsKey(key);
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => _of.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => _of.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _of.GetEnumerator();
        static Exception No() => new NotSupportedException("Collection is read-only.");

        TValue IDictionary<TKey, TValue>.this[TKey key] { get => _of[key]; set => throw No(); }
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => throw No();
        bool IDictionary<TKey, TValue>.Remove(TKey key) => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => throw No();
        void ICollection<KeyValuePair<TKey, TValue>>.Clear() => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => throw No();
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => _of.Contains(item);
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => _of.CopyTo(array, arrayIndex);

        public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>
        {
            readonly ICollection<TKey> _keys;
            internal KeyCollection(ICollection<TKey> keys) { _keys = keys; }
            public int Count => _keys.Count;
            public bool Contains(TKey item) => _keys.Contains(item);
            public void CopyTo(TKey[] array, int arrayIndex) => _keys.CopyTo(array, arrayIndex);
            public IEnumerator<TKey> GetEnumerator() => _keys.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _keys.GetEnumerator();
            bool ICollection<TKey>.IsReadOnly => true;
            void ICollection<TKey>.Add(TKey item) => throw No();
            void ICollection<TKey>.Clear() => throw No();
            bool ICollection<TKey>.Remove(TKey item) => throw No();
        }

        public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
        {
            readonly ICollection<TValue> _values;
            internal ValueCollection(ICollection<TValue> values) { _values = values; }
            public int Count => _values.Count;
            bool ICollection<TValue>.Contains(TValue item) => _values.Contains(item);
            public void CopyTo(TValue[] array, int arrayIndex) => _values.CopyTo(array, arrayIndex);
            public IEnumerator<TValue> GetEnumerator() => _values.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => _values.GetEnumerator();
            bool ICollection<TValue>.IsReadOnly => true;
            void ICollection<TValue>.Add(TValue item) => throw No();
            void ICollection<TValue>.Clear() => throw No();
            bool ICollection<TValue>.Remove(TValue item) => throw No();
        }
    }
}
