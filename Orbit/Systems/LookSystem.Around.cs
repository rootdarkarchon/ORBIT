using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Tasks.Actions;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

/// <summary>
/// Looking about while nothing needs the eyes (<c>patrol_look_around</c>): a lone bot and every squad member alike. On the way
/// he mostly looks along it, glances to a side now and then and rarely over a shoulder; standing he looks around quicker and
/// wider. A squad member leans to his own flank, the point man keeps to the front, and mates close by don't glance the same way
/// together. BSG turns the whole body with the look (<c>BotSteering.SetXAngle</c> rotates the player), so a glance is a turn of
/// the body while ORBIT keeps feeding the walk as world direction: nothing glances while the mover needs the heading.
/// </summary>
public partial class LookSystem
{
    private const float GlanceRotateSpeed = 360f;
    private const float MateRangeSqr = 15f * 15f;
    private const float WallProbeMetres = 2f;
    private const float NarrowProbeMetres = 1.2f;
    private const float WatchReportSeconds = 30f;

    /// <summary>False when the bot's state leaves no room to look about: the caller does what it does without the setting.</summary>
    private static bool MayLookAround(Agent agent)
        => agent.TaskAssignment.Task is null or GotoObjectiveAction
            && agent.Objective.Status is not (ObjectiveStatus.Looting or ObjectiveStatus.Extracting)
            && !agent.SoloExtractIsEmergency
            && !agent.Movement.Prone && agent.Movement.Travel?.Paused != true
            && agent.Stuck.Soft.Status == SoftStuckStatus.None
            && !agent.Bot.Memory.IsUnderFire && agent.Bot.Memory.GoalEnemy == null
            && !agent.Bot.Medecine.Using && !agent.Bot.DoorOpener.Interacting
            && Time.time >= agent.Movement.DoorInteractHoldUntil
            && !agent.Player.Physical.Sprinting
            && agent.Squad?.Rush?.Owns(agent) != true;

    /// <summary>
    /// True while the walk leaves the heading free: the mover fed this body on this frame with no door at hand and no sprint
    /// wanted, and the path ahead has no stairs, no sharp turn close by and is not about to end.
    /// </summary>
    private static bool HeadingFree(Agent agent)
    {
        var movement = agent.Movement;
        if (movement.Status != MovementStatus.Moving || movement.SquadTravel.HeadingFreeFrame != Time.frameCount) return false;
        if ((movement.Target - agent.Position).sqrMagnitude <= 16f) return false;

        var corner = movement.CurrentCorner;
        var end = movement.Path[corner];
        var segment = end - (corner > 0 ? movement.Path[corner - 1] : agent.Position);
        if (IsSteep(segment)) return false;

        if (corner + 1 >= movement.Path.Length || (end - agent.Position).sqrMagnitude > 9f) return true;
        var next = movement.Path[corner + 1] - end;
        if (IsSteep(next)) return false;
        segment.y = next.y = 0f;
        return Vector3.Dot(segment.normalized, next.normalized) > .7f;
    }

    private static bool IsSteep(Vector3 segment)
        => Mathf.Abs(segment.y) > .3f && segment.y * segment.y > .16f * (segment.x * segment.x + segment.z * segment.z);

    /// <summary>
    /// The walk's look: false between glances, so the path look (with its pitch) stays in charge.
    /// </summary>
    private static bool TryGlance(Agent agent, Vector3 pathDirection, out Vector3 direction)
    {
        direction = default;
        var state = agent.Look.Around;
        pathDirection.y = 0f;
        if (pathDirection.sqrMagnitude <= MinDirectionSqr || !MayLookAround(agent) || !HeadingFree(agent))
        {
            state.Suspend();
            return false;
        }

        var now = Time.time;
        if (!state.Active || !state.Moving) state.Begin(agent.Id, moving: true, now);
        state.Forward = pathDirection.normalized;
        if (now >= state.End)
        {
            if (now < state.NextAt) return false;
            StartGlance(agent, state, now);
            if (now >= state.End) return false;
        }

        direction = Quaternion.Euler(0f, state.CurrentYaw(now), 0f) * state.Forward;
        return true;
    }

    /// <summary>
    /// A standing bot looks about around the way he faced when he stopped. False when he may not: the level hold applies.
    /// </summary>
    private static bool TryStandLook(Agent agent)
    {
        var state = agent.Look.Around;
        if (!MayLookAround(agent))
        {
            state.Suspend();
            return false;
        }

        var now = Time.time;
        if (!state.Active || state.Moving)
        {
            // Stopping mid-glance keeps the way he was going as his front.
            if (!state.Active) state.Forward = Quaternion.Euler(0f, agent.Player.Rotation.x, 0f) * Vector3.forward;
            state.Begin(agent.Id, moving: false, now);
        }
        if (now >= state.End && now >= state.NextAt) StartGlance(agent, state, now);

        agent.Bot.Steering.LookToDirection(Quaternion.Euler(0f, state.CurrentYaw(now), 0f) * state.Forward, GlanceRotateSpeed);
        return true;
    }

    /// <summary>
    /// Picks where to look next. NavMesh queries only, a handful per glance and none between them: an edge within two metres
    /// counts as a wall beside him, edges close on both sides as a narrow way. A railing or a drop reads the same as a wall.
    /// </summary>
    private static void StartGlance(Agent agent, LookAroundState state, float now)
    {
        var forward = state.Forward;
        var moving = state.Moving;
        if (moving)
        {
            var right = new Vector3(forward.z, 0f, -forward.x) * NarrowProbeMetres;
            if (NavMesh.Raycast(agent.Position, agent.Position + right, out _, NavMesh.AllAreas)
                && NavMesh.Raycast(agent.Position, agent.Position - right, out _, NavMesh.AllAreas))
            {
                state.NextAt = now + state.Range(.7f, 1.5f);
                return;
            }
        }

        var squad = agent.Squad;
        var slot = squad is { Size: > 1 } ? squad.Members.IndexOf(agent) : -1;
        var point = slot == 0;

        // Mostly the other side than last time, but not as a pendulum; a follower leans to his own flank.
        var side = slot > 0 && state.Range(0f, 1f) < .6f ? slot % 2 == 1 ? -1 : 1
            : state.Side != 0 && state.Range(0f, 1f) < .65f ? -state.Side
            : state.Range(0f, 1f) < .5f ? -1 : 1;

        var roll = state.Range(0f, 1f);
        float yaw, hold;
        if (moving)
        {
            var shoulder = !point && roll > .9f;
            yaw = shoulder ? state.Range(125f, 150f)
                : point || roll < .65f ? state.Range(35f, 65f) : state.Range(65f, 95f);
            hold = shoulder ? state.Range(.15f, .35f) : state.Range(.5f, 1.3f);
        }
        else
        {
            yaw = roll < .5f ? state.Range(45f, 90f)
                : point || roll < .8f ? state.Range(90f, 125f) : state.Range(135f, 175f);
            hold = state.Range(.7f, 2.2f);
        }

        // Indoors the body turns less far.
        if (agent.Bot.AIData.EnvironmentId != 0 && moving) yaw = Mathf.Min(yaw, 90f);

        // The wanted glance, the same the other way, then half of it.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var candidate = attempt == 0 ? side * yaw : attempt == 1 ? -side * yaw : side * yaw * .5f;
            var direction = Quaternion.Euler(0f, candidate, 0f) * forward;
            if (MateLooks(agent, direction, now)
                || NavMesh.Raycast(agent.Position, agent.Position + direction * WallProbeMetres, out _, NavMesh.AllAreas))
                continue;

            var gap = moving ? state.Range(1.5f, 5f) : state.Range(.3f, 1.4f);
            state.Glance(candidate, direction, hold, gap, now);
            if (moving && slot >= 0) ReportWatch(agent, state, slot, now);
            return;
        }

        state.NextAt = now + state.Range(.7f, 1.5f);
    }

    /// <summary>True when a squadmate close by is already glancing within 60 degrees of <paramref name="direction"/>.</summary>
    private static bool MateLooks(Agent agent, Vector3 direction, float now)
    {
        var squad = agent.Squad;
        if (squad == null) return false;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var mate = squad.Members[i];
            if (ReferenceEquals(mate, agent) || !mate.Look.Around.Glancing(now)
                || (mate.Position - agent.Position).sqrMagnitude > MateRangeSqr) continue;
            if (Vector3.Dot(mate.Look.Around.Direction, direction) > .5f) return true;
        }
        return false;
    }

    private static void ReportWatch(Agent agent, LookAroundState state, int slot, float now)
    {
        if (now < state.NextReport || !(Log.InfoEnabled || PerformanceJournal.Enabled)) return;
        state.NextReport = now + WatchReportSeconds;
        var detail = $"slot={slot + 1}/{agent.Squad.Size} requestedYaw={state.Yaw:F1} lane={agent.Movement.SquadTravel.LaneWidth:F2} moving=True";
        if (Log.InfoEnabled) Log.Info($"TRAVEL WATCH: {agent} {detail}");
        PerformanceJournal.Event("travel-watch", agent.Bot.Profile.Id, detail, agent.Squad.Id);
    }
}
