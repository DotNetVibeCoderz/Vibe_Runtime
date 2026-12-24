//! Password-based encryption, for keys in `ENCRYPTED PRIVATE KEY` blocks and
//! for PKCS #12 (`.pfx`) files: PBES2 (PBKDF2 and AES or 3DES, what OpenSSL 3
//! and .NET write) and the older PKCS #12 ways (3DES and RC2 with SHA-1, what
//! Windows and `dotnet dev-certs` still write).

use crate::prelude::*;
use crate::tls::der;
use des::cipher::{generic_array::GenericArray, BlockDecrypt, BlockEncrypt, KeyInit};
use rustclr_crypto::digest::{hash, hmac, pbkdf2, Algorithm};

/// The number in a DER INTEGER's content.
fn number(content: &[u8]) -> u32 {
    content.iter().fold(0u32, |v, b| v << 8 | *b as u32)
}

/// Encrypts or decrypts `data` the way `algorithm` (a whole
/// AlgorithmIdentifier) says. `None`: a way nobody here knows, or, when
/// decrypting, a password that is not the one.
pub fn run(algorithm: &[u8], password: Option<&str>, data: &[u8], encrypt: bool) -> Option<Vec<u8>> {
    let (0x30, body, _) = der(algorithm)? else { return None };
    let (6, oid, rest) = der(body)? else { return None };
    let (0x30, parameters, _) = der(rest)? else { return None };
    match oid {
        // PBES2: 1.2.840.113549.1.5.13
        [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 5, 0x0d] => pbes2(parameters, password, data, encrypt),
        // PKCS #12: 1.2.840.113549.1.12.1.N
        [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 0x0c, 1, kind] => {
            let (4, salt, rest) = der(parameters)? else { return None };
            let (2, turns, _) = der(rest)? else { return None };
            let make = |id, len| pkcs12_key(Algorithm::Sha1, password, salt, number(turns), id, len);
            let (key_len, cipher) = match kind {
                3 => (24, Cipher::Des3),
                4 => (16, Cipher::Des3),
                5 => (16, Cipher::Rc2(128)),
                6 => (5, Cipher::Rc2(40)),
                _ => return None,
            };
            let mut key = make(1, key_len);
            if *kind == 4 {
                key.extend_from_within(..8); // two keys: the first is used again
            }
            cipher.run(&key, &make(2, 8), data, encrypt)
        }
        _ => None,
    }
}

fn pbes2(parameters: &[u8], password: Option<&str>, data: &[u8], encrypt: bool) -> Option<Vec<u8>> {
    let (0x30, kdf, rest) = der(parameters)? else { return None };
    let (0x30, scheme, _) = der(rest)? else { return None };
    let (6, [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 5, 0x0c], rest) = der(kdf)? else { return None };
    let (0x30, kdf, _) = der(rest)? else { return None };
    let (4, salt, rest) = der(kdf)? else { return None };
    let (2, turns, mut rest) = der(rest)? else { return None };
    if rest.first() == Some(&2) {
        rest = der(rest)?.2; // the key's length, which the cipher says too
    }
    let mut alg = Algorithm::Sha1;
    if let Some((0x30, prf, _)) = der(rest) {
        let (6, [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 2, which], _) = der(prf)? else { return None };
        alg = match which {
            7 => Algorithm::Sha1,
            9 => Algorithm::Sha256,
            10 => Algorithm::Sha384,
            11 => Algorithm::Sha512,
            _ => return None,
        };
    }
    let (6, oid, rest) = der(scheme)? else { return None };
    let (4, iv, _) = der(rest)? else { return None };
    let (key_len, cipher) = match oid {
        [0x60, 0x86, 0x48, 1, 0x65, 3, 4, 1, 2] => (16, Cipher::Aes),
        [0x60, 0x86, 0x48, 1, 0x65, 3, 4, 1, 22] => (24, Cipher::Aes),
        [0x60, 0x86, 0x48, 1, 0x65, 3, 4, 1, 42] => (32, Cipher::Aes),
        [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 3, 7] => (24, Cipher::Des3),
        _ => return None,
    };
    let key = pbkdf2(alg, password.unwrap_or_default().as_bytes(), salt, number(turns), key_len);
    cipher.run(&key, iv, data, encrypt)
}

enum Cipher {
    Aes,
    Des3,
    /// The key's effective bits.
    Rc2(usize),
}

impl Cipher {
    fn run(&self, key: &[u8], iv: &[u8], data: &[u8], encrypt: bool) -> Option<Vec<u8>> {
        let block = if matches!(self, Cipher::Aes) { 16 } else { 8 };
        let mut input = data.to_vec();
        if encrypt {
            let pad = block - input.len() % block;
            input.resize(input.len() + pad, pad as u8);
        }
        let mut out = match self {
            Cipher::Aes => rustclr_crypto::modes::cbc(key, iv, &input, encrypt)?,
            Cipher::Des3 => cbc(&des::TdesEde3::new_from_slice(key).ok()?, iv, &input, encrypt)?,
            Cipher::Rc2(bits) => cbc(&rc2::Rc2::new_with_eff_key_len(key, *bits), iv, &input, encrypt)?,
        };
        if !encrypt {
            let pad = *out.last()? as usize;
            if pad == 0 || pad > block || out[out.len() - pad..].iter().any(|b| *b as usize != pad) {
                return None;
            }
            out.truncate(out.len() - pad);
        }
        Some(out)
    }
}

/// CBC over a cipher of eight-byte blocks; `data` is whole blocks.
pub fn cbc<C>(cipher: &C, iv: &[u8], data: &[u8], encrypt: bool) -> Option<Vec<u8>>
where
    C: BlockEncrypt + BlockDecrypt + des::cipher::BlockSizeUser<BlockSize = des::cipher::consts::U8>,
{
    let mut last: [u8; 8] = iv.try_into().ok()?;
    if data.len() % 8 != 0 {
        return None;
    }
    let mut out = Vec::with_capacity(data.len());
    for piece in data.chunks_exact(8) {
        let mut block = GenericArray::clone_from_slice(piece);
        if encrypt {
            block.iter_mut().zip(last).for_each(|(b, l)| *b ^= l);
            cipher.encrypt_block(&mut block);
            last.copy_from_slice(&block);
        } else {
            cipher.decrypt_block(&mut block);
            block.iter_mut().zip(last).for_each(|(b, l)| *b ^= l);
            last.copy_from_slice(piece);
        }
        out.extend_from_slice(&block);
    }
    Some(out)
}

/// 3DES for the `TripleDES` class: whole blocks, mode 1 CBC, 2 ECB.
pub fn triple_des(key: &[u8], iv: &[u8], data: &[u8], mode: i32, encrypt: bool) -> Option<Vec<u8>> {
    let mut whole = key.to_vec();
    if key.len() == 16 {
        whole.extend_from_slice(&key[..8]);
    }
    let cipher = des::TdesEde3::new_from_slice(&whole).ok()?;
    match mode {
        1 => cbc(&cipher, iv, data, encrypt),
        _ => {
            let mut out = Vec::with_capacity(data.len());
            for piece in data.chunks_exact(8) {
                out.extend(cbc(&cipher, &[0; 8], piece, encrypt)?);
            }
            (data.len() % 8 == 0).then_some(out)
        }
    }
}

/// PKCS #12's own way from a password to a key (RFC 7292, appendix B): `id` 1
/// for a key, 2 for an IV, 3 for a MAC. No password is not an empty one: that
/// one still ends in its two zero bytes.
pub fn pkcs12_key(alg: Algorithm, password: Option<&str>, salt: &[u8], turns: u32, id: u8, len: usize) -> Vec<u8> {
    let v = alg.block_len();
    let secret: Vec<u8> = password.map(|p| p.encode_utf16().chain([0]).flat_map(u16::to_be_bytes).collect()).unwrap_or_default();
    let fill = |from: &[u8]| -> Vec<u8> {
        if from.is_empty() {
            return Vec::new();
        }
        from.iter().copied().cycle().take(from.len().div_ceil(v) * v).collect()
    };
    let mut input = [fill(salt), fill(&secret)].concat();
    let mut out = Vec::new();
    loop {
        let mut a = hash(alg, &[&vec![id; v][..], &input].concat());
        for _ in 1..turns.max(1) {
            a = hash(alg, &a);
        }
        out.extend_from_slice(&a);
        if out.len() >= len {
            out.truncate(len);
            return out;
        }
        // Every block of the input grows by the hash, repeated, plus one.
        let b: Vec<u8> = a.iter().copied().cycle().take(v).collect();
        for block in input.chunks_exact_mut(v) {
            let mut carry = 1u16;
            for (x, y) in block.iter_mut().zip(&b).rev() {
                carry += *x as u16 + *y as u16;
                *x = carry as u8;
                carry >>= 8;
            }
        }
    }
}

/// The MAC a PKCS #12 file is checked with.
pub fn pkcs12_mac(alg: Algorithm, password: Option<&str>, salt: &[u8], turns: u32, data: &[u8]) -> Vec<u8> {
    hmac(alg, &pkcs12_key(alg, password, salt, turns, 3, alg.digest_len()), data)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn known_keys() {
        // From OpenSSL's and Bouncy Castle's tests of this derivation.
        let salt = [0x0a, 0x58, 0xcf, 0x64, 0x53, 0x0d, 0x82, 0x3f];
        let key = pkcs12_key(Algorithm::Sha1, Some("smeg"), &salt, 1, 1, 24);
        assert_eq!(key[..8], [0x8a, 0xaa, 0xe6, 0x29, 0x7b, 0x6c, 0xb0, 0x46]);
        assert_eq!(pkcs12_key(Algorithm::Sha1, Some("smeg"), &salt, 1, 2, 8), [0x79, 0x99, 0x3d, 0xfe, 0x04, 0x8d, 0x3b, 0x76]);
    }

    #[test]
    fn there_and_back() {
        let oid3 = [0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 1, 0x0c, 1];
        for kind in [3u8, 4, 5, 6] {
            let mut body = vec![6, 10];
            body.extend(oid3);
            body.push(kind);
            body.extend([0x30, 13, 4, 8, 1, 2, 3, 4, 5, 6, 7, 8, 2, 1, 9]);
            let algorithm = [vec![0x30, body.len() as u8], body].concat();
            let sealed = run(&algorithm, Some("rahasia"), b"kebun raya bogor", true).unwrap();
            assert_eq!(run(&algorithm, Some("rahasia"), &sealed, false).unwrap(), b"kebun raya bogor");
            assert_ne!(run(&algorithm, Some("salah"), &sealed, false).as_deref(), Some(&b"kebun raya bogor"[..]));
        }
    }
}
