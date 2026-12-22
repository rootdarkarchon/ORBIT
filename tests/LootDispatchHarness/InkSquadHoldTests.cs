using System;
using System.Linq;
using Orbit;
using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using Orbit.Tasks.Strategies;
using UnityEngine;

/// <summary>
/// Raid 128 squad split: INK hands squad members back one at a time, and the released member walked a stored
/// per-member splinter while its squadmate was still INK-held. Runs the real UpdateAgents.
/// </summary>
static class InkSquadHoldTests
{
    static Waypoint Point(int id,WaypointCategory category,float x)=>new(id,category,"fixture",new(x,0,0),25,new(),new(),category==WaypointCategory.LooseLoot?new MonoBehaviour():null);
    static bool Same(Vector3 a,Vector3 b)=>(a-b).sqrMagnitude<.01f;

    static (Squad s,WaypointSystem wp,GotoObjectiveStrategy st,Waypoint anchor,Waypoint splinter) Setup(float mateDistance)
    {
        Time.time=400;Log.Messages.Clear();InkBridge.Controlled.Clear();
        var oldAnchor=Point(982,WaypointCategory.Synthetic,500);
        var anchor=Point(1416,WaypointCategory.Synthetic,0);
        var splinter=Point(94,WaypointCategory.LooseLoot,mateDistance+300);
        var s=new Squad();s.Objective.Location=anchor;s.Objective.Status=SquadObjectiveState.Active;
        s.Objective.StartTime=Time.time;s.Objective.Duration=500;s.MainObjectives.Clear();
        for(int i=0;i<2;i++)
        {
            var a=new Agent{Id=i,Squad=s,IsDormant=false};
            a.Bot.ProfileId="p"+i;a.Player.HealthController.IsAlive=true;
            s.Members.Add(a);
        }
        // Member 0 is INK-held at the anchor; member 1 was just released with a stored splinter of an old anchor.
        var held=s.Members[0];held.IsActive=false;held.Position=new(0,0,0);
        held.Objective.Location=anchor;held.Objective.Status=ObjectiveStatus.Moving;
        InkBridge.Controlled.Add(held.Bot.ProfileId);
        var released=s.Members[1];released.Position=new(mateDistance,0,0);
        released.Objective.Location=splinter;released.Objective.SplinterParent=oldAnchor;
        released.Objective.Status=ObjectiveStatus.Moving;
        var wp=new WaypointSystem();
        return(s,wp,new GotoObjectiveStrategy(wp),anchor,splinter);
    }

    internal static void Run(Action<bool,string> check)
    {
        {
            var(s,wp,st,anchor,splinter)=Setup(318);var released=s.Members[1];
            st.Tick(s);
            var rejoin=released.Objective.Location;
            check(rejoin!=splinter && rejoin?.Name=="InkRejoin","far released member rejoins the INK-held squadmate instead of its stored splinter");
            check(Same(rejoin.Position,s.Members[0].Position) && released.Objective.SplinterParent==null && released.Objective.Status==ObjectiveStatus.None,"rejoin targets the held mate and re-arms the move order");
            check(Log.Messages.Count(x=>x.Contains("INK squad hold: rejoining"))==1,"rejoin decision logged once");
            Time.time+=.5f;st.Tick(s);
            check(released.Objective.Location==rejoin && Log.Messages.Count(x=>x.Contains("INK squad hold"))==1,"unchanged hold is neither replaced nor logged again");
            s.Members[0].Position=new(30,0,0);Time.time+=.5f;st.Tick(s);
            check(released.Objective.Location!=rejoin && Same(released.Objective.Location.Position,s.Members[0].Position),"rejoin follows a held mate that moved more than 10 m");
            released.Position=new(45,0,0);released.Objective.Status=ObjectiveStatus.Moving;Time.time+=.5f;st.Tick(s);
            var hold=released.Objective.Location;
            check(hold.Name=="InkHold" && Same(hold.Position,released.Position),"inside 20 m the member holds where it stands");
            check(Log.Messages.Count(x=>x.Contains("INK squad hold: holding near"))==1,"hold decision logged once");
            s.Members[0].Position=new(10,0,0);Time.time+=.5f;st.Tick(s);
            check(released.Objective.Location==hold,"a held mate moving inside 40 m does not restart the rejoin");
            check(s.Objective.Location==anchor && wp.Requests==0,"the shared squad objective is untouched while holding");

            // Hand-back of the last INK-held member: the made-up goals go, a goal of one's own stays.
            var own=Point(77,WaypointCategory.LooseLoot,200);s.Members[0].Objective.Location=own;s.Members[0].Objective.SplinterParent=Point(5,WaypointCategory.Synthetic,600);
            s.Members[0].IsActive=true;InkBridge.Controlled.Clear();Time.time+=.5f;st.Tick(s);
            check(Log.Messages.Count(x=>x.Contains("INK squad hold ended"))==1 && !s.InkHoldActive,"hold end logged once and cleared");
            check(released.InkHoldWaypoint==null && released.Objective.Location!=hold && released.Objective.Location!=splinter,"released member leaves its hold for the squad objective");
            check(released.Objective.Location==anchor || released.Objective.SplinterParent==anchor,"the holder is dispatched from the current squad objective");
            check(s.Members[0].Objective.Location==own,"the member handed back keeps its own goal");
            check(Log.Messages.Count(x=>x.Contains("INK squad hold resume: dropped"))==1,"the dropped hold is logged");
        }
        {
            // No INK-held member: a stored splinter across an anchor flip stays sticky (ORBIT's own rule).
            var(s,wp,st,anchor,splinter)=Setup(318);InkBridge.Controlled.Clear();s.Members[0].IsActive=true;
            st.Tick(s);
            check(s.Members[1].Objective.Location==splinter && !Log.Messages.Any(x=>x.Contains("INK squad hold")),"no hold without an INK-held squadmate");
        }
        {
            // A dead INK-registered mate does not hold the squad.
            var(s,wp,st,anchor,splinter)=Setup(318);s.Members[0].Player.HealthController.IsAlive=false;
            st.Tick(s);
            check(s.Members[1].Objective.Location==splinter,"dead INK-held mate does not hold the released member");
        }
        {
            // A member mid loot transfer finishes it before holding.
            var(s,wp,st,anchor,splinter)=Setup(318);s.Members[1].LootHandler=new(){LootTaskRunning=true};
            st.Tick(s);
            check(s.Members[1].Objective.Location==splinter && s.Members[1].InkHoldWaypoint==null,"in-flight loot is not interrupted by the hold");
        }
        InkBridge.Controlled.Clear();
        RunningGoal(check);
        CollectorInside(check);
        WalksOutFirst(check);
        Waiting(check);
        LaterWaits(check);
        RefusedSources(check);
        WalkOutRetries(check);
        NeverStranded(check);
        InkBridge.Controlled.Clear();InkBridge.Areas.Clear();
    }

    // Two released members travelling to the anchor at x=100; no INK-held mate, no area yet.
    static (Squad s,WaypointSystem wp,GotoObjectiveStrategy st,Waypoint anchor) Patrol()
    {
        var(s,wp,st,_,_)=Setup(0);InkBridge.Controlled.Clear();InkBridge.Areas.Clear();UnityEngine.AI.NavMesh.Reset();
        var anchor=Point(700,WaypointCategory.ContainerLoot,100);
        s.Objective.Location=anchor;
        foreach(var m in s.Members)
        {
            m.IsActive=true;m.Position=new(0,0,m.Id);
            m.Objective.Location=anchor;m.Objective.SplinterParent=null;m.Objective.Status=ObjectiveStatus.Moving;
        }
        return(s,wp,new GotoObjectiveStrategy(wp),anchor);
    }
    static void Tick(GotoObjectiveStrategy st,Squad s){Time.frameCount++;Time.time+=.5f;st.Tick(s);}
    static float[] Area(float x,float radius=30f)=>[x,0,0,radius,3];
    static bool Uncounted(Squad s)=>s.ConsecutiveDispatchFailures==0 && s.ConsecutiveFailedDispatches==0 && s.NextDispatchAttemptAt==0
        && s.CompletedPoiIds.Count==0 && s.Members.All(m=>m.AccessRejectedPoiIds.Contains(700,m.Position,Time.time)==false);

    // A bot collecting loot before it leaves the map stands inside and its walk is held back: it is not held to the spot.
    static void CollectorInside(Action<bool,string> check)
    {
        foreach(var solo in new[]{true,false})
        {
            var(s,wp,st,anchor)=Patrol();var item=Point(704,WaypointCategory.LooseLoot,3);var exit=Point(705,WaypointCategory.Exfil,200);
            wp.Next=item;wp.Exfil=exit;
            var a=s.Members[1];
            if(solo){a.SoloExtractRequested=true;a.SoloExtractReason="loot";}else{s.ExtractRequested=true;s.ExtractRequestedReason="loot";}
            check(Orbit.Tasks.LootExtractSweep.Begin(a,wp,!solo),"the collection starts");
            InkBridge.Areas["p1"]=Area(0);AvoidAreas.Any(s);
            a.Avoid.LeaveFirst=s.Avoid.Revision;
            Tick(st,s);
            check(a.LootExtractSweep==null,"the collection ends when the bot has to walk out");
            Tick(st,s);
            check(a.Objective.Location==exit,"and the bot heads off the map "+a.Objective.Location?.Name);
        }
    }

    // A bot that has to walk out first gets its goal back once it is out; INK taking it on the way changes nothing.
    static void WalksOutFirst(Action<bool,string> check)
    {
        foreach(var lone in new[]{true,false})
        foreach(var taken in new[]{false,true})
        {
            var row=$"lone={lone} taken={taken}: ";
            var(s,wp,st,anchor)=Patrol();if(lone)s.Members.RemoveAt(1);
            InkBridge.Areas["p0"]=Area(0);AvoidAreas.Any(s);
            foreach(var m in s.Members)m.Avoid.LeaveFirst=s.Avoid.Revision;
            for(var i=0;i<4;i++)Tick(st,s);
            var a=s.Members[0];
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidExit"),row+"walks out first");
            if(taken)
            {
                var old=a.Objective.Location;a.IsActive=false;InkBridge.Controlled.Add("p0");Tick(st,s);
                a.Position=new(-8,0,0);a.IsActive=true;InkBridge.Controlled.Clear();
                for(var i=0;i<4;i++)Tick(st,s);
                check(a.Objective.Location.Name=="AvoidExit" && a.Objective.Location!=old && a.Objective.Location.Position.x<-30f,
                    row+"after the hand-back judged anew from its place "+a.Objective.Location.Position.x);
            }
            Arrive(s);Tick(st,s);Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location==anchor) && s.Objective.Location==anchor && wp.Requests==0 && Uncounted(s),
                row+"and then walks to its goal, which was never refused: "+a.Objective.Location?.Name);
        }
    }

    static void RunningGoal(Action<bool,string> check)
    {
        {
            var(s,wp,st,anchor)=Patrol();var next=Point(701,WaypointCategory.ContainerLoot,-100);wp.Next=next;
            Tick(st,s);
            check(s.Objective.Location==anchor && wp.Requests==0,"without an area the running goal stands");
            InkBridge.Areas["p1"]=Area(100);Tick(st,s);
            check(wp.Requests==1 && s.Objective.Location==next,"an area appearing over the squad goal re-picks it");
            check(s.Members.All(m=>m.Objective.Location!=anchor),"nobody keeps walking to the avoided goal");
            Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location==next) && wp.Requests==1 && Uncounted(s),"the squad follows the new goal; nothing is counted");
        }
        {
            var(s,wp,st,anchor)=Patrol();InkBridge.Areas["p0"]=Area(300);
            var splinter=Point(702,WaypointCategory.LooseLoot,300);var looting=Point(703,WaypointCategory.LooseLoot,305);
            s.Members[0].Objective.Location=looting;s.Members[0].Objective.SplinterParent=anchor;s.Members[0].Objective.Status=ObjectiveStatus.Looting;
            s.Members[1].Objective.Location=splinter;s.Members[1].Objective.SplinterParent=anchor;
            Tick(st,s);
            check(s.Members[1].Objective.Location==anchor,"a member's own goal inside an area is dropped, also for a mate's area");
            check(s.Members[0].Objective.Location==looting,"a loot session in progress finishes");
            check(s.Objective.Location==anchor && wp.Requests==0 && Uncounted(s),"the squad goal outside stays");
        }
        {
            var(s,wp,st,anchor)=Patrol();var exit=Point(704,WaypointCategory.Exfil,100);
            s.Objective.Location=exit;s.ExtractRequested=true;wp.Exfil=exit;
            foreach(var m in s.Members)m.Objective.Location=exit;
            InkBridge.Areas["p0"]=Area(100);Tick(st,s);
            check(s.Objective.Location==exit && s.Members.All(m=>m.Objective.Location==exit) && wp.Requests==0,"an exit inside an area stays the goal");
        }
        {
            var(s,wp,st,anchor)=Patrol();InkBridge.Areas["p1"]=Area(100);s.Members[1].Bot.IsDead=true;
            Tick(st,s);
            check(s.Objective.Location==anchor && wp.Requests==0,"a dead mate's area no longer holds");
        }
        {
            // A full sweep left for a goal outside its cell (what was left in the cell is avoided).
            var(s,wp,st,anchor)=Patrol();
            s.MainObjectives.Add(new MainObjective{Type=MainObjectiveType.LootValue,FullLootSweep=true,CellCoords=new(8,3),
                LootValueEnteredAt=350});
            foreach(var m in s.Members){m.Objective.Location=null;m.Objective.Status=ObjectiveStatus.None;}
            s.Avoid.SweepLeftGoalId=anchor.Id;Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location==anchor),"every member takes the goal the sweep was left for");
        }
        {
            // A mate INK holds inside an area is not rejoined there.
            var(s,wp,st,anchor,splinter)=Setup(318);InkBridge.Areas.Clear();InkBridge.Areas["p1"]=Area(100);s.Members[0].Position=new(100,0,0);
            var released=s.Members[1];Time.frameCount++;st.Tick(s);
            check(released.Objective.Location.Name=="InkHold" && Same(released.Objective.Location.Position,released.Position),
                "the free member holds where it stands instead of walking into the avoided area");
        }
    }

    static (Squad s,WaypointSystem wp,GotoObjectiveStrategy st,Waypoint anchor) Waits(float areaX,float radius=30f)
    {
        var(s,wp,st,anchor)=Patrol();InkBridge.Areas["p0"]=Area(areaX,radius);
        s.Objective.Location=Point(705,WaypointCategory.ContainerLoot,areaX);
        foreach(var m in s.Members)m.Objective.Location=s.Objective.Location;
        wp.OnRequest=squad=>{AvoidAreas.Wait(squad);return null;};
        Tick(st,s);
        return(s,wp,st,anchor);
    }
    // Members arrive at whatever they were told to walk to.
    static void Arrive(Squad s,float step=float.MaxValue)
    {
        foreach(var m in s.Members)
        {
            var goal=m.Objective.Location;
            if(goal==null || !m.IsActive || m.Objective.Status==ObjectiveStatus.Finished)continue;
            var way=goal.Position-m.Position;
            if(way.magnitude<=step){m.Position=goal.Position;m.Objective.Status=ObjectiveStatus.Finished;}
            else m.Position+=way*(step/way.magnitude);
        }
    }

    static void LaterWaits(Action<bool,string> check)
    {
        {
            // The hold replaces the cover point of the goal given up.
            var(s,wp,st,anchor)=Waits(100);
            foreach(var m in s.Members)m.Guard.CoverPoint=new CoverPoint(new(100,0,0),Vector3.zero,CoverCategory.Hard,CoverLevel.Stay);
            Tick(st,s);
            check(s.Members.All(m=>m.Guard.CoverPoint is {} c && Same(c.Position,m.Objective.Location.Position)),
                "a waiting bot guards where it waits, not at the old goal's cover");
        }
        {
            var(s,wp,st,anchor)=Waits(100);Tick(st,s);
            var first=s.Members[0].Objective.Location;
            // The next wait, elsewhere and inside the new area.
            s.Members[0].Position=new(505,0,0);InkBridge.Areas["p1"]=Area(500);
            Tick(st,s);Tick(st,s);Tick(st,s);
            var hold=s.Members[0].Objective.Location;
            check(wp.Requests==2 && hold!=first && hold.Name=="AvoidExit" && hold.Position.x>=534.9f,"a second wait chooses its place anew and leads out");
            check(s.Members[1].Objective.Location.Name=="AvoidWait" && Same(s.Members[1].Objective.Location.Position,s.Members[1].Position),"the mate outside stands where it is");
        }
        {
            var(s,wp,st,anchor)=Waits(100);Tick(st,s);
            var held=s.Members[0];held.IsActive=false;InkBridge.Controlled.Add("p0");Tick(st,s);
            held.Position=new(-60,0,0);held.IsActive=true;InkBridge.Controlled.Clear();Tick(st,s);Tick(st,s);
            check(held.Objective.Location.Name=="AvoidWait" && Same(held.Objective.Location.Position,new(-60,0,0)),
                "handed back elsewhere, the bot waits there and does not walk back");
        }
    }

    static void RefusedSources(Action<bool,string> check)
    {
        foreach(var size in new[]{1,2})
        {
            // The body the squad shot lies in an area.
            var(s,wp,st,anchor)=Patrol();while(s.Members.Count>size)s.Members.RemoveAt(s.Members.Count-1);
            foreach(var m in s.Members){m.Player.HealthController.IsAlive=true;m.Objective.Status=ObjectiveStatus.Finished;}
            var body=new Waypoint(900,WaypointCategory.Corpse,"body",new(200,0,0),1,new(),new(),new MonoBehaviour());wp.AddCorpse(body);
            s.Members[0].OwnKillCorpseIds.Add(body.Id);InkBridge.Areas["p0"]=Area(200);
            for(var i=0;i<12;i++)Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location==anchor),$"{size}: nobody is sent to an own kill inside an area, and nobody stands without a goal");
            check(s.Members[0].OwnKillCorpseIds.Contains(body.Id),$"{size}: the kill stays to be looted");
            InkBridge.Areas.Clear();for(var i=0;i<6;i++)Tick(st,s);
            check(s.Members.Any(m=>m.Objective.Location==body),$"{size}: and is offered again when the area ends");
            if(size<2)continue;
            InkBridge.Areas["p0"]=Area(200);Tick(st,s);
            check(!s.CorpseEscort.Active && s.Members.All(m=>m.Objective.Location!=body),"an area over the body ends a running escort");
        }
        {
            var(s,wp,st,anchor)=Patrol();var point=Point(901,WaypointCategory.Synthetic,100);
            s.Objective.Location=point;foreach(var m in s.Members)m.Objective.Location=point;
            var next=Point(902,WaypointCategory.ContainerLoot,-100);wp.Next=next;
            InkBridge.Areas["p0"]=Area(100);Tick(st,s);
            check(s.Objective.Location==next && !s.RecentlyVisitedPoiCooldowns.ContainsKey(point.Id),
                "a refused patrol point is not marked as visited, so it can be asked about");
        }
        {
            var(s,wp,st,anchor)=Patrol();s.Members.RemoveAt(1);
            var body=new Waypoint(903,WaypointCategory.Corpse,"body",new(200,0,0),1,new(),new(),new MonoBehaviour());
            s.Objective.Location=body;s.PreInterruptObjectiveLocation=anchor;s.Members[0].Objective.Location=body;
            InkBridge.Areas["p0"]=Area(200);Tick(st,s);Tick(st,s);
            check(s.Objective.Location==anchor && s.PreInterruptObjectiveLocation==null && s.Members[0].Objective.Location==anchor && wp.Requests==0,
                "a dropped body gives the saved goal back, so the lone bot looks for bodies again");
        }
        {
            // A kill patrol in the middle of an area has no point to offer.
            var(s,wp,st,anchor)=Patrol();wp.KillRoam=true;
            s.MainObjectives.Add(new MainObjective{Type=MainObjectiveType.Kills,CellCoords=new(8,3),KillsRoamStartedAt=300,Position=new(-50,0,0)});
            foreach(var m in s.Members){m.Position=new(-50,0,m.Id);m.Objective.Location=null;m.Objective.Status=ObjectiveStatus.None;}
            InkBridge.Areas["p0"]=Area(-50);
            Tick(st,s);Tick(st,s);Tick(st,s);
            var out1=s.Members.Where(m=>m.Objective.Location?.Name=="AvoidExit").ToList();
            check(out1.Count>0 && s.Members.All(m=>m.Objective.Location!=null),"a roaming bot deep inside an area walks out");
            var way=out1[0].Objective.Location;Tick(st,s);
            check(out1[0].Objective.Location==way,"and keeps its way while it walks");
            Arrive(s);Tick(st,s);Tick(st,s);
            check(s.Members.All(m=>!AvoidAreas.Holds(s,m.Position)),"until it is outside");
        }
    }

    // Named bounds of the main test, in strategy ticks (one per frame).
    // One pick interval: the tick that drops a goal and the tick that picks the next.
    const int ExitWays=16; // eight bearings on two rings
    const int PickTicks=2;
    // Sixteen ways per bot and one path query per frame for all: with a tick per bot and way, the longest a bot may stand
    // inside without walking out while ways are still being tried.
    const int WaysPerBot=ExitWays+1; // and where the man would come from

    // In a phase of 60 ticks (30 s of test time): how often a bot may be given another goal, and how many path
    // queries the squad may make for each of its bots.
    const int GoalChangesPerPhase=20;
    const int PathQueriesPerBot=40;

    // Whatever areas come and go: no bot is without a goal or a wait for longer than one pick interval, and none
    // stands inside an area without walking out unless it has tried every way.
    static void NeverStranded(Action<bool,string> check)
    {
        var rng=new System.Random(6);
        var seen=new System.Collections.Generic.Dictionary<string,int>
            {["waited"]=0,["walked out"]=0,["stood inside when an area appeared"]=0,["overlapping areas"]=0,
             ["first way blocked"]=0,["two inside at once"]=0,["no way out"]=0,["roaming without a goal of its own"]=0,
             ["escort in a walk-through"]=0,["kill patrol in a walk-through"]=0,["roaming in a walk-through"]=0,["left first"]=0,["refused for its way"]=0};
        var mostChanges=0;var mostQueries=0;
        for(var run=0;run<600;run++)
        {
            var(s,wp,st,_)=Patrol();
            // Every third run a third member and a body of the squad's own to escort.
            var escorts=run%3==0;
            if(escorts)s.Members.Add(new Agent{Id=2,Squad=s,IsDormant=false,IsActive=true,Bot=new(){ProfileId="p2"},Position=new(0,0,2)});
            else if(run%4==0)s.Members.RemoveAt(1);
            foreach(var m in s.Members)m.Player.HealthController.IsAlive=true;
            Vector3 Somewhere(int reach)=>new(rng.Next(-reach,reach+1),0,rng.Next(-reach,reach+1));
            // Few goals close together, so that often all of them are avoided.
            var goals=Enumerable.Range(0,3).Select(i=>new Waypoint(1000+i,WaypointCategory.Quest,"goal"+i,Somewhere(60),16,new(),new(),null)).ToList();
            var bold=run%5==0 || run%5==1;
            if(escorts)
            {
                goals[0]=new Waypoint(1000+run*10,WaypointCategory.Corpse,"body",goals[0].Position,1,new(),new(),new MonoBehaviour());
                wp.AddCorpse(goals[0]);s.Members[0].OwnKillCorpseIds.Add(goals[0].Id);
            }
            var roams=run%2==0;
            var patrol=Point(1100,WaypointCategory.Synthetic,0);
            if(roams)
            {
                wp.KillRoam=true;
                s.MainObjectives.Add(new MainObjective{Type=MainObjectiveType.Kills,CellCoords=new(8,3),KillsRoamStartedAt=300,Position=new(0,0,0)});
                // As the real patrol: points around the bot that no area holds and with a free way, none deep inside.
                var point=0;
                wp.Patrol=a=>
                {
                    for(var tries=0;tries<8;tries++)
                    {
                        var turn=(point++)*Math.PI/4;
                        var at=a.Position+new Vector3((float)Math.Cos(turn)*30,0,(float)Math.Sin(turn)*30);
                        if(!AvoidAreas.Holds(s,at) && AvoidAreas.FreeWalk(s,a.Position,new[]{at}))return new Waypoint(2000000+point,WaypointCategory.Synthetic,"Patrol",at,1,new(),new(),null);
                    }
                    return null;
                };
            }
            s.Objective.Location=goals[0];foreach(var m in s.Members){m.Position=Somewhere(90);m.Objective.Location=goals[0];}
            wp.OnRequest=squad=>
            {
                var free=goals.Where(g=>!AvoidAreas.Refuses(squad,g) && g!=squad.Objective.Location).OrderBy(g=>(g.Position-squad.Leader.Position).sqrMagnitude).FirstOrDefault();
                if(free!=null)return free;
                if(bold){var through=goals[escorts?0:1];AvoidAreas.WalkThrough(squad,through);return through;}
                AvoidAreas.Wait(squad);return null;
            };
            var trace="";
            var noGoal=new int[3];var stalled=new int[3];var changes=new int[3];var last=new Waypoint[3];
            for(var phase=0;phase<4;phase++)
            {
                InkBridge.Areas.Clear();
                var count=rng.Next(0,3);
                var centre=default(Vector3);
                for(var a=0;a<count;a++)
                {
                    // The first often appears on a member; a second one overlaps it.
                    var on=s.Members[rng.Next(s.Members.Count)].Position;
                    centre=a==0?(rng.Next(3)>0?on+Somewhere(8):Somewhere(90)):centre+Somewhere(20);
                    var radius=rng.Next(20,60);
                    InkBridge.Areas["p"+(a%s.Members.Count)]=[centre.x,0,centre.z,radius,3];trace+=$" area({centre.x},{centre.z},{radius})";
                }
                if(count==2 && s.Members.Count==2)seen["overlapping areas"]++;
                if(s.Members.Any(m=>AvoidAreas.Holds(s,m.Position)))seen["stood inside when an area appeared"]++;
                // Blocked ways: none, some by place, or the very first ones asked for.
                var mode=rng.Next(3);var salt=rng.Next(1000);var percent=rng.Next(20,101);
                var first=UnityEngine.AI.NavMesh.PathCalls+rng.Next(1,4);
                var blocked=0;
                UnityEngine.AI.NavMesh.Reachable=(from,to)=>
                {
                    var open=mode==0 || mode==1 && Math.Abs((int)to.x*31+(int)to.z*17+salt)%100>=percent
                        || mode==2 && UnityEngine.AI.NavMesh.PathCalls>first;
                    if(!open)blocked++;
                    return open;
                };
                Array.Clear(changes);
                var queries=UnityEngine.AI.NavMesh.PathCalls;
                foreach(var m in s.Members)if(m.Objective.Status==ObjectiveStatus.Looting)m.Objective.Status=ObjectiveStatus.Finished;
                for(var t=0;t<60;t++)
                {
                    wp.Claims.Clear();Tick(st,s);s.CompletedPoiIds.Clear();
                    var inside=0;
                    for(var i=0;i<s.Members.Count;i++)
                    {
                        var m=s.Members[i];var goal=m.Objective.Location;
                        var where=$"run {run} phase {phase} tick {t}: {m} ";
                        // While the killer is at his own kill, the others stand by without a goal, areas or not.
                        var forMate=s.Objective.Location is { Category: WaypointCategory.Corpse } body && s.Members.Any(o=>o!=m && o.OwnKillCorpseIds.Contains(body.Id) && o.Objective.Location==body);
                        noGoal[i]=goal!=null?0:forMate?noGoal[i]:noGoal[i]+1;
                        check(noGoal[i]<=PickTicks,where+$"has no goal and no wait; at {m.Position.x},{m.Position.z} holds={AvoidAreas.Holds(s,m.Position)} must={AvoidAreas.MustLeave(s,m.Position)} squad={s.Objective.Location}@{s.Objective.Location?.Position.x},{s.Objective.Location?.Position.z} refused={s.Objective.Location!=null&&AvoidAreas.Refuses(s,s.Objective.Location)} walk={s.Avoid.WalkGoalId} patrol={wp.Patrol?.Invoke(m)} status={s.Objective.Status}"+trace+" LOG "+string.Join("\n  ",Log.Messages.TakeLast(12))+$"\nescort={s.CorpseEscort.Active} looter={s.CorpseEscort.Looter} {s.CorpseEscort.Looter?.Objective.Status} mode={s.CorpseEscort.Mode}");
                        check(goal==null || m.InkHoldWaypoint==goal || m.Objective.Status==ObjectiveStatus.Looting || !AvoidAreas.Refuses(s,goal),where+$"is sent into an area, {goal} {m.Objective.Status} at {m.Position.x},{m.Position.z} squad={s.Objective.Location}@{s.Objective.Location?.Position.x},{s.Objective.Location?.Position.z} walk={s.Avoid.WalkGoalId} goalAt={goal?.Position.x},{goal?.Position.z} parent={m.Objective.SplinterParent}"+trace+" LOG "+string.Join("\n  ",Log.Messages.TakeLast(14))+$"\nescort={s.CorpseEscort.Active} looter={s.CorpseEscort.Looter} {s.CorpseEscort.Looter?.Objective.Status}");
                        var walks=goal!=null && m.Objective.Status!=ObjectiveStatus.Finished && !AvoidAreas.Holds(s,goal.Position);
                        var tried=goal!=null && goal==m.Avoid.WaitHold && m.Avoid.Stay>StayPhase.WalkingOut;
                        // A loot session finishes where it is.
                        var must=m.Objective.Status!=ObjectiveStatus.Looting && AvoidAreas.MustLeave(s,m.Position);
                        if(goal!=last[i]){if(t>0)changes[i]++;last[i]=goal;}
                        check(changes[i]<=GoalChangesPerPhase,where+$"is given goal after goal, now {goal} {goal?.Name}"+trace);
                        if(AvoidAreas.Crossing(s,m.Position))
                        {
                            if(s.CorpseEscort.Active && s.CorpseEscort.IsEscortWaypoint(goal))seen["escort in a walk-through"]++;
                            if(roams && m.Id>0)seen[goal?.Name=="Patrol"?"kill patrol in a walk-through":"roaming in a walk-through"]++;
                        }
                        mostChanges=Math.Max(mostChanges,changes[i]);
                        stalled[i]=must && !walks && !tried?stalled[i]+1:0;
                        check(stalled[i]<=s.Members.Count*ExitWays+PickTicks,where+$"stands inside an area without walking out, at {goal?.Name}, next way {m.Avoid.ExitCandidate}"+trace);
                        if(must){inside++;if(tried && !walks)seen["no way out"]++;}
                        if(AvoidAreas.Waiting(s))seen["waited"]++;
                        if(goal?.Name=="AvoidExit" && walks)seen["walked out"]++;
                        if(roams && !AvoidAreas.Waiting(s) && goal!=null && goal==m.Avoid.WaitHold)seen["roaming without a goal of its own"]++;
                    }
                    if(inside>=2)seen["two inside at once"]++;
                    // As movement does with the walk it is given: one across an area isn't taken. From inside the bot
                    // leaves first; from outside there is no way round here.
                    var held=new System.Collections.Generic.List<(Agent Bot,Vector3 At,ObjectiveStatus Status)>();
                    foreach(var m in s.Members)
                    {
                        var goal=m.Objective.Location;
                        if(goal==null || goal.Category==WaypointCategory.Exfil || m.Objective.Status is ObjectiveStatus.Finished or ObjectiveStatus.Looting
                            || !AvoidAreas.Any(s) || AvoidAreas.IsWaitGoal(m) || AvoidAreas.WalkingThrough(s)
                            || AvoidAreas.FreeWay(s,m.Position,new[]{goal.Position}))continue;
                        held.Add((m,m.Position,m.Objective.Status));
                        if(AvoidAreas.Holds(s,m.Position)){m.Avoid.LeaveFirst=s.Avoid.Revision;seen["left first"]++;}
                        else if(goal!=m.InkHoldWaypoint && !s.Members.Any(o=>o.Objective.Location==goal && o.Objective.Status==ObjectiveStatus.Looting))
                            {AvoidAreas.NoteNoWayRound(s,goal.Id);seen["refused for its way"]++;}
                    }
                    Arrive(s,5);
                    foreach(var (bot,at,status) in held){bot.Position=at;bot.Objective.Status=status;}
                    // A body reached is being looted.
                    foreach(var m in s.Members)
                        if(m.Objective.Status==ObjectiveStatus.Finished && m.Objective.Location?.Category==WaypointCategory.Corpse)
                            m.Objective.Status=ObjectiveStatus.Looting;
                }
                if(blocked>0)seen["first way blocked"]++;
                queries=(UnityEngine.AI.NavMesh.PathCalls-queries)/s.Members.Count;
                mostQueries=Math.Max(mostQueries,queries);
                check(queries<=PathQueriesPerBot,$"run {run} phase {phase}: {queries} path queries per bot"+trace);
            }
            UnityEngine.AI.NavMesh.Reset();
        }
        var counts=string.Join(", ",seen.Select(x=>x.Value+" "+x.Key));
        Console.WriteLine($"Avoided areas, random runs: {counts}; most per phase: {mostChanges} goal changes, {mostQueries} path queries per bot");
        check(seen.Values.All(x=>x>0),"the random runs reach every case: "+counts);
    }

    // A walk out that is not found at once is asked for again.
    static void WalkOutRetries(Action<bool,string> check)
    {
        foreach(var blockFirst in new[]{false,true})
        {
            var(s,wp,st,anchor)=Patrol();wp.KillRoam=true;
            s.MainObjectives.Add(new MainObjective{Type=MainObjectiveType.Kills,CellCoords=new(8,3),KillsRoamStartedAt=300,Position=new(-50,0,0)});
            if(!blockFirst)s.Members.Add(new Agent{Id=2,Squad=s,IsDormant=false,IsActive=true,Bot=new(){ProfileId="p2"}});
            foreach(var m in s.Members){m.Position=new(-50,0,m.Id);m.Objective.Location=null;m.Objective.Status=ObjectiveStatus.None;}
            if(blockFirst)UnityEngine.AI.NavMesh.Reachable=(a,b)=>UnityEngine.AI.NavMesh.PathCalls>1;
            InkBridge.Areas["p0"]=Area(-50);
            for(var i=0;i<6;i++)Tick(st,s);
            // The leader takes the squad's goal; the followers have nothing of their own.
            check(s.Members.Skip(1).All(m=>m.Objective.Location?.Name=="AvoidExit"),
                blockFirst?"a blocked first way is followed by the next":"the second bot gets the next frame's query");
            UnityEngine.AI.NavMesh.Reset();
        }
        {
            var(s,wp,st,anchor)=Patrol();
            var mate=s.Members[0];mate.IsActive=false;mate.Position=new(-10,0,0);InkBridge.Controlled.Add("p0");
            var free=s.Members[1];free.Position=new(-50,0,0);InkBridge.Areas["p1"]=Area(-50);
            Tick(st,s);
            check(free.Objective.Location.Name=="AvoidExit" && s.InkHoldActive,"walking out next to an INK-held mate counts as holding");
            mate.IsActive=true;mate.Objective.Location=Point(77,WaypointCategory.LooseLoot,200);mate.Objective.Status=ObjectiveStatus.Moving;
            InkBridge.Controlled.Clear();Tick(st,s);
            check(mate.Objective.Location!=null && mate.Objective.Location.Id!=77,"so the mate handed back does not walk on to an old order");
        }
    }

    static void Waiting(Action<bool,string> check)
    {
        // The dispatcher found only an avoided goal and the table says wait.
        {
            var(s,wp,st,anchor)=Waits(100);
            check(wp.Requests==1 && s.Objective.Location==null && Uncounted(s),"a wait is no failed dispatch: no counter, no backoff");
            Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidWait" && Same(m.Objective.Location.Position,m.Position)),
                "a waiting squad outside the area holds where it stands");
            var hold=s.Members[0].Objective.Location;
            for(var i=0;i<20;i++)Tick(st,s);
            check(wp.Requests==1 && s.Members[0].Objective.Location==hold && Uncounted(s),"the wait is kept without asking again and counts nothing");
            check(UnityEngine.AI.NavMesh.PathCalls==2,"outside, each bot asks once where the man would come from");

            InkBridge.Areas["p1"]=Area(-200);var next=Point(706,WaypointCategory.ContainerLoot,50);
            wp.OnRequest=squad=>next;Tick(st,s);
            check(wp.Requests==2 && s.Objective.Location==next,"a second area ends the wait and the squad picks anew");
            Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location==next && m.InkHoldWaypoint==null),"the held members leave their hold for the new goal");
        }
        {
            var(s,wp,st,anchor)=Waits(100);Tick(st,s);
            InkBridge.Areas.Clear();wp.OnRequest=squad=>anchor;Tick(st,s);
            check(wp.Requests==2 && s.Objective.Location==anchor,"the wait ends with the area "+wp.Requests+" "+s.Objective.Location+" "+AvoidAreas.Waiting(s)+" "+string.Join("; ",Log.Messages));
        }
        {
            var(s,wp,st,anchor)=Waits(10);
            Tick(st,s);
            var exits=s.Members.Where(m=>m.Objective.Location.Name=="AvoidExit").ToList();
            check(exits.Count==1 && UnityEngine.AI.NavMesh.PathCalls==1,"inside the area: one way out per frame for all bots");
            var spot=exits[0].Objective.Location.Position;
            check((spot-new Vector3(10,0,0)).magnitude>=34.9f && spot.x<0,"the way out leads straight away from the centre, beyond the radius");
            Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidExit") && UnityEngine.AI.NavMesh.PathCalls==2 && Uncounted(s),"the mate gets its way out next frame");
            for(var i=0;i<5;i++)Tick(st,s);
            check(UnityEngine.AI.NavMesh.PathCalls==2,"a found way out is kept");
        }
        {
            var(s,wp,st,anchor)=Waits(10);UnityEngine.AI.NavMesh.Reachable=(a,b)=>false;
            for(var i=0;i<40;i++)Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidWait" && Same(m.Objective.Location.Position,m.Position))
                && UnityEngine.AI.NavMesh.PathCalls==2*(ExitWays+1) && Uncounted(s),"without a way out the bot holds in place after trying each bearing and reach once, and where the man would come from once");
        }
        {
            // A bot that stays is judged anew when the set changes, not before.
            var(s,wp,st,anchor)=Waits(10);UnityEngine.AI.NavMesh.Reachable=(a,b)=>false;
            for(var i=0;i<40;i++)Tick(st,s);
            var asked=UnityEngine.AI.NavMesh.PathCalls;
            UnityEngine.AI.NavMesh.Reachable=(a,b)=>true;
            for(var i=0;i<20;i++)Tick(st,s);
            check(UnityEngine.AI.NavMesh.PathCalls==asked && s.Members.All(m=>m.Objective.Location.Name=="AvoidWait"),"a bot that stays does not try again");
            InkBridge.Areas["p1"]=Area(10);
            for(var i=0;i<4;i++)Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidExit") && Uncounted(s),"a changed set judges it anew from its place");
        }
        {
            var(s,wp,st,anchor)=Waits(100);Tick(st,s);
            var held=s.Members[0];held.IsActive=false;InkBridge.Controlled.Add("p0");Tick(st,s);
            check(s.Members[1].Objective.Location.Name=="InkHold" && wp.Requests==1,"INK holding a mate goes before the wait");
            held.IsActive=true;InkBridge.Controlled.Clear();wp.OnRequest=squad=>anchor;Tick(st,s);
            check(wp.Requests==2 && s.Objective.Location==anchor,"the hand-back ends the wait and the squad picks anew");
        }
        {
            var(s,wp,st,anchor)=Waits(100);Tick(st,s);
            var exit=Point(707,WaypointCategory.Exfil,100);s.ExtractRequested=true;wp.Exfil=exit;Tick(st,s);
            check(s.Objective.Location==exit,"a squad that now wants to leave stops waiting and takes its exit");
        }
        {
            var(s,wp,st,anchor)=Waits(100);s.ExtractRequested=true;Tick(st,s);
            check(s.Objective.Location==null && wp.Requests==2,"wanting to leave without an exit asks once more");
            for(var i=0;i<10;i++)Tick(st,s);
            check(wp.Requests==2 && Uncounted(s),"and then waits again without spinning");
        }
    }
}
