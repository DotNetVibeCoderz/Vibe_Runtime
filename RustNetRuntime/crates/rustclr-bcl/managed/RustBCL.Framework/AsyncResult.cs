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
