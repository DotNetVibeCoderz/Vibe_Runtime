// What the debug adapter tests look at: objects, arrays, strings, a struct,
// auto-properties, and a second thread with a breakpoint of its own.
// tests/rustnet-cli/tests/dap.rs finds lines by the marker comments.
using System;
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

    public static int Main(string[] args)
    {
        var fern = new Plant { Name = "Pakis", Height = 40, Flowering = false, Grade = 'B', Leaves = new[] { 3, 5, 8 } };
        var orchid = new Plant { Name = "Anggrek", Height = 25, Flowering = true, Grade = 'A', Place = new Spot { X = 2, Y = 7 }, Neighbour = fern };
        string label = "kebun";
        Grow(orchid, 5);
        s_total += Twice(Math.Max(0, Rows - 4));
        var thread = new Thread(Worker);
        thread.Start(3);
        thread.Join();
        Console.WriteLine(label + " " + orchid.Height + " " + s_total);
        return 0;
    }
}
