// System.Reflection.Emit for RustCLR: DynamicMethod + ILGenerator.
//
// ILGenerator writes real IL bytes. Every member it is handed (a Type, a
// method, a field, a string) is appended to a token list and the IL gets
// "row k" of the matching table (TypeRef 0x01, Field 0x04, MethodDef 0x06,
// user string 0x70), k - 1 being its index. EmitPal.Define hands bytes, list
// and signature to the runtime, which gives the method an assembly of its own
// whose tables say exactly that - so the interpreter (and the JIT tier) run it
// like any method read from a file. AssemblyBuilder / ModuleBuilder /
// TypeBuilder build whole classes the same way: the builders of one type share
// a token table, and EmitPal.DefineType hands fields, methods, constructors and
// properties to the runtime in one step (members of the type itself travel as
// EmitOwn / EmitSelf markers). A type that needs real metadata -- generic
// parameters, nesting, a value type or enum, events, custom attributes,
// constants -- is written as an assembly image instead (EmitMeta.cs) and
// loaded; PersistedAssemblyBuilder saves such an image. Not here: calli
// signatures, two types that refer to each other before either is created
// (except in a PersistedAssemblyBuilder, which writes them together).
#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace System.Reflection.Emit
{
    public enum OperandType
    {
        InlineBrTarget = 0,
        InlineField = 1,
        InlineI = 2,
        InlineI8 = 3,
        InlineMethod = 4,
        InlineNone = 5,
        InlinePhi = 6,
        InlineR = 7,
        InlineSig = 9,
        InlineString = 10,
        InlineSwitch = 11,
        InlineTok = 12,
        InlineType = 13,
        InlineVar = 14,
        ShortInlineBrTarget = 15,
        ShortInlineI = 16,
        ShortInlineR = 17,
        ShortInlineVar = 18,
    }
    public enum FlowControl
    {
        Branch = 0,
        Break = 1,
        Call = 2,
        Cond_Branch = 3,
        Meta = 4,
        Next = 5,
        Phi = 6,
        Return = 7,
        Throw = 8,
    }
    public enum OpCodeType
    {
        Annotation = 0,
        Macro = 1,
        Nternal = 2,
        Objmodel = 3,
        Prefix = 4,
        Primitive = 5,
    }
    public enum StackBehaviour
    {
        Pop0 = 0,
        Pop1 = 1,
        Pop1_pop1 = 2,
        Popi = 3,
        Popi_pop1 = 4,
        Popi_popi = 5,
        Popi_popi8 = 6,
        Popi_popi_popi = 7,
        Popi_popr4 = 8,
        Popi_popr8 = 9,
        Popref = 10,
        Popref_pop1 = 11,
        Popref_popi = 12,
        Popref_popi_popi = 13,
        Popref_popi_popi8 = 14,
        Popref_popi_popr4 = 15,
        Popref_popi_popr8 = 16,
        Popref_popi_popref = 17,
        Push0 = 18,
        Push1 = 19,
        Push1_push1 = 20,
        Pushi = 21,
        Pushi8 = 22,
        Pushr4 = 23,
        Pushr8 = 24,
        Pushref = 25,
        Varpop = 26,
        Varpush = 27,
        Popref_popi_pop1 = 28,
    }

    public readonly struct OpCode : IEquatable<OpCode>
    {
        private readonly string _name;
        private readonly short _value;
        private readonly int _size;
        private readonly OperandType _operand;
        private readonly FlowControl _flow;
        private readonly OpCodeType _type;
        private readonly StackBehaviour _pop, _push;

        internal OpCode(string name, short value, int size, OperandType operand, FlowControl flow, OpCodeType type, StackBehaviour pop, StackBehaviour push)
        {
            _name = name; _value = value; _size = size; _operand = operand; _flow = flow; _type = type; _pop = pop; _push = push;
        }

        public string? Name => _name;
        public short Value => _value;
        public int Size => _size;
        public OperandType OperandType => _operand;
        public FlowControl FlowControl => _flow;
        public OpCodeType OpCodeType => _type;
        public StackBehaviour StackBehaviourPop => _pop;
        public StackBehaviour StackBehaviourPush => _push;
        public int EvaluationStackDelta => Delta(_push) - Delta(_pop);

        internal static int Delta(StackBehaviour b)
        {
            switch (b)
            {
                case StackBehaviour.Pop0: case StackBehaviour.Push0: case StackBehaviour.Varpop: case StackBehaviour.Varpush: return 0;
                case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: case StackBehaviour.Push1: case StackBehaviour.Pushi: case StackBehaviour.Pushi8: case StackBehaviour.Pushr4: case StackBehaviour.Pushr8: case StackBehaviour.Pushref: return 1;
                case StackBehaviour.Push1_push1: case StackBehaviour.Pop1_pop1: case StackBehaviour.Popi_pop1: case StackBehaviour.Popi_popi: case StackBehaviour.Popi_popi8: case StackBehaviour.Popi_popr4: case StackBehaviour.Popi_popr8: case StackBehaviour.Popref_pop1: case StackBehaviour.Popref_popi: return 2;
                default: return 3;
            }
        }

        public bool Equals(OpCode obj) => obj._value == _value;
        public override bool Equals(object? obj) => obj is OpCode o && Equals(o);
        public override int GetHashCode() => _value;
        public static bool operator ==(OpCode a, OpCode b) => a.Equals(b);
        public static bool operator !=(OpCode a, OpCode b) => !a.Equals(b);
        public override string? ToString() => _name;
    }

    public class OpCodes
    {
        private OpCodes() { }
        public static readonly OpCode Nop = new OpCode("nop", unchecked((short)0x0000), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Break = new OpCode("break", unchecked((short)0x0001), 1, OperandType.InlineNone, FlowControl.Break, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Ldarg_0 = new OpCode("ldarg.0", unchecked((short)0x0002), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldarg_1 = new OpCode("ldarg.1", unchecked((short)0x0003), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldarg_2 = new OpCode("ldarg.2", unchecked((short)0x0004), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldarg_3 = new OpCode("ldarg.3", unchecked((short)0x0005), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloc_0 = new OpCode("ldloc.0", unchecked((short)0x0006), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloc_1 = new OpCode("ldloc.1", unchecked((short)0x0007), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloc_2 = new OpCode("ldloc.2", unchecked((short)0x0008), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloc_3 = new OpCode("ldloc.3", unchecked((short)0x0009), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Stloc_0 = new OpCode("stloc.0", unchecked((short)0x000A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Stloc_1 = new OpCode("stloc.1", unchecked((short)0x000B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Stloc_2 = new OpCode("stloc.2", unchecked((short)0x000C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Stloc_3 = new OpCode("stloc.3", unchecked((short)0x000D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Ldarg_S = new OpCode("ldarg.s", unchecked((short)0x000E), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldarga_S = new OpCode("ldarga.s", unchecked((short)0x000F), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Starg_S = new OpCode("starg.s", unchecked((short)0x0010), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Ldloc_S = new OpCode("ldloc.s", unchecked((short)0x0011), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloca_S = new OpCode("ldloca.s", unchecked((short)0x0012), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Stloc_S = new OpCode("stloc.s", unchecked((short)0x0013), 1, OperandType.ShortInlineVar, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Ldnull = new OpCode("ldnull", unchecked((short)0x0014), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushref);
        public static readonly OpCode Ldc_I4_M1 = new OpCode("ldc.i4.m1", unchecked((short)0x0015), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_0 = new OpCode("ldc.i4.0", unchecked((short)0x0016), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_1 = new OpCode("ldc.i4.1", unchecked((short)0x0017), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_2 = new OpCode("ldc.i4.2", unchecked((short)0x0018), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_3 = new OpCode("ldc.i4.3", unchecked((short)0x0019), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_4 = new OpCode("ldc.i4.4", unchecked((short)0x001A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_5 = new OpCode("ldc.i4.5", unchecked((short)0x001B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_6 = new OpCode("ldc.i4.6", unchecked((short)0x001C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_7 = new OpCode("ldc.i4.7", unchecked((short)0x001D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_8 = new OpCode("ldc.i4.8", unchecked((short)0x001E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4_S = new OpCode("ldc.i4.s", unchecked((short)0x001F), 1, OperandType.ShortInlineI, FlowControl.Next, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I4 = new OpCode("ldc.i4", unchecked((short)0x0020), 1, OperandType.InlineI, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldc_I8 = new OpCode("ldc.i8", unchecked((short)0x0021), 1, OperandType.InlineI8, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi8);
        public static readonly OpCode Ldc_R4 = new OpCode("ldc.r4", unchecked((short)0x0022), 1, OperandType.ShortInlineR, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushr4);
        public static readonly OpCode Ldc_R8 = new OpCode("ldc.r8", unchecked((short)0x0023), 1, OperandType.InlineR, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushr8);
        public static readonly OpCode Dup = new OpCode("dup", unchecked((short)0x0025), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push1_push1);
        public static readonly OpCode Pop = new OpCode("pop", unchecked((short)0x0026), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Jmp = new OpCode("jmp", unchecked((short)0x0027), 1, OperandType.InlineMethod, FlowControl.Call, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Call = new OpCode("call", unchecked((short)0x0028), 1, OperandType.InlineMethod, FlowControl.Call, OpCodeType.Primitive, StackBehaviour.Varpop, StackBehaviour.Varpush);
        public static readonly OpCode Calli = new OpCode("calli", unchecked((short)0x0029), 1, OperandType.InlineSig, FlowControl.Call, OpCodeType.Primitive, StackBehaviour.Varpop, StackBehaviour.Varpush);
        public static readonly OpCode Ret = new OpCode("ret", unchecked((short)0x002A), 1, OperandType.InlineNone, FlowControl.Return, OpCodeType.Primitive, StackBehaviour.Varpop, StackBehaviour.Push0);
        public static readonly OpCode Br_S = new OpCode("br.s", unchecked((short)0x002B), 1, OperandType.ShortInlineBrTarget, FlowControl.Branch, OpCodeType.Macro, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Brfalse_S = new OpCode("brfalse.s", unchecked((short)0x002C), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Brtrue_S = new OpCode("brtrue.s", unchecked((short)0x002D), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Beq_S = new OpCode("beq.s", unchecked((short)0x002E), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bge_S = new OpCode("bge.s", unchecked((short)0x002F), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bgt_S = new OpCode("bgt.s", unchecked((short)0x0030), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Ble_S = new OpCode("ble.s", unchecked((short)0x0031), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Blt_S = new OpCode("blt.s", unchecked((short)0x0032), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bne_Un_S = new OpCode("bne.un.s", unchecked((short)0x0033), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bge_Un_S = new OpCode("bge.un.s", unchecked((short)0x0034), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bgt_Un_S = new OpCode("bgt.un.s", unchecked((short)0x0035), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Ble_Un_S = new OpCode("ble.un.s", unchecked((short)0x0036), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Blt_Un_S = new OpCode("blt.un.s", unchecked((short)0x0037), 1, OperandType.ShortInlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Br = new OpCode("br", unchecked((short)0x0038), 1, OperandType.InlineBrTarget, FlowControl.Branch, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Brfalse = new OpCode("brfalse", unchecked((short)0x0039), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Brtrue = new OpCode("brtrue", unchecked((short)0x003A), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Beq = new OpCode("beq", unchecked((short)0x003B), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bge = new OpCode("bge", unchecked((short)0x003C), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bgt = new OpCode("bgt", unchecked((short)0x003D), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Ble = new OpCode("ble", unchecked((short)0x003E), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Blt = new OpCode("blt", unchecked((short)0x003F), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bne_Un = new OpCode("bne.un", unchecked((short)0x0040), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bge_Un = new OpCode("bge.un", unchecked((short)0x0041), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Bgt_Un = new OpCode("bgt.un", unchecked((short)0x0042), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Ble_Un = new OpCode("ble.un", unchecked((short)0x0043), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Blt_Un = new OpCode("blt.un", unchecked((short)0x0044), 1, OperandType.InlineBrTarget, FlowControl.Cond_Branch, OpCodeType.Macro, StackBehaviour.Pop1_pop1, StackBehaviour.Push0);
        public static readonly OpCode Switch = new OpCode("switch", unchecked((short)0x0045), 1, OperandType.InlineSwitch, FlowControl.Cond_Branch, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Ldind_I1 = new OpCode("ldind.i1", unchecked((short)0x0046), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_U1 = new OpCode("ldind.u1", unchecked((short)0x0047), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_I2 = new OpCode("ldind.i2", unchecked((short)0x0048), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_U2 = new OpCode("ldind.u2", unchecked((short)0x0049), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_I4 = new OpCode("ldind.i4", unchecked((short)0x004A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_U4 = new OpCode("ldind.u4", unchecked((short)0x004B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_I8 = new OpCode("ldind.i8", unchecked((short)0x004C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi8);
        public static readonly OpCode Ldind_I = new OpCode("ldind.i", unchecked((short)0x004D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldind_R4 = new OpCode("ldind.r4", unchecked((short)0x004E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushr4);
        public static readonly OpCode Ldind_R8 = new OpCode("ldind.r8", unchecked((short)0x004F), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushr8);
        public static readonly OpCode Ldind_Ref = new OpCode("ldind.ref", unchecked((short)0x0050), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushref);
        public static readonly OpCode Stind_Ref = new OpCode("stind.ref", unchecked((short)0x0051), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stind_I1 = new OpCode("stind.i1", unchecked((short)0x0052), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stind_I2 = new OpCode("stind.i2", unchecked((short)0x0053), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stind_I4 = new OpCode("stind.i4", unchecked((short)0x0054), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stind_I8 = new OpCode("stind.i8", unchecked((short)0x0055), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi8, StackBehaviour.Push0);
        public static readonly OpCode Stind_R4 = new OpCode("stind.r4", unchecked((short)0x0056), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popr4, StackBehaviour.Push0);
        public static readonly OpCode Stind_R8 = new OpCode("stind.r8", unchecked((short)0x0057), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popr8, StackBehaviour.Push0);
        public static readonly OpCode Add = new OpCode("add", unchecked((short)0x0058), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Sub = new OpCode("sub", unchecked((short)0x0059), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Mul = new OpCode("mul", unchecked((short)0x005A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Div = new OpCode("div", unchecked((short)0x005B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Div_Un = new OpCode("div.un", unchecked((short)0x005C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Rem = new OpCode("rem", unchecked((short)0x005D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Rem_Un = new OpCode("rem.un", unchecked((short)0x005E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode And = new OpCode("and", unchecked((short)0x005F), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Or = new OpCode("or", unchecked((short)0x0060), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Xor = new OpCode("xor", unchecked((short)0x0061), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Shl = new OpCode("shl", unchecked((short)0x0062), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Shr = new OpCode("shr", unchecked((short)0x0063), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Shr_Un = new OpCode("shr.un", unchecked((short)0x0064), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Neg = new OpCode("neg", unchecked((short)0x0065), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push1);
        public static readonly OpCode Not = new OpCode("not", unchecked((short)0x0066), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push1);
        public static readonly OpCode Conv_I1 = new OpCode("conv.i1", unchecked((short)0x0067), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_I2 = new OpCode("conv.i2", unchecked((short)0x0068), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_I4 = new OpCode("conv.i4", unchecked((short)0x0069), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_I8 = new OpCode("conv.i8", unchecked((short)0x006A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Conv_R4 = new OpCode("conv.r4", unchecked((short)0x006B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushr4);
        public static readonly OpCode Conv_R8 = new OpCode("conv.r8", unchecked((short)0x006C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushr8);
        public static readonly OpCode Conv_U4 = new OpCode("conv.u4", unchecked((short)0x006D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_U8 = new OpCode("conv.u8", unchecked((short)0x006E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Callvirt = new OpCode("callvirt", unchecked((short)0x006F), 1, OperandType.InlineMethod, FlowControl.Call, OpCodeType.Objmodel, StackBehaviour.Varpop, StackBehaviour.Varpush);
        public static readonly OpCode Cpobj = new OpCode("cpobj", unchecked((short)0x0070), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Ldobj = new OpCode("ldobj", unchecked((short)0x0071), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popi, StackBehaviour.Push1);
        public static readonly OpCode Ldstr = new OpCode("ldstr", unchecked((short)0x0072), 1, OperandType.InlineString, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Pop0, StackBehaviour.Pushref);
        public static readonly OpCode Newobj = new OpCode("newobj", unchecked((short)0x0073), 1, OperandType.InlineMethod, FlowControl.Call, OpCodeType.Objmodel, StackBehaviour.Varpop, StackBehaviour.Pushref);
        public static readonly OpCode Castclass = new OpCode("castclass", unchecked((short)0x0074), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Pushref);
        public static readonly OpCode Isinst = new OpCode("isinst", unchecked((short)0x0075), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Pushi);
        public static readonly OpCode Conv_R_Un = new OpCode("conv.r.un", unchecked((short)0x0076), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushr8);
        public static readonly OpCode Unbox = new OpCode("unbox", unchecked((short)0x0079), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popref, StackBehaviour.Pushi);
        public static readonly OpCode Throw = new OpCode("throw", unchecked((short)0x007A), 1, OperandType.InlineNone, FlowControl.Throw, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Push0);
        public static readonly OpCode Ldfld = new OpCode("ldfld", unchecked((short)0x007B), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Push1);
        public static readonly OpCode Ldflda = new OpCode("ldflda", unchecked((short)0x007C), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Pushi);
        public static readonly OpCode Stfld = new OpCode("stfld", unchecked((short)0x007D), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_pop1, StackBehaviour.Push0);
        public static readonly OpCode Ldsfld = new OpCode("ldsfld", unchecked((short)0x007E), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldsflda = new OpCode("ldsflda", unchecked((short)0x007F), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Stsfld = new OpCode("stsfld", unchecked((short)0x0080), 1, OperandType.InlineField, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Stobj = new OpCode("stobj", unchecked((short)0x0081), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_pop1, StackBehaviour.Push0);
        public static readonly OpCode Conv_Ovf_I1_Un = new OpCode("conv.ovf.i1.un", unchecked((short)0x0082), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I2_Un = new OpCode("conv.ovf.i2.un", unchecked((short)0x0083), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I4_Un = new OpCode("conv.ovf.i4.un", unchecked((short)0x0084), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I8_Un = new OpCode("conv.ovf.i8.un", unchecked((short)0x0085), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Conv_Ovf_U1_Un = new OpCode("conv.ovf.u1.un", unchecked((short)0x0086), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U2_Un = new OpCode("conv.ovf.u2.un", unchecked((short)0x0087), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U4_Un = new OpCode("conv.ovf.u4.un", unchecked((short)0x0088), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U8_Un = new OpCode("conv.ovf.u8.un", unchecked((short)0x0089), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Conv_Ovf_I_Un = new OpCode("conv.ovf.i.un", unchecked((short)0x008A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U_Un = new OpCode("conv.ovf.u.un", unchecked((short)0x008B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Box = new OpCode("box", unchecked((short)0x008C), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushref);
        public static readonly OpCode Newarr = new OpCode("newarr", unchecked((short)0x008D), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popi, StackBehaviour.Pushref);
        public static readonly OpCode Ldlen = new OpCode("ldlen", unchecked((short)0x008E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Pushi);
        public static readonly OpCode Ldelema = new OpCode("ldelema", unchecked((short)0x008F), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_I1 = new OpCode("ldelem.i1", unchecked((short)0x0090), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_U1 = new OpCode("ldelem.u1", unchecked((short)0x0091), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_I2 = new OpCode("ldelem.i2", unchecked((short)0x0092), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_U2 = new OpCode("ldelem.u2", unchecked((short)0x0093), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_I4 = new OpCode("ldelem.i4", unchecked((short)0x0094), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_U4 = new OpCode("ldelem.u4", unchecked((short)0x0095), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_I8 = new OpCode("ldelem.i8", unchecked((short)0x0096), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi8);
        public static readonly OpCode Ldelem_I = new OpCode("ldelem.i", unchecked((short)0x0097), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushi);
        public static readonly OpCode Ldelem_R4 = new OpCode("ldelem.r4", unchecked((short)0x0098), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushr4);
        public static readonly OpCode Ldelem_R8 = new OpCode("ldelem.r8", unchecked((short)0x0099), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushr8);
        public static readonly OpCode Ldelem_Ref = new OpCode("ldelem.ref", unchecked((short)0x009A), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Pushref);
        public static readonly OpCode Stelem_I = new OpCode("stelem.i", unchecked((short)0x009B), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stelem_I1 = new OpCode("stelem.i1", unchecked((short)0x009C), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stelem_I2 = new OpCode("stelem.i2", unchecked((short)0x009D), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stelem_I4 = new OpCode("stelem.i4", unchecked((short)0x009E), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Stelem_I8 = new OpCode("stelem.i8", unchecked((short)0x009F), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popi8, StackBehaviour.Push0);
        public static readonly OpCode Stelem_R4 = new OpCode("stelem.r4", unchecked((short)0x00A0), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popr4, StackBehaviour.Push0);
        public static readonly OpCode Stelem_R8 = new OpCode("stelem.r8", unchecked((short)0x00A1), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popr8, StackBehaviour.Push0);
        public static readonly OpCode Stelem_Ref = new OpCode("stelem.ref", unchecked((short)0x00A2), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_popref, StackBehaviour.Push0);
        public static readonly OpCode Ldelem = new OpCode("ldelem", unchecked((short)0x00A3), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi, StackBehaviour.Push1);
        public static readonly OpCode Stelem = new OpCode("stelem", unchecked((short)0x00A4), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref_popi_pop1, StackBehaviour.Push0);
        public static readonly OpCode Unbox_Any = new OpCode("unbox.any", unchecked((short)0x00A5), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popref, StackBehaviour.Push1);
        public static readonly OpCode Conv_Ovf_I1 = new OpCode("conv.ovf.i1", unchecked((short)0x00B3), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U1 = new OpCode("conv.ovf.u1", unchecked((short)0x00B4), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I2 = new OpCode("conv.ovf.i2", unchecked((short)0x00B5), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U2 = new OpCode("conv.ovf.u2", unchecked((short)0x00B6), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I4 = new OpCode("conv.ovf.i4", unchecked((short)0x00B7), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U4 = new OpCode("conv.ovf.u4", unchecked((short)0x00B8), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I8 = new OpCode("conv.ovf.i8", unchecked((short)0x00B9), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Conv_Ovf_U8 = new OpCode("conv.ovf.u8", unchecked((short)0x00BA), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi8);
        public static readonly OpCode Refanyval = new OpCode("refanyval", unchecked((short)0x00C2), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Ckfinite = new OpCode("ckfinite", unchecked((short)0x00C3), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushr8);
        public static readonly OpCode Mkrefany = new OpCode("mkrefany", unchecked((short)0x00C6), 1, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Push1);
        public static readonly OpCode Ldtoken = new OpCode("ldtoken", unchecked((short)0x00D0), 1, OperandType.InlineTok, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Conv_U2 = new OpCode("conv.u2", unchecked((short)0x00D1), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_U1 = new OpCode("conv.u1", unchecked((short)0x00D2), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_I = new OpCode("conv.i", unchecked((short)0x00D3), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_I = new OpCode("conv.ovf.i", unchecked((short)0x00D4), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Conv_Ovf_U = new OpCode("conv.ovf.u", unchecked((short)0x00D5), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Add_Ovf = new OpCode("add.ovf", unchecked((short)0x00D6), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Add_Ovf_Un = new OpCode("add.ovf.un", unchecked((short)0x00D7), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Mul_Ovf = new OpCode("mul.ovf", unchecked((short)0x00D8), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Mul_Ovf_Un = new OpCode("mul.ovf.un", unchecked((short)0x00D9), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Sub_Ovf = new OpCode("sub.ovf", unchecked((short)0x00DA), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Sub_Ovf_Un = new OpCode("sub.ovf.un", unchecked((short)0x00DB), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Push1);
        public static readonly OpCode Endfinally = new OpCode("endfinally", unchecked((short)0x00DC), 1, OperandType.InlineNone, FlowControl.Return, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Leave = new OpCode("leave", unchecked((short)0x00DD), 1, OperandType.InlineBrTarget, FlowControl.Branch, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Leave_S = new OpCode("leave.s", unchecked((short)0x00DE), 1, OperandType.ShortInlineBrTarget, FlowControl.Branch, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Stind_I = new OpCode("stind.i", unchecked((short)0x00DF), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Conv_U = new OpCode("conv.u", unchecked((short)0x00E0), 1, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Prefix7 = new OpCode("prefix7", unchecked((short)0x00F8), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix6 = new OpCode("prefix6", unchecked((short)0x00F9), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix5 = new OpCode("prefix5", unchecked((short)0x00FA), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix4 = new OpCode("prefix4", unchecked((short)0x00FB), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix3 = new OpCode("prefix3", unchecked((short)0x00FC), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix2 = new OpCode("prefix2", unchecked((short)0x00FD), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefix1 = new OpCode("prefix1", unchecked((short)0x00FE), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Prefixref = new OpCode("prefixref", unchecked((short)0x00FF), 1, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Nternal, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Arglist = new OpCode("arglist", unchecked((short)0xFE00), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ceq = new OpCode("ceq", unchecked((short)0xFE01), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Pushi);
        public static readonly OpCode Cgt = new OpCode("cgt", unchecked((short)0xFE02), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Pushi);
        public static readonly OpCode Cgt_Un = new OpCode("cgt.un", unchecked((short)0xFE03), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Pushi);
        public static readonly OpCode Clt = new OpCode("clt", unchecked((short)0xFE04), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Pushi);
        public static readonly OpCode Clt_Un = new OpCode("clt.un", unchecked((short)0xFE05), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1_pop1, StackBehaviour.Pushi);
        public static readonly OpCode Ldftn = new OpCode("ldftn", unchecked((short)0xFE06), 2, OperandType.InlineMethod, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Ldvirtftn = new OpCode("ldvirtftn", unchecked((short)0xFE07), 2, OperandType.InlineMethod, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popref, StackBehaviour.Pushi);
        public static readonly OpCode Ldarg = new OpCode("ldarg", unchecked((short)0xFE09), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldarga = new OpCode("ldarga", unchecked((short)0xFE0A), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Starg = new OpCode("starg", unchecked((short)0xFE0B), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Ldloc = new OpCode("ldloc", unchecked((short)0xFE0C), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Push1);
        public static readonly OpCode Ldloca = new OpCode("ldloca", unchecked((short)0xFE0D), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Stloc = new OpCode("stloc", unchecked((short)0xFE0E), 2, OperandType.InlineVar, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Push0);
        public static readonly OpCode Localloc = new OpCode("localloc", unchecked((short)0xFE0F), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Pushi);
        public static readonly OpCode Endfilter = new OpCode("endfilter", unchecked((short)0xFE11), 2, OperandType.InlineNone, FlowControl.Return, OpCodeType.Primitive, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Unaligned = new OpCode("unaligned.", unchecked((short)0xFE12), 2, OperandType.ShortInlineI, FlowControl.Meta, OpCodeType.Prefix, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Volatile = new OpCode("volatile.", unchecked((short)0xFE13), 2, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Prefix, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Tailcall = new OpCode("tail.", unchecked((short)0xFE14), 2, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Prefix, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Initobj = new OpCode("initobj", unchecked((short)0xFE15), 2, OperandType.InlineType, FlowControl.Next, OpCodeType.Objmodel, StackBehaviour.Popi, StackBehaviour.Push0);
        public static readonly OpCode Constrained = new OpCode("constrained.", unchecked((short)0xFE16), 2, OperandType.InlineType, FlowControl.Meta, OpCodeType.Prefix, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Cpblk = new OpCode("cpblk", unchecked((short)0xFE17), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Initblk = new OpCode("initblk", unchecked((short)0xFE18), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Popi_popi_popi, StackBehaviour.Push0);
        public static readonly OpCode Rethrow = new OpCode("rethrow", unchecked((short)0xFE1A), 2, OperandType.InlineNone, FlowControl.Throw, OpCodeType.Objmodel, StackBehaviour.Pop0, StackBehaviour.Push0);
        public static readonly OpCode Sizeof = new OpCode("sizeof", unchecked((short)0xFE1C), 2, OperandType.InlineType, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop0, StackBehaviour.Pushi);
        public static readonly OpCode Refanytype = new OpCode("refanytype", unchecked((short)0xFE1D), 2, OperandType.InlineNone, FlowControl.Next, OpCodeType.Primitive, StackBehaviour.Pop1, StackBehaviour.Pushi);
        public static readonly OpCode Readonly = new OpCode("readonly.", unchecked((short)0xFE1E), 2, OperandType.InlineNone, FlowControl.Meta, OpCodeType.Prefix, StackBehaviour.Pop0, StackBehaviour.Push0);

        public static bool TakesSingleByteArgument(OpCode inst)
        {
            switch (inst.OperandType)
            {
                case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: return true;
                default: return false;
            }
        }
    }

    public readonly struct Label : IEquatable<Label>
    {
        internal readonly int Id;
        internal Label(int id) { Id = id; }
        public bool Equals(Label obj) => obj.Id == Id;
        public override bool Equals(object? obj) => obj is Label l && Equals(l);
        public override int GetHashCode() => Id;
        public static bool operator ==(Label a, Label b) => a.Equals(b);
        public static bool operator !=(Label a, Label b) => !a.Equals(b);
    }

    public sealed class LocalBuilder
    {
        private readonly int _index;
        private readonly Type _type;
        private readonly bool _pinned;
        internal LocalBuilder(int index, Type type, bool pinned) { _index = index; _type = type; _pinned = pinned; }
        public int LocalIndex => _index;
        public Type LocalType => _type;
        public bool IsPinned => _pinned;
        public void SetLocalSymInfo(string name) { }
        public override string ToString() => _type.Name + " (" + _index.ToString() + ")";
    }

    /// <summary>A token table, one per DynamicMethod or shared by a TypeBuilder's methods.</summary>
    internal sealed class EmitTokens
    {
        internal object[] Items = new object[8];
        internal int Count;
        internal int Add(object o)
        {
            for (int k = 0; k < Count; k++)
                if (ReferenceEquals(Items[k], o)) return k + 1;
            if (Count == Items.Length) Array.Resize(ref Items, Items.Length * 2);
            Items[Count++] = o;
            return Count;
        }
    }

    /// <summary>Stands for the type being defined in a signature handed to the runtime.</summary>
    internal sealed class EmitSelf { }

    /// <summary>A member of the type being defined, as a token: Kind 0 the type, 1 a field, 2 a method.</summary>
    internal sealed class EmitOwn
    {
        public int Kind;
        public int Index;
        public EmitOwn(int kind, int index) { Kind = kind; Index = index; }
    }

    internal static class EmitPal
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern Type DefineType(object self, string name, string ns, Type? parent, Type[] interfaces, int flags,
            string[] fieldNames, Type[] fieldTypes, int[] fieldFlags,
            string[] methodNames, int[] methodFlags, Type?[] returnTypes, object[] parameterTypes, object[] il, int[] ilLength,
            object[] locals, int[] maxStack, int[] initLocals, object[] clauses, int[] clauseCount,
            object[] tokens, int tokenCount, string[] propertyNames, int[] getters, int[] setters);
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int Bind(object builder, Type type, int kind, int index);
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int Define(MethodInfo self, string name, Type? returnType, Type[]? parameterTypes, byte[] il, int ilLength, Type[] locals, int maxStack, bool initLocals, object[] tokens, int tokenCount, int[] clauses, int clauseCount, Type? owner, int declared);
    }

    public class ILGenerator
    {
        private byte[] _il = new byte[64];
        private int _length;
        private readonly EmitTokens _t;
        private readonly List<Type> _locals = new List<Type>();
        private int[] _labels = new int[8];
        private int _labelCount;
        // (position of the operand, label id, end of the instruction, operand size)
        private readonly List<int> _fixups = new List<int>();
        private int _depth, _maxDepth;
        private readonly List<Block> _blocks = new List<Block>();
        private readonly List<int> _clauses = new List<int>();
        private int _clauseCount;
        private readonly MethodInfo? _self;

        private sealed class Block
        {
            public int TryStart;
            public int TryEnd = -1;
            public Label End;
            public int HandlerStart = -1;
            public int Kind = -1;
            public int Extra;
            public int FilterStart = -1;
        }

        internal ILGenerator(MethodInfo? self) : this(self, new EmitTokens()) { }
        internal ILGenerator(MethodInfo? self, EmitTokens tokens) { _self = self; _t = tokens; }

        internal byte[] Bytes => _il;
        internal int Length => _length;
        internal object[] Tokens => _t.Items;
        internal int TokenCount => _t.Count;
        internal int MaxStack => _maxDepth + 8;
        internal int[] Clauses => _clauses.ToArray();
        internal int ClauseCount => _clauseCount;
        internal Type[] LocalTypes => _locals.ToArray();

        public virtual int ILOffset => _length;

        private void Need(int n)
        {
            if (_length + n <= _il.Length) return;
            int size = _il.Length * 2;
            while (size < _length + n) size *= 2;
            var bigger = new byte[size];
            Array.Copy(_il, bigger, _length);
            _il = bigger;
        }

        private void Byte(byte b) { Need(1); _il[_length++] = b; }
        private void Int16(short v) { Need(2); _il[_length++] = (byte)v; _il[_length++] = (byte)(v >> 8); }
        private void Int32(int v) { Need(4); for (int k = 0; k < 4; k++) _il[_length++] = (byte)(v >> (8 * k)); }
        private void Int64(long v) { Need(8); for (int k = 0; k < 8; k++) _il[_length++] = (byte)(v >> (8 * k)); }

        private void Op(OpCode op)
        {
            if (op.Size == 2) { Byte((byte)(op.Value >> 8)); Byte((byte)op.Value); }
            else Byte((byte)op.Value);
            if (op.StackBehaviourPop != StackBehaviour.Varpop) _depth -= OpCode.Delta(op.StackBehaviourPop);
            if (op.StackBehaviourPush != StackBehaviour.Varpush) _depth += OpCode.Delta(op.StackBehaviourPush);
            if (_depth < 0) _depth = 0;
            if (_depth > _maxDepth) _maxDepth = _depth;
        }

        private int Token(object o, int table)
        {
            return table | _t.Add(o);
        }

        public virtual void Emit(OpCode opcode) => Op(opcode);
        public virtual void Emit(OpCode opcode, byte arg) { Op(opcode); Byte(arg); }
        public void Emit(OpCode opcode, sbyte arg) { Op(opcode); Byte((byte)arg); }
        public virtual void Emit(OpCode opcode, short arg) { Op(opcode); Int16(arg); }
        public virtual void Emit(OpCode opcode, int arg)
        {
            Op(opcode);
            switch (opcode.OperandType)
            {
                case OperandType.ShortInlineI: case OperandType.ShortInlineVar: case OperandType.ShortInlineBrTarget: Byte((byte)arg); break;
                case OperandType.InlineVar: Int16((short)arg); break;
                default: Int32(arg); break;
            }
        }
        public virtual void Emit(OpCode opcode, long arg) { Op(opcode); Int64(arg); }
        public virtual void Emit(OpCode opcode, float arg) { Op(opcode); Int32(BitConverter.SingleToInt32Bits(arg)); }
        public virtual void Emit(OpCode opcode, double arg) { Op(opcode); Int64(BitConverter.DoubleToInt64Bits(arg)); }
        public virtual void Emit(OpCode opcode, string str) { Op(opcode); Int32(Token(str, 0x70000000)); }
        public virtual void Emit(OpCode opcode, Type cls) { Op(opcode); Int32(Token(cls, 0x01000000)); }
        public virtual void Emit(OpCode opcode, FieldInfo field) { Op(opcode); Int32(Token(field, 0x04000000)); }
        public virtual void Emit(OpCode opcode, ConstructorInfo con)
        {
            Op(opcode);
            Int32(Token(con, 0x06000000));
            // Arguments are not subtracted: the estimate only sizes the stack,
            // and an overestimate is harmless.
            if (opcode == OpCodes.Newobj) _depth += 1;
            Track();
        }
        public virtual void Emit(OpCode opcode, MethodInfo meth)
        {
            Op(opcode);
            Int32(Token(meth, 0x06000000));
            if (opcode == OpCodes.Call || opcode == OpCodes.Callvirt || opcode == OpCodes.Newobj)
            {
                _depth += 1;
                Track();
            }
        }
        public virtual void EmitCall(OpCode opcode, MethodInfo methodInfo, Type[]? optionalParameterTypes) => Emit(opcode, methodInfo);
        public virtual void Emit(OpCode opcode, LocalBuilder local)
        {
            int index = local.LocalIndex;
            if (opcode == OpCodes.Ldloc && index < 4) { Emit(index switch { 0 => OpCodes.Ldloc_0, 1 => OpCodes.Ldloc_1, 2 => OpCodes.Ldloc_2, _ => OpCodes.Ldloc_3 }); return; }
            if (opcode == OpCodes.Stloc && index < 4) { Emit(index switch { 0 => OpCodes.Stloc_0, 1 => OpCodes.Stloc_1, 2 => OpCodes.Stloc_2, _ => OpCodes.Stloc_3 }); return; }
            if ((opcode == OpCodes.Ldloc || opcode == OpCodes.Stloc || opcode == OpCodes.Ldloca) && index < 256)
            {
                OpCode s = opcode == OpCodes.Ldloc ? OpCodes.Ldloc_S : opcode == OpCodes.Stloc ? OpCodes.Stloc_S : OpCodes.Ldloca_S;
                Op(s); Byte((byte)index); return;
            }
            Op(opcode);
            if (opcode.OperandType == OperandType.ShortInlineVar) Byte((byte)index); else Int16((short)index);
        }
        public virtual void Emit(OpCode opcode, Label label)
        {
            Op(opcode);
            bool small = opcode.OperandType == OperandType.ShortInlineBrTarget;
            int at = _length;
            if (small) Byte(0); else Int32(0);
            _fixups.Add(at); _fixups.Add(label.Id); _fixups.Add(_length); _fixups.Add(small ? 1 : 4);
        }
        public virtual void Emit(OpCode opcode, Label[] labels)
        {
            Op(opcode);
            Int32(labels.Length);
            int end = _length + 4 * labels.Length;
            foreach (var l in labels)
            {
                int at = _length;
                Int32(0);
                _fixups.Add(at); _fixups.Add(l.Id); _fixups.Add(end); _fixups.Add(4);
            }
        }
        public virtual void Emit(OpCode opcode, SignatureHelper signature) => throw new NotSupportedException("calli signatures are not supported on RustCLR");

        private void Track() { if (_depth < 0) _depth = 0; if (_depth > _maxDepth) _maxDepth = _depth; }


        public virtual LocalBuilder DeclareLocal(Type localType) => DeclareLocal(localType, false);
        public virtual LocalBuilder DeclareLocal(Type localType, bool pinned)
        {
            _locals.Add(localType);
            return new LocalBuilder(_locals.Count - 1, localType, pinned);
        }

        public virtual Label DefineLabel()
        {
            if (_labelCount == _labels.Length) Array.Resize(ref _labels, _labels.Length * 2);
            _labels[_labelCount] = -1;
            return new Label(_labelCount++);
        }
        public virtual void MarkLabel(Label loc)
        {
            if (loc.Id < 0 || loc.Id >= _labelCount) throw new ArgumentException("Invalid label.");
            if (_labels[loc.Id] >= 0) throw new ArgumentException("Label multiply defined.");
            _labels[loc.Id] = _length;
        }

        // -- exception blocks: try { } catch/filter/finally/fault { } --------

        public virtual Label BeginExceptionBlock()
        {
            var b = new Block { TryStart = _length, End = DefineLabel() };
            _blocks.Add(b);
            return b.End;
        }
        private Block Current => _blocks.Count > 0 ? _blocks[_blocks.Count - 1] : throw new NotSupportedException("Not in an exception block.");
        private void CloseHandler(Block b)
        {
            if (b.Kind < 0) return;
            _clauses.Add(b.Kind); _clauses.Add(b.TryStart); _clauses.Add(b.TryEnd - b.TryStart);
            _clauses.Add(b.HandlerStart); _clauses.Add(_length - b.HandlerStart); _clauses.Add(b.Extra);
            _clauseCount++;
            b.Kind = -1;
        }
        private void LeaveTry(Block b)
        {
            if (b.TryEnd < 0) { Emit(OpCodes.Leave, b.End); b.TryEnd = _length; }
        }
        public virtual void BeginCatchBlock(Type? exceptionType)
        {
            var b = Current;
            if (b.FilterStart >= 0)
            {
                Emit(OpCodes.Endfilter);
                b.HandlerStart = _length; b.Kind = 1; b.Extra = b.FilterStart; b.FilterStart = -1;
                _depth = 1; Track();
                return;
            }
            if (b.Kind >= 0) Emit(OpCodes.Leave, b.End);
            LeaveTry(b);
            CloseHandler(b);
            b.HandlerStart = _length; b.Kind = 0;
            b.Extra = Token(exceptionType ?? typeof(Exception), 0x01000000) & 0xFFFFFF;
            _depth = 1; Track();
        }
        public virtual void BeginExceptFilterBlock()
        {
            var b = Current;
            if (b.Kind >= 0) Emit(OpCodes.Leave, b.End);
            LeaveTry(b);
            CloseHandler(b);
            b.FilterStart = _length;
            _depth = 1; Track();
        }
        public virtual void BeginFinallyBlock()
        {
            var b = Current;
            if (b.Kind >= 0) Emit(OpCodes.Leave, b.End);
            LeaveTry(b);
            CloseHandler(b);
            if (b.TryEnd > b.TryStart && _clauseCount > 0 && _clauses[_clauses.Count - 6] != 2)
            {
                // try/catch/finally: the finally covers the try *and* its handlers,
                // so the earlier part becomes a try nested inside this one.
                b.TryEnd = _length;
            }
            b.HandlerStart = _length; b.Kind = 2; _depth = 0;
        }
        public virtual void BeginFaultBlock()
        {
            var b = Current;
            if (b.Kind >= 0) Emit(OpCodes.Leave, b.End);
            LeaveTry(b);
            CloseHandler(b);
            b.HandlerStart = _length; b.Kind = 3; _depth = 0;
        }
        public virtual void EndExceptionBlock()
        {
            var b = Current;
            if (b.Kind == 2 || b.Kind == 3) Emit(OpCodes.Endfinally);
            else if (b.Kind >= 0) Emit(OpCodes.Leave, b.End);
            CloseHandler(b);
            MarkLabel(b.End);
            _blocks.RemoveAt(_blocks.Count - 1);
            _depth = 0;
        }
        public virtual void ThrowException(Type excType)
        {
            var ctor = excType.GetConstructor(Type.EmptyTypes) ?? throw new ArgumentException("The type has no parameterless constructor.");
            Emit(OpCodes.Newobj, ctor);
            Emit(OpCodes.Throw);
        }
        public virtual void EmitWriteLine(string value)
        {
            Emit(OpCodes.Ldstr, value);
            Emit(OpCodes.Call, typeof(Console).GetMethod("WriteLine", new[] { typeof(string) })!);
        }
        public virtual void EmitWriteLine(LocalBuilder localBuilder)
        {
            Emit(OpCodes.Ldloc, localBuilder);
            if (localBuilder.LocalType.IsValueType) Emit(OpCodes.Box, localBuilder.LocalType);
            Emit(OpCodes.Call, typeof(Console).GetMethod("WriteLine", new[] { typeof(object) })!);
        }
        public virtual void BeginScope() { }
        public virtual void EndScope() { }
        public virtual void UsingNamespace(string usingNamespace) { }

        internal void Bake()
        {
            for (int k = 0; k < _fixups.Count; k += 4)
            {
                int at = _fixups[k], id = _fixups[k + 1], end = _fixups[k + 2], size = _fixups[k + 3];
                int target = _labels[id];
                if (target < 0) throw new ArgumentException("Label " + id.ToString() + " is not marked.");
                int rel = target - end;
                if (size == 1)
                {
                    if (rel < -128 || rel > 127) throw new NotSupportedException("A short branch is out of range.");
                    _il[at] = (byte)rel;
                }
                else for (int b = 0; b < 4; b++) _il[at + b] = (byte)(rel >> (8 * b));
            }
            _fixups.Clear();
            if (_blocks.Count > 0) throw new InvalidOperationException("An exception block is still open.");
        }
    }

    public sealed class SignatureHelper
    {
        private SignatureHelper() { }
    }

    public sealed class DynamicMethod : MethodInfo
    {
        private readonly string _name;
        private readonly Type _returnType;
        private readonly Type[] _parameterTypes;
        private readonly Type? _owner;
        private ILGenerator? _il;
        private int _id = -1;
        private bool _ready;
        private bool _initLocals = true;

        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes) : this(name, returnType, parameterTypes, (Type?)null) { }
        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes, bool restrictedSkipVisibility) : this(name, returnType, parameterTypes, (Type?)null) { }
        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes, Module m) : this(name, returnType, parameterTypes, (Type?)null) { }
        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes, Module m, bool skipVisibility) : this(name, returnType, parameterTypes, (Type?)null) { }
        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes, Type owner, bool skipVisibility) : this(name, returnType, parameterTypes, owner) { }
        public DynamicMethod(string name, MethodAttributes attributes, CallingConventions callingConvention, Type? returnType, Type[]? parameterTypes, Type owner, bool skipVisibility) : this(name, returnType, parameterTypes, owner) { }
        public DynamicMethod(string name, MethodAttributes attributes, CallingConventions callingConvention, Type? returnType, Type[]? parameterTypes, Module m, bool skipVisibility) : this(name, returnType, parameterTypes, (Type?)null) { }
        public DynamicMethod(string name, Type? returnType, Type[]? parameterTypes, Type? owner)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            _name = name;
            _returnType = returnType ?? typeof(void);
            _parameterTypes = parameterTypes ?? Type.EmptyTypes;
            _owner = owner;
        }

        internal Type[] ParameterTypes => _parameterTypes;

        public ILGenerator GetILGenerator() => _il ??= new ILGenerator(this);
        public ILGenerator GetILGenerator(int streamSize) => GetILGenerator();
        public bool InitLocals { get => _initLocals; set => _initLocals = value; }

        // Called by the runtime: names the method, which has no body yet. Two
        // of them may call each other.
        internal int __Id()
        {
            if (_id < 0) _id = EmitPal.Define(this, _name, _returnType, _parameterTypes, Array.Empty<byte>(), 0, Type.EmptyTypes, 8, _initLocals, Array.Empty<object>(), 0, Array.Empty<int>(), 0, _owner, -1);
            return _id;
        }

        // Called by who runs it, or makes a delegate of it: gives it the IL as
        // it is now, and the dynamic methods it calls theirs.
        internal int __Ready()
        {
            if (_ready) return _id;
            var il = GetILGenerator();
            il.Bake();
            int id = __Id();
            EmitPal.Define(this, _name, _returnType, _parameterTypes, il.Bytes, il.Length, il.LocalTypes, il.MaxStack, _initLocals, il.Tokens, il.TokenCount, il.Clauses, il.ClauseCount, _owner, id);
            _ready = true;
            for (int k = 0; k < il.TokenCount; k++) (il.Tokens[k] as DynamicMethod)?.__Ready();
            return id;
        }

        public override string Name => _name;
        public override Type ReturnType => _returnType;
        public override Type? DeclaringType => null;
        public override Type? ReflectedType => null;
        public override MethodAttributes Attributes => MethodAttributes.Public | MethodAttributes.Static;
        public override CallingConventions CallingConvention => CallingConventions.Standard;
        public override bool IsSecurityCritical => true;
        public override bool IsSecuritySafeCritical => false;
        public override bool IsSecurityTransparent => false;
        public override RuntimeMethodHandle MethodHandle => throw new InvalidOperationException("The requested operation is invalid for DynamicMethod.");
        public override ICustomAttributeProvider ReturnTypeCustomAttributes => throw new NotSupportedException();
        public override MethodInfo GetBaseDefinition() => this;
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL | MethodImplAttributes.NoInlining;
        [MethodImpl(MethodImplOptions.InternalCall)]
        public override extern ParameterInfo[] GetParameters();
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override string ToString() => _returnType.Name + " " + _name;
        public ParameterBuilder? DefineParameter(int position, ParameterAttributes attributes, string? parameterName) => null;

        public override Delegate CreateDelegate(Type delegateType) { __Ready(); return base.CreateDelegate(delegateType); }
        public override Delegate CreateDelegate(Type delegateType, object? target) { __Ready(); return base.CreateDelegate(delegateType, target); }
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            __Ready();
            return base.Invoke(obj, parameters);
        }
    }

    public enum AssemblyBuilderAccess { Run = 1, RunAndCollect = 9 }

    /// <summary>An in-memory assembly whose types are built with <see cref="TypeBuilder"/>.</summary>
    public class AssemblyBuilder
    {
        private readonly AssemblyName _name;
        private readonly List<ModuleBuilder> _modules = new List<ModuleBuilder>();
        internal readonly bool Persisted;
        internal readonly List<CustomAttributeBuilder> AttributeList = new List<CustomAttributeBuilder>();
        internal int Images;
        internal AssemblyBuilder(AssemblyName name, bool persisted) { _name = name; Persisted = persisted; }
        internal List<ModuleBuilder> Modules => _modules;

        public static AssemblyBuilder DefineDynamicAssembly(AssemblyName name, AssemblyBuilderAccess access)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            return new AssemblyBuilder(name, false);
        }

        public static AssemblyBuilder DefineDynamicAssembly(AssemblyName name, AssemblyBuilderAccess access, IEnumerable<CustomAttributeBuilder>? assemblyAttributes)
        {
            var a = DefineDynamicAssembly(name, access);
            if (assemblyAttributes != null) foreach (var c in assemblyAttributes) a.SetCustomAttribute(c);
            return a;
        }

        public ModuleBuilder DefineDynamicModule(string name)
        {
            var m = new ModuleBuilder(this, name);
            _modules.Add(m);
            return m;
        }

        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => AttributeList.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder)));
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => AttributeList.Add(new CustomAttributeBuilder(con, binaryAttribute));

        public ModuleBuilder? GetDynamicModule(string name)
        {
            foreach (var m in _modules) if (m.Name == name) return m;
            return null;
        }

        public string? FullName => _name.Name;
        public AssemblyName GetName() => _name;
        public override string ToString() => _name.Name ?? "";
    }

    public sealed class ModuleBuilder
    {
        private readonly AssemblyBuilder _assembly;
        private readonly List<TypeBuilder> _types = new List<TypeBuilder>();
        internal ModuleBuilder(AssemblyBuilder assembly, string name) { _assembly = assembly; Name = name; }

        public string Name { get; }
        public AssemblyBuilder Assembly => _assembly;

        public TypeBuilder DefineType(string name) => DefineType(name, TypeAttributes.NotPublic, null, null);
        public TypeBuilder DefineType(string name, TypeAttributes attr) => DefineType(name, attr, null, null);
        public TypeBuilder DefineType(string name, TypeAttributes attr, Type? parent) => DefineType(name, attr, parent, null);
        public TypeBuilder DefineType(string name, TypeAttributes attr, Type? parent, Type[]? interfaces)
        {
            var t = new TypeBuilder(this, name, attr, parent, interfaces, null);
            _types.Add(t);
            return t;
        }

        public TypeBuilder DefineType(string name, TypeAttributes attr, Type? parent, PackingSize packsize) => DefineType(name, attr, parent, null);
        public TypeBuilder DefineType(string name, TypeAttributes attr, Type? parent, int typesize) => DefineType(name, attr, parent, null);

        /// <summary>An enum: a sealed value type with a value__ field; add values with DefineLiteral.</summary>
        public EnumBuilder DefineEnum(string name, TypeAttributes visibility, Type underlyingType)
        {
            var t = DefineType(name, visibility | TypeAttributes.Sealed, typeof(Enum));
            var e = new EnumBuilder(t, underlyingType);
            t.Enum = e;
            return e;
        }

        internal readonly List<CustomAttributeBuilder> AttributeList = new List<CustomAttributeBuilder>();
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => AttributeList.Add(customBuilder);
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => AttributeList.Add(new CustomAttributeBuilder(con, binaryAttribute));
        internal void Register(TypeBuilder t) => _types.Add(t);
        internal List<TypeBuilder> AllTypes() => _types;

        public Type? GetType(string className)
        {
            foreach (var t in _types)
                if (t.FullName == className && t.IsCreated()) return t.CreateType();
            return null;
        }

        public Type[] GetTypes()
        {
            var list = new List<Type>();
            foreach (var t in _types) if (t.IsCreated()) list.Add(t.CreateType());
            return list.ToArray();
        }
    }

    /// <summary>
    /// Builds a class (or interface) at run time: fields, methods with IL,
    /// constructors, properties, a base class and interfaces. CreateType hands
    /// it to the runtime, which lays it out like a class read from a file.
    /// A type may use itself and types already created; two types that refer
    /// to each other before either is created are not supported.
    /// </summary>
    public sealed class TypeBuilder : Type
    {
        private readonly ModuleBuilder _module;
        private readonly string _name;
        private readonly string _ns;
        private readonly TypeAttributes _attr;
        private Type? _parent;
        private readonly List<Type> _interfaces = new List<Type>();
        internal readonly List<FieldBuilder> Fields = new List<FieldBuilder>();
        internal readonly List<object> Methods = new List<object>(); // MethodBuilder | ConstructorBuilder
        private readonly List<PropertyBuilder> _properties = new List<PropertyBuilder>();
        private readonly List<MethodBuilder> _overrideBodies = new List<MethodBuilder>();
        private readonly List<MethodInfo> _overrideDeclarations = new List<MethodInfo>();
        internal readonly EmitTokens Tokens = new EmitTokens();
        private Type? _created;
        private bool _createdPersisted;
        internal readonly TypeBuilder? EnclosingBuilder;
        private readonly List<TypeBuilder> _nested = new List<TypeBuilder>();
        internal GenericTypeParameterBuilder[]? GenericParameters;
        internal readonly List<EventBuilder> Events = new List<EventBuilder>();
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal EnumBuilder? Enum;

        internal TypeBuilder(ModuleBuilder module, string fullName, TypeAttributes attr, Type? parent, Type[]? interfaces, TypeBuilder? enclosing)
        {
            if (fullName == null) throw new ArgumentNullException("name");
            _module = module;
            EnclosingBuilder = enclosing;
            int dot = enclosing != null ? -1 : fullName.LastIndexOf('.');
            _ns = dot < 0 ? "" : fullName.Substring(0, dot);
            _name = dot < 0 ? fullName : fullName.Substring(dot + 1);
            _attr = attr;
            _parent = parent;
            if (interfaces != null) foreach (var i in interfaces) AddInterfaceImplementation(i);
        }

        public bool IsCreated() => _created != null || _createdPersisted;
        public override string ToString() => FullName;

        internal List<PropertyBuilder> Properties => _properties;
        internal List<MethodBuilder> OverrideBodies => _overrideBodies;
        internal List<MethodInfo> OverrideDeclarations => _overrideDeclarations;
        /// <summary>The runtime type CreateType made (null before, and in a persisted assembly).</summary>
        internal Type? RuntimeType => _created;
        internal TypeAttributes Attributes => _attr;
        internal bool IsValueTypeBuilder => _parent == typeof(ValueType) || _parent == typeof(System.Enum);

        private Type Made => _created ?? throw new NotSupportedException("The invoked member is not supported before the type is created.");

        // -- Type ------------------------------------------------------------
        public override string Name => _name;
        public override string? Namespace => EnclosingBuilder != null ? EnclosingBuilder.Namespace : (_ns.Length == 0 ? null : _ns);
        public override string FullName => EnclosingBuilder != null ? EnclosingBuilder.FullName + "+" + _name : (_ns.Length == 0 ? _name : _ns + "." + _name);
        public override Type? DeclaringType => EnclosingBuilder;
        public override bool IsGenericType => GenericParameters != null;
        public override bool IsGenericTypeDefinition => GenericParameters != null;
        public override bool ContainsGenericParameters => GenericParameters != null;
        public override Type[] GetGenericArguments() => GenericParameters != null ? (Type[])GenericParameters.Clone() : Type.EmptyTypes;
        public override Type GetGenericTypeDefinition() => GenericParameters != null ? this : throw new InvalidOperationException("The type is not generic.");
        protected override bool IsValueTypeImpl() => IsValueTypeBuilder;
        public override bool IsEnum => _parent == typeof(System.Enum);
        public override Type MakeGenericType(params Type[] typeArguments)
        {
            if (GenericParameters == null) throw new InvalidOperationException(FullName + " is not a generic type definition.");
            if (typeArguments == null || typeArguments.Length != GenericParameters.Length) throw new ArgumentException("The number of type arguments does not match.");
            return new EmitInstantiation(this, typeArguments);
        }
        public override Type MakeArrayType() => _created != null ? _created.MakeArrayType() : new EmitDerivedType(this, EmitDerivedType.SzArray, 1);
        public override Type MakeArrayType(int rank) => new EmitDerivedType(this, EmitDerivedType.MdArray, rank);
        public override Type MakeByRefType() => new EmitDerivedType(this, EmitDerivedType.ByRef, 0);
        public override Type MakePointerType() => new EmitDerivedType(this, EmitDerivedType.Pointer, 0);
        public override string? AssemblyQualifiedName => FullName;
        public override Type? BaseType => _parent;
        public override Guid GUID => Guid.Empty;
        public override Assembly Assembly => Made.Assembly;
        public override Module Module => Made.Module;
        public override Type UnderlyingSystemType => _created ?? this;
        protected override TypeAttributes GetAttributeFlagsImpl() => _attr;
        protected override bool IsArrayImpl() => false;
        protected override bool IsByRefImpl() => false;
        protected override bool IsPointerImpl() => false;
        protected override bool IsPrimitiveImpl() => false;
        protected override bool IsCOMObjectImpl() => false;
        protected override bool HasElementTypeImpl() => false;
        public override Type? GetElementType() => null;
        public override Type[] GetInterfaces() => _interfaces.ToArray();
        public override Type? GetInterface(string name, bool ignoreCase) => Made.GetInterface(name, ignoreCase);
        protected override ConstructorInfo? GetConstructorImpl(BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[] types, ParameterModifier[]? modifiers)
            => Made.GetConstructor(bindingAttr, binder, types, modifiers);
        public override ConstructorInfo[] GetConstructors(BindingFlags bindingAttr) => Made.GetConstructors(bindingAttr);
        protected override MethodInfo? GetMethodImpl(string name, BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[]? types, ParameterModifier[]? modifiers)
            => types == null ? Made.GetMethod(name, bindingAttr) : Made.GetMethod(name, bindingAttr, binder, types, modifiers);
        public override MethodInfo[] GetMethods(BindingFlags bindingAttr) => Made.GetMethods(bindingAttr);
        public override FieldInfo? GetField(string name, BindingFlags bindingAttr) => Made.GetField(name, bindingAttr);
        public override FieldInfo[] GetFields(BindingFlags bindingAttr) => Made.GetFields(bindingAttr);
        protected override PropertyInfo? GetPropertyImpl(string name, BindingFlags bindingAttr, Binder? binder, Type? returnType, Type[]? types, ParameterModifier[]? modifiers)
            => Made.GetProperty(name, bindingAttr);
        public override PropertyInfo[] GetProperties(BindingFlags bindingAttr) => Made.GetProperties(bindingAttr);
        public override EventInfo? GetEvent(string name, BindingFlags bindingAttr) => _created != null ? _created.GetEvent(name, bindingAttr) : null;
        public override EventInfo[] GetEvents(BindingFlags bindingAttr) => _created != null ? _created.GetEvents(bindingAttr) : new EventInfo[0];
        public override Type? GetNestedType(string name, BindingFlags bindingAttr)
        {
            foreach (var n in _nested) if (n.Name == name) return n._created ?? (Type)n;
            return null;
        }
        public override Type[] GetNestedTypes(BindingFlags bindingAttr)
        {
            var r = new Type[_nested.Count];
            for (int k = 0; k < r.Length; k++) r[k] = _nested[k]._created ?? (Type)_nested[k];
            return r;
        }
        public override MemberInfo[] GetMembers(BindingFlags bindingAttr) => Made.GetMembers(bindingAttr);
        public override object? InvokeMember(string name, BindingFlags invokeAttr, Binder? binder, object? target, object?[]? args, ParameterModifier[]? modifiers, CultureInfo? culture, string[]? namedParameters)
            => Made.InvokeMember(name, invokeAttr, binder, target, args, modifiers, culture, namedParameters);
        public override object[] GetCustomAttributes(bool inherit) => _created != null ? _created.GetCustomAttributes(inherit) : new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => _created != null ? _created.GetCustomAttributes(attributeType, inherit) : new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => _created != null && _created.IsDefined(attributeType, inherit);

        // -- building --------------------------------------------------------
        public GenericTypeParameterBuilder[] DefineGenericParameters(params string[] names)
        {
            Open();
            if (names == null || names.Length == 0) throw new ArgumentException("At least one name is needed.", nameof(names));
            if (GenericParameters != null) throw new InvalidOperationException("The generic parameters are already defined.");
            var r = new GenericTypeParameterBuilder[names.Length];
            for (int k = 0; k < names.Length; k++) r[k] = new GenericTypeParameterBuilder(this, null, k, names[k]);
            GenericParameters = r;
            return r;
        }

        public TypeBuilder DefineNestedType(string name) => DefineNestedType(name, TypeAttributes.NestedPrivate, null, null);
        public TypeBuilder DefineNestedType(string name, TypeAttributes attr) => DefineNestedType(name, attr, null, null);
        public TypeBuilder DefineNestedType(string name, TypeAttributes attr, Type? parent) => DefineNestedType(name, attr, parent, null);
        public TypeBuilder DefineNestedType(string name, TypeAttributes attr, Type? parent, Type[]? interfaces)
        {
            Open();
            if ((attr & TypeAttributes.VisibilityMask) == TypeAttributes.Public) attr = (attr & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPublic;
            else if ((attr & TypeAttributes.VisibilityMask) == TypeAttributes.NotPublic) attr = (attr & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPrivate;
            var t = new TypeBuilder(_module, name, attr, parent, interfaces, this);
            _nested.Add(t);
            _module.Register(t);
            return t;
        }
        public TypeBuilder DefineNestedType(string name, TypeAttributes attr, Type? parent, int typeSize) => DefineNestedType(name, attr, parent, null);
        public TypeBuilder DefineNestedType(string name, TypeAttributes attr, Type? parent, PackingSize packSize) => DefineNestedType(name, attr, parent, null);

        public EventBuilder DefineEvent(string name, EventAttributes attributes, Type eventtype)
        {
            Open();
            var e = new EventBuilder(name ?? throw new ArgumentNullException(nameof(name)), attributes, eventtype ?? throw new ArgumentNullException(nameof(eventtype)));
            Events.Add(e);
            return e;
        }

        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) { Open(); CustomAttributes.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder))); }
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) { Open(); CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute)); }

        /// <summary>A field of an instantiation of a generic TypeBuilder (or of a generic type over builders).</summary>
        public static FieldInfo GetField(Type type, FieldInfo field) => new EmitFieldOnType(type, field);
        public static MethodInfo GetMethod(Type type, MethodInfo method) => new EmitMethodOnType(type, method);
        public static ConstructorInfo GetConstructor(Type type, ConstructorInfo constructor) => new EmitConstructorOnType(type, constructor);

        internal void AddWithNested(List<TypeBuilder> into)
        {
            into.Add(this);
            foreach (var n in _nested) n.AddWithNested(into);
        }

        /// <summary>Whether this type needs real metadata rather than the in-memory definition.</summary>
        internal bool NeedsImage()
        {
            if (GenericParameters != null || EnclosingBuilder != null || _nested.Count > 0 || IsValueTypeBuilder || Events.Count > 0 || CustomAttributes.Count > 0) return true;
            if (IsBuilt(_parent)) return true;
            foreach (var i in _interfaces) if (IsBuilt(i)) return true;
            foreach (var f in Fields) if (f.HasDefault || f.CustomAttributes.Count > 0 || IsBuilt(f.DeclaredType)) return true;
            foreach (var p in _properties) if (p.CustomAttributes.Count > 0 || p.HasDefault) return true;
            foreach (var m in Methods)
            {
                var mb = m as MethodBuilder;
                var cb = m as ConstructorBuilder;
                if (mb != null)
                {
                    if (mb.GenericParameters != null || mb.CustomAttributes.Count > 0 || mb.ParameterDefs.Count > 0 || IsBuilt(mb.DeclaredReturnType)) return true;
                    foreach (var p in mb.ParameterTypes) if (IsBuilt(p)) return true;
                    if (mb.Generator != null) foreach (var l in mb.Generator.LocalTypes) if (IsBuilt(l)) return true;
                }
                else if (cb != null)
                {
                    if (cb.CustomAttributes.Count > 0 || cb.ParameterDefs.Count > 0) return true;
                    foreach (var p in cb.ParameterTypes) if (IsBuilt(p)) return true;
                    if (cb.Generator != null) foreach (var l in cb.Generator.LocalTypes) if (IsBuilt(l)) return true;
                }
            }
            for (int k = 0; k < Tokens.Count; k++)
            {
                var o = Tokens.Items[k];
                if (o is EmitTypeBase || o is EmitMethodOnType || o is EmitConstructorOnType || o is EmitFieldOnType || o is EmitMethodInstantiation) return true;
                var other = o as TypeBuilder;
                if (other != null && !ReferenceEquals(other, this) && other.NeedsImage() && other._created == null) return true;
            }
            return false;
        }

        private static bool IsBuilt(Type? t) => t is EmitTypeBase;

        /// <summary>The default constructor (and explicit overrides kept as MethodImpl rows) before writing.</summary>
        internal void PrepareForImage()
        {
            if (_prepared) return;
            _prepared = true;
            bool isInterface = (_attr & TypeAttributes.Interface) != 0;
            bool hasCtor = false;
            foreach (var m in Methods)
            {
                var cb = m as ConstructorBuilder;
                if (cb != null && cb.Name == ".ctor") hasCtor = true;
            }
            bool isStaticClass = (_attr & (TypeAttributes.Abstract | TypeAttributes.Sealed)) == (TypeAttributes.Abstract | TypeAttributes.Sealed);
            if (!isInterface && !hasCtor && !isStaticClass && !IsValueTypeBuilder)
                DefineDefaultConstructor(MethodAttributes.Public);
        }
        private bool _prepared;
        private void Open()
        {
            if (_created != null) throw new InvalidOperationException("Unable to change after type has been created.");
        }

        public void SetParent(Type? parent) { Open(); _parent = parent; }

        public void AddInterfaceImplementation(Type interfaceType)
        {
            if (interfaceType == null) throw new ArgumentNullException(nameof(interfaceType));
            Open();
            _interfaces.Add(interfaceType);
        }

        public FieldBuilder DefineField(string fieldName, Type type, FieldAttributes attributes)
        {
            Open();
            var f = new FieldBuilder(this, fieldName, type, attributes, Fields.Count);
            Fields.Add(f);
            return f;
        }

        public FieldBuilder DefineField(string fieldName, Type type, Type[]? requiredCustomModifiers, Type[]? optionalCustomModifiers, FieldAttributes attributes)
            => DefineField(fieldName, type, attributes);

        public MethodBuilder DefineMethod(string name, MethodAttributes attributes) => DefineMethod(name, attributes, CallingConventions.Standard, null, null);
        public MethodBuilder DefineMethod(string name, MethodAttributes attributes, CallingConventions callingConvention) => DefineMethod(name, attributes, callingConvention, null, null);
        public MethodBuilder DefineMethod(string name, MethodAttributes attributes, Type? returnType, Type[]? parameterTypes) => DefineMethod(name, attributes, CallingConventions.Standard, returnType, parameterTypes);
        public MethodBuilder DefineMethod(string name, MethodAttributes attributes, CallingConventions callingConvention, Type? returnType, Type[]? parameterTypes)
        {
            Open();
            if (name == null) throw new ArgumentNullException(nameof(name));
            var m = new MethodBuilder(this, name, attributes, returnType, parameterTypes, Methods.Count);
            Methods.Add(m);
            return m;
        }

        public ConstructorBuilder DefineConstructor(MethodAttributes attributes, CallingConventions callingConvention, Type[]? parameterTypes)
        {
            Open();
            var c = new ConstructorBuilder(this, ".ctor", attributes | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, parameterTypes, Methods.Count);
            Methods.Add(c);
            return c;
        }

        public ConstructorBuilder DefineConstructor(MethodAttributes attributes, CallingConventions callingConvention, Type[]? parameterTypes, Type[][]? requiredCustomModifiers, Type[][]? optionalCustomModifiers)
            => DefineConstructor(attributes, callingConvention, parameterTypes);

        public ConstructorBuilder DefineTypeInitializer()
        {
            Open();
            var c = new ConstructorBuilder(this, ".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, null, Methods.Count);
            Methods.Add(c);
            return c;
        }

        /// <summary>A constructor that calls the base class's parameterless one.</summary>
        public ConstructorBuilder DefineDefaultConstructor(MethodAttributes attributes)
        {
            var c = DefineConstructor(attributes, CallingConventions.Standard, Type.EmptyTypes);
            var il = c.GetILGenerator();
            Type parent = _parent ?? typeof(object);
            if (parent != typeof(object))
            {
                var baseCtor = parent.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (baseCtor != null)
                {
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseCtor);
                }
            }
            il.Emit(OpCodes.Ret);
            return c;
        }

        public PropertyBuilder DefineProperty(string name, PropertyAttributes attributes, Type returnType, Type[]? parameterTypes)
        {
            Open();
            var p = new PropertyBuilder(name, returnType, attributes, parameterTypes ?? Type.EmptyTypes);
            _properties.Add(p);
            return p;
        }

        public PropertyBuilder DefineProperty(string name, PropertyAttributes attributes, CallingConventions callingConvention, Type returnType, Type[]? parameterTypes)
            => DefineProperty(name, attributes, returnType, parameterTypes);

        /// <summary>
        /// An explicit interface implementation. The runtime binds interface
        /// calls by name, so the body is also defined under the interface
        /// method's name when that name is free.
        /// </summary>
        public void DefineMethodOverride(MethodInfo methodInfoBody, MethodInfo methodInfoDeclaration)
        {
            Open();
            var body = methodInfoBody as MethodBuilder;
            if (body == null || !ReferenceEquals(body.Owner, this))
                throw new ArgumentException("The body must be a MethodBuilder of this type.", nameof(methodInfoBody));
            _overrideBodies.Add(body);
            _overrideDeclarations.Add(methodInfoDeclaration);
        }

        // A Type as the runtime takes it: this type -> EmitSelf, a created
        // TypeBuilder -> the type it made.
        internal Type Sig(Type? t)
        {
            if (t == null) return typeof(void);
            if (ReferenceEquals(t, this)) return typeof(EmitSelf);
            var other = t as TypeBuilder;
            if (other != null)
                return other._created ?? throw new NotSupportedException("TypeBuilder: create '" + other.FullName + "' before '" + FullName + "' uses it.");
            return t;
        }

        private Type[] Sigs(Type[]? ts)
        {
            if (ts == null) return Type.EmptyTypes;
            var r = new Type[ts.Length];
            for (int k = 0; k < ts.Length; k++) r[k] = Sig(ts[k]);
            return r;
        }

        // A token as the runtime takes it: members of this type by index.
        private object Token(object o)
        {
            if (ReferenceEquals(o, this)) return new EmitOwn(0, 0);
            var other = o as TypeBuilder;
            if (other != null)
                return other._created ?? throw new NotSupportedException("TypeBuilder: create '" + other.FullName + "' before '" + FullName + "' uses it.");
            var f = o as FieldBuilder;
            if (f != null && ReferenceEquals(f.Owner, this)) return new EmitOwn(1, f.Index);
            var m = o as MethodBuilder;
            if (m != null && ReferenceEquals(m.Owner, this)) return new EmitOwn(2, m.Index);
            var c = o as ConstructorBuilder;
            if (c != null && ReferenceEquals(c.Owner, this)) return new EmitOwn(2, c.Index);
            return o;
        }

        // On RustCLR a Type is not a TypeInfo, so CreateTypeInfo is the cast of this.
        public TypeInfo? CreateTypeInfo() => CreateType() as TypeInfo;

        public Type? CreateType()
        {
            if (_created != null) return _created;
            if (_createdPersisted) return this;
            if (_module.Assembly.Persisted)
            {
                // written by Save, never run here (as on .NET)
                PrepareForImage();
                _createdPersisted = true;
                return this;
            }
            if (EnclosingBuilder != null)
            {
                var outer = EnclosingBuilder;
                while (outer.EnclosingBuilder != null) outer = outer.EnclosingBuilder;
                outer.CreateType();
                return _created;
            }
            if (NeedsImage()) return CreateFromImage();
            bool isInterface = (_attr & TypeAttributes.Interface) != 0;
            bool hasCtor = false;
            foreach (var m in Methods)
            {
                var cb = m as ConstructorBuilder;
                if (cb != null && cb.Name == ".ctor") hasCtor = true;
            }
            bool isStaticClass = (_attr & (TypeAttributes.Abstract | TypeAttributes.Sealed)) == (TypeAttributes.Abstract | TypeAttributes.Sealed);
            if (!isInterface && !hasCtor && !isStaticClass)
                DefineDefaultConstructor(MethodAttributes.Public);
            for (int k = 0; k < _overrideBodies.Count; k++)
            {
                string name = _overrideDeclarations[k].Name;
                bool taken = false;
                foreach (var m in Methods)
                {
                    var mb = m as MethodBuilder;
                    if (mb != null && mb.Name == name) taken = true;
                }
                if (!taken) Methods.Add(_overrideBodies[k].CopyAs(name, Methods.Count));
            }

            int nf = Fields.Count;
            var fieldNames = new string[nf];
            var fieldTypes = new Type[nf];
            var fieldFlags = new int[nf];
            for (int k = 0; k < nf; k++)
            {
                fieldNames[k] = Fields[k].Name;
                fieldTypes[k] = Sig(Fields[k].DeclaredType);
                fieldFlags[k] = (int)Fields[k].Attributes;
            }

            int nm = Methods.Count;
            var names = new string[nm];
            var flags = new int[nm];
            var rets = new Type?[nm];
            var pars = new object[nm];
            var ils = new object[nm];
            var lens = new int[nm];
            var locals = new object[nm];
            var stacks = new int[nm];
            var inits = new int[nm];
            var clauses = new object[nm];
            var clauseCounts = new int[nm];
            for (int k = 0; k < nm; k++)
            {
                ILGenerator? il;
                Type[] ps;
                var mb = Methods[k] as MethodBuilder;
                if (mb != null)
                {
                    names[k] = mb.Name;
                    flags[k] = (int)mb.Attributes;
                    rets[k] = Sig(mb.DeclaredReturnType);
                    ps = mb.ParameterTypes;
                    il = mb.Generator;
                    inits[k] = mb.InitLocals ? 1 : 0;
                }
                else
                {
                    var cb = (ConstructorBuilder)Methods[k];
                    names[k] = cb.Name;
                    flags[k] = (int)cb.Attributes;
                    rets[k] = typeof(void);
                    ps = cb.ParameterTypes;
                    il = cb.Generator;
                    inits[k] = cb.InitLocals ? 1 : 0;
                }
                pars[k] = Sigs(ps);
                bool isAbstract = (flags[k] & (int)MethodAttributes.Abstract) != 0;
                if (il == null && !isAbstract)
                    throw new InvalidOperationException("Method '" + names[k] + "' on type '" + FullName + "' does not have a method body.");
                if (il != null)
                {
                    il.Bake();
                    ils[k] = il.Bytes;
                    lens[k] = il.Length;
                    locals[k] = Sigs(il.LocalTypes);
                    stacks[k] = il.MaxStack;
                    clauses[k] = il.Clauses;
                    clauseCounts[k] = il.ClauseCount;
                }
                else
                {
                    ils[k] = new byte[0];
                    locals[k] = Type.EmptyTypes;
                    clauses[k] = new int[0];
                    stacks[k] = 8;
                }
            }

            var tokens = new object[Tokens.Count];
            for (int k = 0; k < Tokens.Count; k++) tokens[k] = Token(Tokens.Items[k]);

            int np = _properties.Count;
            var propNames = new string[np];
            var getters = new int[np];
            var setters = new int[np];
            for (int k = 0; k < np; k++)
            {
                propNames[k] = _properties[k].Name;
                getters[k] = _properties[k].Getter != null ? _properties[k].Getter!.Index : -1;
                setters[k] = _properties[k].Setter != null ? _properties[k].Setter!.Index : -1;
            }

            var ifaces = new Type[_interfaces.Count];
            for (int k = 0; k < ifaces.Length; k++) ifaces[k] = Sig(_interfaces[k]);
            Type? parent = isInterface ? null : Sig(_parent ?? typeof(object));

            var t = EmitPal.DefineType(this, _name, _ns, parent, ifaces, (int)_attr,
                fieldNames, fieldTypes, fieldFlags,
                names, flags, rets, pars, ils, lens, locals, stacks, inits, clauses, clauseCounts,
                tokens, Tokens.Count, propNames, getters, setters);
            _created = t;
            foreach (var f in Fields) EmitPal.Bind(f, t, 1, f.Index);
            foreach (var m in Methods)
            {
                var mb = m as MethodBuilder;
                if (mb != null) EmitPal.Bind(mb, t, 2, mb.Index);
                else { var cb = (ConstructorBuilder)m; EmitPal.Bind(cb, t, 2, cb.Index); }
            }
            return t;
        }

        /// <summary>Writes this type (and its nested types) as an assembly image and loads it.</summary>
        private Type CreateFromImage()
        {
            var types = new List<TypeBuilder>();
            AddWithNested(types);
            var asm = _module.Assembly;
            var an = asm.GetName();
            int n = asm.Images++;
            string name = (an.Name ?? "Emitted") + (n == 0 ? "" : "~" + n.ToString());
            byte[] image = new EmitWriter(types).Write(an, name, _module.Name, n == 0 ? asm.AttributeList : null, n == 0 ? _module.AttributeList : null);
            var loaded = System.Reflection.Assembly.Load(image);
            foreach (var t in types)
            {
                var made = loaded.GetType(t.FullName) ?? throw new TypeLoadException("The emitted type " + t.FullName + " was not found in its image.");
                t._created = made;
                foreach (var f in t.Fields) EmitPalImage.BindImage(f, made, 1, f.Index);
                for (int k = 0; k < t.Methods.Count; k++) EmitPalImage.BindImage(t.Methods[k], made, 2, k);
            }
            return _created!;
        }
    }

    public sealed class FieldBuilder : FieldInfo
    {
        internal readonly TypeBuilder Owner;
        internal readonly int Index;
        internal readonly Type DeclaredType;
        private readonly string _name;
        private readonly FieldAttributes _attributes;

        internal object? Default;
        internal bool HasDefault;
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();

        internal FieldBuilder(TypeBuilder owner, string name, Type type, FieldAttributes attributes, int index)
        {
            Owner = owner; _name = name; DeclaredType = type; _attributes = attributes; Index = index;
        }

        public void SetConstant(object? defaultValue) { Default = defaultValue; HasDefault = true; }
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder)));
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));
        public void SetOffset(int iOffset) { }

        private FieldInfo Made()
        {
            if (!Owner.IsCreated()) throw new NotSupportedException("The invoked member is not supported before the type is created.");
            return Owner.CreateType()!.GetField(_name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)!;
        }

        public override string Name => _name;
        public override FieldAttributes Attributes => _attributes;
        public override Type FieldType => DeclaredType;
        public override Type? DeclaringType => Owner;
        public override Type? ReflectedType => Owner;
        public override RuntimeFieldHandle FieldHandle => throw new NotSupportedException();
        public override object? GetValue(object? obj) => Made().GetValue(obj);
        public override void SetValue(object? obj, object? value, BindingFlags invokeAttr, Binder? binder, CultureInfo? culture) => Made().SetValue(obj, value);
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override string ToString() => DeclaredType.Name + " " + _name;
    }

    public sealed class MethodBuilder : MethodInfo
    {
        internal readonly TypeBuilder Owner;
        internal readonly int Index;
        private readonly string _name;
        private readonly MethodAttributes _attributes;
        internal Type? DeclaredReturnType;
        internal Type[] ParameterTypes;
        internal ILGenerator? Generator;
        private bool _initLocals = true;

        internal MethodBuilder(TypeBuilder owner, string name, MethodAttributes attributes, Type? returnType, Type[]? parameterTypes, int index)
        {
            Owner = owner; _name = name; _attributes = attributes; DeclaredReturnType = returnType; ParameterTypes = parameterTypes ?? Type.EmptyTypes; Index = index;
        }

        internal MethodBuilder CopyAs(string name, int index)
        {
            var m = new MethodBuilder(Owner, name, (_attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Public | MethodAttributes.Virtual, DeclaredReturnType, ParameterTypes, index);
            m.Generator = Generator;
            m._initLocals = _initLocals;
            return m;
        }

        public ILGenerator GetILGenerator() => Generator ??= new ILGenerator(this, Owner.Tokens);
        public ILGenerator GetILGenerator(int size) => GetILGenerator();
        public bool InitLocals { get => _initLocals; set => _initLocals = value; }
        public void SetReturnType(Type? returnType) => DeclaredReturnType = returnType;
        public void SetParameters(params Type[] parameterTypes) => ParameterTypes = parameterTypes ?? Type.EmptyTypes;
        public void SetSignature(Type? returnType, Type[]? returnTypeRequiredCustomModifiers, Type[]? returnTypeOptionalCustomModifiers, Type[]? parameterTypes, Type[][]? parameterTypeRequiredCustomModifiers, Type[][]? parameterTypeOptionalCustomModifiers)
        {
            DeclaredReturnType = returnType;
            ParameterTypes = parameterTypes ?? Type.EmptyTypes;
        }
        internal GenericTypeParameterBuilder[]? GenericParameters;
        internal readonly List<ParameterBuilder> ParameterDefs = new List<ParameterBuilder>();
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal MethodImplAttributes ImplFlags;

        public ParameterBuilder DefineParameter(int position, ParameterAttributes attributes, string? strParamName)
        {
            if (position < 0 || position > ParameterTypes.Length) throw new ArgumentOutOfRangeException(nameof(position));
            var p = new ParameterBuilder(position, attributes, strParamName);
            ParameterDefs.Add(p);
            ParameterDefs.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            return p;
        }
        public void SetImplementationFlags(MethodImplAttributes attributes) => ImplFlags = attributes;
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder)));
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));

        public GenericTypeParameterBuilder[] DefineGenericParameters(params string[] names)
        {
            if (names == null || names.Length == 0) throw new ArgumentException("At least one name is needed.", nameof(names));
            if (GenericParameters != null) throw new InvalidOperationException("The generic parameters are already defined.");
            var r = new GenericTypeParameterBuilder[names.Length];
            for (int k = 0; k < names.Length; k++) r[k] = new GenericTypeParameterBuilder(null, this, k, names[k]);
            GenericParameters = r;
            return r;
        }
        public override bool IsGenericMethod => GenericParameters != null;
        public override bool IsGenericMethodDefinition => GenericParameters != null;
        public override bool ContainsGenericParameters => GenericParameters != null;
        public override Type[] GetGenericArguments() => GenericParameters != null ? (Type[])GenericParameters.Clone() : Type.EmptyTypes;
        public override MethodInfo GetGenericMethodDefinition() => GenericParameters != null ? this : throw new InvalidOperationException("The method is not generic.");
        public override MethodInfo MakeGenericMethod(params Type[] typeArguments)
        {
            if (GenericParameters == null) throw new InvalidOperationException(_name + " is not a generic method definition.");
            if (Owner.RuntimeType != null)
            {
                bool runtimeArgs = true;
                foreach (var a in typeArguments) if (a is EmitTypeBase || a is TypeBuilder) runtimeArgs = false;
                if (runtimeArgs) return base.MakeGenericMethod(typeArguments);
            }
            return new EmitMethodInstantiation(this, typeArguments);
        }

        public override string Name => _name;
        public override Type ReturnType => DeclaredReturnType ?? typeof(void);
        public override Type? DeclaringType => Owner;
        public override Type? ReflectedType => Owner;
        public override MethodAttributes Attributes => _attributes;
        public override CallingConventions CallingConvention => (_attributes & MethodAttributes.Static) != 0 ? CallingConventions.Standard : CallingConventions.HasThis;
        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();
        public override ICustomAttributeProvider ReturnTypeCustomAttributes => throw new NotSupportedException();
        public override MethodInfo GetBaseDefinition() => this;
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException("Type has not been created.");
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override string ToString() => ReturnType.Name + " " + _name;

        private void Made()
        {
            if (!Owner.IsCreated()) throw new NotSupportedException("The invoked member is not supported before the type is created.");
        }
        public override Delegate CreateDelegate(Type delegateType) { Made(); return base.CreateDelegate(delegateType); }
        public override Delegate CreateDelegate(Type delegateType, object? target) { Made(); return base.CreateDelegate(delegateType, target); }
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            Made();
            return base.Invoke(obj, parameters);
        }
    }

    public sealed class ConstructorBuilder : ConstructorInfo
    {
        internal readonly TypeBuilder Owner;
        internal readonly int Index;
        private readonly string _name;
        private readonly MethodAttributes _attributes;
        internal readonly Type[] ParameterTypes;
        internal ILGenerator? Generator;
        private bool _initLocals = true;

        internal ConstructorBuilder(TypeBuilder owner, string name, MethodAttributes attributes, Type[]? parameterTypes, int index)
        {
            Owner = owner; _name = name; _attributes = attributes; ParameterTypes = parameterTypes ?? Type.EmptyTypes; Index = index;
        }

        public ILGenerator GetILGenerator() => Generator ??= new ILGenerator(null, Owner.Tokens);
        public ILGenerator GetILGenerator(int streamSize) => GetILGenerator();
        public bool InitLocals { get => _initLocals; set => _initLocals = value; }
        internal readonly List<ParameterBuilder> ParameterDefs = new List<ParameterBuilder>();
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal MethodImplAttributes ImplFlags;
        public ParameterBuilder DefineParameter(int iSequence, ParameterAttributes attributes, string? strParamName)
        {
            if (iSequence < 0 || iSequence > ParameterTypes.Length) throw new ArgumentOutOfRangeException(nameof(iSequence));
            var p = new ParameterBuilder(iSequence, attributes, strParamName);
            ParameterDefs.Add(p);
            ParameterDefs.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            return p;
        }
        public void SetImplementationFlags(MethodImplAttributes attributes) => ImplFlags = attributes;
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder)));
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));

        public override string Name => _name;
        public override MethodAttributes Attributes => _attributes;
        public override Type? DeclaringType => Owner;
        public override Type? ReflectedType => Owner;
        public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();
        public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException("Type has not been created.");
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            if (!Owner.IsCreated()) throw new NotSupportedException("The invoked member is not supported before the type is created.");
            return Activator.CreateInstance(Owner.CreateType()!, parameters)!;
        }
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            if (!Owner.IsCreated()) throw new NotSupportedException("The invoked member is not supported before the type is created.");
            return base.Invoke(obj, parameters);
        }
        public override string ToString() => "Void " + _name;
    }

    public sealed class PropertyBuilder
    {
        internal MethodBuilder? Getter;
        internal MethodBuilder? Setter;
        internal readonly PropertyAttributes Flags;
        internal readonly Type[] IndexTypes;
        internal object? Default;
        internal bool HasDefault;
        internal readonly List<CustomAttributeBuilder> CustomAttributes = new List<CustomAttributeBuilder>();
        internal PropertyBuilder(string name, Type type, PropertyAttributes attributes, Type[] indexTypes) { Name = name; PropertyType = type; Flags = attributes; IndexTypes = indexTypes; }
        public string Name { get; }
        public Type PropertyType { get; }
        public PropertyAttributes Attributes => Flags;
        public void SetGetMethod(MethodBuilder mdBuilder) => Getter = mdBuilder;
        public void SetSetMethod(MethodBuilder mdBuilder) => Setter = mdBuilder;
        public void SetConstant(object? defaultValue) { Default = defaultValue; HasDefault = true; }
        public void AddOtherMethod(MethodBuilder mdBuilder) { }
        public void SetCustomAttribute(CustomAttributeBuilder customBuilder) => CustomAttributes.Add(customBuilder ?? throw new ArgumentNullException(nameof(customBuilder)));
        public void SetCustomAttribute(ConstructorInfo con, byte[] binaryAttribute) => CustomAttributes.Add(new CustomAttributeBuilder(con, binaryAttribute));
    }
}
