// System.Linq.Expressions: the nodes a tree is made of. What makes them is in
// Factories.cs, what turns a tree into code in Compiler.cs.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;

namespace System.Linq.Expressions
{
    public enum ExpressionType
    {
        Add, AddChecked, And, AndAlso, ArrayLength, ArrayIndex, Call, Coalesce, Conditional, Constant, Convert, ConvertChecked,
        Divide, Equal, ExclusiveOr, GreaterThan, GreaterThanOrEqual, Invoke, Lambda, LeftShift, LessThan, LessThanOrEqual, ListInit,
        MemberAccess, MemberInit, Modulo, Multiply, MultiplyChecked, Negate, UnaryPlus, NegateChecked, New, NewArrayInit, NewArrayBounds,
        Not, NotEqual, Or, OrElse, Parameter, Power, Quote, RightShift, Subtract, SubtractChecked, TypeAs, TypeIs,
        Assign, Block, DebugInfo, Decrement, Dynamic, Default, Extension, Goto, Increment, Index, Label, RuntimeVariables, Loop, Switch,
        Throw, Try, Unbox, AddAssign, AndAssign, DivideAssign, ExclusiveOrAssign, LeftShiftAssign, ModuloAssign, MultiplyAssign, OrAssign,
        PowerAssign, RightShiftAssign, SubtractAssign, AddAssignChecked, MultiplyAssignChecked, SubtractAssignChecked,
        PreIncrementAssign, PreDecrementAssign, PostIncrementAssign, PostDecrementAssign, TypeEqual, OnesComplement, IsTrue, IsFalse,
    }

    public enum GotoExpressionKind { Goto, Return, Break, Continue }

    public enum MemberBindingType { Assignment, MemberBinding, ListBinding }

    public interface IArgumentProvider
    {
        Expression GetArgument(int index);
        int ArgumentCount { get; }
    }

    public abstract partial class Expression
    {
        readonly ExpressionType _node;
        readonly Type _type;

        protected Expression() { _node = ExpressionType.Extension; }
        protected Expression(ExpressionType nodeType, Type type) { _node = nodeType; _type = type; }

        public virtual ExpressionType NodeType => _node;
        public virtual Type Type => _type;
        public virtual bool CanReduce => false;
        public virtual Expression Reduce() => CanReduce ? throw new ArgumentException("must be reducible node") : this;
        public Expression ReduceAndCheck()
        {
            if (!CanReduce) throw new ArgumentException("must be reducible node");
            Expression made = Reduce();
            if (made == null || made == this) throw new ArgumentException("node cannot reduce to itself or null");
            return made;
        }
        public Expression ReduceExtensions()
        {
            Expression node = this;
            while (node.NodeType == ExpressionType.Extension) node = node.ReduceAndCheck();
            return node;
        }
        protected internal virtual Expression Accept(ExpressionVisitor visitor) => visitor.VisitExtension(this);
        protected internal virtual Expression VisitChildren(ExpressionVisitor visitor)
        {
            if (!CanReduce) throw new ArgumentException("must be reducible node");
            return visitor.Visit(ReduceAndCheck());
        }
        public override string ToString() => new Writer().Node(this).ToString();
    }

    public class BinaryExpression : Expression
    {
        internal BinaryExpression(ExpressionType node, Expression left, Expression right, Type type, MethodInfo method, LambdaExpression conversion = null) : base(node, type)
        { Left = left; Right = right; Method = method; Conversion = conversion; }

        public Expression Left { get; }
        public Expression Right { get; }
        public MethodInfo Method { get; }
        public LambdaExpression Conversion { get; }
        public bool IsLifted => NodeType != ExpressionType.Coalesce && NodeType != ExpressionType.Assign && Nullable.GetUnderlyingType(Left.Type) != null && (Method == null || Method.GetParameters()[0].ParameterType != Left.Type);
        public bool IsLiftedToNull => IsLifted && Nullable.GetUnderlyingType(Type) != null;
        public override bool CanReduce => Compiler.Simple(NodeType) != NodeType;
        public override Expression Reduce() => CanReduce ? Compiler.Spelled(this) : this;
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitBinary(this);
        public BinaryExpression Update(Expression left, LambdaExpression conversion, Expression right) =>
            left == Left && right == Right && conversion == Conversion ? this : new BinaryExpression(NodeType, left, right, Type, Method, conversion);
    }

    /// <summary>EF Core makes one itself, by its name, to set a readonly field:
    /// <see cref="Expression.Assign"/> refuses to.</summary>
    internal sealed class AssignBinaryExpression : BinaryExpression
    {
        internal AssignBinaryExpression(Expression left, Expression right) : base(ExpressionType.Assign, left, right, left.Type, null) { }
    }

    public sealed class UnaryExpression : Expression
    {
        internal UnaryExpression(ExpressionType node, Expression operand, Type type, MethodInfo method) : base(node, type) { Operand = operand; Method = method; }
        public Expression Operand { get; }
        public MethodInfo Method { get; }
        public bool IsLifted => Operand != null && NodeType != ExpressionType.TypeAs && NodeType != ExpressionType.Quote && (Nullable.GetUnderlyingType(Operand.Type) != null || Nullable.GetUnderlyingType(Type) != null);
        public bool IsLiftedToNull => IsLifted && Nullable.GetUnderlyingType(Type) != null;
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitUnary(this);
        public UnaryExpression Update(Expression operand) => operand == Operand ? this : new UnaryExpression(NodeType, operand, Type, Method);
    }

    public class ConstantExpression : Expression
    {
        internal ConstantExpression(object value, Type type) : base(ExpressionType.Constant, type) { Value = value; }
        public object Value { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitConstant(this);
    }

    public class ParameterExpression : Expression
    {
        internal ParameterExpression(Type type, string name, bool byRef) : base(ExpressionType.Parameter, type) { Name = name; IsByRef = byRef; }
        public string Name { get; }
        public bool IsByRef { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitParameter(this);
    }

    public class MemberExpression : Expression
    {
        internal MemberExpression(Expression expression, MemberInfo member, Type type) : base(ExpressionType.MemberAccess, type) { Expression = expression; Member = member; }
        public Expression Expression { get; }
        public MemberInfo Member { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitMember(this);
        public MemberExpression Update(Expression expression) => expression == Expression ? this : new MemberExpression(expression, Member, Type);
    }

    public class MethodCallExpression : Expression, IArgumentProvider
    {
        internal MethodCallExpression(Expression instance, MethodInfo method, ReadOnlyCollection<Expression> arguments) : base(ExpressionType.Call, method.ReturnType)
        { Object = instance; Method = method; Arguments = arguments; }
        public Expression Object { get; }
        public MethodInfo Method { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitMethodCall(this);
        public MethodCallExpression Update(Expression instance, IEnumerable<Expression> arguments) =>
            instance == Object && arguments == Arguments ? this : new MethodCallExpression(instance, Method, Frozen(arguments));
    }

    public class ConditionalExpression : Expression
    {
        internal ConditionalExpression(Expression test, Expression ifTrue, Expression ifFalse, Type type) : base(ExpressionType.Conditional, type) { Test = test; IfTrue = ifTrue; IfFalse = ifFalse; }
        public Expression Test { get; }
        public Expression IfTrue { get; }
        public Expression IfFalse { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitConditional(this);
        public ConditionalExpression Update(Expression test, Expression ifTrue, Expression ifFalse) =>
            test == Test && ifTrue == IfTrue && ifFalse == IfFalse ? this : new ConditionalExpression(test, ifTrue, ifFalse, Type);
    }

    public abstract class LambdaExpression : Expression
    {
        internal LambdaExpression(Type delegateType, string name, Expression body, ReadOnlyCollection<ParameterExpression> parameters, Type returnType) : base(ExpressionType.Lambda, delegateType)
        { Name = name; Body = body; Parameters = parameters; ReturnType = returnType; }
        public string Name { get; }
        public Expression Body { get; }
        public ReadOnlyCollection<ParameterExpression> Parameters { get; }
        public Type ReturnType { get; }
        public bool TailCall => false;
        public Delegate Compile() => Compiler.Compile(this);
        public Delegate Compile(bool preferInterpretation) => Compiler.Compile(this);
    }

    public sealed class Expression<TDelegate> : LambdaExpression
    {
        internal Expression(string name, Expression body, ReadOnlyCollection<ParameterExpression> parameters, Type returnType) : base(typeof(TDelegate), name, body, parameters, returnType) { }
        public new TDelegate Compile() => (TDelegate)(object)Compiler.Compile(this);
        public new TDelegate Compile(bool preferInterpretation) => Compile();
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitLambda(this);
        public Expression<TDelegate> Update(Expression body, IEnumerable<ParameterExpression> parameters) =>
            body == Body && parameters == Parameters ? this : new Expression<TDelegate>(Name, body, Frozen(parameters), ReturnType);
    }

    /// <summary>A lambda whose delegate type is only known as a <c>Type</c>.</summary>
    sealed class AnyLambda : LambdaExpression
    {
        internal AnyLambda(Type delegateType, string name, Expression body, ReadOnlyCollection<ParameterExpression> parameters, Type returnType) : base(delegateType, name, body, parameters, returnType) { }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitAnyLambda(this);
    }

    public class NewExpression : Expression, IArgumentProvider
    {
        internal NewExpression(Type type, ConstructorInfo constructor, ReadOnlyCollection<Expression> arguments, ReadOnlyCollection<MemberInfo> members) : base(ExpressionType.New, type)
        { Constructor = constructor; Arguments = arguments; Members = members; }
        public ConstructorInfo Constructor { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public ReadOnlyCollection<MemberInfo> Members { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitNew(this);
        public NewExpression Update(IEnumerable<Expression> arguments) => arguments == Arguments ? this : new NewExpression(Type, Constructor, Frozen(arguments), Members);
    }

    public class NewArrayExpression : Expression
    {
        internal NewArrayExpression(ExpressionType node, Type type, ReadOnlyCollection<Expression> expressions) : base(node, type) { Expressions = expressions; }
        public ReadOnlyCollection<Expression> Expressions { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitNewArray(this);
        public NewArrayExpression Update(IEnumerable<Expression> expressions) => expressions == Expressions ? this : new NewArrayExpression(NodeType, Type, Frozen(expressions));
    }

    public sealed class InvocationExpression : Expression, IArgumentProvider
    {
        internal InvocationExpression(Expression expression, ReadOnlyCollection<Expression> arguments, Type type) : base(ExpressionType.Invoke, type) { Expression = expression; Arguments = arguments; }
        public Expression Expression { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitInvocation(this);
        public InvocationExpression Update(Expression expression, IEnumerable<Expression> arguments) =>
            expression == Expression && arguments == Arguments ? this : new InvocationExpression(expression, Frozen(arguments), Type);
    }

    public sealed class TypeBinaryExpression : Expression
    {
        internal TypeBinaryExpression(ExpressionType node, Expression expression, Type operand) : base(node, typeof(bool)) { Expression = expression; TypeOperand = operand; }
        public Expression Expression { get; }
        public Type TypeOperand { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitTypeBinary(this);
        public TypeBinaryExpression Update(Expression expression) => expression == Expression ? this : new TypeBinaryExpression(NodeType, expression, TypeOperand);
    }

    public sealed class IndexExpression : Expression, IArgumentProvider
    {
        internal IndexExpression(Expression instance, PropertyInfo indexer, ReadOnlyCollection<Expression> arguments) : base(ExpressionType.Index, indexer != null ? indexer.PropertyType : instance.Type.GetElementType())
        { Object = instance; Indexer = indexer; Arguments = arguments; }
        public Expression Object { get; }
        public PropertyInfo Indexer { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitIndex(this);
        public IndexExpression Update(Expression instance, IEnumerable<Expression> arguments) =>
            instance == Object && arguments == Arguments ? this : new IndexExpression(instance, Indexer, Frozen(arguments));
    }

    public class BlockExpression : Expression
    {
        internal BlockExpression(Type type, ReadOnlyCollection<ParameterExpression> variables, ReadOnlyCollection<Expression> expressions) : base(ExpressionType.Block, type) { Variables = variables; Expressions = expressions; }
        public ReadOnlyCollection<ParameterExpression> Variables { get; }
        public ReadOnlyCollection<Expression> Expressions { get; }
        public Expression Result => Expressions[Expressions.Count - 1];
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitBlock(this);
        public BlockExpression Update(IEnumerable<ParameterExpression> variables, IEnumerable<Expression> expressions) =>
            variables == Variables && expressions == Expressions ? this : new BlockExpression(Type, Frozen(variables), Frozen(expressions));
    }

    public sealed class DefaultExpression : Expression
    {
        internal DefaultExpression(Type type) : base(ExpressionType.Default, type) { }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitDefault(this);
    }

    public sealed class LabelTarget
    {
        internal LabelTarget(Type type, string name) { Type = type; Name = name; }
        public string Name { get; }
        public Type Type { get; }
        public override string ToString() => string.IsNullOrEmpty(Name) ? "UnamedLabel" : Name;
    }

    public sealed class LabelExpression : Expression
    {
        internal LabelExpression(LabelTarget target, Expression defaultValue) : base(ExpressionType.Label, target.Type) { Target = target; DefaultValue = defaultValue; }
        public LabelTarget Target { get; }
        public Expression DefaultValue { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitLabel(this);
        public LabelExpression Update(LabelTarget target, Expression defaultValue) => target == Target && defaultValue == DefaultValue ? this : new LabelExpression(target, defaultValue);
    }

    public sealed class GotoExpression : Expression
    {
        internal GotoExpression(GotoExpressionKind kind, LabelTarget target, Expression value, Type type) : base(ExpressionType.Goto, type) { Kind = kind; Target = target; Value = value; }
        public GotoExpressionKind Kind { get; }
        public LabelTarget Target { get; }
        public Expression Value { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitGoto(this);
        public GotoExpression Update(LabelTarget target, Expression value) => target == Target && value == Value ? this : new GotoExpression(Kind, target, value, Type);
    }

    public sealed class LoopExpression : Expression
    {
        internal LoopExpression(Expression body, LabelTarget @break, LabelTarget @continue) : base(ExpressionType.Loop, @break == null ? typeof(void) : @break.Type) { Body = body; BreakLabel = @break; ContinueLabel = @continue; }
        public Expression Body { get; }
        public LabelTarget BreakLabel { get; }
        public LabelTarget ContinueLabel { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitLoop(this);
        public LoopExpression Update(LabelTarget breakLabel, LabelTarget continueLabel, Expression body) =>
            breakLabel == BreakLabel && continueLabel == ContinueLabel && body == Body ? this : new LoopExpression(body, breakLabel, continueLabel);
    }

    public sealed class SwitchCase
    {
        internal SwitchCase(Expression body, ReadOnlyCollection<Expression> testValues) { Body = body; TestValues = testValues; }
        public ReadOnlyCollection<Expression> TestValues { get; }
        public Expression Body { get; }
        public SwitchCase Update(IEnumerable<Expression> testValues, Expression body) => testValues == TestValues && body == Body ? this : new SwitchCase(body, Expression.Frozen(testValues));
    }

    public sealed class SwitchExpression : Expression
    {
        internal SwitchExpression(Type type, Expression value, Expression defaultBody, MethodInfo comparison, ReadOnlyCollection<SwitchCase> cases) : base(ExpressionType.Switch, type)
        { SwitchValue = value; DefaultBody = defaultBody; Comparison = comparison; Cases = cases; }
        public Expression SwitchValue { get; }
        public ReadOnlyCollection<SwitchCase> Cases { get; }
        public Expression DefaultBody { get; }
        public MethodInfo Comparison { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitSwitch(this);
        public SwitchExpression Update(Expression switchValue, IEnumerable<SwitchCase> cases, Expression defaultBody) =>
            switchValue == SwitchValue && cases == Cases && defaultBody == DefaultBody ? this : new SwitchExpression(Type, switchValue, defaultBody, Comparison, Frozen(cases));
    }

    public sealed class CatchBlock
    {
        internal CatchBlock(Type test, ParameterExpression variable, Expression body, Expression filter) { Test = test; Variable = variable; Body = body; Filter = filter; }
        public ParameterExpression Variable { get; }
        public Type Test { get; }
        public Expression Body { get; }
        public Expression Filter { get; }
        public CatchBlock Update(ParameterExpression variable, Expression filter, Expression body) =>
            variable == Variable && filter == Filter && body == Body ? this : new CatchBlock(Test, variable, body, filter);
    }

    public sealed class TryExpression : Expression
    {
        internal TryExpression(Type type, Expression body, Expression @finally, Expression fault, ReadOnlyCollection<CatchBlock> handlers) : base(ExpressionType.Try, type)
        { Body = body; Finally = @finally; Fault = fault; Handlers = handlers; }
        public Expression Body { get; }
        public ReadOnlyCollection<CatchBlock> Handlers { get; }
        public Expression Finally { get; }
        public Expression Fault { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitTry(this);
        public TryExpression Update(Expression body, IEnumerable<CatchBlock> handlers, Expression @finally, Expression fault) =>
            body == Body && handlers == Handlers && @finally == Finally && fault == Fault ? this : new TryExpression(Type, body, @finally, fault, Frozen(handlers));
    }

    public sealed class ElementInit : IArgumentProvider
    {
        internal ElementInit(MethodInfo addMethod, ReadOnlyCollection<Expression> arguments) { AddMethod = addMethod; Arguments = arguments; }
        public MethodInfo AddMethod { get; }
        public ReadOnlyCollection<Expression> Arguments { get; }
        public int ArgumentCount => Arguments.Count;
        public Expression GetArgument(int index) => Arguments[index];
        public ElementInit Update(IEnumerable<Expression> arguments) => arguments == Arguments ? this : new ElementInit(AddMethod, Expression.Frozen(arguments));
        public override string ToString() => new Writer().Element(this).ToString();
    }

    public sealed class ListInitExpression : Expression
    {
        internal ListInitExpression(NewExpression made, ReadOnlyCollection<ElementInit> initializers) : base(ExpressionType.ListInit, made.Type) { NewExpression = made; Initializers = initializers; }
        public NewExpression NewExpression { get; }
        public ReadOnlyCollection<ElementInit> Initializers { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitListInit(this);
        public ListInitExpression Update(NewExpression newExpression, IEnumerable<ElementInit> initializers) =>
            newExpression == NewExpression && initializers == Initializers ? this : new ListInitExpression(newExpression, Frozen(initializers));
    }

    public abstract class MemberBinding
    {
        protected MemberBinding(MemberBindingType type, MemberInfo member) { BindingType = type; Member = member; }
        public MemberBindingType BindingType { get; }
        public MemberInfo Member { get; }
        public override string ToString() => new Writer().Binding(this).ToString();
    }

    public sealed class MemberAssignment : MemberBinding
    {
        internal MemberAssignment(MemberInfo member, Expression expression) : base(MemberBindingType.Assignment, member) { Expression = expression; }
        public Expression Expression { get; }
        public MemberAssignment Update(Expression expression) => expression == Expression ? this : new MemberAssignment(Member, expression);
    }

    public sealed class MemberMemberBinding : MemberBinding
    {
        internal MemberMemberBinding(MemberInfo member, ReadOnlyCollection<MemberBinding> bindings) : base(MemberBindingType.MemberBinding, member) { Bindings = bindings; }
        public ReadOnlyCollection<MemberBinding> Bindings { get; }
        public MemberMemberBinding Update(IEnumerable<MemberBinding> bindings) => bindings == Bindings ? this : new MemberMemberBinding(Member, Expression.Frozen(bindings));
    }

    public sealed class MemberListBinding : MemberBinding
    {
        internal MemberListBinding(MemberInfo member, ReadOnlyCollection<ElementInit> initializers) : base(MemberBindingType.ListBinding, member) { Initializers = initializers; }
        public ReadOnlyCollection<ElementInit> Initializers { get; }
        public MemberListBinding Update(IEnumerable<ElementInit> initializers) => initializers == Initializers ? this : new MemberListBinding(Member, Expression.Frozen(initializers));
    }

    public sealed class MemberInitExpression : Expression
    {
        internal MemberInitExpression(NewExpression made, ReadOnlyCollection<MemberBinding> bindings) : base(ExpressionType.MemberInit, made.Type) { NewExpression = made; Bindings = bindings; }
        public NewExpression NewExpression { get; }
        public ReadOnlyCollection<MemberBinding> Bindings { get; }
        protected internal override Expression Accept(ExpressionVisitor visitor) => visitor.VisitMemberInit(this);
        public MemberInitExpression Update(NewExpression newExpression, IEnumerable<MemberBinding> bindings) =>
            newExpression == NewExpression && bindings == Bindings ? this : new MemberInitExpression(newExpression, Frozen(bindings));
    }
}
