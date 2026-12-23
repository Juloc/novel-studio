namespace NovelStudio.Speaker.Tests;

public class TrayTests
{
    private static readonly Texts German = new(true), English = new(false);

    private static readonly Speaking Chapter = new("A novel", "12", 48, 212, 14);

    private static readonly NowChapter[] Waiting =
    [
        new("A novel", "13", 0, 188) { Id = Guid.Parse("00000000-0000-0000-0000-000000000013") },
        new("", "", 0, 240) { Own = false },
    ];

    private static View Of(Texts t, ViewKind kind, Speaking? chapter = null, bool loading = false) =>
        View.Of(t, kind) with { Work = new Work(chapter, Waiting, "E:\\v", null, true, true) { Loading = loading } };

    [Fact]
    public void Working_shows_chapter_sentence_percent_and_time_left()
    {
        var tray = TrayView.Of(German, Of(German, ViewKind.Speaking, Chapter), true, false);
        Assert.Equal((TrayState.Working, 22), (tray.State, tray.Percent));
        Assert.Equal("Kapitel 12 · Satz 48 von 212 · 22 %", tray.Tooltip);
        Assert.Equal("Kapitel 12 · Satz 48 von 212 · 22 % · noch 14 Min.", tray.Head);
        Assert.Equal(("Pause", true), (tray.Pause, tray.CanPause));
        var only = Assert.Single(tray.Next);       // another person's chapter cannot be moved
        Assert.Equal("Kapitel 13", only.Label);
        var english = TrayView.Of(English, Of(English, ViewKind.Speaking, Chapter with { Minutes = null }), true, false);
        Assert.Equal("Chapter 12 · Sentence 48 of 212 · 22 %", english.Head);
    }

    [Fact]
    public void A_translation_counts_its_lines()
    {
        var chapter = new Speaking("A novel", "12", 54, 180, null) { Step = "translating", Translation = true };
        Assert.Equal("Kapitel 12 · Übersetzt gerade · Zeile 54 von 180 · 30 %", TrayView.Of(German, Of(German, ViewKind.Speaking, chapter), true, false).Head);
        Assert.Equal("Chapter 12 · Translating · Line 54 of 180 · 30 %", TrayView.Of(English, Of(English, ViewKind.Speaking, chapter), true, false).Head);
    }

    [Theory]
    [InlineData(ViewKind.Paused)]
    [InlineData(ViewKind.Game)]
    public void Paused_by_the_person_or_for_a_full_screen(ViewKind kind)
    {
        var tray = TrayView.Of(German, Of(German, kind, Chapter), true, kind == ViewKind.Paused);
        Assert.Equal((TrayState.Paused, "Pausiert", "Pausiert"), (tray.State, tray.Tooltip, tray.Head));
        Assert.Equal(kind == ViewKind.Paused ? "Weiter" : "Pause", tray.Pause);
        Assert.Equal("Paused", TrayView.Of(English, Of(English, kind), true, true).Head);
    }

    [Fact]
    public void Idle_loading_waiting_setup_and_another_persons_chapter()
    {
        var ready = TrayView.Of(German, Of(German, ViewKind.Ready), true, false);
        Assert.Equal((TrayState.Idle, 0, "Novel Studio – Alles bereit"), (ready.State, ready.Percent, ready.Tooltip));
        Assert.Equal("Lädt das Stimmenmodell", TrayView.Of(German, Of(German, ViewKind.Speaking, loading: true), true, false).Head);
        Assert.Equal((TrayState.Working, "Wartet auf freien Speicher"), Pair(TrayView.Of(German, Of(German, ViewKind.Waiting), true, false)));
        var other = TrayView.Of(German, Of(German, ViewKind.Speaking, new Speaking("", "", 12, 90, null) { Own = false }), true, false);
        Assert.Equal("Ein anderes Kapitel · Satz 12 von 90 · 13 %", other.Head);
        var parts = new Parts(new(0, 1), new(0, 1), new(0, 1));
        var setup = TrayView.Of(German, View.Of(German, ViewKind.Setup) with { Setup = new SetupProgress("libraries", 0, 0, parts, 47, null, null, "", false) }, true, false);
        Assert.Equal((TrayState.Working, 47, "Wird eingerichtet · 47 %"), (setup.State, setup.Percent, setup.Head));
        var start = TrayView.Of(German, View.Of(German, ViewKind.Start), false, false);
        Assert.Equal((TrayState.Idle, false, false, 0), (start.State, start.CanPause, start.CanDisconnect, start.Next.Count));

        static (TrayState, string) Pair(TrayView v) => (v.State, v.Head);
    }

    [Fact]
    public void Chapters_of_several_stories_name_their_story()
    {
        var view = Of(German, ViewKind.Ready) with { Work = new Work(null, [new("A", "1", 0, 1) { Id = Guid.NewGuid() }, new("B", "2", 0, 1) { Id = Guid.NewGuid() }], "E:\\v", null, true, true) };
        Assert.Equal(["Kapitel 1 · A", "Kapitel 2 · B"], TrayView.Of(German, view, true, false).Next.Select(n => n.Label));
    }

    [Theory]
    [InlineData(0, 16, 0, 8.0, 1.0)]
    [InlineData(25, 16, 90, 15.0, 8.0)]
    [InlineData(50, 32, 180, 16.0, 30.0)]
    [InlineData(75, 24, 270, 1.5, 12.0)]
    [InlineData(100, 20, 360, 10.0, 1.5)]
    public void The_ring_fills_clockwise_from_the_top(int percent, int size, double sweep, double x, double y)
    {
        var ring = Ring.Of(percent, size);
        Assert.Equal(sweep, ring.Sweep, 6);
        Assert.Equal(x, ring.EndX, 6);
        Assert.Equal(y, ring.EndY, 6);
        Assert.Equal(percent > 50, ring.Large);
        Assert.True(ring.Radius + ring.Thickness / 2 <= size / 2.0);
    }

    [Fact]
    public void The_same_picture_is_the_same_value_so_it_is_drawn_once()
    {
        Assert.Equal(new TrayPicture(TrayState.Working, 22, 20), new TrayPicture(TrayState.Working, 22, 20));
        Assert.NotEqual(new TrayPicture(TrayState.Working, 22, 20), new TrayPicture(TrayState.Working, 23, 20));
    }

    [Fact]
    public void A_wait_for_memory_says_how_much_is_free_and_needed()
    {
        Assert.Equal("Frei sind 1,2 GB Arbeitsspeicher, gebraucht werden 5,3 GB.", German.MemoryShort(1.2, 5.3));
        Assert.Equal("1.2 GB of memory are free, 5.3 GB are needed.", English.MemoryShort(1.2, 5.3));
        Assert.Equal("Gerade: Erzähler, Satz 3", German.NowSentence(null, 3));
        Assert.Equal("Now: Mira, sentence 3", English.NowSentence("Mira", 3));
    }

    [Fact]
    public void The_event_lines_of_the_worker_say_loading_and_memory()
    {
        Assert.Equal(new WorkerEvent("working", true), Runner.Event("""{"state":"working","kind":"clip","loading":true}"""));
        Assert.Equal(new WorkerEvent("waiting", false, 1.2, 5.3), Runner.Event("""{"state":"waiting","free":1.2,"need":5.3}"""));
        Assert.Equal(new WorkerEvent("ready"), Runner.Event("""{"state":"ready"}"""));
        Assert.Null(Runner.Event("""{"state":"waiting","free":"much"}"""));
        Assert.Null(Runner.Event("""{"state":"nonsense"}"""));
        Assert.Null(Runner.Event("21:00:00 task 1"));
    }

    [Fact]
    public void The_task_manager_finds_the_program_by_its_name()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "program", "NovelStudioSpeaker", "NovelStudioSpeaker.csproj"))) folder = folder.Parent;
        Assert.NotNull(folder);
        Assert.Contains("<AssemblyTitle>Novel Studio Sprechprogramm</AssemblyTitle>", File.ReadAllText(Path.Combine(folder.FullName, "program", "NovelStudioSpeaker", "NovelStudioSpeaker.csproj")));
    }
}
