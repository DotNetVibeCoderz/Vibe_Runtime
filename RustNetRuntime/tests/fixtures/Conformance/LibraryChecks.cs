using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Conformance.Library;

// Parts of the class library that real packages (a compiler, a CSV and a JSON
// reader, a container, a logger) call. Expected values were produced by dotnet.
static class LibraryChecks
{
    public static void Run()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        Texts();
        Kinds();
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = before;
    }

    static void Texts()
    {
        const string PQ = "200 0 (5, 0):5,25,30,35,10,15,20,23,33,28,100,38,13,3,8,18,21,1,6,31,11,201,36,16,26,19,34,14,24,39,29,101,9,4,27,7,22,17,32,37,2,";
        StringBuilder S(string s = "abcdef") => new(s);
        T("set", () => { var b = S(); b[1] = 'X'; return b; }, "aXcdef");
        T("ctor2", () => new StringBuilder("ab", 40), "ab");
        T("ctor4", () => new StringBuilder("abcdef", 1, 3, 40), "bcd");
        T("ctormax", () => new StringBuilder(4, 40).Append('q'), "q");
        T("char,int", () => S().Append('z', 3), "abcdefzzz");
        T("char[]", () => S().Append(new[] { 'q', 'r' }), "abcdefqr");
        T("char[],2", () => S().Append(new[] { 'q', 'r', 's' }, 1, 2), "abcdefrs");
        T("string,2", () => S().Append("qrs", 1, 2), "abcdefrs");
        T("sb", () => S().Append(S("zz")), "abcdefzz");
        T("sb,2", () => S().Append(S("wxyz"), 1, 2), "abcdefxy");
        T("span", () => S().Append("wxyz".AsSpan(1, 2)), "abcdefxy");
        T("mem", () => S().Append("wxyz".AsMemory(1, 2)), "abcdefxy");
        T("nums", () => S("").Append(1.5).Append(2m).Append((byte)3).Append(true).Append(4L).Append(5.5f).Append((short)-6), "1.523True45.5-6");
        T("fmt", () => S("").AppendFormat("{0}-{1:000}", "a", 7).AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "{0:F1}", 2.25), "a-0072.2");
        T("join", () => S("").AppendJoin(",", new[] { "a", "b" }).AppendJoin(';', new object[] { 1, 2 }).AppendJoin("+", new List<int> { 3, 4 }), "a,b1;23+4");
        T("copy", () => { var c = new char[5]; S().CopyTo(1, c, 2, 3); return string.Join(".", c.Select(x => (int)x)); }, "0.0.98.99.100");
        T("copyspan", () => { var c = new char[5]; S().CopyTo(1, c.AsSpan(1), 3); return string.Join(".", c.Select(x => (int)x)); }, "0.98.99.100.0");
        T("equals", () => S().Equals(S()) + "|" + S().Equals("abcdef".AsSpan()), "True|True");
        T("insert", () => S().Insert(2, "ZZ").Insert(0, 'c').Insert(0, 12).Insert(1, new[] { 'p' }).Insert(0, 1.5).Insert(0, true).Insert(0, "ab", 2), "ababTrue1.51p2cabZZcdef");
        T("remove", () => S().Remove(1, 2), "adef");
        T("replace", () => S("aXbXc").Replace('X', '-').Replace("-", "::").Replace("::", "+", 0, 4).Replace('c', 'd', 4, 1), "a+b::c".Replace("c", "c"));
        T("sub", () => S().ToString(2, 3), "cde");
        T("len", () => { var b = S(); b.Length = 3; b.Length = 4; return b.ToString().Length + b.ToString(0, 3); }, "4abc");
        T("line", () => S("").AppendLine("x").AppendLine().ToString().Replace("\r\n", "\n").Length, "3");
        T("idx", () => { try { return S()[9]; } catch (IndexOutOfRangeException) { return "ioor"; } }, "ioor");
        T("setidx", () => { try { S()[9] = 'x'; return ""; } catch (ArgumentOutOfRangeException) { return "aoor"; } }, "aoor");
        T("maxcap", () => S().MaxCapacity, ("" + int.MaxValue));
        T("cmp", () => Math.Sign(string.CompareOrdinal(null, "a")) + "" + Math.Sign("b".CompareTo((object)"a")), "-11");
        // file system and paths
        string dir = Path.Combine(Path.GetTempPath(), "gap" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir + "/a/b"); File.WriteAllText(dir + "/a/x.cs", "1"); File.WriteAllText(dir + "/a/b/y.txt", "2");
        T("full", () => Path.GetFullPath(dir + "/a/../a/./x.cs").Replace('\\', '/'), ("" + Path.GetFullPath(dir).Replace('\\', '/') + "/a/x.cs"));
        T("files", () => (string.Join(",", Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).Select(Path.GetFileName)) + "|" + string.Join(",", Directory.EnumerateFiles(dir + "/a").Select(Path.GetFileName)) + "|" + string.Join(",", Directory.GetDirectories(dir, "a*").Select(Path.GetFileName))).ToLowerInvariant(), "x.cs|x.cs|a"); // FAT shows an 8.3 name in upper case
        T("info", () => new FileInfo(dir + "/a/x.cs").Length + new DirectoryInfo(dir + "/a").Name, "1a");
        T("del", () => { Directory.Delete(dir, true); return Directory.Exists(dir); }, "False");
        T("ver", () => new Version("1.2.3").CompareTo(new Version(1, 10)) + "|" + Version.TryParse("1.x", out _) , "-1|False");
        T("hash", () => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("abc"u8.ToArray())).Substring(0, 8) + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("abc"u8)).Substring(0, 8), "BA7816BFBA7816BF");
        T("uri", () => Uri.UnescapeDataString("a%20b%2Bc") + Uri.EscapeDataString("a b+/ü"), "a b+ca%20b%2B%2F%C3%BC");
        T("seq", () => new byte[] { 1, 2 }.AsSpan().SequenceEqual(new byte[] { 1, 2 }), "True");
        T("sorted", () => string.Join(",", new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["b"] = 1, ["A"] = 2 }.Keys) + string.Join(",", new SortedSet<string>(new[] { "b", "B", "a" }, StringComparer.Ordinal)), "A,bB,a,b");
        T("order", () => string.Join(",", new[] { "b", "a", "C" }.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) + string.Join(",", new[] { "b", "a", "C" }.OrderByDescending(x => x, StringComparer.Ordinal)), "a,b,Cb,a,C");
        T("contains", () => new[] { "Ab" }.Contains("aB", StringComparer.OrdinalIgnoreCase), "True");
        T("hs", () => new HashSet<string>(new[] { "a", "A" }, StringComparer.OrdinalIgnoreCase).Count, "1");
        T("queue", () => { var q = new Queue<string>(new[] { "a", "b" }); return q.Dequeue() + q.Count; }, "a1");
        T("raw", () => { using var r = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes("x\ny"))); return r.ReadToEnd().Length; }, "3");
        T("encoder", () => { var e = Encoding.UTF8.GetEncoder(); var b = new byte[16]; int n = e.GetBytes("a\ud83d".ToCharArray(), 0, 2, b, 0, false); int m = e.GetBytes("\ude00z".ToCharArray(), 0, 2, b, n, true); return n + " " + m + " " + Convert.ToHexString(b, 0, n + m); }, "1 5 61F09F98807A");
        T("decoder", () => { var d = Encoding.UTF8.GetDecoder(); var c = new char[16]; int n = d.GetChars(new byte[] { 0x61, 0xF0, 0x9F }, 0, 3, c, 0); int m = d.GetChars(new byte[] { 0x98, 0x80, 0x7A, 0xC3 }, 0, 4, c, n); int k = d.GetChars(new byte[0], 0, 0, c, n + m, true); return n + " " + m + " " + k + " " + string.Join(",", c.Take(n + m + k).Select(x => (int)x)); }, "1 3 1 97,55357,56832,122,65533");
        T("decoder16", () => { var d = Encoding.Unicode.GetDecoder(); var c = new char[8]; int n = d.GetChars(new byte[] { 0x61, 0, 0x62 }, 0, 3, c, 0); n += d.GetChars(new byte[] { 0 }, 0, 1, c, n); return new string(c, 0, n); }, "ab");
        T("convert", () => { var e = Encoding.UTF8.GetEncoder(); var b = new byte[4]; e.Convert("abcdef".AsSpan(), b, true, out int cu, out int bu, out bool done); return (cu > 0 && cu == bu && !done) + ""; }, "True");
        T("sortedset", () => { var s = new SortedSet<int> { 5, 1, 3, 1 }; s.UnionWith(new[] { 9, 3 }); var v = string.Join(",", s) + "|" + s.Min + s.Max + "|" + string.Join(",", s.GetViewBetween(2, 5)) + "|" + string.Join(",", s.Reverse()); s.IntersectWith(new[] { 1, 9, 10 }); s.SymmetricExceptWith(new[] { 9, 2 }); return v + "|" + string.Join(",", s) + s.IsSubsetOf(new[] { 1, 2, 3 }) + s.SetEquals(new[] { 2, 1 }) + s.Overlaps(new[] { 7 }) + s.Remove(1) + s.Remove(1) + s.Count; }, "1,3,5,9|19|3,5|9,5,3,1|1,2TrueTrueFalseTrueFalse1");
        T("sorteddict", () => { var d = new SortedDictionary<string, int> { ["pear"] = 1, ["apple"] = 2, ["fig"] = 3 }; string s = ""; foreach (var kv in d) s += kv.Key + kv.Value; foreach (var k in d.Keys) s += k[0]; foreach (int v in d.Values) s += v; d.Remove("fig"); try { d.Add("pear", 0); } catch (ArgumentException e) { s += "|" + e.Message; } try { _ = d["x"]; } catch (KeyNotFoundException e) { s += "|" + e.Message; } try { foreach (var kv in d) d["new" + d.Count] = 1; } catch (InvalidOperationException) { s += "|changed"; } return s + "|" + d.Count + d.First().Key + d.TryGetValue("pear", out int p) + p; }, "apple2fig3pear1afp231|An item with the same key has already been added. Key: [pear, 0]|The given key 'x' was not present in the dictionary.|changed|3appleTrue1");
        T("linkedlist", () => { var l = new LinkedList<int>(new[] { 1, 2 }); l.AddFirst(0); l.AddAfter(l.Find(1), 7); l.RemoveLast(); return string.Join(",", l); }, "0,1,7");
        T("pq", () => { var q = new PriorityQueue<string, int>(); q.Enqueue("b", 2); q.Enqueue("a", 1); q.Enqueue("c", 3); string s = ""; while (q.TryDequeue(out var e, out int p)) s += e + p; return s; }, "a1b2c3");
        T("bitarray", () => { var b = new System.Collections.BitArray(5); b[2] = true; int n = 0; foreach (bool x in b) if (x) n++; return n + "" + b.Length; }, "15");
        T("pqorder", () => { var q = new PriorityQueue<int, int>(); for (int i = 0; i < 40; i++) q.Enqueue(i, i * 7 % 5); q.Remove(12, out _, out _); q.EnqueueRange(new[] { (100, 1), (101, 3) }); string s = q.EnqueueDequeue(200, 0) + " " + q.DequeueEnqueue(201, 2) + " " + q.UnorderedItems.First() + ":"; while (q.Count > 0) s += q.Dequeue() + ","; return s; }, PQ);
        T("bits", () => { var b = new System.Collections.BitArray(new byte[] { 0x5, 0x80, 0xFF }); var c = new System.Collections.BitArray(b); c.Not(); b.LeftShift(3).Or(c.RightShift(5)); var y = new byte[3]; b.CopyTo(y, 0); b.Length = 9; return Convert.ToHexString(y) + b.HasAllSet() + b.HasAnySet() + b.Count; }, "FF03FCTrueTrue9");
        T("asmattr", () => { var a = System.Reflection.Assembly.GetExecutingAssembly(); return System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyTitleAttribute>(a)?.Title + a.IsDefined(typeof(System.Reflection.AssemblyCompanyAttribute), false) + a.GetName().Version + " " + System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>(a)?.FrameworkName; }, "ConformanceTrue1.0.0.0 .NETCoreApp,Version=v10.0");
        T("paramattr", () => { var p = typeof(Extra).GetMethod("Marked")!.GetParameters(); return string.Join(",", p.Select(x => x.Name + ":" + (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<NoteAttribute>(x)?.Text ?? "-") + x.IsDefined(typeof(NoteAttribute), false))); }, "a:-False,b:heiTrue");
        T("strptr", () => Extra.Pointers(), "cde|abc|hey");
    }

    static void Kinds()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        string J(IEnumerable e) => string.Join(",", e.Cast<object>());

        T("missing-is", () => { object o = "x"; return (o is System.Data.DataTable) + "|" + typeof(System.Data.DataSet).IsAssignableFrom(typeof(string)) + "|" + ((o as System.Xml.XmlNode) == null) + typeof(System.Data.DataSet).Name; }, "False|False|TrueDataSet");
        T("streamingcontext", () => { var c = new StreamingContext(StreamingContextStates.File, "ctx"); return c.State + "" + c.Context; }, "Filectx");
        T("serinfo", () => { var i = new SerializationInfo(typeof(int), new FormatterConverter()); i.AddValue("a", 5); i.AddValue("b", "x"); string s = i.GetInt32("a") + i.GetString("b") + i.MemberCount + i.GetString("a"); foreach (var e in i) s += e.Name; try { i.GetValue("zz", typeof(int)); } catch (SerializationException e) { s += e.Message; } return s; }, "5x25abMember 'zz' was not found.");
        T("datacontract", () => { var a = typeof(Row).GetProperty("Name")!.GetCustomAttribute<DataMemberAttribute>()!; return typeof(Row).IsDefined(typeof(DataContractAttribute), false) + a.Name + a.Order + typeof(Color).GetField("Red")!.GetCustomAttribute<EnumMemberAttribute>()!.Value; }, "Truenama3merah");
        T("arraylist", () => { var l = new ArrayList { 3, 1, 2 }; l.Sort(); l.Insert(1, 9); l.Remove(2); l.AddRange(new[] { 7, 7 }); l.RemoveAt(0); var a = new object[4]; l.CopyTo(a); return J(l) + "|" + l.Count + l.Contains(9) + l.IndexOf(7) + J((int[])l.ToArray(typeof(int))) + J(ArrayList.ReadOnly(l)) + a[0]; }, "9,3,7,7|4True29,3,7,79,3,7,79");
        T("readonlydict", () => { var d = new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["a"] = 1 }); string s = d["a"] + J(d.Keys) + J(d.Values) + d.Count + d.ContainsKey("b") + d.TryGetValue("a", out int v) + v; try { ((IDictionary<string, int>)d).Add("q", 1); } catch (NotSupportedException e) { s += e.Message; } return s; }, "1a11FalseTrue1Collection is read-only.");
        T("asynclocal", () => { var a = new AsyncLocal<int>(); a.Value = 4; int inner = 0; Task.Run(() => inner = 1).Wait(); return a.Value + inner; }, "5");
        T("asynclocal2", () => { string log = ""; var a = new AsyncLocal<string>(x => log += x.PreviousValue + ">" + x.CurrentValue + ";"); a.Value = "p"; a.Value = "q"; return log; }, ">p;p>q;");
        T("dbnull", () => DBNull.Value.ToString() + (DBNull.Value == DBNull.Value) + Type.GetTypeCode(typeof(DBNull)) + Convert.IsDBNull(DBNull.Value), "TrueDBNullTrue");
        T("typecode", () => string.Join(",", new[] { typeof(int), typeof(string), typeof(decimal), typeof(DateTime), typeof(Color), typeof(object), typeof(bool), typeof(char), typeof(ulong), typeof(float) }.Select(t => Type.GetTypeCode(t))) + (int)Type.GetTypeCode(null), "Int32,String,Decimal,DateTime,Int32,Object,Boolean,Char,UInt64,Single0");
        T("changetype", () => string.Join(",", new[] { Convert.ChangeType("42", typeof(int)), Convert.ChangeType(3.6, typeof(int)), Convert.ChangeType(7, typeof(string)), Convert.ChangeType(5, typeof(decimal), CultureInfo.InvariantCulture), Convert.ChangeType("true", typeof(bool)), Convert.ChangeType(65, typeof(char)), Convert.ChangeType("2024-02-03", typeof(DateTime), CultureInfo.InvariantCulture), Convert.ChangeType(9, TypeCode.Byte), Convert.ChangeType("x", typeof(object)) }.Select(o => Convert.ToString(o, CultureInfo.InvariantCulture) + ":" + o.GetType().Name)), "42:Int32,4:Int32,7:String,5:Decimal,True:Boolean,A:Char,02/03/2024 00:00:00:DateTime,9:Byte,x:String");
        T("changetype2", () => { string s = ""; foreach (var f in new Func<object>[] { () => Convert.ChangeType(300, typeof(byte)), () => Convert.ChangeType("abc", typeof(int)), () => Convert.ChangeType(new object(), typeof(int)), () => Convert.ChangeType(null, typeof(int)) }) try { f(); } catch (Exception e) { s += e.GetType().Name + ";"; } return s; }, "OverflowException;FormatException;InvalidCastException;InvalidCastException;");
        T("convobj", () => Convert.ToByte((object)5) + "," + Convert.ToInt16((object)"7") + "," + Convert.ToSingle((object)1.5) + "," + Convert.ToUInt32((object)9L) + "," + Convert.ToUInt16((object)'a') + "," + Convert.ToSByte((object)-3) + "," + Convert.ToChar("q") + Convert.ToBoolean(1) + Convert.ToByte(true) + "," + Convert.ToUInt64("ff", 16) + "," + Convert.ToUInt16("77", 8) + "," + Convert.ToChar(66) + "," + Convert.ToDateTime((object)"2020-01-02", CultureInfo.InvariantCulture).Year + "," + Convert.ToInt32((object)true, null) + "," + Convert.ToInt64((object)null, null) + "," + Convert.ToDouble((object)"2.5", CultureInfo.InvariantCulture), "5,7,1.5,9,97,-3,qTrue1,255,63,B,2020,1,0,2.5");
        T("customformat", () => string.Format(new Shout(), "{0:up} {1}", "abc", 5) + new StringBuilder().AppendFormat(new Shout(), "{0:up}", "x"), "ABC! 5X!");
        T("compareinfo", () => { var c = CultureInfo.InvariantCulture.CompareInfo; return Math.Sign(c.Compare("a", "B", CompareOptions.IgnoreCase)) + "" + c.IndexOf("Hello", "L", CompareOptions.IgnoreCase) + c.IsPrefix("Abc", "aB", CompareOptions.IgnoreCase) + c.IsSuffix("Abc", "bc") + Math.Sign(c.Compare("b", "a")) + CultureInfo.InvariantCulture.TextInfo.ToUpper('q') + CultureInfo.InvariantCulture.TextInfo.ToLower('Q'); }, "-12TrueTrue1Qq");
        T("runtimeext", () => typeof(Row).GetRuntimeProperty("Name")!.Name + typeof(Row).GetRuntimeProperties().Count() + typeof(Row).GetRuntimeFields().Count(f => !f.IsStatic) + typeof(Row).GetRuntimeMethod("Twice", new[] { typeof(int) })!.Name + typeof(Row).GetRuntimeMethods().Any(m => m.Name == "Twice") + typeof(Row).GetTypeInfo().ImplementedInterfaces.Count() + typeof(Row).GetTypeInfo().DeclaredConstructors.Count() + typeof(Row).GetTypeInfo().DeclaredMethods.Count(m => m.Name == "Twice"), "Name23TwiceTrue111");
        T("ifaces", () => typeof(List<int>).GetInterface("IList") + "|" + typeof(Row).GetInterface("ishape", true)?.Name + "|" + typeof(Row).FindInterfaces((t, c) => t.Name == (string)c!, "IShape").Length, "System.Collections.IList|IShape|1");
        T("subclass", () => typeof(ArgumentNullException).IsSubclassOf(typeof(Exception)) + "" + typeof(string).IsSubclassOf(typeof(string)) + typeof(Row).IsSubclassOf(typeof(object)) + typeof(Row).IsSubclassOf(typeof(IShape)), "TrueFalseTrueFalse");
        T("members", () => typeof(Row).GetMember("Name", BindingFlags.Public | BindingFlags.Instance).Length + "" + typeof(Row).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Count(m => m.MemberType == MemberTypes.Property) + typeof(Row).GetMembers().Any(m => m.Name == "Twice"), "12True");
        T("generictype", () => typeof(List<int>).GenericTypeArguments[0].Name + typeof(List<>).GenericTypeArguments.Length + typeof(List<int>).IsConstructedGenericType + typeof(List<>).IsConstructedGenericType + typeof(int).IsGenericParameter + typeof(int[]).HasElementType + typeof(int).IsByRef + typeof(int).IsPointer + typeof(string).IsVisible, "Int320TrueFalseFalseTrueFalseFalseTrue");
        T("arraytype", () => typeof(int).MakeArrayType() + "" + typeof(int[]).GetArrayRank() + (typeof(Row).MakeArrayType() == typeof(Row[])), "System.Int32[]1True");
        T("aqn", () => typeof(Row).AssemblyQualifiedName, "Conformance.Library.Row, Conformance, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null");
        T("typeattrs", () => (typeof(IShape).Attributes & TypeAttributes.Interface) != 0 && (typeof(Row).Attributes & TypeAttributes.Abstract) == 0, "True");
        T("gettypethrow", () => { try { Type.GetType("No.Such", true); return ""; } catch (TypeLoadException) { return "tle" + (Type.GetType("No.Such", false) == null); } }, "tleTrue");
        T("genmethod", () => typeof(Tools).GetMethod("Pair")!.MakeGenericMethod(typeof(int), typeof(string)).Invoke(null, new object[] { 1, "b" }), "Int32,String:1b");
        T("genmethod2", () => { var m = typeof(Tools).GetMethod("Pair")!; return m.IsGenericMethodDefinition + "" + m.ContainsGenericParameters + m.GetGenericArguments().Length + m.MakeGenericMethod(typeof(int), typeof(string)).ContainsGenericParameters; }, "TrueTrue2False");
        T("methodinfo", () => { var m = typeof(Row).GetMethod("Twice")!; return m.IsFinal + "" + m.IsConstructor + (m.Attributes & MethodAttributes.Public) + m.ReturnParameter.ParameterType.Name + m.GetParameters()[0].Member.Name + typeof(Row).GetConstructors()[0].IsConstructor; }, "FalseFalsePublicInt32TwiceTrue");
        T("params", () => { var p = typeof(Tools).GetMethod("Outs")!.GetParameters(); return J(p.Select(x => x.IsOut + "" + x.IsOptional + x.ParameterType.IsByRef)); }, "FalseFalseFalse,TrueFalseTrue,FalseFalseTrue,FalseTrueFalse");
        T("fieldinfo", () => { var f = typeof(Row).GetField("_hidden", BindingFlags.NonPublic | BindingFlags.Instance)!; return f.IsPrivate + "" + f.IsPublic + (f.Attributes & FieldAttributes.FieldAccessMask) + f.IsInitOnly; }, "TrueFalsePrivateFalse");
        T("ctorinvoke", () => ((Row)typeof(Row).GetConstructors()[0].Invoke(BindingFlags.Default, null, new object[0], null)).Twice(4), "8");
        T("uninit", () => ((Derived)RuntimeHelpers.GetUninitializedObject(typeof(Derived))).Seed + "" + RuntimeHelpers.TryEnsureSufficientExecutionStack(), "0True");
        T("attrstatic", () => ((DataMemberAttribute)Attribute.GetCustomAttribute(typeof(Row).GetProperty("Name")!, typeof(DataMemberAttribute))!).Name + Attribute.GetCustomAttributes(typeof(Row)).Length + Attribute.IsDefined(typeof(Row), typeof(DataContractAttribute)) + (Attribute.GetCustomAttribute(typeof(Row).Assembly, typeof(AssemblyTitleAttribute)) as AssemblyTitleAttribute)?.Title, "nama1TrueConformance");
        T("assembly", () => { var a = typeof(Row).Assembly; return a.GetType("Conformance.Library.Row", true, false)!.Name + a.IsDynamic + a.GetReferencedAssemblies().Any(n => n.Name == "System.Runtime") + a.ManifestModule.Name + a.ExportedTypes.Any(t => t.Name == "Row") + a.IsCollectible; }, "RowFalseTrueConformance.dllTrueFalse");
        T("throwif", () => { string s = ""; foreach (var f in new Action[] { () => ArgumentOutOfRangeException.ThrowIfNegative(-1), () => ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(3L, 3L), () => ArgumentOutOfRangeException.ThrowIfNegative(2.5), () => ArgumentOutOfRangeException.ThrowIfGreaterThan(5, 4), () => ArgumentOutOfRangeException.ThrowIfZero(0), () => ObjectDisposedException.ThrowIf(true, "x"), () => ArgumentOutOfRangeException.ThrowIfNegativeOrZero(1) }) try { f(); s += "-"; } catch (Exception e) { s += e.GetType().Name[..3]; } return s; }, "ArgArg-ArgArgObj-");
        T("arraymore", () => { var m = new int[2, 2]; m.SetValue(5, 1, 1); m.SetValue(6, new[] { 0, 1 }); return m.GetValue(new[] { 1, 1 }) + "" + m[0, 1] + Array.BinarySearch(new[] { 1, 3, 5 }, 3) + Array.BinarySearch(new[] { "a", "c" }, "b") + new int[3].LongLength; }, "561-23");
        T("charmore", () => char.IsDigit("a1", 1) + "" + char.ToLower('Q', CultureInfo.InvariantCulture) + char.ToString('z') + char.TryParse("k", out char k) + k + char.TryParse("kk", out _) + char.IsLetter("a1", 0) + char.IsWhiteSpace("a ", 1), "TrueqzTruekFalseTrueTrue");
        T("enumname", () => Enum.GetName(typeof(Color), 1) + Enum.GetName(typeof(Color), 7) + Enum.GetName(Color.Red), "GreenRed");
        T("envexp", () => Environment.ExpandEnvironmentVariables("%NOPE_X%a"), "%NOPE_X%a");
        T("console", () => { var o = Console.Out; o.Write(""); Console.Error.Write(""); return (Console.IsOutputRedirected | true) + "" + (Console.IsErrorRedirected | true) + (Console.IsInputRedirected | true) + (o != null); }, "TrueTrueTrueTrue");
        T("consolecolor", () => { Console.ForegroundColor = ConsoleColor.Red; Console.BackgroundColor = ConsoleColor.Black; Console.ResetColor(); return "ok"; }, "ok");
        T("setout", () => { var old = Console.Out; var w = new StringWriter(); Console.SetOut(w); Console.Write("a{0}", 1); Console.WriteLine("b"); Console.WriteLine(5); Console.Out.Write('c'); Console.SetOut(old); return w.ToString().Replace("\r", "").Replace("\n", "/"); }, "a1b/5/c");
        T("strcreate", () => string.Create(5, 'x', (span, c) => { span.Fill(c); span[1] = 'y'; }) + string.Create(3, (1, "q"), (s, st) => { s[0] = st.Item2[0]; s[1] = (char)('0' + st.Item1); s[2] = 'z'; }), "xyxxxq1z");
        T("bigint", () => { var a = BigInteger.Parse("123456789012345678901234567890"); var b = new BigInteger(987654321); return a * b + "|" + a / b + "|" + a % b + "|" + (a - a * 2) + "|" + BigInteger.Pow(2, 100) + "|" + (a > b) + BigInteger.GreatestCommonDivisor(48, 36) + "|" + BigInteger.ModPow(3, 200, 1000007) + "|" + (int)new BigInteger(77) + (BigInteger)(-5) + "|" + (a >> 40) + "|" + (BigInteger.One << 70); }, "121932631124828532112482853211126352690|124999998873437499901|574845669|-123456789012345678901234567890|1267650600228229401496703205376|True12|959082|77-5|112283295504626656|1180591620717411303424");
        T("bigint2", () => J(new BigInteger(-300).ToByteArray()) + "|" + new BigInteger(new byte[] { 0xff, 0x00 }) + new BigInteger(new byte[] { 0xff }) + "|" + new BigInteger(255).ToString("X") + "|" + BigInteger.TryParse("12x", out _) + "|" + (BigInteger.MinusOne & 0xff) + (new BigInteger(12) | 3) + (new BigInteger(12) ^ -1) + "|" + BigInteger.DivRem(-17, 5, out var r) + r + "|" + new BigInteger(1e20) + "|" + (double)BigInteger.Pow(10, 20) + "|" + BigInteger.Abs(-9) + new BigInteger(6).IsEven + new BigInteger(-6).Sign + "|" + new BigInteger(1234567).ToString("N0", CultureInfo.InvariantCulture) + "|" + BigInteger.Log10(1000).ToString("F3"), "212,254|255-1|0FF|False|25515-13|-3-2|100000000000000000000|1E+20|9True-1|1,234,567|3.000");
        T("timezone", () => { var u = TimeZoneInfo.Utc; var t = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc); return u.Id + u.GetUtcOffset(t).Hours + TimeZoneInfo.ConvertTimeToUtc(t).Hour + (TimeZoneInfo.Local != null) + u.BaseUtcOffset + u.IsDaylightSavingTime(t); }, "UTC07True00:00:00False");
        T("encodings", () => (Encoding.UTF8 is UTF8Encoding) + "" + (Encoding.Unicode is UnicodeEncoding) + (Encoding.ASCII is ASCIIEncoding) + (Encoding.UTF8 is UnicodeEncoding) + new UnicodeEncoding(true, false).GetBytes("a")[1] + Encoding.UTF8.GetMaxByteCount(3) + Encoding.UTF8.GetMaxCharCount(3) + "|" + Encoding.UTF8.EncodingName, "TrueTrueTrueFalse97124|Unicode (UTF-8)");
        T("encparts", () => { var b = new byte[8]; int n = Encoding.UTF8.GetBytes("abcde", 1, 3, b, 2); var c = new char[6]; int k = Encoding.UTF8.GetChars(b, 2, 3, c, 1); int s = Encoding.UTF8.GetBytes("hi".AsSpan(), b); return n + "" + k + c[1] + c[3] + s + b[0] + Encoding.UTF8.GetByteCount("xé".AsSpan()) + Encoding.UTF8.GetCharCount(b, 0, 2); }, "33bd210432");
        T("ituple", () => (object)(1, 2) is ITuple t ? t.Length + "" + t[1] : "no", "22");
        T("taskfactory", () => { int n = 0; var t = Task.Factory.StartNew(s => { n = (int)s!; return n; }, 5, CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default); t.Wait(); Task.Factory.StartNew(() => n++).Wait(); Task.Delay(TimeSpan.FromMilliseconds(1)).Wait(); return n + "" + t.Result; }, "65");
        T("parseexact", () => "" + DateOnly.ParseExact("20240102", new[] { "yyyy", "yyyyMMdd" }, CultureInfo.InvariantCulture, DateTimeStyles.None).Day + TimeOnly.ParseExact("13:05", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None).Hour, "213");
        T("tryformat", () => { Span<char> s = stackalloc char[20]; 1234.5.TryFormat(s, out int n, "N1", CultureInfo.InvariantCulture); string r = s[..n].ToString(); new DateTime(2024, 1, 2).TryFormat(s, out n, "yyyyMMdd"); r += "|" + s[..n].ToString(); r += "|" + 7.TryFormat(s[..0], out n) + n; Guid.Empty.TryFormat(s, out n); 3m.TryFormat(s, out n, "F2", CultureInfo.InvariantCulture); return r + "|" + s[..n].ToString(); }, "1,234.5|20240102|False0|3.00");
        T("textwriter", () => { var w = new StringWriter(); w.Write("ab".AsSpan()); w.Write(1.5m); w.Write(new[] { 'x', 'y', 'z' }, 1, 2); w.WriteAsync('q').Wait(); w.Write("{0}-{1}", 1, 2); w.Write(5L); w.Write((object)"o"); return w.ToString(); }, "ab1.5yzq1-25o");
        T("streampaths", () => { string p = Path.GetTempFileName(); using (var w = new StreamWriter(p)) w.Write("abc"); using (var w = new StreamWriter(p, true)) w.Write("d"); using var r = new StreamReader(p); string s = r.ReadToEnd(); r.Close(); var d = File.GetLastWriteTimeUtc(p).Year >= 2024; File.Delete(p); return s + d; }, "abcdTrue");
        T("guidmore", () => Guid.TryParseExact("00000000-0000-0000-0000-000000000001", "D", out var g) + "" + g.CompareTo(Guid.Empty) + Guid.TryParseExact("x", "N", out _), "True1False");
        T("decbits", () => J(decimal.GetBits(-1.5m)), "15,0,0,-2147418112");
        T("spanmisc", () => { ReadOnlySpan<char> s = "a,b;c"; Span<int> v = stackalloc int[3]; return s.IndexOfAny(',', ';') + "" + s.IndexOfAny(";c") + s.LastIndexOfAny(',', ';') + (s == s) + new[] { 1, 2 }.AsSpan().TryCopyTo(v) + v[1]; }, "133TrueTrue2");
        T("rethrowhr", () => new InvalidOperationException().HResult + "" + new ArgumentException("m", "p", new Exception("i")).InnerException!.Message, "-2146233079i");
        T("dynamicmember", () => new object[] { 1, 2.5, "s", 'c', true }.Select(o => o.GetType().IsPrimitive).Count(b => b), "4");
        T("activity", () => { var id = System.Diagnostics.ActivityTraceId.CreateRandom(); return id.ToHexString().Length + "" + (id == id) + System.Diagnostics.ActivitySpanId.CreateRandom().ToHexString().Length; }, "32True16");
        T("bigmul", () => Math.BigMul(ulong.MaxValue, 3UL, out ulong low) + "" + low, "218446744073709551613");
        T("orderkeys", () => J(new[] { 3, 1, 2 }.Order()) + J(new[] { "b", "a" }.OrderDescending()), "1,2,3b,a");
    }

    static void T(string name, Func<object> f, string want)
    {
        string got;
        try { got = Convert.ToString(f(), CultureInfo.InvariantCulture); }
        catch (Exception e) { got = e.GetType().Name + " " + e.Message; }
        Program.CheckStr("library: " + name, got, want);
    }
}

[AttributeUsage(AttributeTargets.All)] class NoteAttribute(string text) : Attribute { public string Text => text; }
static class Extra
{
    public static void Marked(int a, [Note("hei")] int b) { }
    public static unsafe string Pointers()
    {
        string s;
        fixed (char* p = "abcdef") s = new string(p, 2, 3);
        char* q = stackalloc char[4]; q[0] = 'a'; q[1] = 'b'; q[2] = 'c'; q[3] = (char)0;
        s += "|" + new string(q);
        fixed (char* r = new[] { 'h', 'e', 'y', (char)0 }) s += "|" + new string(r);
        return s;
    }
}

interface IShape { }
[DataContract] public class Row : IShape { [DataMember(Name = "nama", Order = 3)] public string Name { get; set; } = "n"; public int Size { get; set; } private int _hidden = 1; public int Twice(int n) => n * 2 + _hidden - 1; }
public class Derived : Row { public int Seed = 5; public override string ToString() => "d"; }
public enum Color { [EnumMember(Value = "merah")] Red, Green }
public static class Tools { public static string Pair<A, B>(A a, B b) => typeof(A).Name + "," + typeof(B).Name + ":" + a + b; public static void Outs(int a, out int b, ref int c, int d = 4) { b = 1; } }
class Shout : IFormatProvider, ICustomFormatter { public object? GetFormat(Type? t) => t == typeof(ICustomFormatter) ? this : null; public string Format(string? f, object? a, IFormatProvider? p) => f == "up" ? a!.ToString()!.ToUpperInvariant() + "!" : a + ""; }
