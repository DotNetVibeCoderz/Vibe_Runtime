using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Conformance;

// System.IO.Compression and System.Formats.Tar: round trips through the
// streams, ZipArchive and TarWriter/TarReader, and archives made by other
// tools (Python's gzip / zlib / zipfile / tarfile) read back.
static partial class Program
{
    const string PyGz = "H4sIAAAAAAACCvNOTSrNUwhKrExUcMpPzy9S8B4VGBUYfAIAd3HGKKgCAAA=";
    const string PyZlib = "eJzzTk0qzVMISqxMVHDKT88vUvAeFRgVGHwCAMG16jk=";
    const string PyZip = "UEsDBBQAAAAIAOIalF13ccYoGgAAAKgCAAAOAAAAZGF1bi9oaWphdS50eHTzTk0qzVMISqxMVHDKT88vUvAeFRgVGHwCAFBLAwQUAAAACADiGpRdTSGxJAYAAAAEAAAACAAAAGFrYXIudHh0S8xOLAIAUEsDBBQAAAAAAAAAIQAAAAAAAAAAAAAAAAAFAAAAZGF1bi9QSwECFAAUAAAACADiGpRdd3HGKBoAAACoAgAADgAAAAAAAAAAAAAAgAEAAAAAZGF1bi9oaWphdS50eHRQSwECFAAUAAAACADiGpRdTSGxJAYAAAAEAAAACAAAAAAAAAAAAAAAgAFGAAAAYWthci50eHRQSwECFAAUAAAAAAAAACEAAAAAAAAAAAAAAAAABQAAAAAAAAAAAAAAgAFyAAAAZGF1bi9QSwUGAAAAAAMAAwClAAAAlQAAAAAA";
    const string PyTarGz = "H4sIAAAAAAACCu3VMQ6CMBSA4c6eghMArRUnE0dGr/BUooaEkFoSjm9hMGJMnKgx/N/yGpYOzc+TWlzqe69mlAeFteMM3mdgX87D963VhUpyFUF39+LClWqZJLy/wmKlWZrtD9KXlZwrN1//H7p/Nm+Mmfavc6O1Snr6n522RdKKv+6O4qW5ZE4af/vBbLtTVw+LaEWTMcV49u/7fzPtf61t+CWw/yMYuyMDAAAAAAAAAAAAAPh7D6G2JvUAKAAA";

    static byte[] Drain(Stream s) { var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray(); }

    static void CompressionChecks()
    {
        string kebun = "";
        for (int i = 0; i < 40; i++) kebun += "Kebun Raya Bogor ";
        byte[] text = Encoding.UTF8.GetBytes(kebun);

        // 1. the three streams round trip, and compress
        foreach (var kind in new[] { "deflate", "gzip", "zlib" })
        {
            var packed = new MemoryStream();
            Stream w = kind == "deflate" ? new DeflateStream(packed, CompressionLevel.Optimal, true)
                : kind == "gzip" ? new GZipStream(packed, CompressionLevel.Optimal, true) : new ZLibStream(packed, CompressionLevel.Optimal, true);
            w.Write(text, 0, text.Length);
            w.Dispose();
            packed.Position = 0;
            Stream r = kind == "deflate" ? new DeflateStream(packed, CompressionMode.Decompress)
                : kind == "gzip" ? new GZipStream(packed, CompressionMode.Decompress) : new ZLibStream(packed, CompressionMode.Decompress);
            byte[] back = Drain(r);
            Check("Compression: " + kind + " round trip", Encoding.UTF8.GetString(back) == kebun && packed.ToArray().Length < text.Length / 4);
        }

        // 2. what other tools wrote
        byte[] gz = Drain(new GZipStream(new MemoryStream(Convert.FromBase64String(PyGz)), CompressionMode.Decompress));
        Check("Compression: a gzip file from Python", Encoding.UTF8.GetString(gz) == kebun);
        byte[] zl = Drain(new ZLibStream(new MemoryStream(Convert.FromBase64String(PyZlib)), CompressionMode.Decompress));
        Check("Compression: a zlib stream from Python", Encoding.UTF8.GetString(zl) == kebun);
        bool corrupt = false;
        try
        {
            var bad = Convert.FromBase64String(PyGz);
            bad[bad.Length - 6] ^= 0x55;
            Drain(new GZipStream(new MemoryStream(bad), CompressionMode.Decompress));
        }
        catch (InvalidDataException) { corrupt = true; }
        Check("Compression: a damaged gzip is InvalidDataException", corrupt);

        using (var zip = new ZipArchive(new MemoryStream(Convert.FromBase64String(PyZip)), ZipArchiveMode.Read))
        {
            var leaf = zip.GetEntry("daun/hijau.txt");
            Check("Compression: a zip from Python lists its entries", zip.Entries.Count == 3 && leaf != null && leaf.Name == "hijau.txt" && leaf.Length == text.Length);
            Check("Compression: a zip entry from Python reads back", Encoding.UTF8.GetString(Drain(leaf.Open())) == kebun
                && Encoding.UTF8.GetString(Drain(zip.GetEntry("akar.txt").Open())) == "akar");
        }

        // 3. ZipArchive create -> read -> update
        var zbytes = new MemoryStream();
        using (var zip = new ZipArchive(zbytes, ZipArchiveMode.Create, true))
        {
            using (var s = zip.CreateEntry("dokumen/catatan.txt").Open()) s.Write(text, 0, text.Length);
            using (var s = zip.CreateEntry("mentah.bin", CompressionLevel.NoCompression).Open()) s.Write(new byte[] { 1, 2, 3 }, 0, 3);
            zip.CreateEntry("kosong/");
        }
        using (var zip = new ZipArchive(new MemoryStream(zbytes.ToArray()), ZipArchiveMode.Read))
        {
            var note = zip.GetEntry("dokumen/catatan.txt");
            Check("Compression: ZipArchive writes what it reads", zip.Entries.Count == 3 && note.CompressedLength < note.Length
                && Encoding.UTF8.GetString(Drain(note.Open())) == kebun && Drain(zip.GetEntry("mentah.bin").Open()).Length == 3);
        }
        using (var zip = new ZipArchive(zbytes, ZipArchiveMode.Update, true))
        {
            zip.GetEntry("mentah.bin").Delete();
            using (var s = zip.CreateEntry("baru.txt").Open()) s.Write(Encoding.UTF8.GetBytes("tunas"), 0, 5);
        }
        zbytes.Position = 0;
        using (var zip = new ZipArchive(zbytes, ZipArchiveMode.Read))
            Check("Compression: ZipArchive update deletes and adds", zip.Entries.Count == 3 && zip.GetEntry("mentah.bin") == null
                && Encoding.UTF8.GetString(Drain(zip.GetEntry("baru.txt").Open())) == "tunas"
                && Encoding.UTF8.GetString(Drain(zip.GetEntry("dokumen/catatan.txt").Open())) == kebun);

        // 4. tar: write -> read (a long name goes into a pax header), and a tar.gz from Python
        var tbytes = new MemoryStream();
        string longName = "batang/";
        for (int i = 0; i < 15; i++) longName += "ranting/";
        longName += "pucuk.txt";
        using (var w = new TarWriter(tbytes, TarEntryFormat.Pax, true))
        {
            w.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "batang"));
            var e = new PaxTarEntry(TarEntryType.RegularFile, longName) { DataStream = new MemoryStream(text) };
            w.WriteEntry(e);
            var u = new UstarTarEntry(TarEntryType.RegularFile, "akar.txt") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("akar")) };
            w.WriteEntry(u);
        }
        tbytes.Position = 0;
        var names = new List<string>();
        string pucuk = null;
        using (var r = new TarReader(tbytes))
        {
            TarEntry e;
            while ((e = r.GetNextEntry()) != null)
            {
                names.Add(e.Name.TrimEnd('/') + ":" + e.EntryType);
                if (e.Name == longName) pucuk = Encoding.UTF8.GetString(Drain(e.DataStream));
            }
        }
        Check("Compression: TarWriter -> TarReader with a long pax name",
            names.Count == 3 && names[0] == "batang:Directory" && pucuk == kebun && names[2] == "akar.txt:RegularFile");

        var fromPy = new List<string>();
        using (var r = new TarReader(new GZipStream(new MemoryStream(Convert.FromBase64String(PyTarGz)), CompressionMode.Decompress)))
        {
            TarEntry e;
            while ((e = r.GetNextEntry()) != null) fromPy.Add(e.Name + "=" + Encoding.UTF8.GetString(Drain(e.DataStream)));
        }
        Check("Compression: a tar.gz from Python", fromPy.Count == 2 && fromPy[0] == "akar.txt=akar" && fromPy[1] == longName + "=pucuk");
    }
}
