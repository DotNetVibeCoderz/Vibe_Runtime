using Microsoft.CSharp.RuntimeBinder;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

// `dynamic`: the binder of C# at run time, with its overloads, conversions,
// operators and messages, ExpandoObject and DynamicObject, and the reflection
// it stands on. The text is what .NET 10 prints.
namespace Conformance.Printed
{

static class DynamicChecks
{
    public static void Run()
    {
        PrintedChecks.Compare("dynamic, operations and messages", DynamicFirst.P.Passage, """
            add: 8 Int32
            add2: 7.5 Double
            adds: text5 String
            adds2: 5text String
            addn: text String
            sub: -2 Int32
            mul: 10 Int64
            div: 2 Int32
            mod: 2 Int32
            divf: 2.5 Single
            shift: 40 Int32
            and: 4 Int32
            or: 13 Int64
            xor: 4 Int64
            dec: 7.5 Decimal
            decd: !! RuntimeBinderException: Operator '*' cannot be applied to operands of type 'double' and 'decimal'
            byte: 400 Int32
            bytes: 300 Int32
            chr: 98 Int32
            chr2: b Char
            div0: !! DivideByZeroException: Attempted to divide by zero.
            ovf: !! OverflowException: Arithmetic operation resulted in an overflow.
            ovf2: -2147483648 Int32
            ulong: 6 UInt64
            ulongi: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'ulong' and 'int'
            lt: True Boolean
            ge: True Boolean
            eq: True Boolean
            eq2: !! RuntimeBinderException: Operator '==' cannot be applied to operands of type 'int' and 'string'
            eqs: True Boolean
            eqn: True Boolean
            eqn2: False Boolean
            ne: True Boolean
            ltn: False Boolean
            not: False Boolean
            neg: -5 Int32
            com: -6 Int32
            plus: 2.5 Double
            nots: !! RuntimeBinderException: Operator '!' cannot be applied to operand of type 'string'
            andalso: False Boolean
            orelse: True Boolean
            cond: 1 Int32
            iff: big String
            ifbad: !! RuntimeBinderException: Cannot implicitly convert type 'int' to 'bool'
            lift: 4 Int32
            coalesce: none String
            inc: 14 Int32
            inc2: 4 Int32
            len: 4 Int32
            upper: TEXT String
            sub1: ex String
            subbad: !! RuntimeBinderException: The best overloaded method match for 'string.Substring(int)' has some invalid arguments
            subcnt: !! RuntimeBinderException: No overload for method 'Substring' takes 3 arguments
            nomem: !! RuntimeBinderException: 'string' does not contain a definition for 'Foo'
            nometh: !! RuntimeBinderException: 'string' does not contain a definition for 'Foo'
            nulmem: !! RuntimeBinderException: Cannot perform runtime binding on a null reference
            nulmeth: !! RuntimeBinderException: Cannot perform runtime binding on a null reference
            idx: e Char
            idxbad: !! RuntimeBinderException: The best overloaded method match for 'string.this[int]' has some invalid arguments
            contains: True Boolean
            split: 2 Int32
            fmt: 005 String
            tostr: 5 String
            gettype: Int32 String
            cmp: 1 Int32
            fld: dog String
            prop: 7 Int32
            propl: 8 Int32
            propbad: !! RuntimeBinderException: Cannot implicitly convert type 'string' to 'int'
            propbad2: !! RuntimeBinderException: Cannot implicitly convert type 'long' to 'int'. An explicit conversion exists (are you missing a cast?)
            compound: 13 Int32
            speak: woof String
            whoi: short String
            whos: string String
            whob: short String
            whod: double String
            whon: string String
            whodt: object String
            whosh: short String
            whou: long String
            priv: !! RuntimeBinderException: 'Conformance.Printed.DynamicFirst.P.Animal.Hidden' is inaccessible due to its protection level
            privm: !! RuntimeBinderException: 'Conformance.Printed.DynamicFirst.P.Animal.Secret()' is inaccessible due to its protection level
            static: !! RuntimeBinderException: Member 'Conformance.Printed.DynamicFirst.P.Animal.Make(int, string, params int[])' cannot be accessed with an instance reference; qualify it with a type name instead
            const: !! RuntimeBinderException: Member 'Conformance.Printed.DynamicFirst.P.Animal.K' cannot be accessed with an instance reference; qualify it with a type name instead
            bad: !! InvalidOperationException: bad
            idxr: 8 Int32
            idxs: kx String
            idxset: pq String
            event: 3 Int32
            delfld: 8 Int32
            void: ok String
            voidr: !! RuntimeBinderException: Cannot implicitly convert type 'void' to 'object'
            id: 3 Int32
            id2: 3 Int64
            gen: String1 String
            two: Int32Char String
            genbad: !! RuntimeBinderException: The type arguments for method 'Conformance.Printed.DynamicFirst.P.Animal.Gen<T>(System.Collections.Generic.List<T>)' cannot be inferred from the usage. Try specifying the type arguments explicitly.
            ref: 2s2 String
            expl: !! RuntimeBinderException: 'Conformance.Printed.DynamicFirst.P.Sq' does not contain a definition for 'Area'
            side: 2 Double
            ishape: 4 Double
            pick: int String
            picks: string String
            pickd: object String
            picki: ints String
            pickn: int String
            over: decimal String
            over2: decimal String
            overc: uint String
            overd: !! RuntimeBinderException: The best overloaded method match for 'Conformance.Printed.DynamicFirst.P.Over(byte)' has some invalid arguments
            def: 5,5,c String
            def2: 5,5,z String
            def3: 1,5,c String
            pars: text3 String
            pars0: text0 String
            pars1: text2 String
            make: 5q3 String
            make2: 5def0 String
            ctor: ccccc String
            ctor2: <5> V
            ctor3: 0 Int32
            ctorbad: !! RuntimeBinderException: The best overloaded method match for 'Conformance.Printed.DynamicFirst.P.V.V(int)' has some invalid arguments
            math: 5 Int32
            math2: 5 Double
            math3: 5 Int32
            sqrt: 2.23606797749979 Double
            join: p,q String
            format: 5-text String
            parse: 12 Int32
            5
            wl: 0 Int32
            sb: 5text2.5 String
            conv: 15 Double
            convbad: !! RuntimeBinderException: Cannot implicitly convert type 'int' to 'string'
            convbad2: !! RuntimeBinderException: Cannot implicitly convert type 'double' to 'int'. An explicit conversion exists (are you missing a cast?)
            cast: 2 Int32
            cast2: 5 Byte
            cast3: 5 Color
            castn: !! RuntimeBinderException: Cannot convert null to 'int' because it is a non-nullable value type
            castn2: null
            casts: null
            castt: Conformance.Printed.DynamicFirst.P+Dog Dog
            castt2: !! RuntimeBinderException: Cannot convert type 'Conformance.Printed.DynamicFirst.P.Dog' to 'System.Collections.Generic.List<int>'
            castcs: text String
            vadd: <7> V
            vmul: <6> V
            vneg: <-3> V
            veq: False Boolean
            vint: 3 Int32
            vstr: V3 String
            vif: t String
            vx: 3 Int32
            vsum: 4 Int32
            enumadd: Blue Color
            enumeq: True Boolean
            enumlt: True Boolean
            enumsub: 1 Int32
            enumor: A, B F
            enumz: False Boolean
            enumbad: !! RuntimeBinderException: Operator '==' cannot be applied to operands of type 'Conformance.Printed.DynamicFirst.P.Color' and 'int'
            enumts: Green String
            enumnot: B F
            enuminc: Blue Color
            ladd: 4 Int32
            lidx: 4 Int32
            lset: 14 Int32
            lforeach: 21 Int32
            lsort: 2 Int32
            laddbad: !! RuntimeBinderException: The best overloaded method match for 'System.Collections.Generic.List<int>.Add(int)' has some invalid arguments
            llinq: 21 Int32
            lext: !! RuntimeBinderException: 'System.Collections.Generic.List<int>' does not contain a definition for 'Sum'
            didx: 2 Int32
            dset: 2 Int32
            dkeys: 2 Int32
            dmiss: !! KeyNotFoundException: The given key 'zz' was not present in the dictionary.
            dforeach: ab String
            dtry: True Boolean
            arr: 2 Int32
            arrl: 3 Int32
            arrs: 7 Int32
            arrd: 6 Int32
            arr2: 4 Int32
            arrbad: !! IndexOutOfRangeException: Index was outside the bounds of the array.
            arrsb: !! RuntimeBinderException: Cannot implicitly convert type 'string' to 'int'
            inv: 4 Int32
            inv2: 4 Int32
            invbad: !! RuntimeBinderException: Delegate 'System.Func<int,int>' has some invalid arguments
            invn: !! RuntimeBinderException: Cannot invoke a non-delegate type
            delplus: 2 Int32
            anon: 1z String
            tuple: 1b String
            using: 1 Int64
            interp: 5:2.50:text String
            is: True Boolean
            as: 4 Int32
            switch: five String
            pattern: gt String
            nullc: null
            nullc2: 4 Int32
            lock: 1 Int32
            tern: text String
            """);
        PrintedChecks.Compare("dynamic, objects that bind themselves", DynamicObjects.P.Passage, """
            set: 7 Int32
            get: ana7 String
            miss: !! RuntimeBinderException: 'System.Dynamic.ExpandoObject' does not contain a definition for 'Zip'
            missm: !! RuntimeBinderException: 'System.Dynamic.ExpandoObject' does not contain a definition for 'Zip'
            tostr: System.Dynamic.ExpandoObject String
            func: 12 Int32
            nest: 1 Int32
            dict: Name,Age,F,In String
            dict2: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'int' and 'bool'
            missage: !! RuntimeBinderException: 'System.Dynamic.ExpandoObject' does not contain a definition for 'Age'
            each: Name;F;In;New; String
            notify: QQQQ String
            notfn: !! RuntimeBinderException: Cannot invoke a non-delegate type
            dup: !! ArgumentException: An element with the same key 'New' already exists in the ExpandoObject. (Parameter 'key')
            list: 2 Int32
            bget: 5 Int32
            bany: AnyThingFalseObject String
            bmiss: !! RuntimeBinderException: 'Conformance.Printed.DynamicObjects.P.Bag' does not contain a definition for 'Nope'
            breal: realm3 String
            bnoset: !! RuntimeBinderException: 'Conformance.Printed.DynamicObjects.P.Bag' does not contain a definition for 'No'
            bcall: Hello(1,x,null)3 String
            bnamed: Hello(1,x)2who String
            bfail: !! RuntimeBinderException: 'Conformance.Printed.DynamicObjects.P.Bag' does not contain a definition for 'Fail'
            binv: inv2 String
            bidx: ix1/z String
            bsidx: seven String
            badd: Add:3 String
            bsub: !! RuntimeBinderException: Operator '-' cannot be applied to operands of type 'Conformance.Printed.DynamicObjects.P.Bag' and 'int'
            badd2: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'int' and 'Conformance.Printed.DynamicObjects.P.Bag'
            blt: LessThan:3 String
            bneg: Negate String
            bif: yes String
            bconv: 42 Int32
            bcast: convTrue String
            bimp: convFalse String
            bconvbad: !! RuntimeBinderException: Cannot convert type 'Conformance.Printed.DynamicObjects.P.Bag' to 'System.DateTime'
            bcomp: 3 Int32
            btos: Conformance.Printed.DynamicObjects.P+Bag String
            bconvself: 3 Int32
            biface: 3 Int32
            em: 3 Int32
            emmiss: !! RuntimeBinderException: 'Conformance.Printed.DynamicObjects.P.Empty' does not contain a definition for 'Y'
            emset: 5 Int32
            emcall: !! RuntimeBinderException: 'Conformance.Printed.DynamicObjects.P.Empty' does not contain a definition for 'Z'
            emadd: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'Conformance.Printed.DynamicObjects.P.Empty' and 'int'
            emidx: !! RuntimeBinderException: Cannot apply indexing with [] to an expression of type 'Conformance.Printed.DynamicObjects.P.Empty'
            mget: get Fooget Bar String
            mcall: Go221|b String
            mset: 9 Int32
            mtos: meta String
            mbase: !! RuntimeBinderException: Cannot apply indexing with [] to an expression of type 'Conformance.Printed.DynamicObjects.P.Meta'
            mloop: Run10Run11Run12 String
            site: 4 Int32
            site2: 3.5 Double
            exc: Microsoft.CSharp.RuntimeBinder.RuntimeBinderExceptionTrue String
            poly: i1s2d3a14c1o1 String
            visit: !! RuntimeBinderException: The call is ambiguous between the following methods or properties: 'Conformance.Printed.DynamicObjects.P.Kind(string)' and 'Conformance.Printed.DynamicObjects.P.Kind(System.Array)'
            recur: 3628800 Int32
            generic: 10.5 Double
            lambda: 15 Int32
            ret: deep String
            arrdyn: 1b3 String
            dictdyn: 8 Int32
            expr: 5 Int32
            """);
        PrintedChecks.Compare("dynamic, overloads, conversions and operators", DynamicMore.P.Passage, """
            neg: !! RuntimeBinderException: Operator '-' cannot be applied to operand of type '<null>'
            not: !! RuntimeBinderException: Operator '!' cannot be applied to operand of type '<null>'
            inc: !! RuntimeBinderException: The operand of an increment or decrement operator must be a variable, property or indexer
            nullm: !! RuntimeBinderException: Cannot perform runtime binding on a null reference
            nullc: null
            nulli: !! RuntimeBinderException: Cannot perform runtime binding on a null reference
            coal: 5 Int32
            coal2: x String
            iscast: 6 Int32
            sw: 3 Int32
            typed: objintstr String
            typed2: nint String
            typed3: lo String
            fnull: !! RuntimeBinderException: The call is ambiguous between the following methods or properties: 'Conformance.Printed.DynamicMore.P.F(string)' and 'Conformance.Printed.DynamicMore.P.F(Conformance.Printed.DynamicMore.P.Base)'
            fdbl: dbl String
            flist: enum String
            fder: base String
            fchar: int String
            fdec: obj String
            inst: inst5inst5 String
            inst2: instsqinstsq String
            inst3: !! RuntimeBinderException: The best overloaded method match for 'Conformance.Printed.DynamicMore.P.Inst(int)' has some invalid arguments
            who: derdh3 String
            base: bh String
            opt: !! ArgumentNullException: Value cannot be null. (Parameter 'value')
            intl: int String
            priv: !! RuntimeBinderException: 'Conformance.Printed.DynamicMore.P.Base.Priv()' is inaccessible due to its protection level
            prot: !! RuntimeBinderException: 'Conformance.Printed.DynamicMore.P.Base.Prot()' is inaccessible due to its protection level
            callp: privprot String
            box: 11 Int32
            map: Box:m4 Box`1
            mapg: Box:m4 Box`1
            badd: Box:b Box`1
            bimp: a String
            nested: In7 In
            bnew: Box:5 Box`1
            bnewbad: !! RuntimeBinderException: The best overloaded method match for 'Conformance.Printed.DynamicMore.P.Box<int>.Box(int)' has some invalid arguments
            out: 8c! String
            two: 5 Int32
            two2: 5 Int64
            two3: !! RuntimeBinderException: The type arguments for method 'Conformance.Printed.DynamicMore.P.Two<T>(T, T)' cannot be inferred from the usage. Try specifying the type arguments explicitly.
            two4: 5 Int32
            named: 4sTrue String
            named2: 4kFalse String
            named3: !! RuntimeBinderException: The best overload for 'Sum' does not have a parameter named 'nope'
            named4: t String
            async: 5 Int32
            seq: 1?,a?,2.5? String
            each: 6 Int32
            eachd: a1 String
            eachbad: !! RuntimeBinderException: Cannot implicitly convert type 'int' to 'System.Collections.IEnumerable'
            using: abc String
            expl: 12 Int32
            expl2: !! RuntimeBinderException: 'Conformance.Printed.DynamicMore.P.Calc' does not contain a definition for 'Add'
            expl3: 7 Int32
            pt: 13 Int32
            ptarr: 1 Int32
            e1: B E1
            e2: True Boolean
            e3: B E1
            e4: 1 Int32
            e5: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'Conformance.Printed.DynamicMore.P.E1' and 'Conformance.Printed.DynamicMore.P.E1'
            anon: x3 String
            tuple: 1b String
            tuplen: !! RuntimeBinderException: 'System.ValueTuple<int,string>' does not contain a definition for 'A'
            str: HELLOe52TrueheLLo**hello String
            interp: 5+1.50=   6.5 String
            cond: in String
            cond2: !! RuntimeBinderException: Cannot implicitly convert type 'int' to 'bool'
            andand: !! RuntimeBinderException: Operator '&&' cannot be applied to operands of type 'bool' and 'int'
            oror: True Boolean
            list: 4:cb2.5True String
            dict: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'int' and 'bool'
            dictmiss: !! KeyNotFoundException: The given key 'zz' was not present in the dictionary.
            sb: 1xc2.5 String
            dt: 2026-01-051True String
            ts: 10 Double
            guid: 00000000-0000-0000-0000-000000000000True String
            lamb: 10 Int32
            lambbad: !! RuntimeBinderException: Delegate 'System.Func<int,int>' has some invalid arguments
            lambcount: !! RuntimeBinderException: Delegate 'Func' does not take '2' arguments
            act: 7 Int32
            evt: 4 Int32
            evt2: 0 Int32
            many: 171 Int32
            chk: !! OverflowException: Arithmetic operation resulted in an overflow.
            unchk: -2147483648 Int32
            div0: !! DivideByZeroException: Attempted to divide by zero.
            shift: 2 Int32
            mix: 300 Int32
            ul: 2 UInt64
            ul2: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'ulong' and 'int'
            dm: 3.25 Decimal
            dmd: !! RuntimeBinderException: Operator '+' cannot be applied to operands of type 'decimal' and 'double'
            cc: 98 Int32
            cs: ab String
            byteop: 305 Int32
            bytes: 12 Byte
            big: 26 BigInteger
            hash: 5t-1 String
            typ: Int32 String
            ovr: ilidop2p3 String
            idx2: 7 Int32
            intd: 8 Int32
            conv: 25 Double
            convs: 5 Int32
            convi: !! RuntimeBinderException: Cannot implicitly convert type 'long' to 'int'. An explicit conversion exists (are you missing a cast?)
            iface: 2 Int32
            ret: !! RuntimeBinderException: Cannot implicitly convert type 'void' to 'object'
            ret2: ok String
            """);
        PrintedChecks.Compare("dynamic, call sites in expression trees", DynamicParts.P.Passage, """
            System.Func`2[System.Int32,System.Int32]
            Int32 Invoke(Int32)
            System.Int32
            True
            System.Func`2[System.Int32,System.Int32]
            Int32 Invoke(Int32)
            Int32 Invoke(Int32)
            8
            8
            5
            """);
        PrintedChecks.Compare("Reflection over generic types and members", Reflected.P.Passage, """
            kind: Int32
            kinds: String
            zero: 0
            make: System.Int64[]
            of: System.Collections.Generic.List`1[System.Byte]
            item: 5 5 6
            field: 3 4
            two: Int32String1b
            book: String
            bad: !! ArgumentException: Object of type 'System.String' cannot be converted to type 'System.Int32'.
            cons: T ReferenceTypeConstraint  | U NotNullableValueTypeConstraint, DefaultConstructorConstraint ValueType | V DefaultConstructorConstraint IShape | W None List`1,IComparable`1
            consm: Conformance.Printed.Reflected.P+IShape
            notparam: !! InvalidOperationException: Method may only be called on a Type for which Type.IsGenericParameter is true.
            full: null
            full2: Conformance.Printed.Reflected.P+Page`1
            full3: Conformance.
            decl: Conformance.Printed.Reflected.P+Page`1[T]
            sq: 9 4
            enums: None RemoveEmptyEntries, TrimEntries Float AllowLeadingWhite, AllowLeadingSign RoundtripKind 7 9 Any
            vals: None | RemoveEmptyEntries | TrimEntries
            parse: HexNumber
            nstyles: 10
            missing: 1dflt
            missing2: 1dflt
            count: !! TargetParameterCountException: Parameter count mismatch.
            True
            True
            True
            True
            True
            True
            System.Int32System.Collections.Generic.List`1[System.Int32]System.Collections.Generic.Dictionary`2[System.String,System.Int32[]][]System.Collections.Generic.List`1[T]nilnilnilSystem.Int32
            inherit: Equals | GetHashCode | GetType | ToString
            open: !! InvalidOperationException: Late bound operations cannot be performed on types or methods for which ContainsGenericParameters is true.
            """);
    }
}

namespace DynamicFirst
{
class P {
  static void T(string name, Func<object> f) {
    string r; try { object v = f(); r = v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture) + " " + v.GetType().Name; } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; }
    PrintedChecks.Say(name + ": " + r);
  }
  class Animal { public string Name = "x"; public int Age { get; set; } public virtual string Speak() => "..."; public string Who(object o) => "object"; public string Who(string s) => "string"; public string Who(int i) => "int"; public string Who(long i) => "long"; public string Who(double i) => "double"; public static string Make(int a, string b = "def", params int[] rest) => a + b + rest.Length; private int Hidden = 3; private int Secret() => 4; public int this[int i] => i * 2; public string this[string s] { get => s + Name; set => Name = s + value; } public event Action<int> Ev; public void Fire(int n) => Ev?.Invoke(n); public Func<int, int> Twice = x => x * 2; public void Nothing() { } public T Id<T>(T x) => x; public string Gen<T>(List<T> l) => typeof(T).Name + l.Count; public string Two<A, B>(A a, IDictionary<A, B> b) => typeof(A).Name + typeof(B).Name; public static int Count; public const int K = 9; public int Bad => throw new InvalidOperationException("bad"); public void Ref(ref int x, out string s) { x++; s = "s" + x; } }
  class Dog : Animal { public override string Speak() => "woof"; public new string Name = "dog"; public string Who(short s) => "short"; }
  struct V { public int X; public V(int x) { X = x; } public static V operator +(V a, V b) => new V(a.X + b.X); public static V operator *(V a, int k) => new V(a.X * k); public static V operator -(V a) => new V(-a.X); public static bool operator ==(V a, V b) => a.X == b.X; public static bool operator !=(V a, V b) => a.X != b.X; public static implicit operator int(V v) => v.X; public static explicit operator string(V v) => "V" + v.X; public static bool operator true(V v) => v.X != 0; public static bool operator false(V v) => v.X == 0; public override bool Equals(object o) => o is V v && v == this; public override int GetHashCode() => X; public override string ToString() => $"<{X}>"; }
  enum Color { Red, Green, Blue } [Flags] enum F { A = 1, B = 2 }
  interface IShape { double Area(); } class Sq : IShape { double IShape.Area() => 4; public double Side => 2; }
  static string Pick(int x) => "int"; static string Pick(string x) => "string"; static string Pick(object x) => "object"; static string Pick(IEnumerable<int> x) => "ints";
  static string Over(byte x) => "byte"; static string Over(uint x) => "uint"; static string Over(decimal x) => "decimal";
  static string Def(int a, int b = 5, string c = "c") => a + "," + b + "," + c;
  static string Pars(string f, params object[] a) => f + a.Length;
  internal static void Passage() {
    dynamic a = 5, b = 2.5, s = "text", n = null; dynamic an = new Dog(), sq = new Sq();
    T("add", () => a + 3); T("add2", () => a + b); T("adds", () => s + a); T("adds2", () => a + s); T("addn", () => s + n); T("sub", () => a - 7); T("mul", () => a * 2L); T("div", () => a / 2); T("mod", () => a % 3); T("divf", () => a / 2.0f); T("shift", () => a << 3); T("and", () => a & 4); T("or", () => a | 8u); T("xor", () => a ^ 1L);
    T("dec", () => a * 1.5m); T("decd", () => b * 1.5m); T("byte", () => { dynamic x = (byte)200; return x + x; }); T("bytes", () => { dynamic x = (byte)200; x += 100; return x; }); T("chr", () => { dynamic x = 'a'; return x + 1; }); T("chr2", () => { dynamic x = 'a'; x++; return x; }); T("div0", () => a / 0); T("ovf", () => { dynamic x = int.MaxValue; return checked(x + 1); }); T("ovf2", () => { dynamic x = int.MaxValue; return unchecked(x + 1); }); T("ulong", () => { dynamic x = 5ul; return x + 1u; }); T("ulongi", () => { dynamic x = 5ul; dynamic y = 1; return x + y; });
    T("lt", () => a < 6); T("ge", () => a >= 5.0); T("eq", () => a == 5); T("eq2", () => a == "5"); T("eqs", () => s == "text"); T("eqn", () => n == null); T("eqn2", () => a == null); T("ne", () => s != null); T("ltn", () => n < 3); T("not", () => { dynamic x = true; return !x; }); T("neg", () => -a); T("com", () => ~a); T("plus", () => +b); T("nots", () => !s);
    T("andalso", () => { dynamic x = false; return x && a.Foo; }); T("orelse", () => { dynamic x = false; return x || a == 5; }); T("cond", () => { dynamic x = true; return x ? 1 : 2; }); T("iff", () => { if (a > 3) return "big"; return "small"; }); T("ifbad", () => { if (a) return 1; return 2; }); T("lift", () => { dynamic x = (int?)3; return x + 1; }); T("coalesce", () => n ?? "none");
    T("inc", () => { dynamic x = 1; x++; ++x; x += 5; x -= 1; x *= 2; return x; }); T("inc2", () => { dynamic x = 1; return x++ + ++x; });
    T("len", () => s.Length); T("upper", () => s.ToUpper()); T("sub1", () => s.Substring(1, 2)); T("subbad", () => s.Substring("a")); T("subcnt", () => s.Substring(1, 2, 3)); T("nomem", () => s.Foo); T("nometh", () => s.Foo(1)); T("nulmem", () => n.Foo); T("nulmeth", () => n.Foo()); T("idx", () => s[1]); T("idxbad", () => s["a"]); T("contains", () => s.Contains("ex")); T("split", () => s.Split('x').Length); T("fmt", () => a.ToString("D3")); T("tostr", () => a.ToString()); T("gettype", () => a.GetType().Name); T("cmp", () => a.CompareTo(3));
    T("fld", () => an.Name); T("prop", () => { an.Age = 7; return an.Age; }); T("propl", () => { an.Age = (short)8; return an.Age; }); T("propbad", () => { an.Age = "x"; return an.Age; }); T("propbad2", () => { an.Age = 5L; return an.Age; }); T("compound", () => { an.Age += 5; return an.Age; }); T("speak", () => an.Speak()); T("whoi", () => an.Who(1)); T("whos", () => an.Who("s")); T("whob", () => an.Who((byte)1)); T("whod", () => an.Who(1.5f)); T("whon", () => an.Who(null)); T("whodt", () => an.Who(DateTime.Now)); T("whosh", () => an.Who((short)1)); T("whou", () => an.Who(5u)); T("priv", () => an.Hidden); T("privm", () => an.Secret()); T("static", () => an.Make(1)); T("const", () => an.K); T("bad", () => an.Bad);
    T("idxr", () => an[4]); T("idxs", () => an["k"]); T("idxset", () => { an["p"] = "q"; return ((Animal)an).Name; }); T("event", () => { int got = 0; an.Ev += (Action<int>)(x => got += x); an.Fire(3); return got; }); T("delfld", () => an.Twice(4)); T("void", () => { an.Nothing(); return "ok"; }); T("voidr", () => { object o = an.Nothing(); return o; }); T("id", () => an.Id(3)); T("id2", () => an.Id<long>(3)); T("gen", () => an.Gen(new List<string> { "a" })); T("two", () => an.Two(1, new Dictionary<int, char>())); T("genbad", () => an.Gen(3));
    T("ref", () => { int x = 1; string o; an.Ref(ref x, out o); return x + o; });
    T("expl", () => sq.Area()); T("side", () => sq.Side); T("ishape", () => ((IShape)sq).Area());
    T("pick", () => Pick(a)); T("picks", () => Pick(s)); T("pickd", () => Pick(b)); T("picki", () => Pick((dynamic)new[] { 1 })); T("pickn", () => { dynamic x = 'c'; return Pick(x); }); T("over", () => Over(a)); T("over2", () => { dynamic x = 5L; return Over(x); }); T("overc", () => { dynamic x = 'a'; return Over(x); }); T("overd", () => { dynamic x = 1.5; return Over(x); });
    T("def", () => Def(a)); T("def2", () => Def(a, c: "z")); T("def3", () => Def(b: a, a: 1)); T("pars", () => Pars(s, a, b, 3)); T("pars0", () => Pars(s)); T("pars1", () => Pars(s, new object[] { 1, 2 })); T("make", () => Animal.Make(a, "q", 1, 2, a)); T("make2", () => Animal.Make(a));
    T("ctor", () => new string('c', a)); T("ctor2", () => new V(a)); T("ctor3", () => new List<int>(a).Count); T("ctorbad", () => new V(s));
    T("math", () => Math.Max(a, 3)); T("math2", () => Math.Max(a, b)); T("math3", () => Math.Abs(-a)); T("sqrt", () => Math.Sqrt(a)); T("join", () => string.Join(",", (dynamic)new[] { "p", "q" })); T("format", () => string.Format("{0}-{1}", a, s)); T("parse", () => int.Parse((dynamic)"12")); T("wl", () => { PrintedChecks.Say(a); return 0; }); T("sb", () => new StringBuilder().Append(a).Append(s).Append(b).ToString());
    T("conv", () => { int x = a; long y = a; double d = a; return x + y + d; }); T("convbad", () => { string x = a; return x; }); T("convbad2", () => { int x = b; return x; }); T("cast", () => (int)b); T("cast2", () => (byte)a); T("cast3", () => (Color)a); T("castn", () => (int)n); T("castn2", () => (int?)n); T("casts", () => (string)n); T("castt", () => (Dog)an); T("castt2", () => (List<int>)an); T("castcs", () => (IEnumerable<char>)s);
    dynamic v = new V(3), w = new V(4); T("vadd", () => v + w); T("vmul", () => v * 2); T("vneg", () => -v); T("veq", () => v == w); T("vint", () => { int x = v; return x; }); T("vstr", () => (string)v); T("vif", () => { if (v) return "t"; return "f"; }); T("vx", () => v.X); T("vsum", () => v + 1);
    dynamic c = Color.Green; T("enumadd", () => c + 1); T("enumeq", () => c == Color.Green); T("enumlt", () => c < Color.Blue); T("enumsub", () => c - Color.Red); T("enumor", () => { dynamic f = F.A; return f | F.B; }); T("enumz", () => c == 0); T("enumbad", () => c == 1); T("enumts", () => c.ToString()); T("enumnot", () => { dynamic f = F.A; return ~f & F.B; }); T("enuminc", () => { c++; return c; });
    dynamic l = new List<int> { 3, 1, 2 }; T("ladd", () => { l.Add(5); return l.Count; }); T("lidx", () => l[0] + l[1]); T("lset", () => { l[0] = 9; l[1] += 4; return l[0] + l[1]; }); T("lforeach", () => { int t = 0; foreach (var x in l) t += x; return t; }); T("lsort", () => { l.Sort(); return l[0]; }); T("laddbad", () => { l.Add("x"); return 0; }); T("llinq", () => Enumerable.Sum((IEnumerable<int>)l)); T("lext", () => l.Sum());
    dynamic d = new Dictionary<string, object> { ["a"] = 1 }; T("didx", () => d["a"] + 1); T("dset", () => { d["b"] = new[] { 1, 2 }; return d["b"][1]; }); T("dkeys", () => d.Keys.Count); T("dmiss", () => d["zz"]); T("dforeach", () => { string t = ""; foreach (var kv in d) t += kv.Key; return t; }); T("dtry", () => { object o; return d.TryGetValue("a", out o); });
    dynamic arr = new[] { 1, 2, 3 }; T("arr", () => arr[1]); T("arrl", () => arr.Length); T("arrs", () => { arr[1] = 7; return arr[1]; }); T("arrd", () => { int[] z = { 5, 6, 7 }; return z[(dynamic)1]; }); T("arr2", () => { dynamic m = new int[2, 2]; m[1, 1] = 4; return m[1, 1]; }); T("arrbad", () => arr[9]); T("arrsb", () => { arr[0] = "x"; return 0; });
    dynamic f1 = (Func<int, int>)(x => x + 1); T("inv", () => f1(3)); T("inv2", () => f1.Invoke(3)); T("invbad", () => f1("x")); T("invn", () => a(1)); T("delplus", () => { dynamic p = (Action)(() => { }); p += (Action)(() => { }); return p.GetInvocationList().Length; });
    dynamic an1 = new { X = 1, Y = new { Z = "z" } }; T("anon", () => an1.X + an1.Y.Z); T("tuple", () => { dynamic t = (1, "b"); return t.Item1 + t.Item2; }); 
    T("using", () => { using (dynamic r = new System.IO.MemoryStream()) { r.WriteByte((byte)a); return r.Length; } }); T("interp", () => $"{a}:{b:F2}:{s}"); T("is", () => a is int); T("as", () => (s as string).Length); T("switch", () => { switch (a) { case 5: return "five"; default: return "other"; } }); T("pattern", () => a switch { int i when i > 3 => "gt", _ => "x" }); T("nullc", () => n?.Foo); T("nullc2", () => s?.Length); T("lock", () => { lock (s) return 1; }); T("tern", () => a > 1 ? s : b);
  }
}
}

namespace DynamicObjects
{
class P {
  static void T(string name, Func<object> f) {
    string r; try { object v = f(); r = v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture) + " " + v.GetType().Name; } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; }
    PrintedChecks.Say(name + ": " + r);
  }
  class Bag : DynamicObject {
    public Dictionary<string, object> D = new(); public string Real => "real"; public string RealM(int x) => "m" + x;
    public override bool TryGetMember(GetMemberBinder b, out object r) { if (D.TryGetValue(b.Name, out r)) return true; if (b.Name.StartsWith("Any")) { r = b.Name + b.IgnoreCase + b.ReturnType.Name; return true; } return false; }
    public override bool TrySetMember(SetMemberBinder b, object v) { if (b.Name == "No") return false; D[b.Name] = v; return true; }
    public override bool TryInvokeMember(InvokeMemberBinder b, object[] a, out object r) { r = b.Name + "(" + string.Join(",", a.Select(x => x ?? "null")) + ")" + b.CallInfo.ArgumentCount + string.Join("", b.CallInfo.ArgumentNames); return b.Name != "Fail"; }
    public override bool TryInvoke(InvokeBinder b, object[] a, out object r) { r = "inv" + a.Length; return true; }
    public override bool TryGetIndex(GetIndexBinder b, object[] i, out object r) { r = "ix" + string.Join("/", i); return true; }
    public override bool TrySetIndex(SetIndexBinder b, object[] i, object v) { D["i" + i[0]] = v; return true; }
    public override bool TryBinaryOperation(BinaryOperationBinder b, object arg, out object r) { r = b.Operation + ":" + arg; return b.Operation != ExpressionType.Subtract; }
    public override bool TryUnaryOperation(UnaryOperationBinder b, out object r) { r = b.Operation == ExpressionType.IsTrue ? true : b.Operation.ToString(); return true; }
    public override bool TryConvert(ConvertBinder b, out object r) { r = b.Type == typeof(int) ? 42 : b.Type == typeof(string) ? "conv" + b.Explicit : null; return r != null; }
    public override IEnumerable<string> GetDynamicMemberNames() => D.Keys;
  }
  class Empty : DynamicObject { public int X = 3; }
  class Meta : IDynamicMetaObjectProvider {
    public DynamicMetaObject GetMetaObject(Expression e) => new M(e, this);
    class M : DynamicMetaObject {
      public M(Expression e, object v) : base(e, BindingRestrictions.Empty, v) { }
      public override DynamicMetaObject BindGetMember(GetMemberBinder b) => new(Expression.Constant("get " + b.Name, typeof(object)), BindingRestrictions.GetTypeRestriction(Expression, LimitType));
      public override DynamicMetaObject BindInvokeMember(InvokeMemberBinder b, DynamicMetaObject[] a) {
        if (b.Name == "ToString") return base.BindInvokeMember(b, a);
        var call = Expression.Call(typeof(Meta).GetMethod("Go"), Expression.Constant(b.Name), Expression.NewArrayInit(typeof(object), a.Select(x => Expression.Convert(x.Expression, typeof(object)))));
        return new(call, BindingRestrictions.GetTypeRestriction(Expression, LimitType)); }
      public override DynamicMetaObject BindSetMember(SetMemberBinder b, DynamicMetaObject v) => new(Expression.Block(Expression.Assign(Expression.Field(null, typeof(Meta), "Last"), Expression.Convert(v.Expression, typeof(object))), Expression.Field(null, typeof(Meta), "Last")), BindingRestrictions.GetTypeRestriction(Expression, LimitType));
    }
    public static object Last; public static object Go(string n, object[] a) => n + a.Length + string.Join("|", a);
    public override string ToString() => "meta";
  }
  internal static void Passage() {
    dynamic e = new ExpandoObject();
    T("set", () => { e.Name = "ana"; e.Age = 3; e.Age += 4; return e.Age; }); T("get", () => e.Name + e.Age); T("miss", () => e.Zip); T("missm", () => e.Zip()); T("tostr", () => e.ToString()); T("func", () => { e.F = (Func<int, int>)(x => x * 3); return e.F(4); }); T("nest", () => { e.In = new ExpandoObject(); e.In.X = 1; return e.In.X; }); T("dict", () => string.Join(",", ((IDictionary<string, object>)e).Keys)); T("dict2", () => { var d = (IDictionary<string, object>)e; d["New"] = 5; d.Remove("Age"); return e.New + d.Count + d.ContainsKey("Age"); }); T("missage", () => e.Age);
    T("each", () => { var t = ""; foreach (KeyValuePair<string, object> p in e) t += p.Key + ";"; return t; }); T("notify", () => { var t = ""; ((INotifyPropertyChanged)e).PropertyChanged += (o, a) => t += a.PropertyName; e.Q = 1; e.Q = 2; e.Q = 2; ((IDictionary<string, object>)e).Remove("Q"); return t; }); T("notfn", () => e.New(1)); T("dup", () => { ((IDictionary<string, object>)e).Add("New", 1); return 0; }); T("list", () => { e.L = new List<int> { 1 }; e.L.Add(2); return e.L.Count; });
    dynamic b = new Bag();
    T("bget", () => { b.A = 5; return b.A; }); T("bany", () => b.AnyThing); T("bmiss", () => b.Nope); T("breal", () => b.Real + b.RealM(3)); T("bnoset", () => { b.No = 1; return 0; }); T("bcall", () => b.Hello(1, "x", null)); T("bnamed", () => b.Hello(1, who: "x")); T("bfail", () => b.Fail(1)); T("binv", () => b(1, 2)); T("bidx", () => b[1, "z"]); T("bsidx", () => { b[7] = "seven"; return b.i7; }); T("badd", () => b + 3); T("bsub", () => b - 3); T("badd2", () => 3 + b); T("blt", () => b < 3); T("bneg", () => -b); T("bif", () => { if (b) return "yes"; return "no"; }); T("bconv", () => { int x = b; return x; }); T("bcast", () => (string)b); T("bimp", () => { string x = b; return x; }); T("bconvbad", () => (DateTime)b); T("bcomp", () => { b.C = 1; b.C += 2; return b.C; }); T("btos", () => b.ToString()); T("bconvself", () => ((Bag)b).D.Count); T("biface", () => ((DynamicObject)b).GetDynamicMemberNames().Count());
    dynamic em = new Empty(); T("em", () => em.X); T("emmiss", () => em.Y); T("emset", () => { em.X = 5; return em.X; }); T("emcall", () => em.Z()); T("emadd", () => em + 1); T("emidx", () => em[0]);
    dynamic m = new Meta(); T("mget", () => m.Foo + m.Bar); T("mcall", () => m.Go2(1, "b")); T("mset", () => { m.V = 9; return Meta.Last; }); T("mtos", () => m.ToString()); T("mbase", () => m[1]); T("mloop", () => { string t = ""; for (int i = 0; i < 3; i++) t += m.Run(i); return t; });
    T("site", () => { var s = CallSite<Func<CallSite, object, object>>.Create(Microsoft.CSharp.RuntimeBinder.Binder.GetMember(CSharpBinderFlags.None, "Length", typeof(P), new[] { CSharpArgumentInfo.Create(CSharpArgumentInfoFlags.None, null) })); return s.Target(s, "four"); });
    T("site2", () => { var s = CallSite<Func<CallSite, object, object, object>>.Create(Microsoft.CSharp.RuntimeBinder.Binder.BinaryOperation(CSharpBinderFlags.None, ExpressionType.Add, typeof(P), new[] { CSharpArgumentInfo.Create(0, null), CSharpArgumentInfo.Create(0, null) })); return s.Target(s, 1, 2.5); });
    T("exc", () => { try { return ((dynamic)"x").Foo; } catch (RuntimeBinderException x) { return x.GetType().FullName + (x.InnerException == null); } });
    T("poly", () => { string t = ""; foreach (dynamic x in new object[] { 1, "ab", 2.5, new[] { 1, 2 }, 'c', 3m }) t += Kind(x) + x.ToString().Length; return t; });
    T("visit", () => string.Join("", new object[] { 1, "s", null, 2L }.Select(x => (string)Kind((dynamic)x))));
    T("recur", () => Fact((dynamic)10)); T("generic", () => Sum<double>(1.5, 2) + Sum<int>(3, 4)); T("lambda", () => { dynamic k = 3; Func<int, dynamic> f = x => x * k; return f(5); }); T("ret", () => Get().A.B); T("arrdyn", () => { dynamic[] q = { 1, "b", 3.0 }; return q[0] + q[1] + q[2]; }); T("dictdyn", () => { var q = new Dictionary<string, dynamic> { ["x"] = 4 }; return q["x"] * 2; });
    T("expr", () => { var p = Expression.Parameter(typeof(object)); var g = Expression.Dynamic(Microsoft.CSharp.RuntimeBinder.Binder.GetMember(0, "Length", typeof(P), new[] { CSharpArgumentInfo.Create(0, null) }), typeof(object), p); return Expression.Lambda<Func<object, object>>(g, p).Compile()("hello"); });
  }
  static string Kind(int x) => "i"; static string Kind(string x) => "s"; static string Kind(double x) => "d"; static string Kind(Array x) => "a"; static string Kind(object x) => "o"; static string Kind(char x) => "c";
  static dynamic Fact(dynamic n) => n <= 1 ? 1 : n * Fact(n - 1); static T Sum<T>(T a, T b) => (dynamic)a + b;
  static dynamic Get() { dynamic e = new ExpandoObject(); e.A = new { B = "deep" }; return e; }
}
}

namespace DynamicMore
{
class P {
  static void T(string name, Func<object> f) { string r; try { object v = f(); r = v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture) + " " + v.GetType().Name; } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; } PrintedChecks.Say(name + ": " + r); }
  class Box<T> { public T V; public Box(T v) { V = v; } public Box<U> Map<U>(Func<T, U> f) => new Box<U>(f(V)); public class In { public T X; public override string ToString() => "In" + X; } public static Box<T> operator +(Box<T> a, Box<T> b) => new Box<T>(b.V); public override string ToString() => "Box:" + V; public static implicit operator T(Box<T> b) => b.V; public T this[T i] => i; }
  class Base { public virtual string Who() => "base"; public string Hid() => "bh"; protected string Prot() => "prot"; public string Opt(int a, params string[] r) => a + ":" + string.Join("-", r); internal string Int() => "int"; private string Priv() => "priv"; public string Call(dynamic d) => d.Priv() + d.Prot(); }
  class Der : Base { public override string Who() => "der"; public new string Hid() => "dh"; public int Hid(int x) => x; }
  static string F(object o) => "obj"; static string F(int i) => "int"; static string F(string s) => "str"; static string F(double d) => "dbl"; static string F(IEnumerable e) => "enum"; static string F(Base b) => "base"; static string F(int? n, int m) => "nint"; static string F(long a, object b) => "lo";
  string Inst(int a) => "inst" + a; string Inst(string a) => "insts" + a; string RunInst(dynamic d) => Inst(d) + this.Inst(d);
  static void Out(int a, out int b, ref string c) { b = a * 2; c += "!"; } static T Two<T>(T a, T b) => b; static string Nm(int first, string second = "s", bool third = false) => first + second + third;
  static async Task<dynamic> Later(dynamic x) { await Task.Yield(); return x + 1; } static IEnumerable<dynamic> Seq() { yield return 1; yield return "a"; yield return 2.5; }
  enum E1 { A, B } interface ICalc { int Add(int a, int b); } class Calc : ICalc { int ICalc.Add(int a, int b) => a + b; public int Mul(int a, int b) => a * b; } struct Pt { public int X; public int Y { get; set; } public void Move(int d) { X += d; } }
  internal static void Passage() {
    T("neg", () => { dynamic d = null; return -d; }); T("not", () => { dynamic d = null; return !d; }); T("inc", () => { dynamic d = null; d++; return d; }); T("nullm", () => { dynamic d = null; return d.Foo; }); T("nullc", () => { dynamic d = null; return d?.Foo; }); T("nulli", () => { dynamic d = null; return d[0]; }); T("coal", () => { dynamic d = null; return d ?? 5; }); T("coal2", () => { dynamic d = null; d ??= "x"; return d; }); T("iscast", () => { dynamic d = 5; return d is int n ? n + 1 : 0; }); T("sw", () => { dynamic d = "hey"; return d switch { int i => i, string s => s.Length, _ => -1 }; });
    T("typed", () => { dynamic d = 5; object o = "s"; return F(o) + F(d) + F((dynamic)o); }); T("typed2", () => { dynamic d = 5; int? n = null; return F(n, d); }); T("typed3", () => { dynamic d = "z"; long l = 3; return F(l, d); }); T("fnull", () => { dynamic d = null; return F(d); }); T("fdbl", () => { dynamic d = 2.5f; return F(d); }); T("flist", () => { dynamic d = new List<int>(); return F(d); }); T("fder", () => { dynamic d = new Der(); return F(d); }); T("fchar", () => { dynamic d = 'c'; return F(d); }); T("fdec", () => { dynamic d = 1m; return F(d); });
    T("inst", () => { dynamic d = 5; return new P().RunInst(d); }); T("inst2", () => { dynamic d = "q"; return new P().RunInst(d); }); T("inst3", () => { dynamic d = 2.5; return new P().RunInst(d); }); T("who", () => { dynamic d = new Der(); return d.Who() + d.Hid() + d.Hid(3); }); T("base", () => { dynamic d = new Der(); return ((Base)d).Hid(); }); T("opt", () => { dynamic d = new Der(); return d.Opt(1) + d.Opt(1, "a") + d.Opt(1, "a", "b") + d.Opt(1, new[] { "x", "y" }) + d.Opt(1, null); }); T("intl", () => { dynamic d = new Base(); return d.Int(); }); T("priv", () => { dynamic d = new Base(); return d.Priv(); }); T("prot", () => { dynamic d = new Base(); return d.Prot(); }); T("callp", () => new Base().Call(new Base()));
    T("box", () => { dynamic b = new Box<int>(4); return b.V + b[7]; }); T("map", () => { dynamic b = new Box<int>(4); return b.Map((Func<int, string>)(x => "m" + x)); }); T("mapg", () => { dynamic b = new Box<int>(4); return b.Map<string>((Func<int, string>)(x => "m" + x)); }); T("badd", () => { dynamic b = new Box<string>("a"); return b + new Box<string>("b"); }); T("bimp", () => { dynamic b = new Box<string>("a"); string s = b; return s; }); T("nested", () => { dynamic n = new Box<int>.In { X = 5 }; n.X += 2; return n; }); T("bnew", () => { dynamic v = 5; return new Box<int>(v); }); T("bnewbad", () => { dynamic v = "5"; return new Box<int>(v); });
    T("out", () => { dynamic a = 4; int b; string c = "c"; Out(a, out b, ref c); return b + c; }); T("two", () => { dynamic a = 4; return Two(a, 5); }); T("two2", () => { dynamic a = 4; return Two(a, 5L); }); T("two3", () => { dynamic a = 4; return Two(a, "s"); }); T("two4", () => { dynamic a = "4"; return Two<object>(a, 5); }); T("named", () => { dynamic a = 4; return Nm(a, third: true); }); T("named2", () => { dynamic a = 4; return Nm(second: "k", first: a); }); T("named3", () => { dynamic a = new Many(); return a.Sum(1, nope: true); }); T("named4", () => { dynamic a = "str"; return a.Substring(startIndex: 1, length: 1); });
    T("async", () => Later(4).Result); T("seq", () => string.Join(",", Seq().Select(x => (string)(x + "?")))); T("each", () => { dynamic l = new[] { 1, 2, 3 }; int s = 0; foreach (var x in l) s += x; return s; }); T("eachd", () => { dynamic l = new Dictionary<string, int> { ["a"] = 1 }; string s = ""; foreach (var x in l) s += x.Key + x.Value; return s; }); T("eachbad", () => { dynamic l = 5; foreach (var x in l) { } return 0; }); T("using", () => { dynamic r = new StringReader("abc"); using (r) return r.ReadToEnd(); });
    T("expl", () => { dynamic c = new Calc(); return c.Mul(3, 4); }); T("expl2", () => { dynamic c = new Calc(); return c.Add(3, 4); }); T("expl3", () => { dynamic a = 3; ICalc c = new Calc(); return c.Add(a, 4); }); T("pt", () => { dynamic p = new Pt { X = 1 }; p.X = 5; p.Y = 6; p.Move(2); return p.X + p.Y; }); T("ptarr", () => { dynamic p = new[] { new Pt { X = 1 } }; return p[0].X; }); T("e1", () => { dynamic e = E1.A; return e + 1; }); T("e2", () => { dynamic e = E1.B; return e == E1.B; }); T("e3", () => { dynamic e = E1.B; return e | E1.A; }); T("e4", () => { dynamic e = E1.B; return e - E1.A; }); T("e5", () => { dynamic e = E1.B; return e + E1.A; });
    T("anon", () => { dynamic a = new { Name = "x", N = 3 }; return a.Name + a.N; });  T("tuple", () => { dynamic t = (1, "b"); return t.Item1 + t.Item2; }); T("tuplen", () => { dynamic t = (A: 1, B: "b"); return t.A; }); T("str", () => { dynamic s = "hello"; return s.ToUpper() + s[1] + s.Length + s.IndexOf("l") + s.Contains("ll") + s.Replace("l", "L") + s.PadLeft(7, '*'); }); T("interp", () => { dynamic a = 5; dynamic b = 1.5; return $"{a}+{b:0.00}={a + b,6}"; }); T("cond", () => { dynamic a = 5; return a > 3 && a < 10 ? "in" : "out"; }); T("cond2", () => { dynamic a = 5; bool b = a; return b; }); T("andand", () => { dynamic a = true; dynamic b = 5; return a && b; }); T("oror", () => { dynamic a = true; dynamic b = 5; return a || b; });
    T("list", () => { dynamic l = new List<object>(); l.Add(1); l.Add("b"); l.AddRange(new object[] { 2.5, null }); l.RemoveAt(0); l.Insert(0, 'c'); return l.Count + ":" + l[0] + l[1] + l[2] + (l[3] == null); }); T("dict", () => { dynamic d = new Dictionary<string, dynamic>(); d["a"] = new List<int> { 1 }; d["a"].Add(5); return d["a"].Count + d.ContainsKey("a") + d.Count; }); T("dictmiss", () => { dynamic d = new Dictionary<string, int>(); return d["zz"]; }); T("sb", () => { dynamic s = new StringBuilder(); s.Append(1).Append("x").Append('c').Append(2.5).AppendLine(); s.Length--; return s.ToString().Trim(); }); T("dt", () => { dynamic d = new DateTime(2026, 1, 2); return d.AddDays(3).ToString("yyyy-MM-dd") + (d - new DateTime(2026, 1, 1)).TotalDays + (d > new DateTime(2025, 1, 1)); }); T("ts", () => { dynamic d = TimeSpan.FromSeconds(5); return (d + d).TotalSeconds; }); T("guid", () => { dynamic g = Guid.Empty; return g.ToString() + (g == Guid.Empty); });
    T("lamb", () => { dynamic f = (Func<int, int, int>)((a, b) => a + b); return f(1, 2) + f.Invoke(3, 4); }); T("lambbad", () => { dynamic f = (Func<int, int>)(a => a); return f("x"); }); T("lambcount", () => { dynamic f = (Func<int, int>)(a => a); return f(1, 2); }); T("act", () => { int n = 0; dynamic f = (Action<int>)(a => n = a); f(7); return n; }); T("evt", () => { dynamic o = new Ev(); int n = 0; o.Changed += (Action<int>)(x => n += x); o.Raise(4); return n; }); T("evt2", () => { dynamic o = new Ev(); int n = 0; Action<int> h = x => n += x; o.Changed += h; o.Changed -= h; o.Raise(4); return n; });
    T("many", () => { dynamic d = new Many(); return d.Sum(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18); }); T("chk", () => { dynamic a = int.MaxValue; return checked(a + 1); }); T("unchk", () => { dynamic a = int.MaxValue; return unchecked(a + 1); }); T("div0", () => { dynamic a = 1; return a / 0; }); T("shift", () => { dynamic a = 1; return a << 33; }); T("mix", () => { dynamic a = (byte)200; dynamic b = (short)100; return a + b; }); T("ul", () => { dynamic a = 1ul; return a + 1; }); T("ul2", () => { dynamic a = 1ul; dynamic b = 1; return a + b; }); T("dm", () => { dynamic a = 1.5m; return a * 2 + 0.25m; }); T("dmd", () => { dynamic a = 1.5m; return a + 1.0; }); T("cc", () => { dynamic a = 'a'; return a + 1; }); T("cs", () => { dynamic a = 'a'; return a + "b" + null; }); T("byteop", () => { dynamic a = (byte)5; a += 300; return a; }); T("bytes", () => { byte b = 5; dynamic d = 7; b += (byte)d; return b; }); T("big", () => { dynamic a = new System.Numerics.BigInteger(5); return a * a + 1; });
    T("hash", () => { dynamic a = 5; return a.GetHashCode() + (a.Equals(5) ? "t" : "f") + a.CompareTo(6); }); T("typ", () => { dynamic a = new List<int>(); return a.GetType().GetGenericArguments()[0].Name; }); T("ovr", () => { dynamic x = new Ovr(); return x.M(1) + x.M(1L) + x.M((short)1) + x.M(1.5) + x.M("s") + x.M(new[] { 1, 2 }) + x.M(1, 2, 3); }); T("idx2", () => { dynamic x = new Ovr(); x[1, "a"] = 5; return x[2, "b"]; }); T("intd", () => { IDictionary<string, object> x = new ExpandoObject(); x["k"] = 3; dynamic d = x; d.k++; d.z = d.k * 2; return x["z"]; }); T("conv", () => { dynamic d = 5; long l = d; double f = d; object o = d; decimal m = d; int? n = d; return l + f + (int)o + (double)m + n; }); T("convs", () => { dynamic d = 5L; int i = (int)d; return i; }); T("convi", () => { dynamic d = 5L; int i = d; return i; }); T("iface", () => { dynamic d = new List<int> { 1 }; IEnumerable<int> e = d; IList l = d; return e.Count() + l.Count; }); T("ret", () => { dynamic d = new Many(); return d.Nothing(); }); T("ret2", () => { dynamic d = new Many(); d.Nothing(); return "ok"; });
  }
  class Ev { public event Action<int> Changed; public void Raise(int n) => Changed?.Invoke(n); } class Many { public int Sum(int a, int b, int c, int d, int e, int f, int g, int h, int i, int j, int k, int l, int m, int n, int o, int p, int q, int r) => a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p + q + r; public void Nothing() { } }
  class Ovr { int _v; public string M(int a) => "i"; public string M(long a) => "l"; public string M(double a) => "d"; public string M(object a) => "o"; public string M(params int[] a) => "p" + a.Length; public int this[int a, string b] { get => _v + a; set => _v = value; } }
}
}

namespace DynamicParts
{
class P { public Func<int, int> F = x => x + 1;
  internal static void Passage() {
    object o = new P(); var f = typeof(P).GetField("F").GetValue(o); PrintedChecks.Say(f.GetType()); var m = f.GetType().GetMethod("Invoke"); PrintedChecks.Say(m); PrintedChecks.Say(m.GetParameters()[0].ParameterType); PrintedChecks.Say(m.GetParameters()[0].ParameterType == typeof(int));
    Func<int, int> g = x => x + 1; PrintedChecks.Say(g.GetType()); PrintedChecks.Say(g.GetType().GetMethod("Invoke"));
    object l = (Func<int, int>)(x => x * 2); PrintedChecks.Say(l.GetType().GetMethod("Invoke")); dynamic d = l; PrintedChecks.Say(d(4)); dynamic p = o; PrintedChecks.Say(p.F(7));
    var q = Expression.Parameter(typeof(object)); var e = Expression.Dynamic(Microsoft.CSharp.RuntimeBinder.Binder.GetMember(0, "Length", typeof(P), new[] { CSharpArgumentInfo.Create(0, null) }), typeof(object), q); try { PrintedChecks.Say(Expression.Lambda<Func<object, object>>(e, q).Compile()("hello")); } catch (Exception x) { PrintedChecks.Say(x.InnerException); }
  } }
}

namespace Reflected
{
class P {
  static void T(string name, Func<object> f) { string r; try { object v = f(); r = v == null ? "null" : v is System.Collections.IEnumerable e && v is not string ? string.Join(" | ", e.Cast<object>().Select(x => x ?? "null")) : v.ToString(); } catch (Exception e) { r = "!! " + e.GetType().Name + ": " + e.Message; } PrintedChecks.Say(name + ": " + r); }
  class Page<T> { public static int Count; public static string Kind() => typeof(T).Name; public static T Zero() => default; public static T Item { get; set; } public static T[] Make(int n) => new T[n]; public static List<T> Of(T x) => new List<T> { x }; public static string Two<U>(T t, U u) => typeof(T).Name + typeof(U).Name + t + u; }
  class Book : Page<string> { } interface IShape { int Sides { get; } } struct Sq : IShape { public int Sides => 4; public int X; public void Set(int x) { X = x; } }
  class Cons<T, U, V, W> where T : class where U : struct where V : IShape, new() where W : List<T>, IComparable<W> { }
  static T Pass<T>(T x) where T : IShape => x;
  internal static void Passage() {
    T("kind", () => typeof(Page<int>).GetMethod("Kind").Invoke(null, null)); T("kinds", () => typeof(Page<string>).GetMethod("Kind").Invoke(null, null)); T("zero", () => typeof(Page<int>).GetMethod("Zero").Invoke(null, null)); T("make", () => typeof(Page<>).MakeGenericType(typeof(long)).GetMethod("Make").Invoke(null, new object[] { 2 }).GetType()); T("of", () => typeof(Page<byte>).GetMethod("Of").Invoke(null, new object[] { (byte)3 }).GetType()); T("item", () => { typeof(Page<int>).GetProperty("Item").SetValue(null, 5); typeof(Page<long>).GetProperty("Item").SetValue(null, 6L); return typeof(Page<int>).GetProperty("Item").GetValue(null) + " " + Page<int>.Item + " " + Page<long>.Item; });
    T("field", () => { Page<int>.Count = 3; Page<string>.Count = 4; return typeof(Page<int>).GetField("Count").GetValue(null) + " " + typeof(Page<string>).GetField("Count").GetValue(null); }); T("two", () => typeof(Page<int>).GetMethod("Two").MakeGenericMethod(typeof(string)).Invoke(null, new object[] { 1, "b" })); T("book", () => typeof(Book).GetMethod("Kind", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Invoke(null, null)); T("bad", () => typeof(Page<int>).GetMethod("Of").Invoke(null, new object[] { "x" }));
    T("cons", () => typeof(Cons<,,,>).GetGenericArguments().Select(a => a.Name + " " + a.GenericParameterAttributes + " " + string.Join(",", a.GetGenericParameterConstraints().Select(c => c.Name)))); T("consm", () => typeof(P).GetMethod("Pass", BindingFlags.NonPublic | BindingFlags.Static).GetGenericArguments()[0].GetGenericParameterConstraints()); T("notparam", () => typeof(int).GenericParameterPosition); T("full", () => typeof(Page<>).GetGenericArguments()[0].FullName); T("full2", () => typeof(Page<>).MakeGenericType(typeof(Page<>).GetGenericArguments()).FullName ?? "nil"); T("full3", () => typeof(Page<int>).FullName.Substring(0, 12)); T("decl", () => typeof(Page<>).GetGenericArguments()[0].DeclaringType);
    T("sq", () => { object s = new Sq { X = 2 }; typeof(Sq).GetMethod("Set").Invoke(s, new object[] { 9 }); return ((Sq)s).X + " " + typeof(IShape).GetProperty("Sides").GetValue(s); }); T("enums", () => StringSplitOptions.None + " " + (StringSplitOptions)3 + " " + NumberStyles.Float + " " + (NumberStyles)5 + " " + DateTimeStyles.RoundtripKind + " " + (DayOfWeek)7 + " " + (DayOfWeek)9 + " " + NumberStyles.Any); T("vals", () => Enum.GetNames(typeof(StringSplitOptions))); T("parse", () => Enum.Parse<NumberStyles>("HexNumber")); T("nstyles", () => Enum.GetValues<DateTimeStyles>().Length);
    T("missing", () => typeof(P).GetMethod("Opt", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, BindingFlags.OptionalParamBinding, null, new object[] { 1, Type.Missing }, null)); T("missing2", () => typeof(P).GetMethod("Opt", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { 1, Type.Missing })); T("count", () => typeof(P).GetMethod("Opt", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { 1 }));
    Q.Run(); T("inherit", () => typeof(Book).GetMethods(BindingFlags.Public | BindingFlags.Instance).Select(m => m.Name).OrderBy(x => x)); T("open", () => typeof(P).GetMethod("Pass", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { 1 }));
  }
  static string Opt(int a, string b = "dflt") => a + b;
}
class Q { static string N(string s) => (Type.GetType(s)?.ToString()) ?? "nil"; internal static void Run() { foreach (var t in new[] { typeof(List<int>), typeof(Dictionary<string, List<int>>), typeof(int[]), typeof(int[,]), typeof(List<int[]>[]), typeof(KeyValuePair<string, DateTime?>) }) PrintedChecks.Say(Type.GetType(t.FullName) == t && Type.GetType(t.AssemblyQualifiedName) == t); PrintedChecks.Say(N("System.Int32") + N("System.Collections.Generic.List`1[System.Int32]") + N("System.Collections.Generic.Dictionary`2[System.String,System.Int32[]][]") + N("System.Collections.Generic.List`1") + N("Nope") + N("System.Collections.Generic.List`1[Nope]") + N("System.Int32[") + N("System.Int32, System.Private.CoreLib")); } }
}

}
