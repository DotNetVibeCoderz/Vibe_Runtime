//! Skia's path effects, applied to a command stream before it is filled or
//! stroked: dash, corner, discrete, 1D path, 2D line, 2D path, trim, and
//! their compose/sum combinations.
//!
//! An effect arrives as a float record, nested for compose and sum:
//!
//! | kind | record |
//! | --- | --- |
//! | 1 dash | `1, phase, n, intervals[n]` |
//! | 2 corner | `2, radius` |
//! | 3 discrete | `3, segment, deviation, seed` |
//! | 4 1D path | `4, advance, phase, style (0 translate 1 rotate 2 morph), n, path[n]` |
//! | 5 2D line | `5, width, matrix[6]` |
//! | 6 2D path | `6, matrix[6], n, path[n]` |
//! | 7 trim | `7, start, stop, mode (0 normal 1 inverted)` |
//! | 8 compose | `8, outer, inner` (outer applied to inner's result) |
//! | 9 sum | `9, first, second` (both results together) |
//!
//! Matrices are `sx, ky, kx, sy, tx, ty` (x' = sx x + kx y + tx). Curves
//! are flattened first, so curved outlines come back as short lines.

use crate::pathops::{Contour, contours};
use alloc::vec::Vec;

/// The result of an effect: the new path and how Skia draws it. `None` =
/// with the paint's own style; `Some(w >= 0)` = stroked at `w` (2D line);
/// `Some(FILL)` = filled whatever the paint says (1D/2D path stamps).
pub struct Effected {
    pub cmds: Vec<f32>,
    pub stroke_width: Option<f32>,
}

const TOL: f32 = 0.2;

/// `Effected::stroke_width` value meaning "fill the result".
pub const FILL: f32 = -2.0;

/// Applies the effect record to a path.
pub fn apply(cmds: &[f32], spec: &[f32]) -> Effected {
    let mut at = 0;
    let mut width = None;
    let out = run(cmds, spec, &mut at, &mut width);
    Effected { cmds: out, stroke_width: width }
}

fn get(spec: &[f32], at: &mut usize) -> f32 {
    let v = spec.get(*at).copied().unwrap_or(0.0);
    *at += 1;
    v
}

fn take<'a>(spec: &'a [f32], at: &mut usize) -> &'a [f32] {
    let n = get(spec, at).max(0.0) as usize;
    let s = (*at).min(spec.len());
    let e = (s + n).min(spec.len());
    *at = e;
    &spec[s..e]
}

fn matrix(spec: &[f32], at: &mut usize) -> [f32; 6] {
    let mut m = [0.0; 6];
    for v in &mut m {
        *v = get(spec, at);
    }
    m
}

/// Skips one effect record without applying it.
fn skip(spec: &[f32], at: &mut usize) {
    let kind = get(spec, at) as i32;
    match kind {
        1 => {
            get(spec, at);
            take(spec, at);
        }
        2 => {
            get(spec, at);
        }
        3 => {
            *at += 3;
        }
        4 => {
            *at += 3;
            take(spec, at);
        }
        5 => {
            *at += 7;
        }
        6 => {
            *at += 6;
            take(spec, at);
        }
        7 => {
            *at += 3;
        }
        8 | 9 => {
            skip(spec, at);
            skip(spec, at);
        }
        _ => {}
    }
}

fn run(cmds: &[f32], spec: &[f32], at: &mut usize, width: &mut Option<f32>) -> Vec<f32> {
    let kind = get(spec, at) as i32;
    match kind {
        1 => {
            let phase = get(spec, at);
            let iv = take(spec, at).to_vec();
            dash(&contours(cmds, TOL), &iv, phase)
        }
        2 => corner(&contours(cmds, TOL), get(spec, at)),
        3 => {
            let (seg, dev, seed) = (get(spec, at), get(spec, at), get(spec, at));
            discrete(&contours(cmds, TOL), seg, dev, seed as u32)
        }
        4 => {
            let (adv, phase, style) = (get(spec, at), get(spec, at), get(spec, at) as i32);
            let stamp = take(spec, at).to_vec();
            *width = Some(FILL);
            path1d(&contours(cmds, TOL), &stamp, adv, phase, style)
        }
        5 => {
            let w = get(spec, at);
            let m = matrix(spec, at);
            *width = Some(w);
            line2d(cmds, &m)
        }
        6 => {
            let m = matrix(spec, at);
            let stamp = take(spec, at).to_vec();
            *width = Some(FILL);
            path2d(cmds, &m, &stamp)
        }
        7 => {
            let (s, e, mode) = (get(spec, at), get(spec, at), get(spec, at) as i32);
            trim(&contours(cmds, TOL), s, e, mode == 1)
        }
        8 => {
            // outer(inner(path)): the outer record comes first.
            let outer_at = *at;
            skip(spec, at);
            let inner = run(cmds, spec, at, width);
            let mut o = outer_at;
            run(&inner, spec, &mut o, width)
        }
        9 => {
            let mut a = run(cmds, spec, at, width);
            let b = run(cmds, spec, at, width);
            a.extend_from_slice(&b);
            a
        }
        _ => cmds.to_vec(),
    }
}

fn seg_len(a: (f32, f32), b: (f32, f32)) -> f32 {
    let (dx, dy) = (b.0 - a.0, b.1 - a.1);
    libm::sqrtf(dx * dx + dy * dy)
}

/// The contour's points in drawing order, the first point repeated at the
/// end of a closed one.
fn walk(c: &Contour) -> Vec<(f32, f32)> {
    let mut p = c.pts.clone();
    if c.closed {
        p.push(c.pts[0]);
    }
    p
}

fn length(p: &[(f32, f32)]) -> f32 {
    p.windows(2).map(|w| seg_len(w[0], w[1])).sum()
}

/// The point and unit tangent at distance `d` along a polyline.
fn at_distance(p: &[(f32, f32)], d: f32) -> ((f32, f32), (f32, f32)) {
    let mut acc = 0.0;
    for w in p.windows(2) {
        let l = seg_len(w[0], w[1]);
        if l > 0.0 && acc + l >= d {
            let t = ((d - acc) / l).clamp(0.0, 1.0);
            let tan = ((w[1].0 - w[0].0) / l, (w[1].1 - w[0].1) / l);
            return ((w[0].0 + (w[1].0 - w[0].0) * t, w[0].1 + (w[1].1 - w[0].1) * t), tan);
        }
        acc += l;
    }
    let n = p.len();
    if n >= 2 {
        let l = seg_len(p[n - 2], p[n - 1]).max(1e-6);
        return (p[n - 1], ((p[n - 1].0 - p[n - 2].0) / l, (p[n - 1].1 - p[n - 2].1) / l));
    }
    (p.first().copied().unwrap_or((0.0, 0.0)), (1.0, 0.0))
}

/// The piece of a polyline between distances `s` and `e`.
fn sub(p: &[(f32, f32)], s: f32, e: f32) -> Vec<(f32, f32)> {
    let mut out = Vec::new();
    if e <= s {
        return out;
    }
    let mut acc = 0.0;
    for w in p.windows(2) {
        let l = seg_len(w[0], w[1]);
        let (a, b) = (acc, acc + l);
        if b >= s && a <= e && l > 0.0 {
            let t0 = ((s - a) / l).clamp(0.0, 1.0);
            let t1 = ((e - a) / l).clamp(0.0, 1.0);
            let pt = |t: f32| (w[0].0 + (w[1].0 - w[0].0) * t, w[0].1 + (w[1].1 - w[0].1) * t);
            if out.is_empty() {
                out.push(pt(t0));
            }
            out.push(pt(t1));
        }
        acc = b;
        if acc > e {
            break;
        }
    }
    out
}

fn emit_open(out: &mut Vec<f32>, p: &[(f32, f32)]) {
    if p.len() < 2 {
        return;
    }
    out.extend_from_slice(&[0.0, p[0].0, p[0].1]);
    for q in &p[1..] {
        out.extend_from_slice(&[1.0, q.0, q.1]);
    }
}

fn emit(out: &mut Vec<f32>, p: &[(f32, f32)], closed: bool) {
    emit_open(out, p);
    if closed && p.len() > 2 {
        out.push(4.0);
    }
}

fn dash(cs: &[Contour], iv: &[f32], phase: f32) -> Vec<f32> {
    let mut out = Vec::new();
    let total: f32 = iv.iter().map(|v| v.max(0.0)).sum();
    if iv.len() < 2 || total <= 0.0 {
        for c in cs {
            emit(&mut out, &c.pts, c.closed);
        }
        return out;
    }
    for c in cs {
        let p = walk(c);
        let len = length(&p);
        // start inside the pattern at `phase`
        let mut ph = phase % total;
        if ph < 0.0 {
            ph += total;
        }
        let mut k = 0usize;
        while ph >= iv[k].max(0.0) {
            ph -= iv[k].max(0.0);
            k = (k + 1) % iv.len();
        }
        let mut d = -ph;
        let mut guard = 0;
        while d < len && guard < 1_000_000 {
            let l = iv[k].max(0.0);
            if k % 2 == 0 {
                let piece = sub(&p, d.max(0.0), (d + l).min(len));
                emit_open(&mut out, &piece);
            }
            d += l;
            k = (k + 1) % iv.len();
            guard += 1;
        }
    }
    out
}

fn corner(cs: &[Contour], r: f32) -> Vec<f32> {
    let mut out = Vec::new();
    for c in cs {
        let p = &c.pts;
        let n = p.len();
        if r <= 0.0 || n < 3 {
            emit(&mut out, p, c.closed);
            continue;
        }
        // The point at distance `d` from `from` towards `to`.
        let step = |from: (f32, f32), to: (f32, f32), d: f32| {
            let l = seg_len(from, to).max(1e-6);
            (from.0 + (to.0 - from.0) * d / l, from.1 + (to.1 - from.1) * d / l)
        };
        let rounded = |i: usize| -> bool { c.closed || (i > 0 && i < n - 1) };
        let prev = |i: usize| p[(i + n - 1) % n];
        let next = |i: usize| p[(i + 1) % n];
        // start point
        let start = if rounded(0) { step(p[0], next(0), (seg_len(p[0], next(0)) / 2.0).min(r)) } else { p[0] };
        out.extend_from_slice(&[0.0, start.0, start.1]);
        let last = if c.closed { n } else { n - 1 };
        for i in 1..=last {
            let v = p[i % n];
            if i == last && !c.closed {
                out.extend_from_slice(&[1.0, v.0, v.1]);
                break;
            }
            if !rounded(i % n) {
                out.extend_from_slice(&[1.0, v.0, v.1]);
                continue;
            }
            let a = prev(i % n);
            let b = next(i % n);
            let ra = (seg_len(a, v) / 2.0).min(r);
            let rb = (seg_len(v, b) / 2.0).min(r);
            let pa = step(v, a, ra);
            let pb = step(v, b, rb);
            out.extend_from_slice(&[1.0, pa.0, pa.1, 2.0, v.0, v.1, pb.0, pb.1]);
        }
        if c.closed {
            out.push(4.0);
        }
    }
    out
}

/// Skia's discrete effect: the outline cut into `seg`-long pieces whose
/// joints move by up to `dev` across the path, from a seeded generator.
fn discrete(cs: &[Contour], seg: f32, dev: f32, seed: u32) -> Vec<f32> {
    let mut out = Vec::new();
    for c in cs {
        let p = walk(c);
        let len = length(&p);
        if seg <= 0.0 || len <= 0.0 {
            emit(&mut out, &c.pts, c.closed);
            continue;
        }
        // Skia seeds with the contour length plus the user's seed.
        let mut rnd = (libm::floorf(len) as u32 ^ seed).wrapping_mul(2654435761).max(1);
        let mut next = || {
            rnd ^= rnd << 13;
            rnd ^= rnd >> 17;
            rnd ^= rnd << 5;
            (rnd as f32 / u32::MAX as f32) * 2.0 - 1.0
        };
        let n = libm::ceilf(len / seg).max(1.0) as usize;
        let step = len / n as f32;
        let mut pts = Vec::with_capacity(n + 1);
        for k in 0..=n {
            let (pt, tan) = at_distance(&p, step * k as f32);
            let s = if c.closed && k == n { 0.0 } else { next() * dev };
            pts.push((pt.0 - tan.1 * s, pt.1 + tan.0 * s));
        }
        if c.closed {
            pts.pop();
        }
        emit(&mut out, &pts, c.closed);
    }
    out
}

fn path1d(cs: &[Contour], stamp: &[f32], advance: f32, phase: f32, style: i32) -> Vec<f32> {
    let mut out = Vec::new();
    if advance <= 0.0 {
        return out;
    }
    let shape = contours(stamp, TOL);
    for c in cs {
        let p = walk(c);
        let len = length(&p);
        let mut d = phase % advance;
        if d < 0.0 {
            d += advance;
        }
        let mut guard = 0;
        while d <= len && guard < 100_000 {
            let (pt, tan) = at_distance(&p, d);
            for s in &shape {
                let mapped: Vec<(f32, f32)> = s
                    .pts
                    .iter()
                    .map(|&(x, y)| match style {
                        0 => (pt.0 + x, pt.1 + y),
                        1 => (pt.0 + x * tan.0 - y * tan.1, pt.1 + x * tan.1 + y * tan.0),
                        _ => {
                            // morph: x runs along the path, y across it
                            let (q, t) = at_distance(&p, (d + x).clamp(0.0, len));
                            (q.0 - y * t.1, q.1 + y * t.0)
                        }
                    })
                    .collect();
                emit(&mut out, &mapped, s.closed);
            }
            d += advance;
            guard += 1;
        }
    }
    out
}

fn apply_m(m: &[f32; 6], p: (f32, f32)) -> (f32, f32) {
    (m[0] * p.0 + m[2] * p.1 + m[4], m[1] * p.0 + m[3] * p.1 + m[5])
}

fn invert(m: &[f32; 6]) -> Option<[f32; 6]> {
    let det = m[0] * m[3] - m[1] * m[2];
    if det.abs() < 1e-12 {
        return None;
    }
    let i = 1.0 / det;
    let (a, b, c, d) = (m[3] * i, -m[1] * i, -m[2] * i, m[0] * i);
    Some([a, b, c, d, -(a * m[4] + c * m[5]), -(b * m[4] + d * m[5])])
}

/// The spans of each lattice row (integer y in lattice space) inside the
/// path, as (y, x0, x1) in lattice space.
fn lattice_spans(cmds: &[f32], m: &[f32; 6]) -> Vec<(f32, f32, f32)> {
    let mut spans = Vec::new();
    let Some(inv) = invert(m) else { return spans };
    let cs = contours(cmds, TOL);
    let polys: Vec<Vec<(f32, f32)>> = cs.iter().map(|c| c.pts.iter().map(|&p| apply_m(&inv, p)).collect()).collect();
    let (mut y0, mut y1) = (f32::MAX, f32::MIN);
    for p in &polys {
        for q in p {
            y0 = y0.min(q.1);
            y1 = y1.max(q.1);
        }
    }
    if y0 > y1 || (y1 - y0) > 100_000.0 {
        return spans;
    }
    let mut y = libm::ceilf(y0);
    while y <= y1 {
        // crossings with winding
        let mut xs: Vec<(f32, i32)> = Vec::new();
        for p in &polys {
            let n = p.len();
            for k in 0..n {
                let (a, b) = (p[k], p[(k + 1) % n]);
                if (a.1 <= y && b.1 > y) || (b.1 <= y && a.1 > y) {
                    let t = (y - a.1) / (b.1 - a.1);
                    xs.push((a.0 + (b.0 - a.0) * t, if b.1 > a.1 { 1 } else { -1 }));
                }
            }
        }
        xs.sort_by(|a, b| a.0.partial_cmp(&b.0).unwrap_or(core::cmp::Ordering::Equal));
        let mut w = 0;
        let mut start = 0.0;
        for (x, d) in xs {
            let was = w != 0;
            w += d;
            if !was && w != 0 {
                start = x;
            } else if was && w == 0 && x > start {
                spans.push((y, start, x));
            }
        }
        y += 1.0;
    }
    spans
}

fn line2d(cmds: &[f32], m: &[f32; 6]) -> Vec<f32> {
    let mut out = Vec::new();
    for (y, x0, x1) in lattice_spans(cmds, m) {
        let a = apply_m(m, (x0, y));
        let b = apply_m(m, (x1, y));
        out.extend_from_slice(&[0.0, a.0, a.1, 1.0, b.0, b.1]);
    }
    out
}

fn path2d(cmds: &[f32], m: &[f32; 6], stamp: &[f32]) -> Vec<f32> {
    let mut out = Vec::new();
    let shape = contours(stamp, TOL);
    let mut count = 0;
    for (y, x0, x1) in lattice_spans(cmds, m) {
        let mut x = libm::ceilf(x0);
        while x <= x1 && count < 200_000 {
            let o = apply_m(m, (x, y));
            for s in &shape {
                let pts: Vec<(f32, f32)> = s.pts.iter().map(|&(px, py)| (o.0 + px, o.1 + py)).collect();
                emit(&mut out, &pts, s.closed);
            }
            x += 1.0;
            count += 1;
        }
    }
    out
}

/// Keeps the part of the path between `s` and `e` (fractions of its whole
/// length, over every contour), or everything else when inverted.
fn trim(cs: &[Contour], s: f32, e: f32, inverted: bool) -> Vec<f32> {
    let walks: Vec<Vec<(f32, f32)>> = cs.iter().map(walk).collect();
    let lens: Vec<f32> = walks.iter().map(|w| length(w)).collect();
    let total: f32 = lens.iter().sum();
    let mut out = Vec::new();
    if total <= 0.0 {
        return out;
    }
    let (s, e) = (s.clamp(0.0, 1.0) * total, e.clamp(0.0, 1.0) * total);
    let ranges: Vec<(f32, f32)> = if !inverted { alloc::vec![(s, e)] } else { alloc::vec![(0.0, s), (e, total)] };
    let mut base = 0.0;
    for (k, w) in walks.iter().enumerate() {
        let l = lens[k];
        for &(a, b) in &ranges {
            let (a, b) = ((a - base).max(0.0), (b - base).min(l));
            if b > a {
                emit_open(&mut out, &sub(w, a, b));
            }
        }
        base += l;
    }
    out
}

#[cfg(all(test, feature = "std"))]
mod tests {
    use super::*;

    #[test]
    fn dash_and_trim() {
        let line = [0.0, 0.0, 0.0, 1.0, 100.0, 0.0];
        let d = apply(&line, &[1.0, 0.0, 2.0, 10.0, 10.0]);
        let moves = d.cmds.iter().filter(|&&v| v == 0.0).count();
        assert!(moves >= 5);
        let t = apply(&line, &[7.0, 0.25, 0.75, 0.0]);
        let c = contours(&t.cmds, 0.1);
        assert_eq!(c.len(), 1);
        assert!((length(&c[0].pts) - 50.0).abs() < 0.01);
        let inv = apply(&line, &[7.0, 0.25, 0.75, 1.0]);
        assert_eq!(contours(&inv.cmds, 0.1).len(), 2);
    }

    #[test]
    fn corner_rounds_a_square() {
        let sq = [7.0, 0.0, 0.0, 10.0, 10.0];
        let r = apply(&sq, &[2.0, 3.0]);
        let p = crate::geom::build(&r.cmds).unwrap();
        assert!(!crate::geom::contains(&p, 0.3, 0.3, false));
        assert!(crate::geom::contains(&p, 5.0, 5.0, false));
    }

    #[test]
    fn lattices_and_compose() {
        let sq = [7.0, 0.0, 0.0, 10.0, 10.0];
        let l = apply(&sq, &[5.0, 1.0, 2.0, 0.0, 0.0, 2.0, 0.0, 0.0]);
        assert_eq!(l.stroke_width, Some(1.0));
        assert!(l.cmds.iter().filter(|&&v| v == 0.0).count() >= 5);
        let dot = [9.0, 0.0, 0.0, 0.5];
        let mut spec = alloc::vec![6.0, 5.0, 0.0, 0.0, 5.0, 0.0, 0.0, dot.len() as f32];
        spec.extend_from_slice(&dot);
        let p = apply(&sq, &spec);
        assert!(contours(&p.cmds, 0.1).len() >= 4);
        // compose: trim the corner-rounded square
        let c = apply(&sq, &[8.0, 7.0, 0.0, 0.5, 0.0, 2.0, 2.0]);
        assert!(!c.cmds.is_empty());
        let s = apply(&sq, &[9.0, 7.0, 0.0, 0.5, 0.0, 7.0, 0.5, 1.0, 0.0]);
        assert_eq!(contours(&s.cmds, 0.1).len(), 2);
    }
}
