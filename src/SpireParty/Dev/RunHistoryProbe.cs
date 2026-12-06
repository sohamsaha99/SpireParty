using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;

namespace SpireParty.Dev;

/// <summary>
/// --spireparty-runhistory[=players]: test only. Opens Compendium → Run History from the main menu, shows the
/// first run with at least that many players (default 5), logs the layout of the screen's top area (names, types,
/// rectangles) and saves a screenshot when --spireparty-shots is given. Used to fit the top row for 5–8 players.
/// Does nothing without the switch.
/// </summary>
public static class RunHistoryProbe
{
    public static int? Players =>
        CommandLineHelper.TryGetValue("spireparty-runhistory", out string? n)
            ? (int.TryParse(n, out int v) && v > 0 ? v : 5)
            : CommandLineHelper.HasArg("spireparty-runhistory") ? 5 : null;

    public static async Task Run(NMainMenu menu, int players)
    {
        var compendium = menu.OpenCompendiumSubmenu();
        if (AccessTools.Field(typeof(NSubmenu), "_stack").GetValue(compendium) is not NSubmenuStack stack) return;
        var screen = stack.PushSubmenuType<NRunHistory>();
        await Task.Delay(1500);

        var names = (System.Collections.Generic.List<string>)AccessTools.Field(typeof(NRunHistory), "_runNames").GetValue(screen)!;
        var refresh = AccessTools.Method(typeof(NRunHistory), "RefreshAndSelectRun");
        var historyField = AccessTools.Field(typeof(NRunHistory), "_history");
        for (int i = 0; i < names.Count; i++)
        {
            refresh.Invoke(screen, new object[] { i });
            await Task.Delay(1500);
            if (historyField.GetValue(screen) is RunHistory h && h.Players.Count >= players)
            {
                Log.Info($"{ModEntry.LogTag} dev runhistory: run {names[i]} with {h.Players.Count} players");
                Dump(screen);
                Screenshots.Capture($"runhistory-{h.Players.Count}p");
                return;
            }
        }
        Log.Warn($"{ModEntry.LogTag} dev runhistory: no run with {players}+ players among {names.Count}");
    }

    /// <summary>Logs the subtree that holds both the player icons and the seed label.</summary>
    public static void Dump(NRunHistory screen)
    {
        var icons = screen.GetNode<Control>("%PlayerIconContainer");
        var seed = screen.GetNode<Control>("%SeedLabel");
        Node? common = icons;
        while (common != null && !common.IsAncestorOf(seed)) common = common.GetParent();
        var sb = new StringBuilder();
        sb.AppendLine($"viewport {screen.GetViewportRect().Size}");
        sb.AppendLine($"icons path {screen.GetPathTo(icons)}; seed path {screen.GetPathTo(seed)}");
        if (common != null) Walk(common, 0, 7, sb);
        foreach (var line in sb.ToString().Split('\n'))
            if (line.Length > 0) Log.Info($"{ModEntry.LogTag} dev runhistory: {line}");
    }

    static void Walk(Node node, int depth, int maxDepth, StringBuilder sb)
    {
        string rect = node is Control c
            ? $"pos {c.GlobalPosition.X:0},{c.GlobalPosition.Y:0} size {c.Size.X:0}x{c.Size.Y:0} min {c.CustomMinimumSize.X:0}x{c.CustomMinimumSize.Y:0} scale {c.Scale.X:0.##} anchors {c.AnchorLeft:0.##},{c.AnchorRight:0.##} flagsH {c.SizeFlagsHorizontal}{(c.Visible ? "" : " hidden")}"
            : "";
        sb.AppendLine($"{new string(' ', depth * 2)}{node.Name} [{node.GetType().Name}] {rect}");
        if (depth >= maxDepth) return;
        foreach (var child in node.GetChildren())
            if (child is not NRunHistoryPlayerIcon || child.GetIndex() == 0) Walk(child, depth + 1, maxDepth, sb);
    }
}
