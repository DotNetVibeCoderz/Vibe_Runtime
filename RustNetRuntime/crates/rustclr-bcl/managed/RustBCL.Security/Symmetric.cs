using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace System.Security.Cryptography
{
    public enum CipherMode
    {
        CBC = 1,
        ECB = 2,
        OFB = 3,
        CFB = 4,
        CTS = 5,
    }

    public enum PaddingMode
    {
        None = 1,
        PKCS7 = 2,
        Zeros = 3,
        ANSIX923 = 4,
        ISO10126 = 5,
    }

    public enum CryptoStreamMode
    {
        Read = 0,
        Write = 1,
    }

    public sealed class KeySizes
    {
        public KeySizes(int minSize, int maxSize, int skipSize) { MinSize = minSize; MaxSize = maxSize; SkipSize = skipSize; }
        public int MinSize { get; }
        public int MaxSize { get; }
        public int SkipSize { get; }
    }

    public abstract class SymmetricAlgorithm : IDisposable
    {
        protected int BlockSizeValue = 128;
        protected int FeedbackSizeValue = 8;
        protected byte[] IVValue;
        protected byte[] KeyValue;
        protected int KeySizeValue = 256;
        protected CipherMode ModeValue = CipherMode.CBC;
        protected PaddingMode PaddingValue = PaddingMode.PKCS7;
        protected KeySizes[] LegalBlockSizesValue = { new KeySizes(128, 128, 0) };
        protected KeySizes[] LegalKeySizesValue = { new KeySizes(128, 256, 64) };

        public virtual int BlockSize { get => BlockSizeValue; set { if (value != BlockSizeValue) throw new CryptographicException("Specified block size is not valid for this algorithm."); } }
        public virtual int FeedbackSize { get => FeedbackSizeValue; set => FeedbackSizeValue = value; }
        public virtual KeySizes[] LegalBlockSizes => LegalBlockSizesValue;
        public virtual KeySizes[] LegalKeySizes => LegalKeySizesValue;

        public virtual int KeySize
        {
            get => KeySizeValue;
            set
            {
                if (!ValidKeySize(value)) throw new CryptographicException("Specified key is not a valid size for this algorithm.");
                KeySizeValue = value;
                KeyValue = null;
            }
        }

        public virtual byte[] Key
        {
            get { if (KeyValue == null) GenerateKey(); return (byte[])KeyValue.Clone(); }
            set
            {
                CryptoPal.Check(value, "value");
                if (!ValidKeySize(value.Length * 8)) throw new CryptographicException("Specified key is not a valid size for this algorithm.");
                KeyValue = (byte[])value.Clone();
                KeySizeValue = value.Length * 8;
            }
        }

        public virtual byte[] IV
        {
            get { if (IVValue == null) GenerateIV(); return (byte[])IVValue.Clone(); }
            set
            {
                CryptoPal.Check(value, "value");
                if (value.Length != BlockSizeValue / 8) throw new CryptographicException("Specified initialization vector (IV) does not match the block size for this algorithm.");
                IVValue = (byte[])value.Clone();
            }
        }

        public virtual CipherMode Mode
        {
            get => ModeValue;
            set
            {
                if (value != CipherMode.CBC && value != CipherMode.ECB) throw new CryptographicException("Specified cipher mode is not valid for this algorithm.");
                ModeValue = value;
            }
        }

        public virtual PaddingMode Padding { get => PaddingValue; set => PaddingValue = value; }

        public virtual void GenerateKey() { KeyValue = RandomNumberGenerator.GetBytes(KeySizeValue / 8); }
        public virtual void GenerateIV() { IVValue = RandomNumberGenerator.GetBytes(BlockSizeValue / 8); }

        public virtual ICryptoTransform CreateEncryptor() => CreateEncryptor(Key, Mode == CipherMode.ECB ? null : IV);
        public virtual ICryptoTransform CreateDecryptor() => CreateDecryptor(Key, Mode == CipherMode.ECB ? null : IV);
        public abstract ICryptoTransform CreateEncryptor(byte[] rgbKey, byte[] rgbIV);
        public abstract ICryptoTransform CreateDecryptor(byte[] rgbKey, byte[] rgbIV);

        public bool ValidKeySize(int bitLength)
        {
            foreach (var k in LegalKeySizes)
                for (int n = k.MinSize; n <= k.MaxSize; n += k.SkipSize) { if (n == bitLength) return true; if (k.SkipSize == 0) break; }
            return false;
        }

        /// <summary>Whole blocks through this algorithm; the native says null for a key it does not take.</summary>
        internal virtual byte[] Blocks(byte[] key, byte[] iv, byte[] data, int mode, bool encrypt) => CryptoPal.Aes(key, iv, data, mode, encrypt);

        public int GetCiphertextLengthCbc(int plaintextLength, PaddingMode paddingMode = PaddingMode.PKCS7) => Padded(plaintextLength, paddingMode);
        public int GetCiphertextLengthEcb(int plaintextLength, PaddingMode paddingMode) => Padded(plaintextLength, paddingMode);

        public void SetKey(ReadOnlySpan<byte> key) => Key = CryptoPal.Copy(key);
        public int EncryptCbc(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> iv, Span<byte> destination, PaddingMode paddingMode = PaddingMode.PKCS7) { var r = EncryptCbc(CryptoPal.Copy(plaintext), CryptoPal.Copy(iv), paddingMode); CryptoPal.Put(r, destination); return r.Length; }
        public bool TryEncryptCbc(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> iv, Span<byte> destination, out int bytesWritten, PaddingMode paddingMode = PaddingMode.PKCS7) { var r = EncryptCbc(CryptoPal.Copy(plaintext), CryptoPal.Copy(iv), paddingMode); if (!CryptoPal.TryPut(r.Length, destination, out bytesWritten)) return r.Length == 0; CryptoPal.Put(r, destination); return true; }
        public int DecryptCbc(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> iv, Span<byte> destination, PaddingMode paddingMode = PaddingMode.PKCS7) { var r = DecryptCbc(CryptoPal.Copy(ciphertext), CryptoPal.Copy(iv), paddingMode); CryptoPal.Put(r, destination); return r.Length; }
        public bool TryDecryptCbc(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> iv, Span<byte> destination, out int bytesWritten, PaddingMode paddingMode = PaddingMode.PKCS7) { var r = DecryptCbc(CryptoPal.Copy(ciphertext), CryptoPal.Copy(iv), paddingMode); if (!CryptoPal.TryPut(r.Length, destination, out bytesWritten)) return r.Length == 0; CryptoPal.Put(r, destination); return true; }
        public int EncryptEcb(ReadOnlySpan<byte> plaintext, Span<byte> destination, PaddingMode paddingMode) { var r = EncryptEcb(CryptoPal.Copy(plaintext), paddingMode); CryptoPal.Put(r, destination); return r.Length; }
        public bool TryEncryptEcb(ReadOnlySpan<byte> plaintext, Span<byte> destination, PaddingMode paddingMode, out int bytesWritten) { var r = EncryptEcb(CryptoPal.Copy(plaintext), paddingMode); if (!CryptoPal.TryPut(r.Length, destination, out bytesWritten)) return r.Length == 0; CryptoPal.Put(r, destination); return true; }
        public int DecryptEcb(ReadOnlySpan<byte> ciphertext, Span<byte> destination, PaddingMode paddingMode) { var r = DecryptEcb(CryptoPal.Copy(ciphertext), paddingMode); CryptoPal.Put(r, destination); return r.Length; }
        public bool TryDecryptEcb(ReadOnlySpan<byte> ciphertext, Span<byte> destination, PaddingMode paddingMode, out int bytesWritten) { var r = DecryptEcb(CryptoPal.Copy(ciphertext), paddingMode); if (!CryptoPal.TryPut(r.Length, destination, out bytesWritten)) return r.Length == 0; CryptoPal.Put(r, destination); return true; }

        private int Padded(int n, PaddingMode p)
        {
            int block = BlockSizeValue / 8;
            return p == PaddingMode.None || (p == PaddingMode.Zeros && n % block == 0) ? n : (n / block + 1) * block;
        }

        public byte[] EncryptCbc(byte[] plaintext, byte[] iv, PaddingMode paddingMode = PaddingMode.PKCS7) =>
            AesCore.Run(this, Key, iv, plaintext, 1, true, paddingMode);
        public byte[] DecryptCbc(byte[] ciphertext, byte[] iv, PaddingMode paddingMode = PaddingMode.PKCS7) =>
            AesCore.Run(this, Key, iv, ciphertext, 1, false, paddingMode);
        public byte[] EncryptEcb(byte[] plaintext, PaddingMode paddingMode) =>
            AesCore.Run(this, Key, null, plaintext, 2, true, paddingMode);
        public byte[] DecryptEcb(byte[] ciphertext, PaddingMode paddingMode) =>
            AesCore.Run(this, Key, null, ciphertext, 2, false, paddingMode);

        public byte[] EncryptCbc(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> iv, PaddingMode paddingMode = PaddingMode.PKCS7) =>
            EncryptCbc(CryptoPal.Copy(plaintext), CryptoPal.Copy(iv), paddingMode);
        public byte[] DecryptCbc(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> iv, PaddingMode paddingMode = PaddingMode.PKCS7) =>
            DecryptCbc(CryptoPal.Copy(ciphertext), CryptoPal.Copy(iv), paddingMode);

        public void Clear() => Dispose();

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (KeyValue != null) Array.Clear(KeyValue, 0, KeyValue.Length);
            KeyValue = null;
        }
    }

    public abstract class Aes : SymmetricAlgorithm
    {
        protected Aes() { }
        public static Aes Create() => new AesImpl();
        [Obsolete] public static Aes Create(string algorithmName) => new AesImpl();
    }

    internal sealed class AesImpl : Aes
    {
        public override ICryptoTransform CreateEncryptor(byte[] rgbKey, byte[] rgbIV) => new AesTransform(this, rgbKey, rgbIV, true);
        public override ICryptoTransform CreateDecryptor(byte[] rgbKey, byte[] rgbIV) => new AesTransform(this, rgbKey, rgbIV, false);
    }

    internal sealed class TripleDesImpl : TripleDES
    {
        internal override byte[] Blocks(byte[] key, byte[] iv, byte[] data, int mode, bool encrypt) => KeyPal.Des3(key, iv ?? new byte[0], data, mode, encrypt);
        public override ICryptoTransform CreateEncryptor(byte[] rgbKey, byte[] rgbIV) => new AesTransform(this, rgbKey, rgbIV, true);
        public override ICryptoTransform CreateDecryptor(byte[] rgbKey, byte[] rgbIV) => new AesTransform(this, rgbKey, rgbIV, false);
    }

    internal static class AesCore
    {
        internal static byte[] Pad(byte[] data, PaddingMode p, int block)
        {
            int n = data.Length;
            if (p == PaddingMode.None)
            {
                if (n % block != 0) throw new CryptographicException("The input data is not a complete block.");
                return data;
            }
            if (p == PaddingMode.Zeros && n % block == 0) return data;
            int pad = block - n % block;
            var o = new byte[n + pad];
            Array.Copy(data, o, n);
            if (p == PaddingMode.PKCS7) for (int i = n; i < o.Length; i++) o[i] = (byte)pad;
            else if (p == PaddingMode.ANSIX923) o[o.Length - 1] = (byte)pad;
            else if (p == PaddingMode.ISO10126)
            {
                var r = RandomNumberGenerator.GetBytes(pad - 1);
                Array.Copy(r, 0, o, n, pad - 1);
                o[o.Length - 1] = (byte)pad;
            }
            return o;
        }

        internal static byte[] Unpad(byte[] data, PaddingMode p, int block)
        {
            if (p == PaddingMode.None || p == PaddingMode.Zeros || data.Length == 0) return data;
            int pad = data[data.Length - 1];
            if (pad < 1 || pad > block || pad > data.Length) throw new CryptographicException("Padding is invalid and cannot be removed.");
            if (p == PaddingMode.PKCS7)
                for (int i = data.Length - pad; i < data.Length; i++)
                    if (data[i] != pad) throw new CryptographicException("Padding is invalid and cannot be removed.");
            if (p == PaddingMode.ANSIX923)
                for (int i = data.Length - pad; i < data.Length - 1; i++)
                    if (data[i] != 0) throw new CryptographicException("Padding is invalid and cannot be removed.");
            var o = new byte[data.Length - pad];
            Array.Copy(data, o, o.Length);
            return o;
        }

        internal static byte[] Run(SymmetricAlgorithm of, byte[] key, byte[] iv, byte[] data, int mode, bool encrypt, PaddingMode padding)
        {
            CryptoPal.Check(data, "data");
            int block = of.BlockSize / 8;
            if (mode == 1 && (iv == null || iv.Length != block)) throw new CryptographicException("Specified initialization vector (IV) does not match the block size for this algorithm.");
            byte[] input = encrypt ? Pad(data, padding, block) : data;
            if (!encrypt && input.Length % block != 0) throw new CryptographicException("The input data is not a complete block.");
            byte[] r = of.Blocks(key, iv, input, mode, encrypt);
            if (r == null) throw new CryptographicException("Specified key is not a valid size for this algorithm.");
            return encrypt ? r : Unpad(r, padding, block);
        }
    }

    /// <summary>
    /// CBC/ECB as an ICryptoTransform. Whole blocks pass through as they come;
    /// a decryptor that takes a padding off holds the last block back until the
    /// final call, where the padding is checked, as .NET's does.
    /// </summary>
    internal sealed class AesTransform : ICryptoTransform
    {
        private readonly SymmetricAlgorithm _of;
        private readonly int _block;
        private readonly byte[] _key;
        private byte[] _iv;
        private readonly byte[] _iv0;
        private readonly int _mode;
        private readonly PaddingMode _padding;
        private readonly bool _encrypt;
        private byte[] _held;

        internal AesTransform(SymmetricAlgorithm of, byte[] key, byte[] iv, bool encrypt)
        {
            (_of, _block) = (of, of.BlockSize / 8);
            _key = (byte[])CryptoPal.Check(key, "rgbKey").Clone();
            _mode = of.Mode == CipherMode.ECB ? 2 : 1;
            if (_mode == 1)
            {
                if (iv == null || iv.Length != _block) throw new CryptographicException("Specified initialization vector (IV) does not match the block size for this algorithm.");
                _iv = (byte[])iv.Clone();
                _iv0 = (byte[])iv.Clone();
            }
            _padding = of.Padding;
            _encrypt = encrypt;
            if (of.Blocks(_key, _iv, new byte[0], _mode, true) == null) throw new CryptographicException("Specified key is not a valid size for this algorithm.");
        }

        public int InputBlockSize => _block;
        public int OutputBlockSize => _block;
        public bool CanTransformMultipleBlocks => true;
        public bool CanReuseTransform => true;

        private byte[] Blocks(byte[] data)
        {
            if (data.Length == 0) return data;
            byte[] r = _of.Blocks(_key, _iv, data, _mode, _encrypt);
            if (_mode == 1)
            {
                // The next IV is the last ciphertext block.
                byte[] last = _encrypt ? r : data;
                _iv = new byte[_block];
                Array.Copy(last, last.Length - _block, _iv, 0, _block);
            }
            return r;
        }

        private bool Holds => !_encrypt && _padding != PaddingMode.None && _padding != PaddingMode.Zeros;

        // What was held back, then the input.
        private byte[] Joined(byte[] input, int offset, int count)
        {
            int held = _held == null ? 0 : _held.Length;
            var all = new byte[held + count];
            if (held > 0) Array.Copy(_held, all, held);
            if (count > 0) Array.Copy(input, offset, all, held, count);
            _held = null;
            return all;
        }

        public int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer"); CryptoPal.Check(outputBuffer, "outputBuffer");
            if (inputCount <= 0) throw new ArgumentOutOfRangeException("inputCount");
            if (inputCount % _block != 0) throw new ArgumentOutOfRangeException("inputCount", "TransformBlock may only process bytes in block sized increments.");
            byte[] all = Joined(inputBuffer, inputOffset, inputCount);
            if (Holds)
            {
                _held = new byte[_block];
                Array.Copy(all, all.Length - _block, _held, 0, _block);
                Array.Resize(ref all, all.Length - _block);
            }
            byte[] r = Blocks(all);
            Array.Copy(r, 0, outputBuffer, outputOffset, r.Length);
            return r.Length;
        }

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer");
            byte[] rest = Joined(inputBuffer, inputOffset, inputCount);
            byte[] r;
            if (_encrypt) r = Blocks(AesCore.Pad(rest, _padding, _block));
            else
            {
                if (rest.Length % _block != 0) throw new CryptographicException("The input data is not a complete block.");
                r = AesCore.Unpad(Blocks(rest), _padding, _block);
            }
            if (_iv0 != null) _iv = (byte[])_iv0.Clone();
            return r;
        }

        public void Dispose() { Array.Clear(_key, 0, _key.Length); }
    }

    /// <summary>
    /// Transforms block by block as it is read or written, and never takes more
    /// from the stream below than the blocks it was asked for: programs move
    /// that stream's position between reads.
    /// </summary>
    public class CryptoStream : Stream
    {
        private readonly Stream _stream;
        private readonly ICryptoTransform _transform;
        private readonly bool _leaveOpen;
        private readonly byte[] _input;
        private int _inputLength;
        private byte[] _output;
        private int _outputLength;
        private bool _finalDone, _canRead, _canWrite;

        public CryptoStream(Stream stream, ICryptoTransform transform, CryptoStreamMode mode) : this(stream, transform, mode, false) { }

        public CryptoStream(Stream stream, ICryptoTransform transform, CryptoStreamMode mode, bool leaveOpen)
        {
            _stream = stream ?? throw new ArgumentNullException("stream");
            _transform = transform ?? throw new ArgumentNullException("transform");
            _leaveOpen = leaveOpen;
            switch (mode)
            {
                case CryptoStreamMode.Read:
                    if (!stream.CanRead) throw new ArgumentException("Stream was not readable.", "stream");
                    _canRead = true;
                    break;
                case CryptoStreamMode.Write:
                    if (!stream.CanWrite) throw new ArgumentException("Stream was not writable.", "stream");
                    _canWrite = true;
                    break;
                default:
                    throw new ArgumentException("Value was invalid.", "mode");
            }
            _input = new byte[transform.InputBlockSize];
            _output = new byte[transform.OutputBlockSize];
        }

        public bool HasFlushedFinalBlock => _finalDone;
        public override bool CanRead => _canRead;
        public override bool CanWrite => _canWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException("Stream does not support seeking.");
        public override long Position { get => throw new NotSupportedException("Stream does not support seeking."); set => throw new NotSupportedException("Stream does not support seeking."); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Stream does not support seeking.");
        public override void SetLength(long value) => throw new NotSupportedException("Stream does not support seeking.");

        public override void Flush()
        {
            if (_canWrite) _stream.Flush();
        }

        private static void Range(byte[] buffer, int offset, int count)
        {
            CryptoPal.Check(buffer, "buffer");
            if (offset < 0) throw new ArgumentOutOfRangeException("offset", "Non-negative number required.");
            if ((uint)count > (uint)(buffer.Length - offset)) throw new ArgumentOutOfRangeException("count", "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Range(buffer, offset, count);
            if (!_canRead) throw new NotSupportedException("Stream does not support reading.");
            int inSize = _input.Length;
            while (true)
            {
                if (_outputLength != 0)
                {
                    int n = Math.Min(_outputLength, count);
                    Buffer.BlockCopy(_output, 0, buffer, offset, n);
                    _outputLength -= n;
                    if (_outputLength != 0) Buffer.BlockCopy(_output, n, _output, 0, _outputLength);
                    return n;
                }
                if (_finalDone || count == 0) return 0;

                // Several blocks at once, straight into the caller's buffer.
                int blocks = count / _transform.OutputBlockSize;
                if (blocks > 1 && _transform.CanTransformMultipleBlocks)
                {
                    var some = new byte[blocks * inSize];
                    int total = _inputLength + _stream.Read(some, _inputLength, some.Length - _inputLength);
                    if (total < inSize) Buffer.BlockCopy(some, _inputLength, _input, _inputLength, total - _inputLength);
                    else
                    {
                        Buffer.BlockCopy(_input, 0, some, 0, _inputLength);
                        int whole = total / inSize * inSize;
                        Buffer.BlockCopy(some, whole, _input, 0, total - whole);
                        _inputLength = total - whole;
                        int made = _transform.TransformBlock(some, 0, whole, buffer, offset);
                        if (made != 0) return made;
                        continue;
                    }
                    _inputLength = total;
                }

                while (_inputLength < inSize)
                {
                    int read = _stream.Read(_input, _inputLength, inSize - _inputLength);
                    if (read <= 0) break;
                    _inputLength += read;
                }
                if (_inputLength < inSize)
                {
                    _output = _transform.TransformFinalBlock(_input, 0, _inputLength);
                    _outputLength = _output.Length;
                    _finalDone = true;
                }
                else _outputLength = _transform.TransformBlock(_input, 0, inSize, _output, 0);
                _inputLength = 0;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Range(buffer, offset, count);
            if (!_canWrite) throw new NotSupportedException("Stream does not support writing.");
            int inSize = _input.Length;
            if (_inputLength > 0)
            {
                int n = Math.Min(count, inSize - _inputLength);
                Buffer.BlockCopy(buffer, offset, _input, _inputLength, n);
                (_inputLength, offset, count) = (_inputLength + n, offset + n, count - n);
                if (_inputLength < inSize) return;
                int made = _transform.TransformBlock(_input, 0, inSize, _output, 0);
                _stream.Write(_output, 0, made);
                _inputLength = 0;
            }
            while (count >= inSize)
            {
                int blocks = _transform.CanTransformMultipleBlocks ? count / inSize : 1;
                var output = blocks > 1 ? new byte[blocks * _transform.OutputBlockSize] : _output;
                int made = _transform.TransformBlock(buffer, offset, blocks * inSize, output, 0);
                _stream.Write(output, 0, made);
                (offset, count) = (offset + blocks * inSize, count - blocks * inSize);
            }
            if (count > 0) Buffer.BlockCopy(buffer, offset, _input, 0, count);
            _inputLength = count;
        }

        public void FlushFinalBlock()
        {
            if (_finalDone) throw new NotSupportedException("FlushFinalBlock() method was called twice on a CryptoStream. It can only be called once.");
            _finalDone = true;
            if (_canWrite)
            {
                byte[] last = _transform.TransformFinalBlock(_input, 0, _inputLength);
                _stream.Write(last, 0, last.Length);
            }
            if (_stream is CryptoStream inner)
            {
                if (!inner.HasFlushedFinalBlock) inner.FlushFinalBlock();
            }
            else _stream.Flush();
            Array.Clear(_input, 0, _input.Length);
        }

        public ValueTask FlushFinalBlockAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return new ValueTask(Task.FromCanceled(cancellationToken));
            FlushFinalBlock();
            return default;
        }

        public void Clear() => Close();

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing && (_canRead || _canWrite))
                {
                    if (!_finalDone) FlushFinalBlock();
                    if (!_leaveOpen) _stream.Dispose();
                }
            }
            finally
            {
                _canRead = _canWrite = false;
                base.Dispose(disposing);
            }
        }
    }

    public enum FromBase64TransformMode
    {
        IgnoreWhiteSpaces = 0,
        DoNotIgnoreWhiteSpaces = 1,
    }

    public class ToBase64Transform : ICryptoTransform
    {
        public int InputBlockSize => 3;
        public int OutputBlockSize => 4;
        public bool CanTransformMultipleBlocks => true;
        public virtual bool CanReuseTransform => true;

        private static byte[] Text(byte[] input, int offset, int count)
        {
            string text = Convert.ToBase64String(input, offset, count);
            var bytes = new byte[text.Length];
            for (int n = 0; n < bytes.Length; n++) bytes[n] = (byte)text[n];
            return bytes;
        }

        public int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer"); CryptoPal.Check(outputBuffer, "outputBuffer");
            if (inputCount <= 0 || inputCount % 3 != 0) throw new CryptographicException("The length of the data to transform is invalid.");
            byte[] text = Text(inputBuffer, inputOffset, inputCount);
            Buffer.BlockCopy(text, 0, outputBuffer, outputOffset, text.Length);
            return text.Length;
        }

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount) => Text(CryptoPal.Check(inputBuffer, "inputBuffer"), inputOffset, inputCount);

        public void Clear() => Dispose();
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }

    public class FromBase64Transform : ICryptoTransform
    {
        private readonly bool _skipSpace;
        // Up to three characters of a group that is not whole yet.
        private readonly char[] _held = new char[4];
        private int _count;

        public FromBase64Transform() : this(FromBase64TransformMode.IgnoreWhiteSpaces) { }
        public FromBase64Transform(FromBase64TransformMode whitespaces) => _skipSpace = whitespaces == FromBase64TransformMode.IgnoreWhiteSpaces;

        public int InputBlockSize => 4;
        public int OutputBlockSize => 3;
        public bool CanTransformMultipleBlocks => true;
        public virtual bool CanReuseTransform => true;

        private byte[] Decoded(byte[] input, int offset, int count)
        {
            var text = new char[_count + count];
            Array.Copy(_held, text, _count);
            int length = _count;
            for (int n = offset; n < offset + count; n++)
            {
                char c = (char)input[n];
                bool space = c == ' ' || c == '\t' || c == '\r' || c == '\n';
                if (space && !_skipSpace) throw new FormatException();
                if (!space) text[length++] = c;
            }
            _count = length & 3;
            length -= _count;
            Array.Copy(text, length, _held, 0, _count);
            return Convert.FromBase64CharArray(text, 0, length);
        }

        public int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer"); CryptoPal.Check(outputBuffer, "outputBuffer");
            byte[] bytes = Decoded(inputBuffer, inputOffset, inputCount);
            Buffer.BlockCopy(bytes, 0, outputBuffer, outputOffset, bytes.Length);
            return bytes.Length;
        }

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount)
        {
            byte[] bytes = Decoded(CryptoPal.Check(inputBuffer, "inputBuffer"), inputOffset, inputCount);
            _count = 0;
            return bytes;
        }

        public void Clear() => Dispose();
        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) => _count = 0;
    }

    public sealed class AesGcm : IDisposable
    {
        private readonly byte[] _key;

        public AesGcm(byte[] key) : this(key, 16) { }

        public AesGcm(byte[] key, int tagSizeInBytes)
        {
            CryptoPal.Check(key, "key");
            if (key.Length != 16 && key.Length != 24 && key.Length != 32) throw new CryptographicException("Specified key is not a valid size for this algorithm.");
            if (tagSizeInBytes < 12 || tagSizeInBytes > 16) throw new ArgumentException("The specified tag is not a valid size for this algorithm.", "tagSizeInBytes");
            _key = (byte[])key.Clone();
            TagSizeInBytes = tagSizeInBytes;
        }

        public AesGcm(ReadOnlySpan<byte> key, int tagSizeInBytes) : this(CryptoPal.Copy(key), tagSizeInBytes) { }

        public int? TagSizeInBytes { get; }
        public static bool IsSupported => true;
        public static KeySizes NonceByteSizes => new KeySizes(12, 12, 1);
        public static KeySizes TagByteSizes => new KeySizes(12, 16, 1);

        public void Encrypt(byte[] nonce, byte[] plaintext, byte[] ciphertext, byte[] tag, byte[] associatedData = null)
        {
            CryptoPal.Check(nonce, "nonce"); CryptoPal.Check(plaintext, "plaintext"); CryptoPal.Check(ciphertext, "ciphertext"); CryptoPal.Check(tag, "tag");
            if (ciphertext.Length != plaintext.Length) throw new ArgumentException("Plaintext and ciphertext must have the same length.");
            if (tag.Length != (TagSizeInBytes ?? 16)) throw new ArgumentException("The specified tag is not a valid size for this algorithm.", "tag");
            byte[] r = CryptoPal.GcmEncrypt(_key, nonce, plaintext, associatedData ?? new byte[0]);
            Array.Copy(r, 0, ciphertext, 0, plaintext.Length);
            Array.Copy(r, plaintext.Length, tag, 0, tag.Length);
        }

        public void Decrypt(byte[] nonce, byte[] ciphertext, byte[] tag, byte[] plaintext, byte[] associatedData = null)
        {
            CryptoPal.Check(nonce, "nonce"); CryptoPal.Check(ciphertext, "ciphertext"); CryptoPal.Check(tag, "tag"); CryptoPal.Check(plaintext, "plaintext");
            if (ciphertext.Length != plaintext.Length) throw new ArgumentException("Plaintext and ciphertext must have the same length.");
            byte[] r = CryptoPal.GcmDecrypt(_key, nonce, ciphertext, tag, associatedData ?? new byte[0]);
            if (r == null)
            {
                Array.Clear(plaintext, 0, plaintext.Length);
                throw new AuthenticationTagMismatchException();
            }
            Array.Copy(r, plaintext, r.Length);
        }

        public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag, ReadOnlySpan<byte> associatedData = default)
        {
            var c = new byte[plaintext.Length];
            var t = new byte[tag.Length];
            Encrypt(CryptoPal.Copy(nonce), CryptoPal.Copy(plaintext), c, t, CryptoPal.Copy(associatedData));
            CryptoPal.Put(c, ciphertext);
            CryptoPal.Put(t, tag);
        }

        public void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext, ReadOnlySpan<byte> associatedData = default)
        {
            var p = new byte[ciphertext.Length];
            Decrypt(CryptoPal.Copy(nonce), CryptoPal.Copy(ciphertext), CryptoPal.Copy(tag), p, CryptoPal.Copy(associatedData));
            CryptoPal.Put(p, plaintext);
        }

        public void Dispose() { Array.Clear(_key, 0, _key.Length); }
    }
}
