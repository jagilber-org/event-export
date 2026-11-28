using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text.Json;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("The ETL memory probe requires Windows.");
    return 2;
}

if (args.Length is < 1 or > 2 ||
    (args.Length == 2 &&
     (!double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedTargetGiB) ||
      !double.IsFinite(parsedTargetGiB) ||
      parsedTargetGiB <= 0)))
{
    Console.Error.WriteLine("Usage: EtlMemoryProbe <EventExport.dll> [target-gib]");
    return 2;
}

var applicationPath = Path.GetFullPath(args[0]);
if (!File.Exists(applicationPath))
{
    Console.Error.WriteLine($"Application was not found: {applicationPath}");
    return 2;
}

var targetGiB = args.Length == 2
    ? double.Parse(args[1], CultureInfo.InvariantCulture)
    : 2.05;
var targetBytes = checked((long)(targetGiB * 1024 * 1024 * 1024));
var testDirectory = Path.Combine(Path.GetTempPath(), $"nettrace-inspect-memory-{Guid.NewGuid():N}");
Directory.CreateDirectory(testDirectory);

try
{
    var tracePath = Path.Combine(testDirectory, "large-synthetic.etl");
    var outputPath = Path.Combine(testDirectory, "summary.txt");
    var capturedEvents = CreateTrace(tracePath, targetBytes);
    var traceBytes = new FileInfo(tracePath).Length;

    var startInfo = new ProcessStartInfo(
        "dotnet",
        $"\"{applicationPath}\" \"{tracePath}\" --provider {LargeEventSource.ProviderName} --event Blob --format summary --output \"{outputPath}\"")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };

    using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start EventExport.");
    var standardOutputTask = process.StandardOutput.ReadToEndAsync();
    var standardErrorTask = process.StandardError.ReadToEndAsync();
    var stopwatch = Stopwatch.StartNew();
    var peakWorkingSetBytes = 0L;

    while (!process.WaitForExit(50))
    {
        peakWorkingSetBytes = Math.Max(peakWorkingSetBytes, process.PeakWorkingSet64);
    }

    peakWorkingSetBytes = Math.Max(peakWorkingSetBytes, process.PeakWorkingSet64);
    stopwatch.Stop();
    var standardOutput = await standardOutputTask;
    var standardError = await standardErrorTask;

    var result = new
    {
        targetGiB,
        traceBytes,
        traceGiB = traceBytes / 1024d / 1024d / 1024d,
        capturedEvents,
        exitCode = process.ExitCode,
        elapsedSeconds = stopwatch.Elapsed.TotalSeconds,
        peakWorkingSetBytes,
        peakWorkingSetMiB = peakWorkingSetBytes / 1024d / 1024d,
        summary = File.Exists(outputPath) ? File.ReadAllText(outputPath) : null,
        standardOutput,
        standardError
    };

    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    return process.ExitCode;
}
finally
{
    Directory.Delete(testDirectory, recursive: true);
}

static long CreateTrace(string tracePath, long targetBytes)
{
    using var eventSource = new LargeEventSource();
    using var session = new TraceEventSession(
        $"EventExportMemoryProbe-{Guid.NewGuid():N}",
        tracePath,
        TraceEventSessionOptions.Create)
    {
        BufferSizeMB = 256,
        MaximumFileMB = checked((int)Math.Ceiling(targetBytes / 1024d / 1024d) + 512),
        StopOnDispose = true
    };

    session.EnableProvider(eventSource.Guid, TraceEventLevel.Verbose);
    if (!SpinWait.SpinUntil(eventSource.IsEnabled, TimeSpan.FromSeconds(5)))
    {
        throw new InvalidOperationException("The synthetic ETW provider did not become enabled.");
    }

    var payload = new byte[48 * 1024];
    new Random(42).NextBytes(payload);
    var emitted = 0L;

    do
    {
        for (var index = 0; index < 1_000; index++)
        {
            eventSource.Blob(emitted, payload);
            emitted++;
        }

        session.Flush();
    }
    while (new FileInfo(tracePath).Length < targetBytes);

    return emitted;
}

[EventSource(Name = ProviderName)]
internal sealed class LargeEventSource : EventSource
{
    public const string ProviderName = "EventExport-MemoryProbe";

    [Event(1, Level = EventLevel.Informational)]
    public void Blob(long sequence, byte[] payload)
    {
        WriteEvent(1, sequence, payload);
    }
}
