namespace EventExportTool.Tests;

public sealed class ModuleMapTests
{
    private static ModuleInterval Interval(
        int processId,
        ulong imageBase,
        ulong imageSize,
        string fileName,
        double? load,
        double? unload,
        ModuleSource source = ModuleSource.Load) => new()
        {
            ProcessId = processId,
            ImageBase = imageBase,
            ImageSize = imageSize,
            FileName = fileName,
            Checksum = 0,
            TimeDateStamp = 0,
            Source = source,
            LoadRelativeMs = load,
            UnloadRelativeMs = unload
        };

    [Fact]
    public void Resolve_MatchesKernelModuleFromAnyProcess()
    {
        var map = new ModuleMap();
        map.Add(Interval(0, 0xFFFFF8006C600000, 0x1047000, "ntoskrnl.exe", null, null, ModuleSource.Rundown));

        var resolved = map.Resolve(processId: 4242, address: 0xFFFFF8006C912FE0, relativeMs: 500);

        Assert.NotNull(resolved);
        Assert.Equal("ntoskrnl.exe", resolved.FileName);
    }

    [Fact]
    public void Resolve_ScopesUserModuleToItsOwnProcess()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "app.dll", 0, null));

        Assert.NotNull(map.Resolve(1000, 0x7FFE0100, 500));
        Assert.Null(map.Resolve(1001, 0x7FFE0100, 500));
    }

    [Fact]
    public void Resolve_UsesFrameTimeWhenAnAddressRangeIsRecycled()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "first.dll", 0, 100));
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "second.dll", 200, null));

        Assert.Equal("first.dll", map.Resolve(1000, 0x7FFE0100, 50)?.FileName);
        Assert.Equal("second.dll", map.Resolve(1000, 0x7FFE0100, 300)?.FileName);
        // The range is genuinely unmapped between the unload and the next load.
        Assert.Null(map.Resolve(1000, 0x7FFE0100, 150));
    }

    [Fact]
    public void Resolve_TreatsRundownAsLoadedBeforeTheRetainedWindow()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "early.dll", null, null, ModuleSource.Rundown));

        Assert.NotNull(map.Resolve(1000, 0x7FFE0000, 0));
        Assert.NotNull(map.Resolve(1000, 0x7FFEFFFF, 999_999));
    }

    [Fact]
    public void Resolve_ExcludesAddressesOutsideTheImageRange()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "app.dll", 0, null));

        Assert.NotNull(map.Resolve(1000, 0x7FFE0000, 10));
        Assert.NotNull(map.Resolve(1000, 0x7FFEFFFF, 10));
        Assert.Null(map.Resolve(1000, 0x7FFDFFFF, 10));
        // The end bound is exclusive.
        Assert.Null(map.Resolve(1000, 0x7FFF0000, 10));
    }

    [Fact]
    public void Resolve_PrefersTheTightestEnclosingRange()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x20000, "outer.dll", 0, null));
        map.Add(Interval(1000, 0x7FFE0000, 0x1000, "inner.dll", 0, null));

        Assert.Equal("inner.dll", map.Resolve(1000, 0x7FFE0500, 10)?.FileName);
    }

    [Theory]
    [InlineData("0xFFFFF8006C912FE0", 18_446_735_279_437_983_712UL)]
    [InlineData("0x0000000000000010", 16UL)]
    [InlineData("140737070301184", 140_737_070_301_184UL)]
    public void TryGetAddress_ParsesHexAndDecimalText(string text, ulong expected)
    {
        Assert.True(ModuleMap.TryGetAddress(text, out var address));
        Assert.Equal(expected, address);
    }

    [Fact]
    public void TryGetAddress_AcceptsNativeNumericPayloadTypes()
    {
        Assert.True(ModuleMap.TryGetAddress(140_737_070_301_184L, out var signed));
        Assert.Equal(140_737_070_301_184UL, signed);

        Assert.True(ModuleMap.TryGetAddress(18_446_735_279_437_983_712UL, out var unsigned));
        Assert.Equal(18_446_735_279_437_983_712UL, unsigned);
    }

    [Fact]
    public void TryGetAddress_RejectsUnusableValues()
    {
        Assert.False(ModuleMap.TryGetAddress(null, out _));
        Assert.False(ModuleMap.TryGetAddress("not-an-address", out _));
    }

    [Theory]
    [InlineData("Stack1", 1)]
    [InlineData("Stack9", 9)]
    [InlineData("Stack32", 32)]
    public void TryGetFrameIndex_AcceptsNumberedFrames(string name, int expected)
    {
        Assert.True(EventExport.TryGetFrameIndex(name, out var frameIndex));
        Assert.Equal(expected, frameIndex);
    }

    [Theory]
    // StackProcess and StackThread share the prefix but are identity fields, not frames.
    [InlineData("StackProcess")]
    [InlineData("StackThread")]
    [InlineData("Stack")]
    [InlineData("EventTimeStamp")]
    [InlineData("stack1")]
    public void TryGetFrameIndex_RejectsNonFramePayloadNames(string name)
    {
        Assert.False(EventExport.TryGetFrameIndex(name, out _));
    }

    [Fact]
    public void Resolve_StaysCorrectAfterIntervalsAreAddedPostIndex()
    {
        var map = new ModuleMap();
        map.Add(Interval(1000, 0x7FFE0000, 0x10000, "first.dll", 0, null));
        Assert.Equal("first.dll", map.Resolve(1000, 0x7FFE0100, 10)?.FileName);

        // The sorted index must be rebuilt rather than served stale.
        map.Add(Interval(1000, 0x7FFE0000, 0x1000, "tighter.dll", 0, null));
        Assert.Equal("tighter.dll", map.Resolve(1000, 0x7FFE0100, 10)?.FileName);
    }
}
