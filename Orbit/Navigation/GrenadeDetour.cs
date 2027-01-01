using System;
using UnityEngine;

namespace Orbit.Navigation;

// Per awake traveller, independent of the squad's objective and waypoint blacklist.
internal sealed class GrenadeInterruptions
{
    private const float RepeatWindow = 10f;
    private const float MemorySeconds = 20f;
    // Leave a little clearance around the 18 m native reaction range.
    internal const float Radius = 20f;
    private int _count;
    private Vector3 _firstDanger;
    private float _last;
    private Vector3 _firstPosition;
    internal Vector3 Danger { get; private set; }
    internal bool Armed(float now) => _count >= 3 && now - _last <= MemorySeconds;
    internal bool Waiting(int revision, float now) => Plan != null && Revision == revision && Armed(now);
    internal DetourPlan Plan;
    internal int Revision;

    // Starting just inside the radius is normal after an escape.
    internal static bool Clears(Vector3 start, Vector3[] corners, Vector3 danger)
        => KeepOut.Clears(start, corners, danger, Radius, -1f);

    internal bool Observe(Vector3 danger, Vector3 bot, float now)
    {
        var continuing = _count > 0
            && now - _last <= (_count >= 3 ? MemorySeconds : RepeatWindow)
            && (bot - _firstPosition).sqrMagnitude <= 36f && (danger - _firstDanger).sqrMagnitude <= 16f;
        if (!continuing)
        {
            _count = 0;
            _firstPosition = bot;
            _firstDanger = danger;
            Plan = null;
        }
        Danger = danger;
        _last = now;
        _count = Math.Min(_count + 1, 4);
        return _count == 3;
    }
}
