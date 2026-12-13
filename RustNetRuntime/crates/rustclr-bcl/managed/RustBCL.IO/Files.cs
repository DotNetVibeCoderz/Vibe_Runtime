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
    }
}
