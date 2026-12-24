//! The natives behind `RSA`, `ECDsa` beyond P-256 and `ECDiffieHellman`
//! (RustBCL.Security `Asymmetric.cs`), on RustCrypto's crates: the ones
//! rustls-rustcrypto brings along, so they come with the feature `tls` and add
//! next to nothing to it.
//!
//! Keys travel in the encodings the C# side already has to read and write:
//! an RSA key as PKCS #1, a point of a curve as `04 X Y`, a secret number as
//! its bytes. `null` is "no": the C# side says what .NET says then.

use crate::prelude::*;
use crate::support::*;
use rustclr_core::{ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};

const PAL: &str = "System.Security.Cryptography.KeyPal::";
const ALL: [&str; 12] = [
    "RsaNew/1",
    "RsaSign/4",
    "RsaCheck/5",
    "RsaEncrypt/3",
    "RsaDecrypt/3",
    "EcNew/1",
    "EcPublic/2",
    "EcSign/3",
    "EcCheck/4",
    "EcShared/3",
    "Pbe/4",
    "Des3/5",
];

fn unsupported() -> ExecutionError {
    ExecutionError::exception(
        ClrExceptionKind::Managed("System.PlatformNotSupportedException".into()),
        "This algorithm is not part of this build of the runtime (feature `tls`).",
    )
}

pub(crate) fn register(interp: &mut Interpreter) {
    for name in ALL {
        let full: &'static str = Box::leak(format!("{PAL}{name}").into_boxed_str());
        match native(name) {
            Some(f) => interp.register_native(full, f),
            None => interp.register_native(full, |_, _| Err(unsupported())),
        };
    }
}

type Native = fn(&mut Interpreter, &[Value]) -> ExecResult<Option<Value>>;

#[cfg(not(feature = "tls"))]
fn native(_: &str) -> Option<Native> {
    None
}

#[cfg(feature = "tls")]
fn native(name: &str) -> Option<Native> {
    use with_keys::*;
    Some(match name {
        "RsaNew/1" => |i, a| {
            let bits = arg_i32(i, a, 0)? as usize;
            let made = i.blocking(|_| rsa_new(bits));
            give(i, made)
        },
        // (key, algorithm, hash, is it PSS)
        "RsaSign/4" => |i, a| {
            let (key, algorithm, hash, pss) = (arg_bytes(i, a, 0)?, arg_i32(i, a, 1)?, arg_bytes(i, a, 2)?, arg_bool(i, a, 3)?);
            let made = i.blocking(|_| rsa_sign(&key, algorithm, &hash, pss));
            give(i, made)
        },
        // (public key, algorithm, hash, signature, is it PSS)
        "RsaCheck/5" => |i, a| {
            let (key, algorithm, hash) = (arg_bytes(i, a, 0)?, arg_i32(i, a, 1)?, arg_bytes(i, a, 2)?);
            let (signature, pss) = (arg_bytes(i, a, 3)?, arg_bool(i, a, 4)?);
            Ok(Some(Value::I32(i.blocking(|_| rsa_check(&key, algorithm, &hash, &signature, pss)) as i32)))
        },
        // (public key, data, -1 PKCS #1 or the hash of OAEP)
        "RsaEncrypt/3" => |i, a| {
            let (key, data, padding) = (arg_bytes(i, a, 0)?, arg_bytes(i, a, 1)?, arg_i32(i, a, 2)?);
            let made = i.blocking(|_| rsa_encrypt(&key, &data, padding));
            give(i, made)
        },
        "RsaDecrypt/3" => |i, a| {
            let (key, data, padding) = (arg_bytes(i, a, 0)?, arg_bytes(i, a, 1)?, arg_i32(i, a, 2)?);
            let made = i.blocking(|_| rsa_decrypt(&key, &data, padding));
            give(i, made)
        },
        // The curve is named by its bits: 256 or 384.
        "EcNew/1" => |i, a| {
            let made = ec_new(arg_i32(i, a, 0)?);
            give(i, made)
        },
        "EcPublic/2" => |i, a| {
            let (bits, d) = (arg_i32(i, a, 0)?, arg_bytes(i, a, 1)?);
            give(i, ec_public(bits, &d))
        },
        "EcSign/3" => |i, a| {
            let (bits, d, hash) = (arg_i32(i, a, 0)?, arg_bytes(i, a, 1)?, arg_bytes(i, a, 2)?);
            give(i, ec_sign(bits, &d, &hash))
        },
        "EcCheck/4" => |i, a| {
            let (bits, q, hash, signature) = (arg_i32(i, a, 0)?, arg_bytes(i, a, 1)?, arg_bytes(i, a, 2)?, arg_bytes(i, a, 3)?);
            Ok(Some(Value::I32(ec_check(bits, &q, &hash, &signature) as i32)))
        },
        "EcShared/3" => |i, a| {
            let (bits, d, q) = (arg_i32(i, a, 0)?, arg_bytes(i, a, 1)?, arg_bytes(i, a, 2)?);
            give(i, ec_shared(bits, &d, &q))
        },
        // (algorithm, password, data, encrypt)
        "Pbe/4" => pbe,
        // (key, iv, data, 1 CBC or 2 ECB, encrypt)
        "Des3/5" => |i, a| {
            let (key, iv, data) = (arg_bytes(i, a, 0)?, arg_bytes(i, a, 1)?, arg_bytes(i, a, 2)?);
            let (mode, encrypt) = (arg_i32(i, a, 3)?, arg_bool(i, a, 4)?);
            give(i, crate::pbe::triple_des(&key, &iv, &data, mode, encrypt))
        },
        _ => return None,
    })
}

#[cfg(feature = "tls")]
fn give(i: &mut Interpreter, bytes: Option<Vec<u8>>) -> ExecResult<Option<Value>> {
    Ok(Some(match bytes {
        Some(b) => Value::Obj(byte_array(i, &b)),
        None => Value::Null,
    }))
}

/// A password argument: `null` is none at all.
#[cfg(feature = "tls")]
pub(crate) fn password(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<String>> {
    Ok(match arg_handle(i, a, at)?.is_null() {
        true => None,
        false => Some(arg_string(i, a, at)?),
    })
}

/// Password-based encryption; `RustBCL.Secure` binds it under a name of its own.
#[cfg(feature = "tls")]
pub(crate) fn pbe(i: &mut Interpreter, a: &[Value]) -> ExecResult<Option<Value>> {
    let (algorithm, password) = (arg_bytes(i, a, 0)?, password(i, a, 1)?);
    let (data, encrypt) = (arg_bytes(i, a, 2)?, arg_bool(i, a, 3)?);
    let made = i.blocking(|_| crate::pbe::run(&algorithm, password.as_deref(), &data, encrypt));
    give(i, made)
}

#[cfg(feature = "tls")]
mod with_keys {
    use super::*;
    use ::rsa::pkcs1::{DecodeRsaPrivateKey, DecodeRsaPublicKey, EncodeRsaPrivateKey};
    use ::rsa::rand_core::OsRng;
    use ::rsa::{Oaep, Pkcs1v15Encrypt, Pkcs1v15Sign, Pss, RsaPrivateKey, RsaPublicKey};
    use sha1::Sha1;
    use sha2::{Sha256, Sha384, Sha512};

    // The hash algorithms' numbers are rustclr-crypto's: 0 MD5, 1 SHA-1,
    // 2 SHA-256, 3 SHA-384, 4 SHA-512.

    /// What a PKCS #1 signature puts before the hash (RFC 8017, 9.2).
    fn pkcs1(algorithm: i32) -> Option<Pkcs1v15Sign> {
        let (len, prefix): (usize, &[u8]) = match algorithm {
            0 => (16, &[0x30, 0x20, 0x30, 0x0c, 6, 8, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 2, 5, 5, 0, 4, 0x10]),
            1 => (20, &[0x30, 0x21, 0x30, 9, 6, 5, 0x2b, 0x0e, 3, 2, 0x1a, 5, 0, 4, 0x14]),
            2 => (32, &[0x30, 0x31, 0x30, 0x0d, 6, 9, 0x60, 0x86, 0x48, 1, 0x65, 3, 4, 2, 1, 5, 0, 4, 0x20]),
            3 => (48, &[0x30, 0x41, 0x30, 0x0d, 6, 9, 0x60, 0x86, 0x48, 1, 0x65, 3, 4, 2, 2, 5, 0, 4, 0x30]),
            4 => (64, &[0x30, 0x51, 0x30, 0x0d, 6, 9, 0x60, 0x86, 0x48, 1, 0x65, 3, 4, 2, 3, 5, 0, 4, 0x40]),
            _ => return None,
        };
        Some(Pkcs1v15Sign { hash_len: Some(len), prefix: prefix.into() })
    }

    /// PSS as .NET does it: the salt is as long as the hash.
    fn pss(algorithm: i32) -> Option<Pss> {
        Some(match algorithm {
            1 => Pss::new_with_salt::<Sha1>(20),
            2 => Pss::new_with_salt::<Sha256>(32),
            3 => Pss::new_with_salt::<Sha384>(48),
            4 => Pss::new_with_salt::<Sha512>(64),
            _ => return None,
        })
    }

    fn oaep(algorithm: i32) -> Option<Oaep> {
        Some(match algorithm {
            1 => Oaep::new::<Sha1>(),
            2 => Oaep::new::<Sha256>(),
            3 => Oaep::new::<Sha384>(),
            4 => Oaep::new::<Sha512>(),
            _ => return None,
        })
    }

    pub fn rsa_new(bits: usize) -> Option<Vec<u8>> {
        RsaPrivateKey::new(&mut OsRng, bits).ok()?.to_pkcs1_der().ok().map(|d| d.as_bytes().to_vec())
    }

    pub fn rsa_sign(key: &[u8], algorithm: i32, hash: &[u8], is_pss: bool) -> Option<Vec<u8>> {
        let key = RsaPrivateKey::from_pkcs1_der(key).ok()?;
        match is_pss {
            true => key.sign_with_rng(&mut OsRng, pss(algorithm)?, hash).ok(),
            false => key.sign_with_rng(&mut OsRng, pkcs1(algorithm)?, hash).ok(),
        }
    }

    pub fn rsa_check(key: &[u8], algorithm: i32, hash: &[u8], signature: &[u8], is_pss: bool) -> bool {
        let Ok(key) = RsaPublicKey::from_pkcs1_der(key) else { return false };
        match is_pss {
            true => pss(algorithm).is_some_and(|p| key.verify(p, hash, signature).is_ok()),
            false => pkcs1(algorithm).is_some_and(|p| key.verify(p, hash, signature).is_ok()),
        }
    }

    pub fn rsa_encrypt(key: &[u8], data: &[u8], padding: i32) -> Option<Vec<u8>> {
        let key = RsaPublicKey::from_pkcs1_der(key).ok()?;
        match padding {
            -1 => key.encrypt(&mut OsRng, Pkcs1v15Encrypt, data).ok(),
            hash => key.encrypt(&mut OsRng, oaep(hash)?, data).ok(),
        }
    }

    pub fn rsa_decrypt(key: &[u8], data: &[u8], padding: i32) -> Option<Vec<u8>> {
        let key = RsaPrivateKey::from_pkcs1_der(key).ok()?;
        match padding {
            -1 => key.decrypt_blinded(&mut OsRng, Pkcs1v15Encrypt, data).ok(),
            hash => key.decrypt_blinded(&mut OsRng, oaep(hash)?, data).ok(),
        }
    }

    macro_rules! on_curve {
        ($curve:ident, $new:ident, $public:ident, $sign:ident, $check:ident, $shared:ident) => {
            fn $new() -> Vec<u8> {
                ::$curve::SecretKey::random(&mut OsRng).to_bytes().to_vec()
            }
            fn $public(d: &[u8]) -> Option<Vec<u8>> {
                use ::$curve::elliptic_curve::sec1::ToEncodedPoint;
                Some(::$curve::SecretKey::from_slice(d).ok()?.public_key().to_encoded_point(false).as_bytes().to_vec())
            }
            fn $sign(d: &[u8], hash: &[u8]) -> Option<Vec<u8>> {
                use ::$curve::ecdsa::signature::hazmat::PrehashSigner;
                let made: ::$curve::ecdsa::Signature = ::$curve::ecdsa::SigningKey::from_slice(d).ok()?.sign_prehash(hash).ok()?;
                Some(made.to_bytes().to_vec())
            }
            fn $check(q: &[u8], hash: &[u8], signature: &[u8]) -> bool {
                use ::$curve::ecdsa::signature::hazmat::PrehashVerifier;
                let key = ::$curve::ecdsa::VerifyingKey::from_sec1_bytes(q);
                let signature = ::$curve::ecdsa::Signature::from_slice(signature);
                matches!((key, signature), (Ok(k), Ok(s)) if k.verify_prehash(hash, &s).is_ok())
            }
            fn $shared(d: &[u8], q: &[u8]) -> Option<Vec<u8>> {
                let (d, q) = (::$curve::SecretKey::from_slice(d).ok()?, ::$curve::PublicKey::from_sec1_bytes(q).ok()?);
                let both = ::$curve::ecdh::diffie_hellman(d.to_nonzero_scalar(), q.as_affine());
                Some(both.raw_secret_bytes().to_vec())
            }
        };
    }
    on_curve!(p256, new_256, public_256, sign_256, check_256, shared_256);
    on_curve!(p384, new_384, public_384, sign_384, check_384, shared_384);

    pub fn ec_new(bits: i32) -> Option<Vec<u8>> {
        match bits {
            256 => Some(new_256()),
            384 => Some(new_384()),
            _ => None,
        }
    }
    pub fn ec_public(bits: i32, d: &[u8]) -> Option<Vec<u8>> {
        match bits {
            256 => public_256(d),
            384 => public_384(d),
            _ => None,
        }
    }
    pub fn ec_sign(bits: i32, d: &[u8], hash: &[u8]) -> Option<Vec<u8>> {
        match bits {
            256 => sign_256(d, hash),
            384 => sign_384(d, hash),
            _ => None,
        }
    }
    pub fn ec_check(bits: i32, q: &[u8], hash: &[u8], signature: &[u8]) -> bool {
        match bits {
            256 => check_256(q, hash, signature),
            384 => check_384(q, hash, signature),
            _ => false,
        }
    }
    pub fn ec_shared(bits: i32, d: &[u8], q: &[u8]) -> Option<Vec<u8>> {
        match bits {
            256 => shared_256(d, q),
            384 => shared_384(d, q),
            _ => None,
        }
    }

    #[cfg(test)]
    mod tests {
        use super::*;
        use ::rsa::pkcs1::EncodeRsaPublicKey;

        #[test]
        fn rsa_there_and_back() {
            let key = rsa_new(1024).unwrap();
            let public = RsaPrivateKey::from_pkcs1_der(&key).unwrap().to_public_key().to_pkcs1_der().unwrap().as_bytes().to_vec();
            let hash = [7u8; 32];
            for is_pss in [false, true] {
                let mut s = rsa_sign(&key, 2, &hash, is_pss).unwrap();
                assert!(rsa_check(&public, 2, &hash, &s, is_pss) && !rsa_check(&public, 2, &hash, &s, !is_pss));
                s[9] ^= 1;
                assert!(!rsa_check(&public, 2, &hash, &s, is_pss));
            }
            for padding in [-1, 1, 2] {
                let sealed = rsa_encrypt(&public, b"kebun raya", padding).unwrap();
                assert_eq!(rsa_decrypt(&key, &sealed, padding).unwrap(), b"kebun raya");
            }
            // SHA-512 leaves no room for a word in 1,024 bits
            assert!(rsa_encrypt(&public, b"kebun raya", 4).is_none());
        }

        #[test]
        fn curves_there_and_back() {
            for bits in [256, 384] {
                let (a, b) = (ec_new(bits).unwrap(), ec_new(bits).unwrap());
                let (qa, qb) = (ec_public(bits, &a).unwrap(), ec_public(bits, &b).unwrap());
                assert_eq!(qa.len(), bits as usize / 4 + 1);
                assert_eq!(ec_shared(bits, &a, &qb), ec_shared(bits, &b, &qa));
                let hash = vec![3u8; bits as usize / 8];
                let s = ec_sign(bits, &a, &hash).unwrap();
                assert!(ec_check(bits, &qa, &hash, &s) && !ec_check(bits, &qb, &hash, &s));
            }
        }
    }
}
