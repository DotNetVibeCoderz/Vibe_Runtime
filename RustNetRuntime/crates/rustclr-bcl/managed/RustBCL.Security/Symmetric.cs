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
    /// a decryptor holds the last block back until the final call, where the
    /// padding is checked, as .NET's does.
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
        private readonly MemoryStream _pending = new MemoryStream();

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

        public int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset)
        {
            _pending.Write(inputBuffer, inputOffset, inputCount);
            byte[] all = _pending.ToArray();
            int whole = all.Length / _block * _block;
            if (!_encrypt && whole == all.Length && whole > 0) whole -= _block;
            if (whole == 0) return 0;
            var chunk = new byte[whole];
            Array.Copy(all, chunk, whole);
            byte[] r = Blocks(chunk);
            Array.Copy(r, 0, outputBuffer, outputOffset, r.Length);
            _pending.SetLength(0);
            _pending.Write(all, whole, all.Length - whole);
            return r.Length;
        }

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount)
        {
            _pending.Write(inputBuffer, inputOffset, inputCount);
            byte[] rest = _pending.ToArray();
            _pending.SetLength(0);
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

    public class CryptoStream : Stream
    {
        private readonly Stream _inner;
        private readonly ICryptoTransform _transform;
        private readonly CryptoStreamMode _mode;
        private readonly bool _leaveOpen;
        private bool _finalDone, _disposed;
        private byte[] _readOut;
        private int _readAt;

        public CryptoStream(Stream stream, ICryptoTransform transform, CryptoStreamMode mode) : this(stream, transform, mode, false) { }

        public CryptoStream(Stream stream, ICryptoTransform transform, CryptoStreamMode mode, bool leaveOpen)
        {
            _inner = stream ?? throw new ArgumentNullException("stream");
            _transform = transform ?? throw new ArgumentNullException("transform");
            _mode = mode;
            _leaveOpen = leaveOpen;
        }

        public bool HasFlushedFinalBlock => _finalDone;
        public override bool CanRead => _mode == CryptoStreamMode.Read;
        public override bool CanWrite => _mode == CryptoStreamMode.Write;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException("Stream does not support seeking.");
        public override long Position { get => throw new NotSupportedException("Stream does not support seeking."); set => throw new NotSupportedException("Stream does not support seeking."); }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_mode != CryptoStreamMode.Write) throw new NotSupportedException("Stream does not support writing.");
            var output = new byte[count + 32];
            int n = _transform.TransformBlock(buffer, offset, count, output, 0);
            if (n > 0) _inner.Write(output, 0, n);
        }

        public void FlushFinalBlock()
        {
            if (_finalDone) throw new NotSupportedException("FlushFinalBlock() method was called twice on a CryptoStream. It can only be called once.");
            _finalDone = true;
            if (_mode == CryptoStreamMode.Write)
            {
                byte[] last = _transform.TransformFinalBlock(new byte[0], 0, 0);
                _inner.Write(last, 0, last.Length);
                _inner.Flush();
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_mode != CryptoStreamMode.Read) throw new NotSupportedException("Stream does not support reading.");
            if (_readOut == null)
            {
                // The whole input, transformed once: simple, and the padding
                // check happens before the first byte is handed out.
                byte[] all = CryptoPal.ReadAll(_inner);
                _readOut = _transform.TransformFinalBlock(all, 0, all.Length);
                _finalDone = true;
            }
            int n = Math.Min(count, _readOut.Length - _readAt);
            Array.Copy(_readOut, _readAt, buffer, offset, n);
            _readAt += n;
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Stream does not support seeking.");
        public override void SetLength(long value) => throw new NotSupportedException("Stream does not support seeking.");

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (!_finalDone && _mode == CryptoStreamMode.Write) FlushFinalBlock();
            if (!_leaveOpen) _inner.Dispose();
            base.Dispose(disposing);
        }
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
