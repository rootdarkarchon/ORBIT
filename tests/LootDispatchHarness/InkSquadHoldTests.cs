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
    }
}
