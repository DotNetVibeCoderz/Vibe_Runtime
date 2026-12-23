using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace System.Runtime.InteropServices
{
    public class ExternalException : SystemException
    {
        const int Fail = unchecked((int)0x80004005);
        public ExternalException() : this("External component has thrown an exception.") { }
        public ExternalException(string message) : base(message) { HResult = Fail; }
        public ExternalException(string message, Exception inner) : base(message, inner) { HResult = Fail; }
        public ExternalException(string message, int errorCode) : base(message) { HResult = errorCode; }
        protected ExternalException(SerializationInfo info, StreamingContext context) : base(info, context) { }
        public virtual int ErrorCode => HResult;
        public override string ToString() => GetType() + " (0x" + HResult.ToString("X8") + ")" + (string.IsNullOrEmpty(Message) ? "" : ": " + Message) + (InnerException == null ? "" : Environment.NewLine + " ---> " + InnerException) + (StackTrace == null ? "" : Environment.NewLine + StackTrace);
    }

    public class COMException : ExternalException
    {
        public COMException() : base("Error HRESULT E_FAIL has been returned from a call to a COM component.") { }
        public COMException(string message) : base(message) { }
        public COMException(string message, Exception inner) : base(message, inner) { }
        public COMException(string message, int errorCode) : base(message, errorCode) { }
        protected COMException(SerializationInfo info, StreamingContext context) : base(info, context) { }
    }

    /// <summary>There is no COM here: no object is one, and none can be made one.</summary>
    public abstract class ComWrappers
    {
        public struct ComInterfaceEntry { public Guid IID; public IntPtr Vtable; }
        public struct ComInterfaceDispatch { public IntPtr Vtable; }

        public static bool TryGetComInstance(object obj, out IntPtr unknown) { unknown = default; return false; }
        public static bool TryGetObject(IntPtr unknown, out object obj) { obj = null; return false; }
        public static void RegisterForMarshalling(ComWrappers instance) => throw None();
        public static void RegisterForTrackerSupport(ComWrappers instance) => throw None();
        public IntPtr GetOrCreateComInterfaceForObject(object instance, CreateComInterfaceFlags flags) => throw None();
        public object GetOrCreateObjectForComInstance(IntPtr externalComObject, CreateObjectFlags flags) => throw None();
        protected abstract unsafe ComInterfaceEntry* ComputeVtables(object obj, CreateComInterfaceFlags flags, out int count);
        protected abstract object CreateObject(IntPtr externalComObject, CreateObjectFlags flags);
        protected abstract void ReleaseObjects(System.Collections.IEnumerable objects);
        static PlatformNotSupportedException None() => new PlatformNotSupportedException("COM is not supported on this platform.");
    }

    public readonly struct HandleRef
    {
        public HandleRef(object wrapper, IntPtr handle) { Wrapper = wrapper; Handle = handle; }
        public object Wrapper { get; }
        public IntPtr Handle { get; }
        public static explicit operator IntPtr(HandleRef value) => value.Handle;
        public static IntPtr ToIntPtr(HandleRef value) => value.Handle;
    }

    public abstract class CriticalHandle : System.Runtime.ConstrainedExecution.CriticalFinalizerObject, IDisposable
    {
        protected IntPtr handle;
        protected CriticalHandle(IntPtr invalidHandleValue) { handle = invalidHandleValue; }
        public bool IsClosed { get; private set; }
        public abstract bool IsInvalid { get; }
        protected void SetHandle(IntPtr handle) { this.handle = handle; }
        public void SetHandleAsInvalid() { IsClosed = true; }
        public void Close() => Dispose(true);
        public void Dispose() => Dispose(true);
        protected virtual void Dispose(bool disposing)
        {
            if (IsClosed) return;
            IsClosed = true;
            if (!IsInvalid) ReleaseHandle();
        }
        protected abstract bool ReleaseHandle();
    }

    public abstract unsafe class SafeBuffer : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
    {
        ulong length;
        protected SafeBuffer(bool ownsHandle) : base(ownsHandle) { }
        public ulong ByteLength => length;
        public void Initialize(ulong numBytes) { length = numBytes; }
        public void Initialize(uint numElements, uint sizeOfEachElement) { length = (ulong)numElements * sizeOfEachElement; }
        public void Initialize<T>(uint numElements) where T : struct { length = (ulong)numElements * (uint)Marshal.SizeOf<T>(); }
        public void AcquirePointer(ref byte* pointer) { pointer = (byte*)handle; }
        public void ReleasePointer() { }

        byte* At(ulong offset, int size)
        {
            if (offset + (ulong)size > length) throw new ArgumentException("The number of bytes requested does not fit into the buffer.");
            return (byte*)handle + offset;
        }

        public T Read<T>(ulong byteOffset) where T : struct => System.Runtime.CompilerServices.Unsafe.ReadUnaligned<T>(At(byteOffset, Marshal.SizeOf<T>()));
        public void Write<T>(ulong byteOffset, T value) where T : struct => System.Runtime.CompilerServices.Unsafe.WriteUnaligned(At(byteOffset, Marshal.SizeOf<T>()), value);
        public void ReadArray<T>(ulong byteOffset, T[] array, int index, int count) where T : struct { for (int i = 0, n = Marshal.SizeOf<T>(); i < count; i++) array[index + i] = Read<T>(byteOffset + (ulong)(i * n)); }
        public void WriteArray<T>(ulong byteOffset, T[] array, int index, int count) where T : struct { for (int i = 0, n = Marshal.SizeOf<T>(); i < count; i++) Write(byteOffset + (ulong)(i * n), array[index + i]); }
    }

    public static unsafe class NativeMemory
    {
        public static void* Alloc(nuint byteCount) => (void*)Marshal.AllocHGlobal((nint)Math.Max(byteCount, 1));
        public static void* Alloc(nuint elementCount, nuint elementSize) => Alloc(checked(elementCount * elementSize));
        public static void* AllocZeroed(nuint byteCount) { void* p = Alloc(byteCount); Clear(p, byteCount); return p; }
        public static void* AllocZeroed(nuint elementCount, nuint elementSize) => AllocZeroed(checked(elementCount * elementSize));
        public static void* Realloc(void* ptr, nuint byteCount) => ptr == null ? Alloc(byteCount) : (void*)Marshal.ReAllocHGlobal((nint)ptr, (nint)byteCount);
        public static void Free(void* ptr) { if (ptr != null) Marshal.FreeHGlobal((nint)ptr); }
        public static void* AlignedAlloc(nuint byteCount, nuint alignment) => Alloc(byteCount);
        public static void* AlignedRealloc(void* ptr, nuint byteCount, nuint alignment) => Realloc(ptr, byteCount);
        public static void AlignedFree(void* ptr) => Free(ptr);
        public static void Clear(void* ptr, nuint byteCount) => Fill(ptr, byteCount, 0);
        public static void Fill(void* ptr, nuint byteCount, byte value) => System.Runtime.CompilerServices.Unsafe.InitBlock(ptr, value, (uint)byteCount);
        public static void Copy(void* source, void* destination, nuint byteCount) => System.Runtime.CompilerServices.Unsafe.CopyBlock(destination, source, (uint)byteCount);
    }

    public interface ICustomMarshaler
    {
        object MarshalNativeToManaged(IntPtr pNativeData);
        IntPtr MarshalManagedToNative(object ManagedObj);
        void CleanUpNativeData(IntPtr pNativeData);
        void CleanUpManagedData(object ManagedObj);
        int GetNativeDataSize();
    }

    public interface ICustomAdapter { object GetUnderlyingObject(); }
    public interface ICustomFactory { MarshalByRefObject CreateInstance(Type serverType); }
}

namespace Microsoft.Win32.SafeHandles
{
    public abstract class SafeHandleZeroOrMinusOneIsInvalid : SafeHandle
    {
        protected SafeHandleZeroOrMinusOneIsInvalid(bool ownsHandle) : base(IntPtr.Zero, ownsHandle) { }
        public override bool IsInvalid => handle == IntPtr.Zero || handle == new IntPtr(-1);
    }

    public abstract class SafeHandleMinusOneIsInvalid : SafeHandle
    {
        protected SafeHandleMinusOneIsInvalid(bool ownsHandle) : base(new IntPtr(-1), ownsHandle) { }
        public override bool IsInvalid => handle == new IntPtr(-1);
    }

    public abstract class CriticalHandleZeroOrMinusOneIsInvalid : CriticalHandle
    {
        protected CriticalHandleZeroOrMinusOneIsInvalid() : base(IntPtr.Zero) { }
        public override bool IsInvalid => handle == IntPtr.Zero || handle == new IntPtr(-1);
    }

    public abstract class CriticalHandleMinusOneIsInvalid : CriticalHandle
    {
        protected CriticalHandleMinusOneIsInvalid() : base(new IntPtr(-1)) { }
        public override bool IsInvalid => handle == new IntPtr(-1);
    }
}

namespace System.ComponentModel
{
    public class Win32Exception : ExternalException
    {
        public Win32Exception() : this(Marshal.GetLastPInvokeError()) { }
        public Win32Exception(int error) : this(error, "Unknown error (0x" + error.ToString("x") + ")") { }
        public Win32Exception(int error, string message) : base(message) { NativeErrorCode = error; }
        public Win32Exception(string message) : this(Marshal.GetLastPInvokeError(), message) { }
        public Win32Exception(string message, Exception innerException) : base(message, innerException) { NativeErrorCode = Marshal.GetLastPInvokeError(); }
        protected Win32Exception(SerializationInfo info, StreamingContext context) : base(info, context) { }
        public int NativeErrorCode { get; }
        public override string ToString() => NativeErrorCode == 0 ? base.ToString() : GetType() + " (" + NativeErrorCode + "): " + Message + (StackTrace == null ? "" : Environment.NewLine + StackTrace);
    }
}

namespace System.Security
{
    /// <summary>The text, in memory as any other: .NET encrypts it on Windows only.</summary>
    public sealed class SecureString : IDisposable
    {
        List<char> held = new();
        bool fixedNow;

        public SecureString() { }
        public unsafe SecureString(char* value, int length) { if (value == null) throw new ArgumentNullException(nameof(value)); for (int i = 0; i < length; i++) held.Add(value[i]); }

        List<char> Open(bool change)
        {
            ObjectDisposedException.ThrowIf(held == null, this);
            if (change && fixedNow) throw new InvalidOperationException("Instance is read-only.");
            return held;
        }

        internal string Text => new string(Open(false).ToArray());
        public int Length => Open(false).Count;
        public void AppendChar(char c) => Open(true).Add(c);
        public void InsertAt(int index, char c) => Open(true).Insert(index, c);
        public void RemoveAt(int index) => Open(true).RemoveAt(index);
        public void SetAt(int index, char c) => Open(true)[index] = c;
        public void Clear() => Open(true).Clear();
        public SecureString Copy() { var n = new SecureString(); n.held.AddRange(Open(false)); return n; }
        public void MakeReadOnly() { Open(false); fixedNow = true; }
        public bool IsReadOnly() { Open(false); return fixedNow; }
        public void Dispose() { if (held == null) return; for (int i = 0; i < held.Count; i++) held[i] = '\0'; held = null; }
    }
}

namespace System.Reflection
{
    public sealed class ReflectionTypeLoadException : SystemException
    {
        public ReflectionTypeLoadException(Type[] classes, Exception[] exceptions) : this(classes, exceptions, "Unable to load one or more of the requested types.") { }
        public ReflectionTypeLoadException(Type[] classes, Exception[] exceptions, string message) : base(message) { Types = classes ?? Type.EmptyTypes; LoaderExceptions = exceptions ?? Array.Empty<Exception>(); }
        public Type[] Types { get; }
        public Exception[] LoaderExceptions { get; }
        public override string Message => base.Message + string.Concat(Array.ConvertAll(LoaderExceptions, e => e == null ? "" : Environment.NewLine + e.Message));
    }

    public class ManifestResourceInfo
    {
        public ManifestResourceInfo(Assembly containingAssembly, string containingFileName, ResourceLocation resourceLocation) { ReferencedAssembly = containingAssembly; FileName = containingFileName; ResourceLocation = resourceLocation; }
        public virtual Assembly ReferencedAssembly { get; }
        public virtual string FileName { get; }
        public virtual ResourceLocation ResourceLocation { get; }
    }

    public class LocalVariableInfo
    {
        protected LocalVariableInfo() { }
        public virtual Type LocalType => null;
        public virtual int LocalIndex => 0;
        public virtual bool IsPinned => false;
        public override string ToString() => LocalType + " (" + LocalIndex + ")" + (IsPinned ? " (pinned)" : "");
    }

    public interface IReflectableType { TypeInfo GetTypeInfo(); }
}

namespace System.Resources
{
    public interface IResourceReader : System.Collections.IEnumerable, IDisposable { void Close(); new System.Collections.IDictionaryEnumerator GetEnumerator(); }
    public interface IResourceWriter : IDisposable
    {
        void AddResource(string name, string value);
        void AddResource(string name, object value);
        void AddResource(string name, byte[] value);
        void Close();
        void Generate();
    }
}

namespace System
{
    public abstract class ContextBoundObject : MarshalByRefObject { protected ContextBoundObject() { } }
}

namespace System.Runtime.CompilerServices
{
    public sealed class RuntimeWrappedException : Exception
    {
        public RuntimeWrappedException(object thrownObject) : base("An object that does not derive from System.Exception has been wrapped in a RuntimeWrappedException.") { WrappedException = thrownObject; }
        public object WrappedException { get; }
    }
}

namespace System.Threading
{
    public sealed class ThreadAbortException : SystemException { internal ThreadAbortException() { } public object ExceptionState => null; }
    public sealed class ThreadStartException : SystemException { internal ThreadStartException() { } }
}

namespace System.Threading.Tasks
{
    public class TaskSchedulerException : Exception
    {
        public TaskSchedulerException() : base("An exception was thrown by a TaskScheduler.") { }
        public TaskSchedulerException(string message) : base(message) { }
        public TaskSchedulerException(Exception innerException) : base("An exception was thrown by a TaskScheduler.", innerException) { }
        public TaskSchedulerException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>A stream's last answer, kept: most reads give the same number.</summary>
    struct CachedCompletedInt32Task
    {
        Task<int> last;
        public Task<int> GetTask(int result) => last is { } t && t.Result == result ? t : last = Task.FromResult(result);
    }
}
