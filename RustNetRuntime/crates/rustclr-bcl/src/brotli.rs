//! The native half of `BrotliStream`, `BrotliEncoder` and `BrotliDecoder`
//! (RustBCL.IO `Compression.cs`): whole buffers both ways through the `brotli`
//! crate, on this crate's own allocator so that it works without `std`.

use crate::prelude::*;
use crate::support::*;
use ::brotli::enc::backward_references::BrotliEncoderMode;
use ::brotli::enc::encode::{BrotliEncoderOperation, BrotliEncoderParameter, BrotliEncoderStateStruct};
use ::brotli::{Allocator, BrotliDecompressStream, BrotliResult, BrotliState, SliceWrapper, SliceWrapperMut};
use rustclr_core::{ExecutionError, Interpreter, Value};

const PAL: &str = "System.IO.Compression.BrotliPal::";

/// What the crate allocates: a boxed slice of anything.
#[derive(Clone, Copy, Default)]
struct Heap;

struct Block<T>(Box<[T]>);

impl<T> Default for Block<T> {
    fn default() -> Self {
        Block(Vec::new().into_boxed_slice())
    }
}

impl<T> SliceWrapper<T> for Block<T> {
    fn slice(&self) -> &[T] {
        &self.0
    }
}

impl<T> SliceWrapperMut<T> for Block<T> {
    fn slice_mut(&mut self) -> &mut [T] {
        &mut self.0
    }
}

impl<T: Clone + Default> Allocator<T> for Heap {
    type AllocatedMemory = Block<T>;
    fn alloc_cell(&mut self, len: usize) -> Block<T> {
        Block(vec![T::default(); len].into_boxed_slice())
    }
    fn free_cell(&mut self, _: Block<T>) {}
}

impl ::brotli::enc::BrotliAlloc for Heap {}

pub(crate) fn register(interp: &mut Interpreter) {
    // Compress(byte[] data, int offset, int count, int quality 0-11, int window 10-24) -> byte[]
    interp.register_native(Box::leak(format!("{PAL}Compress/5").into_boxed_str()), |i, a| {
        let data = crate::compression::range(i, a)?;
        let (quality, window) = (arg_i32(i, a, 3)?.clamp(0, 11) as u32, arg_i32(i, a, 4)?.clamp(10, 24) as u32);
        let out = compress(&data, quality, window)
            .ok_or_else(|| ExecutionError::exception(rustclr_core::ClrExceptionKind::InvalidOperation, "The Brotli encoder failed."))?;
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // Decompress(byte[] data, int offset, int count, int[] state) -> byte[]:
    // state[0] = 1 finished, 2 the input ends early, 0 not valid; state[1] =
    // the input bytes it took.
    interp.register_native(Box::leak(format!("{PAL}Decompress/4").into_boxed_str()), |i, a| {
        let data = crate::compression::range(i, a)?;
        let (out, state, used) = decompress(&data);
        let slot = arg_handle(i, a, 3)?;
        i.heap.with_mut::<rustclr_core::ClrArray, _>(slot, |arr| {
            if let rustclr_core::ArrayStorage::I32(v) = &mut arr.storage {
                if let [first, second, ..] = v.as_mut_slice() {
                    *first = state;
                    *second = used as i32;
                }
            }
        });
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
}

fn compress(data: &[u8], quality: u32, window: u32) -> Option<Vec<u8>> {
    let mut state = BrotliEncoderStateStruct::new(Heap);
    state.set_parameter(BrotliEncoderParameter::BROTLI_PARAM_QUALITY, quality);
    state.set_parameter(BrotliEncoderParameter::BROTLI_PARAM_LGWIN, window);
    state.set_parameter(BrotliEncoderParameter::BROTLI_PARAM_MODE, BrotliEncoderMode::BROTLI_MODE_GENERIC as u32);
    state.set_parameter(BrotliEncoderParameter::BROTLI_PARAM_SIZE_HINT, data.len().min(u32::MAX as usize) as u32);
    let mut out = Vec::with_capacity(data.len() / 2 + 64);
    let mut piece = vec![0u8; 64 * 1024];
    let (mut left, mut at) = (data.len(), 0usize);
    loop {
        let (mut room, mut written) = (piece.len(), 0usize);
        let ok = state.compress_stream(
            BrotliEncoderOperation::BROTLI_OPERATION_FINISH,
            &mut left,
            data,
            &mut at,
            &mut room,
            &mut piece,
            &mut written,
            &mut None,
            &mut |_, _, _, _| (),
        );
        out.extend_from_slice(&piece[..written]);
        if !ok {
            return None;
        }
        if state.is_finished() {
            return Some(out);
        }
    }
}

fn decompress(data: &[u8]) -> (Vec<u8>, i32, usize) {
    let mut state = BrotliState::new_strict(Heap, Heap, Heap);
    let mut out = Vec::with_capacity(data.len() * 3);
    let mut piece = vec![0u8; 64 * 1024];
    let (mut left, mut at, mut total) = (data.len(), 0usize, 0usize);
    loop {
        let (mut room, mut written) = (piece.len(), 0usize);
        let result =
            BrotliDecompressStream(&mut left, &mut at, data, &mut room, &mut written, &mut piece, &mut total, &mut state);
        out.extend_from_slice(&piece[..written]);
        match result {
            BrotliResult::ResultSuccess => return (out, 1, at),
            BrotliResult::NeedsMoreInput => return (out, 2, at),
            BrotliResult::NeedsMoreOutput => {}
            BrotliResult::ResultFailure => return (out, 0, at),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn both_ways() {
        let text: Vec<u8> = (0..200_000u32).map(|n| b"Kebun Raya Bogor, "[(n % 18) as usize] ^ (n / 5000) as u8).collect();
        for quality in [0, 1, 4, 9, 11] {
            let small = compress(&text, quality, 22).unwrap();
            assert!(small.len() < text.len() / 4, "quality {quality}: {}", small.len());
            assert_eq!(decompress(&small), (text.clone(), 1, small.len()));
            assert_eq!(decompress(&small[..small.len() / 2]).1, 2);
        }
        assert_eq!(decompress(&compress(&[], 4, 22).unwrap()).0, Vec::<u8>::new());
        assert_eq!(decompress(&[0xFF; 40]).1, 0);
    }
}
