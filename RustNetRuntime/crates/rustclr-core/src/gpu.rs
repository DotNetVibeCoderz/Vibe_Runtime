//! What a GPU has to do for the runtime ([`crate::host::Host::gpu`]).
//!
//! Only what the simplest 3D interface offers: an opaque colour buffer, a
//! texture that is read at the nearest pixel, and triangles blended over the
//! buffer, one draw at a time. `SkiaSharp` surfaces made with a `GRContext`
//! are drawn with it (rustclr-bcl's `gpu.rs`).
//!
//! [`Soft`] does the same on the CPU. It is the reference the tests compare
//! against, and what finishes a frame when a device gives up in the middle.

#[allow(unused_imports)]
use crate::prelude::*;

/// A corner of a triangle. The place is in clip space (-1..1, y up), the
/// texture place 0..1 from the top left, the colour 0xAARRGGBB with the alpha
/// not multiplied in. A draw with a texture multiplies the two.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct GpuVertex {
    pub x: f32,
    pub y: f32,
    pub u: f32,
    pub v: f32,
    pub argb: u32,
}

/// A device. Identifiers are its own, never 0; `None` and `false` are "it
/// would not", after which nothing it holds for the caller is relied on.
pub trait Gpu {
    fn name(&mut self) -> String;
    /// The longest side of a target or a texture.
    fn side(&self) -> u32;
    /// A colour buffer; its contents are not defined until it is cleared.
    fn target(&mut self, w: u32, h: u32) -> Option<u32>;
    /// 0xAARRGGBB pixels, alpha not multiplied in, top row first. The sides
    /// are powers of two up to 512.
    fn texture(&mut self, w: u32, h: u32, px: &[u32]) -> Option<u32>;
    /// Gives back a target or a texture.
    fn free(&mut self, id: u32);
    fn clear(&mut self, target: u32, rgb: u32) -> bool;
    /// Triangles over what is there: `s * a + d * (1 - a)`.
    fn draw(&mut self, target: u32, texture: Option<u32>, vertices: &[GpuVertex], indices: &[u32]) -> bool;
    /// The picture as 0x00RRGGBB.
    fn read(&mut self, target: u32, out: &mut [u32]) -> bool;
    /// Shows the picture in a window of the system, where there is such a
    /// thing, without it passing through the program.
    fn present(&mut self, target: u32, window: i32, x: i32, y: i32) -> bool {
        let _ = (target, window, x, y);
        false
    }
}

impl core::fmt::Debug for dyn Gpu + Send {
    fn fmt(&self, f: &mut core::fmt::Formatter<'_>) -> core::fmt::Result {
        write!(f, "Gpu({})", self.side())
    }
}

/// The reference device.
#[derive(Default)]
pub struct Soft {
    last: u32,
    held: Vec<(u32, Held)>,
}

struct Held {
    w: u32,
    h: u32,
    px: Vec<u32>,
}

impl Soft {
    pub const fn new() -> Soft {
        Soft { last: 0, held: Vec::new() }
    }
    fn keep(&mut self, w: u32, h: u32, px: Vec<u32>) -> Option<u32> {
        if w == 0 || h == 0 || w > self.side() || h > self.side() || px.len() != (w * h) as usize {
            return None;
        }
        self.last += 1;
        self.held.push((self.last, Held { w, h, px }));
        Some(self.last)
    }
    fn of(&mut self, id: u32) -> Option<&mut Held> {
        self.held.iter_mut().find(|(k, _)| *k == id).map(|(_, h)| h)
    }
}

impl Gpu for Soft {
    fn name(&mut self) -> String {
        "software".to_string()
    }
    fn side(&self) -> u32 {
        4096
    }
    fn target(&mut self, w: u32, h: u32) -> Option<u32> {
        self.keep(w, h, vec![0; (w as usize).saturating_mul(h as usize)])
    }
    fn texture(&mut self, w: u32, h: u32, px: &[u32]) -> Option<u32> {
        self.keep(w, h, px.to_vec())
    }
    fn free(&mut self, id: u32) {
        self.held.retain(|(k, _)| *k != id);
    }
    fn clear(&mut self, target: u32, rgb: u32) -> bool {
        self.of(target).map(|t| t.px.fill(rgb & 0xFF_FFFF)).is_some()
    }
    fn draw(&mut self, target: u32, texture: Option<u32>, vertices: &[GpuVertex], indices: &[u32]) -> bool {
        let Some(at) = self.held.iter().position(|(k, _)| *k == target) else { return false };
        let mut t = self.held.swap_remove(at);
        let tex = texture.map(|id| self.held.iter().find(|(k, _)| *k == id).map(|(_, h)| (h.w, h.h, &h.px[..])));
        let done = match tex {
            Some(None) => false,
            other => triangles(&mut t.1.px, t.1.w, t.1.h, other.flatten(), vertices, indices),
        };
        self.held.push(t);
        done
    }
    fn read(&mut self, target: u32, out: &mut [u32]) -> bool {
        match self.of(target) {
            Some(t) if t.px.len() == out.len() => {
                out.copy_from_slice(&t.px);
                true
            }
            _ => false,
        }
    }
}

/// One [`Soft`] for the whole process: what a host with `std` offers when
/// `RUSTCLR_GPU=software` is set.
#[cfg(feature = "std")]
#[derive(Clone, Copy)]
pub struct Reference;

#[cfg(feature = "std")]
static REFERENCE: std::sync::Mutex<Soft> = std::sync::Mutex::new(Soft::new());

#[cfg(feature = "std")]
impl Reference {
    pub fn asked() -> bool {
        static ASKED: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
        *ASKED.get_or_init(|| std::env::var("RUSTCLR_GPU").is_ok_and(|v| v == "software"))
    }
    fn with<R>(f: impl FnOnce(&mut Soft) -> R) -> R {
        f(&mut REFERENCE.lock().unwrap_or_else(|e| e.into_inner()))
    }
}

#[cfg(feature = "std")]
impl Gpu for Reference {
    fn name(&mut self) -> String {
        Self::with(|g| g.name())
    }
    fn side(&self) -> u32 {
        Self::with(|g| g.side())
    }
    fn target(&mut self, w: u32, h: u32) -> Option<u32> {
        Self::with(|g| g.target(w, h))
    }
    fn texture(&mut self, w: u32, h: u32, px: &[u32]) -> Option<u32> {
        Self::with(|g| g.texture(w, h, px))
    }
    fn free(&mut self, id: u32) {
        Self::with(|g| g.free(id))
    }
    fn clear(&mut self, target: u32, rgb: u32) -> bool {
        Self::with(|g| g.clear(target, rgb))
    }
    fn draw(&mut self, target: u32, texture: Option<u32>, vertices: &[GpuVertex], indices: &[u32]) -> bool {
        Self::with(|g| g.draw(target, texture, vertices, indices))
    }
    fn read(&mut self, target: u32, out: &mut [u32]) -> bool {
        Self::with(|g| g.read(target, out))
    }
}

/// Draws triangles into 0x00RRGGBB pixels, as a GPU does it: corners on a grid
/// of 1/256 pixel, a pixel is drawn when its centre is inside, and one on an
/// edge two triangles share belongs to one of them.
pub fn triangles(px: &mut [u32], w: u32, h: u32, texture: Option<(u32, u32, &[u32])>, v: &[GpuVertex], idx: &[u32]) -> bool {
    if px.len() < (w as usize) * (h as usize) || idx.iter().any(|i| *i as usize >= v.len()) {
        return false;
    }
    let snap = |t: f32| (t * 256.0 + if t < 0.0 { -0.5 } else { 0.5 }) as i64;
    let at = |i: u32| {
        let p = &v[i as usize];
        (snap((p.x + 1.0) * 0.5 * w as f32), snap((1.0 - p.y) * 0.5 * h as f32), *p)
    };
    for t in idx.chunks_exact(3) {
        let (a, mut b, mut c) = (at(t[0]), at(t[1]), at(t[2]));
        let mut area = (b.0 - a.0) * (c.1 - a.1) - (b.1 - a.1) * (c.0 - a.0);
        if area == 0 {
            continue;
        }
        if area < 0 {
            core::mem::swap(&mut b, &mut c);
            area = -area;
        }
        // the side of p -> q a pixel is on; an edge going up or left keeps
        // the pixels exactly on it
        let edge = |p: &(i64, i64, GpuVertex), q: &(i64, i64, GpuVertex)| {
            let (dx, dy) = (q.0 - p.0, q.1 - p.1);
            let keeps = dy < 0 || (dy == 0 && dx > 0);
            (dx, dy, p.0, p.1, if keeps { 0 } else { -1 })
        };
        let edges = [edge(&b, &c), edge(&c, &a), edge(&a, &b)];
        let (x0, x1) = (a.0.min(b.0).min(c.0) >> 8, (a.0.max(b.0).max(c.0) + 255) >> 8);
        let (y0, y1) = (a.1.min(b.1).min(c.1) >> 8, (a.1.max(b.1).max(c.1) + 255) >> 8);
        for y in y0.max(0)..y1.min(h as i64) {
            for x in x0.max(0)..x1.min(w as i64) {
                let (cx, cy) = (x * 256 + 128, y * 256 + 128);
                let side = |e: &(i64, i64, i64, i64, i64)| e.0 * (cy - e.3) - e.1 * (cx - e.2);
                let s = [side(&edges[0]), side(&edges[1]), side(&edges[2])];
                if s[0] + edges[0].4 < 0 || s[1] + edges[1].4 < 0 || s[2] + edges[2].4 < 0 {
                    continue;
                }
                let part = [s[0] as f32 / area as f32, s[1] as f32 / area as f32, s[2] as f32 / area as f32];
                let blend = |f: &dyn Fn(&GpuVertex) -> f32| f(&a.2) * part[0] + f(&b.2) * part[1] + f(&c.2) * part[2];
                let ch = |s: u32| ((blend(&|p| ((p.argb >> s) & 255) as f32) + 0.5) as u32).min(255);
                let src = match texture {
                    Some((tw, th, t)) => {
                        let (u, v) = (blend(&|p| p.u) * tw as f32, blend(&|p| p.v) * th as f32);
                        let (u, v) = ((u.max(0.0) as u32).min(tw - 1), (v.max(0.0) as u32).min(th - 1));
                        let t = t[(v * tw + u) as usize];
                        let by = |s: u32| (((t >> s) & 255) * ch(s) + 127) / 255 << s;
                        by(24) | by(16) | by(8) | by(0)
                    }
                    None => ch(24) << 24 | ch(16) << 16 | ch(8) << 8 | ch(0),
                };
                let d = &mut px[(y as usize) * w as usize + x as usize];
                *d = over(src, *d);
            }
        }
    }
    true
}

/// A colour with its alpha beside it over an opaque one.
fn over(s: u32, d: u32) -> u32 {
    let a = s >> 24;
    if a == 0 {
        return d;
    }
    let ch = |k: u32| ((((s >> k) & 255) * a + ((d >> k) & 255) * (255 - a) + 127) / 255) << k;
    ch(16) | ch(8) | ch(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn at(x: f32, y: f32, argb: u32) -> GpuVertex {
        GpuVertex { x, y, u: (x + 1.0) / 2.0, v: (1.0 - y) / 2.0, argb }
    }

    #[test]
    fn a_shared_edge_is_drawn_once() {
        let mut g = Soft::new();
        let t = g.target(7, 7).unwrap();
        assert!(g.clear(t, 0));
        let c = 0x80FF_FFFF;
        let v = [at(-1.0, 1.0, c), at(1.0, 1.0, c), at(1.0, -1.0, c), at(-1.0, -1.0, c)];
        assert!(g.draw(t, None, &v, &[0, 1, 2, 0, 2, 3]));
        let mut out = [0; 49];
        assert!(g.read(t, &mut out));
        assert!(out.iter().all(|p| *p == 0x80_8080), "{out:x?}");
    }

    #[test]
    fn a_texture_lands_pixel_on_pixel() {
        let mut g = Soft::new();
        let (t, px) = (g.target(5, 3).unwrap(), (0..15).map(|k| 0xFF00_0000 | k * 0x0A_0B0C).collect::<Vec<u32>>());
        let tex = g.texture(5, 3, &px).unwrap();
        let quad = |c| [at(-1.0, 1.0, c), at(1.0, 1.0, c), at(1.0, -1.0, c), at(-1.0, -1.0, c)];
        let v = quad(0xFFFF_FFFF);
        assert!(g.clear(t, 0x12_3456) && g.draw(t, Some(tex), &v, &[0, 1, 2, 0, 2, 3]));
        let mut out = [0; 15];
        assert!(g.read(t, &mut out));
        assert!(out.iter().zip(&px).all(|(a, b)| *a == b & 0xFF_FFFF));
        // times a colour, half of it over black
        assert!(g.clear(t, 0) && g.draw(t, Some(tex), &quad(0x80FF_0000), &[0, 1, 2, 0, 2, 3]) && g.read(t, &mut out));
        assert!(out.iter().zip(&px).all(|(a, b)| *a == ((b >> 16 & 255) * 128 + 127) / 255 << 16));
        g.free(tex);
        assert!(!g.draw(t, Some(tex), &v, &[0, 1, 2]) && !g.draw(t, None, &v, &[0, 1, 9]));
    }
}
