using SpireParty.Core;

namespace SpireParty.Tests;

/// <summary>Finished party runs in the game's Run History (0.2.0): the history record and the Host list.</summary>
public class RunHistoryTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "spireparty-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Record_RoundTripsThroughItsFile()
    {
        var names = new Dictionary<ulong, string> { [1] = "Host", [7_000_002] = "Ravi" };
        new PartyHistoryRecord("thursday-crew", 7_000_002, names).Write(_dir, 1764000000);

        Assert.True(File.Exists(Path.Combine(_dir, "history", "1764000000.json")));
        var back = PartyHistoryRecord.Read(_dir, 1764000000)!;
        Assert.Equal("thursday-crew", back.Party);
        Assert.Equal(7_000_002UL, back.LocalPlayerId);
        Assert.Equal("Ravi", back.Names[7_000_002]);
        Assert.Equal(2, back.Names.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("{\"party\":\"x\"}")]
    [InlineData("{\"localPlayerId\":\"seven\"}")]
    public void Record_UnusableText_IsNull(string? text) => Assert.Null(PartyHistoryRecord.Parse(text));

    [Fact]
    public void Record_SkipsBadNames_KeepsTheRest()
    {
        var r = PartyHistoryRecord.Parse("""{"localPlayerId":1,"names":{"1":"Host","x":"bad id","7000002":5,"7000003":"  "}}""")!;
        Assert.Equal(new[] { 1UL }, r.Names.Keys);
    }

    [Fact]
    public void Record_MissingFile_IsNull() => Assert.Null(PartyHistoryRecord.Read(_dir, 42));

    /// <summary>What the host does when the run ends (0.2.0): party.json says finished.</summary>
    static void Finish(PartyStore store, string folder)
    {
        var party = store.Load(folder);
        party.Finished = true;
        store.Save(folder, party);
    }

    /// <summary>A party that finished before 0.2.0: a copy of the run in its history folder and no run save.</summary>
    static void FinishOld(PartyStore store, string folder)
    {
        Directory.CreateDirectory(store.HistoryDir(folder));
        File.WriteAllText(Path.Combine(store.HistoryDir(folder), "1764000000.run"), "{}");
    }

    [Fact]
    public void FinishedFlag_RoundTripsAndDefaultsToFalse()
    {
        Assert.False(PartyFile.Parse("""{"name":"x"}""", out _).Finished);
        Assert.False(PartyFile.Parse("""{"name":"x","finished":"yes"}""", out _).Finished); // forgiving: bad value = default
        var p = new PartyFile { Name = "x", Finished = true };
        Assert.True(PartyFile.Parse(p.ToJson(), out _).Finished);
    }

    [Fact]
    public void Party_IsFinished_ByTheFlag()
    {
        var store = new PartyStore(_dir);
        var (folder, _) = store.Create("Thursday Crew");
        File.WriteAllText(store.RunSavePath(folder), "{}");
        Assert.False(store.IsFinished(folder)); // new party, run in progress

        File.Delete(store.RunSavePath(folder));
        Assert.False(store.IsFinished(folder)); // no run save, but nothing says it finished: stays (fail closed)

        Finish(store, folder);
        Assert.True(store.IsFinished(folder));
    }

    [Fact]
    public void Party_FinishedBefore020_IsRecognized()
    {
        var store = new PartyStore(_dir);
        var (folder, _) = store.Create("Old Crew");
        Directory.CreateDirectory(store.HistoryDir(folder));
        Assert.False(store.IsFinished(folder)); // empty history folder

        FinishOld(store, folder);
        File.WriteAllText(store.RunSavePath(folder), "{}");
        Assert.False(store.IsFinished(folder)); // a run save: still playing

        File.Delete(store.RunSavePath(folder));
        Assert.True(store.IsFinished(folder));
    }

    [Fact]
    public void Party_UnreadablePartyJson_IsNotFinished()
    {
        var store = new PartyStore(_dir);
        var (folder, _) = store.Create("Locked");
        FinishOld(store, folder);
        using var locked = new FileStream(store.PartyFilePath(folder), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.False(store.IsFinished(folder));
    }

    [Fact]
    public void PutAwayFinished_MovesOnlyFinishedParties_AndOldClientFolders()
    {
        var store = new PartyStore(_dir);
        store.Create("done");
        Finish(store, "done");
        store.Create("old-done");
        FinishOld(store, "old-done");
        store.Create("playing");
        File.WriteAllText(store.RunSavePath("playing"), "{}");
        FinishOld(store, "playing"); // an old history file but a run in progress: stays
        store.Create("fresh");
        FinishOld(store, "joined"); // a client's folder from before 0.2.0: history, no party.json
        Directory.CreateDirectory(Path.Combine(store.PartyDir("replay-only"), "replays")); // likewise, replays only

        var moved = store.PutAwayFinished(new DateTime(2026, 12, 6, 12, 0, 0), keep: 10);

        Assert.Equal(new[] { "done", "joined", "old-done", "replay-only" }, moved);
        Assert.Equal(new[] { "fresh", "playing" }, store.List());
        Assert.Equal(4, store.ListDeleted().Count);
        Assert.True(File.Exists(Path.Combine(store.ListDeleted().Single(d => Path.GetFileName(d).StartsWith("done-")), "party.json")));
    }

    [Fact]
    public void PutAwayFinished_KeepsOnlyTheNewestDeleted()
    {
        var store = new PartyStore(_dir);
        for (int i = 0; i < 4; i++)
        {
            store.Create($"p{i}");
            Finish(store, $"p{i}");
            store.PutAwayFinished(new DateTime(2026, 12, 6, 12, 0, i), keep: 2);
        }
        Assert.Equal(new[] { "p3", "p2" }, store.ListDeleted().Select(d => Path.GetFileName(d).Split('-')[0]));
    }

    [Fact]
    public void Records_ArePrunedToTheNewest()
    {
        var names = new Dictionary<ulong, string>();
        for (long t = 1; t <= 5; t++) new PartyHistoryRecord("p", 1, names).Write(_dir, t);
        File.WriteAllText(Path.Combine(_dir, "history", "notes.json"), "{}"); // not a record: left alone

        Assert.Equal(2, PartyHistoryRecord.Prune(_dir, keep: 3));
        Assert.Null(PartyHistoryRecord.Read(_dir, 1));
        Assert.Null(PartyHistoryRecord.Read(_dir, 2));
        Assert.NotNull(PartyHistoryRecord.Read(_dir, 5));
        Assert.True(File.Exists(Path.Combine(_dir, "history", "notes.json")));
        Assert.Equal(0, PartyHistoryRecord.Prune(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void Tidy_UsesTheConfiguredKeepCount()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(_dir).FullName, "config.json"), """{"deletedPartiesKept": 1}""");
        var store = new PartyStore(_dir);
        store.Create("a"); Finish(store, "a");
        store.PutAwayFinished(new DateTime(2026, 12, 1), keep: 10);
        store.Create("b"); Finish(store, "b");

        var r = Tidy.Run(_dir, new DateTime(2026, 12, 6));
        Assert.Equal(new[] { "b" }, r.PutAway);
        Assert.Single(store.ListDeleted());
    }
}
