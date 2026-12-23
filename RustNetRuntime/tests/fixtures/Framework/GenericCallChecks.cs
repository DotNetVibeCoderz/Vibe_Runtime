// Generic methods and classes calling each other.
namespace Checked
{

static class GenericCallChecks
{
    public static void Run()
    {
        Printed.Compare("generic helpers", Helpers.Passage.Body, """
            Run System.Int32System.Int64
            Go System.Int32 System.Int64
            Ex System.Int32
            Go System.Int32 System.Int64
            Go System.Int32 System.Int32
            Go System.Int64 System.Int32
            One System.Int32
            Pub System.Int32
            Go System.Int32 System.Int64
            Ex System.Int32
            Go System.Int32 System.Int64
            Go System.Int32 System.Int32
            Go System.Int64 System.Int32
            One System.Int32
            F System.Int32System.Int64
            Run System.Int32System.Int64
            Go System.Int32 System.Int64
            G System.Int32System.Int64
            Go System.Int32 System.Int64
            """);
        Printed.Compare("virtual generic methods", Dispatch.Passage.Body, """
            TU UT
            TU ut
            TU ut
            tu UT
            """);
        Printed.Compare("generic virtuals", Virtuals.Passage.Body, """
            onex twoy base3z
            TU ut
            g1g2
            oneq
            caught c
            caught d
            caught Column 'id' is constrained to be unique.  Value '1' is already present.
            """);
        Printed.Compare("unboxing to a type parameter", Unboxing.Passage.Body, """
            30
            30
            s
            True
            False
            31
            6
            """);
    }
}

namespace Helpers
{
    using System;

    static class Passage
    {
        internal static void Body()
        {

            new Help<int, long>().Run(); ((IH<int>)new Help<int, long>()).Execute(); new Help<int, long>().Pub(); M<int>.E<long>().Execute(); M<int>.F<long>(); M<int>.G<long>(null);
        }
    }

    interface IH<T> { void Execute(); }
    class M<T> { public static IH<T> E<K>() => new Help<T, K>(); public static void F<K>() { Printed.Say("F " + typeof(T) + typeof(K)); new Help<T, K>().Run(); } public static void G<K>(Help<T, K> p) { Printed.Say("G " + typeof(T) + typeof(K)); Spool.Go<T, K>(); } }
    class Help<TI, TG> : IH<TI> { public void Run() { Printed.Say("Run " + typeof(TI) + typeof(TG)); Spool.Go<TI, TG>(); } public virtual void Pub() { Printed.Say("Pub " + typeof(TI)); Spool.Go<TI, TG>(); } void IH<TI>.Execute() { Printed.Say("Ex " + typeof(TI)); Spool.Go<TI, TG>(); Spool.Go<TI, int>(); Spool.Go<TG, TI>(); Spool.One<TI>(); } }
    class Spool { internal static void Go<TI, TG>() { Printed.Say("Go " + typeof(TI) + " " + typeof(TG)); } internal static void One<TI>() { Printed.Say("One " + typeof(TI)); } }
}

namespace Dispatch
{
    using System;

    static class Passage
    {
        internal static void Body()
        {
            A a = new A(); Printed.Say(a.Two<int, string>(1, "s") + " " + a.Two<int, string>("s", 1));
            a = new B(); Printed.Say(a.Two<int, string>(1, "s") + " " + a.Two<int, string>("s", 1)); Printed.Say(a.Two<int, long>(1, 2L) + " " + a.Two<long, int>(1, 2L));
            a = new C(); Printed.Say(a.Two<int, string>(1, "s") + " " + a.Two<int, string>("s", 1));
        }
    }

    class A { public virtual string Two<T, U>(T a, U b) => "TU"; public virtual string Two<T, U>(U a, T b) => "UT"; }
    class B : A { public override string Two<T, U>(U a, T b) => "ut"; }
    class C : A { public override string Two<T, U>(T a, U b) => "tu"; }
}

namespace Virtuals
{
    using System;
    using System.Data;

    static class Passage
    {
        internal static void Body()
        {
            A a = new B(); Printed.Say(a.Make<int>("x") + " " + a.Make<int, string>("y") + " " + a.Make<int, string, long>("z")); Printed.Say(a.Two<int, string>(1, "s") + " " + a.Two<int, string>("s", 1));
            I i = new C(); Printed.Say(i.G<int>(1) + i.G<int, int>(1)); Printed.Say(new B().Make<int>("q"));
            try { throw new ConstraintException("c"); } catch (ConstraintException e) { Printed.Say("caught " + e.Message); }
            try { throw new InvalidConstraintException("d"); } catch (DataException e) { Printed.Say("caught " + e.Message); }
            var t = new DataTable("t"); t.Columns.Add("id", typeof(int)).Unique = true; t.Rows.Add(1); try { t.Rows.Add(1); } catch (ConstraintException e) { Printed.Say("caught " + e.Message); }
        }
    }

    abstract class A { public abstract string Make<T>(string s); public abstract string Make<T, U>(string s); public virtual string Make<T, U, V>(string s) => "base3" + s; public virtual string Two<T, U>(T a, U b) => "TU"; public virtual string Two<T, U>(U a, T b) => "UT"; }
    class B : A { public override string Make<T>(string s) => "one" + s; public override string Make<T, U>(string s) => "two" + s; public override string Two<T, U>(U a, T b) => "ut"; }
    interface I { string G<T>(T a); string G<T, U>(T a); } class C : I { public string G<T>(T a) => "g1"; public string G<T, U>(T a) => "g2"; }
}

namespace Unboxing
{
    using System;
    using System.Reflection;

    static class Passage
    {
        internal static void Body()
        {
            object o = 30; Printed.Say(Ext.Field<int>(o)); Printed.Say(Ext.Field<int?>(o)); Printed.Say(Ext.Field<string>("s")); Printed.Say(Ext.Field<int?>(DBNull.Value) == null); Printed.Say(Ext.Field<int>(o) > 40); int? n = Ext.Field<int?>(o); Printed.Say(n + 1); Printed.Say(Ext.Field<long>(5L) + 1);
        }
    }

    static class Ext { public static T Field<T>(object row) => UnboxT<T>.s_unbox(row);
    private static class UnboxT<T> { internal static readonly Func<object, T> s_unbox = Create();
     private static Func<object, T> Create() { if (typeof(T).IsValueType) { if (default(T) == null) return (Func<object, T>)Delegate.CreateDelegate(typeof(Func<object, T>), typeof(UnboxT<T>).GetMethod("NullableField", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(Nullable.GetUnderlyingType(typeof(T)))); return ValueField; } return ReferenceField; }
     static T ReferenceField(object value) => value == DBNull.Value ? default : (T)value;
     static T ValueField(object value) { if (value == DBNull.Value) throw new InvalidCastException(); return (T)value; }
     static E? NullableField<E>(object value) where E : struct { if (value == DBNull.Value) return default; return new E?((E)value); } } }
}

}
