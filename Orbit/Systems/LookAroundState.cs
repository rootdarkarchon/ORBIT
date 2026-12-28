using System;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// One body's looking about: what <see cref="LookSystem"/> has it glancing at and when it looks next. The random stream is
/// per body, so bots don't move in step and the game's shared stream stays untouched.
/// </summary>
internal sealed class LookAroundState
{
    internal bool Active, Moving;
    /// <summary>Signed angle of the current glance from <see cref="Forward"/>, degrees.</summary>
    internal float Yaw;
    internal float Start, End, NextAt, NextReport;
    /// <summary>The way he travels, or the way he faced when he stopped; flat.</summary>
    internal Vector3 Forward;
    /// <summary>World direction of the current glance, for the mates beside him.</summary>
    internal Vector3 Direction;
    internal int Side;
    /// <summary>The next glance goes to the other side of the last.</summary>
    internal bool CrossOver;
    /// <summary>The head ORBIT claimed through this state, and the last frame it wrote it.</summary>
    internal BotHeadData Head;
    internal int HeadFrame;
    private float _ramp;
    private uint _random;

    internal void Begin(int agentId, bool moving, float now)
    {
        if (_random == 0) _random = unchecked((uint)(agentId + 1) * 2654435761u) | 1u;
        Active = true;
        CrossOver = false;
        Moving = moving;
        Start = End = 0f;
        NextAt = now + (moving ? Range(.5f, 3f) : Range(.3f, 1.2f));
    }

    internal void Suspend()
    {
        Active = false;
        Start = End = 0f;
    }

    internal bool Glancing(float now) => Active && now < End;

    internal void Glance(float yaw, Vector3 direction, float hold, float gap, float now)
    {
        Yaw = yaw;
        Side = yaw < 0f ? -1 : 1;
        Direction = direction;
        // A bigger turn takes longer: a standing body's eased envelope then peaks near 270 degrees a second.
        _ramp = Math.Max(.35f, Math.Abs(yaw) / 180f);
        Start = now;
        End = now + 2f * _ramp + hold;
        NextAt = End + gap;
    }

    internal float CurrentYaw(float now)
        => now >= End ? 0f : Yaw * Ease((now - Start) / _ramp) * Ease((End - now) / _ramp);

    internal float Range(float min, float max)
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return min + (max - min) * ((_random >> 8) / 16777216f);
    }

    private static float Ease(float value)
    {
        var t = Mathf.Clamp01(value);
        return t * t * (3f - 2f * t);
    }
}
