using System;
using System.Collections.Generic;
using Orbit.Entities;
using Orbit.Navigation;
using Orbit.Systems;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Interop;

/// <summary>
/// The way out for a bot that has to wait and stands inside an avoided area: the way that keeps it farthest from the
/// danger. Where every way leads past the man, or it stands outside already, it takes cover on the side he would come
/// from and watches that way. Judged once for a set of areas; at most one path query per frame for all bots.
/// </summary>
internal static class AvoidExit
{
    // Outward beyond the radius, so that stopping short by the arrival radius still ends outside.
    private const float Clearance = 5f;
    private const float Arrival = 4f;
    private static readonly float[] Bearings = [0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f];
    // Two bots 2 m apart or less would stand at one spot.
    private const float SameSpot = 2f * 2f;
    // Cover counts when its wall lies within 60 degrees of where the man would come from.
    private const float WallFacing = .5f;
    private static NavMeshPath _path;
    private static int _queryFrame = -1;

    /// <summary>Judges the bot's stay from where it stands.</summary>
    internal static void Begin(Squad squad, Agent agent)
    {
        agent.Avoid.FailedWays?.Clear();
        Choose(squad, agent);
    }

    private static void Choose(Squad squad, Agent agent)
    {
        var state = agent.Avoid;
        state.StayRevision = squad.Avoid.Revision;
        state.StayFrom = state.StaySpot = agent.Position;
        state.Stay = AvoidAreas.Holds(squad, agent.Position) ? StayPhase.WaysOut : StayPhase.ComeFrom;
        state.ExitCandidate = state.WaysTried = state.CoverNext = 0;
        state.HasBestWay = state.InCover = false;
        state.ClosestPass = 0f;
        state.Watch = null;
    }

    /// <summary>One step of the stay. True when the bot has a new spot to go to.</summary>
    /// <param name="arrived">The bot reached the spot it was sent to.</param>
    /// <param name="failed">Its walk there failed.</param>
    internal static bool Step(Squad squad, Agent agent, bool arrived, bool failed, WaypointSystem waypoints)
    {
        var state = agent.Avoid;
        switch (state.Stay)
        {
            case StayPhase.WaysOut:
                return WaysOut(squad, agent);
            case StayPhase.WalkingOut:
                if (failed)
                {
                    // Chosen anew from where it stands, without that spot; with no other way it takes cover.
                    (state.FailedWays ??= []).Add(state.StaySpot);
                    Choose(squad, agent);
                    return true;
                }
                if (!arrived) return false;
                state.StayFrom = agent.Position;
                state.Stay = StayPhase.ComeFrom;
                return false;
            case StayPhase.ComeFrom:
                if (!TryComeFrom(squad, agent)) return false;
                CollectCover(squad, agent, waypoints);
                state.Stay = StayPhase.Cover;
                return false;
            case StayPhase.Cover:
                return TakeCover(squad, agent);
            case StayPhase.ToCover:
                if (failed)
                {
                    // The next cover is asked from here.
                    state.InCover = false;
                    state.StaySpot = agent.Position;
                    state.Stay = StayPhase.Cover;
                    return true;
                }
                if (!arrived) return false;
                state.StayFrom = agent.Position;
                state.Stay = StayPhase.LookAgain;
                return false;
            case StayPhase.LookAgain:
                if (TryComeFrom(squad, agent)) state.Stay = StayPhase.Stands;
                return false;
            default:
                return false;
        }
    }

    private static bool Query(Vector3 from, Vector3 to, out bool complete)
    {
        complete = false;
        if (_queryFrame == Time.frameCount) return false;
        _queryFrame = Time.frameCount;
        _path ??= new NavMeshPath();
        complete = NavMesh.CalculatePath(from, to, NavMesh.AllAreas, _path) && _path.status == NavMeshPathStatus.PathComplete;
        return true;
    }

    // Straight out first, then to both sides up to straight back past the centre, then the same farther out for a
    // neighbouring area. A way that never comes nearer is taken at once; else the best of all is walked afterwards.
    private static bool WaysOut(Squad squad, Agent agent)
    {
        var state = agent.Avoid;
        var position = agent.Position;
        if (!AvoidAreas.Containing(squad, position, out var centre, out var radius))
        {
            state.Stay = StayPhase.ComeFrom;
            return false;
        }
        var away = position - centre;
        away.y = 0f;
        away = away.sqrMagnitude > .01f ? away.normalized : Vector3.right;
        while (state.ExitCandidate < Bearings.Length * 2)
        {
            var candidate = state.ExitCandidate;
            var bearing = Bearings[candidate % Bearings.Length] * Mathf.Deg2Rad;
            var cos = Mathf.Cos(bearing);
            var sin = Mathf.Sin(bearing);
            var reach = radius * (1 + candidate / Bearings.Length) + Clearance;
            var point = new Vector3(centre.x + (away.x * cos - away.z * sin) * reach, position.y,
                centre.z + (away.x * sin + away.z * cos) * reach);
            if (!NavMesh.SamplePosition(point, out var hit, Clearance, NavMesh.AllAreas)
                || AvoidAreas.Holds(squad, hit.position, Arrival) || HasFailed(state, hit.position))
            {
                state.ExitCandidate++;
                continue;
            }
            if (!Query(position, hit.position, out var complete)) return false;
            state.ExitCandidate++;
            if (!complete) return false;
            state.WaysTried++;
            var corners = _path.corners;
            var way = AvoidAreas.JudgeWay(squad, position, corners);
            if (way.PastTheMan)
            {
                state.ClosestPass = Mathf.Max(state.ClosestPass, way.Nearest);
                return false;
            }
            if (way.AtOnce) return WalkTo(state, hit.position);
            var depth = (int)Math.Round(way.Depth);
            var length = 0f;
            var last = position;
            foreach (var corner in corners)
            {
                length += Vector3.Distance(last, corner);
                last = corner;
            }
            if (state.HasBestWay && (depth > state.BestDepth || depth == state.BestDepth && length >= state.BestLength))
                return false;
            state.HasBestWay = true;
            state.BestWay = hit.position;
            state.BestDepth = depth;
            state.BestLength = length;
            return false;
        }
        if (state.HasBestWay) return WalkTo(state, state.BestWay);
        state.Stay = StayPhase.ComeFrom;
        return false;
    }

    private static bool HasFailed(AgentAvoidState state, Vector3 spot)
    {
        if (state.FailedWays == null) return false;
        foreach (var failed in state.FailedWays)
            if ((failed - spot).sqrMagnitude < SameSpot) return true;
        return false;
    }

    // A mate's cover is not offered: two bots would push each other at one spot.
    private static bool TakenByMate(Squad squad, Agent agent, Vector3 spot)
    {
        foreach (var mate in squad.Members)
            if (mate != agent && !mate.Bot.IsDead && mate.Avoid.InCover && mate.Avoid.StayRevision == squad.Avoid.Revision
                && AvoidAreas.IsWaitGoal(mate) && (mate.Avoid.StaySpot - spot).sqrMagnitude < SameSpot)
                return true;
        return false;
    }

    private static bool WalkTo(AgentAvoidState state, Vector3 spot)
    {
        state.StaySpot = spot;
        state.Stay = StayPhase.WalkingOut;
        return true;
    }

    // The last corner the bot sees on the way to the danger; without a way, the direction of the danger.
    private static bool TryComeFrom(Squad squad, Agent agent)
    {
        var state = agent.Avoid;
        if (!AvoidAreas.Nearest(squad, agent.Position, out var centre))
        {
            state.Watch = null;
            return true;
        }
        if (!Query(agent.Position, centre, out var complete)) return false;
        state.Watch = centre;
        if (!complete) return true;
        var eye = agent.Position + Vector3.up * 1.5f;
        var corners = _path.corners;
        for (var i = corners.Length - 1; i > 0; i--)
        {
            if (Physics.Linecast(eye, corners[i] + Vector3.up * 1.2f, LayersMaskController.HighPolyWithTerrainMask)) continue;
            state.Watch = corners[i];
            break;
        }
        return true;
    }

    // The cover whose wall lies on his side: hard before soft, then the nearest.
    private static void CollectCover(Squad squad, Agent agent, WaypointSystem waypoints)
    {
        var state = agent.Avoid;
        var covers = state.Covers ??= [];
        var position = agent.Position;
        waypoints.CollectTravelCover(position, covers);
        if (state.Watch is not { } man)
        {
            covers.Clear();
            return;
        }
        var outside = !AvoidAreas.Holds(squad, position);
        for (var i = covers.Count - 1; i >= 0; i--)
        {
            var wall = covers[i].Direction;
            var toward = man - covers[i].Position;
            wall.y = toward.y = 0f;
            if (Vector3.Dot(wall.normalized, toward.normalized) < WallFacing
                || outside && AvoidAreas.Holds(squad, covers[i].Position)) covers.RemoveAt(i);
        }
        covers.Sort((a, b) => a.Category != b.Category
            ? (a.Category == CoverCategory.Hard ? -1 : 1)
            : (a.Position - position).sqrMagnitude.CompareTo((b.Position - position).sqrMagnitude));
    }

    private static bool TakeCover(Squad squad, Agent agent)
    {
        var state = agent.Avoid;
        var position = agent.Position;
        var outside = !AvoidAreas.Holds(squad, position);
        while (state.CoverNext < state.Covers.Count && TakenByMate(squad, agent, state.Covers[state.CoverNext].Position))
            state.CoverNext++;
        if (state.CoverNext < state.Covers.Count)
        {
            var cover = state.Covers[state.CoverNext];
            if (!Query(position, cover.Position, out var complete)) return false;
            state.CoverNext++;
            // From outside the way keeps out as any walk does; from inside it comes nowhere nearer.
            if (!complete || !(outside
                    ? AvoidAreas.FreeWay(squad, position, _path.corners)
                    : AvoidAreas.JudgeWay(squad, position, _path.corners).AtOnce)) return false;
            state.StaySpot = cover.Position;
            state.InCover = true;
            state.Stay = StayPhase.ToCover;
        }
        else state.Stay = StayPhase.Stands;
        if (!outside)
            Log.Debug($"{agent} avoided area: stays inside, ways tried {state.WaysTried}, nearest pass of the best {state.ClosestPass:F0}m, cover {(state.InCover ? "yes" : "no")}");
        return state.InCover;
    }
}
