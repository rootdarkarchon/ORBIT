using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using UnityEngine;
using Route = Orbit.Systems.MovementSystem.AvoidedRoute;

var checks = 0;
void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
    checks++;
}

// Areas have a 30 m radius and lie at the origin unless a row says otherwise. x, y, z per point.
var movement = new MovementSystem();
Vector3 At(float x, float z = 0, float y = 0) => new(x, y, z);
float[] Area(float x, float z) => [x, 0, z, 30, 3];
(Squad Squad, Agent Agent) Setup(Vector3 position, params float[][] areas)
{
    InkBridge.Areas.Clear();
    if (areas.Length > 0) InkBridge.Areas["bot0"] = areas.SelectMany(a => a).ToArray();
    movement._travelWorld.CompletePath = (a, b) => [a, b];
    var squad = new Squad();
    var agent = new Agent { Squad = squad, Bot = new Bot { ProfileId = "bot0" }, Position = position };
    squad.Members.Add(agent);
    Time.frameCount += 10;
    return (squad, agent);
}
Waypoint Goal(Agent agent, Vector3 position, WaypointCategory category = WaypointCategory.ContainerLoot, int id = 1)
{
    var goal = new Waypoint { Id = id, Category = category, Position = position };
    agent.Objective.Location = agent.Squad.Objective.Location = goal;
    return goal;
}
// Orders the walk and lets the frames pass until its search is over.
(Route Result, NavJob Job, int Queries) Walk(Agent agent, Vector3 target, bool errand = false)
{
    agent.Movement.PathRevision++;
    agent.Movement.Errand = errand;
    var job = new NavJob(agent.Position, target);
    var start = movement._travelWorld.Queries;
    var result = Route.Wait;
    for (var frame = 0; frame < 30 && result == Route.Wait; frame++)
    {
        Time.frameCount++;
        var before = movement._travelWorld.Queries;
        result = movement.Judge(agent, job);
        Check(movement._travelWorld.Queries - before <= 1, "at most one path query per frame");
    }
    var queries = movement._travelWorld.Queries - start;
    Check(queries <= 12, "a search takes at most twelve queries");
    return (result, job, queries);
}
bool Clear(NavJob job, params float[][] areas)
    => areas.All(a => KeepOut.Clears(job.Path[0], job.Path, new(a[0], a[1], a[2]), a[3], a[4]));
bool Noted(Squad squad, Waypoint goal) => AvoidAreas.Refuses(squad, goal);
// A wall along x = 0 lets no leg round the place through.
Vector3[] Walled(Vector3 a, Vector3 b) => Math.Abs(a.z) + Math.Abs(b.z) > 1 ? null : [a, b];

var centre = Area(0, 0);
// ---- A side is closed only when no try got beyond the area.
foreach (var beyond in new[] { false, true })
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(60));
    // Beyond the area the goal itself is walled in: both side legs are walked, the last one never.
    movement._travelWorld.CompletePath = beyond ? (a, b) => (b - goal.Position).sqrMagnitude < 1f ? null : [a, b] : Walled;
    var walk = Walk(agent, goal.Position);
    Check(walk.Result != Route.Walk && Noted(squad, goal) && AvoidAreas.SideClosed(squad) == !beyond,
        beyond ? "a dead end past the area closes no side" : "no try past the area closes the side");
    movement._travelWorld.CompletePath = (a, b) => [a, b];
}
// ---- The rule for a way.
{
    var (squad, agent) = Setup(At(-60));
    var goal = Goal(agent, At(60));
    var walk = Walk(agent, goal.Position);
    Check(walk.Result == Route.Walk && walk.Queries == 0 && walk.Job.Path.Length == 2, "without any area a walk is as before");
}
{
    var (_, agent) = Setup(At(-60), centre);
    Goal(agent, At(60));
    var walk = Walk(agent, At(60));
    Check(walk.Result == Route.Walk && walk.Queries > 0 && Clear(walk.Job, centre) && walk.Job.Travel == null, "through: walks round");
}
foreach (var (name, from, to) in new[]
{
    ("past", At(-60, 40), At(60, 40)),
    ("out from inside", At(10), At(60)),
    ("a storey above", At(-60, 0, 8), At(60, 0, 8)),
})
{
    var (_, agent) = Setup(from, centre);
    Goal(agent, to);
    var walk = Walk(agent, to);
    Check(walk.Result == Route.Walk && walk.Queries == 0 && walk.Job.Path.Length == 2, $"{name}: the way is free");
}
foreach (var (name, corners) in new[]
{
    ("out past the centre", new[] { At(10), At(-60) }),
    ("back in", new[] { At(10), At(40), At(20), At(60) }),
})
{
    var (squad, agent) = Setup(corners[0], centre);
    var goal = Goal(agent, corners[^1]);
    agent.Movement.PathRevision++;
    var job = new NavJob(corners[0], corners[^1]) { Path = corners };
    Time.frameCount++;
    var before = movement._travelWorld.Queries;
    Check(movement.Judge(agent, job) == Route.Wait && movement._travelWorld.Queries == before, $"{name}: not walked from inside, no search");
    Check(AvoidAreas.LeavingFirst(squad, agent) && !Noted(squad, goal) && AvoidWalk.Waiting(agent), $"{name}: it leaves first, nothing is refused");
    InkBridge.Areas.Clear();
    Time.frameCount++;
    Check(!AvoidAreas.LeavingFirst(squad, agent), $"{name}: the mark ends with the set");
}
{
    var second = Area(0, 45);
    var (_, agent) = Setup(At(-60, 20), centre, second);
    Goal(agent, At(60, 20));
    var walk = Walk(agent, At(60, 20));
    Check(walk.Result == Route.Walk && walk.Queries > 0 && Clear(walk.Job, centre, second), "two areas side by side: round both");
}
{
    var left = Area(0, 60);
    var (_, agent) = Setup(At(-60), centre, left);
    Goal(agent, At(60));
    var walk = Walk(agent, At(60));
    Check(walk.Result == Route.Walk && Clear(walk.Job, centre, left), "the way round one leads into the other: the other side");
}
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(60));
    movement._travelWorld.CompletePath = Walled;
    var walk = Walk(agent, goal.Position);
    Check(walk.Result == Route.Wait && walk.Queries == 4 && Noted(squad, goal), "no way round: the goal is refused");
    var again = Walk(agent, goal.Position);
    Check(again.Result == Route.Wait && Noted(squad, goal), "and stays refused");
    InkBridge.Areas["bot0"] = Area(0, 500);
    Time.frameCount++;
    Check(!Noted(squad, goal), "until the set changes");
}
{
    var (_, agent) = Setup(At(-60), centre);
    Goal(agent, At(60));
    agent.Movement.PathRevision++;
    var job = new NavJob(agent.Position, At(60));
    Time.frameCount++;
    Check(movement.Judge(agent, job) == Route.Wait, "a search begins");
    var wider = new float[] { 0, 0, 0, 40, 3 };
    InkBridge.Areas["bot0"] = wider;
    var result = Route.Wait;
    for (var i = 0; i < 20 && result == Route.Wait; i++)
    {
        Time.frameCount++;
        result = movement.Judge(agent, job);
    }
    Check(result == Route.Walk && Clear(job, wider), "the set changes during the search: judged against the new one");
}
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(0));
    Time.frameCount++;
    AvoidAreas.WalkThrough(squad, goal);
    var walk = Walk(agent, goal.Position);
    Check(walk.Result == Route.Walk && walk.Queries == 0, "a goal the squad walks through to is not asked");
}
{
    var (squad, agent) = Setup(At(10), centre);
    Goal(agent, At(60));
    var stop = Walk(agent, At(10));
    Check(stop.Result == Route.Walk && !AvoidAreas.LeavingFirst(squad, agent), "a stop at its own feet inside is no walk");
}
// ---- Walks that find no way, by what walks.
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(60));
    movement._travelWorld.CompletePath = Walled;
    var walk = Walk(agent, At(60), errand: true);
    Check(walk.Result == Route.Refused && !Noted(squad, goal), "an errand fails and leaves no note");
    agent.Position = At(10);
    Time.frameCount++;
    Check(Walk(agent, At(-60), errand: true).Result == Route.Refused && !AvoidAreas.LeavingFirst(squad, agent), "an errand from inside too");
}
foreach (var plan in new[] { "mission", "rush", "approach" })
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(60), WaypointCategory.Synthetic);
    if (plan == "mission") squad.Operation = new OperationPlan { Member = agent };
    else if (plan == "rush") squad.Rush = new RushPlan { Member = agent };
    else squad.MainApproach.Member = agent;
    movement._travelWorld.CompletePath = Walled;
    var walk = Walk(agent, goal.Position);
    Check(walk.Result == Route.Wait && squad.Avoid.OrdersBlocked == squad.Avoid.Revision && !Noted(squad, goal), $"{plan}: the plan pauses, not the order");
}
{
    var (squad, agent) = Setup(At(-60), centre);
    var hold = Goal(agent, At(60), WaypointCategory.Synthetic);
    agent.InkHoldWaypoint = hold;
    movement._travelWorld.CompletePath = Walled;
    Check(Walk(agent, hold.Position).Result == Route.Wait && agent.Avoid.NoRejoin == squad.Avoid.Revision, "no way to the held mate: no rejoin under this set");
}
{
    var (squad, agent) = Setup(At(-60), centre);
    var goal = Goal(agent, At(60));
    squad.Camp.Member = agent;
    movement._travelWorld.CompletePath = Walled;
    Check(Walk(agent, goal.Position).Result == Route.Refused && Noted(squad, goal), "a camp's walk fails as an ordinary walk");
}
// ---- To an exit: round if it can, else straight on.
foreach (var mission in new[] { false, true })
{
    var name = mission ? "extraction mission" : "exit goal";
    (Squad Squad, Agent Agent, Waypoint Goal) Exit(Vector3 from, Vector3 exit, params float[][] areas)
    {
        var (squad, agent) = Setup(from, areas);
        var goal = Goal(agent, exit, mission ? WaypointCategory.Synthetic : WaypointCategory.Exfil);
        if (mission) squad.Operation = new OperationPlan { Member = agent, Definition = new() { Extraction = true }, ExitPosition = exit };
        return (squad, agent, goal);
    }
    {
        var (_, agent, goal) = Exit(At(-60, 40), At(60, 40), centre);
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && walk.Queries == 0, $"{name}: an area beside the way");
    }
    {
        var (_, agent, goal) = Exit(At(-60), At(60), centre);
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && Clear(walk.Job, centre), $"{name}: an area on the way is gone round");
    }
    {
        var (squad, agent, goal) = Exit(At(-60), At(60), centre);
        movement._travelWorld.CompletePath = Walled;
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && walk.Job.Path.Length == 2 && !Noted(squad, goal), $"{name}: without a way round it walks straight on");
        agent.Position = At(-50);
        var again = Walk(agent, goal.Position);
        Check(again.Result == Route.Walk && again.Queries == 0, $"{name}: and doesn't search again while the set stays");
        InkBridge.Areas["bot0"] = new float[] { 0, 0, 0, 31, 3 };
        Time.frameCount++;
        Check(Walk(agent, goal.Position).Queries > 0, $"{name}: a new set is searched again");
    }
    {
        var (_, agent, goal) = Exit(At(-60), At(60), Area(60, 0));
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && walk.Queries == 0, $"{name}: an area that holds the exit is left out");
    }
    {
        var atExit = Area(120, 0);
        var (_, agent, goal) = Exit(At(-60), At(120), atExit, centre);
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && walk.Queries > 0 && Clear(walk.Job, centre), $"{name}: a second area on the way still counts");
    }
    {
        // A leg that heads for the exit settles nothing for the whole way.
        var (squad, agent, goal) = Exit(At(-60), At(160), centre);
        movement._travelWorld.CompletePath = Walled;
        var leg = Walk(agent, At(60));
        Check(leg.Result == Route.Walk && !Noted(squad, goal), $"{name}: a leg without a way round is walked and not noted");
        movement._travelWorld.CompletePath = (a, b) => [a, b];
        Time.frameCount++;
        var whole = Walk(agent, goal.Position);
        Check(whole.Queries > 0 && Clear(whole.Job, centre), $"{name}: the exit itself still searches its way round");
    }
    {
        var (squad, agent, goal) = Exit(At(10), At(-60), centre);
        var walk = Walk(agent, goal.Position);
        Check(walk.Result == Route.Walk && !AvoidAreas.LeavingFirst(squad, agent) && !Noted(squad, goal), $"{name}: from inside it does not walk out first");
    }
}
{
    var (squad, agent) = Setup(At(-60), centre);
    squad.ExtractRequested = true;
    var goal = Goal(agent, At(60));
    movement._travelWorld.CompletePath = Walled;
    Check(Walk(agent, goal.Position).Result == Route.Wait && Noted(squad, goal), "wanting to leave does not make an ordinary goal an exit");
}
// ---- An area that appears while the bot walks.
{
    var (_, agent) = Setup(At(-60));
    Goal(agent, At(60));
    agent.Movement.Status = MovementStatus.Moving;
    agent.Movement.Target = At(60);
    agent.Movement.Path = [At(-70), At(-60), At(60)];
    agent.Movement.CurrentCorner = 1;
    var orders = movement.Orders;
    movement.Rejudge(agent);
    InkBridge.Areas["bot0"] = Area(0, 100);
    Time.frameCount++;
    movement.Rejudge(agent);
    Check(movement.Orders == orders, "an area away from the rest of the way changes nothing");
    InkBridge.Areas["bot0"] = centre;
    Time.frameCount++;
    movement.Rejudge(agent);
    Check(movement.Orders == orders + 1, "an area on the rest of the way orders the walk again");
    agent.Movement.Path = [At(-60), At(60)];
    Time.frameCount++;
    movement.Rejudge(agent);
    Check(movement.Orders == orders + 1, "once per set of areas");
}
AvoidStayTests.Run(Check);
Console.WriteLine($"PASS {checks} avoided way checks (real walk rule, search, resolve and stay)");
