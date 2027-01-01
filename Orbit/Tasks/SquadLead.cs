using Orbit.Entities;

namespace Orbit.Tasks;

/// <summary>Who leads a squad when its leader goes: he died, or he leaves the map on his own.</summary>
internal static class SquadLead
{
    /// <summary>The last living member without an exit of his own, or null when there is none.</summary>
    internal static Agent Next(Squad squad)
    {
        for (var i = squad.Members.Count - 1; i >= 0; i--)
        {
            var member = squad.Members[i];
            if (member != squad.Leader && !member.SoloExtractRequested
                && member.Player?.HealthController is { IsAlive: true })
                return member;
        }
        return null;
    }

    internal static void Give(Squad squad, Agent next)
    {
        squad.Leader.IsLeader = false;
        squad.Leader = next;
        next.IsLeader = true;
        Log.Debug($"{squad} assigned new leader {next}");
    }
}
