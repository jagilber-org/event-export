using System.Diagnostics.Tracing;
using System.Text.Json;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace EventExportTool.Tests;

public sealed class EtlIntegrationTests
{
    [Fact]
    public void Run_ParsesSyntheticEtlAsSummaryAndJsonl()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var testDirectory = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-etl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);

        try
        {
            var tracePath = Path.Combine(testDirectory, "synthetic.etl");
            CreateSyntheticTrace(tracePath);
            var originalTraceBytes = File.ReadAllBytes(tracePath);

            var summaryPath = Path.Combine(testDirectory, "summary.txt");
            var summaryExitCode = EventExport.Run(
            [
                tracePath,
                "--provider", SyntheticEventSource.ProviderName,
                "--event", "Sample",
                "--format", "summary",
                "--output", summaryPath
            ]);

            Assert.Equal(0, summaryExitCode);
            var summary = File.ReadAllText(summaryPath);
            Assert.Contains("Matched events: 2", summary, StringComparison.Ordinal);
            Assert.Contains(SyntheticEventSource.ProviderName, summary, StringComparison.Ordinal);
            Assert.Contains("Sample", summary, StringComparison.Ordinal);

            var jsonlPath = Path.Combine(testDirectory, "events.jsonl");
            var jsonlExitCode = EventExport.Run(
            [
                tracePath,
                "--provider", SyntheticEventSource.ProviderName,
                "--event", "Sample",
                "--payload", "eventId=27",
                "--format", "jsonl",
                "--output", jsonlPath
            ]);

            Assert.Equal(0, jsonlExitCode);
            var jsonLine = Assert.Single(File.ReadLines(jsonlPath));
            using var document = JsonDocument.Parse(jsonLine);
            var record = document.RootElement;
            Assert.Equal(SyntheticEventSource.ProviderName, record.GetProperty("Provider").GetString());
            Assert.Equal("Sample", record.GetProperty("Event").GetString());
            Assert.Equal(27, record.GetProperty("Payload").GetProperty("eventId").GetInt32());
            Assert.Equal("first", record.GetProperty("Payload").GetProperty("message").GetString());

            var unlimitedPath = Path.Combine(testDirectory, "unlimited.jsonl");
            var unlimitedExitCode = EventExport.Run(
            [
                tracePath,
                "--provider", SyntheticEventSource.ProviderName,
                "--event", "Sample",
                "--format", "jsonl",
                "--max-events", "0",
                "--max-output-bytes", "0",
                "--output", unlimitedPath
            ]);

            Assert.Equal(0, unlimitedExitCode);
            Assert.Equal(2, File.ReadLines(unlimitedPath).Count());

            var limitedOutputPath = Path.Combine(testDirectory, "limited.jsonl");
            var limitedExitCode = EventExport.Run(
            [
                tracePath,
                "--provider", SyntheticEventSource.ProviderName,
                "--event", "Sample",
                "--format", "jsonl",
                "--max-output-bytes", "1024",
                "--output", limitedOutputPath
            ]);

            Assert.Equal(3, limitedExitCode);
            Assert.False(File.Exists(limitedOutputPath));
            Assert.Equal(originalTraceBytes, File.ReadAllBytes(tracePath));
            Assert.Empty(Directory.EnumerateFiles(testDirectory, ".*.tmp"));
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    [Fact]
    public void Run_ProjectsSyntheticModuleAndStackEvents()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Path.Combine(Path.GetTempPath(), $"event-export-modules-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var trace = Path.Combine(directory, "modules.etl");
            CreateSyntheticTrace(trace, includeStack: true);
            var modules = Path.Combine(directory, "modules.csv");
            Assert.Equal(0, EventExport.Run([trace, "--format", "modules", "--output", modules]));
            var moduleRows = File.ReadAllLines(modules);
            Assert.Equal(3, moduleRows.Length);
            Assert.StartsWith("processId,imageBase,imageEnd,imageSize,fileName,source,", moduleRows[0]);
            Assert.Contains(",synthetic.dll,load,", moduleRows[1]);
            Assert.Contains(",existing.dll,rundown,,", moduleRows[2]);

            var limitedModules = Path.Combine(directory, "limited-modules.csv");
            Assert.Equal(0, EventExport.Run(
                [trace, "--format", "modules", "--max-events", "1", "--output", limitedModules]));
            Assert.Equal(2, File.ReadAllLines(limitedModules).Length);

            var frames = Path.Combine(directory, "frames.csv");
            Assert.Equal(0, EventExport.Run([trace, "--format", "frames", "--output", frames]));
            var frameRows = File.ReadAllLines(frames);
            Assert.Equal(3, frameRows.Length);
            Assert.Equal("stackKey,stackProcess,stackThread,relativeMs,frameIndex,address,moduleName,offset",
                frameRows[0]);
            Assert.Contains(",1,0x0000000000100100,synthetic.dll,256", frameRows[1]);
            Assert.EndsWith(",2,0x0000000000200000,,", frameRows[2]);

            var limitedFrames = Path.Combine(directory, "limited-frames.csv");
            Assert.Equal(0, EventExport.Run(
                [trace, "--format", "frames", "--max-events", "1", "--output", limitedFrames]));
            Assert.Equal(2, File.ReadAllLines(limitedFrames).Length);
            Assert.Empty(Directory.EnumerateFiles(directory, ".*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void CreateSyntheticTrace(string tracePath, bool includeStack = false)
    {
        using var eventSource = new SyntheticEventSource();
        using var session = new TraceEventSession(
            $"EventExportTests-{Guid.NewGuid():N}",
            tracePath,
            TraceEventSessionOptions.Create)
        {
            StopOnDispose = true
        };

        session.EnableProvider(eventSource.Guid, TraceEventLevel.Verbose);
        Assert.True(SpinWait.SpinUntil(eventSource.IsEnabled, TimeSpan.FromSeconds(5)));
        eventSource.Sample(27, "first");
        eventSource.Sample(28, new string('x', 2_048));
        if (includeStack)
        {
            eventSource.ImageLoad();
            eventSource.StackWalk();
            eventSource.ImageUnload();
            eventSource.ImageRundown();
        }
        session.Flush();
    }

    [EventSource(Name = ProviderName)]
    private sealed class SyntheticEventSource : EventSource
    {
        public const string ProviderName = "EventExport-Tests";

        [Event(1, Level = EventLevel.Informational)]
        public void Sample(int eventId, string message)
        {
            WriteEvent(1, eventId, message);
        }

        [NonEvent]
        public void ImageLoad() => Write("Image/Load", new
        {
            ImageBase = 0x100000UL,
            ImageSize = 0x1000UL,
            ProcessId = Environment.ProcessId,
            FileName = "synthetic.dll",
            ImageChecksum = 1,
            TimeDateStamp = 1
        });

        [NonEvent]
        public void StackWalk() => Write("StackWalk/Stack", new
        {
            StackProcess = Environment.ProcessId,
            StackThread = Environment.CurrentManagedThreadId,
            EventTimeStamp = 1L,
            Stack1 = 0x100100UL,
            Stack2 = 0x200000UL
        });

        [NonEvent]
        public void ImageUnload() => Write("Image/UnLoad", new
        {
            ImageBase = 0x100000UL,
            ProcessId = Environment.ProcessId
        });

        [NonEvent]
        public void ImageRundown() => Write("Image/DCEnd", new
        {
            ImageBase = 0x300000UL,
            ImageSize = 0x1000UL,
            ProcessId = Environment.ProcessId,
            FileName = "existing.dll",
            ImageChecksum = 2,
            TimeDateStamp = 2
        });
    }
}
