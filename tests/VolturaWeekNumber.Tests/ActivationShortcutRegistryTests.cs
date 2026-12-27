using VolturaWeekNumber.Features.Settings;
using VolturaWeekNumber.Platform;
using Xunit;

namespace VolturaWeekNumber.Tests;

public sealed class ActivationShortcutRegistryTests
{
    private static readonly ActivationShortcut Week = new(false, true, false, false, 0x57);
    private static readonly ActivationShortcut Calendar = new(false, true, true, false, 0x43);
    private static readonly ActivationShortcut Replacement = new(false, true, true, false, 0x59);

    [Fact]
    public void BlockedStartupKeyDoesNotPreventEditingTheOtherShortcut()
    {
        var api = new TestApi { BlockedKey = 0x57 };
        using var registry = new ActivationShortcutRegistry(42, api);

        registry.Configure(Week, Calendar);
        Assert.False(registry.ProcessMessage(0x4100));
        Assert.True(registry.TryReplaceAll(Week, Replacement));
        Assert.Equal(0x59u, api.Active[0x4101]);
        api.BlockedKey = 0;
        registry.Configure(Week, Replacement);
        Assert.True(registry.ProcessMessage(0x4100));
    }

    [Fact]
    public void FailedUnregisterDoesNotPretendAShortcutWasCleared()
    {
        var api = new TestApi { LockedId = 0x4100 };
        using var registry = new ActivationShortcutRegistry(42, api);

        registry.Configure(Week, Calendar);
        Assert.False(registry.TryReplace(ActivationTarget.WeekNumber, null));
        Assert.True(registry.ProcessMessage(0x4100));
        Assert.False(registry.TryReplaceAll(null, null));
        Assert.True(registry.ProcessMessage(0x4101));
        api.LockedId = 0;
        Assert.True(registry.TryReplaceAll(null, null));
        Assert.Empty(api.Active);
    }

    [Fact]
    public void DialogCannotReportAKeyAsAvailableWhenProbeCleanupFails()
    {
        var api = new TestApi { LockedId = 0x4102 };
        using var registry = new ActivationShortcutRegistry(42, api);

        Assert.False(registry.IsAvailable(ActivationTarget.WeekNumber, Week));
        api.LockedId = 0;
        Assert.True(registry.IsAvailable(ActivationTarget.WeekNumber, Week));
        Assert.Empty(api.Active);
    }

    [Fact]
    public void LateHotkeyMessageCannotReopenAClosedWindow()
    {
        var api = new TestApi();
        using var registry = new ActivationShortcutRegistry(42, api);

        registry.Configure(Week, Calendar);
        registry.Dispose();
        Assert.False(registry.ProcessMessage(0x4101));
        Assert.Empty(api.Active);
    }

    internal sealed class TestApi : IHotKeyApi
    {
        internal uint BlockedKey { get; set; }
        internal int LockedId { get; set; }
        internal Dictionary<int, uint> Active { get; } = [];

        public bool Register(nint window, int id, uint modifiers, uint virtualKey) =>
            virtualKey != BlockedKey && !Active.ContainsValue(virtualKey) && Active.TryAdd(id, virtualKey);

        public bool Unregister(nint window, int id) => id != LockedId && Active.Remove(id);
    }
}
