using System;
using System.Linq;
using Orbit;
using Orbit.Entities;
using Orbit.Interop;
using Orbit.Navigation;
using Orbit.Systems;
using Orbit.Tasks.Strategies;
using UnityEngine;

/// <summary>INK's buddies on patrol, run through the real UpdateAgents. The splinter radius of the fixture is 50 m.</summary>
static class BuddyTests
{
    static Waypoint Point(int id,WaypointCategory category,float x)=>new(id,category,"fixture",new(x,0,0),25,new(),new(),category==WaypointCategory.LooseLoot?new MonoBehaviour():null);
    static float FromX(Vector3 p,float x)=>Mathf.Sqrt(WaypointSystem.XzDistanceSqr(p,new(x,0,0)));

    // Every member walks to the anchor at x=0; consecutive members are buddies, an odd third follows the first.
    static (Squad s,WaypointSystem wp,GotoObjectiveStrategy st,Waypoint anchor) Setup(int size=2,WaypointCategory category=WaypointCategory.ContainerLoot,bool paired=true)
    {
        Time.time=400;Log.Messages.Clear();InkBridge.Pairs.Clear();InkBridge.Controlled.Clear();InkBridge.Areas.Clear();UnityEngine.AI.NavMesh.Reset();
        var anchor=Point(700,category,0);
        var s=new Squad();s.Objective.Location=anchor;s.Objective.Status=SquadObjectiveState.Active;
        s.Objective.StartTime=Time.time;s.Objective.Duration=500;s.MainObjectives.Clear();
        for(var i=0;i<size;i++)
        {
            var a=new Agent{Id=i,Squad=s,IsDormant=false,Position=new(10,0,i)};
            a.Bot.ProfileId="p"+i;a.Player.HealthController.IsAlive=true;
            a.Objective.Location=anchor;a.Objective.Status=ObjectiveStatus.Moving;
            s.Members.Add(a);
        }
        if(paired)
        {
            InkBridge.Pairs["p0"]="p1";InkBridge.Pairs["p1"]="p0";
            if(size>2) InkBridge.Pairs["p2"]="p0";
        }
        var wp=new WaypointSystem();
        return(s,wp,new GotoObjectiveStrategy(wp),anchor);
    }
    static void Tick(GotoObjectiveStrategy st,Squad s){Time.frameCount++;Time.time+=.5f;st.Tick(s);}
    // A splinter of the anchor far from everybody: ORBIT keeps it until it is reached.
    static Waypoint Away(Squad s,int member,float x=200)
    {
        var far=Point(94,WaypointCategory.LooseLoot,x);var o=s.Members[member].Objective;
        o.Location=far;o.SplinterParent=s.Objective.Location;o.Status=ObjectiveStatus.Moving;return far;
    }

    internal static void Run(Action<bool,string> check)
    {
        {
            var(s,wp,st,anchor)=Setup(paired:false);var far=Away(s,1);
            Tick(st,s);
            check(s.Members[1].Objective.Location==far,"without a buddy a far splinter is kept");
        }
        {
            var(s,wp,st,anchor)=Setup();Away(s,1);var local=Point(77,WaypointCategory.ContainerLoot,20);wp.Roam=local;
            Tick(st,s);
            check(s.Members[1].Objective.Location==local && s.Members[1].Objective.SplinterParent==anchor,"a far splinter gives way to loot by the buddy");
            check(s.Members[0].Objective.Location==anchor,"the first of a pair keeps his goal");
        }
        {
            var(s,wp,st,anchor)=Setup();Away(s,1);var mate=s.Members[1];
            Tick(st,s);
            var wait=mate.Objective.Location;
            check(wait.Name=="BuddyWait" && FromX(wait.Position,0)<=15 && (wait.Position-s.Members[0].Position).sqrMagnitude>=9,
                "with no loot by him he takes a spot of his own by the buddy's goal");
            check(mate.Guard.CoverPoint is { } guard && (guard.Position-wait.Position).sqrMagnitude<.01f,"and guards there");
            mate.Position=wait.Position;mate.Objective.Status=ObjectiveStatus.Finished;var logs=Log.Messages.Count;
            for(var i=0;i<5;i++) Tick(st,s);
            check(mate.Objective.Location==wait && Log.Messages.Count==logs,"arrived, he keeps waiting without a new order");
            check(s.Objective.Status==SquadObjectiveState.Active,"his arrival is not the squad's");
        }
        {
            var(s,wp,st,anchor)=Setup(category:WaypointCategory.Synthetic);var mate=s.Members[1];
            var patrol=Point(9,WaypointCategory.Synthetic,-90);var lead=s.Members[0];Away(s,1);
            lead.Objective.Location=patrol;lead.Objective.SplinterParent=anchor;lead.Position=new(-80,0,0);
            Tick(st,s);
            check(mate.Objective.Location==patrol && lead.Objective.Location==patrol,"a patrol point is walked by both");
            mate.Position=patrol.Position;mate.Objective.Status=ObjectiveStatus.Finished;var logs=Log.Messages.Count;
            for(var i=0;i<3;i++) Tick(st,s);
            check(mate.Objective.Location==patrol && Log.Messages.Count==logs && s.Objective.Status==SquadObjectiveState.Active,
                "the first there waits for the other");
        }
        {
            // The second loots far off: he leads, the first comes to him.
            var(s,wp,st,anchor)=Setup();var far=Away(s,1);s.Members[1].Position=far.Position;s.Members[1].Objective.Status=ObjectiveStatus.Looting;
            Tick(st,s);
            check(s.Members[1].Objective.Location==far,"loot in hand is never interrupted");
            var wait=s.Members[0].Objective.Location;
            check(wait.Name=="BuddyWait" && FromX(wait.Position,200)<=15,"his buddy comes to him, leader or not");
        }
        foreach(var lost in new[]{"dead","held","leaving","extract","fight","inactive"})
        {
            var(s,wp,st,anchor)=Setup();var far=Away(s,1);var lead=s.Members[0];
            switch(lost)
            {
                case "dead":lead.Player.HealthController.IsAlive=false;break;
                case "held":InkBridge.Controlled.Add("p0");lead.IsActive=false;break;
                case "leaving":lead.SoloExtractRequested=true;lead.SoloExtractTarget=Point(55,WaypointCategory.Exfil,-75);break;
                case "extract":s.ExtractRequested=true;break;
                case "fight":s.CombatCallerMemberIdx=0;break;
                case "inactive":s.Members[1].IsActive=false;break;
            }
            Tick(st,s);
            // An INK-held mate has ORBIT's own hold; every other case leaves the goal as it was.
            check(lost=="held" ? s.Members[1].Objective.Location.Name=="InkHold" : s.Members[1].Objective.Location==far,
                $"no buddy rule: {lost}");
        }
        {
            var(s,wp,st,anchor)=Setup(3);Away(s,2);
            Tick(st,s);
            check(s.Members[2].Objective.Location.Name=="BuddyWait","a third stays by his buddy");
            var other=Away(s,0);s.Members[0].Position=other.Position;Tick(st,s);
            check(s.Members[0].Objective.Location==other,"nobody follows the third");
        }
        InkBridge.Pairs.Clear();InkBridge.Controlled.Clear();
    }
}
