internal static partial class EventExport
{
    internal const string EvtxDiagnosticsPrefix = "EvtxDiagnostics: ";

    // Values read from one Windows event record. It holds no Windows types, so the
    // mapping to payload fields below is a pure function testable on every platform.
    internal sealed record EvtxSystemFields(
        byte? Level,
        string? LevelDisplayName,
        int? Task,
        string? TaskDisplayName,
        long? Keywords,
        IReadOnlyList<string>? KeywordsDisplayNames,
        byte? Version,
        Guid? ProviderId,
        int? Qualifiers,
        string? UserId,
        string? OpcodeDisplayName);

    internal static void AddEvtxSystemFields(Dictionary<string, object?> payload, EvtxSystemFields fields)
    {
        payload["level"] = fields.Level;
        payload["levelDisplayName"] = NormalizeNullableString(fields.LevelDisplayName);
        payload["task"] = fields.Task;
        payload["taskDisplayName"] = NormalizeNullableString(fields.TaskDisplayName);
        // Always fixed-width hex text, numerically equal to the XML <Keywords> value. Bit 63
        // is common (classic and audit events), so a signed or JSON-number form would split
        // one bitmask into several encodings.
        payload["keywords"] = fields.Keywords is long keywords
            ? FormatWideInteger(unchecked((ulong)keywords))
            : null;
        payload["keywordsDisplayNames"] = fields.KeywordsDisplayNames is { } names
            ? NormalizeEnumerable(names, 0)
            : null;
        payload["version"] = fields.Version;
        payload["providerId"] = fields.ProviderId?.ToString("D");
        payload["qualifiers"] = fields.Qualifiers;
        payload["userId"] = NormalizeNullableString(fields.UserId);
        payload["opcodeDisplayName"] = NormalizeNullableString(fields.OpcodeDisplayName);
    }

    private static string? NormalizeNullableString(string? value) =>
        value is null ? null : NormalizeString(value);

    internal enum EvtxDisplayNameKind
    {
        Level,
        Task,
        Opcode,
        Keywords
    }

    // Display names are resolved through provider metadata on every call and dominate EVTX
    // conversion time, yet a log has few distinct (provider, value) pairs. The cache lives
    // for one conversion and stops growing at MaxEntries; later misses are read uncached.
    internal sealed class EvtxDisplayNameCache
    {
        internal const int MaxEntries = 4_096;

        private readonly Dictionary<Key, object?> _entries = new();

        internal int Count => _entries.Count;

        internal T? GetOrRead<T>(EvtxDisplayNameKind kind, string? provider, long? value, long? scope, Func<T?> read)
            where T : class
        {
            var key = new Key(kind, provider ?? string.Empty, value, scope);
            if (_entries.TryGetValue(key, out var cached))
            {
                return (T?)cached;
            }

            var result = read();
            if (_entries.Count < MaxEntries)
            {
                _entries[key] = result;
            }

            return result;
        }

        private readonly record struct Key(EvtxDisplayNameKind Kind, string Provider, long? Value, long? Scope);
    }

    // Counts matched EVTX records whose formatted message could not be rendered; the reader
    // leaves FormattedMessage null only in that case.
    internal sealed class EvtxMessageDiagnostics : IRecordDiagnostics
    {
        internal long MessagesUnrendered { get; private set; }

        public void ObserveMatched(EventRecord record)
        {
            if (record.FormattedMessage is null)
            {
                MessagesUnrendered++;
            }
        }

        public IEnumerable<string> CompletionLines()
        {
            yield return FormattableString.Invariant($"{EvtxDiagnosticsPrefix}MessagesUnrendered={MessagesUnrendered}");
            if (MessagesUnrendered > 0)
            {
                yield return FormattableString.Invariant(
                    $"Warning: {MessagesUnrendered} EVTX event messages could not be rendered; raw eventXml remains in payload.");
            }
        }
    }
}
