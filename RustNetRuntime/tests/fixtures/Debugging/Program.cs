// What the debug adapter tests look at: objects, arrays, strings, a struct,
// auto-properties, and a second thread with a breakpoint of its own.
// tests/rustnet-cli/tests/dap.rs finds lines by the marker comments.
using System;
using System.Threading;

public struct Spot
{
    public int X;
    public int Y;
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
}

public static class Program
{
    static int s_total;

    static int Grow(Plant plant, int by)
    {
        plant.Height += by; // BREAK-GROW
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
        var thread = new Thread(Worker);
        thread.Start(3);
        thread.Join();
        Console.WriteLine(label + " " + orchid.Height + " " + s_total);
        return 0;
    }
}
