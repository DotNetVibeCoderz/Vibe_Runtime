using System.Buffers;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Security.Authentication;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Security
{
    public readonly struct SslApplicationProtocol : IEquatable<SslApplicationProtocol>
    {
        readonly byte[] _name;
        public static readonly SslApplicationProtocol Http3 = new("h3"), Http2 = new("h2"), Http11 = new("http/1.1");

        public SslApplicationProtocol(byte[] protocol)
        {
            ArgumentNullException.ThrowIfNull(protocol);
            if (protocol.Length is 0 or > 255) throw new ArgumentException("The application protocol value is invalid.", nameof(protocol));
            _name = (byte[])protocol.Clone();
        }
        public SslApplicationProtocol(string protocol) : this(Encoding.UTF8.GetBytes(protocol ?? throw new ArgumentNullException(nameof(protocol)))) { }

        internal static SslApplicationProtocol Of(byte[] name) => name == null || name.Length == 0 ? default : new(name);
        public ReadOnlyMemory<byte> Protocol => _name;
        public bool Equals(SslApplicationProtocol other) => Protocol.Span.SequenceEqual(other.Protocol.Span);
        public override bool Equals(object obj) => obj is SslApplicationProtocol p && Equals(p);
        public override int GetHashCode()
        {
            int hash = 0;
            if (_name != null) foreach (byte b in _name) hash = ((hash << 5) + hash) ^ b;
            return hash;
        }
        public override string ToString() => _name == null ? "" : Encoding.UTF8.GetString(_name);
        public static bool operator ==(SslApplicationProtocol left, SslApplicationProtocol right) => left.Equals(right);
        public static bool operator !=(SslApplicationProtocol left, SslApplicationProtocol right) => !left.Equals(right);
    }

    public readonly struct SslClientHelloInfo
    {
        public SslClientHelloInfo(string serverName, SslProtocols sslProtocols) { ServerName = serverName; SslProtocols = sslProtocols; }
        public string ServerName { get; }
        public SslProtocols SslProtocols { get; }
    }

    public sealed class CipherSuitesPolicy
    {
        readonly List<TlsCipherSuite> _allowed;
        [CLSCompliant(false)]
        public CipherSuitesPolicy(IEnumerable<TlsCipherSuite> allowedCipherSuites) { _allowed = new(allowedCipherSuites ?? throw new ArgumentNullException(nameof(allowedCipherSuites))); }
        [CLSCompliant(false)]
        public IEnumerable<TlsCipherSuite> AllowedCipherSuites => _allowed;
    }

    public sealed class SslCertificateTrust
    {
        internal X509Certificate2Collection List;
        public static SslCertificateTrust CreateForX509Store(X509Store store, bool sendTrustInHandshake = false) => new() { List = store.Certificates };
        public static SslCertificateTrust CreateForX509Collection(X509Certificate2Collection trustList, bool sendTrustInHandshake = false) => new() { List = trustList };
    }

    public class SslStreamCertificateContext
    {
        SslStreamCertificateContext(X509Certificate2 target, List<X509Certificate2> between) { TargetCertificate = target; IntermediateCertificates = new(between); }
        public X509Certificate2 TargetCertificate { get; }
        public ReadOnlyCollection<X509Certificate2> IntermediateCertificates { get; }

        public static SslStreamCertificateContext Create(X509Certificate2 target, X509Certificate2Collection additionalCertificates, bool offline) => Create(target, additionalCertificates, offline, null);
        public static SslStreamCertificateContext Create(X509Certificate2 target, X509Certificate2Collection additionalCertificates, bool offline = false, SslCertificateTrust trust = null)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (!target.HasPrivateKey) throw new NotSupportedException("The server mode SSL must use a certificate with the associated private key.");
            var between = new List<X509Certificate2>();
            // From the certificate up, each the issuer of the one before.
            for (X509Certificate2 at = target; additionalCertificates != null && at.Subject != at.Issuer;)
            {
                X509Certificate2 next = null;
                foreach (var c in additionalCertificates) if (c.Subject == at.Issuer) next = c;
                if (next == null || next.Subject == next.Issuer || between.Contains(next)) break;
                between.Add(at = next);
            }
            return new(target, between);
        }
    }

    public class SslClientAuthenticationOptions
    {
        public bool AllowRenegotiation { get; set; } = true;
        public bool AllowTlsResume { get; set; } = true;
        public LocalCertificateSelectionCallback LocalCertificateSelectionCallback { get; set; }
        public RemoteCertificateValidationCallback RemoteCertificateValidationCallback { get; set; }
        public List<SslApplicationProtocol> ApplicationProtocols { get; set; }
        public string TargetHost { get; set; }
        public X509CertificateCollection ClientCertificates { get; set; }
        public SslStreamCertificateContext ClientCertificateContext { get; set; }
        public X509RevocationMode CertificateRevocationCheckMode { get; set; }
        public EncryptionPolicy EncryptionPolicy { get; set; }
        public SslProtocols EnabledSslProtocols { get; set; }
        public CipherSuitesPolicy CipherSuitesPolicy { get; set; }
        public X509ChainPolicy CertificateChainPolicy { get; set; }
        public bool AllowRsaPssPadding { get; set; } = true;
        public bool AllowRsaPkcs1Padding { get; set; } = true;
    }

    public class SslServerAuthenticationOptions
    {
        public bool AllowRenegotiation { get; set; }
        public bool AllowTlsResume { get; set; } = true;
        public bool ClientCertificateRequired { get; set; }
        public List<SslApplicationProtocol> ApplicationProtocols { get; set; }
        public RemoteCertificateValidationCallback RemoteCertificateValidationCallback { get; set; }
        public ServerCertificateSelectionCallback ServerCertificateSelectionCallback { get; set; }
        public X509Certificate ServerCertificate { get; set; }
        public SslStreamCertificateContext ServerCertificateContext { get; set; }
        public SslProtocols EnabledSslProtocols { get; set; }
        public X509RevocationMode CertificateRevocationCheckMode { get; set; }
        public EncryptionPolicy EncryptionPolicy { get; set; }
        public CipherSuitesPolicy CipherSuitesPolicy { get; set; }
        public X509ChainPolicy CertificateChainPolicy { get; set; }
        public bool AllowRsaPssPadding { get; set; } = true;
        public bool AllowRsaPkcs1Padding { get; set; } = true;
    }

    public abstract class AuthenticatedStream : Stream
    {
        readonly Stream _inner;
        readonly bool _leaveOpen;
        protected AuthenticatedStream(Stream innerStream, bool leaveInnerStreamOpen)
        {
            ArgumentNullException.ThrowIfNull(innerStream);
            if (!innerStream.CanRead || !innerStream.CanWrite) throw new ArgumentException("The stream has to be read/write.", nameof(innerStream));
            (_inner, _leaveOpen) = (innerStream, leaveInnerStreamOpen);
        }
        public bool LeaveInnerStreamOpen => _leaveOpen;
        protected Stream InnerStream => _inner;
        public abstract bool IsAuthenticated { get; }
        public abstract bool IsMutuallyAuthenticated { get; }
        public abstract bool IsEncrypted { get; }
        public abstract bool IsSigned { get; }
        public abstract bool IsServer { get; }
        protected override void Dispose(bool disposing)
        {
            if (!disposing) return;
            if (_leaveOpen) _inner.Flush(); else _inner.Dispose();
        }
        public override ValueTask DisposeAsync() => _leaveOpen ? new ValueTask(_inner.FlushAsync()) : _inner.DisposeAsync();
    }

    public class NegotiateAuthenticationClientOptions
    {
        public string Package { get; set; } = "Negotiate";
        public NetworkCredential Credential { get; set; } = CredentialCache.DefaultNetworkCredentials;
        public string TargetName { get; set; }
        public ChannelBinding Binding { get; set; }
        public ProtectionLevel RequiredProtectionLevel { get; set; }
        public bool RequireMutualAuthentication { get; set; }
        public TokenImpersonationLevel AllowedImpersonationLevel { get; set; }
    }

    public class NegotiateAuthenticationServerOptions
    {
        public string Package { get; set; } = "Negotiate";
        public NetworkCredential Credential { get; set; } = CredentialCache.DefaultNetworkCredentials;
        public ChannelBinding Binding { get; set; }
        public ProtectionLevel RequiredProtectionLevel { get; set; }
        public TokenImpersonationLevel RequiredImpersonationLevel { get; set; }
    }

    /// <summary>Kerberos and NTLM: neither is here, and it says so as .NET does
    /// on a machine without them.</summary>
    public sealed class NegotiateAuthentication : IDisposable
    {
        public NegotiateAuthentication(NegotiateAuthenticationClientOptions clientOptions) { ArgumentNullException.ThrowIfNull(clientOptions); (Package, TargetName) = (clientOptions.Package, clientOptions.TargetName); }
        public NegotiateAuthentication(NegotiateAuthenticationServerOptions serverOptions) { ArgumentNullException.ThrowIfNull(serverOptions); (Package, IsServer) = (serverOptions.Package, true); }
        public bool IsAuthenticated => false;
        public ProtectionLevel ProtectionLevel => ProtectionLevel.None;
        public bool IsSigned => false;
        public bool IsEncrypted => false;
        public bool IsMutuallyAuthenticated => false;
        public bool IsServer { get; }
        public string Package { get; }
        public string TargetName { get; }
        public IIdentity RemoteIdentity => throw new InvalidOperationException("This operation is only allowed using a successfully authenticated context.");
        public TokenImpersonationLevel ImpersonationLevel => TokenImpersonationLevel.None;
        public void Dispose() { }
        public byte[] GetOutgoingBlob(ReadOnlySpan<byte> incomingBlob, out NegotiateAuthenticationStatusCode statusCode) { statusCode = NegotiateAuthenticationStatusCode.Unsupported; return null; }
        public string GetOutgoingBlob(string incomingBlob, out NegotiateAuthenticationStatusCode statusCode) { statusCode = NegotiateAuthenticationStatusCode.Unsupported; return null; }
        static Exception No() => new InvalidOperationException("This operation is only allowed using a successfully authenticated context.");
        public NegotiateAuthenticationStatusCode Wrap(ReadOnlySpan<byte> input, IBufferWriter<byte> outputWriter, bool requestEncryption, out bool isEncrypted) => throw No();
        public NegotiateAuthenticationStatusCode Unwrap(ReadOnlySpan<byte> input, IBufferWriter<byte> outputWriter, out bool wasEncrypted) => throw No();
        public NegotiateAuthenticationStatusCode UnwrapInPlace(Span<byte> input, out int unwrappedOffset, out int unwrappedLength, out bool wasEncrypted) => throw No();
        public void ComputeIntegrityCheck(ReadOnlySpan<byte> message, IBufferWriter<byte> signatureWriter) => throw No();
        public bool VerifyIntegrityCheck(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature) => throw No();
    }

    public class SslStream : AuthenticatedStream
    {
        readonly RemoteCertificateValidationCallback _validate;
        readonly LocalCertificateSelectionCallback _select;
        bool _authenticated = false, _server = false;

        public SslStream(Stream innerStream) : this(innerStream, false, null, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen) : this(innerStream, leaveInnerStreamOpen, null, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback) : this(innerStream, leaveInnerStreamOpen, userCertificateValidationCallback, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback, LocalCertificateSelectionCallback userCertificateSelectionCallback) : base(innerStream, leaveInnerStreamOpen) { (_validate, _select) = (userCertificateValidationCallback, userCertificateSelectionCallback); }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback, LocalCertificateSelectionCallback userCertificateSelectionCallback, EncryptionPolicy encryptionPolicy) : this(innerStream, leaveInnerStreamOpen, userCertificateValidationCallback, userCertificateSelectionCallback) { }

        static Exception NotYet() => new PlatformNotSupportedException("TLS is not supported here.");
        void Check() { if (!_authenticated) throw new InvalidOperationException("This operation is only allowed using a successfully authenticated context."); }

        public TransportContext TransportContext => null;
        public override bool IsAuthenticated => _authenticated;
        public override bool IsMutuallyAuthenticated => false;
        public override bool IsEncrypted => _authenticated;
        public override bool IsSigned => _authenticated;
        public override bool IsServer => _server;
        public virtual SslProtocols SslProtocol => SslProtocols.None;
        public virtual bool CheckCertRevocationStatus => false;
        public virtual X509Certificate LocalCertificate => null;
        public virtual X509Certificate RemoteCertificate => null;
        public SslApplicationProtocol NegotiatedApplicationProtocol => default;
        [CLSCompliant(false)]
        public virtual TlsCipherSuite NegotiatedCipherSuite { get { Check(); return 0; } }
        public virtual CipherAlgorithmType CipherAlgorithm => CipherAlgorithmType.None;
        public virtual int CipherStrength => 0;
        public virtual HashAlgorithmType HashAlgorithm => HashAlgorithmType.None;
        public virtual int HashStrength => 0;
        public virtual ExchangeAlgorithmType KeyExchangeAlgorithm => ExchangeAlgorithmType.None;
        public virtual int KeyExchangeStrength => 0;
        public string TargetHostName => "";
        public override bool CanSeek => false;
        public override bool CanRead => _authenticated && InnerStream.CanRead;
        public override bool CanTimeout => InnerStream.CanTimeout;
        public override bool CanWrite => _authenticated && InnerStream.CanWrite;
        public override int ReadTimeout { get => InnerStream.ReadTimeout; set => InnerStream.ReadTimeout = value; }
        public override int WriteTimeout { get => InnerStream.WriteTimeout; set => InnerStream.WriteTimeout = value; }
        public override long Length => InnerStream.Length;
        public override long Position { get => InnerStream.Position; set => throw new NotSupportedException("This stream does not support seek operations."); }
        public override void SetLength(long value) => InnerStream.SetLength(value);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("This stream does not support seek operations.");
        public override void Flush() => InnerStream.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => InnerStream.FlushAsync(cancellationToken);

        public virtual void AuthenticateAsClient(string targetHost) => AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = targetHost });
        public virtual void AuthenticateAsClient(string targetHost, X509CertificateCollection clientCertificates, bool checkCertificateRevocation) => AuthenticateAsClient(targetHost, clientCertificates, SslProtocols.None, checkCertificateRevocation);
        public virtual void AuthenticateAsClient(string targetHost, X509CertificateCollection clientCertificates, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsClient(ClientOptions(targetHost, clientCertificates, enabledSslProtocols, checkCertificateRevocation));
        public void AuthenticateAsClient(SslClientAuthenticationOptions sslClientAuthenticationOptions) => AuthenticateAsClientAsync(sslClientAuthenticationOptions).GetAwaiter().GetResult();
        public virtual Task AuthenticateAsClientAsync(string targetHost) => AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = targetHost });
        public virtual Task AuthenticateAsClientAsync(string targetHost, X509CertificateCollection clientCertificates, bool checkCertificateRevocation) => AuthenticateAsClientAsync(targetHost, clientCertificates, SslProtocols.None, checkCertificateRevocation);
        public virtual Task AuthenticateAsClientAsync(string targetHost, X509CertificateCollection clientCertificates, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsClientAsync(ClientOptions(targetHost, clientCertificates, enabledSslProtocols, checkCertificateRevocation));
        public Task AuthenticateAsClientAsync(SslClientAuthenticationOptions sslClientAuthenticationOptions, CancellationToken cancellationToken = default) => Task.FromException(NotYet());

        static SslClientAuthenticationOptions ClientOptions(string host, X509CertificateCollection own, SslProtocols protocols, bool revoked) =>
            new() { TargetHost = host, ClientCertificates = own, EnabledSslProtocols = protocols, CertificateRevocationCheckMode = revoked ? X509RevocationMode.Online : X509RevocationMode.NoCheck };
        static SslServerAuthenticationOptions ServerOptions(X509Certificate own, bool ask, SslProtocols protocols, bool revoked) =>
            new() { ServerCertificate = own, ClientCertificateRequired = ask, EnabledSslProtocols = protocols, CertificateRevocationCheckMode = revoked ? X509RevocationMode.Online : X509RevocationMode.NoCheck };

        public virtual void AuthenticateAsServer(X509Certificate serverCertificate) => AuthenticateAsServer(serverCertificate, false, SslProtocols.None, false);
        public virtual void AuthenticateAsServer(X509Certificate serverCertificate, bool clientCertificateRequired, bool checkCertificateRevocation) => AuthenticateAsServer(serverCertificate, clientCertificateRequired, SslProtocols.None, checkCertificateRevocation);
        public virtual void AuthenticateAsServer(X509Certificate serverCertificate, bool clientCertificateRequired, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsServer(ServerOptions(serverCertificate, clientCertificateRequired, enabledSslProtocols, checkCertificateRevocation));
        public void AuthenticateAsServer(SslServerAuthenticationOptions sslServerAuthenticationOptions) => AuthenticateAsServerAsync(sslServerAuthenticationOptions).GetAwaiter().GetResult();
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate) => AuthenticateAsServerAsync(serverCertificate, false, SslProtocols.None, false);
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate, bool clientCertificateRequired, bool checkCertificateRevocation) => AuthenticateAsServerAsync(serverCertificate, clientCertificateRequired, SslProtocols.None, checkCertificateRevocation);
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate, bool clientCertificateRequired, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsServerAsync(ServerOptions(serverCertificate, clientCertificateRequired, enabledSslProtocols, checkCertificateRevocation));
        public Task AuthenticateAsServerAsync(SslServerAuthenticationOptions sslServerAuthenticationOptions, CancellationToken cancellationToken = default) => Task.FromException(NotYet());
        public Task AuthenticateAsServerAsync(ServerOptionsSelectionCallback optionsCallback, object state, CancellationToken cancellationToken = default) => Task.FromException(NotYet());
        public virtual Task NegotiateClientCertificateAsync(CancellationToken cancellationToken = default) => Task.FromException(NotYet());
        public virtual Task ShutdownAsync() { Check(); return Task.CompletedTask; }

        public override int Read(byte[] buffer, int offset, int count) { Check(); return 0; }
        public void Write(byte[] buffer) => Write(buffer, 0, buffer.Length);
        public override void Write(byte[] buffer, int offset, int count) { Check(); }
    }
}
