# Third-party notices

RustNetRuntime is MIT licensed (`LICENSE`). It carries this, which others wrote:

## .NET

`crates/rustclr-bcl/managed/library/library.pack` holds parts of .NET's class
library in IL (XML, `System.Data`, `System.Text.Json`, PLINQ, Dataflow,
Pipelines and more), taken from the NuGet package
`Microsoft.NETCore.App.Runtime.linux-x64` by `tools/dotnet-library`. It is in
every `rustnet` built with the `library` feature, which is the default.
Declarations of enums, delegates and simple exceptions
(`managed/RustBCL.Types/Simple.cs`) and the list of members in
`crates/rustclr-bcl/members/` are written from .NET's metadata, and error
messages are .NET's.

> The MIT License (MIT). Copyright (c) .NET Foundation and Contributors.
> All rights reserved.

The full text is in `crates/rustclr-bcl/managed/library/LICENSE.dotnet.txt`, and
the notices for what .NET itself takes from others in
`THIRD-PARTY-NOTICES.dotnet.txt` beside it. An installed `rustnet` has both in
`licenses/`.
