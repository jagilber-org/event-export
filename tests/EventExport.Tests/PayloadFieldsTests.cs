using Subject = global::EventExport;

namespace EventExportTool.Tests;

public sealed class PayloadFieldsTests : IDisposable
{
    private readonly string _tracePath = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-{Guid.NewGuid():N}.nettrace");

    public PayloadFieldsTests()
    {
        File.WriteAllBytes(_tracePath, []);
    }

    [Fact]
    public void Parse_AcceptsPayloadFormats()
    {
        Assert.Equal(OutputFormat.PayloadFields, Options.Parse([_tracePath, "--format", "payload-fields"]).Format);
        Assert.Equal(OutputFormat.PayloadSummary, Options.Parse([_tracePath, "--format", "payload-summary"]).Format);
    }

    [Fact]
    public void Parse_RejectsUnknownFormat()
    {
        Assert.Throws<OptionException>(() => Options.Parse([_tracePath, "--format", "payload"]));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-2147024809, "-2147024809")] // pii-allowlist: HRESULT E_ACCESSDENIED (0x80070005) as a signed integer
    [InlineData(9648, "9648")]
    public void NumericText_EmitsIntegersAsInvariantDecimal(int value, string expected)
    {
        Assert.Equal(expected, Subject.NumericText(value));
    }

    [Fact]
    public void NumericText_EmitsUnsignedValuesWithinSignedRange()
    {
        Assert.Equal("4096", Subject.NumericText(4096UL));
    }

    // A wide integer normalizes to hex text, so a numeric cell would have to
    // truncate it; empty keeps range predicates from matching a wrong value.
    [Fact]
    public void NumericText_IsEmptyForValuesAboveSignedRange()
    {
        Assert.Equal(string.Empty, Subject.NumericText(0xFFFFF8000C1D2000UL));
    }

    [Fact]
    public void NumericText_IsEmptyForNonNumericValues()
    {
        Assert.Equal(string.Empty, Subject.NumericText(null));
        Assert.Equal(string.Empty, Subject.NumericText("AJRouter"));
        Assert.Equal(string.Empty, Subject.NumericText(true));
        Assert.Equal(string.Empty, Subject.NumericText(Guid.Empty));
    }

    [Fact]
    public void NumericText_EmitsRealsAsInvariantDecimal()
    {
        Assert.Equal("1234.5", Subject.NumericText(1234.5));
    }

    [Fact]
    public void FormatPayloadValue_MatchesPromotedColumnFormatting()
    {
        Assert.Equal(string.Empty, Subject.FormatPayloadValue(null));
        Assert.Equal("AJRouter", Subject.FormatPayloadValue("AJRouter"));
        Assert.Equal("true", Subject.FormatPayloadValue(true));
        Assert.Equal("false", Subject.FormatPayloadValue(false));
        Assert.Equal("4096", Subject.FormatPayloadValue(4096));
        Assert.Equal("[1,2,3]", Subject.FormatPayloadValue(new[] { 1, 2, 3 }));
    }

    // The side-table value column and a promoted column must never disagree,
    // because both are read from the same normalized payload entry.
    [Fact]
    public void FormatPayloadValue_AgreesWithFormatPayloadColumn()
    {
        var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ImageBase"] = Subject.NormalizeValue(0xFFFFF8000C1D2000UL, 0),
            ["ReturnCode"] = 0,
            ["ProcessName"] = string.Empty
        };

        foreach (var key in payload.Keys)
        {
            Assert.Equal(
                Subject.FormatPayloadColumn(payload, key),
                Subject.FormatPayloadValue(payload[key]));
        }
    }

    [Fact]
    public void FormatPayloadValue_PreservesNormalizedWideIntegerText()
    {
        var normalized = Subject.NormalizeValue(0xFFFFF8000C1D2000UL, 0);

        Assert.Equal("0xFFFFF8000C1D2000", Subject.FormatPayloadValue(normalized));
        Assert.Equal(string.Empty, Subject.NumericText(normalized));
    }

    public void Dispose()
    {
        if (File.Exists(_tracePath))
        {
            File.Delete(_tracePath);
        }
    }
}

public sealed class PayloadFieldStatsTests
{
    [Fact]
    public void Observe_CountsEveryPresentField()
    {
        var stats = new PayloadFieldStats();
        stats.Observe(1);
        stats.Observe(null);
        stats.Observe("text");

        Assert.Equal(3, stats.EventCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Observe_TreatsNullAndEmptyStringAsEmpty(object? value)
    {
        var stats = new PayloadFieldStats();
        stats.Observe(value);

        Assert.Equal(1, stats.EmptyCount);
    }

    [Fact]
    public void Observe_DoesNotCountPopulatedValuesAsEmpty()
    {
        var stats = new PayloadFieldStats();
        stats.Observe(0);
        stats.Observe(" ");

        Assert.Equal(0, stats.EmptyCount);
    }

    [Fact]
    public void IntegerSafe_IsTrueForIntegralTypes()
    {
        foreach (var value in new object[] { (sbyte)1, (byte)2, (short)3, (ushort)4, 5, 6u, 7L, 8UL })
        {
            var stats = new PayloadFieldStats();
            stats.Observe(value);

            Assert.True(stats.IntegerSafe);
        }
    }

    // A finite real inside the safe range is numeric but not an integer, and storing it
    // as INTEGER would lose the fraction silently.
    [Theory]
    [InlineData(1234.5)]
    [InlineData(1234.0)]
    public void IntegerSafe_IsFalseForReals(double value)
    {
        var stats = new PayloadFieldStats();
        stats.Observe(value);

        Assert.False(stats.IntegerSafe);
    }

    [Fact]
    public void IntegerSafe_IsFalseForNonIntegralKinds()
    {
        foreach (var value in new object[] { true, "123", "0xFFFFF8000C1D2000", 1.5m, Guid.Empty, new[] { 1, 2 } })
        {
            var stats = new PayloadFieldStats();
            stats.Observe(value);

            Assert.False(stats.IntegerSafe);
        }
    }

    [Fact]
    public void IntegerSafe_AcceptsTheInclusiveSafeBounds()
    {
        var upper = new PayloadFieldStats();
        upper.Observe(9_007_199_254_740_991L);
        var lower = new PayloadFieldStats();
        lower.Observe(-9_007_199_254_740_991L);

        Assert.True(upper.IntegerSafe);
        Assert.True(lower.IntegerSafe);
    }

    [Fact]
    public void IntegerSafe_RejectsValuesOutsideTheSafeBounds()
    {
        var above = new PayloadFieldStats();
        above.Observe(9_007_199_254_740_992L);
        var below = new PayloadFieldStats();
        below.Observe(-9_007_199_254_740_992L);
        var wide = new PayloadFieldStats();
        wide.Observe(ulong.MaxValue);

        Assert.False(above.IntegerSafe);
        Assert.False(below.IntegerSafe);
        Assert.False(wide.IntegerSafe);
    }

    [Fact]
    public void IntegerSafe_IsFalseOnceAnyValueIsNotIntegral()
    {
        var stats = new PayloadFieldStats();
        stats.Observe(1);
        stats.Observe(2);
        stats.Observe("text");
        stats.Observe(3);

        Assert.False(stats.IntegerSafe);
    }

    // Empty values carry no type evidence, so they must not flip the verdict either way.
    [Fact]
    public void IntegerSafe_IgnoresEmptyValuesWhenOtherEvidenceExists()
    {
        var stats = new PayloadFieldStats();
        stats.Observe(null);
        stats.Observe(1);
        stats.Observe(string.Empty);

        Assert.True(stats.IntegerSafe);
        Assert.Equal(2, stats.EmptyCount);
    }

    // Absence of evidence is not safety; an always-empty field must not claim INTEGER.
    [Fact]
    public void IntegerSafe_IsFalseWhenNoValueWasEverPopulated()
    {
        var stats = new PayloadFieldStats();
        stats.Observe(null);
        stats.Observe(string.Empty);

        Assert.False(stats.IntegerSafe);
        Assert.Equal(2, stats.EventCount);
    }

    [Fact]
    public void IntegerSafe_IsFalseBeforeAnyObservation()
    {
        Assert.False(new PayloadFieldStats().IntegerSafe);
    }
}
