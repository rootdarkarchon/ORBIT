using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using Orbit.Entities;
using Orbit.Helpers;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// Drives the bot's head-look direction. By default it points the bot's gaze at a look-ahead point along its
/// current path, so the head turns into corners ahead of the body; with <c>patrol_look_around</c> on it also has the bot look
/// about while walking (head) and standing (body), see <c>LookSystem.Around.cs</c>. Tasks that need a specific look target
/// (loot inspection, watching a cover sector) set <c>agent.Look.Target</c> directly and this system honours
/// that override.
/// </summary>
public partial class LookSystem
{
    private const float MoveLookAheadDistSqr = 1.5f;
    private const float MoveTargetProxmityDistSqr = 1f;
#if SPT5
    private const float MinWalkSpeedSqr = .3f * .3f;
#endif
    private const float HoldRotateSpeed = 180f;
    private const float MinDirectionSqr = 1e-6f;
    private const float LevelSlopeSqr = 1e-6f;

    public static void Update(List<Agent> liveAgents)
    {
#if SPT5
        var now = Time.time;
#endif
        for (var i = 0; i < liveAgents.Count; i++)
        {
            var agent = liveAgents[i];

            if (!agent.IsActive)
            {
                agent.Movement.SquadTravel.Suspend();
                agent.Look.Around.Suspend();
                agent.Look.Target = null;
                continue;
            }

#if SPT5
            // Post-combat hold: keep the facing SAIN left, so a quick SAIN -> ORBIT -> SAIN hand-back shows nothing.
            if (now < agent.PostCombatHoldUntil)
            {
                agent.Movement.SquadTravel.Suspend();
                continue;
            }

#endif
            // Dormant body: Steering lives on the disabled GameObject, and a sleeper has no gaze to fake.
            if (agent.IsDormant)
            {
                agent.Look.Around.Suspend();
                continue;
            }

            var lookAround = ServerConfig.General.PatrolLookAround;
            var headYaw = UpdateBody(agent, lookAround);
            if (lookAround) KeepHead(agent, headYaw);
        }
    }

    /// <summary>
    /// Steers one awake body's look. Returns where the head should point off the body, degrees to the right: a walking glance,
    /// else straight.
    /// </summary>
    private static float UpdateBody(Agent agent, bool lookAround)
    {
        var bot = agent.Bot;
        var movement = agent.Movement;

        if (agent.Look.Target != null)
        {
            agent.Look.Around.Suspend();
            return 0f;
        }

        var standing = !movement.HasPath || (movement.Path[^1] - agent.Position).sqrMagnitude <= MoveTargetProxmityDistSqr;
#if SPT5
        // Face along the path only while walking. A bot standing on a path it isn't following (looting, healing,
        // waiting for its squad) whipped round at 540 deg/s to face the next corner, then back to its loot
        // (2026-12-16, Customs Dorms filing cabinets). Standing, it keeps the facing its action gave it.
        if (!standing)
        {
            var velocity = agent.Player?.Velocity ?? Vector3.zero;
            velocity.y = 0f;
            standing = velocity.sqrMagnitude < MinWalkSpeedSqr;
        }
#endif
        if (standing)
        {
            if (!lookAround || !TryStandLook(agent))
                HoldLevelLook(agent);
            return 0f;
        }

        var position = agent.Position;
        var fwdPoint = PathHelper.CalcForwardPoint(movement.Path, position, movement.CurrentCorner, MoveLookAheadDistSqr);
        var lookDirection = fwdPoint - position;
        if (lookDirection.sqrMagnitude <= MinDirectionSqr)
        {
            // LookToDirection ignores a zero direction but still switches to Direction mode, which would then replay the stale (default) custom direction.
            LookLevel(agent);
            return 0f;
        }

        lookDirection.Normalize();
        using var steering = TransitionPerformance.Measure(TransitionPhase.LookSteering);
        // With the setting on the body keeps to the way and the head does the looking, for a lone bot and a squad alike.
        if (!lookAround && SquadTravel.TryLook(agent, out var watchDirection))
            bot.Steering.LookToDirection(watchDirection, 145f);
        else bot.Steering.LookToDirection(lookDirection, 540f);
        return lookAround ? WalkGlance(agent, lookDirection) : 0f;
    }

    /// <summary>
    /// Keeps an agent that has neither a path nor a look target looking level along its current heading. ORBIT stops the
    /// builtin mover, so <c>BotOwner.Destination</c> (<c>Mover.TargetPoint</c>) stays empty, and <c>BotOwner.FixedUpdate</c> still runs
    /// <c>BotSteering.Steering()</c>. Its live look vector <c>_lookDirection</c> starts at <c>Vector3.one</c> and only gets replaced
    /// when a mode computes it: <c>ToDestPoint</c> needs a destination, <c>ToMovingDirection</c> copies the mover's stale
    /// <c>DirCurPoint</c> (also <c>Vector3.one</c>), <c>Direction</c> copies a custom direction that may never have been set. In every
    /// such case the pitch locks at -35 degrees (looking up) and the yaw at 45 degrees for as long as nothing else looks. So the look is
    /// re-asserted level whenever the live vector is not level, whichever mode holds it. <c>ToCustomPoint</c> is exempt: it recomputes the
    /// vector from its point every tick (loot inspection calls it without a <c>Look.Target</c>). A level vector is never touched, so a settled
    /// agent costs one property read; the call repeats only until the next <c>FixedUpdate</c> has applied it.
    /// </summary>
    private static void HoldLevelLook(Agent agent)
    {
        var steering = agent.Bot.Steering;
        if (steering.SteeringMode == EBotSteering.ToCustomPoint || IsLevel(steering.LookDirection))
            return;

        LookLevel(agent);
    }

    /// <summary>
    /// True when <paramref name="direction"/> has a horizontal part and its pitch is under about 0.06 degrees.
    /// </summary>
    private static bool IsLevel(Vector3 direction)
    {
        var flatSqr = direction.x * direction.x + direction.z * direction.z;
        return flatSqr > MinDirectionSqr && direction.y * direction.y <= LevelSlopeSqr * flatSqr;
    }

    private static void LookLevel(Agent agent)
    {
        // Player.Rotation.x is the yaw BotSteering.SetXAngle compares against atan2(dir.x, dir.z), so this direction turns the bot by zero.
        agent.Bot.Steering.LookToDirection(Quaternion.Euler(0f, agent.Player.Rotation.x, 0f) * Vector3.forward, HoldRotateSpeed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LookToPoint(Agent agent, Vector3 target, float rotateSpeed = 180f)
    {
        agent.Look.Target = target;
        agent.Look.Type = LookType.Position;
        agent.Bot.Steering.LookToPoint(agent.Look.Target.Value, rotateSpeed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void LookToDirection(Agent agent, Vector3 target, float rotateSpeed = 180f)
    {
        agent.Look.Target = target;
        agent.Look.Type = LookType.Direction;
        agent.Bot.Steering.LookToDirection(agent.Look.Target.Value, rotateSpeed);
    }

    /// <summary>
    /// Sample a random direction inside an ellipse-shaped cone around
    /// <paramref name="centerDirection"/>. Used by Guard sweep to pick
    /// the next watch heading.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 RandomDirectionInEllipse(Vector3 centerDirection, float horizontalAngle, float verticalAngle)
    {
        var horizontalOffset = Random.Range(-horizontalAngle / 2f, horizontalAngle / 2f);
        var verticalOffset = Random.Range(-verticalAngle / 2f, verticalAngle / 2f);

        var centerRotation = Quaternion.LookRotation(centerDirection);
        var offsetRotation = Quaternion.Euler(verticalOffset, horizontalOffset, 0f);

        return centerRotation * offsetRotation * Vector3.forward;
    }
}
