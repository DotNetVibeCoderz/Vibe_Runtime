// Types other assemblies of RustBCL are laid out with: a base class, an
// interface or an enum a field holds. They live here because an assembly is
// loaded after everything its own types are shaped by, so those references may
// not go round in a circle (`Loader::circular_shapes`, checked by a test).

namespace System.Threading
{
    public interface ITimer : IDisposable, IAsyncDisposable
    {
        bool Change(TimeSpan dueTime, TimeSpan period);
    }
}

namespace System.Collections.Generic
{
    public interface IAlternateEqualityComparer<in TAlternate, T> where TAlternate : allows ref struct where T : allows ref struct
    {
        bool Equals(TAlternate alternate, T other);
        int GetHashCode(TAlternate alternate);
        T Create(TAlternate alternate);
    }
}

namespace System.Security
{
    public enum PartialTrustVisibilityLevel { VisibleToAllHosts = 0, NotVisibleByDefault = 1 }
    public enum SecurityCriticalScope { Explicit = 0, Everything = 1 }
    public enum SecurityRuleSet : byte { None = 0, Level1 = 1, Level2 = 2 }
}
