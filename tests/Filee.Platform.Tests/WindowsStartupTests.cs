// Task Manager's StartupApproved verdict on the Run entry (WindowsPlatformServices.StartsWithSystem).

using System.Runtime.Versioning;
using Filee.Platform.Windows;

namespace Filee.Platform.Tests;

[SupportedOSPlatform("windows")]
public sealed class WindowsStartupTests
{
    [Fact]
    public void No_approved_value_means_the_run_entry_decides()
    {
        Assert.True(WindowsPlatformServices.IsStartupApproved(null));
        Assert.True(WindowsPlatformServices.IsStartupApproved(Array.Empty<byte>()));
        Assert.True(WindowsPlatformServices.IsStartupApproved("not binary"));
    }

    [Fact]
    public void Task_manager_off_is_off_and_on_is_on()
    {
        Assert.False(WindowsPlatformServices.IsStartupApproved(new byte[] { 0x03, 0, 0, 0, 1, 2, 3 }));
        Assert.True(WindowsPlatformServices.IsStartupApproved(new byte[] { 0x02, 0, 0, 0, 0, 0, 0 }));
    }

    [Fact]
    public void The_value_written_when_switching_on_reads_as_on()
    {
        // SetStartWithSystem writes this, so toggling back on never inherits Task Manager's stale "off".
        Assert.True(WindowsPlatformServices.IsStartupApproved(WindowsPlatformServices.StartupApprovedOnValue()));
    }
}
