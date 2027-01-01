using TarkovApp.Data.Tests;

namespace TarkovApp.App.Tests;

public sealed class InstallLayoutTests
{
    [Fact]
    public void A_package_keeps_its_data_beside_current_and_any_other_copy_beside_the_program()
    {
        using var root = new TestFolder();
        var current = Directory.CreateDirectory(Path.Combine(root.Path, "current")).FullName;

        // no Update.exe beside it: not a package, whatever the folder is called
        Assert.False(InstallLayout.IsPackaged(current));
        Assert.Equal(Path.Combine(current, "data"), InstallLayout.DataFolder(current));

        File.WriteAllBytes(Path.Combine(root.Path, "Update.exe"), []);
        Assert.True(InstallLayout.IsPackaged(current + Path.DirectorySeparatorChar));
        Assert.Equal(Path.Combine(root.Path, "data"), InstallLayout.DataFolder(current));
        Assert.Equal(Path.Combine(root.Path, "data"), InstallLayout.DataFolder(current + Path.DirectorySeparatorChar));

        // the unpackaged copy (build.ps1) keeps its data where it is
        var publish = Directory.CreateDirectory(Path.Combine(root.Path, "publish")).FullName;
        Assert.Equal(Path.Combine(publish, "data"), InstallLayout.DataFolder(publish));
    }

    [Fact]
    public void Setup_run_over_an_install_carries_the_data_over()
    {
        using var parent = new TestFolder();
        var current = Package(parent.Path, "app");
        var old = Path.Combine(parent.Path, "app.zuTz4rYEBBftqGJb");
        Package(parent.Path, "app.zuTz4rYEBBftqGJb");
        Write(Path.Combine(old, "data", "app.db"), "progress");
        Write(Path.Combine(old, "data", "app.db-wal"), "latest");
        Write(Path.Combine(old, "data", "webview2", "profile"), "ui");
        Write(Path.Combine(old, "data", "guide-pictures", "one.jpg"), "picture");

        InstallLayout.RescueData(current);

        var data = Path.Combine(parent.Path, "app", "data");
        Assert.Equal("progress", File.ReadAllText(Path.Combine(data, "app.db")));
        Assert.Equal("latest", File.ReadAllText(Path.Combine(data, "app.db-wal")));
        Assert.Equal("ui", File.ReadAllText(Path.Combine(data, "webview2", "profile")));
        Assert.Equal("picture", File.ReadAllText(Path.Combine(data, "guide-pictures", "one.jpg")));
        // Setup may still roll back: the old install keeps its database and the player's pictures
        Assert.Equal("progress", File.ReadAllText(Path.Combine(old, "data", "app.db")));
        Assert.Equal("picture", File.ReadAllText(Path.Combine(old, "data", "guide-pictures", "one.jpg")));
    }

    [Theory]
    [InlineData("app.backup")] // a copy the player made
    [InlineData("app.zuTz4rYEBBftqGJb-old")]
    [InlineData("other.zuTz4rYEBBftqGJb")]
    public void Only_the_folder_Setup_set_aside_is_taken_from(string name)
    {
        using var parent = new TestFolder();
        var current = Package(parent.Path, "app");
        Package(parent.Path, name);
        Write(Path.Combine(parent.Path, name, "data", "app.db"), "not ours");

        InstallLayout.RescueData(current);

        Assert.False(Directory.Exists(Path.Combine(parent.Path, "app", "data")));
    }

    [Fact]
    public void Data_that_is_already_there_is_left_alone()
    {
        using var parent = new TestFolder();
        var current = Package(parent.Path, "app");
        Package(parent.Path, "app.zuTz4rYEBBftqGJb");
        Write(Path.Combine(parent.Path, "app.zuTz4rYEBBftqGJb", "data", "app.db"), "old");
        Write(Path.Combine(parent.Path, "app", "data", "app.db"), "new");

        InstallLayout.RescueData(current);

        Assert.Equal("new", File.ReadAllText(Path.Combine(parent.Path, "app", "data", "app.db")));
    }

    private static string Package(string parent, string name)
    {
        Write(Path.Combine(parent, name, "Update.exe"), "");
        return Directory.CreateDirectory(Path.Combine(parent, name, "current")).FullName;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public async Task Progress_survives_an_update()
    {
        using var root = new TestFolder();
        File.WriteAllBytes(Path.Combine(root.Path, "Update.exe"), []);
        var current = Directory.CreateDirectory(Path.Combine(root.Path, "current")).FullName;
        await using var app = await TestApp.StartAsync(
            game => Scenario.Quests(game),
            options => options with { DataFolder = InstallLayout.DataFolder(current) });
        await app.CallAsync("quests.override", new { id = Q.Supplies, status = "complete" });
        await app.CallAsync("settings.set", new { key = "readTaskScreens", value = false });

        // what an update does: "current" goes and a new one takes its place
        Directory.Delete(current, recursive: true);
        Directory.CreateDirectory(current);
        await app.RestartAsync();

        var quest = await app.QuestAsync(Q.Supplies);
        Assert.Equal(("complete", "manual"), (quest.Text("status"), quest.Text("source")));
        Assert.False((await app.CallAsync("app.state")).Flag("readTaskScreens"));
        Assert.True(File.Exists(Path.Combine(root.Path, "data", "app.db")));
    }
}
