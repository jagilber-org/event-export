using System.Text.RegularExpressions;

namespace EventExportTool.Tests;

// Cross-platform: exercises the EVTX system-field mapping and diagnostics without the
// Windows Event Log API.
public sealed class EvtxSystemFieldsTests
{
    // The anchored pattern a downstream consumer uses for the completion line.
    internal const string CompletionLinePattern =
        @"^Scanned=(\d+) Matched=(\d+) Emitted=(\d+) Truncated=(True|False) Canceled=(True|False) EventsLost=(\d+)$";

    private static readonly string[] SystemFieldKeys =
    [
        "level", "levelDisplayName", "task", "taskDisplayName", "keywords", "keywordsDisplayNames",
        "version", "providerId", "qualifiers", "userId", "opcodeDisplayName"
    ];

    private static readonly EventExport.EvtxSystemFields AllNull =
        new(null, null, null, null, null, null, null, null, null, null, null);

    private static Dictionary<string, object?> Map(EventExport.EvtxSystemFields fields)
    {
        var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        EventExport.AddEvtxSystemFields(payload, fields);
        return payload;
    }

    [Fact]
    public void AddEvtxSystemFields_MissingMetadataStaysNull()
    {
        var payload = Map(AllNull);

        Assert.Equal(SystemFieldKeys.Order(), payload.Keys.Order());
        foreach (var key in SystemFieldKeys)
        {
            Assert.True(payload[key] is null, $"{key} should be null but was {payload[key]}");
        }
    }

    [Fact]
    public void AddEvtxSystemFields_MapsPresentValues()
    {
        var providerId = Guid.Parse("555908d1-a6d7-4695-8e1e-26931d2012f4");
        var payload = Map(new EventExport.EvtxSystemFields(
            2, "Error", 100, "Startup", 0x0080000000000000, ["Classic"], 1, providerId, 16_384,
            "S-1-5-18", "Info"));

        Assert.Equal((byte)2, payload["level"]);
        Assert.Equal("Error", payload["levelDisplayName"]);
        Assert.Equal(100, payload["task"]);
        Assert.Equal("Startup", payload["taskDisplayName"]);
        Assert.Equal("0x0080000000000000", payload["keywords"]);
        Assert.Equal(new object?[] { "Classic" }, Assert.IsType<List<object?>>(payload["keywordsDisplayNames"]));
        Assert.Equal((byte)1, payload["version"]);
        Assert.Equal("555908d1-a6d7-4695-8e1e-26931d2012f4", payload["providerId"]);
        Assert.Equal(16_384, payload["qualifiers"]);
        Assert.Equal("S-1-5-18", payload["userId"]);
        Assert.Equal("Info", payload["opcodeDisplayName"]);
    }

    [Theory]
    [InlineData(long.MinValue, "0x8000000000000000")]
    [InlineData(-1L, "0xFFFFFFFFFFFFFFFF")]
    [InlineData(0L, "0x0000000000000000")]
    [InlineData(5L, "0x0000000000000005")]
    [InlineData(0x0080000000000000L, "0x0080000000000000")]
    public void AddEvtxSystemFields_KeywordsAreFixedWidthHex(long keywords, string expected)
    {
        var payload = Map(AllNull with { Keywords = keywords });

        Assert.Equal(expected, Assert.IsType<string>(payload["keywords"]));
    }

    [Fact]
    public void AddEvtxSystemFields_BoundsDisplayStrings()
    {
        var oversized = new string('d', 70_000);
        var payload = Map(AllNull with
        {
            LevelDisplayName = oversized,
            TaskDisplayName = oversized,
            OpcodeDisplayName = oversized,
            UserId = oversized
        });

        foreach (var key in new[] { "levelDisplayName", "taskDisplayName", "opcodeDisplayName", "userId" })
        {
            var value = Assert.IsType<string>(payload[key]);
            Assert.Equal(65_536, value.Length);
            Assert.EndsWith("<truncated; original chars=70000>", value);
        }
    }

    [Fact]
    public void AddEvtxSystemFields_BoundsKeywordDisplayNames()
    {
        var names = Enumerable.Range(0, 1_500).Select(index => $"K{index}").ToList();
        names[0] = new string('k', 70_000);

        var payload = Map(AllNull with { KeywordsDisplayNames = names });

        var mapped = Assert.IsType<List<object?>>(payload["keywordsDisplayNames"]);
        Assert.Equal(1_024, mapped.Count);
        Assert.EndsWith("<truncated; original chars=70000>", Assert.IsType<string>(mapped[0]));
        Assert.Equal("K1022", mapped[1_022]);
        Assert.Equal("<truncated; retained=1023 items>", mapped[^1]);
    }

    [Fact]
    public void EvtxMessageDiagnostics_CountsOnlyNullMessages()
    {
        var diagnostics = new EventExport.EvtxMessageDiagnostics();

        diagnostics.ObserveMatched(Record("rendered"));
        diagnostics.ObserveMatched(Record(null));
        diagnostics.ObserveMatched(Record(string.Empty));

        Assert.Equal(1, diagnostics.MessagesUnrendered);
        Assert.Equal(
            [
                "EvtxDiagnostics: MessagesUnrendered=1",
                "Warning: 1 EVTX event messages could not be rendered; raw eventXml remains in payload."
            ],
            diagnostics.CompletionLines());
    }

    [Fact]
    public void WriteCompletionDiagnostics_KeepsCompletionLineExactAndSeparate()
    {
        var diagnostics = new EventExport.EvtxMessageDiagnostics();
        diagnostics.ObserveMatched(Record(null));
        using var error = new StringWriter();

        EventExport.WriteCompletionDiagnostics(error, 3, 2, 1, truncated: true, canceled: false, 0, diagnostics);

        var lines = error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Scanned=3 Matched=2 Emitted=1 Truncated=True Canceled=False EventsLost=0", lines[0]);
        Assert.Matches(new Regex(CompletionLinePattern), lines[0]);
        Assert.Equal("EvtxDiagnostics: MessagesUnrendered=1", lines[1]);
        Assert.Equal(3, lines.Length);
    }

    [Fact]
    public void WriteCompletionDiagnostics_WithoutDiagnosticsWritesOnlyCompletionLine()
    {
        using var error = new StringWriter();

        EventExport.WriteCompletionDiagnostics(error, 0, 0, 0, truncated: false, canceled: true, 7, null);

        Assert.Equal(
            "Scanned=0 Matched=0 Emitted=0 Truncated=False Canceled=True EventsLost=7" + Environment.NewLine,
            error.ToString());
    }

    [Fact]
    public void EvtxDisplayNameCache_ReadsEachKeyOnceAndStaysBounded()
    {
        var cache = new EventExport.EvtxDisplayNameCache();
        var reads = 0;
        string? Read()
        {
            reads++;
            return reads % 2 == 0 ? null : "name";
        }

        Assert.Equal("name", cache.GetOrRead(EventExport.EvtxDisplayNameKind.Level, "P", 2, null, Read));
        Assert.Equal("name", cache.GetOrRead(EventExport.EvtxDisplayNameKind.Level, "P", 2, null, Read));
        Assert.Null(cache.GetOrRead(EventExport.EvtxDisplayNameKind.Level, "Q", 2, null, Read));
        Assert.Null(cache.GetOrRead(EventExport.EvtxDisplayNameKind.Level, "Q", 2, null, Read));
        cache.GetOrRead(EventExport.EvtxDisplayNameKind.Opcode, "P", 2, 1, Read);
        cache.GetOrRead(EventExport.EvtxDisplayNameKind.Opcode, "P", 2, 2, Read);
        Assert.Equal(4, reads);

        for (var value = 0; value < EventExport.EvtxDisplayNameCache.MaxEntries + 10; value++)
        {
            cache.GetOrRead(EventExport.EvtxDisplayNameKind.Task, "P", value, null, () => "task");
        }

        Assert.Equal(EventExport.EvtxDisplayNameCache.MaxEntries, cache.Count);
        Assert.Equal("late", cache.GetOrRead(EventExport.EvtxDisplayNameKind.Task, "P", -5, null, () => "late"));
    }

    private static EventExport.EventRecord Record(string? message) =>
        new(1, "2026-01-01T00:00:00.0000000Z", 0, "Provider", "EventId/1", 1, string.Empty, -1, -1, null,
            Guid.Empty, Guid.Empty, message, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase));
}
