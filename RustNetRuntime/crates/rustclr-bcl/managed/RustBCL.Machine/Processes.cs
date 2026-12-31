// The process a program runs in, the signals sent to it, and what measures it.
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace System.Diagnostics
{
    public enum ProcessWindowStyle { Normal, Hidden, Minimized, Maximized }
    public enum ProcessPriorityClass { Normal = 32, Idle = 64, High = 128, RealTime = 256, BelowNormal = 16384, AboveNormal = 32768 }

    public sealed class ProcessStartInfo
    {
        public ProcessStartInfo() { }
        public ProcessStartInfo(string fileName) { FileName = fileName; }
        public ProcessStartInfo(string fileName, string arguments) { FileName = fileName; Arguments = arguments; }
        public ProcessStartInfo(string fileName, IEnumerable<string> arguments) { FileName = fileName; foreach (string a in arguments) ArgumentList.Add(a); }

        public string FileName { get; set; } = "";
        public string Arguments { get; set; } = "";
        public Collections.ObjectModel.Collection<string> ArgumentList { get; } = new();
        public string WorkingDirectory { get; set; } = "";
        public bool UseShellExecute { get; set; }
        public bool CreateNoWindow { get; set; }
        public bool RedirectStandardInput { get; set; }
        public bool RedirectStandardOutput { get; set; }
        public bool RedirectStandardError { get; set; }
        public Encoding StandardInputEncoding { get; set; }
        public Encoding StandardOutputEncoding { get; set; }
        public Encoding StandardErrorEncoding { get; set; }
        public string UserName { get; set; } = "";
        public string Verb { get; set; } = "";
        public ProcessWindowStyle WindowStyle { get; set; }
        public bool ErrorDialog { get; set; }
        IDictionary<string, string> _environment;
        public IDictionary<string, string> Environment
        {
            get
            {
                if (_environment != null) return _environment;
                _environment = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                foreach (Collections.DictionaryEntry e in System.Environment.GetEnvironmentVariables()) _environment[(string)e.Key] = (string)e.Value;
                return _environment;
            }
        }
    }

    public class DataReceivedEventArgs : EventArgs
    {
        internal DataReceivedEventArgs(string data) { Data = data; }
        public string Data { get; }
    }
    public delegate void DataReceivedEventHandler(object sender, DataReceivedEventArgs e);

    /// <summary>The host's side (Host::program in RustCLR). Every call answers
    /// a number: a result from 0 on, -1 not yet, or what went wrong.</summary>
    static class ProcessPal
    {
        internal const long NotFound = -2, Denied = -13, Unsupported = -38;

        /// <summary>`environment` is a name and its value after each other;
        /// flags: 1 input, 2 output, 4 error, 8 shell execute, 16 no window.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Start(string file, string line, string[] args, string folder, string[] environment, int flags);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Read(long h, bool error, byte[] buffer, int offset, int count, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Write(long h, byte[] buffer, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long CloseInput(long h);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Wait(long h, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Kill(long h, bool tree);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Id(long h);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Release(long h);
    }

    /// <summary>One end of a pipe to another program.</summary>
    sealed class ProcessStream : Stream
    {
        const int Most = 1 << 16;
        /// <summary>How long a wait may last before it asks whether it is still wanted.</summary>
        internal const int Slice = 100;
        readonly long _h;
        readonly bool _write, _error;
        bool _closed;

        internal ProcessStream(long h, bool write, bool error) { _h = h; _write = write; _error = error; }

        public override bool CanRead => !_write && !_closed;
        public override bool CanWrite => _write && !_closed;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override Threading.Tasks.Task FlushAsync(CancellationToken cancellationToken) => Threading.Tasks.Task.CompletedTask;

        void Need(bool write)
        {
            if (_closed) throw new ObjectDisposedException(null, "Cannot access a closed pipe.");
            if (write != _write) throw new NotSupportedException(write ? "Stream does not support writing." : "Stream does not support reading.");
        }

        /// <summary>-1 when nothing came in time.</summary>
        int Take(byte[] buffer, int offset, int count, int timeoutMs)
        {
            long n = ProcessPal.Read(_h, _error, buffer, offset, Math.Min(count, Most), timeoutMs);
            return n < -1 ? 0 : (int)n;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Need(false);
            return count == 0 ? 0 : Take(buffer, offset, count, -1);
        }

        public override int Read(Span<byte> buffer)
        {
            byte[] part = new byte[Math.Min(buffer.Length, Most)];
            int n = Read(part, 0, part.Length);
            part.AsSpan(0, n).CopyTo(buffer);
            return n;
        }

        public override int ReadByte()
        {
            byte[] one = new byte[1];
            return Read(one, 0, 1) == 0 ? -1 : one[0];
        }

        public override Threading.Tasks.Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override async Threading.Tasks.ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Need(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.Length == 0) return 0;
            byte[] part = new byte[Math.Min(buffer.Length, Most)];
            int n = Take(part, 0, part.Length, 0);
            if (n < 0)
            {
                n = await Threading.Tasks.Task.Run(() =>
                {
                    int got;
                    while ((got = Take(part, 0, part.Length, Slice)) < 0) cancellationToken.ThrowIfCancellationRequested();
                    return got;
                }, cancellationToken).ConfigureAwait(false);
            }
            part.AsSpan(0, n).CopyTo(buffer.Span);
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Need(true);
            while (count > 0)
            {
                long n = ProcessPal.Write(_h, buffer, offset, Math.Min(count, Most));
                if (n < 0) throw new IOException("Broken pipe");
                if (n == 0) Thread.Sleep(1);
                offset += (int)n;
                count -= (int)n;
            }
        }

        public override void Write(ReadOnlySpan<byte> buffer) => Write(buffer.ToArray(), 0, buffer.Length);
        public override void WriteByte(byte value) => Write(new[] { value }, 0, 1);

        public override Threading.Tasks.Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Threading.Tasks.Task.Run(() => Write(buffer, offset, count), cancellationToken);
        }

        public override Threading.Tasks.ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(WriteAsync(buffer.ToArray(), 0, buffer.Length, cancellationToken));

        protected override void Dispose(bool disposing)
        {
            if (!_closed && _write) ProcessPal.CloseInput(_h);
            _closed = true;
            base.Dispose(disposing);
        }
    }

    public class ProcessModule : Component
    {
        internal ProcessModule(string file) { FileName = file; }
        public string FileName { get; }
        public string ModuleName => Path.GetFileName(FileName);
        public override string ToString() => "System.Diagnostics.ProcessModule (" + ModuleName + ")";
    }

    /// <summary>This process, or another one it started. Those that somebody
    /// else started are not seen.</summary>
    public class Process : Component
    {
        static readonly DateTime s_started = DateTime.Now;
        readonly bool _own;
        readonly object _lock = new();
        long _h;
        int _id;
        string _name;
        bool _ended, _told, _events;
        int _code;
        DateTime _start, _end;
        StreamReader _output, _error;
        StreamWriter _input;
        Threading.Tasks.Task _outputLines, _errorLines, _watch;

        public Process() { }
        Process(bool own) { _own = own; }

        public static Process GetCurrentProcess() => new(true);
        public static Process[] GetProcesses() => new[] { GetCurrentProcess() };
        public static Process[] GetProcessesByName(string processName) => string.Equals(processName, GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase) ? GetProcesses() : Array.Empty<Process>();
        public static Process GetProcessById(int processId) =>
            processId == Environment.ProcessId ? GetCurrentProcess() : throw new ArgumentException("Process with an Id of " + processId + " is not running.");

        void Need() { if (!_own && _h == 0) throw new InvalidOperationException("No process is associated with this object."); }
        void NeedOther() { Need(); if (_own) throw new InvalidOperationException("Process was not started by this object, so requested information cannot be determined."); }

        public ProcessStartInfo StartInfo { get; set; } = new();
        public int Id { get { Need(); return _own ? Environment.ProcessId : _id; } }
        public string ProcessName { get { Need(); return _own ? Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "dotnet") : _name; } }
        public string MachineName => ".";
        public IntPtr Handle { get { Need(); return (IntPtr)Id; } }
        public ProcessModule MainModule { get { Need(); return new ProcessModule(_own ? Environment.ProcessPath ?? "dotnet" : StartInfo.FileName); } }
        public string MainWindowTitle => "";
        public IntPtr MainWindowHandle => IntPtr.Zero;
        public int SessionId => 0;
        public bool HasExited { get { Need(); return !_own && Ended(0); } }
        public int ExitCode
        {
            get
            {
                NeedOther();
                if (!Ended(0)) throw new InvalidOperationException("Process must exit before requested information can be determined.");
                return _code;
            }
        }
        public DateTime StartTime { get { Need(); return _own ? s_started : _start; } }
        public DateTime ExitTime { get { int _ = ExitCode; return _end; } }
        public TimeSpan TotalProcessorTime { get { Need(); return _own ? Environment.CpuUsage.TotalTime : TimeSpan.Zero; } }
        public TimeSpan UserProcessorTime { get { Need(); return _own ? Environment.CpuUsage.UserTime : TimeSpan.Zero; } }
        public TimeSpan PrivilegedProcessorTime { get { Need(); return _own ? Environment.CpuUsage.PrivilegedTime : TimeSpan.Zero; } }
        public long WorkingSet64 { get { Need(); return _own ? Environment.WorkingSet : 0; } }
        public long PeakWorkingSet64 => WorkingSet64;
        public long PrivateMemorySize64 => WorkingSet64;
        public long VirtualMemorySize64 => WorkingSet64;
        public long PagedMemorySize64 => 0;
        public int HandleCount => 0;
        public int BasePriority => 8;
        public ProcessPriorityClass PriorityClass { get => ProcessPriorityClass.Normal; set { } }
        public bool Responding => true;
        public ISynchronizeInvoke SynchronizingObject { get; set; }

        public bool EnableRaisingEvents
        {
            get => _events;
            set { _events = value; if (value) Watch(); }
        }

        public event EventHandler Exited;
        public event DataReceivedEventHandler OutputDataReceived;
        public event DataReceivedEventHandler ErrorDataReceived;

        public StreamReader StandardOutput => _output ?? throw new InvalidOperationException("StandardOut has not been redirected or the process hasn't started yet.");
        public StreamReader StandardError => _error ?? throw new InvalidOperationException("StandardError has not been redirected.");
        public StreamWriter StandardInput => _input ?? throw new InvalidOperationException("StandardIn has not been redirected.");

        /// <summary>Whether it has ended, waiting for that at most so long.</summary>
        bool Ended(int timeoutMs)
        {
            if (_ended) return true;
            if (_h == 0) throw new InvalidOperationException("No process is associated with this object.");
            long r = ProcessPal.Wait(_h, timeoutMs);
            if (r == -1) return false;
            bool tell;
            lock (_lock)
            {
                if (!_ended)
                {
                    _code = r < 0 ? -1 : (int)(uint)r;
                    _end = DateTime.Now;
                    _ended = true;
                }
                tell = _events && !_told;
                _told |= tell;
            }
            if (tell) Exited?.Invoke(this, EventArgs.Empty);
            return true;
        }

        void Watch()
        {
            if (_own || _h == 0 || _watch != null) return;
            _watch = Threading.Tasks.Task.Run(() => { while (_h != 0 && !Ended(ProcessStream.Slice)) { } });
        }

        public bool Start()
        {
            ProcessStartInfo s = StartInfo;
            if (string.IsNullOrEmpty(s.FileName)) throw new InvalidOperationException("Cannot start process because a file name has not been provided.");
            bool list = s.ArgumentList.Count > 0;
            if (list && !string.IsNullOrEmpty(s.Arguments)) throw new InvalidOperationException("Only one of Arguments or ArgumentList may be used.");
            if (s.UseShellExecute && (s.RedirectStandardInput || s.RedirectStandardOutput || s.RedirectStandardError))
                throw new InvalidOperationException("The Process object must have the UseShellExecute property set to false in order to redirect IO streams.");
            Close();
            var environment = new List<string>();
            foreach (KeyValuePair<string, string> v in s.Environment)
            {
                if (v.Value == null) continue;
                environment.Add(v.Key);
                environment.Add(v.Value);
            }
            string[] args = new string[s.ArgumentList.Count];
            s.ArgumentList.CopyTo(args, 0);
            int flags = (s.RedirectStandardInput ? 1 : 0) | (s.RedirectStandardOutput ? 2 : 0) | (s.RedirectStandardError ? 4 : 0) | (s.UseShellExecute ? 8 : 0) | (s.CreateNoWindow ? 16 : 0);
            long h = ProcessPal.Start(s.FileName, string.IsNullOrEmpty(s.Arguments) ? null : s.Arguments, args, s.WorkingDirectory ?? "", environment.ToArray(), flags);
            if (h == ProcessPal.Unsupported) throw new PlatformNotSupportedException("This system cannot start another process.");
            if (h <= 0)
            {
                bool windows = OperatingSystem.IsWindows();
                (int code, string why) = h == ProcessPal.NotFound ? (2, windows ? "The system cannot find the file specified." : "No such file or directory")
                    : h == ProcessPal.Denied ? (windows ? 5 : 13, windows ? "Access is denied." : "Permission denied") : (5, "Input/output error");
                string folder = string.IsNullOrEmpty(s.WorkingDirectory) ? Directory.GetCurrentDirectory() : s.WorkingDirectory;
                throw new Win32Exception(code, "An error occurred trying to start process '" + s.FileName + "' with working directory '" + folder + "'. " + why);
            }
            _h = h;
            _id = (int)ProcessPal.Id(h);
            _name = Path.GetFileNameWithoutExtension(s.FileName);
            _start = DateTime.Now;
            Encoding utf8 = new UTF8Encoding(false);
            if (s.RedirectStandardInput) _input = new StreamWriter(new ProcessStream(h, true, false), s.StandardInputEncoding ?? utf8, 4096) { AutoFlush = true };
            if (s.RedirectStandardOutput) _output = new StreamReader(new ProcessStream(h, false, false), s.StandardOutputEncoding ?? utf8);
            if (s.RedirectStandardError) _error = new StreamReader(new ProcessStream(h, false, true), s.StandardErrorEncoding ?? utf8);
            if (_events) Watch();
            return true;
        }

        public static Process Start(ProcessStartInfo startInfo)
        {
            ArgumentNullException.ThrowIfNull(startInfo);
            var p = new Process { StartInfo = startInfo };
            return p.Start() ? p : null;
        }
        public static Process Start(string fileName) => Start(new ProcessStartInfo(fileName));
        public static Process Start(string fileName, string arguments) => Start(new ProcessStartInfo(fileName, arguments));
        public static Process Start(string fileName, IEnumerable<string> arguments) => Start(new ProcessStartInfo(fileName, arguments));

        public void Kill() => Kill(false);
        public void Kill(bool entireProcessTree)
        {
            Need();
            if (_own) Environment.Exit(-1);
            else if (!Ended(0)) ProcessPal.Kill(_h, entireProcessTree);
        }
        public bool CloseMainWindow() => false;
        public void Close()
        {
            if (_h == 0) return;
            ProcessPal.Release(_h);
            _h = 0;
            _ended = _told = false;
            _input = null;
            _output = _error = null;
            _outputLines = _errorLines = _watch = null;
        }
        protected override void Dispose(bool disposing) { Close(); base.Dispose(disposing); }
        public void Refresh() { }
        public bool WaitForInputIdle() => false;
        public bool WaitForInputIdle(int milliseconds) => false;

        public void WaitForExit()
        {
            NeedOther();
            Ended(-1);
            // what is told line by line is told before this returns
            _outputLines?.Wait();
            _errorLines?.Wait();
        }
        public bool WaitForExit(int milliseconds)
        {
            NeedOther();
            if (milliseconds != Timeout.Infinite) return Ended(milliseconds);
            WaitForExit();
            return true;
        }
        public bool WaitForExit(TimeSpan timeout) => WaitForExit((int)timeout.TotalMilliseconds);
        public async Threading.Tasks.Task WaitForExitAsync(CancellationToken cancellationToken = default)
        {
            NeedOther();
            cancellationToken.ThrowIfCancellationRequested();
            if (!Ended(0))
                await Threading.Tasks.Task.Run(() => { while (!Ended(ProcessStream.Slice)) cancellationToken.ThrowIfCancellationRequested(); }, cancellationToken).ConfigureAwait(false);
            if (_outputLines != null) await _outputLines.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (_errorLines != null) await _errorLines.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        async Threading.Tasks.Task Lines(StreamReader from, bool error)
        {
            string line;
            do
            {
                line = await from.ReadLineAsync().ConfigureAwait(false);
                (error ? ErrorDataReceived : OutputDataReceived)?.Invoke(this, new DataReceivedEventArgs(line));
            }
            while (line != null);
        }
        public void BeginOutputReadLine() { StreamReader r = StandardOutput; _outputLines ??= Threading.Tasks.Task.Run(() => Lines(r, false)); }
        public void BeginErrorReadLine() { StreamReader r = StandardError; _errorLines ??= Threading.Tasks.Task.Run(() => Lines(r, true)); }
        public void CancelOutputRead() { }
        public void CancelErrorRead() { }

        public override string ToString() => _own || _h != 0 ? "System.Diagnostics.Process (" + ProcessName + ")" : "System.Diagnostics.Process";
    }
}

namespace System.Diagnostics.Tracing
{
    /// <summary>What a program counts for a listener. Nobody listens here, so
    /// nothing is asked for and nothing is told.</summary>
    public abstract class DiagnosticCounter : IDisposable
    {
        internal DiagnosticCounter(string name, EventSource eventSource)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            EventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
        }

        public string Name { get; }
        public EventSource EventSource { get; }
        public string DisplayName { get; set; } = "";
        public string DisplayUnits { get; set; } = "";
        public void AddMetadata(string key, string value) { }
        public void Dispose() { }
    }

    public class PollingCounter : DiagnosticCounter
    {
        public PollingCounter(string name, EventSource eventSource, Func<double> metricProvider) : base(name, eventSource) { if (metricProvider == null) throw new ArgumentNullException(nameof(metricProvider)); }
        public override string ToString() => "PollingCounter '" + Name + "' Count 1";
    }

    public class IncrementingPollingCounter : DiagnosticCounter
    {
        public IncrementingPollingCounter(string name, EventSource eventSource, Func<double> totalValueProvider) : base(name, eventSource) { if (totalValueProvider == null) throw new ArgumentNullException(nameof(totalValueProvider)); }
        public TimeSpan DisplayRateTimeScale { get; set; }
        public override string ToString() => "IncrementingPollingCounter '" + Name + "'";
    }

    public class EventCounter : DiagnosticCounter
    {
        public EventCounter(string name, EventSource eventSource) : base(name, eventSource) { }
        public void WriteMetric(float value) { }
        public void WriteMetric(double value) { }
    }

    public class IncrementingEventCounter : DiagnosticCounter
    {
        public IncrementingEventCounter(string name, EventSource eventSource) : base(name, eventSource) { }
        public TimeSpan DisplayRateTimeScale { get; set; }
        public void Increment(double increment = 1) { }
    }
}

namespace System.Runtime.InteropServices
{
    public sealed class PosixSignalContext
    {
        public PosixSignalContext(PosixSignal signal) { Signal = signal; }
        public PosixSignal Signal { get; }
        public bool Cancel { get; set; }
    }

    /// <summary>Signals of the terminal: Ctrl+C, Ctrl+Break, a request to end and
    /// a new size. A thread waits for them while somebody is registered; the
    /// others have no source, and their handlers are kept and never called.</summary>
    public sealed class PosixSignalRegistration : IDisposable
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] static extern bool Catch(bool on);
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)] static extern int Wait(int millis);

        static readonly System.Collections.Generic.List<PosixSignalRegistration> s_all = new System.Collections.Generic.List<PosixSignalRegistration>();
        static bool s_waits;

        readonly PosixSignal _signal;
        readonly Action<PosixSignalContext> _handler;

        PosixSignalRegistration(PosixSignal signal, Action<PosixSignalContext> handler) { _signal = signal; _handler = handler; }

        public static PosixSignalRegistration Create(PosixSignal signal, Action<PosixSignalContext> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var made = new PosixSignalRegistration(signal, handler);
            if (signal is not (PosixSignal.SIGINT or PosixSignal.SIGQUIT or PosixSignal.SIGTERM or PosixSignal.SIGWINCH)) return made;
            lock (s_all)
            {
                s_all.Add(made);
                if (!s_waits && Catch(true))
                {
                    s_waits = true;
                    new System.Threading.Thread(Watch) { IsBackground = true, Name = ".NET SigHandler" }.Start();
                }
            }
            return made;
        }

        public void Dispose()
        {
            lock (s_all) s_all.Remove(this);
        }

        static void Watch()
        {
            while (true)
            {
                int came = Wait(250);
                PosixSignalRegistration[] asked;
                lock (s_all)
                {
                    if (s_all.Count == 0)
                    {
                        // The system looks after them again.
                        s_waits = false;
                        Catch(false);
                        return;
                    }
                    asked = s_all.ToArray();
                }
                if (came is < 1 or > 4) continue;
                PosixSignal signal = came switch { 1 => PosixSignal.SIGINT, 2 => PosixSignal.SIGQUIT, 3 => PosixSignal.SIGTERM, _ => PosixSignal.SIGWINCH };
                var context = new PosixSignalContext(signal);
                foreach (var one in asked) if (one._signal == signal) one._handler(context);
                if (!context.Cancel && came != 4) Environment.Exit(came switch { 1 => 130, 2 => 131, _ => 143 });
            }
        }
    }
}

namespace System.Reflection.Metadata
{
    /// <summary>Code of a running program does not change here.</summary>
    public static class MetadataUpdater
    {
        public static bool IsSupported => false;
        public static void ApplyUpdate(Assembly assembly, ReadOnlySpan<byte> metadataDelta, ReadOnlySpan<byte> ilDelta, ReadOnlySpan<byte> pdbDelta) =>
            throw new InvalidOperationException("The assembly can not be edited or changed.");
    }
}
