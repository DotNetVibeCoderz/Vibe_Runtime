using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RustBCL.Secure;

namespace System.Net.Security
{
    /// <summary>TLS 1.2 and 1.3 over any stream. The records are made and read by the
    /// engine (`tls.rs`); this moves the bytes and decides whom to believe.</summary>
    public class SslStream : AuthenticatedStream
    {
        const string NotYet = "This operation is only allowed using a successfully authenticated context.",
            Cut = "Received an unexpected EOF or 0 bytes from the transport stream.",
            Garbled = "Cannot determine the frame size or a corrupted frame was received.",
            Inner = "Authentication failed, see inner exception.";

        RemoteCertificateValidationCallback _validate;
        LocalCertificateSelectionCallback _select;
        readonly SemaphoreSlim _sending = new(1, 1);
        readonly byte[] _wire = new byte[16 * 1024 + 512];
        long _session;
        int _last, _reading, _writing;
        bool _started, _authenticated, _server, _disposed, _checkRevocation, _said;
        string _target = "";
        ExceptionDispatchInfo _broken;
        X509Certificate2 _remote;
        X509Certificate _local;
        SslApplicationProtocol _protocol;
        SslProtocols _version;
        TlsCipherSuite _suite;

        public SslStream(Stream innerStream) : this(innerStream, false, null, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen) : this(innerStream, leaveInnerStreamOpen, null, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback) : this(innerStream, leaveInnerStreamOpen, userCertificateValidationCallback, null) { }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback, LocalCertificateSelectionCallback userCertificateSelectionCallback) : base(innerStream, leaveInnerStreamOpen) { (_validate, _select) = (userCertificateValidationCallback, userCertificateSelectionCallback); }
        public SslStream(Stream innerStream, bool leaveInnerStreamOpen, RemoteCertificateValidationCallback userCertificateValidationCallback, LocalCertificateSelectionCallback userCertificateSelectionCallback, EncryptionPolicy encryptionPolicy) : this(innerStream, leaveInnerStreamOpen, userCertificateValidationCallback, userCertificateSelectionCallback) { }

        void Check()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _broken?.Throw();
            if (!_authenticated) throw new InvalidOperationException(NotYet);
        }

        // ---- what was agreed on

        sealed class Binding : TransportContext { public override System.Security.Authentication.ExtendedProtection.ChannelBinding GetChannelBinding(System.Security.Authentication.ExtendedProtection.ChannelBindingKind kind) => null; }
        public TransportContext TransportContext => new Binding();
        public override bool IsAuthenticated => _authenticated;
        public override bool IsMutuallyAuthenticated => _authenticated && _local != null && _remote != null;
        public override bool IsEncrypted => _authenticated;
        public override bool IsSigned => _authenticated;
        public override bool IsServer => _server;
        public virtual SslProtocols SslProtocol { get { Check(); return _version; } }
        public virtual bool CheckCertRevocationStatus => _checkRevocation;
        public virtual X509Certificate LocalCertificate { get { Check(); return _local; } }
        public virtual X509Certificate RemoteCertificate { get { Check(); return _remote; } }
        public SslApplicationProtocol NegotiatedApplicationProtocol { get { Check(); return _protocol; } }
        [CLSCompliant(false)]
        public virtual TlsCipherSuite NegotiatedCipherSuite { get { Check(); return _suite; } }
        bool Chacha => (int)_suite is 0x1303 or 0xCCA8 or 0xCCA9;
        bool Long => (int)_suite is 0x1302 or 0xC02C or 0xC030;
        public virtual CipherAlgorithmType CipherAlgorithm { get { Check(); return Chacha ? CipherAlgorithmType.None : Long ? CipherAlgorithmType.Aes256 : CipherAlgorithmType.Aes128; } }
        public virtual int CipherStrength { get { Check(); return Chacha || Long ? 256 : 128; } }
        public virtual HashAlgorithmType HashAlgorithm { get { Check(); return HashAlgorithmType.None; } }
        public virtual int HashStrength { get { Check(); return 0; } }
        public virtual ExchangeAlgorithmType KeyExchangeAlgorithm { get { Check(); return (int)_suite >= 0xC000 ? ExchangeAlgorithmType.DiffieHellman : ExchangeAlgorithmType.None; } }
        public virtual int KeyExchangeStrength { get { Check(); return 0; } }
        public string TargetHostName => _target;

        // ---- a stream

        public override bool CanSeek => false;
        public override bool CanRead => _authenticated && !_disposed && InnerStream.CanRead;
        public override bool CanTimeout => InnerStream.CanTimeout;
        public override bool CanWrite => _authenticated && !_disposed && !_said && InnerStream.CanWrite;
        public override int ReadTimeout { get => InnerStream.ReadTimeout; set => InnerStream.ReadTimeout = value; }
        public override int WriteTimeout { get => InnerStream.WriteTimeout; set => InnerStream.WriteTimeout = value; }
        public override long Length => InnerStream.Length;
        public override long Position { get => InnerStream.Position; set => throw new NotSupportedException("This stream does not support seek operations."); }
        public override void SetLength(long value) => InnerStream.SetLength(value);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("This stream does not support seek operations.");
        public override void Flush() => InnerStream.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => InnerStream.FlushAsync(cancellationToken);

        // ---- the ways to begin

        static SslClientAuthenticationOptions ClientOptions(string host, X509CertificateCollection own, SslProtocols protocols, bool revoked) =>
            new() { TargetHost = host, ClientCertificates = own, EnabledSslProtocols = protocols, CertificateRevocationCheckMode = revoked ? X509RevocationMode.Online : X509RevocationMode.NoCheck };
        static SslServerAuthenticationOptions ServerOptions(X509Certificate own, bool ask, SslProtocols protocols, bool revoked) =>
            new() { ServerCertificate = own ?? throw new ArgumentNullException("serverCertificate"), ClientCertificateRequired = ask, EnabledSslProtocols = protocols, CertificateRevocationCheckMode = revoked ? X509RevocationMode.Online : X509RevocationMode.NoCheck };
        static void Finish(Task t) => t.GetAwaiter().GetResult();

        public virtual void AuthenticateAsClient(string targetHost) => AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = targetHost });
        public virtual void AuthenticateAsClient(string targetHost, X509CertificateCollection clientCertificates, bool checkCertificateRevocation) => AuthenticateAsClient(targetHost, clientCertificates, SslProtocols.None, checkCertificateRevocation);
        public virtual void AuthenticateAsClient(string targetHost, X509CertificateCollection clientCertificates, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsClient(ClientOptions(targetHost, clientCertificates, enabledSslProtocols, checkCertificateRevocation));
        public void AuthenticateAsClient(SslClientAuthenticationOptions sslClientAuthenticationOptions) => Finish(AsClient(true, sslClientAuthenticationOptions, default));
        public virtual Task AuthenticateAsClientAsync(string targetHost) => AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = targetHost });
        public virtual Task AuthenticateAsClientAsync(string targetHost, X509CertificateCollection clientCertificates, bool checkCertificateRevocation) => AuthenticateAsClientAsync(targetHost, clientCertificates, SslProtocols.None, checkCertificateRevocation);
        public virtual Task AuthenticateAsClientAsync(string targetHost, X509CertificateCollection clientCertificates, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsClientAsync(ClientOptions(targetHost, clientCertificates, enabledSslProtocols, checkCertificateRevocation));
        public Task AuthenticateAsClientAsync(SslClientAuthenticationOptions sslClientAuthenticationOptions, CancellationToken cancellationToken = default) => AsClient(false, sslClientAuthenticationOptions, cancellationToken);

        public virtual void AuthenticateAsServer(X509Certificate serverCertificate) => AuthenticateAsServer(serverCertificate, false, SslProtocols.None, false);
        public virtual void AuthenticateAsServer(X509Certificate serverCertificate, bool clientCertificateRequired, bool checkCertificateRevocation) => AuthenticateAsServer(serverCertificate, clientCertificateRequired, SslProtocols.None, checkCertificateRevocation);
        public virtual void AuthenticateAsServer(X509Certificate serverCertificate, bool clientCertificateRequired, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsServer(ServerOptions(serverCertificate, clientCertificateRequired, enabledSslProtocols, checkCertificateRevocation));
        public void AuthenticateAsServer(SslServerAuthenticationOptions sslServerAuthenticationOptions) => Finish(AsServer(true, sslServerAuthenticationOptions ?? throw new ArgumentNullException(nameof(sslServerAuthenticationOptions)), null, null, default));
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate) => AuthenticateAsServerAsync(serverCertificate, false, SslProtocols.None, false);
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate, bool clientCertificateRequired, bool checkCertificateRevocation) => AuthenticateAsServerAsync(serverCertificate, clientCertificateRequired, SslProtocols.None, checkCertificateRevocation);
        public virtual Task AuthenticateAsServerAsync(X509Certificate serverCertificate, bool clientCertificateRequired, SslProtocols enabledSslProtocols, bool checkCertificateRevocation) => AuthenticateAsServerAsync(ServerOptions(serverCertificate, clientCertificateRequired, enabledSslProtocols, checkCertificateRevocation));
        public Task AuthenticateAsServerAsync(SslServerAuthenticationOptions sslServerAuthenticationOptions, CancellationToken cancellationToken = default) => AsServer(false, sslServerAuthenticationOptions ?? throw new ArgumentNullException(nameof(sslServerAuthenticationOptions)), null, null, cancellationToken);
        public Task AuthenticateAsServerAsync(ServerOptionsSelectionCallback optionsCallback, object state, CancellationToken cancellationToken = default) => AsServer(false, null, optionsCallback ?? throw new ArgumentNullException(nameof(optionsCallback)), state, cancellationToken);
        public virtual Task NegotiateClientCertificateAsync(CancellationToken cancellationToken = default) { Check(); return Task.FromException(new PlatformNotSupportedException("A client certificate can only be asked for in the handshake here.")); }

        // ---- the handshake

        void Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _broken?.Throw();
            if (_started) throw new InvalidOperationException(_authenticated ? "This operation is not allowed on an already authenticated stream." : "This method may not be called when another authentication operation is pending.");
            _started = true;
        }

        static int Versions(SslProtocols p)
        {
            if (p == SslProtocols.None) return 3;
            int v = ((p & SslProtocols.Tls12) != 0 ? 1 : 0) | ((p & SslProtocols.Tls13) != 0 ? 2 : 0);
            return v != 0 ? v : throw new AuthenticationException(Inner, new PlatformNotSupportedException("Only TLS 1.2 and TLS 1.3 are supported here."));
        }

        static byte[] Alpn(List<SslApplicationProtocol> all)
        {
            var parts = new List<byte[]>();
            if (all != null) foreach (var p in all) parts.Add(p.Protocol.ToArray());
            return TlsPal.Pack(parts);
        }

        static (byte[] Chain, byte[] Key) Show(X509Certificate2 own, SslStreamCertificateContext context)
        {
            if (own == null) return (new byte[0], new byte[0]);
            var chain = new List<byte[]> { own._raw };
            if (context != null) foreach (var c in context.IntermediateCertificates) chain.Add(c._raw);
            return (TlsPal.Pack(chain), own._pkcs8);
        }

        void Open(string host, SslProtocols protocols, List<SslApplicationProtocol> alpn, X509Certificate2 own, SslStreamCertificateContext context, bool ask)
        {
            var (chain, key) = Show(own, context);
            try { _session = TlsPal.Open(host, Versions(protocols), Alpn(alpn), chain, key, ask); }
            catch (InvalidOperationException e) { throw new AuthenticationException(Inner, e); }
        }

        async Task AsClient(bool sync, SslClientAuthenticationOptions o, CancellationToken cancel)
        {
            ArgumentNullException.ThrowIfNull(o, "sslClientAuthenticationOptions");
            if (_validate != null && o.RemoteCertificateValidationCallback != null && _validate != o.RemoteCertificateValidationCallback) throw new InvalidOperationException("The '" + nameof(o.RemoteCertificateValidationCallback) + "' option was already set in the SslStream constructor.");
            if (_select != null && o.LocalCertificateSelectionCallback != null && _select != o.LocalCertificateSelectionCallback) throw new InvalidOperationException("The '" + nameof(o.LocalCertificateSelectionCallback) + "' option was already set in the SslStream constructor.");
            Start();
            try
            {
                _validate ??= o.RemoteCertificateValidationCallback;
                _select ??= o.LocalCertificateSelectionCallback;
                _target = o.TargetHost ?? "";
                _checkRevocation = o.CertificateRevocationCheckMode != X509RevocationMode.NoCheck;
                X509Certificate2 own = null;
                if (o.ClientCertificateContext != null) own = o.ClientCertificateContext.TargetCertificate;
                else if (_select != null) own = _select(this, _target, o.ClientCertificates ?? new X509CertificateCollection(), null, new string[0]) as X509Certificate2;
                else if (o.ClientCertificates != null) foreach (X509Certificate c in o.ClientCertificates) if (c is X509Certificate2 { HasPrivateKey: true } mine) { own = mine; break; }
                if (own is { HasPrivateKey: false }) own = null;
                Open(_target, o.EnabledSslProtocols, o.ApplicationProtocols, own, o.ClientCertificateContext, false);
                await Exchange(sync, TlsPal.Step(_session, _wire, 0, 0), cancel).ConfigureAwait(false);
                Settle(own, o.CipherSuitesPolicy);
                Believe(true, o.CertificateChainPolicy, o.CertificateRevocationCheckMode, null);
                _authenticated = true;
            }
            catch (Exception e) { throw Break(e); }
        }

        async Task AsServer(bool sync, SslServerAuthenticationOptions o, ServerOptionsSelectionCallback choose, object state, CancellationToken cancel)
        {
            Start();
            _server = true;
            try
            {
                // The hello is read here first: which certificate to show may hang on it.
                var seen = new MemoryStream();
                SslClientHelloInfo hello;
                while (!Hello(seen.GetBuffer(), (int)seen.Length, out hello))
                {
                    int n = await Fill(sync, cancel).ConfigureAwait(false);
                    if (n == 0) throw new IOException(Cut);
                    seen.Write(_wire, 0, n);
                }
                _target = hello.ServerName ?? "";
                if (choose != null) o = await choose(this, hello, state, cancel).ConfigureAwait(false) ?? throw new AuthenticationException("The server options callback gave no options.");
                _validate ??= o.RemoteCertificateValidationCallback;
                _checkRevocation = o.CertificateRevocationCheckMode != X509RevocationMode.NoCheck;
                X509Certificate shown = o.ServerCertificateSelectionCallback != null ? o.ServerCertificateSelectionCallback(this, _target) ?? throw new NotSupportedException("The server mode SSL must use a certificate with the associated private key.")
                    : o.ServerCertificateContext?.TargetCertificate ?? o.ServerCertificate;
                if (shown == null && _select != null) shown = _select(this, "", new X509CertificateCollection(), null, new string[0]);
                X509Certificate2 own = shown is X509Certificate2 { HasPrivateKey: true } two ? two : shown is { _pkcs8: not null } ? new X509Certificate2(shown) : Stored(shown);
                if (own == null) throw new NotSupportedException("The server mode SSL must use a certificate with the associated private key.");
                Open(null, o.EnabledSslProtocols, o.ApplicationProtocols, own, o.ServerCertificateSelectionCallback != null ? null : o.ServerCertificateContext, o.ClientCertificateRequired);
                await Exchange(sync, TlsPal.Step(_session, seen.GetBuffer(), 0, (int)seen.Length), cancel).ConfigureAwait(false);
                Settle(own, o.CipherSuitesPolicy);
                Believe(o.ClientCertificateRequired, o.CertificateChainPolicy, o.CertificateRevocationCheckMode, o.ServerCertificateContext?.Trust);
                _authenticated = true;
            }
            catch (Exception e) { throw Break(e); }
        }

        /// <summary>A certificate without its key: the program may have put both in a store.</summary>
        static X509Certificate2 Stored(X509Certificate shown)
        {
            if (shown == null) return null;
            foreach (var c in X509Store.Added("My")) if (c.HasPrivateKey && Vouch.Same(c._raw, shown._raw)) return c;
            return null;
        }

        Exception Break(Exception e)
        {
            _broken = ExceptionDispatchInfo.Capture(e);
            Close();
            return e;
        }

        void Close()
        {
            long s = Interlocked.Exchange(ref _session, 0);
            if (s != 0) TlsPal.Free(s);
        }

        async Task Exchange(bool sync, int bits, CancellationToken cancel)
        {
            while (true)
            {
                if ((bits & TlsPal.ToSend) != 0)
                {
                    // Whoever failed says so if the other side still listens.
                    try { await Put(sync, TlsPal.Take(_session), cancel).ConfigureAwait(false); }
                    catch (IOException) when ((bits & TlsPal.Failed) != 0) { }
                }
                if ((bits & TlsPal.Failed) != 0) throw new AuthenticationException(Inner, new CryptographicException(Fault()));
                _last = bits;
                if ((bits & TlsPal.Open_) != 0) return;
                if ((bits & TlsPal.PeerClosed) != 0) throw new IOException(Cut);
                int n = await Fill(sync, cancel).ConfigureAwait(false);
                if (n == 0) throw new IOException(Cut);
                bits = TlsPal.Step(_session, _wire, 0, n);
            }
        }

        string Fault() => Encoding.UTF8.GetString(TlsPal.Tell(_session, 0));

        void Settle(X509Certificate own, CipherSuitesPolicy policy)
        {
            byte[] says = TlsPal.Tell(_session, 3);
            _version = (says[0] | says[1] << 8) == 0x0304 ? SslProtocols.Tls13 : SslProtocols.Tls12;
            _suite = (TlsCipherSuite)(says[2] | says[3] << 8);
            if (policy != null)
            {
                bool found = false;
                foreach (var s in policy.AllowedCipherSuites) found |= s == _suite;
                if (!found) throw new AuthenticationException("The connection settled on " + _suite + ", which the CipherSuitesPolicy does not allow.");
            }
            _protocol = SslApplicationProtocol.Of(TlsPal.Tell(_session, 1));
            _local = own;
        }

        /// <summary>Is the other side who it says? As .NET: the chain, the name, and then the program's word.</summary>
        void Believe(bool required, X509ChainPolicy policy, X509RevocationMode revocation, SslCertificateTrust trust)
        {
            var shown = TlsPal.Unpack(TlsPal.Tell(_session, 2));
            var errors = SslPolicyErrors.None;
            X509ChainStatusFlags why = 0;
            X509Chain chain = null;
            if (shown.Count == 0) errors = SslPolicyErrors.RemoteCertificateNotAvailable;
            else
            {
                _remote = new X509Certificate2(shown[0]);
                chain = new X509Chain();
                if (policy != null) chain.ChainPolicy = policy.Clone();
                else
                {
                    (chain.ChainPolicy.RevocationMode, chain.ChainPolicy.RevocationFlag) = (revocation, X509RevocationFlag.ExcludeRoot);
                    if (trust != null)
                    {
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        chain.ChainPolicy.CustomTrustStore.AddRange(trust.List);
                    }
                }
                for (int i = 1; i < shown.Count; i++) chain.ChainPolicy.ExtraStore.Add(new X509Certificate2(shown[i]));
                if (chain.ChainPolicy.ApplicationPolicy.Count == 0) chain.ChainPolicy.ApplicationPolicy.Add(new Oid(_server ? "1.3.6.1.5.5.7.3.2" : "1.3.6.1.5.5.7.3.1"));
                if (!chain.Build(_remote))
                {
                    errors |= SslPolicyErrors.RemoteCertificateChainErrors;
                    foreach (var s in chain.ChainStatus) why |= s.Status;
                }
                if (!_server && (_target.Length == 0 || !_remote.MatchesHostname(_target))) errors |= SslPolicyErrors.RemoteCertificateNameMismatch;
            }
            bool good;
            if (_validate != null) good = _validate(this, _remote, chain, errors);
            else
            {
                if (!required) errors &= ~SslPolicyErrors.RemoteCertificateNotAvailable;
                good = errors == SslPolicyErrors.None;
            }
            chain?.Dispose();
            if (good) return;
            throw new AuthenticationException(_validate != null ? "The remote certificate was rejected by the provided RemoteCertificateValidationCallback."
                : errors == SslPolicyErrors.RemoteCertificateChainErrors && why != 0 ? "The remote certificate is invalid because of errors in the certificate chain: " + why
                : "The remote certificate is invalid according to the validation procedure: " + errors);
        }

        /// <summary>The name asked for and the versions offered in a ClientHello; false while it is not whole.</summary>
        static bool Hello(byte[] b, int count, out SslClientHelloInfo info)
        {
            info = default;
            var m = new MemoryStream();
            int need = 4;
            for (int at = 0; at + 5 <= count && m.Length < need;)
            {
                if (b[at] != 22 || b[at + 1] != 3) throw new AuthenticationException(Garbled);
                int n = b[at + 3] << 8 | b[at + 4];
                if (at + 5 + n > count) return false;
                m.Write(b, at + 5, n);
                at += 5 + n;
                if (m.Length >= 4)
                {
                    byte[] h = m.GetBuffer();
                    if (h[0] != 1) throw new AuthenticationException(Garbled);
                    need = 4 + (h[1] << 16 | h[2] << 8 | h[3]);
                }
            }
            if (count > 0 && b[0] != 22) throw new AuthenticationException(Garbled);
            if (m.Length < need) return false;
            byte[] a = m.GetBuffer();
            string name = "";
            SslProtocols versions = 0;
            try
            {
                int old = a[4] << 8 | a[5], at = 4 + 2 + 32;
                int Two(int i) => a[i] << 8 | a[i + 1];
                at += 1 + a[at];        // the session
                at += 2 + Two(at);      // cipher suites
                at += 1 + a[at];        // compression
                int end = at + 2 <= need ? at + 2 + Two(at) : at;
                for (at += 2; at + 4 <= end;)
                {
                    int kind = Two(at), n = Two(at + 2), from = at + 4;
                    if (kind == 0 && n > 5 && a[from + 2] == 0) name = Encoding.ASCII.GetString(a, from + 5, Two(from + 3));
                    if (kind == 43)
                        for (int i = from + 1; i + 1 < from + 1 + a[from]; i += 2)
                            versions |= Two(i) switch { 0x0304 => SslProtocols.Tls13, 0x0303 => SslProtocols.Tls12, 0x0302 => (SslProtocols)768, 0x0301 => (SslProtocols)192, _ => 0 };
                    at = from + n;
                }
                if (versions == 0) versions = old switch { 0x0303 => SslProtocols.Tls12, 0x0302 => (SslProtocols)768, 0x0301 => (SslProtocols)192, _ => 0 };
            }
            catch (IndexOutOfRangeException) { throw new AuthenticationException(Garbled); }
            info = new SslClientHelloInfo(name, versions);
            return true;
        }

        // ---- the wire

        async ValueTask<int> Fill(bool sync, CancellationToken cancel) =>
            sync ? InnerStream.Read(_wire, 0, _wire.Length) : await InnerStream.ReadAsync(_wire.AsMemory(), cancel).ConfigureAwait(false);

        async ValueTask Put(bool sync, byte[] bytes, CancellationToken cancel)
        {
            if (bytes.Length == 0) return;
            if (sync) { InnerStream.Write(bytes, 0, bytes.Length); InnerStream.Flush(); return; }
            await InnerStream.WriteAsync(bytes.AsMemory(), cancel).ConfigureAwait(false);
            await InnerStream.FlushAsync(cancel).ConfigureAwait(false);
        }

        async ValueTask Hold(bool sync, CancellationToken cancel) { if (sync) _sending.Wait(cancel); else await _sending.WaitAsync(cancel).ConfigureAwait(false); }

        /// <summary>Sends what the engine made in answer to what it read.</summary>
        async ValueTask Answer(bool sync, CancellationToken cancel)
        {
            await Hold(sync, cancel).ConfigureAwait(false);
            try { await Put(sync, TlsPal.Take(_session), cancel).ConfigureAwait(false); }
            finally { _sending.Release(); }
        }

        async ValueTask<int> Receive(bool sync, Memory<byte> into, CancellationToken cancel)
        {
            if (Interlocked.Exchange(ref _reading, 1) == 1) throw new NotSupportedException("This method may not be called when another read operation is pending.");
            try
            {
                while (true)
                {
                    Check();
                    // An empty read waits until there is something to read.
                    if ((_last & TlsPal.ToRead) != 0)
                    {
                        if (into.Length == 0) return 0;
                        byte[] got = TlsPal.Plain(_session, into.Length);
                        if (got.Length > 0) { got.AsSpan().CopyTo(into.Span); return got.Length; }
                        _last &= ~TlsPal.ToRead;
                    }
                    if ((_last & TlsPal.PeerClosed) != 0) return 0;
                    int n = await Fill(sync, cancel).ConfigureAwait(false);
                    if (n == 0) return (_last & TlsPal.Partial) != 0 ? throw new IOException(Cut) : 0;
                    Check();
                    _last = TlsPal.Step(_session, _wire, 0, n);
                    if ((_last & TlsPal.ToSend) != 0) await Answer(sync, cancel).ConfigureAwait(false);
                    if ((_last & TlsPal.Failed) != 0 && (_last & TlsPal.ToRead) == 0)
                    {
                        var e = new IOException("The decryption operation failed, see inner exception.", new CryptographicException(Fault()));
                        _broken = ExceptionDispatchInfo.Capture(e);
                        throw e;
                    }
                }
            }
            finally { Volatile.Write(ref _reading, 0); }
        }

        async ValueTask Transmit(bool sync, ReadOnlyMemory<byte> data, CancellationToken cancel)
        {
            if (Interlocked.Exchange(ref _writing, 1) == 1) throw new NotSupportedException("This method may not be called when another write operation is pending.");
            try
            {
                Check();
                if (_said) throw new InvalidOperationException("This operation is not allowed when the write side of the stream is shut down.");
                if (!MemoryMarshal.TryGetArray(data, out ArraySegment<byte> at)) at = data.ToArray();
                await Hold(sync, cancel).ConfigureAwait(false);
                try
                {
                    for (int done = 0; done < at.Count;)
                    {
                        int n = Math.Min(at.Count - done, 64 * 1024), bits = TlsPal.Send(_session, at.Array, at.Offset + done, n);
                        if ((bits & TlsPal.Failed) != 0) throw new IOException("The encryption operation failed, see inner exception.", new CryptographicException(Fault()));
                        await Put(sync, TlsPal.Take(_session), cancel).ConfigureAwait(false);
                        done += n;
                    }
                }
                finally { _sending.Release(); }
            }
            finally { Volatile.Write(ref _writing, 0); }
        }

        static void Range(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), "Specified argument was out of the range of valid values.");
            if (count < 0 || count > buffer.Length - offset) throw new ArgumentOutOfRangeException(nameof(count), "Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
        }

        public override int Read(byte[] buffer, int offset, int count) { Range(buffer, offset, count); Check(); return Receive(true, buffer.AsMemory(offset, count), default).GetAwaiter().GetResult(); }
        public override int Read(Span<byte> buffer)
        {
            var b = new byte[Math.Min(buffer.Length, 64 * 1024)];
            int n = Read(b, 0, b.Length);
            b.AsSpan(0, n).CopyTo(buffer);
            return n;
        }
        public override int ReadByte() { var one = new byte[1]; return Read(one, 0, 1) == 1 ? one[0] : -1; }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) { Range(buffer, offset, count); Check(); return Receive(false, buffer.AsMemory(offset, count), cancellationToken).AsTask(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) { Check(); return Receive(false, buffer, cancellationToken); }

        public void Write(byte[] buffer) => Write(buffer, 0, (buffer ?? throw new ArgumentNullException(nameof(buffer))).Length);
        public override void Write(byte[] buffer, int offset, int count) { Range(buffer, offset, count); Check(); Transmit(true, buffer.AsMemory(offset, count), default).GetAwaiter().GetResult(); }
        public override void Write(ReadOnlySpan<byte> buffer) { byte[] b = buffer.ToArray(); Write(b, 0, b.Length); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) { Range(buffer, offset, count); Check(); return Transmit(false, buffer.AsMemory(offset, count), cancellationToken).AsTask(); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { Check(); return Transmit(false, buffer, cancellationToken); }

        // ---- the end

        public virtual async Task ShutdownAsync()
        {
            Check();
            if (_said) return;
            _said = true;
            await Hold(false, default).ConfigureAwait(false);
            try
            {
                TlsPal.Goodbye(_session);
                await Put(false, TlsPal.Take(_session), default).ConfigureAwait(false);
            }
            finally { _sending.Release(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed) { _disposed = true; Close(); }
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            if (!_disposed) { _disposed = true; Close(); }
            return base.DisposeAsync();
        }
    }
}
