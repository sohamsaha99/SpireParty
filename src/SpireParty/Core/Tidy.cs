using System;
using System.Collections.Generic;

namespace SpireParty.Core;

/// <summary>
/// Keeps SpireParty's folder from growing without end (0.2.0, user 2026-12-06). A party whose run has ended
/// moves to <c>deleted/</c>, as the Delete button does (only the newest <c>deletedPartiesKept</c>, default 10,
/// stay there); its run lives on in the game's Run History. Run History records are capped at
/// <see cref="PartyHistoryRecord.Kept"/>. Runs at game start and when the Host screen opens, never during a session.
/// </summary>
public static class Tidy
{
    public sealed record Result(IReadOnlyList<string> PutAway, int RecordsRemoved, IReadOnlyList<string> Warnings);

    public static Result Run(string spirePartyDataDir, DateTime now)
    {
        var store = new PartyStore(spirePartyDataDir);
        int keep = MachineConfig.Load(spirePartyDataDir, out _).DeletedPartiesKept;
        var moved = store.PutAwayFinished(now, keep);
        int removed = PartyHistoryRecord.Prune(spirePartyDataDir);
        return new Result(moved, removed, store.Warnings);
    }
}
