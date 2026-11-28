# EventExport

`EventExport` is an offline .NET command-line tool for bounded, read-only projection of EventPipe `.nettrace` files, ETW `.etl` files, and Windows Event Log `.evtx` files. It is designed for cases where stack-oriented reports or profile conversions do not expose the event payload fields needed for diagnosis and correlation.

`EventExport` was previously developed as `NetTraceInspect` in the `nettrace-inspect` repository; `event-export` and `dotnet-event-export` are the current repository and package identities.

> Status: preview. Development happens in a private repository; the public source mirror at <https://github.com/jagilber-org/event-export> receives reviewed, history-free snapshots, so its commits record publications rather than day-to-day development. There is no nuget.org package yet. The tool is not a customer-supported collector or a Microsoft product.

| Input | Supported platforms | Reader |
| --- | --- | --- |
| `.nettrace` | Windows, Linux, macOS | EventPipe |
| `.etl` | Windows | ETW file reader |
| `.evtx` | Windows | Windows Event Log API |

The installed tool needs a .NET 8 or later runtime. It targets `net8.0` with `RollForward=Major`, so it uses .NET 8 when installed and otherwise the lowest newer major runtime (for example .NET 10). .NET 8 support ends on 2026-11-10. The full test suite passes on .NET 8 and on .NET 10 (`DOTNET_ROLL_FORWARD=LatestMajor`). Installing with `dotnet tool` requires a .NET SDK; building from source requires the .NET 10 SDK described in [CONTRIBUTING.md](CONTRIBUTING.md). No elevated access is needed solely to run the tool, but reading a particular file still depends on its permissions.

Verification scope: CI always runs on x64 Linux. The macOS EventPipe and Windows ETL/EVTX jobs are defined but run only when the repository variable `ENABLE_HOSTED_CI` is `true`, so Windows-only inputs are verified by local Windows runs unless that variable is set. The package includes x86, x64, and ARM64 Windows native components from TraceEvent. Recorded runs and measurements are x64 only; ARM64 has not been verified.

## Capabilities

- Filters by provider name, event name, scanned-event sequence, relative time, message/content, and exact decoded payload fields.
- Emits human-readable text, JSON Lines, CSV, event and payload summaries, payload-field rows, or trace-specific module and frame tables. Output is a selective projection, not a lossless replacement for the input file.
- Preserves trace template IDs separately from decoded application payload IDs.
- Streams one ETW file directly with `ETWTraceEventSource`; it does not materialize an ETLX or resolve symbols.
- Reads offline EVTX files on Windows using the Windows Event Log API; no live log collection is performed.
- Opens traces read-only and does not attach to processes or collect new telemetry.
- Bounds emitted records, aggregate UTF-8 output bytes, normalized depth, collections, strings, property names, and byte arrays.
- Stages file output to a sibling temporary file and publishes only after successful parsing.

## Install

There is no nuget.org package yet. Install from a feed that hosts `dotnet-event-export`, or from a folder containing a `.nupkg` you built or received (the CI `event-export-package` artifact, or `artifacts/` after [building from source](#build-the-package-from-source)). In the commands below, `<source>` is that feed URL or folder path. Once a package is on nuget.org, drop `--add-source`.

| Scope | Install | Run |
| --- | --- | --- |
| Global (per user, on `PATH`) | `dotnet tool install --global dotnet-event-export --add-source <source>` | `dotnet event-export …` or `dotnet-event-export …` |
| Local (per repository, pinned in a tool manifest) | `dotnet new tool-manifest` (once), then `dotnet tool install dotnet-event-export --add-source <source>` | `dotnet event-export …` or `dotnet tool run dotnet-event-export …` from that directory tree |
| Isolated folder | `dotnet tool install --tool-path <dir> dotnet-event-export --add-source <source>` | `<dir>/dotnet-event-export …` only; `dotnet event-export` does not find it |

Add `--version <x.y.z>` to install an exact version. After a local install, commit the manifest. .NET 10 SDKs create `dotnet-tools.json` in the current directory, and earlier SDKs create `.config/dotnet-tools.json`. Other clones then run `dotnet tool restore` to get the pinned version.

### Update and uninstall

Use the same scope flag you installed with:

```powershell
dotnet tool update --global dotnet-event-export --add-source <source>
dotnet tool uninstall --global dotnet-event-export
dotnet tool list --global
```

Omit `--global` for a local manifest, or replace it with `--tool-path <dir>` for an isolated folder. `dotnet tool update` cannot change a package ID: if the retired `NetTraceInspect.Tool` package is still installed, run `dotnet tool uninstall --global NetTraceInspect.Tool` to remove its old command.

### Check the installation

```powershell
dotnet event-export --version
dotnet event-export --help
```

`--version` prints the package version. The `Capabilities:` line in `--help` is the stable way to check for a feature; see [Capability tokens](#capability-tokens).

If the command is not found or will not start, see [Troubleshooting](#troubleshooting).

### Build the package from source

The package command is `dotnet-event-export`. Build the `.slnx` solution with a .NET 10 SDK, then install the result into an isolated folder:

```powershell
dotnet restore --locked-mode
dotnet build --configuration Release --no-restore
dotnet pack src/EventExport/EventExport.csproj --configuration Release --no-build
$version = dotnet msbuild src/EventExport/EventExport.csproj -getProperty:Version
dotnet tool install --tool-path .tool --add-source artifacts dotnet-event-export --version $version
./.tool/dotnet-event-export --help
```

`dotnet pack` packages everything in the project's publish folder, including stale files left by an older build. Build from a clean clone, or delete `src/EventExport/bin` and `src/EventExport/obj` first. See [CONTRIBUTING.md](CONTRIBUTING.md) for the full development and test workflow.

## Usage

```text
dotnet event-export <trace.nettrace|trace.etl|log.evtx> [options]
```

Common examples:

```powershell
dotnet event-export trace.nettrace --format summary --top 100

dotnet event-export trace.nettrace --provider Microsoft-Extensions-Logging --event FormattedMessage --format jsonl --output events.jsonl

dotnet event-export trace.nettrace --contains RequestBodyMinimumDataRateNotSatisfied --format jsonl

dotnet event-export trace.nettrace --provider Microsoft-Extensions-Logging --event FormattedMessage --payload LoggerName=Microsoft.AspNetCore.Server.Kestrel.BadRequests --payload EventId=27 --format jsonl

dotnet event-export Security.evtx --event EventId/4624 --format jsonl --output logons.jsonl

dotnet event-export trace.etl --provider My-EventSource --event Request --format summary

dotnet event-export trace.etl --provider My-EventSource --format jsonl --output events.jsonl
```

All supplied filters are combined with AND. Provider, event, and `--contains` filters are case-insensitive substring matches. `--payload name=value` matches a field name case-insensitively and requires the field's whole value, converted to invariant-culture text, to equal `value` case-insensitively. `--payload Level=error` matches `Error` but not `ErrorDetail`. Repeating `--payload` requires every named field to match. Time and sequence boundaries are inclusive. Time uses milliseconds relative to the beginning of the trace. Sequence is 1-based and counts every scanned event before other filters are applied, so a sequence window remains stable when other filters change.

### Command-line syntax

- The input file is the single positional argument, and options may come before or after it. The input type is chosen from the extension (`.nettrace`, `.etl`, `.evtx`, case-insensitive), not the file content. Standard input is not supported.
- Each option takes its value as the next argument: `--format jsonl` works, `--format=jsonl` is rejected as an unknown option.
- A value cannot begin with `-`, and there is no `--` separator, so `--contains -foo` and input paths starting with `-` are rejected. Use `./-file.etl` for such a path.
- `--help`, `-h`, and `-?` work anywhere on the command line. `--version` must be the only argument; `trace.etl --version` is an argument error.
- Options that do not apply to the selected format are accepted and ignored rather than rejected: `--payload-column` outside `csv`, `--top` outside `summary` and `payload-summary`, and `--no-payload` with `summary`, `payload-summary`, `modules`, and `frames`. With `payload-fields`, `--no-payload` removes every field row and leaves only the header.
- `modules` and `frames` ignore the record filters (`--provider`, `--event`, `--contains`, `--payload`, and the time and sequence windows) but honor `--max-events` as a row limit, plus `--max-output-bytes` and `--output`.

## Options

| Option | Description |
| --- | --- |
| `-f`, `--format <text\|jsonl\|csv\|summary\|modules\|frames\|payload-fields\|payload-summary>` | Select the output format. Default: `text`. `modules` and `frames` do not support EVTX. |
| `--provider <text>` | Match a substring of the provider name. |
| `--event <text>` | Match a substring of the event name. |
| `--contains <text>` | Search provider, event, template ID, formatted message, and normalized payload text. |
| `--payload <name=value>` | Match one decoded payload field's whole value, case-insensitively. Repeatable; all instances must match. |
| `--payload-column <name>` | Promote a decoded payload field to its own `csv` column. Repeatable, up to 64 columns. Ignored by other formats. |
| `--from-ms <number>` | Include events at or after this non-negative relative timestamp. |
| `--to-ms <number>` | Include events at or before this non-negative relative timestamp. |
| `--from-sequence <number>` | Include events at or after this scanned-event sequence. |
| `--to-sequence <number>` | Include events at or before this scanned-event sequence. |
| `--max-events <0..100000>` | Limit emitted event records, or rows for `modules` and `frames`; `0` is unlimited. Default: `200`. |
| `--max-output-bytes <0\|1024..1 GiB>` | Limit aggregate UTF-8 output; `0` is unlimited. Default: 16 MiB. |
| `--top <1..1000>` | Limit rows in `summary` and `payload-summary`. Default: `50`. |
| `-o`, `--output <path>` | Write to a staged file instead of standard output. |
| `--no-payload` | Omit payload objects from emitted records after filtering. |
| `--force` | Permit replacement of the path supplied to `--output`. |
| `--version` | Show the installed tool version. |
| `-h`, `--help` | Show command help. `-?` is also accepted. |

## Output formats

| Format | Content |
| --- | --- |
| `text` | One readable event per line with timing, identity, correlation, message, and optional payload fields. |
| `jsonl` | One JSON object per event, suitable for streaming and line-oriented processing. |
| `csv` | A header followed by one event per row, including `processorNumber` from the event header; the normalized payload is encoded as JSON in the final fixed column, followed by any `--payload-column` promotions. |
| `summary` | Counts grouped by provider and event, ordered by descending count. `--top` limits displayed groups. |
| `modules` | A module interval table built from `Image/Load`, `Image/DCEnd`, and `Image/UnLoad`; one CSV row per loaded image. |
| `frames` | A resolved stack-frame table built from `StackWalk/*`; one CSV row per frame, attributed to its owning module. |
| `payload-fields` | One CSV row per decoded payload field, as `sequence,key,value,numericValue`; a fully dynamic projection that needs no field names up front. |
| `payload-summary` | A payload field-frequency and typing-evidence manifest, as `key,eventCount,matchedEvents,coverage,emptyCount,integerSafe`; `--top` limits rows. |

Summary mode scans and counts every matching event; `--max-events` applies only to record formats. Sequence windows bound filtering, decoding, and output but do not seek within the trace: the parser still reads the full file. Filtering still evaluates decoded payloads when `--no-payload` is set. A completion line containing scanned, matched, emitted, truncated, and canceled status is written to standard error, keeping standard output machine-readable.

### Record fields

`text`, `jsonl`, and `csv` project the same record. **JSON Lines property names are PascalCase; CSV column names are camelCase.** Both are compatibility-sensitive, so use the exact spelling for your format.

| JSON Lines property | CSV column | Type | Meaning |
| --- | --- | --- | --- |
| `Sequence` | `sequence` | integer | 1-based scanned-event sequence; not a Windows Event Log record ID. |
| `TimestampUtc` | `timestampUtc` | string | UTC ISO 8601 round-trip timestamp, such as `2026-10-21T03:08:28.0934346Z`. |
| `RelativeMs` | `relativeMs` | number | Milliseconds from the trace start (EVTX: from the first scanned record). Full precision in JSON Lines; three decimals in CSV and text. |
| `Provider` | `provider` | string | Provider name. |
| `Event` | `event` | string | Event name; `EventId/<id>` for EVTX. |
| `TraceEventId` | `traceEventId` | integer | Trace template ID; the numeric Windows Event ID for EVTX. |
| `Opcode` | `opcode` | string | Opcode name for traces, such as `Info`; numeric text for EVTX. |
| `ProcessId` | `processId` | integer | `-1` when an EVTX record carries none. |
| `ThreadId` | `threadId` | integer | `-1` when an EVTX record carries none. |
| `ProcessorNumber` | `processorNumber` | integer or null | Null in JSON Lines and empty in CSV for EVTX. |
| `ActivityId` | `activityId` | GUID string | JSON Lines always writes it, as `00000000-0000-0000-0000-000000000000` when absent. CSV leaves it empty and `text` omits it when absent. |
| `RelatedActivityId` | `relatedActivityId` | GUID string | Same as `ActivityId`; `text` never shows it. |
| `FormattedMessage` | `formattedMessage` | string or null | Null in JSON Lines and empty in CSV when there is no message. |
| `Payload` | `payloadJson` | object | Decoded, normalized payload. CSV carries it as JSON text. `{}` with `--no-payload`. |

Payload keys keep the provider's own spelling, such as `StatusCode` or the EVTX `recordId`, in both formats. In JSON Lines, an EVTX record ID is therefore at `Payload.recordId`.

### Encoding and file format

- `--output` files are UTF-8 without a byte-order mark. Standard output uses the encoding .NET selects for the console (on Windows, the active console code page). For non-ASCII data on Windows, prefer `--output` over shell redirection.
- Lines end with the platform newline: CRLF on Windows, LF on Linux and macOS.
- CSV is comma-separated with a header row. A field containing a comma, double quote, CR, or LF is wrapped in double quotes, with embedded quotes doubled (RFC 4180 style). Formatted messages can contain line breaks inside a quoted field, so use a CSV reader that supports multi-line fields. The `text` format replaces message line breaks with spaces.
- JSON uses default `System.Text.Json` escaping: non-ASCII and HTML-sensitive characters (`<`, `>`, `&`, `'`, `+`, and backtick) are written as `\uXXXX` escapes. For example, EVTX `eventXml` begins `<Event xmlns='…`. The output is valid JSON and decodes back to the original characters. However, a raw text search for `<Event` does not match it; decode the JSON first.

### Output examples

Two `My-EventSource/Request` events from a generated `.nettrace`. The completion line on standard error is omitted.

`--format text`:

```text
[10.435 ms] My-EventSource/Request TraceEventID=1 PID=23420 TID=51648 Payload={"Path":"/health","StatusCode":200}
[10.438 ms] My-EventSource/Request TraceEventID=1 PID=23420 TID=51648 Payload={"Path":"/orders?id=7,8","StatusCode":503}
```

`--format jsonl`:

```json
{"Sequence":1,"TimestampUtc":"2026-10-21T03:08:28.0934346Z","RelativeMs":10.4346,"Provider":"My-EventSource","Event":"Request","TraceEventId":1,"Opcode":"Info","ProcessId":23420,"ThreadId":51648,"ProcessorNumber":0,"ActivityId":"00000000-0000-0000-0000-000000000000","RelatedActivityId":"00000000-0000-0000-0000-000000000000","FormattedMessage":null,"Payload":{"Path":"/health","StatusCode":200}}
{"Sequence":2,"TimestampUtc":"2026-10-21T03:08:28.0934382Z","RelativeMs":10.4382,"Provider":"My-EventSource","Event":"Request","TraceEventId":1,"Opcode":"Info","ProcessId":23420,"ThreadId":51648,"ProcessorNumber":0,"ActivityId":"00000000-0000-0000-0000-000000000000","RelatedActivityId":"00000000-0000-0000-0000-000000000000","FormattedMessage":null,"Payload":{"Path":"/orders?id=7,8","StatusCode":503}}
```

`--format csv`:

```text
sequence,timestampUtc,relativeMs,provider,event,traceEventId,opcode,processId,threadId,processorNumber,activityId,relatedActivityId,formattedMessage,payloadJson
1,2026-10-21T03:08:28.0934346Z,10.435,My-EventSource,Request,1,Info,23420,51648,0,,,,"{""Path"":""/health"",""StatusCode"":200}"
2,2026-10-21T03:08:28.0934382Z,10.438,My-EventSource,Request,1,Info,23420,51648,0,,,,"{""Path"":""/orders?id=7,8"",""StatusCode"":503}"
```

### Completion diagnostics

For the `text`, `jsonl`, `csv`, `summary`, `payload-fields`, and `payload-summary` formats, the completion line is a versioned consumer contract (version 1). It is written to standard error once per scan, including canceled scans, and always matches exactly:

```text
^Scanned=(\d+) Matched=(\d+) Emitted=(\d+) Truncated=(True|False) Canceled=(True|False) EventsLost=(\d+)$
```

No fields are ever appended to it; changing its shape would be a breaking change.

`modules` and `frames` do **not** write a `Scanned=` line. Their stderr summaries are informational, are not covered by contract version 1, and may change:

```text
modules:            Modules=<n> Emitted=<n> Truncated=<bool> Canceled=<bool> EventsLost=<n>
frames:             Modules=<n> Stacks=<n> Frames=<n> Resolved=<n> Emitted=<n> Truncated=<bool> Canceled=False EventsLost=<n>
frames (canceled):  Stacks=<n> Frames=<n> Resolved=<n> Emitted=<n> Truncated=True Canceled=True EventsLost=<n>
```

For these formats, use the exit code to detect success and cancellation rather than parsing standard error. Input-specific counters are written on their own lines immediately after it, each starting with a fixed prefix, so a consumer that only matches lines beginning with `Scanned=` is unaffected. Currently the only such line is written for EVTX input:

```text
EvtxDiagnostics: MessagesUnrendered=<count>
```

`MessagesUnrendered` counts **matched** records (after sequence, time, provider, event, `--payload`, and `--contains` filters, so it describes the same set as `Matched`) whose formatted message Windows could not render. It counts all matched records, not only emitted ones, so `--max-events` and output limits do not reduce it. Consumers that persist it should check for the `evtx-system-fields-v1` capability token. Other warnings may follow these lines.

### Windows Event Log (`.evtx`) input

Offline `.evtx` files are read through the Windows Event Log service API on Windows only; `.nettrace` remains cross-platform. The input file is held open read-only, and no events are written to the live logs. The existing `text`, `jsonl`, `csv`, `summary`, `payload-fields`, and `payload-summary` formats, filters, output limits, cancellation, and staged file output apply. `modules` and `frames` are trace-specific and reject EVTX input. The `--help` capability line includes `evtx-input` and `evtx-system-fields-v1` so consumers can check for support.

Builds that both report version 0.8.0 can differ in whether they emit the system fields below, so consumers must check `--help` on the exact installed binary for `evtx-system-fields-v1` rather than relying on the version number.

```powershell
dotnet event-export Security.evtx --event EventId/4624 --format csv --payload-column EventData/TargetUserName --output logons.csv
dotnet event-export Application.evtx --from-sequence 1000 --to-sequence 1999 --format jsonl --output page.jsonl
```

EVTX projection maps the provider to the record's `ProviderName`, the trace event ID (`TraceEventId` in JSON Lines, `traceEventId` in CSV) to the numeric Windows Event ID, and the event name to `EventId/<id>` (for example, `EventId/4624`). See [Record fields](#record-fields) for each format's spelling. `sequence` counts scanned records in oldest-first file order, while `relativeMs` is the recorded UTC timestamp minus the first scanned event's timestamp; Windows Event Log record IDs are not assumed contiguous. The original log record ID is the `recordId` payload field (`Payload.recordId` in JSON Lines, inside `payloadJson` in CSV), not the sequence. The opcode is numeric text. Missing process and thread IDs map to `-1`. The processor number is null in JSON Lines and empty in CSV, because EVTX does not carry the ETW buffer-context CPU number. Activity and related-activity IDs are populated when the record has them; when absent they are all-zero GUIDs in JSON Lines and empty in CSV.

The `payload.eventXml` value contains the event's original rendered XML (including `UserData` and repeated fields), subject to the same 65,536-character per-string normalization limit as other payload strings; a truncated value has an explicit marker. Raw XML longer than 16 Mi characters is rejected rather than silently skipped. Each `<EventData><Data Name="...">value</Data></EventData>` is additionally promoted to a string field named `EventData/<name>`. Unnamed fields use `EventData/Data1`, `EventData/Data2`, etc., by position; duplicate names receive `#2`, `#3`, etc. `recordId`, `channel`, and `machineName` are also exposed in the payload. `UserData` remains in `eventXml` rather than being flattened. EventData values are strings because event schemas vary by provider; unlike typed ETW payloads, `payload-summary` cannot infer numeric safety from EVTX XML text.

EVTX system fields come from the event record rather than reparsing XML: `level`, `task`, `version`, and `qualifiers` are nullable numbers; `keywords` is the nullable 64-bit mask as fixed-width uppercase hex text (for example `0x8000000000000000` or `0x0000000000000000`), numerically equal to the XML `<Keywords>` value for every mask, including those with bit 63 set; `levelDisplayName`, `taskDisplayName`, `opcodeDisplayName`, `providerId` (GUID), and `userId` (SID) are nullable strings; `keywordsDisplayNames` is a nullable array of strings. Display names can be null when provider resources are unavailable. Strings and keyword collections use the existing normalization limits. These fields are present in JSONL payloads and CSV `payloadJson`; scalar fields can be promoted with `--payload-column level`, for example.

Formatted messages require provider resources installed on the reading machine. If Windows cannot render a message, the event is still emitted with a null message and its XML intact (subject to the per-string limit); the `EvtxDiagnostics: MessagesUnrendered=<count>` line described in [Completion diagnostics](#completion-diagnostics) reports how many matched records were affected, and a warning follows when the count is nonzero. Malformed records or unreadable files fail the conversion and do not publish staged file output. A bounded conversion still scans all records (there is no index seek). An individual event containing more than 16 Mi characters of XML is rejected; raising the aggregate output limit does not bypass this per-record safety limit.

### Promoted payload columns

Querying a payload field out of the `payloadJson` column costs a JSON parse per row, which dominates scans over large captures. `--payload-column` promotes a named field to a real CSV column so downstream tools can index it directly.

```pwsh
dotnet event-export capture.etl --event SystemConfig/Services --format csv --payload-column ServiceName --payload-column DisplayName --payload-column ProcessName --payload-column ProcessId
```

Promoted columns are appended after `payloadJson`, in the order supplied, and are named `payload_<name>`. The prefix is required: a promoted `ProcessId` would otherwise collide with the fixed `processId` column and make any case-insensitive CSV reader reject the file.

- Field names are matched case-insensitively against the decoded payload.
- A field absent from an event produces an empty cell rather than an error, so one command can promote fields that only some event types carry.
- Values use the same normalization as `payloadJson`, so wide integers keep their fixed-width hex form and numbers use invariant culture.
- `payloadJson` is still emitted, so promotion adds columns without removing information.

The `Image/*` and `StackWalk/*` fields are already promoted by the dedicated `modules` and `frames` formats, which also resolve addresses; use those instead of promoting the raw fields.

### Discovering which fields to promote

`--payload-column` requires knowing field names in advance, and payload schemas differ per provider, so a list chosen for one capture is usually wrong for the next. `payload-summary` answers that from the data:

```pwsh
dotnet event-export capture.etl --format payload-summary --top 20
```

```text
key,eventCount,matchedEvents,coverage,emptyCount,integerSafe
ReturnCode,12084,12180,0.992118,0,1
TargetProcessId,12084,12180,0.992118,0,1
DesiredAccess,12082,12180,0.991954,0,1
FileNameBuffer,95,12180,0.007800,0,0
```

Counting is free because the payload is already decoded, so the manifest costs one pass and produces a few hundred bytes. Feed the high-coverage keys into `--payload-column`.

Column meanings:

| Column | Meaning |
| --- | --- |
| `eventCount` | Matched events **containing** the key. A key counts at most once per event, so `coverage` is a true fraction. |
| `matchedEvents` | Total matched events; identical on every row. |
| `coverage` | `eventCount / matchedEvents`, six decimals, invariant culture. |
| `emptyCount` | Matched events where the key is **present but empty**, meaning a null value or a zero-length string. |
| `integerSafe` | `1` only when at least one value was populated and **every** populated value is an integral type within the safe domain. |

`coverage` reports how often a field is *absent*; `emptyCount` reports how often it is *present and empty*. Both land as `NULL` in a promoted column, so a field can have full coverage and still be mostly null. On `SystemConfig/Services`, `ProcessName` has coverage `1.000000` and `emptyCount` 140 of 246.

`integerSafe` answers whether a promoted column can be `INTEGER` rather than `TEXT`. The safe domain is the inclusive range ±9,007,199,254,740,991 (2^53 − 1), matching the wide-integer encoding above. It is `0` for reals, booleans, strings, structured values, and any integer outside that range — including values that already normalized to `0x` hex text. An always-empty field reports `0`, because absence of evidence is not evidence of safety.

Ordering is deterministic: `eventCount` descending, then `key` ordinal ascending, so repeated runs over the same input produce the same ordered list.

`--max-events` does not apply, exactly as with `summary`; every matched event is counted. `--top` defaults to `50`, so set it explicitly when a capture carries many distinct keys.

### Field-level projection

`payload-fields` emits every field of every event without naming any of them:

```text
sequence,key,value,numericValue
1,EventVersion,0,0
1,PartitionId,,
```

`value` carries the same normalized text a promoted column would, so the two can never disagree. `numericValue` is populated only when the value is safely comparable as a number, and is empty for text, booleans, structured values, and wide integers that normalized to hex, so range predicates never match a truncated number.

This scales with field count, not event count, and the multiplier is workload-dependent. Two measured captures:

| Capture | Events | Field rows | Fields/event | Output |
| --- | --- | --- | --- | --- |
| Kernel audit API calls | 12,180 | 37,274 | 3.06 | 2.4 MiB |
| CPU/stack stress | 20,235,881 | 386,835,779 | 19.1 | 10.92 GiB |

The second is dominated by `StackWalk` events, which emit every frame as a separately numbered `Stack1`…`StackN` field; that capture has 28,274 distinct payload keys. Prefer `--format frames` for stack data, which resolves frames to owning modules, and reach for `payload-fields` on filtered or smaller captures.

### Module intervals

`--format modules` ignores the record filters and projects every image mapping observed in the trace. `--max-events` still limits rows, and its default of 200 truncates most kernel captures, so pass `--max-events 0` for the complete table. Columns are `processId`, `imageBase`, `imageEnd`, `imageSize`, `fileName`, `source`, `loadRelativeMs`, `unloadRelativeMs`, `checksum`, and `timeDateStamp`.

- Kernel modules are recorded with process `0` and are addressable from every process; user-mode modules are only meaningful within their own process.
- `imageBase` and `imageEnd` are fixed-width hex so text comparison preserves numeric ordering, which keeps range matching valid for kernel addresses above 2^63.
- `imageEnd` is exclusive.
- `source` is `load` or `rundown`. A rundown row describes an image already mapped before the retained window, so it has no `loadRelativeMs`; treat it as loaded since before the trace rather than at time zero.
- An address range can be reused by a later load, so a lookup must be constrained by the frame's own timestamp against `[loadRelativeMs, unloadRelativeMs)`. A 1.92 GiB kernel capture produced 35,014 intervals of which 3,194 process and base pairs were reused.
- The same image loads at different bases across processes and boots, so never key on base alone.

### Resolved stack frames

`--format frames` attributes every stack frame to its owning module and emits one CSV row per frame. Like `modules`, it ignores the record filters, and `--max-events` (default 200) limits emitted frame rows, so use `--max-events 0` for every frame. Columns are `stackKey`, `stackProcess`, `stackThread`, `relativeMs`, `frameIndex`, `address`, `moduleName`, and `offset`.

- `stackKey` is the raw `EventTimeStamp` payload value, which identifies the event the stack belongs to.
- `frameIndex` preserves call order within the stack.
- `moduleName` and `offset` are empty when a frame resolves to no mapped module. Unresolved frames are retained rather than dropped.
- `offset` is the distance from the module base, which is enough to symbolize a specific frame later by hand.
- Resolution is module-level only. Symbol and function names are not resolved, and no PDB or symbol server is consulted.
- The trace is read twice: rundown records arrive at the end of a capture, so the module map is not complete until the whole file has been read.
- Module lookup is scoped by the stack event's own trace-relative timestamp. The payload `EventTimeStamp` is a raw QPC value rather than trace-relative milliseconds, and a stack is emitted at effectively the same time as the event it describes.

On a 1.92 GiB kernel capture this resolved 120,696,860 of 121,075,395 frames, or 99.69%, against 35,014 module intervals.

## ETW behavior and limitations

- ETW `.etl` and Windows Event Log `.evtx` inputs require Windows. EventPipe `.nettrace` input remains cross-platform.
- Every existing filter and output option is supported for ETW input. Exact `--payload name=value` matching was verified against manifest-based EventSource events.
- Payload names and decoded values depend on schemas or manifests available in the capture. Classic, WPP, or otherwise undecoded events may expose different or unavailable fields; an absent field does not match `--payload`.
- The exact file supplied is opened in `FileOnly` mode. Companion files such as kernel, CLR rundown, or user ETLs are not merged implicitly.
- Symbol/function lookup, ETLX conversion, and grouped query execution are not implemented. `frames` projects decoded `StackWalk/*` records and attributes individual addresses to observed module intervals; it does not reconstruct call stacks from unrelated records or consult PDBs or symbol servers.
- ETW metadata events, including EventSource manifests, are normal trace records and can appear unless excluded with provider/event filters.
- The completion diagnostic includes `EventsLost`. A nonzero value also emits a warning because counts and rows may be incomplete.

### Recorded large-file measurements

On 2026-09-16, the synthetic memory probe parsed a 2.0753173828125 GiB ETL containing 34,000 matching events on Windows 11 Pro N x64 with .NET SDK 10.0.401. The run completed successfully in 14.4877537 seconds with a measured peak working set of 24.51953125 MiB and `EventsLost=0`.

The same environment parsed a 10.00982666015625 GiB ETL containing 164,000 matching events in 80.1174407 seconds with a measured peak working set of 14.89453125 MiB and `EventsLost=0`.

Reproduce the measurement after a Release build:

    dotnet run --project tests/performance/EtlMemoryProbe/EtlMemoryProbe.csproj --configuration Release --no-build -- src/EventExport/bin/Release/net8.0/EventExport.dll 10

The probe generates synthetic data under the system temporary directory and deletes it after the run. These measurements demonstrate bounded behavior for those captures and that environment; they are not general memory or throughput guarantees for every provider payload shape.

## Repository layout

- [Architecture and compatibility](docs/architecture.md) documents the processing boundaries and consumer contract.
- `src/EventExport/` contains the command-line application and package definition.
- `tests/EventExport.Tests/` contains unit tests for option parsing and bounded normalization, cross-platform generated EventPipe coverage, and Windows-only synthetic ETL and local-log-export EVTX integration tests.
- `tests/performance/EtlMemoryProbe/` contains the reproducible multi-gigabyte ETL memory probe.
- `artifacts/` receives local package output and is not committed.
- `.github/workflows/dotnet.yml` always runs, on Linux: the tests on .NET 8, the tests again on the latest installed major runtime, the package-contents check, and the installed-package smoke test. Its macOS EventPipe and Windows ETL/EVTX integration jobs run only when the repository variable `ENABLE_HOSTED_CI` is `true`; they are disabled by default.
- `src/EventExport/PACKAGE.md` is the package README shown in feeds. `THIRD-PARTY-NOTICES.md` lists the redistributed components.

## Safety and data handling

- The selected trace is scanned to completion unless canceled; record output is bounded independently by default, and either aggregate count/byte bound can be removed explicitly with its `0` sentinel for streaming ingestion.
- The default event-record limit is 200. Values from 1 through 100,000 set an explicit count limit; `--max-events 0` removes the count limit for streaming ingestion. The independent output-byte and payload-normalization limits still apply.
- The default aggregate output limit is 16 MiB. Positive values range from 1 KiB through 1 GiB; `--max-output-bytes 0` removes the aggregate byte limit for streaming ingestion. The destination filesystem and downstream ingester remain the practical capacity limits.
- Payload normalization is limited to depth 8, 1,024 output items per collection, 4,096 bytes per byte array, and 65,536 characters per string or property name.
- Integral payload values outside the IEEE-754 safe range (magnitude above 2^53-1) are emitted as JSON strings rather than numbers, because most JSON readers decode numbers as doubles and would silently lose precision. Non-negative values use fixed-width 16-digit hex with a `0x` prefix, so text comparison preserves numeric ordering across the full unsigned 64-bit range; negative values use decimal text. Values within the safe range keep their numeric type.
- Existing output is not replaced unless `--force` is supplied.
- Failed, canceled, or output-limited file operations do not publish the staged file. Standard output may already contain partial text when canceled.
- Trace payloads can contain sensitive diagnostic metadata. Store output in an access-controlled location and review it before sharing.
- Do not commit customer traces or parsed customer output. Tests use generated or in-memory synthetic data only.

## Exit codes

| Code | Meaning |
| ---: | --- |
| 0 | Completed successfully |
| 2 | Invalid arguments |
| 3 | Parsing or output failure |
| 130 | Canceled by the operator |

- Code 2 covers anything rejected before the scan starts: unknown options, missing or out-of-range values, a missing input file, an unsupported extension, an existing `--output` without `--force`, and `modules` or `frames` with EVTX input. Standard error gets `Argument error: <reason>` followed by `Run with --help for usage.`
- Code 3 covers failures while reading or writing. That includes `.etl` or `.evtx` input on Linux or macOS, which is rejected with `PlatformNotSupportedException` when the reader is opened, so it is exit 3, not 2. Standard error gets `Failed:` followed by the full exception, including its stack trace.
- Code 0 does not guarantee completeness. When the trace reports lost events, the run still exits 0, `EventsLost` is nonzero, and a warning follows the completion line. Output limits also exit 0 with `Truncated=True`. Automation that needs complete data must check both fields.

## Capability tokens

`--help` prints one `Capabilities:` line of comma-separated tokens. Removing or redefining a token is a breaking change. Check for a token, not a version number, before relying on a feature, because two builds that report the same version can differ (see [Windows Event Log input](#windows-event-log-evtx-input)).

| Token | Feature |
| --- | --- |
| `etl-input` | ETW `.etl` input on Windows |
| `payload-column` | `--payload-column` CSV promotion |
| `payload-fields` | `--format payload-fields` |
| `payload-summary-v2` | `--format payload-summary` with `emptyCount` and `integerSafe` columns |
| `modules` | `--format modules` |
| `frames` | `--format frames` |
| `processor-number` | CSV `processorNumber` column |
| `evtx-input` | Windows Event Log `.evtx` input |
| `evtx-system-fields-v1` | EVTX system metadata payload fields and the `EvtxDiagnostics:` line |

```powershell
(dotnet event-export --help | Select-String '^Capabilities:').Line -split ', ' -contains 'evtx-input'
```

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `dotnet event-export` is not found after a global install | The global tools folder is not on `PATH`. Add `%USERPROFILE%\.dotnet\tools` (Windows) or `$HOME/.dotnet/tools` (Linux and macOS), then open a new shell. A `--tool-path` install is never on `PATH`, so run `<dir>/dotnet-event-export`. |
| `You must install or update .NET to run this application` | No .NET 8 or later runtime is installed, or (on Linux and macOS) the launcher cannot find it. Install a current .NET runtime. If the runtime is in a non-default location, set `DOTNET_ROOT` to that directory. |
| `ETW .etl input requires Windows.` or `EVTX .evtx input requires Windows.` (exit 3) | Only `.nettrace` is cross-platform. Run on Windows, or export the data on Windows first. |
| `Access to the path … is denied` or a sharing violation (exit 3) | The input is unreadable or is held open with write access by another process. The tool needs read access and opens the input with read sharing only. Copy an active log first, for example `wevtutil epl Security C:\temp\Security.evtx` from an elevated shell, then read the copy. |
| `Argument error: The output file already exists. Use --force to replace it.` (exit 2) | `--output` points at an existing file. Choose a new path, or pass `--force` to replace it. |
| Output stops early and `Truncated=True` | The default `--max-events 200` or `--max-output-bytes` 16 MiB was reached. Raise them, or pass `0` to remove the limit for streaming ingestion. |
| `EvtxDiagnostics: MessagesUnrendered=<n>` is large | The provider's message resources are not installed on the reading machine, which is common for logs exported from another machine. Records are still emitted, with a null message and the full `eventXml`. Read the log on a machine that has the provider installed, or work from `eventXml` and the `EventData/*` fields. |
| `Warning: the trace reports <n> lost events` | The capture session dropped events, so counts and rows may be incomplete. Recapture with larger buffers or fewer providers; this tool cannot recover them. |
| `--payload` matches nothing | Field names come from the provider's manifest or schema. Run `--format payload-summary` to see the actual keys, then filter on one of them. The comparison is on the whole value, so `--payload Path=/health` does not match `/health/live`. |
| A raw text search of JSON Lines finds nothing | JSON escapes `<`, `>`, `&`, `'`, `+`, and non-ASCII characters as `\uXXXX`. Decode the JSON before searching, or use `--contains`, which matches decoded payload text. Builds before the `--contains` escaping fix could not match these characters inside payloads. |

## Repository governance

This repository contains an allowlisted product snapshot with fresh Git history. The original development repository's template-managed files and private history were not copied. The private canonical repository subsequently adopted selected security hooks and local-only mirror preparation from a versioned template; those internal files are excluded from public mirror copies. The public source mirror is <https://github.com/jagilber-org/event-export>; each update arrives there as one reviewed pull request holding a complete snapshot. Changes should use topic branches and pull requests. The private development history must never be pushed to a public mirror.

See `CONTRIBUTING.md` for the development workflow and required validation.

## License

MIT. See `LICENSE`.
