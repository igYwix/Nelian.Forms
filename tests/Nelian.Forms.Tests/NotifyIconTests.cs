using Xunit;

namespace Nelian.Forms.Tests;

[Collection("dispatcher")]
public class NotifyIconTests
{
    public NotifyIconTests() => UiDispatcher.InlineForTests = true;

    [Fact]
    public void TrayIcon_AddsClicksAndRemoves()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var tray = new NotifyIcon("tray") { Text = "Nelian.Forms test" };
        int clicks = 0, doubles = 0;
        tray.Click += (_, _) => clicks++;
        tray.DoubleClick += (_, _) => doubles++;
        Assert.False(tray.IsInTray);
        tray.Visible = true;
        Assert.True(tray.IsInTray);
        tray.SimulateMouse(0x202);
        tray.SimulateMouse(0x203);
        Assert.Equal((1, 1), (clicks, doubles));
        tray.ShowBalloonTip(1000, "Title", "Text");
        tray.Visible = false;
        Assert.False(tray.IsInTray);
    }
}
