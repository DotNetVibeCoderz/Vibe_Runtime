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
    /// A file as a stream, through one buffer that holds either bytes read ahead
    /// or bytes still to be written. The host knows files by their path and
    /// nothing that is open: every trip to the file names it, so two streams on
    /// one file see what the other has flushed. FileShare is not enforced.
    /// </summary>
    public class FileStream : Stream
    {
        readonly string _path;
        readonly FileAccess _access;
        readonly bool _async;
        readonly bool _deleteOnClose;
        const int MostAhead = 128 * 1024, MostBehind = 64 * 1024;
        byte[] _buffer;          // null = straight through; see Grow
        long _at;                // where the program is
        long _from;              // where in the file _buffer begins
        int _held;               // how much of _buffer counts
        bool _dirty;             // those bytes are to be written
        readonly long _appendFrom = -1;
        readonly bool _still;    // nobody writes: the length is asked for once
        long _length = -1;
        long _straight = -1;     // where the last write past the buffer ended
        bool _closed;

        public FileStream(string path, FileMode mode) : this(path, mode, mode == FileMode.Append ? FileAccess.Write : FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access) : this(path, mode, access, FileShare.Read, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share) : this(path, mode, access, share, 4096, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize) : this(path, mode, access, share, bufferSize, FileOptions.None) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, bool useAsync) : this(path, mode, access, share, bufferSize, useAsync ? FileOptions.Asynchronous : FileOptions.None) { }
        public FileStream(string path, FileStreamOptions options) : this(path, options.Mode, options.Access, options.Share, options.BufferSize, options.Options) { }
        public FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", nameof(path));
            if (mode < FileMode.CreateNew || mode > FileMode.Append) throw new ArgumentOutOfRangeException(nameof(mode), "Enum value was out of legal range.");
            if (access < FileAccess.Read || access > FileAccess.ReadWrite) throw new ArgumentOutOfRangeException(nameof(access), "Enum value was out of legal range.");
            if (bufferSize < 0) throw new ArgumentOutOfRangeException(nameof(bufferSize), "Non-negative number required.");
            bool writes = (access & FileAccess.Write) != 0;
            if (!writes && mode != FileMode.Open && mode != FileMode.OpenOrCreate) throw new ArgumentException("Combining FileMode: " + mode + " with FileAccess: " + access + " is invalid.", nameof(access));
            if (mode == FileMode.Append && access != FileAccess.Write) throw new ArgumentException("Append access can be requested only in write-only mode.", nameof(access));
            _path = Path.GetFullPath(path);
            _access = access;
            _async = (options & FileOptions.Asynchronous) != 0;
            _deleteOnClose = (options & FileOptions.DeleteOnClose) != 0;
            _still = !writes && (share & FileShare.Write) == 0;
            if (bufferSize > 1) _buffer = new byte[bufferSize];

            bool exists = File.Exists(_path);
            if (!exists)
            {
                if (Directory.Exists(_path)) throw new UnauthorizedAccessException("Access to the path '" + _path + "' is denied.");
                string folder = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) throw new DirectoryNotFoundException("Could not find a part of the path '" + _path + "'.");
                if (mode == FileMode.Open || mode == FileMode.Truncate) throw new FileNotFoundException("Could not find file '" + _path + "'.", _path);
            }
            else if (mode == FileMode.CreateNew) throw new IOException("The file '" + _path + "' already exists.");
            if (!exists || mode == FileMode.Create || mode == FileMode.Truncate) File.WriteAllBytes(_path, Array.Empty<byte>());
            FilePal.Close(_path); // one nobody disposed of may be another file by now
            if (mode == FileMode.Append) _at = _appendFrom = FilePal.Length(_path);
        }

        public virtual string Name => _path;
        public virtual bool IsAsync => _async;
        public override bool CanRead => !_closed && (_access & FileAccess.Read) != 0;
        public override bool CanWrite => !_closed && (_access & FileAccess.Write) != 0;
        public override bool CanSeek => !_closed;

        void Open()
        {
            if (_closed) throw new ObjectDisposedException(null, "Cannot access a closed file.");
        }

        void Reads()
        {
            Open();
            if ((_access & FileAccess.Read) == 0) throw IoErrors.NotReadable();
            if (_dirty) WriteOut();
        }

        void Writes()
        {
            Open();
            if ((_access & FileAccess.Write) == 0) throw IoErrors.NotWritable();
            if (_dirty) return;
            _held = 0; // what was read ahead
            _from = _at;
        }

        void ToFile(byte[] bytes, int offset, int count, long at)
        {
            // A file somebody deleted has nowhere to go, and nobody is told.
            if (count > 0 && !FilePal.WriteAt(_path, at, bytes, offset, count) && File.Exists(_path)) throw new IOException("Could not write the file '" + _path + "'.");
        }

        void WriteOut()
        {
            int count = _held;
            _held = 0;
            _dirty = false;
            ToFile(_buffer, 0, count, _from);
        }

        public override long Length
        {
            get
            {
                Open();
                if (_length >= 0) return _length;
                long length = Math.Max(Math.Max(FilePal.Length(_path), 0), _dirty ? _from + _held : 0);
                if (_still) _length = length;
                return length;
            }
        }

        public override long Position
        {
            get
            {
                Open();
                return _at;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
                Seek(value, SeekOrigin.Begin);
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (origin < SeekOrigin.Begin || origin > SeekOrigin.End) throw new ArgumentException("Invalid seek origin.", nameof(origin));
            Open();
            long to = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? _at + offset : Length + offset;
            if (to < 0) throw new IOException("An attempt was made to move the position before the beginning of the stream.");
            if (to < _appendFrom) throw new IOException("Unable seek backward to overwrite data that previously existed in a file opened in Append mode.");
            if (_dirty && to != _at) WriteOut();
            return _at = to;
        }

        public override void SetLength(long value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), "Non-negative number required.");
            Writes();
            if (value < _appendFrom) throw new IOException("Unable to truncate data that previously existed in a file opened in Append mode.");
            if (_dirty) WriteOut();
            if (!FilePal.SetLength(_path, value) && File.Exists(_path)) throw new IOException("Could not write the file '" + _path + "'.");
            if (_at > value) _at = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            Reads();
            int done = 0;
            while (done < count)
            {
                long skip = _at - _from;
                if (skip >= 0 && skip < _held)
                {
                    int n = Math.Min(_held - (int)skip, count - done);
                    Buffer.BlockCopy(_buffer, (int)skip, buffer, offset + done, n);
                    done += n;
                    _at += n;
                }
                else if (_buffer == null || count - done >= _buffer.Length)
                {
                    int n = FilePal.ReadAt(_path, _at, buffer, offset + done, count - done);
                    _at += n;
                    return done + n;
                }
                else if (!Fill()) break;
            }
            return done;
        }

        /// <summary>
        /// Every trip looks the file up again, and on a journaled disk a write is
        /// a transaction: whoever goes through the file from one end to the other
        /// gets more at a time.
        /// </summary>
        void Grow(int most)
        {
            if (_buffer.Length < most) _buffer = new byte[Math.Min(_buffer.Length * 2, most)];
        }

        /// <summary>Reads ahead from where the program is; false at the end.</summary>
        bool Fill()
        {
            if (_held == _buffer.Length && _at == _from + _held) Grow(MostAhead);
            _held = 0;
            _from = _at;
            _held = FilePal.ReadAt(_path, _at, _buffer, 0, _buffer.Length);
            return _held > 0;
        }

        public override int Read(Span<byte> buffer)
        {
            Reads();
            long skip = _at - _from;
            if (skip < 0 || skip + buffer.Length > _held) return base.Read(buffer);
            new ReadOnlySpan<byte>(_buffer, (int)skip, buffer.Length).CopyTo(buffer);
            _at += buffer.Length;
            return buffer.Length;
        }

        public override int ReadByte()
        {
            Reads();
            if (_buffer == null) return base.ReadByte();
            long skip = _at - _from;
            if (skip < 0 || skip >= _held)
            {
                if (!Fill()) return -1;
                skip = 0;
            }
            _at++;
            return _buffer[(int)skip];
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            IoErrors.CheckRange(buffer, offset, count);
            Writes();
            if (_buffer == null || count >= _buffer.Length)
            {
                if (_dirty) WriteOut();
                // One such piece goes past the buffer; a row of them is worth one.
                while (_at == _straight && count < MostBehind && _buffer != null && count >= _buffer.Length) Grow(MostBehind);
                _from = _at;
                if (_buffer == null || count >= _buffer.Length)
                {
                    ToFile(buffer, offset, count, _at);
                    _straight = _at += count;
                    return;
                }
            }
            while (count > 0)
            {
                int n = Math.Min(_buffer.Length - _held, count);
                Buffer.BlockCopy(buffer, offset, _buffer, _held, n);
                Took(n);
                offset += n;
                count -= n;
            }
        }

        /// <summary>The buffer has <paramref name="n"/> more bytes to write.</summary>
        void Took(int n)
        {
            _dirty = true;
            _held += n;
            _at += n;
            if (_held < _buffer.Length) return;
            WriteOut();
            Grow(MostBehind);
            _from = _at;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writes();
            if (_buffer == null || buffer.Length > _buffer.Length - _held)
            {
                base.Write(buffer);
                return;
            }
            buffer.CopyTo(new Span<byte>(_buffer, _held, buffer.Length));
            Took(buffer.Length);
        }

        public override void WriteByte(byte value)
        {
            Writes();
            if (_buffer == null)
            {
                base.WriteByte(value);
                return;
            }
            _buffer[_held] = value;
            Took(1);
        }

        public override void Flush() => Flush(false);
        public virtual void Flush(bool flushToDisk)
        {
            Open();
            if (_dirty) WriteOut();
            _held = 0; // what comes next is read from the file again
        }

        /// <summary>Nobody is kept out, so a lock is only checked.</summary>
        public virtual void Lock(long position, long length)
        {
            if (position < 0) throw new ArgumentOutOfRangeException(nameof(position), "Non-negative number required.");
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), "Non-negative number required.");
            Open();
        }
        public virtual void Unlock(long position, long length) => Lock(position, length);

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                try
                {
                    if (_dirty) WriteOut();
                }
                finally
                {
                    _closed = true;
                    FilePal.Close(_path);
                    if (_deleteOnClose && File.Exists(_path)) File.Delete(_path);
                }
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

        public static string[] GetFiles(string path, string searchPattern, EnumerationOptions enumerationOptions) => Find(path, searchPattern, enumerationOptions, true, false);
        public static string[] GetDirectories(string path, string searchPattern, EnumerationOptions enumerationOptions) => Find(path, searchPattern, enumerationOptions, false, true);
        public static string[] GetFileSystemEntries(string path, string searchPattern, EnumerationOptions enumerationOptions) => Find(path, searchPattern, enumerationOptions, true, true);
        public static IEnumerable<string> EnumerateFiles(string path, string searchPattern, EnumerationOptions enumerationOptions) => GetFiles(path, searchPattern, enumerationOptions);
        public static IEnumerable<string> EnumerateDirectories(string path, string searchPattern, EnumerationOptions enumerationOptions) => GetDirectories(path, searchPattern, enumerationOptions);
        public static IEnumerable<string> EnumerateFileSystemEntries(string path, string searchPattern, EnumerationOptions enumerationOptions) => GetFileSystemEntries(path, searchPattern, enumerationOptions);

        /// <summary>What the options ask for: how deep, how the case counts, what is left out.</summary>
        static string[] Find(string path, string pattern, EnumerationOptions options, bool files, bool folders)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (options == null) throw new ArgumentNullException("enumerationOptions");
            if (options.MatchType == MatchType.Win32 && pattern == "*.*") pattern = "*";
            bool exact = options.MatchCasing == MatchCasing.CaseSensitive;
            bool Wanted(string p) => (options.AttributesToSkip & Attributes(p)) == 0;
            var found = new List<string>();
            var open = new List<(string Path, int Depth)> { (path, 0) };
            for (int i = 0; i < open.Count; i++)
            {
                string[] inside, below;
                try
                {
                    inside = files ? Directory.GetFiles(open[i].Path) : Array.Empty<string>();
                    below = folders || options.RecurseSubdirectories ? Directory.GetDirectories(open[i].Path) : Array.Empty<string>();
                }
                catch (UnauthorizedAccessException) when (options.IgnoreInaccessible) { continue; }
                foreach (string f in inside) if (Matches(Path.GetFileName(f), 0, pattern, 0, exact) && Wanted(f)) found.Add(f);
                foreach (string d in below)
                {
                    bool deeper = options.RecurseSubdirectories && open[i].Depth < options.MaxRecursionDepth, named = folders && Matches(Path.GetFileName(d), 0, pattern, 0, exact);
                    if (!deeper && !named || !Wanted(d)) continue;
                    if (named) found.Add(d);
                    if (deeper) open.Add((d, open[i].Depth + 1));
                }
            }
            return found.ToArray();
        }

        /// <summary>A name with a dot in front is hidden where the paths have slashes.</summary>
        static FileAttributes Attributes(string path)
        {
            FileAttributes a = 0;
            try { a = File.GetAttributes(path); }
            catch (IOException) { } // gone meanwhile, or a link to nothing
            return Path.DirectorySeparatorChar == '/' && Path.GetFileName(path).StartsWith('.') ? a | FileAttributes.Hidden : a;
        }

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
        static bool Matches(string name, int n, string pattern, int p, bool exact = false)
        {
            for (; p < pattern.Length; p++, n++)
            {
                if (pattern[p] == '*')
                {
                    while (p + 1 < pattern.Length && pattern[p + 1] == '*') p++;
                    if (p + 1 == pattern.Length) return true;
                    for (int k = n; k <= name.Length; k++) if (Matches(name, k, pattern, p + 1, exact)) return true;
                    return false;
                }
                if (n >= name.Length) return false;
                if (pattern[p] != '?' && pattern[p] != name[n] && (exact || char.ToUpperInvariant(pattern[p]) != char.ToUpperInvariant(name[n]))) return false;
            }
            return n == name.Length;
        }
    }
}
