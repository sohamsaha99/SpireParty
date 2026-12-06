using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using SpireParty.Core;
using SpireParty.Platform;

namespace SpireParty.GameAdapters;

/// <summary>
/// Finished party runs appear in the game's Run History (see <see cref="ProfileGuardAdapter"/>). The screen picks
/// "you" by the platform's local player ID and names players through the platform, neither of which knows
/// SpireParty seats. While the screen shows a run that has a <see cref="PartyHistoryRecord"/>, this adapter
/// selects this machine's player and lends the record's seat names to <see cref="NamesAdapter"/>.
/// Patches <c>NRunHistory.DisplayRun</c> (prefix and postfix) and <c>OnSubmenuHidden</c> (v0.114.0).
/// Every other run, vanilla or co-op, is shown exactly as the game shows it.
/// </summary>
public sealed class RunHistoryAdapter : GameAdapter
{
    public override string Name => "RunHistory";
    // Cosmetic: without it, party runs still show; the screen opens on the first player and shows player IDs.
    public override IReadOnlyList<string> Features => Array.Empty<string>();

    static readonly Type[] DisplayArgs = { typeof(RunHistory) };

    /// <summary>Seat names of the party run on screen, or null. Read by <see cref="NamesAdapter"/> outside a session.</summary>
    public static IReadOnlyDictionary<ulong, string>? ShownNames { get; private set; }

    public override string? SelfCheck()
    {
        var t = typeof(NRunHistory);
        return Require(t, nameof(NRunHistory), "DisplayRun", DisplayArgs)
            ?? Require(t, nameof(NRunHistory), "SelectPlayer", new[] { typeof(NRunHistoryPlayerIcon) })
            ?? Require(t, nameof(NRunHistory), "OnSubmenuHidden", Type.EmptyTypes)
            ?? (AccessTools.Field(t, "_playerIconContainer") == null ? "field NRunHistory._playerIconContainer not found" : null)
            ?? (AccessTools.Property(typeof(NRunHistoryPlayerIcon), nameof(NRunHistoryPlayerIcon.Player)) == null
                ? "property NRunHistoryPlayerIcon.Player not found" : null);
    }

    public override void Apply(Harmony harmony)
    {
        var t = typeof(NRunHistory);
        harmony.Patch(AccessTools.Method(t, "DisplayRun", DisplayArgs),
            prefix: new HarmonyMethod(typeof(RunHistoryAdapter), nameof(DisplayRunPrefix)),
            postfix: new HarmonyMethod(typeof(RunHistoryAdapter), nameof(DisplayRunPostfix)));
        harmony.Patch(AccessTools.Method(t, "OnSubmenuHidden", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(RunHistoryAdapter), nameof(HiddenPostfix)));
    }

    static PartyHistoryRecord? _shown;

    static void DisplayRunPrefix(RunHistory history)
    {
        _shown = null;
        ShownNames = null;
        try
        {
            var record = PartyHistoryRecord.Read(PlatformInfo.SpirePartyDataDir, history.StartTime);
            // The record must describe this run: its player has to be in it.
            if (record == null || history.Players.All(p => p.Id != record.LocalPlayerId)) return;
            _shown = record;
            ShownNames = record.Names;
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} run history record for {history.StartTime}: {e.Message}");
        }
    }

    static void DisplayRunPostfix(NRunHistory __instance)
    {
        if (_shown is not { } record) return;
        try
        {
            var container = (Control?)AccessTools.Field(typeof(NRunHistory), "_playerIconContainer").GetValue(__instance);
            var mine = container?.GetChildren().OfType<NRunHistoryPlayerIcon>()
                .FirstOrDefault(i => i.Player?.Id == record.LocalPlayerId);
            if (mine != null) AccessTools.Method(typeof(NRunHistory), "SelectPlayer").Invoke(__instance, new object[] { mine });
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} could not select your player in Run History: {e.Message}");
        }
    }

    static void HiddenPostfix()
    {
        _shown = null;
        ShownNames = null;
    }
}
