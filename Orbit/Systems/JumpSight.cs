using Comfort.Common;
using EFT;
using EFT.CameraControl;
using Orbit.Brain;
using Orbit.Helpers;
using UnityEngine;

namespace Orbit.Systems;

/// <summary>
/// Who may see a body jump. The one sight rule of <c>no_visible_jumps</c>, for ORBIT's own placements and for the game's
/// jumps. A living player counts by distance and a clear line, not by where it faces; the camera of a freecam or
/// spectator by what is on its screen.
/// </summary>
internal static class JumpSight
{
    private const float NearSqr = 10f * 10f;

    internal static bool Enabled => ServerConfig.General.NoVisibleJumps;

    /// <summary>INK or a combat layer has the bot.</summary>
    internal static bool InCombat(BotOwner bot) => OrbitBrainLayer.InCombatLayer(bot);

    /// <summary>INK or a combat layer has the bot, or it has an enemy: such a body never jumps.</summary>
    internal static bool Held(BotOwner bot) => InCombat(bot) || bot.Memory.GoalEnemy != null;

    /// <summary>What the camera adds to ORBIT's own sight checks. False when the setting is off.</summary>
    internal static bool CameraCouldSee(Vector3 feet) => Enabled && OnScreen(feet);

    /// <summary>
    /// The camera of this machine, which is all there is of a player in freecam or spectating, dead or alive, has the body on
    /// screen with a clear line, or is within 10 m of it.
    /// </summary>
    private static bool OnScreen(Vector3 feet)
    {
        if (!CameraManager.Exist) return false;
        var camera = CameraManager.Instance.Camera;
        if (camera == null) return false;
        var eye = camera.transform.position;
        if ((eye - feet).sqrMagnitude <= NearSqr) return true;
        for (var height = 0.3f; height < 1.9f; height += 0.6f)
        {
            var point = feet + Vector3.up * height;
            var view = camera.WorldToViewportPoint(point);
            if (view.z > 0f && view.z <= camera.farClipPlane && view.x >= 0f && view.x <= 1f && view.y >= 0f && view.y <= 1f
                && !Physics.Linecast(eye, point, LayersMaskController.HighPolyWithTerrainMask)) return true;
        }
        return false;
    }

    /// <summary>A jump nobody sees, neither leaving nor arriving, or any jump with the setting off.</summary>
    internal static bool MayJump(Vector3 from, Vector3 to) => !Enabled || !AnyoneCouldSee(from) && !AnyoneCouldSee(to);

    /// <summary>The camera or any living human could see a body standing at <paramref name="feet"/>.</summary>
    internal static bool AnyoneCouldSee(Vector3 feet)
    {
        if (OnScreen(feet)) return true;
        var players = Singleton<GameWorld>.Instance.AllAlivePlayersList;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || player.IsAI) continue;
            var eye = player.PlayerBones.Head.Original.position;
            if ((eye - feet).sqrMagnitude <= NearSqr) return true;
            for (var height = 0.3f; height < 1.9f; height += 0.6f)
                if (!Physics.Linecast(eye, feet + Vector3.up * height, LayersMaskController.HighPolyWithTerrainMask)) return true;
        }
        return false;
    }
}
