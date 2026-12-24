// The comparing interfaces without a type parameter, and other types that more
// than one of the assemblies names. Here because this assembly
// names nothing of the other ones, which name these: two that name each other
// cannot both be loaded first.

using System.Globalization;

namespace System.Collections
{
    public interface IComparer { int Compare(object x, object y); }

    public interface IEqualityComparer
    {
        bool Equals(object x, object y);
        int GetHashCode(object obj);
    }

    public interface IStructuralComparable { int CompareTo(object other, IComparer comparer); }

    public sealed class Comparer : IComparer
    {
        public static readonly Comparer Default = new Comparer(CultureInfo.InvariantCulture);
        public static readonly Comparer DefaultInvariant = new Comparer(CultureInfo.InvariantCulture);
        public Comparer(CultureInfo culture) { if (culture == null) throw new ArgumentNullException(nameof(culture)); }

        public int Compare(object a, object b)
        {
            if (a == b) return 0;
            if (a == null) return -1;
            if (b == null) return 1;
            if (a is IComparable ca) return ca.CompareTo(b);
            if (b is IComparable cb) return -cb.CompareTo(a);
            throw new ArgumentException("At least one object must implement IComparable.");
        }
    }
}

namespace System.Reflection
{
    public struct InterfaceMapping
    {
        public Type TargetType, InterfaceType;
        public MethodInfo[] TargetMethods, InterfaceMethods;
    }

    /// <summary>What Type.GetInterfaceMap calls.</summary>
    static class InterfaceMaps
    {
        static InterfaceMapping Of(Type target, Type of, MethodInfo[] declared, MethodInfo[] found)
            => new InterfaceMapping { TargetType = target, InterfaceType = of, InterfaceMethods = declared, TargetMethods = found };
    }
}

namespace System
{
    public interface IServiceProvider { object GetService(Type serviceType); }
}

namespace System.Threading.Tasks
{
    [Flags] public enum TaskCreationOptions { None = 0, PreferFairness = 1, LongRunning = 2, AttachedToParent = 4, DenyChildAttach = 8, HideScheduler = 16, RunContinuationsAsynchronously = 64 }

    /// <summary>There is one, the pool, and one for each synchronization context.
    /// Of a program's own scheduler, nothing is asked.</summary>
    public abstract class TaskScheduler
    {
        sealed class Pool : TaskScheduler { }
        static readonly TaskScheduler s_pool = new Pool();
        public static TaskScheduler Default => s_pool;
        public static TaskScheduler Current => s_pool;
        public static TaskScheduler FromCurrentSynchronizationContext()
            => new Posting(SynchronizationContext.Current ?? throw new InvalidOperationException("The current SynchronizationContext may not be used as a TaskScheduler."));

        /// <summary>The runtime reads what it is made of.</summary>
        sealed class Posting : TaskScheduler
        {
            readonly SynchronizationContext _context;
            internal Posting(SynchronizationContext context) { _context = context; }
            public override int MaximumConcurrencyLevel => 1;
        }

        public virtual int MaximumConcurrencyLevel => Environment.ProcessorCount;
        public int Id => 1;
        public static event EventHandler<UnobservedTaskExceptionEventArgs> UnobservedTaskException { add { } remove { } }
    }

    public class UnobservedTaskExceptionEventArgs : EventArgs
    {
        public UnobservedTaskExceptionEventArgs(AggregateException exception) { Exception = exception; }
        public AggregateException Exception { get; }
        public bool Observed { get; private set; }
        public void SetObserved() => Observed = true;
    }
}

namespace System.Reflection
{
    public readonly struct ParameterModifier
    {
        readonly bool[] _byRef;
        public ParameterModifier(int parameterCount) { _byRef = new bool[parameterCount]; }
        public bool this[int index] { get => _byRef[index]; set => _byRef[index] = value; }
    }

    public interface ICustomAttributeProvider
    {
        object[] GetCustomAttributes(bool inherit);
        object[] GetCustomAttributes(Type attributeType, bool inherit);
        bool IsDefined(Type attributeType, bool inherit);
    }
}
