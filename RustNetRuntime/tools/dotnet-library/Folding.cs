using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace DotnetLibrary;

/// <summary>
/// Takes out the code behind a question whose answer is known: whether there is
/// vector hardware, whether code can be compiled at run time.
/// </summary>
static class Folding
{
    public static void Fold(MethodDefinition m, Dictionary<string, int> constants)
    {
        var code = m.Body.Instructions;
        bool any = false;
        foreach (var i in code)
        {
            if (i.OpCode.Code != Code.Call || i.Operand is not MethodReference r || r.Parameters.Count != 0 || r.HasThis) continue;
            if (Answer(r, constants) is not { } value) continue;
            i.OpCode = value == 0 ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1;
            i.Operand = null;
            any = true;
        }
        if (!any) return;
        m.Body.SimplifyMacros();

        // `ldc; brtrue` with nothing jumping between them is a jump or nothing.
        var targets = new HashSet<Instruction>();
        foreach (var i in code)
        {
            if (i.Operand is Instruction t) targets.Add(t);
            if (i.Operand is Instruction[] many) targets.UnionWith(many);
        }
        for (int n = 0; n + 1 < code.Count; n++)
        {
            var i = code[n];
            var next = code[n + 1];
            if (i.OpCode.Code != Code.Ldc_I4 || targets.Contains(next)) continue;
            if (next.OpCode.Code is not (Code.Brtrue or Code.Brfalse)) continue;
            bool jumps = ((int)i.Operand != 0) == (next.OpCode.Code == Code.Brtrue);
            i.OpCode = OpCodes.Nop;
            i.Operand = null;
            next.OpCode = jumps ? OpCodes.Br : OpCodes.Nop;
            if (!jumps) next.Operand = null;
        }

        // Two known numbers compared, as an answer with an enum's value.
        for (int n = 0; n + 2 < code.Count; n++)
        {
            var (a, b, jump) = (code[n], code[n + 1], code[n + 2]);
            if (a.OpCode.Code != Code.Ldc_I4 || b.OpCode.Code != Code.Ldc_I4 || targets.Contains(b) || targets.Contains(jump)) continue;
            if (jump.OpCode.Code is not (Code.Beq or Code.Bne_Un)) continue;
            bool jumps = ((int)a.Operand == (int)b.Operand) == (jump.OpCode.Code == Code.Beq);
            foreach (var i in new[] { a, b }) { i.OpCode = OpCodes.Nop; i.Operand = null; }
            jump.OpCode = jumps ? OpCodes.Br : OpCodes.Nop;
            if (!jumps) jump.Operand = null;
        }

        // What nothing reaches any more. A handler is reached with its block.
        var live = new HashSet<Instruction>();
        var todo = new Stack<Instruction>();
        todo.Push(code[0]);
        for (bool more = true; more;)
        {
            while (todo.TryPop(out var i))
            {
                for (; i != null && live.Add(i); i = i.Next)
                {
                    if (i.Operand is Instruction t) todo.Push(t);
                    if (i.Operand is Instruction[] many) foreach (var x in many) todo.Push(x);
                    if (i.OpCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw) break;
                }
            }
            more = false;
            foreach (var h in m.Body.ExceptionHandlers)
            {
                bool entered = false;
                for (var i = h.TryStart; i != null && i != h.TryEnd; i = i.Next) if (live.Contains(i)) { entered = true; break; }
                if (!entered) continue;
                if (!live.Contains(h.HandlerStart)) { todo.Push(h.HandlerStart); more = true; }
                if (h.FilterStart != null && !live.Contains(h.FilterStart)) { todo.Push(h.FilterStart); more = true; }
            }
        }
        // Kept as `nop`s: exception blocks and branches still name them.
        foreach (var i in code)
        {
            if (live.Contains(i)) continue;
            i.OpCode = OpCodes.Nop;
            i.Operand = null;
        }
        // A run of them that nothing falls out of must still end somewhere.
        if (!live.Contains(code[^1]))
        {
            code[^1].OpCode = OpCodes.Ldnull;
            m.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Throw));
        }
        Shorten(m, live);
        m.Body.OptimizeMacros();
    }

    /// <summary>Points the uses of an instance method at a static one, which takes the object first.</summary>
    public static void Redirect(MethodDefinition m, string of, string to)
    {
        foreach (var i in m.Body.Instructions)
        {
            if (i.Operand is not MethodReference r || r.DeclaringType.FullName + "::" + r.Name != of) continue;
            string[] target = to.Split("::");
            int dot = target[0].LastIndexOf('.');
            // A type of this very assembly says nothing about where ours is.
            var scope = r.DeclaringType.Scope as AssemblyNameReference ?? m.Module.AssemblyReferences[0];
            var type = new TypeReference(target[0][..dot], target[0][(dot + 1)..], m.Module, scope);
            var method = new MethodReference(target[1], r.ReturnType, type);
            method.Parameters.Add(new ParameterDefinition(r.DeclaringType));
            foreach (var p in r.Parameters) method.Parameters.Add(new ParameterDefinition(p.ParameterType));
            i.OpCode = i.OpCode.Code is Code.Ldvirtftn or Code.Ldftn ? OpCodes.Ldftn : OpCodes.Call;
            i.Operand = method;
        }
    }

    /// <summary>Removes the dead instructions no block or branch names.</summary>
    static void Shorten(MethodDefinition m, HashSet<Instruction> live)
    {
        var named = new HashSet<Instruction>();
        foreach (var h in m.Body.ExceptionHandlers)
            foreach (var x in new[] { h.TryStart, h.TryEnd, h.HandlerStart, h.HandlerEnd, h.FilterStart }) if (x != null) named.Add(x);
        var code = m.Body.Instructions;
        foreach (var i in code)
        {
            if (i.Operand is Instruction t) named.Add(t);
            if (i.Operand is Instruction[] many) named.UnionWith(many);
        }
        for (int n = code.Count - 1; n >= 0; n--)
            if (!live.Contains(code[n]) && code[n].OpCode.Code == Code.Nop && !named.Contains(code[n])) code.RemoveAt(n);
    }

    static int? Answer(MethodReference r, Dictionary<string, int> constants)
    {
        string owner = r.DeclaringType.GetElementType().FullName;
        if (constants.TryGetValue(owner + "::" + r.Name, out int v)) return v;
        if (owner.StartsWith("System.Runtime.Intrinsics.", StringComparison.Ordinal) && r.Name is "get_IsHardwareAccelerated" or "get_IsSupported"
            && r.DeclaringType.GetElementType().Namespace.StartsWith("System.Runtime.Intrinsics", StringComparison.Ordinal)) return 0;
        if (owner == "System.Numerics.Vector" && r.Name == "get_IsHardwareAccelerated") return 0;
        return null;
    }
}
