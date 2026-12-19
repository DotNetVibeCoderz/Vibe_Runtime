//! The expressions an editor's `evaluate` (watch, hover, debug console)
//! accepts: a C# subset parsed into a small tree. Names, literals, `this`,
//! `.member`, `[index]`, calls (instance, static, user-defined operators),
//! unary `- ! ~ +`, binary arithmetic / bitwise / shift / comparison /
//! logical operators with C#'s precedence, `?:`, and casts to a primitive
//! (`(int)x`, `(double)n`). No assignment, `new`, lambdas or LINQ: an
//! evaluation must not change the program.

use alloc::format;
use alloc::string::{String, ToString};
use alloc::vec::Vec;

/// A literal as written.
#[derive(Debug, Clone, PartialEq)]
pub enum Lit {
    Int(i64),
    /// `L` suffix, or too big for an int.
    Long(i64),
    Double(f64),
    Str(String),
    Char(char),
    Bool(bool),
    Null,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Unary {
    Neg,
    Plus,
    Not,
    Complement,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Binary {
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    Shl,
    Shr,
    Lt,
    Gt,
    Le,
    Ge,
    Eq,
    Ne,
    And,
    Or,
    Xor,
    AndAlso,
    OrElse,
}

impl Binary {
    /// The method a type defines for this operator (`op_Addition`).
    pub fn operator_method(self) -> &'static str {
        match self {
            Binary::Add => "op_Addition",
            Binary::Sub => "op_Subtraction",
            Binary::Mul => "op_Multiply",
            Binary::Div => "op_Division",
            Binary::Rem => "op_Modulus",
            Binary::Shl => "op_LeftShift",
            Binary::Shr => "op_RightShift",
            Binary::Lt => "op_LessThan",
            Binary::Gt => "op_GreaterThan",
            Binary::Le => "op_LessThanOrEqual",
            Binary::Ge => "op_GreaterThanOrEqual",
            Binary::Eq => "op_Equality",
            Binary::Ne => "op_Inequality",
            Binary::And => "op_BitwiseAnd",
            Binary::Or => "op_BitwiseOr",
            Binary::Xor => "op_ExclusiveOr",
            Binary::AndAlso | Binary::OrElse => "",
        }
    }
}

/// The primitive types a cast may name.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CastTo {
    Int,
    Long,
    Double,
    Float,
    Char,
    Byte,
    Short,
    UInt,
    ULong,
    Bool,
}

/// One node; children are indexes into [`Parsed::nodes`], so a node's index
/// names it for the evaluator's memo of calls already made.
#[derive(Debug, Clone, PartialEq)]
pub enum Node {
    Lit(Lit),
    Name(String),
    This,
    Member(usize, String),
    Index(usize, usize),
    /// `target.name(args)`, or `name(args)` (target `None`).
    Call(Option<usize>, String, Vec<usize>),
    Unary(Unary, usize),
    Binary(Binary, usize, usize),
    Cond(usize, usize, usize),
    Cast(CastTo, usize),
}

#[derive(Debug, Clone)]
pub struct Parsed {
    pub nodes: Vec<Node>,
    pub root: usize,
}

#[derive(Debug, Clone, PartialEq)]
enum Tok {
    Num(String),
    Str(String),
    Chr(char),
    Ident(String),
    Op(&'static str),
}

const OPS: [&str; 30] = [
    "&&", "||", "==", "!=", "<=", ">=", "<<", ">>", "?.", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^", "?", ":", "(", ")", "[", "]", ".", ",", "=",
];

fn unescape(c: char) -> char {
    match c {
        'n' => '\n',
        't' => '\t',
        'r' => '\r',
        '0' => '\0',
        other => other,
    }
}

fn lex(text: &str) -> Result<Vec<Tok>, String> {
    let chars: Vec<char> = text.chars().collect();
    let mut i = 0;
    let mut out = Vec::new();
    while i < chars.len() {
        let c = chars[i];
        if c.is_whitespace() {
            i += 1;
        } else if c.is_ascii_digit() || c == '.' && chars.get(i + 1).is_some_and(|d| d.is_ascii_digit()) {
            let start = i;
            if c == '0' && matches!(chars.get(i + 1), Some('x') | Some('X')) {
                i += 2;
                while i < chars.len() && (chars[i].is_ascii_hexdigit() || chars[i] == '_') {
                    i += 1;
                }
            } else {
                while i < chars.len() && (chars[i].is_ascii_digit() || chars[i] == '.' || chars[i] == '_' || chars[i] == 'e' || chars[i] == 'E'
                    || (chars[i] == '-' || chars[i] == '+') && matches!(chars[i - 1], 'e' | 'E'))
                {
                    i += 1;
                }
            }
            while i < chars.len() && matches!(chars[i], 'L' | 'l' | 'u' | 'U' | 'f' | 'F' | 'd' | 'D' | 'm' | 'M') {
                i += 1;
            }
            out.push(Tok::Num(chars[start..i].iter().collect()));
        } else if c == '"' || c == '@' && chars.get(i + 1) == Some(&'"') {
            let verbatim = c == '@';
            i += if verbatim { 2 } else { 1 };
            let mut s = String::new();
            loop {
                let Some(&d) = chars.get(i) else { return Err(String::from("a string is not closed")) };
                i += 1;
                if d == '"' {
                    if verbatim && chars.get(i) == Some(&'"') {
                        s.push('"');
                        i += 1;
                        continue;
                    }
                    break;
                }
                if d == '\\' && !verbatim {
                    let Some(&e) = chars.get(i) else { return Err(String::from("a string is not closed")) };
                    i += 1;
                    s.push(unescape(e));
                } else {
                    s.push(d);
                }
            }
            out.push(Tok::Str(s));
        } else if c == '\'' {
            let (ch, len) = match (chars.get(i + 1), chars.get(i + 2), chars.get(i + 3)) {
                (Some('\\'), Some(e), Some('\'')) => (unescape(*e), 4),
                (Some(x), Some('\''), _) => (*x, 3),
                _ => return Err(String::from("a char literal is not closed")),
            };
            out.push(Tok::Chr(ch));
            i += len;
        } else if c.is_alphabetic() || c == '_' || c == '@' {
            let start = if c == '@' { i + 1 } else { i };
            i += 1;
            while i < chars.len() && (chars[i].is_alphanumeric() || chars[i] == '_') {
                i += 1;
            }
            out.push(Tok::Ident(chars[start..i].iter().collect()));
        } else {
            let rest: String = chars[i..chars.len().min(i + 2)].iter().collect();
            let Some(op) = OPS.iter().find(|o| rest.starts_with(**o)) else {
                return Err(format!("unexpected '{c}'"));
            };
            if *op == "=" {
                return Err(String::from("assignments are not evaluated (an evaluation must not change the program)"));
            }
            out.push(Tok::Op(op));
            i += op.chars().count();
        }
    }
    Ok(out)
}

struct Parser {
    toks: Vec<Tok>,
    at: usize,
    nodes: Vec<Node>,
}

fn cast_of(name: &str) -> Option<CastTo> {
    Some(match name {
        "int" | "Int32" => CastTo::Int,
        "long" | "Int64" => CastTo::Long,
        "double" | "Double" => CastTo::Double,
        "float" | "Single" => CastTo::Float,
        "char" | "Char" => CastTo::Char,
        "byte" | "Byte" => CastTo::Byte,
        "short" | "Int16" => CastTo::Short,
        "uint" | "UInt32" => CastTo::UInt,
        "ulong" | "UInt64" => CastTo::ULong,
        "bool" | "Boolean" => CastTo::Bool,
        _ => return None,
    })
}

fn number(text: &str) -> Result<Lit, String> {
    let t: String = text.chars().filter(|c| *c != '_').collect();
    let lower = t.to_ascii_lowercase();
    if let Some(hex) = lower.strip_prefix("0x") {
        let digits = hex.trim_end_matches(['l', 'u']);
        let v = u64::from_str_radix(digits, 16).map_err(|_| format!("'{text}' is not a number"))? as i64;
        return Ok(if hex.ends_with('l') || v > i32::MAX as i64 { Lit::Long(v) } else { Lit::Int(v) });
    }
    let float_suffix = lower.ends_with('f') || lower.ends_with('d') || lower.ends_with('m');
    let digits = lower.trim_end_matches(['l', 'u', 'f', 'd', 'm']);
    if float_suffix || digits.contains('.') || digits.contains('e') {
        return digits.parse::<f64>().map(Lit::Double).map_err(|_| format!("'{text}' is not a number"));
    }
    let v: i64 = digits.parse().map_err(|_| format!("'{text}' is not a number"))?;
    // 2147483648 stays an int so `-2147483648` (int.MinValue) is one
    Ok(if lower.ends_with('l') || v > 1 << 31 { Lit::Long(v) } else { Lit::Int(v) })
}

impl Parser {
    fn peek(&self) -> Option<&Tok> {
        self.toks.get(self.at)
    }

    fn is_op(&self, op: &str) -> bool {
        matches!(self.peek(), Some(Tok::Op(o)) if *o == op)
    }

    fn eat(&mut self, op: &str) -> bool {
        if self.is_op(op) {
            self.at += 1;
            true
        } else {
            false
        }
    }

    fn expect(&mut self, op: &str) -> Result<(), String> {
        if self.eat(op) {
            Ok(())
        } else {
            Err(format!("'{op}' expected"))
        }
    }

    fn push(&mut self, n: Node) -> usize {
        self.nodes.push(n);
        self.nodes.len() - 1
    }

    fn expr(&mut self) -> Result<usize, String> {
        let c = self.binary(0)?;
        if self.eat("?") {
            let a = self.expr()?;
            self.expect(":")?;
            let b = self.expr()?;
            return Ok(self.push(Node::Cond(c, a, b)));
        }
        Ok(c)
    }

    fn binary(&mut self, min: u8) -> Result<usize, String> {
        let mut left = self.unary()?;
        loop {
            let Some(Tok::Op(op)) = self.peek() else { break };
            let (op, prec) = match *op {
                "||" => (Binary::OrElse, 1),
                "&&" => (Binary::AndAlso, 2),
                "|" => (Binary::Or, 3),
                "^" => (Binary::Xor, 4),
                "&" => (Binary::And, 5),
                "==" => (Binary::Eq, 6),
                "!=" => (Binary::Ne, 6),
                "<" => (Binary::Lt, 7),
                ">" => (Binary::Gt, 7),
                "<=" => (Binary::Le, 7),
                ">=" => (Binary::Ge, 7),
                "<<" => (Binary::Shl, 8),
                ">>" => (Binary::Shr, 8),
                "+" => (Binary::Add, 9),
                "-" => (Binary::Sub, 9),
                "*" => (Binary::Mul, 10),
                "/" => (Binary::Div, 10),
                "%" => (Binary::Rem, 10),
                _ => break,
            };
            if prec < min {
                break;
            }
            self.at += 1;
            let right = self.binary(prec + 1)?;
            left = self.push(Node::Binary(op, left, right));
        }
        Ok(left)
    }

    fn unary(&mut self) -> Result<usize, String> {
        for (op, u) in [("-", Unary::Neg), ("+", Unary::Plus), ("!", Unary::Not), ("~", Unary::Complement)] {
            if self.eat(op) {
                let x = self.unary()?;
                // `-2147483648` and friends: fold the sign into the literal
                if u == Unary::Neg {
                    match self.nodes[x] {
                        Node::Lit(Lit::Int(v)) => {
                            self.nodes[x] = Node::Lit(Lit::Int(-v));
                            return Ok(x);
                        }
                        Node::Lit(Lit::Long(v)) => {
                            self.nodes[x] = Node::Lit(Lit::Long(-v));
                            return Ok(x);
                        }
                        Node::Lit(Lit::Double(v)) => {
                            self.nodes[x] = Node::Lit(Lit::Double(-v));
                            return Ok(x);
                        }
                        _ => {}
                    }
                }
                return Ok(self.push(Node::Unary(u, x)));
            }
        }
        // a cast to a primitive: `(int)x`
        if self.is_op("(") {
            if let (Some(Tok::Ident(name)), Some(Tok::Op(")"))) = (self.toks.get(self.at + 1), self.toks.get(self.at + 2)) {
                if let Some(to) = cast_of(name) {
                    let next_starts_operand = match self.toks.get(self.at + 3) {
                        Some(Tok::Op(o)) => matches!(*o, "(" | "-" | "!" | "~"),
                        Some(_) => true,
                        None => false,
                    };
                    if next_starts_operand {
                        self.at += 3;
                        let x = self.unary()?;
                        return Ok(self.push(Node::Cast(to, x)));
                    }
                }
            }
        }
        self.postfix()
    }

    fn args(&mut self) -> Result<Vec<usize>, String> {
        let mut args = Vec::new();
        if self.eat(")") {
            return Ok(args);
        }
        loop {
            args.push(self.expr()?);
            if self.eat(")") {
                return Ok(args);
            }
            self.expect(",")?;
        }
    }

    fn postfix(&mut self) -> Result<usize, String> {
        let mut x = match self.toks.get(self.at).cloned() {
            Some(Tok::Num(n)) => {
                self.at += 1;
                let lit = number(&n)?;
                self.push(Node::Lit(lit))
            }
            Some(Tok::Str(s)) => {
                self.at += 1;
                self.push(Node::Lit(Lit::Str(s)))
            }
            Some(Tok::Chr(c)) => {
                self.at += 1;
                self.push(Node::Lit(Lit::Char(c)))
            }
            Some(Tok::Ident(name)) => {
                self.at += 1;
                match name.as_str() {
                    "true" => self.push(Node::Lit(Lit::Bool(true))),
                    "false" => self.push(Node::Lit(Lit::Bool(false))),
                    "null" => self.push(Node::Lit(Lit::Null)),
                    "this" => self.push(Node::This),
                    "new" | "typeof" | "nameof" | "await" => return Err(format!("'{name}' is not evaluated")),
                    _ if self.eat("(") => {
                        let args = self.args()?;
                        self.push(Node::Call(None, name, args))
                    }
                    _ => self.push(Node::Name(name)),
                }
            }
            Some(Tok::Op("(")) => {
                self.at += 1;
                let e = self.expr()?;
                self.expect(")")?;
                e
            }
            Some(t) => return Err(format!("unexpected {t:?}")),
            None => return Err(String::from("the expression ends too soon")),
        };
        loop {
            if self.eat(".") || self.eat("?.") {
                let Some(Tok::Ident(name)) = self.toks.get(self.at).cloned() else {
                    return Err(String::from("a name must follow '.'"));
                };
                self.at += 1;
                x = if self.eat("(") {
                    let args = self.args()?;
                    self.push(Node::Call(Some(x), name, args))
                } else {
                    self.push(Node::Member(x, name))
                };
            } else if self.eat("[") {
                let i = self.expr()?;
                self.expect("]")?;
                x = self.push(Node::Index(x, i));
            } else {
                break;
            }
        }
        Ok(x)
    }
}

/// Parses `text`; an error names what is wrong.
pub fn parse(text: &str) -> Result<Parsed, String> {
    let toks = lex(text)?;
    if toks.is_empty() {
        return Err(String::from("nothing to evaluate"));
    }
    let mut p = Parser { toks, at: 0, nodes: Vec::new() };
    let root = p.expr()?;
    if p.at != p.toks.len() {
        return Err(format!("cannot read '{}' after the expression", tok_text(&p.toks[p.at])));
    }
    Ok(Parsed { nodes: p.nodes, root })
}

fn tok_text(t: &Tok) -> String {
    match t {
        Tok::Num(n) | Tok::Ident(n) => n.clone(),
        Tok::Str(s) => format!("\"{s}\""),
        Tok::Chr(c) => format!("'{c}'"),
        Tok::Op(o) => o.to_string(),
    }
}

/// The dotted name a chain of names spells (`System.Math` for
/// `Member(Name(System), Math)`), for finding a type or a namespace.
pub fn dotted(parsed: &Parsed, node: usize) -> Option<String> {
    match &parsed.nodes[node] {
        Node::Name(n) => Some(n.clone()),
        Node::Member(base, n) => dotted(parsed, *base).map(|b| format!("{b}.{n}")),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn shape(text: &str) -> String {
        let p = parse(text).unwrap();
        fn go(p: &Parsed, n: usize) -> String {
            match &p.nodes[n] {
                Node::Lit(l) => format!("{l:?}"),
                Node::Name(s) => s.clone(),
                Node::This => String::from("this"),
                Node::Member(b, s) => format!("{}.{}", go(p, *b), s),
                Node::Index(b, i) => format!("{}[{}]", go(p, *b), go(p, *i)),
                Node::Call(t, s, a) => format!(
                    "{}{}({})",
                    t.map(|t| format!("{}.", go(p, t))).unwrap_or_default(),
                    s,
                    a.iter().map(|x| go(p, *x)).collect::<Vec<_>>().join(",")
                ),
                Node::Unary(u, x) => format!("({u:?} {})", go(p, *x)),
                Node::Binary(b, l, r) => format!("({} {b:?} {})", go(p, *l), go(p, *r)),
                Node::Cond(c, a, b) => format!("({} ? {} : {})", go(p, *c), go(p, *a), go(p, *b)),
                Node::Cast(t, x) => format!("(({t:?}) {})", go(p, *x)),
            }
        }
        go(&p, p.root)
    }

    #[test]
    fn precedence_and_shapes() {
        assert_eq!(shape("a + b * 2"), "(a Add (b Mul Int(2)))");
        assert_eq!(shape("(a + b) * 2"), "((a Add b) Mul Int(2))");
        assert_eq!(shape("x > 1 && y < 2 || z"), "(((x Gt Int(1)) AndAlso (y Lt Int(2))) OrElse z)");
        assert_eq!(shape("Math.Max(a, b.Length)"), "Math.Max(a,b.Length)");
        assert_eq!(shape("items[i + 1].Name"), "items[(i Add Int(1))].Name");
        assert_eq!(shape("-2147483648"), "Int(-2147483648)");
        assert_eq!(shape("(double)n / 3"), "(((Double) n) Div Int(3))");
        assert_eq!(shape("ok ? \"ya\" : \"tidak\""), "(ok ? Str(\"ya\") : Str(\"tidak\"))");
        assert_eq!(shape("Helper(2)"), "Helper(Int(2))");
        assert_eq!(shape("1.5e3"), "Double(1500.0)");
        assert_eq!(shape("0x10 << 2"), "(Int(16) Shl Int(2))");
        assert!(parse("a = 1").is_err());
        assert!(parse("new Foo()").is_err());
        assert!(parse("a +").is_err());
    }
}
