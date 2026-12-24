// Written by generate.py. The number types, one like the other.

using System;
using System.Collections.Generic;

namespace RustBCL.Members;

static class System_ValueTuple_1
{
    public static bool Equals<T1>(ValueTuple<T1> tuple, object obj) => obj is ValueTuple<T1> other && Equals(tuple, other);
    public static bool Equals<T1>(ValueTuple<T1> tuple, ValueTuple<T1> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1);
    public static int CompareTo<T1>(ValueTuple<T1> tuple, ValueTuple<T1> other)
    {
        return Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
    }
    public static string ToString<T1>(ValueTuple<T1> tuple) => "(" + tuple.Item1 + ")";
}

static class System_ValueTuple_2
{
    public static bool Equals<T1, T2>(ValueTuple<T1, T2> tuple, object obj) => obj is ValueTuple<T1, T2> other && Equals(tuple, other);
    public static bool Equals<T1, T2>(ValueTuple<T1, T2> tuple, ValueTuple<T1, T2> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2);
    public static int CompareTo<T1, T2>(ValueTuple<T1, T2> tuple, ValueTuple<T1, T2> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        return Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
    }
    public static string ToString<T1, T2>(ValueTuple<T1, T2> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ")";
}

static class System_ValueTuple_3
{
    public static bool Equals<T1, T2, T3>(ValueTuple<T1, T2, T3> tuple, object obj) => obj is ValueTuple<T1, T2, T3> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3>(ValueTuple<T1, T2, T3> tuple, ValueTuple<T1, T2, T3> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3);
    public static int CompareTo<T1, T2, T3>(ValueTuple<T1, T2, T3> tuple, ValueTuple<T1, T2, T3> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        return Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
    }
    public static string ToString<T1, T2, T3>(ValueTuple<T1, T2, T3> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ")";
}

static class System_ValueTuple_4
{
    public static bool Equals<T1, T2, T3, T4>(ValueTuple<T1, T2, T3, T4> tuple, object obj) => obj is ValueTuple<T1, T2, T3, T4> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3, T4>(ValueTuple<T1, T2, T3, T4> tuple, ValueTuple<T1, T2, T3, T4> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(tuple.Item4, other.Item4);
    public static int CompareTo<T1, T2, T3, T4>(ValueTuple<T1, T2, T3, T4> tuple, ValueTuple<T1, T2, T3, T4> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        c = Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
        if (c != 0) return c;
        return Comparer<T4>.Default.Compare(tuple.Item4, other.Item4);
    }
    public static string ToString<T1, T2, T3, T4>(ValueTuple<T1, T2, T3, T4> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ", " + tuple.Item4 + ")";
}

static class System_ValueTuple_5
{
    public static bool Equals<T1, T2, T3, T4, T5>(ValueTuple<T1, T2, T3, T4, T5> tuple, object obj) => obj is ValueTuple<T1, T2, T3, T4, T5> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3, T4, T5>(ValueTuple<T1, T2, T3, T4, T5> tuple, ValueTuple<T1, T2, T3, T4, T5> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(tuple.Item4, other.Item4) && EqualityComparer<T5>.Default.Equals(tuple.Item5, other.Item5);
    public static int CompareTo<T1, T2, T3, T4, T5>(ValueTuple<T1, T2, T3, T4, T5> tuple, ValueTuple<T1, T2, T3, T4, T5> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        c = Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
        if (c != 0) return c;
        c = Comparer<T4>.Default.Compare(tuple.Item4, other.Item4);
        if (c != 0) return c;
        return Comparer<T5>.Default.Compare(tuple.Item5, other.Item5);
    }
    public static string ToString<T1, T2, T3, T4, T5>(ValueTuple<T1, T2, T3, T4, T5> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ", " + tuple.Item4 + ", " + tuple.Item5 + ")";
}

static class System_ValueTuple_6
{
    public static bool Equals<T1, T2, T3, T4, T5, T6>(ValueTuple<T1, T2, T3, T4, T5, T6> tuple, object obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3, T4, T5, T6>(ValueTuple<T1, T2, T3, T4, T5, T6> tuple, ValueTuple<T1, T2, T3, T4, T5, T6> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(tuple.Item4, other.Item4) && EqualityComparer<T5>.Default.Equals(tuple.Item5, other.Item5) && EqualityComparer<T6>.Default.Equals(tuple.Item6, other.Item6);
    public static int CompareTo<T1, T2, T3, T4, T5, T6>(ValueTuple<T1, T2, T3, T4, T5, T6> tuple, ValueTuple<T1, T2, T3, T4, T5, T6> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        c = Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
        if (c != 0) return c;
        c = Comparer<T4>.Default.Compare(tuple.Item4, other.Item4);
        if (c != 0) return c;
        c = Comparer<T5>.Default.Compare(tuple.Item5, other.Item5);
        if (c != 0) return c;
        return Comparer<T6>.Default.Compare(tuple.Item6, other.Item6);
    }
    public static string ToString<T1, T2, T3, T4, T5, T6>(ValueTuple<T1, T2, T3, T4, T5, T6> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ", " + tuple.Item4 + ", " + tuple.Item5 + ", " + tuple.Item6 + ")";
}

static class System_ValueTuple_7
{
    public static bool Equals<T1, T2, T3, T4, T5, T6, T7>(ValueTuple<T1, T2, T3, T4, T5, T6, T7> tuple, object obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3, T4, T5, T6, T7>(ValueTuple<T1, T2, T3, T4, T5, T6, T7> tuple, ValueTuple<T1, T2, T3, T4, T5, T6, T7> other) => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(tuple.Item4, other.Item4) && EqualityComparer<T5>.Default.Equals(tuple.Item5, other.Item5) && EqualityComparer<T6>.Default.Equals(tuple.Item6, other.Item6) && EqualityComparer<T7>.Default.Equals(tuple.Item7, other.Item7);
    public static int CompareTo<T1, T2, T3, T4, T5, T6, T7>(ValueTuple<T1, T2, T3, T4, T5, T6, T7> tuple, ValueTuple<T1, T2, T3, T4, T5, T6, T7> other)
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        c = Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
        if (c != 0) return c;
        c = Comparer<T4>.Default.Compare(tuple.Item4, other.Item4);
        if (c != 0) return c;
        c = Comparer<T5>.Default.Compare(tuple.Item5, other.Item5);
        if (c != 0) return c;
        c = Comparer<T6>.Default.Compare(tuple.Item6, other.Item6);
        if (c != 0) return c;
        return Comparer<T7>.Default.Compare(tuple.Item7, other.Item7);
    }
    public static string ToString<T1, T2, T3, T4, T5, T6, T7>(ValueTuple<T1, T2, T3, T4, T5, T6, T7> tuple) => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ", " + tuple.Item4 + ", " + tuple.Item5 + ", " + tuple.Item6 + ", " + tuple.Item7 + ")";
}

static class System_ValueTuple_8
{
    public static bool Equals<T1, T2, T3, T4, T5, T6, T7, TRest>(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> tuple, object obj) where TRest : struct => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other && Equals(tuple, other);
    public static bool Equals<T1, T2, T3, T4, T5, T6, T7, TRest>(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> tuple, ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other) where TRest : struct => EqualityComparer<T1>.Default.Equals(tuple.Item1, other.Item1) && EqualityComparer<T2>.Default.Equals(tuple.Item2, other.Item2) && EqualityComparer<T3>.Default.Equals(tuple.Item3, other.Item3) && EqualityComparer<T4>.Default.Equals(tuple.Item4, other.Item4) && EqualityComparer<T5>.Default.Equals(tuple.Item5, other.Item5) && EqualityComparer<T6>.Default.Equals(tuple.Item6, other.Item6) && EqualityComparer<T7>.Default.Equals(tuple.Item7, other.Item7) && EqualityComparer<TRest>.Default.Equals(tuple.Rest, other.Rest);
    public static int CompareTo<T1, T2, T3, T4, T5, T6, T7, TRest>(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> tuple, ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other) where TRest : struct
    {
        int c = Comparer<T1>.Default.Compare(tuple.Item1, other.Item1);
        if (c != 0) return c;
        c = Comparer<T2>.Default.Compare(tuple.Item2, other.Item2);
        if (c != 0) return c;
        c = Comparer<T3>.Default.Compare(tuple.Item3, other.Item3);
        if (c != 0) return c;
        c = Comparer<T4>.Default.Compare(tuple.Item4, other.Item4);
        if (c != 0) return c;
        c = Comparer<T5>.Default.Compare(tuple.Item5, other.Item5);
        if (c != 0) return c;
        c = Comparer<T6>.Default.Compare(tuple.Item6, other.Item6);
        if (c != 0) return c;
        c = Comparer<T7>.Default.Compare(tuple.Item7, other.Item7);
        if (c != 0) return c;
        return Comparer<TRest>.Default.Compare(tuple.Rest, other.Rest);
    }
    public static string ToString<T1, T2, T3, T4, T5, T6, T7, TRest>(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> tuple) where TRest : struct => "(" + tuple.Item1 + ", " + tuple.Item2 + ", " + tuple.Item3 + ", " + tuple.Item4 + ", " + tuple.Item5 + ", " + tuple.Item6 + ", " + tuple.Item7 + ", " + (tuple.Rest is System.Runtime.CompilerServices.ITuple ? tuple.Rest.ToString().Substring(1) : tuple.Rest + ")");
}
