using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Null;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using SpireParty.Core;
using SpireParty.Platform;

namespace SpireParty.GameAdapters;

/// <summary>
/// Finished party runs appear in the game's Run History (see <see cref="ProfileGuardAdapter"/>). The screen picks
/// "you" by the platform's local player ID and names players through the platform, neither of which knows
/// SpireParty seats. While the screen shows a run that has a <see cref="PartyHistoryRecord"/>:
/// <list type="bullet">
/// <item><c>NRunHistory.DisplayRun</c> (prefix/postfix): for the length of the call, the platform's local player ID
/// is the record's, so the game itself selects this machine's player (built once; 0.2.0 selected a second time
/// afterwards, which was slow and could select a freed icon).</item>
/// <item><c>PlatformUtil.GetLocalPlayerId</c> and the Null/Steam strategies' <c>GetLocalPlayerId</c> (prefixes, only
/// inside that call; the strategies too because the tiny static may be inlined).</item>
/// <item><c>NRunHistoryPlayerIcon.LoadRun</c> (postfix): the game puts the player's name in the icon's tooltip only for
/// Ascension 0 runs; otherwise this adds a name line to the tooltip.</item>
/// <item>The record's seat names are lent to <see cref="NamesAdapter"/> until the screen is hidden.</item>
/// <item>The top row is scaled to end before the date/seed box (<see cref="FitTopRow"/>).</item>
/// </list>
/// Every other run, vanilla or co-op, is shown exactly as the game shows it (v0.114.0).
/// </summary>
public sealed class RunHistoryAdapter : GameAdapter
{
    public override string Name => "RunHistory";
    // Cosmetic: without it, party runs still show; the screen opens on the first player and shows player IDs.
    public override IReadOnlyList<string> Features => Array.Empty<string>();

    static readonly Type[] DisplayArgs = { typeof(RunHistory) };
    static readonly Type[] LoadRunArgs = { typeof(RunHistoryPlayer), typeof(RunHistory) };
    static readonly Type[] PlatformArg = { typeof(PlatformType) };
    static readonly System.Reflection.FieldInfo? SelectedField = AccessTools.Field(typeof(NRunHistory), "_selectedPlayerIcon");
    static readonly System.Reflection.FieldInfo? HoverTipsField = AccessTools.Field(typeof(NRunHistoryPlayerIcon), "_hoverTips");

    /// <summary>Seat names of the party run on screen, or null. Read by <see cref="NamesAdapter"/> outside a session.</summary>
    public static IReadOnlyDictionary<ulong, string>? ShownNames { get; private set; }

    /// <summary>This machine's player in the run being displayed; set only while DisplayRun runs.</summary>
    static ulong? _localOverride;

    public override string? SelfCheck()
    {
        var t = typeof(NRunHistory);
        return Require(t, nameof(NRunHistory), "DisplayRun", DisplayArgs)
            ?? Require(t, nameof(NRunHistory), "OnSubmenuHidden", Type.EmptyTypes)
            ?? Require(typeof(NRunHistoryPlayerIcon), nameof(NRunHistoryPlayerIcon), nameof(NRunHistoryPlayerIcon.LoadRun), LoadRunArgs)
            ?? Require(typeof(PlatformUtil), nameof(PlatformUtil), nameof(PlatformUtil.GetLocalPlayerId), PlatformArg)
            ?? Require(typeof(NullPlatformUtilStrategy), nameof(NullPlatformUtilStrategy), "GetLocalPlayerId", Type.EmptyTypes)
            ?? Require(typeof(SteamPlatformUtilStrategy), nameof(SteamPlatformUtilStrategy), "GetLocalPlayerId", Type.EmptyTypes)
            ?? (SelectedField?.FieldType != typeof(NRunHistoryPlayerIcon) ? "field NRunHistory._selectedPlayerIcon not found" : null)
            ?? (HoverTipsField?.FieldType != typeof(List<IHoverTip>) ? "field NRunHistoryPlayerIcon._hoverTips not found" : null);
    }

    public override void Apply(Harmony harmony)
    {
        var t = typeof(NRunHistory);
        var me = typeof(RunHistoryAdapter);
        harmony.Patch(AccessTools.Method(t, "DisplayRun", DisplayArgs),
            prefix: new HarmonyMethod(me, nameof(DisplayRunPrefix)),
            postfix: new HarmonyMethod(me, nameof(DisplayRunPostfix)),
            finalizer: new HarmonyMethod(me, nameof(DisplayRunFinalizer)));
        harmony.Patch(AccessTools.Method(t, "OnSubmenuHidden", Type.EmptyTypes),
            postfix: new HarmonyMethod(me, nameof(HiddenPostfix)));
        harmony.Patch(AccessTools.Method(typeof(NRunHistoryPlayerIcon), nameof(NRunHistoryPlayerIcon.LoadRun), LoadRunArgs),
            postfix: new HarmonyMethod(me, nameof(LoadRunPostfix)));
        harmony.Patch(AccessTools.Method(typeof(PlatformUtil), nameof(PlatformUtil.GetLocalPlayerId), PlatformArg),
            prefix: new HarmonyMethod(me, nameof(LocalIdPrefix)));
        harmony.Patch(AccessTools.Method(typeof(NullPlatformUtilStrategy), "GetLocalPlayerId", Type.EmptyTypes),
            prefix: new HarmonyMethod(me, nameof(LocalIdPrefix)));
        harmony.Patch(AccessTools.Method(typeof(SteamPlatformUtilStrategy), "GetLocalPlayerId", Type.EmptyTypes),
            prefix: new HarmonyMethod(me, nameof(LocalIdPrefix)));
        UI.MainThread.EveryFrame += FitTopRow;
    }

    static void DisplayRunPrefix(NRunHistory __instance, RunHistory history)
    {
        // DisplayRun starts with _selectedPlayerIcon?.Deselect(); a freed icon there throws and breaks the screen
        // ("run history is out of date", then an empty screen). 0.2.0 could leave one; clear it so the screen recovers.
        try
        {
            if (SelectedField!.GetValue(__instance) is NRunHistoryPlayerIcon selected
                && (!GodotObject.IsInstanceValid(selected) || selected.IsQueuedForDeletion()))
                SelectedField.SetValue(__instance, null);
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} run history: could not check the selected player: {e.Message}");
        }

        _localOverride = null;
        ShownNames = null;
        try
        {
            var record = PartyHistoryRecord.Read(PlatformInfo.SpirePartyDataDir, history.StartTime);
            // The record must describe this run: its player has to be in it.
            if (record == null || history.Players.All(p => p.Id != record.LocalPlayerId)) return;
            _localOverride = record.LocalPlayerId;
            ShownNames = record.Names;
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} run history record for {history.StartTime}: {e.Message}");
        }
    }

    static void DisplayRunPostfix(NRunHistory __instance)
    {
        _localOverride = null;
        _screen = __instance;
    }

    // ---- top row fit (party runs only)

    /// <summary>The Run History screen last displayed; the top row is fitted every frame while it is in the tree.</summary>
    static NRunHistory? _screen;
    const float RowGap = 16f, MinRowScale = 0.6f;

    /// <summary>
    /// The top row (player icons, HP, gold, potion slots, floor, time; <c>LeftAlignedStuff</c>) is laid out for up to
    /// four players. With five or more, or many potion slots, it runs under the date/seed/mode box
    /// (<c>RightAlignedStuff</c>) on its right (v0.114.0: 5 players and 2 slots already reach x=1506 of 1920, the box
    /// starts at 1498). For a party run, scale the row down evenly from its top-left corner until it ends
    /// <see cref="RowGap"/> before the box; any other run keeps the game's layout. Its width changes with the selected
    /// player's potion slots, so this runs each frame (two node lookups and a few additions).
    /// </summary>
    static void FitTopRow()
    {
        if (_screen is not { } screen) return;
        try
        {
            if (!GodotObject.IsInstanceValid(screen) || !screen.IsInsideTree())
            {
                _screen = null;
                return;
            }
            if (!screen.IsVisibleInTree()) return;
            var row = screen.GetNodeOrNull<Control>("%PlayerIconContainer")?.GetParent() as Control;
            var box = screen.GetNodeOrNull<Control>("%SeedLabel")?.GetParent() as Control;
            if (row == null || box == null) return;

            float scale = 1f;
            if (ShownNames != null)
            {
                float extent = 0f;
                foreach (var child in row.GetChildren())
                    if (child is Control c && c.Visible) extent = Math.Max(extent, c.Position.X + c.Size.X);
                // The box is narrower than its text: the right-aligned labels (date, seed, mode, build) spill out to
                // the left of it. Its real left edge is the box's right edge minus the widest label text.
                float boxRight = box.GlobalPosition.X + box.Size.X, textLeft = box.GlobalPosition.X;
                foreach (var child in box.GetChildren())
                    if (child is RichTextLabel label && label.Visible)
                        textLeft = Math.Min(textLeft, boxRight - label.GetContentWidth() * label.GetGlobalTransform().Scale.X);
                float room = textLeft - RowGap - row.GlobalPosition.X;
                if (extent > 0f && room > 0f && extent > room) scale = Math.Max(MinRowScale, room / extent);
            }
            if (Math.Abs(row.Scale.X - scale) > 0.005f) row.Scale = new Vector2(scale, scale);
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} run history: could not fit the top row: {e.Message}");
            _screen = null;
        }
    }

    /// <summary>Also clears the override when DisplayRun throws, so nothing outside the call ever sees it.</summary>
    static Exception? DisplayRunFinalizer(Exception? __exception)
    {
        _localOverride = null;
        return __exception;
    }

    static bool LocalIdPrefix(ref ulong __result)
    {
        if (_localOverride is not { } id) return true;
        __result = id;
        return false;
    }

    /// <summary>
    /// The game adds the "name (character)" tooltip only when the run has no ascension and no locked achievements;
    /// otherwise the icon shows only the ascension tooltip. For a party run, put the seat name first.
    /// </summary>
    static void LoadRunPostfix(NRunHistoryPlayerIcon __instance, RunHistoryPlayer player, RunHistory history)
    {
        if (ShownNames is not { } names || history.Players.Count <= 1) return;
        if (!names.TryGetValue(player.Id, out var name) || name.Length == 0) return;
        try
        {
            int ascension = AscensionManager.ClampToMode(history.GameMode, history.Ascension);
            if (ascension <= 0 && !GameModeHelper.AreAchievementsAndEpochsLockedForHistory(history)) return; // the game shows it
            var character = SaveUtil.CharacterOrDeprecated(player.Character);
            var hover = new LocString("run_history", "PLAYER_HOVER");
            hover.Add("PlayerName", name);
            hover.Add("CharacterName", character.Title.GetFormattedText());
            ((List<IHoverTip>)HoverTipsField!.GetValue(__instance)!).Insert(0, new HoverTip(hover));
        }
        catch (Exception e)
        {
            Log.Warn($"{ModEntry.LogTag} run history: could not add the player name: {e.Message}");
        }
    }

    static void HiddenPostfix()
    {
        _localOverride = null;
        ShownNames = null;
    }
}
