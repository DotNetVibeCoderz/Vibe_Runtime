// System.Resources.ResourceManager without the .resources reader: every lookup
// answers null, and the SR classes compilers generate then show the resource
// key itself (their GetResourceString falls back to it).
#nullable disable
using System.Globalization;
using System.Reflection;

namespace System.Resources
{
    public class ResourceManager
    {
        public ResourceManager(Type resourceSource) { BaseName = resourceSource?.Name; }
        public ResourceManager(string baseName, Assembly assembly) { BaseName = baseName; }
        public ResourceManager(string baseName, Assembly assembly, Type usingResourceSet) { BaseName = baseName; }

        public virtual string BaseName { get; }
        public virtual bool IgnoreCase { get; set; }

        public virtual string GetString(string name) => null;
        public virtual string GetString(string name, CultureInfo culture) => null;
        public virtual object GetObject(string name) => null;
        public virtual object GetObject(string name, CultureInfo culture) => null;
        public virtual void ReleaseAllResources() { }
    }
}
