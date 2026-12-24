// Nothing of the processor's own is offered: a library that asks takes the way
// it has for every other machine. What it would have done with the vectors is
// never reached, so only the questions are here (and the sizes, for its locals).

namespace System.Numerics
{
#pragma warning disable CS0169
    public static class Vector { public static bool IsHardwareAccelerated => false; }
    public readonly struct Vector<T>
    {
        readonly ulong _0, _1;
        public static bool IsSupported => typeof(T).IsPrimitive && typeof(T) != typeof(bool) && typeof(T) != typeof(char);
        public static int Count => 16 / System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        public static Vector<T> Zero => default;
    }
#pragma warning restore CS0169
}

namespace System.Runtime.Intrinsics
{
#pragma warning disable CS0169, CS0649 // the fields are the size
    public static class Vector64 { public static bool IsHardwareAccelerated => false; }
    public readonly struct Vector64<T>
    {
        readonly ulong _0;
        public static bool IsSupported => typeof(T).IsPrimitive && typeof(T) != typeof(bool) && typeof(T) != typeof(char);
        public static int Count => 8 / System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        public static Vector64<T> Zero => default;
    }
    public static class Vector128 { public static bool IsHardwareAccelerated => false; }
    public readonly struct Vector128<T>
    {
        readonly ulong _0, _1;
        public static bool IsSupported => typeof(T).IsPrimitive && typeof(T) != typeof(bool) && typeof(T) != typeof(char);
        public static int Count => 16 / System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        public static Vector128<T> Zero => default;
    }
    public static class Vector256 { public static bool IsHardwareAccelerated => false; }
    public readonly struct Vector256<T>
    {
        readonly ulong _0, _1, _2, _3;
        public static bool IsSupported => typeof(T).IsPrimitive && typeof(T) != typeof(bool) && typeof(T) != typeof(char);
        public static int Count => 32 / System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        public static Vector256<T> Zero => default;
    }
    public static class Vector512 { public static bool IsHardwareAccelerated => false; }
    public readonly struct Vector512<T>
    {
        readonly ulong _0, _1, _2, _3, _4, _5, _6, _7;
        public static bool IsSupported => typeof(T).IsPrimitive && typeof(T) != typeof(bool) && typeof(T) != typeof(char);
        public static int Count => 64 / System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        public static Vector512<T> Zero => default;
    }
#pragma warning restore CS0169, CS0649
}

namespace System.Runtime.Intrinsics.Wasm
{
    public abstract class PackedSimd { public static bool IsSupported => false; }
}

namespace System.Runtime.Intrinsics.Arm
{
    public abstract class AdvSimd : ArmBase { public new static bool IsSupported => false;
        public abstract class Arm64 : ArmBase.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Aes : ArmBase { public new static bool IsSupported => false;
        public abstract class Arm64 : ArmBase.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class ArmBase { public static bool IsSupported => false;
        public abstract class Arm64 { public static bool IsSupported => false; }
    }
    public abstract class Crc32 : ArmBase { public new static bool IsSupported => false;
        public abstract class Arm64 : ArmBase.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Dp : AdvSimd { public new static bool IsSupported => false;
        public abstract class Arm64 : AdvSimd.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Rdm : AdvSimd { public new static bool IsSupported => false;
        public abstract class Arm64 : AdvSimd.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Sha1 : ArmBase { public new static bool IsSupported => false;
        public abstract class Arm64 : ArmBase.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Sha256 : ArmBase { public new static bool IsSupported => false;
        public abstract class Arm64 : ArmBase.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Sve : AdvSimd { public new static bool IsSupported => false;
        public abstract class Arm64 : AdvSimd.Arm64 { public new static bool IsSupported => false; }
    }
    public abstract class Sve2 : Sve { public new static bool IsSupported => false;
        public abstract class Arm64 : Sve.Arm64 { public new static bool IsSupported => false; }
    }
}

namespace System.Runtime.Intrinsics.X86
{
    public abstract class X86Base { public static bool IsSupported => false;
        public abstract class X64 { public static bool IsSupported => false; }
    }
    public abstract class Aes : Sse2 { public new static bool IsSupported => false;
        public abstract class X64 : Sse2.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx : Sse42 { public new static bool IsSupported => false;
        public abstract class X64 : Sse42.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx2 : Avx { public new static bool IsSupported => false;
        public abstract class X64 : Avx.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx10v1 : Avx2 { public new static bool IsSupported => false;
        public abstract class X64 : Avx2.X64 { public new static bool IsSupported => false; }
        public abstract class V512 : Avx512BW { public new static bool IsSupported => false;
            public new abstract class X64 : Avx512BW.X64 { public new static bool IsSupported => false; }
        }
    }
    public abstract class Avx10v2 : Avx10v1 { public new static bool IsSupported => false;
        public abstract class X64 : Avx10v1.X64 { public new static bool IsSupported => false; }
        public abstract class V512 : Avx10v1.V512 { public new static bool IsSupported => false;
            public new abstract class X64 : Avx10v1.V512.X64 { public new static bool IsSupported => false; }
        }
    }
    public abstract class AvxVnniInt8 : Avx2 { public new static bool IsSupported => false;
        public abstract class X64 : Avx2.X64 { public new static bool IsSupported => false; }
        public abstract class V512 { public static bool IsSupported => false; }
    }
    public abstract class AvxVnniInt16 : Avx2 { public new static bool IsSupported => false;
        public abstract class X64 : Avx2.X64 { public new static bool IsSupported => false; }
        public abstract class V512 { public static bool IsSupported => false; }
    }
    public abstract class Avx512BW : Avx512F { public new static bool IsSupported => false;
        public abstract class VL : Avx512F.VL { public new static bool IsSupported => false; }
        public abstract class X64 : Avx512F.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx512CD : Avx512F { public new static bool IsSupported => false;
        public abstract class VL : Avx512F.VL { public new static bool IsSupported => false; }
        public abstract class X64 : Avx512F.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx512DQ : Avx512F { public new static bool IsSupported => false;
        public abstract class VL : Avx512F.VL { public new static bool IsSupported => false; }
        public abstract class X64 : Avx512F.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx512F : Avx2 { public new static bool IsSupported => false;
        public abstract class VL { public static bool IsSupported => false; }
        public abstract class X64 : Avx2.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx512Vbmi : Avx512BW { public new static bool IsSupported => false;
        public abstract class VL : Avx512BW.VL { public new static bool IsSupported => false; }
        public abstract class X64 : Avx512BW.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Avx512Vbmi2 : Avx512Vbmi { public new static bool IsSupported => false;
        public abstract class VL : Avx512Vbmi.VL { public new static bool IsSupported => false; }
        public abstract class X64 : Avx512Vbmi.X64 { public new static bool IsSupported => false; }
    }
    public abstract class AvxVnni : Avx2 { public new static bool IsSupported => false;
        public abstract class X64 : Avx2.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Bmi1 : X86Base { public new static bool IsSupported => false;
        public abstract class X64 : X86Base.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Bmi2 : X86Base { public new static bool IsSupported => false;
        public abstract class X64 : X86Base.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Fma : Avx { public new static bool IsSupported => false;
        public abstract class X64 : Avx.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Gfni : Sse41 { public new static bool IsSupported => false;
        public abstract class X64 : Sse41.X64 { public new static bool IsSupported => false; }
        public abstract class V256 { public static bool IsSupported => false; }
        public abstract class V512 { public static bool IsSupported => false; }
    }
    public abstract class Lzcnt : X86Base { public new static bool IsSupported => false;
        public abstract class X64 : X86Base.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Pclmulqdq : Sse2 { public new static bool IsSupported => false;
        public abstract class X64 : Sse2.X64 { public new static bool IsSupported => false; }
        public abstract class V256 { public static bool IsSupported => false; }
        public abstract class V512 { public static bool IsSupported => false; }
    }
    public abstract class Popcnt : Sse42 { public new static bool IsSupported => false;
        public abstract class X64 : Sse42.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Sse : X86Base { public new static bool IsSupported => false;
        public abstract class X64 : X86Base.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Sse2 : Sse { public new static bool IsSupported => false;
        public abstract class X64 : Sse.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Sse3 : Sse2 { public new static bool IsSupported => false;
        public abstract class X64 : Sse2.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Sse41 : Ssse3 { public new static bool IsSupported => false;
        public abstract class X64 : Ssse3.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Sse42 : Sse41 { public new static bool IsSupported => false;
        public abstract class X64 : Sse41.X64 { public new static bool IsSupported => false; }
    }
    public abstract class Ssse3 : Sse3 { public new static bool IsSupported => false;
        public abstract class X64 : Sse3.X64 { public new static bool IsSupported => false; }
    }
    public abstract class X86Serialize : X86Base { public new static bool IsSupported => false;
        public abstract class X64 : X86Base.X64 { public new static bool IsSupported => false; }
    }
}
