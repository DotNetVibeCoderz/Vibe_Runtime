using System.IO.Compression;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace DotnetLibrary;

/// <summary>
/// The library assemblies .NET is made of, cut down to what a runtime with a
/// CoreLib of its own can use: IL only, without the types the runtime supplies
/// itself, and without the code nothing public reaches.
/// </summary>
class Library
{
    const string CoreName = "System.Private.CoreLib";
    readonly HashSet<string> known;
    readonly Recipe recipe;
    readonly Resolver resolver;
    readonly List<ModuleDefinition> modules = new();
    readonly HashSet<ModuleDefinition> inPack = new();
    readonly HashSet<TypeDefinition> types = new();
    readonly HashSet<TypeDefinition> whole = new();
    readonly HashSet<MethodDefinition> methods = new();
    readonly HashSet<FieldDefinition> fields = new();
    readonly Queue<Action> work = new();
    readonly SortedDictionary<string, SortedSet<string>> missing = new(StringComparer.Ordinal);
    readonly Dictionary<TypeDefinition, bool> takenCache = new();
    ModuleDefinition core;
    string at = "";

    /// <summary>Attributes that mean something to the runtime though no type of theirs exists.</summary>
    static readonly HashSet<string> ReadByName = new(StringComparer.Ordinal)
    {
        "System.ParamArrayAttribute", "System.FlagsAttribute", "System.ThreadStaticAttribute",
        "System.Reflection.DefaultMemberAttribute",
        "System.Runtime.CompilerServices.ExtensionAttribute",
        "System.Runtime.CompilerServices.InlineArrayAttribute",
        "System.Runtime.CompilerServices.DecimalConstantAttribute",
        "System.Runtime.CompilerServices.DateTimeConstantAttribute",
        "System.Runtime.CompilerServices.AsyncStateMachineAttribute",
        "System.Runtime.CompilerServices.IteratorStateMachineAttribute",
        "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute",
    };

    public Library(string directory, HashSet<string> known, Recipe recipe)
    {
        this.known = known;
        this.recipe = recipe;
        resolver = new Resolver(directory);
        foreach (string name in recipe.Assemblies)
        {
            var m = resolver.Read(name).MainModule;
            modules.Add(m);
            inPack.Add(m);
        }
        core = resolver.Read(CoreName).MainModule;
        if (recipe.Core.Count > 0) modules.Add(core);
    }

    // ---- what is taken ----------------------------------------------------

    static TypeDefinition Outermost(TypeDefinition t)
    {
        while (t.DeclaringType != null) t = t.DeclaringType;
        return t;
    }

    /// <summary>The runtime has this type, or the type it is nested in.</summary>
    bool Supplied(TypeDefinition t) => known.Contains(Outermost(t).FullName);

    /// <summary>A type the pack holds if something needs it.</summary>
    bool Taken(TypeDefinition t)
    {
        if (takenCache.TryGetValue(t, out bool r)) return r;
        string full = Outermost(t).FullName;
        r = !known.Contains(full) && !recipe.Drops(full)
            && (inPack.Contains(t.Module) || t.Module == core && recipe.Core.Count > 0 && (recipe.Takes(full) || !recipe.Never(full) && !full.EndsWith("Attribute", StringComparison.Ordinal)));
        return takenCache[t] = r;
    }

    void Enqueue(Action a)
    {
        string from = at;
        work.Enqueue(() => { at = from; a(); });
    }

    // ---- marking ------------------------------------------------------------

    public void Mark()
    {
        foreach (var m in modules)
        {
            Messages.Bake(m);
            foreach (var t in m.GetTypes())
            {
                foreach (var method in t.Methods)
                {
                    if (!method.HasBody || !Taken(t)) continue;
                    Folding.Fold(method, recipe.Constants);
                    foreach (var r in recipe.Redirects) if (r.In == t.FullName + "::" + method.Name) Folding.Redirect(method, r.Of, r.To);
                }
            }
        }
        foreach (var m in modules)
        {
            if (m == core)
            {
                foreach (var t in core.Types.Where(t => t.IsPublic && Taken(t) && recipe.Takes(t.FullName)).ToList()) { at = t.FullName; MarkWhole(t); }
                continue;
            }
            foreach (var t in m.Types)
                if (t.IsPublic && Taken(t)) { at = t.FullName; MarkWhole(t); }
        }
        while (work.TryDequeue(out var a)) a();
    }

    /// <summary>A type a program can name: everything it can reach on it.</summary>
    void MarkWhole(TypeDefinition t)
    {
        if (!whole.Add(t)) return;
        MarkType(t);
        foreach (var f in t.Fields) if (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) MarkField(f);
        foreach (var m in t.Methods) if (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly) MarkMethod(m);
        foreach (var n in t.NestedTypes) if (n.IsNestedPublic || n.IsNestedFamily || n.IsNestedFamilyOrAssembly) MarkWhole(n);
    }

    /// <summary>A type looked at through reflection: everything on it.</summary>
    void MarkReflected(TypeDefinition t)
    {
        if (!Taken(t)) return;
        foreach (var f in t.Fields) MarkField(f);
        foreach (var m in t.Methods) MarkMethod(m);
    }

    void MarkType(TypeDefinition t)
    {
        if (!types.Add(t)) return;
        string from = at;
        Enqueue(() =>
        {
            at = t.FullName + " < " + from.Split(" < ")[0];
            if (t.DeclaringType != null) MarkType(t.DeclaringType);
            MarkRef(t.BaseType);
            foreach (var i in t.Interfaces) if (Usable(i.InterfaceType)) MarkRef(i.InterfaceType);
            MarkGenerics(t);
            MarkAttributes(t);
            bool all = t.IsEnum || t.BaseType?.FullName == "System.MulticastDelegate";
            foreach (var f in t.Fields) if (all || !f.IsStatic) MarkField(f);
            foreach (var m in t.Methods)
            {
                if (all || m.IsConstructor && (m.IsStatic || m.Parameters.Count == 0) || Reached(m)) MarkMethod(m);
            }
        });
    }

    /// <summary>Called without being named: a virtual, or the body of an interface's member.</summary>
    bool Reached(MethodDefinition m)
    {
        if (m.HasOverrides) return m.Overrides.Any(o => Usable(o.DeclaringType));
        return m.IsVirtual;
    }

    /// <summary>An interface somebody has.</summary>
    bool Usable(TypeReference r)
    {
        var d = r.Resolve();
        return d != null && (Supplied(d) || Taken(d));
    }

    void MarkGenerics(IGenericParameterProvider p)
    {
        foreach (var g in p.GenericParameters)
            foreach (var c in g.Constraints) if (Usable(c.ConstraintType)) MarkRef(c.ConstraintType);
    }

    bool Keeps(CustomAttribute a)
    {
        var d = a.AttributeType.Resolve();
        if (d == null) return false;
        if (ReadByName.Contains(d.FullName)) return true;
        if (Supplied(d)) return true;
        return inPack.Contains(d.Module) && Taken(d);
    }

    void MarkAttributes(ICustomAttributeProvider p)
    {
        if (!p.HasCustomAttributes) return;
        foreach (var a in p.CustomAttributes)
        {
            if (!Keeps(a)) continue;
            MarkRef(a.AttributeType);
            MarkMethodRef(a.Constructor);
            var d = a.AttributeType.Resolve();
            foreach (var n in a.Properties)
                for (var t = d; t != null; t = t.BaseType?.Resolve())
                    if (t.Properties.FirstOrDefault(x => x.Name == n.Name)?.SetMethod is { } set && Taken(t)) { MarkMethod(set); break; }
            foreach (var arg in a.ConstructorArguments.Concat(a.Properties.Select(x => x.Argument)).Concat(a.Fields.Select(x => x.Argument)))
            {
                MarkRef(arg.Type);
                if (arg.Value is TypeReference named) { MarkRef(named); if (named.Resolve() is { } nd) MarkReflected(nd); }
            }
        }
    }

    void MarkRef(TypeReference r)
    {
        switch (r)
        {
            case null: case GenericParameter: return;
            case GenericInstanceType g:
                MarkRef(g.ElementType);
                foreach (var a in g.GenericArguments) MarkRef(a);
                return;
            case FunctionPointerType f:
                MarkRef(f.ReturnType);
                foreach (var p in f.Parameters) MarkRef(p.ParameterType);
                return;
            case IModifierType m:
                MarkRef(m.ElementType);
                return;
            case TypeSpecification s:
                MarkRef(s.ElementType);
                return;
        }
        var d = r.Resolve();
        if (d == null) { Lacks(r.FullName); return; }
        if (Supplied(d)) return;
        if (Taken(d)) MarkType(d);
        else Lacks(d.FullName);
    }

    void Lacks(string name)
    {
        if (!missing.TryGetValue(name, out var by)) missing[name] = by = new SortedSet<string>(StringComparer.Ordinal);
        if (by.Count < 6) by.Add(at);
    }

    void MarkField(FieldDefinition f)
    {
        if (!fields.Add(f)) return;
        MarkType(f.DeclaringType);
        MarkRef(f.FieldType);
        MarkAttributes(f);
    }

    void MarkFieldRef(FieldReference r)
    {
        MarkRef(r.DeclaringType);
        var d = r.Resolve();
        if (d != null && Taken(d.DeclaringType)) MarkField(d);
    }

    void MarkMethodRef(MethodReference r)
    {
        if (r is GenericInstanceMethod g)
        {
            foreach (var a in g.GenericArguments) MarkRef(a);
            MarkMethodRef(g.ElementMethod);
            return;
        }
        MarkRef(r.DeclaringType);
        if (r.DeclaringType is ArrayType) return;
        var d = r.Resolve();
        if (d == null) { Lacks(r.FullName); return; }
        if (Taken(d.DeclaringType)) MarkMethod(d);
    }

    void MarkMethod(MethodDefinition m)
    {
        if (!methods.Add(m)) return;
        MarkType(m.DeclaringType);
        Enqueue(() =>
        {
            at = m.DeclaringType.FullName + "::" + m.Name;
            MarkRef(m.ReturnType);
            foreach (var p in m.Parameters) { MarkRef(p.ParameterType); MarkAttributes(p); }
            MarkGenerics(m);
            MarkAttributes(m);
            foreach (var o in m.Overrides) if (Usable(o.DeclaringType)) MarkMethodRef(o);
            var owner = m.IsGetter || m.IsSetter ? m.DeclaringType.Properties.FirstOrDefault(p => p.GetMethod == m || p.SetMethod == m) : null;
            if (owner != null) MarkAttributes(owner);
            if (!m.HasBody) return;
            foreach (var v in m.Body.Variables) MarkRef(v.VariableType);
            foreach (var h in m.Body.ExceptionHandlers) MarkRef(h.CatchType);
            foreach (var i in m.Body.Instructions)
            {
                switch (i.Operand)
                {
                    case TypeReference t:
                        MarkRef(t);
                        if (i.OpCode == OpCodes.Ldtoken && t.Resolve() is { } reflected) MarkReflected(reflected);
                        break;
                    case MethodReference r: MarkMethodRef(r); break;
                    case FieldReference f: MarkFieldRef(f); break;
                    case CallSite c:
                        MarkRef(c.ReturnType);
                        foreach (var p in c.Parameters) MarkRef(p.ParameterType);
                        break;
                }
            }
        });
    }

    // ---- rewriting ----------------------------------------------------------

    public void Rewrite()
    {
        foreach (var m in modules.Append(core)) resolver.Removed.Remember(m);
        foreach (var m in modules)
        {
            // References first: what they need to know of a type is gone once
            // the type is removed.
            var map = new Mapper(m, types, methods, fields);
            foreach (var t in m.GetTypes().Where(types.Contains).ToList())
            {
                t.BaseType = map.Type(t.BaseType);
                for (int i = t.Interfaces.Count - 1; i >= 0; i--)
                    if (Usable(t.Interfaces[i].InterfaceType)) { t.Interfaces[i].InterfaceType = map.Type(t.Interfaces[i].InterfaceType); t.Interfaces[i].CustomAttributes.Clear(); }
                    else t.Interfaces.RemoveAt(i);
                Generics(t, map);
                Attributes(t, map);
                t.SecurityDeclarations.Clear();
                foreach (var f in t.Fields.Where(fields.Contains)) { f.FieldType = map.Type(f.FieldType); f.MarshalInfo = null; Attributes(f, map); }
                foreach (var p in t.Properties) { Attributes(p, map); p.PropertyType = map.Type(p.PropertyType); foreach (var x in p.Parameters) x.ParameterType = map.Type(x.ParameterType); }
                foreach (var e in t.Events) { Attributes(e, map); e.EventType = map.Type(e.EventType); }
                foreach (var x in t.Methods.Where(methods.Contains)) Method(x, map);
            }
            foreach (var t in m.Types.ToList()) if (t.Name != "<Module>") Remove(t, m.Types);
            m.CustomAttributes.Clear();
            m.Assembly.CustomAttributes.Clear();
            m.Assembly.SecurityDeclarations.Clear();
            m.ExportedTypes.Clear();
            for (int i = m.Resources.Count - 1; i >= 0; i--)
                if (m.Resources[i] is not EmbeddedResource r || r.Name.StartsWith("ILLink.", StringComparison.Ordinal) || Messages.Holds(m, r)) m.Resources.RemoveAt(i);
            // .NET's own files are ready-to-run: IL with machine code beside it.
            m.Attributes = ModuleAttributes.ILOnly;
            m.Architecture = TargetArchitecture.I386;
            m.Characteristics |= ModuleCharacteristics.NoSEH;
            if (m.Assembly.Name.HasPublicKey) { m.Assembly.Name.PublicKey = Array.Empty<byte>(); m.Assembly.Name.HasPublicKey = false; }
        }
    }

    void Remove(TypeDefinition t, IList<TypeDefinition> from)
    {
        if (!types.Contains(t)) { from.Remove(t); return; }
        foreach (var n in t.NestedTypes.ToList()) Remove(n, t.NestedTypes);
        foreach (var f in t.Fields.ToList()) if (!fields.Contains(f)) t.Fields.Remove(f);
        foreach (var p in t.Properties.ToList())
        {
            if (p.GetMethod != null && !methods.Contains(p.GetMethod)) p.GetMethod = null;
            if (p.SetMethod != null && !methods.Contains(p.SetMethod)) p.SetMethod = null;
            p.OtherMethods.Clear();
            if (p.GetMethod == null && p.SetMethod == null) t.Properties.Remove(p);
        }
        foreach (var e in t.Events.ToList())
        {
            if (e.AddMethod != null && !methods.Contains(e.AddMethod)) e.AddMethod = null;
            if (e.RemoveMethod != null && !methods.Contains(e.RemoveMethod)) e.RemoveMethod = null;
            e.OtherMethods.Clear();
            if (e.AddMethod == null && e.RemoveMethod == null) t.Events.Remove(e);
        }
        foreach (var m in t.Methods.ToList()) if (!methods.Contains(m)) t.Methods.Remove(m);
    }

    void Method(MethodDefinition m, Mapper map)
    {
        m.ReturnType = map.Type(m.ReturnType);
        m.MethodReturnType.MarshalInfo = null;
        Attributes(m.MethodReturnType, map);
        foreach (var p in m.Parameters) { p.ParameterType = map.Type(p.ParameterType); p.MarshalInfo = null; Attributes(p, map); }
        Generics(m, map);
        Attributes(m, map);
        m.SecurityDeclarations.Clear();
        for (int i = m.Overrides.Count - 1; i >= 0; i--)
            if (Usable(m.Overrides[i].DeclaringType)) m.Overrides[i] = map.Method(m.Overrides[i]);
            else m.Overrides.RemoveAt(i);
        if (!m.HasBody) return;
        foreach (var v in m.Body.Variables) v.VariableType = map.Type(v.VariableType);
        foreach (var h in m.Body.ExceptionHandlers) if (h.CatchType != null) h.CatchType = map.Type(h.CatchType);
        foreach (var i in m.Body.Instructions)
        {
            switch (i.Operand)
            {
                case TypeReference t: i.Operand = map.Type(t); break;
                case MethodReference r: i.Operand = map.Method(r); break;
                case FieldReference f: i.Operand = map.Field(f); break;
                case CallSite c:
                    c.ReturnType = map.Type(c.ReturnType);
                    foreach (var p in c.Parameters) p.ParameterType = map.Type(p.ParameterType);
                    break;
            }
        }
        m.DebugInformation = null;
    }

    void Generics(IGenericParameterProvider p, Mapper map)
    {
        foreach (var g in p.GenericParameters)
        {
            g.CustomAttributes.Clear();
            for (int i = g.Constraints.Count - 1; i >= 0; i--)
            {
                if (!Usable(g.Constraints[i].ConstraintType)) { g.Constraints.RemoveAt(i); continue; }
                g.Constraints[i].CustomAttributes.Clear();
                g.Constraints[i].ConstraintType = map.Type(g.Constraints[i].ConstraintType);
            }
        }
    }

    void Attributes(ICustomAttributeProvider p, Mapper map)
    {
        if (!p.HasCustomAttributes) return;
        for (int i = p.CustomAttributes.Count - 1; i >= 0; i--)
        {
            var a = p.CustomAttributes[i];
            if (!Keeps(a)) { p.CustomAttributes.RemoveAt(i); continue; }
            var n = new CustomAttribute(map.Method(a.Constructor));
            foreach (var x in a.ConstructorArguments) n.ConstructorArguments.Add(map.Argument(x));
            foreach (var x in a.Properties) n.Properties.Add(new CustomAttributeNamedArgument(x.Name, map.Argument(x.Argument)));
            foreach (var x in a.Fields) n.Fields.Add(new CustomAttributeNamedArgument(x.Name, map.Argument(x.Argument)));
            p.CustomAttributes[i] = n;
        }
    }

    // ---- writing ------------------------------------------------------------

    public int Write(string pack, string directory)
    {
        var index = new MemoryStream();
        var blobs = new MemoryStream();
        var w = new BinaryWriter(index);
        long raw = 0;
        foreach (var m in modules)
        {
            var file = new MemoryStream();
            string name = m == core ? "RustBCL.CoreLib" : m.Assembly.Name.Name;
            if (m == core) { m.Assembly.Name.Name = name; m.Name = name + ".dll"; }
            m.Write(file, new WriterParameters { DeterministicMvid = true, Timestamp = 0 });
            byte[] bytes = file.ToArray();
            if (directory != null)
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, name + ".dll"), bytes);
            }
            var small = new MemoryStream();
            using (var d = new DeflateStream(small, CompressionLevel.SmallestSize, true)) d.Write(bytes);
            byte[] names = Encoding.UTF8.GetBytes(string.Join('\n', m.Types.Where(t => t.IsPublic || m == core && whole.Contains(t)).Select(t => t.FullName)));
            byte[] label = Encoding.UTF8.GetBytes(name);
            w.Write(label.Length); w.Write(label);
            w.Write(bytes.Length); w.Write((int)small.Length);
            w.Write(names.Length); w.Write(names);
            small.WriteTo(blobs);
            raw += bytes.Length;
            Console.WriteLine($"{name}: {m.GetTypes().Count()} types, {m.GetTypes().Sum(t => t.Methods.Count)} methods, {bytes.Length:N0} bytes, {small.Length:N0} packed");
        }
        using (var f = File.Create(pack))
        {
            f.Write("RCLRLIB1"u8);
            f.Write(BitConverter.GetBytes((int)index.Length));
            index.WriteTo(f);
            blobs.WriteTo(f);
        }
        Console.WriteLine($"{pack}: {index.Length + blobs.Length:N0} bytes for {raw:N0}");
        foreach (var (name, by) in missing) Console.WriteLine($"lacks {name}  ({string.Join(", ", by)})");
        return 0;
    }
}

/// <summary>Turns a reference to something that leaves a module into one by name.</summary>
class Mapper(ModuleDefinition module, HashSet<TypeDefinition> types, HashSet<MethodDefinition> methods, HashSet<FieldDefinition> fields)
{
    static readonly System.Reflection.FieldInfo ElementType = typeof(TypeReference).GetField("etype", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static readonly HashSet<string> Primitives = new()
    {
        "Void", "Boolean", "Char", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64",
        "Single", "Double", "String", "TypedReference", "IntPtr", "UIntPtr", "Object",
    };
    readonly Dictionary<TypeDefinition, TypeReference> outside = new();
    AssemblyNameReference runtime;

    AssemblyNameReference Runtime()
    {
        if (runtime != null) return runtime;
        runtime = module.AssemblyReferences.FirstOrDefault(a => a.Name == "System.Runtime");
        if (runtime == null) module.AssemblyReferences.Add(runtime = new AssemblyNameReference("System.Runtime", new Version(10, 0, 0, 0)));
        return runtime;
    }

    TypeReference Outside(TypeDefinition d)
    {
        if (outside.TryGetValue(d, out var r)) return r;
        r = new TypeReference(d.Namespace, d.Name, module, d.DeclaringType == null ? Runtime() : null, d.IsValueType);
        if (d.DeclaringType != null) r.DeclaringType = Outside(d.DeclaringType);
        foreach (var g in d.GenericParameters) r.GenericParameters.Add(new GenericParameter(g.Name, r));
        // `string` and the like are written as themselves, not as a class.
        if (d.DeclaringType == null && d.Namespace == "System" && Primitives.Contains(d.Name)) ElementType.SetValue(r, ElementType.GetValue(d));
        return outside[d] = r;
    }

    public TypeReference Type(TypeReference t)
    {
        switch (t)
        {
            case null: case GenericParameter: return t;
            case TypeDefinition d: return types.Contains(d) ? d : Outside(d);
            case GenericInstanceType g:
            {
                var n = new GenericInstanceType(Type(g.ElementType));
                foreach (var a in g.GenericArguments) n.GenericArguments.Add(Type(a));
                return n;
            }
            case ByReferenceType b: return new ByReferenceType(Type(b.ElementType));
            case PointerType p: return new PointerType(Type(p.ElementType));
            case PinnedType p: return new PinnedType(Type(p.ElementType));
            case SentinelType s: return new SentinelType(Type(s.ElementType));
            case ArrayType a:
            {
                if (a.IsVector) return new ArrayType(Type(a.ElementType));
                var n = new ArrayType(Type(a.ElementType), a.Rank);
                for (int i = 0; i < a.Rank; i++) n.Dimensions[i] = a.Dimensions[i];
                return n;
            }
            case RequiredModifierType r: return new RequiredModifierType(Type(r.ModifierType), Type(r.ElementType));
            case OptionalModifierType o: return new OptionalModifierType(Type(o.ModifierType), Type(o.ElementType));
            case FunctionPointerType f:
                f.ReturnType = Type(f.ReturnType);
                foreach (var p in f.Parameters) p.ParameterType = Type(p.ParameterType);
                return f;
        }
        return t;
    }

    public MethodReference Method(MethodReference m)
    {
        switch (m)
        {
            case GenericInstanceMethod g:
            {
                var n = new GenericInstanceMethod(Method(g.ElementMethod));
                foreach (var a in g.GenericArguments) n.GenericArguments.Add(Type(a));
                return n;
            }
            case MethodDefinition d:
            {
                if (methods.Contains(d)) return d;
                var n = new MethodReference(d.Name, module.TypeSystem.Void, Type(d.DeclaringType))
                    { HasThis = d.HasThis, ExplicitThis = d.ExplicitThis, CallingConvention = d.CallingConvention };
                foreach (var g in d.GenericParameters) n.GenericParameters.Add(new GenericParameter(g.Name, n));
                n.ReturnType = Type(d.ReturnType);
                foreach (var p in d.Parameters) n.Parameters.Add(new ParameterDefinition(Type(p.ParameterType)));
                return n;
            }
        }
        m.DeclaringType = Type(m.DeclaringType);
        m.ReturnType = Type(m.ReturnType);
        foreach (var p in m.Parameters) p.ParameterType = Type(p.ParameterType);
        return m;
    }

    public FieldReference Field(FieldReference f)
    {
        if (f is FieldDefinition d)
            return fields.Contains(d) ? d : new FieldReference(d.Name, Type(d.FieldType), Type(d.DeclaringType));
        f.DeclaringType = Type(f.DeclaringType);
        f.FieldType = Type(f.FieldType);
        return f;
    }

    public CustomAttributeArgument Argument(CustomAttributeArgument a)
    {
        object v = a.Value switch
        {
            TypeReference t => Type(t),
            CustomAttributeArgument n => Argument(n),
            CustomAttributeArgument[] many => many.Select(Argument).ToArray(),
            _ => a.Value,
        };
        return new CustomAttributeArgument(Type(a.Type), v);
    }
}

/// <summary>Still finds a type that was taken out: writing an attribute asks what an enum is made of.</summary>
class RemovedTypes(IAssemblyResolver resolver) : MetadataResolver(resolver)
{
    readonly Dictionary<string, TypeDefinition> known = new();

    public void Remember(ModuleDefinition m)
    {
        foreach (var t in m.GetTypes()) known.TryAdd(t.FullName, t);
    }

    public override TypeDefinition Resolve(TypeReference type)
        => base.Resolve(type) ?? known.GetValueOrDefault(type.GetElementType().FullName);
}

class Resolver : BaseAssemblyResolver
{
    readonly Dictionary<string, AssemblyDefinition> read = new();
    readonly string directory;

    public readonly RemovedTypes Removed;

    public Resolver(string directory)
    {
        this.directory = directory;
        Removed = new RemovedTypes(this);
    }

    public AssemblyDefinition Read(string name)
    {
        if (read.TryGetValue(name, out var a)) return a;
        string path = Path.Combine(directory, name + ".dll");
        if (!File.Exists(path)) path = Path.Combine(directory, "..", "..", "native", name + ".dll");
        return read[name] = File.Exists(path)
            ? AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = this, MetadataResolver = Removed, InMemory = true, ReadingMode = ReadingMode.Immediate })
            : null;
    }

    public override AssemblyDefinition Resolve(AssemblyNameReference name) => Read(name.Name);
    public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) => Read(name.Name);
}
