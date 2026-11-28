# dotnet-event-export

Offline, read-only, output-bounded export of decoded events from EventPipe `.nettrace`, ETW `.etl`, and Windows Event Log `.evtx` files. It filters by provider, event, time, sequence, text, and decoded payload fields, and writes text, JSON Lines, CSV, summaries, payload-field projections, or trace module and frame tables.

It reads existing files only. It does not attach to processes, collect telemetry, resolve symbols, or convert traces losslessly.

> Preview. This package is not a Microsoft product or a supported collector.

## Requirements

- .NET 8 or later runtime. The tool rolls forward to the newest installed major runtime when .NET 8 is absent.
- `.nettrace`: Windows, Linux, or macOS. `.etl` and `.evtx`: Windows only.

## Install

```powershell
dotnet tool install --global dotnet-event-export
dotnet event-export --help
```

Use `--add-source <feed-or-folder>` if the package comes from a private feed or a local folder. To install for a single repository instead, run `dotnet new tool-manifest` once, then `dotnet tool install dotnet-event-export`. To upgrade or remove it, run `dotnet tool update` or `dotnet tool uninstall` with the same scope (`--global` or local).

## Quick start

```powershell
dotnet event-export trace.nettrace --format summary --top 100
dotnet event-export trace.nettrace --provider Microsoft-Extensions-Logging --format jsonl --output events.jsonl
dotnet event-export capture.etl --format payload-summary --top 20
dotnet event-export Security.evtx --event EventId/4624 --format csv --payload-column EventData/TargetUserName --output logons.csv
```

Records go to standard output or `--output`. A completion line (`Scanned=… Matched=… Emitted=… Truncated=… Canceled=… EventsLost=…`) and any warnings go to standard error. Exit codes: `0` completed, `2` invalid arguments, `3` parsing or output failure, `130` canceled.

`--help` prints a `Capabilities:` line of stable feature tokens. Check that line, not the version number, before relying on a feature.

## Documentation

Full option reference, output schemas, the completion-line contract, limits, and troubleshooting: <https://github.com/jagilber-org/event-export#readme>

Release notes: <https://github.com/jagilber-org/event-export/blob/main/CHANGELOG.md>

Trace and log files can contain sensitive process, application, or user data. Keep exported output in access-controlled storage and review it before sharing.
