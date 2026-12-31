using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq.Expressions;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance;

// What a Blazor server (Marbots) reached for: atomic operations on what a pointer
// leads to, the machine's memory, configuration and SignalR by reflection, the
// sockets of a browser, and streams whose awaits come back to
// nobody's thread.
static partial class Program
{
    /// <summary>What a UI thread or Blazor's renderer has: a place that work goes back to, busy here for as long as it is asked.</summary>
    sealed class BusyContext : SynchronizationContext
    {
        public int Posted;
        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref Posted);
        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }

    [JsonConverter(typeof(JsonStringEnumConverter<Turn>))]
    internal enum Turn { Left, Right }

    /// <summary>A stream whose bytes come later, on another thread.</summary>
    sealed class LateStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            return Read(buffer.Span[..Math.Min(buffer.Length, 5)]);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            Write(buffer.Span);
        }
    }

    static unsafe void PointerChecks()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        fixed (byte* p = bytes) { Volatile.Write(ref p[1], 0xFF); Volatile.Write(ref *p, 9); CheckStr("Volatile: a byte in an array, by pointer", Volatile.Read(ref p[1]) + " " + string.Join(",", bytes), "255 9,255,3,4"); }
        int* n = stackalloc int[2];
        Volatile.Write(ref n[1], -5);
        CheckStr("Interlocked: an int on the stack, by pointer",
            Interlocked.Increment(ref n[1]) + " " + Interlocked.CompareExchange(ref n[1], 9, -4) + " " + Interlocked.Add(ref n[1], 3) + " " + Interlocked.Exchange(ref n[1], 7) + " " + n[1] + " " + n[0], "-4 -4 12 12 7 0");
        var l = (long*)Marshal.AllocHGlobal(16);
        l[1] = 1L << 40;
        Volatile.Write(ref l[0], l[1] + 1);
        CheckStr("Interlocked: a long in native memory, by pointer", Interlocked.Add(ref l[0], 5) + " " + Interlocked.Or(ref l[0], 8) + " " + Interlocked.Read(ref l[0]) + " " + l[1], "1099511627782 1099511627782 1099511627790 1099511627776");
        Marshal.FreeHGlobal((nint)l);
        float* f = stackalloc float[1];
        ushort* u = stackalloc ushort[1];
        nint* w = stackalloc nint[1];
        Volatile.Write(ref *f, 2.25f); Volatile.Write(ref *u, 65535); Volatile.Write(ref *w, 77);
        CheckStr("Volatile: a float, a ushort and a nint, by pointer", Volatile.Read(ref *f) + " " + Volatile.Read(ref *u) + " " + Interlocked.CompareExchange(ref *w, 78, 77) + " " + Volatile.Read(ref *w), "2.25 65535 77 78");
    }

    static WebSocket Socket(Pipe read, Pipe write, int bits, bool isServer) => WebSocket.CreateFromStream(new TwoWays(read.Reader.AsStream(), write.Writer.AsStream()), new WebSocketCreationOptions
    {
        IsServer = isServer,
        KeepAliveInterval = TimeSpan.Zero,
        DangerousDeflateOptions = new WebSocketDeflateOptions { ServerMaxWindowBits = bits, ClientMaxWindowBits = bits },
    });

    static async Task<bool> Passes(WebSocket from, WebSocket to, byte[] data, int room)
    {
        await from.SendAsync(data.AsMemory(), WebSocketMessageType.Binary, true, default);
        var got = new MemoryStream();
        var buffer = new byte[room];
        while (true)
        {
            ValueWebSocketReceiveResult part = await to.ReceiveAsync(buffer.AsMemory(), default);
            got.Write(buffer, 0, part.Count);
            if (part.EndOfMessage) return got.ToArray().AsSpan().SequenceEqual(data);
        }
    }

    static void WebServerChecks()
    {
        PointerChecks();
        var memory = GC.GetGCMemoryInfo();
        Check("GC.GetGCMemoryInfo knows the machine's memory", memory.TotalAvailableMemoryBytes > 1 << 24 && memory.MemoryLoadBytes >= 0 && memory.HeapSizeBytes >= 0 && memory.GenerationInfo.Length == 5
            && GC.GetGCMemoryInfo(GCKind.Any).TotalAvailableMemoryBytes == memory.TotalAvailableMemoryBytes);

        // Configuration binds a list through ICollection<T>.Add, a dictionary through its indexer.
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var bound = new List<StringBuilder>();
        typeof(ICollection<StringBuilder>).GetMethod("Add", Declared)!.Invoke(bound, [new StringBuilder("satu")]);
        typeof(ICollection<StringBuilder>).GetMethod("Add")!.CreateDelegate<Action<StringBuilder>>(bound)(new StringBuilder("dua"));
        CheckStr("ICollection<T>.Add through reflection", string.Join(",", bound) + " " + typeof(ICollection<StringBuilder>).GetProperty("Count")!.GetValue(bound), "satu,dua 2");
        var named = new Dictionary<string, StringBuilder>();
        typeof(IDictionary<string, StringBuilder>).GetProperty("Item", Declared)!.SetValue(named, new StringBuilder("tiga"), ["k"]);
        object?[] asked = ["k", null];
        CheckStr("IDictionary<K, V> through reflection", typeof(IDictionary<string, StringBuilder>).GetMethod("TryGetValue")!.Invoke(named, asked) + " " + asked[1], "True tiga");
        var numbers = new Dictionary<string, int> { ["a"] = 1 };
        ICollection<KeyValuePair<string, int>> pairs = numbers;
        pairs.Add(new("b", 2));
        CheckStr("a dictionary as a collection of pairs", pairs.Remove(new("a", 7)) + " " + pairs.Remove(new("a", 1)) + " " + pairs.Contains(new("b", 2)) + " " + numbers["b"] + " " + pairs.Count, "False True True 2 1");

        // Blazor's own messages name their converter in an attribute, with its type argument.
        CheckStr("a generic type in an attribute", typeof(Turn).GetCustomAttribute<JsonConverterAttribute>()!.ConverterType!.GetGenericArguments()[0].Name + " " + JsonSerializer.Serialize(new Dictionary<string, Turn> { ["a"] = Turn.Left }) + " " + JsonSerializer.Deserialize<Turn>("\"right\""), "Turn {\"a\":\"Left\"} Right");

        // Blazor's renderer keeps what it knows of a type by the number of its handle.
        RuntimeTypeHandle handle = typeof(Turn).TypeHandle;
        var kept = new Dictionary<nint, string> { [handle.Value] = "Turn", [typeof(string).TypeHandle.Value] = "string" };
        CheckStr("the number of a type's handle", kept[typeof(Turn).TypeHandle.Value] + " " + Type.GetTypeFromHandle(RuntimeTypeHandle.FromIntPtr(handle.Value))!.Name + " " + default(RuntimeTypeHandle).Value + " " + (handle == (object)typeof(Turn).TypeHandle), "Turn Turn 0 True");
        CheckStr("Type.GetType and a nested type's bare name", (Type.GetType("Turn")?.Name ?? "none") + " " + Type.GetType("Conformance.Program+Turn")!.Name + " " + Type.GetType("System.Collections.Generic.List`1[[Conformance.Program+Turn, Conformance]]")!.GetGenericArguments()[0].Name, "none Turn Turn");

        // SignalR finds out by reflection whether what a method returns can be awaited, and compiles how.
        var awaited = new StringBuilder();
        foreach (Type type in new[] { typeof(ValueTask<string>), typeof(ValueTask), typeof(Task<int>), typeof(ConfiguredValueTaskAwaitable<int>), typeof(YieldAwaitable) })
        {
            Type awaiter = type.GetMethod("GetAwaiter", Type.EmptyTypes)!.ReturnType;
            awaited.Append(awaiter.GetProperty("IsCompleted")!.PropertyType.Name).Append(Array.IndexOf(awaiter.GetInterfaces(), typeof(ICriticalNotifyCompletion)) >= 0 ? "+" : "-").Append(awaiter.GetMethod("GetResult")!.ReturnType.Name).Append(' ');
        }
        CheckStr("awaiters through reflection", awaited.ToString(), "Boolean+String Boolean+Void Boolean+Int32 Boolean+Int32 Boolean+Void ");
        var given = Expression.Parameter(typeof(object));
        var ofValue = Expression.Convert(given, typeof(ValueTask<string>));
        var result = Expression.Lambda<Func<object, string>>(Expression.Call(Expression.Call(ofValue, typeof(ValueTask<string>).GetMethod("GetAwaiter")!), typeof(ValueTaskAwaiter<string>).GetMethod("GetResult")!), given).Compile();
        CheckStr("a compiled wait for a ValueTask<string>", result(new ValueTask<string>("nilai")), "nilai");

        foreach (int bits in new[] { 15, 10 })
        {
            // The two ends of a socket whose messages are compressed (permessage-deflate).
            var there = new Pipe(new PipeOptions(pauseWriterThreshold: 0));
            var back = new Pipe(new PipeOptions(pauseWriterThreshold: 0));
            using var server = Socket(there, back, bits, isServer: true);
            using var client = Socket(back, there, bits, isServer: false);
            byte[] large = new byte[50_000];
            for (int i = 0; i < large.Length; i++) large[i] = (byte)(i * (long)i % 251);
            string passed = "";
            foreach (byte[] data in new[] { Encoding.UTF8.GetBytes("halo dunia"), [], large, Encoding.UTF8.GetBytes("halo dunia") })
            {
                passed += Passes(server, client, data, 100).GetAwaiter().GetResult() ? "s" : "-";
                passed += Passes(client, server, data, 4096).GetAwaiter().GetResult() ? "c" : "-";
            }
            CheckStr("a compressed socket, window " + bits, passed, "scscscsc");
        }

        var busy = new BusyContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(busy);
        try
        {
            var text = Encoding.UTF8.GetBytes("durian\nmangga\nsalak");
            var read = new StreamReader(new LateStream(text)).ReadToEndAsync();
            Check("ReadToEndAsync ends while its caller's context is busy", read.Wait(5000) && read.Result == "durian\nmangga\nsalak");
            var line = new StreamReader(new LateStream(text)).ReadLineAsync();
            Check("ReadLineAsync too", line.Wait(5000) && line.Result == "durian");
            var copy = new MemoryStream();
            Check("CopyToAsync too", new LateStream(text).CopyToAsync(copy).Wait(5000) && copy.Length == text.Length);
            var into = new LateStream(new byte[6]);
            var write = Task.Run(async () => { SynchronizationContext.SetSynchronizationContext(busy); var writer = new StreamWriter(into); await writer.WriteAsync("rambut").ConfigureAwait(false); await writer.FlushAsync().ConfigureAwait(false); });
            Check("StreamWriter too", write.Wait(5000) && into.ToArray()[5] == (byte)'t' && busy.Posted == 0);
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }
}

/// <summary>What is read from one stream and written to another.</summary>
internal sealed class TwoWays(Stream read, Stream write) : Stream
{
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => read.ReadAsync(buffer, cancellationToken);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => write.WriteAsync(buffer, cancellationToken);
    public override Task FlushAsync(CancellationToken cancellationToken) => write.FlushAsync(cancellationToken);
    public override void Flush() => write.Flush();
    public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);
    public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
