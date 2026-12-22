// Linked by harnesses that do not test avoided areas: without INK nothing is refused.
namespace Orbit.Interop
{
    internal static class AvoidAreas
    {
        internal static bool Refuses(Orbit.Entities.Squad squad, Orbit.Navigation.Waypoint goal) => false;
        internal static bool IsWaitGoal(Orbit.Entities.Agent agent) => false;
    }
}
