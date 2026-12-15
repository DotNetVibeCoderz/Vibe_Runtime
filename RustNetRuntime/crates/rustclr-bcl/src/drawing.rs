//! Natives of the two 2D libraries written in C# on top of rustclr-canvas:
//! `System.Drawing.Common` (managed/RustBCL.Drawing) and SkiaSharp
//! (managed/RustBCL.Skia). Both declare the same `CanvasPal` class in their
//! own namespace, so one set of functions serves both prefixes.
//!
//! Pixels are managed `int[]`s in the engine's premultiplied RGBA layout
//! (see rustclr-canvas), drawn on in place: the garbage collector owns every
//! bitmap, and nothing here needs a finalizer RustCLR does not have.
//!
//! Fonts come from [`rustclr_core::Host::font_file`]: the operating system's
//! font folders with `std`, `/disk/FONTS` on Buitenzorg OS. A request that
//! finds nothing falls back to the regular style (faking bold/italic), then
//! to "sans-serif"; with no font at all text is simply not drawn (measuring
//! still answers, from fallback metrics).

use crate::support::*;
use alloc::sync::Arc;
use core::cell::UnsafeCell;
use core::sync::atomic::{AtomicBool, Ordering};
use rustclr_canvas::text::{self, FontStore, Placement};
use rustclr_canvas::{Combine, Paint, StrokeIn};
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, Interpreter, Primitive, Value};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

/// A spin lock: works with and without threads, with and without std.
struct Locked<T> {
    busy: AtomicBool,
    value: UnsafeCell<T>,
}
unsafe impl<T: Send> Sync for Locked<T> {}

impl<T> Locked<T> {
    const fn new(v: T) -> Self {
        Locked { busy: AtomicBool::new(false), value: UnsafeCell::new(v) }
    }
    fn with<R>(&self, f: impl FnOnce(&mut T) -> R) -> R {
        while self.busy.compare_exchange(false, true, Ordering::Acquire, Ordering::Relaxed).is_err() {
            core::hint::spin_loop();
        }
        // SAFETY: the flag gives this closure exclusive access.
        let r = f(unsafe { &mut *self.value.get() });
        self.busy.store(false, Ordering::Release);
        r
    }
}

struct Fonts {
    store: FontStore,
    /// (requested family lower-case, style) -> font id or None (not found).
    asked: Vec<(String, i32, Option<usize>)>,
}

static FONTS: Locked<Option<Fonts>> = Locked::new(None);

fn with_fonts<R>(f: impl FnOnce(&mut Fonts) -> R) -> R {
    FONTS.with(|slot| f(slot.get_or_insert_with(|| Fonts { store: FontStore::default(), asked: Vec::new() })))
}

/// The font id for (family, style bits: 1 bold, 2 italic), asking the host on
/// first use. -1 = no font at all.
fn font_id(i: &mut Interpreter, family: &str, style: i32) -> i32 {
    let key = family.trim().to_ascii_lowercase();
    if let Some(hit) = with_fonts(|f| f.asked.iter().find(|(k, s, _)| *k == key && *s == style).map(|(_, _, id)| *id)) {
        return hit.map(|v| v as i32).unwrap_or(-1);
    }
    let (bold, italic) = (style & 1 != 0, style & 2 != 0);
    // Exact style, then the regular face (styled synthetically), then sans-serif.
    let mut found: Option<usize> = None;
    for (fam, b, it) in [(family, bold, italic), (family, false, false), ("sans-serif", bold, italic), ("sans-serif", false, false)] {
        if let Some(bytes) = i.host.font_file(fam, b, it) {
            let data = Arc::new(bytes);
            found = with_fonts(|f| f.store.register(family, bold, italic, data));
            if found.is_some() {
                break;
            }
        }
    }
    with_fonts(|f| f.asked.push((key, style, found)));
    found.map(|v| v as i32).unwrap_or(-1)
}

// ---- argument helpers ------------------------------------------------------------

fn f32s(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Vec<f32>> {
    let h = arg_handle(i, a, at)?;
    if h.is_null() {
        return Ok(Vec::new());
    }
    Ok(i.heap
        .with::<ClrArray, _>(h, |arr| match &arr.storage {
            ArrayStorage::F32(v) => v.clone(),
            other => (0..other.len()).map(|k| other.get(k).map(|v| v.as_f64().unwrap_or(0.0) as f32).unwrap_or(0.0)).collect(),
        })
        .unwrap_or_default())
}

fn i32s(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<Vec<i32>>> {
    let h = arg_handle(i, a, at)?;
    if h.is_null() {
        return Ok(None);
    }
    Ok(i.heap.with::<ClrArray, _>(h, |arr| match &arr.storage {
        ArrayStorage::I32(v) => v.clone(),
        ArrayStorage::U32(v) => v.iter().map(|x| *x as i32).collect(),
        other => (0..other.len()).map(|k| other.get(k).and_then(|v| v.as_i32()).unwrap_or(0)).collect(),
    }))
}

fn bytes_opt(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<Vec<u8>>> {
    let h = arg_handle(i, a, at)?;
    if h.is_null() {
        return Ok(None);
    }
    arg_bytes(i, a, at).map(Some)
}

fn f32(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<f32> {
    Ok(arg_f64(i, a, at)? as f32)
}

/// Runs `f` on the `int[]` at argument `at` in place. `false` if it is not one.
fn with_pixels(i: &mut Interpreter, a: &[Value], at: usize, f: impl FnOnce(&mut [i32]) -> bool) -> ExecResult<bool> {
    let h = arg_handle(i, a, at)?;
    if h.is_null() {
        return Ok(false);
    }
    Ok(i.heap
        .with_mut::<ClrArray, _>(h, |arr| match &mut arr.storage {
            ArrayStorage::I32(v) => f(v),
            _ => false,
        })
        .unwrap_or(false))
}

fn float_array(i: &mut Interpreter, v: &[f32]) -> Value {
    let t = i.loader.primitive_type(Primitive::Single);
    let h = i.alloc_array(t, v.len());
    i.heap.with_mut::<ClrArray, _>(h, |arr| {
        if let ArrayStorage::F32(s) = &mut arr.storage {
            s.copy_from_slice(v);
        } else {
            for (k, x) in v.iter().enumerate() {
                arr.storage.set(k, &Value::F(*x as f64));
            }
        }
    });
    Value::Obj(h)
}

fn bytes_value(i: &mut Interpreter, b: &[u8]) -> Value {
    Value::Obj(byte_array(i, b))
}

fn ok(b: bool) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(b as i32)))
}

fn place(v: &[f32]) -> Placement {
    let at = |k: usize| v.get(k).copied().unwrap_or(0.0);
    Placement {
        x: at(0),
        y: at(1),
        w: at(2),
        h: at(3),
        align: at(4) as u8,
        line_align: at(5) as u8,
        baseline: at(6) != 0.0,
        underline: at(7) != 0.0,
        strikeout: at(8) != 0.0,
        pad: at(9),
    }
}

// ---- natives ---------------------------------------------------------------------

// Fill(int[] px, int w, int h, float[] path, bool evenOdd, float[] xf, float[] paint, int[] colors, int[] image, byte[] mask)
fn fill(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let path = f32s(i, a, 3)?;
    let even_odd = arg_bool(i, a, 4)?;
    let xf = f32s(i, a, 5)?;
    let pf = f32s(i, a, 6)?;
    let colors = i32s(i, a, 7)?.unwrap_or_default();
    let image = i32s(i, a, 8)?;
    let mask = bytes_opt(i, a, 9)?;
    let paint = Paint { pf: &pf, colors: &colors, image: image.as_deref() };
    let r = with_pixels(i, a, 0, |px| rustclr_canvas::fill(px, w, h, &path, even_odd, &xf, &paint, mask.as_deref()))?;
    ok(r)
}

// Stroke(int[] px, int w, int h, float[] path, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, byte[] mask)
fn stroke(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let path = f32s(i, a, 3)?;
    let xf = f32s(i, a, 4)?;
    let pf = f32s(i, a, 5)?;
    let colors = i32s(i, a, 6)?.unwrap_or_default();
    let image = i32s(i, a, 7)?;
    let st = f32s(i, a, 8)?;
    let mask = bytes_opt(i, a, 9)?;
    let paint = Paint { pf: &pf, colors: &colors, image: image.as_deref() };
    let r = with_pixels(i, a, 0, |px| rustclr_canvas::stroke(px, w, h, &path, &xf, &paint, &StrokeIn(&st), mask.as_deref()))?;
    ok(r)
}

// Clear(int[] px, int w, int h, int argb)
fn clear(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h, c) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?, arg_i32(i, a, 3)? as u32);
    with_pixels(i, a, 0, |px| {
        rustclr_canvas::clear(px, w, h, c);
        true
    })?;
    Ok(None)
}

// ClearMasked(int[] px, int w, int h, int argb, byte[] mask): Clear (Src)
// inside a clip. tiny-skia's Source fill takes a memset fast path that does
// not look at the mask, so a canvas.Clear() inside ClipRect wiped the whole
// row span beyond the clip (Avalonia's dirty-rect redraws left transparent
// columns). Each pixel becomes lerp(pixel, colour, coverage).
fn clear_masked(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h, c) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)? as u32);
    let mask = bytes_opt(i, a, 4)?.unwrap_or_default();
    // premultiplied RGBA words (R in the low byte) from 0xAARRGGBB
    let (ca, cr, cg, cb) = ((c >> 24) & 0xFF, (c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF);
    let pm = |v: u32| (v * ca + 127) / 255;
    let src = [pm(cr), pm(cg), pm(cb), ca];
    with_pixels(i, a, 0, |px| {
        let n = (w * h).min(px.len()).min(mask.len());
        for k in 0..n {
            let m = mask[k] as u32;
            if m == 0 {
                continue;
            }
            let d = px[k] as u32;
            let dst = [d & 0xFF, (d >> 8) & 0xFF, (d >> 16) & 0xFF, d >> 24];
            let mut out = [0u32; 4];
            for ch in 0..4 {
                out[ch] = (dst[ch] * (255 - m) + src[ch] * m + 127) / 255;
            }
            px[k] = (out[0] | out[1] << 8 | out[2] << 16 | out[3] << 24) as i32;
        }
        true
    })?;
    Ok(None)
}

// DrawImage(int[] px, int w, int h, int[] src, int sw, int sh, float[] rects, float[] xf, float opacity, int quality, int blend, byte[] mask)
fn draw_image(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let Some(src) = i32s(i, a, 3)? else { return ok(false) };
    let (sw, sh) = (arg_i32(i, a, 4)?, arg_i32(i, a, 5)?);
    let r = f32s(i, a, 6)?;
    if r.len() < 8 {
        return ok(false);
    }
    let xf = f32s(i, a, 7)?;
    let opacity = f32(i, a, 8)?;
    let (q, b) = (arg_i32(i, a, 9)?, arg_i32(i, a, 10)?);
    let mask = bytes_opt(i, a, 11)?;
    let res = with_pixels(i, a, 0, |px| {
        rustclr_canvas::draw_image(px, w, h, &src, sw, sh, [r[0], r[1], r[2], r[3]], [r[4], r[5], r[6], r[7]], &xf, opacity, q, b, mask.as_deref())
    })?;
    ok(res)
}

// Mask(int w, int h, byte[] existing, float[] path, bool evenOdd, float[] xf, bool aa, int op)
fn mask(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 0)?, arg_i32(i, a, 1)?);
    let existing = bytes_opt(i, a, 2)?;
    let path = f32s(i, a, 3)?;
    let even_odd = arg_bool(i, a, 4)?;
    let xf = f32s(i, a, 5)?;
    let aa = arg_bool(i, a, 6)?;
    let op = Combine::from(arg_i32(i, a, 7)?);
    let m = rustclr_canvas::combine_mask(w, h, existing.as_deref(), &path, even_odd, &xf, aa, op);
    Ok(Some(bytes_value(i, &m)))
}

// CopyRect(int[] src, int sw, int sh, int[] dst, int dw, int dh, int sx, int sy, int w, int h, int dx, int dy)
fn copy_rect(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let Some(src) = i32s(i, a, 0)? else { return Ok(None) };
    let (sw, sh) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let (dw, dh) = (arg_i32(i, a, 4)?, arg_i32(i, a, 5)?);
    let v: Vec<i32> = (6..12).map(|k| arg_i32(i, a, k)).collect::<ExecResult<_>>()?;
    with_pixels(i, a, 3, |dst| {
        rustclr_canvas::copy_rect(&src, sw, sh, dst, dw, dh, v[0], v[1], v[2], v[3], v[4], v[5]);
        true
    })?;
    Ok(None)
}

// Font(string family, int style) -> int
fn font(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let family = arg_string_or_empty(i, a, 0)?;
    let style = arg_i32(i, a, 1)?;
    Ok(Some(Value::I32(font_id(i, &family, style))))
}

// FontFamily(int font) -> string
fn font_family(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)?;
    let name = if id < 0 { None } else { with_fonts(|f| f.store.real_family(id as usize)) };
    Ok(Some(match name {
        Some(n) => string_value(i, &n),
        None => Value::Null,
    }))
}

// FontMetrics(int font) -> float[9]
fn font_metrics(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)?;
    let m = with_fonts(|f| f.store.metrics(if id < 0 { usize::MAX } else { id as usize }));
    let v = [m.ascent, m.descent, m.line_gap, m.cap_height, m.x_height, m.underline_pos, m.underline_thick, m.strike_pos, m.strike_thick];
    Ok(Some(float_array(i, &v)))
}

fn font_index(id: i32) -> usize {
    if id < 0 { usize::MAX } else { id as usize }
}

// MeasureText(int font, string text, float size, float maxWidth) -> float[4] (w, h, lines, lineHeight)
fn measure_text(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let s = arg_string_or_empty(i, a, 1)?;
    let (size, max) = (f32(i, a, 2)?, f32(i, a, 3)?);
    let v = with_fonts(|f| {
        let lay = text::layout(&f.store, id, &s, size, max);
        [lay.width(), lay.height(), lay.lines.len() as f32, lay.line_height()]
    });
    Ok(Some(float_array(i, &v)))
}

// DrawText(int[] px, int w, int h, int font, string text, float size, float[] place, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, byte[] mask)
fn draw_text(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let id = arg_i32(i, a, 3)?;
    if id < 0 {
        return ok(false);
    }
    let s = arg_string_or_empty(i, a, 4)?;
    let size = f32(i, a, 5)?;
    let pl = place(&f32s(i, a, 6)?);
    let xf = f32s(i, a, 7)?;
    let pf = f32s(i, a, 8)?;
    let colors = i32s(i, a, 9)?.unwrap_or_default();
    let image = i32s(i, a, 10)?;
    let st = f32s(i, a, 11)?;
    let mask = bytes_opt(i, a, 12)?;
    let wrap = if pl.w > 0.0 && !pl.baseline { (pl.w - 2.0 * pl.pad).max(1.0) } else { 0.0 };
    // Lay out (and build glyphs) under the font lock, then draw.
    let (path, bold) = with_fonts(|f| {
        let lay = text::layout(&f.store, id as usize, &s, size, wrap);
        text::layout_path(&mut f.store, id as usize, &lay, &pl)
    });
    let Some(path) = path else { return ok(true) };
    let cmds = rustclr_canvas::geom::to_commands(&path);
    let paint = Paint { pf: &pf, colors: &colors, image: image.as_deref() };
    let r = with_pixels(i, a, 0, |px| {
        if st.is_empty() {
            let mut done = rustclr_canvas::fill(px, w, h, &cmds, false, &xf, &paint, mask.as_deref());
            if done && bold > 0.0 {
                done = rustclr_canvas::stroke(px, w, h, &cmds, &xf, &paint, &StrokeIn(&[bold, 0.0, 1.0, 4.0]), mask.as_deref());
            }
            done
        } else {
            rustclr_canvas::stroke(px, w, h, &cmds, &xf, &paint, &StrokeIn(&st), mask.as_deref())
        }
    })?;
    ok(r)
}

// TextPath(int font, string text, float size, float[] place) -> float[]
fn text_path(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)?;
    let s = arg_string_or_empty(i, a, 1)?;
    let size = f32(i, a, 2)?;
    let pl = place(&f32s(i, a, 3)?);
    let wrap = if pl.w > 0.0 && !pl.baseline { (pl.w - 2.0 * pl.pad).max(1.0) } else { 0.0 };
    let cmds = if id < 0 {
        Vec::new()
    } else {
        with_fonts(|f| {
            let lay = text::layout(&f.store, id as usize, &s, size, wrap);
            text::layout_path(&mut f.store, id as usize, &lay, &pl).0.map(|p| rustclr_canvas::geom::to_commands(&p)).unwrap_or_default()
        })
    };
    Ok(Some(float_array(i, &cmds)))
}

// CharacterRanges(int font, string text, float size, float[] place, int[] ranges) -> float[]
// `ranges` = (first, length) pairs in UTF-16 units, as .NET counts them. The
// answer per range: a count n, then n rectangles x, y, w, h (pixels) -- the
// cells of the glyphs drawn for those characters, placed exactly as DrawText
// places them.
fn character_ranges(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)?;
    let s = arg_string_or_empty(i, a, 1)?;
    let size = f32(i, a, 2)?;
    let pl = place(&f32s(i, a, 3)?);
    let r = i32s(i, a, 4)?.unwrap_or_default();
    // UTF-16 index -> byte offset (index == len maps to the end)
    let mut byte_at: Vec<u32> = Vec::with_capacity(s.len() + 1);
    for (b, c) in s.char_indices() {
        for _ in 0..c.len_utf16() {
            byte_at.push(b as u32);
        }
    }
    byte_at.push(s.len() as u32);
    let at = |u: i32| byte_at[(u.max(0) as usize).min(byte_at.len() - 1)];
    let ranges: Vec<(u32, u32)> = r.chunks(2).filter(|c| c.len() == 2).map(|c| (at(c[0]), at(c[0].saturating_add(c[1].max(0))))).collect();
    let wrap = if pl.w > 0.0 && !pl.baseline { (pl.w - 2.0 * pl.pad).max(1.0) } else { 0.0 };
    let boxes = if id < 0 {
        ranges.iter().map(|_| Vec::new()).collect()
    } else {
        with_fonts(|f| {
            let lay = text::layout(&f.store, id as usize, &s, size, wrap);
            text::range_boxes(&lay, &pl, &ranges)
        })
    };
    let mut out = Vec::new();
    for rects in boxes {
        out.push(rects.len() as f32);
        for b in rects {
            out.extend_from_slice(&b);
        }
    }
    Ok(Some(float_array(i, &out)))
}

// Advances(int font, string text, float size) -> float[]
fn advances(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let s = arg_string_or_empty(i, a, 1)?;
    let size = f32(i, a, 2)?;
    let v = with_fonts(|f| text::advances(&f.store, id, &s, size));
    Ok(Some(float_array(i, &v)))
}

// PathBounds(float[] path) -> float[4]
fn path_bounds(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let p = f32s(i, a, 0)?;
    let b = rustclr_canvas::geom::build(&p).map(|p| rustclr_canvas::geom::bounds(&p)).unwrap_or([0.0; 4]);
    Ok(Some(float_array(i, &b)))
}

// PathContains(float[] path, float x, float y, bool evenOdd) -> bool
fn path_contains(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let p = f32s(i, a, 0)?;
    let (x, y) = (f32(i, a, 1)?, f32(i, a, 2)?);
    let eo = arg_bool(i, a, 3)?;
    ok(rustclr_canvas::geom::build(&p).map(|p| rustclr_canvas::geom::contains(&p, x, y, eo)).unwrap_or(false))
}

// PathTransform(float[] path, float[] xf) -> float[]
fn path_transform(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let p = f32s(i, a, 0)?;
    let xf = f32s(i, a, 1)?;
    let v = rustclr_canvas::transform_commands(&p, &xf);
    Ok(Some(float_array(i, &v)))
}

// PathWiden(float[] path, float[] stroke, float[] xf) -> float[]
fn path_widen(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let p = f32s(i, a, 0)?;
    let st = f32s(i, a, 1)?;
    let xf = f32s(i, a, 2)?;
    let v = rustclr_canvas::widen(&p, &StrokeIn(&st), &xf);
    Ok(Some(float_array(i, &v)))
}

// PathFlatten(float[] path, float tolerance) -> float[]
fn path_flatten(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let p = f32s(i, a, 0)?;
    let tol = f32(i, a, 1)?;
    let v = rustclr_canvas::geom::build(&p).map(|p| rustclr_canvas::geom::flattened_commands(&p, tol.max(0.01))).unwrap_or_default();
    Ok(Some(float_array(i, &v)))
}

/// The last decode, so `ImageInfo` + `ImageDecode` cost one decode.
static DECODED: Locked<Option<(u64, (usize, usize, Vec<(Vec<i32>, u32)>))>> = Locked::new(None);

fn data_key(d: &[u8]) -> u64 {
    let mut h: u64 = 0xcbf2_9ce4_8422_2325 ^ d.len() as u64;
    for b in d.iter().take(4096).chain(d.iter().rev().take(512)) {
        h ^= *b as u64;
        h = h.wrapping_mul(0x100_0000_01b3);
    }
    h
}

fn with_decoded<R>(d: &[u8], f: impl FnOnce(&(usize, usize, Vec<(Vec<i32>, u32)>)) -> R) -> Option<R> {
    let k = data_key(d);
    DECODED.with(|slot| {
        if slot.as_ref().map(|(sk, _)| *sk) != Some(k) {
            *slot = rustclr_canvas::decode(d).map(|p| (k, p));
        }
        slot.as_ref().map(|(_, p)| f(p))
    })
}

// ImageInfo(byte[] data) -> long: w | h << 20 | frames << 40 (0 = not an image)
fn image_info(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let d = arg_bytes(i, a, 0)?;
    let v = with_decoded(&d, |(w, h, fr)| (*w as i64) | ((*h as i64) << 20) | ((fr.len() as i64) << 40)).unwrap_or(0);
    Ok(Some(Value::I64(v)))
}

// ImageDecode(byte[] data, int frame, int[] px) -> bool
fn image_decode(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let d = arg_bytes(i, a, 0)?;
    let frame = arg_i32(i, a, 1)?.max(0) as usize;
    let Some(pixels) = with_decoded(&d, |(_, _, fr)| fr.get(frame).map(|(p, _)| p.clone())).flatten() else { return ok(false) };
    let r = with_pixels(i, a, 2, |px| {
        let n = px.len().min(pixels.len());
        px[..n].copy_from_slice(&pixels[..n]);
        true
    })?;
    ok(r)
}

// ImageFrameDelay(byte[] data, int frame) -> int (ms)
fn image_delay(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let d = arg_bytes(i, a, 0)?;
    let frame = arg_i32(i, a, 1)?.max(0) as usize;
    let v = with_decoded(&d, |(_, _, fr)| fr.get(frame).map(|(_, ms)| *ms as i32).unwrap_or(0)).unwrap_or(0);
    Ok(Some(Value::I32(v)))
}

// ImageFormat(byte[] data) -> int (1 BMP, 2 PNG, 3 JPEG, 4 GIF)
fn image_format(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let d = arg_bytes(i, a, 0)?;
    Ok(Some(Value::I32(rustclr_canvas::codec::sniff(&d))))
}

// ImageEncode(int[] px, int w, int h, int format, int quality) -> byte[]
fn image_encode(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let px = i32s(i, a, 0)?.unwrap_or_default();
    let (w, h, f, q) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?, arg_i32(i, a, 4)?);
    let b = rustclr_canvas::encode(&px, w, h, f, q);
    Ok(Some(bytes_value(i, &b)))
}

// ToArgb(int[] px, int[] argb, int count): premultiplied -> 0xAARRGGBB
fn to_argb(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let src = i32s(i, a, 0)?.unwrap_or_default();
    let n = arg_i32(i, a, 2)?.max(0) as usize;
    with_pixels(i, a, 1, |dst| {
        for k in 0..n.min(src.len()).min(dst.len()) {
            dst[k] = rustclr_canvas::to_argb(src[k]) as i32;
        }
        true
    })?;
    Ok(None)
}

// FromArgb(int[] argb, int[] px, int count): 0xAARRGGBB -> premultiplied
fn from_argb(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let src = i32s(i, a, 0)?.unwrap_or_default();
    let n = arg_i32(i, a, 2)?.max(0) as usize;
    with_pixels(i, a, 1, |dst| {
        for k in 0..n.min(src.len()).min(dst.len()) {
            dst[k] = rustclr_canvas::from_argb(src[k] as u32);
        }
        true
    })?;
    Ok(None)
}

// Recolor(int[] px, int count, int from, int to, int tolerance): every pixel within
// tolerance of `from` (0xAARRGGBB) becomes `to` (MakeTransparent, SKBitmap replace).
fn recolor(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let n = arg_i32(i, a, 1)?.max(0) as usize;
    let (from, to, tol) = (arg_i32(i, a, 2)? as u32, arg_i32(i, a, 3)? as u32, arg_i32(i, a, 4)?.max(0));
    let to_px = rustclr_canvas::from_argb(to);
    with_pixels(i, a, 0, |px| {
        for p in px.iter_mut().take(n) {
            let c = rustclr_canvas::to_argb(*p);
            let close = [16, 8, 0].iter().all(|s| (((c >> s) & 0xFF) as i32 - ((from >> s) & 0xFF) as i32).abs() <= tol) && (c >> 24) > 0;
            if close {
                *p = to_px;
            }
        }
        true
    })?;
    Ok(None)
}

// ColorMatrix(int[] px, int count, float[] m): a 5x5 GDI+ ColorMatrix (row-vector
// convention, rows r g b a w) applied to every pixel in place.
fn color_matrix(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let n = arg_i32(i, a, 1)?.max(0) as usize;
    let m = f32s(i, a, 2)?;
    if m.len() < 25 {
        return Ok(None);
    }
    with_pixels(i, a, 0, |px| {
        for p in px.iter_mut().take(n) {
            let c = rustclr_canvas::to_argb(*p);
            let v = [((c >> 16) & 0xFF) as f32 / 255.0, ((c >> 8) & 0xFF) as f32 / 255.0, (c & 0xFF) as f32 / 255.0, (c >> 24) as f32 / 255.0, 1.0];
            let mut o = [0f32; 4];
            for (col, out) in o.iter_mut().enumerate() {
                *out = (0..5).map(|row| v[row] * m[row * 5 + col]).sum::<f32>().clamp(0.0, 1.0);
            }
            let b = |x: f32| (x * 255.0 + 0.5) as u32;
            *p = rustclr_canvas::from_argb(b(o[3]) << 24 | b(o[0]) << 16 | b(o[1]) << 8 | b(o[2]));
        }
        true
    })?;
    Ok(None)
}

// Blur(int[] px, int w, int h, float sigmaX, float sigmaY)
fn blur(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?);
    let (sx, sy) = (f32(i, a, 3)?, f32(i, a, 4)?);
    with_pixels(i, a, 0, |px| {
        rustclr_canvas::blur(px, w, h, sx, sy);
        true
    })?;
    Ok(None)
}

// FontData(byte[] data, string family, int style) -> int: registers font bytes
// (SKTypeface.FromFile/FromData, PrivateFontCollection) under a name.
fn font_data(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let d = arg_bytes(i, a, 0)?;
    let family = arg_string_or_empty(i, a, 1)?;
    let style = arg_i32(i, a, 2)?;
    let key = family.trim().to_ascii_lowercase();
    let id = with_fonts(|f| {
        let id = f.store.register(&family, style & 1 != 0, style & 2 != 0, Arc::new(d));
        f.asked.retain(|(k, s, _)| !(*k == key && *s == style));
        f.asked.push((key, style, id));
        id
    });
    Ok(Some(Value::I32(id.map(|v| v as i32).unwrap_or(-1))))
}

// ---- glyph-level natives (HarfBuzzSharp, SKTextBlob, SKTypeface tables) -----------

fn int_array(i: &mut Interpreter, v: &[i32]) -> Value {
    let t = i.loader.primitive_type(Primitive::Int32);
    let h = i.alloc_array(t, v.len());
    i.heap.with_mut::<ClrArray, _>(h, |arr| {
        if let ArrayStorage::I32(s) = &mut arr.storage {
            s.copy_from_slice(v);
        }
    });
    Value::Obj(h)
}

// FontUnits(int font) -> int[13] (see text::font_units), null without a font
fn font_units(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    match with_fonts(|f| text::font_units(&f.store, id)) {
        Some(v) => Ok(Some(int_array(i, &v))),
        None => Ok(Some(Value::Null)),
    }
}

// GlyphIndex(int font, int codepoint) -> int
fn glyph_index(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let cp = arg_i32(i, a, 1)? as u32;
    Ok(Some(Value::I32(with_fonts(|f| text::glyph_index(&f.store, id, cp)) as i32)))
}

// GlyphAdvances(int font, int[] glyphs) -> int[] (font units)
fn glyph_advances(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let glyphs = i32s(i, a, 1)?.unwrap_or_default();
    let v: Vec<i32> = with_fonts(|f| glyphs.iter().map(|g| text::glyph_advance(&f.store, id, *g as u16)).collect());
    Ok(Some(int_array(i, &v)))
}

// GlyphBounds(int font, int glyph) -> int[4] or null
fn glyph_bounds(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let g = arg_i32(i, a, 1)? as u16;
    match with_fonts(|f| text::glyph_bounds(&f.store, id, g)) {
        Some(b) => Ok(Some(int_array(i, &b))),
        None => Ok(Some(Value::Null)),
    }
}

// Kerning(int font, int left, int right) -> int
fn kerning(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let (l, r) = (arg_i32(i, a, 1)? as u16, arg_i32(i, a, 2)? as u16);
    Ok(Some(Value::I32(with_fonts(|f| text::kerning(&f.store, id, l, r)))))
}

// FontTable(int font, int tag) -> byte[] or null
fn font_table(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let tag = arg_i32(i, a, 1)? as u32;
    match with_fonts(|f| text::table(&f.store, id, tag)) {
        Some(b) => Ok(Some(bytes_value(i, &b))),
        None => Ok(Some(Value::Null)),
    }
}

// FontTableTags(int font) -> int[]
fn font_table_tags(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let tags: Vec<i32> = with_fonts(|f| text::table_tags(&f.store, id)).into_iter().map(|t| t as i32).collect();
    Ok(Some(int_array(i, &tags)))
}

// FontBytes(int font) -> byte[] or null
fn font_bytes(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    match with_fonts(|f| text::font_bytes(&f.store, id)) {
        Some(b) => Ok(Some(bytes_value(i, &b))),
        None => Ok(Some(Value::Null)),
    }
}

// GlyphsPath(int font, int[] glyphs, float[] positions, float size) -> float[]
fn glyphs_path(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = font_index(arg_i32(i, a, 0)?);
    let glyphs: Vec<u16> = i32s(i, a, 1)?.unwrap_or_default().into_iter().map(|g| g as u16).collect();
    let pos = f32s(i, a, 2)?;
    let size = f32(i, a, 3)?;
    let path = with_fonts(|f| text::glyphs_path(&mut f.store, id, &glyphs, &pos, size).0);
    let cmds = path.map(|p| rustclr_canvas::geom::to_commands(&p)).unwrap_or_default();
    Ok(Some(float_array(i, &cmds)))
}

/// The byte buffer and offset an `IntPtr` argument points at (a pointer this
/// runtime made: `Marshal.AllocHGlobal` and friends).
fn pointer_arg(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<(Handle, usize)>> {
    match arg(i, a, at)? {
        Value::Ptr(p) if !p.is_null() && p.offset >= 0 => Ok(Some((p.buffer, p.offset as usize))),
        _ => Ok(None),
    }
}

// PixelsToPtr(int[] px, int w, int h, IntPtr dst, int rowBytes, int bgra) -> bool:
// premultiplied RGBA words -> 32-bit rows at the pointer (R and B swapped for BGRA).
fn pixels_to_ptr(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
    let Some((buf, off)) = pointer_arg(i, a, 3)? else { return ok(false) };
    let row = arg_i32(i, a, 4)?.max(0) as usize;
    let bgra = arg_i32(i, a, 5)? != 0;
    let src = i32s(i, a, 0)?.unwrap_or_default();
    let done = i.heap.with_mut::<ClrArray, _>(buf, |arr| {
        let ArrayStorage::U8(dst) = &mut arr.storage else { return false };
        for y in 0..h {
            let base = off + y * row;
            if base + w * 4 > dst.len() {
                return false;
            }
            for x in 0..w {
                let p = src.get(y * w + x).copied().unwrap_or(0) as u32;
                let (r, g, b, al) = (p & 0xFF, (p >> 8) & 0xFF, (p >> 16) & 0xFF, p >> 24);
                let o = base + x * 4;
                if bgra {
                    dst[o] = b as u8; dst[o + 1] = g as u8; dst[o + 2] = r as u8;
                } else {
                    dst[o] = r as u8; dst[o + 1] = g as u8; dst[o + 2] = b as u8;
                }
                dst[o + 3] = al as u8;
            }
        }
        true
    });
    ok(done.unwrap_or(false))
}

// PtrToPixels(IntPtr src, int rowBytes, int[] px, int w, int h, int bgra) -> bool
fn ptr_to_pixels(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let Some((buf, off)) = pointer_arg(i, a, 0)? else { return ok(false) };
    let row = arg_i32(i, a, 1)?.max(0) as usize;
    let (w, h) = (arg_i32(i, a, 3)?.max(0) as usize, arg_i32(i, a, 4)?.max(0) as usize);
    let bgra = arg_i32(i, a, 5)? != 0;
    let bytes = i.heap.with::<ClrArray, _>(buf, |arr| match &arr.storage {
        ArrayStorage::U8(v) => Some(v.clone()),
        _ => None,
    }).flatten();
    let Some(bytes) = bytes else { return ok(false) };
    let r = with_pixels(i, a, 2, |px| {
        for y in 0..h {
            for x in 0..w {
                let o = off + y * row + x * 4;
                if o + 4 > bytes.len() || y * w + x >= px.len() {
                    return false;
                }
                let (c0, c1, c2, al) = (bytes[o] as u32, bytes[o + 1] as u32, bytes[o + 2] as u32, bytes[o + 3] as u32);
                let (r, g, b) = if bgra { (c2, c1, c0) } else { (c0, c1, c2) };
                px[y * w + x] = (al << 24 | b << 16 | g << 8 | r) as i32;
            }
        }
        true
    })?;
    ok(r)
}

// BytesToPtr(byte[] src, int offset, int count, IntPtr dst) -> bool
fn bytes_to_ptr(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let src = arg_bytes(i, a, 0)?;
    let (start, count) = (arg_i32(i, a, 1)?.max(0) as usize, arg_i32(i, a, 2)?.max(0) as usize);
    let Some((buf, off)) = pointer_arg(i, a, 3)? else { return ok(false) };
    let done = i.heap.with_mut::<ClrArray, _>(buf, |arr| {
        let ArrayStorage::U8(dst) = &mut arr.storage else { return false };
        if start + count > src.len() || off + count > dst.len() {
            return false;
        }
        dst[off..off + count].copy_from_slice(&src[start..start + count]);
        true
    });
    ok(done.unwrap_or(false))
}

const NATIVES: &[(&str, rustclr_core::interp::NativeFn)] = &[
    ("FontUnits(int)", font_units),
    ("GlyphIndex(int,int)", glyph_index),
    ("GlyphAdvances(int,int[])", glyph_advances),
    ("GlyphBounds(int,int)", glyph_bounds),
    ("Kerning(int,int,int)", kerning),
    ("FontTable(int,int)", font_table),
    ("FontTableTags(int)", font_table_tags),
    ("FontBytes(int)", font_bytes),
    ("GlyphsPath(int,int[],float[],float)", glyphs_path),
    ("PixelsToPtr/6", pixels_to_ptr),
    ("PtrToPixels/6", ptr_to_pixels),
    ("BytesToPtr/4", bytes_to_ptr),
    ("Blur(int[],int,int,float,float)", blur),
    ("FontData(byte[],string,int)", font_data),
    ("Fill(int[],int,int,float[],bool,float[],float[],int[],int[],byte[])", fill),
    ("Stroke(int[],int,int,float[],float[],float[],int[],int[],float[],byte[])", stroke),
    ("Clear(int[],int,int,int)", clear),
    ("ClearMasked(int[],int,int,int,byte[])", clear_masked),
    ("DrawImage(int[],int,int,int[],int,int,float[],float[],float,int,int,byte[])", draw_image),
    ("Mask(int,int,byte[],float[],bool,float[],bool,int)", mask),
    ("CopyRect(int[],int,int,int[],int,int,int,int,int,int,int,int)", copy_rect),
    ("Font(string,int)", font),
    ("FontFamily(int)", font_family),
    ("FontMetrics(int)", font_metrics),
    ("MeasureText(int,string,float,float)", measure_text),
    ("CharacterRanges(int,string,float,float[],int[])", character_ranges),
    ("DrawText(int[],int,int,int,string,float,float[],float[],float[],int[],int[],float[],byte[])", draw_text),
    ("TextPath(int,string,float,float[])", text_path),
    ("Advances(int,string,float)", advances),
    ("PathBounds(float[])", path_bounds),
    ("PathContains(float[],float,float,bool)", path_contains),
    ("PathTransform(float[],float[])", path_transform),
    ("PathWiden(float[],float[],float[])", path_widen),
    ("PathFlatten(float[],float)", path_flatten),
    ("ImageInfo(byte[])", image_info),
    ("ImageDecode(byte[],int,int[])", image_decode),
    ("ImageFrameDelay(byte[],int)", image_delay),
    ("ImageFormat(byte[])", image_format),
    ("ImageEncode(int[],int,int,int,int)", image_encode),
    ("ToArgb(int[],int[],int)", to_argb),
    ("FromArgb(int[],int[],int)", from_argb),
    ("Recolor(int[],int,int,int,int)", recolor),
    ("ColorMatrix(int[],int,float[])", color_matrix),
];

pub fn register(interp: &mut Interpreter) {
    for prefix in ["System.Drawing.CanvasPal::", "SkiaSharp.CanvasPal::"] {
        for (sig, f) in NATIVES {
            interp.register_native(format!("{prefix}{sig}"), *f);
        }
    }
}

#[allow(dead_code)]
fn _unused(_: Handle) {}
