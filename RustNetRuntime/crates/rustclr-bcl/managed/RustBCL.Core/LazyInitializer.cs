// System.Threading.LazyInitializer: initialize a field once.
#nullable disable
namespace System.Threading
{
    public static class LazyInitializer
    {
        public static T EnsureInitialized<T>(ref T target) where T : class
        {
            if (Volatile.Read(ref target) is T value) return value;
            Interlocked.CompareExchange(ref target, Activator.CreateInstance<T>(), null);
            return target;
        }

        public static T EnsureInitialized<T>(ref T target, Func<T> valueFactory) where T : class
        {
            if (Volatile.Read(ref target) is T value) return value;
            T created = valueFactory();
            if (created == null) throw new InvalidOperationException("The lazily-initialized type does not have a public, parameterless constructor.");
            Interlocked.CompareExchange(ref target, created, null);
            return target;
        }

        public static T EnsureInitialized<T>(ref T target, ref bool initialized, ref object syncLock)
        {
            if (Volatile.Read(ref initialized)) return target;
            lock (EnsureLock(ref syncLock))
            {
                if (!initialized) { target = Activator.CreateInstance<T>(); Volatile.Write(ref initialized, true); }
            }
            return target;
        }

        public static T EnsureInitialized<T>(ref T target, ref bool initialized, ref object syncLock, Func<T> valueFactory)
        {
            if (Volatile.Read(ref initialized)) return target;
            lock (EnsureLock(ref syncLock))
            {
                if (!initialized) { target = valueFactory(); Volatile.Write(ref initialized, true); }
            }
            return target;
        }

        public static T EnsureInitialized<T>(ref T target, ref object syncLock, Func<T> valueFactory) where T : class
        {
            if (Volatile.Read(ref target) is T value) return value;
            lock (EnsureLock(ref syncLock))
            {
                if (Volatile.Read(ref target) == null) Volatile.Write(ref target, valueFactory());
            }
            return target;
        }

        private static object EnsureLock(ref object syncLock)
        {
            if (syncLock == null) Interlocked.CompareExchange(ref syncLock, new object(), null);
            return syncLock;
        }
    }
}
