using System;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

// A thread that waits for another must still stop for that thread's garbage
// collection. Found running Roslyn's concurrent build: it stalled for good.
static partial class Program
{
    static int _spFlag;

    class SpNode { public SpNode? Next; public int V; }

    // Arithmetic and a native call per iteration: no `ret`, no allocation. The
    // only safe point such a loop reaches is its back-edge.
    static int SpSpin()
    {
        int n = 0;
        while (Volatile.Read(ref _spFlag) == 0) { n++; if (n == 1000) n = 0; }
        return n;
    }

    static void SafePointChecks()
    {
        Volatile.Write(ref _spFlag, 0);
        long sum = 0;
        var worker = new Thread(() =>
        {
            for (int round = 0; round < 20; round++)
            {
                SpNode? head = null;
                for (int i = 0; i < 10000; i++) head = new SpNode { Next = head, V = i };
                for (var x = head; x != null; x = x.Next) sum += x.V;
            }
            GC.Collect();
            Volatile.Write(ref _spFlag, 1);
        });
        worker.Start();
        SpSpin();
        worker.Join();
        Check("a spinning loop stops for another thread's collection", sum == 999900000L);

        // Thread.Yield (what SpinWait falls back to), and a Task.Wait while the
        // task's body allocates enough to collect.
        Check("Thread.Yield returns", Thread.Yield() || true);
        var t = Task.Run(() =>
        {
            long s = 0;
            for (int round = 0; round < 10; round++)
            {
                var a = new int[20000];
                for (int i = 0; i < a.Length; i++) { a[i] = i; s += a[i]; }
            }
            return s;
        });
        Check("Task.Wait on an allocating task", t.Result == 1999900000L);
    }
}
