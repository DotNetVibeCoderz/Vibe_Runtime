using System.Reflection;

namespace System.Diagnostics
{
    /// <summary>What a method is called, for a log.</summary>
    public sealed class DiagnosticMethodInfo
    {
        DiagnosticMethodInfo(MethodBase m) { Name = m.Name; DeclaringTypeName = m.DeclaringType?.FullName; DeclaringAssemblyName = m.Module.Assembly.FullName; }
        public string Name { get; }
        public string DeclaringTypeName { get; }
        public string DeclaringAssemblyName { get; }
        public static DiagnosticMethodInfo Create(Delegate @delegate) => new((@delegate ?? throw new ArgumentNullException(nameof(@delegate))).Method);
        public static DiagnosticMethodInfo Create(StackFrame frame) => (frame ?? throw new ArgumentNullException(nameof(frame))).GetMethod() is { } m ? new(m) : null;
    }
}
