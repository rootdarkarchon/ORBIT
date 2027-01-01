using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using UnityEngine;
using UnityEngine.AI;

// The stay of a bot that has to wait: the way out, or cover and a watched direction. Areas have a 30 m radius and lie at
// the origin unless a row says otherwise. Ways are scripted by the order in which the exit points are asked.
internal static class AvoidStayTests
{
    private const int ExitPoints = 16;

    private static Vector3 At(float x, float z = 0, float y = 0) => new(x, y, z);
    private static float[] Area(float x, float z) => [x, 0, z, 30, 3];

    private sealed class Scene
    {
        internal readonly Squad Squad = new();
        internal readonly Agent Agent;
        internal readonly WaypointSystem Waypoints = new();
        // The n-th exit point asked for, and the corners the bot's way to it has (null: no way).
        internal readonly Dictionary<int, Vector3[]> Ways = new();
        internal readonly Dictionary<int, Vector3> Points = new();
        internal Vector3[] ToCentre;
        private int _asked;

        internal Scene(Vector3 position, params float[][] areas)
        {
            InkBridge.Areas.Clear();
            InkBridge.Areas["bot0"] = areas.SelectMany(a => a).ToArray();
            Agent = new Agent { Squad = Squad, Bot = new Bot { ProfileId = "bot0" }, Position = position };
            Squad.Members.Add(Agent);
            Time.frameCount += 10;
            Physics.Blocked = (_, _) => false;
            NavMesh.Way = (from, to) =>
            {
                if (areas.Any(a => (to - At(a[0], a[2], a[1])).sqrMagnitude < 1f)) return ToCentre;
                if (Waypoints.TravelCover.Any(c => (to - c.Position).sqrMagnitude < .01f)) return [from, to];
                Points[_asked] = to;
                return Ways.GetValueOrDefault(_asked++);
            };
        }

        internal void Cover(Vector3 at, Vector3 wall, CoverCategory category = CoverCategory.Hard)
            => Waypoints.TravelCover.Add(new CoverPoint(at, wall, category, CoverLevel.Stay));
    }

    // Drives the stay until the bot stands or walks out; it reaches its cover at once. Returns the path queries.
    private static int Drive(Scene scene, Action<bool, string> check, bool begin = true)
    {
        var agent = scene.Agent;
        Check(AvoidAreas.Any(scene.Squad), check);
        if (begin) AvoidExit.Begin(scene.Squad, agent);
        var queries = NavMesh.Queries;
        var arrived = false;
        for (var frame = 0; frame < 60; frame++)
        {
            Time.frameCount++;
            var before = NavMesh.Queries;
            var moved = AvoidExit.Step(scene.Squad, agent, arrived, false, scene.Waypoints);
            check(NavMesh.Queries - before <= 1, "a stay asks at most one path per frame");
            arrived = moved && agent.Avoid.Stay == StayPhase.ToCover;
            if (arrived) agent.Position = agent.Avoid.StaySpot;
            if (agent.Avoid.Stay == StayPhase.WalkingOut) break;
        }
        if (agent.Avoid.Stay == StayPhase.WalkingOut) return NavMesh.Queries - queries;
        check(agent.Avoid.Stay == StayPhase.Stands, "the stay settles");
        var settled = NavMesh.Queries;
        for (var frame = 0; frame < 20; frame++)
        {
            Time.frameCount++;
            check(!AvoidExit.Step(scene.Squad, agent, true, false, scene.Waypoints), "a bot that stands gets no other spot");
        }
        check(NavMesh.Queries == settled, "and asks for no path");
        return settled - queries;
    }

    private static void Check(bool value, Action<bool, string> check) => check(value, "the scene has its area");

    internal static void Run(Action<bool, string> check)
    {
        void Walks(Scene scene, int way, string row)
        {
            Drive(scene, check);
            check(scene.Agent.Avoid.Stay == StayPhase.WalkingOut && (scene.Agent.Avoid.StaySpot - scene.Points[way]).sqrMagnitude < .01f,
                $"{row}: walks way {way}, got {scene.Agent.Avoid.Stay} {scene.Agent.Avoid.StaySpot}");
        }
        void Stays(Scene scene, string row)
        {
            var from = scene.Agent.Position;
            var queries = Drive(scene, check);
            check(scene.Agent.Avoid.Stay == StayPhase.Stands && (scene.Agent.Avoid.StaySpot - from).sqrMagnitude < .01f
                  && queries == ExitPoints + 1, $"{row}: stays after every way and one look, {queries} queries");
        }
        // Out sideways from a corner, far enough to end outside a single area at the origin.
        Vector3[] Via(Vector3 from, Vector3 corner, float z = 40) => [from, corner, At(corner.x, z)];

        // ---- Bent corridor.
        var scene = new Scene(At(-20), Area(0, 0));
        scene.Ways[2] = Via(At(-20), At(-17));
        Walks(scene, 2, "the only way bends towards the danger");
        scene = new Scene(At(-20), Area(0, 0));
        scene.Ways[0] = Via(At(-20), At(-17));
        scene.Ways[1] = Via(At(-20), At(-19.5f), 60);
        Walks(scene, 1, "a way that never comes nearer is taken before a shorter one that does");
        check(scene.Points.Count == 2, "and at once");

        // ---- Rooms.
        scene = new Scene(At(-16), Area(0, 0));
        scene.Ways[0] = Via(At(-16), At(-9), 60);
        scene.Ways[1] = Via(At(-16), At(-9), 32);
        Walks(scene, 1, "only a door on his side, 9 m from him: the shortest way");

        scene = new Scene(At(-16), Area(0, 0));
        for (var i = 0; i < ExitPoints; i++) scene.Ways[i] = Via(At(-16), At(-4));
        scene.ToCentre = [At(-16), At(-4), At(0)];
        Physics.Blocked = (_, b) => b.x > -3f;
        scene.Cover(At(-16, -1), At(1), CoverCategory.Soft);
        scene.Cover(At(-16, 1), At(-1));
        scene.Cover(At(-10), At(1));
        scene.Cover(At(-16, -3), At(1));
        Drive(scene, check);
        var state = scene.Agent.Avoid;
        check(state.Stay == StayPhase.Stands && state.InCover && (state.StaySpot - At(-16, -3)).sqrMagnitude < .01f,
            $"the door close to him: stays in hard cover with its wall towards the door, got {state.StaySpot}");
        check(state.Watch is { } door && (door - At(-4)).sqrMagnitude < .01f, $"and looks at the door, got {state.Watch}");
        scene.Agent.Avoid.WaitHold = scene.Agent.Objective.Location = new Waypoint { Position = state.StaySpot };
        check(AvoidAreas.Effect(scene.Agent) == "WaitsInside" && AvoidAreas.WatchPoint(scene.Agent) != null,
            "telemetry says that it waits inside");

        scene = new Scene(At(-16), Area(0, 0));
        scene.Ways[0] = [At(-16), At(-22), At(-22, 40)];
        Walks(scene, 0, "a door on the other side");
        check(scene.Points.Count == 1, "at once");

        scene = new Scene(At(-16), Area(0, 0));
        scene.Ways[5] = Via(At(-16), At(-12));
        Walks(scene, 5, "the straight points lie behind walls, one behind at 135 degrees can be reached");

        // ---- Storeys.
        scene = new Scene(At(-5, 0, 4), Area(0, 0));
        check(!AvoidAreas.Holds(scene.Squad, scene.Agent.Position), "a storey above the danger is not inside");
        Drive(scene, check);
        check(scene.Points.Count == 0 && scene.Agent.Avoid.Stay == StayPhase.Stands, "nothing to leave: no way out is asked");

        scene = new Scene(At(-15), Area(0, 0));
        scene.Ways[0] = [At(-15), At(-12), At(-12, 0, 4), At(0, 5, 4), At(40, 5, 4)];
        Walks(scene, 0, "the way out runs over the floor above the danger");

        scene = new Scene(At(-15), Area(0, 0));
        for (var i = 0; i < ExitPoints; i++) scene.Ways[i] = [At(-15), At(-4), At(-4, 0, 4), At(40, 0, 4)];
        Stays(scene, "the stairs are beside the danger");

        // ---- Two overlapping areas: 12 m from the first, outside the second.
        scene = new Scene(At(-12), Area(0, 0), Area(20, 0));
        scene.Ways[0] = [At(-12), At(-8), At(-8, -60)];
        scene.Ways[1] = [At(-12), At(-12, 14), At(20, 14), At(70, 14)];
        Walks(scene, 1, "through the second at 14 m rather than past the first at 8 m");
        scene = new Scene(At(-12), Area(0, 0), Area(20, 0));
        for (var i = 0; i < ExitPoints; i++)
            scene.Ways[i] = i % 2 == 0
                ? [At(-12), At(-12, 40), At(20, 40), At(20, 5), At(70, 5)]
                : [At(-12), At(-4), At(-4, -60)];
        Drive(scene, check);
        check(scene.Agent.Avoid.Stay == StayPhase.Stands, "every way passes one of the two: stays");

        // ---- At the place itself, and locked in.
        scene = new Scene(At(-3), Area(0, 0));
        scene.Ways[0] = Via(At(-3), At(-1));
        Walks(scene, 0, "at the place itself any way is better than staying");
        scene = new Scene(At(-10), Area(0, 0));
        Stays(scene, "locked in");
        check(scene.Agent.Avoid.Watch is { } man && man.sqrMagnitude < .01f, "without a way to it, he looks towards the danger");

        // ---- The set changes while it stays: judged anew from its place.
        InkBridge.Areas["bot0"] = Area(5, 0);
        Time.frameCount++;
        check(AvoidAreas.Any(scene.Squad) && scene.Agent.Avoid.StayRevision != scene.Squad.Avoid.Revision,
            "a changed set ends the stay");

        // ---- The bot that waits outside takes cover too: outside, and reached without entering an area.
        scene = new Scene(At(-60), Area(0, 0));
        scene.ToCentre = [At(-60), At(0)];
        scene.Cover(At(-25), At(1));
        scene.Cover(At(60), At(-1));
        scene.Cover(At(-60, 5), At(1), CoverCategory.Soft);
        var asked = Drive(scene, check);
        check(scene.Agent.Avoid.InCover && (scene.Agent.Avoid.StaySpot - At(-60, 5)).sqrMagnitude < .01f
              && scene.Points.Count == 0, $"outside: cover outside the area with a free way, got {scene.Agent.Avoid.StaySpot}");
        check(asked == 4, $"one look, two covers asked, one more look there: {asked}");

        // ---- A walk that fails under way: chosen anew from where it stands, without that spot.
        scene = new Scene(At(-16), Area(0, 0));
        scene.Ways[0] = [At(-16), At(-22), At(-22, 40)];
        Walks(scene, 0, "a walk out");
        var lost = scene.Agent.Avoid.StaySpot;
        for (var i = 1; i < 2 * ExitPoints; i++) scene.Ways[i] = Via(At(-18), At(-22));
        scene.Agent.Position = At(-18);
        Time.frameCount++;
        check(AvoidExit.Step(scene.Squad, scene.Agent, false, true, scene.Waypoints)
              && scene.Agent.Avoid.Stay == StayPhase.WaysOut && (scene.Agent.Avoid.StaySpot - At(-18)).sqrMagnitude < .01f,
            "a failed walk out stops where the bot is");
        Drive(scene, check, begin: false);
        check(scene.Agent.Avoid.Stay == StayPhase.WalkingOut && (scene.Agent.Avoid.StaySpot - lost).sqrMagnitude > 4f,
            $"and takes another way, got {scene.Agent.Avoid.Stay} {scene.Agent.Avoid.StaySpot}");
        // With no other way it takes cover there.
        scene = new Scene(At(-16), Area(0, 0));
        scene.Ways[0] = [At(-16), At(-22), At(-22, 40)];
        Walks(scene, 0, "the only walk out");
        Time.frameCount++;
        AvoidExit.Step(scene.Squad, scene.Agent, false, true, scene.Waypoints);
        scene.ToCentre = [At(-16), At(0)];
        scene.Cover(At(-16, 3), At(1));
        Drive(scene, check, begin: false);
        check(scene.Agent.Avoid.Stay == StayPhase.Stands && scene.Agent.Avoid.InCover,
            "no other way: cover from where it stands");

        // ---- A cover walk that fails: the next cover. A mate's cover is not offered.
        scene = new Scene(At(-60), Area(0, 0));
        scene.ToCentre = [At(-60), At(0)];
        scene.Cover(At(-60, 3), At(1));
        scene.Cover(At(-60, 9), At(1));
        AvoidExit.Begin(scene.Squad, scene.Agent);
        for (var frame = 0; frame < 5 && scene.Agent.Avoid.Stay != StayPhase.ToCover; frame++)
        {
            Time.frameCount++;
            AvoidAreas.Any(scene.Squad);
            AvoidExit.Step(scene.Squad, scene.Agent, false, false, scene.Waypoints);
        }
        Time.frameCount++;
        check(AvoidExit.Step(scene.Squad, scene.Agent, false, true, scene.Waypoints) && !scene.Agent.Avoid.InCover,
            "a cover walk that fails is given up");
        Drive(scene, check, begin: false);
        check((scene.Agent.Avoid.StaySpot - At(-60, 9)).sqrMagnitude < .01f, $"for the next cover, got {scene.Agent.Avoid.StaySpot}");

        foreach (var apart in new[] { 1.5f, 3f })
        {
            scene = new Scene(At(-60), Area(0, 0));
            scene.ToCentre = [At(-60), At(0)];
            var mate = new Agent { Squad = scene.Squad, Bot = new Bot { ProfileId = "mate" }, Position = At(-60, 3) };
            scene.Squad.Members.Add(mate);
            mate.Avoid.WaitHold = mate.Objective.Location = new Waypoint { Position = At(-60, 3) };
            scene.Cover(At(-60, 3), At(1));
            scene.Cover(At(-60, 3 + apart), At(1));
            Check(AvoidAreas.Any(scene.Squad), check);
            (mate.Avoid.InCover, mate.Avoid.StaySpot, mate.Avoid.StayRevision) = (true, At(-60, 3), scene.Squad.Avoid.Revision);
            Drive(scene, check);
            // Both covers within 2 m of the mate's are his.
            check((scene.Agent.Avoid.StaySpot - (apart < 2f ? At(-60) : At(-60, 3 + apart))).sqrMagnitude < .01f,
                $"a mate's cover is left to the mate, {apart} m apart: got {scene.Agent.Avoid.StaySpot}");
        }
    }
}
