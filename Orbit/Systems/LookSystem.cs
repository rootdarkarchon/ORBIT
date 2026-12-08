using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT;
using Orbit.Entities;
using Orbit.Helpers;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// Drives the bot's head-look direction. By default it points the bot's gaze at a look-ahead point along its
/// current path, so the head turns into corners ahead of the body. Tasks that need a specific look target
/// (loot inspection, watching a cover sector) set <c>agent.Look.Target</c> directly and this system honours
/// that override.
/// </summary>
public class LookSystem
{
    private const float MoveLookAheadDistSqr = 1.5f;
    private const float MoveTargetProxmityDistSqr = 1f;
    private const float HoldRotateSpeed = 180f;

    public static void Update(List<Agent> liveAgents)
    {
        for (var i = 0; i < liveAgents.Count; i++)
        {
            var agent = liveAgents[i];

            if (!agent.IsActive)
            {
                agent.Movement.SquadTravel.Suspend();
                agent.Look.Target = null;
                continue;
            }

            // Dormant body: Steering lives on the disabled GameObject, and a sleeper has no gaze to fake.
            if (agent.IsDormant)
                continue;

            var bot = agent.Bot;
            var movement = agent.Movement;

            if (agent.Look.Target != null)
                continue;

            if (!movement.HasPath || (movement.Path[^1] - agent.Position).sqrMagnitude <= MoveTargetProxmityDistSqr)
            {
                HoldLevelLook(agent);
                continue;
            }

            var fwdPoint = PathHelper.CalcForwardPoint(movement.Path, agent.Position, movement.CurrentCorner, MoveLookAheadDistSqr);
            var lookDirection = fwdPoint - agent.Position;
            lookDirection.Normalize();
            if (SquadTravel.TryLook(agent, out var watchDirection))
                bot.Steering.LookToDirection(watchDirection, 145f);
            else bot.Steering.LookToDirection(lookDirection, 540f);
        }
    }

    /// <summary>
    /// Keeps an agent that has neither a path nor a look target looking level along its current heading. ORBIT stops the
    /// builtin mover, so <c>BotOwner.Destination</c> (<c>Mover.TargetPoint</c>) stays empty, and <c>BotOwner.FixedUpdate</c> still runs
    /// <c>BotSteering.Steering()</c>: in the default <see cref="EBotSteering.ToDestPoint"/> mode it then never assigns
    /// <c>_lookDirection</c>, which keeps its initial <c>Vector3.one</c>. The bot's pitch would lock at -35 degrees (looking up)
    /// and its yaw drift to 45 degrees for as long as it has nothing to follow or watch. <c>Direction</c> mode with a horizontal
    /// direction levels the pitch (<c>SetYAngle(0)</c>) and holds the yaw. The mode switch is the once-only trigger: every later look
    /// call sets its own mode, so this does nothing again until something puts the steering back on <c>ToDestPoint</c>.
    /// </summary>
    private static void HoldLevelLook(Agent agent)
    {
        var steering = agent.Bot.Steering;
        if (steering.SteeringMode != EBotSteering.ToDestPoint)
            return;

        // Player.Rotation.x is the yaw BotSteering.SetXAngle compares against atan2(dir.x, dir.z), so this direction turns the bot by zero.
        steering.LookToDirection(Quaternion.Euler(0f, agent.Player.Rotation.x, 0f) * Vector3.forward, HoldRotateSpeed);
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
