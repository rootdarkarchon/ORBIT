using System;
using System.Reflection;
using Orbit.Helpers;
using Orbit.Systems;
#if SPT5
using SPTushonka.Reflection.Patching;
#else
using SPT.Reflection.Patching;
#endif

namespace Orbit.Patches;

/// <summary>
/// One writer of a patrolling bot's head: while <see cref="LookSystem"/> claims it, the game does not apply its own random patrol
/// turn (to the free-look limit). Its head states keep running, and the turn at a seen enemy stays the game's.
/// </summary>
public class PatrolHeadPatch : ModulePatch
{
#if SPT5
    private static bool _failed;

    // UpdateHeadRotation is inlined into ManualUpdate on 1.3.5, so the whole call is answered: states run, the turn does not.
    protected override MethodBase GetTargetMethod()
        => typeof(BotHeadData).GetMethod(nameof(BotHeadData.ManualUpdate), BindingFlags.Public | BindingFlags.Instance);

    [PatchPrefix]
    public static bool Prefix(BotHeadData __instance)
    {
        try
        {
            if (!LookSystem.OwnsHead(__instance)) return true;
            __instance.UpdateStates();
            return false;
        }
        catch (Exception e)
        {
            if (!_failed) Log.Error($"patrol head patch failed, the game's own code ran: {e}");
            _failed = true;
            return true;
        }
    }
#else
    protected override MethodBase GetTargetMethod()
        => typeof(BotHeadData).GetMethod(nameof(BotHeadData.UpdateHeadRotation), BindingFlags.Public | BindingFlags.Instance);

    [PatchPrefix]
    public static bool Prefix(BotHeadData __instance) => !LookSystem.OwnsHead(__instance);
#endif
}
