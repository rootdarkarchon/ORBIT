using System.Runtime.CompilerServices;
using EFT;
using Orbit.Entities;
using Orbit.Helpers;
using UnityEngine;

namespace Orbit.Systems;

public partial class MovementSystem
{
    /// <summary>
    /// Per-tick body-support watch for an awake bot. The anchor and off-mesh state refresh on their own 0.25 s
    /// cadence; the support-loss triggers (airborne without floor, free fall, below the anchor) return the
    /// body to the anchor immediately, the 2 s standing-off-mesh rule keeps covering a body that stands on a
    /// floor the NavMesh does not describe.
    /// </summary>
    private void ObserveAwakeRecovery(Agent agent, bool allowReturn = true)
    {
        using var timing = MeasureMovement(TransitionPhase.MovementRecovery, "recovery anchor", agent);
        var recovery = agent.Stuck.Recovery;
        var refreshed = recovery.Observe(agent.Position, agent.Bot?.Mover);
        // Always tracked, so an airborne episode that begins inside a native jump or vault keeps its clock.
        var trigger = recovery.ObserveSupport(agent.Player, agent.Position, allowReturn);
        if (!allowReturn) return;
        // Only a body that stands on a floor the NavMesh does not describe, or has sunk below the floor
        // near the anchor. Airborne bodies (legal drops included) are left to ObserveSupport.
        if (trigger == null && refreshed && recovery.BelowAnchor(agent.Position) && StandsUnsupported(agent.Player, recovery.Anchor))
            trigger = OrbitMovementRecovery.TriggerBelowAnchor;
        if (trigger != null || refreshed) TryReturnToValidatedAnchor(agent, trigger);
    }

    private static bool StandsUnsupported(Player player, Vector3 anchor)
    {
        if (player.MovementContext?.IsGrounded != true) return false;
        if (!BotGroundPlacement.HasSupport(player)) return true;
        // A supported body is only "below the floor" of the anchor when it is right under it.
        var delta = player.Position - anchor;
        return delta.x * delta.x + delta.z * delta.z <= 9f && BotGroundPlacement.IsBelowFloor(player, anchor);
    }

    private static bool CanRecoverAirborneFall(Player player)
        => !IsNativeTraversal(player) || (player.CurrentManagedState?.Name == EPlayerState.FallDown
            && player.MovementContext?.PlayerAnimatorGetIsVaulting() != true);

    private static bool IsNativeTraversal(Player player)
        => player.MovementContext?.PlayerAnimatorGetIsVaulting() == true
           || player.CurrentManagedState?.Name is EPlayerState.Jump or EPlayerState.FallDown
               or EPlayerState.JumpLanding or EPlayerState.ClimbOver or EPlayerState.ClimbUp
               or EPlayerState.VaultingFallDown or EPlayerState.VaultingLanding;

    private static bool HoldForAirborneMotion(Agent agent)
    {
        var motion = agent.Movement.AwakeMotion;
        var player = agent.Player;
        if (!agent.IsActive || agent.IsDormant || player == null)
        {
            motion.ClearInput();
            motion.Jump.End(agent, "handoff");
            motion.Finish(agent, "handoff", EPlayerState.None);
            return false;
        }

        var traversal = IsNativeTraversal(player);
        var state = player.CurrentManagedState?.Name ?? EPlayerState.None;
        var held = traversal || player.MovementContext?.IsGrounded != true;
        motion.Observe(agent, held, traversal, state);
        motion.Jump.Observe(agent, state);
        if (!held) return false;

        // Suspend new unstuck actions, pose changes and sprint requests during native motion.
        // This also covers grounded takeoff/landing frames and vaults initiated this tick.
        // Keep the validated anchor: the existing persistent off-mesh fall rescue still runs.
        agent.Stuck.Soft.Reset();
        agent.Stuck.IdleRescueSince = -1f;
        agent.Stuck.IdleRescueIntent = false;
        agent.Movement.SprintControl.Suspend();

        if (!traversal && (!agent.Movement.HasPath
            || agent.Movement.Status is MovementStatus.Failed or MovementStatus.Stopped))
        {
            StopAwakeInput(agent, "no-route");
            return true;
        }

        // Bridge brief contact flicker only in ordinary locomotion. Never feed a jump/vault,
        // start a sprint in mid-air, or keep steering after the grounded input expires.
        if (!traversal && state is EPlayerState.Run or EPlayerState.Sprint && motion.CanCoast(agent))
        {
            var input = CalcMoveDirection(motion.Steering, player.Rotation);
            if (input.normalized.y >= .6427876f)
            {
                player.CharacterController.SetSteerDirection(motion.Steering);
                player.Move(input);
                motion.Coast();
                return true;
            }
        }
        motion.ClearInput();
        return true;
    }

    private static void StopAwakeInput(Agent agent, [CallerMemberName] string reason = null)
    {
        agent.Movement.AwakeMotion.ClearInput();
        agent.Movement.AwakeMotion.Jump.End(agent, reason ?? "stop");
        agent.Movement.SprintControl.Suspend();
        // ResetPath is also called during handoff. Never overwrite native/SAIN input there.
        if (!agent.IsActive || agent.IsDormant || agent.Player == null)
        {
            agent.Movement.AwakeMotion.Finish(agent, "handoff", EPlayerState.None);
            return;
        }
        // Clearing a route must not cancel an already running native jump or vault.
        if (IsNativeTraversal(agent.Player)) return;
        agent.Player.Move(Vector2.zero);
        agent.Player.CharacterController?.SetSteerDirection(Vector3.zero);
        if (agent.Player.Physical.Sprinting)
        {
            agent.Movement.AwakeMotion.TraceStop(agent, reason);
            agent.Player.EnableSprint(false);
        }
    }
}
