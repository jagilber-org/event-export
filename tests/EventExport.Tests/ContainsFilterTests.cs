using Subject = global::EventExport;

namespace EventExportTool.Tests;

// --contains must match decoded payload text, not its JSON-escaped form. The default
// System.Text.Json encoder writes <, >, &, ', + and non-ASCII as \uXXXX, which made every
// EVTX eventXml unsearchable by its own markup.
public sealed class ContainsFilterTests
{
    [Theory]
    [InlineData("<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'>")]
    [InlineData("a & b")]
    [InlineData("C++")]
    [InlineData("café")]
    [InlineData("日本")]
    public void SearchText_ContainsDecodedPayloadCharacters(string fragment)
    {
        var record = Record(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["eventXml"] = $"prefix {fragment} suffix"
        });

        var searchText = Subject.BuildSearchText(record);

        Assert.Contains(fragment, searchText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SearchText_StillIncludesPayloadKeysAndIdentity()
    {
        var record = Record(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["StatusCode"] = 503
        });

        var searchText = Subject.BuildSearchText(record);

        Assert.Contains("My-EventSource", searchText, StringComparison.Ordinal);
        Assert.Contains("Request", searchText, StringComparison.Ordinal);
        Assert.Contains("\"StatusCode\":503", searchText, StringComparison.Ordinal);
    }

    private static Subject.EventRecord Record(Dictionary<string, object?> payload) =>
        new(1, "2026-01-01T00:00:00.0000000Z", 0, "My-EventSource", "Request", 1, "Info", 1, 1, null,
            Guid.Empty, Guid.Empty, null, payload);
}
