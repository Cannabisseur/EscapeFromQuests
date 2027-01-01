using System.Text;
using TarkovApp.Core;

namespace TarkovApp.Core.Tests;

public sealed class IncrementalReadTests : IDisposable
{
    private readonly FakeGame _game = new();

    public void Dispose() => _game.Dispose();

    private FakeSession Script(FakeGame game)
    {
        var session = game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Select("18:00:02");
        session.Create("18:00:03");
        session.Started("18:00:10", Ids.QuestA);
        session.BackendNotification("18:00:11", "new_message", session.Chat("18:00:11", Ids.QuestB, 10));
        session.Enter("18:01:00", "18:02:00", "bigmap", "R1");
        session.Transit("18:02:01", 0);
        session.MatchOver("18:20:00", "bigmap", "R1");
        session.Disconnected("18:20:01");
        session.Select("18:20:10");
        session.Finished("18:20:20", Ids.QuestA);
        return session;
    }

    /// <summary>The logs as they would be after only the first part of every file was written.</summary>
    private static void Truncate(string sourceFolder, string targetFolder, double share)
    {
        foreach (var file in Directory.EnumerateFiles(sourceFolder, "*.log"))
        {
            var bytes = File.ReadAllBytes(file);
            var cut = (int)Math.Round(bytes.Length * share);
            File.WriteAllBytes(Path.Combine(targetFolder, Path.GetFileName(file)), bytes[..cut]);
        }
    }

    [Fact]
    public void A_read_resumed_at_any_byte_gives_the_same_events()
    {
        var whole = Script(_game);
        var expected = _game.Read().Select(e => e.Key).Order().ToList();
        Assert.NotEmpty(expected);

        // cut at many places: inside lines, inside JSON bodies, at line ends
        var longest = Directory.EnumerateFiles(whole.Folder).Max(f => new FileInfo(f).Length);
        var steps = 0;
        for (var at = 0L; at <= longest; at += 29)
        {
            using var copy = new FakeGame();
            var target = Path.Combine(copy.Folder, "Logs", whole.Name);
            Directory.CreateDirectory(target);
            Truncate(whole.Folder, target, (double)at / longest);

            using var store = AppStore.Open(Path.Combine(copy.Folder, "app.db"));
            var reader = new LogReader(new LogReaderOptions { TimeZone = FakeGame.Zone });
            store.Import(reader, copy.Folder);
            Truncate(whole.Folder, target, 1);
            store.Import(reader, copy.Folder);

            Assert.Equal(expected, store.LoadEvents().Select(e => e.Key).Order());
            steps++;
        }

        Assert.True(steps > 20);
    }

    [Fact]
    public void Leaves_an_unfinished_line_and_body_for_the_next_read()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Line("push-notifications", "push-notifications", "18:00:02", "Got notification | ChatMessageReceived");
        session.Raw("push-notifications", "{\r\n  \"type\": \"new_message\",\r\n  \"message\": {\r\n");
        session.Raw("application", "2026-03-01 18:00:03.000|1.4.0.0.1|Info|application|Session mo");
        var reader = FakeGame.Reader();

        var first = reader.ReadNew(_game.Folder, new Dictionary<string, long>()).Single();
        Assert.Single(first.Events);
        var push = first.Positions[session.Name + "/" + Path.GetFileName(session.FilePath("push-notifications"))];
        Assert.Equal(0, push);

        session.Raw("push-notifications", "    \"_id\": \"x1\", \"type\": 10, \"dt\": 1772380802,\r\n");
        session.Raw("push-notifications", $"    \"templateId\": \"{Ids.QuestA} description\"\r\n  }}\r\n}}\r\n");
        session.Raw("application", "de: Regular\r\n");
        var second = reader.ReadNew(_game.Folder, first.Positions).Single();

        Assert.Equal(
            ["quest", "regular"],
            second.Events.Select(e => e is ModeChanged m ? m.Mode : "quest").Order());
        Assert.Equal(new FileInfo(session.FilePath("push-notifications")).Length,
            second.Positions[session.Name + "/" + Path.GetFileName(session.FilePath("push-notifications"))]);
        Assert.Empty(reader.ReadNew(_game.Folder, new Dictionary<string, long>(first.Positions.Concat(second.Positions)
            .GroupBy(p => p.Key).Select(g => g.Last()))));
    }

    [Fact]
    public void Reads_a_log_that_the_game_holds_open_for_writing()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        var path = session.FilePath("application");
        using var game = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        void Write(string text)
        {
            game.Write(Encoding.UTF8.GetBytes(text));
            game.Flush();
        }

        Write("2026-03-01 18:00:01.000|1.4.0.0.1|Info|application|Session mode: Pve\r\n");
        var reader = FakeGame.Reader();
        var first = reader.ReadNew(_game.Folder, new Dictionary<string, long>()).Single();
        Assert.Single(first.Events);
        Assert.Empty(first.Problems);

        Write("2026-03-01 18:00:02.000|1.4.0.0.1|Info|application|Session mode: Regular\r\n");
        var second = reader.ReadNew(_game.Folder, first.Positions).Single();
        Assert.Equal("regular", Assert.IsType<ModeChanged>(Assert.Single(second.Events)).Mode);
    }

    [Fact]
    public void Starts_over_when_a_file_became_shorter()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        session.Mode("18:00:02", "Regular");
        var reader = FakeGame.Reader();
        var first = reader.ReadNew(_game.Folder, new Dictionary<string, long>()).Single();

        File.Delete(session.FilePath("application"));
        session.Mode("18:00:03", "Pve");
        var second = reader.ReadNew(_game.Folder, first.Positions).Single();

        Assert.Equal(FakeGame.At("2026-03-01 18:00:03"), Assert.Single(second.Events).Time);
    }

    [Fact]
    public void Watcher_drains_the_old_session_before_the_new_one()
    {
        var old = _game.Session("2026-03-01 18:00:00");
        old.Mode("18:00:01", "Pve");
        var batches = new List<LogBatch>();
        using var watcher = new LogWatcher(
            FakeGame.Reader(), _game.Folder, new Dictionary<string, long>(), batches.Add, null);

        watcher.Poll();
        Assert.Single(batches);

        // the last lines of the old session arrive together with the new folder, one of them unterminated
        old.Select("18:00:02");
        old.Raw("application", "2026-03-01 18:00:03.000|1.4.0.0.1|Info|application|Session mode: Regular");
        var next = _game.Session("2026-03-01 19:00:00");
        next.Mode("19:00:01", "Pve");
        batches.Clear();
        watcher.Poll();

        Assert.Equal([old.Name, next.Name], batches.Select(b => b.Session));
        Assert.Equal(2, batches[0].Events.Count);
        Assert.Single(batches[1].Events);

        batches.Clear();
        watcher.Poll();
        Assert.Empty(batches);
    }

    [Fact]
    public void Watcher_keeps_its_place_when_saving_fails()
    {
        _game.Session("2026-03-01 18:00:00").Mode("18:00:01", "Pve");
        var fail = true;
        var saved = 0;
        using var watcher = new LogWatcher(FakeGame.Reader(), _game.Folder, new Dictionary<string, long>(), batch =>
        {
            if (fail)
            {
                throw new InvalidOperationException("disk full");
            }

            saved += batch.Events.Count;
        }, null);

        Assert.Throws<InvalidOperationException>(watcher.Poll);
        fail = false;
        watcher.Poll();

        Assert.Equal(1, saved);
    }

    [Fact]
    public async Task Disposing_from_inside_the_callback_does_not_wait_for_itself()
    {
        _game.Session("2026-03-01 18:00:00").Mode("18:00:01", "Pve");
        var ready = new ManualResetEventSlim();
        var took = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        LogWatcher? watcher = null;
        watcher = FakeGame.Reader().Watch(_game.Folder, new Dictionary<string, long>(), _ =>
        {
            ready.Wait();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            watcher!.Dispose();
            took.TrySetResult(clock.Elapsed);
        });
        ready.Set();

        Assert.True(await took.Task.WaitAsync(TimeSpan.FromSeconds(30)) < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Watch_reports_what_is_written_later()
    {
        var session = _game.Session("2026-03-01 18:00:00");
        session.Mode("18:00:01", "Pve");
        var seen = new System.Collections.Concurrent.BlockingCollection<GameEvent>();
        using var watcher = FakeGame.Reader().Watch(
            _game.Folder,
            new Dictionary<string, long>(),
            batch =>
            {
                foreach (var e in batch.Events)
                {
                    seen.Add(e);
                }
            },
            TimeSpan.FromMilliseconds(20));

        await Task.Run(() =>
        {
            Assert.True(seen.TryTake(out var first, TimeSpan.FromSeconds(10)));
            session.Finished("18:00:02", Ids.QuestA);
            Assert.True(seen.TryTake(out var second, TimeSpan.FromSeconds(10)));
            Assert.IsType<QuestMessage>(second);
        });
    }
}
