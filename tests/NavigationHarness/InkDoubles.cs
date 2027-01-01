using System.Collections.Generic;
using Orbit.Entities;

// INK as the exit sees it: who it holds, and what it is told about each bot's exit.
namespace Orbit.Tasks
{
    // The squads whose time to leave for the raid's end has come.
    internal static class RaidTimeExtraction
    {
        internal static readonly HashSet<Squad> Low = new();
        internal static float? SecondsUntilDeparture(Squad squad) => Low.Contains(squad) ? 0f : 100f;
    }
}

namespace Orbit.Interop
{
    internal static class InkBridge
    {
        internal static readonly HashSet<Agent> Held = new();
        internal static bool IsInkHeld(Agent agent) => Held.Contains(agent);
    }

    internal static class Errands
    {
        // One entry per push: whether the bot was told as leaving, and whether it had an exit goal then.
        internal static readonly List<(Agent Bot, bool Leaving, bool Exit)> Pushes = new();
        internal static void Push(Agent agent) => Pushes.Add((agent, agent.LeavingAt != null,
            agent.Objective.Location?.Category == Orbit.Navigation.WaypointCategory.Exfil));
    }
}
