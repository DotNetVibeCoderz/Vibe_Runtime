// System.Reflection.Emit for RustCLR: DynamicMethod + ILGenerator.
//
// ILGenerator writes real IL bytes. Every member it is handed (a Type, a
// method, a field, a string) is appended to a token list and the IL gets
// "row k" of the matching table (TypeRef 0x01, Field 0x04, MethodDef 0x06,
// user string 0x70), k - 1 being its index. EmitPal.Define hands bytes, list
// and signature to the runtime, which gives the method an assembly of its own
// whose tables say exactly that - so the interpreter (and the JIT tier) run it
// like any method read from a file. Not here: AssemblyBuilder/TypeBuilder
// (whole types), calli signatures, generic method instantiation by token.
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

    internal static class EmitPal
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int Define(MethodInfo self, string name, Type? returnType, Type[]? parameterTypes, byte[] il, int ilLength, Type[] locals, int maxStack, bool initLocals, object[] tokens, int tokenCount, int[] clauses, int clauseCount, Type? owner);
    }

    public class ILGenerator
    {
        private byte[] _il = new byte[64];
        private int _length;
        private object[] _tokens = new object[8];
        private int _tokenCount;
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

        internal ILGenerator(MethodInfo? self) { _self = self; }

        internal byte[] Bytes => _il;
        internal int Length => _length;
        internal object[] Tokens => _tokens;
        internal int TokenCount => _tokenCount;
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
            for (int k = 0; k < _tokenCount; k++)
                if (ReferenceEquals(_tokens[k], o)) return table | (k + 1);
            if (_tokenCount == _tokens.Length) Array.Resize(ref _tokens, _tokens.Length * 2);
            _tokens[_tokenCount++] = o;
            return table | _tokenCount;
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

        // Called by the runtime (and by CreateDelegate/Invoke): bakes the IL
        // into a method the first time, and returns its id ever after.
        internal int __Id()
        {
            if (_id >= 0) return _id;
            var il = GetILGenerator();
            il.Bake();
            _id = EmitPal.Define(this, _name, _returnType, _parameterTypes, il.Bytes, il.Length, il.LocalTypes, il.MaxStack, _initLocals, il.Tokens, il.TokenCount, il.Clauses, il.ClauseCount, _owner);
            return _id;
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
        public override ParameterInfo[] GetParameters() => throw new NotSupportedException("DynamicMethod.GetParameters is not supported on RustCLR");
        public override object[] GetCustomAttributes(bool inherit) => new object[0];
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) => new object[0];
        public override bool IsDefined(Type attributeType, bool inherit) => false;
        public override string ToString() => _returnType.Name + " " + _name;
        public ParameterBuilder? DefineParameter(int position, ParameterAttributes attributes, string? parameterName) => null;

        public override Delegate CreateDelegate(Type delegateType) { __Id(); return base.CreateDelegate(delegateType); }
        public override Delegate CreateDelegate(Type delegateType, object? target) { __Id(); return base.CreateDelegate(delegateType, target); }
        public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, CultureInfo? culture)
        {
            __Id();
            return base.Invoke(obj, parameters);
        }
    }

    public class ParameterBuilder
    {
        private ParameterBuilder() { }
    }
}
