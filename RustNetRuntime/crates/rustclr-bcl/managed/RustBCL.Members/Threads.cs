using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace RustBCL.Members;

static class System_Threading_Thread
{
    static readonly ConditionalWeakTable<Thread, StrongBox<ThreadPriority>> s_priority = new();
    public static ThreadPriority get_Priority(Thread thread) => s_priority.TryGetValue(thread, out var said) ? said.Value : ThreadPriority.Normal;
    public static void set_Priority(Thread thread, ThreadPriority value) => s_priority.GetValue(thread, _ => new StrongBox<ThreadPriority>()).Value = value;
    public static ThreadState get_ThreadState(Thread thread) => (thread.IsAlive ? ThreadState.Running : ThreadState.Stopped) | (thread.IsBackground ? ThreadState.Background : 0);
    public static System.Globalization.CultureInfo get_CurrentCulture(Thread thread) => System.Globalization.CultureInfo.CurrentCulture;
    public static System.Globalization.CultureInfo get_CurrentUICulture(Thread thread) => System.Globalization.CultureInfo.CurrentUICulture;
    public static void set_CurrentCulture(Thread thread, System.Globalization.CultureInfo value) => System.Globalization.CultureInfo.CurrentCulture = value;
    public static void set_CurrentUICulture(Thread thread, System.Globalization.CultureInfo value) => System.Globalization.CultureInfo.CurrentUICulture = value;
    public static int GetHashCode(Thread thread) => thread.ManagedThreadId;
    public static bool Join(Thread thread, TimeSpan timeout) => thread.Join((int)timeout.TotalMilliseconds);
    public static void UnsafeStart(Thread thread)
    {
        if (ExecutionContext.IsFlowSuppressed()) thread.Start();
        else using (ExecutionContext.SuppressFlow()) thread.Start();
    }

    public static void UnsafeStart(Thread thread, object parameter)
    {
        if (ExecutionContext.IsFlowSuppressed()) thread.Start(parameter);
        else using (ExecutionContext.SuppressFlow()) thread.Start(parameter);
    }
    public static void SpinWait(int iterations) { for (int i = 0; i < iterations; i++) MemoryBarrier(); }
    public static void MemoryBarrier() => Interlocked.MemoryBarrier();
    public static int GetCurrentProcessorId() => 0;
    public static int GetDomainID() => 1;
    public static AppDomain GetDomain() => AppDomain.CurrentDomain;
    public static void BeginCriticalRegion() { }
    public static void EndCriticalRegion() { }
    public static void BeginThreadAffinity() { }
    public static void EndThreadAffinity() { }
    public static void DisableComObjectEagerCleanup(Thread thread) { }
    public static void Abort(Thread thread) => throw new PlatformNotSupportedException("Thread abort is not supported on this platform.");
    public static void Abort(Thread thread, object stateInfo) => Abort(thread);
    public static void ResetAbort() => throw new PlatformNotSupportedException("Thread abort is not supported on this platform.");
    public static void Suspend(Thread thread) => throw new PlatformNotSupportedException("Thread suspend is not supported on this platform.");
    public static void Resume(Thread thread) => throw new PlatformNotSupportedException("Thread suspend is not supported on this platform.");

    public static byte VolatileRead(ref byte address) => Volatile.Read(ref address);
    public static short VolatileRead(ref short address) => Volatile.Read(ref address);
    public static int VolatileRead(ref int address) => Volatile.Read(ref address);
    public static long VolatileRead(ref long address) => Volatile.Read(ref address);
    public static double VolatileRead(ref double address) => Volatile.Read(ref address);
    public static float VolatileRead(ref float address) => Volatile.Read(ref address);
    public static uint VolatileRead(ref uint address) => Volatile.Read(ref address);
    public static ulong VolatileRead(ref ulong address) => Volatile.Read(ref address);
    public static object VolatileRead(ref object address) => Volatile.Read(ref address);
    public static void VolatileWrite(ref byte address, byte value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref short address, short value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref int address, int value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref long address, long value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref double address, double value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref float address, float value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref uint address, uint value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref ulong address, ulong value) => Volatile.Write(ref address, value);
    public static void VolatileWrite(ref object address, object value) => Volatile.Write(ref address, value);
}

static class System_Threading_ThreadPool
{
    static int s_least = Environment.ProcessorCount, s_most = 32767, s_leastIO = 1, s_mostIO = 1000;
    public static long get_PendingWorkItemCount() => 0;
    public static long get_CompletedWorkItemCount() => 0;
    public static void GetMaxThreads(out int workerThreads, out int completionPortThreads) => (workerThreads, completionPortThreads) = (s_most, s_mostIO);
    public static void GetMinThreads(out int workerThreads, out int completionPortThreads) => (workerThreads, completionPortThreads) = (s_least, s_leastIO);
    public static void GetAvailableThreads(out int workerThreads, out int completionPortThreads) => (workerThreads, completionPortThreads) = (s_most, s_mostIO);

    public static bool SetMaxThreads(int workerThreads, int completionPortThreads)
    {
        if (workerThreads < s_least || completionPortThreads < s_leastIO || workerThreads < Environment.ProcessorCount) return false;
        (s_most, s_mostIO) = (workerThreads, completionPortThreads);
        return true;
    }

    public static bool SetMinThreads(int workerThreads, int completionPortThreads)
    {
        if (workerThreads < 0 || completionPortThreads < 0 || workerThreads > s_most || completionPortThreads > s_mostIO) return false;
        (s_least, s_leastIO) = (workerThreads, completionPortThreads);
        return true;
    }

    public static bool UnsafeQueueUserWorkItem(WaitCallback callBack, object state)
    {
        Wrong.Null(callBack, "callBack");
        return ThreadPool.UnsafeQueueUserWorkItem(s => callBack(s), state, false);
    }

    public static bool UnsafeQueueUserWorkItem(IThreadPoolWorkItem callBack, bool preferLocal)
    {
        Wrong.Null(callBack, "callBack");
        return ThreadPool.UnsafeQueueUserWorkItem(static c => c.Execute(), callBack, preferLocal);
    }
}

static class System_Threading_Monitor
{
    public static long get_LockContentionCount() => 0;
    public static bool TryEnter(object obj, TimeSpan timeout) => Monitor.TryEnter(obj, (int)timeout.TotalMilliseconds);
    public static bool Wait(object obj, int millisecondsTimeout, bool exitContext) => Monitor.Wait(obj, millisecondsTimeout);
    public static bool Wait(object obj, TimeSpan timeout, bool exitContext) => Monitor.Wait(obj, (int)timeout.TotalMilliseconds);
}

static class System_Threading_Interlocked
{
    public static void MemoryBarrierProcessWide() => Interlocked.MemoryBarrier();
}

static class System_Threading_CancellationToken
{
    static readonly ConditionalWeakTable<object, ManualResetEvent> s_handles = new();
    public static int GetHashCode(CancellationToken token) => token.CanBeCanceled ? 1 : 0;

    public static WaitHandle get_WaitHandle(CancellationToken token)
    {
        var handle = new ManualResetEvent(token.IsCancellationRequested);
        if (token.CanBeCanceled && !token.IsCancellationRequested) token.Register(() => handle.Set());
        return handle;
    }
}

static class System_Threading_CancellationTokenSource
{
    public static Task CancelAsync(CancellationTokenSource source)
    {
        source.Cancel();
        return Task.CompletedTask;
    }
}

static class System_Threading_CancellationTokenRegistration
{
    public static ValueTask DisposeAsync(CancellationTokenRegistration registration)
    {
        registration.Dispose();
        return default;
    }
}

/// <summary>A task made with `new`: it waits for Start.</summary>
sealed class Cold
{
    static readonly ConditionalWeakTable<Task, Cold> s_tasks = new();
    static int s_ids;
    static readonly ConditionalWeakTable<Task, StrongBox<int>> s_numbers = new();
    Action<object> _run;
    public object State;
    public TaskCreationOptions Options;

    /// <summary>What a task that runs already was given beside its work.</summary>
    sealed record Given(object State, TaskCreationOptions Options);
    static readonly ConditionalWeakTable<Task, Given> s_given = new();
    public static void Give(Task task, object state, TaskCreationOptions options) => s_given.AddOrUpdate(task, new Given(state, options));
    public static object StateOf(Task task) => Of(task) is Cold cold ? cold.State : s_given.TryGetValue(task, out Given given) ? given.State : null;
    public static TaskCreationOptions OptionsOf(Task task) => Of(task) is Cold cold ? cold.Options : s_given.TryGetValue(task, out Given given) ? given.Options : TaskCreationOptions.None;

    public static int Number(Task task) => s_numbers.GetValue(task, _ => new StrongBox<int>(Interlocked.Increment(ref s_ids))).Value;
    public static Cold Of(Task task) => s_tasks.TryGetValue(task, out Cold cold) ? cold : null;

    public static void Make<T>(Task task, Func<object, T> body, object state, CancellationToken token, TaskCreationOptions options)
    {
        var source = Known.Source<T>(task);
        s_tasks.Add(task, new Cold
        {
            State = state,
            Options = options,
            _run = s =>
            {
                Known.SetStatus(task, 3);
                if (token.IsCancellationRequested) { source.TrySetCanceled(token); return; }
                Task outer = Known.Enter(task, (int)options, out int before);
                T result;
                try { result = body(s); }
                catch (OperationCanceledException e) when (token.IsCancellationRequested && e.CancellationToken == token) { source.TrySetCanceled(token); return; }
                catch (Exception e) { Known.Finish(task, 2, e); return; }
                finally { Known.Enter(outer, before, out _); }
                Known.Finish(task, 1, result);
            },
        });
        if ((options & TaskCreationOptions.AttachedToParent) != 0) Known.Attach(task);
        if (token.IsCancellationRequested) source.TrySetCanceled(token);
        else Known.SetStatus(task, 0);
    }

    public static void Start(Task task, bool here, TaskScheduler scheduler = null)
    {
        string name = here ? "RunSynchronously" : "Start";
        if (task.IsCompleted) throw new InvalidOperationException(name + " may not be called on a task that has completed.");
        Cold cold = Of(task);
        if (cold == null) throw new InvalidOperationException(name + " may not be called on a promise-style task.");
        Action<object> run = Interlocked.Exchange(ref cold._run, null);
        if (run == null) throw new InvalidOperationException(name + " may not be called on a task that was already started.");
        Known.SetStatus(task, 2);
        if (here) run(cold.State);
        else if (scheduler != null && scheduler != TaskScheduler.Default) Task.Factory.StartNew(() => run(cold.State), CancellationToken.None, TaskCreationOptions.None, scheduler);
        else Task.Run(() => run(cold.State));
    }
}

static class System_Threading_Tasks_Task
{
    static void Make(Task task, Action body, CancellationToken token, TaskCreationOptions options)
    {
        Wrong.Null(body, "action");
        Cold.Make<object>(task, _ => { body(); return null; }, null, token, options);
    }

    static void Make(Task task, Action<object> body, object state, CancellationToken token, TaskCreationOptions options)
    {
        Wrong.Null(body, "action");
        Cold.Make<object>(task, s => { body(s); return null; }, state, token, options);
    }

    public static void New(Task task, Action action) => Make(task, action, default, default);
    public static void New(Task task, Action action, CancellationToken cancellationToken) => Make(task, action, cancellationToken, default);
    public static void New(Task task, Action action, TaskCreationOptions creationOptions) => Make(task, action, default, creationOptions);
    public static void New(Task task, Action action, CancellationToken cancellationToken, TaskCreationOptions creationOptions) => Make(task, action, cancellationToken, creationOptions);
    public static void New(Task task, Action<object> action, object state) => Make(task, action, state, default, default);
    public static void New(Task task, Action<object> action, object state, CancellationToken cancellationToken) => Make(task, action, state, cancellationToken, default);
    public static void New(Task task, Action<object> action, object state, TaskCreationOptions creationOptions) => Make(task, action, state, default, creationOptions);
    public static void New(Task task, Action<object> action, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions) => Make(task, action, state, cancellationToken, creationOptions);

    public static int get_Id(Task task) => Cold.Number(task);
    public static int? get_CurrentId() => Known.Running() is Task running ? Cold.Number(running) : null;
    public static object get_AsyncState(Task task) => Cold.StateOf(task);
    public static TaskCreationOptions get_CreationOptions(Task task) => Cold.OptionsOf(task);
    /// <summary>Called by the runtime for a started task that has either.</summary>
    static void Started(Task task, object state, int options) => Cold.Give(task, state, (TaskCreationOptions)options);
    public static bool get_CompletedSynchronously(Task task) => false;
    public static WaitHandle get_AsyncWaitHandle(Task task)
    {
        var done = new ManualResetEvent(task.IsCompleted);
        if (!task.IsCompleted) task.ContinueWith(_ => done.Set(), TaskContinuationOptions.ExecuteSynchronously);
        return done;
    }
    public static void Dispose(Task task)
    {
        if (!task.IsCompleted) throw new InvalidOperationException("A task may only be disposed if it is in a completion state (RanToCompletion, Faulted or Canceled).");
    }
    public static void Start(Task task) => Cold.Start(task, false, TaskScheduler.Current);
    public static void Start(Task task, TaskScheduler scheduler) => Cold.Start(task, false, scheduler ?? throw new ArgumentNullException("scheduler"));
    public static void RunSynchronously(Task task) => Cold.Start(task, true);
    public static void RunSynchronously(Task task, TaskScheduler scheduler) => Cold.Start(task, true);

    public static bool Wait(Task task, TimeSpan timeout, CancellationToken cancellationToken) => Wait(task, (int)timeout.TotalMilliseconds, cancellationToken);
    public static void Wait(Task task, CancellationToken cancellationToken) => Wait(task, -1, cancellationToken);

    public static bool Wait(Task task, int millisecondsTimeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!cancellationToken.CanBeCanceled) return millisecondsTimeout < 0 ? Wait(task) : task.Wait(millisecondsTimeout);
        Task first = Task.WhenAny(task, Task.Delay(millisecondsTimeout, cancellationToken));
        first.Wait();
        if (task.IsCompleted) return Wait(task);
        cancellationToken.ThrowIfCancellationRequested();
        return false;
    }

    static bool Wait(Task task)
    {
        task.Wait();
        return true;
    }

    public static Task WaitAsync(Task task, CancellationToken cancellationToken) => WaitAsync(task, Timeout.InfiniteTimeSpan, cancellationToken);
    public static Task WaitAsync(Task task, TimeSpan timeout) => WaitAsync(task, timeout, CancellationToken.None);
    public static Task WaitAsync(Task task, TimeSpan timeout, CancellationToken cancellationToken) => task.IsCompleted ? task
        : cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Until(task, timeout, cancellationToken);

    internal static async Task Until(Task task, TimeSpan timeout, CancellationToken token)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task first = await Task.WhenAny(task, Task.Delay(timeout, over.Token)).ConfigureAwait(false);
        if (first != task)
        {
            await first.ConfigureAwait(false);
            throw new TimeoutException("The operation has timed out.");
        }
        over.Cancel();
        await task.ConfigureAwait(false);
    }


    public static bool WaitAll(Task[] tasks, int millisecondsTimeout, CancellationToken cancellationToken)
    {
        Wrong.Null(tasks, "tasks");
        Task all = Task.WhenAll(tasks);
        if (cancellationToken.CanBeCanceled || millisecondsTimeout >= 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task.WhenAny(all, Task.Delay(millisecondsTimeout, cancellationToken)).Wait();
            if (!all.IsCompleted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return false;
            }
        }
        Task.WaitAll(tasks);
        return true;
    }

    public static int WaitAny(Task[] tasks, TimeSpan timeout) => WaitAny(tasks, (int)timeout.TotalMilliseconds, default);
    public static int WaitAny(Task[] tasks, CancellationToken cancellationToken) => WaitAny(tasks, -1, cancellationToken);
    public static int WaitAny(Task[] tasks, int millisecondsTimeout) => WaitAny(tasks, millisecondsTimeout, default);

    public static int WaitAny(Task[] tasks, int millisecondsTimeout, CancellationToken cancellationToken)
    {
        Wrong.Null(tasks, "tasks");
        cancellationToken.ThrowIfCancellationRequested();
        if (tasks.Length == 0) return -1;
        Task first = Task.WhenAny(tasks);
        if (cancellationToken.CanBeCanceled || millisecondsTimeout >= 0) Task.WhenAny(first, Task.Delay(millisecondsTimeout, cancellationToken)).Wait();
        else first.Wait();
        for (int i = 0; i < tasks.Length; i++) if (tasks[i].IsCompleted) return i;
        cancellationToken.ThrowIfCancellationRequested();
        return -1;
    }

    public static IAsyncEnumerable<Task> WhenEach(params Task[] tasks) => Each(new List<Task>(tasks ?? throw new ArgumentNullException("tasks")));
    public static IAsyncEnumerable<Task> WhenEach(IEnumerable<Task> tasks) => Each(new List<Task>(tasks ?? throw new ArgumentNullException("tasks")));
    public static IAsyncEnumerable<Task<TResult>> WhenEach<TResult>(params Task<TResult>[] tasks) => Each(new List<Task<TResult>>(tasks ?? throw new ArgumentNullException("tasks")));
    public static IAsyncEnumerable<Task<TResult>> WhenEach<TResult>(IEnumerable<Task<TResult>> tasks) => Each(new List<Task<TResult>>(tasks ?? throw new ArgumentNullException("tasks")));

    static async IAsyncEnumerable<T> Each<T>(List<T> left) where T : Task
    {
        while (left.Count > 0)
        {
            var next = (T)await Task.WhenAny(left.ToArray()).ConfigureAwait(false);
            left.Remove(next);
            yield return next;
        }
    }
}

static class System_Threading_Tasks_Task_1
{
    static void Make<TResult>(Task<TResult> task, Func<TResult> body, CancellationToken token, TaskCreationOptions options)
    {
        Wrong.Null(body, "function");
        Cold.Make(task, _ => body(), null, token, options);
    }

    static void Make<TResult>(Task<TResult> task, Func<object, TResult> body, object state, CancellationToken token, TaskCreationOptions options)
    {
        Wrong.Null(body, "function");
        Cold.Make(task, body, state, token, options);
    }

    public static void New<TResult>(Task<TResult> task, Func<TResult> function) => Make(task, function, default, default);
    public static void New<TResult>(Task<TResult> task, Func<TResult> function, CancellationToken cancellationToken) => Make(task, function, cancellationToken, default);
    public static void New<TResult>(Task<TResult> task, Func<TResult> function, TaskCreationOptions creationOptions) => Make(task, function, default, creationOptions);
    public static void New<TResult>(Task<TResult> task, Func<TResult> function, CancellationToken cancellationToken, TaskCreationOptions creationOptions) => Make(task, function, cancellationToken, creationOptions);
    public static void New<TResult>(Task<TResult> task, Func<object, TResult> function, object state) => Make(task, function, state, default, default);
    public static void New<TResult>(Task<TResult> task, Func<object, TResult> function, object state, CancellationToken cancellationToken) => Make(task, function, state, cancellationToken, default);
    public static void New<TResult>(Task<TResult> task, Func<object, TResult> function, object state, TaskCreationOptions creationOptions) => Make(task, function, state, default, creationOptions);
    public static void New<TResult>(Task<TResult> task, Func<object, TResult> function, object state, CancellationToken cancellationToken, TaskCreationOptions creationOptions) => Make(task, function, state, cancellationToken, creationOptions);

    public static TaskFactory<TResult> get_Factory<TResult>() => new TaskFactory<TResult>();
    public static Task<TResult> WaitAsync<TResult>(Task<TResult> task, CancellationToken cancellationToken) => WaitAsync(task, Timeout.InfiniteTimeSpan, cancellationToken);
    public static Task<TResult> WaitAsync<TResult>(Task<TResult> task, TimeSpan timeout) => WaitAsync(task, timeout, CancellationToken.None);
    public static Task<TResult> WaitAsync<TResult>(Task<TResult> task, TimeSpan timeout, CancellationToken cancellationToken) => task.IsCompleted ? task
        : cancellationToken.IsCancellationRequested ? Task.FromCanceled<TResult>(cancellationToken) : Until(task, timeout, cancellationToken);

    static async Task<TResult> Until<TResult>(Task<TResult> task, TimeSpan timeout, CancellationToken token)
    {
        await System_Threading_Tasks_Task.Until(task, timeout, token).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }

}

static class System_Threading_Tasks_TaskCanceledException
{
    public static Task get_Task(TaskCanceledException e) => null;
}

static class System_Threading_Tasks_TaskCompletionSource
{
    public static bool TrySetFromTask(TaskCompletionSource source, Task completedTask) => !System_Threading_Tasks_TaskCompletionSource_1.Finished(completedTask) ? false
        : completedTask.IsCanceled ? source.TrySetCanceled() : completedTask.IsFaulted ? source.TrySetException(completedTask.Exception.InnerExceptions) : source.TrySetResult();
    public static void SetFromTask(TaskCompletionSource source, Task completedTask)
    {
        if (!TrySetFromTask(source, completedTask)) throw new InvalidOperationException("An attempt was made to transition a task to a final state when it had already completed.");
    }
}

static class System_Threading_Tasks_TaskCompletionSource_1
{
    internal static bool Finished(Task task)
    {
        Wrong.Null(task, "completedTask");
        return task.IsCompleted ? true : throw new ArgumentException("The task must be completed.", "completedTask");
    }

    public static bool TrySetFromTask<TResult>(TaskCompletionSource<TResult> source, Task<TResult> completedTask) => !Finished(completedTask) ? false
        : completedTask.IsCanceled ? source.TrySetCanceled() : completedTask.IsFaulted ? source.TrySetException(completedTask.Exception.InnerExceptions) : source.TrySetResult(completedTask.Result);
    public static void SetFromTask<TResult>(TaskCompletionSource<TResult> source, Task<TResult> completedTask)
    {
        if (!TrySetFromTask(source, completedTask)) throw new InvalidOperationException("An attempt was made to transition a task to a final state when it had already completed.");
    }
}

static class System_Threading_Tasks_ValueTask
{
    public static ValueTask FromCanceled(CancellationToken cancellationToken) => new ValueTask(Task.FromCanceled(cancellationToken));
    public static ValueTask<TResult> FromCanceled<TResult>(CancellationToken cancellationToken) => new ValueTask<TResult>(Task.FromCanceled<TResult>(cancellationToken));
    public static ValueTask FromException(Exception exception) => new ValueTask(Task.FromException(exception));
    public static ValueTask<TResult> FromException<TResult>(Exception exception) => new ValueTask<TResult>(Task.FromException<TResult>(exception));
}

static class System_Threading_Tasks_TaskFactory
{
    internal static Task<T> From<T>(Func<AsyncCallback, IAsyncResult> begin, Func<IAsyncResult, T> end, object state)
    {
        var source = new TaskCompletionSource<T>(state);
        int done = 0;
        void Finish(IAsyncResult result)
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            try { source.TrySetResult(end(result)); }
            catch (OperationCanceledException) { source.TrySetCanceled(); }
            catch (Exception e) { source.TrySetException(e); }
        }
        IAsyncResult r = begin(Finish);
        if (r.CompletedSynchronously) Finish(r);
        return source.Task;
    }

    static Func<IAsyncResult, object> Done(Action<IAsyncResult> end) => r => { end(r); return null; };

    static Task<T> Already<T>(IAsyncResult result, Func<IAsyncResult, T> end)
    {
        Wrong.Null(result, "asyncResult");
        return Task.Run(() => { if (!result.IsCompleted) result.AsyncWaitHandle.WaitOne(); return end(result); });
    }

    public static Task FromAsync(TaskFactory factory, IAsyncResult asyncResult, Action<IAsyncResult> endMethod) => Already(asyncResult, Done(endMethod));
    public static Task FromAsync(TaskFactory factory, IAsyncResult asyncResult, Action<IAsyncResult> endMethod, TaskCreationOptions creationOptions) => Already(asyncResult, Done(endMethod));
    public static Task FromAsync(TaskFactory factory, Func<AsyncCallback, object, IAsyncResult> beginMethod, Action<IAsyncResult> endMethod, object state) => From(c => beginMethod(c, state), Done(endMethod), state);
    public static Task FromAsync(TaskFactory factory, Func<AsyncCallback, object, IAsyncResult> beginMethod, Action<IAsyncResult> endMethod, object state, TaskCreationOptions creationOptions) => From(c => beginMethod(c, state), Done(endMethod), state);
    public static Task FromAsync<TArg1>(TaskFactory factory, Func<TArg1, AsyncCallback, object, IAsyncResult> beginMethod, Action<IAsyncResult> endMethod, TArg1 arg1, object state) => From(c => beginMethod(arg1, c, state), Done(endMethod), state);
    public static Task FromAsync<TArg1, TArg2>(TaskFactory factory, Func<TArg1, TArg2, AsyncCallback, object, IAsyncResult> beginMethod, Action<IAsyncResult> endMethod, TArg1 arg1, TArg2 arg2, object state) => From(c => beginMethod(arg1, arg2, c, state), Done(endMethod), state);
    public static Task FromAsync<TArg1, TArg2, TArg3>(TaskFactory factory, Func<TArg1, TArg2, TArg3, AsyncCallback, object, IAsyncResult> beginMethod, Action<IAsyncResult> endMethod, TArg1 arg1, TArg2 arg2, TArg3 arg3, object state) => From(c => beginMethod(arg1, arg2, arg3, c, state), Done(endMethod), state);
    public static Task<TResult> FromAsync<TResult>(TaskFactory factory, IAsyncResult asyncResult, Func<IAsyncResult, TResult> endMethod) => Already(asyncResult, endMethod);
    public static Task<TResult> FromAsync<TResult>(TaskFactory factory, Func<AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, object state) => From(c => beginMethod(c, state), endMethod, state);
    public static Task<TResult> FromAsync<TArg1, TResult>(TaskFactory factory, Func<TArg1, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, TArg1 arg1, object state) => From(c => beginMethod(arg1, c, state), endMethod, state);
    public static Task<TResult> FromAsync<TArg1, TArg2, TResult>(TaskFactory factory, Func<TArg1, TArg2, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, TArg1 arg1, TArg2 arg2, object state) => From(c => beginMethod(arg1, arg2, c, state), endMethod, state);
    public static Task<TResult> FromAsync<TArg1, TArg2, TArg3, TResult>(TaskFactory factory, Func<TArg1, TArg2, TArg3, AsyncCallback, object, IAsyncResult> beginMethod, Func<IAsyncResult, TResult> endMethod, TArg1 arg1, TArg2 arg2, TArg3 arg3, object state) => From(c => beginMethod(arg1, arg2, arg3, c, state), endMethod, state);

    static async Task<TResult> All<TTask, TResult>(TTask[] tasks, Func<TTask[], TResult> then) where TTask : Task
    {
        Wrong.Null(tasks, "tasks");
        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
        return then(tasks);
    }

    static async Task<TResult> Any<TTask, TResult>(TTask[] tasks, Func<TTask, TResult> then) where TTask : Task
    {
        Wrong.Null(tasks, "tasks");
        return then((TTask)await Task.WhenAny(tasks).ConfigureAwait(false));
    }

    static Func<T, object> Do<T>(Action<T> action) => t => { action(t); return null; };

    public static Task ContinueWhenAll(TaskFactory factory, Task[] tasks, Action<Task[]> continuationAction) => All(tasks, Do(continuationAction));
    public static Task ContinueWhenAll(TaskFactory factory, Task[] tasks, Action<Task[]> continuationAction, CancellationToken cancellationToken) => All(tasks, Do(continuationAction));
    public static Task ContinueWhenAll(TaskFactory factory, Task[] tasks, Action<Task[]> continuationAction, TaskContinuationOptions continuationOptions) => All(tasks, Do(continuationAction));
    public static Task ContinueWhenAll(TaskFactory factory, Task[] tasks, Action<Task[]> continuationAction, CancellationToken cancellationToken, TaskContinuationOptions continuationOptions, TaskScheduler scheduler) => All(tasks, Do(continuationAction));
    public static Task ContinueWhenAll<TAntecedentResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Action<Task<TAntecedentResult>[]> continuationAction) => All(tasks, Do(continuationAction));
    public static Task ContinueWhenAll<TAntecedentResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Action<Task<TAntecedentResult>[]> continuationAction, CancellationToken cancellationToken) => All(tasks, Do(continuationAction));
    public static Task<TResult> ContinueWhenAll<TResult>(TaskFactory factory, Task[] tasks, Func<Task[], TResult> continuationFunction) => All(tasks, continuationFunction);
    public static Task<TResult> ContinueWhenAll<TResult>(TaskFactory factory, Task[] tasks, Func<Task[], TResult> continuationFunction, CancellationToken cancellationToken) => All(tasks, continuationFunction);
    public static Task<TResult> ContinueWhenAll<TAntecedentResult, TResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Func<Task<TAntecedentResult>[], TResult> continuationFunction) => All(tasks, continuationFunction);
    public static Task<TResult> ContinueWhenAll<TAntecedentResult, TResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Func<Task<TAntecedentResult>[], TResult> continuationFunction, CancellationToken cancellationToken) => All(tasks, continuationFunction);
    public static Task ContinueWhenAny(TaskFactory factory, Task[] tasks, Action<Task> continuationAction) => Any(tasks, Do(continuationAction));
    public static Task ContinueWhenAny(TaskFactory factory, Task[] tasks, Action<Task> continuationAction, CancellationToken cancellationToken) => Any(tasks, Do(continuationAction));
    public static Task ContinueWhenAny<TAntecedentResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Action<Task<TAntecedentResult>> continuationAction) => Any(tasks, Do(continuationAction));
    public static Task<TResult> ContinueWhenAny<TResult>(TaskFactory factory, Task[] tasks, Func<Task, TResult> continuationFunction) => Any(tasks, continuationFunction);
    public static Task<TResult> ContinueWhenAny<TAntecedentResult, TResult>(TaskFactory factory, Task<TAntecedentResult>[] tasks, Func<Task<TAntecedentResult>, TResult> continuationFunction) => Any(tasks, continuationFunction);
}
