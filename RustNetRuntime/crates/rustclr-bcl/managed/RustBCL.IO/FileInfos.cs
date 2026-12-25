// FileInfo and DirectoryInfo.

using System.Collections.Generic;

namespace System.IO
{
    public sealed class InvalidDataException : SystemException
    {
        public InvalidDataException() : base("Found invalid data while decoding.") { }
        public InvalidDataException(string message) : base(message) { }
        public InvalidDataException(string message, Exception inner) : base(message, inner) { }
    }

    internal static class FilePal
    {
        /// <summary>How long a file is, -1 when it is not there.</summary>
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        internal static extern long Length(string path);

        // Parts of a file. The caller has checked the range of the array.
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        internal static extern int ReadAt(string path, long at, byte[] buffer, int offset, int count);
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        internal static extern bool WriteAt(string path, long at, byte[] buffer, int offset, int count);
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        internal static extern bool SetLength(string path, long length);
        /// <summary>Nobody reads or writes it in parts any more.</summary>
        [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        internal static extern void Close(string path);
    }

    public abstract class FileSystemInfo : MarshalByRefObject
    {
        protected string FullPath;
        protected string OriginalPath;

        protected FileSystemInfo() { }
        public virtual string FullName => FullPath;
        public virtual string Name => Path.GetFileName(FullPath.TrimEnd('/', '\\'));
        public string Extension => Path.GetExtension(FullPath);
        public abstract bool Exists { get; }
        public abstract void Delete();
        public DateTime CreationTime => LastWriteTime;
        public DateTime CreationTimeUtc => LastWriteTimeUtc;
        public DateTime LastWriteTime => File.GetLastWriteTime(FullPath);
        public DateTime LastWriteTimeUtc => File.GetLastWriteTimeUtc(FullPath);
        public DateTime LastAccessTime => LastWriteTime;
        public DateTime LastAccessTimeUtc => LastWriteTimeUtc;
        public FileAttributes Attributes => this is DirectoryInfo ? FileAttributes.Directory : FileAttributes.Normal;
        // No links here, and no modes.
        public string LinkTarget => null;
        public FileSystemInfo ResolveLinkTarget(bool returnFinalTarget) => null;
        public void CreateAsSymbolicLink(string pathToTarget) => throw new IOException("Symbolic links are not supported here.");
        public UnixFileMode UnixFileMode { get => (UnixFileMode)(this is DirectoryInfo ? 0x1ED : 0x1A4); set { } }
        public void Refresh() { }
        public override string ToString() => OriginalPath ?? FullPath;
    }

    public sealed class FileInfo : FileSystemInfo
    {
        public FileInfo(string fileName)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            OriginalPath = fileName;
            FullPath = Path.GetFullPath(fileName);
        }

        public override bool Exists => File.Exists(FullPath);
        public long Length => FilePal.Length(FullPath) is >= 0 and var n ? n : throw new FileNotFoundException("Could not find file '" + FullPath + "'.", FullPath);
        public string DirectoryName => Path.GetDirectoryName(FullPath);
        public DirectoryInfo Directory => new DirectoryInfo(DirectoryName);
        public bool IsReadOnly { get => false; set { } }
        public override void Delete() { if (Exists) File.Delete(FullPath); }
        public FileStream Create() => new FileStream(FullPath, FileMode.Create, FileAccess.ReadWrite);
        public FileStream Open(FileMode mode) => new FileStream(FullPath, mode);
        public FileStream Open(FileMode mode, FileAccess access) => new FileStream(FullPath, mode, access);
        public FileStream Open(FileMode mode, FileAccess access, FileShare share) => new FileStream(FullPath, mode, access, share);
        public FileStream OpenRead() => new FileStream(FullPath, FileMode.Open, FileAccess.Read);
        public FileStream OpenWrite() => new FileStream(FullPath, FileMode.OpenOrCreate, FileAccess.Write);
        public StreamReader OpenText() => new StreamReader(FullPath);
        public StreamWriter CreateText() => new StreamWriter(FullPath);
        public StreamWriter AppendText() => new StreamWriter(FullPath, true);
        public FileInfo CopyTo(string destFileName) { File.Copy(FullPath, destFileName); return new FileInfo(destFileName); }
        public FileInfo CopyTo(string destFileName, bool overwrite) { File.Copy(FullPath, destFileName, overwrite); return new FileInfo(destFileName); }

        public void MoveTo(string destFileName)
        {
            File.Move(FullPath, destFileName);
            OriginalPath = destFileName;
            FullPath = Path.GetFullPath(destFileName);
        }

        public void MoveTo(string destFileName, bool overwrite)
        {
            if (overwrite && File.Exists(destFileName)) File.Delete(destFileName);
            MoveTo(destFileName);
        }
    }

    public sealed class DirectoryInfo : FileSystemInfo
    {
        public DirectoryInfo(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            OriginalPath = path;
            FullPath = Path.GetFullPath(path);
        }

        public override bool Exists => Directory.Exists(FullPath);

        public DirectoryInfo Parent
        {
            get
            {
                string p = Path.GetDirectoryName(FullPath.TrimEnd('/', '\\'));
                return string.IsNullOrEmpty(p) ? null : new DirectoryInfo(p);
            }
        }

        public DirectoryInfo Root => new DirectoryInfo(Path.GetPathRoot(FullPath) ?? "/");
        public void Create() => Directory.CreateDirectory(FullPath);
        public DirectoryInfo CreateSubdirectory(string path)
        {
            string p = Path.Combine(FullPath, path);
            Directory.CreateDirectory(p);
            return new DirectoryInfo(p);
        }
        public override void Delete() => Directory.Delete(FullPath);
        public void Delete(bool recursive) => Directory.Delete(FullPath, recursive);

        public void MoveTo(string destDirName)
        {
            Directory.Move(FullPath, destDirName);
            OriginalPath = destDirName;
            FullPath = Path.GetFullPath(destDirName);
        }

        public FileInfo[] GetFiles() => GetFiles("*");
        public FileInfo[] GetFiles(string searchPattern)
        {
            var list = new List<FileInfo>();
            foreach (string f in Directory.GetFiles(FullPath, searchPattern)) list.Add(new FileInfo(f));
            return list.ToArray();
        }

        public DirectoryInfo[] GetDirectories() => GetDirectories("*");
        public DirectoryInfo[] GetDirectories(string searchPattern)
        {
            var list = new List<DirectoryInfo>();
            foreach (string d in Directory.GetDirectories(FullPath, searchPattern)) list.Add(new DirectoryInfo(d));
            return list.ToArray();
        }

        public IEnumerable<FileInfo> EnumerateFiles() => GetFiles();
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern) => GetFiles(searchPattern);
        public FileInfo[] GetFiles(string searchPattern, SearchOption searchOption) => Array.ConvertAll(Directory.GetFiles(FullPath, searchPattern, searchOption), f => new FileInfo(f));
        public FileInfo[] GetFiles(string searchPattern, EnumerationOptions enumerationOptions) => Array.ConvertAll(Directory.GetFiles(FullPath, searchPattern, enumerationOptions), f => new FileInfo(f));
        public DirectoryInfo[] GetDirectories(string searchPattern, SearchOption searchOption) => Array.ConvertAll(Directory.GetDirectories(FullPath, searchPattern, searchOption), d => new DirectoryInfo(d));
        public DirectoryInfo[] GetDirectories(string searchPattern, EnumerationOptions enumerationOptions) => Array.ConvertAll(Directory.GetDirectories(FullPath, searchPattern, enumerationOptions), d => new DirectoryInfo(d));
        static FileSystemInfo[] Either(string[] paths) => Array.ConvertAll(paths, p => Directory.Exists(p) ? (FileSystemInfo)new DirectoryInfo(p) : new FileInfo(p));
        public FileSystemInfo[] GetFileSystemInfos() => GetFileSystemInfos("*");
        public FileSystemInfo[] GetFileSystemInfos(string searchPattern) => Either(Directory.GetFileSystemEntries(FullPath, searchPattern));
        public FileSystemInfo[] GetFileSystemInfos(string searchPattern, SearchOption searchOption) => Either(Directory.GetFileSystemEntries(FullPath, searchPattern, searchOption));
        public FileSystemInfo[] GetFileSystemInfos(string searchPattern, EnumerationOptions enumerationOptions) => Either(Directory.GetFileSystemEntries(FullPath, searchPattern, enumerationOptions));
        public IEnumerable<FileSystemInfo> EnumerateFileSystemInfos() => GetFileSystemInfos();
        public IEnumerable<FileSystemInfo> EnumerateFileSystemInfos(string searchPattern) => GetFileSystemInfos(searchPattern);
        public IEnumerable<FileSystemInfo> EnumerateFileSystemInfos(string searchPattern, SearchOption searchOption) => GetFileSystemInfos(searchPattern, searchOption);
        public IEnumerable<FileSystemInfo> EnumerateFileSystemInfos(string searchPattern, EnumerationOptions enumerationOptions) => GetFileSystemInfos(searchPattern, enumerationOptions);
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern, EnumerationOptions enumerationOptions) => GetFiles(searchPattern, enumerationOptions);
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern, EnumerationOptions enumerationOptions) => GetDirectories(searchPattern, enumerationOptions);
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern, SearchOption searchOption) => GetFiles(searchPattern, searchOption);
        public IEnumerable<DirectoryInfo> EnumerateDirectories() => GetDirectories();
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern) => GetDirectories(searchPattern);
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern, SearchOption searchOption) => GetDirectories(searchPattern, searchOption);
    }
}
