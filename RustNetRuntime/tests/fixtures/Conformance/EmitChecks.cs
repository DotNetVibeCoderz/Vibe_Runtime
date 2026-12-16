using System;
using System.Reflection;
using System.Reflection.Emit;

namespace Conformance;

// System.Reflection.Emit: DynamicMethod + ILGenerator, run by the interpreter
// (and the JIT) like any method read from a file.
public class EmitPoint { public int X; public int Y { get; set; } }
public static class EmitHolder { public static int Value; }

static partial class Program
{
    static void EmitChecks()
    {
        // 1. a + b * 2
        var add = new DynamicMethod("AddTwice", typeof(int), new[] { typeof(int), typeof(int) });
        var il = add.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Mul); il.Emit(OpCodes.Add); il.Emit(OpCodes.Ret);
        var f = (Func<int, int, int>)add.CreateDelegate(typeof(Func<int, int, int>));
        Check("Emit: arithmetic", f(3, 4) == 11);

        // 2. loop with a local and labels: sum 1..n
        var sum = new DynamicMethod("Sum", typeof(long), new[] { typeof(int) });
        il = sum.GetILGenerator();
        var acc = il.DeclareLocal(typeof(long)); var i = il.DeclareLocal(typeof(int));
        var top = il.DefineLabel(); var test = il.DefineLabel();
        il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_I8); il.Emit(OpCodes.Stloc, acc);
        il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stloc, i);
        il.Emit(OpCodes.Br, test);
        il.MarkLabel(top);
        il.Emit(OpCodes.Ldloc, acc); il.Emit(OpCodes.Ldloc, i); il.Emit(OpCodes.Conv_I8); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, acc);
        il.Emit(OpCodes.Ldloc, i); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, i);
        il.MarkLabel(test);
        il.Emit(OpCodes.Ldloc, i); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ble, top);
        il.Emit(OpCodes.Ldloc, acc); il.Emit(OpCodes.Ret);
        var s = sum.CreateDelegate<Func<int, long>>();
        Check("Emit: loop", s(100) == 5050);

        // 3. strings and a call to a BCL method
        var greet = new DynamicMethod("Greet", typeof(string), new[] { typeof(string) });
        il = greet.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "Halo, "); il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(string).GetMethod("Concat", new[] { typeof(string), typeof(string) }));
        il.Emit(OpCodes.Ret);
        Check("Emit: ldstr + call", ((Func<string, string>)greet.CreateDelegate(typeof(Func<string, string>)))("Bogor") == "Halo, Bogor");

        // 4. object creation, field and property access (a user type)
        var make = new DynamicMethod("Make", typeof(EmitPoint), new[] { typeof(int), typeof(int) });
        il = make.GetILGenerator();
        il.Emit(OpCodes.Newobj, typeof(EmitPoint).GetConstructor(Type.EmptyTypes));
        il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stfld, typeof(EmitPoint).GetField("X"));
        il.Emit(OpCodes.Dup); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Callvirt, typeof(EmitPoint).GetProperty("Y").GetSetMethod());
        il.Emit(OpCodes.Ret);
        var p = ((Func<int, int, EmitPoint>)make.CreateDelegate(typeof(Func<int, int, EmitPoint>)))(5, 7);
        Check("Emit: newobj/stfld/setter", p.X == 5 && p.Y == 7);

        // 5. Invoke with boxing
        Check("Emit: Invoke", (int)add.Invoke(null, new object[] { 1, 2 }) == 5);

        // 6. recursion through the method itself
        var fib = new DynamicMethod("Fib", typeof(int), new[] { typeof(int) });
        il = fib.GetILGenerator();
        var rec = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Bge_S, rec);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ret);
        il.MarkLabel(rec);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Call, fib);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Call, fib);
        il.Emit(OpCodes.Add); il.Emit(OpCodes.Ret);
        Check("Emit: recursion", fib.CreateDelegate<Func<int, int>>()(20) == 6765);

        // 7. try/catch inside emitted code
        var safeDiv = new DynamicMethod("SafeDiv", typeof(int), new[] { typeof(int), typeof(int) });
        il = safeDiv.GetILGenerator();
        var r = il.DeclareLocal(typeof(int));
        il.BeginExceptionBlock();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Div); il.Emit(OpCodes.Stloc, r);
        il.BeginCatchBlock(typeof(DivideByZeroException));
        il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ldc_I4_M1); il.Emit(OpCodes.Stloc, r);
        il.EndExceptionBlock();
        il.Emit(OpCodes.Ldloc, r); il.Emit(OpCodes.Ret);
        var sd = safeDiv.CreateDelegate<Func<int, int, int>>();
        Check("Emit: try/catch", sd(10, 2) == 5 && sd(1, 0) == -1);

        // 8. try/finally with a static field
        var fin = new DynamicMethod("Fin", typeof(void), Type.EmptyTypes);
        il = fin.GetILGenerator();
        il.BeginExceptionBlock();
        il.Emit(OpCodes.Ldc_I4, 41); il.Emit(OpCodes.Stsfld, typeof(EmitHolder).GetField("Value"));
        il.BeginFinallyBlock();
        il.Emit(OpCodes.Ldsfld, typeof(EmitHolder).GetField("Value")); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stsfld, typeof(EmitHolder).GetField("Value"));
        il.EndExceptionBlock();
        il.Emit(OpCodes.Ret);
        fin.CreateDelegate<Action>()();
        Check("Emit: try/finally + statics", EmitHolder.Value == 42);

        // 9. a dynamic method calling another one, and a switch
        var pick = new DynamicMethod("Pick", typeof(int), new[] { typeof(int) });
        il = pick.GetILGenerator();
        var cases = new[] { il.DefineLabel(), il.DefineLabel() }; var dflt = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Switch, cases); il.Emit(OpCodes.Br, dflt);
        il.MarkLabel(cases[0]); il.Emit(OpCodes.Ldc_I4, 100); il.Emit(OpCodes.Ret);
        il.MarkLabel(cases[1]); il.Emit(OpCodes.Ldc_I4_3); il.Emit(OpCodes.Ldc_I4_4); il.Emit(OpCodes.Call, add); il.Emit(OpCodes.Ret);
        il.MarkLabel(dflt); il.Emit(OpCodes.Ldc_I4_M1); il.Emit(OpCodes.Ret);
        var pk = pick.CreateDelegate<Func<int, int>>();
        Check("Emit: switch + call dynamic", pk(0) == 100 && pk(1) == 11 && pk(5) == -1);

        // 10. arrays, double arithmetic, boxing to object
        var avg = new DynamicMethod("Avg", typeof(object), new[] { typeof(double[]) });
        il = avg.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ldelem_R8);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ldelem_R8);
        il.Emit(OpCodes.Add); il.Emit(OpCodes.Ldc_R8, 2.0); il.Emit(OpCodes.Div);
        il.Emit(OpCodes.Box, typeof(double)); il.Emit(OpCodes.Ret);
        Check("Emit: arrays + doubles + box", (double)avg.CreateDelegate<Func<double[], object>>()(new[] { 1.5, 2.5 }) == 2.0);

        // 11. many calls: the hot path
        var acc2 = 0L; var fn = s;
        for (int k = 0; k < 2000; k++) acc2 += fn(10);
        Check("Emit: 2000 calls", acc2 == 2000L * 55);
        Check("Emit: name and return type", add.Name == "AddTwice" && add.ReturnType == typeof(int));
    }
}
