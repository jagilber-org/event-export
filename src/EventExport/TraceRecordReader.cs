using System.Globalization;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.EventPipe;

internal static partial class EventExport
{
    internal static TraceEventDispatcher CreateTraceSource(Options options)
    {
        if (options.InputFormat == TraceInputFormat.Etw && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("ETW .etl input requires Windows.");
        }

        return options.InputFormat switch
        {
            TraceInputFormat.EventPipe => new EventPipeEventSource(options.TracePath),
            TraceInputFormat.Etw => new ETWTraceEventSource(options.TracePath, TraceEventSourceType.FileOnly),
            _ => throw new InvalidOperationException($"Unsupported trace input format: {options.InputFormat}")
        };
    }

    private static bool MatchesBasicFilters(TraceEvent traceEvent, long sequence, Options options)
    {
        if (!MatchesSequenceRange(sequence, options))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(options.Provider) &&
            !traceEvent.ProviderName.Contains(options.Provider, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(options.Event) &&
            !traceEvent.EventName.Contains(options.Event, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (options.FromMs is not null && traceEvent.TimeStampRelativeMSec < options.FromMs.Value)
        {
            return false;
        }

        if (options.ToMs is not null && traceEvent.TimeStampRelativeMSec > options.ToMs.Value)
        {
            return false;
        }

        return true;
    }

    internal static bool MatchesSequenceRange(long sequence, Options options)
    {
        return (options.FromSequence is null || sequence >= options.FromSequence.Value) &&
            (options.ToSequence is null || sequence <= options.ToSequence.Value);
    }

    internal static bool HasReachedRecordLimit(long emitted, Options options)
    {
        return options.MaxEvents > 0 && emitted >= options.MaxEvents;
    }

    private static bool MatchesPayloadFilters(
        Dictionary<string, object?> payload,
        IReadOnlyList<PayloadFilter> filters)
    {
        foreach (var filter in filters)
        {
            if (!payload.TryGetValue(filter.Name, out var value) ||
                !string.Equals(
                    Convert.ToString(value, CultureInfo.InvariantCulture),
                    filter.Value,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static EventRecord CreateRecord(TraceEvent traceEvent, long sequence)
    {
        var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        string[] payloadNames;

        try
        {
            payloadNames = traceEvent.PayloadNames ?? [];
        }
        catch
        {
            payloadNames = [];
        }

        var payloadFieldLimit = payloadNames.Length > MaxNormalizedCollectionItems
            ? MaxNormalizedCollectionItems - 1
            : MaxNormalizedCollectionItems;
        for (var index = 0; index < payloadNames.Length && index < payloadFieldLimit; index++)
        {
            object? value;
            try
            {
                value = traceEvent.PayloadValue(index);
            }
            catch (Exception ex)
            {
                value = $"<unavailable: {ex.GetType().Name}>";
            }

            payload[NormalizeString(payloadNames[index])] = NormalizeValue(value, depth: 0);
        }

        if (payloadNames.Length > MaxNormalizedCollectionItems)
        {
            payload["<truncated>"] =
                $"top-level payload fields={payloadNames.Length}; retained={MaxNormalizedCollectionItems - 1}";
        }

        string? formattedMessage;
        try
        {
            formattedMessage = traceEvent.FormattedMessage;
        }
        catch
        {
            formattedMessage = null;
        }

        if (string.IsNullOrWhiteSpace(formattedMessage) &&
            payload.TryGetValue("FormattedMessage", out var payloadMessage))
        {
            formattedMessage = Convert.ToString(payloadMessage, CultureInfo.InvariantCulture);
        }

        return new EventRecord(
            sequence,
            traceEvent.TimeStamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            traceEvent.TimeStampRelativeMSec,
            traceEvent.ProviderName,
            traceEvent.EventName,
            (int)traceEvent.ID,
            traceEvent.OpcodeName,
            traceEvent.ProcessID,
            traceEvent.ThreadID,
            NormalizeProcessorNumber(traceEvent.ProcessorNumber),
            traceEvent.ActivityID,
            traceEvent.RelatedActivityID,
            formattedMessage,
            payload);
    }

    internal static int? NormalizeProcessorNumber(int processorNumber)
    {
        return processorNumber >= 0 ? processorNumber : null;
    }
}
