using System.Collections.Generic;
using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Tasks;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// INK's buddies on patrol: one of a pair takes his goal within the squad's splinter search radius of his buddy's goal or
/// place. Who is on a loot run leads, else the one earlier in the squad; a third follows his buddy and nobody follows him.
/// Of two on the way to goals that near each other, the one ahead waits for the other.
/// </summary>
internal static class Buddies
{
    /// <summary>The made-up goal of a man who waits by his buddy.</summary>
    internal const string WaitName = "BuddyWait";

    private static readonly List<CoverPoint> Covers = new();
    private static readonly List<Vector3> Occupied = new(), NoneRejected = new();

    /// <summary>Farther than this a man is too far from his buddy; once he is, until he is within the smaller one.</summary>
    internal static float TooFar(bool already) => already ? 20f : 40f;

    /// <summary>The squad's splinter search radius: what is by a buddy.</summary>
    internal static float Radius(Squad squad)
        => squad.Personality != null ? squad.Personality.SplinterSearchRadius : Sain.PersonalityFallback.SplinterSearchRadius;

    /// <summary>
    /// The buddy the walking agent is to stand for, or null: they go to goals by each other and the buddy has fallen too far
    /// behind on the way. Only the one ahead has a buddy behind him, so two never wait for each other.
    /// </summary>
    internal static Agent WaitedFor(Agent agent)
    {
        var squad = agent.Squad;
        if (squad is not { Size: > 1 } || squad.CombatCallerMemberIdx >= 0 || !agent.IsActive
            || agent.Movement.Status != MovementStatus.Moving || !agent.Movement.HasPath
            || agent.SoloExtractRequested || agent.Bot.Memory.IsUnderFire || agent.Bot.Memory.GoalEnemy != null
            || WayGoal(agent) is not { } goal) return null;
        var buddy = Of(squad, agent);
        if (buddy == null || Of(squad, buddy) != agent || WayGoal(buddy) is not { } theirs) return null;
        var radius = Radius(squad);
        if (WaypointSystem.XzDistanceSqr(goal.Position, theirs.Position) > radius * radius
            || WayLeft(buddy, theirs) - WayLeft(agent, goal) <= TooFar(agent.Movement.BuddyWait)
            || RaidTimeExtraction.SecondsUntilDeparture(squad) == 0f) return null;
        return buddy;
    }

    // The goal he is on the way to by ORBIT's own choice; null when ORBIT has him stuck or knows no way.
    private static Waypoint WayGoal(Agent agent)
        => agent.Objective is { Location: { } goal, Status: not ObjectiveStatus.Failed } && !Errands.IsMadeUp(goal)
           && agent.Stuck.Hard.Status == HardStuckStatus.None && !AvoidWalk.Waiting(agent) ? goal : null;

    // What is left to walk: along the path he follows, and straight from its end.
    private static float WayLeft(Agent agent, Waypoint goal)
    {
        var movement = agent.Movement;
        var from = agent.Position;
        var left = 0f;
        if (movement.Status == MovementStatus.Moving && movement.HasPath)
            for (var i = movement.CurrentCorner; i < movement.Path.Length; i++)
            {
                left += Vector3.Distance(from, movement.Path[i]);
                from = movement.Path[i];
            }
        return left + Vector3.Distance(from, goal.Position);
    }

    /// <summary>The buddy the agent's goal is bound to; null when he picks for himself.</summary>
    internal static Agent ToStayBy(Squad squad, Agent agent)
    {
        if (!agent.IsActive || OnLootRun(agent)) return null;
        var buddy = Of(squad, agent);
        if (buddy == null) return null;
        return OnLootRun(buddy) || Of(squad, buddy) != agent || squad.Members.IndexOf(buddy) < squad.Members.IndexOf(agent)
            ? buddy : null;
    }

    /// <summary>Whether a man whose goal is at <paramref name="point"/> stays with <paramref name="buddy"/>.</summary>
    internal static bool Near(Vector3 point, Agent buddy, float radius)
        => WaypointSystem.XzDistanceSqr(point, buddy.Position) <= radius * radius
           || Goal(buddy) is { } goal && WaypointSystem.XzDistanceSqr(point, goal.Position) <= radius * radius;

    /// <summary>
    /// Whether the agent keeps his goal for his buddy's sake, arrived or not: the buddy's own goal, or a wait. A wait
    /// stands until the buddy has moved on from where it was chosen, also one no way led to.
    /// </summary>
    internal static bool Waits(Agent agent, Agent buddy, float radius)
        => agent.Objective.Location is { } own
           && (own.Name == WaitName
               ? WaypointSystem.XzDistanceSqr(agent.Objective.WaitsBy, Centre(buddy)) <= radius * radius
               : own == Goal(buddy) && agent.Objective.Status != ObjectiveStatus.Failed);

    /// <summary>
    /// The goal of a man who stays by his buddy: loot or a patrol point of his own by him, else the buddy's goal where two
    /// can go, else a wait by him. Null only inside an avoided area he is to leave.
    /// </summary>
    internal static Waypoint Pick(WaypointSystem waypoints, Squad squad, Agent agent, Agent buddy, float radius,
        HashSet<int> excluded, bool loot, bool synthetic)
    {
        var goal = Goal(buddy);
        var centre = Centre(buddy);
        if (goal != null) excluded.Add(goal.Id);
        // No corpses: those go by own kills and the squad's loot wait.
        if ((loot || synthetic) && waypoints.FindRoamSplinterForMember(agent.Position, centre, squad, excluded, radius,
                loot, loot, false, synthetic) is { } own)
            return own;
        if (goal is { Category: WaypointCategory.Synthetic or WaypointCategory.Quest }
            && !Errands.IsMadeUp(goal) && goal.Name != "CorpseEscort"
            && !(agent.Objective.Location == goal && agent.Objective.Status == ObjectiveStatus.Failed)
            && !agent.AccessRejectedPoiIds.Contains(goal.Id, agent.Position, Time.time))
            return goal;
        if (AvoidAreas.MustLeave(squad, agent.Position)) return null;
        // A spot of his own round the buddy, as the squad's loot wait picks one: two never stand in one doorway. With
        // none, he waits where he is.
        waypoints.CollectCorpseEscortCover(centre, Covers);
        Occupied.Clear();
        Occupied.Add(buddy.Position);
        var spot = waypoints.TryPickCorpseEscortPosition(agent, centre, centre, Covers, Occupied, NoneRejected,
                squad.Members.IndexOf(agent), out var cover, maxPaths: 6, keepOut: true)
            && !AvoidAreas.MustLeave(squad, cover.Position) ? cover.Position : agent.Position;
        agent.Objective.WaitsBy = centre;
        return waypoints.CreateVirtualWaypoint(spot, WaitName);
    }

    // The goal ORBIT walks him to; one who fights or heals has only his place.
    private static Waypoint Goal(Agent buddy) => buddy.IsActive ? buddy.Objective.Location : null;

    private static Vector3 Centre(Agent buddy) => Goal(buddy)?.Position ?? buddy.Position;

    // Looting, or on the way to loot: such a walk is finished.
    private static bool OnLootRun(Agent agent)
        => agent.Objective.Status == ObjectiveStatus.Looting || agent.LootHandler?.LootTaskRunning == true
           || agent.Objective is { Status: ObjectiveStatus.None or ObjectiveStatus.Moving, Location: { } goal }
           && (goal.Category is WaypointCategory.Corpse or WaypointCategory.ContainerLoot or WaypointCategory.LooseLoot
               || goal.IsAirdrop);

    // His buddy in this squad, while alive, not held by INK and not on the way out.
    private static Agent Of(Squad squad, Agent agent)
    {
        var id = InkBridge.BuddyProfileId(agent.Bot.ProfileId);
        if (id == null) return null;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (member != agent && member.Bot.ProfileId == id)
                return member.Player?.HealthController is { IsAlive: true } && !member.SoloExtractRequested
                    && member.LootExtractSweep == null && !InkBridge.IsInkHeld(member) ? member : null;
        }
        return null;
    }
}
