using System.Collections.Generic;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Sain;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>The dispatcher's part in the avoided areas: what happens when the only goals left lie inside one.</summary>
public partial class WaypointSystem
{
    /// <summary>The step after the near search: farther away, or the table when a goal inside an area is what is left.</summary>
    private IEnumerable<Waypoint> SearchBeyond(DispatchSearch search, Entity entity, Vector2Int center, bool roams, bool exhausted)
    {
        search.Avoided ??= search.AvoidedKill;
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

    private AvoidedGoalKind AvoidedKind(Squad squad, Waypoint goal)
    {
        if (goal.Category == WaypointCategory.Quest) return AvoidedGoalKind.Task;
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
