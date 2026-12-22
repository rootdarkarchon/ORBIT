// Linked by harnesses that do not test avoided areas: without INK nothing is refused.
namespace Orbit.Interop
{
    internal static class AvoidAreas
    {
        internal static System.Func<Orbit.Navigation.Waypoint, bool> Refused;
        internal static bool StubWaiting;
        internal static bool Refuses(Orbit.Entities.Squad squad, Orbit.Navigation.Waypoint goal) => Refused?.Invoke(goal) == true;
        internal static bool IsWaitGoal(Orbit.Entities.Agent agent) => false;
        internal static bool Any(Orbit.Entities.Squad squad) => false;
        internal static bool Waiting(Orbit.Entities.Squad squad) => StubWaiting;
        internal static bool Crossing(Orbit.Entities.Squad squad, UnityEngine.Vector3 position) => false;
        internal static bool MustLeave(Orbit.Entities.Squad squad, UnityEngine.Vector3 position) => false;
    }
}
