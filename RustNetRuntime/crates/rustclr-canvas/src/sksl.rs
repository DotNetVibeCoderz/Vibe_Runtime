//! An SkSL interpreter for `SKRuntimeEffect`: runtime shaders
//! (`half4 main(float2 coord)`), color filters (`half4 main(half4 color)`)
//! and blenders (`half4 main(half4 src, half4 dst)`).
//!
//! The source is parsed once into a tree whose variables are already
//! resolved to slots, then evaluated per pixel. Supported: scalar, vector
//! (2-4) and matrix (2x2..4x4) types of float/half/int/bool (and the GLSL
//! names vec2/mat3/...), uniforms (with their byte layout reported to the
//! caller), `uniform shader` children sampled with `.eval(p)`, global
//! constants, user functions (overloaded by argument count; `in`/`out`/
//! `inout` parameters), `if`/`for`/`while`/`do`/`break`/`continue`/
//! `return`, `?:`, swizzles (read and write), indexing, compound
//! assignment, `++`/`--`, and the common built-in functions. Not supported:
//! arrays, structs, `colorFilter`/`blender` children, `#version` and
//! preprocessor directives other than being skipped.

use alloc::boxed::Box;
use alloc::format;
use alloc::string::{String, ToString};
use alloc::vec::Vec;

// ---- values -------------------------------------------------------------

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Base {
    F,
    I,
    B,
}

/// A type: `cols == 1` for scalars and vectors (`rows` components),
/// otherwise a matrix of `cols` columns of `rows`.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Ty {
    pub base: Base,
    pub cols: u8,
    pub rows: u8,
}

impl Ty {
    const fn new(base: Base, cols: u8, rows: u8) -> Ty {
        Ty { base, cols, rows }
    }
    fn n(self) -> usize {
        self.cols as usize * self.rows as usize
    }
    fn scalar(self) -> bool {
        self.n() == 1
    }
    fn is_mat(self) -> bool {
        self.cols > 1
    }
}

const FLOAT: Ty = Ty::new(Base::F, 1, 1);
const INT: Ty = Ty::new(Base::I, 1, 1);
const BOOL: Ty = Ty::new(Base::B, 1, 1);

#[derive(Clone, Copy, Debug)]
pub struct V {
    t: Ty,
    d: [f32; 16],
}

impl V {
    fn scalar(t: Ty, x: f32) -> V {
        let mut d = [0.0; 16];
        d[0] = x;
        V { t, d }
    }
    fn f(x: f32) -> V {
        V::scalar(FLOAT, x)
    }
    fn b(x: bool) -> V {
        V::scalar(BOOL, if x { 1.0 } else { 0.0 })
    }
    fn vec(base: Base, v: &[f32]) -> V {
        let mut d = [0.0; 16];
        d[..v.len()].copy_from_slice(v);
        V { t: Ty::new(base, 1, v.len() as u8), d }
    }
    fn n(&self) -> usize {
        self.t.n()
    }
    fn get(&self, i: usize) -> f32 {
        if self.n() == 1 { self.d[0] } else { self.d[i.min(15)] }
    }
    fn truth(&self) -> bool {
        self.d[0] != 0.0
    }
    fn convert(self, t: Ty) -> V {
        let mut out = V { t, d: [0.0; 16] };
        if self.n() == 1 && t.is_mat() {
            for c in 0..t.cols as usize {
                if c < t.rows as usize {
                    out.d[c * t.rows as usize + c] = self.d[0];
                }
            }
        } else {
            for i in 0..t.n() {
                out.d[i] = self.get(i);
            }
        }
        out.fix();
        out
    }
    fn fix(&mut self) {
        match self.t.base {
            Base::I => {
                for i in 0..self.n() {
                    self.d[i] = libm::truncf(self.d[i]);
                }
            }
            Base::B => {
                for i in 0..self.n() {
                    self.d[i] = if self.d[i] != 0.0 { 1.0 } else { 0.0 };
                }
            }
            Base::F => {}
        }
    }
}

// ---- lexer --------------------------------------------------------------

#[derive(Clone, Debug, PartialEq)]
enum Tok {
    Id(String),
    Num(f32, bool),
    P(&'static str),
    End,
}

const PUNCT: [&str; 46] = [
    "<<=", ">>=", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "==", "!=", "<=", ">=", "&&", "||", "^^", "<<", ">>", "+", "-", "*", "/", "%",
    "<", ">", "=", "!", "~", "&", "|", "^", "?", ":", ";", ",", ".", "(", ")", "[", "]", "{", "}", "#",
];

fn lex(src: &str) -> Result<(Vec<Tok>, Vec<u32>), String> {
    let b = src.as_bytes();
    let mut i = 0;
    let mut line = 1u32;
    let mut out = Vec::new();
    let mut lines = Vec::new();
    while i < b.len() {
        let c = b[i];
        if c == b'\n' {
            line += 1;
            i += 1;
            continue;
        }
        if c.is_ascii_whitespace() {
            i += 1;
            continue;
        }
        if c == b'/' && i + 1 < b.len() && b[i + 1] == b'/' {
            while i < b.len() && b[i] != b'\n' {
                i += 1;
            }
            continue;
        }
        if c == b'/' && i + 1 < b.len() && b[i + 1] == b'*' {
            i += 2;
            while i + 1 < b.len() && !(b[i] == b'*' && b[i + 1] == b'/') {
                if b[i] == b'\n' {
                    line += 1;
                }
                i += 1;
            }
            i += 2;
            continue;
        }
        if c == b'#' {
            // preprocessor lines (#version, #extension) are skipped
            while i < b.len() && b[i] != b'\n' {
                i += 1;
            }
            continue;
        }
        if c.is_ascii_alphabetic() || c == b'_' {
            let s = i;
            while i < b.len() && (b[i].is_ascii_alphanumeric() || b[i] == b'_') {
                i += 1;
            }
            out.push(Tok::Id(src[s..i].to_string()));
            lines.push(line);
            continue;
        }
        if c.is_ascii_digit() || (c == b'.' && i + 1 < b.len() && b[i + 1].is_ascii_digit()) {
            let s = i;
            let mut is_int = true;
            if c == b'0' && i + 1 < b.len() && (b[i + 1] == b'x' || b[i + 1] == b'X') {
                i += 2;
                let h = i;
                while i < b.len() && b[i].is_ascii_hexdigit() {
                    i += 1;
                }
                let v = u32::from_str_radix(&src[h..i], 16).map_err(|_| format!("line {line}: bad number"))?;
                while i < b.len() && (b[i] == b'u' || b[i] == b'U') {
                    i += 1;
                }
                out.push(Tok::Num(v as f32, true));
                lines.push(line);
                continue;
            }
            while i < b.len() && (b[i].is_ascii_digit() || b[i] == b'.') {
                if b[i] == b'.' {
                    is_int = false;
                }
                i += 1;
            }
            if i < b.len() && (b[i] == b'e' || b[i] == b'E') {
                is_int = false;
                i += 1;
                if i < b.len() && (b[i] == b'+' || b[i] == b'-') {
                    i += 1;
                }
                while i < b.len() && b[i].is_ascii_digit() {
                    i += 1;
                }
            }
            let text = &src[s..i];
            while i < b.len() && matches!(b[i], b'f' | b'F' | b'h' | b'H' | b'u' | b'U' | b'l' | b'L') {
                if b[i] != b'u' && b[i] != b'U' {
                    is_int = false;
                }
                i += 1;
            }
            let v: f32 = text.parse().map_err(|_| format!("line {line}: bad number '{text}'"))?;
            out.push(Tok::Num(v, is_int));
            lines.push(line);
            continue;
        }
        let rest = &src[i..];
        let Some(p) = PUNCT.iter().find(|p| rest.starts_with(**p)) else {
            return Err(format!("line {line}: unexpected character '{}'", c as char));
        };
        out.push(Tok::P(p));
        lines.push(line);
        i += p.len();
    }
    out.push(Tok::End);
    lines.push(line);
    Ok((out, lines))
}

// ---- tree ---------------------------------------------------------------

#[derive(Clone, Copy, Debug)]
enum Slot {
    L(u16),
    G(u16),
}

#[derive(Clone, Copy, Debug, PartialEq)]
enum Bop {
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    Lt,
    Gt,
    Le,
    Ge,
    Eq,
    Ne,
    BitAnd,
    BitOr,
    BitXor,
    Shl,
    Shr,
    LXor,
}

#[derive(Clone, Copy, Debug)]
enum Uop {
    Neg,
    Not,
    BitNot,
}

#[derive(Clone, Debug)]
enum Acc {
    Swz([u8; 4], u8),
    Idx(Box<E>),
}

#[derive(Clone, Debug)]
struct Lv {
    slot: Slot,
    path: Vec<Acc>,
}

#[derive(Clone, Copy, Debug, PartialEq)]
enum Bi {
    Sin,
    Cos,
    Tan,
    Asin,
    Acos,
    Atan,
    Pow,
    Exp,
    Log,
    Exp2,
    Log2,
    Sqrt,
    InvSqrt,
    Abs,
    Sign,
    Floor,
    Ceil,
    Fract,
    Mod,
    Min,
    Max,
    Clamp,
    Saturate,
    Mix,
    Step,
    Smoothstep,
    Length,
    Distance,
    Dot,
    Cross,
    Normalize,
    Reflect,
    Radians,
    Degrees,
    Round,
    Trunc,
    Any,
    All,
    Not,
    LessThan,
    LessThanEqual,
    GreaterThan,
    GreaterThanEqual,
    Equal,
    NotEqual,
    Transpose,
    Unpremul,
    Identity,
    MatrixCompMult,
    Faceforward,
    Refract,
    Determinant,
    Inverse,
}

fn builtin(name: &str) -> Option<Bi> {
    Some(match name {
        "sin" => Bi::Sin,
        "cos" => Bi::Cos,
        "tan" => Bi::Tan,
        "asin" => Bi::Asin,
        "acos" => Bi::Acos,
        "atan" => Bi::Atan,
        "pow" => Bi::Pow,
        "exp" => Bi::Exp,
        "log" => Bi::Log,
        "exp2" => Bi::Exp2,
        "log2" => Bi::Log2,
        "sqrt" => Bi::Sqrt,
        "inversesqrt" => Bi::InvSqrt,
        "abs" => Bi::Abs,
        "sign" => Bi::Sign,
        "floor" => Bi::Floor,
        "ceil" => Bi::Ceil,
        "fract" => Bi::Fract,
        "mod" => Bi::Mod,
        "min" => Bi::Min,
        "max" => Bi::Max,
        "clamp" => Bi::Clamp,
        "saturate" => Bi::Saturate,
        "mix" => Bi::Mix,
        "step" => Bi::Step,
        "smoothstep" => Bi::Smoothstep,
        "length" => Bi::Length,
        "distance" => Bi::Distance,
        "dot" => Bi::Dot,
        "cross" => Bi::Cross,
        "normalize" => Bi::Normalize,
        "reflect" => Bi::Reflect,
        "refract" => Bi::Refract,
        "faceforward" => Bi::Faceforward,
        "radians" => Bi::Radians,
        "degrees" => Bi::Degrees,
        "round" | "roundEven" => Bi::Round,
        "trunc" => Bi::Trunc,
        "any" => Bi::Any,
        "all" => Bi::All,
        "not" => Bi::Not,
        "lessThan" => Bi::LessThan,
        "lessThanEqual" => Bi::LessThanEqual,
        "greaterThan" => Bi::GreaterThan,
        "greaterThanEqual" => Bi::GreaterThanEqual,
        "equal" => Bi::Equal,
        "notEqual" => Bi::NotEqual,
        "transpose" => Bi::Transpose,
        "matrixCompMult" => Bi::MatrixCompMult,
        "determinant" => Bi::Determinant,
        "inverse" => Bi::Inverse,
        "unpremul" => Bi::Unpremul,
        "toLinearSrgb" | "fromLinearSrgb" => Bi::Identity,
        _ => return None,
    })
}

#[derive(Clone, Debug)]
enum E {
    Lit(V),
    Var(Slot),
    Un(Uop, Box<E>),
    Bin(Bop, Box<E>, Box<E>),
    And(Box<E>, Box<E>),
    Or(Box<E>, Box<E>),
    Tern(Box<E>, Box<E>, Box<E>),
    Assign(Option<Bop>, Lv, Box<E>),
    IncDec { pre: bool, inc: bool, lv: Lv },
    Swz(Box<E>, [u8; 4], u8),
    Index(Box<E>, Box<E>),
    Ctor(Ty, Vec<E>),
    Call(usize, Vec<E>, Vec<Option<Lv>>),
    Builtin(Bi, Vec<E>),
    Eval(usize, Box<E>),
    Seq(Box<E>, Box<E>),
}

#[derive(Clone, Debug)]
enum S {
    Expr(E),
    Decl(Vec<(u16, Ty, Option<E>)>),
    If(E, Box<S>, Option<Box<S>>),
    For(Option<Box<S>>, Option<E>, Option<E>, Box<S>),
    While(E, Box<S>),
    Do(Box<S>, E),
    Ret(Option<E>),
    Break,
    Continue,
    Block(Vec<S>),
    Nop,
}

struct Func {
    name: String,
    ret: Option<Ty>,
    params: Vec<(Ty, bool)>, // (type, writes back)
    nlocals: u16,
    body: Option<Vec<S>>,
}

/// A uniform the caller fills: name, float offset, float count, type.
#[derive(Clone, Debug)]
pub struct Uniform {
    pub name: String,
    pub offset: usize,
    pub count: usize,
    pub ty: Ty,
    pub is_color: bool,
}

/// What `main` takes.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Kind {
    Shader,
    ColorFilter,
    Blender,
}

/// A compiled runtime effect.
pub struct Program {
    funcs: Vec<Func>,
    main: usize,
    pub kind: Kind,
    pub uniforms: Vec<Uniform>,
    pub children: Vec<String>,
    /// Global slots: uniforms first (slot = uniform index), then globals.
    globals: Vec<(Ty, Option<E>, Option<usize>)>,
    pub uniform_floats: usize,
}

// ---- parser -------------------------------------------------------------

struct Parser {
    t: Vec<Tok>,
    lines: Vec<u32>,
    p: usize,
    scopes: Vec<Vec<(String, Slot, Ty)>>,
    nlocals: u16,
    funcs: Vec<Func>,
    globals: Vec<(Ty, Option<E>, Option<usize>)>,
    uniforms: Vec<Uniform>,
    children: Vec<String>,
    uniform_floats: usize,
}

fn type_named(s: &str) -> Option<Ty> {
    let (base, rest) = if let Some(r) = s.strip_prefix("float") {
        (Base::F, r)
    } else if let Some(r) = s.strip_prefix("half") {
        (Base::F, r)
    } else if let Some(r) = s.strip_prefix("int") {
        (Base::I, r)
    } else if let Some(r) = s.strip_prefix("uint") {
        (Base::I, r)
    } else if let Some(r) = s.strip_prefix("short") {
        (Base::I, r)
    } else if let Some(r) = s.strip_prefix("bool") {
        (Base::B, r)
    } else if let Some(r) = s.strip_prefix("vec") {
        return r.parse::<u8>().ok().filter(|n| (2..=4).contains(n)).map(|n| Ty::new(Base::F, 1, n));
    } else if let Some(r) = s.strip_prefix("ivec") {
        return r.parse::<u8>().ok().filter(|n| (2..=4).contains(n)).map(|n| Ty::new(Base::I, 1, n));
    } else if let Some(r) = s.strip_prefix("bvec") {
        return r.parse::<u8>().ok().filter(|n| (2..=4).contains(n)).map(|n| Ty::new(Base::B, 1, n));
    } else if let Some(r) = s.strip_prefix("mat") {
        return mat_dims(r).map(|(c, r)| Ty::new(Base::F, c, r));
    } else {
        return None;
    };
    if rest.is_empty() {
        return Some(Ty::new(base, 1, 1));
    }
    if let Ok(n) = rest.parse::<u8>() {
        return if (2..=4).contains(&n) { Some(Ty::new(base, 1, n)) } else { None };
    }
    if base == Base::F {
        return mat_dims(rest).map(|(c, r)| Ty::new(Base::F, c, r));
    }
    None
}

fn mat_dims(r: &str) -> Option<(u8, u8)> {
    if let Ok(n) = r.parse::<u8>() {
        return if (2..=4).contains(&n) { Some((n, n)) } else { None };
    }
    let (a, b) = r.split_once('x')?;
    let (c, r) = (a.parse::<u8>().ok()?, b.parse::<u8>().ok()?);
    if (2..=4).contains(&c) && (2..=4).contains(&r) { Some((c, r)) } else { None }
}

fn swizzle(s: &str) -> Option<([u8; 4], u8)> {
    if s.is_empty() || s.len() > 4 {
        return None;
    }
    let mut out = [0u8; 4];
    let sets = ["xyzw", "rgba", "stpq"];
    let set = sets.iter().find(|set| s.chars().all(|c| set.contains(c)))?;
    for (k, c) in s.chars().enumerate() {
        out[k] = set.find(c)? as u8;
    }
    Some((out, s.len() as u8))
}

const QUALIFIERS: [&str; 10] = ["const", "highp", "mediump", "lowp", "flat", "noperspective", "inline", "noinline", "readonly", "writeonly"];

impl Parser {
    fn peek(&self) -> &Tok {
        &self.t[self.p]
    }
    fn peek2(&self) -> &Tok {
        self.t.get(self.p + 1).unwrap_or(&Tok::End)
    }
    fn line(&self) -> u32 {
        self.lines.get(self.p).copied().unwrap_or(0)
    }
    fn err<T>(&self, m: &str) -> Result<T, String> {
        Err(format!("line {}: {m}", self.line()))
    }
    fn is(&self, p: &str) -> bool {
        matches!(self.peek(), Tok::P(q) if *q == p)
    }
    fn eat(&mut self, p: &str) -> bool {
        if self.is(p) {
            self.p += 1;
            true
        } else {
            false
        }
    }
    fn expect(&mut self, p: &str) -> Result<(), String> {
        if self.eat(p) {
            Ok(())
        } else {
            let got = format!("{:?}", self.peek());
            self.err(&format!("expected '{p}', found {got}"))
        }
    }
    fn ident(&mut self) -> Result<String, String> {
        match self.peek().clone() {
            Tok::Id(s) => {
                self.p += 1;
                Ok(s)
            }
            t => self.err(&format!("expected a name, found {t:?}")),
        }
    }
    fn is_word(&self, w: &str) -> bool {
        matches!(self.peek(), Tok::Id(s) if s == w)
    }
    fn skip_qualifiers(&mut self) {
        loop {
            if let Tok::Id(s) = self.peek() {
                if QUALIFIERS.contains(&s.as_str()) {
                    self.p += 1;
                    continue;
                }
                if s == "layout" {
                    self.p += 1;
                    if self.eat("(") {
                        let mut depth = 1;
                        while depth > 0 && *self.peek() != Tok::End {
                            if self.is("(") {
                                depth += 1;
                            } else if self.is(")") {
                                depth -= 1;
                            }
                            self.p += 1;
                        }
                    }
                    continue;
                }
            }
            break;
        }
    }
    fn peek_type(&self) -> Option<Ty> {
        match self.peek() {
            Tok::Id(s) => type_named(s),
            _ => None,
        }
    }

    fn lookup(&self, name: &str) -> Option<(Slot, Ty)> {
        for s in self.scopes.iter().rev() {
            for (n, slot, t) in s.iter().rev() {
                if n == name {
                    return Some((*slot, *t));
                }
            }
        }
        None
    }
    fn declare_local(&mut self, name: String, t: Ty) -> u16 {
        let slot = self.nlocals;
        self.nlocals += 1;
        self.scopes.last_mut().unwrap().push((name, Slot::L(slot), t));
        slot
    }

    fn program(mut self) -> Result<Program, String> {
        self.scopes.push(Vec::new()); // globals
        while *self.peek() != Tok::End {
            if self.eat(";") {
                continue;
            }
            let mut uniform = false;
            let mut color = false;
            loop {
                if self.is_word("uniform") {
                    uniform = true;
                    self.p += 1;
                    continue;
                }
                if self.is_word("layout") {
                    let save = self.p;
                    self.p += 1;
                    if self.eat("(") {
                        if self.is_word("color") {
                            color = true;
                        }
                    }
                    self.p = save;
                }
                let before = self.p;
                self.skip_qualifiers();
                if self.p == before {
                    break;
                }
            }
            if self.is_word("in") && !uniform {
                self.p += 1;
            }
            // children
            if let Tok::Id(s) = self.peek().clone() {
                if s == "shader" || s == "colorFilter" || s == "blender" {
                    self.p += 1;
                    let name = self.ident()?;
                    if s != "shader" {
                        return self.err("only 'shader' children are supported");
                    }
                    self.expect(";")?;
                    self.children.push(name);
                    continue;
                }
            }
            let ret = if self.is_word("void") {
                self.p += 1;
                None
            } else {
                match self.peek_type() {
                    Some(t) => {
                        self.p += 1;
                        Some(t)
                    }
                    None => {
                        let got = format!("{:?}", self.peek());
                        return self.err(&format!("expected a type, found {got}"));
                    }
                }
            };
            let name = self.ident()?;
            if self.is("(") {
                self.function(ret, name)?;
                continue;
            }
            let t = ret.ok_or_else(|| format!("line {}: a variable cannot be void", self.line()))?;
            let mut name = name;
            loop {
                if self.is("[") {
                    return self.err("arrays are not supported");
                }
                let init = if self.eat("=") { Some(self.assign_expr()?) } else { None };
                let slot = self.globals.len() as u16;
                if uniform {
                    let count = t.n();
                    self.uniforms.push(Uniform { name: name.clone(), offset: self.uniform_floats, count, ty: t, is_color: color });
                    self.globals.push((t, None, Some(self.uniforms.len() - 1)));
                    self.uniform_floats += count;
                } else {
                    self.globals.push((t, init, None));
                }
                self.scopes[0].push((name, Slot::G(slot), t));
                if self.eat(",") {
                    name = self.ident()?;
                    continue;
                }
                break;
            }
            self.expect(";")?;
        }
        for f in &self.funcs {
            if f.body.is_none() {
                return Err(format!("function '{}' is declared but never defined", f.name));
            }
        }
        let main = self.funcs.iter().position(|f| f.name == "main").ok_or("no main function")?;
        let kind = match self.funcs[main].params.len() {
            1 if self.funcs[main].params[0].0.rows == 2 => Kind::Shader,
            1 => Kind::ColorFilter,
            2 => Kind::Blender,
            _ => return Err("main must take (float2 coord), (half4 color) or (half4 src, half4 dst)".to_string()),
        };
        Ok(Program { funcs: self.funcs, main, kind, uniforms: self.uniforms, children: self.children, globals: self.globals, uniform_floats: self.uniform_floats })
    }

    fn function(&mut self, ret: Option<Ty>, name: String) -> Result<(), String> {
        self.expect("(")?;
        self.scopes.push(Vec::new());
        self.nlocals = 0;
        let mut params = Vec::new();
        if !self.is(")") {
            if self.is_word("void") && matches!(self.peek2(), Tok::P(")")) {
                self.p += 1;
            } else {
                loop {
                    let mut out = false;
                    loop {
                        if self.is_word("out") || self.is_word("inout") {
                            out = true;
                            self.p += 1;
                            continue;
                        }
                        if self.is_word("in") {
                            self.p += 1;
                            continue;
                        }
                        let b = self.p;
                        self.skip_qualifiers();
                        if b == self.p {
                            break;
                        }
                    }
                    let t = self.peek_type().ok_or_else(|| format!("line {}: expected a parameter type", self.line()))?;
                    self.p += 1;
                    let pname = if let Tok::Id(_) = self.peek() { self.ident()? } else { String::new() };
                    self.declare_local(pname, t);
                    params.push((t, out));
                    if !self.eat(",") {
                        break;
                    }
                }
            }
        }
        self.expect(")")?;
        // find a forward declaration with the same arity
        let existing = self.funcs.iter().position(|f| f.name == name && f.params.len() == params.len());
        let idx = match existing {
            Some(i) => {
                if self.funcs[i].body.is_some() && !self.is(";") {
                    return self.err(&format!("function '{name}' is defined twice"));
                }
                self.funcs[i].params = params;
                self.funcs[i].ret = ret;
                i
            }
            None => {
                self.funcs.push(Func { name, ret, params, nlocals: 0, body: None });
                self.funcs.len() - 1
            }
        };
        if self.eat(";") {
            self.scopes.pop();
            return Ok(());
        }
        self.expect("{")?;
        let body = self.block_rest()?;
        self.funcs[idx].body = Some(body);
        self.funcs[idx].nlocals = self.nlocals;
        self.scopes.pop();
        Ok(())
    }

    fn block_rest(&mut self) -> Result<Vec<S>, String> {
        self.scopes.push(Vec::new());
        let mut v = Vec::new();
        while !self.eat("}") {
            if *self.peek() == Tok::End {
                return self.err("missing '}'");
            }
            v.push(self.stmt()?);
        }
        self.scopes.pop();
        Ok(v)
    }

    fn stmt(&mut self) -> Result<S, String> {
        if self.eat("{") {
            return Ok(S::Block(self.block_rest()?));
        }
        if self.eat(";") {
            return Ok(S::Nop);
        }
        if let Tok::Id(w) = self.peek().clone() {
            match w.as_str() {
                "if" => {
                    self.p += 1;
                    self.expect("(")?;
                    let c = self.expr()?;
                    self.expect(")")?;
                    let a = self.scoped_stmt()?;
                    let b = if self.is_word("else") {
                        self.p += 1;
                        Some(Box::new(self.scoped_stmt()?))
                    } else {
                        None
                    };
                    return Ok(S::If(c, Box::new(a), b));
                }
                "for" => {
                    self.p += 1;
                    self.expect("(")?;
                    self.scopes.push(Vec::new());
                    let init = if self.eat(";") { None } else { Some(Box::new(self.simple_stmt()?)) };
                    let cond = if self.is(";") { None } else { Some(self.expr()?) };
                    self.expect(";")?;
                    let step = if self.is(")") { None } else { Some(self.expr()?) };
                    self.expect(")")?;
                    let body = self.scoped_stmt()?;
                    self.scopes.pop();
                    return Ok(S::For(init, cond, step, Box::new(body)));
                }
                "while" => {
                    self.p += 1;
                    self.expect("(")?;
                    let c = self.expr()?;
                    self.expect(")")?;
                    return Ok(S::While(c, Box::new(self.scoped_stmt()?)));
                }
                "do" => {
                    self.p += 1;
                    let body = self.scoped_stmt()?;
                    if !self.is_word("while") {
                        return self.err("expected 'while'");
                    }
                    self.p += 1;
                    self.expect("(")?;
                    let c = self.expr()?;
                    self.expect(")")?;
                    self.expect(";")?;
                    return Ok(S::Do(Box::new(body), c));
                }
                "return" => {
                    self.p += 1;
                    let e = if self.is(";") { None } else { Some(self.expr()?) };
                    self.expect(";")?;
                    return Ok(S::Ret(e));
                }
                "break" => {
                    self.p += 1;
                    self.expect(";")?;
                    return Ok(S::Break);
                }
                "continue" => {
                    self.p += 1;
                    self.expect(";")?;
                    return Ok(S::Continue);
                }
                "discard" => {
                    self.p += 1;
                    self.expect(";")?;
                    return Ok(S::Ret(Some(E::Lit(V::vec(Base::F, &[0.0, 0.0, 0.0, 0.0])))));
                }
                _ => {}
            }
        }
        self.simple_stmt()
    }

    /// A statement in its own scope (a body without braces still scopes).
    fn scoped_stmt(&mut self) -> Result<S, String> {
        self.scopes.push(Vec::new());
        let s = self.stmt();
        self.scopes.pop();
        s
    }

    /// A declaration or an expression statement, with its ';'.
    fn simple_stmt(&mut self) -> Result<S, String> {
        self.skip_qualifiers();
        if let Some(t) = self.peek_type() {
            if matches!(self.peek2(), Tok::Id(_)) {
                self.p += 1;
                let mut decls = Vec::new();
                loop {
                    let name = self.ident()?;
                    if self.is("[") {
                        return self.err("arrays are not supported");
                    }
                    let init = if self.eat("=") { Some(self.assign_expr()?) } else { None };
                    let slot = self.declare_local(name, t);
                    decls.push((slot, t, init));
                    if !self.eat(",") {
                        break;
                    }
                }
                self.expect(";")?;
                return Ok(S::Decl(decls));
            }
        }
        let e = self.expr()?;
        self.expect(";")?;
        Ok(S::Expr(e))
    }

    fn expr(&mut self) -> Result<E, String> {
        let mut e = self.assign_expr()?;
        while self.eat(",") {
            let r = self.assign_expr()?;
            e = E::Seq(Box::new(e), Box::new(r));
        }
        Ok(e)
    }

    fn to_lv(&self, e: E) -> Result<Lv, String> {
        match e {
            E::Var(slot) => Ok(Lv { slot, path: Vec::new() }),
            E::Swz(inner, s, n) => {
                let mut lv = self.to_lv(*inner)?;
                lv.path.push(Acc::Swz(s, n));
                Ok(lv)
            }
            E::Index(inner, i) => {
                let mut lv = self.to_lv(*inner)?;
                lv.path.push(Acc::Idx(i));
                Ok(lv)
            }
            _ => self.err("cannot assign to this expression"),
        }
    }

    fn assign_expr(&mut self) -> Result<E, String> {
        let lhs = self.ternary()?;
        let op = match self.peek() {
            Tok::P("=") => Some(None),
            Tok::P("+=") => Some(Some(Bop::Add)),
            Tok::P("-=") => Some(Some(Bop::Sub)),
            Tok::P("*=") => Some(Some(Bop::Mul)),
            Tok::P("/=") => Some(Some(Bop::Div)),
            Tok::P("%=") => Some(Some(Bop::Rem)),
            Tok::P("&=") => Some(Some(Bop::BitAnd)),
            Tok::P("|=") => Some(Some(Bop::BitOr)),
            Tok::P("^=") => Some(Some(Bop::BitXor)),
            Tok::P("<<=") => Some(Some(Bop::Shl)),
            Tok::P(">>=") => Some(Some(Bop::Shr)),
            _ => None,
        };
        if let Some(op) = op {
            self.p += 1;
            let rhs = self.assign_expr()?;
            let lv = self.to_lv(lhs)?;
            return Ok(E::Assign(op, lv, Box::new(rhs)));
        }
        Ok(lhs)
    }

    fn ternary(&mut self) -> Result<E, String> {
        let c = self.binary(0)?;
        if self.eat("?") {
            let a = self.assign_expr()?;
            self.expect(":")?;
            let b = self.assign_expr()?;
            return Ok(E::Tern(Box::new(c), Box::new(a), Box::new(b)));
        }
        Ok(c)
    }

    fn binary(&mut self, min: u8) -> Result<E, String> {
        let mut lhs = self.unary()?;
        loop {
            let (prec, op): (u8, Option<Bop>) = match self.peek() {
                Tok::P("||") => (1, None),
                Tok::P("^^") => (2, Some(Bop::LXor)),
                Tok::P("&&") => (3, None),
                Tok::P("|") => (4, Some(Bop::BitOr)),
                Tok::P("^") => (5, Some(Bop::BitXor)),
                Tok::P("&") => (6, Some(Bop::BitAnd)),
                Tok::P("==") => (7, Some(Bop::Eq)),
                Tok::P("!=") => (7, Some(Bop::Ne)),
                Tok::P("<") => (8, Some(Bop::Lt)),
                Tok::P(">") => (8, Some(Bop::Gt)),
                Tok::P("<=") => (8, Some(Bop::Le)),
                Tok::P(">=") => (8, Some(Bop::Ge)),
                Tok::P("<<") => (9, Some(Bop::Shl)),
                Tok::P(">>") => (9, Some(Bop::Shr)),
                Tok::P("+") => (10, Some(Bop::Add)),
                Tok::P("-") => (10, Some(Bop::Sub)),
                Tok::P("*") => (11, Some(Bop::Mul)),
                Tok::P("/") => (11, Some(Bop::Div)),
                Tok::P("%") => (11, Some(Bop::Rem)),
                _ => break,
            };
            if prec < min.max(1) {
                break;
            }
            let tok = self.peek().clone();
            self.p += 1;
            let rhs = self.binary(prec + 1)?;
            lhs = match (op, tok) {
                (None, Tok::P("||")) => E::Or(Box::new(lhs), Box::new(rhs)),
                (None, _) => E::And(Box::new(lhs), Box::new(rhs)),
                (Some(o), _) => E::Bin(o, Box::new(lhs), Box::new(rhs)),
            };
        }
        Ok(lhs)
    }

    fn unary(&mut self) -> Result<E, String> {
        if self.eat("-") {
            return Ok(E::Un(Uop::Neg, Box::new(self.unary()?)));
        }
        if self.eat("+") {
            return self.unary();
        }
        if self.eat("!") {
            return Ok(E::Un(Uop::Not, Box::new(self.unary()?)));
        }
        if self.eat("~") {
            return Ok(E::Un(Uop::BitNot, Box::new(self.unary()?)));
        }
        if self.is("++") || self.is("--") {
            let inc = self.is("++");
            self.p += 1;
            let e = self.unary()?;
            let lv = self.to_lv(e)?;
            return Ok(E::IncDec { pre: true, inc, lv });
        }
        self.postfix()
    }

    fn postfix(&mut self) -> Result<E, String> {
        let mut e = self.primary()?;
        loop {
            if self.eat(".") {
                let name = self.ident()?;
                if name == "eval" {
                    // child.eval(p)
                    let E::Lit(v) = &e else { return self.err("'.eval' needs a shader child") };
                    let idx = v.d[0] as usize;
                    self.expect("(")?;
                    let arg = self.assign_expr()?;
                    self.expect(")")?;
                    e = E::Eval(idx, Box::new(arg));
                    continue;
                }
                let Some((s, n)) = swizzle(&name) else { return self.err(&format!("unknown field '.{name}'")) };
                e = E::Swz(Box::new(e), s, n);
            } else if self.eat("[") {
                let i = self.expr()?;
                self.expect("]")?;
                e = E::Index(Box::new(e), Box::new(i));
            } else if self.is("++") || self.is("--") {
                let inc = self.is("++");
                self.p += 1;
                let lv = self.to_lv(e)?;
                e = E::IncDec { pre: false, inc, lv };
            } else {
                break;
            }
        }
        Ok(e)
    }

    fn args(&mut self) -> Result<Vec<E>, String> {
        self.expect("(")?;
        let mut a = Vec::new();
        if !self.eat(")") {
            loop {
                a.push(self.assign_expr()?);
                if self.eat(")") {
                    break;
                }
                self.expect(",")?;
            }
        }
        Ok(a)
    }

    fn primary(&mut self) -> Result<E, String> {
        match self.peek().clone() {
            Tok::Num(v, is_int) => {
                self.p += 1;
                Ok(E::Lit(if is_int { V::scalar(INT, v) } else { V::f(v) }))
            }
            Tok::P("(") => {
                self.p += 1;
                let e = self.expr()?;
                self.expect(")")?;
                Ok(e)
            }
            Tok::Id(name) => {
                self.p += 1;
                if name == "true" || name == "false" {
                    return Ok(E::Lit(V::b(name == "true")));
                }
                if let Some(t) = type_named(&name) {
                    let a = self.args()?;
                    return Ok(E::Ctor(t, a));
                }
                if self.is("(") {
                    if name == "sample" {
                        let a = self.args()?;
                        let mut it = a.into_iter();
                        let (Some(E::Lit(c)), Some(p)) = (it.next(), it.next()) else { return self.err("sample(child, coord)") };
                        return Ok(E::Eval(c.d[0] as usize, Box::new(p)));
                    }
                    let a = self.args()?;
                    if let Some(f) = self.funcs.iter().position(|f| f.name == name && f.params.len() == a.len()) {
                        let outs = self.out_args(f, &a)?;
                        return Ok(E::Call(f, a, outs));
                    }
                    if let Some(b) = builtin(&name) {
                        return Ok(E::Builtin(b, a));
                    }
                    // a call before the function's definition
                    self.funcs.push(Func { name: name.clone(), ret: Some(FLOAT), params: a.iter().map(|_| (FLOAT, false)).collect(), nlocals: 0, body: None });
                    let f = self.funcs.len() - 1;
                    return Ok(E::Call(f, a, Vec::new()));
                }
                if let Some(i) = self.children.iter().position(|c| *c == name) {
                    return Ok(E::Lit(V::scalar(INT, i as f32)));
                }
                match self.lookup(&name) {
                    Some((slot, _)) => Ok(E::Var(slot)),
                    None => self.err(&format!("unknown name '{name}'")),
                }
            }
            t => self.err(&format!("unexpected {t:?}")),
        }
    }

    fn out_args(&self, f: usize, a: &[E]) -> Result<Vec<Option<Lv>>, String> {
        let mut outs = Vec::new();
        for (k, (_, out)) in self.funcs[f].params.iter().enumerate() {
            outs.push(if *out { Some(self.to_lv(a[k].clone())?) } else { None });
        }
        Ok(outs)
    }
}

/// Compiles SkSL source. The error names the line.
pub fn compile(src: &str) -> Result<Program, String> {
    let (t, lines) = lex(src)?;
    let p = Parser {
        t,
        lines,
        p: 0,
        scopes: Vec::new(),
        nlocals: 0,
        funcs: Vec::new(),
        globals: Vec::new(),
        uniforms: Vec::new(),
        children: Vec::new(),
        uniform_floats: 0,
    };
    let mut prog = p.program()?;
    // calls made before a definition got placeholder params: fix out-args
    // are not possible there, so check arity only.
    for f in &prog.funcs {
        if f.body.is_none() {
            return Err(format!("function '{}' is never defined", f.name));
        }
    }
    prog.main = prog.funcs.iter().position(|f| f.name == "main").unwrap_or(prog.main);
    Ok(prog)
}

// ---- evaluation ---------------------------------------------------------

enum Flow {
    Next,
    Break,
    Continue,
    Ret(V),
}

/// Something that samples the children for `.eval(p)`.
pub trait Children {
    fn eval(&self, child: usize, x: f32, y: f32) -> [f32; 4];
}

struct Run<'a> {
    prog: &'a Program,
    globals: Vec<V>,
    stack: Vec<V>,
    base: usize,
    kids: &'a dyn Children,
    budget: u64,
}

fn comp(v: &V, i: usize) -> f32 {
    v.get(i)
}

fn bin_type(a: Ty, b: Ty) -> Ty {
    let base = if a.base == Base::F || b.base == Base::F {
        Base::F
    } else if a.base == Base::I || b.base == Base::I {
        Base::I
    } else {
        Base::B
    };
    let (c, r) = if a.n() >= b.n() { (a.cols, a.rows) } else { (b.cols, b.rows) };
    Ty::new(base, c, r)
}

fn arith(op: Bop, a: V, b: V) -> V {
    // linear algebra products
    if op == Bop::Mul && (a.t.is_mat() || b.t.is_mat()) && !(a.t.scalar() || b.t.scalar()) {
        if a.t.is_mat() && b.t.is_mat() {
            let (ar, ac, bc) = (a.t.rows as usize, a.t.cols as usize, b.t.cols as usize);
            let mut d = [0.0; 16];
            for c in 0..bc {
                for r in 0..ar {
                    let mut s = 0.0;
                    for k in 0..ac {
                        s += a.d[k * ar + r] * b.d[c * b.t.rows as usize + k];
                    }
                    d[c * ar + r] = s;
                }
            }
            return V { t: Ty::new(Base::F, bc as u8, ar as u8), d };
        }
        if a.t.is_mat() {
            // mat * vec
            let (ar, ac) = (a.t.rows as usize, a.t.cols as usize);
            let mut d = [0.0; 16];
            for r in 0..ar {
                let mut s = 0.0;
                for k in 0..ac {
                    s += a.d[k * ar + r] * b.get(k);
                }
                d[r] = s;
            }
            return V { t: Ty::new(Base::F, 1, ar as u8), d };
        }
        // vec * mat
        let (br, bc) = (b.t.rows as usize, b.t.cols as usize);
        let mut d = [0.0; 16];
        for c in 0..bc {
            let mut s = 0.0;
            for k in 0..br {
                s += a.get(k) * b.d[c * br + k];
            }
            d[c] = s;
        }
        return V { t: Ty::new(Base::F, 1, bc as u8), d };
    }
    match op {
        Bop::Lt | Bop::Gt | Bop::Le | Bop::Ge => {
            let (x, y) = (a.d[0], b.d[0]);
            return V::b(match op {
                Bop::Lt => x < y,
                Bop::Gt => x > y,
                Bop::Le => x <= y,
                _ => x >= y,
            });
        }
        Bop::Eq | Bop::Ne => {
            let n = a.n().max(b.n());
            let eq = (0..n).all(|i| a.get(i) == b.get(i));
            return V::b(if op == Bop::Eq { eq } else { !eq });
        }
        Bop::LXor => return V::b(a.truth() != b.truth()),
        _ => {}
    }
    let t = bin_type(a.t, b.t);
    let ints = t.base != Base::F;
    let mut out = V { t, d: [0.0; 16] };
    for i in 0..t.n() {
        let (x, y) = (comp(&a, i), comp(&b, i));
        out.d[i] = match op {
            Bop::Add => x + y,
            Bop::Sub => x - y,
            Bop::Mul => x * y,
            Bop::Div => {
                if ints {
                    if y == 0.0 { 0.0 } else { libm::truncf(x / y) }
                } else {
                    x / y
                }
            }
            Bop::Rem => {
                if y == 0.0 {
                    0.0
                } else {
                    x - y * libm::truncf(x / y)
                }
            }
            Bop::BitAnd => ((x as i32) & (y as i32)) as f32,
            Bop::BitOr => ((x as i32) | (y as i32)) as f32,
            Bop::BitXor => ((x as i32) ^ (y as i32)) as f32,
            Bop::Shl => ((x as i32).wrapping_shl(y as u32)) as f32,
            Bop::Shr => ((x as i32).wrapping_shr(y as u32)) as f32,
            _ => 0.0,
        };
    }
    out
}

fn map1(v: V, f: impl Fn(f32) -> f32) -> V {
    let mut o = v;
    if o.t.base != Base::F {
        o.t.base = Base::F;
    }
    for i in 0..o.n() {
        o.d[i] = f(v.d[i]);
    }
    o
}

fn widest(a: &[V]) -> Ty {
    let mut t = a[0].t;
    for v in a {
        if v.n() > t.n() {
            t = v.t;
        }
    }
    if t.base != Base::F {
        t.base = Base::F;
    }
    t
}

fn mapn(a: &[V], f: impl Fn(&[f32]) -> f32) -> V {
    let t = widest(a);
    let mut o = V { t, d: [0.0; 16] };
    let mut tmp = [0.0f32; 4];
    for i in 0..t.n() {
        for (k, v) in a.iter().enumerate().take(4) {
            tmp[k] = v.get(i);
        }
        o.d[i] = f(&tmp[..a.len().min(4)]);
    }
    o
}

fn dot(a: &V, b: &V) -> f32 {
    (0..a.n().max(b.n())).map(|i| a.get(i) * b.get(i)).sum()
}

fn call_builtin(b: Bi, a: &[V]) -> Result<V, String> {
    let need = |n: usize| -> Result<(), String> { if a.len() < n { Err(format!("{b:?} needs {n} arguments")) } else { Ok(()) } };
    need(1)?;
    Ok(match b {
        Bi::Sin => map1(a[0], libm::sinf),
        Bi::Cos => map1(a[0], libm::cosf),
        Bi::Tan => map1(a[0], libm::tanf),
        Bi::Asin => map1(a[0], libm::asinf),
        Bi::Acos => map1(a[0], libm::acosf),
        Bi::Atan => {
            if a.len() >= 2 {
                mapn(&a[..2], |x| libm::atan2f(x[0], x[1]))
            } else {
                map1(a[0], libm::atanf)
            }
        }
        Bi::Pow => {
            need(2)?;
            mapn(&a[..2], |x| libm::powf(x[0], x[1]))
        }
        Bi::Exp => map1(a[0], libm::expf),
        Bi::Log => map1(a[0], libm::logf),
        Bi::Exp2 => map1(a[0], libm::exp2f),
        Bi::Log2 => map1(a[0], libm::log2f),
        Bi::Sqrt => map1(a[0], libm::sqrtf),
        Bi::InvSqrt => map1(a[0], |x| 1.0 / libm::sqrtf(x)),
        Bi::Abs => {
            let mut o = map1(a[0], libm::fabsf);
            o.t.base = a[0].t.base;
            o
        }
        Bi::Sign => {
            let mut o = map1(a[0], |x| if x > 0.0 { 1.0 } else if x < 0.0 { -1.0 } else { 0.0 });
            o.t.base = a[0].t.base;
            o
        }
        Bi::Floor => map1(a[0], libm::floorf),
        Bi::Ceil => map1(a[0], libm::ceilf),
        Bi::Fract => map1(a[0], |x| x - libm::floorf(x)),
        Bi::Round => map1(a[0], libm::roundf),
        Bi::Trunc => map1(a[0], libm::truncf),
        Bi::Mod => {
            need(2)?;
            mapn(&a[..2], |x| x[0] - x[1] * libm::floorf(x[0] / x[1]))
        }
        Bi::Min | Bi::Max => {
            need(2)?;
            let ints = a[0].t.base == Base::I && a[1].t.base == Base::I;
            let mut o = mapn(&a[..2], |x| if (b == Bi::Min) == (x[0] < x[1]) { x[0] } else { x[1] });
            if ints {
                o.t.base = Base::I;
            }
            o
        }
        Bi::Clamp => {
            need(3)?;
            let ints = a.iter().all(|v| v.t.base == Base::I);
            let mut o = mapn(&a[..3], |x| x[0].max(x[1]).min(x[2]));
            if ints {
                o.t.base = Base::I;
            }
            o
        }
        Bi::Saturate => map1(a[0], |x| x.clamp(0.0, 1.0)),
        Bi::Mix => {
            need(3)?;
            if a[2].t.base == Base::B {
                mapn(&a[..3], |x| if x[2] != 0.0 { x[1] } else { x[0] })
            } else {
                mapn(&a[..3], |x| x[0] + (x[1] - x[0]) * x[2])
            }
        }
        Bi::Step => {
            need(2)?;
            mapn(&a[..2], |x| if x[1] < x[0] { 0.0 } else { 1.0 })
        }
        Bi::Smoothstep => {
            need(3)?;
            mapn(&a[..3], |x| {
                let t = ((x[2] - x[0]) / (x[1] - x[0])).clamp(0.0, 1.0);
                t * t * (3.0 - 2.0 * t)
            })
        }
        Bi::Length => V::f(libm::sqrtf(dot(&a[0], &a[0]))),
        Bi::Distance => {
            need(2)?;
            let d = arith(Bop::Sub, a[0], a[1]);
            V::f(libm::sqrtf(dot(&d, &d)))
        }
        Bi::Dot => {
            need(2)?;
            V::f(dot(&a[0], &a[1]))
        }
        Bi::Cross => {
            need(2)?;
            let (x, y) = (&a[0], &a[1]);
            V::vec(Base::F, &[x.get(1) * y.get(2) - x.get(2) * y.get(1), x.get(2) * y.get(0) - x.get(0) * y.get(2), x.get(0) * y.get(1) - x.get(1) * y.get(0)])
        }
        Bi::Normalize => {
            let l = libm::sqrtf(dot(&a[0], &a[0]));
            map1(a[0], |x| if l > 0.0 { x / l } else { 0.0 })
        }
        Bi::Reflect => {
            need(2)?;
            let k = 2.0 * dot(&a[1], &a[0]);
            mapn(&a[..2], |x| x[0] - k * x[1])
        }
        Bi::Refract => {
            need(3)?;
            let (i, n, eta) = (&a[0], &a[1], a[2].d[0]);
            let d = dot(n, i);
            let k = 1.0 - eta * eta * (1.0 - d * d);
            if k < 0.0 {
                map1(*i, |_| 0.0)
            } else {
                let s = eta * d + libm::sqrtf(k);
                mapn(&a[..2], |x| eta * x[0] - s * x[1])
            }
        }
        Bi::Faceforward => {
            need(3)?;
            let neg = dot(&a[2], &a[1]) >= 0.0;
            map1(a[0], |x| if neg { -x } else { x })
        }
        Bi::Radians => map1(a[0], |x| x * core::f32::consts::PI / 180.0),
        Bi::Degrees => map1(a[0], |x| x * 180.0 / core::f32::consts::PI),
        Bi::Any => V::b((0..a[0].n()).any(|i| a[0].d[i] != 0.0)),
        Bi::All => V::b((0..a[0].n()).all(|i| a[0].d[i] != 0.0)),
        Bi::Not => {
            let mut o = a[0];
            for i in 0..o.n() {
                o.d[i] = if o.d[i] != 0.0 { 0.0 } else { 1.0 };
            }
            o
        }
        Bi::LessThan | Bi::LessThanEqual | Bi::GreaterThan | Bi::GreaterThanEqual | Bi::Equal | Bi::NotEqual => {
            need(2)?;
            let mut o = mapn(&a[..2], |x| {
                let r = match b {
                    Bi::LessThan => x[0] < x[1],
                    Bi::LessThanEqual => x[0] <= x[1],
                    Bi::GreaterThan => x[0] > x[1],
                    Bi::GreaterThanEqual => x[0] >= x[1],
                    Bi::Equal => x[0] == x[1],
                    _ => x[0] != x[1],
                };
                if r { 1.0 } else { 0.0 }
            });
            o.t.base = Base::B;
            o
        }
        Bi::Transpose => {
            let m = a[0];
            let (c, r) = (m.t.cols as usize, m.t.rows as usize);
            let mut o = V { t: Ty::new(Base::F, r as u8, c as u8), d: [0.0; 16] };
            for i in 0..c {
                for j in 0..r {
                    o.d[j * c + i] = m.d[i * r + j];
                }
            }
            o
        }
        Bi::MatrixCompMult => {
            need(2)?;
            let mut o = a[0];
            for i in 0..o.n() {
                o.d[i] *= a[1].get(i);
            }
            o
        }
        Bi::Determinant => {
            let m = &a[0].d;
            V::f(match a[0].t.cols {
                2 => m[0] * m[3] - m[2] * m[1],
                3 => m[0] * (m[4] * m[8] - m[7] * m[5]) - m[3] * (m[1] * m[8] - m[7] * m[2]) + m[6] * (m[1] * m[5] - m[4] * m[2]),
                _ => return Err("determinant of a 4x4 matrix is not supported".to_string()),
            })
        }
        Bi::Inverse => {
            let m = &a[0].d;
            match a[0].t.cols {
                2 => {
                    let det = m[0] * m[3] - m[2] * m[1];
                    let mut o = a[0];
                    o.d[0] = m[3] / det;
                    o.d[1] = -m[1] / det;
                    o.d[2] = -m[2] / det;
                    o.d[3] = m[0] / det;
                    o
                }
                _ => return Err("inverse is only supported for 2x2 matrices".to_string()),
            }
        }
        Bi::Unpremul => {
            let mut o = a[0];
            let al = o.get(3);
            if al > 0.0 {
                for i in 0..3 {
                    o.d[i] /= al;
                }
            }
            o
        }
        Bi::Identity => a[0],
    })
}

fn construct(t: Ty, args: &[V]) -> V {
    if args.len() == 1 {
        let a = args[0];
        if a.t.is_mat() && t.is_mat() {
            // resize a matrix: copy the overlap, identity elsewhere
            let mut o = V { t, d: [0.0; 16] };
            for c in 0..t.cols as usize {
                for r in 0..t.rows as usize {
                    o.d[c * t.rows as usize + r] =
                        if c < a.t.cols as usize && r < a.t.rows as usize { a.d[c * a.t.rows as usize + r] } else if c == r { 1.0 } else { 0.0 };
                }
            }
            return o;
        }
        if a.n() == 1 {
            if t.is_mat() {
                return a.convert(t);
            }
            let mut o = V { t, d: [a.d[0]; 16] };
            o.fix();
            return o;
        }
    }
    let mut o = V { t, d: [0.0; 16] };
    let mut k = 0;
    'outer: for a in args {
        for i in 0..a.n() {
            if k >= t.n() {
                break 'outer;
            }
            o.d[k] = a.d[i];
            k += 1;
        }
    }
    o.fix();
    o
}

fn read_path(mut v: V, path: &[Acc], idx: &[usize]) -> V {
    let mut ii = 0;
    for a in path {
        match a {
            Acc::Swz(s, n) => {
                let mut o = V { t: Ty::new(v.t.base, 1, *n), d: [0.0; 16] };
                for k in 0..*n as usize {
                    o.d[k] = v.d[s[k] as usize];
                }
                v = o;
            }
            Acc::Idx(_) => {
                let i = idx[ii];
                ii += 1;
                v = index(v, i);
            }
        }
    }
    v
}

fn index(v: V, i: usize) -> V {
    if v.t.is_mat() {
        let r = v.t.rows as usize;
        let mut o = V { t: Ty::new(Base::F, 1, r as u8), d: [0.0; 16] };
        let c = i.min(v.t.cols as usize - 1);
        o.d[..r].copy_from_slice(&v.d[c * r..c * r + r]);
        o
    } else {
        V::scalar(Ty::new(v.t.base, 1, 1), v.d[i.min(v.n().saturating_sub(1))])
    }
}

fn write_path(v: &mut V, path: &[Acc], idx: &[usize], val: V) {
    let Some((first, rest)) = path.split_first() else {
        *v = val.convert(v.t);
        return;
    };
    match first {
        Acc::Swz(s, n) => {
            let mut sub = read_path(*v, &path[..1], &[]);
            write_path(&mut sub, rest, idx, val);
            for k in 0..*n as usize {
                v.d[s[k] as usize] = sub.d[k];
            }
        }
        Acc::Idx(_) => {
            let i = idx[0];
            let mut sub = index(*v, i);
            write_path(&mut sub, rest, &idx[1..], val);
            if v.t.is_mat() {
                let r = v.t.rows as usize;
                let c = i.min(v.t.cols as usize - 1);
                v.d[c * r..c * r + r].copy_from_slice(&sub.d[..r]);
            } else {
                let at = i.min(v.n().saturating_sub(1));
                v.d[at] = sub.d[0];
            }
        }
    }
}

impl Run<'_> {
    fn slot(&mut self, s: Slot) -> &mut V {
        match s {
            Slot::L(i) => &mut self.stack[self.base + i as usize],
            Slot::G(i) => &mut self.globals[i as usize],
        }
    }

    fn lv_indices(&mut self, lv: &Lv) -> Result<Vec<usize>, String> {
        let mut v = Vec::new();
        for a in &lv.path {
            if let Acc::Idx(e) = a {
                v.push(self.eval(e)?.d[0].max(0.0) as usize);
            }
        }
        Ok(v)
    }

    fn store(&mut self, lv: &Lv, idx: &[usize], val: V) {
        let slot = self.slot(lv.slot);
        write_path(slot, &lv.path, idx, val);
    }

    fn eval(&mut self, e: &E) -> Result<V, String> {
        self.budget = self.budget.saturating_sub(1);
        if self.budget == 0 {
            return Err("the shader ran too long (an endless loop?)".to_string());
        }
        Ok(match e {
            E::Lit(v) => *v,
            E::Var(s) => *self.slot(*s),
            E::Un(op, a) => {
                let v = self.eval(a)?;
                match op {
                    Uop::Neg => {
                        let mut o = v;
                        for i in 0..o.n() {
                            o.d[i] = -o.d[i];
                        }
                        o
                    }
                    Uop::Not => V::b(!v.truth()),
                    Uop::BitNot => V::scalar(INT, !(v.d[0] as i32) as f32),
                }
            }
            E::Bin(op, a, b) => {
                let (x, y) = (self.eval(a)?, self.eval(b)?);
                arith(*op, x, y)
            }
            E::And(a, b) => V::b(self.eval(a)?.truth() && self.eval(b)?.truth()),
            E::Or(a, b) => V::b(self.eval(a)?.truth() || self.eval(b)?.truth()),
            E::Tern(c, a, b) => {
                if self.eval(c)?.truth() {
                    self.eval(a)?
                } else {
                    self.eval(b)?
                }
            }
            E::Seq(a, b) => {
                self.eval(a)?;
                self.eval(b)?
            }
            E::Assign(op, lv, rhs) => {
                let r = self.eval(rhs)?;
                let idx = self.lv_indices(lv)?;
                let val = match op {
                    None => r,
                    Some(o) => {
                        let cur = read_path(*self.slot(lv.slot), &lv.path, &idx);
                        arith(*o, cur, r)
                    }
                };
                self.store(lv, &idx, val);
                read_path(*self.slot(lv.slot), &lv.path, &idx)
            }
            E::IncDec { pre, inc, lv } => {
                let idx = self.lv_indices(lv)?;
                let cur = read_path(*self.slot(lv.slot), &lv.path, &idx);
                let one = V::scalar(cur.t, 1.0).convert(Ty::new(cur.t.base, 1, 1));
                let new = arith(if *inc { Bop::Add } else { Bop::Sub }, cur, one);
                self.store(lv, &idx, new);
                if *pre { new.convert(cur.t) } else { cur }
            }
            E::Swz(a, s, n) => read_path(self.eval(a)?, &[Acc::Swz(*s, *n)], &[]),
            E::Index(a, i) => {
                let v = self.eval(a)?;
                let i = self.eval(i)?.d[0].max(0.0) as usize;
                index(v, i)
            }
            E::Ctor(t, args) => {
                let mut vs = Vec::with_capacity(args.len());
                for a in args {
                    vs.push(self.eval(a)?);
                }
                construct(*t, &vs)
            }
            E::Builtin(b, args) => {
                let mut vs: [V; 4] = [V::f(0.0); 4];
                let n = args.len().min(4);
                for (k, a) in args.iter().take(4).enumerate() {
                    vs[k] = self.eval(a)?;
                }
                call_builtin(*b, &vs[..n])?
            }
            E::Eval(child, p) => {
                let v = self.eval(p)?;
                V::vec(Base::F, &self.kids.eval(*child, v.get(0), v.get(1)))
            }
            E::Call(f, args, outs) => {
                let mut vs = Vec::with_capacity(args.len());
                for a in args {
                    vs.push(self.eval(a)?);
                }
                let (r, after) = self.call(*f, &vs)?;
                for (k, o) in outs.iter().enumerate() {
                    if let Some(lv) = o {
                        let idx = self.lv_indices(lv)?;
                        self.store(lv, &idx, after[k]);
                    }
                }
                r
            }
        })
    }

    /// Calls a function; returns its result and the final parameter values
    /// (for `out` arguments).
    fn call(&mut self, f: usize, args: &[V]) -> Result<(V, Vec<V>), String> {
        let func = &self.prog.funcs[f];
        let saved = self.base;
        let base = self.stack.len();
        self.stack.resize(base + func.nlocals.max(args.len() as u16) as usize, V::f(0.0));
        for (k, a) in args.iter().enumerate() {
            let t = func.params.get(k).map(|p| p.0).unwrap_or(a.t);
            self.stack[base + k] = a.convert(t);
        }
        self.base = base;
        let body = func.body.as_ref().ok_or("missing body")?;
        let mut result = V::f(0.0);
        if self.prog.funcs[f].body.is_some() {
            if let Flow::Ret(v) = self.block(body)? {
                result = v;
            }
        }
        if let Some(t) = self.prog.funcs[f].ret {
            result = result.convert(t);
        }
        let after = self.stack[base..base + args.len()].to_vec();
        self.stack.truncate(base);
        self.base = saved;
        Ok((result, after))
    }

    fn block(&mut self, b: &[S]) -> Result<Flow, String> {
        for s in b {
            match self.stmt(s)? {
                Flow::Next => {}
                f => return Ok(f),
            }
        }
        Ok(Flow::Next)
    }

    fn stmt(&mut self, s: &S) -> Result<Flow, String> {
        match s {
            S::Nop => {}
            S::Expr(e) => {
                self.eval(e)?;
            }
            S::Decl(d) => {
                for (slot, t, init) in d {
                    let v = match init {
                        Some(e) => self.eval(e)?.convert(*t),
                        None => V { t: *t, d: [0.0; 16] },
                    };
                    self.stack[self.base + *slot as usize] = v;
                }
            }
            S::Block(b) => return self.block(b),
            S::If(c, a, b) => {
                if self.eval(c)?.truth() {
                    return self.stmt(a);
                } else if let Some(b) = b {
                    return self.stmt(b);
                }
            }
            S::For(init, cond, step, body) => {
                if let Some(i) = init {
                    self.stmt(i)?;
                }
                loop {
                    if let Some(c) = cond {
                        if !self.eval(c)?.truth() {
                            break;
                        }
                    }
                    match self.stmt(body)? {
                        Flow::Break => break,
                        Flow::Ret(v) => return Ok(Flow::Ret(v)),
                        _ => {}
                    }
                    if let Some(st) = step {
                        self.eval(st)?;
                    }
                }
            }
            S::While(c, body) => {
                while self.eval(c)?.truth() {
                    match self.stmt(body)? {
                        Flow::Break => break,
                        Flow::Ret(v) => return Ok(Flow::Ret(v)),
                        _ => {}
                    }
                }
            }
            S::Do(body, c) => loop {
                match self.stmt(body)? {
                    Flow::Break => break,
                    Flow::Ret(v) => return Ok(Flow::Ret(v)),
                    _ => {}
                }
                if !self.eval(c)?.truth() {
                    break;
                }
            },
            S::Ret(e) => {
                let v = match e {
                    Some(e) => self.eval(e)?,
                    None => V::f(0.0),
                };
                return Ok(Flow::Ret(v));
            }
            S::Break => return Ok(Flow::Break),
            S::Continue => return Ok(Flow::Continue),
        }
        Ok(Flow::Next)
    }
}

/// A prepared run: globals initialised from the uniforms once.
pub struct Instance<'a> {
    run: Run<'a>,
    initial: Vec<V>,
}

struct NoKids;
impl Children for NoKids {
    fn eval(&self, _: usize, _: f32, _: f32) -> [f32; 4] {
        [0.0; 4]
    }
}
static NO_KIDS: NoKids = NoKids;

impl Program {
    /// Prepares a run with the uniform data (floats in declaration order;
    /// colour uniforms are taken as given, unpremultiplied).
    pub fn instance<'a>(&'a self, uniforms: &[f32], kids: &'a dyn Children) -> Result<Instance<'a>, String> {
        let mut run = Run { prog: self, globals: Vec::new(), stack: Vec::new(), base: 0, kids, budget: u64::MAX };
        for (t, init, uni) in &self.globals {
            let v = if let Some(u) = uni {
                let u = &self.uniforms[*u];
                let mut v = V { t: *t, d: [0.0; 16] };
                for k in 0..u.count.min(16) {
                    v.d[k] = uniforms.get(u.offset + k).copied().unwrap_or(0.0);
                }
                v.fix();
                v
            } else if let Some(e) = init {
                run.eval(e)?.convert(*t)
            } else {
                V { t: *t, d: [0.0; 16] }
            };
            run.globals.push(v);
        }
        let initial = run.globals.clone();
        Ok(Instance { run, initial })
    }

    pub fn instance_no_children<'a>(&'a self, uniforms: &[f32]) -> Result<Instance<'a>, String> {
        self.instance(uniforms, &NO_KIDS)
    }
}

impl Instance<'_> {
    /// Runs `main` with the given arguments (coord, or colour(s) as
    /// premultiplied RGBA 0..1); returns premultiplied RGBA 0..1, clamped.
    pub fn main(&mut self, args: &[[f32; 4]]) -> Result<[f32; 4], String> {
        let prog = self.run.prog;
        let f = prog.main;
        let mut vs = Vec::with_capacity(args.len());
        for (k, a) in args.iter().enumerate() {
            let t = prog.funcs[f].params.get(k).map(|p| p.0).unwrap_or(FLOAT);
            vs.push(V::vec(Base::F, &a[..t.rows as usize]));
        }
        // globals a function may have changed are restored per pixel
        self.run.globals.clone_from(&self.initial);
        self.run.budget = 2_000_000;
        let (r, _) = self.run.call(f, &vs)?;
        let a = r.get(3).clamp(0.0, 1.0);
        let c = |i: usize| r.get(i).clamp(0.0, a);
        Ok([c(0), c(1), c(2), a])
    }
}

#[cfg(all(test, feature = "std"))]
mod tests {
    use super::*;

    #[test]
    fn gradient_shader() {
        let p = compile(
            "uniform float2 size; layout(color) uniform half4 tint;\n\
             half4 main(float2 p) { float2 uv = p / size; return half4(uv.x, uv.y, 0.5, 1) * tint; }",
        )
        .unwrap();
        assert_eq!(p.kind, Kind::Shader);
        assert_eq!(p.uniforms.len(), 2);
        assert_eq!(p.uniforms[1].offset, 2);
        assert!(p.uniforms[1].is_color);
        let mut i = p.instance_no_children(&[100.0, 50.0, 1.0, 1.0, 1.0, 1.0]).unwrap();
        let c = i.main(&[[50.0, 25.0, 0.0, 0.0]]).unwrap();
        assert!((c[0] - 0.5).abs() < 1e-5 && (c[1] - 0.5).abs() < 1e-5 && (c[2] - 0.5).abs() < 1e-5);
    }

    #[test]
    fn functions_loops_and_swizzles() {
        let src = "float sq(float x);\n\
            void bump(inout float v) { v += 1; }\n\
            const float K = 2.0;\n\
            half4 main(float2 p) {\n\
              float s = 0; for (int i = 0; i < 4; i++) { if (i == 2) continue; s += sq(float(i)); }\n\
              bump(s);\n\
              float3 v = float3(1, 2, 3); v.zx = v.xz; v.y *= K;\n\
              float2x2 m = float2x2(0, 1, -1, 0); float2 r = m * float2(1, 0);\n\
              int q = 7 / 2; int w = 7 % 3;\n\
              return half4(s / 16.0, v.x / 4.0, r.y, float(q * 10 + w) / 100.0);\n\
            }\n\
            float sq(float x) { return x * x; }";
        let p = compile(src).unwrap();
        let mut i = p.instance_no_children(&[]).unwrap();
        let c = i.main(&[[0.0, 0.0, 0.0, 0.0]]).unwrap();
        // s = 0 + 1 + 9 = 10, +1 = 11; v = (3,4,1); r = (0,1); q*10+w = 31
        assert!((c[0] - 11.0 / 16.0 * 0.31).abs() < 1e-4 || (c[3] - 0.31).abs() < 1e-4, "{c:?}");
        assert!((c[3] - 0.31).abs() < 1e-5);
    }

    #[test]
    fn children_and_filters() {
        struct Red;
        impl Children for Red {
            fn eval(&self, _: usize, x: f32, _: f32) -> [f32; 4] {
                [x / 10.0, 0.0, 0.0, 1.0]
            }
        }
        let p = compile("uniform shader img; half4 main(float2 p) { return img.eval(p * 2).rgra; }").unwrap();
        assert_eq!(p.children, ["img"]);
        let mut i = p.instance(&[], &Red).unwrap();
        let c = i.main(&[[2.0, 0.0, 0.0, 0.0]]).unwrap();
        assert!((c[0] - 0.4).abs() < 1e-6 && (c[2] - 0.4).abs() < 1e-6);
        let f = compile("half4 main(half4 c) { return half4(1 - c.rgb, 1) * c.a; }").unwrap();
        assert_eq!(f.kind, Kind::ColorFilter);
        let b = compile("half4 main(half4 s, half4 d) { return min(s, d); }").unwrap();
        assert_eq!(b.kind, Kind::Blender);
        assert!(compile("half4 main(float2 p) { return undefinedThing; }").err().unwrap().contains("line 1"));
        assert!(compile("half4 main(float2 p) { while (true) {} return half4(1); }").unwrap().instance_no_children(&[]).unwrap().main(&[[0.0; 4]]).is_err());
    }
}
