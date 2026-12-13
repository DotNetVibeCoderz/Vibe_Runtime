//! MD5 (RFC 1321), SHA-1 (FIPS 180-4), SHA-384/SHA-512 (FIPS 180-4), and the
//! constructions .NET builds on any hash: HMAC (RFC 2104) and PBKDF2
//! (RFC 8018), all written out like the rest of this crate.
//!
//! MD5 and SHA-1 are broken for collision resistance and are here because
//! protocols name them — WebSocket's handshake is SHA-1, old file formats
//! carry MD5 checksums — not as a recommendation. `System.Security.Cryptography`
//! offers them for the same reason.

use alloc::vec::Vec;

/// The hash functions [`hash`], [`hmac`] and [`pbkdf2`] take.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Algorithm {
    Md5,
    Sha1,
    Sha256,
    Sha384,
    Sha512,
}

impl Algorithm {
    /// From the number the RustBCL natives use (0 MD5 .. 4 SHA-512).
    pub fn from_index(i: i32) -> Option<Self> {
        Some(match i {
            0 => Self::Md5,
            1 => Self::Sha1,
            2 => Self::Sha256,
            3 => Self::Sha384,
            4 => Self::Sha512,
            _ => return None,
        })
    }

    pub fn digest_len(self) -> usize {
        match self {
            Self::Md5 => 16,
            Self::Sha1 => 20,
            Self::Sha256 => 32,
            Self::Sha384 => 48,
            Self::Sha512 => 64,
        }
    }

    pub fn block_len(self) -> usize {
        match self {
            Self::Sha384 | Self::Sha512 => 128,
            _ => 64,
        }
    }
}

/// An incremental hash of any [`Algorithm`].
#[derive(Clone)]
pub enum Hasher {
    Md5(Md5),
    Sha1(Sha1),
    Sha256(crate::sha256::Sha256),
    Sha512(Sha512),
}

impl Hasher {
    pub fn new(alg: Algorithm) -> Self {
        match alg {
            Algorithm::Md5 => Self::Md5(Md5::new()),
            Algorithm::Sha1 => Self::Sha1(Sha1::new()),
            Algorithm::Sha256 => Self::Sha256(crate::sha256::Sha256::new()),
            Algorithm::Sha384 => Self::Sha512(Sha512::new_384()),
            Algorithm::Sha512 => Self::Sha512(Sha512::new()),
        }
    }

    pub fn update(&mut self, data: &[u8]) {
        match self {
            Self::Md5(h) => h.update(data),
            Self::Sha1(h) => h.update(data),
            Self::Sha256(h) => h.update(data),
            Self::Sha512(h) => h.update(data),
        }
    }

    pub fn finish(self) -> Vec<u8> {
        match self {
            Self::Md5(h) => h.finish().to_vec(),
            Self::Sha1(h) => h.finish().to_vec(),
            Self::Sha256(h) => h.finish().to_vec(),
            Self::Sha512(h) => h.finish(),
        }
    }
}

impl Hasher {
    pub fn algorithm(&self) -> Algorithm {
        match self {
            Self::Md5(_) => Algorithm::Md5,
            Self::Sha1(_) => Algorithm::Sha1,
            Self::Sha256(_) => Algorithm::Sha256,
            Self::Sha512(h) if h.out_len == 48 => Algorithm::Sha384,
            Self::Sha512(_) => Algorithm::Sha512,
        }
    }

    /// The running state as bytes (algorithm first); [`Self::load`] reverses
    /// it. Lets a caller keep a hash in progress outside Rust.
    pub fn save(&self) -> Vec<u8> {
        let mut out = alloc::vec![self.algorithm() as u8];
        match self {
            Self::Md5(h) => {
                for w in h.s {
                    out.extend_from_slice(&w.to_le_bytes());
                }
                h.b.save(&mut out);
            }
            Self::Sha1(h) => {
                for w in h.s {
                    out.extend_from_slice(&w.to_le_bytes());
                }
                h.b.save(&mut out);
            }
            Self::Sha256(h) => out.extend_from_slice(&h.save()),
            Self::Sha512(h) => {
                for w in h.s {
                    out.extend_from_slice(&w.to_le_bytes());
                }
                h.b.save(&mut out);
            }
        }
        out
    }

    pub fn load(b: &[u8]) -> Option<Self> {
        let alg = match *b.first()? {
            0 => Algorithm::Md5,
            1 => Algorithm::Sha1,
            2 => Algorithm::Sha256,
            3 => Algorithm::Sha384,
            4 => Algorithm::Sha512,
            _ => return None,
        };
        let b = &b[1..];
        fn words32<const K: usize>(b: &[u8]) -> Option<[u32; K]> {
            let mut w = [0u32; K];
            for i in 0..K {
                w[i] = u32::from_le_bytes(b.get(4 * i..4 * i + 4)?.try_into().ok()?);
            }
            Some(w)
        }
        Some(match alg {
            Algorithm::Md5 => Self::Md5(Md5 { s: words32::<4>(b)?, b: Blocks::load(b.get(16..)?)? }),
            Algorithm::Sha1 => Self::Sha1(Sha1 { s: words32::<5>(b)?, b: Blocks::load(b.get(20..)?)? }),
            Algorithm::Sha256 => Self::Sha256(crate::sha256::Sha256::load(b)?),
            Algorithm::Sha384 | Algorithm::Sha512 => {
                let mut s = [0u64; 8];
                for i in 0..8 {
                    s[i] = u64::from_le_bytes(b.get(8 * i..8 * i + 8)?.try_into().ok()?);
                }
                let out_len = if alg == Algorithm::Sha384 { 48 } else { 64 };
                Self::Sha512(Sha512 { s, b: Blocks::load(b.get(64..)?)?, out_len })
            }
        })
    }
}

/// The digest of `data`.
pub fn hash(alg: Algorithm, data: &[u8]) -> Vec<u8> {
    let mut h = Hasher::new(alg);
    h.update(data);
    h.finish()
}

/// HMAC of `message` under `key`.
pub fn hmac(alg: Algorithm, key: &[u8], message: &[u8]) -> Vec<u8> {
    Hmac::new(alg, key).chain(message).finish()
}

/// A keyed HMAC whose padded key is computed once (PBKDF2 runs thousands).
#[derive(Clone)]
pub struct Hmac {
    inner: Hasher,
    outer: Hasher,
}

impl Hmac {
    /// Both halves' state, for keeping an HMAC in progress outside Rust.
    pub fn save(&self) -> Vec<u8> {
        let inner = self.inner.save();
        let mut out = Vec::with_capacity(inner.len() + 2 + 300);
        out.extend_from_slice(&(inner.len() as u16).to_le_bytes());
        out.extend_from_slice(&inner);
        out.extend_from_slice(&self.outer.save());
        out
    }

    pub fn load(b: &[u8]) -> Option<Self> {
        let n = u16::from_le_bytes(b.get(..2)?.try_into().ok()?) as usize;
        let inner = Hasher::load(b.get(2..2 + n)?)?;
        let outer = Hasher::load(b.get(2 + n..)?)?;
        Some(Self { inner, outer })
    }

    pub fn update(&mut self, data: &[u8]) {
        self.inner.update(data);
    }

    pub fn new(alg: Algorithm, key: &[u8]) -> Self {
        let bl = alg.block_len();
        let mut block = alloc::vec![0u8; bl];
        if key.len() > bl {
            let k = hash(alg, key);
            block[..k.len()].copy_from_slice(&k);
        } else {
            block[..key.len()].copy_from_slice(key);
        }
        let mut inner = Hasher::new(alg);
        let mut outer = Hasher::new(alg);
        let ipad: Vec<u8> = block.iter().map(|b| b ^ 0x36).collect();
        let opad: Vec<u8> = block.iter().map(|b| b ^ 0x5c).collect();
        inner.update(&ipad);
        outer.update(&opad);
        Self { inner, outer }
    }

    pub fn chain(mut self, data: &[u8]) -> Self {
        self.inner.update(data);
        self
    }

    pub fn finish(self) -> Vec<u8> {
        let mut outer = self.outer;
        outer.update(&self.inner.finish());
        outer.finish()
    }
}

/// PBKDF2 with HMAC-`alg`: `length` bytes from `password` and `salt`.
pub fn pbkdf2(alg: Algorithm, password: &[u8], salt: &[u8], iterations: u32, length: usize) -> Vec<u8> {
    let keyed = Hmac::new(alg, password);
    let mut out = Vec::with_capacity(length);
    let mut block = 1u32;
    while out.len() < length {
        let mut u = keyed.clone().chain(salt).chain(&block.to_be_bytes()).finish();
        let mut t = u.clone();
        for _ in 1..iterations.max(1) {
            u = keyed.clone().chain(&u).finish();
            for (a, b) in t.iter_mut().zip(u.iter()) {
                *a ^= b;
            }
        }
        let take = (length - out.len()).min(t.len());
        out.extend_from_slice(&t[..take]);
        block += 1;
    }
    out
}

/// Shared block buffering for the Merkle-Damgard hashes below.
#[derive(Clone)]
struct Blocks<const N: usize> {
    buf: [u8; N],
    len: usize,
    total: u128,
}

impl<const N: usize> Blocks<N> {
    const fn new() -> Self {
        Self { buf: [0; N], len: 0, total: 0 }
    }

    fn feed(&mut self, mut data: &[u8], mut compress: impl FnMut(&[u8; N])) {
        self.total += data.len() as u128;
        if self.len > 0 {
            let take = (N - self.len).min(data.len());
            self.buf[self.len..self.len + take].copy_from_slice(&data[..take]);
            self.len += take;
            data = &data[take..];
            if self.len < N {
                return;
            }
            let b = self.buf;
            compress(&b);
            self.len = 0;
        }
        while data.len() >= N {
            let mut b = [0u8; N];
            b.copy_from_slice(&data[..N]);
            compress(&b);
            data = &data[N..];
        }
        self.buf[..data.len()].copy_from_slice(data);
        self.len = data.len();
    }

    fn save(&self, out: &mut Vec<u8>) {
        out.extend_from_slice(&self.total.to_le_bytes());
        out.push(self.len as u8);
        out.extend_from_slice(&self.buf[..self.len]);
    }

    fn load(b: &[u8]) -> Option<Self> {
        let total = u128::from_le_bytes(b.get(..16)?.try_into().ok()?);
        let len = *b.get(16)? as usize;
        if len >= N || b.len() != 17 + len {
            return None;
        }
        let mut buf = [0u8; N];
        buf[..len].copy_from_slice(&b[17..]);
        Some(Self { buf, len, total })
    }

    /// 0x80, zeros, then the bit length in `len_bytes` bytes (big- or little-endian).
    fn pad(&mut self, len_bytes: usize, big_endian: bool, mut compress: impl FnMut(&[u8; N])) {
        let bits = self.total * 8;
        self.buf[self.len] = 0x80;
        self.len += 1;
        if self.len > N - len_bytes {
            self.buf[self.len..].fill(0);
            let b = self.buf;
            compress(&b);
            self.len = 0;
        }
        self.buf[self.len..N - len_bytes].fill(0);
        for k in 0..len_bytes {
            let byte = (bits >> (8 * k)) as u8;
            if big_endian {
                self.buf[N - 1 - k] = byte;
            } else {
                self.buf[N - len_bytes + k] = byte;
            }
        }
        let b = self.buf;
        compress(&b);
    }
}

// ── MD5 ──────────────────────────────────────────────────────────────────────

#[derive(Clone)]
pub struct Md5 {
    s: [u32; 4],
    b: Blocks<64>,
}

const MD5_S: [u32; 64] = [
    7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 4,
    11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21,
];

const MD5_K: [u32; 64] = [
    0xd76aa478, 0xe8c7b756, 0x242070db, 0xc1bdceee, 0xf57c0faf, 0x4787c62a, 0xa8304613, 0xfd469501, 0x698098d8,
    0x8b44f7af, 0xffff5bb1, 0x895cd7be, 0x6b901122, 0xfd987193, 0xa679438e, 0x49b40821, 0xf61e2562, 0xc040b340,
    0x265e5a51, 0xe9b6c7aa, 0xd62f105d, 0x02441453, 0xd8a1e681, 0xe7d3fbc8, 0x21e1cde6, 0xc33707d6, 0xf4d50d87,
    0x455a14ed, 0xa9e3e905, 0xfcefa3f8, 0x676f02d9, 0x8d2a4c8a, 0xfffa3942, 0x8771f681, 0x6d9d6122, 0xfde5380c,
    0xa4beea44, 0x4bdecfa9, 0xf6bb4b60, 0xbebfbc70, 0x289b7ec6, 0xeaa127fa, 0xd4ef3085, 0x04881d05, 0xd9d4d039,
    0xe6db99e5, 0x1fa27cf8, 0xc4ac5665, 0xf4292244, 0x432aff97, 0xab9423a7, 0xfc93a039, 0x655b59c3, 0x8f0ccc92,
    0xffeff47d, 0x85845dd1, 0x6fa87e4f, 0xfe2ce6e0, 0xa3014314, 0x4e0811a1, 0xf7537e82, 0xbd3af235, 0x2ad7d2bb,
    0xeb86d391,
];

impl Md5 {
    pub fn new() -> Self {
        Self { s: [0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476], b: Blocks::new() }
    }

    fn compress(s: &mut [u32; 4], block: &[u8; 64]) {
        let mut m = [0u32; 16];
        for i in 0..16 {
            m[i] = u32::from_le_bytes([block[4 * i], block[4 * i + 1], block[4 * i + 2], block[4 * i + 3]]);
        }
        let [mut a, mut b, mut c, mut d] = *s;
        for i in 0..64 {
            let (f, g) = match i / 16 {
                0 => ((b & c) | (!b & d), i),
                1 => ((d & b) | (!d & c), (5 * i + 1) % 16),
                2 => (b ^ c ^ d, (3 * i + 5) % 16),
                _ => (c ^ (b | !d), (7 * i) % 16),
            };
            let f = f.wrapping_add(a).wrapping_add(MD5_K[i]).wrapping_add(m[g]);
            a = d;
            d = c;
            c = b;
            b = b.wrapping_add(f.rotate_left(MD5_S[i]));
        }
        s[0] = s[0].wrapping_add(a);
        s[1] = s[1].wrapping_add(b);
        s[2] = s[2].wrapping_add(c);
        s[3] = s[3].wrapping_add(d);
    }

    pub fn update(&mut self, data: &[u8]) {
        let s = &mut self.s;
        self.b.feed(data, |blk| Self::compress(s, blk));
    }

    pub fn finish(mut self) -> [u8; 16] {
        let s = &mut self.s;
        self.b.pad(8, false, |blk| Self::compress(s, blk));
        let mut out = [0u8; 16];
        for i in 0..4 {
            out[4 * i..4 * i + 4].copy_from_slice(&self.s[i].to_le_bytes());
        }
        out
    }
}

// ── SHA-1 ────────────────────────────────────────────────────────────────────

#[derive(Clone)]
pub struct Sha1 {
    s: [u32; 5],
    b: Blocks<64>,
}

impl Sha1 {
    pub fn new() -> Self {
        Self { s: [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476, 0xC3D2E1F0], b: Blocks::new() }
    }

    fn compress(s: &mut [u32; 5], block: &[u8; 64]) {
        let mut w = [0u32; 80];
        for i in 0..16 {
            w[i] = u32::from_be_bytes([block[4 * i], block[4 * i + 1], block[4 * i + 2], block[4 * i + 3]]);
        }
        for i in 16..80 {
            w[i] = (w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16]).rotate_left(1);
        }
        let [mut a, mut b, mut c, mut d, mut e] = *s;
        for (i, wi) in w.iter().enumerate() {
            let (f, k) = match i / 20 {
                0 => ((b & c) | (!b & d), 0x5A827999),
                1 => (b ^ c ^ d, 0x6ED9EBA1),
                2 => ((b & c) | (b & d) | (c & d), 0x8F1BBCDC),
                _ => (b ^ c ^ d, 0xCA62C1D6),
            };
            let t = a.rotate_left(5).wrapping_add(f).wrapping_add(e).wrapping_add(k).wrapping_add(*wi);
            e = d;
            d = c;
            c = b.rotate_left(30);
            b = a;
            a = t;
        }
        for (x, y) in s.iter_mut().zip([a, b, c, d, e]) {
            *x = x.wrapping_add(y);
        }
    }

    pub fn update(&mut self, data: &[u8]) {
        let s = &mut self.s;
        self.b.feed(data, |blk| Self::compress(s, blk));
    }

    pub fn finish(mut self) -> [u8; 20] {
        let s = &mut self.s;
        self.b.pad(8, true, |blk| Self::compress(s, blk));
        let mut out = [0u8; 20];
        for i in 0..5 {
            out[4 * i..4 * i + 4].copy_from_slice(&self.s[i].to_be_bytes());
        }
        out
    }
}

/// SHA-1 of `data`.
pub fn sha1(data: &[u8]) -> [u8; 20] {
    let mut h = Sha1::new();
    h.update(data);
    h.finish()
}

// ── SHA-512 / SHA-384 ────────────────────────────────────────────────────────

#[derive(Clone)]
pub struct Sha512 {
    s: [u64; 8],
    b: Blocks<128>,
    out_len: usize,
}

const K512: [u64; 80] = [
    0x428a2f98d728ae22, 0x7137449123ef65cd, 0xb5c0fbcfec4d3b2f, 0xe9b5dba58189dbbc, 0x3956c25bf348b538,
    0x59f111f1b605d019, 0x923f82a4af194f9b, 0xab1c5ed5da6d8118, 0xd807aa98a3030242, 0x12835b0145706fbe,
    0x243185be4ee4b28c, 0x550c7dc3d5ffb4e2, 0x72be5d74f27b896f, 0x80deb1fe3b1696b1, 0x9bdc06a725c71235,
    0xc19bf174cf692694, 0xe49b69c19ef14ad2, 0xefbe4786384f25e3, 0x0fc19dc68b8cd5b5, 0x240ca1cc77ac9c65,
    0x2de92c6f592b0275, 0x4a7484aa6ea6e483, 0x5cb0a9dcbd41fbd4, 0x76f988da831153b5, 0x983e5152ee66dfab,
    0xa831c66d2db43210, 0xb00327c898fb213f, 0xbf597fc7beef0ee4, 0xc6e00bf33da88fc2, 0xd5a79147930aa725,
    0x06ca6351e003826f, 0x142929670a0e6e70, 0x27b70a8546d22ffc, 0x2e1b21385c26c926, 0x4d2c6dfc5ac42aed,
    0x53380d139d95b3df, 0x650a73548baf63de, 0x766a0abb3c77b2a8, 0x81c2c92e47edaee6, 0x92722c851482353b,
    0xa2bfe8a14cf10364, 0xa81a664bbc423001, 0xc24b8b70d0f89791, 0xc76c51a30654be30, 0xd192e819d6ef5218,
    0xd69906245565a910, 0xf40e35855771202a, 0x106aa07032bbd1b8, 0x19a4c116b8d2d0c8, 0x1e376c085141ab53,
    0x2748774cdf8eeb99, 0x34b0bcb5e19b48a8, 0x391c0cb3c5c95a63, 0x4ed8aa4ae3418acb, 0x5b9cca4f7763e373,
    0x682e6ff3d6b2b8a3, 0x748f82ee5defb2fc, 0x78a5636f43172f60, 0x84c87814a1f0ab72, 0x8cc702081a6439ec,
    0x90befffa23631e28, 0xa4506cebde82bde9, 0xbef9a3f7b2c67915, 0xc67178f2e372532b, 0xca273eceea26619c,
    0xd186b8c721c0c207, 0xeada7dd6cde0eb1e, 0xf57d4f7fee6ed178, 0x06f067aa72176fba, 0x0a637dc5a2c898a6,
    0x113f9804bef90dae, 0x1b710b35131c471b, 0x28db77f523047d84, 0x32caab7b40c72493, 0x3c9ebe0a15c9bebc,
    0x431d67c49c100d4c, 0x4cc5d4becb3e42b6, 0x597f299cfc657e2a, 0x5fcb6fab3ad6faec, 0x6c44198c4a475817,
];

impl Sha512 {
    pub fn new() -> Self {
        Self {
            s: [
                0x6a09e667f3bcc908, 0xbb67ae8584caa73b, 0x3c6ef372fe94f82b, 0xa54ff53a5f1d36f1, 0x510e527fade682d1,
                0x9b05688c2b3e6c1f, 0x1f83d9abfb41bd6b, 0x5be0cd19137e2179,
            ],
            b: Blocks::new(),
            out_len: 64,
        }
    }

    pub fn new_384() -> Self {
        Self {
            s: [
                0xcbbb9d5dc1059ed8, 0x629a292a367cd507, 0x9159015a3070dd17, 0x152fecd8f70e5939, 0x67332667ffc00b31,
                0x8eb44a8768581511, 0xdb0c2e0d64f98fa7, 0x47b5481dbefa4fa4,
            ],
            b: Blocks::new(),
            out_len: 48,
        }
    }

    fn compress(s: &mut [u64; 8], block: &[u8; 128]) {
        let mut w = [0u64; 80];
        for i in 0..16 {
            let mut b = [0u8; 8];
            b.copy_from_slice(&block[8 * i..8 * i + 8]);
            w[i] = u64::from_be_bytes(b);
        }
        for i in 16..80 {
            let s0 = w[i - 15].rotate_right(1) ^ w[i - 15].rotate_right(8) ^ (w[i - 15] >> 7);
            let s1 = w[i - 2].rotate_right(19) ^ w[i - 2].rotate_right(61) ^ (w[i - 2] >> 6);
            w[i] = w[i - 16].wrapping_add(s0).wrapping_add(w[i - 7]).wrapping_add(s1);
        }
        let [mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut h] = *s;
        for i in 0..80 {
            let s1 = e.rotate_right(14) ^ e.rotate_right(18) ^ e.rotate_right(41);
            let ch = (e & f) ^ (!e & g);
            let t1 = h.wrapping_add(s1).wrapping_add(ch).wrapping_add(K512[i]).wrapping_add(w[i]);
            let s0 = a.rotate_right(28) ^ a.rotate_right(34) ^ a.rotate_right(39);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let t2 = s0.wrapping_add(maj);
            h = g;
            g = f;
            f = e;
            e = d.wrapping_add(t1);
            d = c;
            c = b;
            b = a;
            a = t1.wrapping_add(t2);
        }
        for (x, y) in s.iter_mut().zip([a, b, c, d, e, f, g, h]) {
            *x = x.wrapping_add(y);
        }
    }

    pub fn update(&mut self, data: &[u8]) {
        let s = &mut self.s;
        self.b.feed(data, |blk| Self::compress(s, blk));
    }

    pub fn finish(mut self) -> Vec<u8> {
        let s = &mut self.s;
        self.b.pad(16, true, |blk| Self::compress(s, blk));
        let mut out = Vec::with_capacity(64);
        for w in self.s {
            out.extend_from_slice(&w.to_be_bytes());
        }
        out.truncate(self.out_len);
        out
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn hex(b: &[u8]) -> alloc::string::String {
        crate::sha256::hex(b)
    }

    #[test]
    fn md5_vectors() {
        assert_eq!(hex(&hash(Algorithm::Md5, b"")), "d41d8cd98f00b204e9800998ecf8427e");
        assert_eq!(hex(&hash(Algorithm::Md5, b"abc")), "900150983cd24fb0d6963f7d28e17f72");
        assert_eq!(
            hex(&hash(Algorithm::Md5, b"12345678901234567890123456789012345678901234567890123456789012345678901234567890")),
            "57edf4a22be3c955ac49da2e2107b67a"
        );
    }

    #[test]
    fn sha1_vectors() {
        assert_eq!(hex(&sha1(b"abc")), "a9993e364706816aba3e25717850c26c9cd0d89d");
        assert_eq!(
            hex(&sha1(b"abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq")),
            "84983e441c3bd26ebaae4aa1f95129e5e54670f1"
        );
        let million = alloc::vec![b'a'; 1_000_000];
        assert_eq!(hex(&sha1(&million)), "34aa973cd4c4daa4f61eeb2bdbad27316534016f");
    }

    #[test]
    fn sha512_vectors() {
        assert_eq!(
            hex(&hash(Algorithm::Sha512, b"abc")),
            "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f"
        );
        assert_eq!(
            hex(&hash(Algorithm::Sha384, b"abc")),
            "cb00753f45a35e8bb5a03d699ac65007272c32ab0eded1631a8b605a43ff5bed8086072ba1e7cc2358baeca134c825a7"
        );
        let long = b"abcdefghbcdefghicdefghijdefghijkefghijklfghijklmghijklmnhijklmnoijklmnopjklmnopqklmnopqrlmnopqrsmnopqrstnopqrstu";
        assert_eq!(
            hex(&hash(Algorithm::Sha512, long)),
            "8e959b75dae313da8cf4f72814fc143f8f7779c6eb9f7fa17299aeadb6889018501d289e4900f7e4331b99dec4b5433ac7d329eeb6dd26545e96e55b874be909"
        );
    }

    #[test]
    fn hmac_vectors() {
        // RFC 2202 test case 2 (SHA-1) and RFC 4231 test case 2 (SHA-512).
        assert_eq!(hex(&hmac(Algorithm::Sha1, b"Jefe", b"what do ya want for nothing?")), "effcdf6ae5eb2fa2d27416d5f184df9c259a7c79");
        assert_eq!(
            hex(&hmac(Algorithm::Sha512, b"Jefe", b"what do ya want for nothing?")),
            "164b7a7bfcf819e2e395fbe73b56e0a387bd64222e831fd610270cd7ea2505549758bf75c05a994a6d034f65f8f0e6fdcaeab1a34d4a6b4b636e070a38bce737"
        );
        assert_eq!(hex(&hmac(Algorithm::Md5, b"Jefe", b"what do ya want for nothing?")), "750c783e6ab0b503eaa86e310a5db738");
        assert_eq!(
            hex(&hmac(Algorithm::Sha256, b"Jefe", b"what do ya want for nothing?")),
            "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843"
        );
    }

    #[test]
    fn saved_state_resumes() {
        for alg in [Algorithm::Md5, Algorithm::Sha1, Algorithm::Sha256, Algorithm::Sha384, Algorithm::Sha512] {
            let data: Vec<u8> = (0..1000u32).map(|i| (i * 7) as u8).collect();
            let mut h = Hasher::new(alg);
            let mut blob = h.save();
            for chunk in data.chunks(37) {
                h = Hasher::load(&blob).unwrap();
                h.update(chunk);
                blob = h.save();
            }
            assert_eq!(Hasher::load(&blob).unwrap().finish(), hash(alg, &data), "{alg:?}");
            let mut m = Hmac::new(alg, b"key");
            let mut mb = m.save();
            for chunk in data.chunks(100) {
                m = Hmac::load(&mb).unwrap();
                m.update(chunk);
                mb = m.save();
            }
            assert_eq!(Hmac::load(&mb).unwrap().finish(), hmac(alg, b"key", &data));
        }
    }

    #[test]
    fn pbkdf2_vectors() {
        // RFC 6070.
        assert_eq!(hex(&pbkdf2(Algorithm::Sha1, b"password", b"salt", 2, 20)), "ea6c014dc72d6f8ccd1ed92ace1d41f0d8de8957");
        assert_eq!(hex(&pbkdf2(Algorithm::Sha1, b"password", b"salt", 4096, 20)), "4b007901b765489abead49d926f721d065a429c1");
        // SHA-256, 1 iteration, 32 bytes (widely published).
        assert_eq!(
            hex(&pbkdf2(Algorithm::Sha256, b"password", b"salt", 1, 32)),
            "120fb6cffcf8b32c43e7225256c4f837a86548c92ccc35480805987cb70be17b"
        );
    }
}
