using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

// QUIC is not here. `IsSupported` says so, as .NET does on a machine without
// its library, and HTTP goes over TCP.
namespace System.Net.Quic
{
    static class No { public static PlatformNotSupportedException Quic() => new("System.Net.Quic is not supported on this platform."); }

    public sealed class QuicException : IOException
    {
        public QuicException(QuicError error, long? applicationErrorCode, string message) : this(error, applicationErrorCode, message, null) { }
        public QuicException(QuicError error, long? applicationErrorCode, string message, Exception innerException) : base(message, innerException) { QuicError = error; ApplicationErrorCode = applicationErrorCode; }
        public QuicError QuicError { get; }
        public long? ApplicationErrorCode { get; }
        public long? TransportErrorCode => null;
    }

    public sealed class QuicReceiveWindowSizes
    {
        public int Connection { get; set; } = 16 * 1024 * 1024;
        public int LocallyInitiatedBidirectionalStream { get; set; } = 64 * 1024;
        public int RemotelyInitiatedBidirectionalStream { get; set; } = 64 * 1024;
        public int UnidirectionalStream { get; set; } = 64 * 1024;
    }

    public readonly struct QuicStreamCapacityChangedArgs { public int BidirectionalIncrement { get; init; } public int UnidirectionalIncrement { get; init; } }

    public abstract class QuicConnectionOptions
    {
        internal QuicConnectionOptions() { }
        public int MaxInboundBidirectionalStreams { get; set; }
        public int MaxInboundUnidirectionalStreams { get; set; }
        public TimeSpan IdleTimeout { get; set; }
        public TimeSpan KeepAliveInterval { get; set; } = Timeout.InfiniteTimeSpan;
        public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(10);
        public long DefaultStreamErrorCode { get; set; } = -1;
        public long DefaultCloseErrorCode { get; set; } = -1;
        public QuicReceiveWindowSizes InitialReceiveWindowSizes { get; set; } = new();
        public Action<QuicConnection, QuicStreamCapacityChangedArgs> StreamCapacityCallback { get; set; }
    }

    public sealed class QuicClientConnectionOptions : QuicConnectionOptions
    {
        public SslClientAuthenticationOptions ClientAuthenticationOptions { get; set; }
        public EndPoint RemoteEndPoint { get; set; }
        public IPEndPoint LocalEndPoint { get; set; }
    }

    public sealed class QuicServerConnectionOptions : QuicConnectionOptions { public SslServerAuthenticationOptions ServerAuthenticationOptions { get; set; } }

    public sealed class QuicListenerOptions
    {
        public IPEndPoint ListenEndPoint { get; set; }
        public List<SslApplicationProtocol> ApplicationProtocols { get; set; }
        public int ListenBacklog { get; set; }
        public Func<QuicConnection, SslClientHelloInfo, CancellationToken, ValueTask<QuicServerConnectionOptions>> ConnectionOptionsCallback { get; set; }
    }

    public sealed class QuicConnection : IAsyncDisposable
    {
        QuicConnection() { }
        public static bool IsSupported => false;
        public IPEndPoint RemoteEndPoint => throw No.Quic();
        public IPEndPoint LocalEndPoint => throw No.Quic();
        public string TargetHostName => "";
        public X509Certificate RemoteCertificate => null;
        public SslApplicationProtocol NegotiatedApplicationProtocol => default;
        [CLSCompliant(false)]
        public TlsCipherSuite NegotiatedCipherSuite => 0;
        public SslProtocols SslProtocol => 0;
        public static ValueTask<QuicConnection> ConnectAsync(QuicClientConnectionOptions options, CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask<QuicStream> OpenOutboundStreamAsync(QuicStreamType type, CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask<QuicStream> AcceptInboundStreamAsync(CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask CloseAsync(long errorCode, CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask DisposeAsync() => default;
    }

    public sealed class QuicListener : IAsyncDisposable
    {
        QuicListener() { }
        public static bool IsSupported => false;
        public IPEndPoint LocalEndPoint => throw No.Quic();
        public static ValueTask<QuicListener> ListenAsync(QuicListenerOptions options, CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask<QuicConnection> AcceptConnectionAsync(CancellationToken cancellationToken = default) => throw No.Quic();
        public ValueTask DisposeAsync() => default;
    }

    public sealed class QuicStream : Stream
    {
        QuicStream() { }
        public long Id => 0;
        public QuicStreamType Type => 0;
        public Task ReadsClosed => throw No.Quic();
        public Task WritesClosed => throw No.Quic();
        public void Abort(QuicAbortDirection abortDirection, long errorCode) => throw No.Quic();
        public void CompleteWrites() => throw No.Quic();
        public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, bool completeWrites, CancellationToken cancellationToken = default) => throw No.Quic();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw No.Quic();
        public override void Write(byte[] buffer, int offset, int count) => throw No.Quic();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
