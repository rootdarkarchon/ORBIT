using Comfort.Common;
using EFT;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// The count of bots with no way out, <c>NO WAY</c> log lines: the game's own failed-path jumps, made or refused, and for ORBIT's rescues of
/// stranded bots the first time one is held back and the move itself. <c>t</c> is the game clock, so the two tell the wait.
/// </summary>
internal static class NoWayLog
{
    /// <summary>ORBIT holds a rescue back: the bot stays where it is for want of a way.</summary>
    internal static void Held(BotOwner bot, Vector3 at, string why) => Report(bot, at, why, "rescue held back");

    /// <summary>ORBIT moved the bot from <paramref name="from"/> with nobody looking.</summary>
    internal static void Moved(BotOwner bot, Vector3 from, string why) => Report(bot, from, why, "moved unseen");

    /// <summary>The game's jump is refused because somebody could see it: the bot stays.</summary>
    internal static void Refused(BotOwner bot, Vector3 at, string why) => Report(bot, at, why, "jump refused, seen=yes");

    /// <summary>The game moved the body; the line says whether somebody could have seen.</summary>
    internal static void GameJumped(BotOwner bot, Vector3 from, Vector3 to, string why, string how)
    {
        var seen = JumpSight.AnyoneCouldSee(from) || JumpSight.AnyoneCouldSee(to);
        Report(bot, from, why, $"{how} to={to} seen={(seen ? "yes" : "no")}");
    }

    private static void Report(BotOwner bot, Vector3 position, string why, string how)
        => Log.Info($"NO WAY: bot={bot.Profile?.Nickname} role={bot.Profile?.Info?.Settings?.Role} "
            + $"map={Singleton<GameWorld>.Instance?.LocationId} at={position} why={why} t={Time.time:F0}s end={how}");
}
