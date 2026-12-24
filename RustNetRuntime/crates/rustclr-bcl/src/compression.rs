//! The native half of `System.IO.Compression` (RustBCL.IO `Compression.cs`):
//! raw DEFLATE (RFC 1951) both ways through `miniz_oxide`, and the CRC-32 /
//! Adler-32 checksums gzip, zlib and zip need -- a byte loop in interpreted C#
//! would cost a second per megabyte.
//!
//! The streams, the gzip / zlib framing, `ZipArchive` and `System.Formats.Tar`
//! are C#; they hand whole buffers here.

use crate::prelude::*;
use crate::support::*;
use rustclr_core::{ExecResult, ExecutionError, Interpreter, Value};

const PAL: &str = "System.IO.Compression.DeflatePal::";

pub(crate) fn register(interp: &mut Interpreter) {
    // Deflate(byte[] data, int offset, int count, int level 0-10) -> byte[]
    interp.register_native(Box::leak(format!("{PAL}Deflate/4").into_boxed_str()), |i, a| {
        let data = range(i, a)?;
        let level = arg_i32(i, a, 3)?.clamp(0, 10) as u8;
        let out = miniz_oxide::deflate::compress_to_vec(&data, level);
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // Inflate(byte[] data, int offset, int count) -> byte[]; throws on bad data.
    interp.register_native(Box::leak(format!("{PAL}Inflate/3").into_boxed_str()), |i, a| {
        let data = range(i, a)?;
        match miniz_oxide::inflate::decompress_to_vec(&data) {
            Ok(out) => Ok(Some(Value::Obj(byte_array(i, &out)))),
            Err(e) => Err(invalid_data(format!(
                "The archive entry was compressed using an unsupported compression method, or the data is corrupt ({:?}).",
                e.status
            ))),
        }
    });
    // InflateMember(byte[] data, int offset, int count, int[] used) -> byte[]:
    // one DEFLATE stream from the start; used[0] = input bytes it took (a gzip
    // member is followed by its trailer and maybe another member).
    interp.register_native(Box::leak(format!("{PAL}InflateMember/4").into_boxed_str()), |i, a| {
        let data = range(i, a)?;
        let (out, used) = inflate_prefix(&data).map_err(invalid_data)?;
        let slot = arg_handle(i, a, 3)?;
        if !slot.is_null() {
            i.heap.with_mut::<rustclr_core::ClrArray, _>(slot, |arr| {
                if let rustclr_core::ArrayStorage::I32(v) = &mut arr.storage {
                    if let Some(first) = v.first_mut() {
                        *first = used as i32;
                    }
                }
            });
        }
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // Crc32(uint crc, byte[] data, int offset, int count) -> uint
    interp.register_native(Box::leak(format!("{PAL}Crc32/4").into_boxed_str()), |i, a| {
        let crc = arg_i32(i, a, 0)? as u32;
        let data = arg_bytes(i, a, 1)?;
        let (off, count) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
        let slice = data.get(off..off.saturating_add(count)).ok_or_else(out_of_range)?;
        Ok(Some(Value::I32(crc32(crc, slice) as i32)))
    });
    // Adler32(uint adler, byte[] data, int offset, int count) -> uint
    interp.register_native(Box::leak(format!("{PAL}Adler32/4").into_boxed_str()), |i, a| {
        let adler = arg_i32(i, a, 0)? as u32;
        let data = arg_bytes(i, a, 1)?;
        let (off, count) = (arg_i32(i, a, 2)?.max(0) as usize, arg_i32(i, a, 3)?.max(0) as usize);
        let slice = data.get(off..off.saturating_add(count)).ok_or_else(out_of_range)?;
        Ok(Some(Value::I32(adler32(adler, slice) as i32)))
    });
}

pub(crate) fn range(i: &mut Interpreter, a: &[Value]) -> ExecResult<Vec<u8>> {
    let data = arg_bytes(i, a, 0)?;
    let off = arg_i32(i, a, 1)?;
    let count = arg_i32(i, a, 2)?;
    if off < 0 || count < 0 || off as usize + count as usize > data.len() {
        return Err(out_of_range());
    }
    Ok(data[off as usize..off as usize + count as usize].to_vec())
}

fn out_of_range() -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::ArgumentOutOfRange, "Offset and length were out of bounds for the array.")
}

fn invalid_data(message: String) -> ExecutionError {
    ExecutionError::exception(rustclr_core::ClrExceptionKind::Managed("System.IO.InvalidDataException".into()), message)
}

/// Inflates one DEFLATE stream from the start of `data`, returning the output
/// and how many input bytes it took (the rest belongs to the container).
fn inflate_prefix(data: &[u8]) -> Result<(Vec<u8>, usize), String> {
    use miniz_oxide::inflate::core::{decompress, inflate_flags, DecompressorOxide};
    use miniz_oxide::inflate::TINFLStatus;
    let mut state = DecompressorOxide::new();
    let mut out: Vec<u8> = vec![0; data.len().saturating_mul(3).max(1024)];
    let (mut in_pos, mut out_pos) = (0usize, 0usize);
    loop {
        let flags = inflate_flags::TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF;
        let (status, read, written) = decompress(&mut state, &data[in_pos..], &mut out, out_pos, flags);
        in_pos += read;
        out_pos += written;
        match status {
            TINFLStatus::Done => {
                out.truncate(out_pos);
                return Ok((out, in_pos));
            }
            TINFLStatus::HasMoreOutput => {
                let grow = out.len();
                out.resize(out.len() + grow, 0);
            }
            other => return Err(format!("The compressed data is corrupt ({other:?}).")),
        }
    }
}

/// CRC-32 (IEEE, reflected, as zip and gzip use), continuing from `crc`.
pub(crate) fn crc32(crc: u32, data: &[u8]) -> u32 {
    static TABLE: [u32; 256] = {
        let mut t = [0u32; 256];
        let mut n = 0;
        while n < 256 {
            let mut c = n as u32;
            let mut k = 0;
            while k < 8 {
                c = if c & 1 != 0 { 0xEDB8_8320 ^ (c >> 1) } else { c >> 1 };
                k += 1;
            }
            t[n] = c;
            n += 1;
        }
        t
    };
    let mut c = !crc;
    for &b in data {
        c = TABLE[((c ^ b as u32) & 0xFF) as usize] ^ (c >> 8);
    }
    !c
}

/// Adler-32 (zlib), continuing from `adler` (1 to start).
pub(crate) fn adler32(adler: u32, data: &[u8]) -> u32 {
    let (mut a, mut b) = (adler & 0xFFFF, adler >> 16);
    for chunk in data.chunks(5552) {
        for &x in chunk {
            a += x as u32;
            b += a;
        }
        a %= 65521;
        b %= 65521;
    }
    (b << 16) | a
}

#[cfg(test)]
mod tests {
    #[test]
    fn checksums_match_the_known_vectors() {
        assert_eq!(super::crc32(0, b"123456789"), 0xCBF4_3926);
        assert_eq!(super::adler32(1, b"Wikipedia"), 0x11E6_0398);
    }

    #[test]
    fn a_member_reports_where_it_ends() {
        let packed = miniz_oxide::deflate::compress_to_vec(b"daun daun daun", 6);
        let mut data = packed.clone();
        data.extend_from_slice(b"TRAILER");
        let (out, used) = super::inflate_prefix(&data).unwrap();
        assert_eq!(out, b"daun daun daun");
        assert_eq!(used, packed.len());
    }
}
