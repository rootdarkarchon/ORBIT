using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using Orbit.Systems;
#if SPT5
using SPTushonka.Reflection.Patching;
#else
using SPT.Reflection.Patching;
#endif
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Patches;

/// <summary>
/// The game's answer to a failed path: <c>GoToPosition</c> moves the body to the nearest cover point
/// (<c>mustHaveWay</c>) without asking who is looking, and returns <c>PathInvalid</c> whether it moved it or not. Under
/// <c>no_visible_jumps</c> the game is told not to move it, and the jump is made here only if nobody sees the bot leave or
/// arrive, or if the body is lost (<see cref="Lost"/>). Refused or not, the caller gets the game's own "no way" answer;
/// an item it cannot reach is given up by that. If the patch itself fails, the game jumps as without it.
/// </summary>
public class VanillaJumpPatch : ModulePatch
{
    /// <summary>
    /// A caller may ask again every frame: a refused bot that asks for the same point from the same spot is answered
    /// without a path search for this long.
    /// </summary>
    private const float RetrySeconds = 2f;

    /// <summary>
    /// The remembered answer is only for the very same question. Once the bot or the target has moved it is asked again,
    /// or the item taker would give up a reachable item next to a refused one.
    /// </summary>
    private const float SameSqr = 0.05f * 0.05f;

    private sealed class Refusal
    {
        internal Vector3 From, Target;
        internal float Until;
    }

    private static readonly Dictionary<int, Refusal> Refusals = new(); // by BotOwner.Id

    private static bool _failed;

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
        ref NavMeshPathStatus __result, bool __runOriginal)
    {
        Deciding = false;
        try
        {
            var bot = __instance._owner;
            _from = bot.Position;
            // Somebody else has answered the call already; it is not ours to jump for.
            if (!__runOriginal || !mustHaveWay || !JumpSight.Enabled) return true;
            if (Refusals.TryGetValue(bot.Id, out var refusal) && Time.time < refusal.Until
                && (refusal.Target - target).sqrMagnitude < SameSqr && (refusal.From - _from).sqrMagnitude < SameSqr)
            {
                __result = NavMeshPathStatus.PathInvalid;
                return false;
            }
            mustHaveWay = false;
            Deciding = true;
        }
        catch (Exception e)
        {
            Failed(e);
        }
        return true;
    }

    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance, Vector3 target, NavMeshPathStatus __result, bool __runOriginal)
    {
        var deciding = Deciding;
        Deciding = false;
        GroupPoint cover = null;
        // A bot that cannot get up fails before any path is tried, and the game does not move it either.
        if (deciding && __runOriginal && __result == NavMeshPathStatus.PathInvalid && !__instance._owner.BotLay.IsLay)
            cover = Decide(__instance, target);
        Report(__instance, "jumped by the game", cover);
    }

    /// <summary>
    /// The game's jump, or the refusal of it. Sight comes first: a bot seen where it stands costs no cover search. Returns
    /// the cover point if one was searched.
    /// </summary>
    private static GroupPoint Decide(BotPathFinderCorePoints finder, Vector3 target)
    {
        var bot = finder._owner;
        GroupPoint cover = null;
        try
        {
            var lost = Lost(bot);
            if (lost || !JumpSight.AnyoneCouldSee(_from))
            {
                cover = Cover(finder, _from);
                if (lost || !JumpSight.AnyoneCouldSee(cover.Position))
                {
                    bot.GetPlayer.Teleport(cover.Position);
                    return cover;
                }
            }
            Refuse(finder, target, cover);
        }
        catch (Exception e)
        {
            Failed(e);
            cover ??= Cover(finder, _from);
            bot.GetPlayer.Teleport(cover.Position);
        }
        return cover;
    }

    private static void Refuse(BotPathFinderCorePoints finder, Vector3 target, GroupPoint cover)
    {
        var bot = finder._owner;
        // One line per spot the bot is held at, however often it asks.
        var known = Refusals.TryGetValue(bot.Id, out var refusal);
        if (!known) Refusals.Add(bot.Id, refusal = new Refusal());
        if (!known || (refusal.From - _from).sqrMagnitude >= 1f)
        {
            // Without a cover search the line cannot tell an island.
            var why = cover != null ? Why(finder, _from, cover) : OnMesh(_from) ? "no path" : "off the mesh";
            NoWayLog.Refused(bot, _from, why);
        }
        refusal.From = _from;
        refusal.Target = target;
        refusal.Until = Time.time + RetrySeconds;
    }

    /// <summary>
    /// A body off the NavMesh with nothing under it and no floor to land on, under the map or falling far: the test of
    /// ORBIT's own return of such a body. It is put back whoever looks.
    /// </summary>
    private static bool Lost(BotOwner bot)
        => !OrbitMovementRecovery.TrySample(bot.Position, out _) && !BotGroundPlacement.HasSupport(bot.GetPlayer)
            && !BotGroundPlacement.HasFloorBelow(bot.GetPlayer, OrbitMovementRecovery.FloorBelowRange);

    /// <summary>Whether the game may move this body to <paramref name="to"/>.</summary>
    internal static bool MayJump(BotOwner bot, Vector3 to)
    {
        try
        {
            return !JumpSight.Enabled || Lost(bot) || JumpSight.MayJump(bot.Position, to);
        }
        catch (Exception e)
        {
            Failed(e);
            return true;
        }
    }

    /// <summary>Logs a jump the game made since the last look at the body.</summary>
    internal static void Report(BotPathFinderCorePoints finder, string how, GroupPoint cover = null)
    {
        try
        {
            var bot = finder._owner;
            var to = bot.Position;
            if ((to - _from).sqrMagnitude <= 0.01f) return;
            NoWayLog.GameJumped(bot, _from, to, Why(finder, _from, cover), how);
            _from = to;
        }
        catch (Exception e)
        {
            Failed(e);
        }
    }

    private static void Failed(Exception e)
    {
        if (_failed) return;
        _failed = true;
        Log.Error($"no_visible_jumps failed, the game's own code ran: {e}");
    }

    private static bool OnMesh(Vector3 at) => NavMesh.SamplePosition(at, out _, 0.5f, NavMesh.AllAreas);

    private static GroupPoint Cover(BotPathFinderCorePoints finder, Vector3 from)
        => BotPathFinderCorePoints.GetClosestPoint(finder._covers, from, finder._owner.StartCorePoint.ConnectionGroupId);

    private static string Why(BotPathFinderCorePoints finder, Vector3 from, GroupPoint cover)
    {
        if (!OnMesh(from)) return "off the mesh";
        cover ??= Cover(finder, from);
        return BotPathFinderCorePoints.FindPath(from, cover.Position, out _) ? "no path" : "island";
    }
}

/// <summary>
/// The game's second failed-path jump: after six path errors in a row <c>method_1</c> (<c>ErrorLogCallback</c> on 1.3.5) moves the body to a cover. Inside a
/// <c>GoToPosition</c> call whose own jump is still to be decided it is skipped; otherwise <see cref="PathErrorMovePatch"/>
/// decides its move.
/// </summary>
public class PathErrorJumpPatch : ModulePatch
{
    /// <summary>Inside <c>method_1</c>. Main thread only.</summary>
    internal static bool Running { get; private set; }

    protected override MethodBase GetTargetMethod()
#if SPT5
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.ErrorLogCallback));
#else
        => typeof(BotPathFinderCorePoints).GetMethod(nameof(BotPathFinderCorePoints.method_1));
#endif

    [PatchPrefix]
    public static bool Prefix()
    {
        if (VanillaJumpPatch.Deciding) return false;
        Running = true;
        return true;
    }

    // It runs inside GoToPosition, whose prefix noted where the body stood.
    [PatchPostfix]
    public static void Postfix(BotPathFinderCorePoints __instance)
        => VanillaJumpPatch.Report(__instance, "path-error jump by the game");

    [PatchFinalizer]
    public static void Finalizer() => Running = false;
}

/// <summary><c>method_1</c> picks the cover and hands it to <c>BotMover.Teleport</c>: the one place that knows both ends.</summary>
public class PathErrorMovePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
        => typeof(BotMover).GetMethod(nameof(BotMover.Teleport));

    [PatchPrefix]
    public static bool Prefix(BotMover __instance, Vector3 rPosition)
        => !PathErrorJumpPatch.Running || VanillaJumpPatch.MayJump(__instance._owner, rPosition);
}
