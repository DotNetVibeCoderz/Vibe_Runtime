// Dataflow and pipelines; type descriptors and converters.
namespace Checked
{

static class FlowChecks
{
    public static void Run()
    {
        Printed.Compare("dataflow and pipelines", Flow.Passage.Run, """
            385
            0,1,2
            3,4,5
            6
            (1, x)
            5 False
            9
            boom
            line0
            line1
            line2
            """);
        Printed.Compare("descriptors and converters", Descriptors.Passage.Body, """
            Int32 Int32Converter 42 42 True
            Double DoubleConverter 1.5 1.5 True
            Boolean BooleanConverter True True True
            DateTime DateTimeConverter 01/02/2020 00:00:00 2020-01-02 True
            Guid GuidConverter 00000000-0000-0000-0000-000000000001 00000000-0000-0000-0000-000000000001 True
            DayOfWeek EnumConverter Friday Friday True
            TimeSpan TimeSpanConverter 01:02:03 01:02:03 True
            Uri UriTypeConverter http://a/b http://a/b True
            Nullable`1 NullableConverter 7 7 True
            String StringConverter s s True
            Decimal DecimalConverter 2.50 2.50 True
            Char CharConverter c c True
            Color ColorConverter Color [Red] Red True
            Point PointConverter {X=1,Y=2} 1, 2 True
            Size SizeConverter {Width=3, Height=4} 3, 4 True
            Version VersionConverter 1.2.3 1.2.3 True
            Age Int32 Age Misc  True True
            C Color C Misc  False False
            Get Int32 Get Misc  True True
            Name String Nama Data the name False True x
            changed
            n True Checked.Descriptors.P
            ArgumentException zz is not a valid value for Int32. (Parameter 'value')
            ItemAdded 2
            ItemDeleted 0
            ItemChanged 0
            """);
    }
}

namespace Flow
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using System.Threading.Tasks.Dataflow;
    using System.IO.Pipelines;
    using System.Text;
    using System.Buffers;

    static class Passage
    {
        static async Task Body()
        {
            var t = new TransformBlock<int, int>(async x => { await Task.Delay(1); return x * x; }, new ExecutionDataflowBlockOptions { MaxDegreeOfParallelism = 3 }); int sum = 0; var a = new ActionBlock<int>(x => sum += x); t.LinkTo(a, new DataflowLinkOptions { PropagateCompletion = true }); for (int i = 1; i <= 10; i++) t.Post(i); t.Complete(); await a.Completion; Printed.Say(sum);
            var b = new BatchBlock<int>(3); for (int i = 0; i < 7; i++) b.Post(i); b.Complete(); while (await b.OutputAvailableAsync()) Printed.Say(string.Join(",", await b.ReceiveAsync())); var j = new JoinBlock<int, string>(); j.Target1.Post(1); j.Target2.Post("x"); Printed.Say(await j.ReceiveAsync()); var bb = new BufferBlock<int>(); bb.Post(5); Printed.Say(bb.Receive() + " " + bb.TryReceive(out _)); var bc = new BroadcastBlock<int>(x => x); bc.Post(9); Printed.Say(await bc.ReceiveAsync());
            var bad = new ActionBlock<int>(x => throw new InvalidOperationException("boom")); bad.Post(1); try { await bad.Completion; } catch (InvalidOperationException e) { Printed.Say(e.Message); }
            var p = new Pipe(); var w = Task.Run(async () => { for (int i = 0; i < 3; i++) { await p.Writer.WriteAsync(Encoding.UTF8.GetBytes("line" + i + "\n")); } await p.Writer.CompleteAsync(); }); while (true) { var r = await p.Reader.ReadAsync(); var buf = r.Buffer; while (buf.PositionOf((byte)'\n') is SequencePosition pos) { Printed.Say(Encoding.UTF8.GetString(buf.Slice(0, pos))); buf = buf.Slice(buf.GetPosition(1, pos)); } p.Reader.AdvanceTo(buf.Start, buf.End); if (r.IsCompleted) break; } await w;
        }
        internal static void Run() => Body().GetAwaiter().GetResult();
    }
}

namespace Descriptors
{
    using System;
    using System.ComponentModel;
    using System.Drawing;
    using System.Globalization;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            foreach (var (t, s) in new (Type, string)[] { (typeof(int), "42"), (typeof(double), "1.5"), (typeof(bool), "true"), (typeof(DateTime), "2020-01-02"), (typeof(Guid), "00000000-0000-0000-0000-000000000001"), (typeof(DayOfWeek), "Friday"), (typeof(TimeSpan), "01:02:03"), (typeof(Uri), "http://a/b"), (typeof(int?), "7"), (typeof(string), "s"), (typeof(decimal), "2.50"), (typeof(char), "c"), (typeof(Color), "Red"), (typeof(Point), "1, 2"), (typeof(Size), "3, 4"), (typeof(Version), "1.2.3") }) { var c = TypeDescriptor.GetConverter(t); var v = c.ConvertFromInvariantString(s); Printed.Say(t.Name + " " + c.GetType().Name + " " + v + " " + c.ConvertToInvariantString(v) + " " + c.CanConvertFrom(typeof(string))); }
            foreach (PropertyDescriptor p in TypeDescriptor.GetProperties(typeof(P)).Sort()) Printed.Say(p.Name + " " + p.PropertyType.Name + " " + p.DisplayName + " " + p.Category + " " + p.Description + " " + p.IsReadOnly + " " + p.IsBrowsable + " " + p.Attributes.OfType<DefaultValueAttribute>().FirstOrDefault()?.Value);
            var x = new P(); var pd = TypeDescriptor.GetProperties(x)["Name"]; pd.AddValueChanged(x, (s, e) => Printed.Say("changed")); pd.SetValue(x, "n"); Printed.Say(x.Name + " " + pd.ShouldSerializeValue(x) + " " + TypeDescriptor.GetClassName(x)); try { TypeDescriptor.GetConverter(typeof(int)).ConvertFromString("zz"); } catch (Exception e) { Printed.Say(e.GetType().Name + " " + e.Message); } var bl = new BindingList<int> { 1, 2 }; bl.ListChanged += (s, e) => Printed.Say(e.ListChangedType + " " + e.NewIndex); bl.Add(3); bl.RemoveAt(0); bl[0] = 9;
        }
    }

    class P { [DisplayName("Nama"), Category("Data"), Description("the name"), DefaultValue("x")] public string Name { get; set; } [ReadOnly(true)] public int Age { get; set; } [Browsable(false)] public Color C { get; set; } public int Get => 1; }
}

}
