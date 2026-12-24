"""Writes Numbers.cs and Conversions.cs: the same members, type by type.

    python generate.py
"""
INTS = [("sbyte", "SByte", "byte", 8), ("byte", "Byte", "byte", 8), ("short", "Int16", "ushort", 16), ("ushort", "UInt16", "ushort", 16),
        ("int", "Int32", "uint", 32), ("uint", "UInt32", "uint", 32), ("long", "Int64", "ulong", 64), ("ulong", "UInt64", "ulong", 64),
        ("nint", "IntPtr", "nuint", 64), ("nuint", "UIntPtr", "nuint", 64)]
SIGNED = {"sbyte", "short", "int", "long", "nint"}
HEAD = "// Written by generate.py. The number types, one like the other.\n\n"


def integer(t, name, u, bits):
    s, small = t in SIGNED, bits < 32
    wide = "uint" if bits <= 32 else "ulong"
    b = "ulong" if bits == 64 else "uint"
    bit = f"({b})({u})v" if s else f"({b})v"
    size = "(IntPtr.Size * 8)" if name.endswith("Ptr") else str(bits)
    out = [f"static class System_{name}", "{"]
    a = lambda line: out.append("    public static " + line)
    a(f"{t} Max({t} x, {t} y) => x > y ? x : y;")
    a(f"{t} Min({t} x, {t} y) => x < y ? x : y;")
    a(f"{t} Clamp({t} value, {t} min, {t} max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;")
    a(f"int Sign({t} value) => value > 0 ? 1 : " + ("value < 0 ? -1 : 0;" if s else "0;"))
    a(f"bool IsEvenInteger({t} value) => (value & 1) == 0;")
    a(f"bool IsOddInteger({t} value) => (value & 1) != 0;")
    a(f"bool IsPow2({t} value) => value > 0 && (value & (value - 1)) == 0;")
    a(f"({t} Quotient, {t} Remainder) DivRem({t} left, {t} right) => (({t})(left / right), ({t})(left % right));")
    if s:
        a(f"bool IsNegative({t} value) => value < 0;")
        a(f"bool IsPositive({t} value) => value >= 0;")
        a(f"{t} Abs({t} value) {{ if (value >= 0) return value; {t} v = unchecked(({t})(-value)); return v < 0 ? throw Wrong.Negated() : v; }}")
        a(f"{t} CopySign({t} value, {t} sign) {{ {t} v = value < 0 ? unchecked(({t})(-value)) : value; return sign < 0 ? unchecked(({t})(-v)) : v < 0 ? throw Wrong.Negated() : v; }}")
        a(f"{t} MaxMagnitude({t} x, {t} y) {{ {t} a = unchecked(({t})(x < 0 ? -x : x)), b = unchecked(({t})(y < 0 ? -y : y)); return a < 0 ? x : b < 0 ? y : a > b ? x : a == b ? (x < 0 ? y : x) : y; }}")
        a(f"{t} MinMagnitude({t} x, {t} y) {{ {t} a = unchecked(({t})(x < 0 ? -x : x)), b = unchecked(({t})(y < 0 ? -y : y)); return a < 0 ? y : b < 0 ? x : a < b ? x : a == b ? (x < 0 ? x : y) : y; }}")
    a(f"{t} PopCount({t} v) => ({t})BitOperations.PopCount({bit});")
    a(f"{t} LeadingZeroCount({t} v) => ({t})(BitOperations.LeadingZeroCount({bit}){f' - {32 - bits}' if small else ''});")
    a(f"{t} TrailingZeroCount({t} v) => ({t})BitOperations.TrailingZeroCount({bit}{f' | 1u << {bits}' if small else ''});")
    a(f"{t} Log2({t} v) => " + ("v < 0 ? throw Wrong.Negative() : " if s else "") + f"({t})BitOperations.Log2({bit});")
    a(f"{t} RotateLeft({t} v, int by) {{ int n = by & ({size} - 1); return n == 0 ? v : unchecked(({t})(({u})v << n | ({u})v >> ({size} - n))); }}")
    a(f"{t} RotateRight({t} v, int by) {{ int n = by & ({size} - 1); return n == 0 ? v : unchecked(({t})(({u})v >> n | ({u})v << ({size} - n))); }}")
    into = f"unchecked(({t})Into." + (f"Signed<{t}, TOther>(value, {t}.MinValue, {t}.MaxValue, " if s else f"Unsigned<{t}, TOther>(value, {t}.MaxValue, ")
    for n, how in enumerate(["Checked", "Saturating", "Truncating"]):
        a(f"{t} Create{how}<TOther>(TOther value) where TOther : INumberBase<TOther> => {into}{n}));")
    a(f"TypeCode GetTypeCode({t} v) => TypeCode.{name if not name.endswith('Ptr') else 'Object'};")
    a(f"int CompareTo({t} v, object value) => value == null ? 1 : value is {t} o ? {f'v - o' if small else 'v < o ? -1 : v > o ? 1 : 0'} : throw Wrong.Type(\"{name}\");")
    if name in ("Int32", "UInt32"):
        a(f"{'long' if s else 'ulong'} BigMul({t} left, {t} right) => ({'long' if s else 'ulong'})left * right;")
    if name.endswith("Ptr"):
        v = "long" if s else "ulong"
        a(f"bool Equals({t} v, object value) => value is {t} o && v == o;")
        a(f"bool Equals({t} v, {t} other) => v == other;")
        a(f"int GetHashCode({t} v) => (({v})v).GetHashCode();")
        a(f"int CompareTo({t} v, {t} o) => v < o ? -1 : v > o ? 1 : 0;")
        a(f"{t} Add({t} v, int offset) => v + ({t})offset;")
        a(f"{t} Subtract({t} v, int offset) => v - ({t})offset;")
        a(f"{t} get_MaxValue() => unchecked(({t}){v}.MaxValue);")
        a(f"{t} get_MinValue() => unchecked(({t}){v}.MinValue);")
        a(f"int get_Size() => 8;")
        a(f"string ToString({t} v) => (({v})v).ToString();")
        a(f"string ToString({t} v, string format) => (({v})v).ToString(format);")
        a(f"string ToString({t} v, IFormatProvider provider) => (({v})v).ToString(provider);")
        a(f"string ToString({t} v, string format, IFormatProvider provider) => (({v})v).ToString(format, provider);")
        a(f"{t} Parse(string s) => ({t}){v}.Parse(s);")
        a(f"{t} Parse(string s, NumberStyles style) => ({t}){v}.Parse(s, style);")
        a(f"{t} Parse(string s, IFormatProvider provider) => ({t}){v}.Parse(s, provider);")
        a(f"{t} Parse(string s, NumberStyles style, IFormatProvider provider) => ({t}){v}.Parse(s, style, provider);")
        a(f"bool TryParse(string s, out {t} result) {{ bool ok = {v}.TryParse(s, out {v} r); result = ({t})r; return ok; }}")
        a(f"bool TryParse(string s, IFormatProvider provider, out {t} result) {{ bool ok = {v}.TryParse(s, provider, out {v} r); result = ({t})r; return ok; }}")
        a(f"bool TryParse(string s, NumberStyles style, IFormatProvider provider, out {t} result) {{ bool ok = {v}.TryParse(s, style, provider, out {v} r); result = ({t})r; return ok; }}")
    out.append("}")
    return "\n".join(out)


def real(t, name, m):
    d = t == "double"
    f = "" if d else "f"
    bits, back, whole = ("BitConverter.DoubleToInt64Bits", "BitConverter.Int64BitsToDouble", "long") if d else ("BitConverter.SingleToInt32Bits", "BitConverter.Int32BitsToSingle", "int")
    mant, bias, top = (52, 1023, 0x7FF) if d else (23, 127, 0xFF)
    out = [f"static class System_{name}", "{"]
    a = lambda line: out.append("    public static " + line)
    a(f"bool IsNegative({t} v) => {bits}(v) < 0;")
    a(f"bool IsPositive({t} v) => {bits}(v) >= 0;")
    a(f"bool IsNormal({t} v) {{ int e = (int)({bits}(v) >> {mant}) & {top}; return e != 0 && e != {top}; }}")
    a(f"bool IsSubnormal({t} v) => v != 0 && ((int)({bits}(v) >> {mant}) & {top}) == 0;")
    a(f"bool IsInteger({t} v) => {t}.IsFinite(v) && v == {m}.Truncate(v);")
    a(f"bool IsEvenInteger({t} v) => IsInteger(v) && {m}.Abs(v % 2) == 0;")
    a(f"bool IsOddInteger({t} v) => IsInteger(v) && {m}.Abs(v % 2) == 1;")
    a(f"bool IsRealNumber({t} v) => v == v;")
    a(f"bool IsPow2({t} v) {{ if (!(v > 0) || {t}.IsInfinity(v)) return false; {whole} f = {bits}(v) & (({whole})1 << {mant}) - 1; return IsNormal(v) ? f == 0 : (f & f - 1) == 0; }}")
    for op, sign in [("Equality", "=="), ("Inequality", "!="), ("LessThan", "<"), ("GreaterThan", ">"), ("LessThanOrEqual", "<="), ("GreaterThanOrEqual", ">=")]:
        a(f"bool op_{op}({t} left, {t} right) => left {sign} right;")
    a(f"TypeCode GetTypeCode({t} v) => TypeCode.{name};")
    a(f"int CompareTo({t} v, object value) => value == null ? 1 : value is {t} o ? v.CompareTo(o) : throw Wrong.Type(\"{name}\");")
    for one in "Log2 Exp Ceiling Floor Round Truncate Acosh Asinh Atanh Cosh Sinh Tanh Log Log10 Abs Cbrt Sqrt Acos Asin Atan Cos Sin Tan BitDecrement BitIncrement".split():
        a(f"{t} {one}({t} x) => {m}.{one}(x);")
    for two in "Atan2 Log CopySign Max Min MaxMagnitude MinMagnitude Pow".split():
        a(f"{t} {two}({t} x, {t} y) => {m}.{two}(x, y);")
    a(f"{t} Ieee754Remainder({t} x, {t} y) => {m}.IEEERemainder(x, y);")
    a(f"{t} Round({t} x, int digits) => {m}.Round(x, digits);")
    a(f"{t} Round({t} x, MidpointRounding mode) => {m}.Round(x, mode);")
    a(f"{t} Round({t} x, int digits, MidpointRounding mode) => {m}.Round(x, digits, mode);")
    a(f"{t} FusedMultiplyAdd({t} x, {t} y, {t} z) => {m}.FusedMultiplyAdd(x, y, z);")
    a(f"{t} MultiplyAddEstimate({t} x, {t} y, {t} z) => {m}.FusedMultiplyAdd(x, y, z);")
    a(f"int ILogB({t} x) => {m}.ILogB(x);")
    a(f"{t} ScaleB({t} x, int n) => {m}.ScaleB(x, n);")
    a(f"int Sign({t} x) => {m}.Sign(x);")
    a(f"({t} Sin, {t} Cos) SinCos({t} x) => ({m}.Sin(x), {m}.Cos(x));")
    a(f"{t} ExpM1({t} x) => {m}.Exp(x) - 1;")
    a(f"{t} Exp2({t} x) => {m}.Pow(2, x);")
    a(f"{t} Exp2M1({t} x) => {m}.Pow(2, x) - 1;")
    a(f"{t} Exp10({t} x) => {m}.Pow(10, x);")
    a(f"{t} Exp10M1({t} x) => {m}.Pow(10, x) - 1;")
    a(f"{t} LogP1({t} x) => {m}.Log(x + 1);")
    a(f"{t} Log2P1({t} x) => {m}.Log2(x + 1);")
    a(f"{t} Log10P1({t} x) => {m}.Log10(x + 1);")
    a(f"{t} Atan2Pi({t} y, {t} x) => {m}.Atan2(y, x) / {m}.PI;")
    for one in ("Acos", "Asin", "Atan"):
        a(f"{t} {one}Pi({t} x) => {m}.{one}(x) / {m}.PI;")
    a(f"{t} DegreesToRadians({t} degrees) => degrees * {m}.PI / 180;")
    a(f"{t} RadiansToDegrees({t} radians) => radians * 180 / {m}.PI;")
    a(f"{t} Lerp({t} from, {t} to, {t} amount) => from * (1 - amount) + to * amount;")
    a(f"{t} ReciprocalEstimate({t} x) => 1 / x;")
    a(f"{t} ReciprocalSqrtEstimate({t} x) => 1 / {m}.Sqrt(x);")
    a(f"{t} MaxNative({t} x, {t} y) => x > y ? x : y;")
    a(f"{t} MinNative({t} x, {t} y) => x < y ? x : y;")
    a(f"{t} MaxNumber({t} x, {t} y) => x != y ? {t}.IsNaN(y) ? x : y < x ? x : y : IsNegative(y) ? x : y;")
    a(f"{t} MinNumber({t} x, {t} y) => x != y ? {t}.IsNaN(y) ? x : x < y ? x : y : IsNegative(x) ? x : y;")
    a(f"{t} MaxMagnitudeNumber({t} x, {t} y) {{ {t} a = {m}.Abs(x), b = {m}.Abs(y); return a > b || {t}.IsNaN(b) ? x : a == b ? IsNegative(x) ? y : x : y; }}")
    a(f"{t} MinMagnitudeNumber({t} x, {t} y) {{ {t} a = {m}.Abs(x), b = {m}.Abs(y); return a < b || {t}.IsNaN(b) ? x : a == b ? IsNegative(x) ? x : y : y; }}")
    a(f"{t} Clamp({t} value, {t} min, {t} max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;")
    a(f"{t} ClampNative({t} value, {t} min, {t} max) => min > max ? throw Wrong.Order(min, max) : MinNative(MaxNative(value, min), max);")
    if d:
        a("double Hypot(double x, double y) => Reals.Hypot(x, y);")
    else:
        a("float Hypot(float x, float y) => float.IsInfinity(x) || float.IsInfinity(y) ? float.PositiveInfinity : (float)Math.Sqrt((double)x * x + (double)y * y);")
    a(f"{t} RootN({t} x, int n) => n == 2 ? x != 0 ? {m}.Sqrt(x) : 0 : n == 3 ? {m}.Cbrt(x) : ({t})Reals.Root(x, n);")
    a(f"{t} CosPi({t} x) => ({t})Reals.CosPi(x);")
    a(f"{t} SinPi({t} x) => ({t})Reals.SinPi(x);")
    a(f"{t} TanPi({t} x) => ({t})(Reals.SinPi(x) / Reals.CosPi(x));")
    a(f"({t} SinPi, {t} CosPi) SinCosPi({t} x) => (({t})Reals.SinPi(x), ({t})Reals.CosPi(x));")
    for n, how in enumerate(["Checked", "Saturating", "Truncating"]):
        a(f"{t} Create{how}<TOther>(TOther value) where TOther : INumberBase<TOther> => ({t})Into.Real<{t}, TOther>(value, {n});")
    a(f"TInteger ConvertToInteger<TInteger>({t} value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);")
    a(f"TInteger ConvertToIntegerNative<TInteger>({t} value) where TInteger : IBinaryInteger<TInteger> => TInteger.CreateSaturating(value);")
    out.append("}")
    return "\n".join(out)


def math():
    out = ["static partial class System_Math", "{"]
    a = lambda line: out.append("    public static " + line)
    for t, name, u, bits in INTS:
        a(f"({t} Quotient, {t} Remainder) DivRem({t} left, {t} right) => (({t})(left / right), ({t})(left % right));")
        a(f"{t} Clamp({t} value, {t} min, {t} max) => min > max ? throw Wrong.Order(min, max) : value < min ? min : value > max ? max : value;")
    out.append("}")
    return "\n".join(out)


FROM = [("bool", "Boolean"), ("char", "Char"), ("sbyte", "SByte"), ("byte", "Byte"), ("short", "Int16"), ("ushort", "UInt16"), ("int", "Int32"), ("uint", "UInt32"),
        ("long", "Int64"), ("ulong", "UInt64"), ("float", "Single"), ("double", "Double"), ("decimal", "Decimal"), ("DateTime", "DateTime"), ("string", "String")]
SAID = {"Char": "a character", "SByte": "a signed byte", "Byte": "an unsigned byte", "Int16": "an Int16", "UInt16": "a UInt16", "Int32": "an Int32", "UInt32": "a UInt32", "Int64": "an Int64", "UInt64": "a UInt64"}


def convert():
    out = ["static partial class System_Convert", "{"]
    a = lambda line: out.append("    public static " + line)
    for to, tn in FROM[:-1]:
        for f, fn in FROM:
            head = f"{to} To{tn}({f} value) => "
            no = f'throw Wrong.Cast("{fn}", "{tn}");'
            over = f'throw Wrong.Range("{SAID.get(tn)}")'
            if f == to:
                a(head + "value;")
            elif f == "string":
                if tn == "Boolean":
                    a(head + "value != null && bool.Parse(value);")
                elif tn == "Char":
                    a(head + "char.Parse(value);")
                else:
                    a(head + (f"value == null ? default : {to}.Parse(value);"))
            elif tn == "DateTime" or fn == "DateTime":
                a(head + no)
            elif tn == "Boolean":
                a(head + ("value != 0;" if f != "char" else no))
            elif tn == "Char":
                if fn in ("Boolean", "Single", "Double", "Decimal"):
                    a(head + no)
                elif fn in ("Byte", "UInt16"):
                    a(head + "(char)value;")
                else:
                    low = "value < 0 || " if f in SIGNED else ""
                    high = "" if fn in ("SByte", "Int16") else "value > char.MaxValue"
                    a(head + f"{(low + high).removesuffix(' || ')} ? {over} : (char)value;")
            elif tn in ("Single", "Double", "Decimal"):
                a(head + (no if f == "char" else "value ? 1 : 0;" if f == "bool" else f"({to})value;"))
            elif f == "bool":
                a(head + f"value ? ({to})1 : ({to})0;")
            elif fn in ("Single", "Double"):
                if tn in ("Int64", "UInt64"):
                    a(head + f"checked(({to})Math.Round((double)value));")
                elif tn == "Int32":
                    a(head + f"Reals.ToInt32(value);")
                elif tn == "UInt32":
                    a(head + f"(double)value >= -0.5 && (double)value < 4294967295.5 ? (uint)Math.Round((double)value) : {over};")
                else:
                    a(head + f"To{tn}(Reals.ToInt32(value));")
            elif fn == "Decimal":
                a(head + f'({to})Reals.Fit(value, {to}.MinValue, {to}.MaxValue, "{SAID[tn]}");')
            else:
                size = {n: (t in SIGNED, b) for t, n, _, b in INTS}
                size["Char"] = (False, 16)
                (fs, fb), (ts, tb) = size[fn], size[tn]
                low = "value < 0" if fs and not ts else f"value < {to}.MinValue" if fs and ts and fb > tb else ""
                fits = tb - ts >= fb - fs
                high = "" if fits else f"value > {'(ulong)' if fn == 'UInt64' and ts else ''}{to}.MaxValue"
                test = " || ".join(x for x in (low, high) if x)
                a(head + (f"{test} ? {over} : ({to})value;" if test else f"({to})value;"))
    for f, fn in FROM[:-1]:
        a(f"string ToString({f} value) => value.ToString();")
    a("string ToString(string value) => value;")
    out.append("}")
    return "\n".join(out)


def tuple_(n):
    # The eighth of a long one is the tuple of the rest.
    ts = [f"T{i}" for i in range(1, n + 1)]
    if n == 8:
        whole = tuple_(9).replace("System_ValueTuple_9", "System_ValueTuple_8").replace(", T9", "").replace("T8", "TRest")
        whole = whole.replace(" && EqualityComparer<T9>.Default.Equals(tuple.Item9, other.Item9)", "").replace("Item8", "Rest")
        whole = whole.replace('tuple.Rest + ", " + tuple.Item9 + ")"', '(tuple.Rest is System.Runtime.CompilerServices.ITuple ? tuple.Rest.ToString().Substring(1) : tuple.Rest + ")")')
        whole = whole.replace("        c = Comparer<TRest>.Default.Compare(tuple.Rest, other.Rest);\n        if (c != 0) return c;\n        return Comparer<T9>.Default.Compare(tuple.Item9, other.Item9);", "        return Comparer<TRest>.Default.Compare(tuple.Rest, other.Rest);")
        lines = whole.split("\n")
        for k, line in enumerate(lines):
            if line.startswith("    public static "):
                lines[k] = line.replace(") => ", ") where TRest : struct => ", 1) if ") => " in line else line + " where TRest : struct"
        return "\n".join(lines)
    g, t = "<" + ", ".join(ts) + ">", f"ValueTuple<{', '.join(ts)}>"
    out = [f"static class System_ValueTuple_{n}", "{"]
    a = lambda line: out.append("    public static " + line)
    a(f"bool Equals{g}({t} tuple, object obj) => obj is {t} other && Equals(tuple, other);")
    a(f"bool Equals{g}({t} tuple, {t} other) => " + " && ".join(f"EqualityComparer<T{i}>.Default.Equals(tuple.Item{i}, other.Item{i})" for i in range(1, n + 1)) + ";")
    a(f"int CompareTo{g}({t} tuple, {t} other)")
    out.append("    {")
    for i in range(1, n):
        out.append(f"        {'int c' if i == 1 else 'c'} = Comparer<T{i}>.Default.Compare(tuple.Item{i}, other.Item{i});")
        out.append("        if (c != 0) return c;")
    out.append(f"        return Comparer<T{n}>.Default.Compare(tuple.Item{n}, other.Item{n});")
    out.append("    }")
    a(f"string ToString{g}({t} tuple) => \"(\" + " + ' + ", " + '.join(f"tuple.Item{i}" for i in range(1, n + 1)) + ' + ")";')
    out.append("}")
    return "\n".join(out)


def write(name, using, parts):
    text = HEAD + using + "\nnamespace RustBCL.Members;\n\n" + "\n\n".join(parts) + "\n"
    open(name, "w", encoding="utf-8", newline="\n").write(text)


write("Numbers.cs", "using System;\nusing System.Globalization;\nusing System.Numerics;\n",
      [integer(*i) for i in INTS] + [real("double", "Double", "Math"), real("float", "Single", "MathF"), math()])
write("Conversions.cs", "using System;\n", [convert()])
write("Tuples.cs", "using System;\nusing System.Collections.Generic;\n", [tuple_(n) for n in range(1, 9)])
