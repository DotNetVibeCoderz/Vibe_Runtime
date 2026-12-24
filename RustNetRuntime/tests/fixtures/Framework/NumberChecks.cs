// Numbers: INumber<T> and its family on every type, one of a program's own
// among them, and what each style lets a parser read.
namespace Checked
{

static class NumberChecks
{
    public static void Run()
    {
        Printed.Compare("numbers by their interface", Generic.Passage.Body, """
            B A1
            B C1
            R C1
            B C1
            H Int32 True
            S2 V 7 / S W 3
            6 3.75 3.5 1000000000000000000000000000001 11 12c
            3 3.3333333333333333333333333333 7c 1.5
            9 6.25 2.25 81 16 16c 4
            12 1.50 6f9619ff-8b86-d011-b42d-00c04fc964ff 2024 42c x 01:02:03 q -5 123456789012345678901234567890
            2.5 33c <1; 2> 7 1.25
            5 255 OverflowException: Arithmetic operation resulted in an overflow. -3 8 18446744073709551615 6 6 6 2c 1.5 5 OverflowException: Value was either too large or too small for an Int32. 9223372036854775807 16777216 9
            True False True True True True True False
            5 5 5
            True 21 IAdditionOperators`3,IAdditiveIdentity`2,IComparable,IComparable`1,IComparisonOperators`3,IConvertible
            1,234: FormatException: The input string '1,234' was not in a correct format. | 1234 | 1234 | 1234 | FormatException: The input string '1,234' was not in a correct format. | 1234 | 1234
             12 : 12 | 12 | 12 | 12 | 12 | 12 | 12
            (5): FormatException: The input string '(5)' was not in a correct format. | -5 | FormatException: The input string '(5)' was not in a correct format. | FormatException: The input string '(5)' was not in a correct format. | FormatException: The input string '(5)' was not in a correct format. | -5 | -5
            1e3: FormatException: The input string '1e3' was not in a correct format. | 1000 | 1000 | FormatException: The input string '1e3' was not in a correct format. | OverflowException: Value was either too large or too small for an unsigned byte. | 1000 | 1000
            12-: FormatException: The input string '12-' was not in a correct format. | -12 | FormatException: The input string '12-' was not in a correct format. | -12 | FormatException: The input string '12-' was not in a correct format. | -12 | -12
            0x1F: FormatException: The input string '0x1F' was not in a correct format. | FormatException: The input string '0x1F' was not in a correct format. | FormatException: The input string '0x1F' was not in a correct format. | FormatException: The input string '0x1F' was not in a correct format. | FormatException: The input string '0x1F' was not in a correct format. | FormatException: The value could not be parsed. | FormatException: The input string '0x1F' was not in a correct format.
            1.0: FormatException: The input string '1.0' was not in a correct format. | 1 | 1 | 1.0 | 1 | 1 | 1
            1.5: FormatException: The input string '1.5' was not in a correct format. | OverflowException: Value was either too large or too small for an Int32. | 1.5 | 1.5 | OverflowException: Value was either too large or too small for an unsigned byte. | FormatException: The value could not be parsed. | OverflowException: Value was either too large or too small for an Int128.
            : FormatException: The input string '' was not in a correct format. | FormatException: The input string '' was not in a correct format. | FormatException: The input string '' was not in a correct format. | FormatException: The input string '' was not in a correct format. | FormatException: The input string '' was not in a correct format. | FormatException: The value could not be parsed. | FormatException: The input string '' was not in a correct format.
            999999999999: OverflowException: Value was either too large or too small for an Int32. | OverflowException: Value was either too large or too small for an Int32. | 999999999999 | 999999999999 | OverflowException: Value was either too large or too small for an unsigned byte. | 999999999999 | 999999999999
            -0: 0 | 0 | -0 | 0 | 0 | 0 | 0
            +7: 7 | 7 | 7 | 7 | 7 | 7 | 7
            1 2: FormatException: The input string '1 2' was not in a correct format. | FormatException: The input string '1 2' was not in a correct format. | FormatException: The input string '1 2' was not in a correct format. | FormatException: The input string '1 2' was not in a correct format. | FormatException: The input string '1 2' was not in a correct format. | FormatException: The value could not be parsed. | FormatException: The input string '1 2' was not in a correct format.
            $5: FormatException: The input string '$5' was not in a correct format. | FormatException: The input string '$5' was not in a correct format. | FormatException: The input string '$5' was not in a correct format. | FormatException: The input string '$5' was not in a correct format. | FormatException: The input string '$5' was not in a correct format. | FormatException: The value could not be parsed. | FormatException: The input string '$5' was not in a correct format.
            70: 7 | 7 | 7 | 7 | 7 | 7 | 7
            FormatException: The input string '300x' was not in a correct format. OverflowException: Value was either too large or too small for an unsigned byte. 15 0 18446744073709551615 1.10 44 0.1 0
            ArgumentException: An undefined NumberStyles value is being used. (Parameter 'style') | ArgumentException: With the AllowHexSpecifier or AllowBinarySpecifier bit set in the enum bit field, the only other valid bits that can be combined into the enum value must be AllowLeadingWhite and AllowTrailingWhite. (Parameter 'style') | ArgumentException: The number styles AllowHexSpecifier and AllowBinarySpecifier are not supported on floating point data types. (Parameter 'style') | ArgumentNullException: Value cannot be null. (Parameter 's') | FormatException: The input string '1_0' was not in a correct format.
            1234.5 1234.50 1234 5.00 False 0 NaN -Infinity
            """);
        Printed.Compare("whole numbers of any length", Whole.Passage.Body, """
            half Infinity
            half2 100
            i128 -1267650600228229401496703205381
            u128 1267650600228229401496703205381
            u128- OverflowException: Value was either too large or too small for a UInt128.
            i128 over OverflowException: Value was either too large or too small for an Int128.
            from 12 -9 340282366920938463463374607431768211455 97 -3 3 5
            complex OverflowException: Arithmetic operation resulted in an overflow.
            char b
            char over OverflowException: Arithmetic operation resulted in an overflow.
            nint OverflowException: Value was either too large or too small for an Int64.
            nuint 7
            cmp True True False 1 True True True
            clamp 10 5 -5 True True
            clamp bad ArgumentException: '5' cannot be greater than 2.
            bytes True 13 05000000000000000000000010 False 0
            format True -1267650600228229401496703205381 False0
            parse 12 False0 -1 255 -3 5 1000000 1500 -1
            mul 340282366920938463463374607431768211448 7 -2 -170141183460469231731687303715884105728 -4 -170141183460469231731687303715884105721
            half ops 7 9 2 3 5
            half neg OverflowException: Arithmetic operation resulted in an overflow.
            div 56713727820156410577229101238628035242 100000002004087734272
            divmin OverflowException: Arithmetic operation resulted in an overflow.
            ulp OverflowException: Arithmetic operation resulted in an overflow.
            long0 473274
            long1 732721
            long2 327170
            """);
        Printed.Compare("written to a span", Shown.Passage.Body, """
            make 5 5 5
            BigInteger Half Int128 Int32 conv 5 5 5 5
            BigInteger Half Int128 Int32 conv2 5 5 5 5
            a 7
            b 9
            c 2
            d 3
            e 5
            inf -Infinity Infinity NaN
            inf2 -Infinity
            inf3 Infinity
            inf4 Infinity Infinity -Infinity
            byte OverflowException: Value was either too large or too small for an Int32.
            sbyte OverflowException: Arithmetic operation resulted in an overflow.
            short OverflowException: Value was either too large or too small for an Int32.
            ushort OverflowException: Arithmetic operation resulted in an overflow.
            uint OverflowException: Value was either too large or too small for a UInt32.
            long OverflowException: Value was either too large or too small for an Int64.
            ulong OverflowException: Value was either too large or too small for a UInt64.
            nint OverflowException: Value was either too large or too small for an Int64.
            nuint OverflowException: Value was either too large or too small for a UInt64.
            char OverflowException: Value was either too large or too small for an Int32.
            char2 OverflowException: Arithmetic operation resulted in an overflow.
            dec OverflowException: Value was either too large or too small for a Decimal.
            Int32 5 5
            Double 2.5 2.5
            Char c c
            Decimal 7 7
            Guid 00000000-0000-0000-0000-000000000000 00000000-0000-0000-0000-000000000000
            DateTime 01/02/2024 00:00:00 01/02/2024 00:00:00
            TimeSpan 00:00:05 00:00:05
            DateOnly 01/02/2024 01/02/2024
            TimeOnly 01:02 01:02
            DateTimeOffset 01/01/1970 00:00:00 +00:00 01/01/1970 00:00:00 +00:00
            Version 1.2 1.2
            Rune x x
            Half 1 1
            Int128 3 3
            BigInteger 4 4
            Complex <1; 2> <1; 2>
            Boolean no
            DayOfWeek Friday no8
            String no
            """);
    }
}

namespace Generic
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Numerics;

    static class Passage
    {
        internal static void Body()
        {
            foreach (IA a in new IA[] { new P(), new Q(), new R(), default(S) }) Printed.Say(a.N() + " " + a.M(1));
            IG<List<int>> g = new U<int>(); Printed.Say(g.Name() + " " + (g.Id(null) == null));
            Printed.Say(Tag<V>() + " / " + Tag<W>());
            Printed.Say(Sum(new[] { 1, 2, 3 }) + " " + Sum(new[] { 1.5m, 2.25m }) + " " + Sum(new[] { (Half)1.5, (Half)2 }) + " " + Sum(new BigInteger[] { 1, BigInteger.Pow(10, 30) }) + " " + Sum(new Int128[] { 5, 6 }) + " " + Sum(new[] { Cents.Of(5), Cents.Of(7) }));
            Printed.Say(Mean(new[] { 1, 2, 6 }) + " " + Mean(new[] { 1m, 2m, 7m }) + " " + Mean(new[] { Cents.Of(5), Cents.Of(9) }) + " " + Mean(new[] { 1f, 2f }));
            Printed.Say(Poly(3) + " " + Poly(2.5) + " " + Poly(1.5m) + " " + Poly((Int128)9) + " " + Poly((BigInteger)4) + " " + Poly(Cents.Of(4)) + " " + Poly((Half)2));
            Printed.Say(Read<int>("12") + " " + Read<decimal>("1.50") + " " + Read<Guid>("6f9619ff-8b86-d011-b42d-00c04fc964ff") + " " + Read<DateTime>("2024-02-03").Year + " " + Read<Cents>("42") + " " + Read<string>("x") + " " + Read<TimeSpan>("1:02:03") + " " + Read<char>("q") + " " + Read<Int128>("-5") + " " + Read<BigInteger>("123456789012345678901234567890"));
            Printed.Say(Utf<double>("2.5"u8) + " " + Utf<Cents>("33"u8) + " " + Utf<Complex>("<1; 2>"u8) + " " + Utf<int>("7"u8) + " " + Utf<decimal>("1.25"u8));
            Printed.Say(int.CreateChecked(Cents.Of(5)) + " " + byte.CreateSaturating(Cents.Of(500)) + " " + Try(() => sbyte.CreateChecked(Cents.Of(500))) + " " + double.CreateChecked(Cents.Of(-3)) + " " + decimal.CreateChecked(Cents.Of(8)) + " " + ulong.CreateTruncating(Cents.Of(-1)) + " " + Try(() => BigInteger.CreateChecked(Cents.Of(6))) + " " + Try(() => Int128.CreateChecked(Cents.Of(6))) + " " + Try(() => Half.CreateChecked(Cents.Of(6))) + " " + Cents.CreateFrom(2.9) + " " + float.CreateChecked((Half)1.5) + " " + int.CreateTruncating((Int128)5) + " " + Try(() => int.CreateChecked(BigInteger.Pow(2, 40))) + " " + long.CreateSaturating(BigInteger.Pow(2, 70)) + " " + float.CreateChecked(16777217L) + " " + nint.CreateChecked((Half)9.5));
            object five = 5, one = Cents.One, big = BigInteger.One, dec = 1m, str = "";
            Printed.Say((five is INumber<int>) + " " + (five is INumber<long>) + " " + (one is INumber<Cents>) + " " + (big is IBinaryInteger<BigInteger>) + " " + (dec is IFloatingPoint<decimal>) + " " + (str is IParsable<string>) + " " + (one is IFormattable) + " " + (str is INumber<double>));
            Printed.Say(Hypot(3.0, 4.0) + " " + Hypot(3f, 4f) + " " + Hypot((Half)3, (Half)4));
            Printed.Say(typeof(INumber<int>).IsAssignableFrom(typeof(int)) + " " + typeof(int).GetInterfaces().Count(i => i.Namespace == "System.Numerics") + " " + string.Join(",", typeof(decimal).GetInterfaces().Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal).Take(6)));
            foreach (var t in new[] { "1,234", " 12 ", "(5)", "1e3", "12-", "0x1F", "1.0", "1.5", "", "999999999999", "-0", "+7", "1 2", "$5", "7\0" })
                Printed.Say(t.Replace("\0", "0") + ": " + Try(() => int.Parse(t)) + " | " + Try(() => int.Parse(t, NumberStyles.Any)) + " | " + Try(() => double.Parse(t)) + " | " + Try(() => decimal.Parse(t)) + " | " + Try(() => byte.Parse(t, NumberStyles.Float)) + " | " + Try(() => BigInteger.Parse(t, NumberStyles.Any)) + " | " + Try(() => Int128.Parse(t, NumberStyles.Any)));
            Printed.Say(Try(() => Convert.ToInt32("300x")) + " " + Try(() => Convert.ToByte("300")) + " " + Try(() => Convert.ToDouble("1,5")) + " " + Try(() => Convert.ToInt64((string)null)) + " " + Try(() => Convert.ToUInt64("18446744073709551615")) + " " + Try(() => Convert.ToDecimal("1.10")) + " " + Try(() => Convert.ToInt32((object)"44")) + " " + Try(() => Convert.ToSingle("0.1")) + " " + Try(() => Convert.ToInt16(null, CultureInfo.InvariantCulture)));
            Printed.Say(Try(() => int.Parse("1", (NumberStyles)4096)) + " | " + Try(() => int.Parse("1", NumberStyles.HexNumber | NumberStyles.AllowThousands)) + " | " + Try(() => double.Parse("1", NumberStyles.HexNumber)) + " | " + Try(() => int.Parse(null)) + " | " + Try(() => int.Parse("1_0")));
            var de = new CultureInfo("de-DE"); var fr = new CultureInfo("fr-FR"); var id = new CultureInfo("id-ID");
            Printed.Say(double.Parse("1.234,5", de) + " " + decimal.Parse("1 234,50", fr) + " " + int.Parse("1.234", NumberStyles.AllowThousands, id) + " " + decimal.Parse("5,00 €", NumberStyles.Currency, de) + " " + double.TryParse("1.5", NumberStyles.Float, de, out var z) + " " + z + " " + double.Parse("NaN", de) + " " + Try(() => double.Parse("-∞", de)));
            static T Sum<T>(IEnumerable<T> xs) where T : INumber<T> { T s = T.Zero; foreach (var x in xs) s += x; return s; }
            static T Mean<T>(T[] xs) where T : INumber<T> => Sum(xs) / T.CreateChecked(xs.Length);
            static T Poly<T>(T x) where T : INumber<T> => checked(x * x - T.One) + T.Clamp(x, T.Zero, T.One) + T.Max(x, T.One) + T.CopySign(x, -T.One);
            static T Read<T>(string s) where T : IParsable<T> => T.Parse(s, CultureInfo.InvariantCulture);
            static T Utf<T>(ReadOnlySpan<byte> s) where T : INumberBase<T> => T.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
            static string Tag<T>() where T : IS<T> => T.Tag() + " " + T.Size();
            static bool Is<T>(object o) => o is T;
            static double Hypot<T>(T a, T b) where T : IRootFunctions<T> => double.CreateChecked(T.Hypot(a, b));
            static string Try(Func<object> f) { try { return "" + f(); } catch (Exception e) { return e.GetType().Name + ": " + e.Message; } }
        }
    }

    interface IA { string N() => "A"; string M(int x) => "A" + x; }
    interface IB : IA { string IA.N() => "B"; }
    interface IC : IB { string IA.M(int x) => "C" + x; }
    class P : IB { }
    class Q : IC { }
    class R : IC, IA { public string N() => "R"; }
    struct S : IC { }
    interface IG<T> { string Name() => "G " + typeof(T).Name; T Id(T t) => t; }
    interface IH<T> : IG<List<T>> { string IG<List<T>>.Name() => "H " + typeof(T).Name; }
    class U<T> : IH<T> { }
    interface IS<T> where T : IS<T> { static virtual string Tag() => "S " + typeof(T).Name; static abstract int Size(); }
    interface IS2<T> : IS<T> where T : IS2<T> { static string IS<T>.Tag() => "S2 " + typeof(T).Name; static int IS<T>.Size() => 7; }
    struct V : IS2<V> { }
    class W : IS<W> { public static int Size() => 3; }

    readonly struct Cents : INumber<Cents>
    {
        readonly long _v; Cents(long v) => _v = v;
        public static Cents CreateFrom<O>(O v) where O : INumberBase<O> => C<Cents>(v); static T C<T>(object v) where T : INumberBase<T> => T.CreateChecked((double)v);
        public static Cents Of(long v) => new Cents(v);
        public static Cents One => new(1); public static Cents Zero => new(0); public static int Radix => 10;
        public static Cents AdditiveIdentity => Zero; public static Cents MultiplicativeIdentity => One;
        public static Cents Abs(Cents x) => new(Math.Abs(x._v));
        public static bool IsCanonical(Cents x) => true; public static bool IsComplexNumber(Cents x) => false; public static bool IsEvenInteger(Cents x) => x._v % 2 == 0;
        public static bool IsFinite(Cents x) => true; public static bool IsImaginaryNumber(Cents x) => false; public static bool IsInfinity(Cents x) => false; public static bool IsInteger(Cents x) => true;
        public static bool IsNaN(Cents x) => false; public static bool IsNegative(Cents x) => x._v < 0; public static bool IsNegativeInfinity(Cents x) => false; public static bool IsNormal(Cents x) => x._v != 0;
        public static bool IsOddInteger(Cents x) => x._v % 2 != 0; public static bool IsPositive(Cents x) => x._v >= 0; public static bool IsPositiveInfinity(Cents x) => false; public static bool IsRealNumber(Cents x) => true;
        public static bool IsSubnormal(Cents x) => false; public static bool IsZero(Cents x) => x._v == 0;
        public static Cents MaxMagnitude(Cents a, Cents b) => new(long.MaxMagnitude(a._v, b._v)); public static Cents MaxMagnitudeNumber(Cents a, Cents b) => MaxMagnitude(a, b);
        public static Cents MinMagnitude(Cents a, Cents b) => new(long.MinMagnitude(a._v, b._v)); public static Cents MinMagnitudeNumber(Cents a, Cents b) => MinMagnitude(a, b);
        public static Cents Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider p) => new(long.Parse(s, style, p)); public static Cents Parse(string s, NumberStyles style, IFormatProvider p) => new(long.Parse(s, style, p));
        public static Cents Parse(ReadOnlySpan<char> s, IFormatProvider p) => Parse(s, NumberStyles.Integer, p); public static Cents Parse(string s, IFormatProvider p) => Parse(s, NumberStyles.Integer, p);
        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider p, out Cents r) { bool ok = long.TryParse(s, style, p, out long v); r = new(v); return ok; }
        public static bool TryParse(string s, NumberStyles style, IFormatProvider p, out Cents r) { bool ok = long.TryParse(s, style, p, out long v); r = new(v); return ok; }
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider p, out Cents r) => TryParse(s, NumberStyles.Integer, p, out r); public static bool TryParse(string s, IFormatProvider p, out Cents r) => TryParse(s, NumberStyles.Integer, p, out r);
        static bool INumberBase<Cents>.TryConvertFromChecked<O>(O v, out Cents r) { r = new(long.CreateChecked(v)); return true; }
        static bool INumberBase<Cents>.TryConvertFromSaturating<O>(O v, out Cents r) { r = new(long.CreateSaturating(v)); return true; }
        static bool INumberBase<Cents>.TryConvertFromTruncating<O>(O v, out Cents r) { r = new(long.CreateTruncating(v)); return true; }
        static bool INumberBase<Cents>.TryConvertToChecked<O>(Cents v, out O r) { r = O.CreateChecked(v._v); return true; }
        static bool INumberBase<Cents>.TryConvertToSaturating<O>(Cents v, out O r) { r = O.CreateSaturating(v._v); return true; }
        static bool INumberBase<Cents>.TryConvertToTruncating<O>(Cents v, out O r) { r = O.CreateTruncating(v._v); return true; }
        public int CompareTo(object o) => CompareTo((Cents)o); public int CompareTo(Cents o) => _v.CompareTo(o._v); public bool Equals(Cents o) => _v == o._v;
        public override bool Equals(object o) => o is Cents c && Equals(c); public override int GetHashCode() => _v.GetHashCode();
        public string ToString(string f, IFormatProvider p) => _v.ToString(f, p) + "c"; public override string ToString() => _v + "c";
        public bool TryFormat(Span<char> d, out int n, ReadOnlySpan<char> f, IFormatProvider p) { string s = ToString(); n = s.Length; return s.AsSpan().TryCopyTo(d); }
        public static Cents operator +(Cents x) => x; public static Cents operator +(Cents a, Cents b) => new(a._v + b._v); public static Cents operator -(Cents x) => new(-x._v); public static Cents operator -(Cents a, Cents b) => new(a._v - b._v);
        public static Cents operator ++(Cents x) => new(x._v + 1); public static Cents operator --(Cents x) => new(x._v - 1); public static Cents operator *(Cents a, Cents b) => new(a._v * b._v); public static Cents operator /(Cents a, Cents b) => new(a._v / b._v);
        public static Cents operator %(Cents a, Cents b) => new(a._v % b._v); public static bool operator ==(Cents a, Cents b) => a._v == b._v; public static bool operator !=(Cents a, Cents b) => a._v != b._v;
        public static bool operator <(Cents a, Cents b) => a._v < b._v; public static bool operator >(Cents a, Cents b) => a._v > b._v; public static bool operator <=(Cents a, Cents b) => a._v <= b._v; public static bool operator >=(Cents a, Cents b) => a._v >= b._v;
    }
}

namespace Whole
{
    using System;
    using System.Globalization;
    using System.Numerics;

    static class Passage
    {
        internal static void Body()
        {
            BigInteger b = 70000, big = BigInteger.Pow(2, 100) + 5, neg = -big;
            Try("half", () => (Half)b); Try("half2", () => (Half)(BigInteger)100); Try("i128", () => (Int128)neg); Try("u128", () => (UInt128)big); Try("u128-", () => (UInt128)neg); Try("i128 over", () => (Int128)BigInteger.Pow(2, 127));
            Try("from", () => (BigInteger)(Half)12.7 + " " + (BigInteger)(Int128)(-9) + " " + (BigInteger)UInt128.MaxValue + " " + (BigInteger)'a' + " " + (BigInteger)(nint)(-3) + " " + (BigInteger)(nuint)3 + " " + (BigInteger)new Complex(5.5, 0));
            Try("complex", () => (BigInteger)new Complex(5.5, 1)); Try("char", () => (char)(BigInteger)98); Try("char over", () => (char)(BigInteger)70000); Try("nint", () => (nint)big); Try("nuint", () => (nuint)(BigInteger)7);
            Try("cmp", () => (b == 70000UL) + " " + (5UL < b) + " " + (b >= 70001UL) + " " + b.CompareTo(1UL) + " " + b.Equals(70000UL) + " " + (ulong.MaxValue < big) + " " + (neg != 0UL));
            Try("clamp", () => BigInteger.Clamp(big, 0, 10) + " " + BigInteger.MaxMagnitude(-5, 5) + " " + BigInteger.MinMagnitude(-5, 5) + " " + BigInteger.IsEvenInteger(4) + " " + BigInteger.IsOddInteger(-3)); Try("clamp bad", () => BigInteger.Clamp(1, 5, 2));
            Try("bytes", () => { var s = new byte[20]; bool ok = big.TryWriteBytes(s, out int n); return ok + " " + n + " " + Convert.ToHexString(s, 0, n) + " " + big.TryWriteBytes(new byte[2], out n) + " " + n; });
            Try("format", () => { var s = new char[40]; bool ok = neg.TryFormat(s, out int n); return ok + " " + new string(s, 0, n) + " " + big.TryFormat(new char[3], out n) + n; });
            Try("parse", () => BigInteger.Parse("12".AsSpan(), CultureInfo.InvariantCulture) + " " + BigInteger.TryParse("1 2", null, out var r) + r + " " + BigInteger.Parse("ff", NumberStyles.HexNumber) + " " + BigInteger.Parse("0ff", NumberStyles.HexNumber) + " " + BigInteger.Parse("101", NumberStyles.BinaryNumber) + " " + BigInteger.Parse("0101", NumberStyles.BinaryNumber) + " " + BigInteger.Parse("1,000,000", NumberStyles.AllowThousands) + " " + BigInteger.Parse("1.5e3", NumberStyles.Float) + " " + BigInteger.Parse("fffffffffffffffffffff", NumberStyles.HexNumber));
            Try("mul", () => UInt128.BigMul(UInt128.MaxValue, UInt128.MaxValue - 6, out var lo) + " " + lo + " " + Int128.BigMul(Int128.MinValue, 3, out var l2) + " " + l2 + " " + Int128.BigMul(-7, Int128.MaxValue, out l2) + " " + l2);
            Try("half ops", () => (Int128)(Half)7.5 + " " + checked((UInt128)(Half)9) + " " + Half.MaxNative((Half)1, (Half)2) + " " + Half.ClampNative((Half)9, (Half)1, (Half)3) + " " + Half.ConvertToInteger<int>((Half)5.9)); Try("half neg", () => checked((UInt128)(Half)(-9)));
            Try("div", () => checked(Int128.MaxValue / 3) + " " + checked((Int128)1e20f)); Try("divmin", () => checked(Int128.MinValue / -1)); Try("ulp", () => checked((UInt128)(-1f)));
            for (int i = 0; i < 3; i++) Try("long" + i, () => BigInteger.Parse(new string('9', 60 + i)) % 1000007);
            static void Try(string n, Func<object> f) { try { Printed.Say(n + " " + f()); } catch (Exception e) { Printed.Say(n + " " + e.GetType().Name + ": " + e.Message); } }
        }
    }
}

namespace Shown
{
    using System;
    using System.Globalization;
    using System.Numerics;

    static class Passage
    {
        internal static void Body()
        {
            Try("make", () => Make<BigInteger>(5) + " " + Make<Half>(5) + " " + Make<Int128>(5));
            Try("conv", () => Conv<Th, BigInteger>(default) + " " + Conv<Th, Half>(default) + " " + Conv<Th, Int128>(default) + " " + Conv<Th, int>(default));
            Try("conv2", () => Conv<Th2, BigInteger>(default) + " " + Conv<Th2, Half>(default) + " " + Conv<Th2, Int128>(default) + " " + Conv<Th2, int>(default));
            Try("a", () => (Int128)(Half)7.5); Try("b", () => checked((UInt128)(Half)9)); Try("c", () => Half.MaxNative((Half)1, (Half)2)); Try("d", () => Half.ClampNative((Half)9, (Half)1, (Half)3)); Try("e", () => Half.ConvertToInteger<int>((Half)5.9));
            Try("inf", () => double.NegativeInfinity + " " + float.PositiveInfinity + " " + double.NaN); Try("inf2", () => double.NegativeInfinity); Try("inf3", () => (Half)double.PositiveInfinity); Try("inf4", () => double.PositiveInfinity.ToString("F2") + " " + $"{double.PositiveInfinity}" + " " + string.Format("{0}", float.NegativeInfinity));
            BigInteger b = BigInteger.Pow(2, 90);
            Try("byte", () => (byte)b); Try("sbyte", () => (sbyte)(BigInteger)200); Try("short", () => (short)b); Try("ushort", () => (ushort)(BigInteger)(-1)); Try("uint", () => (uint)b); Try("long", () => (long)b); Try("ulong", () => (ulong)b); Try("nint", () => (nint)b); Try("nuint", () => (nuint)b); Try("char", () => (char)b); Try("char2", () => (char)(BigInteger)70000); Try("dec", () => (decimal)(b * b));
            foreach (var o in new object[] { 5, 2.5, 'c', 7m, Guid.Empty, new DateTime(2024, 1, 2), TimeSpan.FromSeconds(5), new DateOnly(2024, 1, 2), new TimeOnly(1, 2), DateTimeOffset.UnixEpoch, new Version(1, 2), new System.Text.Rune('x'), (Half)1, (Int128)3, (BigInteger)4, new Complex(1, 2), true, DayOfWeek.Friday, "s" }) Try(o.GetType().Name, () => Sp(o));
            static void Try(string n, Func<object> f) { try { Printed.Say(n + " " + f()); } catch (Exception e) { Printed.Say(n + " " + e.GetType().Name + ": " + e.Message); } }
            static O Conv<T, O>(T v) where T : IThing<T> where O : INumberBase<O> { T.To(v, out O r); return r; }
            static T Make<T>(long v) where T : INumberBase<T> => T.CreateChecked(v);
            static string Sp(object o) { if (o is not ISpanFormattable s) return "no"; var c = new char[80]; string t = s.TryFormat(c, out int n, default, null) ? new string(c, 0, n) : "?"; if (o is not IUtf8SpanFormattable u) return t + " no8"; var b = new byte[80]; return t + (u.TryFormat(b, out n, default, null) ? " " + System.Text.Encoding.UTF8.GetString(b, 0, n) : " ?"); }
        }
    }

    interface IThing<T> where T : IThing<T> { static abstract bool To<O>(T v, out O r) where O : INumberBase<O>; }
    struct Th : IThing<Th> { public static bool To<O>(Th v, out O r) where O : INumberBase<O> { Printed.Put(typeof(O).Name + " "); r = O.CreateChecked(5L); return true; } }
    struct Th2 : IThing<Th2> { static bool IThing<Th2>.To<O>(Th2 v, out O r) { Printed.Put(typeof(O).Name + " "); r = O.CreateChecked(5L); return true; } }
}

}
