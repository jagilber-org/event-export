using System.Collections;
using System.Collections.Specialized;
using Subject = global::EventExport;

namespace EventExportTool.Tests;

public sealed class NormalizationTests
{
    [Fact]
    public void NormalizeString_PreservesExactLimitAndBoundsOverflow()
    {
        var exact = Subject.NormalizeString(new string('s', 65_536));
        var overflow = Subject.NormalizeString(new string('s', 65_537));

        Assert.Equal(65_536, exact.Length);
        Assert.Equal(65_536, overflow.Length);
        Assert.Contains("<truncated; original chars=65537>", overflow, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeBytes_PreservesExactLimitAndMarksOverflow()
    {
        var exact = Subject.NormalizeBytes(new byte[4_096]);
        var overflow = Subject.NormalizeBytes(new byte[4_097]);

        Assert.Equal(8_192, exact.Length);
        Assert.EndsWith("<truncated; original bytes=4097>", overflow, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeDictionary_BoundsEntriesIncludingMarker()
    {
        var dictionary = new OrderedDictionary();
        for (var index = 0; index < 1_025; index++)
        {
            dictionary.Add($"key{index}", index);
        }

        var result = Subject.NormalizeDictionary(dictionary, depth: 1);

        Assert.Equal(1_024, result.Count);
        Assert.Contains("<truncated>", result.Keys);
    }

    [Fact]
    public void NormalizeEnumerable_BoundsItemsIncludingMarker()
    {
        var items = new ArrayList(Enumerable.Range(0, 1_025).Cast<object>().ToArray());

        var result = Subject.NormalizeEnumerable(items, depth: 1);

        Assert.Equal(1_024, result.Count);
        Assert.StartsWith("<truncated; retained=1023 items>", Assert.IsType<string>(result[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeValue_BoundsNestedDepth()
    {
        object nested = "leaf";
        for (var index = 0; index < 9; index++)
        {
            nested = new ArrayList { nested };
        }

        var result = Subject.NormalizeValue(nested, depth: 0);
        var flattened = System.Text.Json.JsonSerializer.Serialize(result);

        Assert.Contains("maximum normalization depth reached", flattened, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeDictionary_BoundsPropertyNames()
    {
        var dictionary = new OrderedDictionary
        {
            [new string('k', 65_537)] = 1
        };

        var result = Subject.NormalizeDictionary(dictionary, depth: 1);
        var key = Assert.Single(result.Keys);

        Assert.Equal(65_536, key.Length);
        Assert.Contains("<truncated;", key, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(9_007_199_254_740_991L)]
    [InlineData(-9_007_199_254_740_991L)]
    [InlineData(0L)]
    [InlineData(4_294_967_295L)]
    public void NormalizeValue_KeepsSafeIntegersNumeric(long value)
    {
        Assert.Equal(value, Assert.IsType<long>(Subject.NormalizeValue(value, depth: 0)));
    }

    [Fact]
    public void NormalizeValue_EmitsKernelAddressesAsExactFixedWidthHex()
    {
        // The address from issue #8; as a JSON number it decodes to 18446735279590736000.
        const ulong kernelAddress = 18_446_735_279_590_735_872UL;

        var normalized = Assert.IsType<string>(Subject.NormalizeValue(kernelAddress, depth: 0));
        var json = System.Text.Json.JsonSerializer.Serialize(
            new Dictionary<string, object?> { ["ImageBase"] = normalized });

        Assert.Equal("0xFFFFF80075AC0000", normalized);
        Assert.Contains("\"ImageBase\":\"0xFFFFF80075AC0000\"", json, StringComparison.Ordinal);

        using var document = System.Text.Json.JsonDocument.Parse(json);
        var roundTripped = Convert.ToUInt64(
            document.RootElement.GetProperty("ImageBase").GetString()![2..], 16);

        Assert.Equal(kernelAddress, roundTripped);
    }

    [Fact]
    public void NormalizeValue_EmitsWideIntegersInOrderPreservingWidth()
    {
        var low = Assert.IsType<string>(Subject.NormalizeValue(9_007_199_254_740_993UL, depth: 0));
        var high = Assert.IsType<string>(Subject.NormalizeValue(18_446_735_279_590_735_872UL, depth: 0));

        // Range matching in SQL compares these as text, so width must be constant and
        // lexicographic order must match numeric order.
        Assert.Equal(low.Length, high.Length);
        Assert.True(string.CompareOrdinal(low, high) < 0);
    }

    [Fact]
    public void NormalizeValue_EmitsWideNegativeIntegersAsDecimalText()
    {
        var normalized = Assert.IsType<string>(Subject.NormalizeValue(-9_007_199_254_740_993L, depth: 0));

        Assert.Equal("-9007199254740993", normalized);
    }
}
