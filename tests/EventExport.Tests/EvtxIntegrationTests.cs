using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace EventExportTool.Tests;

public sealed class EvtxIntegrationTests
{
    [Fact]
    public void ParseEvtxPayload_PreservesXmlAndRepeatedEventData()
    {
        const string xml = """
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <System xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><EventID>42</EventID></System>
              <EventData>
                <Data Name="Code">123</Data>
                <Data Name="Code">456</Data>
                <Data>unnamed</Data>
              </EventData>
              <UserData><Custom><Value>preserved</Value></Custom></UserData>
            </Event>
            """;

        var payload = EventExport.ParseEvtxPayload(xml);

        Assert.Equal(xml, payload["eventXml"]);
        Assert.Equal("123", payload["EventData/Code"]);
        Assert.Equal("456", payload["EventData/Code#2"]);
        Assert.Equal("unnamed", payload["EventData/Data3"]);
        Assert.Equal(4, payload.Count);
    }

    [Fact]
    public void ParseEvtxPayload_RejectsEntitiesAndInvalidDocuments()
    {
        Assert.Throws<XmlException>(() => EventExport.ParseEvtxPayload(
            "<!DOCTYPE Event [<!ENTITY x 'secret'>]><Event>&x;</Event>"));
        Assert.Throws<InvalidDataException>(() => EventExport.ParseEvtxPayload("<Events/>"));
    }

    [Fact]
    public void ParseEvtxPayload_BoundsFieldsAndMarksTruncation()
    {
        var fields = string.Concat(Enumerable.Range(0, 1_024)
            .Select(index => $"<Data Name=\"Field{index}\">{index}</Data>"));

        var payload = EventExport.ParseEvtxPayload($"<Event><EventData>{fields}</EventData></Event>");

        Assert.Equal(1_021, payload.Count);
        Assert.Contains("retained=1019", payload["<truncated>"]?.ToString());
        Assert.Equal("1018", payload["EventData/Field1018"]);
        Assert.False(payload.ContainsKey("EventData/Field1019"));
    }

    [Fact]
    public void ParseEvtxPayload_EnforcesExactXmlSizeLimit()
    {
        var atLimit = "<Event>" +
            new string('x', EventExport.MaxEvtxXmlChars - "<Event></Event>".Length) +
            "</Event>";
        var tooLarge = atLimit.Insert(7, "x");

        var payload = EventExport.ParseEvtxPayload(atLimit);

        Assert.Contains("<truncated; original chars=", payload["eventXml"]?.ToString());
        Assert.Throws<InvalidDataException>(() => EventExport.ParseEvtxPayload(tooLarge));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void Run_ProjectsEvtxAndKeepsOutputAtomic()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-evtx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var input = Path.Combine(directory, "recent.evtx");
            using (var reader = new EventLogReader(
                new EventLogQuery("Application", PathType.LogName) { ReverseDirection = true }))
            using (var latest = reader.ReadEvent())
            {
                Assert.NotNull(latest);
                var recordId = latest.RecordId;
                Assert.NotNull(recordId);
                using var export = Process.Start(new ProcessStartInfo
                {
                    FileName = "wevtutil.exe",
                    ArgumentList =
                    {
                        "epl", "Application", input,
                        $"/q:*[System[EventRecordID >= {Math.Max(1, recordId.Value - 2)}]]"
                    },
                    UseShellExecute = false
                });
                Assert.NotNull(export);
                Assert.True(export.WaitForExit(30_000), "EVTX export timed out.");
                Assert.Equal(0, export.ExitCode);
            }

            var inputBytes = File.ReadAllBytes(input);
            var jsonl = Path.Combine(directory, "records.jsonl");
            Assert.Equal(0, EventExport.Run(
                [input, "--format", "jsonl", "--max-events", "1", "--output", jsonl]));
            using var document = JsonDocument.Parse(Assert.Single(File.ReadLines(jsonl)));
            var record = document.RootElement;
            using var sourceReader = new EventLogReader(new EventLogQuery(input, PathType.FilePath));
            using var sourceRecord = sourceReader.ReadEvent();
            Assert.NotNull(sourceRecord);
            var payload = record.GetProperty("Payload");
            Assert.Equal(1, record.GetProperty("Sequence").GetInt64());
            Assert.StartsWith("EventId/", record.GetProperty("Event").GetString());
            Assert.Contains("<Event", payload.GetProperty("eventXml").GetString());
            Assert.True(payload.GetProperty("recordId").GetInt64() > 0);
            Assert.NotNull(sourceRecord.Level);
            Assert.Equal(sourceRecord.Level.Value, payload.GetProperty("level").GetByte());
            Assert.Equal(JsonSerializer.Serialize(sourceRecord.Task), payload.GetProperty("task").GetRawText());
            Assert.Equal(JsonSerializer.Serialize(sourceRecord.Version), payload.GetProperty("version").GetRawText());
            Assert.Equal(JsonSerializer.Serialize(sourceRecord.Qualifiers), payload.GetProperty("qualifiers").GetRawText());
            // Oracle is the record's own XML, not the formatter under test.
            var xmlKeywords = XDocument.Parse(sourceRecord.ToXml()).Descendants()
                .Single(element => element.Name.LocalName == "Keywords").Value;
            var keywordsText = payload.GetProperty("keywords").GetString();
            Assert.NotNull(keywordsText);
            Assert.Matches("^0x[0-9A-F]{16}$", keywordsText);
            Assert.Equal(
                ulong.Parse(xmlKeywords[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                ulong.Parse(keywordsText[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            Assert.Equal(sourceRecord.ProviderId?.ToString("D"), payload.GetProperty("providerId").GetString());
            Assert.Equal(sourceRecord.UserId?.Value, payload.GetProperty("userId").GetString());
            foreach (var name in new[] { "levelDisplayName", "taskDisplayName", "opcodeDisplayName" })
            {
                Assert.Contains(payload.GetProperty(name).ValueKind, new[] { JsonValueKind.String, JsonValueKind.Null });
            }

            Assert.Contains(payload.GetProperty("keywordsDisplayNames").ValueKind,
                new[] { JsonValueKind.Array, JsonValueKind.Null });
            Assert.Equal(JsonValueKind.Null, record.GetProperty("ProcessorNumber").ValueKind);

            var filteredPayload = Path.Combine(directory, "filtered-payload.jsonl");
            Assert.Equal(0, EventExport.Run(
                [input, "--format", "jsonl",
                    "--payload", $"recordId={record.GetProperty("Payload").GetProperty("recordId").GetInt64()}",
                    "--no-payload", "--output", filteredPayload]));
            using var filteredDocument = JsonDocument.Parse(Assert.Single(File.ReadLines(filteredPayload)));
            Assert.Empty(filteredDocument.RootElement.GetProperty("Payload").EnumerateObject());

            var csv = Path.Combine(directory, "records.csv");
            Assert.Equal(0, EventExport.Run(
                [input, "--format", "csv", "--max-events", "1", "--payload-column", "level",
                    "--payload-column", "task", "--output", csv]));
            Assert.Contains("threadId,processorNumber,activityId", File.ReadLines(csv).First());
            Assert.EndsWith(",payload_level,payload_task", File.ReadLines(csv).First());
            // The record is compared at the end of the file, not on its first physical line: a
            // rendered message can contain line breaks, which CSV keeps inside one quoted field,
            // so the trailing payload columns sit on the record's last line. --max-events 1
            // guarantees the file holds exactly one record after the header.
            Assert.EndsWith(
                $",{sourceRecord.Level.Value},{sourceRecord.Task}",
                File.ReadAllText(csv).TrimEnd('\r', '\n'));

            var summary = Path.Combine(directory, "summary.txt");
            Assert.Equal(0, EventExport.Run(
                [input, "--format", "summary", "--from-sequence", "1", "--to-sequence", "1",
                    "--output", summary]));
            Assert.Contains("Matched events: 1", File.ReadAllText(summary));

            var scannedCount = 0;
            using (var counter = new EventLogReader(new EventLogQuery(input, PathType.FilePath)))
            {
                while (counter.ReadEvent() is { } counted)
                {
                    counted.Dispose();
                    scannedCount++;
                }
            }

            var missing = record.GetProperty("FormattedMessage").ValueKind == JsonValueKind.Null ? 1 : 0;
            var diagnostics = RunCli(input, "--format", "summary", "--from-sequence", "1", "--to-sequence", "1");
            Assert.Equal(
                [$"Scanned={scannedCount} Matched=1 Emitted=0 Truncated=False Canceled=False EventsLost=0",
                    $"EvtxDiagnostics: MessagesUnrendered={missing}"],
                diagnostics.Take(2));
            Assert.Matches(EvtxSystemFieldsTests.CompletionLinePattern, diagnostics[0]);

            // Unrendered messages are counted over matched records only.
            var unmatched = RunCli(input, "--format", "summary", "--contains", "zzq-no-such-text");
            Assert.Equal(
                [$"Scanned={scannedCount} Matched=0 Emitted=0 Truncated=False Canceled=False EventsLost=0",
                    "EvtxDiagnostics: MessagesUnrendered=0"],
                unmatched);

            var filtered = Path.Combine(directory, "filtered.jsonl");
            Assert.Equal(0, EventExport.Run(
                [input, "--format", "jsonl", "--from-sequence", "2", "--max-events", "1",
                    "--output", filtered]));
            using var second = JsonDocument.Parse(Assert.Single(File.ReadLines(filtered)));
            Assert.Equal(2, second.RootElement.GetProperty("Sequence").GetInt64());

            var limited = Path.Combine(directory, "limited.jsonl");
            Assert.Equal(3, EventExport.Run(
                [input, "--format", "jsonl", "--max-output-bytes", "1024", "--output", limited]));
            Assert.False(File.Exists(limited));
            Assert.Equal(inputBytes, File.ReadAllBytes(input));
            Assert.Empty(Directory.EnumerateFiles(directory, ".*.tmp"));

            Assert.Equal(2, EventExport.Run(
                [input, "--format", "modules", "--output", Path.Combine(directory, "unsupported.csv")]));
            Assert.False(File.Exists(Path.Combine(directory, "unsupported.csv")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Runs the built CLI in a child process and returns its stderr lines. Both pipes are
    // drained concurrently so a full stdout buffer cannot deadlock the child.
    private static string[] RunCli(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(typeof(EventExport).Assembly.Location);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var command = Process.Start(startInfo);
        Assert.NotNull(command);
        var stdout = command.StandardOutput.ReadToEndAsync();
        var stderr = command.StandardError.ReadToEndAsync();
        Assert.True(command.WaitForExit(30_000), "EventExport CLI run timed out.");
        Assert.True(Task.WaitAll([stdout, stderr], 30_000), "EventExport CLI output did not close.");
        Assert.True(command.ExitCode == 0, $"EventExport exited {command.ExitCode}: {stderr.Result}");
        return stderr.Result.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }
}
