using System.Collections.Generic;
using System.IO;
using System.Text;

namespace System.IO
{
    /// <summary>Unix permission bits (System.Runtime), which tar entries carry.</summary>
    [Flags]
    public enum UnixFileMode
    {
        None = 0,
        OtherExecute = 1, OtherWrite = 2, OtherRead = 4,
        GroupExecute = 8, GroupWrite = 16, GroupRead = 32,
        UserExecute = 64, UserWrite = 128, UserRead = 256,
        StickyBit = 512, SetGroup = 1024, SetUser = 2048,
    }
}

// System.Formats.Tar: TarReader / TarWriter / TarFile and the entry types.
// Reads V7, ustar (with the name prefix), pax (path / linkpath / size / mtime
// records) and GNU long names; writes ustar, pax (a long name goes into an
// extended header) and GNU (a long name goes into an 'L' entry). An entry's
// data is read into memory.
namespace System.Formats.Tar
{
    public enum TarEntryType : byte
    {
        V7RegularFile = 0, RegularFile = 48, HardLink = 49, SymbolicLink = 50, CharacterDevice = 51,
        BlockDevice = 52, Directory = 53, Fifo = 54, ContiguousFile = 55, DirectoryList = 68, LongLink = 75,
        LongPath = 76, MultiVolume = 77, RenamedOrSymlinked = 78, SparseFile = 83, TapeVolume = 86,
        GlobalExtendedAttributes = 103, ExtendedAttributes = 120,
    }

    public enum TarEntryFormat { Unknown = 0, V7 = 1, Ustar = 2, Pax = 3, Gnu = 4 }

    public abstract class TarEntry
    {
        private Stream _data;

        internal TarEntry(TarEntryType type, string name, TarEntryFormat format)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("The entry name cannot be empty.", nameof(name));
            EntryType = type; Name = name; Format = format;
            ModificationTime = DateTimeOffset.UtcNow;
            Mode = type == TarEntryType.Directory
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute
                : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        }

        public TarEntryType EntryType { get; }
        public TarEntryFormat Format { get; }
        public string Name { get; set; }
        public string LinkName { get; set; } = "";
        public DateTimeOffset ModificationTime { get; set; }
        public UnixFileMode Mode { get; set; }
        public int Uid { get; set; }
        public int Gid { get; set; }
        public int Checksum { get; internal set; }
        public long DataOffset { get; internal set; } = -1;
        public long Length => _data != null ? _data.Length : 0;

        public Stream DataStream
        {
            get => _data;
            set
            {
                if (value != null && EntryType != TarEntryType.RegularFile && EntryType != TarEntryType.V7RegularFile && EntryType != TarEntryType.ContiguousFile)
                    throw new InvalidOperationException("Only regular files have data.");
                _data = value;
            }
        }

        public void ExtractToFile(string destinationFileName, bool overwrite)
        {
            if (EntryType == TarEntryType.Directory) { Directory.CreateDirectory(destinationFileName); return; }
            if (!overwrite && File.Exists(destinationFileName)) throw new IOException("The file '" + destinationFileName + "' already exists.");
            byte[] bytes = Array.Empty<byte>();
            if (_data != null) { var ms = new MemoryStream(); _data.Position = 0; _data.CopyTo(ms); bytes = ms.ToArray(); }
            File.WriteAllBytes(destinationFileName, bytes);
        }

        public override string ToString() => Name;
    }

    public abstract class PosixTarEntry : TarEntry
    {
        internal PosixTarEntry(TarEntryType type, string name, TarEntryFormat format) : base(type, name, format) { }
        public string UserName { get; set; } = "";
        public string GroupName { get; set; } = "";
        public int DeviceMajor { get; set; }
        public int DeviceMinor { get; set; }
    }

    public sealed class V7TarEntry : TarEntry
    {
        public V7TarEntry(TarEntryType entryType, string entryName) : base(entryType, entryName, TarEntryFormat.V7) { }
    }

    public sealed class UstarTarEntry : PosixTarEntry
    {
        public UstarTarEntry(TarEntryType entryType, string entryName) : base(entryType, entryName, TarEntryFormat.Ustar) { }
    }

    public sealed class GnuTarEntry : PosixTarEntry
    {
        public GnuTarEntry(TarEntryType entryType, string entryName) : base(entryType, entryName, TarEntryFormat.Gnu) { }
    }

    public sealed class PaxTarEntry : PosixTarEntry
    {
        private readonly Dictionary<string, string> _ext = new Dictionary<string, string>();
        public PaxTarEntry(TarEntryType entryType, string entryName) : base(entryType, entryName, TarEntryFormat.Pax) { }
        public PaxTarEntry(TarEntryType entryType, string entryName, IEnumerable<KeyValuePair<string, string>> extendedAttributes)
            : base(entryType, entryName, TarEntryFormat.Pax)
        {
            if (extendedAttributes != null) foreach (var kv in extendedAttributes) _ext[kv.Key] = kv.Value;
        }
        public IReadOnlyDictionary<string, string> ExtendedAttributes => _ext;
        internal Dictionary<string, string> Attributes => _ext;
    }

    public sealed class TarWriter : IDisposable
    {
        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private bool _disposed;

        public TarWriter(Stream archiveStream) : this(archiveStream, TarEntryFormat.Pax, false) { }
        public TarWriter(Stream archiveStream, bool leaveOpen = false) : this(archiveStream, TarEntryFormat.Pax, leaveOpen) { }
        public TarWriter(Stream archiveStream, TarEntryFormat format = TarEntryFormat.Pax, bool leaveOpen = false)
        {
            _stream = archiveStream ?? throw new ArgumentNullException(nameof(archiveStream));
            if (format == TarEntryFormat.Unknown) throw new ArgumentOutOfRangeException(nameof(format));
            Format = format; _leaveOpen = leaveOpen;
        }

        public TarEntryFormat Format { get; }

        public void WriteEntry(string fileName, string entryName)
        {
            string name = entryName ?? Path.GetFileName(fileName);
            bool dir = Directory.Exists(fileName);
            TarEntry e = Make(dir ? TarEntryType.Directory : TarEntryType.RegularFile, name);
            if (!dir) e.DataStream = new MemoryStream(File.ReadAllBytes(fileName));
            WriteEntry(e);
        }

        private TarEntry Make(TarEntryType type, string name) => Format switch
        {
            TarEntryFormat.V7 => new V7TarEntry(type == TarEntryType.RegularFile ? TarEntryType.V7RegularFile : type, name),
            TarEntryFormat.Ustar => new UstarTarEntry(type, name),
            TarEntryFormat.Gnu => new GnuTarEntry(type, name),
            _ => new PaxTarEntry(type, name),
        };

        public void WriteEntry(TarEntry entry)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TarWriter));
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            byte[] data = Array.Empty<byte>();
            if (entry.DataStream != null)
            {
                var ms = new MemoryStream();
                if (entry.DataStream.CanSeek) entry.DataStream.Position = 0;
                entry.DataStream.CopyTo(ms);
                data = ms.ToArray();
            }
            string name = entry.Name;
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            string prefix = "";
            var format = entry.Format == TarEntryFormat.Unknown ? Format : entry.Format;
            if (nameBytes.Length > 100)
            {
                if (format == TarEntryFormat.Pax)
                {
                    var attrs = new Dictionary<string, string> { ["path"] = name };
                    if (entry is PaxTarEntry pe) foreach (var kv in pe.Attributes) attrs[kv.Key] = kv.Value;
                    WritePax(attrs, name);
                }
                else if (format == TarEntryFormat.Gnu)
                {
                    byte[] ln = Encoding.UTF8.GetBytes(name + "\0");
                    Block(Header("././@LongLink", "", 'L', ln.Length, entry), ln);
                }
                else if (format == TarEntryFormat.Ustar && TrySplit(name, out var pre, out var rest)) { prefix = pre; name = rest; }
                else throw new ArgumentException("The entry name is too long for the " + format + " format.");
            }
            else if (format == TarEntryFormat.Pax)
            {
                // as .NET: every pax entry carries an extended header (mtime at least)
                var attrs = new Dictionary<string, string> { ["mtime"] = entry.ModificationTime.ToUnixTimeSeconds().ToString() };
                if (entry is PaxTarEntry px) foreach (var kv in px.Attributes) attrs[kv.Key] = kv.Value;
                WritePax(attrs, name);
            }
            char type = (char)(byte)entry.EntryType;
            if (entry.EntryType == TarEntryType.V7RegularFile) type = '0';
            byte[] head = Header(Truncate(name, 100), prefix, type, data.Length, entry);
            if (format != TarEntryFormat.V7) { Ascii(head, 257, format == TarEntryFormat.Gnu ? "ustar  \0" : "ustar\u000000"); }
            else Array.Clear(head, 257, 8);
            if (entry is PosixTarEntry posix) { Ascii(head, 265, Truncate(posix.UserName, 31)); Ascii(head, 297, Truncate(posix.GroupName, 31)); }
            Sum(head);
            Block(head, data);
        }

        private static string Truncate(string s, int max)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            return b.Length <= max ? s ?? "" : Encoding.UTF8.GetString(b, 0, max);
        }

        private static bool TrySplit(string name, out string prefix, out string rest)
        {
            for (int i = name.Length - 1; i > 0; i--)
                if (name[i] == '/' && Encoding.UTF8.GetByteCount(name.Substring(0, i)) <= 155 && Encoding.UTF8.GetByteCount(name.Substring(i + 1)) <= 100)
                { prefix = name.Substring(0, i); rest = name.Substring(i + 1); return true; }
            prefix = rest = null;
            return false;
        }

        private void WritePax(IDictionary<string, string> attrs, string name)
        {
            var sb = new StringBuilder();
            foreach (var kv in attrs)
            {
                string body = " " + kv.Key + "=" + kv.Value + "\n";
                int len = Encoding.UTF8.GetByteCount(body);
                int total = len + len.ToString().Length;
                if (total.ToString().Length != len.ToString().Length) total = len + total.ToString().Length;
                sb.Append(total).Append(body);
            }
            byte[] rec = Encoding.UTF8.GetBytes(sb.ToString());
            string short_ = "PaxHeaders/" + Path.GetFileName(name.TrimEnd('/'));
            byte[] head = Header(Truncate(short_, 100), "", 'x', rec.Length, null);
            Ascii(head, 257, "ustar\u000000");
            Sum(head);
            Block(head, rec);
        }

        private static byte[] Header(string name, string prefix, char type, long size, TarEntry e)
        {
            var h = new byte[512];
            Ascii(h, 0, name);
            Octal(h, 100, 8, e != null ? (long)e.Mode : 420);
            Octal(h, 108, 8, e != null ? e.Uid : 0);
            Octal(h, 116, 8, e != null ? e.Gid : 0);
            Octal(h, 124, 12, size);
            Octal(h, 136, 12, e != null ? e.ModificationTime.ToUnixTimeSeconds() : 0);
            h[156] = (byte)type;
            if (e != null) Ascii(h, 157, Truncate(e.LinkName, 100));
            Ascii(h, 345, prefix);
            return h;
        }

        private static void Ascii(byte[] h, int at, string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            Array.Copy(b, 0, h, at, b.Length);
        }

        private static void Octal(byte[] h, int at, int width, long v)
        {
            string s = Convert.ToString(Math.Max(0, v), 8);
            if (s.Length > width - 1) s = new string('7', width - 1);
            s = s.PadLeft(width - 1, '0');
            Ascii(h, at, s);
            h[at + width - 1] = 0;
        }

        private static void Sum(byte[] h)
        {
            for (int i = 148; i < 156; i++) h[i] = (byte)' ';
            int sum = 0;
            for (int i = 0; i < 512; i++) sum += h[i];
            string s = Convert.ToString(sum, 8).PadLeft(6, '0');
            Ascii(h, 148, s);
            h[154] = 0; h[155] = (byte)' ';
        }

        private void Block(byte[] head, byte[] data)
        {
            _stream.Write(head, 0, 512);
            _stream.Write(data, 0, data.Length);
            int pad = (512 - data.Length % 512) % 512;
            if (pad > 0) _stream.Write(new byte[pad], 0, pad);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stream.Write(new byte[1024], 0, 1024);
            _stream.Flush();
            if (!_leaveOpen) _stream.Dispose();
        }
    }

    public sealed class TarReader : IDisposable
    {
        private readonly Stream _stream;
        private readonly bool _leaveOpen;

        public TarReader(Stream archiveStream, bool leaveOpen = false)
        {
            _stream = archiveStream ?? throw new ArgumentNullException(nameof(archiveStream));
            _leaveOpen = leaveOpen;
        }

        private bool Fill(byte[] b, int n)
        {
            int got = 0;
            while (got < n) { int r = _stream.Read(b, got, n - got); if (r <= 0) return got == 0 ? false : throw new EndOfStreamException(); got += r; }
            return true;
        }

        private byte[] Body(long size)
        {
            var b = new byte[size];
            if (size > 0) Fill(b, (int)size);
            int pad = (int)((512 - size % 512) % 512);
            if (pad > 0) Fill(new byte[pad], pad);
            return b;
        }

        private static string Str(byte[] h, int at, int width)
        {
            int n = 0;
            while (n < width && h[at + n] != 0) n++;
            return Encoding.UTF8.GetString(h, at, n);
        }

        private static long Oct(byte[] h, int at, int width)
        {
            if ((h[at] & 0x80) != 0)
            {
                long v = 0;
                for (int i = 1; i < width; i++) v = (v << 8) | h[at + i];
                return v;
            }
            long r = 0;
            for (int i = 0; i < width; i++)
            {
                byte c = h[at + i];
                if (c == 0 || c == ' ') { if (r != 0) break; continue; }
                if (c < '0' || c > '7') break;
                r = r * 8 + (c - '0');
            }
            return r;
        }

        public TarEntry GetNextEntry(bool copyData = false)
        {
            string longName = null, longLink = null;
            Dictionary<string, string> pax = null;
            var h = new byte[512];
            while (true)
            {
                if (!Fill(h, 512)) return null;
                bool empty = true;
                for (int i = 0; i < 512; i++) if (h[i] != 0) { empty = false; break; }
                if (empty) return null;
                long size = Oct(h, 124, 12);
                char type = (char)h[156];
                if (type == 'x' || type == 'g')
                {
                    var rec = Body(size);
                    var attrs = ParsePax(rec);
                    if (type == 'x') pax = attrs;
                    continue;
                }
                if (type == 'L') { var b = Body(size); longName = Encoding.UTF8.GetString(b).TrimEnd('\0'); continue; }
                if (type == 'K') { var b = Body(size); longLink = Encoding.UTF8.GetString(b).TrimEnd('\0'); continue; }

                string magic = Str(h, 257, 6);
                TarEntryFormat format = pax != null ? TarEntryFormat.Pax : magic == "ustar" ? (h[263] == ' ' ? TarEntryFormat.Gnu : TarEntryFormat.Ustar) : TarEntryFormat.V7;
                if (longName != null) format = TarEntryFormat.Gnu;
                string name = Str(h, 0, 100);
                if (format == TarEntryFormat.Ustar || format == TarEntryFormat.Pax)
                {
                    string prefix = Str(h, 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                }
                if (longName != null) name = longName;
                if (pax != null && pax.TryGetValue("path", out var pp)) name = pp;
                if (pax != null && pax.TryGetValue("size", out var ps) && long.TryParse(ps, out var psz)) size = psz;
                var entryType = type == '\0' ? TarEntryType.V7RegularFile : (TarEntryType)(byte)type;
                TarEntry e = format switch
                {
                    TarEntryFormat.Pax => pax != null ? new PaxTarEntry(entryType, name, pax) : new PaxTarEntry(entryType, name),
                    TarEntryFormat.Gnu => new GnuTarEntry(entryType, name),
                    TarEntryFormat.Ustar => new UstarTarEntry(entryType, name),
                    _ => new V7TarEntry(entryType == TarEntryType.RegularFile ? TarEntryType.V7RegularFile : entryType, name),
                };
                e.Mode = (UnixFileMode)(Oct(h, 100, 8) & 0xFFF);
                e.Uid = (int)Oct(h, 108, 8);
                e.Gid = (int)Oct(h, 116, 8);
                e.ModificationTime = DateTimeOffset.FromUnixTimeSeconds(Oct(h, 136, 12));
                e.Checksum = (int)Oct(h, 148, 8);
                e.LinkName = longLink ?? (pax != null && pax.TryGetValue("linkpath", out var lp) ? lp : Str(h, 157, 100));
                if (e is PosixTarEntry posix) { posix.UserName = Str(h, 265, 32); posix.GroupName = Str(h, 297, 32); }
                byte[] data = Body(size);
                if (entryType == TarEntryType.RegularFile || entryType == TarEntryType.V7RegularFile || entryType == TarEntryType.ContiguousFile)
                    e.DataStream = new MemoryStream(data, false);
                return e;
            }
        }

        private static Dictionary<string, string> ParsePax(byte[] rec)
        {
            var d = new Dictionary<string, string>();
            int p = 0;
            while (p < rec.Length)
            {
                int sp = Array.IndexOf(rec, (byte)' ', p);
                if (sp < 0) break;
                if (!int.TryParse(Encoding.ASCII.GetString(rec, p, sp - p), out int len) || len <= 0 || p + len > rec.Length) break;
                string kv = Encoding.UTF8.GetString(rec, sp + 1, p + len - sp - 2);
                int eq = kv.IndexOf('=');
                if (eq > 0) d[kv.Substring(0, eq)] = kv.Substring(eq + 1);
                p += len;
            }
            return d;
        }

        public void Dispose()
        {
            if (!_leaveOpen) _stream.Dispose();
        }
    }

    public static class TarFile
    {
        public static void CreateFromDirectory(string sourceDirectoryName, string destinationFileName, bool includeBaseDirectory)
        {
            using var fs = new FileStream(destinationFileName, FileMode.Create, FileAccess.Write);
            CreateFromDirectory(sourceDirectoryName, fs, includeBaseDirectory);
        }

        public static void CreateFromDirectory(string sourceDirectoryName, Stream destination, bool includeBaseDirectory)
        {
            string root = Path.GetFullPath(sourceDirectoryName).TrimEnd('/', '\\');
            using var w = new TarWriter(destination, TarEntryFormat.Pax, true);
            string prefix = includeBaseDirectory ? Path.GetFileName(root) + "/" : "";
            if (includeBaseDirectory) w.WriteEntry(new PaxTarEntry(TarEntryType.Directory, prefix));
            Add(w, root, prefix);
        }

        private static void Add(TarWriter w, string dir, string prefix)
        {
            foreach (var d in Directory.GetDirectories(dir))
            {
                string n = prefix + Path.GetFileName(d) + "/";
                w.WriteEntry(new PaxTarEntry(TarEntryType.Directory, n));
                Add(w, d, n);
            }
            foreach (var f in Directory.GetFiles(dir)) w.WriteEntry(f, prefix + Path.GetFileName(f));
        }

        public static void ExtractToDirectory(string sourceFileName, string destinationDirectoryName, bool overwriteFiles)
        {
            using var s = new MemoryStream(File.ReadAllBytes(sourceFileName), false);
            ExtractToDirectory(s, destinationDirectoryName, overwriteFiles);
        }

        public static void ExtractToDirectory(Stream source, string destinationDirectoryName, bool overwriteFiles)
        {
            string root = Path.GetFullPath(destinationDirectoryName).TrimEnd('/', '\\');
            Directory.CreateDirectory(root);
            using var r = new TarReader(source, true);
            TarEntry e;
            while ((e = r.GetNextEntry()) != null)
            {
                string rel = e.Name.Replace('\\', '/').TrimEnd('/');
                if (rel.Length == 0) continue;
                if (rel.StartsWith("/") || rel.Contains("../") || rel == "..")
                    throw new IOException("Extracting the Tar entry would have resulted in a file outside the specified destination directory.");
                string target = root + "/" + rel;
                if (e.EntryType == TarEntryType.Directory) { Directory.CreateDirectory(target); continue; }
                if (e.EntryType != TarEntryType.RegularFile && e.EntryType != TarEntryType.V7RegularFile && e.EntryType != TarEntryType.ContiguousFile) continue;
                string parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                e.ExtractToFile(target, overwriteFiles);
            }
        }
    }
}
