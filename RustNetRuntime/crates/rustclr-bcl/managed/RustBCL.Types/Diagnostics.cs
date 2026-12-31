using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace System.Diagnostics
{
    public class StackFrame
    {
        public const int OFFSET_UNKNOWN = -1;
        readonly MethodBase method;
        readonly int offset = OFFSET_UNKNOWN, line;
        readonly string file;

        internal StackFrame(object method, object offset, object file, object line, bool info)
        {
            this.method = (MethodBase)method;
            this.offset = (int)offset;
            if (!info) return;
            this.file = (string)file;
            this.line = (int)line;
        }

        StackFrame(StackFrame other)
        {
            if (other == null) return;
            method = other.method;
            offset = other.offset;
            file = other.file;
            line = other.line;
        }

        [MethodImpl((short)8)] public StackFrame() : this(StackTrace.Now(1, false)) { }
        [MethodImpl((short)8)] public StackFrame(bool needFileInfo) : this(StackTrace.Now(1, needFileInfo)) { }
        [MethodImpl((short)8)] public StackFrame(int skipFrames) : this(StackTrace.Now(1 + skipFrames, false)) { }
        [MethodImpl((short)8)] public StackFrame(int skipFrames, bool needFileInfo) : this(StackTrace.Now(1 + skipFrames, needFileInfo)) { }
        public StackFrame(string fileName, int lineNumber) { file = fileName; line = lineNumber; }
        public StackFrame(string fileName, int lineNumber, int colNumber) { file = fileName; line = lineNumber; Column = colNumber; }

        int Column { get; }
        public virtual MethodBase GetMethod() => method;
        public virtual int GetNativeOffset() => offset;
        public virtual int GetILOffset() => offset;
        public virtual string GetFileName() => file;
        public virtual int GetFileLineNumber() => line;
        public virtual int GetFileColumnNumber() => Column;
        public override string ToString() => (method?.Name ?? "<null>") + " at offset " + offset + " in file:line:column " + (file ?? "<filename unknown>") + ":" + line + ":" + Column + Environment.NewLine;
    }

    public static class StackFrameExtensions
    {
        public static bool HasNativeImage(this StackFrame stackFrame) => false;
        public static bool HasMethod(this StackFrame stackFrame) => stackFrame.GetMethod() != null;
        public static bool HasILOffset(this StackFrame stackFrame) => stackFrame.GetILOffset() != StackFrame.OFFSET_UNKNOWN;
        public static bool HasSource(this StackFrame stackFrame) => stackFrame.GetFileName() != null;
        public static IntPtr GetNativeIP(this StackFrame stackFrame) => IntPtr.Zero;
        public static IntPtr GetNativeImageBase(this StackFrame stackFrame) => IntPtr.Zero;
    }

    public class StackTrace
    {
        public const int METHODS_TO_SKIP = 0;
        readonly StackFrame[] frames;

        /// <summary>What is running now, or the way an exception came: four entries for each step.</summary>
        static StackFrame[] Read(Exception e, int skip, bool info)
        {
            object[] steps = RustBCL.Further.Known.Steps(e);
            var all = new List<StackFrame>();
            for (int i = skip * 4; i + 3 < steps.Length; i += 4) if (steps[i] != null) all.Add(new StackFrame(steps[i], steps[i + 1], steps[i + 2], steps[i + 3], info));
            return all.ToArray();
        }

        // Read itself, and who asks for it, are on the stack too.
        [MethodImpl((short)8)]
        internal static StackFrame Now(int skip, bool info) { var all = Read(null, 2 + skip, info); return all.Length > 0 ? all[0] : null; }

        [MethodImpl((short)8)] public StackTrace() { frames = Read(null, 2, false); }
        [MethodImpl((short)8)] public StackTrace(bool fNeedFileInfo) { frames = Read(null, 2, fNeedFileInfo); }
        [MethodImpl((short)8)] public StackTrace(int skipFrames) { frames = Read(null, 2 + Checked(skipFrames), false); }
        [MethodImpl((short)8)] public StackTrace(int skipFrames, bool fNeedFileInfo) { frames = Read(null, 2 + Checked(skipFrames), fNeedFileInfo); }
        public StackTrace(Exception e) : this(e, 0, false) { }
        public StackTrace(Exception e, bool fNeedFileInfo) : this(e, 0, fNeedFileInfo) { }
        public StackTrace(Exception e, int skipFrames) : this(e, skipFrames, false) { }
        public StackTrace(Exception e, int skipFrames, bool fNeedFileInfo) { ArgumentNullException.ThrowIfNull(e); frames = Read(e, Checked(skipFrames), fNeedFileInfo); }
        public StackTrace(StackFrame frame) { frames = new[] { frame }; }
        public StackTrace(IEnumerable<StackFrame> frames) { ArgumentNullException.ThrowIfNull(frames); this.frames = new List<StackFrame>(frames).ToArray(); }

        static int Checked(int skip) => skip >= 0 ? skip : throw new ArgumentOutOfRangeException("skipFrames", "Non-negative number required.");

        public virtual int FrameCount => frames.Length;
        public virtual StackFrame GetFrame(int index) => (uint)index < (uint)frames.Length ? frames[index] : null;
        public virtual StackFrame[] GetFrames() => (StackFrame[])frames.Clone();

        public override string ToString()
        {
            var sb = new StringBuilder();
            foreach (var f in frames)
            {
                var m = f.GetMethod();
                if (m == null) continue;
                sb.Append("   at ").Append(m.DeclaringType?.FullName?.Replace('+', '.')).Append('.').Append(m.Name);
                if (m is MethodInfo { IsGenericMethod: true } g) sb.Append('[').AppendJoin(",", Array.ConvertAll(g.GetGenericArguments(), t => t.Name)).Append(']');
                sb.Append('(').AppendJoin(", ", Array.ConvertAll(m.GetParameters(), p => p.ParameterType.Name + " " + p.Name)).Append(')');
                if (f.GetFileName() != null) sb.Append(" in ").Append(f.GetFileName()).Append(":line ").Append(f.GetFileLineNumber());
                sb.Append(Environment.NewLine);
            }
            return sb.ToString();
        }
    }

    public static class Debugger
    {
        public static readonly string DefaultCategory;
        public static bool IsAttached => RustBCL.Further.Known.Debugged(false);
        [MethodImpl((short)8)] public static void Break() => RustBCL.Further.Known.Debugged(true);
        [MethodImpl((short)8)] public static void BreakForUserUnhandledException(Exception exception) => RustBCL.Further.Known.Debugged(true);
        public static bool Launch() => IsAttached;
        public static void NotifyOfCrossThreadDependency() { }
        public static bool IsLogging() => false;
        public static void Log(int level, string category, string message) { }
    }
}

namespace System
{
    public readonly struct GCGenerationInfo
    {
        internal GCGenerationInfo(long size) => SizeBeforeBytes = SizeAfterBytes = size;
        public long SizeBeforeBytes { get; }
        public long FragmentationBeforeBytes => 0;
        public long SizeAfterBytes { get; }
        public long FragmentationAfterBytes => 0;
    }

    /// <summary>One heap of one generation, which is the whole of it: `GenerationInfo[0]`.</summary>
    public readonly struct GCMemoryInfo
    {
        readonly long[] _said;
        internal GCMemoryInfo(long[] said) => _said = said;

        long At(int place) => _said == null ? 0 : _said[place];
        public long TotalAvailableMemoryBytes => At(0);
        public long HighMemoryLoadThresholdBytes => At(0) / 10 * 9;
        public long MemoryLoadBytes => At(1) < 0 ? At(2) : At(0) - At(1);
        public long HeapSizeBytes => At(2);
        public long TotalCommittedBytes => At(2);
        public long Index => At(3);
        public long FragmentedBytes => 0;
        public int Generation => 0;
        public bool Compacted => false;
        public bool Concurrent => false;
        public long FinalizationPendingCount => 0;
        public long PinnedObjectsCount => 0;
        public long PromotedBytes => At(2);
        public double PauseTimePercentage => 0;
        public ReadOnlySpan<TimeSpan> PauseDurations => new TimeSpan[2];
        public ReadOnlySpan<GCGenerationInfo> GenerationInfo => new GCGenerationInfo[] { new GCGenerationInfo(At(2)), default, default, default, default };
    }
}

namespace RustBCL.Further
{
    static class System_GC
    {
        public static GCMemoryInfo GetGCMemoryInfo() => new GCMemoryInfo(Known.Memory());

        public static GCMemoryInfo GetGCMemoryInfo(GCKind kind)
        {
            if ((uint)kind > (uint)GCKind.Background) throw new ArgumentOutOfRangeException(nameof(kind), "Value must be between 0 and 3.");
            return GetGCMemoryInfo();
        }
    }
}

namespace System.Runtime
{
    public static class GCSettings
    {
        static GCLatencyMode mode = GCLatencyMode.Interactive;
        public static GCLatencyMode LatencyMode
        {
            get => mode;
            set { if ((uint)value > (uint)GCLatencyMode.SustainedLowLatency || value == GCLatencyMode.NoGCRegion) throw new ArgumentOutOfRangeException(nameof(value)); mode = value; }
        }
        public static GCLargeObjectHeapCompactionMode LargeObjectHeapCompactionMode { get; set; } = GCLargeObjectHeapCompactionMode.Default;
        public static bool IsServerGC => false;
    }
}

namespace System.Runtime.Loader
{
    /// <summary>There is one place assemblies are loaded into, whatever context asks.</summary>
    public class AssemblyLoadContext
    {
        static readonly AssemblyLoadContext main = new AssemblyLoadContext("Default", false);
        readonly List<Assembly> own = new();

        protected AssemblyLoadContext() : this(null, false) { }
        protected AssemblyLoadContext(bool isCollectible) : this(null, isCollectible) { }
        public AssemblyLoadContext(string name, bool isCollectible = false) { Name = name; IsCollectible = isCollectible; }

        public static AssemblyLoadContext Default => main;
        public static AssemblyLoadContext CurrentContextualReflectionContext => null;
        public static IEnumerable<AssemblyLoadContext> All => new[] { main };
        public string Name { get; }
        public bool IsCollectible { get; }
        public IEnumerable<Assembly> Assemblies => this == main ? AppDomain.CurrentDomain.GetAssemblies() : own;

#pragma warning disable CS0067
        public event Func<AssemblyLoadContext, AssemblyName, Assembly> Resolving;
        public event Func<Assembly, string, IntPtr> ResolvingUnmanagedDll;
        public event Action<AssemblyLoadContext> Unloading;
#pragma warning restore CS0067

        public static AssemblyLoadContext GetLoadContext(Assembly assembly) { ArgumentNullException.ThrowIfNull(assembly); return main; }
        public static AssemblyName GetAssemblyName(string assemblyPath) => AssemblyName.GetAssemblyName(assemblyPath);

        Assembly Keep(Assembly a) { if (this != main && a != null && !own.Contains(a)) own.Add(a); return a; }
        protected virtual Assembly Load(AssemblyName assemblyName) => null;
        protected virtual IntPtr LoadUnmanagedDll(string unmanagedDllName) => IntPtr.Zero;
        protected IntPtr LoadUnmanagedDllFromPath(string unmanagedDllPath) => throw new DllNotFoundException(unmanagedDllPath);

        public Assembly LoadFromAssemblyName(AssemblyName assemblyName)
        {
            ArgumentNullException.ThrowIfNull(assemblyName);
            if (Load(assemblyName) is { } found) return Keep(found);
            try { return Assembly.Load(assemblyName); }
            catch (Exception) when (Resolving != null)
            {
                foreach (Func<AssemblyLoadContext, AssemblyName, Assembly> ask in Resolving.GetInvocationList()) if (ask(this, assemblyName) is { } a) return Keep(a);
                throw;
            }
        }

        public Assembly LoadFromAssemblyPath(string assemblyPath) => Keep(Assembly.LoadFrom(assemblyPath));
        public Assembly LoadFromNativeImagePath(string nativeImagePath, string assemblyPath) => LoadFromAssemblyPath(assemblyPath);
        public Assembly LoadFromStream(System.IO.Stream assembly) => LoadFromStream(assembly, null);

        public Assembly LoadFromStream(System.IO.Stream assembly, System.IO.Stream assemblySymbols)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            var held = new System.IO.MemoryStream();
            assembly.CopyTo(held);
            return Keep(Assembly.Load(held.ToArray()));
        }

        public void Unload()
        {
            if (!IsCollectible) throw new InvalidOperationException("Cannot unload non-collectible AssemblyLoadContext.");
            Unloading?.Invoke(this);
        }

        public ContextualReflectionScope EnterContextualReflection() => default;
        public static ContextualReflectionScope EnterContextualReflection(Assembly activating) => default;
        public struct ContextualReflectionScope : IDisposable { public void Dispose() { } }
        public override string ToString() => "\"" + Name + "\" " + GetType() + " #0";
    }
}
