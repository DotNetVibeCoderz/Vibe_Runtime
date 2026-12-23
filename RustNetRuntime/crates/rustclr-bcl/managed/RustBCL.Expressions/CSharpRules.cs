// The rules of C# at run time: which member a name means, which overload fits,
// what converts to what and what an operator does, with the compiler's words
// for what is wrong. A plan is a delegate over the arguments of a call.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace Microsoft.CSharp.RuntimeBinder
{
    /// <summary>One argument of a dynamic call, as the rules see it.</summary>
    struct Arg
    {
        /// <summary>What it counts as; null for a value that is null.</summary>
        internal Type Type;
        internal object Value;
        internal string Name;
        internal bool Constant, ByRef, Out, Static;
        internal bool CanBeNull => Type == null || Nullable.GetUnderlyingType(Type) != null;
        internal Type Bare => Type == null ? null : Nullable.GetUnderlyingType(Type) ?? Type;
    }

    /// <summary>A method that takes the arguments, and how.</summary>
    sealed class Fit
    {
        internal MethodBase Method;
        internal ParameterInfo[] Parameters;
        /// <summary>For each argument, its parameter and the type it has to have.</summary>
        internal int[] Places;
        internal Type[] Types;
        /// <summary>Whether the last arguments go into an array.</summary>
        internal bool Expanded;
        internal bool Defaults;
    }

    static class Rules
    {
        const BindingFlags Own = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        /// <summary>BindingFlags.DoNotWrapExceptions.</summary>
        const BindingFlags Bare = (BindingFlags)0x02000000;

        internal static RuntimeBinderException No(string message) => new RuntimeBinderException(message);

        // -- names ---------------------------------------------------------------

        internal static string Name(Type t)
        {
            if (t == null) return "<null>";
            if (t.IsByRef) return Name(t.GetElementType());
            if (t.IsArray) return Name(t.GetElementType()) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
            if (t.IsGenericParameter) return t.Name;
            if (Nullable.GetUnderlyingType(t) is Type of) return Name(of) + "?";
            if (t == typeof(object)) return "object";
            if (t == typeof(void)) return "void";
            if (!t.IsEnum)
                switch (Type.GetTypeCode(t))
                {
                    case TypeCode.String: return "string";
                    case TypeCode.Boolean: return "bool";
                    case TypeCode.Char: return "char";
                    case TypeCode.SByte: return "sbyte";
                    case TypeCode.Byte: return "byte";
                    case TypeCode.Int16: return "short";
                    case TypeCode.UInt16: return "ushort";
                    case TypeCode.Int32: return "int";
                    case TypeCode.UInt32: return "uint";
                    case TypeCode.Int64: return "long";
                    case TypeCode.UInt64: return "ulong";
                    case TypeCode.Single: return "float";
                    case TypeCode.Double: return "double";
                    case TypeCode.Decimal: return "decimal";
                }
            return Named(t, t.GetGenericArguments());
        }

        static string Named(Type t, Type[] all)
        {
            Type outer = t.DeclaringType;
            string name = t.Name;
            int tick = name.IndexOf('`');
            if (tick >= 0) name = name.Substring(0, tick);
            int from = outer == null ? 0 : outer.GetGenericArguments().Length, to = Math.Min(t.GetGenericArguments().Length, all.Length);
            if (to > from)
            {
                var s = new StringBuilder(name).Append('<');
                for (int i = from; i < to; i++) s.Append(i > from ? "," : "").Append(Name(all[i]));
                name = s.Append('>').ToString();
            }
            return (outer != null ? Named(outer, all) + "." : string.IsNullOrEmpty(t.Namespace) ? "" : t.Namespace + ".") + name;
        }

        static string Name(ParameterInfo[] ps, int count)
        {
            var s = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                if (i > 0) s.Append(", ");
                if (ps[i].ParameterType.IsByRef) s.Append(ps[i].IsOut ? "out " : "ref ");
                else if (i == ps.Length - 1 && IsParams(ps[i])) s.Append("params ");
                s.Append(Name(ps[i].ParameterType));
            }
            return s.ToString();
        }

        internal static string Name(MemberInfo m)
        {
            string owner = Name(m.DeclaringType);
            switch (m)
            {
                case ConstructorInfo c:
                    string simple = m.DeclaringType.Name;
                    int tick = simple.IndexOf('`');
                    return owner + "." + (tick < 0 ? simple : simple.Substring(0, tick)) + "(" + Name(c.GetParameters(), c.GetParameters().Length) + ")";
                case MethodInfo f:
                    ParameterInfo[] ps = f.GetParameters();
                    // An indexer goes by its accessor here.
                    if (f.IsSpecialName && Indexer(f) is int count && count >= 0) return owner + ".this[" + Name(ps, count) + "]";
                    var s = new StringBuilder(owner).Append('.').Append(f.Name);
                    if (f.IsGenericMethod)
                    {
                        Type[] of = f.GetGenericArguments();
                        for (int i = 0; i < of.Length; i++) s.Append(i == 0 ? '<' : ',').Append(Name(of[i]));
                        s.Append('>');
                    }
                    return s.Append('(').Append(Name(ps, ps.Length)).Append(')').ToString();
                case PropertyInfo p when p.GetIndexParameters() is { Length: > 0 } index: return owner + ".this[" + Name(index, index.Length) + "]";
                default: return owner + "." + m.Name;
            }
        }

        /// <summary>How many indexes the accessor of an indexer takes; -1 for any other method.</summary>
        static int Indexer(MethodInfo f)
        {
            int count = f.GetParameters().Length;
            if (f.Name.StartsWith("get_") && count > 0) return count;
            if (f.Name.StartsWith("set_") && count > 1) return count - 1;
            return -1;
        }

        static bool IsParams(ParameterInfo p) => p.ParameterType.IsArray && p.IsDefined(typeof(ParamArrayAttribute), false);

        // -- members ---------------------------------------------------------------

        /// <summary>A type and what it inherits from, the nearest first.</summary>
        static List<Type> Levels(Type t)
        {
            var all = new List<Type>();
            for (Type b = t; b != null; b = b.BaseType) all.Add(b);
            if (t.IsInterface)
            {
                foreach (Type i in t.GetInterfaces()) all.Add(i);
                all.Add(typeof(object));
            }
            return all;
        }

        static Type Definition(Type t) => t.IsGenericType ? t.GetGenericTypeDefinition() : t;

        static bool Accessible(MemberInfo m, Type context)
        {
            bool open, assembly, family, both;
            switch (m)
            {
                case FieldInfo f: (open, assembly, family, both) = (f.IsPublic, f.IsAssembly || f.IsFamilyOrAssembly, f.IsFamily || f.IsFamilyOrAssembly, f.IsFamilyAndAssembly); break;
                case MethodBase b: (open, assembly, family, both) = (b.IsPublic, b.IsAssembly || b.IsFamilyOrAssembly, b.IsFamily || b.IsFamilyOrAssembly, b.IsFamilyAndAssembly); break;
                case PropertyInfo p: return p.GetGetMethod(true) is MethodInfo g && Accessible(g, context) || p.GetSetMethod(true) is MethodInfo s && Accessible(s, context);
                case EventInfo e: return Accessible(e.GetAddMethod(true), context);
                default: return true;
            }
            if (open) return true;
            if (context == null) return false;
            Type owner = Definition(m.DeclaringType);
            bool same = context.Assembly == owner.Assembly;
            if (assembly && same) return true;
            bool derived = false;
            for (Type c = context; c != null; c = c.DeclaringType)
            {
                if (Definition(c) == owner) return true;
                for (Type b = c.BaseType; b != null && !derived; b = b.BaseType) derived = Definition(b) == owner;
            }
            return derived && (family || both && same);
        }

        /// <summary>The fields, properties and events a name could mean, or its methods, from the nearest type that has any.</summary>
        static MemberInfo Find(Type t, string name, Type context, bool methods, out List<List<MethodBase>> group)
        {
            group = null;
            MemberInfo hidden = null;
            foreach (Type level in Levels(t))
            {
                MemberInfo found = level.GetField(name, Own);
                found ??= Property(level, name);
                found ??= level.GetEvent(name, Own);
                if (found != null)
                {
                    if (!Accessible(found, context)) { hidden ??= found; continue; }
                    if (group == null) return found;
                    break;
                }
                List<MethodBase> here = null;
                foreach (MethodInfo m in level.GetMethods(Own))
                {
                    if (m.Name != name) continue;
                    // An override is its first declaration, reached again below.
                    if (m.IsVirtual && level != t && level.IsInterface == false && Overrides(m)) continue;
                    if (m.IsVirtual && Overrides(m)) continue;
                    if (!Accessible(m, context)) { hidden ??= m; continue; }
                    (here ??= new List<MethodBase>()).Add(m);
                }
                if (here != null) (group ??= new List<List<MethodBase>>()).Add(here);
            }
            if (group != null) return methods ? null : group[0][0];
            if (hidden != null) throw No("'" + Name(hidden) + "' is inaccessible due to its protection level");
            throw No("'" + Name(t) + "' does not contain a definition for '" + name + "'");
        }

        static PropertyInfo Property(Type level, string name)
        {
            foreach (PropertyInfo p in level.GetProperties(Own)) if (p.Name == name && p.GetIndexParameters().Length == 0) return p;
            return null;
        }

        /// <summary>Whether a method has the slot of one further up.</summary>
        static bool Overrides(MethodInfo m) => (m.Attributes & MethodAttributes.VtableLayoutMask) == MethodAttributes.ReuseSlot && m.DeclaringType != typeof(object) && m.GetBaseDefinition().DeclaringType != m.DeclaringType;

        static Type Owner(in Arg target) => target.Static ? (Type)target.Value : target.Type ?? throw No("Cannot perform runtime binding on a null reference");

        static void Reach(MemberInfo m, bool isStatic, in Arg target, bool simple)
        {
            if (isStatic && !target.Static && !simple) throw No("Member '" + Name(m) + "' cannot be accessed with an instance reference; qualify it with a type name instead");
            if (!isStatic && target.Static) throw No("An object reference is required for the non-static field, method, or property '" + Name(m) + "'");
        }

        /// <summary>A method, on a target with the arguments in an array.</summary>
        static Func<object, object[], object> Call(MethodBase m) => new Caller(m).Run;

        /// <summary>
        /// Calls by reflection, and once it is worth it by code that takes the
        /// arguments out of the array and calls.
        /// </summary>
        sealed class Caller
        {
            const int Worthwhile = 100;
            readonly MethodBase _method;
            int _calls;
            Func<object, object[], object> _made;

            internal Caller(MethodBase m) => _method = m;

            internal object Run(object target, object[] values)
            {
                if (_made != null) return _made(target, values);
                if (++_calls == Worthwhile) _made = Make(_method);
                return _method is ConstructorInfo c ? c.Invoke(Bare, null, values, null) : _method.Invoke(target, Bare, null, values, null);
            }

            static Func<object, object[], object> Make(MethodBase m)
            {
                ParameterInfo[] ps = m.GetParameters();
                foreach (ParameterInfo p in ps) if (p.ParameterType.IsByRef) return null;
                Type on = m.DeclaringType;
                var made = new DynamicMethod("dynamic." + m.Name, typeof(object), new[] { typeof(object), typeof(object[]) }, typeof(Caller), true);
                ILGenerator il = made.GetILGenerator();
                if (!m.IsStatic && !m.IsConstructor)
                {
                    il.Emit(OpCodes.Ldarg_0);
                    if (on.IsValueType) il.Emit(OpCodes.Unbox, on); else il.Emit(OpCodes.Castclass, on);
                }
                for (int i = 0; i < ps.Length; i++)
                {
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Ldelem_Ref);
                    if (ps[i].ParameterType != typeof(object)) il.Emit(OpCodes.Unbox_Any, ps[i].ParameterType);
                }
                Type result = on;
                if (m is ConstructorInfo c) il.Emit(OpCodes.Newobj, c);
                else
                {
                    var f = (MethodInfo)m;
                    result = f.ReturnType;
                    il.Emit(f.IsStatic || on.IsValueType ? OpCodes.Call : OpCodes.Callvirt, f);
                }
                if (result == typeof(void)) il.Emit(OpCodes.Ldnull); else if (result.IsValueType) il.Emit(OpCodes.Box, result);
                il.Emit(OpCodes.Ret);
                return (Func<object, object[], object>)made.CreateDelegate(typeof(Func<object, object[], object>));
            }
        }

        internal static Func<object[], object> GetMember(string name, in Arg target, Type context)
        {
            Type t = Owner(target);
            MemberInfo m = Find(t, name, context, false, out _);
            switch (m)
            {
                case FieldInfo f:
                    Reach(f, f.IsStatic, target, false);
                    if (f.IsStatic) return _ => f.GetValue(null);
                    return a => f.GetValue(a[0]);
                case PropertyInfo p:
                    MethodInfo get = p.GetGetMethod(true) ?? throw No("The property or indexer '" + Name(p) + "' cannot be used in this context because it lacks the get accessor");
                    if (!Accessible(get, context)) throw No("The property or indexer '" + Name(p) + "' cannot be used in this context because the get accessor is inaccessible");
                    Reach(p, get.IsStatic, target, false);
                    Func<object, object[], object> read = Call(get);
                    if (get.IsStatic) return _ => read(null, null);
                    return a => read(a[0], null);
                case EventInfo e: throw No("The event '" + Name(e) + "' can only appear on the left hand side of +=");
                default: throw No("Cannot convert method group '" + name + "' to non-delegate type 'object'. Did you intend to invoke the method?");
            }
        }

        internal static Func<object[], object> SetMember(string name, in Arg target, in Arg value, Type context, bool compound, bool ck)
        {
            Type t = Owner(target);
            MemberInfo m = Find(t, name, context, false, out _);
            switch (m)
            {
                case FieldInfo f:
                    Reach(f, f.IsStatic, target, false);
                    if (f.IsLiteral) throw No("The left-hand side of an assignment must be a variable, property or indexer");
                    if (f.IsInitOnly) throw No(f.IsStatic ? "A static readonly field cannot be assigned to (except in a static constructor or a variable initializer)" : "A readonly field cannot be assigned to (except in a constructor or a variable initializer)");
                    Func<object, object> change = Converted(value, f.FieldType, compound, ck);
                    return a => { object v = change == null ? a[1] : change(a[1]); f.SetValue(f.IsStatic ? null : a[0], v); return v; };
                case PropertyInfo p:
                    MethodInfo set = p.GetSetMethod(true) ?? throw No("Property or indexer '" + Name(p) + "' cannot be assigned to -- it is read only");
                    if (!Accessible(set, context)) throw No("The property or indexer '" + Name(p) + "' cannot be used in this context because the set accessor is inaccessible");
                    Reach(p, set.IsStatic, target, false);
                    Func<object, object> into = Converted(value, p.PropertyType, compound, ck);
                    Func<object, object[], object> write = Call(set);
                    bool shared = set.IsStatic;
                    return a => { object v = into == null ? a[1] : into(a[1]); write(shared ? null : a[0], new[] { v }); return v; };
                case EventInfo e: throw No("The event '" + Name(e) + "' can only appear on the left hand side of +=");
                default: throw No("Cannot assign to '" + name + "' because it is a 'method group'");
            }
        }

        internal static bool IsEvent(string name, in Arg target, Type context)
        {
            if (target.Type == null && !target.Static) throw No("Cannot perform runtime binding on a null reference");
            foreach (Type level in Levels(Owner(target)))
            {
                if (level.GetEvent(name, Own) is EventInfo e && Accessible(e, context)) return true;
                if (level.GetField(name, Own) != null || Property(level, name) != null) return false;
            }
            return false;
        }

        // -- calls -------------------------------------------------------------------

        /// <summary>Calls what a member holds, where the member is no method.</summary>
        internal delegate object Invoking(object callee, object[] arguments);

        internal static Func<object[], object> InvokeMember(string name, Type[] typeArguments, Arg[] args, Type context, bool simple, bool discarded, Invoking invoking)
        {
            Type t = Owner(args[0]);
            MemberInfo m = Find(t, name, context, true, out List<List<MethodBase>> group);
            if (m != null)
            {
                Type held = m is FieldInfo f ? f.FieldType : m is PropertyInfo p ? p.PropertyType : ((EventInfo)m).EventHandlerType;
                if (m is EventInfo) throw No("The event '" + Name(m) + "' can only appear on the left hand side of +=");
                if (!typeof(Delegate).IsAssignableFrom(held) && held != typeof(object)) throw No("Non-invocable member '" + Name(m) + "' cannot be used like a method.");
                Func<object[], object> get = GetMember(name, args[0], context);
                return a => invoking(get(a), a);
            }
            var rest = new Arg[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);
            Fit fit = Resolve(group, rest, typeArguments, name, null);
            var method = (MethodInfo)fit.Method;
            Reach(method, method.IsStatic, args[0], simple);
            if (method.ReturnType == typeof(void) && !discarded) throw No("Cannot implicitly convert type 'void' to 'object'");
            Func<object[], object[]> values = Values(fit, rest, 1);
            bool isStatic = method.IsStatic;
            Action<object[], object[]> back = Back(fit, rest, 1);
            Func<object, object[], object> call = Call(method);
            if (back == null) return a => call(isStatic ? null : a[0], values(a));
            return a => { object[] v = values(a); object r = call(isStatic ? null : a[0], v); back(a, v); return r; };
        }

        internal static Func<object[], object> InvokeConstructor(Arg[] args, Type context)
        {
            var t = (Type)args[0].Value;
            var rest = new Arg[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);
            if (rest.Length == 0 && t.IsValueType) return _ => Activator.CreateInstance(t);
            var own = new List<MethodBase>();
            MethodBase hidden = null;
            foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (Accessible(c, context)) own.Add(c); else hidden ??= c;
            if (own.Count == 0 && hidden != null) throw No("'" + Name(hidden) + "' is inaccessible due to its protection level");
            Fit fit = Resolve(new List<List<MethodBase>> { own }, rest, null, null, "'" + Name(t) + "' does not contain a constructor that takes " + rest.Length + " arguments");
            Func<object[], object[]> values = Values(fit, rest, 1);
            Action<object[], object[]> back = Back(fit, rest, 1);
            Func<object, object[], object> create = Call(fit.Method);
            return a => { object[] v = values(a); object made = create(null, v); back?.Invoke(a, v); return made; };
        }

        internal static Func<object[], object> Invoke(Arg[] args, bool discarded)
        {
            Type t = Owner(args[0]);
            if (!typeof(Delegate).IsAssignableFrom(t)) throw No("Cannot invoke a non-delegate type");
            MethodInfo invoke = t.GetMethod("Invoke");
            var rest = new Arg[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);
            Fit fit;
            try { fit = Resolve(new List<List<MethodBase>> { new List<MethodBase> { invoke } }, rest, null, null, "Delegate '" + t.Name.Split('`')[0] + "' does not take '" + rest.Length + "' arguments"); }
            catch (RuntimeBinderException e) when (e.Message.StartsWith("The best overloaded")) { throw No("Delegate '" + Name(t) + "' has some invalid arguments"); }
            if (invoke.ReturnType == typeof(void) && !discarded) throw No("Cannot implicitly convert type 'void' to 'object'");
            Func<object[], object[]> values = Values(fit, rest, 1);
            Action<object[], object[]> back = Back(fit, rest, 1);
            Func<object, object[], object> call = Call(invoke);
            return a => { object[] v = values(a); object r = call(a[0], v); back?.Invoke(a, v); return r; };
        }

        // -- indexes -------------------------------------------------------------------

        internal static Func<object[], object> GetIndex(Arg[] args, Type context)
        {
            Type t = Owner(args[0]);
            if (t.IsArray)
            {
                Func<object[], int[]> at = Places(t, args, args.Length - 1);
                if (args.Length == 2 && args[1].Type == typeof(int)) return a => ((Array)a[0]).GetValue((int)a[1]);
                return a => ((Array)a[0]).GetValue(at(a));
            }
            Fit fit = Indexer(t, args, args.Length - 1, false, context);
            Arg[] indexes = Indexes(args, args.Length - 1);
            Func<object[], object[]> values = Values(fit, indexes, 1);
            Func<object, object[], object> read = Call(fit.Method);
            return a => read(a[0], values(a));
        }

        internal static Func<object[], object> SetIndex(Arg[] args, Type context, bool compound, bool ck)
        {
            Type t = Owner(args[0]);
            int count = args.Length - 2;
            Arg value = args[args.Length - 1];
            if (t.IsArray)
            {
                Func<object[], int[]> at = Places(t, args, count);
                Func<object, object> into = Converted(value, t.GetElementType(), compound, ck);
                if (count == 1 && args[1].Type == typeof(int)) return a => { object v = into == null ? a[2] : into(a[2]); ((Array)a[0]).SetValue(v, (int)a[1]); return v; };
                return a => { object v = into == null ? a[count + 1] : into(a[count + 1]); ((Array)a[0]).SetValue(v, at(a)); return v; };
            }
            Fit fit = Indexer(t, args, count, true, context);
            Func<object[], object[]> values = Values(fit, Indexes(args, count), 1);
            ParameterInfo[] all = fit.Method.GetParameters();
            Func<object, object> change = Converted(value, all[all.Length - 1].ParameterType, compound, ck);
            Func<object, object[], object> write = Call(fit.Method);
            return a =>
            {
                object v = change == null ? a[count + 1] : change(a[count + 1]);
                object[] made = values(a), every = new object[made.Length + 1];
                Array.Copy(made, every, made.Length);
                every[made.Length] = v;
                write(a[0], every);
                return v;
            };
        }

        static Arg[] Indexes(Arg[] args, int count)
        {
            var some = new Arg[count];
            Array.Copy(args, 1, some, 0, count);
            return some;
        }

        static Func<object[], int[]> Places(Type t, Arg[] args, int count)
        {
            if (t.GetArrayRank() != count) throw No("Wrong number of indices inside []; expected " + t.GetArrayRank());
            var change = new Func<object, object>[count];
            for (int i = 0; i < count; i++) change[i] = ArrayIndex(args[i + 1]);
            return a =>
            {
                var at = new int[count];
                for (int i = 0; i < count; i++) at[i] = checked((int)Numbers.Long(change[i] == null ? a[i + 1] : change[i](a[i + 1])));
                return at;
            };
        }

        /// <summary>An index of an array: an int, or what of uint, long and ulong it converts to.</summary>
        internal static Func<object, object> ArrayIndex(in Arg a)
        {
            foreach (Type t in new[] { typeof(int), typeof(uint), typeof(long), typeof(ulong) })
                if (Implicit(a, t)) return Converted(a, t, false, false);
            return Converted(a, typeof(int), false, false);
        }

        static Fit Indexer(Type t, Arg[] args, int count, bool set, Type context)
        {
            var levels = new List<List<MethodBase>>();
            PropertyInfo without = null;
            foreach (Type level in Levels(t))
            {
                List<MethodBase> here = null;
                foreach (PropertyInfo p in level.GetProperties(Own))
                {
                    if (p.GetIndexParameters().Length == 0) continue;
                    MethodInfo m = set ? p.GetSetMethod(true) : p.GetGetMethod(true);
                    if (m == null) { without ??= p; continue; }
                    if (Accessible(m, context)) (here ??= new List<MethodBase>()).Add(m);
                }
                if (here != null) levels.Add(here);
            }
            if (levels.Count == 0)
                throw No(without == null ? "Cannot apply indexing with [] to an expression of type '" + Name(t) + "'"
                    : set ? "Property or indexer '" + Name(without) + "' cannot be assigned to -- it is read only"
                    : "The property or indexer '" + Name(without) + "' cannot be used in this context because it lacks the get accessor");
            return Resolve(levels, Indexes(args, count), null, "this", null, set);
        }

        // -- overloads -------------------------------------------------------------------

        static Fit Resolve(List<List<MethodBase>> levels, Arg[] args, Type[] typeArguments, string name, string wrongCount, bool setter = false)
        {
            MethodBase counted = null, uninferred = null;
            string named = null;
            foreach (List<MethodBase> level in levels)
            {
                var fits = new List<Fit>();
                foreach (MethodBase one in level)
                {
                    MethodBase m = one;
                    if (typeArguments != null && typeArguments.Length > 0)
                    {
                        if (!m.IsGenericMethodDefinition || m.GetGenericArguments().Length != typeArguments.Length) continue;
                        m = ((MethodInfo)m).MakeGenericMethod(typeArguments);
                    }
                    ParameterInfo[] ps = m.GetParameters();
                    if (setter) Array.Resize(ref ps, ps.Length - 1);
                    bool takesMore = ps.Length > 0 && IsParams(ps[ps.Length - 1]);
                    for (int form = 0; form < (takesMore ? 2 : 1); form++)
                    {
                        Fit fit = Placed(m, ps, args, form == 1, ref named);
                        if (fit == null) continue;
                        MethodBase of = m;
                        if (m.IsGenericMethodDefinition)
                        {
                            Type[] inferred = Infer(m, fit, args);
                            if (inferred == null) { uninferred ??= m; continue; }
                            try { of = ((MethodInfo)m).MakeGenericMethod(inferred); }
                            catch (ArgumentException) { uninferred ??= m; continue; }
                            fit = Placed(of, of.GetParameters(), args, form == 1, ref named);
                        }
                        bool takes = true;
                        for (int i = 0; takes && i < args.Length; i++) takes = Takes(args[i], fit.Types[i], fit.Parameters[fit.Places[i]]);
                        if (takes) { fits.Add(fit); break; }
                        counted ??= of;
                    }
                }
                if (fits.Count == 0) continue;
                Fit best = fits[0];
                if (fits.Count > 1)
                {
                    best = null;
                    foreach (Fit a in fits)
                    {
                        bool wins = true;
                        foreach (Fit b in fits) if (b != a && Better(a, b, args) <= 0) { wins = false; break; }
                        if (wins) { best = a; break; }
                    }
                    if (best == null)
                    {
                        // The two that nothing beats.
                        Fit first = null, second = null;
                        foreach (Fit a in fits)
                        {
                            bool beaten = false;
                            foreach (Fit b in fits) if (b != a && Better(b, a, args) > 0) { beaten = true; break; }
                            if (beaten) continue;
                            if (first == null) first = a; else { second = a; break; }
                        }
                        throw No("The call is ambiguous between the following methods or properties: '" + Name((first ?? fits[0]).Method) + "' and '" + Name((second ?? fits[1]).Method) + "'");
                    }
                }
                return best;
            }
            if (counted != null) throw No("The best overloaded method match for '" + Name(counted) + "' has some invalid arguments");
            if (uninferred != null) throw No("The type arguments for method '" + Name(uninferred) + "' cannot be inferred from the usage. Try specifying the type arguments explicitly.");
            if (named != null) throw No("The best overload for '" + (name ?? "") + "' does not have a parameter named '" + named + "'");
            throw No(wrongCount ?? (name == "this" ? "No overload for method 'this' takes " + args.Length + " arguments" : "No overload for method '" + name + "' takes " + args.Length + " arguments"));
        }

        /// <summary>Which parameter each argument goes to, by count and by name alone.</summary>
        static Fit Placed(MethodBase m, ParameterInfo[] ps, Arg[] args, bool expanded, ref string named)
        {
            var fit = new Fit { Method = m, Parameters = ps, Places = new int[args.Length], Types = new Type[args.Length], Expanded = expanded };
            var used = new bool[ps.Length];
            int most = expanded ? ps.Length - 1 : ps.Length;
            for (int i = 0; i < args.Length; i++)
            {
                int at;
                if (args[i].Name != null)
                {
                    at = Array.FindIndex(ps, p => p.Name == args[i].Name);
                    if (at < 0) { named ??= args[i].Name; return null; }
                    if (used[at]) return null;
                }
                else if (i < most) at = i;
                else if (expanded) at = ps.Length - 1;
                else return null;
                used[at] = true;
                fit.Places[i] = at;
                Type t = ps[at].ParameterType;
                fit.Types[i] = expanded && at == ps.Length - 1 ? t.GetElementType() : t;
            }
            for (int i = 0; i < most; i++)
            {
                if (used[i]) continue;
                if (!ps[i].IsOptional) return null;
                fit.Defaults = true;
            }
            return fit;
        }

        static bool Takes(in Arg a, Type t, ParameterInfo p)
        {
            if (!t.IsByRef) return !a.ByRef && !a.Out && Implicit(a, t);
            Type of = t.GetElementType();
            if (!a.ByRef && !a.Out) return p.IsIn && Implicit(a, of);
            return a.Out ? true : a.Type == null || a.Type == of || of.IsAssignableFrom(a.Type) && !of.IsValueType;
        }

        /// <summary>Above zero where the first is the better one, below where the second is.</summary>
        static int Better(Fit a, Fit b, Arg[] args)
        {
            bool first = false, second = false, same = true;
            for (int i = 0; i < args.Length; i++)
            {
                if (a.Types[i] == b.Types[i]) continue;
                same = false;
                int one = Better(args[i], a.Types[i], b.Types[i]);
                if (one > 0) first = true; else if (one < 0) second = true;
            }
            if (first != second) return first ? 1 : -1;
            if (first || !same) return 0;
            bool g1 = a.Method.IsGenericMethod, g2 = b.Method.IsGenericMethod;
            if (g1 != g2) return g1 ? -1 : 1;
            if (a.Expanded != b.Expanded) return a.Expanded ? -1 : 1;
            if (a.Expanded && a.Parameters.Length != b.Parameters.Length) return a.Parameters.Length > b.Parameters.Length ? 1 : -1;
            if (a.Defaults != b.Defaults) return a.Defaults ? -1 : 1;
            return g1 ? MoreSpecific(a.Method, b.Method) : 0;
        }

        static int MoreSpecific(MethodBase a, MethodBase b)
        {
            ParameterInfo[] p = ((MethodInfo)a).GetGenericMethodDefinition().GetParameters(), q = ((MethodInfo)b).GetGenericMethodDefinition().GetParameters();
            int balance = 0;
            for (int i = 0; i < Math.Min(p.Length, q.Length); i++)
            {
                bool x = p[i].ParameterType.IsGenericParameter, y = q[i].ParameterType.IsGenericParameter;
                if (x != y) balance += x ? -1 : 1;
            }
            return balance;
        }

        static int Better(in Arg a, Type x, Type y)
        {
            if (x.IsByRef) x = x.GetElementType();
            if (y.IsByRef) y = y.GetElementType();
            if (x == y) return 0;
            if (a.Type == x) return 1;
            if (a.Type == y) return -1;
            bool xy = Standard(x, y) || User(x, y, false) != null, yx = Standard(y, x) || User(y, x, false) != null;
            if (xy != yx) return xy ? 1 : -1;
            Type bx = Nullable.GetUnderlyingType(x) ?? x, by = Nullable.GetUnderlyingType(y) ?? y;
            if (Signed(bx) && Unsigned(by)) return 1;
            if (Unsigned(bx) && Signed(by)) return -1;
            return 0;
        }

        static bool Signed(Type t) => t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(sbyte);
        static bool Unsigned(Type t) => t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(byte);

        // -- type inference ----------------------------------------------------------------

        static Type[] Infer(MethodBase m, Fit fit, Arg[] args)
        {
            Type[] open = m.GetGenericArguments();
            var exact = new Type[open.Length];
            var bounds = new List<Type>[open.Length];
            bool agreed = true;

            void Match(Type formal, Type actual, bool precise)
            {
                if (actual == null) return;
                if (formal.IsByRef) { Match(formal.GetElementType(), actual, true); return; }
                if (formal.IsGenericParameter)
                {
                    int n = Array.IndexOf(open, formal);
                    if (n < 0) return;
                    if (precise) { if (exact[n] != null && exact[n] != actual) agreed = false; exact[n] = actual; }
                    else (bounds[n] ??= new List<Type>()).Add(actual);
                    return;
                }
                if (formal.IsArray)
                {
                    if (actual.IsArray && actual.GetArrayRank() == formal.GetArrayRank()) Match(formal.GetElementType(), actual.GetElementType(), precise || actual.GetElementType().IsValueType);
                    return;
                }
                if (!formal.IsGenericType) return;
                Type of = formal.GetGenericTypeDefinition();
                Type[] wants = formal.GetGenericArguments();
                if (of == typeof(Nullable<>)) { Match(wants[0], Nullable.GetUnderlyingType(actual) ?? actual, precise); return; }
                if (actual.IsArray)
                {
                    if (wants.Length == 1 && formal.IsInterface && actual.GetArrayRank() == 1) Match(wants[0], actual.GetElementType(), actual.GetElementType().IsValueType);
                    return;
                }
                Type found = null;
                foreach (Type t in Levels(actual))
                {
                    if (t.IsGenericType && t.GetGenericTypeDefinition() == of) { found = t; break; }
                }
                if (found == null && formal.IsInterface)
                    foreach (Type t in actual.GetInterfaces())
                        if (t.IsGenericType && t.GetGenericTypeDefinition() == of)
                        {
                            if (found != null && found != t) return;
                            found = t;
                        }
                if (found == null) return;
                Type[] has = found.GetGenericArguments(), kinds = of.GetGenericArguments();
                for (int i = 0; i < wants.Length; i++)
                    Match(wants[i], has[i], (kinds[i].GenericParameterAttributes & GenericParameterAttributes.Covariant) == 0 || has[i].IsValueType);
            }

            for (int i = 0; i < args.Length; i++) Match(fit.Types[i], args[i].Type, false);
            if (!agreed) return null;
            var made = new Type[open.Length];
            for (int n = 0; n < made.Length; n++)
            {
                List<Type> some = bounds[n];
                if (exact[n] != null)
                {
                    made[n] = exact[n];
                    if (some != null) foreach (Type t in some) if (!Implicit(new Arg { Type = t }, made[n])) return null;
                    continue;
                }
                if (some == null) return null;
                foreach (Type t in some)
                    if (some.TrueForAll(u => u == t || Standard(u, t))) { made[n] = t; break; }
                if (made[n] == null) return null;
            }
            return made;
        }

        // -- arguments -----------------------------------------------------------------------

        /// <summary>The array a method is called with, from the arguments of the site at <paramref name="from"/> on.</summary>
        static Func<object[], object[]> Values(Fit fit, Arg[] args, int from)
        {
            ParameterInfo[] ps = fit.Parameters;
            int count = ps.Length;
            var change = new Func<object, object>[args.Length];
            bool plain = !fit.Expanded && !fit.Defaults && args.Length == count;
            for (int i = 0; i < args.Length; i++)
            {
                Type t = fit.Types[i];
                if (!args[i].Out && !args[i].ByRef) change[i] = Converted(args[i], t.IsByRef ? t.GetElementType() : t, false, false);
                plain &= fit.Places[i] == i;
            }
            if (count == 0) return _ => null;
            if (plain)
                return a =>
                {
                    var made = new object[change.Length];
                    for (int i = 0; i < made.Length; i++) made[i] = change[i] == null ? a[i + from] : change[i](a[i + from]);
                    return made;
                };
            var given = new object[count];
            var used = new bool[count];
            foreach (int p in fit.Places) used[p] = true;
            for (int p = 0; p < count; p++) if (!used[p] && !(fit.Expanded && p == count - 1)) given[p] = Default(ps[p]);
            int[] places = fit.Places;
            Type element = fit.Expanded ? ps[count - 1].ParameterType.GetElementType() : null;
            int extra = 0;
            if (fit.Expanded) foreach (int p in places) if (p == count - 1) extra++;
            return a =>
            {
                var made = (object[])given.Clone();
                Array rest = element == null ? null : Array.CreateInstance(element, extra);
                int n = 0;
                for (int i = 0; i < places.Length; i++)
                {
                    object v = change[i] == null ? a[i + from] : change[i](a[i + from]);
                    if (rest != null && places[i] == count - 1) rest.SetValue(v, n++); else made[places[i]] = v;
                }
                if (rest != null) made[count - 1] = rest;
                return made;
            };
        }

        static object Default(ParameterInfo p)
        {
            object v = p.HasDefaultValue ? p.DefaultValue : null;
            Type t = p.ParameterType;
            if (v == null || v is DBNull || v == Type.Missing) return t.IsValueType && Nullable.GetUnderlyingType(t) == null ? Activator.CreateInstance(t) : null;
            Type of = Nullable.GetUnderlyingType(t) ?? t;
            return of.IsEnum && v.GetType() != of ? Enum.ToObject(of, v) : v;
        }

        /// <summary>What to do with `ref` and `out` arguments afterwards; null where there are none.</summary>
        static Action<object[], object[]> Back(Fit fit, Arg[] args, int from)
        {
            List<int> some = null;
            for (int i = 0; i < args.Length; i++) if (args[i].ByRef || args[i].Out) (some ??= new List<int>()).Add(i);
            if (some == null) return null;
            return (a, v) => { foreach (int i in some) a[i + from] = v[fit.Places[i]]; };
        }

        // -- conversions -----------------------------------------------------------------------

        internal static bool Implicit(in Arg a, Type to)
        {
            if (to.IsByRef) to = to.GetElementType();
            if (a.Type == null) return !to.IsValueType || Nullable.GetUnderlyingType(to) != null;
            if (a.Type == to || to == typeof(object)) return true;
            return Standard(a.Type, to) || a.Constant && Constant(a, to) || User(a.Type, to, false) != null;
        }

        /// <summary>Whether a constant's value goes into a smaller type, or is the 0 of an enum.</summary>
        static bool Constant(in Arg a, Type to)
        {
            Type t = Nullable.GetUnderlyingType(to) ?? to;
            if (a.Value == null || a.Type.IsEnum) return false;
            if (t.IsEnum) return Numbers.IsInteger(a.Type) && Numbers.IsZero(a.Value);
            if (a.Type == typeof(int)) return Numbers.Holds(Type.GetTypeCode(t), (int)a.Value);
            return a.Type == typeof(long) && t == typeof(ulong) && (long)a.Value >= 0;
        }

        /// <summary>The implicit conversions of the language: numbers, references, boxes, nullables.</summary>
        internal static bool Standard(Type from, Type to)
        {
            if (from == to) return true;
            Type nullable = Nullable.GetUnderlyingType(to), was = Nullable.GetUnderlyingType(from);
            if (nullable != null) return from.IsValueType && Standard(was ?? from, nullable);
            if (from.IsValueType && to.IsValueType) return was == null && Numbers.Widens(from, to);
            if (from.IsArray && to.IsArray && (from.GetElementType().IsValueType || to.GetElementType().IsValueType)) return from.GetElementType() == to.GetElementType() && from.GetArrayRank() == to.GetArrayRank();
            return !to.IsValueType && to.IsAssignableFrom(was ?? from);
        }

        sealed class UserConversion
        {
            internal MethodInfo Method;
            internal Type From, To;
        }

        static UserConversion User(Type from, Type to, bool isExplicit)
        {
            Type f = Nullable.GetUnderlyingType(from) ?? from, t = Nullable.GetUnderlyingType(to) ?? to;
            if (f.IsInterface || t.IsInterface || f == typeof(object) || t == typeof(object) || Known(f) && Known(t)) return null;
            UserConversion best = null;
            int score = -1;
            foreach (Type owner in new[] { f, t })
                for (Type level = owner; level != null && level != typeof(object) && level != typeof(ValueType); level = level.BaseType)
                {
                    if (Known(level)) break;
                    foreach (MethodInfo m in level.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    {
                        bool soft = m.Name == "op_Implicit";
                        if (!soft && !(isExplicit && m.Name == "op_Explicit")) continue;
                        Type p = m.GetParameters()[0].ParameterType, r = m.ReturnType;
                        bool fits = isExplicit ? (Standard(f, p) || Explicit(f, p)) && (Standard(r, t) || Explicit(r, t)) : Standard(f, p) && Standard(r, t);
                        if (!fits) continue;
                        int n = (p == f ? 4 : Standard(f, p) ? 1 : 0) + (r == t ? 4 : Standard(r, t) ? 1 : 0) + (soft ? 1 : 0);
                        if (n <= score) continue;
                        (best, score) = (new UserConversion { Method = m, From = p, To = r }, n);
                    }
                }
            return best;
        }

        /// <summary>Types whose conversions are the language's own.</summary>
        static bool Known(Type t) => t.IsEnum || t.IsPrimitive || t == typeof(decimal) || t == typeof(string) || t.IsArray || typeof(Delegate).IsAssignableFrom(t);

        /// <summary>The explicit conversions that are not implicit ones, without a user's.</summary>
        static bool Explicit(Type from, Type to)
        {
            Type f = Nullable.GetUnderlyingType(from) ?? from, t = Nullable.GetUnderlyingType(to) ?? to;
            if (f.IsValueType && t.IsValueType) return f == t || Numbers.IsNumber(f) && Numbers.IsNumber(t);
            if (from.IsAssignableFrom(to)) return true;
            return to.IsInterface && !from.IsSealed && !from.IsValueType || from.IsInterface && !to.IsSealed;
        }

        /// <summary>What makes a value of <paramref name="to"/> of an argument; null where it is one as it is.</summary>
        internal static Func<object, object> Converted(in Arg a, Type to, bool isExplicit, bool ck)
        {
            if (a.Type == null)
            {
                if (to.IsValueType && Nullable.GetUnderlyingType(to) == null) throw No("Cannot convert null to '" + Name(to) + "' because it is a non-nullable value type");
                return null;
            }
            if (a.Type == to || to == typeof(object)) return null;
            if (Standard(a.Type, to) || a.Constant && Constant(a, to)) return Change(a.Type, to, false);
            if (User(a.Type, to, false) is UserConversion soft) return Through(soft, a.Type, to, false);
            if (Explicit(a.Type, to) || isExplicit && User(a.Type, to, true) != null)
            {
                if (!isExplicit) throw No("Cannot implicitly convert type '" + Name(a.Type) + "' to '" + Name(to) + "'. An explicit conversion exists (are you missing a cast?)");
                return User(a.Type, to, true) is UserConversion hard ? Through(hard, a.Type, to, ck) : Change(a.Type, to, ck);
            }
            if (!isExplicit && User(a.Type, to, true) != null) throw No("Cannot implicitly convert type '" + Name(a.Type) + "' to '" + Name(to) + "'. An explicit conversion exists (are you missing a cast?)");
            throw No((isExplicit ? "Cannot convert type '" : "Cannot implicitly convert type '") + Name(a.Type) + "' to '" + Name(to) + "'");
        }

        static Func<object, object> Through(UserConversion c, Type from, Type to, bool ck)
        {
            Func<object, object> before = c.From == from ? null : Change(from, c.From, ck), after = c.To == to ? null : Change(c.To, to, ck);
            bool lifts = Nullable.GetUnderlyingType(from) != null && c.From.IsValueType && Nullable.GetUnderlyingType(c.From) == null;
            Func<object, object[], object> convert = Call(c.Method);
            return v =>
            {
                if (v == null && lifts) return null;
                object made = convert(null, new[] { before == null ? v : before(v) });
                return after == null ? made : after(made);
            };
        }

        static Func<object, object> Change(Type from, Type to, bool ck)
        {
            Type t = Nullable.GetUnderlyingType(to);
            if (t != null)
            {
                Type f = Nullable.GetUnderlyingType(from) ?? from;
                if (f == t || !f.IsValueType) return null;
                Func<object, object> inner = Change(f, t, ck);
                return inner == null ? null : v => v == null ? null : inner(v);
            }
            if (!to.IsValueType)
            {
                if (to.IsAssignableFrom(from) || from.IsValueType) return null;
                return v => v == null || to.IsInstanceOfType(v) ? v : throw new InvalidCastException("Unable to cast object of type '" + v.GetType() + "' to type '" + to + "'.");
            }
            bool nullable = Nullable.GetUnderlyingType(from) != null;
            Type of = Nullable.GetUnderlyingType(from) ?? from;
            if (of == to) return nullable ? Ops.Valued : null;
            if (!from.IsValueType) return v => to.IsInstanceOfType(v) ? v : v == null ? throw new NullReferenceException() : throw new InvalidCastException("Unable to cast object of type '" + v.GetType() + "' to type '" + to + "'.");
            if (to.IsEnum) { TypeCode under = Type.GetTypeCode(Enum.GetUnderlyingType(to)); return v => Enum.ToObject(to, Numbers.Change(Ops.Valued(v), under, ck)); }
            TypeCode code = Type.GetTypeCode(to);
            return v => Numbers.Change(Ops.Valued(v), code, ck);
        }

        internal static Func<object[], object> Convert(in Arg a, Type to, bool isExplicit, bool index, bool ck)
        {
            Func<object, object> change = index ? ArrayIndex(a) : Converted(a, to, isExplicit, ck);
            if (change == null) return v => v[0];
            return v => change(v[0]);
        }

        // -- operators -----------------------------------------------------------------------------

        static (string Name, string Sign) Named(ExpressionType op) => op switch
        {
            ExpressionType.Add => ("op_Addition", "+"), ExpressionType.Subtract => ("op_Subtraction", "-"), ExpressionType.Multiply => ("op_Multiply", "*"),
            ExpressionType.Divide => ("op_Division", "/"), ExpressionType.Modulo => ("op_Modulus", "%"), ExpressionType.And => ("op_BitwiseAnd", "&"),
            ExpressionType.Or => ("op_BitwiseOr", "|"), ExpressionType.ExclusiveOr => ("op_ExclusiveOr", "^"), ExpressionType.LeftShift => ("op_LeftShift", "<<"),
            ExpressionType.RightShift => ("op_RightShift", ">>"), ExpressionType.Equal => ("op_Equality", "=="), ExpressionType.NotEqual => ("op_Inequality", "!="),
            ExpressionType.LessThan => ("op_LessThan", "<"), ExpressionType.LessThanOrEqual => ("op_LessThanOrEqual", "<="), ExpressionType.GreaterThan => ("op_GreaterThan", ">"),
            ExpressionType.GreaterThanOrEqual => ("op_GreaterThanOrEqual", ">="), ExpressionType.Negate => ("op_UnaryNegation", "-"), ExpressionType.UnaryPlus => ("op_UnaryPlus", "+"),
            ExpressionType.Not => ("op_LogicalNot", "!"), ExpressionType.OnesComplement => ("op_OnesComplement", "~"), ExpressionType.Increment => ("op_Increment", "++"),
            ExpressionType.Decrement => ("op_Decrement", "--"), ExpressionType.IsTrue => ("op_True", "true"), ExpressionType.IsFalse => ("op_False", "false"), _ => (null, op.ToString()),
        };

        /// <summary>Compound assignment and checked arithmetic as the operator they are of.</summary>
        static ExpressionType Plain(ExpressionType op) => op switch
        {
            ExpressionType.AddAssign or ExpressionType.AddChecked or ExpressionType.AddAssignChecked => ExpressionType.Add,
            ExpressionType.SubtractAssign or ExpressionType.SubtractChecked or ExpressionType.SubtractAssignChecked => ExpressionType.Subtract,
            ExpressionType.MultiplyAssign or ExpressionType.MultiplyChecked or ExpressionType.MultiplyAssignChecked => ExpressionType.Multiply,
            ExpressionType.DivideAssign => ExpressionType.Divide, ExpressionType.ModuloAssign => ExpressionType.Modulo, ExpressionType.AndAssign => ExpressionType.And,
            ExpressionType.OrAssign => ExpressionType.Or, ExpressionType.ExclusiveOrAssign => ExpressionType.ExclusiveOr, ExpressionType.LeftShiftAssign => ExpressionType.LeftShift,
            ExpressionType.RightShiftAssign => ExpressionType.RightShift, ExpressionType.NegateChecked => ExpressionType.Negate, _ => op,
        };

        static bool Compares(ExpressionType op) => op is ExpressionType.Equal or ExpressionType.NotEqual || Orders(op);
        static bool Orders(ExpressionType op) => op is ExpressionType.LessThan or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual;

        /// <summary>An operator where an operand may be null.</summary>
        static Func<object[], object> Lifted(ExpressionType op, bool lifts, Func<object, object, object> f)
        {
            if (!lifts) return a => f(a[0], a[1]);
            return a => a[0] != null && a[1] != null ? f(a[0], a[1])
                : op == ExpressionType.Equal ? a[0] == a[1] : op == ExpressionType.NotEqual ? a[0] != a[1] : Orders(op) ? false : null;
        }

        static MethodInfo Operator(string name, Type l, Type r, Arg[] args)
        {
            var levels = new List<MethodBase>();
            foreach (Type owner in l == r ? new[] { l } : new[] { l, r })
            {
                if (owner == null || Known(owner) || owner.IsInterface) continue;
                for (Type t = owner; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
                {
                    int before = levels.Count;
                    foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
                        if (m.Name == name && m.GetParameters().Length == args.Length && !levels.Contains(m)) levels.Add(m);
                    if (levels.Count > before) break;
                }
            }
            if (levels.Count == 0) return null;
            // A null goes to a struct's operator too, which is then lifted.
            var tried = (Arg[])args.Clone();
            string named = null;
            var fits = new List<Fit>();
            foreach (MethodBase m in levels)
            {
                ParameterInfo[] ps = m.GetParameters();
                bool takes = true;
                for (int i = 0; takes && i < args.Length; i++)
                {
                    Type p = ps[i].ParameterType;
                    takes = args[i].Type == null || Implicit(new Arg { Type = args[i].Bare, Constant = args[i].Constant, Value = args[i].Value }, p);
                }
                if (takes) fits.Add(Placed(m, ps, tried, false, ref named));
            }
            if (fits.Count == 0) return null;
            foreach (Fit a in fits)
                if (fits.TrueForAll(b => b == a || Better(a, b, args) > 0)) return (MethodInfo)a.Method;
            throw No(args.Length == 1 ? "Operator '" + Sign(name) + "' is ambiguous on an operand of type '" + Name(l) + "'"
                : "Operator '" + Sign(name) + "' is ambiguous on operands of type '" + Name(l) + "' and '" + Name(r) + "'");
        }

        static string Sign(string name)
        {
            foreach (ExpressionType op in Enum.GetValues(typeof(ExpressionType))) if (Named(op) is var (n, sign) && n == name) return sign;
            return name;
        }

        static Func<object, object> ToParameter(in Arg a, Type p)
        {
            Type bare = a.Bare;
            return bare == null ? null : Converted(new Arg { Type = bare, Constant = a.Constant, Value = a.Value }, p, false, false);
        }

        internal static Func<object[], object> Binary(ExpressionType given, Arg x, Arg y, bool ck, bool logical)
        {
            ExpressionType op = Plain(given);
            ck |= given is ExpressionType.AddChecked or ExpressionType.SubtractChecked or ExpressionType.MultiplyChecked or ExpressionType.AddAssignChecked or ExpressionType.SubtractAssignChecked or ExpressionType.MultiplyAssignChecked;
            Type l = x.Bare, r = y.Bare;
            bool lifts = x.CanBeNull || y.CanBeNull;
            RuntimeBinderException wrong() => No("Operator '" + (logical ? op == ExpressionType.And ? "&&" : "||" : Named(op).Sign) + "' cannot be applied to operands of type '" + Name(x.Type) + "' and '" + Name(y.Type) + "'");

            if (Operator(Named(op).Name, l, r, new[] { x, y }) is MethodInfo user)
            {
                ParameterInfo[] ps = user.GetParameters();
                Func<object, object> cx = ToParameter(x, ps[0].ParameterType), cy = ToParameter(y, ps[1].ParameterType);
                bool values = ps[0].ParameterType.IsValueType || ps[1].ParameterType.IsValueType;
                Func<object, object[], object> call = Call(user);
                return Lifted(op, lifts && values, (a, b) => call(null, new[] { cx == null ? a : cx(a), cy == null ? b : cy(b) }));
            }

            if (op == ExpressionType.Add && (l == typeof(string) || r == typeof(string))) return a => string.Concat(a[0], a[1]);

            // Null on both sides, or with something that is no number.
            if (l == null && r == null)
            {
                if (op == ExpressionType.Equal) return _ => true;
                if (op == ExpressionType.NotEqual) return _ => false;
                throw wrong();
            }
            Type one = l ?? r, other = r ?? l;
            if (op is ExpressionType.Equal or ExpressionType.NotEqual)
            {
                bool same = op == ExpressionType.Equal;
                if (one == typeof(string) && other == typeof(string)) return a => string.Equals((string)a[0], (string)a[1]) == same;
                if (typeof(Delegate).IsAssignableFrom(one) && typeof(Delegate).IsAssignableFrom(other) && (Standard(one, other) || Standard(other, one))) return a => Equals(a[0], a[1]) == same;
                if (l == null || r == null) return a => (a[0] == a[1]) == same;
                if (!one.IsValueType && !other.IsValueType)
                {
                    if (Standard(one, other) || Standard(other, one) || one.IsInterface && !other.IsSealed || other.IsInterface && !one.IsSealed) return a => ReferenceEquals(a[0], a[1]) == same;
                    throw wrong();
                }
            }
            if (typeof(Delegate).IsAssignableFrom(one) && typeof(Delegate).IsAssignableFrom(other) && one == other)
            {
                if (op == ExpressionType.Add) return a => Delegate.Combine((Delegate)a[0], (Delegate)a[1]);
                if (op == ExpressionType.Subtract) return a => Delegate.Remove((Delegate)a[0], (Delegate)a[1]);
            }

            if (one.IsEnum || other.IsEnum) return Enums(op, x, y, one, other, lifts, ck) ?? throw wrong();

            if (one == typeof(bool) && other == typeof(bool))
            {
                switch (op)
                {
                    case ExpressionType.And: return a => Ops.And((bool?)a[0], (bool?)a[1]);
                    case ExpressionType.Or: return a => Ops.Or((bool?)a[0], (bool?)a[1]);
                    case ExpressionType.ExclusiveOr: return Lifted(op, lifts, (a, b) => (bool)a != (bool)b);
                    case ExpressionType.Equal: return Lifted(op, lifts, (a, b) => (bool)a == (bool)b);
                    case ExpressionType.NotEqual: return Lifted(op, lifts, (a, b) => (bool)a != (bool)b);
                    default: throw wrong();
                }
            }

            if (op is ExpressionType.LeftShift or ExpressionType.RightShift)
            {
                TypeCode of = Shifted(x);
                if (of == TypeCode.Empty || !Implicit(new Arg { Type = r ?? typeof(int), Constant = y.Constant, Value = y.Value }, typeof(int))) throw wrong();
                bool left = op == ExpressionType.LeftShift;
                return Lifted(op, lifts, (a, b) => Numbers.Shift(Numbers.Change(a, of, false), (int)Numbers.Change(b, TypeCode.Int32, false), left));
            }

            TypeCode code = Numbers.Promoted(x, y);
            Func<object, object> ax = null, ay = null;
            if (code == TypeCode.Empty)
            {
                // Types of a program that convert to a number.
                if (Numbers.IsNumber(one) && Numbers.IsNumber(other)) throw wrong();
                foreach (Type t in Numbers.Kinds)
                {
                    if (l != null && !Implicit(x, t) || r != null && !Implicit(y, t)) continue;
                    code = Type.GetTypeCode(t);
                    ax = ToParameter(x, t);
                    ay = ToParameter(y, t);
                    break;
                }
                if (code == TypeCode.Empty) throw wrong();
            }
            if (!lifts && Numbers.Direct(op, l, r, ck) is Func<object[], object> direct) return direct;
            Func<object, object, object> f = Numbers.Operator(op, code, l ?? r, r ?? l, ck) ?? throw wrong();
            if (ax == null && ay == null) return Lifted(op, lifts, f);
            return Lifted(op, lifts, (a, b) => f(ax == null ? a : ax(a), ay == null ? b : ay(b)));
        }

        /// <summary>int, uint, long or ulong: what a shift is of.</summary>
        static TypeCode Shifted(in Arg x)
        {
            Type t = x.Bare ?? typeof(int);
            foreach (Type k in new[] { typeof(int), typeof(uint), typeof(long), typeof(ulong) }) if (Standard(t, k) && !t.IsEnum) return Type.GetTypeCode(k);
            return TypeCode.Empty;
        }

        static Func<object[], object> Enums(ExpressionType op, in Arg x, in Arg y, Type l, Type r, bool lifts, bool ck)
        {
            Type e = l.IsEnum ? l : r;
            TypeCode under = Type.GetTypeCode(Enum.GetUnderlyingType(e));
            TypeCode work = under is TypeCode.Int64 or TypeCode.UInt64 or TypeCode.UInt32 ? under : TypeCode.Int32;
            Type num = work switch { TypeCode.Int64 => typeof(long), TypeCode.UInt64 => typeof(ulong), TypeCode.UInt32 => typeof(uint), _ => typeof(int) };
            Func<object, object, object> f = Numbers.Operator(op, work, num, num, ck);
            if (f == null) return null;
            Func<object, object, object> plain = (a, b) => f(Numbers.Change(a, work, false), Numbers.Change(b, work, false));
            Func<object, object, object> made = (a, b) => Enum.ToObject(e, Numbers.Change(plain(a, b), under, ck));
            if (l == r)
            {
                if (Compares(op)) return Lifted(op, lifts, plain);
                if (op is ExpressionType.And or ExpressionType.Or or ExpressionType.ExclusiveOr) return Lifted(op, lifts, made);
                if (op == ExpressionType.Subtract) return Lifted(op, lifts, (a, b) => Numbers.Change(plain(a, b), under, ck));
                return null;
            }
            Arg number = l.IsEnum ? y : x;
            // 0, written out, is of any enum.
            if (number.Constant && number.Value != null && Numbers.IsInteger(number.Type) && Numbers.IsZero(number.Value) && (Compares(op) || op is ExpressionType.And or ExpressionType.Or or ExpressionType.ExclusiveOr))
                return Lifted(op, lifts, Compares(op) ? plain : made);
            if (op != ExpressionType.Add && !(op == ExpressionType.Subtract && l.IsEnum)) return null;
            if (!Implicit(new Arg { Type = number.Bare, Constant = number.Constant, Value = number.Value }, Enum.GetUnderlyingType(e))) return null;
            return Lifted(op, lifts, made);
        }

        internal static Func<object[], object> Unary(ExpressionType given, Arg x, bool ck)
        {
            ExpressionType op = Plain(given);
            Type t = x.Bare;
            if (op is ExpressionType.IsTrue or ExpressionType.IsFalse)
            {
                bool wants = op == ExpressionType.IsTrue;
                if (x.Type == typeof(bool)) { if (wants) return a => a[0]; return a => !(bool)a[0]; }
                if (t != null && Operator(Named(op).Name, t, t, new[] { x }) is MethodInfo says) { Func<object, object[], object> made = Call(says); return a => made(null, new[] { a[0] }); }
                Func<object, object> change = Converted(x, typeof(bool), false, false);
                return a => (bool)(change == null ? a[0] : change(a[0])) == wants;
            }
            RuntimeBinderException wrong() => No("Operator '" + Named(op).Sign + "' cannot be applied to operand of type '" + Name(x.Type) + "'");
            if (t == null) throw op is ExpressionType.Increment or ExpressionType.Decrement ? No("The operand of an increment or decrement operator must be a variable, property or indexer") : wrong();
            if (Operator(Named(op).Name, t, t, new[] { x }) is MethodInfo user)
            {
                Func<object, object> into = ToParameter(x, user.GetParameters()[0].ParameterType);
                Func<object, object[], object> call = Call(user);
                return a => a[0] == null && t.IsValueType ? null : call(null, new[] { into == null ? a[0] : into(a[0]) });
            }
            Func<object, object> f = null;
            if (op == ExpressionType.Not) f = t == typeof(bool) ? v => !(bool)v : null;
            else if (t.IsEnum)
            {
                TypeCode under = Type.GetTypeCode(Enum.GetUnderlyingType(t));
                if (op is ExpressionType.OnesComplement or ExpressionType.Increment or ExpressionType.Decrement)
                    f = v => Enum.ToObject(t, Numbers.Change(op == ExpressionType.OnesComplement ? ~Numbers.Long(v) : Numbers.Long(v) + (op == ExpressionType.Increment ? 1 : -1), under, false));
            }
            else if (Numbers.IsNumber(t)) f = Numbers.Unary(op, t, ck);
            else
                foreach (Type k in Numbers.Kinds)
                    if (op is ExpressionType.Negate or ExpressionType.UnaryPlus or ExpressionType.OnesComplement && Implicit(x, k))
                    {
                        if (Numbers.Unary(op, k, ck) is not { } g) continue;
                        Func<object, object> into = ToParameter(x, k);
                        f = v => g(into == null ? v : into(v));
                        break;
                    }
            if (f == null) throw wrong();
            return a => a[0] == null ? null : f(a[0]);
        }
    }
}
