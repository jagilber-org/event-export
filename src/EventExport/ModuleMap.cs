using System.Globalization;
using Microsoft.Diagnostics.Tracing;

internal enum ModuleSource
{
    Load,
    Rundown
}

// Kernel modules report payload ProcessId 0 and are addressable from every process;
// user-mode modules are only meaningful within their own process.
internal sealed class ModuleInterval
{
    public required int ProcessId { get; init; }
    public required ulong ImageBase { get; init; }
    public required ulong ImageSize { get; init; }
    public required string FileName { get; init; }
    public required long Checksum { get; init; }
    public required long TimeDateStamp { get; init; }
    public required ModuleSource Source { get; init; }

    // Null means the bound is outside the retained window rather than zero.
    public double? LoadRelativeMs { get; set; }
    public double? UnloadRelativeMs { get; set; }

    public bool IsKernel => ProcessId == 0;
    public ulong ImageEnd => ImageBase + ImageSize;

    public bool Covers(int processId, ulong address, double relativeMs)
    {
        if (!IsKernel && processId != ProcessId)
        {
            return false;
        }

        if (address < ImageBase || address >= ImageEnd)
        {
            return false;
        }

        // An address can be reused by a later load, so the frame's own time decides.
        return (LoadRelativeMs is null || relativeMs >= LoadRelativeMs.Value)
            && (UnloadRelativeMs is null || relativeMs < UnloadRelativeMs.Value);
    }
}

internal sealed class ModuleMap
{
    private readonly List<ModuleInterval> _intervals = [];
    private readonly Dictionary<(int ProcessId, ulong ImageBase), List<ModuleInterval>> _byBase = [];
    private ModuleInterval[] _kernelByBase = [];
    private Dictionary<int, ModuleInterval[]> _processByBase = [];
    private ulong _widestImage;
    private bool _indexed;

    public IReadOnlyList<ModuleInterval> Intervals => _intervals;

    public void Observe(TraceEvent traceEvent)
    {
        var eventName = traceEvent.EventName;
        if (!eventName.StartsWith("Image/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!TryGetAddress(traceEvent.PayloadByName("ImageBase"), out var imageBase))
        {
            return;
        }

        var processId = ToInt32(traceEvent.PayloadByName("ProcessId"));
        var key = (processId, imageBase);

        if (eventName.EndsWith("/UnLoad", StringComparison.OrdinalIgnoreCase))
        {
            if (_byBase.TryGetValue(key, out var candidates))
            {
                for (var index = candidates.Count - 1; index >= 0; index--)
                {
                    if (candidates[index].UnloadRelativeMs is null)
                    {
                        candidates[index].UnloadRelativeMs = traceEvent.TimeStampRelativeMSec;
                        return;
                    }
                }
            }

            return;
        }

        var isRundown = eventName.EndsWith("/DCEnd", StringComparison.OrdinalIgnoreCase)
            || eventName.EndsWith("/DCStart", StringComparison.OrdinalIgnoreCase);
        if (!isRundown && !eventName.EndsWith("/Load", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        TryGetAddress(traceEvent.PayloadByName("ImageSize"), out var imageSize);
        var interval = new ModuleInterval
        {
            ProcessId = processId,
            ImageBase = imageBase,
            ImageSize = imageSize,
            FileName = Convert.ToString(traceEvent.PayloadByName("FileName"), CultureInfo.InvariantCulture) ?? string.Empty,
            Checksum = ToInt64(traceEvent.PayloadByName("ImageChecksum")),
            TimeDateStamp = ToInt64(traceEvent.PayloadByName("TimeDateStamp")),
            Source = isRundown ? ModuleSource.Rundown : ModuleSource.Load,
            // Rundown describes a module already loaded before the retained window.
            LoadRelativeMs = isRundown ? null : traceEvent.TimeStampRelativeMSec
        };

        _intervals.Add(interval);
        _indexed = false;
        if (!_byBase.TryGetValue(key, out var existing))
        {
            existing = [];
            _byBase[key] = existing;
        }

        existing.Add(interval);
    }

    internal void Add(ModuleInterval interval)
    {
        var key = (interval.ProcessId, interval.ImageBase);
        _intervals.Add(interval);
        _indexed = false;
        if (!_byBase.TryGetValue(key, out var existing))
        {
            existing = [];
            _byBase[key] = existing;
        }

        existing.Add(interval);
    }

    public ModuleInterval? Resolve(int processId, ulong address, double relativeMs)
    {
        if (!_indexed)
        {
            BuildIndex();
        }

        var best = ResolveWithin(_kernelByBase, processId, address, relativeMs);
        if (_processByBase.TryGetValue(processId, out var owned))
        {
            var candidate = ResolveWithin(owned, processId, address, relativeMs);
            if (candidate is not null && (best is null || candidate.ImageSize < best.ImageSize))
            {
                best = candidate;
            }
        }

        return best;
    }

    // Frame resolution runs once per stack frame, so a linear scan over every interval
    // is not viable; bases are sorted per scope and searched.
    private void BuildIndex()
    {
        _kernelByBase = _intervals.Where(interval => interval.IsKernel)
            .OrderBy(interval => interval.ImageBase)
            .ToArray();
        _processByBase = _intervals.Where(interval => !interval.IsKernel)
            .GroupBy(interval => interval.ProcessId)
            .ToDictionary(group => group.Key, group => group.OrderBy(interval => interval.ImageBase).ToArray());
        _widestImage = _intervals.Count == 0 ? 0 : _intervals.Max(interval => interval.ImageSize);
        _indexed = true;
    }

    private ModuleInterval? ResolveWithin(
        ModuleInterval[] sorted,
        int processId,
        ulong address,
        double relativeMs)
    {
        var low = 0;
        var high = sorted.Length - 1;
        var start = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (sorted[middle].ImageBase <= address)
            {
                start = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        ModuleInterval? best = null;
        for (var index = start; index >= 0; index--)
        {
            var interval = sorted[index];

            // Bases are descending from here, so nothing further back can still contain
            // the address once the gap exceeds the widest image observed.
            if (address - interval.ImageBase > _widestImage)
            {
                break;
            }

            if (interval.Covers(processId, address, relativeMs)
                && (best is null || interval.ImageSize < best.ImageSize))
            {
                best = interval;
            }
        }

        return best;
    }

    internal static bool TryGetAddress(object? value, out ulong address)
    {
        switch (value)
        {
            case ulong unsigned:
                address = unsigned;
                return true;
            case long signed:
                address = unchecked((ulong)signed);
                return true;
            case uint unsigned32:
                address = unsigned32;
                return true;
            case int signed32:
                address = unchecked((ulong)(long)signed32);
                return true;
            case string text when text.StartsWith("0x", StringComparison.OrdinalIgnoreCase):
                return ulong.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
            case string text:
                return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out address);
            default:
                address = 0;
                return false;
        }
    }

    private static int ToInt32(object? value) =>
        value is null ? 0 : (int)(ToInt64(value) & 0xFFFFFFFF);

    private static long ToInt64(object? value)
    {
        try
        {
            return value is null ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }
}
