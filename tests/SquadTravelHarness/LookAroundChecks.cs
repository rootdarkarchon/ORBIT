using Orbit;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Systems;
using UnityEngine;
using UnityEngine.AI;

/// <summary><c>patrol_look_around</c> on: the production LookSystem over walking, standing and interrupted bodies.</summary>
internal static class LookAroundChecks
{
    private const float Step = .05f;

    private static float _now = 1000f;

    internal static void Run(Action<bool, string> check)
    {
        ServerConfig.General.PatrolLookAround = true;
        Log.InfoEnabled = PerformanceJournal.Enabled = false;
        Walk(check);
        Stand(check);
        Interruptions(check);
        Ground(check);
        Squads(check);
        Allocations(check);
        ServerConfig.General.PatrolLookAround = false;
    }

    private static Agent[] Group(int count)
    {
        Physics.Obstacle = false;
        NavMesh.Missing = NavMesh.Disconnected = false;
        NavMesh.Width = 99; NavMesh.Floor = 0; NavMesh.RightWall = float.MaxValue;
        var squad = new Squad();
        var agents = Enumerable.Range(0, count).Select(i => new Agent { Id = i + 7, Squad = squad }).ToArray();
        squad.Members.AddRange(agents);
        return agents;
    }

    private static void Tick(List<Agent> agents, bool sprint = false)
    {
        _now += Step;
        Time.time = _now;
        Time.deltaTime = Step;
        Time.frameCount++;
        foreach (var agent in agents)
            if (agent.Movement.HasPath) SquadTravel.Steer(agent, Vector3.forward, false, sprint);
        LookSystem.Update(agents);
    }

    /// <summary>Where the head points from the +z travel direction, degrees to the right: the body's commanded yaw and the head on it.</summary>
    private static float Yaw(Agent agent) => BodyYaw(agent) - agent.Player.HeadRotation.y;

    private static float BodyYaw(Agent agent)
        => MathF.Atan2(agent.Bot.Steering.Direction.x, agent.Bot.Steering.Direction.z) * 180f / MathF.PI;

    private static List<float> Record(Agent agent, float seconds)
    {
        var agents = new List<Agent> { agent };
        var yaws = new List<float>();
        for (var t = 0f; t < seconds; t += Step) { Tick(agents); yaws.Add(Yaw(agent)); }
        return yaws;
    }

    /// <summary>Span of the look in every five-second window, one window a second; across the back counts the short way.</summary>
    private static List<float> Spans(List<float> yaws)
    {
        var spans = new List<float>();
        var window = (int)(5f / Step);
        for (var start = 0; start + window <= yaws.Count; start += (int)(1f / Step))
        {
            var sorted = yaws.GetRange(start, window).Select(y => (y + 360f) % 360f).Order().ToList();
            var gap = sorted[0] + 360f - sorted[^1];
            for (var i = 1; i < sorted.Count; i++) gap = MathF.Max(gap, sorted[i] - sorted[i - 1]);
            spans.Add(360f - gap);
        }
        return spans;
    }

    private static (float Median, float Narrow, float Along, float Shoulder) Measure(int bodies, Action<Agent> setup)
    {
        var spans = new List<float>();
        var yaws = new List<float>();
        for (var id = 0; id < bodies; id++)
        {
            var agent = Group(1)[0];
            agent.Id = id;
            setup(agent);
            var recorded = Record(agent, 120f);
            yaws.AddRange(recorded);
            spans.AddRange(Spans(recorded));
        }
        spans.Sort();
        return (spans[spans.Count / 2], spans.Count(s => s < 30f) / (float)spans.Count,
            yaws.Count(y => MathF.Abs(y) < 15f) / (float)yaws.Count, yaws.Count(y => MathF.Abs(y) > 105f) / (float)yaws.Count);
    }

    private static void Walk(Action<bool, string> check)
    {
        var walk = Measure(40, _ => { });
        Console.WriteLine($"walking alone, head: five-second span median {walk.Median:F0} deg, under 30 deg {walk.Narrow:P0}, "
            + $"along the way {walk.Along:P0}");
        check(walk.Median >= 60f && walk.Narrow < 1f / 3f, "a lone walker looks about");
        check(walk.Along > .5f, "he still looks mostly along his way");

        var agent = Group(1)[0];
        var sides = new List<int>();
        var path = agent.Movement.Path;
        var previous = 0f;
        var turn = 0f;
        var body = 0f;
        var head = 0f;
        var agents = new List<Agent> { agent };
        for (var i = 0; i < 6000; i++)
        {
            var started = agent.Look.Around.Start;
            Tick(agents);
            if (agent.Look.Around.Start != started && agent.Look.Around.Glancing(_now)) sides.Add(agent.Look.Around.Side);
            turn = MathF.Max(turn, MathF.Abs(Yaw(agent) - previous) / Step);
            previous = Yaw(agent);
            body = MathF.Max(body, MathF.Abs(BodyYaw(agent)));
            head = MathF.Max(head, MathF.Abs(agent.Player.HeadRotation.y));
        }
        var changes = sides.Zip(sides.Skip(1)).Count(pair => pair.First != pair.Second);
        check(changes > sides.Count / 3 && changes < sides.Count - sides.Count / 10, "both sides, not as a pendulum");
        check(body < .01f && head is > 30f and <= 40f, "walking, only the head turns, within its limit");
        check(turn <= 181f, "the head is eased, never snapped");
        check(LookSystem.OwnsHead(agent.Bot.HeadData), "the game's head turns stay out while ORBIT leads him");
        check(agent.Movement.Path == path && agent.Look.Target == null, "looking about claims neither the route nor the look target");
    }

    private static void Stand(Action<bool, string> check)
    {
        var walk = Measure(20, _ => { });
        var stand = Measure(20, a => a.Movement.Path = null);
        Console.WriteLine($"standing alone: five-second span median {stand.Median:F0} deg, under 30 deg {stand.Narrow:P0}");
        check(stand.Median > walk.Median + 30f && stand.Along < walk.Along, "standing, he looks around quicker and wider");

        var agent = Group(1)[0];
        agent.Movement.Path = null;
        agent.Player.Rotation = new(90, -35);
        Tick([agent]);
        check(MathF.Abs(Yaw(agent) - 90f) < .01f && agent.Bot.Steering.Direction.y == 0f, "a stand starts level along the way he faces");
    }

    private static void Interruptions(Action<bool, string> check)
    {
        // Each takes the glance away mid-turn: the head comes back to the way and stays.
        foreach (var (name, interrupt, sprint) in new (string, Action<Agent>, bool)[]
        {
            ("sprint wanted", _ => { }, true),
            ("sprinting", a => a.Player.Physical.Sprinting = true, false),
            ("loot", a => a.Objective.Status = ObjectiveStatus.Looting, false),
            ("door", a => a.Movement.DoorInteractHoldUntil = _now + 100f, false),
            ("medicine", a => a.Bot.Medecine.Using = true, false),
            ("vaulting out of a snag", a => a.Stuck.Soft.Status = SoftStuckStatus.Vaulting, false),
            ("rush", a => a.Squad.Rush = new(), false),
            ("prone", a => a.Movement.Prone = true, false),
        })
        {
            var agent = Group(1)[0];
            UntilGlancing(agent);
            interrupt(agent);
            var agents = new List<Agent> { agent };
            for (var i = 0; i < 10; i++) Tick(agents, sprint);
            for (var i = 0; i < 400; i++)
            {
                Tick(agents, sprint);
                check(Yaw(agent) == 0f && LookSystem.OwnsHead(agent.Bot.HeadData), $"{name}: eyes stay on the way");
            }
        }

        // The game gets the head back where it has its own use for it.
        foreach (var (name, take) in new (string, Action<Agent>)[]
        {
            ("enemy", a => a.Bot.Memory.GoalEnemy = new()),
            ("head on a seen enemy", a => a.Bot.HeadData.State = BotHeadData.EHeadState.EnemyVisibility),
            ("under fire", a => a.Bot.Memory.IsUnderFire = true),
            ("guard", a => a.TaskAssignment.Task = new Orbit.Tasks.Actions.GuardAction()),
            ("taken by INK", a => a.IsActive = false),
            ("asleep", a => a.IsDormant = true),
        })
        {
            var agent = Group(1)[0];
            UntilGlancing(agent);
            take(agent);
            var head = agent.Player.HeadRotation.y;
            var agents = new List<Agent> { agent };
            for (var i = 0; i < 100; i++) Tick(agents);
            check(!LookSystem.OwnsHead(agent.Bot.HeadData) && agent.Player.HeadRotation.y == head, $"{name}: ORBIT leaves the head alone");
        }

        var bot = Group(1)[0];
        UntilGlancing(bot);
        bot.Look.Target = new(8, 2, 8);
        var calls = bot.Bot.Steering.Calls;
        for (var i = 0; i < 200; i++) Tick([bot]);
        check(bot.Bot.Steering.Calls == calls && bot.Look.Target.Value.x == 8, "a task's look target is left alone");
        bot.Look.Target = null;
        UntilGlancing(bot);

        bot.IsActive = false;
        calls = bot.Bot.Steering.Calls;
        for (var i = 0; i < 200; i++) Tick([bot]);
        check(bot.Bot.Steering.Calls == calls && !bot.Look.Around.Active, "taken by INK: no steering command");
        bot.IsActive = true;
        bot.IsDormant = true;
        for (var i = 0; i < 200; i++) Tick([bot]);
        check(bot.Bot.Steering.Calls == calls, "asleep: no steering command");
    }

    private static void UntilGlancing(Agent agent)
    {
        var agents = new List<Agent> { agent };
        for (var i = 0; i < 1000; i++)
        {
            Tick(agents);
            if (MathF.Abs(Yaw(agent)) > 30f) return;
        }
        throw new Exception("no glance");
    }

    private static void Ground(Action<bool, string> check)
    {
        foreach (var (name, setup) in new (string, Action<Agent>)[]
        {
            ("stairs", a => a.Movement.Path = [new(0, 0, 0), new(0, 60, 100)]),
            ("narrow way", _ => NavMesh.Width = .8f),
        })
        {
            var agent = Group(1)[0];
            setup(agent);
            check(Record(agent, 60f).All(y => y == 0f), $"{name}: no glance");
        }

        var walled = Group(1)[0];
        NavMesh.RightWall = 1f;
        var yaws = Record(walled, 120f);
        check(yaws.Min() < -20f && yaws.Max() < 1f, "glances go into the open side, not at the wall beside him");
    }

    private static void Squads(Action<bool, string> check)
    {
        foreach (var standing in new[] { false, true })
        {
            var group = Group(4);
            if (standing)
                foreach (var a in group) a.Movement.Path = null;
            var agents = group.ToList();
            var left = new int[4];
            var right = new int[4];
            var widest = new float[4];
            var clashes = 0;
            for (var i = 0; i < 24000; i++)
            {
                Tick(agents);
                for (var slot = 0; slot < 4; slot++)
                {
                    var yaw = Yaw(group[slot]);
                    if (yaw < -20f) left[slot]++;
                    if (yaw > 20f) right[slot]++;
                    widest[slot] = MathF.Max(widest[slot], MathF.Abs(yaw));
                    for (var other = slot + 1; other < 4; other++)
                        if (group[slot].Look.Around.Glancing(_now) && group[other].Look.Around.Glancing(_now)
                            && Vector3.Dot(group[slot].Look.Around.Direction, group[other].Look.Around.Direction) > .5f) clashes++;
                }
            }
            check(clashes == 0, "mates beside each other don't glance the same way together");
            check(left[1] > right[1] && right[2] > left[2] && left[1] > 0 && right[1] > 0, "followers lean to their own flank and still check the other");
            if (standing)
                check(widest[0] <= 125.1f && widest.Skip(1).All(w => w > 110f), "standing, followers check behind and the point man doesn't");
            else check(widest.All(w => w <= 40f), "walking, nobody looks past the head's limit");
        }
    }

    private static void Allocations(Action<bool, string> check)
    {
        var agents = Group(4).ToList();
        agents[3].Movement.Path = null;
        for (var i = 0; i < 100; i++) Tick(agents);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++) Tick(agents);
        check(GC.GetAllocatedBytesForCurrentThread() == allocated, "looking about allocates no managed memory");
    }
}
