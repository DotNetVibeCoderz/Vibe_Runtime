namespace System
{
    /// <summary>A pattern begun and finished in two calls. Tasks are what this
    /// runtime has instead: a delegate's own BeginInvoke is not supported, as in
    /// .NET.</summary>
    public interface IAsyncResult
    {
        object AsyncState { get; }
        System.Threading.WaitHandle AsyncWaitHandle { get; }
        bool CompletedSynchronously { get; }
        bool IsCompleted { get; }
    }

    public delegate void AsyncCallback(IAsyncResult ar);
}

namespace System.Threading.Tasks.Sources
{
    /// <summary>What a value task gives its source to call.</summary>
    static class SourceWait
    {
        public static Action<object> Then { get; } = Finish;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        static extern void Finish(object state);
    }
}
