// System.Data: tables, views, relations, and the rows as XML.
namespace Checked
{

static class DataChecks
{
    public static void Run()
    {
        Printed.Compare("tables", Tables.Passage.Body, """
            1|Ani|30|31 Added
            2|Budi|25|26 Added
            3|Citra|35|36 Added
            4||20|21 Added
            Citra
            Ani
            Budi
            90 27 1
            Budi
            2 True 30
            4
            Citra 35
            Budi 25
            Ani 30
            2 3
            Column 'id' is constrained to be unique.  Value '1' is already present.
            The input string 'x' was not in a correct format.Couldn't store <x> in id Column.  Expected type is Int32.
            1: 5.5,6.25
            2:
            3: 1
            4:
            11.75
            Citra
            ForeignKeyConstraint po requires the child key values (99) to exist in the parent table.
            <db>
              <people>
                <id>1</id>
                <name>Ani</name>
                <age>30</age>
                <next>31</next>
                <sum>11.75</sum>
              </people>
              <people>
                <id>2</id>
                <name>Budi</name>
                <age>25</age>
                <next>26</next>
              </people>
              <people>
                <id>3</id>
                <name>Citra</name>
                <age>35</age>
                <next>36</next>
                <sum>1</sum>
              </people>
              <people>
                <id>4</id>
                <age>20</age>
                <next>21</next>
              </people>
              <orders>
                <oid>10</oid>
                <pid>1</pid>
                <total>5.5</total>
              </orders>
              <orders>
                <oid>11</oid>
                <pid>1</pid>
                <total>6.25</total>
              </orders>
              <orders>
                <oid>12</oid>
                <pid>3</pid>
                <total>1</total>
              </orders>
            </db>
            <?xml version="1.0" encoding="utf-16"?>
            <xs:schema id="db" xmlns="" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:msdata="urn:schemas-microsoft-com:xml-msdata">
              <xs:element name="db" msdata:IsDataSet="true" msdata:UseCurrentLocale="true">
                <xs:complexType>
                  <xs:choice minOccurs="0" maxOccurs="unbounded">
                    <xs:element name="people">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="id" type="xs:int" />
                          <xs:element name="name" type="xs:string" minOccurs="0" />
                          <xs:element name="age" type="xs:int" minOccurs="0" />
                          <xs:element name="next" msdata:ReadOnly="true" msdata:Expression="age + 1" type="xs:int" minOccurs="0" />
                          <xs:element name="sum" msdata:ReadOnly="true" msdata:Expression="Sum(Child(po).total)" type="xs:decimal" minOccurs="0" />
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="orders">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="oid" type="xs:int" minOccurs="0" />
                          <xs:element name="pid" type="xs:int" minOccurs="0" />
                          <xs:element name="total" type="xs:decimal" minOccurs="0" />
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                  </xs:choice>
                </xs:complexType>
                <xs:unique name="Constraint1" msdata:PrimaryKey="true">
                  <xs:selector xpath=".//people" />
                  <xs:field xpath="id" />
                </xs:unique>
                <xs:keyref name="po" refer="Constraint1">
                  <xs:selector xpath=".//orders" />
                  <xs:field xpath="pid" />
                </xs:keyref>
              </xs:element>
            </xs:schema>
            2 4 po Citra
            5 name True
            1Ani;2Budi;3Citra;4-;
            0 4
            2 chg
            Server=x;Pwd="a;b"
            q q 2
            Ani+Budi+Citra
            4
            ev Add Eka
            5
            """);
        Printed.Compare("keys and constraints", Keys.Passage.Body, """
            1
            0 TrueTrueSystem.Data.ConstraintExceptionTrue
            Z z
            D Column 'id' is constrained to be unique.  Value '1' is already present.
            C Column 'id' is constrained to be unique.  Value '1' is already present.
            """);
        Printed.Compare("queries over rows", Queries.Passage.Body, """
            30 30 True 30 a
            20 20 False 20
            25 25 True 25 c
            a|c
            2
            2
            30
            20
            25
            2
            """);
    }
}

namespace Tables
{
    using System;
    using System.Data;
    using System.Data.Common;
    using System.IO;
    using System.Linq;
    using System.Collections.Generic;
    using System.Globalization;

    static class Passage
    {
        internal static void Body()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var t = new DataTable("people"); t.Columns.Add("id", typeof(int)); t.Columns.Add("name", typeof(string)); t.Columns.Add("age", typeof(int)); t.Columns.Add("next", typeof(int), "age + 1"); t.PrimaryKey = new[] { t.Columns["id"] };
            t.Rows.Add(1, "Ani", 30); t.Rows.Add(2, "Budi", 25); t.Rows.Add(3, "Citra", 35); t.Rows.Add(4, DBNull.Value, 20);
            foreach (DataRow r in t.Rows) Printed.Say(string.Join("|", r.ItemArray) + " " + r.RowState);
            foreach (var r in t.Select("age > 22 AND name LIKE '%i%'", "age DESC")) Printed.Say(r["name"]);
            Printed.Say(t.Compute("SUM(age)", "id < 4") + " " + t.Compute("AVG(age)", null) + " " + t.Compute("COUNT(id)", "name IS NULL"));
            Printed.Say(t.Rows.Find(2)["name"]); t.AcceptChanges(); t.Rows[0]["age"] = 31; t.Rows[1].Delete(); Printed.Say(t.GetChanges().Rows.Count + " " + t.Rows[0].HasVersion(DataRowVersion.Original) + " " + t.Rows[0]["age", DataRowVersion.Original]);
            t.RejectChanges(); Printed.Say(t.Rows.Count);
            var v = new DataView(t, "age >= 25", "name DESC", DataViewRowState.CurrentRows); foreach (DataRowView r in v) Printed.Say(r["name"] + " " + r[2]); Printed.Say(v.Find("Ani") + " " + v.Count);
            try { t.Rows.Add(1, "dup", 1); } catch (ConstraintException e) { Printed.Say(e.Message); } try { t.Rows.Add("x"); } catch (ArgumentException e) { Printed.Say(e.Message); }
            var ds = new DataSet("db"); ds.Tables.Add(t); var o = ds.Tables.Add("orders"); o.Columns.Add("oid", typeof(int)); o.Columns.Add("pid", typeof(int)); o.Columns.Add("total", typeof(decimal)); o.Rows.Add(10, 1, 5.5m); o.Rows.Add(11, 1, 6.25m); o.Rows.Add(12, 3, 1m);
            var rel = ds.Relations.Add("po", t.Columns["id"], o.Columns["pid"]); foreach (DataRow r in t.Rows) Printed.Say(r["id"] + ": " + string.Join(",", r.GetChildRows(rel).Select(c => c["total"]))); t.Columns.Add("sum", typeof(decimal), "Sum(Child(po).total)"); Printed.Say(t.Rows[0]["sum"]); Printed.Say(o.Rows[2].GetParentRow("po")["name"]);
            try { o.Rows.Add(13, 99, 1m); } catch (InvalidConstraintException e) { Printed.Say(e.Message); }
            var sw = new StringWriter(); ds.WriteXml(sw); Printed.Say(sw); sw = new StringWriter(); ds.WriteXmlSchema(sw); Printed.Say(sw); sw = new StringWriter(); ds.WriteXml(sw, XmlWriteMode.WriteSchema);
            var d2 = new DataSet(); d2.ReadXml(new StringReader(sw.ToString())); Printed.Say(d2.Tables.Count + " " + d2.Tables["people"].Rows.Count + " " + d2.Relations[0].RelationName + " " + d2.Tables["people"].Rows[2]["name"]);
            using (var rd = t.CreateDataReader()) { Printed.Say(rd.FieldCount + " " + rd.GetName(1) + " " + rd.HasRows); while (rd.Read()) Printed.Put(rd.GetInt32(0) + (rd.IsDBNull(1) ? "-" : rd.GetString(1)) + ";"); Printed.Say(); }
            t.Columns.Remove("sum"); var t2 = t.Clone(); Printed.Say(t2.Rows.Count + " " + t2.Columns.Count); var t3 = new DataTable("people"); t3.Columns.Add("id", typeof(int)); t3.Columns.Add("name"); t3.PrimaryKey = new[] { t3.Columns[0] }; t3.Rows.Add(1, "Ani2"); t3.Rows.Add(9, "Zed"); var t4 = t3.Copy(); t4.Rows[0][1] = "chg"; t3.Merge(t4); Printed.Say(t3.Rows.Count + " " + t3.Rows[0][1]);
            var b = new DbConnectionStringBuilder { ["Server"] = "x", ["Pwd"] = "a;b" }; Printed.Say(b.ConnectionString); b.ConnectionString = "A=1;B='q q'"; Printed.Say(b["B"] + " " + b.Count); Printed.Say(t.AsEnumerable().Where(r => r.Field<int>("age") > 24).Select(r => r.Field<string>("name")).Aggregate((x, y) => x + "+" + y)); Printed.Say(t.AsEnumerable().CopyToDataTable().Rows.Count);
            t.RowChanged += (s, e) => Printed.Say("ev " + e.Action + " " + e.Row[1]); t.Rows.Add(7, "Eka", 40); Printed.Say(t.DefaultView.ToTable(true, "age").Rows.Count);
        }
    }
}

namespace Keys
{
    using System;
    using System.Data;
    using System.Collections.Generic;

    static class Passage
    {
        internal static void Body()
        {
            var t = new DataTable("t"); t.Columns.Add("id", typeof(int)); t.PrimaryKey = new[] { t.Columns[0] }; t.Rows.Add(1);
            foreach (var r in new[] { 1 }) Printed.Say(r);
            try { t.Rows.Add(1); } catch (Exception e) { Printed.Say("0 " + (e is ConstraintException) + (e is DataException) + e.GetType() + (e.GetType() == typeof(ConstraintException))); }
            try { throw new ConstraintException("z"); } catch (ConstraintException e) { Printed.Say("Z " + e.Message); }
            try { t.Rows.Add(1); } catch (DataException e) { Printed.Say("D " + e.Message); }
            try { t.Rows.Add(1); } catch (ConstraintException e) { Printed.Say("C " + e.Message); }
        }
    }
}

namespace Queries
{
    using System;
    using System.Data;
    using System.Linq;

    static class Passage
    {
        internal static void Body()
        {
            var t = new DataTable("t"); t.Columns.Add("id", typeof(int)); t.Columns.Add("name"); t.Columns.Add("age", typeof(int)); t.Rows.Add(1, "a", 30); t.Rows.Add(2, null, 20); t.Rows.Add(3, "c", 25);
            foreach (DataRow r in t.Rows) Printed.Say(r["age"] + " " + r.Field<int>("age") + " " + (r.Field<int>("age") > 24) + " " + r.Field<int?>("age") + " " + r.Field<string>("name"));
            Printed.Say(string.Join("|", t.AsEnumerable().Where(r => r.Field<int>("age") > 24).Select(r => r.Field<string>("name"))));
            Printed.Say(t.AsEnumerable().Where(r => r.Field<int>("age") > 24).Count());
            Printed.Say(t.Select("age > 24").Length);
            var q = t.AsEnumerable().Where(r => { var a = r.Field<int>("age"); Printed.Say(a); return a > 24; }).ToList(); Printed.Say(q.Count);
        }
    }
}

}
