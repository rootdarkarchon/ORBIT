using Orbit.Entities;
using Orbit.Helpers;
using UnityEngine;

namespace Orbit.Systems;

public partial class MovementSystem
{
    // The one ahead stands, keeps his goal and looks back until his buddy has closed up (Buddies.WaitedFor).
    private bool HoldForBuddy(Agent agent)
    {
        var movement = agent.Movement;
        var buddy = Buddies.WaitedFor(agent);
        if (buddy == null || !movement.BuddyWait && !MayStandHere(agent))
        {
            if (!movement.BuddyWait) return false;
            movement.BuddyWait = false;
            if (movement.BuddyLook != null && agent.Look.Target == movement.BuddyLook) agent.Look.Target = null;
            movement.BuddyLook = null;
            return false;
        }
        if (!movement.BuddyWait && Log.InfoEnabled) Log.Info($"BUDDY WAIT: {agent} for {buddy}");
        movement.BuddyWait = true;
        StandStill(agent, "buddy-wait");
        // Standing for his buddy by an exit is no failed try at its trigger.
        agent.Objective.ExfilOutsideTriggerSince = -1f;
        if (agent.Look.Target == null || agent.Look.Target == movement.BuddyLook)
        {
            movement.BuddyLook = buddy.Position + Vector3.up * 1.5f;
            agent.Look.Type = LookType.Position;
            agent.Look.Target = movement.BuddyLook;
        }
        return true;
    }

    // Not in a doorway and not on stairs: he walks through first.
    private static bool MayStandHere(Agent agent)
    {
        var movement = agent.Movement;
        if (Time.time < movement.DoorInteractHoldUntil
            || !agent.IsDormant && (movement.DoorsNearby || agent.Bot.DoorOpener.Interacting)) return false;
        var corner = movement.CurrentCorner;
        return !IsSteep(movement.Path[corner] - (corner > 0 ? movement.Path[corner - 1] : agent.Position));
    }

    private static bool IsSteep(Vector3 segment)
        => Mathf.Abs(segment.y) > .3f && segment.y * segment.y > .16f * (segment.x * segment.x + segment.z * segment.z);
}
