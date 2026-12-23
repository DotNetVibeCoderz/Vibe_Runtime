// Microsoft.CSharp.RuntimeBinder: what the compiler asks for at every
// operation on a `dynamic`. A binder keeps what the compiler knew; the rules
// themselves are in CSharpRules.cs.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace Microsoft.CSharp.RuntimeBinder
{
    [Flags]
    public enum CSharpBinderFlags
    {
        None = 0, CheckedContext = 1, InvokeSimpleName = 2, InvokeSpecialName = 4, BinaryOperationLogical = 8, ConvertExplicit = 16,
        ConvertArrayIndex = 32, ResultIndexed = 64, ValueFromCompoundAssignment = 128, ResultDiscarded = 256,
    }

    [Flags]
    public enum CSharpArgumentInfoFlags { None = 0, UseCompileTimeType = 1, Constant = 2, NamedArgument = 4, IsRef = 8, IsOut = 16, IsStaticType = 32 }

    public sealed class CSharpArgumentInfo
    {
        internal readonly CSharpArgumentInfoFlags Flags;
        internal readonly string Name;
        CSharpArgumentInfo(CSharpArgumentInfoFlags flags, string name) { Flags = flags; Name = name; }
        public static CSharpArgumentInfo Create(CSharpArgumentInfoFlags flags, string name) => new CSharpArgumentInfo(flags, name);
    }

    [Serializable]
    public class RuntimeBinderException : Exception
    {
        public RuntimeBinderException() { }
        public RuntimeBinderException(string message) : base(message) { }
        public RuntimeBinderException(string message, Exception innerException) : base(message, innerException) { }
        protected RuntimeBinderException(SerializationInfo info, StreamingContext context) { }
    }

    [Serializable]
    public class RuntimeBinderInternalCompilerException : Exception
    {
        public RuntimeBinderInternalCompilerException() : base("An unexpected exception occurred while binding a dynamic operation") { }
        public RuntimeBinderInternalCompilerException(string message) : base(message) { }
        public RuntimeBinderInternalCompilerException(string message, Exception innerException) : base(message, innerException) { }
        protected RuntimeBinderInternalCompilerException(SerializationInfo info, StreamingContext context) { }
    }

    public static class Binder
    {
        static CSharpArgumentInfo[] List(IEnumerable<CSharpArgumentInfo> info) => info == null ? Array.Empty<CSharpArgumentInfo>() : new List<CSharpArgumentInfo>(info).ToArray();

        public static CallSiteBinder BinaryOperation(CSharpBinderFlags flags, ExpressionType operation, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new BinaryOperationSite(operation, flags, context, List(argumentInfo));
        public static CallSiteBinder Convert(CSharpBinderFlags flags, Type type, Type context) => new ConvertSite(type, flags, context);
        public static CallSiteBinder GetIndex(CSharpBinderFlags flags, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new GetIndexSite(flags, context, List(argumentInfo));
        public static CallSiteBinder GetMember(CSharpBinderFlags flags, string name, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new GetMemberSite(name, flags, context, List(argumentInfo));
        public static CallSiteBinder Invoke(CSharpBinderFlags flags, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new InvokeSite(flags, context, List(argumentInfo));
        public static CallSiteBinder InvokeConstructor(CSharpBinderFlags flags, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new ConstructorSite(flags, context, List(argumentInfo));
        public static CallSiteBinder InvokeMember(CSharpBinderFlags flags, string name, IEnumerable<Type> typeArguments, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) =>
            new InvokeMemberSite(name, typeArguments == null ? null : new List<Type>(typeArguments).ToArray(), flags, context, List(argumentInfo));
        public static CallSiteBinder IsEvent(CSharpBinderFlags flags, string name, Type context) => new IsEventSite(name, flags, context);
        public static CallSiteBinder SetIndex(CSharpBinderFlags flags, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new SetIndexSite(flags, context, List(argumentInfo));
        public static CallSiteBinder SetMember(CSharpBinderFlags flags, string name, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new SetMemberSite(name, flags, context, List(argumentInfo));
        public static CallSiteBinder UnaryOperation(CSharpBinderFlags flags, ExpressionType operation, Type context, IEnumerable<CSharpArgumentInfo> argumentInfo) => new UnaryOperationSite(operation, flags, context, List(argumentInfo));
    }

    /// <summary>What was decided for arguments of some types.</summary>
    sealed class Known
    {
        /// <summary>Stands for an argument whose type is the site's, whatever comes.</summary>
        static readonly Type s_any = typeof(Known);

        readonly Type[] _types;
        internal readonly Func<object[], object> Do;
        internal readonly string Error;

        internal Known(ICSharp binder, object[] args, Type[] types)
        {
            _types = new Type[args.Length];
            Arg[] seen = binder.Site.Args(args, types);
            for (int i = 0; i < args.Length; i++) _types[i] = binder.Site.Fixed(i) ? s_any : args[i]?.GetType();
            try { Do = binder.Decide(seen); }
            catch (RuntimeBinderException e) { Error = e.Message; }
        }

        internal bool Fits(object[] args) => Same(_types, args, s_any);

        /// <summary>Whether each argument has its type, or is null where that is; <paramref name="any"/> goes for all.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)]
        static extern bool Same(Type[] types, object[] args, Type any);
    }

    /// <summary>What the compiler put down about a call, and what was decided for it since.</summary>
    sealed class Site
    {
        internal readonly CSharpBinderFlags Flags;
        internal readonly Type Context;
        internal readonly CSharpArgumentInfo[] Info;

        internal Site(CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) { Flags = flags; Context = context; Info = info; }

        internal bool Has(CSharpBinderFlags flag) => (Flags & flag) != 0;
        internal bool Checked => Has(CSharpBinderFlags.CheckedContext);
        CSharpArgumentInfoFlags At(int i) => i < Info.Length ? Info[i].Flags : 0;

        /// <summary>Whether the type of an argument is the one it was compiled with.</summary>
        internal bool Fixed(int i) => (At(i) & (CSharpArgumentInfoFlags.UseCompileTimeType | CSharpArgumentInfoFlags.IsStaticType)) != 0;

        internal Arg[] Args(object[] values, Type[] types)
        {
            var made = new Arg[values.Length];
            for (int i = 0; i < made.Length; i++)
            {
                CSharpArgumentInfoFlags f = At(i);
                bool constant = (f & CSharpArgumentInfoFlags.Constant) != 0;
                made[i] = new Arg
                {
                    Value = values[i], Constant = constant, Static = (f & CSharpArgumentInfoFlags.IsStaticType) != 0,
                    ByRef = (f & CSharpArgumentInfoFlags.IsRef) != 0, Out = (f & CSharpArgumentInfoFlags.IsOut) != 0,
                    Name = (f & CSharpArgumentInfoFlags.NamedArgument) != 0 ? Info[i].Name : null,
                    Type = (f & CSharpArgumentInfoFlags.UseCompileTimeType) != 0 && !(constant && values[i] == null) ? types[i] : values[i]?.GetType(),
                };
            }
            return made;
        }

        internal CallInfo Call(int without)
        {
            var names = new List<string>();
            foreach (CSharpArgumentInfo a in Info) if ((a.Flags & CSharpArgumentInfoFlags.NamedArgument) != 0) names.Add(a.Name);
            return new CallInfo(Math.Max(Info.Length - without, names.Count), names);
        }

        internal static Known Find(ICSharp binder, CallSite site, object[] args)
        {
            object[] rules = site.Rules;
            foreach (object rule in rules) if (rule is Known known && known.Fits(args)) return known;
            var made = new Known(binder, args, site.Types);
            site.Learn(made);
            return made;
        }

        internal static object Run(ICSharp binder, CallSite site, object[] args)
        {
            Known known = Find(binder, site, args);
            return known.Do != null ? known.Do(args) : throw new RuntimeBinderException(known.Error);
        }

        /// <summary>The operation as an expression, for a meta-object that leaves it to the language.</summary>
        internal static DynamicMetaObject Meta(ICSharp binder, DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject suggestion)
        {
            int count = 1 + (args?.Length ?? 0);
            var (values, types, given) = (new object[count], new Type[count], new Expression[count]);
            BindingRestrictions when = target.Restrictions;
            for (int i = 0; i < count; i++)
            {
                DynamicMetaObject o = i == 0 ? target : args[i - 1];
                (values[i], types[i], given[i]) = (o.Value, o.Expression.Type, Expression.Convert(o.Expression, typeof(object)));
                if (i > 0) when = when.Merge(o.Restrictions);
                if (!binder.Site.Fixed(i)) when = when.Merge(BindingRestrictions.ForType(o));
            }
            var known = new Known(binder, values, types);
            Type returns = ((DynamicMetaObjectBinder)binder).ReturnType;
            if (known.Do == null)
                return suggestion ?? new DynamicMetaObject(Expression.Throw(Expression.New(typeof(RuntimeBinderException).GetConstructor(new[] { typeof(string) }), Expression.Constant(known.Error)), returns), when);
            Expression done = Expression.Invoke(Expression.Constant(known.Do), Expression.NewArrayInit(typeof(object), given));
            return new DynamicMetaObject(returns == typeof(object) ? done : Expression.Convert(done, returns), when);
        }
    }

    sealed class GetMemberSite : GetMemberBinder, ICSharp, IInvokeOnGetBinder
    {
        internal GetMemberSite(string name, CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : base(name, false) => Site = new Site(flags, context, info);
        public Site Site { get; }
        bool IInvokeOnGetBinder.InvokeOnGet => !Site.Has(CSharpBinderFlags.ResultIndexed);
        public Func<object[], object> Decide(Arg[] a) => Rules.GetMember(Name, a[0], Site.Context);
        public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, null, errorSuggestion);
    }

    sealed class SetMemberSite : SetMemberBinder, ICSharp
    {
        internal SetMemberSite(string name, CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : base(name, false) => Site = new Site(flags, context, info);
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.SetMember(Name, a[0], a[1], Site.Context, Site.Has(CSharpBinderFlags.ValueFromCompoundAssignment), Site.Checked);
        public override DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, new[] { value }, errorSuggestion);
    }

    sealed class InvokeMemberSite : InvokeMemberBinder, ICSharp
    {
        readonly Type[] _types;
        CallSite _callee;

        internal InvokeMemberSite(string name, Type[] types, CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : this(name, types, new Site(flags, context, info)) { }
        InvokeMemberSite(string name, Type[] types, Site site) : base(name, false, site.Call(1)) { _types = types; Site = site; }
        public Site Site { get; }

        public Func<object[], object> Decide(Arg[] a) =>
            Rules.InvokeMember(Name, _types, a, Site.Context, Site.Has(CSharpBinderFlags.InvokeSimpleName), Site.Has(CSharpBinderFlags.ResultDiscarded), Invoked);

        internal override object Invoked(object member, object[] args)
        {
            if (_callee == null)
            {
                var types = (Type[])Compiled.Clone();
                types[0] = typeof(object);
                var info = (CSharpArgumentInfo[])Site.Info.Clone();
                if (info.Length > 0) info[0] = CSharpArgumentInfo.Create(0, null);
                _callee = new CallSite(new InvokeSite(Site.Flags, Site.Context, info), types);
            }
            var given = (object[])args.Clone();
            given[0] = member;
            object result = _callee.Binder.Evaluate(_callee, given);
            Array.Copy(given, 1, args, 1, args.Length - 1);
            return result;
        }

        public override DynamicMetaObject FallbackInvokeMember(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, args, errorSuggestion);
        public override DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion) =>
            new InvokeSite(Site.Flags, Site.Context, Site.Info).FallbackInvoke(target, args, errorSuggestion);
    }

    sealed class InvokeSite : InvokeBinder, ICSharp
    {
        internal InvokeSite(CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : this(new Site(flags, context, info)) { }
        InvokeSite(Site site) : base(site.Call(1)) => Site = site;
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.Invoke(a, Site.Has(CSharpBinderFlags.ResultDiscarded));
        public override DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, args, errorSuggestion);
    }

    sealed class GetIndexSite : GetIndexBinder, ICSharp
    {
        internal GetIndexSite(CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : this(new Site(flags, context, info)) { }
        GetIndexSite(Site site) : base(site.Call(1)) => Site = site;
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.GetIndex(a, Site.Context);
        public override DynamicMetaObject FallbackGetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, indexes, errorSuggestion);
    }

    sealed class SetIndexSite : SetIndexBinder, ICSharp
    {
        internal SetIndexSite(CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : this(new Site(flags, context, info)) { }
        SetIndexSite(Site site) : base(site.Call(2)) => Site = site;
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.SetIndex(a, Site.Context, Site.Has(CSharpBinderFlags.ValueFromCompoundAssignment), Site.Checked);
        public override DynamicMetaObject FallbackSetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject value, DynamicMetaObject errorSuggestion) =>
            Site.Meta(this, target, new List<DynamicMetaObject>(indexes) { value }.ToArray(), errorSuggestion);
    }

    sealed class BinaryOperationSite : BinaryOperationBinder, ICSharp
    {
        internal BinaryOperationSite(ExpressionType operation, CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : base(operation) => Site = new Site(flags, context, info);
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.Binary(Operation, a[0], a[1], Site.Checked, Site.Has(CSharpBinderFlags.BinaryOperationLogical));
        public override DynamicMetaObject FallbackBinaryOperation(DynamicMetaObject target, DynamicMetaObject arg, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, new[] { arg }, errorSuggestion);
    }

    sealed class UnaryOperationSite : UnaryOperationBinder, ICSharp
    {
        internal UnaryOperationSite(ExpressionType operation, CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) : base(operation) => Site = new Site(flags, context, info);
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.Unary(Operation, a[0], Site.Checked);
        public override DynamicMetaObject FallbackUnaryOperation(DynamicMetaObject target, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, null, errorSuggestion);
    }

    sealed class ConvertSite : ConvertBinder, ICSharp
    {
        internal ConvertSite(Type type, CSharpBinderFlags flags, Type context) : base(type, (flags & CSharpBinderFlags.ConvertExplicit) != 0) => Site = new Site(flags, context, Array.Empty<CSharpArgumentInfo>());
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.Convert(a[0], Type, Explicit, Site.Has(CSharpBinderFlags.ConvertArrayIndex), Site.Checked);
        public override DynamicMetaObject FallbackConvert(DynamicMetaObject target, DynamicMetaObject errorSuggestion) => Site.Meta(this, target, null, errorSuggestion);
    }

    /// <summary>`new T(...)` with a dynamic argument, which no object has a say in.</summary>
    sealed class ConstructorSite : DynamicMetaObjectBinder, ICSharp
    {
        internal ConstructorSite(CSharpBinderFlags flags, Type context, CSharpArgumentInfo[] info) => Site = new Site(flags, context, info);
        public Site Site { get; }
        public Func<object[], object> Decide(Arg[] a) => Rules.InvokeConstructor(a, Site.Context);
        public override DynamicMetaObject Bind(DynamicMetaObject target, DynamicMetaObject[] args) => Site.Meta(this, target, args, null);
        internal override object Evaluate(CallSite site, object[] args) => Site.Run(this, site, args);
    }

    sealed class IsEventSite : DynamicMetaObjectBinder, ICSharp
    {
        readonly string _name;
        internal IsEventSite(string name, CSharpBinderFlags flags, Type context) { _name = name; Site = new Site(flags, context, Array.Empty<CSharpArgumentInfo>()); }
        public Site Site { get; }
        public override Type ReturnType => typeof(bool);
        public Func<object[], object> Decide(Arg[] a) { object is_ = Rules.IsEvent(_name, a[0], Site.Context); return _ => is_; }
        public override DynamicMetaObject Bind(DynamicMetaObject target, DynamicMetaObject[] args) => Site.Meta(this, target, args, null);
        internal override object Evaluate(CallSite site, object[] args) => Site.Run(this, site, args);
    }
}
