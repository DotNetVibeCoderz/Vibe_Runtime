//! Boolean operations on paths (`SKPath.Op`, `Region` intersection/xor/
//! exclude) and the contour walker the path effects use.
//!
//! The operands are flattened to polygons. Every edge of both operands is
//! split where it meets another edge, and each piece is kept when the
//! result's inside differs on its two sides (judged by the winding numbers
//! of both operands at points just left and right of the piece's middle).
//! Kept pieces are turned so the inside lies on their left and chained back
//! into closed contours. The result is a polygon path (curves come back as
//! short lines) whose contours never cross, so either fill rule fills it the
//! same way.

use alloc::collections::BTreeMap;
use alloc::vec::Vec;
use tiny_skia::PathSegment;

/// A flattened contour: its points and whether it was closed.
pub struct Contour {
    pub pts: Vec<(f32, f32)>,
    pub closed: bool,
}

/// The contours of a command stream, curves flattened to `tol` units.
pub fn contours(cmds: &[f32], tol: f32) -> Vec<Contour> {
    let mut out: Vec<Contour> = Vec::new();
    let Some(path) = crate::geom::build(cmds) else { return out };
    let mut cur: Vec<(f32, f32)> = Vec::new();
    let mut last = (0.0f32, 0.0f32);
    let tol = tol.max(0.01);
    let steps = |len: f32| -> i32 { (libm::sqrtf(len / tol) as i32).clamp(1, 128) };
    let flush = |cur: &mut Vec<(f32, f32)>, out: &mut Vec<Contour>, closed: bool| {
        if cur.len() > 1 {
            out.push(Contour { pts: core::mem::take(cur), closed });
        } else {
            cur.clear();
        }
    };
    for seg in path.segments() {
        match seg {
            PathSegment::MoveTo(p) => {
                flush(&mut cur, &mut out, false);
                cur.push((p.x, p.y));
                last = (p.x, p.y);
            }
            PathSegment::LineTo(p) => {
                if cur.is_empty() {
                    cur.push(last);
                }
                cur.push((p.x, p.y));
                last = (p.x, p.y);
            }
            PathSegment::QuadTo(c, p) => {
                if cur.is_empty() {
                    cur.push(last);
                }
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
                if cur.is_empty() {
                    cur.push(last);
                }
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
                // drop a repeated first point
                if cur.len() > 2 && cur.first() == cur.last() {
                    cur.pop();
                }
                flush(&mut cur, &mut out, true);
            }
        }
    }
    flush(&mut cur, &mut out, false);
    out
}

fn dist(a: (f32, f32), b: (f32, f32)) -> f32 {
    let (dx, dy) = (b.0 - a.0, b.1 - a.1);
    libm::sqrtf(dx * dx + dy * dy)
}

/// Polygon contours back to a command stream (every contour closed).
pub fn polygons_to_commands(polys: &[Vec<(f32, f32)>]) -> Vec<f32> {
    let mut out = Vec::new();
    for p in polys {
        if p.len() < 3 {
            continue;
        }
        out.extend_from_slice(&[0.0, p[0].0, p[0].1]);
        for q in &p[1..] {
            out.extend_from_slice(&[1.0, q.0, q.1]);
        }
        out.push(4.0);
    }
    out
}

/// Skia's `SKPathOp` order.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Op {
    Difference,
    Intersect,
    Union,
    Xor,
    ReverseDifference,
}

impl Op {
    pub fn from_i32(v: i32) -> Op {
        match v {
            0 => Op::Difference,
            1 => Op::Intersect,
            2 => Op::Union,
            3 => Op::Xor,
            _ => Op::ReverseDifference,
        }
    }
    fn keep(self, a: bool, b: bool) -> bool {
        match self {
            Op::Difference => a && !b,
            Op::Intersect => a && b,
            Op::Union => a || b,
            Op::Xor => a != b,
            Op::ReverseDifference => b && !a,
        }
    }
}

#[derive(Clone, Copy)]
struct Edge {
    a: (f64, f64),
    b: (f64, f64),
}

/// Every edge of an operand as closed polygons (fills close open contours).
fn edges_of(cs: &[Contour]) -> Vec<Edge> {
    let mut e = Vec::new();
    for c in cs {
        let n = c.pts.len();
        if n < 2 {
            continue;
        }
        for k in 0..n {
            let p = c.pts[k];
            let q = c.pts[(k + 1) % n];
            if p != q {
                e.push(Edge { a: (p.0 as f64, p.1 as f64), b: (q.0 as f64, q.1 as f64) });
            }
        }
    }
    e
}

fn winding(edges: &[Edge], x: f64, y: f64) -> i32 {
    let mut w = 0i32;
    for e in edges {
        let (a, b) = (e.a, e.b);
        if a.1 <= y {
            if b.1 > y && (b.0 - a.0) * (y - a.1) - (x - a.0) * (b.1 - a.1) > 0.0 {
                w += 1;
            }
        } else if b.1 <= y && (b.0 - a.0) * (y - a.1) - (x - a.0) * (b.1 - a.1) < 0.0 {
            w -= 1;
        }
    }
    w
}

/// The boolean combination of two paths (command streams with their fill
/// rules) as a polygon command stream. `tol` is the flattening tolerance.
pub fn op(a: &[f32], a_even_odd: bool, b: &[f32], b_even_odd: bool, op: Op, tol: f32) -> Vec<f32> {
    let ca = contours(a, tol);
    let cb = contours(b, tol);
    let ea = edges_of(&ca);
    let eb = edges_of(&cb);
    // Scale of the job: the snapping grid follows the operands' size.
    let (mut x0, mut y0, mut x1, mut y1) = (f64::MAX, f64::MAX, f64::MIN, f64::MIN);
    for e in ea.iter().chain(eb.iter()) {
        for p in [e.a, e.b] {
            x0 = x0.min(p.0);
            y0 = y0.min(p.1);
            x1 = x1.max(p.0);
            y1 = y1.max(p.1);
        }
    }
    if x0 > x1 {
        return Vec::new();
    }
    let size = (x1 - x0).max(y1 - y0).max(1e-3);
    let grid = size / 1_048_576.0; // 2^-20 of the extent
    let snap = |p: (f64, f64)| -> (f64, f64) { (libm::round(p.0 / grid) * grid, libm::round(p.1 / grid) * grid) };

    // All edges together, split at every crossing and touching point.
    let all: Vec<Edge> = ea.iter().chain(eb.iter()).map(|e| Edge { a: snap(e.a), b: snap(e.b) }).filter(|e| e.a != e.b).collect();
    let mut cuts: Vec<Vec<f64>> = (0..all.len()).map(|_| Vec::new()).collect();
    let mut order: Vec<usize> = (0..all.len()).collect();
    let minx = |e: &Edge| e.a.0.min(e.b.0);
    let maxx = |e: &Edge| e.a.0.max(e.b.0);
    order.sort_by(|&i, &j| minx(&all[i]).partial_cmp(&minx(&all[j])).unwrap_or(core::cmp::Ordering::Equal));
    let eps = grid * 4.0;
    for oi in 0..order.len() {
        let i = order[oi];
        let ei = all[i];
        let hi = maxx(&ei) + eps;
        let (iy0, iy1) = (ei.a.1.min(ei.b.1) - eps, ei.a.1.max(ei.b.1) + eps);
        for &j in &order[oi + 1..] {
            let ej = all[j];
            if minx(&ej) > hi {
                break;
            }
            if ej.a.1.max(ej.b.1) < iy0 || ej.a.1.min(ej.b.1) > iy1 {
                continue;
            }
            let (mut ci, mut cj) = (Vec::new(), Vec::new());
            intersect(&ei, &ej, eps, &mut ci, &mut cj);
            cuts[i].extend_from_slice(&ci);
            cuts[j].extend_from_slice(&cj);
        }
    }

    // Split pieces, deduplicated by their snapped endpoints.
    let mut pieces: BTreeMap<((i64, i64), (i64, i64)), Edge> = BTreeMap::new();
    let key = |p: (f64, f64)| -> (i64, i64) { (libm::round(p.0 / grid) as i64, libm::round(p.1 / grid) as i64) };
    for (k, e) in all.iter().enumerate() {
        let c = &mut cuts[k];
        c.push(0.0);
        c.push(1.0);
        c.sort_by(|x, y| x.partial_cmp(y).unwrap_or(core::cmp::Ordering::Equal));
        let mut prev = e.a;
        for &t in c.iter().skip(1) {
            let p = if t >= 1.0 { e.b } else { snap((e.a.0 + (e.b.0 - e.a.0) * t, e.a.1 + (e.b.1 - e.a.1) * t)) };
            if p != prev {
                let (ka, kb) = (key(prev), key(p));
                let k2 = if ka <= kb { (ka, kb) } else { (kb, ka) };
                pieces.entry(k2).or_insert(Edge { a: prev, b: p });
                prev = p;
            }
        }
    }

    // Keep the pieces that separate the result's inside from its outside.
    let inside = |w: i32, eo: bool| if eo { w & 1 != 0 } else { w != 0 };
    let mut kept: Vec<Edge> = Vec::new();
    for e in pieces.values() {
        let (dx, dy) = (e.b.0 - e.a.0, e.b.1 - e.a.1);
        let len = libm::sqrt(dx * dx + dy * dy);
        if len <= 0.0 {
            continue;
        }
        let (nx, ny) = (-dy / len, dx / len);
        let d = (len * 0.25).min(grid * 64.0).max(grid * 2.0);
        let m = ((e.a.0 + e.b.0) * 0.5, (e.a.1 + e.b.1) * 0.5);
        let l = (m.0 + nx * d, m.1 + ny * d);
        let r = (m.0 - nx * d, m.1 - ny * d);
        let rl = op.keep(inside(winding(&ea, l.0, l.1), a_even_odd), inside(winding(&eb, l.0, l.1), b_even_odd));
        let rr = op.keep(inside(winding(&ea, r.0, r.1), a_even_odd), inside(winding(&eb, r.0, r.1), b_even_odd));
        if rl == rr {
            continue;
        }
        // inside on the left of a -> b
        kept.push(if rl { *e } else { Edge { a: e.b, b: e.a } });
    }
    let polys = chain(&kept, &key);
    let polys: Vec<Vec<(f32, f32)>> = polys.into_iter().map(|p| p.into_iter().map(|(x, y)| (x as f32, y as f32)).collect()).collect();
    polygons_to_commands(&polys)
}

fn intersect(e: &Edge, f: &Edge, eps: f64, ce: &mut Vec<f64>, cf: &mut Vec<f64>) {
    let (p, r) = (e.a, (e.b.0 - e.a.0, e.b.1 - e.a.1));
    let (q, s) = (f.a, (f.b.0 - f.a.0, f.b.1 - f.a.1));
    let rxs = r.0 * s.1 - r.1 * s.0;
    let qp = (q.0 - p.0, q.1 - p.1);
    let rr = r.0 * r.0 + r.1 * r.1;
    let ss = s.0 * s.0 + s.1 * s.1;
    if rr == 0.0 || ss == 0.0 {
        return;
    }
    let lr = libm::sqrt(rr);
    let ls = libm::sqrt(ss);
    // endpoint of one lying on the other (touching or collinear overlap)
    let on = |pt: (f64, f64), a: (f64, f64), d: (f64, f64), dd: f64, ld: f64| -> Option<f64> {
        let t = ((pt.0 - a.0) * d.0 + (pt.1 - a.1) * d.1) / dd;
        if t <= 0.0 || t >= 1.0 {
            return None;
        }
        let cx = a.0 + d.0 * t - pt.0;
        let cy = a.1 + d.1 * t - pt.1;
        if libm::sqrt(cx * cx + cy * cy) <= eps && t * ld > eps && (1.0 - t) * ld > eps { Some(t) } else { None }
    };
    if let Some(t) = on(f.a, p, r, rr, lr) {
        ce.push(t);
    }
    if let Some(t) = on(f.b, p, r, rr, lr) {
        ce.push(t);
    }
    if let Some(t) = on(e.a, q, s, ss, ls) {
        cf.push(t);
    }
    if let Some(t) = on(e.b, q, s, ss, ls) {
        cf.push(t);
    }
    if rxs.abs() <= 1e-12 * lr * ls {
        return; // parallel: only the endpoint cases above
    }
    let t = (qp.0 * s.1 - qp.1 * s.0) / rxs;
    let u = (qp.0 * r.1 - qp.1 * r.0) / rxs;
    let te = eps / lr;
    let tf = eps / ls;
    if t > te && t < 1.0 - te && u > -tf && u < 1.0 + tf {
        ce.push(t);
    }
    if u > tf && u < 1.0 - tf && t > -te && t < 1.0 + te {
        cf.push(u);
    }
}

/// Chains directed edges into closed polygons. At a vertex with several
/// ways on, the one turning most to the right is taken, which keeps
/// separate pieces that touch at a point apart.
fn chain(edges: &[Edge], key: &dyn Fn((f64, f64)) -> (i64, i64)) -> Vec<Vec<(f64, f64)>> {
    let mut from: BTreeMap<(i64, i64), Vec<usize>> = BTreeMap::new();
    for (i, e) in edges.iter().enumerate() {
        from.entry(key(e.a)).or_default().push(i);
    }
    let mut used = alloc::vec![false; edges.len()];
    let mut out = Vec::new();
    for s in 0..edges.len() {
        if used[s] {
            continue;
        }
        let mut poly = alloc::vec![edges[s].a];
        let mut cur = s;
        used[s] = true;
        let start = key(edges[s].a);
        let mut guard = 0;
        loop {
            let e = edges[cur];
            let k = key(e.b);
            if k == start {
                break;
            }
            poly.push(e.b);
            let din = (e.b.0 - e.a.0, e.b.1 - e.a.1);
            let ang_in = libm::atan2(din.1, din.0);
            let mut best: Option<(usize, f64)> = None;
            if let Some(list) = from.get(&k) {
                for &c in list {
                    if used[c] {
                        continue;
                    }
                    let f = edges[c];
                    let dout = (f.b.0 - f.a.0, f.b.1 - f.a.1);
                    // turn from the incoming direction, in (-pi, pi]
                    let mut turn = libm::atan2(dout.1, dout.0) - ang_in;
                    while turn <= -core::f64::consts::PI {
                        turn += 2.0 * core::f64::consts::PI;
                    }
                    while turn > core::f64::consts::PI {
                        turn -= 2.0 * core::f64::consts::PI;
                    }
                    if best.is_none_or(|(_, b)| turn < b) {
                        best = Some((c, turn));
                    }
                }
            }
            let Some((n, _)) = best else { break };
            used[n] = true;
            cur = n;
            guard += 1;
            if guard > edges.len() {
                break;
            }
        }
        if poly.len() >= 3 {
            out.push(simplify(poly));
        }
    }
    out
}

/// Drops points that lie on the line through their neighbours.
fn simplify(p: Vec<(f64, f64)>) -> Vec<(f64, f64)> {
    let n = p.len();
    if n < 4 {
        return p;
    }
    let mut out = Vec::with_capacity(n);
    for i in 0..n {
        let a = p[(i + n - 1) % n];
        let b = p[i];
        let c = p[(i + 1) % n];
        let cross = (b.0 - a.0) * (c.1 - a.1) - (b.1 - a.1) * (c.0 - a.0);
        let l = libm::sqrt((c.0 - a.0) * (c.0 - a.0) + (c.1 - a.1) * (c.1 - a.1));
        if cross.abs() > 1e-9 * l.max(1e-12) * l.max(1e-12) {
            out.push(b);
        }
    }
    if out.len() < 3 { p } else { out }
}

#[cfg(all(test, feature = "std"))]
mod tests {
    use super::*;

    fn area(cmds: &[f32]) -> f32 {
        let mut a = 0.0;
        for c in contours(cmds, 0.1) {
            let n = c.pts.len();
            for k in 0..n {
                let (p, q) = (c.pts[k], c.pts[(k + 1) % n]);
                a += p.0 * q.1 - q.0 * p.1;
            }
        }
        a / 2.0
    }

    #[test]
    fn rectangles() {
        let a = [7.0, 0.0, 0.0, 10.0, 10.0];
        let b = [7.0, 5.0, 5.0, 10.0, 10.0];
        let u = op(&a, false, &b, false, Op::Union, 0.1);
        assert!((area(&u).abs() - 175.0).abs() < 0.01, "{}", area(&u));
        let i = op(&a, false, &b, false, Op::Intersect, 0.1);
        assert!((area(&i).abs() - 25.0).abs() < 0.01);
        let d = op(&a, false, &b, false, Op::Difference, 0.1);
        assert!((area(&d).abs() - 75.0).abs() < 0.01);
        let x = op(&a, false, &b, false, Op::Xor, 0.1);
        // xor: two L shapes, total 150
        assert!((area(&x).abs() - 150.0).abs() < 0.01, "{}", area(&x));
        let r = op(&a, false, &b, false, Op::ReverseDifference, 0.1);
        assert!((area(&r).abs() - 75.0).abs() < 0.01);
    }

    #[test]
    fn hole_and_shared_edge() {
        let outer = [7.0, 0.0, 0.0, 30.0, 30.0];
        let hole = [7.0, 10.0, 10.0, 10.0, 10.0];
        let d = op(&outer, false, &hole, false, Op::Difference, 0.1);
        let p = crate::geom::build(&d).unwrap();
        assert!(crate::geom::contains(&p, 5.0, 5.0, false));
        assert!(!crate::geom::contains(&p, 15.0, 15.0, false));
        assert!(crate::geom::contains(&p, 15.0, 15.0, true) == false);
        // touching along an edge: union is one rectangle
        let l = [7.0, 0.0, 0.0, 10.0, 10.0];
        let r = [7.0, 10.0, 0.0, 10.0, 10.0];
        let u = op(&l, false, &r, false, Op::Union, 0.1);
        assert!((area(&u).abs() - 200.0).abs() < 0.01);
        assert_eq!(contours(&u, 0.1).len(), 1);
    }

    #[test]
    fn circles() {
        let a = [9.0, 0.0, 0.0, 10.0];
        let b = [9.0, 10.0, 0.0, 10.0];
        let i = op(&a, false, &b, false, Op::Intersect, 0.05);
        let p = crate::geom::build(&i).unwrap();
        assert!(crate::geom::contains(&p, 5.0, 0.0, false));
        assert!(!crate::geom::contains(&p, -5.0, 0.0, false));
        // lens area = 2 r^2 acos(d/2r) - d/2 sqrt(4r^2 - d^2) = 122.84
        assert!((area(&i).abs() - 122.84).abs() < 1.0, "{}", area(&i));
    }
}
