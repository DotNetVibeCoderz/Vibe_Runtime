//! The 2D raster engine behind RustBCL's `System.Drawing` and `SkiaSharp`.
//!
//! The pixels live in a managed `int[]` (one element per pixel), so the
//! garbage collector owns them and nothing here needs freeing. Each element
//! holds tiny-skia's premultiplied RGBA bytes, read as a little-endian
//! `i32`: `A << 24 | B << 16 | G << 8 | R` (premultiplied). [`to_argb`] and
//! [`from_argb`] convert to and from the 0xAARRGGBB words the APIs speak.
//!
//! Everything a draw needs arrives as plain arrays (see [`Paint`], the path
//! command stream in [`geom`], the stroke record in [`StrokeIn`]), which is
//! what the managed side can build cheaply.

#![cfg_attr(not(feature = "std"), no_std)]

extern crate alloc;

pub mod codec;
pub mod effects;
pub mod noise;
pub mod pathops;
pub mod pdf;
pub mod sksl;
pub mod geom;
pub mod text;

use alloc::vec::Vec;
pub use tiny_skia;
use tiny_skia::{
    BlendMode, Color, FillRule, FilterQuality, GradientStop, IntSize, LinearGradient, Mask, Paint as SkPaint, Path, Pattern, Pixmap,
    PixmapMut, PixmapPaint, Point, RadialGradient, Rect, Shader, SpreadMode, Stroke, StrokeDash, Transform,
};

/// Premultiplied pixel word -> 0xAARRGGBB (unpremultiplied).
pub fn to_argb(px: i32) -> u32 {
    let p = px as u32;
    let (r, g, b, a) = (p & 0xFF, (p >> 8) & 0xFF, (p >> 16) & 0xFF, p >> 24);
    if a == 0 {
        return 0;
    }
    if a == 255 {
        return 0xFF00_0000 | r << 16 | g << 8 | b;
    }
    let un = |c: u32| ((c * 255 + a / 2) / a).min(255);
    a << 24 | un(r) << 16 | un(g) << 8 | un(b)
}

/// 0xAARRGGBB -> premultiplied pixel word.
pub fn from_argb(argb: u32) -> i32 {
    let (a, r, g, b) = (argb >> 24, (argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF);
    let pm = |c: u32| (c * a + 127) / 255;
    (a << 24 | pm(b) << 16 | pm(g) << 8 | pm(r)) as i32
}

fn color(argb: i32) -> Color {
    let c = argb as u32;
    Color::from_rgba8((c >> 16) as u8, (c >> 8) as u8, c as u8, (c >> 24) as u8)
}

fn bytes_mut(px: &mut [i32]) -> &mut [u8] {
    // SAFETY: i32 -> u8 reinterpretation of an initialised slice; u8 has no
    // alignment requirement and every bit pattern is valid.
    unsafe { core::slice::from_raw_parts_mut(px.as_mut_ptr() as *mut u8, px.len() * 4) }
}

fn bytes(px: &[i32]) -> &[u8] {
    // SAFETY: as above, read-only.
    unsafe { core::slice::from_raw_parts(px.as_ptr() as *const u8, px.len() * 4) }
}

/// The target as a tiny-skia pixmap; `None` when the array is too short.
pub fn target(px: &mut [i32], w: i32, h: i32) -> Option<PixmapMut<'_>> {
    if w <= 0 || h <= 0 || px.len() < (w as usize) * (h as usize) {
        return None;
    }
    let n = (w as usize) * (h as usize);
    PixmapMut::from_bytes(bytes_mut(&mut px[..n]), w as u32, h as u32)
}

/// A 2x3 affine matrix from six floats in GDI+ `Matrix.Elements` order
/// (m11, m12, m21, m22, dx, dy); identity for anything shorter.
pub fn transform(xf: &[f32]) -> Transform {
    if xf.len() < 6 {
        return Transform::identity();
    }
    Transform::from_row(xf[0], xf[1], xf[2], xf[3], xf[4], xf[5])
}

fn blend(i: f32) -> BlendMode {
    use BlendMode::*;
    const MODES: [BlendMode; 29] = [
        Clear, Source, Destination, SourceOver, DestinationOver, SourceIn, DestinationIn, SourceOut, DestinationOut, SourceAtop,
        DestinationAtop, Xor, Plus, Modulate, Screen, Overlay, Darken, Lighten, ColorDodge, ColorBurn, HardLight, SoftLight,
        Difference, Exclusion, Multiply, Hue, Saturation, Color, Luminosity,
    ];
    MODES.get(i as usize).copied().unwrap_or(SourceOver)
}

fn spread(i: f32) -> SpreadMode {
    match i as i32 {
        1 => SpreadMode::Repeat,
        2 => SpreadMode::Reflect,
        _ => SpreadMode::Pad,
    }
}

fn quality(i: f32) -> FilterQuality {
    match i as i32 {
        0 => FilterQuality::Nearest,
        2 => FilterQuality::Bicubic,
        _ => FilterQuality::Bilinear,
    }
}

/// A paint as the managed side sends it.
///
/// `pf` layout: `[kind, antialias, blend, spread, opacity, quality, ...]`
/// then, per kind:
///
/// | kind | after the header (index 6..) |
/// |---|---|
/// | 0 solid | nothing; colour = `colors[0]` |
/// | 1 linear | x0 y0 x1 y1, matrix(6), stop positions... |
/// | 2 radial | cx cy r fx fy, matrix(6), stop positions... (focal = fx, fy) |
/// | 3 sweep | cx cy start end (degrees), matrix(6), stop positions... |
/// | 4 image | iw ih, matrix(6) image space -> user space; pixels = `image` |
/// | 5 hatch | style; `colors[0]` fore, `colors[1]` back |
///
/// Colours are 0xAARRGGBB. Missing stop positions are spread evenly.
pub struct Paint<'a> {
    pub pf: &'a [f32],
    pub colors: &'a [i32],
    pub image: Option<&'a [i32]>,
}

impl Paint<'_> {
    fn at(&self, i: usize) -> f32 {
        self.pf.get(i).copied().unwrap_or(0.0)
    }
    pub fn anti_alias(&self) -> bool {
        self.at(1) != 0.0
    }
    fn matrix(&self, i: usize) -> Transform {
        if self.pf.len() >= i + 6 { transform(&self.pf[i..i + 6]) } else { Transform::identity() }
    }
    fn stops(&self, from: usize) -> Vec<GradientStop> {
        let n = self.colors.len();
        let opacity = self.opacity();
        (0..n)
            .map(|k| {
                let pos = self.pf.get(from + k).copied().unwrap_or(if n > 1 { k as f32 / (n - 1) as f32 } else { 0.0 });
                let mut c = color(self.colors[k]);
                c.apply_opacity(opacity);
                GradientStop::new(pos.clamp(0.0, 1.0), c)
            })
            .collect()
    }
    fn solid_of(&self, k: usize) -> Color {
        let mut c = color(self.colors.get(k).copied().unwrap_or(0));
        c.apply_opacity(self.opacity());
        c
    }
    fn opacity(&self) -> f32 {
        if self.pf.len() > 4 { self.at(4).clamp(0.0, 1.0) } else { 1.0 }
    }

    /// Builds the tiny-skia paint. `scratch` keeps a generated pattern alive;
    /// `device` maps user space to the target (for device-aligned hatches).
    fn build<'s>(&'s self, scratch: &'s mut Option<Pixmap>, device: Transform, size: (u32, u32)) -> Option<SkPaint<'s>> {
        let mut p = SkPaint { anti_alias: self.anti_alias(), blend_mode: blend(self.at(2)), ..SkPaint::default() };
        let kind = self.at(0) as i32;
        p.shader = match kind {
            0 => {
                let mut c = color(self.colors.first().copied().unwrap_or(0xFF00_0000u32 as i32));
                c.apply_opacity(self.opacity());
                Shader::SolidColor(c)
            }
            1 => {
                let stops = self.stops(16);
                if stops.len() == 1 {
                    Shader::SolidColor(self.solid_of(0))
                } else {
                    LinearGradient::new(
                        Point::from_xy(self.at(6), self.at(7)),
                        Point::from_xy(self.at(8), self.at(9)),
                        stops,
                        spread(self.at(3)),
                        self.matrix(10),
                    )?
                }
            }
            2 => {
                let stops = self.stops(17);
                if stops.len() == 1 {
                    Shader::SolidColor(self.solid_of(0))
                } else {
                    RadialGradient::new(
                        Point::from_xy(self.at(9), self.at(10)),
                        Point::from_xy(self.at(6), self.at(7)),
                        self.at(8).max(0.001),
                        stops,
                        spread(self.at(3)),
                        self.matrix(11),
                    )?
                }
            }
            3 => {
                // Sweep: rendered into a device-sized pattern.
                let pm = sweep_pixmap(self, device, size)?;
                *scratch = Some(pm);
                let pm = scratch.as_ref()?;
                Pattern::new(pm.as_ref(), SpreadMode::Pad, FilterQuality::Nearest, 1.0, device.invert().unwrap_or_default())
            }
            4 => {
                let (iw, ih) = (self.at(6) as i32, self.at(7) as i32);
                let img = self.image?;
                if iw <= 0 || ih <= 0 || img.len() < (iw * ih) as usize {
                    return None;
                }
                let size = IntSize::from_wh(iw as u32, ih as u32)?;
                *scratch = Some(Pixmap::from_vec(bytes(&img[..(iw * ih) as usize]).to_vec(), size)?);
                let pm = scratch.as_ref()?;
                Pattern::new(pm.as_ref(), spread(self.at(3)), quality(self.at(5)), self.opacity(), self.matrix(8))
            }
            5 => {
                let pm = hatch_pixmap(self.at(6) as i32, self.colors.first().copied().unwrap_or(-1), self.colors.get(1).copied().unwrap_or(0))?;
                *scratch = Some(pm);
                let pm = scratch.as_ref()?;
                Pattern::new(pm.as_ref(), SpreadMode::Repeat, FilterQuality::Nearest, self.opacity(), device.invert().unwrap_or_default())
            }
            _ => return None,
        };
        Some(p)
    }
}

fn sweep_pixmap(p: &Paint, device: Transform, size: (u32, u32)) -> Option<Pixmap> {
    let (w, h) = size;
    let mut pm = Pixmap::new(w.max(1), h.max(1))?;
    let local = p.matrix(10).post_concat(device);
    let inv = local.invert()?;
    let (cx, cy) = (p.at(6), p.at(7));
    let (start, end) = (p.at(8), if p.at(9) == p.at(8) { p.at(8) + 360.0 } else { p.at(9) });
    let stops: Vec<(f32, [f32; 4])> = {
        let n = p.colors.len().max(1);
        (0..n)
            .map(|k| {
                let c = p.colors.get(k).copied().unwrap_or(0) as u32;
                let pos = p.pf.get(16 + k).copied().unwrap_or(if n > 1 { k as f32 / (n - 1) as f32 } else { 0.0 });
                let a = ((c >> 24) & 0xFF) as f32 / 255.0 * p.opacity();
                (pos, [((c >> 16) & 0xFF) as f32 / 255.0, ((c >> 8) & 0xFF) as f32 / 255.0, (c & 0xFF) as f32 / 255.0, a])
            })
            .collect()
    };
    let data = pm.data_mut();
    for y in 0..h {
        for x in 0..w {
            let mut pt = Point::from_xy(x as f32 + 0.5, y as f32 + 0.5);
            inv.map_points(core::slice::from_mut(&mut pt));
            let mut deg = libm::atan2f(pt.y - cy, pt.x - cx).to_degrees();
            if deg < 0.0 {
                deg += 360.0;
            }
            let mut t = (deg - start) / (end - start);
            t -= libm::floorf(t);
            let c = sample(&stops, t);
            let i = ((y * w + x) * 4) as usize;
            data[i] = (c[0] * c[3] * 255.0 + 0.5) as u8;
            data[i + 1] = (c[1] * c[3] * 255.0 + 0.5) as u8;
            data[i + 2] = (c[2] * c[3] * 255.0 + 0.5) as u8;
            data[i + 3] = (c[3] * 255.0 + 0.5) as u8;
        }
    }
    Some(pm)
}

fn sample(stops: &[(f32, [f32; 4])], t: f32) -> [f32; 4] {
    if stops.is_empty() {
        return [0.0; 4];
    }
    if t <= stops[0].0 {
        return stops[0].1;
    }
    for k in 1..stops.len() {
        let (p0, c0) = stops[k - 1];
        let (p1, c1) = stops[k];
        if t <= p1 {
            let f = if p1 > p0 { (t - p0) / (p1 - p0) } else { 0.0 };
            return [c0[0] + (c1[0] - c0[0]) * f, c0[1] + (c1[1] - c0[1]) * f, c0[2] + (c1[2] - c0[2]) * f, c0[3] + (c1[3] - c0[3]) * f];
        }
    }
    stops[stops.len() - 1].1
}

/// An 8x8 tile of a GDI+ `HatchStyle` (the common ones; others get 50 %).
fn hatch_pixmap(style: i32, fore: i32, back: i32) -> Option<Pixmap> {
    let rows: [u8; 8] = match style {
        0 => [0xFF, 0, 0, 0, 0, 0, 0, 0],                                   // Horizontal
        1 => [0x80; 8],                                                      // Vertical
        2 => [0x80, 0x40, 0x20, 0x10, 0x08, 0x04, 0x02, 0x01],               // ForwardDiagonal
        3 => [0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80],               // BackwardDiagonal
        4 => [0xFF, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80],               // Cross
        5 => [0x81, 0x42, 0x24, 0x18, 0x18, 0x24, 0x42, 0x81],               // DiagonalCross
        6 => [0x80, 0, 0, 0, 0x08, 0, 0, 0],                                 // Percent05
        7 => [0x80, 0, 0x08, 0, 0x80, 0, 0x08, 0],                           // Percent10
        8 => [0x88, 0, 0x22, 0, 0x88, 0, 0x22, 0],                           // Percent20
        9 => [0x88, 0x22, 0x88, 0x22, 0x88, 0x22, 0x88, 0x22],               // Percent25
        10 => [0xAA, 0x44, 0xAA, 0x11, 0xAA, 0x44, 0xAA, 0x11],              // Percent30
        11 => [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55],              // Percent50 (40 too)
        12 => [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55],
        13 => [0xBB, 0x55, 0xEE, 0x55, 0xBB, 0x55, 0xEE, 0x55],              // Percent60
        14 => [0xDD, 0x77, 0xDD, 0x77, 0xDD, 0x77, 0xDD, 0x77],              // Percent70
        15 => [0xFF, 0xDD, 0xFF, 0x77, 0xFF, 0xDD, 0xFF, 0x77],              // Percent75
        16 => [0xFF, 0xF7, 0xFF, 0x7F, 0xFF, 0xF7, 0xFF, 0x7F],              // Percent80
        17 => [0xFF, 0xFF, 0xFF, 0xF7, 0xFF, 0xFF, 0xFF, 0x7F],              // Percent90
        18 => [0x88, 0x44, 0x22, 0x11, 0x88, 0x44, 0x22, 0x11],              // LightDownwardDiagonal
        19 => [0x11, 0x22, 0x44, 0x88, 0x11, 0x22, 0x44, 0x88],              // LightUpwardDiagonal
        20 => [0xCC, 0x66, 0x33, 0x99, 0xCC, 0x66, 0x33, 0x99],              // DarkDownwardDiagonal
        21 => [0x33, 0x66, 0xCC, 0x99, 0x33, 0x66, 0xCC, 0x99],              // DarkUpwardDiagonal
        24 => [0x88; 8],                                                     // LightVertical
        25 => [0xFF, 0, 0xFF, 0, 0xFF, 0, 0xFF, 0],                          // LightHorizontal
        28 => [0xCC; 8],                                                     // DarkVertical
        29 => [0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0, 0],                          // DarkHorizontal
        36 => [0xFF, 0x80, 0x80, 0x80, 0xFF, 0x08, 0x08, 0x08],              // HorizontalBrick
        38 => [0xF0, 0xF0, 0xF0, 0xF0, 0x0F, 0x0F, 0x0F, 0x0F],              // LargeCheckerBoard (approx)
        39 => [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55],              // SmallCheckerBoard (approx)
        44 => [0xFF, 0x80, 0x80, 0x80, 0xFF, 0x80, 0x80, 0x80],              // SmallGrid
        50 => [0xF0, 0xF0, 0xF0, 0xF0, 0x0F, 0x0F, 0x0F, 0x0F],              // LargeCheckerBoard
        _ => [0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55, 0xAA, 0x55],
    };
    let mut pm = Pixmap::new(8, 8)?;
    let (f, b) = (from_argb(fore as u32), from_argb(back as u32));
    let data = pm.data_mut();
    for (y, row) in rows.iter().enumerate() {
        for x in 0..8 {
            let v = if row & (0x80 >> x) != 0 { f } else { b };
            data[(y * 8 + x) * 4..(y * 8 + x) * 4 + 4].copy_from_slice(&v.to_le_bytes());
        }
    }
    Some(pm)
}

/// A clip mask from a managed `byte[]` of one coverage byte per pixel.
fn mask_of(mask: Option<&[u8]>, w: i32, h: i32) -> Option<Mask> {
    let m = mask?;
    let n = (w as usize) * (h as usize);
    if m.len() < n {
        return None;
    }
    Mask::from_vec(m[..n].to_vec(), IntSize::from_wh(w as u32, h as u32)?)
}

/// Fills a path. Returns false when nothing could be drawn (bad arguments).
#[allow(clippy::too_many_arguments)]
pub fn fill(px: &mut [i32], w: i32, h: i32, cmds: &[f32], even_odd: bool, xf: &[f32], paint: &Paint, mask: Option<&[u8]>) -> bool {
    let Some(path) = geom::build(cmds) else { return false };
    fill_built(px, w, h, &path, even_odd, transform(xf), paint, mask)
}

#[allow(clippy::too_many_arguments)]
fn fill_built(px: &mut [i32], w: i32, h: i32, path: &Path, even_odd: bool, t: Transform, paint: &Paint, mask: Option<&[u8]>) -> bool {
    let m = mask_of(mask, w, h);
    let Some(mut pm) = target(px, w, h) else { return false };
    let mut scratch = None;
    let Some(p) = paint.build(&mut scratch, t, (w as u32, h as u32)) else { return false };
    let rule = if even_odd { FillRule::EvenOdd } else { FillRule::Winding };
    pm.fill_path(path, &p, rule, t, m.as_ref());
    true
}

/// A stroke record: `[width, cap, join, miter, dash offset, dash lengths...]`.
/// cap: 0 butt, 1 round, 2 square. join: 0 miter, 1 round, 2 bevel, 3 miter-clip.
/// Width 0 is a one-pixel hairline.
pub struct StrokeIn<'a>(pub &'a [f32]);

impl StrokeIn<'_> {
    pub fn build(&self) -> Stroke {
        let s = self.0;
        let at = |i: usize| s.get(i).copied().unwrap_or(0.0);
        let mut st = Stroke { width: at(0).max(0.0), miter_limit: if at(3) > 0.0 { at(3) } else { 4.0 }, ..Stroke::default() };
        st.line_cap = match at(1) as i32 {
            1 => tiny_skia::LineCap::Round,
            2 => tiny_skia::LineCap::Square,
            _ => tiny_skia::LineCap::Butt,
        };
        st.line_join = match at(2) as i32 {
            1 => tiny_skia::LineJoin::Round,
            2 => tiny_skia::LineJoin::Bevel,
            3 => tiny_skia::LineJoin::MiterClip,
            _ => tiny_skia::LineJoin::Miter,
        };
        if s.len() > 6 {
            let mut d: Vec<f32> = s[5..].iter().map(|v| v.max(0.0)).collect();
            if d.len() % 2 == 1 {
                let copy = d.clone();
                d.extend(copy);
            }
            if d.iter().any(|v| *v > 0.0) {
                st.dash = StrokeDash::new(d, at(4));
            }
        }
        st
    }
}

/// Strokes a path.
#[allow(clippy::too_many_arguments)]
pub fn stroke(px: &mut [i32], w: i32, h: i32, cmds: &[f32], xf: &[f32], paint: &Paint, st: &StrokeIn, mask: Option<&[u8]>) -> bool {
    let Some(path) = geom::build(cmds) else { return false };
    let m = mask_of(mask, w, h);
    let t = transform(xf);
    let Some(mut pm) = target(px, w, h) else { return false };
    let mut scratch = None;
    let Some(p) = paint.build(&mut scratch, t, (w as u32, h as u32)) else { return false };
    pm.stroke_path(&path, &p, &st.build(), t, m.as_ref());
    true
}

/// Fills (or replaces with) one colour, ignoring transform and clip.
pub fn clear(px: &mut [i32], w: i32, h: i32, argb: u32) {
    let v = from_argb(argb);
    let n = ((w.max(0) as usize) * (h.max(0) as usize)).min(px.len());
    px[..n].fill(v);
}

/// Added to the quality of [`draw_image`]: whether edges that fall between
/// pixels are softened. Without either they are when the transform turns or
/// scales the picture.
pub const SMOOTH_EDGES: i32 = 16;
pub const HARD_EDGES: i32 = 32;

/// Draws `src` (premultiplied, sw x sh) from the source rectangle
/// `s = [x, y, w, h]` into the destination rectangle `d` in user space.
#[allow(clippy::too_many_arguments)]
pub fn draw_image(
    px: &mut [i32],
    w: i32,
    h: i32,
    src: &[i32],
    sw: i32,
    sh: i32,
    s: [f32; 4],
    d: [f32; 4],
    xf: &[f32],
    opacity: f32,
    quality_level: i32,
    blend_mode: i32,
    mask: Option<&[u8]>,
) -> bool {
    if sw <= 0 || sh <= 0 || src.len() < (sw * sh) as usize || s[2] == 0.0 || s[3] == 0.0 || d[2] == 0.0 || d[3] == 0.0 {
        return false;
    }
    let Some(size) = IntSize::from_wh(sw as u32, sh as u32) else { return false };
    let Some(img) = Pixmap::from_vec(bytes(&src[..(sw * sh) as usize]).to_vec(), size) else { return false };
    let m = mask_of(mask, w, h);
    let mut t = transform(xf);
    let mut d = d;
    if t.sx == 1.0 && t.sy == 1.0 && t.kx == 0.0 && t.ky == 0.0 {
        // only moved: the same as drawing it there
        d = [d[0] + t.tx, d[1] + t.ty, d[2], d[3]];
        t = Transform::identity();
    }
    let Some(mut pm) = target(px, w, h) else { return false };
    let (scx, scy) = (d[2] / s[2], d[3] / s[3]);
    // Image space -> user space.
    let local = Transform::from_row(scx, 0.0, 0.0, scy, d[0] - s[0] * scx, d[1] - s[1] * scy);
    let identity_copy = t.is_identity() && scx == 1.0 && scy == 1.0 && local.tx == libm::truncf(local.tx) && local.ty == libm::truncf(local.ty);
    // (draw_pixmap too paints a column too many left of or above the target)
    if identity_copy && local.tx >= 0.0 && local.ty >= 0.0 && s == [0.0, 0.0, sw as f32, sh as f32] && m.is_none() {
        let paint = PixmapPaint { opacity: opacity.clamp(0.0, 1.0), blend_mode: blend(blend_mode as f32), quality: FilterQuality::Nearest };
        pm.draw_pixmap(local.tx as i32, local.ty as i32, img.as_ref(), &paint, Transform::identity(), None);
        return true;
    }
    let q = if scx == 1.0 && scy == 1.0 && t.is_identity() { FilterQuality::Nearest } else { quality((quality_level & 15) as f32) };
    let smooth = match quality_level & (SMOOTH_EDGES | HARD_EDGES) {
        SMOOTH_EDGES => true,
        HARD_EDGES => false,
        _ => !t.is_identity(),
    };
    if !smooth && t.is_identity() {
        let at = |v: f32| libm::floorf(v + 0.5);
        // cut to the target here: tiny-skia rounds negative sides wrongly and
        // paints a column too many
        let (l, r) = (at(d[0]).max(0.0), at(d[0] + d[2]).min(w as f32));
        let (top, bottom) = (at(d[1]).max(0.0), at(d[1] + d[3]).min(h as f32));
        d = [l, top, r - l, bottom - top];
        if d[2] <= 0.0 || d[3] <= 0.0 {
            return true;
        }
    }
    let paint = SkPaint {
        shader: Pattern::new(img.as_ref(), SpreadMode::Pad, q, opacity.clamp(0.0, 1.0), local),
        anti_alias: smooth,
        blend_mode: blend(blend_mode as f32),
        ..SkPaint::default()
    };
    let Some(rect) = Rect::from_xywh(d[0], d[1], d[2], d[3]) else { return false };
    pm.fill_rect(rect, &paint, t, m.as_ref());
    true
}

/// Clip-mask operations (GDI+ `CombineMode` order).
#[derive(Clone, Copy, PartialEq)]
pub enum Combine {
    Replace = 0,
    Intersect = 1,
    Union = 2,
    Xor = 3,
    Exclude = 4,
    Complement = 5,
}

impl Combine {
    pub fn from(i: i32) -> Combine {
        match i {
            1 => Combine::Intersect,
            2 => Combine::Union,
            3 => Combine::Xor,
            4 => Combine::Exclude,
            5 => Combine::Complement,
            _ => Combine::Replace,
        }
    }
}

/// Combines the coverage of a path into a clip mask (`existing`, or "all
/// pixels" when `None`). The result has one byte per pixel.
#[allow(clippy::too_many_arguments)]
pub fn combine_mask(w: i32, h: i32, existing: Option<&[u8]>, cmds: &[f32], even_odd: bool, xf: &[f32], aa: bool, op: Combine) -> Vec<u8> {
    let n = (w.max(0) as usize) * (h.max(0) as usize);
    let mut shape = alloc::vec![0u8; n];
    if let (Some(path), Some(mut m)) = (geom::build(cmds), Mask::new(w.max(1) as u32, h.max(1) as u32)) {
        m.fill_path(&path, if even_odd { FillRule::EvenOdd } else { FillRule::Winding }, aa, transform(xf));
        shape.copy_from_slice(&m.data()[..n]);
    }
    let base: Vec<u8> = match existing {
        Some(e) if e.len() >= n => e[..n].to_vec(),
        _ => alloc::vec![255u8; n],
    };
    let mul = |a: u8, b: u8| ((a as u32 * b as u32 + 127) / 255) as u8;
    match op {
        Combine::Replace => shape,
        Combine::Intersect => base.iter().zip(&shape).map(|(a, b)| mul(*a, *b)).collect(),
        Combine::Union => base.iter().zip(&shape).map(|(a, b)| (*a as u32 + *b as u32 - mul(*a, *b) as u32).min(255) as u8).collect(),
        Combine::Xor => base.iter().zip(&shape).map(|(a, b)| (*a as i32 + *b as i32 - 2 * mul(*a, *b) as i32).clamp(0, 255) as u8).collect(),
        Combine::Exclude => base.iter().zip(&shape).map(|(a, b)| mul(*a, 255 - *b)).collect(),
        Combine::Complement => base.iter().zip(&shape).map(|(a, b)| mul(255 - *a, *b)).collect(),
    }
}

/// Fills or strokes a laid-out text block. `stroke` = None fills.
#[allow(clippy::too_many_arguments)]
pub fn draw_text(
    px: &mut [i32],
    w: i32,
    h: i32,
    store: &mut text::FontStore,
    font: usize,
    lay: &text::Layout,
    at: &text::Placement,
    xf: &[f32],
    paint: &Paint,
    st: Option<&StrokeIn>,
    mask: Option<&[u8]>,
) -> bool {
    let (path, bold) = text::layout_path(store, font, lay, at);
    let Some(path) = path else { return true };
    let t = transform(xf);
    match st {
        None => {
            if !fill_built(px, w, h, &path, false, t, paint, mask) {
                return false;
            }
            if bold > 0.0 {
                let s = [bold, 0.0, 1.0, 4.0];
                return stroke_built(px, w, h, &path, t, paint, &StrokeIn(&s), mask);
            }
            true
        }
        Some(s) => stroke_built(px, w, h, &path, t, paint, s, mask),
    }
}

#[allow(clippy::too_many_arguments)]
fn stroke_built(px: &mut [i32], w: i32, h: i32, path: &Path, t: Transform, paint: &Paint, st: &StrokeIn, mask: Option<&[u8]>) -> bool {
    let m = mask_of(mask, w, h);
    let Some(mut pm) = target(px, w, h) else { return false };
    let mut scratch = None;
    let Some(p) = paint.build(&mut scratch, t, (w as u32, h as u32)) else { return false };
    pm.stroke_path(path, &p, &st.build(), t, m.as_ref());
    true
}

/// The outline of a stroked path, as a command stream (GDI+ `Widen`, Skia
/// `GetFillPath`).
pub fn widen(cmds: &[f32], st: &StrokeIn, xf: &[f32]) -> Vec<f32> {
    let Some(path) = geom::build(cmds) else { return Vec::new() };
    let t = transform(xf);
    let Some(path) = path.transform(t) else { return Vec::new() };
    match path.stroke(&st.build(), 1.0) {
        Some(p) => geom::to_commands(&p),
        None => Vec::new(),
    }
}

/// A command stream mapped through a matrix.
pub fn transform_commands(cmds: &[f32], xf: &[f32]) -> Vec<f32> {
    match geom::build(cmds).and_then(|p| p.transform(transform(xf))) {
        Some(p) => geom::to_commands(&p),
        None => Vec::new(),
    }
}

/// Copies a rectangle between two pixel arrays (no blending), clipped to both.
#[allow(clippy::too_many_arguments)]
pub fn copy_rect(src: &[i32], sw: i32, sh: i32, dst: &mut [i32], dw: i32, dh: i32, sx: i32, sy: i32, w: i32, h: i32, dx: i32, dy: i32) {
    for row in 0..h {
        let (ys, yd) = (sy + row, dy + row);
        if ys < 0 || ys >= sh || yd < 0 || yd >= dh {
            continue;
        }
        let x0 = 0.max(-sx).max(-dx);
        let x1 = w.min(sw - sx).min(dw - dx);
        if x1 <= x0 {
            continue;
        }
        let s = (ys * sw + sx + x0) as usize;
        let d = (yd * dw + dx + x0) as usize;
        let n = (x1 - x0) as usize;
        if s + n <= src.len() && d + n <= dst.len() {
            dst[d..d + n].copy_from_slice(&src[s..s + n]);
        }
    }
}

/// Gaussian-like blur of premultiplied pixels in place (three box passes per
/// axis, the usual sigma -> box-width approximation).
pub fn blur(px: &mut [i32], w: i32, h: i32, sigma_x: f32, sigma_y: f32) {
    let (w, h) = (w.max(0) as usize, h.max(0) as usize);
    if px.len() < w * h || w == 0 || h == 0 {
        return;
    }
    let boxes = |sigma: f32| -> [usize; 3] {
        if sigma <= 0.0 {
            return [0; 3];
        }
        // Box sizes for 3 passes (Ivan Kutskir / W3C filter effects).
        let ideal = libm::sqrtf(12.0 * sigma * sigma / 3.0 + 1.0);
        let mut wl = libm::floorf(ideal) as i32;
        if wl % 2 == 0 {
            wl -= 1;
        }
        let wu = wl + 2;
        let m = libm::roundf((12.0 * sigma * sigma - 3.0 * (wl * wl) as f32 - 12.0 * wl as f32 - 9.0) / (-4.0 * wl as f32 - 4.0)) as i32;
        let mut r = [0usize; 3];
        for (k, slot) in r.iter_mut().enumerate() {
            let size = if (k as i32) < m { wl } else { wu };
            *slot = ((size.max(1) - 1) / 2) as usize;
        }
        r
    };
    let mut chan: [Vec<u32>; 4] = [Vec::new(), Vec::new(), Vec::new(), Vec::new()];
    for (c, v) in chan.iter_mut().enumerate() {
        *v = px[..w * h].iter().map(|p| ((*p as u32) >> (c * 8)) & 0xFF).collect();
    }
    let mut tmp = alloc::vec![0u32; w.max(h)];
    for r in boxes(sigma_x) {
        if r == 0 {
            continue;
        }
        for v in chan.iter_mut() {
            for y in 0..h {
                box_line(&mut v[y * w..y * w + w], 1, r, &mut tmp);
            }
        }
    }
    for r in boxes(sigma_y) {
        if r == 0 {
            continue;
        }
        for v in chan.iter_mut() {
            let mut col = alloc::vec![0u32; h];
            for x in 0..w {
                for y in 0..h {
                    col[y] = v[y * w + x];
                }
                box_line(&mut col, 1, r, &mut tmp);
                for y in 0..h {
                    v[y * w + x] = col[y];
                }
            }
        }
    }
    for i in 0..w * h {
        let a = chan[3][i].min(255);
        let cl = |c: u32| c.min(a);
        px[i] = (a << 24 | cl(chan[2][i]) << 16 | cl(chan[1][i]) << 8 | cl(chan[0][i])) as i32;
    }
}

/// One box-blur pass of radius `r` along a line (edges extend with zeros,
/// so a blurred shape fades out rather than smearing the border).
fn box_line(line: &mut [u32], _stride: usize, r: usize, tmp: &mut [u32]) {
    let n = line.len();
    let width = (2 * r + 1) as u32;
    let mut acc: u32 = 0;
    for k in 0..=r.min(n.saturating_sub(1)) {
        acc += line[k];
    }
    for i in 0..n {
        tmp[i] = (acc + width / 2) / width;
        let add = i + r + 1;
        if add < n {
            acc += line[add];
        }
        if i >= r {
            acc -= line[i - r];
        }
    }
    line.copy_from_slice(&tmp[..n]);
}

/// Decodes an image into premultiplied pixels: (width, height, frames).
pub fn decode(data: &[u8]) -> Option<(usize, usize, Vec<(Vec<i32>, u32)>)> {
    let p = codec::decode(data)?;
    let frames = p.frames.into_iter().map(|(px, d)| (px.into_iter().map(from_argb).collect(), d)).collect();
    Some((p.width, p.height, frames))
}

/// Encodes premultiplied pixels: format 1 BMP, 2 PNG, 3 JPEG (quality 1..100).
pub fn encode(px: &[i32], w: i32, h: i32, format: i32, quality: i32) -> Vec<u8> {
    let (w, h) = (w.max(0) as usize, h.max(0) as usize);
    if px.len() < w * h {
        return Vec::new();
    }
    let argb: Vec<u32> = px[..w * h].iter().map(|p| to_argb(*p)).collect();
    match format {
        1 => codec::encode_bmp(w, h, &argb),
        3 => codec::encode_jpeg(w, h, &argb, quality.clamp(1, 100) as u8),
        _ => codec::encode_png(w, h, &argb),
    }
}

#[cfg(all(test, feature = "std"))]
mod tests {
    use super::*;

    fn solid(c: u32, aa: bool) -> ([f32; 6], [i32; 1]) {
        ([0.0, if aa { 1.0 } else { 0.0 }, 3.0, 0.0, 1.0, 1.0], [c as i32])
    }

    #[test]
    fn premultiply_round_trip() {
        for c in [0xFF102030u32, 0x80FF0000, 0x00000000, 0x40336699] {
            let back = to_argb(from_argb(c));
            if c >> 24 == 0 {
                assert_eq!(back, 0);
            } else {
                for s in [16, 8, 0] {
                    let (a, b) = ((c >> s) & 0xFF, (back >> s) & 0xFF);
                    assert!((a as i32 - b as i32).abs() <= 2, "{c:08x} -> {back:08x}");
                }
            }
        }
    }

    #[test]
    fn fill_rect_and_ellipse() {
        let (w, h) = (40, 30);
        let mut px = vec![0i32; (w * h) as usize];
        clear(&mut px, w, h, 0xFFFFFFFF);
        let (pf, col) = solid(0xFFFF0000, false);
        let paint = Paint { pf: &pf, colors: &col, image: None };
        assert!(fill(&mut px, w, h, &[7.0, 5.0, 5.0, 10.0, 10.0], false, &[], &paint, None));
        assert_eq!(to_argb(px[(7 * w + 7) as usize]), 0xFFFF0000);
        assert_eq!(to_argb(px[(20 * w + 20) as usize]), 0xFFFFFFFF);
        // Clip: only the left half of an ellipse.
        let m = combine_mask(w, h, None, &[7.0, 0.0, 0.0, 20.0, 30.0], false, &[], false, Combine::Replace);
        let (pf, col) = solid(0xFF0000FF, true);
        let paint = Paint { pf: &pf, colors: &col, image: None };
        fill(&mut px, w, h, &[5.0, 10.0, 5.0, 25.0, 20.0], false, &[], &paint, Some(&m));
        assert_eq!(to_argb(px[(15 * w + 15) as usize]), 0xFF0000FF);
        assert_eq!(to_argb(px[(15 * w + 25) as usize]), 0xFFFFFFFF);
    }

    #[test]
    fn gradient_stroke_dash_image_codecs() {
        let (w, h) = (64, 16);
        let mut px = vec![0i32; (w * h) as usize];
        // Linear gradient black -> white across.
        let mut pf = vec![1.0, 0.0, 3.0, 0.0, 1.0, 1.0, 0.0, 0.0, 64.0, 0.0];
        pf.extend_from_slice(&[1.0, 0.0, 0.0, 1.0, 0.0, 0.0]);
        let col = [0xFF000000u32 as i32, 0xFFFFFFFFu32 as i32];
        let paint = Paint { pf: &pf, colors: &col, image: None };
        fill(&mut px, w, h, &[7.0, 0.0, 0.0, 64.0, 16.0], false, &[], &paint, None);
        let mid = to_argb(px[(8 * w + 32) as usize]) & 0xFF;
        assert!((100..160).contains(&mid), "{mid}");
        // Dashed red stroke.
        let (spf, scol) = solid(0xFFFF0000, false);
        let paint = Paint { pf: &spf, colors: &scol, image: None };
        stroke(&mut px, w, h, &[0.0, 0.0, 8.5, 1.0, 64.0, 8.5], &[], &paint, &StrokeIn(&[1.0, 0.0, 0.0, 4.0, 0.0, 4.0, 4.0]), None);
        assert_eq!(to_argb(px[(8 * w + 1) as usize]), 0xFFFF0000);
        assert_ne!(to_argb(px[(8 * w + 5) as usize]), 0xFFFF0000);
        // PNG round trip.
        let png = encode(&px, w, h, 2, 0);
        let (dw, dh, frames) = decode(&png).unwrap();
        assert_eq!((dw, dh), (64, 16));
        assert_eq!(to_argb(frames[0].0[(8 * w + 1) as usize]), 0xFFFF0000);
        // BMP round trip keeps alpha.
        let mut a = vec![from_argb(0x80FF0000); 4];
        a[3] = from_argb(0xFF00FF00);
        let (_, _, f) = decode(&encode(&a, 2, 2, 1, 0)).unwrap();
        assert_eq!(to_argb(f[0].0[3]), 0xFF00FF00);
        assert!((to_argb(f[0].0[0]) >> 24) as i32 - 0x80 <= 1);
        // Draw the image scaled 2x.
        let mut big = vec![0i32; 16];
        assert!(draw_image(&mut big, 4, 4, &a, 2, 2, [0.0, 0.0, 2.0, 2.0], [0.0, 0.0, 4.0, 4.0], &[], 1.0, 0, 3, None));
        assert_eq!(to_argb(big[15]), 0xFF00FF00);
        // JPEG encodes and decodes to the same size.
        let j = encode(&px, w, h, 3, 90);
        assert_eq!(decode(&j).unwrap().0, 64);
    }
}
