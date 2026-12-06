using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using SpireParty.Core;
using SpireParty.Net;
using SpireParty.Platform;
using SpireParty.UI;

namespace SpireParty.GameAdapters;

/// <summary>
/// Developer and test switches, like the game's own --fastmp. Ignored unless passed on the command line:
///   --spireparty-host=&lt;party&gt;                     open (or create) a party and host it
///   --spireparty-mode=&lt;mode&gt;                      with --spireparty-host: the mode of a party it creates (standard, daily, custom, blitz, dread)
///   --spireparty-join=&lt;address&gt;,&lt;seat&gt;[,&lt;name&gt;]  join a party
///   --spireparty-roster=&lt;party&gt;,&lt;op&gt;,&lt;seat&gt;[,&lt;character&gt;][;...]  roster edits through the roster editor
///       (backed up, refused with a reason like in the menus): bench, restore, add (with a character),
///       remove, backup (restore a backup by name, or "latest"); then go on with --spireparty-host if also given.
///       A refused edit stops here (no hosting), so a test sees it at once.
/// Postfix on NMainMenu.CheckCommandLineArgs; runs once per process.
/// </summary>
public sealed class DevLaunchAdapter : GameAdapter
{
    public override string Name => "DevLaunch";
    public override IReadOnlyList<string> Features => Array.Empty<string>();

    static bool _done;

    public override string? SelfCheck() =>
        Require(typeof(NMainMenu), nameof(NMainMenu), "CheckCommandLineArgs", Type.EmptyTypes)
        ?? Require(typeof(NMainMenu), nameof(NMainMenu), nameof(NMainMenu.OpenMultiplayerSubmenu), Type.EmptyTypes);

    public override void Apply(Harmony harmony) =>
        harmony.Patch(AccessTools.Method(typeof(NMainMenu), "CheckCommandLineArgs", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(DevLaunchAdapter), nameof(Postfix)));

    static void Postfix(NMainMenu __instance)
    {
        if (_done) return;
        Dev.DevSwitches.StartAll();
        bool host = CommandLineHelper.TryGetValue("spireparty-host", out string? party) && !string.IsNullOrWhiteSpace(party);
        bool join = CommandLineHelper.TryGetValue("spireparty-join", out string? target) && !string.IsNullOrWhiteSpace(target);
        bool roster = CommandLineHelper.TryGetValue("spireparty-roster", out string? rosterArgs) && !string.IsNullOrWhiteSpace(rosterArgs);
        if (Dev.RunHistoryProbe.Players is { } probePlayers && !host && !join)
        {
            _done = true;
            _ = ProbeAsync(__instance, probePlayers);
            return;
        }
        if (!host && !join && !roster) return;
        _done = true;
        MainThread.Ensure();

        if (roster)
        {
            string? error = RosterEdits(rosterArgs!);
            if (error != null)
            {
                Log.Error($"{ModEntry.LogTag} dev launch: roster edit refused: {error}");
                Popups.Message("SpireParty roster edit", error);
                return;
            }
            if (!host && !join) return;
        }

        if (ModEntry.Adapters is { } report && !report.IsFeatureEnabled(Features_.DirectConnect))
        {
            Log.Error($"{ModEntry.LogTag} dev launch ignored: {report.DisabledMessage()}");
            return;
        }

        _ = LaunchAsync(__instance, host ? party : null, target);
    }

    static async System.Threading.Tasks.Task ProbeAsync(NMainMenu menu, int players)
    {
        try
        {
            await WaitForMenuPreload();
            await Dev.RunHistoryProbe.Run(menu, players);
        }
        catch (Exception e)
        {
            Log.Error($"{ModEntry.LogTag} dev runhistory failed: {e}");
        }
    }

    /// <summary>
    /// Hosts or joins once the main menu's first asset preload has finished. The menu starts loading the
    /// game's common assets (about 800, some 14 s) without waiting for them; a run load started meanwhile can
    /// leave the game's threaded loader stuck for good: black window, no CPU (runs mode-daily and mode-blitz,
    /// v0.114.0, 2026-12-06; findings → Game update v0.114.0). A person never joins that fast.
    /// </summary>
    static async System.Threading.Tasks.Task LaunchAsync(NMainMenu menu, string? party, string? target)
    {
        try
        {
            await WaitForMenuPreload();
            var submenu = menu.OpenMultiplayerSubmenu();
            if (AccessTools.Field(typeof(NSubmenu), "_stack").GetValue(submenu) is not NSubmenuStack stack) return;

            if (party != null)
            {
                var store = new PartyStore(PlatformInfo.SpirePartyDataDir);
                string folder = SeatRules.PartyFolderName(party);
                if (!store.List().Contains(folder)) store.Create(party, Dev.DevSwitches.Mode ?? PartyModes.Standard);
                string? error = HostSession.Start(folder, stack);
                if (error != null) Popups.Message("SpireParty Host", error);
                Log.Info($"{ModEntry.LogTag} dev launch: host \"{folder}\" -> {error ?? "ok"}");
                return;
            }

            string[] parts = target!.Split(',');
            string address = parts[0].Trim();
            string seat = parts.Length > 1 ? parts[1].Trim() : "";
            string name = parts.Length > 2 ? parts[2].Trim() : "";
            await JoinAsync(address, seat, name, stack);
        }
        catch (Exception e)
        {
            Log.Error($"{ModEntry.LogTag} dev launch failed: {e}");
        }
    }

    /// <summary>
    /// Waits until the asset cache holds at least 700 assets and has stopped growing for 2 s (the menu's common
    /// preload is done), or 60 s at most. Main thread (Godot resumes awaits there).
    /// </summary>
    static async System.Threading.Tasks.Task WaitForMenuPreload()
    {
        var started = DateTime.Now;
        int last = -1;
        var stableSince = DateTime.Now;
        while (DateTime.Now - started < TimeSpan.FromSeconds(60))
        {
            int count = PreloadManager.Cache.GetLoadedCacheAssets().Count;
            if (count != last) { last = count; stableSince = DateTime.Now; }
            else if (count >= 700 && DateTime.Now - stableSince >= TimeSpan.FromSeconds(2)) break;
            await System.Threading.Tasks.Task.Delay(250);
        }
        Log.Info($"{ModEntry.LogTag} dev launch: menu preload done ({last} assets, {(DateTime.Now - started).TotalSeconds:0.0} s)");
    }

    /// <summary>Runs every --spireparty-roster edit in order; returns the first refusal (later edits are not run).</summary>
    static string? RosterEdits(string args)
    {
        var ops = RosterSwitch.Parse(args, out string? parseError);
        if (parseError != null) return $"--spireparty-roster: {parseError}";
        string dataDir = PlatformInfo.SpirePartyDataDir;
        var store = new PartyStore(dataDir);
        var config = MachineConfig.Load(dataDir, out _);
        foreach (var op in ops)
        {
            string folder = SeatRules.PartyFolderName(op.Party);
            var editor = new PartyEditor(store, new PartyBackups(store), folder, config.BackupsKept);
            string? undo = null;
            string? error = op.Op switch
            {
                "bench" => editor.Bench(op.Arg),
                "restore" => editor.Restore(op.Arg),
                "add" => editor.Add(op.Arg, op.Arg, op.Character, NewPlayer.ForEditor),
                "remove" => editor.Remove(op.Arg),
                "backup" => editor.RestoreBackup(op.Arg == "latest" ? editor.Backups().FirstOrDefault()?.Name ?? "" : op.Arg, out undo),
                _ => "unknown op",
            };
            if (error != null) return $"{op.Op} {op.Arg} in \"{folder}\": {error}";
            var seat = editor.Seats(out _).FirstOrDefault(s => s.SeatId == SeatRules.Normalize(op.Arg));
            Log.Info($"{ModEntry.LogTag} dev launch: roster {op.Op} {op.Arg} in \"{folder}\" -> ok" +
                     (seat == null ? "" : $" (seat {seat.SeatId}: {seat.Status}, {seat.Character}, HP {seat.Hp}/{seat.MaxHp}, gold {seat.Gold})") +
                     (undo == null ? "" : $" (undo backup {undo})"));
        }
        return null;
    }

    static async System.Threading.Tasks.Task JoinAsync(string address, string seat, string name, NSubmenuStack stack)
    {
        try
        {
            string? error = await ClientSession.StartAsync(address, seat, stack, name);
            if (error != null) Popups.Message("SpireParty Join", error);
            Log.Info($"{ModEntry.LogTag} dev launch: join {address} as \"{seat}\" -> {error ?? "ok"}");
        }
        catch (Exception e)
        {
            Log.Error($"{ModEntry.LogTag} dev launch join failed: {e}");
        }
    }
}
