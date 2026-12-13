//! TrueType/OpenType text: a font store, glyph outlines cached in font units,
//! and a line layout (wrapping at spaces, `\n`, tabs, kerning from the `kern`
//! table, alignment in a box). A paragraph in a right-to-left script (Arabic,
//! Hebrew, Syriac, Thaana, N'Ko) is shaped with rustybuzz -- HarfBuzz's
//! algorithm: joining forms, ligatures, mark positioning from GSUB/GPOS --
//! word by word, and its words are laid out right to left.

use alloc::collections::BTreeMap;
use alloc::string::String;
use alloc::sync::Arc;
use alloc::vec::Vec;
use tiny_skia::{Path, PathBuilder, Transform};

/// Faux italic slant (tan of ~12 degrees), as GDI+ and Skia synthesise it.
const SLANT: f32 = 0.21;

pub struct FontEntry {
    pub family: String,
    pub bold: bool,
    pub italic: bool,
    data: Arc<Vec<u8>>,
    /// The file has no bold / italic face of its own: thicken / slant it.
    pub fake_bold: bool,
    pub fake_italic: bool,
    glyphs: BTreeMap<u16, Option<Path>>,
}

/// Vertical metrics in units of the em (multiply by the size in pixels).
#[derive(Clone, Copy, Debug, Default)]
pub struct Metrics {
    pub ascent: f32,
    pub descent: f32,
    pub line_gap: f32,
    pub cap_height: f32,
    pub x_height: f32,
    pub underline_pos: f32,
    pub underline_thick: f32,
    pub strike_pos: f32,
    pub strike_thick: f32,
}

impl Metrics {
    pub fn line_height(&self) -> f32 {
        self.ascent + self.descent + self.line_gap
    }
}

#[derive(Default)]
pub struct FontStore {
    pub entries: Vec<FontEntry>,
}

impl FontStore {
    /// Registers font file bytes as (family, bold, italic). The flags are what
    /// was *asked for*: when the file's own face differs, the missing style is
    /// synthesised. Returns the font id, or `None` for bytes that are not a font.
    pub fn register(&mut self, family: &str, bold: bool, italic: bool, data: Arc<Vec<u8>>) -> Option<usize> {
        let (fb, fi) = {
            let face = ttf_parser::Face::parse(&data, 0).ok()?;
            (bold && !face.is_bold(), italic && !face.is_italic() && !face.is_oblique())
        };
        self.entries.push(FontEntry { family: family.into(), bold, italic, data, fake_bold: fb, fake_italic: fi, glyphs: BTreeMap::new() });
        Some(self.entries.len() - 1)
    }

    /// A font already registered under this request.
    pub fn find(&self, family: &str, bold: bool, italic: bool) -> Option<usize> {
        self.entries.iter().position(|e| e.bold == bold && e.italic == italic && e.family.eq_ignore_ascii_case(family))
    }

    pub fn entry(&self, id: usize) -> Option<&FontEntry> {
        self.entries.get(id)
    }

    /// The family name the font file itself declares.
    pub fn real_family(&self, id: usize) -> Option<String> {
        let e = self.entries.get(id)?;
        let face = ttf_parser::Face::parse(&e.data, 0).ok()?;
        for name in face.names() {
            if name.name_id == ttf_parser::name_id::TYPOGRAPHIC_FAMILY || name.name_id == ttf_parser::name_id::FAMILY {
                if name.is_unicode() {
                    let units: Vec<u16> = name.name.chunks_exact(2).map(|c| u16::from_be_bytes([c[0], c[1]])).collect();
                    return Some(String::from_utf16_lossy(&units));
                }
            }
        }
        None
    }

    pub fn metrics(&self, id: usize) -> Metrics {
        let Some(e) = self.entries.get(id) else { return fallback_metrics() };
        let Ok(face) = ttf_parser::Face::parse(&e.data, 0) else { return fallback_metrics() };
        let upem = face.units_per_em() as f32;
        // Windows metrics first (what GDI+ uses), then hhea.
        let (asc, desc, gap) = match face.tables().os2 {
            // GDI+ line spacing = Windows ascent + descent + the hhea line gap.
            Some(os2) if os2.windows_ascender() != 0 => (os2.windows_ascender() as f32, os2.windows_descender() as f32, face.line_gap() as f32),
            _ => (face.ascender() as f32, -(face.descender() as f32), face.line_gap() as f32),
        };
        let (ul_pos, ul_th) = face.underline_metrics().map(|m| (-(m.position as f32), m.thickness as f32)).unwrap_or((upem * 0.1, upem * 0.05));
        let (st_pos, st_th) = face.strikeout_metrics().map(|m| (m.position as f32, m.thickness as f32)).unwrap_or((upem * 0.3, upem * 0.05));
        Metrics {
            ascent: asc / upem,
            descent: desc.abs() / upem,
            line_gap: gap.max(0.0) / upem,
            cap_height: face.capital_height().map(|v| v as f32 / upem).unwrap_or(0.7),
            x_height: face.x_height().map(|v| v as f32 / upem).unwrap_or(0.5),
            underline_pos: ul_pos / upem,
            underline_thick: ul_th.max(1.0) / upem,
            strike_pos: st_pos / upem,
            strike_thick: st_th.max(1.0) / upem,
        }
    }
}

fn fallback_metrics() -> Metrics {
    Metrics { ascent: 0.9, descent: 0.25, line_gap: 0.0, cap_height: 0.7, x_height: 0.5, underline_pos: 0.1, underline_thick: 0.06, strike_pos: 0.3, strike_thick: 0.06 }
}

struct Outline(PathBuilder);

impl ttf_parser::OutlineBuilder for Outline {
    fn move_to(&mut self, x: f32, y: f32) {
        self.0.move_to(x, y);
    }
    fn line_to(&mut self, x: f32, y: f32) {
        self.0.line_to(x, y);
    }
    fn quad_to(&mut self, x1: f32, y1: f32, x: f32, y: f32) {
        self.0.quad_to(x1, y1, x, y);
    }
    fn curve_to(&mut self, x1: f32, y1: f32, x2: f32, y2: f32, x: f32, y: f32) {
        self.0.cubic_to(x1, y1, x2, y2, x, y);
    }
    fn close(&mut self) {
        self.0.close();
    }
}

/// One positioned glyph: id and pen x in pixels from the line start.
#[derive(Clone, Copy)]
pub struct Placed {
    pub glyph: u16,
    pub x: f32,
    /// Vertical offset in pixels, up positive (marks from GPOS).
    pub y: f32,
}

pub struct Line {
    pub glyphs: Vec<Placed>,
    pub width: f32,
}

pub struct Layout {
    pub lines: Vec<Line>,
    pub size: f32,
    pub metrics: Metrics,
}

impl Layout {
    pub fn line_height(&self) -> f32 {
        self.metrics.line_height() * self.size
    }
    pub fn width(&self) -> f32 {
        self.lines.iter().fold(0.0, |w, l| w.max(l.width))
    }
    pub fn height(&self) -> f32 {
        self.lines.len() as f32 * self.line_height()
    }
}

/// Lays `text` out at `size` pixels. `max_width` > 0 wraps lines at spaces
/// (a word longer than the line is broken between characters).
pub fn layout(store: &FontStore, id: usize, text: &str, size: f32, max_width: f32) -> Layout {
    let metrics = store.metrics(id);
    let mut lines = Vec::new();
    let entry = store.entry(id);
    let face = entry.and_then(|e| ttf_parser::Face::parse(&e.data, 0).ok());
    let upem = face.as_ref().map(|f| f.units_per_em() as f32).unwrap_or(1000.0);
    let scale = size / upem;
    let embolden = entry.map(|e| e.fake_bold).unwrap_or(false);
    let kern = face.as_ref().and_then(|f| f.tables().kern).and_then(|k| k.subtables.into_iter().find(|s| s.horizontal && !s.variable));
    let advance = |g: u16| -> f32 {
        match &face {
            Some(f) => f.glyph_hor_advance(ttf_parser::GlyphId(g)).unwrap_or(0) as f32 * scale + if embolden { size * 0.02 } else { 0.0 },
            None => size * 0.6,
        }
    };
    let glyph_of = |c: char| -> u16 { face.as_ref().and_then(|f| f.glyph_index(c)).map(|g| g.0).unwrap_or(0) };
    let space = glyph_of(' ');
    let space_w = advance(space);
    for para in text.split('\n') {
        let para = para.strip_suffix('\r').unwrap_or(para);
        if is_rtl(para) {
            if let Some(e) = entry {
                layout_rtl(&e.data, para, scale, size, embolden, max_width, &mut lines);
                continue;
            }
        }
        let mut line: Vec<Placed> = Vec::new();
        let mut x = 0.0f32;
        let mut last_break: Option<(usize, f32)> = None; // glyph index after a space, pen x there
        let mut prev: Option<u16> = None;
        for c in para.chars() {
            if c == '\t' {
                let tab = space_w * 8.0;
                x = if tab > 0.0 { (libm::floorf(x / tab) + 1.0) * tab } else { x };
                last_break = Some((line.len(), x));
                prev = None;
                continue;
            }
            let g = glyph_of(c);
            if let (Some(p), Some(k)) = (prev, &kern) {
                if let Some(v) = k.glyphs_kerning(ttf_parser::GlyphId(p), ttf_parser::GlyphId(g)) {
                    x += v as f32 * scale;
                }
            }
            let w = advance(g);
            if max_width > 0.0 && x + w > max_width && c != ' ' && !line.is_empty() {
                // Wrap: at the last space if there was one, else here.
                let (cut, cut_x) = last_break.unwrap_or((line.len(), x));
                let rest: Vec<Placed> = line.split_off(cut);
                let width = trim_width(&line, cut_x, space, space_w);
                lines.push(Line { glyphs: core::mem::take(&mut line), width });
                let shift = rest.first().map(|p| p.x).unwrap_or(x);
                line = rest.into_iter().map(|p| Placed { glyph: p.glyph, x: p.x - shift, y: p.y }).collect();
                x -= shift;
                last_break = None;
            }
            line.push(Placed { glyph: g, x, y: 0.0 });
            x += w;
            if c == ' ' {
                last_break = Some((line.len(), x));
            }
            prev = Some(g);
        }
        let width = trim_width(&line, x, space, space_w);
        lines.push(Line { glyphs: line, width });
    }
    Layout { lines, size, metrics }
}

/// A paragraph that starts (first strong character) in a right-to-left script.
fn is_rtl(text: &str) -> bool {
    for c in text.chars() {
        let u = c as u32;
        let rtl = (0x0590..=0x08FF).contains(&u) || (0xFB1D..=0xFDFF).contains(&u) || (0xFE70..=0xFEFF).contains(&u);
        if rtl {
            return true;
        }
        if c.is_alphabetic() {
            return false;
        }
    }
    false
}

fn is_digit(c: char) -> bool {
    c.is_ascii_digit() || ('\u{0660}'..='\u{0669}').contains(&c) || ('\u{06F0}'..='\u{06F9}').contains(&c)
}

/// Marks that enclose the digits after them (the end-of-ayah sign, the year
/// and number signs): the font draws those digits inside, in one cluster.
fn encloses(c: char) -> bool {
    ('\u{0600}'..='\u{0605}').contains(&c) || c == '\u{06DD}' || c == '\u{08E2}'
}

/// One word shaped: glyphs at pen positions from 0 (visual order), and its width.
/// Numbers keep left-to-right order inside right-to-left text (the bidi rule
/// for digits), except digits an enclosing mark takes in.
fn shape_word(face: &rustybuzz::Face, word: &str, scale: f32, extra: f32) -> (Vec<Placed>, f32) {
    // runs in logical order: (text, left to right)
    let mut runs: Vec<(String, bool)> = Vec::new();
    let mut prev: Option<char> = None;
    let mut enclosed = false;
    for c in word.chars() {
        let digit = is_digit(c) || (c == '.' || c == ',' || c == '\u{066B}' || c == '\u{066C}') && prev.map(is_digit).unwrap_or(false);
        if prev.map(encloses).unwrap_or(false) {
            enclosed = true;
        } else if !digit {
            enclosed = false;
        }
        let ltr = digit && !enclosed;
        match runs.last_mut() {
            Some((t, l)) if *l == ltr => t.push(c),
            _ => runs.push((String::from(c), ltr)),
        }
        prev = Some(c);
    }
    if runs.len() <= 1 && !runs.first().map(|r| r.1).unwrap_or(false) {
        return shape_run(face, word, scale, extra, None);
    }
    // right to left: the last run is leftmost
    let mut glyphs = Vec::new();
    let mut pen = 0.0f32;
    for (text, ltr) in runs.iter().rev() {
        let (g, w) = shape_run(face, text, scale, extra, if *ltr { Some(rustybuzz::Direction::LeftToRight) } else { None });
        glyphs.extend(g.into_iter().map(|p| Placed { glyph: p.glyph, x: p.x + pen, y: p.y }));
        pen += w;
    }
    (glyphs, pen)
}

fn shape_run(face: &rustybuzz::Face, word: &str, scale: f32, extra: f32, dir: Option<rustybuzz::Direction>) -> (Vec<Placed>, f32) {
    let mut buf = rustybuzz::UnicodeBuffer::new();
    buf.push_str(word);
    buf.guess_segment_properties();
    if let Some(d) = dir {
        buf.set_direction(d);
    }
    let out = rustybuzz::shape(face, &[], buf);
    let mut glyphs = Vec::with_capacity(out.len());
    let mut pen = 0.0f32;
    for (info, pos) in out.glyph_infos().iter().zip(out.glyph_positions()) {
        glyphs.push(Placed { glyph: info.glyph_id as u16, x: pen + pos.x_offset as f32 * scale, y: pos.y_offset as f32 * scale });
        if pos.x_advance != 0 {
            pen += pos.x_advance as f32 * scale + extra;
        }
    }
    (glyphs, pen)
}

/// Lays out a right-to-left paragraph: each word shaped on its own (joining
/// never crosses a space), lines filled in reading order, words placed from
/// the right edge of the line towards the left.
fn layout_rtl(data: &[u8], para: &str, scale: f32, size: f32, embolden: bool, max_width: f32, lines: &mut Vec<Line>) {
    let Some(face) = rustybuzz::Face::from_slice(data, 0) else { return };
    let extra = if embolden { size * 0.02 } else { 0.0 };
    let (_, space_w) = shape_word(&face, " ", scale, extra);
    let words: Vec<(Vec<Placed>, f32)> = para.split(' ').map(|w| if w.is_empty() { (Vec::new(), 0.0) } else { shape_word(&face, w, scale, extra) }).collect();
    let mut start = 0;
    while start < words.len() {
        // As many words as fit (at least one).
        let mut end = start;
        let mut width = 0.0f32;
        while end < words.len() {
            let w = words[end].1 + if end > start { space_w } else { 0.0 };
            if max_width > 0.0 && end > start && width + w > max_width {
                break;
            }
            width += w;
            end += 1;
        }
        // Right to left: the first word ends at the line's right edge.
        let mut right = width;
        let mut glyphs = Vec::new();
        for (k, (g, w)) in words[start..end].iter().enumerate() {
            if k > 0 {
                right -= space_w;
            }
            let left = right - w;
            glyphs.extend(g.iter().map(|p| Placed { glyph: p.glyph, x: left + p.x, y: p.y }));
            right = left;
        }
        lines.push(Line { glyphs, width });
        start = end;
    }
    if words.is_empty() {
        lines.push(Line { glyphs: Vec::new(), width: 0.0 });
    }
}

/// A line's width without its trailing spaces.
fn trim_width(line: &[Placed], end: f32, space: u16, space_w: f32) -> f32 {
    let mut w = end;
    for p in line.iter().rev() {
        if p.glyph == space && space != 0 {
            w = p.x;
        } else {
            break;
        }
    }
    let _ = space_w;
    w.max(0.0)
}

/// A glyph's outline in font units (y up), cached; slanted when the font
/// fakes italic.
fn glyph_outline(store: &mut FontStore, id: usize, glyph: u16) -> Option<Path> {
    let e = store.entries.get_mut(id)?;
    if let Some(p) = e.glyphs.get(&glyph) {
        return p.clone();
    }
    let path = (|| {
        let face = ttf_parser::Face::parse(&e.data, 0).ok()?;
        let mut b = Outline(PathBuilder::new());
        face.outline_glyph(ttf_parser::GlyphId(glyph), &mut b)?;
        let p = b.0.finish()?;
        if e.fake_italic { p.transform(Transform::from_row(1.0, 0.0, SLANT, 1.0, 0.0, 0.0)) } else { Some(p) }
    })();
    e.glyphs.insert(glyph, path.clone());
    path
}

/// Where a laid-out block goes.
#[derive(Clone, Copy, Default)]
pub struct Placement {
    /// Box: x, y, width, height (width/height 0 = unbounded).
    pub x: f32,
    pub y: f32,
    pub w: f32,
    pub h: f32,
    /// 0 near, 1 centre, 2 far.
    pub align: u8,
    pub line_align: u8,
    /// y is the first line's baseline (Skia) rather than the top of the box (GDI+).
    pub baseline: bool,
    pub underline: bool,
    pub strikeout: bool,
    /// Extra left inset (GDI+'s 1/6 em padding).
    pub pad: f32,
}

/// The glyphs of a layout as one path in pixel space, plus whether it should
/// also be stroked to fake bold (and with what width).
pub fn layout_path(store: &mut FontStore, id: usize, lay: &Layout, at: &Placement) -> (Option<Path>, f32) {
    let upem = store
        .entry(id)
        .and_then(|e| ttf_parser::Face::parse(&e.data, 0).ok().map(|f| f.units_per_em() as f32))
        .unwrap_or(1000.0);
    let scale = lay.size / upem;
    let lh = lay.line_height();
    let block_h = lay.height();
    let top = if at.baseline {
        at.y - lay.metrics.ascent * lay.size
    } else if at.h > 0.0 {
        match at.line_align {
            1 => at.y + (at.h - block_h) / 2.0,
            2 => at.y + at.h - block_h,
            _ => at.y,
        }
    } else {
        at.y
    };
    let mut pb = PathBuilder::new();
    let mut any = false;
    for (n, line) in lay.lines.iter().enumerate() {
        let lx = if at.baseline && at.w <= 0.0 {
            // Skia: x is the alignment point.
            match at.align {
                1 => at.x - line.width / 2.0,
                2 => at.x - line.width,
                _ => at.x,
            }
        } else if at.w > 0.0 {
            match at.align {
                1 => at.x + (at.w - line.width) / 2.0,
                2 => at.x + at.w - line.width - at.pad,
                _ => at.x + at.pad,
            }
        } else {
            at.x + at.pad
        };
        let baseline = top + n as f32 * lh + lay.metrics.ascent * lay.size;
        for p in &line.glyphs {
            if let Some(outline) = glyph_outline(store, id, p.glyph) {
                let xf = Transform::from_row(scale, 0.0, 0.0, -scale, lx + p.x, baseline - p.y);
                if let Some(t) = outline.transform(xf) {
                    pb.push_path(&t);
                    any = true;
                }
            }
        }
        if (at.underline || at.strikeout) && line.width > 0.0 {
            let m = lay.metrics;
            if at.underline {
                let y = baseline + m.underline_pos * lay.size;
                let th = (m.underline_thick * lay.size).max(1.0);
                push_rect(&mut pb, lx, y - th / 2.0, line.width, th);
                any = true;
            }
            if at.strikeout {
                let y = baseline - m.strike_pos * lay.size;
                let th = (m.strike_thick * lay.size).max(1.0);
                push_rect(&mut pb, lx, y - th / 2.0, line.width, th);
                any = true;
            }
        }
    }
    let bold = store.entry(id).map(|e| e.fake_bold).unwrap_or(false);
    (if any { pb.finish() } else { None }, if bold { lay.size * 0.04 } else { 0.0 })
}

fn push_rect(pb: &mut PathBuilder, x: f32, y: f32, w: f32, h: f32) {
    pb.move_to(x, y);
    pb.line_to(x + w, y);
    pb.line_to(x + w, y + h);
    pb.line_to(x, y + h);
    pb.close();
}

/// Glyph count and advance widths of `text` (Skia `GetGlyphWidths`-like).
pub fn advances(store: &FontStore, id: usize, text: &str, size: f32) -> Vec<f32> {
    let lay = layout(store, id, text, size, 0.0);
    let mut out = Vec::new();
    for line in &lay.lines {
        for (k, p) in line.glyphs.iter().enumerate() {
            let next = line.glyphs.get(k + 1).map(|q| q.x).unwrap_or(line.width.max(p.x));
            out.push(next - p.x);
        }
    }
    out
}

// ---- glyph-level access (HarfBuzzSharp / SKTextBlob over glyph ids) ----------------

fn with_face<R>(store: &FontStore, id: usize, f: impl FnOnce(&ttf_parser::Face) -> R) -> Option<R> {
    let e = store.entries.get(id)?;
    let face = ttf_parser::Face::parse(&e.data, 0).ok()?;
    Some(f(&face))
}

/// Font-wide numbers in font units: upem, hhea ascender, descender, line gap,
/// glyph count, underline position, thickness, strikeout position, thickness,
/// cap height, x height, OS/2 weight class, fixed pitch (0/1).
pub fn font_units(store: &FontStore, id: usize) -> Option<[i32; 13]> {
    with_face(store, id, |f| {
        let ul = f.underline_metrics();
        let st = f.strikeout_metrics();
        [
            f.units_per_em() as i32,
            f.ascender() as i32,
            f.descender() as i32,
            f.line_gap() as i32,
            f.number_of_glyphs() as i32,
            ul.map(|m| m.position as i32).unwrap_or(0),
            ul.map(|m| m.thickness as i32).unwrap_or(0),
            st.map(|m| m.position as i32).unwrap_or(0),
            st.map(|m| m.thickness as i32).unwrap_or(0),
            f.capital_height().map(|v| v as i32).unwrap_or(0),
            f.x_height().map(|v| v as i32).unwrap_or(0),
            f.weight().to_number() as i32,
            f.is_monospaced() as i32,
        ]
    })
}

/// The glyph for a Unicode scalar value; 0 when the font has none.
pub fn glyph_index(store: &FontStore, id: usize, codepoint: u32) -> u16 {
    with_face(store, id, |f| char::from_u32(codepoint).and_then(|c| f.glyph_index(c)).map(|g| g.0).unwrap_or(0)).unwrap_or(0)
}

/// Horizontal advance of a glyph in font units.
pub fn glyph_advance(store: &FontStore, id: usize, glyph: u16) -> i32 {
    with_face(store, id, |f| f.glyph_hor_advance(ttf_parser::GlyphId(glyph)).unwrap_or(0) as i32).unwrap_or(0)
}

/// Bounding box of a glyph in font units (x min, y min, x max, y max).
pub fn glyph_bounds(store: &FontStore, id: usize, glyph: u16) -> Option<[i32; 4]> {
    with_face(store, id, |f| {
        f.glyph_bounding_box(ttf_parser::GlyphId(glyph))
            .map(|r| [r.x_min as i32, r.y_min as i32, r.x_max as i32, r.y_max as i32])
    })
    .flatten()
}

/// Pair kerning from the `kern` table, in font units.
pub fn kerning(store: &FontStore, id: usize, left: u16, right: u16) -> i32 {
    with_face(store, id, |f| {
        f.tables()
            .kern
            .and_then(|k| k.subtables.into_iter().find(|s| s.horizontal && !s.variable))
            .and_then(|s| s.glyphs_kerning(ttf_parser::GlyphId(left), ttf_parser::GlyphId(right)))
            .unwrap_or(0) as i32
    })
    .unwrap_or(0)
}

/// The raw bytes of an OpenType table (tag as a big-endian u32), if present.
pub fn table(store: &FontStore, id: usize, tag: u32) -> Option<Vec<u8>> {
    let e = store.entries.get(id)?;
    let face = ttf_parser::RawFace::parse(&e.data, 0).ok()?;
    face.table(ttf_parser::Tag(tag)).map(|t| t.to_vec())
}

/// Tags of the tables the font has.
pub fn table_tags(store: &FontStore, id: usize) -> Vec<u32> {
    let Some(e) = store.entries.get(id) else { return Vec::new() };
    let Ok(face) = ttf_parser::RawFace::parse(&e.data, 0) else { return Vec::new() };
    face.table_records.into_iter().map(|r| r.tag.0).collect()
}

/// The whole font file.
pub fn font_bytes(store: &FontStore, id: usize) -> Option<Vec<u8>> {
    store.entries.get(id).map(|e| e.data.to_vec())
}

/// Glyphs at explicit pen positions (pixels, y = baseline) as one path, plus
/// the stroke width that fakes bold (0 = none).
pub fn glyphs_path(store: &mut FontStore, id: usize, glyphs: &[u16], positions: &[f32], size: f32) -> (Option<Path>, f32) {
    let upem = store
        .entry(id)
        .and_then(|e| ttf_parser::Face::parse(&e.data, 0).ok().map(|f| f.units_per_em() as f32))
        .unwrap_or(1000.0);
    let scale = size / upem;
    let mut pb = PathBuilder::new();
    let mut any = false;
    for (n, g) in glyphs.iter().enumerate() {
        let (x, y) = (positions.get(n * 2).copied().unwrap_or(0.0), positions.get(n * 2 + 1).copied().unwrap_or(0.0));
        if let Some(outline) = glyph_outline(store, id, *g) {
            if let Some(t) = outline.transform(Transform::from_row(scale, 0.0, 0.0, -scale, x, y)) {
                pb.push_path(&t);
                any = true;
            }
        }
    }
    let bold = store.entry(id).map(|e| e.fake_bold).unwrap_or(false);
    (if any { pb.finish() } else { None }, if bold { size * 0.04 } else { 0.0 })
}
