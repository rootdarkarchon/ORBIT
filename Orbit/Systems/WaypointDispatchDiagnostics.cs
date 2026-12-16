using Orbit.Entities;
using UnityEngine;

namespace Orbit.Systems;

public partial class WaypointSystem
{
    /// <summary>
    /// Debug only (allocates): why a dispatch from <paramref name="requestPos"/> found nothing, summarised for the request
    /// cell. Each waypoint is counted under the first filter that excludes it; <c>otherwiseOpen</c> waypoints were refused
    /// by the per-pick filters that <c>PickFromCell</c> already reports (reachability, distance, doors, value skips).
    /// </summary>
    internal string DescribeDispatchStarvation(Squad squad, Vector3 requestPos)
    {
        var coords = WorldToCell(requestPos);
        if (!IsValidCell(coords))
            return $"requestCell={coords} invalid, map-wide search {(FactionLocalOnly(squad) ? "skipped (faction local-only)" : "ran")}";
        var waypoints = _cells[coords.x, coords.y].Waypoints;
        var zoneFloor = ZoneFloorForCell(squad, coords);
        int offZoneFloor = 0, completed = 0, claimed = 0, knownUnreachable = 0, recentVisit = 0, open = 0;
        var now = Time.time;
        foreach (var point in waypoints)
        {
            if (!MatchesDestinationFloor(zoneFloor, point)) offZoneFloor++;
            else if (squad.CompletedPoiIds.Contains(point.Id)) completed++;
            else if (_claims.ContainsKey(point.Id)) claimed++;
            else if (IsSquadKnownUnreachable(squad, point.Id)) knownUnreachable++;
            else if (squad.RecentlyVisitedPoiCooldowns.TryGetValue(point.Id, out var until) && now < until) recentVisit++;
            else open++;
        }
        return $"requestCell={coords} waypoints={waypoints.Count} zoneFloor={zoneFloor ?? "all"} offZoneFloor={offZoneFloor} completed={completed} claimed={claimed} knownUnreachable={knownUnreachable} recentVisit={recentVisit} otherwiseOpen={open} squadMemory={squad.CompletedPoiIds.Count}";
    }
}
