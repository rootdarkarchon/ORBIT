using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

public partial class MovementSystem
{
    internal enum AvoidedRoute
    {
        Walk,
        /// <summary>The job stays queued: a search, a walk out, or a goal that is about to be taken back.</summary>
        Wait,
        /// <summary>The caller sees an ordinary failed walk; nothing is counted.</summary>
        Refused,
    }

    // A walk ending this near the exit is the walk to it: exits are walked to their interior point.
    private const float ExitReachSqr = 400f;

    // Runs on every finished path job, awake or dormant: the areas are memory, not a reaction.
    private AvoidedRoute ResolveAvoidedRoute(Agent agent, NavJob job, int revision)
    {
        var state = agent.Avoid;
        state.PendingPath = -1;
        var squad = agent.Squad;
        if (squad == null || !AvoidAreas.Any(squad)) return AvoidedRoute.Walk;
        var areas = squad.Avoid.Revision;
        state.Judged = areas;
        if (job.Status == NavMeshPathStatus.PathInvalid || job.Path.Length < 2) return AvoidedRoute.Walk;
        // The same start as the grenade search: the body can be above the mesh on stairs or a slope.
        var start = (job.Path[0] - agent.Position).sqrMagnitude <= TargetEpsSqr ? job.Path[0] : agent.Position;
        // A stop at its own feet is no walk.
        if ((job.Target - start).sqrMagnitude <= TargetEpsSqr || AvoidWalk.Walkable(agent, start, job.Path))
        {
            state.WayRound = null;
            return AvoidedRoute.Walk;
        }
        var exit = AvoidWalk.Exit(agent, out var key);
        var shifting = agent.Squad.Rush?.Sniper?.IsPostShift(agent) == true;
        if (exit == null && AvoidAreas.Holds(squad, start))
        {
            if (agent.Movement.Errand || shifting) return AvoidedRoute.Refused;
            // Nothing is refused for where the bot stands: it walks out, and the goal's way is judged from there.
            if (state.LeaveFirst != areas) Log.Debug($"{agent} avoided area: leaves it first, then {job.Target}");
            state.LeaveFirst = areas;
            return Held(agent, revision);
        }

        var plan = state.WayRound;
        if (plan == null || state.WayRoundPath != revision || state.WayRoundAreas != areas)
        {
            AvoidAreas.Crossed(squad, start, job.Path, exit, out var centre, out var radius);
            state.WayRound = plan = new DetourPlan(start, job.Target, centre, radius,
                AvoidAreas.HoldsBesides(squad, job.Target, exit),
                (from, corners) => AvoidAreas.FreeWay(squad, from, corners, exit) && ClearsGrenade(agent, from, corners));
            state.WayRoundPath = revision;
            state.WayRoundAreas = areas;
        }
        if (!plan.Exhausted)
        {
            if (_lastDetourFrame == Time.frameCount || _grenadeSearchFrame >= Time.frameCount - 1) return Held(agent, revision);
            _lastDetourFrame = Time.frameCount;
            plan.Step(SamplePivot, DetourLeg);
            if (plan.Result != null)
            {
                job.Path = plan.Result;
                job.Status = NavMeshPathStatus.PathComplete;
                job.Travel = null; // Baseline exposure samples describe a different path.
                state.WayRound = null;
                Log.Debug($"{agent} avoided area: walks round to {job.Target}");
                return AvoidedRoute.Walk;
            }
            if (!plan.Exhausted) return Held(agent, revision);
        }
        return NoWayRound(agent, revision, exit != null, key, shifting,
            exit is { } end && (job.Target - end).sqrMagnitude <= ExitReachSqr, plan.NeverGotPast);
    }

    private static AvoidedRoute NoWayRound(Agent agent, int revision, bool toExit, int exitKey, bool shifting, bool wholeWay,
        bool sideClosed)
    {
        var squad = agent.Squad;
        var state = squad.Avoid;
        var goal = agent.Objective.Location;
        if (toExit)
        {
            // Only the search for the exit itself settles it for the set: a leg is walked, and the next one asks again.
            if (!wholeWay) return AvoidedRoute.Walk;
            state.StraightOn = state.Revision;
            state.StraightOnExit = exitKey;
            Log.Debug($"{agent} avoided area: no way round to the exit, walks straight on");
            return AvoidedRoute.Walk;
        }
        if (agent.Movement.Errand || goal == null || shifting) return AvoidedRoute.Refused;
        // A plan's orders are new places on every leg: the plan pauses, not the order.
        if (squad.Operation?.Owns(agent) == true || squad.Rush?.Owns(agent) == true || squad.MainApproach.Owns(agent)
            || squad.BossLoot.Owns(agent))
        {
            state.OrdersBlocked = state.Revision;
            return Held(agent, revision);
        }
        if (goal == agent.InkHoldWaypoint)
        {
            agent.Avoid.NoRejoin = state.Revision;
            return Held(agent, revision);
        }
        AvoidAreas.NoteNoWayRound(squad, goal.Id, sideClosed);
        Log.Debug($"{agent} avoided area: no way round to {goal}");
        // These keep a goal without asking again; the others give it up on the next update.
        return squad.Camp.Owns(agent) || squad.Camp.Approach?.Owns(agent) == true
            || ExtractCampApproach.Owns(squad, agent) || CorpseEscort.InFlight(agent) && !squad.CorpseEscort.Owns(agent)
            ? AvoidedRoute.Refused : Held(agent, revision);
    }

    private static AvoidedRoute Held(Agent agent, int revision)
    {
        agent.Avoid.PendingPath = revision;
        return AvoidedRoute.Wait;
    }

    private static bool ClearsGrenade(Agent agent, Vector3 from, Vector3[] corners)
    {
        var grenade = agent.GrenadeInterruptions;
        return agent.IsDormant || grenade == null || !grenade.Armed(Time.time)
            || GrenadeInterruptions.Clears(from, corners, grenade.Danger);
    }

    // An area that appears while the bot walks: the rest of its way is judged once, when the set changes.
    private void RejudgeForAreas(Agent agent)
    {
        var squad = agent.Squad;
        if (squad == null || !AvoidAreas.Any(squad)) return;
        var state = agent.Avoid;
        if (state.Judged == squad.Avoid.Revision) return;
        state.Judged = squad.Avoid.Revision;
        var movement = agent.Movement;
        if (movement.Status != MovementStatus.Moving || !movement.HasPath) return;
        var path = movement.Path;
        var rest = new Vector3[path.Length - movement.CurrentCorner];
        System.Array.Copy(path, movement.CurrentCorner, rest, 0, rest.Length);
        if (AvoidWalk.Walkable(agent, agent.Position, rest)) return;
        MoveToByPath(agent, movement.Target, movement.Pose, movement.Speed, movement.Prone, movement.Sprint,
            movement.Urgency, styledTravel: movement.Travel != null, errand: movement.Errand);
    }
}
