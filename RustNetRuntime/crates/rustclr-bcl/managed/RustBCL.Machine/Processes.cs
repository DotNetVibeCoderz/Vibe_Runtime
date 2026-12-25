// The process a program runs in, the signals sent to it, and what measures it.
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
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
                _environment = new Dictionary<string, string>();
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

    /// <summary>This process. The runtime has no hook to start another one:
    /// Start says so.</summary>
    public class Process : Component
    {
        static readonly DateTime s_started = DateTime.Now;
        readonly bool _own;

        public Process() { }
        Process(bool own) { _own = own; }

        public static Process GetCurrentProcess() => new(true);
        public static Process[] GetProcesses() => new[] { GetCurrentProcess() };
        public static Process[] GetProcessesByName(string processName) => string.Equals(processName, GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase) ? GetProcesses() : Array.Empty<Process>();
        public static Process GetProcessById(int processId) =>
            processId == Environment.ProcessId ? GetCurrentProcess() : throw new ArgumentException("Process with an Id of " + processId + " is not running.");

        void Need() { if (!_own) throw new InvalidOperationException("No process is associated with this object."); }

        public ProcessStartInfo StartInfo { get; set; } = new();
        public int Id { get { Need(); return Environment.ProcessId; } }
        public string ProcessName { get { Need(); return Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "dotnet"); } }
        public string MachineName => ".";
        public IntPtr Handle { get { Need(); return (IntPtr)Environment.ProcessId; } }
        public string MainWindowTitle => "";
        public IntPtr MainWindowHandle => IntPtr.Zero;
        public bool HasExited { get { Need(); return false; } }
        public int ExitCode => throw new InvalidOperationException("Process must exit before requested information can be determined.");
        public DateTime StartTime { get { Need(); return s_started; } }
        public TimeSpan TotalProcessorTime { get { Need(); return Environment.CpuUsage.TotalTime; } }
        public TimeSpan UserProcessorTime { get { Need(); return Environment.CpuUsage.UserTime; } }
        public TimeSpan PrivilegedProcessorTime { get { Need(); return Environment.CpuUsage.PrivilegedTime; } }
        public long WorkingSet64 { get { Need(); return Environment.WorkingSet; } }
        public long PeakWorkingSet64 => WorkingSet64;
        public long PrivateMemorySize64 => WorkingSet64;
        public long VirtualMemorySize64 => WorkingSet64;
        public long PagedMemorySize64 => 0;
        public int HandleCount => 0;
        public int BasePriority => 8;
        public ProcessPriorityClass PriorityClass { get => ProcessPriorityClass.Normal; set { } }
        public bool EnableRaisingEvents { get; set; }
        public bool Responding => true;
        public StreamReader StandardOutput => throw new InvalidOperationException("StandardOut has not been redirected or the process hasn't started yet.");
        public StreamReader StandardError => throw new InvalidOperationException("StandardError has not been redirected.");
        public StreamWriter StandardInput => throw new InvalidOperationException("StandardIn has not been redirected.");

        public event EventHandler Exited { add { } remove { } }
        public event DataReceivedEventHandler OutputDataReceived { add { } remove { } }
        public event DataReceivedEventHandler ErrorDataReceived { add { } remove { } }

        static Exception No() => new PlatformNotSupportedException("This runtime cannot start or stop another process.");
        public bool Start() => throw No();
        public static Process Start(ProcessStartInfo startInfo) => throw No();
        public static Process Start(string fileName) => throw No();
        public static Process Start(string fileName, string arguments) => throw No();
        public static Process Start(string fileName, IEnumerable<string> arguments) => throw No();
        public void Kill() { Need(); Environment.Exit(-1); }
        public void Kill(bool entireProcessTree) => Kill();
        public bool CloseMainWindow() => false;
        public void Close() => Dispose();
        public void Refresh() { }
        public void WaitForExit() => throw No();
        public bool WaitForExit(int milliseconds) => throw No();
        public bool WaitForExit(TimeSpan timeout) => throw No();
        public Threading.Tasks.Task WaitForExitAsync(CancellationToken cancellationToken = default) => throw No();
        public void BeginOutputReadLine() => throw No();
        public void BeginErrorReadLine() => throw No();
        public override string ToString() => _own ? "System.Diagnostics.Process (" + ProcessName + ")" : "System.Diagnostics.Process";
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
