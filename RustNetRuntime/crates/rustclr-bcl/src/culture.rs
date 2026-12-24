//! Cultures: `CultureInfo`, `NumberFormatInfo`, `DateTimeFormatInfo`, and what
//! the formatting in [`crate::format`] asks of them.
//!
//! # Which culture a number is written in
//!
//! The one passed (`x.ToString("N0", culture)`), or the current one. The
//! formatters are pure functions called from many places, so the choice is not
//! an argument: a native that takes a provider opens a [`scope`], and the
//! formatters ask [`numbers`] and [`dates`]. Both answer `None` for the
//! invariant culture, which keeps the common path free of lookups.
//!
//! The current culture is the invariant one until a program sets another.
//! .NET takes the machine's; here a program has to say so, and one that never
//! does prints the same everywhere.
//!
//! # Data
//!
//! `cultures.txt` is written by `tools/cultures/cultures.cs` from .NET's own
//! tables. A culture is one line of text and stays one: `NumberFormatInfo` and
//! `DateTimeFormatInfo` hold their members as a single tab-separated string,
//! so an object costs one string until something is formatted with it.
//!
//! Boards leave the `cultures` feature off and have the invariant culture only.

use crate::support::*;
use rustclr_core::{ClrExceptionKind, ClrObject, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;
// Arc, not Rc: on a no_std build with real threads (Buitenzorg's clrhost) the
// records a thread took out of the shared state outlive the lock.
use alloc::sync::Arc as Rc;

pub(crate) const CULTURE: &str = "System.Globalization.CultureInfo";
const NUMBERS: &str = "System.Globalization.NumberFormatInfo";
const DATES: &str = "System.Globalization.DateTimeFormatInfo";
const TEXT: &str = "System.Globalization.TextInfo";

#[cfg(feature = "cultures")]
const TABLE: &str = include_str!("cultures.txt");
#[cfg(not(feature = "cultures"))]
const TABLE: &str = "";

/// The members of `NumberFormatInfo`, in the order of the table. A name ending
/// in `#` is an `int`, in `[]` a list of them.
const NUMBER_MEMBERS: [&str; 25] = [
    "NumberDecimalSeparator", "NumberGroupSeparator", "NumberGroupSizes[]", "NumberDecimalDigits#", "NumberNegativePattern#",
    "NegativeSign", "PositiveSign",
    "CurrencySymbol", "CurrencyDecimalSeparator", "CurrencyGroupSeparator", "CurrencyGroupSizes[]", "CurrencyDecimalDigits#",
    "CurrencyPositivePattern#", "CurrencyNegativePattern#",
    "PercentSymbol", "PercentDecimalSeparator", "PercentGroupSeparator", "PercentGroupSizes[]", "PercentDecimalDigits#",
    "PercentPositivePattern#", "PercentNegativePattern#",
    "NaNSymbol", "PositiveInfinitySymbol", "NegativeInfinitySymbol", "PerMilleSymbol",
];

/// Those of `DateTimeFormatInfo`. A name ending in `|` is a list of strings.
const DATE_MEMBERS: [&str; 19] = [
    "MonthNames|", "AbbreviatedMonthNames|", "MonthGenitiveNames|", "AbbreviatedMonthGenitiveNames|",
    "DayNames|", "AbbreviatedDayNames|", "ShortestDayNames|", "AMDesignator", "PMDesignator",
    "DateSeparator", "TimeSeparator", "ShortDatePattern", "LongDatePattern", "ShortTimePattern", "LongTimePattern",
    "FullDateTimePattern", "YearMonthPattern", "MonthDayPattern", "FirstDayOfWeek#",
];

// ── what the formatters see ──────────────────────────────────────────────────

/// A `NumberFormatInfo`, taken apart.
#[derive(Debug)]
pub struct Numbers(Vec<String>);

/// Which of the three sets of separators and patterns a number is written with.
#[derive(Clone, Copy, PartialEq)]
pub enum Style {
    Number,
    Currency,
    Percent,
}

impl Numbers {
    fn new(record: &str) -> Numbers {
        let mut fields: Vec<String> = record.split('\t').map(String::from).collect();
        fields.resize(NUMBER_MEMBERS.len(), String::new());
        Numbers(fields)
    }

    fn number(&self, at: usize) -> usize {
        self.0[at].parse().unwrap_or(0)
    }

    pub fn decimal(&self) -> &str {
        &self.0[0]
    }

    pub fn negative(&self) -> &str {
        &self.0[5]
    }

    pub fn positive(&self) -> &str {
        &self.0[6]
    }

    /// The separator of groups, and the symbol and the separators of money.
    pub(crate) fn typed_symbols(&self) -> [&str; 4] {
        [&self.0[1], &self.0[7], &self.0[8], &self.0[9]]
    }

    /// The names of what is no number: NaN and the infinities.
    pub(crate) fn no_numbers(&self) -> [&str; 3] {
        [&self.0[21], &self.0[22], &self.0[23]]
    }

    pub fn percent(&self) -> &str {
        &self.0[14]
    }

    /// How many decimals `N`, `C` and `P` show when the format does not say.
    pub fn digits(&self, style: Style) -> usize {
        self.number(match style {
            Style::Number => 3,
            Style::Currency => 11,
            Style::Percent => 18,
        })
    }

    /// `-1234.5E+05` as this culture writes it, without groups.
    pub fn plain(&self, invariant: &str) -> String {
        match invariant {
            "NaN" => return self.0[21].clone(),
            "∞" => return self.0[22].clone(),
            "-∞" => return self.0[23].clone(),
            _ => {}
        }
        let mut out = String::with_capacity(invariant.len() + 2);
        for c in invariant.chars() {
            match c {
                '.' => out.push_str(self.decimal()),
                '-' => out.push_str(self.negative()),
                '+' => out.push_str(&self.0[6]),
                other => out.push(other),
            }
        }
        out
    }

    /// Digits with this culture's groups.
    pub fn grouped(&self, digits: &str, style: Style) -> String {
        let (separator, sizes) = match style {
            Style::Number => (1, 2),
            Style::Currency => (9, 10),
            Style::Percent => (16, 17),
        };
        let separator = &self.0[separator];
        let sizes: Vec<usize> = self.0[sizes].split('|').filter_map(|s| s.parse().ok()).collect();
        // Where groups end, counted from the right. The last size repeats,
        // and a size of zero puts everything left over in one group.
        let mut cuts = Vec::new();
        let (mut at, mut n) = (0, 0);
        loop {
            let size = sizes.get(n).or(sizes.last()).copied().unwrap_or(0);
            if size == 0 || at + size >= digits.len() {
                break;
            }
            at += size;
            cuts.push(digits.len() - at);
            n += 1;
        }
        let mut out = String::with_capacity(digits.len() + cuts.len() * separator.len());
        for (i, c) in digits.char_indices() {
            if cuts.contains(&i) {
                out.push_str(separator);
            }
            out.push(c);
        }
        out
    }

    /// `-1234.50` as `N`, `C` or `P` write it: groups, symbol and pattern.
    pub fn styled(&self, invariant: &str, style: Style) -> String {
        let (negative, body) = match invariant.strip_prefix('-') {
            Some(rest) => (true, rest),
            None => (false, invariant),
        };
        let (int, frac) = body.split_once('.').unwrap_or((body, ""));
        let mut digits = self.grouped(int, style);
        if !frac.is_empty() {
            digits.push_str(&self.0[match style {
                Style::Number => 0,
                Style::Currency => 8,
                Style::Percent => 15,
            }]);
            digits.push_str(frac);
        }
        let pattern = match (style, negative) {
            (Style::Number, false) => "n",
            (Style::Number, true) => pick(&["(n)", "-n", "- n", "n-", "n -"], self.number(4)),
            (Style::Currency, false) => pick(&["$n", "n$", "$ n", "n $"], self.number(12)),
            (Style::Currency, true) => pick(
                &[
                    "($n)", "-$n", "$-n", "$n-", "(n$)", "-n$", "n-$", "n$-", "-n $", "-$ n", "n $-", "$ n-", "$ -n", "n- $", "($ n)",
                    "(n $)", "$- n",
                ],
                self.number(13),
            ),
            (Style::Percent, false) => pick(&["n %", "n%", "%n", "% n"], self.number(19)),
            (Style::Percent, true) => pick(
                &["-n %", "-n%", "-%n", "%-n", "%n-", "n-%", "n%-", "-% n", "n %-", "% n-", "% -n", "n- %"],
                self.number(20),
            ),
        };
        let mut out = String::with_capacity(digits.len() + 8);
        for c in pattern.chars() {
            match c {
                'n' => out.push_str(&digits),
                '$' => out.push_str(&self.0[7]),
                '%' => out.push_str(self.percent()),
                '-' => out.push_str(self.negative()),
                other => out.push(other),
            }
        }
        out
    }

    /// Text a person typed in this culture, in the invariant form the parsers
    /// read: groups gone, `.` for decimals, `-` for minus.
    pub fn invariant(&self, text: &str, groups: bool) -> String {
        // The marks that keep a number in order among right-to-left letters.
        let unmarked = |s: &str| -> String { s.chars().filter(|c| !matches!(c, '\u{200e}' | '\u{200f}' | '\u{61c}')).collect() };
        let mut t = unmarked(text.trim());
        let mut negative = false;
        if t.starts_with('(') && t.ends_with(')') {
            negative = true;
            t = t[1..t.len() - 1].into();
        }
        let mut decimal = self.decimal();
        for symbol in [&self.0[7], &self.0[14]] {
            let symbol = unmarked(symbol);
            if !symbol.is_empty() && t.contains(symbol.as_str()) {
                t = t.replace(symbol.as_str(), "");
                // Switzerland writes 1234,5 and 1234.50 CHF.
                decimal = if symbol == self.0[7] { &self.0[8] } else { decimal };
            }
        }
        for group in [&self.0[1], &self.0[9]] {
            // A group written as a no-break space is typed as a space.
            if !groups {
                if !group.is_empty() && *group != self.0[0] {
                    t = t.replace(group.as_str(), "?");
                }
                continue;
            }
            if matches!(group.as_str(), "\u{a0}" | "\u{202f}") {
                t = t.trim().replace([' ', '\u{a0}', '\u{202f}'], "");
            } else if !group.is_empty() && *group != self.0[0] {
                t = t.replace(group.as_str(), "");
            }
        }
        // `.` left over here separates nothing in this culture: spoil it.
        if decimal != "." {
            t = t.replace('.', "?").replace(decimal, ".");
        }
        t = t.replace(unmarked(self.negative()).as_str(), "-");
        // Currencies put the sign and the number apart, on either side.
        let mut t = t.trim();
        if let Some(rest) = t.strip_prefix('-').or_else(|| t.strip_suffix('-')) {
            negative = true;
            t = rest.trim();
        }
        if negative { format!("-{t}") } else { t.into() }
    }
}

fn pick<'a>(patterns: &[&'a str], index: usize) -> &'a str {
    patterns.get(index).copied().unwrap_or(patterns[0])
}

/// A `DateTimeFormatInfo`, taken apart.
#[derive(Debug)]
pub struct Dates {
    fields: Vec<String>,
    lists: Vec<Vec<String>>,
}

impl Dates {
    fn new(record: &str) -> Dates {
        let mut fields: Vec<String> = record.split('\t').map(String::from).collect();
        fields.resize(DATE_MEMBERS.len(), String::new());
        let lists = fields[..7].iter().map(|f| f.split('|').map(String::from).collect()).collect();
        Dates { fields, lists }
    }

    /// The name of a month, 1 to 12. `genitive` is the form that follows a day
    /// in the languages that have one: `2 декабря`, but `Декабрь 2026`.
    pub fn month(&self, month: i64, short: bool, genitive: bool) -> &str {
        let plain = short as usize;
        let list = if genitive && self.lists[plain + 2].len() >= 12 { plain + 2 } else { plain };
        self.lists[list].get((month - 1) as usize).map(String::as_str).unwrap_or("")
    }

    pub fn day(&self, day_of_week: i64, short: bool) -> &str {
        self.lists[4 + short as usize].get(day_of_week as usize).map(String::as_str).unwrap_or("")
    }

    pub fn half(&self, afternoon: bool) -> &str {
        &self.fields[7 + afternoon as usize]
    }

    pub fn date_separator(&self) -> &str {
        &self.fields[9]
    }

    pub fn time_separator(&self) -> &str {
        &self.fields[10]
    }

    /// What a one-letter format stands for, where that depends on the culture.
    pub fn pattern(&self, format: &str) -> Option<String> {
        let f = |at: usize| self.fields[at].as_str();
        Some(match format {
            "" | "G" => format!("{} {}", f(11), f(14)),
            "g" => format!("{} {}", f(11), f(13)),
            "d" => f(11).into(),
            "D" => f(12).into(),
            "t" => f(13).into(),
            "T" => f(14).into(),
            "f" => format!("{} {}", f(12), f(13)),
            "F" => f(15).into(),
            "Y" | "y" => f(16).into(),
            "M" | "m" => f(17).into(),
            _ => return None,
        })
    }

    /// Whether the day comes before the month in a date written in digits.
    pub fn day_first(&self) -> bool {
        let p = &self.fields[11];
        match (p.find('d'), p.find('M')) {
            (Some(d), Some(m)) => d < m,
            _ => false,
        }
    }

    /// The same for the year.
    pub fn year_first(&self) -> bool {
        let p = &self.fields[11];
        p.find('y').unwrap_or(9) < p.find('M').unwrap_or(0)
    }
}

// ── the one in effect ────────────────────────────────────────────────────────

/// What numbers and dates are written with; `None` is the invariant culture.
#[derive(Clone, Default)]
struct Active {
    numbers: Option<Rc<Numbers>>,
    dates: Option<Rc<Dates>>,
}

#[derive(Default)]
struct State {
    /// The current culture, as this thread last read it.
    current: Active,
    /// Which [`shared`] setting that was.
    version: u32,
    /// The provider of the call being made.
    scoped: Option<Active>,
    /// The providers of interpolated strings under construction.
    handlers: Vec<(Handle, Active)>,
    /// The last records taken apart: a page formats with the same one
    /// thousands of times.
    last_numbers: Option<(String, Option<Rc<Numbers>>)>,
    last_dates: Option<(String, Option<Rc<Dates>>)>,
}

#[cfg(feature = "std")]
mod shared {
    use super::State;
    use core::cell::RefCell;
    use std::sync::Mutex;

    std::thread_local! {
        static STATE: RefCell<State> = RefCell::new(State::default());
        /// The program this thread last ran a native of, by its heap.
        static OWNER: core::cell::Cell<usize> = const { core::cell::Cell::new(0) };
    }

    /// The current culture of each program in the process, newest last. Two
    /// interpreters on two threads (tests run that way) each have their own;
    /// the threads of one program share it.
    static CURRENT: Mutex<Vec<(usize, (String, String))>> = Mutex::new(Vec::new());

    pub(super) fn with_state<R>(f: impl FnOnce(&mut State) -> R) -> R {
        STATE.with(|s| f(&mut s.borrow_mut()))
    }

    /// Says which program this thread runs. `true` if that changed.
    pub(super) fn own(key: usize) -> bool {
        OWNER.with(|o| o.replace(key) != key)
    }

    /// Forgets a program's culture: a new interpreter may get a heap where an
    /// old one's was.
    pub(super) fn forget(key: usize) {
        CURRENT.lock().unwrap_or_else(|e| e.into_inner()).retain(|(k, _)| *k != key);
    }

    pub(super) fn with_current<R>(f: impl FnOnce(&mut (String, String)) -> R) -> R {
        let owner = OWNER.with(|o| o.get());
        let mut all = CURRENT.lock().unwrap_or_else(|e| e.into_inner());
        // A thread that has not said which program it runs reads the culture
        // set last, which is the one program's in a process with one.
        let at = match all.iter().position(|(k, _)| *k == owner) {
            Some(at) => at,
            None if owner == 0 && !all.is_empty() => all.len() - 1,
            None => {
                all.push((owner, Default::default()));
                all.len() - 1
            }
        };
        f(&mut all[at].1)
    }
}

/// No `std` but real threads (an embedder's, through rustclr-thread): no
/// thread-locals, so each thread's state is found by its id under a lock, and
/// the program's current culture is shared, as with `std`.
#[cfg(all(not(feature = "std"), feature = "threads"))]
mod shared {
    use super::State;
    use crate::prelude::*;
    use rustclr_thread::sync::Mutex;

    /// (thread id, its state); the oldest entries go past this many threads.
    const KEEP: usize = 64;
    static STATE: Mutex<Vec<(u64, State)>> = Mutex::new(Vec::new());
    static CURRENT: Mutex<Option<(String, String)>> = Mutex::new(None);

    pub(super) fn with_state<R>(f: impl FnOnce(&mut State) -> R) -> R {
        let me = rustclr_thread::thread::current().id().as_u64();
        let mut all = STATE.lock().unwrap_or_else(|e| e.into_inner());
        let at = match all.iter().position(|(id, _)| *id == me) {
            Some(at) => at,
            None => {
                if all.len() >= KEEP {
                    all.remove(0);
                }
                all.push((me, State::default()));
                all.len() - 1
            }
        };
        f(&mut all[at].1)
    }

    pub(super) fn with_current<R>(f: impl FnOnce(&mut (String, String)) -> R) -> R {
        let mut c = CURRENT.lock().unwrap_or_else(|e| e.into_inner());
        f(c.get_or_insert_with(Default::default))
    }

    /// One program per process here.
    pub(super) fn own(_key: usize) -> bool {
        false
    }

    pub(super) fn forget(_key: usize) {}
}

#[cfg(all(not(feature = "std"), not(feature = "threads")))]
mod shared {
    use super::State;
    use crate::prelude::*;
    use core::cell::RefCell;

    /// Without `std` and without threads there is one thread (WebAssembly, an MCU).
    struct Single<T>(RefCell<Option<T>>);
    unsafe impl<T> Sync for Single<T> {}

    static STATE: Single<State> = Single(RefCell::new(None));
    static CURRENT: Single<(String, String)> = Single(RefCell::new(None));

    pub(super) fn with_state<R>(f: impl FnOnce(&mut State) -> R) -> R {
        f(STATE.0.borrow_mut().get_or_insert_with(State::default))
    }

    pub(super) fn with_current<R>(f: impl FnOnce(&mut (String, String)) -> R) -> R {
        f(CURRENT.0.borrow_mut().get_or_insert_with(Default::default))
    }

    /// One thread, one program.
    pub(super) fn own(_key: usize) -> bool {
        false
    }

    pub(super) fn forget(_key: usize) {}
}


/// Zero until a program sets a culture or passes one, so that the programs
/// that never do pay one load.
static USED: core::sync::atomic::AtomicU32 = core::sync::atomic::AtomicU32::new(0);

fn active() -> Active {
    use core::sync::atomic::Ordering::Acquire;
    let version = USED.load(Acquire);
    shared::with_state(|s| {
        if let Some(scoped) = &s.scoped {
            return scoped.clone();
        }
        if s.version != version {
            let (numbers, dates) = shared::with_current(|c| c.clone());
            s.current = Active { numbers: s.numbers_of(&numbers), dates: s.dates_of(&dates) };
            s.version = version;
        }
        s.current.clone()
    })
}

impl State {
    fn numbers_of(&mut self, record: &str) -> Option<Rc<Numbers>> {
        if let Some((text, made)) = &self.last_numbers {
            if text == record {
                return made.clone();
            }
        }
        let made = (!record.is_empty() && record != invariant_numbers()).then(|| Rc::new(Numbers::new(record)));
        self.last_numbers = Some((record.into(), made.clone()));
        made
    }

    fn dates_of(&mut self, record: &str) -> Option<Rc<Dates>> {
        if let Some((text, made)) = &self.last_dates {
            if text == record {
                return made.clone();
            }
        }
        let made = (!record.is_empty() && record != invariant_dates()).then(|| Rc::new(Dates::new(record)));
        self.last_dates = Some((record.into(), made.clone()));
        made
    }
}

#[inline]
fn unused() -> bool {
    !cfg!(feature = "cultures") || USED.load(core::sync::atomic::Ordering::Acquire) == 0
}

/// How numbers are written now, or `None` for the invariant way.
pub fn numbers() -> Option<Rc<Numbers>> {
    if unused() { None } else { active().numbers }
}

/// The same for dates.
pub fn dates() -> Option<Rc<Dates>> {
    if unused() { None } else { active().dates }
}

/// `text`, an invariant number, in the culture in effect.
pub fn plain(text: String) -> String {
    match numbers() {
        Some(n) => n.plain(&text),
        // The invariant culture's own name for it, where a program asks for
        // that culture; without one `∞` is what .NET prints on most machines.
        None if text.ends_with('∞') && !unused() && (shared::with_state(|s| s.scoped.is_some()) || shared::with_current(|c| !c.0.is_empty())) => text.replace('∞', "Infinity"),
        None => text,
    }
}

/// Typed text in the form the parsers read; see [`Numbers::invariant`].
pub fn typed(text: &str, groups: bool) -> String {
    match numbers() {
        Some(n) => n.invariant(text, groups),
        None => crate::format::typed(text, groups),
    }
}

/// Puts back what was in effect before, when dropped.
pub(crate) struct Scope(Option<Option<Active>>);

impl Drop for Scope {
    fn drop(&mut self) {
        if let Some(before) = self.0.take() {
            shared::with_state(|s| s.scoped = before);
        }
    }
}

fn enter(active: Option<Active>) -> Scope {
    match active {
        Some(a) => Scope(Some(shared::with_state(|s| s.scoped.replace(a)))),
        None => Scope(None),
    }
}

/// Formats and parses with the culture among the arguments of a native, if
/// there is one: `ToString(format, provider)`, `Parse(text, styles, provider)`.
/// Makes the current culture this thread reads `i`'s.
fn own(i: &Interpreter) {
    if shared::own(i.heap.key()) {
        shared::with_state(|s| s.version = 0);
    }
}

pub(crate) fn scope(i: &mut Interpreter, a: &[Value]) -> Scope {
    if !cfg!(feature = "cultures") {
        return Scope(None);
    }
    own(i);
    for value in a.iter().skip(1).rev() {
        let Value::Obj(h) = value else { continue };
        if h.is_null() {
            continue;
        }
        if let Some(active) = provided(i, *h) {
            return enter(Some(active));
        }
    }
    Scope(None)
}

/// The same for a single value, which may be the first argument.
pub(crate) fn scope_of(i: &mut Interpreter, provider: &Value) -> Scope {
    if cfg!(feature = "cultures") {
        own(i);
    }
    match provider {
        Value::Obj(h) if !h.is_null() && cfg!(feature = "cultures") => {
            let found = provided(i, *h);
            enter(found)
        }
        _ => Scope(None),
    }
}

/// What a provider stands for, or `None` when the object is not one.
fn provided(i: &mut Interpreter, h: Handle) -> Option<Active> {
    let ty = i.heap.with::<ClrObject, _>(h, |o| o.type_id)?;
    let name = {
        let t = i.loader.registry.ty(ty);
        if t.namespace != "System.Globalization" {
            return None;
        }
        t.full_name()
    };
    match name.as_str() {
        CULTURE => {
            let (numbers, dates) = (member(i, h, 1)?, member(i, h, 2)?);
            let (numbers, dates) = (record(i, numbers), record(i, dates));
            Some(made(&numbers, &dates))
        }
        NUMBERS => {
            let numbers = record(i, h);
            let dates = dates();
            let numbers = shared::with_state(|s| s.numbers_of(&numbers));
            touch();
            Some(Active { numbers, dates })
        }
        DATES => {
            let dates = record(i, h);
            let numbers = numbers();
            let dates = shared::with_state(|s| s.dates_of(&dates));
            touch();
            Some(Active { numbers, dates })
        }
        _ => None,
    }
}

fn made(numbers: &str, dates: &str) -> Active {
    touch();
    shared::with_state(|s| Active { numbers: s.numbers_of(numbers), dates: s.dates_of(dates) })
}

/// From here on [`unused`] is false.
fn touch() {
    use core::sync::atomic::Ordering::*;
    let _ = USED.compare_exchange(0, 1, AcqRel, Acquire);
}

// ── interpolated strings with a provider ─────────────────────────────────────

/// `string.Create(culture, $"{x:N0}")`: the compiler gives the provider to the
/// handler's constructor, and the holes come in later calls.
pub(crate) fn begin_handler(i: &mut Interpreter, a: &[Value], handler: Handle) {
    if !cfg!(feature = "cultures") {
        return;
    }
    for value in a.iter().skip(3) {
        let Value::Obj(h) = value else { continue };
        if h.is_null() {
            continue;
        }
        if let Some(active) = provided(i, *h) {
            shared::with_state(|s| {
                // What an exception left behind.
                if s.handlers.len() > 64 {
                    s.handlers.clear();
                }
                s.handlers.push((handler, active));
            });
        }
    }
}

pub(crate) fn handler_scope(handler: Option<Handle>) -> Scope {
    if unused() {
        return Scope(None);
    }
    let found = handler.and_then(|h| shared::with_state(|s| s.handlers.iter().find(|(x, _)| *x == h).map(|(_, a)| a.clone())));
    enter(found)
}

pub(crate) fn end_handler(handler: Handle) {
    if !unused() {
        shared::with_state(|s| s.handlers.retain(|(x, _)| *x != handler));
    }
}

// ── the objects ──────────────────────────────────────────────────────────────

fn member(i: &Interpreter, h: Handle, slot: usize) -> Option<Handle> {
    i.heap.with::<ClrObject, _>(h, |o| o.fields.get(slot).and_then(|v| v.as_handle())).flatten().filter(|h| !h.is_null())
}

/// The one string a `NumberFormatInfo` or `DateTimeFormatInfo` is.
fn record(i: &mut Interpreter, h: Handle) -> String {
    member(i, h, 0).and_then(|s| i.string_value(s)).unwrap_or_default()
}

fn line(name: &str) -> Option<&'static str> {
    TABLE.lines().find(|l| l.split('\t').next().is_some_and(|n| n.eq_ignore_ascii_case(name)))
}

/// The columns `from..to` of a line.
fn columns(line: &'static str, from: usize, to: usize) -> &'static str {
    let start = line.match_indices('\t').nth(from - 1).map_or(line.len(), |(at, _)| at + 1);
    let end = line.match_indices('\t').nth(to - 1).map_or(line.len(), |(at, _)| at);
    &line[start.min(end)..end]
}

const FIRST_DATE: usize = 3 + NUMBER_MEMBERS.len();
const COLUMNS: usize = FIRST_DATE + DATE_MEMBERS.len();

fn invariant_numbers() -> &'static str {
    TABLE.lines().next().map_or("", |l| columns(l, 3, FIRST_DATE))
}

fn invariant_dates() -> &'static str {
    TABLE.lines().next().map_or("", |l| columns(l, FIRST_DATE, COLUMNS))
}

/// The table's line for a name: its own, that of its language (`id`, `de-LU`),
/// or the invariant one.
fn data_for(name: &str) -> &'static str {
    let language = name.split(['-', '_']).next().unwrap_or("");
    line(name)
        .or_else(|| TABLE.lines().find(|l| l.split(['-', '\t']).next().is_some_and(|n| !n.is_empty() && n.eq_ignore_ascii_case(language))))
        .or_else(|| TABLE.lines().next())
        .unwrap_or("")
}

/// `ID-id` → `id-ID`, `zh-hans` → `zh-Hans`. `None` for what is not a name.
fn well_formed(name: &str) -> Option<String> {
    let mut out = String::new();
    for (n, part) in name.split(['-', '_']).enumerate() {
        if part.is_empty() && !name.is_empty() || part.len() > 8 || !part.bytes().all(|b| b.is_ascii_alphanumeric()) {
            return None;
        }
        if n == 0 {
            if part.len() == 1 || part.len() > 3 {
                return None;
            }
            out.push_str(&part.to_ascii_lowercase());
            continue;
        }
        out.push('-');
        match part.len() {
            2 => out.push_str(&part.to_ascii_uppercase()),
            4 => {
                out.push_str(&part[..1].to_ascii_uppercase());
                out.push_str(&part[1..].to_ascii_lowercase());
            }
            _ => out.push_str(part),
        }
    }
    Some(out)
}

fn set(i: &mut Interpreter, h: Handle, slot: usize, value: Value) {
    i.heap.with_mut::<ClrObject, _>(h, |o| {
        if o.fields.len() <= slot {
            o.fields.resize(slot + 1, Value::Null);
        }
        o.fields[slot] = value;
    });
}

fn allocate(i: &mut Interpreter, type_name: &str) -> ExecResult<Handle> {
    let ty = i
        .loader
        .registry
        .find_type_by_name(type_name)
        .ok_or_else(|| ExecutionError::InvalidProgram(format!("{type_name} is not registered")))?;
    Ok(i.alloc_object(ty))
}

/// Makes an allocated object a `NumberFormatInfo` or `DateTimeFormatInfo`.
fn fill_record(i: &mut Interpreter, h: Handle, text: &str) {
    let s = string_value(i, text);
    set(i, h, 0, s);
}

/// Makes an allocated object the culture `name`.
fn fill_culture(i: &mut Interpreter, h: Handle, name: &str) -> ExecResult<()> {
    let Some(name) = well_formed(name) else {
        return Err(ExecutionError::exception(
            ClrExceptionKind::Argument,
            format!("Culture is not supported. (Parameter 'name')\n{name} is an invalid culture identifier."),
        ));
    };
    let data = data_for(&name);
    // Held by the culture as soon as they exist.
    let text = string_value(i, &name);
    set(i, h, 0, text);
    let numbers = allocate(i, NUMBERS)?;
    set(i, h, 1, Value::Obj(numbers));
    fill_record(i, numbers, columns(data, 3, FIRST_DATE));
    let dates = allocate(i, DATES)?;
    set(i, h, 2, Value::Obj(dates));
    fill_record(i, dates, columns(data, FIRST_DATE, COLUMNS));
    Ok(())
}

/// `CultureInfo.X` kept in a static slot, made from `name` on first use.
fn kept(i: &mut Interpreter, slot: usize, name: &str) -> ExecResult<Handle> {
    let field = static_field(i, slot)?;
    i.loader.catch_up();
    if let Some(h) = i.loader.static_value(field).as_handle().filter(|h| !h.is_null()) {
        return Ok(h);
    }
    let made = allocate(i, CULTURE)?;
    i.loader.set_static(field, Value::Obj(made));
    fill_culture(i, made, name)?;
    Ok(made)
}

fn static_field(i: &Interpreter, slot: usize) -> ExecResult<rustclr_core::FieldId> {
    i.loader
        .registry
        .find_type_by_name(CULTURE)
        .and_then(|t| i.loader.registry.ty(t).static_fields.get(slot).copied())
        .ok_or_else(|| ExecutionError::InvalidProgram("CultureInfo has no static slots".into()))
}

const INVARIANT: usize = 0;
const CURRENT: usize = 1;
const CURRENT_UI: usize = 2;

/// What the formatters use when no provider is given, from the current
/// culture's object. Called again when a member of one changes.
fn publish(i: &mut Interpreter) -> ExecResult<()> {
    let field = static_field(i, CURRENT)?;
    let Some(culture) = i.loader.static_value(field).as_handle().filter(|h| !h.is_null()) else { return Ok(()) };
    let (Some(numbers), Some(dates)) = (member(i, culture, 1), member(i, culture, 2)) else { return Ok(()) };
    let records = (record(i, numbers), record(i, dates));
    own(i);
    shared::with_current(|c| *c = records);
    // Never back to zero, and the first setting is never mistaken for none.
    let _ = USED.fetch_update(core::sync::atomic::Ordering::AcqRel, core::sync::atomic::Ordering::Acquire, |v| {
        Some(v.wrapping_add(1).max(2))
    });
    Ok(())
}

fn culture_name(i: &mut Interpreter, h: Handle) -> String {
    member(i, h, 0).and_then(|s| i.string_value(s)).unwrap_or_default()
}

/// `get_NumberGroupSeparator` → its column, from the method being called.
fn called_member(i: &Interpreter, members: &[&'static str]) -> Option<(usize, &'static str)> {
    let name = i.current_native_method().map(|m| i.loader.registry.method(m).name.clone())?;
    let wanted = name.get(4..)?;
    members.iter().enumerate().find(|(_, m)| m.trim_end_matches(['#', '[', ']', '|']) == wanted).map(|(n, m)| (n, *m))
}

fn get_member(i: &mut Interpreter, a: &[Value], members: &[&'static str]) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let Some((column, member)) = called_member(i, members) else { return Ok(Some(Value::Null)) };
    let record = record(i, this);
    let mut text = record.split('\t').nth(column).unwrap_or("").to_string();
    if member.ends_with('#') {
        return Ok(Some(Value::I32(text.parse().unwrap_or(0))));
    }
    if member.ends_with("[]") {
        let sizes: Vec<Value> = text.split('|').filter_map(|s| s.parse().ok()).map(Value::I32).collect();
        let int = i.loader.primitive_type(rustclr_core::Primitive::Int32);
        let array = i.alloc_array(int, sizes.len());
        i.heap.with_mut::<rustclr_core::ClrArray, _>(array, |a| {
            for (n, size) in sizes.iter().enumerate() {
                a.storage.set(n, size);
            }
        });
        return Ok(Some(Value::Obj(array)));
    }
    if member.ends_with('|') {
        // Without forms of their own the genitive names are the plain ones.
        if text.is_empty() && matches!(column, 2 | 3) {
            text = record.split('\t').nth(column - 2).unwrap_or("").to_string();
        }
        let mut names: Vec<String> = text.split('|').map(String::from).collect();
        // The thirteenth month some calendars have.
        if column < 4 {
            names.push(String::new());
        }
        return Ok(Some(Value::Obj(crate::support::string_array(i, &names))));
    }
    Ok(Some(string_value(i, &text)))
}

fn set_member(i: &mut Interpreter, a: &[Value], members: &[&'static str]) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let Some((column, member)) = called_member(i, members) else { return Ok(None) };
    if matches!(i.heap.with::<ClrObject, _>(this, |o| o.fields.get(1).cloned()).flatten(), Some(Value::I32(1))) {
        return Err(read_only());
    }
    let given = arg(i, a, 1)?;
    let text = if member.ends_with('#') {
        given.as_i32().unwrap_or(0).to_string()
    } else {
        let h = given
            .as_handle()
            .filter(|h| !h.is_null())
            .ok_or_else(|| ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null."))?;
        match i.string_value(h) {
            Some(text) => text,
            None => {
                let values = crate::support::array_values(i, h);
                let mut parts: Vec<String> = values.iter().map(|v| crate::support::display(i, v)).collect();
                parts.truncate(if member.ends_with('|') && column < 4 { 12 } else { parts.len() });
                parts.join("|")
            }
        }
    };
    let record = record(i, this);
    let mut fields: Vec<&str> = record.split('\t').collect();
    fields.resize(members.len(), "");
    fields[column] = &text;
    // `FullDateTimePattern` follows the two patterns it is made of.
    let full;
    if members.len() == DATE_MEMBERS.len() && matches!(column, 12 | 14) {
        full = format!("{} {}", fields[12], fields[14]);
        fields[15] = &full;
    }
    let joined = fields.join("\t");
    fill_record(i, this, &joined);
    publish(i)?;
    Ok(None)
}

fn read_only() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidOperation, "Instance is read-only.")
}

/// A copy that can be changed.
fn copy_record(i: &mut Interpreter, h: Handle, type_name: &str) -> ExecResult<Handle> {
    let text = record(i, h);
    let made = allocate(i, type_name)?;
    fill_record(i, made, &text);
    Ok(made)
}

// ── registration ─────────────────────────────────────────────────────────────

pub(crate) fn register(interp: &mut Interpreter) {
    shared::forget(interp.heap.key());
    let key = |ty: &str, member: &str| -> &'static str { Box::leak(format!("{ty}::{member}").into_boxed_str()) };

    interp.register_native(key(CULTURE, "get_InvariantCulture()"), |i, _| Ok(Some(Value::Obj(kept(i, INVARIANT, "")?))));
    for (name, slot) in [
        ("CurrentCulture", CURRENT),
        ("DefaultThreadCurrentCulture", CURRENT),
        ("CurrentUICulture", CURRENT_UI),
        ("DefaultThreadCurrentUICulture", CURRENT_UI),
    ] {
        let (get, put): (rustclr_core::NativeFn, rustclr_core::NativeFn) = if slot == CURRENT {
            (|i, _| Ok(Some(Value::Obj(kept(i, CURRENT, "")?))), |i, a| {
                let given = arg_handle(i, a, 0)?;
                let field = static_field(i, CURRENT)?;
                i.loader.set_static(field, Value::Obj(given));
                publish(i)?;
                Ok(None)
            })
        } else {
            (|i, _| Ok(Some(Value::Obj(kept(i, CURRENT_UI, "")?))), |i, a| {
                let given = arg_handle(i, a, 0)?;
                let field = static_field(i, CURRENT_UI)?;
                i.loader.set_static(field, Value::Obj(given));
                Ok(None)
            })
        };
        interp.register_native(key(CULTURE, &format!("get_{name}()")), get);
        interp.register_native(key(CULTURE, &format!("set_{name}/1")), put);
    }
    interp.register_native(key(CULTURE, "get_InstalledUICulture()"), |i, _| Ok(Some(Value::Obj(kept(i, INVARIANT, "")?))));
    for ctor in [".ctor(string)", ".ctor/2"] {
        interp.register_native(key(CULTURE, ctor), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let name = arg_string(i, a, 1)?;
            fill_culture(i, this, &name)?;
            Ok(None)
        });
    }
    for name in ["GetCultureInfo(string)", "GetCultureInfo/2", "CreateSpecificCulture(string)"] {
        interp.register_native(key(CULTURE, name), |i, a| {
            let name = arg_string(i, a, 0)?;
            let made = allocate(i, CULTURE)?;
            fill_culture(i, made, &name)?;
            Ok(Some(Value::Obj(made)))
        });
    }
    for name in ["get_Name()", "ToString()", "get_IetfLanguageTag()"] {
        interp.register_native(key(CULTURE, name), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let name = culture_name(i, this);
            Ok(Some(string_value(i, &name)))
        });
    }
    for (name, column) in [("get_EnglishName()", 1), ("get_DisplayName()", 1), ("get_NativeName()", 2)] {
        let f: rustclr_core::NativeFn = if column == 1 { |i, a| described(i, a, 1) } else { |i, a| described(i, a, 2) };
        interp.register_native(key(CULTURE, name), f);
    }
    interp.register_native(key(CULTURE, "get_TwoLetterISOLanguageName()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let name = culture_name(i, this);
        let language = name.split('-').next().filter(|l| !l.is_empty()).unwrap_or("iv");
        Ok(Some(string_value(i, language)))
    });
    interp.register_native(key(CULTURE, "get_IsNeutralCulture()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let name = culture_name(i, this);
        Ok(Some(Value::I32((!name.is_empty() && !name.contains('-')) as i32)))
    });
    interp.register_native(key(CULTURE, "get_IsReadOnly()"), |_, _| Ok(Some(Value::I32(0))));
    interp.register_native(key(CULTURE, "get_Parent()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let name = culture_name(i, this);
        let parent = name.rsplit_once('-').map_or("", |(p, _)| p).to_string();
        let made = allocate(i, CULTURE)?;
        fill_culture(i, made, &parent)?;
        Ok(Some(Value::Obj(made)))
    });
    interp.register_native(key(CULTURE, "Equals/1"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let Some(other) = arg(i, a, 1)?.as_handle().filter(|h| !h.is_null()) else { return Ok(Some(Value::I32(0))) };
        let same_type = i.type_of(this) == i.type_of(other);
        Ok(Some(Value::I32((same_type && culture_name(i, this) == culture_name(i, other)) as i32)))
    });
    interp.register_native(key(CULTURE, "GetHashCode()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let name = culture_name(i, this);
        Ok(Some(Value::I32(name.bytes().fold(17i32, |h, b| h.wrapping_mul(31).wrapping_add(b as i32)))))
    });
    for (name, slot) in [("NumberFormat", 1), ("DateTimeFormat", 2)] {
        let (get, put): (rustclr_core::NativeFn, rustclr_core::NativeFn) =
            if slot == 1 { (|i, a| part(i, a, 1), |i, a| set_part(i, a, 1)) } else { (|i, a| part(i, a, 2), |i, a| set_part(i, a, 2)) };
        interp.register_native(key(CULTURE, &format!("get_{name}()")), get);
        interp.register_native(key(CULTURE, &format!("set_{name}/1")), put);
    }
    interp.register_native(key(CULTURE, "Clone()"), |i, a| {
        let this = arg_handle(i, a, 0)?;
        let made = allocate(i, CULTURE)?;
        let name = culture_name(i, this);
        let text = string_value(i, &name);
        set(i, made, 0, text);
        for (slot, ty) in [(1, NUMBERS), (2, DATES)] {
            if let Some(source) = member(i, this, slot) {
                let copy = copy_record(i, source, ty)?;
                set(i, made, slot, Value::Obj(copy));
            }
        }
        Ok(Some(Value::Obj(made)))
    });
    interp.register_native(key(CULTURE, "ReadOnly/1"), |i, a| Ok(Some(arg(i, a, 0)?)));
    interp.register_native(key(CULTURE, "GetFormat/1"), |i, a| {
        let wanted = arg(i, a, 1)?;
        let name = match wanted.as_handle().and_then(|h| i.heap.with::<ClrObject, _>(h, |o| o.fields.first().and_then(|v| v.as_i32())).flatten()).map(|t| rustclr_core::TypeId(t as u32)) {
            Some(t) => i.loader.registry.ty(t).full_name(),
            None => String::new(),
        };
        match name.as_str() {
            NUMBERS => part(i, a, 1),
            DATES => part(i, a, 2),
            _ => Ok(Some(Value::Null)),
        }
    });

    // NumberFormatInfo and DateTimeFormatInfo.
    for (ty, members, first, get, put) in [
        (
            NUMBERS,
            &NUMBER_MEMBERS[..],
            1,
            (|i, a| get_member(i, a, &NUMBER_MEMBERS)) as rustclr_core::NativeFn,
            (|i, a| set_member(i, a, &NUMBER_MEMBERS)) as rustclr_core::NativeFn,
        ),
        (DATES, &DATE_MEMBERS[..], 2, |i, a| get_member(i, a, &DATE_MEMBERS), |i, a| set_member(i, a, &DATE_MEMBERS)),
    ] {
        for member in members {
            let name = member.trim_end_matches(['#', '[', ']', '|']);
            interp.register_native(key(ty, &format!("get_{name}()")), get);
            interp.register_native(key(ty, &format!("set_{name}/1")), put);
        }
        let numbers = first == 1;
        interp.register_native(
            key(ty, ".ctor()"),
            if numbers {
                |i, a| {
                    let this = arg_handle(i, a, 0)?;
                    fill_record(i, this, invariant_numbers());
                    Ok(None)
                }
            } else {
                |i, a| {
                    let this = arg_handle(i, a, 0)?;
                    fill_record(i, this, invariant_dates());
                    Ok(None)
                }
            },
        );
        interp.register_native(
            key(ty, "Clone()"),
            if numbers {
                |i, a| {
                    let this = arg_handle(i, a, 0)?;
                    Ok(Some(Value::Obj(copy_record(i, this, NUMBERS)?)))
                }
            } else {
                |i, a| {
                    let this = arg_handle(i, a, 0)?;
                    Ok(Some(Value::Obj(copy_record(i, this, DATES)?)))
                }
            },
        );
        for (property, slot) in [("get_InvariantInfo()", INVARIANT), ("get_CurrentInfo()", CURRENT)] {
            let f: rustclr_core::NativeFn = match (numbers, slot) {
                (true, INVARIANT) => |i, _| shared_part(i, INVARIANT, 1),
                (true, _) => |i, _| shared_part(i, CURRENT, 1),
                (false, INVARIANT) => |i, _| shared_part(i, INVARIANT, 2),
                (false, _) => |i, _| shared_part(i, CURRENT, 2),
            };
            interp.register_native(key(ty, property), f);
        }
        interp.register_native(
            key(ty, "GetInstance/1"),
            if numbers { |i, a| instance(i, a, 1) } else { |i, a| instance(i, a, 2) },
        );
        interp.register_native(key(ty, "ReadOnly/1"), |i, a| {
            let given = arg_handle(i, a, 0)?;
            let ty = i.type_of(given).map(|t| i.loader.registry.ty(t).full_name()).unwrap_or_default();
            let copy = copy_record(i, given, &ty)?;
            set(i, copy, 1, Value::I32(1));
            Ok(Some(Value::Obj(copy)))
        });
        interp.register_native(key(ty, "get_IsReadOnly()"), |i, a| {
            let this = arg_handle(i, a, 0)?;
            let flag = i.heap.with::<ClrObject, _>(this, |o| matches!(o.fields.get(1), Some(Value::I32(1)))).unwrap_or(false);
            Ok(Some(Value::I32(flag as i32)))
        });
    }
    for (name, f) in [
        ("GetMonthName(int)", (|i, a| name_of(i, a, 0)) as rustclr_core::NativeFn),
        ("GetAbbreviatedMonthName(int)", |i, a| name_of(i, a, 1)),
        ("GetDayName/1", |i, a| name_of(i, a, 4)),
        ("GetAbbreviatedDayName/1", |i, a| name_of(i, a, 5)),
        ("GetShortestDayName/1", |i, a| name_of(i, a, 6)),
    ] {
        interp.register_native(key(DATES, name), f);
    }

    // TextInfo: case, which is the same in every culture here.
    interp.register_native(key(CULTURE, "get_TextInfo()"), |i, _| Ok(Some(Value::Obj(allocate(i, TEXT)?))));
    interp.register_native(key(TEXT, "ToTitleCase(string)"), |i, a| {
        let text = arg_string(i, a, 1)?;
        let title = title_case(&text);
        Ok(Some(string_value(i, &title)))
    });
    interp.register_native(key(TEXT, "ToUpper(string)"), |i, a| {
        let text = arg_string(i, a, 1)?.to_uppercase();
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native(key(TEXT, "ToLower(string)"), |i, a| {
        let text = arg_string(i, a, 1)?.to_lowercase();
        Ok(Some(string_value(i, &text)))
    });
    interp.register_native(key(TEXT, "get_ListSeparator()"), |i, _| Ok(Some(string_value(i, ","))));
}

/// Every word with a capital, except the ones all in capitals, as .NET does.
fn title_case(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let mut word = String::new();
    fn flush(word: &mut String, out: &mut String) {
        let letters = || word.chars().filter(|c| c.is_alphabetic());
        if letters().count() > 1 && letters().all(char::is_uppercase) {
            out.push_str(word);
        } else {
            let mut chars = word.chars();
            if let Some(first) = chars.next() {
                out.extend(first.to_uppercase());
                out.push_str(&chars.as_str().to_lowercase());
            }
        }
        word.clear();
    }
    for c in text.chars() {
        // An apostrophe belongs to its word.
        if c.is_alphabetic() || (!word.is_empty() && (c == '\'' || c.is_numeric())) {
            word.push(c);
        } else {
            flush(&mut word, &mut out);
            out.push(c);
        }
    }
    flush(&mut word, &mut out);
    out
}

fn described(i: &mut Interpreter, a: &[Value], column: usize) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let name = culture_name(i, this);
    let text = match (line(&name), data_for(&name)) {
        (Some(l), _) => l.split('\t').nth(column).unwrap_or("").to_string(),
        // `id`: "Indonesian (Indonesia)" without the country.
        (None, l) if !name.contains('-') && l.starts_with(name.as_str()) => {
            let full = l.split('\t').nth(column).unwrap_or("");
            full.split(" (").next().unwrap_or(full).to_string()
        }
        _ => name,
    };
    Ok(Some(string_value(i, &text)))
}

fn part(i: &mut Interpreter, a: &[Value], slot: usize) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    Ok(Some(member(i, this, slot).map_or(Value::Null, Value::Obj)))
}

fn set_part(i: &mut Interpreter, a: &[Value], slot: usize) -> ExecResult<Option<Value>> {
    let (this, given) = (arg_handle(i, a, 0)?, arg_handle(i, a, 1)?);
    set(i, this, slot, Value::Obj(given));
    publish(i)?;
    Ok(None)
}

fn shared_part(i: &mut Interpreter, culture: usize, slot: usize) -> ExecResult<Option<Value>> {
    let h = kept(i, culture, "")?;
    Ok(Some(member(i, h, slot).map_or(Value::Null, Value::Obj)))
}

/// `NumberFormatInfo.GetInstance(provider)`.
fn instance(i: &mut Interpreter, a: &[Value], slot: usize) -> ExecResult<Option<Value>> {
    let Some(h) = arg(i, a, 0)?.as_handle().filter(|h| !h.is_null()) else { return shared_part(i, CURRENT, slot) };
    let name = i.type_of(h).map(|t| i.loader.registry.ty(t).full_name()).unwrap_or_default();
    match (name.as_str(), slot) {
        (CULTURE, _) => Ok(Some(member(i, h, slot).map_or(Value::Null, Value::Obj))),
        (NUMBERS, 1) | (DATES, 2) => Ok(Some(Value::Obj(h))),
        _ => shared_part(i, CURRENT, slot),
    }
}

/// `GetMonthName(12)`, `GetDayName(DayOfWeek.Monday)`.
fn name_of(i: &mut Interpreter, a: &[Value], list: usize) -> ExecResult<Option<Value>> {
    let this = arg_handle(i, a, 0)?;
    let given = arg_i32(i, a, 1)?;
    let record = record(i, this);
    let index = if list < 4 { given - 1 } else { given };
    let names = record.split('\t').nth(list).unwrap_or("");
    let name = usize::try_from(index).ok().and_then(|n| names.split('|').nth(n));
    match name {
        Some(name) => Ok(Some(string_value(i, name))),
        None if list < 4 && given == 13 => Ok(Some(string_value(i, ""))),
        None => Err(ExecutionError::exception(ClrExceptionKind::ArgumentOutOfRange, "Valid values are between 1 and 13, inclusive.")),
    }
}

#[cfg(all(test, feature = "cultures"))]
mod tests {
    use super::*;

    fn numbers_for(name: &str) -> Numbers {
        Numbers::new(columns(data_for(name), 3, FIRST_DATE))
    }

    #[test]
    fn every_line_has_every_column() {
        for l in TABLE.lines() {
            assert_eq!(l.split('\t').count(), COLUMNS, "{}", l.split('\t').next().unwrap());
            let dates = Dates::new(columns(l, FIRST_DATE, COLUMNS));
            assert_eq!(dates.lists[0].len(), 12);
            assert_eq!(dates.lists[4].len(), 7);
        }
    }

    #[test]
    fn groups_follow_the_culture() {
        assert_eq!(numbers_for("id-ID").grouped("1234567", Style::Number), "1.234.567");
        assert_eq!(numbers_for("hi-IN").grouped("123456789", Style::Number), "12,34,56,789");
        assert_eq!(numbers_for("en-US").grouped("123", Style::Number), "123");
        assert_eq!(numbers_for("id").styled("-1234.50", Style::Number), "-1.234,50");
    }

    #[test]
    fn typed_numbers_become_invariant() {
        assert_eq!(numbers_for("id-ID").invariant("1.234,5", true), "1234.5");
        assert_eq!(numbers_for("id-ID").invariant("-Rp1.500", true), "-1500");
        assert_eq!(numbers_for("fr-FR").invariant("1 234,5", true), "1234.5");
        assert_eq!(numbers_for("en-US").invariant("1,234.5", true), "1234.5");
    }

    #[test]
    fn names_are_put_in_their_usual_form() {
        assert_eq!(well_formed("ID-id").as_deref(), Some("id-ID"));
        assert_eq!(well_formed("zh-hans-cn").as_deref(), Some("zh-Hans-CN"));
        assert_eq!(well_formed("").as_deref(), Some(""));
        assert_eq!(well_formed("not a culture"), None);
    }

    #[test]
    fn titles() {
        assert_eq!(title_case("laporan BANJIR kota BEKASI, jalan o'brien"), "Laporan BANJIR Kota BEKASI, Jalan O'brien");
    }
}
