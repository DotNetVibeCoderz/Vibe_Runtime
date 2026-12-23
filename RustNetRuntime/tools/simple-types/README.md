# simple-types

Writes `crates/rustclr-bcl/managed/RustBCL.Types/Simple.cs`: the enums, delegates
and exceptions of .NET that RustBCL lacks and that are their declaration and
nothing else. It reads them from the .NET that runs it, by reflection.

```bash
dotnet build -c Release
cargo run -q -p rustclr-bcl --example known_types > known.txt   # without RustBCL.Types itself
dotnet bin/Release/net10.0/simple-types.dll known.txt \
    ../../crates/rustclr-bcl/managed/RustBCL.Types/Simple.cs \
    $(grep ^assembly ../dotnet-library/library.txt | sed 's/^assembly//')
```

The assemblies at the end are the ones `tools/dotnet-library` already takes
whole. `known.txt` must not have the types of `Simple.cs` itself, or they would
be taken for known and left out.
