//! The natives behind `System.Security.Cryptography` (`RustBCL.Security`,
//! in C#).
//!
//! The C# side holds the framework's shapes (`SHA256`, `HMACSHA256`,
//! `IncrementalHash`, `Aes`, `AesGcm`, `RandomNumberGenerator`,
//! `Rfc2898DeriveBytes`, ...) and calls
//! `System.Security.Cryptography.CryptoPal`, whose methods are these, over
//! [`rustclr_crypto`]. A hash in progress is a state blob the C# object holds
//! (rustclr-crypto serialises it), so nothing here keeps per-object state and
//! an instance works from any thread. Randomness is the host's
//! ([`rustclr_core::Host::random_bytes`]); without one, `Random` answers false
//! and the C# side throws rather than hand out predictable bytes.

use crate::support::*;
use rustclr_core::{ArrayStorage, ClrArray, ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_crypto::digest::{Algorithm, Hasher, Hmac};
use rustclr_gc::Handle;

#[allow(unused_imports)]
use crate::prelude::*;

const P: &str = "System.Security.Cryptography.CryptoPal::";

fn alg(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Algorithm> {
    let n = arg_i32(i, a, at)?;
    Algorithm::from_index(n)
        .ok_or_else(|| ExecutionError::exception(ClrExceptionKind::Argument, format!("unknown hash algorithm {n}")))
}

/// `count` bytes of a `byte[]` from `offset`, bounds-checked.
fn range(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Vec<u8>> {
    let h: Handle = arg_handle(i, a, at)?;
    let offset = arg_i32(i, a, at + 1)?;
    let count = arg_i32(i, a, at + 2)?;
    if h.is_null() {
        return Err(ExecutionError::exception(ClrExceptionKind::ArgumentNull, "Value cannot be null. (Parameter 'data')"));
    }
    let len = i.heap.with::<ClrArray, _>(h, |arr| arr.storage.len()).unwrap_or(0);
    if offset < 0 || count < 0 || offset as usize + count as usize > len {
        return Err(out_of_range("count"));
    }
    let (o, c) = (offset as usize, count as usize);
    Ok(i.heap
        .with::<ClrArray, _>(h, |arr| match &arr.storage {
            ArrayStorage::U8(v) => v[o..o + c].to_vec(),
            other => (o..o + c).map(|k| other.get(k).and_then(|v| v.as_i32()).unwrap_or(0) as u8).collect(),
        })
        .unwrap_or_default())
}

/// A `byte[]` argument that may be null (null reads as `None`).
fn maybe_bytes(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Option<Vec<u8>>> {
    if arg_handle(i, a, at)?.is_null() {
        return Ok(None);
    }
    arg_bytes(i, a, at).map(Some)
}

fn bytes_or_null(i: &mut Interpreter, b: Option<Vec<u8>>) -> ExecResult<Option<Value>> {
    Ok(Some(match b {
        Some(b) => Value::Obj(byte_array(i, &b)),
        None => Value::Null,
    }))
}

fn bad_state() -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidOperation, "corrupt hash state")
}

pub fn register(interp: &mut Interpreter) {
    let key = |m: &str| format!("{P}{m}");

    interp.register_native(key("Hash(int,byte[],int,int)"), |i, a| {
        let alg = alg(i, a, 0)?;
        let data = range(i, a, 1)?;
        let d = rustclr_crypto::digest::hash(alg, &data);
        bytes_or_null(i, Some(d))
    });
    interp.register_native(key("Hmac(int,byte[],byte[],int,int)"), |i, a| {
        let alg = alg(i, a, 0)?;
        let k = arg_bytes(i, a, 1)?;
        let data = range(i, a, 2)?;
        let d = rustclr_crypto::digest::hmac(alg, &k, &data);
        bytes_or_null(i, Some(d))
    });
    interp.register_native(key("Begin(int,byte[])"), |i, a| {
        let alg = alg(i, a, 0)?;
        let state = match maybe_bytes(i, a, 1)? {
            Some(k) => Hmac::new(alg, &k).save(),
            None => Hasher::new(alg).save(),
        };
        bytes_or_null(i, Some(state))
    });
    interp.register_native(key("Update(byte[],bool,byte[],int,int)"), |i, a| {
        let state = arg_bytes(i, a, 0)?;
        let keyed = arg_bool(i, a, 1)?;
        let data = range(i, a, 2)?;
        let next = if keyed {
            let mut m = Hmac::load(&state).ok_or_else(bad_state)?;
            m.update(&data);
            m.save()
        } else {
            let mut h = Hasher::load(&state).ok_or_else(bad_state)?;
            h.update(&data);
            h.save()
        };
        bytes_or_null(i, Some(next))
    });
    interp.register_native(key("Finish(byte[],bool)"), |i, a| {
        let state = arg_bytes(i, a, 0)?;
        let keyed = arg_bool(i, a, 1)?;
        let d = if keyed {
            Hmac::load(&state).ok_or_else(bad_state)?.finish()
        } else {
            Hasher::load(&state).ok_or_else(bad_state)?.finish()
        };
        bytes_or_null(i, Some(d))
    });
    interp.register_native(key("Pbkdf2(int,byte[],byte[],int,int)"), |i, a| {
        let alg = alg(i, a, 0)?;
        let password = arg_bytes(i, a, 1)?;
        let salt = arg_bytes(i, a, 2)?;
        let iterations = arg_i32(i, a, 3)?.max(1) as u32;
        let length = arg_i32(i, a, 4)?.max(0) as usize;
        // A high iteration count is seconds of work: let collections proceed.
        let d = i.blocking(|_| rustclr_crypto::digest::pbkdf2(alg, &password, &salt, iterations, length));
        bytes_or_null(i, Some(d))
    });
    interp.register_native(key("Random(byte[])"), |i, a| {
        let h = arg_handle(i, a, 0)?;
        let len = i.heap.with::<ClrArray, _>(h, |arr| arr.storage.len()).unwrap_or(0);
        let mut buf = vec![0u8; len];
        if !i.host.random_bytes(&mut buf) {
            return Ok(Some(Value::I32(0)));
        }
        fill_byte_array(i, h, &buf);
        Ok(Some(Value::I32(1)))
    });
    interp.register_native(key("Aes(byte[],byte[],byte[],int,bool)"), |i, a| {
        let k = arg_bytes(i, a, 0)?;
        let iv = maybe_bytes(i, a, 1)?;
        let data = arg_bytes(i, a, 2)?;
        let mode = arg_i32(i, a, 3)?;
        let encrypt = arg_bool(i, a, 4)?;
        let r = match (mode, iv) {
            (1, Some(iv)) => rustclr_crypto::modes::cbc(&k, &iv, &data, encrypt),
            (2, _) => rustclr_crypto::modes::ecb(&k, &data, encrypt),
            _ => None,
        };
        bytes_or_null(i, r)
    });
    interp.register_native(key("GcmEncrypt(byte[],byte[],byte[],byte[])"), |i, a| {
        let k = arg_bytes(i, a, 0)?;
        let nonce = arg_bytes(i, a, 1)?;
        let plain = arg_bytes(i, a, 2)?;
        let aad = arg_bytes(i, a, 3)?;
        let r = rustclr_crypto::modes::gcm_encrypt(&k, &nonce, &aad, &plain).map(|(mut c, tag)| {
            c.extend_from_slice(&tag);
            c
        });
        bytes_or_null(i, r)
    });
    interp.register_native(key("GcmDecrypt(byte[],byte[],byte[],byte[],byte[])"), |i, a| {
        let k = arg_bytes(i, a, 0)?;
        let nonce = arg_bytes(i, a, 1)?;
        let cipher = arg_bytes(i, a, 2)?;
        let tag = arg_bytes(i, a, 3)?;
        let aad = arg_bytes(i, a, 4)?;
        let r = rustclr_crypto::modes::gcm_decrypt(&k, &nonce, &aad, &cipher, &tag);
        bytes_or_null(i, r)
    });
    // ECDSA P-256 and RSA PKCS#1 v1.5 verification (rustclr-crypto::p256).
    // Big-integer work: run outside the interpreter's lock.
    interp.register_native(key("EcGenerate()"), |i, _a| {
        for _ in 0..16 {
            let mut r = [0u8; 32];
            if !i.host.random_bytes(&mut r) {
                return Ok(Some(Value::Null));
            }
            if let Some(d) = rustclr_crypto::p256::private_from_random(&r) {
                return bytes_or_null(i, Some(d.to_vec()));
            }
        }
        Ok(Some(Value::Null))
    });
    interp.register_native(key("EcPublic(byte[])"), |i, a| {
        let d = arg_bytes(i, a, 0)?;
        let q = i.blocking(|_| rustclr_crypto::p256::public_key(&d));
        bytes_or_null(i, q)
    });
    interp.register_native(key("EcSign(byte[],byte[])"), |i, a| {
        let d = arg_bytes(i, a, 0)?;
        let h = arg_bytes(i, a, 1)?;
        let sig = i.blocking(|_| rustclr_crypto::p256::sign_hash(&d, &h));
        bytes_or_null(i, sig)
    });
    interp.register_native(key("EcVerify(byte[],byte[],byte[])"), |i, a| {
        let q = arg_bytes(i, a, 0)?;
        let h = arg_bytes(i, a, 1)?;
        let sig = arg_bytes(i, a, 2)?;
        let ok = i.blocking(|_| rustclr_crypto::p256::verify_hash(&q, &h, &sig));
        Ok(Some(Value::I32(ok as i32)))
    });
    interp.register_native(key("RsaVerify(byte[],byte[],int,byte[],byte[])"), |i, a| {
        let n = arg_bytes(i, a, 0)?;
        let e = arg_bytes(i, a, 1)?;
        let algorithm = alg(i, a, 2)?;
        let h = arg_bytes(i, a, 3)?;
        let sig = arg_bytes(i, a, 4)?;
        let ok = i.blocking(|_| rustclr_crypto::p256::rsa_verify_pkcs1(&n, &e, algorithm, &h, &sig));
        Ok(Some(Value::I32(ok as i32)))
    });
}
