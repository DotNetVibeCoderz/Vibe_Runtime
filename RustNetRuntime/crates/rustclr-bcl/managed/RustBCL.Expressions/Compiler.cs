// A tree as a delegate: each lambda becomes a DynamicMethod, whose IL the
// runtime runs, and compiles, like any other.
//
// A variable another lambda uses lives in an array of one, which both hold.
// `try`, loops and jumps need an empty evaluation stack, so whatever would be
// on it beneath them goes to locals first (Settled).

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace System.Linq.Expressions
{
    sealed class Compiler
    {
        internal static Delegate Compile(LambdaExpression lambda)
        {
            lambda = (LambdaExpression)new Reducer().Visit(lambda);
            var scan = new Scan();
            scan.Visit(lambda);
            var made = new Compiler(scan, lambda);
            made.Body();
            return made._method.CreateDelegate(lambda.Type, new Closure { Constants = made._constants.ToArray(), Outer = new object[0] });
        }

        /// <summary>Nodes of a library's own, as the ones they reduce to.</summary>
        sealed class Reducer : ExpressionVisitor
        {
            protected internal override Expression VisitExtension(Expression node) => Visit(node.ReduceExtensions());
            protected internal override Expression VisitDynamic(DynamicExpression node) => Visit(node.Reduce());
        }

        /// <summary>The variables a quoted lambda uses and does not declare.</summary>
        sealed class Free : ExpressionVisitor
        {
            readonly HashSet<ParameterExpression> _own = new HashSet<ParameterExpression>();
            readonly List<ParameterExpression> _found = new List<ParameterExpression>();

            internal static List<ParameterExpression> Of(Expression e)
            {
                var free = new Free();
                free.Visit(e);
                free._found.RemoveAll(free._own.Contains);
                return free._found;
            }

            Expression Lambda(LambdaExpression node)
            {
                foreach (ParameterExpression p in node.Parameters) _own.Add(p);
                Visit(node.Body);
                return node;
            }
            protected internal override Expression VisitLambda<T>(Expression<T> node) => Lambda(node);
            internal override Expression VisitAnyLambda(LambdaExpression node) => Lambda(node);
            protected internal override Expression VisitBlock(BlockExpression node)
            {
                foreach (ParameterExpression v in node.Variables) _own.Add(v);
                foreach (Expression e in node.Expressions) Visit(e);
                return node;
            }
            protected override CatchBlock VisitCatchBlock(CatchBlock node)
            {
                if (node.Variable != null) _own.Add(node.Variable);
                Visit(node.Filter);
                Visit(node.Body);
                return node;
            }
            protected internal override Expression VisitParameter(ParameterExpression node)
            {
                if (!_found.Contains(node)) _found.Add(node);
                return node;
            }
        }

        /// <summary>Which variables are shared between lambdas, and which nodes jump.</summary>
        sealed class Scan : ExpressionVisitor
        {
            internal readonly HashSet<ParameterExpression> Shared = new HashSet<ParameterExpression>();
            internal readonly HashSet<Expression> Jumping = new HashSet<Expression>();
            internal readonly Dictionary<LabelTarget, int> TryDepth = new Dictionary<LabelTarget, int>();
            readonly Dictionary<ParameterExpression, int> _home = new Dictionary<ParameterExpression, int>();
            int _lambda, _lambdas, _tries;
            bool _jumps;

            public override Expression Visit(Expression node)
            {
                if (node == null) return null;
                bool before = _jumps;
                _jumps = false;
                base.Visit(node);
                bool here = _jumps || node is TryExpression or LoopExpression or GotoExpression or LabelExpression;
                if (here) Jumping.Add(node);
                _jumps = before || here && node is not LambdaExpression;
                return node;
            }

            Expression Lambda(LambdaExpression node)
            {
                (int lambda, int tries) = (_lambda, _tries);
                _lambda = ++_lambdas;
                _tries = 0;
                foreach (ParameterExpression p in node.Parameters) _home[p] = _lambda;
                Visit(node.Body);
                (_lambda, _tries) = (lambda, tries);
                return node;
            }
            protected internal override Expression VisitLambda<T>(Expression<T> node) => Lambda(node);
            internal override Expression VisitAnyLambda(LambdaExpression node) => Lambda(node);
            protected internal override Expression VisitUnary(UnaryExpression node)
            {
                if (node.NodeType != ExpressionType.Quote) return base.VisitUnary(node);
                // The tree is a value, and the variables around it are part of it.
                foreach (ParameterExpression p in Free.Of(node.Operand)) if (_home.ContainsKey(p)) Shared.Add(p);
                return node;
            }
            protected internal override Expression VisitBlock(BlockExpression node)
            {
                foreach (ParameterExpression v in node.Variables) _home[v] = _lambda;
                foreach (Expression e in node.Expressions) Visit(e);
                return node;
            }
            protected internal override Expression VisitParameter(ParameterExpression node)
            {
                if (_home.TryGetValue(node, out int home) && home != _lambda) Shared.Add(node);
                return node;
            }
            protected internal override Expression VisitLabel(LabelExpression node) { TryDepth[node.Target] = _tries; return base.VisitLabel(node); }
            protected internal override Expression VisitLoop(LoopExpression node)
            {
                if (node.BreakLabel != null) TryDepth[node.BreakLabel] = _tries;
                if (node.ContinueLabel != null) TryDepth[node.ContinueLabel] = _tries;
                return base.VisitLoop(node);
            }
            protected internal override Expression VisitTry(TryExpression node)
            {
                _tries++;
                foreach (CatchBlock c in node.Handlers) if (c.Variable != null) _home[c.Variable] = _lambda;
                Visit(node.Body);
                foreach (CatchBlock c in node.Handlers) { Visit(c.Filter); Visit(c.Body); }
                Visit(node.Finally);
                Visit(node.Fault);
                _tries--;
                return node;
            }
        }

        readonly Scan _scan;
        readonly LambdaExpression _lambda;
        readonly DynamicMethod _method;
        readonly ILGenerator _il;
        readonly List<object> _constants = new List<object>();
        readonly Dictionary<ParameterExpression, LocalBuilder> _locals = new Dictionary<ParameterExpression, LocalBuilder>();
        readonly Dictionary<ParameterExpression, int> _byRef = new Dictionary<ParameterExpression, int>();
        readonly Dictionary<LabelTarget, (Label At, LocalBuilder Value)> _labels = new Dictionary<LabelTarget, (Label, LocalBuilder)>();
        /// <summary>Shared variables of the lambdas around, in the order of <see cref="Closure.Outer"/>.</summary>
        readonly List<ParameterExpression> _outer = new List<ParameterExpression>();
        int _tries;

        Compiler(Scan scan, LambdaExpression lambda)
        {
            _scan = scan;
            _lambda = lambda;
            var types = new Type[lambda.Parameters.Count + 1];
            types[0] = typeof(Closure);
            for (int i = 1; i < types.Length; i++) { ParameterExpression p = lambda.Parameters[i - 1]; types[i] = p.IsByRef ? p.Type.MakeByRefType() : p.Type; }
            _method = new DynamicMethod(string.IsNullOrEmpty(lambda.Name) ? "lambda_method" : lambda.Name, lambda.ReturnType, types, typeof(Closure), true);
            _il = _method.GetILGenerator();
        }

        void Body()
        {
            // The outer variables' boxes are fetched where they are first
            // used; which those are is known once the body is written.
            for (int i = 0; i < _lambda.Parameters.Count; i++)
            {
                ParameterExpression p = _lambda.Parameters[i];
                if (p.IsByRef) { _byRef[p] = i + 1; continue; }
                Declare(p, () => _il.Emit(OpCodes.Ldarg, (short)(i + 1)));
            }
            Emit(_lambda.Body);
            Type have = _lambda.Body.Type, want = _lambda.ReturnType;
            if (want == typeof(void)) { if (have != typeof(void)) _il.Emit(OpCodes.Pop); }
            else if (have == typeof(void)) Default(want);
            _il.Emit(OpCodes.Ret);
        }

        // -- variables -----------------------------------------------------------

        void Declare(ParameterExpression v, Action value)
        {
            bool shared = _scan.Shared.Contains(v);
            if (!_locals.TryGetValue(v, out LocalBuilder local)) _locals[v] = local = _il.DeclareLocal(shared ? Cell(v) : v.Type);
            value();
            if (shared) _il.Emit(OpCodes.Newobj, Cell(v).GetConstructor(new[] { v.Type }));
            _il.Emit(OpCodes.Stloc, local);
        }

        static Type Cell(ParameterExpression v) => typeof(StrongBox<>).MakeGenericType(v.Type);
        static FieldInfo Held(ParameterExpression v) => Cell(v).GetField("Value");

        /// <summary>The box a shared variable lives in.</summary>
        void Shared(ParameterExpression v)
        {
            if (_locals.TryGetValue(v, out LocalBuilder local)) { _il.Emit(OpCodes.Ldloc, local); return; }
            int at = _outer.IndexOf(v);
            if (at < 0) { at = _outer.Count; _outer.Add(v); }
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldfld, typeof(Closure).GetField("Outer"));
            _il.Emit(OpCodes.Ldc_I4, at);
            _il.Emit(OpCodes.Ldelem_Ref);
            _il.Emit(OpCodes.Castclass, Cell(v));
        }

        bool IsShared(ParameterExpression v) => _scan.Shared.Contains(v);

        void Load(ParameterExpression v)
        {
            if (_byRef.TryGetValue(v, out int argument)) { _il.Emit(OpCodes.Ldarg, (short)argument); _il.Emit(OpCodes.Ldobj, v.Type); }
            else if (IsShared(v)) { Shared(v); _il.Emit(OpCodes.Ldfld, Held(v)); }
            else if (_locals.TryGetValue(v, out LocalBuilder local)) _il.Emit(OpCodes.Ldloc, local);
            else throw new InvalidOperationException("variable '" + v.Name + "' of type '" + v.Type + "' referenced from scope '" + _lambda.Name + "', but it is not defined");
        }

        /// <summary>Stores what <paramref name="value"/> pushes.</summary>
        void Store(ParameterExpression v, Action value)
        {
            if (_byRef.TryGetValue(v, out int argument)) { _il.Emit(OpCodes.Ldarg, (short)argument); value(); _il.Emit(OpCodes.Stobj, v.Type); }
            else if (IsShared(v)) { Shared(v); value(); _il.Emit(OpCodes.Stfld, Held(v)); }
            else if (_locals.TryGetValue(v, out LocalBuilder local)) { value(); _il.Emit(OpCodes.Stloc, local); }
            else throw new InvalidOperationException("variable '" + v.Name + "' of type '" + v.Type + "' referenced from scope '" + _lambda.Name + "', but it is not defined");
        }

        /// <summary>A variable of the compiler's own, holding what was pushed.</summary>
        ParameterExpression Kept(Type type)
        {
            var v = Expression.Variable(type);
            LocalBuilder local = _il.DeclareLocal(type);
            _locals[v] = local;
            _il.Emit(OpCodes.Stloc, local);
            return v;
        }

        // -- values --------------------------------------------------------------

        void Box(Type t) { if (t.IsValueType) _il.Emit(OpCodes.Box, t); }
        void Unbox(Type t) { if (t != typeof(object)) _il.Emit(t.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, t); }

        void Default(Type t)
        {
            if (t == typeof(void)) return;
            if (!t.IsValueType) { _il.Emit(OpCodes.Ldnull); return; }
            LocalBuilder zero = _il.DeclareLocal(t);
            _il.Emit(OpCodes.Ldloca, zero);
            _il.Emit(OpCodes.Initobj, t);
            _il.Emit(OpCodes.Ldloc, zero);
        }

        void Object(object value, Type type)
        {
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldfld, typeof(Closure).GetField("Constants"));
            _il.Emit(OpCodes.Ldc_I4, _constants.Count);
            _il.Emit(OpCodes.Ldelem_Ref);
            _constants.Add(value);
            Unbox(type);
        }

        void TypeOf(Type t) => Object(t, typeof(Type));

        void Constant(object value, Type type)
        {
            if (value == null) { Default(type); return; }
            Type plain = type.IsValueType ? Types.Plain(type) : type;
            if (type.IsEnum) value = System.Convert.ChangeType(value, plain);
            switch (value)
            {
                case string s when type == typeof(string): _il.Emit(OpCodes.Ldstr, s); break;
                case bool b when plain == typeof(bool): _il.Emit(b ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0); break;
                case char c when plain == typeof(char): _il.Emit(OpCodes.Ldc_I4, (int)c); break;
                case int or short or sbyte or byte or ushort when plain == value.GetType(): _il.Emit(OpCodes.Ldc_I4, System.Convert.ToInt32(value)); break;
                case uint u when plain == typeof(uint): _il.Emit(OpCodes.Ldc_I4, unchecked((int)u)); break;
                case long l when plain == typeof(long): _il.Emit(OpCodes.Ldc_I8, l); break;
                case ulong u when plain == typeof(ulong): _il.Emit(OpCodes.Ldc_I8, unchecked((long)u)); break;
                case double d when plain == typeof(double): _il.Emit(OpCodes.Ldc_R8, d); break;
                case float f when plain == typeof(float): _il.Emit(OpCodes.Ldc_R4, f); break;
                default: Object(value, type); break;
            }
        }

        // -- the walk ------------------------------------------------------------

        void Void(Expression e)
        {
            Emit(e);
            if (e.Type != typeof(void)) _il.Emit(OpCodes.Pop);
        }

        /// <summary>As it is, or, where a later one jumps, each kept in a local.</summary>
        Expression[] Settled(params Expression[] items)
        {
            bool jumps = false;
            for (int i = 1; i < items.Length; i++) jumps |= items[i] != null && _scan.Jumping.Contains(items[i]);
            if (!jumps) return items;
            var kept = new Expression[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == null || items[i] is ConstantExpression or LambdaExpression) { kept[i] = items[i]; continue; }
                Emit(items[i]);
                kept[i] = Kept(items[i].Type);
            }
            return kept;
        }

        void Emit(Expression e)
        {
            switch (e)
            {
                case ConstantExpression c: Constant(c.Value, c.Type); break;
                case ParameterExpression p: Load(p); break;
                case DefaultExpression d: Default(d.Type); break;
                case BinaryExpression b: Binary(b); break;
                case UnaryExpression u: Unary(u); break;
                case MemberExpression m: Member(m); break;
                case MethodCallExpression c: Call(c.Object, c.Method, c.Arguments); break;
                case ConditionalExpression c: Conditional(c); break;
                case LambdaExpression l: Nested(l); break;
                case NewExpression n: New(n); break;
                case NewArrayExpression n: NewArray(n); break;
                case InvocationExpression i: Invoke(i); break;
                case TypeBinaryExpression t: TypeTest(t); break;
                case IndexExpression x: Index(x); break;
                case BlockExpression b: Block(b); break;
                case MemberInitExpression m: MemberInit(m); break;
                case ListInitExpression l: ListInit(l); break;
                case LabelExpression l: LabelHere(l); break;
                case GotoExpression g: Goto(g); break;
                case LoopExpression l: Loop(l); break;
                case SwitchExpression s: Switch(s); break;
                case TryExpression t: Try(t); break;
                default: throw new NotSupportedException("System.Linq.Expressions: " + e.NodeType + " cannot be compiled on RustCLR.");
            }
        }

        void Conditional(ConditionalExpression c)
        {
            Label otherwise = _il.DefineLabel(), end = _il.DefineLabel();
            Emit(c.Test);
            _il.Emit(OpCodes.Brfalse, otherwise);
            bool nothing = c.Type == typeof(void);
            LocalBuilder result = nothing ? null : _il.DeclareLocal(c.Type);
            if (nothing) Void(c.IfTrue); else { Emit(c.IfTrue); _il.Emit(OpCodes.Stloc, result); }
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(otherwise);
            if (nothing) Void(c.IfFalse); else { Emit(c.IfFalse); _il.Emit(OpCodes.Stloc, result); }
            _il.MarkLabel(end);
            if (!nothing) _il.Emit(OpCodes.Ldloc, result);
        }

        void Block(BlockExpression b)
        {
            foreach (ParameterExpression v in b.Variables) Declare(v, () => Default(v.Type));
            for (int i = 0; i < b.Expressions.Count - 1; i++) Void(b.Expressions[i]);
            if (b.Type == typeof(void)) Void(b.Result); else { Emit(b.Result); if (b.Result.Type == typeof(void)) Default(b.Type); }
        }

        void Nested(LambdaExpression l)
        {
            var inner = new Compiler(_scan, l);
            inner.Body();
            Object(inner._method, typeof(object));
            Object(inner._constants.ToArray(), typeof(object[]));
            TypeOf(l.Type);
            Boxes(inner._outer);
            _il.Emit(OpCodes.Call, typeof(Closure).GetMethod("Nested"));
            Unbox(l.Type);
        }

        void Boxes(List<ParameterExpression> of)
        {
            _il.Emit(OpCodes.Ldc_I4, of.Count);
            _il.Emit(OpCodes.Newarr, typeof(object));
            for (int i = 0; i < of.Count; i++)
            {
                _il.Emit(OpCodes.Dup);
                _il.Emit(OpCodes.Ldc_I4, i);
                Shared(of[i]);
                _il.Emit(OpCodes.Stelem_Ref);
            }
        }

        void Quoted(UnaryExpression u)
        {
            List<ParameterExpression> free = Free.Of(u.Operand);
            free.RemoveAll(p => !IsShared(p));
            Object(u.Operand, free.Count == 0 ? u.Type : typeof(Expression));
            if (free.Count == 0) return;
            Object(free.ToArray(), typeof(ParameterExpression[]));
            Boxes(free);
            _il.Emit(OpCodes.Call, Ops.Named("Quoted"));
            Unbox(u.Type);
        }

        void Invoke(InvocationExpression i)
        {
            var all = new List<Expression> { i.Expression };
            all.AddRange(i.Arguments);
            Expression[] ready = Settled(all.ToArray());
            foreach (Expression e in ready) Emit(e);
            _il.Emit(OpCodes.Callvirt, i.Expression.Type.GetMethod("Invoke"));
        }

        void TypeTest(TypeBinaryExpression t)
        {
            Emit(t.Expression);
            Type from = t.Expression.Type;
            if (from == typeof(void)) { _il.Emit(OpCodes.Ldc_I4_0); return; }
            Box(from);
            if (t.NodeType == ExpressionType.TypeEqual) { TypeOf(t.TypeOperand); _il.Emit(OpCodes.Call, Ops.Named("Same")); return; }
            _il.Emit(OpCodes.Isinst, Expression.Bare(t.TypeOperand));
            _il.Emit(OpCodes.Ldnull);
            _il.Emit(OpCodes.Cgt_Un);
        }

        // -- members and calls ---------------------------------------------------

        /// <summary>Pushes where a struct is, so that a call or a store changes it and no copy.</summary>
        void Address(Expression e)
        {
            switch (e)
            {
                case ParameterExpression p when _byRef.TryGetValue(p, out int argument): _il.Emit(OpCodes.Ldarg, (short)argument); return;
                case ParameterExpression p when IsShared(p): Shared(p); _il.Emit(OpCodes.Ldflda, Held(p)); return;
                case ParameterExpression p when _locals.TryGetValue(p, out LocalBuilder local): _il.Emit(OpCodes.Ldloca, local); return;
                case MemberExpression { Member: FieldInfo f } m when f.IsStatic && !f.IsLiteral: _il.Emit(OpCodes.Ldsflda, f); return;
                case MemberExpression { Member: FieldInfo f } m when !f.IsStatic: Owner(m.Expression); _il.Emit(OpCodes.Ldflda, f); return;
                case BinaryExpression { NodeType: ExpressionType.ArrayIndex } b: Emit(b.Left); Emit(b.Right); _il.Emit(OpCodes.Ldelema, b.Type); return;
                case IndexExpression { Indexer: null } x when x.Arguments.Count == 1: Emit(x.Object); Emit(x.Arguments[0]); _il.Emit(OpCodes.Ldelema, x.Type); return;
            }
            LocalBuilder copy = _il.DeclareLocal(e.Type);
            Emit(e);
            _il.Emit(OpCodes.Stloc, copy);
            _il.Emit(OpCodes.Ldloca, copy);
        }

        /// <summary>The object a member belongs to: a reference, or a struct's address.</summary>
        void Owner(Expression e) { if (e.Type.IsValueType) Address(e); else Emit(e); }

        void Member(MemberExpression m)
        {
            if (m.Member is FieldInfo f)
            {
                if (f.IsLiteral) { Constant(f.GetValue(null), f.FieldType); return; }
                if (f.IsStatic) { _il.Emit(OpCodes.Ldsfld, f); return; }
                Owner(m.Expression);
                _il.Emit(OpCodes.Ldfld, f);
                return;
            }
            var p = (PropertyInfo)m.Member;
            if (m.Expression != null && Nullable.GetUnderlyingType(m.Expression.Type) is Type bare && (p.Name == "HasValue" || p.Name == "Value"))
            {
                Emit(m.Expression);
                Box(m.Expression.Type);
                if (p.Name == "HasValue") { _il.Emit(OpCodes.Ldnull); _il.Emit(OpCodes.Cgt_Un); }
                else { _il.Emit(OpCodes.Call, Ops.Named("Valued")); Unbox(bare); }
                return;
            }
            Call(m.Expression, p.GetGetMethod(true) ?? throw new ArgumentException("The property '" + p + "' has no 'get' accessor"), new Expression[0]);
        }

        static Expression[] With(Expression first, IList<Expression> rest)
        {
            var all = new Expression[rest.Count + 1];
            all[0] = first;
            for (int i = 0; i < rest.Count; i++) all[i + 1] = rest[i];
            return all;
        }

        void Call(Expression on, MethodInfo method, IList<Expression> arguments)
        {
            Expression[] ready = Settled(With(on, arguments));
            on = ready[0];
            ParameterInfo[] parameters = method.GetParameters();
            bool boxed = false;
            if (on != null)
            {
                boxed = on.Type.IsValueType && !method.DeclaringType.IsValueType;
                if (boxed) { Emit(on); Box(on.Type); } else Owner(on);
            }
            List<Action> after = null;
            for (int i = 0; i < parameters.Length; i++) Argument(ready[i + 1], parameters[i].ParameterType, ref after);
            _il.Emit(method.IsStatic || on != null && on.Type.IsValueType && !boxed ? OpCodes.Call : OpCodes.Callvirt, method);
            if (after != null) foreach (Action a in after) a();
        }

        void Argument(Expression e, Type want, ref List<Action> after)
        {
            if (!want.IsByRef) { Emit(e); return; }
            // `ref` to something that is no plain variable: its copy goes in
            // and is put back after the call.
            bool plain = e is ParameterExpression or MemberExpression { Member: FieldInfo } || e is BinaryExpression { NodeType: ExpressionType.ArrayIndex };
            if (plain) { Address(e); return; }
            Emit(e);
            ParameterExpression copy = Kept(e.Type);
            _il.Emit(OpCodes.Ldloca, _locals[copy]);
            if (e is IndexExpression or MemberExpression) (after ??= new List<Action>()).Add(() => Assign(e, copy, false));
        }

        void New(NewExpression n)
        {
            if (n.Constructor == null) { Default(n.Type); return; }
            Expression[] ready = Settled(With(null, n.Arguments));
            ParameterInfo[] parameters = n.Constructor.GetParameters();
            List<Action> after = null;
            for (int i = 0; i < parameters.Length; i++) Argument(ready[i + 1], parameters[i].ParameterType, ref after);
            _il.Emit(OpCodes.Newobj, n.Constructor);
            if (after != null) foreach (Action a in after) a();
        }

        void NewArray(NewArrayExpression n)
        {
            Type element = n.Type.GetElementType();
            if (n.NodeType == ExpressionType.NewArrayBounds)
            {
                if (n.Expressions.Count == 1) { Emit(n.Expressions[0]); Number(n.Expressions[0].Type, typeof(int), false); _il.Emit(OpCodes.Newarr, element); return; }
                var lengths = new Expression[n.Expressions.Count];
                for (int i = 0; i < lengths.Length; i++) lengths[i] = Expression.Convert(n.Expressions[i], typeof(int));
                TypeOf(element);
                Emit(Expression.NewArrayInit(typeof(int), lengths));
                _il.Emit(OpCodes.Call, typeof(Array).GetMethod("CreateInstance", new[] { typeof(Type), typeof(int[]) }));
                Unbox(n.Type);
                return;
            }
            Expression[] ready = Settled(With(null, n.Expressions));
            _il.Emit(OpCodes.Ldc_I4, n.Expressions.Count);
            _il.Emit(OpCodes.Newarr, element);
            for (int i = 1; i < ready.Length; i++)
            {
                _il.Emit(OpCodes.Dup);
                _il.Emit(OpCodes.Ldc_I4, i - 1);
                Emit(ready[i]);
                _il.Emit(OpCodes.Stelem, element);
            }
        }

        void Index(IndexExpression x)
        {
            if (x.Indexer != null) { Call(x.Object, x.Indexer.GetGetMethod(true), x.Arguments); return; }
            Expression[] ready = Settled(With(x.Object, x.Arguments));
            foreach (Expression e in ready) Emit(e);
            if (x.Arguments.Count == 1) _il.Emit(OpCodes.Ldelem, x.Type); else _il.Emit(OpCodes.Callvirt, x.Object.Type.GetMethod("Get"));
        }

        void MemberInit(MemberInitExpression m)
        {
            New(m.NewExpression);
            ParameterExpression made = Kept(m.Type);
            Bind(made, m.Bindings);
            Load(made);
        }

        void Bind(Expression on, IEnumerable<MemberBinding> bindings)
        {
            foreach (MemberBinding b in bindings)
            {
                MemberExpression member = Expression.MakeMemberAccess(on, b.Member);
                if (b is MemberAssignment a) { Assign(member, a.Expression, false); continue; }
                Emit(member);
                ParameterExpression held = Kept(member.Type);
                if (b is MemberMemberBinding inner) Bind(held, inner.Bindings);
                else Fill(held, ((MemberListBinding)b).Initializers);
                if (member.Type.IsValueType) Assign(member, held, false);
            }
        }

        void ListInit(ListInitExpression l)
        {
            New(l.NewExpression);
            ParameterExpression made = Kept(l.Type);
            Fill(made, l.Initializers);
            Load(made);
        }

        void Fill(Expression on, IEnumerable<ElementInit> items)
        {
            foreach (ElementInit e in items)
            {
                Call(on, e.AddMethod, e.Arguments);
                if (e.AddMethod.ReturnType != typeof(void)) _il.Emit(OpCodes.Pop);
            }
        }

        // -- assignment ----------------------------------------------------------

        void Assign(Expression target, Expression value, bool wanted)
        {
            if (_scan.Jumping.Contains(value) || wanted && target is not ParameterExpression)
            {
                Emit(value);
                value = Kept(value.Type);
            }
            switch (target)
            {
                case ParameterExpression p: Store(p, () => Emit(value)); break;
                case MemberExpression { Member: FieldInfo f } m:
                    if (!f.IsStatic) Owner(m.Expression);
                    Emit(value);
                    _il.Emit(f.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, f);
                    break;
                case MemberExpression m:
                    var property = (PropertyInfo)m.Member;
                    CallSetter(m.Expression, property.GetSetMethod(true) ?? throw new ArgumentException("The property '" + property + "' has no 'set' accessor"), new[] { value });
                    break;
                case IndexExpression x when x.Indexer != null: CallSetter(x.Object, x.Indexer.GetSetMethod(true), With(value, x.Arguments), true); break;
                case IndexExpression x:
                    Emit(x.Object);
                    foreach (Expression a in x.Arguments) Emit(a);
                    Emit(value);
                    if (x.Arguments.Count == 1) _il.Emit(OpCodes.Stelem, x.Type); else _il.Emit(OpCodes.Callvirt, x.Object.Type.GetMethod("Set"));
                    break;
                case BinaryExpression { NodeType: ExpressionType.ArrayIndex } b: Emit(b.Left); Emit(b.Right); Emit(value); _il.Emit(OpCodes.Stelem, b.Type); break;
                default: throw new ArgumentException("Expression must be writeable");
            }
            if (wanted) Emit(target is ParameterExpression ? target : value);
        }

        void CallSetter(Expression on, MethodInfo set, Expression[] arguments, bool valueFirst = false)
        {
            if (valueFirst)
            {
                var moved = new Expression[arguments.Length];
                for (int i = 1; i < arguments.Length; i++) moved[i - 1] = arguments[i];
                moved[moved.Length - 1] = arguments[0];
                arguments = moved;
            }
            Call(on, set, arguments);
        }

        /// <summary>Evaluates what a target is reached through once, so it can be read and then written.</summary>
        Expression Once(Expression target)
        {
            switch (target)
            {
                case MemberExpression m when m.Expression != null && !m.Expression.Type.IsValueType:
                    Emit(m.Expression);
                    return new MemberExpression(Kept(m.Expression.Type), m.Member, m.Type);
                case IndexExpression x:
                    Emit(x.Object);
                    Expression on = Kept(x.Object.Type);
                    var at = new List<Expression>();
                    foreach (Expression a in x.Arguments) { Emit(a); at.Add(Kept(a.Type)); }
                    return new IndexExpression(on, x.Indexer, Expression.Frozen(at));
                default: return target;
            }
        }

        // -- operators -----------------------------------------------------------

        internal static ExpressionType Simple(ExpressionType t) => t switch
        {
            ExpressionType.AddAssign => ExpressionType.Add, ExpressionType.AddAssignChecked => ExpressionType.AddChecked, ExpressionType.SubtractAssign => ExpressionType.Subtract,
            ExpressionType.SubtractAssignChecked => ExpressionType.SubtractChecked, ExpressionType.MultiplyAssign => ExpressionType.Multiply, ExpressionType.MultiplyAssignChecked => ExpressionType.MultiplyChecked,
            ExpressionType.DivideAssign => ExpressionType.Divide, ExpressionType.ModuloAssign => ExpressionType.Modulo, ExpressionType.AndAssign => ExpressionType.And, ExpressionType.OrAssign => ExpressionType.Or,
            ExpressionType.ExclusiveOrAssign => ExpressionType.ExclusiveOr, ExpressionType.LeftShiftAssign => ExpressionType.LeftShift, ExpressionType.RightShiftAssign => ExpressionType.RightShift,
            ExpressionType.PowerAssign => ExpressionType.Power, _ => t,
        };

        /// <summary><c>a += b</c> as <c>a = a + b</c>, with what <c>a</c> is reached through evaluated once.</summary>
        internal static Expression Spelled(BinaryExpression b)
        {
            Expression target = b.Left;
            ParameterExpression held = null;
            if (target is MemberExpression { Expression: not null } m)
            {
                held = Expression.Variable(m.Expression.Type);
                target = new MemberExpression(held, m.Member, m.Type);
            }
            BinaryExpression set = Expression.Assign(target, new BinaryExpression(Simple(b.NodeType), target, b.Right, b.Type, b.Method));
            return held == null ? set : Expression.Block(new[] { held }, Expression.Assign(held, ((MemberExpression)b.Left).Expression), set);
        }

        void Binary(BinaryExpression b)
        {
            switch (b.NodeType)
            {
                case ExpressionType.Assign: Assign(b.Left, b.Right, true); return;
                case ExpressionType.ArrayIndex:
                    foreach (Expression e in Settled(b.Left, b.Right)) Emit(e);
                    _il.Emit(OpCodes.Ldelem, b.Type);
                    return;
                case ExpressionType.Coalesce: Coalesce(b); return;
                case ExpressionType.AndAlso: case ExpressionType.OrElse: ShortCircuit(b); return;
            }
            ExpressionType simple = Simple(b.NodeType);
            if (simple != b.NodeType)
            {
                Expression target = Once(b.Left);
                Assign(target, new BinaryExpression(simple, target, b.Right, b.Type, b.Method), true);
                return;
            }
            Expression[] sides = Settled(b.Left, b.Right);
            Expression left = sides[0], right = sides[1];
            Type l = left.Type, r = right.Type, bareL = Expression.Bare(l), bareR = Expression.Bare(r);
            bool byMethod = b.Method != null && (bareL == l || b.Method.GetParameters()[0].ParameterType == l);
            if (byMethod || bareL == l && bareR == r)
            {
                Emit(left);
                Emit(right);
                Operate(b, l);
                return;
            }
            // Of nullables: nothing if either is nothing, but for == and !=.
            Emit(left); Box(l);
            ParameterExpression a = Kept(typeof(object));
            Emit(right); Box(r);
            ParameterExpression c = Kept(typeof(object));
            Label missing = _il.DefineLabel(), end = _il.DefineLabel();
            LocalBuilder result = _il.DeclareLocal(b.Type);
            Load(a); _il.Emit(OpCodes.Brfalse, missing);
            Load(c); _il.Emit(OpCodes.Brfalse, missing);
            Load(a); Unbox(bareL);
            Load(c); Unbox(bareR);
            Type made = Operate(b, bareL);
            if (b.Type != made) { Box(made); Unbox(b.Type); }
            _il.Emit(OpCodes.Stloc, result);
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(missing);
            if (b.Type == typeof(bool) && b.NodeType is ExpressionType.Equal or ExpressionType.NotEqual)
            {
                Load(a); Load(c); _il.Emit(OpCodes.Ceq);
                if (b.NodeType == ExpressionType.NotEqual) Not();
            }
            else Default(b.Type);
            _il.Emit(OpCodes.Stloc, result);
            _il.MarkLabel(end);
            _il.Emit(OpCodes.Ldloc, result);
        }

        void Not() { _il.Emit(OpCodes.Ldc_I4_0); _il.Emit(OpCodes.Ceq); }

        /// <summary>The operation on two values that are there; gives the type it leaves.</summary>
        Type Operate(BinaryExpression b, Type type)
        {
            if (b.Method != null) { _il.Emit(OpCodes.Call, b.Method); return b.Method.ReturnType; }
            Type t = Types.Plain(type);
            bool unsigned = Types.IsUnsigned(t), real = t == typeof(double) || t == typeof(float), wide = t == typeof(long) || t == typeof(ulong);
            switch (b.NodeType)
            {
                case ExpressionType.Add: _il.Emit(OpCodes.Add); break;
                case ExpressionType.Subtract: _il.Emit(OpCodes.Sub); break;
                case ExpressionType.Multiply: _il.Emit(OpCodes.Mul); break;
                case ExpressionType.AddChecked: _il.Emit(real ? OpCodes.Add : unsigned ? OpCodes.Add_Ovf_Un : OpCodes.Add_Ovf); Narrow(t, true); return type;
                case ExpressionType.SubtractChecked: _il.Emit(real ? OpCodes.Sub : unsigned ? OpCodes.Sub_Ovf_Un : OpCodes.Sub_Ovf); Narrow(t, true); return type;
                case ExpressionType.MultiplyChecked: _il.Emit(real ? OpCodes.Mul : unsigned ? OpCodes.Mul_Ovf_Un : OpCodes.Mul_Ovf); Narrow(t, true); return type;
                case ExpressionType.Divide: _il.Emit(unsigned ? OpCodes.Div_Un : OpCodes.Div); break;
                case ExpressionType.Modulo: _il.Emit(unsigned ? OpCodes.Rem_Un : OpCodes.Rem); break;
                case ExpressionType.And: _il.Emit(OpCodes.And); return type;
                case ExpressionType.Or: _il.Emit(OpCodes.Or); return type;
                case ExpressionType.ExclusiveOr: _il.Emit(OpCodes.Xor); return type;
                case ExpressionType.LeftShift: case ExpressionType.RightShift:
                    _il.Emit(OpCodes.Ldc_I4, wide ? 63 : 31);
                    _il.Emit(OpCodes.And);
                    _il.Emit(b.NodeType == ExpressionType.LeftShift ? OpCodes.Shl : unsigned ? OpCodes.Shr_Un : OpCodes.Shr);
                    break;
                case ExpressionType.Equal: _il.Emit(OpCodes.Ceq); return typeof(bool);
                case ExpressionType.NotEqual: _il.Emit(OpCodes.Ceq); Not(); return typeof(bool);
                case ExpressionType.LessThan: _il.Emit(unsigned ? OpCodes.Clt_Un : OpCodes.Clt); return typeof(bool);
                case ExpressionType.GreaterThan: _il.Emit(unsigned ? OpCodes.Cgt_Un : OpCodes.Cgt); return typeof(bool);
                // Not greater, which for a NaN has to be false all the same.
                case ExpressionType.LessThanOrEqual: _il.Emit(unsigned || real ? OpCodes.Cgt_Un : OpCodes.Cgt); Not(); return typeof(bool);
                case ExpressionType.GreaterThanOrEqual: _il.Emit(unsigned || real ? OpCodes.Clt_Un : OpCodes.Clt); Not(); return typeof(bool);
                default: throw new NotSupportedException("System.Linq.Expressions: " + b.NodeType + " cannot be compiled on RustCLR.");
            }
            Narrow(t, false);
            return type;
        }

        /// <summary>The stack holds no less than an <c>int</c>; a smaller type's result is cut to it.</summary>
        void Narrow(Type t, bool strict)
        {
            if (t == typeof(short)) _il.Emit(strict ? OpCodes.Conv_Ovf_I2 : OpCodes.Conv_I2);
            else if (t == typeof(ushort)) _il.Emit(strict ? OpCodes.Conv_Ovf_U2 : OpCodes.Conv_U2);
            else if (t == typeof(byte)) _il.Emit(strict ? OpCodes.Conv_Ovf_U1 : OpCodes.Conv_U1);
            else if (t == typeof(sbyte)) _il.Emit(strict ? OpCodes.Conv_Ovf_I1 : OpCodes.Conv_I1);
            else if (t == typeof(float)) _il.Emit(OpCodes.Conv_R4);
        }

        void ShortCircuit(BinaryExpression b)
        {
            bool and = b.NodeType == ExpressionType.AndAlso;
            Label shortcut = _il.DefineLabel(), end = _il.DefineLabel();
            LocalBuilder result = _il.DeclareLocal(b.Type);
            if (b.Left.Type == typeof(bool) && b.Method == null)
            {
                Emit(b.Left);
                _il.Emit(OpCodes.Stloc, result);
                _il.Emit(OpCodes.Ldloc, result);
                _il.Emit(and ? OpCodes.Brfalse : OpCodes.Brtrue, end);
                Emit(b.Right);
                _il.Emit(OpCodes.Stloc, result);
                _il.MarkLabel(end);
                _il.Emit(OpCodes.Ldloc, result);
                return;
            }
            Emit(b.Left);
            ParameterExpression left = Kept(b.Left.Type);
            if (b.Method == null)
            {
                // bool?: false && x is false without x, true || x is true.
                Load(left); Box(typeof(bool?));
                ParameterExpression boxed = Kept(typeof(object));
                Label full = _il.DefineLabel();
                Load(boxed); _il.Emit(OpCodes.Brfalse, full);
                Load(boxed); Unbox(typeof(bool)); _il.Emit(and ? OpCodes.Brfalse : OpCodes.Brtrue, shortcut);
                _il.MarkLabel(full);
                Load(left);
                Emit(b.Right);
                _il.Emit(OpCodes.Call, Ops.Named(and ? "And" : "Or"));
            }
            else
            {
                Load(left);
                _il.Emit(OpCodes.Call, Types.Operator(Expression.Bare(b.Left.Type), and ? "op_False" : "op_True", new[] { b.Left.Type }));
                _il.Emit(OpCodes.Brtrue, shortcut);
                Load(left);
                Emit(b.Right);
                _il.Emit(OpCodes.Call, b.Method);
            }
            _il.Emit(OpCodes.Stloc, result);
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(shortcut);
            Load(left);
            _il.Emit(OpCodes.Stloc, result);
            _il.MarkLabel(end);
            _il.Emit(OpCodes.Ldloc, result);
        }

        void Coalesce(BinaryExpression b)
        {
            Type l = b.Left.Type;
            Label otherwise = _il.DefineLabel(), end = _il.DefineLabel();
            LocalBuilder result = _il.DeclareLocal(b.Type);
            Emit(b.Left);
            ParameterExpression left = Kept(l);
            Load(left); Box(l);
            _il.Emit(OpCodes.Brfalse, otherwise);
            Load(left);
            if (b.Conversion != null)
            {
                Type wants = b.Conversion.Parameters[0].Type;
                if (wants != l) Convert(l, wants, false);
                ParameterExpression given = Kept(wants);
                Invoke(new InvocationExpression(b.Conversion, Expression.Frozen(new Expression[] { given }), b.Conversion.ReturnType));
            }
            else if (b.Type != l) Convert(l, b.Type, false);
            _il.Emit(OpCodes.Stloc, result);
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(otherwise);
            Emit(b.Right);
            if (b.Right.Type != b.Type) Convert(b.Right.Type, b.Type, false);
            _il.Emit(OpCodes.Stloc, result);
            _il.MarkLabel(end);
            _il.Emit(OpCodes.Ldloc, result);
        }

        void Unary(UnaryExpression u)
        {
            Type t = u.Operand?.Type;
            switch (u.NodeType)
            {
                case ExpressionType.Quote: Quoted(u); return;
                case ExpressionType.ArrayLength: Emit(u.Operand); _il.Emit(OpCodes.Ldlen); _il.Emit(OpCodes.Conv_I4); return;
                case ExpressionType.Throw:
                    if (u.Operand == null) _il.Emit(OpCodes.Rethrow); else { Emit(u.Operand); _il.Emit(OpCodes.Throw); }
                    // Nothing gets here, but what follows was written for a value.
                    Default(u.Type);
                    return;
                case ExpressionType.TypeAs:
                    Emit(u.Operand); Box(t);
                    _il.Emit(OpCodes.Isinst, Expression.Bare(u.Type));
                    if (u.Type.IsValueType) _il.Emit(OpCodes.Unbox_Any, u.Type);
                    return;
                case ExpressionType.Unbox: Emit(u.Operand); _il.Emit(OpCodes.Unbox_Any, u.Type); return;
                case ExpressionType.Convert: case ExpressionType.ConvertChecked: ConvertBy(u); return;
                case ExpressionType.PreIncrementAssign: case ExpressionType.PreDecrementAssign: case ExpressionType.PostIncrementAssign: case ExpressionType.PostDecrementAssign:
                    bool post = u.NodeType is ExpressionType.PostIncrementAssign or ExpressionType.PostDecrementAssign;
                    ExpressionType step = u.NodeType is ExpressionType.PreIncrementAssign or ExpressionType.PostIncrementAssign ? ExpressionType.Increment : ExpressionType.Decrement;
                    Expression target = Once(u.Operand);
                    Emit(target);
                    ParameterExpression was = Kept(t);
                    Assign(target, new UnaryExpression(step, was, u.Type, u.Method), !post);
                    if (post) Load(was);
                    return;
            }
            Type bare = Expression.Bare(t);
            Emit(u.Operand);
            if (bare == t || u.Method != null && u.Method.GetParameters()[0].ParameterType == t) { Operate(u, t); return; }
            Lift(t, u.Type, () => Operate(u, bare));
        }

        /// <summary>Does <paramref name="work"/> with the value on the stack, unless it is nothing.</summary>
        void Lift(Type from, Type to, Func<Type> work)
        {
            Label missing = _il.DefineLabel(), end = _il.DefineLabel();
            LocalBuilder result = _il.DeclareLocal(to);
            Box(from);
            ParameterExpression boxed = Kept(typeof(object));
            Load(boxed); _il.Emit(OpCodes.Brfalse, missing);
            Load(boxed); Unbox(Expression.Bare(from));
            Type made = work();
            if (made != to) { Box(made); Unbox(to); }
            _il.Emit(OpCodes.Stloc, result);
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(missing);
            Default(to);
            _il.Emit(OpCodes.Stloc, result);
            _il.MarkLabel(end);
            _il.Emit(OpCodes.Ldloc, result);
        }

        Type Operate(UnaryExpression u, Type type)
        {
            if (u.Method != null) { _il.Emit(OpCodes.Call, u.Method); return u.Method.ReturnType; }
            Type t = Types.Plain(type);
            switch (u.NodeType)
            {
                case ExpressionType.Negate: _il.Emit(OpCodes.Neg); Narrow(t, false); break;
                case ExpressionType.NegateChecked:
                    if (!Types.IsInteger(t)) { _il.Emit(OpCodes.Neg); break; }
                    ParameterExpression v = Kept(type);
                    Constant(System.Convert.ChangeType(0, t), t);
                    Load(v);
                    _il.Emit(OpCodes.Sub_Ovf);
                    Narrow(t, true);
                    break;
                case ExpressionType.UnaryPlus: break;
                case ExpressionType.Not: case ExpressionType.OnesComplement: if (t == typeof(bool)) Not(); else { _il.Emit(OpCodes.Not); Narrow(t, false); } break;
                case ExpressionType.IsTrue: break;
                case ExpressionType.IsFalse: Not(); break;
                case ExpressionType.Increment: case ExpressionType.Decrement:
                    Constant(System.Convert.ChangeType(1, t), t);
                    _il.Emit(u.NodeType == ExpressionType.Increment ? OpCodes.Add : OpCodes.Sub);
                    Narrow(t, false);
                    break;
                default: throw new NotSupportedException("System.Linq.Expressions: " + u.NodeType + " cannot be compiled on RustCLR.");
            }
            return type;
        }

        // -- conversions ---------------------------------------------------------

        void ConvertBy(UnaryExpression u)
        {
            Type from = u.Operand.Type, to = u.Type;
            Emit(u.Operand);
            if (u.Method == null) { Convert(from, to, u.NodeType == ExpressionType.ConvertChecked); return; }
            Func<Type> work = () =>
            {
                Type target = Expression.Bare(to);
                if (u.Method.DeclaringType != typeof(Ops)) { _il.Emit(OpCodes.Call, u.Method); return u.Method.ReturnType; }
                Box(Expression.Bare(from));
                TypeOf(target);
                _il.Emit(OpCodes.Call, u.Method);
                Unbox(target);
                return target;
            };
            if (Expression.Bare(from) != from && to != Expression.Bare(to) && u.Method.GetParameters()[0].ParameterType != from) { Lift(from, to, work); return; }
            if (Expression.Bare(from) != from && u.Method.GetParameters()[0].ParameterType != from) { Box(from); _il.Emit(OpCodes.Call, Ops.Named("Valued")); Unbox(Expression.Bare(from)); }
            Type made = work();
            if (made != to) Convert(made, to, false);
        }

        void Convert(Type from, Type to, bool strict)
        {
            if (from == to) return;
            if (to == typeof(void)) { _il.Emit(OpCodes.Pop); return; }
            Type f = Expression.Bare(from), t = Expression.Bare(to);
            if (!from.IsValueType) { _il.Emit(to.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, to); return; }
            if (!to.IsValueType) { Box(from); return; }
            if (f != from && t != to) { Lift(from, to, () => { Number(f, t, strict); return t; }); return; }
            if (f != from) { Box(from); _il.Emit(OpCodes.Call, Ops.Named("Valued")); Unbox(f); }
            Number(f, t, strict);
            if (t != to) { Box(t); Unbox(to); }
        }

        void Number(Type from, Type to, bool strict)
        {
            Type f = Types.Plain(from), t = Types.Plain(to);
            if (f == t || !Types.IsPlain(f) || !Types.IsPlain(t)) return;
            bool un = Types.IsUnsigned(f);
            if (t == typeof(double) || t == typeof(float))
            {
                if (un) _il.Emit(OpCodes.Conv_R_Un);
                _il.Emit(t == typeof(double) ? OpCodes.Conv_R8 : OpCodes.Conv_R4);
                return;
            }
            OpCode op;
            if (t == typeof(int)) op = !strict ? OpCodes.Conv_I4 : un ? OpCodes.Conv_Ovf_I4_Un : OpCodes.Conv_Ovf_I4;
            else if (t == typeof(uint)) op = !strict ? OpCodes.Conv_U4 : un ? OpCodes.Conv_Ovf_U4_Un : OpCodes.Conv_Ovf_U4;
            else if (t == typeof(long)) op = !strict ? (un ? OpCodes.Conv_U8 : OpCodes.Conv_I8) : un ? OpCodes.Conv_Ovf_I8_Un : OpCodes.Conv_Ovf_I8;
            else if (t == typeof(ulong)) op = !strict ? (un || f == typeof(double) || f == typeof(float) ? OpCodes.Conv_U8 : OpCodes.Conv_I8) : un ? OpCodes.Conv_Ovf_U8_Un : OpCodes.Conv_Ovf_U8;
            else if (t == typeof(short)) op = !strict ? OpCodes.Conv_I2 : un ? OpCodes.Conv_Ovf_I2_Un : OpCodes.Conv_Ovf_I2;
            else if (t == typeof(sbyte)) op = !strict ? OpCodes.Conv_I1 : un ? OpCodes.Conv_Ovf_I1_Un : OpCodes.Conv_Ovf_I1;
            else if (t == typeof(byte)) op = !strict ? OpCodes.Conv_U1 : un ? OpCodes.Conv_Ovf_U1_Un : OpCodes.Conv_Ovf_U1;
            else if (t == typeof(ushort) || t == typeof(char)) op = !strict ? OpCodes.Conv_U2 : un ? OpCodes.Conv_Ovf_U2_Un : OpCodes.Conv_Ovf_U2;
            else return;
            _il.Emit(op);
        }

        // -- flow ----------------------------------------------------------------

        (Label At, LocalBuilder Value) Of(LabelTarget target)
        {
            if (!_labels.TryGetValue(target, out var label)) _labels[target] = label = (_il.DefineLabel(), target.Type == typeof(void) ? null : _il.DeclareLocal(target.Type));
            return label;
        }

        void LabelHere(LabelExpression l)
        {
            var label = Of(l.Target);
            if (l.DefaultValue != null) { Emit(l.DefaultValue); if (label.Value != null) _il.Emit(OpCodes.Stloc, label.Value); else if (l.DefaultValue.Type != typeof(void)) _il.Emit(OpCodes.Pop); }
            _il.MarkLabel(label.At);
            if (label.Value != null) _il.Emit(OpCodes.Ldloc, label.Value);
        }

        void Goto(GotoExpression g)
        {
            var label = Of(g.Target);
            if (g.Value != null) { Emit(g.Value); if (label.Value != null) _il.Emit(OpCodes.Stloc, label.Value); else if (g.Value.Type != typeof(void)) _il.Emit(OpCodes.Pop); }
            _il.Emit(_tries > (_scan.TryDepth.TryGetValue(g.Target, out int depth) ? depth : 0) ? OpCodes.Leave : OpCodes.Br, label.At);
            Default(g.Type);
        }

        void Loop(LoopExpression l)
        {
            Label again = l.ContinueLabel != null ? Of(l.ContinueLabel).At : _il.DefineLabel();
            _il.MarkLabel(again);
            Void(l.Body);
            _il.Emit(OpCodes.Br, again);
            if (l.BreakLabel == null) return;
            var end = Of(l.BreakLabel);
            _il.MarkLabel(end.At);
            if (end.Value != null) _il.Emit(OpCodes.Ldloc, end.Value);
        }

        void Switch(SwitchExpression s)
        {
            Emit(s.SwitchValue);
            ParameterExpression value = Kept(s.SwitchValue.Type);
            Label end = _il.DefineLabel();
            LocalBuilder result = s.Type == typeof(void) ? null : _il.DeclareLocal(s.Type);
            var bodies = new Label[s.Cases.Count];
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i] = _il.DefineLabel();
                foreach (Expression test in s.Cases[i].TestValues)
                {
                    Emit(s.Comparison != null ? Expression.Call(s.Comparison, value, test) : Expression.Equal(value, test));
                    _il.Emit(OpCodes.Brtrue, bodies[i]);
                }
            }
            Give(s.DefaultBody);
            for (int i = 0; i < bodies.Length; i++) { _il.MarkLabel(bodies[i]); Give(s.Cases[i].Body); }
            _il.MarkLabel(end);
            if (result != null) _il.Emit(OpCodes.Ldloc, result);

            void Give(Expression body)
            {
                if (result == null) { if (body != null) Void(body); }
                else { if (body != null) Emit(body); else Default(s.Type); _il.Emit(OpCodes.Stloc, result); }
                _il.Emit(OpCodes.Br, end);
            }
        }

        void Try(TryExpression t)
        {
            LocalBuilder result = t.Type == typeof(void) ? null : _il.DeclareLocal(t.Type);
            _tries++;
            _il.BeginExceptionBlock();
            // A finally around the catches is a block of its own.
            bool both = t.Handlers.Count > 0 && (t.Finally ?? t.Fault) != null;
            if (both) _il.BeginExceptionBlock();
            Give(t.Body);
            foreach (CatchBlock c in t.Handlers)
            {
                if (c.Filter != null)
                {
                    _il.BeginExceptFilterBlock();
                    Label no = _il.DefineLabel(), done = _il.DefineLabel();
                    _il.Emit(OpCodes.Isinst, c.Test);
                    ParameterExpression raised = Kept(typeof(object));
                    Load(raised);
                    _il.Emit(OpCodes.Brfalse, no);
                    if (c.Variable != null) Declare(c.Variable, () => { Load(raised); Unbox(c.Test); });
                    Emit(c.Filter);
                    _il.Emit(OpCodes.Br, done);
                    _il.MarkLabel(no);
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.MarkLabel(done);
                    _il.BeginCatchBlock(null);
                    _il.Emit(OpCodes.Pop);
                }
                else
                {
                    _il.BeginCatchBlock(c.Test);
                    if (c.Variable == null) _il.Emit(OpCodes.Pop);
                    else { ParameterExpression raised = Kept(c.Test); Declare(c.Variable, () => Load(raised)); }
                }
                Give(c.Body);
            }
            if (both) _il.EndExceptionBlock();
            if (t.Finally != null) { _il.BeginFinallyBlock(); Void(t.Finally); }
            else if (t.Fault != null) { _il.BeginFaultBlock(); Void(t.Fault); }
            _il.EndExceptionBlock();
            _tries--;
            if (result != null) _il.Emit(OpCodes.Ldloc, result);

            void Give(Expression body)
            {
                if (result == null) { Void(body); return; }
                Emit(body);
                if (body.Type == typeof(void)) Default(t.Type);
                _il.Emit(OpCodes.Stloc, result);
            }
        }
    }
}
