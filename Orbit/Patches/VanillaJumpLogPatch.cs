using System.Reflection;
using Orbit.Systems;
using SPT.Reflection.Patching;
using UnityEngine;

namespace Orbit.Patches;

/// <summary>
/// Counts the game's answer to a failed path: <c>GoToPosition</c> moves the body to the nearest cover point
/// (<c>mustHaveWay</c>) without asking who is looking. Only logged, never stopped.
/// </summary>
public class VanillaJumpLogPatch : ModulePatch
{
    // Where the body stood before the call, or after a jump already logged inside it. Main thread only.
    internal static Vector3 From;

    protected override MethodBase GetTargetMethod()
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.GoToPosition), new[]
        {
            typeof(Vector3), typeof(bool), typeof(float), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool)
        });

    [PatchPrefix]
    public static void Prefix(BotPathFinderCorePoints __instance) => From = __instance._owner.Position;

    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance) => Report(__instance, "jumped by the game");

    internal static void Report(BotPathFinderCorePoints finder, string how)
    {
        var bot = finder._owner;
        var to = bot.Position;
        if ((to - From).sqrMagnitude <= 0.01f) return;
        JumpEpisodes.GameJumped(bot, From, to, Why(finder, From), how);
        From = to;
    }

    private static string Why(BotPathFinderCorePoints finder, Vector3 from)
    {
        if (!UnityEngine.AI.NavMesh.SamplePosition(from, out _, 0.5f, UnityEngine.AI.NavMesh.AllAreas)) return "off the mesh";
        var cover = BotPathFinderCorePoints.GetClosestPoint(finder._covers, from, finder._owner.StartCorePoint.ConnectionGroupId);
        return BotPathFinderCorePoints.FindPath(from, cover.Position, out _) ? "no path" : "island";
    }
}

/// <summary>The game's second failed-path jump: after six path errors in a row <c>method_1</c> moves the body to a cover.</summary>
public class PathErrorJumpLogPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.method_1));

    // It runs inside GoToPosition, whose prefix noted where the body stood.
    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance)
        => VanillaJumpLogPatch.Report(__instance, "path-error jump by the game");
}
