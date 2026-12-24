// What makes the nodes: the static half of Expression, with the checks a
// caller relies on.

using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;

namespace System.Linq.Expressions
{
    public abstract partial class Expression
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static ReadOnlyCollection<T> Frozen<T>(IEnumerable<T> items) =>
            items as ReadOnlyCollection<T> ?? new ReadOnlyCollection<T>(items == null ? new List<T>() : new List<T>(items));

        static T Need<T>(T value, string name) where T : class => value ?? throw new ArgumentNullException(name);

        internal static Type Bare(Type t) => Nullable.GetUnderlyingType(t) ?? t;
        internal static Type Lifted(Type t) => t.IsValueType && Nullable.GetUnderlyingType(t) == null && t != typeof(void) ? typeof(Nullable<>).MakeGenericType(t) : t;

        internal static bool Assignable(Type to, Type from) => to == from || !to.IsValueType && !from.IsValueType && to.IsAssignableFrom(from);

        // -- leaves ------------------------------------------------------------

        public static ConstantExpression Constant(object value) => new ConstantExpression(value, value == null ? typeof(object) : value.GetType());
        public static ConstantExpression Constant(object value, Type type)
        {
            Need(type, nameof(type));
            if (value == null ? type.IsValueType && Nullable.GetUnderlyingType(type) == null : !type.IsInstanceOfType(value) && Bare(type) != value.GetType()) throw new ArgumentException("Argument types do not match");
            return new ConstantExpression(value, type);
        }
        public static ParameterExpression Parameter(Type type) => Parameter(type, null);
        public static ParameterExpression Parameter(Type type, string name)
        {
            Need(type, nameof(type));
            if (type == typeof(void)) throw new ArgumentException("Argument type cannot be System.Void.", nameof(type));
            return type.IsByRef ? new ParameterExpression(type.GetElementType(), name, true) : new ParameterExpression(type, name, false);
        }
        public static ParameterExpression Variable(Type type) => Parameter(type, null);
        public static ParameterExpression Variable(Type type, string name) => Parameter(type, name);
        public static DefaultExpression Default(Type type) => new DefaultExpression(Need(type, nameof(type)));
        public static DefaultExpression Empty() => new DefaultExpression(typeof(void));

        // -- members -----------------------------------------------------------

        public static MemberExpression Field(Expression expression, FieldInfo field) => new MemberExpression(Need(field, nameof(field)).IsStatic ? null : expression, field, field.FieldType);
        public static MemberExpression Field(Expression expression, string fieldName)
        {
            FieldInfo f = FieldOf(Need(expression, nameof(expression)).Type, fieldName);
            return f == null ? throw new ArgumentException("Instance field '" + fieldName + "' is not defined for type '" + expression.Type + "'") : Field(expression, f);
        }
        public static MemberExpression Field(Expression expression, Type type, string fieldName) =>
            Field(expression, type.GetField(fieldName, Any) ?? throw new ArgumentException("Field '" + type + "." + fieldName + "' is not defined for type '" + type + "'"));
        public static MemberExpression Property(Expression expression, PropertyInfo property)
        {
            MethodInfo get = Need(property, nameof(property)).GetGetMethod(true) ?? property.GetSetMethod(true);
            return new MemberExpression(get != null && get.IsStatic ? null : expression, property, property.PropertyType);
        }
        public static MemberExpression Property(Expression expression, string propertyName)
        {
            PropertyInfo p = PropertyOf(Need(expression, nameof(expression)).Type, propertyName);
            return p == null ? throw new ArgumentException("Instance property '" + propertyName + "' is not defined for type '" + expression.Type + "'") : Property(expression, p);
        }
        public static MemberExpression Property(Expression expression, Type type, string propertyName) =>
            Property(expression, type.GetProperty(propertyName, Any) ?? throw new ArgumentException("Property '" + propertyName + "' is not defined for type '" + type + "'"));
        public static MemberExpression Property(Expression expression, MethodInfo propertyAccessor)
        {
            Type owner = Need(propertyAccessor, nameof(propertyAccessor)).DeclaringType;
            string name = propertyAccessor.Name.Substring(4);
            return Property(expression, owner.GetProperty(name, Any) ?? throw new ArgumentException("The method '" + owner + "." + propertyAccessor.Name + "' is not a property accessor", nameof(propertyAccessor)));
        }
        public static IndexExpression Property(Expression instance, PropertyInfo indexer, params Expression[] arguments) => new IndexExpression(instance, indexer, Frozen(arguments));
        public static IndexExpression Property(Expression instance, PropertyInfo indexer, IEnumerable<Expression> arguments) => new IndexExpression(instance, indexer, Frozen(arguments));
        public static IndexExpression Property(Expression instance, string propertyName, params Expression[] arguments) =>
            new IndexExpression(instance, PropertyOf(instance.Type, propertyName) ?? throw new ArgumentException("Instance property '" + propertyName + "' is not defined for type '" + instance.Type + "'"), Frozen(arguments));
        public static MemberExpression PropertyOrField(Expression expression, string propertyOrFieldName)
        {
            PropertyInfo p = PropertyOf(Need(expression, nameof(expression)).Type, propertyOrFieldName);
            if (p != null) return Property(expression, p);
            FieldInfo f = FieldOf(expression.Type, propertyOrFieldName);
            return f != null ? Field(expression, f) : throw new ArgumentException("'" + propertyOrFieldName + "' is not a member of type '" + expression.Type + "'");
        }
        public static MemberExpression MakeMemberAccess(Expression expression, MemberInfo member) => member switch
        {
            FieldInfo f => Field(expression, f),
            PropertyInfo p => Property(expression, p),
            _ => throw new ArgumentException("Member '" + member + "' not field or property"),
        };

        static PropertyInfo PropertyOf(Type t, string name) => Look(t, name, (x, n) => x.GetProperty(n, Any), x => x.GetProperties(Any));
        static FieldInfo FieldOf(Type t, string name) => Look(t, name, (x, n) => x.GetField(n, Any), x => x.GetFields(Any));

        /// <summary>By its name, then whatever the case, then in the interfaces of an interface.</summary>
        static T Look<T>(Type t, string name, Func<Type, string, T> exactly, Func<Type, T[]> all) where T : MemberInfo
        {
            T found = exactly(t, name);
            if (found != null) return found;
            foreach (T m in all(t)) if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return m;
            if (t.IsInterface) foreach (Type i in t.GetInterfaces()) if ((found = exactly(i, name)) != null) return found;
            return null;
        }

        // -- calls -------------------------------------------------------------

        public static MethodCallExpression Call(MethodInfo method, params Expression[] arguments) => Call(null, method, arguments);
        public static MethodCallExpression Call(MethodInfo method, IEnumerable<Expression> arguments) => Call(null, method, arguments);
        public static MethodCallExpression Call(MethodInfo method, Expression arg0) => Call(null, method, new[] { arg0 });
        public static MethodCallExpression Call(MethodInfo method, Expression arg0, Expression arg1) => Call(null, method, new[] { arg0, arg1 });
        public static MethodCallExpression Call(MethodInfo method, Expression arg0, Expression arg1, Expression arg2) => Call(null, method, new[] { arg0, arg1, arg2 });
        public static MethodCallExpression Call(MethodInfo method, Expression arg0, Expression arg1, Expression arg2, Expression arg3) => Call(null, method, new[] { arg0, arg1, arg2, arg3 });
        public static MethodCallExpression Call(MethodInfo method, Expression arg0, Expression arg1, Expression arg2, Expression arg3, Expression arg4) => Call(null, method, new[] { arg0, arg1, arg2, arg3, arg4 });
        public static MethodCallExpression Call(Expression instance, MethodInfo method) => Call(instance, method, (IEnumerable<Expression>)null);
        public static MethodCallExpression Call(Expression instance, MethodInfo method, Expression arg0, Expression arg1) => Call(instance, method, new[] { arg0, arg1 });
        public static MethodCallExpression Call(Expression instance, MethodInfo method, Expression arg0, Expression arg1, Expression arg2) => Call(instance, method, new[] { arg0, arg1, arg2 });
        public static MethodCallExpression Call(Expression instance, MethodInfo method, params Expression[] arguments) => Call(instance, method, (IEnumerable<Expression>)arguments);
        public static MethodCallExpression Call(Expression instance, MethodInfo method, IEnumerable<Expression> arguments)
        {
            Need(method, nameof(method));
            if (method.IsStatic && instance != null) throw new ArgumentException("Static method requires null instance, non-static method requires non-null instance.", nameof(instance));
            return new MethodCallExpression(instance, method, Fitted(method.GetParameters(), arguments, "Incorrect number of arguments supplied for call to method '" + method + "'", method));
        }
        public static MethodCallExpression Call(Expression instance, string methodName, Type[] typeArguments, params Expression[] arguments) =>
            Call(instance, Named(Need(instance, nameof(instance)).Type, methodName, typeArguments, arguments, BindingFlags.Instance), arguments);
        public static MethodCallExpression Call(Type type, string methodName, Type[] typeArguments, params Expression[] arguments) =>
            Call(null, Named(Need(type, nameof(type)), methodName, typeArguments, arguments, BindingFlags.Static), arguments);

        static MethodInfo Named(Type type, string name, Type[] typeArguments, Expression[] arguments, BindingFlags kind)
        {
            arguments ??= new Expression[0];
            foreach (MethodInfo m in type.GetMethods(kind | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy))
            {
                if (!string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                MethodInfo made = m;
                if (typeArguments != null && typeArguments.Length > 0)
                {
                    if (!m.IsGenericMethodDefinition || m.GetGenericArguments().Length != typeArguments.Length) continue;
                    made = m.MakeGenericMethod(typeArguments);
                }
                else if (m.IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = made.GetParameters();
                bool fits = ps.Length == arguments.Length;
                for (int i = 0; fits && i < ps.Length; i++) fits = Assignable(ps[i].ParameterType, arguments[i].Type);
                if (fits) return made;
            }
            var types = new Type[arguments.Length];
            for (int i = 0; i < types.Length; i++) types[i] = arguments[i].Type;
            return (typeArguments == null || typeArguments.Length == 0 ? type.GetMethod(name, kind | BindingFlags.Public, null, types, null) : null)
                ?? throw new InvalidOperationException("No method '" + name + "' on type '" + type + "' is compatible with the supplied arguments.");
        }

        // A lambda given where an expression tree is wanted is the tree.
        static bool Quotes(Type want, Expression given) => typeof(LambdaExpression).IsAssignableFrom(want) && !Assignable(want, given.Type) && want.IsInstanceOfType(given);

        static ReadOnlyCollection<Expression> Quoted(ReadOnlyCollection<Expression> given, int at)
        {
            var all = new List<Expression>(given);
            all[at] = Quote(all[at]);
            return new ReadOnlyCollection<Expression>(all);
        }

        static ReadOnlyCollection<Expression> Fitted(ParameterInfo[] parameters, IEnumerable<Expression> arguments, string complaint, MethodBase of = null)
        {
            ReadOnlyCollection<Expression> given = Frozen(arguments);
            if (given.Count != parameters.Length) throw new ArgumentException(complaint);
            for (int i = 0; i < given.Count; i++)
            {
                Type want = parameters[i].ParameterType;
                if (want.IsByRef) want = want.GetElementType();
                if (Quotes(want, given[i])) given = Quoted(given, i);
                else if (!Assignable(want, given[i].Type) && !want.IsGenericParameter)
                    throw new ArgumentException("Expression of type '" + given[i].Type + "' cannot be used for " + (of is ConstructorInfo ? "constructor " : "") + "parameter of type '" + want + "'" + (of is MethodInfo ? " of method '" + of + "'" : ""), "arg" + i);
            }
            return given;
        }

        public static InvocationExpression Invoke(Expression expression, params Expression[] arguments) => Invoke(expression, (IEnumerable<Expression>)arguments);
        public static InvocationExpression Invoke(Expression expression, IEnumerable<Expression> arguments)
        {
            Type t = Need(expression, nameof(expression)).Type;
            // `Invoke` of a tree held in a variable compiles and calls it.
            Type called = typeof(LambdaExpression).IsAssignableFrom(t) ? t.GetGenericArguments()[0] : t;
            if (!typeof(Delegate).IsAssignableFrom(called)) throw new ArgumentException("Expression of type '" + t + "' cannot be invoked", nameof(expression));
            Type result = expression is LambdaExpression l ? l.ReturnType : ReturnOf(called, null);
            ParameterInfo[] parameters = called.GetMethod("Invoke").GetParameters();
            return new InvocationExpression(expression, Fitted(parameters, arguments, "Incorrect number of arguments supplied for lambda invocation"), result);
        }

        public static NewExpression New(ConstructorInfo constructor) => New(constructor, (IEnumerable<Expression>)null);
        public static NewExpression New(ConstructorInfo constructor, params Expression[] arguments) => New(constructor, (IEnumerable<Expression>)arguments);
        public static NewExpression New(ConstructorInfo constructor, IEnumerable<Expression> arguments) =>
            new NewExpression(Need(constructor, nameof(constructor)).DeclaringType, constructor, Fitted(constructor.GetParameters(), arguments, "Incorrect number of arguments for constructor", constructor), null);
        public static NewExpression New(ConstructorInfo constructor, IEnumerable<Expression> arguments, params MemberInfo[] members) => New(constructor, arguments, (IEnumerable<MemberInfo>)members);
        public static NewExpression New(ConstructorInfo constructor, IEnumerable<Expression> arguments, IEnumerable<MemberInfo> members) =>
            new NewExpression(Need(constructor, nameof(constructor)).DeclaringType, constructor, Fitted(constructor.GetParameters(), arguments, "Incorrect number of arguments for constructor", constructor), Frozen(members == null ? null : Array.ConvertAll(new List<MemberInfo>(members).ToArray(), OfAccessor)));
        public static NewExpression New(Type type)
        {
            if (Need(type, nameof(type)).IsValueType) return new NewExpression(type, null, Frozen<Expression>(null), null);
            ConstructorInfo c = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[0], null);
            return c == null ? throw new ArgumentException("Type '" + type + "' does not have a default constructor", nameof(type)) : New(c);
        }

        public static NewArrayExpression NewArrayInit(Type type, params Expression[] initializers) => NewArrayInit(type, (IEnumerable<Expression>)initializers);
        public static NewArrayExpression NewArrayInit(Type type, IEnumerable<Expression> initializers)
        {
            ReadOnlyCollection<Expression> items = Frozen(initializers);
            for (int i = 0; i < items.Count; i++)
            {
                if (Quotes(Need(type, nameof(type)), items[i])) items = Quoted(items, i);
                else if (!Assignable(type, items[i].Type)) throw new InvalidOperationException("An expression of type '" + items[i].Type + "' cannot be used to initialize an array of type '" + type + "'");
            }
            return new NewArrayExpression(ExpressionType.NewArrayInit, Need(type, nameof(type)).MakeArrayType(), items);
        }
        public static NewArrayExpression NewArrayBounds(Type type, params Expression[] bounds) => NewArrayBounds(type, (IEnumerable<Expression>)bounds);
        public static NewArrayExpression NewArrayBounds(Type type, IEnumerable<Expression> bounds)
        {
            ReadOnlyCollection<Expression> b = Frozen(bounds);
            return new NewArrayExpression(ExpressionType.NewArrayBounds, b.Count == 1 ? type.MakeArrayType() : type.MakeArrayType(b.Count), b);
        }

        public static ElementInit ElementInit(MethodInfo addMethod, params Expression[] arguments) => ElementInit(addMethod, (IEnumerable<Expression>)arguments);
        public static ElementInit ElementInit(MethodInfo addMethod, IEnumerable<Expression> arguments) => new ElementInit(addMethod, Fitted(addMethod.GetParameters(), arguments, "Incorrect number of arguments supplied for call to method '" + addMethod + "'", addMethod));
        public static ListInitExpression ListInit(NewExpression newExpression, params ElementInit[] initializers) => new ListInitExpression(newExpression, Frozen(initializers));
        public static ListInitExpression ListInit(NewExpression newExpression, IEnumerable<ElementInit> initializers) => new ListInitExpression(newExpression, Frozen(initializers));
        public static ListInitExpression ListInit(NewExpression newExpression, params Expression[] initializers) => ListInit(newExpression, (IEnumerable<Expression>)initializers);
        public static ListInitExpression ListInit(NewExpression newExpression, IEnumerable<Expression> initializers)
        {
            var made = new List<ElementInit>();
            foreach (Expression e in initializers) made.Add(ElementInit(Named(newExpression.Type, "Add", null, new[] { e }, BindingFlags.Instance), e));
            return ListInit(newExpression, made);
        }
        public static ListInitExpression ListInit(NewExpression newExpression, MethodInfo addMethod, params Expression[] initializers) => ListInit(newExpression, addMethod, (IEnumerable<Expression>)initializers);
        public static ListInitExpression ListInit(NewExpression newExpression, MethodInfo addMethod, IEnumerable<Expression> initializers)
        {
            var made = new List<ElementInit>();
            foreach (Expression e in initializers) made.Add(ElementInit(addMethod, e));
            return ListInit(newExpression, made);
        }

        public static MemberAssignment Bind(MemberInfo member, Expression expression) => new MemberAssignment(OfAccessor(member), Need(expression, nameof(expression)));
        public static MemberAssignment Bind(MethodInfo propertyAccessor, Expression expression) => new MemberAssignment(OfAccessor(propertyAccessor), Need(expression, nameof(expression)));
        public static MemberListBinding ListBind(MemberInfo member, params ElementInit[] initializers) => new MemberListBinding(OfAccessor(member), Frozen(initializers));
        public static MemberListBinding ListBind(MethodInfo propertyAccessor, params ElementInit[] initializers) => new MemberListBinding(OfAccessor(propertyAccessor), Frozen(initializers));
        public static MemberListBinding ListBind(MemberInfo member, IEnumerable<ElementInit> initializers) => new MemberListBinding(OfAccessor(member), Frozen(initializers));
        public static MemberListBinding ListBind(MethodInfo propertyAccessor, IEnumerable<ElementInit> initializers) => new MemberListBinding(OfAccessor(propertyAccessor), Frozen(initializers));
        public static MemberMemberBinding MemberBind(MemberInfo member, params MemberBinding[] bindings) => new MemberMemberBinding(OfAccessor(member), Frozen(bindings));
        public static MemberMemberBinding MemberBind(MethodInfo propertyAccessor, params MemberBinding[] bindings) => new MemberMemberBinding(OfAccessor(propertyAccessor), Frozen(bindings));
        public static MemberMemberBinding MemberBind(MemberInfo member, IEnumerable<MemberBinding> bindings) => new MemberMemberBinding(OfAccessor(member), Frozen(bindings));
        public static MemberMemberBinding MemberBind(MethodInfo propertyAccessor, IEnumerable<MemberBinding> bindings) => new MemberMemberBinding(OfAccessor(propertyAccessor), Frozen(bindings));
        static MemberInfo OfAccessor(MemberInfo member) => member is MethodInfo m ? m.DeclaringType.GetProperty(m.Name.Substring(4), Any) : member;
        public static MemberInitExpression MemberInit(NewExpression newExpression, params MemberBinding[] bindings) => new MemberInitExpression(newExpression, Frozen(bindings));
        public static MemberInitExpression MemberInit(NewExpression newExpression, IEnumerable<MemberBinding> bindings) => new MemberInitExpression(newExpression, Frozen(bindings));

        // -- lambdas -----------------------------------------------------------

        /// <summary>What a delegate of this type returns.</summary>
        internal static Type ReturnOf(Type delegateType, Expression body)
        {
            if (delegateType.IsGenericType)
            {
                string open = delegateType.GetGenericTypeDefinition().FullName ?? "";
                if (open.StartsWith("System.Func`")) { Type[] a = delegateType.GetGenericArguments(); return a[a.Length - 1]; }
                if (open.StartsWith("System.Action`")) return typeof(void);
                if (open == "System.Predicate`1") return typeof(bool);
                if (open == "System.Comparison`1") return typeof(int);
                if (open == "System.Converter`2") return delegateType.GetGenericArguments()[1];
            }
            if (delegateType == typeof(Action)) return typeof(void);
            MethodInfo invoke = delegateType.GetMethod("Invoke");
            return invoke != null ? invoke.ReturnType : body == null ? typeof(object) : body.Type;
        }

        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, params ParameterExpression[] parameters) => Lambda<TDelegate>(body, null, false, parameters);
        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, IEnumerable<ParameterExpression> parameters) => Lambda<TDelegate>(body, null, false, parameters);
        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, bool tailCall, params ParameterExpression[] parameters) => Lambda<TDelegate>(body, null, tailCall, parameters);
        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, bool tailCall, IEnumerable<ParameterExpression> parameters) => Lambda<TDelegate>(body, null, tailCall, parameters);
        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, string name, IEnumerable<ParameterExpression> parameters) => Lambda<TDelegate>(body, name, false, parameters);
        public static Expression<TDelegate> Lambda<TDelegate>(Expression body, string name, bool tailCall, IEnumerable<ParameterExpression> parameters)
        {
            Type result = ReturnOf(typeof(TDelegate), Need(body, nameof(body)));
            return new Expression<TDelegate>(name, Returned(body, result), Frozen(parameters), result);
        }

        static Expression Returned(Expression body, Type result)
        {
            if (result == typeof(void) || Assignable(result, body.Type)) return body;
            if (typeof(LambdaExpression).IsAssignableFrom(result) && body is LambdaExpression) return Quote(body);
            throw new ArgumentException("Expression of type '" + body.Type + "' cannot be used for return type '" + result + "'");
        }

        public static LambdaExpression Lambda(Expression body, params ParameterExpression[] parameters) => Lambda(body, null, false, parameters);
        public static LambdaExpression Lambda(Expression body, IEnumerable<ParameterExpression> parameters) => Lambda(body, null, false, parameters);
        public static LambdaExpression Lambda(Expression body, bool tailCall, params ParameterExpression[] parameters) => Lambda(body, null, tailCall, parameters);
        public static LambdaExpression Lambda(Expression body, bool tailCall, IEnumerable<ParameterExpression> parameters) => Lambda(body, null, tailCall, parameters);
        public static LambdaExpression Lambda(Expression body, string name, IEnumerable<ParameterExpression> parameters) => Lambda(body, name, false, parameters);
        public static LambdaExpression Lambda(Expression body, string name, bool tailCall, IEnumerable<ParameterExpression> parameters)
        {
            ReadOnlyCollection<ParameterExpression> ps = Frozen(parameters);
            var types = new Type[ps.Count + 1];
            for (int i = 0; i < ps.Count; i++) types[i] = ps[i].Type;
            types[ps.Count] = Need(body, nameof(body)).Type;
            return Lambda(GetDelegateType(types), body, name, tailCall, ps);
        }
        public static LambdaExpression Lambda(Type delegateType, Expression body, params ParameterExpression[] parameters) => Lambda(delegateType, body, null, false, parameters);
        public static LambdaExpression Lambda(Type delegateType, Expression body, IEnumerable<ParameterExpression> parameters) => Lambda(delegateType, body, null, false, parameters);
        public static LambdaExpression Lambda(Type delegateType, Expression body, bool tailCall, params ParameterExpression[] parameters) => Lambda(delegateType, body, null, tailCall, parameters);
        public static LambdaExpression Lambda(Type delegateType, Expression body, bool tailCall, IEnumerable<ParameterExpression> parameters) => Lambda(delegateType, body, null, tailCall, parameters);
        public static LambdaExpression Lambda(Type delegateType, Expression body, string name, IEnumerable<ParameterExpression> parameters) => Lambda(delegateType, body, name, false, parameters);
        public static LambdaExpression Lambda(Type delegateType, Expression body, string name, bool tailCall, IEnumerable<ParameterExpression> parameters)
        {
            Type result = ReturnOf(Need(delegateType, nameof(delegateType)), Need(body, nameof(body)));
            body = Returned(body, result);
            ReadOnlyCollection<ParameterExpression> ps = Frozen(parameters);
            // An `Expression<Func<...>>` where the type can be made, which is
            // what a caller's cast asks for.
            ConstructorInfo made = typeof(Expression<>).MakeGenericType(delegateType).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(string), typeof(Expression), typeof(ReadOnlyCollection<ParameterExpression>), typeof(Type) }, null);
            return made != null ? (LambdaExpression)made.Invoke(new object[] { name, body, ps, result }) : new AnyLambda(delegateType, name, body, ps, result);
        }

        static readonly Type[] Funcs = { typeof(Func<>), typeof(Func<,>), typeof(Func<,,>), typeof(Func<,,,>), typeof(Func<,,,,>), typeof(Func<,,,,,>), typeof(Func<,,,,,,>), typeof(Func<,,,,,,,>), typeof(Func<,,,,,,,,>) };
        static readonly Type[] Actions = { null, typeof(Action<>), typeof(Action<,>), typeof(Action<,,>), typeof(Action<,,,>), typeof(Action<,,,,>), typeof(Action<,,,,,>), typeof(Action<,,,,,,>), typeof(Action<,,,,,,,>) };

        public static Type GetFuncType(params Type[] typeArgs) => TryGetFuncType(typeArgs, out Type t) ? t : throw new ArgumentException("An incorrect number of type args were specified for the declaration of a Func type.");
        public static bool TryGetFuncType(Type[] typeArgs, out Type funcType)
        {
            funcType = typeArgs.Length >= 1 && typeArgs.Length <= Funcs.Length ? Funcs[typeArgs.Length - 1].MakeGenericType(typeArgs) : null;
            return funcType != null;
        }
        public static Type GetActionType(params Type[] typeArgs) => TryGetActionType(typeArgs, out Type t) ? t : throw new ArgumentException("An incorrect number of type args were specified for the declaration of an Action type.");
        public static bool TryGetActionType(Type[] typeArgs, out Type actionType)
        {
            actionType = typeArgs.Length == 0 ? typeof(Action) : typeArgs.Length < Actions.Length ? Actions[typeArgs.Length].MakeGenericType(typeArgs) : null;
            return actionType != null;
        }
        public static Type GetDelegateType(params Type[] typeArgs)
        {
            if (typeArgs[typeArgs.Length - 1] != typeof(void)) return GetFuncType(typeArgs);
            var ps = new Type[typeArgs.Length - 1];
            Array.Copy(typeArgs, ps, ps.Length);
            return GetActionType(ps);
        }

        // -- one operand -------------------------------------------------------

        public static UnaryExpression MakeUnary(ExpressionType unaryType, Expression operand, Type type) => MakeUnary(unaryType, operand, type, null);
        public static UnaryExpression MakeUnary(ExpressionType unaryType, Expression operand, Type type, MethodInfo method) => unaryType switch
        {
            ExpressionType.Convert => Convert(operand, type, method),
            ExpressionType.ConvertChecked => ConvertChecked(operand, type, method),
            ExpressionType.TypeAs => TypeAs(operand, type),
            ExpressionType.Unbox => Unbox(operand, type),
            ExpressionType.Throw => Throw(operand, type),
            ExpressionType.Quote => Quote(operand),
            ExpressionType.ArrayLength => ArrayLength(operand),
            _ => One(unaryType, operand, method),
        };

        static UnaryExpression One(ExpressionType node, Expression operand, MethodInfo method)
        {
            Type t = Need(operand, "expression").Type, bare = Bare(t);
            if (method == null && !Types.IsNumber(bare) && !(bare == typeof(bool) && (node == ExpressionType.Not || node == ExpressionType.IsTrue || node == ExpressionType.IsFalse || node == ExpressionType.OnesComplement)) && !bare.IsEnum)
            {
                string name = node switch
                {
                    ExpressionType.Negate or ExpressionType.NegateChecked => "op_UnaryNegation", ExpressionType.UnaryPlus => "op_UnaryPlus", ExpressionType.Not => "op_LogicalNot",
                    ExpressionType.OnesComplement => "op_OnesComplement", ExpressionType.Increment or ExpressionType.PreIncrementAssign or ExpressionType.PostIncrementAssign => "op_Increment",
                    ExpressionType.Decrement or ExpressionType.PreDecrementAssign or ExpressionType.PostDecrementAssign => "op_Decrement", ExpressionType.IsTrue => "op_True", _ => "op_False",
                };
                method = Types.Operator(bare, name, new[] { bare }) ?? (name == "op_LogicalNot" ? Types.Operator(bare, "op_OnesComplement", new[] { bare }) : null)
                    ?? throw new InvalidOperationException("The unary operator " + node + " is not defined for the type '" + t + "'.");
            }
            Type result = method == null ? t : t == bare ? method.ReturnType : Lifted(method.ReturnType);
            if (node == ExpressionType.IsTrue || node == ExpressionType.IsFalse) result = typeof(bool);
            return new UnaryExpression(node, operand, result, method);
        }

        public static UnaryExpression Negate(Expression expression) => One(ExpressionType.Negate, expression, null);
        public static UnaryExpression Negate(Expression expression, MethodInfo method) => One(ExpressionType.Negate, expression, method);
        public static UnaryExpression NegateChecked(Expression expression) => One(ExpressionType.NegateChecked, expression, null);
        public static UnaryExpression NegateChecked(Expression expression, MethodInfo method) => One(ExpressionType.NegateChecked, expression, method);
        public static UnaryExpression UnaryPlus(Expression expression) => One(ExpressionType.UnaryPlus, expression, null);
        public static UnaryExpression UnaryPlus(Expression expression, MethodInfo method) => One(ExpressionType.UnaryPlus, expression, method);
        public static UnaryExpression Not(Expression expression) => One(ExpressionType.Not, expression, null);
        public static UnaryExpression Not(Expression expression, MethodInfo method) => One(ExpressionType.Not, expression, method);
        public static UnaryExpression OnesComplement(Expression expression) => One(ExpressionType.OnesComplement, expression, null);
        public static UnaryExpression IsTrue(Expression expression) => One(ExpressionType.IsTrue, expression, null);
        public static UnaryExpression IsFalse(Expression expression) => One(ExpressionType.IsFalse, expression, null);
        public static UnaryExpression Increment(Expression expression) => One(ExpressionType.Increment, expression, null);
        public static UnaryExpression Decrement(Expression expression) => One(ExpressionType.Decrement, expression, null);
        public static UnaryExpression PreIncrementAssign(Expression expression) => One(ExpressionType.PreIncrementAssign, expression, null);
        public static UnaryExpression PreDecrementAssign(Expression expression) => One(ExpressionType.PreDecrementAssign, expression, null);
        public static UnaryExpression PostIncrementAssign(Expression expression) => One(ExpressionType.PostIncrementAssign, expression, null);
        public static UnaryExpression PostDecrementAssign(Expression expression) => One(ExpressionType.PostDecrementAssign, expression, null);

        public static UnaryExpression Convert(Expression expression, Type type) => Converted(ExpressionType.Convert, expression, type, null);
        public static UnaryExpression Convert(Expression expression, Type type, MethodInfo method) => Converted(ExpressionType.Convert, expression, type, method);
        public static UnaryExpression ConvertChecked(Expression expression, Type type) => Converted(ExpressionType.ConvertChecked, expression, type, null);
        public static UnaryExpression ConvertChecked(Expression expression, Type type, MethodInfo method) => Converted(ExpressionType.ConvertChecked, expression, type, method);
        static UnaryExpression Converted(ExpressionType node, Expression e, Type to, MethodInfo method)
        {
            Type from = Need(e, "expression").Type;
            Need(to, "type");
            if (method == null && !Types.Builtin(from, to))
                method = Types.Conversion(Bare(from), Bare(to)) ?? throw new InvalidOperationException("No coercion operator is defined between types '" + from + "' and '" + to + "'.");
            return new UnaryExpression(node, e, to, method);
        }
        public static UnaryExpression TypeAs(Expression expression, Type type) => new UnaryExpression(ExpressionType.TypeAs, Need(expression, nameof(expression)), Need(type, nameof(type)), null);
        public static UnaryExpression Unbox(Expression expression, Type type) => new UnaryExpression(ExpressionType.Unbox, Need(expression, nameof(expression)), Need(type, nameof(type)), null);
        public static UnaryExpression Quote(Expression expression) => new UnaryExpression(ExpressionType.Quote, Need(expression, nameof(expression)), expression.GetType(), null);
        public static UnaryExpression ArrayLength(Expression array) => new UnaryExpression(ExpressionType.ArrayLength, Need(array, nameof(array)), typeof(int), null);
        public static UnaryExpression Throw(Expression value) => new UnaryExpression(ExpressionType.Throw, value, typeof(void), null);
        public static UnaryExpression Throw(Expression value, Type type) => new UnaryExpression(ExpressionType.Throw, value, type, null);
        public static UnaryExpression Rethrow() => Throw(null);
        public static UnaryExpression Rethrow(Type type) => Throw(null, type);
        public static TypeBinaryExpression TypeIs(Expression expression, Type type) => new TypeBinaryExpression(ExpressionType.TypeIs, Need(expression, nameof(expression)), Need(type, nameof(type)));
        public static TypeBinaryExpression TypeEqual(Expression expression, Type type) => new TypeBinaryExpression(ExpressionType.TypeEqual, Need(expression, nameof(expression)), Need(type, nameof(type)));

        // -- two operands ------------------------------------------------------

        public static BinaryExpression MakeBinary(ExpressionType binaryType, Expression left, Expression right) => MakeBinary(binaryType, left, right, false, null, null);
        public static BinaryExpression MakeBinary(ExpressionType binaryType, Expression left, Expression right, bool liftToNull, MethodInfo method) => MakeBinary(binaryType, left, right, liftToNull, method, null);
        public static BinaryExpression MakeBinary(ExpressionType binaryType, Expression left, Expression right, bool liftToNull, MethodInfo method, LambdaExpression conversion) => binaryType switch
        {
            ExpressionType.Assign => Assign(left, right),
            ExpressionType.Coalesce => Coalesce(left, right, conversion),
            ExpressionType.ArrayIndex => ArrayIndex(left, right),
            _ => Two(binaryType, left, right, method, liftToNull),
        };

        static BinaryExpression Two(ExpressionType node, Expression left, Expression right, MethodInfo method, bool liftToNull = false)
        {
            Type l = Need(left, nameof(left)).Type, r = Need(right, nameof(right)).Type;
            bool compares = node is ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual;
            bool equality = node is ExpressionType.Equal or ExpressionType.NotEqual;
            Type bareL = Bare(l), bareR = Bare(r);
            if (method == null)
            {
                bool shift = node is ExpressionType.LeftShift or ExpressionType.RightShift or ExpressionType.LeftShiftAssign or ExpressionType.RightShiftAssign;
                bool logical = node is ExpressionType.And or ExpressionType.Or or ExpressionType.ExclusiveOr or ExpressionType.AndAlso or ExpressionType.OrElse or ExpressionType.AndAssign or ExpressionType.OrAssign or ExpressionType.ExclusiveOrAssign;
                bool builtin = l == r && (Types.IsNumber(bareL) && node is not (ExpressionType.AndAlso or ExpressionType.OrElse) || bareL.IsEnum && (compares || logical) || bareL == typeof(bool) && (equality || logical) || bareL == typeof(char) && compares)
                    || shift && Types.IsInteger(bareL) && bareR == typeof(int);
                if (node is ExpressionType.Power or ExpressionType.PowerAssign && l == typeof(double)) { method = typeof(Math).GetMethod("Pow", new[] { typeof(double), typeof(double) }); builtin = true; }
                if (!builtin)
                {
                    method = Types.Binary(node, bareL, bareR);
                    if (method == null && !(equality && !l.IsValueType && !r.IsValueType || equality && Null(left, r) || equality && Null(right, l)))
                        throw new InvalidOperationException("The binary operator " + node + " is not defined for the types '" + l + "' and '" + r + "'.");
                }
            }
            bool lifted = l != bareL;
            Type result = compares ? (liftToNull && lifted ? typeof(bool?) : typeof(bool)) : method == null ? l : lifted ? Lifted(method.ReturnType) : method.ReturnType;
            return new BinaryExpression(node, left, right, result, method);
        }

        static bool Null(Expression e, Type other) => e is ConstantExpression c && c.Value == null && Nullable.GetUnderlyingType(other) != null;

        public static BinaryExpression Add(Expression left, Expression right) => Two(ExpressionType.Add, left, right, null);
        public static BinaryExpression Add(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Add, left, right, method);
        public static BinaryExpression AddChecked(Expression left, Expression right) => Two(ExpressionType.AddChecked, left, right, null);
        public static BinaryExpression AddChecked(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.AddChecked, left, right, method);
        public static BinaryExpression Subtract(Expression left, Expression right) => Two(ExpressionType.Subtract, left, right, null);
        public static BinaryExpression Subtract(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Subtract, left, right, method);
        public static BinaryExpression SubtractChecked(Expression left, Expression right) => Two(ExpressionType.SubtractChecked, left, right, null);
        public static BinaryExpression Multiply(Expression left, Expression right) => Two(ExpressionType.Multiply, left, right, null);
        public static BinaryExpression Multiply(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Multiply, left, right, method);
        public static BinaryExpression MultiplyChecked(Expression left, Expression right) => Two(ExpressionType.MultiplyChecked, left, right, null);
        public static BinaryExpression Divide(Expression left, Expression right) => Two(ExpressionType.Divide, left, right, null);
        public static BinaryExpression Divide(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Divide, left, right, method);
        public static BinaryExpression Modulo(Expression left, Expression right) => Two(ExpressionType.Modulo, left, right, null);
        public static BinaryExpression Modulo(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Modulo, left, right, method);
        public static BinaryExpression Power(Expression left, Expression right) => Two(ExpressionType.Power, left, right, null);
        public static BinaryExpression And(Expression left, Expression right) => Two(ExpressionType.And, left, right, null);
        public static BinaryExpression And(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.And, left, right, method);
        public static BinaryExpression AndAlso(Expression left, Expression right) => Two(ExpressionType.AndAlso, left, right, null);
        public static BinaryExpression AndAlso(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.AndAlso, left, right, method);
        public static BinaryExpression Or(Expression left, Expression right) => Two(ExpressionType.Or, left, right, null);
        public static BinaryExpression Or(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.Or, left, right, method);
        public static BinaryExpression OrElse(Expression left, Expression right) => Two(ExpressionType.OrElse, left, right, null);
        public static BinaryExpression OrElse(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.OrElse, left, right, method);
        public static BinaryExpression ExclusiveOr(Expression left, Expression right) => Two(ExpressionType.ExclusiveOr, left, right, null);
        public static BinaryExpression ExclusiveOr(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.ExclusiveOr, left, right, method);
        public static BinaryExpression LeftShift(Expression left, Expression right) => Two(ExpressionType.LeftShift, left, right, null);
        public static BinaryExpression RightShift(Expression left, Expression right) => Two(ExpressionType.RightShift, left, right, null);
        public static BinaryExpression Equal(Expression left, Expression right) => Two(ExpressionType.Equal, left, right, null);
        public static BinaryExpression Equal(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.Equal, left, right, method, liftToNull);
        public static BinaryExpression NotEqual(Expression left, Expression right) => Two(ExpressionType.NotEqual, left, right, null);
        public static BinaryExpression NotEqual(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.NotEqual, left, right, method, liftToNull);
        public static BinaryExpression ReferenceEqual(Expression left, Expression right) => new BinaryExpression(ExpressionType.Equal, left, right, typeof(bool), null);
        public static BinaryExpression ReferenceNotEqual(Expression left, Expression right) => new BinaryExpression(ExpressionType.NotEqual, left, right, typeof(bool), null);
        public static BinaryExpression LessThan(Expression left, Expression right) => Two(ExpressionType.LessThan, left, right, null);
        public static BinaryExpression LessThan(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.LessThan, left, right, method, liftToNull);
        public static BinaryExpression LessThanOrEqual(Expression left, Expression right) => Two(ExpressionType.LessThanOrEqual, left, right, null);
        public static BinaryExpression LessThanOrEqual(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.LessThanOrEqual, left, right, method, liftToNull);
        public static BinaryExpression GreaterThan(Expression left, Expression right) => Two(ExpressionType.GreaterThan, left, right, null);
        public static BinaryExpression GreaterThan(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.GreaterThan, left, right, method, liftToNull);
        public static BinaryExpression GreaterThanOrEqual(Expression left, Expression right) => Two(ExpressionType.GreaterThanOrEqual, left, right, null);
        public static BinaryExpression GreaterThanOrEqual(Expression left, Expression right, bool liftToNull, MethodInfo method) => Two(ExpressionType.GreaterThanOrEqual, left, right, method, liftToNull);
        public static BinaryExpression AddAssign(Expression left, Expression right) => Two(ExpressionType.AddAssign, left, right, null);
        public static BinaryExpression AddAssign(Expression left, Expression right, MethodInfo method) => Two(ExpressionType.AddAssign, left, right, method);
        public static BinaryExpression AddAssignChecked(Expression left, Expression right) => Two(ExpressionType.AddAssignChecked, left, right, null);
        public static BinaryExpression SubtractAssign(Expression left, Expression right) => Two(ExpressionType.SubtractAssign, left, right, null);
        public static BinaryExpression SubtractAssignChecked(Expression left, Expression right) => Two(ExpressionType.SubtractAssignChecked, left, right, null);
        public static BinaryExpression MultiplyAssign(Expression left, Expression right) => Two(ExpressionType.MultiplyAssign, left, right, null);
        public static BinaryExpression MultiplyAssignChecked(Expression left, Expression right) => Two(ExpressionType.MultiplyAssignChecked, left, right, null);
        public static BinaryExpression DivideAssign(Expression left, Expression right) => Two(ExpressionType.DivideAssign, left, right, null);
        public static BinaryExpression ModuloAssign(Expression left, Expression right) => Two(ExpressionType.ModuloAssign, left, right, null);
        public static BinaryExpression PowerAssign(Expression left, Expression right) => Two(ExpressionType.PowerAssign, left, right, null);
        public static BinaryExpression AndAssign(Expression left, Expression right) => Two(ExpressionType.AndAssign, left, right, null);
        public static BinaryExpression OrAssign(Expression left, Expression right) => Two(ExpressionType.OrAssign, left, right, null);
        public static BinaryExpression ExclusiveOrAssign(Expression left, Expression right) => Two(ExpressionType.ExclusiveOrAssign, left, right, null);
        public static BinaryExpression LeftShiftAssign(Expression left, Expression right) => Two(ExpressionType.LeftShiftAssign, left, right, null);
        public static BinaryExpression RightShiftAssign(Expression left, Expression right) => Two(ExpressionType.RightShiftAssign, left, right, null);
        public static BinaryExpression Assign(Expression left, Expression right)
        {
            if (!Assignable(Need(left, nameof(left)).Type, Need(right, nameof(right)).Type)) throw new ArgumentException("Expression of type '" + right.Type + "' cannot be used for assignment to type '" + left.Type + "'");
            bool writable = left switch
            {
                MemberExpression { Member: FieldInfo f } => !f.IsInitOnly && !f.IsLiteral,
                MemberExpression { Member: PropertyInfo p } => p.CanWrite,
                IndexExpression i => i.Indexer == null || i.Indexer.CanWrite,
                ParameterExpression => true,
                _ => false,
            };
            if (!writable) throw new ArgumentException("Expression must be writeable", nameof(left));
            return new AssignBinaryExpression(left, right);
        }
        public static BinaryExpression Coalesce(Expression left, Expression right) => Coalesce(left, right, null);
        public static BinaryExpression Coalesce(Expression left, Expression right, LambdaExpression conversion)
        {
            Type l = Need(left, nameof(left)).Type, r = Need(right, nameof(right)).Type;
            Type result = conversion != null ? r : Bare(l) != l && Assignable(Bare(l), r) ? r : Assignable(l, r) ? l : Assignable(r, l) ? r : throw new ArgumentException("Argument types do not match");
            return new BinaryExpression(ExpressionType.Coalesce, left, right, result, null, conversion);
        }
        public static BinaryExpression ArrayIndex(Expression array, Expression index) => new BinaryExpression(ExpressionType.ArrayIndex, Need(array, nameof(array)), Need(index, nameof(index)), array.Type.GetElementType(), null);
        public static MethodCallExpression ArrayIndex(Expression array, params Expression[] indexes) => ArrayIndex(array, (IEnumerable<Expression>)indexes);
        public static MethodCallExpression ArrayIndex(Expression array, IEnumerable<Expression> indexes) => Call(array, array.Type.GetMethod("Get"), indexes);
        public static IndexExpression ArrayAccess(Expression array, params Expression[] indexes) => new IndexExpression(Need(array, nameof(array)), null, Frozen(indexes));
        public static IndexExpression ArrayAccess(Expression array, IEnumerable<Expression> indexes) => new IndexExpression(Need(array, nameof(array)), null, Frozen(indexes));
        public static IndexExpression MakeIndex(Expression instance, PropertyInfo indexer, IEnumerable<Expression> arguments) => new IndexExpression(instance, indexer, Frozen(arguments));

        // -- flow --------------------------------------------------------------

        public static ConditionalExpression Condition(Expression test, Expression ifTrue, Expression ifFalse)
        {
            if (Need(ifTrue, nameof(ifTrue)).Type != Need(ifFalse, nameof(ifFalse)).Type) throw new ArgumentException("Argument types do not match");
            return new ConditionalExpression(Tested(test), ifTrue, ifFalse, ifTrue.Type);
        }
        public static ConditionalExpression Condition(Expression test, Expression ifTrue, Expression ifFalse, Type type) => new ConditionalExpression(Tested(test), ifTrue, ifFalse, type);
        public static ConditionalExpression IfThen(Expression test, Expression ifTrue) => new ConditionalExpression(Tested(test), ifTrue, Empty(), typeof(void));
        public static ConditionalExpression IfThenElse(Expression test, Expression ifTrue, Expression ifFalse) => new ConditionalExpression(Tested(test), ifTrue, ifFalse, typeof(void));
        static Expression Tested(Expression test) => Need(test, nameof(test)).Type == typeof(bool) ? test : throw new ArgumentException("Argument must be boolean", nameof(test));

        public static BlockExpression Block(Expression arg0, Expression arg1) => Block(null, null, new[] { arg0, arg1 });
        public static BlockExpression Block(Expression arg0, Expression arg1, Expression arg2) => Block(null, null, new[] { arg0, arg1, arg2 });
        public static BlockExpression Block(Expression arg0, Expression arg1, Expression arg2, Expression arg3) => Block(null, null, new[] { arg0, arg1, arg2, arg3 });
        public static BlockExpression Block(Expression arg0, Expression arg1, Expression arg2, Expression arg3, Expression arg4) => Block(null, null, new[] { arg0, arg1, arg2, arg3, arg4 });
        public static BlockExpression Block(params Expression[] expressions) => Block(null, null, (IEnumerable<Expression>)expressions);
        public static BlockExpression Block(IEnumerable<Expression> expressions) => Block(null, null, expressions);
        public static BlockExpression Block(Type type, params Expression[] expressions) => Block(type, null, (IEnumerable<Expression>)expressions);
        public static BlockExpression Block(Type type, IEnumerable<Expression> expressions) => Block(type, null, expressions);
        public static BlockExpression Block(IEnumerable<ParameterExpression> variables, params Expression[] expressions) => Block(null, variables, (IEnumerable<Expression>)expressions);
        public static BlockExpression Block(IEnumerable<ParameterExpression> variables, IEnumerable<Expression> expressions) => Block(null, variables, expressions);
        public static BlockExpression Block(Type type, IEnumerable<ParameterExpression> variables, params Expression[] expressions) => Block(type, variables, (IEnumerable<Expression>)expressions);
        public static BlockExpression Block(Type type, IEnumerable<ParameterExpression> variables, IEnumerable<Expression> expressions)
        {
            ReadOnlyCollection<Expression> body = Frozen(expressions);
            if (body.Count == 0) body = Frozen(new Expression[] { Empty() });
            return new BlockExpression(type ?? body[body.Count - 1].Type, Frozen(variables), body);
        }

        public static LabelTarget Label() => new LabelTarget(typeof(void), null);
        public static LabelTarget Label(string name) => new LabelTarget(typeof(void), name);
        public static LabelTarget Label(Type type) => new LabelTarget(type, null);
        public static LabelTarget Label(Type type, string name) => new LabelTarget(type, name);
        public static LabelExpression Label(LabelTarget target) => new LabelExpression(target, null);
        public static LabelExpression Label(LabelTarget target, Expression defaultValue) => new LabelExpression(target, defaultValue);
        public static GotoExpression MakeGoto(GotoExpressionKind kind, LabelTarget target, Expression value, Type type) => new GotoExpression(kind, target, value, type);
        public static GotoExpression Goto(LabelTarget target) => new GotoExpression(GotoExpressionKind.Goto, target, null, typeof(void));
        public static GotoExpression Goto(LabelTarget target, Type type) => new GotoExpression(GotoExpressionKind.Goto, target, null, type);
        public static GotoExpression Goto(LabelTarget target, Expression value) => new GotoExpression(GotoExpressionKind.Goto, target, value, typeof(void));
        public static GotoExpression Goto(LabelTarget target, Expression value, Type type) => new GotoExpression(GotoExpressionKind.Goto, target, value, type);
        public static GotoExpression Return(LabelTarget target) => new GotoExpression(GotoExpressionKind.Return, target, null, typeof(void));
        public static GotoExpression Return(LabelTarget target, Type type) => new GotoExpression(GotoExpressionKind.Return, target, null, type);
        public static GotoExpression Return(LabelTarget target, Expression value) => new GotoExpression(GotoExpressionKind.Return, target, value, typeof(void));
        public static GotoExpression Return(LabelTarget target, Expression value, Type type) => new GotoExpression(GotoExpressionKind.Return, target, value, type);
        public static GotoExpression Break(LabelTarget target) => new GotoExpression(GotoExpressionKind.Break, target, null, typeof(void));
        public static GotoExpression Break(LabelTarget target, Type type) => new GotoExpression(GotoExpressionKind.Break, target, null, type);
        public static GotoExpression Break(LabelTarget target, Expression value) => new GotoExpression(GotoExpressionKind.Break, target, value, typeof(void));
        public static GotoExpression Break(LabelTarget target, Expression value, Type type) => new GotoExpression(GotoExpressionKind.Break, target, value, type);
        public static GotoExpression Continue(LabelTarget target) => new GotoExpression(GotoExpressionKind.Continue, target, null, typeof(void));
        public static GotoExpression Continue(LabelTarget target, Type type) => new GotoExpression(GotoExpressionKind.Continue, target, null, type);
        public static LoopExpression Loop(Expression body) => new LoopExpression(body, null, null);
        public static LoopExpression Loop(Expression body, LabelTarget @break) => new LoopExpression(body, @break, null);
        public static LoopExpression Loop(Expression body, LabelTarget @break, LabelTarget @continue) => new LoopExpression(body, @break, @continue);

        public static SwitchCase SwitchCase(Expression body, params Expression[] testValues) => new SwitchCase(body, Frozen(testValues));
        public static SwitchCase SwitchCase(Expression body, IEnumerable<Expression> testValues) => new SwitchCase(body, Frozen(testValues));
        public static SwitchExpression Switch(Expression switchValue, params SwitchCase[] cases) => Switch(null, switchValue, null, null, cases);
        public static SwitchExpression Switch(Expression switchValue, Expression defaultBody, params SwitchCase[] cases) => Switch(null, switchValue, defaultBody, null, cases);
        public static SwitchExpression Switch(Expression switchValue, Expression defaultBody, MethodInfo comparison, params SwitchCase[] cases) => Switch(null, switchValue, defaultBody, comparison, cases);
        public static SwitchExpression Switch(Expression switchValue, Expression defaultBody, MethodInfo comparison, IEnumerable<SwitchCase> cases) => Switch(null, switchValue, defaultBody, comparison, cases);
        public static SwitchExpression Switch(Type type, Expression switchValue, Expression defaultBody, MethodInfo comparison, params SwitchCase[] cases) => Switch(type, switchValue, defaultBody, comparison, (IEnumerable<SwitchCase>)cases);
        public static SwitchExpression Switch(Type type, Expression switchValue, Expression defaultBody, MethodInfo comparison, IEnumerable<SwitchCase> cases)
        {
            ReadOnlyCollection<SwitchCase> c = Frozen(cases);
            return new SwitchExpression(type ?? (c.Count > 0 ? c[0].Body.Type : defaultBody?.Type ?? typeof(void)), switchValue, defaultBody, comparison, c);
        }

        public static CatchBlock Catch(Type type, Expression body) => new CatchBlock(type, null, body, null);
        public static CatchBlock Catch(ParameterExpression variable, Expression body) => new CatchBlock(variable.Type, variable, body, null);
        public static CatchBlock Catch(Type type, Expression body, Expression filter) => new CatchBlock(type, null, body, filter);
        public static CatchBlock Catch(ParameterExpression variable, Expression body, Expression filter) => new CatchBlock(variable.Type, variable, body, filter);
        public static CatchBlock MakeCatchBlock(Type type, ParameterExpression variable, Expression body, Expression filter) => new CatchBlock(type, variable, body, filter);
        public static TryExpression TryCatch(Expression body, params CatchBlock[] handlers) => new TryExpression(body.Type, body, null, null, Frozen(handlers));
        public static TryExpression TryCatchFinally(Expression body, Expression @finally, params CatchBlock[] handlers) => new TryExpression(body.Type, body, @finally, null, Frozen(handlers));
        public static TryExpression TryFinally(Expression body, Expression @finally) => new TryExpression(body.Type, body, @finally, null, Frozen<CatchBlock>(null));
        public static TryExpression TryFault(Expression body, Expression fault) => new TryExpression(body.Type, body, null, fault, Frozen<CatchBlock>(null));
        public static TryExpression MakeTry(Type type, Expression body, Expression @finally, Expression fault, IEnumerable<CatchBlock> handlers) => new TryExpression(type ?? body.Type, body, @finally, fault, Frozen(handlers));
    }

    /// <summary>What the types can do: numbers, conversions, operators.</summary>
    static class Types
    {
        internal static bool IsNumber(Type t) => IsInteger(t) || t == typeof(double) || t == typeof(float);
        internal static bool IsInteger(Type t) => t == typeof(int) || t == typeof(long) || t == typeof(uint) || t == typeof(ulong) || t == typeof(short) || t == typeof(ushort) || t == typeof(byte) || t == typeof(sbyte);
        internal static bool IsUnsigned(Type t) => t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(byte) || t == typeof(char);
        internal static Type Plain(Type t) => t.IsEnum ? Enum.GetUnderlyingType(t) : t;
        internal static bool IsPlain(Type t) => IsNumber(Plain(t)) || t == typeof(char) || t == typeof(bool);

        /// <summary>A conversion that needs no method: numbers, enums, boxes, nullables, references.</summary>
        internal static bool Builtin(Type from, Type to)
        {
            if (from == to || to == typeof(void)) return true;
            Type f = Expression.Bare(from), t = Expression.Bare(to);
            if (f == t && (from.IsValueType || to.IsValueType)) return true;
            if (IsPlain(f) && IsPlain(t) && f != typeof(bool) && t != typeof(bool)) return true;
            if (from.IsValueType) return !to.IsValueType && (to == typeof(object) || to.IsAssignableFrom(f) || to.IsAssignableFrom(from));
            if (to.IsValueType) return from == typeof(object) || from.IsInterface || from == typeof(ValueType) || from == typeof(Enum);
            return from.IsInterface || to.IsInterface || from.IsAssignableFrom(to) || to.IsAssignableFrom(from) || from.IsGenericParameter || to.IsGenericParameter;
        }

        internal static MethodInfo Conversion(Type from, Type to)
        {
            // Of decimal's operators several differ in their result alone.
            if (Changes(from, to)) return Ops.Named("Change");
            foreach (Type owner in new[] { from, to })
                foreach (string name in new[] { "op_Implicit", "op_Explicit" })
                    foreach (MethodInfo m in owner.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy))
                    {
                        if (m.Name != name || m.ReturnType != to) continue;
                        ParameterInfo[] p = m.GetParameters();
                        if (p.Length == 1 && Expression.Assignable(p[0].ParameterType, from)) return m;
                    }
            return null;
        }

        static bool Changes(Type from, Type to) => from == typeof(decimal) && IsPlain(to) || to == typeof(decimal) && IsPlain(from) || from == typeof(DateTime) && to == typeof(DateTimeOffset);

        internal static MethodInfo Operator(Type owner, string name, Type[] types)
        {
            foreach (MethodInfo m in owner.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy))
            {
                if (m.Name != name) continue;
                ParameterInfo[] p = m.GetParameters();
                bool fits = p.Length == types.Length;
                for (int i = 0; fits && i < p.Length; i++) fits = Expression.Assignable(p[i].ParameterType, types[i]);
                if (fits) return m;
            }
            return null;
        }

        internal static MethodInfo Binary(ExpressionType node, Type l, Type r)
        {
            string name = node switch
            {
                ExpressionType.Add or ExpressionType.AddChecked or ExpressionType.AddAssign or ExpressionType.AddAssignChecked => "Addition",
                ExpressionType.Subtract or ExpressionType.SubtractChecked or ExpressionType.SubtractAssign or ExpressionType.SubtractAssignChecked => "Subtraction",
                ExpressionType.Multiply or ExpressionType.MultiplyChecked or ExpressionType.MultiplyAssign or ExpressionType.MultiplyAssignChecked => "Multiply",
                ExpressionType.Divide or ExpressionType.DivideAssign => "Division", ExpressionType.Modulo or ExpressionType.ModuloAssign => "Modulus",
                ExpressionType.And or ExpressionType.AndAlso or ExpressionType.AndAssign => "BitwiseAnd", ExpressionType.Or or ExpressionType.OrElse or ExpressionType.OrAssign => "BitwiseOr",
                ExpressionType.ExclusiveOr or ExpressionType.ExclusiveOrAssign => "ExclusiveOr", ExpressionType.Equal => "Equality", ExpressionType.NotEqual => "Inequality",
                ExpressionType.LessThan => "LessThan", ExpressionType.LessThanOrEqual => "LessThanOrEqual", ExpressionType.GreaterThan => "GreaterThan", ExpressionType.GreaterThanOrEqual => "GreaterThanOrEqual",
                ExpressionType.LeftShift or ExpressionType.LeftShiftAssign => "LeftShift", ExpressionType.RightShift or ExpressionType.RightShiftAssign => "RightShift", _ => null,
            };
            if (name == null) return null;
            return Operator(l, "op_" + name, new[] { l, r }) ?? (r == l ? null : Operator(r, "op_" + name, new[] { l, r }));
        }
    }
}
