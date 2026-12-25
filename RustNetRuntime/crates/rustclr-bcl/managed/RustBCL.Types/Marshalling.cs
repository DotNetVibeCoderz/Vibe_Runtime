using System.Runtime.CompilerServices;

// What the code that `[LibraryImport]` generates calls.
namespace System.Runtime.InteropServices.Marshalling
{
    public enum MarshalMode
    {
        Default = 0, ManagedToUnmanagedIn, ManagedToUnmanagedRef, ManagedToUnmanagedOut,
        UnmanagedToManagedIn, UnmanagedToManagedRef, UnmanagedToManagedOut, ElementIn, ElementRef, ElementOut,
    }

    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, AllowMultiple = true)]
    public sealed class CustomMarshallerAttribute : Attribute
    {
        public CustomMarshallerAttribute(Type managedType, MarshalMode marshalMode, Type marshallerType) { ManagedType = managedType; MarshalMode = marshalMode; MarshallerType = marshallerType; }
        public Type ManagedType { get; }
        public MarshalMode MarshalMode { get; }
        public Type MarshallerType { get; }
        public struct GenericPlaceholder { }
    }

    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class)]
    public sealed class ContiguousCollectionMarshallerAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class | AttributeTargets.Enum | AttributeTargets.Delegate)]
    public sealed class NativeMarshallingAttribute : Attribute
    {
        public NativeMarshallingAttribute(Type nativeType) { NativeType = nativeType; }
        public Type NativeType { get; }
    }

    [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = true)]
    public sealed class MarshalUsingAttribute : Attribute
    {
        public const string ReturnsCountValue = "return-value";
        public MarshalUsingAttribute() { CountElementName = ""; }
        public MarshalUsingAttribute(Type nativeType) : this() { NativeType = nativeType; }
        public Type NativeType { get; }
        public string CountElementName { get; set; }
        public int ConstantElementCount { get; set; }
        public int ElementIndirectionDepth { get; set; }
    }

    public static unsafe class Utf8StringMarshaller
    {
        public static byte* ConvertToUnmanaged(string managed) => (byte*)Marshal.StringToCoTaskMemUTF8(managed);
        public static string ConvertToManaged(byte* unmanaged) => Marshal.PtrToStringUTF8((IntPtr)unmanaged);
        public static void Free(byte* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);

        public ref struct ManagedToUnmanagedIn
        {
            byte* _text;
            public static int BufferSize => 256;
            public void FromManaged(string managed, Span<byte> buffer) { _text = ConvertToUnmanaged(managed); }
            public byte* ToUnmanaged() => _text;
            public void Free() { Utf8StringMarshaller.Free(_text); _text = null; }
        }
    }

    public static unsafe class AnsiStringMarshaller
    {
        public static byte* ConvertToUnmanaged(string managed) => (byte*)Marshal.StringToCoTaskMemAnsi(managed);
        public static string ConvertToManaged(byte* unmanaged) => Marshal.PtrToStringAnsi((IntPtr)unmanaged);
        public static void Free(byte* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);

        public ref struct ManagedToUnmanagedIn
        {
            byte* _text;
            public static int BufferSize => 256;
            public void FromManaged(string managed, Span<byte> buffer) { _text = ConvertToUnmanaged(managed); }
            public byte* ToUnmanaged() => _text;
            public void Free() { AnsiStringMarshaller.Free(_text); _text = null; }
        }
    }

    public static unsafe class Utf16StringMarshaller
    {
        public static ushort* ConvertToUnmanaged(string managed) => (ushort*)Marshal.StringToCoTaskMemUni(managed);
        public static string ConvertToManaged(ushort* unmanaged) => Marshal.PtrToStringUni((IntPtr)unmanaged);
        public static void Free(ushort* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);
        public static ref readonly char GetPinnableReference(string str) => ref str == null ? ref Unsafe.NullRef<char>() : ref str.GetPinnableReference();
    }

    /// <summary>Elements of an array, as they are or each marshalled by the generated code.</summary>
    public static unsafe class ArrayMarshaller<T, TUnmanagedElement> where TUnmanagedElement : unmanaged
    {
        public static TUnmanagedElement* AllocateContainerForUnmanagedElements(T[] managed, out int numElements)
        {
            numElements = managed == null ? 0 : managed.Length;
            return managed == null ? null : (TUnmanagedElement*)Marshal.AllocCoTaskMem(Math.Max(checked(sizeof(TUnmanagedElement) * numElements), 1));
        }

        public static ReadOnlySpan<T> GetManagedValuesSource(T[] managed) => managed;
        public static Span<TUnmanagedElement> GetUnmanagedValuesDestination(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new Span<TUnmanagedElement>(unmanaged, numElements);
        public static T[] AllocateContainerForManagedElements(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? null : new T[numElements];
        public static Span<T> GetManagedValuesDestination(T[] managed) => managed;
        public static ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(TUnmanagedElement* unmanagedValue, int numElements) => unmanagedValue == null ? default : new ReadOnlySpan<TUnmanagedElement>(unmanagedValue, numElements);
        public static void Free(TUnmanagedElement* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);

        public ref struct ManagedToUnmanagedIn
        {
            T[] _managed;
            TUnmanagedElement* _elements;
            int _count;
            public static int BufferSize { get { return 512 / sizeof(TUnmanagedElement); } }
            public void FromManaged(T[] array, Span<TUnmanagedElement> buffer) { _managed = array; _elements = AllocateContainerForUnmanagedElements(array, out _count); }
            public ReadOnlySpan<T> GetManagedValuesSource() => _managed;
            public Span<TUnmanagedElement> GetUnmanagedValuesDestination() => ArrayMarshaller<T, TUnmanagedElement>.GetUnmanagedValuesDestination(_elements, _count);
            public ref TUnmanagedElement GetPinnableReference() => ref Unsafe.AsRef<TUnmanagedElement>(_elements);
            public TUnmanagedElement* ToUnmanaged() => _elements;
            public void Free() { ArrayMarshaller<T, TUnmanagedElement>.Free(_elements); _elements = null; }
            public static ref T GetPinnableReference(T[] array) => ref array == null ? ref Unsafe.NullRef<T>() : ref MemoryMarshal.GetArrayDataReference(array);
        }
    }

    public static unsafe class PointerArrayMarshaller<T, TUnmanagedElement> where T : unmanaged where TUnmanagedElement : unmanaged
    {
        public static TUnmanagedElement* AllocateContainerForUnmanagedElements(T*[] managed, out int numElements)
        {
            numElements = managed == null ? 0 : managed.Length;
            return managed == null ? null : (TUnmanagedElement*)Marshal.AllocCoTaskMem(Math.Max(checked(sizeof(TUnmanagedElement) * numElements), 1));
        }

        public static ReadOnlySpan<IntPtr> GetManagedValuesSource(T*[] managed) => Unsafe.As<IntPtr[]>(managed);
        public static Span<TUnmanagedElement> GetUnmanagedValuesDestination(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new Span<TUnmanagedElement>(unmanaged, numElements);
        public static T*[] AllocateContainerForManagedElements(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? null : new T*[numElements];
        public static Span<IntPtr> GetManagedValuesDestination(T*[] managed) => Unsafe.As<IntPtr[]>(managed);
        public static ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(TUnmanagedElement* unmanagedValue, int numElements) => unmanagedValue == null ? default : new ReadOnlySpan<TUnmanagedElement>(unmanagedValue, numElements);
        public static void Free(TUnmanagedElement* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);
    }

    public static unsafe class SpanMarshaller<T, TUnmanagedElement> where TUnmanagedElement : unmanaged
    {
        public static TUnmanagedElement* AllocateContainerForUnmanagedElements(Span<T> managed, out int numElements)
        {
            numElements = managed.Length;
            return managed.Length == 0 && Unsafe.IsNullRef(ref MemoryMarshal.GetReference(managed)) ? null : (TUnmanagedElement*)Marshal.AllocCoTaskMem(Math.Max(checked(sizeof(TUnmanagedElement) * numElements), 1));
        }

        public static ReadOnlySpan<T> GetManagedValuesSource(Span<T> managed) => managed;
        public static Span<TUnmanagedElement> GetUnmanagedValuesDestination(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new Span<TUnmanagedElement>(unmanaged, numElements);
        public static Span<T> AllocateContainerForManagedElements(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new T[numElements];
        public static Span<T> GetManagedValuesDestination(Span<T> managed) => managed;
        public static ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new ReadOnlySpan<TUnmanagedElement>(unmanaged, numElements);
        public static void Free(TUnmanagedElement* unmanaged) => Marshal.FreeCoTaskMem((IntPtr)unmanaged);

        public ref struct ManagedToUnmanagedIn
        {
            Span<T> _managed;
            TUnmanagedElement* _elements;
            int _count;
            public static int BufferSize { get { return 512 / sizeof(TUnmanagedElement); } }
            public void FromManaged(Span<T> managed, Span<TUnmanagedElement> buffer) { _managed = managed; _elements = AllocateContainerForUnmanagedElements(managed, out _count); }
            public ReadOnlySpan<T> GetManagedValuesSource() => _managed;
            public Span<TUnmanagedElement> GetUnmanagedValuesDestination() => SpanMarshaller<T, TUnmanagedElement>.GetUnmanagedValuesDestination(_elements, _count);
            public ref TUnmanagedElement GetPinnableReference() => ref Unsafe.AsRef<TUnmanagedElement>(_elements);
            public TUnmanagedElement* ToUnmanaged() => _elements;
            public void Free() { SpanMarshaller<T, TUnmanagedElement>.Free(_elements); _elements = null; }
            public static ref T GetPinnableReference(Span<T> managed) => ref MemoryMarshal.GetReference(managed);
        }
    }

    public static unsafe class ReadOnlySpanMarshaller<T, TUnmanagedElement> where TUnmanagedElement : unmanaged
    {
        public static class UnmanagedToManagedOut
        {
            public static TUnmanagedElement* AllocateContainerForUnmanagedElements(ReadOnlySpan<T> managed, out int numElements)
            {
                numElements = managed.Length;
                return managed.Length == 0 && Unsafe.IsNullRef(ref MemoryMarshal.GetReference(managed)) ? null : (TUnmanagedElement*)Marshal.AllocCoTaskMem(Math.Max(checked(sizeof(TUnmanagedElement) * numElements), 1));
            }

            public static ReadOnlySpan<T> GetManagedValuesSource(ReadOnlySpan<T> managed) => managed;
            public static Span<TUnmanagedElement> GetUnmanagedValuesDestination(TUnmanagedElement* unmanaged, int numElements) => unmanaged == null ? default : new Span<TUnmanagedElement>(unmanaged, numElements);
        }

        public ref struct ManagedToUnmanagedIn
        {
            ReadOnlySpan<T> _managed;
            TUnmanagedElement* _elements;
            int _count;
            public static int BufferSize { get { return 512 / sizeof(TUnmanagedElement); } }
            public void FromManaged(ReadOnlySpan<T> managed, Span<TUnmanagedElement> buffer) { _managed = managed; _elements = UnmanagedToManagedOut.AllocateContainerForUnmanagedElements(managed, out _count); }
            public ReadOnlySpan<T> GetManagedValuesSource() => _managed;
            public Span<TUnmanagedElement> GetUnmanagedValuesDestination() => UnmanagedToManagedOut.GetUnmanagedValuesDestination(_elements, _count);
            public ref TUnmanagedElement GetPinnableReference() => ref Unsafe.AsRef<TUnmanagedElement>(_elements);
            public TUnmanagedElement* ToUnmanaged() => _elements;
            public void Free() { Marshal.FreeCoTaskMem((IntPtr)_elements); _elements = null; }
            public static ref T GetPinnableReference(ReadOnlySpan<T> managed) => ref MemoryMarshal.GetReference(managed);
        }

        public ref struct ManagedToUnmanagedOut
        {
            TUnmanagedElement* _elements;
            T[] _managed;
            public void FromUnmanaged(TUnmanagedElement* unmanaged) { _elements = unmanaged; }
            public ReadOnlySpan<T> ToManaged() => _managed;
            public ReadOnlySpan<TUnmanagedElement> GetUnmanagedValuesSource(int numElements) => _elements == null ? default : new ReadOnlySpan<TUnmanagedElement>(_elements, numElements);
            public Span<T> GetManagedValuesDestination(int numElements) { _managed = _elements == null ? null : new T[numElements]; return _managed; }
            public void Free() => Marshal.FreeCoTaskMem((IntPtr)_elements);
        }
    }

    public static class SafeHandleMarshaller<T> where T : SafeHandle
    {
        public struct ManagedToUnmanagedIn
        {
            T _handle;
            bool _held;
            public void FromManaged(T handle) { _handle = handle; handle.DangerousAddRef(ref _held); }
            public IntPtr ToUnmanaged() => _handle.DangerousGetHandle();
            public void Free() { if (_held) _handle.DangerousRelease(); }
        }

        public struct ManagedToUnmanagedRef
        {
            T _handle, _new;
            bool _held;
            IntPtr _was;
            T _result;
            public ManagedToUnmanagedRef() { _new = Activator.CreateInstance<T>(); }
            public void FromManaged(T handle) { _handle = handle; handle.DangerousAddRef(ref _held); _was = handle.DangerousGetHandle(); }
            public IntPtr ToUnmanaged() => _was;
            public void FromUnmanaged(IntPtr value)
            {
                if (value == _was) { _result = _handle; return; }
                Marshal.InitHandle(_new, value);
                _result = _new;
            }
            public void OnInvoked() { }
            public T ToManagedFinally() => _result ?? _handle;
            public void Free() { if (_held) _handle.DangerousRelease(); }
        }

        public struct ManagedToUnmanagedOut
        {
            T _new;
            public ManagedToUnmanagedOut() { _new = Activator.CreateInstance<T>(); }
            public void FromUnmanaged(IntPtr value) { Marshal.InitHandle(_new, value); }
            public T ToManaged() => _new;
            public void Free() { }
        }
    }
}
