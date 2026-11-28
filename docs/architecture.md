# Tool architecture and compatibility

EventExport is a command-line projection tool, not an event collector or a public .NET library. Its supported integration surface is the command, its options, exit codes, and emitted output. The implementation lives in `src/EventExport/`; this document records the boundaries preserved across its source files.

Export means selecting and formatting decoded records; it does not mean losslessly converting `.nettrace`, `.etl`, or `.evtx` into another native trace format. Consumers must retain the source file when original fidelity matters.

## Processing path

1. `Options.Parse` validates the command before opening the input. `.nettrace` uses the EventPipe reader; `.etl` uses the Windows ETW file reader; `.evtx` uses the Windows Event Log reader and is rejected outside Windows.
2. A read-only input guard prevents output from aliasing and overwriting the input. Readers produce normalized `EventRecord` values with a scanned-event sequence. Basic filters are applied before constructing a full record when possible.
3. `InspectRecords` applies remaining payload/content filters and sends matching records through the same bounded projection path. `summary` and `payload-summary` aggregate matching records; `modules` and `frames` use trace-specific passes and cannot process EVTX.
4. `OutputTarget` stages file output and only publishes it after a successful scan. Failed temporary-file cleanup is reported on standard error without masking the scan failure. `BoundedTextWriter` enforces the aggregate UTF-8 byte limit. On standard output, data already written cannot be rolled back.
5. A completion diagnostic goes to standard error, leaving standard output available for machine-readable CSV or JSON Lines. For record and aggregate formats, its `Scanned=` line has a fixed, consumer-parsed format. `modules` and `frames` write their own informational `Modules=`/`Stacks=` summaries instead, which are outside that contract. Input-specific counters (an `IRecordDiagnostics` observing matched records, such as EVTX unrendered messages) are written on separate lines after it and never appended to it.

This shared pipeline is deliberate: adding an input adapter must not bypass filtering, payload normalization, cancellation, or staged output. Extraction into input, projection, output, and CLI files should keep these contracts and their existing integration tests intact rather than creating a second converter.

## Source topology and classification

- `src/EventExport/` is production code. `Program.cs` is the CLI entry point; `Options.cs` owns parsing and help, `RecordPipeline.cs` owns scan orchestration, `EvtxReader.cs` and `TraceRecordReader.cs` own input decoding (`EvtxSystemFields.cs` holds the platform-neutral EVTX system-field mapping, display-name cache, and EVTX diagnostics so they are unit-tested on every platform), `RecordNormalization.cs` bounds values, `RecordFormatting.cs` owns event projections, `ModuleProjection.cs` and `ModuleMap.cs` own module and frame views, and `OutputTarget.cs` owns staged, bounded output. The related record and field statistics types live alongside their owners. The static `EventExport` implementation is partial so existing internal test access and the shared streaming pipeline remain intact without a second orchestration layer.
- `tests/EventExport.Tests/` contains unit and generated-fixture integration tests. `tests/performance/` contains opt-in measurement probes and must not become a production dependency.
- `hooks/` and `scripts/` contain repository policy and developer tooling, not product behavior. `.github/` contains CI and repository automation.
- `constitution.md` is generated from `constitution.json`; change the JSON source and run `pwsh -File scripts/sync-constitution.ps1`.

These files share compatibility-sensitive records and a single streaming pipeline. Further extraction should follow cohesive responsibilities with directed dependencies and focused tests, without duplicating orchestration or changing observable contracts.

For a source change, start with this document, locate the matching behavior under `src/EventExport/`, and run the focused test class under `tests/EventExport.Tests/`. Changes to options, schemas, exit codes, normalization, cancellation, or output publication also require the README, changelog, and relevant integration tests.

## Verification boundaries

- The cross-platform integration test generates a short EventPipe `.nettrace` using a local `EventSource`, then reopens it through the CLI path to verify filtering and `text`, `jsonl`, `csv`, `summary`, `payload-fields`, and `payload-summary`. It checks byte-bound failure, staged-output cleanup, and unchanged input.
- Windows integration tests generate ETL events locally, including image load/unload/rundown and stack-walk records. They verify module intervals, resolved and unresolved frame rows, output limits, and read-only input. An EVTX test exports a few local Application-log records to a temporary file; it does not require committed traces. The EVTX integration test uses `[WindowsFact]`, so it reports Skipped, not Passed, on other platforms.
- CI collects coverage on both platforms and enforces the measured Windows line and branch floor. Linux cannot exercise ETL/EVTX, so its coverage is collected for visibility, not measured against the Windows floor. These tests verify small generated captures, not performance or every provider schema; the large-ETL memory probe remains optional.
- File-output failure is checked using the UTF-8 byte limit. Cancellation retains its documented staged-output contract but is not automatically exercised by a signal-based integration test; stdout cannot be rolled back after a partial write.

## Consumer contract

- `text` is for interactive inspection. Use `jsonl`, `csv`, `payload-fields`, or `payload-summary` for ingestion; see the [output format and field descriptions](../README.md#output-formats).
- CSV's fixed event columns are named by `EventExport.CsvHeader` in `RecordFormatting.cs`; promoted `payload_<name>` columns follow the fixed columns in the order requested. JSON Lines serializes `EventRecord` with default `System.Text.Json` options. Property names are therefore PascalCase (`Sequence`, `TraceEventId`, `Payload`), unlike the camelCase CSV columns, and HTML-sensitive and non-ASCII characters are `\uXXXX`-escaped. The [record field reference](../README.md#record-fields) maps the two formats. The record's scanned sequence is not a Windows Event Log record ID.
- `--contains` searches an unescaped rendering of the payload (`BuildSearchText`), so it matches decoded characters. Never reuse that relaxed-escaping serializer for emitted output.
- Fields from arbitrary trace providers are not a fixed schema. Inspect `payload-summary` and sample records before choosing promoted columns. EVTX EventData values are strings, not inferred numeric types.
- Large integers outside the safe JSON number range are normalized to text. A consumer must not coerce `0x` values through floating-point arithmetic.
- Default record and byte limits are intentional. `--max-events 0` and `--max-output-bytes 0` explicitly disable those respective aggregate limits for streaming workflows; per-value normalization limits still apply.
- A zero exit code means the scan completed. Exit code 2 means invalid arguments, 3 means parsing or output failed, and 130 means the operator canceled the run. A failed staged file is not published; a consumer of stdout must handle partial output on failure or cancellation.

Changing option names, supported format names, column names/order, JSON field names/types or casing, normalization, exit codes, capability tokens, or the supported runtime range is a consumer-facing compatibility change. Update tests, `--help`, the README, and `CHANGELOG.md` together. Do not infer support for a platform or a format from a package ID: use the documented platform matrix and the capability tokens in `--help`.

## Repository boundaries

- The production package is defined in `src/EventExport/EventExport.csproj`; committed lockfiles and CI's locked restore make dependency resolution reproducible.
- Integration tests use generated EventPipe and ETL data and temporary local-log EVTX exports, never committed customer traces. The optional large-file ETL probe lives under `tests/performance/`.
- The tool targets `net8.0` with `RollForward=Major`, so it runs on .NET 8 when present and otherwise on the next installed major runtime. CI runs the test suite and the installed command a second time with `DOTNET_ROLL_FORWARD=LatestMajor`, and asserts the packaged `runtimeconfig.json` policy, so a forward-compatibility break shows up as a failing check. Retarget before a runtime-specific API is needed, rather than relying on roll-forward.
- `dotnet pack` packages the whole publish folder, so CI asserts the package surface: the `EventExport.dll` entry point, `PACKAGE.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, and no other application's `.deps.json`, `.runtimeconfig.json`, or `.exe`.
- A NuGet .NET tool is framework-dependent and installs a command launcher. A standalone, self-contained `.exe` would require a separately built and validated RID-specific artifact; it is not a reason to commit generated executables or change the current NuGet package contract.
- The canonical repository remains private. The public source mirror, `https://github.com/jagilber-org/event-export`, receives separately reviewed, history-free copies as pull requests; local preparation does not authorize delivery. See [release prerequisites](../CONTRIBUTING.md#public-release-prerequisites).
