// Generated: a reader and a writer for each number and byte order.
namespace System.Buffers.Binary
{
    public static class BinaryPrimitives
    {
        static void Need(ReadOnlySpan<byte> s, int size) { if (s.Length < size) throw new ArgumentOutOfRangeException("length"); }
        static void Need(Span<byte> s, int size) { if (s.Length < size) throw new ArgumentOutOfRangeException("length"); }

        public static short ReadInt16BigEndian(ReadOnlySpan<byte> source) { Need(source, 2); return (short)ReadUInt16BigEndian(source); }
        public static bool TryReadInt16BigEndian(ReadOnlySpan<byte> source, out short value) { if (source.Length < 2) { value = default; return false; } value = ReadInt16BigEndian(source); return true; }
        public static void WriteInt16BigEndian(Span<byte> destination, short value) { Need(destination, 2); WriteUInt16BigEndian(destination, (ushort)value); }
        public static bool TryWriteInt16BigEndian(Span<byte> destination, short value) { if (destination.Length < 2) return false; WriteInt16BigEndian(destination, value); return true; }
        public static short ReadInt16LittleEndian(ReadOnlySpan<byte> source) { Need(source, 2); return (short)ReadUInt16LittleEndian(source); }
        public static bool TryReadInt16LittleEndian(ReadOnlySpan<byte> source, out short value) { if (source.Length < 2) { value = default; return false; } value = ReadInt16LittleEndian(source); return true; }
        public static void WriteInt16LittleEndian(Span<byte> destination, short value) { Need(destination, 2); WriteUInt16LittleEndian(destination, (ushort)value); }
        public static bool TryWriteInt16LittleEndian(Span<byte> destination, short value) { if (destination.Length < 2) return false; WriteInt16LittleEndian(destination, value); return true; }

        public static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> source) { Need(source, 2); return (ushort)(source[0] << 8 | source[1]); }
        public static bool TryReadUInt16BigEndian(ReadOnlySpan<byte> source, out ushort value) { if (source.Length < 2) { value = default; return false; } value = ReadUInt16BigEndian(source); return true; }
        public static void WriteUInt16BigEndian(Span<byte> destination, ushort value) { Need(destination, 2); destination[1] = (byte)(value); destination[0] = (byte)(value >> 8); }
        public static bool TryWriteUInt16BigEndian(Span<byte> destination, ushort value) { if (destination.Length < 2) return false; WriteUInt16BigEndian(destination, value); return true; }
        public static ushort ReadUInt16LittleEndian(ReadOnlySpan<byte> source) { Need(source, 2); return (ushort)(source[0] | source[1] << 8); }
        public static bool TryReadUInt16LittleEndian(ReadOnlySpan<byte> source, out ushort value) { if (source.Length < 2) { value = default; return false; } value = ReadUInt16LittleEndian(source); return true; }
        public static void WriteUInt16LittleEndian(Span<byte> destination, ushort value) { Need(destination, 2); destination[1] = (byte)(value >> 8); destination[0] = (byte)(value); }
        public static bool TryWriteUInt16LittleEndian(Span<byte> destination, ushort value) { if (destination.Length < 2) return false; WriteUInt16LittleEndian(destination, value); return true; }

        public static int ReadInt32BigEndian(ReadOnlySpan<byte> source) { Need(source, 4); return (int)ReadUInt32BigEndian(source); }
        public static bool TryReadInt32BigEndian(ReadOnlySpan<byte> source, out int value) { if (source.Length < 4) { value = default; return false; } value = ReadInt32BigEndian(source); return true; }
        public static void WriteInt32BigEndian(Span<byte> destination, int value) { Need(destination, 4); WriteUInt32BigEndian(destination, (uint)value); }
        public static bool TryWriteInt32BigEndian(Span<byte> destination, int value) { if (destination.Length < 4) return false; WriteInt32BigEndian(destination, value); return true; }
        public static int ReadInt32LittleEndian(ReadOnlySpan<byte> source) { Need(source, 4); return (int)ReadUInt32LittleEndian(source); }
        public static bool TryReadInt32LittleEndian(ReadOnlySpan<byte> source, out int value) { if (source.Length < 4) { value = default; return false; } value = ReadInt32LittleEndian(source); return true; }
        public static void WriteInt32LittleEndian(Span<byte> destination, int value) { Need(destination, 4); WriteUInt32LittleEndian(destination, (uint)value); }
        public static bool TryWriteInt32LittleEndian(Span<byte> destination, int value) { if (destination.Length < 4) return false; WriteInt32LittleEndian(destination, value); return true; }

        public static uint ReadUInt32BigEndian(ReadOnlySpan<byte> source) { Need(source, 4); return (uint)(source[0] << 24 | source[1] << 16 | source[2] << 8 | source[3]); }
        public static bool TryReadUInt32BigEndian(ReadOnlySpan<byte> source, out uint value) { if (source.Length < 4) { value = default; return false; } value = ReadUInt32BigEndian(source); return true; }
        public static void WriteUInt32BigEndian(Span<byte> destination, uint value) { Need(destination, 4); destination[3] = (byte)(value >> 0); destination[2] = (byte)(value >> 8); destination[1] = (byte)(value >> 16); destination[0] = (byte)(value >> 24); }
        public static bool TryWriteUInt32BigEndian(Span<byte> destination, uint value) { if (destination.Length < 4) return false; WriteUInt32BigEndian(destination, value); return true; }
        public static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> source) { Need(source, 4); return (uint)(source[0] | source[1] << 8 | source[2] << 16 | source[3] << 24); }
        public static bool TryReadUInt32LittleEndian(ReadOnlySpan<byte> source, out uint value) { if (source.Length < 4) { value = default; return false; } value = ReadUInt32LittleEndian(source); return true; }
        public static void WriteUInt32LittleEndian(Span<byte> destination, uint value) { Need(destination, 4); destination[3] = (byte)(value >> 24); destination[2] = (byte)(value >> 16); destination[1] = (byte)(value >> 8); destination[0] = (byte)(value >> 0); }
        public static bool TryWriteUInt32LittleEndian(Span<byte> destination, uint value) { if (destination.Length < 4) return false; WriteUInt32LittleEndian(destination, value); return true; }

        public static long ReadInt64BigEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (long)ReadUInt64BigEndian(source); }
        public static bool TryReadInt64BigEndian(ReadOnlySpan<byte> source, out long value) { if (source.Length < 8) { value = default; return false; } value = ReadInt64BigEndian(source); return true; }
        public static void WriteInt64BigEndian(Span<byte> destination, long value) { Need(destination, 8); WriteUInt64BigEndian(destination, (ulong)value); }
        public static bool TryWriteInt64BigEndian(Span<byte> destination, long value) { if (destination.Length < 8) return false; WriteInt64BigEndian(destination, value); return true; }
        public static long ReadInt64LittleEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (long)ReadUInt64LittleEndian(source); }
        public static bool TryReadInt64LittleEndian(ReadOnlySpan<byte> source, out long value) { if (source.Length < 8) { value = default; return false; } value = ReadInt64LittleEndian(source); return true; }
        public static void WriteInt64LittleEndian(Span<byte> destination, long value) { Need(destination, 8); WriteUInt64LittleEndian(destination, (ulong)value); }
        public static bool TryWriteInt64LittleEndian(Span<byte> destination, long value) { if (destination.Length < 8) return false; WriteInt64LittleEndian(destination, value); return true; }

        public static ulong ReadUInt64BigEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (ulong)ReadUInt32BigEndian(source) << 32 | ReadUInt32BigEndian(source.Slice(4)); }
        public static bool TryReadUInt64BigEndian(ReadOnlySpan<byte> source, out ulong value) { if (source.Length < 8) { value = default; return false; } value = ReadUInt64BigEndian(source); return true; }
        public static void WriteUInt64BigEndian(Span<byte> destination, ulong value) { Need(destination, 8); WriteUInt32BigEndian(destination.Slice(4), (uint)value); WriteUInt32BigEndian(destination, (uint)(value >> 32)); }
        public static bool TryWriteUInt64BigEndian(Span<byte> destination, ulong value) { if (destination.Length < 8) return false; WriteUInt64BigEndian(destination, value); return true; }
        public static ulong ReadUInt64LittleEndian(ReadOnlySpan<byte> source) { Need(source, 8); return ReadUInt32LittleEndian(source) | (ulong)ReadUInt32LittleEndian(source.Slice(4)) << 32; }
        public static bool TryReadUInt64LittleEndian(ReadOnlySpan<byte> source, out ulong value) { if (source.Length < 8) { value = default; return false; } value = ReadUInt64LittleEndian(source); return true; }
        public static void WriteUInt64LittleEndian(Span<byte> destination, ulong value) { Need(destination, 8); WriteUInt32LittleEndian(destination.Slice(4), (uint)(value >> 32)); WriteUInt32LittleEndian(destination, (uint)value); }
        public static bool TryWriteUInt64LittleEndian(Span<byte> destination, ulong value) { if (destination.Length < 8) return false; WriteUInt64LittleEndian(destination, value); return true; }

        public static Int128 ReadInt128BigEndian(ReadOnlySpan<byte> source) { Need(source, 16); return (Int128)ReadUInt128BigEndian(source); }
        public static bool TryReadInt128BigEndian(ReadOnlySpan<byte> source, out Int128 value) { if (source.Length < 16) { value = default; return false; } value = ReadInt128BigEndian(source); return true; }
        public static void WriteInt128BigEndian(Span<byte> destination, Int128 value) { Need(destination, 16); WriteUInt128BigEndian(destination, (UInt128)value); }
        public static bool TryWriteInt128BigEndian(Span<byte> destination, Int128 value) { if (destination.Length < 16) return false; WriteInt128BigEndian(destination, value); return true; }
        public static Int128 ReadInt128LittleEndian(ReadOnlySpan<byte> source) { Need(source, 16); return (Int128)ReadUInt128LittleEndian(source); }
        public static bool TryReadInt128LittleEndian(ReadOnlySpan<byte> source, out Int128 value) { if (source.Length < 16) { value = default; return false; } value = ReadInt128LittleEndian(source); return true; }
        public static void WriteInt128LittleEndian(Span<byte> destination, Int128 value) { Need(destination, 16); WriteUInt128LittleEndian(destination, (UInt128)value); }
        public static bool TryWriteInt128LittleEndian(Span<byte> destination, Int128 value) { if (destination.Length < 16) return false; WriteInt128LittleEndian(destination, value); return true; }

        public static UInt128 ReadUInt128BigEndian(ReadOnlySpan<byte> source) { Need(source, 16); return new UInt128(ReadUInt64BigEndian(source), ReadUInt64BigEndian(source.Slice(8))); }
        public static bool TryReadUInt128BigEndian(ReadOnlySpan<byte> source, out UInt128 value) { if (source.Length < 16) { value = default; return false; } value = ReadUInt128BigEndian(source); return true; }
        public static void WriteUInt128BigEndian(Span<byte> destination, UInt128 value) { Need(destination, 16); WriteUInt64BigEndian(destination.Slice(8), (ulong)value); WriteUInt64BigEndian(destination, (ulong)(value >> 64)); }
        public static bool TryWriteUInt128BigEndian(Span<byte> destination, UInt128 value) { if (destination.Length < 16) return false; WriteUInt128BigEndian(destination, value); return true; }
        public static UInt128 ReadUInt128LittleEndian(ReadOnlySpan<byte> source) { Need(source, 16); return new UInt128(ReadUInt64LittleEndian(source.Slice(8)), ReadUInt64LittleEndian(source)); }
        public static bool TryReadUInt128LittleEndian(ReadOnlySpan<byte> source, out UInt128 value) { if (source.Length < 16) { value = default; return false; } value = ReadUInt128LittleEndian(source); return true; }
        public static void WriteUInt128LittleEndian(Span<byte> destination, UInt128 value) { Need(destination, 16); WriteUInt64LittleEndian(destination.Slice(8), (ulong)(value >> 64)); WriteUInt64LittleEndian(destination, (ulong)value); }
        public static bool TryWriteUInt128LittleEndian(Span<byte> destination, UInt128 value) { if (destination.Length < 16) return false; WriteUInt128LittleEndian(destination, value); return true; }

        public static nint ReadIntPtrBigEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (nint)ReadInt64BigEndian(source); }
        public static bool TryReadIntPtrBigEndian(ReadOnlySpan<byte> source, out nint value) { if (source.Length < 8) { value = default; return false; } value = ReadIntPtrBigEndian(source); return true; }
        public static void WriteIntPtrBigEndian(Span<byte> destination, nint value) { Need(destination, 8); WriteUInt64BigEndian(destination, (ulong)(long)value); }
        public static bool TryWriteIntPtrBigEndian(Span<byte> destination, nint value) { if (destination.Length < 8) return false; WriteIntPtrBigEndian(destination, value); return true; }
        public static nint ReadIntPtrLittleEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (nint)ReadInt64LittleEndian(source); }
        public static bool TryReadIntPtrLittleEndian(ReadOnlySpan<byte> source, out nint value) { if (source.Length < 8) { value = default; return false; } value = ReadIntPtrLittleEndian(source); return true; }
        public static void WriteIntPtrLittleEndian(Span<byte> destination, nint value) { Need(destination, 8); WriteUInt64LittleEndian(destination, (ulong)(long)value); }
        public static bool TryWriteIntPtrLittleEndian(Span<byte> destination, nint value) { if (destination.Length < 8) return false; WriteIntPtrLittleEndian(destination, value); return true; }

        public static nuint ReadUIntPtrBigEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (nuint)ReadUInt64BigEndian(source); }
        public static bool TryReadUIntPtrBigEndian(ReadOnlySpan<byte> source, out nuint value) { if (source.Length < 8) { value = default; return false; } value = ReadUIntPtrBigEndian(source); return true; }
        public static void WriteUIntPtrBigEndian(Span<byte> destination, nuint value) { Need(destination, 8); WriteUInt64BigEndian(destination, (ulong)value); }
        public static bool TryWriteUIntPtrBigEndian(Span<byte> destination, nuint value) { if (destination.Length < 8) return false; WriteUIntPtrBigEndian(destination, value); return true; }
        public static nuint ReadUIntPtrLittleEndian(ReadOnlySpan<byte> source) { Need(source, 8); return (nuint)ReadUInt64LittleEndian(source); }
        public static bool TryReadUIntPtrLittleEndian(ReadOnlySpan<byte> source, out nuint value) { if (source.Length < 8) { value = default; return false; } value = ReadUIntPtrLittleEndian(source); return true; }
        public static void WriteUIntPtrLittleEndian(Span<byte> destination, nuint value) { Need(destination, 8); WriteUInt64LittleEndian(destination, (ulong)value); }
        public static bool TryWriteUIntPtrLittleEndian(Span<byte> destination, nuint value) { if (destination.Length < 8) return false; WriteUIntPtrLittleEndian(destination, value); return true; }

        public static Half ReadHalfBigEndian(ReadOnlySpan<byte> source) { Need(source, 2); return new Half(ReadUInt16BigEndian(source)); }
        public static bool TryReadHalfBigEndian(ReadOnlySpan<byte> source, out Half value) { if (source.Length < 2) { value = default; return false; } value = ReadHalfBigEndian(source); return true; }
        public static void WriteHalfBigEndian(Span<byte> destination, Half value) { Need(destination, 2); WriteUInt16BigEndian(destination, value.Bits); }
        public static bool TryWriteHalfBigEndian(Span<byte> destination, Half value) { if (destination.Length < 2) return false; WriteHalfBigEndian(destination, value); return true; }
        public static Half ReadHalfLittleEndian(ReadOnlySpan<byte> source) { Need(source, 2); return new Half(ReadUInt16LittleEndian(source)); }
        public static bool TryReadHalfLittleEndian(ReadOnlySpan<byte> source, out Half value) { if (source.Length < 2) { value = default; return false; } value = ReadHalfLittleEndian(source); return true; }
        public static void WriteHalfLittleEndian(Span<byte> destination, Half value) { Need(destination, 2); WriteUInt16LittleEndian(destination, value.Bits); }
        public static bool TryWriteHalfLittleEndian(Span<byte> destination, Half value) { if (destination.Length < 2) return false; WriteHalfLittleEndian(destination, value); return true; }

        public static float ReadSingleBigEndian(ReadOnlySpan<byte> source) { Need(source, 4); return BitConverter.UInt32BitsToSingle(ReadUInt32BigEndian(source)); }
        public static bool TryReadSingleBigEndian(ReadOnlySpan<byte> source, out float value) { if (source.Length < 4) { value = default; return false; } value = ReadSingleBigEndian(source); return true; }
        public static void WriteSingleBigEndian(Span<byte> destination, float value) { Need(destination, 4); WriteUInt32BigEndian(destination, BitConverter.SingleToUInt32Bits(value)); }
        public static bool TryWriteSingleBigEndian(Span<byte> destination, float value) { if (destination.Length < 4) return false; WriteSingleBigEndian(destination, value); return true; }
        public static float ReadSingleLittleEndian(ReadOnlySpan<byte> source) { Need(source, 4); return BitConverter.UInt32BitsToSingle(ReadUInt32LittleEndian(source)); }
        public static bool TryReadSingleLittleEndian(ReadOnlySpan<byte> source, out float value) { if (source.Length < 4) { value = default; return false; } value = ReadSingleLittleEndian(source); return true; }
        public static void WriteSingleLittleEndian(Span<byte> destination, float value) { Need(destination, 4); WriteUInt32LittleEndian(destination, BitConverter.SingleToUInt32Bits(value)); }
        public static bool TryWriteSingleLittleEndian(Span<byte> destination, float value) { if (destination.Length < 4) return false; WriteSingleLittleEndian(destination, value); return true; }

        public static double ReadDoubleBigEndian(ReadOnlySpan<byte> source) { Need(source, 8); return BitConverter.UInt64BitsToDouble(ReadUInt64BigEndian(source)); }
        public static bool TryReadDoubleBigEndian(ReadOnlySpan<byte> source, out double value) { if (source.Length < 8) { value = default; return false; } value = ReadDoubleBigEndian(source); return true; }
        public static void WriteDoubleBigEndian(Span<byte> destination, double value) { Need(destination, 8); WriteUInt64BigEndian(destination, BitConverter.DoubleToUInt64Bits(value)); }
        public static bool TryWriteDoubleBigEndian(Span<byte> destination, double value) { if (destination.Length < 8) return false; WriteDoubleBigEndian(destination, value); return true; }
        public static double ReadDoubleLittleEndian(ReadOnlySpan<byte> source) { Need(source, 8); return BitConverter.UInt64BitsToDouble(ReadUInt64LittleEndian(source)); }
        public static bool TryReadDoubleLittleEndian(ReadOnlySpan<byte> source, out double value) { if (source.Length < 8) { value = default; return false; } value = ReadDoubleLittleEndian(source); return true; }
        public static void WriteDoubleLittleEndian(Span<byte> destination, double value) { Need(destination, 8); WriteUInt64LittleEndian(destination, BitConverter.DoubleToUInt64Bits(value)); }
        public static bool TryWriteDoubleLittleEndian(Span<byte> destination, double value) { if (destination.Length < 8) return false; WriteDoubleLittleEndian(destination, value); return true; }

        public static byte ReverseEndianness(byte value) => value;
        public static sbyte ReverseEndianness(sbyte value) => value;
        public static ushort ReverseEndianness(ushort value) => (ushort)(value >> 8 | value << 8);
        public static short ReverseEndianness(short value) => (short)ReverseEndianness((ushort)value);
        public static uint ReverseEndianness(uint value) => value >> 24 | value >> 8 & 0xFF00 | value << 8 & 0xFF0000 | value << 24;
        public static int ReverseEndianness(int value) => (int)ReverseEndianness((uint)value);
        public static ulong ReverseEndianness(ulong value) => (ulong)ReverseEndianness((uint)value) << 32 | ReverseEndianness((uint)(value >> 32));
        public static long ReverseEndianness(long value) => (long)ReverseEndianness((ulong)value);
        public static UInt128 ReverseEndianness(UInt128 value) => new UInt128(ReverseEndianness((ulong)value), ReverseEndianness((ulong)(value >> 64)));
        public static Int128 ReverseEndianness(Int128 value) => (Int128)ReverseEndianness((UInt128)value);
        public static nuint ReverseEndianness(nuint value) => (nuint)ReverseEndianness((ulong)value);
        public static nint ReverseEndianness(nint value) => (nint)ReverseEndianness((long)value);

        static void Room(int from, int to) { if (to < from) throw new ArgumentException("Destination is too short.", "destination"); }
        public static void ReverseEndianness(ReadOnlySpan<short> source, Span<short> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<ushort> source, Span<ushort> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<int> source, Span<int> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<uint> source, Span<uint> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<long> source, Span<long> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<ulong> source, Span<ulong> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<Int128> source, Span<Int128> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<UInt128> source, Span<UInt128> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<nint> source, Span<nint> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
        public static void ReverseEndianness(ReadOnlySpan<nuint> source, Span<nuint> destination) { Room(source.Length, destination.Length); for (int i = 0; i < source.Length; i++) destination[i] = ReverseEndianness(source[i]); }
    }
}
