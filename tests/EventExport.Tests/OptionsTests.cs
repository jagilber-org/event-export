using System.Reflection;

namespace EventExportTool.Tests;

public sealed class OptionsTests : IDisposable
{
    private readonly string _tracePath = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-{Guid.NewGuid():N}.nettrace");

    public OptionsTests()
    {
        File.WriteAllBytes(_tracePath, []);
    }

    [Fact]
    public void Parse_AcceptsDocumentedFiltersAndBounds()
    {
        var options = Options.Parse(
        [
            _tracePath,
            "--format", "jsonl",
            "--provider", "Logging",
            "--event", "FormattedMessage",
            "--payload", "EventId=27",
            "--from-ms", "1.5",
            "--to-ms", "2.5",
            "--from-sequence", "101",
            "--to-sequence", "200",
            "--max-events", "10",
            "--max-output-bytes", "4096",
            "--no-payload"
        ]);

        Assert.Equal(Path.GetFullPath(_tracePath), options.TracePath);
        Assert.Equal(TraceInputFormat.EventPipe, options.InputFormat);
        Assert.Equal(OutputFormat.Jsonl, options.Format);
        Assert.Equal("Logging", options.Provider);
        Assert.Equal("FormattedMessage", options.Event);
        Assert.Equal(new PayloadFilter("EventId", "27"), Assert.Single(options.PayloadFilters));
        Assert.Equal(1.5, options.FromMs);
        Assert.Equal(2.5, options.ToMs);
        Assert.Equal(101, options.FromSequence);
        Assert.Equal(200, options.ToSequence);
        Assert.Equal(10, options.MaxEvents);
        Assert.Equal(4_096, options.MaxOutputBytes);
        Assert.False(options.IncludePayload);
    }

    [Theory]
    [InlineData("--max-events", "-1")]
    [InlineData("--max-events", "100001")]
    [InlineData("--max-output-bytes", "1023")]
    [InlineData("--max-output-bytes", "1073741825")] // pii-allowlist: numeric upper-bound fixture
    [InlineData("--from-ms", "NaN")]
    [InlineData("--from-sequence", "0")]
    [InlineData("--to-sequence", "9223372036854775808")]
    public void Parse_RejectsOutOfRangeValues(string option, string value)
    {
        Assert.Throws<OptionException>(() => Options.Parse([_tracePath, option, value]));
    }

    [Fact]
    public void Parse_AcceptsZeroAsUnlimitedIngestionLimits()
    {
        var options = Options.Parse(
        [
            _tracePath,
            "--max-events", "0",
            "--max-output-bytes", "0"
        ]);

        Assert.Equal(0, options.MaxEvents);
        Assert.Equal(0, options.MaxOutputBytes);
    }

    [Theory]
    [InlineData("text", nameof(OutputFormat.Text))]
    [InlineData("jsonl", nameof(OutputFormat.Jsonl))]
    [InlineData("csv", nameof(OutputFormat.Csv))]
    [InlineData("summary", nameof(OutputFormat.Summary))]
    [InlineData("modules", nameof(OutputFormat.Modules))]
    [InlineData("frames", nameof(OutputFormat.Frames))]
    [InlineData("payload-fields", nameof(OutputFormat.PayloadFields))]
    [InlineData("payload-summary", nameof(OutputFormat.PayloadSummary))]
    public void Parse_AcceptsEveryAdvertisedFormat(string format, string expected)
    {
        Assert.Equal(expected, Options.Parse([_tracePath, "--format", format]).Format.ToString());
        using var help = new StringWriter();
        Options.PrintHelp(help);
        Assert.Contains(format, help.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_UnsupportedFormatListsEverySupportedFormat()
    {
        var error = Assert.Throws<OptionException>(
            () => Options.Parse([_tracePath, "--format", "unsupported"]));
        using var help = new StringWriter();
        Options.PrintHelp(help);
        var advertised = help.ToString().Split(
            "--format <", StringSplitOptions.None)[1].Split('>')[0].Split('|');
        foreach (var format in advertised)
        {
            Assert.Contains(format, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PrintHelp_UsesInstalledToolCommand()
    {
        using var help = new StringWriter();

        Options.PrintHelp(help);

        Assert.Contains("EventExport", help.ToString(), StringComparison.Ordinal);
        Assert.Contains("dotnet event-export ", help.ToString(), StringComparison.Ordinal);
        Assert.Contains("evtx-system-fields-v1", help.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void PrintHelp_DocumentsEveryHelpAliasAndExitCode()
    {
        using var help = new StringWriter();

        Options.PrintHelp(help);

        foreach (var alias in new[] { "-h", "-?", "--help" })
        {
            Assert.True(Options.Parse([alias]).ShowHelp);
            Assert.Contains(alias, help.ToString(), StringComparison.Ordinal);
        }

        Assert.Contains(
            "Exit codes: 0 completed, 2 invalid arguments, 3 parsing or output failure, 130 canceled.",
            help.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Version_DoesNotRequireInputAndPrintsAssemblyVersion()
    {
        var options = Options.Parse(["--version"]);
        using var output = new StringWriter();

        Options.PrintVersion(output);

        Assert.True(options.ShowVersion);
        var expected = typeof(EventExport).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+', 2)[0];
        Assert.Equal(expected + Environment.NewLine, output.ToString());
    }

    [Fact]
    public void Parse_AcceptsConventionalFormatAndOutputAliases()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"event-export-{Guid.NewGuid():N}.jsonl");

        var options = Options.Parse([_tracePath, "-f", "jsonl", "-o", outputPath]);

        Assert.Equal(OutputFormat.Jsonl, options.Format);
        Assert.Equal(Path.GetFullPath(outputPath), options.OutputPath);
    }

    [Fact]
    public void Parse_RejectsReversedTimeWindow()
    {
        Assert.Throws<OptionException>(
            () => Options.Parse([_tracePath, "--from-ms", "3", "--to-ms", "2"]));
    }

    [Fact]
    public void Parse_RejectsReversedSequenceWindow()
    {
        Assert.Throws<OptionException>(
            () => Options.Parse([_tracePath, "--from-sequence", "3", "--to-sequence", "2"]));
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(150, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void MatchesSequenceRange_UsesInclusiveScannedEventBounds(long sequence, bool expected)
    {
        var options = new Options
        {
            TracePath = _tracePath,
            FromSequence = 100,
            ToSequence = 200,
            Provider = "UnrelatedFilter"
        };

        Assert.Equal(expected, EventExport.MatchesSequenceRange(sequence, options));
    }

    [Fact]
    public void SequenceRange_CombinesWithMaxEvents()
    {
        var options = new Options
        {
            TracePath = _tracePath,
            FromSequence = 3,
            ToSequence = 6,
            MaxEvents = 2
        };
        var emitted = 0L;
        var selected = new List<long>();

        foreach (var sequence in Enumerable.Range(1, 8).Select(value => (long)value))
        {
            if (!EventExport.MatchesSequenceRange(sequence, options) ||
                EventExport.HasReachedRecordLimit(emitted, options))
            {
                continue;
            }

            selected.Add(sequence);
            emitted++;
        }

        Assert.Equal([3L, 4L], selected);
    }

    [Fact]
    public void Parse_AcceptsEtlInput()
    {
        var etlPath = Path.ChangeExtension(_tracePath, ".etl");
        File.Copy(_tracePath, etlPath);
        try
        {
            var options = Options.Parse([etlPath]);

            Assert.Equal(TraceInputFormat.Etw, options.InputFormat);
        }

        finally
        {
            File.Delete(etlPath);
        }
    }

    [Fact]
    public void Parse_AcceptsEvtxInput()
    {
        var evtxPath = Path.ChangeExtension(_tracePath, ".evtx");
        File.Copy(_tracePath, evtxPath);
        try
        {
            var options = Options.Parse([evtxPath]);

            Assert.Equal(TraceInputFormat.Evtx, options.InputFormat);
        }
        finally
        {
            File.Delete(evtxPath);
        }
    }

    [Fact]
    public void CreateTraceSource_RejectsEtlClearlyOutsideWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var options = new Options
        {
            TracePath = "synthetic.etl",
            InputFormat = TraceInputFormat.Etw
        };

        var exception = Assert.Throws<PlatformNotSupportedException>(
            () => EventExport.CreateTraceSource(options));
        Assert.Equal("ETW .etl input requires Windows.", exception.Message);
    }

    [Fact]
    public void Parse_RejectsUnsupportedInputExtension()
    {
        var otherPath = Path.ChangeExtension(_tracePath, ".txt");
        File.Copy(_tracePath, otherPath);
        try
        {
            Assert.Throws<OptionException>(() => Options.Parse([otherPath]));
        }
        finally
        {
            File.Delete(otherPath);
        }
    }

    public void Dispose()
    {
        File.Delete(_tracePath);
    }
}
