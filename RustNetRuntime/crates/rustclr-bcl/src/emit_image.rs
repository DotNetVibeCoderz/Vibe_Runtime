//! `System.Reflection.Emit` as a real assembly: the types a module's
//! builders describe, written as an ECMA-335 image (PE32, IL only).
//!
//! `EmitPal.WriteImage(byte[] spec, object[] refs)` takes the module the
//! managed builders serialised (`EmitWriter` in Emit.cs) and returns the
//! bytes of a .dll. `PersistedAssemblyBuilder.Save` writes them to a file;
//! a `TypeBuilder` that needs what the in-memory path cannot express
//! (generic parameters, nesting, a value type or enum, events, custom
//! attributes, constants) is created by loading such an image with
//! `Assembly.Load` -- the loader then treats it exactly like a compiled one.
//!
//! References to types and members that already exist at run time arrive as
//! the reflection objects in `refs`; they become TypeRef / MemberRef /
//! TypeSpec rows with the names (and, for a member, the declared signature)
//! the registry holds. A TypeRef binds by full name on load, here and on
//! .NET, where framework types are referenced through System.Private.CoreLib
//! (or the facade a type is known to live in).

#[allow(unused_imports)]
use crate::prelude::*;
use crate::support::*;
use alloc::collections::BTreeMap;
use rustclr_core::metadata::{Token, TypeSig};
use rustclr_core::types::{MethodId, TypeId, TypeKind, Primitive};
use rustclr_core::{ClrObject, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

const PAL: &str = "System.Reflection.Emit.EmitPalImage::";

pub(crate) fn register(interp: &mut Interpreter) {
    interp.register_native(Box::leak(format!("{PAL}WriteImage/2").into_boxed_str()), |i, a| {
        let spec = arg_bytes(i, a, 0)?;
        let refs = { let h = arg_handle(i, a, 1)?; if h.is_null() { Vec::new() } else { array_values(i, h) } };
        let image = write(i, &spec, &refs)?;
        Ok(Some(Value::Obj(byte_array(i, &image))))
    });
    interp.register_native(Box::leak(format!("{PAL}BindImage/4").into_boxed_str()), bind_image);
}

fn bad(message: impl Into<String>) -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::Argument, message.into())
}

// ---------------------------------------------------------------- the spec

struct Reader<'a> {
    b: &'a [u8],
    at: usize,
}

impl<'a> Reader<'a> {
    fn i32(&mut self) -> ExecResult<i32> {
        let s = self.b.get(self.at..self.at + 4).ok_or_else(|| bad("Emit: truncated module description"))?;
        self.at += 4;
        Ok(i32::from_le_bytes([s[0], s[1], s[2], s[3]]))
    }
    fn u8(&mut self) -> ExecResult<u8> {
        let v = *self.b.get(self.at).ok_or_else(|| bad("Emit: truncated module description"))?;
        self.at += 1;
        Ok(v)
    }
    fn bytes(&mut self) -> ExecResult<Vec<u8>> {
        let n = self.i32()?;
        if n < 0 {
            return Ok(Vec::new());
        }
        let n = n as usize;
        let s = self.b.get(self.at..self.at + n).ok_or_else(|| bad("Emit: truncated module description"))?;
        self.at += n;
        Ok(s.to_vec())
    }
    fn str(&mut self) -> ExecResult<String> {
        Ok(String::from_utf8_lossy(&self.bytes()?).into_owned())
    }
    fn count(&mut self) -> ExecResult<usize> {
        Ok(self.i32()?.max(0) as usize)
    }
}

#[derive(Clone, Debug)]
enum TExpr {
    Runtime(TypeId),
    Own(usize),
    Var(u32),
    MVar(u32),
    SzArray(Box<TExpr>),
    ByRef(Box<TExpr>),
    Inst(Box<TExpr>, Vec<TExpr>),
    Ptr(Box<TExpr>),
    None,
    MdArray(u32, Box<TExpr>),
}

#[derive(Clone, Debug)]
enum MExpr {
    Runtime(MethodId, TypeId),
    Own(usize, usize),
    OwnOn(TExpr, usize, usize),
    Inst(Box<MExpr>, Vec<TExpr>),
    RuntimeOn(TExpr, MethodId),
}

#[derive(Clone, Debug)]
enum FExpr {
    Runtime(u32, TypeId),
    Own(usize, usize),
    OwnOn(TExpr, usize, usize),
    RuntimeOn(TExpr, u32),
}

#[derive(Clone, Debug)]
enum Tok {
    Type(TExpr),
    Method(MExpr),
    Field(FExpr),
    Str(String),
}

struct Gp {
    name: String,
    flags: u16,
    constraints: Vec<TExpr>,
}

struct Field {
    name: String,
    flags: u16,
    ty: TExpr,
    constant: Option<(u8, Vec<u8>)>,
}

struct ParamDef {
    seq: u16,
    flags: u16,
    name: String,
    constant: Option<(u8, Vec<u8>)>,
}

struct Body {
    il: Vec<u8>,
    max_stack: u16,
    init_locals: bool,
    locals: Vec<TExpr>,
    clauses: Vec<[i32; 6]>,
}

struct Method {
    name: String,
    flags: u16,
    impl_flags: u16,
    gps: Vec<Gp>,
    ret: TExpr,
    params: Vec<TExpr>,
    param_defs: Vec<ParamDef>,
    body: Option<Body>,
}

struct Prop {
    name: String,
    flags: u16,
    ty: TExpr,
    params: Vec<TExpr>,
    getter: i32,
    setter: i32,
    constant: Option<(u8, Vec<u8>)>,
}

struct Event {
    name: String,
    flags: u16,
    ty: TExpr,
    add: i32,
    remove: i32,
    raise: i32,
}

struct Ty {
    name: String,
    ns: String,
    flags: u32,
    enclosing: i32,
    parent: TExpr,
    gps: Vec<Gp>,
    interfaces: Vec<TExpr>,
    fields: Vec<Field>,
    methods: Vec<Method>,
    props: Vec<Prop>,
    events: Vec<Event>,
    overrides: Vec<(usize, MExpr)>,
    tokens: Vec<Tok>,
}

struct Attr {
    kind: i32,
    a: i32,
    b: i32,
    ctor: MExpr,
    blob: Vec<u8>,
}

struct Spec {
    assembly: String,
    version: [u16; 4],
    module: String,
    types: Vec<Ty>,
    attrs: Vec<Attr>,
}

struct Parse<'i, 'a> {
    i: &'i mut Interpreter,
    r: Reader<'a>,
    refs: &'a [Value],
}

impl Parse<'_, '_> {
    fn handle(&self, k: i32) -> ExecResult<Handle> {
        self.refs
            .get(k.max(0) as usize)
            .and_then(|v| v.as_handle())
            .filter(|h| !h.is_null())
            .ok_or_else(|| bad("Emit: a reference is missing"))
    }

    fn texpr(&mut self) -> ExecResult<TExpr> {
        Ok(match self.r.u8()? {
            0 => {
                let k = self.r.i32()?;
                let h = self.handle(k)?;
                TExpr::Runtime(self.i.type_from_object(h).ok_or_else(|| bad("Emit: a type is not a runtime type (create a TypeBuilder before another module uses it)"))?)
            }
            1 => TExpr::Own(self.r.count()?),
            2 => TExpr::Var(self.r.count()? as u32),
            3 => TExpr::MVar(self.r.count()? as u32),
            4 => TExpr::SzArray(Box::new(self.texpr()?)),
            5 => TExpr::ByRef(Box::new(self.texpr()?)),
            6 => {
                let def = self.texpr()?;
                let n = self.r.count()?;
                let mut args = Vec::with_capacity(n);
                for _ in 0..n {
                    args.push(self.texpr()?);
                }
                TExpr::Inst(Box::new(def), args)
            }
            7 => TExpr::Ptr(Box::new(self.texpr()?)),
            8 => TExpr::None,
            9 => {
                let rank = self.r.count()? as u32;
                TExpr::MdArray(rank, Box::new(self.texpr()?))
            }
            t => return Err(bad(format!("Emit: unknown type tag {t}"))),
        })
    }

    /// A reflection member object: field 0 the member id, field 1 the type
    /// it was reflected from.
    fn member(&mut self, k: i32) -> ExecResult<(u32, TypeId)> {
        let h = self.handle(k)?;
        let (id, ty) = self
            .i
            .heap
            .with::<ClrObject, _>(h, |o| (o.fields.first().and_then(|f| f.as_i32()), o.fields.get(1).and_then(|f| f.as_i32())))
            .ok_or_else(|| bad("Emit: a member is not a reflection object"))?;
        let id = id.filter(|v| *v >= 0).ok_or_else(|| bad("Emit: a member of a type that is not created yet"))? as u32;
        Ok((id, TypeId(ty.unwrap_or(-1).max(0) as u32)))
    }

    fn mexpr(&mut self) -> ExecResult<MExpr> {
        Ok(match self.r.u8()? {
            0 => {
                let k = self.r.i32()?;
                let (id, ty) = self.member(k)?;
                if id as usize >= self.i.loader.registry.method_count() {
                    return Err(bad("Emit: a method reference is not a method"));
                }
                MExpr::Runtime(MethodId(id), ty)
            }
            1 => MExpr::Own(self.r.count()?, self.r.count()?),
            2 => {
                let p = self.texpr()?;
                MExpr::OwnOn(p, self.r.count()?, self.r.count()?)
            }
            3 => {
                let m = self.mexpr()?;
                let n = self.r.count()?;
                let mut args = Vec::with_capacity(n);
                for _ in 0..n {
                    args.push(self.texpr()?);
                }
                MExpr::Inst(Box::new(m), args)
            }
            4 => {
                let p = self.texpr()?;
                let k = self.r.i32()?;
                let (id, _) = self.member(k)?;
                MExpr::RuntimeOn(p, MethodId(id))
            }
            t => return Err(bad(format!("Emit: unknown method tag {t}"))),
        })
    }

    fn fexpr(&mut self) -> ExecResult<FExpr> {
        Ok(match self.r.u8()? {
            0 => {
                let k = self.r.i32()?;
                let (id, ty) = self.member(k)?;
                FExpr::Runtime(id, ty)
            }
            1 => FExpr::Own(self.r.count()?, self.r.count()?),
            2 => {
                let p = self.texpr()?;
                FExpr::OwnOn(p, self.r.count()?, self.r.count()?)
            }
            4 => {
                let p = self.texpr()?;
                let k = self.r.i32()?;
                FExpr::RuntimeOn(p, self.member(k)?.0)
            }
            t => return Err(bad(format!("Emit: unknown field tag {t}"))),
        })
    }

    fn constant(&mut self) -> ExecResult<Option<(u8, Vec<u8>)>> {
        let kind = self.r.i32()?;
        let bytes = self.r.bytes()?;
        Ok((kind >= 0).then_some((kind as u8, bytes)))
    }

    fn gps(&mut self) -> ExecResult<Vec<Gp>> {
        let n = self.r.count()?;
        let mut out = Vec::with_capacity(n);
        for _ in 0..n {
            let name = self.r.str()?;
            let flags = self.r.i32()? as u16;
            let c = self.r.count()?;
            let mut constraints = Vec::with_capacity(c);
            for _ in 0..c {
                constraints.push(self.texpr()?);
            }
            out.push(Gp { name, flags, constraints });
        }
        Ok(out)
    }

    fn texprs(&mut self) -> ExecResult<Vec<TExpr>> {
        let n = self.r.count()?;
        let mut out = Vec::with_capacity(n);
        for _ in 0..n {
            out.push(self.texpr()?);
        }
        Ok(out)
    }

    fn spec(&mut self) -> ExecResult<Spec> {
        let assembly = self.r.str()?;
        let mut version = [0u16; 4];
        for v in &mut version {
            *v = self.r.i32()?.clamp(0, 0xFFFF) as u16;
        }
        let module = self.r.str()?;
        let nt = self.r.count()?;
        let mut types = Vec::with_capacity(nt);
        for _ in 0..nt {
            let name = self.r.str()?;
            let ns = self.r.str()?;
            let flags = self.r.i32()? as u32;
            let enclosing = self.r.i32()?;
            let parent = self.texpr()?;
            let gps = self.gps()?;
            let interfaces = self.texprs()?;
            let nf = self.r.count()?;
            let mut fields = Vec::with_capacity(nf);
            for _ in 0..nf {
                let name = self.r.str()?;
                let flags = self.r.i32()? as u16;
                let ty = self.texpr()?;
                let constant = self.constant()?;
                fields.push(Field { name, flags, ty, constant });
            }
            let nm = self.r.count()?;
            let mut methods = Vec::with_capacity(nm);
            for _ in 0..nm {
                let name = self.r.str()?;
                let flags = self.r.i32()? as u16;
                let impl_flags = self.r.i32()? as u16;
                let gps = self.gps()?;
                let ret = self.texpr()?;
                let params = self.texprs()?;
                let np = self.r.count()?;
                let mut param_defs = Vec::with_capacity(np);
                for _ in 0..np {
                    let seq = self.r.i32()? as u16;
                    let flags = self.r.i32()? as u16;
                    let name = self.r.str()?;
                    let constant = self.constant()?;
                    param_defs.push(ParamDef { seq, flags, name, constant });
                }
                let body = if self.r.i32()? != 0 {
                    let il = self.r.bytes()?;
                    let max_stack = self.r.i32()?.clamp(0, 0xFFFF) as u16;
                    let init_locals = self.r.i32()? != 0;
                    let locals = self.texprs()?;
                    let nc = self.r.count()?;
                    let mut clauses = Vec::with_capacity(nc);
                    for _ in 0..nc {
                        let mut c = [0i32; 6];
                        for v in &mut c {
                            *v = self.r.i32()?;
                        }
                        clauses.push(c);
                    }
                    Some(Body { il, max_stack, init_locals, locals, clauses })
                } else {
                    None
                };
                methods.push(Method { name, flags, impl_flags, gps, ret, params, param_defs, body });
            }
            let np = self.r.count()?;
            let mut props = Vec::with_capacity(np);
            for _ in 0..np {
                let name = self.r.str()?;
                let flags = self.r.i32()? as u16;
                let ty = self.texpr()?;
                let params = self.texprs()?;
                let getter = self.r.i32()?;
                let setter = self.r.i32()?;
                let constant = self.constant()?;
                props.push(Prop { name, flags, ty, params, getter, setter, constant });
            }
            let ne = self.r.count()?;
            let mut events = Vec::with_capacity(ne);
            for _ in 0..ne {
                let name = self.r.str()?;
                let flags = self.r.i32()? as u16;
                let ty = self.texpr()?;
                let add = self.r.i32()?;
                let remove = self.r.i32()?;
                let raise = self.r.i32()?;
                events.push(Event { name, flags, ty, add, remove, raise });
            }
            let no = self.r.count()?;
            let mut overrides = Vec::with_capacity(no);
            for _ in 0..no {
                let body = self.r.count()?;
                overrides.push((body, self.mexpr()?));
            }
            let ntok = self.r.count()?;
            let mut tokens = Vec::with_capacity(ntok);
            for _ in 0..ntok {
                tokens.push(match self.r.u8()? {
                    0 => Tok::Type(self.texpr()?),
                    1 => Tok::Method(self.mexpr()?),
                    2 => Tok::Field(self.fexpr()?),
                    3 => Tok::Str(self.r.str()?),
                    t => return Err(bad(format!("Emit: unknown token tag {t}"))),
                });
            }
            types.push(Ty { name, ns, flags, enclosing, parent, gps, interfaces, fields, methods, props, events, overrides, tokens });
        }
        let na = self.r.count()?;
        let mut attrs = Vec::with_capacity(na);
        for _ in 0..na {
            let kind = self.r.i32()?;
            let a = self.r.i32()?;
            let b = self.r.i32()?;
            let ctor = self.mexpr()?;
            let blob = self.r.bytes()?;
            attrs.push(Attr { kind, a, b, ctor, blob });
        }
        Ok(Spec { assembly, version, module, types, attrs })
    }
}

// ---------------------------------------------------------------- heaps

#[derive(Default)]
struct Heap {
    data: Vec<u8>,
    seen: BTreeMap<Vec<u8>, u32>,
}

impl Heap {
    fn new(first: &[u8]) -> Self {
        Heap { data: first.to_vec(), seen: BTreeMap::new() }
    }
    fn string(&mut self, s: &str) -> u32 {
        if s.is_empty() {
            return 0;
        }
        if let Some(at) = self.seen.get(s.as_bytes()) {
            return *at;
        }
        let at = self.data.len() as u32;
        self.data.extend_from_slice(s.as_bytes());
        self.data.push(0);
        self.seen.insert(s.as_bytes().to_vec(), at);
        at
    }
    fn blob(&mut self, b: &[u8]) -> u32 {
        if b.is_empty() {
            return 0;
        }
        if let Some(at) = self.seen.get(b) {
            return *at;
        }
        let at = self.data.len() as u32;
        compress(&mut self.data, b.len() as u32);
        self.data.extend_from_slice(b);
        self.seen.insert(b.to_vec(), at);
        at
    }
    fn user_string(&mut self, s: &str) -> u32 {
        let units: Vec<u16> = s.encode_utf16().collect();
        let mut entry = Vec::with_capacity(units.len() * 2 + 1);
        let mut special = 0u8;
        for u in &units {
            entry.extend_from_slice(&u.to_le_bytes());
            if *u >= 0x7F || matches!(*u, 0x01..=0x08 | 0x0E..=0x1F | 0x27 | 0x2D) {
                special = 1;
            }
        }
        entry.push(special);
        let key = {
            let mut k = vec![0xFFu8];
            k.extend_from_slice(&entry);
            k
        };
        if let Some(at) = self.seen.get(&key) {
            return *at;
        }
        let at = self.data.len() as u32;
        compress(&mut self.data, entry.len() as u32);
        self.data.extend_from_slice(&entry);
        self.seen.insert(key, at);
        at
    }
}

fn compress(out: &mut Vec<u8>, v: u32) {
    if v < 0x80 {
        out.push(v as u8);
    } else if v < 0x4000 {
        out.push(0x80 | (v >> 8) as u8);
        out.push(v as u8);
    } else {
        out.push(0xC0 | (v >> 24) as u8);
        out.push((v >> 16) as u8);
        out.push((v >> 8) as u8);
        out.push(v as u8);
    }
}

// ---------------------------------------------------------------- tables

const MODULE: usize = 0x00;
const TYPE_REF: usize = 0x01;
const TYPE_DEF: usize = 0x02;
const FIELD: usize = 0x04;
const METHOD_DEF: usize = 0x06;
const PARAM: usize = 0x08;
const INTERFACE_IMPL: usize = 0x09;
const MEMBER_REF: usize = 0x0A;
const CONSTANT: usize = 0x0B;
const CUSTOM_ATTRIBUTE: usize = 0x0C;
const STAND_ALONE_SIG: usize = 0x11;
const EVENT_MAP: usize = 0x12;
const EVENT: usize = 0x14;
const PROPERTY_MAP: usize = 0x15;
const PROPERTY: usize = 0x17;
const METHOD_SEMANTICS: usize = 0x18;
const METHOD_IMPL: usize = 0x19;
const MODULE_REF: usize = 0x1A;
const TYPE_SPEC: usize = 0x1B;
const ASSEMBLY: usize = 0x20;
const ASSEMBLY_REF: usize = 0x23;
const FILE: usize = 0x26;
const EXPORTED_TYPE: usize = 0x27;
const MANIFEST_RESOURCE: usize = 0x28;
const NESTED_CLASS: usize = 0x29;
const GENERIC_PARAM: usize = 0x2A;
const METHOD_SPEC: usize = 0x2B;
const GENERIC_PARAM_CONSTRAINT: usize = 0x2C;
const DECL_SECURITY: usize = 0x0E;

/// One column of a row.
#[derive(Clone, Copy)]
enum Col {
    U16(u16),
    U32(u32),
    Str(u32),
    Guid(u32),
    Blob(u32),
    /// A plain index into a table.
    Idx(usize, u32),
    /// A coded index: (kind, value already tagged).
    Coded(Coding, u32),
}

#[derive(Clone, Copy)]
enum Coding {
    TypeDefOrRef,
    HasConstant,
    HasCustomAttribute,
    MemberRefParent,
    HasSemantics,
    MethodDefOrRef,
    ResolutionScope,
    TypeOrMethodDef,
    CustomAttributeType,
}

impl Coding {
    fn tables(self) -> (u32, &'static [usize]) {
        match self {
            Coding::TypeDefOrRef => (2, &[TYPE_DEF, TYPE_REF, TYPE_SPEC]),
            Coding::HasConstant => (2, &[FIELD, PARAM, PROPERTY]),
            Coding::HasCustomAttribute => (
                5,
                &[
                    METHOD_DEF, FIELD, TYPE_REF, TYPE_DEF, PARAM, INTERFACE_IMPL, MEMBER_REF, MODULE, DECL_SECURITY, PROPERTY, EVENT, STAND_ALONE_SIG, MODULE_REF, TYPE_SPEC, ASSEMBLY,
                    ASSEMBLY_REF, FILE, EXPORTED_TYPE, MANIFEST_RESOURCE, GENERIC_PARAM, GENERIC_PARAM_CONSTRAINT, METHOD_SPEC,
                ],
            ),
            Coding::MemberRefParent => (3, &[TYPE_DEF, TYPE_REF, MODULE_REF, METHOD_DEF, TYPE_SPEC]),
            Coding::HasSemantics => (1, &[EVENT, PROPERTY]),
            Coding::MethodDefOrRef => (1, &[METHOD_DEF, MEMBER_REF]),
            Coding::ResolutionScope => (2, &[MODULE, MODULE_REF, ASSEMBLY_REF, TYPE_REF]),
            Coding::TypeOrMethodDef => (1, &[TYPE_DEF, METHOD_DEF]),
            Coding::CustomAttributeType => (3, &[0x3F, 0x3F, METHOD_DEF, MEMBER_REF, 0x3F]),
        }
    }
}

fn code(c: Coding, table: usize, row: u32) -> u32 {
    let (bits, tables) = c.tables();
    let tag = tables.iter().position(|t| *t == table).expect("coded index table") as u32;
    (row << bits) | tag
}

// ---------------------------------------------------------------- the writer

struct W<'l> {
    loader: &'l rustclr_core::Loader,
    strings: Heap,
    blobs: Heap,
    us: Heap,
    rows: Vec<Vec<Vec<Col>>>,
    type_refs: BTreeMap<(u32, String, String), u32>,
    asm_refs: BTreeMap<String, u32>,
    type_specs: BTreeMap<Vec<u8>, u32>,
    member_refs: BTreeMap<(u32, String, Vec<u8>), u32>,
    method_specs: BTreeMap<(u32, Vec<u8>), u32>,
    sigs: BTreeMap<Vec<u8>, u32>,
    // where each own type / field / method landed
    type_row: Vec<u32>,
    field_row: Vec<Vec<u32>>,
    method_row: Vec<Vec<u32>>,
    own_value: Vec<bool>,
}

fn is_value_parent(loader: &rustclr_core::Loader, p: &TExpr) -> bool {
    match p {
        TExpr::Runtime(t) => {
            let ty = loader.registry.ty(*t);
            ty.namespace == "System" && (ty.name == "ValueType" || ty.name == "Enum")
        }
        _ => false,
    }
}

/// The assembly a framework type is referenced through.
fn framework_assembly(ns: &str, name: &str) -> &'static str {
    let generic = name.split('`').next().unwrap_or(name);
    match ns {
        "System" if name == "Console" || name == "ConsoleColor" || name == "ConsoleKey" => "System.Console",
        "System.Linq" => "System.Linq",
        "System.Text.RegularExpressions" => "System.Text.RegularExpressions",
        "System.Collections.Concurrent" => "System.Collections.Concurrent",
        "System.Collections.Generic"
            if matches!(generic, "Stack" | "Queue" | "SortedDictionary" | "SortedList" | "LinkedList" | "LinkedListNode" | "SortedSet" | "PriorityQueue") =>
        {
            "System.Collections"
        }
        "System.ComponentModel" if generic != "EditorBrowsableAttribute" => "System.ComponentModel.Primitives",
        _ => "System.Private.CoreLib",
    }
}

impl<'l> W<'l> {
    fn new(loader: &'l rustclr_core::Loader) -> Self {
        W {
            loader,
            strings: Heap::new(&[0]),
            blobs: Heap::new(&[0]),
            us: Heap::new(&[0]),
            rows: (0..64).map(|_| Vec::new()).collect(),
            type_refs: BTreeMap::new(),
            asm_refs: BTreeMap::new(),
            type_specs: BTreeMap::new(),
            member_refs: BTreeMap::new(),
            method_specs: BTreeMap::new(),
            sigs: BTreeMap::new(),
            type_row: Vec::new(),
            field_row: Vec::new(),
            method_row: Vec::new(),
            own_value: Vec::new(),
        }
    }

    fn add(&mut self, table: usize, row: Vec<Col>) -> u32 {
        self.rows[table].push(row);
        self.rows[table].len() as u32
    }

    fn assembly_ref(&mut self, name: &str, version: [u16; 4]) -> u32 {
        if let Some(r) = self.asm_refs.get(name) {
            return *r;
        }
        let n = self.strings.string(name);
        let row = self.add(
            ASSEMBLY_REF,
            vec![Col::U16(version[0]), Col::U16(version[1]), Col::U16(version[2]), Col::U16(version[3]), Col::U32(0), Col::Blob(0), Col::Str(n), Col::Str(0), Col::Blob(0)],
        );
        self.asm_refs.insert(name.into(), row);
        row
    }

    fn type_ref(&mut self, scope: u32, ns: &str, name: &str) -> u32 {
        let key = (scope, String::from(ns), String::from(name));
        if let Some(r) = self.type_refs.get(&key) {
            return *r;
        }
        let (n, s) = (self.strings.string(name), self.strings.string(ns));
        let row = self.add(TYPE_REF, vec![Col::Coded(Coding::ResolutionScope, scope), Col::Str(n), Col::Str(s)]);
        self.type_refs.insert(key, row);
        row
    }

    /// The TypeRef row naming runtime type `t`.
    fn runtime_type_ref(&mut self, t: TypeId) -> u32 {
        let ty = self.loader.registry.ty(t);
        let (ns, name) = (ty.namespace.clone(), ty.name.clone());
        let asm = self.loader.assembly(ty.assembly);
        let framework = self.loader.supplies_assembly(&asm.name) || asm.name.starts_with("RustBCL") || asm.name.starts_with("System.") || asm.name == "mscorlib" || asm.name == "netstandard";
        let (asm_name, version) = if framework || ns.starts_with("System") {
            let first = name.split('+').next().unwrap_or(&name);
            (String::from(framework_assembly(&ns, first)), [0u16; 4])
        } else {
            let mut v = [0u16; 4];
            for (k, part) in asm.version.split('.').take(4).enumerate() {
                v[k] = part.parse().unwrap_or(0);
            }
            (asm.name.clone(), v)
        };
        let a = self.assembly_ref(&asm_name, version);
        // a nested type: Outer+Inner names its enclosing TypeRef as scope
        let parts: Vec<&str> = name.split('+').collect();
        let mut scope = code(Coding::ResolutionScope, ASSEMBLY_REF, a);
        let mut row = 0;
        for (k, part) in parts.iter().enumerate() {
            let space = if k == 0 { ns.as_str() } else { "" };
            row = self.type_ref(scope, space, part);
            scope = code(Coding::ResolutionScope, TYPE_REF, row);
        }
        row
    }

    fn type_spec(&mut self, sig: Vec<u8>) -> u32 {
        if let Some(r) = self.type_specs.get(&sig) {
            return *r;
        }
        let b = self.blobs.blob(&sig);
        let row = self.add(TYPE_SPEC, vec![Col::Blob(b)]);
        self.type_specs.insert(sig, row);
        row
    }

    /// TypeDefOrRef coded index for a type expression (a TypeSpec when it
    /// is not a plain named type).
    fn type_token_coded(&mut self, t: &TExpr) -> ExecResult<u32> {
        match t {
            TExpr::Own(k) => Ok(code(Coding::TypeDefOrRef, TYPE_DEF, self.type_row[*k])),
            TExpr::Runtime(id) if self.plain(*id) => Ok(code(Coding::TypeDefOrRef, TYPE_REF, self.runtime_type_ref(*id))),
            other => {
                let mut sig = Vec::new();
                self.texpr_sig(other, &mut sig)?;
                Ok(code(Coding::TypeDefOrRef, TYPE_SPEC, self.type_spec(sig)))
            }
        }
    }

    /// A metadata token (for IL) for a type expression.
    fn type_token(&mut self, t: &TExpr) -> ExecResult<u32> {
        let c = self.type_token_coded(t)?;
        Ok(match c & 3 {
            0 => 0x0200_0000 | (c >> 2),
            1 => 0x0100_0000 | (c >> 2),
            _ => 0x1B00_0000 | (c >> 2),
        })
    }

    /// Whether a runtime type is referenced by name alone (no generic
    /// arguments, not an array or a primitive).
    fn plain(&self, t: TypeId) -> bool {
        let ty = self.loader.registry.ty(t);
        let core = self.loader.core();
        ty.generic_args.is_empty() && !ty.is_array() && ty.primitive.is_none() && t != core.object && t != core.string && t != core.void
    }

    fn runtime_sig(&mut self, t: TypeId, out: &mut Vec<u8>) -> ExecResult<()> {
        let core = self.loader.core();
        if t == core.void {
            out.push(0x01);
            return Ok(());
        }
        if t == core.object {
            out.push(0x1C);
            return Ok(());
        }
        if t == core.string {
            out.push(0x0E);
            return Ok(());
        }
        let ty = self.loader.registry.ty(t);
        if let Some(p) = ty.primitive {
            out.push(match p {
                Primitive::Boolean => 0x02,
                Primitive::Char => 0x03,
                Primitive::SByte => 0x04,
                Primitive::Byte => 0x05,
                Primitive::Int16 => 0x06,
                Primitive::UInt16 => 0x07,
                Primitive::Int32 => 0x08,
                Primitive::UInt32 => 0x09,
                Primitive::Int64 => 0x0A,
                Primitive::UInt64 => 0x0B,
                Primitive::Single => 0x0C,
                Primitive::Double => 0x0D,
                Primitive::IntPtr => 0x18,
                Primitive::UIntPtr => 0x19,
                Primitive::Void => 0x01,
            });
            return Ok(());
        }
        if ty.kind == TypeKind::SzArray {
            if let Some(e) = ty.element_type {
                out.push(0x1D);
                return self.runtime_sig(e, out);
            }
        }
        let value = ty.is_value_type();
        if let (Some(def), false) = (ty.generic_definition, ty.generic_args.is_empty()) {
            let args = ty.generic_args.clone();
            out.push(0x15);
            out.push(if value { 0x11 } else { 0x12 });
            let r = self.runtime_type_ref(def);
            compress(out, code(Coding::TypeDefOrRef, TYPE_REF, r));
            compress(out, args.len() as u32);
            for a in args {
                self.runtime_sig(a, out)?;
            }
            return Ok(());
        }
        out.push(if value { 0x11 } else { 0x12 });
        let r = self.runtime_type_ref(t);
        compress(out, code(Coding::TypeDefOrRef, TYPE_REF, r));
        Ok(())
    }

    fn texpr_sig(&mut self, t: &TExpr, out: &mut Vec<u8>) -> ExecResult<()> {
        match t {
            TExpr::Runtime(id) => self.runtime_sig(*id, out)?,
            TExpr::Own(k) => {
                out.push(if self.own_value[*k] { 0x11 } else { 0x12 });
                compress(out, code(Coding::TypeDefOrRef, TYPE_DEF, self.type_row[*k]));
            }
            TExpr::Var(n) => {
                out.push(0x13);
                compress(out, *n);
            }
            TExpr::MVar(n) => {
                out.push(0x1E);
                compress(out, *n);
            }
            TExpr::SzArray(e) => {
                out.push(0x1D);
                self.texpr_sig(e, out)?;
            }
            TExpr::ByRef(e) => {
                out.push(0x10);
                self.texpr_sig(e, out)?;
            }
            TExpr::Ptr(e) => {
                out.push(0x0F);
                self.texpr_sig(e, out)?;
            }
            TExpr::MdArray(rank, e) => {
                out.push(0x14);
                self.texpr_sig(e, out)?;
                compress(out, *rank);
                compress(out, 0);
                compress(out, 0);
            }
            TExpr::None => out.push(0x01),
            TExpr::Inst(def, args) => {
                out.push(0x15);
                let (value, coded) = match &**def {
                    TExpr::Own(k) => (self.own_value[*k], code(Coding::TypeDefOrRef, TYPE_DEF, self.type_row[*k])),
                    TExpr::Runtime(id) => {
                        let id = self.loader.registry.ty(*id).generic_definition.unwrap_or(*id);
                        (self.loader.registry.ty(id).is_value_type(), code(Coding::TypeDefOrRef, TYPE_REF, self.runtime_type_ref(id)))
                    }
                    _ => return Err(bad("Emit: a generic instantiation of something that is not a type")),
                };
                out.push(if value { 0x11 } else { 0x12 });
                compress(out, coded);
                compress(out, args.len() as u32);
                for a in args {
                    self.texpr_sig(a, out)?;
                }
            }
        }
        Ok(())
    }

    /// A type from another assembly's signature, re-encoded here.
    fn foreign_sig(&mut self, asm: rustclr_core::AssemblyId, sig: &TypeSig, out: &mut Vec<u8>) -> ExecResult<()> {
        let resolve = |w: &Self, token: Token| -> ExecResult<TypeId> {
            let a = w.loader.assembly(asm);
            w.loader.resolve_type_token(a, token).ok_or_else(|| bad("Emit: a type in a referenced signature cannot be named"))
        };
        match sig {
            TypeSig::Void => out.push(0x01),
            TypeSig::Boolean => out.push(0x02),
            TypeSig::Char => out.push(0x03),
            TypeSig::I1 => out.push(0x04),
            TypeSig::U1 => out.push(0x05),
            TypeSig::I2 => out.push(0x06),
            TypeSig::U2 => out.push(0x07),
            TypeSig::I4 => out.push(0x08),
            TypeSig::U4 => out.push(0x09),
            TypeSig::I8 => out.push(0x0A),
            TypeSig::U8 => out.push(0x0B),
            TypeSig::R4 => out.push(0x0C),
            TypeSig::R8 => out.push(0x0D),
            TypeSig::String => out.push(0x0E),
            TypeSig::IntPtr => out.push(0x18),
            TypeSig::UIntPtr => out.push(0x19),
            TypeSig::Object => out.push(0x1C),
            TypeSig::TypedByRef => out.push(0x16),
            TypeSig::ValueType(t) | TypeSig::Class(t) => {
                let id = resolve(self, *t)?;
                self.runtime_sig(id, out)?;
            }
            TypeSig::Ptr(e) => {
                out.push(0x0F);
                self.foreign_sig(asm, e, out)?;
            }
            TypeSig::ByRef(e) => {
                out.push(0x10);
                self.foreign_sig(asm, e, out)?;
            }
            TypeSig::SzArray(e) => {
                out.push(0x1D);
                self.foreign_sig(asm, e, out)?;
            }
            TypeSig::Array { element, rank, sizes, lo_bounds } => {
                out.push(0x14);
                self.foreign_sig(asm, element, out)?;
                compress(out, *rank);
                compress(out, sizes.len() as u32);
                for s in sizes {
                    compress(out, *s);
                }
                compress(out, lo_bounds.len() as u32);
                for b in lo_bounds {
                    // signed compression
                    let v = *b;
                    let enc = if (-64..64).contains(&v) {
                        (((v as u32) << 1) & 0x7E) | (v < 0) as u32
                    } else if (-8192..8192).contains(&v) {
                        (((v as u32) << 1) & 0x3FFE) | (v < 0) as u32
                    } else {
                        (((v as u32) << 1) & 0x1FFF_FFFE) | (v < 0) as u32
                    };
                    compress(out, enc);
                }
            }
            TypeSig::GenericInst { definition, is_value_type, args } => {
                let def = resolve(self, *definition)?;
                let def = self.loader.registry.ty(def).generic_definition.unwrap_or(def);
                out.push(0x15);
                out.push(if *is_value_type { 0x11 } else { 0x12 });
                let r = self.runtime_type_ref(def);
                compress(out, code(Coding::TypeDefOrRef, TYPE_REF, r));
                compress(out, args.len() as u32);
                for a in args {
                    self.foreign_sig(asm, a, out)?;
                }
            }
            TypeSig::Var(n) => {
                out.push(0x13);
                compress(out, *n);
            }
            TypeSig::MVar(n) => {
                out.push(0x1E);
                compress(out, *n);
            }
            TypeSig::FnPtr(m) => {
                out.push(0x1B);
                self.foreign_method_sig(asm, m, out)?;
            }
            TypeSig::Modified { required, modifier, inner } => {
                let id = resolve(self, *modifier)?;
                out.push(if *required { 0x1F } else { 0x20 });
                let r = self.runtime_type_ref(id);
                compress(out, code(Coding::TypeDefOrRef, TYPE_REF, r));
                self.foreign_sig(asm, inner, out)?;
            }
            TypeSig::Pinned(e) => {
                out.push(0x45);
                self.foreign_sig(asm, e, out)?;
            }
        }
        Ok(())
    }

    fn foreign_method_sig(&mut self, asm: rustclr_core::AssemblyId, m: &rustclr_core::metadata::MethodSig, out: &mut Vec<u8>) -> ExecResult<()> {
        let mut cc = m.calling_convention & 0x0F;
        if m.has_this {
            cc |= 0x20;
        }
        if m.explicit_this {
            cc |= 0x40;
        }
        if m.generic_param_count > 0 {
            cc |= 0x10;
        }
        out.push(cc);
        if m.generic_param_count > 0 {
            compress(out, m.generic_param_count);
        }
        compress(out, m.params.len() as u32);
        self.foreign_sig(asm, &m.return_type, out)?;
        for p in &m.params {
            self.foreign_sig(asm, p, out)?;
        }
        Ok(())
    }

    fn member_ref(&mut self, parent: u32, name: &str, sig: Vec<u8>) -> u32 {
        let key = (parent, String::from(name), sig.clone());
        if let Some(r) = self.member_refs.get(&key) {
            return *r;
        }
        let (n, b) = (self.strings.string(name), self.blobs.blob(&sig));
        let row = self.add(MEMBER_REF, vec![Col::Coded(Coding::MemberRefParent, parent), Col::Str(n), Col::Blob(b)]);
        self.member_refs.insert(key, row);
        row
    }

    /// MemberRefParent for a type expression.
    fn parent_of(&mut self, t: &TExpr) -> ExecResult<u32> {
        let c = self.type_token_coded(t)?;
        Ok(match c & 3 {
            0 => code(Coding::MemberRefParent, TYPE_DEF, c >> 2),
            1 => code(Coding::MemberRefParent, TYPE_REF, c >> 2),
            _ => code(Coding::MemberRefParent, TYPE_SPEC, c >> 2),
        })
    }

    fn own_method_sig(&mut self, spec: &Spec, ty: usize, m: usize) -> ExecResult<Vec<u8>> {
        let me = &spec.types[ty].methods[m];
        let mut out = Vec::new();
        let mut cc = 0u8;
        if me.flags & 0x10 == 0 {
            cc |= 0x20; // HASTHIS
        }
        if !me.gps.is_empty() {
            cc |= 0x10;
        }
        out.push(cc);
        if !me.gps.is_empty() {
            compress(&mut out, me.gps.len() as u32);
        }
        compress(&mut out, me.params.len() as u32);
        let (ret, params) = (me.ret.clone(), me.params.clone());
        self.texpr_sig(&ret, &mut out)?;
        for p in &params {
            self.texpr_sig(p, &mut out)?;
        }
        Ok(out)
    }

    fn own_field_sig(&mut self, spec: &Spec, ty: usize, f: usize) -> ExecResult<Vec<u8>> {
        let mut out = vec![0x06];
        let t = spec.types[ty].fields[f].ty.clone();
        self.texpr_sig(&t, &mut out)?;
        Ok(out)
    }

    /// A method token (MethodDef, MemberRef or MethodSpec).
    fn method_token(&mut self, spec: &Spec, m: &MExpr) -> ExecResult<u32> {
        Ok(match m {
            MExpr::Own(t, k) => 0x0600_0000 | self.method_row[*t][*k],
            MExpr::OwnOn(p, t, k) => {
                let parent = self.parent_of(p)?;
                let sig = self.own_method_sig(spec, *t, *k)?;
                let name = spec.types[*t].methods[*k].name.clone();
                0x0A00_0000 | self.member_ref(parent, &name, sig)
            }
            MExpr::Runtime(id, reflected) => {
                let info = self.loader.registry.method(*id);
                let (decl, name, sig, asm) = (info.declaring_type, info.name.clone(), info.signature.clone(), info.assembly);
                let r = self.loader.registry.ty(*reflected);
                let parent_type = if r.generic_definition == Some(decl) { *reflected } else { decl };
                let parent = if self.plain(parent_type) {
                    code(Coding::MemberRefParent, TYPE_REF, self.runtime_type_ref(parent_type))
                } else {
                    let mut s = Vec::new();
                    self.runtime_sig(parent_type, &mut s)?;
                    code(Coding::MemberRefParent, TYPE_SPEC, self.type_spec(s))
                };
                let mut blob = Vec::new();
                self.foreign_method_sig(asm, &sig, &mut blob)?;
                0x0A00_0000 | self.member_ref(parent, &name, blob)
            }
            MExpr::RuntimeOn(p, id) => {
                let info = self.loader.registry.method(*id);
                let (name, sig, asm) = (info.name.clone(), info.signature.clone(), info.assembly);
                let parent = self.parent_of(p)?;
                let mut blob = Vec::new();
                self.foreign_method_sig(asm, &sig, &mut blob)?;
                0x0A00_0000 | self.member_ref(parent, &name, blob)
            }
            MExpr::Inst(base, args) => {
                let b = self.method_token(spec, base)?;
                let coded = if b >> 24 == 0x06 { code(Coding::MethodDefOrRef, METHOD_DEF, b & 0xFF_FFFF) } else { code(Coding::MethodDefOrRef, MEMBER_REF, b & 0xFF_FFFF) };
                let mut inst = vec![0x0A];
                compress(&mut inst, args.len() as u32);
                for a in args {
                    self.texpr_sig(a, &mut inst)?;
                }
                let key = (coded, inst.clone());
                if let Some(r) = self.method_specs.get(&key) {
                    return Ok(0x2B00_0000 | *r);
                }
                let blob = self.blobs.blob(&inst);
                let row = self.add(METHOD_SPEC, vec![Col::Coded(Coding::MethodDefOrRef, coded), Col::Blob(blob)]);
                self.method_specs.insert(key, row);
                0x2B00_0000 | row
            }
        })
    }

    fn field_token(&mut self, spec: &Spec, f: &FExpr) -> ExecResult<u32> {
        let runtime_field = |w: &mut Self, id: u32| -> ExecResult<(String, Vec<u8>, TypeId)> {
            let info = w.loader.registry.field(rustclr_core::types::FieldId(id));
            let (name, sig, decl) = (info.name.clone(), info.signature.clone(), info.declaring_type);
            let asm = w.loader.registry.ty(decl).assembly;
            let mut blob = vec![0x06];
            w.foreign_sig(asm, &sig, &mut blob)?;
            Ok((name, blob, decl))
        };
        Ok(match f {
            FExpr::Own(t, k) => 0x0400_0000 | self.field_row[*t][*k],
            FExpr::OwnOn(p, t, k) => {
                let parent = self.parent_of(p)?;
                let sig = self.own_field_sig(spec, *t, *k)?;
                let name = spec.types[*t].fields[*k].name.clone();
                0x0A00_0000 | self.member_ref(parent, &name, sig)
            }
            FExpr::Runtime(id, reflected) => {
                let (name, blob, decl) = runtime_field(self, *id)?;
                let r = self.loader.registry.ty(*reflected);
                let parent_type = if r.generic_definition == Some(decl) { *reflected } else { decl };
                let parent = if self.plain(parent_type) {
                    code(Coding::MemberRefParent, TYPE_REF, self.runtime_type_ref(parent_type))
                } else {
                    let mut s = Vec::new();
                    self.runtime_sig(parent_type, &mut s)?;
                    code(Coding::MemberRefParent, TYPE_SPEC, self.type_spec(s))
                };
                0x0A00_0000 | self.member_ref(parent, &name, blob)
            }
            FExpr::RuntimeOn(p, id) => {
                let (name, blob, _) = runtime_field(self, *id)?;
                let parent = self.parent_of(p)?;
                0x0A00_0000 | self.member_ref(parent, &name, blob)
            }
        })
    }

    fn method_coded(&mut self, spec: &Spec, m: &MExpr, coding: Coding) -> ExecResult<u32> {
        let t = self.method_token(spec, m)?;
        let row = t & 0xFF_FFFF;
        Ok(match t >> 24 {
            0x06 => code(coding, METHOD_DEF, row),
            0x0A => code(coding, MEMBER_REF, row),
            _ => return Err(bad("Emit: a generic method instantiation cannot be used here")),
        })
    }
}

/// Patches every token operand of `il` from the generator's numbering
/// (`table << 24 | k`, k - 1 indexing the type's token list) to this image's.
fn patch_il(w: &mut W<'_>, spec: &Spec, ty: usize, il: &mut [u8], cache: &mut Vec<Option<u32>>) -> ExecResult<()> {
    let instructions = rustclr_core::opcode::decode_all(il).map_err(|e| bad(format!("Emit: IL does not decode ({e:?})")))?;
    for ins in instructions {
        if !matches!(ins.operand, rustclr_core::opcode::Operand::Token(_)) {
            continue;
        }
        let at = (ins.offset + ins.length - 4) as usize;
        let raw = u32::from_le_bytes([il[at], il[at + 1], il[at + 2], il[at + 3]]);
        let k = (raw & 0xFF_FFFF) as usize;
        let new = token_for(w, spec, ty, k, cache)?;
        il[at..at + 4].copy_from_slice(&new.to_le_bytes());
    }
    Ok(())
}

fn token_for(w: &mut W<'_>, spec: &Spec, ty: usize, k: usize, cache: &mut Vec<Option<u32>>) -> ExecResult<u32> {
    if let Some(Some(t)) = cache.get(k) {
        return Ok(*t);
    }
    let tok = spec.types[ty].tokens.get(k.wrapping_sub(1)).cloned().ok_or_else(|| bad(format!("Emit: IL names token {k}, which was never recorded")))?;
    let t = match &tok {
        Tok::Type(t) => w.type_token(t)?,
        Tok::Method(m) => w.method_token(spec, m)?,
        Tok::Field(f) => w.field_token(spec, f)?,
        Tok::Str(s) => 0x7000_0000 | w.us.user_string(s),
    };
    if cache.len() <= k {
        cache.resize(k + 1, None);
    }
    cache[k] = Some(t);
    Ok(t)
}

fn write(i: &mut Interpreter, bytes: &[u8], refs: &[Value]) -> ExecResult<Vec<u8>> {
    let spec = Parse { i, r: Reader { b: bytes, at: 0 }, refs }.spec()?;
    let mut w = W::new(&i.loader);
    let n = spec.types.len();

    // rows first: <Module> is TypeDef 1, then the types in order
    let mut next_field = 1u32;
    let mut next_method = 1u32;
    for t in &spec.types {
        w.type_row.push(0);
        w.own_value.push(is_value_parent(w.loader, &t.parent));
        let _ = t;
    }
    for (k, t) in spec.types.iter().enumerate() {
        w.type_row[k] = k as u32 + 2;
        w.field_row.push((0..t.fields.len()).map(|f| next_field + f as u32).collect());
        w.method_row.push((0..t.methods.len()).map(|m| next_method + m as u32).collect());
        next_field += t.fields.len() as u32;
        next_method += t.methods.len() as u32;
    }

    // Module, Assembly
    let module_name = w.strings.string(&spec.module);
    w.add(MODULE, vec![Col::U16(0), Col::Str(module_name), Col::Guid(1), Col::Guid(0), Col::Guid(0)]);
    let asm_name = w.strings.string(&spec.assembly);
    w.add(
        ASSEMBLY,
        vec![Col::U32(0x8004), Col::U16(spec.version[0]), Col::U16(spec.version[1]), Col::U16(spec.version[2]), Col::U16(spec.version[3]), Col::U32(0), Col::Blob(0), Col::Str(asm_name), Col::Str(0)],
    );

    // TypeDef <Module>
    let module_type = w.strings.string("<Module>");
    w.add(TYPE_DEF, vec![Col::U32(0), Col::Str(module_type), Col::Str(0), Col::Coded(Coding::TypeDefOrRef, 0), Col::Idx(FIELD, 1), Col::Idx(METHOD_DEF, 1)]);

    let mut il_section: Vec<u8> = Vec::new();
    let mut param_row = 1u32;
    let mut field_ptr = 1u32;
    let mut method_ptr = 1u32;
    let mut generic_params: Vec<(u32, u16, u16, u32, Vec<TExpr>)> = Vec::new(); // (owner coded, number, flags, name, constraints)
    let mut constants: Vec<(u32, u8, u32)> = Vec::new();
    let mut interface_impls: Vec<(u32, u32)> = Vec::new();
    let mut nested: Vec<(u32, u32)> = Vec::new();
    let mut semantics: Vec<(u16, u32, u32)> = Vec::new();
    let mut method_impls: Vec<(u32, u32, u32)> = Vec::new();
    let mut event_maps: Vec<(u32, u32)> = Vec::new();
    let mut property_maps: Vec<(u32, u32)> = Vec::new();
    let mut event_rows = 1u32;
    let mut property_rows = 1u32;
    let mut pending_events = Vec::new();
    let mut pending_props = Vec::new();
    let mut param_rows: Vec<Vec<Vec<u32>>> = Vec::new();

    for k in 0..n {
        let t = &spec.types[k];
        let row = w.type_row[k];
        let extends = match &t.parent {
            TExpr::None => Col::Coded(Coding::TypeDefOrRef, 0),
            p => Col::Coded(Coding::TypeDefOrRef, w.type_token_coded(p)?),
        };
        let (name, ns) = (w.strings.string(&t.name), w.strings.string(&t.ns));
        let mut flags = t.flags;
        if w.own_value[k] {
            flags |= 0x100; // value types and enums are sealed
        }
        w.add(TYPE_DEF, vec![Col::U32(flags), Col::Str(name), Col::Str(ns), extends, Col::Idx(FIELD, field_ptr), Col::Idx(METHOD_DEF, method_ptr)]);
        field_ptr += t.fields.len() as u32;
        method_ptr += t.methods.len() as u32;
        if t.enclosing >= 0 {
            nested.push((row, w.type_row[t.enclosing as usize]));
        }
        for (g, gp) in t.gps.iter().enumerate() {
            let name = w.strings.string(&gp.name);
            generic_params.push((code(Coding::TypeOrMethodDef, TYPE_DEF, row), g as u16, gp.flags, name, gp.constraints.clone()));
        }
        for iface in &t.interfaces {
            let c = w.type_token_coded(iface)?;
            interface_impls.push((row, c));
        }
    }

    // fields
    for k in 0..n {
        for f in 0..spec.types[k].fields.len() {
            let sig = w.own_field_sig(&spec, k, f)?;
            let field = &spec.types[k].fields[f];
            let (name, blob) = (w.strings.string(&field.name), w.blobs.blob(&sig));
            let mut flags = field.flags;
            if field.constant.is_some() {
                flags |= 0x8000; // HasDefault
            }
            let row = w.add(FIELD, vec![Col::U16(flags), Col::Str(name), Col::Blob(blob)]);
            if let Some((kind, value)) = &field.constant {
                let b = w.blobs.blob(value);
                constants.push((code(Coding::HasConstant, FIELD, row), *kind, b));
            }
        }
    }

    // methods + params + bodies
    for k in 0..n {
        let mut cache: Vec<Option<u32>> = Vec::new();
        let mut per_method = Vec::new();
        for m in 0..spec.types[k].methods.len() {
            let sig = w.own_method_sig(&spec, k, m)?;
            let me = &spec.types[k].methods[m];
            let rva = match &me.body {
                Some(body) => {
                    let mut il = body.il.clone();
                    patch_il(&mut w, &spec, k, &mut il, &mut cache)?;
                    let locals_token = if body.locals.is_empty() {
                        0
                    } else {
                        let mut s = vec![0x07];
                        compress(&mut s, body.locals.len() as u32);
                        for l in &body.locals {
                            w.texpr_sig(l, &mut s)?;
                        }
                        let row = match w.sigs.get(&s) {
                            Some(r) => *r,
                            None => {
                                let b = w.blobs.blob(&s);
                                let r = w.add(STAND_ALONE_SIG, vec![Col::Blob(b)]);
                                w.sigs.insert(s, r);
                                r
                            }
                        };
                        0x1100_0000 | row
                    };
                    // catch types
                    let mut clauses = Vec::new();
                    for c in &body.clauses {
                        let extra = if c[0] == 0 { token_for(&mut w, &spec, k, c[5] as usize, &mut cache)? } else { c[5] as u32 };
                        let flags = match c[0] {
                            0 => 0u32,
                            1 => 1,
                            2 => 2,
                            _ => 4,
                        };
                        clauses.push([flags, c[1] as u32, c[2] as u32, c[3] as u32, c[4] as u32, extra]);
                    }
                    while il_section.len() % 4 != 0 {
                        il_section.push(0);
                    }
                    let rva = 0x2000 + 72 + il_section.len() as u32;
                    let tiny = il.len() < 64 && body.max_stack <= 8 && locals_token == 0 && clauses.is_empty();
                    if tiny {
                        il_section.push(((il.len() as u8) << 2) | 2);
                    } else {
                        let mut flags = 0x3003u16;
                        if body.init_locals {
                            flags |= 0x10;
                        }
                        if !clauses.is_empty() {
                            flags |= 0x08;
                        }
                        il_section.extend_from_slice(&flags.to_le_bytes());
                        il_section.extend_from_slice(&body.max_stack.max(8).to_le_bytes());
                        il_section.extend_from_slice(&(il.len() as u32).to_le_bytes());
                        il_section.extend_from_slice(&locals_token.to_le_bytes());
                    }
                    il_section.extend_from_slice(&il);
                    if !clauses.is_empty() {
                        while il_section.len() % 4 != 0 {
                            il_section.push(0);
                        }
                        let size = 4 + 24 * clauses.len() as u32;
                        il_section.push(0x41);
                        il_section.extend_from_slice(&size.to_le_bytes()[..3]);
                        for c in clauses {
                            for v in c {
                                il_section.extend_from_slice(&v.to_le_bytes());
                            }
                        }
                    }
                    rva
                }
                None => 0,
            };
            let me = &spec.types[k].methods[m];
            let (name, blob) = (w.strings.string(&me.name), w.blobs.blob(&sig));
            let row = w.add(
                METHOD_DEF,
                vec![Col::U32(rva), Col::U16(me.impl_flags), Col::U16(me.flags), Col::Str(name), Col::Blob(blob), Col::Idx(PARAM, param_row)],
            );
            let mut prow = Vec::new();
            for p in &me.param_defs {
                let pname = w.strings.string(&p.name);
                let mut flags = p.flags;
                if p.constant.is_some() {
                    flags |= 0x1000; // HasDefault
                }
                let r = w.add(PARAM, vec![Col::U16(flags), Col::U16(p.seq), Col::Str(pname)]);
                if let Some((kind, value)) = &p.constant {
                    let b = w.blobs.blob(value);
                    constants.push((code(Coding::HasConstant, PARAM, r), *kind, b));
                }
                prow.push(r);
                param_row += 1;
            }
            per_method.push(prow);
            for (g, gp) in me.gps.iter().enumerate() {
                let gname = w.strings.string(&gp.name);
                generic_params.push((code(Coding::TypeOrMethodDef, METHOD_DEF, row), g as u16, gp.flags, gname, gp.constraints.clone()));
            }
        }
        param_rows.push(per_method);
    }

    // properties, events, overrides
    for k in 0..n {
        let t = &spec.types[k];
        let row = w.type_row[k];
        if !t.props.is_empty() {
            property_maps.push((row, property_rows));
            for p in &t.props {
                let mut sig = vec![if p.getter >= 0 && spec.types[k].methods[p.getter as usize].flags & 0x10 != 0 { 0x08u8 } else { 0x28 }];
                if p.getter < 0 && p.setter >= 0 && spec.types[k].methods[p.setter as usize].flags & 0x10 != 0 {
                    sig[0] = 0x08;
                }
                compress(&mut sig, p.params.len() as u32);
                w.texpr_sig(&p.ty, &mut sig)?;
                for q in &p.params {
                    w.texpr_sig(q, &mut sig)?;
                }
                pending_props.push((p.name.clone(), p.flags | if p.constant.is_some() { 0x1000 } else { 0 }, sig, k, p.getter, p.setter, p.constant.clone()));
                property_rows += 1;
            }
        }
        if !t.events.is_empty() {
            event_maps.push((row, event_rows));
            for e in &t.events {
                let c = w.type_token_coded(&e.ty)?;
                pending_events.push((e.name.clone(), e.flags, c, k, e.add, e.remove, e.raise));
                event_rows += 1;
            }
        }
        for (body, decl) in &t.overrides {
            let b = code(Coding::MethodDefOrRef, METHOD_DEF, w.method_row[k][*body]);
            let d = w.method_coded(&spec, decl, Coding::MethodDefOrRef)?;
            method_impls.push((row, b, d));
        }
    }
    for (name, flags, sig, k, getter, setter, constant) in pending_props {
        let (n, b) = (w.strings.string(&name), w.blobs.blob(&sig));
        let row = w.add(PROPERTY, vec![Col::U16(flags), Col::Str(n), Col::Blob(b)]);
        let assoc = code(Coding::HasSemantics, PROPERTY, row);
        if getter >= 0 {
            semantics.push((2, w.method_row[k][getter as usize], assoc));
        }
        if setter >= 0 {
            semantics.push((1, w.method_row[k][setter as usize], assoc));
        }
        if let Some((kind, value)) = constant {
            let b = w.blobs.blob(&value);
            constants.push((code(Coding::HasConstant, PROPERTY, row), kind, b));
        }
    }
    for (name, flags, c, k, add, remove, raise) in pending_events {
        let n = w.strings.string(&name);
        let row = w.add(EVENT, vec![Col::U16(flags), Col::Str(n), Col::Coded(Coding::TypeDefOrRef, c)]);
        let assoc = code(Coding::HasSemantics, EVENT, row);
        for (sem, m) in [(8u16, add), (0x10, remove), (0x20, raise)] {
            if m >= 0 {
                semantics.push((sem, w.method_row[k][m as usize], assoc));
            }
        }
    }
    for (row, list) in property_maps {
        w.add(PROPERTY_MAP, vec![Col::Idx(TYPE_DEF, row), Col::Idx(PROPERTY, list)]);
    }
    for (row, list) in event_maps {
        w.add(EVENT_MAP, vec![Col::Idx(TYPE_DEF, row), Col::Idx(EVENT, list)]);
    }

    // custom attributes: parent coded per kind
    let mut attrs: Vec<(u32, u32, u32)> = Vec::new();
    for a in &spec.attrs {
        let parent = match a.kind {
            0 => code(Coding::HasCustomAttribute, ASSEMBLY, 1),
            1 => code(Coding::HasCustomAttribute, TYPE_DEF, w.type_row[a.a as usize]),
            2 => code(Coding::HasCustomAttribute, FIELD, w.field_row[a.a as usize][a.b as usize]),
            3 => code(Coding::HasCustomAttribute, METHOD_DEF, w.method_row[a.a as usize][a.b as usize]),
            4 => code(Coding::HasCustomAttribute, PROPERTY, prop_row(&spec, a.a as usize, a.b as usize)),
            5 => code(Coding::HasCustomAttribute, EVENT, event_row(&spec, a.a as usize, a.b as usize)),
            6 => {
                let (m, p) = ((a.b >> 16) as usize, (a.b & 0xFFFF) as usize);
                code(Coding::HasCustomAttribute, PARAM, param_rows[a.a as usize][m][p])
            }
            7 => code(Coding::HasCustomAttribute, MODULE, 1),
            _ => continue,
        };
        let ctor = w.method_coded(&spec, &a.ctor, Coding::CustomAttributeType)?;
        let b = w.blobs.blob(&a.blob);
        attrs.push((parent, ctor, b));
    }

    // generic params: sorted by (owner, number); constraints after
    generic_params.sort_by_key(|g| (g.0, g.1));
    let mut constraints = Vec::new();
    for (owner, number, flags, name, cs) in generic_params {
        let row = w.add(GENERIC_PARAM, vec![Col::U16(number), Col::U16(flags), Col::Coded(Coding::TypeOrMethodDef, owner), Col::Str(name)]);
        for c in cs {
            let coded = w.type_token_coded(&c)?;
            constraints.push((row, coded));
        }
    }
    for (row, c) in constraints {
        w.add(GENERIC_PARAM_CONSTRAINT, vec![Col::Idx(GENERIC_PARAM, row), Col::Coded(Coding::TypeDefOrRef, c)]);
    }
    interface_impls.sort();
    for (class, iface) in interface_impls {
        w.add(INTERFACE_IMPL, vec![Col::Idx(TYPE_DEF, class), Col::Coded(Coding::TypeDefOrRef, iface)]);
    }
    constants.sort_by_key(|c| c.0);
    for (parent, kind, value) in constants {
        w.add(CONSTANT, vec![Col::U16(kind as u16), Col::Coded(Coding::HasConstant, parent), Col::Blob(value)]);
    }
    attrs.sort_by_key(|a| a.0);
    for (parent, ctor, value) in attrs {
        w.add(CUSTOM_ATTRIBUTE, vec![Col::Coded(Coding::HasCustomAttribute, parent), Col::Coded(Coding::CustomAttributeType, ctor), Col::Blob(value)]);
    }
    semantics.sort_by_key(|s| s.2);
    for (sem, m, assoc) in semantics {
        w.add(METHOD_SEMANTICS, vec![Col::U16(sem), Col::Idx(METHOD_DEF, m), Col::Coded(Coding::HasSemantics, assoc)]);
    }
    method_impls.sort_by_key(|m| m.0);
    for (class, body, decl) in method_impls {
        w.add(METHOD_IMPL, vec![Col::Idx(TYPE_DEF, class), Col::Coded(Coding::MethodDefOrRef, body), Col::Coded(Coding::MethodDefOrRef, decl)]);
    }
    nested.sort();
    for (inner, outer) in nested {
        w.add(NESTED_CLASS, vec![Col::Idx(TYPE_DEF, inner), Col::Idx(TYPE_DEF, outer)]);
    }

    let metadata = metadata_bytes(&mut w, &spec)?;
    Ok(pe(&il_section, &metadata))
}

fn prop_row(spec: &Spec, ty: usize, p: usize) -> u32 {
    1 + spec.types[..ty].iter().map(|t| t.props.len() as u32).sum::<u32>() + p as u32
}

fn event_row(spec: &Spec, ty: usize, e: usize) -> u32 {
    1 + spec.types[..ty].iter().map(|t| t.events.len() as u32).sum::<u32>() + e as u32
}

fn metadata_bytes(w: &mut W<'_>, spec: &Spec) -> ExecResult<Vec<u8>> {
    // #GUID: one MVID, from the assembly's name and size (deterministic)
    let mut mvid = [0u8; 16];
    let mut h: u64 = 0xcbf2_9ce4_8422_2325;
    for b in spec.assembly.bytes().chain(spec.module.bytes()).chain((w.rows[TYPE_DEF].len() as u32).to_le_bytes()) {
        h ^= b as u64;
        h = h.wrapping_mul(0x100_0000_01b3);
    }
    mvid[..8].copy_from_slice(&h.to_le_bytes());
    mvid[8..].copy_from_slice(&h.rotate_left(29).to_le_bytes());
    mvid[7] = (mvid[7] & 0x0F) | 0x40;
    mvid[8] = (mvid[8] & 0x3F) | 0x80;

    let pad4 = |v: &mut Vec<u8>| {
        while v.len() % 4 != 0 {
            v.push(0);
        }
    };
    let mut strings = core::mem::take(&mut w.strings.data);
    let mut us = core::mem::take(&mut w.us.data);
    let mut blobs = core::mem::take(&mut w.blobs.data);
    pad4(&mut strings);
    pad4(&mut us);
    pad4(&mut blobs);
    let wide_str = strings.len() > 0xFFFF;
    let wide_blob = blobs.len() > 0xFFFF;
    let counts: Vec<usize> = w.rows.iter().map(|r| r.len()).collect();
    let idx_wide = |t: usize| counts.get(t).copied().unwrap_or(0) > 0xFFFF;
    let coded_wide = |c: Coding| {
        let (bits, tables) = c.tables();
        let max = tables.iter().map(|t| counts.get(*t).copied().unwrap_or(0)).max().unwrap_or(0);
        max >= (1usize << (16 - bits))
    };

    let mut tables = Vec::new();
    tables.extend_from_slice(&0u32.to_le_bytes());
    tables.push(2);
    tables.push(0);
    tables.push((wide_str as u8) | ((wide_blob as u8) << 2));
    tables.push(1);
    let mut valid = 0u64;
    for (t, rows) in w.rows.iter().enumerate() {
        if !rows.is_empty() {
            valid |= 1 << t;
        }
    }
    let sorted: u64 = (1 << INTERFACE_IMPL) | (1 << CONSTANT) | (1 << CUSTOM_ATTRIBUTE) | (1 << METHOD_SEMANTICS) | (1 << METHOD_IMPL) | (1 << NESTED_CLASS) | (1 << GENERIC_PARAM) | (1 << GENERIC_PARAM_CONSTRAINT) | (1 << 0x0D) | (1 << DECL_SECURITY) | (1 << 0x0F) | (1 << 0x10) | (1 << 0x1C) | (1 << 0x1D);
    tables.extend_from_slice(&valid.to_le_bytes());
    tables.extend_from_slice(&sorted.to_le_bytes());
    for rows in &w.rows {
        if !rows.is_empty() {
            tables.extend_from_slice(&(rows.len() as u32).to_le_bytes());
        }
    }
    for rows in &w.rows {
        for row in rows {
            for col in row {
                let (v, wide) = match *col {
                    Col::U16(v) => (v as u32, false),
                    Col::U32(v) => {
                        tables.extend_from_slice(&v.to_le_bytes());
                        continue;
                    }
                    Col::Str(v) => (v, wide_str),
                    Col::Guid(v) => (v, false),
                    Col::Blob(v) => (v, wide_blob),
                    Col::Idx(t, v) => (v, idx_wide(t)),
                    Col::Coded(c, v) => (v, coded_wide(c)),
                };
                if wide {
                    tables.extend_from_slice(&v.to_le_bytes());
                } else {
                    tables.extend_from_slice(&(v as u16).to_le_bytes());
                }
            }
        }
    }
    pad4(&mut tables);

    let version = b"v4.0.30319\0\0";
    let streams: [(&str, &Vec<u8>); 5] = [("#~", &tables), ("#Strings", &strings), ("#US", &us), ("#GUID", &mvid.to_vec()), ("#Blob", &blobs)];
    let mvid_vec = mvid.to_vec();
    let streams: Vec<(&str, &Vec<u8>)> = streams.iter().map(|(n, d)| (*n, if *n == "#GUID" { &mvid_vec } else { *d })).collect();
    let mut header_len = 16 + version.len() + 4;
    for (name, _) in &streams {
        let n = name.len() + 1;
        header_len += 8 + n.div_ceil(4) * 4;
    }
    let mut out = Vec::new();
    out.extend_from_slice(&0x424A_5342u32.to_le_bytes());
    out.extend_from_slice(&1u16.to_le_bytes());
    out.extend_from_slice(&1u16.to_le_bytes());
    out.extend_from_slice(&0u32.to_le_bytes());
    out.extend_from_slice(&(version.len() as u32).to_le_bytes());
    out.extend_from_slice(version);
    out.extend_from_slice(&0u16.to_le_bytes());
    out.extend_from_slice(&(streams.len() as u16).to_le_bytes());
    let mut offset = header_len as u32;
    for (name, data) in &streams {
        out.extend_from_slice(&offset.to_le_bytes());
        out.extend_from_slice(&(data.len() as u32).to_le_bytes());
        out.extend_from_slice(name.as_bytes());
        out.push(0);
        pad4(&mut out);
        offset += data.len() as u32;
    }
    debug_assert_eq!(out.len(), header_len);
    for (_, data) in &streams {
        out.extend_from_slice(data);
    }
    Ok(out)
}

/// A PE32 image (IL only, AnyCPU) with one .text section: the CLI header,
/// the method bodies, the metadata.
fn pe(il: &[u8], metadata: &[u8]) -> Vec<u8> {
    const FILE_ALIGN: usize = 0x200;
    const SECTION_RVA: u32 = 0x2000;
    let mut text = vec![0u8; 72];
    text.extend_from_slice(il);
    while text.len() % 4 != 0 {
        text.push(0);
    }
    let md_rva = SECTION_RVA + text.len() as u32;
    text.extend_from_slice(metadata);
    // CLI header
    let cli: [u32; 2] = [72, 0];
    text[0..4].copy_from_slice(&cli[0].to_le_bytes());
    text[4..6].copy_from_slice(&2u16.to_le_bytes());
    text[6..8].copy_from_slice(&5u16.to_le_bytes());
    text[8..12].copy_from_slice(&md_rva.to_le_bytes());
    text[12..16].copy_from_slice(&(metadata.len() as u32).to_le_bytes());
    text[16..20].copy_from_slice(&1u32.to_le_bytes()); // ILONLY
    let virtual_size = text.len() as u32;
    let raw_size = text.len().div_ceil(FILE_ALIGN) * FILE_ALIGN;
    text.resize(raw_size, 0);

    let mut out = vec![0u8; FILE_ALIGN];
    out[0] = b'M';
    out[1] = b'Z';
    out[0x3C..0x40].copy_from_slice(&0x80u32.to_le_bytes());
    let mut p = 0x80;
    let mut put = |out: &mut Vec<u8>, bytes: &[u8]| {
        out[p..p + bytes.len()].copy_from_slice(bytes);
        p += bytes.len();
    };
    put(&mut out, b"PE\0\0");
    // COFF
    put(&mut out, &0x14Cu16.to_le_bytes());
    put(&mut out, &1u16.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0xE0u16.to_le_bytes());
    put(&mut out, &0x2102u16.to_le_bytes());
    // optional header (PE32)
    let size_of_image = SECTION_RVA + (virtual_size.div_ceil(0x2000) * 0x2000);
    put(&mut out, &0x10Bu16.to_le_bytes());
    put(&mut out, &[8, 0]);
    put(&mut out, &(raw_size as u32).to_le_bytes()); // SizeOfCode
    put(&mut out, &0u32.to_le_bytes()); // SizeOfInitializedData
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes()); // AddressOfEntryPoint
    put(&mut out, &SECTION_RVA.to_le_bytes()); // BaseOfCode
    put(&mut out, &0u32.to_le_bytes()); // BaseOfData
    put(&mut out, &0x0040_0000u32.to_le_bytes());
    put(&mut out, &0x2000u32.to_le_bytes());
    put(&mut out, &(FILE_ALIGN as u32).to_le_bytes());
    for v in [4u16, 0, 0, 0, 4, 0] {
        put(&mut out, &v.to_le_bytes());
    }
    put(&mut out, &0u32.to_le_bytes()); // Win32VersionValue
    put(&mut out, &size_of_image.to_le_bytes());
    put(&mut out, &(FILE_ALIGN as u32).to_le_bytes()); // SizeOfHeaders
    put(&mut out, &0u32.to_le_bytes()); // CheckSum
    put(&mut out, &3u16.to_le_bytes()); // CUI
    put(&mut out, &0x8540u16.to_le_bytes());
    for v in [0x10_0000u32, 0x1000, 0x10_0000, 0x1000, 0, 16] {
        put(&mut out, &v.to_le_bytes());
    }
    for d in 0..16 {
        let (rva, size) = if d == 14 { (SECTION_RVA, 72u32) } else { (0, 0) };
        put(&mut out, &rva.to_le_bytes());
        put(&mut out, &size.to_le_bytes());
    }
    // section header
    put(&mut out, b".text\0\0\0");
    put(&mut out, &virtual_size.to_le_bytes());
    put(&mut out, &SECTION_RVA.to_le_bytes());
    put(&mut out, &(raw_size as u32).to_le_bytes());
    put(&mut out, &(FILE_ALIGN as u32).to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0u32.to_le_bytes());
    put(&mut out, &0x6000_0020u32.to_le_bytes());
    out.extend_from_slice(&text);
    out
}

/// `EmitPal.BindImage(builder, type, kind, index)`: after an image was
/// loaded, makes a builder the reflection handle of what it defined: kind 1
/// the index-th field declared on `type`, kind 2 the index-th method.
fn bind_image(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let builder = arg_handle(i, a, 0)?;
    let t = { let v = arg(i, a, 1)?; v.as_handle().filter(|h| !h.is_null()).and_then(|h| i.type_from_object(h)) };
    let Some(t) = t else { return Ok(Some(Value::I32(-1))) };
    let kind = arg_i32(i, a, 2)?;
    let index = arg_i32(i, a, 3)?.max(0) as usize;
    let r = &i.loader.registry;
    let id = if kind == 1 {
        let ty = r.ty(t);
        let mut own: Vec<_> = ty.instance_fields.iter().chain(&ty.static_fields).copied().filter(|f| r.field(*f).declaring_type == t).collect();
        own.sort_by_key(|f| r.field(*f).token.row());
        own.get(index).map(|f| f.index() as i32)
    } else {
        let mut own: Vec<_> = r.ty(t).methods.iter().copied().filter(|m| r.method(*m).declaring_type == t).collect();
        own.sort_by_key(|m| r.method(*m).token.row());
        own.get(index).map(|m| m.index() as i32)
    };
    let Some(id) = id else { return Ok(Some(Value::I32(-1))) };
    i.heap.with_mut::<ClrObject, _>(builder, |o| {
        if let Some(f) = o.fields.get_mut(0) {
            *f = Value::I32(id);
        }
        if let Some(f) = o.fields.get_mut(1) {
            *f = Value::I32(t.index() as i32);
        }
    });
    Ok(Some(Value::I32(id)))
}
