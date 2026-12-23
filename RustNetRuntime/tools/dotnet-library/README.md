# dotnet-library

Makes `crates/rustclr-bcl/managed/library/library.pack`: the parts of .NET's own
class library that RustCLR runs as they are, instead of a rewrite. XML, data
sets, JSON, PLINQ, descriptors and the like are plain C# that needs nothing of
CoreCLR, and MIT licensed.

```bash
dotnet build -c Release
# the types RustBCL has itself, which the pack must not have
cargo run -q -p rustclr-bcl --example known_types > known.txt
dotnet bin/Release/net10.0/dotnet-library.dll \
    ~/.nuget/packages/microsoft.netcore.app.runtime.linux-x64/<version>/runtimes/linux-x64/lib/net10.0 \
    known.txt library.txt ../../crates/rustclr-bcl/managed/library/library.pack [directory for the DLLs]
```

Take the **linux** runtime package: its assemblies are pure IL. The ones an
installed .NET has are compiled ahead of time, and much larger.

What it does:

1. **Mark** (`Library.cs`). `library.txt` names whole assemblies and single types
   of CoreLib. Everything those need that is not in `known.txt` comes along, and
   nothing else.
2. **Rewrite** (`Folding.cs`). `Vector128.IsHardwareAccelerated` and other
   questions with one answer here become that answer, and the branch that is
   never taken goes away with all it needed. `redirect` lines in `library.txt`
   send one call in one method somewhere else.
3. **Messages** (`Messages.cs`). `SR.GetString` reads a resource; the text is put
   in place instead.
4. **Write**. One deflated file with all assemblies and an index of their types.

It prints `lacks` lines for what the marked code calls that RustBCL does not
have: `cargo run --example library_needs` says whether that is still so.

After a change to the pack or to what RustBCL has, run
`tests/fixtures/Framework`, which is mostly programs over it.
