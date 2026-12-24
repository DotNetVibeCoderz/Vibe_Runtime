//! SkiaSharp surfaces drawn by a GPU (`SKSurface.Create(GRContext, ...)`).
//!
//! The device is small on purpose ([`rustclr_core::host::Gpu`]): opaque colour
//! buffers, textures, and textured or coloured triangles blended over them, no
//! shader programs. So a drawing becomes one of two things:
//!
//! * **triangles**, for a filled convex shape in one colour or a linear
//!   gradient of opaque colours: rectangles, large circles and rounded
//!   rectangles. Smooth edges are a strip one pixel wide that fades out.
//! * **a tile**: the engine draws it once on the CPU, into a texture, and the
//!   GPU places it. Text, strokes, icons, pictures, blurs. Tiles are kept by
//!   what is in them, wherever it is drawn, so a frame that shows what the last
//!   one did, or the same moved by whole pixels, draws none of them again. One
//!   of a single colour is kept in white and coloured where it is placed.
//!
//! What neither can show (another blend mode, transparency kept in the surface)
//! is refused, and the canvas goes on in memory until the next opaque clear:
//! `SKCanvas.Land` in Canvas.cs. The same if the device gives up half-way: a
//! surface keeps what it was told since its last clear, and the frame is drawn
//! again on the CPU from that.

use crate::prelude::*;
use crate::support::*;
use crate::drawing::bytes_opt;
use rustclr_canvas::{geom, Paint, StrokeIn};
use rustclr_core::gpu::{triangles, Gpu, GpuVertex};
use rustclr_core::{ArrayStorage, ClrArray, ExecResult, Interpreter, Value};

fn sqrt(v: f32) -> f32 {
    crate::fmath::sqrt(v as f64) as f32
}
fn floor(v: f32) -> f32 {
    crate::fmath::floor(v as f64) as f32
}
fn ceil(v: f32) -> f32 {
    crate::fmath::ceil(v as f64) as f32
}
fn round(v: f32) -> f32 {
    crate::fmath::round(v as f64) as f32
}

/// A page of small tiles. Wide and low, since most of them are words: a page
/// is sent again whole when something is added to it.
const PAGE: (u32, u32) = (512, 128);
const PAGES: usize = 8;
/// A tile higher than this has a texture of its own.
const LOW: u32 = 64;
/// The longest side of a texture. The V3D of a Raspberry Pi 4 draws larger ones
/// reduced to this.
const PIECE: u32 = 512;
/// Pixels textures of their own may hold together before old ones go.
const OWN: usize = 1024 * 1024;
/// Vertices in one draw, and in all draws since the last clear.
const RUN: usize = 12_000;
const FRAME: usize = 200_000;
/// Surfaces on the device at a time.
const SURFACES: usize = 8;

type Rect = [i32; 4]; // left, top, right, bottom

#[derive(Clone, Copy, PartialEq)]
enum Texture {
    None,
    Page(usize),
    /// What holds a tile of its own...
    Own(u32),
    /// ...and which of its textures, in a draw.
    Piece(u32, u32),
}

struct Run {
    texture: Texture,
    vertices: Vec<GpuVertex>,
    indices: Vec<u32>,
    /// What it covers.
    area: Rect,
}

struct Page {
    px: Vec<u32>,
    /// Rows of tiles: top, height, next free x.
    rows: Vec<(u32, u32, u32)>,
    bottom: u32,
    id: Option<u32>,
    dirty: bool,
}

struct Own {
    w: u32,
    h: u32,
    px: Vec<u32>,
    /// Its textures, row by row, each at most [`PIECE`] wide and high.
    ids: Vec<Option<u32>>,
    key: Option<u64>,
    used: u64,
}

impl Own {
    fn across(&self) -> u32 {
        self.w.div_ceil(PIECE)
    }
    /// Where piece `k` is, and its size.
    fn piece(&self, k: u32) -> (u32, u32, u32, u32) {
        let (x, y) = (k % self.across() * PIECE, k / self.across() * PIECE);
        (x, y, (self.w - x).min(PIECE), (self.h - y).min(PIECE))
    }
    /// Its pixels in a texture with powers of two as sides, as every device
    /// has them.
    fn cut(&self, k: u32) -> (u32, u32, Vec<u32>) {
        let (x, y, w, h) = self.piece(k);
        let (tw, th) = (w.next_power_of_two(), h.next_power_of_two());
        let mut px = vec![0; (tw * th) as usize];
        for row in 0..h {
            let from = ((y + row) * self.w + x) as usize;
            px[(row * tw) as usize..][..w as usize].copy_from_slice(&self.px[from..from + w as usize]);
        }
        (tw, th, px)
    }
}

#[derive(Clone, Copy)]
struct Tile {
    texture: Texture,
    /// Where it is in the texture, and its size.
    x: u32,
    y: u32,
    w: u32,
    h: u32,
}

struct Surface {
    w: u32,
    h: u32,
    target: u32,
    /// The colour the frame began with; `None` before the first clear.
    clear: Option<u32>,
    /// Everything since; the first `sent` are with the device.
    runs: Vec<Run>,
    sent: usize,
    vertices: usize,
    cleared: bool,
    /// The device refused something: it is not asked again.
    broken: bool,
}

/// What was done, for the tests and `GRContext`.
#[derive(Default, Clone, Copy)]
pub struct Counts {
    pub draws: u32,
    pub triangles: u32,
    pub tiles_drawn: u32,
    pub tiles_reused: u32,
    pub uploads: u32,
    pub refused: u32,
}

#[derive(Default)]
pub struct Compositor {
    surfaces: Vec<(u32, Surface)>,
    last: u32,
    pages: Vec<Page>,
    own: Vec<(u32, Own)>,
    tiles: HashMap<u64, Tile>,
    /// Words drawn before: which tile, and where it lies from their origin.
    words: HashMap<u64, (u64, i32, i32)>,
    clock: u64,
    pub counts: Counts,
}

// ---- hashing -----------------------------------------------------------------------

/// 64 bits over words: a multiply and a fold a word, enough that two drawings
/// of a program do not meet.
#[derive(Clone, Copy)]
struct Hash(u64);

impl Hash {
    fn new(kind: u32) -> Hash {
        Hash(0x9E37_79B9_7F4A_7C15 ^ kind as u64)
    }
    fn word(&mut self, v: u64) {
        let m = (self.0 ^ v).wrapping_add(0xD6E8_FEB8_6659_FD93) as u128 * 0xA076_1D64_78BD_642F;
        self.0 = (m as u64).rotate_left(23) ^ ((m >> 64) as u64);
    }
    fn floats(&mut self, v: &[f32]) {
        self.word(v.len() as u64);
        for x in v {
            self.word(x.to_bits() as u64);
        }
    }
    fn ints(&mut self, v: &[i32]) {
        self.word(v.len() as u64);
        let mut pairs = v.chunks_exact(2);
        for p in &mut pairs {
            self.word(p[0] as u32 as u64 | (p[1] as u32 as u64) << 32);
        }
        for x in pairs.remainder() {
            self.word(*x as u32 as u64);
        }
    }
    fn bytes(&mut self, v: &[u8]) {
        self.word(v.len() as u64);
        let mut words = v.chunks_exact(8);
        for w in &mut words {
            self.word(u64::from_le_bytes([w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7]]));
        }
        for b in words.remainder() {
            self.word(*b as u64);
        }
    }
    /// All of a paint, but for the colour when it is the only one: tiles are
    /// white then.
    fn paint(&mut self, p: &Paint) {
        if p.pf.first().copied().unwrap_or(0.0) == 0.0 {
            for (k, x) in p.pf.iter().enumerate() {
                self.word(if k == 4 { 0 } else { x.to_bits() as u64 }); // 4: the opacity
            }
            return;
        }
        self.floats(p.pf);
        self.ints(p.colors);
        self.ints(p.image.unwrap_or(&[]));
    }
}

// ---- geometry ----------------------------------------------------------------------

/// A corner of a polygon and how much of its colour it has.
type P = (f32, f32, f32);

fn mix(a: P, b: P, t: f32) -> P {
    (a.0 + (b.0 - a.0) * t, a.1 + (b.1 - a.1) * t, a.2 + (b.2 - a.2) * t)
}

/// The part of a convex polygon where `side` is not negative.
fn cut(poly: &[P], side: impl Fn(P) -> f32) -> Vec<P> {
    let mut out = Vec::with_capacity(poly.len() + 1);
    for k in 0..poly.len() {
        let (a, b) = (poly[k], poly[(k + 1) % poly.len()]);
        let (da, db) = (side(a), side(b));
        if da >= 0.0 {
            out.push(a);
        }
        if (da > 0.0 && db < 0.0) || (da < 0.0 && db > 0.0) {
            out.push(mix(a, b, da / (da - db)));
        }
    }
    out
}

fn cut_rect(poly: Vec<P>, c: Rect) -> Vec<P> {
    let (l, t, r, b) = (c[0] as f32, c[1] as f32, c[2] as f32, c[3] as f32);
    if poly.iter().all(|p| p.0 >= l && p.0 <= r && p.1 >= t && p.1 <= b) {
        return poly;
    }
    let poly = cut(&poly, |p| p.0 - l);
    let poly = cut(&poly, |p| r - p.0);
    let poly = cut(&poly, |p| p.1 - t);
    cut(&poly, |p| b - p.1)
}

/// Whether a closed outline turns one way only, once around.
fn convex(p: &[(f32, f32)]) -> bool {
    let n = p.len();
    if n < 3 {
        return false;
    }
    let (mut sign, mut flips_x, mut flips_y) = (0.0f32, 0, 0);
    let (mut last_dx, mut last_dy) = (0.0f32, 0.0f32);
    for k in 0..=n {
        let (a, b, c) = (p[k % n], p[(k + 1) % n], p[(k + 2) % n]);
        let (dx, dy) = (b.0 - a.0, b.1 - a.1);
        let cross = dx * (c.1 - b.1) - dy * (c.0 - b.0);
        if cross.abs() > 1e-3 {
            if sign * cross < 0.0 {
                return false;
            }
            sign = cross;
        }
        if dx.abs() > 1e-4 {
            flips_x += (last_dx * dx < 0.0) as i32;
            last_dx = dx;
        }
        if dy.abs() > 1e-4 {
            flips_y += (last_dy * dy < 0.0) as i32;
            last_dy = dy;
        }
    }
    sign != 0.0 && flips_x <= 3 && flips_y <= 3
}

/// The outline without points that say nothing: doubled ones and the start
/// repeated at the end.
fn tidy(p: Vec<(f32, f32)>) -> Vec<(f32, f32)> {
    let near = |a: (f32, f32), b: (f32, f32)| (a.0 - b.0).abs() < 1e-3 && (a.1 - b.1).abs() < 1e-3;
    let mut out: Vec<(f32, f32)> = Vec::with_capacity(p.len());
    for q in p {
        if out.last().is_none_or(|l| !near(*l, q)) {
            out.push(q);
        }
    }
    while out.len() > 1 && near(out[0], out[out.len() - 1]) {
        out.pop();
    }
    out
}

/// A convex outline moved out by `by` pixels (in when negative).
fn moved(p: &[(f32, f32)], by: f32) -> Option<Vec<(f32, f32)>> {
    let n = p.len();
    let area: f32 = (0..n).map(|k| p[k].0 * p[(k + 1) % n].1 - p[(k + 1) % n].0 * p[k].1).sum();
    let way = if area > 0.0 { by } else { -by };
    let normal = |k: usize| {
        let (a, b) = (p[k % n], p[(k + 1) % n]);
        let (dx, dy) = (b.0 - a.0, b.1 - a.1);
        let l = sqrt(dx * dx + dy * dy).max(1e-6);
        (dy / l, -dx / l)
    };
    let mut out = Vec::with_capacity(n);
    for k in 0..n {
        let (a, b) = (normal(k + n - 1), normal(k));
        let (sx, sy) = (a.0 + b.0, a.1 + b.1);
        // the corner is where the two moved edges meet
        let d = 1.0 + a.0 * b.0 + a.1 * b.1;
        if d < 0.1 {
            return None; // sharper than a needle: let the engine draw it
        }
        out.push((p[k].0 + sx / d * way, p[k].1 + sy / d * way));
    }
    if by < 0.0 {
        // too thin to move in: an edge has turned around
        for k in 0..n {
            let (a, b, c, d) = (p[k], p[(k + 1) % n], out[k], out[(k + 1) % n]);
            if (b.0 - a.0) * (d.0 - c.0) + (b.1 - a.1) * (d.1 - c.1) < 0.0 {
                return None;
            }
        }
    }
    Some(out)
}

/// What a shape is filled with, for triangles.
enum Colour {
    One(u32),
    /// `t = a x + b y + c` in pixels; the colours at their places along it.
    Ramp([f32; 3], Vec<(f32, u32)>),
}

/// The colour of a paint, if triangles can show it.
fn colour_of(paint: &Paint, xf: &[f32]) -> Option<Colour> {
    let at = |k: usize| paint.pf.get(k).copied().unwrap_or(0.0);
    let opacity = if paint.pf.len() > 4 { at(4).clamp(0.0, 1.0) } else { 1.0 };
    match at(0) as i32 {
        0 => {
            let c = *paint.colors.first()? as u32;
            let a = ((c >> 24) as f32 * opacity + 0.5) as u32;
            Some(Colour::One(a << 24 | c & 0xFF_FFFF))
        }
        1 if at(3) == 0.0 && opacity == 1.0 && paint.colors.len() > 1 && paint.colors.iter().all(|c| *c as u32 >> 24 == 255) => {
            let n = paint.colors.len();
            let mut last = 0.0f32;
            let stops: Vec<(f32, u32)> = (0..n)
                .map(|k| {
                    last = paint.pf.get(16 + k).copied().unwrap_or(k as f32 / (n - 1) as f32).clamp(last, 1.0);
                    (last, paint.colors[k] as u32)
                })
                .collect();
            // gradient space -> user space -> pixels, turned around
            let id = [1.0, 0.0, 0.0, 1.0, 0.0, 0.0];
            let m: &[f32] = if paint.pf.len() >= 16 { &paint.pf[10..16] } else { &id };
            let x: &[f32] = if xf.len() >= 6 { &xf[..6] } else { &id };
            let t = [
                x[0] * m[0] + x[2] * m[1],
                x[1] * m[0] + x[3] * m[1],
                x[0] * m[2] + x[2] * m[3],
                x[1] * m[2] + x[3] * m[3],
                x[0] * m[4] + x[2] * m[5] + x[4],
                x[1] * m[4] + x[3] * m[5] + x[5],
            ];
            let det = t[0] * t[3] - t[1] * t[2];
            let (dx, dy) = (at(8) - at(6), at(9) - at(7));
            let len = dx * dx + dy * dy;
            if det.abs() < 1e-9 || len < 1e-12 {
                return None;
            }
            // p = M^-1 (q - d); t = (p - p0) . (dx, dy) / len
            let (a, b) = ((t[3] * dx - t[1] * dy) / det / len, (t[0] * dy - t[2] * dx) / det / len);
            Some(Colour::Ramp([a, b, -(a * t[4] + b * t[5]) - (at(6) * dx + at(7) * dy) / len], stops))
        }
        _ => None,
    }
}

fn fade(c: u32, by: f32) -> u32 {
    (((c >> 24) as f32 * by + 0.5) as u32) << 24 | c & 0xFF_FFFF
}

fn between(a: u32, b: u32, t: f32) -> u32 {
    let ch = |s: u32| ((((a >> s) & 255) as f32 + (((b >> s) & 255) as f32 - ((a >> s) & 255) as f32) * t + 0.5) as u32) << s;
    ch(24) | ch(16) | ch(8) | ch(0)
}

// ---- drawing -----------------------------------------------------------------------

fn meets(a: Rect, b: Rect) -> bool {
    a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3]
}

fn both(a: Rect, b: Rect) -> Rect {
    [a[0].max(b[0]), a[1].max(b[1]), a[2].min(b[2]), a[3].min(b[3])]
}

fn empty(r: Rect) -> bool {
    r[0] >= r[2] || r[1] >= r[3]
}

impl Surface {
    /// The draw to add to: the last one with this texture that nothing drawn
    /// since then covers here, else a new one.
    fn run(&mut self, texture: Texture, vertices: usize, area: Rect) -> &mut Run {
        self.vertices += vertices;
        let mut into = None;
        for k in (self.sent..self.runs.len()).rev().take(16) {
            let r = &self.runs[k];
            if r.texture == texture && r.vertices.len() + vertices <= RUN {
                into = Some(k);
                break;
            }
            if meets(r.area, area) {
                break;
            }
        }
        let k = into.unwrap_or_else(|| {
            self.runs.push(Run { texture, vertices: Vec::new(), indices: Vec::new(), area });
            self.runs.len() - 1
        });
        let r = &mut self.runs[k];
        r.area = [r.area[0].min(area[0]), r.area[1].min(area[1]), r.area[2].max(area[2]), r.area[3].max(area[3])];
        r
    }

    fn place(&self, x: f32, y: f32) -> (f32, f32) {
        (x * 2.0 / self.w as f32 - 1.0, 1.0 - y * 2.0 / self.h as f32)
    }

    /// An upright rectangle: whole pixels, and at the edges the part of a
    /// pixel it covers.
    fn upright(&mut self, [l, t, r, b]: [f32; 4], smooth: bool, colour: &Colour, clip: Rect) {
        if !smooth {
            return self.polygon(vec![(l, t, 1.0), (r, t, 1.0), (r, b, 1.0), (l, b, 1.0)], colour, clip);
        }
        for (x0, x1, cx) in spans(l, r) {
            for (y0, y1, cy) in spans(t, b) {
                let c = cx * cy;
                self.polygon(vec![(x0, y0, c), (x1, y0, c), (x1, y1, c), (x0, y1, c)], colour, clip);
            }
        }
    }

    /// A convex polygon in one colour or a ramp, inside `clip`.
    fn polygon(&mut self, poly: Vec<P>, colour: &Colour, clip: Rect) {
        let poly = cut_rect(poly, clip);
        match colour {
            Colour::One(c) => self.fan(&poly, |p| fade(*c, p.2)),
            Colour::Ramp(t, stops) => {
                let at = |p: P| t[0] * p.0 + t[1] * p.1 + t[2];
                let (first, last) = (stops[0], stops[stops.len() - 1]);
                self.fan(&cut(&poly, |p| first.0 - at(p)), |p| fade(first.1, p.2));
                for w in stops.windows(2) {
                    let (a, b) = (w[0], w[1]);
                    if b.0 > a.0 {
                        let part = cut(&cut(&poly, |p| at(p) - a.0), |p| b.0 - at(p));
                        self.fan(&part, |p| fade(between(a.1, b.1, ((at(p) - a.0) / (b.0 - a.0)).clamp(0.0, 1.0)), p.2));
                    }
                }
                self.fan(&cut(&poly, |p| at(p) - last.0), |p| fade(last.1, p.2));
            }
        }
    }

    fn fan(&mut self, poly: &[P], colour: impl Fn(P) -> u32) {
        if poly.len() < 3 {
            return;
        }
        let corners: Vec<GpuVertex> = poly
            .iter()
            .map(|p| {
                let (x, y) = self.place(p.0, p.1);
                GpuVertex { x, y, u: 0.0, v: 0.0, argb: colour(*p) }
            })
            .collect();
        let far = |f: fn(f32, f32) -> f32, of: fn(&P) -> f32| poly.iter().map(of).reduce(f).unwrap_or(0.0);
        let area = [
            floor(far(f32::min, |p| p.0)) as i32,
            floor(far(f32::min, |p| p.1)) as i32,
            ceil(far(f32::max, |p| p.0)) as i32,
            ceil(far(f32::max, |p| p.1)) as i32,
        ];
        let run = self.run(Texture::None, corners.len(), area);
        let base = run.vertices.len() as u32;
        run.vertices.extend_from_slice(&corners);
        for k in 1..corners.len() as u32 - 1 {
            run.indices.extend_from_slice(&[base, base + k, base + k + 1]);
        }
    }

    /// A tile with its top left at (x, y), inside `clip`; its colours times `tint`.
    fn picture(&mut self, t: Tile, x: i32, y: i32, side: (u32, u32), clip: Rect, tint: u32) {
        let (l, top) = (x.max(clip[0]), y.max(clip[1]));
        let (r, b) = ((x + t.w as i32).min(clip[2]), (y + t.h as i32).min(clip[3]));
        if l >= r || top >= b {
            return;
        }
        let uv = |px: i32, py: i32| ((t.x as i32 + px - x) as f32 / side.0 as f32, (t.y as i32 + py - y) as f32 / side.1 as f32);
        let corners = [(l, top), (r, top), (r, b), (l, b)].map(|(px, py)| {
            let ((x, y), (u, v)) = (self.place(px as f32, py as f32), uv(px, py));
            GpuVertex { x, y, u, v, argb: tint }
        });
        let run = self.run(t.texture, 4, [l, top, r, b]);
        let base = run.vertices.len() as u32;
        run.vertices.extend_from_slice(&corners);
        run.indices.extend_from_slice(&[base, base + 1, base + 2, base, base + 2, base + 3]);
    }
}

/// How a shape is drawn: filled, or along its outline.
#[derive(Clone, Copy)]
pub enum How<'a> {
    Fill { even_odd: bool },
    Stroke(&'a [f32]),
}

/// A drawing in the surface's coordinates.
pub struct Drawing<'a> {
    pub path: &'a [f32],
    pub how: How<'a>,
    pub xf: &'a [f32],
    pub paint: Paint<'a>,
    /// The deviation of a blur, 0 for none.
    pub blur: f32,
    /// A clip that is no rectangle: a byte for each pixel of the surface.
    pub mask: Option<&'a [u8]>,
}

/// A picture `src` of `size`, from and to these rectangles (x, y, w, h).
pub struct Picture<'a> {
    pub src: &'a [i32],
    pub size: (i32, i32),
    pub from: [f32; 4],
    pub to: [f32; 4],
    pub xf: &'a [f32],
    pub opacity: f32,
    pub quality: i32,
    pub mask: Option<&'a [u8]>,
}

fn whole(v: f32) -> bool {
    (v - round(v)).abs() < 1.0 / 512.0
}

/// A mask's bytes for line `y` of `part`.
fn row(mask: &[u8], part: Rect, w: u32, y: i32) -> &[u8] {
    let from = y as usize * w as usize;
    mask.get(from + part[0] as usize..from + part[2] as usize).unwrap_or(&[])
}

/// Leaves of a tile what the mask lets through.
fn cover(px: &mut [i32], part: Rect, mask: Option<&[u8]>, w: u32) {
    let Some(mask) = mask else { return };
    let tw = (part[2] - part[0]) as usize;
    for (line, y) in px.chunks_exact_mut(tw).zip(part[1]..) {
        for (p, m) in line.iter_mut().zip(row(mask, part, w, y)) {
            let (v, m) = (*p as u32, *m as u32);
            if m < 255 {
                let ch = |k: u32| (((v >> k) & 255) * m + 127) / 255 << k;
                *p = (ch(24) | ch(16) | ch(8) | ch(0)) as i32;
            }
        }
    }
}

const WHITE: u32 = 0xFFFF_FFFF;

/// What a tile's pixels are multiplied with: the colour of a paint with one.
fn tint(p: &Paint) -> u32 {
    if p.pf.first().copied().unwrap_or(0.0) != 0.0 {
        return WHITE;
    }
    match colour_of(p, &[]) {
        Some(Colour::One(c)) => c,
        _ => 0,
    }
}

/// The pixels of a tile as a texture has them.
fn straight(px: &[i32]) -> Vec<u32> {
    px.iter().map(|p| rustclr_canvas::to_argb(*p)).collect()
}

impl Compositor {
    fn surface(&mut self, id: u32) -> Option<&mut Surface> {
        self.surfaces.iter_mut().find(|(k, _)| *k == id).map(|(_, s)| s)
    }

    pub fn open(&mut self, g: &mut dyn Gpu, w: u32, h: u32) -> Option<u32> {
        if w == 0 || h == 0 || w > g.side() || h > g.side() || self.surfaces.len() >= SURFACES {
            return None;
        }
        let target = g.target(w, h)?;
        self.last += 1;
        let s = Surface { w, h, target, clear: None, runs: Vec::new(), sent: 0, vertices: 0, cleared: false, broken: false };
        self.surfaces.push((self.last, s));
        Some(self.last)
    }

    /// Gives the surface back, and with the last one everything else.
    pub fn close(&mut self, g: &mut dyn Gpu, id: u32) {
        if let Some(at) = self.surfaces.iter().position(|(k, _)| *k == id) {
            g.free(self.surfaces.swap_remove(at).1.target);
        }
        if self.surfaces.is_empty() {
            self.forget(g);
        }
    }

    /// Drops every tile no frame still uses.
    fn forget(&mut self, g: &mut dyn Gpu) {
        for k in 0..self.pages.len() {
            if !self.in_use(Texture::Page(k)) {
                self.wipe(g, k);
            }
        }
        let old: Vec<u32> = self.own.iter().map(|(k, _)| *k).filter(|k| !self.in_use(Texture::Own(*k))).collect();
        for k in old {
            self.drop_own(g, k);
        }
    }

    fn in_use(&self, t: Texture) -> bool {
        self.surfaces.iter().any(|(_, s)| {
            s.runs.iter().any(|r| match (r.texture, t) {
                (Texture::Piece(a, _), Texture::Own(b)) => a == b,
                (a, b) => a == b,
            })
        })
    }

    fn wipe(&mut self, g: &mut dyn Gpu, k: usize) {
        self.tiles.retain(|_, t| t.texture != Texture::Page(k));
        let p = &mut self.pages[k];
        p.rows.clear();
        p.bottom = 0;
        p.dirty = true;
        if let Some(id) = p.id.take() {
            g.free(id);
        }
    }

    fn drop_own(&mut self, g: &mut dyn Gpu, k: u32) {
        let Some(at) = self.own.iter().position(|(n, _)| *n == k) else { return };
        let (_, o) = self.own.swap_remove(at);
        for id in o.ids.into_iter().flatten() {
            g.free(id);
        }
        if let Some(key) = o.key {
            self.tiles.remove(&key);
        }
    }

    /// Starts a frame: everything before it is covered. False when the
    /// surface is better drawn on the CPU.
    pub fn clear(&mut self, g: &mut dyn Gpu, id: u32, argb: u32) -> bool {
        self.clock += 1;
        let Some(s) = self.surface(id) else { return false };
        if s.broken || argb >> 24 != 255 {
            return false;
        }
        s.clear = Some(argb & 0xFF_FFFF);
        s.runs.clear();
        (s.sent, s.vertices, s.cleared) = (0, 0, false);
        // the layers of the frame before
        let done: Vec<u32> = self.own.iter().filter(|(k, o)| o.key.is_none() && !self.in_use(Texture::Own(*k))).map(|(k, _)| *k).collect();
        for k in done {
            self.drop_own(g, k);
        }
        true
    }

    /// Whether the surface takes another drawing.
    fn ready(&mut self, id: u32) -> Option<(u32, u32)> {
        let s = self.surface(id)?;
        (s.clear.is_some() && !s.broken && s.vertices < FRAME).then_some((s.w, s.h))
    }

    /// Draws a shape, inside `clip`. False: it is not one for the GPU, and
    /// nothing was drawn.
    pub fn draw(&mut self, g: &mut dyn Gpu, id: u32, d: &Drawing, clip: Rect) -> bool {
        let done = self.try_draw(g, id, d, clip).is_some();
        self.counts.refused += !done as u32;
        done
    }

    fn try_draw(&mut self, g: &mut dyn Gpu, id: u32, d: &Drawing, clip: Rect) -> Option<()> {
        let (w, h) = self.ready(id)?;
        let kind = d.paint.pf.first().copied().unwrap_or(0.0) as i32;
        // over what is there, and nothing tied to the pixels of the target
        if d.paint.pf.get(2).copied().unwrap_or(3.0) != 3.0 || kind == 5 {
            return None;
        }
        let clip = both(clip, [0, 0, w as i32, h as i32]);
        let id_xf = [1.0, 0.0, 0.0, 1.0, 0.0, 0.0];
        let xf: &[f32] = if d.xf.len() >= 6 { &d.xf[..6] } else { &id_xf };
        // most of what a window shows is upright rectangles
        if let ([7.0, x, y, rw, rh], How::Fill { .. }, None) = (d.path, d.how, d.mask) {
            if xf[1] == 0.0 && xf[2] == 0.0 && d.blur == 0.0 && *rw > 0.0 && *rh > 0.0 {
                if let Some(colour) = colour_of(&d.paint, xf) {
                    let (x0, x1) = (x * xf[0] + xf[4], (x + rw) * xf[0] + xf[4]);
                    let (y0, y1) = (y * xf[3] + xf[5], (y + rh) * xf[3] + xf[5]);
                    if [x0, x1, y0, y1].iter().all(|v| v.abs() < 1e6) {
                        self.surface(id)?.upright([x0.min(x1), y0.min(y1), x0.max(x1), y0.max(y1)], d.paint.anti_alias(), &colour, clip);
                        return Some(());
                    }
                }
            }
        }
        match self.tile(g, id, d, xf, (w, h), clip)? {
            Some((_, tile, part, _)) => self.place(id, tile, part[0], part[1], clip, tint(&d.paint)),
            None => Some(()),
        }
    }

    /// Draws words, from `at` on: as [`Self::draw`] with the path `outline`
    /// gives, which is asked for only when they were not drawn before.
    /// `what` stands for the words, their font and size.
    #[allow(clippy::too_many_arguments)]
    pub fn text(&mut self, g: &mut dyn Gpu, id: u32, what: u64, xf: &[f32; 6], paint: Paint, mask: Option<&[u8]>, clip: Rect, outline: impl FnOnce() -> Vec<f32>) -> bool {
        let done = self.try_text(g, id, what, xf, paint, mask, clip, outline).is_some();
        self.counts.refused += !done as u32;
        done
    }

    #[allow(clippy::too_many_arguments)]
    fn try_text(&mut self, g: &mut dyn Gpu, id: u32, what: u64, xf: &[f32; 6], paint: Paint, mask: Option<&[u8]>, clip: Rect, outline: impl FnOnce() -> Vec<f32>) -> Option<()> {
        let (w, h) = self.ready(id)?;
        let clip = both(clip, [0, 0, w as i32, h as i32]);
        if !xf.iter().all(|v| v.abs() < 1e6) {
            return None;
        }
        // to a 64th of a pixel
        let near = |v: f32| floor(v * 64.0 + 0.5) / 64.0;
        let to = [xf[0], xf[1], xf[2], xf[3], near(xf[4]), near(xf[5])];
        let (dx, dy) = (floor(to[4]), floor(to[5]));
        let tint = tint(&paint);
        let mut key = Hash(what);
        key.floats(&[to[0], to[1], to[2], to[3], to[4] - dx, to[5] - dy]);
        key.paint(&paint);
        if mask.is_none() {
            if let Some((tile, x, y)) = self.words.get(&key.0).copied() {
                if let Some(t) = self.known(tile) {
                    return self.place(id, t, x + dx as i32, y + dy as i32, clip, tint);
                }
            }
        }
        let path = outline();
        let d = Drawing { path: &path, how: How::Fill { even_odd: false }, xf: &to, paint, blur: 0.0, mask };
        let Some((of, tile, part, whole)) = self.tile(g, id, &d, &to, (w, h), clip)? else { return Some(()) };
        if whole {
            if self.words.len() > 4096 {
                self.words.clear();
            }
            self.words.insert(key.0, (of, part[0] - dx as i32, part[1] - dy as i32));
        }
        self.place(id, tile, part[0], part[1], clip, tint)
    }

    /// The tile that shows a drawing, made if there is none yet: its key, the
    /// place it goes to, and whether it holds all of the drawing. `Some(None)`
    /// when nothing is left to place.
    #[allow(clippy::type_complexity)]
    fn tile(&mut self, g: &mut dyn Gpu, id: u32, d: &Drawing, xf: &[f32], (w, h): (u32, u32), clip: Rect) -> Option<Option<(u64, Tile, Rect, bool)>> {
        let Some(path) = geom::build(d.path) else { return Some(None) };
        let on = path.transform(rustclr_canvas::transform(xf))?;
        let scale = sqrt(xf[0] * xf[0] + xf[1] * xf[1]).max(sqrt(xf[2] * xf[2] + xf[3] * xf[3]));
        let reach = match d.how {
            How::Fill { .. } => 0.0,
            How::Stroke(st) => {
                let at = |k: usize| st.get(k).copied().unwrap_or(0.0);
                let tip = if at(2) == 0.0 || at(2) == 3.0 { at(3).max(1.5) } else { 1.5 };
                (at(0) * scale * 0.5 * tip).max(1.0)
            }
        } + d.blur * 3.0
            + 1.0;
        let b = on.bounds();
        let far = 1e6;
        if [b.left(), b.top(), b.right(), b.bottom()].iter().any(|v| !v.is_finite() || v.abs() > far) || reach > far {
            return None;
        }
        let area = [
            floor(b.left() - reach) as i32,
            floor(b.top() - reach) as i32,
            ceil(b.right() + reach) as i32,
            ceil(b.bottom() + reach) as i32,
        ];
        if empty(both(area, clip)) {
            return Some(None);
        }
        if d.blur == 0.0 && d.mask.is_none() && self.shape(id, d, &on, xf, scale, clip).is_some() {
            return Some(None);
        }

        // a tile: the same wherever whole pixels move it
        let plain = d.paint.pf.first().copied().unwrap_or(0.0) == 0.0;
        let (dx, dy) = if plain { (area[0] as f32, area[1] as f32) } else { (floor(xf[4]), floor(xf[5])) };
        let mut key = Hash::new(match d.how {
            How::Fill { even_odd } => even_odd as u32,
            How::Stroke(_) => 2,
        });
        if plain {
            // by where its points come to lie, to a 256th of a pixel
            for v in on.verbs() {
                key.word(*v as u64);
            }
            for p in on.points() {
                let at = |v: f32| floor(v * 256.0 + 0.5) as i32 as u32 as u64;
                key.word(at(p.x - dx) | at(p.y - dy) << 32);
            }
        } else {
            key.floats(d.path);
        }
        if let How::Stroke(st) = d.how {
            key.floats(st);
        }
        key.floats(&[xf[0], xf[1], xf[2], xf[3], d.blur]);
        if !plain {
            key.floats(&[xf[4] - dx, xf[5] - dy]);
        }
        key.paint(&d.paint);
        let part = self.part(area, clip, (w, h), g.side(), &mut key, (dx as i32, dy as i32), d.mask);
        let (tw, th) = ((part[2] - part[0]) as u32, (part[3] - part[1]) as u32);
        let tile = match self.known(key.0) {
            Some(t) => t,
            None => {
                let mut px = vec![0i32; (tw * th) as usize];
                let to = [xf[0], xf[1], xf[2], xf[3], xf[4] - part[0] as f32, xf[5] - part[1] as f32];
                let (iw, ih) = (tw as i32, th as i32);
                let mut pf = d.paint.pf.to_vec();
                if let (true, Some(opacity)) = (plain, pf.get_mut(4)) {
                    *opacity = 1.0;
                }
                let white = Paint { pf: &pf, colors: &[-1], image: None };
                let paint = if plain { &white } else { &d.paint };
                let drawn = match d.how {
                    How::Fill { even_odd } => rustclr_canvas::fill(&mut px, iw, ih, d.path, even_odd, &to, paint, None),
                    How::Stroke(st) => rustclr_canvas::stroke(&mut px, iw, ih, d.path, &to, paint, &StrokeIn(st), None),
                };
                if !drawn {
                    return None;
                }
                if d.blur > 0.0 {
                    rustclr_canvas::blur(&mut px, iw, ih, d.blur, d.blur);
                }
                cover(&mut px, part, d.mask, w);
                self.keep(g, Some(key.0), tw, th, straight(&px))?
            }
        };
        Some(Some((key.0, tile, part, part == area && d.mask.is_none())))
    }

    /// Draws a picture, inside `clip`; as [`Self::draw`].
    pub fn picture(&mut self, g: &mut dyn Gpu, id: u32, p: &Picture, clip: Rect) -> bool {
        let done = self.try_picture(g, id, p, clip).is_some();
        self.counts.refused += !done as u32;
        done
    }

    fn try_picture(&mut self, g: &mut dyn Gpu, id: u32, p: &Picture, clip: Rect) -> Option<()> {
        let (w, h) = self.ready(id)?;
        let (sw, sh) = p.size;
        if sw <= 0 || sh <= 0 || p.src.len() < (sw as usize) * (sh as usize) || p.from[2] == 0.0 || p.from[3] == 0.0 {
            return Some(()); // the engine draws nothing either
        }
        let clip = both(clip, [0, 0, w as i32, h as i32]);
        let t = rustclr_canvas::transform(p.xf);
        let mut corners = [(0, 0), (1, 0), (1, 1), (0, 1)]
            .map(|(x, y)| (p.to[0] + p.to[2] * x as f32, p.to[1] + p.to[3] * y as f32))
            .map(|(x, y)| (t.sx * x + t.kx * y + t.tx, t.ky * x + t.sy * y + t.ty));
        corners.sort_by(|a, b| a.0.total_cmp(&b.0));
        let (l, r) = (corners[0].0, corners[3].0);
        corners.sort_by(|a, b| a.1.total_cmp(&b.1));
        let (top, bottom) = (corners[0].1, corners[3].1);
        if [l, r, top, bottom].iter().any(|v| !v.is_finite() || v.abs() > 1e6) {
            return None;
        }
        // one to one and on whole pixels: the picture itself is the tile
        let plain = t.kx == 0.0 && t.ky == 0.0 && t.sx * p.to[2] == p.from[2] && t.sy * p.to[3] == p.from[3];
        let plain = plain && whole(l) && whole(top) && p.from.iter().all(|v| whole(*v));
        let area = if plain {
            [round(l) as i32, round(top) as i32, round(r) as i32, round(bottom) as i32]
        } else {
            [floor(l) as i32 - 1, floor(top) as i32 - 1, ceil(r) as i32 + 1, ceil(bottom) as i32 + 1]
        };
        if empty(both(area, clip)) {
            return Some(());
        }
        let (dx, dy) = (floor(t.tx), floor(t.ty));
        let mut key = Hash::new(4);
        key.word(sw as u64 | (sh as u64) << 32);
        key.ints(&p.src[..(sw * sh) as usize]);
        key.floats(&p.from);
        key.floats(&p.to);
        key.floats(&[t.sx, t.ky, t.kx, t.sy, t.tx - dx, t.ty - dy, p.opacity, p.quality as f32]);
        let part = self.part(area, clip, (w, h), g.side(), &mut key, (dx as i32, dy as i32), p.mask);
        let (tw, th) = ((part[2] - part[0]) as u32, (part[3] - part[1]) as u32);
        let tile = match self.known(key.0) {
            Some(t) => t,
            None => {
                let mut px = vec![0i32; (tw * th) as usize];
                let to = [t.sx, t.ky, t.kx, t.sy, t.tx - part[0] as f32, t.ty - part[1] as f32];
                rustclr_canvas::draw_image(&mut px, tw as i32, th as i32, p.src, sw, sh, p.from, p.to, &to, p.opacity, p.quality, 3, None);
                cover(&mut px, part, p.mask, w);
                self.keep(g, Some(key.0), tw, th, straight(&px))?
            }
        };
        self.place(id, tile, part[0], part[1], clip, WHITE)
    }

    /// Lays a picture the size of the surface over it: a finished layer. Only
    /// the part with something in it is sent, and it is not kept.
    pub fn layer(&mut self, g: &mut dyn Gpu, id: u32, px: &[i32], opacity: f32, clip: Rect) -> bool {
        let Some((w, h)) = self.ready(id) else { return false };
        let clip = both(clip, [0, 0, w as i32, h as i32]);
        if px.len() < (w * h) as usize {
            return false;
        }
        let mut b = [w as i32, h as i32, 0, 0];
        for y in clip[1]..clip[3] {
            let row = &px[(y as u32 * w) as usize..][clip[0].min(clip[2]) as usize..clip[2].max(clip[0]) as usize];
            if let Some(first) = row.iter().position(|p| *p != 0) {
                let last = row.iter().rposition(|p| *p != 0).unwrap_or(first);
                b = [b[0].min(clip[0] + first as i32), b[1].min(y), b[2].max(clip[0] + last as i32 + 1), y + 1];
            }
        }
        if empty(b) || opacity <= 0.0 {
            return true;
        }
        let (tw, th) = ((b[2] - b[0]) as u32, (b[3] - b[1]) as u32);
        let by = (opacity.min(1.0) * 256.0) as u32;
        let mut out = Vec::with_capacity((tw * th) as usize);
        for y in b[1]..b[3] {
            for p in &px[(y as u32 * w) as usize + b[0] as usize..][..tw as usize] {
                let c = rustclr_canvas::to_argb(*p);
                out.push(if by == 256 { c } else { ((c >> 24) * by >> 8) << 24 | c & 0xFF_FFFF });
            }
        }
        let done = self.keep(g, None, tw, th, out).and_then(|t| self.place(id, t, b[0], b[1], clip, WHITE)).is_some();
        self.counts.refused += !done as u32;
        done
    }

    /// The part of `area` to make a tile of: all of it, so that it is the
    /// same tile when it moves, or what shows when that is far less, or when
    /// a mask cuts it.
    #[allow(clippy::too_many_arguments)]
    fn part(&self, area: Rect, clip: Rect, size: (u32, u32), side: u32, key: &mut Hash, moved: (i32, i32), mask: Option<&[u8]>) -> Rect {
        let (w, h) = ((area[2] - area[0]) as i64, (area[3] - area[1]) as i64);
        if mask.is_none() && w <= side as i64 && h <= side as i64 && w * h <= size.0 as i64 * size.1 as i64 {
            return area;
        }
        let part = both(area, clip);
        // cut, it is another tile in another place
        for v in [part[0] - moved.0, part[1] - moved.1, part[2] - moved.0, part[3] - moved.1] {
            key.word(v as u32 as u64);
        }
        if let Some(m) = mask {
            key.word(1);
            for y in part[1]..part[3] {
                key.bytes(row(m, part, size.0, y));
            }
        }
        part
    }

    fn known(&mut self, key: u64) -> Option<Tile> {
        let t = self.tiles.get(&key).copied()?;
        if let Texture::Own(k) = t.texture {
            let now = self.clock;
            if let Some((_, o)) = self.own.iter_mut().find(|(n, _)| *n == k) {
                o.used = now;
            }
        }
        self.counts.tiles_reused += 1;
        Some(t)
    }

    /// Makes a tile of these pixels. `None` when all room is taken by what
    /// this frame shows.
    fn keep(&mut self, g: &mut dyn Gpu, key: Option<u64>, w: u32, h: u32, px: Vec<u32>) -> Option<Tile> {
        self.counts.tiles_drawn += 1;
        let small = w <= PAGE.0 && h <= LOW && key.is_some();
        let tile = match small.then(|| self.on_page(g, w, h, &px)).flatten() {
            Some(t) => t,
            None => {
                let size = px.len();
                while self.own.iter().map(|(_, o)| o.px.len()).sum::<usize>() + size > OWN && !self.own.is_empty() {
                    let old = self.own.iter().filter(|(k, _)| !self.in_use(Texture::Own(*k))).min_by_key(|(_, o)| o.used).map(|(k, _)| *k);
                    self.drop_own(g, old?);
                }
                self.last += 1;
                let ids = vec![None; (w.div_ceil(PIECE) * h.div_ceil(PIECE)) as usize];
                self.own.push((self.last, Own { w, h, px, ids, key, used: self.clock }));
                Tile { texture: Texture::Own(self.last), x: 0, y: 0, w, h }
            }
        };
        if let Some(k) = key {
            self.tiles.insert(k, tile);
        }
        Some(tile)
    }

    fn on_page(&mut self, g: &mut dyn Gpu, w: u32, h: u32, px: &[u32]) -> Option<Tile> {
        let find = |p: &mut Page| -> Option<(u32, u32)> {
            // a row it fits without wasting much
            for r in p.rows.iter_mut() {
                if h <= r.1 && r.1 <= h + h / 2 + 2 && r.2 + w <= PAGE.0 {
                    r.2 += w;
                    return Some((r.2 - w, r.0));
                }
            }
            if p.bottom + h > PAGE.1 {
                return None;
            }
            p.rows.push((p.bottom, h, w));
            p.bottom += h;
            Some((0, p.bottom - h))
        };
        let mut at = None;
        for (k, p) in self.pages.iter_mut().enumerate() {
            if let Some(xy) = find(p) {
                at = Some((k, xy));
                break;
            }
        }
        if at.is_none() {
            let k = if self.pages.len() < PAGES {
                self.pages.push(Page { px: vec![0; (PAGE.0 * PAGE.1) as usize], rows: Vec::new(), bottom: 0, id: None, dirty: true });
                self.pages.len() - 1
            } else {
                // the one that has gone round longest: they are filled in turn
                let k = (0..self.pages.len()).find(|k| !self.in_use(Texture::Page(*k)))?;
                self.wipe(g, k);
                let p = self.pages.remove(k);
                // the pages behind it move up, and what names them
                self.pages.push(p);
                let to = |t: &mut Texture| {
                    if let Texture::Page(n) = t {
                        *n = if *n == k { PAGES - 1 } else { *n - (*n > k) as usize };
                    }
                };
                self.tiles.values_mut().for_each(|t| to(&mut t.texture));
                self.surfaces.iter_mut().flat_map(|(_, s)| s.runs.iter_mut()).for_each(|r| to(&mut r.texture));
                PAGES - 1
            };
            at = find(&mut self.pages[k]).map(|xy| (k, xy));
        }
        let (k, (x, y)) = at?;
        let p = &mut self.pages[k];
        for row in 0..h {
            let to = ((y + row) * PAGE.0 + x) as usize;
            p.px[to..to + w as usize].copy_from_slice(&px[(row * w) as usize..][..w as usize]);
        }
        p.dirty = true;
        Some(Tile { texture: Texture::Page(k), x, y, w, h })
    }

    fn place(&mut self, id: u32, t: Tile, x: i32, y: i32, clip: Rect, tint: u32) -> Option<()> {
        let at = self.surfaces.iter().position(|(k, _)| *k == id)?;
        let s = &mut self.surfaces[at].1;
        let Texture::Own(k) = t.texture else {
            s.picture(t, x, y, PAGE, clip, tint);
            return Some(());
        };
        let (_, o) = self.own.iter().find(|(n, _)| *n == k)?;
        for n in 0..o.ids.len() as u32 {
            let (px, py, w, h) = o.piece(n);
            let piece = Tile { texture: Texture::Piece(k, n), x: 0, y: 0, w, h };
            s.picture(piece, x + px as i32, y + py as i32, (w.next_power_of_two(), h.next_power_of_two()), clip, tint);
        }
        Some(())
    }

    /// A shape as triangles, if it is one for that: convex, large or upright,
    /// in colours triangles have.
    fn shape(&mut self, id: u32, d: &Drawing, on: &geom::Path, xf: &[f32], scale: f32, clip: Rect) -> Option<()> {
        let colour = colour_of(&d.paint, xf)?;
        let smooth = d.paint.anti_alias();
        let mut outline = geom::flatten(on, 0.1);
        outline.retain(|p| p.len() > 1);
        if outline.len() != 1 {
            return None;
        }
        let mut p = tidy(outline.pop()?);
        if let How::Stroke(st) = d.how {
            // a straight line is a rectangle
            let at = |k: usize| st.get(k).copied().unwrap_or(0.0);
            if p.len() != 2 || at(1) == 1.0 || st.len() > 6 || at(0) * scale < 1.0 || (xf[0] * xf[3] - xf[1] * xf[2]).abs() < scale * scale * 0.999 {
                return None;
            }
            let (a, b, half) = (p[0], p[1], at(0) * scale * 0.5);
            let (dx, dy) = (b.0 - a.0, b.1 - a.1);
            let l = sqrt(dx * dx + dy * dy);
            let (ex, ey) = (dx / l * half, dy / l * half);
            let cap = if at(1) == 2.0 { 1.0 } else { 0.0 };
            let (a, b) = ((a.0 - ex * cap, a.1 - ey * cap), (b.0 + ex * cap, b.1 + ey * cap));
            p = vec![(a.0 - ey, a.1 + ex), (b.0 - ey, b.1 + ex), (b.0 + ey, b.1 - ex), (a.0 + ey, a.1 - ex)];
        }
        let near = |a: f32, b: f32| (a - b).abs() < 1e-3;
        let n = p.len();
        let upright = n == 4 && (0..4).all(|k| near(p[k].0, p[(k + 1) % 4].0) != near(p[k].1, p[(k + 1) % 4].1));
        if !convex(&p) {
            return None;
        }
        let s = self.surface(id)?;
        if upright {
            let (l, r) = (p[0].0.min(p[2].0), p[0].0.max(p[2].0));
            let (t, b) = (p[0].1.min(p[2].1), p[0].1.max(p[2].1));
            s.upright([l, t, r, b], smooth, &colour, clip);
            return Some(());
        }
        let size = |f: fn(&(f32, f32)) -> f32| {
            let v = p.iter().map(f);
            v.clone().fold(f32::MIN, f32::max) - v.fold(f32::MAX, f32::min)
        };
        let small = size(|q| q.0) < 48.0 || size(|q| q.1) < 48.0;
        if !smooth {
            s.polygon(p.iter().map(|q| (q.0, q.1, 1.0)).collect(), &colour, clip);
            return Some(());
        }
        if small && !matches!(d.how, How::Stroke(_)) {
            return None; // sooner a tile: exact, and mostly there already
        }
        let (inner, outer) = (moved(&p, -0.5)?, moved(&p, 0.5)?);
        let at = |v: &[(f32, f32)], k: usize, c: f32| (v[k % n].0, v[k % n].1, c);
        s.polygon((0..n).map(|k| at(&inner, k, 1.0)).collect(), &colour, clip);
        for k in 0..n {
            s.polygon(vec![at(&inner, k, 1.0), at(&inner, k + 1, 1.0), at(&outer, k + 1, 0.0), at(&outer, k, 0.0)], &colour, clip);
        }
        Some(())
    }

    /// Hands the device what it has not had yet.
    pub fn flush(&mut self, g: &mut dyn Gpu, id: u32) -> bool {
        let Some(at) = self.surfaces.iter().position(|(k, _)| *k == id) else { return false };
        let done = self.send(g, at).is_some();
        self.surfaces[at].1.broken |= !done;
        done
    }

    fn send(&mut self, g: &mut dyn Gpu, at: usize) -> Option<()> {
        let s = &self.surfaces[at].1;
        let (target, clear, from, to) = (s.target, s.clear?, s.sent, s.runs.len());
        if s.broken {
            return None;
        }
        if !s.cleared {
            g.clear(target, clear).then_some(())?;
            self.surfaces[at].1.cleared = true;
        }
        for k in from..to {
            let texture = match self.surfaces[at].1.runs[k].texture {
                Texture::None => None,
                t => Some(self.upload(g, t).or_else(|| {
                    // no room: what no frame uses goes
                    self.forget(g);
                    self.upload(g, t)
                })?),
            };
            let r = &self.surfaces[at].1.runs[k];
            g.draw(target, texture, &r.vertices, &r.indices).then_some(())?;
            self.counts.draws += 1;
            self.counts.triangles += r.indices.len() as u32 / 3;
            self.surfaces[at].1.sent = k + 1;
        }
        Some(())
    }

    fn upload(&mut self, g: &mut dyn Gpu, t: Texture) -> Option<u32> {
        match t {
            Texture::Page(k) => {
                let p = self.pages.get_mut(k)?;
                if let (Some(id), false) = (p.id, p.dirty) {
                    return Some(id);
                }
                if let Some(old) = p.id.take() {
                    g.free(old);
                }
                self.counts.uploads += 1;
                p.id = g.texture(PAGE.0, PAGE.1, &p.px);
                p.dirty = p.id.is_none();
                p.id
            }
            Texture::Piece(k, n) => {
                let o = self.own.iter_mut().find(|(a, _)| *a == k).map(|(_, o)| o)?;
                if o.ids[n as usize].is_none() {
                    self.counts.uploads += 1;
                    let (w, h, px) = o.cut(n);
                    o.ids[n as usize] = g.texture(w, h, &px);
                }
                o.ids[n as usize]
            }
            _ => None,
        }
    }

    /// The picture, in the engine's pixels.
    pub fn read(&mut self, g: &mut dyn Gpu, id: u32, out: &mut [i32]) -> bool {
        let sent = self.flush(g, id);
        let Some(at) = self.surfaces.iter().position(|(k, _)| *k == id) else { return false };
        let s = &self.surfaces[at].1;
        let n = (s.w * s.h) as usize;
        let Some(clear) = s.clear.filter(|_| out.len() >= n) else { return false };
        let mut px = vec![clear; n];
        if !(sent && g.read(s.target, &mut px)) {
            // the device gave up: the frame once more, here
            px.fill(clear);
            for r in &s.runs {
                let cut = match r.texture {
                    Texture::Piece(k, n) => self.own.iter().find(|(a, _)| *a == k).map(|(_, o)| o.cut(n)),
                    _ => None,
                };
                let tex = match r.texture {
                    Texture::Page(k) => Some((PAGE.0, PAGE.1, &self.pages[k].px[..])),
                    _ => cut.as_ref().map(|(w, h, px)| (*w, *h, &px[..])),
                };
                triangles(&mut px, s.w, s.h, tex, &r.vertices, &r.indices);
            }
            self.surfaces[at].1.broken = true;
        }
        for (o, p) in out.iter_mut().zip(&px) {
            *o = (0xFF00_0000 | (p & 0xFF) << 16 | p & 0xFF00 | (p >> 16) & 0xFF) as i32;
        }
        true
    }

    /// Shows the picture in a window without reading it back.
    pub fn present(&mut self, g: &mut dyn Gpu, id: u32, window: i32, x: i32, y: i32) -> bool {
        self.flush(g, id) && self.surface(id).is_some_and(|s| g.present(s.target, window, x, y))
    }
}

/// A stretch from `a` to `b` as whole pixels and the parts at its ends: where
/// each begins and ends, and how much of it is covered.
fn spans(a: f32, b: f32) -> Vec<(f32, f32, f32)> {
    let (a, b) = (if whole(a) { round(a) } else { a }, if whole(b) { round(b) } else { b });
    let (first, last) = (floor(a), ceil(b));
    if last - first <= 1.0 {
        return vec![(first, last, b - a)];
    }
    let (from, to) = (ceil(a), floor(b));
    let mut out = Vec::with_capacity(3);
    if from > a {
        out.push((first, from, from - a));
    }
    if to > from {
        out.push((from, to, 1.0));
    }
    if b > to {
        out.push((to, last, b - to));
    }
    out
}

// ---- natives of SkiaSharp.CanvasPal ------------------------------------------------

static STATE: Locked<Option<Compositor>> = Locked::new(None);

/// Runs `f` with the compositor and the host's device; `none` without one.
fn with<R>(i: &mut Interpreter, none: R, f: impl FnOnce(&mut Compositor, &mut dyn Gpu) -> R) -> R {
    match i.host.gpu() {
        Some(g) => STATE.with(|s| f(s.get_or_insert_with(Compositor::default), g)),
        None => none,
    }
}

fn floats(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Vec<f32>> {
    let h = arg_handle(i, a, at)?;
    let got = (!h.is_null()).then(|| {
        i.heap.with::<ClrArray, _>(h, |arr| match &arr.storage {
            ArrayStorage::F32(v) => v.clone(),
            _ => Vec::new(),
        })
    });
    Ok(got.flatten().unwrap_or_default())
}

fn ints(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<Vec<i32>>> {
    let h = arg_handle(i, a, at)?;
    let got = (!h.is_null()).then(|| {
        i.heap.with::<ClrArray, _>(h, |arr| match &arr.storage {
            ArrayStorage::I32(v) => Some(v.clone()),
            _ => None,
        })
    });
    Ok(got.flatten().flatten())
}

fn clip_of(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Rect> {
    let v = ints(i, a, at)?.unwrap_or_default();
    Ok(if v.len() >= 4 { [v[0], v[1], v[2], v[3]] } else { [0, 0, i32::MAX, i32::MAX] })
}

fn yes(b: bool) -> ExecResult<Option<Value>> {
    Ok(Some(Value::I32(b as i32)))
}

// GpuName() -> string, null without a GPU
fn name(i: &mut Interpreter, _: &[Value]) -> ExecResult<Option<Value>> {
    let n = i.host.gpu().map(|g| g.name());
    Ok(Some(match n {
        Some(n) => Value::Obj(i.alloc_string(&n)),
        None => Value::Null,
    }))
}

// GpuOpen(int w, int h) -> int, 0 when it cannot
fn open(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (w, h) = (arg_i32(i, a, 0)?.max(0) as u32, arg_i32(i, a, 1)?.max(0) as u32);
    Ok(Some(Value::I32(with(i, None, |c, g| c.open(g, w, h)).unwrap_or(0) as i32)))
}

// GpuClose(int id)
fn close(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    with(i, (), |c, g| c.close(g, id));
    Ok(None)
}

// GpuClear(int id, int argb) -> bool
fn clear(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (id, argb) = (arg_i32(i, a, 0)? as u32, arg_i32(i, a, 1)? as u32);
    yes(with(i, false, |c, g| c.clear(g, id, argb)))
}

// GpuDraw(int id, float[] path, bool evenOdd, float[] xf, float[] paint, int[] colors, int[] image, float[] stroke, float blur, int[] clip, byte[] mask) -> bool
fn draw(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    let path = floats(i, a, 1)?;
    let even_odd = arg_i32(i, a, 2)? != 0;
    let (xf, pf) = (floats(i, a, 3)?, floats(i, a, 4)?);
    let colors = ints(i, a, 5)?.unwrap_or_default();
    let image = ints(i, a, 6)?;
    let st = floats(i, a, 7)?;
    let blur = arg_f64(i, a, 8)? as f32;
    let clip = clip_of(i, a, 9)?;
    let mask = bytes_opt(i, a, 10)?;
    let how = if st.is_empty() { How::Fill { even_odd } } else { How::Stroke(&st) };
    let d = Drawing { path: &path, how, xf: &xf, paint: Paint { pf: &pf, colors: &colors, image: image.as_deref() }, blur, mask: mask.as_deref() };
    yes(with(i, false, |c, g| c.draw(g, id, &d, clip)))
}

// GpuText(int id, int font, string text, float size, float[] place, float[] xf, float[] paint, int[] colors, int[] clip, byte[] mask) -> bool
fn text(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (id, font) = (arg_i32(i, a, 0)? as u32, arg_i32(i, a, 1)?);
    let s = arg_string_or_empty(i, a, 2)?;
    let size = arg_f64(i, a, 3)? as f32;
    let (mut at, m, pf) = (floats(i, a, 4)?, floats(i, a, 5)?, floats(i, a, 6)?);
    let colors = ints(i, a, 7)?.unwrap_or_default();
    let clip = clip_of(i, a, 8)?;
    let mask = bytes_opt(i, a, 9)?;
    if font < 0 || at.len() < 10 {
        return yes(font < 0);
    }
    let m = if m.len() >= 6 { [m[0], m[1], m[2], m[3], m[4], m[5]] } else { [1.0, 0.0, 0.0, 1.0, 0.0, 0.0] };
    // its origin becomes the matrix's
    let (x, y) = (core::mem::take(&mut at[0]), core::mem::take(&mut at[1]));
    let xf = [m[0], m[1], m[2], m[3], m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]];
    let mut what = Hash::new(3);
    what.word(font as u64);
    what.bytes(s.as_bytes());
    what.floats(&[size]);
    what.floats(&at);
    let paint = Paint { pf: &pf, colors: &colors, image: None };
    yes(with(i, false, |c, g| c.text(g, id, what.0, &xf, paint, mask.as_deref(), clip, || crate::drawing::outline(font, &s, size, &at))))
}

// GpuPicture(int id, int[] src, int sw, int sh, float[] rects, float[] xf, float opacity, int quality, int[] clip, byte[] mask) -> bool
fn picture(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    let src = ints(i, a, 1)?.unwrap_or_default();
    let size = (arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
    let r = floats(i, a, 4)?;
    let xf = floats(i, a, 5)?;
    let (opacity, quality) = (arg_f64(i, a, 6)? as f32, arg_i32(i, a, 7)?);
    let clip = clip_of(i, a, 8)?;
    let mask = bytes_opt(i, a, 9)?;
    if r.len() < 8 {
        return yes(false);
    }
    let p = Picture { src: &src, size, from: [r[0], r[1], r[2], r[3]], to: [r[4], r[5], r[6], r[7]], xf: &xf, opacity, quality, mask: mask.as_deref() };
    yes(with(i, false, |c, g| c.picture(g, id, &p, clip)))
}

// GpuLayer(int id, int[] px, float opacity, int[] clip) -> bool
fn layer(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    let px = ints(i, a, 1)?.unwrap_or_default();
    let opacity = arg_f64(i, a, 2)? as f32;
    let clip = clip_of(i, a, 3)?;
    yes(with(i, false, |c, g| c.layer(g, id, &px, opacity, clip)))
}

// GpuRead(int id, int[] px) -> bool
fn read(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    let h = arg_handle(i, a, 1)?;
    if h.is_null() {
        return yes(false);
    }
    let Some(g) = i.host.gpu() else { return yes(false) };
    let done = i.heap.with_mut::<ClrArray, _>(h, |arr| match &mut arr.storage {
        ArrayStorage::I32(v) => STATE.with(|s| s.get_or_insert_with(Compositor::default).read(g, id, v)),
        _ => false,
    });
    yes(done.unwrap_or(false))
}

// GpuFlush(int id) -> bool
fn flush(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    yes(with(i, false, |c, g| c.flush(g, id)))
}

// GpuPresent(int id, int window, int x, int y) -> bool
fn present(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let id = arg_i32(i, a, 0)? as u32;
    let (window, x, y) = (arg_i32(i, a, 1)?, arg_i32(i, a, 2)?, arg_i32(i, a, 3)?);
    yes(with(i, false, |c, g| c.present(g, id, window, x, y)))
}

// GpuCount(int what) -> int: 0 draws, 1 triangles, 2 tiles drawn, 3 tiles
// used again, 4 textures sent, 5 drawings refused, 6 the longest side, 7
// textures kept, 8 bytes in them
fn count(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let what = arg_i32(i, a, 0)?;
    let n = with(i, 0, |c, g| match what {
        0 => c.counts.draws,
        1 => c.counts.triangles,
        2 => c.counts.tiles_drawn,
        3 => c.counts.tiles_reused,
        4 => c.counts.uploads,
        5 => c.counts.refused,
        7 => (c.pages.len() + c.own.len()) as u32,
        8 => (c.pages.iter().map(|p| p.px.len()).sum::<usize>() + c.own.iter().map(|(_, o)| o.px.len()).sum::<usize>()) as u32 * 4,
        _ => g.side(),
    });
    Ok(Some(Value::I32(n as i32)))
}

pub fn register(interp: &mut Interpreter) {
    const NATIVES: &[(&str, rustclr_core::interp::NativeFn)] = &[
        ("GpuName()", name),
        ("GpuOpen(int,int)", open),
        ("GpuClose(int)", close),
        ("GpuClear(int,int)", clear),
        ("GpuDraw(int,float[],bool,float[],float[],int[],int[],float[],float,int[],byte[])", draw),
        ("GpuText(int,int,string,float,float[],float[],float[],int[],int[],byte[])", text),
        ("GpuPicture(int,int[],int,int,float[],float[],float,int,int[],byte[])", picture),
        ("GpuLayer(int,int[],float,int[])", layer),
        ("GpuRead(int,int[])", read),
        ("GpuFlush(int)", flush),
        ("GpuPresent(int,int,int,int)", present),
        ("GpuCount(int)", count),
    ];
    for (sig, f) in NATIVES {
        interp.register_native(format!("SkiaSharp.CanvasPal::{sig}"), *f);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use rustclr_core::gpu::Soft;

    /// A device that gives up after so many calls.
    struct Tired(Soft, i32);
    impl Tired {
        fn more(&mut self) -> bool {
            self.1 -= 1;
            self.1 >= 0
        }
    }
    impl Gpu for Tired {
        fn name(&mut self) -> String {
            "tired".to_string()
        }
        fn side(&self) -> u32 {
            self.0.side()
        }
        fn target(&mut self, w: u32, h: u32) -> Option<u32> {
            self.0.target(w, h)
        }
        fn texture(&mut self, w: u32, h: u32, px: &[u32]) -> Option<u32> {
            assert!(w.is_power_of_two() && h.is_power_of_two() && w.max(h) <= 512);
            if self.more() { self.0.texture(w, h, px) } else { None }
        }
        fn free(&mut self, id: u32) {
            self.0.free(id)
        }
        fn clear(&mut self, target: u32, rgb: u32) -> bool {
            self.more() && self.0.clear(target, rgb)
        }
        fn draw(&mut self, target: u32, texture: Option<u32>, v: &[GpuVertex], i: &[u32]) -> bool {
            self.more() && self.0.draw(target, texture, v, i)
        }
        fn read(&mut self, target: u32, out: &mut [u32]) -> bool {
            self.more() && self.0.read(target, out)
        }
    }

    const ALL: Rect = [0, 0, i32::MAX, i32::MAX];

    fn circle(c: &mut Compositor, g: &mut dyn Gpu, id: u32, x: f32, y: f32, r: f32, argb: u32) -> bool {
        let (pf, colors) = ([0.0, 1.0, 3.0, 0.0, 1.0, 1.0], [argb as i32]);
        let d = Drawing {
            path: &[9.0, 0.0, 0.0, r],
            how: How::Fill { even_odd: false },
            xf: &[1.0, 0.0, 0.0, 1.0, x, y],
            paint: Paint { pf: &pf, colors: &colors, image: None },
            blur: 0.0,
            mask: None,
        };
        c.draw(g, id, &d, ALL)
    }

    /// A frame with small and large shapes, one over the other.
    fn frame(c: &mut Compositor, g: &mut dyn Gpu, id: u32, at: f32) -> Vec<i32> {
        assert!(c.clear(g, id, 0xFF20_3040));
        for k in 0..6 {
            assert!(circle(c, g, id, 20.0 + 14.0 * k as f32 + at, 40.0, 9.0, 0xC0FF_8000 + k));
            assert!(circle(c, g, id, 60.0, 60.0 + at, 30.0 + k as f32, 0x3000_80FF));
        }
        let mut out = vec![0; 160 * 120];
        assert!(c.read(g, id, &mut out));
        out
    }

    #[test]
    fn a_tile_is_drawn_once_wherever_it_goes_in_whatever_colour() {
        let (mut c, mut g) = (Compositor::default(), Soft::new());
        let id = c.open(&mut g, 160, 120).unwrap();
        frame(&mut c, &mut g, id, 0.0);
        let first = c.counts;
        assert_eq!((first.tiles_drawn, first.tiles_reused), (1, 5));
        frame(&mut c, &mut g, id, 5.0);
        assert_eq!((c.counts.tiles_drawn, c.counts.uploads), (1, first.uploads));
        assert_eq!(c.counts.tiles_reused, first.tiles_reused + 6);
        // between two pixels they are other tiles
        frame(&mut c, &mut g, id, 5.5);
        assert_eq!(c.counts.tiles_drawn, 2);
        c.close(&mut g, id);
        assert!(c.own.is_empty() && c.tiles.is_empty());
    }

    #[test]
    fn a_device_that_gives_up_loses_nothing() {
        let (mut c, mut g) = (Compositor::default(), Soft::new());
        let id = c.open(&mut g, 160, 120).unwrap();
        let want = frame(&mut c, &mut g, id, 3.0);
        for calls in 0..12 {
            let (mut c, mut g) = (Compositor::default(), Tired(Soft::new(), calls));
            let id = c.open(&mut g, 160, 120).unwrap();
            assert!(frame(&mut c, &mut g, id, 3.0) == want, "after {calls} calls");
            // and is left alone from then on
            assert!(!c.clear(&mut g, id, 0xFF00_0000), "after {calls} calls");
        }
    }

    #[test]
    fn room_is_made_and_what_a_frame_shows_stays() {
        let (mut c, mut g) = (Compositor::default(), Soft::new());
        let id = c.open(&mut g, 160, 120).unwrap();
        let (mut drawn, mut last) = (0, Vec::new());
        // more small tiles than the pages hold, over several frames
        for turn in 0..60 {
            assert!(c.clear(&mut g, id, 0xFF00_0000));
            for k in 0..40 {
                drawn += 1;
                assert!(circle(&mut c, &mut g, id, k as f32 * 4.0, turn as f32, 14.0 + drawn as f32 / 300.0, 0xFF00_0000 | drawn * 991));
            }
            let mut out = vec![0; 160 * 120];
            assert!(c.read(&mut g, id, &mut out));
            last = out;
        }
        assert!(c.pages.len() == PAGES && c.counts.refused == 0);
        // the last frame, by itself
        let (mut c, mut g) = (Compositor::default(), Soft::new());
        let id = c.open(&mut g, 160, 120).unwrap();
        assert!(c.clear(&mut g, id, 0xFF00_0000));
        drawn -= 40;
        for k in 0..40 {
            drawn += 1;
            assert!(circle(&mut c, &mut g, id, k as f32 * 4.0, 59.0, 14.0 + drawn as f32 / 300.0, 0xFF00_0000 | drawn * 991));
        }
        let mut out = vec![0; 160 * 120];
        assert!(c.read(&mut g, id, &mut out) && out == last);
    }

    #[test]
    fn a_large_picture_is_cut_and_shows_no_seam() {
        let (mut c, mut g) = (Compositor::default(), Tired(Soft::new(), 1000));
        let (w, h) = (700, 600);
        let id = c.open(&mut g, w, h).unwrap();
        let src: Vec<i32> = (0..w * h).map(|k| rustclr_canvas::from_argb(0xFF00_0000 | k * 37)).collect();
        assert!(c.clear(&mut g, id, 0xFF00_0000) && c.layer(&mut g, id, &src, 1.0, ALL));
        let mut out = vec![0; (w * h) as usize];
        assert!(c.read(&mut g, id, &mut out) && out == src);
        assert_eq!(c.counts.uploads, 4);
    }

    #[test]
    fn what_a_layer_shows_is_its_part_only() {
        let (mut c, mut g) = (Compositor::default(), Soft::new());
        let id = c.open(&mut g, 50, 40).unwrap();
        let mut px = vec![0i32; 2000];
        px[10 * 50 + 7] = rustclr_canvas::from_argb(0xFFFF_FFFF);
        px[12 * 50 + 9] = rustclr_canvas::from_argb(0x80FF_0000);
        assert!(!c.layer(&mut g, id, &px, 1.0, ALL), "nothing opaque under it");
        assert!(c.clear(&mut g, id, 0xFF00_00FF) && c.layer(&mut g, id, &px, 1.0, ALL));
        assert_eq!(c.own.iter().map(|(_, o)| (o.w, o.h)).collect::<Vec<_>>(), [(3, 3)]);
        let mut out = vec![0; 2000];
        assert!(c.read(&mut g, id, &mut out));
        assert_eq!(rustclr_canvas::to_argb(out[10 * 50 + 7]), 0xFFFF_FFFF);
        assert_eq!(rustclr_canvas::to_argb(out[12 * 50 + 9]), 0xFF80_007F);
        assert_eq!(rustclr_canvas::to_argb(out[0]), 0xFF00_00FF);
        assert!(c.clear(&mut g, id, 0xFF00_0000) && c.own.is_empty());
    }
}
