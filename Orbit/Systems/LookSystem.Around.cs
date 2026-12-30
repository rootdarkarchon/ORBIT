using System.Runtime.CompilerServices;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Tasks.Actions;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

/// <summary>
/// Looking about while nothing needs the eyes (<c>patrol_look_around</c>): a lone bot and every squad member alike. On the way
/// he holds free look as a player does: the body and the walk stay on the path and only the head glances to a side
/// (<c>Player.Look</c>, which the game clamps to <c>MOUSE_LOOK_HORIZONTAL_LIMIT</c>, 40 degrees). Standing he looks around
/// quicker and wider with the whole body. A squad member leans to his own flank, the point man keeps to the front, and mates
/// close by don't glance the same way together. <c>BotOwner.LookDirection</c> is the body's heading only; the head points at
/// it turned by <c>-Player.HeadRotation.y</c> degrees about the vertical.
/// </summary>
public partial class LookSystem
{
    private const float StandRotateSpeed = 360f;
    private const float HeadTurnDegreesPerSecond = 180f;
    private const float MateRangeSqr = 15f * 15f;
    private const float WallProbeMetres = 2f;
    private const float NarrowProbeMetres = 1.2f;
    private const float WatchReportSeconds = 30f;

    private static readonly ConditionalWeakTable<BotHeadData, LookAroundState> HeadOwners = new();

    /// <summary>
    /// True while ORBIT writes this head, so the game's own patrol turns (<c>BotHeadData.UpdateHeadRotation</c>) stay out. The claim
    /// lapses by itself a frame after ORBIT stops renewing it, and never holds while the game turns the head at an enemy
    /// (<c>EnemyVisibility</c>).
    /// </summary>
    internal static bool OwnsHead(BotHeadData head)
        => head.State != BotHeadData.EHeadState.EnemyVisibility
            && HeadOwners.TryGetValue(head, out var state) && Time.frameCount - state.HeadFrame <= 1;

    /// <summary>
    /// Claims the head of a bot on patrol and eases it to <paramref name="yaw"/> degrees right of the body. Guard, loot and other
    /// tasks and a bot with an enemy, under fire or turning its head at one keep the game's head.
    /// </summary>
    private static void KeepHead(Agent agent, float yaw)
    {
        if (agent.TaskAssignment.Task is not (null or GotoObjectiveAction)
            || agent.Bot.Memory.IsUnderFire || agent.Bot.Memory.GoalEnemy != null)
            return;

        var head = agent.Bot.HeadData;
        if (head.State == BotHeadData.EHeadState.EnemyVisibility) return;

        var state = agent.Look.Around;
        if (!ReferenceEquals(state.Head, head))
        {
            HeadOwners.AddOrUpdate(head, state);
            state.Head = head;
        }
        state.HeadFrame = Time.frameCount;

        // HeadRotation.y grows to the left, and Look subtracts its first argument from it.
        var current = agent.Player.HeadRotation.y;
        var target = -yaw;
        if (current == target) return;
        agent.Player.Look(current - Mathf.MoveTowards(current, target, HeadTurnDegreesPerSecond * Time.deltaTime), 0f, withReturn: false);
    }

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
    /// True while the walk leaves room for a glance: the mover fed this body on this frame (no vault, jump or door hold) with no
    /// door at hand and no sprint wanted, and there are no stairs underfoot or just ahead.
    /// </summary>
    private static bool WalkAllowsGlance(Agent agent)
    {
        var movement = agent.Movement;
        if (movement.Status != MovementStatus.Moving || movement.SquadTravel.WalkingFreeFrame != Time.frameCount) return false;

        var corner = movement.CurrentCorner;
        var end = movement.Path[corner];
        if (IsSteep(end - (corner > 0 ? movement.Path[corner - 1] : agent.Position))) return false;
        return corner + 1 >= movement.Path.Length || (end - agent.Position).sqrMagnitude > 9f
            || !IsSteep(movement.Path[corner + 1] - end);
    }

    internal static bool IsSteep(Vector3 segment)
        => Mathf.Abs(segment.y) > .3f && segment.y * segment.y > .16f * (segment.x * segment.x + segment.z * segment.z);

    /// <summary>Where the walking head should be, degrees right of the way; zero between glances.</summary>
    private static float WalkGlance(Agent agent, Vector3 pathDirection)
    {
        var state = agent.Look.Around;
        pathDirection.y = 0f;
        if (pathDirection.sqrMagnitude <= MinDirectionSqr || !MayLookAround(agent) || !WalkAllowsGlance(agent))
        {
            state.Suspend();
            return 0f;
        }

        var now = Time.time;
        if (!state.Active || !state.Moving) state.Begin(agent.Id, moving: true, now);
        state.Forward = pathDirection.normalized;
        if (now >= state.End && now >= state.NextAt) StartGlance(agent, state, now);
        return state.CurrentYaw(now);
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

        agent.Bot.Steering.LookToDirection(Quaternion.Euler(0f, state.CurrentYaw(now), 0f) * state.Forward, StandRotateSpeed);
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
        var side = state.CrossOver ? -state.Side
            : slot > 0 && state.Range(0f, 1f) < .6f ? slot % 2 == 1 ? -1 : 1
            : state.Side != 0 && state.Range(0f, 1f) < .65f ? -state.Side
            : state.Range(0f, 1f) < .5f ? -1 : 1;

        float yaw, hold;
        if (moving)
        {
            yaw = point ? state.Range(25f, 35f) : state.Range(30f, 40f);
            hold = state.Range(.4f, 1.2f);
        }
        else
        {
            var roll = state.Range(0f, 1f);
            yaw = roll < .5f ? state.Range(45f, 90f)
                : point || roll < .8f ? state.Range(90f, 125f) : state.Range(135f, 175f);
            hold = state.Range(.7f, 2.2f);
        }

        // The wanted glance, the same the other way, then half of it.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var candidate = attempt == 0 ? side * yaw : attempt == 1 ? -side * yaw : side * yaw * .5f;
            var direction = Quaternion.Euler(0f, candidate, 0f) * forward;
            if (MateLooks(agent, direction, now)
                || NavMesh.Raycast(agent.Position, agent.Position + direction * WallProbeMetres, out _, NavMesh.AllAreas))
                continue;

            // Now and then he checks one side and straight after it the other.
            state.CrossOver = moving && !state.CrossOver && state.Range(0f, 1f) < .35f;
            var gap = !moving ? state.Range(.3f, 1.4f) : state.CrossOver ? state.Range(.1f, .4f) : state.Range(1.5f, 4f);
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
