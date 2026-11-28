using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Xml;
using System.Xml.Linq;

internal static partial class EventExport
{
    internal const int MaxEvtxXmlChars = 16 * 1024 * 1024;

    [SupportedOSPlatform("windows")]
    private static void ReadEvtx(
        EventLogReader reader,
        Options options,
        Action<EventRecord?> accept,
        Func<bool> isCanceled)
    {
        DateTime? firstTimestamp = null;
        long sequence = 0;
        var displayNames = new EvtxDisplayNameCache();

        while (!isCanceled())
        {
            System.Diagnostics.Eventing.Reader.EventRecord? eventLogRecord;
            try
            {
                eventLogRecord = reader.ReadEvent();
            }
            catch (EventLogException) when (isCanceled())
            {
                break;
            }

            if (eventLogRecord is null)
            {
                break;
            }

            using (eventLogRecord)
            {
                sequence++;
                var timestamp = eventLogRecord.TimeCreated?.ToUniversalTime()
                    ?? throw new InvalidDataException($"EVTX event at sequence {sequence} has no timestamp.");
                firstTimestamp ??= timestamp;
                var relativeMs = (timestamp - firstTimestamp.Value).TotalMilliseconds;
                if (!MatchesEvtxBasicFilters(eventLogRecord, sequence, relativeMs, options))
                {
                    accept(null);
                    continue;
                }

                accept(CreateEvtxRecord(eventLogRecord, sequence, timestamp,
                    relativeMs, displayNames));
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool MatchesEvtxBasicFilters(
        System.Diagnostics.Eventing.Reader.EventRecord record,
        long sequence,
        double relativeMs,
        Options options)
    {
        return MatchesSequenceRange(sequence, options) &&
            (options.FromMs is null || relativeMs >= options.FromMs.Value) &&
            (options.ToMs is null || relativeMs <= options.ToMs.Value) &&
            (string.IsNullOrEmpty(options.Provider) ||
                (record.ProviderName?.Contains(options.Provider, StringComparison.OrdinalIgnoreCase) ?? false)) &&
            (string.IsNullOrEmpty(options.Event) ||
                $"EventId/{record.Id.ToString(CultureInfo.InvariantCulture)}"
                    .Contains(options.Event, StringComparison.OrdinalIgnoreCase));
    }

    [SupportedOSPlatform("windows")]
    private static EventRecord CreateEvtxRecord(
        System.Diagnostics.Eventing.Reader.EventRecord source,
        long sequence,
        DateTime timestamp,
        double relativeMs,
        EvtxDisplayNameCache displayNames)
    {
        var rawXml = source.ToXml();
        var payload = ParseEvtxPayload(rawXml);
        payload["recordId"] = source.RecordId is long recordId
            ? NormalizeIntegral(recordId)
            : null;
        payload["channel"] = NormalizeString(source.LogName ?? string.Empty);
        payload["machineName"] = NormalizeString(source.MachineName ?? string.Empty);
        AddEvtxSystemFields(payload, ReadEvtxSystemFields(source, displayNames));
        // A null message is the unrendered signal counted by EvtxMessageDiagnostics.
        var message = TryEvtx(source.FormatDescription);

        return new EventRecord(
            sequence, timestamp.ToString("O", CultureInfo.InvariantCulture), relativeMs,
            source.ProviderName ?? string.Empty,
            $"EventId/{source.Id.ToString(CultureInfo.InvariantCulture)}",
            source.Id,
            source.Opcode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            source.ProcessId ?? -1,
            source.ThreadId ?? -1,
            null,
            source.ActivityId ?? Guid.Empty,
            source.RelatedActivityId ?? Guid.Empty,
            message is null ? null : NormalizeString(message),
            payload);
    }

    [SupportedOSPlatform("windows")]
    private static EvtxSystemFields ReadEvtxSystemFields(
        System.Diagnostics.Eventing.Reader.EventRecord source,
        EvtxDisplayNameCache displayNames)
    {
        var provider = source.ProviderName;
        var level = source.Level;
        var task = source.Task;
        var keywords = source.Keywords;
        return new EvtxSystemFields(
            level,
            displayNames.GetOrRead(EvtxDisplayNameKind.Level, provider, level, null,
                () => TryEvtx(() => source.LevelDisplayName)),
            task,
            displayNames.GetOrRead(EvtxDisplayNameKind.Task, provider, task, null,
                () => TryEvtx(() => source.TaskDisplayName)),
            keywords,
            displayNames.GetOrRead<IReadOnlyList<string>>(EvtxDisplayNameKind.Keywords, provider, keywords, null,
                () => TryEvtx<IReadOnlyList<string>>(() =>
                    source.KeywordsDisplayNames?.Take(MaxNormalizedCollectionItems + 1).ToArray())),
            source.Version,
            source.ProviderId,
            source.Qualifiers,
            source.UserId?.Value,
            // Manifest opcodes can be task-scoped, so the task is part of the key.
            displayNames.GetOrRead(EvtxDisplayNameKind.Opcode, provider, source.Opcode, task,
                () => TryEvtx(() => source.OpcodeDisplayName)));
    }

    // Provider metadata can be missing on the reading machine; the value is then null
    // rather than failing the conversion.
    private static T? TryEvtx<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (EventLogException)
        {
            return null;
        }
    }

    internal static Dictionary<string, object?> ParseEvtxPayload(string rawXml)
    {
        if (rawXml.Length > MaxEvtxXmlChars)
        {
            throw new InvalidDataException(
                $"EVTX event XML exceeds the {MaxEvtxXmlChars}-character per-record limit.");
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxEvtxXmlChars
        };
        using var reader = XmlReader.Create(new StringReader(rawXml), settings);
        var root = XDocument.Load(reader).Root
            ?? throw new InvalidDataException("EVTX event has no XML root.");
        if (root.Name.LocalName != "Event")
        {
            throw new InvalidDataException("EVTX record is not an Event XML document.");
        }

        var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["eventXml"] = NormalizeString(rawXml)
        };
        var eventData = root.Elements().FirstOrDefault(element => element.Name.LocalName == "EventData");
        if (eventData is null)
        {
            return payload;
        }

        var index = 0;
        foreach (var data in eventData.Elements().Where(element => element.Name.LocalName == "Data"))
        {
            if (index >= MaxNormalizedCollectionItems - 5)
            {
                payload["<truncated>"] = $"event data fields={eventData.Elements().Count()}; retained={index}";
                break;
            }

            index++;
            var name = (string?)data.Attribute("Name");
            var key = "EventData/" + (string.IsNullOrWhiteSpace(name) ? $"Data{index}" : NormalizeString(name));
            if (payload.ContainsKey(key))
            {
                var prefix = key;
                var suffix = 2;
                do
                {
                    key = $"{prefix}#{suffix++}";
                } while (payload.ContainsKey(key));
            }

            payload[key] = NormalizeString(data.Value);
        }

        return payload;
    }
}
