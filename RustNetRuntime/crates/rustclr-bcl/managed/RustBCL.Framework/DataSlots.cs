using System.Collections.Generic;

namespace System
{
    /// <summary>A thread data slot (Thread.AllocateDataSlot / GetData / SetData):
    /// one value per managed thread. The natives in gaps.rs call Get and Set.</summary>
    public sealed class LocalDataStoreSlot
    {
        readonly Dictionary<int, object> _data = new Dictionary<int, object>();

        internal object Get()
        {
            lock (_data) return _data.TryGetValue(Environment.CurrentManagedThreadId, out object v) ? v : null;
        }

        internal void Set(object value)
        {
            lock (_data) _data[Environment.CurrentManagedThreadId] = value;
        }
    }
}
