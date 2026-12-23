// The lighter wait primitives: ManualResetEventSlim, CountdownEvent, Barrier,
// ReaderWriterLockSlim and PeriodicTimer, over Monitor.

using System.Collections.Generic;
using System.Threading.Tasks;

namespace System.Threading
{
    static class Waits
    {
        internal static int Millis(TimeSpan timeout)
        {
            long ms = (long)timeout.TotalMilliseconds;
            if (ms < -1 || ms > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(timeout));
            return (int)ms;
        }

        /// <summary>Waits on <paramref name="gate"/>, which is held, until <paramref name="done"/>.</summary>
        internal static bool Until(object gate, Func<bool> done, int millisecondsTimeout, CancellationToken cancel)
        {
            if (millisecondsTimeout < -1) throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
            cancel.ThrowIfCancellationRequested();
            long end = Environment.TickCount64 + millisecondsTimeout;
            while (!done())
            {
                int slice = cancel.CanBeCanceled ? 20 : Timeout.Infinite;
                if (millisecondsTimeout >= 0)
                {
                    long left = end - Environment.TickCount64;
                    if (left <= 0) return false;
                    if (slice < 0 || left < slice) slice = (int)left;
                }
                Monitor.Wait(gate, slice);
                cancel.ThrowIfCancellationRequested();
            }
            return true;
        }
    }

    public class ManualResetEventSlim : IDisposable
    {
        readonly object _gate = new object();
        volatile bool _set;
        bool _disposed;
        ManualResetEvent _handle;

        public ManualResetEventSlim() { }
        public ManualResetEventSlim(bool initialState) { _set = initialState; }
        public ManualResetEventSlim(bool initialState, int spinCount) { _set = initialState; SpinCount = spinCount; }

        public bool IsSet => _set;
        public int SpinCount { get; }

        public WaitHandle WaitHandle
        {
            get
            {
                Living();
                lock (_gate) return _handle ??= new ManualResetEvent(_set);
            }
        }

        void Living() { if (_disposed) throw new ObjectDisposedException(nameof(ManualResetEventSlim)); }

        public void Set()
        {
            lock (_gate)
            {
                _set = true;
                _handle?.Set();
                Monitor.PulseAll(_gate);
            }
        }

        public void Reset()
        {
            Living();
            lock (_gate)
            {
                _set = false;
                _handle?.Reset();
            }
        }

        public void Wait() => Wait(Timeout.Infinite, default);
        public void Wait(CancellationToken cancellationToken) => Wait(Timeout.Infinite, cancellationToken);
        public bool Wait(int millisecondsTimeout) => Wait(millisecondsTimeout, default);
        public bool Wait(TimeSpan timeout) => Wait(Waits.Millis(timeout), default);
        public bool Wait(TimeSpan timeout, CancellationToken cancellationToken) => Wait(Waits.Millis(timeout), cancellationToken);
        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            Living();
            cancellationToken.ThrowIfCancellationRequested();
            if (_set) return true;
            lock (_gate) return Waits.Until(_gate, () => _set, millisecondsTimeout, cancellationToken);
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { _disposed = true; }
    }

    public class CountdownEvent : IDisposable
    {
        readonly ManualResetEventSlim _done;
        readonly object _gate = new object();
        int _count;

        public CountdownEvent(int initialCount)
        {
            if (initialCount < 0) throw new ArgumentOutOfRangeException(nameof(initialCount));
            InitialCount = _count = initialCount;
            _done = new ManualResetEventSlim(initialCount == 0);
        }

        public int InitialCount { get; private set; }
        public int CurrentCount { get { lock (_gate) return _count; } }
        public bool IsSet => CurrentCount == 0;
        public WaitHandle WaitHandle => _done.WaitHandle;

        public bool Signal() => Signal(1);
        public bool Signal(int signalCount)
        {
            if (signalCount <= 0) throw new ArgumentOutOfRangeException(nameof(signalCount));
            lock (_gate)
            {
                if (_count < signalCount) throw new InvalidOperationException("Invalid attempt made to decrement the event's count below zero.");
                _count -= signalCount;
                if (_count != 0) return false;
                _done.Set();
                return true;
            }
        }

        public void AddCount() => AddCount(1);
        public void AddCount(int signalCount)
        {
            if (!TryAddCount(signalCount)) throw new InvalidOperationException("The event is already signaled and cannot be incremented.");
        }
        public bool TryAddCount() => TryAddCount(1);
        public bool TryAddCount(int signalCount)
        {
            if (signalCount <= 0) throw new ArgumentOutOfRangeException(nameof(signalCount));
            lock (_gate)
            {
                if (_count == 0) return false;
                _count = checked(_count + signalCount);
                return true;
            }
        }

        public void Reset() => Reset(InitialCount);
        public void Reset(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            lock (_gate)
            {
                InitialCount = _count = count;
                if (count == 0) _done.Set(); else _done.Reset();
            }
        }

        public void Wait() => _done.Wait();
        public void Wait(CancellationToken cancellationToken) => _done.Wait(cancellationToken);
        public bool Wait(int millisecondsTimeout) => _done.Wait(millisecondsTimeout);
        public bool Wait(TimeSpan timeout) => _done.Wait(timeout);
        public bool Wait(int millisecondsTimeout, CancellationToken cancellationToken) => _done.Wait(millisecondsTimeout, cancellationToken);
        public bool Wait(TimeSpan timeout, CancellationToken cancellationToken) => _done.Wait(timeout, cancellationToken);

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { if (disposing) _done.Dispose(); }
    }

    public class BarrierPostPhaseException : Exception
    {
        public BarrierPostPhaseException() : this((string)null) { }
        public BarrierPostPhaseException(string message) : base(message ?? "The postPhaseAction failed with an exception.") { }
        public BarrierPostPhaseException(Exception innerException) : this(null, innerException) { }
        public BarrierPostPhaseException(string message, Exception innerException) : base(message ?? "The postPhaseAction failed with an exception.", innerException) { }
    }

    public class Barrier : IDisposable
    {
        readonly object _gate = new object();
        readonly Action<Barrier> _after;
        int _participants, _arrived;
        long _phase;
        Exception _failed;

        public Barrier(int participantCount) : this(participantCount, null) { }
        public Barrier(int participantCount, Action<Barrier> postPhaseAction)
        {
            if (participantCount < 0 || participantCount > short.MaxValue) throw new ArgumentOutOfRangeException(nameof(participantCount));
            _participants = participantCount;
            _after = postPhaseAction;
        }

        public int ParticipantCount { get { lock (_gate) return _participants; } }
        public int ParticipantsRemaining { get { lock (_gate) return _participants - _arrived; } }
        public long CurrentPhaseNumber { get { lock (_gate) return _phase; } }

        public long AddParticipant() => AddParticipants(1);
        public long AddParticipants(int participantCount)
        {
            if (participantCount < 1) throw new ArgumentOutOfRangeException(nameof(participantCount));
            lock (_gate) { _participants += participantCount; return _phase; }
        }

        public void RemoveParticipant() => RemoveParticipants(1);
        public void RemoveParticipants(int participantCount)
        {
            if (participantCount < 1) throw new ArgumentOutOfRangeException(nameof(participantCount));
            lock (_gate)
            {
                if (_participants < participantCount) throw new ArgumentOutOfRangeException(nameof(participantCount));
                _participants -= participantCount;
                if (_arrived > 0 && _arrived >= _participants) Finish();
            }
        }

        void Finish()
        {
            _failed = null;
            if (_after != null)
            {
                try { _after(this); }
                catch (Exception e) { _failed = e; }
            }
            _arrived = 0;
            _phase++;
            Monitor.PulseAll(_gate);
        }

        public void SignalAndWait() => SignalAndWait(Timeout.Infinite, default);
        public void SignalAndWait(CancellationToken cancellationToken) => SignalAndWait(Timeout.Infinite, cancellationToken);
        public bool SignalAndWait(int millisecondsTimeout) => SignalAndWait(millisecondsTimeout, default);
        public bool SignalAndWait(TimeSpan timeout) => SignalAndWait(Waits.Millis(timeout), default);
        public bool SignalAndWait(TimeSpan timeout, CancellationToken cancellationToken) => SignalAndWait(Waits.Millis(timeout), cancellationToken);
        public bool SignalAndWait(int millisecondsTimeout, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_participants == 0) throw new InvalidOperationException("The barrier has no registered participants.");
                long phase = _phase;
                _arrived++;
                if (_arrived == _participants) Finish();
                else
                {
                    bool here = false;
                    try { here = Waits.Until(_gate, () => _phase != phase, millisecondsTimeout, cancellationToken); }
                    finally { if (!here && _phase == phase) _arrived--; }
                    if (!here) return false;
                }
                if (_failed != null) throw new BarrierPostPhaseException(_failed);
                return true;
            }
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }

    public enum LockRecursionPolicy { NoRecursion = 0, SupportsRecursion = 1 }

    public class LockRecursionException : Exception
    {
        public LockRecursionException() { }
        public LockRecursionException(string message) : base(message) { }
        public LockRecursionException(string message, Exception innerException) : base(message, innerException) { }
    }

    /// <summary>Many readers or one writer; a waiting writer goes before new readers.</summary>
    public class ReaderWriterLockSlim : IDisposable
    {
        readonly object _gate = new object();
        // How often each thread holds it for reading.
        readonly Dictionary<int, int> _readers = new Dictionary<int, int>();
        int _writer = -1, _writes, _upgrader = -1, _upgrades, _waitingWriters;

        public ReaderWriterLockSlim() : this(LockRecursionPolicy.NoRecursion) { }
        public ReaderWriterLockSlim(LockRecursionPolicy recursionPolicy) { RecursionPolicy = recursionPolicy; }

        public LockRecursionPolicy RecursionPolicy { get; }

        static int Me => Environment.CurrentManagedThreadId;
        bool Nested => RecursionPolicy == LockRecursionPolicy.SupportsRecursion;

        public bool IsReadLockHeld => RecursiveReadCount > 0;
        public bool IsWriteLockHeld => RecursiveWriteCount > 0;
        public bool IsUpgradeableReadLockHeld => RecursiveUpgradeCount > 0;
        public int CurrentReadCount { get { lock (_gate) return _readers.Count + (_upgrades > 0 ? 1 : 0); } }
        public int RecursiveReadCount { get { lock (_gate) return _readers.TryGetValue(Me, out int n) ? n : 0; } }
        public int RecursiveWriteCount { get { lock (_gate) return _writer == Me ? _writes : 0; } }
        public int RecursiveUpgradeCount { get { lock (_gate) return _upgrader == Me ? _upgrades : 0; } }
        public int WaitingWriteCount { get { lock (_gate) return _waitingWriters; } }

        static Exception Again(string kind) => new LockRecursionException("Recursive " + kind + " lock acquisitions not allowed in this mode.");

        public void EnterReadLock() => TryEnterReadLock(Timeout.Infinite);
        public bool TryEnterReadLock(TimeSpan timeout) => TryEnterReadLock(Waits.Millis(timeout));
        public bool TryEnterReadLock(int millisecondsTimeout)
        {
            int me = Me;
            lock (_gate)
            {
                _readers.TryGetValue(me, out int held);
                if (!Nested)
                {
                    if (_writer == me) throw new LockRecursionException("A read lock may not be acquired with the write lock held in this mode.");
                    if (held > 0) throw Again("read");
                }
                bool inside = held > 0 || _writer == me || _upgrader == me;
                if (!Waits.Until(_gate, () => _writer == me || _writer < 0 && (inside || _waitingWriters == 0), millisecondsTimeout, default)) return false;
                _readers[me] = held + 1;
                return true;
            }
        }

        public void ExitReadLock()
        {
            lock (_gate)
            {
                if (!_readers.TryGetValue(Me, out int held)) throw new SynchronizationLockException("The read lock is being released without being held.");
                if (held == 1) _readers.Remove(Me); else _readers[Me] = held - 1;
                Monitor.PulseAll(_gate);
            }
        }

        public void EnterUpgradeableReadLock() => TryEnterUpgradeableReadLock(Timeout.Infinite);
        public bool TryEnterUpgradeableReadLock(TimeSpan timeout) => TryEnterUpgradeableReadLock(Waits.Millis(timeout));
        public bool TryEnterUpgradeableReadLock(int millisecondsTimeout)
        {
            int me = Me;
            lock (_gate)
            {
                if (_upgrader == me && !Nested) throw Again("upgradeable");
                if (_writer == me && !Nested) throw new LockRecursionException("Upgradeable lock may not be acquired with write lock held in this mode. Acquiring Upgradeable lock gives the ability to read along with an option to upgrade to a writer.");
                if (_readers.ContainsKey(me) && _upgrader != me) throw new LockRecursionException("Upgradeable lock may not be acquired with read lock held.");
                if (!Waits.Until(_gate, () => (_upgrader < 0 || _upgrader == me) && (_writer < 0 || _writer == me), millisecondsTimeout, default)) return false;
                _upgrader = me;
                _upgrades++;
                return true;
            }
        }

        public void ExitUpgradeableReadLock()
        {
            lock (_gate)
            {
                if (_upgrader != Me) throw new SynchronizationLockException("The upgradeable lock is being released without being held.");
                if (--_upgrades == 0) _upgrader = -1;
                Monitor.PulseAll(_gate);
            }
        }

        public void EnterWriteLock() => TryEnterWriteLock(Timeout.Infinite);
        public bool TryEnterWriteLock(TimeSpan timeout) => TryEnterWriteLock(Waits.Millis(timeout));
        public bool TryEnterWriteLock(int millisecondsTimeout)
        {
            int me = Me;
            lock (_gate)
            {
                if (_writer == me)
                {
                    if (!Nested) throw Again("write");
                    _writes++;
                    return true;
                }
                if (_readers.ContainsKey(me) && _upgrader != me) throw new LockRecursionException("Write lock may not be acquired with read lock held. This pattern is prone to deadlocks. Please ensure that read locks are released before taking a write lock. If an upgrade is necessary, use an upgrade lock in place of the read lock.");
                _waitingWriters++;
                try
                {
                    // An upgrade waits for the other readers only.
                    if (!Waits.Until(_gate, () => _writer < 0 && (_upgrader < 0 || _upgrader == me) && (_readers.Count == 0 || _readers.Count == 1 && _readers.ContainsKey(me)), millisecondsTimeout, default)) return false;
                }
                finally
                {
                    _waitingWriters--;
                    if (_waitingWriters == 0) Monitor.PulseAll(_gate);
                }
                _writer = me;
                _writes = 1;
                return true;
            }
        }

        public void ExitWriteLock()
        {
            lock (_gate)
            {
                if (_writer != Me) throw new SynchronizationLockException("The write lock is being released without being held.");
                if (--_writes == 0) _writer = -1;
                Monitor.PulseAll(_gate);
            }
        }

        public void Dispose()
        {
            if (_writes > 0 || _upgrades > 0 || _readers.Count > 0 || _waitingWriters > 0)
                throw new SynchronizationLockException("The lock is being disposed while still being used. It either is being held by a thread and/or has active waiters waiting to acquire the lock.");
        }
    }

    /// <summary>A tick for each await; ticks nobody waited for count as one.</summary>
    public sealed class PeriodicTimer : IDisposable
    {
        readonly object _gate = new object();
        readonly Timer _timer;
        TimeSpan _period;
        TaskCompletionSource<bool> _waiter;
        bool _ticked, _stopped;

        public PeriodicTimer(TimeSpan period)
        {
            long ms = (long)period.TotalMilliseconds;
            if (ms < 1 && ms != -1) throw new ArgumentOutOfRangeException(nameof(period));
            _period = period;
            _timer = new Timer(_ => Tick(), null, period, period);
        }

        public TimeSpan Period
        {
            get => _period;
            set
            {
                _period = value;
                _timer.Change(value, value);
            }
        }

        void Tick()
        {
            TaskCompletionSource<bool> waiter;
            lock (_gate)
            {
                waiter = _waiter;
                _waiter = null;
                if (waiter == null) _ticked = true;
            }
            waiter?.TrySetResult(true);
        }

        public ValueTask<bool> WaitForNextTickAsync(CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool> waiter;
            lock (_gate)
            {
                if (_waiter != null) throw new InvalidOperationException("The PeriodicTimer may only be used by one consumer at a time.");
                if (cancellationToken.IsCancellationRequested) return new ValueTask<bool>(Task.FromCanceled<bool>(cancellationToken));
                if (_stopped) return new ValueTask<bool>(false);
                if (_ticked)
                {
                    _ticked = false;
                    return new ValueTask<bool>(true);
                }
                _waiter = waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            if (cancellationToken.CanBeCanceled)
            {
                var registration = cancellationToken.Register(() =>
                {
                    lock (_gate) if (_waiter == waiter) _waiter = null;
                    waiter.TrySetCanceled(cancellationToken);
                });
                waiter.Task.ContinueWith(_ => registration.Dispose());
            }
            return new ValueTask<bool>(waiter.Task);
        }

        public void Dispose()
        {
            TaskCompletionSource<bool> waiter;
            lock (_gate)
            {
                _stopped = true;
                waiter = _waiter;
                _waiter = null;
            }
            _timer.Dispose();
            waiter?.TrySetResult(false);
        }
    }
}
