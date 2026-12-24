using System;
using System.Collections.Generic;
using System.Numerics;

namespace Conformance;

// Arithmetic on a type parameter. Compiled code writes `a + b` over
// `T : INumber<T>` as the machine's addition once it knows `T`, so every
// operator has to give, on every number and at both ends of its range, what
// the call of the interface member gives. The digests are .NET's.
static partial class Program
{
    static ulong JnMix(ulong h, ulong v) => (h ^ v) * 0x100000001B3 + 0x9E3779B97F4A7C15;

    static ulong JnInts<T>(T[] v) where T : IBinaryInteger<T>, IMinMaxValue<T>
    {
        ulong h = 1469598103934665603;
        T sum = T.Zero, product = T.One;
        for (int i = 0; i < v.Length; i++)
            for (int j = 0; j < v.Length; j++)
            {
                T a = v[i], b = v[j];
                h = JnMix(h, ulong.CreateTruncating(a + b));
                h = JnMix(h, ulong.CreateTruncating(a - b));
                h = JnMix(h, ulong.CreateTruncating(a * b));
                h = JnMix(h, ulong.CreateTruncating((a & b) | (a ^ b)));
                h = JnMix(h, ulong.CreateTruncating(~a));
                h = JnMix(h, ulong.CreateTruncating(-a));
                h = JnMix(h, ulong.CreateTruncating(+a));
                h = JnMix(h, ulong.CreateTruncating(a << j));
                h = JnMix(h, ulong.CreateTruncating(a >> j));
                h = JnMix(h, ulong.CreateTruncating(a >>> (i + 3 * j)));
                int order = (a < b ? 1 : 0) + (a <= b ? 2 : 0) + (a > b ? 4 : 0) + (a >= b ? 8 : 0) + (a == b ? 16 : 0) + (a != b ? 32 : 0);
                bool less = a <= b, zero = T.IsZero(a), negative = T.IsNegative(b);
                h = JnMix(h, (ulong)order + (less ? 64UL : 0) + (zero ? 128UL : 0) + (negative ? 256UL : 0));
                sum += a; product *= b | T.One;
                a++; b--;
                h = JnMix(h, ulong.CreateTruncating(a));
                h = JnMix(h, ulong.CreateTruncating(b));
                try { h = JnMix(h, ulong.CreateTruncating(v[i] / v[j])); }
                catch (DivideByZeroException) { h = JnMix(h, 3); }
                catch (OverflowException) { h = JnMix(h, 4); }
                try { h = JnMix(h, ulong.CreateTruncating(v[i] % v[j])); }
                catch (DivideByZeroException) { h = JnMix(h, 5); }
                catch (OverflowException) { h = JnMix(h, 6); }
                try { h = JnMix(h, ulong.CreateTruncating(checked(v[i] + v[j]))); } catch (OverflowException) { h = JnMix(h, 7); }
                try { h = JnMix(h, ulong.CreateTruncating(checked(v[i] - v[j]))); } catch (OverflowException) { h = JnMix(h, 8); }
                try { h = JnMix(h, ulong.CreateTruncating(checked(v[i] * v[j]))); } catch (OverflowException) { h = JnMix(h, 9); }
            }
        return JnMix(h, ulong.CreateTruncating(sum + product));
    }

    static ulong JnBits<T>(T x) where T : INumber<T> =>
        x != x ? 77 : typeof(T) == typeof(float) ? BitConverter.SingleToUInt32Bits(float.CreateChecked(x)) : BitConverter.DoubleToUInt64Bits(double.CreateChecked(x));

    static ulong JnFloats<T>(T[] v) where T : INumber<T>
    {
        ulong h = 1469598103934665603;
        T sum = T.Zero;
        for (int i = 0; i < v.Length; i++)
            for (int j = 0; j < v.Length; j++)
            {
                T a = v[i], b = v[j];
                h = JnMix(h, JnBits(a + b));
                h = JnMix(h, JnBits(a - b));
                h = JnMix(h, JnBits(a * b));
                h = JnMix(h, JnBits(a / b));
                h = JnMix(h, JnBits(a % b));
                h = JnMix(h, JnBits(-a));
                h = JnMix(h, JnBits(checked(a * b)));
                int order = (a < b ? 1 : 0) + (a <= b ? 2 : 0) + (a > b ? 4 : 0) + (a >= b ? 8 : 0) + (a == b ? 16 : 0) + (a != b ? 32 : 0);
                bool least = a >= b, most = a <= b;
                h = JnMix(h, (ulong)order + (least ? 64UL : 0) + (most ? 128UL : 0));
                a++; b--;
                h = JnMix(h, JnBits(a));
                h = JnMix(h, JnBits(b));
                if (T.IsFinite(v[i])) sum += v[i] * T.CreateChecked(j) / T.CreateChecked(3);
            }
        return JnMix(h, JnBits(sum));
    }

    // Every pair of integer types, and what does not fit.
    static ulong JnConvert<TTo, TFrom>(TFrom[] v) where TTo : INumber<TTo> where TFrom : INumber<TFrom>
    {
        ulong h = 1;
        foreach (TFrom x in v)
        {
            h = JnMix(h, ulong.CreateTruncating(TTo.CreateTruncating(x)));
            h = JnMix(h, ulong.CreateTruncating(TTo.CreateSaturating(x)));
            try { h = JnMix(h, ulong.CreateTruncating(TTo.CreateChecked(x))); } catch (OverflowException) { h = JnMix(h, 11); }
        }
        return h;
    }

    static ulong JnFrom<TFrom>(TFrom[] v) where TFrom : INumber<TFrom>
    {
        ulong h = JnConvert<sbyte, TFrom>(v);
        h = JnMix(h, JnConvert<byte, TFrom>(v)); h = JnMix(h, JnConvert<short, TFrom>(v)); h = JnMix(h, JnConvert<ushort, TFrom>(v));
        h = JnMix(h, JnConvert<char, TFrom>(v)); h = JnMix(h, JnConvert<int, TFrom>(v)); h = JnMix(h, JnConvert<uint, TFrom>(v));
        h = JnMix(h, JnConvert<long, TFrom>(v)); h = JnMix(h, JnConvert<ulong, TFrom>(v)); h = JnMix(h, JnConvert<nint, TFrom>(v));
        h = JnMix(h, JnConvert<nuint, TFrom>(v));
        double d = 0;
        float f = 0;
        foreach (TFrom x in v) { d += double.CreateChecked(x); f += float.CreateChecked(x); }
        return JnMix(JnMix(h, JnBits(d)), JnBits(f));
    }

    static T JnAdd<T>(T a, T b) where T : INumber<T> => a + b;
    static T JnClampedSum<T>(List<T> xs, T most) where T : INumber<T>
    {
        // What a list hands out is a value only the interpreter knows the type of.
        T s = T.Zero;
        for (int i = 0; i < xs.Count; i++) { s += xs[i]; if (s > most) s = most; }
        return s;
    }

    static T JnSum<T>(T[] xs) where T : INumber<T> { T s = T.Zero; foreach (T x in xs) s += x; return s; }

    static void JitNumberChecks()
    {
        CheckStr("numbers sbyte", JnInts(new sbyte[] { 0, 1, -1, 2, 7, -100, sbyte.MinValue, sbyte.MaxValue }).ToString(), "14655840858714325711");
        CheckStr("numbers byte", JnInts(new byte[] { 0, 1, 2, 7, 100, 128, 255 }).ToString(), "17319118333664395640");
        CheckStr("numbers short", JnInts(new short[] { 0, 1, -1, 300, short.MinValue, short.MaxValue }).ToString(), "2621941068586460770");
        CheckStr("numbers ushort", JnInts(new ushort[] { 0, 1, 300, 40000, ushort.MaxValue }).ToString(), "17332958840246789391");
        CheckStr("numbers char", JnInts(new[] { '\0', 'a', '\u8000', char.MaxValue }).ToString(), "5503269496136064029");
        CheckStr("numbers int", JnInts(new[] { 0, 1, -1, 13, 70000, int.MinValue, int.MaxValue }).ToString(), "11321736797281981853");
        CheckStr("numbers uint", JnInts(new uint[] { 0, 1, 13, 70000, 0x80000000, uint.MaxValue }).ToString(), "10242966057744897734");
        CheckStr("numbers long", JnInts(new[] { 0, 1, -1, 13, 1L << 40, long.MinValue, long.MaxValue }).ToString(), "14166684689692195257");
        CheckStr("numbers ulong", JnInts(new ulong[] { 0, 1, 13, 1UL << 40, 1UL << 63, ulong.MaxValue }).ToString(), "4249901426582462317");
        CheckStr("numbers nint", JnInts(new nint[] { 0, 1, -1, 13, -70000, 70000 }).ToString(), "13902928838508675112");
        CheckStr("numbers nuint", JnInts(new nuint[] { 0, 1, 13, 70000, 100000 }).ToString(), "3507881317938527834");
        CheckStr("numbers float", JnFloats(new[] { 0f, -0f, 1, -1.5f, 0.1f, 1e30f, float.MaxValue, float.PositiveInfinity, float.NaN }).ToString(), "989250243352290211");
        CheckStr("numbers double", JnFloats(new[] { 0, -0.0, 1, -1.5, 0.1, 1e300, double.MaxValue, double.NegativeInfinity, double.NaN }).ToString(), "16560331352143176601");

        CheckStr("numbers from sbyte", JnFrom(new sbyte[] { 0, 5, -1, sbyte.MinValue, sbyte.MaxValue }).ToString(), "1949964723850878985");
        CheckStr("numbers from byte", JnFrom(new byte[] { 0, 5, 200, 255 }).ToString(), "17892521923209419203");
        CheckStr("numbers from short", JnFrom(new short[] { 0, 5, -1, 300, short.MinValue, short.MaxValue }).ToString(), "12480419541487647");
        CheckStr("numbers from ushort", JnFrom(new ushort[] { 0, 5, 300, 65535 }).ToString(), "7748534869522830443");
        CheckStr("numbers from char", JnFrom(new[] { 'a', '\uFFFF' }).ToString(), "13457823135189214059");
        CheckStr("numbers from int", JnFrom(new[] { 0, 5, -1, 300, 70000, int.MinValue, int.MaxValue }).ToString(), "3387953658316610593");
        CheckStr("numbers from uint", JnFrom(new uint[] { 0, 5, 300, 70000, 0x80000000, uint.MaxValue }).ToString(), "14120874592568514969");
        CheckStr("numbers from long", JnFrom(new[] { 0, 5, -1, 300, 1L << 33, long.MinValue, long.MaxValue }).ToString(), "17336763047645505426");
        CheckStr("numbers from ulong", JnFrom(new ulong[] { 0, 5, 300, 1UL << 33, 1UL << 63, ulong.MaxValue }).ToString(), "4513215904568823335");
        CheckStr("numbers from nint", JnFrom(new nint[] { 0, 5, -1, 70000 }).ToString(), "12437163838925733391");
        CheckStr("numbers from nuint", JnFrom(new nuint[] { 0, 5, 300, 70000 }).ToString(), "11631734298480672740");
        CheckStr("numbers from double", JnFrom(new[] { 0, 1.9, -1.9, 127, 128, 1e5, -1e5, 3e9 }).ToString(), "12631103441258905103");

        int total = 0;
        for (int i = 0; i < 500; i++) total = JnAdd(total, i);
        long wide = 0;
        for (int i = 0; i < 500; i++) wide = JnAdd(wide, (long)i << 30);
        byte small = 250;
        for (int i = 0; i < 9; i++) small = JnAdd(small, (byte)i);
        CheckStr("numbers inlined", total + " " + wide + " " + small, "124750 133949292544000 30");
        var list = new List<int>();
        for (int i = 0; i < 300; i++) list.Add(i);
        CheckStr("numbers of a list", JnClampedSum(list, 40000) + " " + JnClampedSum(new List<double> { 0.5, 2, 9 }, 10.0) + " " + JnClampedSum(new List<decimal> { 0.5m, 2, 9 }, 100), "40000 10 11.5");
        var many = new int[1000];
        for (int i = 0; i < many.Length; i++) many[i] = i * i;
        // Made by `conv.i`, not read from an array.
        nint near = 5, far = -3;
        nuint up = 7;
        CheckStr("numbers native", JnAdd(near, far) + " " + JnAdd(near, near) + " " + JnAdd(up, up) + " " + (near + far), "2 10 14 2");
        CheckStr("numbers summed", JnSum(many) + " " + JnSum(new[] { 1.5m, 2.5m }) + " " + JnSum(new Int128[] { 3, 4 }), "332833500 4.0 7");
    }
}
