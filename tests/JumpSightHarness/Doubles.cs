using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float k) => new(a.x * k, a.y * k, a.z * k);
        public float sqrMagnitude => x * x + y * y + z * z;
    }
    public class Transform { public Vector3 position; }
    /// <summary>Looks along <see cref="Forward"/>, ninety degrees wide.</summary>
    public class Camera
    {
        public Transform transform = new();
        public Vector3 Forward = new(1, 0, 0);
        public float farClipPlane = 1000f;
        public Vector3 WorldToViewportPoint(Vector3 point)
        {
            var d = point - transform.position;
            var depth = d.x * Forward.x + d.y * Forward.y + d.z * Forward.z;
            var side = (d - Forward * depth).sqrMagnitude;
            return new Vector3(side <= depth * depth ? 0.5f : 2f, 0.5f, depth);
        }
    }
    public static class Time { public static float time; }
    /// <summary>A wall across x = <see cref="WallX"/> blocks every line that crosses it.</summary>
    public static class Physics
    {
        public static float WallX = float.NaN;
        public static bool Linecast(Vector3 a, Vector3 b, int mask) => (a.x - WallX) * (b.x - WallX) < 0;
    }
}
namespace UnityEngine.AI
{
    public enum NavMeshPathStatus { PathComplete, PathPartial, PathInvalid }
    public struct NavMeshHit { }
    public static class NavMesh
    {
        public const int AllAreas = -1;
        public static bool OnMesh = true;
        public static bool SamplePosition(UnityEngine.Vector3 p, out NavMeshHit hit, float distance, int areas) { hit = default; return OnMesh; }
    }
}
public static class LayersMaskController { public static int HighPolyWithTerrainMask = 1; }
namespace Comfort.Common { public static class Singleton<T> { public static T Instance; } }
namespace EFT.CameraControl
{
    public class CameraManager
    {
        public static CameraManager Instance = new();
        public static bool Exist = true;
        public UnityEngine.Camera Camera = new();
    }
}
namespace EFT
{
    using UnityEngine;
    public class BodyPart { public Transform Original = new(); }
    public class PlayerBones { public BodyPart Head = new(); }
    public class Profile { public string Nickname = "bot"; public Info Info = new(); }
    public class Player
    {
        public bool IsAI;
        public PlayerBones PlayerBones = new();
        public Vector3 Position;
        public int Teleports;
        public void Teleport(Vector3 to) { Position = to; Teleports++; }
    }
    public class GameWorld { public string LocationId = "Woods"; public List<Player> AllAlivePlayersList = new(); }
    public class BotMemory { public object GoalEnemy; }
    public class Settings { public string Role = "assault"; }
    public class Info { public Settings Settings = new(); }
    public class CorePoint { public int ConnectionGroupId; }
    public class BotLay { public bool IsLay; }
    public class BotMover
    {
        public BotOwner _owner;
        public void Teleport(Vector3 to) => _owner.GetPlayer.Teleport(to);
    }
    public class BotOwner
    {
        private static int _ids;
        public int Id = ++_ids;
        public Player GetPlayer = new() { IsAI = true };
        public Vector3 Position => GetPlayer.Position;
        public BotMemory Memory = new();
        public BotLay BotLay = new();
        public bool IsDead;
        public CorePoint StartCorePoint = new();
        public Profile Profile = new();
        public bool InCombatLayer;
    }
}
public class AICoversData { public GroupPoint Closest = new(); }
public class GroupPoint { public UnityEngine.Vector3 Position; }
public class BotPathFinderCorePoints
{
    public EFT.BotOwner _owner;
    public AICoversData _covers = new();
    public static int CoverSearches;
    public static GroupPoint GetClosestPoint(AICoversData covers, UnityEngine.Vector3 from, int group)
    {
        CoverSearches++;
        return covers.Closest;
    }
    public void method_1() { }
    public void ErrorLogCallback() { }
    public static bool Connected = true;
    public static bool FindPath(UnityEngine.Vector3 from, UnityEngine.Vector3 to, out UnityEngine.Vector3[] path) { path = null; return Connected; }
    public UnityEngine.AI.NavMeshPathStatus GoToPosition(UnityEngine.Vector3 a, bool b, float c, bool d, bool e, bool f, bool g, bool h) => default;
}
namespace Orbit.Systems
{
    internal static class OrbitMovementRecovery
    {
        internal const float FloorBelowRange = 2.2f;
        internal static bool TrySample(UnityEngine.Vector3 p, out UnityEngine.Vector3 point) { point = p; return UnityEngine.AI.NavMesh.OnMesh; }
    }
    internal static class BotGroundPlacement
    {
        internal static bool Supported = true;
        internal static bool HasSupport(EFT.Player player) => Supported;
        internal static bool FloorBelow;
        internal static bool HasFloorBelow(EFT.Player player, float range) => FloorBelow;
    }
}
namespace Orbit.Brain { public static class OrbitBrainLayer { public static bool InCombatLayer(EFT.BotOwner bot) => bot.InCombatLayer; } }
namespace Orbit.Helpers
{
    public static class ServerConfig { public static GeneralSection General = new(); public class GeneralSection { public bool NoVisibleJumps = true; } }
}
namespace Orbit
{
    internal static class Log
    {
        public static readonly List<string> Lines = new();
        public static bool DebugEnabled => false;
        public static void Debug(string text) { }
        public static void Info(string text) => Lines.Add(text);
        public static readonly List<string> Errors = new();
        public static void Error(string text) => Errors.Add(text);
    }
}
namespace SPT.Reflection.Patching
{
    public abstract class ModulePatch { protected abstract System.Reflection.MethodBase GetTargetMethod(); }
    public sealed class PatchPrefixAttribute : Attribute { }
    public sealed class PatchPostfixAttribute : Attribute { }
    public sealed class PatchFinalizerAttribute : Attribute { }
}
