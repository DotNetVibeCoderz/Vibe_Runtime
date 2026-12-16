//! Perlin noise as SVG's `feTurbulence` defines it (the algorithm Skia's
//! `SkPerlinNoiseShader` implements): fractal noise and turbulence, any
//! number of octaves, optional stitching to a tile size.

use alloc::vec::Vec;

const BSIZE: usize = 0x100;
const BM: i32 = 0xff;
const PERLIN_N: f32 = 4096.0;

struct Tables {
    lattice: [usize; BSIZE + BSIZE + 2],
    gradient: [[[f32; 2]; BSIZE + BSIZE + 2]; 4],
}

fn random(seed: &mut i32) -> i32 {
    // Park-Miller, as in the SVG reference code
    const RAND_M: i64 = 2147483647;
    const RAND_A: i64 = 16807;
    const RAND_Q: i64 = 127773;
    const RAND_R: i64 = 2836;
    let s = *seed as i64;
    let mut r = RAND_A * (s % RAND_Q) - RAND_R * (s / RAND_Q);
    if r <= 0 {
        r += RAND_M;
    }
    *seed = r as i32;
    r as i32
}

fn init(seed: f32) -> Tables {
    let mut seed = libm::roundf(seed) as i32;
    if seed <= 0 {
        seed = -(seed % 2147483646) + 1;
    }
    if seed > 2147483646 {
        seed = 2147483646;
    }
    let mut t = Tables { lattice: [0; BSIZE + BSIZE + 2], gradient: [[[0.0; 2]; BSIZE + BSIZE + 2]; 4] };
    for k in 0..4 {
        for i in 0..BSIZE {
            t.lattice[i] = i;
            let mut g = [0.0f32; 2];
            for v in &mut g {
                *v = ((random(&mut seed) % (BSIZE as i32 + BSIZE as i32)) - BSIZE as i32) as f32 / BSIZE as f32;
            }
            let s = libm::sqrtf(g[0] * g[0] + g[1] * g[1]);
            if s > 0.0 {
                g[0] /= s;
                g[1] /= s;
            }
            t.gradient[k][i] = g;
        }
    }
    for i in (1..BSIZE).rev() {
        let j = (random(&mut seed) % BSIZE as i32) as usize;
        t.lattice.swap(i, j);
    }
    for i in 0..BSIZE + 2 {
        t.lattice[BSIZE + i] = t.lattice[i];
        for k in 0..4 {
            t.gradient[k][BSIZE + i] = t.gradient[k][i];
        }
    }
    t
}

struct Stitch {
    width: i32,
    height: i32,
    wrap_x: i32,
    wrap_y: i32,
}

fn s_curve(t: f32) -> f32 {
    t * t * (3.0 - 2.0 * t)
}

fn lerp(t: f32, a: f32, b: f32) -> f32 {
    a + t * (b - a)
}

fn noise2(t: &Tables, ch: usize, vx: f32, vy: f32, stitch: &Option<Stitch>) -> f32 {
    let tx = vx + PERLIN_N;
    let mut bx0 = tx as i32;
    let mut bx1 = bx0 + 1;
    let rx0 = tx - (tx as i32) as f32;
    let rx1 = rx0 - 1.0;
    let ty = vy + PERLIN_N;
    let mut by0 = ty as i32;
    let mut by1 = by0 + 1;
    let ry0 = ty - (ty as i32) as f32;
    let ry1 = ry0 - 1.0;
    if let Some(s) = stitch {
        if bx0 >= s.wrap_x {
            bx0 -= s.width;
        }
        if bx1 >= s.wrap_x {
            bx1 -= s.width;
        }
        if by0 >= s.wrap_y {
            by0 -= s.height;
        }
        if by1 >= s.wrap_y {
            by1 -= s.height;
        }
    }
    let (bx0, bx1, by0, by1) = ((bx0 & BM) as usize, (bx1 & BM) as usize, (by0 & BM) as usize, (by1 & BM) as usize);
    let i = t.lattice[bx0];
    let j = t.lattice[bx1];
    let b00 = t.lattice[i + by0];
    let b10 = t.lattice[j + by0];
    let b01 = t.lattice[i + by1];
    let b11 = t.lattice[j + by1];
    let sx = s_curve(rx0);
    let sy = s_curve(ry0);
    let g = &t.gradient[ch];
    let q = g[b00];
    let u = rx0 * q[0] + ry0 * q[1];
    let q = g[b10];
    let v = rx1 * q[0] + ry0 * q[1];
    let a = lerp(sx, u, v);
    let q = g[b01];
    let u = rx0 * q[0] + ry1 * q[1];
    let q = g[b11];
    let v = rx1 * q[0] + ry1 * q[1];
    let b = lerp(sx, u, v);
    lerp(sy, a, b)
}

/// One noise value per channel (R, G, B, A) at a point in shader space.
fn turbulence(t: &Tables, ch: usize, p: (f32, f32), base: (f32, f32), octaves: i32, fractal: bool, tile: Option<(f32, f32, f32, f32)>) -> f32 {
    let (mut fx, mut fy) = base;
    let mut stitch = None;
    if let Some((tx, ty, tw, th)) = tile {
        // adjust the base frequencies so the tile repeats
        if fx != 0.0 {
            let lo = libm::floorf(tw * fx) / tw;
            let hi = libm::ceilf(tw * fx) / tw;
            fx = if lo > 0.0 && fx / lo < hi / fx { lo } else { hi };
        }
        if fy != 0.0 {
            let lo = libm::floorf(th * fy) / th;
            let hi = libm::ceilf(th * fy) / th;
            fy = if lo > 0.0 && fy / lo < hi / fy { lo } else { hi };
        }
        let w = (tw * fx + 0.5) as i32;
        let h = (th * fy + 0.5) as i32;
        stitch = Some(Stitch { width: w, height: h, wrap_x: (tx * fx) as i32 + PERLIN_N as i32 + w, wrap_y: (ty * fy) as i32 + PERLIN_N as i32 + h });
    }
    let mut sum = 0.0;
    let (mut vx, mut vy) = (p.0 * fx, p.1 * fy);
    let mut ratio = 1.0;
    for _ in 0..octaves.max(0) {
        let n = noise2(t, ch, vx, vy, &stitch);
        sum += if fractal { n / ratio } else { libm::fabsf(n) / ratio };
        vx *= 2.0;
        vy *= 2.0;
        ratio *= 2.0;
        if let Some(s) = &mut stitch {
            s.width *= 2;
            s.wrap_x = 2 * s.wrap_x - PERLIN_N as i32;
            s.height *= 2;
            s.wrap_y = 2 * s.wrap_y - PERLIN_N as i32;
        }
    }
    sum
}

/// Fills `out` (premultiplied pixels, `w` x `h`) for the device rectangle
/// starting at (`ox`, `oy`); `inv` maps device points to shader space
/// (`sx, ky, kx, sy, tx, ty`). Tile size 0 = no stitching.
#[allow(clippy::too_many_arguments)]
pub fn render(out: &mut [i32], w: usize, h: usize, ox: f32, oy: f32, inv: &[f32; 6], fractal: bool, base: (f32, f32), octaves: i32, seed: f32, tile: (f32, f32)) {
    let t = init(seed);
    let tile = if tile.0 > 0.0 && tile.1 > 0.0 { Some((0.0, 0.0, tile.0, tile.1)) } else { None };
    for y in 0..h {
        for x in 0..w {
            let dx = ox + x as f32 + 0.5;
            let dy = oy + y as f32 + 0.5;
            let p = (inv[0] * dx + inv[2] * dy + inv[4], inv[1] * dx + inv[3] * dy + inv[5]);
            let mut c = [0.0f32; 4];
            for (ch, v) in c.iter_mut().enumerate() {
                let n = turbulence(&t, ch, p, base, octaves, fractal, tile);
                *v = (if fractal { (n + 1.0) / 2.0 } else { n }).clamp(0.0, 1.0);
            }
            let a = c[3];
            let px = |v: f32| (v * a * 255.0 + 0.5) as u32;
            let word = ((a * 255.0 + 0.5) as u32) << 24 | px(c[2]) << 16 | px(c[1]) << 8 | px(c[0]);
            if let Some(slot) = out.get_mut(y * w + x) {
                *slot = word as i32;
            }
        }
    }
}

/// Convenience for tests and callers without a buffer.
pub fn render_vec(w: usize, h: usize, fractal: bool, base: (f32, f32), octaves: i32, seed: f32) -> Vec<i32> {
    let mut v = alloc::vec![0; w * h];
    render(&mut v, w, h, 0.0, 0.0, &[1.0, 0.0, 0.0, 1.0, 0.0, 0.0], fractal, base, octaves, seed, (0.0, 0.0));
    v
}

#[cfg(all(test, feature = "std"))]
mod tests {
    #[test]
    fn noise_varies() {
        let v = super::render_vec(32, 32, true, (0.05, 0.05), 2, 1.0);
        let first = v[0];
        assert!(v.iter().any(|&p| p != first));
        let t = super::render_vec(8, 8, false, (0.1, 0.1), 3, 7.0);
        assert!(t.iter().any(|&p| p != 0));
        // deterministic
        assert_eq!(super::render_vec(8, 8, true, (0.05, 0.05), 2, 1.0), super::render_vec(8, 8, true, (0.05, 0.05), 2, 1.0));
    }
}
