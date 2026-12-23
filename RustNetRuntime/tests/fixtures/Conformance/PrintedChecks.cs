using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Whole passages whose printed lines are compared with what dotnet printed.
namespace Conformance.Printed
{

static class PrintedChecks
{
    static readonly StringBuilder s_said = new();
    internal static void Say(object line) => s_said.Append(line).Append('\n');
    internal static void Put(object text) => s_said.Append(text);

    // Without the namespaces that keep the passages' types apart.
    static string Plain(string line) =>
        line.TrimEnd().Replace("Conformance.Printed.Elements.", "").Replace("Conformance.Printed.Views.", "").Replace("Conformance.Printed.Waiting.", "").Replace("Conformance.Printed.Interned.", "");

    internal static void Compare(string name, Action passage, string expected)
    {
        s_said.Clear();
        try { passage(); }
        catch (Exception e) { Say(e.GetType().Name + ": " + e.Message); }
        string[] want = expected.ReplaceLineEndings("\n").Split('\n'), got = s_said.ToString().TrimEnd('\n').Split('\n');
        for (int n = 0; n < Math.Max(want.Length, got.Length); n++)
            Program.CheckStr($"{name}, line {n + 1}", n < got.Length ? Plain(got[n]) : "(none)", n < want.Length ? want[n].TrimEnd() : "(none)");
    }

    public static void Run()
    {
        Compare("elements by their type", Elements.P.Passage, """
            [Tue, x]
            [Tue, x] [Tue, x] [Tue, x]/[Tue, x] [Tue, x]
            [Tue, x]
            [Tue, x] System.Collections.Generic.KeyValuePair`2[Day,System.Char]
            (Tue, x, True, 1.5, 3, )
            (Tue, x, True, 1.5, 3, ) (Tue, x, True, 1.5, 3, ) (Tue, x, True, 1.5, 3, )/(Tue, x, True, 1.5, 3, ) (Tue, x, True, 1.5, 3, )
            (Tue, x, True, 1.5, 3, )
            (Tue, x, True) (Tue, x, True) (Tue, x, True)/(Tue, x, True) (Tue, x, True)
            TueTruecTue(Tue, True)True
            Tue Tue
            Tue
            (Tue, True)
            { x = Tue, i = 0, b = True }
            Tuex
            [a, (Tue, True)]
            (Tue, True)
            [Mon, False]
            ((1, True), c)
            (1, 2, 3, 4, 5, 6, 7, True, z)
            (Tue, 1)
            Tue
            Tue
            Tue True
            True
            Mon
            Tue
            Tue
            Tue True c
            """);
        Compare("read-only and untyped views", Views.P.Passage, """
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            NotSupportedException: Collection is read-only.
            2 2 True True 1 1,2 3 True
            122
            0
            1 2
            Tue Day Day=Tue Day=Mon
            Day=Tue Day=Tue Day=Mon Day=Mon Day=Tue KeyValuePair`2=[Tue, x]
            Day=Tue Char=x
            Boolean=True Char=c Byte=7 Pt=Pt Decimal=1.5 Int32=4
            Day=Tue Day=Tue Day=Mon Day=Tue Day=Mon Day=Tue Day=Mon
            System.Char
            Day System.Char
            System.Collections.Generic.List`1+Enumerator[Day] Tue|Mon
            """);
        Compare("waiting", () => Waiting.P.Passage().GetAwaiter().GetResult(), """
            False 0 False False
            True 3 True
            False False
            OperationCanceledException
            ObjectDisposedException
            True 0 3 False InvalidOperationException InvalidOperationException
            4 True True
            0:6 1:12 2:18 3 3 3
            True 4 False
            BarrierPostPhaseException: The postPhaseAction failed with an exception.
            100 0
            True 1 LockRecursionException LockRecursionException SynchronizationLockException
            SynchronizationLockException
            True True 1 False
            True False
            2 1 SupportsRecursion
            False
            3 False
            cancelled
            SynchronizationLockException Object synchronization method was called from an unsynchronized block of code. True
            ArgumentOutOfRangeExceptionArgumentOutOfRangeExceptionArgumentOutOfRangeException
            """);
        Compare("class constructors", () => Starting.P.Passage().GetAwaiter().GetResult(), """
            main,thread 1,worker,again,gen runs 2 True
            42,42,42,42 runs 1
            TypeInitializationException/FormatException TypeInitializationException/FormatException TypeInitializationException/FormatException runs 1
            2 1
            8400 1
            """);
        Compare("one string, one type", Interned.P.Passage, """
            [init]True True True True alpha
            True 2
            Bad|The type initializer for 'Bad' threw an exception.|salah
            Bad|The type initializer for 'Bad' threw an exception.|salah
            Bad`1|The type initializer for 'Bad`1' threw an exception.|x
            The type initializer for 'Kebun' threw an exception.|dalam|Kebun
            """);
    }
}
}

namespace Conformance.Printed.Elements
{
    using Conformance.Printed;
    enum Day { Mon, Tue }
    static class P
    { static string S<T>(T v) => v.ToString() + $"/{v}";
     internal static void Passage() {
      var d = new Dictionary<Day, char> { [Day.Tue] = 'x' }; var kv = d.First(); PrintedChecks.Say(string.Join(",", d)); PrintedChecks.Say($"{kv} {kv.ToString()} {S(kv)} " + kv); foreach (var e in d) PrintedChecks.Say(e); foreach (object e in (IEnumerable)d) PrintedChecks.Say(e + " " + e.GetType());
      var t = (Day.Tue, 'x', true, 1.5m, (byte)3, (Day?)null); PrintedChecks.Say(t); PrintedChecks.Say($"{t} {t.ToString()} {S(t)} " + t); object o = t; PrintedChecks.Say(o); var tt = Tuple.Create(Day.Tue, 'x', true); PrintedChecks.Say($"{tt} {tt.ToString()} {S(tt)} " + tt);
      var ds = new List<Day> { Day.Tue }; var bs = new List<bool> { true }; var cs = new HashSet<char> { 'c' }; PrintedChecks.Say(string.Join(",", ds) + string.Join(",", bs) + string.Join(",", cs) + string.Concat(ds) + string.Join(",", ds.Select(x => (x, true))) + string.Join(",", ds.Select(x => x == Day.Tue)));
      foreach (var g in ds.GroupBy(x => x)) PrintedChecks.Say(g.Key + " " + string.Join(",", g)); PrintedChecks.Say(ds.ToLookup(x => x).First().Key); PrintedChecks.Say(ds.Zip(bs).First()); PrintedChecks.Say(ds.Select((x, i) => new { x, i, b = true }).First());
      PrintedChecks.Say(string.Join(",", d.Keys) + string.Join(",", d.Values)); var nested = new Dictionary<string, (Day, bool)> { ["a"] = (Day.Tue, true) }; PrintedChecks.Say(string.Join(",", nested)); PrintedChecks.Say(nested["a"]); PrintedChecks.Say(new KeyValuePair<Day, bool>(Day.Mon, false)); PrintedChecks.Say(((1, true), 'c')); PrintedChecks.Say((1, 2, 3, 4, 5, 6, 7, true, 'z'));
      PrintedChecks.Say(new[] { (Day.Tue, 1) }.Max()); PrintedChecks.Say(ds.Max()); PrintedChecks.Say(ds.Cast<object>().First()); PrintedChecks.Say(string.Format("{0} {1}", ds[0], bs[0])); PrintedChecks.Say(new Queue<bool>(bs).Peek()); PrintedChecks.Say(ds.Append(Day.Mon).Reverse().First()); PrintedChecks.Say(ds.Aggregate("", (a, x) => a + x)); PrintedChecks.Say(new ArrayList { Day.Tue, true, 'c' }[0]); PrintedChecks.Say(string.Join(" ", new ArrayList { Day.Tue, true, 'c' }.ToArray()));
     } }
}

namespace Conformance.Printed.Views
{
    using Conformance.Printed;
    enum Day { Mon, Tue } struct Pt { public int X; }
    class Sub : ReadOnlyCollection<int> { public Sub(IList<int> l) : base(l) { } public int First => Items[0]; }
    static class P
    { static string E(Action a) { try { a(); return "none"; } catch (Exception e) { return e.GetType().Name + ": " + e.Message; } }
     static string Types(IEnumerable s) { string t = ""; foreach (object o in s) t += o.GetType().Name + "=" + o + " "; return t; }
     internal static void Passage() { var l = new List<int> { 1, 2 }; IList<int> r = l.AsReadOnly(); IList o = (IList)r; ICollection<int> c = new ReadOnlyCollection<int>(l);
      PrintedChecks.Say(E(() => r.Add(3))); PrintedChecks.Say(E(() => c.Clear())); PrintedChecks.Say(E(() => o.Add(3))); PrintedChecks.Say(E(() => r[0] = 4)); PrintedChecks.Say(E(() => r.RemoveAt(0))); PrintedChecks.Say(E(() => r.Insert(0, 1))); PrintedChecks.Say(E(() => c.Remove(1))); PrintedChecks.Say(E(() => o[0] = 1));
      PrintedChecks.Say($"{l.Count} {r.Count} {o.IsReadOnly} {o.IsFixedSize} {r.IndexOf(2)} {string.Join(",", r)} {r.Sum()} {o is IReadOnlyList<int>}"); foreach (var x in r) PrintedChecks.Put(x); int[] a = new int[2]; r.CopyTo(a, 0); PrintedChecks.Say(a[1]); PrintedChecks.Say(ReadOnlyCollection<int>.Empty.Count);
      PrintedChecks.Say(new Sub(l).First + " " + new Sub(l).Count);
      var days = new List<Day> { Day.Tue, Day.Mon }; PrintedChecks.Say(((IList)days)[0] + " " + ((IList)days)[0].GetType() + " " + Types(days)); PrintedChecks.Say(Types(new HashSet<Day> { Day.Tue }) + Types(new Queue<Day>(days)) + Types(new Stack<Day>(days)) + Types(new Dictionary<Day, char> { [Day.Tue] = 'x' })); PrintedChecks.Say(Types(new Dictionary<Day, char> { [Day.Tue] = 'x' }.Keys) + Types(new Dictionary<Day, char> { [Day.Tue] = 'x' }.Values)); PrintedChecks.Say(Types(new List<bool> { true }) + Types(new List<char> { 'c' }) + Types(new List<byte> { 7 }) + Types(new List<Pt> { default }) + Types(new List<decimal> { 1.5m }) + Types(new List<int?> { 4 }));
      PrintedChecks.Say(Types(days.Where(d => d == Day.Tue)) + Types(days.Select(d => d)) + Types(days.Cast<object>()) + Types(days.ToArray()));
      IDictionary di = new Dictionary<Day, char> { [Day.Tue] = 'x' }; PrintedChecks.Say(di[Day.Tue].GetType()); foreach (DictionaryEntry e in di) PrintedChecks.Say(e.Key.GetType() + " " + e.Value.GetType());
      PrintedChecks.Say($"{((IEnumerable)days).GetEnumerator().GetType()} {string.Join("|", (IEnumerable<object>)days.Cast<object>())}");
      } }
}

namespace Conformance.Printed.Waiting
{
    using Conformance.Printed;
    static class P
    {
      static string E(Action a) { try { a(); return "none"; } catch (Exception e) { return e.GetType().Name; } }
      static string E2(Action a) { try { a(); return "none"; } catch (Exception e) { return e.GetType().Name + ": " + e.Message; } }
      static bool On(Func<bool> f) { bool r = false; var t = new Thread(() => r = f()); t.Start(); t.Join(); return r; }
      internal static async Task Passage() {
        var ev = new ManualResetEventSlim(); int woke = 0;
        var ts = Enumerable.Range(0, 3).Select(_ => new Thread(() => { ev.Wait(); Interlocked.Increment(ref woke); })).ToList(); ts.ForEach(t => t.Start()); Thread.Sleep(20);
        PrintedChecks.Say($"{ev.IsSet} {woke} {ev.Wait(1)} {ev.Wait(0)}"); ev.Set(); ts.ForEach(t => t.Join()); PrintedChecks.Say($"{ev.IsSet} {woke} {ev.WaitHandle.WaitOne(0)}"); ev.Reset(); PrintedChecks.Say($"{ev.IsSet} {ev.WaitHandle.WaitOne(0)}");
        using (var cts = new CancellationTokenSource(30)) PrintedChecks.Say(E(() => ev.Wait(cts.Token)));
        ev.Dispose(); PrintedChecks.Say(E(() => ev.Wait(0)));
        var cd = new CountdownEvent(3); Parallel.For(0, 3, _ => cd.Signal()); cd.Wait(); PrintedChecks.Say($"{cd.IsSet} {cd.CurrentCount} {cd.InitialCount} {cd.TryAddCount()} {E(() => cd.AddCount())} {E(() => cd.Signal())}"); cd.Reset(2); cd.AddCount(2); PrintedChecks.Say($"{cd.CurrentCount} {cd.Signal(4)} {cd.Wait(0)}");
        var log = new List<string>(); int total = 0;
        var bar = new Barrier(3, b => log.Add(b.CurrentPhaseNumber + ":" + total));
        var ws = Enumerable.Range(1, 3).Select(n => new Thread(() => { for (int k = 0; k < 3; k++) { Interlocked.Add(ref total, n); bar.SignalAndWait(); } })).ToList(); ws.ForEach(t => t.Start()); ws.ForEach(t => t.Join());
        PrintedChecks.Say(string.Join(" ", log) + $" {bar.ParticipantCount} {bar.ParticipantsRemaining} {bar.CurrentPhaseNumber}"); bar.RemoveParticipants(2); PrintedChecks.Say($"{bar.SignalAndWait(10)} {bar.AddParticipant()} {bar.SignalAndWait(10)}");
        var bad = new Barrier(1, _ => throw new FormatException("x")); PrintedChecks.Say(E2(() => bad.SignalAndWait()));
        var rw = new ReaderWriterLockSlim(); int shared = 0, seen = 0;
        var rs = Enumerable.Range(0, 4).Select(n => new Thread(() => { for (int k = 0; k < 50; k++) { if (n == 0) { rw.EnterWriteLock(); try { shared++; shared++; } finally { rw.ExitWriteLock(); } } else { rw.EnterReadLock(); try { if (shared % 2 != 0) seen++; } finally { rw.ExitReadLock(); } } } })).ToList(); rs.ForEach(t => t.Start()); rs.ForEach(t => t.Join()); PrintedChecks.Say($"{shared} {seen}");
        rw.EnterReadLock(); PrintedChecks.Say($"{rw.IsReadLockHeld} {rw.CurrentReadCount} {E(() => rw.EnterReadLock())} {E(() => rw.EnterWriteLock())} {E(() => rw.ExitWriteLock())}"); rw.ExitReadLock(); PrintedChecks.Say(E(() => rw.ExitReadLock()));
        rw.EnterUpgradeableReadLock(); rw.EnterWriteLock(); PrintedChecks.Say($"{rw.IsUpgradeableReadLockHeld} {rw.IsWriteLockHeld} {rw.RecursiveWriteCount} {On(() => rw.TryEnterReadLock(10))}"); rw.ExitWriteLock(); PrintedChecks.Say($"{On(() => { bool got = rw.TryEnterReadLock(10); if (got) rw.ExitReadLock(); return got; })} {On(() => rw.TryEnterUpgradeableReadLock(10))}"); rw.ExitUpgradeableReadLock(); rw.Dispose();
        var rec = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion); rec.EnterWriteLock(); rec.EnterWriteLock(); rec.EnterReadLock(); PrintedChecks.Say($"{rec.RecursiveWriteCount} {rec.RecursiveReadCount} {rec.RecursionPolicy}"); rec.ExitReadLock(); rec.ExitWriteLock(); rec.ExitWriteLock(); PrintedChecks.Say($"{rec.IsWriteLockHeld}");
        var pt = new PeriodicTimer(TimeSpan.FromMilliseconds(5)); int ticks = 0; while (await pt.WaitForNextTickAsync()) if (++ticks == 3) pt.Dispose(); PrintedChecks.Say($"{ticks} {await pt.WaitForNextTickAsync()}");
        using var pt2 = new PeriodicTimer(TimeSpan.FromSeconds(100)); using var c2 = new CancellationTokenSource(20); try { await pt2.WaitForNextTickAsync(c2.Token); PrintedChecks.Say("?"); } catch (OperationCanceledException) { PrintedChecks.Say("cancelled"); }
        PrintedChecks.Say(E(() => Monitor.Exit(new object())) + " " + new SynchronizationLockException().Message + " " + (new SynchronizationLockException() is SystemException));
        PrintedChecks.Say(E(() => new CountdownEvent(-1)) + E(() => new Barrier(-1)) + E(() => new PeriodicTimer(TimeSpan.Zero)));
      }
    }
}

namespace Conformance.Printed.Starting
{
    using Conformance.Printed;
    static class Log { public static int Runs; public static readonly List<string> All = Make(); static List<string> Make() { Interlocked.Increment(ref Counter.N); return new List<string>(); } }
    static class Counter { public static int N; }
    static class Late { public static int Value; static Late() { Interlocked.Increment(ref Counter.N); Thread.Sleep(30); Value = 42; } }
    static class Boom { public static int V = Fail(); static int Fail() { Interlocked.Increment(ref Counter.N); throw new FormatException("no"); } }
    static class Gen<T> { public static readonly object Id = Make(); static object Make() { Interlocked.Increment(ref Counter.N); return new object(); } }
    static class A { public static int X = B.Y + 1; } static class B { public static int Y = A.X + 1; }
    static class P {
     internal static async Task Passage() {
      var gate = new SemaphoreSlim(0); var back = new SemaphoreSlim(0);
      var worker = Task.Run(async () => { for (int k = 0; k < 4; k++) { await gate.WaitAsync(); if (k == 0) Log.All.Add("worker"); if (k == 1) lock (Log.All) Log.All.Add("again"); if (k == 2) Log.All.Add(Gen<int>.Id == null ? "null" : "gen"); back.Release(); } });
      var t = new Thread(() => { Thread.Sleep(60); Log.All.Add("thread " + Log.All.Count); });
      await Task.Delay(20); Log.All.Add("main"); t.Start(); t.Join();
      gate.Release(); await back.WaitAsync(); gate.Release(); await back.WaitAsync(); var id = Gen<int>.Id; gate.Release(); await back.WaitAsync(); gate.Release(); await worker;
      PrintedChecks.Say(string.Join(",", Log.All) + " runs " + Counter.N + " " + (id == Gen<int>.Id));
      Counter.N = 0; var ts = Enumerable.Range(0, 4).Select(_ => { int got = 0; var th = new Thread(() => got = Late.Value); th.Start(); return (th, new Func<int>(() => got)); }).ToList(); foreach (var (th, _) in ts) th.Join(); PrintedChecks.Say(string.Join(",", ts.Select(x => x.Item2())) + " runs " + Counter.N);
      Counter.N = 0; string E() { try { return "" + Boom.V; } catch (Exception e) { return e.GetType().Name + "/" + e.InnerException?.GetType().Name; } } string s1 = E(), s2 = E(), s3 = null; var tb = new Thread(() => s3 = E()); tb.Start(); tb.Join(); PrintedChecks.Say(s1 + " " + s2 + " " + s3 + " runs " + Counter.N);
      PrintedChecks.Say(A.X + " " + B.Y);
      long sum = 0; Parallel.For(0, 200, i => Interlocked.Add(ref sum, Late.Value)); PrintedChecks.Say(sum + " " + Counter.N);
     }
    }
}

namespace Conformance.Printed.Interned
{
    using Conformance.Printed;
    class Lazy1 { static Lazy1() { PrintedChecks.Put("[init]"); } public static string Name = "alpha"; public Lazy1() { } }
    class Bad { static Bad() { throw new InvalidOperationException("salah"); } public static void Go() { } }
    class Bad<T> { public static T V = Fail(); static T Fail() => throw new ArgumentException("x"); }
    static class P {
     internal static void Passage() {
      object a = "alpha", b = null, c = string.Intern(new string("alpha".ToCharArray())); Type t = null; var th = new Thread(() => { b = "alpha"; t = typeof(Lazy1); }); th.Start(); th.Join();
      PrintedChecks.Say(ReferenceEquals(a, b) + " " + ReferenceEquals(a, c) + " " + ReferenceEquals(t, typeof(Lazy1)) + " " + ReferenceEquals(Lazy1.Name, a) + " " + (string.IsInterned("al" + a.ToString().Substring(2)) ?? "none"));
      GC.Collect(); GC.Collect(); PrintedChecks.Say(ReferenceEquals(a, "alpha") + " " + "\ud800x".Length);
      for (int k = 0; k < 2; k++) try { Bad.Go(); } catch (TypeInitializationException e) { PrintedChecks.Say(e.TypeName + "|" + e.Message + "|" + e.InnerException.Message); }
      try { PrintedChecks.Say(Bad<int>.V); } catch (TypeInitializationException e) { PrintedChecks.Say(e.TypeName + "|" + e.Message + "|" + e.InnerException.Message); }
      try { throw new TypeInitializationException("Kebun", new Exception("dalam")); } catch (Exception e) { PrintedChecks.Say(e.Message + "|" + e.InnerException.Message + "|" + ((TypeInitializationException)e).TypeName); }
     }
    }
}
