// ParallelOptions and ParallelLoopResult. Parallel.For itself is native; the
// options only cap the parallelism, which the runtime decides anyway.
#nullable disable
namespace System.Threading.Tasks
{
    public class ParallelOptions
    {
        public int MaxDegreeOfParallelism { get; set; } = -1;
        public CancellationToken CancellationToken { get; set; }
        public TaskScheduler TaskScheduler { get; set; }
    }

    public struct ParallelLoopResult
    {
        private bool _incomplete;
        public bool IsCompleted => !_incomplete;
        public long? LowestBreakIteration => null;
    }
}
