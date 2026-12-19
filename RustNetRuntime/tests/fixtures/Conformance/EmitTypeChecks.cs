using System;
using System.Reflection;
using System.Reflection.Emit;

namespace Conformance;

// System.Reflection.Emit: AssemblyBuilder / TypeBuilder -- whole classes made
// at run time: fields, constructors, properties, overrides of a real abstract
// class, an interface implementation, statics, delegates, try/catch.
public interface IEmitGreeter { string Greet(string who); }
public abstract class EmitShape { public abstract int Area(); public virtual string Kind() => "shape"; }

static partial class Program
{
    static void EmitTypeChecks()
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dyn"), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule("Dyn");

        // 1. a class with a field, ctor, property, method, static counter
        var tb = mb.DefineType("Dyn.Counter", TypeAttributes.Public | TypeAttributes.Class);
        var count = tb.DefineField("_count", typeof(int), FieldAttributes.Private);
        var made = tb.DefineField("Made", typeof(int), FieldAttributes.Public | FieldAttributes.Static);
        var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new[] { typeof(int) });
        var il = ctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, count);
        il.Emit(OpCodes.Ldsfld, made); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stsfld, made);
        il.Emit(OpCodes.Ret);
        var get = tb.DefineMethod("get_Count", MethodAttributes.Public | MethodAttributes.SpecialName, typeof(int), Type.EmptyTypes);
        il = get.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, count); il.Emit(OpCodes.Ret);
        var prop = tb.DefineProperty("Count", PropertyAttributes.None, typeof(int), null);
        prop.SetGetMethod(get);
        var inc = tb.DefineMethod("Add", MethodAttributes.Public, tb, new[] { typeof(int) });
        il = inc.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, count); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stfld, count);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ret);
        var make = tb.DefineMethod("Make", MethodAttributes.Public | MethodAttributes.Static, tb, new[] { typeof(int) });
        il = make.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Newobj, ctor); il.Emit(OpCodes.Ret);
        var desc = tb.DefineMethod("ToString", MethodAttributes.Public | MethodAttributes.Virtual, typeof(string), Type.EmptyTypes);
        il = desc.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "Counter=");
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, count); il.Emit(OpCodes.Box, typeof(int));
        il.Emit(OpCodes.Call, typeof(string).GetMethod("Concat", new[] { typeof(object), typeof(object) }));
        il.Emit(OpCodes.Ret);
        Type t = tb.CreateType();
        Check("TypeBuilder: name", t.FullName == "Dyn.Counter" && t.Name == "Counter");
        object c = Activator.CreateInstance(t, 5);
        Check("TypeBuilder: ctor + field", (int)t.GetProperty("Count").GetValue(c) == 5);
        t.GetMethod("Add").Invoke(c, new object[] { 7 });
        Check("TypeBuilder: method", (int)t.GetProperty("Count").GetValue(c) == 12);
        Check("TypeBuilder: ToString override", c.ToString() == "Counter=12");
        object d = t.GetMethod("Make").Invoke(null, new object[] { 3 });
        Check("TypeBuilder: static factory (newobj own ctor)", d.GetType() == t && d.ToString() == "Counter=3");
        Check("TypeBuilder: static field", (int)t.GetField("Made").GetValue(null) == 2);
        Check("TypeBuilder: private field by reflection", (int)t.GetField("_count", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(c) == 12);

        // 2. a subclass of a real abstract class
        var sb = mb.DefineType("Dyn.Square", TypeAttributes.Public, typeof(EmitShape));
        var side = sb.DefineField("side", typeof(int), FieldAttributes.Public);
        var area = sb.DefineMethod("Area", MethodAttributes.Public | MethodAttributes.Virtual, typeof(int), Type.EmptyTypes);
        il = area.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, side); il.Emit(OpCodes.Dup); il.Emit(OpCodes.Mul); il.Emit(OpCodes.Ret);
        var st = sb.CreateType();
        var sq = (EmitShape)Activator.CreateInstance(st);
        st.GetField("side").SetValue(sq, 6);
        Check("TypeBuilder: override abstract", sq.Area() == 36);
        Check("TypeBuilder: inherited virtual", sq.Kind() == "shape");
        Check("TypeBuilder: is base", sq is EmitShape && typeof(EmitShape).IsAssignableFrom(st));

        // 3. an interface implementation, called through the interface
        var gb = mb.DefineType("Dyn.Greeter", TypeAttributes.Public, typeof(object), new[] { typeof(IEmitGreeter) });
        var greet = gb.DefineMethod("Greet", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot, typeof(string), new[] { typeof(string) });
        il = greet.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "Halo, "); il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(string).GetMethod("Concat", new[] { typeof(string), typeof(string) }));
        il.Emit(OpCodes.Ret);
        var g = (IEmitGreeter)Activator.CreateInstance(gb.CreateType());
        Check("TypeBuilder: interface call", g.Greet("Bogor") == "Halo, Bogor");

        // 4. delegate over a dynamic static method, exception handling, a loop
        var mt = mb.DefineType("Dyn.MathX", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var fact = mt.DefineMethod("Fact", MethodAttributes.Public | MethodAttributes.Static, typeof(long), new[] { typeof(int) });
        il = fact.GetILGenerator();
        var acc = il.DeclareLocal(typeof(long));
        var top = il.DefineLabel(); var done = il.DefineLabel();
        il.Emit(OpCodes.Ldc_I8, 1L); il.Emit(OpCodes.Stloc, acc);
        il.MarkLabel(top);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ble, done);
        il.Emit(OpCodes.Ldloc, acc); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Conv_I8); il.Emit(OpCodes.Mul); il.Emit(OpCodes.Stloc, acc);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Starg_S, (byte)0);
        il.Emit(OpCodes.Br, top);
        il.MarkLabel(done); il.Emit(OpCodes.Ldloc, acc); il.Emit(OpCodes.Ret);
        var safe = mt.DefineMethod("SafeDiv", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new[] { typeof(int), typeof(int) });
        il = safe.GetILGenerator();
        var r = il.DeclareLocal(typeof(int));
        il.BeginExceptionBlock();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Div); il.Emit(OpCodes.Stloc, r);
        il.BeginCatchBlock(typeof(DivideByZeroException));
        il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ldc_I4_M1); il.Emit(OpCodes.Stloc, r);
        il.EndExceptionBlock();
        il.Emit(OpCodes.Ldloc, r); il.Emit(OpCodes.Ret);
        var mtt = mt.CreateType();
        var f = (Func<int, long>)mtt.GetMethod("Fact").CreateDelegate(typeof(Func<int, long>));
        Check("TypeBuilder: delegate + loop", f(10) == 3628800L);
        Check("TypeBuilder: try/catch", (int)mtt.GetMethod("SafeDiv").Invoke(null, new object[] { 7, 0 }) == -1 && (int)mtt.GetMethod("SafeDiv").Invoke(null, new object[] { 8, 2 }) == 4);
        Check("TypeBuilder: module GetType", mb.GetType("Dyn.Counter") == t);

    }
}
