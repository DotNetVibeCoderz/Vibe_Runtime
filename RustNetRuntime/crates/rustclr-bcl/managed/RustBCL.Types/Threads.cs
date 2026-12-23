using System;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace System.Threading
{
    /// <summary>What `lock` uses of a field of this type: Monitor underneath.</summary>
    public sealed class Lock
    {
        public ref struct Scope
        {
            Lock held;
            internal Scope(Lock held) { this.held = held; }
            public void Dispose() { var l = held; if (l == null) return; held = null; l.Exit(); }
        }

        readonly object gate = new object();
        public void Enter() => Monitor.Enter(gate);
        public Scope EnterScope() { Monitor.Enter(gate); return new Scope(this); }
        public bool TryEnter() => Monitor.TryEnter(gate);
        public bool TryEnter(int millisecondsTimeout) => Monitor.TryEnter(gate, millisecondsTimeout);
        public bool TryEnter(TimeSpan timeout) => Monitor.TryEnter(gate, (int)timeout.TotalMilliseconds);
        public bool IsHeldByCurrentThread => Monitor.IsEntered(gate);

        public void Exit()
        {
            if (!Monitor.IsEntered(gate)) throw new SynchronizationLockException("The calling thread does not hold the lock.");
            Monitor.Exit(gate);
        }
    }

    public struct SpinLock
    {
        int owner;
        readonly bool anonymous;
        public SpinLock(bool enableThreadOwnerTracking) { owner = 0; anonymous = !enableThreadOwnerTracking; }

        int Me => anonymous ? -1 : Environment.CurrentManagedThreadId;
        public bool IsHeld => Volatile.Read(ref owner) != 0;
        public bool IsThreadOwnerTrackingEnabled => !anonymous;
        public bool IsHeldByCurrentThread => anonymous ? throw new InvalidOperationException("Thread tracking is disabled.") : Volatile.Read(ref owner) == Environment.CurrentManagedThreadId;

        public void Enter(ref bool lockTaken) => TryEnter(-1, ref lockTaken);
        public void TryEnter(ref bool lockTaken) => TryEnter(0, ref lockTaken);
        public void TryEnter(TimeSpan timeout, ref bool lockTaken) => TryEnter((int)timeout.TotalMilliseconds, ref lockTaken);

        public void TryEnter(int millisecondsTimeout, ref bool lockTaken)
        {
            if (lockTaken) { lockTaken = false; throw new ArgumentException("The tookLock argument must be set to false before calling this method."); }
            if (millisecondsTimeout < -1) throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
            int me = Me;
            if (!anonymous && Volatile.Read(ref owner) == me) throw new LockRecursionException("The calling thread already holds the lock.");
            long end = Environment.TickCount64 + millisecondsTimeout;
            for (int turn = 0; ; turn++)
            {
                if (Interlocked.CompareExchange(ref owner, me, 0) == 0) { lockTaken = true; return; }
                if (millisecondsTimeout >= 0 && Environment.TickCount64 >= end) return;
                if (turn < 10) Thread.Yield(); else Thread.Sleep(1);
            }
        }

        public void Exit() => Exit(true);

        public void Exit(bool useMemoryBarrier)
        {
            if (!anonymous && Volatile.Read(ref owner) != Environment.CurrentManagedThreadId) throw new SynchronizationLockException("The calling thread does not hold the lock.");
            Volatile.Write(ref owner, 0);
        }
    }

    public interface ITimer : IDisposable, IAsyncDisposable
    {
        bool Change(TimeSpan dueTime, TimeSpan period);
    }

    public interface IThreadPoolWorkItem
    {
        void Execute();
    }

    public class ThreadExceptionEventArgs : EventArgs
    {
        public ThreadExceptionEventArgs(Exception t) { Exception = t; }
        public Exception Exception { get; }
    }

    public class AbandonedMutexException : SystemException
    {
        public AbandonedMutexException() : base("The wait completed due to an abandoned mutex.") { }
        public AbandonedMutexException(string message) : base(message) { }
        public AbandonedMutexException(string message, Exception inner) : base(message, inner) { }
        public AbandonedMutexException(int location, WaitHandle handle) : this() { MutexIndex = location; Mutex = handle as Mutex; }
        public Mutex Mutex { get; }
        public int MutexIndex { get; } = -1;
    }

    public sealed class RegisteredWaitHandle : MarshalByRefObject
    {
        internal volatile bool Gone;
        public bool Unregister(WaitHandle waitObject)
        {
            if (Gone) return false;
            Gone = true;
            (waitObject as EventWaitHandle)?.Set();
            return true;
        }
    }
}

namespace System.Threading.Tasks
{
    public class TaskFactory<TResult>
    {
        readonly CancellationToken token;
        readonly TaskCreationOptions options;
        readonly TaskContinuationOptions further;
        readonly TaskScheduler scheduler;

        public TaskFactory() { }
        public TaskFactory(CancellationToken cancellationToken) { token = cancellationToken; }
        public TaskFactory(TaskScheduler scheduler) { this.scheduler = scheduler; }
        public TaskFactory(TaskCreationOptions creationOptions, TaskContinuationOptions continuationOptions) { options = creationOptions; further = continuationOptions; }
        public TaskFactory(CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskContinuationOptions continuationOptions, TaskScheduler scheduler)
        {
            token = cancellationToken;
            options = creationOptions;
            further = continuationOptions;
            this.scheduler = scheduler;
        }

        public CancellationToken CancellationToken => token;
        public TaskScheduler Scheduler => scheduler;
        public TaskCreationOptions CreationOptions => options;
        public TaskContinuationOptions ContinuationOptions => further;

        TaskScheduler Now => scheduler ?? TaskScheduler.Current;
        public Task<TResult> StartNew(Func<TResult> function) => Task.Factory.StartNew(function, token, options, Now);
        public Task<TResult> StartNew(Func<TResult> function, CancellationToken cancellationToken) => Task.Factory.StartNew(function, cancellationToken, options, Now);
        public Task<TResult> StartNew(Func<TResult> function, TaskCreationOptions creationOptions) => Task.Factory.StartNew(function, token, creationOptions, Now);
        public Task<TResult> StartNew(Func<TResult> function, CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskScheduler scheduler) => Task.Factory.StartNew(function, cancellationToken, creationOptions, scheduler);
        public Task<TResult> StartNew(Func<object, TResult> function, object state) => Task.Factory.StartNew(function, state, token, options, Now);
        public Task<TResult> StartNew(Func<object, TResult> function, object state, CancellationToken cancellationToken) => Task.Factory.StartNew(function, state, cancellationToken, options, Now);
        public Task<TResult> StartNew(Func<object, TResult> function, object state, TaskCreationOptions creationOptions) => Task.Factory.StartNew(function, state, token, creationOptions, Now);
        public Task<TResult> StartNew(Func<object, TResult> function, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions, TaskScheduler scheduler) => Task.Factory.StartNew(function, state, cancellationToken, creationOptions, scheduler);

        public Task<TResult> FromAsync(IAsyncResult asyncResult, Func<IAsyncResult, TResult> endMethod) => Task.Factory.FromAsync(asyncResult, endMethod);
        public Task<TResult> FromAsync(Func<AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, object state) => Task.Factory.FromAsync(beginMethod, endMethod, state);
        public Task<TResult> FromAsync<T1>(Func<T1, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, T1 arg1, object state) => Task.Factory.FromAsync(beginMethod, endMethod, arg1, state);
        public Task<TResult> FromAsync<T1, T2>(Func<T1, T2, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, T1 arg1, T2 arg2, object state) => Task.Factory.FromAsync(beginMethod, endMethod, arg1, arg2, state);
        public Task<TResult> FromAsync<T1, T2, T3>(Func<T1, T2, T3, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, T1 arg1, T2 arg2, T3 arg3, object state) => Task.Factory.FromAsync(beginMethod, endMethod, arg1, arg2, arg3, state);

        public Task<TResult> ContinueWhenAll(Task[] tasks, Func<Task[], TResult> continuationFunction) => Task.Factory.ContinueWhenAll(tasks, continuationFunction);
        public Task<TResult> ContinueWhenAll(Task[] tasks, Func<Task[], TResult> continuationFunction, CancellationToken cancellationToken) => Task.Factory.ContinueWhenAll(tasks, continuationFunction);
        public Task<TResult> ContinueWhenAll<T>(Task<T>[] tasks, Func<Task<T>[], TResult> continuationFunction) => Task.Factory.ContinueWhenAll(tasks, continuationFunction);
        public Task<TResult> ContinueWhenAll<T>(Task<T>[] tasks, Func<Task<T>[], TResult> continuationFunction, CancellationToken cancellationToken) => Task.Factory.ContinueWhenAll(tasks, continuationFunction);
        public Task<TResult> ContinueWhenAny(Task[] tasks, Func<Task, TResult> continuationFunction) => Task.Factory.ContinueWhenAny(tasks, continuationFunction);
        public Task<TResult> ContinueWhenAny<T>(Task<T>[] tasks, Func<Task<T>, TResult> continuationFunction) => Task.Factory.ContinueWhenAny(tasks, continuationFunction);
    }

    /// <summary>The old Begin/End pair over a task.</summary>
    public static class TaskToAsyncResult
    {
        sealed class Result : IAsyncResult
        {
            internal readonly Task Task;
            readonly AsyncCallback callback;

            internal Result(Task task, object state, AsyncCallback callback)
            {
                Task = task;
                AsyncState = state;
                if (task.IsCompleted) { CompletedSynchronously = true; callback?.Invoke(this); return; }
                this.callback = callback;
                if (callback != null) task.ConfigureAwait(false).GetAwaiter().OnCompleted(() => this.callback(this));
            }

            public object AsyncState { get; }
            public bool CompletedSynchronously { get; }
            public bool IsCompleted => Task.IsCompleted;
            public WaitHandle AsyncWaitHandle => ((IAsyncResult)Task).AsyncWaitHandle;
        }

        public static IAsyncResult Begin(Task task, AsyncCallback callback, object state)
        {
            ArgumentNullException.ThrowIfNull(task);
            return new Result(task, state, callback);
        }

        public static void End(IAsyncResult asyncResult) => Unwrap(asyncResult).GetAwaiter().GetResult();
        public static TResult End<TResult>(IAsyncResult asyncResult) => Unwrap<TResult>(asyncResult).GetAwaiter().GetResult();

        public static Task Unwrap(IAsyncResult asyncResult)
        {
            ArgumentNullException.ThrowIfNull(asyncResult);
            return (asyncResult as Result)?.Task ?? throw new ArgumentException("The asyncResult object was not created by the corresponding Begin method.", nameof(asyncResult));
        }

        public static Task<TResult> Unwrap<TResult>(IAsyncResult asyncResult)
        {
            ArgumentNullException.ThrowIfNull(asyncResult);
            return (asyncResult as Result)?.Task as Task<TResult> ?? throw new ArgumentException("The asyncResult object was not created by the corresponding Begin method.", nameof(asyncResult));
        }
    }

    public static class TaskAsyncEnumerableExtensions
    {
        public static ConfiguredAsyncDisposable ConfigureAwait(this IAsyncDisposable source, bool continueOnCapturedContext) => new ConfiguredAsyncDisposable(source, continueOnCapturedContext);
        public static ConfiguredCancelableAsyncEnumerable<T> ConfigureAwait<T>(this IAsyncEnumerable<T> source, bool continueOnCapturedContext) => new ConfiguredCancelableAsyncEnumerable<T>(source, continueOnCapturedContext, default);
        public static ConfiguredCancelableAsyncEnumerable<T> WithCancellation<T>(this IAsyncEnumerable<T> source, CancellationToken cancellationToken) => new ConfiguredCancelableAsyncEnumerable<T>(source, true, cancellationToken);

        public static IEnumerable<T> ToBlockingEnumerable<T>(this IAsyncEnumerable<T> source, CancellationToken cancellationToken = default)
        {
            var e = source.GetAsyncEnumerator(cancellationToken);
            try
            {
                while (e.MoveNextAsync().AsTask().GetAwaiter().GetResult()) yield return e.Current;
            }
            finally { e.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        }
    }
}

namespace System.Runtime.CompilerServices
{
    public readonly struct ConfiguredAsyncDisposable
    {
        readonly IAsyncDisposable source;
        readonly bool back;
        internal ConfiguredAsyncDisposable(IAsyncDisposable source, bool back) { this.source = source; this.back = back; }
        public ConfiguredValueTaskAwaitable DisposeAsync() => source.DisposeAsync().ConfigureAwait(back);
    }

    public readonly struct ConfiguredCancelableAsyncEnumerable<T>
    {
        readonly IAsyncEnumerable<T> source;
        readonly CancellationToken token;
        readonly bool back;

        internal ConfiguredCancelableAsyncEnumerable(IAsyncEnumerable<T> source, bool back, CancellationToken token) { this.source = source; this.back = back; this.token = token; }
        public ConfiguredCancelableAsyncEnumerable<T> ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredCancelableAsyncEnumerable<T>(source, continueOnCapturedContext, token);
        public ConfiguredCancelableAsyncEnumerable<T> WithCancellation(CancellationToken cancellationToken) => new ConfiguredCancelableAsyncEnumerable<T>(source, back, cancellationToken);
        public Enumerator GetAsyncEnumerator() => new Enumerator(source.GetAsyncEnumerator(token), back);

        public readonly struct Enumerator
        {
            readonly IAsyncEnumerator<T> from;
            readonly bool back;
            internal Enumerator(IAsyncEnumerator<T> from, bool back) { this.from = from; this.back = back; }
            public ConfiguredValueTaskAwaitable<bool> MoveNextAsync() => from.MoveNextAsync().ConfigureAwait(back);
            public T Current => from.Current;
            public ConfiguredValueTaskAwaitable DisposeAsync() => from.DisposeAsync().ConfigureAwait(back);
        }
    }
}

namespace System
{
    /// <summary>The time and its timers, for a test to put another in its place.</summary>
    public abstract class TimeProvider
    {
        sealed class Clock : TimeProvider { }

        sealed class Ringer : ITimer
        {
            readonly Timer timer;
            internal Ringer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period) { timer = new Timer(callback, state, dueTime, period); }
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);
            public void Dispose() => timer.Dispose();
            public Threading.Tasks.ValueTask DisposeAsync() { timer.Dispose(); return default; }
        }

        public static TimeProvider System { get; } = new Clock();
        protected TimeProvider() { }
        public virtual DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow;
        public virtual TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
        public virtual long TimestampFrequency => Diagnostics.Stopwatch.Frequency;
        public virtual long GetTimestamp() => Diagnostics.Stopwatch.GetTimestamp();
        public TimeSpan GetElapsedTime(long startingTimestamp) => GetElapsedTime(startingTimestamp, GetTimestamp());

        public DateTimeOffset GetLocalNow()
        {
            var now = GetUtcNow();
            return now.ToOffset(LocalTimeZone.GetUtcOffset(now.UtcDateTime));
        }

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
        {
            long f = TimestampFrequency;
            if (f <= 0) throw new InvalidOperationException("The TimestampFrequency must be a positive value.");
            return new TimeSpan((long)((endingTimestamp - startingTimestamp) * ((double)TimeSpan.TicksPerSecond / f)));
        }

        public virtual ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            return new Ringer(callback, state, dueTime, period);
        }
    }
}

namespace RustBCL.Further
{
    static class System_Threading_Tasks_Task_1
    {
        public static TaskFactory<TResult> get_Factory<TResult>() => new TaskFactory<TResult>();
    }

    static class System_Threading_Tasks_Task
    {
        static Task[] Checked(ReadOnlySpan<Task> tasks)
        {
            var all = tasks.ToArray();
            foreach (var t in all) if (t == null) throw new ArgumentException("The tasks array included at least one null element.", nameof(tasks));
            return all;
        }

        static bool All(Task[] tasks, int ms, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(tasks);
            if (ms < -1) throw new ArgumentOutOfRangeException("millisecondsTimeout");
            tasks = Checked(tasks);
            token.ThrowIfCancellationRequested();
            long end = ms < 0 ? long.MaxValue : Environment.TickCount64 + ms;
            foreach (var t in tasks)
            {
                if (t.IsCompleted) continue;
                try { if (!t.Wait(ms < 0 ? -1 : (int)Math.Max(0, end - Environment.TickCount64), token)) return false; }
                catch (OperationCanceledException) when (token.IsCancellationRequested && !t.IsCompleted) { throw; }
                catch (Exception) when (t.IsCompleted) { }
            }
            var errors = new List<Exception>();
            foreach (var t in tasks)
            {
                if (t.IsFaulted) errors.AddRange(t.Exception.InnerExceptions);
                else if (t.IsCanceled) errors.Add(new TaskCanceledException(t));
            }
            return errors.Count == 0 ? true : throw new AggregateException(errors);
        }

        static int Any(Task[] tasks, int ms, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(tasks);
            if (ms < -1) throw new ArgumentOutOfRangeException("millisecondsTimeout");
            tasks = Checked(tasks);
            token.ThrowIfCancellationRequested();
            if (tasks.Length == 0) return -1;
            for (int i = 0; i < tasks.Length; i++) if (tasks[i].IsCompleted) return i;
            var first = Task.WhenAny(tasks);
            return first.Wait(ms, token) ? Array.IndexOf(tasks, first.Result) : -1;
        }

        static int Ms(TimeSpan t) => t.TotalMilliseconds is >= -1 and <= int.MaxValue ? (int)t.TotalMilliseconds : throw new ArgumentOutOfRangeException("timeout");

        public static void WaitAll(Task[] tasks) => All(tasks, -1, default);
        public static void WaitAll(ReadOnlySpan<Task> tasks) => All(tasks.ToArray(), -1, default);
        public static void WaitAll(IEnumerable<Task> tasks, CancellationToken cancellationToken) => All(tasks == null ? null : new List<Task>(tasks).ToArray(), -1, cancellationToken);
        public static void WaitAll(Task[] tasks, CancellationToken cancellationToken) => All(tasks, -1, cancellationToken);
        public static bool WaitAll(Task[] tasks, TimeSpan timeout) => All(tasks, Ms(timeout), default);
        public static bool WaitAll(Task[] tasks, int millisecondsTimeout) => All(tasks, millisecondsTimeout, default);
        public static bool WaitAll(Task[] tasks, int millisecondsTimeout, CancellationToken cancellationToken) => All(tasks, millisecondsTimeout, cancellationToken);
        public static int WaitAny(Task[] tasks) => Any(tasks, -1, default);
        public static int WaitAny(Task[] tasks, CancellationToken cancellationToken) => Any(tasks, -1, cancellationToken);
        public static int WaitAny(Task[] tasks, TimeSpan timeout) => Any(tasks, Ms(timeout), default);
        public static int WaitAny(Task[] tasks, int millisecondsTimeout) => Any(tasks, millisecondsTimeout, default);
        public static int WaitAny(Task[] tasks, int millisecondsTimeout, CancellationToken cancellationToken) => Any(tasks, millisecondsTimeout, cancellationToken);
    }

    static class System_Threading_ThreadPool
    {
        static RegisteredWaitHandle Wait(WaitHandle waitObject, WaitOrTimerCallback callBack, object state, long timeout, bool once)
        {
            ArgumentNullException.ThrowIfNull(waitObject);
            ArgumentNullException.ThrowIfNull(callBack);
            var r = new RegisteredWaitHandle();
            var t = new Thread(() =>
            {
                long end = Environment.TickCount64 + timeout;
                while (!r.Gone)
                {
                    long left = timeout < 0 ? 50 : Math.Min(50, end - Environment.TickCount64);
                    bool set = waitObject.WaitOne((int)Math.Max(0, left));
                    if (r.Gone || !set && (timeout < 0 || Environment.TickCount64 < end)) continue;
                    callBack(state, !set);
                    if (once) { r.Gone = true; return; }
                    end = Environment.TickCount64 + timeout;
                }
            });
            t.IsBackground = true;
            t.Start();
            return r;
        }

        public static RegisteredWaitHandle RegisterWaitForSingleObject(WaitHandle waitObject, WaitOrTimerCallback callBack, object state, int millisecondsTimeOutInterval, bool executeOnlyOnce) => Wait(waitObject, callBack, state, millisecondsTimeOutInterval, executeOnlyOnce);
        public static RegisteredWaitHandle RegisterWaitForSingleObject(WaitHandle waitObject, WaitOrTimerCallback callBack, object state, uint millisecondsTimeOutInterval, bool executeOnlyOnce) => Wait(waitObject, callBack, state, millisecondsTimeOutInterval == uint.MaxValue ? -1 : millisecondsTimeOutInterval, executeOnlyOnce);
        public static RegisteredWaitHandle RegisterWaitForSingleObject(WaitHandle waitObject, WaitOrTimerCallback callBack, object state, long millisecondsTimeOutInterval, bool executeOnlyOnce) => Wait(waitObject, callBack, state, millisecondsTimeOutInterval, executeOnlyOnce);
        public static RegisteredWaitHandle RegisterWaitForSingleObject(WaitHandle waitObject, WaitOrTimerCallback callBack, object state, TimeSpan timeout, bool executeOnlyOnce) => Wait(waitObject, callBack, state, (long)timeout.TotalMilliseconds, executeOnlyOnce);
        public static bool UnsafeQueueUserWorkItem(IThreadPoolWorkItem callBack, bool preferLocal) => ThreadPool.QueueUserWorkItem(s => ((IThreadPoolWorkItem)s).Execute(), callBack);
    }
}
