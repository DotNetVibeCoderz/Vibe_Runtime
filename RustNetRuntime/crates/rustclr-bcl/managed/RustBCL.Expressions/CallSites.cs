// Call sites: what `dynamic` compiles to. A site holds a delegate of the shape
// of its call; ours puts the arguments in an array, and asks the binder.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Dynamic;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace System.Runtime.CompilerServices
{
    public class CallSite
    {
        internal CallSite(CallSiteBinder binder, Type[] types) { Binder = binder; Types = types; }

        public CallSiteBinder Binder { get; }
        /// <summary>The types the delegate declares its arguments with, the site itself left out.</summary>
        internal readonly Type[] Types;
        /// <summary>What was decided for arguments of the types met so far.</summary>
        internal object[] Rules = Array.Empty<object>();

        /// <summary>Adds a rule, the newest in front; other threads may be reading the old ones.</summary>
        internal void Learn(object rule)
        {
            object[] was = Rules;
            var now = new object[Math.Min(was.Length + 1, 16)];
            now[0] = rule;
            Array.Copy(was, 0, now, 1, now.Length - 1);
            Rules = now;
        }

        public static CallSite Create(Type delegateType, CallSiteBinder binder)
        {
            if (delegateType == null) throw new ArgumentNullException(nameof(delegateType));
            if (binder == null) throw new ArgumentNullException(nameof(binder));
            if (!delegateType.IsSubclassOf(typeof(MulticastDelegate))) throw new ArgumentException("Type must be derived from System.Delegate");
            return (CallSite)typeof(CallSite<>).MakeGenericType(delegateType).GetMethod("Create").Invoke(null, new object[] { binder });
        }

        /// <summary>Called by every <see cref="Stub"/>.</summary>
        public static object Run(CallSite site, object[] arguments) => site.Binder.Evaluate(site, arguments);
    }

    public class CallSite<T> : CallSite where T : class
    {
        static readonly Stub s_stub = new Stub(typeof(T));

        /// <summary>The call.</summary>
        public T Target;

        CallSite(CallSiteBinder binder) : base(binder, s_stub.Types) => Target = (T)(object)s_stub.Call;

        public T Update => (T)(object)s_stub.Call;

        public static CallSite<T> Create(CallSiteBinder binder)
        {
            if (!typeof(T).IsSubclassOf(typeof(MulticastDelegate))) throw new ArgumentException("Type must be derived from System.Delegate");
            return new CallSite<T>(binder);
        }
    }

    /// <summary>A delegate of any shape that calls <see cref="CallSite.Run"/>.</summary>
    sealed class Stub
    {
        internal readonly Type[] Types;
        internal readonly Delegate Call;

        internal Stub(Type shape)
        {
            MethodInfo invoke = shape.GetMethod("Invoke");
            ParameterInfo[] ps = invoke.GetParameters();
            var all = new Type[ps.Length];
            for (int i = 0; i < ps.Length; i++) all[i] = ps[i].ParameterType;
            Types = new Type[Math.Max(0, ps.Length - 1)];
            for (int i = 0; i < Types.Length; i++) Types[i] = all[i + 1].IsByRef ? all[i + 1].GetElementType() : all[i + 1];

            var made = new DynamicMethod("CallSite.Target", invoke.ReturnType, all, typeof(CallSite), true);
            ILGenerator il = made.GetILGenerator();
            LocalBuilder arguments = il.DeclareLocal(typeof(object[]));
            il.Emit(OpCodes.Ldc_I4, Types.Length);
            il.Emit(OpCodes.Newarr, typeof(object));
            il.Emit(OpCodes.Stloc, arguments);
            for (int i = 0; i < Types.Length; i++)
            {
                il.Emit(OpCodes.Ldloc, arguments);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg, (short)(i + 1));
                if (all[i + 1].IsByRef) il.Emit(OpCodes.Ldobj, Types[i]);
                if (Types[i].IsValueType) il.Emit(OpCodes.Box, Types[i]);
                il.Emit(OpCodes.Stelem_Ref);
            }
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, arguments);
            il.Emit(OpCodes.Call, typeof(CallSite).GetMethod("Run"));
            for (int i = 0; i < Types.Length; i++)
            {
                if (!all[i + 1].IsByRef) continue;
                il.Emit(OpCodes.Ldarg, (short)(i + 1));
                il.Emit(OpCodes.Ldloc, arguments);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Unbox_Any, Types[i]);
                il.Emit(OpCodes.Stobj, Types[i]);
            }
            if (invoke.ReturnType == typeof(void)) il.Emit(OpCodes.Pop);
            else if (invoke.ReturnType != typeof(object)) il.Emit(OpCodes.Unbox_Any, invoke.ReturnType);
            il.Emit(OpCodes.Ret);
            Call = made.CreateDelegate(shape);
        }
    }

    public abstract class CallSiteBinder
    {
        static readonly LabelTarget s_update = Expression.Label("CallSiteBinder.UpdateLabel");

        protected CallSiteBinder() { }

        public static LabelTarget UpdateLabel => s_update;

        public abstract Expression Bind(object[] args, ReadOnlyCollection<ParameterExpression> parameters, LabelTarget returnLabel);

        public virtual T BindDelegate<T>(CallSite<T> site, object[] args) where T : class => null;

        protected void CacheTarget<T>(T target) where T : class { }

        /// <summary>A rule another library wrote as an expression: it returns, or goes to <see cref="UpdateLabel"/>.</summary>
        internal virtual object Evaluate(CallSite site, object[] args)
        {
            foreach (object known in site.Rules)
            {
                object got = ((Func<object[], object>)known)(args);
                if (got != Rule.Refused) return got;
            }
            for (int tries = 0; tries < 2; tries++)
            {
                var ps = Rule.Parameters(site);
                LabelTarget done = Expression.Label(typeof(object));
                Expression bound = Bind(args, new ReadOnlyCollection<ParameterExpression>(ps), done);
                var rule = Rule.Compile(ps, Expression.Block(typeof(object), bound, Expression.Label(UpdateLabel), Expression.Label(done, Expression.Constant(Rule.Refused))));
                site.Learn(rule);
                object got = rule(args);
                if (got != Rule.Refused) return got;
            }
            throw new InvalidOperationException("CallSiteBinder.Bind must return non-null meta-object");
        }
    }

    /// <summary>Expressions over the arguments of a site, as delegates over the array they are in.</summary>
    static class Rule
    {
        internal static readonly object Refused = new object();

        internal static ParameterExpression[] Parameters(CallSite site)
        {
            var made = new ParameterExpression[site.Types.Length];
            for (int i = 0; i < made.Length; i++) made[i] = Expression.Parameter(site.Types[i], "$arg" + i);
            return made;
        }

        internal static Func<object[], object> Compile(ParameterExpression[] ps, Expression body)
        {
            ParameterExpression all = Expression.Parameter(typeof(object[]), "arguments");
            var steps = new List<Expression>();
            for (int i = 0; i < ps.Length; i++) steps.Add(Expression.Assign(ps[i], Expression.Convert(Expression.ArrayIndex(all, Expression.Constant(i)), ps[i].Type)));
            steps.Add(body.Type == typeof(void) ? Expression.Block(typeof(object), body, Expression.Constant(null)) : body.Type == typeof(object) ? body : Expression.Convert(body, typeof(object)));
            return Expression.Lambda<Func<object[], object>>(Expression.Block(typeof(object), ps, steps), all).Compile();
        }
    }
}

namespace System.Linq.Expressions
{
    public interface IDynamicExpression : IArgumentProvider
    {
        Type DelegateType { get; }
        Expression Rewrite(Expression[] args);
        object CreateCallSite();
    }

    /// <summary>An operation a binder decides on when it runs.</summary>
    public class DynamicExpression : Expression, IDynamicExpression
    {
        internal DynamicExpression(Type delegateType, Type type, CallSiteBinder binder, ReadOnlyCollection<Expression> arguments) : base(ExpressionType.Dynamic, type)
        {
            DelegateType = delegateType;
            Binder = binder;
            Arguments = arguments;
        }
        public CallSiteBinder Binder { get; }
        public Type DelegateType { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        public override bool CanReduce => true;
        public override Expression Reduce()
        {
            var site = CallSite.Create(DelegateType, Binder);
            ConstantExpression held = Constant(site);
            var all = new List<Expression> { held };
            all.AddRange(Arguments);
            return Invoke(Field(held, site.GetType().GetField("Target")), all);
        }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitDynamic(this);
        public DynamicExpression Update(IEnumerable<Expression> arguments) => arguments == Arguments ? this : new DynamicExpression(DelegateType, Type, Binder, Frozen(arguments));
        Expression IDynamicExpression.Rewrite(Expression[] args) => Update(args);
        object IDynamicExpression.CreateCallSite() => CallSite.Create(DelegateType, Binder);

        public static new DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, params Expression[] arguments) => Expression.Dynamic(binder, returnType, arguments);
        public static new DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, IEnumerable<Expression> arguments) => Expression.Dynamic(binder, returnType, arguments);
        public static new DynamicExpression MakeDynamic(Type delegateType, CallSiteBinder binder, params Expression[] arguments) => Expression.MakeDynamic(delegateType, binder, arguments);
        public static new DynamicExpression MakeDynamic(Type delegateType, CallSiteBinder binder, IEnumerable<Expression> arguments) => Expression.MakeDynamic(delegateType, binder, arguments);
    }

    public class DynamicExpressionVisitor : ExpressionVisitor
    {
        protected internal override Expression VisitDynamic(DynamicExpression node) => node.Update(Visit(node.Arguments));
    }

    public abstract partial class Expression
    {
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, Expression arg0) => Dynamic(binder, returnType, new[] { arg0 });
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, Expression arg0, Expression arg1) => Dynamic(binder, returnType, new[] { arg0, arg1 });
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, Expression arg0, Expression arg1, Expression arg2) => Dynamic(binder, returnType, new[] { arg0, arg1, arg2 });
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, Expression arg0, Expression arg1, Expression arg2, Expression arg3) => Dynamic(binder, returnType, new[] { arg0, arg1, arg2, arg3 });
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, params Expression[] arguments) => Dynamic(binder, returnType, (IEnumerable<Expression>)arguments);
        public static DynamicExpression Dynamic(CallSiteBinder binder, Type returnType, IEnumerable<Expression> arguments)
        {
            Need(binder, nameof(binder));
            Need(returnType, nameof(returnType));
            ReadOnlyCollection<Expression> all = Frozen(arguments);
            var types = new Type[all.Count + 2];
            types[0] = typeof(CallSite);
            for (int i = 0; i < all.Count; i++) types[i + 1] = all[i].Type;
            types[types.Length - 1] = returnType;
            return new DynamicExpression(GetDelegateType(types), returnType, binder, all);
        }
        public static DynamicExpression MakeDynamic(Type delegateType, CallSiteBinder binder, params Expression[] arguments) => MakeDynamic(delegateType, binder, (IEnumerable<Expression>)arguments);
        public static DynamicExpression MakeDynamic(Type delegateType, CallSiteBinder binder, IEnumerable<Expression> arguments) =>
            new DynamicExpression(Need(delegateType, nameof(delegateType)), delegateType.GetMethod("Invoke").ReturnType, Need(binder, nameof(binder)), Frozen(arguments));
    }
}

namespace System.Dynamic
{
    public sealed class CallInfo
    {
        public CallInfo(int argCount, params string[] argNames) : this(argCount, (IEnumerable<string>)argNames) { }
        public CallInfo(int argCount, IEnumerable<string> argNames)
        {
            if (argNames == null) throw new ArgumentNullException(nameof(argNames));
            ArgumentCount = argCount;
            ArgumentNames = new ReadOnlyCollection<string>(new List<string>(argNames));
            if (argCount < ArgumentNames.Count) throw new ArgumentException("Argument count must be greater than number of named arguments.");
        }
        public int ArgumentCount { get; }
        public ReadOnlyCollection<string> ArgumentNames { get; }
        public override int GetHashCode()
        {
            int hash = ArgumentCount;
            foreach (string s in ArgumentNames) hash = hash * 31 + s.GetHashCode();
            return hash;
        }
        public override bool Equals(object obj)
        {
            if (obj is not CallInfo other || other.ArgumentCount != ArgumentCount || other.ArgumentNames.Count != ArgumentNames.Count) return false;
            for (int i = 0; i < ArgumentNames.Count; i++) if (ArgumentNames[i] != other.ArgumentNames[i]) return false;
            return true;
        }
    }

    /// <summary>When a rule applies: a condition over its arguments.</summary>
    public abstract class BindingRestrictions
    {
        public static readonly BindingRestrictions Empty = new Test(null);

        BindingRestrictions() { }

        public static BindingRestrictions GetExpressionRestriction(Expression expression) => new Test(expression ?? throw new ArgumentNullException(nameof(expression)));
        public static BindingRestrictions GetTypeRestriction(Expression expression, Type type) => new Test(Expression.TypeEqual(expression, type));
        internal static BindingRestrictions ForType(DynamicMetaObject o) => o.HasValue && o.Value == null ? GetInstanceRestriction(o.Expression, null) : GetTypeRestriction(o.Expression, o.LimitType);
        public static BindingRestrictions GetInstanceRestriction(Expression expression, object instance) =>
            new Test(Expression.ReferenceEqual(expression.Type.IsValueType ? Expression.Convert(expression, typeof(object)) : expression, Expression.Constant(instance)));
        public static BindingRestrictions Combine(IList<DynamicMetaObject> contributingObjects)
        {
            BindingRestrictions all = Empty;
            if (contributingObjects != null) foreach (DynamicMetaObject o in contributingObjects) if (o != null) all = all.Merge(o.Restrictions);
            return all;
        }

        public abstract Expression ToExpression();
        public BindingRestrictions Merge(BindingRestrictions restrictions)
        {
            if (restrictions == null) throw new ArgumentNullException(nameof(restrictions));
            if (this == Empty) return restrictions;
            if (restrictions == Empty || restrictions == this) return this;
            return new Test(Expression.AndAlso(ToExpression(), restrictions.ToExpression()));
        }

        sealed class Test : BindingRestrictions
        {
            readonly Expression _test;
            internal Test(Expression test) => _test = test;
            public override Expression ToExpression() => _test ?? Expression.Constant(true);
        }
    }

    public interface IDynamicMetaObjectProvider
    {
        DynamicMetaObject GetMetaObject(Expression parameter);
    }

    public interface IInvokeOnGetBinder
    {
        bool InvokeOnGet { get; }
    }

    /// <summary>What a value is and does at a call site, as expressions.</summary>
    public class DynamicMetaObject
    {
        public static readonly DynamicMetaObject[] EmptyMetaObjects = new DynamicMetaObject[0];
        static readonly object s_none = new object();
        readonly object _value = s_none;

        public DynamicMetaObject(Expression expression, BindingRestrictions restrictions)
        {
            Expression = expression ?? throw new ArgumentNullException(nameof(expression));
            Restrictions = restrictions ?? throw new ArgumentNullException(nameof(restrictions));
        }
        public DynamicMetaObject(Expression expression, BindingRestrictions restrictions, object value) : this(expression, restrictions) => _value = value;

        public Expression Expression { get; }
        public BindingRestrictions Restrictions { get; }
        public object Value => HasValue ? _value : null;
        public bool HasValue => _value != s_none;
        public Type RuntimeType => !HasValue ? null : Expression.Type.IsValueType ? Expression.Type : Value?.GetType();
        public Type LimitType => RuntimeType ?? Expression.Type;

        public virtual DynamicMetaObject BindConvert(ConvertBinder binder) => binder.FallbackConvert(this);
        public virtual DynamicMetaObject BindGetMember(GetMemberBinder binder) => binder.FallbackGetMember(this);
        public virtual DynamicMetaObject BindSetMember(SetMemberBinder binder, DynamicMetaObject value) => binder.FallbackSetMember(this, value);
        public virtual DynamicMetaObject BindDeleteMember(DeleteMemberBinder binder) => binder.FallbackDeleteMember(this);
        public virtual DynamicMetaObject BindGetIndex(GetIndexBinder binder, DynamicMetaObject[] indexes) => binder.FallbackGetIndex(this, indexes);
        public virtual DynamicMetaObject BindSetIndex(SetIndexBinder binder, DynamicMetaObject[] indexes, DynamicMetaObject value) => binder.FallbackSetIndex(this, indexes, value);
        public virtual DynamicMetaObject BindDeleteIndex(DeleteIndexBinder binder, DynamicMetaObject[] indexes) => binder.FallbackDeleteIndex(this, indexes);
        public virtual DynamicMetaObject BindInvokeMember(InvokeMemberBinder binder, DynamicMetaObject[] args) => binder.FallbackInvokeMember(this, args);
        public virtual DynamicMetaObject BindInvoke(InvokeBinder binder, DynamicMetaObject[] args) => binder.FallbackInvoke(this, args);
        public virtual DynamicMetaObject BindCreateInstance(CreateInstanceBinder binder, DynamicMetaObject[] args) => binder.FallbackCreateInstance(this, args);
        public virtual DynamicMetaObject BindUnaryOperation(UnaryOperationBinder binder) => binder.FallbackUnaryOperation(this);
        public virtual DynamicMetaObject BindBinaryOperation(BinaryOperationBinder binder, DynamicMetaObject arg) => binder.FallbackBinaryOperation(this, arg);
        public virtual IEnumerable<string> GetDynamicMemberNames() => Array.Empty<string>();

        public static DynamicMetaObject Create(object value, Expression expression) =>
            value is IDynamicMetaObjectProvider provider ? provider.GetMetaObject(expression) : new DynamicMetaObject(expression, BindingRestrictions.Empty, value);
    }

    public abstract class DynamicMetaObjectBinder : CallSiteBinder
    {
        protected DynamicMetaObjectBinder() { }

        public virtual Type ReturnType => typeof(object);
        public abstract DynamicMetaObject Bind(DynamicMetaObject target, DynamicMetaObject[] args);
        public DynamicMetaObject Defer(DynamicMetaObject target, params DynamicMetaObject[] args)
        {
            var all = new List<DynamicMetaObject> { target };
            if (args != null) all.AddRange(args);
            return Defer(all.ToArray());
        }
        public DynamicMetaObject Defer(params DynamicMetaObject[] args)
        {
            var es = new Expression[args.Length];
            for (int i = 0; i < es.Length; i++) es[i] = args[i].Expression;
            return new DynamicMetaObject(Expression.Dynamic(this, ReturnType, es), BindingRestrictions.Combine(args));
        }
        public Expression GetUpdateExpression(Type type) => Expression.Goto(UpdateLabel, type);

        public sealed override Expression Bind(object[] args, ReadOnlyCollection<ParameterExpression> parameters, LabelTarget returnLabel)
        {
            DynamicMetaObject bound = Bound(args, parameters);
            Expression body = bound.Expression;
            if (returnLabel.Type != body.Type && returnLabel.Type != typeof(void)) body = Expression.Convert(body, returnLabel.Type);
            Expression result = Expression.Return(returnLabel, body);
            return bound.Restrictions == BindingRestrictions.Empty ? result : Expression.IfThen(bound.Restrictions.ToExpression(), result);
        }

        DynamicMetaObject Bound(object[] args, IList<ParameterExpression> ps)
        {
            var rest = new DynamicMetaObject[args.Length - 1];
            for (int i = 0; i < rest.Length; i++) rest[i] = DynamicMetaObject.Create(args[i + 1], ps[i + 1]);
            return Bind(DynamicMetaObject.Create(args[0], ps[0]), rest) ?? throw new InvalidOperationException("CallSiteBinder.Bind must return non-null meta-object");
        }

        /// <summary>The types the operands have in the program that asks.</summary>
        internal Type[] Compiled;

        /// <summary>
        /// What <see cref="Operate"/> says, where it knows; otherwise the
        /// expression a meta-object gives.
        /// </summary>
        internal override object Evaluate(CallSite site, object[] args)
        {
            Compiled ??= site.Types;
            if (this is ICSharp native)
            {
                switch (args[0])
                {
                    case DynamicObject d when d.Plain:
                        // What the class has itself comes first.
                        var known = Microsoft.CSharp.RuntimeBinder.Site.Find(native, site, args);
                        if (known.Do != null) return known.Do(args);
                        if (Operate(d, args, out object got)) return got;
                        throw new Microsoft.CSharp.RuntimeBinder.RuntimeBinderException(known.Error);
                    case ExpandoObject e:
                        return Operate(e, args, out object held) ? held : Microsoft.CSharp.RuntimeBinder.Site.Run(native, site, args);
                    case IDynamicMetaObjectProvider: break;
                    default: return Microsoft.CSharp.RuntimeBinder.Site.Run(native, site, args);
                }
            }
            return ByExpression(site, args);
        }

        object ByExpression(CallSite site, object[] args)
        {
            foreach (object known in site.Rules)
                if (known is Func<object[], object> rule && rule(args) is var got && got != Rule.Refused) return got;
            ParameterExpression[] ps = Rule.Parameters(site);
            DynamicMetaObject bound = Bound(args, ps);
            Expression body = bound.Expression;
            body = body.Type == typeof(void) ? Expression.Block(typeof(object), body, Expression.Constant(null)) : body.Type == typeof(object) ? body : Expression.Convert(body, typeof(object));
            if (bound.Restrictions != BindingRestrictions.Empty)
                body = Expression.Condition(bound.Restrictions.ToExpression(), body, Expression.Constant(Rule.Refused, typeof(object)), typeof(object));
            Func<object[], object> made = Rule.Compile(ps, body);
            site.Learn(made);
            object result = made(args);
            // A rule that refuses what it was made for still has to answer.
            return result == Rule.Refused ? Rule.Compile(ps, bound.Expression)(args) : result;
        }

        /// <summary>The object's own say in the operation; false where it has none.</summary>
        internal virtual bool Operate(DynamicObject target, object[] args, out object result) { result = null; return false; }
        internal virtual bool Operate(ExpandoObject target, object[] args, out object result) { result = null; return false; }

        internal static object[] Rest(object[] args, int last = 0)
        {
            var rest = new object[args.Length - 1 - last];
            Array.Copy(args, 1, rest, 0, rest.Length);
            return rest;
        }
    }

    /// <summary>A binder with the rules of C#.</summary>
    interface ICSharp
    {
        Microsoft.CSharp.RuntimeBinder.Site Site { get; }
        /// <summary>What to do for these arguments; throws a RuntimeBinderException where nothing can be done.</summary>
        Func<object[], object> Decide(Microsoft.CSharp.RuntimeBinder.Arg[] args);
    }

    public abstract class GetMemberBinder : DynamicMetaObjectBinder
    {
        protected GetMemberBinder(string name, bool ignoreCase) { Name = name; IgnoreCase = ignoreCase; }
        public string Name { get; }
        public bool IgnoreCase { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackGetMember(DynamicMetaObject target) => FallbackGetMember(target, null);
        public abstract DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindGetMember(this);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryGetMember(this, out result);
        internal override bool Operate(ExpandoObject target, object[] args, out object result) => target.TryGet(Name, IgnoreCase, out result);
    }

    public abstract class SetMemberBinder : DynamicMetaObjectBinder
    {
        protected SetMemberBinder(string name, bool ignoreCase) { Name = name; IgnoreCase = ignoreCase; }
        public string Name { get; }
        public bool IgnoreCase { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value) => FallbackSetMember(target, value, null);
        public abstract DynamicMetaObject FallbackSetMember(DynamicMetaObject target, DynamicMetaObject value, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindSetMember(this, args[0]);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TrySetMember(this, result = args[1]);
        internal override bool Operate(ExpandoObject target, object[] args, out object result) { target.Set(Name, IgnoreCase, result = args[1]); return true; }
    }

    public abstract class DeleteMemberBinder : DynamicMetaObjectBinder
    {
        protected DeleteMemberBinder(string name, bool ignoreCase) { Name = name; IgnoreCase = ignoreCase; }
        public string Name { get; }
        public bool IgnoreCase { get; }
        public sealed override Type ReturnType => typeof(void);
        public DynamicMetaObject FallbackDeleteMember(DynamicMetaObject target) => FallbackDeleteMember(target, null);
        public abstract DynamicMetaObject FallbackDeleteMember(DynamicMetaObject target, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindDeleteMember(this);
    }

    public abstract class InvokeMemberBinder : DynamicMetaObjectBinder
    {
        protected InvokeMemberBinder(string name, bool ignoreCase, CallInfo callInfo) { Name = name; IgnoreCase = ignoreCase; CallInfo = callInfo; }
        public string Name { get; }
        public bool IgnoreCase { get; }
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackInvokeMember(DynamicMetaObject target, DynamicMetaObject[] args) => FallbackInvokeMember(target, args, null);
        public abstract DynamicMetaObject FallbackInvokeMember(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion);
        public abstract DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindInvokeMember(this, args);
        internal override bool Operate(DynamicObject target, object[] args, out object result)
        {
            if (target.TryInvokeMember(this, Rest(args), out result)) return true;
            if (!target.TryGetMember(new Getter(this), out object member)) return false;
            result = Invoked(member, args);
            return true;
        }
        internal override bool Operate(ExpandoObject target, object[] args, out object result)
        {
            result = null;
            if (!target.TryGet(Name, IgnoreCase, out object member)) return false;
            result = Invoked(member, args);
            return true;
        }
        /// <summary>A member's value, called.</summary>
        internal virtual object Invoked(object member, object[] args) => throw new NotSupportedException();

        internal sealed class Getter : GetMemberBinder
        {
            readonly InvokeMemberBinder _of;
            internal Getter(InvokeMemberBinder of) : base(of.Name, of.IgnoreCase) => _of = of;
            public override DynamicMetaObject FallbackGetMember(DynamicMetaObject target, DynamicMetaObject errorSuggestion) => errorSuggestion ?? target;
        }
    }

    public abstract class InvokeBinder : DynamicMetaObjectBinder
    {
        protected InvokeBinder(CallInfo callInfo) => CallInfo = callInfo;
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args) => FallbackInvoke(target, args, null);
        public abstract DynamicMetaObject FallbackInvoke(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindInvoke(this, args);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryInvoke(this, Rest(args), out result);
    }

    public abstract class CreateInstanceBinder : DynamicMetaObjectBinder
    {
        protected CreateInstanceBinder(CallInfo callInfo) => CallInfo = callInfo;
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackCreateInstance(DynamicMetaObject target, DynamicMetaObject[] args) => FallbackCreateInstance(target, args, null);
        public abstract DynamicMetaObject FallbackCreateInstance(DynamicMetaObject target, DynamicMetaObject[] args, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindCreateInstance(this, args);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryCreateInstance(this, Rest(args), out result);
    }

    public abstract class GetIndexBinder : DynamicMetaObjectBinder
    {
        protected GetIndexBinder(CallInfo callInfo) => CallInfo = callInfo;
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackGetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes) => FallbackGetIndex(target, indexes, null);
        public abstract DynamicMetaObject FallbackGetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindGetIndex(this, args);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryGetIndex(this, Rest(args), out result);
    }

    public abstract class SetIndexBinder : DynamicMetaObjectBinder
    {
        protected SetIndexBinder(CallInfo callInfo) => CallInfo = callInfo;
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackSetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject value) => FallbackSetIndex(target, indexes, value, null);
        public abstract DynamicMetaObject FallbackSetIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject value, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args)
        {
            var indexes = new DynamicMetaObject[args.Length - 1];
            Array.Copy(args, indexes, indexes.Length);
            return target.BindSetIndex(this, indexes, args[args.Length - 1]);
        }
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TrySetIndex(this, Rest(args, 1), result = args[args.Length - 1]);
    }

    public abstract class DeleteIndexBinder : DynamicMetaObjectBinder
    {
        protected DeleteIndexBinder(CallInfo callInfo) => CallInfo = callInfo;
        public CallInfo CallInfo { get; }
        public sealed override Type ReturnType => typeof(void);
        public DynamicMetaObject FallbackDeleteIndex(DynamicMetaObject target, DynamicMetaObject[] indexes) => FallbackDeleteIndex(target, indexes, null);
        public abstract DynamicMetaObject FallbackDeleteIndex(DynamicMetaObject target, DynamicMetaObject[] indexes, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindDeleteIndex(this, args);
    }

    public abstract class UnaryOperationBinder : DynamicMetaObjectBinder
    {
        protected UnaryOperationBinder(ExpressionType operation) => Operation = operation;
        public ExpressionType Operation { get; }
        public sealed override Type ReturnType => Operation is ExpressionType.IsTrue or ExpressionType.IsFalse ? typeof(bool) : typeof(object);
        public DynamicMetaObject FallbackUnaryOperation(DynamicMetaObject target) => FallbackUnaryOperation(target, null);
        public abstract DynamicMetaObject FallbackUnaryOperation(DynamicMetaObject target, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindUnaryOperation(this);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryUnaryOperation(this, out result);
    }

    public abstract class BinaryOperationBinder : DynamicMetaObjectBinder
    {
        protected BinaryOperationBinder(ExpressionType operation) => Operation = operation;
        public ExpressionType Operation { get; }
        public sealed override Type ReturnType => typeof(object);
        public DynamicMetaObject FallbackBinaryOperation(DynamicMetaObject target, DynamicMetaObject arg) => FallbackBinaryOperation(target, arg, null);
        public abstract DynamicMetaObject FallbackBinaryOperation(DynamicMetaObject target, DynamicMetaObject arg, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindBinaryOperation(this, args[0]);
        internal override bool Operate(DynamicObject target, object[] args, out object result) => target.TryBinaryOperation(this, args[1], out result);
    }

    public abstract class ConvertBinder : DynamicMetaObjectBinder
    {
        protected ConvertBinder(Type type, bool @explicit) { Type = type; Explicit = @explicit; }
        public Type Type { get; }
        public bool Explicit { get; }
        public sealed override Type ReturnType => Type;
        public DynamicMetaObject FallbackConvert(DynamicMetaObject target) => FallbackConvert(target, null);
        public abstract DynamicMetaObject FallbackConvert(DynamicMetaObject target, DynamicMetaObject errorSuggestion);
        public sealed override DynamicMetaObject Bind(DynamicMetaObject target, params DynamicMetaObject[] args) => target.BindConvert(this);
        internal override bool Operate(DynamicObject target, object[] args, out object result)
        {
            if (!target.TryConvert(this, out result)) return false;
            if (result == null ? Type.IsValueType && Nullable.GetUnderlyingType(Type) == null : !Type.IsInstanceOfType(result))
                throw new InvalidCastException("The result type '" + (result?.GetType().ToString() ?? "null") + "' of the dynamic binding produced by the object with type '" + target.GetType() + "' for the binder '" + GetType() + "' is not compatible with the result type '" + Type + "' expected by the call site.");
            return true;
        }
    }
}
