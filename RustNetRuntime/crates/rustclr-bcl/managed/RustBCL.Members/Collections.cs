using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace RustBCL.Members;

static class System_Array
{
    public static object get_SyncRoot(Array array) => array;
    public static bool get_IsReadOnly(Array array) => false;
    public static bool get_IsFixedSize(Array array) => true;
    public static bool get_IsSynchronized(Array array) => false;
    public static int get_MaxLength() => 0x7FFFFFC7;
    public static void Initialize(Array array) { }
    public static long GetLongLength(Array array, int dimension) => array.GetLength(dimension);
    public static ReadOnlyCollection<T> AsReadOnly<T>(T[] array) => array == null ? throw new ArgumentNullException("array") : new ReadOnlyCollection<T>(array);
    public static void ConstrainedCopy(Array sourceArray, int sourceIndex, Array destinationArray, int destinationIndex, int length) => Array.Copy(sourceArray, sourceIndex, destinationArray, destinationIndex, length);
    public static Array CreateInstance(Type elementType, int length1, int length2) => Array.CreateInstance(elementType, [length1, length2]);
    public static Array CreateInstance(Type elementType, int length1, int length2, int length3) => Array.CreateInstance(elementType, [length1, length2, length3]);

    public static Array CreateInstance(Type elementType, int[] lengths, int[] lowerBounds)
    {
        Wrong.Null(lowerBounds, "lowerBounds");
        foreach (int low in lowerBounds) if (low != 0) throw new PlatformNotSupportedException("Arrays whose lower bound is not zero are not supported.");
        return Array.CreateInstance(elementType, lengths);
    }

    public static Array CreateInstanceFromArrayType(Type arrayType, int length) => Array.CreateInstance(Element(arrayType), length);
    public static Array CreateInstanceFromArrayType(Type arrayType, params int[] lengths) => Array.CreateInstance(Element(arrayType), lengths);
    public static Array CreateInstanceFromArrayType(Type arrayType, int[] lengths, int[] lowerBounds) => CreateInstance(Element(arrayType), lengths, lowerBounds);
    static Type Element(Type arrayType) => arrayType == null ? throw new ArgumentNullException("arrayType") : arrayType.IsArray ? arrayType.GetElementType() : throw new ArgumentException("The type must be an array type.", "arrayType");

    static int Small(long index, string name) => index == (int)index ? (int)index : throw new ArgumentOutOfRangeException(name, "Arrays larger than 2GB are not supported.");
    static int[] Small(long[] indices)
    {
        Wrong.Null(indices, "indices");
        return Array.ConvertAll(indices, i => Small(i, "index"));
    }

    public static object GetValue(Array array, long index) => array.GetValue(Small(index, "index"));
    public static object GetValue(Array array, long index1, long index2) => array.GetValue([Small(index1, "index1"), Small(index2, "index2")]);
    public static object GetValue(Array array, long index1, long index2, long index3) => array.GetValue([Small(index1, "index1"), Small(index2, "index2"), Small(index3, "index3")]);
    public static object GetValue(Array array, params long[] indices) => array.GetValue(Small(indices));
    public static void SetValue(Array array, object value, long index) => array.SetValue(value, Small(index, "index"));
    public static void SetValue(Array array, object value, long index1, long index2) => array.SetValue(value, [Small(index1, "index1"), Small(index2, "index2")]);
    public static void SetValue(Array array, object value, long index1, long index2, long index3) => array.SetValue(value, [Small(index1, "index1"), Small(index2, "index2"), Small(index3, "index3")]);
    public static void SetValue(Array array, object value, params long[] indices) => array.SetValue(value, Small(indices));

    public static void Fill<T>(T[] array, T value, int startIndex, int count)
    {
        Wrong.Null(array, "array");
        if ((uint)startIndex > (uint)array.Length) throw Wrong.Start();
        if ((uint)count > (uint)(array.Length - startIndex)) throw Wrong.Count();
        for (int i = startIndex; i < startIndex + count; i++) array[i] = value;
    }

    public static int FindIndex<T>(T[] array, int startIndex, Predicate<T> match) => FindIndex(array, startIndex, array == null ? throw new ArgumentNullException("array") : array.Length - startIndex, match);

    public static int FindIndex<T>(T[] array, int startIndex, int count, Predicate<T> match)
    {
        Wrong.Null(array, "array");
        if (startIndex < 0 || startIndex > array.Length) throw Wrong.Start();
        if (count < 0 || startIndex > array.Length - count) throw Wrong.Count();
        Wrong.Null(match, "match");
        for (int i = startIndex; i < startIndex + count; i++) if (match(array[i])) return i;
        return -1;
    }

    public static T FindLast<T>(T[] array, Predicate<T> match)
    {
        Wrong.Null(array, "array");
        Wrong.Null(match, "match");
        for (int i = array.Length - 1; i >= 0; i--) if (match(array[i])) return array[i];
        return default;
    }

    public static int FindLastIndex<T>(T[] array, Predicate<T> match) => FindLastIndex(array, array == null ? throw new ArgumentNullException("array") : array.Length - 1, array.Length, match);
    public static int FindLastIndex<T>(T[] array, int startIndex, Predicate<T> match) => FindLastIndex(array, startIndex, startIndex + 1, match);

    public static int FindLastIndex<T>(T[] array, int startIndex, int count, Predicate<T> match)
    {
        Wrong.Null(array, "array");
        Wrong.Null(match, "match");
        if (array.Length == 0 ? startIndex != -1 : startIndex < 0 || startIndex >= array.Length) throw Wrong.Start();
        if (count < 0 || startIndex - count + 1 < 0) throw Wrong.Count();
        for (int i = startIndex; i > startIndex - count; i--) if (match(array[i])) return i;
        return -1;
    }

    public static void ForEach<T>(T[] array, Action<T> action)
    {
        Wrong.Null(array, "array");
        Wrong.Null(action, "action");
        for (int i = 0; i < array.Length; i++) action(array[i]);
    }

    public static void Sort<TKey, TValue>(TKey[] keys, TValue[] items, int index, int length, IComparer<TKey> comparer)
    {
        Wrong.Null(keys, "keys");
        if (index < 0) throw Wrong.Below("index");
        if (length < 0) throw Wrong.Below("length");
        if (keys.Length - index < length || items != null && index > items.Length - length) throw Wrong.Lengths();
        if (length < 2) return;
        if (items == null)
        {
            Array.Sort(keys, index, length, comparer);
            return;
        }
        // The same steps on the same elements, so equal keys end where they do.
        var k = new TKey[length];
        var v = new TValue[length];
        Array.Copy(keys, index, k, 0, length);
        Array.Copy(items, index, v, 0, length);
        Array.Sort(k, v, comparer);
        Array.Copy(k, 0, keys, index, length);
        Array.Copy(v, 0, items, index, length);
    }

    public static void Sort(Array keys, Array items, int index, int length, IComparer comparer)
    {
        Wrong.Null(keys, "keys");
        var k = new object[length];
        Array.Copy(keys, index, k, 0, length);
        object[] v = items == null ? null : new object[length];
        if (v != null) Array.Copy(items, index, v, 0, length);
        Sort(k, v, 0, length, comparer == null ? null : new Older(comparer));
        Array.Copy(k, 0, keys, index, length);
        if (v != null) Array.Copy(v, 0, items, index, length);
    }

    sealed class Older(IComparer comparer) : IComparer<object>
    {
        public int Compare(object x, object y) => comparer.Compare(x, y);
    }
}

static class System_Collections_Generic_List_1
{
    public static int BinarySearch<T>(List<T> list, T item) => BinarySearch(list, 0, list.Count, item, null);
    public static int BinarySearch<T>(List<T> list, T item, IComparer<T> comparer) => BinarySearch(list, 0, list.Count, item, comparer);

    public static int BinarySearch<T>(List<T> list, int index, int count, T item, IComparer<T> comparer)
    {
        Part(list, index, count);
        comparer ??= Comparer<T>.Default;
        int low = index, high = index + count - 1;
        while (low <= high)
        {
            int middle = low + (high - low >> 1), order = comparer.Compare(list[middle], item);
            if (order == 0) return middle;
            if (order < 0) low = middle + 1; else high = middle - 1;
        }
        return ~low;
    }

    static void Part<T>(List<T> list, int index, int count)
    {
        if (index < 0) throw Wrong.Below("index");
        if (count < 0) throw Wrong.Below("count");
        if (list.Count - index < count) throw Wrong.Lengths();
    }

    public static int FindIndex<T>(List<T> list, int startIndex, Predicate<T> match) => FindIndex(list, startIndex, list.Count - startIndex, match);

    public static int FindIndex<T>(List<T> list, int startIndex, int count, Predicate<T> match)
    {
        if ((uint)startIndex > (uint)list.Count) throw Wrong.Start();
        if (count < 0 || startIndex > list.Count - count) throw Wrong.Count();
        Wrong.Null(match, "match");
        for (int i = startIndex; i < startIndex + count; i++) if (match(list[i])) return i;
        return -1;
    }

    public static int FindLastIndex<T>(List<T> list, int startIndex, Predicate<T> match) => FindLastIndex(list, startIndex, startIndex + 1, match);

    public static int FindLastIndex<T>(List<T> list, int startIndex, int count, Predicate<T> match)
    {
        Wrong.Null(match, "match");
        if (list.Count == 0 ? startIndex != -1 : (uint)startIndex >= (uint)list.Count) throw Wrong.Start();
        if (count < 0 || startIndex - count + 1 < 0) throw Wrong.Count();
        for (int i = startIndex; i > startIndex - count; i--) if (match(list[i])) return i;
        return -1;
    }

    public static List<T> Slice<T>(List<T> list, int start, int length) => list.GetRange(start, length);
    public static int IndexOf<T>(List<T> list, T item, int index) => index > list.Count ? throw Wrong.Start("index") : IndexOf(list, item, index, list.Count - index);

    public static int IndexOf<T>(List<T> list, T item, int index, int count)
    {
        if ((uint)index > (uint)list.Count) throw Wrong.Start("index");
        if (count < 0 || index > list.Count - count) throw Wrong.Count();
        var same = EqualityComparer<T>.Default;
        for (int i = index; i < index + count; i++) if (same.Equals(list[i], item)) return i;
        return -1;
    }

    public static int LastIndexOf<T>(List<T> list, T item, int index) => index >= list.Count ? throw Wrong.Index() : LastIndexOf(list, item, index, index + 1);

    public static int LastIndexOf<T>(List<T> list, T item, int index, int count)
    {
        if (list.Count != 0 && index < 0) throw Wrong.Below("index");
        if (list.Count != 0 && count < 0) throw Wrong.Below("count");
        if (list.Count == 0) return -1;
        if (index >= list.Count) throw new ArgumentOutOfRangeException("index", "Must be less than or equal to the size of the collection.");
        if (count > index + 1) throw new ArgumentOutOfRangeException("count", "Must be less than or equal to the size of the collection.");
        var same = EqualityComparer<T>.Default;
        for (int i = index; i > index - count; i--) if (same.Equals(list[i], item)) return i;
        return -1;
    }

    public static void Reverse<T>(List<T> list, int index, int count)
    {
        Part(list, index, count);
        for (int a = index, b = index + count - 1; a < b; a++, b--) (list[a], list[b]) = (list[b], list[a]);
    }

    public static void Sort<T>(List<T> list, int index, int count, IComparer<T> comparer)
    {
        Part(list, index, count);
        if (count < 2) return;
        T[] part = list.GetRange(index, count).ToArray();
        Array.Sort(part, comparer);
        for (int i = 0; i < count; i++) list[index + i] = part[i];
    }
}

static class System_Collections_Generic_HashSet_1
{
    public static int get_Capacity<T>(HashSet<T> set) => set.EnsureCapacity(0);
    public static void CopyTo<T>(HashSet<T> set, T[] array) => CopyTo(set, array, 0, set.Count);
    public static void CopyTo<T>(HashSet<T> set, T[] array, int arrayIndex) => CopyTo(set, array, arrayIndex, set.Count);

    public static void CopyTo<T>(HashSet<T> set, T[] array, int arrayIndex, int count)
    {
        Wrong.Null(array, "array");
        if (arrayIndex < 0) throw new ArgumentOutOfRangeException("arrayIndex", "arrayIndex ('" + arrayIndex + "') must be a non-negative value.");
        if (count < 0) throw new ArgumentOutOfRangeException("count", "count ('" + count + "') must be a non-negative value.");
        if (arrayIndex > array.Length || count > array.Length - arrayIndex) throw Wrong.Room();
        if (count == 0) return;
        foreach (T item in set)
        {
            array[arrayIndex++] = item;
            if (--count == 0) return;
        }
    }

    public static bool TryGetValue<T>(HashSet<T> set, T equalValue, out T actualValue)
    {
        if (set.Contains(equalValue))
            foreach (T item in set) if (set.Comparer.Equals(item, equalValue)) { actualValue = item; return true; }
        actualValue = default;
        return false;
    }

    public static void TrimExcess<T>(HashSet<T> set, int capacity)
    {
        if (capacity < set.Count) throw new ArgumentOutOfRangeException("capacity", "capacity ('" + capacity + "') must be greater than or equal to '" + set.Count + "'.");
        set.TrimExcess();
        set.EnsureCapacity(capacity);
    }

    public static IEqualityComparer<HashSet<T>> CreateSetComparer<T>() => new Sets<T>();

    sealed class Sets<T> : IEqualityComparer<HashSet<T>>
    {
        public bool Equals(HashSet<T> x, HashSet<T> y) => ReferenceEquals(x, y) || x != null && y != null && x.SetEquals(y);
        public int GetHashCode(HashSet<T> set)
        {
            int hash = 0;
            if (set != null) foreach (T item in set) if (item != null) hash ^= item.GetHashCode();
            return hash;
        }
        public override bool Equals(object other) => other is Sets<T>;
        public override int GetHashCode() => 1;
    }
}

static class System_Collections_Generic_Dictionary_2
{
    public static int get_Capacity<TKey, TValue>(Dictionary<TKey, TValue> dictionary) => dictionary.EnsureCapacity(0);
}

static class System_Collections_Generic_Dictionary_2_KeyCollection
{
    public static bool Contains<TKey, TValue>(Dictionary<TKey, TValue>.KeyCollection keys, TKey item)
    {
        foreach (TKey key in keys) if (EqualityComparer<TKey>.Default.Equals(key, item)) return true;
        return false;
    }

    public static void CopyTo<TKey, TValue>(Dictionary<TKey, TValue>.KeyCollection keys, TKey[] array, int index)
    {
        Wrong.Null(array, "array");
        if (index < 0 || index > array.Length) throw Wrong.Below("index");
        if (array.Length - index < keys.Count) throw Wrong.Room();
        foreach (TKey key in keys) array[index++] = key;
    }
}

static class System_Collections_Generic_Dictionary_2_ValueCollection
{
    public static void CopyTo<TKey, TValue>(Dictionary<TKey, TValue>.ValueCollection values, TValue[] array, int index)
    {
        Wrong.Null(array, "array");
        if (index < 0 || index > array.Length) throw Wrong.Below("index");
        if (array.Length - index < values.Count) throw Wrong.Room();
        foreach (TValue value in values) array[index++] = value;
    }
}

static class System_Collections_Generic_Queue_1
{
    public static int get_Capacity<T>(Queue<T> queue) => queue.EnsureCapacity(0);
    public static void CopyTo<T>(Queue<T> queue, T[] array, int arrayIndex)
    {
        Wrong.Null(array, "array");
        if (arrayIndex < 0 || arrayIndex > array.Length) throw Wrong.Start("arrayIndex");
        if (array.Length - arrayIndex < queue.Count) throw Wrong.Lengths();
        foreach (T item in queue) array[arrayIndex++] = item;
    }

    public static void TrimExcess<T>(Queue<T> queue, int capacity)
    {
        if (capacity < 0 || capacity < queue.Count) throw new ArgumentOutOfRangeException("capacity", "capacity ('" + capacity + "') must be greater than or equal to '" + queue.Count + "'.");
        queue.TrimExcess();
        queue.EnsureCapacity(capacity);
    }
}

static class System_Collections_Generic_Stack_1
{
    public static int get_Capacity<T>(Stack<T> stack) => stack.EnsureCapacity(0);
    public static void CopyTo<T>(Stack<T> stack, T[] array, int arrayIndex)
    {
        Wrong.Null(array, "array");
        if (arrayIndex < 0 || arrayIndex > array.Length) throw Wrong.Start("arrayIndex");
        if (array.Length - arrayIndex < stack.Count) throw Wrong.Lengths();
        foreach (T item in stack) array[arrayIndex++] = item;
    }

    public static void TrimExcess<T>(Stack<T> stack, int capacity)
    {
        if (capacity < 0 || capacity < stack.Count) throw new ArgumentOutOfRangeException("capacity", "capacity ('" + capacity + "') must be greater than or equal to '" + stack.Count + "'.");
        stack.TrimExcess();
        stack.EnsureCapacity(capacity);
    }
}

static class System_Collections_ObjectModel_ReadOnlyCollection_1
{
    public static void CopyTo<T>(ReadOnlyCollection<T> list, T[] array, int index)
    {
        Wrong.Copy(array, index, list.Count, "index");
        for (int i = 0; i < list.Count; i++) array[index + i] = list[i];
    }
}

static class System_Collections_Generic_CollectionExtensions
{
    public static TValue GetValueOrDefault<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> dictionary, TKey key) => GetValueOrDefault(dictionary, key, default);
    public static TValue GetValueOrDefault<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue)
    {
        Wrong.Null(dictionary, "dictionary");
        return dictionary.TryGetValue(key, out TValue value) ? value : defaultValue;
    }

    public static bool TryAdd<TKey, TValue>(IDictionary<TKey, TValue> dictionary, TKey key, TValue value)
    {
        Wrong.Null(dictionary, "dictionary");
        if (dictionary.ContainsKey(key)) return false;
        dictionary.Add(key, value);
        return true;
    }

    public static bool Remove<TKey, TValue>(IDictionary<TKey, TValue> dictionary, TKey key, out TValue value)
    {
        Wrong.Null(dictionary, "dictionary");
        return dictionary.TryGetValue(key, out value) && dictionary.Remove(key);
    }

    public static ReadOnlyCollection<T> AsReadOnly<T>(IList<T> list) => new ReadOnlyCollection<T>(list);
    public static ReadOnlyDictionary<TKey, TValue> AsReadOnly<TKey, TValue>(IDictionary<TKey, TValue> dictionary) => new ReadOnlyDictionary<TKey, TValue>(dictionary);
}

static class System_Collections_Generic_EqualityComparer_1
{
    public static EqualityComparer<T> Create<T>(Func<T, T, bool> equals, Func<T, int> getHashCode) => equals == null ? throw new ArgumentNullException("equals") : new Given<T>(equals, getHashCode);

    sealed class Given<T>(Func<T, T, bool> equals, Func<T, int> hash) : EqualityComparer<T>
    {
        public override bool Equals(T x, T y) => equals(x, y);
        public override int GetHashCode(T value) => hash == null ? throw new NotSupportedException("Specified method is not supported.") : hash(value);
    }
}

static class System_Collections_DictionaryEntry
{
    public static void Deconstruct(DictionaryEntry entry, out object key, out object value) => (key, value) = (entry.Key, entry.Value);
    public static string ToString(DictionaryEntry entry) => "[" + entry.Key + ", " + entry.Value + "]";
}
