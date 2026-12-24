using System;
using System.Collections;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace RustBCL.Members;

/// <summary>What only the runtime knows.</summary>
static class Known
{
    /// <summary>The environment, a name and its value after each other.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern string[] Environment();
    /// <summary>Sets a variable of this process; null takes it away.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern void SetEnvironment(string name, string value);
    /// <summary>Windows 0, a Unix 1, macOS 2, BuitenzorgOS 3.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern int System();
    /// <summary>The system's version, four numbers.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern string Release();
    /// <summary>The program's file, or null.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern string Program();
    /// <summary>Sets when a file was written, in Unix milliseconds. False where it cannot be.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern bool SetWritten(string path, long time);
    /// <summary>A completion source for a task made with `new`.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern global::System.Threading.Tasks.TaskCompletionSource<T> Source<T>(global::System.Threading.Tasks.Task task);
    /// <summary>Makes the task a child of the one running, if that allows children.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern void Attach(global::System.Threading.Tasks.Task task);
    /// <summary>Says which task this thread runs, and gives the one it ran before.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern global::System.Threading.Tasks.Task Enter(global::System.Threading.Tasks.Task task, int options, out int before);
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern global::System.Threading.Tasks.Task Running();
    /// <summary>The task's body ended: 1 with a result, 2 with an exception.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern void Finish<T>(global::System.Threading.Tasks.Task task, int status, T payload);
    /// <summary>What a task that has not finished says of its status.</summary>
    [MethodImpl(MethodImplOptions.InternalCall)] public static extern void SetStatus(global::System.Threading.Tasks.Task task, int status);
}

static class System_Console
{
    // The terminal's answers when nothing can be asked, as with redirected output.
    public static bool get_NumberLock() => false;
    public static bool get_CapsLock() => false;
    public static bool get_KeyAvailable() => throw new InvalidOperationException("Cannot see if a key has been pressed when either application does not have a console or when console input has been redirected from a file. Try Console.In.Peek.");
    public static int get_LargestWindowWidth() => Console.WindowWidth;
    public static int get_LargestWindowHeight() => Console.WindowHeight;
    public static int get_WindowLeft() => 0;
    public static int get_WindowTop() => 0;
    public static int get_CursorSize() => 100;
    public static bool get_CursorVisible() => true;
    public static string get_Title() => "";
    public static bool get_TreatControlCAsInput() => false;
    public static void set_TreatControlCAsInput(bool value) { }
    public static void set_WindowLeft(int value) { }
    public static void set_WindowTop(int value) { }
    public static void set_WindowWidth(int value) { }
    public static void set_WindowHeight(int value) { }
    public static void set_BufferWidth(int value) { }
    public static void set_BufferHeight(int value) { }
    public static void SetBufferSize(int width, int height) { }
    public static void SetWindowPosition(int left, int top) { }
    public static void SetWindowSize(int width, int height) { }
    public static void Beep() => Console.Write("\a");
    public static void Beep(int frequency, int duration) => Console.Write("\a");
    public static void SetCursorPosition(int left, int top)
    {
        if (left < 0 || left >= short.MaxValue) throw new ArgumentOutOfRangeException("left", left, "The value must be greater than or equal to zero and less than the console's buffer size in that dimension.");
        if (top < 0 || top >= short.MaxValue) throw new ArgumentOutOfRangeException("top", top, "The value must be greater than or equal to zero and less than the console's buffer size in that dimension.");
        if (!Console.IsOutputRedirected) Console.Write("\u001b[" + (top + 1) + ";" + (left + 1) + "H");
    }

    public static (int Left, int Top) GetCursorPosition() => (Console.CursorLeft, Console.CursorTop);

    /// <summary>Bytes to and from a console that takes text.</summary>
    sealed class Raw(bool read, bool error) : Stream
    {
        readonly System.Text.Decoder _text = System.Text.Encoding.UTF8.GetDecoder();
        byte[] _left = [];
        int _at;

        public override bool CanRead => read;
        public override bool CanWrite => !read;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException("Stream does not support seeking.");
        public override long Position { get => throw new NotSupportedException("Stream does not support seeking."); set => throw new NotSupportedException("Stream does not support seeking."); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Stream does not support seeking.");
        public override void SetLength(long value) => throw new NotSupportedException("Stream does not support seeking.");
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!read) throw new NotSupportedException("Stream does not support reading.");
            if (_at == _left.Length)
            {
                string line = Console.In.ReadLine();
                if (line == null) return 0;
                (_left, _at) = (System.Text.Encoding.UTF8.GetBytes(line + "\n"), 0);
            }
            int n = Math.Min(count, _left.Length - _at);
            Array.Copy(_left, _at, buffer, offset, n);
            _at += n;
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (read) throw new NotSupportedException("Stream does not support writing.");
            var chars = new char[_text.GetCharCount(buffer, offset, count)];
            string s = new string(chars, 0, _text.GetChars(buffer, offset, count, chars, 0));
            if (error) Console.Error.Write(s); else Console.Out.Write(s);
        }
    }

    public static Stream OpenStandardInput() => new Raw(true, false);
    public static Stream OpenStandardInput(int bufferSize) => new Raw(true, false);
    public static Stream OpenStandardOutput() => new Raw(false, false);
    public static Stream OpenStandardOutput(int bufferSize) => new Raw(false, false);
    public static Stream OpenStandardError() => new Raw(false, true);
    public static Stream OpenStandardError(int bufferSize) => new Raw(false, true);

    public static int Read() => Console.In.Read();
    public static void Write(char[] buffer) { if (buffer != null) Console.Write(new string(buffer)); }
    public static void Write(char[] buffer, int index, int count) => Console.Write(Part(buffer, index, count));
    public static void Write(decimal value) => Console.Write(value.ToString());
    public static void Write(ulong value) => Console.Write(value.ToString());
    public static void Write(string format, object arg0, object arg1) => Console.Write(string.Format(format, arg0, arg1));
    public static void Write(string format, object arg0, object arg1, object arg2) => Console.Write(string.Format(format, arg0, arg1, arg2));
    public static void Write(string format, params object[] arg) => Console.Write(arg == null ? string.Format(format, null, null) : string.Format(format, arg));
    public static void WriteLine(char[] buffer) => Console.WriteLine(buffer == null ? "" : new string(buffer));
    public static void WriteLine(char[] buffer, int index, int count) => Console.WriteLine(Part(buffer, index, count));
    public static void WriteLine(decimal value) => Console.WriteLine(value.ToString());
    public static void WriteLine(string format, object arg0, object arg1, object arg2) => Console.WriteLine(string.Format(format, arg0, arg1, arg2));

    static string Part(char[] buffer, int index, int count)
    {
        Wrong.Null(buffer, "buffer");
        if (index < 0) throw new ArgumentOutOfRangeException("index", index, "index ('" + index + "') must be a non-negative value.");
        if (count < 0) throw new ArgumentOutOfRangeException("count", count, "count ('" + count + "') must be a non-negative value.");
        return buffer.Length - index < count ? throw Wrong.Lengths() : new string(buffer, index, count);
    }
}

static class System_Environment
{
    static string One(string name, string other = null) => Environment.GetEnvironmentVariable(name) ?? (other == null ? null : Environment.GetEnvironmentVariable(other));

    public static bool get_IsPrivilegedProcess() => false;
    public static bool get_Is64BitProcess() => true;
    public static bool get_Is64BitOperatingSystem() => true;
    public static string get_CommandLine() => string.Join(" ", Environment.GetCommandLineArgs());
    public static string get_ProcessPath() => Known.Program();
    public static string get_StackTrace() => new System.Diagnostics.StackTrace(1, true).ToString();
    public static int get_SystemPageSize() => 4096;
    public static string get_UserName() => One("USERNAME", "USER") ?? "user";
    public static string get_UserDomainName() => One("USERDOMAIN") ?? Environment.MachineName;
    public static string get_SystemDirectory() => One("SystemRoot") is string root ? root + "\\system32" : "";
    public static bool get_UserInteractive() => true;
    public static long get_WorkingSet() => GC.GetTotalMemory(false);
    public static Version get_Version() => new Version(10, 0, 0);
    public static OperatingSystem get_OSVersion() => new OperatingSystem(Known.System() == 0 ? PlatformID.Win32NT : PlatformID.Unix, new Version(Known.Release()));
    public static string get_CurrentDirectory() => Directory.GetCurrentDirectory();
    public static void set_CurrentDirectory(string value) => Directory.SetCurrentDirectory(value);
    public static string[] GetLogicalDrives() => Directory.GetLogicalDrives();
    public static string GetEnvironmentVariable(string variable, EnvironmentVariableTarget target) => target == EnvironmentVariableTarget.Process ? Environment.GetEnvironmentVariable(variable) : null;
    public static IDictionary GetEnvironmentVariables(EnvironmentVariableTarget target) => target == EnvironmentVariableTarget.Process ? GetEnvironmentVariables() : new Hashtable();

    public static IDictionary GetEnvironmentVariables()
    {
        var all = new Hashtable();
        string[] list = Known.Environment();
        for (int i = 0; i + 1 < list.Length; i += 2) all[list[i]] = list[i + 1];
        return all;
    }

    public static void SetEnvironmentVariable(string variable, string value)
    {
        Wrong.Null(variable, "variable");
        if (variable.Length == 0) throw new ArgumentException("String cannot be of zero length.", "variable");
        if (variable[0] == '\0') throw new ArgumentException("The first char in the string is the null character.", "variable");
        if (variable.IndexOf('=') >= 0) throw new ArgumentException("Environment variable name cannot contain equal character.", "variable");
        Known.SetEnvironment(variable, value);
    }

    public static void SetEnvironmentVariable(string variable, string value, EnvironmentVariableTarget target)
    {
        if (target == EnvironmentVariableTarget.Process) SetEnvironmentVariable(variable, value);
    }
}

static class System_OperatingSystem
{
    sealed class Said { public PlatformID Platform; public Version Version; }
    static readonly ConditionalWeakTable<OperatingSystem, Said> s_said = new();

    public static void New(OperatingSystem system, PlatformID platform, Version version)
    {
        Wrong.Null(version, "version");
        s_said.Add(system, new Said { Platform = platform, Version = version });
    }

    static Said Of(OperatingSystem system) => s_said.TryGetValue(system, out Said said) ? said : new Said { Platform = PlatformID.Unix, Version = new Version(0, 0) };
    public static PlatformID get_Platform(OperatingSystem system) => Of(system).Platform;
    public static Version get_Version(OperatingSystem system) => Of(system).Version;
    public static string get_ServicePack(OperatingSystem system) => "";
    public static object Clone(OperatingSystem system) => new OperatingSystem(Of(system).Platform, Of(system).Version);
    public static string ToString(OperatingSystem system) => get_VersionString(system);
    public static string get_VersionString(OperatingSystem system) => Of(system).Platform switch
    {
        PlatformID.Win32NT => "Microsoft Windows NT ",
        PlatformID.Unix => "Unix ",
        PlatformID.MacOSX => "Mac OS X ",
        PlatformID.Win32Windows => "Microsoft Windows 98 ",
        PlatformID.Win32S => "Microsoft Win32S ",
        PlatformID.WinCE => "Microsoft Windows CE ",
        PlatformID.Xbox => "Xbox ",
        PlatformID.Other => "Other ",
        _ => "<unknown> ",
    } + Of(system).Version;

    public static bool IsFreeBSDVersionAtLeast(int major, int minor, int build, int revision) => false;
    public static bool IsMacCatalystVersionAtLeast(int major, int minor, int build) => false;
    public static bool IsTvOSVersionAtLeast(int major, int minor, int build) => false;
    public static bool IsWatchOSVersionAtLeast(int major, int minor, int build) => false;
}

static class System_GC
{
    public static void Collect(int generation) => Collect(generation, GCCollectionMode.Default, true, false);
    public static void Collect(int generation, GCCollectionMode mode) => Collect(generation, mode, true, false);
    public static void Collect(int generation, GCCollectionMode mode, bool blocking) => Collect(generation, mode, blocking, false);

    public static void Collect(int generation, GCCollectionMode mode, bool blocking, bool compacting)
    {
        if (generation < 0) throw new ArgumentOutOfRangeException("generation", "generation ('" + generation + "') must be a non-negative value.");
        if ((uint)mode > 3) throw new ArgumentOutOfRangeException("mode", "Enum value was out of legal range.");
        GC.Collect();
    }

    public static int GetGeneration(object obj) => obj == null ? throw new ArgumentNullException("obj") : 0;
    public static int GetGeneration(WeakReference wo) => 0;
    public static void WaitForPendingFinalizers() { }
    public static void ReRegisterForFinalize(object obj) => Wrong.Null(obj, "obj");
    public static T[] AllocateUninitializedArray<T>(int length, bool pinned) => new T[length];
    public static T[] AllocateArray<T>(int length, bool pinned) => new T[length];
    public static TimeSpan GetTotalPauseDuration() => TimeSpan.Zero;
    public static System.Collections.Generic.IReadOnlyDictionary<string, object> GetConfigurationVariables() => new System.Collections.Generic.Dictionary<string, object>();
    public static void RefreshMemoryLimit() { }
    public static bool TryStartNoGCRegion(long totalSize) => true;
    public static bool TryStartNoGCRegion(long totalSize, bool disallowFullBlockingGC) => true;
    public static bool TryStartNoGCRegion(long totalSize, long lohSize) => true;
    public static bool TryStartNoGCRegion(long totalSize, long lohSize, bool disallowFullBlockingGC) => true;
    public static void EndNoGCRegion() { }
}

static class System_Runtime_CompilerServices_RuntimeHelpers
{
    public static object GetObjectValue(object obj) => obj;
    public static new bool Equals(object o1, object o2) => ReferenceEquals(o1, o2) || o1 is ValueType && o2 is ValueType && o1.Equals(o2);
    public static void PrepareDelegate(Delegate d) { }
    public static void PrepareContractedDelegate(Delegate d) { }
    public static void PrepareConstrainedRegions() { }
    public static void PrepareConstrainedRegionsNoOP() { }
    public static void ProbeForSufficientStack() { }

    public static void ExecuteCodeWithGuaranteedCleanup(RuntimeHelpers.TryCode code, RuntimeHelpers.CleanupCode backoutCode, object userData)
    {
        bool threw = true;
        try { code(userData); threw = false; }
        finally { backoutCode(userData, threw); }
    }
}

static class System_IO_Path
{
    public static bool Exists(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        char last = path[path.Length - 1];
        return Directory.Exists(path) || last != Path.DirectorySeparatorChar && last != Path.AltDirectorySeparatorChar && File.Exists(path);
    }

    public static string GetRandomFileName()
    {
        const string From = "abcdefghijklmnopqrstuvwxyz012345";
        byte[] b = [.. Guid.NewGuid().ToByteArray()];
        var name = new char[12];
        for (int i = 0; i < 12; i++) name[i] = i == 8 ? '.' : From[b[i] & 31];
        return new string(name);
    }

    static bool Slash(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
    static int Root(string path) => Path.GetPathRoot(path)?.Length ?? 0;
    public static bool EndsInDirectorySeparator(string path) => !string.IsNullOrEmpty(path) && Slash(path[path.Length - 1]);
    public static string TrimEndingDirectorySeparator(string path) => EndsInDirectorySeparator(path) && Root(path) < path.Length ? path.Substring(0, path.Length - 1) : path;

    public static string Combine(params ReadOnlySpan<string> paths) => Combine(paths.ToArray());

    public static string Combine(params string[] paths)
    {
        Wrong.Null(paths, "paths");
        string all = "";
        foreach (string path in paths)
        {
            Wrong.Null(path, "path");
            all = Path.Combine(all, path);
        }
        return all;
    }

    public static string Join(params string[] paths)
    {
        Wrong.Null(paths, "paths");
        string all = "";
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path)) continue;
            all = all.Length == 0 ? path : Slash(all[all.Length - 1]) || Slash(path[0]) ? all + path : all + Path.DirectorySeparatorChar + path;
        }
        return all;
    }

    public static string GetRelativePath(string relativeTo, string path)
    {
        Wrong.Null(relativeTo, "relativeTo");
        Wrong.Null(path, "path");
        if (relativeTo.Trim().Length == 0) throw new ArgumentException("The path is empty.", "relativeTo");
        if (path.Trim().Length == 0) throw new ArgumentException("The path is empty.", "path");
        relativeTo = Path.GetFullPath(relativeTo);
        path = Path.GetFullPath(path);
        bool windows = Path.DirectorySeparatorChar == '\\';
        var how = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetPathRoot(relativeTo), Path.GetPathRoot(path), how)) return path;
        int fromLength = relativeTo.Length - (EndsInDirectorySeparator(relativeTo) ? 1 : 0), toLength = path.Length - (EndsInDirectorySeparator(path) ? 1 : 0);
        int same = 0, slash = 0;
        while (same < fromLength && same < toLength && string.Compare(relativeTo, same, path, same, 1, how) == 0) if (Slash(relativeTo[same++])) slash = same;
        bool whole = (same == fromLength || Slash(relativeTo[same])) && (same == toLength || Slash(path[same]));
        if (same == fromLength && same == toLength && relativeTo.Length > 0) return ".";
        if (whole) slash = same;
        var up = new System.Text.StringBuilder();
        if (slash < fromLength)
        {
            up.Append("..");
            for (int i = slash + 1; i < fromLength; i++) if (Slash(relativeTo[i])) up.Append(Path.DirectorySeparatorChar).Append("..");
        }
        else if (slash < path.Length && Slash(path[slash])) slash++;
        int rest = toLength - slash;
        if (EndsInDirectorySeparator(path)) rest++;
        if (up.Length > 0 && slash < path.Length && Slash(path[slash])) { slash++; rest--; }
        if (rest > 0)
        {
            if (up.Length > 0) up.Append(Path.DirectorySeparatorChar);
            up.Append(path, slash, Math.Min(rest, path.Length - slash));
        }
        return up.ToString();
    }
}

static class System_IO_Directory
{
    public static string GetDirectoryRoot(string path) => Path.GetPathRoot(Path.GetFullPath(path));
    public static string[] GetLogicalDrives()
    {
        if (Path.DirectorySeparatorChar != '\\') return ["/"];
        var drives = new System.Collections.Generic.List<string>();
        for (char c = 'A'; c <= 'Z'; c++) if (Directory.Exists(c + ":\\")) drives.Add(c + ":\\");
        return drives.ToArray();
    }

    public static void SetLastWriteTime(string path, DateTime lastWriteTime) => System_IO_File.SetLastWriteTime(path, lastWriteTime);
    public static void SetLastWriteTimeUtc(string path, DateTime lastWriteTimeUtc) => System_IO_File.SetLastWriteTimeUtc(path, lastWriteTimeUtc);
}

static class System_IO_File
{
    public static void SetLastWriteTime(string path, DateTime lastWriteTime) => SetLastWriteTimeUtc(path, lastWriteTime.ToUniversalTime());

    public static void SetLastWriteTimeUtc(string path, DateTime lastWriteTimeUtc)
    {
        Wrong.Null(path, "path");
        if (path.Length == 0) throw new ArgumentException("The value cannot be an empty string.", "path");
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Could not find file '" + Path.GetFullPath(path) + "'.", Path.GetFullPath(path));
        if (!Known.SetWritten(path, (lastWriteTimeUtc.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond)) throw Wrong.Here();
    }

    public static void Move(string sourceFileName, string destFileName, bool overwrite)
    {
        if (overwrite && File.Exists(sourceFileName) && File.Exists(destFileName) && Path.GetFullPath(sourceFileName) != Path.GetFullPath(destFileName)) File.Delete(destFileName);
        File.Move(sourceFileName, destFileName);
    }

    public static void Replace(string sourceFileName, string destinationFileName, string destinationBackupFileName) => Replace(sourceFileName, destinationFileName, destinationBackupFileName, false);

    public static void Replace(string sourceFileName, string destinationFileName, string destinationBackupFileName, bool ignoreMetadataErrors)
    {
        if (!File.Exists(sourceFileName)) throw new FileNotFoundException("Unable to find the specified file.");
        if (!File.Exists(destinationFileName)) throw new FileNotFoundException("Unable to find the specified file.");
        if (destinationBackupFileName != null) Move(destinationFileName, destinationBackupFileName, true);
        Move(sourceFileName, destinationFileName, true);
    }

    /// <summary>There are no attributes to set: only that the file is there is asked.</summary>
    public static void SetAttributes(string path, FileAttributes fileAttributes) => GetAttributes(path);

    public static FileAttributes GetAttributes(string path) => Directory.Exists(path) ? FileAttributes.Directory : File.Exists(path) ? FileAttributes.Archive
        : throw new FileNotFoundException("Could not find file '" + Path.GetFullPath(path) + "'.", Path.GetFullPath(path));
}

static class System_IO_FileNotFoundException
{
    public static string get_FusionLog(FileNotFoundException e) => null;
}

static class System_ObjectDisposedException
{
    public static void ThrowIf(bool condition, Type type) { if (condition) throw new ObjectDisposedException(type?.FullName); }

    // The message ends with it, on a line of its own.
    public static string get_ObjectName(ObjectDisposedException e)
    {
        const string Before = "Object name: '";
        string message = e.Message;
        int at = message.LastIndexOf(Before, StringComparison.Ordinal) + Before.Length;
        return at < Before.Length ? "" : message.Substring(at, message.Length - at - 2);
    }
}

static class System_Diagnostics_Stopwatch
{
    public static string ToString(System.Diagnostics.Stopwatch watch) => watch.Elapsed.ToString();
}

static class System_Random
{
    public static T[] GetItems<T>(Random random, T[] choices, int length)
    {
        Wrong.Null(choices, "choices");
        if (choices.Length == 0) throw new ArgumentException("Span may not be empty.", "choices");
        if (length < 0) throw new ArgumentOutOfRangeException("length", "length ('" + length + "') must be a non-negative value.");
        var items = new T[length];
        // A power of two up to 256 takes its picks from random bytes.
        if ((choices.Length & choices.Length - 1) == 0 && choices.Length <= 256)
        {
            var bytes = new byte[length];
            random.NextBytes(bytes);
            for (int i = 0; i < length; i++) items[i] = choices[bytes[i] & choices.Length - 1];
        }
        else for (int i = 0; i < length; i++) items[i] = choices[random.Next(choices.Length)];
        return items;
    }

    public static void Shuffle<T>(Random random, T[] values)
    {
        Wrong.Null(values, "values");
        for (int i = 0; i < values.Length - 1; i++)
        {
            int j = random.Next(i, values.Length);
            if (j != i) (values[i], values[j]) = (values[j], values[i]);
        }
    }

    public static string GetHexString(Random random, int stringLength, bool lowercase)
    {
        if (stringLength < 0) throw new ArgumentOutOfRangeException("stringLength", "stringLength ('" + stringLength + "') must be a non-negative value.");
        return new string(GetItems(random, (lowercase ? "0123456789abcdef" : "0123456789ABCDEF").ToCharArray(), stringLength));
    }
}
