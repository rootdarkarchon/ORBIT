using Orbit.Entities;
using Orbit.Navigation;
using UnityEngine;

namespace Orbit.Interop;

/// <summary>Whether this bot may walk these corners. Every walk and every prepared leg asks it.</summary>
internal static class AvoidWalk
{
    /// <summary>The key of an extraction mission's walks: their orders change with every leg.</summary>
    internal const int Mission = -1;

    /// <summary>
    /// The exit the bot is on its way to: its goal is one, or an extraction mission gives it its orders. Such a walk goes
    /// round the areas if it can, else straight on.
    /// </summary>
    internal static Vector3? Exit(Agent agent, out int key)
    {
        var goal = agent.Objective.Location;
        if (goal?.Category == WaypointCategory.Exfil)
        {
            key = goal.Id;
            return goal.Position;
        }
        key = Mission;
        var mission = agent.Squad.Operation;
        return mission != null && mission.Definition.Extraction && mission.Owns(agent) ? mission.ExitPosition : null;
    }

    /// <summary>
    /// True when nothing speaks against the walk. A wait's own way out has its own test, and a squad that walks through is
    /// not asked.
    /// </summary>
    internal static bool Walkable(Agent agent, Vector3 start, Vector3[] corners)
    {
        var squad = agent.Squad;
        if (squad == null || !AvoidAreas.Any(squad) || AvoidAreas.IsWaitGoal(agent) || AvoidAreas.WalkingThrough(squad))
            return true;
        var exit = Exit(agent, out var key);
        if (exit != null && squad.Avoid.StraightOn == squad.Avoid.Revision && squad.Avoid.StraightOnExit == key) return true;
        return AvoidAreas.FreeWay(squad, start, corners, exit);
    }

    /// <summary>True while the walk is held back: not a stuck bot.</summary>
    internal static bool Waiting(Agent agent)
        => agent.Avoid.PendingPath >= 0 && agent.Avoid.PendingPath == agent.Movement.PathRevision;
}
