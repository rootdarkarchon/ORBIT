using System.Reflection;
using Orbit.Systems;
using SPT.Reflection.Patching;

namespace Orbit.Patches;

/// <summary>
/// One writer of a patrolling bot's head: while <see cref="LookSystem"/> claims it, the game does not apply its own random patrol
/// turn (to the free-look limit). Its head states keep running, and the turn at a seen enemy stays the game's.
/// </summary>
public class PatrolHeadPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(BotHeadData).GetMethod(nameof(BotHeadData.UpdateHeadRotation), BindingFlags.Public | BindingFlags.Instance);
    }

    [PatchPrefix]
    public static bool Prefix(BotHeadData __instance)
    {
        return !LookSystem.OwnsHead(__instance);
    }
}
