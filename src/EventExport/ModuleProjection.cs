using System.Globalization;
using Microsoft.Diagnostics.Tracing;

internal static partial class EventExport
{
    private static int InspectModules(
        Options options,
        TraceEventDispatcher source,
        OutputTarget outputTarget,
        BoundedTextWriter output)
    {
        var map = new ModuleMap();
        var canceled = false;

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            canceled = true;
            source.StopProcessing();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            source.Dynamic.All += map.Observe;
            source.Process();
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }

        if (canceled)
        {
            output.Flush();
            Console.Error.WriteLine(FormattableString.Invariant(
                $"Modules={map.Intervals.Count} Emitted=0 Truncated=True Canceled=True EventsLost={source.EventsLost}"));
            Console.Error.WriteLine("Canceled output was not committed.");
            return 130;
        }

        output.WriteLine("processId,imageBase,imageEnd,imageSize,fileName,source,loadRelativeMs,unloadRelativeMs,checksum,timeDateStamp");

        var emitted = 0;
        foreach (var interval in map.Intervals)
        {
            if (options.MaxEvents > 0 && emitted >= options.MaxEvents)
            {
                break;
            }

            WriteModuleRow(output, interval);
            emitted++;
        }

        output.Flush();
        outputTarget.Commit();
        Console.Error.WriteLine(FormattableString.Invariant(
            $"Modules={map.Intervals.Count} Emitted={emitted} Truncated={emitted < map.Intervals.Count} Canceled=False EventsLost={source.EventsLost}"));

        if (source.EventsLost > 0)
        {
            Console.Error.WriteLine(FormattableString.Invariant(
                $"Warning: the trace reports {source.EventsLost} lost events; results may be incomplete."));
        }

        return 0;
    }

    // Every address is fixed-width hex so range comparisons stay valid as text.
    private static void WriteModuleRow(TextWriter output, ModuleInterval interval)
    {
        var values = new[]
        {
            interval.ProcessId.ToString(CultureInfo.InvariantCulture),
            FormatWideInteger(interval.ImageBase),
            FormatWideInteger(interval.ImageEnd),
            interval.ImageSize.ToString(CultureInfo.InvariantCulture),
            interval.FileName,
            interval.Source == ModuleSource.Rundown ? "rundown" : "load",
            interval.LoadRelativeMs?.ToString("F3", CultureInfo.InvariantCulture) ?? string.Empty,
            interval.UnloadRelativeMs?.ToString("F3", CultureInfo.InvariantCulture) ?? string.Empty,
            interval.Checksum.ToString(CultureInfo.InvariantCulture),
            interval.TimeDateStamp.ToString(CultureInfo.InvariantCulture)
        };

        output.WriteLine(string.Join(',', values.Select(EscapeCsv)));
    }

    // Rundown arrives at the end of a trace, so the module map cannot be complete until
    // the whole file has been read; frame resolution therefore needs a second pass.
    private static int InspectFrames(Options options)
    {
        var map = new ModuleMap();
        using (var mapSource = CreateTraceSource(options))
        {
            mapSource.Dynamic.All += map.Observe;
            mapSource.Process();
        }

        using var source = CreateTraceSource(options);
        using var outputTarget = OutputTarget.Create(options);
        using var output = new BoundedTextWriter(outputTarget.Writer, options.MaxOutputBytes);

        var stacks = 0L;
        var frames = 0L;
        var resolved = 0L;
        var emitted = 0L;
        var canceled = false;

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            canceled = true;
            source.StopProcessing();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            output.WriteLine("stackKey,stackProcess,stackThread,relativeMs,frameIndex,address,moduleName,offset");

            source.Dynamic.All += traceEvent =>
            {
                if (!traceEvent.EventName.StartsWith("StackWalk/", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var stackProcess = ToInt32(traceEvent.PayloadByName("StackProcess"));
                var stackThread = ToInt32(traceEvent.PayloadByName("StackThread"));
                var stackKey = traceEvent.PayloadByName("EventTimeStamp");

                // The payload timestamp is a raw QPC value, so the stack event's own
                // trace-relative time is used to scope the module lookup.
                var relativeMs = traceEvent.TimeStampRelativeMSec;
                stacks++;

                var names = traceEvent.PayloadNames;
                for (var index = 0; index < names.Length; index++)
                {
                    if (!TryGetFrameIndex(names[index], out var frameIndex))
                    {
                        continue;
                    }

                    if (!ModuleMap.TryGetAddress(traceEvent.PayloadValue(index), out var address) || address == 0)
                    {
                        continue;
                    }

                    frames++;
                    var module = map.Resolve(stackProcess, address, relativeMs);
                    if (module is not null)
                    {
                        resolved++;
                    }

                    if (options.MaxEvents > 0 && emitted >= options.MaxEvents)
                    {
                        continue;
                    }

                    WriteFrameRow(output, stackKey, stackProcess, stackThread, relativeMs, frameIndex, address, module);
                    emitted++;
                }
            };

            source.Process();
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }

        output.Flush();
        if (canceled)
        {
            Console.Error.WriteLine(FormattableString.Invariant(
                $"Stacks={stacks} Frames={frames} Resolved={resolved} Emitted={emitted} Truncated=True Canceled=True EventsLost={source.EventsLost}"));
            Console.Error.WriteLine("Canceled output was not committed.");
            return 130;
        }

        outputTarget.Commit();
        Console.Error.WriteLine(FormattableString.Invariant(
            $"Modules={map.Intervals.Count} Stacks={stacks} Frames={frames} Resolved={resolved} Emitted={emitted} Truncated={frames > emitted} Canceled=False EventsLost={source.EventsLost}"));

        if (source.EventsLost > 0)
        {
            Console.Error.WriteLine(FormattableString.Invariant(
                $"Warning: the trace reports {source.EventsLost} lost events; results may be incomplete."));
        }

        return 0;
    }

    internal static bool TryGetFrameIndex(string payloadName, out int frameIndex)
    {
        frameIndex = 0;
        if (!payloadName.StartsWith("Stack", StringComparison.Ordinal))
        {
            return false;
        }

        var digits = payloadName.AsSpan(5);
        return digits.Length > 0
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out frameIndex);
    }

    private static void WriteFrameRow(
        TextWriter output,
        object? stackKey,
        int stackProcess,
        int stackThread,
        double relativeMs,
        int frameIndex,
        ulong address,
        ModuleInterval? module)
    {
        var values = new[]
        {
            Convert.ToString(stackKey, CultureInfo.InvariantCulture) ?? string.Empty,
            stackProcess.ToString(CultureInfo.InvariantCulture),
            stackThread.ToString(CultureInfo.InvariantCulture),
            relativeMs.ToString("F3", CultureInfo.InvariantCulture),
            frameIndex.ToString(CultureInfo.InvariantCulture),
            FormatWideInteger(address),
            module?.FileName ?? string.Empty,
            module is null ? string.Empty : (address - module.ImageBase).ToString(CultureInfo.InvariantCulture)
        };

        output.WriteLine(string.Join(',', values.Select(EscapeCsv)));
    }

    private static int ToInt32(object? value)
    {
        try
        {
            return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }
}
