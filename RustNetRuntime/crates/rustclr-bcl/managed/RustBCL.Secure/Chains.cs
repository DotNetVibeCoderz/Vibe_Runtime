using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using RustBCL.Secure;

namespace RustBCL.Secure
{
    static class Pem
    {
        /// <summary>The first block with that label, decoded; null if there is none.</summary>
        public static byte[] Find(string text, string label) { foreach (byte[] b in All(text, label)) return b; return null; }

        public static IEnumerable<byte[]> All(string text, string label)
        {
            string head = "-----BEGIN " + label + "-----", tail = "-----END " + label + "-----";
            for (int at = 0; (at = text.IndexOf(head, at, StringComparison.Ordinal)) >= 0;)
            {
                at += head.Length;
                int end = text.IndexOf(tail, at, StringComparison.Ordinal);
                if (end < 0) yield break;
                yield return Convert.FromBase64String(text.Substring(at, end - at));
                at = end + tail.Length;
            }
        }

        public static string Write(string label, byte[] data)
        {
            string body = Convert.ToBase64String(data);
            var s = new StringBuilder("-----BEGIN ").Append(label).Append("-----\n");
            for (int at = 0; at < body.Length; at += 64) s.Append(body, at, Math.Min(64, body.Length - at)).Append('\n');
            return s.Append("-----END ").Append(label).Append("-----").ToString();
        }
    }
}

namespace System.Security.Cryptography.X509Certificates
{
    public struct X509ChainStatus
    {
        public X509ChainStatusFlags Status { get; set; }
        public string StatusInformation { get => field ?? ""; set; }
    }

    public class X509ChainElement
    {
        internal X509ChainElement(X509Certificate2 certificate, X509ChainStatus[] status) { Certificate = certificate; ChainElementStatus = status; }
        public X509Certificate2 Certificate { get; }
        public X509ChainStatus[] ChainElementStatus { get; }
        public string Information => "";
    }

    public sealed class X509ChainElementCollection : ICollection, IEnumerable<X509ChainElement>
    {
        internal readonly List<X509ChainElement> All = new();
        internal X509ChainElementCollection() { }
        public int Count => All.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public X509ChainElement this[int index] => All[index];
        public void CopyTo(X509ChainElement[] array, int index) => All.CopyTo(array, index);
        void ICollection.CopyTo(Array array, int index) => ((ICollection)All).CopyTo(array, index);
        public X509ChainElementEnumerator GetEnumerator() => new X509ChainElementEnumerator(All);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        IEnumerator<X509ChainElement> IEnumerable<X509ChainElement>.GetEnumerator() => GetEnumerator();
    }

    public sealed class X509ChainElementEnumerator : IEnumerator, IEnumerator<X509ChainElement>
    {
        readonly List<X509ChainElement> _of;
        int _at = -1;
        internal X509ChainElementEnumerator(List<X509ChainElement> of) { _of = of; }
        public X509ChainElement Current => _of[_at];
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_at < _of.Count;
        public void Reset() => _at = -1;
        void IDisposable.Dispose() { }
    }

    public sealed class X509ChainPolicy
    {
        DateTime _time = DateTime.Now;
        public X509ChainPolicy() { Reset(); }
        public bool DisableCertificateDownloads { get; set; }
        public bool VerificationTimeIgnored { get; set; }
        public OidCollection ApplicationPolicy { get; private set; }
        public OidCollection CertificatePolicy { get; private set; }
        public X509Certificate2Collection ExtraStore { get; private set; }
        public X509Certificate2Collection CustomTrustStore { get; private set; }
        public X509RevocationMode RevocationMode { get; set; }
        public X509RevocationFlag RevocationFlag { get; set; }
        public X509VerificationFlags VerificationFlags { get; set; }
        public X509ChainTrustMode TrustMode { get; set; }
        public DateTime VerificationTime { get => _time; set { _time = value; VerificationTimeIgnored = false; } }
        public TimeSpan UrlRetrievalTimeout { get; set; }

        public void Reset()
        {
            (ApplicationPolicy, CertificatePolicy, ExtraStore, CustomTrustStore) = (new(), new(), new(), new());
            (RevocationMode, RevocationFlag, VerificationFlags, TrustMode) = (X509RevocationMode.Online, X509RevocationFlag.ExcludeRoot, X509VerificationFlags.NoFlag, X509ChainTrustMode.System);
            (_time, VerificationTimeIgnored, UrlRetrievalTimeout, DisableCertificateDownloads) = (DateTime.Now, true, TimeSpan.Zero, false);
        }

        public X509ChainPolicy Clone()
        {
            var c = (X509ChainPolicy)MemberwiseClone();
            (c.ApplicationPolicy, c.CertificatePolicy) = (new(), new());
            foreach (var o in ApplicationPolicy) c.ApplicationPolicy.Add(o);
            foreach (var o in CertificatePolicy) c.CertificatePolicy.Add(o);
            (c.ExtraStore, c.CustomTrustStore) = (new(ExtraStore), new(CustomTrustStore));
            return c;
        }
    }

    public class X509Chain : IDisposable
    {
        X509ChainPolicy _policy;
        public X509Chain() { }
        public X509Chain(bool useMachineContext) { }
        public static X509Chain Create() => new X509Chain();
        public X509ChainElementCollection ChainElements { get; private set; } = new();
        public X509ChainPolicy ChainPolicy { get => _policy ??= new(); set => _policy = value ?? throw new ArgumentNullException(nameof(value)); }
        public X509ChainStatus[] ChainStatus { get; private set; } = new X509ChainStatus[0];
        public IntPtr ChainContext => IntPtr.Zero;
        public void Dispose() { Dispose(true); }
        protected virtual void Dispose(bool disposing) { if (disposing) Reset(); }
        public void Reset() { ChainElements = new(); ChainStatus = new X509ChainStatus[0]; }

        public bool Build(X509Certificate2 certificate) => throw new PlatformNotSupportedException("Certificate chains are not checked here.");
    }

    /// <summary>A store that lives as long as the process: there is none of the system's.</summary>
    public sealed class X509Store : IDisposable
    {
        static readonly Dictionary<string, X509Certificate2Collection> s_all = new();
        X509Certificate2Collection _of;

        public X509Store() : this("My", StoreLocation.CurrentUser) { }
        public X509Store(string storeName) : this(storeName, StoreLocation.CurrentUser) { }
        public X509Store(StoreName storeName) : this(storeName, StoreLocation.CurrentUser) { }
        public X509Store(StoreLocation storeLocation) : this("My", storeLocation) { }
        public X509Store(StoreName storeName, StoreLocation storeLocation) : this(storeName == StoreName.CertificateAuthority ? "CA" : storeName.ToString(), storeLocation) { }
        public X509Store(StoreName storeName, StoreLocation storeLocation, OpenFlags flags) : this(storeName, storeLocation) { Open(flags); }
        public X509Store(string storeName, StoreLocation storeLocation) { (Name, Location) = (storeName, storeLocation); }
        public X509Store(string storeName, StoreLocation storeLocation, OpenFlags flags) : this(storeName, storeLocation) { Open(flags); }
        public IntPtr StoreHandle => IntPtr.Zero;
        public StoreLocation Location { get; }
        public string Name { get; }
        public bool IsOpen => _of != null;
        public X509Certificate2Collection Certificates { get { lock (s_all) return _of == null ? new() : new(_of); } }

        public void Open(OpenFlags flags)
        {
            string key = Location + "/" + Name;
            lock (s_all) if (!s_all.TryGetValue(key, out _of)) s_all[key] = _of = new();
        }

        X509Certificate2Collection Opened => _of ?? throw new CryptographicException("The X509 certificate store has not been opened.");
        public void Add(X509Certificate2 certificate) { ArgumentNullException.ThrowIfNull(certificate); lock (s_all) if (!Opened.Contains(certificate)) _of.Add(certificate); }
        public void AddRange(X509Certificate2Collection certificates) { foreach (var c in certificates) Add(c); }
        public void Remove(X509Certificate2 certificate) { ArgumentNullException.ThrowIfNull(certificate); lock (s_all) Opened.Remove(certificate); }
        public void RemoveRange(X509Certificate2Collection certificates) { foreach (var c in certificates) Remove(c); }
        public void Close() { _of = null; }
        public void Dispose() { Close(); }
    }
}
