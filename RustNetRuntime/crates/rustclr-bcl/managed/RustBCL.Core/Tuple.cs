// System.Tuple (the reference-type tuples, not ValueTuple), in C#.
#nullable disable
using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace System
{
    // A null comparer = the default equality and ordering, without going
    // through the non-generic interfaces on the default comparers.
    internal static class TupleCompare
    {
        internal static bool Eq(IEqualityComparer c, object a, object b) => c == null ? object.Equals(a, b) : c.Equals(a, b);
        internal static int Hash(IEqualityComparer c, object a) => c == null ? a.GetHashCode() : c.GetHashCode(a);
        internal static int Cmp(IComparer c, object a, object b) => c == null ? Comparer<object>.Default.Compare(a, b) : c.Compare(a, b);
    }

    public static class Tuple
    {
        public static Tuple<T1> Create<T1>(T1 item1) => new Tuple<T1>(item1);
        public static Tuple<T1, T2> Create<T1, T2>(T1 item1, T2 item2) => new Tuple<T1, T2>(item1, item2);
        public static Tuple<T1, T2, T3> Create<T1, T2, T3>(T1 item1, T2 item2, T3 item3) => new Tuple<T1, T2, T3>(item1, item2, item3);
        public static Tuple<T1, T2, T3, T4> Create<T1, T2, T3, T4>(T1 item1, T2 item2, T3 item3, T4 item4) => new Tuple<T1, T2, T3, T4>(item1, item2, item3, item4);
        public static Tuple<T1, T2, T3, T4, T5> Create<T1, T2, T3, T4, T5>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5) => new Tuple<T1, T2, T3, T4, T5>(item1, item2, item3, item4, item5);
        public static Tuple<T1, T2, T3, T4, T5, T6> Create<T1, T2, T3, T4, T5, T6>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6) => new Tuple<T1, T2, T3, T4, T5, T6>(item1, item2, item3, item4, item5, item6);
        public static Tuple<T1, T2, T3, T4, T5, T6, T7> Create<T1, T2, T3, T4, T5, T6, T7>(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7) => new Tuple<T1, T2, T3, T4, T5, T6, T7>(item1, item2, item3, item4, item5, item6, item7);
    }
    [Serializable]
    public class Tuple<T1> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        public Tuple(T1 item1)
        {
            m_Item1 = item1;
        }
        public T1 Item1 => m_Item1;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        public Tuple(T1 item1, T2 item2)
        {
            m_Item1 = item1;
            m_Item2 = item2;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2, T3> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        private readonly T3 m_Item3;
        public Tuple(T1 item1, T2 item2, T3 item3)
        {
            m_Item1 = item1;
            m_Item2 = item2;
            m_Item3 = item3;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public T3 Item3 => m_Item3;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2, T3> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2) && TupleCompare.Eq(comparer, m_Item3, o.m_Item3);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2, T3> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item3, o.m_Item3); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            h = h * 31 + (m_Item3 == null ? 0 : TupleCompare.Hash(comparer, m_Item3));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ", " + m_Item3 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2, T3, T4> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        private readonly T3 m_Item3;
        private readonly T4 m_Item4;
        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4)
        {
            m_Item1 = item1;
            m_Item2 = item2;
            m_Item3 = item3;
            m_Item4 = item4;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public T3 Item3 => m_Item3;
        public T4 Item4 => m_Item4;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2, T3, T4> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2) && TupleCompare.Eq(comparer, m_Item3, o.m_Item3) && TupleCompare.Eq(comparer, m_Item4, o.m_Item4);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2, T3, T4> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item3, o.m_Item3); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item4, o.m_Item4); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            h = h * 31 + (m_Item3 == null ? 0 : TupleCompare.Hash(comparer, m_Item3));
            h = h * 31 + (m_Item4 == null ? 0 : TupleCompare.Hash(comparer, m_Item4));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ", " + m_Item3 + ", " + m_Item4 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2, T3, T4, T5> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        private readonly T3 m_Item3;
        private readonly T4 m_Item4;
        private readonly T5 m_Item5;
        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5)
        {
            m_Item1 = item1;
            m_Item2 = item2;
            m_Item3 = item3;
            m_Item4 = item4;
            m_Item5 = item5;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public T3 Item3 => m_Item3;
        public T4 Item4 => m_Item4;
        public T5 Item5 => m_Item5;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2, T3, T4, T5> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2) && TupleCompare.Eq(comparer, m_Item3, o.m_Item3) && TupleCompare.Eq(comparer, m_Item4, o.m_Item4) && TupleCompare.Eq(comparer, m_Item5, o.m_Item5);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2, T3, T4, T5> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item3, o.m_Item3); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item4, o.m_Item4); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item5, o.m_Item5); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            h = h * 31 + (m_Item3 == null ? 0 : TupleCompare.Hash(comparer, m_Item3));
            h = h * 31 + (m_Item4 == null ? 0 : TupleCompare.Hash(comparer, m_Item4));
            h = h * 31 + (m_Item5 == null ? 0 : TupleCompare.Hash(comparer, m_Item5));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ", " + m_Item3 + ", " + m_Item4 + ", " + m_Item5 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2, T3, T4, T5, T6> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        private readonly T3 m_Item3;
        private readonly T4 m_Item4;
        private readonly T5 m_Item5;
        private readonly T6 m_Item6;
        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6)
        {
            m_Item1 = item1;
            m_Item2 = item2;
            m_Item3 = item3;
            m_Item4 = item4;
            m_Item5 = item5;
            m_Item6 = item6;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public T3 Item3 => m_Item3;
        public T4 Item4 => m_Item4;
        public T5 Item5 => m_Item5;
        public T6 Item6 => m_Item6;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2, T3, T4, T5, T6> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2) && TupleCompare.Eq(comparer, m_Item3, o.m_Item3) && TupleCompare.Eq(comparer, m_Item4, o.m_Item4) && TupleCompare.Eq(comparer, m_Item5, o.m_Item5) && TupleCompare.Eq(comparer, m_Item6, o.m_Item6);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2, T3, T4, T5, T6> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item3, o.m_Item3); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item4, o.m_Item4); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item5, o.m_Item5); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item6, o.m_Item6); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            h = h * 31 + (m_Item3 == null ? 0 : TupleCompare.Hash(comparer, m_Item3));
            h = h * 31 + (m_Item4 == null ? 0 : TupleCompare.Hash(comparer, m_Item4));
            h = h * 31 + (m_Item5 == null ? 0 : TupleCompare.Hash(comparer, m_Item5));
            h = h * 31 + (m_Item6 == null ? 0 : TupleCompare.Hash(comparer, m_Item6));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ", " + m_Item3 + ", " + m_Item4 + ", " + m_Item5 + ", " + m_Item6 + ")";
    }
    [Serializable]
    public class Tuple<T1, T2, T3, T4, T5, T6, T7> : IStructuralEquatable, IStructuralComparable, IComparable
    {
        private readonly T1 m_Item1;
        private readonly T2 m_Item2;
        private readonly T3 m_Item3;
        private readonly T4 m_Item4;
        private readonly T5 m_Item5;
        private readonly T6 m_Item6;
        private readonly T7 m_Item7;
        public Tuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7)
        {
            m_Item1 = item1;
            m_Item2 = item2;
            m_Item3 = item3;
            m_Item4 = item4;
            m_Item5 = item5;
            m_Item6 = item6;
            m_Item7 = item7;
        }
        public T1 Item1 => m_Item1;
        public T2 Item2 => m_Item2;
        public T3 Item3 => m_Item3;
        public T4 Item4 => m_Item4;
        public T5 Item5 => m_Item5;
        public T6 Item6 => m_Item6;
        public T7 Item7 => m_Item7;
        public override bool Equals(object obj) => ((IStructuralEquatable)this).Equals(obj, null);
        bool IStructuralEquatable.Equals(object other, IEqualityComparer comparer)
        {
            if (!(other is Tuple<T1, T2, T3, T4, T5, T6, T7> o)) return false;
            return TupleCompare.Eq(comparer, m_Item1, o.m_Item1) && TupleCompare.Eq(comparer, m_Item2, o.m_Item2) && TupleCompare.Eq(comparer, m_Item3, o.m_Item3) && TupleCompare.Eq(comparer, m_Item4, o.m_Item4) && TupleCompare.Eq(comparer, m_Item5, o.m_Item5) && TupleCompare.Eq(comparer, m_Item6, o.m_Item6) && TupleCompare.Eq(comparer, m_Item7, o.m_Item7);
        }
        int IComparable.CompareTo(object obj) => ((IStructuralComparable)this).CompareTo(obj, null);
        int IStructuralComparable.CompareTo(object other, IComparer comparer)
        {
            if (other == null) return 1;
            if (!(other is Tuple<T1, T2, T3, T4, T5, T6, T7> o)) throw new ArgumentException("Argument must be of type Tuple.", nameof(other));
            int c;
            c = TupleCompare.Cmp(comparer, m_Item1, o.m_Item1); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item2, o.m_Item2); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item3, o.m_Item3); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item4, o.m_Item4); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item5, o.m_Item5); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item6, o.m_Item6); if (c != 0) return c;
            c = TupleCompare.Cmp(comparer, m_Item7, o.m_Item7); if (c != 0) return c;
            return 0;
        }
        public override int GetHashCode() => ((IStructuralEquatable)this).GetHashCode(null);
        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer)
        {
            int h = 17;
            h = h * 31 + (m_Item1 == null ? 0 : TupleCompare.Hash(comparer, m_Item1));
            h = h * 31 + (m_Item2 == null ? 0 : TupleCompare.Hash(comparer, m_Item2));
            h = h * 31 + (m_Item3 == null ? 0 : TupleCompare.Hash(comparer, m_Item3));
            h = h * 31 + (m_Item4 == null ? 0 : TupleCompare.Hash(comparer, m_Item4));
            h = h * 31 + (m_Item5 == null ? 0 : TupleCompare.Hash(comparer, m_Item5));
            h = h * 31 + (m_Item6 == null ? 0 : TupleCompare.Hash(comparer, m_Item6));
            h = h * 31 + (m_Item7 == null ? 0 : TupleCompare.Hash(comparer, m_Item7));
            return h;
        }
        public override string ToString() => "(" + m_Item1 + ", " + m_Item2 + ", " + m_Item3 + ", " + m_Item4 + ", " + m_Item5 + ", " + m_Item6 + ", " + m_Item7 + ")";
    }
}
