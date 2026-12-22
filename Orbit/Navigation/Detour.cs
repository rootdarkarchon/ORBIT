using System;
using System.Collections.Generic;
using UnityEngine;

namespace Orbit.Navigation;

/// <summary>
/// The one rule for a walk past a round place: a grenade's sphere, or the flat disc of an avoided area with a storey height.
/// </summary>
internal static class KeepOut
{
    /// <summary>
    /// True when no segment enters the place, no segment from inside it first leads closer to its centre, and the walk ends
    /// outside.
    /// </summary>
    /// <param name="halfHeight">Negative for a sphere, else how far above and below the centre the flat disc counts.</param>
    internal static bool Clears(Vector3 start, Vector3[] corners, Vector3 centre, float radius, float halfHeight)
    {
        if (corners == null || corners.Length == 0) return false;
        var sphere = halfHeight < 0f;
        var from = start - centre;
        foreach (var corner in corners)
        {
            var to = corner - centre;
            var a = from;
            var segment = to - from;
            if (!sphere) a.y = segment.y = 0f;
            var length = segment.sqrMagnitude;
            var dot = a.x * segment.x + a.y * segment.y + a.z * segment.z;
            var closest = length > .000001f ? Mathf.Clamp01(-dot / length) : 0f;
            var near = (a + segment * closest).sqrMagnitude;
            if (Inside(from, radius, halfHeight))
            {
                if (near + .01f < a.sqrMagnitude) return false;
            }
            else if (near + .01f < radius * radius)
            {
                if (sphere) return false;
                // The part of the segment over the disc, and whether it passes through the storey there.
                float enter = 0f, leave = 1f;
                if (length > .000001f)
                {
                    var half = Mathf.Sqrt(Mathf.Max(0f, dot * dot - length * (a.sqrMagnitude - radius * radius)));
                    enter = Mathf.Clamp01((-dot - half) / length);
                    leave = Mathf.Clamp01((-dot + half) / length);
                }
                var y0 = from.y + (to.y - from.y) * enter;
                var y1 = from.y + (to.y - from.y) * leave;
                if (Mathf.Min(y0, y1) <= halfHeight && Mathf.Max(y0, y1) >= -halfHeight) return false;
            }
            from = to;
        }
        return !Inside(from, radius, halfHeight);
    }

    private static bool Inside(Vector3 offset, float radius, float halfHeight)
        => halfHeight < 0f
            ? offset.sqrMagnitude < radius * radius
            : offset.x * offset.x + offset.z * offset.z <= radius * radius && Mathf.Abs(offset.y) <= halfHeight;
}

/// <summary>The search for a way round a place: two points beside it, up to four tries.</summary>
internal sealed class DetourPlan
{
    private readonly Vector3 _origin, _target, _centre, _forward, _side;
    private readonly float _radius;
    private readonly Func<Vector3, Vector3[], bool> _clears;
    private readonly List<Vector3> _corners = new();
    private int _attempt, _leg;
    private bool _tried, _gotPast;
    internal Vector3[] Result { get; private set; }
    internal bool Exhausted => _attempt >= 4;
    /// <summary>True when ways were tried and none got beyond the place: they all failed before their last leg.</summary>
    internal bool NeverGotPast => _tried && !_gotPast;

    /// <param name="centre">The place that is crossed; the two points lie beside it.</param>
    /// <param name="clears">True when a walk from a start along these corners may be taken.</param>
    internal DetourPlan(Vector3 origin, Vector3 target, Vector3 centre, float radius, bool targetInside,
        Func<Vector3, Vector3[], bool> clears)
    {
        _origin = origin;
        _target = target;
        _centre = centre;
        _radius = radius;
        _clears = clears;
        var direction = target - origin;
        direction.y = 0;
        _forward = direction.normalized;
        _side = new Vector3(-_forward.z, 0, _forward.x);
        if (targetInside || _forward.sqrMagnitude < .5f) _attempt = 4;
    }

    // One step issues at most one path query. The caller shares the frame budget across bots.
    internal void Step(Func<Vector3, Vector3?> sample, Func<Vector3, Vector3, Vector3[]> path)
    {
        if (Exhausted || Result != null) return;
        _tried = true;
        var from = _leg == 0 ? _origin : _corners[_corners.Count - 1];
        Vector3? destination = _target;
        if (_leg < 2)
        {
            var clearance = _attempt < 2 ? _radius + 6f : _radius + 16f;
            var side = (_attempt % 2 == 0 ? 1 : -1) * clearance;
            var pivot = _centre + _forward * (_leg == 0 ? -clearance : clearance) + _side * side;
            pivot.y = _origin.y;
            destination = sample(pivot);
        }
        var corners = destination.HasValue ? path(from, destination.Value) : null;
        if (corners == null || !_clears(from, corners))
        {
            _attempt++;
            _leg = 0;
            _corners.Clear();
            return;
        }
        // The two legs share their sampled endpoint. Keep exactly one copy of the seam.
        for (var i = _leg == 0 ? 0 : 1; i < corners.Length; i++) _corners.Add(corners[i]);
        if (++_leg == 2) _gotPast = true;
        else if (_leg == 3) Result = _corners.ToArray();
    }
}
