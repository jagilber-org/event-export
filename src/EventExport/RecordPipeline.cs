using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Diagnostics.Tracing;

internal static partial class EventExport
{
    private static int Inspect(Options options)
    {
        // Holding a read-only guard with no write sharing prevents an output alias,
        // including a hard link on Windows, from truncating the input trace.
        using var inputGuard = new FileStream(
            options.TracePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        if (options.InputFormat == TraceInputFormat.Evtx)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("EVTX .evtx input requires Windows.");
            }

            return InspectEvtx(options);
        }

        if (options.Format == OutputFormat.Frames)
        {
            return InspectFrames(options);
        }

        using var source = CreateTraceSource(options);
        using var outputTarget = OutputTarget.Create(options);
        using var output = new BoundedTextWriter(outputTarget.Writer, options.MaxOutputBytes);

        if (options.Format == OutputFormat.Modules)
        {
            return InspectModules(options, source, outputTarget, output);
        }

        return InspectRecords(options, outputTarget, output,
            (accept, _) =>
            {
                var sequence = 0L;
                source.Dynamic.All += traceEvent =>
                {
                    sequence++;
                    accept(MatchesBasicFilters(traceEvent, sequence, options)
                        ? CreateRecord(traceEvent, sequence)
                        : null);
                };
                source.Process();
            },
            source.StopProcessing, () => source.EventsLost);
    }

    [SupportedOSPlatform("windows")]
    private static int InspectEvtx(Options options)
    {
        if (options.Format is OutputFormat.Modules or OutputFormat.Frames)
        {
            throw new OptionException("The modules and frames formats require ETW or EventPipe input.");
        }

        using var reader = new EventLogReader(
            new EventLogQuery(options.TracePath, PathType.FilePath) { ReverseDirection = false });
        using var outputTarget = OutputTarget.Create(options);
        using var output = new BoundedTextWriter(outputTarget.Writer, options.MaxOutputBytes);
        return InspectRecords(options, outputTarget, output,
            (accept, isCanceled) => ReadEvtx(reader, options, accept, isCanceled),
            reader.CancelReading, () => 0, new EvtxMessageDiagnostics());
    }

    // Input-specific counters over matched records, reported on their own stderr lines
    // after the completion line so that line keeps its exact, consumer-parsed format.
    internal interface IRecordDiagnostics
    {
        void ObserveMatched(EventRecord record);

        IEnumerable<string> CompletionLines();
    }

    // The first line is a versioned consumer contract (README "Completion diagnostics"):
    // consumers match it with an anchored regex, so never append fields to it.
    internal static void WriteCompletionDiagnostics(
        TextWriter error,
        long scanned,
        long matched,
        long emitted,
        bool truncated,
        bool canceled,
        long eventsLost,
        IRecordDiagnostics? diagnostics)
    {
        error.WriteLine(
            FormattableString.Invariant(
                $"Scanned={scanned} Matched={matched} Emitted={emitted} Truncated={truncated} Canceled={canceled} EventsLost={eventsLost}"));
        foreach (var line in diagnostics?.CompletionLines() ?? [])
        {
            error.WriteLine(line);
        }
    }

    private static int InspectRecords(
        Options options,
        OutputTarget outputTarget,
        BoundedTextWriter output,
        Action<Action<EventRecord?>, Func<bool>> read,
        Action stopProcessing,
        Func<long> eventsLost,
        IRecordDiagnostics? diagnostics = null)
    {
        var scanned = 0L;
        var matched = 0L;
        var emitted = 0L;
        var canceled = false;
        var counts = new Dictionary<EventKey, long>();
        var fieldCounts = new Dictionary<string, PayloadFieldStats>(StringComparer.Ordinal);

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            canceled = true;
            stopProcessing();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            if (options.Format == OutputFormat.Csv)
            {
                var header = CsvHeader;
                if (options.PayloadColumns.Count > 0)
                {
                    // Prefixed because promoted names such as ProcessId would otherwise
                    // collide with a fixed column for any case-insensitive csv reader.
                    header += "," + string.Join(',', options.PayloadColumns.Select(name => EscapeCsv(PayloadColumnHeader(name))));
                }

                output.WriteLine(header);
            }

            if (options.Format == OutputFormat.PayloadFields)
            {
                output.WriteLine("sequence,key,value,numericValue");
            }

            void Accept(EventRecord? record)
            {
                scanned++;
                if (record is null)
                {
                    return;
                }

                if (!MatchesPayloadFilters(record.Payload, options.PayloadFilters))
                {
                    return;
                }

                if (!string.IsNullOrEmpty(options.Contains) &&
                    !BuildSearchText(record).Contains(options.Contains, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                matched++;
                diagnostics?.ObserveMatched(record);
                var key = new EventKey(record.Provider, record.Event);
                counts[key] = counts.GetValueOrDefault(key) + 1;

                if (options.Format == OutputFormat.PayloadSummary)
                {
                    foreach (var field in record.Payload)
                    {
                        if (!fieldCounts.TryGetValue(field.Key, out var stats))
                        {
                            stats = new PayloadFieldStats();
                            fieldCounts[field.Key] = stats;
                        }

                        stats.Observe(field.Value);
                    }

                    return;
                }

                if (options.Format == OutputFormat.Summary || HasReachedRecordLimit(emitted, options))
                {
                    return;
                }

                var outputRecord = options.IncludePayload
                    ? record
                    : record with { Payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) };
                WriteRecord(output, outputRecord, options);
                emitted++;
            }

            read(Accept, () => canceled);

            if (options.Format == OutputFormat.Summary)
            {
                WriteSummary(output, options, scanned, matched, counts);
            }

            if (options.Format == OutputFormat.PayloadSummary)
            {
                WritePayloadSummary(output, options, matched, fieldCounts);
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }

        output.Flush();
        if (canceled)
        {
            WriteCompletionDiagnostics(Console.Error, scanned, matched, emitted,
                truncated: true, canceled: true, eventsLost(), diagnostics);
            Console.Error.WriteLine("Canceled output was not committed. Standard output, if selected, may already contain partial text.");
            return 130;
        }

        outputTarget.Commit();
        var aggregateFormat = options.Format is OutputFormat.Summary or OutputFormat.PayloadSummary;
        WriteCompletionDiagnostics(Console.Error, scanned, matched, emitted,
            truncated: matched > emitted && !aggregateFormat, canceled, eventsLost(), diagnostics);

        if (eventsLost() > 0)
        {
            Console.Error.WriteLine(
                FormattableString.Invariant($"Warning: the trace reports {eventsLost()} lost events; results may be incomplete."));
        }

        return 0;
    }

    internal sealed record EventRecord(
        long Sequence,
        string TimestampUtc,
        double RelativeMs,
        string Provider,
        string Event,
        int TraceEventId,
        string Opcode,
        int ProcessId,
        int ThreadId,
        int? ProcessorNumber,
        Guid ActivityId,
        Guid RelatedActivityId,
        string? FormattedMessage,
        Dictionary<string, object?> Payload);

    private readonly record struct EventKey(string Provider, string Event);
}
