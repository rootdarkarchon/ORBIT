using System.Reflection;
using BepInEx.Bootstrap;
using INK.Api;
using Orbit;
using Orbit.Entities;
using Orbit.Helpers;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Sain;
using Orbit.Systems;
using UnityEngine;
using UnityEngine.AI;

var checks = 0;
void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }

// Statics of the real bridge, so each case resolves INK anew.
void ResetBridge(bool ink)
{
    foreach (var field in typeof(InkBridge).GetFields(BindingFlags.Static | BindingFlags.NonPublic))
        if (!field.IsLiteral && !field.IsInitOnly) field.SetValue(null, field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null);
    Chainloader.PluginInfos.Clear();
    if (ink) Chainloader.PluginInfos["com.rootdarkarchon.ink"] = new PluginInfo { Instance = new InkTelemetryMarker() };
    InkTelemetry.Stride = 6;
    InkTelemetry.Areas.Clear();
    InkTelemetry.Personalities.Clear();
    Log.Always_.Clear();
}

// ---- Binding by presence.
ResetBridge(ink: false);
Check(InkBridge.AvoidAreaStride == 0 && InkBridge.CopyAvoidAreas("a", new float[5]) == 0 && Log.Always_.Count == 0,
    "without INK there are no areas and no log line");
ResetBridge(ink: true);
Check(InkBridge.AvoidAreaStride == 6, "INK with the members is read");
ResetBridge(ink: true);
Check(InkBridge.Loaded, "INK resolved");
Log.Always_.Clear();
foreach (var field in new[] { "_copyAvoidAreas", "_avoidAreaStride" })
    typeof(InkBridge).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, field == "_avoidAreaStride" ? 0 : null);
typeof(InkBridge).GetMethod("BindAvoidAreas", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [typeof(OldInkTelemetry)]);
Check(InkBridge.AvoidAreaStride == 0 && InkBridge.CopyAvoidAreas("a", new float[5]) == 0 && InkBridge.Loaded,
    "an INK without the members keeps the rest of the bridge");
Check(Log.Always_.Count == 1, "and says so once");
ResetBridge(ink: true);
InkTelemetry.Stride = 3;
Check(InkBridge.AvoidAreaStride == 0 && Log.Always_.Count == 2, "a stride too short to hold an area is as good as none");

// ---- Errands: INK's write API, bound on its own.
ResetBridge(ink: false);
Check(!InkBridge.TakesErrands && !InkBridge.TryPushErrand("a", 1, default, 2, .5f, false, false) && Log.Always_.Count == 0,
    "without INK nothing takes an errand, without a log line");
ResetBridge(ink: true);
InkErrands.Pushed.Clear();
Check(InkBridge.TakesErrands && InkBridge.TryPushErrand("bot0", 3, new(1, 2, 3), 4, .8f, false, true), "INK takes the errand");
Check(InkErrands.Pushed.Single() == ("bot0", InkErrandKind.Extract, 1f, 2f, 3f, 4f, .8f, false, true), "as INK's own kind, unchanged");
InkErrands.Accept = false;
Check(!InkBridge.TryPushErrand("bot0", 0, default, 0, 0, false, false), "a refusal is passed on");
InkErrands.Accept = true;
ResetBridge(ink: true);
Check(InkBridge.Loaded, "INK resolved");
Log.Always_.Clear();
typeof(InkBridge).GetField("_pushErrand", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
typeof(InkBridge).GetMethod("BindErrands", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [typeof(string).Assembly]);
Check(!InkBridge.TakesErrands && InkBridge.Loaded && InkBridge.AvoidAreaStride == 6 && Log.Always_.Count == 1,
    "an INK without errands keeps the rest of the bridge and says so once");

// ---- Buddies: read from the snapshot, bound on their own.
ResetBridge(ink: false);
Check(InkBridge.BuddyProfileId("a") == null && Log.Always_.Count == 0, "without INK nobody has a buddy, without a log line");
ResetBridge(ink: true);
InkTelemetry.Personalities["bot0"] = "Normal";
InkTelemetry.Buddies["bot0"] = "bot1";
Check(InkBridge.BuddyProfileId("bot0") == "bot1" && InkBridge.BuddyProfileId("unknown") == null, "the buddy INK names");
InkTelemetry.Buddies.Clear();
Check(InkBridge.BuddyProfileId("bot0") == null, "and none when it names none");
Log.Always_.Clear();
typeof(InkBridge).GetField("_buddyOf", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
typeof(InkBridge).GetMethod("BindBuddies", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [null, typeof(OldBotSnapshot)]);
Check(InkBridge.BuddyProfileId("bot0") == null && InkBridge.Loaded && InkBridge.TakesErrands && Log.Always_.Count == 1,
    "an INK without buddies keeps the rest of the bridge and says so once");

// ---- The squad's areas.
(Squad squad, Agent leader, Agent mate) Pair()
{
    var squad = new Squad();
    for (var i = 0; i < 2; i++) squad.Members.Add(new Agent { Id = i, Squad = squad, Bot = new Bot { ProfileId = "bot" + i, Position = new(150, 0, 150) }, Position = new(150, 0, 150) });
    return (squad, squad.Members[0], squad.Members[1]);
}
ResetBridge(ink: true);
InkTelemetry.Stride = 7;
{
    var (squad, leader, mate) = Pair();
    Time.frameCount++;
    InkTelemetry.Areas["bot0"] = [0, 0, 0, 30, 3, 6, 99, 100, 0, 0, 10, 3, 6, 99];
    Check(AvoidAreas.Holds(squad, new(10, 0, 0)) && AvoidAreas.Holds(squad, new(105, 0, 0)), "both areas hold, extra floats skipped");
    Check(AvoidAreas.Holds(squad, new(30, 0, 0)) && !AvoidAreas.Holds(squad, new(30.1f, 0, 0)), "the radius is the edge");
    Check(AvoidAreas.Holds(squad, new(0, -3, 0)) && !AvoidAreas.Holds(squad, new(0, 3.1f, 0)), "a storey above is not held");
    var revision = squad.Avoid.Revision;
    Time.frameCount++;
    InkTelemetry.Areas["bot0"] = [100, 0, 0, 10, 3, 6, 1, 0, 0, 0, 30, 3, 6, 1];
    Check(AvoidAreas.Any(squad) && squad.Avoid.Revision == revision, "the same areas in another order are the same set");
    Time.frameCount++;
    InkTelemetry.Areas["bot0"] = [0, 0, 0, 30, 3, 6, 1];
    Check(AvoidAreas.Any(squad) && squad.Avoid.Revision == revision + 1 && !AvoidAreas.Holds(squad, new(105, 0, 0)), "a set that shrank changes");
    Time.frameCount++;
    InkTelemetry.Areas.Clear();
    InkTelemetry.Areas["bot1"] = [200, 0, 0, 30, 3, 6, 0];
    Check(AvoidAreas.Holds(squad, new(200, 0, 0)), "a mate's area holds for the squad");
    mate.Bot.IsDead = true;
    Time.frameCount++;
    Check(!AvoidAreas.Holds(squad, new(200, 0, 0)), "a dead mate's does not");
    InkTelemetry.Areas.Clear();
    Time.frameCount++;
    Check(!AvoidAreas.Any(squad), "a bot INK does not know has none");
}

// ---- The owner's table: (free only farther away, nothing free).
const AvoidDecision Go = AvoidDecision.GoFarther, Wait = AvoidDecision.Wait, Walk = AvoidDecision.WalkThrough;
var names = new[] { "Timmy", "Rat", "Normal", "Chad", "GigaChad" };
var table = new (AvoidedGoalKind Kind, (AvoidDecision, AvoidDecision)[] Cells)[]
{
    (AvoidedGoalKind.Task, [(Wait, Wait), (Wait, Wait), (Go, Wait), (Walk, Walk), (Walk, Walk)]),
    (AvoidedGoalKind.Valuable, [(Wait, Wait), (Wait, Wait), (Go, Wait), (Walk, Walk), (Walk, Walk)]),
    (AvoidedGoalKind.Ordinary, [(Go, Wait), (Go, Wait), (Go, Wait), (Go, Walk), (Walk, Walk)]),
};
foreach (var (kind, cells) in table)
    for (var i = 0; i < names.Length; i++)
    {
        var leader = SainPersonality.MapBrainToArchetype(names[i]);
        Check(AvoidChoice.Of(leader, kind, true) == cells[i].Item1 && AvoidChoice.Of(leader, kind, false) == cells[i].Item2,
            $"{names[i]} / {kind}");
    }

// ---- Choosing, through the real dispatcher.
// The squad stands in cell (1,1). Behind the place: goal 1 at x=250, inside a 30 m area.
(WaypointSystem wp, Squad squad, Waypoint behind) Search(string personality, WaypointCategory category = WaypointCategory.ContainerLoot, bool roams = true)
{
    ResetBridge(ink: true);
    var (squad, _, _) = Pair();
    InkTelemetry.Personalities["bot0"] = personality;
    InkTelemetry.Areas["bot1"] = [250, 0, 150, 30, 3, 6];
    var wp = new WaypointSystem { Roams = roams };
    return (wp, squad, wp.Add(1, 250, 150, category));
}
Waypoint Run(WaypointSystem wp, Squad squad)
{
    for (var i = 0; i < 100; i++)
    {
        Time.frameCount++;
        var result = wp.RequestNear(squad, squad.Leader.Position, null);
        if (!wp.DispatchPending(squad)) return result;
    }
    throw new Exception("search did not finish");
}
foreach (var name in names)
{
    var (wp, squad, behind) = Search(name);
    var near = wp.Add(2, 150, 150);
    wp.Add(3, 450, 450);
    Check(Run(wp, squad) == near && !AvoidAreas.Waiting(squad) && AvoidAreas.Refuses(squad, behind), $"{name}: a free goal nearby is taken, nothing is asked");
}
foreach (var (kind, cells) in table)
    for (var i = 0; i < names.Length; i++)
        foreach (var free in new[] { true, false })
        {
            var category = kind == AvoidedGoalKind.Task ? WaypointCategory.Quest
                : kind == AvoidedGoalKind.Valuable ? WaypointCategory.Corpse : WaypointCategory.ContainerLoot;
            var (wp, squad, behind) = Search(names[i], category);
            var far = free ? wp.Add(3, 450, 450) : null;
            var result = Run(wp, squad);
            var expected = free ? cells[i].Item1 : cells[i].Item2;
            var label = $"{names[i]} / {kind} / {(free ? "free farther" : "nothing")}";
            squad.Members[0].Objective.Location = result;
            var effect = AvoidAreas.Effect(squad.Members[0]);
            if (expected == Go) Check(result == far && effect == "GoesFarther", label + " goes farther");
            else if (expected == Walk) Check(result == behind && effect == "WalksThrough" && !AvoidAreas.Refuses(squad, behind), label + " walks through");
            else Check(result == null && AvoidAreas.Waiting(squad) && effect == "Waits", label + " waits");
        }
{
    var (wp, squad, behind) = Search("Normal", roams: false);
    var outward = wp.Add(4, 350, 150);
    Check(Run(wp, squad) == outward && squad.ConsecutiveDispatchFailures == 0, "a squad that keeps to its corner looks outward at once");
}
{
    var (wp, squad, behind) = Search("Normal", roams: false);
    wp.Add(4, 550, 150);
    Check(Run(wp, squad) == null && AvoidAreas.Waiting(squad), "but not beyond three cells");
}
{
    var (wp, squad, behind) = Search("GigaChad");
    Check(Run(wp, squad) == behind, "walks through");
    InkTelemetry.Areas["bot0"] = [800, 0, 800, 30, 3, 6];
    Time.frameCount++;
    Check(AvoidAreas.Refuses(squad, behind), "a new area asks again");
}
{
    var (wp, squad, behind) = Search("Chad");
    behind.IsAirdrop = true;
    wp.Add(3, 450, 450);
    Check(Run(wp, squad) == behind, "an airdrop is something valuable");
}
{
    var (wp, squad, behind) = Search("Chad");
    squad.MainObjectives.Add(new MainObjective { Type = MainObjectiveType.LootValue, CellCoords = new(2, 1), LootValueEnteredAt = 1 });
    wp.Add(3, 450, 450);
    Check(Run(wp, squad) == behind, "so is a crate of the started loot area");
}
{
    var (wp, squad, behind) = Search("Normal");
    squad.CompletedPoiIds.Add(behind.Id);
    Check(Run(wp, squad) == null && !AvoidAreas.Waiting(squad), "a goal left out for another reason is not waited for");
}
{
    ServerConfig.Personalities.Enabled = false;
    var (wp, squad, behind) = Search("GigaChad");
    Check(Run(wp, squad) == null && AvoidAreas.Waiting(squad), "personalities off: Average");
    ServerConfig.Personalities.Enabled = true;
}
{
    var (wp, squad, behind) = Search("Somebody");
    Check(Run(wp, squad) == null && AvoidAreas.Waiting(squad), "an unknown name is Average");
}
{
    var (wp, squad, behind) = Search("Normal");
    wp.Sweep = new MainObjective { Type = MainObjectiveType.LootValue, CellCoords = new(2, 1), LootValueEnteredAt = 1 };
    var near = wp.Add(2, 150, 150);
    Check(Run(wp, squad) == near && squad.Avoid.SweepLeftGoalId == near.Id, "a sweep with only avoided goals left is left for this choice");
}
{
    var (wp, squad, behind) = Search("Normal");
    var near = wp.Add(2, 150, 150);
    InkTelemetry.Areas.Clear();
    Check(Run(wp, squad) == behind, "without areas the preferred neighbour is picked as before");
}

// ---- The squad's own kill is what is left.
foreach (var (personality, goes) in new[] { ("Normal", false), ("GigaChad", true) })
{
    ResetBridge(ink: true);
    var (squad, _, _) = Pair();
    InkTelemetry.Personalities["bot0"] = personality;
    InkTelemetry.Areas["bot0"] = [350, 0, 150, 30, 3, 6];
    var wp = new WaypointSystem { Roams = false };
    var body = wp.Add(5, 350, 150, WaypointCategory.Corpse);
    wp.CorpseOfSquad(body.Id, squad.Id);
    var picked = Run(wp, squad);
    if (goes) Check(picked == body, "a bold leader walks through to an own kill two cells away");
    else Check(picked == null && AvoidAreas.Waiting(squad) && squad.ConsecutiveDispatchFailures == 0,
        "an own kill two cells away, inside an area, is waited for, not starvation");
}
// ---- Nothing near, and only avoided goals farther away.
{
    ResetBridge(ink: true);
    var (squad, _, _) = Pair();
    InkTelemetry.Personalities["bot0"] = "Normal";
    InkTelemetry.Areas["bot0"] = [450, 0, 450, 30, 3, 6];
    var wp = new WaypointSystem();
    wp.Add(1, 450, 450);
    Check(Run(wp, squad) == null && AvoidAreas.Waiting(squad), "the far search met only an avoided goal: the squad waits for it");
}

// ---- The kill patrol offers no point in an area.
{
    ResetBridge(ink: true);
    var (squad, leader, _) = Pair();
    var main = new MainObjective { Type = MainObjectiveType.Kills, CellCoords = new(1, 1), Position = new(150, 0, 150), KillsRoamStartedAt = 1 };
    squad.MainObjectives.Add(main);
    var wp = new WaypointSystem();
    Waypoint Patrol()
    {
        for (var i = 0; i < 200; i++)
        {
            Time.frameCount++;
            var point = wp.FindKillPatrolForMember(leader, main, out var pending);
            if (!pending) return point;
        }
        throw new Exception("patrol did not finish");
    }
    Time.time += 10;
    InkTelemetry.Areas["bot0"] = [150, 0, 150, 60, 3, 6];
    NavMesh.PathTargets.Clear();
    Check(Patrol() == null && NavMesh.PathTargets.Count == 0, "deep inside an area no point is offered and no path asked");
    Time.time += 10;
    InkTelemetry.Areas["bot0"] = [170, 0, 150, 25, 3, 6];
    Time.frameCount++;
    var found = Patrol();
    Check(found != null && !AvoidAreas.Holds(squad, found.Position), "at its edge only points outside are offered");
}

// ---- The main approach pauses where the area holds every place it could travel to.
{
    ResetBridge(ink: true);
    var (squad, _, _) = Pair();
    var main = new MainObjective { Type = MainObjectiveType.LootValue, CellCoords = new(4, 4), Position = new(450, 0, 450) };
    var wp = new WaypointSystem();
    wp.Add(1, 450, 450);
    wp.Add(2, 410, 410, WaypointCategory.Quest);
    Time.frameCount++;
    Check(!wp.MainApproachAvoided(squad, main), "no area, no pause");
    InkTelemetry.Areas["bot0"] = [450, 0, 450, 30, 3, 6];
    Time.frameCount++;
    Check(wp.MainApproachAvoided(squad, main) && !wp.TryMainApproachDestination(squad, main, out _), "every place avoided pauses it");
    wp.Add(3, 405, 405);
    Check(!wp.MainApproachAvoided(squad, main) && wp.TryMainApproachDestination(squad, main, out var spot) && spot.x == 405, "one free place keeps it going");
}

// ---- A plan pauses for its step: five personalities, step inside or outside, a mission that leaves the map or not.
foreach (var name in names)
    foreach (var inside in new[] { true, false })
        foreach (var extraction in new[] { true, false })
        {
            ResetBridge(ink: true);
            var (squad, _, _) = Pair();
            InkTelemetry.Personalities["bot0"] = name;
            InkTelemetry.Areas["bot1"] = [250, 0, 150, 30, 3, 6];
            var step = new Vector3(inside ? 250 : 350, 0, 150);
            var bold = name is "Chad" or "GigaChad";
            bool Pauses()
            {
                Time.frameCount++;
                return WaypointSystem.PlanPausesForAreas(squad, step, extraction);
            }
            var row = $"{name}, step inside={inside}, extraction={extraction}";
            var pauses = inside && !extraction && !bold;
            Check(Pauses() == pauses && Pauses() == pauses && Pauses() == pauses, $"{row}: pause, and no flip while the areas stay");
            Time.frameCount++;
            Check(AvoidAreas.WalkingThrough(squad) == (inside && !extraction && bold), $"{row}: a bold leader's plan walks through");
            // A question asked elsewhere in the same tick changes nothing, and what a plan noted ends with it.
            WaypointSystem.SiteAvoided(squad, new(350, 0, 150));
            WaypointSystem.AvoidsPlace(squad, step);
            Check(AvoidAreas.WalkingThrough(squad) == (inside && !extraction && bold), $"{row}: asking about a place changes nothing");
            squad.Avoid.Tick += 2;
            Check(!AvoidAreas.WalkingThrough(squad), $"{row}: a plan that ended leaves no walk-through");
            Pauses();
            var waypoint = new Waypoint(7, WaypointCategory.Synthetic, "order", step, 1, new(), new(), null);
            Check(AvoidAreas.Refuses(squad, waypoint) == (inside && (extraction || !bold)), $"{row}: the plan's own places are refused to others only");
            InkTelemetry.Areas.Clear();
            Check(!Pauses() && !AvoidAreas.WalkingThrough(squad), $"{row}: the area ends, the plan resumes");
        }

// ---- Plans and the walks they give orders for.
foreach (var name in new[] { "Average", "Chad" })
{
    ResetBridge(ink: true);
    var (squad, leader, mate) = Pair();
    InkTelemetry.Personalities["bot0"] = name;
    InkTelemetry.Areas["bot1"] = [250, 0, 150, 30, 3, 6];
    var bold = name == "Chad";
    Vector3 outside = new(350, 0, 150);
    Time.frameCount++;
    Check(!WaypointSystem.PlanPausesForAreas(squad, outside), $"{name}: a step outside runs");
    squad.Avoid.OrdersBlocked = squad.Avoid.Revision;
    Check(WaypointSystem.PlanPausesForAreas(squad, outside) == !bold && AvoidAreas.WalkingThrough(squad) == bold,
        $"{name}: an order with no way round pauses the plan by the table");
    squad.Avoid.OrdersBlocked = -1;
    squad.Avoid.Tick += 2;
    mate.Position = new(250, 0, 150);
    mate.Avoid.LeaveFirst = squad.Avoid.Revision;
    Time.frameCount++;
    Check(WaypointSystem.PlanPausesForAreas(squad, outside), $"{name}: a plan stands still while a bot walks out first");
    // Without a way out it stays in cover: only a step that needs it waits.
    (mate.Avoid.StayRevision, mate.Avoid.Stay) = (squad.Avoid.Revision, StayPhase.Stands);
    Check(!WaypointSystem.PlanPausesForAreas(squad, outside, actor: leader), $"{name}: a bot in cover holds nobody else up");
    Check(WaypointSystem.PlanPausesForAreas(squad, outside, actor: mate), $"{name}: the step it carries out waits for it");
    Check(WaypointSystem.PlanPausesForAreas(squad, outside, everybody: true), $"{name}: so does a step that needs everybody");
    mate.Avoid.Stay = StayPhase.WalkingOut;
    Check(WaypointSystem.PlanPausesForAreas(squad, outside, actor: leader), $"{name}: a new walk out is waited for");
    mate.Objective.Location = new Waypoint(9, WaypointCategory.Exfil, "exit", outside, 1, new(), new(), null);
    Check(!WaypointSystem.PlanPausesForAreas(squad, outside), $"{name}: a bot on its way off the map is not held back");
}

// ---- A side no try got past is closed: its goals are judged by their way before the offer.
foreach (var (noted, closed, leaderInside) in new[] { (false, false, false), (true, false, false), (true, true, false), (true, true, true) })
{
    var (wp, squad, _) = Search("Average");
    var shadow = wp.Add(4, 290, 150);
    Time.frameCount++;
    Check(AvoidAreas.Any(squad) && !AvoidAreas.Refuses(squad, shadow), "a goal past the area lies outside it");
    if (noted) AvoidAreas.NoteNoWayRound(squad, 999, closed);
    if (leaderInside) squad.Leader.Bot.Position = new(240, 0, 150);
    var picked = Run(wp, squad);
    var judged = closed && !leaderInside;
    Check(judged ? picked == null && AvoidAreas.Refuses(squad, shadow) : picked == shadow && !AvoidAreas.Refuses(squad, shadow),
        $"refused={noted} closed={closed} leader inside={leaderInside}: the way is judged beforehand only for a closed side, from outside");
}

// ---- Camps and ambushes ask one question, and the answer holds while the set of areas stays.
foreach (var name in names)
{
    ResetBridge(ink: true);
    var (squad, _, _) = Pair();
    InkTelemetry.Personalities["bot0"] = name;
    InkTelemetry.Areas["bot1"] = [250, 0, 150, 30, 3, 6];
    var bold = name is "Chad" or "GigaChad";
    Vector3 inside = new(250, 0, 150), outside = new(350, 0, 150);
    bool Avoided(Vector3 site) { Time.frameCount++; return WaypointSystem.SiteAvoided(squad, site); }
    Check(Avoided(inside) == !bold && Avoided(inside) == !bold && !Avoided(outside), $"{name}: a site inside is not offered");
    AvoidAreas.NoteNoWaySite(squad, outside);
    Check(Avoided(outside) && Avoided(outside), $"{name}: a site no walk got to stays out");
    InkTelemetry.Areas["bot1"] = [250, 0, 150, 31, 3, 6];
    Check(!Avoided(outside), $"{name}: a new set asks again");
    InkTelemetry.Areas.Clear();
    Check(!Avoided(inside), $"{name}: without areas every site is offered");
}

Console.WriteLine($"PASS {checks} avoided area checks (real bridge, squad areas, table and dispatcher)");

// The harness assembly stands in for INK's: the bridge looks its API type up in the plugin's assembly.
class InkTelemetryMarker { }
