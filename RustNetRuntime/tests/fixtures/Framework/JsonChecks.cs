// System.Text.Json, and the enums it writes by name.
namespace Checked
{

static class JsonChecks
{
    public static void Run()
    {
        Printed.Compare("JSON", Json.Passage.Body, """
            {"Name":"Ani","Age":30,"Tags":["a","b"],"Home":{"Street":"Jl. \u0022X\u0022","No":5},"When":"2025-01-02T03:04:05+07:00","Kind":1,"Map":{"k":1.5},"Note":null}
            {
              "name": "Ani",
              "age": 30,
              "tags": [
                "a",
                "b"
              ],
              "home": {
                "street": "Jl. \u0022X\u0022",
                "no": 5
              },
              "when": "2025-01-02T03:04:05+07:00",
              "kind": "Two",
              "map": {
                "k": 1.5
              }
            }
            Ani30a,bAddress { Street = Jl. "X", No = 5 }2025-01-02T03:04:05.0000000+07:00Two1.5
            6
            {"a":1,"b":[1.5,2],"c":null,"d":"x","e":1.10,"f":"2025-01-01T00:00:00","g":"00000000-0000-0000-0000-000000000000","h":"00:00:01.5000000"}
            The JSON value could not be converted to System.Int32. Path: $.Age | LineNumber: 0 | BytePositionInLine: 10.
            '}' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 5.
            True é 2
            a=[1,{"b":true}] Array
            c=é String
            {"x":{"y":[1,2,3]},"z":"new"}
            3
            {
              "q": 1,
              "r": [
                1,
                "2",
                null
              ]
            }
            {
              "n": 1.5,
              "s": "\u003C\u0026\u003E",
              "a": [
                true,
                null
              ]
            }
            StartObject PropertyName StartArray Number Number String EndArray EndObject
            {"$type":"circle","R":2}
            3
            {"a":1,"b":[1],"c":null}
            {"Id":1,"text":"x"}
            Rec { Id = 5, Text = t }
            [1.7976931348623157E+308,0.1,1E-07,100]1.1"\u2028\u00E9\u003C\u003E\u0027"
            ci
            """);
        Printed.Compare("enums by name", Enums.Passage.Body, """
            DayOfWeek: Sunday=0 Monday=1 Tuesday=2 Wednesday=3 Thursday=4 Friday=5 Saturday=6
            DateTimeKind: Unspecified=0 Utc=1 Local=2
            StringSplitOptions: None=0 RemoveEmptyEntries=1 TrimEntries=2
            FileMode: CreateNew=1 Create=2 Open=3 OpenOrCreate=4 Truncate=5 Append=6
            {}
            Sunday None
            <?xml version="1.0" encoding="utf-16"?>
            <W xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <D>Sunday</D>
              <S>None</S>
            </W>
            Sunday None
            Friday 7
            True 7 1
            """);
    }
}

namespace Json
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Text.Json.Serialization;
    using System.Collections.Generic;
    using System.Text;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var p = new Person { Name = "Ani", Age = 30, Tags = new() { "a", "b" }, Home = new Address("Jl. \"X\"", 5), When = new DateTimeOffset(2025,1,2,3,4,5,TimeSpan.FromHours(7)), Kind = Kind.Two, Map = new() { ["k"] = 1.5 }, Note = null };
            var s = JsonSerializer.Serialize(p); Printed.Say(s); Printed.Say(JsonSerializer.Serialize(p, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() } }));
            var q = JsonSerializer.Deserialize<Person>(s); Printed.Say(q.Name + q.Age + string.Join(",", q.Tags) + q.Home + q.When.ToString("o") + q.Kind + q.Map["k"]);
            Printed.Say(JsonSerializer.Deserialize<int[]>("[1,2,3]").Sum()); Printed.Say(JsonSerializer.Serialize(new { a = 1, b = new[] { 1.5, 2 }, c = (string)null, d = 'x', e = 1.10m, f = new DateTime(2025,1,1), g = Guid.Empty, h = TimeSpan.FromSeconds(1.5) }));
            try { JsonSerializer.Deserialize<Person>("{\"Age\":\"x\"}"); } catch (JsonException e) { Printed.Say(e.Message); } try { JsonDocument.Parse("{\"a\":}"); } catch (JsonException e) { Printed.Say(e.Message); }
            using var doc = JsonDocument.Parse("{\"a\":[1,{\"b\":true}],\"c\":\"\\u00e9\"}"); Printed.Say(doc.RootElement.GetProperty("a")[1].GetProperty("b").GetBoolean() + " " + doc.RootElement.GetProperty("c").GetString() + " " + doc.RootElement.GetProperty("a").GetArrayLength()); foreach (var e in doc.RootElement.EnumerateObject()) Printed.Say(e.Name + "=" + e.Value + " " + e.Value.ValueKind);
            var n = JsonNode.Parse("{\"x\":{\"y\":[1,2]}}"); n["x"]["y"].AsArray().Add(3); n["z"] = "new"; Printed.Say(n.ToJsonString()); Printed.Say((int)n["x"]["y"][2]); var jo = new JsonObject { ["q"] = 1, ["r"] = new JsonArray(1, "2", null) }; Printed.Say(jo);
            var ms = new System.IO.MemoryStream(); using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) { w.WriteStartObject(); w.WriteNumber("n", 1.5); w.WriteString("s", "<&>"); w.WriteStartArray("a"); w.WriteBooleanValue(true); w.WriteNullValue(); w.WriteEndArray(); w.WriteEndObject(); } Printed.Say(Encoding.UTF8.GetString(ms.ToArray()));
            var rd = new Utf8JsonReader("{\"a\":[1,2.5,\"x\"]} "u8); while (rd.Read()) Printed.Put(rd.TokenType + " "); Printed.Say();
            Printed.Say(JsonSerializer.Serialize<Shape>(new Circle { R = 2 })); Printed.Say(((Circle)JsonSerializer.Deserialize<Shape>("{\"$type\":\"circle\",\"R\":3}")).R); Printed.Say(JsonSerializer.Serialize(new Dictionary<string, object> { ["a"] = 1, ["b"] = new List<int> { 1 }, ["c"] = null })); Printed.Say(JsonSerializer.Serialize(new Rec(1, "x"))); Printed.Say(JsonSerializer.Deserialize<Rec>("{\"Id\":5,\"text\":\"t\"}"));
            Printed.Say(JsonSerializer.Serialize(new[] { double.MaxValue, 0.1, 1e-7, 100 }) + JsonSerializer.Serialize(1.1f) + JsonSerializer.Serialize("\u2028é<>'")); Printed.Say(JsonSerializer.Deserialize<Person>("{\"name\":\"ci\",\"extra\":1}", new JsonSerializerOptions(JsonSerializerDefaults.Web)).Name);
        }
    }

    enum Kind { One, Two } record Address(string Street, int No); record Rec(int Id, [property: JsonPropertyName("text")] string Text);
    class Person { public string Name { get; set; } public int Age { get; set; } public List<string> Tags { get; set; } public Address Home { get; set; } public DateTimeOffset When { get; set; } public Kind Kind { get; set; } public Dictionary<string, double> Map { get; set; } public string Note { get; set; } [JsonIgnore] public int Hidden => 1; }
    [JsonDerivedType(typeof(Circle), "circle")] class Shape { } class Circle : Shape { public double R { get; set; } }
}

namespace Enums
{
    using System;
    using System.IO;
    using System.Reflection;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Xml.Serialization;
    using System.ComponentModel;
    using System.Globalization;

    static class Passage
    {
        internal static void Body()
        {
            foreach (var t in new[] { typeof(DayOfWeek), typeof(DateTimeKind), typeof(StringSplitOptions), typeof(FileMode) }) { Printed.Put(t.Name + ": "); foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static)) Printed.Put(f.Name + "=" + Convert.ToInt64(f.GetRawConstantValue()) + (f.FieldType == t ? "" : "!") + (f.GetValue(null).Equals(Enum.Parse(t, f.Name)) ? "" : "?") + " "); Printed.Say(); }
            var o = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } }; Printed.Say(JsonSerializer.Serialize(new W { D = DayOfWeek.Friday, S = StringSplitOptions.TrimEntries }, o)); var w = JsonSerializer.Deserialize<W>("{\"D\":\"monday\",\"S\":\"removeEmptyEntries\"}", o); Printed.Say(w.D + " " + w.S);
            var x = new XmlSerializer(typeof(W)); var sw = new StringWriter(); x.Serialize(sw, w); Printed.Say(sw.ToString().Replace("\r", "")); var b = (W)x.Deserialize(new StringReader(sw.ToString().Replace("Monday", "Sunday"))); Printed.Say(b.D + " " + b.S);
            Printed.Say(TypeDescriptor.GetConverter(typeof(DayOfWeek)).ConvertFromString("Friday") + " " + TypeDescriptor.GetConverter(typeof(DayOfWeek)).GetStandardValues().Count);
            Printed.Say(typeof(DayOfWeek).GetField("Friday").IsLiteral + " " + typeof(DayOfWeek).GetFields(BindingFlags.Public | BindingFlags.Static).Length + " " + typeof(DayOfWeek).GetMember("Monday").Length);
        }
    }

    public class W { public DayOfWeek D; public StringSplitOptions S; }
}

}
