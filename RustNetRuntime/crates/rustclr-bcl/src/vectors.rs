//! `System.Numerics.Vector<T>`: eight bytes of lanes at a time, for
//! `managed/RustBCL.Types/Vectors.cs`. Lanes one by one in C# made a dot product
//! sixty times as slow as the plain loop it was meant to be faster than.

use crate::numerics::{max_f64, min_f64};
use crate::support::*;
use rustclr_core::{Interpreter, Value};

pub fn register(interp: &mut Interpreter) {
    interp.register_native("System.Numerics.Halves::Do(int,ulong,ulong)", |i, a| {
        let (what, x, y) = (arg_i64(i, a, 0)?, arg_i64(i, a, 1)? as u64, arg_i64(i, a, 2)? as u64);
        Ok(Some(Value::I64(half(what as u32, x, y) as i64)))
    });
}

/// `what` is the operation, plus sixteen times the type of a lane.
fn half(what: u32, x: u64, y: u64) -> u64 {
    macro_rules! lanes {
        ($t:ty, $all:expr, |$a:ident, $b:ident| $add:expr, $sub:expr, $mul:expr, $div:expr, $max:expr, $min:expr) => {{
            const N: usize = 8 / core::mem::size_of::<$t>();
            const W: usize = core::mem::size_of::<$t>();
            let (x, y) = (x.to_le_bytes(), y.to_le_bytes());
            let lane = |v: &[u8; 8], n: usize| <$t>::from_le_bytes(v[n * W..n * W + W].try_into().unwrap());
            let mask = |yes: bool| if yes { $all } else { <$t>::from_le_bytes([0; W]) };
            let mut out = [0u8; 8];
            if what & 15 == 9 {
                // Every lane of both, added up.
                let mut sum = <$t>::from_le_bytes([0; W]);
                for v in [&x, &y] {
                    for n in 0..N {
                        let ($a, $b) = (sum, lane(v, n));
                        sum = $add;
                    }
                }
                out[..W].copy_from_slice(&sum.to_le_bytes());
                return u64::from_le_bytes(out);
            }
            for n in 0..N {
                let ($a, $b) = (lane(&x, n), lane(&y, n));
                let r: $t = match what & 15 {
                    0 => $add,
                    1 => $sub,
                    2 => $mul,
                    3 => $div,
                    4 => $max,
                    5 => $min,
                    6 => mask($a == $b),
                    7 => mask($a < $b),
                    _ => mask($a <= $b),
                };
                out[n * W..n * W + W].copy_from_slice(&r.to_le_bytes());
            }
            u64::from_le_bytes(out)
        }};
    }
    macro_rules! whole {
        ($t:ty) => {
            lanes!($t, !0, |a, b| a.wrapping_add(b), a.wrapping_sub(b), a.wrapping_mul(b), a.checked_div(b).unwrap_or(0), a.max(b), a.min(b))
        };
    }
    match what >> 4 {
        0 => lanes!(f32, f32::from_bits(!0), |a, b| a + b, a - b, a * b, a / b, max_f64(a as f64, b as f64) as f32, min_f64(a as f64, b as f64) as f32),
        1 => lanes!(f64, f64::from_bits(!0), |a, b| a + b, a - b, a * b, a / b, max_f64(a, b), min_f64(a, b)),
        2 => whole!(i8),
        3 => whole!(u8),
        4 => whole!(i16),
        5 => whole!(u16),
        6 => whole!(i32),
        7 => whole!(u32),
        8 => whole!(i64),
        _ => whole!(u64),
    }
}

#[cfg(test)]
mod tests {
    use super::half;

    fn floats(x: f32, y: f32) -> u64 {
        x.to_bits() as u64 | (y.to_bits() as u64) << 32
    }

    #[test]
    fn lanes_do_not_touch() {
        assert_eq!(half(0, floats(1.5, -2.0), floats(0.25, 8.0)), floats(1.75, 6.0));
        assert_eq!(half(2, floats(1.5, -2.0), floats(2.0, 8.0)), floats(3.0, -16.0));
        assert_eq!(half(3 << 4, 0xFF, 0x0101), 0x0100, "a byte wraps in its own lane");
        assert_eq!(half(3 << 4 | 1, 0, 1), 0xFF);
        assert_eq!(half(6 << 4 | 7, 5 | 9 << 32, 6 | 9 << 32), 0xFFFF_FFFF, "less in the first lane only");
        assert_eq!(half(6, floats(1.0, f32::NAN), floats(1.0, f32::NAN)), 0xFFFF_FFFF, "NaN is not itself");
        assert_eq!(half(9, floats(1.0, 2.0), floats(3.0, 4.0)), 10f32.to_bits() as u64);
        assert_eq!(half(5 << 4 | 9, u64::MAX, u64::MAX), 0xFFF8, "eight lanes of -1");
    }
}
