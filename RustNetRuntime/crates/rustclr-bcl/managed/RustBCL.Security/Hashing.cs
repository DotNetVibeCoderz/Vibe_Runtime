using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace System.Security.Cryptography
{
    /// <summary>The algorithms in rustclr-crypto, reached from C#.</summary>
    internal static class CryptoPal
    {
        internal const int Md5 = 0, Sha1 = 1, Sha256 = 2, Sha384 = 3, Sha512 = 4;

        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Hash(int alg, byte[] data, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Hmac(int alg, byte[] key, byte[] data, int offset, int count);
        /// <summary>A running hash (key null) or HMAC, as an opaque state blob.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Begin(int alg, byte[] key);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Update(byte[] state, bool keyed, byte[] data, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Finish(byte[] state, bool keyed);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Pbkdf2(int alg, byte[] password, byte[] salt, int iterations, int length);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool Random(byte[] buffer);
        /// <summary>Whole blocks; mode 1 CBC, 2 ECB. Null for a bad key/IV/length.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Aes(byte[] key, byte[] iv, byte[] data, int mode, bool encrypt);
        /// <summary>Ciphertext followed by the 16-byte tag.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] GcmEncrypt(byte[] key, byte[] nonce, byte[] plaintext, byte[] aad);
        /// <summary>Null when the tag does not match.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] GcmDecrypt(byte[] key, byte[] nonce, byte[] ciphertext, byte[] tag, byte[] aad);

        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcGenerate();
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcPublic(byte[] privateKey);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] EcSign(byte[] privateKey, byte[] hash);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool EcVerify(byte[] publicKey, byte[] hash, byte[] signature);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern bool RsaVerify(byte[] modulus, byte[] exponent, int alg, byte[] hash, byte[] signature);

        internal static int Of(HashAlgorithmName name)
        {
            switch (name.Name)
            {
                case "MD5": return Md5;
                case "SHA1": return Sha1;
                case "SHA256": return Sha256;
                case "SHA384": return Sha384;
                case "SHA512": return Sha512;
                default: throw new CryptographicException("'" + name.Name + "' is not a known hash algorithm.");
            }
        }

        internal static int Length(int alg) => alg == Md5 ? 16 : alg == Sha1 ? 20 : alg == Sha256 ? 32 : alg == Sha384 ? 48 : 64;

        internal static byte[] Copy(ReadOnlySpan<byte> s)
        {
            var a = new byte[s.Length];
            for (int i = 0; i < a.Length; i++) a[i] = s[i];
            return a;
        }

        /// <summary>Whether a result of that size has room.</summary>
        internal static bool TryPut(int size, Span<byte> destination, out int bytesWritten)
        {
            bytesWritten = destination.Length < size ? 0 : size;
            return bytesWritten > 0;
        }

        internal static void Put(byte[] from, Span<byte> to)
        {
            if (to.Length < from.Length) throw new ArgumentException("Destination is too short.", "destination");
            for (int i = 0; i < from.Length; i++) to[i] = from[i];
        }

        internal static byte[] Check(byte[] data, string name = "buffer")
        {
            if (data == null) throw new ArgumentNullException(name);
            return data;
        }

        internal static byte[] ReadAll(Stream s)
        {
            if (s == null) throw new ArgumentNullException("inputStream");
            var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
            return ms.ToArray();
        }
        internal static async System.Threading.Tasks.Task<byte[]> ReadAllAsync(Stream s, System.Threading.CancellationToken cancellationToken)
        {
            if (s == null) throw new ArgumentNullException("source");
            cancellationToken.ThrowIfCancellationRequested();
            var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf, 0, buf.Length, cancellationToken).ConfigureAwait(false)) > 0) ms.Write(buf, 0, n);
            return ms.ToArray();
        }
    }

    public class CryptographicException : SystemException
    {
        public CryptographicException() : base("Error occurred during a cryptographic operation.") { }
        public CryptographicException(string message) : base(message) { }
        public CryptographicException(string message, Exception inner) : base(message, inner) { }
        public CryptographicException(int hr) : this() { }
    }

    public sealed class AuthenticationTagMismatchException : CryptographicException
    {
        public AuthenticationTagMismatchException() : base("The computed authentication tag did not match the input authentication tag.") { }
        public AuthenticationTagMismatchException(string message) : base(message) { }
    }

    public readonly struct HashAlgorithmName : IEquatable<HashAlgorithmName>
    {
        public HashAlgorithmName(string name) { Name = name; }
        public string Name { get; }
        public static HashAlgorithmName MD5 => new HashAlgorithmName("MD5");
        public static HashAlgorithmName SHA1 => new HashAlgorithmName("SHA1");
        public static HashAlgorithmName SHA256 => new HashAlgorithmName("SHA256");
        public static HashAlgorithmName SHA384 => new HashAlgorithmName("SHA384");
        public static HashAlgorithmName SHA512 => new HashAlgorithmName("SHA512");
        public bool Equals(HashAlgorithmName other) => string.Equals(Name, other.Name);
        public override bool Equals(object obj) => obj is HashAlgorithmName o && Equals(o);
        public override int GetHashCode() => Name == null ? 0 : Name.GetHashCode();
        public override string ToString() => Name ?? "";
        public static bool operator ==(HashAlgorithmName left, HashAlgorithmName right) => left.Equals(right);
        public static bool operator !=(HashAlgorithmName left, HashAlgorithmName right) => !left.Equals(right);
        public static HashAlgorithmName FromOid(string oidValue)
        {
            switch (oidValue)
            {
                case "1.2.840.113549.2.5": return MD5;
                case "1.3.14.3.2.26": return SHA1;
                case "2.16.840.1.101.3.4.2.1": return SHA256;
                case "2.16.840.1.101.3.4.2.2": return SHA384;
                case "2.16.840.1.101.3.4.2.3": return SHA512;
                default: throw new CryptographicException("Unknown OID " + oidValue);
            }
        }
    }

    public interface ICryptoTransform : IDisposable
    {
        int InputBlockSize { get; }
        int OutputBlockSize { get; }
        bool CanTransformMultipleBlocks { get; }
        bool CanReuseTransform { get; }
        int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset);
        byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount);
    }

    /// <summary>
    /// A hash in progress. The running state lives in a byte[] (rustclr-crypto
    /// serialises it), so an instance can be used from any thread.
    /// </summary>
    public abstract class HashAlgorithm : IDisposable, ICryptoTransform
    {
        private byte[] _state;
        private bool _disposed;
        protected int HashSizeValue;
        protected internal byte[] HashValue;
        protected int State;

        internal int Algorithm;
        internal byte[] HmacKey;

        protected HashAlgorithm() { }

        public virtual int HashSize => HashSizeValue;
        public virtual byte[] Hash
        {
            get
            {
                if (_disposed) throw new ObjectDisposedException(null);
                if (State != 0) throw new CryptographicException("Hash must be finalized before the hash value is retrieved.");
                return HashValue == null ? null : (byte[])HashValue.Clone();
            }
        }

        public int InputBlockSize => 1;
        public int OutputBlockSize => 1;
        public bool CanTransformMultipleBlocks => true;
        public virtual bool CanReuseTransform => true;

        [Obsolete]
        public static HashAlgorithm Create() => SHA256.Create();

        public byte[] ComputeHash(byte[] buffer) => ComputeHash(CryptoPal.Check(buffer), 0, buffer.Length);

        public byte[] ComputeHash(byte[] buffer, int offset, int count)
        {
            CryptoPal.Check(buffer);
            if (offset < 0 || count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException("count");
            if (_disposed) throw new ObjectDisposedException(null);
            HashCore(buffer, offset, count);
            HashValue = HashFinal();
            State = 0;
            Initialize();
            return (byte[])HashValue.Clone();
        }

        public bool TryComputeHash(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten)
        {
            if (!CryptoPal.TryPut(HashSizeValue / 8, destination, out bytesWritten)) return false;
            CryptoPal.Put(ComputeHash(CryptoPal.Copy(source)), destination);
            return true;
        }

        public byte[] ComputeHash(Stream inputStream)
        {
            if (_disposed) throw new ObjectDisposedException(null);
            var buf = new byte[65536];
            int n;
            while ((n = inputStream.Read(buf, 0, buf.Length)) > 0) HashCore(buf, 0, n);
            HashValue = HashFinal();
            State = 0;
            Initialize();
            return (byte[])HashValue.Clone();
        }

        public int TransformBlock(byte[] inputBuffer, int inputOffset, int inputCount, byte[] outputBuffer, int outputOffset)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer");
            State = 1;
            HashCore(inputBuffer, inputOffset, inputCount);
            if (outputBuffer != null && (inputBuffer != outputBuffer || inputOffset != outputOffset))
                Array.Copy(inputBuffer, inputOffset, outputBuffer, outputOffset, inputCount);
            return inputCount;
        }

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount)
        {
            CryptoPal.Check(inputBuffer, "inputBuffer");
            HashCore(inputBuffer, inputOffset, inputCount);
            HashValue = HashFinal();
            var copy = new byte[inputCount];
            Array.Copy(inputBuffer, inputOffset, copy, 0, inputCount);
            State = 0;
            Initialize();
            return copy;
        }

        protected virtual void HashCore(byte[] array, int ibStart, int cbSize)
        {
            if (_state == null) _state = CryptoPal.Begin(Algorithm, HmacKey);
            _state = CryptoPal.Update(_state, HmacKey != null, array, ibStart, cbSize);
        }

        protected virtual byte[] HashFinal()
        {
            if (_state == null) _state = CryptoPal.Begin(Algorithm, HmacKey);
            var r = CryptoPal.Finish(_state, HmacKey != null);
            _state = null;
            return r;
        }

        public virtual void Initialize() { _state = null; }

        public void Clear() => Dispose();

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            _disposed = true;
            _state = null;
            if (HmacKey != null) Array.Clear(HmacKey, 0, HmacKey.Length);
        }

        internal void Setup(int alg)
        {
            Algorithm = alg;
            HashSizeValue = CryptoPal.Length(alg) * 8;
        }
    }

    public abstract class MD5 : HashAlgorithm
    {
        public const int HashSizeInBits = 128, HashSizeInBytes = 16;
        protected MD5() { Setup(CryptoPal.Md5); }
        public static new MD5 Create() => new Impl();
        public static byte[] HashData(byte[] source) => CryptoPal.Hash(CryptoPal.Md5, CryptoPal.Check(source, "source"), 0, source.Length);
        public static byte[] HashData(ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(source));
        public static byte[] HashData(Stream source) => HashData(CryptoPal.ReadAll(source));
        public static async System.Threading.Tasks.ValueTask<byte[]> HashDataAsync(Stream source, System.Threading.CancellationToken cancellationToken = default) => HashData(await CryptoPal.ReadAllAsync(source, cancellationToken).ConfigureAwait(false));
        public static int HashData(ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static int HashData(Stream source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(source, destination) > 0;
        private sealed class Impl : MD5 { }
    }

    public abstract class SHA1 : HashAlgorithm
    {
        public const int HashSizeInBits = 160, HashSizeInBytes = 20;
        protected SHA1() { Setup(CryptoPal.Sha1); }
        public static new SHA1 Create() => new Impl();
        public static byte[] HashData(byte[] source) => CryptoPal.Hash(CryptoPal.Sha1, CryptoPal.Check(source, "source"), 0, source.Length);
        public static byte[] HashData(ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(source));
        public static byte[] HashData(Stream source) => HashData(CryptoPal.ReadAll(source));
        public static async System.Threading.Tasks.ValueTask<byte[]> HashDataAsync(Stream source, System.Threading.CancellationToken cancellationToken = default) => HashData(await CryptoPal.ReadAllAsync(source, cancellationToken).ConfigureAwait(false));
        public static int HashData(ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static int HashData(Stream source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(source, destination) > 0;
        private sealed class Impl : SHA1 { }
    }

    public abstract class SHA256 : HashAlgorithm
    {
        public const int HashSizeInBits = 256, HashSizeInBytes = 32;
        protected SHA256() { Setup(CryptoPal.Sha256); }
        public static new SHA256 Create() => new Impl();
        public static byte[] HashData(byte[] source) => CryptoPal.Hash(CryptoPal.Sha256, CryptoPal.Check(source, "source"), 0, source.Length);
        public static byte[] HashData(ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(source));
        public static byte[] HashData(Stream source) => HashData(CryptoPal.ReadAll(source));
        public static async System.Threading.Tasks.ValueTask<byte[]> HashDataAsync(Stream source, System.Threading.CancellationToken cancellationToken = default) => HashData(await CryptoPal.ReadAllAsync(source, cancellationToken).ConfigureAwait(false));
        public static int HashData(ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static int HashData(Stream source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(source, destination) > 0;
        private sealed class Impl : SHA256 { }
    }

    public abstract class SHA384 : HashAlgorithm
    {
        public const int HashSizeInBits = 384, HashSizeInBytes = 48;
        protected SHA384() { Setup(CryptoPal.Sha384); }
        public static new SHA384 Create() => new Impl();
        public static byte[] HashData(byte[] source) => CryptoPal.Hash(CryptoPal.Sha384, CryptoPal.Check(source, "source"), 0, source.Length);
        public static byte[] HashData(ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(source));
        public static byte[] HashData(Stream source) => HashData(CryptoPal.ReadAll(source));
        public static async System.Threading.Tasks.ValueTask<byte[]> HashDataAsync(Stream source, System.Threading.CancellationToken cancellationToken = default) => HashData(await CryptoPal.ReadAllAsync(source, cancellationToken).ConfigureAwait(false));
        public static int HashData(ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static int HashData(Stream source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(source, destination) > 0;
        private sealed class Impl : SHA384 { }
    }

    public abstract class SHA512 : HashAlgorithm
    {
        public const int HashSizeInBits = 512, HashSizeInBytes = 64;
        protected SHA512() { Setup(CryptoPal.Sha512); }
        public static new SHA512 Create() => new Impl();
        public static byte[] HashData(byte[] source) => CryptoPal.Hash(CryptoPal.Sha512, CryptoPal.Check(source, "source"), 0, source.Length);
        public static byte[] HashData(ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(source));
        public static byte[] HashData(Stream source) => HashData(CryptoPal.ReadAll(source));
        public static async System.Threading.Tasks.ValueTask<byte[]> HashDataAsync(Stream source, System.Threading.CancellationToken cancellationToken = default) => HashData(await CryptoPal.ReadAllAsync(source, cancellationToken).ConfigureAwait(false));
        public static int HashData(ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static int HashData(Stream source, Span<byte> destination) { var h = HashData(source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(source, destination) > 0;
        private sealed class Impl : SHA512 { }
    }

    public abstract class KeyedHashAlgorithm : HashAlgorithm
    {
        protected byte[] KeyValue;

        public virtual byte[] Key
        {
            get => (byte[])KeyValue.Clone();
            set
            {
                KeyValue = (byte[])CryptoPal.Check(value, "value").Clone();
                HmacKey = (byte[])KeyValue.Clone();
                Initialize();
            }
        }
    }

    public abstract class HMAC : KeyedHashAlgorithm
    {
        protected HMAC() { }
        public string HashName { get; set; }

        internal void Init(int alg, byte[] key, string name)
        {
            Setup(alg);
            HashName = name;
            if (key == null)
            {
                key = new byte[alg >= CryptoPal.Sha384 ? 128 : 64];
                RandomNumberGenerator.Fill(key);
            }
            Key = key;
        }

        internal static byte[] Data(int alg, byte[] key, byte[] source) =>
            CryptoPal.Hmac(alg, CryptoPal.Check(key, "key"), CryptoPal.Check(source, "source"), 0, source.Length);
    }

    public class HMACMD5 : HMAC
    {
        public const int HashSizeInBits = 128, HashSizeInBytes = 16;
        public static int HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(key, source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(key, source, destination) > 0;
        public static byte[] HashData(byte[] key, Stream source) => HashData(key, CryptoPal.ReadAll(source));
        public static byte[] HashData(ReadOnlySpan<byte> key, Stream source) => HashData(CryptoPal.Copy(key), CryptoPal.ReadAll(source));
        public HMACMD5() : this(null) { }
        public HMACMD5(byte[] key) { Init(CryptoPal.Md5, key, "MD5"); }
        public static byte[] HashData(byte[] key, byte[] source) => Data(CryptoPal.Md5, key, source);
        public static byte[] HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(key), CryptoPal.Copy(source));
    }

    public class HMACSHA1 : HMAC
    {
        public const int HashSizeInBits = 160, HashSizeInBytes = 20;
        public static int HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(key, source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(key, source, destination) > 0;
        public static byte[] HashData(byte[] key, Stream source) => HashData(key, CryptoPal.ReadAll(source));
        public static byte[] HashData(ReadOnlySpan<byte> key, Stream source) => HashData(CryptoPal.Copy(key), CryptoPal.ReadAll(source));
        public HMACSHA1() : this(null) { }
        public HMACSHA1(byte[] key) { Init(CryptoPal.Sha1, key, "SHA1"); }
        public static byte[] HashData(byte[] key, byte[] source) => Data(CryptoPal.Sha1, key, source);
        public static byte[] HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(key), CryptoPal.Copy(source));
    }

    public class HMACSHA256 : HMAC
    {
        public const int HashSizeInBits = 256, HashSizeInBytes = 32;
        public static int HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(key, source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(key, source, destination) > 0;
        public static byte[] HashData(byte[] key, Stream source) => HashData(key, CryptoPal.ReadAll(source));
        public static byte[] HashData(ReadOnlySpan<byte> key, Stream source) => HashData(CryptoPal.Copy(key), CryptoPal.ReadAll(source));
        public HMACSHA256() : this(null) { }
        public HMACSHA256(byte[] key) { Init(CryptoPal.Sha256, key, "SHA256"); }
        public static byte[] HashData(byte[] key, byte[] source) => Data(CryptoPal.Sha256, key, source);
        public static byte[] HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(key), CryptoPal.Copy(source));
    }

    public class HMACSHA384 : HMAC
    {
        public const int HashSizeInBits = 384, HashSizeInBytes = 48;
        public static int HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(key, source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(key, source, destination) > 0;
        public static byte[] HashData(byte[] key, Stream source) => HashData(key, CryptoPal.ReadAll(source));
        public static byte[] HashData(ReadOnlySpan<byte> key, Stream source) => HashData(CryptoPal.Copy(key), CryptoPal.ReadAll(source));
        public HMACSHA384() : this(null) { }
        public HMACSHA384(byte[] key) { Init(CryptoPal.Sha384, key, "SHA384"); }
        public static byte[] HashData(byte[] key, byte[] source) => Data(CryptoPal.Sha384, key, source);
        public static byte[] HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(key), CryptoPal.Copy(source));
    }

    public class HMACSHA512 : HMAC
    {
        public const int HashSizeInBits = 512, HashSizeInBytes = 64;
        public static int HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination) { var h = HashData(key, source); CryptoPal.Put(h, destination); return h.Length; }
        public static bool TryHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashSizeInBytes, destination, out bytesWritten) && HashData(key, source, destination) > 0;
        public static byte[] HashData(byte[] key, Stream source) => HashData(key, CryptoPal.ReadAll(source));
        public static byte[] HashData(ReadOnlySpan<byte> key, Stream source) => HashData(CryptoPal.Copy(key), CryptoPal.ReadAll(source));
        public HMACSHA512() : this(null) { }
        public HMACSHA512(byte[] key) { Init(CryptoPal.Sha512, key, "SHA512"); }
        public static byte[] HashData(byte[] key, byte[] source) => Data(CryptoPal.Sha512, key, source);
        public static byte[] HashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) => HashData(CryptoPal.Copy(key), CryptoPal.Copy(source));
    }

    public sealed class IncrementalHash : IDisposable
    {
        private readonly int _alg;
        private readonly byte[] _key;
        private byte[] _state;

        private IncrementalHash(HashAlgorithmName name, byte[] key)
        {
            AlgorithmName = name;
            _alg = CryptoPal.Of(name);
            _key = key;
            _state = CryptoPal.Begin(_alg, _key);
        }

        public HashAlgorithmName AlgorithmName { get; }
        public int HashLengthInBytes => CryptoPal.Length(_alg);

        public static IncrementalHash CreateHash(HashAlgorithmName hashAlgorithm) => new IncrementalHash(hashAlgorithm, null);
        public static IncrementalHash CreateHMAC(HashAlgorithmName hashAlgorithm, byte[] key) =>
            new IncrementalHash(hashAlgorithm, (byte[])CryptoPal.Check(key, "key").Clone());
        public static IncrementalHash CreateHMAC(HashAlgorithmName hashAlgorithm, ReadOnlySpan<byte> key) =>
            new IncrementalHash(hashAlgorithm, CryptoPal.Copy(key));

        public void AppendData(byte[] data) => AppendData(CryptoPal.Check(data, "data"), 0, data.Length);
        public void AppendData(ReadOnlySpan<byte> data) { var a = CryptoPal.Copy(data); AppendData(a, 0, a.Length); }

        public void AppendData(byte[] data, int offset, int count)
        {
            CryptoPal.Check(data, "data");
            if (offset < 0 || count < 0 || count > data.Length - offset) throw new ArgumentOutOfRangeException("count");
            _state = CryptoPal.Update(_state, _key != null, data, offset, count);
        }

        public byte[] GetCurrentHash() => CryptoPal.Finish(_state, _key != null);

        public int GetCurrentHash(Span<byte> destination) { var h = GetCurrentHash(); CryptoPal.Put(h, destination); return h.Length; }
        public bool TryGetCurrentHash(Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashLengthInBytes, destination, out bytesWritten) && GetCurrentHash(destination) > 0;
        public bool TryGetHashAndReset(Span<byte> destination, out int bytesWritten) => CryptoPal.TryPut(HashLengthInBytes, destination, out bytesWritten) && GetHashAndReset(destination) > 0;
        public IncrementalHash Duplicate() => new IncrementalHash(AlgorithmName, _key) { _state = (byte[])_state.Clone() };

        public byte[] GetHashAndReset()
        {
            var r = CryptoPal.Finish(_state, _key != null);
            _state = CryptoPal.Begin(_alg, _key);
            return r;
        }

        public int GetHashAndReset(Span<byte> destination) { var h = GetHashAndReset(); CryptoPal.Put(h, destination); return h.Length; }

        public void Dispose() { _state = null; }
    }

    public abstract class RandomNumberGenerator : IDisposable
    {
        protected RandomNumberGenerator() { }

        public static RandomNumberGenerator Create() => new Impl();
        public static RandomNumberGenerator Create(string rngName) => new Impl();

        public abstract void GetBytes(byte[] data);

        public virtual void GetBytes(byte[] data, int offset, int count)
        {
            CryptoPal.Check(data, "data");
            if (offset < 0 || count < 0 || count > data.Length - offset) throw new ArgumentOutOfRangeException("count");
            var tmp = new byte[count];
            GetBytes(tmp);
            Array.Copy(tmp, 0, data, offset, count);
        }

        public virtual void GetBytes(Span<byte> data)
        {
            var tmp = new byte[data.Length];
            GetBytes(tmp);
            CryptoPal.Put(tmp, data);
        }

        public virtual void GetNonZeroBytes(byte[] data)
        {
            CryptoPal.Check(data, "data");
            var one = new byte[1];
            for (int i = 0; i < data.Length; i++)
            {
                do { Fill(one); } while (one[0] == 0);
                data[i] = one[0];
            }
        }

        public static void Fill(Span<byte> data)
        {
            var tmp = GetBytes(data.Length);
            for (int i = 0; i < tmp.Length; i++) data[i] = tmp[i];
        }

        internal static void Fill(byte[] data)
        {
            if (!CryptoPal.Random(data)) throw new CryptographicException("This host has no secure random number generator.");
        }

        public static byte[] GetBytes(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException("count");
            var b = new byte[count];
            Fill(b);
            return b;
        }

        public static int GetInt32(int toExclusive) => GetInt32(0, toExclusive);

        public static int GetInt32(int fromInclusive, int toExclusive)
        {
            if (fromInclusive >= toExclusive) throw new ArgumentException("Range of random number does not contain at least one possibility.");
            uint range = (uint)(toExclusive - fromInclusive) - 1;
            if (range == 0) return fromInclusive;
            uint mask = range;
            mask |= mask >> 1; mask |= mask >> 2; mask |= mask >> 4; mask |= mask >> 8; mask |= mask >> 16;
            var b = new byte[4];
            uint v;
            do
            {
                Fill(b);
                v = (uint)(b[0] | b[1] << 8 | b[2] << 16 | b[3] << 24) & mask;
            } while (v > range);
            return (int)v + fromInclusive;
        }

        public static void GetItems<T>(ReadOnlySpan<T> choices, Span<T> destination)
        {
            if (choices.IsEmpty) throw new ArgumentException("Span may not be empty.", "choices");
            for (int i = 0; i < destination.Length; i++) destination[i] = choices[GetInt32(choices.Length)];
        }

        public static T[] GetItems<T>(ReadOnlySpan<T> choices, int length)
        {
            if (length < 0) throw new ArgumentOutOfRangeException("length", "Non-negative number required.");
            var items = new T[length];
            GetItems(choices, items.AsSpan());
            return items;
        }

        public static string GetString(ReadOnlySpan<char> choices, int length) => new string(GetItems(choices, length));

        public static void Shuffle<T>(Span<T> values)
        {
            for (int i = 0; i < values.Length - 1; i++)
            {
                int j = GetInt32(i, values.Length);
                if (j != i) (values[i], values[j]) = (values[j], values[i]);
            }
        }

        public static void GetHexString(Span<char> destination, bool lowercase = false) => GetHexString(destination.Length, lowercase).AsSpan().CopyTo(destination);

        public static string GetHexString(int stringLength, bool lowercase = false)
        {
            var b = GetBytes((stringLength + 1) / 2);
            var sb = new StringBuilder(stringLength);
            string digits = lowercase ? "0123456789abcdef" : "0123456789ABCDEF";
            for (int i = 0; sb.Length < stringLength; i++)
            {
                sb.Append(digits[b[i] >> 4]);
                if (sb.Length < stringLength) sb.Append(digits[b[i] & 15]);
            }
            return sb.ToString();
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing) { }

        private sealed class Impl : RandomNumberGenerator
        {
            public override void GetBytes(byte[] data) => Fill(CryptoPal.Check(data, "data"));
        }
    }

    public static class CryptographicOperations
    {
        public static bool FixedTimeEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            if (left.Length != right.Length) return false;
            int diff = 0;
            for (int i = 0; i < left.Length; i++) diff |= left[i] ^ right[i];
            return diff == 0;
        }

        public static void ZeroMemory(Span<byte> buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = 0;
        }

        public static byte[] HashData(HashAlgorithmName hashAlgorithm, byte[] source) =>
            CryptoPal.Hash(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(source, "source"), 0, source.Length);

        public static byte[] HmacData(HashAlgorithmName hashAlgorithm, byte[] key, byte[] source) =>
            CryptoPal.Hmac(CryptoPal.Of(hashAlgorithm), CryptoPal.Check(key, "key"), CryptoPal.Check(source, "source"), 0, source.Length);
    }

    public abstract class DeriveBytes : IDisposable
    {
        public abstract byte[] GetBytes(int cb);
        public abstract void Reset();
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { }
    }

    /// <summary>RFC 5869.</summary>
    public static class HKDF
    {
        static byte[] Expanded(HashAlgorithmName name, byte[] prk, int length, byte[] info)
        {
            int alg = CryptoPal.Of(name), size = CryptoPal.Length(alg);
            if (prk.Length < size) throw new ArgumentException("The pseudo-random key length must be at least " + size + " bytes.", "prk");
            if (length <= 0) throw new ArgumentOutOfRangeException("outputLength", length, "outputLength ('" + length + "') must be a non-negative and non-zero value.");
            if (length > 255 * size) throw new ArgumentOutOfRangeException("outputLength", "Output keying material length can be at most " + 255 * size + " bytes (255 * hash length).");
            var output = new byte[length];
            var last = new byte[0];
            for (int at = 0, n = 1; at < length; at += size, n++)
            {
                var text = new byte[last.Length + info.Length + 1];
                last.CopyTo(text, 0);
                info.CopyTo(text, last.Length);
                text[text.Length - 1] = (byte)n;
                last = CryptoPal.Hmac(alg, prk, text, 0, text.Length);
                Array.Copy(last, 0, output, at, Math.Min(size, length - at));
            }
            return output;
        }

        public static byte[] Extract(HashAlgorithmName hashAlgorithmName, byte[] ikm, byte[] salt = null)
        {
            CryptoPal.Check(ikm, "ikm");
            int alg = CryptoPal.Of(hashAlgorithmName);
            return CryptoPal.Hmac(alg, salt == null || salt.Length == 0 ? new byte[CryptoPal.Length(alg)] : salt, ikm, 0, ikm.Length);
        }

        public static int Extract(HashAlgorithmName hashAlgorithmName, ReadOnlySpan<byte> ikm, ReadOnlySpan<byte> salt, Span<byte> prk)
        {
            var key = Extract(hashAlgorithmName, CryptoPal.Copy(ikm), CryptoPal.Copy(salt));
            if (prk.Length < key.Length) throw new ArgumentException("Destination is too short.", "prk");
            key.AsSpan().CopyTo(prk);
            return key.Length;
        }

        public static byte[] Expand(HashAlgorithmName hashAlgorithmName, byte[] prk, int outputLength, byte[] info = null) =>
            Expanded(hashAlgorithmName, CryptoPal.Check(prk, "prk"), outputLength, info ?? new byte[0]);

        public static void Expand(HashAlgorithmName hashAlgorithmName, ReadOnlySpan<byte> prk, Span<byte> output, ReadOnlySpan<byte> info) =>
            Expanded(hashAlgorithmName, CryptoPal.Copy(prk), output.Length, CryptoPal.Copy(info)).AsSpan().CopyTo(output);

        public static byte[] DeriveKey(HashAlgorithmName hashAlgorithmName, byte[] ikm, int outputLength, byte[] salt = null, byte[] info = null) =>
            Expanded(hashAlgorithmName, Extract(hashAlgorithmName, ikm, salt), outputLength, info ?? new byte[0]);

        public static void DeriveKey(HashAlgorithmName hashAlgorithmName, ReadOnlySpan<byte> ikm, Span<byte> output, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> info) =>
            DeriveKey(hashAlgorithmName, CryptoPal.Copy(ikm), output.Length, CryptoPal.Copy(salt), CryptoPal.Copy(info)).AsSpan().CopyTo(output);
    }

    public class Rfc2898DeriveBytes : DeriveBytes
    {
        private readonly byte[] _password;
        private readonly byte[] _salt;
        private int _taken;

        public Rfc2898DeriveBytes(string password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
            : this(Encoding.UTF8.GetBytes(password ?? throw new ArgumentNullException("password")), salt, iterations, hashAlgorithm) { }

        public Rfc2898DeriveBytes(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm)
        {
            _password = (byte[])CryptoPal.Check(password, "password").Clone();
            _salt = (byte[])CryptoPal.Check(salt, "salt").Clone();
            if (iterations <= 0) throw new ArgumentOutOfRangeException("iterations");
            IterationCount = iterations;
            HashAlgorithm = hashAlgorithm;
            CryptoPal.Of(hashAlgorithm);
        }

        [Obsolete]
        public Rfc2898DeriveBytes(string password, byte[] salt, int iterations) : this(password, salt, iterations, HashAlgorithmName.SHA1) { }

        [Obsolete]
        public Rfc2898DeriveBytes(string password, byte[] salt) : this(password, salt, 1000) { }
        [Obsolete]
        public Rfc2898DeriveBytes(string password, int saltSize) : this(password, saltSize, 1000) { }
        [Obsolete]
        public Rfc2898DeriveBytes(string password, int saltSize, int iterations) : this(password, saltSize, iterations, HashAlgorithmName.SHA1) { }
        public Rfc2898DeriveBytes(string password, int saltSize, int iterations, HashAlgorithmName hashAlgorithm) : this(password, RandomNumberGenerator.GetBytes(saltSize), iterations, hashAlgorithm) { }
        [Obsolete]
        public Rfc2898DeriveBytes(byte[] password, byte[] salt, int iterations) : this(password, salt, iterations, HashAlgorithmName.SHA1) { }

        public int IterationCount { get; set; }
        public HashAlgorithmName HashAlgorithm { get; }
        public byte[] Salt => (byte[])_salt.Clone();

        /// <summary>The next bytes of the derived stream (successive calls continue it, as on .NET).</summary>
        public override byte[] GetBytes(int cb)
        {
            if (cb <= 0) throw new ArgumentOutOfRangeException("cb");
            var all = CryptoPal.Pbkdf2(CryptoPal.Of(HashAlgorithm), _password, _salt, IterationCount, _taken + cb);
            var r = new byte[cb];
            Array.Copy(all, _taken, r, 0, cb);
            _taken += cb;
            return r;
        }

        public override void Reset() { _taken = 0; }

        public static byte[] Pbkdf2(byte[] password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm, int outputLength)
        {
            CryptoPal.Check(password, "password");
            CryptoPal.Check(salt, "salt");
            if (iterations <= 0) throw new ArgumentOutOfRangeException("iterations");
            if (outputLength < 0) throw new ArgumentOutOfRangeException("outputLength");
            return CryptoPal.Pbkdf2(CryptoPal.Of(hashAlgorithm), password, salt, iterations, outputLength);
        }

        public static byte[] Pbkdf2(string password, byte[] salt, int iterations, HashAlgorithmName hashAlgorithm, int outputLength) =>
            Pbkdf2(Encoding.UTF8.GetBytes(password ?? throw new ArgumentNullException("password")), salt, iterations, hashAlgorithm, outputLength);

        public static byte[] Pbkdf2(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, int iterations, HashAlgorithmName hashAlgorithm, int outputLength) =>
            Pbkdf2(CryptoPal.Copy(password), CryptoPal.Copy(salt), iterations, hashAlgorithm, outputLength);

        protected override void Dispose(bool disposing) { if (disposing) Array.Clear(_password, 0, _password.Length); }
    }
}
