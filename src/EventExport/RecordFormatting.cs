using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

internal static partial class EventExport
{
    internal const string CsvHeader =
        "sequence,timestampUtc,relativeMs,provider,event,traceEventId,opcode,processId,threadId,processorNumber,activityId,relatedActivityId,formattedMessage,payloadJson";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    // --contains matches against what the operator sees in the decoded values. The default
    // encoder writes <, >, &, ', + and all non-ASCII text as \uXXXX, so a search for "<Event"
    // could never match EVTX eventXml. This text is only searched and never emitted, so
    // relaxed escaping carries no injection risk; emitted output keeps JsonOptions.
    private static readonly JsonSerializerOptions SearchJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static string BuildSearchText(EventRecord record)
    {
        var builder = new StringBuilder()
            .Append(record.Provider).Append(' ')
            .Append(record.Event).Append(' ')
            .Append(record.TraceEventId).Append(' ')
            .Append(record.FormattedMessage).Append(' ')
            .Append(JsonSerializer.Serialize(record.Payload, SearchJsonOptions));

        return builder.ToString();
    }

    private static void WriteRecord(TextWriter output, EventRecord record, Options options)
    {
        switch (options.Format)
        {
            case OutputFormat.Text:
                WriteText(output, record);
                break;
            case OutputFormat.Jsonl:
                output.WriteLine(JsonSerializer.Serialize(record, JsonOptions));
                break;
            case OutputFormat.Csv:
                WriteCsv(output, record, options.PayloadColumns);
                break;
            case OutputFormat.PayloadFields:
                WritePayloadFields(output, record);
                break;
            default:
                throw new InvalidOperationException($"Unsupported record output format: {options.Format}");
        }
    }

    private static void WriteText(TextWriter output, EventRecord record)
    {
        output.Write('[');
        output.Write(record.RelativeMs.ToString("F3", CultureInfo.InvariantCulture));
        output.Write(" ms] ");
        output.Write(record.Provider);
        output.Write('/');
        output.Write(record.Event);
        output.Write(" TraceEventID=");
        output.Write(record.TraceEventId.ToString(CultureInfo.InvariantCulture));
        output.Write(" PID=");
        output.Write(record.ProcessId.ToString(CultureInfo.InvariantCulture));
        output.Write(" TID=");
        output.Write(record.ThreadId.ToString(CultureInfo.InvariantCulture));

        if (record.ActivityId != Guid.Empty)
        {
            output.Write(" Activity=");
            output.Write(record.ActivityId.ToString("D"));
        }

        if (!string.IsNullOrWhiteSpace(record.FormattedMessage))
        {
            output.Write(" Message=");
            output.Write(record.FormattedMessage.ReplaceLineEndings(" "));
        }

        if (record.Payload.Count > 0)
        {
            output.Write(" Payload=");
            output.Write(JsonSerializer.Serialize(record.Payload, JsonOptions));
        }

        output.WriteLine();
    }

    internal static void WriteCsv(TextWriter output, EventRecord record, IReadOnlyList<string> payloadColumns)
    {
        var values = new string[14 + payloadColumns.Count];
        values[0] = record.Sequence.ToString(CultureInfo.InvariantCulture);
        values[1] = record.TimestampUtc;
        values[2] = record.RelativeMs.ToString("F3", CultureInfo.InvariantCulture);
        values[3] = record.Provider;
        values[4] = record.Event;
        values[5] = record.TraceEventId.ToString(CultureInfo.InvariantCulture);
        values[6] = record.Opcode;
        values[7] = record.ProcessId.ToString(CultureInfo.InvariantCulture);
        values[8] = record.ThreadId.ToString(CultureInfo.InvariantCulture);
        values[9] = record.ProcessorNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        values[10] = record.ActivityId == Guid.Empty ? string.Empty : record.ActivityId.ToString("D");
        values[11] = record.RelatedActivityId == Guid.Empty ? string.Empty : record.RelatedActivityId.ToString("D");
        values[12] = record.FormattedMessage ?? string.Empty;
        values[13] = JsonSerializer.Serialize(record.Payload, JsonOptions);

        for (var index = 0; index < payloadColumns.Count; index++)
        {
            values[14 + index] = FormatPayloadColumn(record.Payload, payloadColumns[index]);
        }

        output.WriteLine(string.Join(',', values.Select(EscapeCsv)));
    }

    // Field frequencies drive which payload fields are worth promoting to real
    // columns; counting is free here because the payload is already decoded.
    private static void WritePayloadSummary(
        TextWriter output,
        Options options,
        long matched,
        Dictionary<string, PayloadFieldStats> fieldCounts)
    {
        output.WriteLine("key,eventCount,matchedEvents,coverage,emptyCount,integerSafe");
        foreach (var field in fieldCounts
            .OrderByDescending(entry => entry.Value.EventCount)
            .ThenBy(entry => entry.Key, StringComparer.Ordinal)
            .Take(options.Top))
        {
            var stats = field.Value;
            var coverage = matched == 0 ? 0d : (double)stats.EventCount / matched;
            output.Write(EscapeCsv(field.Key));
            output.Write(',');
            output.Write(stats.EventCount.ToString(CultureInfo.InvariantCulture));
            output.Write(',');
            output.Write(matched.ToString(CultureInfo.InvariantCulture));
            output.Write(',');
            output.Write(coverage.ToString("F6", CultureInfo.InvariantCulture));
            output.Write(',');
            output.Write(stats.EmptyCount.ToString(CultureInfo.InvariantCulture));
            output.Write(',');
            output.WriteLine(stats.IntegerSafe ? "1" : "0");
        }
    }

    // One row per payload field, emitted from the already-decoded dictionary so the
    // side table never requires a json parse anywhere in the ingestion chain.
    private static void WritePayloadFields(TextWriter output, EventRecord record)
    {
        var sequence = record.Sequence.ToString(CultureInfo.InvariantCulture);
        foreach (var field in record.Payload)
        {
            var value = FormatPayloadValue(field.Value);
            output.Write(sequence);
            output.Write(',');
            output.Write(EscapeCsv(field.Key));
            output.Write(',');
            output.Write(EscapeCsv(value));
            output.Write(',');
            output.Write(NumericText(field.Value));
            output.WriteLine();
        }
    }

    // Empty for values that cannot be compared numerically, including wide integers
    // that normalized to hex text, so range predicates never see a truncated number.
    internal static string NumericText(object? value) => value switch
    {
        null => string.Empty,
        sbyte or byte or short or ushort or int or uint or long => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        ulong unsigned when unsigned <= long.MaxValue => unsigned.ToString(CultureInfo.InvariantCulture),
        float or double or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        _ => string.Empty
    };

    internal static string PayloadColumnHeader(string name) => "payload_" + name;

    // A promoted field is absent on most event types, which is an empty cell rather than an error.
    internal static string FormatPayloadColumn(IReadOnlyDictionary<string, object?> payload, string name)
    {
        if (!payload.TryGetValue(name, out var value) || value is null)
        {
            return string.Empty;
        }

        return FormatPayloadValue(value);
    }

    internal static string FormatPayloadValue(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value, JsonOptions)
    };

    private static string EscapeCsv(string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    private static void WriteSummary(
        TextWriter output,
        Options options,
        long scanned,
        long matched,
        Dictionary<EventKey, long> counts)
    {
        output.WriteLine($"Trace: {options.TracePath}");
        output.WriteLine($"Scanned events: {scanned.ToString(CultureInfo.InvariantCulture)}");
        output.WriteLine($"Matched events: {matched.ToString(CultureInfo.InvariantCulture)}");
        output.WriteLine("Count\tProvider\tEvent");

        foreach (var pair in counts
                     .OrderByDescending(pair => pair.Value)
                     .ThenBy(pair => pair.Key.Provider, StringComparer.Ordinal)
                     .ThenBy(pair => pair.Key.Event, StringComparer.Ordinal)
                     .Take(options.Top))
        {
            output.Write(pair.Value.ToString(CultureInfo.InvariantCulture));
            output.Write('\t');
            output.Write(pair.Key.Provider);
            output.Write('\t');
            output.WriteLine(pair.Key.Event);
        }
    }
}
