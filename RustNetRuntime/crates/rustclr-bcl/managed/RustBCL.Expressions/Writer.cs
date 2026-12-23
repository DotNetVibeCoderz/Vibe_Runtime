// A tree as text, spelled as .NET spells it.

using System.Collections.Generic;
using System.Text;

namespace System.Linq.Expressions
{
    sealed class Writer
    {
        readonly StringBuilder _out = new StringBuilder();
        readonly Dictionary<object, int> _ids = new Dictionary<object, int>();
        public override string ToString() => _out.ToString();

        Writer Put(string s) { _out.Append(s); return this; }

        Writer List(IEnumerable<Expression> items, string open, string close, string separator = ", ")
        {
            Put(open);
            bool first = true;
            foreach (Expression e in items) { if (!first) Put(separator); first = false; Node(e); }
            return Put(close);
        }

        string Param(ParameterExpression p)
        {
            if (!string.IsNullOrEmpty(p.Name)) return p.Name;
            if (!_ids.TryGetValue(p, out int id)) _ids[p] = id = _ids.Count;
            return "Param_" + id;
        }

        internal Writer Element(ElementInit e) => Put(e.AddMethod.ToString()).List(e.Arguments, "(", ")");

        internal Writer Binding(MemberBinding b)
        {
            Put(b.Member.Name).Put(" = ");
            if (b is MemberAssignment a) return Node(a.Expression);
            Put("{");
            bool first = true;
            if (b is MemberListBinding l) foreach (ElementInit e in l.Initializers) { if (!first) Put(", "); first = false; Element(e); }
            if (b is MemberMemberBinding m) foreach (MemberBinding x in m.Bindings) { if (!first) Put(", "); first = false; Binding(x); }
            return Put("}");
        }

        static string Sign(ExpressionType t, Type type) => t switch
        {
            ExpressionType.Add or ExpressionType.AddChecked => "+", ExpressionType.Subtract or ExpressionType.SubtractChecked => "-", ExpressionType.Multiply or ExpressionType.MultiplyChecked => "*",
            ExpressionType.Divide => "/", ExpressionType.Modulo => "%", ExpressionType.Equal => "==", ExpressionType.NotEqual => "!=", ExpressionType.LessThan => "<", ExpressionType.LessThanOrEqual => "<=",
            ExpressionType.GreaterThan => ">", ExpressionType.GreaterThanOrEqual => ">=", ExpressionType.AndAlso => "AndAlso", ExpressionType.OrElse => "OrElse",
            ExpressionType.And => type == typeof(bool) || type == typeof(bool?) ? "And" : "&", ExpressionType.Or => type == typeof(bool) || type == typeof(bool?) ? "Or" : "|",
            ExpressionType.ExclusiveOr => "^", ExpressionType.LeftShift => "<<", ExpressionType.RightShift => ">>", ExpressionType.Coalesce => "??", ExpressionType.Assign => "=", ExpressionType.Power => "**",
            ExpressionType.AddAssign or ExpressionType.AddAssignChecked => "+=", ExpressionType.SubtractAssign or ExpressionType.SubtractAssignChecked => "-=", ExpressionType.MultiplyAssign or ExpressionType.MultiplyAssignChecked => "*=",
            ExpressionType.DivideAssign => "/=", ExpressionType.ModuloAssign => "%=", ExpressionType.AndAssign => "&=", ExpressionType.OrAssign => "|=", ExpressionType.ExclusiveOrAssign => "^=",
            ExpressionType.LeftShiftAssign => "<<=", ExpressionType.RightShiftAssign => ">>=", ExpressionType.PowerAssign => "**=", _ => t.ToString(),
        };

        internal Writer Node(Expression node)
        {
            switch (node)
            {
                case null: return Put("null");
                case ParameterExpression p: return Put(p.IsByRef ? "ref " : "").Put(Param(p));
                case ConstantExpression c:
                    if (c.Value == null) return Put("null");
                    string text = c.Value.ToString();
                    return c.Value is string ? Put("\"").Put(text).Put("\"") : text == c.Value.GetType().ToString() ? Put("value(").Put(text).Put(")") : Put(text);
                case BinaryExpression b:
                    if (b.NodeType == ExpressionType.ArrayIndex) return Node(b.Left).Put("[").Node(b.Right).Put("]");
                    return Put("(").Node(b.Left).Put(" ").Put(Sign(b.NodeType, b.Type)).Put(" ").Node(b.Right).Put(")");
                case UnaryExpression u: return Unary(u);
                case LambdaExpression l:
                    if (l.Parameters.Count == 1) Node(l.Parameters[0]); else List(l.Parameters, "(", ")");
                    return Put(" => ").Node(l.Body);
                case MemberExpression m: return (m.Expression != null ? Node(m.Expression) : Put(m.Member.DeclaringType.Name)).Put(".").Put(m.Member.Name);
                case MethodCallExpression c:
                    Expression on = c.Object;
                    int skip = 0;
                    if (on == null && c.Arguments.Count > 0 && c.Method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)) { on = c.Arguments[0]; skip = 1; }
                    (on != null ? Node(on) : Put(c.Method.DeclaringType.Name)).Put(".").Put(c.Method.Name).Put("(");
                    for (int i = skip; i < c.Arguments.Count; i++) { if (i > skip) Put(", "); Node(c.Arguments[i]); }
                    return Put(")");
                case ConditionalExpression c: return Put("IIF(").Node(c.Test).Put(", ").Node(c.IfTrue).Put(", ").Node(c.IfFalse).Put(")");
                case NewExpression n:
                    Put("new ").Put(n.Type.Name).Put("(");
                    for (int i = 0; i < n.Arguments.Count; i++) { if (i > 0) Put(", "); if (n.Members.Count > i) Put(n.Members[i].Name).Put(" = "); Node(n.Arguments[i]); }
                    return Put(")");
                case NewArrayExpression n: return n.NodeType == ExpressionType.NewArrayInit ? Put("new [] ").List(n.Expressions, "{", "}") : Put("new ").Put(n.Type.ToString()).List(n.Expressions, "(", ")");
                case InvocationExpression i: Put("Invoke(").Node(i.Expression); foreach (Expression a in i.Arguments) Put(", ").Node(a); return Put(")");
                case TypeBinaryExpression t: return Put("(").Node(t.Expression).Put(t.NodeType == ExpressionType.TypeIs ? " Is " : " TypeEqual ").Put(t.TypeOperand.Name).Put(")");
                case IndexExpression x: Node(x.Object); if (x.Indexer != null) Put(".").Put(x.Indexer.Name); return List(x.Arguments, "[", "]");
                case BlockExpression b: Put("{"); foreach (ParameterExpression v in b.Variables) Put("var ").Node(v).Put(";"); return Put(" ... }");
                case DefaultExpression d: return Put("default(").Put(d.Type.Name).Put(")");
                case MemberInitExpression m:
                    Node(m.NewExpression);
                    Put(" {");
                    for (int i = 0; i < m.Bindings.Count; i++) { if (i > 0) Put(", "); Binding(m.Bindings[i]); }
                    return Put("}");
                case ListInitExpression l:
                    Node(l.NewExpression).Put(" {");
                    for (int i = 0; i < l.Initializers.Count; i++) { if (i > 0) Put(", "); Element(l.Initializers[i]); }
                    return Put("}");
                case GotoExpression g: Put(g.Kind.ToString().ToLowerInvariant()).Put(" ").Put(g.Target.ToString()); return g.Value == null ? this : Put(" (").Node(g.Value).Put(") ");
                case LabelExpression l: return Put("{ ... } ").Put(l.Target.ToString()).Put(":");
                case LoopExpression: return Put("loop { ... }");
                case SwitchExpression s: return Put("switch (").Node(s.SwitchValue).Put(") { ... }");
                case TryExpression: return Put("try { ... }");
                default: return Put("[").Put(node.GetType().FullName).Put("]");
            }
        }

        Writer Unary(UnaryExpression u)
        {
            switch (u.NodeType)
            {
                case ExpressionType.Negate: case ExpressionType.NegateChecked: return Put("-").Node(u.Operand);
                case ExpressionType.UnaryPlus: return Put("+").Node(u.Operand);
                case ExpressionType.Not: return Put("Not(").Node(u.Operand).Put(")");
                case ExpressionType.OnesComplement: return Put("~(").Node(u.Operand).Put(")");
                case ExpressionType.Quote: return Node(u.Operand);
                case ExpressionType.TypeAs: return Put("(").Node(u.Operand).Put(" As ").Put(u.Type.Name).Put(")");
                case ExpressionType.Convert: case ExpressionType.ConvertChecked: return Put(u.NodeType.ToString()).Put("(").Node(u.Operand).Put(", ").Put(u.Type.Name).Put(")");
                case ExpressionType.Throw: return Put("throw(").Node(u.Operand).Put(")");
                case ExpressionType.PreIncrementAssign: return Put("++").Node(u.Operand);
                case ExpressionType.PreDecrementAssign: return Put("--").Node(u.Operand);
                case ExpressionType.PostIncrementAssign: return Node(u.Operand).Put("++");
                case ExpressionType.PostDecrementAssign: return Node(u.Operand).Put("--");
                default: return Put(u.NodeType.ToString()).Put("(").Node(u.Operand).Put(")");
            }
        }
    }
}
