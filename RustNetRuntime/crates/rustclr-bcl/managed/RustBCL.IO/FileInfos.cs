// FileInfo and DirectoryInfo.

using System.Collections.Generic;

namespace System.IO
{
    public class InvalidDataException : SystemException
    {
        public InvalidDataException() : base("Found invalid data while decoding.") { }
        public InvalidDataException(string message) : base(message) { }
        public InvalidDataException(string message, Exception inner) : base(message, inner) { }
    }

    public abstract class FileSystemInfo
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
        public long Length => Exists ? File.ReadAllBytes(FullPath).LongLength : throw new FileNotFoundException("Could not find file '" + FullPath + "'.");
        public string DirectoryName => Path.GetDirectoryName(FullPath);
        public DirectoryInfo Directory => new DirectoryInfo(DirectoryName);
        public bool IsReadOnly { get => false; set { } }
        public override void Delete() { if (Exists) File.Delete(FullPath); }
        public FileStream Create() => new FileStream(FullPath, FileMode.Create, FileAccess.ReadWrite);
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
        public IEnumerable<FileInfo> EnumerateFiles(string searchPattern, SearchOption searchOption) => GetFiles(searchPattern);
        public IEnumerable<DirectoryInfo> EnumerateDirectories() => GetDirectories();
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern) => GetDirectories(searchPattern);
        public IEnumerable<DirectoryInfo> EnumerateDirectories(string searchPattern, SearchOption searchOption) => GetDirectories(searchPattern);
    }
}
