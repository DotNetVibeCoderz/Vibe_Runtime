using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Conformance;

// Shapes an unmodified Avalonia 11 (the NuGet assemblies) needed that RustCLR
// got wrong. Each was a silent wrong answer, found running Avalonia on
// Buitenzorg OS. Expected values were produced by dotnet.
static partial class Program
{
    // An overload taking T beside one taking IList, in the assembly being
    // loaded (AvaloniaList<T>.Add -> NotifyAdd(T, int), not NotifyAdd(IList, int)).
    class AvOverloads<T>
    {
        public string Last = "";
        public void Add(T item) => N(item, 0);
        public void AddMany(IList l) => N(l, 0);
        void N(IList t, int i) => Last = "list";
        void N(T item, int i) => Last = "item";
    }

    // One generic interface implemented twice down a hierarchy, explicitly
    // (StyledElement: IValidator<ILogical>, Visual: IValidator<Visual>).
    interface IAvValidator<T> { string Validate(T item); }
    interface IAvLogical { }
    class AvLogical : IAvLogical, IAvValidator<IAvLogical> { string IAvValidator<IAvLogical>.Validate(IAvLogical item) => "logical"; }
    class AvVisual : AvLogical, IAvValidator<AvVisual> { string IAvValidator<AvVisual>.Validate(AvVisual item) => "visual"; }
    class AvList<T> { public IAvValidator<T>? Validator; public string Add(T item) => Validator!.Validate(item); }

    // Overrides of two overloads that differ only by a generic parameter vs a
    // generic struct of it (TypedBindingEntry: ConvertAndValidate(T) and
    // ConvertAndValidate(BindingValue<T>)).
    struct AvBox<T> { public T Value; }
    abstract class AvEntryBase<TValue, TSource>
    {
        public string FromPlain(TSource v) => Convert(v);
        public string FromBox(AvBox<TSource> v) => Convert(v);
        protected abstract string Convert(TSource value);
        protected abstract string Convert(AvBox<TSource> value);
    }
    sealed class AvTypedEntry<T> : AvEntryBase<T, T>
    {
        protected override string Convert(T value) => "plain";
        protected override string Convert(AvBox<T> value) => "box";
    }

    // A generic struct as a field of a class: zeroed as its construction, so
    // the arrays its methods allocate are of the right element type
    // (BidiReorderer's ArrayBuilder<OrderedBidiRun>).
    struct AvRun { public int Index { get; } public int Next { get; set; } public AvRun(int i) { Index = i; Next = -1; } }
    struct AvBuilder<T> { T[]? _data; int _size; public int Length => _size; public ref T this[int i] => ref _data![i]; public void Add(int n) { if (_data == null || _data.Length < _size + n) Array.Resize(ref _data, Math.Max(4, _size + n)); _size += n; } }
    sealed class AvHolder { AvBuilder<AvRun> _runs; public string Go() { _runs.Add(2); _runs[0] = new AvRun(3); _runs[1] = new AvRun(4); _runs[0].Next = 1; return _runs[0].Index + "," + _runs[0].Next + "," + _runs[1].Next; } }

    // default(T) of a struct holding a struct (RoundedRect holds a Rect).
    struct AvInner { public double X; }
    struct AvOuter { public AvInner Inner; public double Y; public bool IsEmpty => Inner.X == 0 && Y == 0; }

    // A generic interface implemented by a base class, cast to through a
    // construction (brush is ICompositionRenderResource<IBrush>).
    interface IAvResource<T> where T : class { T Get(); }
    interface IAvBrush { }
    abstract class AvBrushBase : IAvBrush, IAvResource<IAvBrush> { public IAvBrush Get() => this; }
    sealed class AvSolid : AvBrushBase { }

    // throw; after a lock inside the catch block (DispatcherOperation.InvokeCore).
    static readonly object AvGate = new object();
    static void AvRethrowInner() { try { throw new InvalidOperationException("boom"); } catch (Exception) { lock (AvGate) { } throw; } }

    struct AvPoint { public double X; public double Y; public AvPoint(double x, double y) { X = x; Y = y; } }

    static unsafe void AvaloniaChecks()
    {
        var ov = new AvOverloads<object>(); ov.Add(new object()); string a1 = ov.Last; ov.AddMany(new object[0]);
        CheckStr("overload T vs IList in the loading assembly", a1 + "," + ov.Last, "item,list");

        var v = new AvVisual();
        CheckStr("one generic interface implemented twice, explicitly",
            new AvList<IAvLogical> { Validator = v }.Add(v) + "," + new AvList<AvVisual> { Validator = v }.Add(v), "logical,visual");

        var entry = new AvTypedEntry<int>();
        CheckStr("overrides of T and Box<T> overloads keep their slots", entry.FromPlain(1) + "," + entry.FromBox(new AvBox<int> { Value = 1 }), "plain,box");

        CheckStr("generic struct field of a class", new AvHolder().Go(), "3,1,-1");
        CheckStr("default of a struct holding a struct", default(AvOuter).IsEmpty.ToString(), "True");

        object solid = new AvSolid();
        CheckStr("cast to a generic interface a base class implements",
            (solid is IAvResource<IAvBrush>) + "," + (solid is IAvResource<object>), "True,False");

        string caught;
        try { AvRethrowInner(); caught = "none"; } catch (InvalidOperationException e) { caught = e.Message; }
        CheckStr("throw; after a lock in a catch", caught, "boom");

        AvPoint* pts = stackalloc AvPoint[3];
        pts[0] = new AvPoint(1, 2); pts[1] = default; pts[2] = new AvPoint(5, 6);
        CheckStr("structs through a stackalloc pointer", pts[0].X + "," + pts[1].Y + "," + pts[2].Y, "1,0,6");

        IntPtr mem = Marshal.AllocHGlobal(64);
        Check("IntPtr from AllocHGlobal is not Zero", mem != IntPtr.Zero && (long)mem != 0);
        Unsafe.WriteUnaligned((byte*)mem + 3, new AvPoint(7, 8));
        AvPoint back = Unsafe.ReadUnaligned<AvPoint>((byte*)mem + 3);
        int[] ints = { 1, 2, 3 };
        Marshal.Copy(ints, 0, mem + 32, 3);
        int[] round = new int[3];
        Marshal.Copy(mem + 32, round, 0, 3);
        CheckStr("Unsafe.Read/WriteUnaligned and Marshal.Copy", back.X + "," + back.Y + "," + string.Join("", round) + "," + Marshal.ReadInt32(mem + 36), "7,8,123,2");

        ReadOnlySpan<char> sp = "  scale(0.98) ".AsSpan().Trim();
        CheckStr("IndexOf on a trimmed span", sp.IndexOf('(') + "," + sp.Slice(0, sp.IndexOf('(')).ToString(), "5,scale");

        IList boxedInts = new[] { 4, 5 };
        CheckStr("OfType<int> over an int[]", boxedInts.OfType<int>().Sum().ToString(), "9");

        var slot = System.Threading.Thread.AllocateDataSlot();
        System.Threading.Thread.SetData(slot, "here");
        CheckStr("thread data slots", (string)System.Threading.Thread.GetData(slot)!, "here");

        object conv = 42;
        CheckStr("IConvertible.ToType", conv is IConvertible c ? c.ToType(typeof(double), null)!.ToString()! : "no", "42");

        // unbox.any to a reference type is castclass: the box stays a box
        // (BindingValue<T>.GetValueOrDefault<object> -- a ComboBox's
        // IsDropDownOpen came back as an Int32 and the two-way TemplateBinding threw).
        bool closed = DateTime.Now.Year < 2000;
        CheckStr("x is TResult with TResult = object keeps the box",
            new AvBindingValue<bool>(!closed).Get<object>(null)!.GetType().Name + "," + new AvBindingValue<byte>(7).Get<object>(null)!.GetType().Name
            + "," + new AvBindingValue<char>('x').Get<IComparable>(null)!.GetType().Name,
            "Boolean,Byte,Char");
    }

    readonly struct AvBindingValue<T>
    {
        readonly T _value;
        public AvBindingValue(T value) { _value = value; HasValue = true; }
        public bool HasValue { get; }
        public TResult? Get<TResult>(TResult? fallback) => HasValue ? (_value is TResult r ? r : default) : fallback;
    }
}
