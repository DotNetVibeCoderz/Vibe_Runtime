using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

// Collections that announce their changes, and the interfaces they announce
// them through. What a view model is made of.

namespace System.ComponentModel
{
    public class PropertyChangedEventArgs : EventArgs
    {
        public PropertyChangedEventArgs(string propertyName) { PropertyName = propertyName; }
        public virtual string PropertyName { get; }
    }

    public delegate void PropertyChangedEventHandler(object sender, PropertyChangedEventArgs e);

    public interface INotifyPropertyChanged
    {
        event PropertyChangedEventHandler PropertyChanged;
    }

    public class PropertyChangingEventArgs : EventArgs
    {
        public PropertyChangingEventArgs(string propertyName) { PropertyName = propertyName; }
        public virtual string PropertyName { get; }
    }

    public delegate void PropertyChangingEventHandler(object sender, PropertyChangingEventArgs e);

    public interface INotifyPropertyChanging
    {
        event PropertyChangingEventHandler PropertyChanging;
    }
}

namespace System.Collections.Specialized
{
    public enum NotifyCollectionChangedAction { Add, Remove, Replace, Move, Reset }

    public class NotifyCollectionChangedEventArgs : EventArgs
    {
        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action)
        {
            Action = action;
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, object changedItem, int index)
        {
            Action = action;
            var items = new List<object> { changedItem };
            if (action == NotifyCollectionChangedAction.Remove) { OldItems = items; OldStartingIndex = index; }
            else { NewItems = items; NewStartingIndex = index; }
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, object newItem, object oldItem, int index)
        {
            Action = action;
            NewItems = new List<object> { newItem };
            OldItems = new List<object> { oldItem };
            NewStartingIndex = OldStartingIndex = index;
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, object changedItem, int index, int oldIndex)
        {
            Action = action;
            NewItems = OldItems = new List<object> { changedItem };
            NewStartingIndex = index;
            OldStartingIndex = oldIndex;
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, object changedItem)
            : this(action, changedItem, -1) { }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, object newItem, object oldItem)
            : this(action, newItem, oldItem, -1) { }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, IList changedItems)
            : this(action, changedItems, -1) { }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, IList changedItems, int startingIndex)
        {
            Action = action;
            if (action == NotifyCollectionChangedAction.Remove) { OldItems = changedItems; OldStartingIndex = startingIndex; }
            else { NewItems = changedItems; NewStartingIndex = startingIndex; }
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, IList newItems, IList oldItems)
            : this(action, newItems, oldItems, -1) { }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, IList newItems, IList oldItems, int startingIndex)
        {
            Action = action;
            NewItems = newItems;
            OldItems = oldItems;
            NewStartingIndex = OldStartingIndex = startingIndex;
        }

        public NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction action, IList changedItems, int index, int oldIndex)
        {
            Action = action;
            NewItems = OldItems = changedItems;
            NewStartingIndex = index;
            OldStartingIndex = oldIndex;
        }

        public NotifyCollectionChangedAction Action { get; }
        public IList NewItems { get; }
        public IList OldItems { get; }
        public int NewStartingIndex { get; } = -1;
        public int OldStartingIndex { get; } = -1;
    }

    public delegate void NotifyCollectionChangedEventHandler(object sender, NotifyCollectionChangedEventArgs e);

    public interface INotifyCollectionChanged
    {
        event NotifyCollectionChangedEventHandler CollectionChanged;
    }
}

namespace System.Collections.ObjectModel
{
    /// <summary>A list whose every change goes through four methods a subclass can override.</summary>
    public class Collection<T> : IList<T>, IReadOnlyList<T>, IList
    {
        private readonly IList<T> items;

        public Collection() { items = new List<T>(); }

        public Collection(IList<T> list)
        {
            if (list == null) throw new ArgumentNullException(nameof(list));
            items = list;
        }

        protected IList<T> Items => items;
        public int Count => items.Count;
        bool ICollection<T>.IsReadOnly => false;

        public T this[int index]
        {
            get => items[index];
            set
            {
                Check(index, items.Count - 1);
                SetItem(index, value);
            }
        }

        private static void Check(int index, int last)
        {
            if (index < 0 || index > last)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than the size of the collection.");
        }

        public void Add(T item) => InsertItem(items.Count, item);
        public void Clear() => ClearItems();
        public bool Contains(T item) => items.Contains(item);
        public int IndexOf(T item) => items.IndexOf(item);

        public void CopyTo(T[] array, int index)
        {
            for (var i = 0; i < items.Count; i++) array[index + i] = items[i];
        }

        public void Insert(int index, T item)
        {
            Check(index, items.Count);
            InsertItem(index, item);
        }

        public bool Remove(T item)
        {
            var index = items.IndexOf(item);
            if (index < 0) return false;
            RemoveItem(index);
            return true;
        }

        public void RemoveAt(int index)
        {
            Check(index, items.Count - 1);
            RemoveItem(index);
        }

        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

        bool IList.IsReadOnly => items.IsReadOnly;
        bool IList.IsFixedSize => items is IList list ? list.IsFixedSize : items.IsReadOnly;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => items is ICollection list ? list.SyncRoot : this;
        object IList.this[int index] { get => items[index]; set => this[index] = Typed(value, nameof(value)); }

        int IList.Add(object value)
        {
            Add(Typed(value, nameof(value)));
            return Count - 1;
        }

        bool IList.Contains(object value) => Fits(value) && Contains((T)value);
        int IList.IndexOf(object value) => Fits(value) ? IndexOf((T)value) : -1;
        void IList.Insert(int index, object value) => Insert(index, Typed(value, nameof(value)));

        void IList.Remove(object value)
        {
            if (Fits(value)) Remove((T)value);
        }

        void ICollection.CopyTo(Array array, int index)
        {
            if (array == null) throw new ArgumentNullException(nameof(array));
            for (var i = 0; i < items.Count; i++) array.SetValue(items[i], index + i);
        }

        private static bool Fits(object value) => value is T || value == null && default(T) == null;

        private static T Typed(object value, string name)
        {
            if (value == null && default(T) != null) throw new ArgumentNullException(name);
            if (!Fits(value)) throw new ArgumentException($"The value \"{value}\" is not of type \"{typeof(T)}\" and cannot be used in this generic collection.", name);
            return (T)value;
        }

        protected virtual void ClearItems() => items.Clear();
        protected virtual void InsertItem(int index, T item) => items.Insert(index, item);
        protected virtual void RemoveItem(int index) => items.RemoveAt(index);
        protected virtual void SetItem(int index, T item) => items[index] = item;
    }

    public abstract class KeyedCollection<TKey, TItem> : Collection<TItem>
    {
        private readonly Dictionary<TKey, TItem> byKey;

        protected KeyedCollection() : this(null) { }
        protected KeyedCollection(IEqualityComparer<TKey> comparer) { Comparer = comparer ?? EqualityComparer<TKey>.Default; byKey = comparer == null ? new Dictionary<TKey, TItem>() : new Dictionary<TKey, TItem>(comparer); }
        protected KeyedCollection(IEqualityComparer<TKey> comparer, int dictionaryCreationThreshold) : this(comparer) { }

        /// <summary>Where the items are looked up; there from the start here, whatever the threshold.</summary>
        protected IDictionary<TKey, TItem> Dictionary => byKey;
        public IEqualityComparer<TKey> Comparer { get; }

        protected void ChangeItemKey(TItem item, TKey newKey)
        {
            TKey old = GetKeyForItem(item);
            if (Comparer.Equals(old, newKey)) return;
            byKey.Remove(old);
            byKey.Add(newKey, item);
        }

        protected abstract TKey GetKeyForItem(TItem item);

        public TItem this[TKey key] => byKey.TryGetValue(key, out var item)
            ? item
            : throw new KeyNotFoundException($"The given key '{key}' was not present in the dictionary.");

        public bool Contains(TKey key) => byKey.ContainsKey(key);
        public bool TryGetValue(TKey key, out TItem item) => byKey.TryGetValue(key, out item);

        public bool Remove(TKey key) => byKey.TryGetValue(key, out var item) && Remove(item);

        protected override void ClearItems()
        {
            base.ClearItems();
            byKey.Clear();
        }

        protected override void InsertItem(int index, TItem item)
        {
            byKey.Add(GetKeyForItem(item), item);
            base.InsertItem(index, item);
        }

        protected override void RemoveItem(int index)
        {
            byKey.Remove(GetKeyForItem(Items[index]));
            base.RemoveItem(index);
        }

        protected override void SetItem(int index, TItem item)
        {
            byKey.Remove(GetKeyForItem(Items[index]));
            byKey.Add(GetKeyForItem(item), item);
            base.SetItem(index, item);
        }
    }

    public class ObservableCollection<T> : Collection<T>, INotifyCollectionChanged, INotifyPropertyChanged
    {
        private int handling;

        public ObservableCollection() { }

        public ObservableCollection(IEnumerable<T> collection) : base(new List<T>(collection)) { }

        public ObservableCollection(List<T> list) : base(new List<T>(list)) { }

        public virtual event NotifyCollectionChangedEventHandler CollectionChanged;
        protected virtual event PropertyChangedEventHandler PropertyChanged;

        event PropertyChangedEventHandler INotifyPropertyChanged.PropertyChanged
        {
            add => PropertyChanged += value;
            remove => PropertyChanged -= value;
        }

        public void Move(int oldIndex, int newIndex) => MoveItem(oldIndex, newIndex);

        // A handler may change the collection when it is the only one: with two,
        // the second would hear of changes out of order.
        protected void CheckReentrancy()
        {
            if (handling > 0 && CollectionChanged != null && CollectionChanged.GetInvocationList().Length > 1)
                throw new InvalidOperationException("Cannot change ObservableCollection during a CollectionChanged event.");
        }

        protected override void ClearItems()
        {
            CheckReentrancy();
            base.ClearItems();
            CountChanged();
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }

        protected override void InsertItem(int index, T item)
        {
            CheckReentrancy();
            base.InsertItem(index, item);
            CountChanged();
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (object)item, index));
        }

        protected override void RemoveItem(int index)
        {
            CheckReentrancy();
            var removed = this[index];
            base.RemoveItem(index);
            CountChanged();
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, (object)removed, index));
        }

        protected override void SetItem(int index, T item)
        {
            CheckReentrancy();
            var old = this[index];
            base.SetItem(index, item);
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, (object)item, (object)old, index));
        }

        protected virtual void MoveItem(int oldIndex, int newIndex)
        {
            CheckReentrancy();
            var moved = this[oldIndex];
            base.RemoveItem(oldIndex);
            base.InsertItem(newIndex, moved);
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, (object)moved, newIndex, oldIndex));
        }

        private void CountChanged()
        {
            OnPropertyChanged(new PropertyChangedEventArgs("Count"));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        }

        protected virtual void OnPropertyChanged(PropertyChangedEventArgs e) => PropertyChanged?.Invoke(this, e);

        protected virtual void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
        {
            var handler = CollectionChanged;
            if (handler == null) return;
            handling++;
            try { handler(this, e); }
            finally { handling--; }
        }
    }
}
