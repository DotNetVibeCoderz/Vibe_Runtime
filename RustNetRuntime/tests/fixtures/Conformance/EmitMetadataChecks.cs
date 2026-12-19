using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

namespace Conformance;

// System.Reflection.Emit with real metadata: value types and enums, nested
// types, generic types and methods, events, custom attributes, constants,
// parameter names, and PersistedAssemblyBuilder.Save -> Assembly.Load.
[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public sealed class EmitTagAttribute : Attribute
{
    public EmitTagAttribute(string name) { Name = name; }
    public string Name { get; }
    public int Level { get; set; }
}

static partial class Program
{
    static void EmitMetadataChecks()
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DynMeta"), AssemblyBuilderAccess.Run);
        var mb = ab.DefineDynamicModule("DynMeta");

        // 1. a value type: fields, a constructor, a method
        var pt = mb.DefineType("DynMeta.Point", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout, typeof(ValueType));
        var px = pt.DefineField("X", typeof(int), FieldAttributes.Public);
        var py = pt.DefineField("Y", typeof(int), FieldAttributes.Public);
        var pctor = pt.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new[] { typeof(int), typeof(int) });
        var il = pctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, px);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, py);
        il.Emit(OpCodes.Ret);
        var sum = pt.DefineMethod("Sum", MethodAttributes.Public, typeof(int), Type.EmptyTypes);
        il = sum.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, px); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, py); il.Emit(OpCodes.Add); il.Emit(OpCodes.Ret);
        var point = pt.CreateType()!;
        object p = Activator.CreateInstance(point, 3, 4)!;
        Check("Emit metadata: a value type", point.IsValueType && (int)point.GetMethod("Sum")!.Invoke(p, null)! == 7);

        // 2. an enum
        var eb = mb.DefineEnum("DynMeta.Leaf", TypeAttributes.Public, typeof(int));
        eb.DefineLiteral("Green", 2);
        eb.DefineLiteral("Brown", 5);
        var leaf = eb.CreateType()!;
        Check("Emit metadata: an enum", leaf.IsEnum && (int)leaf.GetField("Brown")!.GetValue(null)! == 5);

        // 3. a nested type
        var outer = mb.DefineType("DynMeta.Outer", TypeAttributes.Public);
        var inner = outer.DefineNestedType("Inner", TypeAttributes.NestedPublic);
        var get7 = inner.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes);
        il = get7.GetILGenerator(); il.Emit(OpCodes.Ldc_I4_7); il.Emit(OpCodes.Ret);
        var outerT = outer.CreateType()!;
        var innerT = inner.CreateType()!;
        Check("Emit metadata: a nested type",
            innerT.FullName == "DynMeta.Outer+Inner" && (int)innerT.GetMethod("Get")!.Invoke(null, null)! == 7 && outerT.GetNestedType("Inner") != null);

        // 4. a generic type: Box<T> { T Value; Box(T); T Get(); }
        var box = mb.DefineType("DynMeta.Box`1", TypeAttributes.Public);
        var T = box.DefineGenericParameters("T")[0];
        var value = box.DefineField("Value", T, FieldAttributes.Public);
        var boxOfT = box.MakeGenericType(T);
        var valueOnT = TypeBuilder.GetField(boxOfT, value);
        var bctor = box.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new Type[] { T });
        il = bctor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, valueOnT); il.Emit(OpCodes.Ret);
        var bget = box.DefineMethod("Get", MethodAttributes.Public, T, Type.EmptyTypes);
        il = bget.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, valueOnT); il.Emit(OpCodes.Ret);
        var boxDef = box.CreateType()!;
        var boxString = boxDef.MakeGenericType(typeof(string));
        object bs = Activator.CreateInstance(boxString, "daun")!;
        var boxInt = boxDef.MakeGenericType(typeof(int));
        object bi = Activator.CreateInstance(boxInt, 41)!;
        Check("Emit metadata: a generic type",
            boxDef.IsGenericTypeDefinition && (string)boxString.GetMethod("Get")!.Invoke(bs, null)! == "daun" && (int)boxInt.GetMethod("Get")!.Invoke(bi, null)! == 41);

        // 5. a generic method, called through a MethodSpec from another method
        var util = mb.DefineType("DynMeta.Util", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var echo = util.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Static);
        var U = echo.DefineGenericParameters("U")[0];
        echo.SetReturnType(U);
        echo.SetParameters(U);
        il = echo.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ret);
        var twice = util.DefineMethod("Twice", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new[] { typeof(int) });
        twice.DefineParameter(1, ParameterAttributes.None, "amount");
        il = twice.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, echo.MakeGenericMethod(typeof(int)));
        il.Emit(OpCodes.Ldc_I4_2); il.Emit(OpCodes.Mul); il.Emit(OpCodes.Ret);
        var utilT = util.CreateType()!;
        var twiceM = utilT.GetMethod("Twice")!;
        Check("Emit metadata: a generic method (MethodSpec)", (int)twiceM.Invoke(null, new object[] { 21 })! == 42);
        Check("Emit metadata: parameter names", twiceM.GetParameters()[0].Name == "amount");

        // 6. a generic type over a framework generic: Bag<T> { List<T> items; Add(T); int Count }
        var bag = mb.DefineType("DynMeta.Bag`1", TypeAttributes.Public);
        var BT = bag.DefineGenericParameters("T")[0];
        var listOfT = typeof(List<>).MakeGenericType(BT);
        var items = bag.DefineField("items", listOfT, FieldAttributes.Private);
        var itemsOnT = TypeBuilder.GetField(bag.MakeGenericType(BT), items);
        var bagCtor = bag.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes);
        il = bagCtor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Newobj, TypeBuilder.GetConstructor(listOfT, typeof(List<>).GetConstructor(Type.EmptyTypes)!));
        il.Emit(OpCodes.Stfld, itemsOnT); il.Emit(OpCodes.Ret);
        var bagAdd = bag.DefineMethod("Add", MethodAttributes.Public, typeof(void), new Type[] { BT });
        il = bagAdd.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, itemsOnT); il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, TypeBuilder.GetMethod(listOfT, typeof(List<>).GetMethod("Add")!)); il.Emit(OpCodes.Ret);
        var bagCount = bag.DefineMethod("get_Count", MethodAttributes.Public | MethodAttributes.SpecialName, typeof(int), Type.EmptyTypes);
        il = bagCount.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, itemsOnT);
        il.Emit(OpCodes.Callvirt, TypeBuilder.GetMethod(listOfT, typeof(List<>).GetMethod("get_Count")!)); il.Emit(OpCodes.Ret);
        bag.DefineProperty("Count", PropertyAttributes.None, typeof(int), null).SetGetMethod(bagCount);
        var bagT = bag.CreateType()!.MakeGenericType(typeof(string));
        object b = Activator.CreateInstance(bagT)!;
        bagT.GetMethod("Add")!.Invoke(b, new object[] { "a" });
        bagT.GetMethod("Add")!.Invoke(b, new object[] { "b" });
        Check("Emit metadata: a generic type over List<T>", (int)bagT.GetProperty("Count")!.GetValue(b)! == 2);

        // 7. an event backed by a delegate field, plus attributes and a constant
        var button = mb.DefineType("DynMeta.Button", TypeAttributes.Public);
        var handler = button.DefineField("_clicked", typeof(Action), FieldAttributes.Private);
        MethodBuilder Accessor(string name, string combine)
        {
            var m = button.DefineMethod(name, MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(void), new[] { typeof(Action) });
            var g = m.GetILGenerator();
            g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, handler); g.Emit(OpCodes.Ldarg_1);
            g.Emit(OpCodes.Call, typeof(Delegate).GetMethod(combine, new[] { typeof(Delegate), typeof(Delegate) })!);
            g.Emit(OpCodes.Castclass, typeof(Action)); g.Emit(OpCodes.Stfld, handler); g.Emit(OpCodes.Ret);
            return m;
        }
        var add = Accessor("add_Clicked", "Combine");
        var remove = Accessor("remove_Clicked", "Remove");
        var ev = button.DefineEvent("Clicked", EventAttributes.None, typeof(Action));
        ev.SetAddOnMethod(add);
        ev.SetRemoveOnMethod(remove);
        var fire = button.DefineMethod("Fire", MethodAttributes.Public, typeof(void), Type.EmptyTypes);
        il = fire.GetILGenerator();
        var none = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, handler); il.Emit(OpCodes.Brfalse_S, none);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, handler); il.Emit(OpCodes.Callvirt, typeof(Action).GetMethod("Invoke")!);
        il.MarkLabel(none); il.Emit(OpCodes.Ret);
        var tagCtor = typeof(EmitTagAttribute).GetConstructor(new[] { typeof(string) })!;
        button.SetCustomAttribute(new CustomAttributeBuilder(tagCtor, new object[] { "tombol" }, new[] { typeof(EmitTagAttribute).GetProperty("Level")! }, new object[] { 3 }));
        var answer = button.DefineField("Answer", typeof(int), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal);
        answer.SetConstant(42);
        var buttonT = button.CreateType()!;
        object btn = Activator.CreateInstance(buttonT)!;
        int clicks = 0;
        Action onClick = () => clicks++;
        buttonT.GetMethod("add_Clicked")!.Invoke(btn, new object[] { onClick });
        buttonT.GetMethod("Fire")!.Invoke(btn, null);
        buttonT.GetMethod("Fire")!.Invoke(btn, null);
        buttonT.GetMethod("remove_Clicked")!.Invoke(btn, new object[] { onClick });
        buttonT.GetMethod("Fire")!.Invoke(btn, null);
        Check("Emit metadata: an event's accessors", clicks == 2);
        var tags = buttonT.GetCustomAttributes(typeof(EmitTagAttribute), false);
        Check("Emit metadata: a custom attribute (ctor + named property)",
            tags.Length == 1 && ((EmitTagAttribute)tags[0]).Name == "tombol" && ((EmitTagAttribute)tags[0]).Level == 3);
        Check("Emit metadata: a constant field", (int)buttonT.GetField("Answer")!.GetValue(null)! == 42);

        // 8. PersistedAssemblyBuilder: Save to a stream, load the bytes, run
        var pab = new PersistedAssemblyBuilder(new AssemblyName("DynSaved"), typeof(object).Assembly);
        var pmb = pab.DefineDynamicModule("DynSaved");
        var calc = pmb.DefineType("DynSaved.Calc", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var addM = calc.DefineMethod("Add", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new[] { typeof(int), typeof(int) });
        il = addM.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Ret);
        var greet = calc.DefineMethod("Greet", MethodAttributes.Public | MethodAttributes.Static, typeof(string), new[] { typeof(string) });
        il = greet.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "halo "); il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(string).GetMethod("Concat", new[] { typeof(string), typeof(string) })!); il.Emit(OpCodes.Ret);
        var pbox = pmb.DefineType("DynSaved.Pair`1", TypeAttributes.Public);
        var PT = pbox.DefineGenericParameters("T")[0];
        var first = pbox.DefineField("First", PT, FieldAttributes.Public);
        calc.CreateType();
        pbox.CreateType();
        var stream = new MemoryStream();
        pab.Save(stream);
        byte[] image = stream.ToArray();
        var loaded = Assembly.Load(image);
        var calcT = loaded.GetType("DynSaved.Calc")!;
        Check("Emit metadata: PersistedAssemblyBuilder.Save writes a PE image", image.Length > 512 && image[0] == (byte)'M' && image[1] == (byte)'Z');
        Check("Emit metadata: the saved assembly loads and runs",
            (int)calcT.GetMethod("Add")!.Invoke(null, new object[] { 20, 22 })! == 42
            && (string)calcT.GetMethod("Greet")!.Invoke(null, new object[] { "kebun" })! == "halo kebun"
            && loaded.GetType("DynSaved.Pair`1")!.IsGenericTypeDefinition);
    }
}
