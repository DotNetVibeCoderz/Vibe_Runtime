// Tasks: who waits, what a cancellation makes of them, sources.
namespace Checked
{

static class TaskEdgeChecks
{
    public static void Run()
    {
        Printed.Compare("when all, when any", Whens.Passage.Body, """
            False False
            False
            True False
            (1, x)
            True False  True
            A task may only be disposed if it is in a completion state (RanToCompletion, Faulted or Canceled).
            """);
        Printed.Compare("how tasks end", Ends.Passage.Run, """
            False
            False
            1,2
            InvalidOperationException one
            2 One or more errors occurred. (one) (two) Faulted
            2 one|two
            Canceled
            Faulted
            RanToCompletion 0
            tasks
            The tasks argument included a null value. (Parameter 'tasks')
            1,2;3
            0,1,4,9,16
            Canceled RanToCompletion RanToCompletion Canceled Canceled f no st:5
            A task was canceled.
            Canceled
            3
            2 Exception:p|AggregateException:One or more errors occurred. (c1) 2
            7
            5 9
            Canceled
            TaskCanceledException
            Canceled
            TaskCanceledException
            Canceled
            42
            True
            True
            2
            One or more errors occurred. (h1)
            any
            """);
        Printed.Compare("statics a pool thread learns of late", Late.Passage.Body, """
            0 5 6 1.5 2024
            """);
        Printed.Compare("cancellation, HTML, statics by reflection", Cuts.Passage.Run, """
            &lt;a href=&quot;x&quot;&gt;&#39;&amp;&#233;&#160;&#128512;Ā&lt;/a&gt;
            36 <e'&amp;&unknown;&;&#zz; &lt x>
            Canceled Canceled
            Canceled Canceled
            Canceled 1 TaskCanceledException A task was canceled.
            OperationCanceledException cut
            Canceled
            Faulted OperationCanceledException
            3
            7 3 System.Object 0 40
            """);
        Printed.Compare("wait handles, GUIDs, archives of folders, bits", Handles.Passage.Body, """
            guids 8000
            all True False True
            not all False kept True True
            any 1 258 258
            signal and wait True
            semaphore True True False
            True True
            zip D/a.txt D/sub/b.txt
            beta
            exists
            2
            alpha
            True True False False 4 4 6 2 6 57 128 5 9223372036854775810
            f26b8303 85cc0d82 e374eefe 50d52e3a
            """);
    }
}

namespace Whens
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    static class Passage
    {
        internal static void Body()
        {
            var a = new TaskCompletionSource<int>(); var b = new TaskCompletionSource<int>(); bool ran = false, f = false, d = false;
            Task.Factory.ContinueWhenAll(new Task[2] { a.Task, b.Task }, (Task[] _) => { ran = true; }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
            var c = new TaskCompletionSource<int>(); c.Task.ContinueWith((t, s) => { f = true; }, "x", CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            Thread.Sleep(50); Printed.Say(ran + " " + f); a.SetResult(1); Thread.Sleep(50); Printed.Say(ran); b.SetResult(1); c.SetResult(2); Thread.Sleep(50); Printed.Say(ran + " " + f);
            var x = new C<int, string>(); x.One.Add(1); x.Two.Add("x"); Printed.Say(x.Got); IAsyncResult r = a.Task; Printed.Say(r.IsCompleted + " " + r.CompletedSynchronously + " " + r.AsyncState + " " + r.AsyncWaitHandle.WaitOne(0)); var z = Task.CompletedTask; z.Dispose(); ((IDisposable)Task.FromResult(3)).Dispose(); using (Task.FromResult(1)) { }
            try { new TaskCompletionSource().Task.Dispose(); } catch (InvalidOperationException e) { Printed.Say(e.Message); }
        }
    }

    abstract class TB { internal abstract bool Has { get; } }
    class T<X> : TB { readonly SR s; readonly System.Collections.Generic.Queue<X> q; public T(SR s) { this.s = s; q = new(); } public void Add(X x) { q.Enqueue(x); if (s.All) s.Filled(); } internal override bool Has => q.Count > 0; public X Take() => q.Dequeue(); }
    class SR { public TB[] ts; public Action Filled; public object Owner; public SR(object o, TB[] ts, Action f) { Owner = o; this.ts = ts; Filled = f; } public bool All { get { foreach (var t in ts) if (!t.Has) return false; return true; } } }
    class C<A, B> { public T<A> One; public T<B> Two; readonly SR s; public object Got; public C() { var arr = new TB[2]; s = new SR(this, arr, () => { Got = Tuple.Create(One.Take(), Two.Take()); }); arr[0] = One = new T<A>(s); arr[1] = Two = new T<B>(s); } }
}

namespace Ends
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    static class Passage
    {
        static async Task Body()
        {
            var a = new TaskCompletionSource<int>(); var b = new TaskCompletionSource<int>(); var all = Task.WhenAll(a.Task, b.Task); Printed.Say(all.IsCompleted); a.SetResult(1); Printed.Say(all.IsCompleted); b.SetResult(2); Printed.Say(string.Join(",", all.Result));
            var bad = Task.WhenAll(Task.FromException(new InvalidOperationException("one")), Task.FromException<int>(new ArgumentException("two")), Task.CompletedTask); try { await bad; } catch (Exception e) { Printed.Say(e.GetType().Name + " " + e.Message); } Printed.Say(bad.Exception.InnerExceptions.Count + " " + bad.Exception.Message + " " + bad.Status);
            try { bad.Wait(); } catch (AggregateException e) { Printed.Say(e.InnerExceptions.Count + " " + string.Join("|", e.InnerExceptions.Select(x => x.Message))); }
            var can = Task.WhenAll(Task.FromCanceled(new CancellationToken(true)), Task.CompletedTask); Printed.Say(can.Status); var mix = Task.WhenAll(Task.FromCanceled(new CancellationToken(true)), Task.FromException(new Exception("x"))); Printed.Say(mix.Status); Printed.Say(Task.WhenAll().Status + " " + Task.WhenAll(new List<Task<string>>()).Result.Length);
            try { Task.WhenAll((Task[])null); } catch (ArgumentNullException e) { Printed.Say(e.ParamName); } try { Task.WhenAll(new Task[] { null }); } catch (ArgumentException e) { Printed.Say(e.Message); }
            var nested = Task.WhenAll(Task.WhenAll(Task.FromResult(1), Task.FromResult(2)), Task.FromResult(new[] { 3 })); Printed.Say(string.Join(";", nested.Result.Select(x => string.Join(",", x))));
            IEnumerable<Task<int>> Gen() { for (int i = 0; i < 5; i++) { int n = i; yield return Task.Run(() => n * n); } } Printed.Say(string.Join(",", await Task.WhenAll(Gen())));
            // ContinueWith
            var ok = Task.FromResult(5); var no = Task.FromException<int>(new Exception("no")); var c1 = ok.ContinueWith(t => "f", TaskContinuationOptions.OnlyOnFaulted); var c2 = no.ContinueWith(t => "f " + t.Exception.InnerException.Message, TaskContinuationOptions.OnlyOnFaulted); var c3 = ok.ContinueWith((t, s) => s + ":" + t.Result, "st"); var c4 = no.ContinueWith(t => { }, TaskContinuationOptions.NotOnFaulted); var c5 = ok.ContinueWith(t => 1, new CancellationToken(true));
            foreach (var t in new Task[] { c1, c2, c3, c4, c5 }) { try { t.Wait(); } catch { } Printed.Put(t.Status + " "); } Printed.Say(c2.Result + " " + c3.Result); try { await c1; } catch (TaskCanceledException e) { Printed.Say(e.Message); }
            var cts = new CancellationTokenSource(); var never = new TaskCompletionSource(); var c6 = never.Task.ContinueWith(t => 1, cts.Token); cts.Cancel(); Printed.Say(c6.Status);
            // children
            int done = 0; var parent = Task.Factory.StartNew(() => { for (int i = 0; i < 3; i++) Task.Factory.StartNew(() => { Thread.Sleep(20); Interlocked.Increment(ref done); }, TaskCreationOptions.AttachedToParent); }); parent.Wait(); Printed.Say(done);
            var pf = Task.Factory.StartNew(() => { Task.Factory.StartNew(() => throw new Exception("c1"), TaskCreationOptions.AttachedToParent); throw new Exception("p"); }); try { pf.Wait(); } catch (AggregateException e) { Printed.Say(e.InnerExceptions.Count + " " + string.Join("|", e.InnerExceptions.Select(x => x.GetType().Name + ":" + x.Message)) + " " + e.Flatten().InnerExceptions.Count); }
            var pn = new Task(() => { new Task(() => { Thread.Sleep(20); done = 7; }, TaskCreationOptions.AttachedToParent).Start(); }); pn.Start(); pn.Wait(); Printed.Say(done);
            var inner = Task.Factory.StartNew(() => { var ch = Task.Factory.StartNew(() => { Task.Factory.StartNew(() => { Thread.Sleep(20); done = 9; }, TaskCreationOptions.AttachedToParent); }, TaskCreationOptions.AttachedToParent); return 5; }); Printed.Say(inner.Result + " " + done);
            // tokens
            var pre = Task.Run(() => 1, new CancellationToken(true)); try { pre.Wait(); } catch { } Printed.Say(pre.Status); var cs2 = new CancellationTokenSource(); var run = Task.Run(() => { cs2.Cancel(); cs2.Token.ThrowIfCancellationRequested(); }, cs2.Token); try { run.Wait(); } catch (AggregateException e) { Printed.Say(e.InnerException.GetType().Name); } Printed.Say(run.Status); var run2 = Task.Run(() => { throw new OperationCanceledException(); }); try { run2.Wait(); } catch (AggregateException e) { Printed.Say(e.InnerException.GetType().Name); } Printed.Say(run2.Status);
            // unwrap, id
            var uw = Task.Factory.StartNew(async () => { await Task.Delay(5); return 42; }).Unwrap(); Printed.Say(await uw); Printed.Say(Task.CurrentId == null); int? id = null; var ti = Task.Run(() => { id = Task.CurrentId; }); await ti; Printed.Say(id == ti.Id);
            var multi = new TaskCompletionSource<int>(); multi.SetException(new Exception[] { new("m1"), new("m2") }); Printed.Say(multi.Task.Exception.InnerExceptions.Count); Printed.Say(new AggregateException(new HashSet<Exception> { new("h1") }.Select(x => x)).Message);
            var cw = Task.Factory.ContinueWhenAny(new[] { Task.Delay(1), Task.Delay(5000) }, t => "any"); Printed.Say(await cw);
        }
        internal static void Run() => Body().GetAwaiter().GetResult();
    }

    class X { }
}

namespace Late
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    static class Passage
    {
        internal static void Body()
        {
            Task.WaitAll(Task.Run(() => Thread.Sleep(20)), Task.Run(() => Thread.Sleep(20)), Task.Run(() => Thread.Sleep(20)), Task.Run(() => Thread.Sleep(20)));
            Count<int>.N = 5; Count<string>.N = 6; Count<int>.D = 1.5; Count<int>.T2 = new DateTime(2024, 1, 2);
            int bad = 0; for (int r = 0; r < 20; r++) { var all = new Task[8]; for (int i = 0; i < 8; i++) all[i] = Task.Run(() => { if (Count<int>.N != 5 || Count<string>.N != 6 || Count<int>.D != 1.5) Interlocked.Increment(ref bad); Thread.Sleep(1); }); Task.WaitAll(all); }
            Printed.Say(bad + " " + Count<int>.N + " " + Count<string>.N + " " + Count<int>.D + " " + Count<int>.T2.Year);
        }
    }

    static class Count<T> { public static int N; public static double D; public static DateTime T2; }
}

namespace Cuts
{
    using System;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Collections.Generic;

    static class Passage
    {
        static async Task Body()
        {
            Printed.Say(WebUtility.HtmlEncode("<a href=\"x\">'&\u00e9\u00a0\ud83d\ude00\u0100</a>")); Printed.Say(WebUtility.HtmlDecode("&lt;&#233;&#xE9;&eacute;&nbsp;&amp;amp;&unknown;&;&#zz;&hearts;&#128512;&lt x &euro;").Length + " " + WebUtility.HtmlDecode("&lt;&#xE9;&amp;amp;&unknown;&;&#zz; &lt x&gt;").Replace("\u00e9", "e'"));
            var ct = new CancellationTokenSource(); var never = new TaskCompletionSource(); var c6 = never.Task.ContinueWith(t => 1, ct.Token); ct.Cancel(); Printed.Say(c6.Status + " " + never.Task.ContinueWith(t => { }, ct.Token).Status); Task never2 = new TaskCompletionSource<int>().Task; Printed.Say(never2.ContinueWith((t, s) => { }, 5, ct.Token).Status + " " + never2.ContinueWith(t => { }, ct.Token, TaskContinuationOptions.None, TaskScheduler.Default).Status);
            async Task<int> Cut() { await Task.Yield(); throw new OperationCanceledException("cut"); } var cut = Cut(); try { cut.Wait(); } catch (AggregateException e) { Printed.Say(cut.Status + " " + e.InnerExceptions.Count + " " + e.InnerException.GetType().Name + " " + e.InnerException.Message); } try { await Cut(); } catch (OperationCanceledException e) { Printed.Say(e.GetType().Name + " " + e.Message); }
            var run = Task.Run(async () => { await Task.Yield(); throw new OperationCanceledException(); }); try { await run; } catch (OperationCanceledException) { Printed.Say(run.Status); } var plain = Task.Factory.StartNew(() => { throw new OperationCanceledException(); }); try { plain.Wait(); } catch (AggregateException e) { Printed.Say(plain.Status + " " + e.InnerException.GetType().Name); }
            Printed.Say(((string[])typeof(G<string>).GetField("Y").GetValue(null)).Length); typeof(G<int>).GetField("Y").SetValue(null, new int[7]); Printed.Say(G<int>.Y.Length + " " + G<string>.Y.Length + " " + New<object>().GetType() + " " + New<int>() + " " + New<X>().V + New<Dictionary<int, X>>().Count); static T New<T>() where T : new() => new T();
        }
        internal static void Run() => Body().GetAwaiter().GetResult();
    }

    class X { public int V = 4; } class G<T> { public static T[] Y = new T[3]; }
}

namespace Handles
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Numerics;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;

    static class Passage
    {
        internal static void Body()
        {
            {
                // Two threads never get the same GUID.
                var seen = new ConcurrentDictionary<Guid, bool>();
                var ts = Enumerable.Range(0, 4).Select(_ => new Thread(() => { for (int i = 0; i < 2000; i++) seen.TryAdd(Guid.NewGuid(), true); })).ToArray();
                foreach (var t in ts) t.Start(); foreach (var t in ts) t.Join();
                Printed.Say("guids " + seen.Count);
            }
            {
                var a = new AutoResetEvent(true); var m = new ManualResetEvent(true); var none = new AutoResetEvent(false);
                Printed.Say("all " + WaitHandle.WaitAll(new WaitHandle[] { a, m }) + " " + a.WaitOne(0) + " " + m.WaitOne(0));
                a.Set();
                Printed.Say("not all " + WaitHandle.WaitAll(new WaitHandle[] { a, m, none }, 20) + " kept " + a.WaitOne(0) + " " + m.WaitOne(0));
                a.Set();
                Printed.Say("any " + WaitHandle.WaitAny(new WaitHandle[] { none, a }, TimeSpan.FromMilliseconds(20)) + " " + WaitHandle.WaitAny(new WaitHandle[] { none, a }, TimeSpan.FromMilliseconds(20)) + " " + WaitHandle.WaitTimeout);
                var reply = new AutoResetEvent(false);
                var w = new Thread(() => { none.WaitOne(); reply.Set(); }); w.Start();
                Printed.Say("signal and wait " + WaitHandle.SignalAndWait(none, reply)); w.Join();
                var s = new Semaphore(0, 2); var got = new AutoResetEvent(true);
                Printed.Say("semaphore " + WaitHandle.SignalAndWait(s, got, 100, false) + " " + s.WaitOne(0) + " " + s.WaitOne(0));
                Printed.Say(WaitHandle.WaitAll(new WaitHandle[] { m }, TimeSpan.FromSeconds(1)) + " " + m.WaitOne(TimeSpan.FromSeconds(1), false));
            }
            {
                string dir = Path.Combine(Path.GetTempPath(), "rclr-zip-" + Guid.NewGuid().ToString("N")), to = dir + "-to";
                Directory.CreateDirectory(Path.Combine(dir, "sub")); File.WriteAllText(Path.Combine(dir, "a.txt"), "alpha"); File.WriteAllText(Path.Combine(dir, "sub", "b.txt"), "beta");
                var ms = new MemoryStream();
                ZipFile.CreateFromDirectory(dir, ms, CompressionLevel.Fastest, true);
                ms.Position = 0;
                using (var z = new ZipArchive(ms, ZipArchiveMode.Read, true)) Printed.Say("zip " + string.Join(" ", z.Entries.Select(e => e.FullName.Replace(Path.GetFileName(dir), "D")).OrderBy(x => x, StringComparer.Ordinal)));
                ms.Position = 0; ZipFile.ExtractToDirectory(ms, to);
                Printed.Say(File.ReadAllText(Path.Combine(to, Path.GetFileName(dir), "sub", "b.txt")));
                ms.Position = 0;
                try { ZipFile.ExtractToDirectory(ms, to); } catch (IOException) { Printed.Say("exists"); }
                ms.Position = 0; ZipFile.ExtractToDirectory(ms, to, true);
                string file = dir + ".zip";
                ZipFile.CreateFromDirectory(dir, file, CompressionLevel.Optimal, false, Encoding.UTF8);
                using (var z = ZipFile.Open(file, ZipArchiveMode.Read, Encoding.UTF8)) Printed.Say(z.Entries.Count(e => e.Length > 0));
                ZipFile.ExtractToDirectory(file, to, Encoding.UTF8, true); Printed.Say(File.ReadAllText(Path.Combine(to, "a.txt")));
                Directory.Delete(dir, true); Directory.Delete(to, true); File.Delete(file);
            }
            {
                nuint n = 0x50; nint i = 64; long l = 48; ulong u = 1UL << 40;
                Printed.Say($"{BitOperations.IsPow2(u)} {BitOperations.IsPow2(i)} {BitOperations.IsPow2(n)} {BitOperations.IsPow2((nint)(-8))} {BitOperations.TrailingZeroCount(l)} {BitOperations.TrailingZeroCount(n)} {BitOperations.TrailingZeroCount(i)} {BitOperations.PopCount(n)} {BitOperations.Log2(n)} {BitOperations.LeadingZeroCount(n)} {BitOperations.RoundUpToPowerOf2(n)} {BitOperations.RotateLeft(n, 60)} {BitOperations.RotateRight(n, 5)}");
                Printed.Say($"{BitOperations.Crc32C(0u, (byte)1):x} {BitOperations.Crc32C(7u, (ushort)0x1234):x} {BitOperations.Crc32C(7u, 0x12345678u):x} {BitOperations.Crc32C(7u, 0x123456789abcdef0ul):x}");
            }
        }
    }
}

}
