using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    /// <summary>An IPv4 or IPv6 address.</summary>
    public class IPAddress
    {
        private readonly byte[] _bytes;
        private readonly long _scope;

        public static readonly IPAddress Any = new IPAddress(new byte[] { 0, 0, 0, 0 });
        public static readonly IPAddress Loopback = new IPAddress(new byte[] { 127, 0, 0, 1 });
        public static readonly IPAddress Broadcast = new IPAddress(new byte[] { 255, 255, 255, 255 });
        public static readonly IPAddress None = Broadcast;
        public static readonly IPAddress IPv6Any = new IPAddress(new byte[16]);
        public static readonly IPAddress IPv6Loopback = new IPAddress(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 });
        public static readonly IPAddress IPv6None = IPv6Any;

        public IPAddress(byte[] address) : this(address, 0) { }

        public IPAddress(byte[] address, long scopeid)
        {
            if (address == null) throw new ArgumentNullException("address");
            if (address.Length != 4 && address.Length != 16) throw new ArgumentException("An invalid IP address was specified.", "address");
            _bytes = (byte[])address.Clone();
            _scope = scopeid;
        }

        public IPAddress(ReadOnlySpan<byte> address) : this(address.ToArray(), 0) { }
        public IPAddress(ReadOnlySpan<byte> address, long scopeid) : this(address.ToArray(), scopeid) { }

        /// <summary>An IPv4 address from its value in network byte order read as little-endian (what .NET does).</summary>
        public IPAddress(long newAddress)
        {
            if (newAddress < 0 || newAddress > 0xFFFFFFFFL) throw new ArgumentOutOfRangeException("newAddress");
            _bytes = new byte[] { (byte)newAddress, (byte)(newAddress >> 8), (byte)(newAddress >> 16), (byte)(newAddress >> 24) };
        }

        public AddressFamily AddressFamily => _bytes.Length == 4 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6;
        public long ScopeId { get => _scope; set { } }
        public bool IsIPv4MappedToIPv6
        {
            get
            {
                if (_bytes.Length != 16) return false;
                for (int i = 0; i < 10; i++) if (_bytes[i] != 0) return false;
                return _bytes[10] == 0xFF && _bytes[11] == 0xFF;
            }
        }
        // What .NET's own code asks an address of its library for.
        internal uint PrivateAddress => (uint)(_bytes[0] | _bytes[1] << 8 | _bytes[2] << 16 | _bytes[3] << 24);
        internal uint PrivateIPv4Address => PrivateAddress;
        public bool IsIPv6Multicast => _bytes.Length == 16 && _bytes[0] == 0xFF;
        public bool IsIPv6SiteLocal => _bytes.Length == 16 && _bytes[0] == 0xFE && (_bytes[1] & 0xC0) == 0xC0;
        public bool IsIPv6Teredo => _bytes.Length == 16 && _bytes[0] == 0x20 && _bytes[1] == 0x01 && _bytes[2] == 0 && _bytes[3] == 0;
        public bool IsIPv6UniqueLocal => _bytes.Length == 16 && (_bytes[0] & 0xFE) == 0xFC;
        public bool IsIPv6LinkLocal => _bytes.Length == 16 && _bytes[0] == 0xFE && (_bytes[1] & 0xC0) == 0x80;

        [Obsolete]
        public long Address
        {
            get
            {
                if (_bytes.Length != 4) throw new SocketException((int)SocketError.OperationNotSupported);
                return (long)(uint)(_bytes[0] | _bytes[1] << 8 | _bytes[2] << 16 | _bytes[3] << 24);
            }
            set { }
        }

        public byte[] GetAddressBytes() => (byte[])_bytes.Clone();

        public static bool IsLoopback(IPAddress address)
        {
            if (address == null) throw new ArgumentNullException("address");
            byte[] b = address._bytes;
            if (b.Length == 4) return b[0] == 127;
            if (address.IsIPv4MappedToIPv6) return b[12] == 127;
            for (int i = 0; i < 15; i++) if (b[i] != 0) return false;
            return b[15] == 1;
        }

        public IPAddress MapToIPv6()
        {
            if (_bytes.Length == 16) return this;
            var b = new byte[16];
            b[10] = 0xFF; b[11] = 0xFF;
            Array.Copy(_bytes, 0, b, 12, 4);
            return new IPAddress(b);
        }

        public IPAddress MapToIPv4()
        {
            if (_bytes.Length == 4) return this;
            return new IPAddress(new byte[] { _bytes[12], _bytes[13], _bytes[14], _bytes[15] });
        }

        public static short HostToNetworkOrder(short host) => (short)((host & 0xFF) << 8 | (host >> 8) & 0xFF);
        public static int HostToNetworkOrder(int host) => (int)((uint)host << 24 | ((uint)host & 0xFF00) << 8 | ((uint)host >> 8) & 0xFF00 | (uint)host >> 24);
        public static long HostToNetworkOrder(long host) => (long)((ulong)HostToNetworkOrder((int)host) << 32 | (uint)HostToNetworkOrder((int)(host >> 32)));
        public static short NetworkToHostOrder(short network) => HostToNetworkOrder(network);
        public static int NetworkToHostOrder(int network) => HostToNetworkOrder(network);
        public static long NetworkToHostOrder(long network) => HostToNetworkOrder(network);

        public static IPAddress Parse(string ipString)
        {
            if (ipString == null) throw new ArgumentNullException("ipString");
            IPAddress a;
            if (TryParse(ipString, out a)) return a;
            throw new FormatException("An invalid IP address was specified.");
        }

        public static bool TryParse(string ipString, out IPAddress address)
        {
            address = null;
            if (ipString == null) return false;
            string s = ipString.Trim();
            if (s.Length > 1 && s[0] == '[')
            {
                int close = s.IndexOf(']');
                if (close < 0) return false;
                s = s.Substring(1, close - 1);
            }
            long scope = 0;
            int pct = s.IndexOf('%');
            if (pct >= 0)
            {
                long.TryParse(s.Substring(pct + 1), out scope);
                s = s.Substring(0, pct);
            }
            byte[] b = s.IndexOf(':') >= 0 ? ParseV6(s) : ParseV4(s);
            if (b == null) return false;
            address = new IPAddress(b, scope);
            return true;
        }

        // inet_aton's forms, as .NET accepts them: "a.b.c.d", "a.b.c" (c fills
        // the last two bytes), "a.b" (b the last three) and "a".
        private static byte[] ParseV4(string s)
        {
            string[] parts = s.Split('.');
            if (parts.Length < 1 || parts.Length > 4) return null;
            var v = new long[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length == 0 || p.Length > 10) return null;
                long n = 0;
                for (int k = 0; k < p.Length; k++)
                {
                    char c = p[k];
                    if (c < '0' || c > '9') return null;
                    n = n * 10 + (c - '0');
                }
                v[i] = n;
            }
            for (int i = 0; i < v.Length - 1; i++) if (v[i] > 255) return null;
            long last = v[v.Length - 1];
            int restBytes = 5 - v.Length;
            if (last >= 1L << (8 * restBytes)) return null;
            var b = new byte[4];
            for (int i = 0; i < v.Length - 1; i++) b[i] = (byte)v[i];
            for (int k = 0; k < restBytes; k++) b[3 - k] = (byte)(last >> (8 * k));
            return b;
        }

        private static byte[] ParseV6(string s)
        {
            var words = new List<int>();
            int gap = -1;
            int i = 0;
            if (s.StartsWith("::")) { gap = 0; i = 2; if (s.Length == 2) return new byte[16]; }
            byte[] tail4 = null;
            while (i < s.Length)
            {
                int end = s.IndexOf(':', i);
                string part = end < 0 ? s.Substring(i) : s.Substring(i, end - i);
                if (part.IndexOf('.') >= 0)
                {
                    tail4 = part.Split('.').Length == 4 ? ParseV4(part) : null;
                    if (tail4 == null || end >= 0) return null;
                    i = s.Length;
                    break;
                }
                if (part.Length == 0 || part.Length > 4) return null;
                int v = 0;
                for (int k = 0; k < part.Length; k++)
                {
                    int d = Hex(part[k]);
                    if (d < 0) return null;
                    v = v * 16 + d;
                }
                words.Add(v);
                if (end < 0) { i = s.Length; break; }
                i = end + 1;
                if (i < s.Length && s[i] == ':')
                {
                    if (gap >= 0) return null;
                    gap = words.Count;
                    i++;
                }
                else if (i == s.Length) return null;
            }
            int total = words.Count + (tail4 != null ? 2 : 0);
            if (total > 8 || (gap < 0 && total != 8)) return null;
            var b = new byte[16];
            int at = 0;
            for (int w = 0; w < words.Count; w++)
            {
                if (w == gap) at += (8 - total) * 2;
                b[at++] = (byte)(words[w] >> 8);
                b[at++] = (byte)words[w];
            }
            if (gap == words.Count) at += (8 - total) * 2;
            if (tail4 != null) Array.Copy(tail4, 0, b, 12, 4);
            return b;
        }

        private static int Hex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        public override string ToString()
        {
            if (_bytes.Length == 4) return _bytes[0] + "." + _bytes[1] + "." + _bytes[2] + "." + _bytes[3];
            var w = new int[8];
            for (int i = 0; i < 8; i++) w[i] = _bytes[2 * i] << 8 | _bytes[2 * i + 1];
            // The longest run of two or more zero words becomes "::" (RFC 5952).
            int bestAt = -1, bestLen = 0;
            for (int i = 0; i < 8;)
            {
                if (w[i] != 0) { i++; continue; }
                int j = i;
                while (j < 8 && w[j] == 0) j++;
                if (j - i > bestLen && j - i >= 2) { bestAt = i; bestLen = j - i; }
                i = j;
            }
            var sb = new StringBuilder();
            for (int i = 0; i < 8; i++)
            {
                if (i == bestAt) { sb.Append("::"); i += bestLen - 1; continue; }
                if (sb.Length > 0 && sb[sb.Length - 1] != ':') sb.Append(':');
                if (IsIPv4MappedToIPv6 && i == 6)
                {
                    sb.Append(_bytes[12] + "." + _bytes[13] + "." + _bytes[14] + "." + _bytes[15]);
                    break;
                }
                sb.Append(w[i].ToString("x"));
            }
            if (_scope != 0) sb.Append('%').Append(_scope);
            return sb.ToString();
        }

        public override bool Equals(object comparand)
        {
            var o = comparand as IPAddress;
            if (o == null || o._bytes.Length != _bytes.Length) return false;
            for (int i = 0; i < _bytes.Length; i++) if (o._bytes[i] != _bytes[i]) return false;
            return o._scope == _scope;
        }

        public override int GetHashCode()
        {
            int h = 17;
            for (int i = 0; i < _bytes.Length; i++) h = h * 31 + _bytes[i];
            return h;
        }
    }

    public abstract class EndPoint
    {
        public virtual AddressFamily AddressFamily => throw new NotImplementedException();
    }

    public class IPEndPoint : EndPoint
    {
        public const int MinPort = 0;
        public const int MaxPort = 65535;
        private IPAddress _address;
        private int _port;

        public IPEndPoint(long address, int port) : this(new IPAddress(address), port) { }

        public IPEndPoint(IPAddress address, int port)
        {
            if (address == null) throw new ArgumentNullException("address");
            if (port < MinPort || port > MaxPort) throw new ArgumentOutOfRangeException("port");
            _address = address;
            _port = port;
        }

        public IPAddress Address { get => _address; set => _address = value ?? throw new ArgumentNullException("value"); }
        public int Port
        {
            get => _port;
            set
            {
                if (value < MinPort || value > MaxPort) throw new ArgumentOutOfRangeException("value");
                _port = value;
            }
        }
        public override AddressFamily AddressFamily => _address.AddressFamily;

        public static IPEndPoint Parse(string s)
        {
            IPEndPoint e;
            if (TryParse(s, out e)) return e;
            throw new FormatException("An invalid IPEndPoint was specified.");
        }

        public static bool TryParse(string s, out IPEndPoint result)
        {
            result = null;
            if (s == null) return false;
            int colon = s.LastIndexOf(':');
            int close = s.LastIndexOf(']');
            string host = s;
            int port = 0;
            bool v6Bare = s.IndexOf(':') != colon && close < 0;
            if (colon > close && !v6Bare)
            {
                if (!int.TryParse(s.Substring(colon + 1), out port) || port < 0 || port > MaxPort) return false;
                host = s.Substring(0, colon);
            }
            IPAddress a;
            if (!IPAddress.TryParse(host, out a)) return false;
            result = new IPEndPoint(a, port);
            return true;
        }

        public override string ToString() =>
            _address.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + _address + "]:" + _port : _address + ":" + _port;

        public override bool Equals(object comparand) =>
            comparand is IPEndPoint o && o._port == _port && o._address.Equals(_address);

        public override int GetHashCode() => _address.GetHashCode() ^ _port;
    }

    public class DnsEndPoint : EndPoint
    {
        public DnsEndPoint(string host, int port) : this(host, port, AddressFamily.Unspecified) { }

        public DnsEndPoint(string host, int port, AddressFamily addressFamily)
        {
            if (host == null) throw new ArgumentNullException("host");
            if (port < 0 || port > 65535) throw new ArgumentOutOfRangeException("port");
            Host = host;
            Port = port;
            _family = addressFamily;
        }

        private readonly AddressFamily _family;
        public string Host { get; }
        public int Port { get; }
        public override AddressFamily AddressFamily => _family;
        public override string ToString() => _family + "/" + Host + ":" + Port;
    }

    public class IPHostEntry
    {
        public string HostName { get; set; }
        public string[] Aliases { get; set; } = new string[0];
        public IPAddress[] AddressList { get; set; } = new IPAddress[0];
    }

    /// <summary>Name resolution, through the host's resolver.</summary>
    public static class Dns
    {
        public static IPAddress[] GetHostAddresses(string hostNameOrAddress)
        {
            if (hostNameOrAddress == null) throw new ArgumentNullException("hostNameOrAddress");
            IPAddress literal;
            if (IPAddress.TryParse(hostNameOrAddress, out literal)) return new[] { literal };
            byte[] packed = SocketPal.Resolve(hostNameOrAddress);
            if (packed == null || packed.Length == 0)
                throw new SocketException((int)SocketError.HostNotFound, "No such host is known: " + hostNameOrAddress);
            var list = new List<IPAddress>();
            for (int i = 0; i < packed.Length;)
            {
                int len = packed[i++];
                var b = new byte[len];
                Array.Copy(packed, i, b, 0, len);
                i += len;
                list.Add(new IPAddress(b));
            }
            return list.ToArray();
        }

        public static IPHostEntry GetHostEntry(string hostNameOrAddress) =>
            new IPHostEntry { HostName = hostNameOrAddress, AddressList = GetHostAddresses(hostNameOrAddress) };

        public static IPHostEntry GetHostEntry(IPAddress address)
        {
            if (address == null) throw new ArgumentNullException("address");
            return new IPHostEntry { HostName = address.ToString(), AddressList = new[] { address } };
        }

        public static string GetHostName() => SocketPal.HostName();

        public static IPAddress[] GetHostAddresses(string hostNameOrAddress, AddressFamily family)
        {
            var all = GetHostAddresses(hostNameOrAddress);
            if (family == AddressFamily.Unspecified) return all;
            all = Array.FindAll(all, a => a.AddressFamily == family);
            return all.Length > 0 ? all : throw new SocketException((int)SocketError.NoData);
        }

        public static IPHostEntry GetHostEntry(string hostNameOrAddress, AddressFamily family) =>
            new IPHostEntry { HostName = hostNameOrAddress, AddressList = GetHostAddresses(hostNameOrAddress, family) };

        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress) => GetHostAddressesAsync(hostNameOrAddress, AddressFamily.Unspecified, CancellationToken.None);
        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress, CancellationToken cancellationToken) => GetHostAddressesAsync(hostNameOrAddress, AddressFamily.Unspecified, cancellationToken);
        public static Task<IPAddress[]> GetHostAddressesAsync(string hostNameOrAddress, AddressFamily family, CancellationToken cancellationToken = default) =>
            IPAddress.TryParse(hostNameOrAddress, out _) ? Task.FromResult(GetHostAddresses(hostNameOrAddress, family)) : Task.Run(() => GetHostAddresses(hostNameOrAddress, family), cancellationToken).WaitAsync(cancellationToken);

        public static Task<IPHostEntry> GetHostEntryAsync(string hostNameOrAddress) => GetHostEntryAsync(hostNameOrAddress, AddressFamily.Unspecified, CancellationToken.None);
        public static Task<IPHostEntry> GetHostEntryAsync(string hostNameOrAddress, CancellationToken cancellationToken) => GetHostEntryAsync(hostNameOrAddress, AddressFamily.Unspecified, cancellationToken);
        public static Task<IPHostEntry> GetHostEntryAsync(string hostNameOrAddress, AddressFamily family, CancellationToken cancellationToken = default) =>
            Task.Run(() => GetHostEntry(hostNameOrAddress, family), cancellationToken).WaitAsync(cancellationToken);
        public static Task<IPHostEntry> GetHostEntryAsync(IPAddress address) => Task.FromResult(GetHostEntry(address));
    }
}
