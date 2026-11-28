using System.Globalization;
using System.Reflection;

internal enum OutputFormat
{
    Text,
    Jsonl,
    Csv,
    Summary,
    Modules,
    Frames,
    PayloadFields,
    PayloadSummary
}

internal enum TraceInputFormat
{
    EventPipe,
    Etw,
    Evtx
}

internal sealed class Options
{
    private const long DefaultMaxOutputBytes = 16L * 1024 * 1024;

    public required string TracePath { get; init; }
    public TraceInputFormat InputFormat { get; init; }
    public OutputFormat Format { get; init; } = OutputFormat.Text;
    public string? Provider { get; init; }
    public string? Event { get; init; }
    public string? Contains { get; init; }
    public IReadOnlyList<PayloadFilter> PayloadFilters { get; init; } = [];
    public IReadOnlyList<string> PayloadColumns { get; init; } = [];
    public double? FromMs { get; init; }
    public double? ToMs { get; init; }
    public long? FromSequence { get; init; }
    public long? ToSequence { get; init; }
    public int MaxEvents { get; init; } = 200;
    public long MaxOutputBytes { get; init; } = DefaultMaxOutputBytes;
    public int Top { get; init; } = 50;
    public string? OutputPath { get; init; }
    public bool IncludePayload { get; init; } = true;
    public bool Force { get; init; }
    public bool ShowHelp { get; init; }
    public bool ShowVersion { get; init; }

    public static Options Parse(string[] args)
    {
        if (args.Length == 0)
        {
            throw new OptionException("A .nettrace, .etl, or .evtx input file is required.");
        }

        if (args.Length == 1 && IsHelp(args[0]))
        {
            return new Options { TracePath = string.Empty, ShowHelp = true };
        }

        if (args.Length == 1 && args[0] == "--version")
        {
            return new Options { TracePath = string.Empty, ShowVersion = true };
        }

        string? tracePath = null;
        var format = OutputFormat.Text;
        string? provider = null;
        string? eventName = null;
        string? contains = null;
        var payloadFilters = new List<PayloadFilter>();
        var payloadColumns = new List<string>();
        double? fromMs = null;
        double? toMs = null;
        long? fromSequence = null;
        long? toSequence = null;
        var maxEvents = 200;
        var maxOutputBytes = DefaultMaxOutputBytes;
        var top = 50;
        string? outputPath = null;
        var includePayload = true;
        var force = false;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith('-'))
            {
                if (tracePath is not null)
                {
                    throw new OptionException($"Unexpected positional argument: {argument}");
                }

                tracePath = argument;
                continue;
            }

            switch (argument)
            {
                case "--format":
                case "-f":
                    format = ParseFormat(NextValue(args, ref index, argument));
                    break;
                case "--provider":
                    provider = NextValue(args, ref index, argument);
                    break;
                case "--event":
                    eventName = NextValue(args, ref index, argument);
                    break;
                case "--contains":
                    contains = NextValue(args, ref index, argument);
                    break;
                case "--payload":
                    payloadFilters.Add(ParsePayloadFilter(NextValue(args, ref index, argument)));
                    break;
                case "--payload-column":
                    payloadColumns.Add(ParsePayloadColumn(NextValue(args, ref index, argument), payloadColumns));
                    break;
                case "--from-ms":
                    fromMs = ParseNonNegativeDouble(NextValue(args, ref index, argument), argument);
                    break;
                case "--to-ms":
                    toMs = ParseNonNegativeDouble(NextValue(args, ref index, argument), argument);
                    break;
                case "--from-sequence":
                    fromSequence = ParseLong(NextValue(args, ref index, argument), argument, 1, long.MaxValue);
                    break;
                case "--to-sequence":
                    toSequence = ParseLong(NextValue(args, ref index, argument), argument, 1, long.MaxValue);
                    break;
                case "--max-events":
                    maxEvents = ParseInt(NextValue(args, ref index, argument), argument, 0, 100_000);
                    break;
                case "--max-output-bytes":
                    maxOutputBytes = ParseZeroOrRangeLong(
                        NextValue(args, ref index, argument),
                        argument,
                        1_024,
                        1L * 1024 * 1024 * 1024);
                    break;
                case "--top":
                    top = ParseInt(NextValue(args, ref index, argument), argument, 1, 1_000);
                    break;
                case "--output":
                case "-o":
                    outputPath = NextValue(args, ref index, argument);
                    break;
                case "--no-payload":
                    includePayload = false;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--help":
                case "-h":
                case "-?":
                    return new Options { TracePath = string.Empty, ShowHelp = true };
                default:
                    throw new OptionException($"Unknown option: {argument}");
            }
        }

        if (string.IsNullOrWhiteSpace(tracePath))
        {
            throw new OptionException("A .nettrace, .etl, or .evtx input file is required.");
        }

        var fullTracePath = Path.GetFullPath(tracePath);
        if (!File.Exists(fullTracePath))
        {
            throw new OptionException($"Input trace was not found: {fullTracePath}");
        }

        var inputFormat = Path.GetExtension(fullTracePath).ToLowerInvariant() switch
        {
            ".nettrace" => TraceInputFormat.EventPipe,
            ".etl" => TraceInputFormat.Etw,
            ".evtx" => TraceInputFormat.Evtx,
            _ => throw new OptionException("The input file must have a .nettrace, .etl, or .evtx extension.")
        };

        if (fromMs is not null && toMs is not null && fromMs > toMs)
        {
            throw new OptionException("--from-ms cannot be greater than --to-ms.");
        }

        if (fromSequence is not null && toSequence is not null && fromSequence > toSequence)
        {
            throw new OptionException("--from-sequence cannot be greater than --to-sequence.");
        }

        return new Options
        {
            TracePath = fullTracePath,
            InputFormat = inputFormat,
            Format = format,
            Provider = provider,
            Event = eventName,
            Contains = contains,
            PayloadFilters = payloadFilters,
            PayloadColumns = payloadColumns,
            FromMs = fromMs,
            ToMs = toMs,
            FromSequence = fromSequence,
            ToSequence = toSequence,
            MaxEvents = maxEvents,
            MaxOutputBytes = maxOutputBytes,
            Top = top,
            OutputPath = outputPath,
            IncludePayload = includePayload,
            Force = force
        };
    }

    // Stable tokens so consumers can pin a feature contract in a dependency preflight
    // instead of grepping option names, which change shape between releases.
    internal const string CapabilityLine =
        "Capabilities: etl-input, payload-column, payload-fields, payload-summary-v2, modules, frames, processor-number, evtx-input, evtx-system-fields-v1";

    public static void PrintHelp(TextWriter output)
    {
        output.WriteLine("EventExport - output-bounded EventPipe .nettrace, ETW .etl, and Windows Event Log .evtx reader");
        output.WriteLine();
        output.WriteLine(CapabilityLine);
        output.WriteLine();
        output.WriteLine("Usage:");
        output.WriteLine("  dotnet event-export <trace.nettrace|trace.etl|log.evtx> [options]");
        output.WriteLine();
        output.WriteLine("Options:");
        output.WriteLine("  -f, --format <text|jsonl|csv|summary|modules|frames|payload-fields|payload-summary>  Output format; default: text");
        output.WriteLine("  --provider <text>                  Provider-name substring filter");
        output.WriteLine("  --event <text>                     Event-name substring filter");
        output.WriteLine("  --contains <text>                  Search provider, event, ID, message, and payload text");
        output.WriteLine("  --payload <name=value>             Whole-value payload-field filter; repeatable, ANDed");
        output.WriteLine("  --payload-column <name>            Promote a payload field to its own column; csv only; repeatable");
        output.WriteLine("  --from-ms <number>                 Minimum relative timestamp");
        output.WriteLine("  --to-ms <number>                   Maximum relative timestamp");
        output.WriteLine("  --from-sequence <number>           Minimum scanned-event sequence (inclusive)");
        output.WriteLine("  --to-sequence <number>             Maximum scanned-event sequence (inclusive)");
        output.WriteLine("  --max-events <0..100000>           Record limit; 0 is unlimited; default: 200");
        output.WriteLine("  --max-output-bytes <0|1KiB..1GiB>  Byte limit; 0 is unlimited; default: 16 MiB");
        output.WriteLine("  --top <1..1000>                    Summary row limit; default: 50");
        output.WriteLine("  -o, --output <path>                Write to a new file instead of stdout");
        output.WriteLine("  --no-payload                       Omit payload fields");
        output.WriteLine("  --force                            Allow replacing --output");
        output.WriteLine("  --version                          Show version");
        output.WriteLine("  -h, -?, --help                     Show help");
        output.WriteLine();
        output.WriteLine("Name/text filters and exact payload-field filters are case-insensitive.");
        output.WriteLine("Options take a separate value (--format jsonl, not --format=jsonl); values cannot begin with '-'.");
        output.WriteLine("Input files are opened read-only; file output is staged and atomically published.");
        output.WriteLine("Records go to stdout or --output; the completion line and warnings go to stderr.");
        output.WriteLine();
        output.WriteLine("Exit codes: 0 completed, 2 invalid arguments, 3 parsing or output failure, 130 canceled.");
    }

    public static void PrintVersion(TextWriter output)
    {
        var informationalVersion = typeof(EventExport).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        var version = informationalVersion ?? typeof(EventExport).Assembly.GetName().Version?.ToString() ?? "unknown";
        output.WriteLine(version.Split('+', 2)[0]);
    }

    private static bool IsHelp(string value) => value is "--help" or "-h" or "-?";

    private static string NextValue(string[] args, ref int index, string option)
    {
        index++;
        if (index >= args.Length || args[index].StartsWith('-'))
        {
            throw new OptionException($"{option} requires a value.");
        }

        return args[index];
    }

    private static OutputFormat ParseFormat(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "text" => OutputFormat.Text,
            "jsonl" => OutputFormat.Jsonl,
            "csv" => OutputFormat.Csv,
            "summary" => OutputFormat.Summary,
            "modules" => OutputFormat.Modules,
            "frames" => OutputFormat.Frames,
            "payload-fields" => OutputFormat.PayloadFields,
            "payload-summary" => OutputFormat.PayloadSummary,
            _ => throw new OptionException(
                "--format must be text, jsonl, csv, summary, modules, frames, payload-fields, or payload-summary.")
        };
    }

    private static string ParsePayloadColumn(string value, List<string> existing)
    {
        var name = value.Trim();
        if (name.Length == 0)
        {
            throw new OptionException("--payload-column requires a payload field name.");
        }

        if (existing.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new OptionException($"--payload-column {name} was supplied more than once.");
        }

        if (existing.Count >= 64)
        {
            throw new OptionException("--payload-column accepts at most 64 columns.");
        }

        return name;
    }

    private static PayloadFilter ParsePayloadFilter(string value)
    {
        var separator = value.IndexOf('=');
        if (separator <= 0)
        {
            throw new OptionException("--payload must use the form name=value.");
        }

        return new PayloadFilter(value[..separator], value[(separator + 1)..]);
    }

    private static double ParseNonNegativeDouble(string value, string option)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ||
            !double.IsFinite(result) || result < 0)
        {
            throw new OptionException($"{option} must be a non-negative finite number.");
        }

        return result;
    }

    private static int ParseInt(string value, string option, int minimum, int maximum)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ||
            result < minimum || result > maximum)
        {
            throw new OptionException($"{option} must be between {minimum} and {maximum}.");
        }

        return result;
    }

    private static long ParseLong(string value, string option, long minimum, long maximum)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ||
            result < minimum || result > maximum)
        {
            throw new OptionException($"{option} must be between {minimum} and {maximum}.");
        }

        return result;
    }

    private static long ParseZeroOrRangeLong(string value, string option, long minimum, long maximum)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ||
            (result != 0 && (result < minimum || result > maximum)))
        {
            throw new OptionException(
                $"{option} must be 0 or between {minimum} and {maximum}.");
        }

        return result;
    }
}

internal sealed class OptionException(string message) : Exception(message);

internal sealed record PayloadFilter(string Name, string Value);
