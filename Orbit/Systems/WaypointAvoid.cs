using System.Collections.Generic;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Sain;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

/// <summary>The dispatcher's part in the avoided areas: what happens when the only goals left lie inside one.</summary>
public partial class WaypointSystem
{
    /// <summary>The step after the near search: farther away, or the table when a goal inside an area is what is left.</summary>
    private IEnumerable<Waypoint> SearchBeyond(DispatchSearch search, Entity entity, Vector2Int center, bool roams, bool exhausted)
    {
        search.Avoided ??= search.AvoidedKill;
        // Nothing near at all, and a plan waits for an area: its step is what is left.
        var state = search.Squad.Avoid;
        if (search.Avoided == null && AvoidAreas.Any(search.Squad) && state.PlanIsPaused
            && AvoidAreas.Holds(search.Squad, state.PlanPausedStep))
            search.Avoided = CreateVirtualWaypoint(state.PlanPausedStep, "PlanStep");
        if (search.Avoided != null)
        {
            foreach (var point in SearchPastAvoided(search, entity, center, roams)) yield return point;
            yield break;
        }
        foreach (var point in roams ? SearchFar(search, entity) : exhausted ? SearchOutward(search, entity, center) : [])
        { yield return point; if (point != null) yield break; }
        if (search.Avoided == null) yield break;
        // The farther search met only goals inside an area: nothing free is left anywhere it looked.
        var squad = search.Squad;
        var kind = AvoidedKind(squad, search.Avoided);
        var leader = LeaderPersonality(squad);
        foreach (var step in SettleAvoided(search, search.Avoided, kind, leader, AvoidChoice.Of(leader, kind, freeFarther: false)))
            yield return step;
    }

    // A squad that keeps to its corner looks outward at once, not after three failures.
    private IEnumerable<Waypoint> SearchPastAvoided(DispatchSearch search, Entity entity, Vector2Int center, bool roams)
    {
        var squad = search.Squad;
        var goal = search.Avoided;
        var kind = AvoidedKind(squad, goal);
        var leader = LeaderPersonality(squad);
        var ifFound = AvoidChoice.Of(leader, kind, freeFarther: true);
        var decision = AvoidChoice.Of(leader, kind, freeFarther: false);
        // The farther search costs path queries: only when its result can change the answer.
        if (ifFound != decision)
            foreach (var point in roams ? SearchFar(search, entity) : SearchOutward(search, entity, center))
            {
                if (point == null) { yield return null; continue; }
                decision = ifFound;
                if (decision != AvoidDecision.GoFarther) break;
                search.WentFarther = true;
                Log.Debug($"{squad} avoided area: goes farther to {point} instead of {goal} ({kind}, {leader})");
                yield return point;
                yield break;
            }
        foreach (var step in SettleAvoided(search, goal, kind, leader, decision)) yield return step;
    }

    /// <summary>Nothing free is taken instead of the avoided goal: the squad waits for it or walks through to it.</summary>
    private IEnumerable<Waypoint> SettleAvoided(DispatchSearch search, Waypoint goal, AvoidedGoalKind kind,
        PersonalityArchetype leader, AvoidDecision decision)
    {
        var squad = search.Squad;
        if (decision == AvoidDecision.Wait)
        {
            AvoidAreas.Wait(squad);
            Log.Debug($"{squad} avoided area: waits for {goal} ({kind}, {leader})");
            yield break;
        }
        AvoidAreas.WalkThrough(squad, goal);
        Log.Debug($"{squad} avoided area: walks through to {goal} ({kind}, {leader})");
        // The goal was left out before its path was asked for.
        foreach (var step in PrepareDispatchPath(search, goal, squad)) yield return step;
        if (!EligibleButForAreas(squad, goal) || !_waypointCells.TryGetValue(goal.Id, out var cell)) yield break;
        search.Cell = cell;
        search.WalkThrough = goal;
        yield return goal;
    }

    // Questions, asked by whoever considers a place: they change nothing.

    private static bool LeaderWalksThrough(Squad squad)
        => AvoidChoice.Of(LeaderPersonality(squad), AvoidedGoalKind.Task, freeFarther: false) == AvoidDecision.WalkThrough;

    /// <summary>True when a plan's place lies in an area the leader doesn't walk through.</summary>
    internal static bool AvoidsPlace(Squad squad, Vector3 place)
        => AvoidAreas.Holds(squad, place) && !LeaderWalksThrough(squad);

    /// <summary>
    /// The one question a camp or ambush asks before it is offered and while it lasts. The answer holds until the set of
    /// areas changes: its place lies inside and the leader doesn't walk through, or no walk got there.
    /// </summary>
    internal static bool SiteAvoided(Squad squad, Vector3 site)
        => AvoidsPlace(squad, site) || AvoidAreas.NoWaySite(squad, site);

    /// <summary>
    /// For a running camp or camp approach, once a tick: notes that the leader walks through to its place, and says
    /// whether it waits for a bot held by an area (<see cref="AvoidAreas.HoldsPlan"/>).
    /// </summary>
    internal static bool CampWaits(Squad squad, Vector3 site, Agent actor, bool everybody = false)
    {
        PlanPausesForAreas(squad, site);
        return AvoidAreas.HoldsPlan(squad, actor, everybody);
    }

    /// <summary>
    /// For a plan that is running and holds the squad, once a tick: it notes that the plan walks through, or that it
    /// pauses. It pauses for a bot held by an area (<see cref="AvoidAreas.HoldsPlan"/>), and while a walk of its orders
    /// finds no way round or its step lies in an avoided area, unless the leader walks through. Asked of the step's own place: a paused plan
    /// has given its orders back. A mission that leaves the map never pauses.
    /// </summary>
    internal static bool PlanPausesForAreas(Squad squad, Vector3? step, bool extraction = false, Agent actor = null,
        bool everybody = false)
    {
        if (extraction || !AvoidAreas.Any(squad)) return false;
        var state = squad.Avoid;
        var inside = step is { } target && AvoidAreas.Holds(squad, target);
        var held = inside || state.OrdersBlocked == state.Revision;
        var walks = held && LeaderWalksThrough(squad);
        if (walks)
        {
            if (!state.PlanWalks) Log.Debug($"{squad} avoided area: the plan walks through to {step}");
            state.PlanWalk = state.Revision;
            state.PlanWalkTick = state.Tick;
            if (inside) state.PlanWalkStep = step.Value;
        }
        if (!(held && !walks) && !AvoidAreas.HoldsPlan(squad, actor, everybody)) return false;
        // The dispatcher counts the step as a task that is left.
        state.PlanPaused = state.Revision;
        state.PlanPausedTick = state.Tick;
        state.PlanPausedStep = step ?? squad.Leader.Position;
        return true;
    }

    private AvoidedGoalKind AvoidedKind(Squad squad, Waypoint goal)
    {
        if (squad.Avoid.PlanIsPaused || goal.Category == WaypointCategory.Quest)
            return AvoidedGoalKind.Task;
        if (goal.Category == WaypointCategory.Corpse || goal.IsAirdrop) return AvoidedGoalKind.Valuable;
        if (squad.MainObjectives != null)
        {
            var cell = WorldToCell(goal.Position);
            foreach (var main in squad.MainObjectives)
                if (main.Type == MainObjectiveType.LootValue && !main.Completed && main.LootValueEnteredAt > 0f
                    && main.CellCoords == cell)
                    return AvoidedGoalKind.Valuable;
        }
        return AvoidedGoalKind.Ordinary;
    }

    /// <summary>The leader's INK personality, by name for scavs too. Kept once known; Average until then.</summary>
    private static PersonalityArchetype LeaderPersonality(Squad squad)
    {
        if (!ServerConfig.Personalities.Enabled) return PersonalityArchetype.Average;
        var state = squad.Avoid;
        if (state.PersonalityOf != squad.Leader)
        {
            state.PersonalityOf = squad.Leader;
            state.PersonalityName = null;
        }
        state.PersonalityName ??= CombatAiMods.PersonalityName(squad.Leader.Bot);
        return SainPersonality.MapBrainToArchetype(state.PersonalityName);
    }

    /// <summary>The filters that hold even in <c>PickFromCell</c>'s relaxed pick, without the areas and without a path query.</summary>
    private readonly NavMeshPath _wayPath = new();

    private void JudgeWayTo(Squad squad, Waypoint point)
    {
        // Nothing is judged from where the leader stands inside: its way out is not the goal's way.
        if (squad.Leader?.Bot is not { } leader || AvoidAreas.Holds(squad, leader.Position)) return;
        var origin = leader.Position;
        using var timing = PerformanceJournal.Measure(TransitionPhase.WaypointPath, "path-query", point.Name, squad.Id);
        if (NavMesh.CalculatePath(origin, point.Position, NavMesh.AllAreas, _wayPath)
            && !AvoidAreas.FreeWalk(squad, origin, _wayPath.corners))
            AvoidAreas.NoteNoWayRound(squad, point.Id);
    }

    private bool EligibleButForAreas(Squad squad, Waypoint point)
    {
        var coords = WorldToCell(point.Position);
        return MatchesDestinationFloor(ZoneFloorForCell(squad, coords), point)
            && point.Category != WaypointCategory.Exfil
            && (point.Category != WaypointCategory.Quest || SquadOwnsQuest(squad, point))
            && !squad.CompletedPoiIds.Contains(point.Id)
            && !AllAliveMembersValueSkipped(squad, point.Id)
            && !(squad.RecentlyVisitedPoiCooldowns.TryGetValue(point.Id, out var visited) && Time.time < visited)
            && !(IsLootCategory(point.Category) && IsLootCooldownActive(squad, coords) && !CellHasRuntimeLootPoi(_cells[coords.x, coords.y]))
            && CanDiscoverCorpse(squad, point)
            && !_claims.ContainsKey(point.Id)
            && !IsSquadKnownUnreachable(squad, point.Id)
            && SquadCanUseWaypoint(squad, IsSquadPmc(squad), point)
            && HasMemberAccess(squad, point);
    }
}
