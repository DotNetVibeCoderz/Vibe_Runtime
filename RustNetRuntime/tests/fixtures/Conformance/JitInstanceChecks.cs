using System;

namespace Conformance;

// Instance methods and constructors with a body, compiled. `this` is
// argument 0, a handle like any class-typed argument; `newobj` allocates and
// then calls the constructor; `callvirt` of a method only one implementation
// can answer is a call plus a null check.
static partial class Program
{
    class JiBase
    {
        public int Id;
        public long Weight;
        public JiBase(int id) { Id = id; Weight = id * 3L; }
        public long Score() => Weight + Id;
    }

    sealed class JiNode : JiBase
    {
        public JiNode? Left, Right;
        public JiNode(int id, JiNode? left, JiNode? right) : base(id) { Left = left; Right = right; Weight += 1; }
        public long Total() => Score() + (Left?.Total() ?? 0) + (Right?.Total() ?? 0);
        public int Count() => 1 + (Left == null ? 0 : Left.Count()) + (Right == null ? 0 : Right.Count());
    }

    sealed class JiCounter
    {
        int _n;
        public void Bump(int by) { _n += by; }
        public int Value => _n;
    }

    sealed class JiHalf { public double D; public int K; }

    static JiNode JiBuild(int depth, int id) =>
        depth == 0 ? new JiNode(id, null, null) : new JiNode(id, JiBuild(depth - 1, id * 2), JiBuild(depth - 1, id * 2 + 1));

    // Enough allocation inside a polling loop to make the heap collect while
    // constructors run.
    static long JiChurn(int rounds)
    {
        long sum = 0;
        for (int r = 0; r < rounds; r++) sum += JiBuild(6, 1).Total();
        return sum;
    }

    static int JiCount(int n)
    {
        var c = new JiCounter();
        for (int i = 1; i <= n; i++) c.Bump(i);
        return c.Value;
    }

    static long JiScoreOf(JiBase b) => b.Score();
    static int JiTrunc(JiHalf h) => (int)h.D + h.K;
    static int JiLength(int n) => new int[n].Length;

    static string JiThrown(Func<long> f)
    {
        try { f(); return "nothing"; }
        catch (Exception e) { return e.GetType().Name; }
    }

    static long JiTreeReference(int depth, int id)
    {
        long self = id * 3L + 1 + id;
        return depth == 0 ? self : self + JiTreeReference(depth - 1, id * 2) + JiTreeReference(depth - 1, id * 2 + 1);
    }

    static void JitInstanceChecks()
    {
        long total = 0; int count = 0;
        for (int k = 0; k < 40; k++) { var t = JiBuild(5, 1); total = t.Total(); count = t.Count(); }
        Check("JIT: constructors with a body, base chain", total == JiTreeReference(5, 1) && count == 63);

        long churn = 0;
        for (int k = 0; k < 2; k++) churn = JiChurn(400);
        Check("JIT: constructors under collections", churn == 400 * JiTreeReference(6, 1));

        int counted = 0;
        for (int k = 0; k < 40; k++) counted = JiCount(1000);
        CheckEq("JIT: instance method mutating its object", counted, 500500);

        long viaBase = 0;
        for (int k = 0; k < 40; k++) viaBase = JiScoreOf(new JiNode(7, null, null));
        Check("JIT: a base method on a derived object", viaBase == 7L * 3 + 1 + 7);

        string none = "";
        for (int k = 0; k < 40; k++) none = JiThrown(() => JiScoreOf(null!));
        CheckStr("JIT: a call on null throws", none, "NullReferenceException");

        int trunc = 0;
        var half = new JiHalf { D = 41.9, K = 1 };
        for (int k = 0; k < 40; k++) trunc = JiTrunc(half);
        CheckEq("JIT: a double field converted to int", trunc, 42);

        string negative = "";
        for (int k = 0; k < 40; k++) negative = JiThrown(() => JiLength(-1));
        CheckStr("JIT: an array of negative length", negative, "OverflowException");
    }
}
