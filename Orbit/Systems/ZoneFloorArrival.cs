using System.Collections.Generic;
using System.Text;
using Orbit.Zones;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

// Loot can be above a catalogue boundary while the walkable floor beneath it is below that boundary.
// Use a tightly sampled target ground only for this edge case, never a tolerance on the whole floor.
internal sealed class ZoneFloorArrival
{
    private readonly Dictionary<Vector3, (Vector3? Ground, float Expires)> _ground = new();

    // why: debug description of the refusing sub-check; null on every gameplay call (no allocation).
    public bool Matches(string map, string floor, Vector3 target, Vector3 position, StringBuilder why = null)
    {
        if (FloorCatalog.Matches(map, floor, position.x, position.y, position.z)) return true;
        if (!FloorCatalog.Matches(map, floor, target.x, target.y, target.z))
        {
            why?.Append($" refused=FloorCatalog(target not on {floor})");
            return false;
        }
        if (!FloorCatalog.Matches(map, floor, position.x, target.y, position.z))
        {
            why?.Append($" refused=FloorCatalog(bot column at targetY not on {floor})");
            return false;
        }
        // Do not bridge storeys, even when a wide NavMesh sample could find one.
        if (Mathf.Abs(target.y - position.y) > 1.25f)
        {
            why?.Append($" refused=height(gap={Mathf.Abs(target.y - position.y):F2} tolerance=1.25)");
            return false;
        }
        if (!_ground.TryGetValue(target, out var cached) || Time.time >= cached.Expires)
        {
            Vector3? ground = null;
            if (NavMesh.SamplePosition(target, out var hit, 1.5f, NavMesh.AllAreas)
                && Mathf.Abs(hit.position.y - target.y) <= 1.25f
                && HorizontalDistanceSqr(hit.position, target) <= .75f * .75f)
                ground = hit.position;
            if (_ground.Count >= 128) _ground.Clear();
            cached = (ground, Time.time + 10f);
            _ground[target] = cached;
        }
        if (!cached.Ground.HasValue)
        {
            why?.Append(" refused=target-ground(no NavMesh within 1.5m, |dy|<=1.25, xz<=0.75)");
            return false;
        }
        if (!NavMesh.SamplePosition(position, out var feet, .75f, NavMesh.AllAreas))
        {
            why?.Append(" refused=feet(no NavMesh within 0.75m)");
            return false;
        }
        if (Mathf.Abs(feet.position.y - position.y) > .5f)
        {
            why?.Append($" refused=feet(navY={feet.position.y:F2} vs botY={position.y:F2} tolerance=0.5)");
            return false;
        }
        if (Mathf.Abs(feet.position.y - cached.Ground.Value.y) <= .5f) return true;
        why?.Append($" refused=ground(feetNavY={feet.position.y:F2} targetGroundY={cached.Ground.Value.y:F2} tolerance=0.5)");
        return false;
    }

    private static float HorizontalDistanceSqr(Vector3 a, Vector3 b)
        => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);
}
