using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System.Reflection
{
    /// <summary>What an assembly is called, and its long form in text.</summary>
    public sealed class AssemblyName : ICloneable
    {
        byte[] key, token;
        AssemblyNameFlags flags;

        public AssemblyName() { }

        public AssemblyName(string assemblyName)
        {
            if (assemblyName == null) throw new ArgumentNullException(nameof(assemblyName));
            if (assemblyName.Length == 0 || assemblyName[0] == '\0') throw new ArgumentException("String cannot have zero length.");
            List<string> parts = Parts(assemblyName);
            Name = parts[0].Trim();
            if (Name.Length == 0) throw Wrong();
            for (int i = 1; i < parts.Count; i++)
            {
                int at = parts[i].IndexOf('=');
                if (at < 0) throw Wrong();
                string name = parts[i].Substring(0, at).Trim(), value = parts[i].Substring(at + 1).Trim();
                switch (name.ToLowerInvariant())
                {
                    case "version": Version = Numbers(value); break;
                    case "culture": CultureName = value.Equals("neutral", StringComparison.OrdinalIgnoreCase) ? "" : value; break;
                    case "publickeytoken": token = Bytes(value, 8); break;
                    case "publickey": SetPublicKey(Bytes(value, 0)); break;
                    case "contenttype": ContentType = value.Equals("WindowsRuntime", StringComparison.OrdinalIgnoreCase) ? AssemblyContentType.WindowsRuntime : throw Wrong(); break;
                    case "retargetable": if (value.Equals("Yes", StringComparison.OrdinalIgnoreCase)) flags |= AssemblyNameFlags.Retargetable; break;
                }
            }
        }

        /// <summary>The name of a loaded assembly, for the natives.</summary>
        internal static AssemblyName Of(string text) => new AssemblyName(text) { flags = AssemblyNameFlags.PublicKey };

        static Exception Wrong() => new System.IO.FileLoadException("The given assembly name was invalid.");

        static List<string> Parts(string text)
        {
            var parts = new List<string>();
            var one = new StringBuilder();
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length) one.Append(text[++i] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', char other => other });
                else if (quote != 0) { if (c == quote) quote = '\0'; else one.Append(c); }
                else if (c is '"' or '\'') quote = c;
                else if (c == ',') { parts.Add(one.ToString()); one.Clear(); }
                else one.Append(c);
            }
            parts.Add(one.ToString());
            return parts;
        }

        static Version Numbers(string text)
        {
            string[] parts = text.Split('.');
            if (parts.Length > 4) throw Wrong();
            var n = new int[4] { -1, -1, -1, -1 };
            for (int i = 0; i < parts.Length; i++) if (!int.TryParse(parts[i], out n[i]) || n[i] is < 0 or > 65535) throw Wrong();
            return n[1] < 0 ? null : n[2] < 0 ? new Version(n[0], n[1]) : n[3] < 0 ? new Version(n[0], n[1], n[2]) : new Version(n[0], n[1], n[2], n[3]);
        }

        static byte[] Bytes(string hex, int length)
        {
            if (hex.Equals("null", StringComparison.OrdinalIgnoreCase) || hex.Equals("neutral", StringComparison.OrdinalIgnoreCase)) return new byte[0];
            if (length != 0 && hex.Length != length * 2 || hex.Length % 2 != 0) throw Wrong();
            var made = new byte[hex.Length / 2];
            for (int i = 0; i < made.Length; i++) if (!byte.TryParse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, null, out made[i])) throw Wrong();
            return made;
        }

        public string Name { get; set; }
        public Version Version { get; set; }
        public string CultureName { get; set; }
        public string CodeBase { get; set; }
        public string EscapedCodeBase => CodeBase == null ? null : Uri.EscapeUriString(CodeBase);
        public AssemblyContentType ContentType { get; set; }
        public ProcessorArchitecture ProcessorArchitecture { get; set; }
        public AssemblyNameFlags Flags { get => flags; set => flags = value; }
        public System.Configuration.Assemblies.AssemblyHashAlgorithm HashAlgorithm { get; set; }
        public System.Configuration.Assemblies.AssemblyVersionCompatibility VersionCompatibility { get; set; } = System.Configuration.Assemblies.AssemblyVersionCompatibility.SameMachine;
        public StrongNameKeyPair KeyPair { get => throw new PlatformNotSupportedException("Strong-name signing is not supported on this platform."); set => throw new PlatformNotSupportedException("Strong-name signing is not supported on this platform."); }

        public CultureInfo CultureInfo
        {
            get => CultureName == null ? null : CultureName.Length == 0 ? CultureInfo.InvariantCulture : new CultureInfo(CultureName);
            set => CultureName = value?.Name;
        }

        public byte[] GetPublicKey() => key;
        public void SetPublicKey(byte[] publicKey) { key = publicKey; if (publicKey == null) flags &= ~AssemblyNameFlags.PublicKey; else flags |= AssemblyNameFlags.PublicKey; }
        public byte[] GetPublicKeyToken() => token;
        public void SetPublicKeyToken(byte[] publicKeyToken) => token = publicKeyToken;

        static void Escaped(StringBuilder to, string text)
        {
            bool quoted = text != text.Trim() || text.IndexOf('"') >= 0 || text.IndexOf('\'') >= 0;
            if (quoted) to.Append('"');
            foreach (char c in text)
                switch (c)
                {
                    case '\\': case ',': case '=': case '\'': case '"': to.Append('\\').Append(c); break;
                    case '\t': to.Append("\\t"); break;
                    case '\r': to.Append("\\r"); break;
                    case '\n': to.Append("\\n"); break;
                    default: to.Append(c); break;
                }
            if (quoted) to.Append('"');
        }

        public string FullName
        {
            get
            {
                if (string.IsNullOrEmpty(Name)) return "";
                var text = new StringBuilder();
                Escaped(text, Name);
                if (Version != null)
                {
                    text.Append(", Version=").Append(Version.Major);
                    if (Version.Minor >= 0 && Version.Minor != 65535) text.Append('.').Append(Version.Minor);
                    if (Version.Build >= 0 && Version.Build != 65535) text.Append('.').Append(Version.Build);
                    if (Version.Build >= 0 && Version.Revision >= 0 && Version.Revision != 65535) text.Append('.').Append(Version.Revision);
                }
                if (CultureName != null) Escaped(text.Append(", Culture="), CultureName.Length == 0 ? "neutral" : CultureName);
                if (token != null)
                {
                    text.Append(", PublicKeyToken=");
                    if (token.Length == 0) text.Append("null");
                    foreach (byte b in token) text.Append(b.ToString("x2"));
                }
                if ((flags & AssemblyNameFlags.Retargetable) != 0) text.Append(", Retargetable=Yes");
                if (ContentType == AssemblyContentType.WindowsRuntime) text.Append(", ContentType=WindowsRuntime");
                return text.ToString();
            }
        }

        public override string ToString() => FullName is { Length: > 0 } full ? full : base.ToString();

        public object Clone()
        {
            var copy = (AssemblyName)MemberwiseClone();
            copy.key = (byte[])key?.Clone();
            copy.token = (byte[])token?.Clone();
            return copy;
        }

        public static AssemblyName GetAssemblyName(string assemblyFile) => assemblyFile == null ? throw new ArgumentNullException(nameof(assemblyFile)) : Of(Assembly.LoadFrom(assemblyFile).FullName);

        public static bool ReferenceMatchesDefinition(AssemblyName reference, AssemblyName definition)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            return ReferenceEquals(reference, definition) || (reference.Name ?? "").Equals(definition.Name ?? "", StringComparison.OrdinalIgnoreCase);
        }
    }

    public class StrongNameKeyPair
    {
        static Exception No() => new PlatformNotSupportedException("Strong-name signing is not supported on this platform.");
        public StrongNameKeyPair(byte[] keyPairArray) => throw No();
        public StrongNameKeyPair(string keyPairContainer) => throw No();
        public byte[] PublicKey => throw No();
    }
}

namespace System.IO
{
    public class FileLoadException : IOException
    {
        public FileLoadException() : this("Could not load the specified file.") { }
        public FileLoadException(string message) : base(message) { HResult = unchecked((int)0x80131621); }
        public FileLoadException(string message, Exception inner) : base(message, inner) { HResult = unchecked((int)0x80131621); }
        public FileLoadException(string message, string fileName) : this(message) { FileName = fileName; }
        public FileLoadException(string message, string fileName, Exception inner) : this(message, inner) { FileName = fileName; }
        public string FileName { get; }
        public string FusionLog => null;
    }
}
