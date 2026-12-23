using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

// LINQ is lazy: what each operator asks of its source, and in which order,
// compared line by line with what dotnet printed. A source here says when it is
// opened, asked for its next element, and closed.
namespace Conformance.Printed
{

static class SequenceChecks
{
    public static void Run()
    {
        PrintedChecks.Compare("what an operator asks for", Steps.P.Passage, """
            where: s{s1 p1 s2 p2 <2> s3 p3 s4 p4 <4> }s => []
            select: s{s1 f10 <10> s2 f20 <20> }s => []
            chain: s{s1 p1 s2 p2 f20 <20> s3 p3 s4 p4 f40 <40> }s => []
            nothing: => none
            idx: s{s1 w0:1 <100> s2 w1:2 s3 w2:3 <301> s.}s => []
            many: a{a1 b1_{b1_1 <1> b1_.}b1_ a2 b2_{b2_1 <1> b2_2 <2> b2_.}b2_ a3 b3_{b3_1 <1> }b3_ }a => []
            many3: a{a1 i1 r11 <11> i2 r12 <12> /i a2 i1 r21 <21> i2 r22 <22> /i a.}a => []
            manyidx: a{a1 a2 a.}a => [1,0,2,1]
            take: s{s1 <1> s2 <2> }s => []
            take0: => []
            skip: s{s1 s2 s3 <3> }s => []
            skiptake: s{s1 s2 s3 }s => [2,3]
            takewhile: s{s1 p1 <1> s2 p2 <2> s3 p3 }s => []
            skipwhile: s{s1 p1 s2 p2 s3 p3 <3> s4 <4> }s => []
            twidx: s{s1 s2 s3 }s => [1,2]
            swidx: s{s1 s2 s3 s4 s.}s => [3,4]
            range: => [2,3]
            range2: => [4,5]
            range3: => [2,3,4]
            range4: => [3,4]
            range5: s{s1 s2 <2> s3 <3> }s => []
            takelast: s{s1 s2 s3 s4 s.}s <3> <4> => []
            skiplast: s{s1 s2 s3 <1> s4 <2> }s => []
            reverse: s{s1 s2 s3 s.}s <3> <2> => []
            concat: a{a1 <1> a2 <2> a.}a b{b1 <1> }b => []
            append: a{a1 <1> a2 <2> a.}a <9> => []
            prepend: <9> a{a1 <1> }a => []
            zip: a{b{a1 b1 <(1, 1)> a2 b2 <(2, 2)> a.}b }a => []
            zip3: a{b{a1 b1 z2 <2> a2 b2 z4 <4> a3 b.}b }a => []
            zipc: a{b{c{a1 b1 c1 a2 b2 c2 a3 b.}c }b }a => [(1, 1, 1),(2, 2, 2)]
            distinct: <1> <2> <3> i1 i2 i3 i4 <4> i5 <5> /i => []
            distinctby: s{s1 k0 <1> s2 k0 s3 k1 <3> s4 k1 s5 k1 s6 k2 <6> }s => []
            union: a{a1 <1> a2 <2> a.b{}a b1 b2 b3 <3> }b => []
            unionby: a{a1 k1 <1> a2 k2 <2> a.}a b{b1 k1 b2 k2 b3 k0 <3> b4 k1 b.}b => []
            intersect: b{b1 b2 b3 b.}b a{a1 <1> a2 <2> }a => []
            intersect2: => [2,3]
            intersectby: => [2,3]
            except: b{b1 b2 b.}b a{a1 a2 a3 <3> a4 <4> }a => []
            exceptby: => [1,3]
            groupby: s{s1 k1 s2 k0 s3 k1 s4 k0 s5 k1 s.}s <[1,3,5]> => []
            groupby3: s{s1 k1 e10 s2 k0 e20 s3 k1 e30 s.}s <[10,30]> <[20]> => []
            groupbyr: s{s1 s2 s3 s4 s.}s r1:4 <1:4> => []
            join: a{a1 b{b1 kb0 b2 kb1 b3 kb1 b.}b ka1 r12 <12> r13 <13> a2 ka2 a3 ka3 a.}a => []
            joinempty: a{a1 b{b.}b }a => []
            groupjoin: a{a1 b{b1 b2 b3 b.}b <1:2> a2 <2:0> a.}a => []
            leftjoin: a{a1 b{b1 b.}b r11 <11> a2 r20 <20> a3 r30 <30> a.}a => []
            rightjoin: b{b1 a{a1 a.}a <11> b2 <2> b.}b => []
            orderby: s{s1 s2 s3 s.}s k-1 k-2 k-3 m1 m2 m3 <3> <2> => []
            orderdesc: => [3,2,1]
            order: => [a,b]
            orderc: => [ccc,bb,a]
            thenbyc: => [A1,b1,B2,a3]
            orderbad: !! InvalidOperationException: Failed to compare two elements in the array. <- ArgumentException
            cast: <1> => []
            castbad: !! InvalidCastException: Unable to cast object of type 'System.String' to type 'System.Int32'.
            castdefer: => ok
            oftype: => [1,7]
            dflt: s{s.<5> }s => []
            dflt2: s{s1 <1> s2 <2> s.}s => []
            chunk: s{s1 s2 <[1,2]> s3 s4 <[3,4]> }s => []
            index: s{s1 <(0, 1)> s2 <(1, 2)> }s => []
            countby: => [[1, 1],[2, 2]]
            aggby: => [[1, a],[2, bbcc]]
            aggby2: => [[1, 104],[0, 2]]
            rng: <7> <14> => []
            rep: <z> <z> => []
            seq: => [1,4,7,10]
            inf: <5> <10> <15> => []
            empty: => 0
            shuffle: => True
            twice: => 3/23
            late: => 2
            closure: => [3]
            """);
        PrintedChecks.Compare("operators that answer at once", Answers.P.Passage, """
            any: i1 /i => True
            any2: i1 p1 i2 p2 /i => True
            all: i1 p1 i2 p2 /i => False
            first: i1 /i => 1
            first2: i1 p1 i2 p2 /i => 2
            fod: i1 i2 /i => 0
            fod3: i1 i2 /i => 77
            fodv: => 42
            fodnull: => null
            last: i1 i2 i3 /i => 3
            last2: i1 p1 i2 p2 i3 p3 /i => 2
            lod: => 8
            lod3: => 9
            firstx: !! InvalidOperationException: Sequence contains no elements
            first2x: !! InvalidOperationException: Sequence contains no matching element
            lastx: !! InvalidOperationException: Sequence contains no elements
            last2x: !! InvalidOperationException: Sequence contains no matching element
            single: => 4
            singlex: i1 i2 /i !! InvalidOperationException: Sequence contains more than one element
            single0: !! InvalidOperationException: Sequence contains no elements
            single2: i1 p1 i2 p2 /i !! InvalidOperationException: Sequence contains more than one matching element
            single20: i1 i2 /i !! InvalidOperationException: Sequence contains no matching element
            sod: => 0
            sod3: => 6
            sodv: => 6
            sodx: i1 i2 /i !! InvalidOperationException: Sequence contains more than one element
            at: i1 i2 /i => 2
            atx: i1 i2 /i !! ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'index')
            at^: i1 i2 i3 i4 /i => 3
            atod: i1 i2 /i => 0
            atodn: => 0
            atod^: i1 i2 /i => 0
            count: i1 i2 i3 /i => 3
            count2: i1 p1 i2 p2 i3 p3 /i => 2
            long: i1 i2 i3 /i => 3In
            long2: i1 i2 i3 /i => 2In
            contains: i1 i2 /i => True
            containsc: => True
            seqeq: a1 b1 a2 b2 a3 b3 /a b4 /b => False
            seqeq2: a1 a2 /a => False
            seqeqc: => True
            sum: i1 i2 i3 /i => 6
            suml: => 3In
            sumd: => 3.5Do
            summ: => 3.5De
            sumn: => 4
            sumf: => 3.5Si
            sum2: i1 f2.5 i2 f5 /i => 7.5Do
            sum0: => 0Do
            summ0: => 0De
            sumover: !! OverflowException: Arithmetic operation resulted in an overflow.
            sumnl: => 0In
            sumnn: => 0
            avg: i1 i2 i3 i4 /i => 2.5Do
            avgx: !! InvalidOperationException: Sequence contains no elements
            avgn: => 2.5Do
            avgn0: => null
            avgm: => 1.5De
            avg2: i1 i2 /i => 4.5Do
            avgf: => 1.5Si
            min: i1 i2 i3 /i => 1
            max: i1 i2 i3 /i => 3
            minx: !! InvalidOperationException: Sequence contains no elements
            maxnull: => null
            maxn: => 3
            minn: => 1
            maxn0: => null
            max2: => 3
            maxs: => a
            maxc: => ccc
            maxnan: => 1Do
            minnan: => NaNDo
            maxday: => Tue
            max2x: !! InvalidOperationException: Sequence contains no elements
            mindt: => 2019
            max2n: => null
            maxbad: !! ArgumentException: At least one object must implement IComparable.
            minby: k2 k1 k1 => a
            maxby: => bb
            maxbyc: => a
            minbyx: !! InvalidOperationException: Sequence contains no elements
            minbynull: => null
            agg: i1 i2 g3 i3 g6 /i => 6
            agg3: i1 i2 i3 /i => s123
            agg4: i1 i2 i3 /i => r6
            aggx: !! InvalidOperationException: Sequence contains no elements
            dict: => {1=a,2=bb}
            dict2: => {a=1,bb=2}
            dictdup: !! ArgumentException: An item with the same key has already been added. Key: 1
            dictkv: => {1=x}
            dicttup: => {1=a,2=b}
            dictc: => B
            lookup: => 2[bb,cc][]True1=1;2=2
            lookup3: => [BB,CC]
            hashset: => 2
            null: !! ArgumentNullException: Value cannot be null. (Parameter 'source')
            null2: !! ArgumentNullException: Value cannot be null. (Parameter 'predicate')
            null3: !! ArgumentNullException: Value cannot be null. (Parameter 'selector')
            null4: !! ArgumentNullException: Value cannot be null. (Parameter 'source')
            null5: !! ArgumentNullException: Value cannot be null. (Parameter 'second')
            null6: !! ArgumentNullException: Value cannot be null. (Parameter 'keySelector')
            null7: !! ArgumentNullException: Value cannot be null. (Parameter 'predicate')
            null8: !! ArgumentNullException: Value cannot be null. (Parameter 'source')
            neg: !! ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'count')
            neg2: !! ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'count')
            chunk0: !! ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'size')
            rep-: !! ArgumentOutOfRangeException: Specified argument was out of the range of valid values. (Parameter 'count')
            bad: !! FormatException: rusak
            badsel: !! DivideByZeroException: Attempted to divide by zero.
            fin: i1 i2 i3 /i => out
            finx: i1 i2 /i !! Exception: dua
            finfirst: i1 i2 /i => 2
            mod: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            mod2: => [1,2,3]
            nonenum: => True5False0
            selcount: f1 f2 => 2
            selany: => True
            sellast: f3 => 3
            selat: f2 => 2
            selskip: f2 => [2]
            selfirst: f1 => 1
            rngsel: f4 f5 => [4,5]
            types: => FalseFalseTrueFalseTrueTrueTrueTrue
            enumr: => TueTueMonMonFalse
            enums: => TueTue
            query: => [b4,a6]
            str: => 3oleh
            nested: => [[],[0],[0,2]]
            asenum: => 1
            """);
        PrintedChecks.Compare("queries", Queries.P.Passage, """
            twice: i{i1 f1 i2 f2 }i i{i1 f1 i2 f2 }i => 6
            captured: => [3]
            source: => [10,20]
            nulled: => !! ArgumentNullException: Value cannot be null. (Parameter 'source')
            nullf: => !! ArgumentNullException: Value cannot be null. (Parameter 'predicate')
            hand: i{i1 i2 i3 }i => 13False
            handstop: i{i1 }i => 2
            old: => Int322
            reset: i{i1 => !! NotSupportedException: Specified method is not supported.
            break: i{i1 i2 i3 }i => 3
            throwin: i{i1 i2 }i => !! Exception: stop
            throwf: i{i1 i2 }i => !! Exception: sel
            throwsrc: f1 => !! InvalidOperationException: bad
            throwtry: => caught
            naturals: => [14,21,28]
            primes: => [2,3,5,7,11,13,17,19,23,29,31,37]
            nested: => [[11,21],[22]]
            query: => [3:9,2:4]
            query2: => [1a,1b,2a,2b]
            query3: => [1/0,2/2,3/3]
            query4: => [1=b,2=aa+cc]
            ctor: i{i1 i2 }i => 2
            addrange: i{i1 i2 }i => [0,1,2]
            sets: => 4 True
            stack: => [2,1,0,0,1]
            join: i{i1 i2 }i => 1.5-3aabbx,y
            sb: => 1;2
            is: => True True False False False
            is2: => True True
            isg: => True True False
            dictsel: => [b,c]
            bag: => [p!,q!,p,q]
            str: => 3helo
            items: => [{ Key = y, Sum = 7, Top = b },{ Key = x, Sum = 6, Top = a }]
            tasks: => [2,4,6]
            tasks2: => [2,3]
            params: => z,z,z
            gettype: => System.Collections.Generic.List`1[System.Int32] System.Int64[] System.String[]
            order2: kb ka kb ka => ab2
            ordstable: => [a1,a0,b1,b0]
            ordn: => [null,1,3]
            bigskip: => 100000
            deep: => 606
            recursive: => 31
            gc: => 6240
            parallel: => 1334664
            asenum: => [2,1]
            exceptn: => [a,b,null]
            lookupn: => 1
            groupn: => [a1,-2]
            dictn: => !! ArgumentNullException: Value cannot be null. (Parameter 'key')
            """);
        PrintedChecks.Compare("collections changed while they are read", Changed.P.Passage, """
            listadd: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            listremove: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            listremlast: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            listclear: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            listbreak: 5
            listforeach: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            ienum: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            dictadd: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            dictremove: abcd3
            dictremove2: abcd0
            dictset: 20
            dictvals: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            setadd: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            setrem: 3 0
            queue: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            queue2: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            stack: !! InvalidOperationException: Collection was modified after the enumerator was instantiated.
            where: !! InvalidOperationException: Collection was modified; enumeration operation may not execute.
            nested: 100
            dictreadd: aecd
            setreadd: ebfg
            """);
    }
}

namespace Steps
{
class Src : IEnumerable<int>, IEnumerator<int> {
 readonly string n; int k; readonly int max; public Src(string n, int max = 1000) { this.n = n; this.max = max; }
 public IEnumerator<int> GetEnumerator() { PrintedChecks.Put(n + "{"); k = 0; return this; } IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
 public bool MoveNext() { if (k >= max) { PrintedChecks.Put(n + "."); return false; } k++; PrintedChecks.Put(n + k + " "); return true; } public int Current => k; object IEnumerator.Current => k;
 public void Reset() { } public void Dispose() => PrintedChecks.Put("}" + n + " ");
}
static class P {
 static T W<T>(string s, T v) { PrintedChecks.Put(s + v + " "); return v; }
 static IEnumerable<int> It(string n, int max) { try { for (int k = 1; k <= max; k++) { PrintedChecks.Put(n + k + " "); yield return k; } } finally { PrintedChecks.Put("/" + n + " "); } }
 static void T(string name, Func<object> f) { PrintedChecks.Put(name + ": "); try { var r = f(); PrintedChecks.Put("=> "); PrintedChecks.Say(S(r)); } catch (Exception e) { PrintedChecks.Say("!! " + e.GetType().Name + ": " + e.Message + (e.InnerException == null ? "" : " <- " + e.InnerException.GetType().Name)); } }
 static string S(object o) => o is string s ? s : o is IEnumerable e ? "[" + string.Join(",", e.Cast<object>().Select(S)) + "]" : o is null ? "null" : o.ToString();
 static IEnumerable<T> Each<T>(IEnumerable<T> s, int n) { foreach (var x in s) { PrintedChecks.Put("<" + S(x) + "> "); if (--n == 0) break; } return Array.Empty<T>(); }
 internal static void Passage() {
  T("where", () => Each(new Src("s").Where(x => W("p", x) % 2 == 0), 2)); T("select", () => Each(new Src("s").Select(x => W("f", x * 10)), 2));
  T("chain", () => Each(new Src("s").Where(x => W("p", x) % 2 == 0).Select(x => W("f", x * 10)).Take(2), 9));
  T("nothing", () => { var q = new Src("s").Where(x => W("p", x) > 0).Select(x => W("f", x)); var o = q.OrderBy(x => W("k", x)); var g = q.GroupBy(x => W("g", x)); var j = q.Join(q, x => x, x => x, (x, y) => W("j", x)); return "none"; });
  T("idx", () => Each(new Src("s", 3).Where((x, n) => W("w" + n + ":", x) != 2).Select((x, n) => x * 100 + n), 9));
  T("many", () => Each(new Src("a", 3).SelectMany(x => new Src("b" + x + "_", x)), 4)); T("many3", () => Each(new Src("a", 2).SelectMany(x => It("i", 2), (x, y) => W("r", x * 10 + y)), 9)); T("manyidx", () => new Src("a", 2).SelectMany((x, n) => new[] { x, n }).ToList());
  T("take", () => Each(new Src("s").Take(2), 9)); T("take0", () => Each(new Src("s").Take(0), 9)); T("skip", () => Each(new Src("s").Skip(2), 1)); T("skiptake", () => new Src("s").Skip(1).Take(2).ToArray()); T("takewhile", () => Each(new Src("s").TakeWhile(x => W("p", x) < 3), 9)); T("skipwhile", () => Each(new Src("s").SkipWhile(x => W("p", x) < 3), 2)); T("twidx", () => new Src("s").TakeWhile((x, n) => n < 2).ToList()); T("swidx", () => new Src("s", 4).SkipWhile((x, n) => n < 2).ToList());
  T("range", () => new[] { 1, 2, 3, 4, 5 }.Take(1..3).ToList()); T("range2", () => new[] { 1, 2, 3, 4, 5 }.Take(^2..).ToList()); T("range3", () => new[] { 1, 2, 3, 4, 5 }.Take(1..^1).ToList()); T("range4", () => new[] { 1, 2, 3, 4, 5 }.Take(^3..4).ToList()); T("range5", () => Each(new Src("s").Take(1..3), 9));
  T("takelast", () => Each(new Src("s", 4).TakeLast(2), 9)); T("skiplast", () => Each(new Src("s", 5).SkipLast(2), 2)); T("reverse", () => Each(new Src("s", 3).Reverse(), 2));
  T("concat", () => Each(new Src("a", 2).Concat(new Src("b", 2)), 3)); T("append", () => Each(new Src("a", 2).Append(9), 9)); T("prepend", () => Each(new Src("a", 2).Prepend(9), 2)); T("zip", () => Each(new Src("a", 2).Zip(new Src("b", 3)), 9)); T("zip3", () => Each(new Src("a", 3).Zip(new Src("b", 2), (x, y) => W("z", x + y)), 9)); T("zipc", () => new Src("a", 3).Zip(new Src("b", 2), new Src("c", 5)).ToList());
  T("distinct", () => Each(new[] { 1, 1, 2, 1, 3 }.Concat(It("i", 9)).Distinct(), 5)); T("distinctby", () => Each(new Src("s").DistinctBy(x => W("k", x / 3)), 3)); T("union", () => Each(new Src("a", 2).Union(new Src("b", 4)), 3)); T("unionby", () => Each(new Src("a", 2).UnionBy(new Src("b", 4), x => W("k", x % 3)), 9)); T("intersect", () => Each(new Src("a").Intersect(new Src("b", 3)), 2)); T("intersect2", () => new[] { 1, 2, 2, 3 }.Intersect(new[] { 2, 3, 2 }).ToList()); T("intersectby", () => new[] { 1, 2, 5, 3 }.IntersectBy(new[] { 2, 0 }, x => x % 3).ToList()); T("except", () => Each(new Src("a").Except(new Src("b", 2)), 2)); T("exceptby", () => new[] { 1, 2, 5, 3, 6 }.ExceptBy(new[] { 2 }, x => x % 3).ToList());
  T("groupby", () => Each(new Src("s", 5).GroupBy(x => W("k", x % 2)), 1)); T("groupby3", () => Each(new Src("s", 3).GroupBy(x => W("k", x % 2), x => W("e", x * 10)), 9)); T("groupbyr", () => Each(new Src("s", 4).GroupBy(x => x % 2, (k, g) => W("r", k + ":" + g.Sum())), 1));
  T("join", () => Each(new Src("a", 3).Join(new Src("b", 3), x => W("ka", x), y => W("kb", y / 2), (x, y) => W("r", x * 10 + y)), 9)); T("joinempty", () => Each(new Src("a", 3).Join(new Src("b", 0), x => x, y => y, (x, y) => x), 9)); T("groupjoin", () => Each(new Src("a", 2).GroupJoin(new Src("b", 3), x => x, y => y % 2, (x, ys) => x + ":" + ys.Count()), 9)); T("leftjoin", () => Each(new Src("a", 3).LeftJoin(new Src("b", 1), x => x, y => y, (x, y) => W("r", x * 10 + y)), 9)); T("rightjoin", () => Each(new Src("a", 1).RightJoin(new Src("b", 2), x => x, y => y, (x, y) => x * 10 + y), 9));
  T("orderby", () => Each(new Src("s", 3).OrderBy(x => W("k", -x)).ThenByDescending(x => W("m", x)), 2)); T("orderdesc", () => new[] { 3, 1, 2 }.OrderByDescending(x => x).ToList()); T("order", () => new[] { "b", "a" }.Order().ToList()); T("orderc", () => new[] { "bb", "a", "ccc" }.OrderBy(x => x.Length, Comparer<int>.Create((a, b) => b - a)).ThenBy(x => x, StringComparer.Ordinal).ToList()); T("thenbyc", () => new[] { "b1", "B2", "a3", "A1" }.OrderBy(x => x[1]).ThenBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()); T("orderbad", () => new object[] { new object(), new object() }.OrderBy(x => x).ToList());
  T("cast", () => Each(new ArrayList { 1, 2 }.Cast<int>(), 1)); T("castbad", () => new object[] { 1, "x" }.Cast<int>().ToList()); T("castdefer", () => { new object[] { "x" }.Cast<int>(); return "ok"; }); T("oftype", () => new object[] { 1, "x", 2.5, 'c', null, 7 }.OfType<int>().ToList()); T("dflt", () => Each(new Src("s", 0).DefaultIfEmpty(5), 9)); T("dflt2", () => Each(new Src("s", 2).DefaultIfEmpty(), 9)); T("chunk", () => Each(new Src("s", 5).Chunk(2), 2)); T("index", () => Each(new Src("s", 5).Index(), 2));
  T("countby", () => new[] { "a", "bb", "cc" }.CountBy(x => x.Length).ToList()); T("aggby", () => new[] { "a", "bb", "cc" }.AggregateBy(x => x.Length, "", (acc, x) => acc + x).ToList()); T("aggby2", () => new[] { 1, 2, 3 }.AggregateBy(x => x % 2, k => k * 100, (acc, x) => acc + x).ToList());
  T("rng", () => Each(Enumerable.Range(1, 1000000000).Where(x => x % 7 == 0), 2)); T("rep", () => Each(Enumerable.Repeat("z", int.MaxValue), 2)); T("seq", () => Enumerable.Sequence(1, 10, 3).ToList()); T("inf", () => Each(Enumerable.InfiniteSequence(5, 5), 3)); T("empty", () => Enumerable.Empty<int>().Count()); T("shuffle", () => Enumerable.Range(0, 50).Shuffle().OrderBy(x => x).SequenceEqual(Enumerable.Range(0, 50)));
  T("twice", () => { int n = 0; var q = new[] { 1, 2 }.Select(x => x + n); var a = q.Sum(); n = 10; return a + "/" + q.Sum(); }); T("late", () => { var l = new List<int> { 1 }; var q = l.Where(x => x > 0); l.Add(2); return q.Count(); }); T("closure", () => { int lim = 1; var q = new[] { 1, 2, 3 }.Where(x => x > lim); lim = 2; return q.ToList(); });
 }
}
}

namespace Answers
{
enum Day { Sun, Mon, Tue }
record Pt(int X, string N);
class Len : IEqualityComparer<string> { public bool Equals(string a, string b) => a.Length == b.Length; public int GetHashCode(string s) => s.Length; }
static class P {
 static T W<T>(string s, T v) { PrintedChecks.Put(s + v + " "); return v; }
 static IEnumerable<int> It(string n, int max) { try { for (int k = 1; k <= max; k++) { PrintedChecks.Put(n + k + " "); yield return k; } } finally { PrintedChecks.Put("/" + n + " "); } }
 static IEnumerable<int> Bad() { yield return 1; throw new FormatException("rusak"); }
 static void T(string name, Func<object> f) { PrintedChecks.Put(name + ": "); try { var r = f(); PrintedChecks.Say("=> " + S(r)); } catch (Exception e) { PrintedChecks.Say("!! " + e.GetType().Name + ": " + e.Message + (e.InnerException == null ? "" : " <- " + e.InnerException.GetType().Name)); } }
 static string S(object o) => o is string s ? s : o is IDictionary d ? "{" + string.Join(",", d.Keys.Cast<object>().Select(k => S(k) + "=" + S(d[k]))) + "}" : o is IEnumerable e ? "[" + string.Join(",", e.Cast<object>().Select(S)) + "]" : o is null ? "null" : o.ToString() + (o is double or decimal or float or long ? o.GetType().Name[..2] : "");
 internal static void Passage() {
  T("any", () => It("i", 9).Any()); T("any2", () => It("i", 9).Any(x => W("p", x) == 2)); T("all", () => It("i", 9).All(x => W("p", x) < 2)); T("first", () => It("i", 9).First()); T("first2", () => It("i", 9).First(x => W("p", x) > 1)); T("fod", () => It("i", 2).FirstOrDefault(x => x > 5)); T("fod3", () => It("i", 2).FirstOrDefault(x => x > 5, 77)); T("fodv", () => new int[0].FirstOrDefault(42)); T("fodnull", () => new string[0].FirstOrDefault()); T("last", () => It("i", 3).Last()); T("last2", () => It("i", 3).Last(x => W("p", x) < 3)); T("lod", () => new int[0].LastOrDefault(8)); T("lod3", () => new int[0].LastOrDefault(x => true, 9)); T("firstx", () => new int[0].First()); T("first2x", () => new int[0].First(x => true)); T("lastx", () => new int[0].Last()); T("last2x", () => new[] { 1 }.Last(x => x > 1));
  T("single", () => new[] { 4 }.Single()); T("singlex", () => It("i", 9).Single()); T("single0", () => new int[0].Single()); T("single2", () => It("i", 9).Single(x => W("p", x) < 3)); T("single20", () => It("i", 2).Single(x => x > 3)); T("sod", () => new int[0].SingleOrDefault()); T("sod3", () => new int[0].SingleOrDefault(x => x > 1, 6)); T("sodv", () => new int[0].SingleOrDefault(6)); T("sodx", () => It("i", 9).SingleOrDefault());
  T("at", () => It("i", 9).ElementAt(1)); T("atx", () => It("i", 2).ElementAt(5)); T("at^", () => It("i", 4).ElementAt(^2)); T("atod", () => It("i", 2).ElementAtOrDefault(5)); T("atodn", () => It("i", 2).ElementAtOrDefault(-1)); T("atod^", () => It("i", 2).ElementAtOrDefault(^9));
  T("count", () => It("i", 3).Count()); T("count2", () => It("i", 3).Count(x => W("p", x) > 1)); T("long", () => It("i", 3).LongCount()); T("long2", () => It("i", 3).LongCount(x => x > 1)); T("contains", () => It("i", 9).Contains(2)); T("containsc", () => new[] { "ab" }.Contains("xy", new Len())); T("seqeq", () => It("a", 3).SequenceEqual(It("b", 5))); T("seqeq2", () => It("a", 9).SequenceEqual(new[] { 1, 5 })); T("seqeqc", () => new[] { "ab" }.SequenceEqual(new[] { "xy" }, new Len()));
  T("sum", () => It("i", 3).Sum()); T("suml", () => new[] { 1L, 2 }.Sum()); T("sumd", () => new[] { 1.5, 2 }.Sum()); T("summ", () => new[] { 1.5m, 2 }.Sum()); T("sumn", () => new int?[] { 1, null, 3 }.Sum()); T("sumf", () => new[] { 1.5f, 2 }.Sum()); T("sum2", () => It("i", 2).Sum(x => W("f", x * 2.5))); T("sum0", () => new double[0].Sum()); T("summ0", () => new decimal[0].Sum()); T("sumover", () => new[] { int.MaxValue, 1 }.Sum()); T("sumnl", () => new Pt[0].Sum(p => (long)p.X)); T("sumnn", () => new int?[] { null }.Sum());
  T("avg", () => It("i", 4).Average()); T("avgx", () => new int[0].Average()); T("avgn", () => new int?[] { 1, null, 4 }.Average()); T("avgn0", () => new int?[] { null }.Average()); T("avgm", () => new[] { 1m, 2m }.Average()); T("avg2", () => It("i", 2).Average(x => x * 3)); T("avgf", () => new[] { 1f, 2f }.Average());
  T("min", () => It("i", 3).Min()); T("max", () => It("i", 3).Max()); T("minx", () => new int[0].Min()); T("maxnull", () => new string[0].Max()); T("maxn", () => new int?[] { null, 3, 1 }.Max()); T("minn", () => new int?[] { null, 3, 1 }.Min()); T("maxn0", () => new int?[0].Max()); T("max2", () => new[] { "a", "ccc", "bb" }.Max(x => x.Length)); T("maxs", () => new[] { "b", null, "a" }.Min()); T("maxc", () => new[] { "a", "ccc", "bb" }.Max(Comparer<string>.Create((x, y) => x.Length - y.Length))); T("maxnan", () => new[] { 1.0, double.NaN }.Max()); T("minnan", () => new[] { 1.0, double.NaN }.Min()); T("maxday", () => new[] { Day.Mon, Day.Tue }.Max()); T("max2x", () => new int[0].Max(x => x)); T("mindt", () => new[] { new DateTime(2020, 1, 2), new DateTime(2019, 1, 1) }.Min().Year); T("max2n", () => new Pt[0].Max(p => p.N)); T("maxbad", () => new object[] { new object(), new object() }.Max());
  T("minby", () => new[] { "bb", "a", "c" }.MinBy(x => W("k", x.Length))); T("maxby", () => new[] { "bb", "a", "cc" }.MaxBy(x => x.Length)); T("maxbyc", () => new[] { "bb", "a", "cc" }.MaxBy(x => x.Length, Comparer<int>.Create((x, y) => y - x))); T("minbyx", () => new int[0].MinBy(x => x)); T("minbynull", () => new string[0].MinBy(x => x));
  T("agg", () => It("i", 3).Aggregate((a, x) => W("g", a + x))); T("agg3", () => It("i", 3).Aggregate("s", (a, x) => a + x)); T("agg4", () => It("i", 3).Aggregate(1, (a, x) => a * x, a => "r" + a)); T("aggx", () => new int[0].Aggregate((a, x) => a));
  T("dict", () => new[] { "a", "bb" }.ToDictionary(x => x.Length)); T("dict2", () => new[] { "a", "bb" }.ToDictionary(x => x, x => x.Length)); T("dictdup", () => new[] { 1, 1 }.ToDictionary(x => x)); T("dictkv", () => new Dictionary<int, string> { [1] = "x" }.ToDictionary()); T("dicttup", () => new[] { (1, "a"), (2, "b") }.ToDictionary()); T("dictc", () => new[] { "a", "B" }.ToDictionary(x => x, StringComparer.OrdinalIgnoreCase)["b"]); T("lookup", () => { var l = new[] { "a", "bb", "cc" }.ToLookup(x => x.Length); return l.Count + S(l[2]) + S(l[9]) + l.Contains(1) + string.Join(";", l.Select(g => g.Key + "=" + g.Count())); }); T("lookup3", () => new[] { "a", "bb", "cc" }.ToLookup(x => x.Length, x => x.ToUpper())[2]); T("hashset", () => new[] { "a", "b", "xy" }.ToHashSet(new Len()).Count);
  T("null", () => ((int[])null).Where(x => true)); T("null2", () => new[] { 1 }.Where((Func<int, bool>)null)); T("null3", () => new[] { 1 }.Select((Func<int, int>)null)); T("null4", () => ((int[])null).Count()); T("null5", () => new[] { 1 }.Concat(null)); T("null6", () => new[] { 1 }.OrderBy((Func<int, int>)null)); T("null7", () => new[] { 1 }.Any(null)); T("null8", () => ((IEnumerable)null).Cast<int>()); T("neg", () => Enumerable.Range(1, -1)); T("neg2", () => Enumerable.Range(int.MaxValue, 5)); T("chunk0", () => new[] { 1 }.Chunk(0)); T("rep-", () => Enumerable.Repeat(1, -1));
  T("bad", () => Bad().Where(x => true).ToList()); T("badsel", () => new[] { 1, 0 }.Select(x => 1 / x).ToList()); T("fin", () => { foreach (var x in It("i", 5).Where(x => x > 1)) { if (x == 3) break; } return "out"; }); T("finx", () => It("i", 3).Select(x => x == 2 ? throw new Exception("dua") : x).ToList()); T("finfirst", () => It("i", 3).Where(x => x > 1).First());
  T("mod", () => { var l = new List<int> { 1, 2, 3 }; foreach (var x in l.Where(x => x > 0)) l.Add(x); return l; }); T("mod2", () => { var l = new List<int> { 1, 2, 3 }; return l.Select(x => { l.Add(x); return x; }).ToList(); }); T("nonenum", () => { var q = Enumerable.Range(0, 5); var a = q.TryGetNonEnumeratedCount(out int n); var b = It("i", 2).TryGetNonEnumeratedCount(out int m); return a + "" + n + b + m; });
  T("selcount", () => new List<int> { 1, 2 }.Select(x => W("f", x)).Count()); T("selany", () => new List<int> { 1, 2 }.Select(x => W("f", x)).Any()); T("sellast", () => new List<int> { 1, 2, 3 }.Select(x => W("f", x)).Last()); T("selat", () => new List<int> { 1, 2, 3 }.Select(x => W("f", x)).ElementAt(1)); T("selskip", () => new[] { 1, 2, 3 }.Select(x => W("f", x)).Skip(1).Take(1).ToList()); T("selfirst", () => new[] { 1, 2, 3 }.Select(x => W("f", x)).First()); T("rngsel", () => Enumerable.Range(1, 5).Select(x => W("f", x)).Skip(3).ToArray());
  T("types", () => { IEnumerable<int> q = new List<int> { 1 }.Where(x => true); return (q is List<int>) + "" + (q is ICollection<int>) + (q is IEnumerable<int>) + (q is IEnumerable<string>) + (q is IEnumerable) + (q.GetEnumerator() is IDisposable) + (Enumerable.Empty<int>() is int[]) + (new[] { 1 }.OrderBy(x => x) is IOrderedEnumerable<int>); }); T("enumr", () => { var e = new[] { Day.Tue, Day.Mon }.Where(d => d > 0).GetEnumerator(); var s = ""; while (e.MoveNext()) s += e.Current + "" + ((IEnumerator)e).Current; return s + e.MoveNext(); }); T("enums", () => new[] { Day.Tue }.Select(d => d).Cast<object>().First().ToString() + new[] { 1, 2 }.Cast<Day>().Last()); T("query", () => from p in new[] { new Pt(1, "a"), new Pt(2, "b"), new Pt(3, "a") } let q = p.X * 2 where q > 2 orderby p.N descending, q group q by p.N into g select g.Key + g.Sum()); T("str", () => "hello".Where(c => c != 'l').Select(c => (char)(c + 1)).ToArray().Length + string.Concat("hello".Distinct().Reverse())); T("nested", () => Enumerable.Range(0, 3).Select(a => Enumerable.Range(0, a).Select(b => a * b))); T("asenum", () => new[] { 1 }.AsEnumerable().Count());
 }
}
}

namespace Queries
{
class P {
  static int n; static StringBuilder log = new();
  static IEnumerable<int> It(string t, int k) { log.Append(t + "{"); try { for (int i = 1; i <= k; i++) { log.Append(t + i + " "); yield return i; } } finally { log.Append("}" + t + " "); } }
  static IEnumerable<int> Naturals() { int i = 0; while (true) yield return i++; }
  static T W<T>(string s, T v) { log.Append(s + v + " "); return v; }
  static string S(object o) => o switch { null => "null", string s => s, IEnumerable e => "[" + string.Join(",", e.Cast<object>().Select(S)) + "]", _ => o.ToString() };
  static void T(string name, Func<object> f) {
    log.Clear(); string r; try { r = S(f()); } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; }
    PrintedChecks.Say($"{name}: {log}=> {r}");
  }
  static IEnumerable<int> Bad() { yield return 1; throw new InvalidOperationException("bad"); }
  class Bag : IEnumerable<string> { public List<string> L = new() { "p", "q" }; public IEnumerator<string> GetEnumerator() => L.Where(x => x != "z").GetEnumerator(); IEnumerator IEnumerable.GetEnumerator() => GetEnumerator(); }
  record Item(string Name, int Price, string Kind);
  static async Task<int> Later(int x) { await Task.Yield(); return x * 2; }
  internal static void Passage() {
    T("twice", () => { var q = It("i", 2).Select(x => W("f", x)); return q.Sum() + q.Sum(); });
    T("captured", () => { int k = 1; var q = new[] { 1, 2, 3 }.Where(x => x > k); k = 2; return q; });
    T("source", () => { var l = new List<int> { 1 }; var q = l.Select(x => x * 10); l.Add(2); return q; });
    T("nulled", () => { int[] a = null; return a.Where(x => x > 0); });
    T("nullf", () => new[] { 1 }.Where((Func<int, bool>)null));
    T("hand", () => { using var e = It("i", 3).Where(x => x != 2).GetEnumerator(); var s = ""; while (e.MoveNext()) s += e.Current; return s + e.MoveNext(); });
    T("handstop", () => { using (var e = It("i", 3).Select(x => x + 1).GetEnumerator()) { e.MoveNext(); return e.Current; } });
    T("old", () => { IEnumerator e = ((IEnumerable)new[] { 1, 2 }.Select(x => x + 1)).GetEnumerator(); e.MoveNext(); object o = e.Current; return o.GetType().Name + o; });
    T("reset", () => { var e = It("i", 1).Where(x => true).GetEnumerator(); e.MoveNext(); e.Reset(); return 0; });
    T("break", () => { foreach (var x in It("i", 5).Where(x => x > 1)) if (x == 3) return x; return 0; });
    T("throwin", () => { foreach (var x in It("i", 5).Select(x => x)) if (x == 2) throw new Exception("stop"); return 0; });
    T("throwf", () => It("i", 5).Select(x => x == 2 ? throw new Exception("sel") : x).ToList());
    T("throwsrc", () => Bad().Select(x => W("f", x)).ToList());
    T("throwtry", () => { try { return Bad().Sum(); } catch (InvalidOperationException e) when (e.Message == "bad") { return "caught"; } });
    T("naturals", () => Naturals().Where(x => x % 7 == 0).Skip(2).Take(3));
    T("primes", () => Naturals().Skip(2).Where(p => Enumerable.Range(2, Math.Max(0, (int)Math.Sqrt(p) - 1)).All(d => p % d != 0)).TakeWhile(p => p < 40));
    T("nested", () => new[] { 1, 2 }.Select(x => new[] { 10, 20 }.Where(y => y > x * 9).Select(y => x + y)));
    T("query", () => from x in new[] { 3, 1, 2 } let y = x * x where y > 1 orderby y descending select x + ":" + y);
    T("query2", () => from x in new[] { 1, 2 } from y in new[] { "a", "b" } select x + y);
    T("query3", () => from x in new[] { 1, 2, 3 } join y in new[] { 2, 3, 4 } on x equals y into g from z in g.DefaultIfEmpty() select x + "/" + z);
    T("query4", () => from x in new[] { "aa", "b", "cc" } group x by x.Length into g orderby g.Key select g.Key + "=" + string.Join("+", g));
    T("ctor", () => new List<int>(It("i", 2).Select(x => x)).Count);
    T("addrange", () => { var l = new List<int>(); l.AddRange(It("i", 2).Where(x => x > 1)); l.InsertRange(0, Naturals().Take(2)); return l; });
    T("sets", () => { var h = new HashSet<int>(new[] { 1, 2, 2 }.Select(x => x)); h.UnionWith(Naturals().Take(5)); h.ExceptWith(new[] { 1 }.Where(x => true)); return h.Count + " " + h.IsSupersetOf(new[] { 2 }.Select(x => x)); });
    T("stack", () => new Stack<int>(Naturals().Take(3)).Concat(new Queue<int>(Naturals().Take(2))));
    T("join", () => string.Join("-", It("i", 2).Select(x => x * 1.5)) + string.Concat(new[] { "a", "b" }.Select(x => x + x)) + string.Join(',', new[] { 'x', 'y' }.Select(c => c)));
    T("sb", () => new StringBuilder().AppendJoin(";", new[] { 1, 2 }.Select(x => x)).ToString());
    T("is", () => { object q = new[] { 1 }.Select(x => x); return (q is IEnumerable<int>) + " " + (q is IEnumerable) + " " + (q is ICollection<int>) + " " + (q is List<int>) + " " + (q is IEnumerable<string>); });
    T("is2", () => { object q = new[] { 1 }.OrderBy(x => x); return (q is IOrderedEnumerable<int>) + " " + (q is IEnumerable<int>); });
    T("isg", () => { object g = new[] { "a" }.GroupBy(x => x.Length).First(); return (g is IGrouping<int, string>) + " " + (g is IEnumerable<string>) + " " + (g is IEnumerable<int>); });
    T("dictsel", () => new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }.Where(p => p.Value > 1).Select(p => p.Key).Concat(new Dictionary<string, int> { ["c"] = 3 }.Keys));
    T("bag", () => new Bag().Select(x => x + "!").Concat(new Bag()));
    T("str", () => "hello".Where(c => c != 'l').Reverse().ToArray().Length + new string("hello".Distinct().ToArray()));
    T("items", () => { var a = new[] { new Item("a", 5, "x"), new Item("b", 7, "y"), new Item("c", 1, "x") }; return a.GroupBy(i => i.Kind).Select(g => new { g.Key, Sum = g.Sum(i => i.Price), Top = g.MaxBy(i => i.Price).Name }).OrderByDescending(t => t.Sum); });
    T("tasks", () => Task.WhenAll(new[] { 1, 2, 3 }.Select(x => Later(x))).Result);
    T("tasks2", () => { var ts = new[] { 1, 2 }.Select(x => Task.Run(() => x + 1)).ToArray(); Task.WaitAll(ts); return ts.Select(t => t.Result); });
    T("params", () => string.Format("{0}", string.Join(",", Enumerable.Repeat("z", 3))));
    T("gettype", () => new[] { 1 }.Select(x => x).ToList().GetType() + " " + new[] { 1 }.Select(x => (long)x).ToArray().GetType() + " " + Enumerable.Empty<string>().GetType());
    T("order2", () => { var q = new[] { "b", "a" }.OrderBy(x => W("k", x)); return q.First() + q.Last() + q.Count(); });
    T("ordstable", () => new[] { "b1", "a1", "b0", "a0" }.OrderBy(x => x[0]));
    T("ordn", () => new int?[] { 3, null, 1 }.OrderBy(x => x));
    T("bigskip", () => Naturals().Skip(100000).First());
    T("deep", () => { IEnumerable<int> q = new[] { 1, 2, 3 }; for (int i = 0; i < 200; i++) q = q.Select(x => x + 1); return q.Sum(); });
    T("recursive", () => Walk(4).Count());
    T("gc", () => { var q = Enumerable.Range(0, 20000).Select(i => new string('x', i % 50)).Where(s => s.Length > 10).GroupBy(s => s.Length).Select(g => g.Key + g.First().Length); long t = 0; foreach (var x in q) t += x + new byte[100].Length; return t; });
    T("parallel", () => { var q = Enumerable.Range(0, 1000).Select(x => x * 2); int t = 0; Parallel.For(0, 4, _ => System.Threading.Interlocked.Add(ref t, q.Where(x => x % 3 == 0).Sum())); return t; });
    T("asenum", () => new List<int> { 1, 2 }.AsEnumerable().Reverse());
    T("exceptn", () => new[] { "a", null, "b" }.Except(new string[] { null }).Union(new[] { "a", null }));
    T("lookupn", () => new[] { "a", null, "bb" }.ToLookup(x => x)[null].Count());
    T("groupn", () => new[] { "a", null, null }.GroupBy(x => x).Select(g => (g.Key ?? "-") + g.Count()));
    T("dictn", () => new[] { "a", null }.ToDictionary(x => x));
  }
  static IEnumerable<int> Walk(int d) { yield return d; if (d > 0) foreach (var x in Walk(d - 1).Concat(Walk(d - 1))) yield return x; }
}
}

namespace Changed
{
class P {
  static void T(string n, Func<object> f) { string r; try { r = f()?.ToString(); } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; } PrintedChecks.Say(n + ": " + r); }
  static List<int> L() => new() { 1, 2, 3, 4 };
  static Dictionary<string, int> D() => new() { ["a"] = 1, ["b"] = 2, ["c"] = 3, ["d"] = 4 };
  internal static void Passage() {
    T("listadd", () => { var l = L(); foreach (var x in l) l.Add(x); return l.Count; });
    T("listremove", () => { var l = L(); foreach (var x in l) if (x == 2) l.Remove(x); return l.Count; });
    T("listremlast", () => { var l = L(); foreach (var x in l) if (x == 3) l.Remove(x); return l.Count; });
    T("listclear", () => { var l = L(); int n = 0; foreach (var x in l) { n++; l.Clear(); } return n; });
    T("listbreak", () => { var l = L(); foreach (var x in l) { l.Add(9); break; } return l.Count; });
    T("listforeach", () => { var l = L(); l.ForEach(x => l.Add(x)); return l.Count; });
    T("ienum", () => { IEnumerable<int> l = L(); int n = 0; foreach (var x in l) { ((List<int>)l).Add(x); n++; } return n; });
    T("dictadd", () => { var d = D(); foreach (var p in d) d[p.Key + "x"] = 1; return d.Count; });
    T("dictremove", () => { var d = D(); var s = ""; foreach (var p in d) { s += p.Key; if (p.Value == 2) d.Remove(p.Key); } return s + d.Count; });
    T("dictremove2", () => { var d = D(); var s = ""; foreach (var k in d.Keys) { s += k; d.Remove(k); } return s + d.Count; });
    T("dictset", () => { var d = D(); foreach (var p in d) d[p.Key] = p.Value * 2; return d.Values.Sum(); });
    T("dictvals", () => { var d = D(); foreach (var v in d.Values) d.Add("z" + v, v); return d.Count; });
    T("setadd", () => { var h = new HashSet<int> { 1, 2, 3 }; foreach (var x in h) h.Add(x + 10); return h.Count; });
    T("setrem", () => { var h = new HashSet<int> { 1, 2, 3 }; int n = 0; foreach (var x in h) { n++; h.Remove(x); } return n + " " + h.Count; });
    T("queue", () => { var q = new Queue<int>(L()); foreach (var x in q) q.Enqueue(x); return q.Count; });
    T("queue2", () => { var q = new Queue<int>(L()); foreach (var x in q) q.Dequeue(); return q.Count; });
    T("stack", () => { var q = new Stack<int>(L()); foreach (var x in q) q.Push(x); return q.Count; });
    T("where", () => { var l = L(); foreach (var x in l.Where(x => x > 1)) l.Remove(x); return l.Count; });
    T("nested", () => { var l = L(); int n = 0; foreach (var x in l) foreach (var y in l) n += x * y; return n; });
    T("dictreadd", () => { var d = D(); d.Remove("b"); d["e"] = 5; return string.Join("", d.Keys); });
    T("setreadd", () => { var d = new HashSet<string> { "a", "b", "c" }; d.Remove("a"); d.Add("e"); d.Remove("c"); d.Add("f"); d.Add("g"); return string.Join("", d); });
  }
}
}

}
