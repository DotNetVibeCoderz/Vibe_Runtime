//! ECDSA over NIST P-256 (FIPS 186-4) with SHA-256, deterministic nonces
//! (RFC 6979), and RSA PKCS#1 v1.5 signature verification (RFC 8017).
//!
//! Generic big-integer arithmetic ([`crate::bignum`]) in Jacobian
//! coordinates: correct and checked against the RFC vectors, **not constant
//! time**. Verification handles public data only; signing is offered for a
//! host's own keys, where timing is not the threat model it would be on a
//! server.

use alloc::vec::Vec;

use crate::bignum::BigUint;
use crate::digest::{hmac, Algorithm};

struct Curve {
    p: BigUint,
    n: BigUint,
    b: BigUint,
    g: (BigUint, BigUint),
}

fn hex(s: &str) -> BigUint {
    let bytes: Vec<u8> = (0..s.len()).step_by(2).map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap_or(0)).collect();
    BigUint::from_be_bytes(&bytes)
}

fn curve() -> Curve {
    Curve {
        p: hex("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff"),
        n: hex("ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551"),
        b: hex("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b"),
        g: (
            hex("6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"),
            hex("4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5"),
        ),
    }
}

/// A point in Jacobian coordinates; `z == 0` is the point at infinity.
#[derive(Clone)]
struct Jac {
    x: BigUint,
    y: BigUint,
    z: BigUint,
}

impl Curve {
    fn mul(&self, a: &BigUint, b: &BigUint) -> BigUint {
        a.mulmod(b, &self.p)
    }
    fn add(&self, a: &BigUint, b: &BigUint) -> BigUint {
        a.addmod(b, &self.p)
    }
    fn sub(&self, a: &BigUint, b: &BigUint) -> BigUint {
        a.submod(b, &self.p)
    }
    fn small(&self, k: u32, a: &BigUint) -> BigUint {
        self.mul(&BigUint::from_u32(k), a)
    }

    fn infinity() -> Jac {
        Jac { x: BigUint::from_u32(1), y: BigUint::from_u32(1), z: BigUint::zero() }
    }

    fn from_affine(x: &BigUint, y: &BigUint) -> Jac {
        Jac { x: x.clone(), y: y.clone(), z: BigUint::from_u32(1) }
    }

    fn double(&self, p: &Jac) -> Jac {
        if p.z.is_zero() || p.y.is_zero() {
            return Self::infinity();
        }
        // dbl-2001-b (a = -3)
        let delta = self.mul(&p.z, &p.z);
        let gamma = self.mul(&p.y, &p.y);
        let beta = self.mul(&p.x, &gamma);
        let alpha = self.small(3, &self.mul(&self.sub(&p.x, &delta), &self.add(&p.x, &delta)));
        let x3 = self.sub(&self.mul(&alpha, &alpha), &self.small(8, &beta));
        let yz = self.add(&p.y, &p.z);
        let z3 = self.sub(&self.sub(&self.mul(&yz, &yz), &gamma), &delta);
        let y3 = self.sub(
            &self.mul(&alpha, &self.sub(&self.small(4, &beta), &x3)),
            &self.small(8, &self.mul(&gamma, &gamma)),
        );
        Jac { x: x3, y: y3, z: z3 }
    }

    fn add_points(&self, p: &Jac, q: &Jac) -> Jac {
        if p.z.is_zero() {
            return q.clone();
        }
        if q.z.is_zero() {
            return p.clone();
        }
        // add-2007-bl
        let z1z1 = self.mul(&p.z, &p.z);
        let z2z2 = self.mul(&q.z, &q.z);
        let u1 = self.mul(&p.x, &z2z2);
        let u2 = self.mul(&q.x, &z1z1);
        let s1 = self.mul(&self.mul(&p.y, &q.z), &z2z2);
        let s2 = self.mul(&self.mul(&q.y, &p.z), &z1z1);
        let h = self.sub(&u2, &u1);
        if h.is_zero() {
            return if s1 == s2 { self.double(p) } else { Self::infinity() };
        }
        let h2 = self.small(2, &h);
        let i = self.mul(&h2, &h2);
        let j = self.mul(&h, &i);
        let r = self.small(2, &self.sub(&s2, &s1));
        let v = self.mul(&u1, &i);
        let x3 = self.sub(&self.sub(&self.mul(&r, &r), &j), &self.small(2, &v));
        let y3 = self.sub(&self.mul(&r, &self.sub(&v, &x3)), &self.small(2, &self.mul(&s1, &j)));
        let zz = self.add(&p.z, &q.z);
        let z3 = self.mul(&self.sub(&self.sub(&self.mul(&zz, &zz), &z1z1), &z2z2), &h);
        Jac { x: x3, y: y3, z: z3 }
    }

    fn scalar(&self, k: &BigUint, p: &Jac) -> Jac {
        let mut acc = Self::infinity();
        for i in (0..k.bits()).rev() {
            acc = self.double(&acc);
            if k.bit(i) {
                acc = self.add_points(&acc, p);
            }
        }
        acc
    }

    fn affine(&self, p: &Jac) -> Option<(BigUint, BigUint)> {
        if p.z.is_zero() {
            return None;
        }
        let zi = p.z.inv_mod_prime(&self.p);
        let zi2 = self.mul(&zi, &zi);
        Some((self.mul(&p.x, &zi2), self.mul(&p.y, &self.mul(&zi2, &zi))))
    }

    fn on_curve(&self, x: &BigUint, y: &BigUint) -> bool {
        if x >= &self.p || y >= &self.p {
            return false;
        }
        // y^2 = x^3 - 3x + b
        let rhs = self.add(&self.sub(&self.mul(&self.mul(x, x), x), &self.small(3, x)), &self.b);
        self.mul(y, y) == rhs
    }

    fn g(&self) -> Jac {
        Self::from_affine(&self.g.0, &self.g.1)
    }
}

fn bytes32(v: &BigUint) -> Vec<u8> {
    v.to_be_bytes(32).unwrap_or_else(|| alloc::vec![0; 32])
}

/// The public key (65 bytes, uncompressed `04 || X || Y`) of a private key
/// (32 bytes, big-endian, in `[1, n-1]`). `None` for an invalid key.
pub fn public_key(private: &[u8]) -> Option<Vec<u8>> {
    let c = curve();
    let d = BigUint::from_be_bytes(private);
    if d.is_zero() || d >= c.n {
        return None;
    }
    let (x, y) = c.affine(&c.scalar(&d, &c.g()))?;
    let mut out = alloc::vec![4u8];
    out.extend_from_slice(&bytes32(&x));
    out.extend_from_slice(&bytes32(&y));
    Some(out)
}

/// Turns 32 random bytes into a valid private key (`None`: try other bytes).
pub fn private_from_random(random: &[u8; 32]) -> Option<[u8; 32]> {
    let c = curve();
    let d = BigUint::from_be_bytes(random);
    if d.is_zero() || d >= c.n {
        return None;
    }
    Some(*random)
}

fn parse_public(public: &[u8], c: &Curve) -> Option<(BigUint, BigUint)> {
    if public.len() != 65 || public[0] != 4 {
        return None;
    }
    let x = BigUint::from_be_bytes(&public[1..33]);
    let y = BigUint::from_be_bytes(&public[33..65]);
    c.on_curve(&x, &y).then_some((x, y))
}

/// The leftmost 256 bits of a hash as an integer (FIPS 186-4 6.4).
fn hash_int(hash: &[u8]) -> BigUint {
    BigUint::from_be_bytes(&hash[..hash.len().min(32)])
}

/// RFC 6979 3.2 with HMAC-SHA256.
fn rfc6979_k(d: &BigUint, hash: &[u8], c: &Curve) -> BigUint {
    let x = bytes32(d);
    let h = bytes32(&hash_int(hash).rem(&c.n));
    let mut v = [1u8; 32].to_vec();
    let mut k = [0u8; 32].to_vec();
    let seed = |k: &mut Vec<u8>, v: &mut Vec<u8>, sep: u8| {
        let mut m = v.clone();
        m.push(sep);
        m.extend_from_slice(&x);
        m.extend_from_slice(&h);
        *k = hmac(Algorithm::Sha256, k, &m);
        *v = hmac(Algorithm::Sha256, k, v);
    };
    seed(&mut k, &mut v, 0);
    seed(&mut k, &mut v, 1);
    loop {
        v = hmac(Algorithm::Sha256, &k, &v);
        let cand = BigUint::from_be_bytes(&v);
        if !cand.is_zero() && cand < c.n {
            return cand;
        }
        let mut m = v.clone();
        m.push(0);
        k = hmac(Algorithm::Sha256, &k, &m);
        v = hmac(Algorithm::Sha256, &k, &v);
    }
}

/// Signs a message *hash*: 64 bytes `r || s` (IEEE P1363, what .NET's
/// `SignData` returns by default). `None` for an invalid private key.
pub fn sign_hash(private: &[u8], hash: &[u8]) -> Option<Vec<u8>> {
    let c = curve();
    let d = BigUint::from_be_bytes(private);
    if d.is_zero() || d >= c.n {
        return None;
    }
    let e = hash_int(hash).rem(&c.n);
    let k = rfc6979_k(&d, hash, &c);
    let (x, _) = c.affine(&c.scalar(&k, &c.g()))?;
    let r = x.rem(&c.n);
    let s = k.inv_mod_prime(&c.n).mulmod(&e.addmod(&r.mulmod(&d, &c.n), &c.n), &c.n);
    if r.is_zero() || s.is_zero() {
        return None;
    }
    let mut out = bytes32(&r);
    out.extend_from_slice(&bytes32(&s));
    Some(out)
}

/// Checks a 64-byte `r || s` signature of a message hash against a 65-byte
/// uncompressed public key.
pub fn verify_hash(public: &[u8], hash: &[u8], signature: &[u8]) -> bool {
    let c = curve();
    let Some((qx, qy)) = parse_public(public, &c) else { return false };
    if signature.len() != 64 {
        return false;
    }
    let r = BigUint::from_be_bytes(&signature[..32]);
    let s = BigUint::from_be_bytes(&signature[32..]);
    if r.is_zero() || s.is_zero() || r >= c.n || s >= c.n {
        return false;
    }
    let e = hash_int(hash).rem(&c.n);
    let w = s.inv_mod_prime(&c.n);
    let u1 = e.mulmod(&w, &c.n);
    let u2 = r.mulmod(&w, &c.n);
    let point = c.add_points(&c.scalar(&u1, &c.g()), &c.scalar(&u2, &Curve::from_affine(&qx, &qy)));
    match c.affine(&point) {
        Some((x, _)) => x.rem(&c.n) == r,
        None => false,
    }
}

/// RSA PKCS#1 v1.5 signature check (RFC 8017 8.2.2) of a message *hash*
/// made with `algorithm`; `modulus` and `exponent` big-endian.
pub fn rsa_verify_pkcs1(modulus: &[u8], exponent: &[u8], algorithm: Algorithm, hash: &[u8], signature: &[u8]) -> bool {
    let prefix: &[u8] = match algorithm {
        Algorithm::Sha1 => &[0x30, 0x21, 0x30, 0x09, 0x06, 0x05, 0x2b, 0x0e, 0x03, 0x02, 0x1a, 0x05, 0x00, 0x04, 0x14],
        Algorithm::Sha256 => &[0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20],
        Algorithm::Sha384 => &[0x30, 0x41, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x02, 0x05, 0x00, 0x04, 0x30],
        Algorithm::Sha512 => &[0x30, 0x51, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03, 0x05, 0x00, 0x04, 0x40],
        Algorithm::Md5 => &[0x30, 0x20, 0x30, 0x0c, 0x06, 0x08, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x02, 0x05, 0x05, 0x00, 0x04, 0x10],
    };
    let n = BigUint::from_be_bytes(modulus);
    let e = BigUint::from_be_bytes(exponent);
    let k = (n.bits() + 7) / 8;
    if n.is_zero() || e.is_zero() || signature.len() != k || k < prefix.len() + hash.len() + 11 {
        return false;
    }
    let s = BigUint::from_be_bytes(signature);
    if s >= n {
        return false;
    }
    let Some(em) = s.modpow(&e, &n).to_be_bytes(k) else { return false };
    let t_len = prefix.len() + hash.len();
    let pad = k - t_len - 3;
    em[0] == 0
        && em[1] == 1
        && em[2..2 + pad].iter().all(|b| *b == 0xFF)
        && em[2 + pad] == 0
        && &em[3 + pad..3 + pad + prefix.len()] == prefix
        && &em[3 + pad + prefix.len()..] == hash
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::digest::hash;

    fn unhex(s: &str) -> Vec<u8> {
        (0..s.len()).step_by(2).map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap()).collect()
    }

    #[test]
    fn rfc6979_p256_sha256_sample() {
        let x = unhex("c9afa9d845ba75166b5c215767b1d6934e50c3db36e89b127b8a622b120f6721");
        let public = public_key(&x).unwrap();
        assert_eq!(
            public,
            unhex("0460fed4ba255a9d31c961eb74c6356d68c049b8923b61fa6ce669622e60f29fb67903fe1008b8bc99a41ae9e95628bc64f2f1b20c2d7e9f5177a3c294d4462299")
        );
        let h = hash(Algorithm::Sha256, b"sample");
        let sig = sign_hash(&x, &h).unwrap();
        assert_eq!(
            sig,
            unhex("efd48b2aacb6a8fd1140dd9cd45e81d69d2c877b56aaf991c34d0ea84eaf3716f7cb1c942d657c41d436c7a1b6e29f65f3e900dbb9aff4064dc4ab2f843acda8")
        );
        assert!(verify_hash(&public, &h, &sig));
        assert!(!verify_hash(&public, &hash(Algorithm::Sha256, b"test"), &sig));
        let mut bad = sig.clone();
        bad[40] ^= 1;
        assert!(!verify_hash(&public, &h, &bad));
    }

    #[test]
    fn rsa_pkcs1_sha256_made_by_python() {
        let n = unhex("e87cbf244f4ce04f71fff18b772f3348d90df817a3cb18b7693132df4bd01c139c1b631ee09dda310686a8e4459cad221c976eb6722686611836cf3ba644b0e519dc8eb7418d15b820b38224c9b9a63f07145a6799e4025993188328d6d3e4dda9337e2fc020120f9cba253269bafa0efec316c939c1eb36de7572865471d753");
        let s = unhex("4397b3c1d8db30b32356ba2aeed3888028d1c63792dedfddaeae57df8ee5337ff36a6fdd11a4122efc4f72fcbbcb38806a398c94cb31e9b5f64a5c6b525de8ae0b39d3993ef286409936393c28b943fe51367988f771b71b2b17a7cf767f8d48870ff39ec4114de06421b4cecb683adacacc52c9c79b510c677871baa2b870fe");
        let e = [1u8, 0, 1];
        assert!(rsa_verify_pkcs1(&n, &e, Algorithm::Sha256, &hash(Algorithm::Sha256, b"Buitenzorg"), &s));
        assert!(!rsa_verify_pkcs1(&n, &e, Algorithm::Sha256, &hash(Algorithm::Sha256, b"buitenzorg"), &s));
    }
}
