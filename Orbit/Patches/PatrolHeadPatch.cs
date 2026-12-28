using System.Reflection;
using Orbit.Systems;
using SPT.Reflection.Patching;

namespace Orbit.Patches;

/// <summary>
/// One writer of a patrolling bot's head: while <see cref="LookSystem"/> claims it, the game's own head turns
/// (<c>BotHeadData.ManualUpdate</c>, its peaceful patrol turns to the free-look limit) are skipped.
/// </summary>
public class PatrolHeadPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(BotHeadData).GetMethod(nameof(BotHeadData.ManualUpdate), BindingFlags.Public | BindingFlags.Instance);
    }

    [PatchPrefix]
    public static bool Prefix(BotHeadData __instance)
    {
        return !LookSystem.OwnsHead(__instance);
    }
}
