# .NET 11 dan Repository GitHub Resmi .NET

## Organisasi GitHub Resmi

- https://github.com/dotnet

## Repository Utama

| Repository | Deskripsi |
|------------|------------|
| dotnet/runtime | Runtime .NET, BCL, JIT, GC, NativeAOT |
| dotnet/sdk | .NET SDK dan CLI |
| dotnet/aspnetcore | ASP.NET Core, Blazor, SignalR |
| dotnet/efcore | Entity Framework Core |
| dotnet/maui | .NET MAUI |
| dotnet/roslyn | Compiler C# dan VB.NET |
| dotnet/wpf | WPF |
| dotnet/winforms | Windows Forms |
| dotnet/fsharp | Bahasa dan tooling F# |
| dotnet/docs | Dokumentasi resmi |
| dotnet/extensions | DI, Logging, Configuration |
| dotnet/msbuild | Build engine |
| dotnet/csharplang | Proposal dan spesifikasi C# |
| dotnet/runtime-lab | Eksperimen runtime |
| dotnet/announcements | Pengumuman resmi |

---

# Fitur Baru .NET 11

## Runtime

- Runtime Async terintegrasi ke runtime
- Async stack trace lebih bersih
- Overhead async lebih rendah
- Tiered compilation untuk async
- NativeAOT interface dispatch lebih cepat
- Crash reporting bawaan
- Peningkatan JIT compiler
- Arm SVE2 dan AVX-VNNI-512 intrinsics
- Dukungan hardware FP16

## Libraries

### System.Text.Json

- PascalCase Naming Policy
- F# Discriminated Union Support
- NDJSON Serialization
- PipeWriter Serialization
- Generic TypeInfo retrieval

### Compression

- Dukungan Zstandard (ZSTD)
- ZIP enhancement
- CRC32 validation

### LINQ

- FullJoin()
- Tuple-based Join()

### Cryptography

- X25519DiffieHellman

### Random

- Random.NextInteger<T>()
- Random.NextBinaryFloat<T>()

### OpenTelemetry

- MemoryCache Metrics bawaan

## SDK

- Installer lebih kecil
- NativeAOT CLI lebih matang
- MSBuild Server aktif secara default
- dotnet test timeout support
- dotnet test maximum failed tests

## C# 15

- Labeled break dan continue
- Union Pattern Matching
- Exhaustiveness Analysis lebih baik

## ASP.NET Core 11

### Blazor

- DisplayName Component
- BasePath Component
- CacheView untuk SSR
- Auto Pause Circuits

### OpenAPI

- OpenAPI 3.2 Support
- Server-Sent Events Support

### SignalR

- Authentication Refresh Support

## Entity Framework Core 11

- SQL Server VECTOR_SEARCH()
- DiskANN Index Support
- JSON_CONTAINS()
- Full Text Search Support
- MaxBy/MinBy SQL Translation

## .NET MAUI 11

- Cross-platform Passkey Authentication
- Incremental Hot Reload
- Shell Route Templates
- AOT-safe RelativeSource Binding
- Map Control Improvements

## Fitur Paling Menarik untuk Enterprise

1. Runtime Async
2. NativeAOT
3. EF Core Vector Search
4. Zstandard Compression
5. FullJoin LINQ
6. OpenTelemetry Metrics
7. C# 15 Union Pattern
8. Blazor CacheView
9. SIMD Improvements
10. MSBuild Server
