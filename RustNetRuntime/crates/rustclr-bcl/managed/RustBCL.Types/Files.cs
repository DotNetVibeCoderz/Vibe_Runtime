// What System.IO.File has beside its natives (rustclr-bcl/src/files.rs): streams,
// encodings, lines one at a time, spans, the Async members; and files by handle.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace RustBCL.Further
{
    static partial class System_IO_File
    {
        public static FileStream Create(string path) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        public static FileStream Create(string path, int bufferSize) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize);
        public static FileStream Create(string path, int bufferSize, FileOptions options) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize, options);
        public static FileStream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        public static FileStream OpenWrite(string path) => new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        public static FileStream Open(string path, FileMode mode) => Open(path, mode, mode == FileMode.Append ? FileAccess.Write : FileAccess.ReadWrite, FileShare.None);
        public static FileStream Open(string path, FileMode mode, FileAccess access) => Open(path, mode, access, FileShare.None);
        public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share) => new FileStream(path, mode, access, share);
        public static FileStream Open(string path, FileStreamOptions options) => new FileStream(path, options);
        public static StreamReader OpenText(string path) => new StreamReader(path);
        public static StreamWriter CreateText(string path) => new StreamWriter(path);
        public static StreamWriter AppendText(string path) => new StreamWriter(path, true);

        public static SafeFileHandle OpenHandle(string path, FileMode mode = FileMode.Open, FileAccess access = FileAccess.Read, FileShare share = FileShare.Read, FileOptions options = FileOptions.None, long preallocationSize = 0) =>
            new SafeFileHandle(new FileStream(path, mode, access, share, 0, options));

        // Text in an encoding. A file that starts gets the encoding's mark; one
        // that is read says by its mark what it is, whatever the program thinks.
        public static string ReadAllText(string path, Encoding encoding)
        {
            Require(path, encoding);
            using var reader = new StreamReader(path, encoding, true);
            return reader.ReadToEnd();
        }

        public static string[] ReadAllLines(string path, Encoding encoding) => new List<string>(ReadLines(path, encoding)).ToArray();

        public static void WriteAllText(string path, string contents, Encoding encoding)
        {
            Require(path, encoding);
            Store(path, encoding, contents ?? "", false);
        }
        public static void WriteAllText(string path, ReadOnlySpan<char> contents) => WriteAllText(path, contents, Plain);
        public static void WriteAllText(string path, ReadOnlySpan<char> contents, Encoding encoding)
        {
            Require(path, encoding);
            Store(path, encoding, contents, false);
        }
        public static void AppendAllText(string path, string contents, Encoding encoding)
        {
            Require(path, encoding);
            Store(path, encoding, contents ?? "", true);
        }
        public static void AppendAllText(string path, ReadOnlySpan<char> contents) => AppendAllText(path, contents, Plain);
        public static void AppendAllText(string path, ReadOnlySpan<char> contents, Encoding encoding)
        {
            Require(path, encoding);
            Store(path, encoding, contents, true);
        }

        static readonly Encoding Plain = new UTF8Encoding(false, true);

        /// <summary>What File.WriteAllText and AppendAllText leave to this: text no encoding has bytes for.</summary>
        internal static void Strictly(string path, string text, bool append) => Store(path, Plain, text, append);

        static void Store(string path, Encoding encoding, ReadOnlySpan<char> text, bool append)
        {
            using var file = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 0);
            byte[] mark = file.Position == 0 ? encoding.GetPreamble() : [];
            byte[] bytes = new byte[mark.Length + encoding.GetByteCount(text)];
            mark.CopyTo(bytes, 0);
            encoding.GetBytes(text, new Span<byte>(bytes, mark.Length, bytes.Length - mark.Length));
            if (bytes.Length > 0) file.Write(bytes, 0, bytes.Length);
        }

        public static IEnumerable<string> ReadLines(string path) => ReadLines(path, Encoding.UTF8);
        public static IEnumerable<string> ReadLines(string path, Encoding encoding)
        {
            Require(path, encoding);
            return new Lines(path, encoding);
        }

        /// <summary>The file is opened at the call, and once more for whoever walks it again.</summary>
        sealed class Lines(string path, Encoding encoding) : IEnumerable<string>
        {
            StreamReader first = new StreamReader(path, encoding);

            public IEnumerator<string> GetEnumerator() => Walk(Interlocked.Exchange(ref first, null) ?? new StreamReader(path, encoding));
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            static IEnumerator<string> Walk(StreamReader reader)
            {
                using (reader)
                {
                    string line;
                    while ((line = reader.ReadLine()) != null) yield return line;
                }
            }
        }

        public static void WriteAllLines(string path, string[] contents) => WriteAllLines(path, (IEnumerable<string>)contents);
        public static void WriteAllLines(string path, string[] contents, Encoding encoding) => WriteAllLines(path, (IEnumerable<string>)contents, encoding);
        public static void WriteAllLines(string path, IEnumerable<string> contents) => WriteAllLines(path, contents, Plain);
        public static void WriteAllLines(string path, IEnumerable<string> contents, Encoding encoding)
        {
            Require(path, encoding);
            ArgumentNullException.ThrowIfNull(contents);
            using var writer = new StreamWriter(path, false, encoding);
            foreach (string line in contents) writer.WriteLine(line);
        }
        public static void AppendAllLines(string path, IEnumerable<string> contents) => AppendAllLines(path, contents, Plain);
        public static void AppendAllLines(string path, IEnumerable<string> contents, Encoding encoding)
        {
            Require(path, encoding);
            ArgumentNullException.ThrowIfNull(contents);
            using var writer = new StreamWriter(path, true, encoding);
            foreach (string line in contents) writer.WriteLine(line);
        }

        public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes) => File.WriteAllBytes(path, bytes.ToArray());
        public static void AppendAllBytes(string path, byte[] bytes)
        {
            Require(path);
            ArgumentNullException.ThrowIfNull(bytes);
            using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 0);
            if (bytes.Length > 0) file.Write(bytes, 0, bytes.Length);
        }
        public static void AppendAllBytes(string path, ReadOnlySpan<byte> bytes) => AppendAllBytes(path, bytes.ToArray());

        // One time is kept, of the last write: these two only ask whether the file is there.
        public static void SetCreationTime(string path, DateTime creationTime) => File.GetAttributes(path);
        public static void SetCreationTimeUtc(string path, DateTime creationTimeUtc) => File.GetAttributes(path);
        public static void SetLastAccessTime(string path, DateTime lastAccessTime) => File.GetAttributes(path);
        public static void SetLastAccessTimeUtc(string path, DateTime lastAccessTimeUtc) => File.GetAttributes(path);

        // The Async members: the same work on a pool thread, so the caller goes
        // on while the disk is read. A file that is not there faults the task; a
        // null path or content throws at the call, as in .NET.
        static Task Later(CancellationToken cancel, Action work) => cancel.IsCancellationRequested ? Task.FromCanceled(cancel) : Task.Run(work);
        static Task<T> Later<T>(CancellationToken cancel, Func<T> work) => cancel.IsCancellationRequested ? Task.FromCanceled<T>(cancel) : Task.Run(work);

        public static Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => File.ReadAllBytes(path));
        }
        public static Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => File.ReadAllText(path));
        }
        public static Task<string> ReadAllTextAsync(string path, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => ReadAllText(path, encoding));
        }
        public static Task<string[]> ReadAllLinesAsync(string path, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => File.ReadAllLines(path));
        }
        public static Task<string[]> ReadAllLinesAsync(string path, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => ReadAllLines(path, encoding));
        }
        public static IAsyncEnumerable<string> ReadLinesAsync(string path, CancellationToken cancellationToken = default) => ReadLinesAsync(path, Encoding.UTF8, cancellationToken);
        public static IAsyncEnumerable<string> ReadLinesAsync(string path, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Walk(new StreamReader(path, encoding), cancellationToken, default);
        }
        static async IAsyncEnumerable<string> Walk(StreamReader reader, CancellationToken asked, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
        {
            using (reader)
            {
                string line;
                if (!cancel.CanBeCanceled) cancel = asked;
                while ((line = await reader.ReadLineAsync(cancel).ConfigureAwait(false)) != null) yield return line;
            }
        }

        public static Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default)
        {
            Require(path);
            ArgumentNullException.ThrowIfNull(bytes);
            return Later(cancellationToken, () => File.WriteAllBytes(path, bytes));
        }
        public static Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => WriteAllBytes(path, bytes.Span));
        }
        public static Task AppendAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default)
        {
            Require(path);
            ArgumentNullException.ThrowIfNull(bytes);
            return Later(cancellationToken, () => AppendAllBytes(path, bytes));
        }
        public static Task AppendAllBytesAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => AppendAllBytes(path, bytes.Span));
        }

        public static Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => File.WriteAllText(path, contents));
        }
        public static Task WriteAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => WriteAllText(path, contents, encoding));
        }
        public static Task WriteAllTextAsync(string path, ReadOnlyMemory<char> contents, CancellationToken cancellationToken = default) => WriteAllTextAsync(path, contents, Plain, cancellationToken);
        public static Task WriteAllTextAsync(string path, ReadOnlyMemory<char> contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => WriteAllText(path, contents.Span, encoding));
        }
        public static Task AppendAllTextAsync(string path, string contents, CancellationToken cancellationToken = default)
        {
            Require(path);
            return Later(cancellationToken, () => File.AppendAllText(path, contents));
        }
        public static Task AppendAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => AppendAllText(path, contents, encoding));
        }
        public static Task AppendAllTextAsync(string path, ReadOnlyMemory<char> contents, CancellationToken cancellationToken = default) => AppendAllTextAsync(path, contents, Plain, cancellationToken);
        public static Task AppendAllTextAsync(string path, ReadOnlyMemory<char> contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            return Later(cancellationToken, () => AppendAllText(path, contents.Span, encoding));
        }
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken cancellationToken = default) => WriteAllLinesAsync(path, contents, Plain, cancellationToken);
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            ArgumentNullException.ThrowIfNull(contents);
            return Later(cancellationToken, () => WriteAllLines(path, contents, encoding));
        }
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken cancellationToken = default) => AppendAllLinesAsync(path, contents, Plain, cancellationToken);
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding, CancellationToken cancellationToken = default)
        {
            Require(path, encoding);
            ArgumentNullException.ThrowIfNull(contents);
            return Later(cancellationToken, () => AppendAllLines(path, contents, encoding));
        }

        static void Require(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", nameof(path));
        }
        static void Require(string path, Encoding encoding)
        {
            Require(path);
            ArgumentNullException.ThrowIfNull(encoding);
        }
    }

    static class System_IO_FileInfo
    {
        public static FileStream Open(FileInfo file, FileStreamOptions options) => new FileStream(file.FullName, options);
        public static FileInfo Replace(FileInfo file, string destinationFileName, string destinationBackupFileName) => Replace(file, destinationFileName, destinationBackupFileName, false);
        public static FileInfo Replace(FileInfo file, string destinationFileName, string destinationBackupFileName, bool ignoreMetadataErrors)
        {
            ArgumentNullException.ThrowIfNull(destinationFileName);
            File.Replace(file.FullName, destinationFileName, destinationBackupFileName, ignoreMetadataErrors);
            return new FileInfo(destinationFileName);
        }
    }

    static class System_IO_FileStream
    {
        /// <summary>For RandomAccess: the same file, once what this stream holds back is written.</summary>
        public static SafeFileHandle get_SafeFileHandle(FileStream file)
        {
            if (file.CanWrite) file.Flush();
            return new SafeFileHandle(file, false);
        }
    }
}

namespace Microsoft.Win32.SafeHandles
{
    /// <summary>A file by handle. There are no numbers behind the files here: it holds the stream.</summary>
    public sealed class SafeFileHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        static int last = 0x100;
        internal readonly FileStream File;

        public SafeFileHandle() : base(true) { }
        public SafeFileHandle(IntPtr preexistingHandle, bool ownsHandle) : base(ownsHandle) => SetHandle(preexistingHandle);
        internal SafeFileHandle(FileStream file, bool owns = true) : base(owns)
        {
            File = file;
            SetHandle(new IntPtr(Interlocked.Increment(ref last)));
        }

        public bool IsAsync => File != null && File.IsAsync;
        protected override bool ReleaseHandle()
        {
            File?.Dispose();
            return true;
        }
    }
}

namespace System.IO
{
    /// <summary>Reads and writes at a place in a file, which moves nothing: several threads may at once.</summary>
    public static class RandomAccess
    {
        static FileStream Of(SafeFileHandle handle, long fileOffset = 0)
        {
            ArgumentNullException.ThrowIfNull(handle);
            if (handle.IsInvalid) throw new ArgumentException("Invalid handle.", nameof(handle));
            if (handle.IsClosed) throw new ObjectDisposedException(null, "Cannot access a closed file.");
            if (fileOffset < 0) throw new ArgumentOutOfRangeException(nameof(fileOffset), "Non-negative number required.");
            return handle.File ?? throw new NotSupportedException("The handle does not name a file opened here.");
        }

        public static long GetLength(SafeFileHandle handle)
        {
            FileStream file = Of(handle);
            lock (file) return file.Length;
        }

        public static void SetLength(SafeFileHandle handle, long length)
        {
            FileStream file = Of(handle);
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), "Non-negative number required.");
            lock (file)
            {
                long at = file.Position;
                file.SetLength(length);
                file.Position = at;
            }
        }

        public static void FlushToDisk(SafeFileHandle handle)
        {
            FileStream file = Of(handle);
            lock (file) if (file.CanWrite) file.Flush(true);
        }

        public static int Read(SafeFileHandle handle, Span<byte> buffer, long fileOffset)
        {
            FileStream file = Of(handle, fileOffset);
            if (!file.CanRead) throw new UnauthorizedAccessException("Access to the path '" + Path.GetFullPath(file.Name) + "' is denied.");
            lock (file)
            {
                long at = file.Position;
                file.Position = fileOffset;
                int read = file.Read(buffer);
                file.Position = at;
                return read;
            }
        }

        public static void Write(SafeFileHandle handle, ReadOnlySpan<byte> buffer, long fileOffset)
        {
            FileStream file = Of(handle, fileOffset);
            if (!file.CanWrite) throw new UnauthorizedAccessException("Access to the path '" + Path.GetFullPath(file.Name) + "' is denied.");
            lock (file)
            {
                long at = file.Position;
                file.Position = fileOffset;
                file.Write(buffer);
                file.Flush();
                file.Position = at;
            }
        }

        public static long Read(SafeFileHandle handle, IReadOnlyList<Memory<byte>> buffers, long fileOffset)
        {
            Of(handle, fileOffset);
            ArgumentNullException.ThrowIfNull(buffers);
            long all = 0;
            foreach (Memory<byte> buffer in buffers)
            {
                int read = Read(handle, buffer.Span, fileOffset + all);
                all += read;
                if (read < buffer.Length) break;
            }
            return all;
        }

        public static void Write(SafeFileHandle handle, IReadOnlyList<ReadOnlyMemory<byte>> buffers, long fileOffset)
        {
            Of(handle, fileOffset);
            ArgumentNullException.ThrowIfNull(buffers);
            foreach (ReadOnlyMemory<byte> buffer in buffers)
            {
                Write(handle, buffer.Span, fileOffset);
                fileOffset += buffer.Length;
            }
        }

        public static ValueTask<int> ReadAsync(SafeFileHandle handle, Memory<byte> buffer, long fileOffset, CancellationToken cancellationToken = default)
        {
            Of(handle, fileOffset);
            return cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<int>(cancellationToken) : new ValueTask<int>(Task.Run(() => Read(handle, buffer.Span, fileOffset)));
        }

        public static ValueTask<long> ReadAsync(SafeFileHandle handle, IReadOnlyList<Memory<byte>> buffers, long fileOffset, CancellationToken cancellationToken = default)
        {
            Of(handle, fileOffset);
            ArgumentNullException.ThrowIfNull(buffers);
            return cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<long>(cancellationToken) : new ValueTask<long>(Task.Run(() => Read(handle, buffers, fileOffset)));
        }

        public static ValueTask WriteAsync(SafeFileHandle handle, ReadOnlyMemory<byte> buffer, long fileOffset, CancellationToken cancellationToken = default)
        {
            Of(handle, fileOffset);
            return cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled(cancellationToken) : new ValueTask(Task.Run(() => Write(handle, buffer.Span, fileOffset)));
        }

        public static ValueTask WriteAsync(SafeFileHandle handle, IReadOnlyList<ReadOnlyMemory<byte>> buffers, long fileOffset, CancellationToken cancellationToken = default)
        {
            Of(handle, fileOffset);
            ArgumentNullException.ThrowIfNull(buffers);
            return cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled(cancellationToken) : new ValueTask(Task.Run(() => Write(handle, buffers, fileOffset)));
        }
    }
}
