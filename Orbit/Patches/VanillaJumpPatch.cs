using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using Orbit.Systems;
using SPT.Reflection.Patching;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Patches;

/// <summary>
/// The game's answer to a failed path: <c>GoToPosition</c> moves the body to the nearest cover point
/// (<c>mustHaveWay</c>) without asking who is looking, and returns <c>PathInvalid</c> whether it moved it or not. Under
/// <c>no_visible_jumps</c> the game is told not to move it, and the jump is made here only when <see cref="JumpSight"/>
/// allows it. Refused or not, the caller gets the game's own "no way" answer; an item it cannot reach is given up by that.
/// </summary>
public class VanillaJumpPatch : ModulePatch
{
    /// <summary>
    /// A caller may ask again every frame: a refused bot that asks for the same point from the same spot is answered
    /// without a path search for this long.
    /// </summary>
    private const float RetrySeconds = 2f;

    private sealed class Refusal
    {
        internal Vector3 From, Target;
        internal float Until;
    }

    private static readonly ConditionalWeakTable<BotOwner, Refusal> Refusals = new();

    // Where the body stood before the call, or after a jump already logged inside it. Main thread only.
    private static Vector3 _from;

    /// <summary>Inside a call whose jump is decided after it. Main thread only.</summary>
    internal static bool Deciding { get; private set; }

    protected override MethodBase GetTargetMethod()
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.GoToPosition), new[]
        {
            typeof(Vector3), typeof(bool), typeof(float), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool)
        });

    [PatchPrefix]
    public static bool Prefix(BotPathFinderCorePoints __instance, Vector3 target, ref bool mustHaveWay,
        ref NavMeshPathStatus __result)
    {
        var bot = __instance._owner;
        _from = bot.Position;
        Deciding = false;
        if (!mustHaveWay || !JumpSight.Enabled) return true;
        if (Refusals.TryGetValue(bot, out var refusal) && Time.time < refusal.Until
            && (refusal.Target - target).sqrMagnitude < 1f && (refusal.From - _from).sqrMagnitude < 1f)
        {
            __result = NavMeshPathStatus.PathInvalid;
            return false;
        }
        mustHaveWay = false;
        Deciding = true;
        return true;
    }

    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance, Vector3 target, NavMeshPathStatus __result)
    {
        if (Deciding)
        {
            Deciding = false;
            // A bot that cannot get up fails before any path is tried, and the game does not move it either.
            if (__result == NavMeshPathStatus.PathInvalid && !__instance._owner.BotLay.IsLay) Decide(__instance, target);
        }
        Report(__instance, "jumped by the game");
    }

    /// <summary>The game's jump, made only if nobody sees the bot leave or arrive.</summary>
    private static void Decide(BotPathFinderCorePoints finder, Vector3 target)
    {
        var bot = finder._owner;
        var cover = BotPathFinderCorePoints.GetClosestPoint(finder._covers, _from, bot.StartCorePoint.ConnectionGroupId).Position;
        if (JumpSight.MayJump(_from, cover))
        {
            bot.GetPlayer.Teleport(cover);
            return;
        }

        // One line per spot the bot is held at, however often it asks.
        var known = Refusals.TryGetValue(bot, out var refusal);
        if (!known) Refusals.Add(bot, refusal = new Refusal());
        if (!known || (refusal.From - _from).sqrMagnitude >= 1f) NoWayLog.Refused(bot, _from, Why(finder, _from));
        refusal.From = _from;
        refusal.Target = target;
        refusal.Until = Time.time + RetrySeconds;
    }

    /// <summary>Logs a jump the game made since the last look at the body.</summary>
    internal static void Report(BotPathFinderCorePoints finder, string how)
    {
        var bot = finder._owner;
        var to = bot.Position;
        if ((to - _from).sqrMagnitude <= 0.01f) return;
        NoWayLog.GameJumped(bot, _from, to, Why(finder, _from), how);
        _from = to;
    }

    private static string Why(BotPathFinderCorePoints finder, Vector3 from)
    {
        if (!NavMesh.SamplePosition(from, out _, 0.5f, NavMesh.AllAreas)) return "off the mesh";
        var cover = BotPathFinderCorePoints.GetClosestPoint(finder._covers, from, finder._owner.StartCorePoint.ConnectionGroupId);
        return BotPathFinderCorePoints.FindPath(from, cover.Position, out _) ? "no path" : "island";
    }
}

/// <summary>
/// The game's second failed-path jump: after six path errors in a row <c>method_1</c> moves the body to a cover. It is
/// skipped for a bot somebody sees, and inside a <c>GoToPosition</c> call whose own jump is still to be decided.
/// </summary>
public class PathErrorJumpPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.method_1));

    [PatchPrefix]
    public static bool Prefix(BotPathFinderCorePoints __instance)
        => !JumpSight.Enabled || !VanillaJumpPatch.Deciding && !JumpSight.AnyoneCouldSee(__instance._owner.Position);

    // It runs inside GoToPosition, whose prefix noted where the body stood.
    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance)
        => VanillaJumpPatch.Report(__instance, "path-error jump by the game");
}
