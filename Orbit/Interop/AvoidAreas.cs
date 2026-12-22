using System;
using System.Collections.Generic;
using Orbit.Entities;
using Orbit.Navigation;
using UnityEngine;

namespace Orbit.Interop;

/// <summary>One bot's avoided areas as last copied from INK, and where it waits outside them.</summary>
internal sealed class AgentAvoidState
{
    internal int Frame = -1;
    internal int Count;
    internal int Version;
    /// <summary><see cref="Count"/> areas of <see cref="AvoidAreas.Floats"/> floats; null until the bot first has one.</summary>
    internal float[] Areas;
    /// <summary>The virtual goal this bot waits at; current only while it is the bot's goal and hold waypoint.</summary>
    internal Waypoint WaitHold;
    // The stay (AvoidExit): judged once from StayFrom for the set of StayRevision.
    internal StayPhase Stay;
    internal int StayRevision = -1;
    internal Vector3 StayFrom, StaySpot;
    /// <summary>Next way out to ask.</summary>
    internal int ExitCandidate;
    internal Vector3 BestWay;
    internal bool HasBestWay, InCover;
    /// <summary>Ways out that failed under way, not chosen again for this set of areas.</summary>
    internal List<Vector3> FailedWays;
    internal int BestDepth, WaysTried, CoverNext;
    internal float BestLength, ClosestPass;
    internal List<CoverPoint> Covers;
    /// <summary>Where the man would come from.</summary>
    internal Vector3? Watch;
    /// <summary>The squad's wait, set of areas and goal <see cref="WaitHold"/> was chosen under.</summary>
    internal int HoldWait, HoldRevision;
    internal int? HoldGoal;
    /// <summary>Path revision of the walk that is held back until a way round is found or the goal changes.</summary>
    internal int PendingPath = -1;
    /// <summary>Set of areas the running walk was judged under.</summary>
    internal int Judged;
    /// <summary>The search for a way round, for the walk of <see cref="WayRoundPath"/> under <see cref="WayRoundAreas"/>.</summary>
    internal DetourPlan WayRound;
    internal int WayRoundPath, WayRoundAreas;
    /// <summary>Set of areas under which the bot has to walk out before it goes on to its goal.</summary>
    internal int LeaveFirst = -1;
    /// <summary>The goal to give back once the bot is out.</summary>
    internal Waypoint LeftGoal, LeftSplinterParent;
    /// <summary>Set of areas under which no way to the INK-held mate keeps out.</summary>
    internal int NoRejoin = -1;
}

/// <summary>Where the stay of a bot stands that has to wait, or has to leave an area first.</summary>
internal enum StayPhase
{
    /// <summary>Inside: asking the ways out.</summary>
    WaysOut,
    WalkingOut,
    /// <summary>No way out, or outside already: asking where the man would come from.</summary>
    ComeFrom,
    Cover,
    ToCover,
    /// <summary>In cover: asking once more where he would come from.</summary>
    LookAgain,
    Stands,
}

/// <summary>What a way out of the areas is worth.</summary>
internal struct WayOut
{
    /// <summary>How far it gets into the areas: the greatest radius less nearest pass.</summary>
    internal float Depth;
    /// <summary>It passes a centre nearer than INK allows, and nearer than the bot stands now.</summary>
    internal bool PastTheMan;
    /// <summary>The nearest it passes such a centre.</summary>
    internal float Nearest;
    /// <summary>It comes nowhere nearer than the bot stands and enters no other area: no better one is looked for.</summary>
    internal bool AtOnce;
}

/// <summary>A squad's view of its members' avoided areas and what it decided about them.</summary>
internal sealed class SquadAvoidState
{
    internal const int NoAreas = 17;

    internal int Frame = -1;
    internal bool Any;
    internal int Signature = NoAreas;
    /// <summary>Counts changes of the set of areas; every note below holds for one revision only.</summary>
    internal int Revision;
    /// <summary>The goal inside an area the squad decided to walk to.</summary>
    internal int? WalkGoalId;
    internal int WalkRevision;
    /// <summary>The goal farther away the squad took instead (telemetry).</summary>
    internal int? FartherGoalId;
    /// <summary>A goal taken outside the full-sweep cell because everything left in that cell is avoided.</summary>
    internal int? SweepLeftGoalId;
    /// <summary>Goals without a way past the areas, with the revision that was found under.</summary>
    internal readonly Dictionary<int, int> NoWayRound = new();
    // Camp sites found without a way, for the set of areas they were found under.
    internal readonly List<UnityEngine.Vector3> NoWaySites = new();
    internal int NoWaySitesRevision = -1;
    internal int WaitRevision = -1;
    /// <summary>Counts the waits, so that each one chooses its places anew.</summary>
    internal int WaitId;
    internal bool WaitSawInk;
    internal bool WaitBeganLeaving;
    internal Agent PersonalityOf;
    internal string PersonalityName;
    /// <summary>A plan's walk found no way round: the plan pauses.</summary>
    internal int OrdersBlocked = -1;
    /// <summary>The squad's plan walks through to its step.</summary>
    // Counted by the strategy. What a running plan wrote lasts while it goes on writing it: nothing outlives its plan.
    internal int Tick;
    internal int PlanWalk = -1, PlanWalkTick, PlanPausedTick, ClosedSide = -1;
    internal System.Func<Vector3, Vector3, bool> LegLeftOut;
    internal bool PlanWalks => PlanWalk == Revision && Tick - PlanWalkTick <= 1;
    internal bool PlanIsPaused => PlanPaused == Revision && Tick - PlanPausedTick <= 1;
    internal Vector3 PlanWalkStep;
    /// <summary>A plan pauses for an area: its step is a task that is left.</summary>
    internal int PlanPaused = -1;
    internal Vector3 PlanPausedStep;
    /// <summary>The exit the squad walks straight on to, as no way round the areas was found.</summary>
    internal int StraightOn = -1;
    internal int StraightOnExit;
}

/// <summary>
/// The areas INK bots avoid after they left a fight, and the one place that says what ORBIT must not send a squad to:
/// an area of any living member holds for the whole squad. A goal that is an exit is never refused.
/// </summary>
internal static class AvoidAreas
{
    /// <summary>
    /// Floats ORBIT keeps per area: x, y, z, radius, storey half height, and how near its centre a way out may pass.
    /// </summary>
    internal const int Floats = 6;
    private const int MaxAreas = 16;

    private static float[] _copy = [];

    /// <summary>Copies the bot's areas, at most once per frame. True when the set differs from the one before.</summary>
    internal static bool Refresh(Agent agent)
    {
        var stride = InkBridge.AvoidAreaStride;
        var state = agent.Avoid;
        if (stride == 0 || state.Frame == Time.frameCount) return false;
        state.Frame = Time.frameCount;
        if (_copy.Length != MaxAreas * stride) _copy = new float[MaxAreas * stride];
        var count = Math.Min(InkBridge.CopyAvoidAreas(agent.Bot.ProfileId, _copy), MaxAreas);
        if (count == state.Count && SameAreas(state.Areas, _copy, count, stride)) return false;
        if (count > 0) state.Areas ??= new float[MaxAreas * Floats];
        for (var i = 0; i < count; i++) Array.Copy(_copy, i * stride, state.Areas, i * Floats, Floats);
        state.Count = count;
        state.Version++;
        return true;
    }

    // INK promises no order.
    private static bool SameAreas(float[] kept, float[] copy, int count, int stride)
    {
        var used = 0;
        for (var i = 0; i < count; i++)
        {
            var found = false;
            for (var j = 0; j < count && !found; j++)
            {
                if ((used & 1 << j) != 0) continue;
                var same = true;
                for (var f = 0; f < Floats && same; f++) same = copy[i * stride + f] == kept[j * Floats + f];
                if (!same) continue;
                used |= 1 << j;
                found = true;
            }
            if (!found) return false;
        }
        return true;
    }

    private static bool Living(Agent member) => member?.Bot != null && !member.Bot.IsDead;

    /// <summary>Brings the squad's set up to date, once per frame. False when there is nothing to keep out of.</summary>
    internal static bool Any(Squad squad)
    {
        if (InkBridge.AvoidAreaStride == 0) return false;
        var state = squad.Avoid;
        if (state.Frame == Time.frameCount) return state.Any;
        state.Frame = Time.frameCount;
        var signature = SquadAvoidState.NoAreas;
        var any = false;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            Refresh(member);
            if (member.Avoid.Count == 0) continue;
            any = true;
            signature = unchecked((signature * 31 + member.Id) * 31 + member.Avoid.Version);
        }
        if (signature != state.Signature)
        {
            state.Signature = signature;
            state.Revision++;
        }
        return state.Any = any;
    }

    // INK's inside test: flat distance up to the radius, within the storey height above or below.
    private static bool Inside(float[] areas, int at, Vector3 position, float margin)
    {
        var x = position.x - areas[at];
        var z = position.z - areas[at + 2];
        var radius = areas[at + 3] + margin;
        return x * x + z * z <= radius * radius && Mathf.Abs(position.y - areas[at + 1]) <= areas[at + 4];
    }

    /// <summary>True when an area of any living member holds the position.</summary>
    /// <param name="margin">Widens every radius.</param>
    internal static bool Holds(Squad squad, Vector3 position, float margin = 0f)
    {
        if (!Any(squad)) return false;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            for (var a = 0; a < member.Avoid.Count; a++)
                if (Inside(member.Avoid.Areas, a * Floats, position, margin)) return true;
        }
        return false;
    }

    /// <summary>The centre and radius of the area the position is deepest in.</summary>
    internal static bool Containing(Squad squad, Vector3 position, out Vector3 centre, out float radius)
    {
        centre = default;
        radius = 0f;
        if (!Any(squad)) return false;
        var deepest = float.NegativeInfinity;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            var areas = member.Avoid.Areas;
            for (var a = 0; a < member.Avoid.Count; a++)
            {
                var at = a * Floats;
                if (!Inside(areas, at, position, 0f)) continue;
                var x = position.x - areas[at];
                var z = position.z - areas[at + 2];
                var depth = areas[at + 3] - Mathf.Sqrt(x * x + z * z);
                if (depth <= deepest) continue;
                deepest = depth;
                centre = new Vector3(areas[at], areas[at + 1], areas[at + 2]);
                radius = areas[at + 3];
            }
        }
        return deepest >= 0f;
    }

    /// <summary>The centre of the area whose edge is nearest, or that the position is deepest in.</summary>
    internal static bool Nearest(Squad squad, Vector3 position, out Vector3 centre)
    {
        centre = default;
        if (!Any(squad)) return false;
        var deepest = float.NegativeInfinity;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            var areas = member.Avoid.Areas;
            for (var a = 0; a < member.Avoid.Count; a++)
            {
                var at = a * Floats;
                var x = position.x - areas[at];
                var z = position.z - areas[at + 2];
                var depth = areas[at + 3] - Mathf.Sqrt(x * x + z * z);
                if (depth <= deepest) continue;
                deepest = depth;
                centre = new Vector3(areas[at], areas[at + 1], areas[at + 2]);
            }
        }
        return true;
    }

    /// <summary>
    /// A way out of the areas, judged over the parts of it that lie within an area's storey.
    /// </summary>
    internal static WayOut JudgeWay(Squad squad, Vector3 start, Vector3[] corners)
    {
        var way = new WayOut { AtOnce = true, Nearest = float.PositiveInfinity };
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            var areas = member.Avoid.Areas;
            for (var a = 0; a < member.Avoid.Count; a++)
            {
                var at = a * Floats;
                var nearest = PassDistance(start, corners, areas, at);
                if (float.IsPositiveInfinity(nearest)) continue;
                var x = start.x - areas[at];
                var z = start.z - areas[at + 2];
                var stands = Mathf.Sqrt(x * x + z * z);
                way.Depth = Mathf.Max(way.Depth, areas[at + 3] - nearest);
                // A bot that stands this near already is at the place itself: any way is better than staying.
                if (nearest < areas[at + 5] && stands >= areas[at + 5])
                {
                    way.PastTheMan = true;
                    way.Nearest = Mathf.Min(way.Nearest, nearest);
                }
                // A metre of give, as INK has when it leaves a grenade.
                if (Inside(areas, at, start, 0f) ? nearest < stands - 1f : areas[at + 3] - nearest > 1f) way.AtOnce = false;
            }
        }
        return way;
    }

    // The smallest flat distance to the area's centre over the parts of the way within its storey.
    private static float PassDistance(Vector3 start, Vector3[] corners, float[] areas, int at)
    {
        var centre = new Vector3(areas[at], areas[at + 1], areas[at + 2]);
        var half = areas[at + 4];
        var best = float.PositiveInfinity;
        var from = start - centre;
        foreach (var corner in corners)
        {
            var to = corner - centre;
            var segment = to - from;
            float enter = 0f, leave = 1f;
            if (Mathf.Abs(segment.y) > .001f)
            {
                var low = (-half - from.y) / segment.y;
                var high = (half - from.y) / segment.y;
                enter = Mathf.Max(0f, Mathf.Min(low, high));
                leave = Mathf.Min(1f, Mathf.Max(low, high));
            }
            else if (Mathf.Abs(from.y) > half) leave = -1f;
            if (enter <= leave)
            {
                var length = segment.x * segment.x + segment.z * segment.z;
                var t = length > .000001f ? -(from.x * segment.x + from.z * segment.z) / length : 0f;
                t = Mathf.Max(enter, Mathf.Min(leave, t));
                var x = from.x + segment.x * t;
                var z = from.z + segment.z * t;
                best = Mathf.Min(best, Mathf.Sqrt(x * x + z * z));
            }
            from = to;
        }
        return best;
    }

    /// <summary>
    /// True when the walk keeps out: no segment enters an area, and from inside one no segment first leads closer to its
    /// centre or comes back in. It must end outside all of them.
    /// </summary>
    /// <param name="exit">An area that holds this exit is left out: the walk there cannot keep out of it.</param>
    internal static bool FreeWay(Squad squad, Vector3 start, Vector3[] corners, Vector3? exit = null)
        => corners != null && corners.Length > 0 && !Crossed(squad, start, corners, exit, out _, out _);

    /// <summary>The first area the walk does not keep out of.</summary>
    internal static bool Crossed(Squad squad, Vector3 start, Vector3[] corners, Vector3? exit, out Vector3 centre,
        out float radius)
    {
        centre = default;
        radius = 0f;
        if (!Any(squad)) return false;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            var areas = member.Avoid.Areas;
            for (var a = 0; a < member.Avoid.Count; a++)
            {
                var at = a * Floats;
                if (exit is { } point && Inside(areas, at, point, 0f)) continue;
                var middle = new Vector3(areas[at], areas[at + 1], areas[at + 2]);
                if (KeepOut.Clears(start, corners, middle, areas[at + 3], areas[at + 4])) continue;
                centre = middle;
                radius = areas[at + 3];
                return true;
            }
        }
        return false;
    }

    /// <summary>True when the squad walks through the areas: to its goal inside one, or with a plan to its step.</summary>
    internal static bool WalkingThrough(Squad squad)
    {
        if (!Any(squad)) return false;
        var state = squad.Avoid;
        var goal = squad.Objective.Location;
        return goal != null && state.WalkGoalId == goal.Id && state.WalkRevision == state.Revision
            || state.PlanWalks;
    }

    /// <summary>True once a walk of this squad found a side closed under these areas: goals are then asked for their way.</summary>
    internal static bool SideClosed(Squad squad) => Any(squad) && squad.Avoid.ClosedSide == squad.Avoid.Revision;

    /// <summary>The walk rule for whoever offers a place and has the way to it: what the walk itself asks later.</summary>
    internal static bool FreeWalk(Squad squad, Vector3 start, Vector3[] corners)
        => !Any(squad) || WalkingThrough(squad) || FreeWay(squad, start, corners);

    /// <summary>True when the areas hold the position, leaving out those that hold the exit.</summary>
    internal static bool HoldsBesides(Squad squad, Vector3 position, Vector3? exit)
    {
        if (exit is not { } point) return Holds(squad, position);
        if (!Any(squad)) return false;
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            for (var a = 0; a < member.Avoid.Count; a++)
                if (!Inside(member.Avoid.Areas, a * Floats, point, 0f)
                    && Inside(member.Avoid.Areas, a * Floats, position, 0f)) return true;
        }
        return false;
    }

    private static bool OneAreaHolds(Squad squad, Vector3 first, Vector3 second)
    {
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member)) continue;
            for (var a = 0; a < member.Avoid.Count; a++)
                if (Inside(member.Avoid.Areas, a * Floats, first, 0f) && Inside(member.Avoid.Areas, a * Floats, second, 0f))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// True while the bot stands inside and has to walk out before it goes on. A walk-through or a way off the map
    /// granted since the mark ends it.
    /// </summary>
    internal static bool LeavingFirst(Squad squad, Agent agent)
        => Any(squad) && agent.Avoid.LeaveFirst == squad.Avoid.Revision && MustLeave(squad, agent.Position)
            && AvoidWalk.Exit(agent, out _) == null;

    /// <summary>
    /// True while the squad's plan stands still and gives no orders for a bot held by an area: one walking out or choosing
    /// its way anew, or one the step can't go on without. A bot that stays in cover otherwise holds nobody up.
    /// </summary>
    /// <param name="actor">Who carries out the plan's current step, if one does.</param>
    /// <param name="everybody">The step needs every member.</param>
    internal static bool HoldsPlan(Squad squad, Agent actor, bool everybody = false)
    {
        for (var i = 0; i < squad.Members.Count; i++)
        {
            var member = squad.Members[i];
            if (!Living(member) || !LeavingFirst(squad, member)) continue;
            if (everybody || member == actor || !Stays(squad, member)) return true;
        }
        return false;
    }

    // No way led out: it takes cover where it is.
    private static bool Stays(Squad squad, Agent agent)
        => agent.Avoid.StayRevision == squad.Avoid.Revision && agent.Avoid.Stay > StayPhase.WalkingOut;

    /// <summary>
    /// The legs a route search of this squad leaves out: those ending in an area that doesn't hold what it heads for.
    /// </summary>
    internal static System.Func<Vector3, Vector3, bool> LegsOf(Squad squad)
        => squad.Avoid.LegLeftOut ??= (end, target) => !WalkingThrough(squad) && HoldsBesides(squad, end, target);

    /// <summary>
    /// True where no bot of the squad should stand or be sent to stand: inside an area, unless the squad walks through
    /// to its goal or leaves the map.
    /// </summary>
    internal static bool MustLeave(Squad squad, Vector3 position)
    {
        if (!Holds(squad, position)) return false;
        return squad.Objective.Location?.Category != WaypointCategory.Exfil && !WalkingThrough(squad);
    }

    /// <summary>True while the position is inside an area the squad walks through: it is not to leave it.</summary>
    internal static bool Crossing(Squad squad, Vector3 position) => Holds(squad, position) && !MustLeave(squad, position);

    /// <summary>
    /// True when the squad and its members must not have this goal now. Whatever offers, keeps or drops a goal asks this,
    /// so that nothing is handed out and then taken back. A goal of its own is refused inside an area unless the squad
    /// walks through to it; a place to stand by something else is refused only where nobody should stand.
    /// </summary>
    internal static bool Refuses(Squad squad, Waypoint goal)
    {
        if (!Any(squad) || goal.Category == WaypointCategory.Exfil) return false;
        var state = squad.Avoid;
        if (state.WalkGoalId == goal.Id && state.WalkRevision == state.Revision) return false;
        // A plan that walks through has its step, its loot and its orders there.
        if (goal.IsStandSpot ? MustLeave(squad, goal.Position)
            : Holds(squad, goal.Position)
                && !(state.PlanWalks && OneAreaHolds(squad, goal.Position, state.PlanWalkStep))) return true;
        return state.NoWayRound.TryGetValue(goal.Id, out var found) && found == state.Revision;
    }

    /// <summary>Refuses the goal while the current set of areas stands: no walk to it keeps out.</summary>
    /// <param name="sideClosed">No try got beyond the area: goals past it are then judged by their way before the offer.</param>
    internal static void NoteNoWayRound(Squad squad, int goalId, bool sideClosed = false)
    {
        if (!Any(squad)) return;
        squad.Avoid.NoWayRound[goalId] = squad.Avoid.Revision;
        if (sideClosed) squad.Avoid.ClosedSide = squad.Avoid.Revision;
    }

    internal static void NoteNoWaySite(Squad squad, Vector3 site)
    {
        if (!Any(squad)) return;
        var state = squad.Avoid;
        if (state.NoWaySitesRevision != state.Revision) state.NoWaySites.Clear();
        state.NoWaySitesRevision = state.Revision;
        state.NoWaySites.Add(site);
    }

    internal static bool NoWaySite(Squad squad, Vector3 site)
    {
        if (!Any(squad) || squad.Avoid.NoWaySitesRevision != squad.Avoid.Revision) return false;
        for (var i = 0; i < squad.Avoid.NoWaySites.Count; i++)
            if ((squad.Avoid.NoWaySites[i] - site).sqrMagnitude < 1f) return true;
        return false;
    }

    /// <summary>Frees the goal for the whole squad until the set of areas changes.</summary>
    internal static void WalkThrough(Squad squad, Waypoint goal)
    {
        if (!Any(squad)) return;
        squad.Avoid.WalkGoalId = goal.Id;
        squad.Avoid.WalkRevision = squad.Avoid.Revision;
    }

    internal static void Wait(Squad squad)
    {
        if (!Any(squad)) return;
        squad.Avoid.WaitId++;
        squad.Avoid.WaitRevision = squad.Avoid.Revision;
        squad.Avoid.WaitSawInk = false;
        squad.Avoid.WaitBeganLeaving = squad.ExtractRequested;
    }

    /// <summary>True while the squad waits and the set of areas it waits out is unchanged.</summary>
    internal static bool Waiting(Squad squad) => Any(squad) && squad.Avoid.WaitRevision == squad.Avoid.Revision;

    internal static void EndWait(Squad squad) => squad.Avoid.WaitRevision = -1;

    /// <summary>True while the bot's goal is the place it waits at: not a trip, so no stuck watch or strikes.</summary>
    internal static bool IsWaitGoal(Agent agent)
        => agent.Avoid.WaitHold != null && agent.Objective.Location == agent.Avoid.WaitHold;

    /// <summary>Where a waiting bot looks for the man, once that is known.</summary>
    internal static Vector3? WatchPoint(Agent agent) => IsWaitGoal(agent) ? agent.Avoid.Watch : null;

    // No way led out: the bot stays in the area.
    private static bool WaitsInside(Agent agent)
        => IsWaitGoal(agent) && agent.Avoid.Stay > StayPhase.WalkingOut && Holds(agent.Squad, agent.Position);

    /// <summary>What the areas did to this bot's goal, for telemetry; empty for nothing.</summary>
    internal static string Effect(Agent agent)
    {
        var squad = agent.Squad;
        if (squad == null || !Any(squad)) return "";
        var state = squad.Avoid;
        var goal = agent.Objective.Location;
        if (goal?.Category == WaypointCategory.Exfil) return Holds(squad, goal.Position) ? "LeavesMap" : "";
        if (WaitsInside(agent)) return "WaitsInside";
        if (state.WaitRevision == state.Revision) return "Waits";
        if (goal == null) return "";
        if (state.WalkGoalId == goal.Id && state.WalkRevision == state.Revision) return "WalksThrough";
        return state.FartherGoalId == goal.Id ? "GoesFarther" : "";
    }
}
