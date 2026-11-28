namespace EventExportTool.Tests;

// Reports Windows-only tests as Skipped elsewhere instead of letting an early return
// show them as Passed.
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requires Windows (Windows Event Log API).";
        }
    }
}
