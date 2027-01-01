// Sockets without a thread for every wait: an operation is tried at once, and
// what cannot go on waits in one list that one thread looks through.
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    /// <summary>One operation that waits. <see cref="Step"/> answers whether it
    /// is over (and has told whoever asked).</summary>
    internal sealed class Pending
    {
        internal Func<bool> Step;
        internal Action<Exception> Fail;
        internal volatile bool Over;
    }

    internal static class SocketEngine
    {
        static readonly List<Pending> s_all = new();
        static bool s_running;
        static volatile bool s_asleep;

        internal static void Add(Pending p)
        {
            lock (s_all)
            {
                s_all.Add(p);
                if (s_running)
                {
                    Monitor.Pulse(s_all);
                    if (s_asleep) SocketPal.Activity(-1, 0);
                    return;
                }
                s_running = true;
            }
            new Thread(Run) { IsBackground = true, Name = ".NET Sockets" }.Start();
        }

        static void Run()
        {
            var now = new List<Pending>();
            int idle = 0;
            long seen = SocketPal.Activity(0, 0); // below 0: this host cannot tell
            while (true)
            {
                lock (s_all)
                {
                    while (s_all.Count == 0)
                        if (!Monitor.Wait(s_all, 5000) && s_all.Count == 0) { s_running = false; return; }
                    if (now.Count != s_all.Count) idle = 0;
                    now.Clear();
                    now.AddRange(s_all);
                    s_asleep = true; // from here on who adds one says so
                }
                bool any = false;
                foreach (var p in now)
                {
                    bool over;
                    try { over = p.Over || p.Step(); }
                    catch (Exception e) { p.Fail(e); over = true; }
                    if (!over) continue;
                    any = true;
                    lock (s_all) s_all.Remove(p);
                }
                if (seen >= 0)
                {
                    seen = SocketPal.Activity(seen, any ? 0 : 250);
                    s_asleep = false;
                }
                // a server nobody talks to looks less often
                else if (any) idle = 0;
                else if (++idle < 16) Thread.Yield();
                else Thread.Sleep(idle < 2000 ? 1 : idle < 6000 ? 4 : 10);
            }
        }
    }

    public partial class Socket
    {
        const int None = -1;

        public static bool OSSupportsIPv4 => true;
        public static bool OSSupportsIPv6 => true;
        [Obsolete] public static bool SupportsIPv4 => true;
        [Obsolete] public static bool SupportsIPv6 => true;
        public static bool OSSupportsUnixDomainSockets => false;
        public static bool OSSupportsIPv6DualMode => true;

        // ---- one try --------------------------------------------------------

        Exception Gone() => new SocketException((int)SocketError.OperationAborted);

        /// <summary>What has arrived, 0 at the end of the stream; None = nothing yet.</summary>
        int TryReceive(byte[] buffer, int offset, int count)
        {
            if (_disposed) throw Gone();
            if (_h == 0) throw new SocketException((int)SocketError.NotConnected);
            if (SocketPal.Check(SocketPal.Poll(_h, false, 0)) != 1) return None;
            if (count == 0) return 0;
            long n = SocketPal.Recv(_h, buffer, offset, count, 0);
            return n == SocketPal.TimedOut ? None : (int)SocketPal.Check(n);
        }

        Socket TryAccept()
        {
            if (_disposed) throw Gone();
            if (!_listening) throw new InvalidOperationException("You must call the Listen method before performing this operation.");
            long r = SocketPal.Accept(_h, 0);
            return r == SocketPal.TimedOut ? null : new Socket(SocketPal.Check(r), AddressFamily);
        }

        static ArraySegment<byte> Segment(ReadOnlyMemory<byte> memory) =>
            MemoryMarshal.TryGetArray(memory, out var s) ? s : new ArraySegment<byte>(memory.ToArray());

        /// <summary>Tries again until there is an answer; <paramref name="step"/> gives false for "not yet".</summary>
        static Task<T> Wait<T>(Func<(bool, T)> step, CancellationToken token)
        {
            if (token.IsCancellationRequested) return Task.FromCanceled<T>(token);
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationTokenRegistration cancel = default;
            var p = new Pending { Fail = e => { cancel.Dispose(); done.TrySetException(e); } };
            p.Step = () =>
            {
                var (over, value) = step();
                if (over) { cancel.Dispose(); done.TrySetResult(value); }
                return over;
            };
            if (token.CanBeCanceled) cancel = token.Register(() => { p.Over = true; done.TrySetCanceled(token); });
            SocketEngine.Add(p);
            return done.Task;
        }

        // ---- accepting and connecting ---------------------------------------

        public Task<Socket> AcceptAsync() => AcceptAsync(CancellationToken.None).AsTask();
        public Task<Socket> AcceptAsync(Socket acceptSocket) => AcceptAsync(CancellationToken.None).AsTask();
        public ValueTask<Socket> AcceptAsync(Socket acceptSocket, CancellationToken cancellationToken) => AcceptAsync(cancellationToken);
        public ValueTask<Socket> AcceptAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<Socket>(cancellationToken);
            try { if (TryAccept() is Socket now) return new ValueTask<Socket>(now); }
            catch (SocketException e) { return ValueTask.FromException<Socket>(e); }
            return new ValueTask<Socket>(Wait(() => { var s = TryAccept(); return (s != null, s); }, cancellationToken));
        }

        // The host connects while a thread waits: it takes a moment, and then it is over.
        async Task Connecting(Action connect, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var task = Task.Run(connect);
            if (token.CanBeCanceled)
                try { await task.WaitAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { Dispose(); throw; }
            else await task.ConfigureAwait(false);
        }

        public Task ConnectAsync(EndPoint remoteEP) => Connecting(() => Connect(remoteEP), default);
        public ValueTask ConnectAsync(EndPoint remoteEP, CancellationToken cancellationToken) => new(Connecting(() => Connect(remoteEP), cancellationToken));
        public Task ConnectAsync(IPAddress address, int port) => Connecting(() => Connect(address, port), default);
        public ValueTask ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken) => new(Connecting(() => Connect(address, port), cancellationToken));
        public Task ConnectAsync(IPAddress[] addresses, int port) => Connecting(() => Connect(addresses, port), default);
        public ValueTask ConnectAsync(IPAddress[] addresses, int port, CancellationToken cancellationToken) => new(Connecting(() => Connect(addresses, port), cancellationToken));
        public Task ConnectAsync(string host, int port) => Connecting(() => Connect(host, port), default);
        public ValueTask ConnectAsync(string host, int port, CancellationToken cancellationToken) => new(Connecting(() => Connect(host, port), cancellationToken));

        public ValueTask DisconnectAsync(bool reuseSocket, CancellationToken cancellationToken = default) { Disconnect(reuseSocket); return default; }

        // ---- receiving ------------------------------------------------------

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ReceiveAsync(buffer, SocketFlags.None, cancellationToken);
        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, SocketFlags socketFlags, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<int>(cancellationToken);
            bool own = MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var s);
            if (!own) s = new ArraySegment<byte>(new byte[buffer.Length]);
            int Try()
            {
                int n = TryReceive(s.Array, s.Offset, s.Count);
                if (!own && n > 0) s.AsSpan(0, n).CopyTo(buffer.Span);
                return n;
            }
            try { int n = Try(); if (n != None) return new ValueTask<int>(n); }
            catch (SocketException e) { return ValueTask.FromException<int>(e); }
            return new ValueTask<int>(Wait(() => { int n = Try(); return (n != None, n); }, cancellationToken));
        }

        public Task<int> ReceiveAsync(ArraySegment<byte> buffer) => ReceiveAsync((Memory<byte>)buffer, SocketFlags.None, default).AsTask();
        public Task<int> ReceiveAsync(ArraySegment<byte> buffer, SocketFlags socketFlags) => ReceiveAsync((Memory<byte>)buffer, socketFlags, default).AsTask();
        public Task<int> ReceiveAsync(IList<ArraySegment<byte>> buffers) => ReceiveAsync(buffers, SocketFlags.None);
        public Task<int> ReceiveAsync(IList<ArraySegment<byte>> buffers, SocketFlags socketFlags) => ReceiveAsync(First(buffers), socketFlags);

        static ArraySegment<byte> First(IList<ArraySegment<byte>> buffers)
        {
            foreach (var b in buffers) if (b.Count > 0) return b;
            return default;
        }

        public ValueTask<SocketReceiveFromResult> ReceiveFromAsync(Memory<byte> buffer, EndPoint remoteEndPoint, CancellationToken cancellationToken = default) => ReceiveFromAsync(buffer, SocketFlags.None, remoteEndPoint, cancellationToken);
        public ValueTask<SocketReceiveFromResult> ReceiveFromAsync(Memory<byte> buffer, SocketFlags socketFlags, EndPoint remoteEndPoint, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (_h == 0) throw new InvalidOperationException("You must call the Bind method before performing this operation.");
            bool own = MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)buffer, out var s);
            if (!own) s = new ArraySegment<byte>(new byte[buffer.Length]);
            var from = new byte[19];
            return new ValueTask<SocketReceiveFromResult>(Wait(() =>
            {
                if (_disposed) throw Gone();
                long n = SocketPal.RecvFrom(_h, s.Array, s.Offset, s.Count, 0, from);
                if (n == SocketPal.TimedOut) return (false, default(SocketReceiveFromResult));
                SocketPal.Check(n);
                if (!own) s.AsSpan(0, (int)n).CopyTo(buffer.Span);
                return (true, new SocketReceiveFromResult { ReceivedBytes = (int)n, RemoteEndPoint = SocketPal.Decode(from) });
            }, cancellationToken));
        }
        public Task<SocketReceiveFromResult> ReceiveFromAsync(ArraySegment<byte> buffer, EndPoint remoteEndPoint) => ReceiveFromAsync((Memory<byte>)buffer, SocketFlags.None, remoteEndPoint).AsTask();
        public Task<SocketReceiveFromResult> ReceiveFromAsync(ArraySegment<byte> buffer, SocketFlags socketFlags, EndPoint remoteEndPoint) => ReceiveFromAsync((Memory<byte>)buffer, socketFlags, remoteEndPoint).AsTask();

        // ---- sending --------------------------------------------------------

        public ValueTask<int> SendAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => SendAsync(buffer, SocketFlags.None, cancellationToken);
        public ValueTask<int> SendAsync(ReadOnlyMemory<byte> buffer, SocketFlags socketFlags, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<int>(cancellationToken);
            var s = Segment(buffer);
            int sent = 0;
            // a piece at a time, each when the other side has room for it
            bool Go()
            {
                while (true)
                {
                    if (_disposed) throw Gone();
                    int piece = Math.Min(s.Count - sent, 65536);
                    if (piece <= 0) return true;
                    if (SocketType == SocketType.Stream && _h != 0 && SocketPal.Poll(_h, true, 0) == 0) return false;
                    sent += Send(s.Array, s.Offset + sent, piece, socketFlags);
                }
            }
            try { if (Go()) return new ValueTask<int>(sent); }
            catch (SocketException e) { return ValueTask.FromException<int>(e); }
            return new ValueTask<int>(Wait(() => (Go(), sent), cancellationToken));
        }

        public Task<int> SendAsync(ArraySegment<byte> buffer) => SendAsync((ReadOnlyMemory<byte>)buffer, SocketFlags.None, default).AsTask();
        public Task<int> SendAsync(ArraySegment<byte> buffer, SocketFlags socketFlags) => SendAsync((ReadOnlyMemory<byte>)buffer, socketFlags, default).AsTask();
        public Task<int> SendAsync(IList<ArraySegment<byte>> buffers) => SendAsync(buffers, SocketFlags.None);
        public Task<int> SendAsync(IList<ArraySegment<byte>> buffers, SocketFlags socketFlags) => SendAsync(Together(buffers), socketFlags);

        internal static ArraySegment<byte> Together(IList<ArraySegment<byte>> buffers)
        {
            if (buffers == null) throw new ArgumentNullException(nameof(buffers));
            if (buffers.Count == 1) return buffers[0];
            int n = 0;
            foreach (var b in buffers) n += b.Count;
            var all = new byte[n];
            n = 0;
            foreach (var b in buffers) { b.AsSpan().CopyTo(all.AsSpan(n)); n += b.Count; }
            return new ArraySegment<byte>(all);
        }

        public ValueTask<int> SendToAsync(ReadOnlyMemory<byte> buffer, EndPoint remoteEP, CancellationToken cancellationToken = default) => SendToAsync(buffer, SocketFlags.None, remoteEP, cancellationToken);
        public ValueTask<int> SendToAsync(ReadOnlyMemory<byte> buffer, SocketFlags socketFlags, EndPoint remoteEP, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<int>(cancellationToken);
            var s = Segment(buffer);
            try { return new ValueTask<int>(SendTo(s.Array, s.Offset, s.Count, socketFlags, remoteEP)); }
            catch (SocketException e) { return ValueTask.FromException<int>(e); }
        }
        public Task<int> SendToAsync(ArraySegment<byte> buffer, EndPoint remoteEP) => SendToAsync((ReadOnlyMemory<byte>)buffer, SocketFlags.None, remoteEP).AsTask();
        public Task<int> SendToAsync(ArraySegment<byte> buffer, SocketFlags socketFlags, EndPoint remoteEP) => SendToAsync((ReadOnlyMemory<byte>)buffer, socketFlags, remoteEP).AsTask();

        // ---- spans and lists --------------------------------------------------

        public int Send(ReadOnlySpan<byte> buffer) => Send(buffer, SocketFlags.None);
        public int Send(ReadOnlySpan<byte> buffer, SocketFlags socketFlags) => Send(buffer.ToArray(), 0, buffer.Length, socketFlags);
        public int Send(ReadOnlySpan<byte> buffer, SocketFlags socketFlags, out SocketError errorCode) => Coded(buffer.ToArray(), socketFlags, true, out errorCode);
        public int Send(byte[] buffer, int offset, int size, SocketFlags socketFlags, out SocketError errorCode)
        {
            errorCode = SocketError.Success;
            try { return Send(buffer, offset, size, socketFlags); }
            catch (SocketException e) { errorCode = e.SocketErrorCode; return 0; }
        }
        public int Send(IList<ArraySegment<byte>> buffers) => Send(buffers, SocketFlags.None);
        public int Send(IList<ArraySegment<byte>> buffers, SocketFlags socketFlags) { var s = Together(buffers); return Send(s.Array, s.Offset, s.Count, socketFlags); }
        public int SendTo(ReadOnlySpan<byte> buffer, EndPoint remoteEP) => SendTo(buffer.ToArray(), 0, buffer.Length, SocketFlags.None, remoteEP);
        public int SendTo(ReadOnlySpan<byte> buffer, SocketFlags socketFlags, EndPoint remoteEP) => SendTo(buffer.ToArray(), 0, buffer.Length, socketFlags, remoteEP);

        public int Receive(Span<byte> buffer) => Receive(buffer, SocketFlags.None);
        public int Receive(Span<byte> buffer, SocketFlags socketFlags)
        {
            var own = new byte[buffer.Length];
            int n = Receive(own, 0, own.Length, socketFlags);
            own.AsSpan(0, n).CopyTo(buffer);
            return n;
        }
        public int Receive(Span<byte> buffer, SocketFlags socketFlags, out SocketError errorCode)
        {
            errorCode = SocketError.Success;
            try { return Receive(buffer, socketFlags); }
            catch (SocketException e) { errorCode = e.SocketErrorCode; return 0; }
        }
        public int Receive(byte[] buffer, int offset, int size, SocketFlags socketFlags, out SocketError errorCode)
        {
            errorCode = SocketError.Success;
            try { return Receive(buffer, offset, size, socketFlags); }
            catch (SocketException e) { errorCode = e.SocketErrorCode; return 0; }
        }
        public int Receive(IList<ArraySegment<byte>> buffers) => Receive(buffers, SocketFlags.None);
        public int Receive(IList<ArraySegment<byte>> buffers, SocketFlags socketFlags) { var s = First(buffers); return Receive(s.Array, s.Offset, s.Count, socketFlags); }

        int Coded(byte[] buffer, SocketFlags flags, bool send, out SocketError error) => Send(buffer, 0, buffer.Length, flags, out error);

        // ---- options ----------------------------------------------------------

        public object GetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName) => optionName switch
        {
            SocketOptionName.NoDelay when optionLevel == SocketOptionLevel.Tcp => NoDelay ? 1 : 0,
            SocketOptionName.ReceiveTimeout => ReceiveTimeout, SocketOptionName.SendTimeout => SendTimeout,
            SocketOptionName.ReceiveBuffer => ReceiveBufferSize, SocketOptionName.SendBuffer => SendBufferSize, SocketOptionName.Linger => LingerState,
            _ => 0,
        };
        public void GetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, byte[] optionValue) =>
            BitConverter.GetBytes(GetSocketOption(optionLevel, optionName) is int n ? n : 0).AsSpan(0, Math.Min(4, optionValue.Length)).CopyTo(optionValue);
        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, byte[] optionValue) { }
        public int IOControl(int ioControlCode, byte[] optionInValue, byte[] optionOutValue) => 0;
        public int IOControl(IOControlCode ioControlCode, byte[] optionInValue, byte[] optionOutValue) => 0;

        /// <summary>A handle some other socket here has: they share it.</summary>
        public Socket(SafeSocketHandle handle) : this(handle == null ? throw new ArgumentNullException(nameof(handle)) : handle.IsInvalid ? throw new ArgumentException("The specified handle is invalid.", nameof(handle)) : (long)handle.DangerousGetHandle(), AddressFamily.InterNetwork) { _safe = handle; }
        SafeSocketHandle _safe;
        public SafeSocketHandle SafeHandle => _safe ??= new SafeSocketHandle((IntPtr)_h, false);

        // ---- SocketAsyncEventArgs ---------------------------------------------

        /// <summary>Runs <paramref name="step"/> until it is over. Answers false when that
        /// was at once: then nobody raises Completed.</summary>
        static bool Start(SocketAsyncEventArgs e, SocketAsyncOperation what, Func<bool> step)
        {
            e.Begin(what);
            bool Once()
            {
                try { return step(); }
                catch (SocketException x) { e.SocketError = x.SocketErrorCode; e.BytesTransferred = 0; return true; }
                catch (ObjectDisposedException) { e.SocketError = SocketError.OperationAborted; e.BytesTransferred = 0; return true; }
            }
            if (Once()) { e.End(); return false; }
            var p = new Pending { Step = () => { if (!Once()) return false; e.Finish(); return true; } };
            p.Fail = x => { e.SocketError = SocketError.SocketError; e.Finish(); };
            SocketEngine.Add(p);
            return true;
        }

        public bool AcceptAsync(SocketAsyncEventArgs e)
        {
            ThrowIfDisposed();
            return Start(e, SocketAsyncOperation.Accept, () => (e.AcceptSocket = TryAccept()) != null);
        }

        public bool ReceiveAsync(SocketAsyncEventArgs e)
        {
            ThrowIfDisposed();
            return Start(e, SocketAsyncOperation.Receive, () =>
            {
                var s = e.Room(out bool own);
                int n = TryReceive(s.Array ?? Array.Empty<byte>(), s.Offset, s.Count);
                if (n == None) return false;
                if (!own && n > 0) s.AsSpan(0, n).CopyTo(e.MemoryBuffer.Span);
                e.BytesTransferred = n;
                return true;
            });
        }

        public bool SendAsync(SocketAsyncEventArgs e)
        {
            ThrowIfDisposed();
            var s = e.BufferList != null ? Together(e.BufferList) : Segment(e.MemoryBuffer);
            int sent = 0;
            return Start(e, SocketAsyncOperation.Send, () =>
            {
                while (sent < s.Count)
                {
                    if (_disposed) throw Gone();
                    if (SocketType == SocketType.Stream && _h != 0 && SocketPal.Poll(_h, true, 0) == 0) return false;
                    sent += Send(s.Array, s.Offset + sent, Math.Min(s.Count - sent, 65536), e.SocketFlags);
                }
                e.BytesTransferred = sent;
                return true;
            });
        }

        public bool ReceiveFromAsync(SocketAsyncEventArgs e)
        {
            ThrowIfDisposed();
            var from = new byte[19];
            return Start(e, SocketAsyncOperation.ReceiveFrom, () =>
            {
                if (_disposed) throw Gone();
                var s = e.Room(out bool own);
                long n = SocketPal.RecvFrom(_h, s.Array, s.Offset, s.Count, 0, from);
                if (n == SocketPal.TimedOut) return false;
                SocketPal.Check(n);
                if (!own) s.AsSpan(0, (int)n).CopyTo(e.MemoryBuffer.Span);
                e.BytesTransferred = (int)n;
                e.RemoteEndPoint = SocketPal.Decode(from);
                return true;
            });
        }

        public bool SendToAsync(SocketAsyncEventArgs e)
        {
            var s = Segment(e.MemoryBuffer);
            return Start(e, SocketAsyncOperation.SendTo, () => { e.BytesTransferred = SendTo(s.Array, s.Offset, s.Count, e.SocketFlags, e.RemoteEndPoint); return true; });
        }

        public bool ConnectAsync(SocketAsyncEventArgs e) => Connect(e, this);
        public static bool ConnectAsync(SocketType socketType, ProtocolType protocolType, SocketAsyncEventArgs e) => Connect(e, new Socket(socketType, protocolType));

        static bool Connect(SocketAsyncEventArgs e, Socket s)
        {
            var at = e.RemoteEndPoint;
            e.Begin(SocketAsyncOperation.Connect);
            Task.Run(() =>
            {
                try
                {
                    s.Connect(at);
                    e.ConnectSocket = s;
                    if (e.MemoryBuffer.Length > 0) { var first = Segment(e.MemoryBuffer); e.BytesTransferred = s.Send(first.Array, first.Offset, first.Count, SocketFlags.None); }
                }
                catch (SocketException x) { e.SocketError = x.SocketErrorCode; e.ConnectByNameError = x; }
                catch (Exception x) { e.SocketError = SocketError.OperationAborted; e.ConnectByNameError = x; }
                e.Finish();
            });
            return true;
        }

        public static void CancelConnectAsync(SocketAsyncEventArgs e) { }

        public bool DisconnectAsync(SocketAsyncEventArgs e) => Start(e, SocketAsyncOperation.Disconnect, () => { Disconnect(e.DisconnectReuseSocket); return true; });
    }

    public class SocketAsyncEventArgs : EventArgs, IDisposable
    {
        Memory<byte> _buffer;
        IList<ArraySegment<byte>> _list;
        volatile bool _busy, _disposed;

        public SocketAsyncEventArgs() { }
        public SocketAsyncEventArgs(bool unsafeSuppressExecutionContext) { }

        public Socket AcceptSocket { get; set; }
        public Socket ConnectSocket { get; internal set; }
        public byte[] Buffer => MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)_buffer, out var s) ? s.Array : null;
        public Memory<byte> MemoryBuffer => _buffer;
        public int Offset => MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)_buffer, out var s) ? s.Offset : 0;
        public int Count => _buffer.Length;
        public IList<ArraySegment<byte>> BufferList { get => _list; set { Free(); _list = value; if (value != null) _buffer = default; } }
        public int BytesTransferred { get; internal set; }
        public SocketError SocketError { get; set; }
        public Exception ConnectByNameError { get; internal set; }
        public bool DisconnectReuseSocket { get; set; }
        public SocketAsyncOperation LastOperation { get; private set; }
        public EndPoint RemoteEndPoint { get; set; }
        public SocketFlags SocketFlags { get; set; }
        public object UserToken { get; set; }
        public int SendPacketsSendSize { get; set; }

        public event EventHandler<SocketAsyncEventArgs> Completed;
        protected virtual void OnCompleted(SocketAsyncEventArgs e) => Completed?.Invoke(e._sender, e);
        object _sender;

        void Free()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            if (_busy) throw new InvalidOperationException("An asynchronous socket operation is already in progress using this SocketAsyncEventArgs instance.");
        }

        public void SetBuffer(int offset, int count) { Free(); _buffer = new Memory<byte>(Buffer, offset, count); }
        public void SetBuffer(byte[] buffer, int offset, int count) { Free(); _buffer = buffer == null ? default : new Memory<byte>(buffer, offset, count); _list = null; }
        public void SetBuffer(Memory<byte> buffer) { Free(); _buffer = buffer; if (buffer.Length > 0) _list = null; }

        internal ArraySegment<byte> Room(out bool own)
        {
            own = true;
            if (_list != null) { foreach (var b in _list) if (b.Count > 0) return b; return default; }
            if (MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)_buffer, out var s)) return s;
            own = false;
            return new ArraySegment<byte>(new byte[_buffer.Length]);
        }

        internal void Begin(SocketAsyncOperation what)
        {
            Free();
            _busy = true;
            LastOperation = what;
            SocketError = SocketError.Success;
            BytesTransferred = 0;
            if (what == SocketAsyncOperation.Accept) AcceptSocket = null;
        }

        internal void End() => _busy = false;
        internal void Finish() { _busy = false; ThreadPool.UnsafeQueueUserWorkItem(static e => ((SocketAsyncEventArgs)e).OnCompleted((SocketAsyncEventArgs)e), this); }

        public void Dispose() { _disposed = !_busy; GC.SuppressFinalize(this); }
    }

    public struct SocketReceiveFromResult { public int ReceivedBytes; public EndPoint RemoteEndPoint; }
    public struct SocketReceiveMessageFromResult { public int ReceivedBytes; public SocketFlags SocketFlags; public EndPoint RemoteEndPoint; public IPPacketInformation PacketInformation; }
    public struct IPPacketInformation { public IPAddress Address => null; public int Interface => 0; }

    public sealed class SafeSocketHandle : Microsoft.Win32.SafeHandles.SafeHandleMinusOneIsInvalid
    {
        public SafeSocketHandle() : base(true) { }
        public SafeSocketHandle(IntPtr preexistingHandle, bool ownsHandle) : base(ownsHandle) { SetHandle(preexistingHandle); }
        protected override bool ReleaseHandle() => true;
    }

    /// <summary>A path; no host here has such sockets, and making one says so.</summary>
    public sealed class UnixDomainSocketEndPoint : EndPoint
    {
        readonly string _path;
        public UnixDomainSocketEndPoint(string path) { _path = path ?? throw new ArgumentNullException(nameof(path)); }
        public override AddressFamily AddressFamily => AddressFamily.Unix;
        public override string ToString() => _path.Length > 0 && _path[0] == '\0' ? "@" + _path.Substring(1) : _path;
        public override bool Equals(object obj) => obj is UnixDomainSocketEndPoint o && o._path == _path;
        public override int GetHashCode() => _path.GetHashCode();
    }
}

namespace System.Net.NetworkInformation
{
    public class NetworkInformationException : Exception
    {
        public NetworkInformationException() : this(0) { }
        public NetworkInformationException(int errorCode) : base("Network information error " + errorCode + ".") { ErrorCode = errorCode; }
        public virtual int ErrorCode { get; }
    }

    public class NetworkAvailabilityEventArgs : EventArgs
    {
        internal NetworkAvailabilityEventArgs(bool isAvailable) { IsAvailable = isAvailable; }
        public bool IsAvailable { get; }
    }

    /// <summary>The host does not tell when an address changes: nobody is called.</summary>
    public class NetworkChange
    {
        public static event NetworkAddressChangedEventHandler NetworkAddressChanged { add { } remove { } }
        public static event NetworkAvailabilityChangedEventHandler NetworkAvailabilityChanged { add { } remove { } }
    }

    public abstract class IPGlobalProperties
    {
        sealed class Own : IPGlobalProperties { }
        public static IPGlobalProperties GetIPGlobalProperties() => new Own();
        public virtual string HostName => Dns.GetHostName();
        public virtual string DomainName => "";
        public virtual string DhcpScopeName => "";
        public virtual bool IsWinsProxy => false;
        public virtual NetBiosNodeType NodeType => NetBiosNodeType.Unknown;
        public virtual IPEndPoint[] GetActiveTcpListeners() => Array.Empty<IPEndPoint>();
        public virtual IPEndPoint[] GetActiveUdpListeners() => Array.Empty<IPEndPoint>();
    }

    public class UnicastIPAddressInformation
    {
        internal UnicastIPAddressInformation(IPAddress address) { Address = address; }
        public virtual IPAddress Address { get; }
        public virtual IPAddress IPv4Mask => Address.AddressFamily == Sockets.AddressFamily.InterNetwork ? new IPAddress(new byte[] { 255, 255, 255, 0 }) : IPAddress.Any;
        public virtual int PrefixLength => Address.AddressFamily == Sockets.AddressFamily.InterNetwork ? 24 : 64;
    }

    public class UnicastIPAddressInformationCollection : List<UnicastIPAddressInformation> { }

    public class IPInterfaceProperties
    {
        readonly UnicastIPAddressInformationCollection _own = new();
        internal IPInterfaceProperties(IEnumerable<IPAddress> addresses) { foreach (var a in addresses) _own.Add(new UnicastIPAddressInformation(a)); }
        public virtual UnicastIPAddressInformationCollection UnicastAddresses => _own;
        public virtual string DnsSuffix => "";
        public virtual bool IsDnsEnabled => true;
    }

    /// <summary>The loopback, and one interface with the addresses this machine's own name has.</summary>
    public class NetworkInterface
    {
        readonly List<IPAddress> _addresses = new();
        public virtual string Name { get; private set; }
        public virtual string Description => Name;
        public virtual string Id => Name;
        public virtual long Speed => -1;
        public virtual bool SupportsMulticast => false;
        public virtual NetworkInterfaceType NetworkInterfaceType { get; private set; }
        public virtual OperationalStatus OperationalStatus => _addresses.Count > 0 ? OperationalStatus.Up : OperationalStatus.Down;
        public virtual IPInterfaceProperties GetIPProperties() => new(_addresses);
        public virtual bool Supports(NetworkInterfaceComponent networkInterfaceComponent) => _addresses.Exists(a => a.AddressFamily == (networkInterfaceComponent == NetworkInterfaceComponent.IPv4 ? Sockets.AddressFamily.InterNetwork : Sockets.AddressFamily.InterNetworkV6));
        public static int LoopbackInterfaceIndex => 1;
        public static int IPv6LoopbackInterfaceIndex => 1;

        public static NetworkInterface[] GetAllNetworkInterfaces()
        {
            var lo = new NetworkInterface { Name = "lo", NetworkInterfaceType = NetworkInterfaceType.Loopback };
            lo._addresses.Add(IPAddress.Loopback);
            var net = new NetworkInterface { Name = "eth0", NetworkInterfaceType = NetworkInterfaceType.Ethernet };
            try { foreach (var a in Dns.GetHostAddresses(Dns.GetHostName())) if (!IPAddress.IsLoopback(a)) net._addresses.Add(a); }
            catch (Sockets.SocketException) { }
            return new[] { lo, net };
        }

        public static bool GetIsNetworkAvailable() => GetAllNetworkInterfaces()[1].OperationalStatus == OperationalStatus.Up;
    }
}
