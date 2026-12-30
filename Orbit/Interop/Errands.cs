using System;
using EFT.Interactive;
using Orbit.Entities;
using Orbit.Navigation;
using UnityEngine;

namespace Orbit.Interop;

/// <summary>Where ORBIT was sending a bot, as INK reads it. The values are INK's <c>InkErrandKind</c>.</summary>
internal enum ErrandKind : byte { None = 0, Travel = 1, Guard = 2, Extract = 3 }

/// <summary>One bot's goal for INK. The default is no goal.</summary>
internal readonly struct Errand : IEquatable<Errand>
{
    public readonly ErrandKind Kind;
    public readonly Vector3 Point;
    public readonly float Radius, Weight;
    /// <summary>Leaves the map without his squad.</summary>
    public readonly bool Alone;
    /// <summary>He is inside the exit and its timer or countdown runs.</summary>
    public readonly bool Running;

    public Errand(ErrandKind kind, Vector3 point, float radius, float weight, bool alone = false, bool running = false)
    {
        Running = running;
        Kind = kind;
        Point = point;
        Radius = radius;
        Weight = weight;
        Alone = alone;
    }

    public bool Equals(Errand other) => Kind == other.Kind && Point.x == other.Point.x && Point.y == other.Point.y
        && Point.z == other.Point.z && Radius == other.Radius && Weight == other.Weight && Alone == other.Alone
        && Running == other.Running;

    public Errand Stopped() => new(Kind, Point, Radius, Weight, Alone);

    public override string ToString() => $"{Kind} {Point} radius={Radius:F1} weight={Weight:F1}{(Alone ? " alone" : "")}{(Running ? " leaving" : "")}";
}

/// <summary>What the errand of a bot needs remembered between two looks.</summary>
internal sealed class AgentErrandState
{
    /// <summary>The last goal of the bot that was a place of its own, and its errand: what still counts while it is on
    /// a made-up place (rally, hold, wait).</summary>
    internal Waypoint Goal;
    internal Errand OfGoal;
    /// <summary>The last errand INK accepted.</summary>
    internal Errand Pushed;
}

/// <summary>
/// The errand of a bot, the goal ORBIT gave it, and its push to INK. A goal of a mate's (rally, rejoin) or a place to
/// wait at never reaches INK. Main thread only, no allocation.
/// </summary>
internal static class Errands
{
    private const float LeaveWeight = .8f, EmergencyWeight = 1f;
    private const float QuestWeight = .7f, LootWeight = .5f, CorpseWeight = .4f, PatrolWeight = .2f;
    private const float CampRadius = 8f, SniperRadius = 6f, LootRadius = 3f;
    private const float MinimumTravelRadius = 2f, MinimumGuardRadius = 4f, NoExitRadius = 2f;

    /// <summary>Tells INK the bot's errand when it differs from the last one INK accepted.</summary>
    internal static void Push(Agent agent)
    {
        if (!InkBridge.TakesErrands) return;
        var errand = For(agent);
        Remember(agent, errand);
        var state = agent.Errand;
        // INK keeps a held bot in its exit until it hears that the timer stopped, and then only an exit replaces an
        // exit: the stop goes first, whatever comes next.
        if (state.Pushed.Running && !errand.Running) Send(agent, state.Pushed.Stopped());
        if (!errand.Equals(state.Pushed)) Send(agent, errand);
    }

    // Refused (the bot isn't registered yet): the next look tries again.
    private static void Send(Agent agent, in Errand errand)
    {
        if (InkBridge.TryPushErrand(agent.Bot.ProfileId, (byte)errand.Kind, errand.Point, errand.Radius, errand.Weight,
                errand.Running, errand.Alone))
            agent.Errand.Pushed = errand;
    }

    /// <summary>The bot's errand now; changes nothing.</summary>
    internal static Errand For(Agent agent)
    {
        var squad = agent.Squad;
        if (agent.SoloExtractRequested && agent.SoloExtractTarget is { } own)
            return Exit(own, agent.SoloExtractIsEmergency ? EmergencyWeight : LeaveWeight, OthersLive(squad, agent),
                agent.LeavingAt == own);
        var goal = agent.Objective.Location;
        if (goal == null) return default;
        // A held bot keeps what was read of its goal: the plan behind it may end while he fights.
        if (agent.InkHeld && goal == agent.Errand.Goal) return agent.Errand.OfGoal;
        if (!IsMadeUp(goal)) return Of(agent, goal, agent.Objective.Status, own: true);
        var state = agent.Errand;
        // A wait by the buddy gave up the goal before it.
        if (state.Goal is { } last && goal.Name != Systems.Buddies.WaitName && !Ended(squad, last)) return state.OfGoal;
        var shared = squad.Objective.Location;
        return shared != null && !IsMadeUp(shared) && !Ended(squad, shared)
            ? Of(agent, shared, ObjectiveStatus.None, own: false) : default;
    }

    /// <summary>A goal that was completed: somebody did it or took what was there.</summary>
    internal static bool Ended(Squad squad, Waypoint goal) => squad.CompletedPoiIds.Contains(goal.Id)
        || goal.Category == WaypointCategory.LooseLoot && goal.Target == null;

    // A rally on a mate, a hold by him, a wait for a buddy or outside an avoided area: never a goal of the bot.
    internal static bool IsMadeUp(Waypoint goal) => goal.Category == WaypointCategory.Synthetic
        && goal.Name is "CombatCaller" or "InkHold" or "InkRejoin" or "AvoidWait" or "AvoidExit" or Systems.Buddies.WaitName;

    // The exit is derived from the wish to leave, so it is never kept as the last goal; a goal that is gone or failed
    // was given up.
    private static void Remember(Agent agent, in Errand errand)
    {
        var goal = agent.Objective.Location;
        if (goal != null && IsMadeUp(goal)) return;
        var state = agent.Errand;
        var keep = goal != null && goal.Category != WaypointCategory.Exfil && !agent.SoloExtractRequested
            && agent.Objective.Status != ObjectiveStatus.Failed;
        state.Goal = keep ? goal : null;
        state.OfGoal = keep ? errand : default;
    }

    // The errand of one goal; own is false for the squad's goal, which the member is not walking yet.
    private static Errand Of(Agent agent, Waypoint goal, ObjectiveStatus status, bool own)
    {
        if (goal.Category == WaypointCategory.Exfil) return Exit(goal, LeaveWeight, false, agent.LeavingAt == goal);
        var squad = agent.Squad;
        var finished = status == ObjectiveStatus.Finished;
        var cover = own ? agent.Guard.CoverPoint : null;
        if (own && squad.Camp.Owns(agent))
            return new Errand(finished ? ErrandKind.Guard : ErrandKind.Travel, cover?.Position ?? goal.Position, CampRadius,
                LeaveWeight);
        if (own && squad.Rush != null && squad.Rush.TryPost(agent, goal, out var post, out var there))
            return new Errand(there && finished ? ErrandKind.Guard : ErrandKind.Travel, post, SniperRadius, LeaveWeight);
        if (status == ObjectiveStatus.Looting)
            return new Errand(ErrandKind.Guard, goal.Position, LootRadius,
                goal.Category == WaypointCategory.Corpse ? CorpseWeight : LootWeight);
        var mission = own && (squad.Rush?.Owns(agent) == true || squad.Operation?.Owns(agent) == true
            || squad.MainApproach.Owns(agent) || squad.Camp.Approach?.Owns(agent) == true
            || Systems.ExtractCampApproach.Owns(squad, agent));
        var weight = mission ? QuestWeight : goal.Category switch
        {
            WaypointCategory.Quest => QuestWeight,
            WaypointCategory.LooseLoot or WaypointCategory.ContainerLoot => LootWeight,
            WaypointCategory.Corpse => CorpseWeight,
            _ => PatrolWeight,
        };
        var radius = Mathf.Sqrt(goal.RadiusSqr);
        return finished
            ? new Errand(ErrandKind.Guard, cover?.Position ?? goal.Position, Mathf.Max(radius, MinimumGuardRadius), weight)
            : new Errand(ErrandKind.Travel, goal.Position, Mathf.Max(radius, MinimumTravelRadius), weight);
    }

    private static Errand Exit(Waypoint exit, float weight, bool alone, bool running)
    {
        var point = exit.ExfilInteriorPosition ?? exit.Position;
        return new Errand(ErrandKind.Extract, point, ExitRadius(exit, point), weight, alone, running);
    }

    // The largest flat circle round the point inside what counts as inside the exit (ExfilArrival.IsInside), once per exit.
    private static float ExitRadius(Waypoint exit, Vector3 point)
    {
        if (exit.ExfilErrandRadius > 0f) return exit.ExfilErrandRadius;
        if (exit.Target is not ExfiltrationPoint target) return NoExitRadius;
        var trigger = ExfilArrival.BunkerVolume(target);
        float radius;
        if (trigger == null)
        {
            var x = point.x - exit.Position.x;
            var z = point.z - exit.Position.z;
            radius = ExfilArrival.NoTriggerRadius - Mathf.Sqrt(x * x + z * z);
        }
        else
        {
            var bounds = trigger.bounds;
            // A disabled trigger has no bounds yet; asked again while it may still open.
            if (bounds.size.sqrMagnitude <= .001f) return NoExitRadius;
            radius = Mathf.Min(Mathf.Min(point.x - bounds.min.x, bounds.max.x - point.x),
                Mathf.Min(point.z - bounds.min.z, bounds.max.z - point.z));
        }
        return exit.ExfilErrandRadius = radius > 0f ? radius : NoExitRadius;
    }

    private static bool OthersLive(Squad squad, Agent agent)
    {
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (member != null && member != agent && member.Player?.HealthController is { IsAlive: true }) return true;
        }
        return false;
    }
}
