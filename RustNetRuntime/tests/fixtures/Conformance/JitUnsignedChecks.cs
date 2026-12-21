using System;

namespace Conformance;

// Unsigned arithmetic and arrays of every integer element, as compiled code
// does them. Each method is called past the JIT's threshold before the answer
// is read. Compiled code keeps a `uint` sign-extended like any `int32`, so
// the operations that tell the two apart -- division, remainder, widening to
// `ulong`, narrowing to 8 or 16 bits, element loads -- are the ones checked.
static partial class Program
{
    static uint JuDiv(uint a, uint b) => a / b;
    static uint JuRem(uint a, uint b) => a % b;
    static ulong JuLDiv(ulong a, ulong b) => a / b;
    static ulong JuLRem(ulong a, ulong b) => a % b;
    static ulong JuWiden(uint a) => a;
    static ulong JuWideMul(uint a, uint b) => (ulong)a * b;
    static bool JuGreater(uint a, uint b) => a > b;
    static int JuSByte(int x) => (sbyte)x;
    static int JuByte(int x) => (byte)x;
    static int JuShort(int x) => (short)x;
    static int JuUShort(int x) => (ushort)x;
    static uint JuMix(uint h, uint c) { h ^= c; h *= 16777619u; return h; }

    static int JuSumSBytes(sbyte[] a) { int s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static int JuSumBytes(byte[] a) { int s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static int JuSumShorts(short[] a) { int s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static int JuSumUShorts(ushort[] a) { int s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static int JuSumChars(char[] a) { int s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static ulong JuSumUInts(uint[] a) { ulong s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static long JuSumLongs(long[] a) { long s = 0; for (int i = 0; i < a.Length; i++) s += a[i]; return s; }
    static ulong JuMaxULong(ulong[] a) { ulong m = 0; for (int i = 0; i < a.Length; i++) if (a[i] > m) m = a[i]; return m; }
    static int JuStoreByte(byte[] a, int i, int v) { a[i] = (byte)v; return a[i]; }
    static int JuStoreSByte(sbyte[] a, int i, int v) { a[i] = (sbyte)v; return a[i]; }
    static int JuStoreShort(short[] a, int i, int v) { a[i] = (short)v; return a[i]; }
    static long JuStoreLong(long[] a, int i, long v) { a[i] = v; return a[i]; }
    static int JuAt(byte[] a, long i) => a[i];

    // `ldelema` + `ldind`/`stind`: a tuple swap and compound assignment.
    static void JuSwap(int[] a, int i, int j) => (a[i], a[j]) = (a[j], a[i]);
    static void JuAddTo(long[] a, int i, long v) => a[i] += v;
    static void JuBump(byte[] a, int i) => a[i]++;
    static void JuShift(ushort[] a, int i) => a[i] <<= 1;

    // Arrays made in compiled code, of each new element kind.
    static int JuMakeBytes(int n)
    {
        var a = new byte[n];
        for (int i = 0; i < n; i++) a[i] = (byte)(i * 37);
        int s = 0;
        for (int i = 0; i < n; i++) s += a[i];
        return s;
    }
    static long JuMakeLongs(int n)
    {
        var a = new long[n];
        for (int i = 0; i < n; i++) a[i] = (long)i * 3000000000L;
        long s = 0;
        for (int i = 0; i < n; i++) s += a[i];
        return s;
    }
    static int JuMakeUShorts(int n)
    {
        var a = new ushort[n];
        for (int i = 0; i < n; i++) a[i] = (ushort)(65535 - i);
        int s = 0;
        for (int i = 0; i < n; i++) s += a[i];
        return s;
    }

    static void JuSort(uint[] a)
    {
        for (int i = 1; i < a.Length; i++)
        {
            uint v = a[i];
            int j = i - 1;
            while (j >= 0 && a[j] > v) { a[j + 1] = a[j]; j--; }
            a[j + 1] = v;
        }
    }

    static void JitUnsignedChecks()
    {
        uint d = 0, r = 0, mix = 2166136261u; ulong ld = 0, lr = 0, wi = 0, wm = 0; bool gt = false;
        int sb = 0, by = 0, sh = 0, us = 0, sh2 = 0, us2 = 0;
        for (int k = 0; k < 40; k++)
        {
            d = JuDiv(0xFFFFFFFFu, 3); r = JuRem(0xFFFFFFFFu, 10);
            ld = JuLDiv(ulong.MaxValue, 7); lr = JuLRem(ulong.MaxValue, 7);
            wi = JuWiden(0x80000000u); wm = JuWideMul(0xFFFFFFFFu, 0xFFFFFFFFu); gt = JuGreater(0x80000000u, 1);
            sb = JuSByte(0x12345FF); by = JuByte(0x12345FF); sh = JuShort(0x12345FF); us = JuUShort(0x12345FF);
            sh2 = JuShort(0x18000); us2 = JuUShort(0x18000);
            mix = JuMix(mix, (uint)k);
        }
        CheckEq("JIT uint: division with the top bit set", (int)d, 1431655765);
        CheckEq("JIT uint: remainder with the top bit set", (int)r, 5);
        Check("JIT ulong: division", ld == 2635249153387078802UL);
        Check("JIT ulong: remainder", lr == 1UL);
        Check("JIT uint: widening zero-extends", wi == 2147483648UL);
        Check("JIT uint: widened product", wm == 18446744065119617025UL);
        Check("JIT uint: unsigned compare", gt);
        CheckEq("JIT conv.i1", sb, -1);
        CheckEq("JIT conv.u1", by, 255);
        CheckEq("JIT conv.i2", sh, 17919);
        CheckEq("JIT conv.u2", us, 17919);
        CheckEq("JIT conv.i2 negative", sh2, -32768);
        CheckEq("JIT conv.u2 high", us2, 32768);
        Check("JIT uint: FNV mixing", mix == JuMixReference());

        bool threw = false;
        try { JuDiv(1, 0); } catch (DivideByZeroException) { threw = true; }
        Check("JIT: uint division by zero throws", threw);
        threw = false;
        try { JuLRem(1, 0); } catch (DivideByZeroException) { threw = true; }
        Check("JIT: ulong remainder by zero throws", threw);

        var sbytes = new sbyte[] { -1, -128, 127 };
        var bytes = new byte[] { 255, 128 };
        var shorts = new short[] { -1, -32768 };
        var ushorts = new ushort[] { 65535, 1 };
        var chars = new[] { 'A', 'z' };
        var uints = new uint[] { 0xFFFFFFFFu, 1 };
        var longs = new long[] { long.MinValue, 1 };
        var ulongs = new ulong[] { 1, ulong.MaxValue, 5 };
        int ssb = 0, sby = 0, ssh = 0, sus = 0, sch = 0, sto = 0, sts = 0, stsh = 0, at = 0;
        ulong sui = 0, mul = 0; long slo = 0, stl = 0;
        for (int k = 0; k < 40; k++)
        {
            ssb = JuSumSBytes(sbytes); sby = JuSumBytes(bytes); ssh = JuSumShorts(shorts);
            sus = JuSumUShorts(ushorts); sch = JuSumChars(chars); sui = JuSumUInts(uints);
            slo = JuSumLongs(longs); mul = JuMaxULong(ulongs);
            sto = JuStoreByte(new byte[2], 1, 300); sts = JuStoreSByte(new sbyte[1], 0, 200);
            stsh = JuStoreShort(new short[1], 0, 40000); stl = JuStoreLong(new long[3], 2, -5000000000L);
            at = JuAt(bytes, 1L);
        }
        CheckEq("JIT sbyte[] elements sign-extend", ssb, -2);
        CheckEq("JIT byte[] elements zero-extend", sby, 383);
        CheckEq("JIT short[] elements", ssh, -32769);
        CheckEq("JIT ushort[] elements", sus, 65536);
        CheckEq("JIT char[] elements", sch, 187);
        Check("JIT uint[] elements", sui == 4294967296UL);
        Check("JIT long[] elements", slo == long.MinValue + 1);
        Check("JIT ulong[] elements compare unsigned", mul == ulong.MaxValue);
        CheckEq("JIT byte store truncates", sto, 44);
        CheckEq("JIT sbyte store truncates", sts, -56);
        CheckEq("JIT short store truncates", stsh, -25536);
        Check("JIT long store", stl == -5000000000L);
        CheckEq("JIT long index", at, 128);

        threw = false;
        try { JuSumBytes(null!); } catch (NullReferenceException) { threw = true; }
        Check("JIT: a null byte[] throws", threw);
        threw = false;
        try { JuStoreLong(new long[2], 2, 1); } catch (IndexOutOfRangeException) { threw = true; }
        Check("JIT: long[] index past the end throws", threw);
        threw = false;
        try { JuAt(bytes, -1L); } catch (IndexOutOfRangeException) { threw = true; }
        Check("JIT: negative byte[] index throws", threw);

        var swap = new[] { 1, 2, 3 };
        var acc = new long[] { 10, 20 };
        var bump = new byte[] { 254, 0 };
        var shift = new ushort[] { 0x4001 };
        for (int k = 0; k < 40; k++)
        {
            JuSwap(swap, 0, 2);
            JuAddTo(acc, 1, 3000000000L);
            JuBump(bump, 0);
        }
        JuShift(shift, 0);
        Check("JIT ldelema: tuple swap", swap[0] == 1 && swap[1] == 2 && swap[2] == 3);
        Check("JIT ldelema: long compound add", acc[1] == 20 + 40 * 3000000000L && acc[0] == 10);
        CheckEq("JIT ldelema: byte increment wraps", bump[0], (254 + 40) & 0xFF);
        CheckEq("JIT ldelema: ushort shift", shift[0], 0x8002);
        threw = false;
        try { JuSwap(swap, 0, 3); } catch (IndexOutOfRangeException) { threw = true; }
        Check("JIT ldelema: index past the end throws", threw);
        Check("JIT ldelema: a failed swap leaves the array", swap[0] == 1 && swap[2] == 3);

        int mb = 0, mu = 0; long ml = 0;
        for (int k = 0; k < 40; k++) { mb = JuMakeBytes(300); ml = JuMakeLongs(50); mu = JuMakeUShorts(100); }
        CheckEq("JIT newarr byte", mb, JuMakeBytesReference(300));
        Check("JIT newarr long", ml == 1225L * 3000000000L);
        CheckEq("JIT newarr ushort", mu, 100 * 65535 - 4950);

        var sorted = new uint[] { 0x80000000u, 3, 0xFFFFFFFFu, 0, 7 };
        JuSort(sorted);
        Check("JIT uint[] sort is unsigned",
            sorted[0] == 0 && sorted[1] == 3 && sorted[2] == 7 && sorted[3] == 0x80000000u && sorted[4] == 0xFFFFFFFFu);
    }

    // The same computations written so no compiled method reaches them.
    static uint JuMixReference()
    {
        uint h = 2166136261u;
        for (int k = 0; k < 40; k++) unchecked { h = (h ^ (uint)k) * 16777619u; }
        return h;
    }

    static int JuMakeBytesReference(int n)
    {
        int s = 0;
        for (int i = 0; i < n; i++) s += (i * 37) & 0xFF;
        return s;
    }
}
