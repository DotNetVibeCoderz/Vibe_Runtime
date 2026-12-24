//! Paths as a flat `f32` command stream, the form both managed libraries
//! (System.Drawing's `GraphicsPath`, SkiaSharp's `SKPath`) hand to the engine.
//!
//! Each command is a verb followed by its operands:
//!
//! | verb | operands | meaning |
//! |---|---|---|
//! | 0 | x y | move to |
//! | 1 | x y | line to |
//! | 2 | x1 y1 x y | quadratic Bezier |
//! | 3 | x1 y1 x2 y2 x y | cubic Bezier |
//! | 4 | | close the figure |
//! | 5 | x y w h | ellipse in a box (its own closed figure) |
//! | 6 | x y w h start sweep connect | arc of the ellipse in a box, angles in degrees clockwise from +x (GDI+/Skia); connect = 1 draws a line from the current point, 0 starts a new figure |
//! | 7 | x y w h | rectangle (closed) |
//! | 8 | x y w h rx ry | rounded rectangle (closed) |
//! | 9 | cx cy r | circle (closed) |
//! | 10 | rx ry rotation large sweep x y | SVG elliptical arc from the current point |
//! | 11 | x1 y1 x2 y2 r | arc tangent to two lines (Skia `ArcTo(p1, p2, r)`) |
//! | 12 | x y w h start sweep | pie: centre, arc, back to the centre (closed) |
//!
//! Angles of arcs on an ellipse are *geometric* (the angle of the point seen
//! from the centre), as in GDI+ and Skia, not the parametric angle.

use alloc::vec::Vec;
pub use tiny_skia::Path;
use tiny_skia::{PathBuilder, PathSegment, Point};

const KAPPA: f32 = 0.552_284_8;

fn sin(x: f32) -> f32 {
    libm::sinf(x)
}
fn cos(x: f32) -> f32 {
    libm::cosf(x)
}

/// Builds a tiny-skia path from a command stream. `None` for an empty path.
pub fn build(cmds: &[f32]) -> Option<Path> {
    let mut pb = PathBuilder::new();
    let mut i = 0;
    let n = cmds.len();
    let at = |i: usize| cmds.get(i).copied().unwrap_or(0.0);
    let mut cur = (0.0f32, 0.0f32);
    let mut start = (0.0f32, 0.0f32);
    let mut open = false;
    while i < n {
        let verb = cmds[i] as i32;
        i += 1;
        match verb {
            0 => {
                let (x, y) = (at(i), at(i + 1));
                i += 2;
                pb.move_to(x, y);
                cur = (x, y);
                start = cur;
                open = true;
            }
            1 => {
                let (x, y) = (at(i), at(i + 1));
                i += 2;
                if !open {
                    pb.move_to(cur.0, cur.1);
                    open = true;
                }
                pb.line_to(x, y);
                cur = (x, y);
            }
            2 => {
                if !open {
                    pb.move_to(cur.0, cur.1);
                    open = true;
                }
                pb.quad_to(at(i), at(i + 1), at(i + 2), at(i + 3));
                cur = (at(i + 2), at(i + 3));
                i += 4;
            }
            3 => {
                if !open {
                    pb.move_to(cur.0, cur.1);
                    open = true;
                }
                pb.cubic_to(at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4), at(i + 5));
                cur = (at(i + 4), at(i + 5));
                i += 6;
            }
            4 => {
                if open {
                    pb.close();
                }
                cur = start;
                open = false;
            }
            5 => {
                let (x, y, w, h) = (at(i), at(i + 1), at(i + 2), at(i + 3));
                i += 4;
                oval(&mut pb, x, y, w, h);
                open = false;
                cur = (x + w, y + h / 2.0);
            }
            6 => {
                let (x, y, w, h, s, sw, connect) = (at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4), at(i + 5), at(i + 6));
                i += 7;
                let end = arc(&mut pb, x, y, w, h, s, sw, connect != 0.0 && open);
                open = true;
                cur = end;
                if connect == 0.0 {
                    start = arc_point(x, y, w, h, s);
                }
            }
            7 => {
                let (x, y, w, h) = (at(i), at(i + 1), at(i + 2), at(i + 3));
                i += 4;
                pb.move_to(x, y);
                pb.line_to(x + w, y);
                pb.line_to(x + w, y + h);
                pb.line_to(x, y + h);
                pb.close();
                open = false;
                cur = (x, y);
            }
            8 => {
                let (x, y, w, h, rx, ry) = (at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4), at(i + 5));
                i += 6;
                round_rect(&mut pb, x, y, w, h, rx, ry);
                open = false;
                cur = (x, y);
            }
            9 => {
                let (cx, cy, r) = (at(i), at(i + 1), at(i + 2));
                i += 3;
                oval(&mut pb, cx - r, cy - r, 2.0 * r, 2.0 * r);
                open = false;
                cur = (cx + r, cy);
            }
            10 => {
                let (rx, ry, rot, large, sweep, x, y) = (at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4), at(i + 5), at(i + 6));
                i += 7;
                if !open {
                    pb.move_to(cur.0, cur.1);
                    open = true;
                }
                svg_arc(&mut pb, cur, rx, ry, rot, large != 0.0, sweep != 0.0, (x, y));
                cur = (x, y);
            }
            11 => {
                let (x1, y1, x2, y2, r) = (at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4));
                i += 5;
                if !open {
                    pb.move_to(cur.0, cur.1);
                    open = true;
                }
                cur = tangent_arc(&mut pb, cur, (x1, y1), (x2, y2), r);
            }
            12 => {
                let (x, y, w, h, s, sw) = (at(i), at(i + 1), at(i + 2), at(i + 3), at(i + 4), at(i + 5));
                i += 6;
                let c = (x + w / 2.0, y + h / 2.0);
                pb.move_to(c.0, c.1);
                arc(&mut pb, x, y, w, h, s, sw, true);
                pb.close();
                open = false;
                cur = c;
            }
            _ => break,
        }
    }
    pb.finish()
}

fn oval(pb: &mut PathBuilder, x: f32, y: f32, w: f32, h: f32) {
    let (rx, ry) = (w / 2.0, h / 2.0);
    let (cx, cy) = (x + rx, y + ry);
    let (ox, oy) = (rx * KAPPA, ry * KAPPA);
    pb.move_to(cx + rx, cy);
    pb.cubic_to(cx + rx, cy + oy, cx + ox, cy + ry, cx, cy + ry);
    pb.cubic_to(cx - ox, cy + ry, cx - rx, cy + oy, cx - rx, cy);
    pb.cubic_to(cx - rx, cy - oy, cx - ox, cy - ry, cx, cy - ry);
    pb.cubic_to(cx + ox, cy - ry, cx + rx, cy - oy, cx + rx, cy);
    pb.close();
}

fn round_rect(pb: &mut PathBuilder, x: f32, y: f32, w: f32, h: f32, rx: f32, ry: f32) {
    let rx = rx.max(0.0).min(w.abs() / 2.0);
    let ry = ry.max(0.0).min(h.abs() / 2.0);
    if rx <= 0.0 || ry <= 0.0 {
        pb.move_to(x, y);
        pb.line_to(x + w, y);
        pb.line_to(x + w, y + h);
        pb.line_to(x, y + h);
        pb.close();
        return;
    }
    let (ox, oy) = (rx * (1.0 - KAPPA), ry * (1.0 - KAPPA));
    pb.move_to(x + rx, y);
    pb.line_to(x + w - rx, y);
    pb.cubic_to(x + w - ox, y, x + w, y + oy, x + w, y + ry);
    pb.line_to(x + w, y + h - ry);
    pb.cubic_to(x + w, y + h - oy, x + w - ox, y + h, x + w - rx, y + h);
    pb.line_to(x + rx, y + h);
    pb.cubic_to(x + ox, y + h, x, y + h - oy, x, y + h - ry);
    pb.line_to(x, y + ry);
    pb.cubic_to(x, y + oy, x + ox, y, x + rx, y);
    pb.close();
}

/// The parametric angle of the point at geometric angle `deg` on an ellipse.
fn parametric(rx: f32, ry: f32, deg: f32) -> f32 {
    let a = deg.to_radians();
    if rx == ry || rx == 0.0 || ry == 0.0 {
        return a;
    }
    // Keep whole turns: atan2 folds into (-pi, pi].
    let turns = libm::floorf((a + core::f32::consts::PI) / core::f32::consts::TAU);
    libm::atan2f(rx * sin(a), ry * cos(a)) + turns * core::f32::consts::TAU
}

fn arc_point(x: f32, y: f32, w: f32, h: f32, deg: f32) -> (f32, f32) {
    let (rx, ry) = (w / 2.0, h / 2.0);
    let t = parametric(rx, ry, deg);
    (x + rx + rx * cos(t), y + ry + ry * sin(t))
}

/// Appends an arc of the ellipse in (x, y, w, h); returns its end point.
#[allow(clippy::too_many_arguments)]
fn arc(pb: &mut PathBuilder, x: f32, y: f32, w: f32, h: f32, start: f32, sweep: f32, connect: bool) -> (f32, f32) {
    let (rx, ry) = (w / 2.0, h / 2.0);
    let (cx, cy) = (x + rx, y + ry);
    let sweep = sweep.clamp(-360.0, 360.0);
    let t0 = parametric(rx, ry, start);
    let t1 = if sweep.abs() >= 360.0 { t0 + sweep.signum() * core::f32::consts::TAU } else { parametric(rx, ry, start + sweep) };
    // Make the parametric sweep go the same way as the geometric one.
    let mut dt = t1 - t0;
    if sweep > 0.0 && dt < 0.0 {
        dt += core::f32::consts::TAU;
    } else if sweep < 0.0 && dt > 0.0 {
        dt -= core::f32::consts::TAU;
    }
    let p0 = (cx + rx * cos(t0), cy + ry * sin(t0));
    if connect {
        pb.line_to(p0.0, p0.1);
    } else {
        pb.move_to(p0.0, p0.1);
    }
    let segs = libm::ceilf(dt.abs() / core::f32::consts::FRAC_PI_2).max(1.0) as i32;
    let step = dt / segs as f32;
    let k = 4.0 / 3.0 * libm::tanf(step / 4.0);
    let mut a = t0;
    let mut end = p0;
    for _ in 0..segs {
        let b = a + step;
        let (ca, sa, cb, sb) = (cos(a), sin(a), cos(b), sin(b));
        let c1 = (cx + rx * (ca - k * sa), cy + ry * (sa + k * ca));
        let c2 = (cx + rx * (cb + k * sb), cy + ry * (sb - k * cb));
        end = (cx + rx * cb, cy + ry * sb);
        pb.cubic_to(c1.0, c1.1, c2.0, c2.1, end.0, end.1);
        a = b;
    }
    end
}

/// SVG's endpoint-parameterised elliptical arc (implementation notes F.6).
#[allow(clippy::too_many_arguments)]
fn svg_arc(pb: &mut PathBuilder, from: (f32, f32), rx: f32, ry: f32, rot_deg: f32, large: bool, sweep: bool, to: (f32, f32)) {
    let (mut rx, mut ry) = (rx.abs(), ry.abs());
    if rx == 0.0 || ry == 0.0 || (from.0 == to.0 && from.1 == to.1) {
        pb.line_to(to.0, to.1);
        return;
    }
    let phi = rot_deg.to_radians();
    let (cp, sp) = (cos(phi), sin(phi));
    let dx = (from.0 - to.0) / 2.0;
    let dy = (from.1 - to.1) / 2.0;
    let x1 = cp * dx + sp * dy;
    let y1 = -sp * dx + cp * dy;
    let lambda = (x1 * x1) / (rx * rx) + (y1 * y1) / (ry * ry);
    if lambda > 1.0 {
        let s = libm::sqrtf(lambda);
        rx *= s;
        ry *= s;
    }
    let num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
    let den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
    let mut coef = if den == 0.0 { 0.0 } else { libm::sqrtf((num / den).max(0.0)) };
    if large == sweep {
        coef = -coef;
    }
    let cx1 = coef * rx * y1 / ry;
    let cy1 = -coef * ry * x1 / rx;
    let cx = cp * cx1 - sp * cy1 + (from.0 + to.0) / 2.0;
    let cy = sp * cx1 + cp * cy1 + (from.1 + to.1) / 2.0;
    let ang = |ux: f32, uy: f32, vx: f32, vy: f32| libm::atan2f(ux * vy - uy * vx, ux * vx + uy * vy);
    let t1 = ang(1.0, 0.0, (x1 - cx1) / rx, (y1 - cy1) / ry);
    let mut dt = ang((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry);
    if !sweep && dt > 0.0 {
        dt -= core::f32::consts::TAU;
    } else if sweep && dt < 0.0 {
        dt += core::f32::consts::TAU;
    }
    let segs = libm::ceilf(dt.abs() / core::f32::consts::FRAC_PI_2).max(1.0) as i32;
    let step = dt / segs as f32;
    let k = 4.0 / 3.0 * libm::tanf(step / 4.0);
    let pt = |t: f32| {
        let (ex, ey) = (rx * cos(t), ry * sin(t));
        (cx + cp * ex - sp * ey, cy + sp * ex + cp * ey)
    };
    let dpt = |t: f32| {
        let (ex, ey) = (-rx * sin(t), ry * cos(t));
        (cp * ex - sp * ey, sp * ex + cp * ey)
    };
    let mut a = t1;
    for s in 0..segs {
        let b = a + step;
        let (p0, p1) = (pt(a), if s == segs - 1 { to } else { pt(b) });
        let (d0, d1) = (dpt(a), dpt(b));
        pb.cubic_to(p0.0 + k * d0.0, p0.1 + k * d0.1, p1.0 - k * d1.0, p1.1 - k * d1.1, p1.0, p1.1);
        a = b;
    }
}

/// Skia/HTML canvas `arcTo(x1, y1, x2, y2, r)`. Returns the new current point.
fn tangent_arc(pb: &mut PathBuilder, p0: (f32, f32), p1: (f32, f32), p2: (f32, f32), r: f32) -> (f32, f32) {
    let (v1x, v1y) = (p0.0 - p1.0, p0.1 - p1.1);
    let (v2x, v2y) = (p2.0 - p1.0, p2.1 - p1.1);
    let l1 = libm::sqrtf(v1x * v1x + v1y * v1y);
    let l2 = libm::sqrtf(v2x * v2x + v2y * v2y);
    let cross = v1x * v2y - v1y * v2x;
    if r <= 0.0 || l1 == 0.0 || l2 == 0.0 || cross.abs() < 1e-6 {
        pb.line_to(p1.0, p1.1);
        return p1;
    }
    let cosang = ((v1x * v2x + v1y * v2y) / (l1 * l2)).clamp(-1.0, 1.0);
    let half = libm::acosf(cosang) / 2.0;
    let d = r / libm::tanf(half);
    let t1 = (p1.0 + v1x / l1 * d, p1.1 + v1y / l1 * d);
    let t2 = (p1.0 + v2x / l2 * d, p1.1 + v2y / l2 * d);
    pb.line_to(t1.0, t1.1);
    // A circle arc from t1 to t2 with radius r: the SVG form does the work.
    let sweep = cross < 0.0;
    svg_arc(pb, t1, r, r, 0.0, false, sweep, t2);
    t2
}

/// The path's outline as polygons (curves flattened to `tol` pixels).
pub fn flatten(path: &Path, tol: f32) -> Vec<Vec<(f32, f32)>> {
    let mut polys: Vec<Vec<(f32, f32)>> = Vec::new();
    let mut cur: Vec<(f32, f32)> = Vec::new();
    let mut last = (0.0f32, 0.0f32);
    let steps = |len: f32| -> i32 { (libm::sqrtf(len / tol.max(0.05)) as i32).clamp(2, 64) };
    for seg in path.segments() {
        match seg {
            PathSegment::MoveTo(p) => {
                if cur.len() > 1 {
                    polys.push(core::mem::take(&mut cur));
                }
                cur.clear();
                cur.push((p.x, p.y));
                last = (p.x, p.y);
            }
            PathSegment::LineTo(p) => {
                cur.push((p.x, p.y));
                last = (p.x, p.y);
            }
            PathSegment::QuadTo(c, p) => {
                let len = dist(last, (c.x, c.y)) + dist((c.x, c.y), (p.x, p.y));
                let n = steps(len);
                for k in 1..=n {
                    let t = k as f32 / n as f32;
                    let u = 1.0 - t;
                    cur.push((u * u * last.0 + 2.0 * u * t * c.x + t * t * p.x, u * u * last.1 + 2.0 * u * t * c.y + t * t * p.y));
                }
                last = (p.x, p.y);
            }
            PathSegment::CubicTo(c1, c2, p) => {
                let len = dist(last, (c1.x, c1.y)) + dist((c1.x, c1.y), (c2.x, c2.y)) + dist((c2.x, c2.y), (p.x, p.y));
                let n = steps(len);
                for k in 1..=n {
                    let t = k as f32 / n as f32;
                    let u = 1.0 - t;
                    let (a, b, c, d) = (u * u * u, 3.0 * u * u * t, 3.0 * u * t * t, t * t * t);
                    cur.push((a * last.0 + b * c1.x + c * c2.x + d * p.x, a * last.1 + b * c1.y + c * c2.y + d * p.y));
                }
                last = (p.x, p.y);
            }
            PathSegment::Close => {
                if let Some(&f) = cur.first() {
                    last = f;
                }
                if cur.len() > 1 {
                    polys.push(core::mem::take(&mut cur));
                }
                cur.push(last);
            }
        }
    }
    if cur.len() > 1 {
        polys.push(cur);
    }
    polys
}

fn dist(a: (f32, f32), b: (f32, f32)) -> f32 {
    let (dx, dy) = (b.0 - a.0, b.1 - a.1);
    libm::sqrtf(dx * dx + dy * dy)
}

/// Whether (x, y) is inside the path under the fill rule.
pub fn contains(path: &Path, x: f32, y: f32, even_odd: bool) -> bool {
    let mut winding = 0i32;
    for poly in flatten(path, 0.25) {
        let n = poly.len();
        for k in 0..n {
            let (a, b) = (poly[k], poly[(k + 1) % n]);
            if a.1 <= y {
                if b.1 > y && (b.0 - a.0) * (y - a.1) - (x - a.0) * (b.1 - a.1) > 0.0 {
                    winding += 1;
                }
            } else if b.1 <= y && (b.0 - a.0) * (y - a.1) - (x - a.0) * (b.1 - a.1) < 0.0 {
                winding -= 1;
            }
        }
    }
    if even_odd { winding & 1 != 0 } else { winding != 0 }
}

/// Tight bounds (curves flattened): x, y, w, h.
pub fn bounds(path: &Path) -> [f32; 4] {
    let (mut x0, mut y0, mut x1, mut y1) = (f32::MAX, f32::MAX, f32::MIN, f32::MIN);
    for poly in flatten(path, 0.1) {
        for (x, y) in poly {
            x0 = x0.min(x);
            y0 = y0.min(y);
            x1 = x1.max(x);
            y1 = y1.max(y);
        }
    }
    if x0 > x1 { [0.0; 4] } else { [x0, y0, x1 - x0, y1 - y0] }
}

/// The path back as a command stream of moves, lines, curves and closes
/// (used after a transform or for a widened outline).
pub fn to_commands(path: &Path) -> Vec<f32> {
    let mut out = Vec::new();
    for seg in path.segments() {
        match seg {
            PathSegment::MoveTo(p) => out.extend_from_slice(&[0.0, p.x, p.y]),
            PathSegment::LineTo(p) => out.extend_from_slice(&[1.0, p.x, p.y]),
            PathSegment::QuadTo(c, p) => out.extend_from_slice(&[2.0, c.x, c.y, p.x, p.y]),
            PathSegment::CubicTo(a, b, p) => out.extend_from_slice(&[3.0, a.x, a.y, b.x, b.y, p.x, p.y]),
            PathSegment::Close => out.push(4.0),
        }
    }
    out
}

/// Flattened outline as a command stream of moves and lines (GDI+
/// `PathPoints` after `Flatten`).
pub fn flattened_commands(path: &Path, tol: f32) -> Vec<f32> {
    let mut out = Vec::new();
    for poly in flatten(path, tol) {
        for (k, (x, y)) in poly.iter().enumerate() {
            out.extend_from_slice(&[if k == 0 { 0.0 } else { 1.0 }, *x, *y]);
        }
    }
    out
}

#[allow(dead_code)]
pub(crate) fn pt(x: f32, y: f32) -> Point {
    Point::from_xy(x, y)
}

#[cfg(all(test, feature = "std"))]
mod tests {
    use super::*;

    #[test]
    fn rect_contains_and_bounds() {
        let p = build(&[7.0, 10.0, 20.0, 30.0, 40.0]).unwrap();
        assert!(contains(&p, 15.0, 25.0, false));
        assert!(!contains(&p, 5.0, 25.0, false));
        let b = bounds(&p);
        assert_eq!(b, [10.0, 20.0, 30.0, 40.0]);
    }

    #[test]
    fn oval_and_arc() {
        let p = build(&[5.0, 0.0, 0.0, 100.0, 50.0]).unwrap();
        assert!(contains(&p, 50.0, 25.0, false));
        assert!(!contains(&p, 2.0, 2.0, false));
        let b = bounds(&p);
        assert!((b[2] - 100.0).abs() < 0.5 && (b[3] - 50.0).abs() < 0.5);
        // A quarter arc from 0 deg to 90 deg ends at the bottom of the ellipse.
        let a = build(&[6.0, 0.0, 0.0, 100.0, 50.0, 0.0, 90.0, 0.0]).unwrap();
        let last = flatten(&a, 0.1).last().unwrap().last().copied().unwrap();
        assert!((last.0 - 50.0).abs() < 0.1 && (last.1 - 50.0).abs() < 0.1, "{last:?}");
        // Geometric angle 45 deg on a 2:1 ellipse is not the parametric one.
        let (x, y) = arc_point(0.0, 0.0, 100.0, 50.0, 45.0);
        assert!(((y - 25.0) / (x - 50.0) - 1.0).abs() < 0.01, "({x}, {y})");
    }

    #[test]
    fn pie_and_svg_arc() {
        let pie = build(&[12.0, 0.0, 0.0, 100.0, 100.0, 0.0, 90.0]).unwrap();
        assert!(contains(&pie, 70.0, 70.0, false));
        assert!(!contains(&pie, 30.0, 70.0, false));
        // Half circle from (0,50) to (100,50) through the bottom (sweep = 0 in y-down).
        let a = build(&[0.0, 0.0, 50.0, 10.0, 50.0, 50.0, 0.0, 0.0, 0.0, 100.0, 50.0, 4.0]).unwrap();
        let b = bounds(&a);
        assert!((b[3] - 50.0).abs() < 0.5, "{b:?}");
    }
}
