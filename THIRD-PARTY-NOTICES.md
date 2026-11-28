# Third-party notices

The `dotnet-event-export` package redistributes the following components. Each one keeps its own license; EventExport's MIT license (see `LICENSE`) covers only EventExport's own source.

| Component | Version | License | Copyright | Project |
| --- | --- | --- | --- | --- |
| Microsoft.Diagnostics.Tracing.TraceEvent | 3.2.8 | MIT | © Microsoft Corporation | <https://github.com/Microsoft/perfview> |
| Microsoft.Diagnostics.NETCore.Client | 0.2.750501 | MIT | © Microsoft Corporation | <https://github.com/dotnet/diagnostics> |
| System.Diagnostics.EventLog | 10.0.12 | MIT | © Microsoft Corporation | <https://github.com/dotnet/runtime> |

Transitive .NET libraries are also redistributed. Each package's nuspec declares the MIT license and Microsoft copyright:

| Component | Version | Project |
| --- | --- | --- |
| Microsoft.Extensions.DependencyInjection.Abstractions | 8.0.2 | <https://github.com/dotnet/runtime> |
| Microsoft.Extensions.Logging.Abstractions | 8.0.3 | <https://github.com/dotnet/runtime> |
| Microsoft.NETCore.Platforms | 5.0.0 | <https://github.com/dotnet/runtime> |
| Microsoft.Win32.Registry | 5.0.0 | <https://github.com/dotnet/runtime> |
| System.Collections.Immutable | 9.0.8 | <https://github.com/dotnet/runtime> |
| System.IO.Pipelines | 9.0.8 | <https://github.com/dotnet/runtime> |
| System.Reflection.Metadata | 9.0.8 | <https://github.com/dotnet/runtime> |
| System.Reflection.TypeExtensions | 4.7.0 | <https://github.com/dotnet/corefx> |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | <https://github.com/dotnet/maintenance-packages> |
| System.Security.AccessControl | 5.0.0 | <https://github.com/dotnet/runtime> |
| System.Security.Principal.Windows | 5.0.0 | <https://github.com/dotnet/runtime> |
| System.Text.Encodings.Web | 9.0.8 | <https://github.com/dotnet/runtime> |
| System.Text.Json | 9.0.8 | <https://github.com/dotnet/runtime> |

Version numbers are the resolved versions in `src/EventExport/packages.lock.json`. Update these tables whenever the lock file changes a redistributed package or version.

The native and interop binaries in the package (`Dia2Lib.dll`, `TraceReloggerLib.dll`, and the `x86/`, `amd64/`, and `arm64/` copies of `KernelTraceControl*.dll` and `msdia140.dll`) are copied unmodified from the Microsoft.Diagnostics.Tracing.TraceEvent package. They are redistributed under that package's terms. EventExport does not build or modify them.

System.Diagnostics.EventLog ships its own `THIRD-PARTY-NOTICES.TXT` inside its NuGet package, covering components that the .NET runtime repository incorporates.

## MIT License (Microsoft components listed above)

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
