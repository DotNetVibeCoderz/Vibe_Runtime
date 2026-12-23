//! What a vector PDF needs from the engine: paths as PDF operators, pictures
//! as the byte planes of an image XObject, the glyphs of a laid-out text with
//! their places, and a TrueType font cut down to the glyphs a document uses.
//! The document itself (objects, resources, pages) is put together by the
//! managed side (`RustBCL.Skia/Pdf.cs`).

use alloc::collections::{BTreeMap, BTreeSet};
use alloc::string::String;
use alloc::vec::Vec;
use tiny_skia::PathSegment;

use crate::text::{self, FontStore, Placement};
use crate::{geom, transform};

/// Appends `v` with at most `decimals` decimals, without trailing zeros (PDF
/// has no exponent form).
pub fn number(out: &mut String, v: f32, decimals: u32) {
    let unit = 10i64.pow(decimals.min(9));
    let v = if v.is_finite() { v as f64 } else { 0.0 };
    let n = libm::round(v * unit as f64) as i64;
    if n < 0 {
        out.push('-');
    }
    let n = n.unsigned_abs();
    let _ = core::fmt::Write::write_fmt(out, format_args!("{}", n / unit as u64));
    let mut rest = n % unit as u64;
    if rest != 0 {
        out.push('.');
        let mut place = unit as u64 / 10;
        while rest != 0 {
            out.push((b'0' + (rest / place) as u8) as char);
            rest %= place;
            place /= 10;
        }
    }
}

fn point(out: &mut String, x: f32, y: f32, decimals: u32) {
    number(out, x, decimals);
    out.push(' ');
    number(out, y, decimals);
    out.push(' ');
}

/// A command stream through `xf`, as `m l c h` operators. Quadratic curves
/// become the cubic ones they are.
pub fn path_ops(cmds: &[f32], xf: &[f32], decimals: u32) -> String {
    let mut out = String::new();
    let Some(path) = geom::build(cmds).and_then(|p| p.transform(transform(xf))) else { return out };
    let mut at = (0.0f32, 0.0f32);
    for s in path.segments() {
        match s {
            PathSegment::MoveTo(p) => {
                point(&mut out, p.x, p.y, decimals);
                out.push_str("m\n");
                at = (p.x, p.y);
            }
            PathSegment::LineTo(p) => {
                point(&mut out, p.x, p.y, decimals);
                out.push_str("l\n");
                at = (p.x, p.y);
            }
            PathSegment::QuadTo(c, p) => {
                let third = |a: f32, c: f32| a + (c - a) * 2.0 / 3.0;
                point(&mut out, third(at.0, c.x), third(at.1, c.y), decimals);
                point(&mut out, third(p.x, c.x), third(p.y, c.y), decimals);
                point(&mut out, p.x, p.y, decimals);
                out.push_str("c\n");
                at = (p.x, p.y);
            }
            PathSegment::CubicTo(a, b, p) => {
                point(&mut out, a.x, a.y, decimals);
                point(&mut out, b.x, b.y, decimals);
                point(&mut out, p.x, p.y, decimals);
                out.push_str("c\n");
                at = (p.x, p.y);
            }
            PathSegment::Close => out.push_str("h\n"),
        }
    }
    out
}

/// The colours of premultiplied pixels as RGB bytes, the alpha taken out.
pub fn rgb_plane(px: &[i32]) -> Vec<u8> {
    let mut out = Vec::with_capacity(px.len() * 3);
    for p in px {
        let c = crate::to_argb(*p);
        out.extend_from_slice(&[(c >> 16) as u8, (c >> 8) as u8, c as u8]);
    }
    out
}

/// Their alpha, or `None` when every pixel is opaque.
pub fn alpha_plane(px: &[i32]) -> Option<Vec<u8>> {
    if px.iter().all(|p| (*p as u32) >> 24 == 255) {
        return None;
    }
    Some(px.iter().map(|p| ((*p as u32) >> 24) as u8).collect())
}

/// Tells pictures apart, so that one drawn on every page is stored once.
pub fn picture_key(px: &[i32]) -> u64 {
    let mut h = 0xCBF2_9CE4_8422_2325u64 ^ px.len() as u64;
    for p in px {
        h = (h ^ *p as u32 as u64).wrapping_mul(0x9E37_79B9_7F4A_7C15);
        h ^= h >> 32;
    }
    h
}

/// The glyphs of `text` laid out as `DrawText` lays it out: units per em, 1
/// if the italics are faked, then glyph, x, y (pixels, y down) and the UTF-16
/// index of its character for each glyph.
pub fn placed_glyphs(store: &FontStore, id: usize, text: &str, size: f32, at: &Placement) -> Vec<f32> {
    let lay = text::layout(store, id, text, size, 0.0);
    let upem = text::font_units(store, id).map_or(1000, |u| u[0]);
    let mut out = alloc::vec![upem as f32, store.entry(id).is_some_and(|e| e.fake_italic) as i32 as f32];
    let top = text::block_top(&lay, at);
    // byte offsets to UTF-16 indices
    let mut index = BTreeMap::new();
    let mut n = 0;
    for (b, c) in text.char_indices() {
        index.insert(b as u32, n);
        n += c.len_utf16() as u32;
    }
    for (k, line) in lay.lines.iter().enumerate() {
        let lx = text::line_x(line, at);
        let baseline = top + k as f32 * lay.line_height() + lay.metrics.ascent * lay.size;
        for g in &line.glyphs {
            let c = index.range(..=g.cluster).next_back().map_or(0, |e| *e.1);
            out.extend_from_slice(&[g.glyph as f32, lx + g.x, baseline - g.y, c as f32]);
        }
    }
    out
}

/// How a PDF can hold the font: 1 = TrueType outlines, 2 = CFF, its glyphs
/// numbered as they are, 0 = not (outlines are drawn instead).
pub fn font_kind(store: &FontStore, id: usize) -> i32 {
    let Some(face) = store.data(id).and_then(|d| ttf_parser::Face::parse(d, 0).ok()) else { return 0 };
    let tables = face.tables();
    match (tables.glyf, &tables.cff) {
        (Some(_), _) => 1,
        (None, Some(cff)) if cff.glyph_cid(ttf_parser::GlyphId(1)).is_none() => 2,
        _ => 0,
    }
}

/// A character each glyph stands for, 0 where the font's `cmap` has none.
pub fn characters_of(store: &FontStore, id: usize, glyphs: &[u16]) -> Vec<u32> {
    let mut found: BTreeMap<u16, u32> = BTreeMap::new();
    if let Some(face) = store.data(id).and_then(|d| ttf_parser::Face::parse(d, 0).ok()) {
        for sub in face.tables().cmap.iter().flat_map(|c| c.subtables).filter(|s| s.is_unicode()) {
            sub.codepoints(|c| {
                if let Some(g) = sub.glyph_index(c) {
                    if glyphs.contains(&g.0) {
                        let seen = found.entry(g.0).or_insert(c);
                        *seen = c.min(*seen);
                    }
                }
            });
        }
    }
    glyphs.iter().map(|g| found.get(g).copied().unwrap_or(0)).collect()
}

fn be16(b: &[u8], at: usize) -> Option<usize> {
    Some(u16::from_be_bytes(b.get(at..at + 2)?.try_into().ok()?) as usize)
}
fn be32(b: &[u8], at: usize) -> Option<usize> {
    Some(u32::from_be_bytes(b.get(at..at + 4)?.try_into().ok()?) as usize)
}

/// A TrueType font with the outlines of `glyphs` (and of the parts they are
/// made of) only. The glyph numbers stay, so a PDF can write them as they
/// are. `None` for a font whose outlines are not in a `glyf` table.
pub fn subset(store: &FontStore, id: usize, glyphs: &[u16]) -> Option<Vec<u8>> {
    let face = ttf_parser::RawFace::parse(store.data(id)?, 0).ok()?;
    let table = |tag: &[u8; 4]| face.table(ttf_parser::Tag::from_bytes(tag));
    let (glyf, loca, head, maxp) = (table(b"glyf")?, table(b"loca")?, table(b"head")?, table(b"maxp")?);
    let count = be16(maxp, 4)?;
    let long = be16(head, 50)? != 0;
    let outline = |g: usize| -> Option<&[u8]> {
        let (a, b) = if long { (be32(loca, g * 4)?, be32(loca, g * 4 + 4)?) } else { (be16(loca, g * 2)? * 2, be16(loca, g * 2 + 2)? * 2) };
        glyf.get(a..b)
    };
    let mut keep = BTreeSet::new();
    let mut pending: Vec<usize> = glyphs.iter().map(|g| *g as usize).chain([0]).filter(|g| *g < count).collect();
    while let Some(g) = pending.pop() {
        if !keep.insert(g) {
            continue;
        }
        let Some(o) = outline(g) else { continue };
        if be16(o, 0).is_none_or(|n| n < 0x8000) {
            continue;
        }
        // a composite glyph: flags, glyph, offsets and a scale per part
        let mut at = 10;
        while let (Some(flags), Some(part)) = (be16(o, at), be16(o, at + 2)) {
            if part < count {
                pending.push(part);
            }
            at += 4 + if flags & 1 != 0 { 4 } else { 2 };
            at += if flags & 8 != 0 { 2 } else if flags & 0x40 != 0 { 4 } else if flags & 0x80 != 0 { 8 } else { 0 };
            if flags & 0x20 == 0 {
                break;
            }
        }
    }
    let (mut new_glyf, mut new_loca) = (Vec::new(), Vec::with_capacity(count * 4 + 4));
    for g in 0..count {
        new_loca.extend_from_slice(&(new_glyf.len() as u32).to_be_bytes());
        if keep.contains(&g) {
            new_glyf.extend_from_slice(outline(g).unwrap_or(&[]));
            new_glyf.resize(new_glyf.len().next_multiple_of(4), 0);
        }
    }
    new_loca.extend_from_slice(&(new_glyf.len() as u32).to_be_bytes());
    let mut new_head = head.to_vec();
    new_head.get_mut(8..12)?.fill(0);
    new_head.get_mut(50..52)?.copy_from_slice(&[0, 1]);

    // in the order of their tags, as the directory wants them
    let mut tables: Vec<(&[u8; 4], Vec<u8>)> = Vec::new();
    for tag in [b"cvt ", b"fpgm", b"glyf", b"head", b"hhea", b"hmtx", b"loca", b"maxp", b"prep"] {
        let data = match tag {
            b"glyf" => core::mem::take(&mut new_glyf),
            b"head" => core::mem::take(&mut new_head),
            b"loca" => core::mem::take(&mut new_loca),
            _ => match table(tag) {
                Some(t) => t.to_vec(),
                None => continue,
            },
        };
        tables.push((tag, data));
    }
    let sum = |b: &[u8]| -> u32 {
        b.chunks(4).fold(0u32, |s, c| {
            let mut w = [0u8; 4];
            w[..c.len()].copy_from_slice(c);
            s.wrapping_add(u32::from_be_bytes(w))
        })
    };
    let n = tables.len();
    let power = n.ilog2();
    let mut out = Vec::new();
    out.extend_from_slice(&[0, 1, 0, 0]);
    for v in [n, 16 << power, power as usize, n * 16 - (16 << power)] {
        out.extend_from_slice(&(v as u16).to_be_bytes());
    }
    let mut at = 12 + n * 16;
    let mut head_at = 0;
    for (tag, data) in &tables {
        out.extend_from_slice(*tag);
        for v in [sum(data), at as u32, data.len() as u32] {
            out.extend_from_slice(&v.to_be_bytes());
        }
        if *tag == b"head" {
            head_at = at;
        }
        at += data.len().next_multiple_of(4);
    }
    for (_, data) in &tables {
        out.extend_from_slice(data);
        out.resize(out.len().next_multiple_of(4), 0);
    }
    let whole = 0xB1B0_AFBAu32.wrapping_sub(sum(&out));
    out[head_at + 8..head_at + 12].copy_from_slice(&whole.to_be_bytes());
    Some(out)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn numbers_are_short_and_never_exponents() {
        let one = |v, d| {
            let mut s = String::new();
            number(&mut s, v, d);
            s
        };
        assert_eq!(one(0.0, 3), "0");
        assert_eq!(one(-0.0001, 3), "0");
        assert_eq!(one(-0.5, 3), "-0.5");
        assert_eq!(one(12.3456, 3), "12.346");
        assert_eq!(one(1.05, 3), "1.05");
        assert_eq!(one(1e9, 3), "1000000000");
        assert_eq!(one(0.000_012, 6), "0.000012");
        assert_eq!(one(f32::NAN, 3), "0");
    }

    #[test]
    fn a_path_becomes_operators() {
        // a move, a quadratic curve and a close, moved by (10, 0)
        let ops = path_ops(&[0.0, 0.0, 0.0, 2.0, 3.0, 3.0, 6.0, 0.0, 4.0], &[1.0, 0.0, 0.0, 1.0, 10.0, 0.0], 3);
        assert_eq!(ops, "10 0 m\n12 2 14 2 16 0 c\nh\n");
    }

    #[test]
    fn a_subset_draws_the_same_glyphs() {
        let Some(data) = ["C:/Windows/Fonts/arial.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"].iter().find_map(|p| std::fs::read(p).ok()) else { return };
        let whole = data.len();
        let mut store = FontStore::default();
        let id = store.register("t", false, false, alloc::sync::Arc::new(data)).unwrap();
        let of = |s: &FontStore, c| text::glyph_index(s, id, c as u32);
        // A-umlaut is made of A and the dots
        let used = [of(&store, 'a'), of(&store, '\u{C4}')];
        let cut = subset(&store, id, &used).unwrap();
        assert!(cut.len() < whole / 4, "{} of {whole} bytes", cut.len());
        let mut small = FontStore::default();
        small.register("t", false, false, alloc::sync::Arc::new(cut)).unwrap();
        for g in used {
            let pos = [0.0, 0.0];
            let a = text::glyphs_path(&mut store, id, &[g], &pos, 40.0).0.map(|p| geom::to_commands(&p));
            let b = text::glyphs_path(&mut small, id, &[g], &pos, 40.0).0.map(|p| geom::to_commands(&p));
            assert!(a.is_some() && a == b, "glyph {g}");
        }
        let gone = of(&store, 'Q');
        assert!(text::glyphs_path(&mut small, id, &[gone], &[0.0, 0.0], 40.0).0.is_none());
        assert_eq!(characters_of(&store, id, &used), ['a' as u32, 0xC4]);
    }
}
