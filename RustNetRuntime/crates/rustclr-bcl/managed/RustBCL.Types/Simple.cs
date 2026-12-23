// Written by tools/simple-types from what .NET 10 says of itself. Do not edit.

namespace System
{
    public class AccessViolationException : global::System.SystemException
    {
        public AccessViolationException() : base("Attempted to read or write protected memory. This is often an indication that other memory is corrupt.") { HResult = unchecked((int)0x80004003); }
        public AccessViolationException(string message) : base(message) { HResult = unchecked((int)0x80004003); }
        public AccessViolationException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80004003); }
    }
    public class AppDomainUnloadedException : global::System.SystemException
    {
        public AppDomainUnloadedException() : base("Attempted to access an unloaded AppDomain.") { HResult = unchecked((int)0x80131014); }
        public AppDomainUnloadedException(string message) : base(message) { HResult = unchecked((int)0x80131014); }
        public AppDomainUnloadedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131014); }
    }
    public delegate void AssemblyLoadEventHandler(global::System.Object sender, global::System.AssemblyLoadEventArgs args);
    [Flags]
    public enum Base64FormattingOptions { None = 0, InsertLineBreaks = 1 }
    public class CannotUnloadAppDomainException : global::System.SystemException
    {
        public CannotUnloadAppDomainException() : base("Attempt to unload the AppDomain failed.") { HResult = unchecked((int)0x80131015); }
        public CannotUnloadAppDomainException(string message) : base(message) { HResult = unchecked((int)0x80131015); }
        public CannotUnloadAppDomainException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131015); }
    }
    public delegate void ConsoleCancelEventHandler(global::System.Object sender, global::System.ConsoleCancelEventArgs e);
    public enum ConsoleKey { None = 0, Backspace = 8, Tab = 9, Clear = 12, Enter = 13, Pause = 19, Escape = 27, Spacebar = 32, PageUp = 33, PageDown = 34, End = 35, Home = 36, LeftArrow = 37, UpArrow = 38, RightArrow = 39, DownArrow = 40, Select = 41, Print = 42, Execute = 43, PrintScreen = 44, Insert = 45, Delete = 46, Help = 47, D0 = 48, D1 = 49, D2 = 50, D3 = 51, D4 = 52, D5 = 53, D6 = 54, D7 = 55, D8 = 56, D9 = 57, A = 65, B = 66, C = 67, D = 68, E = 69, F = 70, G = 71, H = 72, I = 73, J = 74, K = 75, L = 76, M = 77, N = 78, O = 79, P = 80, Q = 81, R = 82, S = 83, T = 84, U = 85, V = 86, W = 87, X = 88, Y = 89, Z = 90, LeftWindows = 91, RightWindows = 92, Applications = 93, Sleep = 95, NumPad0 = 96, NumPad1 = 97, NumPad2 = 98, NumPad3 = 99, NumPad4 = 100, NumPad5 = 101, NumPad6 = 102, NumPad7 = 103, NumPad8 = 104, NumPad9 = 105, Multiply = 106, Add = 107, Separator = 108, Subtract = 109, Decimal = 110, Divide = 111, F1 = 112, F2 = 113, F3 = 114, F4 = 115, F5 = 116, F6 = 117, F7 = 118, F8 = 119, F9 = 120, F10 = 121, F11 = 122, F12 = 123, F13 = 124, F14 = 125, F15 = 126, F16 = 127, F17 = 128, F18 = 129, F19 = 130, F20 = 131, F21 = 132, F22 = 133, F23 = 134, F24 = 135, BrowserBack = 166, BrowserForward = 167, BrowserRefresh = 168, BrowserStop = 169, BrowserSearch = 170, BrowserFavorites = 171, BrowserHome = 172, VolumeMute = 173, VolumeDown = 174, VolumeUp = 175, MediaNext = 176, MediaPrevious = 177, MediaStop = 178, MediaPlay = 179, LaunchMail = 180, LaunchMediaSelect = 181, LaunchApp1 = 182, LaunchApp2 = 183, Oem1 = 186, OemPlus = 187, OemComma = 188, OemMinus = 189, OemPeriod = 190, Oem2 = 191, Oem3 = 192, Oem4 = 219, Oem5 = 220, Oem6 = 221, Oem7 = 222, Oem8 = 223, Oem102 = 226, Process = 229, Packet = 231, Attention = 246, CrSel = 247, ExSel = 248, EraseEndOfFile = 249, Play = 250, Zoom = 251, NoName = 252, Pa1 = 253, OemClear = 254 }
    [Flags]
    public enum ConsoleModifiers { None = 0, Alt = 1, Shift = 2, Control = 4 }
    public enum ConsoleSpecialKey { ControlC = 0, ControlBreak = 1 }
    public class ContextMarshalException : global::System.SystemException
    {
        public ContextMarshalException() : base("Attempted to marshal an object across a context boundary.") { HResult = unchecked((int)0x80131504); }
        public ContextMarshalException(string message) : base(message) { HResult = unchecked((int)0x80131504); }
        public ContextMarshalException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131504); }
    }
    public sealed class DataMisalignedException : global::System.SystemException
    {
        public DataMisalignedException() : base("A datatype misalignment was detected in a load or store instruction.") { HResult = unchecked((int)0x80131541); }
        public DataMisalignedException(string message) : base(message) { HResult = unchecked((int)0x80131541); }
        public DataMisalignedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131541); }
    }
    public enum EnvironmentVariableTarget { Process = 0, User = 1, Machine = 2 }
    public delegate void EventHandler<in TSender, in TEventArgs>(TSender sender, TEventArgs e);
    public sealed class ExecutionEngineException : global::System.SystemException
    {
        public ExecutionEngineException() : base("Internal error in the runtime.") { HResult = unchecked((int)0x80131506); }
        public ExecutionEngineException(string message) : base(message) { HResult = unchecked((int)0x80131506); }
        public ExecutionEngineException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131506); }
    }
    public class FieldAccessException : global::System.MemberAccessException
    {
        public FieldAccessException() : base("Attempted to access a field that is not accessible by the caller.") { HResult = unchecked((int)0x80131507); }
        public FieldAccessException(string message) : base(message) { HResult = unchecked((int)0x80131507); }
        public FieldAccessException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131507); }
    }
    public enum GCCollectionMode { Default = 0, Forced = 1, Optimized = 2, Aggressive = 3 }
    public enum GCKind { Any = 0, Ephemeral = 1, FullBlocking = 2, Background = 3 }
    public enum GCNotificationStatus { Succeeded = 0, Failed = 1, Canceled = 2, Timeout = 3, NotApplicable = 4 }
    public sealed class InsufficientMemoryException : global::System.OutOfMemoryException
    {
        public InsufficientMemoryException() : base("Insufficient memory to continue the execution of the program.") { HResult = unchecked((int)0x8013153D); }
        public InsufficientMemoryException(string message) : base(message) { HResult = unchecked((int)0x8013153D); }
        public InsufficientMemoryException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x8013153D); }
    }
    public enum LoaderOptimization { DisallowBindings = 4, DomainMask = 3, MultiDomain = 2, MultiDomainHost = 3, NotSpecified = 0, SingleDomain = 1 }
    public class MethodAccessException : global::System.MemberAccessException
    {
        public MethodAccessException() : base("Attempt to access the method failed.") { HResult = unchecked((int)0x80131510); }
        public MethodAccessException(string message) : base(message) { HResult = unchecked((int)0x80131510); }
        public MethodAccessException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131510); }
    }
    public sealed class MulticastNotSupportedException : global::System.SystemException
    {
        public MulticastNotSupportedException() : base("Attempted to add multiple callbacks to a delegate that does not support multicast.") { HResult = unchecked((int)0x80131514); }
        public MulticastNotSupportedException(string message) : base(message) { HResult = unchecked((int)0x80131514); }
        public MulticastNotSupportedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131514); }
    }
    public enum PlatformID { Win32S = 0, Win32Windows = 1, Win32NT = 2, WinCE = 3, Unix = 4, Xbox = 5, MacOSX = 6, Other = 7 }
    public delegate global::System.Reflection.Assembly ResolveEventHandler(global::System.Object sender, global::System.ResolveEventArgs args);
    public class TypeAccessException : global::System.TypeLoadException
    {
        public TypeAccessException() : base("Attempt to access the type failed.") { HResult = unchecked((int)0x80131543); }
        public TypeAccessException(string message) : base(message) { HResult = unchecked((int)0x80131543); }
        public TypeAccessException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131543); }
    }
    public class TypeUnloadedException : global::System.SystemException
    {
        public TypeUnloadedException() : base("Type had been unloaded.") { HResult = unchecked((int)0x80131013); }
        public TypeUnloadedException(string message) : base(message) { HResult = unchecked((int)0x80131013); }
        public TypeUnloadedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131013); }
    }
    [Flags]
    public enum UriComponents { Scheme = 1, UserInfo = 2, Host = 4, Port = 8, Path = 16, Query = 32, Fragment = 64, StrongPort = 128, NormalizedHost = 256, KeepDelimiter = 1073741824, SerializationInfoString = -2147483648, AbsoluteUri = 127, HostAndPort = 132, StrongAuthority = 134, SchemeAndServer = 13, HttpRequestUrl = 61, PathAndQuery = 48 }
    public enum UriFormat { UriEscaped = 1, Unescaped = 2, SafeUnescaped = 3 }
    public enum UriHostNameType { Unknown = 0, Basic = 1, Dns = 2, IPv4 = 3, IPv6 = 4 }
    public enum UriPartial { Scheme = 0, Authority = 1, Path = 2, Query = 3 }
}

namespace System.ComponentModel
{
    public enum EditorBrowsableState { Always = 0, Never = 1, Advanced = 2 }
}

namespace System.ComponentModel.DataAnnotations.Schema
{
    public enum DatabaseGeneratedOption { None = 0, Identity = 1, Computed = 2 }
}

namespace System.Diagnostics
{
    public enum ActivityIdFormat { Unknown = 0, Hierarchical = 1, W3C = 2 }
    public enum ActivitySamplingResult { None = 0, PropagationData = 1, AllData = 2, AllDataAndRecorded = 3 }
    public enum ActivityStatusCode { Unset = 0, Ok = 1, Error = 2 }
    [Flags]
    public enum ActivityTraceFlags { None = 0, Recorded = 1 }
    public delegate void DataReceivedEventHandler(global::System.Object sender, global::System.Diagnostics.DataReceivedEventArgs e);
    public enum DebuggerBrowsableState { Never = 0, Collapsed = 2, RootHidden = 3 }
    public delegate void ExceptionRecorder(global::System.Diagnostics.Activity activity, global::System.Exception exception, ref global::System.Diagnostics.TagList tags);
    public enum ProcessPriorityClass { Normal = 32, Idle = 64, High = 128, RealTime = 256, BelowNormal = 16384, AboveNormal = 32768 }
    public enum ProcessWindowStyle { Normal = 0, Hidden = 1, Minimized = 2, Maximized = 3 }
    public delegate global::System.Diagnostics.ActivitySamplingResult SampleActivity<T>(ref global::System.Diagnostics.ActivityCreationOptions<T> options);
    public enum ThreadPriorityLevel { Idle = -15, Lowest = -2, BelowNormal = -1, Normal = 0, AboveNormal = 1, Highest = 2, TimeCritical = 15 }
    public enum ThreadState { Initialized = 0, Ready = 1, Running = 2, Standby = 3, Terminated = 4, Wait = 5, Transition = 6, Unknown = 7 }
    public enum ThreadWaitReason { Executive = 0, FreePage = 1, PageIn = 2, SystemAllocation = 3, ExecutionDelay = 4, Suspended = 5, UserRequest = 6, EventPairHigh = 7, EventPairLow = 8, LpcReceive = 9, LpcReply = 10, VirtualMemory = 11, PageOut = 12, Unknown = 13 }
    public sealed class UnreachableException : global::System.Exception
    {
        public UnreachableException() : base("The program executed an instruction that was thought to be unreachable.") { HResult = unchecked((int)0x80131500); }
        public UnreachableException(string message) : base(message) { HResult = unchecked((int)0x80131500); }
        public UnreachableException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131500); }
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    [Flags]
    public enum DynamicallyAccessedMemberTypes { None = 0, PublicParameterlessConstructor = 1, PublicConstructors = 3, NonPublicConstructors = 4, PublicMethods = 8, NonPublicMethods = 16, PublicFields = 32, NonPublicFields = 64, PublicNestedTypes = 128, NonPublicNestedTypes = 256, PublicProperties = 512, NonPublicProperties = 1024, PublicEvents = 2048, NonPublicEvents = 4096, Interfaces = 8192, NonPublicConstructorsWithInherited = 16388, NonPublicMethodsWithInherited = 32784, NonPublicFieldsWithInherited = 65600, NonPublicNestedTypesWithInherited = 131328, NonPublicPropertiesWithInherited = 263168, NonPublicEventsWithInherited = 528384, PublicConstructorsWithInherited = 1048579, PublicNestedTypesWithInherited = 2097280, AllConstructors = 1064967, AllMethods = 32792, AllFields = 65632, AllNestedTypes = 2228608, AllProperties = 263680, AllEvents = 530432, All = -1 }
}

namespace System.Diagnostics.Contracts
{
    public enum ContractFailureKind { Precondition = 0, Postcondition = 1, PostconditionOnException = 2, Invariant = 3, Assert = 4, Assume = 5 }
}

namespace System.Diagnostics.Metrics
{
    public delegate void MeasurementCallback<T>(global::System.Diagnostics.Metrics.Instrument instrument, T measurement, global::System.ReadOnlySpan<global::System.Collections.Generic.KeyValuePair<global::System.String, global::System.Object>> tags, global::System.Object state);
}

namespace System.Globalization
{
    public enum CalendarAlgorithmType { Unknown = 0, SolarCalendar = 1, LunarCalendar = 2, LunisolarCalendar = 3 }
    public enum CalendarWeekRule { FirstDay = 0, FirstFullWeek = 1, FirstFourDayWeek = 2 }
    [Flags]
    public enum CultureTypes { NeutralCultures = 1, SpecificCultures = 2, InstalledWin32Cultures = 4, AllCultures = 7, UserCustomCulture = 8, ReplacementCultures = 16, WindowsOnlyCultures = 32, FrameworkCultures = 64 }
    public enum DigitShapes { Context = 0, None = 1, NativeNational = 2 }
    public enum GregorianCalendarTypes { Localized = 1, USEnglish = 2, MiddleEastFrench = 9, Arabic = 10, TransliteratedEnglish = 11, TransliteratedFrench = 12 }
    [Flags]
    public enum TimeSpanStyles { None = 0, AssumeNegative = 1 }
}

namespace System.IO
{
    public class DriveNotFoundException : global::System.IO.IOException
    {
        public DriveNotFoundException() : base("Could not find the drive. The drive might not be ready or might not be mapped.") { HResult = unchecked((int)0x80070003); }
        public DriveNotFoundException(string message) : base(message) { HResult = unchecked((int)0x80070003); }
        public DriveNotFoundException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80070003); }
    }
    public enum DriveType { Unknown = 0, NoRootDirectory = 1, Removable = 2, Fixed = 3, Network = 4, CDRom = 5, Ram = 6 }
    public delegate void ErrorEventHandler(global::System.Object sender, global::System.IO.ErrorEventArgs e);
    public delegate void FileSystemEventHandler(global::System.Object sender, global::System.IO.FileSystemEventArgs e);
    public enum HandleInheritability { None = 0, Inheritable = 1 }
    public class InternalBufferOverflowException : global::System.SystemException
    {
        public InternalBufferOverflowException() : base("System error.") { HResult = unchecked((int)0x80131905); }
        public InternalBufferOverflowException(string message) : base(message) { HResult = unchecked((int)0x80131905); }
        public InternalBufferOverflowException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131905); }
    }
    public enum MatchCasing { PlatformDefault = 0, CaseSensitive = 1, CaseInsensitive = 2 }
    public enum MatchType { Simple = 0, Win32 = 1 }
    [Flags]
    public enum NotifyFilters { FileName = 1, DirectoryName = 2, Attributes = 4, Size = 8, LastWrite = 16, LastAccess = 32, CreationTime = 64, Security = 256 }
    public class PathTooLongException : global::System.IO.IOException
    {
        public PathTooLongException() : base("The specified file name or path is too long, or a component of the specified path is too long.") { HResult = unchecked((int)0x800700CE); }
        public PathTooLongException(string message) : base(message) { HResult = unchecked((int)0x800700CE); }
        public PathTooLongException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x800700CE); }
    }
    public delegate void RenamedEventHandler(global::System.Object sender, global::System.IO.RenamedEventArgs e);
    [Flags]
    public enum WatcherChangeTypes { Created = 1, Deleted = 2, Changed = 4, Renamed = 8, All = 15 }
}

namespace System.IO.Compression
{
    public enum ZLibCompressionStrategy { Default = 0, Filtered = 1, HuffmanOnly = 2, RunLengthEncoding = 3, Fixed = 4 }
}

namespace System.IO.IsolatedStorage
{
    public class IsolatedStorageException : global::System.Exception
    {
        public IsolatedStorageException() : base("An error occurred while accessing IsolatedStorage.") { HResult = unchecked((int)0x80131450); }
        public IsolatedStorageException(string message) : base(message) { HResult = unchecked((int)0x80131450); }
        public IsolatedStorageException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131450); }
    }
    [Flags]
    public enum IsolatedStorageScope { None = 0, User = 1, Domain = 2, Assembly = 4, Roaming = 8, Machine = 16, Application = 32 }
}

namespace System.IO.MemoryMappedFiles
{
    public enum MemoryMappedFileAccess { ReadWrite = 0, Read = 1, Write = 2, CopyOnWrite = 3, ReadExecute = 4, ReadWriteExecute = 5 }
    [Flags]
    public enum MemoryMappedFileOptions { None = 0, DelayAllocatePages = 67108864 }
    [Flags]
    public enum MemoryMappedFileRights { CopyOnWrite = 1, Write = 2, Read = 4, Execute = 8, Delete = 65536, ReadPermissions = 131072, ChangePermissions = 262144, TakeOwnership = 524288, ReadWrite = 6, ReadExecute = 12, ReadWriteExecute = 14, FullControl = 983055, AccessSystemSecurity = 16777216 }
}

namespace System.IO.Pipes
{
    [Flags]
    public enum PipeAccessRights { ReadData = 1, WriteData = 2, ReadAttributes = 128, WriteAttributes = 256, ReadExtendedAttributes = 8, WriteExtendedAttributes = 16, CreateNewInstance = 4, Delete = 65536, ReadPermissions = 131072, ChangePermissions = 262144, TakeOwnership = 524288, Synchronize = 1048576, FullControl = 2032031, Read = 131209, Write = 274, ReadWrite = 131483, AccessSystemSecurity = 16777216 }
    public enum PipeDirection { In = 1, Out = 2, InOut = 3 }
    [Flags]
    public enum PipeOptions { None = 0, WriteThrough = -2147483648, Asynchronous = 1073741824, CurrentUserOnly = 536870912, FirstPipeInstance = 524288 }
    public delegate void PipeStreamImpersonationWorker();
    public enum PipeTransmissionMode { Byte = 0, Message = 1 }
}

namespace System.Net
{
    public delegate global::System.Net.AuthenticationSchemes AuthenticationSchemeSelector(global::System.Net.HttpListenerRequest httpRequest);
    [Flags]
    public enum AuthenticationSchemes { None = 0, Digest = 1, Negotiate = 2, Ntlm = 4, Basic = 8, Anonymous = 32768, IntegratedWindowsAuthentication = 6 }
    public delegate global::System.Net.IPEndPoint BindIPEndPoint(global::System.Net.ServicePoint servicePoint, global::System.Net.IPEndPoint remoteEndPoint, global::System.Int32 retryCount);
    public class CookieException : global::System.FormatException
    {
        public CookieException() : base("One of the identified items was in an invalid format.") { HResult = unchecked((int)0x80131537); }
        public CookieException(string message) : base(message) { HResult = unchecked((int)0x80131537); }
        public CookieException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131537); }
    }
    public enum CookieVariant { Unknown = 0, Plain = 1, Rfc2109 = 2, Rfc2965 = 3, Default = 2 }
    [Flags]
    public enum DecompressionMethods { None = 0, GZip = 1, Deflate = 2, Brotli = 4, All = -1 }
    public delegate void DownloadDataCompletedEventHandler(global::System.Object sender, global::System.Net.DownloadDataCompletedEventArgs e);
    public delegate void DownloadProgressChangedEventHandler(global::System.Object sender, global::System.Net.DownloadProgressChangedEventArgs e);
    public delegate void DownloadStringCompletedEventHandler(global::System.Object sender, global::System.Net.DownloadStringCompletedEventArgs e);
    public enum FtpStatusCode { Undefined = 0, RestartMarker = 110, ServiceTemporarilyNotAvailable = 120, DataAlreadyOpen = 125, OpeningData = 150, CommandOK = 200, CommandExtraneous = 202, DirectoryStatus = 212, FileStatus = 213, SystemType = 215, SendUserCommand = 220, ClosingControl = 221, ClosingData = 226, EnteringPassive = 227, LoggedInProceed = 230, ServerWantsSecureSession = 234, FileActionOK = 250, PathnameCreated = 257, SendPasswordCommand = 331, NeedLoginAccount = 332, FileCommandPending = 350, ServiceNotAvailable = 421, CantOpenData = 425, ConnectionClosed = 426, ActionNotTakenFileUnavailableOrBusy = 450, ActionAbortedLocalProcessingError = 451, ActionNotTakenInsufficientSpace = 452, CommandSyntaxError = 500, ArgumentSyntaxError = 501, CommandNotImplemented = 502, BadCommandSequence = 503, NotLoggedIn = 530, AccountNeeded = 532, ActionNotTakenFileUnavailable = 550, ActionAbortedUnknownPageType = 551, FileActionAborted = 552, ActionNotTakenFilenameNotAllowed = 553 }
    public delegate void HttpContinueDelegate(global::System.Int32 StatusCode, global::System.Net.WebHeaderCollection httpHeaders);
    public enum HttpRequestHeader { CacheControl = 0, Connection = 1, Date = 2, KeepAlive = 3, Pragma = 4, Trailer = 5, TransferEncoding = 6, Upgrade = 7, Via = 8, Warning = 9, Allow = 10, ContentLength = 11, ContentType = 12, ContentEncoding = 13, ContentLanguage = 14, ContentLocation = 15, ContentMd5 = 16, ContentRange = 17, Expires = 18, LastModified = 19, Accept = 20, AcceptCharset = 21, AcceptEncoding = 22, AcceptLanguage = 23, Authorization = 24, Cookie = 25, Expect = 26, From = 27, Host = 28, IfMatch = 29, IfModifiedSince = 30, IfNoneMatch = 31, IfRange = 32, IfUnmodifiedSince = 33, MaxForwards = 34, ProxyAuthorization = 35, Referer = 36, Range = 37, Te = 38, Translate = 39, UserAgent = 40 }
    public enum HttpResponseHeader { CacheControl = 0, Connection = 1, Date = 2, KeepAlive = 3, Pragma = 4, Trailer = 5, TransferEncoding = 6, Upgrade = 7, Via = 8, Warning = 9, Allow = 10, ContentLength = 11, ContentType = 12, ContentEncoding = 13, ContentLanguage = 14, ContentLocation = 15, ContentMd5 = 16, ContentRange = 17, Expires = 18, LastModified = 19, AcceptRanges = 20, Age = 21, ETag = 22, Location = 23, ProxyAuthenticate = 24, RetryAfter = 25, Server = 26, SetCookie = 27, Vary = 28, WwwAuthenticate = 29 }
    public enum HttpStatusCode { Continue = 100, SwitchingProtocols = 101, Processing = 102, EarlyHints = 103, OK = 200, Created = 201, Accepted = 202, NonAuthoritativeInformation = 203, NoContent = 204, ResetContent = 205, PartialContent = 206, MultiStatus = 207, AlreadyReported = 208, IMUsed = 226, MultipleChoices = 300, Ambiguous = 300, MovedPermanently = 301, Moved = 301, Found = 302, Redirect = 302, SeeOther = 303, RedirectMethod = 303, NotModified = 304, UseProxy = 305, Unused = 306, TemporaryRedirect = 307, RedirectKeepVerb = 307, PermanentRedirect = 308, BadRequest = 400, Unauthorized = 401, PaymentRequired = 402, Forbidden = 403, NotFound = 404, MethodNotAllowed = 405, NotAcceptable = 406, ProxyAuthenticationRequired = 407, RequestTimeout = 408, Conflict = 409, Gone = 410, LengthRequired = 411, PreconditionFailed = 412, RequestEntityTooLarge = 413, RequestUriTooLong = 414, UnsupportedMediaType = 415, RequestedRangeNotSatisfiable = 416, ExpectationFailed = 417, MisdirectedRequest = 421, UnprocessableEntity = 422, UnprocessableContent = 422, Locked = 423, FailedDependency = 424, UpgradeRequired = 426, PreconditionRequired = 428, TooManyRequests = 429, RequestHeaderFieldsTooLarge = 431, UnavailableForLegalReasons = 451, InternalServerError = 500, NotImplemented = 501, BadGateway = 502, ServiceUnavailable = 503, GatewayTimeout = 504, HttpVersionNotSupported = 505, VariantAlsoNegotiates = 506, InsufficientStorage = 507, LoopDetected = 508, NotExtended = 510, NetworkAuthenticationRequired = 511 }
    public delegate void OpenReadCompletedEventHandler(global::System.Object sender, global::System.Net.OpenReadCompletedEventArgs e);
    public delegate void OpenWriteCompletedEventHandler(global::System.Object sender, global::System.Net.OpenWriteCompletedEventArgs e);
    public class ProtocolViolationException : global::System.InvalidOperationException
    {
        public ProtocolViolationException() : base("Operation is not valid due to the current state of the object.") { HResult = unchecked((int)0x80131509); }
        public ProtocolViolationException(string message) : base(message) { HResult = unchecked((int)0x80131509); }
    }
    [Flags]
    public enum SecurityProtocolType { SystemDefault = 0, Ssl3 = 48, Tls = 192, Tls11 = 768, Tls12 = 3072, Tls13 = 12288 }
    public delegate void UploadDataCompletedEventHandler(global::System.Object sender, global::System.Net.UploadDataCompletedEventArgs e);
    public delegate void UploadFileCompletedEventHandler(global::System.Object sender, global::System.Net.UploadFileCompletedEventArgs e);
    public delegate void UploadProgressChangedEventHandler(global::System.Object sender, global::System.Net.UploadProgressChangedEventArgs e);
    public delegate void UploadStringCompletedEventHandler(global::System.Object sender, global::System.Net.UploadStringCompletedEventArgs e);
    public delegate void UploadValuesCompletedEventHandler(global::System.Object sender, global::System.Net.UploadValuesCompletedEventArgs e);
    public enum WebExceptionStatus { Success = 0, NameResolutionFailure = 1, ConnectFailure = 2, ReceiveFailure = 3, SendFailure = 4, PipelineFailure = 5, RequestCanceled = 6, ProtocolError = 7, ConnectionClosed = 8, TrustFailure = 9, SecureChannelFailure = 10, ServerProtocolViolation = 11, KeepAliveFailure = 12, Pending = 13, Timeout = 14, ProxyNameResolutionFailure = 15, UnknownError = 16, MessageLengthLimitExceeded = 17, CacheEntryNotFound = 18, RequestProhibitedByCachePolicy = 19, RequestProhibitedByProxy = 20 }
    public delegate void WriteStreamClosedEventHandler(global::System.Object sender, global::System.Net.WriteStreamClosedEventArgs e);
}

namespace System.Net.Cache
{
    public enum HttpCacheAgeControl { None = 0, MinFresh = 1, MaxAge = 2, MaxStale = 4, MaxAgeAndMinFresh = 3, MaxAgeAndMaxStale = 6 }
    public enum HttpRequestCacheLevel { Default = 0, BypassCache = 1, CacheOnly = 2, CacheIfAvailable = 3, Revalidate = 4, Reload = 5, NoCacheNoStore = 6, CacheOrNextCacheOnly = 7, Refresh = 8 }
    public enum RequestCacheLevel { Default = 0, BypassCache = 1, CacheOnly = 2, CacheIfAvailable = 3, Revalidate = 4, Reload = 5, NoCacheNoStore = 6 }
}

namespace System.Net.Http
{
    public enum ClientCertificateOption { Manual = 0, Automatic = 1 }
    public delegate global::System.Text.Encoding HeaderEncodingSelector<TContext>(global::System.String headerName, TContext context);
    public enum HttpCompletionOption { ResponseContentRead = 0, ResponseHeadersRead = 1 }
    public enum HttpKeepAlivePingPolicy { WithActiveRequests = 0, Always = 1 }
    public enum HttpRequestError { Unknown = 0, NameResolutionError = 1, ConnectionError = 2, SecureConnectionError = 3, HttpProtocolError = 4, ExtendedConnectNotSupported = 5, VersionNegotiationError = 6, UserAuthenticationError = 7, ProxyTunnelError = 8, InvalidResponse = 9, ResponseEnded = 10, ConfigurationLimitExceeded = 11 }
    public enum HttpVersionPolicy { RequestVersionOrLower = 0, RequestVersionOrHigher = 1, RequestVersionExact = 2 }
}

namespace System.Net.Mail
{
    [Flags]
    public enum DeliveryNotificationOptions { None = 0, OnSuccess = 1, OnFailure = 2, Delay = 4, Never = 134217728 }
    public enum MailPriority { Normal = 0, Low = 1, High = 2 }
    public delegate void SendCompletedEventHandler(global::System.Object sender, global::System.ComponentModel.AsyncCompletedEventArgs e);
    public enum SmtpDeliveryFormat { SevenBit = 0, International = 1 }
    public enum SmtpDeliveryMethod { Network = 0, SpecifiedPickupDirectory = 1, PickupDirectoryFromIis = 2 }
    public enum SmtpStatusCode { SystemStatus = 211, HelpMessage = 214, ServiceReady = 220, ServiceClosingTransmissionChannel = 221, Ok = 250, UserNotLocalWillForward = 251, CannotVerifyUserWillAttemptDelivery = 252, StartMailInput = 354, ServiceNotAvailable = 421, MailboxBusy = 450, LocalErrorInProcessing = 451, InsufficientStorage = 452, ClientNotPermitted = 454, CommandUnrecognized = 500, SyntaxError = 501, CommandNotImplemented = 502, BadCommandSequence = 503, MustIssueStartTlsFirst = 530, CommandParameterNotImplemented = 504, MailboxUnavailable = 550, UserNotLocalTryAlternatePath = 551, ExceededStorageAllocation = 552, MailboxNameNotAllowed = 553, TransactionFailed = 554, GeneralFailure = -1 }
}

namespace System.Net.Mime
{
    public enum TransferEncoding { Unknown = -1, QuotedPrintable = 0, Base64 = 1, SevenBit = 2, EightBit = 3 }
}

namespace System.Net.NetworkInformation
{
    public enum DuplicateAddressDetectionState { Invalid = 0, Tentative = 1, Duplicate = 2, Deprecated = 3, Preferred = 4 }
    public enum IPStatus { Success = 0, DestinationNetworkUnreachable = 11002, DestinationHostUnreachable = 11003, DestinationProtocolUnreachable = 11004, DestinationPortUnreachable = 11005, DestinationProhibited = 11004, NoResources = 11006, BadOption = 11007, HardwareError = 11008, PacketTooBig = 11009, TimedOut = 11010, BadRoute = 11012, TtlExpired = 11013, TtlReassemblyTimeExceeded = 11014, ParameterProblem = 11015, SourceQuench = 11016, BadDestination = 11018, DestinationUnreachable = 11040, TimeExceeded = 11041, BadHeader = 11042, UnrecognizedNextHeader = 11043, IcmpError = 11044, DestinationScopeMismatch = 11045, Unknown = -1 }
    public enum NetBiosNodeType { Unknown = 0, Broadcast = 1, Peer2Peer = 2, Mixed = 4, Hybrid = 8 }
    public delegate void NetworkAddressChangedEventHandler(global::System.Object sender, global::System.EventArgs e);
    public delegate void NetworkAvailabilityChangedEventHandler(global::System.Object sender, global::System.Net.NetworkInformation.NetworkAvailabilityEventArgs e);
    public enum NetworkInterfaceComponent { IPv4 = 0, IPv6 = 1 }
    public enum NetworkInterfaceType { Unknown = 1, Ethernet = 6, TokenRing = 9, Fddi = 15, BasicIsdn = 20, PrimaryIsdn = 21, Ppp = 23, Loopback = 24, Ethernet3Megabit = 26, Slip = 28, Atm = 37, GenericModem = 48, FastEthernetT = 62, Isdn = 63, FastEthernetFx = 69, Wireless80211 = 71, AsymmetricDsl = 94, RateAdaptDsl = 95, SymmetricDsl = 96, VeryHighSpeedDsl = 97, IPOverAtm = 114, GigabitEthernet = 117, Tunnel = 131, MultiRateSymmetricDsl = 143, HighPerformanceSerialBus = 144, Wman = 237, Wwanpp = 243, Wwanpp2 = 244 }
    public enum OperationalStatus { Up = 1, Down = 2, Testing = 3, Unknown = 4, Dormant = 5, NotPresent = 6, LowerLayerDown = 7 }
    public delegate void PingCompletedEventHandler(global::System.Object sender, global::System.Net.NetworkInformation.PingCompletedEventArgs e);
    public class PingException : global::System.InvalidOperationException
    {
        public PingException(string message) : base(message) { HResult = unchecked((int)0x00000000); }
        public PingException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x00000000); }
    }
    public enum PrefixOrigin { Other = 0, Manual = 1, WellKnown = 2, Dhcp = 3, RouterAdvertisement = 4 }
    public enum ScopeLevel { None = 0, Interface = 1, Link = 2, Subnet = 3, Admin = 4, Site = 5, Organization = 8, Global = 14 }
    public enum SuffixOrigin { Other = 0, Manual = 1, WellKnown = 2, OriginDhcp = 3, LinkLayerAddress = 4, Random = 5 }
    public enum TcpState { Unknown = 0, Closed = 1, Listen = 2, SynSent = 3, SynReceived = 4, Established = 5, FinWait1 = 6, FinWait2 = 7, CloseWait = 8, Closing = 9, LastAck = 10, TimeWait = 11, DeleteTcb = 12 }
}

namespace System.Net.Security
{
    public enum AuthenticationLevel { None = 0, MutualAuthRequested = 1, MutualAuthRequired = 2 }
    public enum EncryptionPolicy { RequireEncryption = 0, AllowNoEncryption = 1, NoEncryption = 2 }
    public delegate global::System.Security.Cryptography.X509Certificates.X509Certificate LocalCertificateSelectionCallback(global::System.Object sender, global::System.String targetHost, global::System.Security.Cryptography.X509Certificates.X509CertificateCollection localCertificates, global::System.Security.Cryptography.X509Certificates.X509Certificate remoteCertificate, global::System.String[] acceptableIssuers);
    public enum NegotiateAuthenticationStatusCode { Completed = 0, ContinueNeeded = 1, GenericFailure = 2, BadBinding = 3, Unsupported = 4, MessageAltered = 5, ContextExpired = 6, CredentialsExpired = 7, InvalidCredentials = 8, InvalidToken = 9, UnknownCredentials = 10, QopNotSupported = 11, OutOfSequence = 12, SecurityQosFailed = 13, TargetUnknown = 14, ImpersonationValidationFailed = 15 }
    public enum ProtectionLevel { None = 0, Sign = 1, EncryptAndSign = 2 }
    public delegate global::System.Boolean RemoteCertificateValidationCallback(global::System.Object sender, global::System.Security.Cryptography.X509Certificates.X509Certificate certificate, global::System.Security.Cryptography.X509Certificates.X509Chain chain, global::System.Net.Security.SslPolicyErrors sslPolicyErrors);
    public delegate global::System.Security.Cryptography.X509Certificates.X509Certificate ServerCertificateSelectionCallback(global::System.Object sender, global::System.String hostName);
    public delegate global::System.Threading.Tasks.ValueTask<global::System.Net.Security.SslServerAuthenticationOptions> ServerOptionsSelectionCallback(global::System.Net.Security.SslStream stream, global::System.Net.Security.SslClientHelloInfo clientHelloInfo, global::System.Object state, global::System.Threading.CancellationToken cancellationToken);
    [Flags]
    public enum SslPolicyErrors { None = 0, RemoteCertificateNotAvailable = 1, RemoteCertificateNameMismatch = 2, RemoteCertificateChainErrors = 4 }
    public enum TlsCipherSuite : UInt16 { TLS_NULL_WITH_NULL_NULL = 0, TLS_RSA_WITH_NULL_MD5 = 1, TLS_RSA_WITH_NULL_SHA = 2, TLS_RSA_EXPORT_WITH_RC4_40_MD5 = 3, TLS_RSA_WITH_RC4_128_MD5 = 4, TLS_RSA_WITH_RC4_128_SHA = 5, TLS_RSA_EXPORT_WITH_RC2_CBC_40_MD5 = 6, TLS_RSA_WITH_IDEA_CBC_SHA = 7, TLS_RSA_EXPORT_WITH_DES40_CBC_SHA = 8, TLS_RSA_WITH_DES_CBC_SHA = 9, TLS_RSA_WITH_3DES_EDE_CBC_SHA = 10, TLS_DH_DSS_EXPORT_WITH_DES40_CBC_SHA = 11, TLS_DH_DSS_WITH_DES_CBC_SHA = 12, TLS_DH_DSS_WITH_3DES_EDE_CBC_SHA = 13, TLS_DH_RSA_EXPORT_WITH_DES40_CBC_SHA = 14, TLS_DH_RSA_WITH_DES_CBC_SHA = 15, TLS_DH_RSA_WITH_3DES_EDE_CBC_SHA = 16, TLS_DHE_DSS_EXPORT_WITH_DES40_CBC_SHA = 17, TLS_DHE_DSS_WITH_DES_CBC_SHA = 18, TLS_DHE_DSS_WITH_3DES_EDE_CBC_SHA = 19, TLS_DHE_RSA_EXPORT_WITH_DES40_CBC_SHA = 20, TLS_DHE_RSA_WITH_DES_CBC_SHA = 21, TLS_DHE_RSA_WITH_3DES_EDE_CBC_SHA = 22, TLS_DH_anon_EXPORT_WITH_RC4_40_MD5 = 23, TLS_DH_anon_WITH_RC4_128_MD5 = 24, TLS_DH_anon_EXPORT_WITH_DES40_CBC_SHA = 25, TLS_DH_anon_WITH_DES_CBC_SHA = 26, TLS_DH_anon_WITH_3DES_EDE_CBC_SHA = 27, TLS_KRB5_WITH_DES_CBC_SHA = 30, TLS_KRB5_WITH_3DES_EDE_CBC_SHA = 31, TLS_KRB5_WITH_RC4_128_SHA = 32, TLS_KRB5_WITH_IDEA_CBC_SHA = 33, TLS_KRB5_WITH_DES_CBC_MD5 = 34, TLS_KRB5_WITH_3DES_EDE_CBC_MD5 = 35, TLS_KRB5_WITH_RC4_128_MD5 = 36, TLS_KRB5_WITH_IDEA_CBC_MD5 = 37, TLS_KRB5_EXPORT_WITH_DES_CBC_40_SHA = 38, TLS_KRB5_EXPORT_WITH_RC2_CBC_40_SHA = 39, TLS_KRB5_EXPORT_WITH_RC4_40_SHA = 40, TLS_KRB5_EXPORT_WITH_DES_CBC_40_MD5 = 41, TLS_KRB5_EXPORT_WITH_RC2_CBC_40_MD5 = 42, TLS_KRB5_EXPORT_WITH_RC4_40_MD5 = 43, TLS_PSK_WITH_NULL_SHA = 44, TLS_DHE_PSK_WITH_NULL_SHA = 45, TLS_RSA_PSK_WITH_NULL_SHA = 46, TLS_RSA_WITH_AES_128_CBC_SHA = 47, TLS_DH_DSS_WITH_AES_128_CBC_SHA = 48, TLS_DH_RSA_WITH_AES_128_CBC_SHA = 49, TLS_DHE_DSS_WITH_AES_128_CBC_SHA = 50, TLS_DHE_RSA_WITH_AES_128_CBC_SHA = 51, TLS_DH_anon_WITH_AES_128_CBC_SHA = 52, TLS_RSA_WITH_AES_256_CBC_SHA = 53, TLS_DH_DSS_WITH_AES_256_CBC_SHA = 54, TLS_DH_RSA_WITH_AES_256_CBC_SHA = 55, TLS_DHE_DSS_WITH_AES_256_CBC_SHA = 56, TLS_DHE_RSA_WITH_AES_256_CBC_SHA = 57, TLS_DH_anon_WITH_AES_256_CBC_SHA = 58, TLS_RSA_WITH_NULL_SHA256 = 59, TLS_RSA_WITH_AES_128_CBC_SHA256 = 60, TLS_RSA_WITH_AES_256_CBC_SHA256 = 61, TLS_DH_DSS_WITH_AES_128_CBC_SHA256 = 62, TLS_DH_RSA_WITH_AES_128_CBC_SHA256 = 63, TLS_DHE_DSS_WITH_AES_128_CBC_SHA256 = 64, TLS_RSA_WITH_CAMELLIA_128_CBC_SHA = 65, TLS_DH_DSS_WITH_CAMELLIA_128_CBC_SHA = 66, TLS_DH_RSA_WITH_CAMELLIA_128_CBC_SHA = 67, TLS_DHE_DSS_WITH_CAMELLIA_128_CBC_SHA = 68, TLS_DHE_RSA_WITH_CAMELLIA_128_CBC_SHA = 69, TLS_DH_anon_WITH_CAMELLIA_128_CBC_SHA = 70, TLS_DHE_RSA_WITH_AES_128_CBC_SHA256 = 103, TLS_DH_DSS_WITH_AES_256_CBC_SHA256 = 104, TLS_DH_RSA_WITH_AES_256_CBC_SHA256 = 105, TLS_DHE_DSS_WITH_AES_256_CBC_SHA256 = 106, TLS_DHE_RSA_WITH_AES_256_CBC_SHA256 = 107, TLS_DH_anon_WITH_AES_128_CBC_SHA256 = 108, TLS_DH_anon_WITH_AES_256_CBC_SHA256 = 109, TLS_RSA_WITH_CAMELLIA_256_CBC_SHA = 132, TLS_DH_DSS_WITH_CAMELLIA_256_CBC_SHA = 133, TLS_DH_RSA_WITH_CAMELLIA_256_CBC_SHA = 134, TLS_DHE_DSS_WITH_CAMELLIA_256_CBC_SHA = 135, TLS_DHE_RSA_WITH_CAMELLIA_256_CBC_SHA = 136, TLS_DH_anon_WITH_CAMELLIA_256_CBC_SHA = 137, TLS_PSK_WITH_RC4_128_SHA = 138, TLS_PSK_WITH_3DES_EDE_CBC_SHA = 139, TLS_PSK_WITH_AES_128_CBC_SHA = 140, TLS_PSK_WITH_AES_256_CBC_SHA = 141, TLS_DHE_PSK_WITH_RC4_128_SHA = 142, TLS_DHE_PSK_WITH_3DES_EDE_CBC_SHA = 143, TLS_DHE_PSK_WITH_AES_128_CBC_SHA = 144, TLS_DHE_PSK_WITH_AES_256_CBC_SHA = 145, TLS_RSA_PSK_WITH_RC4_128_SHA = 146, TLS_RSA_PSK_WITH_3DES_EDE_CBC_SHA = 147, TLS_RSA_PSK_WITH_AES_128_CBC_SHA = 148, TLS_RSA_PSK_WITH_AES_256_CBC_SHA = 149, TLS_RSA_WITH_SEED_CBC_SHA = 150, TLS_DH_DSS_WITH_SEED_CBC_SHA = 151, TLS_DH_RSA_WITH_SEED_CBC_SHA = 152, TLS_DHE_DSS_WITH_SEED_CBC_SHA = 153, TLS_DHE_RSA_WITH_SEED_CBC_SHA = 154, TLS_DH_anon_WITH_SEED_CBC_SHA = 155, TLS_RSA_WITH_AES_128_GCM_SHA256 = 156, TLS_RSA_WITH_AES_256_GCM_SHA384 = 157, TLS_DHE_RSA_WITH_AES_128_GCM_SHA256 = 158, TLS_DHE_RSA_WITH_AES_256_GCM_SHA384 = 159, TLS_DH_RSA_WITH_AES_128_GCM_SHA256 = 160, TLS_DH_RSA_WITH_AES_256_GCM_SHA384 = 161, TLS_DHE_DSS_WITH_AES_128_GCM_SHA256 = 162, TLS_DHE_DSS_WITH_AES_256_GCM_SHA384 = 163, TLS_DH_DSS_WITH_AES_128_GCM_SHA256 = 164, TLS_DH_DSS_WITH_AES_256_GCM_SHA384 = 165, TLS_DH_anon_WITH_AES_128_GCM_SHA256 = 166, TLS_DH_anon_WITH_AES_256_GCM_SHA384 = 167, TLS_PSK_WITH_AES_128_GCM_SHA256 = 168, TLS_PSK_WITH_AES_256_GCM_SHA384 = 169, TLS_DHE_PSK_WITH_AES_128_GCM_SHA256 = 170, TLS_DHE_PSK_WITH_AES_256_GCM_SHA384 = 171, TLS_RSA_PSK_WITH_AES_128_GCM_SHA256 = 172, TLS_RSA_PSK_WITH_AES_256_GCM_SHA384 = 173, TLS_PSK_WITH_AES_128_CBC_SHA256 = 174, TLS_PSK_WITH_AES_256_CBC_SHA384 = 175, TLS_PSK_WITH_NULL_SHA256 = 176, TLS_PSK_WITH_NULL_SHA384 = 177, TLS_DHE_PSK_WITH_AES_128_CBC_SHA256 = 178, TLS_DHE_PSK_WITH_AES_256_CBC_SHA384 = 179, TLS_DHE_PSK_WITH_NULL_SHA256 = 180, TLS_DHE_PSK_WITH_NULL_SHA384 = 181, TLS_RSA_PSK_WITH_AES_128_CBC_SHA256 = 182, TLS_RSA_PSK_WITH_AES_256_CBC_SHA384 = 183, TLS_RSA_PSK_WITH_NULL_SHA256 = 184, TLS_RSA_PSK_WITH_NULL_SHA384 = 185, TLS_RSA_WITH_CAMELLIA_128_CBC_SHA256 = 186, TLS_DH_DSS_WITH_CAMELLIA_128_CBC_SHA256 = 187, TLS_DH_RSA_WITH_CAMELLIA_128_CBC_SHA256 = 188, TLS_DHE_DSS_WITH_CAMELLIA_128_CBC_SHA256 = 189, TLS_DHE_RSA_WITH_CAMELLIA_128_CBC_SHA256 = 190, TLS_DH_anon_WITH_CAMELLIA_128_CBC_SHA256 = 191, TLS_RSA_WITH_CAMELLIA_256_CBC_SHA256 = 192, TLS_DH_DSS_WITH_CAMELLIA_256_CBC_SHA256 = 193, TLS_DH_RSA_WITH_CAMELLIA_256_CBC_SHA256 = 194, TLS_DHE_DSS_WITH_CAMELLIA_256_CBC_SHA256 = 195, TLS_DHE_RSA_WITH_CAMELLIA_256_CBC_SHA256 = 196, TLS_DH_anon_WITH_CAMELLIA_256_CBC_SHA256 = 197, TLS_AES_128_GCM_SHA256 = 4865, TLS_AES_256_GCM_SHA384 = 4866, TLS_CHACHA20_POLY1305_SHA256 = 4867, TLS_AES_128_CCM_SHA256 = 4868, TLS_AES_128_CCM_8_SHA256 = 4869, TLS_ECDH_ECDSA_WITH_NULL_SHA = 49153, TLS_ECDH_ECDSA_WITH_RC4_128_SHA = 49154, TLS_ECDH_ECDSA_WITH_3DES_EDE_CBC_SHA = 49155, TLS_ECDH_ECDSA_WITH_AES_128_CBC_SHA = 49156, TLS_ECDH_ECDSA_WITH_AES_256_CBC_SHA = 49157, TLS_ECDHE_ECDSA_WITH_NULL_SHA = 49158, TLS_ECDHE_ECDSA_WITH_RC4_128_SHA = 49159, TLS_ECDHE_ECDSA_WITH_3DES_EDE_CBC_SHA = 49160, TLS_ECDHE_ECDSA_WITH_AES_128_CBC_SHA = 49161, TLS_ECDHE_ECDSA_WITH_AES_256_CBC_SHA = 49162, TLS_ECDH_RSA_WITH_NULL_SHA = 49163, TLS_ECDH_RSA_WITH_RC4_128_SHA = 49164, TLS_ECDH_RSA_WITH_3DES_EDE_CBC_SHA = 49165, TLS_ECDH_RSA_WITH_AES_128_CBC_SHA = 49166, TLS_ECDH_RSA_WITH_AES_256_CBC_SHA = 49167, TLS_ECDHE_RSA_WITH_NULL_SHA = 49168, TLS_ECDHE_RSA_WITH_RC4_128_SHA = 49169, TLS_ECDHE_RSA_WITH_3DES_EDE_CBC_SHA = 49170, TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA = 49171, TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA = 49172, TLS_ECDH_anon_WITH_NULL_SHA = 49173, TLS_ECDH_anon_WITH_RC4_128_SHA = 49174, TLS_ECDH_anon_WITH_3DES_EDE_CBC_SHA = 49175, TLS_ECDH_anon_WITH_AES_128_CBC_SHA = 49176, TLS_ECDH_anon_WITH_AES_256_CBC_SHA = 49177, TLS_SRP_SHA_WITH_3DES_EDE_CBC_SHA = 49178, TLS_SRP_SHA_RSA_WITH_3DES_EDE_CBC_SHA = 49179, TLS_SRP_SHA_DSS_WITH_3DES_EDE_CBC_SHA = 49180, TLS_SRP_SHA_WITH_AES_128_CBC_SHA = 49181, TLS_SRP_SHA_RSA_WITH_AES_128_CBC_SHA = 49182, TLS_SRP_SHA_DSS_WITH_AES_128_CBC_SHA = 49183, TLS_SRP_SHA_WITH_AES_256_CBC_SHA = 49184, TLS_SRP_SHA_RSA_WITH_AES_256_CBC_SHA = 49185, TLS_SRP_SHA_DSS_WITH_AES_256_CBC_SHA = 49186, TLS_ECDHE_ECDSA_WITH_AES_128_CBC_SHA256 = 49187, TLS_ECDHE_ECDSA_WITH_AES_256_CBC_SHA384 = 49188, TLS_ECDH_ECDSA_WITH_AES_128_CBC_SHA256 = 49189, TLS_ECDH_ECDSA_WITH_AES_256_CBC_SHA384 = 49190, TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA256 = 49191, TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA384 = 49192, TLS_ECDH_RSA_WITH_AES_128_CBC_SHA256 = 49193, TLS_ECDH_RSA_WITH_AES_256_CBC_SHA384 = 49194, TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256 = 49195, TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384 = 49196, TLS_ECDH_ECDSA_WITH_AES_128_GCM_SHA256 = 49197, TLS_ECDH_ECDSA_WITH_AES_256_GCM_SHA384 = 49198, TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256 = 49199, TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384 = 49200, TLS_ECDH_RSA_WITH_AES_128_GCM_SHA256 = 49201, TLS_ECDH_RSA_WITH_AES_256_GCM_SHA384 = 49202, TLS_ECDHE_PSK_WITH_RC4_128_SHA = 49203, TLS_ECDHE_PSK_WITH_3DES_EDE_CBC_SHA = 49204, TLS_ECDHE_PSK_WITH_AES_128_CBC_SHA = 49205, TLS_ECDHE_PSK_WITH_AES_256_CBC_SHA = 49206, TLS_ECDHE_PSK_WITH_AES_128_CBC_SHA256 = 49207, TLS_ECDHE_PSK_WITH_AES_256_CBC_SHA384 = 49208, TLS_ECDHE_PSK_WITH_NULL_SHA = 49209, TLS_ECDHE_PSK_WITH_NULL_SHA256 = 49210, TLS_ECDHE_PSK_WITH_NULL_SHA384 = 49211, TLS_RSA_WITH_ARIA_128_CBC_SHA256 = 49212, TLS_RSA_WITH_ARIA_256_CBC_SHA384 = 49213, TLS_DH_DSS_WITH_ARIA_128_CBC_SHA256 = 49214, TLS_DH_DSS_WITH_ARIA_256_CBC_SHA384 = 49215, TLS_DH_RSA_WITH_ARIA_128_CBC_SHA256 = 49216, TLS_DH_RSA_WITH_ARIA_256_CBC_SHA384 = 49217, TLS_DHE_DSS_WITH_ARIA_128_CBC_SHA256 = 49218, TLS_DHE_DSS_WITH_ARIA_256_CBC_SHA384 = 49219, TLS_DHE_RSA_WITH_ARIA_128_CBC_SHA256 = 49220, TLS_DHE_RSA_WITH_ARIA_256_CBC_SHA384 = 49221, TLS_DH_anon_WITH_ARIA_128_CBC_SHA256 = 49222, TLS_DH_anon_WITH_ARIA_256_CBC_SHA384 = 49223, TLS_ECDHE_ECDSA_WITH_ARIA_128_CBC_SHA256 = 49224, TLS_ECDHE_ECDSA_WITH_ARIA_256_CBC_SHA384 = 49225, TLS_ECDH_ECDSA_WITH_ARIA_128_CBC_SHA256 = 49226, TLS_ECDH_ECDSA_WITH_ARIA_256_CBC_SHA384 = 49227, TLS_ECDHE_RSA_WITH_ARIA_128_CBC_SHA256 = 49228, TLS_ECDHE_RSA_WITH_ARIA_256_CBC_SHA384 = 49229, TLS_ECDH_RSA_WITH_ARIA_128_CBC_SHA256 = 49230, TLS_ECDH_RSA_WITH_ARIA_256_CBC_SHA384 = 49231, TLS_RSA_WITH_ARIA_128_GCM_SHA256 = 49232, TLS_RSA_WITH_ARIA_256_GCM_SHA384 = 49233, TLS_DHE_RSA_WITH_ARIA_128_GCM_SHA256 = 49234, TLS_DHE_RSA_WITH_ARIA_256_GCM_SHA384 = 49235, TLS_DH_RSA_WITH_ARIA_128_GCM_SHA256 = 49236, TLS_DH_RSA_WITH_ARIA_256_GCM_SHA384 = 49237, TLS_DHE_DSS_WITH_ARIA_128_GCM_SHA256 = 49238, TLS_DHE_DSS_WITH_ARIA_256_GCM_SHA384 = 49239, TLS_DH_DSS_WITH_ARIA_128_GCM_SHA256 = 49240, TLS_DH_DSS_WITH_ARIA_256_GCM_SHA384 = 49241, TLS_DH_anon_WITH_ARIA_128_GCM_SHA256 = 49242, TLS_DH_anon_WITH_ARIA_256_GCM_SHA384 = 49243, TLS_ECDHE_ECDSA_WITH_ARIA_128_GCM_SHA256 = 49244, TLS_ECDHE_ECDSA_WITH_ARIA_256_GCM_SHA384 = 49245, TLS_ECDH_ECDSA_WITH_ARIA_128_GCM_SHA256 = 49246, TLS_ECDH_ECDSA_WITH_ARIA_256_GCM_SHA384 = 49247, TLS_ECDHE_RSA_WITH_ARIA_128_GCM_SHA256 = 49248, TLS_ECDHE_RSA_WITH_ARIA_256_GCM_SHA384 = 49249, TLS_ECDH_RSA_WITH_ARIA_128_GCM_SHA256 = 49250, TLS_ECDH_RSA_WITH_ARIA_256_GCM_SHA384 = 49251, TLS_PSK_WITH_ARIA_128_CBC_SHA256 = 49252, TLS_PSK_WITH_ARIA_256_CBC_SHA384 = 49253, TLS_DHE_PSK_WITH_ARIA_128_CBC_SHA256 = 49254, TLS_DHE_PSK_WITH_ARIA_256_CBC_SHA384 = 49255, TLS_RSA_PSK_WITH_ARIA_128_CBC_SHA256 = 49256, TLS_RSA_PSK_WITH_ARIA_256_CBC_SHA384 = 49257, TLS_PSK_WITH_ARIA_128_GCM_SHA256 = 49258, TLS_PSK_WITH_ARIA_256_GCM_SHA384 = 49259, TLS_DHE_PSK_WITH_ARIA_128_GCM_SHA256 = 49260, TLS_DHE_PSK_WITH_ARIA_256_GCM_SHA384 = 49261, TLS_RSA_PSK_WITH_ARIA_128_GCM_SHA256 = 49262, TLS_RSA_PSK_WITH_ARIA_256_GCM_SHA384 = 49263, TLS_ECDHE_PSK_WITH_ARIA_128_CBC_SHA256 = 49264, TLS_ECDHE_PSK_WITH_ARIA_256_CBC_SHA384 = 49265, TLS_ECDHE_ECDSA_WITH_CAMELLIA_128_CBC_SHA256 = 49266, TLS_ECDHE_ECDSA_WITH_CAMELLIA_256_CBC_SHA384 = 49267, TLS_ECDH_ECDSA_WITH_CAMELLIA_128_CBC_SHA256 = 49268, TLS_ECDH_ECDSA_WITH_CAMELLIA_256_CBC_SHA384 = 49269, TLS_ECDHE_RSA_WITH_CAMELLIA_128_CBC_SHA256 = 49270, TLS_ECDHE_RSA_WITH_CAMELLIA_256_CBC_SHA384 = 49271, TLS_ECDH_RSA_WITH_CAMELLIA_128_CBC_SHA256 = 49272, TLS_ECDH_RSA_WITH_CAMELLIA_256_CBC_SHA384 = 49273, TLS_RSA_WITH_CAMELLIA_128_GCM_SHA256 = 49274, TLS_RSA_WITH_CAMELLIA_256_GCM_SHA384 = 49275, TLS_DHE_RSA_WITH_CAMELLIA_128_GCM_SHA256 = 49276, TLS_DHE_RSA_WITH_CAMELLIA_256_GCM_SHA384 = 49277, TLS_DH_RSA_WITH_CAMELLIA_128_GCM_SHA256 = 49278, TLS_DH_RSA_WITH_CAMELLIA_256_GCM_SHA384 = 49279, TLS_DHE_DSS_WITH_CAMELLIA_128_GCM_SHA256 = 49280, TLS_DHE_DSS_WITH_CAMELLIA_256_GCM_SHA384 = 49281, TLS_DH_DSS_WITH_CAMELLIA_128_GCM_SHA256 = 49282, TLS_DH_DSS_WITH_CAMELLIA_256_GCM_SHA384 = 49283, TLS_DH_anon_WITH_CAMELLIA_128_GCM_SHA256 = 49284, TLS_DH_anon_WITH_CAMELLIA_256_GCM_SHA384 = 49285, TLS_ECDHE_ECDSA_WITH_CAMELLIA_128_GCM_SHA256 = 49286, TLS_ECDHE_ECDSA_WITH_CAMELLIA_256_GCM_SHA384 = 49287, TLS_ECDH_ECDSA_WITH_CAMELLIA_128_GCM_SHA256 = 49288, TLS_ECDH_ECDSA_WITH_CAMELLIA_256_GCM_SHA384 = 49289, TLS_ECDHE_RSA_WITH_CAMELLIA_128_GCM_SHA256 = 49290, TLS_ECDHE_RSA_WITH_CAMELLIA_256_GCM_SHA384 = 49291, TLS_ECDH_RSA_WITH_CAMELLIA_128_GCM_SHA256 = 49292, TLS_ECDH_RSA_WITH_CAMELLIA_256_GCM_SHA384 = 49293, TLS_PSK_WITH_CAMELLIA_128_GCM_SHA256 = 49294, TLS_PSK_WITH_CAMELLIA_256_GCM_SHA384 = 49295, TLS_DHE_PSK_WITH_CAMELLIA_128_GCM_SHA256 = 49296, TLS_DHE_PSK_WITH_CAMELLIA_256_GCM_SHA384 = 49297, TLS_RSA_PSK_WITH_CAMELLIA_128_GCM_SHA256 = 49298, TLS_RSA_PSK_WITH_CAMELLIA_256_GCM_SHA384 = 49299, TLS_PSK_WITH_CAMELLIA_128_CBC_SHA256 = 49300, TLS_PSK_WITH_CAMELLIA_256_CBC_SHA384 = 49301, TLS_DHE_PSK_WITH_CAMELLIA_128_CBC_SHA256 = 49302, TLS_DHE_PSK_WITH_CAMELLIA_256_CBC_SHA384 = 49303, TLS_RSA_PSK_WITH_CAMELLIA_128_CBC_SHA256 = 49304, TLS_RSA_PSK_WITH_CAMELLIA_256_CBC_SHA384 = 49305, TLS_ECDHE_PSK_WITH_CAMELLIA_128_CBC_SHA256 = 49306, TLS_ECDHE_PSK_WITH_CAMELLIA_256_CBC_SHA384 = 49307, TLS_RSA_WITH_AES_128_CCM = 49308, TLS_RSA_WITH_AES_256_CCM = 49309, TLS_DHE_RSA_WITH_AES_128_CCM = 49310, TLS_DHE_RSA_WITH_AES_256_CCM = 49311, TLS_RSA_WITH_AES_128_CCM_8 = 49312, TLS_RSA_WITH_AES_256_CCM_8 = 49313, TLS_DHE_RSA_WITH_AES_128_CCM_8 = 49314, TLS_DHE_RSA_WITH_AES_256_CCM_8 = 49315, TLS_PSK_WITH_AES_128_CCM = 49316, TLS_PSK_WITH_AES_256_CCM = 49317, TLS_DHE_PSK_WITH_AES_128_CCM = 49318, TLS_DHE_PSK_WITH_AES_256_CCM = 49319, TLS_PSK_WITH_AES_128_CCM_8 = 49320, TLS_PSK_WITH_AES_256_CCM_8 = 49321, TLS_PSK_DHE_WITH_AES_128_CCM_8 = 49322, TLS_PSK_DHE_WITH_AES_256_CCM_8 = 49323, TLS_ECDHE_ECDSA_WITH_AES_128_CCM = 49324, TLS_ECDHE_ECDSA_WITH_AES_256_CCM = 49325, TLS_ECDHE_ECDSA_WITH_AES_128_CCM_8 = 49326, TLS_ECDHE_ECDSA_WITH_AES_256_CCM_8 = 49327, TLS_ECCPWD_WITH_AES_128_GCM_SHA256 = 49328, TLS_ECCPWD_WITH_AES_256_GCM_SHA384 = 49329, TLS_ECCPWD_WITH_AES_128_CCM_SHA256 = 49330, TLS_ECCPWD_WITH_AES_256_CCM_SHA384 = 49331, TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256 = 52392, TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256 = 52393, TLS_DHE_RSA_WITH_CHACHA20_POLY1305_SHA256 = 52394, TLS_PSK_WITH_CHACHA20_POLY1305_SHA256 = 52395, TLS_ECDHE_PSK_WITH_CHACHA20_POLY1305_SHA256 = 52396, TLS_DHE_PSK_WITH_CHACHA20_POLY1305_SHA256 = 52397, TLS_RSA_PSK_WITH_CHACHA20_POLY1305_SHA256 = 52398, TLS_ECDHE_PSK_WITH_AES_128_GCM_SHA256 = 53249, TLS_ECDHE_PSK_WITH_AES_256_GCM_SHA384 = 53250, TLS_ECDHE_PSK_WITH_AES_128_CCM_8_SHA256 = 53251, TLS_ECDHE_PSK_WITH_AES_128_CCM_SHA256 = 53253 }
}

namespace System.Net.ServerSentEvents
{
    public delegate T SseItemParser<out T>(global::System.String eventType, global::System.ReadOnlySpan<global::System.Byte> data);
}

namespace System.Net.Sockets
{
    public enum IOControlCode : Int64 { AsyncIO = 2147772029, NonBlockingIO = 2147772030, DataToRead = 1074030207, OobDataRead = 1074033415, AssociateHandle = 2281701377, EnableCircularQueuing = 671088642, Flush = 671088644, GetBroadcastAddress = 1207959557, GetExtensionFunctionPointer = 3355443206, GetQos = 3355443207, GetGroupQos = 3355443208, MultipointLoopback = 2281701385, MulticastScope = 2281701386, SetQos = 2281701387, SetGroupQos = 2281701388, TranslateHandle = 3355443213, RoutingInterfaceQuery = 3355443220, RoutingInterfaceChange = 2281701397, AddressListQuery = 1207959574, AddressListChange = 671088663, QueryTargetPnpHandle = 1207959576, NamespaceChange = 2281701401, AddressListSort = 3355443225, ReceiveAll = 2550136833, ReceiveAllMulticast = 2550136834, ReceiveAllIgmpMulticast = 2550136835, KeepAliveValues = 2550136836, AbsorbRouterAlert = 2550136837, UnicastInterface = 2550136838, LimitBroadcasts = 2550136839, BindToInterface = 2550136840, MulticastInterface = 2550136841, AddMulticastGroupOnInterface = 2550136842, DeleteMulticastGroupFromInterface = 2550136843 }
    public enum IPProtectionLevel { Unspecified = -1, Unrestricted = 10, EdgeRestricted = 20, Restricted = 30 }
    public enum ProtocolFamily { Unknown = -1, Unspecified = 0, Unix = 1, InterNetwork = 2, ImpLink = 3, Pup = 4, Chaos = 5, NS = 6, Ipx = 6, Iso = 7, Osi = 7, Ecma = 8, DataKit = 9, Ccitt = 10, Sna = 11, DecNet = 12, DataLink = 13, Lat = 14, HyperChannel = 15, AppleTalk = 16, NetBios = 17, VoiceView = 18, FireFox = 19, Banyan = 21, Atm = 22, InterNetworkV6 = 23, Cluster = 24, Ieee12844 = 25, Irda = 26, NetworkDesigners = 28, Max = 29, Packet = 65536, ControllerAreaNetwork = 65537 }
    public enum SocketAsyncOperation { None = 0, Accept = 1, Connect = 2, Disconnect = 3, Receive = 4, ReceiveFrom = 5, ReceiveMessageFrom = 6, Send = 7, SendPackets = 8, SendTo = 9 }
    [Flags]
    public enum SocketInformationOptions { NonBlocking = 1, Connected = 2, Listening = 4, UseOnlyOverlappedIO = 8 }
    [Flags]
    public enum TransmitFileOptions { UseDefaultWorkerThread = 0, Disconnect = 1, ReuseSocket = 2, WriteBehind = 4, UseSystemThread = 16, UseKernelApc = 32 }
}

namespace System.Net.WebSockets
{
    public enum WebSocketCloseStatus { NormalClosure = 1000, EndpointUnavailable = 1001, ProtocolError = 1002, InvalidMessageType = 1003, Empty = 1005, InvalidPayloadData = 1007, PolicyViolation = 1008, MessageTooBig = 1009, MandatoryExtension = 1010, InternalServerError = 1011 }
    public enum WebSocketError { Success = 0, InvalidMessageType = 1, Faulted = 2, NativeError = 3, NotAWebSocket = 4, UnsupportedVersion = 5, UnsupportedProtocol = 6, HeaderError = 7, ConnectionClosedPrematurely = 8, InvalidState = 9 }
    [Flags]
    public enum WebSocketMessageFlags { None = 0, EndOfMessage = 1, DisableCompression = 2 }
    public enum WebSocketMessageType { Text = 0, Binary = 1, Close = 2 }
    public enum WebSocketState { None = 0, Connecting = 1, Open = 2, CloseSent = 3, CloseReceived = 4, Closed = 5, Aborted = 6 }
}

namespace System.Reflection
{
    [Flags]
    public enum AssemblyFlags { PublicKey = 1, Retargetable = 256, WindowsRuntime = 512, ContentTypeMask = 3584, DisableJitCompileOptimizer = 16384, EnableJitCompileTracking = 32768 }
    public enum AssemblyHashAlgorithm { None = 0, MD5 = 32771, Sha1 = 32772, Sha256 = 32780, Sha384 = 32781, Sha512 = 32782 }
    public class CustomAttributeFormatException : global::System.FormatException
    {
        public CustomAttributeFormatException() : base("Binary format of the specified custom attribute was invalid.") { HResult = unchecked((int)0x80131605); }
        public CustomAttributeFormatException(string message) : base(message) { HResult = unchecked((int)0x80131605); }
        public CustomAttributeFormatException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131605); }
    }
    public enum DeclarativeSecurityAction : Int16 { None = 0, Demand = 2, Assert = 3, Deny = 4, PermitOnly = 5, LinkDemand = 6, InheritanceDemand = 7, RequestMinimum = 8, RequestOptional = 9, RequestRefuse = 10 }
    public class InvalidFilterCriteriaException : global::System.ApplicationException
    {
        public InvalidFilterCriteriaException() : base("Specified filter criteria was invalid.") { HResult = unchecked((int)0x80131601); }
        public InvalidFilterCriteriaException(string message) : base(message) { HResult = unchecked((int)0x80131601); }
        public InvalidFilterCriteriaException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131601); }
    }
    [Flags]
    public enum ManifestResourceAttributes { Public = 1, Private = 2, VisibilityMask = 7 }
    [Flags]
    public enum MethodImportAttributes : Int16 { None = 0, ExactSpelling = 1, BestFitMappingDisable = 32, BestFitMappingEnable = 16, BestFitMappingMask = 48, CharSetAnsi = 2, CharSetUnicode = 4, CharSetAuto = 6, CharSetMask = 6, ThrowOnUnmappableCharEnable = 4096, ThrowOnUnmappableCharDisable = 8192, ThrowOnUnmappableCharMask = 12288, SetLastError = 64, CallingConventionWinApi = 256, CallingConventionCDecl = 512, CallingConventionStdCall = 768, CallingConventionThisCall = 1024, CallingConventionFastCall = 1280, CallingConventionMask = 1792 }
    [Flags]
    public enum MethodSemanticsAttributes { Setter = 1, Getter = 2, Other = 4, Adder = 8, Remover = 16, Raiser = 32 }
    public delegate global::System.Reflection.Module ModuleResolveEventHandler(global::System.Object sender, global::System.ResolveEventArgs e);
    public enum NullabilityState { Unknown = 0, NotNull = 1, Nullable = 2 }
    [Flags]
    public enum ResourceAttributes { Public = 1, Private = 2 }
}

namespace System.Reflection.Emit
{
    public enum PEFileKinds { Dll = 1, ConsoleApplication = 2, WindowApplication = 3 }
}

namespace System.Resources
{
    public enum UltimateResourceFallbackLocation { MainAssembly = 0, Satellite = 1 }
}

namespace System.Runtime
{
    public sealed class AmbiguousImplementationException : global::System.Exception
    {
        public AmbiguousImplementationException() : base("Ambiguous implementation found.") { HResult = unchecked((int)0x8013106A); }
        public AmbiguousImplementationException(string message) : base(message) { HResult = unchecked((int)0x8013106A); }
        public AmbiguousImplementationException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x8013106A); }
    }
    public enum GCLargeObjectHeapCompactionMode { Default = 1, CompactOnce = 2 }
    public enum GCLatencyMode { Batch = 0, Interactive = 1, LowLatency = 2, SustainedLowLatency = 3, NoGCRegion = 4 }
}

namespace System.Runtime.CompilerServices
{
    [Flags]
    public enum CompilationRelaxations { NoStringInterning = 8 }
    public enum LoadHint { Default = 0, Always = 1, Sometimes = 2 }
    public enum MethodCodeType { IL = 0, Native = 1, OPTIL = 2, Runtime = 3 }
    [Flags]
    public enum MethodImplOptions { Unmanaged = 4, NoInlining = 8, ForwardRef = 16, Synchronized = 32, NoOptimization = 64, PreserveSig = 128, AggressiveInlining = 256, AggressiveOptimization = 512, Async = 8192, InternalCall = 4096 }
    public enum UnsafeAccessorKind { Constructor = 0, Method = 1, StaticMethod = 2, Field = 3, StaticField = 4 }
}

namespace System.Runtime.ConstrainedExecution
{
    public enum Cer { None = 0, MayFail = 1, Success = 2 }
    public enum Consistency { MayCorruptProcess = 0, MayCorruptAppDomain = 1, MayCorruptInstance = 2, WillNotCorruptState = 3 }
}

namespace System.Runtime.InteropServices
{
    [Flags]
    public enum AssemblyRegistrationFlags { None = 0, SetCodeBase = 1 }
    public enum CallingConvention { Winapi = 1, Cdecl = 2, StdCall = 3, ThisCall = 4, FastCall = 5 }
    public enum CharSet { None = 1, Ansi = 2, Unicode = 3, Auto = 4 }
    public enum ClassInterfaceType { None = 0, AutoDispatch = 1, AutoDual = 2 }
    public enum ComInterfaceType { InterfaceIsDual = 0, InterfaceIsIUnknown = 1, InterfaceIsIDispatch = 2, InterfaceIsIInspectable = 3 }
    public enum ComMemberType { Method = 0, PropGet = 1, PropSet = 2 }
    [Flags]
    public enum CreateComInterfaceFlags { None = 0, CallerDefinedIUnknown = 1, TrackerSupport = 2 }
    [Flags]
    public enum CreateObjectFlags { None = 0, TrackerObject = 1, UniqueInstance = 2, Aggregation = 4, Unwrap = 8 }
    [Flags]
    public enum CreatedWrapperFlags { None = 0, TrackerObject = 1, NonWrapping = 2 }
    public enum CustomQueryInterfaceMode { Ignore = 0, Allow = 1 }
    public enum CustomQueryInterfaceResult { Handled = 0, NotHandled = 1, Failed = 2 }
    public delegate global::System.IntPtr DllImportResolver(global::System.String libraryName, global::System.Reflection.Assembly assembly, global::System.Nullable<global::System.Runtime.InteropServices.DllImportSearchPath> searchPath);
    [Flags]
    public enum DllImportSearchPath { UseDllDirectoryForDependencies = 256, ApplicationDirectory = 512, UserDirectories = 1024, System32 = 2048, SafeDirectories = 4096, AssemblyDirectory = 2, LegacyBehavior = 0 }
    public enum ExporterEventKind { NOTIF_TYPECONVERTED = 0, NOTIF_CONVERTWARNING = 1, ERROR_REFTOINVALIDASSEMBLY = 2 }
    public class InvalidComObjectException : global::System.SystemException
    {
        public InvalidComObjectException() : base("Attempt has been made to use a COM object that does not have a backing class factory.") { HResult = unchecked((int)0x80131527); }
        public InvalidComObjectException(string message) : base(message) { HResult = unchecked((int)0x80131527); }
        public InvalidComObjectException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131527); }
    }
    public class InvalidOleVariantTypeException : global::System.SystemException
    {
        public InvalidOleVariantTypeException() : base("Specified OLE variant was invalid.") { HResult = unchecked((int)0x80131531); }
        public InvalidOleVariantTypeException(string message) : base(message) { HResult = unchecked((int)0x80131531); }
        public InvalidOleVariantTypeException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131531); }
    }
    public enum LayoutKind { Sequential = 0, Explicit = 2, Auto = 3 }
    public class MarshalDirectiveException : global::System.SystemException
    {
        public MarshalDirectiveException() : base("Marshaling directives are invalid.") { HResult = unchecked((int)0x80131535); }
        public MarshalDirectiveException(string message) : base(message) { HResult = unchecked((int)0x80131535); }
        public MarshalDirectiveException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131535); }
    }
    public enum PosixSignal { SIGHUP = -1, SIGINT = -2, SIGQUIT = -3, SIGTERM = -4, SIGCHLD = -5, SIGCONT = -6, SIGWINCH = -7, SIGTTIN = -8, SIGTTOU = -9, SIGTSTP = -10 }
    [Flags]
    public enum RegistrationClassContext { InProcessServer = 1, InProcessHandler = 2, LocalServer = 4, InProcessServer16 = 8, RemoteServer = 16, InProcessHandler16 = 32, Reserved1 = 64, Reserved2 = 128, Reserved3 = 256, Reserved4 = 512, NoCodeDownload = 1024, Reserved5 = 2048, NoCustomMarshal = 4096, EnableCodeDownload = 8192, NoFailureLog = 16384, DisableActivateAsActivator = 32768, EnableActivateAsActivator = 65536, FromDefaultContext = 131072 }
    [Flags]
    public enum RegistrationConnectionType { SingleUse = 0, MultipleUse = 1, MultiSeparate = 2, Suspended = 4, Surrogate = 8 }
    public class SEHException : global::System.Runtime.InteropServices.ExternalException
    {
        public SEHException() : base("External component has thrown an exception.") { HResult = unchecked((int)0x80004005); }
        public SEHException(string message) : base(message) { HResult = unchecked((int)0x80004005); }
        public SEHException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80004005); }
    }
    public class SafeArrayRankMismatchException : global::System.SystemException
    {
        public SafeArrayRankMismatchException() : base("Specified array was not of the expected rank.") { HResult = unchecked((int)0x80131538); }
        public SafeArrayRankMismatchException(string message) : base(message) { HResult = unchecked((int)0x80131538); }
        public SafeArrayRankMismatchException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131538); }
    }
    public class SafeArrayTypeMismatchException : global::System.SystemException
    {
        public SafeArrayTypeMismatchException() : base("Specified array was not of the expected type.") { HResult = unchecked((int)0x80131533); }
        public SafeArrayTypeMismatchException(string message) : base(message) { HResult = unchecked((int)0x80131533); }
        public SafeArrayTypeMismatchException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131533); }
    }
    public enum StringMarshalling { Custom = 0, Utf8 = 1, Utf16 = 2 }
    [Flags]
    public enum TypeLibFuncFlags { FRestricted = 1, FSource = 2, FBindable = 4, FRequestEdit = 8, FDisplayBind = 16, FDefaultBind = 32, FHidden = 64, FUsesGetLastError = 128, FDefaultCollelem = 256, FUiDefault = 512, FNonBrowsable = 1024, FReplaceable = 2048, FImmediateBind = 4096 }
    [Flags]
    public enum TypeLibTypeFlags { FAppObject = 1, FCanCreate = 2, FLicensed = 4, FPreDeclId = 8, FHidden = 16, FControl = 32, FDual = 64, FNonExtensible = 128, FOleAutomation = 256, FRestricted = 512, FAggregatable = 1024, FReplaceable = 2048, FDispatchable = 4096, FReverseBind = 8192 }
    [Flags]
    public enum TypeLibVarFlags { FReadOnly = 1, FSource = 2, FBindable = 4, FRequestEdit = 8, FDisplayBind = 16, FDefaultBind = 32, FHidden = 64, FRestricted = 128, FDefaultCollelem = 256, FUiDefault = 512, FNonBrowsable = 1024, FReplaceable = 2048, FImmediateBind = 4096 }
    public enum UnmanagedType { Bool = 2, I1 = 3, U1 = 4, I2 = 5, U2 = 6, I4 = 7, U4 = 8, I8 = 9, U8 = 10, R4 = 11, R8 = 12, Currency = 15, BStr = 19, LPStr = 20, LPWStr = 21, LPTStr = 22, ByValTStr = 23, IUnknown = 25, IDispatch = 26, Struct = 27, Interface = 28, SafeArray = 29, ByValArray = 30, SysInt = 31, SysUInt = 32, VBByRefStr = 34, AnsiBStr = 35, TBStr = 36, VariantBool = 37, FunctionPtr = 38, AsAny = 40, LPArray = 42, LPStruct = 43, CustomMarshaler = 44, Error = 45, IInspectable = 46, HString = 47, LPUTF8Str = 48 }
    public enum VarEnum { VT_EMPTY = 0, VT_NULL = 1, VT_I2 = 2, VT_I4 = 3, VT_R4 = 4, VT_R8 = 5, VT_CY = 6, VT_DATE = 7, VT_BSTR = 8, VT_DISPATCH = 9, VT_ERROR = 10, VT_BOOL = 11, VT_VARIANT = 12, VT_UNKNOWN = 13, VT_DECIMAL = 14, VT_I1 = 16, VT_UI1 = 17, VT_UI2 = 18, VT_UI4 = 19, VT_I8 = 20, VT_UI8 = 21, VT_INT = 22, VT_UINT = 23, VT_VOID = 24, VT_HRESULT = 25, VT_PTR = 26, VT_SAFEARRAY = 27, VT_CARRAY = 28, VT_USERDEFINED = 29, VT_LPSTR = 30, VT_LPWSTR = 31, VT_RECORD = 36, VT_FILETIME = 64, VT_BLOB = 65, VT_STREAM = 66, VT_STORAGE = 67, VT_STREAMED_OBJECT = 68, VT_STORED_OBJECT = 69, VT_BLOB_OBJECT = 70, VT_CF = 71, VT_CLSID = 72, VT_VECTOR = 4096, VT_ARRAY = 8192, VT_BYREF = 16384 }
}

namespace System.Runtime.InteropServices.JavaScript
{
    public sealed class JSException : global::System.Exception
    {
        public JSException(string message) : base(message) { HResult = unchecked((int)0x00000000); }
    }
}

namespace System.Runtime.Serialization
{
    public readonly struct DeserializationToken : IDisposable { public void Dispose() { } }
    public enum EmitTypeInformation { AsNeeded = 0, Always = 1, Never = 2 }
    public delegate void SerializationEventHandler(global::System.Runtime.Serialization.StreamingContext context);
}

namespace System.Runtime.Versioning
{
    [Flags]
    public enum ComponentGuaranteesOptions { None = 0, Exchange = 1, Stable = 2, SideBySide = 4 }
    [Flags]
    public enum ResourceScope { None = 0, Machine = 1, Process = 2, AppDomain = 4, Library = 8, Private = 16, Assembly = 32 }
}

namespace System.Security
{
    public enum PartialTrustVisibilityLevel { VisibleToAllHosts = 0, NotVisibleByDefault = 1 }
    public enum SecurityCriticalScope { Explicit = 0, Everything = 1 }
    public enum SecurityRuleSet : Byte { None = 0, Level1 = 1, Level2 = 2 }
    public class VerificationException : global::System.SystemException
    {
        public VerificationException() : base("Operation could destabilize the runtime.") { HResult = unchecked((int)0x8013150D); }
        public VerificationException(string message) : base(message) { HResult = unchecked((int)0x8013150D); }
        public VerificationException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x8013150D); }
    }
}

namespace System.Security.Authentication
{
    public class AuthenticationException : global::System.SystemException
    {
        public AuthenticationException() : base("System error.") { HResult = unchecked((int)0x80131501); }
        public AuthenticationException(string message) : base(message) { HResult = unchecked((int)0x80131501); }
        public AuthenticationException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131501); }
    }
    public enum CipherAlgorithmType { None = 0, Rc2 = 26114, Rc4 = 26625, Des = 26113, TripleDes = 26115, Aes = 26129, Aes128 = 26126, Aes192 = 26127, Aes256 = 26128, Null = 24576 }
    public enum ExchangeAlgorithmType { None = 0, RsaSign = 9216, RsaKeyX = 41984, DiffieHellman = 43522 }
    public enum HashAlgorithmType { None = 0, Md5 = 32771, Sha1 = 32772, Sha256 = 32780, Sha384 = 32781, Sha512 = 32782 }
    public class InvalidCredentialException : global::System.Security.Authentication.AuthenticationException
    {
        public InvalidCredentialException() : base("System error.") { HResult = unchecked((int)0x80131501); }
        public InvalidCredentialException(string message) : base(message) { HResult = unchecked((int)0x80131501); }
        public InvalidCredentialException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131501); }
    }
    [Flags]
    public enum SslProtocols { None = 0, Ssl2 = 12, Ssl3 = 48, Tls = 192, Tls11 = 768, Tls12 = 3072, Tls13 = 12288, Default = 240 }
}

namespace System.Security.Authentication.ExtendedProtection
{
    public enum ChannelBindingKind { Unknown = 0, Unique = 25, Endpoint = 26 }
    public enum PolicyEnforcement { Never = 0, WhenSupported = 1, Always = 2 }
    public enum ProtectionScenario { TransportSelected = 0, TrustedProxy = 1 }
}

namespace System.Security.Principal
{
    public enum PrincipalPolicy { UnauthenticatedPrincipal = 0, NoPrincipal = 1, WindowsPrincipal = 2 }
    [Flags]
    public enum TokenAccessLevels { AssignPrimary = 1, Duplicate = 2, Impersonate = 4, Query = 8, QuerySource = 16, AdjustPrivileges = 32, AdjustGroups = 64, AdjustDefault = 128, AdjustSessionId = 256, Read = 131080, Write = 131296, AllAccess = 983551, MaximumAllowed = 33554432 }
    public enum TokenImpersonationLevel { None = 0, Anonymous = 1, Identification = 2, Impersonation = 3, Delegation = 4 }
    public enum WellKnownSidType { NullSid = 0, WorldSid = 1, LocalSid = 2, CreatorOwnerSid = 3, CreatorGroupSid = 4, CreatorOwnerServerSid = 5, CreatorGroupServerSid = 6, NTAuthoritySid = 7, DialupSid = 8, NetworkSid = 9, BatchSid = 10, InteractiveSid = 11, ServiceSid = 12, AnonymousSid = 13, ProxySid = 14, EnterpriseControllersSid = 15, SelfSid = 16, AuthenticatedUserSid = 17, RestrictedCodeSid = 18, TerminalServerSid = 19, RemoteLogonIdSid = 20, LogonIdsSid = 21, LocalSystemSid = 22, LocalServiceSid = 23, NetworkServiceSid = 24, BuiltinDomainSid = 25, BuiltinAdministratorsSid = 26, BuiltinUsersSid = 27, BuiltinGuestsSid = 28, BuiltinPowerUsersSid = 29, BuiltinAccountOperatorsSid = 30, BuiltinSystemOperatorsSid = 31, BuiltinPrintOperatorsSid = 32, BuiltinBackupOperatorsSid = 33, BuiltinReplicatorSid = 34, BuiltinPreWindows2000CompatibleAccessSid = 35, BuiltinRemoteDesktopUsersSid = 36, BuiltinNetworkConfigurationOperatorsSid = 37, AccountAdministratorSid = 38, AccountGuestSid = 39, AccountKrbtgtSid = 40, AccountDomainAdminsSid = 41, AccountDomainUsersSid = 42, AccountDomainGuestsSid = 43, AccountComputersSid = 44, AccountControllersSid = 45, AccountCertAdminsSid = 46, AccountSchemaAdminsSid = 47, AccountEnterpriseAdminsSid = 48, AccountPolicyAdminsSid = 49, AccountRasAndIasServersSid = 50, NtlmAuthenticationSid = 51, DigestAuthenticationSid = 52, SChannelAuthenticationSid = 53, ThisOrganizationSid = 54, OtherOrganizationSid = 55, BuiltinIncomingForestTrustBuildersSid = 56, BuiltinPerformanceMonitoringUsersSid = 57, BuiltinPerformanceLoggingUsersSid = 58, BuiltinAuthorizationAccessSid = 59, WinBuiltinTerminalServerLicenseServersSid = 60, MaxDefined = 60, WinBuiltinDCOMUsersSid = 61, WinBuiltinIUsersSid = 62, WinIUserSid = 63, WinBuiltinCryptoOperatorsSid = 64, WinUntrustedLabelSid = 65, WinLowLabelSid = 66, WinMediumLabelSid = 67, WinHighLabelSid = 68, WinSystemLabelSid = 69, WinWriteRestrictedCodeSid = 70, WinCreatorOwnerRightsSid = 71, WinCacheablePrincipalsGroupSid = 72, WinNonCacheablePrincipalsGroupSid = 73, WinEnterpriseReadonlyControllersSid = 74, WinAccountReadonlyControllersSid = 75, WinBuiltinEventLogReadersGroup = 76, WinNewEnterpriseReadonlyControllersSid = 77, WinBuiltinCertSvcDComAccessGroup = 78, WinMediumPlusLabelSid = 79, WinLocalLogonSid = 80, WinConsoleLogonSid = 81, WinThisOrganizationCertificateSid = 82, WinApplicationPackageAuthoritySid = 83, WinBuiltinAnyPackageSid = 84, WinCapabilityInternetClientSid = 85, WinCapabilityInternetClientServerSid = 86, WinCapabilityPrivateNetworkClientServerSid = 87, WinCapabilityPicturesLibrarySid = 88, WinCapabilityVideosLibrarySid = 89, WinCapabilityMusicLibrarySid = 90, WinCapabilityDocumentsLibrarySid = 91, WinCapabilitySharedUserCertificatesSid = 92, WinCapabilityEnterpriseAuthenticationSid = 93, WinCapabilityRemovableStorageSid = 94 }
    public enum WindowsAccountType { Normal = 0, Guest = 1, System = 2, Anonymous = 3 }
    public enum WindowsBuiltInRole { Administrator = 544, User = 545, Guest = 546, PowerUser = 547, AccountOperator = 548, SystemOperator = 549, PrintOperator = 550, BackupOperator = 551, Replicator = 552 }
}

namespace System.Text
{
}

namespace System.Text.RegularExpressions
{
    public enum RegexParseError { Unknown = 0, AlternationHasTooManyConditions = 1, AlternationHasMalformedCondition = 2, InvalidUnicodePropertyEscape = 3, MalformedUnicodePropertyEscape = 4, UnrecognizedEscape = 5, UnrecognizedControlCharacter = 6, MissingControlCharacter = 7, InsufficientOrInvalidHexDigits = 8, QuantifierOrCaptureGroupOutOfRange = 9, UndefinedNamedReference = 10, UndefinedNumberedReference = 11, MalformedNamedReference = 12, UnescapedEndingBackslash = 13, UnterminatedComment = 14, InvalidGroupingConstruct = 15, AlternationHasNamedCapture = 16, AlternationHasComment = 17, AlternationHasMalformedReference = 18, AlternationHasUndefinedReference = 19, CaptureGroupNameInvalid = 20, CaptureGroupOfZero = 21, UnterminatedBracket = 22, ExclusionGroupNotLast = 23, ReversedCharacterRange = 24, ShorthandClassInCharacterRange = 25, InsufficientClosingParentheses = 26, ReversedQuantifierRange = 27, NestedQuantifiersNotParenthesized = 28, QuantifierAfterNothing = 29, InsufficientOpeningParentheses = 30, UnrecognizedUnicodeProperty = 31 }
}

namespace System.Threading
{
    public delegate void ThreadExceptionEventHandler(global::System.Object sender, global::System.Threading.ThreadExceptionEventArgs e);
    public class ThreadInterruptedException : global::System.SystemException
    {
        public ThreadInterruptedException() : base("Thread was interrupted from a waiting state.") { HResult = unchecked((int)0x80131519); }
        public ThreadInterruptedException(string message) : base(message) { HResult = unchecked((int)0x80131519); }
        public ThreadInterruptedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131519); }
    }
    public enum ThreadPriority { Lowest = 0, BelowNormal = 1, Normal = 2, AboveNormal = 3, Highest = 4 }
    [Flags]
    public enum ThreadState { Running = 0, StopRequested = 1, SuspendRequested = 2, Background = 4, Unstarted = 8, Stopped = 16, WaitSleepJoin = 32, Suspended = 64, AbortRequested = 128, Aborted = 256 }
    public class ThreadStateException : global::System.SystemException
    {
        public ThreadStateException() : base("Thread was in an invalid state for the operation being executed.") { HResult = unchecked((int)0x80131520); }
        public ThreadStateException(string message) : base(message) { HResult = unchecked((int)0x80131520); }
        public ThreadStateException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131520); }
    }
    public class WaitHandleCannotBeOpenedException : global::System.ApplicationException
    {
        public WaitHandleCannotBeOpenedException() : base("No handle of the given name exists.") { HResult = unchecked((int)0x8013152C); }
        public WaitHandleCannotBeOpenedException(string message) : base(message) { HResult = unchecked((int)0x8013152C); }
        public WaitHandleCannotBeOpenedException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x8013152C); }
    }
    public delegate void WaitOrTimerCallback(global::System.Object state, global::System.Boolean timedOut);
}

namespace System.Threading.Tasks
{
    [Flags]
    public enum ConfigureAwaitOptions { None = 0, ContinueOnCapturedContext = 1, SuppressThrowing = 2, ForceYielding = 4 }
    [Flags]
    public enum TaskContinuationOptions { None = 0, PreferFairness = 1, LongRunning = 2, AttachedToParent = 4, DenyChildAttach = 8, HideScheduler = 16, LazyCancellation = 32, RunContinuationsAsynchronously = 64, NotOnRanToCompletion = 65536, NotOnFaulted = 131072, NotOnCanceled = 262144, OnlyOnRanToCompletion = 393216, OnlyOnFaulted = 327680, OnlyOnCanceled = 196608, ExecuteSynchronously = 524288 }
}

namespace System.Xml
{
    public delegate void OnXmlDictionaryReaderClose(global::System.Xml.XmlDictionaryReader reader);
    [Flags]
    public enum XmlDictionaryReaderQuotaTypes { MaxDepth = 1, MaxStringContentLength = 2, MaxArrayLength = 4, MaxBytesPerRead = 8, MaxNameTableCharCount = 16 }
}
