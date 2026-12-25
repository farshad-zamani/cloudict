using System;
using System.IO;
using System.Runtime.Versioning;
using Cloudict.Platform.Unix;
using Cloudict.Platform.Windows;
using Microsoft.Win32;
using Xunit;

namespace Cloudict.Core.Tests;

/// <summary>Starting with the computer: the entry each system reads, under a name of the test's own.</summary>
public class AutoStartTests : IDisposable
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly string _name = "CloudictTest-" + Guid.NewGuid().ToString("N");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cloudict-autostart-" + Guid.NewGuid().ToString("N"));
    private readonly string _here = Environment.ProcessPath;

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) new WindowsAutoStart(_name, _here).Set(false);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Windows_starts_it_in_the_tray_and_task_manager_can_switch_it_off()
    {
        if (!OperatingSystem.IsWindows()) return;

        var autoStart = new WindowsAutoStart(_name, _here);
        Assert.False(autoStart.IsEnabled);

        autoStart.Set(true);
        Assert.True(autoStart.IsEnabled);
        using (var run = Registry.CurrentUser.OpenSubKey(Run))
            Assert.Equal($"\"{_here}\" --tray", run.GetValue(_name));

        // As Task Manager does it.
        using (var approved = Registry.CurrentUser.CreateSubKey(Approved))
            approved.SetValue(_name, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, RegistryValueKind.Binary);
        Assert.False(autoStart.IsEnabled);

        autoStart.Set(true);                                        // asked for again in Cloudict
        Assert.True(autoStart.IsEnabled);

        autoStart.Set(false);
        Assert.False(autoStart.IsEnabled);
        using (var run = Registry.CurrentUser.OpenSubKey(Run))
            Assert.Null(run.GetValue(_name));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Windows_entry_follows_an_update_that_moved_the_program()
    {
        if (!OperatingSystem.IsWindows()) return;

        new WindowsAutoStart(_name, @"C:\gone\Cloudict.exe").Set(true);
        new WindowsAutoStart(_name, _here).Refresh();
        using (var run = Registry.CurrentUser.OpenSubKey(Run))
            Assert.Equal($"\"{_here}\" --tray", run.GetValue(_name));

        new WindowsAutoStart(_name, @"C:\another\copy.exe").Refresh();     // the entry works: left alone
        using (var run = Registry.CurrentUser.OpenSubKey(Run))
            Assert.Equal($"\"{_here}\" --tray", run.GetValue(_name));
    }

    [Fact]
    public void Linux_gets_a_desktop_entry()
    {
        var file = Path.Combine(_folder, "autostart", "cloudict.desktop");
        var autoStart = new LinuxAutoStart(_folder, "/opt/cloudict/Cloudict");
        autoStart.Set(false);                                       // nothing there yet
        Assert.False(autoStart.IsEnabled);

        autoStart.Set(true);
        Assert.True(autoStart.IsEnabled);
        var text = File.ReadAllText(file);
        Assert.StartsWith("[Desktop Entry]\nType=Application\n", text);
        Assert.Contains("\nExec=\"/opt/cloudict/Cloudict\" --tray\n", text);

        File.WriteAllText(file, text.Replace("enabled=true", "enabled=false"));     // GNOME's switch
        Assert.False(autoStart.IsEnabled);

        autoStart.Set(false);
        Assert.False(File.Exists(file));
    }
}
