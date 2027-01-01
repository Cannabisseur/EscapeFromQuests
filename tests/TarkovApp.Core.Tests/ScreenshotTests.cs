using System.Globalization;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class ScreenshotTests
{
    [Fact]
    public void Reads_position_heading_and_time_from_the_name()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("hr-HR");
        try
        {
            Assert.True(ScreenshotReader.TryParse(
                @"C:\x\2026-03-01[18-05]_-12.34, 1.50, 250.00_0.00000, 0.70711, 0.00000, 0.70711_13.62 (4).png",
                out var position));

            Assert.Equal((-12.34, 1.5, 250.0), (position.X, position.Y, position.Z));
            Assert.Equal(new DateTime(2026, 3, 1, 18, 5, 0), position.TakenLocal);
            Assert.Equal(4, position.Number);
            Assert.Equal(90, position.Yaw, 2);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("2023-01-05[09-07]_1.0, 2.0, 3.0_0.0, -0.7, 0.0, 0.7 (0).png", 270)]
    [InlineData("2023-01-05[09-07]_1.0, 2.0, 3.0_0.0, 0.0, 0.0, 1.0.png", 0)]
    [InlineData("2023-01-05[09-07]_1.0, 2.0, 3.0_0.0, 1.0, 0.0, 0.0_1.5 (12).png", 180)]
    public void Reads_older_and_shorter_names(string name, double yaw)
    {
        Assert.True(ScreenshotReader.TryParse(name, out var position));
        Assert.Equal(yaw, position.Yaw, 1);
    }

    [Theory]
    [InlineData("2026-03-01[18-05] (0).png")]
    [InlineData("2026-03-01[18-05]_1.0, 2.0 (0).png")]
    [InlineData("2026-13-01[18-05]_1.0, 2.0, 3.0_0.0, 0.0, 0.0, 1.0 (0).png")]
    [InlineData("holiday.png")]
    [InlineData("2026-03-01[18-05]_1.0, 2.0, 3.0_0.0, 0.0, 0.0, 1.0 (0).jpg")]
    public void Refuses_names_without_a_position(string name)
    {
        Assert.False(ScreenshotReader.TryParse(name, out var position));
        Assert.Null(position);
    }

    [Fact]
    public void Watcher_reports_only_new_screenshots_with_a_position()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        var seen = new List<Screenshot>();
        const string old = "2026-03-01[18-00]_1.0, 2.0, 3.0_0.0, 0.0, 0.0, 1.0 (0).png";
        const string fresh = "2026-03-01[18-05]_4.0, 5.0, 6.0_0.0, 0.0, 0.0, 1.0 (1).png";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, old), string.Empty);
            using var watcher = ScreenshotWatcher.Watch(folder, seen.Add, TimeSpan.FromHours(1));

            File.WriteAllText(Path.Combine(folder, fresh), string.Empty);
            File.WriteAllText(Path.Combine(folder, "2026-03-01[18-05] (2).png"), string.Empty);
            watcher.Poll();
            watcher.Poll();

            var shot = Assert.Single(seen);
            Assert.Equal((fresh, 4.0), (shot.FileName, shot.Position.X));
            Assert.InRange(shot.WrittenAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Watcher_waits_for_the_folder_to_appear()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        var seen = new List<Screenshot>();
        using var watcher = ScreenshotWatcher.Watch(folder, seen.Add, TimeSpan.FromHours(1));
        watcher.Poll();
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "2026-03-01[18-05]_4.0, 5.0, 6.0_0.0, 0.0, 0.0, 1.0 (0).png"), string.Empty);
            watcher.Poll();

            Assert.Single(seen);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
