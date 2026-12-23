using System;
using System.Collections;
using System.Reflection;
using System.Xml.Serialization;

namespace RustBCL.Members
{
    /// <summary>
    /// How the reflection-based XmlSerializer sets a member (see `redirect` in
    /// tools/dotnet-library/library.txt).
    /// </summary>
    public static class XmlMember
    {
        public static void Set(PropertyInfo property, object target, object value)
        {
            if (!Added(property.CanRead ? property.GetValue(target) : null, value)) property.SetValue(target, value);
        }

        public static void Set(FieldInfo field, object target, object value)
        {
            if (!Added(field.GetValue(target), value)) field.SetValue(target, value);
        }

        /// <summary>An element that is not the one asked for: "<Nope xmlns=''> was not expected."</summary>
        public static Exception Unknown(XmlSerializationReader reader)
        {
            foreach (MethodInfo m in typeof(XmlSerializationReader).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
                if (m.Name == "CreateUnknownNodeException" && m.GetParameters().Length == 0) throw (Exception)m.Invoke(reader, null);
            throw new InvalidOperationException();
        }

        // A collection that is there already gets the elements.
        static bool Added(object there, object read)
        {
            if (there == null || ReferenceEquals(there, read) || there is System.Array || there is string || read is string || read is not IEnumerable elements) return false;
            if (there is IList list)
            {
                foreach (object element in elements) list.Add(element);
                return true;
            }
            if (there is not IEnumerable) return false;
            MethodInfo add = null;
            foreach (MethodInfo m in there.GetType().GetMethods()) if (m.Name == "Add" && m.GetParameters().Length == 1) add = m;
            if (add == null) return false;
            foreach (object element in elements) add.Invoke(there, new[] { element });
            return true;
        }
    }
}
