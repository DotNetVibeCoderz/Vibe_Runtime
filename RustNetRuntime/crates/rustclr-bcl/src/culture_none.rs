//! `culture.rs` without the `cultures` feature: one culture, the invariant
//! one, whatever name a program gives. For boards, where the tables and the
//! state would cost flash and RAM nobody asked for.

use crate::support::*;
use rustclr_core::{ExecResult, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// Never made; see `culture.rs` for what the members do.
pub enum Numbers {}
pub enum Dates {}

#[derive(Clone, Copy, PartialEq)]
pub enum Style {
    Number,
    Currency,
    Percent,
}

impl Numbers {
    pub fn decimal(&self) -> &str {
        match *self {}
    }
    pub fn negative(&self) -> &str {
        match *self {}
    }
    pub fn positive(&self) -> &str {
        match *self {}
    }
    pub fn percent(&self) -> &str {
        match *self {}
    }
    pub fn digits(&self, _: Style) -> usize {
        match *self {}
    }
    pub fn plain(&self, _: &str) -> String {
        match *self {}
    }
    pub fn grouped(&self, _: &str, _: Style) -> String {
        match *self {}
    }
    pub fn styled(&self, _: &str, _: Style) -> String {
        match *self {}
    }
    pub(crate) fn typed_symbols(&self) -> [&str; 4] {
        match *self {}
    }
    pub(crate) fn no_numbers(&self) -> [&str; 3] {
        match *self {}
    }
}

impl Dates {
    pub fn month(&self, _: i64, _: bool, _: bool) -> &str {
        match *self {}
    }
    pub fn day(&self, _: i64, _: bool) -> &str {
        match *self {}
    }
    pub fn half(&self, _: bool) -> &str {
        match *self {}
    }
    pub fn date_separator(&self) -> &str {
        match *self {}
    }
    pub fn time_separator(&self) -> &str {
        match *self {}
    }
    pub fn pattern(&self, _: &str) -> Option<String> {
        match *self {}
    }
    pub fn day_first(&self) -> bool {
        match *self {}
    }
    pub fn year_first(&self) -> bool {
        match *self {}
    }
}

#[inline]
pub fn numbers() -> Option<&'static Numbers> {
    None
}

#[inline]
pub fn dates() -> Option<&'static Dates> {
    None
}

#[inline]
pub fn plain(text: String) -> String {
    text
}

#[inline]
pub fn typed(text: &str, groups: bool) -> String {
    crate::format::typed(text, groups)
}

pub(crate) struct Scope;

#[inline]
pub(crate) fn scope(_: &mut Interpreter, _: &[Value]) -> Scope {
    Scope
}

#[inline]
pub(crate) fn scope_of(_: &mut Interpreter, _: &Value) -> Scope {
    Scope
}

#[inline]
pub(crate) fn begin_handler(_: &mut Interpreter, _: &[Value], _: Handle) {}

#[inline]
pub(crate) fn handler_scope(_: Option<Handle>) -> Scope {
    Scope
}

#[inline]
pub(crate) fn end_handler(_: Handle) {}

pub(crate) fn register(interp: &mut Interpreter) {
    fn make(i: &mut Interpreter, type_name: &str) -> ExecResult<Option<Value>> {
        let ty = i
            .loader
            .registry
            .find_type_by_name(type_name)
            .ok_or_else(|| rustclr_core::ExecutionError::InvalidProgram(format!("{type_name} is not registered")))?;
        Ok(Some(Value::Obj(i.alloc_object(ty))))
    }
    for name in [
        "System.Globalization.CultureInfo::get_InvariantCulture()",
        "System.Globalization.CultureInfo::get_CurrentCulture()",
        "System.Globalization.CultureInfo::get_CurrentUICulture()",
        "System.Globalization.CultureInfo::GetCultureInfo(string)",
    ] {
        interp.register_native(name, |i, _| make(i, "System.Globalization.CultureInfo"));
    }
    interp.register_native("System.Globalization.CultureInfo::.ctor(string)", |_, _| Ok(None));
    interp.register_native("System.Globalization.CultureInfo::get_Name()", |i, _| Ok(Some(string_value(i, ""))));
    interp.register_native("System.Globalization.CultureInfo::get_NumberFormat()", |i, _| {
        make(i, "System.Globalization.NumberFormatInfo")
    });
    interp.register_native("System.Globalization.NumberFormatInfo::get_NumberDecimalSeparator()", |i, _| Ok(Some(string_value(i, "."))));
}
