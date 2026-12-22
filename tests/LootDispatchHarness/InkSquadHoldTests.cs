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
    static Waypoint Point(int id,WaypointCategory category,float x)=>new(id,category,"fixture",new(x,0,0),25,new(),new(),null);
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

            // Hand-back of the last INK-held member: everyone re-aligns to the squad objective.
            s.Members[0].Objective.Location=Point(77,WaypointCategory.LooseLoot,200);s.Members[0].Objective.SplinterParent=Point(5,WaypointCategory.Synthetic,600);
            s.Members[0].IsActive=true;InkBridge.Controlled.Clear();Time.time+=.5f;st.Tick(s);
            check(Log.Messages.Count(x=>x.Contains("INK squad hold ended"))==1 && !s.InkHoldActive,"hold end logged once and cleared");
            check(released.InkHoldWaypoint==null && released.Objective.Location!=hold && released.Objective.Location!=splinter,"released member leaves its hold for the squad objective");
            check(s.Members.All(m=>m.Objective.Location==anchor || m.Objective.SplinterParent==anchor),"both members are dispatched from the current squad objective");
            check(Log.Messages.Count(x=>x.Contains("INK squad hold resume: dropped"))==2,"each member's dropped stored objective is logged");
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
        Waiting(check);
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

    static void Waiting(Action<bool,string> check)
    {
        // The dispatcher found only an avoided goal and the table says wait.
        (Squad s,WaypointSystem wp,GotoObjectiveStrategy st,Waypoint anchor) Waits(float areaX,float radius=30f)
        {
            var(s,wp,st,anchor)=Patrol();InkBridge.Areas["p0"]=Area(areaX,radius);
            s.Objective.Location=Point(705,WaypointCategory.ContainerLoot,areaX);
            foreach(var m in s.Members)m.Objective.Location=s.Objective.Location;
            wp.OnRequest=squad=>{AvoidAreas.Wait(squad);return null;};
            Tick(st,s);
            return(s,wp,st,anchor);
        }
        {
            var(s,wp,st,anchor)=Waits(100);
            check(wp.Requests==1 && s.Objective.Location==null && Uncounted(s),"a wait is no failed dispatch: no counter, no backoff");
            Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidWait" && Same(m.Objective.Location.Position,m.Position)),
                "a waiting squad outside the area holds where it stands");
            var hold=s.Members[0].Objective.Location;
            for(var i=0;i<20;i++)Tick(st,s);
            check(wp.Requests==1 && s.Members[0].Objective.Location==hold && Uncounted(s),"the wait is kept without asking again and counts nothing");
            check(UnityEngine.AI.NavMesh.PathCalls==0,"holding outside asks for no path");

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
            for(var i=0;i<20;i++)Tick(st,s);
            check(s.Members.All(m=>m.Objective.Location.Name=="AvoidWait" && Same(m.Objective.Location.Position,m.Position))
                && UnityEngine.AI.NavMesh.PathCalls==10 && Uncounted(s),"without a way out the bot holds in place after trying each bearing once");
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
