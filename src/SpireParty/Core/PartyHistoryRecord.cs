using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SpireParty.Core;

/// <summary>
/// What the game's Run History screen needs to show a finished party run well, kept next to SpireParty's
/// data (never in the profile): which player was this machine's, and the seat names. One file per run,
/// <c>user://mods/SpireParty/history/&lt;StartTime&gt;.json</c>, matching the game's <c>&lt;StartTime&gt;.run</c>.
/// </summary>
public sealed record PartyHistoryRecord(string Party, ulong LocalPlayerId, IReadOnlyDictionary<ulong, string> Names)
{
    public const string DirName = "history";

    public static string PathFor(string spirePartyDataDir, long startTime) =>
        Path.Combine(spirePartyDataDir, DirName, $"{startTime}.json");

    public string ToJson()
    {
        var names = new JsonObject();
        foreach (var (id, name) in Names) names[id.ToString()] = name;
        return new JsonObject
        {
            ["party"] = Party,
            ["localPlayerId"] = LocalPlayerId,
            ["names"] = names,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Null for a missing, empty or unreadable file (the screen then shows the run as the game would).</summary>
    public static PartyHistoryRecord? Parse(string? json)
    {
        var j = ForgivingJson.Parse(json, "history record");
        ulong local = j.ULong("localPlayerId", 0);
        if (local == 0) return null;
        var names = new Dictionary<ulong, string>();
        if (j.TryGet("names", out var n) && n.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in n.EnumerateObject())
            {
                if (ulong.TryParse(p.Name, out ulong id) && p.Value.ValueKind == JsonValueKind.String
                    && SeatNames.Clean(p.Value.GetString()) is { Length: > 0 } name)
                    names[id] = name;
            }
        }
        return new PartyHistoryRecord(j.String("party", ""), local, names);
    }

    public void Write(string spirePartyDataDir, long startTime)
    {
        string path = PathFor(spirePartyDataDir, startTime);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ToJson());
    }

    /// <summary>
    /// How many records are kept: the game's own cloud limit for run history files (RunHistorySaveManager,
    /// 100). An older party run still shows in Run History without its record, on the first player with IDs.
    /// </summary>
    public const int Kept = 100;

    /// <summary>Removes all but the newest <paramref name="keep"/> records (by start time). Returns how many were removed.</summary>
    public static int Prune(string spirePartyDataDir, int keep = Kept)
    {
        string dir = Path.Combine(spirePartyDataDir, DirName);
        if (!Directory.Exists(dir)) return 0;
        int removed = 0;
        var old = Directory.GetFiles(dir, "*.json")
            .Select(p => (Path: p, Ok: long.TryParse(Path.GetFileNameWithoutExtension(p), out long t), Time: t))
            .Where(x => x.Ok)
            .OrderByDescending(x => x.Time)
            .Skip(Math.Max(0, keep));
        foreach (var x in old)
        {
            try { File.Delete(x.Path); removed++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }

    public static PartyHistoryRecord? Read(string spirePartyDataDir, long startTime)
    {
        try
        {
            string path = PathFor(spirePartyDataDir, startTime);
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
