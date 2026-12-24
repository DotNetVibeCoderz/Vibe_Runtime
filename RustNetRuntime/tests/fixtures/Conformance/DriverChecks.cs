using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

// What the database drivers from NuGet lean on: tuples longer than seven,
// methods written with ILGenerator, task schedulers, windows over arrays.
namespace Conformance.Printed
{

static class DriverChecks
{
    public static void Run()
    {
        PrintedChecks.Compare("long tuples", Tuples, """
            True True False -1 True
            x False
            (0, 0, 0, 0, 0, 0, 0, True, nine) nine 9 True
            Item1:Int32 Item2:Int32 Item3:Int32 Item4:Int32 Item5:Int32 Item6:Int32 Item7:Int32 Rest:ValueTuple`2 (True, nine)
            Item1:System.String=a Item2:System.Boolean=True Item3:System.Int32[]=System.Int32[]
            """);
        PrintedChecks.Compare("emitted constructions", Emitted, """
            System.ValueTuple`2[System.String,System.String] (a, a) (1, True) True False
            a True False
            [a, 1] 1 System.Collections.Generic.KeyValuePair`2[System.String,System.Int32]
            System.Int32 1
            System.Collections.Generic.List`1[System.Int32] 7 False True
            """);
        PrintedChecks.Compare("task schedulers", () => Schedulers().Wait(), """
            2 1 True
            True 0 4
            (True, True, True, True, True)
            True
            only,only,only,only,only True True
            only
            x Faulted
            True
            maxConcurrencyLevel
            """);
        PrintedChecks.Compare("windows and bytes", Windows, """
            2 9 9 3
            trees|trees and |trees and leaves|2
            0 1 False 1
            True 16 112233445566778899AABBCCDDEEFF00 True 44332211-6655-8877-99aa-bbccddeeff00
            False 0
            """);
    }

    static void Tuples()
    {
        var l = (1, 2, 3, 4, 5, 6, 7, 8);
        PrintedChecks.Say((l == (1, 2, 3, 4, 5, 6, 7, 8)) + " " + ((object)l).Equals((1, 2, 3, 4, 5, 6, 7, 8)) + " " + l.Equals((1, 2, 3, 4, 5, 6, 7, 9)) + " " + l.CompareTo((1, 2, 3, 4, 5, 6, 7, 9)) + " " + (l.GetHashCode() == (1, 2, 3, 4, 5, 6, 7, 8).GetHashCode()));
        var d = new Dictionary<(int, int, int, int, int, int, int, string), string> { [(1, 2, 3, 4, 5, 6, 7, "a")] = "x" };
        PrintedChecks.Say(d[(1, 2, 3, 4, 5, 6, 7, "a")] + " " + d.ContainsKey((1, 2, 3, 4, 5, 6, 7, "b")));
        (int, int, int, int, int, int, int, bool, string) z = default;
        z.Item8 = true; z.Item9 = "nine";
        PrintedChecks.Say(z + " " + z.Item9 + " " + ((ITuple)z).Length + " " + ((ITuple)z)[7]);
        PrintedChecks.Say(string.Join(" ", z.GetType().GetFields().Select(f => f.Name + ":" + f.FieldType.Name)) + " " + z.Rest);
        PrintedChecks.Say(string.Join(" ", typeof((string, bool, int[])).GetFields().Select(f => f.Name + ":" + f.FieldType + "=" + f.GetValue(("a", true, new int[2])))));
    }

    static object Make(Type t, params Type[] of)
    {
        var m = new DynamicMethod("Make", typeof(object), Type.EmptyTypes, typeof(object), true);
        ILGenerator il = m.GetILGenerator();
        foreach (Type x in of) if (x == typeof(string)) il.Emit(OpCodes.Ldstr, "a"); else il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Newobj, t.GetConstructor(of));
        il.Emit(OpCodes.Box, t);
        il.Emit(OpCodes.Ret);
        return ((Func<object>)m.CreateDelegate(typeof(Func<object>)))();
    }

    static T Take<T>(object o) => (T)o;
    static bool Is<T>(object o) => o is T;

    static void Emitted()
    {
        object pair = Make(typeof((string, string)), typeof(string), typeof(string)), flag = Make(typeof((int, bool)), typeof(int), typeof(bool));
        PrintedChecks.Say(pair.GetType() + " " + ((string, string))pair + " " + ((int, bool))flag + " " + (flag is (int, bool)) + " " + (flag is (int, int)));
        PrintedChecks.Say(Take<(string, string)>(pair).Item2 + " " + Is<(string, string)>(pair) + " " + Is<(string, int)>(pair));
        object kept = Make(typeof(KeyValuePair<string, int>), typeof(string), typeof(int));
        PrintedChecks.Say(kept + " " + Take<KeyValuePair<string, int>>(kept).Value + " " + kept.GetType());
        object some = Make(typeof(int?), typeof(int));
        PrintedChecks.Say(some.GetType() + " " + Take<int?>(some));
        var m = new DynamicMethod("Lists", typeof(object), new[] { typeof(int) }, typeof(object), true);
        ILGenerator il = m.GetILGenerator();
        il.Emit(OpCodes.Newobj, typeof(List<int>).GetConstructor(Type.EmptyTypes));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, typeof(List<int>).GetMethod("Add"));
        il.Emit(OpCodes.Ret);
        object list = ((Func<int, object>)m.CreateDelegate(typeof(Func<int, object>)))(7);
        PrintedChecks.Say(list.GetType() + " " + ((List<int>)list)[0] + " " + (list is List<string>) + " " + (list is IEnumerable<int>));
    }

    sealed class OneThread : TaskScheduler
    {
        readonly Queue<Task> _queue = new();
        bool _done;
        public OneThread() => new Thread(Work) { IsBackground = true, Name = "only" }.Start();
        void Work()
        {
            while (true)
            {
                Task next;
                lock (_queue)
                {
                    while (_queue.Count == 0) { if (_done) return; Monitor.Wait(_queue); }
                    next = _queue.Dequeue();
                }
                TryExecuteTask(next);
            }
        }
        public void Close() { lock (_queue) { _done = true; Monitor.PulseAll(_queue); } }
        protected override void QueueTask(Task task) { lock (_queue) { _queue.Enqueue(task); Monitor.PulseAll(_queue); } }
        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
        protected override IEnumerable<Task> GetScheduledTasks() { lock (_queue) return _queue.ToArray(); }
    }

    static async Task Schedulers()
    {
        var pair = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 2);
        PrintedChecks.Say(pair.ConcurrentScheduler.MaximumConcurrencyLevel + " " + pair.ExclusiveScheduler.MaximumConcurrencyLevel + " " + (TaskScheduler.Current == TaskScheduler.Default));
        int now = 0, most = 0, clash = 0, alone = 0;
        void Body(bool only)
        {
            int n = Interlocked.Increment(ref now);
            lock (pair) if (only) { alone++; if (n != 1) clash++; } else most = Math.Max(most, n);
            Thread.Sleep(2);
            Interlocked.Decrement(ref now);
        }
        await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Factory.StartNew(() => Body(i % 4 == 0), CancellationToken.None, TaskCreationOptions.None, i % 4 == 0 ? pair.ExclusiveScheduler : pair.ConcurrentScheduler)));
        PrintedChecks.Say((most <= 2) + " " + clash + " " + alone);
        PrintedChecks.Say(await Task.Factory.StartNew(async () =>
        {
            bool before = TaskScheduler.Current == pair.ExclusiveScheduler, none = SynchronizationContext.Current == null;
            await Task.Delay(3);
            bool after = TaskScheduler.Current == pair.ExclusiveScheduler;
            await Task.Delay(3).ConfigureAwait(false);
            return (before, none, after, TaskScheduler.Current == TaskScheduler.Default, await Task.Run(() => TaskScheduler.Current == TaskScheduler.Default));
        }, CancellationToken.None, TaskCreationOptions.None, pair.ExclusiveScheduler).Unwrap());
        PrintedChecks.Say(await Task.CompletedTask.ContinueWith(_ => TaskScheduler.Current == pair.ExclusiveScheduler, pair.ExclusiveScheduler));
        var one = new OneThread();
        var factory = new TaskFactory(one);
        string[] names = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => factory.StartNew(() => Thread.CurrentThread.Name)));
        PrintedChecks.Say(string.Join(",", names) + " " + (factory.Scheduler == one) + " " + (Task.Factory.Scheduler == null));
        var cold = new Task<string>(() => Thread.CurrentThread.Name);
        cold.Start(one);
        PrintedChecks.Say(await cold);
        Task bad = factory.StartNew(() => throw new FormatException("x"));
        try { await bad; } catch (FormatException e) { PrintedChecks.Say(e.Message + " " + bad.Status); }
        one.Close();
        pair.Complete();
        PrintedChecks.Say(pair.Completion.Wait(5000));
        try { new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 0); } catch (ArgumentOutOfRangeException e) { PrintedChecks.Say(e.ParamName); }
    }

    static void Windows()
    {
        var part = new ArraySegment<byte>(new byte[] { 1, 2, 3, 4 }, 1, 2);
        Memory<byte> memory = part; ReadOnlyMemory<byte> read = part; Span<byte> span = part;
        span[0] = 9;
        PrintedChecks.Say(memory.Length + " " + read.Span[0] + " " + part[0] + " " + memory.Span[1]);
        ReadOnlySpan<char> a = "tree", b = "s", c = " and ", d = "leaves";
        PrintedChecks.Say(string.Concat(a, b) + "|" + string.Concat(a, b, c) + "|" + string.Concat(a, b, c, d) + "|" + string.Concat("\ud83c", "\udf3f").Length);
        ReadOnlySpan<char> zeros = "\0a\0";
        PrintedChecks.Say((int)zeros[0] + " " + zeros.IndexOf('a') + " " + Unsafe.IsNullRef(ref Unsafe.AsRef(in zeros[0])) + " " + "x\0y".AsSpan().IndexOfAny(System.Buffers.SearchValues.Create("\0\r")));
        Guid g = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");
        Span<byte> bytes = stackalloc byte[16];
        PrintedChecks.Say(g.TryWriteBytes(bytes, true, out int n) + " " + n + " " + Convert.ToHexString(bytes) + " " + (new Guid(bytes, true) == g) + " " + new Guid(bytes));
        PrintedChecks.Say(g.TryWriteBytes(bytes.Slice(1), false, out n) + " " + n);
    }
}

}
