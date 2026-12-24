// Made from the .NET 10 reference: the numbers are the point.
namespace System.Net.Quic
{
    [System.Flags]
    public enum QuicAbortDirection { Read = 1, Write = 2, Both = 3 }
    public enum QuicError { Success = 0, InternalError = 1, ConnectionAborted = 2, StreamAborted = 3, ConnectionTimeout = 6, ConnectionRefused = 8, VersionNegotiationError = 9, ConnectionIdle = 10, OperationAborted = 12, AlpnInUse = 13, TransportError = 14, CallbackError = 15 }
    public enum QuicStreamType { Unidirectional = 0, Bidirectional = 1 }
}

namespace System.Security.Cryptography
{
    [System.Flags]
    public enum CngExportPolicies { None = 0, AllowExport = 1, AllowPlaintextExport = 2, AllowArchiving = 4, AllowPlaintextArchiving = 8 }
    [System.Flags]
    public enum CngKeyCreationOptions { None = 0, MachineKey = 32, OverwriteExistingKey = 128, PreferVbs = 65536, RequireVbs = 131072, UsePerBootKey = 262144 }
    [System.Flags]
    public enum CngKeyHandleOpenOptions { None = 0, EphemeralKey = 1 }
    [System.Flags]
    public enum CngKeyOpenOptions { None = 0, UserKey = 0, MachineKey = 32, Silent = 64 }
    [System.Flags]
    public enum CngKeyUsages { None = 0, Decryption = 1, Signing = 2, KeyAgreement = 4, AllUsages = 16777215 }
    [System.Flags]
    public enum CngPropertyOptions { None = 0, CustomProperty = 1073741824, Persist = -2147483648 }
    [System.Flags]
    public enum CngUIProtectionLevels { None = 0, ProtectKey = 1, ForceHighProtection = 2 }
    [System.Flags]
    public enum CspProviderFlags { NoFlags = 0, UseMachineKeyStore = 1, UseDefaultKeyContainer = 2, UseNonExportableKey = 4, UseExistingKey = 8, UseArchivableKey = 16, UseUserProtectedKey = 32, NoPrompt = 64, CreateEphemeralKey = 128 }
    public enum ECDiffieHellmanKeyDerivationFunction { Hash = 0, Hmac = 1, Tls = 2 }
    public enum ECKeyXmlFormat { Rfc4050 = 0 }
    public enum FromBase64TransformMode { IgnoreWhiteSpaces = 0, DoNotIgnoreWhiteSpaces = 1 }
    public enum KeyNumber { Exchange = 1, Signature = 2 }
    public enum OidGroup { All = 0, HashAlgorithm = 1, EncryptionAlgorithm = 2, PublicKeyAlgorithm = 3, SignatureAlgorithm = 4, Attribute = 5, ExtensionOrAttribute = 6, EnhancedKeyUsage = 7, Policy = 8, Template = 9, KeyDerivationFunction = 10 }
    public enum PbeEncryptionAlgorithm { Unknown = 0, Aes128Cbc = 1, Aes192Cbc = 2, Aes256Cbc = 3, TripleDes3KeyPkcs12 = 4 }
    public enum RSAEncryptionPaddingMode { Pkcs1 = 0, Oaep = 1 }
    public enum RSASignaturePaddingMode { Pkcs1 = 0, Pss = 1 }
}

namespace System.Security.Cryptography.X509Certificates
{
    [System.Flags]
    public enum CertificateRequestLoadOptions { Default = 0, SkipSignatureValidation = 1, UnsafeLoadCertificateExtensions = 2 }
    [System.Flags]
    public enum OpenFlags { ReadOnly = 0, ReadWrite = 1, MaxAllowed = 2, OpenExistingOnly = 4, IncludeArchived = 8 }
    public enum Pkcs12ExportPbeParameters { Default = 0, Pkcs12TripleDesSha1 = 1, Pbes2Aes256Sha256 = 2 }
    public enum StoreLocation { CurrentUser = 1, LocalMachine = 2 }
    public enum StoreName { AddressBook = 1, AuthRoot = 2, CertificateAuthority = 3, Disallowed = 4, My = 5, Root = 6, TrustedPeople = 7, TrustedPublisher = 8 }
    [System.Flags]
    public enum X500DistinguishedNameFlags { None = 0, Reversed = 1, UseSemicolons = 16, DoNotUsePlusSign = 32, DoNotUseQuotes = 64, UseCommas = 128, UseNewLines = 256, UseUTF8Encoding = 4096, UseT61Encoding = 8192, ForceUTF8Encoding = 16384 }
    [System.Flags]
    public enum X509ChainStatusFlags { NoError = 0, NotTimeValid = 1, NotTimeNested = 2, Revoked = 4, NotSignatureValid = 8, NotValidForUsage = 16, UntrustedRoot = 32, RevocationStatusUnknown = 64, Cyclic = 128, InvalidExtension = 256, InvalidPolicyConstraints = 512, InvalidBasicConstraints = 1024, InvalidNameConstraints = 2048, HasNotSupportedNameConstraint = 4096, HasNotDefinedNameConstraint = 8192, HasNotPermittedNameConstraint = 16384, HasExcludedNameConstraint = 32768, PartialChain = 65536, CtlNotTimeValid = 131072, CtlNotSignatureValid = 262144, CtlNotValidForUsage = 524288, OfflineRevocation = 16777216, NoIssuanceChainPolicy = 33554432, ExplicitDistrust = 67108864, HasNotSupportedCriticalExtension = 134217728, HasWeakSignature = 1048576 }
    public enum X509ChainTrustMode { System = 0, CustomRootTrust = 1 }
    public enum X509ContentType { Unknown = 0, Cert = 1, SerializedCert = 2, Pfx = 3, Pkcs12 = 3, SerializedStore = 4, Pkcs7 = 5, Authenticode = 6 }
    public enum X509FindType { FindByThumbprint = 0, FindBySubjectName = 1, FindBySubjectDistinguishedName = 2, FindByIssuerName = 3, FindByIssuerDistinguishedName = 4, FindBySerialNumber = 5, FindByTimeValid = 6, FindByTimeNotYetValid = 7, FindByTimeExpired = 8, FindByTemplateName = 9, FindByApplicationPolicy = 10, FindByCertificatePolicy = 11, FindByExtension = 12, FindByKeyUsage = 13, FindBySubjectKeyIdentifier = 14 }
    public enum X509IncludeOption { None = 0, ExcludeRoot = 1, EndCertOnly = 2, WholeChain = 3 }
    [System.Flags]
    public enum X509KeyStorageFlags { DefaultKeySet = 0, UserKeySet = 1, MachineKeySet = 2, Exportable = 4, UserProtected = 8, PersistKeySet = 16, EphemeralKeySet = 32 }
    [System.Flags]
    public enum X509KeyUsageFlags { None = 0, EncipherOnly = 1, CrlSign = 2, KeyCertSign = 4, KeyAgreement = 8, DataEncipherment = 16, KeyEncipherment = 32, NonRepudiation = 64, DigitalSignature = 128, DecipherOnly = 32768 }
    public enum X509NameType { SimpleName = 0, EmailName = 1, UpnName = 2, DnsName = 3, DnsFromAlternativeName = 4, UrlName = 5 }
    public enum X509RevocationFlag { EndCertificateOnly = 0, EntireChain = 1, ExcludeRoot = 2 }
    public enum X509RevocationMode { NoCheck = 0, Online = 1, Offline = 2 }
    public enum X509RevocationReason { Unspecified = 0, KeyCompromise = 1, CACompromise = 2, AffiliationChanged = 3, Superseded = 4, CessationOfOperation = 5, CertificateHold = 6, RemoveFromCrl = 8, PrivilegeWithdrawn = 9, AACompromise = 10, WeakAlgorithmOrKey = 11 }
    public enum X509SubjectKeyIdentifierHashAlgorithm { Sha1 = 0, ShortSha1 = 1, CapiSha1 = 2, Sha256 = 3, Sha384 = 4, Sha512 = 5, ShortSha256 = 6, ShortSha384 = 7, ShortSha512 = 8 }
    [System.Flags]
    public enum X509VerificationFlags { NoFlag = 0, IgnoreNotTimeValid = 1, IgnoreCtlNotTimeValid = 2, IgnoreNotTimeNested = 4, IgnoreInvalidBasicConstraints = 8, AllowUnknownCertificateAuthority = 16, IgnoreWrongUsage = 32, IgnoreInvalidName = 64, IgnoreInvalidPolicy = 128, IgnoreEndRevocationUnknown = 256, IgnoreCtlSignerRevocationUnknown = 512, IgnoreCertificateAuthorityRevocationUnknown = 1024, IgnoreRootRevocationUnknown = 2048, AllFlags = 4095 }
}
