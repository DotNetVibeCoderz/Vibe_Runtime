// System.Threading.SpinWait in C#: spin a few rounds, then give the CPU away.
#nullable disable
namespace System.Threading
{
    public struct SpinWait
    {
        private const int YieldThreshold = 10;
        private int _count;

        public int Count => _count;
        public bool NextSpinWillYield => _count >= YieldThreshold;

        public void SpinOnce() => SpinOnce(20);

        public void SpinOnce(int sleep1Threshold)
        {
            if (_count >= YieldThreshold)
            {
                Thread.Yield();
            }
            _count = _count == int.MaxValue ? YieldThreshold : _count + 1;
        }

        public void Reset() => _count = 0;

        public static void SpinUntil(Func<bool> condition)
        {
            SpinUntil(condition, Timeout.Infinite);
        }

        public static bool SpinUntil(Func<bool> condition, TimeSpan timeout) => SpinUntil(condition, (int)timeout.TotalMilliseconds);

        public static bool SpinUntil(Func<bool> condition, int millisecondsTimeout)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            long start = Environment.TickCount64;
            var spinner = new SpinWait();
            while (!condition())
            {
                if (millisecondsTimeout == 0) return false;
                spinner.SpinOnce();
                if (millisecondsTimeout != Timeout.Infinite && Environment.TickCount64 - start >= millisecondsTimeout) return false;
            }
            return true;
        }
    }
}
