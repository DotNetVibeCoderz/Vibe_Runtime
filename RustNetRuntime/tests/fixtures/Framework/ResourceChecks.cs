// System.Resources: the format, satellites and the fallback between cultures;
// and the streams that go with them.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text;

namespace Checked
{

static class ResourceChecks
{
    public static void Run()
    {
        Printed.Compare("resources", Body, """
            562 942B9139D8574885B19DFE8998074EE61B78DED73184190AA3B52C809A2CEF03
            My.Type, My 2|ResourceTypeCode.Int32 4|a=1|b=x|s=stream 2 1
            : Hello, Sari! only in English null
            id: Halo, Sari! only in English null
            id-ID: Halo, Sari! only in English null
            fr-CA: Bonjour, Sari ! only in English null
            de: Hello, Sari! only in English null
            Halo, {0}!
            Framework.Gone.resources
            6 6 6D656D6F0059
            m f.txt i
            20 -12.3456 1.5 a
            a/b/c True
            """);
    }

    static unsafe void Body()
    {
        var m = new MemoryStream();
        var w = new ResourceWriter(m);
        w.AddResource("kata", "Hèllo – 日本"); w.AddResource("n", 42); w.AddResource("besar", 1234567890123L); w.AddResource("pi", 3.25); w.AddResource("uang", 12.50m);
        w.AddResource("ya", true); w.AddResource("huruf", 'ß'); w.AddResource("kapan", new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc)); w.AddResource("lama", TimeSpan.FromMinutes(90));
        w.AddResource("bytes", new byte[] { 1, 2, 3 }); w.AddResource("arus", new MemoryStream(new byte[] { 9, 8, 7, 6 })); w.AddResource("kosong", (object)null);
        w.AddResourceData("lain", "My.Type, My", new byte[] { 5, 5 }); w.Generate();
        byte[] all = m.ToArray();
        Printed.Say(all.Length + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(all)));
        var r = new ResourceReader(new MemoryStream(all));
        var lines = new List<string>();
        r.GetResourceData("n", out string t, out byte[] d); lines.Add(t + " " + d.Length); r.GetResourceData("lain", out t, out d); lines.Add(t + " " + d.Length);
        var w2 = new MemoryStream(); var ww = new ResourceWriter(w2); ww.AddResource("a", 1); ww.AddResource("b", "x"); ww.AddResource("s", new MemoryStream(new byte[] { 1, 2 })); ww.Generate();
        foreach (DictionaryEntry e in new ResourceReader(new MemoryStream(w2.ToArray()))) lines.Add(e.Key + "=" + (e.Value is Stream s ? "stream " + s.Length + " " + s.ReadByte() : e.Value));
        lines.Sort(StringComparer.Ordinal); Printed.Say(string.Join("|", lines));
        var rm = new ResourceManager("Framework.Kata", typeof(ResourceChecks).Assembly);
        foreach (var c in new[] { "", "id", "id-ID", "fr-CA", "de" }) Printed.Say(c + ": " + string.Format(rm.GetString("Hello", new CultureInfo(c)), "Sari") + " " + rm.GetString("Only", new CultureInfo(c)) + " " + (rm.GetString("Nothing", new CultureInfo(c)) ?? "null"));
        CultureInfo.CurrentUICulture = new CultureInfo("id-ID"); Printed.Say(rm.GetString("Hello")); CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try { new ResourceManager("Framework.Gone", typeof(ResourceChecks).Assembly).GetString("x"); } catch (MissingManifestResourceException e) { Printed.Say(e.Message.Split('"')[1]); }
        { var b = Encoding.ASCII.GetBytes("memory"); fixed (byte* p = b) { var u = new UnmanagedMemoryStream(p, 4, 6, FileAccess.ReadWrite); u.Position = 5; u.WriteByte((byte)'Y'); u.Position = 0; var buf = new byte[10]; int n = u.Read(buf, 0, 10); Printed.Say(n + " " + u.Length + " " + Convert.ToHexString(buf, 0, n)); } }
        var f = new FileNotFoundException("m", "f.txt", new Exception("i")); Printed.Say(f.Message + " " + f.FileName + " " + f.InnerException.Message);
        {
            var m3 = new MemoryStream(); var w3 = new BinaryWriter(m3); w3.Write(-12.3456m); w3.Write((Half)1.5); w3.Write("ab".AsSpan()); w3.Flush(); m3.Position = 0;
            var r3 = new BinaryReader(m3); Printed.Say(m3.Length + " " + r3.ReadDecimal() + " " + r3.ReadHalf() + " " + r3.ReadChar());
            Printed.Say(Path.Combine(["a", "b", "c"]).Replace('\\', '/') + " " + typeof(UnmanagedMemoryStream).IsAssignableFrom(new ResourceReader(new MemoryStream(w2.ToArray())).Cast<DictionaryEntry>().Single(e => (string)e.Key == "s").Value.GetType()));
        }
    }
}

}
