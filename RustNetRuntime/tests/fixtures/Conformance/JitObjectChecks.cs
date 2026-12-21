using System;

namespace Conformance;

// Compiled methods that return objects. Each path here was unreachable while
// the code generator refused a reference result: an object built in compiled
// code living on after the call, a callee allocating a class its caller never
// names, a new object on the evaluation stack while a callee collects, and
// reference arguments from interpreted code.
static partial class Program
{
    sealed class JoTree { public JoTree? L, R; }
    sealed class JoCell { public JoCell? Next; public long V; }
    sealed class JoPair { public JoCell? A, B; public int Tag; }

    static JoTree JoMake(int d) => d == 0 ? new JoTree() : new JoTree { L = JoMake(d - 1), R = JoMake(d - 1) };
    static long JoCount(JoTree t) => t.L != null ? 1 + JoCount(t.L) + JoCount(t.R!) : 1;

    // A loop that allocates enough to make the heap collect at its back-edge.
    static JoCell? JoList(int n)
    {
        JoCell? head = null;
        for (int i = 0; i < n; i++) head = new JoCell { Next = head, V = i };
        return head;
    }

    static long JoSum(JoCell? c)
    {
        long s = 0;
        for (; c != null; c = c.Next) s += c.V;
        return s;
    }

    // The pair is on the evaluation stack (newobj; dup) while the second list
    // is built -- with collections -- inside the callee.
    static JoPair JoBoth(int n) => new JoPair { A = JoList(n), B = JoList(n), Tag = 7 };

    // A caller that allocates one class and calls a callee allocating others:
    // the class numbering must be shared, not per method.
    static long JoMixed(int rounds)
    {
        long total = 0;
        for (int r = 0; r < rounds; r++)
        {
            var p = JoBoth(50);
            total += JoSum(p.A) + JoSum(p.B) + p.Tag + JoCount(JoMake(3));
        }
        return total;
    }

    static JoTree? JoMaybe(int d) => d < 0 ? null : JoMake(d);
    static JoTree JoSame(JoTree t) => t;
    static int JoDepth(JoTree? t) { int d = 0; while (t != null) { d++; t = t.L; } return d; }

    static long JoForest(int maxd)
    {
        var keep = JoMake(maxd);
        long total = 0;
        for (int d = 2; d <= maxd; d += 2)
            for (int i = 0; i < (1 << (maxd - d + 2)); i++) total += JoCount(JoMake(d));
        return total + JoCount(keep);
    }

    static void JitObjectChecks()
    {
        long count = 0;
        for (int k = 0; k < 40; k++) count = JoCount(JoMake(6));
        Check("JIT: a tree built and returned by compiled code", count == 127);

        // Called past the threshold first, so the big call runs compiled: the
        // pair is then on a *compiled* evaluation stack while the callee
        // collects (without the frame scan this check fails).
        for (int k = 0; k < 40; k++) JoBoth(10);
        var both = JoBoth(200000);
        Check("JIT: an object on the stack survives a callee's collections",
            both.Tag == 7 && JoSum(both.A) == 19999900000L && JoSum(both.B) == 19999900000L);

        long mixed = 0;
        for (int k = 0; k < 3; k++) mixed = JoMixed(40);
        Check("JIT: callee and caller allocate different classes", mixed == 40L * (2 * 1225 + 7 + 15));

        JoTree? none = null; JoTree? some = null;
        for (int k = 0; k < 40; k++) { none = JoMaybe(-1); some = JoMaybe(4); }
        Check("JIT: a null reference result", none == null);
        Check("JIT: a non-null reference result", some != null && JoDepth(some) == 5);

        var mine = new JoTree { L = new JoTree() };
        JoTree? back = null;
        for (int k = 0; k < 40; k++) back = JoSame(mine);
        Check("JIT: a reference argument from interpreted code comes back", ReferenceEquals(back, mine));
        CheckEq("JIT: a reference argument from interpreted code is read", JoDepth(mine), 2);

        long forest = 0;
        for (int k = 0; k < 2; k++) forest = JoForest(12);
        Check("JIT: allocating trees in a polling loop", forest == JoForestReference(12));
        GC.Collect();
        Check("JIT: results stay intact after a collection",
            JoSum(both.A) == 19999900000L && JoDepth(some) == 5 && JoDepth(back) == 2);
    }

    static long JoForestReference(int maxd)
    {
        long total = 0;
        for (int d = 2; d <= maxd; d += 2) total += (1L << (maxd - d + 2)) * ((1L << (d + 1)) - 1);
        return total + (1L << (maxd + 1)) - 1;
    }
}
