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
    /// Byte offset in the laid-out text of the character (cluster) this
    /// glyph draws: what `range_boxes` matches character ranges against.
    pub cluster: u32,
    /// Advance in pixels (0 for a mark that sits on the glyph before it).
    pub adv: f32,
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
    let mut para_at = 0u32;
    for raw in text.split('\n') {
        let base = para_at;
        para_at += raw.len() as u32 + 1;
        let para = raw.strip_suffix('\r').unwrap_or(raw);
        if is_rtl(para) || (has_rtl(para) && !para.contains('\t')) {
            if let Some(e) = entry {
                layout_words(&e.data, para, base, scale, size, embolden, max_width, !is_rtl(para), &mut lines);
                continue;
            }
        }
        let mut line: Vec<Placed> = Vec::new();
        let mut x = 0.0f32;
        let mut last_break: Option<(usize, f32)> = None; // glyph index after a space, pen x there
        let mut prev: Option<u16> = None;
        for (at, c) in para.char_indices() {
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
                line = rest.into_iter().map(|p| Placed { x: p.x - shift, ..p }).collect();
                x -= shift;
                last_break = None;
            }
            line.push(Placed { glyph: g, x, y: 0.0, cluster: base + at as u32, adv: w });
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
    let mut runs: Vec<(String, bool, u32)> = Vec::new();
    let mut prev: Option<char> = None;
    let mut enclosed = false;
    for (at, c) in word.char_indices() {
        let digit = is_digit(c) || (c == '.' || c == ',' || c == '\u{066B}' || c == '\u{066C}') && prev.map(is_digit).unwrap_or(false);
        if prev.map(encloses).unwrap_or(false) {
            enclosed = true;
        } else if !digit {
            enclosed = false;
        }
        let ltr = digit && !enclosed;
        match runs.last_mut() {
            Some((t, l, _)) if *l == ltr => t.push(c),
            _ => runs.push((String::from(c), ltr, at as u32)),
        }
        prev = Some(c);
    }
    if runs.len() <= 1 && !runs.first().map(|r| r.1).unwrap_or(false) {
        return shape_run(face, word, scale, extra, None);
    }
    // right to left: the last run is leftmost
    let mut glyphs = Vec::new();
    let mut pen = 0.0f32;
    for (text, ltr, start) in runs.iter().rev() {
        let (g, w) = shape_run(face, text, scale, extra, if *ltr { Some(rustybuzz::Direction::LeftToRight) } else { None });
        glyphs.extend(g.into_iter().map(|p| Placed { x: p.x + pen, cluster: p.cluster + start, ..p }));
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
        let adv = if pos.x_advance != 0 { pos.x_advance as f32 * scale + extra } else { 0.0 };
        glyphs.push(Placed {
            glyph: info.glyph_id as u16,
            x: pen + pos.x_offset as f32 * scale,
            y: pos.y_offset as f32 * scale,
            cluster: info.cluster,
            adv,
        });
        pen += adv;
    }
    (glyphs, pen)
}

/// The strong direction of a word: `Some(true)` left to right (its first
/// letter is Latin, Greek, Cyrillic, ...), `Some(false)` right to left, `None`
/// for a word with no letters (digits, punctuation).
fn word_dir(word: &str) -> Option<bool> {
    for c in word.chars() {
        let u = c as u32;
        if (0x0590..=0x08FF).contains(&u) || (0xFB1D..=0xFDFF).contains(&u) || (0xFE70..=0xFEFF).contains(&u) {
            return Some(false);
        }
        if c.is_alphabetic() {
            return Some(true);
        }
    }
    None
}

/// Each word's resolved direction (a cut-down UAX #9 at word level): letters
/// decide; a word without letters (a number, punctuation) between two words
/// of the direction opposite to the paragraph's joins them, anything else
/// follows the paragraph.
fn resolve_dirs(dirs: &[Option<bool>], para_ltr: bool) -> Vec<bool> {
    let mut out = Vec::with_capacity(dirs.len());
    for (i, d) in dirs.iter().enumerate() {
        out.push(match d {
            Some(l) => *l,
            None => {
                let before = dirs[..i].iter().rev().find_map(|x| *x);
                let after = dirs[i + 1..].iter().find_map(|x| *x);
                let other = Some(!para_ltr);
                if before == other && after == other { !para_ltr } else { para_ltr }
            }
        });
    }
    out
}

/// True when a paragraph has any right-to-left letter (then even a
/// left-to-right paragraph needs shaping: an Arabic word in Indonesian text).
fn has_rtl(text: &str) -> bool {
    text.chars().any(|c| {
        let u = c as u32;
        (0x0590..=0x08FF).contains(&u) || (0xFB1D..=0xFDFF).contains(&u) || (0xFE70..=0xFEFF).contains(&u)
    })
}

/// Lays out a paragraph word by word: each word shaped on its own (joining
/// never crosses a space), lines filled in reading order. Words run from the
/// paragraph's starting edge (right for a right-to-left paragraph); a run of
/// words in the other direction -- a Latin name inside Arabic, an Arabic term
/// inside Indonesian -- keeps its own order: the run takes its place in the
/// sequence as one block, read in its own direction.
fn layout_words(data: &[u8], para: &str, base: u32, scale: f32, size: f32, embolden: bool, max_width: f32, para_ltr: bool, lines: &mut Vec<Line>) {
    let Some(face) = rustybuzz::Face::from_slice(data, 0) else { return };
    let extra = if embolden { size * 0.02 } else { 0.0 };
    let (_, space_w) = shape_word(&face, " ", scale, extra);
    let texts: Vec<&str> = para.split(' ').collect();
    let mut word_at = Vec::with_capacity(texts.len());
    let mut at = base;
    for w in &texts {
        word_at.push(at);
        at += w.len() as u32 + 1;
    }
    let words: Vec<(Vec<Placed>, f32)> = texts
        .iter()
        .zip(&word_at)
        .map(|(w, &o)| {
            if w.is_empty() {
                (Vec::new(), 0.0)
            } else {
                let (g, width) = shape_word(&face, w, scale, extra);
                (g.into_iter().map(|p| Placed { cluster: p.cluster + o, ..p }).collect(), width)
            }
        })
        .collect();
    let ltr = resolve_dirs(&texts.iter().map(|w| word_dir(w)).collect::<Vec<_>>(), para_ltr);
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
        // Blocks of words with one direction, in logical order; the first
        // block sits at the paragraph's starting edge.
        let mut glyphs = Vec::new();
        let mut edge = if para_ltr { 0.0 } else { width };
        let mut k = start;
        while k < end {
            let dir = ltr[k];
            let mut j = k;
            let mut block = 0.0f32;
            while j < end && ltr[j] == dir {
                block += words[j].1 + if j > k { space_w } else { 0.0 };
                j += 1;
            }
            let gap = if k > start { space_w } else { 0.0 };
            let left = if para_ltr { edge + gap } else { edge - gap - block };
            // inside the block: left to right for a left-to-right block, else
            // the first word at the block's right end
            let mut x = if dir { left } else { left + block };
            for (n, (g, w)) in words[k..j].iter().enumerate() {
                if n > 0 {
                    x += if dir { space_w } else { -space_w };
                }
                let at = if dir { x } else { x - w };
                glyphs.extend(g.iter().map(|p| Placed { x: at + p.x, ..*p }));
                x += if dir { *w } else { -*w };
            }
            edge = if para_ltr { left + block } else { left };
            k = j;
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
    let top = block_top(lay, at);
    let mut pb = PathBuilder::new();
    let mut any = false;
    for (n, line) in lay.lines.iter().enumerate() {
        let lx = line_x(line, at);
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

/// Top of the laid-out block in pixels (the box's vertical alignment).
fn block_top(lay: &Layout, at: &Placement) -> f32 {
    let block_h = lay.height();
    if at.baseline {
        at.y - lay.metrics.ascent * lay.size
    } else if at.h > 0.0 {
        match at.line_align {
            1 => at.y + (at.h - block_h) / 2.0,
            2 => at.y + at.h - block_h,
            _ => at.y,
        }
    } else {
        at.y
    }
}

/// Left edge of a line in pixels (the box's horizontal alignment).
fn line_x(line: &Line, at: &Placement) -> f32 {
    if at.baseline && at.w <= 0.0 {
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
    }
}

/// The cells of character ranges in a placed layout, as GDI+'s
/// `MeasureCharacterRanges` reports them: for each `(start, end)` byte range
/// of the text, rectangles `[x, y, w, h]` -- one per line the range touches,
/// covering the advances of the glyphs drawn for it (a mark adds nothing; a
/// right-to-left word's letters come out where they are drawn, so a range of
/// two letters can be two rectangles when another run lies between them).
pub fn range_boxes(lay: &Layout, at: &Placement, ranges: &[(u32, u32)]) -> Vec<Vec<[f32; 4]>> {
    let lh = lay.line_height();
    let top = block_top(lay, at);
    let mut out = Vec::with_capacity(ranges.len());
    for &(a, b) in ranges {
        let mut rects: Vec<[f32; 4]> = Vec::new();
        for (n, line) in lay.lines.iter().enumerate() {
            let lx = line_x(line, at);
            let y = top + n as f32 * lh;
            let mut spans: Vec<(f32, f32)> = line
                .glyphs
                .iter()
                .filter(|p| p.adv > 0.0 && p.cluster >= a && p.cluster < b)
                .map(|p| (lx + p.x, lx + p.x + p.adv))
                .collect();
            spans.sort_by(|p, q| p.0.partial_cmp(&q.0).unwrap_or(core::cmp::Ordering::Equal));
            let mut merged: Vec<(f32, f32)> = Vec::new();
            for (l, r) in spans {
                match merged.last_mut() {
                    Some(m) if l <= m.1 + 0.01 => m.1 = m.1.max(r),
                    _ => merged.push((l, r)),
                }
            }
            rects.extend(merged.into_iter().map(|(l, r)| [l, y, r - l, lh]));
        }
        out.push(rects);
    }
    out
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

#[cfg(test)]
mod bidi_tests {
    use super::*;

    #[test]
    fn words_resolve_by_their_letters_and_neighbours() {
        let d = |s: &str| word_dir(s);
        assert_eq!(d("\u{0627}\u{0644}\u{0644}\u{0647}"), Some(false));
        assert_eq!(d("Hello"), Some(true));
        assert_eq!(d("(2024)"), None);
        // a number between two Latin words joins them; next to Arabic it
        // follows the paragraph
        assert_eq!(resolve_dirs(&[Some(true), None, Some(true)], false), vec![true, true, true]);
        assert_eq!(resolve_dirs(&[Some(false), None, Some(true)], false), vec![false, false, true]);
        assert_eq!(resolve_dirs(&[None, Some(true)], false), vec![false, true]);
        // the mirror case in a left-to-right paragraph
        assert_eq!(resolve_dirs(&[Some(false), None, Some(false)], true), vec![false, false, false]);
        assert_eq!(resolve_dirs(&[Some(true), None, Some(false)], true), vec![true, true, false]);
    }

    /// A font with Latin and Arabic from the machine running the test (none
    /// is committed): the test is skipped where none of them exists.
    fn system_font() -> Option<Vec<u8>> {
        [
            "C:/Windows/Fonts/arial.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/dejavu/DejaVuSans.ttf",
            "/Library/Fonts/Arial Unicode.ttf",
        ]
        .iter()
        .find_map(|p| std::fs::read(p).ok())
    }

    #[test]
    fn latin_inside_arabic_keeps_its_word_order() {
        let Some(data) = system_font() else { return };
        let mut store = FontStore::default();
        let id = store.register("t", false, false, Arc::new(data)).unwrap();
        let face = ttf_parser::Face::parse(&store.entry(id).unwrap().data, 0).unwrap();
        let g = |c: char| face.glyph_index(c).map(|g| g.0).unwrap_or(0);
        let (h, w) = (g('H'), g('W'));
        // Arabic, then "Hello World", then Arabic: the Latin block sits in
        // the middle and reads left to right (H left of W)
        let text = "\u{0633}\u{0644}\u{0627}\u{0645} Hello World \u{0634}\u{0643}\u{0631}\u{0627}";
        let lay = layout(&store, id, text, 20.0, 0.0);
        let line = &lay.lines[0];
        let x_of = |glyph: u16| line.glyphs.iter().find(|p| p.glyph == glyph).map(|p| p.x).unwrap();
        assert!(x_of(h) < x_of(w), "Hello must stay left of World");
        let xs: Vec<f32> = line.glyphs.iter().map(|p| p.x).collect();
        let max_x = xs.iter().cloned().fold(f32::MIN, f32::max);
        assert!(x_of(w) < max_x, "the Latin block is not at the right edge");
        assert!(x_of(h) > xs.iter().cloned().fold(f32::MAX, f32::min), "the Latin block is not at the left edge");
    }

    #[test]
    fn arabic_inside_latin_is_shaped_and_reversed_as_a_block() {
        let Some(data) = system_font() else { return };
        let mut store = FontStore::default();
        let id = store.register("t", false, false, Arc::new(data)).unwrap();
        // "kata شكرا جزيلا di sini": Latin paragraph, an Arabic phrase of two
        // words inside. The phrase is one right-to-left block: its first word
        // (shukran) right of its second (jazilan); the Latin words around it
        // keep their places.
        let shukran = "\u{0634}\u{0643}\u{0631}\u{0627}";
        let jazilan = "\u{062C}\u{0632}\u{064A}\u{0644}\u{0627}";
        let text = alloc::format!("kata {} {} di sini", shukran, jazilan);
        let lay = layout(&store, id, &text, 20.0, 0.0);
        let line = &lay.lines[0];
        // locate the words by laying each out alone and matching glyph runs
        let alone = |w: &str| layout(&store, id, w, 20.0, 0.0).lines[0].glyphs.iter().map(|p| p.glyph).collect::<Vec<u16>>();
        let find = |run: &[u16]| -> f32 {
            let gs: Vec<u16> = line.glyphs.iter().map(|p| p.glyph).collect();
            let at = gs.windows(run.len()).position(|w| w == run).expect("word not found shaped as when alone");
            line.glyphs[at..at + run.len()].iter().fold(f32::MAX, |m, p| m.min(p.x))
        };
        let (s, j) = (find(&alone(shukran)), find(&alone(jazilan)));
        let (kata, di) = (find(&alone("kata")), find(&alone("di")));
        assert!(kata < j && j < s && s < di, "kata {} jazilan {} shukran {} di {}", kata, j, s, di);
    }
}

#[cfg(test)]
mod range_tests {
    use super::*;

    fn font() -> Option<FontStore> {
        let data = [
            "C:/Windows/Fonts/arial.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/dejavu/DejaVuSans.ttf",
        ]
        .iter()
        .find_map(|p| std::fs::read(p).ok())?;
        let mut store = FontStore::default();
        store.register("t", false, false, Arc::new(data))?;
        Some(store)
    }

    #[test]
    fn latin_ranges_follow_the_pen() {
        let Some(store) = font() else { return };
        let lay = layout(&store, 0, "abc def", 20.0, 0.0);
        let at = Placement { x: 10.0, y: 5.0, ..Default::default() };
        let r = range_boxes(&lay, &at, &[(0, 1), (4, 7), (0, 7)]);
        assert_eq!(r[0].len(), 1);
        assert!((r[0][0][0] - 10.0).abs() < 0.01 && (r[0][0][1] - 5.0).abs() < 0.01);
        // "def" starts after "abc " and ends where the whole line ends
        assert!(r[1][0][0] > r[0][0][0] + r[0][0][2]);
        assert!((r[1][0][0] + r[1][0][2] - (r[2][0][0] + r[2][0][2])).abs() < 0.01);
        assert_eq!(r[2].len(), 1, "a contiguous range is one rectangle");
    }

    #[test]
    fn arabic_ranges_are_where_the_letters_are_drawn() {
        let Some(store) = font() else { return };
        // two Arabic words: the first (logical) word is drawn on the right
        let text = "\u{0633}\u{0644}\u{0627}\u{0645} \u{0634}\u{0643}\u{0631}";
        let first = "\u{0633}\u{0644}\u{0627}\u{0645}".len() as u32;
        let lay = layout(&store, 0, text, 20.0, 0.0);
        let at = Placement::default();
        let r = range_boxes(&lay, &at, &[(0, first), (first + 1, text.len() as u32), (0, 2)]);
        assert!(r[0][0][0] > r[1][0][0], "the first word must be right of the second");
        // the first letter of the first word sits at its right end
        let (w0, l0) = (r[0][0], r[2][0]);
        assert!((l0[0] + l0[2] - (w0[0] + w0[2])).abs() < 0.5 && l0[2] < w0[2]);
    }
}
