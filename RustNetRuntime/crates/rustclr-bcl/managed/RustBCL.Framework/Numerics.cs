// System.Numerics: the vector, matrix and quaternion value types, in plain C#.
// The formulas are the ones the .NET reference implementation documents; no
// SIMD, which an interpreter could not use anyway.

namespace System.Numerics
{
    public static class BitOperations
    {
        public static uint RoundUpToPowerOf2(uint value)
        {
            if (value == 0) return 1;
            value--;
            value |= value >> 1; value |= value >> 2; value |= value >> 4;
            value |= value >> 8; value |= value >> 16;
            return value + 1;
        }

        public static ulong RoundUpToPowerOf2(ulong value)
        {
            if (value == 0) return 1;
            value--;
            value |= value >> 1; value |= value >> 2; value |= value >> 4;
            value |= value >> 8; value |= value >> 16; value |= value >> 32;
            return value + 1;
        }

        public static bool IsPow2(ulong value) => value != 0 && (value & (value - 1)) == 0;
        public static bool IsPow2(nint value) => value > 0 && (value & (value - 1)) == 0;
        public static bool IsPow2(nuint value) => value != 0 && (value & (value - 1)) == 0;
        public static nuint RoundUpToPowerOf2(nuint value) => (nuint)RoundUpToPowerOf2((ulong)value);
        public static int PopCount(nuint value) => PopCount((ulong)value);
        public static int LeadingZeroCount(nuint value) => LeadingZeroCount((ulong)value);
        public static int TrailingZeroCount(long value) => TrailingZeroCount((ulong)value);
        public static int TrailingZeroCount(nint value) => TrailingZeroCount((ulong)(long)value);
        public static int TrailingZeroCount(nuint value) => TrailingZeroCount((ulong)value);
        public static int Log2(nuint value) => Log2((ulong)value);
        public static nuint RotateLeft(nuint value, int offset) => (nuint)RotateLeft((ulong)value, offset);
        public static nuint RotateRight(nuint value, int offset) => (nuint)RotateRight((ulong)value, offset);

        // Castagnoli's polynomial, as the processors that have an instruction for it.
        public static uint Crc32C(uint crc, byte data)
        {
            crc ^= data;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0x82F63B78u : crc >> 1;
            return crc;
        }
        public static uint Crc32C(uint crc, ushort data) => Crc32C(Crc32C(crc, (byte)data), (byte)(data >> 8));
        public static uint Crc32C(uint crc, uint data) => Crc32C(Crc32C(crc, (ushort)data), (ushort)(data >> 16));
        public static uint Crc32C(uint crc, ulong data) => Crc32C(Crc32C(crc, (uint)data), (uint)(data >> 32));

        public static bool IsPow2(int value) => value > 0 && (value & (value - 1)) == 0;
        public static bool IsPow2(uint value) => value != 0 && (value & (value - 1)) == 0;
        public static bool IsPow2(long value) => value > 0 && (value & (value - 1)) == 0;

        public static int PopCount(uint value)
        {
            int n = 0;
            while (value != 0) { value &= value - 1; n++; }
            return n;
        }

        public static int PopCount(ulong value)
        {
            int n = 0;
            while (value != 0) { value &= value - 1; n++; }
            return n;
        }

        public static int LeadingZeroCount(uint value)
        {
            if (value == 0) return 32;
            int n = 0;
            while ((value & 0x80000000u) == 0) { value <<= 1; n++; }
            return n;
        }

        public static int LeadingZeroCount(ulong value)
        {
            if (value == 0) return 64;
            int n = 0;
            while ((value & 0x8000000000000000ul) == 0) { value <<= 1; n++; }
            return n;
        }

        public static int TrailingZeroCount(uint value)
        {
            if (value == 0) return 32;
            int n = 0;
            while ((value & 1) == 0) { value >>= 1; n++; }
            return n;
        }

        public static int TrailingZeroCount(int value) => TrailingZeroCount((uint)value);

        public static int TrailingZeroCount(ulong value)
        {
            if (value == 0) return 64;
            int n = 0;
            while ((value & 1) == 0) { value >>= 1; n++; }
            return n;
        }

        public static int Log2(uint value) => value == 0 ? 0 : 31 - LeadingZeroCount(value);
        public static int Log2(ulong value) => value == 0 ? 0 : 63 - LeadingZeroCount(value);
        public static uint RotateLeft(uint value, int offset) => (value << offset) | (value >> (32 - offset));
        public static ulong RotateLeft(ulong value, int offset) => (value << offset) | (value >> (64 - offset));
        public static uint RotateRight(uint value, int offset) => (value >> offset) | (value << (32 - offset));
        public static ulong RotateRight(ulong value, int offset) => (value >> offset) | (value << (64 - offset));
    }

    public struct Vector2 : IEquatable<Vector2>
    {
        public float X;
        public float Y;

        public Vector2(float value) { X = value; Y = value; }
        public Vector2(float x, float y) { X = x; Y = y; }

        public static Vector2 Zero => default;
        public static Vector2 One => new Vector2(1f);
        public static Vector2 UnitX => new Vector2(1f, 0f);
        public static Vector2 UnitY => new Vector2(0f, 1f);

        public float Length() => MathF.Sqrt(X * X + Y * Y);
        public float LengthSquared() => X * X + Y * Y;

        public static Vector2 Abs(Vector2 v) => new Vector2(MathF.Abs(v.X), MathF.Abs(v.Y));
        public static Vector2 Add(Vector2 a, Vector2 b) => a + b;
        public static Vector2 Subtract(Vector2 a, Vector2 b) => a - b;
        public static Vector2 Multiply(Vector2 a, float s) => a * s;
        public static Vector2 Multiply(Vector2 a, Vector2 b) => a * b;
        public static Vector2 Divide(Vector2 a, float s) => a / s;
        public static Vector2 Negate(Vector2 a) => -a;
        public static Vector2 Min(Vector2 a, Vector2 b) => new Vector2(a.X < b.X ? a.X : b.X, a.Y < b.Y ? a.Y : b.Y);
        public static Vector2 Max(Vector2 a, Vector2 b) => new Vector2(a.X > b.X ? a.X : b.X, a.Y > b.Y ? a.Y : b.Y);
        public static Vector2 Clamp(Vector2 v, Vector2 min, Vector2 max) => Min(Max(v, min), max);
        public static float Distance(Vector2 a, Vector2 b) => (a - b).Length();
        public static float DistanceSquared(Vector2 a, Vector2 b) => (a - b).LengthSquared();
        public static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t) => a + (b - a) * t;
        public static Vector2 Normalize(Vector2 v) => v / v.Length();
        public static Vector2 SquareRoot(Vector2 v) => new Vector2(MathF.Sqrt(v.X), MathF.Sqrt(v.Y));
        public static Vector2 Reflect(Vector2 v, Vector2 n) => v - 2f * Dot(v, n) * n;

        public static Vector2 Transform(Vector2 p, Matrix3x2 m) =>
            new Vector2(p.X * m.M11 + p.Y * m.M21 + m.M31, p.X * m.M12 + p.Y * m.M22 + m.M32);

        public static Vector2 Transform(Vector2 p, Matrix4x4 m) =>
            new Vector2(p.X * m.M11 + p.Y * m.M21 + m.M41, p.X * m.M12 + p.Y * m.M22 + m.M42);

        public static Vector2 Transform(Vector2 v, Quaternion q)
        {
            Vector3 r = Vector3.Transform(new Vector3(v.X, v.Y, 0f), q);
            return new Vector2(r.X, r.Y);
        }

        public static Vector2 TransformNormal(Vector2 n, Matrix3x2 m) =>
            new Vector2(n.X * m.M11 + n.Y * m.M21, n.X * m.M12 + n.Y * m.M22);

        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.X + b.X, a.Y + b.Y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.X - b.X, a.Y - b.Y);
        public static Vector2 operator *(Vector2 a, Vector2 b) => new Vector2(a.X * b.X, a.Y * b.Y);
        public static Vector2 operator *(Vector2 a, float s) => new Vector2(a.X * s, a.Y * s);
        public static Vector2 operator *(float s, Vector2 a) => new Vector2(a.X * s, a.Y * s);
        public static Vector2 operator /(Vector2 a, Vector2 b) => new Vector2(a.X / b.X, a.Y / b.Y);
        public static Vector2 operator /(Vector2 a, float s) => new Vector2(a.X / s, a.Y / s);
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.X, -a.Y);
        public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);

        public bool Equals(Vector2 other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is Vector2 v && Equals(v);
        public override int GetHashCode() => X.GetHashCode() * 31 + Y.GetHashCode();
        public override string ToString() => "<" + X + ", " + Y + ">";
    }

    public struct Vector3 : IEquatable<Vector3>
    {
        public float X;
        public float Y;
        public float Z;

        public Vector3(float value) { X = value; Y = value; Z = value; }
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public Vector3(Vector2 v, float z) { X = v.X; Y = v.Y; Z = z; }

        public static Vector3 Zero => default;
        public static Vector3 One => new Vector3(1f);
        public static Vector3 UnitX => new Vector3(1f, 0f, 0f);
        public static Vector3 UnitY => new Vector3(0f, 1f, 0f);
        public static Vector3 UnitZ => new Vector3(0f, 0f, 1f);

        public float Length() => MathF.Sqrt(LengthSquared());
        public float LengthSquared() => X * X + Y * Y + Z * Z;

        public static Vector3 Abs(Vector3 v) => new Vector3(MathF.Abs(v.X), MathF.Abs(v.Y), MathF.Abs(v.Z));
        public static Vector3 Add(Vector3 a, Vector3 b) => a + b;
        public static Vector3 Subtract(Vector3 a, Vector3 b) => a - b;
        public static Vector3 Multiply(Vector3 a, float s) => a * s;
        public static Vector3 Multiply(Vector3 a, Vector3 b) => a * b;
        public static Vector3 Divide(Vector3 a, float s) => a / s;
        public static Vector3 Negate(Vector3 a) => -a;
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(a.X < b.X ? a.X : b.X, a.Y < b.Y ? a.Y : b.Y, a.Z < b.Z ? a.Z : b.Z);
        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(a.X > b.X ? a.X : b.X, a.Y > b.Y ? a.Y : b.Y, a.Z > b.Z ? a.Z : b.Z);
        public static Vector3 Clamp(Vector3 v, Vector3 min, Vector3 max) => Min(Max(v, min), max);
        public static float Distance(Vector3 a, Vector3 b) => (a - b).Length();
        public static float DistanceSquared(Vector3 a, Vector3 b) => (a - b).LengthSquared();
        public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new Vector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
        public static Vector3 Normalize(Vector3 v) => v / v.Length();
        public static Vector3 SquareRoot(Vector3 v) => new Vector3(MathF.Sqrt(v.X), MathF.Sqrt(v.Y), MathF.Sqrt(v.Z));
        public static Vector3 Reflect(Vector3 v, Vector3 n) => v - 2f * Dot(v, n) * n;

        public static Vector3 Transform(Vector3 p, Matrix4x4 m) => new Vector3(
            p.X * m.M11 + p.Y * m.M21 + p.Z * m.M31 + m.M41,
            p.X * m.M12 + p.Y * m.M22 + p.Z * m.M32 + m.M42,
            p.X * m.M13 + p.Y * m.M23 + p.Z * m.M33 + m.M43);

        public static Vector3 TransformNormal(Vector3 n, Matrix4x4 m) => new Vector3(
            n.X * m.M11 + n.Y * m.M21 + n.Z * m.M31,
            n.X * m.M12 + n.Y * m.M22 + n.Z * m.M32,
            n.X * m.M13 + n.Y * m.M23 + n.Z * m.M33);

        public static Vector3 Transform(Vector3 v, Quaternion q)
        {
            float x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
            float wx2 = q.W * x2, wy2 = q.W * y2, wz2 = q.W * z2;
            float xx2 = q.X * x2, xy2 = q.X * y2, xz2 = q.X * z2;
            float yy2 = q.Y * y2, yz2 = q.Y * z2, zz2 = q.Z * z2;
            return new Vector3(
                v.X * (1f - yy2 - zz2) + v.Y * (xy2 - wz2) + v.Z * (xz2 + wy2),
                v.X * (xy2 + wz2) + v.Y * (1f - xx2 - zz2) + v.Z * (yz2 - wx2),
                v.X * (xz2 - wy2) + v.Y * (yz2 + wx2) + v.Z * (1f - xx2 - yy2));
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator *(Vector3 a, Vector3 b) => new Vector3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static Vector3 operator *(Vector3 a, float s) => new Vector3(a.X * s, a.Y * s, a.Z * s);
        public static Vector3 operator *(float s, Vector3 a) => new Vector3(a.X * s, a.Y * s, a.Z * s);
        public static Vector3 operator /(Vector3 a, Vector3 b) => new Vector3(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
        public static Vector3 operator /(Vector3 a, float s) => new Vector3(a.X / s, a.Y / s, a.Z / s);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.X, -a.Y, -a.Z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);

        public bool Equals(Vector3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Vector3 v && Equals(v);
        public override int GetHashCode() => (X.GetHashCode() * 31 + Y.GetHashCode()) * 31 + Z.GetHashCode();
        public override string ToString() => "<" + X + ", " + Y + ", " + Z + ">";
    }

    public struct Vector4 : IEquatable<Vector4>
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public Vector4(float value) { X = value; Y = value; Z = value; W = value; }
        public Vector4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Vector4(Vector3 v, float w) { X = v.X; Y = v.Y; Z = v.Z; W = w; }
        public Vector4(Vector2 v, float z, float w) { X = v.X; Y = v.Y; Z = z; W = w; }

        public static Vector4 Zero => default;
        public static Vector4 One => new Vector4(1f);

        public float Length() => MathF.Sqrt(LengthSquared());
        public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;

        public static Vector4 Abs(Vector4 v) => new Vector4(MathF.Abs(v.X), MathF.Abs(v.Y), MathF.Abs(v.Z), MathF.Abs(v.W));
        public static Vector4 Min(Vector4 a, Vector4 b) => new Vector4(a.X < b.X ? a.X : b.X, a.Y < b.Y ? a.Y : b.Y, a.Z < b.Z ? a.Z : b.Z, a.W < b.W ? a.W : b.W);
        public static Vector4 Max(Vector4 a, Vector4 b) => new Vector4(a.X > b.X ? a.X : b.X, a.Y > b.Y ? a.Y : b.Y, a.Z > b.Z ? a.Z : b.Z, a.W > b.W ? a.W : b.W);
        public static Vector4 Clamp(Vector4 v, Vector4 min, Vector4 max) => Min(Max(v, min), max);
        public static float Distance(Vector4 a, Vector4 b) => (a - b).Length();
        public static float DistanceSquared(Vector4 a, Vector4 b) => (a - b).LengthSquared();
        public static float Dot(Vector4 a, Vector4 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        public static Vector4 Lerp(Vector4 a, Vector4 b, float t) => a + (b - a) * t;
        public static Vector4 Normalize(Vector4 v) => v / v.Length();

        public static Vector4 Transform(Vector4 v, Matrix4x4 m) => new Vector4(
            v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31 + v.W * m.M41,
            v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32 + v.W * m.M42,
            v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33 + v.W * m.M43,
            v.X * m.M14 + v.Y * m.M24 + v.Z * m.M34 + v.W * m.M44);

        public static Vector4 Transform(Vector3 v, Matrix4x4 m) => Transform(new Vector4(v, 1f), m);
        public static Vector4 Transform(Vector2 v, Matrix4x4 m) => Transform(new Vector4(v, 0f, 1f), m);

        public static Vector4 operator +(Vector4 a, Vector4 b) => new Vector4(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
        public static Vector4 operator -(Vector4 a, Vector4 b) => new Vector4(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
        public static Vector4 operator *(Vector4 a, Vector4 b) => new Vector4(a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W);
        public static Vector4 operator *(Vector4 a, float s) => new Vector4(a.X * s, a.Y * s, a.Z * s, a.W * s);
        public static Vector4 operator *(float s, Vector4 a) => a * s;
        public static Vector4 operator /(Vector4 a, Vector4 b) => new Vector4(a.X / b.X, a.Y / b.Y, a.Z / b.Z, a.W / b.W);
        public static Vector4 operator /(Vector4 a, float s) => new Vector4(a.X / s, a.Y / s, a.Z / s, a.W / s);
        public static Vector4 operator -(Vector4 a) => new Vector4(-a.X, -a.Y, -a.Z, -a.W);
        public static bool operator ==(Vector4 a, Vector4 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
        public static bool operator !=(Vector4 a, Vector4 b) => !(a == b);

        public bool Equals(Vector4 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);
        public override bool Equals(object obj) => obj is Vector4 v && Equals(v);
        public override int GetHashCode() => ((X.GetHashCode() * 31 + Y.GetHashCode()) * 31 + Z.GetHashCode()) * 31 + W.GetHashCode();
        public override string ToString() => "<" + X + ", " + Y + ", " + Z + ", " + W + ">";
    }

    public struct Quaternion : IEquatable<Quaternion>
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public Quaternion(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Quaternion(Vector3 v, float w) { X = v.X; Y = v.Y; Z = v.Z; W = w; }

        public static Quaternion Identity => new Quaternion(0f, 0f, 0f, 1f);
        public bool IsIdentity => X == 0f && Y == 0f && Z == 0f && W == 1f;

        public float Length() => MathF.Sqrt(LengthSquared());
        public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;

        public static Quaternion Normalize(Quaternion q)
        {
            float inv = 1f / q.Length();
            return new Quaternion(q.X * inv, q.Y * inv, q.Z * inv, q.W * inv);
        }

        public static Quaternion Conjugate(Quaternion q) => new Quaternion(-q.X, -q.Y, -q.Z, q.W);

        public static Quaternion Inverse(Quaternion q)
        {
            float inv = 1f / q.LengthSquared();
            return new Quaternion(-q.X * inv, -q.Y * inv, -q.Z * inv, q.W * inv);
        }

        public static float Dot(Quaternion a, Quaternion b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

        public static Quaternion CreateFromAxisAngle(Vector3 axis, float angle)
        {
            float h = angle * 0.5f, s = MathF.Sin(h);
            return new Quaternion(axis.X * s, axis.Y * s, axis.Z * s, MathF.Cos(h));
        }

        public static Quaternion CreateFromYawPitchRoll(float yaw, float pitch, float roll)
        {
            float sr = MathF.Sin(roll * 0.5f), cr = MathF.Cos(roll * 0.5f);
            float sp = MathF.Sin(pitch * 0.5f), cp = MathF.Cos(pitch * 0.5f);
            float sy = MathF.Sin(yaw * 0.5f), cy = MathF.Cos(yaw * 0.5f);
            return new Quaternion(
                cy * sp * cr + sy * cp * sr,
                sy * cp * cr - cy * sp * sr,
                cy * cp * sr - sy * sp * cr,
                cy * cp * cr + sy * sp * sr);
        }

        public static Quaternion Concatenate(Quaternion value1, Quaternion value2) => value2 * value1;

        public static Quaternion Lerp(Quaternion a, Quaternion b, float t)
        {
            float t1 = 1f - t;
            Quaternion r = Dot(a, b) >= 0f
                ? new Quaternion(t1 * a.X + t * b.X, t1 * a.Y + t * b.Y, t1 * a.Z + t * b.Z, t1 * a.W + t * b.W)
                : new Quaternion(t1 * a.X - t * b.X, t1 * a.Y - t * b.Y, t1 * a.Z - t * b.Z, t1 * a.W - t * b.W);
            return Normalize(r);
        }

        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            float cos = Dot(a, b);
            bool flip = false;
            if (cos < 0f) { flip = true; cos = -cos; }
            float s1, s2;
            if (cos > 1f - 1e-6f) { s1 = 1f - t; s2 = flip ? -t : t; }
            else
            {
                float omega = MathF.Acos(cos), inv = 1f / MathF.Sin(omega);
                s1 = MathF.Sin((1f - t) * omega) * inv;
                s2 = flip ? -MathF.Sin(t * omega) * inv : MathF.Sin(t * omega) * inv;
            }
            return new Quaternion(s1 * a.X + s2 * b.X, s1 * a.Y + s2 * b.Y, s1 * a.Z + s2 * b.Z, s1 * a.W + s2 * b.W);
        }

        public static Quaternion operator +(Quaternion a, Quaternion b) => new Quaternion(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
        public static Quaternion operator -(Quaternion a, Quaternion b) => new Quaternion(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
        public static Quaternion operator -(Quaternion a) => new Quaternion(-a.X, -a.Y, -a.Z, -a.W);
        public static Quaternion operator *(Quaternion a, float s) => new Quaternion(a.X * s, a.Y * s, a.Z * s, a.W * s);

        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            float cx = a.Y * b.Z - a.Z * b.Y, cy = a.Z * b.X - a.X * b.Z, cz = a.X * b.Y - a.Y * b.X;
            float dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            return new Quaternion(
                a.X * b.W + b.X * a.W + cx,
                a.Y * b.W + b.Y * a.W + cy,
                a.Z * b.W + b.Z * a.W + cz,
                a.W * b.W - dot);
        }

        public static Quaternion operator /(Quaternion a, Quaternion b) => a * Inverse(b);
        public static bool operator ==(Quaternion a, Quaternion b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);

        public bool Equals(Quaternion other) => this == other;
        public override bool Equals(object obj) => obj is Quaternion q && Equals(q);
        public override int GetHashCode() => ((X.GetHashCode() * 31 + Y.GetHashCode()) * 31 + Z.GetHashCode()) * 31 + W.GetHashCode();
        public override string ToString() => "{X:" + X + " Y:" + Y + " Z:" + Z + " W:" + W + "}";
    }

    public struct Matrix3x2 : IEquatable<Matrix3x2>
    {
        public float M11, M12;
        public float M21, M22;
        public float M31, M32;

        public Matrix3x2(float m11, float m12, float m21, float m22, float m31, float m32)
        {
            M11 = m11; M12 = m12; M21 = m21; M22 = m22; M31 = m31; M32 = m32;
        }

        public static Matrix3x2 Identity => new Matrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
        public bool IsIdentity => M11 == 1f && M12 == 0f && M21 == 0f && M22 == 1f && M31 == 0f && M32 == 0f;

        public Vector2 Translation
        {
            get => new Vector2(M31, M32);
            set { M31 = value.X; M32 = value.Y; }
        }

        public static Matrix3x2 CreateTranslation(float x, float y) => new Matrix3x2(1f, 0f, 0f, 1f, x, y);
        public static Matrix3x2 CreateTranslation(Vector2 p) => CreateTranslation(p.X, p.Y);
        public static Matrix3x2 CreateScale(float s) => new Matrix3x2(s, 0f, 0f, s, 0f, 0f);
        public static Matrix3x2 CreateScale(float x, float y) => new Matrix3x2(x, 0f, 0f, y, 0f, 0f);
        public static Matrix3x2 CreateScale(Vector2 s) => CreateScale(s.X, s.Y);

        public static Matrix3x2 CreateScale(float x, float y, Vector2 c) =>
            new Matrix3x2(x, 0f, 0f, y, c.X * (1f - x), c.Y * (1f - y));

        public static Matrix3x2 CreateScale(Vector2 s, Vector2 c) => CreateScale(s.X, s.Y, c);
        public static Matrix3x2 CreateScale(float s, Vector2 c) => CreateScale(s, s, c);

        public static Matrix3x2 CreateSkew(float radiansX, float radiansY) =>
            new Matrix3x2(1f, MathF.Tan(radiansY), MathF.Tan(radiansX), 1f, 0f, 0f);

        public static Matrix3x2 CreateSkew(float radiansX, float radiansY, Vector2 c)
        {
            float x = MathF.Tan(radiansX), y = MathF.Tan(radiansY);
            return new Matrix3x2(1f, y, x, 1f, -c.Y * x, -c.X * y);
        }

        public static Matrix3x2 CreateRotation(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            return new Matrix3x2(c, s, -s, c, 0f, 0f);
        }

        public static Matrix3x2 CreateRotation(float radians, Vector2 centre)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            float x = centre.X * (1f - c) + centre.Y * s;
            float y = centre.Y * (1f - c) - centre.X * s;
            return new Matrix3x2(c, s, -s, c, x, y);
        }

        public float GetDeterminant() => M11 * M22 - M21 * M12;

        public static bool Invert(Matrix3x2 m, out Matrix3x2 result)
        {
            float det = m.M11 * m.M22 - m.M21 * m.M12;
            if (MathF.Abs(det) < float.Epsilon)
            {
                result = new Matrix3x2(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
                return false;
            }
            float inv = 1f / det;
            result = new Matrix3x2(
                m.M22 * inv, -m.M12 * inv,
                -m.M21 * inv, m.M11 * inv,
                (m.M21 * m.M32 - m.M31 * m.M22) * inv,
                (m.M31 * m.M12 - m.M11 * m.M32) * inv);
            return true;
        }

        public static Matrix3x2 Multiply(Matrix3x2 a, Matrix3x2 b) => a * b;

        public static Matrix3x2 operator *(Matrix3x2 a, Matrix3x2 b) => new Matrix3x2(
            a.M11 * b.M11 + a.M12 * b.M21,
            a.M11 * b.M12 + a.M12 * b.M22,
            a.M21 * b.M11 + a.M22 * b.M21,
            a.M21 * b.M12 + a.M22 * b.M22,
            a.M31 * b.M11 + a.M32 * b.M21 + b.M31,
            a.M31 * b.M12 + a.M32 * b.M22 + b.M32);

        public static Matrix3x2 operator *(Matrix3x2 a, float s) =>
            new Matrix3x2(a.M11 * s, a.M12 * s, a.M21 * s, a.M22 * s, a.M31 * s, a.M32 * s);

        public static Matrix3x2 operator +(Matrix3x2 a, Matrix3x2 b) => new Matrix3x2(
            a.M11 + b.M11, a.M12 + b.M12, a.M21 + b.M21, a.M22 + b.M22, a.M31 + b.M31, a.M32 + b.M32);

        public static Matrix3x2 operator -(Matrix3x2 a, Matrix3x2 b) => new Matrix3x2(
            a.M11 - b.M11, a.M12 - b.M12, a.M21 - b.M21, a.M22 - b.M22, a.M31 - b.M31, a.M32 - b.M32);

        public static Matrix3x2 operator -(Matrix3x2 a) => new Matrix3x2(-a.M11, -a.M12, -a.M21, -a.M22, -a.M31, -a.M32);

        public static bool operator ==(Matrix3x2 a, Matrix3x2 b) =>
            a.M11 == b.M11 && a.M12 == b.M12 && a.M21 == b.M21 && a.M22 == b.M22 && a.M31 == b.M31 && a.M32 == b.M32;

        public static bool operator !=(Matrix3x2 a, Matrix3x2 b) => !(a == b);

        public bool Equals(Matrix3x2 other) => this == other;
        public override bool Equals(object obj) => obj is Matrix3x2 m && Equals(m);
        public override int GetHashCode() => M11.GetHashCode() ^ M22.GetHashCode() ^ M31.GetHashCode() ^ M32.GetHashCode();
    }

    public struct Matrix4x4 : IEquatable<Matrix4x4>
    {
        public float M11, M12, M13, M14;
        public float M21, M22, M23, M24;
        public float M31, M32, M33, M34;
        public float M41, M42, M43, M44;

        public Matrix4x4(
            float m11, float m12, float m13, float m14,
            float m21, float m22, float m23, float m24,
            float m31, float m32, float m33, float m34,
            float m41, float m42, float m43, float m44)
        {
            M11 = m11; M12 = m12; M13 = m13; M14 = m14;
            M21 = m21; M22 = m22; M23 = m23; M24 = m24;
            M31 = m31; M32 = m32; M33 = m33; M34 = m34;
            M41 = m41; M42 = m42; M43 = m43; M44 = m44;
        }

        public Matrix4x4(Matrix3x2 m)
        {
            M11 = m.M11; M12 = m.M12; M13 = 0f; M14 = 0f;
            M21 = m.M21; M22 = m.M22; M23 = 0f; M24 = 0f;
            M31 = 0f; M32 = 0f; M33 = 1f; M34 = 0f;
            M41 = m.M31; M42 = m.M32; M43 = 0f; M44 = 1f;
        }

        public static Matrix4x4 Identity => new Matrix4x4(1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);

        public bool IsIdentity =>
            M11 == 1f && M22 == 1f && M33 == 1f && M44 == 1f &&
            M12 == 0f && M13 == 0f && M14 == 0f && M21 == 0f && M23 == 0f && M24 == 0f &&
            M31 == 0f && M32 == 0f && M34 == 0f && M41 == 0f && M42 == 0f && M43 == 0f;

        public Vector3 Translation
        {
            get => new Vector3(M41, M42, M43);
            set { M41 = value.X; M42 = value.Y; M43 = value.Z; }
        }

        public static Matrix4x4 CreateTranslation(float x, float y, float z)
        {
            Matrix4x4 m = Identity;
            m.M41 = x; m.M42 = y; m.M43 = z;
            return m;
        }

        public static Matrix4x4 CreateTranslation(Vector3 p) => CreateTranslation(p.X, p.Y, p.Z);

        public static Matrix4x4 CreateScale(float x, float y, float z)
        {
            Matrix4x4 m = Identity;
            m.M11 = x; m.M22 = y; m.M33 = z;
            return m;
        }

        public static Matrix4x4 CreateScale(float s) => CreateScale(s, s, s);
        public static Matrix4x4 CreateScale(Vector3 s) => CreateScale(s.X, s.Y, s.Z);

        public static Matrix4x4 CreateScale(float x, float y, float z, Vector3 c)
        {
            Matrix4x4 m = CreateScale(x, y, z);
            m.M41 = c.X * (1f - x); m.M42 = c.Y * (1f - y); m.M43 = c.Z * (1f - z);
            return m;
        }

        public static Matrix4x4 CreateScale(Vector3 s, Vector3 c) => CreateScale(s.X, s.Y, s.Z, c);
        public static Matrix4x4 CreateScale(float s, Vector3 c) => CreateScale(s, s, s, c);

        public static Matrix4x4 CreateRotationX(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            Matrix4x4 m = Identity;
            m.M22 = c; m.M23 = s; m.M32 = -s; m.M33 = c;
            return m;
        }

        public static Matrix4x4 CreateRotationX(float radians, Vector3 centre) =>
            CreateTranslation(-centre) * CreateRotationX(radians) * CreateTranslation(centre);

        public static Matrix4x4 CreateRotationY(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            Matrix4x4 m = Identity;
            m.M11 = c; m.M13 = -s; m.M31 = s; m.M33 = c;
            return m;
        }

        public static Matrix4x4 CreateRotationY(float radians, Vector3 centre) =>
            CreateTranslation(-centre) * CreateRotationY(radians) * CreateTranslation(centre);

        public static Matrix4x4 CreateRotationZ(float radians)
        {
            float c = MathF.Cos(radians), s = MathF.Sin(radians);
            Matrix4x4 m = Identity;
            m.M11 = c; m.M12 = s; m.M21 = -s; m.M22 = c;
            return m;
        }

        public static Matrix4x4 CreateRotationZ(float radians, Vector3 centre) =>
            CreateTranslation(-centre) * CreateRotationZ(radians) * CreateTranslation(centre);

        public static Matrix4x4 CreateFromAxisAngle(Vector3 axis, float angle)
        {
            float x = axis.X, y = axis.Y, z = axis.Z;
            float sa = MathF.Sin(angle), ca = MathF.Cos(angle);
            float xx = x * x, yy = y * y, zz = z * z, xy = x * y, xz = x * z, yz = y * z;
            Matrix4x4 m = Identity;
            m.M11 = xx + ca * (1f - xx); m.M12 = xy - ca * xy + sa * z; m.M13 = xz - ca * xz - sa * y;
            m.M21 = xy - ca * xy - sa * z; m.M22 = yy + ca * (1f - yy); m.M23 = yz - ca * yz + sa * x;
            m.M31 = xz - ca * xz + sa * y; m.M32 = yz - ca * yz - sa * x; m.M33 = zz + ca * (1f - zz);
            return m;
        }

        public static Matrix4x4 CreateFromQuaternion(Quaternion q)
        {
            float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z;
            float xy = q.X * q.Y, wz = q.Z * q.W, xz = q.Z * q.X, wy = q.Y * q.W, yz = q.Y * q.Z, wx = q.X * q.W;
            Matrix4x4 m = Identity;
            m.M11 = 1f - 2f * (yy + zz); m.M12 = 2f * (xy + wz); m.M13 = 2f * (xz - wy);
            m.M21 = 2f * (xy - wz); m.M22 = 1f - 2f * (zz + xx); m.M23 = 2f * (yz + wx);
            m.M31 = 2f * (xz + wy); m.M32 = 2f * (yz - wx); m.M33 = 1f - 2f * (yy + xx);
            return m;
        }

        public static Matrix4x4 CreateFromYawPitchRoll(float yaw, float pitch, float roll) =>
            CreateFromQuaternion(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));

        public static Matrix4x4 CreatePerspectiveFieldOfView(float fov, float aspect, float near, float far)
        {
            float y = 1f / MathF.Tan(fov * 0.5f), x = y / aspect, r = far / (near - far);
            return new Matrix4x4(x, 0f, 0f, 0f, 0f, y, 0f, 0f, 0f, 0f, r, -1f, 0f, 0f, r * near, 0f);
        }

        public static Matrix4x4 CreateLookAt(Vector3 eye, Vector3 target, Vector3 up)
        {
            Vector3 z = Vector3.Normalize(eye - target);
            Vector3 x = Vector3.Normalize(Vector3.Cross(up, z));
            Vector3 y = Vector3.Cross(z, x);
            return new Matrix4x4(
                x.X, y.X, z.X, 0f,
                x.Y, y.Y, z.Y, 0f,
                x.Z, y.Z, z.Z, 0f,
                -Vector3.Dot(x, eye), -Vector3.Dot(y, eye), -Vector3.Dot(z, eye), 1f);
        }

        public static Matrix4x4 Transpose(Matrix4x4 m) => new Matrix4x4(
            m.M11, m.M21, m.M31, m.M41, m.M12, m.M22, m.M32, m.M42,
            m.M13, m.M23, m.M33, m.M43, m.M14, m.M24, m.M34, m.M44);

        public float GetDeterminant()
        {
            float a = M11, b = M12, c = M13, d = M14, e = M21, f = M22, g = M23, h = M24;
            float i = M31, j = M32, k = M33, l = M34, m = M41, n = M42, o = M43, p = M44;
            float kp_lo = k * p - l * o, jp_ln = j * p - l * n, jo_kn = j * o - k * n;
            float ip_lm = i * p - l * m, io_km = i * o - k * m, in_jm = i * n - j * m;
            return a * (f * kp_lo - g * jp_ln + h * jo_kn)
                 - b * (e * kp_lo - g * ip_lm + h * io_km)
                 + c * (e * jp_ln - f * ip_lm + h * in_jm)
                 - d * (e * jo_kn - f * io_km + g * in_jm);
        }

        public static bool Invert(Matrix4x4 matrix, out Matrix4x4 result)
        {
            float a = matrix.M11, b = matrix.M12, c = matrix.M13, d = matrix.M14;
            float e = matrix.M21, f = matrix.M22, g = matrix.M23, h = matrix.M24;
            float i = matrix.M31, j = matrix.M32, k = matrix.M33, l = matrix.M34;
            float m = matrix.M41, n = matrix.M42, o = matrix.M43, p = matrix.M44;

            float kp_lo = k * p - l * o, jp_ln = j * p - l * n, jo_kn = j * o - k * n;
            float ip_lm = i * p - l * m, io_km = i * o - k * m, in_jm = i * n - j * m;

            float a11 = +(f * kp_lo - g * jp_ln + h * jo_kn);
            float a12 = -(e * kp_lo - g * ip_lm + h * io_km);
            float a13 = +(e * jp_ln - f * ip_lm + h * in_jm);
            float a14 = -(e * jo_kn - f * io_km + g * in_jm);

            float det = a * a11 + b * a12 + c * a13 + d * a14;
            if (MathF.Abs(det) < float.Epsilon)
            {
                result = new Matrix4x4(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN,
                    float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
                return false;
            }
            float inv = 1f / det;

            float gp_ho = g * p - h * o, fp_hn = f * p - h * n, fo_gn = f * o - g * n;
            float ep_hm = e * p - h * m, eo_gm = e * o - g * m, en_fm = e * n - f * m;
            float gl_hk = g * l - h * k, fl_hj = f * l - h * j, fk_gj = f * k - g * j;
            float el_hi = e * l - h * i, ek_gi = e * k - g * i, ej_fi = e * j - f * i;

            result = new Matrix4x4(
                a11 * inv,
                -(b * kp_lo - c * jp_ln + d * jo_kn) * inv,
                +(b * gp_ho - c * fp_hn + d * fo_gn) * inv,
                -(b * gl_hk - c * fl_hj + d * fk_gj) * inv,
                a12 * inv,
                +(a * kp_lo - c * ip_lm + d * io_km) * inv,
                -(a * gp_ho - c * ep_hm + d * eo_gm) * inv,
                +(a * gl_hk - c * el_hi + d * ek_gi) * inv,
                a13 * inv,
                -(a * jp_ln - b * ip_lm + d * in_jm) * inv,
                +(a * fp_hn - b * ep_hm + d * en_fm) * inv,
                -(a * fl_hj - b * el_hi + d * ej_fi) * inv,
                a14 * inv,
                +(a * jo_kn - b * io_km + c * in_jm) * inv,
                -(a * fo_gn - b * eo_gm + c * en_fm) * inv,
                +(a * fk_gj - b * ek_gi + c * ej_fi) * inv);
            return true;
        }

        public static Matrix4x4 Multiply(Matrix4x4 a, Matrix4x4 b) => a * b;

        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b) => new Matrix4x4(
            a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.M41,
            a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.M42,
            a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.M43,
            a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44,
            a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.M41,
            a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.M42,
            a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.M43,
            a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44,
            a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.M41,
            a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.M42,
            a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.M43,
            a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44,
            a.M41 * b.M11 + a.M42 * b.M21 + a.M43 * b.M31 + a.M44 * b.M41,
            a.M41 * b.M12 + a.M42 * b.M22 + a.M43 * b.M32 + a.M44 * b.M42,
            a.M41 * b.M13 + a.M42 * b.M23 + a.M43 * b.M33 + a.M44 * b.M43,
            a.M41 * b.M14 + a.M42 * b.M24 + a.M43 * b.M34 + a.M44 * b.M44);

        public static Matrix4x4 operator *(Matrix4x4 a, float s) => new Matrix4x4(
            a.M11 * s, a.M12 * s, a.M13 * s, a.M14 * s, a.M21 * s, a.M22 * s, a.M23 * s, a.M24 * s,
            a.M31 * s, a.M32 * s, a.M33 * s, a.M34 * s, a.M41 * s, a.M42 * s, a.M43 * s, a.M44 * s);

        public static Matrix4x4 operator +(Matrix4x4 a, Matrix4x4 b) => new Matrix4x4(
            a.M11 + b.M11, a.M12 + b.M12, a.M13 + b.M13, a.M14 + b.M14,
            a.M21 + b.M21, a.M22 + b.M22, a.M23 + b.M23, a.M24 + b.M24,
            a.M31 + b.M31, a.M32 + b.M32, a.M33 + b.M33, a.M34 + b.M34,
            a.M41 + b.M41, a.M42 + b.M42, a.M43 + b.M43, a.M44 + b.M44);

        public static Matrix4x4 operator -(Matrix4x4 a, Matrix4x4 b) => a + (-b);

        public static Matrix4x4 operator -(Matrix4x4 a) => a * -1f;

        public static bool operator ==(Matrix4x4 a, Matrix4x4 b) =>
            a.M11 == b.M11 && a.M12 == b.M12 && a.M13 == b.M13 && a.M14 == b.M14 &&
            a.M21 == b.M21 && a.M22 == b.M22 && a.M23 == b.M23 && a.M24 == b.M24 &&
            a.M31 == b.M31 && a.M32 == b.M32 && a.M33 == b.M33 && a.M34 == b.M34 &&
            a.M41 == b.M41 && a.M42 == b.M42 && a.M43 == b.M43 && a.M44 == b.M44;

        public static bool operator !=(Matrix4x4 a, Matrix4x4 b) => !(a == b);

        public bool Equals(Matrix4x4 other) => this == other;
        public override bool Equals(object obj) => obj is Matrix4x4 m && Equals(m);
        public override int GetHashCode() => M11.GetHashCode() ^ M22.GetHashCode() ^ M33.GetHashCode() ^ M44.GetHashCode() ^ M41.GetHashCode() ^ M42.GetHashCode();
    }
}
