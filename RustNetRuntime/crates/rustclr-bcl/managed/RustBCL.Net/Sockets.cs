using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Sockets
{
    public enum AddressFamily
    {
        Unknown = -1,
        Unspecified = 0,
        Unix = 1,
        InterNetwork = 2,
        InterNetworkV6 = 23,
    }

    public enum SocketType
    {
        Unknown = -1,
        Stream = 1,
        Dgram = 2,
        Raw = 3,
    }

    public enum ProtocolType
    {
        Unknown = -1,
        Unspecified = 0,
        IP = 0,
        Icmp = 1,
        Tcp = 6,
        Udp = 17,
        IcmpV6 = 58,
    }

    public enum SocketError
    {
        SocketError = -1,
        Success = 0,
        OperationAborted = 995,
        IOPending = 997,
        Interrupted = 10004,
        AccessDenied = 10013,
        Fault = 10014,
        InvalidArgument = 10022,
        TooManyOpenSockets = 10024,
        WouldBlock = 10035,
        InProgress = 10036,
        AlreadyInProgress = 10037,
        NotSocket = 10038,
        DestinationAddressRequired = 10039,
        MessageSize = 10040,
        ProtocolType = 10041,
        ProtocolOption = 10042,
        ProtocolNotSupported = 10043,
        SocketNotSupported = 10044,
        OperationNotSupported = 10045,
        ProtocolFamilyNotSupported = 10046,
        AddressFamilyNotSupported = 10047,
        AddressAlreadyInUse = 10048,
        AddressNotAvailable = 10049,
        NetworkDown = 10050,
        NetworkUnreachable = 10051,
        NetworkReset = 10052,
        ConnectionAborted = 10053,
        ConnectionReset = 10054,
        NoBufferSpaceAvailable = 10055,
        IsConnected = 10056,
        NotConnected = 10057,
        Shutdown = 10058,
        TimedOut = 10060,
        ConnectionRefused = 10061,
        HostDown = 10064,
        HostUnreachable = 10065,
        ProcessLimit = 10067,
        SystemNotReady = 10091,
        VersionNotSupported = 10092,
        NotInitialized = 10093,
        Disconnecting = 10101,
        TypeNotFound = 10109,
        HostNotFound = 11001,
        TryAgain = 11002,
        NoRecovery = 11003,
        NoData = 11004,
    }

    [Flags]
    public enum SocketFlags
    {
        None = 0,
        OutOfBand = 1,
        Peek = 2,
        DontRoute = 4,
    }

    public enum SocketShutdown
    {
        Receive = 0,
        Send = 1,
        Both = 2,
    }

    public enum SelectMode
    {
        SelectRead = 0,
        SelectWrite = 1,
        SelectError = 2,
    }

    public enum SocketOptionLevel
    {
        IP = 0,
        Tcp = 6,
        Udp = 17,
        IPv6 = 41,
        Socket = 65535,
    }

    public enum SocketOptionName
    {
        Debug = 1,
        AcceptConnection = 2,
        ReuseAddress = 4,
        KeepAlive = 8,
        DontRoute = 16,
        Broadcast = 32,
        Linger = 128,
        NoDelay = 1,
        SendBuffer = 4097,
        ReceiveBuffer = 4098,
        SendTimeout = 4101,
        ReceiveTimeout = 4102,
        ExclusiveAddressUse = -5,
    }

    /// <summary>A socket operation failed; <see cref="SocketErrorCode"/> says how.</summary>
    public class SocketException : System.ComponentModel.Win32Exception
    {
        public SocketException() : this((int)SocketError.SocketError) { }
        public SocketException(int errorCode) : this(errorCode, Describe(errorCode)) { }
        public SocketException(int errorCode, string message) : base(errorCode, message) { }

        public override int ErrorCode => NativeErrorCode;
        public SocketError SocketErrorCode => (SocketError)NativeErrorCode;

        internal static string Describe(int code)
        {
            switch ((SocketError)code)
            {
                case SocketError.ConnectionRefused: return "No connection could be made because the target machine actively refused it.";
                case SocketError.ConnectionReset: return "An existing connection was forcibly closed by the remote host.";
                case SocketError.ConnectionAborted: return "An established connection was aborted.";
                case SocketError.TimedOut: return "A connection attempt failed because the connected party did not properly respond after a period of time.";
                case SocketError.HostNotFound: return "No such host is known.";
                case SocketError.AddressAlreadyInUse: return "Only one usage of each socket address (protocol/network address/port) is normally permitted.";
                case SocketError.NotConnected: return "A request to send or receive data was disallowed because the socket is not connected.";
                case SocketError.OperationNotSupported: return "The operation is not supported: this host has no network stack.";
                case SocketError.NetworkUnreachable: return "A socket operation was attempted to an unreachable network.";
                case SocketError.HostUnreachable: return "A socket operation was attempted to an unreachable host.";
                case SocketError.OperationAborted: return "The I/O operation has been aborted because of either a thread exit or an application request.";
                case SocketError.Interrupted: return "A blocking operation was interrupted by a call to WSACancelBlockingCall.";
                case SocketError.AddressFamilyNotSupported: return "An address incompatible with the requested protocol was used.";
                case SocketError.AddressNotAvailable: return "The requested address is not valid in its context.";
                case SocketError.NoData: return "The requested name is valid, but no data of the requested type was found.";
                case SocketError.AccessDenied: return "An attempt was made to access a socket in a way forbidden by its access permissions.";
                default: return "A socket operation failed (" + code + ").";
            }
        }
    }

    /// <summary>The host's socket operations (Host::socket in RustCLR).</summary>
    internal static class SocketPal
    {
        // Every call answers a long: >= 0 a result, -1 timed out, any other
        // negative value is -(SocketError); -2 stands for SocketError.SocketError.
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern byte[] Resolve(string name);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern string HostName();
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Connect(byte[] addr, int port, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Listen(byte[] addr, int port, int backlog);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Accept(long h, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long UdpBind(byte[] addr, int port);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Send(long h, byte[] buffer, int offset, int count);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Recv(long h, byte[] buffer, int offset, int count, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long SendTo(long h, byte[] addr, int port, byte[] buffer, int offset, int count);
        /// <summary>`from` (19 bytes) receives: address length, 16 address bytes, port high, port low.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long RecvFrom(long h, byte[] buffer, int offset, int count, int timeoutMs, byte[] from);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Available(long h);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Poll(long h, bool write, int timeoutMs);
        /// <summary>Waits until something happened on a socket since `seen`; the number of now. -1: it did.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Activity(long seen, int timeoutMs);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Shutdown(long h, int how);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long Close(long h);
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long NoDelay(long h, bool on);
        /// <summary>Same layout as RecvFrom's `from`.</summary>
        [MethodImpl(MethodImplOptions.InternalCall)] internal static extern long EndPoint(long h, bool remote, byte[] into);

        internal const long TimedOut = -1;

        internal static long Check(long r)
        {
            if (r >= 0 || r == TimedOut) return r;
            int code = r == -2 ? (int)SocketError.SocketError : (int)-r;
            throw new SocketException(code);
        }

        internal static IPEndPoint Decode(byte[] b)
        {
            int len = b[0];
            var a = new byte[len];
            Array.Copy(b, 1, a, 0, len);
            return new IPEndPoint(new IPAddress(a), b[17] << 8 | b[18]);
        }
    }

    /// <summary>A TCP or UDP socket over the host's network stack.</summary>
    public partial class Socket : IDisposable
    {
        private long _h;
        private bool _listening, _connected, _disposed, _noDelay;
        private AddressFamily _family;
        private int _recvTimeout, _sendTimeout;
        private IPEndPoint _bound;

        public Socket(SocketType socketType, ProtocolType protocolType)
            : this(AddressFamily.InterNetworkV6, socketType, protocolType) { DualMode = true; }

        public Socket(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType)
        {
            if (socketType != SocketType.Stream && socketType != SocketType.Dgram)
                throw new SocketException((int)SocketError.OperationNotSupported);
            if (addressFamily != AddressFamily.InterNetwork && addressFamily != AddressFamily.InterNetworkV6)
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);
            _family = addressFamily;
            SocketType = socketType;
            ProtocolType = protocolType == ProtocolType.Unspecified
                ? (socketType == SocketType.Stream ? ProtocolType.Tcp : ProtocolType.Udp)
                : protocolType;
        }

        private Socket(long handle, AddressFamily family)
        {
            _h = handle;
            _connected = true;
            _family = family;
            SocketType = SocketType.Stream;
            ProtocolType = ProtocolType.Tcp;
        }

        public AddressFamily AddressFamily => _family;
        public SocketType SocketType { get; }
        public ProtocolType ProtocolType { get; }
        public bool DualMode { get; set; }
        public bool Blocking { get; set; } = true;
        public bool Connected => _connected && !_disposed;
        public bool IsBound => _h != 0 || _bound != null;
        public bool ExclusiveAddressUse { get; set; }
        public bool EnableBroadcast { get; set; }
        public int ReceiveBufferSize { get; set; } = 65536;
        public int SendBufferSize { get; set; } = 65536;
        public short Ttl { get; set; } = 64;
        public LingerOption LingerState { get; set; } = new LingerOption(false, 0);
        public IntPtr Handle => (IntPtr)_h;

        public bool NoDelay
        {
            get => _noDelay;
            set { _noDelay = value; if (_h != 0) SocketPal.NoDelay(_h, value); }
        }

        /// <summary>Milliseconds; 0 or -1 = no timeout.</summary>
        public int ReceiveTimeout { get => _recvTimeout; set => _recvTimeout = value < 0 ? 0 : value; }
        public int SendTimeout { get => _sendTimeout; set => _sendTimeout = value < 0 ? 0 : value; }

        public int Available
        {
            get
            {
                ThrowIfDisposed();
                return _h == 0 ? 0 : (int)SocketPal.Check(SocketPal.Available(_h));
            }
        }

        public EndPoint LocalEndPoint => _h == 0 ? null : Query(false);
        public EndPoint RemoteEndPoint => _connected ? Query(true) : null;

        private EndPoint Query(bool remote)
        {
            var b = new byte[19];
            return SocketPal.EndPoint(_h, remote, b) < 0 ? null : SocketPal.Decode(b);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
        }

        private static int Wait(int ms) => ms <= 0 ? -1 : ms;

        private static byte[] Bytes(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4().GetAddressBytes() : a.GetAddressBytes();

        private IPEndPoint Resolve(EndPoint ep, out string host)
        {
            host = null;
            if (ep == null) throw new ArgumentNullException("remoteEP");
            if (ep is IPEndPoint ip) return ip;
            if (ep is DnsEndPoint dns)
            {
                host = dns.Host;
                return new IPEndPoint(Dns.GetHostAddresses(dns.Host)[0], dns.Port);
            }
            throw new ArgumentException("Unsupported endpoint type.", "remoteEP");
        }

        public void Bind(EndPoint localEP)
        {
            ThrowIfDisposed();
            string _;
            _bound = Resolve(localEP, out _);
            // The host has no socket that is bound and does not listen yet: a
            // stream socket listens from here on, and Listen allows Accept.
            _h = SocketPal.Check(SocketType == SocketType.Dgram
                ? SocketPal.UdpBind(Bytes(_bound.Address), _bound.Port)
                : SocketPal.Listen(Bytes(_bound.Address), _bound.Port, 128));
        }

        public void Listen() => Listen(128);

        public void Listen(int backlog)
        {
            ThrowIfDisposed();
            if (_h == 0) Bind(new IPEndPoint(IPAddress.Any, 0));
            _listening = true;
        }

        public Socket Accept()
        {
            ThrowIfDisposed();
            if (!_listening) throw new InvalidOperationException("You must call the Listen method before performing this operation.");
            long r;
            // in pieces: closing the socket ends the wait
            while ((r = SocketPal.Accept(_h, 250)) == SocketPal.TimedOut && !_disposed) { }
            if (_disposed) throw new SocketException((int)SocketError.Interrupted);
            return new Socket(SocketPal.Check(r), AddressFamily);
        }

        public void Connect(EndPoint remoteEP)
        {
            ThrowIfDisposed();
            string host;
            var ep = Resolve(remoteEP, out host);
            Connect(ep.Address, ep.Port);
        }

        public void Connect(IPAddress address, int port)
        {
            ThrowIfDisposed();
            if (address == null) throw new ArgumentNullException("address");
            if (SocketType == SocketType.Dgram)
            {
                if (_h == 0) Bind(new IPEndPoint(address.AddressFamily == AddressFamily.InterNetworkV6 && !address.IsIPv4MappedToIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
                _peer = new IPEndPoint(address, port);
                _connected = true;
                return;
            }
            long r = SocketPal.Connect(Bytes(address), port, Wait(_sendTimeout));
            if (r == SocketPal.TimedOut) throw new SocketException((int)SocketError.TimedOut);
            SocketPal.Check(r);
            if (_disposed) { SocketPal.Close(r); throw new ObjectDisposedException(GetType().FullName); }
            if (_h != 0) SocketPal.Close(_h); // it was bound to an address of ours
            _h = r;
            _connected = true;
            if (_noDelay) SocketPal.NoDelay(_h, true);
        }

        public void Connect(IPAddress[] addresses, int port)
        {
            if (addresses == null) throw new ArgumentNullException("addresses");
            SocketException last = null;
            foreach (var a in addresses)
            {
                try { Connect(a, port); return; }
                catch (SocketException e) { last = e; }
            }
            throw last ?? new SocketException((int)SocketError.HostNotFound);
        }

        public void Connect(string host, int port) => Connect(Dns.GetHostAddresses(host), port);

        private IPEndPoint _peer;



        public int Send(byte[] buffer) => Send(buffer, 0, buffer.Length, SocketFlags.None);
        public int Send(byte[] buffer, SocketFlags socketFlags) => Send(buffer, 0, buffer.Length, socketFlags);
        public int Send(byte[] buffer, int size, SocketFlags socketFlags) => Send(buffer, 0, size, socketFlags);

        public int Send(byte[] buffer, int offset, int size, SocketFlags socketFlags)
        {
            ThrowIfDisposed();
            CheckRange(buffer, offset, size);
            if (SocketType == SocketType.Dgram && _peer != null) return SendTo(buffer, offset, size, socketFlags, _peer);
            if (!_connected) throw new SocketException((int)SocketError.NotConnected);
            int sent = 0;
            while (sent < size)
            {
                long n = SocketPal.Check(SocketPal.Send(_h, buffer, offset + sent, size - sent));
                if (n <= 0) break;
                sent += (int)n;
            }
            return sent;
        }

        public int Receive(byte[] buffer) => Receive(buffer, 0, buffer.Length, SocketFlags.None);
        public int Receive(byte[] buffer, SocketFlags socketFlags) => Receive(buffer, 0, buffer.Length, socketFlags);
        public int Receive(byte[] buffer, int size, SocketFlags socketFlags) => Receive(buffer, 0, size, socketFlags);

        public int Receive(byte[] buffer, int offset, int size, SocketFlags socketFlags)
        {
            ThrowIfDisposed();
            CheckRange(buffer, offset, size);
            if (_h == 0) throw new SocketException((int)SocketError.NotConnected);
            if (size == 0) return 0;
            long n = SocketPal.Recv(_h, buffer, offset, size, Wait(_recvTimeout));
            if (n == SocketPal.TimedOut) throw new SocketException((int)SocketError.TimedOut);
            return (int)SocketPal.Check(n);
        }



        public int SendTo(byte[] buffer, EndPoint remoteEP) => SendTo(buffer, 0, buffer.Length, SocketFlags.None, remoteEP);
        public int SendTo(byte[] buffer, SocketFlags socketFlags, EndPoint remoteEP) => SendTo(buffer, 0, buffer.Length, socketFlags, remoteEP);
        public int SendTo(byte[] buffer, int size, SocketFlags socketFlags, EndPoint remoteEP) => SendTo(buffer, 0, size, socketFlags, remoteEP);

        public int SendTo(byte[] buffer, int offset, int size, SocketFlags socketFlags, EndPoint remoteEP)
        {
            ThrowIfDisposed();
            CheckRange(buffer, offset, size);
            string host;
            var ep = Resolve(remoteEP, out host);
            if (_h == 0) Bind(new IPEndPoint(ep.Address.AddressFamily == AddressFamily.InterNetworkV6 && !ep.Address.IsIPv4MappedToIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
            return (int)SocketPal.Check(SocketPal.SendTo(_h, Bytes(ep.Address), ep.Port, buffer, offset, size));
        }

        public int ReceiveFrom(byte[] buffer, ref EndPoint remoteEP) => ReceiveFrom(buffer, 0, buffer.Length, SocketFlags.None, ref remoteEP);
        public int ReceiveFrom(byte[] buffer, SocketFlags socketFlags, ref EndPoint remoteEP) => ReceiveFrom(buffer, 0, buffer.Length, socketFlags, ref remoteEP);

        public int ReceiveFrom(byte[] buffer, int offset, int size, SocketFlags socketFlags, ref EndPoint remoteEP)
        {
            ThrowIfDisposed();
            CheckRange(buffer, offset, size);
            if (_h == 0) throw new InvalidOperationException("You must call the Bind method before performing this operation.");
            var from = new byte[19];
            long n = SocketPal.RecvFrom(_h, buffer, offset, size, Wait(_recvTimeout), from);
            if (n == SocketPal.TimedOut) throw new SocketException((int)SocketError.TimedOut);
            SocketPal.Check(n);
            remoteEP = SocketPal.Decode(from);
            return (int)n;
        }

        public bool Poll(int microSeconds, SelectMode mode)
        {
            ThrowIfDisposed();
            if (_h == 0) return mode == SelectMode.SelectWrite && SocketType == SocketType.Dgram;
            if (mode == SelectMode.SelectError) return false;
            int ms = microSeconds < 0 ? -1 : microSeconds / 1000;
            return SocketPal.Check(SocketPal.Poll(_h, mode == SelectMode.SelectWrite, ms)) == 1;
        }

        public bool Poll(TimeSpan timeout, SelectMode mode) => Poll((int)(timeout.Ticks / 10), mode);

        /// <summary>Leaves in each list the sockets that are ready, and waits
        /// until there is one.</summary>
        public static void Select(System.Collections.IList checkRead, System.Collections.IList checkWrite, System.Collections.IList checkError, int microSeconds)
        {
            int reads = checkRead?.Count ?? 0, writes = checkWrite?.Count ?? 0, errors = checkError?.Count ?? 0;
            if (reads + writes + errors == 0) throw new ArgumentNullException(null, "At least one of the Socket lists must be non-empty.");
            const int Most = 65536;
            if (reads > Most) throw new ArgumentOutOfRangeException(nameof(checkRead), "The specified argument was out of the range of valid values.");
            if (writes > Most) throw new ArgumentOutOfRangeException(nameof(checkWrite), "The specified argument was out of the range of valid values.");
            if (errors > Most) throw new ArgumentOutOfRangeException(nameof(checkError), "The specified argument was out of the range of valid values.");
            long until = microSeconds < 0 ? long.MaxValue : Environment.TickCount64 + (microSeconds + 999) / 1000;
            while (true)
            {
                long left = until - Environment.TickCount64;
                // One socket is waited for where it is; more take turns.
                int turn = reads + writes == 1 ? left > int.MaxValue / 1000 ? -1 : (int)Math.Max(left, 0) * 1000 : 0;
                bool[] read = Ready(checkRead, SelectMode.SelectRead, turn, out bool any), write = Ready(checkWrite, SelectMode.SelectWrite, turn, out bool also);
                if (any || also || left <= 0)
                {
                    Keep(checkRead, read);
                    Keep(checkWrite, write);
                    Keep(checkError, new bool[errors]);
                    return;
                }
                if (turn == 0) Thread.Sleep(1);
            }
        }

        public static void Select(System.Collections.IList checkRead, System.Collections.IList checkWrite, System.Collections.IList checkError, TimeSpan timeout)
            => Select(checkRead, checkWrite, checkError, timeout == Timeout.InfiniteTimeSpan ? -1 : checked((int)(timeout.Ticks / 10)));

        static bool[] Ready(System.Collections.IList sockets, SelectMode mode, int microSeconds, out bool any)
        {
            any = false;
            if (sockets == null) return null;
            var ready = new bool[sockets.Count];
            for (int i = 0; i < ready.Length; i++)
            {
                if (sockets[i] is not Socket s) throw new ArgumentException("The list must contain only Socket objects.", nameof(sockets));
                any |= ready[i] = s.Poll(microSeconds, mode);
            }
            return ready;
        }

        static void Keep(System.Collections.IList sockets, bool[] ready)
        {
            if (sockets != null) for (int i = ready.Length; --i >= 0;) if (!ready[i]) sockets.RemoveAt(i);
        }

        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, bool optionValue)
        {
            if (optionLevel == SocketOptionLevel.Tcp && optionName == SocketOptionName.NoDelay) NoDelay = optionValue;
        }

        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, int optionValue)
        {
            if (optionName == SocketOptionName.ReceiveTimeout) ReceiveTimeout = optionValue;
            else if (optionName == SocketOptionName.SendTimeout) SendTimeout = optionValue;
            else if (optionLevel == SocketOptionLevel.Tcp && optionName == SocketOptionName.NoDelay) NoDelay = optionValue != 0;
        }

        public void SetSocketOption(SocketOptionLevel optionLevel, SocketOptionName optionName, object optionValue) { }

        public void Shutdown(SocketShutdown how)
        {
            ThrowIfDisposed();
            if (_h != 0) SocketPal.Shutdown(_h, (int)how);
        }

        public void Close() => Dispose();
        public void Close(int timeout) => Dispose();
        public void Disconnect(bool reuseSocket) => Dispose();

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            _connected = false;
            if (_h != 0) SocketPal.Close(_h);
            _h = 0;
        }

        ~Socket() { Dispose(false); }

        internal static void CheckRange(byte[] buffer, int offset, int size)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (offset < 0 || offset > buffer.Length) throw new ArgumentOutOfRangeException("offset");
            if (size < 0 || size > buffer.Length - offset) throw new ArgumentOutOfRangeException("size");
        }
    }

    public class LingerOption
    {
        public LingerOption(bool enable, int seconds) { Enabled = enable; LingerTime = seconds; }
        public bool Enabled { get; set; }
        public int LingerTime { get; set; }
    }

    /// <summary>A stream over a connected stream socket.</summary>
    public class NetworkStream : Stream
    {
        private readonly Socket _socket;
        private readonly bool _owns;
        private bool _disposed;

        public NetworkStream(Socket socket) : this(socket, false) { }
        public NetworkStream(Socket socket, FileAccess access) : this(socket, access, false) { }
        public NetworkStream(Socket socket, FileAccess access, bool ownsSocket) : this(socket, ownsSocket) { }
        public NetworkStream(Socket socket, bool ownsSocket)
        {
            if (socket == null) throw new ArgumentNullException("socket");
            if (!socket.Connected) throw new IOException("The operation is not allowed on non-connected sockets.");
            _socket = socket;
            _owns = ownsSocket;
        }

        public Socket Socket => _socket;
        public virtual bool DataAvailable => !_disposed && _socket.Available > 0;
        public override bool CanRead => !_disposed;
        public override bool CanWrite => !_disposed;
        public override bool CanSeek => false;
        public override bool CanTimeout => true;
        public override long Length => throw new NotSupportedException("This stream does not support seek operations.");
        public override long Position
        {
            get => throw new NotSupportedException("This stream does not support seek operations.");
            set => throw new NotSupportedException("This stream does not support seek operations.");
        }
        public override int ReadTimeout { get => _socket.ReceiveTimeout == 0 ? -1 : _socket.ReceiveTimeout; set => _socket.ReceiveTimeout = value; }
        public override int WriteTimeout { get => _socket.SendTimeout == 0 ? -1 : _socket.SendTimeout; set => _socket.SendTimeout = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { return _socket.Receive(buffer, offset, count, SocketFlags.None); }
            catch (SocketException e) { throw new IOException("Unable to read data from the transport connection: " + e.Message, e); }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { _socket.Send(buffer, offset, count, SocketFlags.None); }
            catch (SocketException e) { throw new IOException("Unable to write data to the transport connection: " + e.Message, e); }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Socket.CheckRange(buffer, offset, count);
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Socket.CheckRange(buffer, offset, count);
            return WriteAsync(new ReadOnlyMemory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { return await _socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false); }
            catch (SocketException e) { throw new IOException("Unable to read data from the transport connection: " + e.Message, e); }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { await _socket.SendAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false); }
            catch (SocketException e) { throw new IOException("Unable to write data to the transport connection: " + e.Message, e); }
        }

        public override int Read(Span<byte> buffer)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { return _socket.Receive(buffer, SocketFlags.None); }
            catch (SocketException e) { throw new IOException("Unable to read data from the transport connection: " + e.Message, e); }
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            try { _socket.Send(buffer, SocketFlags.None); }
            catch (SocketException e) { throw new IOException("Unable to write data to the transport connection: " + e.Message, e); }
        }

        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("This stream does not support seek operations.");
        public override void SetLength(long value) => throw new NotSupportedException("This stream does not support seek operations.");

        public void Close(int timeout) => Dispose();

        protected override void Dispose(bool disposing)
        {
            if (_disposed) return;
            _disposed = true;
            if (_owns) _socket.Dispose();
            base.Dispose(disposing);
        }
    }

    public class TcpClient : IDisposable
    {
        private Socket _socket;
        private NetworkStream _stream;
        private readonly AddressFamily _family;
        private bool _disposed;

        public TcpClient() : this(AddressFamily.InterNetwork) { }
        public TcpClient(AddressFamily family) { _family = family; _socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp); }
        public TcpClient(IPEndPoint localEP) : this(localEP.AddressFamily) { }
        public TcpClient(string hostname, int port) : this() { Connect(hostname, port); }
        internal TcpClient(Socket accepted) { _socket = accepted; _family = accepted.AddressFamily; }

        public Socket Client { get => _socket; set => _socket = value; }
        public bool Connected => _socket != null && _socket.Connected;
        public int Available => _socket == null ? 0 : _socket.Available;
        public bool NoDelay { get => _socket.NoDelay; set => _socket.NoDelay = value; }
        public int ReceiveTimeout { get => _socket.ReceiveTimeout; set => _socket.ReceiveTimeout = value; }
        public int SendTimeout { get => _socket.SendTimeout; set => _socket.SendTimeout = value; }
        public int ReceiveBufferSize { get => _socket.ReceiveBufferSize; set => _socket.ReceiveBufferSize = value; }
        public int SendBufferSize { get => _socket.SendBufferSize; set => _socket.SendBufferSize = value; }
        public bool ExclusiveAddressUse { get; set; }
        public LingerOption LingerState { get => _socket.LingerState; set => _socket.LingerState = value; }
        protected bool Active { get; set; }

        public void Connect(string hostname, int port) { _socket.Connect(hostname, port); Active = true; }
        public void Connect(IPAddress address, int port) { _socket.Connect(address, port); Active = true; }
        public void Connect(IPEndPoint remoteEP) { _socket.Connect(remoteEP); Active = true; }
        public void Connect(IPAddress[] ipAddresses, int port) { _socket.Connect(ipAddresses, port); Active = true; }

        public Task ConnectAsync(string host, int port) => Opened(_socket.ConnectAsync(host, port));
        public Task ConnectAsync(IPAddress address, int port) => Opened(_socket.ConnectAsync(address, port));
        public Task ConnectAsync(IPAddress[] addresses, int port) => Opened(_socket.ConnectAsync(addresses, port));
        public Task ConnectAsync(IPEndPoint remoteEP) => Opened(_socket.ConnectAsync(remoteEP));
        public ValueTask ConnectAsync(string host, int port, CancellationToken cancellationToken) => new(Opened(_socket.ConnectAsync(host, port, cancellationToken).AsTask()));
        public ValueTask ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken) => new(Opened(_socket.ConnectAsync(address, port, cancellationToken).AsTask()));
        public ValueTask ConnectAsync(IPAddress[] addresses, int port, CancellationToken cancellationToken) => new(Opened(_socket.ConnectAsync(addresses, port, cancellationToken).AsTask()));
        public ValueTask ConnectAsync(IPEndPoint remoteEP, CancellationToken cancellationToken) => new(Opened(_socket.ConnectAsync(remoteEP, cancellationToken).AsTask()));
        async Task Opened(Task connecting) { await connecting.ConfigureAwait(false); Active = true; }

        public NetworkStream GetStream()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().FullName);
            if (!Connected) throw new InvalidOperationException("The operation is not allowed on non-connected sockets.");
            return _stream ?? (_stream = new NetworkStream(_socket, true));
        }

        public void Close() => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_stream != null) _stream.Dispose();
            else if (_socket != null) _socket.Dispose();
        }
    }

    public class TcpListener : IDisposable
    {
        private readonly IPEndPoint _local;
        private Socket _server;
        private bool _active;

        public TcpListener(IPEndPoint localEP)
        {
            if (localEP == null) throw new ArgumentNullException("localEP");
            _local = localEP;
            _server = new Socket(localEP.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        }

        public TcpListener(IPAddress localaddr, int port) : this(new IPEndPoint(localaddr, port)) { }

        [Obsolete]
        public TcpListener(int port) : this(IPAddress.Any, port) { }

        public static TcpListener Create(int port) => new TcpListener(IPAddress.IPv6Any, port);

        public Socket Server => _server;
        public EndPoint LocalEndpoint => _active ? _server.LocalEndPoint : _local;
        protected bool Active => _active;
        public bool ExclusiveAddressUse { get; set; }

        public void Start() => Start(128);

        public void Start(int backlog)
        {
            if (_active) return;
            // A listener on IPv6Any (TcpListener.Create) takes IPv4 too here.
            var at = _local.Address.Equals(IPAddress.IPv6Any) ? new IPEndPoint(IPAddress.Any, _local.Port) : _local;
            _server.Bind(at);
            _server.Listen(backlog);
            _active = true;
        }

        public void Stop()
        {
            _server.Dispose();
            _server = new Socket(_local.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            _active = false;
        }

        public bool Pending()
        {
            if (!_active) throw new InvalidOperationException("Not listening. You must call the Start() method before calling this method.");
            return _server.Poll(0, SelectMode.SelectRead);
        }

        public Socket AcceptSocket()
        {
            if (!_active) throw new InvalidOperationException("Not listening. You must call the Start() method before calling this method.");
            return _server.Accept();
        }

        public TcpClient AcceptTcpClient() => new TcpClient(AcceptSocket());

        public Task<Socket> AcceptSocketAsync() => AcceptSocketAsync(CancellationToken.None).AsTask();
        public ValueTask<Socket> AcceptSocketAsync(CancellationToken cancellationToken)
        {
            if (!_active) throw new InvalidOperationException("Not listening. You must call the Start() method before calling this method.");
            return _server.AcceptAsync(cancellationToken);
        }
        public Task<TcpClient> AcceptTcpClientAsync() => AcceptTcpClientAsync(CancellationToken.None).AsTask();
        public async ValueTask<TcpClient> AcceptTcpClientAsync(CancellationToken cancellationToken) => new TcpClient(await AcceptSocketAsync(cancellationToken).ConfigureAwait(false));

        public void Dispose() => Stop();
    }

    public struct UdpReceiveResult
    {
        public UdpReceiveResult(byte[] buffer, IPEndPoint remoteEndPoint) { Buffer = buffer; RemoteEndPoint = remoteEndPoint; }
        public byte[] Buffer { get; }
        public IPEndPoint RemoteEndPoint { get; }
    }

    public class UdpClient : IDisposable
    {
        private Socket _socket;
        private bool _disposed;

        public UdpClient() : this(AddressFamily.InterNetwork) { }
        public UdpClient(AddressFamily family) { _socket = new Socket(family, SocketType.Dgram, ProtocolType.Udp); }
        public UdpClient(int port) : this(port, AddressFamily.InterNetwork) { }
        public UdpClient(int port, AddressFamily family) : this(family)
        {
            _socket.Bind(new IPEndPoint(family == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, port));
        }
        public UdpClient(IPEndPoint localEP) : this(localEP.AddressFamily) { _socket.Bind(localEP); }
        public UdpClient(string hostname, int port) : this() { Connect(hostname, port); }

        public Socket Client { get => _socket; set => _socket = value; }
        public int Available => _socket.Available;
        public bool EnableBroadcast { get => _socket.EnableBroadcast; set => _socket.EnableBroadcast = value; }
        public bool ExclusiveAddressUse { get; set; }
        public short Ttl { get => _socket.Ttl; set => _socket.Ttl = value; }
        protected bool Active { get; set; }

        public void Connect(string hostname, int port) { _socket.Connect(Dns.GetHostAddresses(hostname)[0], port); Active = true; }
        public void Connect(IPAddress addr, int port) { _socket.Connect(addr, port); Active = true; }
        public void Connect(IPEndPoint endPoint) { _socket.Connect(endPoint); Active = true; }

        public void JoinMulticastGroup(IPAddress multicastAddr) => throw new SocketException((int)SocketError.OperationNotSupported);
        public void DropMulticastGroup(IPAddress multicastAddr) => throw new SocketException((int)SocketError.OperationNotSupported);

        public int Send(byte[] dgram, int bytes) => _socket.Send(dgram, 0, bytes, SocketFlags.None);
        public int Send(byte[] dgram, int bytes, IPEndPoint endPoint) =>
            endPoint == null ? Send(dgram, bytes) : _socket.SendTo(dgram, 0, bytes, SocketFlags.None, endPoint);
        public int Send(byte[] dgram, int bytes, string hostname, int port) =>
            hostname == null ? Send(dgram, bytes) : Send(dgram, bytes, new IPEndPoint(Dns.GetHostAddresses(hostname)[0], port));

        public byte[] Receive(ref IPEndPoint remoteEP)
        {
            var buf = new byte[65536];
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int n = _socket.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref from);
            remoteEP = (IPEndPoint)from;
            var data = new byte[n];
            Array.Copy(buf, data, n);
            return data;
        }

        public Task<int> SendAsync(byte[] datagram, int bytes) => Task.Run(() => Send(datagram, bytes));
        public Task<int> SendAsync(byte[] datagram, int bytes, IPEndPoint endPoint) => Task.Run(() => Send(datagram, bytes, endPoint));
        public Task<int> SendAsync(byte[] datagram, int bytes, string hostname, int port) => Task.Run(() => Send(datagram, bytes, hostname, port));

        public ValueTask<int> SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken cancellationToken = default) => _socket.SendAsync(datagram, SocketFlags.None, cancellationToken);
        public ValueTask<int> SendAsync(ReadOnlyMemory<byte> datagram, IPEndPoint endPoint, CancellationToken cancellationToken = default) =>
            endPoint == null ? SendAsync(datagram, cancellationToken) : _socket.SendToAsync(datagram, SocketFlags.None, endPoint, cancellationToken);
        public ValueTask<int> SendAsync(ReadOnlyMemory<byte> datagram, string hostname, int port, CancellationToken cancellationToken = default) =>
            SendAsync(datagram, hostname == null ? null : new IPEndPoint(Dns.GetHostAddresses(hostname)[0], port), cancellationToken);
        public int Send(ReadOnlySpan<byte> datagram) => _socket.Send(datagram, SocketFlags.None);
        public int Send(ReadOnlySpan<byte> datagram, IPEndPoint endPoint) => endPoint == null ? Send(datagram) : _socket.SendTo(datagram, endPoint);
        public int Send(ReadOnlySpan<byte> datagram, string hostname, int port) => Send(datagram, hostname == null ? null : new IPEndPoint(Dns.GetHostAddresses(hostname)[0], port));

        public Task<UdpReceiveResult> ReceiveAsync() => ReceiveAsync(CancellationToken.None).AsTask();
        public async ValueTask<UdpReceiveResult> ReceiveAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[65536];
            var got = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cancellationToken).ConfigureAwait(false);
            return new UdpReceiveResult(buffer.AsSpan(0, got.ReceivedBytes).ToArray(), (IPEndPoint)got.RemoteEndPoint);
        }

        public void Close() => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _socket.Dispose();
        }
    }
}
