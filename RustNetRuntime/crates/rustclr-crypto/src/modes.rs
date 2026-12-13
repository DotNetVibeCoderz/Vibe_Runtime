//! The block-cipher modes `System.Security.Cryptography` exposes beyond CTR:
//! CBC and ECB (whole blocks — padding is the managed side's job, because
//! .NET lets the caller choose it) and GCM (NIST SP 800-38D).
//!
//! `aes.rs` explains why this crate prefers CTR. These exist for
//! compatibility: a .NET program that encrypts with `Aes.Create()` in CBC
//! mode, or decrypts a file another program wrote that way, has to run. ECB
//! is offered because `Aes.EncryptEcb` exists and some formats (key wrap
//! building blocks, test vectors) use single-block ECB — not as advice.

use crate::aes::Aes;
use alloc::vec::Vec;

/// CBC over whole blocks; `None` for a bad key, IV or a length that is not a
/// multiple of 16.
pub fn cbc(key: &[u8], iv: &[u8], data: &[u8], encrypt: bool) -> Option<Vec<u8>> {
    let aes = Aes::new(key)?;
    if iv.len() != 16 || data.len() % 16 != 0 {
        return None;
    }
    let mut prev = [0u8; 16];
    prev.copy_from_slice(iv);
    let mut out = Vec::with_capacity(data.len());
    for chunk in data.chunks(16) {
        let mut block = [0u8; 16];
        block.copy_from_slice(chunk);
        if encrypt {
            for k in 0..16 {
                block[k] ^= prev[k];
            }
            aes.encrypt_block(&mut block);
            prev = block;
        } else {
            let cipher = block;
            aes.decrypt_block(&mut block);
            for k in 0..16 {
                block[k] ^= prev[k];
            }
            prev = cipher;
        }
        out.extend_from_slice(&block);
    }
    Some(out)
}

/// ECB over whole blocks.
pub fn ecb(key: &[u8], data: &[u8], encrypt: bool) -> Option<Vec<u8>> {
    let aes = Aes::new(key)?;
    if data.len() % 16 != 0 {
        return None;
    }
    let mut out = Vec::with_capacity(data.len());
    for chunk in data.chunks(16) {
        let mut block = [0u8; 16];
        block.copy_from_slice(chunk);
        if encrypt { aes.encrypt_block(&mut block) } else { aes.decrypt_block(&mut block) }
        out.extend_from_slice(&block);
    }
    Some(out)
}

/// Multiplication in GF(2^128) as GCM defines it (bit-reflected).
fn gf_mul(x: u128, y: u128) -> u128 {
    let r: u128 = 0xE1 << 120;
    let mut z = 0u128;
    let mut v = y;
    for i in 0..128 {
        if (x >> (127 - i)) & 1 == 1 {
            z ^= v;
        }
        v = if v & 1 == 1 { (v >> 1) ^ r } else { v >> 1 };
    }
    z
}

fn ghash(h: u128, aad: &[u8], cipher: &[u8]) -> u128 {
    let mut y = 0u128;
    for part in [aad, cipher] {
        for chunk in part.chunks(16) {
            let mut b = [0u8; 16];
            b[..chunk.len()].copy_from_slice(chunk);
            y = gf_mul(y ^ u128::from_be_bytes(b), h);
        }
    }
    let lens = ((aad.len() as u128 * 8) << 64) | (cipher.len() as u128 * 8);
    gf_mul(y ^ lens, h)
}

fn gcm_core(aes: &Aes, nonce: &[u8], aad: &[u8], data: &[u8], encrypt: bool) -> (Vec<u8>, [u8; 16]) {
    let mut hb = [0u8; 16];
    aes.encrypt_block(&mut hb);
    let h = u128::from_be_bytes(hb);
    let j0: u128 = if nonce.len() == 12 {
        let mut b = [0u8; 16];
        b[..12].copy_from_slice(nonce);
        b[15] = 1;
        u128::from_be_bytes(b)
    } else {
        ghash(h, &[], nonce)
    };
    let mut out = Vec::with_capacity(data.len());
    let mut counter = j0;
    for chunk in data.chunks(16) {
        counter = (counter & !0xFFFF_FFFFu128) | ((counter as u32).wrapping_add(1) as u128);
        let mut ks = counter.to_be_bytes();
        aes.encrypt_block(&mut ks);
        for (k, b) in chunk.iter().enumerate() {
            out.push(b ^ ks[k]);
        }
    }
    let cipher: &[u8] = if encrypt { &out } else { data };
    let s = ghash(h, aad, cipher);
    let mut tag = j0.to_be_bytes();
    aes.encrypt_block(&mut tag);
    let t = u128::from_be_bytes(tag) ^ s;
    (out, t.to_be_bytes())
}

/// AES-GCM encryption: ciphertext and the full 16-byte tag.
pub fn gcm_encrypt(key: &[u8], nonce: &[u8], aad: &[u8], plain: &[u8]) -> Option<(Vec<u8>, [u8; 16])> {
    let aes = Aes::new(key)?;
    if nonce.is_empty() {
        return None;
    }
    Some(gcm_core(&aes, nonce, aad, plain, true))
}

/// AES-GCM decryption; `None` when the tag (any length 12..=16, compared in
/// constant time over its length) does not match.
pub fn gcm_decrypt(key: &[u8], nonce: &[u8], aad: &[u8], cipher: &[u8], tag: &[u8]) -> Option<Vec<u8>> {
    let aes = Aes::new(key)?;
    if nonce.is_empty() || tag.len() < 12 || tag.len() > 16 {
        return None;
    }
    let (plain, expect) = gcm_core(&aes, nonce, aad, cipher, false);
    crate::hmac::constant_time_eq(&expect[..tag.len()], tag).then_some(plain)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::sha256::hex;

    fn unhex(s: &str) -> Vec<u8> {
        (0..s.len()).step_by(2).map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap()).collect()
    }

    #[test]
    fn aes_192_and_decrypt_fips197() {
        // FIPS 197 appendix C.2 (AES-192) and C.3 (AES-256), both directions.
        let plain = unhex("00112233445566778899aabbccddeeff");
        for (key, cipher) in [
            ("000102030405060708090a0b0c0d0e0f1011121314151617", "dda97ca4864cdfe06eaf70a0ec0d7191"),
            ("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f", "8ea2b7ca516745bfeafc49904b496089"),
            ("000102030405060708090a0b0c0d0e0f", "69c4e0d86a7b0430d8cdb78070b4c55a"),
        ] {
            let e = ecb(&unhex(key), &plain, true).unwrap();
            assert_eq!(hex(&e), cipher);
            assert_eq!(ecb(&unhex(key), &e, false).unwrap(), plain);
        }
    }

    #[test]
    fn cbc_sp800_38a() {
        // SP 800-38A F.2.1, first two blocks.
        let key = unhex("2b7e151628aed2a6abf7158809cf4f3c");
        let iv = unhex("000102030405060708090a0b0c0d0e0f");
        let plain = unhex("6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e51");
        let c = cbc(&key, &iv, &plain, true).unwrap();
        assert_eq!(hex(&c), "7649abac8119b246cee98e9b12e9197d5086cb9b507219ee95db113a917678b2");
        assert_eq!(cbc(&key, &iv, &c, false).unwrap(), plain);
    }

    #[test]
    fn gcm_vectors() {
        // GCM spec test case 4 (AES-128, 96-bit IV, AAD).
        let key = unhex("feffe9928665731c6d6a8f9467308308");
        let iv = unhex("cafebabefacedbaddecaf888");
        let plain = unhex("d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39");
        let aad = unhex("feedfacedeadbeeffeedfacedeadbeefabaddad2");
        let (c, tag) = gcm_encrypt(&key, &iv, &aad, &plain).unwrap();
        assert_eq!(hex(&c), "42831ec2217774244b7221b784d0d49ce3aa212f2c02a4e035c17e2329aca12e21d514b25466931c7d8f6a5aac84aa051ba30b396a0aac973d58e091");
        assert_eq!(hex(&tag), "5bc94fbc3221a5db94fae95ae7121a47");
        assert_eq!(gcm_decrypt(&key, &iv, &aad, &c, &tag).unwrap(), plain);
        let mut bad = tag;
        bad[0] ^= 1;
        assert!(gcm_decrypt(&key, &iv, &aad, &c, &bad).is_none());
        // Test case 1: empty everything.
        let (_, t) = gcm_encrypt(&[0u8; 16], &[0u8; 12], &[], &[]).unwrap();
        assert_eq!(hex(&t), "58e2fccefa7e3061367f1d57a4e7455a");
    }
}
