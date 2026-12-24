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

    /// <summary>The pool, a synchronization context, or a program's own.
    /// The runtime knows one by the place its tasks are posted to.</summary>
    public abstract class TaskScheduler
    {
        // The first field: the runtime reads it. Null is the pool.
        readonly SynchronizationContext _place;
        static readonly TaskScheduler s_pool = new Posting(null);
        static int s_last;
        int _id;

        protected TaskScheduler() { _place = PlaceFor(this, QueueTask); }
        TaskScheduler(SynchronizationContext place) { _place = place; }

        public static TaskScheduler Default => s_pool;
        public static TaskScheduler Current => (TaskScheduler)Running() ?? s_pool;
        public static TaskScheduler FromCurrentSynchronizationContext()
            => new Posting(SynchronizationContext.Current ?? throw new InvalidOperationException("The current SynchronizationContext may not be used as a TaskScheduler."));

        /// <summary>Where this thread's awaits go on: its synchronization context,
        /// or the scheduler of the task it runs, which is no such context.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern SynchronizationContext Place();

        /// <summary>The scheduler whose task this thread runs, null for none.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern object Running();

        /// <summary>A place that gives <paramref name="queue"/> what is posted to it
        /// (QueuedByScheduler, beside its base class in RustBCL.Framework).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern SynchronizationContext PlaceFor(object scheduler, Action<Task> queue);

        sealed class Posting : TaskScheduler
        {
            internal Posting(SynchronizationContext context) : base(context) { }
            public override int MaximumConcurrencyLevel => _place == null ? int.MaxValue : 1;
            protected internal override void QueueTask(Task task)
            {
                if (_place == null) Task.Run(() => TryExecuteTask(task));
                else _place.Post(t => TryExecuteTask((Task)t), task);
            }
            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => TryExecuteTask(task);
            protected override System.Collections.Generic.IEnumerable<Task> GetScheduledTasks() => null;
        }

        protected internal abstract void QueueTask(Task task);
        protected abstract bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued);
        protected abstract System.Collections.Generic.IEnumerable<Task> GetScheduledTasks();
        protected internal virtual bool TryDequeue(Task task) => false;

        protected bool TryExecuteTask(Task task)
        {
            if (task.Status != TaskStatus.Created) return false;
            SynchronizationContext before = Place();
            SynchronizationContext.SetSynchronizationContext(_place);
            try { task.RunSynchronously(); }
            catch (InvalidOperationException) when (task.Status != TaskStatus.Created) { return false; }
            finally { SynchronizationContext.SetSynchronizationContext(before); }
            return true;
        }

        public virtual int MaximumConcurrencyLevel => int.MaxValue;
        public int Id
        {
            get
            {
                if (_id == 0) Interlocked.CompareExchange(ref _id, Interlocked.Increment(ref s_last), 0);
                return _id;
            }
        }
        public static event EventHandler<UnobservedTaskExceptionEventArgs> UnobservedTaskException { add { } remove { } }
    }

    /// <summary>Two schedulers over another: the tasks of one run by themselves,
    /// those of the other beside each other but never beside one of the first.</summary>
    public class ConcurrentExclusiveSchedulerPair
    {
        sealed class Half : TaskScheduler
        {
            readonly ConcurrentExclusiveSchedulerPair _pair;
            readonly int _most;
            internal readonly System.Collections.Generic.Queue<Task> Waiting = new();
            internal Half(ConcurrentExclusiveSchedulerPair pair, int most) { _pair = pair; _most = most; }
            public override int MaximumConcurrencyLevel => _most;
            protected internal override void QueueTask(Task task)
            {
                lock (_pair._lock)
                {
                    if (_pair._closed) throw new InvalidOperationException("The task scheduler has been completed and may not be used to queue any more tasks.");
                    Waiting.Enqueue(task);
                }
                _pair.Go();
            }
            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => !taskWasPreviouslyQueued && Current == this && TryExecuteTask(task);
            protected override System.Collections.Generic.IEnumerable<Task> GetScheduledTasks() { lock (_pair._lock) return Waiting.ToArray(); }
            internal void Run(Task task) => TryExecuteTask(task);
        }

        readonly object _lock = new object();
        readonly TaskScheduler _under;
        readonly int _most, _each;
        readonly Half _concurrent, _exclusive;
        readonly TaskCompletionSource _done = new TaskCompletionSource();
        int _running;
        bool _alone, _closed;

        public ConcurrentExclusiveSchedulerPair() : this(TaskScheduler.Default, Environment.ProcessorCount, -1) { }
        public ConcurrentExclusiveSchedulerPair(TaskScheduler taskScheduler) : this(taskScheduler, Environment.ProcessorCount, -1) { }
        public ConcurrentExclusiveSchedulerPair(TaskScheduler taskScheduler, int maxConcurrencyLevel) : this(taskScheduler, maxConcurrencyLevel, -1) { }
        public ConcurrentExclusiveSchedulerPair(TaskScheduler taskScheduler, int maxConcurrencyLevel, int maxItemsPerTask)
        {
            _under = taskScheduler ?? throw new ArgumentNullException(nameof(taskScheduler));
            if (maxConcurrencyLevel == 0 || maxConcurrencyLevel < -1) throw new ArgumentOutOfRangeException(nameof(maxConcurrencyLevel));
            if (maxItemsPerTask == 0 || maxItemsPerTask < -1) throw new ArgumentOutOfRangeException(nameof(maxItemsPerTask));
            int level = taskScheduler.MaximumConcurrencyLevel;
            _most = maxConcurrencyLevel == -1 ? int.MaxValue : maxConcurrencyLevel;
            if (level > 0 && level < _most) _most = level;
            _each = maxItemsPerTask == -1 ? int.MaxValue : maxItemsPerTask;
            _concurrent = new Half(this, _most);
            _exclusive = new Half(this, 1);
        }

        public TaskScheduler ConcurrentScheduler => _concurrent;
        public TaskScheduler ExclusiveScheduler => _exclusive;
        public Task Completion => _done.Task;

        public void Complete()
        {
            lock (_lock) _closed = true;
            Go();
        }

        /// <summary>Starts what may run now. One that waits to be alone goes first.</summary>
        void Go()
        {
            int start = 0;
            bool alone = false, done = false;
            lock (_lock)
            {
                if (_alone) return;
                if (_exclusive.Waiting.Count > 0)
                {
                    if (_running > 0) return;
                    _alone = alone = true;
                }
                else
                {
                    start = Math.Min(_concurrent.Waiting.Count, _most - _running);
                    if (start < 0) start = 0;
                    _running += start;
                    done = _closed && _running == 0;
                }
            }
            if (alone) Start(_exclusive);
            for (; start > 0; start--) Start(_concurrent);
            if (done) _done.TrySetResult();
        }

        void Start(Half half) => _under.QueueTask(new Task(() => Work(half)));

        void Work(Half half)
        {
            for (int n = 0; n < _each; n++)
            {
                Task next;
                lock (_lock)
                {
                    if (half.Waiting.Count == 0 || half == _concurrent && _exclusive.Waiting.Count > 0) break;
                    next = half.Waiting.Dequeue();
                }
                half.Run(next);
            }
            lock (_lock)
            {
                if (half == _exclusive) _alone = false;
                else _running--;
            }
            Go();
        }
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
