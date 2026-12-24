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

        // ---- building

        const X509ChainStatusFlags Unknown = X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;

        static string Say(X509ChainStatusFlags f) => f switch
        {
            X509ChainStatusFlags.NotTimeValid => "A required certificate is not within its validity period.",
            X509ChainStatusFlags.NotSignatureValid => "The signature of the certificate cannot be verified.",
            X509ChainStatusFlags.NotValidForUsage => "The certificate is not valid for the requested usage.",
            X509ChainStatusFlags.UntrustedRoot => "A certificate chain processed, but terminated in a root certificate which is not trusted by the trust provider.",
            X509ChainStatusFlags.PartialChain => "A certificate chain could not be built to a trusted root authority.",
            X509ChainStatusFlags.InvalidBasicConstraints => "A certificate's basic constraint extension has not been observed.",
            X509ChainStatusFlags.HasNotPermittedNameConstraint or X509ChainStatusFlags.HasExcludedNameConstraint => "The certificate has a name an authority above it may not speak for.",
            X509ChainStatusFlags.HasNotSupportedCriticalExtension => "The certificate has a critical extension that is not supported.",
            X509ChainStatusFlags.HasWeakSignature => "The certificate was signed with a weak hash algorithm.",
            X509ChainStatusFlags.RevocationStatusUnknown => "The revocation function was unable to check revocation for the certificate.",
            X509ChainStatusFlags.OfflineRevocation => "The revocation function was unable to check revocation because the revocation server was offline.",
            _ => f.ToString(),
        };

        static X509ChainStatus[] Apart(X509ChainStatusFlags flags)
        {
            var all = new List<X509ChainStatus>();
            for (int bit = 0; bit < 31; bit++)
            {
                var f = (X509ChainStatusFlags)(1 << bit);
                if ((flags & f) != 0) all.Add(new X509ChainStatus { Status = f, StatusInformation = Say(f) });
            }
            return all.ToArray();
        }

        /// <summary>Who may have signed `of`, the trusted first.</summary>
        List<X509Certificate2> Above(X509Certificate2 of)
        {
            byte[] name = of.IssuerName.RawData;
            var all = new List<X509Certificate2>();
            void Look(IEnumerable<X509Certificate2> from) { foreach (var c in from) if (Vouch.Same(c.SubjectName.RawData, name)) all.Add(c); }
            Look(ChainPolicy.CustomTrustStore);
            if (ChainPolicy.TrustMode == X509ChainTrustMode.System) { all.AddRange(Trusted.Of(name)); Look(X509Store.Added("Root")); }
            Look(ChainPolicy.ExtraStore);
            Look(X509Store.Added("CA"));
            Look(X509Store.Added("My"));
            return all;
        }

        bool Trusts(X509Certificate2 root)
        {
            IEnumerable<X509Certificate2> all = ChainPolicy.TrustMode == X509ChainTrustMode.System ? Trusted.Of(root.SubjectName.RawData) : ChainPolicy.CustomTrustStore;
            foreach (var c in all) if (Vouch.Same(c._raw, root._raw)) return true;
            if (ChainPolicy.TrustMode == X509ChainTrustMode.System)
                foreach (var c in X509Store.Added("Root")) if (Vouch.Same(c._raw, root._raw)) return true;
            return false;
        }

        public bool Build(X509Certificate2 certificate)
        {
            if (certificate == null || certificate._raw == null) throw new ArgumentException("The certificate is invalid.", nameof(certificate));
            Reset();
            var policy = ChainPolicy;
            var path = new List<X509Certificate2> { certificate };
            var flags = new List<X509ChainStatusFlags> { 0 };
            while (true)
            {
                X509Certificate2 at = path[^1];
                if (Vouch.Alone(at))
                {
                    if (Vouch.Signed(at, at, out _) == 0) flags[^1] |= X509ChainStatusFlags.NotSignatureValid;
                    if (!Trusts(at)) flags[^1] |= X509ChainStatusFlags.UntrustedRoot;
                    break;
                }
                X509Certificate2 next = null, named = null;
                bool weak = false;
                foreach (var c in Above(at))
                {
                    if (path.Exists(p => Vouch.Same(p._raw, c._raw)) || !Vouch.KeyFits(at, c)) continue;
                    int signed = Vouch.Signed(at, c, out weak);
                    if (signed == 1) { next = c; break; }
                    // One whose way of signing is not known here stands for itself only if nothing better comes.
                    named ??= c;
                }
                if (next == null)
                {
                    if (named == null || path.Count >= 12) { flags[^1] |= X509ChainStatusFlags.PartialChain; break; }
                    flags[^1] |= X509ChainStatusFlags.NotSignatureValid;
                    next = named;
                }
                else if (weak) flags[^1] |= X509ChainStatusFlags.HasWeakSignature;
                path.Add(next);
                flags.Add(0);
                if (path.Count > 12) { flags[^1] |= X509ChainStatusFlags.PartialChain; break; }
            }

            DateTime now = (policy.VerificationTimeIgnored ? DateTime.Now : policy.VerificationTime).ToUniversalTime();
            for (int i = 0; i < path.Count; i++)
            {
                X509Certificate2 c = path[i];
                bool root = i > 0 && i == path.Count - 1 && Vouch.Alone(c);
                if (now < c.It.From || now > c.It.To) flags[i] |= X509ChainStatusFlags.NotTimeValid;
                foreach (var e in c.Extensions)
                {
                    if (e is X509BasicConstraintsExtension b && i > 0)
                    {
                        if (!b.CertificateAuthority || b.HasPathLengthConstraint && Between(path, i) > b.PathLengthConstraint) flags[i] |= X509ChainStatusFlags.InvalidBasicConstraints;
                    }
                    else if (e is X509KeyUsageExtension u && i > 0)
                    {
                        if ((u.KeyUsages & X509KeyUsageFlags.KeyCertSign) == 0) flags[i] |= X509ChainStatusFlags.NotValidForUsage;
                    }
                    else if (e is X509EnhancedKeyUsageExtension k && !root)
                    {
                        foreach (var wanted in policy.ApplicationPolicy)
                        {
                            bool found = false;
                            foreach (var has in k.EnhancedKeyUsages) found |= has.Value == wanted.Value || has.Value == "2.5.29.37.0";
                            if (!found) flags[i] |= X509ChainStatusFlags.NotValidForUsage;
                        }
                    }
                    else if (e.Oid.Value == "2.5.29.30" && i > 0) flags[0] |= Vouch.Named(e.RawData, certificate);
                    else if (e.Critical && !Understood(e.Oid.Value)) flags[i] |= X509ChainStatusFlags.HasNotSupportedCriticalExtension;
                }
                // An authority says that it is one; the oldest roots could not yet.
                if (i > 0 && !root && Vouch.Extension(c, "2.5.29.19") == null) flags[i] |= X509ChainStatusFlags.InvalidBasicConstraints;
                bool asked = policy.RevocationFlag switch { X509RevocationFlag.EndCertificateOnly => i == 0, X509RevocationFlag.ExcludeRoot => !Vouch.Alone(c), _ => true };
                // Nothing here fetches a revocation list, and it says so.
                if (policy.RevocationMode != X509RevocationMode.NoCheck && asked) flags[i] |= Unknown;
            }

            X509ChainStatusFlags all = 0, bad = 0;
            for (int i = 0; i < path.Count; i++)
            {
                all |= flags[i];
                bad |= flags[i] & ~Forgiven(policy.VerificationFlags, i == 0, i == path.Count - 1 && Vouch.Alone(path[i]));
                ChainElements.All.Add(new X509ChainElement(path[i], Apart(flags[i])));
            }
            ChainStatus = Apart(all);
            return bad == 0;
        }

        /// <summary>How many authorities stand between the one at `i` and the certificate.</summary>
        static int Between(List<X509Certificate2> path, int i)
        {
            int n = 0;
            for (int j = 1; j < i; j++) if (!Vouch.Alone(path[j])) n++;
            return n;
        }

        static bool Understood(string oid) => oid is "2.5.29.14" or "2.5.29.15" or "2.5.29.17" or "2.5.29.18" or "2.5.29.19" or "2.5.29.30" or "2.5.29.31"
            or "2.5.29.32" or "2.5.29.33" or "2.5.29.35" or "2.5.29.36" or "2.5.29.37" or "2.5.29.46" or "2.5.29.54" or "1.3.6.1.5.5.7.1.1" or "1.3.6.1.5.5.7.1.24";

        static X509ChainStatusFlags Forgiven(X509VerificationFlags f, bool end, bool root)
        {
            X509ChainStatusFlags s = 0;
            if ((f & X509VerificationFlags.IgnoreNotTimeValid) != 0) s |= X509ChainStatusFlags.NotTimeValid;
            if ((f & X509VerificationFlags.IgnoreNotTimeNested) != 0) s |= X509ChainStatusFlags.NotTimeNested;
            if ((f & X509VerificationFlags.IgnoreInvalidBasicConstraints) != 0) s |= X509ChainStatusFlags.InvalidBasicConstraints;
            if ((f & X509VerificationFlags.AllowUnknownCertificateAuthority) != 0) s |= X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain;
            if ((f & X509VerificationFlags.IgnoreWrongUsage) != 0) s |= X509ChainStatusFlags.NotValidForUsage;
            if ((f & X509VerificationFlags.IgnoreInvalidName) != 0) s |= X509ChainStatusFlags.InvalidNameConstraints | X509ChainStatusFlags.HasNotSupportedNameConstraint | X509ChainStatusFlags.HasNotDefinedNameConstraint | X509ChainStatusFlags.HasNotPermittedNameConstraint | X509ChainStatusFlags.HasExcludedNameConstraint;
            if ((f & X509VerificationFlags.IgnoreInvalidPolicy) != 0) s |= X509ChainStatusFlags.InvalidPolicyConstraints | X509ChainStatusFlags.NoIssuanceChainPolicy;
            var revoked = root ? X509VerificationFlags.IgnoreRootRevocationUnknown : end ? X509VerificationFlags.IgnoreEndRevocationUnknown : X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown;
            if ((f & revoked) != 0) s |= Unknown;
            return s;
        }
    }

    /// <summary>A store that lives as long as the process. The machine's "Root" starts with
    /// the certificates trusted from the start; what a program adds is gone when it ends.</summary>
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
        public X509Certificate2Collection Certificates
        {
            get
            {
                var all = new X509Certificate2Collection();
                if (_of == null) return all;
                if (Machine) foreach (var c in Trusted.Of(null)) all.Add(c);
                lock (s_all) all.AddRange(_of);
                return all;
            }
        }

        bool Machine => Location == StoreLocation.LocalMachine && string.Equals(Name, "Root", StringComparison.OrdinalIgnoreCase);

        public void Open(OpenFlags flags)
        {
            string key = Location + "/" + Name.ToUpperInvariant();
            lock (s_all) if (!s_all.TryGetValue(key, out _of)) s_all[key] = _of = new();
        }

        /// <summary>What programs put into the stores of that name.</summary>
        internal static List<X509Certificate2> Added(string name)
        {
            var all = new List<X509Certificate2>();
            lock (s_all)
                foreach (var where in new[] { "CurrentUser/", "LocalMachine/" })
                    if (s_all.TryGetValue(where + name.ToUpperInvariant(), out var of)) foreach (var c in of) all.Add(c);
            return all;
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
