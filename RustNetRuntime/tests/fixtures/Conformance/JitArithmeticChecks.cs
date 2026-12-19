using System;

namespace Conformance;

// Integer arithmetic as compiled code does it: every method is called past
// the JIT's threshold first, so the checks see the compiled answer. `int`s
// wrap at 32 bits, shifts take the count modulo 32, `>>>` shifts the 32-bit
// pattern, and division by zero / MinValue by -1 throw rather than fault.
static partial class Program
{
    static bool JaOver(int a) { int b = a + 1; return b < 0; }
    static int JaMul(int a, int b) { int c = a * b; return c >> 1; }
    static uint JaUShr(int a) => (uint)a >> 1;
    static int JaShl(int a, int n) => a << n;
    static long JaWide(long a) => a * 3 + 1;
    static int JaHash(int s, int c) { int h = s; h = h * 31 + c; h ^= h >> 7; return h; }
    static int JaNeg(int a) { int b = -a; return b; }
    static int JaDiv(int a, int b) => a / b;
    static int JaRem(int a, int b) => a % b;
    static long JaLDiv(long a, long b) => a / b;
    static int JaFib(int n) => n < 2 ? n : JaFib(n - 1) + JaFib(n - 2);
    static int JaGcd(int a, int b) => b == 0 ? a : JaGcd(b, a % b);
    static int JaSquare(int x) => x * x;
    static int JaSumSquares(int n) { int s = 0; for (int i = 1; i <= n; i++) s += JaSquare(i); return s; }
    static bool JaEven(int n) => n == 0 || JaOdd(n - 1);
    static bool JaOdd(int n) => n != 0 && JaEven(n - 1);
    static int JaDeep(int n) => n == 0 ? 0 : 1 + JaDeep(n - 1);

    static void JitArithmeticChecks()
    {
        bool o = false; int m = 0; uint u = 0; int s = 0; long w = 0; int h = 0; int ng = 0; int d = 0;
        for (int k = 0; k < 80; k++)
        {
            o = JaOver(int.MaxValue); m = JaMul(0x40000000, 4); u = JaUShr(-2); s = JaShl(1, 33);
            w = JaWide(3000000000L); h = JaHash(h, k); ng = JaNeg(int.MinValue); d += JaDiv(100, k + 1) + JaRem(k, 7);
            JaLDiv(k, 3); JaFib(5); JaGcd(k + 1, 6); JaSumSquares(3); JaEven(4); JaDeep(3);
        }
        Check("JIT int: overflow wraps", o);
        Check("JIT int: product wraps", m == 0);
        Check("JIT int: unsigned shift of a negative int", u == 2147483647u);
        Check("JIT int: shift count modulo 32", s == 2);
        Check("JIT long: wide arithmetic", w == 9000000001L);
        CheckEq("JIT int: hash", h, JaHashReference());
        Check("JIT int: -MinValue", ng == int.MinValue);
        CheckEq("JIT int: division and remainder", d, JaDivReference());
        bool threw = false;
        try { JaDiv(1, 0); } catch (DivideByZeroException) { threw = true; }
        Check("JIT: int division by zero throws", threw);
        threw = false;
        try { JaRem(5, 0); } catch (DivideByZeroException) { threw = true; }
        Check("JIT: remainder by zero throws", threw);
        threw = false;
        try { JaDiv(int.MinValue, -1); } catch (OverflowException) { threw = true; }
        Check("JIT: int.MinValue / -1 throws OverflowException", threw);
        threw = false;
        try { JaLDiv(long.MinValue, -1); } catch (OverflowException) { threw = true; }
        Check("JIT: long.MinValue / -1 throws OverflowException", threw);
        Check("JIT: -7 / 2 truncates", JaDiv(-7, 2) == -3 && JaRem(-7, 2) == -1);
        CheckEq("JIT: recursion (fib)", JaFib(22), 17711);
        Check("JIT: recursion (gcd)", JaGcd(1071, 462) == 21);
        CheckEq("JIT: a call to another method", JaSumSquares(100), 338350);
        Check("JIT: mutual recursion", JaEven(300) && !JaEven(301) && JaOdd(201));
        CheckEq("JIT: recursion 2000 deep", JaDeep(2000), 2000);
    }

    static int JaHashReference()
    {
        int h = 0;
        for (int k = 0; k < 80; k++) { unchecked { h = h * 31 + k; h ^= h >> 7; } }
        return h;
    }

    static int JaDivReference()
    {
        int d = 0;
        for (int k = 0; k < 80; k++) d += 100 / (k + 1) + k % 7;
        return d;
    }
}
