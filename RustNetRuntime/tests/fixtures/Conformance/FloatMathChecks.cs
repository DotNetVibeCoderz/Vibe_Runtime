using System;
using System.Collections.Generic;

namespace Conformance;

// MathF, the float overloads of Math, and typed arrays from generic
// collections -- gaps met by Buitenzorg.Three (a 3D scene graph written with
// floats). Expected values were produced by dotnet.
static partial class Program
{
    static void FloatMathChecks()
    {
        float a = 2.25f, b = -1.5f;
        CheckStr("MathF basics",
            $"{MathF.Sqrt(a)}|{MathF.Abs(b)}|{MathF.Min(a, b)}|{MathF.Max(a, b)}|{MathF.Floor(b)}|{MathF.Ceiling(b)}|{MathF.Round(2.5f)}|{MathF.Sign(b)}|{MathF.Pow(2f, 10f)}",
            "1.5|1.5|-1.5|2.25|-2|-1|2|-1|1024");
        CheckStr("NaN is the larger and the smaller",
            $"{Math.Max(double.NaN, 1)}|{Math.Max(1, double.NaN)}|{Math.Min(1, double.NaN)}|{MathF.Max(float.NaN, 1f)}|{MathF.Min(1f, float.NaN)}|{Math.Clamp(double.NaN, 0, 1)}|{1 / Math.Max(-0.0, 0.0) > 0}|{1 / Math.Min(0.0, -0.0) < 0}",
            "NaN|NaN|NaN|NaN|NaN|NaN|True|True");
        CheckStr("Clamp of an empty range", Refusal(() => Math.Clamp(1, 5, 2)) + Refusal(() => (int)Math.Clamp(1L, 5L, 2L)) + Refusal(() => (int)Math.Clamp(1.0, 2.5, 2.0)),
            "'5' cannot be greater than 2.'5' cannot be greater than 2.'2.5' cannot be greater than 2.");
        var sum = 0f;
        for (var i = 0; i < 1000; i++) sum += 0.1f;
        float third = 1f / 3f, tenth = 0.1f;
        double wide = third * tenth;
        var v = new Velocity { X = 0.1f, Y = 0.7f };
        double product = v.X * v.Y + v.Scaled(0.3f), remainder = 5.3f % tenth;
        CheckStr("float arithmetic is single precision", $"{sum}|{wide}|{product}|{remainder}|{(double)(third * 3f - 1f)}|{(double)(MathF.Sqrt(2f) * tenth)}",
            "99.99905|0.03333333507180214|0.10000000149011612|1.1175870895385742E-07|0|0.1414213627576828");
        double big = 1e10, low = -1.5, nan = double.NaN, huge = 1e30, odd = 300.7;
        CheckStr("floating to integer saturates", $"{(int)big}|{(int)-big}|{(uint)low}|{(uint)big}|{(long)huge}|{(ulong)low}|{(int)nan}|{(byte)odd}|{(byte)low}|{(short)big}",
            "2147483647|-2147483648|0|4294967295|9223372036854775807|0|0|44|255|-1");
        // Enough turns for a runtime that compiles hot code to have done so.
        int caught = 0;
        for (var i = 0; i < 3000; i++) caught += Saturated(big * i) == (i == 0 ? 0 : int.MaxValue) && Saturated(nan) == 0 && Saturated(-big) == int.MinValue && Saturated(-7.9) == -7 && SaturatedWide(huge) == long.MaxValue && SaturatedWide(-huge) == long.MinValue && SaturatedWide(nan) == 0 && SaturatedWide(1.5e15) == 1500000000000000 && Halved(tenth, i) == (float)((double)tenth * i) ? 1 : 0;
        Check("the same in hot code", caught == 3000);
        var smooth = 0f;
        for (var i = 0; i < 50; i++) smooth = smooth * 0.75f + i * 0.3f * 0.1f;
        var ages = new Dictionary<string, int> { ["ani"] = 7, ["budi"] = 9 };
        CheckStr("Dictionary.Remove(key, out value)", $"{ages.Remove("ani", out var age)} {age} {ages.Remove("nobody", out var none)} {none} {ages.Count} {ages.TryGetValue("nobody", out var missing)} {missing}", "True 7 False 0 1 False 0");
        Check("Type.EmptyTypes", Type.EmptyTypes.Length == 0 && ReferenceEquals(Type.EmptyTypes, Type.EmptyTypes));
        Check("GetConstructor(Type[])", typeof(Plain).GetConstructor(Type.EmptyTypes) != null && typeof(Plain).GetConstructor([typeof(string)]) == null && typeof(Sided).GetConstructor([typeof(int), typeof(string)]) is { } made && made.GetParameters().Length == 2 && typeof(Sided).GetConstructor(Type.EmptyTypes) == null);
        CheckStr("float R and G", smooth.ToString("R") + "|" + smooth.ToString("G") + "|" + (0.1f).ToString("R"), "5.5200005|5.5200005|0.1");
        CheckStr("an array of negative length", Thrown(() => new int[(int)low].Length) + " " + Thrown(() => "abc"[(int)low]) + " " + Thrown(() => "abc"[3]), "OverflowException IndexOutOfRangeException IndexOutOfRangeException");
        CheckStr("MathF trigonometry",
            $"{MathF.Round(MathF.Sin(MathF.PI / 2) * 1000)}|{MathF.Round(MathF.Cos(0f) * 1000)}|{MathF.Round(MathF.Tan(MathF.PI / 4) * 1000)}|{MathF.Round(MathF.Atan2(1f, 1f) * 1000)}|{MathF.Round(MathF.Asin(1f) * 1000)}|{MathF.Round(MathF.Acos(0f) * 1000)}|{MathF.Round(MathF.Atan(1f) * 1000)}",
            "1000|1000|1000|785|1571|1571|785");
        CheckStr("MathF exp / log",
            $"{MathF.Round(MathF.Exp(1f) * 1000)}|{MathF.Log(1f)}|{MathF.Log10(1000f)}|{MathF.Log2(8f)}|{MathF.Truncate(-2.7f)}|{MathF.Cbrt(27f)}",
            "2718|0|3|3|-2|3");
        CheckStr("Math float overloads",
            $"{Math.Abs(b)}|{Math.Min(a, b)}|{Math.Max(a, b)}|{Math.Sign(b)}|{Math.Clamp(5f, 0f, 1f)}|{Math.Clamp(-0.5f, 0f, 1f)}",
            "1.5|-1.5|2.25|-1|1|0");

        var floats = new List<float> { 1.5f, 2.5f };
        float[] fa = floats.ToArray();
        CheckStr("List<float>.ToArray is a float[]", $"{fa.GetType().Name}|{((object)fa is float[])}|{fa[1]}|{fa.Length}", "Single[]|True|2.5|2");
        var ints = new List<int> { 7, 8, 9 };
        CheckStr("List<int>.ToArray is an int[]", $"{ints.ToArray().GetType().Name}|{ints.ToArray()[2]}", "Int32[]|9");
        var strs = new List<string> { "x" };
        CheckStr("List<string>.ToArray is a string[]", strs.ToArray().GetType().Name, "String[]");
        CheckStr("GetType of a vector and typeof(T[]) agree",
            $"{new float[2].GetType().Name}|{typeof(float[]).Name}|{new float[1].GetType() == typeof(float[])}|{new string[0].GetType().FullName}|{typeof(int[]).GetElementType()!.Name}",
            "Single[]|Single[]|True|System.String[]|Int32");
    }

    private static string Refusal(Func<int> f)
    {
        try { f(); return "none"; }
        catch (ArgumentException e) { return e.Message; }
    }

    private struct Velocity
    {
        public float X, Y;
        public float Scaled(float by) => X * by;
    }

    private static int Saturated(double x)
    {
        var n = 0;
        for (var i = 0; i < 4; i++) n = (int)x;
        return n;
    }

    private sealed class Plain
    {
        public int Sides { get; set; }
    }

    private sealed class Sided(int sides, string name)
    {
        public string Text => name + sides;
    }

    private static long SaturatedWide(double x)
    {
        long n = 0;
        for (var i = 0; i < 4; i++) n = (long)x;
        return n;
    }

    private static float Halved(float x, int by)
    {
        var sum = 0f;
        for (var i = 0; i < 1; i++) sum += x * by;
        return sum;
    }

    private static string Thrown(Func<int> f)
    {
        try { f(); return "nothing"; }
        catch (Exception e) { return e.GetType().Name; }
    }
}
