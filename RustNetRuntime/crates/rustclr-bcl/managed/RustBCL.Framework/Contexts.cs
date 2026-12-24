using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace System.Runtime.CompilerServices
{
    /// <summary>The rest of an async method, for an awaiter to call.</summary>
    sealed class AsyncStep
    {
        readonly object _cell;
        AsyncStep(object cell) { _cell = cell; }
        void Go() => Resume(_cell);
        public static Action After(object cell) => new AsyncStep(cell).Go;
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void Resume(object cell);

        // What goes on in a synchronization context, and what an async void
        // method tells it.
        static readonly SendOrPostCallback s_go = Go;
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void Go(object step);
        public static void Post(SynchronizationContext context, object step) => context.Post(s_go, step);
        public static void Started(SynchronizationContext context) => context.OperationStarted();
        public static void Ended(SynchronizationContext context) => context.OperationCompleted();

        public static void Throw(SynchronizationContext context, Exception exception)
        {
            ExceptionDispatchInfo thrown = ExceptionDispatchInfo.Capture(exception);
            if (context != null)
            {
                try
                {
                    context.Post(s => ((ExceptionDispatchInfo)s).Throw(), thrown);
                    context.OperationCompleted();
                    return;
                }
                catch (Exception refused) { thrown = ExceptionDispatchInfo.Capture(new AggregateException(exception, refused)); }
            }
            ThreadPool.QueueUserWorkItem(s => ((ExceptionDispatchInfo)s).Throw(), thrown);
        }
    }
}

namespace System.Threading
{
    interface IAsyncLocal { void Changed(object previous, object current, bool byContext); }

    public readonly struct AsyncLocalValueChangedArgs<T>
    {
        internal AsyncLocalValueChangedArgs(T previous, T current, bool changed) { PreviousValue = previous; CurrentValue = current; ThreadContextChanged = changed; }
        public T PreviousValue { get; }
        public T CurrentValue { get; }
        public bool ThreadContextChanged { get; }
    }

    /// <summary>A value of the execution context: what is started from here, and
    /// what goes on after an await, sees it, and changes it for itself.</summary>
    public sealed class AsyncLocal<T> : IAsyncLocal
    {
        readonly Action<AsyncLocalValueChangedArgs<T>> _changed;
        public AsyncLocal() { }
        public AsyncLocal(Action<AsyncLocalValueChangedArgs<T>> valueChangedHandler) { _changed = valueChangedHandler; }

        public T Value
        {
            get => ExecutionContext.Get(this) is object v ? (T)v : default;
            set => ExecutionContext.Set(this, value, _changed != null);
        }

        void IAsyncLocal.Changed(object previous, object current, bool byContext) =>
            _changed(new AsyncLocalValueChangedArgs<T>(previous is null ? default : (T)previous, current is null ? default : (T)current, byContext));
    }

    /// <summary>The values of every AsyncLocal at one moment. One never changes:
    /// a change makes another. The runtime keeps the one of each thread, and
    /// hands it on with what the thread queues, starts and waits for.</summary>
    public sealed class ExecutionContext : IDisposable, System.Runtime.Serialization.ISerializable
    {
        static readonly ExecutionContext s_default = new ExecutionContext(new IAsyncLocal[0], new object[0], new IAsyncLocal[0]);
        readonly IAsyncLocal[] _locals;
        readonly object[] _values;
        // Those that want to be told.
        readonly IAsyncLocal[] _watching;

        ExecutionContext(IAsyncLocal[] locals, object[] values, IAsyncLocal[] watching) { _locals = locals; _values = values; _watching = watching; }

        // Null is the empty one, on every thread that never set anything.
        static ExecutionContext Now { [MethodImpl(MethodImplOptions.InternalCall)] get; }
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern void Switch(ExecutionContext to, bool suppressed);
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern bool IsFlowSuppressed();

        object Of(IAsyncLocal local)
        {
            for (int i = 0; i < _locals.Length; i++) if ((object)_locals[i] == (object)local) return _values[i];
            return null;
        }

        internal static object Get(IAsyncLocal local) => Now?.Of(local);

        internal static void Set(IAsyncLocal local, object value, bool watched)
        {
            ExecutionContext now = Now ?? s_default;
            object before = now.Of(local);
            if (before == value) return;
            int at = Array.IndexOf(now._locals, local), n = now._locals.Length;
            var locals = now._locals;
            object[] values;
            if (at >= 0)
            {
                values = (object[])now._values.Clone();
                values[at] = value;
            }
            else
            {
                locals = new IAsyncLocal[n + 1];
                values = new object[n + 1];
                Array.Copy(now._locals, locals, n);
                Array.Copy(now._values, values, n);
                locals[n] = local;
                values[n] = value;
            }
            var watching = now._watching;
            if (watched && Array.IndexOf(watching, local) < 0)
            {
                watching = new IAsyncLocal[watching.Length + 1];
                Array.Copy(now._watching, watching, watching.Length - 1);
                watching[watching.Length - 1] = local;
            }
            Switch(new ExecutionContext(locals, values, watching), IsFlowSuppressed());
            if (watched) local.Changed(before, value, false);
        }

        static void Go(ExecutionContext to, bool suppressed)
        {
            ExecutionContext from = Now;
            Switch(to, suppressed);
            if (from == to) return;
            if (from != null) Tell(from._watching, from, to, null);
            if (to != null) Tell(to._watching, from, to, from?._watching);
        }

        static void Tell(IAsyncLocal[] watching, ExecutionContext from, ExecutionContext to, IAsyncLocal[] told)
        {
            foreach (IAsyncLocal local in watching)
            {
                if (told != null && Array.IndexOf(told, local) >= 0) continue;
                object before = from?.Of(local), after = to?.Of(local);
                if (before != after) local.Changed(before, after, true);
            }
        }

        public static ExecutionContext Capture() => IsFlowSuppressed() ? null : Now ?? s_default;

        public static void Run(ExecutionContext executionContext, ContextCallback callback, object state)
        {
            if (executionContext == null) throw new InvalidOperationException("Cannot call Set on a null context");
            ExecutionContext before = Now;
            bool suppressed = IsFlowSuppressed();
            SynchronizationContext posting = SynchronizationContext.Current;
            Go(executionContext, false);
            try { callback(state); }
            finally
            {
                if (SynchronizationContext.Current != posting) SynchronizationContext.SetSynchronizationContext(posting);
                Go(before, suppressed);
            }
        }

        public static void Restore(ExecutionContext executionContext)
        {
            if (executionContext == null) throw new InvalidOperationException("Cannot call Set on a null context");
            Go(executionContext, false);
        }

        public static AsyncFlowControl SuppressFlow()
        {
            if (IsFlowSuppressed()) return default;
            Switch(Now, true);
            return new AsyncFlowControl(Thread.CurrentThread);
        }

        public static void RestoreFlow()
        {
            if (!IsFlowSuppressed()) throw new InvalidOperationException("Cannot restore context flow when it is not suppressed.");
            Switch(Now, false);
        }

        public ExecutionContext CreateCopy() => this;
        public void Dispose() { }
        public void GetObjectData(System.Runtime.Serialization.SerializationInfo info, System.Runtime.Serialization.StreamingContext context) => throw new PlatformNotSupportedException();
    }

    public struct AsyncFlowControl : IEquatable<AsyncFlowControl>, IDisposable
    {
        Thread _thread;
        internal AsyncFlowControl(Thread thread) { _thread = thread; }

        public void Undo()
        {
            if (_thread == null) return;
            if (Thread.CurrentThread != _thread) throw new InvalidOperationException("AsyncFlowControl object must be used on the thread where it was created.");
            if (!ExecutionContext.IsFlowSuppressed()) throw new InvalidOperationException("AsyncFlowControl objects can be used to restore flow only on the Context that had its flow suppressed.");
            _thread = null;
            ExecutionContext.RestoreFlow();
        }

        public void Dispose() => Undo();
        public override bool Equals(object obj) => obj is AsyncFlowControl other && Equals(other);
        public bool Equals(AsyncFlowControl obj) => _thread == obj._thread;
        public override int GetHashCode() => _thread?.GetHashCode() ?? 0;
        public static bool operator ==(AsyncFlowControl a, AsyncFlowControl b) => a.Equals(b);
        public static bool operator !=(AsyncFlowControl a, AsyncFlowControl b) => !a.Equals(b);
    }
}

namespace System.Threading.Tasks
{
    /// <summary>What the runtime posts to a program's own TaskScheduler, as a task
    /// for it to keep and run when it likes. The runtime makes it.</summary>
    sealed class QueuedByScheduler : SynchronizationContext
    {
#pragma warning disable CS0649 // set by the runtime
        readonly object _scheduler;
        readonly Action<Task> _queue;
#pragma warning restore CS0649
        public override void Post(SendOrPostCallback d, object state)
        {
            var task = new Task(() => d(state));
            try { _queue(task); }
            catch (Exception e) { throw new TaskSchedulerException(e); }
        }
        public override SynchronizationContext CreateCopy() => this;
        public object Scheduler => _scheduler;
    }
}
