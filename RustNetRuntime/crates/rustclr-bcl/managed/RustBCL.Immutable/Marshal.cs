using System.Collections.Immutable;

namespace System.Runtime.InteropServices
{
    /// <summary>Wraps an array as an ImmutableArray (and back) without copying, as on .NET.</summary>
    public static class ImmutableCollectionsMarshal
    {
        public static ImmutableArray<T> AsImmutableArray<T>(T[] array) => new ImmutableArray<T>(array);
        public static T[] AsArray<T>(ImmutableArray<T> array) => array.array;
    }
}
