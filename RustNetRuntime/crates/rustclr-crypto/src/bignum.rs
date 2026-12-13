//! Unsigned big integers, just enough for RSA signature checks and the
//! P-256 curve: comparison, add, subtract, multiply, Knuth's division
//! (algorithm D, TAOCP 4.3.1), modular exponentiation. Little-endian `u32`
//! limbs, normalised (no high zero limbs). Not constant time -- it is used for
//! *verifying* (public data) and for P-256 signing on a host that is not
//! defending against timing attacks; say so where it is exposed.

use alloc::vec;
use alloc::vec::Vec;
use core::cmp::Ordering;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BigUint {
    limbs: Vec<u32>,
}

impl BigUint {
    pub fn zero() -> Self {
        Self { limbs: Vec::new() }
    }

    pub fn from_u32(v: u32) -> Self {
        let mut b = Self { limbs: vec![v] };
        b.trim();
        b
    }

    fn trim(&mut self) {
        while self.limbs.last() == Some(&0) {
            self.limbs.pop();
        }
    }

    pub fn is_zero(&self) -> bool {
        self.limbs.is_empty()
    }

    pub fn from_be_bytes(bytes: &[u8]) -> Self {
        let mut limbs = Vec::with_capacity(bytes.len() / 4 + 1);
        for chunk in bytes.rchunks(4) {
            let mut w = 0u32;
            for b in chunk {
                w = w << 8 | *b as u32;
            }
            limbs.push(w);
        }
        let mut b = Self { limbs };
        b.trim();
        b
    }

    /// Big-endian, left-padded to `len` bytes (`None` if it does not fit).
    pub fn to_be_bytes(&self, len: usize) -> Option<Vec<u8>> {
        let mut out = vec![0u8; len];
        for (i, limb) in self.limbs.iter().enumerate() {
            for j in 0..4 {
                let byte = (limb >> (8 * j)) as u8;
                let at = i * 4 + j;
                if at >= len {
                    if byte != 0 {
                        return None;
                    }
                    continue;
                }
                out[len - 1 - at] = byte;
            }
        }
        Some(out)
    }

    pub fn bits(&self) -> usize {
        match self.limbs.last() {
            None => 0,
            Some(top) => (self.limbs.len() - 1) * 32 + (32 - top.leading_zeros() as usize),
        }
    }

    pub fn bit(&self, n: usize) -> bool {
        self.limbs.get(n / 32).is_some_and(|w| w >> (n % 32) & 1 == 1)
    }

    pub fn add(&self, other: &Self) -> Self {
        let n = self.limbs.len().max(other.limbs.len());
        let mut out = Vec::with_capacity(n + 1);
        let mut carry = 0u64;
        for i in 0..n {
            let s = *self.limbs.get(i).unwrap_or(&0) as u64 + *other.limbs.get(i).unwrap_or(&0) as u64 + carry;
            out.push(s as u32);
            carry = s >> 32;
        }
        out.push(carry as u32);
        let mut b = Self { limbs: out };
        b.trim();
        b
    }

    /// `self - other`; `self` must not be smaller.
    pub fn sub(&self, other: &Self) -> Self {
        debug_assert!(self.cmp(other) != Ordering::Less);
        let mut out = Vec::with_capacity(self.limbs.len());
        let mut borrow = 0i64;
        for i in 0..self.limbs.len() {
            let mut d = self.limbs[i] as i64 - *other.limbs.get(i).unwrap_or(&0) as i64 - borrow;
            borrow = 0;
            if d < 0 {
                d += 1 << 32;
                borrow = 1;
            }
            out.push(d as u32);
        }
        let mut b = Self { limbs: out };
        b.trim();
        b
    }

    pub fn mul(&self, other: &Self) -> Self {
        if self.is_zero() || other.is_zero() {
            return Self::zero();
        }
        let mut out = vec![0u32; self.limbs.len() + other.limbs.len()];
        for (i, a) in self.limbs.iter().enumerate() {
            let mut carry = 0u64;
            for (j, b) in other.limbs.iter().enumerate() {
                let t = *a as u64 * *b as u64 + out[i + j] as u64 + carry;
                out[i + j] = t as u32;
                carry = t >> 32;
            }
            out[i + other.limbs.len()] = carry as u32;
        }
        let mut b = Self { limbs: out };
        b.trim();
        b
    }

    /// `(self / d, self % d)`; `d` must not be zero.
    pub fn divrem(&self, d: &Self) -> (Self, Self) {
        assert!(!d.is_zero(), "division by zero");
        if self.cmp(d) == Ordering::Less {
            return (Self::zero(), self.clone());
        }
        if d.limbs.len() == 1 {
            let dv = d.limbs[0] as u64;
            let mut q = vec![0u32; self.limbs.len()];
            let mut r = 0u64;
            for i in (0..self.limbs.len()).rev() {
                let cur = r << 32 | self.limbs[i] as u64;
                q[i] = (cur / dv) as u32;
                r = cur % dv;
            }
            let mut q = Self { limbs: q };
            q.trim();
            return (q, Self::from_u32(r as u32));
        }
        // Knuth D: normalise so the divisor's top limb has its high bit set.
        let s = d.limbs.last().unwrap().leading_zeros();
        let v = shl_limbs(&d.limbs, s);
        let mut u = shl_limbs(&self.limbs, s);
        u.push(0);
        if u.len() < self.limbs.len() + 1 {
            u.resize(self.limbs.len() + 1, 0);
        }
        let n = v.len();
        let m = u.len() - n - 1;
        let mut q = vec![0u32; m + 1];
        let b: u64 = 1 << 32;
        for j in (0..=m).rev() {
            let num = (u[j + n] as u64) << 32 | u[j + n - 1] as u64;
            let mut qhat = num / v[n - 1] as u64;
            let mut rhat = num % v[n - 1] as u64;
            while qhat >= b || qhat * v[n - 2] as u64 > (rhat << 32 | u[j + n - 2] as u64) {
                qhat -= 1;
                rhat += v[n - 1] as u64;
                if rhat >= b {
                    break;
                }
            }
            // u[j..j+n+1] -= qhat * v
            let mut borrow = 0i64;
            let mut carry = 0u64;
            for i in 0..n {
                let p = qhat * v[i] as u64 + carry;
                carry = p >> 32;
                let t = u[i + j] as i64 - borrow - (p & 0xFFFF_FFFF) as i64;
                u[i + j] = t as u32;
                borrow = if t < 0 { 1 } else { 0 };
            }
            let t = u[j + n] as i64 - borrow - carry as i64;
            u[j + n] = t as u32;
            if t < 0 {
                // qhat was one too large: add v back
                qhat -= 1;
                let mut c = 0u64;
                for i in 0..n {
                    let s2 = u[i + j] as u64 + v[i] as u64 + c;
                    u[i + j] = s2 as u32;
                    c = s2 >> 32;
                }
                u[j + n] = u[j + n].wrapping_add(c as u32);
            }
            q[j] = qhat as u32;
        }
        let mut q = Self { limbs: q };
        q.trim();
        let r_limbs = shr_limbs(&u[..n], s);
        let mut r = Self { limbs: r_limbs };
        r.trim();
        (q, r)
    }

    pub fn rem(&self, m: &Self) -> Self {
        self.divrem(m).1
    }

    pub fn mulmod(&self, other: &Self, m: &Self) -> Self {
        self.mul(other).rem(m)
    }

    pub fn addmod(&self, other: &Self, m: &Self) -> Self {
        let s = self.add(other);
        if s.cmp(m) != Ordering::Less { s.sub(m) } else { s }
    }

    /// `self - other mod m`, both already reduced.
    pub fn submod(&self, other: &Self, m: &Self) -> Self {
        if self.cmp(other) != Ordering::Less { self.sub(other) } else { self.add(m).sub(other) }
    }

    pub fn modpow(&self, e: &Self, m: &Self) -> Self {
        let mut result = Self::from_u32(1).rem(m);
        let base = self.rem(m);
        for i in (0..e.bits()).rev() {
            result = result.mulmod(&result, m);
            if e.bit(i) {
                result = result.mulmod(&base, m);
            }
        }
        result
    }

    /// The inverse modulo a *prime* `p` (Fermat: `a^(p-2)`).
    pub fn inv_mod_prime(&self, p: &Self) -> Self {
        self.modpow(&p.sub(&Self::from_u32(2)), p)
    }
}

impl PartialOrd for BigUint {
    fn partial_cmp(&self, other: &Self) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}

impl Ord for BigUint {
    fn cmp(&self, other: &Self) -> Ordering {
        if self.limbs.len() != other.limbs.len() {
            return self.limbs.len().cmp(&other.limbs.len());
        }
        for i in (0..self.limbs.len()).rev() {
            match self.limbs[i].cmp(&other.limbs[i]) {
                Ordering::Equal => {}
                o => return o,
            }
        }
        Ordering::Equal
    }
}

fn shl_limbs(x: &[u32], s: u32) -> Vec<u32> {
    if s == 0 {
        return x.to_vec();
    }
    let mut out = Vec::with_capacity(x.len() + 1);
    let mut carry = 0u32;
    for w in x {
        out.push(w << s | carry);
        carry = w >> (32 - s);
    }
    if carry != 0 {
        out.push(carry);
    }
    out
}

fn shr_limbs(x: &[u32], s: u32) -> Vec<u32> {
    if s == 0 {
        return x.to_vec();
    }
    let mut out = vec![0u32; x.len()];
    for i in 0..x.len() {
        let hi = if i + 1 < x.len() { x[i + 1] << (32 - s) } else { 0 };
        out[i] = x[i] >> s | hi;
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    fn n(hex: &str) -> BigUint {
        let bytes: Vec<u8> = (0..hex.len()).step_by(2).map(|i| u8::from_str_radix(&hex[i..i + 2], 16).unwrap()).collect();
        BigUint::from_be_bytes(&bytes)
    }

    #[test]
    fn division_round_trips() {
        let a = n("f1e2d3c4b5a6978877665544332211000123456789abcdeffedcba9876543210aabbccdd");
        let d = n("8000000000000000000000000000000000000001");
        let (q, r) = a.divrem(&d);
        assert!(r < d);
        assert_eq!(q.mul(&d).add(&r), a);
        let d2 = n("00ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
        let (q2, r2) = a.mul(&a).divrem(&d2);
        assert_eq!(q2.mul(&d2).add(&r2), a.mul(&a));
    }

    #[test]
    fn modpow_small() {
        // 4^13 mod 497 = 445
        assert_eq!(BigUint::from_u32(4).modpow(&BigUint::from_u32(13), &BigUint::from_u32(497)), BigUint::from_u32(445));
        let p = n("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
        let x = n("1234567890abcdef");
        assert_eq!(x.mulmod(&x.inv_mod_prime(&p), &p), BigUint::from_u32(1));
    }
}
