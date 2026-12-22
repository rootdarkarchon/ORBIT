// Linked by harnesses that do not test avoided areas: without INK nothing is refused.
namespace Orbit.Interop
{
    internal static class AvoidWalk
    {
        internal static bool Walkable(Orbit.Entities.Agent agent, UnityEngine.Vector3 start, UnityEngine.Vector3[] corners) => true;
        internal static bool Waiting(Orbit.Entities.Agent agent) => false;
    }

    internal static class AvoidAreas
    {
        internal static System.Func<Orbit.Navigation.Waypoint, bool> Refused;
        internal static bool StubWaiting;
        internal static void NoteNoWaySite(Orbit.Entities.Squad squad, UnityEngine.Vector3 site) { }
        internal static bool Refuses(Orbit.Entities.Squad squad, Orbit.Navigation.Waypoint goal) => Refused?.Invoke(goal) == true;
        internal static bool IsWaitGoal(Orbit.Entities.Agent agent) => false;
        internal static bool Any(Orbit.Entities.Squad squad) => false;
        internal static bool Waiting(Orbit.Entities.Squad squad) => StubWaiting;
        internal static System.Func<Orbit.Entities.Agent, bool> Leaving;
        internal static bool LeavingFirst(Orbit.Entities.Squad squad, Orbit.Entities.Agent agent) => Leaving?.Invoke(agent) == true;
        internal static bool Crossing(Orbit.Entities.Squad squad, UnityEngine.Vector3 position) => false;
        internal static bool MustLeave(Orbit.Entities.Squad squad, UnityEngine.Vector3 position) => false;
        internal static UnityEngine.Vector3? WatchPoint(Orbit.Entities.Agent agent) => null;
        internal static bool HoldsPlan(Orbit.Entities.Squad squad, Orbit.Entities.Agent actor, bool everybody = false) => false;
        internal static System.Func<UnityEngine.Vector3, UnityEngine.Vector3, bool> LegsOf(Orbit.Entities.Squad squad) => null;
    }
}
