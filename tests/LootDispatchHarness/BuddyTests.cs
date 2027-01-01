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
    static Waypoint Away(Squad s,int member,float x=200,WaypointCategory category=WaypointCategory.Synthetic)
    {
        var far=Point(94,category,x);var o=s.Members[member].Objective;
        o.Location=far;o.SplinterParent=s.Objective.Location;o.Status=ObjectiveStatus.Moving;return far;
    }

    // On his way to his goal, straight or by the corners given.
    static Agent Walks(Squad s,int member,Vector3 at,params Vector3[] via)
    {
        var a=s.Members[member];a.Position=at;a.Movement.Status=MovementStatus.Moving;a.Movement.CurrentCorner=0;
        var path=via.ToList();path.Add(a.Objective.Location.Position);a.Movement.Path=path.ToArray();return a;
    }

    // Who stands for whom on the way: the rule itself.
    static void Way(Action<bool,string> check)
    {
        {
            var(s,wp,st,anchor)=Setup();var ahead=Walks(s,0,new(20,0,0));var behind=Walks(s,1,new(65,0,0));
            check(Buddies.WaitedFor(ahead)==behind,"the one ahead waits for a buddy 45 m behind on the way");
            check(Buddies.WaitedFor(behind)==null,"the one behind never waits for him");
            Walks(s,1,new(50,0,0));
            check(Buddies.WaitedFor(ahead)==null,"30 m behind starts no wait");
            ahead.Movement.BuddyWait=true;
            check(Buddies.WaitedFor(ahead)==behind,"but does not end one");
            Walks(s,1,new(35,0,0));
            check(Buddies.WaitedFor(ahead)==null,"closed up: he goes on");
            Walks(s,1,new(30,0,0),new Vector3(30,0,40));ahead.Movement.BuddyWait=false;
            check(Buddies.WaitedFor(ahead)==behind,"behind is by walk, not by sight");
        }
        {
            var(s,wp,st,anchor)=Setup();var one=Walks(s,0,new(0,0,-40));var other=Walks(s,1,new(0,0,41));
            check(Buddies.WaitedFor(one)==null && Buddies.WaitedFor(other)==null,"abreast on two ways: neither is behind");
        }
        foreach(var end in new[]{"other goal","no way","stuck","dead","held","fire","enemy","time low","rally","arrived"})
        {
            var(s,wp,st,anchor)=Setup();var ahead=Walks(s,0,new(20,0,0));var behind=Walks(s,1,new(80,0,0));
            ahead.Movement.BuddyWait=true;
            switch(end)
            {
                case "other goal":behind.Objective.Location=Point(96,WaypointCategory.Synthetic,200);break;
                case "no way":behind.Objective.Status=ObjectiveStatus.Failed;break;
                case "stuck":behind.Stuck.Hard.Status=HardStuckStatus.Retrying;break;
                case "dead":behind.Player.HealthController.IsAlive=false;break;
                case "held":InkBridge.Controlled.Add("p1");break;
                case "fire":ahead.Bot.Memory.IsUnderFire=true;break;
                case "enemy":ahead.Bot.Memory.GoalEnemy=new object();break;
                case "time low":Orbit.Tasks.RaidTimeExtraction.Seconds=0;break;
                case "rally":s.CombatCallerMemberIdx=1;break;
                case "arrived":ahead.Movement.Status=MovementStatus.Stopped;break;
            }
            check(Buddies.WaitedFor(ahead)==null,$"no wait: {end}");
            Orbit.Tasks.RaidTimeExtraction.Seconds=null;
        }
        {
            var(s,wp,st,anchor)=Setup(category:WaypointCategory.Exfil);var ahead=Walks(s,0,new(20,0,0));var behind=Walks(s,1,new(80,0,0));
            Orbit.Tasks.RaidTimeExtraction.Seconds=100;behind.IsActive=false;
            check(Buddies.WaitedFor(ahead)==behind,"on the way out with time left he waits, also for one who treats himself");
            Orbit.Tasks.RaidTimeExtraction.Seconds=null;
        }
        {
            var(s,wp,st,anchor)=Setup(3);var first=Walks(s,0,new(80,0,0));Walks(s,1,new(75,0,0));var third=Walks(s,2,new(20,0,0));
            check(Buddies.WaitedFor(third)==null,"a third waits for nobody");
            Walks(s,0,new(20,0,0));Walks(s,1,new(25,0,0));Walks(s,2,new(80,0,0));
            check(Buddies.WaitedFor(first)==null,"and nobody waits for him");
        }
        InkBridge.Pairs.Clear();InkBridge.Controlled.Clear();
    }

    internal static void Run(Action<bool,string> check)
    {
        Way(check);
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
            var(s,wp,st,anchor)=Setup(category:WaypointCategory.Synthetic);var far=Away(s,1,category:WaypointCategory.ContainerLoot);
            s.Members[1].Position=new(150,0,0);Tick(st,s);
            check(s.Members[1].Objective.Location==far,"a loot walk under way is finished, however far the buddy goes");
            check(s.Members[0].Objective.Location.Name=="BuddyWait","and the buddy comes to him");
        }
        {
            var(s,wp,st,anchor)=Setup();Away(s,1);var mate=s.Members[1];
            Tick(st,s);
            mate.Objective.Status=ObjectiveStatus.Failed;var failed=mate.Objective.Location;var sent=Log.Messages.Count;
            for(var i=0;i<5;i++) Tick(st,s);
            check(mate.Objective.Location==failed && mate.Objective.Status==ObjectiveStatus.Failed && Log.Messages.Count==sent,
                "a wait no way leads to is not picked again while the buddy stays");
        }
        {
            var(s,wp,st,anchor)=Setup();Away(s,1);var mate=s.Members[1];UnityEngine.AI.NavMesh.Reachable=(_,_)=>false;
            Tick(st,s);
            var wait=mate.Objective.Location;var sent=Log.Messages.Count;var paths=UnityEngine.AI.NavMesh.PathCalls;
            for(var i=0;i<5;i++) Tick(st,s);
            check(wait.Name=="BuddyWait" && (wait.Position-mate.Position).sqrMagnitude<.01f && mate.Objective.Location==wait
                  && Log.Messages.Count==sent && UnityEngine.AI.NavMesh.PathCalls==paths,
                "with no place by the buddy he waits where he is and searches no more");
        }
        {
            var(s,wp,st,anchor)=Setup();Away(s,1);var mate=s.Members[1];
            Tick(st,s);
            var lead=s.Members[0];lead.Objective.Location=Point(95,WaypointCategory.Synthetic,-200);
            lead.Objective.SplinterParent=anchor;Tick(st,s);
            check(mate.Objective.Location.Name=="Synthetic" || mate.Objective.Location==lead.Objective.Location
                  || FromX(mate.Objective.Location.Position,-200)<=15,"the buddy moved on: the wait follows him");
        }
        {
            var(s,wp,st,anchor)=Setup(3,paired:false);
            InkBridge.Pairs["p1"]="p2";InkBridge.Pairs["p2"]="p1";InkBridge.Pairs["p0"]="p1";
            foreach(var member in s.Members) member.Objective.Location=null;
            Tick(st,s);
            check(s.Members[1].Objective.Location==anchor && s.Members[0].Objective.Location!=anchor,
                "with the third first in the squad, the first who picks for himself takes the squad's goal");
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
            var(s,wp,st,anchor)=Setup(category:WaypointCategory.Synthetic);var far=Away(s,1,category:WaypointCategory.LooseLoot);s.Members[1].Position=far.Position;s.Members[1].Objective.Status=ObjectiveStatus.Looting;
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
            var(s,wp,st,anchor)=Setup(3,WaypointCategory.Synthetic);Away(s,2);
            Tick(st,s);
            check(s.Members[2].Objective.Location==anchor,"a third stays by his buddy");
            var other=Away(s,0);s.Members[0].Position=other.Position;Tick(st,s);
            check(s.Members[0].Objective.Location==other,"nobody follows the third");
        }
        InkBridge.Pairs.Clear();InkBridge.Controlled.Clear();
    }
}
