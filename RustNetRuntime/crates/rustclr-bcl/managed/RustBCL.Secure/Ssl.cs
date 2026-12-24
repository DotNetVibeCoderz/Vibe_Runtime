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

    public delegate X509Certificate LocalCertificateSelectionCallback(object sender, string targetHost, X509CertificateCollection localCertificates, X509Certificate remoteCertificate, string[] acceptableIssuers);
    public delegate bool RemoteCertificateValidationCallback(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors);
    public delegate X509Certificate ServerCertificateSelectionCallback(object sender, string hostName);
    public delegate ValueTask<SslServerAuthenticationOptions> ServerOptionsSelectionCallback(SslStream stream, SslClientHelloInfo clientHelloInfo, object state, CancellationToken cancellationToken);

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
        internal SslCertificateTrust Trust;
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
            return new(target, between) { Trust = trust };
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

    /// <summary>Kerberos and NTLM take the system's accounts; there are none
    /// here, so it only says that it cannot.</summary>
    public class NegotiateStream : AuthenticatedStream
    {
        const string First = "This operation is only allowed using a successfully authenticated context.";
        bool _failed;
        public NegotiateStream(Stream innerStream) : this(innerStream, false) { }
        public NegotiateStream(Stream innerStream, bool leaveInnerStreamOpen) : base(innerStream, leaveInnerStreamOpen) { }

        Exception No()
        {
            if (_failed) return new InvalidOperationException("Authentication has already failed.");
            _failed = true;
            return new AuthenticationException("Authentication failed, see inner exception.", new PlatformNotSupportedException("Negotiate authentication (Kerberos, NTLM) is not supported on this platform."));
        }

        public virtual void AuthenticateAsClient() => throw No();
        public virtual void AuthenticateAsClient(NetworkCredential credential, string targetName) => throw No();
        public virtual void AuthenticateAsClient(NetworkCredential credential, ChannelBinding binding, string targetName) => throw No();
        public virtual void AuthenticateAsClient(NetworkCredential credential, string targetName, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel allowedImpersonationLevel) => throw No();
        public virtual void AuthenticateAsClient(NetworkCredential credential, ChannelBinding binding, string targetName, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel allowedImpersonationLevel) => throw No();
        public virtual Task AuthenticateAsClientAsync() => Task.FromException(No());
        public virtual Task AuthenticateAsClientAsync(NetworkCredential credential, string targetName) => Task.FromException(No());
        public virtual Task AuthenticateAsClientAsync(NetworkCredential credential, ChannelBinding binding, string targetName) => Task.FromException(No());
        public virtual Task AuthenticateAsClientAsync(NetworkCredential credential, string targetName, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel allowedImpersonationLevel) => Task.FromException(No());
        public virtual Task AuthenticateAsClientAsync(NetworkCredential credential, ChannelBinding binding, string targetName, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel allowedImpersonationLevel) => Task.FromException(No());
        public virtual void AuthenticateAsServer() => throw No();
        public virtual void AuthenticateAsServer(NetworkCredential credential, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel requiredImpersonationLevel) => throw No();
        public virtual Task AuthenticateAsServerAsync() => Task.FromException(No());
        public virtual Task AuthenticateAsServerAsync(NetworkCredential credential, ProtectionLevel requiredProtectionLevel, TokenImpersonationLevel requiredImpersonationLevel) => Task.FromException(No());

        public override bool IsAuthenticated => false;
        public override bool IsMutuallyAuthenticated => false;
        public override bool IsEncrypted => false;
        public override bool IsSigned => false;
        public override bool IsServer => false;
        public virtual TokenImpersonationLevel ImpersonationLevel => throw new InvalidOperationException(First);
        public virtual IIdentity RemoteIdentity => throw new InvalidOperationException(First);
        public override bool CanSeek => false;
        public override bool CanRead => false;
        public override bool CanWrite => false;
        public override bool CanTimeout => InnerStream.CanTimeout;
        public override int ReadTimeout { get => InnerStream.ReadTimeout; set => InnerStream.ReadTimeout = value; }
        public override int WriteTimeout { get => InnerStream.WriteTimeout; set => InnerStream.WriteTimeout = value; }
        public override long Length => InnerStream.Length;
        public override long Position { get => InnerStream.Position; set => throw new NotSupportedException("This stream does not support seek operations."); }
        public override void SetLength(long value) => InnerStream.SetLength(value);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("This stream does not support seek operations.");
        public override void Flush() => InnerStream.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException(First);
        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException(First);
    }
}
