using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO
{
    public enum FileMode { CreateNew = 1, Create = 2, Open = 3, OpenOrCreate = 4, Truncate = 5, Append = 6 }
    [Flags] public enum FileAccess { Read = 1, Write = 2, ReadWrite = 3 }
    [Flags] public enum FileShare { None = 0, Read = 1, Write = 2, ReadWrite = 3, Delete = 4, Inheritable = 16 }
    [Flags] public enum FileOptions { None = 0, Encrypted = 0x4000, DeleteOnClose = 0x4000000, SequentialScan = 0x8000000, RandomAccess = 0x10000000, Asynchronous = 0x40000000, WriteThrough = unchecked((int)0x80000000) }

    public sealed class FileStreamOptions
    {
        public FileMode Mode { get; set; } = FileMode.Open;
        public FileAccess Access { get; set; } = FileAccess.Read;
        public FileShare Share { get; set; } = FileShare.Read;
        public FileOptions Options { get; set; }
        public long PreallocationSize { get; set; }
        public int BufferSize { get; set; } = 4096;
    }

    /// <summary>
    /// A file as a stream. Files here are read and written whole (the
    /// device's file system has no seek-and-patch), so the stream holds the
    /// file's bytes in memory: opening reads them, and Flush / Dispose write
    /// them back with File.WriteAllBytes when anything was written.
    /// </summary>
    public class FileStream : MemoryStream
    {
        readonly string _path;
        readonly FileAccess _access;
        readonly bool _deleteOnClose;
        bool _dirty;
        bool _closed;

        public FileStream(string path, FileMode mode) : this(path, mode, mode == FileMode.Append ? FileAccess.Write : FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access) : this(path, mode, access, FileShare.Read, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share) : this(path, mode, access, share, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize) : this(path, mode, access, share, bufferSize, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, bool useAsync) : this(path, mode, access, share, bufferSize, FileOptions.None) { }
        public FileStream(string path, FileStreamOptions options) : this(path, options.Mode, options.Access, options.Share, options.BufferSize, options.Options) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options) : base()
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length == 0) throw new ArgumentException("Empty path name is not legal.", nameof(path));
            _path = path;
            _access = access;
            _deleteOnClose = (options & FileOptions.DeleteOnClose) != 0;
            bool exists = File.Exists(path);
            switch (mode)
            {
                case FileMode.CreateNew:
                    if (exists) throw new IOException("The file '" + path + "' already exists.");
                    _dirty = true;
                    break;
                case FileMode.Create:
                case FileMode.Truncate:
                    if (mode == FileMode.Truncate && !exists) throw new FileNotFoundException("Could not find file '" + path + "'.", path);
                    _dirty = true;
                    break;
                case FileMode.Open:
                    if (!exists) throw new FileNotFoundException("Could not find file '" + path + "'.", path);
                    Load();
                    break;
                case FileMode.OpenOrCreate:
                    if (exists) Load(); else _dirty = true;
                    break;
                case FileMode.Append:
                    if (exists) Load();
                    Seek(0, SeekOrigin.End);
                    _dirty = !exists;
                    break;
            }
            if (_dirty && (access & FileAccess.Write) != 0) WriteBack();
        }

        void Load()
        {
            byte[] data = File.ReadAllBytes(_path);
            base.Write(data, 0, data.Length);
            base.Position = 0;
        }

        void WriteBack()
        {
            File.WriteAllBytes(_path, base.ToArray());
            _dirty = false;
        }

        public string Name => _path;
        public virtual bool IsAsync => false;
        public override bool CanRead => !_closed && (_access & FileAccess.Read) != 0;
        public override bool CanWrite => !_closed && (_access & FileAccess.Write) != 0;
        public override bool CanSeek => !_closed;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if ((_access & FileAccess.Read) == 0) throw new NotSupportedException("Stream does not support reading.");
            return base.Read(buffer, offset, count);
        }
        public override int ReadByte()
        {
            if ((_access & FileAccess.Read) == 0) throw new NotSupportedException("Stream does not support reading.");
            return base.ReadByte();
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            if ((_access & FileAccess.Write) == 0) throw new NotSupportedException("Stream does not support writing.");
            base.Write(buffer, offset, count);
            _dirty = true;
        }
        public override void WriteByte(byte value)
        {
            if ((_access & FileAccess.Write) == 0) throw new NotSupportedException("Stream does not support writing.");
            base.WriteByte(value);
            _dirty = true;
        }
        public override void SetLength(long value)
        {
            base.SetLength(value);
            _dirty = true;
        }
        public override void Flush() { if (_dirty) WriteBack(); }
        public virtual void Flush(bool flushToDisk) => Flush();

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                if (_dirty && (_access & FileAccess.Write) != 0) WriteBack();
                if (_deleteOnClose && File.Exists(_path)) File.Delete(_path);
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>System.IO.Directory's members with a pattern and an option, over the
    /// two native ones (GetFiles and GetDirectories of one folder).</summary>
    public static class Folders
    {
        public static string[] GetFiles(string path, string searchPattern) => Find(path, searchPattern, false, true, false);
        public static string[] GetFiles(string path, string searchPattern, SearchOption searchOption) => Find(path, searchPattern, searchOption == SearchOption.AllDirectories, true, false);
        public static string[] GetDirectories(string path, string searchPattern) => Find(path, searchPattern, false, false, true);
        public static string[] GetDirectories(string path, string searchPattern, SearchOption searchOption) => Find(path, searchPattern, searchOption == SearchOption.AllDirectories, false, true);
        public static string[] GetFileSystemEntries(string path) => Find(path, "*", false, true, true);
        public static string[] GetFileSystemEntries(string path, string searchPattern) => Find(path, searchPattern, false, true, true);
        public static string[] GetFileSystemEntries(string path, string searchPattern, SearchOption searchOption) => Find(path, searchPattern, searchOption == SearchOption.AllDirectories, true, true);
        public static IEnumerable<string> EnumerateFiles(string path) => Directory.GetFiles(path);
        public static IEnumerable<string> EnumerateFiles(string path, string searchPattern) => GetFiles(path, searchPattern);
        public static IEnumerable<string> EnumerateFiles(string path, string searchPattern, SearchOption searchOption) => GetFiles(path, searchPattern, searchOption);
        public static IEnumerable<string> EnumerateDirectories(string path) => Directory.GetDirectories(path);
        public static IEnumerable<string> EnumerateDirectories(string path, string searchPattern) => GetDirectories(path, searchPattern);
        public static IEnumerable<string> EnumerateDirectories(string path, string searchPattern, SearchOption searchOption) => GetDirectories(path, searchPattern, searchOption);
        public static IEnumerable<string> EnumerateFileSystemEntries(string path) => GetFileSystemEntries(path);
        public static IEnumerable<string> EnumerateFileSystemEntries(string path, string searchPattern) => GetFileSystemEntries(path, searchPattern);
        public static IEnumerable<string> EnumerateFileSystemEntries(string path, string searchPattern, SearchOption searchOption) => GetFileSystemEntries(path, searchPattern, searchOption);

        static string[] Find(string path, string pattern, bool deep, bool files, bool folders)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (pattern == "*.*") pattern = "*"; // as .NET, on every system
            var found = new List<string>();
            var open = new List<string> { path };
            for (int i = 0; i < open.Count; i++)
            {
                if (files) foreach (string f in Directory.GetFiles(open[i])) if (Matches(Path.GetFileName(f), 0, pattern, 0)) found.Add(f);
                if (!folders && !deep) continue;
                foreach (string d in Directory.GetDirectories(open[i]))
                {
                    if (folders && Matches(Path.GetFileName(d), 0, pattern, 0)) found.Add(d);
                    if (deep) open.Add(d);
                }
            }
            return found.ToArray();
        }

        /// <summary>* is any characters, ? is one; case does not matter (the files a
        /// program finds must not depend on how a disk spells its names).</summary>
        static bool Matches(string name, int n, string pattern, int p)
        {
            for (; p < pattern.Length; p++, n++)
            {
                if (pattern[p] == '*')
                {
                    while (p + 1 < pattern.Length && pattern[p + 1] == '*') p++;
                    if (p + 1 == pattern.Length) return true;
                    for (int k = n; k <= name.Length; k++) if (Matches(name, k, pattern, p + 1)) return true;
                    return false;
                }
                if (n >= name.Length) return false;
                if (pattern[p] != '?' && char.ToUpperInvariant(pattern[p]) != char.ToUpperInvariant(name[n])) return false;
            }
            return n == name.Length;
        }
    }

    /// <summary>The stream-returning half of System.IO.File (the rest is native).</summary>
    public static class FileStreams
    {
        public static FileStream Create(string path) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        public static FileStream Create(string path, int bufferSize) => Create(path);
        public static FileStream Create(string path, int bufferSize, FileOptions options) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize, options);
        public static FileStream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read);
        public static FileStream OpenWrite(string path) => new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write);
        public static FileStream Open(string path, FileMode mode) => new FileStream(path, mode);
        public static FileStream Open(string path, FileMode mode, FileAccess access) => new FileStream(path, mode, access);
        public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share) => new FileStream(path, mode, access, share);
        public static FileStream Open(string path, FileStreamOptions options) => new FileStream(path, options);
        public static StreamReader OpenText(string path) => new StreamReader(OpenRead(path));
        public static StreamWriter CreateText(string path) => new StreamWriter(Create(path));
        public static StreamWriter AppendText(string path) => new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write));

        // Lines and bytes added, lines read one at a time.
        public static IEnumerable<string> ReadLines(string path)
        {
            Require(path);
            return File.ReadAllLines(path);
        }
        public static IEnumerable<string> ReadLines(string path, Encoding encoding) => ReadLines(path);
        public static void AppendAllLines(string path, IEnumerable<string> contents)
        {
            Require(path);
            if (contents == null) throw new ArgumentNullException(nameof(contents));
            File.AppendAllText(path, Joined(contents));
        }
        public static void AppendAllLines(string path, IEnumerable<string> contents, Encoding encoding) => AppendAllLines(path, contents);
        public static void WriteAllLines(string path, IEnumerable<string> contents)
        {
            Require(path);
            File.WriteAllText(path, Joined(contents));
        }
        public static void WriteAllLines(string path, IEnumerable<string> contents, Encoding encoding) => WriteAllLines(path, contents);
        public static void AppendAllBytes(string path, byte[] bytes)
        {
            Require(path);
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (!File.Exists(path)) { File.WriteAllBytes(path, bytes); return; }
            byte[] old = File.ReadAllBytes(path);
            byte[] all = new byte[old.Length + bytes.Length];
            Array.Copy(old, 0, all, 0, old.Length);
            Array.Copy(bytes, 0, all, old.Length, bytes.Length);
            File.WriteAllBytes(path, all);
        }

        // The Async members: the same work on a pool thread, so the caller
        // goes on while the disk is read. A file that is not there faults the
        // task; a null path or content throws at the call, as in .NET.
        public static Task<byte[]> ReadAllBytesAsync(string path) => ReadAllBytesAsync(path, CancellationToken.None);
        public static Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
        {
            Require(path);
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled<byte[]>(cancellationToken) : Task.Run(() => File.ReadAllBytes(path));
        }
        public static Task<string> ReadAllTextAsync(string path) => ReadAllTextAsync(path, CancellationToken.None);
        public static Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken)
        {
            Require(path);
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled<string>(cancellationToken) : Task.Run(() => File.ReadAllText(path));
        }
        public static Task<string> ReadAllTextAsync(string path, Encoding encoding) => ReadAllTextAsync(path, CancellationToken.None);
        public static Task<string> ReadAllTextAsync(string path, Encoding encoding, CancellationToken cancellationToken) => ReadAllTextAsync(path, cancellationToken);
        public static Task<string[]> ReadAllLinesAsync(string path) => ReadAllLinesAsync(path, CancellationToken.None);
        public static Task<string[]> ReadAllLinesAsync(string path, CancellationToken cancellationToken)
        {
            Require(path);
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled<string[]>(cancellationToken) : Task.Run(() => File.ReadAllLines(path));
        }
        public static Task<string[]> ReadAllLinesAsync(string path, Encoding encoding) => ReadAllLinesAsync(path, CancellationToken.None);
        public static Task<string[]> ReadAllLinesAsync(string path, Encoding encoding, CancellationToken cancellationToken) => ReadAllLinesAsync(path, cancellationToken);
        public static IAsyncEnumerable<string> ReadLinesAsync(string path) => ReadLinesAsync(path, CancellationToken.None);
        public static IAsyncEnumerable<string> ReadLinesAsync(string path, CancellationToken cancellationToken)
        {
            Require(path);
            return LinesOf(path, cancellationToken);
        }
        public static IAsyncEnumerable<string> ReadLinesAsync(string path, Encoding encoding) => ReadLinesAsync(path, CancellationToken.None);
        public static IAsyncEnumerable<string> ReadLinesAsync(string path, Encoding encoding, CancellationToken cancellationToken) => ReadLinesAsync(path, cancellationToken);
        static async IAsyncEnumerable<string> LinesOf(string path, CancellationToken cancellationToken)
        {
            foreach (string line in await ReadAllLinesAsync(path, cancellationToken)) yield return line;
        }

        public static Task WriteAllBytesAsync(string path, byte[] bytes) => WriteAllBytesAsync(path, bytes, CancellationToken.None);
        public static Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
        {
            Require(path);
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.Run(() => File.WriteAllBytes(path, bytes));
        }
        public static Task WriteAllTextAsync(string path, string contents) => Write(path, contents, false, CancellationToken.None);
        public static Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken) => Write(path, contents, false, cancellationToken);
        public static Task WriteAllTextAsync(string path, string contents, Encoding encoding) => Write(path, contents, false, CancellationToken.None);
        public static Task WriteAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken) => Write(path, contents, false, cancellationToken);
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents) => Write(path, Joined(contents), false, CancellationToken.None);
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken cancellationToken) => Write(path, Joined(contents), false, cancellationToken);
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding) => Write(path, Joined(contents), false, CancellationToken.None);
        public static Task WriteAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding, CancellationToken cancellationToken) => Write(path, Joined(contents), false, cancellationToken);
        public static Task AppendAllTextAsync(string path, string contents) => Write(path, contents, true, CancellationToken.None);
        public static Task AppendAllTextAsync(string path, string contents, CancellationToken cancellationToken) => Write(path, contents, true, cancellationToken);
        public static Task AppendAllTextAsync(string path, string contents, Encoding encoding) => Write(path, contents, true, CancellationToken.None);
        public static Task AppendAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken) => Write(path, contents, true, cancellationToken);
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents) => Write(path, Joined(contents), true, CancellationToken.None);
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken cancellationToken) => Write(path, Joined(contents), true, cancellationToken);
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding) => Write(path, Joined(contents), true, CancellationToken.None);
        public static Task AppendAllLinesAsync(string path, IEnumerable<string> contents, Encoding encoding, CancellationToken cancellationToken) => Write(path, Joined(contents), true, cancellationToken);
        public static Task AppendAllBytesAsync(string path, byte[] bytes) => AppendAllBytesAsync(path, bytes, CancellationToken.None);
        public static Task AppendAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
        {
            Require(path);
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.Run(() => AppendAllBytes(path, bytes));
        }

        static Task Write(string path, string contents, bool append, CancellationToken cancellationToken)
        {
            Require(path);
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
            string text = contents ?? "";
            if (append) return Task.Run(() => File.AppendAllText(path, text));
            return Task.Run(() => File.WriteAllText(path, text));
        }

        static string Joined(IEnumerable<string> lines)
        {
            if (lines == null) throw new ArgumentNullException("contents");
            var text = new StringBuilder();
            foreach (string line in lines) text.Append(line).Append(Environment.NewLine);
            return text.ToString();
        }

        static void Require(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", nameof(path));
        }
    }
}
