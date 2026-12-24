using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

// What goes along with a program's work: the values of an AsyncLocal, and the
// continuation somebody hands to an awaiter by hand.
namespace Checked
{

static class ContextChecks
{
    public static void Run()
    {
        Printed.Compare("contexts", () => Body((what, value) => Printed.Say(what + " = " + value)).GetAwaiter().GetResult(), """
            async local: a task sees it = luar
            async local: a task keeps its own = luar
            async local: an async method keeps its own = luar
            async local: a thread = luar luar
            async local: three methods at once = a3 b5 c1 luar0
            async local: ContinueWith = luar
            async local: the pool = luar
            async local: the pool, unsafe = (none)
            async local: a timer = luar
            context: run = luar baru
            context: suppressed = True True baru (none)
            context: restored = False baru
            context: nothing to restore = Cannot restore context flow when it is not suppressed.
            async local: changes = ->x x>y y>-* ->z z>y*
            awaiter: OnCompleted = belum dua satu:42
            awaiter: of a finished task = sudah selesai
            awaiter: configured = dikonfigurasi
            awaiter: yield = yield
            own awaiter: waits = False True
            own awaiter: goes on = lewat sendiri
            own awaiter: again, open = lewat sendiri
            own awaiter: a struct = 6 0
            value task source: reused = n0 n1 n2 cepat
            value task source: fails = rusak
            """);
    }

    static readonly AsyncLocal<string> s_name = new();
    static readonly AsyncLocal<int> s_depth = new();

    static async Task Body(Action<string, string> check)
    {
        // Down into what is started, and never back up.
        s_name.Value = "luar";
        check("async local: a task sees it", await Task.Run(() => s_name.Value));
        await Task.Run(() => { s_name.Value = "dalam"; });
        check("async local: a task keeps its own", s_name.Value);
        await Inner("satu");
        check("async local: an async method keeps its own", s_name.Value);
        string seen = null;
        var thread = new Thread(() => { seen = s_name.Value; s_name.Value = "utas"; });
        thread.Start(); thread.Join();
        check("async local: a thread", seen + " " + s_name.Value);

        // Across an await that suspends, on whatever thread it goes on.
        var both = await Task.WhenAll(Walk("a", 3), Walk("b", 5), Walk("c", 1));
        check("async local: three methods at once", string.Join(" ", both) + " " + s_name.Value + s_depth.Value);
        check("async local: ContinueWith", await Task.Delay(5).ContinueWith(_ => s_name.Value));

        var queued = new TaskCompletionSource<string>();
        ThreadPool.QueueUserWorkItem(_ => queued.SetResult(s_name.Value ?? "(none)"));
        check("async local: the pool", await queued.Task);
        queued = new TaskCompletionSource<string>();
        ThreadPool.UnsafeQueueUserWorkItem(_ => queued.SetResult(s_name.Value ?? "(none)"), null);
        check("async local: the pool, unsafe", await queued.Task);
        queued = new TaskCompletionSource<string>();
        using (var timer = new Timer(_ => queued.TrySetResult(s_name.Value ?? "(none)"), null, 5, -1)) check("async local: a timer", await queued.Task);

        // The context itself.
        var context = ExecutionContext.Capture();
        s_name.Value = "baru";
        string inside = null;
        ExecutionContext.Run(context, _ => { inside = s_name.Value; s_name.Value = "hilang"; }, null);
        check("context: run", inside + " " + s_name.Value);
        using (ExecutionContext.SuppressFlow())
        {
            var there = new TaskCompletionSource<string>();
            ThreadPool.QueueUserWorkItem(_ => there.SetResult(s_name.Value ?? "(none)"));
            check("context: suppressed", ExecutionContext.IsFlowSuppressed() + " " + (ExecutionContext.Capture() == null) + " " + s_name.Value + " " + there.Task.Result);
        }
        check("context: restored", ExecutionContext.IsFlowSuppressed() + " " + Task.Run(() => s_name.Value).Result);
        try { ExecutionContext.RestoreFlow(); } catch (InvalidOperationException e) { check("context: nothing to restore", e.Message); }

        // Told when it changes, by an assignment or by the context.
        var told = new List<string>();
        var watched = new AsyncLocal<string>(a => { lock (told) told.Add($"{a.PreviousValue ?? "-"}>{a.CurrentValue ?? "-"}{(a.ThreadContextChanged ? "*" : "")}"); });
        watched.Value = "x";
        watched.Value = "x";
        watched.Value = "y";
        ExecutionContext.Run(context, _ => { watched.Value = "z"; }, null);
        check("async local: changes", string.Join(" ", told));

        // Continuations by hand.
        var source = new TaskCompletionSource<int>();
        var order = new List<string>();
        var awaiter = source.Task.GetAwaiter();
        var done = new TaskCompletionSource();
        // The two may run on two threads, in either order.
        void Came(string what) { lock (order) { order.Add(what); if (order.Count == 3) done.SetResult(); } }
        awaiter.OnCompleted(() => Came("satu:" + awaiter.GetResult()));
        awaiter.UnsafeOnCompleted(() => Came("dua"));
        order.Add("belum");
        source.SetResult(42);
        await done.Task;
        order.Sort(1, 2, StringComparer.Ordinal);
        check("awaiter: OnCompleted", string.Join(" ", order));
        var after = new TaskCompletionSource<string>();
        Task.CompletedTask.GetAwaiter().OnCompleted(() => after.SetResult("sudah selesai"));
        check("awaiter: of a finished task", await after.Task);
        var configured = new TaskCompletionSource<string>();
        Task.Delay(3).ConfigureAwait(false).GetAwaiter().OnCompleted(() => configured.SetResult("dikonfigurasi"));
        check("awaiter: configured", await configured.Task);
        var yielded = new TaskCompletionSource<string>();
        Task.Yield().GetAwaiter().OnCompleted(() => yielded.SetResult("yield"));
        check("awaiter: yield", await yielded.Task);

        // Awaiters of one's own: a class, a struct, one that is over at once.
        s_name.Value = "sendiri";
        var gate = new Gate();
        var waiting = Through(gate);
        check("own awaiter: waits", waiting.IsCompleted + " " + gate.Waiting);
        gate.Open("lewat");
        check("own awaiter: goes on", await waiting);
        check("own awaiter: again, open", await Through(gate));
        check("own awaiter: a struct", await new Hop(3) + " " + await new Hop(0));

        // A source that is used again and again, with its version.
        var reused = new Reused();
        var parts = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            var one = reused.Next();
            int n = i;
            _ = Task.Run(async () => { await Task.Delay(2); reused.Set("n" + n); });
            parts.Add(await one);
        }
        reused.SetNow("cepat");
        parts.Add(await reused.Same());
        check("value task source: reused", string.Join(" ", parts));
        var failing = reused.Next();
        reused.Fail(new FormatException("rusak"));
        try { await failing; } catch (FormatException e) { check("value task source: fails", e.Message); }
    }

    static async Task Inner(string name)
    {
        s_name.Value = name;
        await Task.Yield();
        if (s_name.Value != name) throw new Exception("lost " + name);
        s_name.Value += "!";
    }

    static async Task<string> Walk(string name, int steps)
    {
        s_name.Value = name;
        for (int i = 0; i < steps; i++)
        {
            s_depth.Value++;
            await Task.Delay(1);
            await Deeper();
        }
        return s_name.Value + s_depth.Value;
    }

    static async Task Deeper() { s_depth.Value += 100; await Task.Yield(); }

    static async Task<string> Through(Gate gate) { string got = await gate; return got + " " + s_name.Value; }

    sealed class Gate : INotifyCompletion
    {
        Action _next;
        string _value;
        public bool Waiting => _next != null;
        public Gate GetAwaiter() => this;
        public bool IsCompleted => _value != null;
        public string GetResult() => _value;
        public void OnCompleted(Action continuation) => _next = continuation;
        public void Open(string value) { _value = value; _next?.Invoke(); }
    }

    readonly struct Hop(int count) : ICriticalNotifyCompletion
    {
        public Hop GetAwaiter() => this;
        public bool IsCompleted => count == 0;
        public int GetResult() => count * 2;
        public void OnCompleted(Action continuation) => throw new Exception("the safe one");
        public void UnsafeOnCompleted(Action continuation) => ThreadPool.QueueUserWorkItem(_ => continuation());
    }

    sealed class Reused : IValueTaskSource<string>
    {
        ManualResetValueTaskSourceCore<string> _core = new() { RunContinuationsAsynchronously = true };
        public ValueTask<string> Next() { _core.Reset(); return new ValueTask<string>(this, _core.Version); }
        public ValueTask<string> Same() => new(this, _core.Version);
        public void Set(string value) => _core.SetResult(value);
        public void SetNow(string value) { if (GetStatus(_core.Version) != ValueTaskSourceStatus.Pending) _core.Reset(); _core.SetResult(value); }
        public void Fail(Exception e) => _core.SetException(e);
        public string GetResult(short token) => _core.GetResult(token);
        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);
        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags) => _core.OnCompleted(continuation, state, token, flags);
    }
}

}
