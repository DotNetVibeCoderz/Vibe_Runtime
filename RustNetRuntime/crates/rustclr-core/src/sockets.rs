//! The socket seam: what `System.Net.Sockets` asks of the host.
//!
//! One hook, [`crate::Host::socket`], takes a [`SocketOp`] and answers a
//! [`SocketReply`]. One method rather than fifteen so that an embedder with
//! its own network stack (Buitenzorg's clrhost, a board with a modem) writes a
//! single `match`, and a host without networking writes nothing: the default
//! answers every operation with [`SocketReply::Error`] carrying
//! `OperationNotSupported`, which `Socket` turns into a catchable
//! `SocketException` — never a missing binding.
//!
//! With `std` the default is real: [`std_socket`] keeps `std::net` sockets in
//! a process-wide table keyed by handle.
//!
//! Addresses are 4 bytes (IPv4) or 16 (IPv6), network order. Timeouts are in
//! milliseconds, [`FOREVER`] = wait as long as it takes. Error numbers are
//! .NET's `SocketError` values (Winsock numbers), so the managed side can put
//! them in `SocketErrorCode` unchanged.

#[allow(unused_imports)]
use crate::prelude::*;

/// No timeout.
pub const FOREVER: u32 = u32::MAX;

/// `SocketError` values the hosts use.
pub mod error {
    pub const INTERRUPTED: i32 = 10004;
    pub const ACCESS_DENIED: i32 = 10013;
    pub const INVALID_ARGUMENT: i32 = 10022;
    pub const WOULD_BLOCK: i32 = 10035;
    pub const MESSAGE_SIZE: i32 = 10040;
    pub const ADDRESS_FAMILY_NOT_SUPPORTED: i32 = 10047;
    pub const ADDRESS_ALREADY_IN_USE: i32 = 10048;
    pub const ADDRESS_NOT_AVAILABLE: i32 = 10049;
    pub const NETWORK_DOWN: i32 = 10050;
    pub const NETWORK_UNREACHABLE: i32 = 10051;
    pub const CONNECTION_ABORTED: i32 = 10053;
    pub const CONNECTION_RESET: i32 = 10054;
    pub const NOT_CONNECTED: i32 = 10057;
    pub const SHUTDOWN: i32 = 10058;
    pub const TIMED_OUT: i32 = 10060;
    pub const CONNECTION_REFUSED: i32 = 10061;
    pub const HOST_UNREACHABLE: i32 = 10065;
    pub const OPERATION_NOT_SUPPORTED: i32 = 10045;
    pub const HOST_NOT_FOUND: i32 = 11001;
    pub const SOCKET_ERROR: i32 = -1;
}

/// One socket operation. `h` is a handle a previous operation returned.
#[derive(Debug)]
pub enum SocketOp<'a> {
    /// The addresses of a host name (A and AAAA).
    Resolve(&'a str),
    /// The machine's host name.
    HostName,
    /// A TCP connection.
    Connect { addr: &'a [u8], port: u16, timeout_ms: u32 },
    /// A listening TCP socket (port 0 = any free port).
    Listen { addr: &'a [u8], port: u16, backlog: u32 },
    /// The next connection on a listener; [`SocketReply::TimedOut`] if none
    /// came within the timeout.
    Accept { h: u64, timeout_ms: u32 },
    /// A UDP socket bound to `addr:port` (port 0 = any).
    UdpBind { addr: &'a [u8], port: u16 },
    /// Sends on a connected socket; answers the count sent.
    Send { h: u64, data: &'a [u8] },
    /// Receives up to `max` bytes; `Data(empty)` = the peer closed.
    Recv { h: u64, max: usize, timeout_ms: u32 },
    /// A datagram to `addr:port`.
    SendTo { h: u64, addr: &'a [u8], port: u16, data: &'a [u8] },
    /// The next datagram and who sent it.
    RecvFrom { h: u64, max: usize, timeout_ms: u32 },
    /// Bytes that can be read now without waiting.
    Available { h: u64 },
    /// Whether the socket is readable (or, with `write`, writable) within
    /// the timeout. A closed peer counts as readable, as on .NET.
    Poll { h: u64, write: bool, timeout_ms: u32 },
    /// 0 receive, 1 send, 2 both.
    Shutdown { h: u64, how: u8 },
    Close { h: u64 },
    LocalEndPoint { h: u64 },
    RemoteEndPoint { h: u64 },
    /// TCP_NODELAY.
    NoDelay { h: u64, on: bool },
    /// Waits until something happened on any socket since the host said `seen`,
    /// and answers the number of now ([`SocketReply::Handle`]). `u64::MAX`:
    /// something did, whoever waits looks again. A host without such a wait
    /// answers an error, and its sockets are looked at now and then instead.
    Activity { seen: u64, timeout_ms: u32 },
}

/// The answer to a [`SocketOp`].
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum SocketReply {
    Handle(u64),
    Count(usize),
    Data(Vec<u8>),
    /// A datagram: data, sender address, sender port.
    From(Vec<u8>, Vec<u8>, u16),
    Addresses(Vec<Vec<u8>>),
    EndPoint(Vec<u8>, u16),
    Name(String),
    Bool(bool),
    Done,
    TimedOut,
    /// A `SocketError` value.
    Error(i32),
}

/// What a host without networking answers.
pub fn unsupported(_op: SocketOp<'_>) -> SocketReply {
    SocketReply::Error(error::OPERATION_NOT_SUPPORTED)
}

#[cfg(feature = "std")]
pub use std_impl::std_socket;

/// The operating system's random generator (what std itself seeds hash maps
/// from): `ProcessPrng` on Windows, `/dev/urandom` elsewhere.
#[cfg(feature = "std")]
pub fn os_random(buf: &mut [u8]) -> bool {
    #[cfg(windows)]
    {
        #[link(name = "bcryptprimitives", kind = "raw-dylib")]
        unsafe extern "system" {
            fn ProcessPrng(data: *mut u8, len: usize) -> i32;
        }
        // Documented to always succeed (it returns TRUE).
        unsafe { ProcessPrng(buf.as_mut_ptr(), buf.len()) != 0 }
    }
    #[cfg(not(windows))]
    {
        use std::io::Read;
        std::fs::File::open("/dev/urandom").and_then(|mut f| f.read_exact(buf)).is_ok()
    }
}

#[cfg(feature = "std")]
mod std_impl {
    use super::{error, SocketOp, SocketReply, FOREVER};
    use std::collections::HashMap;
    use std::io::{ErrorKind, Read, Write};
    use std::net::{IpAddr, Ipv4Addr, Ipv6Addr, Shutdown, SocketAddr, TcpListener, TcpStream, ToSocketAddrs, UdpSocket};
    use std::sync::{Arc, Mutex, OnceLock};
    use std::time::Duration;

    /// Is a socket ready? The one question std has no answer to: `poll`, or
    /// Windows' `WSAPoll`. Switching the socket to non-blocking and peeking, as
    /// this once did, makes a write another thread is at fail.
    #[cfg(windows)]
    fn ready(s: &impl std::os::windows::io::AsRawSocket, write: bool, timeout_ms: i32) -> bool {
        #[repr(C)]
        struct PollFd {
            fd: usize,
            events: i16,
            revents: i16,
        }
        #[link(name = "ws2_32")]
        unsafe extern "system" {
            fn WSAPoll(fds: *mut PollFd, count: u32, timeout: i32) -> i32;
        }
        let mut one = PollFd { fd: s.as_raw_socket() as usize, events: if write { 0x0010 } else { 0x0300 }, revents: 0 };
        // An error or a hang-up is an answer as well: the read then says which.
        unsafe { WSAPoll(&mut one, 1, timeout_ms) != 0 }
    }

    #[cfg(unix)]
    fn ready(s: &impl std::os::fd::AsRawFd, write: bool, timeout_ms: i32) -> bool {
        #[repr(C)]
        struct PollFd {
            fd: i32,
            events: i16,
            revents: i16,
        }
        unsafe extern "C" {
            fn poll(fds: *mut PollFd, count: usize, timeout: i32) -> i32;
        }
        let mut one = PollFd { fd: s.as_raw_fd(), events: if write { 4 } else { 1 }, revents: 0 };
        unsafe { poll(&mut one, 1, timeout_ms) != 0 }
    }

    enum Sock {
        Tcp(Arc<TcpStream>),
        Listener(Arc<TcpListener>),
        Udp(Arc<UdpSocket>),
    }

    impl Sock {
        fn clone_ref(&self) -> Sock {
            match self {
                Sock::Tcp(s) => Sock::Tcp(s.clone()),
                Sock::Listener(s) => Sock::Listener(s.clone()),
                Sock::Udp(s) => Sock::Udp(s.clone()),
            }
        }
    }

    struct Table {
        next: u64,
        socks: HashMap<u64, Sock>,
    }

    fn table() -> &'static Mutex<Table> {
        static T: OnceLock<Mutex<Table>> = OnceLock::new();
        T.get_or_init(|| Mutex::new(Table { next: 1, socks: HashMap::new() }))
    }

    fn add(s: Sock) -> SocketReply {
        let mut t = table().lock().unwrap();
        let h = t.next;
        t.next += 1;
        t.socks.insert(h, s);
        SocketReply::Handle(h)
    }

    /// The socket behind `h`, cloned out so the table lock is not held while
    /// it blocks (another thread may close or use another socket meanwhile).
    fn get(h: u64) -> Option<Sock> {
        table().lock().unwrap().socks.get(&h).map(Sock::clone_ref)
    }

    fn ip(addr: &[u8]) -> Option<IpAddr> {
        match addr.len() {
            4 => Some(IpAddr::V4(Ipv4Addr::new(addr[0], addr[1], addr[2], addr[3]))),
            16 => {
                let mut b = [0u8; 16];
                b.copy_from_slice(addr);
                Some(IpAddr::V6(Ipv6Addr::from(b)))
            }
            _ => None,
        }
    }

    fn bytes(ip: IpAddr) -> Vec<u8> {
        match ip {
            IpAddr::V4(a) => a.octets().to_vec(),
            IpAddr::V6(a) => a.octets().to_vec(),
        }
    }

    fn timeout(ms: u32) -> Option<Duration> {
        (ms != FOREVER).then(|| Duration::from_millis(ms.max(1) as u64))
    }

    fn code(e: &std::io::Error) -> i32 {
        match e.kind() {
            ErrorKind::ConnectionRefused => error::CONNECTION_REFUSED,
            ErrorKind::ConnectionReset => error::CONNECTION_RESET,
            ErrorKind::ConnectionAborted => error::CONNECTION_ABORTED,
            ErrorKind::NotConnected => error::NOT_CONNECTED,
            ErrorKind::AddrInUse => error::ADDRESS_ALREADY_IN_USE,
            ErrorKind::AddrNotAvailable => error::ADDRESS_NOT_AVAILABLE,
            ErrorKind::TimedOut => error::TIMED_OUT,
            ErrorKind::WouldBlock => error::WOULD_BLOCK,
            ErrorKind::PermissionDenied => error::ACCESS_DENIED,
            ErrorKind::InvalidInput => error::INVALID_ARGUMENT,
            ErrorKind::Interrupted => error::INTERRUPTED,
            ErrorKind::BrokenPipe => error::SHUTDOWN,
            _ => error::SOCKET_ERROR,
        }
    }

    fn timed_out(e: &std::io::Error) -> bool {
        matches!(e.kind(), ErrorKind::WouldBlock | ErrorKind::TimedOut)
    }

    pub fn std_socket(op: SocketOp<'_>) -> SocketReply {
        use SocketReply::*;
        match op {
            SocketOp::Resolve(name) => {
                if let Ok(a) = name.parse::<IpAddr>() {
                    return Addresses(vec![bytes(a)]);
                }
                match (name, 0u16).to_socket_addrs() {
                    Ok(list) => {
                        let mut out: Vec<Vec<u8>> = Vec::new();
                        for a in list {
                            let b = bytes(a.ip());
                            if !out.contains(&b) {
                                out.push(b);
                            }
                        }
                        if out.is_empty() { Error(error::HOST_NOT_FOUND) } else { Addresses(out) }
                    }
                    Err(_) => Error(error::HOST_NOT_FOUND),
                }
            }
            SocketOp::HostName => Name(
                std::env::var("COMPUTERNAME")
                    .or_else(|_| std::env::var("HOSTNAME"))
                    .ok()
                    .or_else(|| std::fs::read_to_string("/etc/hostname").ok().map(|s| s.trim().to_string()))
                    .unwrap_or_else(|| "localhost".into()),
            ),
            SocketOp::Connect { addr, port, timeout_ms } => {
                let Some(ip) = ip(addr) else { return Error(error::ADDRESS_FAMILY_NOT_SUPPORTED) };
                let sa = SocketAddr::new(ip, port);
                let r = match timeout(timeout_ms) {
                    Some(t) => TcpStream::connect_timeout(&sa, t),
                    None => TcpStream::connect(sa),
                };
                match r {
                    Ok(s) => add(Sock::Tcp(Arc::new(s))),
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::Listen { addr, port, backlog: _ } => {
                let Some(ip) = ip(addr) else { return Error(error::ADDRESS_FAMILY_NOT_SUPPORTED) };
                match TcpListener::bind(SocketAddr::new(ip, port)) {
                    Ok(l) => add(Sock::Listener(Arc::new(l))),
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::Accept { h, timeout_ms } => {
                let Some(Sock::Listener(l)) = get(h) else { return Error(error::INVALID_ARGUMENT) };
                // Between the look and the accept another thread may take the
                // connection: never block in the accept itself.
                let _ = l.set_nonblocking(true);
                let until = (timeout_ms != FOREVER).then(|| std::time::Instant::now() + Duration::from_millis(timeout_ms as u64));
                let r = loop {
                    match l.accept() {
                        Err(e) if e.kind() == ErrorKind::WouldBlock => {
                            let left = until.map_or(100, |u| u.saturating_duration_since(std::time::Instant::now()).as_millis().min(100) as i32);
                            if left == 0 {
                                break Err(e);
                            }
                            if get(h).is_none() {
                                return Error(error::INTERRUPTED);
                            }
                            ready(&*l, false, left);
                        }
                        other => break other,
                    }
                };
                match r {
                    Ok((s, _)) => {
                        let _ = s.set_nonblocking(false);
                        add(Sock::Tcp(Arc::new(s)))
                    }
                    Err(e) if timed_out(&e) => TimedOut,
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::UdpBind { addr, port } => {
                let Some(ip) = ip(addr) else { return Error(error::ADDRESS_FAMILY_NOT_SUPPORTED) };
                match UdpSocket::bind(SocketAddr::new(ip, port)) {
                    Ok(u) => add(Sock::Udp(Arc::new(u))),
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::Send { h, data } => match get(h) {
                Some(Sock::Tcp(s)) => loop {
                    match (&*s).write(data) {
                        Ok(n) => break Count(n),
                        // `Available` looks with the socket non-blocking
                        Err(e) if e.kind() == ErrorKind::WouldBlock => {
                            ready(&*s, true, 50);
                        }
                        Err(e) => break Error(code(&e)),
                    }
                },
                Some(Sock::Udp(u)) => match u.send(data) {
                    Ok(n) => Count(n),
                    Err(e) => Error(code(&e)),
                },
                _ => Error(error::NOT_CONNECTED),
            },
            SocketOp::Recv { h, max, timeout_ms } => {
                let mut buf = vec![0u8; max.max(1)];
                let r = match get(h) {
                    Some(Sock::Tcp(s)) => {
                        let _ = s.set_read_timeout(timeout(timeout_ms));
                        (&*s).read(&mut buf)
                    }
                    Some(Sock::Udp(u)) => {
                        let _ = u.set_read_timeout(timeout(timeout_ms));
                        u.recv(&mut buf)
                    }
                    _ => return Error(error::NOT_CONNECTED),
                };
                match r {
                    Ok(n) => {
                        buf.truncate(n);
                        Data(buf)
                    }
                    Err(e) if timed_out(&e) => TimedOut,
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::SendTo { h, addr, port, data } => {
                let Some(Sock::Udp(u)) = get(h) else { return Error(error::INVALID_ARGUMENT) };
                let Some(ip) = ip(addr) else { return Error(error::ADDRESS_FAMILY_NOT_SUPPORTED) };
                match u.send_to(data, SocketAddr::new(ip, port)) {
                    Ok(n) => Count(n),
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::RecvFrom { h, max, timeout_ms } => {
                let Some(Sock::Udp(u)) = get(h) else { return Error(error::INVALID_ARGUMENT) };
                let _ = u.set_read_timeout(timeout(timeout_ms));
                let mut buf = vec![0u8; max.max(1)];
                match u.recv_from(&mut buf) {
                    Ok((n, from)) => {
                        buf.truncate(n);
                        From(buf, bytes(from.ip()), from.port())
                    }
                    Err(e) if timed_out(&e) => TimedOut,
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::Available { h } => {
                let mut probe = [0u8; 65536];
                match get(h) {
                    Some(Sock::Tcp(s)) => {
                        let _ = s.set_nonblocking(true);
                        let r = s.peek(&mut probe);
                        let _ = s.set_nonblocking(false);
                        match r {
                            Ok(n) => Count(n),
                            Err(e) if e.kind() == ErrorKind::WouldBlock => Count(0),
                            Err(e) => Error(code(&e)),
                        }
                    }
                    Some(Sock::Udp(u)) => {
                        let _ = u.set_nonblocking(true);
                        let r = u.peek(&mut probe);
                        let _ = u.set_nonblocking(false);
                        Count(r.unwrap_or(0))
                    }
                    _ => Count(0),
                }
            }
            SocketOp::Poll { h, write, timeout_ms } => {
                let until = (timeout_ms != FOREVER).then(|| std::time::Instant::now() + Duration::from_millis(timeout_ms as u64));
                loop {
                    // in pieces: closing the socket ends the wait
                    let left = until.map_or(100, |u| u.saturating_duration_since(std::time::Instant::now()).as_millis().min(100) as i32);
                    let is = match get(h) {
                        Some(Sock::Tcp(s)) => ready(&*s, write, left),
                        Some(Sock::Udp(u)) => ready(&*u, write, left),
                        Some(Sock::Listener(l)) => !write && ready(&*l, false, left),
                        None => return Error(error::INVALID_ARGUMENT),
                    };
                    if is || left == 0 {
                        return Bool(is);
                    }
                }
            }
            SocketOp::Shutdown { h, how } => {
                if let Some(Sock::Tcp(s)) = get(h) {
                    let how = match how {
                        0 => Shutdown::Read,
                        1 => Shutdown::Write,
                        _ => Shutdown::Both,
                    };
                    let _ = s.shutdown(how);
                }
                Done
            }
            SocketOp::Close { h } => {
                if let Some(Sock::Tcp(s)) = table().lock().unwrap().socks.remove(&h) {
                    let _ = s.shutdown(Shutdown::Both);
                }
                Done
            }
            SocketOp::LocalEndPoint { h } => {
                let a = match get(h) {
                    Some(Sock::Tcp(s)) => s.local_addr(),
                    Some(Sock::Listener(l)) => l.local_addr(),
                    Some(Sock::Udp(u)) => u.local_addr(),
                    None => return Error(error::INVALID_ARGUMENT),
                };
                match a {
                    Ok(a) => EndPoint(bytes(a.ip()), a.port()),
                    Err(e) => Error(code(&e)),
                }
            }
            SocketOp::RemoteEndPoint { h } => match get(h) {
                Some(Sock::Tcp(s)) => match s.peer_addr() {
                    Ok(a) => EndPoint(bytes(a.ip()), a.port()),
                    Err(e) => Error(code(&e)),
                },
                _ => Error(error::NOT_CONNECTED),
            },
            SocketOp::NoDelay { h, on } => {
                if let Some(Sock::Tcp(s)) = get(h) {
                    let _ = s.set_nodelay(on);
                }
                Done
            }
            SocketOp::Activity { .. } => Error(error::OPERATION_NOT_SUPPORTED),
        }
    }
}
