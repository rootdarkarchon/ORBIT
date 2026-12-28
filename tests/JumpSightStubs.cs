// Linked by harnesses that do not test no_visible_jumps: off, so ORBIT places bodies as without it.
namespace Orbit.Systems
{
    internal static class JumpSight
    {
        internal static bool Enabled => false;
        internal static bool Held(object bot) => false;
        internal static bool InCombat(object bot) => false;
        internal static bool CameraCouldSee(UnityEngine.Vector3 feet) => false;
    }
    internal static class JumpEpisodes
    {
        internal static void Wait(object bot, string why) { }
        internal static void Moved(object bot, UnityEngine.Vector3 from, string why) { }
    }
}
