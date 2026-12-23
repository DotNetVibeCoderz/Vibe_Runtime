using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Threading.Tasks
{
    public class ParallelOptions
    {
        int most = -1;
        public TaskScheduler TaskScheduler { get; set; } = TaskScheduler.Default;
        public CancellationToken CancellationToken { get; set; }
        public int MaxDegreeOfParallelism
        {
            get => most;
            set { if (value == 0 || value < -1) throw new ArgumentOutOfRangeException(nameof(MaxDegreeOfParallelism)); most = value; }
        }
    }

    public struct ParallelLoopResult
    {
        internal bool done;
        internal long? lowest;
        public bool IsCompleted => done;
        public long? LowestBreakIteration => lowest;
    }

    /// <summary>What a body can say of the loop it is in.</summary>
    public class ParallelLoopState
    {
        internal readonly Loop Loop;
        internal long Here;
        internal ParallelLoopState(Loop loop) { Loop = loop; }
        public bool IsStopped => Loop.Stopped;
        public bool IsExceptional => Loop.Failed;
        public long? LowestBreakIteration => Loop.Broken ? Interlocked.Read(ref Loop.Lowest) : null;
        public bool ShouldExitCurrentIteration => Loop.Stopped || Loop.Failed || Loop.Broken && Here > Interlocked.Read(ref Loop.Lowest);

        public void Stop()
        {
            if (Loop.Broken) throw new InvalidOperationException("Stop was called after Break was called.");
            Loop.Stopped = true;
        }

        public void Break()
        {
            if (Loop.Stopped) throw new InvalidOperationException("Break was called after Stop was called.");
            lock (Loop) if (Here < Loop.Lowest) Interlocked.Exchange(ref Loop.Lowest, Here);
            Loop.Broken = true;
        }
    }

    /// <summary>A loop while it runs: threads take a stretch of it at a time until none is left.</summary>
    sealed class Loop
    {
        internal volatile bool Stopped, Broken, Failed;
        internal long Lowest = long.MaxValue;
        long next;
        List<Exception> errors;

        internal void Fail(Exception e)
        {
            lock (this) (errors ??= new List<Exception>()).Add(e);
            Failed = true;
        }

        internal void Throw() { if (errors != null) throw new AggregateException(errors); }

        /// <summary>One turn. Without a local value <typeparamref name="TLocal"/> is an int nobody looks at.</summary>
        internal delegate TLocal Turn<TLocal>(long i, ParallelLoopState state, TLocal local);

        internal static ParallelLoopResult Run<TLocal>(long from, long to, ParallelOptions options, bool says, Func<TLocal> init, Turn<TLocal> body, Action<TLocal> last)
        {
            var token = options?.CancellationToken ?? default;
            token.ThrowIfCancellationRequested();
            if (from >= to) return new ParallelLoopResult { done = true };
            long count = to - from;
            int threads = Environment.ProcessorCount;
            if (options?.MaxDegreeOfParallelism > 0) threads = options.MaxDegreeOfParallelism;
            if (threads > count) threads = (int)count;
            long stretch = Math.Max(1, count / (threads * 16L));
            var loop = new Loop { next = from };

            void Part(int _)
            {
                var state = says ? new ParallelLoopState(loop) : null;
                TLocal local = default;
                bool made = false;
                try
                {
                    while (!loop.Stopped && !loop.Failed && !token.IsCancellationRequested)
                    {
                        long i = Interlocked.Add(ref loop.next, stretch) - stretch, end = Math.Min(to, i + stretch);
                        if (i >= to || i < from) break;
                        if (!made) { made = true; if (init != null) local = init(); }
                        for (; i < end; i++)
                        {
                            if (says)
                            {
                                if (loop.Stopped || loop.Failed || loop.Broken && i > Interlocked.Read(ref loop.Lowest)) break;
                                state.Here = i;
                            }
                            local = body(i, state, local);
                        }
                        if (loop.Broken && i > Interlocked.Read(ref loop.Lowest)) break;
                    }
                }
                catch (Exception e) { loop.Fail(e); }
                if (!made || last == null) return;
                try { last(local); } catch (Exception e) { loop.Fail(e); }
            }

            if (threads == 1) Part(0); else RustBCL.Further.Known.Run(Part, threads);
            if (loop.errors != null)
            {
                // The token's own exception is what the caller asked for.
                if (token.IsCancellationRequested && loop.errors.TrueForAll(e => e is OperationCanceledException o && o.CancellationToken == token)) throw new OperationCanceledException(token);
                throw new AggregateException(loop.errors);
            }
            token.ThrowIfCancellationRequested();
            return new ParallelLoopResult { done = !loop.Stopped && !loop.Broken, lowest = loop.Broken ? loop.Lowest : null };
        }
    }

    public static class Parallel
    {
        static void Need(object o, string name) { if (o == null) throw new ArgumentNullException(name); }

        public static void Invoke(params Action[] actions) => Invoke(new ParallelOptions(), actions);

        public static void Invoke(ParallelOptions parallelOptions, params Action[] actions)
        {
            Need(actions, nameof(actions));
            Need(parallelOptions, nameof(parallelOptions));
            foreach (var a in actions) if (a == null) throw new ArgumentException("One of the actions was null.");
            var loop = new Loop();
            // Every action runs, whatever another did.
            Loop.Run<int>(0, actions.Length, parallelOptions, false, null, (i, _, _) => { try { actions[i](); } catch (Exception e) { loop.Fail(e); } return 0; }, null);
            loop.Throw();
        }

        public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int> body) { Need(body, nameof(body)); return Loop.Run<int>(fromInclusive, toExclusive, null, false, null, (i, _, _) => { body((int)i); return 0; }, null); }
        public static ParallelLoopResult For(long fromInclusive, long toExclusive, Action<long> body) { Need(body, nameof(body)); return Loop.Run<int>(fromInclusive, toExclusive, null, false, null, (i, _, _) => { body(i); return 0; }, null); }
        public static ParallelLoopResult For(int fromInclusive, int toExclusive, ParallelOptions parallelOptions, Action<int> body) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(fromInclusive, toExclusive, parallelOptions, false, null, (i, _, _) => { body((int)i); return 0; }, null); }
        public static ParallelLoopResult For(long fromInclusive, long toExclusive, ParallelOptions parallelOptions, Action<long> body) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(fromInclusive, toExclusive, parallelOptions, false, null, (i, _, _) => { body(i); return 0; }, null); }
        public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int, ParallelLoopState> body) { Need(body, nameof(body)); return Loop.Run<int>(fromInclusive, toExclusive, null, true, null, (i, s, _) => { body((int)i, s); return 0; }, null); }
        public static ParallelLoopResult For(long fromInclusive, long toExclusive, Action<long, ParallelLoopState> body) { Need(body, nameof(body)); return Loop.Run<int>(fromInclusive, toExclusive, null, true, null, (i, s, _) => { body(i, s); return 0; }, null); }
        public static ParallelLoopResult For(int fromInclusive, int toExclusive, ParallelOptions parallelOptions, Action<int, ParallelLoopState> body) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(fromInclusive, toExclusive, parallelOptions, true, null, (i, s, _) => { body((int)i, s); return 0; }, null); }
        public static ParallelLoopResult For(long fromInclusive, long toExclusive, ParallelOptions parallelOptions, Action<long, ParallelLoopState> body) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(fromInclusive, toExclusive, parallelOptions, true, null, (i, s, _) => { body(i, s); return 0; }, null); }

        static ParallelLoopResult Local<TLocal>(long from, long to, ParallelOptions options, Func<TLocal> init, Loop.Turn<TLocal> body, Action<TLocal> last)
        {
            Need(init, "localInit");
            Need(last, "localFinally");
            return Loop.Run(from, to, options, true, init, body, last);
        }

        public static ParallelLoopResult For<TLocal>(int fromInclusive, int toExclusive, Func<TLocal> localInit, Func<int, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) { Need(body, nameof(body)); return Local(fromInclusive, toExclusive, null, localInit, (i, s, l) => body((int)i, s, l), localFinally); }
        public static ParallelLoopResult For<TLocal>(int fromInclusive, int toExclusive, ParallelOptions parallelOptions, Func<TLocal> localInit, Func<int, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Local(fromInclusive, toExclusive, parallelOptions, localInit, (i, s, l) => body((int)i, s, l), localFinally); }
        public static ParallelLoopResult For<TLocal>(long fromInclusive, long toExclusive, Func<TLocal> localInit, Func<long, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) { Need(body, nameof(body)); return Local(fromInclusive, toExclusive, null, localInit, (i, s, l) => body(i, s, l), localFinally); }
        public static ParallelLoopResult For<TLocal>(long fromInclusive, long toExclusive, ParallelOptions parallelOptions, Func<TLocal> localInit, Func<long, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) { Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Local(fromInclusive, toExclusive, parallelOptions, localInit, (i, s, l) => body(i, s, l), localFinally); }

        static IList<T> Items<T>(IEnumerable<T> source)
        {
            Need(source, nameof(source));
            return source as T[] ?? source as List<T> ?? (IList<T>)new List<T>(source);
        }

        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource> body) => ForEach(source, new ParallelOptions(), body);
        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Action<TSource> body) { var a = Items(source); Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(0, a.Count, parallelOptions, false, null, (i, _, _) => { body(a[(int)i]); return 0; }, null); }
        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource, ParallelLoopState> body) => ForEach(source, new ParallelOptions(), body);
        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Action<TSource, ParallelLoopState> body) { var a = Items(source); Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(0, a.Count, parallelOptions, true, null, (i, s, _) => { body(a[(int)i], s); return 0; }, null); }
        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource, ParallelLoopState, long> body) => ForEach(source, new ParallelOptions(), body);
        public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Action<TSource, ParallelLoopState, long> body) { var a = Items(source); Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Loop.Run<int>(0, a.Count, parallelOptions, true, null, (i, s, _) => { body(a[(int)i], s, i); return 0; }, null); }
        public static ParallelLoopResult ForEach<TSource, TLocal>(IEnumerable<TSource> source, Func<TLocal> localInit, Func<TSource, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) => ForEach(source, new ParallelOptions(), localInit, body, localFinally);
        public static ParallelLoopResult ForEach<TSource, TLocal>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Func<TLocal> localInit, Func<TSource, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally) { var a = Items(source); Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Local(0, a.Count, parallelOptions, localInit, (i, s, l) => body(a[(int)i], s, l), localFinally); }
        public static ParallelLoopResult ForEach<TSource, TLocal>(IEnumerable<TSource> source, Func<TLocal> localInit, Func<TSource, ParallelLoopState, long, TLocal, TLocal> body, Action<TLocal> localFinally) => ForEach(source, new ParallelOptions(), localInit, body, localFinally);
        public static ParallelLoopResult ForEach<TSource, TLocal>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Func<TLocal> localInit, Func<TSource, ParallelLoopState, long, TLocal, TLocal> body, Action<TLocal> localFinally) { var a = Items(source); Need(body, nameof(body)); Need(parallelOptions, nameof(parallelOptions)); return Local(0, a.Count, parallelOptions, localInit, (i, s, l) => body(a[(int)i], s, i, l), localFinally); }

        // ---- async bodies ---------------------------------------------------

        static async Task Each<T>(Func<CancellationToken, ValueTask<(bool, T)>> next, int most, CancellationToken cancel, Func<T, CancellationToken, ValueTask> body, Func<ValueTask> last)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            using var turn = new SemaphoreSlim(1, 1);
            var errors = new List<Exception>();
            async Task Worker()
            {
                await Task.Yield();
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        (bool some, T item) got;
                        await turn.WaitAsync(stop.Token).ConfigureAwait(false);
                        try { got = await next(stop.Token).ConfigureAwait(false); }
                        finally { turn.Release(); }
                        if (!got.some) return;
                        await body(got.item, stop.Token).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        lock (errors) if (!(e is OperationCanceledException && stop.IsCancellationRequested)) errors.Add(e);
                        stop.Cancel();
                    }
                }
            }
            var workers = new Task[most];
            for (int i = 0; i < most; i++) workers[i] = Worker();
            await Task.WhenAll(workers).ConfigureAwait(false);
            if (last != null) await last().ConfigureAwait(false);
            if (errors.Count > 0) throw errors.Count == 1 ? errors[0] : new AggregateException(errors);
            cancel.ThrowIfCancellationRequested();
        }

        static int Most(ParallelOptions options) => options?.MaxDegreeOfParallelism > 0 ? options.MaxDegreeOfParallelism : Environment.ProcessorCount;

        public static Task ForEachAsync<TSource>(IEnumerable<TSource> source, CancellationToken cancellationToken, Func<TSource, CancellationToken, ValueTask> body) => ForEachAsync(source, new ParallelOptions { CancellationToken = cancellationToken }, body);
        public static Task ForEachAsync<TSource>(IEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask> body) => ForEachAsync(source, new ParallelOptions(), body);

        public static Task ForEachAsync<TSource>(IEnumerable<TSource> source, ParallelOptions parallelOptions, Func<TSource, CancellationToken, ValueTask> body)
        {
            Need(source, nameof(source));
            Need(parallelOptions, nameof(parallelOptions));
            Need(body, nameof(body));
            if (parallelOptions.CancellationToken.IsCancellationRequested) return Task.FromCanceled(parallelOptions.CancellationToken);
            var e = source.GetEnumerator();
            return Each(_ => new ValueTask<(bool, TSource)>(e.MoveNext() ? (true, e.Current) : default), Most(parallelOptions), parallelOptions.CancellationToken, body, () => { e.Dispose(); return default; });
        }

        public static Task ForEachAsync<TSource>(IAsyncEnumerable<TSource> source, CancellationToken cancellationToken, Func<TSource, CancellationToken, ValueTask> body) => ForEachAsync(source, new ParallelOptions { CancellationToken = cancellationToken }, body);
        public static Task ForEachAsync<TSource>(IAsyncEnumerable<TSource> source, Func<TSource, CancellationToken, ValueTask> body) => ForEachAsync(source, new ParallelOptions(), body);

        public static Task ForEachAsync<TSource>(IAsyncEnumerable<TSource> source, ParallelOptions parallelOptions, Func<TSource, CancellationToken, ValueTask> body)
        {
            Need(source, nameof(source));
            Need(parallelOptions, nameof(parallelOptions));
            Need(body, nameof(body));
            if (parallelOptions.CancellationToken.IsCancellationRequested) return Task.FromCanceled(parallelOptions.CancellationToken);
            IAsyncEnumerator<TSource> e = source.GetAsyncEnumerator(parallelOptions.CancellationToken);
            async ValueTask<(bool, TSource)> Next(CancellationToken _) => await e.MoveNextAsync().ConfigureAwait(false) ? (true, e.Current) : default;
            return Each(Next, Most(parallelOptions), parallelOptions.CancellationToken, body, () => e.DisposeAsync());
        }

        public static Task ForAsync<T>(T fromInclusive, T toExclusive, CancellationToken cancellationToken, Func<T, CancellationToken, ValueTask> body) where T : notnull, System.Numerics.IBinaryInteger<T> => ForAsync(fromInclusive, toExclusive, new ParallelOptions { CancellationToken = cancellationToken }, body);
        public static Task ForAsync<T>(T fromInclusive, T toExclusive, Func<T, CancellationToken, ValueTask> body) where T : notnull, System.Numerics.IBinaryInteger<T> => ForAsync(fromInclusive, toExclusive, new ParallelOptions(), body);

        public static Task ForAsync<T>(T fromInclusive, T toExclusive, ParallelOptions parallelOptions, Func<T, CancellationToken, ValueTask> body) where T : notnull, System.Numerics.IBinaryInteger<T>
        {
            Need(parallelOptions, nameof(parallelOptions));
            Need(body, nameof(body));
            if (parallelOptions.CancellationToken.IsCancellationRequested) return Task.FromCanceled(parallelOptions.CancellationToken);
            T at = fromInclusive;
            ValueTask<(bool, T)> Next(CancellationToken _)
            {
                if (at >= toExclusive) return default;
                T now = at;
                at++;
                return new ValueTask<(bool, T)>((true, now));
            }
            return Each(Next, Most(parallelOptions), parallelOptions.CancellationToken, body, null);
        }
    }
}
