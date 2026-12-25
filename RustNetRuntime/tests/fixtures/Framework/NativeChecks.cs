// What a package with a native library beside it asks of the framework: handles
// that own something, delegates that native code calls, loading by name, and
// the encryption that works on a stream block by block.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Checked
{

static unsafe class NativeChecks
{
    public static void Run()
    {
        Printed.Compare("handles that own", Handles, """
            True False False
            release 5
            True 5
            add to a closed one: ObjectDisposedException|Cannot access a disposed object. Object name: 'Checked.NativeChecks+Owned'.
            release a closed one: ObjectDisposedException|Cannot access a disposed object. Object name: 'Checked.NativeChecks+Owned'.
            dispose twice: ok
            True
            True kebun True
            a freed one: InvalidOperationException|Handle is not initialized.
            9 True
            """);
        Printed.Compare("delegates for native code", Callbacks, """
            2 1 True
            -2 2
            197.75
            42
            generic: ArgumentException|The specified Type must not be a generic type. (Parameter 'delegate')
            """);
        Printed.Compare("libraries by name", Libraries, """
            False 0
            missing: DllNotFoundException|True
            no-such-library True True
            asked first: ok
            1
            a second resolver: InvalidOperationException|A resolver is already set for the assembly.
            False True
            """);
        Printed.Compare("encrypting a stream", Streams, """
            1 272 86874BDD4A432C3A True True
            7 272 86874BDD4A432C3A True True
            16 272 86874BDD4A432C3A True True
            33 272 86874BDD4A432C3A True True
            500 272 86874BDD4A432C3A True True
            32 3 96
            32 1 32
            32 4 128
            16 16 9 128 False
            16 16 kebun 0;kebun 1;kebun 2;kebun 3; 228
            part of a block: ArgumentOutOfRangeException|TransformBlock may only process bytes in block sized increments. (Parameter 'inputCount')
            not whole: CryptographicException|The input data is not a complete block.
            reading a writer: NotSupportedException|Stream does not support reading.
            writing a reader: NotSupportedException|Stream does not support writing.
            flushed twice: NotSupportedException|FlushFinalBlock() method was called twice on a CryptoStream. It can only be called once.
            False True False
            True
            kebun raya
            a2VidW4gMDtrZWJ1biAxO2tlYnVuIDI7a2VidW4gMztrZWJ1biA0Ow== kebun 0;kebun 1;kebun 2;kebun 3;kebun 4;
            spaces refused: FormatException|One of the identified items was in an invalid format.
            """);
        Printed.Compare("keys from keys", Derived, """
            6244858F8E7B56CA38150FF47947066F93F1388729F652D4F82936771677AB8A2092F009BEF5D5656610
            D8338FD91CB774FBC35C830F447BE276F8F939F0348236D56F5C84CCC4F57804DE4E00F1A5502D30807F5A864308E66F0FBAC219E416C50BC9355207EF58F77D
            36D4C89B169E9168000D2CB9DABDE5CBD133B6E4646BB8D093
            too long: ArgumentOutOfRangeException|Output keying material length can be at most 8160 bytes (255 * hash length). (Parameter 'outputLength')
            nothing: ArgumentOutOfRangeException|outputLength ('0') must be a non-negative and non-zero value. (Parameter 'outputLength') Actual value was 0.
            1835EFEA147AF61F7C74F62B488322B9F4998ACFDA12ED74F32B69AC661002CF 8E7916646E02F2092ECF7A4565F33DF8 1000
            D4F0895FA10C24ECA5FBBB48DAEF48875AD8FC93
            """);
    }

    static void Try(string name, Action what)
    {
        try { what(); Printed.Say(name + ": ok"); }
        catch (Exception e) { Printed.Say(name + ": " + e.GetType().Name + "|" + e.Message.ReplaceLineEndings(" ")); }
    }

    // -- handles -------------------------------------------------------------

    sealed class Owned : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Owned(IntPtr value) : base(true) => SetHandle(value);
        protected override bool ReleaseHandle() { Printed.Say("release " + handle); return true; }
    }

    static void Handles()
    {
        var h = new Owned(5);
        bool taken = false;
        h.DangerousAddRef(ref taken);
        h.Dispose();
        Printed.Say(taken + " " + h.IsClosed + " " + h.IsInvalid);
        h.Dispose();
        h.DangerousRelease();
        Printed.Say(h.IsClosed + " " + h.DangerousGetHandle());
        Try("add to a closed one", () => { bool again = false; h.DangerousAddRef(ref again); });
        Try("release a closed one", () => h.DangerousRelease());
        Try("dispose twice", () => h.Dispose());
        using (var none = new Owned(-1)) Printed.Say(none.IsInvalid);
        var kept = GCHandle.Alloc("kebun");
        Printed.Say(kept.IsAllocated + " " + kept.Target + " " + (GCHandle.FromIntPtr(GCHandle.ToIntPtr(kept)) == kept));
        kept.Free();
        Try("a freed one", () => Printed.Say(kept.Target));
        var data = new[] { 1, 2, 3 };
        var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
        Marshal.WriteInt32(pinned.AddrOfPinnedObject(), 4, 9);
        Printed.Say(data[1] + " " + (pinned.AddrOfPinnedObject() == Marshal.UnsafeAddrOfPinnedArrayElement(data, 0)));
        pinned.Free();
    }

    // -- callbacks -----------------------------------------------------------

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Compare(int* a, int* b);
    delegate double Mix(byte a, double b, long c, float d);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static int Twice(int n) => n * 2;

    static void Callbacks()
    {
        int calls = 0;
        Compare compare = (a, b) => { calls++; return *a - *b; };
        IntPtr at = Marshal.GetFunctionPointerForDelegate(compare);
        int x = 5, y = 3;
        var there = (int*)NativeMemory.Alloc(8);
        (there[0], there[1]) = (x, y);
        Printed.Say(((delegate* unmanaged[Cdecl]<int*, int*, int>)at)(there, there + 1) + " " + calls + " " + (Marshal.GetFunctionPointerForDelegate(compare) == at));
        var back = Marshal.GetDelegateForFunctionPointer<Compare>(at);
        Printed.Say(back(there + 1, there) + " " + calls);
        Mix mix = (a, b, c, d) => a + b + c + d;
        var again = Marshal.GetDelegateForFunctionPointer<Mix>(Marshal.GetFunctionPointerForDelegate(mix));
        Printed.Say(again(200, 0.5, -3, 0.25f));
        delegate* unmanaged[Cdecl]<int, int> twice = &Twice;
        Printed.Say(twice(21));
        Try("generic", () => Marshal.GetFunctionPointerForDelegate<Func<int>>(() => 1));
        NativeMemory.Free(there);
        GC.KeepAlive(compare);
    }

    // -- libraries -----------------------------------------------------------

    [DllImport("no-such-library", EntryPoint = "f")] static extern int Missing();

    static void Libraries()
    {
        Printed.Say(NativeLibrary.TryLoad("no-such-library", out var none) + " " + none);
        Try("missing", () => { try { Missing(); } catch (DllNotFoundException e) { throw new DllNotFoundException(e.Message.Contains("no-such-library").ToString()); } });
        int asked = 0;
        NativeLibrary.SetDllImportResolver(typeof(NativeChecks).Assembly, (name, assembly, path) => { asked++; Printed.Say(name + " " + (assembly == typeof(NativeChecks).Assembly) + " " + (path == null)); return IntPtr.Zero; });
        Try("asked first", () => { try { Missing(); } catch (DllNotFoundException) { } });
        Printed.Say(asked);
        Try("a second resolver", () => NativeLibrary.SetDllImportResolver(typeof(NativeChecks).Assembly, (_, _, _) => IntPtr.Zero));
        Printed.Say(RuntimeInformation.IsOSPlatform(OSPlatform.Create("KEBUN")) + " " + (RuntimeInformation.RuntimeIdentifier.Length > 0));
    }

    // -- streams -------------------------------------------------------------

    static void Streams()
    {
        using var aes = Aes.Create();
        (aes.Key, aes.IV) = (Enumerable.Range(0, 32).Select(n => (byte)n).ToArray(), Enumerable.Range(100, 16).Select(n => (byte)n).ToArray());
        byte[] text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 30).Select(n => "kebun " + n + ";")));
        foreach (int step in new[] { 1, 7, 16, 33, 500 })
        {
            var sealed_ = new MemoryStream();
            using (var c = new CryptoStream(sealed_, aes.CreateEncryptor(), CryptoStreamMode.Write, true))
                for (int n = 0; n < text.Length; n += step) c.Write(text, n, Math.Min(step, text.Length - n));
            byte[] made = sealed_.ToArray();
            sealed_.Position = 0;
            var open = new MemoryStream();
            using (var c = new CryptoStream(sealed_, aes.CreateDecryptor(), CryptoStreamMode.Read))
            {
                var piece = new byte[step];
                for (int n; (n = c.Read(piece, 0, step)) > 0;) open.Write(piece, 0, n);
            }
            Printed.Say(step + " " + made.Length + " " + Convert.ToHexString(SHA256.HashData(made))[..16] + " " + open.ToArray().SequenceEqual(text) + " " + aes.EncryptCbc(text, aes.IV).SequenceEqual(made));
        }

        // Pages of a file, each by itself: the stream below is moved between
        // reads and nothing past what was asked for may be taken from it.
        using var pages = Aes.Create();
        (pages.Key, pages.Mode, pages.Padding) = (aes.Key, CipherMode.ECB, PaddingMode.None);
        var file = new MemoryStream();
        var writer = new CryptoStream(file, pages.CreateEncryptor(), CryptoStreamMode.Write);
        var reader = new CryptoStream(file, pages.CreateDecryptor(), CryptoStreamMode.Read);
        for (int n = 0; n < 4; n++) writer.Write(Enumerable.Repeat((byte)(n + 1), 32).ToArray(), 0, 32);
        var page = new byte[32];
        foreach (int n in new[] { 2, 0, 3 })
        {
            file.Position = n * 32;
            Printed.Say(reader.Read(page, 0, 32) + " " + page.Distinct().Single() + " " + file.Position);
        }
        file.Position = 32;
        writer.Write(Enumerable.Repeat((byte)9, 32).ToArray(), 0, 32);
        file.Position = 32;
        Printed.Say(reader.Read(page, 0, 16) + " " + reader.Read(page, 16, 16) + " " + page.Distinct().Single() + " " + file.Length + " " + writer.HasFlushedFinalBlock);

        // Holding back what may be padding.
        var decryptor = aes.CreateDecryptor();
        byte[] cipher = aes.EncryptCbc(text, aes.IV), room = new byte[64];
        Printed.Say(decryptor.TransformBlock(cipher, 0, 32, room, 0) + " " + decryptor.TransformBlock(cipher, 32, 16, room, 16) + " " + Encoding.ASCII.GetString(room, 0, 32) + " " + decryptor.TransformFinalBlock(cipher, 48, cipher.Length - 48).Length);
        Try("part of a block", () => aes.CreateEncryptor().TransformBlock(cipher, 0, 5, room, 0));
        Try("not whole", () => new CryptoStream(new MemoryStream(new byte[5]), aes.CreateDecryptor(), CryptoStreamMode.Read).Read(room, 0, 5));
        Try("reading a writer", () => writer.Read(room, 0, 1));
        Try("writing a reader", () => reader.Write(room, 0, 1));
        Try("flushed twice", () => { var c = new CryptoStream(new MemoryStream(), aes.CreateEncryptor(), CryptoStreamMode.Write); c.FlushFinalBlock(); c.FlushFinalBlock(); });
        var digest = new CryptoStream(Stream.Null, SHA256.Create(), CryptoStreamMode.Write);
        Printed.Say(digest.CanRead + " " + digest.CanWrite + " " + digest.CanSeek);
        using (var sha = SHA256.Create())
        {
            using (var c = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) c.Write(text, 0, text.Length);
            Printed.Say(sha.Hash.SequenceEqual(SHA256.HashData(text)));
        }
        using var base64 = new CryptoStream(new MemoryStream(Encoding.ASCII.GetBytes("a2VidW4gcmF5YQ==")), new FromBase64Transform(), CryptoStreamMode.Read);
        Printed.Say(new StreamReader(base64).ReadToEnd());
        var lines = new MemoryStream();
        using (var c = new CryptoStream(lines, new ToBase64Transform(), CryptoStreamMode.Write, true)) for (int n = 0; n < 40; n += 5) c.Write(text, n, 5);
        string coded = Encoding.ASCII.GetString(lines.ToArray());
        byte[] spaced = Encoding.ASCII.GetBytes(coded.Insert(5, "\r\n").Insert(20, " "));
        var plain = new MemoryStream();
        using (var c = new CryptoStream(plain, new FromBase64Transform(), CryptoStreamMode.Write, true)) for (int n = 0; n < spaced.Length; n++) c.Write(spaced, n, 1);
        Printed.Say(coded + " " + Encoding.ASCII.GetString(plain.ToArray()));
        Try("spaces refused", () => new FromBase64Transform(FromBase64TransformMode.DoNotIgnoreWhiteSpaces).TransformFinalBlock(spaced, 0, spaced.Length));
    }

    static void Derived()
    {
        byte[] secret = Encoding.ASCII.GetBytes("rahasia"), salt = Encoding.ASCII.GetBytes("garam123"), info = Encoding.ASCII.GetBytes("kebun");
        Printed.Say(Convert.ToHexString(HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 42, salt, info)));
        Printed.Say(Convert.ToHexString(HKDF.Extract(HashAlgorithmName.SHA512, secret, salt)));
        Printed.Say(Convert.ToHexString(HKDF.Expand(HashAlgorithmName.SHA1, HKDF.Extract(HashAlgorithmName.SHA1, secret), 25, info)));
        Try("too long", () => HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 255 * 32 + 1));
        Try("nothing", () => HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 0));
#pragma warning disable SYSLIB0041, SYSLIB0060
        using var old = new Rfc2898DeriveBytes("rahasia", salt);
        Printed.Say(Convert.ToHexString(old.GetBytes(32)) + " " + Convert.ToHexString(old.GetBytes(16)) + " " + old.IterationCount);
#pragma warning restore SYSLIB0041, SYSLIB0060
        Printed.Say(Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2("rahasia", salt, 1000, HashAlgorithmName.SHA256, 20)));
    }
}
}
