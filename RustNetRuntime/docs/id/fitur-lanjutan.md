# Fitur lanjutan C# di RustCLR

Fitur lanjutan C# mana yang berjalan di RustCLR — diukur, bukan diklaim.

*[English →](../advanced-features.md)*

Setiap baris di bawah berasal dari `tests/fixtures/AdvancedFeatures/`, yang
menguji tiap fitur dalam prosesnya sendiri lalu membandingkan keluaran RustCLR
dengan .NET. Sebuah fitur dihitung didukung hanya kalau keduanya menghasilkan
**keluaran yang identik** — berjalan tanpa crash saja tidak cukup, karena
jawaban yang salah lebih buruk daripada kegagalan yang jelas.

```bash
cd tests/fixtures/AdvancedFeatures
dotnet build -c Release
bash probe.sh
```

---

## Matriksnya

**21 dari 21 probe menghasilkan keluaran identik di kedua runtime.**

Itu pernyataan tentang *keluaran*, bukan tentang kemampuan. Baris `async`,
threading dan TPL ditandai ⚠️ karena probe tidak bisa membedakannya: ketiganya
memberi jawaban yang sama dengan .NET, tanpa konkurensi sama sekali. Probe yang
mengukur tumpang tindih waktu nyata akan gagal.

### Asynchronous & Parallel Programming

| Fitur | RustCLR | Alasan |
| --- | --- | --- |
| `async` / `await` | ⚠️ **jalan, sinkron** | Builder dan awaiter-nya sudah ada; lihat catatan di bawah |
| `Task`, `Task<T>`, `WhenAll`, `TaskCompletionSource` | ✅ | Hasil, urutan, dan propagasi exception sama dengan .NET |
| Task Parallel Library (TPL) | ❌ | `Parallel.For` belum diimplementasikan |
| Threading, `lock`, `Interlocked` | ⚠️ **jalan, tapi diserialkan** | Lihat catatan di bawah |

### Memory & Resource Management

| Fitur | RustCLR | Alasan |
| --- | --- | --- |
| Garbage Collection | ✅ | Mark-sweep, menangani siklus, bisa diganti |
| `IDisposable` / `using` | ✅ | Dispatch interface menemukan `Dispose` yang konkret |
| `IAsyncDisposable` / `await using` | ✅ | Jalan, dengan `ValueTask` di bawahnya. Dispose berjalan setelah body |
| `Span<T>`, `Memory<T>` | ❌ | Ref struct generic, dan `stackalloc` butuh `localloc` |

### Modern Language Features (C# 12–15)

| Fitur | RustCLR | Alasan |
| --- | --- | --- |
| Primary Constructors (C# 12) | ✅ | Dikompilasi jadi constructor dan field biasa |
| Collection Expressions — array | ✅ | `[1, 2, 3]` adalah `newarr` plus `InitializeArray` |
| Collection Expressions — spread | ❌ | `[..a, b]` diturunkan lewat `Span<T>` |
| Collection Expressions — span | ❌ | `ReadOnlySpan<char> x = ['a']` butuh `Span<T>` |
| Extension Members (C# 14) | ✅ | Metode statis dengan parameter penerima |
| Interceptors | ✅ | Penulisan ulang saat kompilasi; runtime hanya melihat IL biasa |
| Union Types | **belum ada di .NET 10** | Compiler mengurai sintaksnya; `System.Runtime.CompilerServices.IUnion` tidak ada |
| Closed Hierarchies | **belum ada di .NET 10** | Sama — `IsClosedTypeAttribute` tidak ada di BCL |
| Extension Indexers | ⚠️ | Bagian dari extension members C# 14; bentuk property dan metode terverifikasi, indexer belum |

### Advanced Interop

| Fitur | RustCLR | Alasan |
| --- | --- | --- |
| P/Invoke | ✅ | Pemuatan dinamis sungguhan; probe-nya membaca process id sendiri |
| Type Marshalling | ✅ | Struct blittable, dengan tata letak yang sama seperti .NET (`Explicit`, `Pack`, `Size`) |
| Unsafe Code, pointer | ✅ | `stackalloc`, `fixed`, aritmetika, `&x`, buffer `fixed`, dan `[InlineArray]`. Pointer di sini bukan alamat mesin |

### High-Level Abstractions

| Fitur | RustCLR | Alasan |
| --- | --- | --- |
| LINQ | ✅ **jalan, lazy** | semua operator `Enumerable` .NET 10 secara native; lihat catatan di bawah |
| Koleksi generic | ✅ | `List`, `Dictionary`, `HashSet`, `Queue`, `Stack`, secara native |
| `foreach` atas `IEnumerable<T>` | ✅ | Termasuk iterator `yield return` dan enumerator buatan pengguna |
| Pattern Matching, switch expression | ✅ | Pattern tipe, relasional, logis, dan property |
| Records | ✅ | Butuh `EqualityComparer<T>.Default`, yang kini sudah ada |
| Source Generators | ✅ | Saat kompilasi; runtime hanya melihat IL biasa |
| `System.Xml`, `System.Data`, `System.Text.Json`, PLINQ, Dataflow | ✅ | IL milik .NET sendiri, dijalankan apa adanya |
| `dynamic` | ✅ | Binder C# berjalan di dalam program: overload, operator, konversi, `ExpandoObject`, `DynamicObject`. 3–5 µs per operasi |

---

## Argumen tipe generic

`List<int>` dan `List<string>` menjalankan metode native yang sama di atas
penyimpanan yang mendeskripsikan dirinya sendiri, dan setiap objek mengingat
sebagai apa ia dibuat. Karena itu `GetType()`, `is`, cast dan boxing menjawab
seperti di .NET. Beberapa tempat yang argumennya masih tidak diketahui ada di
[limitations.md](../limitations.md).

---

## LINQ bersifat lazy

Sebuah operator hanya mencatat apa yang diminta; elemen diambil satu per satu
saat hasilnya dibaca. Jadi efek samping di dalam predikat terjadi di `foreach`,
sequence tak hingga bisa diambil sebagian, dan query melihat isi sumbernya pada
saat dibaca. `finally` sebuah iterator tetap jalan bila pembacaan berhenti lebih
awal.

Pengurutan membandingkan angka, string, tuple, dan tipe apa pun yang punya
`CompareTo`, atau memakai `IComparer<T>` yang diberikan. Tipe kunci lain
**ditolak** dengan pesan yang jelas alih-alih diurutkan sembarangan.

---

## Thread, task, dan `await` itu nyata

`Thread.Start()` membuat thread OS dan `Join()` menunggunya. `lock` benar-benar
mengecualikan, dan consumer yang menunggu producer yang dimulai belakangan tidak
menggantung. Thread baru memakai heap, static, dan binding yang sama, dengan
frame sendiri serta salinan loader sendiri, sehingga tidak ada lock di jalur yang
menjalankan setiap instruksi.

`await` menangguhkan: metode `async` yang menunggu task yang belum selesai
menyalin state machine-nya ke heap lalu kembali, dan thread yang menyelesaikan
task itulah yang melanjutkannya. `Task.Run` dan `Parallel.*` antre di pool dengan
satu worker per core; `Task.Delay` memasang timer. Thread yang menunggu sebuah
task ikut mengerjakan antrean, jadi task yang menunggu task lain tidak membuat
pool macet.

---

## Fitur saat kompilasi tidak butuh dukungan runtime

**Source generators** dan **interceptors** bekerja, dan alasannya layak
dinyatakan terang-terangan: keduanya berjalan di dalam compiler. Saat RustCLR
melihat assembly-nya, kode yang dihasilkan dan call site yang ditulis ulang
sudah menjadi IL biasa.

Fixture-nya membuktikan hal ini, bukan mengasumsikannya. `Generator/` adalah
incremental generator sungguhan yang meng-*emit* sebuah kelas dengan isi yang
dihitung dari kompilasinya, dan secara terpisah menulis ulang satu call site
dengan `InterceptsLocationAttribute`. Kedua probe lolos di RustCLR dengan
keluaran yang sama dengan .NET.

Konsekuensi praktisnya: pustaka apa pun yang dibangun di atas source generation
— banyak serializer, mapper, dan DI container — punya peluang bagus untuk
berjalan, asalkan apa yang *dihasilkannya* tetap berada dalam subset yang
didukung.

---

## Dua fitur yang belum ada di mana pun

**Union types** dan **closed hierarchies** masih berupa proposal C#. Compiler di
.NET 10 mengurai sintaksnya, tetapi tipe runtime yang dibutuhkannya
(`IUnion`, `IsClosedTypeAttribute`) tidak ada di BCL, sehingga gagal dikompilasi
bahkan di .NET sendiri:

```
error CS0518: Predefined type 'System.Runtime.CompilerServices.IUnion' is not defined
error CS0656: Missing compiler required member 'IsClosedTypeAttribute..ctor'
```

Keduanya tidak bisa didukung runtime mana pun sampai BCL merilisnya.

---

## Memeriksa program Anda sendiri

```bash
dotnet build -c Release
rustnet verify bin/Release/net10.0/AplikasiAnda.dll
```

`verify` menyebutkan setiap anggota yang dirujuk program Anda tetapi tidak bisa
disediakan RustCLR, dan setiap metode yang IL-nya gagal verifikasi — sebelum
Anda menjalankannya. Baris bertuliskan `<generic instantiation>` adalah celah
yang dijelaskan di atas.
