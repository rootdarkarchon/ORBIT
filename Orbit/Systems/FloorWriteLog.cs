using System.Collections.Generic;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace Orbit.Systems;

// Measurement only. Every ORBIT write of a bot's world position reports the floor the body was put on, so a
// body that stands inside its floor can be traced to the writer that put it there. Rare writers extend their own
// existing line with <see cref="Fields"/>; a writer that can fire every frame goes through <see cref="Step"/>.
internal static class FloorWriteLog
{
    // The same start the ground placement check uses for its short floor ray, then a few metres of range so a
    // body that sank deep still finds the floor it sank into.
    private const float FloorRayStart = 0.6f;
    private const float FloorRayRange = 4f;
    private const float NavSampleRadius = 0.5f;
    private const float StepWindowSeconds = 1f;
    private const int StepStateLimit = 512;

    private struct StepState
    {
        internal float NextLog;
        internal int Count;
    }

    private static readonly Dictionary<(Player, string), StepState> Steps = new();

    internal static void Clear() => Steps.Clear();

    /// <summary>
    /// Appends " feetBefore= navY= floorY= sinkAfter= validated=" for a write that put <paramref name="player"/> at
    /// <paramref name="to"/>. <c>floorY</c> is one downward ray from <c>to + 0.6 m</c> on the mask the body collides
    /// with; <c>sinkAfter = to.y - floorY</c>; <c>validated</c> says whether a floor test ran before the write.
    /// </summary>
    internal static string Fields(Player player, Vector3 from, Vector3 to, bool validated)
    {
        var navY = "n/a";
        var floorY = "n/a";
        var sink = "n/a";
        if (BotGroundPlacement.Finite(to))
        {
            if (NavMesh.SamplePosition(to, out var nav, NavSampleRadius, NavMesh.AllAreas)) navY = nav.position.y.ToString("F3");
            var context = player?.MovementContext;
            var mask = context != null ? context.GroundMask : 0;
            if (mask != 0 && Physics.Raycast(to + Vector3.up * FloorRayStart, Vector3.down, out var floor,
                    FloorRayStart + FloorRayRange, mask, QueryTriggerInteraction.Ignore))
            {
                floorY = floor.point.y.ToString("F3");
                sink = (to.y - floor.point.y).ToString("F3");
            }
        }
        return $" feetBefore={from.y:F3} navY={navY} floorY={floorY} sinkAfter={sink} validated={validated}";
    }

    /// <summary>
    /// One line per second per bot and writer for a writer that can run every frame (ghost path walking).
    /// <c>writes</c> counts the writes since the previous line; <c>from</c>/<c>to</c> are those of the logged write.
    /// </summary>
    internal static void Step(Player player, string source, Vector3 from, Vector3 to)
    {
        if (player == null || !Log.InfoEnabled) return;
        var key = (player, source);
        Steps.TryGetValue(key, out var state);
        state.Count++;
        if (Time.time >= state.NextLog)
        {
            if (Steps.Count >= StepStateLimit && !Steps.ContainsKey(key)) Steps.Clear();
            Log.Info($"FLOOR WRITE: {player.Profile?.Nickname} source={source} from={from} to={to}{Fields(player, from, to, false)} writes={state.Count} windowSeconds={StepWindowSeconds:F0}");
            state.Count = 0;
            state.NextLog = Time.time + StepWindowSeconds;
        }
        Steps[key] = state;
    }
}
