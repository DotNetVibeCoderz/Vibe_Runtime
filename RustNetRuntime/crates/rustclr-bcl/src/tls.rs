//! The TLS engine behind `SslStream` (RustBCL.Secure `Ssl.cs`): rustls 0.23
//! without `std`, on RustCrypto's algorithms.
//!
//! The C# half moves the bytes: it owns the inner stream, asks here what a
//! record says and what to send next, and decides about the certificate the
//! way .NET does (`X509Chain`, then the program's callback). So the verifier
//! given to rustls checks the *signature of the handshake* -- whoever answers
//! holds the key of the certificate it shows -- and leaves "do we trust that
//! certificate" to `X509Chain.Build`, whose signatures are checked by
//! [`check_signature`] and whose roots are Mozilla's ([`roots`]).

use crate::prelude::*;
use crate::support::*;
use alloc::collections::BTreeMap;
use core::sync::atomic::{AtomicI64, Ordering};
use rustclr_core::{ArrayStorage, ClrArray, ClrExceptionKind, ExecResult, ExecutionError, Interpreter, Value};
use rustclr_thread::sync::Mutex;
use rustls::client::danger::{HandshakeSignatureValid, ServerCertVerified, ServerCertVerifier};
use rustls::client::UnbufferedClientConnection;
use rustls::crypto::{CryptoProvider, WebPkiSupportedAlgorithms};
use rustls::pki_types::{AlgorithmIdentifier, CertificateDer, PrivateKeyDer, PrivatePkcs8KeyDer, ServerName, UnixTime};
use rustls::server::danger::{ClientCertVerified, ClientCertVerifier};
use rustls::server::UnbufferedServerConnection;
use rustls::unbuffered::{ConnectionState, EncodeError, EncryptError};
use rustls::{CommonState, DigitallySignedStruct, DistinguishedName, SignatureScheme};

type Shared<T> = alloc::sync::Arc<T>;

const PAL: &str = "RustBCL.Secure.TlsPal::";

// What `Step` and `Send` answer, as bits.
const OPEN: i32 = 1;
const PEER_CLOSED: i32 = 2;
const FAILED: i32 = 4;
const TO_SEND: i32 = 8;
const TO_READ: i32 = 16;
/// A record began and did not end: a wire that closes now was cut.
const PARTIAL: i32 = 32;

enum Side {
    Client(UnbufferedClientConnection),
    Server(UnbufferedServerConnection),
}

struct Session {
    side: Side,
    /// Bytes from the wire not yet a whole record.
    incoming: Vec<u8>,
    outgoing: Vec<u8>,
    plain: Vec<u8>,
    peer_closed: bool,
    failed: Option<String>,
}

static SESSIONS: Mutex<BTreeMap<i64, Shared<Mutex<Session>>>> = Mutex::new(BTreeMap::new());
static NEXT: AtomicI64 = AtomicI64::new(1);
/// Seconds since 1970, taken from the host whenever a session is opened: what
/// rustls dates session tickets with, and it has no interpreter to ask.
static NOW: AtomicI64 = AtomicI64::new(0);

#[derive(Debug)]
struct Clock;

impl rustls::time_provider::TimeProvider for Clock {
    fn current_time(&self) -> Option<UnixTime> {
        Some(UnixTime::since_unix_epoch(core::time::Duration::from_secs(NOW.load(Ordering::Relaxed).max(0) as u64)))
    }
}

/// One DER element: its tag, its content and what follows it.
pub(crate) fn der(data: &[u8]) -> Option<(u8, &[u8], &[u8])> {
    let (&tag, rest) = data.split_first()?;
    let (&first, rest) = rest.split_first()?;
    let (len, rest) = if first < 0x80 {
        (first as usize, rest)
    } else {
        let n = (first & 0x7f) as usize;
        if n == 0 || n > 4 || rest.len() < n {
            return None;
        }
        (rest[..n].iter().fold(0usize, |v, b| v << 8 | *b as usize), &rest[n..])
    };
    (rest.len() >= len).then(|| (tag, &rest[..len], &rest[len..]))
}

/// The algorithm identifier (the inside of its SEQUENCE) and the key of a
/// SubjectPublicKeyInfo.
fn public_key(spki: &[u8]) -> Option<(&[u8], &[u8])> {
    let (0x30, body, _) = der(spki)? else { return None };
    let (0x30, algorithm, rest) = der(body)? else { return None };
    let (0x03, bits, _) = der(rest)? else { return None };
    Some((algorithm, bits.get(1..)?))
}

/// The SubjectPublicKeyInfo of a certificate, of whatever version it is:
/// webpki reads only version 3, and home-made ones are often version 1.
fn spki_of(certificate: &[u8]) -> Option<&[u8]> {
    let at = &certificate[certificate.len() - after_name(certificate)?..];
    Some(&at[..at.len() - der(at)?.2.len()])
}

/// What comes before the key of a certificate: it ends with the subject's name.
fn before_key(certificate: &[u8]) -> Option<&[u8]> {
    Some(&certificate[..certificate.len() - after_name(certificate)?])
}

/// How many bytes follow the subject's name.
fn after_name(certificate: &[u8]) -> Option<usize> {
    let (0x30, body, rest) = der(certificate)? else { return None };
    let (0x30, mut at, signature) = der(body)? else { return None };
    if at.first() == Some(&0xa0) {
        at = der(at)?.2; // the version
    }
    for _ in 0..5 {
        at = der(at)?.2; // serial, signature, issuer, validity, subject
    }
    Some(at.len() + signature.len() + rest.len())
}

#[derive(Debug)]
struct HandshakeOnly(WebPkiSupportedAlgorithms);

impl HandshakeOnly {
    fn check(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        signed: &DigitallySignedStruct,
        tls13: bool,
    ) -> Result<HandshakeSignatureValid, rustls::Error> {
        let bad = |e| Err(rustls::Error::InvalidCertificate(e));
        // TLS 1.3 does not take PKCS #1 signatures (RFC 8446, 4.4.3).
        let pkcs1 = [SignatureScheme::RSA_PKCS1_SHA256, SignatureScheme::RSA_PKCS1_SHA384, SignatureScheme::RSA_PKCS1_SHA512];
        if tls13 && pkcs1.contains(&signed.scheme) {
            return bad(rustls::CertificateError::BadSignature);
        }
        let Some((algorithm, key)) = spki_of(cert).and_then(public_key) else {
            return bad(rustls::CertificateError::BadEncoding);
        };
        let offered = self.0.mapping.iter().find(|(s, _)| *s == signed.scheme).map(|(_, list)| *list).unwrap_or(&[]);
        for one in offered {
            if one.public_key_alg_id().as_ref() == algorithm && one.verify_signature(key, message, signed.signature()).is_ok() {
                return Ok(HandshakeSignatureValid::assertion());
            }
        }
        bad(rustls::CertificateError::BadSignature)
    }
}

impl ServerCertVerifier for HandshakeOnly {
    fn verify_server_cert(
        &self,
        _: &CertificateDer<'_>,
        _: &[CertificateDer<'_>],
        _: &ServerName<'_>,
        _: &[u8],
        _: UnixTime,
    ) -> Result<ServerCertVerified, rustls::Error> {
        Ok(ServerCertVerified::assertion())
    }
    fn verify_tls12_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, rustls::Error> {
        self.check(message, cert, dss, false)
    }
    fn verify_tls13_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, rustls::Error> {
        self.check(message, cert, dss, true)
    }
    fn supported_verify_schemes(&self) -> Vec<SignatureScheme> {
        self.0.supported_schemes()
    }
}

impl ClientCertVerifier for HandshakeOnly {
    /// Whether a client without one is let in is the program's decision too:
    /// its callback hears `RemoteCertificateNotAvailable`.
    fn client_auth_mandatory(&self) -> bool {
        false
    }
    fn root_hint_subjects(&self) -> &[DistinguishedName] {
        &[]
    }
    fn verify_client_cert(
        &self,
        _: &CertificateDer<'_>,
        _: &[CertificateDer<'_>],
        _: UnixTime,
    ) -> Result<ClientCertVerified, rustls::Error> {
        Ok(ClientCertVerified::assertion())
    }
    fn verify_tls12_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, rustls::Error> {
        self.check(message, cert, dss, false)
    }
    fn verify_tls13_signature(
        &self,
        message: &[u8],
        cert: &CertificateDer<'_>,
        dss: &DigitallySignedStruct,
    ) -> Result<HandshakeSignatureValid, rustls::Error> {
        self.check(message, cert, dss, true)
    }
    fn supported_verify_schemes(&self) -> Vec<SignatureScheme> {
        self.0.supported_schemes()
    }
}

/// What a side brings: which versions (1 = TLS 1.2, 2 = TLS 1.3), the
/// protocols it speaks, its certificate with those above it, and the key.
struct Setup {
    versions: i32,
    alpn: Vec<Vec<u8>>,
    chain: Vec<CertificateDer<'static>>,
    key: Option<PrivateKeyDer<'static>>,
    ask: bool,
}

fn provider() -> Shared<CryptoProvider> {
    Shared::new(rustls_rustcrypto::provider())
}

fn algorithms() -> WebPkiSupportedAlgorithms {
    rustls_rustcrypto::provider().signature_verification_algorithms
}

fn versions(bits: i32) -> Vec<&'static rustls::SupportedProtocolVersion> {
    let mut v = Vec::new();
    if bits & 2 != 0 {
        v.push(&rustls::version::TLS13);
    }
    if bits & 1 != 0 {
        v.push(&rustls::version::TLS12);
    }
    v
}

fn client(host: &str, setup: Setup) -> Result<Side, rustls::Error> {
    let builder = rustls::ClientConfig::builder_with_details(provider(), Shared::new(Clock))
        .with_protocol_versions(&versions(setup.versions))?
        .dangerous()
        .with_custom_certificate_verifier(Shared::new(HandshakeOnly(algorithms())));
    let mut config = match setup.key {
        Some(key) => builder.with_client_auth_cert(setup.chain, key)?,
        None => builder.with_no_client_auth(),
    };
    config.alpn_protocols = setup.alpn;
    // A name that cannot be one of DNS is not sent; the certificate is still
    // held against it, in C#.
    let name = match ServerName::try_from(host.trim_end_matches('.').to_string()) {
        Ok(name) => name,
        Err(_) => {
            config.enable_sni = false;
            ServerName::try_from("host.invalid").map_err(|_| rustls::Error::General("host name".into()))?
        }
    };
    Ok(Side::Client(UnbufferedClientConnection::new(Shared::new(config), name)?))
}

fn server(setup: Setup) -> Result<Side, rustls::Error> {
    let builder = rustls::ServerConfig::builder_with_details(provider(), Shared::new(Clock))
        .with_protocol_versions(&versions(setup.versions))?;
    let builder = match setup.ask {
        true => builder.with_client_cert_verifier(Shared::new(HandshakeOnly(algorithms()))),
        false => builder.with_no_client_auth(),
    };
    let key = setup.key.ok_or_else(|| rustls::Error::General("the server has no private key".into()))?;
    let mut config = builder.with_single_cert(setup.chain, key)?;
    config.alpn_protocols = setup.alpn;
    Ok(Side::Server(UnbufferedServerConnection::new(Shared::new(config))?))
}

/// Everything the bytes at hand lead to: records read, answers queued, and
/// `$send` (plain text) or a goodbye encrypted once that is allowed.
macro_rules! drive {
    ($conn:expr, $s:expr, $send:expr, $goodbye:expr) => {{
        let mut send: &[u8] = $send;
        let mut goodbye: bool = $goodbye;
        loop {
            let status = $conn.process_tls_records(&mut $s.incoming);
            let mut discard = status.discard;
            let mut stop = false;
            match status.state {
                Err(e) => {
                    $s.failed = Some(format!("{e}"));
                    stop = true;
                }
                Ok(ConnectionState::ReadTraffic(mut records)) => {
                    while let Some(record) = records.next_record() {
                        match record {
                            Ok(record) => {
                                discard += record.discard;
                                $s.plain.extend_from_slice(record.payload);
                            }
                            Err(e) => {
                                $s.failed = Some(format!("{e}"));
                                stop = true;
                                break;
                            }
                        }
                    }
                }
                Ok(ConnectionState::EncodeTlsData(mut data)) => {
                    let mut room = vec![0u8; 4096];
                    loop {
                        match data.encode(&mut room) {
                            Ok(n) => {
                                $s.outgoing.extend_from_slice(&room[..n]);
                                break;
                            }
                            Err(EncodeError::InsufficientSize(more)) => room.resize(more.required_size, 0),
                            Err(_) => break,
                        }
                    }
                }
                // `outgoing` keeps the order; the C# side sends it before it
                // waits for anything.
                Ok(ConnectionState::TransmitTlsData(data)) => data.done(),
                Ok(ConnectionState::WriteTraffic(mut traffic)) => {
                    stop = true;
                    while !send.is_empty() {
                        let (piece, rest) = send.split_at(send.len().min(16 * 1024));
                        let mut room = vec![0u8; piece.len() + 256];
                        let done = loop {
                            match traffic.encrypt(piece, &mut room) {
                                Ok(n) => break Ok(n),
                                Err(EncryptError::InsufficientSize(more)) => room.resize(more.required_size, 0),
                                Err(e) => break Err(format!("{e}")),
                            }
                        };
                        match done {
                            Ok(n) => $s.outgoing.extend_from_slice(&room[..n]),
                            Err(e) => {
                                $s.failed = Some(e);
                                break;
                            }
                        }
                        send = rest;
                    }
                    if goodbye {
                        let mut room = vec![0u8; 256];
                        if let Ok(n) = traffic.queue_close_notify(&mut room) {
                            $s.outgoing.extend_from_slice(&room[..n]);
                        }
                        goodbye = false;
                    }
                }
                Ok(ConnectionState::PeerClosed) => $s.peer_closed = true,
                Ok(ConnectionState::Closed) => {
                    $s.peer_closed = true;
                    stop = true;
                }
                // BlockedHandshake: more bytes are needed.
                Ok(_) => stop = true,
            }
            let _ = (&send, goodbye);
            $s.incoming.drain(..discard.min($s.incoming.len()));
            if stop {
                break;
            }
        }
        // A session that failed still says why to the other side.
        if $s.failed.is_some() {
            for _ in 0..4 {
                match $conn.process_tls_records(&mut []).state {
                    Ok(ConnectionState::EncodeTlsData(mut data)) => {
                        let mut room = vec![0u8; 1024];
                        if let Ok(n) = data.encode(&mut room) {
                            $s.outgoing.extend_from_slice(&room[..n]);
                        }
                    }
                    Ok(ConnectionState::TransmitTlsData(data)) => data.done(),
                    _ => break,
                }
            }
        }
    }};
}

impl Session {
    fn common(&self) -> &CommonState {
        match &self.side {
            Side::Client(c) => c,
            Side::Server(c) => c,
        }
    }

    fn run(&mut self, wire: &[u8], send: &[u8], goodbye: bool) -> i32 {
        self.incoming.extend_from_slice(wire);
        if self.failed.is_none() {
            // Taken apart, so that the connection and the buffers are borrowed on their own.
            let mut s = Buffers {
                incoming: core::mem::take(&mut self.incoming),
                outgoing: core::mem::take(&mut self.outgoing),
                plain: core::mem::take(&mut self.plain),
                peer_closed: self.peer_closed,
                failed: None,
            };
            match &mut self.side {
                Side::Client(c) => drive!(c, s, send, goodbye),
                Side::Server(c) => drive!(c, s, send, goodbye),
            }
            (self.incoming, self.outgoing, self.plain) = (s.incoming, s.outgoing, s.plain);
            (self.peer_closed, self.failed) = (s.peer_closed, s.failed);
        }
        self.bits()
    }

    fn bits(&self) -> i32 {
        let mut bits = 0;
        for (set, bit) in [
            (!self.common().is_handshaking(), OPEN),
            (self.peer_closed, PEER_CLOSED),
            (self.failed.is_some(), FAILED),
            (!self.outgoing.is_empty(), TO_SEND),
            (!self.plain.is_empty(), TO_READ),
            (!self.incoming.is_empty(), PARTIAL),
        ] {
            bits |= if set { bit } else { 0 };
        }
        bits
    }
}

struct Buffers {
    incoming: Vec<u8>,
    outgoing: Vec<u8>,
    plain: Vec<u8>,
    peer_closed: bool,
    failed: Option<String>,
}

/// Byte strings behind one another, each after its length in four bytes.
fn pack<'a>(parts: impl Iterator<Item = &'a [u8]>) -> Vec<u8> {
    let mut out = Vec::new();
    for p in parts {
        out.extend_from_slice(&(p.len() as u32).to_le_bytes());
        out.extend_from_slice(p);
    }
    out
}

fn unpack(mut data: &[u8]) -> Vec<Vec<u8>> {
    let mut out = Vec::new();
    while let Some((len, rest)) = data.split_first_chunk::<4>() {
        let len = (u32::from_le_bytes(*len) as usize).min(rest.len());
        out.push(rest[..len].to_vec());
        data = &rest[len..];
    }
    out
}

/// The certificates Mozilla trusts, whole, so that a chain ends in one a
/// program can look at.
fn roots(subject: Option<&[u8]>) -> Vec<u8> {
    let all = webpki_root_certs::TLS_SERVER_ROOT_CERTS.iter().map(|c| c.as_ref());
    pack(all.filter(|c: &&[u8]| subject.is_none_or(|s| before_key(c).is_some_and(|b| b.ends_with(s)))))
}

/// Is `signature` that of `message` by the key in `spki`, made the way
/// `algorithm` (the inside of an AlgorithmIdentifier) says? `None`: nobody here
/// knows that way.
fn check_signature(spki: &[u8], algorithm: &[u8], message: &[u8], signature: &[u8]) -> Option<bool> {
    let (key_algorithm, key) = public_key(spki)?;
    let mut known = false;
    for one in algorithms().all {
        if !same(one.signature_alg_id(), algorithm) || one.public_key_alg_id().as_ref() != key_algorithm {
            continue;
        }
        known = true;
        if one.verify_signature(key, message, signature).is_ok() {
            return Some(true);
        }
    }
    known.then_some(false)
}

/// Some leave out the NULL that RSA's parameters are.
fn same(known: AlgorithmIdentifier, given: &[u8]) -> bool {
    let known = known.as_ref();
    known == given || known.strip_suffix(&[5, 0]).is_some_and(|k| k == given)
}

fn session(i: &mut Interpreter, a: &[Value]) -> ExecResult<Shared<Mutex<Session>>> {
    let id = arg_i64(i, a, 0)?;
    let found = SESSIONS.lock().unwrap_or_else(|e| e.into_inner()).get(&id).cloned();
    found.ok_or_else(|| {
        ExecutionError::exception(ClrExceptionKind::Managed("System.ObjectDisposedException".into()), "Cannot access a disposed object.")
    })
}

fn invalid(message: String) -> ExecutionError {
    ExecutionError::exception(ClrExceptionKind::InvalidOperation, message)
}

/// `count` bytes from `offset` of the `byte[]` argument at `at`.
fn piece(i: &mut Interpreter, a: &[Value], at: usize) -> ExecResult<Vec<u8>> {
    let h = arg_handle(i, a, at)?;
    let (offset, count) = (arg_i32(i, a, at + 1)?.max(0) as usize, arg_i32(i, a, at + 2)?.max(0) as usize);
    Ok(i.heap
        .with::<ClrArray, _>(h, |arr| match &arr.storage {
            ArrayStorage::U8(v) => v.get(offset..offset + count).map(|s| s.to_vec()).unwrap_or_default(),
            _ => Vec::new(),
        })
        .unwrap_or_default())
}

fn key(member: &str) -> &'static str {
    Box::leak(format!("{PAL}{member}").into_boxed_str())
}

pub(crate) fn register(interp: &mut Interpreter) {
    // Open(string host -- null: the server's side --, int versions, byte[] alpn,
    //      byte[] chain, byte[] pkcs8, bool ask) -> long
    interp.register_native(key("Open/6"), |i, a| {
        let host = match arg_handle(i, a, 0)?.is_null() {
            true => None,
            false => Some(arg_string(i, a, 0)?),
        };
        let secret = arg_bytes(i, a, 4)?;
        let setup = Setup {
            versions: arg_i32(i, a, 1)?,
            alpn: unpack(&arg_bytes(i, a, 2)?),
            chain: unpack(&arg_bytes(i, a, 3)?).into_iter().map(CertificateDer::from).collect(),
            key: (!secret.is_empty()).then(|| PrivateKeyDer::Pkcs8(PrivatePkcs8KeyDer::from(secret))),
            ask: arg_bool(i, a, 5)?,
        };
        NOW.store(i.host.wall_clock_millis() / 1000, Ordering::Relaxed);
        let side = match host {
            Some(host) => client(&host, setup),
            None => server(setup),
        }
        .map_err(|e| invalid(format!("{e}")))?;
        let id = NEXT.fetch_add(1, Ordering::Relaxed);
        let new = Session { side, incoming: Vec::new(), outgoing: Vec::new(), plain: Vec::new(), peer_closed: false, failed: None };
        SESSIONS.lock().unwrap_or_else(|e| e.into_inner()).insert(id, Shared::new(Mutex::new(new)));
        Ok(Some(Value::I64(id)))
    });
    // Step(long, byte[] fromTheWire, int offset, int count) -> bits
    interp.register_native(key("Step/4"), |i, a| {
        let (s, wire) = (session(i, a)?, piece(i, a, 1)?);
        // The work of a handshake takes milliseconds: no collection waits for it.
        let bits = i.blocking(move |_| s.lock().unwrap_or_else(|e| e.into_inner()).run(&wire, &[], false));
        Ok(Some(Value::I32(bits)))
    });
    // Send(long, byte[] plain, int offset, int count) -> bits
    interp.register_native(key("Send/4"), |i, a| {
        let (s, plain) = (session(i, a)?, piece(i, a, 1)?);
        let bits = i.blocking(move |_| s.lock().unwrap_or_else(|e| e.into_inner()).run(&[], &plain, false));
        Ok(Some(Value::I32(bits)))
    });
    // Goodbye(long) -> bits: close_notify
    interp.register_native(key("Goodbye/1"), |i, a| {
        let s = session(i, a)?;
        let bits = s.lock().unwrap_or_else(|e| e.into_inner()).run(&[], &[], true);
        Ok(Some(Value::I32(bits)))
    });
    // Take(long) -> byte[]: what is to be sent
    interp.register_native(key("Take/1"), |i, a| {
        let out = core::mem::take(&mut session(i, a)?.lock().unwrap_or_else(|e| e.into_inner()).outgoing);
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // Plain(long, int most) -> byte[]: what was received
    interp.register_native(key("Plain/2"), |i, a| {
        let most = arg_i32(i, a, 1)?.max(0) as usize;
        let s = session(i, a)?;
        let out: Vec<u8> = {
            let mut s = s.lock().unwrap_or_else(|e| e.into_inner());
            let n = s.plain.len().min(most);
            s.plain.drain(..n).collect()
        };
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    // Tell(long, int what) -> byte[]: 0 what went wrong, 1 the protocol agreed
    // on, 2 the other side's certificates, 3 the version and the cipher suite
    interp.register_native(key("Tell/2"), |i, a| {
        let what = arg_i32(i, a, 1)?;
        let s = session(i, a)?;
        let out = {
            let s = s.lock().unwrap_or_else(|e| e.into_inner());
            let c = s.common();
            match what {
                0 => s.failed.clone().unwrap_or_default().into_bytes(),
                1 => c.alpn_protocol().unwrap_or_default().to_vec(),
                2 => pack(c.peer_certificates().unwrap_or_default().iter().map(|c| c.as_ref())),
                _ => {
                    let version = c.protocol_version().map(u16::from).unwrap_or(0);
                    let suite = c.negotiated_cipher_suite().map(|s| u16::from(s.suite())).unwrap_or(0);
                    [version.to_le_bytes(), suite.to_le_bytes()].concat()
                }
            }
        };
        Ok(Some(Value::Obj(byte_array(i, &out))))
    });
    interp.register_native(key("Free/1"), |i, a| {
        let id = arg_i64(i, a, 0)?;
        SESSIONS.lock().unwrap_or_else(|e| e.into_inner()).remove(&id);
        Ok(None)
    });
    // Check(byte[] spki, byte[] algorithm, byte[] message, byte[] signature)
    // -> 1 yes, 0 no, -1 an algorithm nobody here knows
    interp.register_native(key("Check/4"), |i, a| {
        let [spki, algorithm, message, signature] = [arg_bytes(i, a, 0)?, arg_bytes(i, a, 1)?, arg_bytes(i, a, 2)?, arg_bytes(i, a, 3)?];
        Ok(Some(Value::I32(check_signature(&spki, &algorithm, &message, &signature).map_or(-1, i32::from))))
    });
    // Pbe(byte[] algorithm, string password, byte[] data, bool encrypt) -> byte[], or null
    interp.register_native(key("Pbe/4"), crate::publickey::pbe);
    // Mac(int hash, string password, byte[] salt, int turns, byte[] data) -> byte[]
    interp.register_native(key("Mac/5"), |i, a| {
        let algorithm = arg_i32(i, a, 0)?;
        let algorithm = rustclr_crypto::digest::Algorithm::from_index(algorithm).ok_or_else(|| invalid("hash algorithm".into()))?;
        let (password, salt) = (crate::publickey::password(i, a, 1)?, arg_bytes(i, a, 2)?);
        let (turns, data) = (arg_i32(i, a, 3)?.max(1) as u32, arg_bytes(i, a, 4)?);
        let made = i.blocking(|_| crate::pbe::pkcs12_mac(algorithm, password.as_deref(), &salt, turns, &data));
        Ok(Some(Value::Obj(byte_array(i, &made))))
    });
    // Roots(byte[] subject) -> the trusted certificates of that name; of any with null
    interp.register_native(key("Roots/1"), |i, a| {
        let name = match arg_handle(i, a, 0)?.is_null() {
            true => None,
            false => Some(arg_bytes(i, a, 0)?),
        };
        Ok(Some(Value::Obj(byte_array(i, &roots(name.as_deref())))))
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn subject(c: &[u8]) -> &[u8] {
        let (_, body, _) = der(c).unwrap();
        let mut at = der(body).unwrap().1;
        for _ in 0..5 {
            at = der(at).unwrap().2;
        }
        &at[..at.len() - der(at).unwrap().2.len()]
    }

    #[test]
    fn the_roots_sign_themselves() {
        // Every root whose algorithm is known here vouches for itself.
        let all = unpack(&roots(None));
        assert!(all.len() > 100);
        assert!(all.iter().all(|c| unpack(&roots(Some(subject(c)))).contains(c)));
        let (mut good, mut unknown) = (0, 0);
        for c in &all {
            let (_, body, _) = der(c).unwrap();
            let after = der(body).unwrap().2;
            let message = &body[..body.len() - after.len()];
            let (_, algorithm, rest) = der(after).unwrap();
            let (_, bits, _) = der(rest).unwrap();
            match check_signature(spki_of(c).unwrap(), algorithm, message, &bits[1..]) {
                Some(true) => good += 1,
                None => unknown += 1, // SHA-1, P-521
                Some(false) => panic!("a root that did not sign itself"),
            }
            let mut wrong = message.to_vec();
            wrong[40] ^= 1;
            assert_ne!(check_signature(spki_of(c).unwrap(), algorithm, &wrong, &bits[1..]), Some(true));
        }
        assert!(good > 90, "{good} good, {unknown} unknown");
    }

    #[test]
    fn packed_and_back() {
        let parts: [&[u8]; 3] = [b"kebun", b"", b"raya"];
        assert_eq!(unpack(&pack(parts.into_iter())), parts.map(|p| p.to_vec()));
    }
}
