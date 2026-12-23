using Mono.Cecil;
using Mono.Cecil.Cil;

namespace DotnetLibrary;

/// <summary>
/// Writes an assembly's messages into its code: `SR.Arg_NullReference` says the
/// text instead of looking its key up in a resource, so the messages nothing
/// asks for go like any other code nothing reaches.
/// </summary>
static class Messages
{
    static readonly Dictionary<ModuleDefinition, EmbeddedResource> holders = new();

    public static bool Holds(ModuleDefinition m, EmbeddedResource r) => holders.GetValueOrDefault(m) == r;

    public static void Bake(ModuleDefinition m)
    {
        if (m.GetType("System.SR") is not { } sr) return;
        var resource = m.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name.EndsWith("SR.resources", StringComparison.Ordinal) || r.Name.EndsWith("Strings.resources", StringComparison.Ordinal))
            ?? m.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name.EndsWith(".resources", StringComparison.Ordinal));
        if (resource == null) return;
        holders[m] = resource;
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry e in new System.Resources.ResourceReader(resource.GetResourceStream()))
            if (e.Value is string text) texts[(string)e.Key] = text;

        foreach (var x in sr.Methods.Where(x => x.HasBody && x.IsStatic && x.ReturnType.FullName == "System.String"))
        {
            if (x.IsGetter && x.Parameters.Count == 0)
            {
                string key = x.Body.Instructions.Select(i => i.Operand as string).FirstOrDefault(s => s != null) ?? x.Name[4..];
                Say(x, il => il.Append(il.Create(OpCodes.Ldstr, texts.GetValueOrDefault(key, key))));
            }
            // A key made up at run time: the key itself, or the default given.
            else if (x.Name is "GetResourceString" or "InternalGetResourceString")
                Say(x, il =>
                {
                    if (x.Parameters.Count == 1) { il.Append(il.Create(OpCodes.Ldarg_0)); return; }
                    var given = il.Create(OpCodes.Ret);
                    il.Append(il.Create(OpCodes.Ldarg_1));
                    il.Append(il.Create(OpCodes.Dup));
                    il.Append(il.Create(OpCodes.Brtrue, given));
                    il.Append(il.Create(OpCodes.Pop));
                    il.Append(il.Create(OpCodes.Ldarg_0));
                    il.Append(given);
                });
        }
    }

    static void Say(MethodDefinition m, Action<ILProcessor> write)
    {
        m.Body = new MethodBody(m) { MaxStackSize = 2 };
        var il = m.Body.GetILProcessor();
        write(il);
        if (m.Body.Instructions[^1].OpCode != OpCodes.Ret) il.Append(il.Create(OpCodes.Ret));
    }
}
