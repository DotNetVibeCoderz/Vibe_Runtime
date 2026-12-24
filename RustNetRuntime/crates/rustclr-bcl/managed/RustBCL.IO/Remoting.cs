namespace System
{
    /// <summary>The base of streams, wait handles and System.Drawing's handle
    /// types (there is no remoting; this is just the type). It lives here
    /// because the assembly with the streams is under those with the others.</summary>
    public abstract class MarshalByRefObject
    {
        protected MarshalByRefObject() { }
        public object GetLifetimeService() => throw new PlatformNotSupportedException("Remoting is not supported.");
        public virtual object InitializeLifetimeService() => throw new PlatformNotSupportedException("Remoting is not supported.");
    }
}
