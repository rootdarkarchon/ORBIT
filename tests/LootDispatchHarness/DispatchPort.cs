namespace Orbit.Systems {
public class OperationPlan {public bool Owns(Orbit.Entities.Agent a)=>false;}
public class RushPlan {public bool Owns(Orbit.Entities.Agent a)=>false;public Orbit.Navigation.Waypoint PostOrder;public UnityEngine.Vector3 Post;public bool There;internal bool TryPost(Orbit.Entities.Agent a,Orbit.Navigation.Waypoint goal,out UnityEngine.Vector3 post,out bool there){post=Post;there=There;return goal==PostOrder;}}
public class MainApproachPort {public bool Owns(Orbit.Entities.Agent a)=>false;public bool Tick(Orbit.Entities.Squad s,WaypointSystem w,bool combat)=>false;}
public class AmbushSite {}
public class ExtractCampApproach {public static bool Owns(Orbit.Entities.Squad s,Orbit.Entities.Agent a)=>false;}
public partial class WaypointSystem {internal static bool PlanPausesForAreas(Orbit.Entities.Squad s,UnityEngine.Vector3? step,bool extraction=false,Orbit.Entities.Agent actor=null,bool everybody=false)=>false;public Orbit.Navigation.Waypoint TryFindOpportunisticAirdrop(Orbit.Entities.Agent a)=>null;public bool TickExtractCampApproach(Orbit.Entities.Squad s)=>false;public bool Pending;public bool DispatchPending(Orbit.Entities.Squad s)=>Pending;}
}
namespace Orbit.Interop { internal static class AvoidWalk { internal static bool Waiting(Orbit.Entities.Agent agent) => false;
 internal static UnityEngine.Vector3? Exit(Orbit.Entities.Agent agent, out int key) { var goal = agent.Objective.Location; key = goal?.Id ?? -1; return goal?.Category == Orbit.Navigation.WaypointCategory.Exfil ? goal.Position : null; } } }
