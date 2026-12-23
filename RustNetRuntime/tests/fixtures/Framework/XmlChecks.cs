// System.Xml: the readers and writers, LINQ to XML, the serializer, schemas
// and XSLT, which are .NET's own assemblies here.
namespace Checked
{

static class XmlChecks
{
    public static void Run()
    {
        Printed.Compare("documents", Documents.P.Body, """
            Element a  1
            Element b  0
            Text  hi 0
            EndElement b  0
            Comment   c  0
            Element c  0
            EndElement a  0
            <?xml version="1.0" encoding="utf-16"?>
            <root k="v &amp; &lt;w&gt;">
              <item>one</item>
            </root>
            pen 1
            book 2
            <shop>
              <item id="1" price="2.5">pen</item>
              <item id="2" price="7">book</item>
              <item id="3">cup</item>
            </shop>
            t
            <r><x n="5">t</x><y /></r>
            bad XmlException: The 'b' start tag on line 1 position 5 does not match the end tag of 'a'. Line 1, position 9.
            """);
        Printed.Compare("the XML serializer", Serializer.Passage.Body, """
            <?xml version="1.0" encoding="utf-16"?>
            <order xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" id="7">
              <lines>
                <line Sku="x">
                  <Qty>2</Qty>
                </line>
                <line Sku="y" />
              </lines>
              <When>2024-01-02T03:04:05Z</When>
              <Kind>bee</Kind>
              <Total>12.50</Total>
              <tag>a</tag>
              <tag>b</tag>
              <Maybe xsi:nil="true" />
            </order>
            7 2024-01-02T03:04:05.0000000Z B 12.50 a,b 2 2
            <?xml version="1.0" encoding="utf-16"?>
            <ArrayOfInt xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <int>1</int>
              <int>2</int>
              <int>3</int>
            </ArrayOfInt>
            3
            There is an error in XML document (1, 2). | <Nope xmlns=''> was not expected.
            <ArrayOfShape><Shape p2:type="Circle" xmlns:p2="http://www.w3.org/2001/XMLSchema-instance"><R>2</R></Shape><Shape><Name>s</Name></Shape></ArrayOfShape>
            """);
        Printed.Compare("schemas", Schemas.Passage.Body, """
            1 True 1
            -- <a k='abc'><n>1</n></a>
            -- <a k='ab1'><n>x</n></a>
            Error: The 'k' attribute is invalid - The value 'ab1' is invalid according to its datatype 'String' - The Pattern constraint failed.
            Error: The 'n' element is invalid - The value 'x' is invalid according to its datatype 'http://www.w3.org/2001/XMLSchema:int' - The string 'x' is not a valid Int32 value.
            -- <a><n>1</n><n>2</n><n>3</n></a>
            Error: The required attribute 'k' is missing.
            Error: The element 'a' has invalid child element 'n'. List of possible elements expected: 'd'.
            -- <a k='toolong'><q/></a>
            Error: The 'k' attribute is invalid - The value 'toolong' is invalid according to its datatype 'String' - The actual length is greater than the MaxLength value.
            Error: The element 'a' has invalid child element 'q'. List of possible elements expected: 'n'.
            -- <b/>
            Error: The 'b' element is not declared.
            1 18 The 'n' element is invalid - The value 'z' is invalid according to its datatype 'http://www.w3.org/2001/XMLSchema:int' - The string 'z' is not a valid Int32 value.
            """);
        Printed.Compare("transforms", Transforms.Passage.Body, """
            <o><v>1:a</v><v>3:c</v><s>4</s></o>
            """);
    }
}

namespace Documents
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Xml;
    using System.Xml.Linq;

    static class P
    {
        static void T(string name, Action a) { try { a(); } catch (Exception e) { Printed.Say(name + " " + e.GetType().Name + ": " + e.Message); } }
        internal static void Body()
        {
            T("reader", () => { using var r = XmlReader.Create(new StringReader("<a x='1'><b>hi</b><!-- c --><c/></a>")); while (r.Read()) Printed.Say(r.NodeType + " " + r.Name + " " + r.Value + " " + r.AttributeCount); });
            T("writer", () => { var sb = new StringBuilder(); using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true })) { w.WriteStartDocument(); w.WriteStartElement("root"); w.WriteAttributeString("k", "v & <w>"); w.WriteElementString("item", "one"); w.WriteEndElement(); } Printed.Say(sb); });
            T("xdoc", () => { var d = XDocument.Parse("<shop><item id='1' price='2.5'>pen</item><item id='2' price='7'>book</item></shop>"); foreach (var e in d.Root.Elements("item").Where(e => (double)e.Attribute("price") > 1)) Printed.Say(e.Value + " " + (int)e.Attribute("id")); d.Root.Add(new XElement("item", new XAttribute("id", 3), "cup")); Printed.Say(d); });
            T("dom", () => { var d = new XmlDocument(); d.LoadXml("<r><x n='5'>t</x></r>"); Printed.Say(d.SelectSingleNode("/r/x[@n=5]").InnerText); d.DocumentElement.AppendChild(d.CreateElement("y")); Printed.Say(d.OuterXml); });
            T("bad", () => XDocument.Parse("<a><b></a>"));
        }
    }
}

namespace Serializer
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Xml;
    using System.Xml.Serialization;
    using System.Xml.Schema;
    using System.Xml.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var ser = new XmlSerializer(typeof(Order)); var o = new Order { Id = 7, When = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc), Kind = Kind.B, Total = 12.50m, Tags = { "a", "b" }, Lines = new[] { new Line { Sku = "x", Qty = 2 }, new Line { Sku = "y" } } };
            var sw = new StringWriter(); ser.Serialize(sw, o); Printed.Say(sw);
            var back = (Order)ser.Deserialize(new StringReader(sw.ToString())); Printed.Say(back.Id + " " + back.When.ToString("o") + " " + back.Kind + " " + back.Total + " " + string.Join(",", back.Tags) + " " + back.Lines.Length + " " + back.Lines[0].Qty + " " + back.Note);
            var l = new XmlSerializer(typeof(List<int>)); sw = new StringWriter(); l.Serialize(sw, new List<int> { 1, 2, 3 }); Printed.Say(sw); Printed.Say(((List<int>)l.Deserialize(new StringReader(sw.ToString()))).Count);
            try { ser.Deserialize(new StringReader("<Nope/>")); } catch (InvalidOperationException e) { Printed.Say(e.Message + " | " + e.InnerException?.Message); }
            var ns = new XmlSerializerNamespaces(); ns.Add("", ""); var ws = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false }; sw = new StringWriter(); using (var w = XmlWriter.Create(sw, ws)) new XmlSerializer(typeof(Shape[]), new[] { typeof(Circle) }).Serialize(w, new Shape[] { new Circle { R = 2 }, new Shape { Name = "s" } }, ns); Printed.Say(sw);
        }
    }

    public enum Kind { A, [XmlEnum("bee")] B }
    [XmlRoot("order")] public class Order { [XmlAttribute("id")] public int Id; public DateTime When { get; set; } public Kind Kind { get; set; } public decimal Total { get; set; } [XmlElement("tag")] public List<string> Tags { get; } = new(); [XmlArray("lines"), XmlArrayItem("line")] public Line[] Lines; public string Note; [XmlIgnore] public int Hidden = 5; public int? Maybe { get; set; } }
    public class Line { [XmlAttribute] public string Sku; [System.ComponentModel.DefaultValue(0)] public int Qty; }
    public class Shape { public string Name; } public class Circle : Shape { public double R; }
}

namespace Schemas
{
    using System;
    using System.IO;
    using System.Xml;
    using System.Xml.Schema;
    using System.Xml.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var xsd = "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'><xs:element name='a'><xs:complexType><xs:sequence><xs:element name='n' type='xs:int' maxOccurs='2'/><xs:element name='d' type='xs:date' minOccurs='0'/></xs:sequence><xs:attribute name='k' use='required'><xs:simpleType><xs:restriction base='xs:string'><xs:pattern value='[a-z]+'/><xs:maxLength value='3'/></xs:restriction></xs:simpleType></xs:attribute></xs:complexType></xs:element></xs:schema>";
            var set = new XmlSchemaSet(); set.Add("", XmlReader.Create(new StringReader(xsd))); set.Compile(); Printed.Say(set.Count + " " + set.IsCompiled + " " + set.GlobalElements.Count);
            foreach (var x in new[] { "<a k='abc'><n>1</n></a>", "<a k='ab1'><n>x</n></a>", "<a><n>1</n><n>2</n><n>3</n></a>", "<a k='toolong'><q/></a>", "<b/>" }) { Printed.Say("-- " + x); XDocument.Parse(x).Validate(set, (s, e) => Printed.Say(e.Severity + ": " + e.Message)); }
            var rs = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = set }; try { using var r = XmlReader.Create(new StringReader("<a k='abc'><n>z</n></a>"), rs); while (r.Read()) { } } catch (XmlSchemaValidationException e) { Printed.Say(e.LineNumber + " " + e.LinePosition + " " + e.Message); }
        }
    }
}

namespace Transforms
{
    using System;
    using System.IO;
    using System.Xml;
    using System.Xml.Xsl;

    static class Passage
    {
        internal static void Body()
        {
            var x = new XslCompiledTransform(); x.Load(XmlReader.Create(new StringReader("<xsl:stylesheet version='1.0' xmlns:xsl='http://www.w3.org/1999/XSL/Transform'><xsl:output method='xml' omit-xml-declaration='yes'/><xsl:template match='/r'><o><xsl:for-each select='i'><xsl:sort select='@n' data-type='number'/><v><xsl:value-of select='concat(@n,\":\",.)'/></v></xsl:for-each><s><xsl:value-of select='sum(i/@n)'/></s></o></xsl:template></xsl:stylesheet>")));
            var sw = new StringWriter(); x.Transform(XmlReader.Create(new StringReader("<r><i n='3'>c</i><i n='1'>a</i></r>")), null, sw); Printed.Say(sw);
        }
    }
}

}
