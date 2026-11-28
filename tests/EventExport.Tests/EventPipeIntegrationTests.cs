using System.Diagnostics.Tracing;
using System.Text.Json;
using Microsoft.Diagnostics.NETCore.Client;

namespace EventExportTool.Tests;

public sealed class EventPipeIntegrationTests
{
    [Fact]
    public async Task Run_ProjectsGeneratedEventPipeTraceAndPreservesAtomicOutput()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"event-export-pipe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var trace = Path.Combine(directory, "synthetic.nettrace");
            await CreateTrace(trace);
            var original = File.ReadAllBytes(trace);

            string Export(string format, params string[] args)
            {
                var output = Path.Combine(directory, $"{format}-{Guid.NewGuid():N}.txt");
                Assert.Equal(0, EventExport.Run(
                    [trace, "--provider", SyntheticPipeSource.ProviderName, "--event", "Sample",
                        "--format", format, "--output", output, .. args]));
                return File.ReadAllText(output);
            }

            var jsonl = Export("jsonl", "--payload", "eventId=27");
            using var document = JsonDocument.Parse(Assert.Single(
                jsonl.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
            var record = document.RootElement;
            Assert.Equal(SyntheticPipeSource.ProviderName, record.GetProperty("Provider").GetString());
            Assert.Equal(27, record.GetProperty("Payload").GetProperty("eventId").GetInt32());
            Assert.Equal("first", record.GetProperty("Payload").GetProperty("message").GetString());

            Assert.Contains("Matched events: 2", Export("summary"));
            Assert.Contains("Payload=", Export("text"));
            Assert.Contains(SyntheticPipeSource.ProviderName, Export("text"));
            var csv = Export("csv", "--payload-column", "eventId");
            Assert.Contains("payload_eventId", csv.Split('\n')[0]);
            Assert.Contains(",27", csv);

            var fields = Export("payload-fields", "--payload", "eventId=27");
            Assert.StartsWith("sequence,key,value,numericValue", fields);
            Assert.Contains(",eventId,27,27", fields);
            var manifest = Export("payload-summary");
            Assert.StartsWith("key,eventCount,matchedEvents,coverage,emptyCount,integerSafe", manifest);
            Assert.Contains("eventId,2,2,1.000000,0,1", manifest);
            Assert.Contains("message,2,2,1.000000,0,0", manifest);

            var filtered = Export("jsonl", "--contains", "first", "--max-events", "1");
            Assert.Single(filtered.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            var limited = Path.Combine(directory, "limited.jsonl");
            Assert.Equal(3, EventExport.Run(
                [trace, "--format", "jsonl", "--provider", SyntheticPipeSource.ProviderName,
                    "--max-output-bytes", "1024", "--output", limited]));
            Assert.False(File.Exists(limited));
            Assert.Equal(original, File.ReadAllBytes(trace));
            Assert.Empty(Directory.EnumerateFiles(directory, ".*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task CreateTrace(string tracePath)
    {
        using var eventSource = new SyntheticPipeSource();
        var client = new DiagnosticsClient(Environment.ProcessId);
        using var session = client.StartEventPipeSession(
            [new EventPipeProvider(SyntheticPipeSource.ProviderName, EventLevel.Verbose)], requestRundown: false);
        await using var file = new FileStream(tracePath, FileMode.CreateNew, FileAccess.Write);
        var copy = session.EventStream.CopyToAsync(file);
        try
        {
            Assert.True(SpinWait.SpinUntil(eventSource.IsEnabled, TimeSpan.FromSeconds(10)));
            eventSource.Sample(27, "first");
            eventSource.Sample(28, new string('x', 2_048));
        }
        finally
        {
            session.Stop();
        }

        await copy.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [EventSource(Name = ProviderName)]
    private sealed class SyntheticPipeSource : EventSource
    {
        public const string ProviderName = "EventExport-Pipe-Tests";

        [Event(1, Level = EventLevel.Informational)]
        public void Sample(int eventId, string message) => WriteEvent(1, eventId, message);
    }
}
