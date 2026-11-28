using System.Globalization;
using Subject = global::EventExport;

namespace EventExportTool.Tests;

public sealed class PayloadColumnTests : IDisposable
{
    private readonly string _tracePath = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-{Guid.NewGuid():N}.nettrace");

    public PayloadColumnTests()
    {
        File.WriteAllBytes(_tracePath, []);
    }

    [Fact]
    public void Parse_CollectsPayloadColumnsInOrder()
    {
        var options = Options.Parse(
        [
            _tracePath,
            "--format", "csv",
            "--payload-column", "ServiceName",
            "--payload-column", "DisplayName",
            "--payload-column", "ProcessId"
        ]);

        Assert.Equal(["ServiceName", "DisplayName", "ProcessId"], options.PayloadColumns);
    }

    [Fact]
    public void Parse_TrimsPayloadColumnName()
    {
        var options = Options.Parse([_tracePath, "--payload-column", "  ServiceName  "]);

        Assert.Equal("ServiceName", Assert.Single(options.PayloadColumns));
    }

    [Fact]
    public void Parse_DefaultsToNoPayloadColumns()
    {
        var options = Options.Parse([_tracePath]);

        Assert.Empty(options.PayloadColumns);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_RejectsEmptyPayloadColumnName(string name)
    {
        Assert.Throws<OptionException>(() => Options.Parse([_tracePath, "--payload-column", name]));
    }

    [Fact]
    public void Parse_RejectsDuplicatePayloadColumnRegardlessOfCase()
    {
        Assert.Throws<OptionException>(() => Options.Parse(
        [
            _tracePath,
            "--payload-column", "ServiceName",
            "--payload-column", "servicename"
        ]));
    }

    [Fact]
    public void Parse_RejectsMorePayloadColumnsThanTheDocumentedLimit()
    {
        var args = new List<string> { _tracePath };
        for (var index = 0; index <= 64; index++)
        {
            args.Add("--payload-column");
            args.Add($"Field{index}");
        }

        Assert.Throws<OptionException>(() => Options.Parse([.. args]));
    }

    // ProcessId is a hot promoted field and also a fixed column; an unprefixed
    // header would make a case-insensitive csv reader reject the whole file.
    [Fact]
    public void PayloadColumnHeader_CannotCollideWithFixedColumns()
    {
        string[] fixedColumns =
        [
            "sequence", "timestampUtc", "relativeMs", "provider", "event", "traceEventId",
            "opcode", "processId", "threadId", "processorNumber", "activityId", "relatedActivityId",
            "formattedMessage", "payloadJson"
        ];

        foreach (var promoted in new[] { "ProcessId", "Event", "Provider", "Sequence", "Opcode" })
        {
            var header = Subject.PayloadColumnHeader(promoted);
            Assert.DoesNotContain(fixedColumns, column => string.Equals(column, header, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void PayloadColumnHeader_PrefixesRequestedName()
    {
        Assert.Equal("payload_ServiceName", Subject.PayloadColumnHeader("ServiceName"));
    }

    [Fact]
    public void CsvHeader_PlacesProcessorNumberAfterThreadId()
    {
        Assert.Contains("processId,threadId,processorNumber,activityId", Subject.CsvHeader);
    }

    [Theory]
    [InlineData(7, "7")]
    [InlineData(-1, "")]
    public void WriteCsv_EmitsProcessorNumberOrEmptyCell(int processorNumber, string expected)
    {
        var record = new Subject.EventRecord(
            1,
            "2026-09-24T00:00:00.0000000Z",
            0,
            "Provider",
            "Event",
            1,
            "Info",
            2,
            3,
            Subject.NormalizeProcessorNumber(processorNumber),
            Guid.Empty,
            Guid.Empty,
            null,
            NewPayload());
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        Subject.WriteCsv(output, record, []);

        Assert.Equal(expected, output.ToString().TrimEnd().Split(',')[9]);
    }

    [Fact]
    public void CapabilityLine_AdvertisesProcessorNumber()
    {
        Assert.Contains("processor-number", Options.CapabilityLine.Split(", "));
    }

    [Fact]
    public void FormatPayloadColumn_ReturnsEmptyWhenFieldIsAbsent()
    {
        var payload = NewPayload();

        Assert.Equal(string.Empty, Subject.FormatPayloadColumn(payload, "ServiceName"));
    }

    [Fact]
    public void FormatPayloadColumn_ReturnsEmptyWhenFieldIsNull()
    {
        var payload = NewPayload();
        payload["ServiceName"] = null;

        Assert.Equal(string.Empty, Subject.FormatPayloadColumn(payload, "ServiceName"));
    }

    [Fact]
    public void FormatPayloadColumn_MatchesFieldNameCaseInsensitively()
    {
        var payload = NewPayload();
        payload["ServiceName"] = "AJRouter";

        Assert.Equal("AJRouter", Subject.FormatPayloadColumn(payload, "servicename"));
    }

    [Fact]
    public void FormatPayloadColumn_UsesInvariantCultureForNumbers()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var payload = NewPayload();
            payload["Duration"] = 1234.5;

            Assert.Equal("1234.5", Subject.FormatPayloadColumn(payload, "Duration"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FormatPayloadColumn_EmitsLowercaseBooleans()
    {
        var payload = NewPayload();
        payload["Enabled"] = true;
        payload["Disabled"] = false;

        Assert.Equal("true", Subject.FormatPayloadColumn(payload, "Enabled"));
        Assert.Equal("false", Subject.FormatPayloadColumn(payload, "Disabled"));
    }

    // Wide integers stay in the normalized hex form so promoted columns sort
    // the same way the payload json does.
    [Fact]
    public void FormatPayloadColumn_PreservesNormalizedWideIntegerText()
    {
        var payload = NewPayload();
        payload["ImageBase"] = Subject.NormalizeValue(0xFFFFF8000C1D2000UL, 0);

        Assert.Equal("0xFFFFF8000C1D2000", Subject.FormatPayloadColumn(payload, "ImageBase"));
    }

    [Fact]
    public void FormatPayloadColumn_SerializesStructuredValuesAsJson()
    {
        var payload = NewPayload();
        payload["Items"] = new[] { 1, 2, 3 };

        Assert.Equal("[1,2,3]", Subject.FormatPayloadColumn(payload, "Items"));
    }

    private static Dictionary<string, object?> NewPayload() => new(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (File.Exists(_tracePath))
        {
            File.Delete(_tracePath);
        }
    }
}
