using Orbit.Entities;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Interop;

/// <summary>The way out for a bot that has to wait and stands inside an avoided area.</summary>
internal static class AvoidExit
{
    // Outward beyond the radius, so that stopping short by the arrival radius still ends outside.
    private const float Clearance = 5f;
    private const float Arrival = 4f;
    private static readonly float[] Bearings = [0f, 45f, -45f, 90f, -90f];
    private static NavMeshPath _path;
    private static int _queryFrame = -1;

    /// <summary>
    /// Tries the next point outside the areas, straight out first, then the same bearings farther out for a neighbouring
    /// area. At most one path query per frame for all bots.
    /// Leaves <see cref="AgentAvoidState.ExitCandidate"/> at -1 once a way is found or none is left to try.
    /// </summary>
    internal static bool TryFind(Squad squad, Agent agent, out Vector3 exit)
    {
        var state = agent.Avoid;
        var position = agent.Position;
        exit = position;
        if (state.ExitCandidate < 0 || _queryFrame == Time.frameCount) return false;
        if (!AvoidAreas.Containing(squad, position, out var centre, out var radius))
        {
            state.ExitCandidate = -1;
            return false;
        }
        var away = position - centre;
        away.y = 0f;
        away = away.sqrMagnitude > .01f ? away.normalized : Vector3.right;
        while (state.ExitCandidate < Bearings.Length * 2)
        {
            var candidate = state.ExitCandidate++;
            var bearing = Bearings[candidate % Bearings.Length] * Mathf.Deg2Rad;
            var cos = Mathf.Cos(bearing);
            var sin = Mathf.Sin(bearing);
            var reach = radius * (1 + candidate / Bearings.Length) + Clearance;
            var point = new Vector3(centre.x + (away.x * cos - away.z * sin) * reach, position.y,
                centre.z + (away.x * sin + away.z * cos) * reach);
            if (!NavMesh.SamplePosition(point, out var hit, Clearance, NavMesh.AllAreas)
                || AvoidAreas.Holds(squad, hit.position, Arrival)) continue;
            _queryFrame = Time.frameCount;
            _path ??= new NavMeshPath();
            if (!NavMesh.CalculatePath(position, hit.position, NavMesh.AllAreas, _path)
                || _path.status != NavMeshPathStatus.PathComplete
                || !AvoidAreas.FreeWay(squad, position, _path.corners)) return false;
            state.ExitCandidate = -1;
            exit = hit.position;
            return true;
        }
        state.ExitCandidate = -1;
        return false;
    }
}
