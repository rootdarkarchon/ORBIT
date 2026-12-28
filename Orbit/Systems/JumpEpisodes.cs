using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// The count of bots with no way out, one <c>NO WAY</c> log line each: the game's own failed-path jumps as they happen, and
/// ORBIT's rescues of stranded bots when the episode ends.
/// </summary>
internal static class JumpEpisodes
{
    private const float CheckSeconds = 0.5f;
    private const float MovedSqr = 1.5f * 1.5f;

    private sealed class Episode
    {
        internal Vector3 Position;
        internal float Started;
        internal string Why;
        internal bool InCombat;
    }

    private static readonly Dictionary<BotOwner, Episode> Open = new();
    private static readonly List<BotOwner> Ended = new();
    private static float _nextCheck;

    /// <summary>ORBIT holds a rescue back: the bot stays where it is for want of a way.</summary>
    internal static void Wait(BotOwner bot, string why)
    {
        if (!Open.ContainsKey(bot))
            Open.Add(bot, new Episode
            {
                Position = bot.Position, Started = Time.time, Why = why, InCombat = JumpSight.InCombat(bot)
            });
    }

    /// <summary>ORBIT moved the bot from <paramref name="from"/> with nobody looking, after a wait or at once.</summary>
    internal static void Moved(BotOwner bot, Vector3 from, string why)
    {
        if (Open.TryGetValue(bot, out var episode)) Close(bot, episode, "moved unseen");
        else Report(bot, from, why, 0f, "moved unseen");
    }

    /// <summary>The game moved the body. It does not ask who is looking, so the line says whether somebody could have seen.</summary>
    internal static void GameJumped(BotOwner bot, Vector3 from, Vector3 to, string why, string how)
    {
        var seen = JumpSight.AnyoneCouldSee(from) || JumpSight.AnyoneCouldSee(to);
        Report(bot, from, why, 0f, $"{how} to={to} seen={(seen ? "yes" : "no")}");
    }

    /// <summary>Closes the waits that ended without a rescue: walked off, taken by a combat layer, dead.</summary>
    internal static void Tick()
    {
        if (Open.Count == 0 || Time.time < _nextCheck) return;
        _nextCheck = Time.time + CheckSeconds;
        foreach (var pair in Open)
            if (Outcome(pair.Key, pair.Value) != null) Ended.Add(pair.Key);
        foreach (var bot in Ended) Close(bot, Open[bot], Outcome(bot, Open[bot]));
        Ended.Clear();
    }

    internal static void RaidEnd()
    {
        foreach (var pair in Open) Report(pair.Key, pair.Value.Position, pair.Value.Why, Time.time - pair.Value.Started, "raid end");
        Open.Clear();
        _nextCheck = 0f;
    }

    private static string Outcome(BotOwner bot, Episode episode)
    {
        if (bot.IsDead || bot.GetPlayer == null) return "died";
        if (!episode.InCombat && JumpSight.InCombat(bot)) return "taken by a combat layer";
        return (bot.Position - episode.Position).sqrMagnitude > MovedSqr ? "own way found" : null;
    }

    private static void Close(BotOwner bot, Episode episode, string how)
    {
        Open.Remove(bot);
        Report(bot, episode.Position, episode.Why, Time.time - episode.Started, how);
    }

    private static void Report(BotOwner bot, Vector3 position, string why, float waited, string how)
        => Log.Info($"NO WAY: bot={bot.Profile?.Nickname} role={bot.Profile?.Info?.Settings?.Role} "
            + $"map={Singleton<GameWorld>.Instance?.LocationId} at={position} why={why} waited={waited:F0}s end={how}");
}
