using System;
using System.Diagnostics;
using System.Text;

namespace System.Diagnostics
{
    /// <summary>
    /// Where Debug writes. This one, as .NET's, writes where only a developer
    /// looks (standard error when DOTNET_DebugWriteToStdErr is 1); Trace puts
    /// its listeners in its place.
    /// </summary>
    public class DebugProvider
    {
        static readonly object gate = new();
        static bool fresh = true;

        public virtual void Fail(string message, string detailMessage)
        {
            string trace;
            try { trace = new StackTrace(0, true).ToString(); } catch (Exception) { trace = ""; }
            WriteLine("---- DEBUG ASSERTION FAILED ----" + Environment.NewLine + "---- Assert Short Message ----" + Environment.NewLine + message + Environment.NewLine + "---- Assert Long Message ----" + Environment.NewLine + detailMessage + Environment.NewLine + trace);
            FailCore(trace, message, detailMessage, "Assertion failed.");
        }

        public static void FailCore(string stackTrace, string message, string detailMessage, string errorSource)
        {
            if (Debugger.IsAttached) { Debugger.Break(); return; }
            string said = errorSource;
            if (!string.IsNullOrEmpty(message)) said += Environment.NewLine + message;
            if (!string.IsNullOrEmpty(detailMessage)) said += Environment.NewLine + detailMessage;
            Environment.FailFast(said);
        }

        public virtual void Write(string message)
        {
            lock (gate)
            {
                message ??= "";
                WriteCore(fresh ? new string(' ', Debug.IndentLevel * Debug.IndentSize) + message : message);
                fresh = message.EndsWith(Environment.NewLine);
            }
        }

        public static void WriteCore(string message)
        {
            if (Environment.GetEnvironmentVariable("DOTNET_DebugWriteToStdErr") == "1") Console.Error.Write(message);
        }

        public virtual void WriteLine(string message) => Write(message + Environment.NewLine);
        public virtual void OnIndentLevelChanged(int indentLevel) { }
        public virtual void OnIndentSizeChanged(int indentSize) { }
    }

    /// <summary>`Debug.Assert(condition, $"...")`: nothing is put together unless it fails.</summary>
    public struct AssertInterpolatedStringHandler__of__Debug
    {
        StringBuilder text;
        public AssertInterpolatedStringHandler__of__Debug(int literalLength, int formattedCount, bool condition, out bool shouldAppend) { shouldAppend = !condition; text = condition ? null : new StringBuilder(); }
        internal string Take() { string s = text?.ToString() ?? ""; text = null; return s; }
        internal static void Aligned(StringBuilder to, string s, int alignment) => to.Append(alignment > 0 ? s.PadLeft(alignment) : s.PadRight(-alignment));
        internal static string Shown<T>(T value, string format) => (value is IFormattable f ? f.ToString(format, null) : value?.ToString()) ?? "";
        public void AppendLiteral(string value) => text.Append(value);
        public void AppendFormatted<T>(T value) => text.Append(Shown(value, null));
        public void AppendFormatted<T>(T value, string format) => text.Append(Shown(value, format));
        public void AppendFormatted<T>(T value, int alignment) => Aligned(text, Shown(value, null), alignment);
        public void AppendFormatted<T>(T value, int alignment, string format) => Aligned(text, Shown(value, format), alignment);
        public void AppendFormatted(ReadOnlySpan<char> value) => text.Append(value.ToString());
        public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string format = null) => Aligned(text, value.ToString(), alignment);
        public void AppendFormatted(string value) => text.Append(value);
        public void AppendFormatted(string value, int alignment = 0, string format = null) => Aligned(text, value ?? "", alignment);
        public void AppendFormatted(object value, int alignment = 0, string format = null) => Aligned(text, Shown(value, format), alignment);
    }

    /// <summary>`Debug.WriteIf(condition, $"...")`.</summary>
    public struct WriteIfInterpolatedStringHandler__of__Debug
    {
        StringBuilder text;
        public WriteIfInterpolatedStringHandler__of__Debug(int literalLength, int formattedCount, bool condition, out bool shouldAppend) { shouldAppend = condition; text = condition ? new StringBuilder() : null; }
        internal string Take() { string s = text?.ToString() ?? ""; text = null; return s; }
        static void Aligned(StringBuilder to, string s, int alignment) => AssertInterpolatedStringHandler__of__Debug.Aligned(to, s, alignment);
        static string Shown<T>(T value, string format) => AssertInterpolatedStringHandler__of__Debug.Shown(value, format);
        public void AppendLiteral(string value) => text.Append(value);
        public void AppendFormatted<T>(T value) => text.Append(Shown(value, null));
        public void AppendFormatted<T>(T value, string format) => text.Append(Shown(value, format));
        public void AppendFormatted<T>(T value, int alignment) => Aligned(text, Shown(value, null), alignment);
        public void AppendFormatted<T>(T value, int alignment, string format) => Aligned(text, Shown(value, format), alignment);
        public void AppendFormatted(ReadOnlySpan<char> value) => text.Append(value.ToString());
        public void AppendFormatted(ReadOnlySpan<char> value, int alignment = 0, string format = null) => Aligned(text, value.ToString(), alignment);
        public void AppendFormatted(string value) => text.Append(value);
        public void AppendFormatted(string value, int alignment = 0, string format = null) => Aligned(text, value ?? "", alignment);
        public void AppendFormatted(object value, int alignment = 0, string format = null) => Aligned(text, Shown(value, format), alignment);
    }
}

namespace RustBCL.Further
{
    static class System_Diagnostics_Debug
    {
        static DebugProvider provider = new();
        [ThreadStatic] static int level;
        static int size = 4;

        public static DebugProvider SetProvider(DebugProvider value) { ArgumentNullException.ThrowIfNull(value); var old = provider; provider = value; return old; }
        public static bool get_AutoFlush() => true;
        public static void set_AutoFlush(bool value) { }
        public static int get_IndentLevel() => level;
        public static void set_IndentLevel(int value) { level = value < 0 ? 0 : value; provider.OnIndentLevelChanged(level); }
        public static int get_IndentSize() => size;
        public static void set_IndentSize(int value) { size = value < 0 ? 0 : value; provider.OnIndentSizeChanged(size); }
        public static void Indent() => set_IndentLevel(level + 1);
        public static void Unindent() => set_IndentLevel(level - 1);
        public static void Close() { }
        public static void Flush() { }

        public static void Assert(bool condition) { if (!condition) Fail("", ""); }
        public static void Assert(bool condition, string message) { if (!condition) Fail(message, ""); }
        public static void Assert(bool condition, ref AssertInterpolatedStringHandler__of__Debug message) { if (!condition) Fail(message.Take(), ""); }
        public static void Assert(bool condition, string message, string detailMessage) { if (!condition) Fail(message, detailMessage); }
        public static void Assert(bool condition, ref AssertInterpolatedStringHandler__of__Debug message, ref AssertInterpolatedStringHandler__of__Debug detailMessage) { if (!condition) Fail(message.Take(), detailMessage.Take()); }
        public static void Assert(bool condition, string message, string detailMessageFormat, object[] args) { if (!condition) Fail(message, string.Format(detailMessageFormat, args)); }
        public static void Fail(string message) => provider.Fail(message, "");
        public static void Fail(string message, string detailMessage) => provider.Fail(message, detailMessage);
        internal static void ContractFailure(string message, string detailMessage, string failureKindMessage) => provider.Fail(message, detailMessage);

        public static void Print(string message) => provider.WriteLine(message);
        public static void Print(string format, object[] args) => provider.WriteLine(string.Format(null, format, args));
        public static void Write(string message) => provider.Write(message);
        public static void Write(object value) => provider.Write(value?.ToString());
        public static void Write(string message, string category) => provider.Write(category == null ? message : category + ": " + message);
        public static void Write(object value, string category) => Write(value?.ToString(), category);
        public static void WriteLine(string message) => provider.WriteLine(message);
        public static void WriteLine(object value) => provider.WriteLine(value?.ToString());
        public static void WriteLine(string message, string category) => provider.WriteLine(category == null ? message : category + ": " + message);
        public static void WriteLine(object value, string category) => WriteLine(value?.ToString(), category);
        public static void WriteLine(string format, object[] args) => provider.WriteLine(string.Format(null, format, args));
        public static void WriteIf(bool condition, string message) { if (condition) Write(message); }
        public static void WriteIf(bool condition, object value) { if (condition) Write(value); }
        public static void WriteIf(bool condition, string message, string category) { if (condition) Write(message, category); }
        public static void WriteIf(bool condition, object value, string category) { if (condition) Write(value, category); }
        public static void WriteIf(bool condition, ref WriteIfInterpolatedStringHandler__of__Debug message) { if (condition) Write(message.Take()); }
        public static void WriteIf(bool condition, ref WriteIfInterpolatedStringHandler__of__Debug message, string category) { if (condition) Write(message.Take(), category); }
        public static void WriteLineIf(bool condition, string message) { if (condition) WriteLine(message); }
        public static void WriteLineIf(bool condition, object value) { if (condition) WriteLine(value); }
        public static void WriteLineIf(bool condition, string message, string category) { if (condition) WriteLine(message, category); }
        public static void WriteLineIf(bool condition, object value, string category) { if (condition) WriteLine(value, category); }
        public static void WriteLineIf(bool condition, ref WriteIfInterpolatedStringHandler__of__Debug message) { if (condition) WriteLine(message.Take()); }
        public static void WriteLineIf(bool condition, ref WriteIfInterpolatedStringHandler__of__Debug message, string category) { if (condition) WriteLine(message.Take(), category); }
    }
}
