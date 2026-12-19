using System;
using System.Collections.Generic;

namespace Conformance;

// EqualityComparer<T>.Default with T an interface (Avalonia's
// EqualityComparer<IBrush> in its property store): the two values may be
// different implementations, and a typed IEquatable<X>.Equals(X) must only
// ever be handed an X -- otherwise Equals(object).
static partial class Program
{
    interface ICmpPaint { int Tone { get; } }

    sealed class CmpSolid : ICmpPaint, IEquatable<CmpSolid>
    {
        public CmpSolid(int t) { Tone = t; }
        public int Tone { get; }
        public bool Equals(CmpSolid? o) => o is not null && Tone == o.Tone;
        public override bool Equals(object? o) => o is CmpSolid s && Equals(s);
        public override int GetHashCode() => Tone;
    }

    sealed class CmpStriped : ICmpPaint
    {
        public CmpStriped(int t) { Tone = t; }
        public int Tone { get; }
        public int Stripes => 3;
    }

    sealed class CmpTypedOnly : ICmpPaint, IEquatable<CmpTypedOnly>
    {
        public int Tone => 1;
        public bool Equals(CmpTypedOnly? o) => o is not null;
    }

    static void ComparerInterfaceChecks()
    {
        var cmp = EqualityComparer<ICmpPaint>.Default;
        ICmpPaint a = new CmpSolid(5), b = new CmpSolid(5), c = new CmpStriped(5), t = new CmpTypedOnly();
        Check("EqualityComparer<interface>: same type, equal", cmp.Equals(a, b));
        Check("EqualityComparer<interface>: other implementation", !cmp.Equals(a, c) && !cmp.Equals(c, a));
        Check("EqualityComparer<interface>: typed-only Equals vs another type", !cmp.Equals(t, a));
        Check("EqualityComparer<interface>: null", !cmp.Equals(a, null) && cmp.Equals(null, null));
        var set = new HashSet<ICmpPaint> { a, b, c };
        CheckEq("HashSet<interface> of mixed implementations", set.Count, 2);
    }
}
