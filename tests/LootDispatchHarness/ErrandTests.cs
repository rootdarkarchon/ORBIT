using System;
using System.Linq;
using Orbit;
using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using Orbit.Tasks;
using Orbit.Tasks.Strategies;
using UnityEngine;

/// <summary>
/// The goal INK is told (errands), a held bot's goal left alone, the rich one that waits for a fighting mate and the
/// lead handed over by a leader who goes. Runs the real strategy methods and Errands.
/// </summary>
static class ErrandTests
{
    static Waypoint Point(int id, WaypointCategory category, float x, float radiusSqr = 25, string name = "fixture")
        => new(id, category, name, new(x, 0, 0), radiusSqr, new(), new(),
            category is WaypointCategory.LooseLoot or WaypointCategory.ContainerLoot or WaypointCategory.Corpse
                ? new MonoBehaviour() : null);

    static Waypoint Exit(int id, float x, Collider trigger = null)
        => new(id, WaypointCategory.Exfil, "gate", new(x, 0, 0), 225, new(), new(),
            new EFT.Interactive.ExfiltrationPoint { Trigger = trigger });

    static Collider Box(float x, float halfX, float halfZ)
        => new() { bounds = new() { min = new(x - halfX, -3, -halfZ), max = new(x + halfX, 3, halfZ) } };

    static (Squad s, WaypointSystem wp, GotoObjectiveStrategy st, Waypoint anchor) Setup(int size = 2)
    {
        Time.time = 500;
        Log.Messages.Clear();
        InkBridge.Controlled.Clear();
        InkBridge.Errands.Clear();
        InkBridge.ErrandTries = 0;
        InkBridge.TakesErrands = true;
        InkBridge.RefusesErrands = false;
        var anchor = Point(1416, WaypointCategory.Synthetic, 0);
        var s = new Squad();
        s.Objective.Location = anchor;
        s.Objective.Status = SquadObjectiveState.Active;
        s.Objective.StartTime = Time.time;
        s.Objective.Duration = 500;
        s.MainObjectives.Clear();
        for (var i = 0; i < size; i++)
        {
            var a = new Agent { Id = i, Squad = s, IsDormant = false, IsLeader = i == 0 };
            a.Bot.ProfileId = "p" + i;
            a.Player.HealthController.IsAlive = true;
            a.Position = new(100, 0, 0);
            a.Objective.Location = anchor;
            a.Objective.Status = ObjectiveStatus.Moving;
            s.Members.Add(a);
        }
        var wp = new WaypointSystem();
        return (s, wp, new GotoObjectiveStrategy(wp), anchor);
    }

    static void Hold(Agent agent)
    {
        InkBridge.Controlled.Add(agent.Bot.ProfileId);
        agent.IsActive = false;
    }

    static void Release(Agent agent)
    {
        InkBridge.Controlled.Remove(agent.Bot.ProfileId);
        agent.IsActive = true;
    }

    static void Tick(GotoObjectiveStrategy st, Squad s)
    {
        Time.time += .5f;
        st.Tick(s);
    }

    static (ErrandKind, float, float) Short(Errand e) => (e.Kind, e.Radius, e.Weight);

    internal static void Run(Action<bool, string> check)
    {
        Mapping(check);
        Pushing(check);
        Freeze(check);
        RichWaits(check);
        Leader(check);
        InkBridge.Controlled.Clear();
        InkBridge.TakesErrands = false;
    }

    static void Mapping(Action<bool, string> check)
    {
        var (s, _, _, anchor) = Setup();
        var a = s.Members[0];
        void Line(Waypoint goal, ObjectiveStatus status, ErrandKind kind, float radius, float weight, string what)
        {
            a.Objective.Location = goal;
            a.Objective.Status = status;
            check(Short(Errands.For(a)) == (kind, radius, weight), $"{what}: {Errands.For(a)}");
        }
        var quest = Point(1, WaypointCategory.Quest, 10, 1);
        var loot = Point(2, WaypointCategory.LooseLoot, 20);
        var box = Point(3, WaypointCategory.ContainerLoot, 30);
        var body = Point(4, WaypointCategory.Corpse, 40, 100);
        var patrol = Point(5, WaypointCategory.Synthetic, 50);
        Line(quest, ObjectiveStatus.Moving, ErrandKind.Travel, 2, .7f, "a quest on the way, at least 2 m");
        Line(loot, ObjectiveStatus.None, ErrandKind.Travel, 5, .5f, "loot on the way");
        Line(body, ObjectiveStatus.Moving, ErrandKind.Travel, 10, .4f, "a body on the way");
        Line(patrol, ObjectiveStatus.Failed, ErrandKind.Travel, 5, .2f, "a patrol point");
        Line(box, ObjectiveStatus.Looting, ErrandKind.Guard, 3, .5f, "looting a box");
        Line(body, ObjectiveStatus.Looting, ErrandKind.Guard, 3, .4f, "looting a body");
        Line(quest, ObjectiveStatus.Finished, ErrandKind.Guard, 4, .7f, "at the quest place, at least 4 m");
        Line(patrol, ObjectiveStatus.Finished, ErrandKind.Guard, 5, .2f, "at a patrol point");
        Line(null, ObjectiveStatus.None, ErrandKind.None, 0, 0, "no goal");

        a.Objective.Location = patrol;
        a.Guard.CoverPoint = new CoverPoint(new(52, 0, 1), Vector3.zero, CoverCategory.None, CoverLevel.Stay);
        a.Objective.Status = ObjectiveStatus.Finished;
        check(Errands.For(a).Point.x == 52, "a reached point is guarded from its cover");
        a.Objective.Status = ObjectiveStatus.Moving;
        check(Errands.For(a).Point.x == 50, "on the way the place itself counts");
        s.Camp.Slot = patrol;
        Line(patrol, ObjectiveStatus.Moving, ErrandKind.Travel, 8, .8f, "to an ambush slot");
        Line(patrol, ObjectiveStatus.Finished, ErrandKind.Guard, 8, .8f, "in an ambush slot");
        check(Errands.For(a).Point.x == 52, "the slot's cover point");
        s.Camp.Slot = null;
        a.Guard.CoverPoint = null;
        s.Rush = new() { PostOrder = patrol, Post = new(70, 4, 0), There = false };
        Line(patrol, ObjectiveStatus.Finished, ErrandKind.Travel, 6, .8f, "a leg to the sniper post");
        s.Rush.There = true;
        Line(patrol, ObjectiveStatus.Finished, ErrandKind.Guard, 6, .8f, "on the sniper post");
        check(Errands.For(a).Point.x == 70, "the post is the point");
        s.Rush = null;

        // The exit.
        var gate = Exit(9, 200, Box(200, 6, 4));
        gate.ExfilInteriorPosition = new Vector3(202, 0, 1);
        a.Objective.Location = gate;
        a.Objective.Status = ObjectiveStatus.Moving;
        var errand = Errands.For(a);
        check(Short(errand) == (ErrandKind.Extract, 3, .8f) && errand.Point.x == 202 && !errand.Alone,
            $"the squad's exit: the largest circle inside the trigger round the interior point: {errand}");
        ((EFT.Interactive.ExfiltrationPoint)gate.Target).Trigger = Box(200, 60, 60);
        check(Errands.For(a).Radius == 3, "worked out once per exit");
        a.Objective.Location = Exit(10, 300);
        check(Errands.For(a).Radius == 15, "an exit without a trigger: the arrival radius");
        a.Objective.Location = Exit(11, 300, Box(400, 5, 5));
        check(Errands.For(a).Radius == 2, "a point outside the trigger gives no circle: 2 m");
        a.Objective.Location = Exit(12, 300, new Collider());
        check(Errands.For(a).Radius == 2, "a disabled trigger: 2 m");

        // Own exit beats everything else.
        var own = Exit(13, 400, Box(400, 5, 5));
        a.SoloExtractRequested = true;
        a.SoloExtractTarget = own;
        s.Camp.Slot = patrol;
        a.Objective.Location = patrol;
        errand = Errands.For(a);
        check(errand.Kind == ErrandKind.Extract && errand.Point.x == 400 && errand.Weight == .8f && errand.Alone,
            $"an own exit before the slot he stands in, alone while others live: {errand}");
        a.SoloExtractIsEmergency = true;
        check(Errands.For(a).Weight == 1f, "an emergency weighs full");
        s.Members[1].Player.HealthController.IsAlive = false;
        check(!Errands.For(a).Alone, "nobody else lives: he leaves nobody");
        s.Members[1].Player.HealthController.IsAlive = true;
        a.SoloExtractRequested = false;
        a.SoloExtractTarget = null;
        s.Camp.Slot = null;

        // Made-up places: the last goal of his own, else the squad's, else none.
        foreach (var name in new[] { "CombatCaller", "InkHold", "InkRejoin", "AvoidWait", "AvoidExit" })
        {
            var virtualGoal = Point(90, WaypointCategory.Synthetic, 999, 1, name);
            a.Errand.Goal = null;
            a.Objective.Location = virtualGoal;
            s.Objective.Location = anchor;
            errand = Errands.For(a);
            check(Short(errand) == (ErrandKind.Travel, 5, .2f) && errand.Point.x == 0, $"{name} without a last goal: the squad's: {errand}");
            s.Objective.Location = Point(91, WaypointCategory.Synthetic, 998, 1, "CombatCaller");
            check(Errands.For(a).Kind == ErrandKind.None, $"{name}: a mate's place never reaches INK");
            a.Objective.Location = box;
            a.Objective.Status = ObjectiveStatus.Looting;
            Errands.Push(a);
            a.Objective.Location = virtualGoal;
            a.Objective.Status = ObjectiveStatus.None;
            errand = Errands.For(a);
            check(Short(errand) == (ErrandKind.Guard, 3, .5f) && errand.Point.x == 30, $"{name} keeps the last goal of his own: {errand}");
            s.CompletedPoiIds.Add(box.Id);
            s.Objective.Location = anchor;
            check(Errands.For(a).Point.x == 0, $"{name}: a completed goal no longer counts");
            s.CompletedPoiIds.Clear();
        }
        // A goal that was given up, and an exit that was only wished for, are not kept.
        a.Errand.Goal = null;
        a.Objective.Location = patrol;
        a.Objective.Status = ObjectiveStatus.Failed;
        Errands.Push(a);
        check(a.Errand.Goal == null, "a failed goal is not kept");
        a.Objective.Status = ObjectiveStatus.Moving;
        Errands.Push(a);
        a.Objective.Location = null;
        Errands.Push(a);
        check(a.Errand.Goal == null, "a dropped goal is not kept");
    }

    static void Pushing(Action<bool, string> check)
    {
        var (s, _, st, anchor) = Setup(1);
        var a = s.Members[0];
        Tick(st, s);
        check(InkBridge.Errands.Count == 1 && InkBridge.Errands[0] is { Bot: "p0", Kind: 1, Weight: .2f, Running: false },
            "the goal is pushed at the end of the tick");
        Tick(st, s);
        check(InkBridge.ErrandTries == 1, "the same errand is not pushed again");

        InkBridge.RefusesErrands = true;
        s.Objective.Location = Point(7, WaypointCategory.Quest, 300);
        Tick(st, s);
        Tick(st, s);
        check(InkBridge.ErrandTries == 3 && InkBridge.Errands.Count == 1, "a refused push is tried again at the next tick");
        InkBridge.RefusesErrands = false;
        Tick(st, s);
        Tick(st, s);
        check(InkBridge.ErrandTries == 4 && InkBridge.Errands.Last().Point.x == 300, "accepted once, then quiet");

        // At the hand-back (the brain layer calls Push) the goal that counts now goes out at once.
        a.Objective.Location = anchor;
        Errands.Push(a);
        check(InkBridge.Errands.Last().Point.x == 0, "pushed outside the tick as well");

        InkBridge.TakesErrands = false;
        a.Objective.Location = Point(8, WaypointCategory.Quest, 500);
        var tries = InkBridge.ErrandTries;
        Errands.Push(a);
        check(InkBridge.ErrandTries == tries && a.Errand.Goal == anchor, "without INK's errands nothing is worked out or sent");
    }

    static void Freeze(Action<bool, string> check)
    {
        // The bot on its way to a crate, taken while a mate waits by it, or handed back while another mate stays held.
        foreach (var ended in new[] { false, true })
        {
            var (s, _, st, anchor) = Setup(3);
            var crate = Point(94, WaypointCategory.LooseLoot, 40);
            var bot = s.Members[1];
            bot.Objective.Location = crate;
            bot.Objective.SplinterParent = anchor;
            Hold(bot);
            Tick(st, s);
            check(s.Members[0].Objective.Location?.Name is "InkHold" or "InkRejoin", "a mate waits by the held bot");
            Release(bot);
            Tick(st, s);
            check(bot.Objective.Location == crate, "handed back, he keeps the crate he was walking to");

            Hold(bot);
            Hold(s.Members[2]);
            Tick(st, s);
            Release(bot);
            Tick(st, s);
            check(bot.Objective.Location?.Name is "InkHold" or "InkRejoin", "another mate still held: he holds by him");
            if (ended) s.CompletedPoiIds.Add(crate.Id);
            Release(s.Members[2]);
            Tick(st, s);
            check(ended ? bot.Objective.Location != crate : bot.Objective.Location == crate && bot.Objective.SplinterParent == anchor,
                ended ? "a crate taken meanwhile is not given back" : "the hold over, he goes back to his crate");
        }
        {
            // The squad's car: who waits in it stays while INK fights with a mate, who is still on the way holds by him.
            var (s, _, st, _) = Setup(3);
            var exit = Exit(98, 100);
            s.Objective.Location = exit;
            s.ExtractRequested = true;
            foreach (var member in s.Members)
                member.Objective.Location = exit;
            var waiting = s.Members[1];
            waiting.Objective.Status = ObjectiveStatus.Extracting;
            Hold(s.Members[0]);
            Tick(st, s);
            check(waiting.Objective.Location == exit && waiting.Objective.Status == ObjectiveStatus.Extracting,
                "in the exit: he stays though a mate is held");
            check(s.Members[2].Objective.Location?.Name is "InkHold" or "InkRejoin", "on the way: he holds by the held mate");
            s.ExtractRequested = false;
            Tick(st, s);
            check(waiting.Objective.Location?.Name is "InkHold" or "InkRejoin" && waiting.Objective.Status != ObjectiveStatus.Extracting,
                "the squad calls the exit off: he leaves it for his mate");
        }
        {
            // Leaving is told at once; the stop goes before whatever comes next, or INK would keep him in the exit.
            var (s, _, _, _) = Setup();
            var bot = s.Members[1];
            var exit = Exit(96, 200);
            bot.Objective.Location = exit;
            Errands.Push(bot);
            bot.LeavingAt = exit;
            Errands.Push(bot);
            check(InkBridge.Errands.Last() is { Kind: 3, Running: true }, "the running timer is told");
            bot.LeavingAt = null;
            bot.Objective.Location = Point(97, WaypointCategory.LooseLoot, 40);
            var before = InkBridge.Errands.Count;
            Errands.Push(bot);
            check(InkBridge.Errands.Count == before + 2 && InkBridge.Errands[before] is { Kind: 3, Running: false }
                && InkBridge.Errands[before + 1] is { Kind: 1, Running: false }, "the exit stops first, then the next goal");
        }
        {
            // The camp ends because INK took one out of it: his errand stays the post.
            var (s, _, st, _) = Setup();
            var bot = s.Members[1];
            var slot = Point(95, WaypointCategory.Synthetic, 60);
            bot.Objective.Location = slot;
            bot.Objective.Status = ObjectiveStatus.Finished;
            s.Camp.Slot = slot;
            Errands.Push(bot);
            Hold(bot);
            Tick(st, s);
            s.Camp.Slot = null;
            Tick(st, s);
            check(Short(Errands.For(bot)) == (ErrandKind.Guard, 8, .8f), $"held, a post stays a post: {Errands.For(bot)}");
            Release(bot);
            Errands.Push(bot);
            check(InkBridge.Errands.Last(e => e.Bot == "p1") is { Kind: 2, Radius: 8 }, "also at the hand-back");
        }
        {
            // The squad goal's time stands still only while INK holds everybody.
            var (s, _, st, _) = Setup();
            Hold(s.Members[0]);
            Tick(st, s);
            var start = s.Objective.StartTime;
            Tick(st, s);
            check(s.Objective.StartTime == start, "one free member: the squad goal's time runs");
            Hold(s.Members[1]);
            Tick(st, s);
            start = s.Objective.StartTime;
            Tick(st, s);
            Tick(st, s);
            check(s.Objective.StartTime == start + 1f, "everybody held: it stands still");
        }
        {
            var (s, wp, st, anchor) = Setup();
            var held = s.Members[1];
            var splinter = Point(94, WaypointCategory.LooseLoot, 40);
            held.Objective.Location = splinter;
            held.Objective.SplinterParent = anchor;
            wp.Claims.Add(splinter.Id);
            Hold(held);
            Tick(st, s);
            s.Objective.Location = Point(500, WaypointCategory.Quest, 800);
            Tick(st, s);
            check(held.Objective.Location == splinter && held.Objective.SplinterParent == anchor
                && held.Objective.Status == ObjectiveStatus.Moving && wp.Claims.Contains(splinter.Id),
                "a held bot keeps goal, status, claim and splinter parent through a new squad goal");
            held.Objective.Status = ObjectiveStatus.Looting;
            Tick(st, s);
            check(held.Objective.Location == splinter && held.Objective.Status == ObjectiveStatus.Looting, "loot in progress stays");
            Release(held);
            Tick(st, s);
            check(held.Objective.Location == splinter, "handed back, he goes on with it");
        }
        {
            var (s, wp, st, anchor) = Setup();
            var held = s.Members[1];
            var splinter = Point(94, WaypointCategory.LooseLoot, 40);
            held.Objective.Location = splinter;
            held.Objective.SplinterParent = anchor;
            Hold(held);
            Tick(st, s);
            s.CompletedPoiIds.Add(splinter.Id);
            Tick(st, s);
            check(held.Objective.Location == splinter, "ended while held: left alone until the hand-back");
            Release(held);
            Tick(st, s);
            check(held.Objective.Location != splinter && Log.Messages.Any(m => m.Contains("ended while he was held")),
                "a goal that ended meanwhile is dropped at the hand-back");
        }
        {
            var (s, wp, st, anchor) = Setup();
            var held = s.Members[1];
            Hold(held);
            held.Objective.Status = ObjectiveStatus.Finished;
            s.Members[0].Objective.Status = ObjectiveStatus.Finished;
            s.Members[0].Position = anchor.Position;
            Tick(st, s);
            check(s.Objective.Location == anchor, "a held member is not finished: the squad goal waits for him");
        }
        {
            var (s, wp, st, anchor) = Setup();
            var held = s.Members[1];
            var exit = Exit(60, 900);
            wp.Exfil = exit;
            Hold(held);
            s.ExtractRequested = true;
            s.Objective.Location = exit;
            Tick(st, s);
            check(held.Objective.Location == exit && held.Objective.Status == ObjectiveStatus.None
                && InkBridge.Errands.Last(e => e.Bot == "p1") is { Kind: 3, Alone: false },
                "the squad wants out: a held member gets the exit");
        }
        {
            var (s, wp, st, anchor) = Setup();
            var held = s.Members[1];
            var exit = Exit(61, 900);
            wp.Exfil = exit;
            Hold(held);
            Tick(st, s);
            held.SoloExtractRequested = true;
            held.SoloExtractIsEmergency = true;
            Tick(st, s);
            check(held.Objective.Location == exit && InkBridge.Errands.Last(e => e.Bot == "p1") is { Kind: 3, Weight: 1f, Alone: true },
                "an emergency that begins while he is held still sends him to the exit");
            held.SoloExtractRequested = false;
            held.SoloExtractIsEmergency = false;
            held.SoloExtractTarget = null;
            Tick(st, s);
            check(held.Objective.Location == exit, "an emergency that ends while he is held changes no goal");
        }
        {
            var (s, _, st, anchor) = Setup();
            var held = s.Members[1];
            Hold(held);
            s.CombatCallerMemberIdx = 1;
            held.Bot.Memory.HaveEnemy = true;
            held.SoloExtractRequested = true;
            held.SoloExtractIsEmergency = true;
            var wp2 = new WaypointSystem { Exfil = Exit(62, 900) };
            var strategy = new GotoObjectiveStrategy(wp2);
            Tick(strategy, s);
            check(held.Objective.Location == wp2.Exfil, "the caller INK holds still gets his own exit");
        }
    }

    static void RichWaits(Action<bool, string> check)
    {
        (Squad s, WaypointSystem wp, GotoObjectiveStrategy st, Agent rich, Agent mate, Agent other, Waypoint exit) Rich()
        {
            var (s, wp, st, _) = Setup(3);
            var exit = Exit(70, 900);
            wp.Exfil = exit;
            var rich = s.Members[1];
            rich.SoloExtractRequested = true;
            rich.SoloExtractReason = "full";
            return (s, wp, st, rich, s.Members[0], s.Members[2], exit);
        }
        {
            var (s, _, st, rich, mate, _, exit) = Rich();
            Tick(st, s);
            check(rich.Objective.Location == exit, "nobody held: he goes as before");
        }
        {
            var (s, _, st, rich, mate, other, exit) = Rich();
            rich.SoloExtractIsEmergency = true;
            Hold(mate);
            Tick(st, s);
            check(rich.Objective.Location == exit, "an emergency goes at once");
        }
        {
            var (s, _, st, rich, mate, other, exit) = Rich();
            Hold(mate);
            Tick(st, s);
            check(rich.Objective.Location?.Name is "InkHold" or "InkRejoin" && rich.SoloExtractRequested && rich.SoloExtractTarget == exit,
                "he helps a held mate first; wish and target stay");
            check(InkBridge.Errands.Last(e => e.Bot == "p1") is { Kind: 3, Alone: true }, "his errand is the exit all the time");
            var finished = 0;
            check(st.UpdateFinished(s, out finished) && finished == 0, "waiting, he is not finished");
            // A second mate is taken, the first handed back: still held.
            Hold(other);
            Release(mate);
            Tick(st, s);
            check(rich.Objective.Location?.Name is "InkHold" or "InkRejoin", "another held mate keeps him");
            Release(other);
            Tick(st, s);
            check(rich.Objective.Location == exit && rich.Objective.Status == ObjectiveStatus.None && rich.InkHoldWaypoint == null
                && rich.Guard.CoverPoint == null, "nobody held: off he goes, the hold goal cleared");
        }
        {
            var (s, _, st, rich, mate, _, exit) = Rich();
            Tick(st, s);
            rich.Objective.Status = ObjectiveStatus.Extracting;
            Hold(mate);
            Tick(st, s);
            check(rich.Objective.Location == exit && rich.Objective.Status == ObjectiveStatus.Extracting, "in the exit he stays");
        }
    }

    static void Leader(Action<bool, string> check)
    {
        (Squad s, WaypointSystem wp, GotoObjectiveStrategy st, Waypoint anchor) Leaving(int size)
        {
            var f = Setup(size);
            f.wp.Exfil = Exit(80, 900);
            f.s.Members[0].SoloExtractRequested = true;
            return f;
        }
        {
            var (s, _, st, anchor) = Leaving(2);
            Tick(st, s);
            check(s.Leader == s.Members[1] && s.Members[1].IsLeader && !s.Members[0].IsLeader, "the one who stays leads");
            check(s.Objective.Location == anchor, "no new squad goal because the lead changed");
            s.Members[0].SoloExtractRequested = false;
            Tick(st, s);
            check(s.Leader == s.Members[1], "the lead doesn't go back");
        }
        {
            var (s, _, st, _) = Leaving(3);
            Tick(st, s);
            check(s.Leader == s.Members[2], "the last one without an exit of his own");
            // The new leader dies on the way; the pick skips the one leaving and the dead.
            s.Members[2].Player.HealthController.IsAlive = false;
            check(SquadLead.Next(s) == s.Members[1], "a dead or leaving member never leads");
        }
        {
            var (s, _, st, _) = Leaving(1);
            Tick(st, s);
            check(s.Leader == s.Members[0], "alone: nothing changes");
        }
        {
            var (s, _, st, _) = Leaving(2);
            s.Members[1].SoloExtractRequested = true;
            Tick(st, s);
            check(s.Leader == s.Members[0], "everybody leaves: nothing changes");
        }
    }
}
