using System.Drawing;
using System.Drawing.Imaging;

namespace TarkovApp.TaskScreens.Tests;

public sealed class SyntheticScreenTests
{
    private static readonly string[] ObjectiveTexts =
    [
        "Locate the specified stash spot on Woods",
        "Locate the specified stash spot on Customs",
        "Stash the first Propane tank (5L)",
        "Stash the second Propane tank (5L)",
    ];

    private static readonly List<KnownQuest> Known = new[]
        {
            "Burning Rubber", "Gifts from Tarkov", "Top Secret", "Our Own Land", "Invasive Therapy", "Thirsty - Delivery",
            "The Punisher - Part 4", "Health Care Privacy - Part 6",
        }
        .Select(name => new KnownQuest(
            name,
            name,
            name == "Thirsty - Delivery" ? ObjectiveTexts.Select(t => new KnownObjective(t, t)).ToList() : []))
        .ToList();

    private static readonly DrawnRow[] List =
    [
        new("Burning Rubber", "Ground Zero", 0),
        new("Gifts from Tarkov", "Lighthouse", 0.01),
        new("Top Secret", "Any location", 0.5),
        new("Our Own Land", "Lighthouse", 2.0 / 3),
        new("Invasive Therapy", "Woods", 0.99),
        new("The Punisher - Part 4", "Customs", 1),
        new("Honest Review", "Shoreline", 0.07),
    ];

    [Theory]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    [InlineData(3440, 1440)]
    public async Task Every_row_is_read_with_its_percentage(int width, int height)
    {
        var screen = new SyntheticScreen { Width = width, Height = height, Rows = List };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.True(result.IsTaskScreen, result.NotRecognised);
        Assert.Equal(List.Select(r => r.Name), result.Rows.Select(r => r.Name));
        Assert.Equal(new int?[] { 0, 1, 50, 66, 99, 100, 7 }, result.Rows.Select(r => r.Percent));
        Assert.Equal(List.Select(r => r.Location), result.Rows.Select(r => r.Location!));
        Assert.All(result.Rows, r => Assert.Equal("active!", r.Status));
        Assert.All(result.Rows.Take(6), r => Assert.Equal(TextMatch.Matched, r.Match));
        Assert.Equal(TextMatch.Unknown, result.Rows[6].Match);
        Assert.Null(result.Rows[6].QuestId);
        Assert.All(result.Rows, r => Assert.False(r.Opened));
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public async Task Rows_cut_off_at_either_end_are_skipped()
    {
        var rows = Enumerable.Range(0, 3).SelectMany(_ => List).Take(12).ToList();

        var result = await TaskScreenReader.ReadAsync(new SyntheticScreen { Scroll = 60, Rows = rows }.Render(), Known);

        // The first row is 60 pixels under the header; the tenth reaches past the end of the list.
        Assert.Equal(rows.Skip(1).Take(8).Select(r => r.Name), result.Rows.Select(r => r.Name));
        Assert.Equal(2, result.Skipped.Count);
        Assert.All(result.Skipped, s => Assert.Equal(SkipReason.CutOff, s.Reason));
    }

    [Theory]
    [InlineData(2560, 1440)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public async Task The_opened_quest_reports_its_ticks(int width, int height)
    {
        var screen = new SyntheticScreen
        {
            Width = width,
            Height = height,
            Rows =
            [
                new("Top Secret", "Lighthouse", 0),
                new("Thirsty - Delivery", "Any location", 2.0 / 3)
                {
                    Selected = true,
                    Objectives =
                    [
                        new(ObjectiveTexts[0], true),
                        new(ObjectiveTexts[2], true),
                        new(ObjectiveTexts[1], false),
                    ],
                },
            ],
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal(["Top Secret", "Thirsty - Delivery"], result.Rows.Select(r => r.Name));
        Assert.Equal(new int?[] { 0, 66 }, result.Rows.Select(r => r.Percent));
        Assert.False(result.Rows[0].Opened);
        Assert.Empty(result.Rows[0].Objectives);
        var opened = result.Rows[1];
        Assert.True(opened.Opened);
        Assert.Equal([ObjectiveTexts[0], ObjectiveTexts[2], ObjectiveTexts[1]], opened.Objectives.Select(o => o.ObjectiveId!));
        Assert.Equal([true, true, false], opened.Objectives.Select(o => o.Done));
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public async Task A_tick_and_a_bar_colour_that_disagree_are_not_trusted()
    {
        var screen = new SyntheticScreen
        {
            Rows =
            [
                new("Thirsty - Delivery", "Any location", 0.25)
                {
                    Selected = true,
                    Objectives =
                    [
                        new(ObjectiveTexts[0], true) { BlueBar = false },
                        new(ObjectiveTexts[2], false) { BlueBar = true },
                        new(ObjectiveTexts[1], false),
                    ],
                },
            ],
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal([ObjectiveTexts[1]], result.Rows[0].Objectives.Select(o => o.ObjectiveId!));
        Assert.Equal(2, result.Skipped.Count(s => s.Reason == SkipReason.TickUnclear));
    }

    [Fact]
    public async Task Objectives_whose_quest_row_is_off_screen_are_skipped()
    {
        var screen = new SyntheticScreen
        {
            Scroll = 200,
            Rows =
            [
                new("Thirsty - Delivery", "Any location", 0.25)
                {
                    Selected = true,
                    Objectives = [new(ObjectiveTexts[0], true), new(ObjectiveTexts[1], false)],
                },
                new("Top Secret", "Lighthouse", 0),
            ],
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.True(result.IsTaskScreen, result.NotRecognised);
        Assert.All(result.Rows, r => Assert.Empty(r.Objectives));
        Assert.Equal(["Top Secret"], result.Rows.Select(r => r.Name));
        Assert.Equal(2, result.Skipped.Count(s => s.Reason == SkipReason.QuestRowNotVisible));
    }

    [Fact]
    public async Task Objective_lines_whose_bars_are_not_seen_are_listed_as_skipped()
    {
        var screen = new SyntheticScreen
        {
            Rows =
            [
                new("Thirsty - Delivery", "Any location", 0.25)
                {
                    Selected = true,
                    Objectives =
                    [
                        new(ObjectiveTexts[0], true),
                        new(ObjectiveTexts[2], false) { Bar = false },
                        new(ObjectiveTexts[1], false),
                    ],
                },
            ],
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal([ObjectiveTexts[0]], result.Rows[0].Objectives.Select(o => o.ObjectiveId!));
        Assert.Equal(2, result.Skipped.Count);
        Assert.All(result.Skipped, s => Assert.Equal(SkipReason.RowOutlineUnclear, s.Reason));
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("complete")]
    [InlineData("active")]
    public async Task A_status_word_in_the_description_is_not_taken_for_a_missed_row(string word)
    {
        var screen = new SyntheticScreen
        {
            Rows =
            [
                new("Thirsty - Delivery", "Any location", 0.25)
                {
                    Selected = true,
                    Remark = word,
                    Objectives = [new(ObjectiveTexts[0], true)],
                },
            ],
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal(["Thirsty - Delivery"], result.Rows.Select(r => r.Name));
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public async Task A_row_whose_outline_is_broken_is_listed_as_skipped()
    {
        var screen = new SyntheticScreen { Rows = [List[0], List[2] with { Torn = true }, List[3]] };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal(["Burning Rubber", "Our Own Land"], result.Rows.Select(r => r.Name));
        Assert.Contains(result.Skipped, s => s is { Reason: SkipReason.RowOutlineUnclear, Text: "Top Secret" });
    }

    [Fact]
    public async Task A_missing_progress_bar_gives_no_percentage_rather_than_zero()
    {
        var screen = new SyntheticScreen { Rows = [List[0], List[2] with { Progress = null }, List[3]] };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.Equal(new int?[] { 0, null, 66 }, result.Rows.Select(r => r.Percent));
        var skipped = Assert.Single(result.Skipped);
        Assert.Equal((SkipReason.ProgressBarNotRead, "Top Secret"), (skipped.Reason, skipped.Text));
    }

    [Fact]
    public async Task A_quest_is_not_taken_for_its_sibling_or_its_namesake()
    {
        var screen = new SyntheticScreen { Rows = [new("The Punisher - Part 5", "Customs", 0.5), new("Battery Change", "Woods", 0)] };
        var known = new List<KnownQuest>
        {
            new("part4", "The Punisher - Part 4", []),
            new("bear", "Battery Change", []),
            new("usec", "Battery Change", []),
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), known);

        Assert.Equal(TextMatch.Unknown, result.Rows[0].Match);
        Assert.Equal("The Punisher - Part 5", result.Rows[0].Name);
        Assert.Equal(TextMatch.Unclear, result.Rows[1].Match);
        Assert.All(result.Rows, r => Assert.Null(r.QuestId));
    }

    [Fact]
    public async Task A_table_with_other_headers_is_not_a_tasks_screen()
    {
        // Such as the list of kills after a raid, which has a "Status" column too.
        var screen = new SyntheticScreen
        {
            Headers = ["Task", "Location", "Status"],
            Rows = List,
        };

        var result = await TaskScreenReader.ReadAsync(screen.Render(), Known);

        Assert.False(result.IsTaskScreen);
        Assert.NotNull(result.NotRecognised);
        Assert.Empty(result.Rows);
        Assert.Empty(result.Skipped);
    }

    [Fact]
    public async Task Blank_and_noisy_pictures_are_not_tasks_screens()
    {
        var noise = new Random(1);
        var bytes = new byte[1280 * 720 * 4];
        noise.NextBytes(bytes);

        Assert.False((await TaskScreenReader.ReadAsync(PixelImage.Blank(2560, 1440, 3), Known)).IsTaskScreen);
        Assert.False((await TaskScreenReader.ReadAsync(PixelImage.Blank(8, 8, 200), Known)).IsTaskScreen);
        Assert.False((await TaskScreenReader.ReadAsync(new PixelImage(1280, 720, bytes), Known)).IsTaskScreen);
    }

    [Fact]
    public async Task A_picture_file_is_read_and_left_as_it_was()
    {
        // Next to the test binaries, which are on the same drive as the code.
        var file = Path.Combine(AppContext.BaseDirectory, $"synthetic-{Guid.NewGuid():N}.png");
        try
        {
            using (var bitmap = new SyntheticScreen { Rows = [List[2]] }.Draw())
            {
                bitmap.Save(file, ImageFormat.Png);
            }

            var bytes = await File.ReadAllBytesAsync(file);
            var written = File.GetLastWriteTimeUtc(file);

            var result = await TaskScreenReader.ReadAsync(file, Known);

            Assert.Equal(50, Assert.Single(result.Rows).Percent);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(file));
            Assert.Equal(written, File.GetLastWriteTimeUtc(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_file_that_is_not_a_picture_is_an_error_and_not_an_answer()
    {
        var file = Path.Combine(AppContext.BaseDirectory, $"broken-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllTextAsync(file, "not a picture");

            await Assert.ThrowsAsync<InvalidDataException>(() => TaskScreenReader.ReadAsync(file, Known));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
