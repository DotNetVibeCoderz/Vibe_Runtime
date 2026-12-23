// What the debug adapter tests look at: objects, arrays, strings, a struct,
// auto-properties, and a second thread with a breakpoint of its own.
// tests/rustnet-cli/tests/dap.rs finds lines by the marker comments.
using System;
using System.Diagnostics;
using System.Threading;

public struct Spot
{
    public int X;
    public int Y;
    // a struct's method and operator: evaluate runs them on a copy
    public int Sum() => X + Y;
    public static Spot operator +(Spot a, Spot b) => new Spot { X = a.X + b.X, Y = a.Y + b.Y };
    public override string ToString() => "(" + X + "," + Y + ")";
}

public class Plant
{
    public string Name { get; set; }
    public int Height;
    public bool Flowering;
    public char Grade;
    public Spot Place;
    public int[] Leaves;
    public Plant Neighbour;
    // computed: evaluate runs the getter, the override, the method
    public int Doubled => Height * 2;
    public int Wilted => throw new InvalidOperationException("layu");
    public bool TallerThan(int than) => Height > than;
    public bool Named(string prefix) => Name.StartsWith(prefix);
    public override string ToString() => Name + "/" + Height;
}

// Types that say how a debugger shows them: text and expressions with the
// object as `this` -- fields, getters, calls, a static, a nested object, a
// format after the comma -- and an expression that cannot be read.
[DebuggerDisplay("{Name,nq} #{Number} ({Rows * Columns} petak, {Label()}) {Kind}")]
public class Bed
{
    public string Name { get; set; }
    public int Number;
    public int Rows, Columns;
    public char Kind = 'S';
    public static int Beds = 2;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    public int Hidden = 99;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    public int Unlisted { get; set; }
    public string Label() => Name + "!";
    public int Wilted => throw new InvalidOperationException("layu");
}

[DebuggerDisplay(@"\{ {Beds} bedengan, {Flags,h}, {Nope}, {Wilted}, {Tree}, {Empty}, {(Flags > 3 ? ""ya"" : ""tidak""),nq} }")]
public class RaisedBed : Bed
{
    public int Flags = 31;
    public Plant Tree = new Plant { Name = "Jati", Height = 9 };
    public string Empty;
}

public class PlainBed : Bed { }

public static class Program
{
    static int s_total;
    const int Rows = 4;

    // a static method evaluate can call
    static int Twice(int value) => value * 2;

    static int Grow(Plant plant, int by)
    {
        bool big = by > 3;
        char mark = 'G';
        plant.Height += by; // BREAK-GROW
        if (big && mark == 'G') s_total += 0;
        return plant.Height;
    }

    static void Worker(object state)
    {
        int rounds = (int)state;
        for (int i = 0; i < rounds; i++)
        {
            Interlocked.Add(ref s_total, i); // BREAK-WORKER
        }
    }

    static int Show(Bed bed, Bed raised, Bed[] all)
    {
        var born = new { Name = "Melati", Age = 3 };
        return all.Length + born.Age; // BREAK-SHOW
    }

    public static int Main(string[] args)
    {
        var fern = new Plant { Name = "Pakis", Height = 40, Flowering = false, Grade = 'B', Leaves = new[] { 3, 5, 8 } };
        var orchid = new Plant { Name = "Anggrek", Height = 25, Flowering = true, Grade = 'A', Place = new Spot { X = 2, Y = 7 }, Neighbour = fern };
        string label = "kebun";
        Grow(orchid, 5);
        s_total += Twice(Math.Max(0, Rows - 4));
        var bed = new Bed { Name = "Utara", Number = 7, Rows = 3, Columns = 4 };
        Show(bed, new RaisedBed { Name = "Teras" }, new[] { bed, new PlainBed { Name = "Selatan", Number = 8 } });
        var thread = new Thread(Worker);
        thread.Start(3);
        thread.Join();
        Console.WriteLine(label + " " + orchid.Height + " " + s_total);
        return 0;
    }
}
