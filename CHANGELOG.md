# Changelog

All notable changes to EventExport are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses semantic versioning.

## [Unreleased]

### Added

- Normalized nullable EVTX system metadata (`level`, `levelDisplayName`, `task`, `taskDisplayName`, `keywords`, `keywordsDisplayNames`, `version`, `providerId`, `qualifiers`, `userId`, `opcodeDisplayName`) in JSONL/CSV payloads, scalar CSV promotion, and the `evtx-system-fields-v1` capability token. `keywords` is always fixed-width hex text such as `0x8000000000000000`. Two binaries that both report 0.8.0 can differ in whether they emit these fields, which is why consumers must preflight on the capability token rather than the version.
- EVTX input writes a separate `EvtxDiagnostics: MessagesUnrendered=<count>` line to standard error after the completion line, counting matched records whose message could not be rendered.
- Documented the completion line (`Scanned=… Matched=… Emitted=… Truncated=… Canceled=… EventsLost=…`) as versioned consumer contract version 1 with an exact anchored pattern. Its format is unchanged; input-specific diagnostics are never appended to it.
- Added the conventional root `--version` option used by other .NET diagnostic tools.
- Added conventional `-f`/`--format` and `-o`/`--output` aliases for parity with other .NET diagnostic tools.
- Pinned local builds to stable .NET 10 SDK feature bands so an installed preview SDK cannot silently become the build SDK.
- Added a macOS EventPipe integration lane and exact installed-package version smoke check.
- Generated EventPipe end-to-end coverage for the cross-platform input path and all record projections; synthetic Windows ETL coverage for module intervals and resolved/unresolved stack frames.
- CI always collects test coverage on Linux. The macOS EventPipe lane and Windows ETL/EVTX lane, including the Windows line/branch regression floors, are defined but disabled by default unless `ENABLE_HOSTED_CI=true`.
- CI installs SDK 10 alongside SDK 8 so the `.slnx` solution can be restored and built while tests continue targeting .NET 8.
- CI reruns the test suite and the installed-command smoke test with `DOTNET_ROLL_FORWARD=LatestMajor`, and asserts the package contents: the entry point, `rollForward`, `PACKAGE.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, and no stale application entry files.
- Package metadata: a user-focused `PACKAGE.md` package README with absolute links (the repository README's relative links do not resolve in a feed), `PackageProjectUrl`, `PackageReleaseNotes`, `Copyright`, and packed `LICENSE` and `THIRD-PARTY-NOTICES.md`.
- `--help` lists `-?`, the exit codes, the separate-value option syntax, and the stdout/stderr split; `--payload-column` is marked csv-only.
- Documentation: install, update, and uninstall for global, local-manifest, and isolated installs; command-line syntax rules; a JSON Lines/CSV record field reference with real output examples; encoding, newline, CSV quoting, and JSON escaping rules; a capability-token reference; exit-code edge cases; troubleshooting; and a release checklist.

### Changed

- A public source mirror is now sanctioned: `https://github.com/jagilber-org/event-export`. `.publish-config.json` lists it, delivery is by pull request only, and direct publishing stays disabled. Package metadata and the package README point at the mirror; the README, `SECURITY.md`, and `CONTRIBUTING.md` no longer describe the project as an internal preview with no mirror. There is still no nuget.org package.
- The Linux CI job selects its runner from repository visibility: the self-hosted container runner in the private repository, `ubuntu-latest` in a public one. A public repository can therefore never select a self-hosted runner.
- Moved the coverage-floor helper from `scripts/Assert-Coverage.ps1` to `eng/Assert-Coverage.ps1`. `scripts/` is stripped from mirror copies, so the retained workflow's Windows job called a file the mirror did not have. The 85% line and 73% branch floors are unchanged.
- The tool sets `RollForward=Major`, so it runs on the next installed major runtime (for example .NET 10) when .NET 8 is absent. .NET 8 support ends 2026-11-10. The full test suite passes on .NET 8.0.32 and .NET 10.0.9.

- The EVTX unrendered-message warning is now written after the completion line and counts matched records, the same set as `Matched`, rather than records that passed only the basic filters.
- Renamed the product-owning implementation class and internal solution, project, assembly, and directory identities from `NetTraceInspect` to `EventExport`.

### Fixed

- The EVTX integration test compared only the first physical line of a CSV record, so it failed whenever the sampled Application-log event had a multi-line rendered message (CSV keeps the line breaks inside one quoted field). It now compares the end of the single-record file. Found by the first Windows CI run on the public mirror; the product output was correct.
- `--contains` now matches `<`, `>`, `&`, `'`, `+`, backtick, and non-ASCII characters inside payload values. It previously searched the default-escaped JSON (`<…`), so on a 17,821-record Application log `--contains '<Event'` matched 0 records even though every `eventXml` contains it. Emitted JSON escaping is unchanged.
- Corrected documentation that disagreed with the tool:
  - JSON Lines property names are PascalCase, not the CSV's camelCase.
  - `--payload` value matching is case-insensitive.
  - Absent activity IDs are all-zero GUIDs in JSON Lines.
  - `modules` and `frames` write `Modules=`/`Stacks=` summaries outside completion-line contract version 1, and `--max-events` (default 200) limits their rows.
  - `.etl`/`.evtx` input off Windows exits 3, not 2.
- Clarified that `frames` performs module-level attribution of decoded stack frames but not symbol lookup or reconstruction of unrelated call stacks.
- Corrected local GitGuardian scanning to use the template's optional-availability `ggshield-pre-push` wrapper and removed a redundant per-push full-repository report that amplified workspace API quota usage. Confirmed GitGuardian findings still fail; mandatory Gitleaks remains fail-closed when GitGuardian is unavailable.
- Adopted the reviewed layered-hook-security-template 1.32.2 delta at an immutable source commit, including constitution 2.10.0, hook-install verification, PII and governance regressions, SARIF upload policy, and current action pins.
- Corrected constitutional compliance metadata: AG-4 now matches its advisory wording and hook, branch-policy contexts match emitted Semgrep and CodeQL checks, and workflow documentation maps current constitution rules accurately.
- Added constitution 2.11.0 EventExport-prefixed EE-SD source-design rules covering file classification, cohesion, dependency direction, resilient boundaries, agent-readable architecture, contract locality, and behavior-preserving refactoring without colliding with canonical template rule IDs.
- Adopted layered-hook-security-template 1.56.0 and canonical constitution 2.17.0, retaining EventExport guidance as a warning-level local 2.18.0 extension and adding executable structure, source-design, credential, agent-scope, scan-coverage, and governance gates.

## [0.8.0] - 2026-09-24

### Added

- Windows-only offline `.evtx` input through the Windows Event Log reader, with the existing bounded record and aggregate outputs. The `evtx-input` capability token advertises support; CSV leaves `processorNumber` empty for EVTX. The event XML and flattened `EventData` are available as normalized payload fields.

### Fixed

- The CI package smoke test derives its tool-install version from the project rather than installing the obsolete 0.1.0 package.

### Changed

- Renamed the unpublished internal-preview package from `NetTraceInspect.Tool` to `dotnet-event-export`, with executable `dotnet-event-export` and invocation `dotnet event-export`. Internal users should uninstall the old package to remove its old command; `dotnet tool update` cannot change a package ID. Internal project and directory names remained unchanged in 0.8.0.

## [0.7.0] - 2026-09-24

### Added

- `--from-sequence` and `--to-sequence` select an inclusive range of scanned events for stable paging and representative sampling. Sequence bounds are applied before all other filters and combine with `--max-events`.
- CSV output includes a fixed `processorNumber` column from the event header after `threadId`, and `--help` advertises the stable `processor-number` capability token.

## [0.6.0] - 2026-09-17

### Added

- `--format payload-summary` now emits `emptyCount` and `integerSafe` alongside the frequency columns, so promoted-column typing is evidence-based instead of defensively `TEXT`. `emptyCount` counts matched events where a key is present but empty, meaning a null value or a zero-length string; `coverage` already reported absence, and the two are indistinguishable once promoted, so a field can have full coverage and still be mostly null. `integerSafe` is `1` only when at least one value was populated and every populated value is an integral type within the inclusive range ±9,007,199,254,740,991 (2^53 − 1); it is `0` for reals, booleans, strings, structured values, and integers outside that range, including values already normalized to `0x` hex text. An always-empty field reports `0`, because absence of evidence is not evidence of safety.
- `--help` now prints a `Capabilities:` line of stable tokens, so a consumer can pin a feature contract in a dependency preflight instead of matching option names, which change shape between releases.

## [0.5.0] - 2026-09-17

### Added

- `--format payload-summary` emits a payload field-frequency manifest as `key,eventCount,matchedEvents,coverage`. Counting is free because the payload is already decoded, so the manifest costs one pass and a few hundred bytes, and it answers which fields are worth promoting without knowing any field names up front. `--top` limits rows.
- `--format payload-fields` emits one row per decoded payload field as `sequence,key,value,numericValue`, a fully dynamic projection requiring no field names in advance. `value` is the same normalized text a promoted column produces, so the two can never disagree. `numericValue` is populated only when the value is safely comparable as a number and is empty for text, booleans, structured values, and wide integers that normalized to hex, so range predicates never match a truncated number.

### Fixed

- Aggregate output formats no longer report `Truncated=True` in the completion diagnostic. `summary` and `payload-summary` emit no per-event records, so the previous `matched > emitted` test was always true for them and would fail a consumer configured to reject truncated conversions.

## [0.4.0] - 2026-09-17

### Added

- `--format modules` projects a module interval table from `Image/Load`, `Image/DCEnd`, and `Image/UnLoad` events. Each row carries the owning process, image base and end, size, file name, load and unload bounds, checksum, and build timestamp.
- Kernel modules are recorded with process `0` and resolve from any process; user-mode modules resolve only within their own process. Load and unload bounds are time-scoped so a recycled address range attributes to the interval that was mapped at that moment. Rundown rows are distinguished by a `source` column and carry no load bound, because the module was already loaded before the retained window.
- `--format frames` attributes every `StackWalk/*` frame to its owning module and emits one row per frame with the stack key, frame index, address, module name, and offset from the module base. Unresolved frames are retained with empty module fields. Resolution is module-level only and consults no PDBs or symbol server.
- `--payload-column <name>` promotes a decoded payload field to its own `csv` column so downstream queries can index it instead of parsing `payloadJson` per row. The option is repeatable, accepts up to 64 columns, matches field names case-insensitively, and emits an empty cell when an event does not carry the field.
- Promoted columns are named `payload_<name>`. The prefix prevents a promoted field such as `ProcessId` from colliding with the fixed `processId` column, which would make a case-insensitive CSV reader reject the file.

## [0.3.0] - 2026-09-17

### Fixed

- Integral payload values outside the IEEE-754 safe range are now emitted as JSON strings instead of bare numbers. Kernel-mode addresses previously survived serialization but were silently corrupted by any consumer that decodes JSON numbers as doubles, including SQLite `json_extract` and `JSON.parse`. A `PerfInfo/DPC` routine address of `18446735279437983712` decoded as `18446735279437983744`, which is enough to attribute a stack frame to the wrong module.

### Changed

- Non-negative wide integers use fixed-width 16-digit hex with a `0x` prefix so text comparison preserves numeric ordering across the full unsigned 64-bit range; negative wide integers use decimal text. Values within the safe range are unchanged. This is a payload schema change for downstream consumers.
- Expanded command usage, output semantics, repository layout, and contributor validation documentation.

## [0.2.0] - 2026-09-16

### Added

- Streaming ETW `.etl` input on Windows through `ETWTraceEventSource`, with the existing filters and text, JSON Lines, CSV, and summary outputs.
- Real synthetic-ETL integration coverage for summary output, raw JSON Lines payload filtering, output bounds, atomic file publication, and read-only input behavior.
- A reproducible multi-gigabyte synthetic ETL memory probe and a recorded 2.0753173828125 GiB result.

### Changed

- Completion diagnostics now report source-level lost events and warn when results may be incomplete.
- `--max-events 0` now removes the event-count limit for streaming ingestion while preserving the independent output-byte and payload-normalization limits.
- `--max-output-bytes 0` now removes the aggregate output-byte limit for streaming ingestion while preserving per-payload normalization limits and atomic file publication.
- Large-file validation now includes a 10.00982666015625 GiB ETL parsed in 80.1174407 seconds with 14.89453125 MiB peak working set and no lost events.

## [0.1.0] - 2026-09-16

### Added

- Initial offline EventPipe `.nettrace` parser.
- Text, JSON Lines, CSV, and summary output modes.
- Provider, event, time, content, and exact payload filters.
- Read-only input protection, atomic file publication, cancellation handling, and bounded output/payload normalization.
- Conventional .NET unit tests, package lock files, CI build/test/package smoke checks, Dependabot, and template security hooks.
