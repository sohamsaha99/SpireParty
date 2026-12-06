using SpireParty.Core;

namespace SpireParty.Tests;

public class HandshakeTests
{
    static readonly HostIdentity Host = new("0.2.0", "v0.114.0", "a7b9a9c0");

    static PartyFile NewParty()
    {
        var p = new PartyFile { Name = "gate" };
        p.Seats.Add(new Seat { SeatId = "host", PlayerId = SeatRules.HostPlayerId });
        return p;
    }

    static HandshakeDecision Decide(PartyFile party, string seat, bool open = true,
        string version = "0.2.0", string game = "v0.114.0", string commit = "a7b9a9c0",
        string[]? connected = null, int cap = 4, ulong[]? run = null, bool running = false) =>
        HostHandshake.Decide(Host, version, game, commit, seat, party,
            new LobbyState(open, cap, connected ?? Array.Empty<string>(), run, running));

    static string Code(HandshakeDecision d) => Assert.IsType<Deny>(d).Code;

    [Fact]
    public void NewSeat_WhileOpen_GetsAnId_ThenRejoinsBySeatIdAlone()
    {
        var party = NewParty();
        var first = Assert.IsType<Admit>(Decide(party, " Ravi "));
        Assert.Equal("ravi", first.Seat.SeatId);
        Assert.Equal(SeatRules.FirstGuestPlayerId, first.Seat.PlayerId);
        Assert.True(first.Created);

        var again = Assert.IsType<Admit>(Decide(party, "RAVI", open: false));
        Assert.Equal(first.Seat.PlayerId, again.Seat.PlayerId);
        Assert.False(again.Created);
        Assert.Equal(2, party.Seats.Count);
    }

    [Fact]
    public void VersionAndBuildMismatch_AreRefusedWithBothVersionsNamed()
    {
        var d = Assert.IsType<Deny>(Decide(NewParty(), "ravi", version: "0.1.0"));
        Assert.Equal("spireparty_version", d.Code);
        Assert.Contains("0.2.0", d.Reason);
        Assert.Contains("0.1.0", d.Reason);
        Assert.Equal("game_version", Code(Decide(NewParty(), "ravi", commit: "ffffffff")));
        Assert.Equal("game_version", Code(Decide(NewParty(), "ravi", game: "v0.113.1")));
    }

    [Fact]
    public void BadSeatId_HostSeat_ClosedLobby_FullParty()
    {
        Assert.Equal("bad_seat_id", Code(Decide(NewParty(), "no spaces")));
        Assert.Equal("host_seat", Code(Decide(NewParty(), "host")));
        Assert.Equal("lobby_closed", Code(Decide(NewParty(), "ravi", open: false)));

        var party = NewParty();
        Decide(party, "a"); Decide(party, "b"); Decide(party, "c");
        Assert.Equal("party_full", Code(Decide(party, "d")));
    }

    [Fact]
    public void BenchedRemovedOrAlreadyConnectedSeats_AreRefused_AndNothingChanges()
    {
        var party = NewParty();
        var admit = Assert.IsType<Admit>(Decide(party, "ravi"));
        string before = party.ToJson();
        Assert.Equal("seat_in_use", Code(Decide(party, "ravi", connected: new[] { "ravi" })));

        admit.Seat.State = SeatState.Benched;
        Assert.Equal("seat_benched", Code(Decide(party, "ravi")));
        admit.Seat.State = SeatState.Empty;
        Assert.Equal("seat_empty", Code(Decide(party, "ravi")));
        admit.Seat.State = SeatState.Active;
        Assert.Equal(before, party.ToJson());
    }

    [Fact]
    public void SeatAddedInTheRosterEditor_IsClaimedBySeatId_WhileClosed()
    {
        var party = NewParty();
        party.Seats.Add(new Seat { SeatId = "ravi", PlayerId = 7_000_002 });
        party.NextPlayerId = 7_000_003;
        var admit = Assert.IsType<Admit>(Decide(party, "ravi", open: false, run: new[] { 1UL, 7_000_002UL }));
        Assert.False(admit.Created);
        Assert.Equal(7_000_002UL, admit.Seat.PlayerId);
        Assert.Equal(7_000_003UL, party.NextPlayerId); // no ID handed out
    }

    [Fact]
    public void SavedRun_OnlySeatsInTheRunMayJoin_AndARefusalChangesNothing()
    {
        var party = NewParty();
        party.Seats.Add(new Seat { SeatId = "ravi", PlayerId = 7_000_002 });
        string before = party.ToJson();
        Assert.Equal("not_in_run", Code(Decide(party, "ravi", open: false, run: new[] { 1UL })));
        Assert.Equal(before, party.ToJson());

        Assert.IsType<Admit>(Decide(party, "ravi", open: false, run: new[] { 1UL, 7_000_002UL }));
    }

    [Fact]
    public void OldPartyFile_WithTokenHashes_StillLoads_AndTheHashIsIgnored()
    {
        const string json = """
            {"name":"gate","nextPlayerId":7000003,"seats":[
              {"seatId":"host","playerId":1},
              {"seatId":"ravi","playerId":7000002,"tokenHash":"sha256$abc$def","displayName":"Ravi"}]}
            """;
        var party = PartyFile.Parse(json, out _);
        Assert.IsType<Admit>(Decide(party, "ravi", open: false));
        Assert.DoesNotContain("tokenHash", party.ToJson());
    }
}

public class RunInProgressTests
{
    static readonly HostIdentity Host = new("0.2.0", "v0.114.0", "a7b9a9c0");

    static PartyFile Party()
    {
        var p = new PartyFile { Name = "gate" };
        p.Seats.Add(new Seat { SeatId = "host", PlayerId = SeatRules.HostPlayerId });
        p.Seats.Add(new Seat { SeatId = "known", PlayerId = 7_000_002 });
        p.NextPlayerId = 7_000_003;
        return p;
    }

    static HandshakeDecision Decide(PartyFile party, string seat, bool open, ulong[]? run) =>
        HostHandshake.Decide(Host, "0.2.0", "v0.114.0", "a7b9a9c0", seat, party,
            new LobbyState(open, 8, Array.Empty<string>(), run, RunInProgress: true));

    // open = true, run = null: a party that had no saved run at Continue (today's gap: a new seat slipped through).
    [Theory]
    [InlineData("newcomer", true, false)]
    [InlineData("known", true, false)]
    [InlineData("newcomer", false, true)]
    [InlineData("known", false, true)]
    public void EveryHelloIsRefused_AndPartyJsonIsUnchanged(string seat, bool open, bool savedRun)
    {
        var party = Party();
        string before = party.ToJson();
        var d = Decide(party, seat, open, savedRun ? new ulong[] { SeatRules.HostPlayerId, 7_000_002 } : null);
        var deny = Assert.IsType<Deny>(d);
        Assert.Equal("run_in_progress", deny.Code);
        Assert.Contains("Edit roster", deny.Reason);
        Assert.Equal(before, party.ToJson());
    }

    [Fact]
    public void VersionMismatchStillNamedFirst()
    {
        var d = HostHandshake.Decide(Host, "0.3.0", "v0.114.0", "a7b9a9c0", "known", Party(),
            new LobbyState(true, 8, Array.Empty<string>(), null, RunInProgress: true));
        Assert.Equal("spireparty_version", Assert.IsType<Deny>(d).Code);
    }
}
